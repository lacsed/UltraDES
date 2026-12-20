using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.Timed;

/// <summary>
/// Supervisory control of timed discrete-event systems (TDES) in the discrete-time framework of Brandin and Wonham:
/// a global <c>tick</c> event, forcible events that can preempt <c>tick</c>, TDES controllability, supremal controllable
/// sublanguage and monolithic supervisor synthesis.
/// </summary>
/// <remarks>
/// <para>
/// Reference: B. A. Brandin and W. M. Wonham, "Supervisory control of timed discrete-event systems", IEEE Transactions on
/// Automatic Control 39(2), 1994, pp. 329-342, doi:10.1109/9.272327. A TDES is an ordinary automaton over
/// <c>Sigma = Sigma_act + {tick}</c>, typically the timed transition graph of an <see cref="ActivityTransitionGraph"/> or
/// the synchronous product of several of them. Events are <i>prohibitible</i> (controllable, <see cref="AbstractEvent.IsControllable"/>)
/// or not; <c>tick</c> is not prohibitible, but it can be <i>preempted</i> by a forcible event: a supervisor may forbid
/// <c>tick</c> in a state where it keeps some eligible forcible event enabled, which will then occur before the next tick.
/// </para>
/// <para>
/// <b>Controllability.</b> <c>K</c> is controllable with respect to <c>G</c> if for every prefix <c>s</c> of <c>K</c>:
/// <c>Elig_K(s) ⊇ Elig_G(s) ∩ (Sigma_u ∪ {tick})</c> when <c>Elig_K(s) ∩ Sigma_for = ∅</c>, and
/// <c>Elig_K(s) ⊇ Elig_G(s) ∩ Sigma_u</c> otherwise, where <c>Sigma_u</c> are the uncontrollable activity events and
/// <c>Sigma_for</c> the forcible ones (Brandin and Wonham 1994). The supremal controllable sublanguage exists and is
/// computed here by the usual fixpoint on the product of plant and specification. Without forcible events this is
/// exactly Ramadge-Wonham controllability with <c>tick</c> uncontrollable.
/// </para>
/// <para>
/// Forcible events are given as a set because forcibility is independent of controllability: an uncontrollable event
/// can be forcible and a controllable one need not be.
/// </para>
/// </remarks>
public static class TdesSupervisoryControl
{
    /// <summary>
    /// Gets the default <c>tick</c> event: an uncontrollable <see cref="Event"/> named <c>tick</c> (events are equal by
    /// name and controllability, so any uncontrollable event named <c>tick</c> is the same event).
    /// </summary>
    public static Event DefaultTick { get; } = new Event("tick", Controllability.Uncontrollable);

    /// <summary>
    /// Determines whether the closed-loop behaviour <c>L(G) ∩ L(S)</c> is controllable with respect to the TDES
    /// <paramref name="plant"/> in the sense of Brandin and Wonham (IEEE TAC 1994, doi:10.1109/9.272327).
    /// </summary>
    /// <param name="plant">The TDES plant <c>G</c> whose closed-loop behaviour is checked.</param>
    /// <param name="supervisor">
    /// The candidate <c>S</c>; events outside its alphabet are never restricted by it.
    /// </param>
    /// <param name="forcibleEvents">The forcible events <c>Sigma_for</c>.</param>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="DefaultTick"/>.</param>
    /// <returns><c>true</c> if the closed loop is TDES-controllable.</returns>
    /// <remarks>Explores the reachable pairs of states; time <c>O(|Q_G| |Q_S| |Sigma|)</c>.</remarks>
    public static bool IsControllable(DeterministicFiniteAutomaton plant, DeterministicFiniteAutomaton supervisor,
        IEnumerable<AbstractEvent> forcibleEvents, AbstractEvent tick = null) =>
        ControllabilityViolations(plant, supervisor, forcibleEvents, tick).Count == 0;

