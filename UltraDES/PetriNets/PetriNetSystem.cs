#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES.PetriNets;

/// <summary>
/// A marked Petri net system <c>(N, M0, F)</c>: a <see cref="PetriNet"/> paired with an initial
/// <see cref="Marking"/> and an optional set of final (marked) markings, viewed as an
/// <see cref="IDeterministicTransitionSystem{TState, TLabel}"/>.
/// </summary>
/// <remarks>
/// <para>
/// When no final marking set is supplied (<see cref="FinalMarkings"/> is <see langword="null"/>), every marking is
/// treated as marked, corresponding to the prefix-closed firing language <c>L(N, M0)</c> (Cassandras and Lafortune
/// 2008, §4.2; Murata 1989, §II). When final markings are supplied, <see cref="IsMarked(Marking)"/> tests membership
/// in <see cref="FinalMarkings"/> using <see cref="Marking"/> value equality.
/// </para>
/// <para>
/// Because a Petri net may be unbounded, <see cref="PetriNetSystem"/> does not implement
/// <see cref="IFiniteTransitionSystem{TState, TLabel}"/>; generic exploration algorithms in
/// <see cref="TransitionSystemAlgorithms"/> (such as <see cref="TransitionSystemAlgorithms.Reachable{TState, TLabel}"/>
/// and <see cref="TransitionSystemAlgorithms.ReachabilityGraph{TState, TLabel}"/>) explore its reachable markings up
/// to a configurable <c>maxStates</c> bound.
/// </para>
/// </remarks>
public sealed class PetriNetSystem : DeterministicTransitionSystemBase<Marking, Transition>
{
    private readonly HashSet<Marking>? _finalMarkingsSet;
    private readonly Marking[]? _finalMarkings;

    /// <summary>
    /// Initializes a new <see cref="PetriNetSystem"/> from a <see cref="PetriNet"/> and an initial marking.
    /// </summary>
    /// <param name="net">The underlying Petri net structure. Must not be <see langword="null"/>.</param>
    /// <param name="initialMarking">The initial marking <c>M0</c>. Must not be <see langword="null"/>.</param>
    /// <param name="finalMarkings">
    /// Optional collection of final (marked) markings. When <see langword="null"/>, every marking is considered
    /// marked (prefix-closed language <c>L(N, M0)</c>).
    /// </param>
    /// <param name="name">Optional display name; defaults to <see cref="PetriNet.Name"/>.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="net"/> or <paramref name="initialMarking"/> is <see langword="null"/>, or when
    /// <paramref name="finalMarkings"/> contains a <see langword="null"/> entry.
    /// </exception>
    public PetriNetSystem(
        PetriNet net,
        Marking initialMarking,
        IEnumerable<Marking>? finalMarkings = null,
        string? name = null)
    {
        Net = net ?? throw new ArgumentNullException(nameof(net));
        InitialState = initialMarking ?? throw new ArgumentNullException(nameof(initialMarking));
        Name = name ?? net.Name ?? string.Empty;

        if (finalMarkings is not null)
        {
            _finalMarkingsSet = new HashSet<Marking>();
            var list = new List<Marking>();
            foreach (var m in finalMarkings)
            {
                if (m is null)
                    throw new ArgumentNullException(nameof(finalMarkings), "Final markings collection contains a null element.");
                if (_finalMarkingsSet.Add(m))
                    list.Add(m);
            }
            _finalMarkings = list.ToArray();
        }
    }

    /// <summary>Gets the underlying Petri net.</summary>
    public PetriNet Net { get; }

    /// <inheritdoc />
    public override string Name { get; }

    /// <inheritdoc />
    public override Marking InitialState { get; }

    /// <summary>Gets the initial marking <c>M0</c> (alias for <see cref="InitialState"/>).</summary>
    public Marking InitialMarking => InitialState;

