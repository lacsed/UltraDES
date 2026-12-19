using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>A nondeterministic Büchi automaton accepting infinite words by infinitely many visits to F.</summary>
/// <remarks>
/// A run starts in any initial state. Acceptance is existential and uses the explicit accepting set,
/// independently of state markings. All collections are snapshots. See J. R. Büchi, “On a Decision
/// Method in Restricted Second Order Arithmetic”, Logic, Methodology and Philosophy of Science, 1962,
/// and C. Courcoubetis, M. Y. Vardi, P. Wolper and M. Yannakakis, “Memory-Efficient Algorithms for the
/// Verification of Temporal Properties”, Formal Methods in System Design, 1992.
/// </remarks>
public sealed class BuchiAutomaton
{
    private readonly Dictionary<AbstractState, Transition[]> _outgoing;
    private readonly HashSet<AbstractState> _accepting;

    /// <summary>Gets the descriptive name of this automaton.</summary>
    /// <value>The supplied name, or the empty string if unnamed.</value>
    public string Name { get; }

    /// <summary>Gets the finite state space Q.</summary>
    /// <value>Distinct endpoints, initial states and accepting states, including isolated states.</value>
    public IReadOnlyList<AbstractState> States { get; }

    /// <summary>Gets the input alphabet.</summary>
    /// <value>Distinct consuming labels on the transition relation.</value>
    public IReadOnlyList<AbstractEvent> Events { get; }

    /// <summary>Gets the nondeterministic transition relation.</summary>
    /// <value>Distinct transitions after elimination of epsilon steps.</value>
    public IReadOnlyList<Transition> Transitions { get; }

    /// <summary>Gets the possible starting states Q0.</summary>
    /// <value>A possibly empty collection of distinct initial states.</value>
    public IReadOnlyList<AbstractState> InitialStates { get; }

    /// <summary>Gets the Büchi acceptance set F.</summary>
    /// <value>Distinct states of which at least one must recur infinitely often in an accepting run.</value>
    public IReadOnlyList<AbstractState> AcceptingStates { get; }

    /// <summary>Creates a Büchi automaton with one initial state.</summary>
    /// <param name="transitions">The transition relation, possibly containing epsilon steps.</param>
    /// <param name="initialState">The unique starting state.</param>
    /// <param name="acceptingStates">States whose infinite recurrence ensures acceptance.</param>
    /// <param name="name">An optional display name.</param>
    /// <remarks>A finite run is never accepting, even if its last state belongs to F.</remarks>
    /// <exception cref="ArgumentNullException">The initial state or a collection is null.</exception>
    /// <exception cref="ArgumentException">An element or transition component is null.</exception>
    public BuchiAutomaton(IEnumerable<Transition> transitions, AbstractState initialState,
        IEnumerable<AbstractState> acceptingStates, string name = "")
        : this(transitions, new[] { initialState ?? throw new ArgumentNullException(nameof(initialState)) },
            acceptingStates, name) { }

