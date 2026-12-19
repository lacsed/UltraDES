#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UltraDES.PetriNets.Behaviour;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

/// <summary>Configures bounded Petri net diagnosability verification.</summary>
/// <remarks>The limit applies to the verifier of Cabasino et al. (2012), not to either plant in isolation.</remarks>
public sealed class PetriDiagnosabilityOptions
{
    /// <summary>Creates options with the default state limit and no initial marking override.</summary>
    /// <remarks>Each class is checked separately as in Cabasino et al. (2012).</remarks>
    public PetriDiagnosabilityOptions() { }

    /// <summary>Gets or sets the maximum number of distinct verifier states per fault class.</summary>
    /// <value>A positive integer, initially 1,000,000, including the initial pair.</value>
    /// <remarks>Exceeding this bound interrupts the twin-plant search (Jiang et al., 2001) without a verdict.</remarks>
    public int MaxVerifierStates { get; set; } = 1_000_000;

    /// <summary>Gets or sets the initial marking for a bare <see cref="PetriNet"/> when no marking is supplied.</summary>
    /// <value>A finite marking, or <c>null</c> for zero tokens everywhere.</value>
    /// <remarks>An explicit marking or a labelled net's marking always determines both copies (Cabasino et al., 2012).</remarks>
    public Marking? InitialMarking { get; set; }
}

/// <summary>Two executable firing sequences with matching observations and repeatable cycles.</summary>
/// <remarks>
/// Repeating the cycles equally often gives arbitrarily long ambiguous continuations after a fault,
/// violating the finite-delay criterion of Sampath et al. (1995). Only the faulty run must progress.
/// </remarks>
public sealed class PetriDiagnosabilityWitness
{
    internal PetriDiagnosabilityWitness(
        List<Transition> normalPrefix, List<Transition> normalCycle,
        List<Transition> faultyPrefix, List<Transition> faultyCycle,
        List<AbstractEvent> sharedPrefix, List<AbstractEvent> sharedCycle)
    {
        NormalPrefix = normalPrefix.AsReadOnly();
        NormalCycle = normalCycle.AsReadOnly();
        FaultyPrefix = faultyPrefix.AsReadOnly();
        FaultyCycle = faultyCycle.AsReadOnly();
        SharedObservablePrefix = sharedPrefix.AsReadOnly();
        SharedObservableCycle = sharedCycle.AsReadOnly();
    }

    /// <summary>Gets the normal firing sequence from the initial marking to the cycle.</summary>
    /// <remarks>It excludes the checked class, not other classes (Cabasino et al., 2012).</remarks>
    public IReadOnlyList<Transition> NormalPrefix { get; }

    /// <summary>Gets the normal cycle, returning to the marking reached by <see cref="NormalPrefix"/>.</summary>
    /// <remarks>This fault-free sequence can be empty for silent faulty progress (Sampath et al., 1995).</remarks>
    public IReadOnlyList<Transition> NormalCycle { get; }

    /// <summary>Gets the faulty firing sequence from the initial marking to the cycle.</summary>
    /// <remarks>It includes at least one occurrence of the checked class (Sampath et al., 1995).</remarks>
    public IReadOnlyList<Transition> FaultyPrefix { get; }

    /// <summary>Gets the nonempty cycle returning to the marking reached by <see cref="FaultyPrefix"/>.</summary>
    /// <remarks>Repetition makes the post-fault delay unbounded (Sampath et al., 1995).</remarks>
    public IReadOnlyList<Transition> FaultyCycle { get; }

    /// <summary>Gets the common sequence of non-silent event labels of both prefixes.</summary>
    /// <remarks>Only synchronized firings contribute labels (Jiang et al., 2001).</remarks>
    public IReadOnlyList<AbstractEvent> SharedObservablePrefix { get; }

    /// <summary>Gets the common sequence of non-silent event labels of both cycles.</summary>
    /// <remarks>This projection is empty on an entirely silent verifier cycle (Cabasino et al., 2012).</remarks>
    public IReadOnlyList<AbstractEvent> SharedObservableCycle { get; }
}

