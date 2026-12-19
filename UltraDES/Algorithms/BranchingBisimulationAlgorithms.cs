using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>Computes divergence-insensitive branching bisimulation and strong simulation on DFAs.</summary>
/// <remarks>
/// J. F. Groote and F. W. Vaandrager, “An Efficient Algorithm for Branching Bisimulation and
/// Stuttering Equivalence”, ICALP 1990; R. J. van Glabbeek and W. P. Weijland, “Branching Time
/// and Abstraction in Bisimulation Semantics”, JACM 1996. For simulation see R. Milner,
/// “An Algebraic Definition of Simulation between Programs”, IJCAI 1971, and M. R. Henzinger,
/// T. A. Henzinger and P. W. Kopke, “Computing Simulations on Finite and Infinite Graphs”, FOCS 1995.
/// </remarks>
public static class BranchingBisimulationAlgorithms
{
    /// <summary>Partitions all states, including unreachable ones, by branching bisimilarity.</summary>
    /// <param name="dfa">The input automaton.</param>
    /// <param name="silentEvents">Events identified with the single internal action tau.</param>
    /// <param name="preserveMarking">Require identical markings within each block.</param>
    /// <returns>The coarsest stable partition, empty for a zero-state automaton.</returns>
    /// <remarks>Each iteration propagates exits backwards along silent steps inside the current
    /// block. Silent divergence alone is unobservable. With no silent events this gives strong bisimulation.</remarks>
    /// <exception cref="ArgumentNullException">The automaton or the silent-event sequence is null.</exception>
    public static IReadOnlyList<IReadOnlyList<AbstractState>> ComputeBranchingBisimulationPartition(
        DFA dfa, IEnumerable<AbstractEvent> silentEvents, bool preserveMarking = true)
    {
        if (dfa is null) throw new ArgumentNullException(nameof(dfa));
        var graph = new Refinement(silentEvents);
        graph.Add(dfa);
        return graph.Partition(preserveMarking);
    }

    /// <summary>Collapses branching-equivalent states and removes inert silent transitions.</summary>
    /// <param name="dfa">The automaton to quotient.</param>
    /// <param name="silentEvents">Events interpreted as tau during refinement.</param>
    /// <param name="preserveMarking">Require equal markings; otherwise a block is marked if any member is.</param>
    /// <returns>An NFA with original labels, one representative per block and no duplicate edges.</returns>
    /// <remarks>As for the observation-equivalence quotient, merging can introduce nondeterminism.
    /// The NFA exposes an isolated initial representative through its initial-state property.</remarks>
    /// <exception cref="ArgumentNullException">The automaton or the silent-event sequence is null.</exception>
    /// <exception cref="ArgumentException">The automaton has no initial state.</exception>
    public static NFA BranchingBisimulationQuotient(DFA dfa, IEnumerable<AbstractEvent> silentEvents,
        bool preserveMarking = true)
    {
        if (dfa is null) throw new ArgumentNullException(nameof(dfa));
        if (silentEvents is null) throw new ArgumentNullException(nameof(silentEvents));
        if (dfa.InitialState is null) throw new ArgumentException("No initial state.", nameof(dfa));
        var silent = new HashSet<AbstractEvent>(silentEvents);
        var blocks = ComputeBranchingBisimulationPartition(dfa, silent, preserveMarking);
        var used = new HashSet<AbstractState>(blocks.Where(b => b.Count == 1).Select(b => b[0]));
        var map = new Dictionary<AbstractState, AbstractState>();
        foreach (var block in blocks)
        {
            var representative = block[0];
            if (block.Count > 1)
            {
                var name = "{" + string.Join("|", block.Select(s => s.ToString()).OrderBy(s => s, StringComparer.Ordinal)) + "}";
                var marking = block.Any(s => s.IsMarked) ? Marking.Marked : Marking.Unmarked;
                representative = new State(name, marking);
                for (var i = 1; !used.Add(representative); ++i)
                    representative = new State($"{name}#{i}", marking);
            }
            foreach (var state in block) map.Add(state, representative);
        }

        var edges = dfa.Transitions.Select(t => new Transition(map[t.Origin], t.Trigger, map[t.Destination]))
            .Where(t => t.Origin != t.Destination || !silent.Contains(t.Trigger)).Distinct().ToArray();
        return new NFA(edges, map[dfa.InitialState], $"BB({dfa.Name})");
    }

