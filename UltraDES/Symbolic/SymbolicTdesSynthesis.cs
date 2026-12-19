using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltraDES.Timed;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Symbolic;

/// <summary>Represents a symbolic timed supervisor, its component encoding and its event relations.</summary>
/// <remarks>
/// B. A. Brandin and W. M. Wonham, “Supervisory Control of Timed Discrete-Event Systems”, IEEE Transactions
/// on Automatic Control 39(2), 1994, pp. 329–342. Forcibility and prohibitibility are independent.
/// All BDD handles are borrowed from this supervisor; do not release them. As with <see cref="BddManager"/>,
/// access the supervisor and its manager from only one thread at a time.
/// </remarks>
public sealed class SymbolicTdesSupervisor
{
    private readonly SymbolicSynthesisEngine _encoding;
    private readonly int[] _guards;

    internal SymbolicTdesSupervisor(SymbolicSynthesisEngine encoding, BddManager manager, DFA[] automata,
        AbstractEvent[] events, HashSet<AbstractEvent> forcible, AbstractEvent tick, int[] plant, int[] spec,
        int[] guards, int allowed, int reachable, SymbolicSynthesisStatistics statistics)
    {
        _encoding = encoding;
        Manager = manager;
        Automata = Array.AsReadOnly(automata);
        Events = Array.AsReadOnly(events);
        ForcibleEvents = Array.AsReadOnly(forcible.ToArray());
        TickEvent = tick;
        PlantTransitionBdds = Array.AsReadOnly(plant);
        SpecificationTransitionBdds = Array.AsReadOnly(spec);
        _guards = guards;
        SupervisorBdd = allowed;
        ReachableStatesBdd = reachable;
        Statistics = statistics;
    }

    /// <summary>Gets the manager owning the interleaved current (even) and next (odd) variables.</summary>
    public BddManager Manager { get; }

    /// <summary>Gets the tuple order: timed plant DFAs followed by specification DFAs, each in input order.</summary>
    public IReadOnlyList<DFA> Automata { get; }

    /// <summary>Gets the full alphabet, including events disabled everywhere, in relation index order.</summary>
    public IReadOnlyList<AbstractEvent> Events { get; }

    /// <summary>Gets the activity events eligible to preempt the clock when enabled under supervision.</summary>
    public IReadOnlyCollection<AbstractEvent> ForcibleEvents { get; }

    /// <summary>Gets the global event representing one unit of elapsed time.</summary>
    public AbstractEvent TickEvent { get; }

    /// <summary>Gets plant relations indexed by <see cref="Events"/>; a specification-only event has false relation.</summary>
    /// <remarks>Each relation mentions only participating components. All other components retain their state.</remarks>
    public IReadOnlyList<int> PlantTransitionBdds { get; }

    /// <summary>Gets specification relations indexed by <see cref="Events"/>; true denotes no restriction.</summary>
    /// <remarks>As in the plant, components outside the event alphabet do not move.</remarks>
    public IReadOnlyList<int> SpecificationTransitionBdds { get; }

    /// <summary>Gets the greatest safe, timed-controllable predicate on the reachable uncontrolled product.</summary>
    /// <remarks>By default every retained tuple can reach a jointly marked tuple inside this predicate.</remarks>
    public int SupervisorBdd { get; }

    /// <summary>Gets the subset of <see cref="SupervisorBdd"/> reachable after control is applied.</summary>
    public int ReachableStatesBdd { get; }

    /// <summary>Gets the exact number of reachable closed-loop tuples, without explicit enumeration.</summary>
    public BigInteger ReachableStateCount => Statistics.ReachableStates;

    /// <summary>Gets whether no admissible initial tuple exists.</summary>
    public bool IsEmpty => ReachableStatesBdd == BddManager.False;

    /// <summary>Gets a fresh initial tuple in <see cref="Automata"/> order, or null for an empty supervisor.</summary>
    public AbstractState[] InitialState => IsEmpty ? null : _encoding.TimedInitialTuple();

    /// <summary>Gets variable ordering, fixed-point, memory, image and reachability statistics.</summary>
    public SymbolicSynthesisStatistics Statistics { get; }

