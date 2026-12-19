using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

// One vertex per distinct, nonempty, hidden-closed estimate. Sets are immutable after interning.
// A member can also be an (initial, current) pair for initial-state estimation.
internal sealed class ProjectedObserver<T>
{
    internal readonly List<HashSet<T>> Estimates = new();
    internal readonly List<Dictionary<AbstractEvent, int>> Next = new();
    internal readonly List<(int From, AbstractEvent Label)> Parents = new();

    internal ProjectedObserver(IEnumerable<T> seeds, HashSet<AbstractEvent> hidden,
        Func<T, IEnumerable<(AbstractEvent Label, T Target)>> moves)
    {
        var ids = new Dictionary<HashSet<T>, int>(HashSet<T>.CreateSetComparer());
        int Intern(HashSet<T> estimate, int from, AbstractEvent label)
        {
            var pending = new Stack<T>(estimate);
            while (pending.Count != 0)
                foreach (var (e, target) in moves(pending.Pop()))
                    if (hidden.Contains(e) && estimate.Add(target)) pending.Push(target);

            if (ids.TryGetValue(estimate, out var id)) return id;
            id = Estimates.Count;
            ids.Add(estimate, id);
            Estimates.Add(estimate);
            Parents.Add((from, label));
            Next.Add(new Dictionary<AbstractEvent, int>());
            return id;
        }

        var initial = new HashSet<T>(seeds);
        if (initial.Count == 0) return;
        Intern(initial, -1, null);
        for (var i = 0; i < Estimates.Count; i++)
        {
            var successors = new Dictionary<AbstractEvent, HashSet<T>>();
            foreach (var state in Estimates[i])
                foreach (var (e, target) in moves(state))
                {
                    if (hidden.Contains(e)) continue;
                    if (!successors.TryGetValue(e, out var set)) successors.Add(e, set = new HashSet<T>());
                    set.Add(target);
                }
            foreach (var edge in successors)
                Next[i].Add(edge.Key, Intern(edge.Value, i, edge.Key));
        }
    }
}

internal static class ProjectionSearch
{
    internal static HashSet<T> Set<T>(IEnumerable<T> items, string parameter) where T : class
    {
        if (items == null) throw new ArgumentNullException(parameter);
        var set = new HashSet<T>(items);
        if (set.Contains(null)) throw new ArgumentException("A collection cannot contain null.", parameter);
        return set;
    }

    internal static ProjectedObserver<AbstractState> Forward(DFA plant, HashSet<AbstractEvent> hidden)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var outgoing = plant.Transitions.ToLookup(t => t.Origin, t => (t.Trigger, t.Destination));
        return new ProjectedObserver<AbstractState>(plant.Size == 0 ? Array.Empty<AbstractState>() :
            new[] { plant.InitialState }, hidden, q => outgoing[q]);
    }

    internal static ProjectedObserver<AbstractState> Backward(DFA plant, HashSet<AbstractEvent> hidden)
    {
        var incoming = plant.Transitions.ToLookup(t => t.Destination, t => (t.Trigger, t.Origin));
        return new ProjectedObserver<AbstractState>(plant.States, hidden, q => incoming[q]);
    }

    internal static List<AbstractEvent> Trace(List<(int From, AbstractEvent Label)> parents, int vertex)
    {
        var trace = new List<AbstractEvent>();
        while (parents[vertex].From >= 0)
        {
            trace.Add(parents[vertex].Label);
            vertex = parents[vertex].From;
        }
        trace.Reverse();
        return trace;
    }
}

/// <summary>Verifies past-state secrecy on the generated language, independently of marking.</summary>
/// <remarks>
/// X. Yin and S. Lafortune, “A New Approach for the Verification of Infinite-Step and K-Step Opacity
/// Using Two-Way Observers,” Automatica, 2017; A. Saboori and C. N. Hadjicostis, “Verification of
/// Infinite-Step Opacity and Complexity Considerations,” IEEE TAC, 2012; Y. Falcone and H. Marchand,
/// “Enforcement and Verification of K-Step Opacity,” Discrete Event Dynamic Systems, 2015.
/// </remarks>
public static class InfiniteStepOpacityAlgorithms
{
    /// <summary>Checks whether each secret visit has a public alternative at the same observation split.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="secretStates">States whose visits must remain uncertain.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <returns>True for infinite-step opacity, including the empty language.</returns>
    /// <remarks>Uses the two-way observer of Yin and Lafortune (Automatica, 2017).</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public static bool InfiniteStepOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents)
        => InfiniteStepOpacity(plant, secretStates, unobservableEvents, out _);

