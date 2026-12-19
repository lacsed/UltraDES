using System;
using System.Collections.Generic;

namespace UltraDES.MaxPlus;

/// <summary>Includes cyclic classes and weak CSR expansions of max-plus matrices.</summary>
/// <remarks>See Baccelli et al. (1992), Chapter 3, and Merlet, Nowak and Sergeev (2014).</remarks>
public static partial class Spectral
{
    /// <summary>Describes the cyclic partition of one strongly connected critical component.</summary>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3, on cyclicity.</remarks>
    public sealed class CriticalComponentCyclicClasses
    {
        internal CriticalComponentCyclicClasses(IReadOnlyList<int> nodes, IReadOnlyList<IReadOnlyList<int>> classes)
        {
            Nodes = nodes;
            Classes = classes;
        }

        /// <summary>Gets the vertices of the component in ascending order.</summary>
        /// <value>Zero-based indices in the original matrix.</value>
        /// <remarks>These are critical vertices in the sense of Baccelli et al. (1992), Chapter 3.</remarks>
        public IReadOnlyList<int> Nodes { get; }

        /// <summary>Gets the greatest common divisor of the critical cycle lengths in this component.</summary>
        /// <value>The positive number of cyclic classes.</value>
        /// <remarks>See Baccelli et al. (1992), Chapter 3, on component cyclicity.</remarks>
        public int Period => Classes.Count;

        /// <summary>Gets the cyclic classes ordered by distance modulo the period.</summary>
        /// <value>Sorted node lists, starting with the class of the smallest node.</value>
        /// <remarks>With the arc convention of Baccelli et al. (1992), Chapter 3, every critical
        /// arc j → i advances the class index by one modulo <see cref="Period"/>.</remarks>
        public IReadOnlyList<IReadOnlyList<int>> Classes { get; }
    }

    /// <summary>Describes the critical graph, its cyclic partitions and their common period.</summary>
    /// <remarks>See Baccelli et al. (1992), <i>Synchronization and Linearity</i>, Chapter 3.</remarks>
    public sealed class CyclicClassDecomposition
    {
        internal CyclicClassDecomposition(MaxPlus lambda, CriticalGraph graph,
            IReadOnlyList<CriticalComponentCyclicClasses> components, int cyclicity)
        {
            Lambda = lambda;
            CriticalGraph = graph;
            Components = components;
            Cyclicity = cyclicity;
        }

        /// <summary>Gets the finite spectral radius of the matrix.</summary>
        /// <value>The maximum cycle mean λ.</value>
        /// <remarks>Computed by the maximum-weight version of Karp's algorithm (1978).</remarks>
        public MaxPlus Lambda { get; }

        /// <summary>Gets the graph used to construct the cyclic partitions.</summary>
        /// <value>The nodes and arcs on cycles of mean λ, and their strongly connected components.</value>
        /// <remarks>See Baccelli et al. (1992), Section 3.7, on critical circuits.</remarks>
        public CriticalGraph CriticalGraph { get; }

        /// <summary>Gets the cyclic partition of each critical component.</summary>
        /// <value>Components in ascending order of their smallest node.</value>
        /// <remarks>See Baccelli et al. (1992), Chapter 3, on communication classes.</remarks>
        public IReadOnlyList<CriticalComponentCyclicClasses> Components { get; }

        /// <summary>Gets the global cyclicity σ.</summary>
        /// <value>The least common multiple of the component periods.</value>
        /// <remarks>See the cyclicity theorem of Baccelli et al. (1992), Chapter 3.</remarks>
        public int Cyclicity { get; }
    }

    /// <summary>Stores the weak CSR factors and periodic residues for evaluating powers of a matrix.</summary>
    /// <remarks>See Merlet, Nowak and Sergeev (2014), <i>Weak CSR expansions and transience bounds
    /// in max-plus algebra</i>. The CSR term need not give the entire power of a reducible matrix.</remarks>
    public sealed class WeakCsrResult
    {
        private readonly MaxPlusMatrix _matrix;

