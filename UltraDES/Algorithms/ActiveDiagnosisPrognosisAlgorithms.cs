using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Synthesizes controllable and normal (partial-observation) supervisors that actively enforce
/// fault diagnosability or fault prognosability on monolithic or modular discrete-event systems.
/// </summary>
/// <remarks>
/// <para>
/// When an uncontrolled plant is not diagnosable or not prognosable under partial observation,
/// active diagnosis / active prognosis restricts the plant's behavior via a controllable, normal
/// supervisor <c>S</c> so that the closed-loop system <c>S || G</c> (equivalently <c>S</c>, since
/// <c>L(S) &lt;= L(G)</c>) satisfies the required diagnosis or prognosis property while respecting
/// controllability, normality under projection <c>P</c>, and (optionally) nonblocking.
/// </para>
/// <para>
/// Reference:
/// S. Hu, S. Miao, J. Komenda and Z. Li, "Active prognosis and diagnosis of modular discrete-event systems",
/// arXiv:2512.10684, 2025.
/// </para>
/// </remarks>
public static class ActiveDiagnosisPrognosisAlgorithms
{
    private sealed class FaultLabeledObserver
    {
        internal readonly List<HashSet<(AbstractState State, bool Faulted)>> Estimates;
        internal readonly List<Dictionary<AbstractEvent, int>> Next;
        internal readonly Dictionary<AbstractState, List<(AbstractEvent Event, AbstractState To)>> Edges;

        internal FaultLabeledObserver(
            DFA automaton,
            HashSet<AbstractEvent> faults,
            HashSet<AbstractEvent> observable)
        {
            Edges = new Dictionary<AbstractState, List<(AbstractEvent, AbstractState)>>();
            foreach (var s in automaton.States) Edges[s] = new List<(AbstractEvent, AbstractState)>();
            foreach (var t in automaton.Transitions) Edges[t.Origin].Add((t.Trigger, t.Destination));

            Estimates = new List<HashSet<(AbstractState, bool)>>();
            Next = new List<Dictionary<AbstractEvent, int>>();

            if (automaton.Size == 0) return;

            HashSet<(AbstractState, bool)> Closure(IEnumerable<(AbstractState, bool)> seeds)
            {
                var set = new HashSet<(AbstractState, bool)>(seeds);
                var stack = new Stack<(AbstractState, bool)>(set);
                while (stack.Count != 0)
                {
                    var (q, faulted) = stack.Pop();
                    foreach (var (ev, to) in Edges[q])
                    {
                        if (observable.Contains(ev)) continue;
                        var nextFaulted = faulted || faults.Contains(ev);
                        if (set.Add((to, nextFaulted)))
                            stack.Push((to, nextFaulted));
                    }
                }
                return set;
            }

            var comparer = HashSet<(AbstractState, bool)>.CreateSetComparer();
            var visited = new Dictionary<HashSet<(AbstractState, bool)>, int>(comparer);
            var queue = new Queue<int>();

            var init = Closure(new[] { (automaton.InitialState, false) });
            visited[init] = 0;
            Estimates.Add(init);
            Next.Add(new Dictionary<AbstractEvent, int>());
            queue.Enqueue(0);

            while (queue.Count != 0)
            {
                var idx = queue.Dequeue();
                var estimate = Estimates[idx];
                var outgoing = new Dictionary<AbstractEvent, HashSet<(AbstractState, bool)>>();

                foreach (var (q, faulted) in estimate)
                {
                    foreach (var (ev, to) in Edges[q])
                    {
                        if (!observable.Contains(ev)) continue;
                        var nextFaulted = faulted || faults.Contains(ev);
                        if (!outgoing.TryGetValue(ev, out var target))
                        {
                            target = new HashSet<(AbstractState, bool)>();
                            outgoing[ev] = target;
                        }
                        target.Add((to, nextFaulted));
                    }
                }

                foreach (var kv in outgoing)
                {
                    var closed = Closure(kv.Value);
                    if (!visited.TryGetValue(closed, out var targetIdx))
                    {
                        targetIdx = Estimates.Count;
                        visited[closed] = targetIdx;
                        Estimates.Add(closed);
                        Next.Add(new Dictionary<AbstractEvent, int>());
                        queue.Enqueue(targetIdx);
                    }
                    Next[idx][kv.Key] = targetIdx;
                }
            }
        }
    }