    /// <summary>Checks infinite-step opacity and recovers an observation revealing a past visit.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="secretStates">States whose visits must remain uncertain.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <param name="witness">The violating prefix followed by its observable suffix; empty on success or an epsilon violation.</param>
    /// <returns>True if no feasible split reveals a secret state.</returns>
    /// <remarks>In Yin and Lafortune's two-way observer the two alphabets are disjoint copies.
    /// Their actions commute, so the reachable pairs are exactly the product of the separate observers.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public static bool InfiniteStepOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> witness)
    {
        var secret = ProjectionSearch.Set(secretStates, nameof(secretStates));
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        var forward = ProjectionSearch.Forward(plant, hidden);
        witness = Array.Empty<AbstractEvent>();
        if (!forward.Estimates.Any(s => s.Overlaps(secret))) return true;
        var backward = ProjectionSearch.Backward(plant, hidden);
        for (var i = 0; i < forward.Estimates.Count; i++)
        {
            var prefix = forward.Estimates[i];
            if (!prefix.Overlaps(secret)) continue;
            for (var j = 0; j < backward.Estimates.Count; j++)
            {
                var suffix = backward.Estimates[j];
                if (!prefix.Overlaps(suffix) || prefix.Any(q => !secret.Contains(q) && suffix.Contains(q)))
                    continue;
                var trace = ProjectionSearch.Trace(forward.Parents, i);
                for (var v = j; v != 0; v = backward.Parents[v].From)
                    trace.Add(backward.Parents[v].Label);
                witness = trace;
                return false;
            }
        }
        return true;
    }

