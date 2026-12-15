#nullable enable
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.Systems;

/// <summary>
/// Convenience abstract base class for implementing <see cref="IDeterministicTransitionSystem{TState, TLabel}"/>.
/// Derives <see cref="InitialStates"/> from <see cref="InitialState"/> (guarded by <see cref="HasInitialState"/>)
/// and <see cref="Successors(TState, TLabel)"/> from <see cref="TryStep(TState, TLabel, out TState)"/>.
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The transition label type.</typeparam>
/// <remarks>
/// Intended for new deterministic transition-system types (such as wrappers and domain adapters). Existing
/// UltraDES model classes (<see cref="DeterministicFiniteAutomaton"/>, <see cref="PetriNets.PetriNet"/>)
/// implement the interfaces directly to preserve binary and source compatibility.
/// </remarks>
public abstract class DeterministicTransitionSystemBase<TState, TLabel> : IDeterministicTransitionSystem<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public abstract TState InitialState { get; }

    /// <summary>
    /// Gets a value indicating whether this system has an initial state.
    /// Override and return <see langword="false"/> for empty systems so that <see cref="InitialStates"/> yields an
    /// empty sequence without invoking <see cref="InitialState"/>.
    /// </summary>
    protected virtual bool HasInitialState => true;

    /// <inheritdoc />
    public virtual IEnumerable<TState> InitialStates
    {
        get
        {
            if (HasInitialState)
                yield return InitialState;
        }
    }

    /// <inheritdoc />
    public abstract IEnumerable<TLabel> Alphabet { get; }

    /// <inheritdoc />
    public abstract IEnumerable<TLabel> Enabled(TState state);

    /// <inheritdoc />
    public abstract bool TryStep(TState state, TLabel label, [MaybeNullWhen(false)] out TState next);

    /// <inheritdoc />
    public IEnumerable<TState> Successors(TState state, TLabel label)
    {
        if (TryStep(state, label, out var next))
            yield return next;
    }

    /// <inheritdoc />
    public abstract bool IsMarked(TState state);

    /// <summary>Returns <see cref="Name"/>.</summary>
    /// <returns>The name of this transition system.</returns>
    public override string ToString() => Name;
}
