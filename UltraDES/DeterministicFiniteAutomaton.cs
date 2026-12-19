using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Represents a deterministic finite automaton (DFA) G = (Q, Sigma, delta, q0, Qm) in the Ramadge-Wonham
/// supervisory control framework, supporting both single-component automata and implicit multi-component
/// product representations.
/// </summary>
/// <remarks>
/// <para>
/// A DFA models a discrete event system with finite state set Q, event alphabet Sigma (partitioned into
/// uncontrollable and controllable events, stored internally with uncontrollable events first), partial
/// deterministic transition function delta, initial state q0, and marked (accepting) state subset Qm.
/// </para>
/// <para>
/// Single-component automata store one state array and one adjacency matrix. Multi-component automata
/// produced by operations such as parallel composition, product, or supervisor synthesis store per-component
/// state arrays, event masks, and adjacency matrices, optionally restricted to an explicit dictionary of
/// reachable or valid composite states; otherwise, the state space is the Cartesian product of the components.
/// </para>
/// <para>
/// Instances are not thread-safe for concurrent mutation. Most operations return new instances, whereas
/// <see cref="ToRegularExpression"/> and the obsolete <see cref="simplifyName(string, bool)"/> flatten the
/// receiver in place. Global execution and storage options are controlled by <see cref="Multicore"/>,
/// <see cref="UseDiskStorage"/>, and <see cref="DiskStorageTempPath"/>.
/// </para>
/// <para>
/// References:
/// P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes",
/// SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013;
/// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008.
/// doi:10.1007/978-0-387-68612-7
/// </para>
/// </remarks>
[Serializable]
public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Gets or sets a value indicating whether parallelizable automaton operations execute across multiple threads.
    /// </summary>
    /// <value>
    /// <c>true</c> (default) to use up to <c>Math.Min(512, Math.Max(1, Environment.ProcessorCount))</c> threads for parallel
    /// state-space searches, reverse-transition construction, and flattening; <c>false</c> to
    /// execute single-threaded.
    /// </value>
    /// <remarks>
    /// This is a process-wide mutable setting affecting all <see cref="DeterministicFiniteAutomaton"/> instances and
    /// is not synchronized against concurrent reads and writes.
    /// </remarks>
    public static bool Multicore { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether newly allocated internal adjacency matrices are backed by temporary
    /// memory-mapped files on disk rather than held entirely in RAM.
    /// </summary>
    /// <value>
    /// <c>true</c> to force disk-backed adjacency matrix storage for all subsequently created automata (taking
    /// precedence over the <c>ULTRADES_ADJACENCY_MATRIX_IMPL</c> environment variable); <c>false</c> (default) to
    /// choose an in-memory representation automatically based on alphabet size or that environment variable.
    /// </value>
    /// <remarks>
    /// Intended for very large automata whose transition tables exceed available RAM. Temporary files are stored in
    /// <see cref="DiskStorageTempPath"/>. Changing this property does not convert already-allocated automata.
    /// </remarks>
    public static bool UseDiskStorage { get; set; } = false;

    /// <summary>
    /// Gets or sets the directory path used to store temporary memory-mapped adjacency matrix files when disk
    /// storage is enabled.
    /// </summary>
    /// <value>
    /// A filesystem directory path, defaulting to <see cref="AppContext.BaseDirectory"/>. The directory is created
    /// automatically if it does not exist when a disk-backed adjacency matrix is allocated.
    /// </value>
    /// <remarks>
    /// Pointing this path to a fast local drive (such as an NVMe SSD) improves throughput when
    /// <see cref="UseDiskStorage"/> is <c>true</c>.
    /// </remarks>
    public static string DiskStorageTempPath { get; set; } = AppContext.BaseDirectory;

    /// <summary>
    /// Gets the number of threads to be used based on the Multicore setting and processor count.
    /// </summary>
    private static int NumberOfThreads => Multicore ? Math.Min(512, Math.Max(1, Environment.ProcessorCount)) : 1;

    /// <summary>
    /// List of adjacency matrices, one per automaton component.
    /// </summary>
    private readonly List<AdjacencyMatrix> _adjacencyList;

    /// <summary>
    /// List of event availability arrays, one per automaton component.
    /// </summary>
    private readonly List<bool[]> _eventsList;

    /// <summary>
    /// Lock object for synchronizing access to shared resources.
    /// </summary>
    private readonly object _lockObject = new();

    /// <summary>
    /// List of state arrays, one per automaton component.
    /// </summary>
    private readonly List<AbstractState[]> _statesList;

    /// <summary>
    /// Bit masks used for state representation.
    /// </summary>
    private int[] _bits;

    /// <summary>
    /// Union of all events appearing in the transitions.
    /// </summary>
    private AbstractEvent[] _eventsUnion;

    /// <summary>
    /// Maximum sizes for bit representation per component.
    /// </summary>
    private int[] _maxSize;

    /// <summary>
    /// Number of plants (components) in the automaton.
    /// </summary>
    private int _numberOfPlants;

    /// <summary>
    /// Reserved for compatibility with legacy binary graphs. New searches use a transient CSR index.
    /// </summary>
    private List<int>[][][] _reverseTransitionsList;

    [NonSerialized] private ReverseIndex[] _reverse;
    [NonSerialized] private int[][] _participants;

    /// <summary>
    /// Tuple size used for representing composite states.
    /// </summary>
    private int _tupleSize;

    /// <summary>
    /// Dictionary of valid composite states. The key is a tuple of state indices and the value indicates validity.
    /// </summary>
    private Dictionary<StatesTuple, bool> _validStates;

    /// <summary>
    /// Initializes a new single-component <see cref="DeterministicFiniteAutomaton"/> from a sequence of transition
    /// tuples, an initial state, and a name.
    /// </summary>
    /// <param name="transitions">
    /// The transitions of the automaton as <c>(origin, trigger, destination)</c> tuples. Must not be <c>null</c>,
    /// and all tuple elements must be non-<c>null</c>. May be empty, yielding a single-state automaton with an empty
    /// alphabet.
    /// </param>
    /// <param name="initial">
    /// The initial state of the automaton. Must not be <c>null</c>; included in the state set even if no transition
    /// is incident to it.
    /// </param>
    /// <param name="name">The display name of the automaton. May be <c>null</c> or empty.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="transitions"/> is <c>null</c>.</exception>
    /// <exception cref="Exception">
    /// Thrown when <paramref name="transitions"/> is nondeterministic (two transitions share the same origin state
    /// and trigger event but lead to different destination states).
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="UseDiskStorage"/> is <c>false</c> and the <c>ULTRADES_ADJACENCY_MATRIX_IMPL</c>
    /// environment variable specifies an unsupported implementation for the alphabet size.
    /// </exception>
    /// <remarks>
    /// Delegates to <see cref="DeterministicFiniteAutomaton(IEnumerable{Transition}, AbstractState, string)"/>.
    /// Duplicate identical transitions are ignored, and the alphabet is ordered with uncontrollable events before
    /// controllable events. Expected indexing time and space are O(|Q| + |Sigma| + |delta|) for in-memory
    /// sparse storage (or O(|Q| * |Sigma|) when disk storage is enabled).
    /// </remarks>
    public DeterministicFiniteAutomaton(IEnumerable<(AbstractState, AbstractEvent, AbstractState)> transitions,
        AbstractState initial, string name) :
        this(transitions.Select(t => (Transition)t), initial, name)
    {
    }

    /// <summary>
    /// Initializes a new single-component <see cref="DeterministicFiniteAutomaton"/> from a sequence of
    /// <see cref="Transition"/> objects, an initial state, and a name.
    /// </summary>
    /// <param name="transitions">
    /// The transitions of the automaton. Must not be <c>null</c>, and every transition and its components must be
    /// non-<c>null</c>. May be empty, yielding a single-state automaton (<see cref="Size"/> equal to 1) with an empty
    /// alphabet.
    /// </param>
    /// <param name="initial">
    /// The initial state of the automaton. Must not be <c>null</c>; included in the state set at index 0 even if no
    /// transition is incident to it.
    /// </param>
    /// <param name="name">The display name of the automaton. May be <c>null</c> or empty.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="transitions"/> is <c>null</c>.</exception>
    /// <exception cref="Exception">
    /// Thrown when <paramref name="transitions"/> is nondeterministic (two transitions share the same origin state
    /// and trigger event but lead to different destination states).
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="UseDiskStorage"/> is <c>false</c> and the <c>ULTRADES_ADJACENCY_MATRIX_IMPL</c>
    /// environment variable specifies an unsupported implementation for the alphabet size.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Indexes <paramref name="transitions"/> in one pass, collecting distinct states (swapping <paramref name="initial"/>
    /// to index 0) and distinct trigger events ordered by <see cref="AbstractEvent.Controllability"/>
    /// (uncontrollable before controllable), and populates the component adjacency matrix. Duplicate identical
    /// transitions are silently ignored.
    /// </para>
    /// <para>
    /// Expected indexing time and space are O(|Q| + |Sigma| + |delta|) for sparse in-memory storage, or
    /// O(|Q| * |Sigma|) when disk storage is enabled.
    /// </para>
    /// </remarks>
    public DeterministicFiniteAutomaton(IEnumerable<Transition> transitions, AbstractState initial, string name) :
        this(transitions, initial, name, null)
    {
    }

    /// <summary>
    /// Builds a single-component DFA whose alphabet is the events of <paramref name="transitions"/> plus
    /// <paramref name="alphabet"/> (events with no transition are disabled everywhere but still synchronise in a
    /// parallel composition).
    /// </summary>
    internal DeterministicFiniteAutomaton(IEnumerable<Transition> transitions, AbstractState initial, string name,
        IEnumerable<AbstractEvent> alphabet) :
        this(1)
    {
        Name = name;

        InitializeIndexed(transitions, initial, alphabet);
    }

    /// <summary>
    /// Private constructor that initializes internal collections with the specified capacity.
    /// </summary>
    /// <param name="n">The capacity (number of automaton components).</param>
    private DeterministicFiniteAutomaton(int n)
    {
        _statesList = new List<AbstractState[]>(n);
        _eventsList = new List<bool[]>(n);
        _adjacencyList = new List<AdjacencyMatrix>(n);
        _bits = new int[n];
        _maxSize = new int[n];
        _numberOfPlants = n;
    }

    /// <summary>
    /// Gets the event alphabet (Sigma) of this automaton.
    /// </summary>
    /// <value>
    /// A view of all distinct <see cref="AbstractEvent"/> instances in this automaton, ordered with
    /// <see cref="Controllability.Uncontrollable"/> events before <see cref="Controllability.Controllable"/> events.
    /// Empty if the automaton has no events.
    /// </value>
    /// <remarks>
    /// Returns the backing event array directly as an <see cref="IEnumerable{T}"/> without copying; callers must not
    /// cast and mutate it. Events that belong to the alphabet but label no transitions are still included.
    /// </remarks>
    public IEnumerable<AbstractEvent> Events => _eventsUnion;

    /// <summary>
    /// Gets the initial state (q0) of this automaton.
    /// </summary>
    /// <value>
    /// The initial <see cref="AbstractState"/>, or <c>null</c> if the automaton is empty (<see cref="Size"/> is 0).
    /// For a multi-component automaton, returns a newly allocated <see cref="CompoundState"/> combining each
    /// component's initial state, marked if and only if every component's initial state is marked.
    /// </value>
    public AbstractState InitialState => IsEmpty() ? null : ComposeState(new int[_statesList.Count]);

    /// <summary>
    /// Gets the marked (accepting/final) states (Qm) of this automaton.
    /// </summary>
    /// <value>
    /// A lazily evaluated sequence of all states in <see cref="States"/> whose <see cref="AbstractState.IsMarked"/>
    /// is <c>true</c> (for multi-component automata, states whose component states are all marked). Empty if the
    /// automaton is empty or contains no marked states.
    /// </value>
    /// <remarks>
    /// Uses deferred execution. Enumerating all marked states visits every state in the automaton in O(|Q| * n) time
    /// and O(n) auxiliary space (excluding yielded <see cref="CompoundState"/> instances), where |Q| is
    /// <see cref="Size"/> and n is the number of components.
    /// </remarks>
    public IEnumerable<AbstractState> MarkedStates
    {
        get
        {
            var numAut = _statesList.Count;
            var stateArr = new int[numAut];

            if (_validStates != null)
            {
                foreach (var s in _validStates)
                {
                    s.Key.Get(stateArr, _bits, _maxSize);
                    if (IsMarketState(stateArr))
                        yield return ComposeState(stateArr);
                }
            }
            else if (!IsEmpty())
            {
                do
                {
                    if (IsMarketState(stateArr))
                        yield return ComposeState(stateArr);
                } while (IncrementPosition(stateArr));
            }
        }
    }

    /// <summary>
    /// Gets the display name of this automaton.
    /// </summary>
    /// <value>The automaton name string, which may be <c>null</c> or empty.</value>
    public string Name { get; private set; }

    private long _size = 0;

    /// <summary>
    /// Gets or sets the total number of states (|Q|) in this automaton.
    /// </summary>
    /// <value>The number of states; <c>0</c> indicates an empty automaton.</value>
    /// <remarks>
    /// Although the setter is public, modifying <see cref="Size"/> externally can break internal invariants relied
    /// upon by state enumeration, flattening, and synthesis operations.
    /// </remarks>
    public long Size
    {
        get => _size;
        set => _size = value;
    }

    /// <summary>
    /// Gets all states (Q) of this automaton.
    /// </summary>
    /// <value>
    /// A lazily evaluated sequence of all states in the automaton, or an empty sequence when <see cref="Size"/> is 0.
    /// Yields stored <see cref="AbstractState"/> instances for single-component automata and newly allocated
    /// <see cref="CompoundState"/> instances for multi-component automata.
    /// </value>
    /// <remarks>
    /// Uses deferred execution. When an explicit valid-state set is present (for example, after reachability
    /// analysis, product, or supervisor synthesis), iterates through that set; otherwise iterates through the
    /// Cartesian product of all component state arrays in lexicographic index order. Full enumeration takes
    /// O(|Q| * n) time and O(n) auxiliary space, where |Q| is <see cref="Size"/> and n is the number of components.
    /// </remarks>
    public IEnumerable<AbstractState> States
    {
        get
        {
            var numAut = _statesList.Count;
            var stateArr = new int[numAut];

            if (_validStates != null)
            {
                foreach (var s in _validStates)
                {
                    s.Key.Get(stateArr, _bits, _maxSize);
                    yield return ComposeState(stateArr);
                }
            }
            else if (!IsEmpty())
            {
                do
                {
                    yield return ComposeState(stateArr);
                } while (IncrementPosition(stateArr));
            }
        }
    }

    /// <summary>
    /// Generates a Graphviz DOT <c>digraph</c> representation of this automaton with custom fill colors for selected
    /// states and custom colors and line styles for selected transitions.
    /// </summary>
    /// <param name="stateColor">
    /// Tuples mapping states to <see cref="SVGColors"/> fill colors. May be <c>null</c> or empty; duplicate state
    /// keys are not permitted.
    /// </param>
    /// <param name="transitionStyle">
    /// Optional tuples mapping individual transitions to an <see cref="SVGColors"/> edge/font color and a
    /// <see cref="GraphVizStyle"/> line style. May be <c>null</c> or empty; duplicate transition keys are not
    /// permitted.
    /// </param>
    /// <returns>
    /// A newly constructed Graphviz DOT <c>digraph</c> string (<c>rankdir=TB</c>) with marked states drawn as
    /// <c>doublecircle</c>, unmarked states as <c>circle</c>, a point node <c>Initial</c> pointing to
    /// <see cref="InitialState"/>, and parallel transitions between the same pair of states merged per style group
    /// into comma-separated labels.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="stateColor"/> contains duplicate states or <paramref name="transitionStyle"/>
    /// contains duplicate transitions.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// Thrown when any tuple in <paramref name="stateColor"/> has a <c>null</c> state or any tuple in
    /// <paramref name="transitionStyle"/> has a <c>null</c> transition.
    /// </exception>
    /// <remarks>
    /// Precondition: this automaton must be non-empty (<see cref="InitialState"/> must not be <c>null</c>), otherwise
    /// sizing the internal string buffer throws <see cref="NullReferenceException"/>. Materializes
    /// <see cref="States"/> and <see cref="Transitions"/>; time complexity is O(|Q| * |Sigma| * n + |delta| + |S_c| + |T_s|)
    /// across n components (plus quadratic string-concatenation cost in the number of parallel transitions between
    /// the same state pair), and space complexity is O(|Q| + |delta| + |S_c| + |T_s|).
    /// </remarks>
    public string ToFormattedDotCode(IEnumerable<(AbstractState q, SVGColors c)> stateColor, IEnumerable<(Transition t, SVGColors c, GraphVizStyle s)> transitionStyle = null)
    {
        stateColor ??= Array.Empty<(AbstractState q, SVGColors c)>();
        transitionStyle ??= Array.Empty<(Transition t, SVGColors c, GraphVizStyle s)>();

        var styleState = stateColor.ToDictionary(s => s.q, s => s.c);
        var styleTrans = transitionStyle.ToDictionary(s => s.t, s => (s.c, s.s));

        var transitions = Transitions.ToArray();
        var states = States.ToArray();

        var dot = new StringBuilder("digraph {\n\trankdir=TB;", (int)Size * InitialState.ToString().Length);

        foreach (var q in states)
        {
            var style = styleState.TryGetValue(q, out var value) ? $" style = filled fillcolor = {value}" : "";
            dot.Append($"\n\t\"{q}\" [shape = {(q.IsMarked ? "doublecircle" : "circle")}{style}];");
        }

        dot.Append($"\n\tInitial [shape = point]; \n\tInitial -> \"{InitialState}\";\n");

        foreach (var group in transitions.GroupBy(t => (t.Origin, t.Destination)))
        {
            var events1 = group.Where(t => !styleTrans.ContainsKey(t))
                .Aggregate("", (acc, t) => acc + "," + t.Trigger)
                .Trim(',');
            if (events1 != "")
                dot.Append($"\n\t\"{group.Key.Origin}\" -> \"{group.Key.Destination}\" [label = \"{events1}\"]");

            foreach (var groupStyle in group.Where(t => styleTrans.ContainsKey(t)).GroupBy(t => styleTrans[t]))
            {
                var events2 = groupStyle.Aggregate("", (acc, t) => acc + "," + t.Trigger).Trim(',');
                var style = $"style = {groupStyle.Key.s} color = {groupStyle.Key.c} fontcolor = {groupStyle.Key.c}";
                dot.Append($"\n\t\"{group.Key.Origin}\" -> \"{group.Key.Destination}\" [label = \"{events2}\" {style}]");
            }
        }

        dot.Append("\n}");
        return dot.ToString();
    }

    /// <summary>
    /// Generates a Graphviz DOT <c>digraph</c> representation of this automaton with custom fill colors for selected
    /// states and custom edge/label colors for selected events.
    /// </summary>
    /// <param name="stateColor">
    /// Tuples mapping states to <see cref="SVGColors"/> fill colors. May be <c>null</c> or empty; duplicate state
    /// keys are not permitted.
    /// </param>
    /// <param name="eventStyle">
    /// Optional tuples mapping trigger events to <see cref="SVGColors"/> edge and font colors. May be <c>null</c> or
    /// empty; duplicate event keys are not permitted.
    /// </param>
    /// <returns>
    /// A newly constructed Graphviz DOT <c>digraph</c> string (<c>rankdir=TB</c>) with marked states drawn as
    /// <c>doublecircle</c>, unmarked states as <c>circle</c>, a point node <c>Initial</c> pointing to
    /// <see cref="InitialState"/>, and parallel transitions between the same pair of states merged per event color
    /// into comma-separated labels.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="stateColor"/> contains duplicate states or <paramref name="eventStyle"/>
    /// contains duplicate events.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// Thrown when any tuple in <paramref name="stateColor"/> has a <c>null</c> state or any tuple in
    /// <paramref name="eventStyle"/> has a <c>null</c> event.
    /// </exception>
    /// <remarks>
    /// Precondition: this automaton must be non-empty (<see cref="InitialState"/> must not be <c>null</c>), otherwise
    /// sizing the internal string buffer throws <see cref="NullReferenceException"/>. Materializes
    /// <see cref="States"/> and <see cref="Transitions"/>; time complexity is O(|Q| * |Sigma| * n + |delta| + |S_c| + |E_s|)
    /// across n components (plus quadratic string-concatenation cost in the number of parallel transitions between
    /// the same state pair), and space complexity is O(|Q| + |delta| + |S_c| + |E_s|).
    /// </remarks>
    public string ToFormattedDotCode(IEnumerable<(AbstractState q, SVGColors c)> stateColor, IEnumerable<(AbstractEvent e, SVGColors c)> eventStyle = null)
    {
        stateColor ??= Array.Empty<(AbstractState q, SVGColors c)>();
        eventStyle ??= Array.Empty<(AbstractEvent e, SVGColors c)>();

        var styleState = stateColor.ToDictionary(s => s.q, s => s.c);
        var styleTrans = eventStyle.ToDictionary(s => s.e, s => s.c);

        var transitions = Transitions.ToArray();
        var states = States.ToArray();

        var dot = new StringBuilder("digraph {\n\trankdir=TB;", (int)Size * InitialState.ToString().Length);

        foreach (var q in states)
        {
            var style = styleState.TryGetValue(q, out var value) ? $" style = filled fillcolor = {value}" : "";
            dot.Append($"\n\t\"{q}\" [shape = {(q.IsMarked ? "doublecircle" : "circle")}{style}];");
        }

        dot.Append($"\n\tInitial [shape = point]; \n\tInitial -> \"{InitialState}\";\n");

        foreach (var group in transitions.GroupBy(t => (t.Origin, t.Destination)))
        {
            var events1 = group.Where(t => !styleTrans.ContainsKey(t.Trigger))
                .Aggregate("", (acc, t) => acc + "," + t.Trigger)
                .Trim(',');
            if (events1 != "")
                dot.Append($"\n\t\"{group.Key.Origin}\" -> \"{group.Key.Destination}\" [label = \"{events1}\"]");

            foreach (var groupStyle in group.Where(t => styleTrans.ContainsKey(t.Trigger)).GroupBy(t => styleTrans[t.Trigger]))
            {
                var events2 = groupStyle.Aggregate("", (acc, t) => acc + "," + t.Trigger).Trim(',');
                var style = $"color = {groupStyle.Key} fontcolor = {groupStyle.Key}";
                dot.Append($"\n\t\"{group.Key.Origin}\" -> \"{group.Key.Destination}\" [label = \"{events2}\" {style}]");
            }
        }

        dot.Append("\n}");
        return dot.ToString();
    }

    /// <summary>
    /// Gets a plain Graphviz DOT <c>digraph</c> representation of this automaton without custom colors or styles.
    /// </summary>
    /// <value>
    /// A newly built DOT string (<c>rankdir=TB</c>) declaring marked states with <c>shape = doublecircle</c>,
    /// unmarked states with <c>shape = circle</c>, a point node <c>Initial</c> pointing to
    /// <see cref="InitialState"/>, and directed edges merging parallel transitions between the same origin and
    /// destination into comma-separated labels.
    /// </value>
    /// <remarks>
    /// Not cached; regenerated on every access. Precondition: this automaton must be non-empty
    /// (<see cref="InitialState"/> must not be <c>null</c>), otherwise sizing the output buffer throws
    /// <see cref="NullReferenceException"/>. Time complexity is O(|Q| * (|Sigma| + 1) * n) across n components, and
    /// space complexity is O(|Q| + |delta|) for the resulting DOT string.
    /// </remarks>
    public string ToDotCode
    {
        get
        {
            var dot = new StringBuilder("digraph {\nrankdir=TB;", (int)Size * InitialState.ToString().Length);

            // Marked states are represented with a double circle.
            dot.Append("\nnode [shape = doublecircle];");
            foreach (var ms in MarkedStates)
                dot.AppendFormat(" \"{0}\" ", ms);

            // All other states are represented with a single circle.
            dot.Append("\nnode [shape = circle];");

            var n = _statesList.Count;
            int[] pos = new int[n];

            // Local function to add transitions from the current state.
            var addTransitions = new Action(() =>
            {
                foreach (var group in GetTransitionsFromState(pos).GroupBy(t => t.Destination))
                {
                    dot.Append($"\"{@group.First().Origin}\" -> \"{@group.Key}\" [ label = \"");
                    var first = true;
                    foreach (var t in group)
                    {
                        if (!first) dot.Append(",");
                        else first = false;
                        dot.Append(t.Trigger);
                    }
                    dot.Append("\" ];\n");
                }
            });

            if (_validStates != null)
            {
                foreach (var s in _validStates)
                {
                    s.Key.Get(pos, _bits, _maxSize);
                    if (!IsMarketState(pos))
                        dot.Append($" \"{ComposeState(pos)}\" ");
                }

                dot.Append($"\nnode [shape = point ]; Initial\nInitial -> \"{InitialState}\";\n");
                foreach (var s in _validStates)
                {
                    s.Key.Get(pos, _bits, _maxSize);
                    addTransitions();
                }
            }
            else if (!IsEmpty())
            {
                do
                {
                    if (!IsMarketState(pos))
                        dot.Append($" \"{ComposeState(pos)}\" ");
                } while (IncrementPosition(pos));

                dot.Append($"\nnode [shape = point ]; Initial\nInitial -> \"{InitialState}\";\n");

                do addTransitions();
                while (IncrementPosition(pos));
            }

            dot.Append("}");
            return dot.ToString();
        }
    }

    /// <summary>
    /// Converts this automaton into an equivalent <see cref="RegularExpression"/> representing its marked language
    /// Lm(G) via state elimination.
    /// </summary>
    /// <value>
    /// <see cref="Symbol.Empty"/> if this automaton is empty (<see cref="Size"/> is 0); otherwise, a simplified
    /// <see cref="RegularExpression"/> accepting exactly the marked language from <see cref="InitialState"/>.
    /// </value>
    /// <remarks>
    /// <para>
    /// <b>Side effect:</b> When the automaton is non-empty and has multiple components or an explicit valid-state
    /// dictionary, accessing this property flattens this instance in place into a single component
    /// before running state elimination. The result is not cached and is recomputed on
    /// every access.
    /// </para>
    /// <para>
    /// <b>Algorithm:</b> Constructs the linear language equation system <c>a[i, j]</c> (sum of events labeling
    /// transitions from state i to state j) and <c>b[i]</c> (<see cref="Symbol.Epsilon"/> if state i is marked,
    /// <see cref="Symbol.Empty"/> otherwise), eliminates states in reverse order from <c>Size - 1</c> down to
    /// <c>0</c> using Arden's rule (<c>a[n, n]*</c>), and returns <c>b[0].Simplify</c>.
    /// </para>
    /// <para>
    /// <b>Complexity:</b> Performs O(|Q|^3) regular-expression combination steps, but intermediate and final
    /// expression trees can grow exponentially in |Q| in the worst case.
    /// </para>
    /// <para>
    /// Reference: J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and
    /// Computation", 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
    /// </para>
    /// </remarks>
    public RegularExpression ToRegularExpression
    {
        get
        {
            if (IsEmpty()) return Symbol.Empty;
            Simplify();

            var size = (int)Size;
            var b = new RegularExpression[size];
            var a = new RegularExpression[size, size];

            // Initialize the regular expression for each transition.
            for (var i = 0; i < size; i++)
            {
                for (var j = 0; j < size; j++)
                    a[i, j] = Symbol.Empty;

                for (var e = 0; e < _eventsUnion.Length; e++)
                {
                    if (_adjacencyList[0].TryGet(i, e, out int val))
                        a[i, val] += _eventsUnion[e];
                }
            }

            // Initialize the state acceptance expressions.
            for (var i = 0; i < size; ++i)
                b[i] = _statesList[0][i].IsMarked ? Symbol.Epsilon : Symbol.Empty;

            // Perform state elimination to compute the regular expression.
            for (var n = size - 1; n >= 0; n--)
            {
                b[n] = new KleeneStar(a[n, n]) * b[n];
                for (var j = 0; j <= n; j++)
                    a[n, j] = new KleeneStar(a[n, n]) * a[n, j];
                for (var i = 0; i <= n; i++)
                {
                    b[i] += a[i, n] * b[n];
                    for (var j = 0; j <= n; j++)
                        a[i, j] += a[i, n] * a[n, j];
                }
            }

            return b[0].Simplify;
        }
    }

    /// <summary>
    /// Gets a delegate implementing the partial transition function delta(s, e) of this automaton.
    /// </summary>
    /// <value>
    /// A <see cref="Func{T1, T2, TResult}"/> that maps a state and an event to <see cref="Some{T}"/> containing the
    /// resulting destination state when the transition is defined, or <see cref="None{T}"/> otherwise.
    /// </value>
    /// <remarks>
    /// <para>
    /// Accessing this property constructs state and event indexes in O(|Sigma| + sum_i |Q_i|) expected time
    /// and space and captures it in the returned closure; the delegate is not cached across property accesses.
    /// </para>
    /// <para>
    /// When invoked with <see cref="Epsilon.EpsilonEvent"/>, the delegate immediately returns <see cref="Some{T}"/>
    /// wrapping the input state without checking whether that state belongs to this automaton. For non-epsilon
    /// events, a stored compound state is matched directly in a flat automaton, with joined labels as a fallback.
    /// Otherwise it is unpacked by component. Events outside a component's alphabet leave that component's state
    /// unchanged. If an explicit valid-state dictionary is present, the destination tuple must belong to it (note
    /// that membership of the origin tuple itself is not checked against that dictionary).
    /// </para>
    /// <para>
    /// Invoking the returned delegate with a <c>null</c> state and a non-epsilon event throws
    /// <see cref="ArgumentNullException"/>. After indexing, each invocation takes O(n * log(2 + |Sigma|)) expected
    /// time for the event lookup and per-component adjacency lookups across n components, and O(n)
    /// auxiliary space.
    /// </para>
    /// </remarks>
    public Func<AbstractState, AbstractEvent, Option<AbstractState>> TransitionFunction
    {
        get
        {
            var n = _statesList.Count;
            var st = new Dictionary<AbstractState, int>[n];
            var eventIndex = IndexEvents(_eventsUnion);
            for (var i = 0; i < n; ++i)
            {
                st[i] = new Dictionary<AbstractState, int>(_statesList[i].Length);
                for (var j = 0; j < _statesList[i].Length; ++j)
                    st[i].Add(_statesList[i][j], j);
            }

            return (s, e) =>
            {
                if (e == Epsilon.EpsilonEvent) return Some<AbstractState>.Create(s);
                var p = s as CompoundState;
                var S = p != null ? p.S : new[] { s };
                if (n == 1 && p != null)
                    S = new[] { st[0].ContainsKey(p) ? s : p.Join() };

                if (S.Length != n) return None<AbstractState>.Create();

                var pos = new int[n];
                for (var i = 0; i < n; ++i)
                {
                    if (!st[i].TryGetValue(S[i], out pos[i]))
                        return None<AbstractState>.Create();
                }

                if (e == null || !eventIndex.TryGetValue(e, out var k)) return None<AbstractState>.Create();

                for (var i = 0; i < n; ++i)
                {
                    if (!_eventsList[i][k]) continue;
                    pos[i] = _adjacencyList[i][pos[i], k];
                    if (pos[i] < 0) return None<AbstractState>.Create();
                }

                if (_validStates != null && !_validStates.ContainsKey(new StatesTuple(pos, _bits, _tupleSize)))
                    return None<AbstractState>.Create();

                return Some<AbstractState>.Create(n == 1 ? _statesList[0][pos[0]] : ComposeState(pos));
            };
        }
    }

    /// <summary>
    /// Gets all transitions (delta) of this automaton.
    /// </summary>
    /// <value>
    /// A lazily evaluated sequence of all outgoing <see cref="Transition"/> instances across every state of this
    /// automaton, or an empty sequence if <see cref="Size"/> is 0.
    /// </value>
    /// <remarks>
    /// Uses deferred execution. Iterates over the explicit valid-state dictionary if present, or over the Cartesian
    /// product of component states otherwise. For each state, uncontrollable transitions are yielded before
    /// controllable transitions; in a composite automaton with specification components, encountering an
    /// uncontrollable event enabled in the plants but disabled in a specification stops transition enumeration for
    /// that state early. Full enumeration takes O(|Q| * |Sigma| * n * log |Sigma|) worst-case time and
    /// O(n + |Sigma_u|) auxiliary space, where n is the number of components and |Sigma_u| is the number of
    /// uncontrollable events.
    /// </remarks>
    public IEnumerable<Transition> Transitions
    {
        get
        {
            var n = _statesList.Count;
            var pos = new int[n];
            if (_validStates != null)
            {
                foreach (var s in _validStates)
                {
                    s.Key.Get(pos, _bits, _maxSize);
                    foreach (var i in GetTransitionsFromState(pos))
                        yield return i;
                }
            }
            else if (!IsEmpty())
            {
                do
                {
                    foreach (var i in GetTransitionsFromState(pos))
                        yield return i;
                } while (IncrementPosition(pos));
            }
        }
    }

    /// <summary>
    /// Gets the uncontrollable events (Sigma_u) in this automaton's alphabet.
    /// </summary>
    /// <value>
    /// A lazily evaluated sequence of all events in <see cref="Events"/> for which
    /// <see cref="AbstractEvent.IsControllable"/> is <c>false</c>, preserving their order in <see cref="Events"/>.
    /// Empty if all events are controllable or the alphabet is empty.
    /// </value>
    public IEnumerable<AbstractEvent> UncontrollableEvents => _eventsUnion.Where(i => !i.IsControllable);

    /// <summary>
    /// Gets the number of uncontrollable events. Events are stored with uncontrollable
    /// events first, so this avoids repeatedly allocating/enumerating LINQ iterators in
    /// supervisor hot paths.
    /// </summary>
    private int UncontrollableEventsCount
    {
        get
        {
            var firstControllable = Array.FindIndex(_eventsUnion, static e => e.IsControllable);
            return firstControllable < 0 ? _eventsUnion.Length : firstControllable;
        }
    }

    /// <summary>
    /// Creates a copy of this automaton with internal component collections pre-sized to the specified capacity.
    /// </summary>
    /// <param name="capacity">
    /// The initial capacity of the component lists. Must be greater than or equal to the
    /// current number of components in this automaton.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> with independently copied event union, adjacency matrices,
    /// event masks, bit-packing arrays, and valid-state dictionary.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="capacity"/> is negative.
    /// </exception>
    /// <exception cref="IndexOutOfRangeException">
    /// Thrown when <paramref name="capacity"/> is smaller than the current number of components.
    /// </exception>
    /// <remarks>
    /// Component <see cref="AbstractState"/> arrays are shared by reference with this instance, while mutable
    /// transition matrices, event-availability arrays, and valid-state dictionaries are deep-copied; any cached
    /// reverse-transition structure is not copied and is rebuilt lazily on demand. Time and space complexity are
    /// O(|Sigma| * n + sum_i |delta_i| + |Q_valid| + capacity), where n is the number of components and |Q_valid| is
    /// the size of the explicit valid-state dictionary (if present).
    /// </remarks>
    public DFA Clone(int capacity)
    {
        var G = new DFA(capacity) { _eventsUnion = (AbstractEvent[])_eventsUnion.Clone() };
        G._statesList.AddRange(_statesList);

        for (var i = 0; i < _adjacencyList.Count; ++i)
        {
            G._adjacencyList.Add(_adjacencyList[i].Clone());
            G._eventsList.Add((bool[])_eventsList[i].Clone());
            G._bits[i] = _bits[i];
            G._maxSize[i] = _maxSize[i];
        }

        // Capacity reserves list storage only. Extra zero offsets would start phantom tuple words.
        if (capacity != _statesList.Count)
        {
            Array.Resize(ref G._bits, _statesList.Count);
            Array.Resize(ref G._maxSize, _statesList.Count);
        }
        G.Size = Size;
        G.Name = Name;
        G._numberOfPlants = _numberOfPlants;
        G._tupleSize = _tupleSize;

        if (_validStates != null)
            G._validStates = new Dictionary<StatesTuple, bool>(_validStates, StatesTupleComparator.GetInstance());

        return G;
    }

    /// <summary>
    /// Creates a copy of this automaton with internal component collections sized to its current number of
    /// components.
    /// </summary>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> produced by <see cref="Clone(int)"/>.
    /// </returns>
    public DFA Clone() => Clone(_statesList.Count());

    /// <summary>
    /// Composes a composite state from an array of positions (one per automaton component).
    /// </summary>
    /// <param name="pPos">An array of indices representing the state in each component.</param>
    /// <returns>An <see cref="AbstractState"/> representing the composite state.</returns>
    private AbstractState ComposeState(int[] pPos)
    {
        var n = pPos.Length;

        if (n == 1) return _statesList[0][pPos[0]];

        var marked = _statesList[0][pPos[0]].IsMarked;
        var states = new AbstractState[n];
        states[0] = _statesList[0][pPos[0]];
        for (var j = 1; j < n; ++j)
        {
            states[j] = _statesList[j][pPos[j]];
            marked &= _statesList[j][pPos[j]].IsMarked;
        }

        return new CompoundState(states, marked ? Marking.Marked : Marking.Unmarked);
    }

    // Consecutive bits avoid the padding between words in the legacy StatesTuple layout.
    private sealed class SearchLayout
    {
        private readonly int[] _shifts;
        internal int Width { get; }

        internal SearchLayout(DFA dfa)
        {
            _shifts = new int[dfa._statesList.Count];
            for (var i = 0; i < _shifts.Length; ++i)
            {
                _shifts[i] = Width;
                Width += ComputeBitsRequired(dfa._statesList[i].Length);
            }
        }

        internal void Unpack(ulong key, int[] positions, int[] masks)
        {
            for (var i = 0; i < positions.Length; ++i)
                positions[i] = (int)(key >> _shifts[i]) & masks[i];
        }

        internal ulong Pack(int[] positions)
        {
            ulong key = 0;
            for (var i = 0; i < positions.Length; ++i) key |= (ulong)positions[i] << _shifts[i];
            return key;
        }
    }

    /// <summary>
    /// Performs a depth-first search (DFS) to explore all composite states.
    /// Optionally checks for "bad" states during the search.
    /// </summary>
    /// <param name="acceptAllStates">If true, all reachable states are accepted; otherwise, only valid states are accepted.</param>
    /// <param name="checkForBadStates">If true, checks and removes bad states during the search.</param>
    /// <returns>True if any bad states were removed; otherwise, false.</returns>
    private bool DepthFirstSearch(bool acceptAllStates, bool checkForBadStates = false)
    {
        // Initialize the DFS stack and reset the total state counter.
        var statesStack = new Stack<StatesTuple>();
        Size = 0;

        // Create the initial composite state tuple.
        var initialState = new StatesTuple(_tupleSize);
        var layout = new SearchLayout(this);
        var packed = acceptAllStates && layout.Width <= 64 ? new HashSet<ulong> { 0 } : null;
        var packedStack = packed == null ? null : new Stack<ulong>();

        // If not accepting all states and the initial state is invalid, the automaton is empty: drop every
        // remaining (now unreachable) valid state so that no orphan state survives, then return.
        if (!acceptAllStates && !_validStates.ContainsKey(initialState))
        {
            _validStates.Clear();
            return false;
        }

        if (packed != null) packedStack.Push(0);
        else
        {
            _validStates[initialState] = !acceptAllStates;
            statesStack.Push(initialState);
        }

        // Launch parallel tasks for DFS using (NumberOfThreads - 1) threads.
        var tasks = new Task[NumberOfThreads - 1];
        for (int i = 0; i < tasks.Length; i++)
        {
            tasks[i] = Task.Run(() => DepthFirstSearchThread(acceptAllStates, statesStack, layout, packed, packedStack));
        }
        // Execute DFS on the current thread.
        DepthFirstSearchThread(acceptAllStates, statesStack, layout, packed, packedStack);
        Task.WaitAll(tasks);

        if (packed != null)
        {
            // Only the final, persistent filter needs the serialized word-aligned representation.
            var keys = packed.ToArray();
            packed = null;
            var positions = new int[_statesList.Count];
            _validStates = new Dictionary<StatesTuple, bool>(keys.Length, StatesTupleComparator.GetInstance());
            foreach (var key in keys)
            {
                layout.Unpack(key, positions, _maxSize);
                _validStates.Add(new StatesTuple(positions, _bits, _tupleSize), false);
            }
        }
        if (acceptAllStates) return false;

        bool newBadStates = false;
        int uncontrollableEventsCount = UncontrollableEventsCount;

        // If bad state checking is enabled, remove the invalid states.
        if (checkForBadStates)
        {
            var unreached = _validStates.Where(kvp => !kvp.Value).ToList();

            // RemoveBlockingStates releases the cached reverse transitions; rebuild them (single-threaded here)
            // before walking backwards from the states this pass left unreached.
            if (unreached.Count > 0)
                MakeReverseTransitions();

            newBadStates = unreached
                .Aggregate(newBadStates, (current, kvp) => current | RemoveBadStates(kvp.Key, uncontrollableEventsCount, true));
        }

        // Clean the _validStates dictionary: remove false entries and reset true entries.
        foreach (var key in _validStates.Keys.ToList())
        {
            if (!_validStates[key]) _validStates.Remove(key);
            else _validStates[key] = false;
        }

        return newBadStates;
    }

    /// <summary>
    /// Performs DFS in a separate thread. This method is used by <see cref="DepthFirstSearch"/> for parallel state exploration.
    /// </summary>
    private void DepthFirstSearchThread(bool acceptAllStates, Stack<StatesTuple> statesStack,
        SearchLayout layout, HashSet<ulong> packed, Stack<ulong> packedStack)
    {
        var length = 0;
        var numAutomata = _statesList.Count;
        var stateArr = new int[numAutomata];
        var stateArrNext = new int[numAutomata];
        var scratch = new StatesTuple(_tupleSize);

        while (true)
        {
            if (packed != null)
            {
                ulong current;
                lock (_lockObject)
                {
                    if (packedStack.Count == 0) break;
                    current = packedStack.Pop();
                }
                layout.Unpack(current, stateArr, _maxSize);
            }
            else
            {
                StatesTuple tuple;
                lock (_lockObject)
                {
                    if (statesStack.Count == 0) break;
                    tuple = statesStack.Pop();
                }
                tuple.Get(stateArr, _bits, _maxSize);
            }
            ++length;

            int e;
            for (e = 0; e < _eventsUnion.Length; ++e)
            {
                var nextEvent = false;
                int i;
                for (i = numAutomata - 1; i >= 0; --i)
                {
                    if (!_eventsList[i][e])
                        stateArrNext[i] = stateArr[i];
                    else if (_adjacencyList[i].TryGet(stateArr[i], e, out int dest))
                        stateArrNext[i] = dest;
                    else
                    {
                        nextEvent = true;
                        break;
                    }
                }

                if (nextEvent) continue;
                if (packed != null)
                {
                    var key = layout.Pack(stateArrNext);
                    lock (_lockObject)
                        if (packed.Add(key)) packedStack.Push(key);
                    continue;
                }
                scratch.Set(stateArrNext, _bits);
                lock (_lockObject)
                {
                    if (acceptAllStates ? _validStates.ContainsKey(scratch)
                        : !_validStates.TryGetValue(scratch, out var seen) || seen) continue;

                    _validStates[scratch] = !acceptAllStates;
                    statesStack.Push(scratch);
                    scratch = new StatesTuple(_tupleSize);
                }
            }
        }

        Interlocked.Add(ref _size, length);
    }

    /// <summary>
    /// Computes a force-directed graph layout for this automaton, writes a LaTeX figure file to disk, and optionally
    /// opens it with the operating system's default handler.
    /// </summary>
    /// <param name="fileName">
    /// Destination file path. If <c>null</c>, <see cref="Name"/> is used. Any <c>'|'</c> characters are replaced
    /// with <c>'_'</c>, and <c>".txt"</c> is appended if the path does not already end with <c>".txt"</c> or
    /// <c>".tex"</c>.
    /// </param>
    /// <param name="openAfterFinish">
    /// If <c>true</c>, opens the written file with <see cref="System.Diagnostics.Process.Start(string)"/> after
    /// generation.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when two distinct states have identical <see cref="AbstractState.ToString"/> labels, or when the
    /// resolved file name is empty or contains invalid path characters.
    /// </exception>
    /// <exception cref="System.IO.IOException">
    /// Thrown when creating or writing the output file fails.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when the process lacks permission to write the output file.
    /// </exception>
    /// <exception cref="System.ComponentModel.Win32Exception">
    /// Thrown when <paramref name="openAfterFinish"/> is <c>true</c> and launching the file fails.
    /// </exception>
    /// <remarks>
    /// Places states initially on a circle and runs a bounded spring-repulsion simulation (keeping
    /// <see cref="InitialState"/> fixed), marking uncontrollable transition labels with a trailing prime
    /// (<c>'</c>). If both <paramref name="fileName"/> and <see cref="Name"/> are <c>null</c>, a
    /// <see cref="NullReferenceException"/> is thrown.
    /// </remarks>
    public void drawLatexFigure(string fileName = null, bool openAfterFinish = true)
    {
        fileName ??= Name;
        fileName = fileName.Replace('|', '_');
        Drawing.drawLatexFigure(this, fileName, openAfterFinish);
    }

    /// <summary>
    /// Computes a force-directed graph layout for this automaton, writes an SVG image file to disk, and optionally
    /// opens it with the operating system's default handler.
    /// </summary>
    /// <param name="fileName">
    /// Destination file path. If <c>null</c>, <see cref="Name"/> is used. Any <c>'|'</c> characters are replaced
    /// with <c>'_'</c>, and <c>".svg"</c> is appended if the path does not already end with <c>".svg"</c>.
    /// </param>
    /// <param name="openAfterFinish">
    /// If <c>true</c>, opens the written SVG file with <see cref="System.Diagnostics.Process.Start(string)"/> after
    /// generation.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when two distinct states have identical <see cref="AbstractState.ToString"/> labels, or when the
    /// resolved file name is empty or contains invalid path characters.
    /// </exception>
    /// <exception cref="System.IO.IOException">
    /// Thrown when creating or writing the output file fails.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when the process lacks permission to write the output file.
    /// </exception>
    /// <exception cref="System.ComponentModel.Win32Exception">
    /// Thrown when <paramref name="openAfterFinish"/> is <c>true</c> and launching the file fails.
    /// </exception>
    /// <remarks>
    /// Uses the same circular initialization and bounded spring-repulsion layout as
    /// <see cref="drawLatexFigure(string, bool)"/>, annotating uncontrollable transition labels with a trailing prime
    /// (<c>'</c>). If both <paramref name="fileName"/> and <see cref="Name"/> are <c>null</c>, a
    /// <see cref="NullReferenceException"/> is thrown.
    /// </remarks>
    public void drawSVGFigure(string fileName = null, bool openAfterFinish = true)
    {
        fileName ??= Name;
        fileName = fileName.Replace('|', '_');
        Drawing.drawSVG(this, fileName, openAfterFinish);
    }

    /// <summary>
    /// Explores the automaton states starting from a given state using a modified DFS that also removes bad states.
    /// </summary>
    /// <param name="obj">An identifier for the plant component.</param>
    /// <param name="statesStack">A stack of state tuples to process.</param>
    /// <param name="removeBadStates">A stack indicating whether bad state removal should occur.</param>
    private void FindStates(int obj, Stack<StatesTuple> statesStack, Stack<bool> removeBadStates)
    {
        var n = _statesList.Count;
        var nPlant = obj;
        var pos = new int[n];
        var nextPosition = new int[n];
        var uncontrollableEventsCount = UncontrollableEventsCount;
        var nextStates = new StatesTuple[uncontrollableEventsCount];
        var nextTuple = new StatesTuple(_tupleSize);

        while (true)
        {
            var nextState = false;
            StatesTuple tuple;
            bool vRemoveBadStates;
            lock (_lockObject)
            {
                if (statesStack.Count == 0) break;
                tuple = statesStack.Pop();
                vRemoveBadStates = removeBadStates.Pop();
                if (_validStates.ContainsKey(tuple)) continue;
            }

            tuple.Get(pos, _bits, _maxSize);
            var k = 0;

            for (var e = 0; e < uncontrollableEventsCount; ++e)
            {
                var nextEvent = false;
                var plantHasEvent = false;

                for (var i = 0; i < nPlant; ++i)
                {
                    if (!_eventsList[i][e]) nextPosition[i] = pos[i];
                    else if (_adjacencyList[i].TryGet(pos[i], e, out var val))
                    {
                        nextPosition[i] = val;
                        plantHasEvent = true;
                    }
                    else
                    {
                        nextEvent = true;
                        break;
                    }
                }

                if (nextEvent) continue;

                for (var i = nPlant; i < n; ++i)
                {
                    if (!_eventsList[i][e])
                        nextPosition[i] = pos[i];
                    else if (_adjacencyList[i].TryGet(pos[i], e, out int val))
                        nextPosition[i] = val;
                    else
                    {
                        if (!plantHasEvent)
                        {
                            nextEvent = true;
                            break;
                        }

                        if (vRemoveBadStates) RemoveBadStates(tuple, uncontrollableEventsCount);
                        nextState = true;
                        break;
                    }
                }

                if (nextState) break;
                if (nextEvent) continue;

                if (nextStates[k].MData == null) nextStates[k] = new StatesTuple(_tupleSize);
                nextStates[k++].Set(nextPosition, _bits);
            }

            if (nextState) continue;

            lock (_lockObject)
            {
                if (_validStates.ContainsKey(tuple)) continue;

                var j = 0;
                for (var i = 0; i < k; ++i)
                {
                    if (!_validStates.TryGetValue(nextStates[i], out var vValue))
                    {
                        statesStack.Push(nextStates[i].Copy());
                        removeBadStates.Push(true);
                        ++j;
                    }
                    else if (vValue)
                    {
                        while (--j >= 0)
                        {
                            statesStack.Pop();
                            removeBadStates.Pop();
                        }

                        _validStates.Add(tuple, true);
                        RemoveBadStates(tuple, uncontrollableEventsCount);
                        nextState = true;
                        break;
                    }
                }

                if (nextState) continue;

                _validStates.Add(tuple, false);
            }

            for (var e = uncontrollableEventsCount; e < _eventsUnion.Length; ++e)
            {
                var nextEvent = false;
                for (var i = 0; i < n; ++i)
                {
                    if (!_eventsList[i][e])
                        nextPosition[i] = pos[i];
                    else if (_adjacencyList[i].TryGet(pos[i], e, out int val))
                        nextPosition[i] = val;
                    else
                    {
                        nextEvent = true;
                        break;
                    }
                }

                if (nextEvent) continue;
                nextTuple.Set(nextPosition, _bits);

                lock (_lockObject)
                {
                    if (_validStates.ContainsKey(nextTuple)) continue;
                    statesStack.Push(nextTuple.Copy());
                    removeBadStates.Push(false);
                }
            }
        }
    }

    /// <summary>
    /// Retrieves all outgoing transitions from the composite state represented by the specified positions.
    /// </summary>
    /// <param name="pos">An array representing the current position in each automaton component.</param>
    /// <returns>An enumerable collection of <see cref="Transition"/> objects from the current state.</returns>
    private IEnumerable<Transition> GetTransitionsFromState(int[] pos)
    {
        var n = _statesList.Count;
        if (n == 1 && _numberOfPlants == 1)
        {
            var probe = _validStates == null ? default : new StatesTuple(_tupleSize);
            foreach (var edge in _adjacencyList[0].EnumerateTransitions(pos[0]))
            {
                if (_validStates != null)
                {
                    probe.MData[0] = (uint)edge.s;
                    if (!_validStates.ContainsKey(probe)) continue;
                }
                yield return new Transition(_statesList[0][pos[0]], _eventsUnion[edge.e], _statesList[0][edge.s]);
            }
            yield break;
        }
        var nextPosition = new int[n];
        var scratch = _validStates == null ? default : new StatesTuple(_tupleSize);
        int e, i;
        var uncontrollableEventsCount = UncontrollableEventsCount;
        var pending = new Transition[uncontrollableEventsCount];
        var k = 0;

        var currentState = ComposeState(pos);

        // Process uncontrollable events first.
        for (e = 0; e < uncontrollableEventsCount; ++e)
        {
            var nextEvent = false;
            var plantHasEvent = false;

            for (i = 0; i < _numberOfPlants; ++i)
            {
                if (!_eventsList[i][e])
                    nextPosition[i] = pos[i];
                else if (_adjacencyList[i].TryGet(pos[i], e, out int val))
                {
                    nextPosition[i] = val;
                    plantHasEvent = true;
                }
                else
                {
                    nextEvent = true;
                    break;
                }
            }

            if (nextEvent) continue;

            for (i = _numberOfPlants; i < n; ++i)
            {
                if (!_eventsList[i][e])
                    nextPosition[i] = pos[i];
                else if (_adjacencyList[i].TryGet(pos[i], e, out int val))
                    nextPosition[i] = val;
                else
                {
                    if (!plantHasEvent)
                    {
                        nextEvent = true;
                        break;
                    }

                    yield break;
                }
            }

            if (nextEvent) continue;

            if (_validStates != null)
            {
                scratch.Set(nextPosition, _bits);
                if (!_validStates.ContainsKey(scratch)) continue;
            }
            pending[k++] = new Transition(currentState, _eventsUnion[e], ComposeState(nextPosition));
        }

        for (i = 0; i < k; ++i) yield return pending[i];

        // Process controllable events.
        for (e = uncontrollableEventsCount; e < _eventsUnion.Length; ++e)
        {
            var nextEvent = false;
            for (i = 0; i < n; ++i)
            {
                if (!_eventsList[i][e])
                    nextPosition[i] = pos[i];
                else if (_adjacencyList[i].TryGet(pos[i], e, out int val))
                    nextPosition[i] = val;
                else
                {
                    nextEvent = true;
                    break;
                }
            }

            if (nextEvent) continue;
            if (_validStates != null)
            {
                scratch.Set(nextPosition, _bits);
                if (!_validStates.ContainsKey(scratch)) continue;
            }
            var nextState = ComposeState(nextPosition);
            yield return new Transition(currentState, _eventsUnion[e], nextState);
        }
    }

    /// <summary>
    /// Increments the given composite state position to the next possible state.
    /// </summary>
    /// <param name="pPos">An array of indices representing the current state in each component.</param>
    /// <returns>
    /// True if the position was successfully incremented to a new valid state; false if all states have been exhausted.
    /// </returns>
    private bool IncrementPosition(int[] pPos)
    {
        var k = _statesList.Count - 1;
        while (k >= 0)
        {
            if (++pPos[k] < _statesList[k].Length)
                return true;
            pPos[k] = 0;
            --k;
        }

        return false;
    }

    /// <summary>
    /// Performs an inverse search on the automaton to explore states from which the current state can be reached.
    /// </summary>
    /// <param name="pParam">
    /// A parameter indicating whether valid state checking should be skipped.
    /// </param>
    /// <param name="statesStack">
    /// A shared stack used to store state tuples for inverse search.
    /// </param>
    private void InverseSearchThread(bool pParam, Stack<StatesTuple> statesStack)
    {
        var length = 0;
        var predecessors = new Predecessors(this);
        var acceptAll = pParam;
        Action<StatesTuple> visit = scratch =>
        {
            lock (statesStack)
            {
                if ((!_validStates.TryGetValue(scratch, out var seen) && !acceptAll) || seen) return;
                var owned = scratch.Copy();
                _validStates[owned] = true;
                statesStack.Push(owned);
            }
        };
        while (true)
        {
            StatesTuple tuple;
            lock (statesStack)
            {
                if (statesStack.Count == 0) break;
                tuple = statesStack.Pop();
            }
            ++length;
            predecessors.Visit(tuple, _eventsUnion.Length, visit);
        }
        Interlocked.Add(ref _size, length);
    }

    /// <summary>
    /// Determines whether the automaton is empty.
    /// </summary>
    /// <returns>True if the automaton contains no states; otherwise, false.</returns>
    private bool IsEmpty() => Size == 0;

    /// <summary>
    /// Checks if the composite state represented by the given positions is marked.
    /// </summary>
    /// <param name="pPos">An array of indices representing the composite state.</param>
    /// <returns>True if the composite state is marked; otherwise, false.</returns>
    private bool IsMarketState(int[] pPos)
    {
        var n = _statesList.Count;
        for (var i = 0; i < n; ++i)
            if (!_statesList[i][pPos[i]].IsMarked)
                return false;

        return true;
    }

    /// <summary>
    /// Constructs the reverse transitions list for the automaton.
    /// This method is executed only once and caches the result.
    /// </summary>
    private void MakeReverseTransitions()
    {
        if (_reverse != null) return;
        // A component outside the event alphabet stays put. Do not store those implicit self-loops.
        _participants = new int[_eventsUnion.Length][];
        var components = Enumerable.Range(0, _statesList.Count).ToArray();
        for (var e = 0; e < _participants.Length; ++e)
            _participants[e] = components.Where(i => _eventsList[i][e]).ToArray();

        var reverse = new ReverseIndex[components.Length];
        Parallel.For(0, components.Length, new ParallelOptions { MaxDegreeOfParallelism = NumberOfThreads },
            i => reverse[i] = new ReverseIndex(_adjacencyList[i]));
        _reverse = reverse;
    }

    private sealed class ReverseIndex
    {
        internal readonly int[] Offsets, Events, Origins;

        internal ReverseIndex(AdjacencyMatrix matrix, bool sortByEvent = true)
        {
            Offsets = new int[matrix.Length + 1];
            for (var s = 0; s < matrix.Length; ++s)
                foreach (var edge in matrix.EnumerateTransitions(s)) ++Offsets[edge.s + 1];
            for (var s = 0; s < matrix.Length; ++s) Offsets[s + 1] += Offsets[s];

            Events = new int[Offsets[matrix.Length]];
            Origins = new int[Events.Length];
            var cursor = (int[])Offsets.Clone();
            for (var s = 0; s < matrix.Length; ++s)
                foreach (var (e, dest) in matrix.EnumerateTransitions(s))
                {
                    var k = cursor[dest]++;
                    Events[k] = e;
                    Origins[k] = s;
                }
            if (!sortByEvent) return;
            for (var s = 0; s < matrix.Length; ++s)
                if (Offsets[s + 1] - Offsets[s] > 1)
                    Array.Sort(Events, Origins, Offsets[s], Offsets[s + 1] - Offsets[s]);
        }

        internal int First(int state, int e)
        {
            var lo = Offsets[state];
            var end = Offsets[state + 1];
            var hi = end;
            while (lo < hi)
            {
                var mid = lo + ((hi - lo) >> 1);
                if (Events[mid] < e) lo = mid + 1;
                else hi = mid;
            }
            return lo < end && Events[lo] == e ? lo : -1;
        }
    }

    // Reuse one set of Cartesian-product cursors per worker across all predecessor lookups.
    private sealed class Predecessors
    {
        private readonly DFA _dfa;
        private readonly int[] _pos, _next, _first, _cursor;
        private readonly StatesTuple _scratch;

        internal Predecessors(DFA dfa)
        {
            _dfa = dfa;
            var n = dfa._statesList.Count;
            _pos = new int[n];
            _next = new int[n];
            _first = new int[n];
            _cursor = new int[n];
            _scratch = new StatesTuple(dfa._tupleSize);
        }

        internal void Visit(StatesTuple state, int eventCount, Action<StatesTuple> visit)
        {
            state.Get(_pos, _dfa._bits, _dfa._maxSize);
            Array.Copy(_pos, _next, _pos.Length);
            for (var e = 0; e < eventCount; ++e)
            {
                var components = _dfa._participants[e];
                var k = 0;
                for (; k < components.Length; ++k)
                {
                    var i = components[k];
                    var index = _dfa._reverse[i];
                    var start = index.First(_pos[i], e);
                    if (start < 0) break;
                    _cursor[i] = _first[i] = start;
                    _next[i] = index.Origins[start];
                }
                if (k == components.Length)
                {
                    do
                    {
                        _scratch.Set(_next, _dfa._bits);
                        visit(_scratch);
                        for (k = components.Length - 1; k >= 0; --k)
                        {
                            var i = components[k];
                            var index = _dfa._reverse[i];
                            var next = ++_cursor[i];
                            if (next < index.Offsets[_pos[i] + 1] && index.Events[next] == e)
                            {
                                _next[i] = index.Origins[next];
                                break;
                            }
                            _cursor[i] = _first[i];
                            _next[i] = index.Origins[_first[i]];
                        }
                    } while (k >= 0);
                }
                foreach (var i in components) _next[i] = _pos[i];
            }
        }
    }

    /// <summary>
    /// Minimizes the automaton by computing the coarsest language-equivalent partition
    /// of its states using Hopcroft-style partition refinement.
    /// This method updates the states, transitions, and associated internal data structures.
    /// </summary>
    private void Minimize()
    {
        var oldStates = _statesList[0];
        var oldAdjacency = _adjacencyList[0];
        var numStatesOld = oldStates.Length;
        var numEvents = _eventsUnion.Length;

        if (numStatesOld <= 1)
        {
            Name = "Min(" + Name + ")";
            return;
        }

        var reverse = new ReverseIndex(oldAdjacency, sortByEvent: false);
        var revOffsets = reverse.Offsets;
        var revEvents = reverse.Events;
        var revOrigins = reverse.Origins;

        // Refinable partition representation:
        // - elements[blockStart[b] .. blockEnd[b]) holds the states in block b.
        // - location[s] is the index of state s in elements.
        // - blockOf[s] is the block id containing state s.
        var elements = new int[numStatesOld];
        var location = new int[numStatesOld];
        var blockOf = new int[numStatesOld];
        var blockStart = new int[numStatesOld];
        var blockEnd = new int[numStatesOld];

        // Initial partition: {unmarked, marked}, dropping any empty block.
        var unmarkedCount = 0;
        for (var s = 0; s < numStatesOld; ++s)
            if (!oldStates[s].IsMarked) unmarkedCount++;

        int blockCount;
        if (unmarkedCount == 0 || unmarkedCount == numStatesOld)
        {
            for (var s = 0; s < numStatesOld; ++s)
            {
                elements[s] = s;
                location[s] = s;
                blockOf[s] = 0;
            }

            blockStart[0] = 0;
            blockEnd[0] = numStatesOld;
            blockCount = 1;
        }
        else
        {
            var uPos = 0;
            var mPos = unmarkedCount;
            for (var s = 0; s < numStatesOld; ++s)
            {
                if (!oldStates[s].IsMarked)
                {
                    elements[uPos] = s;
                    location[s] = uPos;
                    blockOf[s] = 0;
                    uPos++;
                }
                else
                {
                    elements[mPos] = s;
                    location[s] = mPos;
                    blockOf[s] = 1;
                    mPos++;
                }
            }

            blockStart[0] = 0;
            blockEnd[0] = unmarkedCount;
            blockStart[1] = unmarkedCount;
            blockEnd[1] = numStatesOld;
            blockCount = 2;
        }

        // Scratch structures reused across refinement steps.
        var predsByEvent = new List<int>[numEvents];
        var touchedEvents = new List<int>();
        var touchedBlocks = new List<int>();
        var splitCount = new int[numStatesOld];
        var splitEnd = new int[numStatesOld];

        // Every initial block and every newly created (smaller-half) block is processed once
        // in FIFO order. Processing all initial blocks is required for partial DFAs so that
        // states with a defined transition into a block are separated from states lacking one.
        for (var splitter = 0; splitter < blockCount; ++splitter)
        {
            if (blockCount == numStatesOld) break;

            var cStart = blockStart[splitter];
            var cEnd = blockEnd[splitter];

            // Snapshot incoming transitions grouped by event before splitting any blocks,
            // so even if splitter splits itself on an earlier event, later events still
            // refine against the full snapshot.
            touchedEvents.Clear();
            for (var i = cStart; i < cEnd; ++i)
            {
                var dest = elements[i];
                var rStart = revOffsets[dest];
                var rEnd = revOffsets[dest + 1];
                for (var r = rStart; r < rEnd; ++r)
                {
                    var e = revEvents[r];
                    var list = predsByEvent[e];
                    if (list == null)
                    {
                        list = new List<int>();
                        predsByEvent[e] = list;
                    }

                    if (list.Count == 0)
                        touchedEvents.Add(e);

                    list.Add(revOrigins[r]);
                }
            }

            for (var ti = 0; ti < touchedEvents.Count; ++ti)
            {
                var e = touchedEvents[ti];
                var preds = predsByEvent[e];

                touchedBlocks.Clear();
                for (var pi = 0; pi < preds.Count; ++pi)
                {
                    var u = preds[pi];
                    var b = blockOf[u];
                    if (splitCount[b] == 0)
                    {
                        touchedBlocks.Add(b);
                        splitEnd[b] = blockStart[b];
                    }

                    var loc = location[u];
                    var target = splitEnd[b];
                    if (loc >= target)
                    {
                        var other = elements[target];
                        elements[target] = u;
                        elements[loc] = other;
                        location[u] = target;
                        location[other] = loc;
                        splitEnd[b] = target + 1;
                        splitCount[b]++;
                    }
                }

                preds.Clear();

                for (var bi = 0; bi < touchedBlocks.Count; ++bi)
                {
                    var b = touchedBlocks[bi];
                    var countIn = splitCount[b];
                    splitCount[b] = 0;

                    var start = blockStart[b];
                    var end = blockEnd[b];
                    var total = end - start;

                    if (countIn == total) continue;

                    var newBlock = blockCount++;
                    var countOut = total - countIn;
                    var mid = start + countIn;

                    // Always assign the smaller half to newBlock so every state halves its
                    // block size when entering a new block (O((n + |E|) log n) total work).
                    if (countIn <= countOut)
                    {
                        blockStart[newBlock] = start;
                        blockEnd[newBlock] = mid;
                        blockStart[b] = mid;
                    }
                    else
                    {
                        blockStart[newBlock] = mid;
                        blockEnd[newBlock] = end;
                        blockEnd[b] = mid;
                    }

                    for (var k = blockStart[newBlock]; k < blockEnd[newBlock]; ++k)
                        blockOf[elements[k]] = newBlock;
                }
            }
        }

        // Build minimized states and transitions, ensuring the initial state's block is at index 0.
        var initialBlock = blockOf[0];
        var newStates = new AbstractState[blockCount];
        var newTransitions = new AdjacencyMatrix(blockCount, numEvents, true);

        for (var b = 0; b < blockCount; ++b)
        {
            var start = blockStart[b];
            var end = blockEnd[b];
            var len = end - start;
            if (len > 1)
                Array.Sort(elements, start, len);

            var newIdx = b == initialBlock ? 0 : b == 0 ? initialBlock : b;

            if (len == 1)
            {
                newStates[newIdx] = oldStates[elements[start]];
            }
            else if (len == 2)
            {
                newStates[newIdx] = oldStates[elements[start]].MergeWith(oldStates[elements[start + 1]]);
            }
            else
            {
                var totalParts = 0;
                for (var k = start; k < end; ++k)
                    totalParts += oldStates[elements[k]].S.Length;

                var parts = new AbstractState[totalParts];
                var offset = 0;
                for (var k = start; k < end; ++k)
                {
                    var sParts = oldStates[elements[k]].S;
                    Array.Copy(sParts, 0, parts, offset, sParts.Length);
                    offset += sParts.Length;
                }

                newStates[newIdx] = new CompoundState(parts, oldStates[elements[start]].Marking);
            }

            // Every state in block b shares identical outgoing transitions modulo blockOf.
            var rep = elements[start];
            foreach (var (e, dest) in oldAdjacency.EnumerateTransitions(rep))
            {
                var destBlock = blockOf[dest];
                var newDest = destBlock == initialBlock ? 0 : destBlock == 0 ? initialBlock : destBlock;
                newTransitions.Add(newIdx, e, newDest);
            }
        }

        newTransitions.TrimExcess();

        _statesList[0] = newStates;
        _adjacencyList[0] = newTransitions;
        _maxSize[0] = (1 << MinNumOfBits(newStates.Length)) - 1;
        Size = newStates.Length;
        Name = "Min(" + Name + ")";
    }

    /// <summary>
    /// Removes states that are considered "bad" (i.e. states that cannot be reached or lead to unsafe conditions).
    /// </summary>
    /// <param name="initialPos">The initial composite state tuple from which removal is started.</param>
    /// <param name="uncontrolEventsCount">The count of uncontrollable events.</param>
    /// <param name="defaultValue">
    /// The default validity value used when marking states. True indicates removal.
    /// </param>
    /// <returns>True if any bad state was removed; otherwise, false.</returns>
    private bool RemoveBadStates(StatesTuple initialPos, int uncontrolEventsCount, bool defaultValue = false)
    {
        if (uncontrolEventsCount == 0) return false;
        var stack = new Stack<StatesTuple>();
        var predecessors = new Predecessors(this);
        var found = false;
        Action<StatesTuple> visit = scratch =>
        {
            lock (_lockObject)
            {
                if (!_validStates.TryGetValue(scratch, out var value) || value != defaultValue) return;
                _validStates[scratch] = !defaultValue;
                stack.Push(scratch.Copy());
                found = true;
            }
        };
        stack.Push(initialPos);
        while (stack.Count > 0) predecessors.Visit(stack.Pop(), uncontrolEventsCount, visit);
        return found;
    }

    /// <summary>
    /// Removes states that are not accessible from the initial state.
    /// If the _validStates dictionary is null, it is initialized via a DFS.
    /// </summary>
    private void RemoveNoAccessibleStates()
    {
        if (IsEmpty()) return;
        if (_validStates == null)
        {
            _validStates = new Dictionary<StatesTuple, bool>(StatesTupleComparator.GetInstance());
            DepthFirstSearch(true);
        }
        else
        {
            DepthFirstSearch(false);
        }
    }

    /// <summary>
    /// Obsolete alias for <see cref="ShowAutomaton(string)"/>. Renders this automaton in an HTML viewer using
    /// Graphviz DOT and Viz.js.
    /// </summary>
    /// <param name="name">
    /// Base file name and page title for the generated HTML file. If empty (<c>""</c>), <see cref="Name"/> is used.
    /// </param>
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
    /// Generates <see cref="ToDotCode"/>, writes a self-contained HTML file that renders the automaton via Viz.js
    /// (with SVG and PNG export buttons), and opens it in the system's default browser.
    /// </summary>
    /// <param name="name">
    /// Base file name (without extension) and HTML page title. If empty (<c>""</c>), <see cref="Name"/> is used.
    /// Invalid filename characters are replaced with <c>'_'</c> and <c>"||"</c> is replaced with <c>"-"</c>. Must not
    /// resolve to <c>null</c>.
    /// </param>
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
    /// Requires a non-empty automaton (otherwise accessing <see cref="ToDotCode"/> throws
    /// <see cref="NullReferenceException"/>). Blocks the calling thread for 1 second after launching the viewer.
    /// </remarks>
    public void ShowAutomaton(string name = "")
    {
        if (name == "") name = Name;
        Draw.ShowDotCode(ToDotCode, name);
    }

    /// <summary>
    /// Renders this automaton with custom state colors and transition colors/styles into an HTML/Viz.js viewer and
    /// opens it in the system's default browser.
    /// </summary>
    /// <param name="stateStyle">
    /// Tuples mapping states to <see cref="SVGColors"/> fill colors. May be <c>null</c> or empty; duplicate state
    /// keys are not permitted.
    /// </param>
    /// <param name="TransitionStyle">
    /// Optional tuples mapping transitions to an <see cref="SVGColors"/> color and a <see cref="GraphVizStyle"/>
    /// line style. May be <c>null</c> or empty; duplicate transition keys are not permitted.
    /// </param>
    /// <param name="name">
    /// Base file name and HTML page title. If empty (<c>""</c>), <see cref="Name"/> is used. Must not resolve to
    /// <c>null</c>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="stateStyle"/> contains duplicate states or <paramref name="TransitionStyle"/>
    /// contains duplicate transitions.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// Thrown when any tuple in <paramref name="stateStyle"/> has a <c>null</c> state or any tuple in
    /// <paramref name="TransitionStyle"/> has a <c>null</c> transition.
    /// </exception>
    /// <exception cref="System.IO.IOException">
    /// Thrown when creating or writing the HTML file fails.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when the process lacks permission to write the HTML file.
    /// </exception>
    /// <exception cref="System.ComponentModel.Win32Exception">
    /// Thrown when launching the system viewer process fails.
    /// </exception>
    /// <remarks>
    /// Generates DOT code via
    /// <see cref="ToFormattedDotCode(IEnumerable{ValueTuple{AbstractState, SVGColors}}, IEnumerable{ValueTuple{Transition, SVGColors, GraphVizStyle}})"/>,
    /// writes <c>&lt;sanitizedName&gt;.html</c>, opens it via the OS viewer, and sleeps 1 second. Requires a
    /// non-empty automaton.
    /// </remarks>
    public void ShowFormattedAutomaton(IEnumerable<(AbstractState q, SVGColors c)> stateStyle, IEnumerable<(Transition t, SVGColors c, GraphVizStyle s)> TransitionStyle = null, string name = "")
    {
        if (name == "") name = Name;
        Draw.ShowDotCode(ToFormattedDotCode(stateStyle, TransitionStyle), name);
    }

    /// <summary>
    /// Renders this automaton with custom state colors and event colors into an HTML/Viz.js viewer and opens it in
    /// the system's default browser.
    /// </summary>
    /// <param name="stateStyle">
    /// Tuples mapping states to <see cref="SVGColors"/> fill colors. May be <c>null</c> or empty; duplicate state
    /// keys are not permitted.
    /// </param>
    /// <param name="eventStyle">
    /// Tuples mapping trigger events to <see cref="SVGColors"/> edge and font colors. May be <c>null</c> or empty;
    /// duplicate event keys are not permitted.
    /// </param>
    /// <param name="name">
    /// Base file name and HTML page title. If empty (<c>""</c>), <see cref="Name"/> is used. Must not resolve to
    /// <c>null</c>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="stateStyle"/> contains duplicate states or <paramref name="eventStyle"/>
    /// contains duplicate events.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// Thrown when any tuple in <paramref name="stateStyle"/> has a <c>null</c> state or any tuple in
    /// <paramref name="eventStyle"/> has a <c>null</c> event.
    /// </exception>
    /// <exception cref="System.IO.IOException">
    /// Thrown when creating or writing the HTML file fails.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when the process lacks permission to write the HTML file.
    /// </exception>
    /// <exception cref="System.ComponentModel.Win32Exception">
    /// Thrown when launching the system viewer process fails.
    /// </exception>
    /// <remarks>
    /// Generates DOT code via
    /// <see cref="ToFormattedDotCode(IEnumerable{ValueTuple{AbstractState, SVGColors}}, IEnumerable{ValueTuple{AbstractEvent, SVGColors}})"/>,
    /// writes <c>&lt;sanitizedName&gt;.html</c>, opens it via the OS viewer, and sleeps 1 second. Requires a
    /// non-empty automaton.
    /// </remarks>
    public void ShowFormattedAutomaton(IEnumerable<(AbstractState q, SVGColors c)> stateStyle, IEnumerable<(AbstractEvent e, SVGColors c)> eventStyle, string name = "")
    {
        if (name == "") name = Name;
        Draw.ShowDotCode(ToFormattedDotCode(stateStyle, eventStyle), name);
    }

    /// <summary>
    /// Simplifies the automaton by removing unreachable states and minimizing transitions.
    /// The method updates the internal states and transition structures.
    /// </summary>
    private void Simplify()
    {
        var n = _statesList.Count;
        if (_validStates == null && n == 1) return;

        var newStates = new AbstractState[Size];
        var newAdjacencyMatrix = new AdjacencyMatrix((int)Size, _eventsUnion.Length);
        var positionNewStates = new Dictionary<StatesTuple, int>((int)Size, StatesTupleComparator.GetInstance());
        var id = 0;
        var pos0 = new int[n];

        if (_validStates != null)
        {
            // Reverse searches seed marked states first; dictionary order does not identify the initial state.
            var initial = new StatesTuple(_tupleSize);
            if (_validStates.ContainsKey(initial))
            {
                newStates[0] = ComposeState(pos0);
                positionNewStates.Add(initial, id++);
            }
            foreach (var state in _validStates)
            {
                if (StatesTupleComparator.GetInstance().Equals(initial, state.Key)) continue;
                state.Key.Get(pos0, _bits, _maxSize);
                newStates[id] = ComposeState(pos0);
                positionNewStates.Add(state.Key, id);
                ++id;
            }
        }
        else if (!IsEmpty())
        {
            do
            {
                newStates[id] = ComposeState(pos0);
                positionNewStates.Add(new StatesTuple(pos0, _bits, _tupleSize), id);
                ++id;
            } while (IncrementPosition(pos0));
        }

        void Loop(KeyValuePair<StatesTuple, int> state)
        {
            var pos = new int[n];
            var nextPos = new int[n];
            var nextTuple = new StatesTuple(_tupleSize);

            state.Key.Get(pos, _bits, _maxSize);

            for (var e = 0; e < _eventsUnion.Length; ++e)
            {
                var nextEvent = false;
                for (var j = n - 1; j >= 0; --j)
                {
                    if (_eventsList[j][e])
                    {
                        if (_adjacencyList[j].TryGet(pos[j], e, out int val))
                            nextPos[j] = val;
                        else
                        {
                            nextEvent = true;
                            break;
                        }
                    }
                    else
                        nextPos[j] = pos[j];
                }

                if (nextEvent) continue;

                nextTuple.Set(nextPos, _bits);
                if (positionNewStates.TryGetValue(nextTuple, out var k))
                    newAdjacencyMatrix.Add(state.Value, e, k);
            }
        }
        Parallel.ForEach(positionNewStates, new ParallelOptions { MaxDegreeOfParallelism = NumberOfThreads }, Loop);

        _statesList.Clear();
        _adjacencyList.Clear();
        _eventsList.Clear();
        _validStates = null;

        _statesList.Add(newStates);
        newAdjacencyMatrix.TrimExcess();
        _adjacencyList.Add(newAdjacencyMatrix);

        _eventsList.Add(new bool[_eventsUnion.Length]);
        for (var j = 0; j < _eventsUnion.Length; ++j)
            _eventsList[0][j] = true;

        _statesList.TrimExcess();
        _eventsList.TrimExcess();
        positionNewStates = null;

        _bits = new int[1];
        _tupleSize = 1;
        _numberOfPlants = 1;
        _maxSize = new int[1];
        _maxSize[0] = (1 << MinNumOfBits((int)Size)) - 1;
    }

    /// <summary>
    /// Obsolete. Flattens this automaton in place, optionally renames every state to its decimal index, and
    /// optionally updates <see cref="Name"/>. Use <see cref="SimplifyStatesName()"/> instead.
    /// </summary>
    /// <param name="newName">
    /// Optional new value for <see cref="Name"/>. If <c>null</c>, <see cref="Name"/> is left unchanged.
    /// </param>
    /// <param name="simplifyStatesName">
    /// If <c>true</c>, replaces each state at index <c>s</c> with a new <see cref="State"/> named
    /// <c>s.ToString()</c> preserving its <see cref="AbstractState.Marking"/>; if <c>false</c>, state objects are
    /// not renamed.
    /// </param>
    /// <returns>
    /// A <see cref="Dictionary{TKey, TValue}"/> mapping each newly assigned numeric state name (<c>"0"</c>,
    /// <c>"1"</c>, ...) to the original state's <see cref="AbstractState.ToString"/> label, or an empty dictionary
    /// when <paramref name="simplifyStatesName"/> is <c>false</c>.
    /// </returns>
    /// <remarks>
    /// <b>Side effect:</b> Mutates this instance in place by collapsing multi-component or valid-state-filtered
    /// representations into a single component and overwriting entries in the
    /// internal state array. Worst-case time complexity is O(|Q| * |Sigma| * n) for flattening plus O(|Q|) for
    /// renaming, where n is the number of components.
    /// </remarks>
    [Obsolete("This method will soon be deprecated, use \"G = G.SimplifyStatesName();\" instead")]
    public Dictionary<string, string> simplifyName(string newName = null, bool simplifyStatesName = true)
    {
        Simplify();
        var namesMap = new Dictionary<string, string>(_statesList[0].Length);

        if (simplifyStatesName)
        {
            for (var s = 0; s < _statesList[0].Length; ++s)
            {
                var newStateName = s.ToString();
                namesMap.Add(newStateName, _statesList[0][s].ToString());
                _statesList[0][s] = new State(newStateName, _statesList[0][s].Marking);
            }
        }

        if (newName != null) Name = newName;

        return namesMap;
    }

    /// <summary>
    /// Returns a new single-component automaton isomorphic to this one with compact sequential state names
    /// (<c>"0"</c>, <c>"1"</c>, ...).
    /// </summary>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> with simplified state names, preserving all transitions,
    /// markings, and the complete event alphabet. Does not mutate this instance.
    /// </returns>
    /// <remarks>
    /// Delegates to <see cref="SimplifyStatesName(out Dictionary{AbstractState, AbstractState})"/> and discards the
    /// state correspondence map.
    /// </remarks>
    public DFA SimplifyStatesName() => SimplifyStatesName(out _);

    /// <summary>
    /// Returns a new single-component automaton isomorphic to this one with compact sequential state names and
    /// outputs the mapping from original states to renamed states.
    /// </summary>
    /// <param name="map">
    /// When this method returns, contains a <see cref="Dictionary{TKey, TValue}"/> mapping each original state of the
    /// flattened automaton to its newly created <see cref="State"/>, or an empty dictionary if this automaton is
    /// empty.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> preserving all transitions, state markings, and the complete
    /// event alphabet (including events that label no transitions), or a clone of this instance if
    /// <see cref="Size"/> is 0.
    /// </returns>
    /// <remarks>
    /// Does not mutate this instance. Clones this automaton, flattens the clone into a single component, and assigns
    /// each state index <c>i</c> a new <see cref="State"/> named in base 10 when <c>Size &lt;= 1000</c> or lowercase
    /// hexadecimal (base 16) when <c>Size &gt; 1000</c>, preserving each state's <see cref="AbstractState.Marking"/>.
    /// Worst-case time complexity is O(|Q| * |Sigma| * n) for cloning and flattening plus O(|Q|) for renaming, and
    /// space complexity is O(|Q| + |delta|) (or O(|Q| * |Sigma|) when disk storage is enabled), where n is the number
    /// of components.
    /// </remarks>
    public DFA SimplifyStatesName(out Dictionary<AbstractState, AbstractState> map)
    {
        if (IsEmpty())
        {
            map = new Dictionary<AbstractState, AbstractState>();
            return Clone();
        }

        // Work on a flattened copy (single component, only valid states) instead of rebuilding the automaton from
        // its transitions: that keeps the complete alphabet (events that label no transition still belong to the
        // alphabet and matter for later compositions) and never mutates this instance.
        var G = Clone();
        G.Simplify();

        var oldStates = G._statesList[0];
        var radix = oldStates.Length > 1000 ? 16 : 10;
        var newStates = new AbstractState[oldStates.Length];
        map = new Dictionary<AbstractState, AbstractState>(oldStates.Length);
        for (var i = 0; i < oldStates.Length; ++i)
        {
            newStates[i] = new State(Convert.ToString(i, radix), oldStates[i].Marking);
            map[oldStates[i]] = newStates[i];
        }

        G._statesList[0] = newStates; // replace the array: the old one may be shared with this instance
        return G;
    }

    /// <summary>
    /// Returns the display name of this automaton.
    /// </summary>
    /// <returns>The value of <see cref="Name"/>, which may be <c>null</c>.</returns>
    public override string ToString() => Name;
}