    private static HashSet<AbstractEvent> ToEventSet(IEnumerable<AbstractEvent> events, string paramName)
    {
        if (events == null) throw new ArgumentNullException(paramName);
        var set = new HashSet<AbstractEvent>();
        foreach (var e in events)
        {
            if (e == null) throw new ArgumentException("Event collection cannot contain null.", paramName);
            set.Add(e);
        }
        return set;
    }

    private static DFA ComposeComponents(IEnumerable<DFA> components, string paramName)
    {
        if (components == null) throw new ArgumentNullException(paramName);
        var list = components.ToArray();
        if (list.Length == 0 || list.Any(a => a == null))
            throw new ArgumentException("Expected one or more non-null automata.", paramName);
        if (list.Length == 1) return list[0];
        if (list.Any(a => a.Size == 0)) return EmptyDfa("Empty", list.SelectMany(a => a.Events));
        return DFA.ParallelComposition(list.Select(a => a.Clone()));
    }

    private static DFA EmptyDfa(string name, IEnumerable<AbstractEvent> alphabet) =>
        DFA.FromTransitionList(Array.Empty<Transition>(), new State("empty"), name, alphabet).CoaccessiblePart;

    private static DFA MarkAllStates(DFA automaton, string name)
    {
        if (automaton.Size == 0) return EmptyDfa(name, automaton.Events);
        var map = new Dictionary<AbstractState, AbstractState>();
        var idx = 0;
        foreach (var s in automaton.States)
            map[s] = new State($"m{idx++}_{s}", Marking.Marked);
        var transitions = automaton.Transitions
            .Select(t => new Transition(map[t.Origin], t.Trigger, map[t.Destination]))
            .ToList();
        return DFA.FromTransitionList(transitions, map[automaton.InitialState], name, automaton.Events);
    }

    private static DFA RestorePlantMarkings(DFA prefixSublanguage, DFA plant, string name)
    {
        if (prefixSublanguage.Size == 0 || plant.Size == 0)
            return EmptyDfa(name, plant.Events);

        var pEdges = plant.Transitions.ToLookup(t => (t.Origin, t.Trigger), t => t.Destination);
        var sEdges = prefixSublanguage.Transitions.ToLookup(t => t.Origin);

        var pairToState = new Dictionary<(AbstractState S, AbstractState P), AbstractState>();
        var queue = new Queue<(AbstractState S, AbstractState P)>();
        var transitions = new List<Transition>();
        var counter = 0;

        AbstractState Intern(AbstractState s, AbstractState p)
        {
            var key = (s, p);
            if (pairToState.TryGetValue(key, out var existing)) return existing;
            var st = new State($"s{counter++}", p.IsMarked ? Marking.Marked : Marking.Unmarked);
            pairToState[key] = st;
            queue.Enqueue(key);
            return st;
        }

        var init = Intern(prefixSublanguage.InitialState, plant.InitialState);
        while (queue.Count != 0)
        {
            var cur = queue.Dequeue();
            var origin = pairToState[cur];
            foreach (var t in sEdges[cur.S])
            {
                var pNext = pEdges[(cur.P, t.Trigger)].FirstOrDefault();
                if (pNext == null) continue;
                var dest = Intern(t.Destination, pNext);
                transitions.Add(new Transition(origin, t.Trigger, dest));
            }
        }

        return DFA.FromTransitionList(transitions, init, name, plant.Events);
    }

