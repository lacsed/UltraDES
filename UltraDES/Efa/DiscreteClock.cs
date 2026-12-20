using System;
using UltraDES.Timed;

namespace UltraDES.Efa;

/// <summary>
/// A discrete clock modelled as a bounded EFA variable that counts <c>tick</c> events, for timed models in the
/// discrete-time setting of Brandin and Wonham.
/// </summary>
/// <remarks>
/// <para>
/// In timed discrete-event systems (Brandin and Wonham, "Supervisory control of timed discrete-event systems", IEEE
/// Transactions on Automatic Control 39(2), 1994, pp. 329-342, doi:10.1109/9.272327) time advances with the global event
/// <c>tick</c> and every activity event has a lower and an upper bound in ticks. A <see cref="DiscreteClock"/> expresses
/// such bounds with an EFA variable (Sköldstam, Åkesson and Fabian, CDC 2007, doi:10.1109/CDC.2007.4434894): reset the
/// clock when an activity starts (<see cref="Reset"/>), allow its completion when <see cref="AtLeast"/> the lower bound
/// holds, and let <c>tick</c> self-loops increment it only while it is below <see cref="Max"/>, the deadline
/// (<see cref="AddTickSelfLoops"/>), so time cannot pass the deadline.
/// </para>
/// <para>
/// A flattened clocked EFA is an ordinary automaton with a <c>tick</c> event, which can be synthesized with
/// <see cref="TdesSupervisoryControl"/> (forcible events, tick preemption). Symbolic EFA synthesis treats <c>tick</c> as
/// an ordinary uncontrollable event (no forcing).
/// </para>
/// </remarks>
public sealed class DiscreteClock
{
    /// <summary>
    /// Creates a clock with domain <c>[0, max]</c> and initial value 0.
    /// </summary>
    /// <param name="name">Name of the clock variable.</param>
    /// <param name="max">The largest value (the deadline used by <see cref="AddTickSelfLoops"/>); at least 1.</param>
    public DiscreteClock(string name, int max)
    {
        if (max < 1) throw new ArgumentOutOfRangeException(nameof(max), max, "A clock needs max >= 1.");
        Variable = new EfaVariable(name, 0, max, 0);
    }

    /// <summary>Gets the shared default <c>tick</c> event (<see cref="TdesSupervisoryControl.DefaultTick"/>).</summary>
    public static Event DefaultTick => TdesSupervisoryControl.DefaultTick;

    /// <summary>Gets the clock variable.</summary>
    public EfaVariable Variable { get; }

    /// <summary>Gets the largest clock value.</summary>
    public int Max => Variable.Upper;

    /// <summary>Gets the update that resets the clock to 0.</summary>
    /// <returns>The update <c>c := 0</c>.</returns>
    public EfaUpdate Reset() => Variable.Assign(0);

    /// <summary>Gets the update performed by <c>tick</c>: <c>c := c + 1</c> (use with the guard <c>c &lt; Max</c>).</summary>
    /// <returns>The update.</returns>
    public EfaUpdate Advance() => Variable.Increment();

    /// <summary>Gets the saturating update <c>c := min(c + 1, Max)</c>, for clocks without a deadline.</summary>
    /// <returns>The update.</returns>
    public EfaUpdate AdvanceSaturating() => Variable.Assign(EfaExpression.Min(Variable + 1, Max));

    /// <summary>Gets the predicate <c>c &gt;= ticks</c> (a lower time bound has elapsed).</summary>
    /// <param name="ticks">The lower time bound, in ticks, that the clock must have reached.</param>
    /// <returns>The predicate.</returns>
    public EfaExpression AtLeast(int ticks) => Variable >= ticks;

    /// <summary>Gets the predicate <c>c &lt;= ticks</c> (an upper time bound has not passed).</summary>
    /// <param name="ticks">The upper time bound, in ticks, that the clock must not have exceeded.</param>
    /// <returns>The predicate.</returns>
    public EfaExpression AtMost(int ticks) => Variable <= ticks;

    /// <summary>
    /// Adds a <c>tick</c> self-loop with guard <c>c &lt; Max</c> and update <c>c := c + 1</c> to each given location, so
    /// that in those locations at most <see cref="Max"/> ticks can pass (Brandin and Wonham, IEEE TAC 1994,
    /// doi:10.1109/9.272327: a pending deadline preempts <c>tick</c>).
    /// </summary>
    /// <param name="automaton">The extended finite automaton that receives the <c>tick</c> self-loops.</param>
    /// <param name="tick">The <c>tick</c> event used as the label of the self-loops.</param>
    /// <param name="locations">The locations of <paramref name="automaton"/> to which a <c>tick</c> self-loop is added.</param>
    /// <returns>The automaton, for chaining.</returns>
    public ExtendedFiniteAutomaton AddTickSelfLoops(ExtendedFiniteAutomaton automaton, AbstractEvent tick, params string[] locations)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (locations == null) throw new ArgumentNullException(nameof(locations));
        foreach (var l in locations) automaton.AddTransition(l, tick, l, Variable < Max, Advance());
        return automaton;
    }

    /// <summary>
    /// Adds a <c>tick</c> self-loop with the saturating update <c>c := min(c + 1, Max)</c> and no guard to each given
    /// location (time can always pass; the clock remembers up to <see cref="Max"/> ticks).
    /// </summary>
    /// <param name="automaton">The extended finite automaton that receives the <c>tick</c> self-loops.</param>
    /// <param name="tick">The <c>tick</c> event used as the label of the self-loops.</param>
    /// <param name="locations">The locations of <paramref name="automaton"/> to which a <c>tick</c> self-loop is added.</param>
    /// <returns>The automaton, for chaining.</returns>
    public ExtendedFiniteAutomaton AddSaturatingTickSelfLoops(ExtendedFiniteAutomaton automaton, AbstractEvent tick, params string[] locations)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (locations == null) throw new ArgumentNullException(nameof(locations));
        foreach (var l in locations) automaton.AddTransition(l, tick, l, AdvanceSaturating());
        return automaton;
    }
}
