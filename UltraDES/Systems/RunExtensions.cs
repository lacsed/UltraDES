#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.Systems;

/// <summary>
/// Extension methods for starting and executing runs on generic transition-system interfaces
/// (<see cref="IDeterministicTransitionSystem{TState, TLabel}"/>,
/// <see cref="IDeterministicTransitionRelation{TState, TLabel}"/>, and
/// <see cref="ILabelledTransitionSystem{TState, TLabel}"/>).
/// </summary>
public static class RunExtensions
{
    /// <summary>
    /// Starts a <see cref="Run{TState, TLabel}"/> at <see cref="IDeterministicTransitionSystem{TState, TLabel}.InitialState"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <returns>A new run at the initial state.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="system"/> has no initial state.</exception>
    public static Run<TState, TLabel> Start<TState, TLabel>(this IDeterministicTransitionSystem<TState, TLabel> system)
        where TState : notnull
        where TLabel : notnull =>
        Run.From(system);

    /// <summary>
    /// Starts a <see cref="Run{TState, TLabel}"/> at an arbitrary <paramref name="state"/> of <paramref name="system"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <param name="state">The starting state.</param>
    /// <returns>A new run positioned at <paramref name="state"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="state"/> is <see langword="null"/>.
    /// </exception>
    public static Run<TState, TLabel> StartAt<TState, TLabel>(
        this IDeterministicTransitionSystem<TState, TLabel> system,
        TState state)
        where TState : notnull
        where TLabel : notnull =>
        Run.From(system, state);

    /// <summary>
    /// Starts a <see cref="Run{TState, TLabel}"/> over <paramref name="relation"/> at <paramref name="initialState"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="relation">The deterministic transition relation.</param>
    /// <param name="initialState">The starting state.</param>
    /// <param name="isMarked">Optional marking predicate.</param>
    /// <returns>A new run positioned at <paramref name="initialState"/>.</returns>
    public static Run<TState, TLabel> Start<TState, TLabel>(
        this IDeterministicTransitionRelation<TState, TLabel> relation,
        TState initialState,
        Func<TState, bool>? isMarked = null)
        where TState : notnull
        where TLabel : notnull =>
        Run.From(relation, initialState, isMarked);

    /// <summary>
    /// Starts a set-valued <see cref="SetRun{TState, TLabel}"/> from the initial states of <paramref name="system"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <returns>A set-valued run at the initial state estimate.</returns>
    public static SetRun<TState, TLabel> StartSet<TState, TLabel>(this ILabelledTransitionSystem<TState, TLabel> system)
        where TState : notnull
        where TLabel : notnull =>
        Run.FromSet(system);

    /// <summary>
    /// Strictly executes <paramref name="labels"/> from the initial state of <paramref name="system"/> and returns
    /// the resulting state.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <param name="labels">The sequence of labels to execute.</param>
    /// <returns>The state reached after executing all labels.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any step is not defined.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="system"/> has no initial state.</exception>
    public static TState Execute<TState, TLabel>(
        this IDeterministicTransitionSystem<TState, TLabel> system,
        IEnumerable<TLabel> labels)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (labels is null) throw new ArgumentNullException(nameof(labels));

        var current = system.InitialState;
        foreach (var label in labels)
        {
            if (label is null) throw new ArgumentNullException(nameof(labels), "Label sequence contains a null element.");
            if (!system.TryStep(current, label, out var next))
                throw new UndefinedTransitionException(current, label);
            current = next;
        }
        return current;
    }

    /// <summary>
    /// Strictly executes <paramref name="labels"/> from the initial state of <paramref name="system"/> and returns
    /// the resulting state.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <param name="labels">The labels to execute.</param>
    /// <returns>The state reached after executing all labels.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="UndefinedTransitionException">Thrown when any step is not defined.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="system"/> has no initial state.</exception>
    public static TState Execute<TState, TLabel>(
        this IDeterministicTransitionSystem<TState, TLabel> system,
        params TLabel[] labels)
        where TState : notnull
        where TLabel : notnull =>
        Execute(system, (IEnumerable<TLabel>)labels);

    /// <summary>
    /// Attempts to execute <paramref name="labels"/> from the initial state of <paramref name="system"/> without
    /// throwing on undefined transitions.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The deterministic transition system.</param>
    /// <param name="labels">The sequence of labels to execute.</param>
    /// <param name="finalState">
    /// When this method returns <see langword="true"/>, the state reached after all labels; otherwise <see langword="default"/>.
    /// </param>
    /// <returns><see langword="true"/> if the system has an initial state and every step was defined; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    public static bool TryExecute<TState, TLabel>(
        this IDeterministicTransitionSystem<TState, TLabel> system,
        IEnumerable<TLabel> labels,
        [MaybeNullWhen(false)] out TState finalState)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (labels is null) throw new ArgumentNullException(nameof(labels));

        using var initEnum = system.InitialStates.GetEnumerator();
        if (!initEnum.MoveNext())
        {
            finalState = default;
            return false;
        }

        var current = initEnum.Current;
        foreach (var label in labels)
        {
            if (label is null) throw new ArgumentNullException(nameof(labels), "Label sequence contains a null element.");
            if (!system.TryStep(current, label, out var next))
            {
                finalState = default;
                return false;
            }
            current = next;
        }

        finalState = current;
        return true;
    }
}
