using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UltraDES.Timed;

/// <summary>
/// An activity transition graph (ATG) with time bounds: the untimed model <c>G_act</c> of a timed discrete-event system
/// (TDES) together with a lower and an upper time bound, in ticks, for each activity event.
/// </summary>
/// <remarks>
/// <para>
/// Model of Brandin and Wonham, "Supervisory control of timed discrete-event systems", IEEE Transactions on Automatic
/// Control 39(2), 1994, pp. 329-342, doi:10.1109/9.272327. Each event <c>sigma</c> has bounds
/// <c>0 &lt;= l_sigma &lt;= u_sigma</c>: it can occur only after it has been continuously enabled for <c>l_sigma</c> ticks
/// and, if <c>u_sigma</c> is finite (a <i>prospective</i> event), it must occur (or be disabled by another event) before
/// <c>u_sigma</c> ticks; with <c>u_sigma = infinity</c> (a <i>remote</i> event, <c>null</c> here) there is no deadline.
/// </para>
/// <para>
/// <see cref="ToTimedTransitionGraph"/> builds the timed transition graph (TTG), an ordinary automaton over
/// <c>Sigma_act + {tick}</c> whose states are (activity, timer values). TDES are composed with the ordinary synchronous
/// product of their TTGs (<see cref="DeterministicFiniteAutomaton.ParallelCompositionWith(DeterministicFiniteAutomaton, bool)"/>),
/// since all of them share <c>tick</c>, and supervised with <see cref="TdesSupervisoryControl"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var alpha = new Event("alpha", Controllability.Controllable);
/// var beta = new Event("beta", Controllability.Uncontrollable);
/// var atg = new ActivityTransitionGraph("G", new[] { "0" }, "0", new[] { "0" })
///     .AddTransition("0", alpha, "0", lower: 1, upper: 1)
///     .AddTransition("0", beta, "0", lower: 2, upper: 3);
/// DeterministicFiniteAutomaton ttg = atg.ToTimedTransitionGraph(); // 8 states
/// </code>
/// </example>
public sealed partial class ActivityTransitionGraph
{
    private readonly List<string> _activities;
    private readonly Dictionary<string, int> _index;
    private readonly HashSet<string> _marked;
    private readonly List<(string Source, AbstractEvent Event, string Target)> _transitions = new List<(string, AbstractEvent, string)>();
    private readonly List<AbstractEvent> _events = new List<AbstractEvent>();
    private readonly Dictionary<AbstractEvent, int> _eventIndex = new();
    private readonly HashSet<(string Source, AbstractEvent Event)> _defined = new();
    private readonly Dictionary<AbstractEvent, (int Lower, int? Upper)> _bounds = new Dictionary<AbstractEvent, (int, int?)>();