    /// <summary>Tests membership in the synthesized predicate.</summary>
    /// <param name="state">One local state per component in <see cref="Automata"/> order.</param>
    /// <returns>True if the tuple survived the timed controllability and optional nonblocking fixed point.</returns>
    /// <remarks>An allowed tuple can become inaccessible when an earlier transition is disabled.</remarks>
    /// <exception cref="ArgumentNullException">The tuple or a local state is null.</exception>
    /// <exception cref="ArgumentException">The tuple length or a component state is invalid.</exception>
    public bool IsStateAllowed(IReadOnlyList<AbstractState> state) =>
        Manager.Evaluate(SupervisorBdd, _encoding.EncodeTimedTuple(state));

    /// <summary>Returns the events enabled under supervision, in alphabet order.</summary>
    /// <param name="state">One local state per component in <see cref="Automata"/> order.</param>
    /// <returns>The enabled events, or an empty list for a forbidden tuple.</returns>
    /// <remarks>Tick, like each activity, must lead to another allowed tuple.</remarks>
    /// <exception cref="ArgumentNullException">The tuple or a local state is null.</exception>
    /// <exception cref="ArgumentException">The tuple length or a component state is invalid.</exception>
    public IReadOnlyList<AbstractEvent> GetEnabledEvents(IReadOnlyList<AbstractState> state)
    {
        var assignment = _encoding.EncodeTimedTuple(state);
        return Events.Where((_, e) => Manager.Evaluate(_guards[e], assignment)).ToArray();
    }

    /// <summary>Materializes the reachable supervised timed transition graph.</summary>
    /// <param name="name">Name of the returned automaton.</param>
    /// <returns>A DFA with the full alphabet, including disabled events, or a zero-state DFA.</returns>
    /// <remarks>Only this conversion enumerates the product. A compound state is marked exactly when all
    /// its components are marked. Structural keys keep distinct tuples with identical display names separate.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The state count exceeds the explicit indexing range.</exception>
    public DFA ToExplicitDfa(string name = "SymbolicTdesSupervisor")
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        if (IsEmpty) return new DFA(Array.Empty<Transition>(), new State("<empty>"), name, Events).Trim;
        if (ReachableStateCount > int.MaxValue)
            throw new InvalidOperationException("The supervisor exceeds the explicit DFA state index range.");

        var states = new Dictionary<CompoundState, State>();
        var queue = new Queue<CompoundState>();
        State Intern(CompoundState tuple)
        {
            if (states.TryGetValue(tuple, out var state)) return state;
            // The explicit DFA has one component. Keep compound keys internal so that
            // TransitionFunction does not unpack them as several component states.
            state = new State($"{states.Count}:{tuple}", tuple.Marking);
            states.Add(tuple, state);
            queue.Enqueue(tuple);
            return state;
        }

        var initial = Intern(new CompoundState(InitialState));
        var transitions = new List<Transition>();
        while (queue.Count != 0)
        {
            var source = queue.Dequeue();
            var origin = states[source];
            var assignment = _encoding.EncodeTimedTuple(source.S);
            for (var e = 0; e < Events.Count; e++)
            {
                if (!Manager.Evaluate(_guards[e], assignment)) continue;
                var target = Intern(_encoding.TimedSuccessor(source.S, e));
                transitions.Add(new Transition(origin, Events[e], target));
            }
        }
        return DFA.FromTransitionList(transitions, initial, name, Events);
    }
}

