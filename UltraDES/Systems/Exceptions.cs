#nullable enable
using System;

namespace UltraDES.Systems;

/// <summary>
/// The exception thrown by strict sequence execution (the <c>&gt;&gt;</c> operator, <c>Step</c> and
/// <c>Execute</c>) when a label is not defined at the current state.
/// </summary>
/// <remarks>
/// Derives from <see cref="InvalidOperationException"/>, the type UltraDES already throws for misuse such as
/// firing a disabled Petri net transition, so existing <c>catch</c> blocks keep working.
/// </remarks>
public class UndefinedTransitionException : InvalidOperationException
{
    /// <summary>Initializes a new instance for the given state and label.</summary>
    /// <param name="state">The state at which the label was applied (boxed); may be <see langword="null"/>.</param>
    /// <param name="label">The undefined label (boxed); may be <see langword="null"/>.</param>
    public UndefinedTransitionException(object? state, object? label)
        : base($"Label '{label}' is not defined at state '{state}'.")
    {
        State = state;
        Label = label;
    }

    /// <summary>Initializes a new instance with a custom message.</summary>
    /// <param name="state">The state at which the label was applied.</param>
    /// <param name="label">The undefined label.</param>
    /// <param name="message">The error message.</param>
    public UndefinedTransitionException(object? state, object? label, string message) : base(message)
    {
        State = state;
        Label = label;
    }

    /// <summary>Gets the state at which the undefined label was applied.</summary>
    public object? State { get; }

    /// <summary>Gets the label that was not defined.</summary>
    public object? Label { get; }
}

/// <summary>
/// The exception thrown when an explicit state-space exploration (reachability graph, conversion to an automaton)
/// exceeds its configured limit, which also signals a possibly infinite (for example unbounded) state space.
/// </summary>
public class StateSpaceLimitExceededException : InvalidOperationException
{
    /// <summary>Initializes a new instance.</summary>
    /// <param name="limit">The limit that was exceeded.</param>
    public StateSpaceLimitExceededException(long limit)
        : base($"The state space exceeds the limit of {limit} states.")
    {
        Limit = limit;
    }

    /// <summary>Gets the limit that was exceeded.</summary>
    public long Limit { get; }
}
