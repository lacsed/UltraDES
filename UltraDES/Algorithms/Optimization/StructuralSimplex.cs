#nullable enable
using System;

namespace UltraDES.Optimization
{
    internal enum StructuralLpStatus
    {
        Optimal,
        Infeasible,
        Unbounded
    }

    internal sealed class StructuralLpResult
    {
        public StructuralLpStatus Status { get; }
        public StructuralRational ObjectiveValue { get; }
        public StructuralRational[]? Solution { get; }
        public StructuralRational[,]? FinalTableau { get; }
        public int[]? FinalBasis { get; }

        public StructuralLpResult(
            StructuralLpStatus status,
            StructuralRational objectiveValue = default,
            StructuralRational[]? solution = null,
            StructuralRational[,]? finalTableau = null,
            int[]? finalBasis = null)
        {
            Status = status;
            ObjectiveValue = objectiveValue;
            Solution = solution;
            FinalTableau = finalTableau;
            FinalBasis = finalBasis;
        }
    }

    /// <summary>
    /// Exact rational two-phase Simplex solver with Bland's anti-cycling rule for standard-form linear programs:
    /// minimize <c>c^T x</c> subject to <c>A x = b</c>, <c>x &gt;= 0</c>.
    /// </summary>
    internal static class StructuralSimplex
    {
        /// <summary>
        /// Decides whether there exists <c>x &gt;= 0</c> satisfying <c>A x = b</c> using exact Phase I Simplex.
        /// </summary>
        public static bool IsFeasible(StructuralRational[,] a, StructuralRational[] b)
        {
            int m = a.GetLength(0);
            int n = a.GetLength(1);
            if (b.Length != m)
                throw new ArgumentException("RHS length must match number of rows in A.");

            if (m == 0) return true;
            if (n == 0)
            {
                for (int i = 0; i < m; i++)
                    if (!b[i].IsZero) return false;
                return true;
            }

            return RunPhaseOne(a, b, out _, out _, out _);
        }

        /// <summary>
        /// Solves <c>min c^T x</c> subject to <c>A x = b</c>, <c>x &gt;= 0</c> using exact two-phase Simplex.
        /// </summary>
        public static StructuralLpResult SolveMin(
            StructuralRational[,] a,
            StructuralRational[] b,
            StructuralRational[] c)
        {
            int m = a.GetLength(0);
            int n = a.GetLength(1);
            if (b.Length != m)
                throw new ArgumentException("RHS length must match number of rows in A.");
            if (c.Length != n)
                throw new ArgumentException("Objective length must match number of columns in A.");

            if (m == 0)
            {
                for (int j = 0; j < n; j++)
                    if (c[j].Sign < 0)
                        return new StructuralLpResult(StructuralLpStatus.Unbounded);

                var zeroSol = new StructuralRational[n];
                return new StructuralLpResult(
                    StructuralLpStatus.Optimal,
                    StructuralRational.Zero,
                    zeroSol,
                    new StructuralRational[0, n + 1],
                    Array.Empty<int>());
            }

            if (n == 0)
            {
                for (int i = 0; i < m; i++)
                    if (!b[i].IsZero)
                        return new StructuralLpResult(StructuralLpStatus.Infeasible);

                return new StructuralLpResult(
                    StructuralLpStatus.Optimal,
                    StructuralRational.Zero,
                    Array.Empty<StructuralRational>(),
                    new StructuralRational[0, 1],
                    Array.Empty<int>());
            }

            if (!RunPhaseOne(a, b, out var tableau1, out var basis1, out int totalCols1))
                return new StructuralLpResult(StructuralLpStatus.Infeasible);

            // Drive out any remaining artificial variables from the basis (degenerate case)
            // and drop redundant all-zero rows.
            var keepRow = new bool[m];
            int keptCount = 0;
            for (int i = 0; i < m; i++)
            {
                if (basis1[i] >= n)
                {
                    int pivotCol = -1;
                    for (int j = 0; j < n; j++)
                    {
                        if (!tableau1[i, j].IsZero)
                        {
                            pivotCol = j;
                            break;
                        }
                    }

                    if (pivotCol >= 0)
                    {
                        Pivot(tableau1, m, totalCols1, i, pivotCol);
                        basis1[i] = pivotCol;
                        keepRow[i] = true;
                        keptCount++;
                    }
                    else
                    {
                        // Redundant row (0*x = 0)
                        keepRow[i] = false;
                    }
                }
                else
                {
                    keepRow[i] = true;
                    keptCount++;
                }
            }

            // Build Phase II tableau with keptCount rows and n + 1 columns.
            int rhsCol = n;
            var tableau = new StructuralRational[keptCount, n + 1];
            var basis = new int[keptCount];
            int rowIdx = 0;
            for (int i = 0; i < m; i++)
            {
                if (!keepRow[i]) continue;
                basis[rowIdx] = basis1[i];
                for (int j = 0; j < n; j++)
                    tableau[rowIdx, j] = tableau1[i, j];
                tableau[rowIdx, rhsCol] = tableau1[i, totalCols1];
                rowIdx++;
            }

            return Optimize(tableau, basis, c, warmStart: false)!;
        }