/// <summary>Computes supremal timed-controllable supervisors using event-partitioned BDDs.</summary>
/// <remarks>
/// B. A. Brandin and W. M. Wonham, “Supervisory Control of Timed Discrete-Event Systems”, IEEE Transactions
/// on Automatic Control 39(2), 1994, pp. 329–342; W. M. Wonham and K. Cai, “Supervisory Control of
/// Discrete-Event Systems”, Springer, 2019. An eligible forcible activity can preempt tick but cannot
/// suppress any other uncontrollable event. Exclusions constrain the candidate state predicate directly
/// in both application modes so that an excluded tick destination still admits preemption.
/// </remarks>
public static class SymbolicTdesSynthesis
{
    /// <summary>Synthesizes a supervisor for one activity graph and one specification.</summary>
    /// <param name="plant">Activity graph with bounds on every activity event.</param>
    /// <param name="specification">Deterministic language constraint.</param>
    /// <param name="forcibleEvents">Activities that can preempt tick; null means none.</param>
    /// <param name="tickEvent">Clock event, defaulting to <see cref="TdesSupervisoryControl.DefaultTick"/>.</param>
    /// <param name="options">BDD and synthesis settings; null selects nonblocking defaults.</param>
    /// <returns>The symbolic closed loop, possibly empty.</returns>
    /// <remarks>The local timers are expanded before constructing the symbolic product.</remarks>
    /// <exception cref="ArgumentNullException">A required argument or collection element is null.</exception>
    /// <exception cref="ArgumentException">A synthesis setting or state exclusion is invalid.</exception>
    /// <exception cref="InvalidOperationException">The timed graph cannot be constructed.</exception>
    public static SymbolicTdesSupervisor Synthesize(ActivityTransitionGraph plant, DFA specification,
        IEnumerable<AbstractEvent> forcibleEvents = null, AbstractEvent tickEvent = null,
        SymbolicSynthesisOptions options = null)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (specification == null) throw new ArgumentNullException(nameof(specification));
        return Synthesize(plant.ToTimedTransitionGraph(tickEvent), specification, forcibleEvents, tickEvent, options);
    }

    /// <summary>Synthesizes a supervisor for one timed DFA and one specification.</summary>
    /// <param name="tdesPlant">Timed transition graph including its clock transitions.</param>
    /// <param name="specification">Deterministic language constraint.</param>
    /// <param name="forcibleEvents">Activities that can preempt tick; null means none.</param>
    /// <param name="tickEvent">Clock event, defaulting to <see cref="TdesSupervisoryControl.DefaultTick"/>.</param>
    /// <param name="options">BDD and synthesis settings; null selects nonblocking defaults.</param>
    /// <returns>The symbolic closed loop, possibly empty.</returns>
    /// <remarks>Events outside the specification alphabet are unrestricted.</remarks>
    /// <exception cref="ArgumentNullException">A required argument or collection element is null.</exception>
    /// <exception cref="ArgumentException">A synthesis setting or state exclusion is invalid.</exception>
    public static SymbolicTdesSupervisor Synthesize(DFA tdesPlant, DFA specification,
        IEnumerable<AbstractEvent> forcibleEvents = null, AbstractEvent tickEvent = null,
        SymbolicSynthesisOptions options = null)
    {
        if (tdesPlant == null) throw new ArgumentNullException(nameof(tdesPlant));
        if (specification == null) throw new ArgumentNullException(nameof(specification));
        return Synthesize(new[] { tdesPlant }, new[] { specification }, forcibleEvents, tickEvent, options);
    }

    /// <summary>Synthesizes a supervisor for activity graphs sharing a global clock.</summary>
    /// <param name="plants">Nonempty collection of timed activity graphs.</param>
    /// <param name="specs">Specifications, possibly empty.</param>
    /// <param name="forcibleEvents">Activities that can preempt tick; null means none.</param>
    /// <param name="tickEvent">Common clock event, defaulting to <see cref="TdesSupervisoryControl.DefaultTick"/>.</param>
    /// <param name="options">BDD and synthesis settings; null selects nonblocking defaults.</param>
    /// <returns>The symbolic closed loop, possibly empty.</returns>
    /// <remarks>Only individual timed graphs are materialized. Shared events synchronize symbolically.</remarks>
    /// <exception cref="ArgumentNullException">A required collection or an element is null.</exception>
    /// <exception cref="ArgumentException">There are no plants or a synthesis setting is invalid.</exception>
    /// <exception cref="InvalidOperationException">A timed graph cannot be constructed.</exception>
    public static SymbolicTdesSupervisor Synthesize(IEnumerable<ActivityTransitionGraph> plants, IEnumerable<DFA> specs,
        IEnumerable<AbstractEvent> forcibleEvents = null, AbstractEvent tickEvent = null,
        SymbolicSynthesisOptions options = null)
    {
        if (plants == null) throw new ArgumentNullException(nameof(plants));
        return Synthesize(plants.Select(p => (p ?? throw new ArgumentNullException(nameof(plants)))
            .ToTimedTransitionGraph(tickEvent)), specs, forcibleEvents, tickEvent, options);
    }

    /// <summary>Computes the Brandin–Wonham fixed point on a synchronous product of timed DFAs.</summary>
    /// <param name="plants">Nonempty collection of timed transition graphs.</param>
    /// <param name="specs">Specifications, or an empty collection for unrestricted behavior.</param>
    /// <param name="forcibleEvents">Activities that can preempt tick; null means none.</param>
    /// <param name="tickEvent">Common clock event, defaulting to <see cref="TdesSupervisoryControl.DefaultTick"/>.</param>
    /// <param name="options">BDD and synthesis settings; null selects nonblocking defaults.</param>
    /// <returns>The symbolic closed loop, possibly empty.</returns>
    /// <remarks>Set <see cref="SymbolicSynthesisOptions.NonBlocking"/> to false to omit coreachability.</remarks>
    /// <exception cref="ArgumentNullException">A required collection or an element is null.</exception>
    /// <exception cref="ArgumentException">There are no plants or a synthesis setting or exclusion is invalid.</exception>
    public static SymbolicTdesSupervisor Synthesize(IEnumerable<DFA> plants, IEnumerable<DFA> specs,
        IEnumerable<AbstractEvent> forcibleEvents = null, AbstractEvent tickEvent = null,
        SymbolicSynthesisOptions options = null)
    {
        if (plants == null) throw new ArgumentNullException(nameof(plants));
        if (specs == null) throw new ArgumentNullException(nameof(specs));
        var plantArray = plants.ToArray();
        var specArray = specs.ToArray();
        if (plantArray.Length == 0) throw new ArgumentException("At least one plant is required.", nameof(plants));
        if (plantArray.Any(p => p == null)) throw new ArgumentNullException(nameof(plants));
        if (specArray.Any(s => s == null)) throw new ArgumentNullException(nameof(specs));
        var forcible = new HashSet<AbstractEvent>(forcibleEvents ?? Array.Empty<AbstractEvent>());
        if (forcible.Contains(null)) throw new ArgumentNullException(nameof(forcibleEvents));
        var tick = tickEvent ?? TdesSupervisoryControl.DefaultTick;
        forcible.Remove(tick);
        return SymbolicSynthesisEngine.SynthesizeTimed(plantArray, specArray, options ?? new SymbolicSynthesisOptions(),
            forcible, tick);
    }
}