    private static DFA IntersectSameAlphabet(DFA a, DFA b, IEnumerable<AbstractEvent> alphabet, string name)
    {
        if (a.Size == 0 || b.Size == 0) return EmptyDfa(name, alphabet);

        var aEdges = a.Transitions.ToLookup(t => t.Origin);
        var bEdges = b.Transitions.ToLookup(t => (t.Origin, t.Trigger), t => t.Destination);

        var map = new Dictionary<(AbstractState A, AbstractState B), AbstractState>();
        var queue = new Queue<(AbstractState A, AbstractState B)>();
        var transitions = new List<Transition>();
        var counter = 0;

        AbstractState Intern(AbstractState qa, AbstractState qb)
        {
            var key = (qa, qb);
            if (map.TryGetValue(key, out var existing)) return existing;
            var st = new State($"p{counter++}", qa.IsMarked && qb.IsMarked ? Marking.Marked : Marking.Unmarked);
            map[key] = st;
            queue.Enqueue(key);
            return st;
        }

        var init = Intern(a.InitialState, b.InitialState);
        while (queue.Count != 0)
        {
            var cur = queue.Dequeue();
            var origin = map[cur];
            foreach (var t in aEdges[cur.A])
            {
                var qbNext = bEdges[(cur.B, t.Trigger)].FirstOrDefault();
                if (qbNext == null) continue;
                var dest = Intern(t.Destination, qbNext);
                transitions.Add(new Transition(origin, t.Trigger, dest));
            }
        }

        return DFA.FromTransitionList(transitions, init, name, alphabet);
    }

    private static DFA ComputeSupCN(
        DFA plant,
        DFA spec,
        HashSet<AbstractEvent> observable,
        bool nonBlocking,
        string name)
    {
        if (plant.Size == 0 || spec.Size == 0)
            return EmptyDfa(name, plant.Events);

        if (nonBlocking)
            return plant.SupremalControllableNormal(spec, observable);

        var markedPlant = MarkAllStates(plant, $"{plant.Name}_allMarked");
        var markedSpec = MarkAllStates(spec, $"{spec.Name}_allMarked");
        var prefixSup = markedPlant.SupremalControllableNormal(markedSpec, observable);
        return RestorePlantMarkings(prefixSup, plant, name);
    }

    // Iteratively remove sinks. Exactly the states from which a hidden cycle is reachable survive.
    // Faulted estimates are closed under all hidden edges; normal estimates exclude fault edges.
    private static HashSet<AbstractState> CanDivergeSilently(
        FaultLabeledObserver observer, HashSet<AbstractEvent> observable, HashSet<AbstractEvent> excluded = null)
    {
        var incoming = observer.Edges.Keys.ToDictionary(q => q, _ => new List<AbstractState>());
        var degree = new Dictionary<AbstractState, int>();
        var sinks = new Queue<AbstractState>();
        foreach (var pair in observer.Edges)
        {
            var count = 0;
            foreach (var (ev, to) in pair.Value)
            {
                if (observable.Contains(ev) || excluded?.Contains(ev) == true) continue;
                incoming[to].Add(pair.Key);
                count++;
            }
            degree[pair.Key] = count;
            if (count == 0) sinks.Enqueue(pair.Key);
        }

        while (sinks.Count != 0)
            foreach (var predecessor in incoming[sinks.Dequeue()])
                if (--degree[predecessor] == 0) sinks.Enqueue(predecessor);

        return degree.Where(p => p.Value > 0).Select(p => p.Key).ToHashSet();
    }

