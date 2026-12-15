#nullable enable
using System;
using UltraDES.Systems;

namespace UltraDES.Timed;

/// <summary>
/// Convenience extension methods for advancing <see cref="Run{TState, TLabel}"/> instances over timed discrete-event
/// systems (TDES) timed transition graphs (TTGs) by one or more <c>tick</c> events.
/// </summary>
/// <remarks>
/// <para>
/// A timed transition graph produced by <see cref="ActivityTransitionGraph.ToTimedTransitionGraph"/> is an ordinary
/// <see cref="DeterministicFiniteAutomaton"/> over <c>Σ_act ∪ {tick}</c>, so standard run syntax
/// (<c>ttg.Start() | a | tick</c>) works directly. This class adds <see cref="Tick"/>, <see cref="Ticks"/>, and
/// <see cref="StepTicks"/> to advance discrete time cleanly.
/// </para>
/// <para>
/// Reference: B. A. Brandin and W. M. Wonham, "Supervisory control of timed discrete-event systems", IEEE
/// Transactions on Automatic Control 39(2), 1994, pp. 329-342, doi:10.1109/9.272327.
/// </para>
/// </remarks>
public static class TimedRun
{
    /// <summary>
    /// Gets the default <c>tick</c> event (<see cref="TdesSupervisoryControl.DefaultTick"/>).
    /// </summary>
    public static AbstractEvent DefaultTick => TdesSupervisoryControl.DefaultTick;

    /// <summary>
    /// Leniently advances <paramref name="run"/> by a single <c>tick</c> event.
    /// </summary>
    /// <param name="run">The current timed automaton run.</param>
    /// <param name="tick">The tick event; defaults to <see cref="TdesSupervisoryControl.DefaultTick"/> when <see langword="null"/>.</param>
    /// <returns>The next run value (stuck if <c>tick</c> is not enabled at the current state).</returns>
    public static Run<AbstractState, AbstractEvent> Tick(
        this Run<AbstractState, AbstractEvent> run,
        AbstractEvent? tick = null) =>
        run.Then(tick ?? TdesSupervisoryControl.DefaultTick);

    /// <summary>
    /// Leniently advances <paramref name="run"/> by <paramref name="count"/> consecutive <c>tick</c> events,
    /// stopping early if the run becomes undefined (e.g., when a prospective event's upper time bound prevents
    /// another tick).
    /// </summary>
    /// <param name="run">The current timed automaton run.</param>
    /// <param name="count">The number of ticks to advance. Must be non-negative.</param>
    /// <param name="tick">The tick event; defaults to <see cref="TdesSupervisoryControl.DefaultTick"/> when <see langword="null"/>.</param>
    /// <returns>The resulting run value after <paramref name="count"/> ticks (or stuck on the first disabled tick).</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is negative.</exception>
    public static Run<AbstractState, AbstractEvent> Ticks(
        this Run<AbstractState, AbstractEvent> run,
        int count,
        AbstractEvent? tick = null)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Tick count must be non-negative.");

        var tickEvent = tick ?? TdesSupervisoryControl.DefaultTick;
        var current = run;
        for (var i = 0; i < count && current.IsDefined; i++)
            current = current.Then(tickEvent);

        return current;
    }

    /// <summary>
    /// Strictly advances <paramref name="run"/> by <paramref name="count"/> consecutive <c>tick</c> events, throwing
    /// <see cref="UndefinedTransitionException"/> if any tick is not defined.
    /// </summary>
    /// <param name="run">The current timed automaton run.</param>
    /// <param name="count">The number of ticks to advance. Must be non-negative.</param>
    /// <param name="tick">The tick event; defaults to <see cref="TdesSupervisoryControl.DefaultTick"/> when <see langword="null"/>.</param>
    /// <returns>The advanced run value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is negative.</exception>
    /// <exception cref="UndefinedTransitionException">Thrown when a tick is not defined at an intermediate state.</exception>
    public static Run<AbstractState, AbstractEvent> StepTicks(
        this Run<AbstractState, AbstractEvent> run,
        int count,
        AbstractEvent? tick = null)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Tick count must be non-negative.");

        var tickEvent = tick ?? TdesSupervisoryControl.DefaultTick;
        var current = run;
        for (var i = 0; i < count; i++)
            current = current.Step(tickEvent);

        return current;
    }
}
