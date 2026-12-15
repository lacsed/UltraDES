#nullable enable

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Classifies the liveness level of a transition <c>t</c> in a marked Petri net <c>(N, M_0)</c> according to
    /// Murata's L0–L4 hierarchy.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The levels form a strict hierarchy <c>L4Live ⇒ L3 ⇒ L2 ⇒ L1</c>, with <see cref="L0Dead"/> denoting a
    /// transition that can never fire. Methods returning <see cref="LivenessLevel"/> always return the highest
    /// level that holds for the transition, or <see cref="Unknown"/> when the net is unbounded (or exceeds the
    /// configured state-space limit) and the transition cannot be proved dead.
    /// </para>
    /// <para>
    /// On a finite reachability graph (i.e., a bounded Petri net), <see cref="L2"/> and <see cref="L3"/> coincide
    /// by the pigeonhole principle, so a bounded net never returns strictly <see cref="L2"/>: any transition that
    /// can fire arbitrarily many times lies on a cycle and is therefore at least <see cref="L3"/>.
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989, Section IV-C. doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public enum LivenessLevel
    {
        /// <summary>
        /// L0-live (dead): the transition can never be fired in any firing sequence starting from <c>M_0</c>.
        /// </summary>
        L0Dead = 0,

        /// <summary>
        /// L1-live (potentially fireable): the transition can be fired at least once in some firing sequence from
        /// <c>M_0</c>, but not arbitrarily many times.
        /// </summary>
        L1 = 1,

        /// <summary>
        /// L2-live: for every positive integer <c>k</c>, the transition can be fired at least <c>k</c> times in
        /// some firing sequence from <c>M_0</c>. On finite reachability graphs (bounded nets), L2 coincides with
        /// <see cref="L3"/>; strictly L2-live transitions exist only in unbounded nets.
        /// </summary>
        L2 = 2,

        /// <summary>
        /// L3-live: the transition appears infinitely often in some infinite firing sequence starting from
        /// <c>M_0</c>, but is not <see cref="L4Live"/> (there exists a reachable marking from which it can no
        /// longer fire).
        /// </summary>
        L3 = 3,

        /// <summary>
        /// L4-live (live): the transition is potentially fireable (<see cref="L1"/>) from every marking reachable
        /// from <c>M_0</c>.
        /// </summary>
        L4Live = 4,

        /// <summary>
        /// The exact liveness level could not be determined (for example, the net is unbounded or exceeds the
        /// exploration limit, and the transition is not dead).
        /// </summary>
        Unknown = 5
    }
}
