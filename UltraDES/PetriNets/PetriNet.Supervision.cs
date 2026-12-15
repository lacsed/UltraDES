#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets
{
    public partial class PetriNet
    {
        /// <summary>
        /// Synthesizes place-invariant (monitor) supervisors enforcing the given Generalized Mutual Exclusion
        /// Constraints (<see cref="Gmec"/>) <c>L · M ≤ B</c> from initial marking <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">The initial marking of the plant net. Must not be <c>null</c>.</param>
        /// <param name="constraints">
        /// One or more <see cref="Gmec"/> constraints <c>L_r · M ≤ B_r</c> to enforce. Must not be <c>null</c> or
        /// contain <c>null</c> entries.
        /// </param>
        /// <returns>
        /// A <see cref="MonitorResult"/> containing the controlled Petri net, the controlled initial marking, the
        /// synthesized monitor places, and the monitor incidence matrix <c>D_c = −L · C</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/> or <paramref name="constraints"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a constraint is <c>null</c>, has a <c>null</c> weight dictionary, references a place marked
        /// with <c>ω</c> (<c>null</c>), or is already violated by <paramref name="m0"/> (<c>B − L · M_0 &lt; 0</c>).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a monitor incidence entry or initial monitor token count overflows integer bounds.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Implements the place-invariant feedback control method of Yamalidou, Moody, Lemmon, and Antsaklis (1996):
        /// for each constraint <c>L_r · M ≤ B_r</c>, a monitor place <c>p_{c,r}</c> is added with incidence row
        /// <c>D_c[r, ·] = −L_r · C</c> (negative entries become monitor-to-transition input arcs disabling transitions;
        /// positive entries become transition-to-monitor output arcs restoring tokens) and initial marking
        /// <c>M_{0c}(p_{c,r}) = B_r − L_r · M_0</c>. Together, the plant and monitor satisfy the P-invariant
        /// <c>L_r · M + M(p_{c,r}) = B_r</c>.
        /// </para>
        /// <para>
        /// <strong>Pure-net assumption:</strong> As noted in Yamalidou et al. (1996), this synthesis relies on the
        /// incidence matrix <c>C = Post − Pre</c>, in which equal-weight self-loops <c>(p, t)</c> and <c>(t, p)</c>
        /// cancel out and become invisible to <c>C</c>. The plant net should therefore be pure (self-loop free; see
        /// <see cref="IsPure"/>) for <c>C</c> to faithfully represent its structure.
        /// </para>
        /// <para>
        /// <strong>Admissibility:</strong> Use
        /// <see cref="MonitorResult.IsAdmissible(IEnumerable{Transition}, IEnumerable{Transition}?)"/> to verify
        /// whether the resulting monitors respect uncontrollable and unobservable transitions. Automatic
        /// transformation of inadmissible constraints (Moody and Antsaklis, 1998, ch. 4) is not performed.
        /// </para>
        /// <para>
        /// Note: If a constraint has <c>D_c[r, ·] = 0</c> (for example, when <c>L_r</c> is already a P-invariant of
        /// the plant), no arcs are needed for that monitor place; because <see cref="PetriNet"/> tracks only
        /// arc-incident nodes, the monitor place will not appear in <see cref="PetriNet.Places"/> of
        /// <see cref="MonitorResult.ControlledNet"/>, though it is still recorded in
        /// <see cref="MonitorResult.MonitorPlaces"/> and <see cref="MonitorResult.ControlledInitialMarking"/>.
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
        public MonitorResult AddMonitors(Marking m0, params Gmec[] constraints) =>
            AddMonitors(m0, (IEnumerable<Gmec>)constraints);

        /// <summary>
        /// Synthesizes place-invariant (monitor) supervisors enforcing the given sequence of
        /// <see cref="Gmec"/> constraints <c>L · M ≤ B</c> from initial marking <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">The initial marking of the plant net. Must not be <c>null</c>.</param>
        /// <param name="constraints">
        /// The sequence of <see cref="Gmec"/> constraints to enforce. Must not be <c>null</c> or contain
        /// <c>null</c> entries.
        /// </param>
        /// <returns>
        /// A <see cref="MonitorResult"/> containing the controlled Petri net, the controlled initial marking, the
        /// synthesized monitor places, and the monitor incidence matrix <c>D_c = −L · C</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/> or <paramref name="constraints"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a constraint is <c>null</c>, has a <c>null</c> weight dictionary, references a place marked
        /// with <c>ω</c> (<c>null</c>), or is violated by <paramref name="m0"/> (<c>B − L · M_0 &lt; 0</c>).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a monitor incidence entry or initial monitor token count overflows integer bounds.
        /// </exception>
        /// <remarks>
        /// See <see cref="AddMonitors(Marking, Gmec[])"/> for algorithm details, literature references, and the
        /// pure-net assumption.
        /// </remarks>
        public MonitorResult AddMonitors(Marking m0, IEnumerable<Gmec> constraints)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            if (constraints is null) throw new ArgumentNullException(nameof(constraints));

            var constraintList = constraints.ToArray();
            for (int r = 0; r < constraintList.Length; r++)
            {
                if (constraintList[r] is null)
                    throw new ArgumentException($"Constraint at index {r} is null.", nameof(constraints));
                if (constraintList[r].L is null)
                    throw new ArgumentException($"Constraint at index {r} has a null weight dictionary L.", nameof(constraints));
            }

            var inc = Incidence();
            int n = inc.Transitions.Count;
            int k = constraintList.Length;

            // Collect existing place names to guarantee unique monitor place names.
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in _places)
                usedNames.Add(p.ToString());
            foreach (var (p, _) in m0.Values)
                usedNames.Add(p.ToString());

            // Copy all existing plant arcs.
            var controlledArcs = new List<(Node x, Node y, uint weight)>();
            foreach (var (x, y) in Arcs)
                controlledArcs.Add((x, y, Weight(x, y)));

            // Build controlled initial marking dictionary preserving all plant & m0 places.
            var m0cDict = new Dictionary<Place, uint?>();
            foreach (var p in _places)
                m0cDict[p] = m0[p];
            foreach (var (p, val) in m0.Values)
                m0cDict[p] = val;

            var monitorPlaces = new Place[k];
            var monitorIncidence = new int[k, n];
            int nameCounter = 1;

            for (int r = 0; r < k; r++)
            {
                var gmec = constraintList[r];

                // Compute initial monitor slack: mc0 = B - L · M0.
                long lDotM0 = 0;
                foreach (var kvp in gmec.L)
                {
                    if (kvp.Value == 0) continue;
                    var tokens = m0[kvp.Key];
                    if (!tokens.HasValue)
                        throw new ArgumentException(
                            $"Initial marking contains ω at constrained place '{kvp.Key}' (constraint #{r}: {gmec}).",
                            nameof(m0));

                    lDotM0 = checked(lDotM0 + (long)kvp.Value * tokens.Value);
                }

                long mc0 = checked((long)gmec.B - lDotM0);
                if (mc0 < 0)
                    throw new ArgumentException(
                        $"Initial marking violates GMEC constraint #{r} ({gmec}): L·M0 = {lDotM0} > B = {gmec.B}.",
                        nameof(m0));
                if (mc0 > uint.MaxValue)
                    throw new OverflowException(
                        $"Initial token count ({mc0}) for monitor #{r} exceeds UInt32.MaxValue.");

                string monitorName;
                do
                {
                    monitorName = $"monitor_{nameCounter++}";
                } while (!usedNames.Add(monitorName));

                var monitorPlace = new Place(monitorName);
                monitorPlaces[r] = monitorPlace;
                m0cDict[monitorPlace] = (uint)mc0;

                // Compute Dc[r, j] = -(L_r · C[:, j]) for every transition t_j.
                for (int j = 0; j < n; j++)
                {
                    long lDotCj = 0;
                    foreach (var kvp in gmec.L)
                    {
                        if (kvp.Value == 0) continue;
                        int pIdx = inc.IndexOf(kvp.Key);
                        if (pIdx < 0) continue;
                        int cij = inc.C[pIdx, j];
                        if (cij != 0)
                            lDotCj = checked(lDotCj + (long)kvp.Value * cij);
                    }

                    long dc = checked(-lDotCj);
                    if (dc < -int.MaxValue || dc > int.MaxValue)
                        throw new OverflowException(
                            $"Monitor incidence entry for constraint #{r} and transition '{inc.Transitions[j]}' overflows Int32.");

                    monitorIncidence[r, j] = (int)dc;

                    if (dc < 0)
                        controlledArcs.Add((monitorPlace, inc.Transitions[j], (uint)(-dc)));
                    else if (dc > 0)
                        controlledArcs.Add((inc.Transitions[j], monitorPlace, (uint)dc));
                }
            }

            var controlledNet = new PetriNet(controlledArcs, $"{Name}_controlled");
            var controlledM0 = new Marking(m0cDict);

            return new MonitorResult(
                controlledNet,
                controlledM0,
                monitorPlaces,
                constraintList,
                inc.Transitions,
                monitorIncidence);
        }
    }
}