    /// <summary>Checks for one alternative run avoiding secrets throughout the last k observation steps.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="secretStates">States forbidden in the alternative window.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <param name="k">Nonnegative lookback in observable events.</param>
    /// <param name="witness">An observation with no safe alternative; empty on success or an epsilon violation.</param>
    /// <returns>True if every observation has a single jointly safe explanation.</returns>
    /// <remarks>Following Falcone and Marchand (2015), the window includes all prefixes with
    /// at most k observations remaining, including hidden visits within these instants.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The lookback is negative.</exception>
    public static bool StrongKStepOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, int k, out IReadOnlyList<AbstractEvent> witness)
    {
        if (k < 0) throw new ArgumentOutOfRangeException(nameof(k));
        return CheckStrong(plant, secretStates, unobservableEvents, k, out witness);
    }

    /// <summary>Tests inclusion of the projected plant language in that of its secret-free subautomaton.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="secretStates">States forbidden anywhere on the alternative run.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <param name="witness">An observation with no safe run; empty on success or an epsilon violation.</param>
    /// <returns>True if every observation has a completely secret-free explanation.</returns>
    /// <remarks>This is the unbounded strong variant of Falcone and Marchand (2015).</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public static bool StrongInfiniteStepOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> witness)
        => CheckStrong(plant, secretStates, unobservableEvents, null, out witness);

    private static bool CheckStrong(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, int? limit, out IReadOnlyList<AbstractEvent> witness)
    {
        var secret = ProjectionSearch.Set(secretStates, nameof(secretStates));
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        var full = ProjectionSearch.Forward(plant, hidden);
        witness = Array.Empty<AbstractEvent>();
        if (full.Estimates.Count == 0 || secret.Count == 0) return true;
        var outgoing = plant.Transitions.ToLookup(t => t.Origin);
        var seen = full.Estimates.Select(_ => new HashSet<HashSet<AbstractState>>(
            HashSet<AbstractState>.CreateSetComparer())).ToArray();
        var paths = new List<(int From, AbstractEvent Label)>(full.Parents);
        var pending = new Queue<(int Full, HashSet<AbstractState> Safe, int Depth, int Path)>();

        void Add(int vertex, IEnumerable<AbstractState> seeds, int depth, int parent, AbstractEvent label)
        {
            var safe = new HashSet<AbstractState>(seeds.Where(q => !secret.Contains(q)));
            var stack = new Stack<AbstractState>(safe);
            while (stack.Count != 0)
                foreach (var t in outgoing[stack.Pop()])
                    if (hidden.Contains(t.Trigger) && !secret.Contains(t.Destination) && safe.Add(t.Destination))
                        stack.Push(t.Destination);
            if (!seen[vertex].Add(safe)) return;
            pending.Enqueue((vertex, safe, depth, paths.Count));
            paths.Add((parent, label));
        }

        void Extend(int vertex, HashSet<AbstractState> states, int depth, int parent)
        {
            var destinations = states.SelectMany(q => outgoing[q]).ToLookup(t => t.Trigger, t => t.Destination);
            foreach (var edge in full.Next[vertex])
                Add(edge.Value, destinations[edge.Key], depth, parent, edge.Key);
        }

        // Short words start at the actual initial state. For longer words, allow arbitrary
        // history up to the observable transition entering the window, but not beyond it.
        Add(0, new[] { plant.InitialState }, 0, -1, null);
        if (limit.HasValue)
            for (var i = 0; i < full.Estimates.Count; i++) Extend(i, full.Estimates[i], 0, i);

        // Multi-source BFS visits each product state with the largest remaining budget first.
        while (pending.Count != 0)
        {
            var (vertex, safe, depth, path) = pending.Dequeue();
            if (safe.Count == 0)
            {
                witness = ProjectionSearch.Trace(paths, path);
                return false;
            }
            if (depth != limit) Extend(vertex, safe, depth + 1, path);
        }
        return true;
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Checks whether each secret visit has a public alternative at the same observation split.</summary>
    /// <param name="secretStates">States whose visits must remain uncertain.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <returns>True for infinite-step opacity, including the empty language.</returns>
    /// <remarks>Uses the two-way observer of Yin and Lafortune (Automatica, 2017).</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public bool InfiniteStepOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents) =>
        InfiniteStepOpacityAlgorithms.InfiniteStepOpacity(this, secretStates, unobservableEvents);

    /// <summary>Checks infinite-step opacity and recovers an observation revealing a past visit.</summary>
    /// <param name="secretStates">States whose visits must remain uncertain.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <param name="witness">The violating prefix followed by its observable suffix; empty on success or an epsilon violation.</param>
    /// <returns>True if no feasible split reveals a secret state.</returns>
    /// <remarks>In Yin and Lafortune's two-way observer the two alphabets are disjoint copies.
    /// Their actions commute, so the reachable pairs are exactly the product of the separate observers.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public bool InfiniteStepOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> witness) =>
        InfiniteStepOpacityAlgorithms.InfiniteStepOpacity(this, secretStates, unobservableEvents, out witness);

    /// <summary>Checks for one alternative run avoiding secrets throughout the last k observation steps.</summary>
    /// <param name="secretStates">States forbidden in the alternative window.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <param name="k">Nonnegative lookback in observable events.</param>
    /// <param name="witness">An observation with no safe alternative; empty on success or an epsilon violation.</param>
    /// <returns>True if every observation has a single jointly safe explanation.</returns>
    /// <remarks>Following Falcone and Marchand (2015), the window includes all prefixes with
    /// at most k observations remaining, including hidden visits within these instants.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The lookback is negative.</exception>
    public bool StrongKStepOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, int k, out IReadOnlyList<AbstractEvent> witness) =>
        InfiniteStepOpacityAlgorithms.StrongKStepOpacity(this, secretStates, unobservableEvents, k, out witness);

    /// <summary>Tests inclusion of the projected plant language in that of its secret-free subautomaton.</summary>
    /// <param name="secretStates">States forbidden anywhere on the alternative run.</param>
    /// <param name="unobservableEvents">Events erased by the intruder's projection.</param>
    /// <param name="witness">An observation with no safe run; empty on success or an epsilon violation.</param>
    /// <returns>True if every observation has a completely secret-free explanation.</returns>
    /// <remarks>This is the unbounded strong variant of Falcone and Marchand (2015).</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public bool StrongInfiniteStepOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> witness) =>
        InfiniteStepOpacityAlgorithms.StrongInfiniteStepOpacity(this, secretStates, unobservableEvents, out witness);
}