// Share the DFA encoder, swap renamings, preimages and reachability strategies with untimed synthesis.
internal sealed partial class SymbolicSynthesisEngine
{
    internal static SymbolicTdesSupervisor SynthesizeTimed(DFA[] plants, DFA[] specs, SymbolicSynthesisOptions options,
        HashSet<AbstractEvent> forcible, AbstractEvent tick) =>
        new SymbolicSynthesisEngine(plants, specs, options, null).RunTimed(forcible, tick);

    private SymbolicTdesSupervisor RunTimed(HashSet<AbstractEvent> forcible, AbstractEvent tick)
    {
        var plant = new int[_events.Length];
        var spec = new int[_events.Length];
        var enabled = new int[_events.Length];
        for (var e = 0; e < _events.Length; e++)
        {
            // A specification may veto a plant move but cannot introduce its own moves.
            if (_plantInvolved[e].Length != 0) plant[e] = BuildComponentGroupTransition(_plantInvolved[e], e);
            spec[e] = BuildComponentGroupTransition(_specInvolved[e], e);
            _transitions[e] = _bdd.AddRef(_bdd.And(plant[e], spec[e]));
            // RenameRelProd(plant, True) is the preimage of the whole state space, i.e. the
            // plant-enabled predicate Exists(plant, next cube), computed with the fused kernel.
            enabled[e] = _bdd.AddRef(_bdd.RenameRelProd(plant[e], BddManager.True, _swapRenamingId[e]));
        }

        var valid = _anyEmptyAutomaton ? BddManager.False : BuildValidPredicate();
        var initial = _anyEmptyAutomaton ? BddManager.False : BuildInitialPredicate();
        var marked = _options.NonBlocking ? BuildMarkedPredicate(valid) : BddManager.False;
        var allowed = ComputeForwardReachable(initial, valid, applyControllableGuards: false);
        _bdd.DelRef(valid);
        foreach (var exclusion in _resolvedExclusions)
        {
            var safe = BuildExclusionPredicate(exclusion);
            ReplaceRef(ref allowed, _bdd.And(allowed, safe));
            _bdd.DelRef(safe);
        }

        var iterations = 0;
        while (allowed != BddManager.False)
        {
            iterations++;
            var previous = _bdd.AddRef(allowed);
            if (_options.NonBlocking)
            {
                var start = _bdd.AddRef(_bdd.And(marked, allowed));
                var coreachable = BackwardReachability(allowed, _edgeOrder, _saturationEdgeOrder, start);
                _bdd.DelRef(start);
                _bdd.DelRef(allowed);
                allowed = coreachable;
            }

            var bad = TimedViolations(allowed, enabled, forcible, tick);
            ReplaceRef(ref allowed, _bdd.Diff(allowed, bad));
            _bdd.DelRef(bad);
            var stable = previous == allowed;
            _bdd.DelRef(previous);
            if (stable) break;
        }

        var guards = new int[_events.Length];
        for (var e = 0; e < _events.Length; e++)
        {
            var pre = PreImage(e, _transitions[e], allowed);
            guards[e] = _bdd.AddRef(_bdd.And(allowed, pre));
            _bdd.DelRef(pre);
            _bdd.DelRef(enabled[e]);
        }
        ReplaceRef(ref initial, _bdd.And(initial, allowed));
        var reachable = ComputeForwardReachable(initial, allowed, applyControllableGuards: false);
        _bdd.DelRef(initial);
        _bdd.DelRef(marked);
        for (var e = 0; e < _events.Length; e++)
        {
            _bdd.DelRef(_transitions[e]);
        }
        _bdd.CollectGarbage();
        var stats = new SymbolicSynthesisStatistics(_bdd.VariableCount, _variableOrderUsed, _weightedEventSpan,
            Array.AsReadOnly(_bddOrder.Select(a => _automata[a].Name).ToArray()),
            Array.AsReadOnly(_edgeOrder.Select(e => _events[e].ToString()).ToArray()), iterations,
            _bdd.OperationCount, _bdd.PeakUsedNodes, _bdd.PeakAllocatedNodes, _bdd.GarbageCollections,
            _bdd.NodeCount(allowed), _bdd.NodeCount(guards.Append(allowed)), _bdd.SatCount(reachable, _allCurrentVars),
            _options.ReachabilityAlgorithm, _imageOperations);
        return new SymbolicTdesSupervisor(this, _bdd, _automata, _events, forcible, tick, plant, spec, guards,
            allowed, reachable, stats);
    }

