#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.Optimization;
using UltraDES.PetriNets.Structural;

namespace UltraDES.PetriNets
{
    public partial class PetriNet
    {
        /// <summary>
        /// Computes the deterministically ordered pre-incidence (<c>Pre</c>), post-incidence (<c>Post</c>), and
        /// net incidence (<c>C = Post − Pre</c>) matrices of this Petri net.
        /// </summary>
        /// <returns>
        /// An <see cref="IncidenceMatrices"/> instance whose places and transitions are sorted by name using
        /// <see cref="StringComparer.Ordinal"/>.
        /// </returns>
        /// <exception cref="OverflowException">
        /// Thrown if any arc weight exceeds <see cref="int.MaxValue"/>.
        /// </exception>
        /// <remarks>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989. doi:10.1109/5.24143
        /// </remarks>
        public IncidenceMatrices Incidence()
        {
            var places = _places.OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray();
            var transitions = _transitions.OrderBy(t => t.ToString(), StringComparer.Ordinal).ToArray();

            var pre = new int[places.Length, transitions.Length];
            var post = new int[places.Length, transitions.Length];
            var c = new int[places.Length, transitions.Length];

            for (int i = 0; i < places.Length; i++)
            {
                var p = places[i];
                for (int j = 0; j < transitions.Length; j++)
                {
                    var t = transitions[j];
                    int preW = checked((int)Weight(p, t));
                    int postW = checked((int)Weight(t, p));
                    pre[i, j] = preW;
                    post[i, j] = postW;
                    c[i, j] = postW - preW;
                }
            }

            return new IncidenceMatrices(places, transitions, pre, post, c);
        }

        /// <summary>
        /// Computes the canonical minimal-support semipositive generating set of place invariants (P-invariants)
        /// <c>y ≥ 0, y ≠ 0</c> satisfying <c>y^T · C = 0</c>.
        /// </summary>
        /// <param name="maxRows">
        /// Maximum number of intermediate rows permitted during Farkas elimination before aborting. Defaults to
        /// <c>100_000</c>.
        /// </param>
        /// <returns>
        /// A deterministically ordered read-only list of canonical minimal-support <see cref="PlaceInvariant"/>
        /// instances. Each invariant is normalized by the greatest common divisor of its weights.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxRows"/> is less than or equal to zero.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the intermediate tableau exceeds <paramref name="maxRows"/> rows.
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a minimal-support invariant weight exceeds <see cref="int.MaxValue"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Uses the Farkas elimination algorithm of Martinez and Silva (1982) with minimal-support adjacency
        /// pruning (Colom and Silva, 1991). Arithmetic runs in checked <see cref="long"/> with greatest-common-divisor
        /// normalization and automatically falls back to arbitrary-precision <see cref="System.Numerics.BigInteger"/>
        /// on intermediate overflow.
        /// </para>
        /// <para>
        /// References:
        /// J. Martinez and M. Silva, "A simple and fast algorithm to obtain all invariants of a generalised Petri net",
        /// Informatik-Fachberichte 52, 301-310, 1982;
        /// J. M. Colom and M. Silva, "Convex geometry and semiflows in P/T nets", LNCS 483, 79-112, 1991;
        /// T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4), 541-580,
        /// 1989. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public IReadOnlyList<PlaceInvariant> PlaceInvariants(int maxRows = 100_000)
        {
            var inc = Incidence();
            var raw = StructuralFarkas.ComputeMinimalSemipositiveInvariants(inc.C, maxRows);
            var result = new PlaceInvariant[raw.Count];

            for (int r = 0; r < raw.Count; r++)
            {
                var vec = raw[r];
                var weights = new Dictionary<Place, int>();
                for (int i = 0; i < vec.Length; i++)
                {
                    if (vec[i] > 0)
                        weights[inc.Places[i]] = vec[i];
                }
                result[r] = new PlaceInvariant(weights);
            }

            return result;
        }

