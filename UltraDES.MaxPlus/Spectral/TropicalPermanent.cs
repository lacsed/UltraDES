using System;
using System.Collections.Generic;

namespace UltraDES.MaxPlus;

/// <summary>Includes the tropical permanent and strong regularity of square matrices.</summary>
/// <remarks>See Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Chapters 1 and 6.</remarks>
public static partial class Spectral
{
    /// <summary>Describes a maximum-weight assignment, its dual certificate and its uniqueness.</summary>
    /// <remarks>See Kuhn (1955) and Munkres (1957) for assignment duality and Butkovič (2010),
    /// Chapter 6, for the connection with strong regularity.</remarks>
    public sealed class TropicalPermanentResult
    {
        internal TropicalPermanentResult(MaxPlus permanent, int[]? permutation, double[] u, double[] v,
            int[]? alternate)
        {
            Permanent = permanent;
            HasFiniteMatching = permutation is not null;
            OptimalPermutation = Array.AsReadOnly(permutation ?? Array.Empty<int>());
            RowPotentials = Array.AsReadOnly(u);
            ColumnPotentials = Array.AsReadOnly(v);
            AlternatePermutation = alternate is null ? null : Array.AsReadOnly(alternate);
        }

        /// <summary>Gets the maximum sum of entries over all permutations of the columns.</summary>
        /// <value>The tropical permanent, or ε if there is no finite perfect matching.</value>
        /// <remarks>The empty product is <see cref="MaxPlus.E"/>; see Butkovič (2010), Chapter 1.</remarks>
        public MaxPlus Permanent { get; }

        /// <summary>Gets whether the finite entries admit a perfect matching.</summary>
        /// <value>True if distinct finite columns can be assigned to all rows.</value>
        /// <remarks>This is Hall's marriage condition (Hall, 1935) on the finite support.</remarks>
        public bool HasFiniteMatching { get; }

        /// <summary>Gets a maximum-weight assignment of columns to rows.</summary>
        /// <value>Entry <c>i</c> is the zero-based column assigned to row <c>i</c>; empty if infeasible.</value>
        /// <remarks>Every selected edge is tight in the sense of Kuhn (1955).</remarks>
        public IReadOnlyList<int> OptimalPermutation { get; }

        /// <summary>Gets the row potentials <c>u</c> of the maximization dual.</summary>
        /// <value>One number per row, or an empty list if infeasible.</value>
        /// <remarks>For every finite entry, <c>u[i] + v[j] ≥ A[i,j]</c> (Kuhn, 1955).</remarks>
        public IReadOnlyList<double> RowPotentials { get; }

        /// <summary>Gets the column potentials <c>v</c> of the maximization dual.</summary>
        /// <value>One number per column, or an empty list if infeasible.</value>
        /// <remarks>Equality holds on the matching, so the sum of all row and column potentials
        /// equals the permanent (Munkres, 1957).</remarks>
        public IReadOnlyList<double> ColumnPotentials { get; }

        /// <summary>Gets whether the matrix is strongly nonsingular (strongly regular).</summary>
        /// <value>True if a finite perfect matching exists and the optimum is unique within tolerance.</value>
        /// <remarks>See Butkovič (2010), Chapter 6, for the unique-permutation criterion.</remarks>
        public bool IsStronglyNonsingular => HasFiniteMatching && AlternatePermutation is null;

        /// <summary>Gets a different assignment obtained by rotating the columns of a tight cycle.</summary>
        /// <value>A second row-to-column permutation, or null if infeasible or unique.</value>
        /// <remarks>In exact arithmetic a zero-slack cycle preserves weight (Butkovič, 2010, Chapter 6).
        /// At positive tolerance the weight can decrease by at most the tolerance per rotated row,
        /// apart from floating-point roundoff.</remarks>
        public IReadOnlyList<int>? AlternatePermutation { get; }
    }

    /// <summary>Computes tropical permanents and tests strong nonsingularity by linear assignment.</summary>
    /// <remarks>See Kuhn (1955), <i>The Hungarian method for the assignment problem</i>,
    /// Munkres (1957), <i>Algorithms for the assignment and transportation problems</i>, and
    /// Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Chapters 1 and 6.</remarks>
    public static class TropicalPermanent
    {
        /// <summary>Computes <c>maper(A) = max_π ∑ᵢ A[i,π(i)]</c> and tests uniqueness.</summary>
        /// <param name="matrix">A square matrix with finite entries or ε (forbidden edges).</param>
        /// <param name="tolerance">Finite non-negative absolute slack allowed per edge when testing uniqueness.</param>
        /// <returns>The permanent, matching and dual potentials, and an alternate assignment if one exists
        /// within tolerance. The empty matrix has a unique empty assignment of weight zero.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
        /// <exception cref="ArgumentException">The matrix is not square or contains <see cref="MaxPlus.Top"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative or non-finite.</exception>
        /// <exception cref="OverflowException">A required Hungarian label adjustment exceeds the finite range.</exception>
        /// <remarks>
        /// After a cardinality check, the Hungarian algorithm (Kuhn, 1955; Munkres, 1957) maximizes
        /// the weight without using the tolerance. Contracting each matched edge gives an arc
        /// <c>i → k</c> for each other row <c>k</c> whose column is tight for row <c>i</c>.
        /// A directed cycle corresponds to an alternating cycle, and conversely any two optima
        /// differ by such cycles (Butkovič, 2010, Chapter 6). The algorithm uses <c>O(n³)</c> time
        /// and <c>O(n)</c> auxiliary space, scanning the tight graph implicitly.
        /// </remarks>
        public static TropicalPermanentResult ComputeTropicalPermanent(MaxPlusMatrix matrix,
            double tolerance = MaxPlusTolerance.Default)
        {
            PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));
            MaxPlusTolerance.Validate(tolerance);