    private int TimedViolations(int candidate, int[] plantEnabled, HashSet<AbstractEvent> forcible, AbstractEvent tick)
    {
        var badActivity = BddManager.False;
        var badTick = BddManager.False;
        var canForce = BddManager.False;
        foreach (var e in _edgeOrder)
        {
            var activity = _events[e];
            var clock = activity.Equals(tick);
            var force = forcible.Contains(activity);
            if (!clock && activity.IsControllable && !force) continue;

            // Determinism makes plant-enabled minus joint preimage capture both a missing
            // specification edge and a successor removed in a previous fixed-point round.
            var good = PreImage(e, _transitions[e], candidate);
            if (force) ReplaceRef(ref canForce, _bdd.Or(canForce, good));
            if (clock) badTick = _bdd.AddRef(_bdd.Diff(plantEnabled[e], good));
            else if (!activity.IsControllable)
            {
                var violation = _bdd.Diff(plantEnabled[e], good);
                ReplaceRef(ref badActivity, _bdd.Or(badActivity, violation));
            }
            _bdd.DelRef(good);
        }
        var unpreventable = _bdd.Diff(badTick, canForce);
        var bad = _bdd.AddRef(_bdd.Or(badActivity, unpreventable));
        _bdd.DelRef(badActivity);
        _bdd.DelRef(badTick);
        _bdd.DelRef(canForce);
        return bad;
    }

    internal AbstractState[] TimedInitialTuple() => _automatonStates.Select(states => states[0]).ToArray();

    internal bool[] EncodeTimedTuple(IReadOnlyList<AbstractState> state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (state.Count != _automata.Length) throw new ArgumentException("Invalid tuple length.", nameof(state));
        var assignment = new bool[_bdd.VariableCount];
        for (var a = 0; a < state.Count; a++)
        {
            if (state[a] == null) throw new ArgumentNullException(nameof(state));
            if (!_stateToCode[a].TryGetValue(state[a], out var code))
                throw new ArgumentException($"Unknown state for component {a}.", nameof(state));
            for (var k = 0; k < _bitCount[a]; k++)
                assignment[_firstVar[a] + 2 * k] = ((code >> (_bitCount[a] - k - 1)) & 1) != 0;
        }
        return assignment;
    }

    internal CompoundState TimedSuccessor(AbstractState[] tuple, int e)
    {
        var next = (AbstractState[])tuple.Clone();
        foreach (var a in _eventAutomata[e])
        {
            var code = _stateToCode[a][tuple[a]];
            next[a] = _automatonStates[a][_transitionsByAutomaton[a][e][code]];
        }
        return new CompoundState(next);
    }
}