    /// <summary>
    /// Returns the reachable closed-loop states where TDES controllability fails, with the event that the supervisor
    /// illegally disables (an uncontrollable activity event, or <c>tick</c> with no forcible event enabled).
    /// </summary>
    /// <param name="plant">The TDES plant <c>G</c> whose closed-loop behaviour is checked.</param>
    /// <param name="supervisor">The candidate supervisor <c>S</c>; events outside its alphabet are never restricted by it.</param>
    /// <param name="forcibleEvents">The forcible events <c>Sigma_for</c>, which may preempt <c>tick</c>.</param>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="DefaultTick"/>.</param>
    /// <returns>The violations as (plant state, supervisor state, event).</returns>
    /// <remarks>Definition of Brandin and Wonham (IEEE TAC 1994, doi:10.1109/9.272327).</remarks>
    public static IReadOnlyList<(AbstractState PlantState, AbstractState SupervisorState, AbstractEvent Event)> ControllabilityViolations(
        DeterministicFiniteAutomaton plant, DeterministicFiniteAutomaton supervisor, IEnumerable<AbstractEvent> forcibleEvents, AbstractEvent tick = null)
    {
        var p = new Product(plant, supervisor, forcibleEvents, tick);
        var result = new List<(AbstractState, AbstractState, AbstractEvent)>();
        var alive = Enumerable.Repeat(true, p.Count).ToArray();
        for (var x = 0; x < p.Count; x++)
        {
            var bad = p.DisabledIllegally(x, alive);
            if (bad != null) result.Add((p.PlantStates[p.Pairs[x].G], p.SpecStates[p.Pairs[x].S], bad));
        }
        return result;
    }

    /// <summary>
    /// Computes the supremal TDES-controllable (and, by default, nonblocking) sublanguage of
    /// <c>L_m(G) ∩ L_m(E)</c> and returns it as a supervisor automaton (Brandin and Wonham, IEEE TAC 1994,
    /// doi:10.1109/9.272327).
    /// </summary>
    /// <param name="plant">The TDES <c>G</c> (it should contain <c>tick</c>).</param>
    /// <param name="specification">The specification <c>E</c>; events outside its alphabet are unrestricted.</param>
    /// <param name="forcibleEvents">The forcible events <c>Sigma_for</c>, which may preempt <c>tick</c>.</param>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="DefaultTick"/>.</param>
    /// <param name="nonBlocking">Whether to require nonblocking (trim result).</param>
    /// <returns>
    /// The supervisor over pairs (plant state, specification state), or an empty automaton when no supervisor exists.
    /// A state is marked when both components are marked.
    /// </returns>
    /// <remarks>
    /// A worklist propagates removals through incoming transitions whenever an uncontrollable activity is lost or
    /// neither <c>tick</c> nor a forcible alternative remains available for a plant tick. Each transition is processed
    /// at most once for propagation. When <paramref name="nonBlocking"/> is set, backward searches from marked states
    /// reuse the same reverse graph until all remaining states are coaccessible.
    /// </remarks>
    public static DeterministicFiniteAutomaton SupremalControllableSublanguage(DeterministicFiniteAutomaton plant,
        DeterministicFiniteAutomaton specification, IEnumerable<AbstractEvent> forcibleEvents, AbstractEvent tick = null, bool nonBlocking = true)
    {
        var p = new Product(plant, specification, forcibleEvents, tick);
        var alive = p.ControllableStates(nonBlocking);
        return p.Build(alive, $"TdesSup({plant.Name},{specification.Name})");
    }

    /// <summary>
    /// Synthesizes the monolithic TDES supervisor: the plants and the specifications are composed by synchronous product
    /// and <see cref="SupremalControllableSublanguage"/> is applied (Brandin and Wonham, IEEE TAC 1994,
    /// doi:10.1109/9.272327).
    /// </summary>
    /// <param name="plants">The plant TDES (for example timed transition graphs); all share <c>tick</c>.</param>
    /// <param name="specifications">The specification TDES whose synchronous product gives the specification <c>E</c>; events outside a specification's alphabet are unrestricted by it.</param>
    /// <param name="forcibleEvents">The forcible events <c>Sigma_for</c>, which may preempt <c>tick</c>.</param>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="DefaultTick"/>.</param>
    /// <param name="nonBlocking">Whether the supervisor must be nonblocking (trimmed, so every generated string can be extended to a marked one).</param>
    /// <returns>The supervisor, or an empty automaton.</returns>
    public static DeterministicFiniteAutomaton MonolithicSupervisor(IEnumerable<DeterministicFiniteAutomaton> plants,
        IEnumerable<DeterministicFiniteAutomaton> specifications, IEnumerable<AbstractEvent> forcibleEvents, AbstractEvent tick = null, bool nonBlocking = true)
    {
        var plantList = (plants ?? throw new ArgumentNullException(nameof(plants))).ToList();
        var specList = (specifications ?? throw new ArgumentNullException(nameof(specifications))).ToList();
        if (plantList.Count == 0) throw new ArgumentException("At least one plant is needed.", nameof(plants));
        var g = plantList.Count == 1 ? plantList[0] : DeterministicFiniteAutomaton.ParallelComposition(plantList);
        var e = specList.Count == 0 ? g : specList.Count == 1 ? specList[0] : DeterministicFiniteAutomaton.ParallelComposition(specList);
        return SupremalControllableSublanguage(g, e, forcibleEvents, tick, nonBlocking);
    }