            var n = matrix.Rows;
            if (!HasPerfectMatching(matrix))
                return new TropicalPermanentResult(MaxPlus.Epsilon, null, Array.Empty<double>(), Array.Empty<double>(), null);

            var u = new double[n];
            var v = new double[n];
            var permutation = Hungarian(matrix, u, v);
            var weight = 0.0;
            for (var i = 0; i < n; i++)
                weight += matrix._data[i * n + permutation[i]];

            var alternate = FindAlternate(matrix, permutation, u, v, tolerance);
            return new TropicalPermanentResult(new MaxPlus(weight), permutation, u, v, alternate);
        }

        /// <summary>Computes the maximum weight of a perfect assignment.</summary>
        /// <param name="matrix">A square matrix with finite entries or ε.</param>
        /// <returns>The tropical permanent, or ε if no finite perfect assignment exists.</returns>
        /// <remarks>See Butkovič (2010), Chapter 1. The objective is independent of the tightness tolerance.</remarks>
        public static MaxPlus TropicalPermanentValue(MaxPlusMatrix matrix)
            => ComputeTropicalPermanent(matrix).Permanent;

        /// <summary>Tests whether the finite optimum is unique.</summary>
        /// <param name="matrix">A square matrix with finite entries or ε.</param>
        /// <param name="tolerance">Finite non-negative absolute slack allowed per tight edge.</param>
        /// <returns>True if a finite perfect matching exists and the contracted tight graph is acyclic.</returns>
        /// <remarks>See Butkovič (2010), Chapter 6, on strong regularity.</remarks>
        public static bool IsStronglyNonsingular(MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
            => ComputeTropicalPermanent(matrix, tolerance).IsStronglyNonsingular;

        // Both matching passes use column n as a dummy column owned by the new row.
        // A predecessor records the column whose owner can take the current column.
        private static void Augment(int[] owner, int[] predecessor, int column)
        {
            while (column != owner.Length - 1)
            {
                var previous = predecessor[column];
                owner[column] = owner[previous];
                column = previous;
            }
        }

        private static bool HasPerfectMatching(MaxPlusMatrix matrix)
        {
            var n = matrix.Rows;
            var owner = new int[n + 1];
            Array.Fill(owner, -1);
            var predecessor = new int[n];
            var queue = new int[n + 1];
            for (var root = 0; root < n; root++)
            {
                owner[n] = root;
                Array.Fill(predecessor, -1);
                queue[0] = n;
                var tail = 1;
                var free = -1;
                for (var head = 0; head < tail && free < 0; head++)
                {
                    var column = queue[head];
                    var offset = owner[column] * n;
                    for (var j = 0; j < n; j++)
                    {
                        if (predecessor[j] >= 0 || double.IsNegativeInfinity(matrix._data[offset + j])) continue;
                        predecessor[j] = column;
                        if (owner[j] < 0)
                        {
                            free = j;
                            break;
                        }
                        queue[tail++] = j;
                    }
                }

                // An unmatched prefix cannot be covered by any perfect matching of the full graph.
                if (free < 0) return false;
                Augment(owner, predecessor, free);
            }
            return true;
        }

        private static int[] Hungarian(MaxPlusMatrix matrix, double[] u, double[] v)
        {
            var n = matrix.Rows;
            var data = matrix._data;
            var owner = new int[n + 1];
            Array.Fill(owner, -1);
            var predecessor = new int[n];
            var slack = new double[n];
            var inTree = new bool[n + 1];

            for (var root = 0; root < n; root++)
            {
                // Row maxima and non-negative column prices give a feasible initial labeling.
                u[root] = double.NegativeInfinity;
                for (var j = 0; j < n; j++)
                    u[root] = Math.Max(u[root], data[root * n + j]);

                owner[n] = root;
                Array.Fill(slack, double.PositiveInfinity);
                Array.Clear(inTree, 0, inTree.Length);
                var column = n;
                do
                {
                    inTree[column] = true;
                    var row = owner[column];
                    var delta = double.PositiveInfinity;
                    var next = -1;
                    for (var j = 0; j < n; j++)
                    {
                        if (inTree[j]) continue;
                        var weight = data[row * n + j];
                        if (!double.IsNegativeInfinity(weight))
                        {
                            var gap = u[row] + v[j] - weight;
                            if (gap < slack[j])
                            {
                                slack[j] = gap;
                                predecessor[j] = column;
                            }
                        }

                        // A previously reached row may connect to j even when this row cannot.
                        if (slack[j] < delta)
                        {
                            delta = slack[j];
                            next = j;
                        }
                    }

                    // Feasibility guarantees a frontier edge. Never use infinity as a price update.
                    if (next < 0 || double.IsInfinity(delta))
                        throw new OverflowException("Assignment slack exceeds the finite range of Double.");

                    // Keep tree edges tight while bringing the cheapest frontier edge to equality.
                    u[root] -= delta;
                    for (var j = 0; j < n; j++)
                    {
                        if (inTree[j])
                        {
                            u[owner[j]] -= delta;
                            v[j] += delta;
                        }
                        else slack[j] -= delta;
                    }
                    column = next;
                } while (owner[column] >= 0);

                Augment(owner, predecessor, column);
            }

            var permutation = new int[n];
            for (var j = 0; j < n; j++) permutation[owner[j]] = j;
            return permutation;
        }

        private static int[]? FindAlternate(MaxPlusMatrix matrix, int[] permutation,
            double[] u, double[] v, double tolerance)
        {
            var n = matrix.Rows;
            var path = new int[n];
            var next = new int[n];
            var state = new byte[n]; // 0: unseen, 1: on the DFS path, 2: finished.
            for (var root = 0; root < n; root++)
            {
                if (state[root] != 0) continue;
                var depth = 0;
                path[0] = root;
                state[root] = 1;
                while (depth >= 0)
                {
                    var i = path[depth];
                    if (next[i] == n)
                    {
                        state[i] = 2;
                        depth--;
                        continue;
                    }

                    var k = next[i]++;
                    if (k == i || state[k] == 2) continue;
                    var j = permutation[k];
                    var weight = matrix._data[i * n + j];
                    if (double.IsNegativeInfinity(weight) || u[i] + v[j] - weight > tolerance) continue;
                    if (state[k] == 0)
                    {
                        path[++depth] = k;
                        state[k] = 1;
                        continue;
                    }

                    // The back edge i → k closes only the suffix of the path starting at k.
                    var alternate = (int[])permutation.Clone();
                    alternate[i] = permutation[k];
                    for (var p = depth; path[p] != k; p--)
                        alternate[path[p - 1]] = permutation[path[p]];
                    return alternate;
                }
            }
            return null;
        }
    }
}