        internal WeakCsrResult(MaxPlusMatrix matrix, CyclicClassDecomposition cyclicClasses,
            MaxPlusMatrix c, MaxPlusMatrix s, MaxPlusMatrix r, MaxPlusMatrix[] residues, int? transient)
        {
            _matrix = matrix;
            CyclicClasses = cyclicClasses;
            C = c;
            S = s;
            R = r;
            Residues = Array.AsReadOnly(residues);
            TCsr = transient;
        }

        /// <summary>Gets the cyclic decomposition used to construct the expansion.</summary>
        /// <value>The critical graph and the partition of each critical component.</value>
        /// <remarks>See Baccelli et al. (1992), Chapter 3.</remarks>
        public CyclicClassDecomposition CyclicClasses { get; }

        /// <summary>Gets the spectral radius λ used for normalization.</summary>
        /// <value>The finite maximum cycle mean of the original matrix.</value>
        /// <remarks>See Karp (1978) and Baccelli et al. (1992), Chapter 3.</remarks>
        public MaxPlus Lambda => CyclicClasses.Lambda;

        /// <summary>Gets the period σ used for the residue table.</summary>
        /// <value>The global cyclicity of the critical graph.</value>
        /// <remarks>See Baccelli et al. (1992), Chapter 3.</remarks>
        public int Cyclicity => CyclicClasses.Cyclicity;

        /// <summary>Gets the column factor of the expansion.</summary>
        /// <value>The critical columns of ((A − λ)^σ)*, with ε in all other columns.</value>
        /// <remarks>See Merlet, Nowak and Sergeev (2014), on CSR products.</remarks>
        public MaxPlusMatrix C { get; }

        /// <summary>Gets the normalized matrix restricted to critical nodes.</summary>
        /// <value>A[i,j] − λ if both endpoints are critical, and ε otherwise.</value>
        /// <remarks>This node restriction retains even noncritical arcs between critical nodes;
        /// compare the critical graph restriction in Merlet, Nowak and Sergeev (2014).</remarks>
        public MaxPlusMatrix S { get; }

        /// <summary>Gets the row factor of the expansion.</summary>
        /// <value>The critical rows of ((A − λ)^σ)*, with ε in all other rows.</value>
        /// <remarks>See Merlet, Nowak and Sergeev (2014), on CSR products.</remarks>
        public MaxPlusMatrix R { get; }

        /// <summary>Gets the normalized periodic matrices indexed by residue modulo σ.</summary>
        /// <value>Entry r is C ⊗ S^r ⊗ R, with the identity on critical nodes at r = 0.</value>
        /// <remarks>See Merlet, Nowak and Sergeev (2014), on periodicity of CSR products.</remarks>
        public IReadOnlyList<MaxPlusMatrix> Residues { get; }

        /// <summary>Gets the first positive exponent starting a full period of agreement.</summary>
        /// <value>The least such exponent within the search bound, or null if none was found.</value>
        /// <remarks>Agreement is with the CSR term alone, not the sum with a subordinate term
        /// in the weak expansion of Merlet, Nowak and Sergeev (2014).</remarks>
        public int? TCsr { get; }

        /// <summary>Gets whether the search established agreement with the periodic CSR term.</summary>
        /// <value>True if <see cref="TCsr"/> was found; false also covers an insufficient search bound.</value>
        /// <remarks>Ultimate periodicity is guaranteed for irreducible matrices by Baccelli et al.
        /// (1992), Chapter 3, but the transient may exceed the search bound.</remarks>
        public bool IsUltimatelyPeriodic => TCsr.HasValue;

