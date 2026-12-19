#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.PetriNets.Behaviour;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

/// <summary>Specifies the property preserved during stubborn-set exploration.</summary>
/// <remarks>See Valmari, “The State Explosion Problem” (1998), on property-dependent reductions.</remarks>
public enum StubbornSetMode
{
    /// <summary>Preserve every reachable dead marking, but not necessarily intermediate markings.</summary>
    Deadlock,

    /// <summary>Also preserve reachability of the specified marking predicate.</summary>
    SafetyTarget
}

/// <summary>Configures exploration of a weighted place/transition net by strong stubborn sets.</summary>
/// <remarks>See Valmari, “Stubborn Sets for Reduced State Space Generation” (APN 1990).</remarks>
public sealed class StubbornSetOptions
{
    /// <summary>Creates options for exploration from the empty marking.</summary>
    public StubbornSetOptions() { }

    /// <summary>Gets or sets the finite initial marking. Omitted places start empty.</summary>
    public Marking InitialMarking { get; set; } = Marking.Of();

    /// <summary>Gets or sets the positive state limit, including the initial marking (default one million).</summary>
    public int MaxStates { get; set; } = 1_000_000;

    /// <summary>Gets or sets the finite target in safety mode, or null to observe the entire marking without a query.</summary>
    public Marking? TargetMarking { get; set; }

    /// <summary>Gets or sets whether target counts are lower bounds instead of exact counts, including implicit zeros.</summary>
    public bool CoverTarget { get; set; }
}

/// <summary>Contains a reduced graph and the witnesses discovered during its construction.</summary>
/// <remarks>Valmari's preservation guarantees (APN 1990) apply to an exhaustive reduced exploration only.</remarks>
public sealed class StubbornReducedGraphResult
{
    internal StubbornReducedGraphResult(List<Marking> states,
        List<(Marking Source, Transition Transition, Marking Target)> edges,
        List<Marking> deadlocks, bool truncated, List<Transition>? witness)
    {
        States = states.AsReadOnly();
        Edges = edges.AsReadOnly();
        DeadlockMarkings = deadlocks.AsReadOnly();
        FullSpaceTruncated = truncated;
        TargetReached = witness != null;
        TargetWitness = witness is null ? Array.Empty<Transition>() : witness.AsReadOnly();
    }

    /// <summary>Gets the stored markings in breadth-first discovery order.</summary>
    public IReadOnlyList<Marking> States { get; }

    /// <summary>Gets the selected firings between stored markings, including loops.</summary>
    public IReadOnlyList<(Marking Source, Transition Transition, Marking Target)> Edges { get; }

    /// <summary>Gets the stored markings enabling no transition of the original net.</summary>
    public IReadOnlyList<Marking> DeadlockMarkings { get; }

    /// <summary>Gets whether the state limit excluded a new marking, not whether reduction omitted interleavings.</summary>
    public bool FullSpaceTruncated { get; }

    /// <summary>Gets the number of distinct stored states.</summary>
    public int ExploredStateCount => States.Count;

    /// <summary>Gets the number of stored edges.</summary>
    public int ExploredEdgeCount => Edges.Count;

    /// <summary>Gets whether a supplied safety target was satisfied by a stored state.</summary>
    public bool TargetReached { get; }

    /// <summary>Gets a path to the first matching state, empty for an initial match or if no match was found.</summary>
    public IReadOnlyList<Transition> TargetWitness { get; }
}