/// <summary>Provides tropical permanent and strong regularity extensions for max-plus matrices.</summary>
/// <remarks>See <see cref="Spectral.TropicalPermanent"/> and Butkovič (2010), Chapters 1 and 6.</remarks>
public static class TropicalPermanent
{
    /// <summary>Finds an optimal assignment, its dual certificate and any tight alternating cycle.</summary>
    /// <param name="matrix">A square matrix with finite weights and ε for forbidden assignments.</param>
    /// <param name="tolerance">Finite non-negative absolute slack allowed per edge in the uniqueness test.</param>
    /// <returns>The permanent and its certificates, or an infeasible result with permanent ε.</returns>
    /// <remarks>Uses the Hungarian algorithm of Kuhn (1955) and Munkres (1957).</remarks>
    public static Spectral.TropicalPermanentResult ComputeTropicalPermanent(this MaxPlusMatrix matrix,
        double tolerance = MaxPlusTolerance.Default)
        => Spectral.TropicalPermanent.ComputeTropicalPermanent(matrix, tolerance);

    /// <summary>Computes the maximum sum over permutations of the columns.</summary>
    /// <param name="matrix">A square matrix with finite entries or ε.</param>
    /// <returns>The tropical permanent, or ε if every assignment includes a forbidden entry.</returns>
    /// <remarks>See Butkovič (2010), Chapter 1, for the max-plus permanent.</remarks>
    public static MaxPlus TropicalPermanentValue(this MaxPlusMatrix matrix)
        => Spectral.TropicalPermanent.TropicalPermanentValue(matrix);

    /// <summary>Determines whether the matrix is strongly nonsingular.</summary>
    /// <param name="matrix">A square matrix with finite entries or ε.</param>
    /// <param name="tolerance">Finite non-negative absolute slack allowed per tight edge.</param>
    /// <returns>True for a unique finite optimum within tolerance; false otherwise.</returns>
    /// <remarks>See Butkovič (2010), Chapter 6, for the unique-assignment criterion.</remarks>
    public static bool IsStronglyNonsingular(this MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
        => Spectral.TropicalPermanent.IsStronglyNonsingular(matrix, tolerance);
}