    /// <summary>Creates an ATG with the given activities and no transitions.</summary>
    /// <param name="name">Name of the graph (used as the TTG name).</param>
    /// <param name="activities">Distinct, non-empty activity names.</param>
    /// <param name="initialActivity">The initial activity <c>a0</c>.</param>
    /// <param name="markedActivities">The marked activities <c>A_m</c>.</param>
    public ActivityTransitionGraph(string name, IEnumerable<string> activities, string initialActivity, IEnumerable<string> markedActivities)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A graph needs a name.", nameof(name));
        Name = name;
        _activities = new List<string>();
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var a in activities ?? throw new ArgumentNullException(nameof(activities)))
        {
            if (string.IsNullOrEmpty(a) || _index.ContainsKey(a)) throw new ArgumentException($"Invalid or duplicate activity '{a}'.", nameof(activities));
            _index[a] = _activities.Count;
            _activities.Add(a);
        }
        if (_activities.Count == 0) throw new ArgumentException("A graph needs at least one activity.", nameof(activities));
        if (initialActivity == null || !_index.ContainsKey(initialActivity))
            throw new ArgumentException($"Unknown initial activity '{initialActivity}'.", nameof(initialActivity));
        InitialActivity = initialActivity;
        _marked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in markedActivities ?? throw new ArgumentNullException(nameof(markedActivities)))
        {
            if (m == null || !_index.ContainsKey(m)) throw new ArgumentException($"Unknown marked activity '{m}'.", nameof(markedActivities));
            _marked.Add(m);
        }
    }

    /// <summary>Gets the name of the graph.</summary>
    public string Name { get; }

    /// <summary>Gets the activities of the graph, in the order in which they were declared.</summary>
    public IReadOnlyList<string> Activities => _activities;

    /// <summary>Gets the initial activity <c>a0</c>.</summary>
    public string InitialActivity { get; }

    /// <summary>Gets the marked activities <c>A_m</c>.</summary>
    public IReadOnlyCollection<string> MarkedActivities => _marked;

    /// <summary>Gets the activity transitions as (source activity, event, target activity) triples, in insertion order.</summary>
    public IReadOnlyList<(string Source, AbstractEvent Event, string Target)> Transitions => _transitions;

    /// <summary>Gets the activity events in order of first use.</summary>
    public IReadOnlyList<AbstractEvent> Events => _events;

    /// <summary>
    /// Adds the activity transition <c>source --e--&gt; target</c>; the graph must stay deterministic.
    /// </summary>
    /// <param name="source">The source activity.</param>
    /// <param name="e">The event (not <c>tick</c>).</param>
    /// <param name="target">The target activity.</param>
    /// <returns>This graph, for chaining.</returns>
    /// <remarks>The event also needs time bounds (<see cref="SetTimeBounds"/>) before the TTG is built.</remarks>
    public ActivityTransitionGraph AddTransition(string source, AbstractEvent e, string target)
    {
        ValidateTransition(source, e, target);
        InsertTransition(source, e, target);
        return this;
    }

    private void ValidateTransition(string source, AbstractEvent e, string target)
    {
        if (source == null || !_index.ContainsKey(source)) throw new ArgumentException($"Unknown activity '{source}'.", nameof(source));
        if (target == null || !_index.ContainsKey(target)) throw new ArgumentException($"Unknown activity '{target}'.", nameof(target));
        if (e == null) throw new ArgumentNullException(nameof(e));
        if (_defined.Contains((source, e)))
            throw new ArgumentException($"Activity '{source}' already has a transition with '{e}'; ATGs are deterministic.", nameof(e));
    }

    private void InsertTransition(string source, AbstractEvent e, string target)
    {
        _defined.Add((source, e));
        _transitions.Add((source, e, target));
        if (_eventIndex.TryAdd(e, _events.Count)) _events.Add(e);
    }

    /// <summary>
    /// Adds the activity transition <c>source --e--&gt; target</c> and sets the time bounds of <paramref name="e"/>.
    /// </summary>
    /// <param name="source">The source activity.</param>
    /// <param name="e">The event.</param>
    /// <param name="target">The target activity.</param>
    /// <param name="lower">The lower time bound <c>l_e</c> in ticks.</param>
    /// <param name="upper">The upper time bound <c>u_e</c>, or <c>null</c> for infinity (remote event).</param>
    /// <returns>This graph, for chaining.</returns>
    public ActivityTransitionGraph AddTransition(string source, AbstractEvent e, string target, int lower, int? upper)
    {
        ValidateTransition(source, e, target);
        SetTimeBounds(e, lower, upper);
        InsertTransition(source, e, target);
        return this;
    }

    /// <summary>
    /// Sets the time bounds <c>(l_e, u_e)</c> of an event (Brandin and Wonham, IEEE TAC 1994, doi:10.1109/9.272327).
    /// </summary>
    /// <param name="e">The event.</param>
    /// <param name="lower">The lower bound, at least 0.</param>
    /// <param name="upper">The upper bound, at least <paramref name="lower"/>, or <c>null</c> for infinity.</param>
    /// <returns>This graph, for chaining.</returns>
    public ActivityTransitionGraph SetTimeBounds(AbstractEvent e, int lower, int? upper)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        if (lower < 0) throw new ArgumentOutOfRangeException(nameof(lower), lower, "Time bounds must be non-negative.");
        if (upper.HasValue && upper.Value < lower) throw new ArgumentOutOfRangeException(nameof(upper), upper, "The upper bound must be at least the lower bound.");
        if (_bounds.TryGetValue(e, out var old) && old != (lower, upper))
            throw new ArgumentException($"Event '{e}' already has bounds ({old.Lower}, {old.Upper?.ToString() ?? "inf"}).", nameof(e));
        _bounds[e] = (lower, upper);
        return this;
    }

    /// <summary>Gets the time bounds of an event.</summary>
    /// <param name="e">An event with bounds.</param>
    /// <returns>The lower bound and the upper bound (<c>null</c> for infinity).</returns>
    public (int Lower, int? Upper) GetTimeBounds(AbstractEvent e) =>
        _bounds.TryGetValue(e, out var b) ? b : throw new KeyNotFoundException($"Event '{e}' has no time bounds.");

    /// <summary>
    /// Builds the timed transition graph (TTG) of Brandin and Wonham (IEEE TAC 1994, doi:10.1109/9.272327).
    /// </summary>
    /// <param name="tick">The tick event; <c>null</c> for <see cref="TdesSupervisoryControl.DefaultTick"/>.</param>
    /// <param name="maxStates">Maximum number of TTG states.</param>
    /// <returns>
    /// The reachable TTG. States are named <c>activity[e1=t1,e2=t2,...]</c> with the timer of every activity event; marked
    /// states are those of marked activities.
    /// </returns>
    /// <exception cref="InvalidOperationException">An event has no time bounds, an event is the tick, or the limit is exceeded.</exception>
    /// <remarks>
    /// <para>
    /// Every event <c>sigma</c> has a timer with default value <c>u_sigma</c> (prospective) or <c>l_sigma</c> (remote),
    /// and the initial state is <c>(a0, defaults)</c>. In a state <c>(a, t)</c>:
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>tick</c> is defined unless some prospective event enabled at <c>a</c> has <c>t_sigma = 0</c>
    /// (a deadline preempts time). It decrements the timer of every enabled event (remote timers stop at 0) and keeps
    /// the default for disabled ones.</description></item>
    /// <item><description>An activity event <c>sigma</c> enabled at <c>a</c> is eligible when
    /// <c>t_sigma &lt;= u_sigma - l_sigma</c> (prospective) or <c>t_sigma = 0</c> (remote). It moves to
    /// <c>a' = delta_act(a, sigma)</c>, resets its own timer, keeps the timer of every other event enabled at both
    /// <c>a</c> and <c>a'</c>, and resets the rest.</description></item>
    /// </list>
    /// </remarks>
    public DeterministicFiniteAutomaton ToTimedTransitionGraph(AbstractEvent tick = null, int maxStates = 1_000_000)
    {
        tick ??= TdesSupervisoryControl.DefaultTick;
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates));
        var events = _events.ToArray();
        foreach (var e in events)
        {
            if (e.Equals(tick)) throw new InvalidOperationException("The tick event cannot be an activity event.");
            if (!_bounds.ContainsKey(e)) throw new InvalidOperationException($"Event '{e}' has no time bounds.");
        }

        var n = events.Length;
        var lower = events.Select(e => _bounds[e].Lower).ToArray();
        var upper = events.Select(e => _bounds[e].Upper).ToArray();
        var prospective = upper.Select(u => u.HasValue).ToArray();
        var defaults = Enumerable.Range(0, n).Select(i => prospective[i] ? upper[i].Value : lower[i]).ToArray();

        // delta[activity][event] = target activity or -1.
        var delta = new int[_activities.Count][];
        for (var a = 0; a < _activities.Count; a++) delta[a] = Enumerable.Repeat(-1, n).ToArray();
        foreach (var (s, e, t) in _transitions) delta[_index[s]][_eventIndex[e]] = _index[t];

        var states = new Dictionary<int[], State>[_activities.Count];
        var stateCount = 0;
        var queue = new Queue<(int Activity, int[] Timers, State State)>();
        var transitions = new List<Transition>();

        State Get(int a, int[] timers)
        {
            var byTimer = states[a] ??= new Dictionary<int[], State>(Cif.CifExplicit.IntArrayEqualityComparer.Instance);
            if (!byTimer.TryGetValue(timers, out var st))
            {
                if (stateCount >= maxStates) throw new InvalidOperationException($"The TTG exceeds maxStates ({maxStates}).");
                // Only interned vectors escape the reusable successor buffer.
                var snapshot = (int[])timers.Clone();
                st = new State(StateName(a, events, snapshot), _marked.Contains(_activities[a]) ? Marking.Marked : Marking.Unmarked);
                byTimer.Add(snapshot, st);
                stateCount++;
                queue.Enqueue((a, snapshot, st));
            }
            return st;
        }

        var init = Get(_index[InitialActivity], defaults);
        var next = new int[n];
        while (queue.Count > 0)
        {
            var (a, t, st) = queue.Dequeue();

            // tick
            var tickAllowed = true;
            for (var i = 0; i < n; i++)
                if (delta[a][i] >= 0 && prospective[i] && t[i] == 0) { tickAllowed = false; break; }
            if (tickAllowed)
            {
                for (var i = 0; i < n; i++)
                    next[i] = delta[a][i] < 0 ? defaults[i] : Math.Max(t[i] - 1, 0);
                transitions.Add(new Transition(st, tick, Get(a, next)));
            }

            // activity events
            for (var i = 0; i < n; i++)
            {
                var target = delta[a][i];
                if (target < 0) continue;
                var eligible = prospective[i] ? t[i] <= upper[i].Value - lower[i] : t[i] == 0;
                if (!eligible) continue;
                for (var j = 0; j < n; j++)
                    next[j] = j != i && delta[a][j] >= 0 && delta[target][j] >= 0 ? t[j] : defaults[j];
                transitions.Add(new Transition(st, events[i], Get(target, next)));
            }
        }

        return DeterministicFiniteAutomaton.FromTransitionList(transitions, init, Name, events.Append(tick));
    }

    private string StateName(int activity, AbstractEvent[] events, int[] timers)
    {
        if (events.Length == 0) return _activities[activity];
        var sb = new StringBuilder(_activities[activity]).Append('[');
        for (var i = 0; i < events.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(events[i]).Append('=').Append(timers[i].ToString(CultureInfo.InvariantCulture));
        }
        return sb.Append(']').ToString();
    }
}
