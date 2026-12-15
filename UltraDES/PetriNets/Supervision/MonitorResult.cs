#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the result of synthesizing place-invariant (monitor) supervisors for one or more
    /// <see cref="Gmec"/> constraints via <see cref="PetriNet.AddMonitors(Marking, Gmec[])"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each constraint <c>L_r · M ≤ B_r</c> produces a monitor place <c>p_{c,r}</c> with incidence row
    /// <c>D_c[r, ·] = −L_r · C</c> and initial marking <c>M_{0c}(p_{c,r}) = B_r − L_r · M_0</c>.
    /// </para>
    /// <para>
    /// References:
    /// K. Yamalidou, J. Moody, M. Lemmon, and P. Antsaklis, "Feedback control of Petri nets based on place
    /// invariants", Automatica 32(1), 15-28, 1996. doi:10.1016/0005-1098(95)00103-4;
    /// J. O. Moody and P. J. Antsaklis, <em>Supervisory Control of Discrete Event Systems Using Petri Nets</em>,
    /// Kluwer Academic Publishers, 1998 (ch. 4);
    /// M. V. Iordache and P. J. Antsaklis, <em>Supervisory Control of Concurrent Systems: A Petri Net Structural
    /// Approach</em>, Birkhäuser, 2006.
    /// </para>
    /// </remarks>
    public sealed class MonitorResult
    {
        /// <summary>
        /// Gets the controlled Petri net consisting of all original plant arcs augmented with the monitor arcs.
        /// </summary>
        public PetriNet ControlledNet { get; }

        /// <summary>
        /// Gets the initial marking of the controlled net, containing the original plant tokens together with the
        /// initial slack tokens <c>B_r − L_r · M_0</c> for every monitor place.
        /// </summary>
        public Marking ControlledInitialMarking { get; }

        /// <summary>
        /// Gets the synthesized monitor places in the same order as <see cref="Constraints"/>.
        /// </summary>
        public IReadOnlyList<Place> MonitorPlaces { get; }

        /// <summary>
        /// Gets the GMEC constraints enforced by this monitor result.
        /// </summary>
        public IReadOnlyList<Gmec> Constraints { get; }

        /// <summary>
        /// Gets the deterministically ordered plant transitions corresponding to columns of
        /// <see cref="MonitorIncidence"/>.
        /// </summary>
        public IReadOnlyList<Transition> Transitions { get; }

        /// <summary>
        /// Gets the monitor incidence matrix <c>D_c = −L · C</c> of dimension
        /// <c>|Constraints| × |Transitions|</c>.
        /// </summary>
        public int[,] MonitorIncidence { get; }

        /// <summary>
        /// Initializes a new <see cref="MonitorResult"/>.
        /// </summary>
        /// <param name="controlledNet">The controlled Petri net. Must not be <c>null</c>.</param>
        /// <param name="controlledInitialMarking">The controlled initial marking. Must not be <c>null</c>.</param>
        /// <param name="monitorPlaces">The monitor places corresponding to the constraints. Must not be <c>null</c>.</param>
        /// <param name="constraints">The enforced constraints. Must not be <c>null</c>.</param>
        /// <param name="transitions">The plant transitions matching <paramref name="monitorIncidence"/> columns.</param>
        /// <param name="monitorIncidence">The monitor incidence matrix <c>D_c = −L · C</c>.</param>
        public MonitorResult(
            PetriNet controlledNet,
            Marking controlledInitialMarking,
            IReadOnlyList<Place> monitorPlaces,
            IReadOnlyList<Gmec> constraints,
            IReadOnlyList<Transition> transitions,
            int[,] monitorIncidence)
        {
            ControlledNet = controlledNet ?? throw new ArgumentNullException(nameof(controlledNet));
            ControlledInitialMarking = controlledInitialMarking ?? throw new ArgumentNullException(nameof(controlledInitialMarking));
            MonitorPlaces = monitorPlaces ?? throw new ArgumentNullException(nameof(monitorPlaces));
            Constraints = constraints ?? throw new ArgumentNullException(nameof(constraints));
            Transitions = transitions ?? throw new ArgumentNullException(nameof(transitions));
            MonitorIncidence = monitorIncidence ?? throw new ArgumentNullException(nameof(monitorIncidence));
        }

        /// <summary>
        /// Determines whether the synthesized monitor places are admissible with respect to the given
        /// <paramref name="uncontrollable"/> and optional <paramref name="unobservable"/> transitions.
        /// </summary>
        /// <param name="uncontrollable">
        /// Transitions that a supervisor is forbidden to disable. Must not be <c>null</c>.
        /// </param>
        /// <param name="unobservable">
        /// Optional transitions whose firings cannot be observed by a supervisor. Pass <c>null</c> if all
        /// transitions are observable.
        /// </param>
        /// <returns>
        /// <c>true</c> if no monitor place has an outgoing arc into any uncontrollable transition
        /// (<c>D_c[r, t_u] ≥ 0</c>) and no monitor place is connected in either direction to any unobservable
        /// transition (<c>D_c[r, t_uo] = 0</c>); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="uncontrollable"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="uncontrollable"/> or <paramref name="unobservable"/> contains a <c>null</c>
        /// transition.
        /// </exception>
        /// <remarks>
        /// <para>
        /// An arc directed from a monitor place <c>p_c</c> into a transition <c>t</c> (<c>Weight(p_c, t) &gt; 0</c>,
        /// i.e., <c>D_c[r, t] &lt; 0</c>) can prevent <c>t</c> from firing and is therefore forbidden for
        /// uncontrollable transitions; an arc from <c>t</c> into <c>p_c</c> (<c>D_c[r, t] &gt; 0</c>) only observes
        /// the firing and is permitted for observable uncontrollable transitions. Any arc in either direction
        /// between a monitor and an unobservable transition (<c>D_c[r, t] ≠ 0</c>) violates observability.
        /// </para>
        /// <para>
        /// When this method returns <c>false</c>, an admissible constraint transformation
        /// <c>(L, B) ↦ (L', B')</c> (Moody and Antsaklis, 1998, ch. 4) is required to obtain a valid supervisor;
        /// that transformation is not performed automatically.
        /// </para>
        /// <para>
        /// Reference: J. O. Moody and P. J. Antsaklis, <em>Supervisory Control of Discrete Event Systems Using
        /// Petri Nets</em>, Kluwer Academic Publishers, 1998 (ch. 4, Proposition 4.1).
        /// </para>
        /// </remarks>
        public bool IsAdmissible(
            IEnumerable<Transition> uncontrollable,
            IEnumerable<Transition>? unobservable = null)
        {
            if (uncontrollable is null) throw new ArgumentNullException(nameof(uncontrollable));

            var ucSet = new HashSet<Transition>();
            foreach (var t in uncontrollable)
            {
                if (t is null)
                    throw new ArgumentException("Uncontrollable transitions collection cannot contain null.", nameof(uncontrollable));
                ucSet.Add(t);
            }

            HashSet<Transition>? uoSet = null;
            if (unobservable is not null)
            {
                uoSet = new HashSet<Transition>();
                foreach (var t in unobservable)
                {
                    if (t is null)
                        throw new ArgumentException("Unobservable transitions collection cannot contain null.", nameof(unobservable));
                    uoSet.Add(t);
                }
            }

            foreach (var monitor in MonitorPlaces)
            {
                foreach (var t in ucSet)
                {
                    if (ControlledNet.Weight(monitor, t) > 0u)
                        return false;
                }

                if (uoSet is not null)
                {
                    foreach (var t in uoSet)
                    {
                        if (ControlledNet.Weight(monitor, t) > 0u || ControlledNet.Weight(t, monitor) > 0u)
                            return false;
                    }
                }
            }

            return true;
        }
    }
}