    private static DFA BuildObserverSpecification<T>(
        T initial, Func<T, IEnumerable<(AbstractEvent Event, T Target)>> successors,
        AbstractEvent[] unobservable, IEnumerable<AbstractEvent> alphabet, string name)
    {
        var states = new Dictionary<T, AbstractState>();
        var queue = new Queue<T>();
        var transitions = new List<Transition>();

        AbstractState Intern(T key)
        {
            if (states.TryGetValue(key, out var existing)) return existing;
            var state = new State($"o{states.Count}", Marking.Marked);
            states.Add(key, state);
            queue.Enqueue(key);
            return state;
        }

        var start = Intern(initial);
        while (queue.Count != 0)
        {
            var key = queue.Dequeue();
            var origin = states[key];
            foreach (var ev in unobservable) transitions.Add(new Transition(origin, ev, origin));
            foreach (var (ev, target) in successors(key))
                transitions.Add(new Transition(origin, ev, Intern(target)));
        }
        return DFA.FromTransitionList(transitions, start, name, alphabet);
    }

    private sealed class ObligationState
    {
        internal readonly int Estimate;
        internal readonly AbstractState[] Required;
        internal readonly Dictionary<AbstractEvent, ObligationState> Next = new();
        internal ObligationState WithOptionalFault;
        internal bool Safe;
        internal int Rank;
        internal int SccId = -1;

        internal ObligationState(int estimate, AbstractState[] required, HashSet<AbstractState> divergent)
        {
            Estimate = estimate;
            Required = required;
            Safe = !required.Any(divergent.Contains);
        }

        // Any pending cycle lies inside one SCC, where every kept edge decreases rank.
        internal bool Allows(ObligationState target) => target.Safe &&
            (Required.Length == 0 || target.Required.Length == 0 || target.SccId != SccId || target.Rank < Rank);
    }

    private static DFA PrognosisSpecification(FaultLabeledObserver observer, HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent> observable, AbstractEvent[] unobservable, IEnumerable<AbstractEvent> alphabet,
        bool nonBlocking, out DFA preferred)
    {
        preferred = null;
        const string name = "PrognosisSpec";
        var divergent = CanDivergeSilently(observer, observable, faults);
        var normal = observer.Estimates.Select(y => y.Where(p => !p.Faulted).Select(p => p.State).ToArray()).ToArray();
        var imminent = new bool[normal.Length];
        var optional = new HashSet<AbstractEvent>[normal.Length];
        for (var y = 0; y < normal.Length; y++)
        {
            optional[y] = new HashSet<AbstractEvent>();
            foreach (var q in normal[y])
            foreach (var (ev, _) in observer.Edges[q])
            {
                if (!faults.Contains(ev)) continue;
                if (!observable.Contains(ev) || !ev.IsControllable) imminent[y] = true;
                else optional[y].Add(ev);
            }
        }

        // U starts empty or equal to E_n(y). For a non-fault observation, the image of
        // E_n(y) closed under hidden non-fault edges is exactly E_n(y'): faulted runs
        // never become normal again. A fault observation gives the empty set. Thus a
        // single bit distinguishes all reachable U, even when histories merge at y.
        var arena = new Dictionary<(int, bool), ObligationState>();
        var queue = new Queue<ObligationState>();
        ObligationState Intern(int y, bool pending)
        {
            pending = imminent[y] || (pending && normal[y].Length != 0);
            if (arena.TryGetValue((y, pending), out var existing)) return existing;
            var state = new ObligationState(y, pending ? normal[y] : Array.Empty<AbstractState>(), divergent);
            arena.Add((y, pending), state);
            queue.Enqueue(state);
            return state;
        }

        var initial = Intern(0, false);
        while (queue.Count != 0)
        {
            var state = queue.Dequeue();
            var y = state.Estimate;
            var pending = state.Required.Length != 0;
            if (!pending && optional[y].Count != 0) state.WithOptionalFault = Intern(y, true);
            foreach (var edge in observer.Next[y])
            {
                if (!pending && optional[y].Contains(edge.Key)) continue;
                state.Next.Add(edge.Key, Intern(edge.Value, pending && !faults.Contains(edge.Key)));
            }
        }

        SolveObligations(arena.Values, observer, observable);
        if (!initial.Safe) return EmptyDfa(name, alphabet);
        AssignPendingSccIds(arena.Values);

        IEnumerable<(AbstractEvent Event, ObligationState Target)> Successors(ObligationState state)
        {
            // Enabling an optional first fault commits the entire control decision,
            // including all non-fault alternatives, to the winning full obligation.
            if (state.WithOptionalFault?.Safe == true) state = state.WithOptionalFault;
            foreach (var edge in state.Next)
                if (state.Allows(edge.Value)) yield return (edge.Key, edge.Value);
        }

        // Preserve the nonblocking overload's preference for an already predictable
        // branch over forcing a fault by cutting a competing continuation at entry.
        // Never apply this preference to a pending obligation or an uncontrollable entry.
        if (nonBlocking && initial.Required.Length == 0)
        {
            var repaired = arena.Values.Where(s => s.Safe && imminent[s.Estimate] &&
                s.Next.Values.Any(target => !s.Allows(target))).ToHashSet();
            if (repaired.Count != 0 && arena.Values.Any(s => s.Safe && imminent[s.Estimate] && !repaired.Contains(s)))
            {
                preferred = BuildObserverSpecification(initial, s => Successors(s).Where(edge =>
                    s.Required.Length != 0 || !edge.Event.IsControllable || !repaired.Contains(edge.Target)),
                    unobservable, alphabet, name);
            }
        }
        return BuildObserverSpecification(initial, Successors, unobservable, alphabet, name);
    }

