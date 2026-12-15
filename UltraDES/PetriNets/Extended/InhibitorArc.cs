#nullable enable
using System;

namespace UltraDES.PetriNets;

/// <summary>
/// Represents an inhibitor arc connecting a <see cref="PetriNets.Place"/> to a <see cref="PetriNets.Transition"/>
/// in an <see cref="ExtendedPetriNet"/>.
/// </summary>
/// <remarks>
/// <para>
/// An inhibitor arc <c>(p, t, k)</c> with threshold <c>k &gt;= 1</c> enables transition <c>t</c> only when the
/// token count in place <c>p</c> is strictly less than <c>k</c>, i.e. <c>M(p) &lt; k</c> (for the standard unit
/// threshold <c>k = 1</c>, this tests whether <c>p</c> is empty: <c>M(p) == 0</c>). Firing <c>t</c> does not
/// consume tokens along an inhibitor arc.
/// </para>
/// <para>
/// Adding inhibitor arcs increases the computational power of Petri nets to Turing-completeness; see T. Agerwala,
/// "Complete model for representing the coordination of asynchronous processes", Hopkins Computer Research Report
/// No. 32, Johns Hopkins University, 1974, and T. Murata, "Petri nets: Properties, analysis and applications",
/// <em>Proceedings of the IEEE</em>, 77(4):541–580, 1989, doi:10.1109/5.24143.
/// </para>
/// </remarks>
public sealed record InhibitorArc
{
    private readonly Place _place = null!;
    private readonly Transition _transition = null!;
    private readonly uint _threshold;

    /// <summary>
    /// Initializes a new <see cref="InhibitorArc"/> from <paramref name="place"/> to <paramref name="transition"/>
    /// with the specified enabling threshold.
    /// </summary>
    /// <param name="place">The inhibiting place. Must not be <c>null</c>.</param>
    /// <param name="transition">The inhibited transition. Must not be <c>null</c>.</param>
    /// <param name="threshold">
    /// The token threshold <c>k &gt;= 1</c>. The transition is enabled with respect to this arc only when
    /// <c>M(place) &lt; threshold</c>. Defaults to <c>1</c> (zero-test).
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="place"/> or <paramref name="transition"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="threshold"/> is <c>0</c>.
    /// </exception>
    public InhibitorArc(Place place, Transition transition, uint threshold = 1u)
    {
        Place = place;
        Transition = transition;
        Threshold = threshold;
    }

    /// <summary>
    /// Gets the inhibiting place <c>p</c>.
    /// </summary>
    /// <value>A non-<c>null</c> <see cref="PetriNets.Place"/> whose token count is tested.</value>
    /// <exception cref="ArgumentNullException">Thrown if initialized with <c>null</c>.</exception>
    public Place Place
    {
        get => _place;
        init => _place = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets the inhibited transition <c>t</c>.
    /// </summary>
    /// <value>A non-<c>null</c> <see cref="PetriNets.Transition"/> gated by this inhibitor arc.</value>
    /// <exception cref="ArgumentNullException">Thrown if initialized with <c>null</c>.</exception>
    public Transition Transition
    {
        get => _transition;
        init => _transition = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets the enabling threshold <c>k &gt;= 1</c>.
    /// </summary>
    /// <value>
    /// A positive integer such that <see cref="Transition"/> is inhibited whenever
    /// <c>M(Place) &gt;= Threshold</c>.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if initialized with <c>0</c>.</exception>
    public uint Threshold
    {
        get => _threshold;
        init
        {
            if (value == 0u)
                throw new ArgumentOutOfRangeException(nameof(value), "Inhibitor arc threshold must be at least 1.");
            _threshold = value;
        }
    }

    /// <summary>
    /// Deconstructs this inhibitor arc into its place, transition, and threshold components.
    /// </summary>
    /// <param name="place">Receives <see cref="Place"/>.</param>
    /// <param name="transition">Receives <see cref="Transition"/>.</param>
    /// <param name="threshold">Receives <see cref="Threshold"/>.</param>
    public void Deconstruct(out Place place, out Transition transition, out uint threshold)
    {
        place = Place;
        transition = Transition;
        threshold = Threshold;
    }
}