    /// <summary>
    /// Returns the reachable closed-loop states where the plant allows <c>tick</c> but the supervisor forbids it, i.e. where
    /// the supervisor preempts time by forcing an enabled forcible event (Brandin and Wonham, IEEE TAC 1994,
    /// doi:10.1109/9.272327).
    /// </summary>
    /// <param name="plant">The TDES plant <c>G</c>.</param>
    /// <param name="supervisor">The supervisor <c>S</c> whose preemptions of <c>tick</c> are reported.</param>
    /// <param name="forcibleEvents">The forcible events <c>Sigma_for</c>, which may preempt <c>tick</c>.</param>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="DefaultTick"/>.</param>
    /// <returns>For each such state, the plant and supervisor states and the forcible events enabled there.</returns>
    public static IReadOnlyList<(AbstractState PlantState, AbstractState SupervisorState, IReadOnlyList<AbstractEvent> ForcedEvents)> TickPreemptions(
        DeterministicFiniteAutomaton plant, DeterministicFiniteAutomaton supervisor, IEnumerable<AbstractEvent> forcibleEvents, AbstractEvent tick = null)
    {
        var p = new Product(plant, supervisor, forcibleEvents, tick);
        var result = new List<(AbstractState, AbstractState, IReadOnlyList<AbstractEvent>)>();
        for (var x = 0; x < p.Count; x++)
        {
            var (g, s) = p.Pairs[x];
            if (!p.PlantDelta[g].ContainsKey(p.Tick) || p.Next(x, p.Tick) >= 0) continue;
            var forced = p.PlantDelta[g].Keys.Where(e => p.Forcible.Contains(e) && p.Next(x, e) >= 0).ToList();
            result.Add((p.PlantStates[g], p.SpecStates[s], forced));
        }
        return result;
    }