    private static void AssignPendingSccIds(IEnumerable<ObligationState> arena)
    {
        static bool IsSafePending(ObligationState s) => s.Safe && s.Required.Length != 0;

        var pending = arena.Where(IsSafePending);
        var edges = pending.SelectMany(s => s.Next.Values.Where(IsSafePending), (s, t) => (s, t));
        var components = edges.StronglyConnectedComponents(ReferenceEquals);
        for (var id = 0; id < components.Count; id++)
            foreach (var state in components[id]) state.SccId = id;

        // The edge-based Tarjan helper omits isolated vertices, each a singleton SCC.
        var nextId = components.Count;
        foreach (var state in pending)
            if (state.SccId == -1) state.SccId = nextId++;
    }

    private static void SolveObligations(IEnumerable<ObligationState> arena, FaultLabeledObserver observer,
        HashSet<AbstractEvent> observable)
    {
        // Greatest safe region. Recompute the least draining attractor whenever an
        // uncontrollable exit or an undrainable obligation removes a safe state.
        bool changed;
        do
        {
            foreach (var state in arena)
                state.Rank = state.Required.Length == 0 ? -1 : int.MaxValue;

            for (var round = 0; ; round++)
            {
                var added = false;
                foreach (var state in arena)
                {
                    if (!state.Safe || state.Rank != int.MaxValue) continue;
                    bool Allowed(AbstractEvent ev) => state.Next[ev].Safe && state.Next[ev].Rank < round;
                    if (state.Next.Keys.Any(ev => !ev.IsControllable && !Allowed(ev))) continue;
                    if (!state.Required.All(q => observer.Edges[q].Any(edge =>
                            !observable.Contains(edge.Event) || Allowed(edge.Event)))) continue;
                    state.Rank = round;
                    added = true;
                }
                if (!added) break;
            }

            changed = false;
            foreach (var state in arena)
            {
                if (!state.Safe) continue;
                if (state.Rank == int.MaxValue || (state.Required.Length == 0 &&
                    state.Next.Any(edge => !edge.Key.IsControllable && !edge.Value.Safe)))
                {
                    state.Safe = false;
                    changed = true;
                }
            }
        } while (changed);
    }

