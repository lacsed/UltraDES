#nullable enable
using System.Collections.Generic;

namespace UltraDES.PetriNets
{
    public partial class PetriNet
    {
        /// <summary>
        /// Interprets this Petri net as an S3PR (System of Simple Sequential Processes with Resources) with the
        /// given place partition and initial marking, validating the structural S3PR conditions.
        /// </summary>
        /// <param name="idlePlaces">The idle places <c>P_0</c>, one per process. Must not be <c>null</c>.</param>
        /// <param name="operationPlaces">The operation places <c>P_S</c>. Must not be <c>null</c>.</param>
        /// <param name="resourcePlaces">The resource places <c>P_R</c>. Must not be <c>null</c>.</param>
        /// <param name="m0">
        /// The initial marking, marking idle and resource places and leaving operation places empty. Must not be
        /// <c>null</c>.
        /// </param>
        /// <returns>A validated <see cref="S3prNet"/> wrapping this net.</returns>
        /// <exception cref="System.ArgumentNullException">Thrown when any argument is <c>null</c>.</exception>
        /// <exception cref="System.ArgumentException">
        /// Thrown when the partition or marking violates the structural S3PR conditions (see
        /// <see cref="S3prNet(PetriNet, IEnumerable{Place}, IEnumerable{Place}, IEnumerable{Place}, Marking)"/>).
        /// </exception>
        /// <remarks>
        /// Reference: J. Ezpeleta, J. M. Colom and J. Martínez, "A Petri net based deadlock prevention policy for
        /// flexible manufacturing systems", IEEE Transactions on Robotics and Automation 11(2), 173-184, 1995.
        /// doi:10.1109/70.370500
        /// </remarks>
        public S3prNet AsS3pr(
            IEnumerable<Place> idlePlaces,
            IEnumerable<Place> operationPlaces,
            IEnumerable<Place> resourcePlaces,
            Marking m0) =>
            new S3prNet(this, idlePlaces, operationPlaces, resourcePlaces, m0);

        /// <summary>
        /// Synthesizes the Ezpeleta-Colom-Martínez deadlock-prevention controller for this net interpreted as an
        /// S3PR with the given place partition and initial marking: one monitor place per strict minimal siphon of
        /// the original net.
        /// </summary>
        /// <param name="idlePlaces">The idle places <c>P_0</c>, one per process. Must not be <c>null</c>.</param>
        /// <param name="operationPlaces">The operation places <c>P_S</c>. Must not be <c>null</c>.</param>
        /// <param name="resourcePlaces">The resource places <c>P_R</c>. Must not be <c>null</c>.</param>
        /// <param name="m0">
        /// The initial marking, marking idle and resource places and leaving operation places empty. Must not be
        /// <c>null</c>.
        /// </param>
        /// <returns>
        /// A <see cref="S3prPreventionResult"/> containing the controlled net, its initial marking, the monitor
        /// places and the controlled siphons.
        /// </returns>
        /// <exception cref="System.ArgumentNullException">Thrown when any argument is <c>null</c>.</exception>
        /// <exception cref="System.ArgumentException">
        /// Thrown when the partition or marking violates the structural S3PR conditions.
        /// </exception>
        /// <remarks>
        /// Equivalent to <c>AsS3pr(idlePlaces, operationPlaces, resourcePlaces, m0).PreventDeadlocks()</c>.
        /// Reference: J. Ezpeleta, J. M. Colom and J. Martínez, "A Petri net based deadlock prevention policy for
        /// flexible manufacturing systems", IEEE Transactions on Robotics and Automation 11(2), 173-184, 1995.
        /// doi:10.1109/70.370500
        /// </remarks>
        public S3prPreventionResult PreventS3prDeadlocks(
            IEnumerable<Place> idlePlaces,
            IEnumerable<Place> operationPlaces,
            IEnumerable<Place> resourcePlaces,
            Marking m0) =>
            AsS3pr(idlePlaces, operationPlaces, resourcePlaces, m0).PreventDeadlocks();
    }
}
