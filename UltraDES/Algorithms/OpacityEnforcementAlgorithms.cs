using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>Synthesizes supremal controllable, normal safety restrictions for state opacity.</summary>
/// <remarks>
/// J. Dubreil, P. Darondeau and H. Marchand, “Supervisory Control for Opacity,” IEEE TAC, 2010;
/// A. Saboori and C. N. Hadjicostis, “Verification of Infinite-Step Opacity and Complexity Considerations,”
/// IEEE TAC, 2012, and “Verification of Initial-State Opacity in Security Applications of Discrete Event
/// Systems,” Information Sciences, 2013. The controller and intruder share a projection. The result
/// generates the controlled plant language, preserving marking without imposing nonblocking.
/// </remarks>
public static class OpacityEnforcementAlgorithms
{
    /// <summary>Disables precisely the observable choices that can force a current-state disclosure.</summary>
    /// <param name="plant">The uncontrolled generator.</param>
    /// <param name="secretStates">States to conceal at the current observation.</param>
    /// <param name="unobservableEvents">Events hidden from both controller and intruder.</param>
    /// <param name="supervisor">The restricted plant on the full alphabet, or null on failure.</param>
    /// <returns>True if a nonempty normal, controllable, opaque generated language exists.</returns>
    /// <remarks>Uses the safety construction of Dubreil, Darondeau and Marchand (2010).
    /// If a plant state needs multiple controller memories, additional copies are compound states
    /// with the original state as their first component. Hidden events are never disabled.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public static bool EnforceCurrentStateOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out DFA supervisor)
    {
        return Enforce(plant, secretStates, unobservableEvents, null, false, out supervisor);
    }

    /// <summary>Enforces initial-state opacity for the known initial state.</summary>
    /// <param name="plant">The uncontrolled generator.</param>
    /// <param name="secretStates">Initial states to conceal.</param>
    /// <param name="unobservableEvents">Events erased by the shared projection.</param>
    /// <param name="supervisor">The restricted plant, or null on failure.</param>
    /// <returns>True if and only if the plant's initial state is not secret, in which case no restriction is needed.</returns>
    /// <remarks>The singleton initial estimate of Saboori and Hadjicostis (2013) already
    /// discloses a secret start at epsilon. Use the explicit overload for uncertain starts.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public static bool EnforceInitialStateOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out DFA supervisor)
    {
        return Enforce(plant, secretStates, unobservableEvents, null, true, out supervisor);
    }

    /// <summary>Enforces initial-state opacity with uncertainty about the actual starting state.</summary>
    /// <param name="plant">The uncontrolled generator.</param>
    /// <param name="secretStates">Initial states to conceal.</param>
    /// <param name="unobservableEvents">Events erased by the shared projection.</param>
    /// <param name="initialStates">Possible plant starts, including the actual initial state.</param>
    /// <param name="supervisor">Restricted plant retaining each possible start under its original identity, or null.</param>
    /// <returns>True if the initial estimate survives the uncontrollable predecessor closure.</returns>
    /// <remarks>Tracks pairs of initial and current states (Saboori and Hadjicostis, 2013).
    /// Use the same possible starts when checking the returned generator.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null or the possible starts are invalid.</exception>
    public static bool EnforceInitialStateOpacity(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractState> initialStates, out DFA supervisor)
    {
        if (initialStates == null) throw new ArgumentNullException(nameof(initialStates));
        return Enforce(plant, secretStates, unobservableEvents, initialStates, true, out supervisor);
    }

    private static bool Enforce(DFA plant, IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractState> initialStates,
        bool initialOpacity, out DFA supervisor)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var secret = ProjectionSearch.Set(secretStates, nameof(secretStates));
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        supervisor = null;
        if (plant.Size == 0) return false;
        var starts = initialStates == null ? new HashSet<AbstractState> { plant.InitialState } :
            ProjectionSearch.Set(initialStates, nameof(initialStates));
        if (!starts.Contains(plant.InitialState) || !starts.IsSubsetOf(plant.States))
            throw new ArgumentException("Possible starts must be plant states and include its initial state.", nameof(initialStates));
        if (initialOpacity && starts.Count == 1)
        {
            if (secret.Contains(plant.InitialState)) return false;
            supervisor = plant;
            return true;
        }

        var edges = plant.Transitions.ToLookup(t => t.Origin);
        var observer = new ProjectedObserver<(AbstractState Start, AbstractState Current)>(
            starts.Select(q => (q, q)), hidden,
            pair => edges[pair.Current].Select(t => (t.Trigger, (pair.Start, t.Destination))));
        var losing = observer.Estimates.Select(set => set.All(pair =>
            secret.Contains(initialOpacity ? pair.Start : pair.Current))).ToArray();
        var predecessors = observer.Next.Select(_ => new List<int>()).ToArray();
        var pending = new Queue<int>();
        for (var i = 0; i < losing.Length; i++)
        {
            if (losing[i]) pending.Enqueue(i);
            foreach (var edge in observer.Next[i])
                if (!edge.Key.IsControllable) predecessors[edge.Value].Add(i);
        }
        while (pending.Count != 0)
            foreach (var source in predecessors[pending.Dequeue()])
                if (!losing[source])
                {
                    losing[source] = true;
                    pending.Enqueue(source);
                }
        if (losing[0]) return false;

