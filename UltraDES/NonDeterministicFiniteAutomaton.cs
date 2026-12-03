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
    /// Class NondeterministicFiniteAutomaton.
    /// </summary>
    [Serializable]
    public class NondeterministicFiniteAutomaton
    {
        /// <summary>
        /// Gets the transitions.
        /// </summary>
        /// <value>The transitions.</value>
        public IEnumerable<Transition> Transitions { get; }
        /// <summary>
        /// Gets the initial state.
        /// </summary>
        /// <value>The initial state.</value>
        public AbstractState InitialState { get; }
        /// <summary>
        /// Gets the name.
        /// </summary>
        /// <value>The name.</value>
        public string Name { get; }

        /// <summary>
        /// Gets the states.
        /// </summary>
        /// <value>The states.</value>
        public IEnumerable<AbstractState> States =>
            Transitions.SelectMany(t => new[] {t.Origin, t.Destination}).Distinct();

        /// <summary>
        /// Gets the marked states.
        /// </summary>
        /// <value>The marked states.</value>
        public IEnumerable<AbstractState> MarkedStates => States.Where(s => s.IsMarked);

        /// <summary>
        /// Gets the events.
        /// </summary>
        /// <value>The events.</value>
        public IEnumerable<AbstractEvent> Events => Transitions.Select(t => t.Trigger).Distinct();

        /// <summary>
        /// Converts this (possibly epsilon-) nondeterministic automaton into an equivalent deterministic one
        /// using the subset construction with epsilon-closure (Cassandras &amp; Lafortune).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The epsilon-closure of a set of states S is the set of all states reachable from S through
        /// transitions labeled with <see cref="Epsilon.EpsilonEvent"/> only (cycles of epsilon transitions are
        /// handled). The initial state of the result corresponds to the closure of {<see cref="InitialState"/>};
        /// from a subset P and an observable event e the successor is the closure of all e-successors of the
        /// states of P (no transition is created when that set is empty). Only subsets reachable from the
        /// initial subset are built.
        /// </para>
        /// <para>
        /// A subset is marked if and only if it contains at least one marked state, so L(Det) = L(NFA) and
        /// Lm(Det) = Lm(NFA), where epsilon is treated as the empty word. A singleton subset {q} is represented
        /// by q itself; a larger subset is represented by the compound state obtained by merging its members
        /// (in a stable order) with <see cref="AbstractState.MergeWith(AbstractState, bool)"/>.
        /// </para>
        /// <para>The resulting automaton is named <c>P(Name)</c>.</para>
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
        /// Returns a <see cref="System.String" /> that represents this instance.
        /// </summary>
        /// <returns>A <see cref="System.String" /> that represents this instance.</returns>
        public override string ToString() => Name;

        /// <summary>
        /// Converts to dotcode.
        /// </summary>
        /// <value>To dot code.</value>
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
        /// Shows the automaton.
        /// </summary>
        /// <param name="name">The name.</param>
        [Obsolete("This method will soon be deprecated. Use ShowAutomaton instead.")]
        public void showAutomaton(string name = "") => ShowAutomaton(name);

        /// <summary>
        /// Shows the automaton.
        /// </summary>
        /// <param name="name">The name.</param>
        public void ShowAutomaton(string name = "")
        {
            if (name == "") name = Name;
            Draw.ShowDotCode(ToDotCode, name);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NondeterministicFiniteAutomaton"/> class.
        /// </summary>
        /// <param name="transitions">The transitions.</param>
        /// <param name="initial">The initial.</param>
        /// <param name="name">The name.</param>
        public NondeterministicFiniteAutomaton(IEnumerable<Transition> transitions, AbstractState initial, string name)
        {
            Transitions = transitions;
            InitialState = initial;
            Name = name;
        }
    }
}