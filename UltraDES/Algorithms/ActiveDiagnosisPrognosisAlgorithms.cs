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

    private static DFA BuildObserverSpecification(
        FaultLabeledObserver observer,
        HashSet<int> badStates,
        HashSet<(int From, AbstractEvent Event)> disabledEdges,
        IReadOnlyList<AbstractEvent> unobservableEvents,
        IEnumerable<AbstractEvent> plantAlphabet,
        string name)
    {
        if (observer.Estimates.Count == 0 || badStates.Contains(0))
            return EmptyDfa(name, plantAlphabet);

        var allowed = new Dictionary<int, AbstractState>();
        var queue = new Queue<int>();
        allowed[0] = new State("o0", Marking.Marked);
        queue.Enqueue(0);

        var transitions = new List<Transition>();
        while (queue.Count != 0)
        {
            var idx = queue.Dequeue();
            var origin = allowed[idx];

            for (var u = 0; u < unobservableEvents.Count; u++)
                transitions.Add(new Transition(origin, unobservableEvents[u], origin));

            foreach (var kv in observer.Next[idx])
            {
                if (disabledEdges != null && disabledEdges.Contains((idx, kv.Key))) continue;
                if (badStates.Contains(kv.Value)) continue;
                if (!allowed.TryGetValue(kv.Value, out var dest))
                {
                    dest = new State($"o{kv.Value}", Marking.Marked);
                    allowed[kv.Value] = dest;
                    queue.Enqueue(kv.Value);
                }
                transitions.Add(new Transition(origin, kv.Key, dest));
            }
        }

        return DFA.FromTransitionList(transitions, allowed[0], name, plantAlphabet);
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
    /// if no nonempty active prognosable supervisor exists.
    /// </returns>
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

            var classification = current.ClassifyPrognosisStates(faults);
            var boundary = new HashSet<AbstractState>(classification.BoundaryStates);
            var nonIndicators = new HashSet<AbstractState>(classification.NonIndicatorStates);

            var observer = new FaultLabeledObserver(current, faults, observable);
            var badStates = new HashSet<int>();
            for (var i = 0; i < observer.Estimates.Count; i++)
            {
                var hasBoundary = false;
                var hasNonIndicator = false;
                foreach (var (q, faulted) in observer.Estimates[i])
                {
                    if (faulted) continue;
                    if (boundary.Contains(q)) hasBoundary = true;
                    if (nonIndicators.Contains(q)) hasNonIndicator = true;
                    if (hasBoundary && hasNonIndicator) break;
                }
                if (hasBoundary && hasNonIndicator)
                    badStates.Add(i);
            }

            if (badStates.Count == 0 || badStates.Contains(0))
                return EmptyDfa(resultName, plant.Events);

            var specH = BuildObserverSpecification(observer, badStates, null, unobservable, plant.Events, "PrognosisSpec");
            var combinedSpec = IntersectSameAlphabet(current, specH, plant.Events, "CombinedPrognosisSpec");
            var next = ComputeSupCN(plant, combinedSpec, observable, nonBlocking, resultName);
            if (next.Size == 0) return EmptyDfa(resultName, plant.Events);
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
    /// if no nonempty active diagnosable supervisor exists.
    /// </returns>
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
            var uncertain = new HashSet<int>();
            for (var i = 0; i < observer.Estimates.Count; i++)
            {
                var hasN = false;
                var hasY = false;
                foreach (var (_, faulted) in observer.Estimates[i])
                {
                    if (faulted) hasY = true;
                    else hasN = true;
                    if (hasN && hasY) break;
                }
                if (hasN && hasY) uncertain.Add(i);
            }

            var badStates = new HashSet<int>();
            var disabledEdges = new HashSet<(int From, AbstractEvent Event)>();

            // Build twin-observer graph over uncertain observer states: nodes are (qY, qN, obsIdx).
            // Every transition advances qY by one event (unobservable inside obsIdx or synchronized observable).
            var matchCache = new Dictionary<(AbstractState State, AbstractEvent Event), AbstractState[]>();
            AbstractState[] MatchNormal(AbstractState q, AbstractEvent obsEvent)
            {
                var key = (q, obsEvent);
                if (matchCache.TryGetValue(key, out var cached)) return cached;
                var dests = new HashSet<AbstractState>();
                var seen = new HashSet<AbstractState> { q };
                var st = new Stack<AbstractState>();
                st.Push(q);
                while (st.Count != 0)
                {
                    var cur = st.Pop();
                    foreach (var (ev, to) in observer.Edges[cur])
                    {
                        if (faults.Contains(ev)) continue;
                        if (ev.Equals(obsEvent)) dests.Add(to);
                        else if (!observable.Contains(ev) && seen.Add(to)) st.Push(to);
                    }
                }
                return matchCache[key] = dests.ToArray();
            }

            var nodes = new List<(AbstractState QY, AbstractState QN, int Obs)>();
            var nodeIndex = new Dictionary<(AbstractState, AbstractState, int), int>();

            foreach (var obsIdx in uncertain)
            {
                var est = observer.Estimates[obsIdx];
                var ys = est.Where(p => p.Faulted).Select(p => p.State).ToArray();
                var ns = est.Where(p => !p.Faulted).Select(p => p.State).ToArray();
                for (var yi = 0; yi < ys.Length; yi++)
                {
                    for (var ni = 0; ni < ns.Length; ni++)
                    {
                        var key = (ys[yi], ns[ni], obsIdx);
                        nodeIndex[key] = nodes.Count;
                        nodes.Add(key);
                    }
                }
            }

            var adj = new List<(int To, int ObsFrom, AbstractEvent ObsEvent)>[nodes.Count];
            for (var i = 0; i < nodes.Count; i++)
                adj[i] = new List<(int, int, AbstractEvent)>();

            for (var i = 0; i < nodes.Count; i++)
            {
                var (qY, qN, obsIdx) = nodes[i];
                foreach (var (ev, nextY) in observer.Edges[qY])
                {
                    if (!observable.Contains(ev))
                    {
                        if (nodeIndex.TryGetValue((nextY, qN, obsIdx), out var target))
                            adj[i].Add((target, obsIdx, null));
                    }
                    else if (observer.Next[obsIdx].TryGetValue(ev, out var nextObs) && uncertain.Contains(nextObs))
                    {
                        var nTargets = MatchNormal(qN, ev);
                        for (var k = 0; k < nTargets.Length; k++)
                        {
                            if (nodeIndex.TryGetValue((nextY, nTargets[k], nextObs), out var target))
                                adj[i].Add((target, obsIdx, ev));
                        }
                    }
                }
            }

            // Tarjan SCC on twin-observer graph to locate all indeterminate cycles.
            var tIndex = 0;
            var indices = new int[nodes.Count];
            var lowlink = new int[nodes.Count];
            var onStack = new bool[nodes.Count];
            for (var i = 0; i < nodes.Count; i++) indices[i] = -1;
            var tarjanStack = new Stack<int>();

            void StrongConnect(int v)
            {
                indices[v] = tIndex;
                lowlink[v] = tIndex;
                tIndex++;
                tarjanStack.Push(v);
                onStack[v] = true;

                foreach (var edge in adj[v])
                {
                    var w = edge.To;
                    if (indices[w] == -1)
                    {
                        StrongConnect(w);
                        if (lowlink[w] < lowlink[v]) lowlink[v] = lowlink[w];
                    }
                    else if (onStack[w])
                    {
                        if (indices[w] < lowlink[v]) lowlink[v] = indices[w];
                    }
                }

                if (lowlink[v] == indices[v])
                {
                    var scc = new HashSet<int>();
                    while (true)
                    {
                        var w = tarjanStack.Pop();
                        onStack[w] = false;
                        scc.Add(w);
                        if (w == v) break;
                    }

                    // Check if SCC contains a cycle (at least one internal edge).
                    var hasCycle = false;
                    var obsEdgesInScc = new List<(int ObsFrom, AbstractEvent ObsEvent)>();
                    var hasUnobsCycleOnly = true;

                    foreach (var u in scc)
                    {
                        foreach (var edge in adj[u])
                        {
                            if (!scc.Contains(edge.To)) continue;
                            hasCycle = true;
                            if (edge.ObsEvent != null)
                            {
                                hasUnobsCycleOnly = false;
                                obsEdgesInScc.Add((edge.ObsFrom, edge.ObsEvent));
                            }
                        }
                    }

                    if (!hasCycle) return;

                    if (hasUnobsCycleOnly)
                    {
                        foreach (var u in scc) badStates.Add(nodes[u].Obs);
                    }
                    else
                    {
                        var controllableEdge = obsEdgesInScc.FirstOrDefault(e => e.ObsEvent.IsControllable);
                        if (controllableEdge.ObsEvent != null)
                        {
                            disabledEdges.Add(controllableEdge);
                        }
                        else
                        {
                            foreach (var u in scc) badStates.Add(nodes[u].Obs);
                        }
                    }
                }
            }

            for (var i = 0; i < nodes.Count; i++)
                if (indices[i] == -1) StrongConnect(i);

            if ((badStates.Count == 0 && disabledEdges.Count == 0) || badStates.Contains(0))
                return EmptyDfa(resultName, plant.Events);

            var specH = BuildObserverSpecification(observer, badStates, disabledEdges, unobservable, plant.Events, "DiagnosisSpec");
            var combinedSpec = IntersectSameAlphabet(current, specH, plant.Events, "CombinedDiagnosisSpec");
            var next = ComputeSupCN(plant, combinedSpec, observable, nonBlocking, resultName);
            if (next.Size == 0) return EmptyDfa(resultName, plant.Events);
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
