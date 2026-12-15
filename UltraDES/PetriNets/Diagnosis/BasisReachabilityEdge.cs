#nullable enable
using System.Collections.Generic;

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// An arc of a <see cref="BasisReachabilityGraph"/>, labelled with an observable event, the observable
    /// transition that fires, and a minimal e-vector, as in Definition 5.1 of M. P. Cabasino, A. Giua and
    /// C. Seatzu, "Fault detection for discrete event systems using Petri nets with unobservable transitions",
    /// Automatica 46(9):1531-1539, 2010, doi:10.1016/j.automatica.2010.06.013 (labelled-net version in
    /// Cabasino, Giua, Pocci, Seatzu, Control Engineering Practice 19(9), 2011).
    /// </summary>
    /// <param name="From">The source basis marking.</param>
    /// <param name="Event">The observable event label of the firing transition.</param>
    /// <param name="Transition">The observable transition that fires.</param>
    /// <param name="Explanation">
    /// A minimal e-vector <c>e ∈ Y_min(From, Transition)</c> as a sparse dictionary over unobservable
    /// transitions (only strictly positive counts appear). The destination satisfies
    /// <c>To = From + C_u · e + C(·, Transition)</c>.
    /// </param>
    /// <param name="To">The destination basis marking.</param>
    /// <remarks>
    /// This is a positional record; its generated equality compares <see cref="Explanation"/> by reference.
    /// Compare the individual components when structural equality of arcs is needed.
    /// </remarks>
    public sealed record BasisReachabilityEdge(
        Marking From,
        AbstractEvent Event,
        Transition Transition,
        IReadOnlyDictionary<Transition, int> Explanation,
        Marking To);
}
