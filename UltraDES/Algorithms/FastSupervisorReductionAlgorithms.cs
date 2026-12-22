using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Options controlling the pair-memoized O(n^2) supervisor reduction and localisation algorithm of
/// Liu, Wu, Zhang, Cai and Cai (2025).
/// </summary>
public sealed class FastSupervisorReductionOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether the reduced supervisor (or the localised controllers) must preserve the
    /// marked closed-loop language <c>L_m(G || S)</c> in addition to the generated closed-loop language
    /// <c>L(G || S)</c>. Defaults to <c>true</c>.
    /// </summary>
    /// <remarks>
    /// When marking is preserved, two supervisor states can share a class only if they impose the same marking
    /// decision whenever a matching plant state is marked, and whenever no matching plant state is marked (the
    /// convention used by <see cref="DeterministicFiniteAutomaton.ReduceSupervisor"/>). In event localisation, a
    /// dedicated marking controller is produced when some reachable state is marked in the plant but not in the
    /// supervisor (Cai and Wonham, 2010).
    /// </remarks>
    public bool PreserveMarking { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="FastSupervisorReductionAlgorithms.LocalizeSupervisorFast"/>
    /// produces one localised controller per controllable event (Cai and Wonham, 2010). Defaults to <c>true</c>.
    /// When <c>false</c>, the result instead contains one localised supervisor per agent supplied through
    /// <see cref="Agents"/>, as in <see cref="DeterministicFiniteAutomaton.LocalizeSupervisor"/>.
    /// </summary>
    public bool LocalizeByEvent { get; set; } = true;

    /// <summary>
    /// Gets or sets the agent (component plant) automata used when <see cref="LocalizeByEvent"/> is <c>false</c>.
    /// </summary>
    public IEnumerable<DFA> Agents { get; set; }

    /// <summary>
    /// Gets or sets an optional subset of controllable events to localise when <see cref="LocalizeByEvent"/> is
    /// <c>true</c>. When <c>null</c>, every controllable event of the supervisor alphabet is considered.
    /// </summary>
    public IEnumerable<AbstractEvent> TargetEvents { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether events that label only self-loops (or no transition) in the reduced
    /// supervisor are kept in its alphabet when they belong to the supervisor. Defaults to <c>true</c>, matching
    /// <see cref="DeterministicFiniteAutomaton.ReduceSupervisor"/>.
    /// </summary>
    public bool KeepUnusedSupervisorEvents { get; set; } = true;
}

/// <summary>
/// Statistics collected by the pair-memoized O(n^2) supervisor reduction and localisation algorithm.
/// </summary>
public sealed class FastSupervisorReductionStatistics
{
    internal FastSupervisorReductionStatistics(
        int originalStates,
        int reducedStates,
        long pairChecks,
        long nonMergeableCacheHits,
        long directConflicts,
        long propagatedIncompatibilities,
        int reductionRuns,
        TimeSpan elapsed)
    {
        OriginalStates = originalStates;
        ReducedStates = reducedStates;
        PairChecksPerformed = pairChecks;
        NonMergeableCacheHits = nonMergeableCacheHits;
        DirectConflicts = directConflicts;
        PropagatedIncompatibilities = propagatedIncompatibilities;
        ReductionRuns = reductionRuns;
        Elapsed = elapsed;
    }

    /// <summary>Gets the number of states of the supervisor supplied to the algorithm.</summary>
    public int OriginalStates { get; }

    /// <summary>
    /// Gets the number of states of the reduced supervisor, or the total number of states of all localised
    /// controllers.
    /// </summary>
    public int ReducedStates { get; }

    /// <summary>
    /// Gets the number of candidate class-pair mergeability queries. Every query is answered in constant time by a
    /// lookup in the non-mergeable table, and at most O(n^2) queries are made per reduction run.
    /// </summary>
    public long PairChecksPerformed { get; }

    /// <summary>
    /// Gets the number of mergeability queries rejected directly by the memoized non-mergeable table, that is,
    /// control-consistency re-explorations avoided by memoization.
    /// </summary>
    public long NonMergeableCacheHits { get; }

    /// <summary>Gets the number of class pairs recorded as non-mergeable because of a direct conflict.</summary>
    public long DirectConflicts { get; }

    /// <summary>
    /// Gets the number of class pairs recorded as non-mergeable by backward propagation of incompatibilities
    /// through predecessor classes.
    /// </summary>
    public long PropagatedIncompatibilities { get; }

    /// <summary>Gets the number of control-cover computations performed (one per reduction or localised controller).</summary>
    public int ReductionRuns { get; }

    /// <summary>Gets the elapsed wall-clock time of the algorithm.</summary>
    public TimeSpan Elapsed { get; }

    /// <inheritdoc/>
    public override string ToString() =>
        $"Original states: {OriginalStates}, reduced states: {ReducedStates}, pair checks: {PairChecksPerformed}, " +
        $"non-mergeable cache hits: {NonMergeableCacheHits}, elapsed: {Elapsed.TotalMilliseconds:F3} ms";
}

/// <summary>
/// Result of <see cref="FastSupervisorReductionAlgorithms.ReduceSupervisorFast"/>.
/// </summary>
public sealed class FastSupervisorReductionResult
{
    internal FastSupervisorReductionResult(DFA reducedSupervisor, FastSupervisorReductionStatistics statistics, IReadOnlyList<IReadOnlyList<AbstractState>> classes)
    {
        ReducedSupervisor = reducedSupervisor;
        Statistics = statistics;
        Classes = classes;
    }

    /// <summary>Gets the reduced supervisor.</summary>
    public DFA ReducedSupervisor { get; }

    /// <summary>Gets the reduction statistics.</summary>
    public FastSupervisorReductionStatistics Statistics { get; }

    /// <summary>
    /// Gets, for every state of <see cref="ReducedSupervisor"/>, the supervisor states merged into it.
    /// The entry at index <c>k</c> corresponds to the reduced state named <c>"k"</c>.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<AbstractState>> Classes { get; }
}

/// <summary>
/// Result of <see cref="FastSupervisorReductionAlgorithms.LocalizeSupervisorFast"/>.
/// </summary>
public sealed class FastSupervisorLocalizationResult
{
    internal FastSupervisorLocalizationResult(
        IReadOnlyDictionary<AbstractEvent, DFA> controllers,
        DFA markingController,
        IReadOnlyList<DFA> agentSupervisors,
        IReadOnlyList<DFA> allControllers,
        FastSupervisorReductionStatistics statistics)
    {
        Controllers = controllers;
        MarkingController = markingController;
        AgentSupervisors = agentSupervisors;
        AllControllers = allControllers;
        Statistics = statistics;
    }

    /// <summary>
    /// Gets the localised controller of every controllable event that is disabled in at least one reachable state.
    /// Empty when localising per agent.
    /// </summary>
    public IReadOnlyDictionary<AbstractEvent, DFA> Controllers { get; }

    /// <summary>
    /// Gets the marking controller, or <c>null</c> when marking is not preserved, when no reachable state is marked
    /// in the plant but unmarked in the supervisor, or when localising per agent.
    /// </summary>
    public DFA MarkingController { get; }

    /// <summary>Gets the localised supervisors per agent, or an empty list when localising per event.</summary>
    public IReadOnlyList<DFA> AgentSupervisors { get; }

    /// <summary>
    /// Gets all automata whose parallel composition with the plant reproduces the closed-loop behaviour of the
    /// supervisor: the event controllers plus the marking controller, or the agent supervisors.
    /// </summary>
    public IReadOnlyList<DFA> AllControllers { get; }

    /// <summary>Gets the localisation statistics.</summary>
    public FastSupervisorReductionStatistics Statistics { get; }
}

/// <summary>
/// Pair-memoized O(n^2) supervisor reduction and localisation (Liu, Wu, Zhang, Cai and Cai, 2025).
/// </summary>
public static class FastSupervisorReductionAlgorithms
{
    /// <summary>
    /// Reduces <paramref name="supervisor"/> with respect to <paramref name="plant"/> using the O(n^2)
    /// pair-memoized control-cover algorithm.
    /// </summary>
    /// <param name="plant">The plant automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="supervisor">The supervisor automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="options">Optional settings. When <c>null</c>, defaults are used.</param>
    /// <returns>
    /// A <see cref="FastSupervisorReductionResult"/> whose <see cref="FastSupervisorReductionResult.ReducedSupervisor"/>
    /// satisfies <c>L(G || S_red) = L(G || S)</c> and, when marking is preserved, <c>L_m(G || S_red) = L_m(G || S)</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="plant"/> or <paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="plant"/> or <paramref name="supervisor"/> is empty.</exception>
    /// <remarks>
    /// <para>
    /// The algorithm computes the same control data as the Su-Wonham reduction used by
    /// <see cref="DeterministicFiniteAutomaton.ReduceSupervisor"/>: enabled events, disabled controllable events
    /// (events enabled by the plant at a matching plant state but disabled by the supervisor), and marking
    /// requirements. It then greedily merges control-consistent classes while maintaining a non-mergeable table of
    /// class pairs that are known to be incompatible, together with backward propagation of incompatibilities along
    /// predecessor classes. Because a pair is entered in that table at most once, no control-consistency test is
    /// repeated and the running time is quadratic in the number <c>n</c> of supervisor states.
    /// </para>
    /// <para>
    /// Unlike <see cref="DeterministicFiniteAutomaton.ReduceSupervisor"/>, a merge is rejected only when it violates
    /// control consistency or the congruence condition, so the reduced supervisor may have fewer states; closed-loop
    /// equivalence is preserved in either case. Neither input is mutated.
    /// </para>
    /// <para>
    /// Reference: Y. Liu, L. Wu, R. Zhang, Z. Cai and K. Cai, "A new algorithm for supervisor reduction/localisation
    /// of discrete-event systems", International Journal of Control 98(2), 481-491, 2025.
    /// doi:10.1080/00207179.2024.2332518
    /// </para>
    /// </remarks>
    public static FastSupervisorReductionResult ReduceSupervisorFast(DFA plant, DFA supervisor, FastSupervisorReductionOptions options = null)
    {
        var model = ReductionModel.Build(plant, supervisor);
        options ??= new FastSupervisorReductionOptions();
        var sw = Stopwatch.StartNew();
        var run = model.Reduce(null, enforceMarking: options.PreserveMarking, localizeAlphabet: false,
            primaryEvent: null, name: $"REDF({supervisor.Name})", keepUnused: options.KeepUnusedSupervisorEvents);
        sw.Stop();
        var stats = new FastSupervisorReductionStatistics(model.StateCount, (int)run.Automaton.Size, run.PairChecks,
            run.CacheHits, run.DirectConflicts, run.Propagated, 1, sw.Elapsed);
        return new FastSupervisorReductionResult(run.Automaton, stats, run.Classes);
    }

    /// <summary>
    /// Localises <paramref name="supervisor"/> with respect to <paramref name="plant"/> using the O(n^2)
    /// pair-memoized control-cover algorithm, producing one controller per controllable event (default) or one
    /// localised supervisor per agent.
    /// </summary>
    /// <param name="plant">The global plant automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="supervisor">The supervisor automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="options">
    /// Optional settings. When <c>null</c>, defaults are used (per-event localisation with marking preservation).
    /// </param>
    /// <returns>
    /// A <see cref="FastSupervisorLocalizationResult"/>. The parallel composition of <paramref name="plant"/> with
    /// all returned controllers is closed-loop equivalent to <paramref name="plant"/> composed with
    /// <paramref name="supervisor"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="plant"/> or <paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Per-agent localisation was requested without agents, an agent is <c>null</c>, or a target event is not a
    /// controllable event of the supervisor alphabet.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plant"/> or <paramref name="supervisor"/> is empty.</exception>
    /// <remarks>
    /// <para>
    /// For each controllable event <c>e</c> that the supervisor disables in at least one reachable state, a control
    /// cover is computed using only the enable/disable information of <c>e</c>, and the resulting controller keeps
    /// <c>e</c> and the communication events that label a non-self-loop transition. When marking is preserved and
    /// some reachable state is marked in the plant but not in the supervisor, a marking controller is computed from
    /// the marking requirements alone. This is the supervisor localisation of Cai and Wonham (2010), accelerated by
    /// the pair memoization of Liu et al. (2025).
    /// </para>
    /// <para>
    /// References: K. Cai and W. M. Wonham, "Supervisor Localization: A Top-Down Approach to Distributed Control of
    /// Discrete-Event Systems", IEEE Transactions on Automatic Control 55(3), 605-618, 2010.
    /// doi:10.1109/TAC.2009.2039238; Y. Liu, L. Wu, R. Zhang, Z. Cai and K. Cai, "A new algorithm for supervisor
    /// reduction/localisation of discrete-event systems", International Journal of Control 98(2), 481-491, 2025.
    /// doi:10.1080/00207179.2024.2332518
    /// </para>
    /// </remarks>
    public static FastSupervisorLocalizationResult LocalizeSupervisorFast(DFA plant, DFA supervisor, FastSupervisorReductionOptions options = null)
    {
        var model = ReductionModel.Build(plant, supervisor);
        options ??= new FastSupervisorReductionOptions();
        var sw = Stopwatch.StartNew();
        long checks = 0, hits = 0, direct = 0, prop = 0;
        var runs = 0;
        var total = 0;

        if (!options.LocalizeByEvent)
        {
            if (options.Agents == null)
                throw new ArgumentException("Per-agent localisation requires FastSupervisorReductionOptions.Agents.", nameof(options));
            var agents = new List<DFA>();
            foreach (var agent in options.Agents)
            {
                if (agent == null) throw new ArgumentException("Agents cannot contain null elements.", nameof(options));
                var target = new HashSet<AbstractEvent>(agent.Events);
                var run = model.Reduce(target, options.PreserveMarking, localizeAlphabet: true, primaryEvent: null,
                    name: $"LOCF({supervisor.Name}, ({agent.Name}))", keepUnused: false, agentAlphabet: target);
                agents.Add(run.Automaton);
                checks += run.PairChecks; hits += run.CacheHits; direct += run.DirectConflicts; prop += run.Propagated;
                runs++;
                total += (int)run.Automaton.Size;
            }

            sw.Stop();
            return new FastSupervisorLocalizationResult(
                new ReadOnlyDictionary<AbstractEvent, DFA>(new Dictionary<AbstractEvent, DFA>()),
                null, agents, agents,
                new FastSupervisorReductionStatistics(model.StateCount, total, checks, hits, direct, prop, runs, sw.Elapsed));
        }

        var targets = new List<AbstractEvent>();
        if (options.TargetEvents == null)
        {
            targets.AddRange(model.SupervisorEvents.Where(e => e.IsControllable).OrderBy(e => e.ToString(), StringComparer.Ordinal));
        }
        else
        {
            foreach (var e in options.TargetEvents)
            {
                if (e == null) throw new ArgumentException("Target events cannot contain null elements.", nameof(options));
                if (!e.IsControllable || !model.SupervisorEvents.Contains(e))
                    throw new ArgumentException($"Event '{e}' is not a controllable event of the supervisor.", nameof(options));
                if (!targets.Contains(e)) targets.Add(e);
            }
        }

        var controllers = new Dictionary<AbstractEvent, DFA>();
        var all = new List<DFA>();
        foreach (var e in targets)
        {
            if (!model.IsDisabledSomewhere(e)) continue;
            var run = model.Reduce(new HashSet<AbstractEvent> { e }, enforceMarking: false, localizeAlphabet: true,
                primaryEvent: e, name: $"LOCF({supervisor.Name}, {e})", keepUnused: false);
            controllers[e] = run.Automaton;
            all.Add(run.Automaton);
            checks += run.PairChecks; hits += run.CacheHits; direct += run.DirectConflicts; prop += run.Propagated;
            runs++;
            total += (int)run.Automaton.Size;
        }

        DFA marking = null;
        if (options.PreserveMarking && model.HasMarkingRestriction)
        {
            var run = model.Reduce(new HashSet<AbstractEvent>(), enforceMarking: true, localizeAlphabet: true,
                primaryEvent: null, name: $"LOCF({supervisor.Name}, Marking)", keepUnused: false);
            marking = run.Automaton;
            all.Add(marking);
            checks += run.PairChecks; hits += run.CacheHits; direct += run.DirectConflicts; prop += run.Propagated;
            runs++;
            total += (int)run.Automaton.Size;
        }

        sw.Stop();
        return new FastSupervisorLocalizationResult(
            new ReadOnlyDictionary<AbstractEvent, DFA>(controllers), marking, Array.Empty<DFA>(), all,
            new FastSupervisorReductionStatistics(model.StateCount, total, checks, hits, direct, prop, runs, sw.Elapsed));
    }

    private sealed class RunResult
    {
        public DFA Automaton;
        public long PairChecks;
        public long CacheHits;
        public long DirectConflicts;
        public long Propagated;
        public IReadOnlyList<IReadOnlyList<AbstractState>> Classes;
    }

    /// <summary>
    /// Completed plant/supervisor product data shared by reduction and localisation.
    /// </summary>
    private sealed class ReductionModel
    {
        private AbstractState[] _states;
        private AbstractEvent[] _events;
        private int[][] _succ;
        private HashSet<AbstractEvent>[] _enabled;
        private bool[] _plantMarked;
        private bool[] _supMarked;
        private int _initial;
        private HashSet<AbstractEvent> _supervisorEvents;
        private HashSet<AbstractEvent> _plantEvents;
        private Dictionary<AbstractEvent, bool[]> _disabledFor;

        public int StateCount => _states.Length;
        public HashSet<AbstractEvent> SupervisorEvents => _supervisorEvents;
        public bool HasMarkingRestriction { get; private set; }

        public bool IsDisabledSomewhere(AbstractEvent e) => _disabledFor.TryGetValue(e, out var flags) && flags.Any(f => f);

        public static ReductionModel Build(DFA plant, DFA supervisor)
        {
            if (plant == null) throw new ArgumentNullException(nameof(plant));
            if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
            if (plant.Size == 0 || supervisor.Size == 0)
                throw new InvalidOperationException("Reduction requires nonempty automata.");

            var m = new ReductionModel();
            var pEvents = new HashSet<AbstractEvent>(plant.Events);
            var sEvents = new HashSet<AbstractEvent>(supervisor.Events);
            m._plantEvents = pEvents;
            m._supervisorEvents = sEvents;
            var allEvents = new HashSet<AbstractEvent>(pEvents);
            allEvents.UnionWith(sEvents);
            m._events = allEvents.OrderBy(e => e.ToString(), StringComparer.Ordinal).ToArray();
            var eIndex = new Dictionary<AbstractEvent, int>();
            for (var i = 0; i < m._events.Length; i++) eIndex[m._events[i]] = i;

            // Completed transition maps (self-loops for missing events).
            // Canonical, name-based state order: the enumeration order of DFA.States depends on hash tables whose
            // order may vary between processes, and the greedy cover is sensitive to the node order on ties.
            var pStates = plant.States.OrderBy(x => x.ToString(), StringComparer.Ordinal).ToArray();
            var sStates = supervisor.States.OrderBy(x => x.ToString(), StringComparer.Ordinal).ToArray();
            var pIdx = new Dictionary<AbstractState, int>();
            for (var i = 0; i < pStates.Length; i++) pIdx[pStates[i]] = i;
            var sIdx = new Dictionary<AbstractState, int>();
            for (var i = 0; i < sStates.Length; i++) sIdx[sStates[i]] = i;

            var pNext = new int[pStates.Length][];
            var sNext = new int[sStates.Length][];
            for (var i = 0; i < pStates.Length; i++)
            {
                pNext[i] = new int[m._events.Length];
                for (var e = 0; e < m._events.Length; e++) pNext[i][e] = sEvents.Contains(m._events[e]) && !pEvents.Contains(m._events[e]) ? i : -1;
            }

            for (var i = 0; i < sStates.Length; i++)
            {
                sNext[i] = new int[m._events.Length];
                for (var e = 0; e < m._events.Length; e++) sNext[i][e] = pEvents.Contains(m._events[e]) && !sEvents.Contains(m._events[e]) ? i : -1;
            }

            foreach (var t in plant.Transitions) pNext[pIdx[t.Origin]][eIndex[t.Trigger]] = pIdx[t.Destination];
            foreach (var t in supervisor.Transitions) sNext[sIdx[t.Origin]][eIndex[t.Trigger]] = sIdx[t.Destination];

            // Renumber supervisor states in breadth-first order from the initial state, visiting events in the
            // canonical event order, so that node indices (which break ties of the greedy order) are deterministic.
            {
                var bfsStart = sIdx[supervisor.InitialState];
                var bfs = new List<int> { bfsStart };
                var seenStates = new HashSet<int> { bfsStart };
                for (var h = 0; h < bfs.Count; h++)
                {
                    var u = bfs[h];
                    for (var e = 0; e < m._events.Length; e++)
                    {
                        var v = sNext[u][e];
                        if (v >= 0 && seenStates.Add(v)) bfs.Add(v);
                    }
                }

                for (var i = 0; i < sStates.Length; i++)
                    if (seenStates.Add(i)) bfs.Add(i);

                var newIndex = new int[sStates.Length];
                var reordered = new AbstractState[sStates.Length];
                for (var k = 0; k < bfs.Count; k++)
                {
                    newIndex[bfs[k]] = k;
                    reordered[k] = sStates[bfs[k]];
                }

                var newNext = new int[sStates.Length][];
                for (var i = 0; i < sStates.Length; i++)
                {
                    var row = sNext[i];
                    var mapped = new int[row.Length];
                    for (var e = 0; e < row.Length; e++) mapped[e] = row[e] >= 0 ? newIndex[row[e]] : -1;
                    newNext[newIndex[i]] = mapped;
                }

                sStates = reordered;
                sNext = newNext;
                sIdx.Clear();
                for (var i = 0; i < sStates.Length; i++) sIdx[sStates[i]] = i;
            }

            // Matching pairs by BFS on the synchronous product.
            var p0 = pIdx[plant.InitialState];
            var bfsStart = sIdx[supervisor.InitialState];
            var matched = new Dictionary<int, List<int>>();
            var visited = new HashSet<long>();
            var queue = new Queue<(int, int)>();
            visited.Add((long)p0 * sStates.Length + s0);
            queue.Enqueue((p0, s0));
            while (queue.Count > 0)
            {
                var (p, s) = queue.Dequeue();
                if (!matched.TryGetValue(s, out var list)) matched[s] = list = new List<int>();
                list.Add(p);
                for (var e = 0; e < m._events.Length; e++)
                {
                    var pn = pNext[p][e];
                    var sn = sNext[s][e];
                    if (pn < 0 || sn < 0) continue;
                    var key = (long)pn * sStates.Length + sn;
                    if (visited.Add(key)) queue.Enqueue((pn, sn));
                }
            }

            // Only supervisor states that are reached synchronously matter, but unreachable ones are harmless;
            // keep all supervisor states so the result alphabet handling matches the existing reduction.
            m._states = sStates;
            var n = sStates.Length;
            m._succ = sNext;
            m._initial = s0;
            m._enabled = new HashSet<AbstractEvent>[n];
            m._supMarked = new bool[n];
            m._plantMarked = new bool[n];
            m._disabledFor = new Dictionary<AbstractEvent, bool[]>();
            foreach (var e in m._events) m._disabledFor[e] = new bool[n];

            for (var s = 0; s < n; s++)
            {
                var enabled = new HashSet<AbstractEvent>();
                for (var e = 0; e < m._events.Length; e++)
                    if (sNext[s][e] >= 0) enabled.Add(m._events[e]);
                m._enabled[s] = enabled;
                m._supMarked[s] = sStates[s].IsMarked;
                var pm = false;
                if (matched.TryGetValue(s, out var ps))
                {
                    foreach (var p in ps)
                    {
                        if (pStates[p].IsMarked) pm = true;
                        foreach (var e in m._events)
                        {
                            var ei = eIndex[e];
                            if (pNext[p][ei] >= 0 && sNext[s][ei] < 0) m._disabledFor[e][s] = true;
                        }
                    }
                }

                m._plantMarked[s] = pm;
                if (matched.ContainsKey(s) && pm && !m._supMarked[s]) m.HasMarkingRestriction = true;
            }

            return m;
        }

        public RunResult Reduce(HashSet<AbstractEvent> targetEvents, bool enforceMarking, bool localizeAlphabet,
            AbstractEvent primaryEvent, string name, bool keepUnused, HashSet<AbstractEvent> agentAlphabet = null)
        {
            var n = _states.Length;
            AbstractEvent[] targets;
            if (targetEvents == null)
            {
                // Every event that the completed plant can execute but the supervisor does not must stay disabled,
                // including uncontrollable events and supervisor events outside the plant alphabet; otherwise a
                // merged class could add closed-loop behaviour.
                targets = _events.ToArray();
            }
            else if (agentAlphabet != null)
                targets = _events.Where(e => agentAlphabet.Contains(e)).ToArray();
            else
            {
                // The localised controller must also keep disabled events that no per-event controller
                // controls, such as uncontrollable events or supervisor events outside the plant alphabet.
                var controlled = new HashSet<AbstractEvent>(_events.Where(e => e.IsControllable && _plantEvents.Contains(e)));
                targets = _events.Where(e => targetEvents.Contains(e) || (!controlled.Contains(e) && IsDisabledSomewhere(e))).ToArray();
            }

            var enables = new bool[n][];
            var disables = new bool[n][];
            var mustMark = new bool[n];
            var mustNotMark = new bool[n];
            var disCount = new int[n];
            var enCount = new int[n];
            for (var s = 0; s < n; s++)
            {
                enables[s] = new bool[targets.Length];
                disables[s] = new bool[targets.Length];
                for (var t = 0; t < targets.Length; t++)
                {
                    enables[s][t] = _enabled[s].Contains(targets[t]);
                    disables[s][t] = _disabledFor[targets[t]][s];
                    if (enables[s][t]) enCount[s]++;
                    if (disables[s][t]) disCount[s]++;
                }

                // Marking convention of DFA.ReduceSupervisor: states with equal plant-marking flag must agree on marking.
                mustMark[s] = _supMarked[s];
                mustNotMark[s] = !_supMarked[s];
            }

            // The convention compares marking only between states with the same T flag, so encode it as two groups.
            var flags = new bool[n][];
            for (var s = 0; s < n; s++)
                flags[s] = new[] { _plantMarked[s] && _supMarked[s], _plantMarked[s] && !_supMarked[s], !_plantMarked[s] && _supMarked[s], !_plantMarked[s] && !_supMarked[s] };

            var engine = new FastControlCoverEngine(n, _events.Length, _succ, enables, disables, mustMark, mustNotMark, false);
            engine.SetMarkingGroups(flags, enforceMarking);

            var order = Enumerable.Range(0, n).ToArray();
            Array.Sort(order, (a, b) =>
            {
                var c = disCount[a].CompareTo(disCount[b]);
                if (c != 0) return c;
                c = enCount[b].CompareTo(enCount[a]);
                if (c != 0) return c;
                return a.CompareTo(b);
            });

            var nodeToClass = engine.Compute(order, out var classCount);

            // Number classes: initial class first.
            var initClass = nodeToClass[_initial];
            var classToState = new int[classCount];
            for (var c = 0; c < classCount; c++) classToState[c] = -1;
            classToState[initClass] = 0;
            var next = 1;
            for (var c = 0; c < classCount; c++)
                if (c != initClass) classToState[c] = next++;

            var members = new List<AbstractState>[classCount];
            var anyMarked = new bool[classCount];
            for (var k = 0; k < classCount; k++) members[k] = new List<AbstractState>();
            for (var s = 0; s < n; s++)
            {
                var k = classToState[nodeToClass[s]];
                members[k].Add(_states[s]);
                if (_supMarked[s]) anyMarked[k] = true;
            }

            var states = new State[classCount];
            for (var k = 0; k < classCount; k++)
                states[k] = new State(k.ToString(), anyMarked[k] ? Marking.Marked : Marking.Unmarked);

            var transitions = new List<Transition>();
            var seen = new HashSet<(int, int, int)>();
            var nonSelf = new bool[_events.Length];
            var used = new HashSet<int>();
            var classSucc = engine.ClassSucc;
            for (var c = 0; c < classCount; c++)
            {
                var k = classToState[c];
                for (var e = 0; e < _events.Length; e++)
                {
                    var d = classSucc[c][e];
                    if (d < 0) continue;
                    var kd = classToState[d];
                    if (kd != k) nonSelf[e] = true;
                    used.Add(e);
                    if (seen.Add((k, e, kd))) transitions.Add(new Transition(states[k], _events[e], states[kd]));
                }
            }

            var alphabet = new HashSet<AbstractEvent>();
            if (localizeAlphabet)
            {
                if (agentAlphabet != null)
                {
                    foreach (var e in agentAlphabet) alphabet.Add(e);
                    for (var e = 0; e < _events.Length; e++)
                        if (!agentAlphabet.Contains(_events[e]) && _supervisorEvents.Contains(_events[e]) && nonSelf[e]) alphabet.Add(_events[e]);
                }
                else
                {
                    if (primaryEvent != null) alphabet.Add(primaryEvent);
                    for (var e = 0; e < _events.Length; e++)
                        if (_events[e] != primaryEvent && nonSelf[e]) alphabet.Add(_events[e]);
                }

                transitions = transitions.Where(t => alphabet.Contains(t.Trigger)).ToList();
            }
            else
            {
                for (var e = 0; e < _events.Length; e++)
                    if (used.Contains(e)) alphabet.Add(_events[e]);
                if (keepUnused)
                    foreach (var e in _supervisorEvents) alphabet.Add(e);
            }

            var dfa = new DFA(transitions, states[0], name, alphabet);
            var classes = new IReadOnlyList<AbstractState>[classCount];
            for (var k = 0; k < classCount; k++) classes[k] = members[k];
            return new RunResult
            {
                Automaton = dfa,
                PairChecks = engine.PairChecks,
                CacheHits = engine.NonMergeableCacheHits,
                DirectConflicts = engine.DirectConflicts,
                Propagated = engine.PropagatedIncompatibilities,
                Classes = classes
            };
        }
    }
}