    /// <summary>
    /// Determines whether a TDES is activity-loop-free: no reachable cycle consists only of activity events, so time
    /// always eventually advances (the standing assumption of Brandin and Wonham, IEEE TAC 1994, doi:10.1109/9.272327).
    /// </summary>
    /// <param name="tdes">The TDES to inspect, over activity events and <c>tick</c>.</param>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="DefaultTick"/>.</param>
    /// <returns><c>true</c> if every reachable cycle contains <c>tick</c>.</returns>
    public static bool IsActivityLoopFree(DeterministicFiniteAutomaton tdes, AbstractEvent tick = null)
    {
        if (tdes == null) throw new ArgumentNullException(nameof(tdes));
        tick ??= DefaultTick;
        var adjacency = new Dictionary<AbstractState, List<AbstractState>>();
        foreach (var t in tdes.Transitions)
        {
            if (t.Trigger.Equals(tick)) continue;
            if (!adjacency.TryGetValue(t.Origin, out var l)) adjacency[t.Origin] = l = new List<AbstractState>();
            l.Add(t.Destination);
        }
        // Iterative three-colour DFS for a cycle without tick.
        var colour = new Dictionary<AbstractState, int>();
        foreach (var root in tdes.States)
        {
            if (colour.ContainsKey(root)) continue;
            var stack = new Stack<(AbstractState Node, int Next)>();
            stack.Push((root, 0));
            colour[root] = 1;
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                var succ = adjacency.TryGetValue(node, out var l) ? l : null;
                if (succ != null && next < succ.Count)
                {
                    stack.Push((node, next + 1));
                    var child = succ[next];
                    if (!colour.TryGetValue(child, out var c)) { colour[child] = 1; stack.Push((child, 0)); }
                    else if (c == 1) return false;
                }
                else colour[node] = 2;
            }
        }
        return true;
    }

    /// <summary>Explicit reachable product of a plant and a specification or supervisor.</summary>
    private sealed class Product
    {
        public readonly AbstractEvent Tick;
        public readonly HashSet<AbstractEvent> Forcible;
        public readonly AbstractState[] PlantStates;
        public readonly AbstractState[] SpecStates;
        public readonly Dictionary<AbstractEvent, int>[] PlantDelta;
        private readonly Dictionary<AbstractEvent, int>[] _specDelta;
        private readonly HashSet<AbstractEvent> _specAlphabet;
        public readonly List<(int G, int S)> Pairs = new List<(int, int)>();
        private readonly List<Dictionary<AbstractEvent, int>> _next = new List<Dictionary<AbstractEvent, int>>();
        private readonly AbstractEvent[] _alphabet;

        public Product(DeterministicFiniteAutomaton plant, DeterministicFiniteAutomaton spec, IEnumerable<AbstractEvent> forcible, AbstractEvent tick)
        {
            if (plant == null) throw new ArgumentNullException(nameof(plant));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            Tick = tick ?? DefaultTick;
            Forcible = new HashSet<AbstractEvent>(forcible ?? throw new ArgumentNullException(nameof(forcible)));
            (PlantStates, PlantDelta) = Index(plant);
            (SpecStates, _specDelta) = Index(spec);
            _specAlphabet = new HashSet<AbstractEvent>(spec.Events);
            _alphabet = plant.Events.Union(spec.Events).ToArray();
            if (PlantStates.Length == 0 || SpecStates.Length == 0) return;

            var index = new Dictionary<(int, int), int>();
            int Get(int g, int s)
            {
                if (!index.TryGetValue((g, s), out var i))
                {
                    i = Pairs.Count;
                    index[(g, s)] = i;
                    Pairs.Add((g, s));
                    _next.Add(null);
                }
                return i;
            }
            Get(0, 0);
            for (var x = 0; x < Pairs.Count; x++)
            {
                var (g, s) = Pairs[x];
                var map = new Dictionary<AbstractEvent, int>();
                foreach (var kv in PlantDelta[g])
                {
                    var sNext = s;
                    if (_specAlphabet.Contains(kv.Key) && !_specDelta[s].TryGetValue(kv.Key, out sNext)) continue;
                    map[kv.Key] = Get(kv.Value, sNext);
                }
                _next[x] = map;
            }
        }

        public int Count => Pairs.Count;

        public int Next(int x, AbstractEvent e) => _next[x].TryGetValue(e, out var y) ? y : -1;

        /// <summary>Returns an event the candidate disables illegally at <paramref name="x"/>, or null.</summary>
        public AbstractEvent DisabledIllegally(int x, bool[] alive)
        {
            var g = Pairs[x].G;
            var forcing = false;
            foreach (var e in Forcible)
            {
                var y = Next(x, e);
                if (y >= 0 && alive[y]) { forcing = true; break; }
            }
            foreach (var kv in PlantDelta[g])
            {
                var e = kv.Key;
                if (e.IsControllable && !e.Equals(Tick)) continue;
                var y = Next(x, e);
                if (y >= 0 && alive[y]) continue;
                if (e.Equals(Tick) && forcing) continue;
                return e;
            }
            return null;
        }

        public bool[] ControllableStates(bool nonBlocking)
        {
            var alive = Enumerable.Repeat(true, Count).ToArray();
            var incoming = new List<(int Source, bool Mandatory, bool SupportsTick)>[Count];
            var tickSupport = new int[Count];
            var removed = new Queue<int>();

            void Remove(int x)
            {
                if (!alive[x]) return;
                alive[x] = false;
                removed.Enqueue(x);
            }

            for (var x = 0; x < Count; x++)
            {
                var plant = PlantDelta[Pairs[x].G];
                var needsTick = plant.ContainsKey(Tick);
                foreach (var e in plant.Keys)
                {
                    var mandatory = !e.IsControllable && !e.Equals(Tick);
                    var y = Next(x, e);
                    if (y < 0)
                    {
                        if (mandatory) Remove(x);
                        continue;
                    }

                    // Each live tick or forcible transition is one way to satisfy a plant tick.
                    var supportsTick = needsTick && (e.Equals(Tick) || Forcible.Contains(e));
                    if (supportsTick) tickSupport[x]++;
                    (incoming[y] ??= new List<(int, bool, bool)>()).Add((x, mandatory, supportsTick));
                }
                if (needsTick && tickSupport[x] == 0) Remove(x);
            }

            var co = nonBlocking ? new bool[Count] : null;
            var stack = nonBlocking ? new Stack<int>() : null;
            var needsTrim = nonBlocking;
            do
            {
                while (removed.Count > 0)
                {
                    var preds = incoming[removed.Dequeue()];
                    if (preds == null) continue;
                    foreach (var (x, mandatory, supportsTick) in preds)
                    {
                        if (!alive[x]) continue;
                        if (mandatory || (supportsTick && --tickSupport[x] == 0))
                        {
                            Remove(x);
                            needsTrim = nonBlocking;
                        }
                    }
                }

                // Trimming alone cannot invalidate a surviving path to a marked state.
                if (!needsTrim || Count == 0 || !alive[0]) break;
                needsTrim = false;
                Array.Clear(co, 0, Count);
                for (var x = 0; x < Count; x++)
                    if (alive[x] && IsMarked(x)) { co[x] = true; stack.Push(x); }
                while (stack.Count > 0)
                {
                    var preds = incoming[stack.Pop()];
                    if (preds == null) continue;
                    foreach (var pred in preds)
                    {
                        var x = pred.Source;
                        if (!alive[x] || co[x]) continue;
                        co[x] = true;
                        stack.Push(x);
                    }
                }
                for (var x = 0; x < Count; x++)
                    if (alive[x] && !co[x]) Remove(x);
            } while (removed.Count > 0);

            return alive;
        }

        private bool IsMarked(int x) => PlantStates[Pairs[x].G].IsMarked && SpecStates[Pairs[x].S].IsMarked;

        public DeterministicFiniteAutomaton Build(bool[] alive, string name)
        {
            if (Count == 0 || !alive[0])
            {
                var dummy = new State("<empty>", Marking.Unmarked);
                return new DeterministicFiniteAutomaton(Array.Empty<Transition>(), dummy, name, _alphabet).Trim;
            }
            var states = new Dictionary<int, State>();
            State S(int x)
            {
                if (!states.TryGetValue(x, out var st))
                {
                    st = new State($"{PlantStates[Pairs[x].G]}|{SpecStates[Pairs[x].S]}", IsMarked(x) ? Marking.Marked : Marking.Unmarked);
                    states[x] = st;
                }
                return st;
            }
            var transitions = new List<Transition>();
            var seen = new HashSet<int> { 0 };
            var queue = new Queue<int>();
            queue.Enqueue(0);
            while (queue.Count > 0)
            {
                var x = queue.Dequeue();
                foreach (var kv in _next[x])
                {
                    if (!alive[kv.Value]) continue;
                    transitions.Add(new Transition(S(x), kv.Key, S(kv.Value)));
                    if (seen.Add(kv.Value)) queue.Enqueue(kv.Value);
                }
            }
            return DeterministicFiniteAutomaton.FromTransitionList(transitions, S(0), name, _alphabet);
        }

        private static (AbstractState[] States, Dictionary<AbstractEvent, int>[] Delta) Index(DeterministicFiniteAutomaton dfa)
        {
            if (dfa.Size == 0 || dfa.InitialState == null) return (Array.Empty<AbstractState>(), Array.Empty<Dictionary<AbstractEvent, int>>());
            var states = new List<AbstractState> { dfa.InitialState };
            var idx = new Dictionary<AbstractState, int> { [dfa.InitialState] = 0 };
            foreach (var s in dfa.States)
                if (!idx.ContainsKey(s)) { idx[s] = states.Count; states.Add(s); }
            var delta = states.Select(_ => new Dictionary<AbstractEvent, int>()).ToArray();
            foreach (var t in dfa.Transitions) delta[idx[t.Origin]][t.Trigger] = idx[t.Destination];
            return (states.ToArray(), delta);
        }
    }
}
