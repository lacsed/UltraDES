#nullable enable
using System;

namespace UltraDES.PetriNets;

/// <summary>
/// Represents a reset arc connecting a <see cref="PetriNets.Transition"/> to a <see cref="PetriNets.Place"/>
/// in an <see cref="ExtendedPetriNet"/>.
/// </summary>
/// <remarks>
/// <para>
/// A reset arc <c>(t, p)</c> imposes no enabling precondition of its own; when transition <c>t</c> fires, all
/// tokens in place <c>p</c> are removed (<c>M'(p) = 0</c>) after the ordinary input/output arc updates of
/// <c>t</c> have been applied.
/// </para>
/// <para>
/// Reset nets retain decidability of coverability and place boundedness, whereas reachability and termination
/// become undecidable in general; see C. Dufourd, A. Finkel, and Ph. Schnoebelen, "Reset nets between decidability
/// and undecidability", <em>Proceedings of ICALP 1998</em>, LNCS 1443, pp. 103–115, Springer, 1998,
/// doi:10.1007/BFb0055044.
/// </para>
/// </remarks>
public sealed record ResetArc
{
    private readonly Transition _transition = null!;
    private readonly Place _place = null!;

    /// <summary>
    /// Initializes a new <see cref="ResetArc"/> from <paramref name="transition"/> to <paramref name="place"/>.
    /// </summary>
    /// <param name="transition">The transition whose firing empties <paramref name="place"/>. Must not be <c>null</c>.</param>
    /// <param name="place">The place emptied when <paramref name="transition"/> fires. Must not be <c>null</c>.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="transition"/> or <paramref name="place"/> is <c>null</c>.
    /// </exception>
    public ResetArc(Transition transition, Place place)
    {
        Transition = transition;
        Place = place;
    }

    /// <summary>
    /// Gets the transition whose firing triggers the reset.
    /// </summary>
    /// <value>A non-<c>null</c> <see cref="PetriNets.Transition"/>.</value>
    /// <exception cref="ArgumentNullException">Thrown if initialized with <c>null</c>.</exception>
    public Transition Transition
    {
        get => _transition;
        init => _transition = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets the place emptied when <see cref="Transition"/> fires.
    /// </summary>
    /// <value>A non-<c>null</c> <see cref="PetriNets.Place"/>.</value>
    /// <exception cref="ArgumentNullException">Thrown if initialized with <c>null</c>.</exception>
    public Place Place
    {
        get => _place;
        init => _place = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Deconstructs this reset arc into its transition and place components.
    /// </summary>
    /// <param name="transition">Receives <see cref="Transition"/>.</param>
    /// <param name="place">Receives <see cref="Place"/>.</param>
    public void Deconstruct(out Transition transition, out Place place)
    {
        transition = Transition;
        place = Place;
    }
}