/// <summary>Reports the diagnosability of one named fault class.</summary>
/// <remarks>Normality is relative to this class alone (Sampath et al., 1995).</remarks>
public sealed class FaultClassDiagnosabilityResult
{
    internal FaultClassDiagnosabilityResult(string className, int verifierStateCount, PetriDiagnosabilityWitness? witness)
    {
        ClassName = className;
        VerifierStateCount = verifierStateCount;
        Witness = witness;
    }

    /// <summary>Gets the checked class name, or <c>F</c> for the single-class overloads.</summary>
    /// <remarks>Identifies the fault type in the sense of Sampath et al. (1995).</remarks>
    public string ClassName { get; }

    /// <summary>Gets whether this class is diagnosable with finite delay.</summary>
    /// <remarks>Delay counts faulty-copy firings, including silent firings (Sampath et al., 1995).</remarks>
    public bool IsDiagnosable => Witness is null;

    /// <summary>Gets the number of distinct reachable verifier states for this class.</summary>
    /// <remarks>The fault flag distinguishes otherwise identical marking pairs (Jiang et al., 2001).</remarks>
    public int VerifierStateCount { get; }

    /// <summary>Gets a counterexample, or <c>null</c> if this class is diagnosable.</summary>
    /// <remarks>The two runs are projections of one verifier path and cycle (Cabasino et al., 2012).</remarks>
    public PetriDiagnosabilityWitness? Witness { get; }
}

/// <summary>Reports the overall and per-class verdicts for a bounded Petri net.</summary>
/// <remarks>Diagnosability requires finite detection delay for every fault class (Sampath et al., 1995).</remarks>
public sealed class PetriDiagnosabilityResult
{
    internal PetriDiagnosabilityResult(SortedDictionary<string, FaultClassDiagnosabilityResult> results)
    {
        ClassResults = new ReadOnlyDictionary<string, FaultClassDiagnosabilityResult>(results);
        Witness = results.Values.FirstOrDefault(result => !result.IsDiagnosable)?.Witness;
    }

    /// <summary>Gets whether all supplied fault classes are diagnosable.</summary>
    /// <remarks>An empty set of classes satisfies the criterion vacuously (Sampath et al., 1995).</remarks>
    public bool IsDiagnosable => Witness is null;

    /// <summary>Gets the results by ordinal class name, with key <c>F</c> for a single unnamed class.</summary>
    /// <remarks>Each entry uses an independent verifier (Cabasino et al., 2012).</remarks>
    public IReadOnlyDictionary<string, FaultClassDiagnosabilityResult> ClassResults { get; }

    /// <summary>Gets the first counterexample in ordinal class order, or <c>null</c> if all classes pass.</summary>
    /// <remarks>One indeterminate cycle suffices to refute diagnosability (Sampath et al., 1995).</remarks>
    public PetriDiagnosabilityWitness? Witness { get; }
}

/// <summary>Checks finite-delay diagnosability directly on the reachable twin markings of a bounded Petri net.</summary>
/// <remarks>
/// <para>The normal copy omits the checked class. Both copies synchronize on equal non-silent events;
/// silent transitions fire independently. A reachable post-fault cycle refutes diagnosability exactly
/// when it advances the faulty copy. In a finite verifier, arbitrarily many faulty-copy firings must
/// repeat a state with such a firing in between. Conversely, that cycle can be repeated indefinitely.</para>
/// <para>References: M. Sampath et al., "Diagnosability of discrete-event systems", IEEE TAC, 1995;
/// S. Jiang et al., "A polynomial algorithm for testing diagnosability of discrete-event systems", IEEE TAC,
/// 2001; M. P. Cabasino, A. Giua, S. Lafortune and C. Seatzu, "A new approach for diagnosability analysis
/// of Petri nets using verifier nets", IEEE TAC, 2012.</para>
/// </remarks>
public static class PetriDiagnosabilityVerifier
{
    /// <summary>Checks a single fault class with observations identified by transition alias.</summary>
    /// <param name="net">A bounded net without an intrinsic marking.</param>
    /// <param name="observableTransitions">Transitions observed individually; all others are silent.</param>
    /// <param name="faultTransitions">Transitions of the checked class.</param>
    /// <param name="options">Initial marking and state limit. The default marking is all zero.</param>
    /// <returns>The verdict and any counterexample for class <c>F</c>.</returns>
    /// <remarks>Both copies start at the same marking (Cabasino et al., 2012).</remarks>
    public static PetriDiagnosabilityResult CheckDiagnosability(this PetriNet net,
        IEnumerable<Transition> observableTransitions, IEnumerable<Transition> faultTransitions,
        PetriDiagnosabilityOptions? options = null) =>
        net.CheckDiagnosability(options?.InitialMarking ?? Marking.Of(), observableTransitions, faultTransitions, options);