        // Retain only column indices in the search heap. Reconstruct B^-1[A | b] for the child
        // without artificial variables. A new bound inserts one slack among the existing columns.
        internal static StructuralLpResult SolveMinWithBasis(
            StructuralRational[,] a, StructuralRational[] b, StructuralRational[] c,
            int[] parentBasis, int insertedSlack = -1)
        {
            int m = a.GetLength(0);
            int n = a.GetLength(1);
            int rows = parentBasis.Length + (insertedSlack >= 0 ? 1 : 0);
            if (rows > m || rows > n || insertedSlack >= n || b.Length != m || c.Length != n)
                return SolveMin(a, b, c);

            var tableau = new StructuralRational[m, n + 1];
            var basis = new int[rows];
            for (int i = 0; i < m; i++)
            {
                for (int j = 0; j < n; j++) tableau[i, j] = a[i, j];
                tableau[i, n] = b[i];
            }

            for (int i = 0; i < rows; i++)
            {
                int col = i == parentBasis.Length ? insertedSlack : parentBasis[i];
                if (i < parentBasis.Length && insertedSlack >= 0 && col >= insertedSlack) col++;
                if ((uint)col >= (uint)n) return SolveMin(a, b, c);
                int pivot = i;
                while (pivot < m && tableau[pivot, col].IsZero) pivot++;
                if (pivot == m) return SolveMin(a, b, c);
                if (pivot != i)
                {
                    for (int j = 0; j <= n; j++)
                        (tableau[i, j], tableau[pivot, j]) = (tableau[pivot, j], tableau[i, j]);
                }
                Pivot(tableau, m, n, i, col);
                basis[i] = col;
            }

            // Phase I may have dropped dependent equations. Check the RHS too, since it changed.
            if (rows < m)
            {
                for (int i = rows; i < m; i++)
                    for (int j = 0; j <= n; j++)
                        if (!tableau[i, j].IsZero) return SolveMin(a, b, c);
                var reduced = new StructuralRational[rows, n + 1];
                Array.Copy(tableau, reduced, reduced.Length);
                tableau = reduced;
            }
            return Optimize(tableau, basis, c, warmStart: true) ?? SolveMin(a, b, c);
        }

        private static StructuralLpResult? Optimize(StructuralRational[,] tableau, int[] basis,
            StructuralRational[] c, bool warmStart)
        {
            int keptCount = basis.Length;
            int n = c.Length;
            int rhsCol = n;
            var rc = new StructuralRational[n];
            var obj = StructuralRational.Zero;
            for (int i = 0; i < keptCount; i++)
            {
                var cb = c[basis[i]];
                if (!cb.IsZero)
                    obj += cb * tableau[i, rhsCol];
            }

            for (int j = 0; j < n; j++)
            {
                var val = c[j];
                for (int i = 0; i < keptCount; i++)
                {
                    var cb = c[basis[i]];
                    if (!cb.IsZero && !tableau[i, j].IsZero)
                        val -= cb * tableau[i, j];
                }
                rc[j] = val;
            }

            // A bound changes the RHS but preserves dual feasibility. Dual Bland's rule picks
            // the least-index infeasible basic variable and breaks minimum-ratio ties by column.
            if (warmStart)
            {
                for (int j = 0; j < n; j++)
                    if (rc[j].Sign < 0) return null;

                while (true)
                {
                    int leave = -1;
                    for (int i = 0; i < keptCount; i++)
                        if (tableau[i, n].Sign < 0 && (leave < 0 || basis[i] < basis[leave]))
                            leave = i;
                    if (leave < 0) break;

                    int enter = -1;
                    StructuralRational bestRatio = default;
                    for (int j = 0; j < n; j++)
                    {
                        var coefficient = tableau[leave, j];
                        if (coefficient.Sign >= 0) continue;
                        var ratio = rc[j] / -coefficient;
                        if (enter < 0 || ratio < bestRatio)
                        {
                            enter = j;
                            bestRatio = ratio;
                        }
                    }
                    if (enter < 0) return new StructuralLpResult(StructuralLpStatus.Infeasible);
                    PivotWithObjective(tableau, rc, ref obj, keptCount, n, leave, enter);
                    basis[leave] = enter;
                }
            }

            // Phase II iterations (Bland's rule).
            while (true)
            {
                int enter = -1;
                for (int j = 0; j < n; j++)
                {
                    if (rc[j].Sign < 0)
                    {
                        enter = j;
                        break;
                    }
                }

                if (enter < 0)
                    break; // Optimal!

                int leave = SelectLeavingRow(tableau, basis, keptCount, enter, rhsCol);
                if (leave < 0)
                    return new StructuralLpResult(StructuralLpStatus.Unbounded);

                PivotWithObjective(tableau, rc, ref obj, keptCount, n, leave, enter);
                basis[leave] = enter;
            }

            var sol = new StructuralRational[n];
            for (int i = 0; i < keptCount; i++)
                sol[basis[i]] = tableau[i, rhsCol];

            return new StructuralLpResult(StructuralLpStatus.Optimal, obj, sol, tableau, basis);
        }