    /// <summary>
    /// Gets the final (marked) markings, or <see langword="null"/> if every marking is treated as marked
    /// (prefix-closed language).
    /// </summary>
    public IReadOnlyCollection<Marking>? FinalMarkings => _finalMarkings;

    /// <inheritdoc />
    public override IEnumerable<Transition> Alphabet => Net.Transitions;

    /// <inheritdoc />
    public override IEnumerable<Transition> Enabled(Marking state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return Net.EnabledTransitions(state);
    }

    /// <inheritdoc />
    public override bool TryStep(Marking state, Transition label, [MaybeNullWhen(false)] out Marking next) =>
        Net.TryFire(state, label, out next);

    /// <inheritdoc />
    public override bool IsMarked(Marking state)
    {
        if (state is null) throw new ArgumentNullException(nameof(state));
        return _finalMarkingsSet is null || _finalMarkingsSet.Contains(state);
    }

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> positioned at <see cref="InitialMarking"/>.
    /// </summary>
    /// <returns>A run positioned at <see cref="InitialMarking"/> with an empty trace.</returns>
    public Run<Marking, Transition> Start() => Run.From<Marking, Transition>(this);

    /// <summary>
    /// Starts an immutable <see cref="Run{TState, TLabel}"/> positioned at an arbitrary <paramref name="marking"/>.
    /// </summary>
    /// <param name="marking">The starting marking. Must not be <see langword="null"/>.</param>
    /// <returns>A run positioned at <paramref name="marking"/> with an empty trace.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
    public Run<Marking, Transition> StartAt(Marking marking) => Run.From<Marking, Transition>(this, marking);

    /// <summary>Starts a lenient run at <see cref="InitialMarking"/> and fires <paramref name="transition"/>.</summary>
    /// <param name="system">The Petri net system whose <see cref="InitialMarking"/> is the starting marking of the run. Must not be <see langword="null"/>.</param>
    /// <param name="transition">The transition to fire after starting the run.</param>
    /// <returns>The resulting run (stuck if <paramref name="transition"/> is not enabled).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<Marking, Transition> operator |(PetriNetSystem system, Transition transition)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Then(transition);
    }

    /// <summary>Starts a lenient run at <see cref="InitialMarking"/> and fires <paramref name="transitions"/>.</summary>
    /// <param name="system">The Petri net system whose <see cref="InitialMarking"/> is the starting marking of the run. Must not be <see langword="null"/>.</param>
    /// <param name="transitions">The sequence of transitions to fire, in order, after starting the run.</param>
    /// <returns>The resulting run (stuck at the first transition that is not enabled).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<Marking, Transition> operator |(PetriNetSystem system, IEnumerable<Transition> transitions)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Then(transitions);
    }

    /// <summary>Starts a strict run at <see cref="InitialMarking"/> and fires <paramref name="transition"/>.</summary>
    /// <param name="system">The Petri net system whose <see cref="InitialMarking"/> is the starting marking of the run. Must not be <see langword="null"/>.</param>
    /// <param name="transition">The transition to fire after starting the run.</param>
    /// <returns>The advanced run.</returns>
    /// <exception cref="UndefinedTransitionException">Thrown when <paramref name="transition"/> is not enabled at <see cref="InitialMarking"/>.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<Marking, Transition> operator >>(PetriNetSystem system, Transition transition)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Step(transition);
    }

    /// <summary>Starts a strict run at <see cref="InitialMarking"/> and fires <paramref name="transitions"/>.</summary>
    /// <param name="system">The Petri net system whose <see cref="InitialMarking"/> is the starting marking of the run. Must not be <see langword="null"/>.</param>
    /// <param name="transitions">The sequence of transitions to fire, in order, after starting the run.</param>
    /// <returns>The advanced run.</returns>
    /// <exception cref="UndefinedTransitionException">Thrown when any transition in the sequence is not enabled.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    public static Run<Marking, Transition> operator >>(PetriNetSystem system, IEnumerable<Transition> transitions)
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        return system.Start().Step(transitions);
    }
}
