using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

// Kahn elimination computes longest walks in the acyclic part. The residue is exactly
// the set of vertices reachable FROM a cycle, not just the vertices on cycles.
internal sealed class ObservationBounds
{
    internal readonly int?[] Length;
    private readonly (int From, AbstractEvent Label)[] _previous;
    private readonly List<(int From, AbstractEvent Label)> _parents;

    internal ObservationBounds(List<(int From, AbstractEvent Label)> parents,
        Func<int, IEnumerable<(AbstractEvent Label, int To)>> edges)
    {
        _parents = parents;
        var size = parents.Count;
        _previous = new (int, AbstractEvent)[size];
        var incoming = new int[size];
        var distance = new int[size];
        Length = new int?[size];
        for (var i = 0; i < size; i++)
            foreach (var edge in edges(i)) incoming[edge.To]++;
        var ready = new Queue<int>(Enumerable.Range(0, size).Where(i => incoming[i] == 0));
        while (ready.Count != 0)
        {
            var i = ready.Dequeue();
            Length[i] = distance[i];
            foreach (var (label, j) in edges(i))
            {
                if (distance[i] + 1 > distance[j])
                {
                    distance[j] = distance[i] + 1;
                    _previous[j] = (i, label);
                }
                if (--incoming[j] == 0) ready.Enqueue(j);
            }
        }
        for (var i = 0; i < size; i++)
            if (incoming[i] != 0)
                foreach (var (label, j) in edges(i)) _previous[j] = (i, label);
    }

    internal List<AbstractEvent> Walk(int vertex, int minimum = 0)
    {
        var tail = new List<AbstractEvent>();
        var visited = new Dictionary<int, int>();
        while (Length[vertex] != 0)
        {
            if (!Length[vertex].HasValue && visited.TryGetValue(vertex, out var offset))
            {
                // One full cycle certifies unboundedness. Repeat it for a concrete delayed witness.
                var period = tail.Count - offset;
                while (tail.Count < minimum) tail.Add(tail[tail.Count - period]);
                while ((tail.Count - offset) % period != 0) tail.Add(tail[tail.Count - period]);
                break;
            }
            visited[vertex] = tail.Count;
            tail.Add(_previous[vertex].Label);
            vertex = _previous[vertex].From;
        }
        var trace = ProjectionSearch.Trace(_parents, vertex);
        tail.Reverse();
        trace.AddRange(tail);
        return trace;
    }
}

/// <summary>Computes event-count diagnosis bounds and verifies decentralized diagnosis.</summary>
/// <remarks>
/// M. Sampath, R. Sengupta, S. Lafortune, K. Sinnamohideen and D. Teneketzis, “Diagnosability
/// of Discrete-Event Systems,” IEEE TAC, 1995; S. Jiang, Z. Huang, V. Chandra and R. Kumar,
/// “A Polynomial Algorithm for Testing Diagnosability of Discrete-Event Systems,” IEEE TAC, 2001;
/// W. Qiu and R. Kumar, “Decentralized Failure Diagnosis of Discrete Event Systems,” IEEE TAC, 2006.
/// Fault events form one failure class. Markings do not restrict runs.
/// </remarks>
public static class QuantitativeDiagnosabilityAlgorithms
{
    /// <summary>Computes the least uniform number of subsequent system events needed to diagnose a fault.</summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events whose first occurrence must be detected.</param>
    /// <param name="unobservableEvents">Events erased from the observation, possibly including faults.</param>
    /// <param name="counterexampleWitness">A faulty system trace reaching and traversing an indeterminate cycle, or empty for a finite bound.</param>
    /// <returns>Zero for immediate diagnosis or no faults, null for unbounded ambiguity, otherwise the exact delay.</returns>
    /// <remarks>In Jiang et al.'s verifier an ambiguous continuation of length d rules out every
    /// bound through d. Thus the least bound is one plus the longest such continuation, counting
    /// hidden events on the faulty side but excluding the first fault (Sampath et al., 1995).</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    public static int? ComputeDiagnosisDelay(DFA plant, IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> counterexampleWitness)
    {
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        return Verify(plant, faultEvents, new[] { hidden }, null, out counterexampleWitness);
    }

    /// <summary>Checks whether the first fault is diagnosed within k further system events.</summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events defining the failure class.</param>
    /// <param name="unobservableEvents">Events erased from the observation.</param>
    /// <param name="k">Nonnegative delay budget after the first fault.</param>
    /// <param name="witness">An ambiguous faulty trace or a cycle certificate on failure, otherwise empty.</param>
    /// <returns>True exactly when the Sampath et al. (1995) delay exists and is at most k.</returns>
    /// <remarks>For a finite excessive delay the witness attains the longest ambiguous continuation.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The delay budget is negative.</exception>
    public static bool IsKDiagnosable(DFA plant, IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents, int k, out IReadOnlyList<AbstractEvent> witness)
    {
        if (k < 0) throw new ArgumentOutOfRangeException(nameof(k));
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        return Verify(plant, faultEvents, new[] { hidden }, k, out witness) <= k;
    }