    private static DFA DiagnosisSpecification(FaultLabeledObserver observer, HashSet<AbstractEvent> observable,
        AbstractEvent[] unobservable, IEnumerable<AbstractEvent> alphabet)
    {
        const string name = "DiagnosisSpec";
        var bound = Math.Max(1, observer.Estimates.Count);
        var divergent = CanDivergeSilently(observer, observable);
        var uncertain = observer.Estimates.Select(y => y.Any(p => p.Faulted) && y.Any(p => !p.Faulted)).ToArray();
        var forbidden = observer.Estimates.Select((y, i) => uncertain[i] &&
            y.Any(p => p.Faulted && divergent.Contains(p.State))).ToArray();
        if (forbidden[0]) return EmptyDfa(name, alphabet);

        // Only observations extending a previously faulted run count towards the delay.
        // An uncertain successor can instead be due solely to a new hidden fault.
        var carried = observer.Estimates.Select(y => y.Where(p => p.Faulted)
            .SelectMany(p => observer.Edges[p.State]).Select(edge => edge.Event).ToHashSet()).ToArray();

        IEnumerable<(AbstractEvent, (int, int))> Successors((int Y, int Delay) state)
        {
            foreach (var edge in observer.Next[state.Y])
            {
                var target = edge.Value;
                if (forbidden[target]) continue;
                var delay = -1;
                if (uncertain[target])
                    delay = state.Delay >= 0 && carried[state.Y].Contains(edge.Key) ? state.Delay + 1 : 0;
                if (delay < bound) yield return (edge.Key, (target, delay));
            }
        }

        return BuildObserverSpecification((0, uncertain[0] ? 0 : -1), Successors, unobservable, alphabet, name);
    }