/// <summary>Provides strong stubborn sets and reduced reachability graphs for weighted Petri nets.</summary>
/// <remarks>
/// A. Valmari, “Stubborn Sets for Reduced State Space Generation”, APN 1990, and
/// “The State Explosion Problem”, 1998. An enabled seed remains enabled under every outside sequence;
/// a deficient input prevents a disabled member from becoming enabled by such a sequence.
/// </remarks>
public static class PetriStubbornSets
{
    /// <summary>Computes the strong stubborn closure at one marking, including its disabled members.</summary>
    /// <param name="net">The weighted net.</param>
    /// <param name="marking">The finite marking to inspect.</param>
    /// <param name="mode">The property to preserve.</param>
    /// <param name="targetMarking">An optional exact safety target; missing places mean zero.</param>
    /// <returns>The closure in ordinal transition order, empty at a deadlock.</returns>
    /// <remarks>Valmari's local rules (1990) do not themselves check the graph-level cycle proviso.</remarks>
    public static IReadOnlyList<Transition> ComputeStubbornSet(this PetriNet net, Marking marking,
        StubbornSetMode mode = StubbornSetMode.Deadlock, Marking? targetMarking = null)
    {
        if (net is null) throw new ArgumentNullException(nameof(net));
        Validate(marking, nameof(marking));
        var index = new BehaviourNetIndex(net);
        var closure = new Closure(index, mode, targetMarking, false);
        var selected = closure.Compute(index.ToFiniteVector(marking));
        return Array.AsReadOnly(index.Transitions.Where((_, t) => selected[t]).ToArray());
    }

    /// <summary>Explores the selected enabled transitions from each discovered marking.</summary>
    /// <param name="net">The weighted net.</param>
    /// <param name="mode">The preservation criterion.</param>
    /// <param name="options">Initial marking, state limit and optional safety predicate. Defaults to no tokens.</param>
    /// <returns>The reduced graph, truncation status, dead markings and optional safety witness.</returns>
    /// <remarks>
    /// Following Valmari (1998), safety mode observes all places for equality, or just positive thresholds
    /// for coverability. Every transition changing an observed place enters the closure. A selected edge
    /// to an already discovered state forces full expansion, so no reduced cycle can ignore an enabled action.
    /// </remarks>
    public static StubbornReducedGraphResult BuildReducedReachabilityGraph(this PetriNet net,
        StubbornSetMode mode = StubbornSetMode.Deadlock, StubbornSetOptions? options = null)
    {
        if (net is null) throw new ArgumentNullException(nameof(net));
        options ??= new StubbornSetOptions();
        int limit = options.MaxStates;
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(options.MaxStates));
        Validate(options.InitialMarking, nameof(options.InitialMarking));
        var index = new BehaviourNetIndex(net);
        var target = mode == StubbornSetMode.SafetyTarget ? options.TargetMarking : null;
        bool cover = options.CoverTarget;
        var closure = new Closure(index, mode, target, cover);
        var initial = index.ToFiniteVector(options.InitialMarking);
        var vectors = new List<uint[]> { initial };
        var states = new List<Marking> { index.ToMarking(initial) };
        var ids = new Dictionary<uint[], int>(BehaviourNetIndex.FiniteVectorEqualityComparer.Instance)
        {
            [initial] = 0
        };
        var edges = new List<(Marking, Transition, Marking)>();
        var deadlocks = new List<Marking>();
        var parents = new List<(int Source, Transition Step)>();
        List<Transition>? witness = null;
        bool truncated = false;

