#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the result of the Ezpeleta-Colom-Martínez S3PR deadlock-prevention synthesis via
    /// <see cref="S3prNet.PreventDeadlocks(bool, int)"/>: the controlled Petri net, its initial marking, and one
    /// monitor place per strict minimal siphon of the original net.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For each strict minimal siphon <c>S</c> (in the order of <see cref="ControlledSiphons"/>), the monitor place
    /// <c>V_S</c> (the corresponding entry of <see cref="MonitorPlaces"/>) enforces the P-invariant
    /// <c>M(V_S) + Σ_{p ∈ [S]} M(p) = M_0(S) − 1</c>, where <c>[S]</c> is the complementary set (the corresponding
    /// entry of <see cref="ComplementarySets"/>) and <c>M_0(S) = Σ_{p ∈ S} M_0(p)</c>. Equivalently, the monitor
    /// enforces the GMEC <c>Σ_{p ∈ [S]} M(p) ≤ M_0(S) − 1</c> (the corresponding entry of <see cref="Constraints"/>).
    /// The controlled net is live for a valid S3PR (Ezpeleta, Colom and Martínez, 1995, Theorem 4.1).
    /// </para>
    /// <para>
    /// References:
    /// J. Ezpeleta, J. M. Colom and J. Martínez, "A Petri net based deadlock prevention policy for flexible
    /// manufacturing systems", IEEE Transactions on Robotics and Automation 11(2), 173-184, 1995.
    /// doi:10.1109/70.370500;
    /// K. Yamalidou, J. Moody, M. Lemmon, and P. Antsaklis, "Feedback control of Petri nets based on place
    /// invariants", Automatica 32(1), 15-28, 1996. doi:10.1016/0005-1098(95)00103-4
    /// </para>
    /// </remarks>
    public sealed class S3prPreventionResult
    {
        /// <summary>
        /// Gets the controlled Petri net: all original plant arcs augmented with one monitor place per strict
        /// minimal siphon.
        /// </summary>
        public PetriNet ControlledNet { get; }

        /// <summary>
        /// Gets the initial marking of the controlled net: the original plant tokens together with
        /// <c>M_0(V_S) = M_0(S) − 1</c> tokens in each monitor place.
        /// </summary>
        public Marking InitialMarking { get; }

        /// <summary>
        /// Gets the synthesized monitor places, in the same order as <see cref="ControlledSiphons"/>,
        /// <see cref="ComplementarySets"/> and <see cref="Constraints"/>.
        /// </summary>
        public IReadOnlyList<Place> MonitorPlaces { get; }

        /// <summary>
        /// Gets the strict minimal siphons of the original net that are controlled, one per monitor place.
        /// </summary>
        public IReadOnlyList<IReadOnlyCollection<Place>> ControlledSiphons { get; }

        /// <summary>
        /// Gets the complementary sets <c>[S]</c> of the controlled siphons, in the same order as
        /// <see cref="ControlledSiphons"/>.
        /// </summary>
        public IReadOnlyList<IReadOnlyCollection<Place>> ComplementarySets { get; }

        /// <summary>
        /// Gets the GMEC constraints <c>Σ_{p ∈ [S]} M(p) ≤ M_0(S) − 1</c> enforced by the monitors, in the same
        /// order as <see cref="ControlledSiphons"/>.
        /// </summary>
        public IReadOnlyList<Gmec> Constraints { get; }

        /// <summary>
        /// Gets the liveness of the controlled net when verification was requested via
        /// <see cref="S3prNet.PreventDeadlocks(bool, int)"/> with <c>verifyLiveness: true</c>; otherwise <c>null</c>.
        /// </summary>
        /// <value>
        /// <c>true</c> if the controlled net was verified live; <c>false</c> if it was verified not live;
        /// <c>null</c> if liveness was not checked or could not be decided within the exploration budget.
        /// </value>
        public bool? IsLive { get; }

        /// <summary>
        /// Initializes a new <see cref="S3prPreventionResult"/>.
        /// </summary>
        /// <param name="controlledNet">The controlled Petri net. Must not be <c>null</c>.</param>
        /// <param name="initialMarking">The controlled initial marking. Must not be <c>null</c>.</param>
        /// <param name="monitorPlaces">The monitor places, one per controlled siphon. Must not be <c>null</c>.</param>
        /// <param name="controlledSiphons">The controlled strict minimal siphons. Must not be <c>null</c>.</param>
        /// <param name="complementarySets">The complementary sets of the controlled siphons. Must not be <c>null</c>.</param>
        /// <param name="constraints">The enforced GMEC constraints. Must not be <c>null</c>.</param>
        /// <param name="isLive">The verified liveness of the controlled net, or <c>null</c> if not checked.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when any required argument is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the counts of monitor places, controlled siphons, complementary sets and constraints do not
        /// all match.
        /// </exception>
        public S3prPreventionResult(
            PetriNet controlledNet,
            Marking initialMarking,
            IReadOnlyList<Place> monitorPlaces,
            IReadOnlyList<IReadOnlyCollection<Place>> controlledSiphons,
            IReadOnlyList<IReadOnlyCollection<Place>> complementarySets,
            IReadOnlyList<Gmec> constraints,
            bool? isLive = null)
        {
            ControlledNet = controlledNet ?? throw new ArgumentNullException(nameof(controlledNet));
            InitialMarking = initialMarking ?? throw new ArgumentNullException(nameof(initialMarking));
            MonitorPlaces = monitorPlaces ?? throw new ArgumentNullException(nameof(monitorPlaces));
            ControlledSiphons = controlledSiphons ?? throw new ArgumentNullException(nameof(controlledSiphons));
            ComplementarySets = complementarySets ?? throw new ArgumentNullException(nameof(complementarySets));
            Constraints = constraints ?? throw new ArgumentNullException(nameof(constraints));
            IsLive = isLive;

            if (MonitorPlaces.Count != ControlledSiphons.Count ||
                ComplementarySets.Count != ControlledSiphons.Count ||
                Constraints.Count != ControlledSiphons.Count)
                throw new ArgumentException(
                    "The counts of monitor places, controlled siphons, complementary sets and constraints must all match.");
        }
    }
}