        /// <summary>
        /// Computes the canonical minimal-support semipositive generating set of transition invariants (T-invariants)
        /// <c>x ≥ 0, x ≠ 0</c> satisfying <c>C · x = 0</c>.
        /// </summary>
        /// <param name="maxRows">
        /// Maximum number of intermediate rows permitted during Farkas elimination before aborting. Defaults to
        /// <c>100_000</c>.
        /// </param>
        /// <returns>
        /// A deterministically ordered read-only list of canonical minimal-support <see cref="TransitionInvariant"/>
        /// instances. Each invariant is normalized by the greatest common divisor of its firing counts.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxRows"/> is less than or equal to zero.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the intermediate tableau exceeds <paramref name="maxRows"/> rows.
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when a minimal-support invariant firing count exceeds <see cref="int.MaxValue"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Applies the Farkas elimination algorithm of Martinez and Silva (1982) with minimal-support adjacency
        /// pruning (Colom and Silva, 1991) to the transposed incidence matrix <c>C^T</c>.
        /// </para>
        /// <para>
        /// References:
        /// J. Martinez and M. Silva, "A simple and fast algorithm to obtain all invariants of a generalised Petri net",
        /// Informatik-Fachberichte 52, 301-310, 1982;
        /// J. M. Colom and M. Silva, "Convex geometry and semiflows in P/T nets", LNCS 483, 79-112, 1991;
        /// T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4), 541-580,
        /// 1989. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public IReadOnlyList<TransitionInvariant> TransitionInvariants(int maxRows = 100_000)
        {
            var inc = Incidence();
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            var ct = new int[n, m];
            for (int i = 0; i < m; i++)
                for (int j = 0; j < n; j++)
                    ct[j, i] = inc.C[i, j];

            var raw = StructuralFarkas.ComputeMinimalSemipositiveInvariants(ct, maxRows);
            var result = new TransitionInvariant[raw.Count];

            for (int r = 0; r < raw.Count; r++)
            {
                var vec = raw[r];
                var weights = new Dictionary<Transition, int>();
                for (int j = 0; j < vec.Length; j++)
                {
                    if (vec[j] > 0)
                        weights[inc.Transitions[j]] = vec[j];
                }
                result[r] = new TransitionInvariant(weights);
            }

            return result;
        }

        /// <summary>
        /// Determines whether this Petri net is (strictly) conservative: there exists a strictly positive weight
        /// vector <c>y &gt; 0</c> such that <c>y^T · C = 0</c>.
        /// </summary>
        /// <returns><c>true</c> if the net is conservative; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// <para>
        /// Decided in polynomial time via exact rational linear programming by testing feasibility of
        /// <c>C^T (1 + z) = 0, z ≥ 0</c>, avoiding exponential invariant enumeration.
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§IV-D, Theorem 17). doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public bool IsConservative()
        {
            var inc = Incidence();
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            if (m == 0) return true;

            // Test ∃ z >= 0: C^T (1 + z) = 0  <=>  C^T z = -C^T 1
            var a = new StructuralRational[n, m];
            var b = new StructuralRational[n];
            for (int j = 0; j < n; j++)
            {
                long rowSum = 0;
                for (int i = 0; i < m; i++)
                {
                    int cij = inc.C[i, j];
                    a[j, i] = cij;
                    rowSum += cij;
                }
                b[j] = -rowSum;
            }

            return StructuralSimplex.IsFeasible(a, b);
        }

        /// <summary>
        /// Determines whether this Petri net is covered by place invariants (every place belongs to the support of
        /// at least one semipositive P-invariant).
        /// </summary>
        /// <returns><c>true</c> if every place is covered by some P-invariant; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Mathematically equivalent to <see cref="IsConservative"/>: a net is covered by semipositive P-invariants
        /// if and only if the sum of covering invariants forms a strictly positive P-invariant <c>y &gt; 0</c> with
        /// <c>y^T · C = 0</c> (Murata, 1989).
        /// </remarks>
        public bool IsCoveredByPlaceInvariants() => IsConservative();