        private static bool RunPhaseOne(
            StructuralRational[,] a,
            StructuralRational[] b,
            out StructuralRational[,] tableau,
            out int[] basis,
            out int totalCols)
        {
            int m = a.GetLength(0);
            int n = a.GetLength(1);
            totalCols = n + m;
            int rhsCol = totalCols;

            tableau = new StructuralRational[m, totalCols + 1];
            basis = new int[m];

            for (int i = 0; i < m; i++)
            {
                bool negate = b[i].Sign < 0;
                for (int j = 0; j < n; j++)
                    tableau[i, j] = negate ? -a[i, j] : a[i, j];
                tableau[i, n + i] = StructuralRational.One;
                tableau[i, rhsCol] = negate ? -b[i] : b[i];
                basis[i] = n + i;
            }

            // Phase I objective: minimize sum of artificial variables.
            var rc = new StructuralRational[totalCols];
            var obj = StructuralRational.Zero;
            for (int i = 0; i < m; i++)
            {
                obj += tableau[i, rhsCol];
                for (int j = 0; j < n; j++)
                {
                    if (!tableau[i, j].IsZero)
                        rc[j] -= tableau[i, j];
                }
            }

            while (true)
            {
                int enter = -1;
                for (int j = 0; j < totalCols; j++)
                {
                    if (rc[j].Sign < 0)
                    {
                        enter = j;
                        break;
                    }
                }

                if (enter < 0)
                    break;

                int leave = SelectLeavingRow(tableau, basis, m, enter, rhsCol);
                if (leave < 0)
                    break; // Should not occur in Phase I since objective >= 0.

                PivotWithObjective(tableau, rc, ref obj, m, totalCols, leave, enter);
                basis[leave] = enter;
            }

            return obj.IsZero;
        }

        private static int SelectLeavingRow(
            StructuralRational[,] tableau,
            int[] basis,
            int rows,
            int enterCol,
            int rhsCol)
        {
            int leave = -1;
            StructuralRational bestRatio = default;

            for (int i = 0; i < rows; i++)
            {
                var coeff = tableau[i, enterCol];
                if (coeff.Sign <= 0) continue;

                var ratio = tableau[i, rhsCol] / coeff;
                if (leave < 0)
                {
                    leave = i;
                    bestRatio = ratio;
                }
                else
                {
                    int cmp = ratio.CompareTo(bestRatio);
                    if (cmp < 0 || (cmp == 0 && basis[i] < basis[leave]))
                    {
                        leave = i;
                        bestRatio = ratio;
                    }
                }
            }

            return leave;
        }

        private static void Pivot(
            StructuralRational[,] tableau,
            int rows,
            int numVars,
            int leaveRow,
            int enterCol)
        {
            int rhsCol = numVars;
            var pivotVal = tableau[leaveRow, enterCol];
            if (!pivotVal.IsOne)
            {
                for (int j = 0; j <= rhsCol; j++)
                {
                    if (!tableau[leaveRow, j].IsZero)
                        tableau[leaveRow, j] /= pivotVal;
                }
            }

            for (int i = 0; i < rows; i++)
            {
                if (i == leaveRow) continue;
                var factor = tableau[i, enterCol];
                if (factor.IsZero) continue;

                for (int j = 0; j <= rhsCol; j++)
                {
                    var lv = tableau[leaveRow, j];
                    if (!lv.IsZero)
                        tableau[i, j] -= factor * lv;
                }
                tableau[i, enterCol] = StructuralRational.Zero;
            }
        }

        private static void PivotWithObjective(
            StructuralRational[,] tableau,
            StructuralRational[] rc,
            ref StructuralRational obj,
            int rows,
            int numVars,
            int leaveRow,
            int enterCol)
        {
            Pivot(tableau, rows, numVars, leaveRow, enterCol);

            var rcEnter = rc[enterCol];
            if (!rcEnter.IsZero)
            {
                obj += rcEnter * tableau[leaveRow, numVars];
                for (int j = 0; j < numVars; j++)
                {
                    var lv = tableau[leaveRow, j];
                    if (!lv.IsZero)
                        rc[j] -= rcEnter * lv;
                }
                rc[enterCol] = StructuralRational.Zero;
            }
        }
    }
}
