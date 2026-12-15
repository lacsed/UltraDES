#nullable enable
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.Systems;

/// <summary>
/// A labelled transition relation: a set of states <c>X</c>, an alphabet of labels <c>Σ</c> and a relation
/// <c>δ ⊆ X × Σ × X</c>, without any designated initial or marked states.
/// </summary>
/// <typeparam name="TState">The state type (an automaton state, a Petri net marking, an EFA configuration, ...).</typeparam>
/// <typeparam name="TLabel">The label type (an event, a Petri net transition, ...).</typeparam>
/// <remarks>
/// <para>
/// This is the smallest common view of every discrete-event model in UltraDES. It is implemented directly by
/// <see cref="DeterministicFiniteAutomaton"/>, <see cref="NondeterministicFiniteAutomaton"/> and
/// <see cref="PetriNets.PetriNet"/> (whose state is a <see cref="PetriNets.Marking"/> and whose labels are its
/// <see cref="PetriNets.Transition"/>s), so generic algorithms in <see cref="TransitionSystemAlgorithms"/> are
/// written once for all of them.
/// </para>
/// <para>
/// Reference: C. G. Cassandras and S. Lafortune, <i>Introduction to Discrete Event Systems</i>, 2nd ed.,
/// Springer, 2008, §2.2 (automata as transition structures) and §4.2 (Petri nets); R. M. Keller, "Formal
/// verification of parallel programs", Communications of the ACM 19(7), 371-384, 1976 (labelled transition
/// systems).
/// </para>
/// </remarks>
public interface ITransitionRelation<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    /// <summary>Gets the alphabet <c>Σ</c>: every label that may appear on a transition.</summary>
    IEnumerable<TLabel> Alphabet { get; }

    /// <summary>
    /// Returns the active label set <c>Γ(x) = { σ ∈ Σ : δ(x, σ) ≠ ∅ }</c> of <paramref name="state"/>, i.e. the
    /// events defined at an automaton state or the transitions enabled at a Petri net marking.
    /// </summary>
    /// <param name="state">The state to inspect.</param>
    /// <returns>The labels with at least one successor, each listed once.</returns>
    IEnumerable<TLabel> Enabled(TState state);

    /// <summary>Returns the successors <c>δ(x, σ)</c> of <paramref name="state"/> under <paramref name="label"/>.</summary>
    /// <param name="state">The source state.</param>
    /// <param name="label">The label to apply.</param>
    /// <returns>The successor states; empty when the label is undefined (not enabled) at the state.</returns>
    IEnumerable<TState> Successors(TState state, TLabel label);
}

/// <summary>
/// A deterministic labelled transition relation: every label has at most one successor, so a step is a partial
/// function <c>δ : X × Σ → X</c>.
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The label type.</typeparam>
/// <remarks>
/// Deterministic automata (Cassandras and Lafortune 2008, Def. 2.1) and Petri nets fired by transition (the
/// firing rule <c>M' = M + C·e_t</c>, T. Murata, "Petri nets: Properties, analysis and applications", Proc.
/// IEEE 77(4), 541-580, 1989) are deterministic in this sense.
/// </remarks>
public interface IDeterministicTransitionRelation<TState, TLabel> : ITransitionRelation<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    /// <summary>Applies <paramref name="label"/> to <paramref name="state"/> when it is defined.</summary>
    /// <param name="state">The source state.</param>
    /// <param name="label">The label to apply.</param>
    /// <param name="next">The successor when the method returns <see langword="true"/>; otherwise the default value.</param>
    /// <returns><see langword="true"/> when <c>δ(state, label)</c> is defined.</returns>
    bool TryStep(TState state, TLabel label, [MaybeNullWhen(false)] out TState next);
}

/// <summary>
/// A labelled transition system <c>G = (X, Σ, δ, X0, Xm)</c>: a transition relation with initial and marked
/// (final, accepting) states and a name.
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The label type.</typeparam>
/// <remarks>
/// The generated language is the set of label strings that can be executed from <c>X0</c>, and the marked
/// language the subset of those ending in <c>Xm</c> (Cassandras and Lafortune 2008, §2.2.2). The state space
/// may be infinite (for example an unbounded Petri net or an EFA with many valuations); see
/// <see cref="IFiniteTransitionSystem{TState, TLabel}"/> for an enumerable one.
/// </remarks>
public interface ILabelledTransitionSystem<TState, TLabel> : ITransitionRelation<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    /// <summary>Gets the name of the system.</summary>
    string Name { get; }

    /// <summary>Gets the initial states <c>X0</c> (exactly one for deterministic systems; empty for an empty automaton).</summary>
    IEnumerable<TState> InitialStates { get; }

    /// <summary>Returns whether <paramref name="state"/> belongs to the marked set <c>Xm</c>.</summary>
    /// <param name="state">The state to test.</param>
    /// <returns><see langword="true"/> when the state is marked (final, accepting).</returns>
    bool IsMarked(TState state);
}

/// <summary>A deterministic labelled transition system with a single initial state.</summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The label type.</typeparam>
/// <remarks>Cassandras and Lafortune 2008, Def. 2.1 (deterministic automaton).</remarks>
public interface IDeterministicTransitionSystem<TState, TLabel>
    : ILabelledTransitionSystem<TState, TLabel>, IDeterministicTransitionRelation<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    /// <summary>Gets the initial state <c>x0</c>.</summary>
    /// <exception cref="System.InvalidOperationException">Thrown when the system has no initial state (an empty automaton).</exception>
    TState InitialState { get; }
}

/// <summary>A labelled transition system whose state set and transition relation are finite and enumerable.</summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <typeparam name="TLabel">The label type.</typeparam>
public interface IFiniteTransitionSystem<TState, TLabel> : ILabelledTransitionSystem<TState, TLabel>
    where TState : notnull
    where TLabel : notnull
{
    /// <summary>Gets every state of the system.</summary>
    IEnumerable<TState> States { get; }

    /// <summary>Gets every transition <c>(x, σ, x')</c> of the system.</summary>
    IEnumerable<(TState Source, TLabel Label, TState Target)> Edges { get; }
}

/// <summary>
/// A discrete-event system: a labelled transition system whose labels are UltraDES events, so every label carries
/// its controllability (and, through <see cref="Epsilon"/>, observability).
/// </summary>
/// <typeparam name="TState">The state type.</typeparam>
/// <remarks>
/// This is the view used by supervisory control: P. J. Ramadge and W. M. Wonham, "The control of discrete event
/// systems", Proc. IEEE 77(1), 81-98, 1989. Implemented by <see cref="DeterministicFiniteAutomaton"/>,
/// <see cref="NondeterministicFiniteAutomaton"/>, labelled Petri nets and EFA runs.
/// </remarks>
public interface IDiscreteEventSystem<TState> : ILabelledTransitionSystem<TState, AbstractEvent>
    where TState : notnull
{
}