        for (int u = 0; u < states.Count; u++)
        {
            var state = states[u];
            if (witness is null && target is not null &&
                (cover ? target.Values.All(pair => state[pair.place] >= pair.val) : state.Equals(target)))
            {
                witness = new List<Transition>();
                // The initial state has no parent; entry i describes state i + 1.
                for (int v = u; v != 0; v = parents[v - 1].Source)
                    witness.Add(parents[v - 1].Step);
                witness.Reverse();
            }

            var vector = vectors[u];
            var selected = closure.Compute(vector);
            var firings = new List<(int Transition, uint[] Next)>();
            bool expandAll = false;
            for (int t = 0; t < selected.Length; t++)
            {
                if (!selected[t] || !index.IsEnabledFinite(vector, t)) continue;
                var next = index.FireFinite(vector, t);
                firings.Add((t, next));
                if (mode == StubbornSetMode.SafetyTarget && ids.ContainsKey(next)) expandAll = true;
            }
            if (firings.Count == 0) deadlocks.Add(state);
            if (expandAll)
            {
                for (int t = 0; t < selected.Length; t++)
                    if (!selected[t] && index.IsEnabledFinite(vector, t))
                        firings.Add((t, index.FireFinite(vector, t)));
            }

            foreach (var (t, next) in firings)
            {
                var step = index.Transitions[t];
                if (!ids.TryGetValue(next, out int v))
                {
                    if (states.Count == limit)
                    {
                        truncated = true;
                        continue;
                    }
                    v = states.Count;
                    ids.Add(next, v);
                    states.Add(index.ToMarking(next));
                    vectors.Add(next);
                    if (target is not null) parents.Add((u, step));
                }
                edges.Add((state, step, states[v]));
            }
        }
        return new StubbornReducedGraphResult(states, edges, deadlocks, truncated, witness);
    }

    /// <summary>Finds all reachable dead markings using strong stubborn sets.</summary>
    /// <param name="net">The weighted net.</param>
    /// <param name="options">Initial marking and state limit. The safety predicate is ignored.</param>
    /// <returns>All distinct reachable dead markings in discovery order.</returns>
    /// <exception cref="StateSpaceLimitExceededException">The reduced graph exceeds the state limit.</exception>
    /// <remarks>See Valmari (1990) for deadlock preservation. Use the graph method for partial results.</remarks>
    public static IReadOnlyList<Marking> FindDeadlocksReduced(this PetriNet net, StubbornSetOptions? options = null)
    {
        var result = net.BuildReducedReachabilityGraph(StubbornSetMode.Deadlock, options);
        if (result.FullSpaceTruncated) throw new StateSpaceLimitExceededException(result.States.Count);
        return result.DeadlockMarkings;
    }

    private static void Validate(Marking marking, string name)
    {
        if (marking is null) throw new ArgumentNullException(name);
        if (marking.HasOmega) throw new ArgumentException("A finite marking is required.", name);
    }

    private sealed class Closure
    {
        private readonly BehaviourNetIndex _index;
        private readonly List<int>[] _consumers;
        private readonly List<int>[] _producers;
        private readonly List<int> _visible = new List<int>();

        internal Closure(BehaviourNetIndex index, StubbornSetMode mode, Marking? target, bool cover)
        {
            if (mode != StubbornSetMode.Deadlock && mode != StubbornSetMode.SafetyTarget)
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (target is not null) Validate(target, nameof(target));
            _index = index;
            _consumers = index.Places.Select(_ => new List<int>()).ToArray();
            _producers = index.Places.Select(_ => new List<int>()).ToArray();
            for (int t = 0; t < index.Transitions.Length; t++)
            {
                foreach (var (p, _) in index.Pre[t]) _consumers[p].Add(t);
                foreach (var (p, _) in index.Post[t]) _producers[p].Add(t);
                if (mode != StubbornSetMode.SafetyTarget) continue;
                // Both incidence lists are sorted and contain at most one entry per place.
                if (index.Pre[t].SequenceEqual(index.Post[t])) continue;
                if (!cover || target is null || index.Pre[t].Union(index.Post[t])
                    .Any(arc => target[index.Places[arc.PlaceIndex]] > 0))
                    _visible.Add(t);
            }
        }

        internal bool[] Compute(uint[] marking)
        {
            var selected = new bool[_index.Transitions.Length];
            var pending = new Queue<int>();
            void Include(int t)
            {
                if (selected[t]) return;
                selected[t] = true;
                pending.Enqueue(t);
            }

            for (int t = 0; t < selected.Length; t++)
            {
                if (!_index.IsEnabledFinite(marking, t)) continue;
                Include(t);
                break;
            }
            if (pending.Count == 0) return selected;
            foreach (int t in _visible) Include(t);

            while (pending.Count != 0)
            {
                int t = pending.Dequeue();
                int deficient = -1;
                foreach (var (p, weight) in _index.Pre[t])
                {
                    if (marking[p] >= weight) continue;
                    deficient = p;
                    break;
                }
                if (deficient >= 0)
                {
                    foreach (int producer in _producers[deficient]) Include(producer);
                }
                else
                {
                    // Include even readers that replace their inputs: the selected firing could disable them.
                    foreach (var (p, _) in _index.Pre[t])
                        foreach (int consumer in _consumers[p]) Include(consumer);
                }
            }
            return selected;
        }
    }
}