    /// <summary>
    /// Synthesizes a controllable and normal partial-observation supervisor that enforces fault prognosability
    /// (predictability) on <paramref name="plant"/>.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton <c>G</c>.</param>
    /// <param name="faultEvents">The set of fault events to be made prognosable.</param>
    /// <param name="observableEvents">The set of observable events retained by projection <c>P</c>.</param>
    /// <param name="nonBlocking">If <c>true</c>, enforces nonblocking with respect to the marked states of <paramref name="plant"/>.</param>
    /// <param name="specification">Optional initial legal specification <c>E</c> to satisfy in addition to prognosability.</param>
    /// <returns>
    /// A controllable, normal (and optionally nonblocking) supervisor DFA whose language is prognosable
    /// with respect to <paramref name="faultEvents"/> and <paramref name="observableEvents"/>; returns an empty DFA
    /// if the initial obligation is losing or the nonblocking refinement leaves no solution.
    /// </returns>
    /// <remarks>
    /// <para>
    /// For the active prognosis problem of Hu et al. (arXiv:2512.10684, 2025), the arena pairs a
    /// fault-labeled observer estimate with the fault-free states that must inevitably reach a fault.
    /// A greatest safe fixed point encloses a least attractor: obligations must drain without a hidden
    /// fault-free cycle, a deadlock, or disabling any uncontrollable event. An enabled observable
    /// first fault also commits the entire fault-free estimate to this obligation.
    /// </para>
    /// <para>
    /// With <paramref name="nonBlocking"/> false, synthesis is existence-complete: the result is empty
    /// if and only if no nonempty controllable, normal, prognosable supervisor satisfies the specification.
    /// A repeatable controllable fault-free cycle after a boundary can be unwound arbitrarily many
    /// times before forcing a fault, so an unrestricted supremal sublanguage need not exist. In the
    /// safe pending-obligation graph, the policy preserves all edges between strongly connected
    /// components and requires a strict rank decrease only within each component.
    /// With nonblocking enabled, the method rechecks predictability after trimming and prefers avoiding
    /// controllable entries that would force faults if an alternative preserves all reachable fault labels.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static DFA SynthesizeActivePrognosableSupervisor(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        bool nonBlocking = true,
        DFA specification = null)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var observable = ToEventSet(observableEvents, nameof(observableEvents));
        var resultName = $"ActivePrognosis({plant.Name})";

        if (plant.Size == 0) return EmptyDfa(resultName, plant.Events);

        var unobservable = plant.Events.Where(e => !observable.Contains(e)).ToArray();
        var current = specification == null
            ? (nonBlocking ? ComputeSupCN(plant, plant, observable, true, resultName) : plant)
            : ComputeSupCN(plant, specification, observable, nonBlocking, resultName);

        if (current.Size == 0) return EmptyDfa(resultName, plant.Events);

        while (current.Size > 0)
        {
            if (current.IsPredictable(faults, observable, out _))
                return current;

            var observer = new FaultLabeledObserver(current, faults, observable);
            var spec = PrognosisSpecification(observer, faults, observable, unobservable, plant.Events,
                nonBlocking, out var preferred);
            var combined = IntersectSameAlphabet(current, spec, plant.Events, "CombinedPrognosisSpec");
            var next = ComputeSupCN(plant, combined, observable, nonBlocking, resultName);
            if (!nonBlocking || next.Size == 0) return next;
            if (preferred != null)
            {
                var restricted = IntersectSameAlphabet(next, preferred, plant.Events, "PreferredPrognosisSpec");
                var candidate = ComputeSupCN(plant, restricted, observable, true, resultName);
                var retained = candidate.Transitions.Select(t => t.Trigger).Where(faults.Contains).ToHashSet();
                if (retained.Count != 0 && retained.IsSupersetOf(next.Transitions.Select(t => t.Trigger).Where(faults.Contains))
                    && candidate.IsPredictable(faults, observable, out _)) return candidate;
            }
            if (next.IsGeneratedLanguageEquivalent(current)) break;
            current = next;
        }

        return EmptyDfa(resultName, plant.Events);
    }

    /// <summary>
    /// Synthesizes a controllable and normal partial-observation supervisor that enforces fault prognosability
    /// on a modular plant composed of parallel components.
    /// </summary>
    /// <param name="plants">Nonempty collection of plant components.</param>
    /// <param name="faultEvents">The set of fault events to be made prognosable.</param>
    /// <param name="observableEvents">The set of observable events retained by projection <c>P</c>.</param>
    /// <param name="nonBlocking">If <c>true</c>, enforces nonblocking with respect to the composed plant's marked states.</param>
    /// <param name="specifications">Optional collection of legal specification components.</param>
    /// <returns>
    /// A controllable, normal (and optionally nonblocking) supervisor DFA enforcing prognosability on the modular plant.
    /// </returns>
    /// <remarks>
    /// Parallel composition combines the plant components and, separately, the optional specification
    /// components. Synthesis is monolithic, not the decentralized local-supervisor construction of
    /// Section VI of Hu et al. (arXiv:2512.10684, 2025).
    /// </remarks>
    /// <exception cref="ArgumentNullException">Any required collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A component collection is empty or contains <c>null</c>.</exception>
    public static DFA SynthesizeActivePrognosableSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        bool nonBlocking = true,
        IEnumerable<DFA> specifications = null)
    {
        var composedPlant = ComposeComponents(plants, nameof(plants));
        var composedSpec = specifications == null ? null : ComposeComponents(specifications, nameof(specifications));
        return SynthesizeActivePrognosableSupervisor(composedPlant, faultEvents, observableEvents, nonBlocking, composedSpec);
    }

    /// <summary>
    /// Synthesizes a controllable and normal partial-observation supervisor that enforces fault diagnosability
    /// on <paramref name="plant"/>.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton <c>G</c>.</param>
    /// <param name="faultEvents">The set of fault events to be made diagnosable.</param>
    /// <param name="observableEvents">The set of observable events retained by projection <c>P</c>.</param>
    /// <param name="nonBlocking">If <c>true</c>, enforces nonblocking with respect to the marked states of <paramref name="plant"/>.</param>
    /// <param name="specification">Optional initial legal specification <c>E</c> to satisfy in addition to diagnosability.</param>
    /// <returns>
    /// A controllable, normal (and optionally nonblocking) supervisor DFA whose language is diagnosable
    /// with respect to <paramref name="faultEvents"/> and <paramref name="observableEvents"/>; returns an empty DFA
    /// if no nonempty supervisor satisfies the bounded diagnosis specification and control constraints.
    /// </returns>
    /// <remarks>
    /// An already diagnosable legal closed loop is returned unchanged. Otherwise, following Hu et al.
    /// (arXiv:2512.10684, 2025), Algorithm 1 and Theorem 2, with Propositions 2 and 5, synthesis
    /// computes the supremal controllable, normal, N_o-diagnosable sublanguage for the bounded observer
    /// specification. The bound <c>N_o = |Obs(G)|</c> counts observable steps after a fault in the
    /// current legal plant, not observations before it. Uncertain estimates with a hidden faulted
    /// cycle are forbidden even if the observable counter never advances.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static DFA SynthesizeActiveDiagnosableSupervisor(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        bool nonBlocking = true,
        DFA specification = null)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var observable = ToEventSet(observableEvents, nameof(observableEvents));
        var resultName = $"ActiveDiagnosis({plant.Name})";

        if (plant.Size == 0) return EmptyDfa(resultName, plant.Events);

        var unobservable = plant.Events.Where(e => !observable.Contains(e)).ToArray();
        var unobservableSet = new HashSet<AbstractEvent>(unobservable);

        var current = specification == null
            ? (nonBlocking ? ComputeSupCN(plant, plant, observable, true, resultName) : plant)
            : ComputeSupCN(plant, specification, observable, nonBlocking, resultName);

        if (current.Size == 0) return EmptyDfa(resultName, plant.Events);

        while (current.Size > 0)
        {
            if (QuantitativeDiagnosabilityAlgorithms
                .ComputeDiagnosisDelay(current, faults, unobservableSet, out _)
                .HasValue)
            {
                return current;
            }

            var observer = new FaultLabeledObserver(current, faults, observable);
            var spec = DiagnosisSpecification(observer, observable, unobservable, plant.Events);
            var combined = IntersectSameAlphabet(current, spec, plant.Events, "CombinedDiagnosisSpec");
            var next = ComputeSupCN(plant, combined, observable, nonBlocking, resultName);
            if (!nonBlocking || next.Size == 0) return next;
            if (next.IsGeneratedLanguageEquivalent(current)) break;
            current = next;
        }

        return EmptyDfa(resultName, plant.Events);
    }

    /// <summary>
    /// Synthesizes a controllable and normal partial-observation supervisor that enforces fault diagnosability
    /// on a modular plant composed of parallel components.
    /// </summary>
    /// <param name="plants">Nonempty collection of plant components.</param>
    /// <param name="faultEvents">The set of fault events to be made diagnosable.</param>
    /// <param name="observableEvents">The set of observable events retained by projection <c>P</c>.</param>
    /// <param name="nonBlocking">If <c>true</c>, enforces nonblocking with respect to the composed plant's marked states.</param>
    /// <param name="specifications">Optional collection of legal specification components.</param>
    /// <returns>
    /// A controllable, normal (and optionally nonblocking) supervisor DFA enforcing diagnosability on the modular plant.
    /// </returns>
    /// <remarks>
    /// Parallel composition combines the plant components and, separately, the optional specification
    /// components. Synthesis is monolithic, not the decentralized local-supervisor construction of
    /// Section VI of Hu et al. (arXiv:2512.10684, 2025).
    /// </remarks>
    /// <exception cref="ArgumentNullException">Any required collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A component collection is empty or contains <c>null</c>.</exception>
    public static DFA SynthesizeActiveDiagnosableSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        bool nonBlocking = true,
        IEnumerable<DFA> specifications = null)
    {
        var composedPlant = ComposeComponents(plants, nameof(plants));
        var composedSpec = specifications == null ? null : ComposeComponents(specifications, nameof(specifications));
        return SynthesizeActiveDiagnosableSupervisor(composedPlant, faultEvents, observableEvents, nonBlocking, composedSpec);
    }
}