        /// <summary>Evaluates the periodic CSR term in O(n²) time.</summary>
        /// <param name="k">A positive exponent.</param>
        /// <returns>λ^k ⊗ P[k mod σ], which may differ from A^k before the transient.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="k"/> is not positive.</exception>
        /// <remarks>See Merlet, Nowak and Sergeev (2014), on the periodic term in weak CSR expansions.</remarks>
        public MaxPlusMatrix EvaluateCsrTerm(long k)
        {
            if (k < 1) throw new ArgumentOutOfRangeException(nameof(k), k, "The exponent must be positive.");
            return Lambda.Pow(k) * Residues[(int)(k % Cyclicity)];
        }

        /// <summary>Computes a power of the original matrix, using the periodic table when applicable.</summary>
        /// <param name="k">A non-negative exponent.</param>
        /// <returns>A^k, including the max-plus identity for k = 0.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="k"/> is negative.</exception>
        /// <remarks>After the verified transient, evaluation costs O(n²) by CSR periodicity
        /// (Merlet, Nowak and Sergeev, 2014). Otherwise binary powering costs O(n³ log k).</remarks>
        public MaxPlusMatrix PowerFast(long k)
        {
            if (k < 0) throw new ArgumentOutOfRangeException(nameof(k), k, "The exponent must be non-negative.");
            if (TCsr is int threshold && k >= threshold) return EvaluateCsrTerm(k);
            if (k <= int.MaxValue) return _matrix.Power((int)k);

            var factor = _matrix;
            var result = MaxPlusMatrix.Identity(_matrix.Rows);
            while (k > 0)
            {
                if ((k & 1) != 0) result *= factor;
                k >>= 1;
                if (k > 0) factor *= factor;
            }
            return result;
        }
    }

    /// <summary>Computes cyclic classes and weak CSR expansions of square max-plus matrices.</summary>
    /// <remarks>See Sergeev, Schneider and Butkovič (2009), <i>Linear Algebra and its Applications</i>
    /// 431(12):2395–2406, on critical graphs and scaling; Merlet, Nowak and Sergeev (2014),
    /// <i>Weak CSR expansions and transience bounds in max-plus algebra</i>.</remarks>
    public static class WeakCsrExpansion
    {
        /// <summary>Partitions every critical component into cyclic classes.</summary>
        /// <param name="matrix">A square matrix of finite weights and ε with a finite spectral radius.</param>
        /// <param name="tolerance">Finite non-negative tolerance for critical circuits.</param>
        /// <returns>The spectral radius, critical graph, component partitions and global cyclicity.</returns>
        /// <exception cref="ArgumentNullException">The matrix is null.</exception>
        /// <exception cref="ArgumentException">The matrix is not square or contains Top.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative or non-finite.</exception>
        /// <exception cref="InvalidOperationException">No finite critical circuit could be identified.</exception>
        /// <exception cref="OverflowException">The global cyclicity exceeds the range of Int32.</exception>
        /// <remarks>With the arc convention of Baccelli et al. (1992), Chapter 3, the class of
        /// a node is its distance from a fixed root modulo the gcd of critical cycle lengths.</remarks>
        public static CyclicClassDecomposition ComputeCyclicClasses(MaxPlusMatrix matrix,
            double tolerance = MaxPlusTolerance.Default)
            => Decompose(matrix, tolerance, out _);