    /// <summary>Checks branching bisimilarity of two initial states.</summary>
    /// <param name="a">The first automaton.</param>
    /// <param name="b">The second automaton.</param>
    /// <param name="silentEvents">Events treated as tau in both automata.</param>
    /// <param name="preserveMarking">Require equal markings at related states.</param>
    /// <returns>True if the initial states belong to one branching equivalence class.</returns>
    /// <remarks>Refinement uses a disjoint union, even for equal state names or shared state objects.</remarks>
    /// <exception cref="ArgumentNullException">An automaton or the silent-event sequence is null.</exception>
    /// <exception cref="ArgumentException">An automaton has no initial state.</exception>
    public static bool IsBranchingBisimilar(DFA a, DFA b, IEnumerable<AbstractEvent> silentEvents,
        bool preserveMarking = true)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        var graph = new Refinement(silentEvents);
        if (a.InitialState is null) throw new ArgumentException("No initial state.", nameof(a));
        if (b.InitialState is null) throw new ArgumentException("No initial state.", nameof(b));
        var first = graph.Add(a);
        var second = graph.Add(b);
        var blocks = graph.Refine(preserveMarking);
        return blocks[first] == blocks[second];
    }

    /// <summary>Computes the greatest strong simulation from the left DFA to the right DFA.</summary>
    /// <param name="lhs">The automaton whose actions must be matched.</param>
    /// <param name="rhs">The simulator, which may offer additional actions.</param>
    /// <param name="preserveMarking">Require every marked left state to be matched by a marked right state.</param>
    /// <returns>All simulated pairs, including unreachable pairs; empty if either state space is empty.</returns>
    /// <remarks>Refines the Cartesian product by propagating failed obligations backwards.
    /// Determinism makes each matching successor unique, so loss of that pair is conclusive.
    /// This is the deterministic specialization of simulation refinement (Henzinger et al., FOCS 1995).</remarks>
    /// <exception cref="ArgumentNullException">An automaton is null.</exception>
    public static IReadOnlyCollection<(AbstractState Left, AbstractState Right)> ComputeSimulationPreorder(
        DFA lhs, DFA rhs, bool preserveMarking = true)
    {
        if (lhs is null) throw new ArgumentNullException(nameof(lhs));
        if (rhs is null) throw new ArgumentNullException(nameof(rhs));
        var left = lhs.Transitions.ToArray();
        var right = rhs.Transitions.ToArray();
        var required = left.ToLookup(t => t.Origin, t => t.Trigger);
        var enabled = new HashSet<(AbstractState, AbstractEvent)>(right.Select(t => (t.Origin, t.Trigger)));
        var leftIn = left.ToLookup(t => t.Destination);
        var rightIn = right.ToLookup(t => (t.Destination, t.Trigger), t => t.Origin);
        var relation = new HashSet<(AbstractState, AbstractState)>();
        var removed = new Queue<(AbstractState, AbstractState)>();
        var targets = rhs.States.ToArray();
        foreach (var p in lhs.States)
        foreach (var q in targets)
        {
            if ((preserveMarking && p.IsMarked && !q.IsMarked) || required[p].Any(e => !enabled.Contains((q, e))))
                removed.Enqueue((p, q));
            else relation.Add((p, q));
        }

        while (removed.Count != 0)
        {
            var (p, q) = removed.Dequeue();
            foreach (var edge in leftIn[p])
            foreach (var source in rightIn[(q, edge.Trigger)])
                if (relation.Remove((edge.Origin, source))) removed.Enqueue((edge.Origin, source));
        }
        return relation;
    }

    /// <summary>Checks whether the right initial state simulates the left initial state.</summary>
    /// <param name="lhs">The automaton to simulate.</param>
    /// <param name="rhs">The proposed simulator.</param>
    /// <param name="preserveMarking">Require left marking to imply right marking.</param>
    /// <returns>True exactly when the initial pair belongs to the preorder; false if either state is absent.</returns>
    /// <remarks>Only obligations reachable from the initial pair are needed on deterministic inputs.</remarks>
    /// <exception cref="ArgumentNullException">An automaton is null.</exception>
    public static bool IsSimulatedBy(DFA lhs, DFA rhs, bool preserveMarking = true)
    {
        if (lhs is null) throw new ArgumentNullException(nameof(lhs));
        if (rhs is null) throw new ArgumentNullException(nameof(rhs));
        if (lhs.InitialState is null || rhs.InitialState is null) return false;
        var moves = lhs.Transitions.ToLookup(t => t.Origin);
        var match = rhs.Transitions.ToDictionary(t => (t.Origin, t.Trigger), t => t.Destination);
        var seen = new HashSet<(AbstractState, AbstractState)>();
        var pending = new Stack<(AbstractState, AbstractState)>();
        pending.Push((lhs.InitialState, rhs.InitialState));
        while (pending.Count != 0)
        {
            var (p, q) = pending.Pop();
            if (!seen.Add((p, q))) continue;
            if (preserveMarking && p.IsMarked && !q.IsMarked) return false;
            foreach (var t in moves[p])
            {
                if (!match.TryGetValue((q, t.Trigger), out var target)) return false;
                pending.Push((t.Destination, target));
            }
        }
        return true;
    }

    private sealed class Refinement
    {
        private readonly HashSet<AbstractEvent> _silent;
        private readonly List<AbstractState> _states = new();
        private readonly List<(int From, AbstractEvent Label, int To)> _edges = new();

        internal Refinement(IEnumerable<AbstractEvent> silentEvents)
        {
            if (silentEvents is null) throw new ArgumentNullException(nameof(silentEvents));
            _silent = new HashSet<AbstractEvent>(silentEvents);
        }

        internal int Add(DFA dfa)
        {
            var ids = new Dictionary<AbstractState, int>();
            foreach (var state in dfa.States)
            {
                ids.Add(state, _states.Count);
                _states.Add(state);
            }
            foreach (var (from, label, to) in dfa.Transitions)
                _edges.Add((ids[from], _silent.Contains(label) ? null : label, ids[to]));
            return dfa.InitialState is null ? -1 : ids[dfa.InitialState];
        }

        internal IReadOnlyList<IReadOnlyList<AbstractState>> Partition(bool preserveMarking)
        {
            var blocks = Refine(preserveMarking);
            return Enumerable.Range(0, blocks.Length).GroupBy(i => blocks[i], i => _states[i])
                .Select(g => (IReadOnlyList<AbstractState>)g.ToArray()).ToArray();
        }

        internal int[] Refine(bool preserveMarking)
        {
            var states = Enumerable.Range(0, _states.Count).ToArray();
            var block = _states.Select(s => preserveMarking && s.IsMarked ? 1 : 0).ToArray();
            var comparer = HashSet<(AbstractEvent, int)>.CreateSetComparer();
            while (true)
            {
                // An exit is a visible action (including a visible loop), or a tau
                // crossing a block boundary. Only inert predecessors inherit exits.
                var exits = states.Select(_ => new HashSet<(AbstractEvent, int)>()).ToArray();
                var predecessors = states.Select(_ => new List<int>()).ToArray();
                var bottom = states.Select(_ => true).ToArray();
                foreach (var (from, label, to) in _edges)
                {
                    if (label is null && block[from] == block[to])
                    {
                        if (from == to) continue;
                        predecessors[to].Add(from);
                        bottom[from] = false;
                    }
                    else exits[from].Add((label, block[to]));
                }

                // Bottom states have complete signatures immediately. Also seed direct
                // exits elsewhere: an inert cycle need not contain any bottom state.
                var pending = new Queue<(int State, (AbstractEvent, int) Exit)>();
                foreach (var i in states.Where(i => bottom[i]).Concat(states.Where(i => !bottom[i])))
                    foreach (var exit in exits[i]) pending.Enqueue((i, exit));
                while (pending.Count != 0)
                {
                    var (state, exit) = pending.Dequeue();
                    foreach (var p in predecessors[state])
                        if (exits[p].Add(exit)) pending.Enqueue((p, exit));
                }

                // Split only; a newly non-inert tau must be reconsidered next round.
                var count = 0;
                var changed = false;
                foreach (var group in states.GroupBy(i => block[i]))
                {
                    var start = count;
                    foreach (var part in group.GroupBy(i => exits[i], comparer))
                    {
                        foreach (var i in part) block[i] = count;
                        ++count;
                    }
                    changed |= count > start + 1;
                }
                if (!changed) return block;
            }
        }
    }
}