        // The decision depends only on the estimate. Realize it on the plant to retain
        // exactly its feasible traces, including every hidden transition and marking.
        var product = new Dictionary<(AbstractState, int), AbstractState>();
        var used = new HashSet<AbstractState>();
        var reserved = new HashSet<AbstractState>(plant.States);
        var queue = new Queue<(AbstractState State, int Estimate)>();
        var transitions = new List<Transition>();
        AbstractState Intern(AbstractState q, int estimate)
        {
            if (product.TryGetValue((q, estimate), out var state)) return state;
            state = q;
            if (!used.Add(q))
            {
                var tag = 0;
                do
                {
                    state = new CompoundState(new[] { q, new State($"memory:{estimate}:{tag++}") }, q.Marking);
                } while (reserved.Contains(state) || !used.Add(state));
            }
            product.Add((q, estimate), state);
            queue.Enqueue((q, estimate));
            return state;
        }

        foreach (var start in starts) Intern(start, 0);
        while (queue.Count != 0)
        {
            var (q, i) = queue.Dequeue();
            foreach (var t in edges[q])
            {
                var j = hidden.Contains(t.Trigger) ? i : observer.Next[i][t.Trigger];
                if (!losing[j])
                    transitions.Add(new Transition(product[(q, i)], t.Trigger, Intern(t.Destination, j)));
            }
        }
        supervisor = DFA.OpacityRestriction(plant, transitions, starts);
        return true;
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Disables precisely the observable choices that can force a current-state disclosure.</summary>
    /// <param name="secretStates">States to conceal at the current observation.</param>
    /// <param name="unobservableEvents">Events hidden from both controller and intruder.</param>
    /// <param name="supervisor">The restricted plant on the full alphabet, or null on failure.</param>
    /// <returns>True if a nonempty normal, controllable, opaque generated language exists.</returns>
    /// <remarks>Uses the safety construction of Dubreil, Darondeau and Marchand (2010).
    /// If a plant state needs multiple controller memories, additional copies are compound states
    /// with the original state as their first component. Hidden events are never disabled.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public bool EnforceCurrentStateOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out DFA supervisor) =>
        OpacityEnforcementAlgorithms.EnforceCurrentStateOpacity(this, secretStates, unobservableEvents, out supervisor);

    /// <summary>Enforces initial-state opacity for the known initial state.</summary>
    /// <param name="secretStates">Initial states to conceal.</param>
    /// <param name="unobservableEvents">Events erased by the shared projection.</param>
    /// <param name="supervisor">The restricted plant, or null on failure.</param>
    /// <returns>True if and only if the plant's initial state is not secret, in which case no restriction is needed.</returns>
    /// <remarks>The singleton initial estimate of Saboori and Hadjicostis (2013) already
    /// discloses a secret start at epsilon. Use the explicit overload for uncertain starts.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null.</exception>
    public bool EnforceInitialStateOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, out DFA supervisor) =>
        OpacityEnforcementAlgorithms.EnforceInitialStateOpacity(this, secretStates, unobservableEvents, out supervisor);

    /// <summary>Enforces initial-state opacity with uncertainty about the actual starting state.</summary>
    /// <param name="secretStates">Initial states to conceal.</param>
    /// <param name="unobservableEvents">Events erased by the shared projection.</param>
    /// <param name="initialStates">Possible plant starts, including the actual initial state.</param>
    /// <param name="supervisor">Restricted plant retaining each possible start under its original identity, or null.</param>
    /// <returns>True if the initial estimate survives the uncontrollable predecessor closure.</returns>
    /// <remarks>Tracks pairs of initial and current states (Saboori and Hadjicostis, 2013).
    /// Use the same possible starts when checking the returned generator.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null or the possible starts are invalid.</exception>
    public bool EnforceInitialStateOpacity(IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> unobservableEvents, IEnumerable<AbstractState> initialStates, out DFA supervisor) =>
        OpacityEnforcementAlgorithms.EnforceInitialStateOpacity(this, secretStates, unobservableEvents, initialStates, out supervisor);

    internal static DFA OpacityRestriction(DFA plant, List<Transition> transitions, HashSet<AbstractState> starts)
    {
        // FromTransitionList normally omits isolated non-initial states. Register such
        // alternative starts with temporary loops, then clear those entries before export.
        var isolated = new HashSet<AbstractState>(starts);
        isolated.Remove(plant.InitialState);
        foreach (var t in transitions)
        {
            isolated.Remove(t.Origin);
            isolated.Remove(t.Destination);
        }
        foreach (var q in isolated) transitions.Add(new Transition(q, plant.Events.First(), q));
        var result = FromTransitionList(transitions, plant.InitialState, $"Opaque({plant.Name})", plant.Events);
        if (isolated.Count != 0)
        {
            var index = Array.IndexOf(result._eventsUnion, plant.Events.First());
            for (var i = 0; i < result._statesList[0].Length; i++)
                if (isolated.Contains(result._statesList[0][i])) result._adjacencyList[0].Remove(i, index);
        }
        return result;
    }
}