        private static CyclicClassDecomposition Decompose(MaxPlusMatrix matrix, double tolerance, out WalkWeight[] plus)
        {
            MaxPlusTolerance.Validate(tolerance);
            var lambda = KarpEigenvalue(matrix);
            if (!lambda.IsFinite)
                throw new InvalidOperationException("Cyclic classes require a finite spectral radius.");

            plus = ComputeNormalizedPlus(matrix, lambda.Value);
            var graph = BuildCriticalGraphFromNormalizedPlus(matrix, lambda.Value, plus, tolerance);
            if (graph.Components.Count == 0)
                throw new InvalidOperationException("No critical circuit was found within tolerance.");

            var componentOf = BuildNodeToSccMap(matrix.Rows, graph.Components);
            var outgoing = new List<int>[matrix.Rows];
            foreach (var node in graph.Nodes) outgoing[node] = new List<int>();
            foreach (var (from, to) in graph.Arcs)
                if (componentOf[from] == componentOf[to]) outgoing[from].Add(to);

            var depth = new int[matrix.Rows];
            Array.Fill(depth, -1);
            var components = new List<CriticalComponentCyclicClasses>(graph.Components.Count);
            var cyclicity = 1;
            foreach (var nodes in graph.Components)
            {
                var component = Partition(nodes, outgoing, depth);
                components.Add(component);
                cyclicity = checked(cyclicity / Gcd(cyclicity, component.Period) * component.Period);
            }
            return new CyclicClassDecomposition(lambda, graph, components.AsReadOnly(), cyclicity);
        }

        private static CriticalComponentCyclicClasses Partition(IReadOnlyList<int> nodes,
            List<int>[] outgoing, int[] depth)
        {
            var queue = new Queue<int>();
            depth[nodes[0]] = 0;
            queue.Enqueue(nodes[0]);
            var period = 0;
            while (queue.Count > 0)
            {
                var u = queue.Dequeue();
                foreach (var v in outgoing[u])
                {
                    if (depth[v] < 0)
                    {
                        depth[v] = depth[u] + 1;
                        queue.Enqueue(v);
                    }
                    // Tree arcs contribute zero. The differences telescope to the length of any cycle.
                    period = Gcd(period, Math.Abs(depth[u] + 1 - depth[v]));
                }
            }
            if (period == 0)
                throw new InvalidOperationException("A critical component has no directed cycle.");

            var groups = new List<int>[period];
            for (var i = 0; i < period; i++) groups[i] = new List<int>();
            foreach (var node in nodes) groups[depth[node] % period].Add(node);
            var classes = Array.ConvertAll(groups, group => group.AsReadOnly());
            return new CriticalComponentCyclicClasses(nodes, Array.AsReadOnly(classes));
        }

        /// <summary>Constructs the weak CSR factors and searches for the first complete period of agreement.</summary>
        /// <param name="matrix">A square matrix of finite weights and ε with a finite spectral radius.</param>
        /// <param name="maxTransient">Largest candidate starting exponent, inclusive; must be positive.</param>
        /// <param name="tolerance">Finite non-negative tolerance for criticality, closure and normalized powers.</param>
        /// <returns>The factors, residue table and search result, even if no agreement was found.</returns>
        /// <exception cref="ArgumentNullException">The matrix is null.</exception>
        /// <exception cref="ArgumentException">The matrix is not square or contains Top.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The bound or tolerance is invalid.</exception>
        /// <exception cref="InvalidOperationException">No finite critical circuit or closure was found.</exception>
        /// <exception cref="OverflowException">The global cyclicity exceeds the range of Int32.</exception>
        /// <remarks>Following Merlet, Nowak and Sergeev (2014), normalize by λ and take the star of
        /// the σ-th power. Storing all σ residues costs O(σ n²) space. Comparing normalized powers
        /// avoids a growing common shift masking disagreements under a relative tolerance.</remarks>
        public static WeakCsrResult ComputeWeakCsr(MaxPlusMatrix matrix, int maxTransient = 10_000,
            double tolerance = MaxPlusTolerance.Default)
        {
            if (maxTransient < 1)
                throw new ArgumentOutOfRangeException(nameof(maxTransient), maxTransient, "The search bound must be positive.");

            var decomposition = Decompose(matrix, tolerance, out var plus);
            var sigma = decomposition.Cyclicity;
            var normalized = new MaxPlus(-decomposition.Lambda.Value) * matrix;
            var star = normalized.Power(sigma).Star(tolerance);
            var n = matrix.Rows;
            var nodes = decomposition.CriticalGraph.Nodes;
            var c = MaxPlusMatrix.Zero(n, n);
            var s = MaxPlusMatrix.Zero(n, n);
            var r = MaxPlusMatrix.Zero(n, n);
            foreach (var node in nodes)
            {
                Array.Copy(star._data, node * n, r._data, node * n, n);
                for (var i = 0; i < n; i++) c._data[i * n + node] = star._data[i * n + node];
                foreach (var j in nodes) s._data[node * n + j] = normalized._data[node * n + j];
            }

            // C already vanishes outside critical columns, so C times the restricted identity is C.
            var residues = new MaxPlusMatrix[sigma];
            var left = c;
            for (var index = 0; index < sigma; index++)
            {
                if (index != 0) left *= s;
                residues[index] = left * r;
            }

            var transient = FindTransient(normalized, plus, residues, maxTransient, tolerance);
            return new WeakCsrResult(matrix, decomposition, c, s, r, residues, transient);
        }

