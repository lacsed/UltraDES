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
    }
}
