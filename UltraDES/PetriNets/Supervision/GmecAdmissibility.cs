#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.Optimization;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the outcome of the admissible constraint transformation of Moody and Antsaklis applied to a
    /// single Generalized Mutual Exclusion Constraint (<see cref="Gmec"/>) <c>L · M ≤ b</c> via
    /// <see cref="PetriNet.MakeAdmissible(Marking, Gmec, IEnumerable{Transition}, IEnumerable{Transition}?, int)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <see cref="IsFound"/> is <c>true</c>, the transformed constraint <see cref="AdmissibleConstraint"/>
    /// <c>L' · M ≤ b'</c> with <c>L' = R1 + R2 · L</c> and <c>b' = R2 · (b + 1) − 1</c> satisfies:
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>L' · D_uc ≤ 0</c>: the monitor never needs to inhibit an uncontrollable transition;</description></item>
    /// <item><description><c>L' · D_uo = 0</c>: the monitor is never connected to an unobservable transition;</description></item>
    /// <item><description><c>L' · M0 ≤ b'</c>: the initial marking satisfies the transformed constraint.</description></item>
    /// </list>
    /// <para>
    /// Because <c>R1 ≥ 0</c> and <c>R2 ≥ 1</c>, every marking satisfying <c>L' · M ≤ b'</c> also satisfies the
    /// original <c>L · M ≤ b</c>: <c>R2 · L · M ≤ L' · M ≤ R2 · (b + 1) − 1</c> implies
    /// <c>L · M ≤ b + (R2 − 1) / R2 &lt; b + 1</c>, hence <c>L · M ≤ b</c> for integer markings. The transformed
    /// constraint is therefore at least as restrictive as the original one, but in general <em>more restrictive
    /// than the maximally permissive supervisor</em>, and an admissible transformation <em>may not exist</em>
    /// (in which case <see cref="IsFound"/> is <c>false</c>).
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
    public sealed class AdmissibleGmecResult
    {
        private readonly PetriNet _net;
        private readonly Marking _m0;

        /// <summary>
        /// Initializes a new <see cref="AdmissibleGmecResult"/>. Instances are produced by
        /// <see cref="PetriNet.MakeAdmissible(Marking, Gmec, IEnumerable{Transition}, IEnumerable{Transition}?, int)"/>.
        /// </summary>
        /// <param name="net">The plant net the constraint was transformed on.</param>
        /// <param name="m0">The plant initial marking used for the transformation.</param>
        /// <param name="originalConstraint">The original constraint <c>L · M ≤ b</c>.</param>
        /// <param name="isFound">Whether an admissible transformation was found.</param>
        /// <param name="isConclusive">Whether the search was conclusive (no solver node limit hit).</param>
        /// <param name="admissibleConstraint">The transformed constraint, or <c>null</c> when not found.</param>
        /// <param name="r1">The non-negative integer row vector <c>R1</c> (non-zero entries only).</param>
        /// <param name="r2">The positive integer factor <c>R2</c>, or <c>0</c> when not found.</param>
        internal AdmissibleGmecResult(
            PetriNet net,
            Marking m0,
            Gmec originalConstraint,
            bool isFound,
            bool isConclusive,
            Gmec? admissibleConstraint,
            IReadOnlyDictionary<Place, int> r1,
            int r2)
        {
            _net = net;
            _m0 = m0;
            OriginalConstraint = originalConstraint;
            IsFound = isFound;
            IsConclusive = isConclusive;
            AdmissibleConstraint = admissibleConstraint;
            R1 = r1;
            R2 = r2;
        }

        /// <summary>
        /// Gets a value indicating whether an admissible constraint transformation was found.
        /// </summary>
        /// <value>
        /// <c>true</c> if <see cref="AdmissibleConstraint"/> is an admissible constraint implying the original one;
        /// <c>false</c> if no transformation exists or the solver node limit was reached (see <see cref="IsConclusive"/>).
        /// </value>
        public bool IsFound { get; }

        /// <summary>
        /// Gets a value indicating whether the transformation search was conclusive.
        /// </summary>
        /// <value>
        /// <c>true</c> if the solver proved existence or non-existence of an admissible transformation;
        /// <c>false</c> if the branch-and-bound node limit was exhausted before deciding, in which case
        /// <see cref="IsFound"/> is <c>false</c> but a transformation may still exist.
        /// </value>
        public bool IsConclusive { get; }

        /// <summary>
        /// Gets the original constraint <c>L · M ≤ b</c> that was submitted for transformation.
        /// </summary>
        public Gmec OriginalConstraint { get; }

        /// <summary>
        /// Gets the transformed admissible constraint <c>L' · M ≤ b'</c> with <c>L' = R1 + R2 · L</c> and
        /// <c>b' = R2 · (b + 1) − 1</c>, or <c>null</c> when <see cref="IsFound"/> is <c>false</c>.
        /// </summary>
        /// <value>
        /// The admissible constraint, equal to <see cref="OriginalConstraint"/> when the original constraint was
        /// already admissible; otherwise <c>null</c>.
        /// </value>
        public Gmec? AdmissibleConstraint { get; }

        /// <summary>
        /// Gets the non-negative integer row vector <c>R1</c> of the transformation <c>L' = R1 + R2 · L</c>,
        /// restricted to its non-zero entries (places absent from this dictionary have weight <c>0</c>).
        /// </summary>
        /// <value>
        /// The <c>R1</c> weights when <see cref="IsFound"/> is <c>true</c> (empty when <c>R1 = 0</c>);
        /// an empty dictionary otherwise.
        /// </value>
        public IReadOnlyDictionary<Place, int> R1 { get; }

        /// <summary>
        /// Gets the positive integer factor <c>R2</c> of the transformation <c>L' = R1 + R2 · L</c>,
        /// <c>b' = R2 · (b + 1) − 1</c>.
        /// </summary>
        /// <value>
        /// For a single constraint the positive diagonal matrix <c>R2</c> of Moody and Antsaklis reduces to this
        /// scalar factor (<c>≥ 1</c> when <see cref="IsFound"/> is <c>true</c>; <c>0</c> otherwise). The solver
        /// prefers <c>R2 = 1</c>.
        /// </value>
        public int R2 { get; }

        /// <summary>
        /// Synthesizes the place-invariant (monitor) supervisor enforcing <see cref="AdmissibleConstraint"/> on the
        /// plant net and initial marking used for the transformation, via
        /// <see cref="PetriNet.AddMonitors(Marking, Gmec[])"/>.
        /// </summary>
        /// <returns>
        /// A <see cref="MonitorResult"/> whose monitors are admissible with respect to the uncontrollable and
        /// unobservable transitions passed to
        /// <see cref="PetriNet.MakeAdmissible(Marking, Gmec, IEnumerable{Transition}, IEnumerable{Transition}?, int)"/>,
        /// and whose enforced constraint implies the original one on every reachable marking.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <see cref="IsFound"/> is <c>false</c> (no admissible transformation was found).
        /// </exception>
        /// <remarks>
        /// The resulting supervisor is generally more restrictive than the maximally permissive supervisor
        /// (Moody and Antsaklis, 2000). The pure-net assumption of <see cref="PetriNet.AddMonitors(Marking, Gmec[])"/>
        /// applies: equal-weight self-loops of the plant are invisible to the incidence matrix.
        /// </remarks>
        public MonitorResult Supervise()
        {
            if (!IsFound || AdmissibleConstraint is null)
                throw new InvalidOperationException(
                    "No admissible constraint transformation was found; Supervise() requires IsFound == true.");

            return _net.AddMonitors(_m0, AdmissibleConstraint);
        }

        /// <summary>
        /// Formats the outcome, showing the original and transformed constraints and the factor <c>R2</c>.
        /// </summary>
        /// <returns>A human-readable description of the transformation result.</returns>
        public override string ToString()
        {
            if (!IsConclusive) return "Inconclusive (node limit exceeded)";
            if (!IsFound || AdmissibleConstraint is null) return "No admissible transformation exists";
            return $"{OriginalConstraint} -> {AdmissibleConstraint} (R2 = {R2})";
        }
    }

    /// <summary>
    /// Builds and solves the exact integer linear program searching the admissible constraint transformation
    /// <c>L' = R1 + R2 · L</c>, <c>b' = R2 · (b + 1) − 1</c> of Moody and Antsaklis (2000, §IV) for a single GMEC.
    /// </summary>
    internal static class GmecAdmissibilitySolver
    {
        /// <summary>
        /// Searches for <c>R1 ∈ N^n</c> and an integer <c>R2 ≥ 1</c> such that <c>(R1 + R2 · L) · C_uc ≤ 0</c>,
        /// <c>(R1 + R2 · L) · C_uo = 0</c> and <c>(R1 + R2 · L) · M0 ≤ R2 · (b + 1) − 1</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Substituting <c>s = R2 − 1 ≥ 0</c>, the conditions become the non-negative integer equality system
        /// (one slack variable per inequality):
        /// </para>
        /// <list type="bullet">
        /// <item><description>uncontrollable-only column <c>j</c>: <c>C[:, j] · R1 + (L · C[:, j]) · s + u_j = −(L · C[:, j])</c>;</description></item>
        /// <item><description>unobservable column <c>j</c>: <c>C[:, j] · R1 + (L · C[:, j]) · s = −(L · C[:, j])</c> (equality implies the uncontrollable inequality when both apply);</description></item>
        /// <item><description>initial marking: <c>M0 · R1 + (L · M0 − b − 1) · s + v = b − L · M0</c>.</description></item>
        /// </list>
        /// <para>
        /// The internal branch-and-bound ILP solver minimizes the sum of all variables (the <c>R1</c> entries,
        /// <c>s</c> and the slacks), which prefers <c>R2 = 1</c> and small transformation weights. The objective is
        /// a heuristic for a compact transformation, not for maximal permissiveness.
        /// </para>
        /// </remarks>
        internal static AdmissibleGmecResult Solve(
            PetriNet net,
            Marking m0,
            Gmec constraint,
            HashSet<Transition> uncontrollable,
            HashSet<Transition> unobservable,
            int maxNodes)
        {
            var inc = net.Incidence();
            int n = inc.Places.Count;
            int m = inc.Transitions.Count;

            var l = new long[n];
            for (int i = 0; i < n; i++)
                l[i] = constraint.L.TryGetValue(inc.Places[i], out int w) ? w : 0;

            // L · M0 over all constrained places, including places without arcs whose tokens never change.
            long lm0 = 0;
            foreach (var kvp in constraint.L)
            {
                if (kvp.Value == 0) continue;
                lm0 = checked(lm0 + (long)kvp.Value * m0[kvp.Key]!.Value);
            }

            var lc = new long[m];
            for (int j = 0; j < m; j++)
            {
                long sum = 0;
                for (int i = 0; i < n; i++)
                    if (l[i] != 0 && inc.C[i, j] != 0)
                        sum = checked(sum + l[i] * inc.C[i, j]);
                lc[j] = sum;
            }

            var emptyR1 = new Dictionary<Place, int>();

            // If M0 violates the original constraint, no transformation exists: R1 >= 0 and R2 >= 1 give
            // L' · M0 >= R2 · L · M0 >= R2 · (b + 1) > R2 · (b + 1) - 1 = b'.
            if (lm0 > constraint.B)
                return new AdmissibleGmecResult(net, m0, constraint, false, true, null, emptyR1, 0);

            bool alreadyAdmissible = true;
            for (int j = 0; j < m; j++)
            {
                var t = inc.Transitions[j];
                if (unobservable.Contains(t))
                {
                    if (lc[j] != 0)
                    {
                        alreadyAdmissible = false;
                        break;
                    }
                }
                else if (uncontrollable.Contains(t) && lc[j] > 0)
                {
                    alreadyAdmissible = false;
                    break;
                }
            }

            if (alreadyAdmissible)
                return new AdmissibleGmecResult(net, m0, constraint, true, true, constraint, emptyR1, 1);

            // Variable layout: R1[0..n-1], s = R2 - 1 at column n, one slack per uncontrollable-only
            // inequality, and the initial-marking slack v in the last column.
            int ucOnlyCount = 0;
            int rowCount = 1; // initial-marking row
            for (int j = 0; j < m; j++)
            {
                var t = inc.Transitions[j];
                bool uc = uncontrollable.Contains(t);
                bool uo = unobservable.Contains(t);
                if (uc || uo) rowCount++;
                if (uc && !uo) ucOnlyCount++;
            }

            int sCol = n;
            int vCol = n + 1 + ucOnlyCount;
            int numVars = vCol + 1;

            var a = new int[rowCount, numVars];
            var rhs = new long[rowCount];

            int row = 0;
            int slackCol = n + 1;
            for (int j = 0; j < m; j++)
            {
                var t = inc.Transitions[j];
                bool uc = uncontrollable.Contains(t);
                bool uo = unobservable.Contains(t);
                if (!uc && !uo) continue;

                for (int i = 0; i < n; i++)
                    a[row, i] = inc.C[i, j];
                a[row, sCol] = checked((int)lc[j]);
                rhs[row] = checked(-lc[j]);
                if (!uo)
                {
                    a[row, slackCol] = 1;
                    slackCol++;
                }
                row++;
            }

            // R1 · M0 + R2 · (L · M0 - b - 1) <= -1, i.e. M0 · R1 + (L · M0 - b - 1) · s + v = b - L · M0.
            for (int i = 0; i < n; i++)
                a[row, i] = checked((int)m0[inc.Places[i]]!.Value);
            a[row, sCol] = checked((int)(lm0 - constraint.B - 1));
            a[row, vCol] = 1;
            rhs[row] = checked((long)constraint.B - lm0);

            var ilp = StructuralIlpSolver.SolveNonNegativeIntegerEquality(a, rhs, maxNodes);
            if (ilp.Status != StructuralIlpStatus.Feasible)
                return new AdmissibleGmecResult(
                    net, m0, constraint, false, ilp.Status == StructuralIlpStatus.Infeasible, null, emptyR1, 0);

            var sol = ilp.Solution!;
            var r1 = new Dictionary<Place, int>();
            for (int i = 0; i < n; i++)
            {
                if (sol[i] > int.MaxValue)
                    throw new OverflowException(
                        $"Transformation weight R1 for place '{inc.Places[i]}' exceeds Int32.MaxValue.");
                int r1i = (int)sol[i];
                if (r1i != 0) r1[inc.Places[i]] = r1i;
            }

            if (sol[sCol] > int.MaxValue - 1)
                throw new OverflowException("Transformation factor R2 exceeds Int32.MaxValue.");
            int r2 = 1 + (int)sol[sCol];

            var lPrime = new Dictionary<Place, int>();
            for (int i = 0; i < n; i++)
            {
                int r1i = r1.TryGetValue(inc.Places[i], out int v) ? v : 0;
                long lp = checked(r1i + (long)r2 * l[i]);
                if (lp < int.MinValue || lp > int.MaxValue)
                    throw new OverflowException(
                        $"Transformed weight L' for place '{inc.Places[i]}' exceeds Int32 range.");
                if (lp != 0) lPrime[inc.Places[i]] = (int)lp;
            }

            // Constrained places without arcs keep the scaled original weight (R1 is zero there).
            foreach (var kvp in constraint.L)
            {
                if (inc.IndexOf(kvp.Key) >= 0) continue;
                long lp = checked((long)r2 * kvp.Value);
                if (lp < int.MinValue || lp > int.MaxValue)
                    throw new OverflowException(
                        $"Transformed weight L' for place '{kvp.Key}' exceeds Int32 range.");
                if (lp != 0) lPrime[kvp.Key] = (int)lp;
            }

            long bPrime = checked((long)r2 * ((long)constraint.B + 1) - 1);
            if (bPrime < int.MinValue || bPrime > int.MaxValue)
                throw new OverflowException("Transformed bound b' exceeds Int32 range.");

            var admissible = new Gmec(lPrime, (int)bPrime);
            return new AdmissibleGmecResult(net, m0, constraint, true, true, admissible, r1, r2);
        }
    }
}