        private static int? FindTransient(MaxPlusMatrix normalized, WalkWeight[] plus, MaxPlusMatrix[] residues,
            int maxTransient, double tolerance)
        {
            // A finite plus diagonal witnesses a cycle. If no return via a critical node is
            // possible, walks around that cycle give entries missing from CSR at every length.
            for (var i = 0; i < normalized.Rows; i++)
                if (!double.IsNegativeInfinity(plus[i * normalized.Rows + i].Value) && residues[0][i, i].IsEpsilon)
                    return null;

            var sigma = residues.Length;
            var power = normalized;
            var consecutive = 0;
            for (long k = 1; k <= (long)maxTransient + sigma - 1; k++)
            {
                if (k > 1) power *= normalized;
                if (!power.ApproximatelyEquals(residues[(int)(k % sigma)], tolerance))
                {
                    if (k >= maxTransient) break;
                    consecutive = 0;
                }
                else if (++consecutive == sigma)
                {
                    return (int)(k - sigma + 1);
                }
            }
            return null;
        }
    }
}

/// <summary>Provides cyclic-class and weak CSR extensions for max-plus matrices.</summary>
/// <remarks>See Baccelli et al. (1992), Chapter 3, and Merlet, Nowak and Sergeev (2014).</remarks>
public static class WeakCsrExpansion
{
    /// <summary>Partitions the critical graph of a matrix into cyclic classes.</summary>
    /// <param name="matrix">A square matrix with finite spectral radius and no Top entries.</param>
    /// <param name="tolerance">Finite non-negative tolerance for critical circuits.</param>
    /// <returns>Critical components, ordered classes, spectral radius and global cyclicity.</returns>
    /// <remarks>See Baccelli et al. (1992), Chapter 3, on critical components and cyclicity.</remarks>
    public static Spectral.CyclicClassDecomposition ComputeCyclicClasses(this MaxPlusMatrix matrix,
        double tolerance = MaxPlusTolerance.Default)
        => Spectral.WeakCsrExpansion.ComputeCyclicClasses(matrix, tolerance);

    /// <summary>Precomputes periodic CSR terms and searches for their transient.</summary>
    /// <param name="matrix">A square matrix with finite spectral radius and no Top entries.</param>
    /// <param name="maxTransient">Largest positive starting exponent to check, inclusive.</param>
    /// <param name="tolerance">Finite non-negative tolerance for criticality, closure and normalized powers.</param>
    /// <returns>Factors, residues and a power evaluator with binary fallback.</returns>
    /// <remarks>See Merlet, Nowak and Sergeev (2014), on weak CSR expansions.</remarks>
    public static Spectral.WeakCsrResult ComputeWeakCsr(this MaxPlusMatrix matrix, int maxTransient = 10_000,
        double tolerance = MaxPlusTolerance.Default)
        => Spectral.WeakCsrExpansion.ComputeWeakCsr(matrix, maxTransient, tolerance);
}
