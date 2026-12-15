#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets
{
    public partial class PetriNet
    {
        private const int DefaultAdmissibilityMaxNodes = 10_000;

        /// <summary>
        /// Transforms a possibly inadmissible Generalized Mutual Exclusion Constraint (<see cref="Gmec"/>)
        /// <c>L · M ≤ b</c> into an admissible constraint <c>L' · M ≤ b'</c> implying it, using a default
        /// branch-and-bound node budget of <c>10_000</c>.
        /// </summary>
        /// <param name="m0">The finite initial marking of the plant net. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="constraint">The constraint <c>L · M ≤ b</c> to transform. Must not be <c>null</c>.</param>
        /// <param name="uncontrollable">
        /// Transitions the supervisor is forbidden to disable. Must not be <c>null</c> or contain <c>null</c>
        /// entries; transitions outside this net are ignored.
        /// </param>
        /// <param name="unobservable">
        /// Optional transitions whose firings the supervisor cannot observe. May be <c>null</c> (all transitions
        /// observable); must not contain <c>null</c> entries; transitions outside this net are ignored.
        /// </param>
        /// <returns>
        /// An <see cref="AdmissibleGmecResult"/> describing the transformation <c>L' = R1 + R2 · L</c>,
        /// <c>b' = R2 · (b + 1) − 1</c>, or reporting that no admissible transformation exists.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/>, <paramref name="constraint"/> or <paramref name="uncontrollable"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="constraint"/> has a <c>null</c> weight dictionary, <paramref name="m0"/>
        /// contains <c>ω</c>, or <paramref name="uncontrollable"/> or <paramref name="unobservable"/> contains a
        /// <c>null</c> transition.
        /// </exception>
        /// <remarks>
        /// See <see cref="MakeAdmissible(Marking, Gmec, IEnumerable{Transition}, IEnumerable{Transition}?, int)"/>
        /// for the algorithm, literature references, and limitations.
        /// </remarks>
        public AdmissibleGmecResult MakeAdmissible(
            Marking m0,
            Gmec constraint,
            IEnumerable<Transition> uncontrollable,
            IEnumerable<Transition>? unobservable = null) =>
            MakeAdmissible(m0, constraint, uncontrollable, unobservable, DefaultAdmissibilityMaxNodes);

        /// <summary>
        /// Transforms a possibly inadmissible Generalized Mutual Exclusion Constraint (<see cref="Gmec"/>)
        /// <c>L · M ≤ b</c> into an admissible constraint <c>L' · M ≤ b'</c> implying it, searching with the exact
        /// internal integer linear program within <paramref name="maxNodes"/> branch-and-bound nodes.
        /// </summary>
        /// <param name="m0">The finite initial marking of the plant net. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="constraint">The constraint <c>L · M ≤ b</c> to transform. Must not be <c>null</c>.</param>
        /// <param name="uncontrollable">
        /// Transitions the supervisor is forbidden to disable. Must not be <c>null</c> or contain <c>null</c>
        /// entries; transitions outside this net are ignored.
        /// </param>
        /// <param name="unobservable">
        /// Optional transitions whose firings the supervisor cannot observe. May be <c>null</c> (all transitions
        /// observable); must not contain <c>null</c> entries; transitions outside this net are ignored.
        /// </param>
        /// <param name="maxNodes">Maximum number of branch-and-bound nodes to explore. Must be positive.</param>
        /// <returns>
        /// An <see cref="AdmissibleGmecResult"/> with <see cref="AdmissibleGmecResult.IsFound"/> reporting whether
        /// an admissible transformation was found, the transformation data <c>R1</c> and <c>R2</c>, and the
        /// transformed constraint <c>L' = R1 + R2 · L</c>, <c>b' = R2 · (b + 1) − 1</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/>, <paramref name="constraint"/> or <paramref name="uncontrollable"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxNodes"/> is less than or equal to zero.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="constraint"/> has a <c>null</c> weight dictionary, <paramref name="m0"/>
        /// contains <c>ω</c>, or <paramref name="uncontrollable"/> or <paramref name="unobservable"/> contains a
        /// <c>null</c> transition.
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a transformation weight, the factor <c>R2</c>, or the transformed bound exceeds
        /// <see cref="int"/> bounds.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Implements the constraint transformation of Moody and Antsaklis: with <c>D_uc</c> and <c>D_uo</c> the
        /// uncontrollable and unobservable columns of the plant incidence matrix <c>C</c>, it searches for an
        /// integer row vector <c>R1 ≥ 0</c> and a positive integer factor <c>R2</c> (the <c>1 × 1</c> positive
        /// diagonal matrix of the multi-constraint formulation) such that
        /// <c>L' · D_uc ≤ 0</c> (the monitor never inhibits an uncontrollable transition),
        /// <c>L' · D_uo = 0</c> (the monitor never observes an unobservable transition), and
        /// <c>L' · M0 ≤ b'</c> (the initial marking is admissible), where <c>L' = R1 + R2 · L</c> and
        /// <c>b' = R2 · (b + 1) − 1</c>. Since <c>R1 ≥ 0</c> and <c>R2 ≥ 1</c>, <c>L' · M ≤ b'</c> implies
        /// <c>L · M ≤ b</c> on every integer marking.
        /// </para>
        /// <para>
        /// The search is an exact integer linear program (Hermite normal form Diophantine pre-check, root Gomory
        /// fractional cuts, and best-first branch-and-bound over exact rational Simplex) minimizing the sum of the
        /// <c>R1</c> entries, <c>R2 − 1</c> and the inequality slacks, which prefers <c>R2 = 1</c> and small
        /// transformation weights. If the original constraint is already admissible and satisfied by
        /// <paramref name="m0"/>, it is returned unchanged with <c>R1 = 0</c> and <c>R2 = 1</c>.
        /// </para>
        /// <para>
        /// <strong>Limitations:</strong> an admissible transformation may not exist (for example when an
        /// uncontrollable source transition can fill a constrained place without bound); then
        /// <see cref="AdmissibleGmecResult.IsFound"/> is <c>false</c> and, if the search was conclusive, no
        /// transformation exists at all. If <paramref name="m0"/> violates the original constraint, no
        /// transformation exists either. The transformed constraint is generally <em>more restrictive than the
        /// maximally permissive supervisor</em>. As with <see cref="AddMonitors(Marking, Gmec[])"/>, the plant
        /// should be pure (self-loop free) for the incidence matrix to faithfully represent its structure.
        /// </para>
        /// <para>
        /// References:
        /// J. O. Moody and P. J. Antsaklis, "Petri net supervisors for DES with uncontrollable and unobservable
        /// transitions", IEEE Transactions on Automatic Control 45(3), 462-476, 2000. doi:10.1109/9.847725;
        /// J. O. Moody and P. J. Antsaklis, <em>Supervisory Control of Discrete Event Systems Using Petri Nets</em>,
        /// Kluwer Academic Publishers, 1998 (ch. 5);
        /// M. V. Iordache and P. J. Antsaklis, <em>Supervisory Control of Concurrent Systems: A Petri Net Structural
        /// Approach</em>, Birkhäuser, 2006 (ch. 4).
        /// </para>
        /// </remarks>
        public AdmissibleGmecResult MakeAdmissible(
            Marking m0,
            Gmec constraint,
            IEnumerable<Transition> uncontrollable,
            IEnumerable<Transition>? unobservable,
            int maxNodes)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            if (constraint is null) throw new ArgumentNullException(nameof(constraint));
            if (constraint.L is null)
                throw new ArgumentException("Constraint weight map L cannot be null.", nameof(constraint));
            if (uncontrollable is null) throw new ArgumentNullException(nameof(uncontrollable));
            if (maxNodes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxNodes), "Node limit must be positive.");

            foreach (var (p, val) in m0.Values)
                if (!val.HasValue)
                    throw new ArgumentException(
                        $"Initial marking contains ω at place '{p}'; the admissibility transformation requires a finite initial marking.",
                        nameof(m0));

            var ucSet = new HashSet<Transition>();
            foreach (var t in uncontrollable)
            {
                if (t is null)
                    throw new ArgumentException("Uncontrollable transitions collection cannot contain null.", nameof(uncontrollable));
                ucSet.Add(t);
            }

            var uoSet = new HashSet<Transition>();
            if (unobservable is not null)
            {
                foreach (var t in unobservable)
                {
                    if (t is null)
                        throw new ArgumentException("Unobservable transitions collection cannot contain null.", nameof(unobservable));
                    uoSet.Add(t);
                }
            }

            return GmecAdmissibilitySolver.Solve(this, m0, constraint, ucSet, uoSet, maxNodes);
        }

        /// <summary>
        /// Transforms each given <see cref="Gmec"/> constraint into an admissible one (Moody and Antsaklis, 2000)
        /// and synthesizes the corresponding place-invariant monitors from initial marking <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">The finite initial marking of the plant net. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="uncontrollable">
        /// Transitions the supervisor is forbidden to disable. Must not be <c>null</c> or contain <c>null</c> entries.
        /// </param>
        /// <param name="unobservable">
        /// Optional transitions whose firings the supervisor cannot observe. May be <c>null</c>; must not contain
        /// <c>null</c> entries.
        /// </param>
        /// <param name="constraints">
        /// The constraints <c>L_r · M ≤ b_r</c> to enforce. Must not be <c>null</c> or contain <c>null</c> entries.
        /// </param>
        /// <returns>
        /// A <see cref="MonitorResult"/> enforcing the transformed constraints, admissible with respect to
        /// <paramref name="uncontrollable"/> and <paramref name="unobservable"/>; every reachable marking of the
        /// controlled net satisfies all original constraints.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/>, <paramref name="uncontrollable"/> or <paramref name="constraints"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a constraint is <c>null</c> or has a <c>null</c> weight dictionary, <paramref name="m0"/>
        /// contains <c>ω</c> or violates an original constraint, or a transition collection contains <c>null</c>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no admissible transformation exists for some constraint, or the transformation search was
        /// inconclusive (node limit exceeded).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a transformation or monitor quantity exceeds integer bounds.
        /// </exception>
        /// <remarks>
        /// Each constraint is transformed independently via
        /// <see cref="MakeAdmissible(Marking, Gmec, IEnumerable{Transition}, IEnumerable{Transition}?)"/> and the
        /// transformed constraints are enforced with <see cref="AddMonitors(Marking, Gmec[])"/>. Already admissible
        /// constraints pass through unchanged. The resulting supervisor is generally more restrictive than the
        /// maximally permissive supervisor, and the pure-net assumption of
        /// <see cref="AddMonitors(Marking, Gmec[])"/> applies.
        /// </remarks>
        public MonitorResult AddAdmissibleMonitors(
            Marking m0,
            IEnumerable<Transition> uncontrollable,
            IEnumerable<Transition>? unobservable,
            params Gmec[] constraints) =>
            AddAdmissibleMonitors(m0, uncontrollable, unobservable, (IEnumerable<Gmec>)constraints);

        /// <summary>
        /// Transforms each constraint of the given sequence into an admissible one (Moody and Antsaklis, 2000)
        /// and synthesizes the corresponding place-invariant monitors from initial marking <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">The finite initial marking of the plant net. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="uncontrollable">
        /// Transitions the supervisor is forbidden to disable. Must not be <c>null</c> or contain <c>null</c> entries.
        /// </param>
        /// <param name="unobservable">
        /// Optional transitions whose firings the supervisor cannot observe. May be <c>null</c>; must not contain
        /// <c>null</c> entries.
        /// </param>
        /// <param name="constraints">
        /// The sequence of constraints to enforce. Must not be <c>null</c> or contain <c>null</c> entries.
        /// </param>
        /// <returns>
        /// A <see cref="MonitorResult"/> enforcing the transformed constraints, admissible with respect to
        /// <paramref name="uncontrollable"/> and <paramref name="unobservable"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/>, <paramref name="uncontrollable"/> or <paramref name="constraints"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a constraint is <c>null</c> or has a <c>null</c> weight dictionary, <paramref name="m0"/>
        /// contains <c>ω</c> or violates an original constraint, or a transition collection contains <c>null</c>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no admissible transformation exists for some constraint, or the transformation search was
        /// inconclusive (node limit exceeded).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a transformation or monitor quantity exceeds integer bounds.
        /// </exception>
        /// <remarks>
        /// See <see cref="AddAdmissibleMonitors(Marking, IEnumerable{Transition}, IEnumerable{Transition}?, Gmec[])"/>
        /// for details and limitations.
        /// </remarks>
        public MonitorResult AddAdmissibleMonitors(
            Marking m0,
            IEnumerable<Transition> uncontrollable,
            IEnumerable<Transition>? unobservable,
            IEnumerable<Gmec> constraints)
        {
            if (constraints is null) throw new ArgumentNullException(nameof(constraints));

            var constraintList = constraints.ToArray();
            for (int r = 0; r < constraintList.Length; r++)
                if (constraintList[r] is null)
                    throw new ArgumentException($"Constraint at index {r} is null.", nameof(constraints));

            var transformed = new Gmec[constraintList.Length];
            for (int r = 0; r < constraintList.Length; r++)
            {
                var res = MakeAdmissible(m0, constraintList[r], uncontrollable, unobservable);
                if (!res.IsFound)
                    throw new InvalidOperationException(
                        res.IsConclusive
                            ? $"No admissible transformation exists for constraint #{r} ({constraintList[r]})."
                            : $"The admissibility transformation for constraint #{r} ({constraintList[r]}) was inconclusive (node limit exceeded).");
                transformed[r] = res.AdmissibleConstraint!;
            }

            return AddMonitors(m0, transformed);
        }
    }
}