    /// <summary>Checks whether at least one site can diagnose each faulty run within a uniform delay.</summary>
    /// <param name="plant">The deterministic plant.</param>
    /// <param name="faultEvents">Events defining the common failure class.</param>
    /// <param name="siteUnobservableEvents">One hidden alphabet for each of one or more sites.</param>
    /// <param name="witness">A faulty prefix and cycle ambiguous at every site, or empty on success.</param>
    /// <returns>True if no common faulty run can keep all sites uncertain indefinitely.</returns>
    /// <remarks>Qiu and Kumar's (2006) verifier allows a different normal explanation at each site.
    /// The site that diagnoses the fault may depend on the run.</remarks>
    /// <exception cref="ArgumentNullException">An input or site alphabet is null.</exception>
    /// <exception cref="ArgumentException">No sites are supplied or an event collection contains null.</exception>
    public static bool IsCodiagnosable(DFA plant, IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents, out IReadOnlyList<AbstractEvent> witness)
    {
        if (siteUnobservableEvents == null) throw new ArgumentNullException(nameof(siteUnobservableEvents));
        if (siteUnobservableEvents.Count == 0)
            throw new ArgumentException("At least one site is required.", nameof(siteUnobservableEvents));
        var sites = siteUnobservableEvents.Select(site => ProjectionSearch.Set(site, nameof(siteUnobservableEvents))).ToArray();
        return Verify(plant, faultEvents, sites, null, out witness).HasValue;
    }

    private sealed class RunComparer : IEqualityComparer<AbstractState[]>
    {
        bool IEqualityComparer<AbstractState[]>.Equals(AbstractState[] x, AbstractState[] y) => x.SequenceEqual(y);

        int IEqualityComparer<AbstractState[]>.GetHashCode(AbstractState[] states)
        {
            var hash = 17;
            foreach (var q in states) hash = unchecked(hash * 31 + q.GetHashCode());
            return hash;
        }
    }

    private static int? Verify(DFA plant, IEnumerable<AbstractEvent> faultEvents, HashSet<AbstractEvent>[] sites,
        int? budget, out IReadOnlyList<AbstractEvent> witness)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ProjectionSearch.Set(faultEvents, nameof(faultEvents));
        witness = Array.Empty<AbstractEvent>();
        if (plant.Size == 0 || !faults.Overlaps(plant.Events)) return 0;
        var edges = plant.Transitions.ToLookup(t => t.Origin);
        var cache = new Dictionary<(int, AbstractState, AbstractEvent), AbstractState[]>();

        // Defer independent normal-side silent moves until just before the next local
        // observation. This removes zero-cost cycles without losing any explanation.
        AbstractState[] Match(int site, AbstractState q, AbstractEvent label)
        {
            var key = (site, q, label);
            if (cache.TryGetValue(key, out var saved)) return saved;
            if (sites[site].Contains(label)) return cache[key] = new[] { q };
            if (faults.Contains(label)) return Array.Empty<AbstractState>();
            var destinations = new HashSet<AbstractState>();
            var reached = new HashSet<AbstractState> { q };
            var stack = new Stack<AbstractState>();
            stack.Push(q);
            while (stack.Count != 0)
                foreach (var t in edges[stack.Pop()])
                {
                    if (faults.Contains(t.Trigger)) continue;
                    if (t.Trigger == label) destinations.Add(t.Destination);
                    else if (sites[site].Contains(t.Trigger) && reached.Add(t.Destination)) stack.Push(t.Destination);
                }
            return cache[key] = destinations.ToArray();
        }

        var normal = new Dictionary<AbstractState[], int>(new RunComparer());
        var faulty = new Dictionary<AbstractState[], int>(new RunComparer());
        var vertices = new List<(AbstractState[] Runs, bool Failed)>();
        var parents = new List<(int From, AbstractEvent Label)>();
        var post = new List<List<(AbstractEvent Label, int To)>>();
        int Intern(AbstractState[] runs, bool failed, int from, AbstractEvent label)
        {
            var index = failed ? faulty : normal;
            if (index.TryGetValue(runs, out var id)) return id;
            id = vertices.Count;
            index.Add(runs, id);
            vertices.Add((runs, failed));
            parents.Add((from, label));
            post.Add(new List<(AbstractEvent, int)>());
            return id;
        }