        /// <summary>
        /// Determines whether this Petri net is (strictly) consistent: there exists a strictly positive firing-count
        /// vector <c>x &gt; 0</c> such that <c>C · x = 0</c>.
        /// </summary>
        /// <returns><c>true</c> if the net is consistent; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// <para>
        /// Decided via exact rational linear programming by testing feasibility of <c>C (1 + z) = 0, z ≥ 0</c>.
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§IV-D, Theorem 19). doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public bool IsConsistent()
        {
            var inc = Incidence();
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            if (n == 0) return true;

            // Test ∃ z >= 0: C (1 + z) = 0  <=>  C z = -C 1
            var a = new StructuralRational[m, n];
            var b = new StructuralRational[m];
            for (int i = 0; i < m; i++)
            {
                long rowSum = 0;
                for (int j = 0; j < n; j++)
                {
                    int cij = inc.C[i, j];
                    a[i, j] = cij;
                    rowSum += cij;
                }
                b[i] = -rowSum;
            }

            return StructuralSimplex.IsFeasible(a, b);
        }

        /// <summary>
        /// Determines whether this Petri net is covered by transition invariants (every transition belongs to the
        /// support of at least one semipositive T-invariant).
        /// </summary>
        /// <returns><c>true</c> if every transition is covered by some T-invariant; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Mathematically equivalent to <see cref="IsConsistent"/>: a net is covered by semipositive T-invariants
        /// if and only if there exists <c>x &gt; 0</c> with <c>C · x = 0</c> (Murata, 1989).
        /// </remarks>
        public bool IsCoveredByTransitionInvariants() => IsConsistent();

        /// <summary>
        /// Determines whether this Petri net is structurally bounded (bounded for every finite initial marking):
        /// there exists a strictly positive vector <c>y &gt; 0</c> such that <c>y^T · C ≤ 0</c>.
        /// </summary>
        /// <returns><c>true</c> if the net is structurally bounded; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// <para>
        /// Decided via exact rational linear programming by testing feasibility of
        /// <c>C^T (1 + z) + s = 0, z ≥ 0, s ≥ 0</c>.
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§IV-D, Theorem 16). doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public bool IsStructurallyBounded()
        {
            var inc = Incidence();
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            if (m == 0) return true;

            // Test ∃ z >= 0, s >= 0: C^T (1 + z) + s = 0  <=>  C^T z + s = -C^T 1
            var a = new StructuralRational[n, m + n];
            var b = new StructuralRational[n];
            for (int j = 0; j < n; j++)
            {
                long rowSum = 0;
                for (int i = 0; i < m; i++)
                {
                    int cij = inc.C[i, j];
                    a[j, i] = cij;
                    rowSum += cij;
                }
                a[j, m + j] = StructuralRational.One;
                b[j] = -rowSum;
            }

            return StructuralSimplex.IsFeasible(a, b);
        }

        /// <summary>
        /// Determines whether this Petri net is (strictly) repetitive: there exists a strictly positive vector
        /// <c>x &gt; 0</c> such that <c>C · x ≥ 0</c>, meaning there exists an initial marking from which every
        /// transition can fire infinitely often.
        /// </summary>
        /// <returns><c>true</c> if the net is repetitive; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// <para>
        /// Decided via exact rational linear programming by testing feasibility of
        /// <c>C (1 + z) − s = 0, z ≥ 0, s ≥ 0</c>.
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§IV-D, Theorem 18). doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public bool IsRepetitive()
        {
            var inc = Incidence();
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            if (n == 0) return true;

            // Test ∃ z >= 0, s >= 0: C (1 + z) - s = 0  <=>  C z - s = -C 1
            var a = new StructuralRational[m, n + m];
            var b = new StructuralRational[m];
            for (int i = 0; i < m; i++)
            {
                long rowSum = 0;
                for (int j = 0; j < n; j++)
                {
                    int cij = inc.C[i, j];
                    a[i, j] = cij;
                    rowSum += cij;
                }
                a[i, n + i] = StructuralRational.MinusOne;
                b[i] = -rowSum;
            }

            return StructuralSimplex.IsFeasible(a, b);
        }

        /// <summary>
        /// Enumerates all minimal siphons of this Petri net: inclusion-minimal non-empty subsets of places
        /// <c>S ⊆ P</c> satisfying <c>•S ⊆ S•</c>.
        /// </summary>
        /// <param name="maxSiphons">
        /// Maximum number of minimal siphons to collect before throwing an exception. Defaults to <c>100_000</c>.
        /// </param>
        /// <returns>
        /// A deterministically ordered read-only list of minimal siphons, each sorted by place name
        /// (<see cref="StringComparer.Ordinal"/>).
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxSiphons"/> is less than or equal to zero.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the number of minimal siphons exceeds <paramref name="maxSiphons"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Uses the problem-partitioning algorithm of Cordone, Ferrarini, and Piroddi (2005) with maximal-siphon
        /// reduction, unit propagation, and global minimality filtering.
        /// </para>
        /// <para>
        /// References:
        /// R. Cordone, L. Ferrarini, and L. Piroddi, "Enumeration algorithms for minimal siphons in Petri nets
        /// based on place constraints", IEEE Transactions on Systems, Man, and Cybernetics—Part A 35(6), 844-856,
        /// 2005. doi:10.1109/TSMCA.2005.851292;
        /// T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4), 541-580,
        /// 1989. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public IReadOnlyList<IReadOnlyCollection<Place>> MinimalSiphons(int maxSiphons = 100_000)
        {
            var inc = Incidence();
            return StructuralSiphons.FindMinimalSiphons(inc, reversed: false, maxSiphons);
        }

        /// <summary>
        /// Enumerates all minimal traps of this Petri net: inclusion-minimal non-empty subsets of places
        /// <c>Q ⊆ P</c> satisfying <c>Q• ⊆ •Q</c>.
        /// </summary>
        /// <param name="maxTraps">
        /// Maximum number of minimal traps to collect before throwing an exception. Defaults to <c>100_000</c>.
        /// </param>
        /// <returns>
        /// A deterministically ordered read-only list of minimal traps, each sorted by place name
        /// (<see cref="StringComparer.Ordinal"/>).
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxTraps"/> is less than or equal to zero.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the number of minimal traps exceeds <paramref name="maxTraps"/>.
        /// </exception>
        /// <remarks>
        /// Computed by duality as the minimal siphons of the reversed net (swapping pre- and post-incidence
        /// relations; Cordone, Ferrarini, and Piroddi, 2005; Murata, 1989).
        /// </remarks>
        public IReadOnlyList<IReadOnlyCollection<Place>> MinimalTraps(int maxTraps = 100_000)
        {
            var inc = Incidence();
            return StructuralSiphons.FindMinimalSiphons(inc, reversed: true, maxTraps);
        }

        /// <summary>
        /// Returns all minimal siphons of this Petri net that are empty (contain zero tokens in every place) at
        /// marking <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The marking to inspect. Must not be <c>null</c>.</param>
        /// <returns>
        /// A deterministically ordered read-only list of minimal siphons whose places all carry <c>0</c> tokens at
        /// <paramref name="marking"/>. Places marked with <c>ω</c> (<c>null</c>) are treated as non-empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Once a siphon becomes empty it remains permanently empty under all firing sequences, so every transition
        /// in its postset is permanently dead (Murata, 1989).
        /// </remarks>
        public IReadOnlyList<IReadOnlyCollection<Place>> EmptySiphons(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));

            var siphons = MinimalSiphons();
            var empty = new List<IReadOnlyCollection<Place>>();
            foreach (var siphon in siphons)
            {
                bool isEmpty = true;
                foreach (var p in siphon)
                {
                    var tokens = marking[p];
                    if (!tokens.HasValue || tokens.Value > 0u)
                    {
                        isEmpty = false;
                        break;
                    }
                }
                if (isEmpty)
                    empty.Add(siphon);
            }

            return empty;
        }

        /// <summary>
        /// Checks Commoner's siphon-trap property at marking <paramref name="marking"/>: every non-empty siphon
        /// contains a trap that is marked (has at least one token) at <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The initial or reference marking. Must not be <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if every minimal siphon contains a marked maximal trap at <paramref name="marking"/>
        /// (including vacuously when the net has no siphons); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <c>null</c>.</exception>
        /// <remarks>
        /// <para>
        /// Evaluated by enumerating all minimal siphons via <see cref="MinimalSiphons(int)"/> and computing the
        /// unique maximal trap contained inside each minimal siphon; a siphon contains a marked trap if and only if
        /// its maximal contained trap is marked.
        /// </para>
        /// <para>
        /// For ordinary Petri nets, Commoner's property guarantees deadlock-freedom; for free-choice (and extended
        /// free-choice) nets it is both necessary and sufficient for liveness (Commoner's Theorem; Desel and
        /// Esparza, 1995, Theorem 4.21). For weighted (non-ordinary) nets, a marked trap is not guaranteed to remain
        /// marked under firing when token counts fall below arc weights.
        /// </para>
        /// <para>
        /// Reference: J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995
        /// (Theorem 4.21); T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE
        /// 77(4), 541-580, 1989. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public bool IsCommonerSatisfied(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            var inc = Incidence();
            return StructuralSiphons.IsCommonerSatisfied(inc, marking, maxSiphons: 100_000);
        }

        private const int DefaultStateEquationMaxNodes = 10_000;

        /// <summary>
        /// Decides whether there exists a non-negative integer firing-count vector <c>x ∈ ℕ^|T|</c> satisfying the
        /// Petri net state equation <c>target = m0 + C · x</c>, using a default branch-and-bound node budget of
        /// <c>10_000</c>.
        /// </summary>
        /// <param name="m0">The initial finite marking. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="target">The target finite marking. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <returns>
        /// A <see cref="StateEquationResult"/> indicating feasibility, conclusiveness, and a witness firing-count
        /// vector when feasible.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/> or <paramref name="target"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> or <paramref name="target"/> contains <c>ω</c> (<c>null</c>).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown if a witness firing count exceeds <see cref="int.MaxValue"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Feasibility of the state equation is a <em>necessary</em>, but in general <em>not sufficient</em>,
        /// condition for reachability of <paramref name="target"/> from <paramref name="m0"/> (Murata, 1989, §VI-B).
        /// Conversely, a conclusive infeasible result (<see cref="StateEquationResult.IsFeasible"/> is <c>false</c>
        /// and <see cref="StateEquationResult.IsConclusive"/> is <c>true</c>) proves that <paramref name="target"/>
        /// is unreachable from <paramref name="m0"/>.
        /// </para>
        /// <para>
        /// Solved via an exact internal integer linear program (Hermite normal form Diophantine pre-check, root
        /// Gomory fractional cuts, and best-first branch-and-bound backed by exact rational Simplex).
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§VI-B). doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public StateEquationResult SatisfiesStateEquation(Marking m0, Marking target) =>
            SatisfiesStateEquation(m0, target, DefaultStateEquationMaxNodes);

        /// <summary>
        /// Decides whether there exists a non-negative integer firing-count vector <c>x ∈ ℕ^|T|</c> satisfying the
        /// Petri net state equation <c>target = m0 + C · x</c>, exploring at most <paramref name="maxNodes"/>
        /// branch-and-bound nodes.
        /// </summary>
        /// <param name="m0">The initial finite marking. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="target">The target finite marking. Must not be <c>null</c> or contain <c>ω</c>.</param>
        /// <param name="maxNodes">Maximum number of branch-and-bound nodes to explore. Must be positive.</param>
        /// <returns>
        /// A <see cref="StateEquationResult"/> whose <see cref="StateEquationResult.IsConclusive"/> is <c>false</c>
        /// if <paramref name="maxNodes"/> is exhausted before deciding feasibility.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/> or <paramref name="target"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxNodes"/> is less than or equal to zero.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> or <paramref name="target"/> contains <c>ω</c> (<c>null</c>).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown if a witness firing count exceeds <see cref="int.MaxValue"/>.
        /// </exception>
        /// <remarks>
        /// Feasibility of the state equation is necessary, not sufficient, for reachability; conclusive infeasibility
        /// proves unreachability (Murata, 1989, §VI-B).
        /// </remarks>
        public StateEquationResult SatisfiesStateEquation(Marking m0, Marking target, int maxNodes)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            if (target is null) throw new ArgumentNullException(nameof(target));
            if (maxNodes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxNodes), "Node limit must be positive.");

            ValidateFiniteMarking(m0, nameof(m0));
            ValidateFiniteMarking(target, nameof(target));

            var inc = Incidence();
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;

            // Any place present in m0 or target that does not belong to this net cannot change tokens.
            foreach (var (p, v) in m0.Values)
            {
                if (!_places.Contains(p) && v != target[p])
                    return new StateEquationResult(IsFeasible: false, IsConclusive: true, FiringCountVector: null);
            }
            foreach (var (p, v) in target.Values)
            {
                if (!_places.Contains(p) && v != m0[p])
                    return new StateEquationResult(IsFeasible: false, IsConclusive: true, FiringCountVector: null);
            }

            var rhs = new long[m];
            for (int i = 0; i < m; i++)
            {
                var p = inc.Places[i];
                var m0Val = m0[p];
                var tVal = target[p];
                if (!m0Val.HasValue)
                    throw new ArgumentException($"Initial marking contains ω at place '{p}'.", nameof(m0));
                if (!tVal.HasValue)
                    throw new ArgumentException($"Target marking contains ω at place '{p}'.", nameof(target));
                rhs[i] = (long)tVal.Value - (long)m0Val.Value;
            }

            var ilpResult = StructuralIlpSolver.SolveNonNegativeIntegerEquality(inc.C, rhs, maxNodes);
            switch (ilpResult.Status)
            {
                case StructuralIlpStatus.Feasible:
                {
                    var vector = new Dictionary<Transition, int>(n);
                    var sol = ilpResult.Solution!;
                    for (int j = 0; j < n; j++)
                    {
                        if (sol[j] > int.MaxValue)
                            throw new OverflowException($"Firing count for transition '{inc.Transitions[j]}' exceeds Int32.MaxValue.");
                        vector[inc.Transitions[j]] = (int)sol[j];
                    }
                    return new StateEquationResult(IsFeasible: true, IsConclusive: true, FiringCountVector: vector);
                }

                case StructuralIlpStatus.Infeasible:
                    return new StateEquationResult(IsFeasible: false, IsConclusive: true, FiringCountVector: null);

                default:
                    return new StateEquationResult(IsFeasible: false, IsConclusive: false, FiringCountVector: null);
            }
        }

        private static void ValidateFiniteMarking(Marking marking, string paramName)
        {
            foreach (var (p, val) in marking.Values)
            {
                if (!val.HasValue)
                    throw new ArgumentException($"Marking contains ω at place '{p}', which is not supported by the state equation.", paramName);
            }
        }

        /// <summary>
        /// Determines whether this Petri net is ordinary: every positively weighted arc has weight equal to <c>1</c>.
        /// </summary>
        /// <returns><c>true</c> if every positively weighted arc has weight <c>1</c>; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§II, §IV-A). doi:10.1109/5.24143
        /// </remarks>
        public bool IsOrdinary()
        {
            foreach (var (x, y) in Arcs)
            {
                uint w = Weight(x, y);
                if (w > 1u) return false;
            }
            return true;
        }

        /// <summary>
        /// Determines whether this Petri net is pure (self-loop free): no place <c>p</c> and transition <c>t</c>
        /// have both a positively weighted input arc <c>(p, t)</c> and a positively weighted output arc <c>(t, p)</c>.
        /// </summary>
        /// <returns><c>true</c> if the net contains no self-loops; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Does not require the net to be ordinary. Reference: T. Murata, "Petri nets: Properties, analysis and
        /// applications", Proceedings of the IEEE 77(4), 541-580, 1989 (§II). doi:10.1109/5.24143
        /// </remarks>
        public bool IsPure()
        {
            foreach (var p in _places)
            {
                foreach (var t in _transitions)
                {
                    if (Weight(p, t) > 0u && Weight(t, p) > 0u)
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Determines whether this Petri net is a state machine (S-net): an <em>ordinary</em> net in which every
        /// transition has exactly one input place and exactly one output place (<c>|•t| = |t•| = 1</c>).
        /// </summary>
        /// <returns><c>true</c> if the net is an ordinary state machine; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Requires <see cref="IsOrdinary"/>. References: T. Murata, Proc. IEEE 77(4), 1989 (§IV-A);
        /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995.
        /// </remarks>
        public bool IsStateMachine()
        {
            var inc = Incidence();
            return IsOrdinaryFromIncidence(inc) && IsStateMachineCore(inc);
        }

        /// <summary>
        /// Determines whether this Petri net is a marked graph (T-net / event graph): an <em>ordinary</em> net in
        /// which every place has exactly one input transition and exactly one output transition (<c>|•p| = |p•| = 1</c>).
        /// </summary>
        /// <returns><c>true</c> if the net is an ordinary marked graph; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Requires <see cref="IsOrdinary"/>. References: T. Murata, Proc. IEEE 77(4), 1989 (§IV-A);
        /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995.
        /// </remarks>
        public bool IsMarkedGraph()
        {
            var inc = Incidence();
            return IsOrdinaryFromIncidence(inc) && IsMarkedGraphCore(inc);
        }

        /// <summary>
        /// Determines whether this Petri net is a free-choice (FC) net: an <em>ordinary</em> net in which for every
        /// place <c>p</c> with <c>|p•| &gt; 1</c>, <c>•(p•) = {p}</c> (equivalently, every arc <c>(p, t)</c>
        /// satisfies <c>p• = {t}</c> or <c>•t = {p}</c>).
        /// </summary>
        /// <returns><c>true</c> if the net is an ordinary free-choice net; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Requires <see cref="IsOrdinary"/>. References: T. Murata, Proc. IEEE 77(4), 1989 (§IV-A);
        /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995.
        /// </remarks>
        public bool IsFreeChoice()
        {
            var inc = Incidence();
            return IsOrdinaryFromIncidence(inc) && IsFreeChoiceCore(inc);
        }

        /// <summary>
        /// Determines whether this Petri net is an extended free-choice (EFC) net: an <em>ordinary</em> net in
        /// which for all places <c>p1, p2</c>, <c>p1• ∩ p2• ≠ ∅ ⇒ p1• = p2•</c>.
        /// </summary>
        /// <returns><c>true</c> if the net is an ordinary extended free-choice net; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Requires <see cref="IsOrdinary"/>. References: T. Murata, Proc. IEEE 77(4), 1989 (§IV-A);
        /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995 (Def. 2.2).
        /// </remarks>
        public bool IsExtendedFreeChoice()
        {
            var inc = Incidence();
            return IsOrdinaryFromIncidence(inc) && IsExtendedFreeChoiceCore(inc);
        }

        /// <summary>
        /// Determines whether this Petri net is an asymmetric-choice (AC / simple) net: an <em>ordinary</em> net in
        /// which for all places <c>p1, p2</c>, <c>p1• ∩ p2• ≠ ∅ ⇒ p1• ⊆ p2•</c> or <c>p2• ⊆ p1•</c>.
        /// </summary>
        /// <returns><c>true</c> if the net is an ordinary asymmetric-choice net; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Requires <see cref="IsOrdinary"/>. References: T. Murata, Proc. IEEE 77(4), 1989 (§IV-A);
        /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995.
        /// </remarks>
        public bool IsAsymmetricChoice()
        {
            var inc = Incidence();
            return IsOrdinaryFromIncidence(inc) && IsAsymmetricChoiceCore(inc);
        }

        /// <summary>
        /// Computes all structural <see cref="NetClass"/> flags that apply to this Petri net.
        /// </summary>
        /// <returns>
        /// A bitwise combination of <see cref="NetClass"/> flags describing the structural subclasses and
        /// conservation/consistency properties of this net.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <see cref="NetClass.StateMachine"/>, <see cref="NetClass.MarkedGraph"/>, <see cref="NetClass.FreeChoice"/>,
        /// <see cref="NetClass.ExtendedFreeChoice"/>, and <see cref="NetClass.AsymmetricChoice"/> are set only when
        /// <see cref="NetClass.Ordinary"/> holds.
        /// </para>
        /// <para>
        /// References: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
        /// 541-580, 1989 (§IV-A, §IV-D). doi:10.1109/5.24143;
        /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995.
        /// </para>
        /// </remarks>
        public NetClass Classify()
        {
            var inc = Incidence();
            var cls = NetClass.None;

            bool ordinary = IsOrdinaryFromIncidence(inc);
            if (ordinary) cls |= NetClass.Ordinary;
            if (IsPureFromIncidence(inc)) cls |= NetClass.Pure;

            if (ordinary)
            {
                if (IsStateMachineCore(inc)) cls |= NetClass.StateMachine;
                if (IsMarkedGraphCore(inc)) cls |= NetClass.MarkedGraph;
                if (IsFreeChoiceCore(inc)) cls |= NetClass.FreeChoice;
                if (IsExtendedFreeChoiceCore(inc)) cls |= NetClass.ExtendedFreeChoice;
                if (IsAsymmetricChoiceCore(inc)) cls |= NetClass.AsymmetricChoice;
            }

            if (IsConservative()) cls |= NetClass.Conservative;
            if (IsConsistent()) cls |= NetClass.Consistent;

            return cls;
        }

        private static bool IsOrdinaryFromIncidence(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            for (int i = 0; i < m; i++)
                for (int j = 0; j < n; j++)
                    if (inc.Pre[i, j] > 1 || inc.Post[i, j] > 1)
                        return false;
            return true;
        }

        private static bool IsPureFromIncidence(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            for (int i = 0; i < m; i++)
                for (int j = 0; j < n; j++)
                    if (inc.Pre[i, j] > 0 && inc.Post[i, j] > 0)
                        return false;
            return true;
        }

        private static bool IsStateMachineCore(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            for (int j = 0; j < n; j++)
            {
                int inPlaces = 0, outPlaces = 0;
                for (int i = 0; i < m; i++)
                {
                    if (inc.Pre[i, j] > 0) inPlaces++;
                    if (inc.Post[i, j] > 0) outPlaces++;
                }
                if (inPlaces != 1 || outPlaces != 1) return false;
            }
            return true;
        }

        private static bool IsMarkedGraphCore(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            for (int i = 0; i < m; i++)
            {
                int inTrans = 0, outTrans = 0;
                for (int j = 0; j < n; j++)
                {
                    if (inc.Post[i, j] > 0) inTrans++;
                    if (inc.Pre[i, j] > 0) outTrans++;
                }
                if (inTrans != 1 || outTrans != 1) return false;
            }
            return true;
        }

        private static bool IsFreeChoiceCore(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;

            var transInDegree = new int[n];
            for (int j = 0; j < n; j++)
            {
                int cnt = 0;
                for (int i = 0; i < m; i++)
                    if (inc.Pre[i, j] > 0) cnt++;
                transInDegree[j] = cnt;
            }

            for (int i = 0; i < m; i++)
            {
                int outDegree = 0;
                for (int j = 0; j < n; j++)
                    if (inc.Pre[i, j] > 0) outDegree++;

                if (outDegree > 1)
                {
                    for (int j = 0; j < n; j++)
                    {
                        if (inc.Pre[i, j] > 0 && transInDegree[j] != 1)
                            return false;
                    }
                }
            }
            return true;
        }

        private static bool IsExtendedFreeChoiceCore(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;

            for (int i = 0; i < m; i++)
            {
                for (int k = i + 1; k < m; k++)
                {
                    bool shares = false;
                    bool identical = true;
                    for (int j = 0; j < n; j++)
                    {
                        bool a = inc.Pre[i, j] > 0;
                        bool b = inc.Pre[k, j] > 0;
                        if (a && b) shares = true;
                        if (a != b) identical = false;
                    }
                    if (shares && !identical) return false;
                }
            }
            return true;
        }

        private static bool IsAsymmetricChoiceCore(IncidenceMatrices inc)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;

            for (int i = 0; i < m; i++)
            {
                for (int k = i + 1; k < m; k++)
                {
                    bool shares = false;
                    bool iSubsetK = true;
                    bool kSubsetI = true;
                    for (int j = 0; j < n; j++)
                    {
                        bool a = inc.Pre[i, j] > 0;
                        bool b = inc.Pre[k, j] > 0;
                        if (a && b) shares = true;
                        if (a && !b) iSubsetK = false;
                        if (b && !a) kSubsetI = false;
                    }
                    if (shares && !iSubsetK && !kSubsetI) return false;
                }
            }
            return true;
        }
    }
}