/// <summary>Instance access to branching equivalence and strong simulation.</summary>
/// <remarks>See <see cref="BranchingBisimulationAlgorithms"/> for definitions and references.</remarks>
public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>Computes the branching equivalence classes of this DFA.</summary>
    /// <param name="silentEvents">Events interpreted as tau.</param>
    /// <param name="preserveMarking">Require identical markings.</param>
    /// <returns>The coarsest branching partition of all states.</returns>
    /// <remarks>Includes states unreachable from the initial state.</remarks>
    /// <exception cref="ArgumentNullException">The silent-event sequence is null.</exception>
    public IReadOnlyList<IReadOnlyList<AbstractState>> ComputeBranchingBisimulationPartition(
        IEnumerable<AbstractEvent> silentEvents, bool preserveMarking = true) =>
        BranchingBisimulationAlgorithms.ComputeBranchingBisimulationPartition(this, silentEvents, preserveMarking);

    /// <summary>Forms the branching bisimulation quotient of this DFA.</summary>
    /// <param name="silentEvents">Events interpreted as tau.</param>
    /// <param name="preserveMarking">Require identical markings.</param>
    /// <returns>The quotient NFA without inert silent loops.</returns>
    /// <remarks>Each block containing a marked state is marked.</remarks>
    /// <exception cref="ArgumentNullException">The silent-event sequence is null.</exception>
    /// <exception cref="ArgumentException">This DFA lacks an initial state.</exception>
    public NFA BranchingBisimulationQuotient(IEnumerable<AbstractEvent> silentEvents, bool preserveMarking = true) =>
        BranchingBisimulationAlgorithms.BranchingBisimulationQuotient(this, silentEvents, preserveMarking);

    /// <summary>Compares the initial states for branching bisimilarity.</summary>
    /// <param name="other">The automaton to compare.</param>
    /// <param name="silentEvents">Events interpreted as tau.</param>
    /// <param name="preserveMarking">Require identical markings.</param>
    /// <returns>True if the initial states are branching bisimilar.</returns>
    /// <remarks>Silent divergence is ignored.</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">Either DFA lacks an initial state.</exception>
    public bool IsBranchingBisimilar(DFA other, IEnumerable<AbstractEvent> silentEvents, bool preserveMarking = true) =>
        BranchingBisimulationAlgorithms.IsBranchingBisimilar(this, other, silentEvents, preserveMarking);

    /// <summary>Computes the greatest simulation relation into another automaton.</summary>
    /// <param name="rhs">The proposed simulator.</param>
    /// <param name="preserveMarking">Require left marking to imply right marking.</param>
    /// <returns>All pairs in the simulation relation.</returns>
    /// <remarks>Every event is visible for strong simulation.</remarks>
    /// <exception cref="ArgumentNullException">The simulator is null.</exception>
    public IReadOnlyCollection<(AbstractState Left, AbstractState Right)> ComputeSimulationPreorder(
        DFA rhs, bool preserveMarking = true) =>
        BranchingBisimulationAlgorithms.ComputeSimulationPreorder(this, rhs, preserveMarking);

    /// <summary>Tests whether another DFA simulates this one.</summary>
    /// <param name="rhs">The proposed simulator.</param>
    /// <param name="preserveMarking">Require left marking to imply right marking.</param>
    /// <returns>True when the initial pair belongs to the greatest simulation.</returns>
    /// <remarks>Additional actions of the simulator are allowed.</remarks>
    /// <exception cref="ArgumentNullException">The simulator is null.</exception>
    public bool IsSimulatedBy(DFA rhs, bool preserveMarking = true) =>
        BranchingBisimulationAlgorithms.IsSimulatedBy(this, rhs, preserveMarking);
}