        Intern(Enumerable.Repeat(plant.InitialState, sites.Length + 1).ToArray(), false, -1, null);
        for (var i = 0; i < vertices.Count; i++)
        {
            var (runs, failed) = vertices[i];
            foreach (var t in edges[runs[0]])
            {
                var choices = new AbstractState[sites.Length][];
                for (var j = 0; j < sites.Length; j++) choices[j] = Match(j, runs[j + 1], t.Trigger);
                if (choices.Any(set => set.Length == 0)) continue;

                // Enumerate the Cartesian product of independent site choices without recursion.
                var positions = new int[sites.Length];
                while (true)
                {
                    var next = new AbstractState[runs.Length];
                    next[0] = t.Destination;
                    for (var j = 0; j < choices.Length; j++) next[j + 1] = choices[j][positions[j]];
                    var id = Intern(next, failed || faults.Contains(t.Trigger), i, t.Trigger);
                    if (failed) post[i].Add((t.Trigger, id));
                    var digit = 0;
                    while (digit < choices.Length && ++positions[digit] == choices[digit].Length)
                        positions[digit++] = 0;
                    if (digit == choices.Length) break;
                }
            }
        }

        var bounds = new ObservationBounds(parents, i => post[i]);
        var delay = 0;
        var worst = -1;
        foreach (var i in faulty.Values)
        {
            if (bounds.Length[i] is not int length)
            {
                witness = bounds.Walk(i);
                return null;
            }
            if (length >= delay)
            {
                delay = length + 1;
                worst = i;
            }
        }
        if (delay > budget) witness = bounds.Walk(worst);
        return delay;
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Computes the least uniform number of subsequent system events needed to diagnose a fault.</summary>
    /// <param name="faultEvents">Events whose first occurrence must be detected.</param>
    /// <param name="unobservableEvents">Events erased from the observation, possibly including faults.</param>
    /// <param name="counterexampleWitness">A faulty system trace reaching and traversing an indeterminate cycle, or empty for a finite bound.</param>
    /// <returns>Zero for immediate diagnosis or no faults, null for unbounded ambiguity, otherwise the exact delay.</returns>
    /// <remarks>In Jiang et al.'s verifier an ambiguous continuation of length d rules out every
    /// bound through d. Thus the least bound is one plus the longest such continuation, counting
    /// hidden events on the faulty side but excluding the first fault (Sampath et al., 1995).</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    public int? ComputeDiagnosisDelay(IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> counterexampleWitness) =>
        QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(this, faultEvents, unobservableEvents, out counterexampleWitness);

    /// <summary>Checks whether the first fault is diagnosed within k further system events.</summary>
    /// <param name="faultEvents">Events defining the failure class.</param>
    /// <param name="unobservableEvents">Events erased from the observation.</param>
    /// <param name="k">Nonnegative delay budget after the first fault.</param>
    /// <param name="witness">An ambiguous faulty trace or a cycle certificate on failure, otherwise empty.</param>
    /// <returns>True exactly when the Sampath et al. (1995) delay exists and is at most k.</returns>
    /// <remarks>For a finite excessive delay the witness attains the longest ambiguous continuation.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">An event collection contains null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The delay budget is negative.</exception>
    public bool IsKDiagnosable(IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> unobservableEvents, int k, out IReadOnlyList<AbstractEvent> witness) =>
        QuantitativeDiagnosabilityAlgorithms.IsKDiagnosable(this, faultEvents, unobservableEvents, k, out witness);

    /// <summary>Checks whether at least one site can diagnose each faulty run within a uniform delay.</summary>
    /// <param name="faultEvents">Events defining the common failure class.</param>
    /// <param name="siteUnobservableEvents">One hidden alphabet for each of one or more sites.</param>
    /// <param name="witness">A faulty prefix and cycle ambiguous at every site, or empty on success.</param>
    /// <returns>True if no common faulty run can keep all sites uncertain indefinitely.</returns>
    /// <remarks>Qiu and Kumar's (2006) verifier allows a different normal explanation at each site.
    /// The site that diagnoses the fault may depend on the run.</remarks>
    /// <exception cref="ArgumentNullException">An input or site alphabet is null.</exception>
    /// <exception cref="ArgumentException">No sites are supplied or an event collection contains null.</exception>
    public bool IsCodiagnosable(IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteUnobservableEvents, out IReadOnlyList<AbstractEvent> witness) =>
        QuantitativeDiagnosabilityAlgorithms.IsCodiagnosable(this, faultEvents, siteUnobservableEvents, out witness);
}
