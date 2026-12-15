// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-22-2020
// ***********************************************************************

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES
{
    using NFA = NondeterministicFiniteAutomaton;

    /// <summary>
    /// Represents a nondeterministic finite automaton (NFA) G_nd = (Q, Sigma, delta, q0, Qm), optionally containing
    /// silent epsilon-transitions labeled with <see cref="Epsilon.EpsilonEvent"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unlike <see cref="DeterministicFiniteAutomaton"/>, this class stores its transitions directly as an
    /// <see cref="IEnumerable{T}"/> together with <see cref="InitialState"/> and <see cref="Name"/>, allowing
    /// multiple outgoing transitions for the same <c>(state, event)</c> pair as well as epsilon-transitions.
    /// Use <see cref="Determinize"/> to convert an instance into a language-equivalent
    /// <see cref="DeterministicFiniteAutomaton"/> via the subset construction with epsilon-closure.
    /// </para>
    /// <para>
    /// References:
    /// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008.
    /// doi:10.1007/978-0-387-68612-7;
    /// J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and Computation",
    /// 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
    /// </para>
    /// </remarks>
    [Serializable]
    public partial class NondeterministicFiniteAutomaton
    {
        /// <summary>
        /// Gets the transition sequence of this automaton as supplied at construction.
        /// </summary>
        /// <value>
        /// The <see cref="IEnumerable{T}"/> of <see cref="Transition"/> instances stored by this automaton (returned
        /// directly without copying or materializing).
        /// </value>
        public IEnumerable<Transition> Transitions { get; }
        /// <summary>
        /// Gets the initial state (q0) of this automaton.
        /// </summary>
        /// <value>The initial <see cref="AbstractState"/> supplied at construction.</value>
        public AbstractState InitialState { get; }
        /// <summary>
        /// Gets the display name of this automaton.
        /// </summary>
        /// <value>The name string supplied at construction, which may be <c>null</c> or empty.</value>
        public string Name { get; }

        /// <summary>
        /// Gets the distinct states appearing as the <see cref="Transition.Origin"/> or
        /// <see cref="Transition.Destination"/> of any transition in <see cref="Transitions"/>.
        /// </summary>
        /// <value>
        /// A lazily evaluated sequence of distinct <see cref="AbstractState"/> instances referenced by
        /// <see cref="Transitions"/>, or an empty sequence if <see cref="Transitions"/> is empty.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Uses deferred execution. Note that <see cref="InitialState"/> is not added automatically: if
        /// <see cref="InitialState"/> has no incident transitions in <see cref="Transitions"/>, it is omitted from
        /// this sequence (whereas <see cref="Determinize"/> always seeds from <see cref="InitialState"/>). Full
        /// enumeration runs in O(|delta|) expected time and O(|Q|) space.
        /// </remarks>
        public IEnumerable<AbstractState> States =>
            Transitions.SelectMany(t => new[] {t.Origin, t.Destination}).Distinct();

        /// <summary>
        /// Gets the distinct marked (accepting) states appearing in <see cref="States"/>.
        /// </summary>
        /// <value>
        /// A lazily evaluated sequence of all states in <see cref="States"/> for which
        /// <see cref="AbstractState.IsMarked"/> is <c>true</c>, or an empty sequence if none exist.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Uses deferred execution and inherits <see cref="States"/>'s behavior of including only states incident to
        /// at least one transition in <see cref="Transitions"/>.
        /// </remarks>
        public IEnumerable<AbstractState> MarkedStates => States.Where(s => s.IsMarked);

        /// <summary>
        /// Gets the distinct trigger events (including <see cref="Epsilon.EpsilonEvent"/>, if present) appearing on
        /// transitions in <see cref="Transitions"/>.
        /// </summary>
        /// <value>
        /// A lazily evaluated sequence of distinct <see cref="AbstractEvent"/> instances labeling
        /// <see cref="Transitions"/>, or an empty sequence if <see cref="Transitions"/> is empty.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
        public IEnumerable<AbstractEvent> Events => Transitions.Select(t => t.Trigger).Distinct();

        /// <summary>
        /// Converts this (possibly epsilon-) nondeterministic automaton into a language-equivalent
        /// <see cref="DeterministicFiniteAutomaton"/> using the subset construction with epsilon-closure.
        /// </summary>
        /// <value>
        /// A newly constructed <see cref="DeterministicFiniteAutomaton"/> named <c>P(Name)</c> whose generated
        /// language L(Det) equals L(NFA) and whose marked language Lm(Det) equals Lm(NFA) when
        /// <see cref="Epsilon.EpsilonEvent"/> is interpreted as the empty word.
        /// </value>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <see cref="Transitions"/> is <c>null</c>, <see cref="InitialState"/> is <c>null</c>, or any
        /// transition has a <c>null</c> <see cref="Transition.Origin"/>, <see cref="Transition.Destination"/>, or
        /// <see cref="Transition.Trigger"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Indexes all states (with <see cref="InitialState"/> at index 0) and non-epsilon events
        /// into adjacency lists separating epsilon-transitions from observable transitions. Starting from the
        /// epsilon-closure of <c>{InitialState}</c> (computed by iterative DFS with a visited array so epsilon-cycles
        /// terminate), performs a breadth-first subset construction over canonical sorted state-index arrays. For each
        /// reachable subset P and each observable event e enabled in at least one state of P, computes the
        /// epsilon-closure of all e-successors of P and emits the corresponding deterministic transition. Only subsets
        /// reachable from the initial subset are constructed.
        /// </para>
        /// <para>
        /// <b>State naming and marking:</b> A subset is marked if and only if at least one constituent state is
        /// marked. A singleton subset <c>{q}</c> is represented by <c>q</c> itself; larger subsets are merged in
        /// sorted index order via <see cref="AbstractState.MergeWith(AbstractState, bool)"/> with
        /// <c>allMarked = false</c>. If a merged state collides with an original state or another subset's state, it
        /// is disambiguated with a new <see cref="State"/> named <c>"&lt;baseName&gt;#&lt;suffix&gt;"</c>.
        /// </para>
        /// <para>
        /// <b>Side effects and complexity:</b> Does not mutate this automaton; recomputed on every access (not
        /// cached). Let |Q| be the number of NFA states, |Sigma| the number of observable events, |delta| the number
        /// of NFA transitions, and R &lt;= 2^|Q| the number of reachable subsets. Worst-case time and space are
        /// exponential in |Q| when R approaches 2^|Q| (specifically O(R * (|Q| * |Sigma| * (|Q| log |Q| + |delta_eps|)
        /// + |delta|)) subset-construction work and O(R * (|Q| + |Sigma|)) space, plus the cost of constructing the
        /// resulting <see cref="DeterministicFiniteAutomaton"/>).
        /// </para>
        /// <para>
        /// References:
        /// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008.
        /// doi:10.1007/978-0-387-68612-7;
        /// J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and Computation",
        /// 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
        /// </para>
        /// </remarks>
        public DeterministicFiniteAutomaton Determinize
        {
            get
            {
                var transitions = Transitions as IList<Transition> ?? Transitions.ToList();

                // Index states (initial first, then in order of appearance) and observable events.
                var stateIndex = new Dictionary<AbstractState, int>();
                var states = new List<AbstractState>();
                var eventIndex = new Dictionary<AbstractEvent, int>();
                var events = new List<AbstractEvent>();

                int StateId(AbstractState s)
                {
                    if (stateIndex.TryGetValue(s, out var id)) return id;
                    id = states.Count;
                    stateIndex.Add(s, id);
                    states.Add(s);
                    return id;
                }

                StateId(InitialState);

                // Adjacency: per origin, epsilon successors and (event -> destinations) for observable events.
                var epsSucc = new List<List<int>>();
                var obsSucc = new List<Dictionary<int, List<int>>>();

                void EnsureCapacity(int n)
                {
                    while (epsSucc.Count < n)
                    {
                        epsSucc.Add(null);
                        obsSucc.Add(null);
                    }
                }

                foreach (var t in transitions)
                {
                    var o = StateId(t.Origin);
                    var d = StateId(t.Destination);
                    EnsureCapacity(states.Count);

                    if (t.Trigger == Epsilon.EpsilonEvent)
                    {
                        (epsSucc[o] ??= new List<int>()).Add(d);
                        continue;
                    }

                    if (!eventIndex.TryGetValue(t.Trigger, out var e))
                    {
                        e = events.Count;
                        eventIndex.Add(t.Trigger, e);
                        events.Add(t.Trigger);
                    }

                    var byEvent = obsSucc[o] ??= new Dictionary<int, List<int>>();
                    if (!byEvent.TryGetValue(e, out var dests)) byEvent.Add(e, dests = new List<int>());
                    dests.Add(d);
                }

                var n = states.Count;
                EnsureCapacity(n);

                // Epsilon-closure by iterative DFS with a visited array (terminates on epsilon cycles).
                var visited = new bool[n];
                var stack = new Stack<int>();

                int[] Closure(IEnumerable<int> seeds)
                {
                    var members = new List<int>();
                    foreach (var s in seeds)
                    {
                        if (visited[s]) continue;
                        visited[s] = true;
                        stack.Push(s);
                    }

                    while (stack.Count > 0)
                    {
                        var q = stack.Pop();
                        members.Add(q);
                        var eps = epsSucc[q];
                        if (eps == null) continue;
                        foreach (var d in eps)
                        {
                            if (visited[d]) continue;
                            visited[d] = true;
                            stack.Push(d);
                        }
                    }

                    foreach (var q in members) visited[q] = false;
                    members.Sort();
                    return members.ToArray();
                }

                // Subset construction (subsets are canonical sorted arrays of state indices).
                var subsetId = new Dictionary<int[], int>(SubsetComparer.Instance);
                var subsets = new List<int[]>();
                var worklist = new Queue<int>();
                var newTransitions = new List<(int o, int e, int d)>();

                int SubsetId(int[] subset)
                {
                    if (subsetId.TryGetValue(subset, out var id)) return id;
                    id = subsets.Count;
                    subsetId.Add(subset, id);
                    subsets.Add(subset);
                    worklist.Enqueue(id);
                    return id;
                }

                SubsetId(Closure(new[] { 0 }));

                while (worklist.Count > 0)
                {
                    var p = worklist.Dequeue();
                    var subset = subsets[p];

                    // Gather the e-successors of all members, grouped by event.
                    var successors = new SortedDictionary<int, List<int>>();
                    foreach (var q in subset)
                    {
                        var byEvent = obsSucc[q];
                        if (byEvent == null) continue;
                        foreach (var kv in byEvent)
                        {
                            if (!successors.TryGetValue(kv.Key, out var list))
                                successors.Add(kv.Key, list = new List<int>());
                            list.AddRange(kv.Value);
                        }
                    }

                    foreach (var kv in successors)
                    {
                        var next = Closure(kv.Value);
                        if (next.Length == 0) continue;
                        newTransitions.Add((p, kv.Key, SubsetId(next)));
                    }
                }

                // Map each subset to a DFA state.
                var used = new HashSet<AbstractState>(states);
                var map = new AbstractState[subsets.Count];
                for (var i = 0; i < subsets.Count; ++i)
                {
                    var subset = subsets[i];
                    if (subset.Length == 1)
                    {
                        map[i] = states[subset[0]];
                        continue;
                    }

                    var marked = subset.Any(q => states[q].IsMarked);
                    AbstractState merged = states[subset[0]];
                    for (var k = 1; k < subset.Length; ++k)
                        merged = merged.MergeWith(states[subset[k]], false);
                    if (merged.IsMarked != marked) merged = marked ? merged.ToMarked : merged.ToUnmarked;

                    // Guard against an (unlikely) clash with an original state or another subset's state.
                    if (used.Contains(merged))
                    {
                        var baseName = merged.ToString();
                        var suffix = 1;
                        do
                        {
                            merged = new State($"{baseName}#{suffix++}", marked ? Marking.Marked : Marking.Unmarked);
                        } while (used.Contains(merged));
                    }

                    used.Add(merged);
                    map[i] = merged;
                }

                return new DeterministicFiniteAutomaton(
                    newTransitions.Select(t => new Transition(map[t.o], events[t.e], map[t.d])),
                    map[0], $"P({Name})");
            }
        }

        /// <summary>
        /// Structural equality for canonical (sorted) subsets of state indices.
        /// </summary>
        private sealed class SubsetComparer : IEqualityComparer<int[]>
        {
            internal static readonly SubsetComparer Instance = new SubsetComparer();

            public bool Equals(int[] x, int[] y)
            {
                if (ReferenceEquals(x, y)) return true;
                if (x == null || y == null || x.Length != y.Length) return false;
                for (var i = 0; i < x.Length; ++i)
                    if (x[i] != y[i]) return false;
                return true;
            }

            public int GetHashCode(int[] obj)
            {
                unchecked
                {
                    var h = 17;
                    foreach (var v in obj) h = h * 31 + v;
                    return h;
                }
            }
        }

        /// <summary>
        /// Returns the display name of this automaton.
        /// </summary>
        /// <returns>The value of <see cref="Name"/>, which may be <c>null</c>.</returns>
        public override string ToString() => Name;

        /// <summary>
        /// Gets a Graphviz DOT <c>digraph</c> representation of this automaton.
        /// </summary>
        /// <value>
        /// A newly built DOT string (<c>rankdir=TB</c>) declaring marked states in <see cref="States"/> as
        /// <c>doublecircle</c>, unmarked states as <c>circle</c>, a point node <c>Initial</c> pointing to
        /// <see cref="InitialState"/>, and directed edges grouping parallel transitions between the same origin and
        /// destination into comma-separated labels.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Not cached; rebuilt on each access. Because state declarations are taken from <see cref="States"/>, an
        /// isolated <see cref="InitialState"/> with no incident transitions is not declared under the
        /// <c>doublecircle</c> or <c>circle</c> node statements (it still appears in the <c>Initial -&gt; ...</c>
        /// edge). Runs in O(|Q| + |delta|) time and space (with quadratic label-concatenation cost in the number of
        /// parallel transitions sharing an origin-destination pair).
        /// </remarks>
        public string ToDotCode
        {
            get
            {
                var states = States.ToList();

                var dot = new StringBuilder("digraph {\nrankdir=TB;");

                dot.Append("\nnode [shape = doublecircle];");

                foreach (var ms in states.Where(q => q.IsMarked))
                    dot.Append($" \"{ms}\" ");

                dot.Append("\nnode [shape = circle];");

                foreach (var s in states.Where(q => !q.IsMarked))
                    dot.Append($" \"{s}\" ");

                dot.Append($"\nnode [shape = point ]; Initial\nInitial -> \"{InitialState}\";\n");

                foreach (var group in Transitions.GroupBy(t => new {t.Origin, t.Destination}))
                {
                    dot.Append($"\"{@group.Key.Origin}\" -> \"{@group.Key.Destination}\" [ label = \"{@group.Aggregate("", (acc, t) => $"{acc}{t.Trigger},") .Trim(' ', ',')}\" ];\n");
                }

                dot.Append("}");

                return dot.ToString();
            }
        }

        /// <summary>
        /// Obsolete alias for <see cref="ShowAutomaton(string)"/>. Renders this automaton in an HTML viewer using
        /// Graphviz DOT and Viz.js.
        /// </summary>
        /// <param name="name">
        /// Base file name and HTML page title. If empty (<c>""</c>), <see cref="Name"/> is used.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
        /// <exception cref="System.IO.IOException">
        /// Thrown when creating or writing the generated HTML file fails.
        /// </exception>
        /// <exception cref="UnauthorizedAccessException">
        /// Thrown when the process lacks permission to write the HTML file.
        /// </exception>
        /// <exception cref="System.ComponentModel.Win32Exception">
        /// Thrown when launching the system viewer process fails.
        /// </exception>
        [Obsolete("This method will soon be deprecated. Use ShowAutomaton instead.")]
        public void showAutomaton(string name = "") => ShowAutomaton(name);

        /// <summary>
        /// Generates <see cref="ToDotCode"/>, writes a self-contained HTML file that renders this automaton via Viz.js
        /// (with SVG and PNG export buttons), and opens it in the system's default browser.
        /// </summary>
        /// <param name="name">
        /// Base file name (without extension) and HTML page title. If empty (<c>""</c>), <see cref="Name"/> is used.
        /// Invalid filename characters are replaced with <c>'_'</c> and <c>"||"</c> is replaced with <c>"-"</c>. Must
        /// not resolve to <c>null</c>.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <see cref="Transitions"/> is <c>null</c>.</exception>
        /// <exception cref="System.IO.IOException">
        /// Thrown when creating or writing the <c>.html</c> file fails.
        /// </exception>
        /// <exception cref="UnauthorizedAccessException">
        /// Thrown when the process lacks permission to write the output file.
        /// </exception>
        /// <exception cref="System.ComponentModel.Win32Exception">
        /// Thrown when launching <c>xdg-open</c> (on Linux) or <c>cmd.exe</c> (on other platforms) fails.
        /// </exception>
        /// <remarks>
        /// Blocks the calling thread for 1 second after launching the viewer process.
        /// </remarks>
        public void ShowAutomaton(string name = "")
        {
            if (name == "") name = Name;
            Draw.ShowDotCode(ToDotCode, name);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NondeterministicFiniteAutomaton"/> class with the specified
        /// transitions, initial state, and name.
        /// </summary>
        /// <param name="transitions">
        /// The sequence of transitions of the automaton, which may include nondeterministic branches and
        /// <see cref="Epsilon.EpsilonEvent"/> transitions. Stored directly by reference without copying or validation;
        /// should be non-<c>null</c> with non-<c>null</c> elements for subsequent operations.
        /// </param>
        /// <param name="initial">
        /// The initial state of the automaton. Should be non-<c>null</c> if <see cref="Determinize"/> is called.
        /// </param>
        /// <param name="name">The display name of the automaton. May be <c>null</c> or empty.</param>
        /// <remarks>
        /// Runs in O(1) time and space; does not enumerate or copy <paramref name="transitions"/>.
        /// </remarks>
        public NondeterministicFiniteAutomaton(IEnumerable<Transition> transitions, AbstractState initial, string name)
        {
            Transitions = transitions;
            InitialState = initial;
            Name = name;
        }
    }
}