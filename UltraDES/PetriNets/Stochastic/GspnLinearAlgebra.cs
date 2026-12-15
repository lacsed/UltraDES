#nullable enable
using System;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// Dense linear algebra used by the GSPN reduction: Gaussian elimination with partial pivoting for a single
    /// right-hand side and for several right-hand sides sharing the same matrix.
    /// </summary>
    /// <remarks>
    /// Reference: G. H. Golub and C. F. Van Loan, "Matrix Computations", 4th ed., Johns Hopkins University Press,
    /// 2013, Section 3.4 (Gaussian elimination with partial pivoting).
    /// </remarks>
    internal static class GspnLinearAlgebra
    {
        /// <summary>
        /// Solves <c>A x = b</c> by Gaussian elimination with partial pivoting. The inputs are not mutated.
        /// </summary>
        /// <param name="matrix">The square coefficient matrix <c>A</c> of order <c>n</c>.</param>
        /// <param name="rhs">The right-hand side vector <c>b</c> of length <c>n</c>.</param>
        /// <returns>The solution vector <c>x</c>.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the matrix is numerically singular (a pivot smaller than <c>1e-14</c> times the largest
        /// absolute entry of the original matrix is encountered).
        /// </exception>
        public static double[] Solve(double[,] matrix, double[] rhs)
        {
            int n = rhs.Length;
            var a = (double[,])matrix.Clone();
            var b = (double[])rhs.Clone();
            var scales = EquilibrateRows(a);
            for (int i = 0; i < n; i++)
                b[i] *= scales[i];
            double threshold = 1e-14 * MaxAbs(a);

            for (int k = 0; k < n; k++)
            {
                int pivot = PivotRow(a, k, n);
                if (Math.Abs(a[pivot, k]) <= threshold)
                    throw new InvalidOperationException("The linear system is singular (no unique solution exists).");
                SwapRows(a, k, pivot);
                (b[k], b[pivot]) = (b[pivot], b[k]);
                Eliminate(a, b, k, n);
            }

            return BackSubstitute(a, b, n);
        }

        /// <summary>
        /// Solves <c>A X = B</c> for several right-hand sides (the columns of <c>B</c>) by Gaussian elimination
        /// with partial pivoting, factoring the matrix only once. The inputs are not mutated.
        /// </summary>
        /// <param name="matrix">The square coefficient matrix <c>A</c> of order <c>n</c>.</param>
        /// <param name="rhs">The <c>n × m</c> matrix whose columns are the right-hand sides.</param>
        /// <returns>The <c>n × m</c> solution matrix <c>X</c>.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the matrix is numerically singular (a pivot smaller than <c>1e-14</c> times the largest
        /// absolute entry of the original matrix is encountered).
        /// </exception>
        public static double[,] SolveMultiple(double[,] matrix, double[,] rhs)
        {
            int n = matrix.GetLength(0);
            int m = rhs.GetLength(1);
            var a = (double[,])matrix.Clone();
            var b = (double[,])rhs.Clone();
            var scales = EquilibrateRows(a);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                    b[i, j] *= scales[i];
            double threshold = 1e-14 * MaxAbs(a);

            for (int k = 0; k < n; k++)
            {
                int pivot = PivotRow(a, k, n);
                if (Math.Abs(a[pivot, k]) <= threshold)
                    throw new InvalidOperationException("The linear system is singular (no unique solution exists).");
                SwapRows(a, k, pivot);
                for (int j = 0; j < m; j++)
                    (b[k, j], b[pivot, j]) = (b[pivot, j], b[k, j]);

                for (int i = k + 1; i < n; i++)
                {
                    double factor = a[i, k] / a[k, k];
                    if (factor == 0.0) continue;
                    a[i, k] = 0.0;
                    for (int j = k + 1; j < n; j++)
                        a[i, j] -= factor * a[k, j];
                    for (int j = 0; j < m; j++)
                        b[i, j] -= factor * b[k, j];
                }
            }

            var x = new double[n, m];
            for (int col = 0; col < m; col++)
            {
                for (int i = n - 1; i >= 0; i--)
                {
                    double sum = b[i, col];
                    for (int j = i + 1; j < n; j++)
                        sum -= a[i, j] * x[j, col];
                    x[i, col] = sum / a[i, i];
                }
            }

            return x;
        }

        /// <summary>
        /// Scales each row of <paramref name="a"/> to unit maximum absolute entry (row equilibration), returning
        /// the reciprocal row factors so the right-hand side can be scaled consistently. Equilibration keeps the
        /// normalization equation <c>Σ π = 1</c> comparable in magnitude to the balance equations when rates
        /// span several orders of magnitude.
        /// </summary>
        private static double[] EquilibrateRows(double[,] a)
        {
            int n = a.GetLength(0);
            int cols = a.GetLength(1);
            var scales = new double[n];
            for (int i = 0; i < n; i++)
            {
                double max = 0.0;
                for (int j = 0; j < cols; j++)
                    if (Math.Abs(a[i, j]) > max) max = Math.Abs(a[i, j]);
                if (max > 0.0)
                {
                    for (int j = 0; j < cols; j++)
                        a[i, j] /= max;
                    scales[i] = 1.0 / max;
                }
                else
                {
                    scales[i] = 1.0;
                }
            }

            return scales;
        }

        private static double MaxAbs(double[,] a)
        {
            double max = 0.0;
            foreach (double v in a)
                if (Math.Abs(v) > max) max = Math.Abs(v);
            return max;
        }

        private static int PivotRow(double[,] a, int k, int n)
        {
            int pivot = k;
            double best = Math.Abs(a[k, k]);
            for (int i = k + 1; i < n; i++)
            {
                double v = Math.Abs(a[i, k]);
                if (v > best)
                {
                    best = v;
                    pivot = i;
                }
            }

            return pivot;
        }

        private static void SwapRows(double[,] a, int r1, int r2)
        {
            if (r1 == r2) return;
            int cols = a.GetLength(1);
            for (int j = 0; j < cols; j++)
                (a[r1, j], a[r2, j]) = (a[r2, j], a[r1, j]);
        }

        private static void Eliminate(double[,] a, double[] b, int k, int n)
        {
            for (int i = k + 1; i < n; i++)
            {
                double factor = a[i, k] / a[k, k];
                if (factor == 0.0) continue;
                a[i, k] = 0.0;
                for (int j = k + 1; j < n; j++)
                    a[i, j] -= factor * a[k, j];
                b[i] -= factor * b[k];
            }
        }

        private static double[] BackSubstitute(double[,] a, double[] b, int n)
        {
            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double sum = b[i];
                for (int j = i + 1; j < n; j++)
                    sum -= a[i, j] * x[j];
                x[i] = sum / a[i, i];
            }

            return x;
        }
    }
}