    /// <summary>Checks named classes with observations identified by transition alias.</summary>
    /// <param name="net">A bounded net without an intrinsic marking.</param>
    /// <param name="observableTransitions">Transitions observed individually; all others are silent.</param>
    /// <param name="faultClasses">Class names and corresponding sets of fault transitions.</param>
    /// <param name="options">Initial marking and per-class state limit. The default marking is all zero.</param>
    /// <returns>All class verdicts and their conjunction.</returns>
    /// <remarks>Classes may overlap and are checked independently (Sampath et al., 1995).</remarks>
    public static PetriDiagnosabilityResult CheckDiagnosability(this PetriNet net,
        IEnumerable<Transition> observableTransitions, IReadOnlyDictionary<string, IEnumerable<Transition>> faultClasses,
        PetriDiagnosabilityOptions? options = null) =>
        net.CheckDiagnosability(options?.InitialMarking ?? Marking.Of(), observableTransitions, faultClasses, options);

    /// <summary>Checks a single fault class from an explicit initial marking.</summary>
    /// <param name="net">The bounded net to check.</param>
    /// <param name="m0">The finite initial marking of both copies.</param>
    /// <param name="observableTransitions">Transitions observed individually; all others are silent.</param>
    /// <param name="faultTransitions">Transitions of the checked class.</param>
    /// <param name="options">Optional state limit; <paramref name="m0"/> takes precedence.</param>
    /// <returns>The verdict and any counterexample for class <c>F</c>.</returns>
    /// <remarks>Observable transitions synchronize by identity (Jiang et al., 2001).</remarks>
    public static PetriDiagnosabilityResult CheckDiagnosability(this PetriNet net, Marking m0,
        IEnumerable<Transition> observableTransitions, IEnumerable<Transition> faultTransitions,
        PetriDiagnosabilityOptions? options = null) =>
        Label(net, m0, observableTransitions).CheckDiagnosability(faultTransitions, options);

    /// <summary>Checks named fault classes from an explicit initial marking.</summary>
    /// <param name="net">The bounded net to check.</param>
    /// <param name="m0">The finite initial marking of both copies.</param>
    /// <param name="observableTransitions">Transitions observed individually; all others are silent.</param>
    /// <param name="faultClasses">Class names and corresponding sets of fault transitions.</param>
    /// <param name="options">Optional per-class state limit; <paramref name="m0"/> takes precedence.</param>
    /// <returns>All class verdicts and their conjunction.</returns>
    /// <remarks>Witness observations use controllable events named by transition alias (Jiang et al., 2001).</remarks>
    public static PetriDiagnosabilityResult CheckDiagnosability(this PetriNet net, Marking m0,
        IEnumerable<Transition> observableTransitions, IReadOnlyDictionary<string, IEnumerable<Transition>> faultClasses,
        PetriDiagnosabilityOptions? options = null) =>
        Label(net, m0, observableTransitions).CheckDiagnosability(faultClasses, options);