    /// <summary>Creates a Büchi automaton with any number of initial states.</summary>
    /// <param name="transitions">The transition relation, possibly containing epsilon steps.</param>
    /// <param name="initialStates">Possible starting states; an empty set gives the empty language.</param>
    /// <param name="acceptingStates">The explicit acceptance set F.</param>
    /// <param name="name">An optional display name.</param>
    /// <remarks>Each normalized edge consumes exactly one letter with optional epsilon steps on
    /// both sides. Thus an accepting state inside a silent path can be chosen as the boundary
    /// between two letters. Infinite silent divergence alone does not produce an infinite word.</remarks>
    /// <exception cref="ArgumentNullException">A collection is null.</exception>
    /// <exception cref="ArgumentException">An element or transition component is null.</exception>
    public BuchiAutomaton(IEnumerable<Transition> transitions, IEnumerable<AbstractState> initialStates,
        IEnumerable<AbstractState> acceptingStates, string name = "")
    {
        if (transitions is null) throw new ArgumentNullException(nameof(transitions));
        if (initialStates is null) throw new ArgumentNullException(nameof(initialStates));
        if (acceptingStates is null) throw new ArgumentNullException(nameof(acceptingStates));
        Name = name ?? string.Empty;
        InitialStates = Array.AsReadOnly(initialStates.Distinct().ToArray());
        AcceptingStates = Array.AsReadOnly(acceptingStates.Distinct().ToArray());
        if (InitialStates.Contains(null)) throw new ArgumentException("Null initial state.", nameof(initialStates));
        if (AcceptingStates.Contains(null)) throw new ArgumentException("Null accepting state.", nameof(acceptingStates));
        _accepting = new HashSet<AbstractState>(AcceptingStates);

        var edges = transitions.ToArray();
        if (edges.Any(t => t is null || t.Origin is null || t.Trigger is null || t.Destination is null))
            throw new ArgumentException("Null transition or component.", nameof(transitions));
        States = Array.AsReadOnly(InitialStates.Concat(AcceptingStates)
            .Concat(edges.SelectMany(t => new[] { t.Origin, t.Destination })).Distinct().ToArray());
        if (edges.Any(t => t.Trigger == Epsilon.EpsilonEvent)) edges = EliminateEpsilon(edges);
        Transitions = Array.AsReadOnly(edges.Distinct().ToArray());
        Events = Array.AsReadOnly(Transitions.Select(t => t.Trigger).Distinct().ToArray());
        _outgoing = Transitions.GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToArray());
    }

    private static Transition[] EliminateEpsilon(Transition[] edges)
    {
        var silent = edges.Where(t => t.Trigger == Epsilon.EpsilonEvent).ToArray();
        var before = silent.ToLookup(t => t.Destination, t => t.Origin);
        var after = silent.ToLookup(t => t.Origin, t => t.Destination);

        static HashSet<AbstractState> Closure(AbstractState start, ILookup<AbstractState, AbstractState> steps)
        {
            var seen = new HashSet<AbstractState> { start };
            var queue = new Queue<AbstractState>();
            queue.Enqueue(start);
            while (queue.Count != 0)
                foreach (var target in steps[queue.Dequeue()])
                    if (seen.Add(target)) queue.Enqueue(target);
            return seen;
        }

        var result = new HashSet<Transition>();
        foreach (var (from, e, to) in edges)
        {
            if (e == Epsilon.EpsilonEvent) continue;
            var destinations = Closure(to, after);
            foreach (var p in Closure(from, before))
            foreach (var q in destinations) result.Add(new Transition(p, e, q));
        }
        return result.ToArray();
    }

    /// <summary>Interprets the marked states of a DFA as its Büchi set.</summary>
    /// <param name="dfa">The finite automaton to copy.</param>
    /// <returns>A Büchi automaton with the same starting state, if any.</returns>
    /// <remarks>A zero-state DFA yields no initial states and the empty omega language.</remarks>
    /// <exception cref="ArgumentNullException">The DFA is null.</exception>
    public static BuchiAutomaton FromDfa(DFA dfa)
    {
        if (dfa is null) throw new ArgumentNullException(nameof(dfa));
        var initial = dfa.InitialState is null ? Array.Empty<AbstractState>() : new[] { dfa.InitialState };
        return new BuchiAutomaton(dfa.Transitions, initial, dfa.MarkedStates, dfa.Name);
    }

    /// <summary>Interprets the marked states of an NFA as its Büchi set.</summary>
    /// <param name="nfa">The finite automaton to copy.</param>
    /// <returns>A Büchi automaton with the original nondeterministic choices and epsilon steps eliminated.</returns>
    /// <remarks>An isolated marked initial state belongs to F but cannot by itself sustain a run.</remarks>
    /// <exception cref="ArgumentNullException">The NFA or its transition sequence is null.</exception>
    public static BuchiAutomaton FromNfa(NFA nfa)
    {
        if (nfa is null) throw new ArgumentNullException(nameof(nfa));
        var edges = nfa.Transitions.ToArray();
        var initial = nfa.InitialState is null ? Array.Empty<AbstractState>() : new[] { nfa.InitialState };
        var marked = initial.Concat(edges.SelectMany(t => new[] { t.Origin, t.Destination })).Where(s => s.IsMarked);
        return new BuchiAutomaton(edges, initial, marked, nfa.Name);
    }

    private Transition[] Outgoing(AbstractState state) =>
        _outgoing.TryGetValue(state, out var edges) ? edges : Array.Empty<Transition>();

    /// <summary>Tests whether the automaton accepts no infinite word.</summary>
    /// <returns>True if no reachable cycle visits an accepting state.</returns>
    /// <remarks>Uses iterative strongly connected component discovery, not recursion.</remarks>
    public bool IsEmpty() => IsEmpty(out _, out _);

    /// <summary>Tests emptiness and, on failure, extracts an accepting ultimately periodic word.</summary>
    /// <param name="lassoPrefix">A path from an initial state to a recurrent accepting state; empty on emptiness.</param>
    /// <param name="lassoCycle">A nonempty return path to that accepting state; empty on emptiness.</param>
    /// <returns>False if the prefix followed by infinitely many copies of the cycle is accepted; true otherwise.</returns>
    /// <remarks>Explicit DFS frames implement R. E. Tarjan, “Depth-First Search and Linear Graph
    /// Algorithms”, SIAM Journal on Computing, 1972. Only reachable components are considered.
    /// A singleton must have a self-loop. Expected time and space are linear in the reachable graph.</remarks>
    public bool IsEmpty(out IReadOnlyList<AbstractEvent> lassoPrefix, out IReadOnlyList<AbstractEvent> lassoCycle)
    {
        lassoPrefix = lassoCycle = Array.Empty<AbstractEvent>();
        if (_accepting.Count == 0) return true;
        var index = new Dictionary<AbstractState, int>();
        var low = new Dictionary<AbstractState, int>();
        var parent = new Dictionary<AbstractState, Transition>();
        var active = new HashSet<AbstractState>();
        var stack = new Stack<AbstractState>();
        var frames = new Stack<(AbstractState State, int Next)>();

        void Discover(AbstractState state)
        {
            low[state] = index.Count;
            index.Add(state, index.Count);
            stack.Push(state);
            active.Add(state);
            frames.Push((state, 0));
        }

        foreach (var root in InitialStates)
        {
            if (index.ContainsKey(root)) continue;
            Discover(root);
            while (frames.Count > 0)
            {
                var (v, next) = frames.Pop();
                var edges = Outgoing(v);
                if (next < edges.Length)
                {
                    frames.Push((v, next + 1));
                    var edge = edges[next];
                    var w = edge.Destination;
                    if (!index.TryGetValue(w, out var discovery))
                    {
                        parent.Add(w, edge);
                        Discover(w);
                    }
                    else if (active.Contains(w)) low[v] = Math.Min(low[v], discovery);
                    continue;
                }

                // Return from v to its waiting parent, then pop an entire SCC at its root.
                if (frames.Count > 0)
                {
                    var p = frames.Peek().State;
                    low[p] = Math.Min(low[p], low[v]);
                }
                if (low[v] != index[v]) continue;
                var component = new HashSet<AbstractState>();
                AbstractState member, accepting = null;
                do
                {
                    member = stack.Pop();
                    active.Remove(member);
                    component.Add(member);
                    if (_accepting.Contains(member)) accepting = member;
                } while (member != v);

                if (accepting is null || (component.Count == 1 && !edges.Any(t => t.Destination == v))) continue;
                lassoPrefix = PathTo(accepting, parent);
                lassoCycle = ReturnPath(accepting, component);
                return false;
            }
        }
        return true;
    }

    private static List<AbstractEvent> PathTo(AbstractState state, Dictionary<AbstractState, Transition> parent)
    {
        var path = new List<AbstractEvent>();
        while (parent.TryGetValue(state, out var edge))
        {
            path.Add(edge.Trigger);
            state = edge.Origin;
        }
        path.Reverse();
        return path;
    }

    private IReadOnlyList<AbstractEvent> ReturnPath(AbstractState start, HashSet<AbstractState> component)
    {
        var parent = new Dictionary<AbstractState, Transition>();
        var queue = new Queue<AbstractState>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in Outgoing(current))
            {
                if (edge.Destination == start)
                {
                    var path = PathTo(current, parent);
                    path.Add(edge.Trigger);
                    return path;
                }
                if (!component.Contains(edge.Destination) || parent.ContainsKey(edge.Destination)) continue;
                parent.Add(edge.Destination, edge);
                queue.Enqueue(edge.Destination);
            }
        }
        throw new InvalidOperationException("A cyclic component must contain a return path.");
    }

    /// <summary>Constructs the reachable two-copy synchronous intersection.</summary>
    /// <param name="other">The second Büchi automaton, synchronized on equal input letters.</param>
    /// <returns>An automaton accepting precisely the infinite words accepted by both operands.</returns>
    /// <remarks>Copy zero waits for F1; copy one waits for F2. Only completion of the second
    /// obligation is accepting, so visits to the sets need not coincide. See Y. Choueka,
    /// “Theories of Automata on ω-Tapes: A Simplified Approach”, Journal of Computer and System
    /// Sciences, 1974. At most twice the product of the input state counts is reachable.</remarks>
    /// <exception cref="ArgumentNullException">The other automaton is null.</exception>
    public BuchiAutomaton Intersection(BuchiAutomaton other)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        var right = other.Transitions.ToLookup(t => (t.Origin, t.Trigger), t => t.Destination);
        var states = new Dictionary<(AbstractState, AbstractState, bool), AbstractState>();
        var pending = new Queue<(AbstractState, AbstractState, bool)>();
        var initial = new List<AbstractState>();
        var accepting = new List<AbstractState>();
        var edges = new List<Transition>();

        AbstractState Intern(AbstractState p, AbstractState q, bool second)
        {
            var key = (p, q, second);
            if (states.TryGetValue(key, out var state)) return state;
            var complete = second && other._accepting.Contains(q);
            state = new State($"P{states.Count}", complete ? Marking.Marked : Marking.Unmarked);
            states.Add(key, state);
            if (complete) accepting.Add(state);
            pending.Enqueue(key);
            return state;
        }

        foreach (var p in InitialStates)
        foreach (var q in other.InitialStates) initial.Add(Intern(p, q, false));

        while (pending.Count > 0)
        {
            var (p, q, second) = pending.Dequeue();
            var source = states[(p, q, second)];
            var nextCopy = second ? !other._accepting.Contains(q) : _accepting.Contains(p);
            foreach (var t in Outgoing(p))
            foreach (var target in right[(q, t.Trigger)])
                edges.Add(new Transition(source, t.Trigger, Intern(t.Destination, target, nextCopy)));
        }
        return new BuchiAutomaton(edges, initial, accepting, $"({Name} ∩ {other.Name})");
    }

    /// <summary>Tests acceptance of an ultimately periodic word.</summary>
    /// <param name="prefix">The finite prefix, possibly empty.</param>
    /// <param name="cycle">The nonempty period to repeat forever.</param>
    /// <returns>True if some run on the specified word visits the Büchi set infinitely often.</returns>
    /// <remarks>Intersects with a deterministic automaton for this single infinite word. Recurrent
    /// runs can span multiple periods or start recurring strictly after the supplied prefix.</remarks>
    /// <exception cref="ArgumentNullException">The prefix or cycle is null.</exception>
    /// <exception cref="ArgumentException">The cycle is empty or a letter is null or epsilon.</exception>
    public bool AcceptsLasso(IReadOnlyList<AbstractEvent> prefix, IReadOnlyList<AbstractEvent> cycle)
    {
        if (prefix is null) throw new ArgumentNullException(nameof(prefix));
        if (cycle is null) throw new ArgumentNullException(nameof(cycle));
        if (cycle.Count == 0) throw new ArgumentException("A period must be nonempty.", nameof(cycle));
        if (prefix.Any(e => e is null || e == Epsilon.EpsilonEvent))
            throw new ArgumentException("Expected consuming letters.", nameof(prefix));
        if (cycle.Any(e => e is null || e == Epsilon.EpsilonEvent))
            throw new ArgumentException("Expected consuming letters.", nameof(cycle));

        var positions = Enumerable.Range(0, prefix.Count + cycle.Count).Select(i => new State($"w{i}")).ToArray();
        var edges = prefix.Concat(cycle).Select((e, i) => new Transition(positions[i], e,
            positions[i + 1 == positions.Length ? prefix.Count : i + 1]));
        var word = new BuchiAutomaton(edges, positions[0], new[] { positions[prefix.Count] }, "word");
        return !Intersection(word).IsEmpty();
    }
}
