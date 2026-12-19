#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

partial class PetriNet : IDeterministicTransitionRelation<Marking, Transition>
{
    /// <summary>
    /// Determines whether transition <paramref name="t"/> belongs to this Petri net and is enabled at marking
    /// <paramref name="m"/>.
    /// </summary>
    /// <param name="m">The marking to test. Must not be <see langword="null"/>.</param>
    /// <param name="t">The transition to test. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="t"/> is in <see cref="Transitions"/> and every input place
    /// <c>p ∈ •t</c> holds at least <c>Weight(p, t)</c> tokens (or <c>ω</c>); otherwise, <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/> or <paramref name="t"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// Implements the standard P/T-net enabling rule (T. Murata, "Petri nets: Properties, analysis and applications",
    /// Proc. IEEE 77(4), 541-580, 1989, §II).
    /// </remarks>
    public bool IsEnabled(Marking m, Transition t)
    {
        if (m is null) throw new ArgumentNullException(nameof(m));
        if (t is null) throw new ArgumentNullException(nameof(t));
        if (!_transitions.Contains(t)) return false;

        if (_inputs.TryGetValue(t, out var inputs))
            foreach (var (node, weight) in inputs)
                if (m[(Place)node] < weight) return false; // Omega is never insufficient.

        return true;
    }

    /// <summary>
    /// Attempts to fire transition <paramref name="t"/> from marking <paramref name="m"/> without throwing when
    /// <paramref name="t"/> is disabled or does not belong to this net.
    /// </summary>
    /// <param name="m">The source marking. Must not be <see langword="null"/>.</param>
    /// <param name="t">The transition to fire. Must not be <see langword="null"/>.</param>
    /// <param name="next">
    /// When this method returns <see langword="true"/>, the marking reached after firing <paramref name="t"/>;
    /// otherwise, <see langword="null"/>.
    /// </param>
    /// <returns><see langword="true"/> if <paramref name="t"/> was enabled and fired; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/> or <paramref name="t"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// Does not mutate <paramref name="m"/>. Places marked with <c>ω</c> (<see langword="null"/>) are always
    /// sufficient and remain <c>ω</c>.
    /// </remarks>
    public bool TryFire(Marking m, Transition t, [MaybeNullWhen(false)] out Marking next)
    {
        if (!IsEnabled(m, t))
        {
            next = null;
            return false;
        }

        var tokens = m.CopyTokens();
        if (_inputs.TryGetValue(t, out var inputs))
            foreach (var (node, weight) in inputs)
                tokens[(Place)node] -= weight;
        if (_outputs.TryGetValue(t, out var outputs))
            foreach (var (node, weight) in outputs)
            {
                var place = (Place)node;
                tokens[place] = (tokens.TryGetValue(place, out var count) ? count : 0u) + weight;
            }
        next = new Marking(tokens);
        return true;
    }

    /// <summary>
    /// Fires a sequence of transitions in order starting from marking <paramref name="m"/>.
    /// </summary>
    /// <param name="m">The initial marking. Must not be <see langword="null"/>.</param>
    /// <param name="transitions">The ordered transitions to fire. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// The resulting <see cref="Marking"/> after firing every transition in <paramref name="transitions"/>, or
    /// <paramref name="m"/> unchanged if no transitions are supplied.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="m"/> or <paramref name="transitions"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown if any transition is not enabled at the intermediate marking when fired.
    /// </exception>
    public Marking Fire(Marking m, params Transition[] transitions)
    {
        if (m is null) throw new ArgumentNullException(nameof(m));
        if (transitions is null) throw new ArgumentNullException(nameof(transitions));
        return Fire(m, (IEnumerable<Transition>)transitions);
    }

    /// <summary>
    /// Pairs this Petri net with an initial marking <paramref name="m0"/> (and optional final markings) to form a
    /// <see cref="PetriNetSystem"/> implementing <see cref="IDeterministicTransitionSystem{TState, TLabel}"/>.
    /// </summary>
    /// <param name="m0">The initial marking <c>M0</c>. Must not be <see langword="null"/>.</param>
    /// <param name="finals">
    /// Optional set of final (marked) markings. When <see langword="null"/>, every marking is considered marked
    /// (prefix-closed language <c>L(N, M0)</c>).
    /// </param>
    /// <param name="name">Optional system name; defaults to <see cref="Name"/>.</param>
    /// <returns>A new <see cref="PetriNetSystem"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
    public PetriNetSystem WithInitialMarking(Marking m0, IEnumerable<Marking>? finals = null, string? name = null) =>
        new(this, m0, finals, name);

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> of this Petri net from initial marking
    /// <paramref name="m0"/>.
    /// </summary>
    /// <param name="m0">The starting marking. Must not be <see langword="null"/>.</param>
    /// <param name="isMarked">
    /// Optional predicate indicating whether a marking is marked. When <see langword="null"/>,
    /// <see cref="Run{TState, TLabel}.IsMarked"/> evaluates to <see langword="false"/>.
    /// </param>
    /// <returns>A run positioned at <paramref name="m0"/> with an empty trace.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
    public Run<Marking, Transition> Start(Marking m0, Func<Marking, bool>? isMarked = null) =>
        Run.From<Marking, Transition>(this, m0, isMarked);

    // Explicit interface implementations for IDeterministicTransitionRelation<Marking, Transition>.

    IEnumerable<Transition> ITransitionRelation<Marking, Transition>.Alphabet => _transitions;

    IEnumerable<Transition> ITransitionRelation<Marking, Transition>.Enabled(Marking state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return EnabledTransitions(state);
    }

    bool IDeterministicTransitionRelation<Marking, Transition>.TryStep(
        Marking state,
        Transition label,
        [MaybeNullWhen(false)] out Marking next) =>
        TryFire(state, label, out next);

    IEnumerable<Marking> ITransitionRelation<Marking, Transition>.Successors(Marking state, Transition label)
    {
        if (TryFire(state, label, out var next))
            yield return next;
    }
}