    /// <summary>Checks one class from the all-zero marking of an unmarked net.</summary>
    /// <param name="net">The bounded net to check.</param>
    /// <param name="observableTransitions">Transitions observed individually.</param>
    /// <param name="faultTransitions">Transitions of the checked class.</param>
    /// <param name="witness">An ambiguous pair of runs on failure, otherwise <c>null</c>.</param>
    /// <returns>Whether the class is diagnosable.</returns>
    /// <remarks>Use the marking overload for a nonzero initial marking (Cabasino et al., 2012).</remarks>
    public static bool IsDiagnosable(this PetriNet net, IEnumerable<Transition> observableTransitions,
        IEnumerable<Transition> faultTransitions, out PetriDiagnosabilityWitness? witness) =>
        net.IsDiagnosable(Marking.Of(), observableTransitions, faultTransitions, out witness);

    /// <summary>Checks one fault class from a supplied marking and returns a counterexample on failure.</summary>
    /// <param name="net">The bounded net to check.</param>
    /// <param name="m0">The finite initial marking of both copies.</param>
    /// <param name="observableTransitions">Transitions observed individually.</param>
    /// <param name="faultTransitions">Transitions of the checked class.</param>
    /// <param name="witness">An ambiguous pair of runs on failure, otherwise <c>null</c>.</param>
    /// <returns>Whether the class is diagnosable.</returns>
    /// <remarks>The counterexample witnesses unbounded detection delay (Sampath et al., 1995).</remarks>
    public static bool IsDiagnosable(this PetriNet net, Marking m0, IEnumerable<Transition> observableTransitions,
        IEnumerable<Transition> faultTransitions, out PetriDiagnosabilityWitness? witness)
    {
        var result = net.CheckDiagnosability(m0, observableTransitions, faultTransitions);
        witness = result.Witness;
        return result.IsDiagnosable;
    }

    /// <summary>Checks a fault class under a possibly non-injective event labelling.</summary>
    /// <param name="labeledNet">A bounded labelled net with its initial marking.</param>
    /// <param name="faultTransitions">Transitions of the checked class.</param>
    /// <param name="options">Optional verifier state limit.</param>
    /// <returns>The verdict and any counterexample for class <c>F</c>.</returns>
    /// <remarks>Equal events synchronize even on different transitions (Cabasino et al., 2012).</remarks>
    public static PetriDiagnosabilityResult CheckDiagnosability(this LabeledPetriNet labeledNet,
        IEnumerable<Transition> faultTransitions, PetriDiagnosabilityOptions? options = null)
    {
        if (faultTransitions is null) throw new ArgumentNullException(nameof(faultTransitions));
        return labeledNet.CheckDiagnosability(
            new Dictionary<string, IEnumerable<Transition>> { ["F"] = faultTransitions }, options);
    }

    /// <summary>Checks each named fault class under the supplied event labelling.</summary>
    /// <param name="labeledNet">A bounded labelled net. Final markings do not restrict generated runs.</param>
    /// <param name="faultClasses">Nonempty names mapped to possibly overlapping or empty transition sets.</param>
    /// <param name="options">Optional per-class verifier state limit.</param>
    /// <returns>All class verdicts and their conjunction.</returns>
    /// <exception cref="ArgumentNullException">The net or class dictionary is null.</exception>
    /// <exception cref="ArgumentException">A class name, transition collection or transition is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The state limit is less than one.</exception>
    /// <exception cref="StateSpaceLimitExceededException">A verifier exceeds the configured state limit.</exception>
    /// <remarks>As in Cabasino et al. (2012), silent transitions interleave freely. A labelled fault
    /// must synchronize with a non-fault transition carrying the same event to remain ambiguous.</remarks>
    public static PetriDiagnosabilityResult CheckDiagnosability(this LabeledPetriNet labeledNet,
        IReadOnlyDictionary<string, IEnumerable<Transition>> faultClasses, PetriDiagnosabilityOptions? options = null)
    {
        if (labeledNet is null) throw new ArgumentNullException(nameof(labeledNet));
        if (faultClasses is null) throw new ArgumentNullException(nameof(faultClasses));
        int limit = (options ?? new PetriDiagnosabilityOptions()).MaxVerifierStates;
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxVerifierStates must be positive.");

        var index = new BehaviourNetIndex(labeledNet.Net);
        var labels = index.Transitions.Select(labeledNet.Label).ToArray();
        var groups = Enumerable.Range(0, labels.Length).ToLookup(t => labels[t]);
        var results = new SortedDictionary<string, FaultClassDiagnosabilityResult>(StringComparer.Ordinal);
        foreach (var pair in faultClasses.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrEmpty(pair.Key) || pair.Value is null)
                throw new ArgumentException("Each class needs a name and a transition collection.", nameof(faultClasses));
            var faults = new bool[labels.Length];
            foreach (var transition in pair.Value)
            {
                if (transition is null || !index.TransitionToIndex.TryGetValue(transition, out int t))
                    throw new ArgumentException($"Invalid fault transition in class '{pair.Key}'.", nameof(faultClasses));
                faults[t] = true;
            }

            var verifier = new Verifier(index, labels, groups, faults, limit);
            results.Add(pair.Key, verifier.Check(pair.Key, labeledNet.InitialMarking));
        }
        return new PetriDiagnosabilityResult(results);
    }

    private static LabeledPetriNet Label(PetriNet net, Marking m0, IEnumerable<Transition> observableTransitions)
    {
        if (net is null) throw new ArgumentNullException(nameof(net));
        if (m0 is null) throw new ArgumentNullException(nameof(m0));
        if (observableTransitions is null) throw new ArgumentNullException(nameof(observableTransitions));
        var observable = new HashSet<Transition>(observableTransitions);
        if (observable.Contains(null!) || !observable.IsSubsetOf(net.Transitions))
            throw new ArgumentException("Observable transitions must belong to the net.", nameof(observableTransitions));
        return net.ToLabeledPetriNet(m0, t => observable.Contains(t)
            ? new Event(t.Alias, Controllability.Controllable) : null);
    }

    private sealed class Verifier
    {
        private const int Idle = -1;
        private readonly BehaviourNetIndex _index;
        private readonly AbstractEvent[] _labels;
        private readonly ILookup<AbstractEvent, int> _groups;
        private readonly bool[] _faults;
        private readonly int _limit;

        // Intern immutable firing vectors by contents, so tuple keys can compare the arrays by identity.
        private readonly Dictionary<uint[], uint[]> _markings = new(BehaviourNetIndex.FiniteVectorEqualityComparer.Instance);
        private readonly Dictionary<(uint[], uint[], bool), int> _ids = new();
        private readonly List<(uint[] Normal, uint[] Faulty, bool Failed)> _states = new();
        private readonly List<(int Source, int Move)> _parents = new();
        private readonly List<(int Normal, int Faulty)> _moves = new();
        private readonly List<(int Move, int Target)[]> _edges = new();

        internal Verifier(BehaviourNetIndex index, AbstractEvent[] labels, ILookup<AbstractEvent, int> groups,
            bool[] faults, int limit)
        {
            _index = index;
            _labels = labels;
            _groups = groups;
            _faults = faults;
            _limit = limit;
        }

        internal FaultClassDiagnosabilityResult Check(string name, Marking m0)
        {
            var initial = _index.ToFiniteVector(m0);
            _markings.Add(initial, initial);
            Discover(initial, initial, false, -1, -1);
            // Appending new pairs to the list gives breadth-first discovery and a shortest prefix tree.
            for (int source = 0; source < _states.Count; source++)
                Expand(source);

            var component = BehaviourScc.Compute(_states.Count, _edges.ToArray()).VertexToScc;
            for (int source = 0; source < _states.Count; source++)
            {
                if (!_states[source].Failed) continue;
                foreach (var (move, target) in _edges[source])
                {
                    // An internal edge has a return path, including the empty path for a self-loop.
                    // A normal-only loop cannot increase the delay measured in faulty firings.
                    if (_moves[move].Faulty == Idle || component[source] != component[target]) continue;
                    var witness = Witness(source, move, target, component);
                    return new FaultClassDiagnosabilityResult(name, _states.Count, witness);
                }
            }
            return new FaultClassDiagnosabilityResult(name, _states.Count, null);
        }

        private int Discover(uint[] normal, uint[] faulty, bool failed, int source, int move)
        {
            var state = (normal, faulty, failed);
            if (_ids.TryGetValue(state, out int id)) return id;
            if (_states.Count >= _limit) throw new StateSpaceLimitExceededException(_limit);
            id = _states.Count;
            _ids.Add(state, id);
            _states.Add(state);
            _parents.Add((source, move));
            return id;
        }

        private uint[] Fire(uint[] marking, int transition)
        {
            if (transition == Idle) return marking;
            var next = _index.FireFinite(marking, transition);
            if (_markings.TryGetValue(next, out var existing)) return existing;
            _markings.Add(next, next);
            return next;
        }

        private void Expand(int source)
        {
            var (normal, faulty, failed) = _states[source];
            var outgoing = new List<(int Move, int Target)>();

            void Add(int n, int f)
            {
                int move = _moves.Count;
                _moves.Add((n, f));
                int target = Discover(Fire(normal, n), Fire(faulty, f),
                    failed || (f != Idle && _faults[f]), source, move);
                outgoing.Add((move, target));
            }

            foreach (int t in _groups[Epsilon.EpsilonEvent])
            {
                if (!_faults[t] && _index.IsEnabledFinite(normal, t)) Add(t, Idle);
                if (_index.IsEnabledFinite(faulty, t)) Add(Idle, t);
            }

            for (int n = 0; n < _labels.Length; n++)
            {
                if (_faults[n] || _labels[n].Equals(Epsilon.EpsilonEvent) || !_index.IsEnabledFinite(normal, n))
                    continue;
                foreach (int f in _groups[_labels[n]])
                    if (_index.IsEnabledFinite(faulty, f)) Add(n, f);
            }
            _edges.Add(outgoing.ToArray());
        }

        private PetriDiagnosabilityWitness Witness(int source, int move, int target, int[] component)
        {
            var prefix = new Stack<int>();
            for (int v = source; v != 0; v = _parents[v].Source)
                prefix.Push(_parents[v].Move);

            var cycle = ReturnPath(target, source, component);
            cycle.Push(move);
            var before = Project(prefix);
            var repeat = Project(cycle);
            return new PetriDiagnosabilityWitness(before.Normal, repeat.Normal, before.Faulty, repeat.Faulty,
                before.Observations, repeat.Observations);
        }

        private Stack<int> ReturnPath(int start, int end, int[] component)
        {
            var path = new Stack<int>();
            if (start == end) return path;

            var parents = new Dictionary<int, (int Source, int Move)> { [start] = (-1, -1) };
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int source = queue.Dequeue();
                foreach (var (move, target) in _edges[source])
                {
                    if (component[target] != component[start] || parents.ContainsKey(target)) continue;
                    parents.Add(target, (source, move));
                    if (target == end)
                    {
                        for (int v = end; v != start; v = parents[v].Source)
                            path.Push(parents[v].Move);
                        return path;
                    }
                    queue.Enqueue(target);
                }
            }
            throw new InvalidOperationException("No return path inside a strongly connected component.");
        }

        private (List<Transition> Normal, List<Transition> Faulty, List<AbstractEvent> Observations)
            Project(IEnumerable<int> path)
        {
            var normal = new List<Transition>();
            var faulty = new List<Transition>();
            var observations = new List<AbstractEvent>();
            foreach (int move in path)
            {
                var (n, f) = _moves[move];
                if (n != Idle) normal.Add(_index.Transitions[n]);
                if (f != Idle) faulty.Add(_index.Transitions[f]);
                if (n != Idle && f != Idle) observations.Add(_labels[n]);
            }
            return (normal, faulty, observations);
        }
    }
}
