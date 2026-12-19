using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.MaxPlus;

/// <summary>Includes spectral analysis of reducible max-plus matrices.</summary>
/// <remarks>See Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Chapter 4.</remarks>
public static partial class Spectral
{
    /// <summary>Describes a communication class of the precedence graph.</summary>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Chapter 3.</remarks>
    public sealed class SccSpectralComponent
    {
        internal SccSpectralComponent(IReadOnlyList<int> nodes, MaxPlus local, MaxPlus reachable, bool distinguished)
        {
            Nodes = nodes;
            LocalEigenvalue = local;
            MaxReachableEigenvalue = reachable;
            IsDistinguished = distinguished;
        }

        /// <summary>Gets the original zero-based node indices in ascending order.</summary>
        /// <value>The vertices of this strongly connected component.</value>
        /// <remarks>Communication classes follow Baccelli et al. (1992), Chapter 3.</remarks>
        public IReadOnlyList<int> Nodes { get; }

        /// <summary>Gets the maximum cycle mean within this component.</summary>
        /// <value>The local spectral radius, or ε for a singleton without a loop.</value>
        /// <remarks>See Karp (1978), <i>A characterization of the minimum cycle mean in a digraph</i>, dualized.</remarks>
        public MaxPlus LocalEigenvalue { get; }

        /// <summary>Gets the greatest local cycle mean reachable from this component, including itself.</summary>
        /// <value>The downstream maximum, or ε if no cycle is reachable.</value>
        /// <remarks>Reachability uses the arc convention of Baccelli et al. (1992), Chapter 3.</remarks>
        public MaxPlus MaxReachableEigenvalue { get; }

        /// <summary>Gets whether this class contributes a finite right eigenvalue.</summary>
        /// <value>True if the local mean is finite and maximal downstream within the analysis tolerance.</value>
        /// <remarks>See the spectral classes of Butkovič (2010), Chapter 4, with arcs reversed.</remarks>
        public bool IsDistinguished { get; }
    }

    /// <summary>Associates one finite eigenvalue with its distinguished classes and fundamental eigenvectors.</summary>
    /// <remarks>See Gaubert (1992), doctoral thesis on max-plus linear systems, and Butkovič (2010), Chapter 4.</remarks>
    public sealed class EigenvalueEigenspace
    {
        internal EigenvalueEigenspace(MaxPlus eigenvalue, IReadOnlyList<SccSpectralComponent> classes,
            IReadOnlyList<MaxPlusVector> generators)
        {
            Eigenvalue = eigenvalue;
            DistinguishedComponents = classes;
            Generators = generators;
        }

        /// <summary>Gets the scalar λ in the right eigenproblem A ⊗ x = λ ⊗ x.</summary>
        /// <value>The largest mean in this tolerance group.</value>
        /// <remarks>See Baccelli et al. (1992), Chapter 3.</remarks>
        public MaxPlus Eigenvalue { get; }

        /// <summary>Gets the distinguished components contributing to this eigencone.</summary>
        /// <value>The contributing classes in topological order.</value>
        /// <remarks>One class can contain several critical classes; see Butkovič (2010), Chapter 4.</remarks>
        public IReadOnlyList<SccSpectralComponent> DistinguishedComponents { get; }

        /// <summary>Gets a minimal max-plus spanning set of the right eigencone.</summary>
        /// <value>One full-length vector per critical class, ordered by representative node index.</value>
        /// <remarks>These are critical Kleene columns as in Baccelli et al. (1992), Theorem 3.101.</remarks>
        public IReadOnlyList<MaxPlusVector> Generators { get; }
    }

    /// <summary>Contains the component decomposition, finite spectrum and corresponding right eigencones.</summary>
    /// <remarks>See Gaubert (1992) and Butkovič (2010), Chapter 4, on reducible matrices.</remarks>
    public sealed class ReducibleSpectrumResult
    {
        internal ReducibleSpectrumResult(IReadOnlyList<SccSpectralComponent> components,
            IReadOnlyList<MaxPlus> eigenvalues, IReadOnlyList<EigenvalueEigenspace> eigenspaces)
        {
            Components = components;
            Eigenvalues = eigenvalues;
            Eigenspaces = eigenspaces;
        }

        /// <summary>Gets all components, including acyclic singletons.</summary>
        /// <value>Components in topological order, sources before their successors.</value>
        /// <remarks>Arcs point from column to row as in Baccelli et al. (1992), Chapter 3.</remarks>
        public IReadOnlyList<SccSpectralComponent> Components { get; }

        /// <summary>Gets the distinct finite right eigenvalues.</summary>
        /// <value>Values in descending order, empty for an acyclic graph.</value>
        /// <remarks>See Butkovič (2010), Chapter 4, on the spectrum of a reducible matrix.</remarks>
        public IReadOnlyList<MaxPlus> Eigenvalues { get; }

        /// <summary>Gets the eigenspaces in the same order as <see cref="Eigenvalues"/>.</summary>
        /// <value>One eigenspace per distinct finite eigenvalue.</value>
        /// <remarks>See Gaubert (1992) and Butkovič (2010), Chapter 4.</remarks>
        public IReadOnlyList<EigenvalueEigenspace> Eigenspaces { get; }
    }

    /// <summary>Computes the complete finite right spectrum of a square max-plus matrix.</summary>
    /// <remarks>
    /// A finite A[i,j] induces j → i, so the support of a right eigenvector is closed under
    /// successors. A cyclic class is distinguished exactly when no reachable class has a larger
    /// mean. See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>,
    /// Chapter 3; Gaubert (1992), doctoral thesis on max-plus linear systems; and Butkovič (2010),
    /// <i>Max-linear Systems: Theory and Algorithms</i>, Chapter 4 (opposite arc convention).
    /// </remarks>
    public static class ReducibleSpectrum
    {
        /// <summary>Decomposes the graph and computes all finite eigenvalues and their eigencones.</summary>
        /// <param name="matrix">A square matrix of finite weights and ε entries.</param>
        /// <param name="tolerance">Finite non-negative tolerance for grouping means, criticality and verification.</param>
        /// <returns>The components and verified eigenspaces; empty and acyclic matrices have no finite spectrum.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
        /// <exception cref="ArgumentException">The matrix is not square or contains Top.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative or non-finite.</exception>
        /// <exception cref="InvalidOperationException">A cycle mean or a verified basis could not be computed.</exception>
        /// <remarks>Uses the distinguished-class criterion of Butkovič (2010), Chapter 4, and checks
        /// A ⊗ v ≈ λ ⊗ v on the original matrix for every returned generator.</remarks>
        public static ReducibleSpectrumResult Analyze(MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
        {
            var (components, groups) = Decompose(matrix, tolerance);
            var spaces = groups.Select(group => new EigenvalueEigenspace(group.Key, group.ToList().AsReadOnly(),
                ComputeGenerators(matrix, group, tolerance))).ToList();
            return new ReducibleSpectrumResult(components, groups.Select(g => g.Key).ToList().AsReadOnly(),
                spaces.AsReadOnly());
        }

        /// <summary>Finds all finite right eigenvalues without constructing the eigencones.</summary>
        /// <param name="matrix">A square matrix of finite weights and ε entries.</param>
        /// <param name="tolerance">Finite non-negative tolerance for comparing cycle means.</param>
        /// <returns>Distinct values in descending order, retaining the greatest mean of each tolerance group.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
        /// <exception cref="ArgumentException">The matrix is not square or contains Top.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative or non-finite.</exception>
        /// <exception cref="InvalidOperationException">A cyclic component has no representable finite mean.</exception>
        /// <remarks>Combines Karp (1978) on individual components with the spectral criterion of Butkovič (2010), Chapter 4.</remarks>
        public static IReadOnlyList<MaxPlus> AllEigenvalues(MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
            => Decompose(matrix, tolerance).Groups.Select(g => g.Key).ToList().AsReadOnly();

        /// <summary>Computes a minimal generating set for one finite right eigenvalue.</summary>
        /// <param name="matrix">A square matrix of finite weights and ε entries.</param>
        /// <param name="eigenvalue">The eigenvalue to look up within the specified tolerance.</param>
        /// <param name="tolerance">Finite non-negative tolerance for comparing means and checking eigenvectors.</param>
        /// <returns>Critical columns for the matching spectral value, or an empty list if there is no match.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
        /// <exception cref="ArgumentException">The matrix is not square or contains Top.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative or non-finite.</exception>
        /// <exception cref="InvalidOperationException">A cycle mean or a verified basis could not be computed.</exception>
        /// <remarks>See Baccelli et al. (1992), Theorem 3.101, applied to the admissible subgraph.</remarks>
        public static IReadOnlyList<MaxPlusVector> EigenconeGenerators(MaxPlusMatrix matrix, MaxPlus eigenvalue,
            double tolerance = MaxPlusTolerance.Default)
        {
            foreach (var group in Decompose(matrix, tolerance).Groups)
                if (group.Key.ApproximatelyEquals(eigenvalue, tolerance))
                    return ComputeGenerators(matrix, group, tolerance);
            return Array.Empty<MaxPlusVector>();
        }

        private static (IReadOnlyList<SccSpectralComponent> Components,
            List<IGrouping<MaxPlus, SccSpectralComponent>> Groups) Decompose(MaxPlusMatrix matrix, double tolerance)
        {
            PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));
            MaxPlusTolerance.Validate(tolerance);
            var n = matrix.Rows;
            PrecedenceGraph.BuildCsrFromMatrix(matrix, out var start, out var to, out var weight);
            var sccs = PrecedenceGraph.ComputeSccsFromCsr(n, start, to);
            var owner = BuildNodeToSccMap(n, sccs);
            var local = new MaxPlus[sccs.Count];
            var reachable = new MaxPlus[sccs.Count];

            // Tarjan emits sinks first, so every proper successor already has its downstream maximum.
            for (var c = 0; c < sccs.Count; c++)
            {
                local[c] = ComputeSccKarpEigenvalue(c, sccs[c], owner, matrix, start, to, weight);
                if (!local[c].IsFinite && (sccs[c].Count > 1 || local[c].IsTop))
                    throw new InvalidOperationException("A cyclic component has no representable finite mean.");

                var best = local[c];
                foreach (var u in sccs[c])
                    for (var e = start[u]; e < start[u + 1]; e++)
                    {
                        var successor = owner[to[e]];
                        if (successor != c && reachable[successor] > best)
                            best = reachable[successor];
                    }
                reachable[c] = best;
            }

            // Each finite downstream maximum is attained in a distinguished class. Compare
            // against the largest member of each group, since approximate equality is not transitive.
            var level = new Dictionary<MaxPlus, MaxPlus>();
            var representative = MaxPlus.Epsilon;
            foreach (var mean in reachable.Distinct().OrderByDescending(x => x))
            {
                if (!mean.ApproximatelyEquals(representative, tolerance))
                    representative = mean;
                level.Add(mean, representative);
            }

            var components = new List<SccSpectralComponent>(sccs.Count);
            for (var c = sccs.Count - 1; c >= 0; c--)
            {
                var distinguished = local[c].IsFinite && local[c].ApproximatelyEquals(level[reachable[c]], tolerance);
                components.Add(new SccSpectralComponent(sccs[c], local[c], reachable[c], distinguished));
            }
            var groups = components.Where(c => c.IsDistinguished)
                .GroupBy(c => level[c.MaxReachableEigenvalue]).OrderByDescending(g => g.Key).ToList();
            return (components.AsReadOnly(), groups);
        }

        private static IReadOnlyList<MaxPlusVector> ComputeGenerators(MaxPlusMatrix matrix,
            IGrouping<MaxPlus, SccSpectralComponent> group, double tolerance)
        {
            var lambda = group.Key;
            var n = matrix.Rows;
            // Admissibility (downstream maximum <= λ) is successor-closed. Within that
            // restriction, rows unreachable from every candidate column are identically ε.
            var nodes = group.SelectMany(c => c.Nodes).ToList();
            var candidate = new SccSpectralComponent?[n];
            var seen = new bool[n];
            foreach (var component in group)
                foreach (var u in component.Nodes)
                {
                    candidate[u] = component;
                    seen[u] = true;
                }
            for (var k = 0; k < nodes.Count; k++)
            {
                var u = nodes[k];
                for (var v = 0; v < n; v++)
                {
                    if (seen[v] || matrix[v, u].IsEpsilon) continue;
                    seen[v] = true;
                    nodes.Add(v);
                }
            }
            nodes.Sort();

            var m = nodes.Count;
            var data = new double[m * m];
            for (var i = 0; i < m; i++)
            {
                var component = candidate[nodes[i]];
                for (var j = 0; j < m; j++)
                {
                    // For means tied only up to tolerance, use the local mean inside the
                    // critical block. Otherwise a k-cycle accumulates k times the discrepancy.
                    var shift = component != null && component == candidate[nodes[j]]
                        ? component.LocalEigenvalue : lambda;
                    data[i * m + j] = matrix[nodes[i], nodes[j]].Value - shift.Value;
                }
            }
            var normalized = new MaxPlusMatrix(m, m, data, takeOwnership: true);
            var cycleTolerance = Math.Min(double.MaxValue, tolerance * Math.Max(1.0, Math.Abs(lambda.Value)));
            var plus = normalized.Plus(cycleTolerance);

            var representatives = new List<int>();
            var generators = new List<MaxPlusVector>();
            for (var j = 0; j < m; j++)
            {
                if (candidate[nodes[j]] is null || Math.Abs(plus[j, j].Value) > cycleTolerance) continue;

                // Two critical columns are proportional iff their best round trip has weight zero.
                // This tests critical-class membership without subtracting infinite coordinates.
                if (representatives.Any(r => Math.Abs(plus[r, j].Value + plus[j, r].Value) <= cycleTolerance))
                    continue;

                var column = new double[n];
                Array.Fill(column, double.NegativeInfinity);
                for (var i = 0; i < m; i++) column[nodes[i]] = plus[i, j].Value;
                column[nodes[j]] = 0.0; // The critical plus column coincides with the star column.
                var vector = new MaxPlusVector(column, takeOwnership: true);
                if (vector.Max().IsTop || !(matrix * vector).ApproximatelyEquals(lambda * vector, tolerance))
                    throw new InvalidOperationException($"Column {nodes[j]} failed eigenvector verification for λ = {lambda}.");
                representatives.Add(j);
                generators.Add(vector);
            }

            foreach (var component in group)
                if (!representatives.Any(r => candidate[nodes[r]] == component))
                    throw new InvalidOperationException($"No critical column found for the class of node {component.Nodes[0]}.");
            return generators.AsReadOnly();
        }
    }
}

/// <summary>Provides matrix extensions for the finite right spectrum and eigencones.</summary>
/// <remarks>See <see cref="Spectral.ReducibleSpectrum"/> and Butkovič (2010), Chapter 4.</remarks>
public static class ReducibleSpectrum
{
    /// <summary>Computes the component decomposition, finite eigenvalues and verified eigencone generators.</summary>
    /// <param name="matrix">A square matrix of finite weights and ε entries.</param>
    /// <param name="tolerance">Finite non-negative tolerance for spectral comparisons and verification.</param>
    /// <returns>The full right spectral analysis of the matrix.</returns>
    /// <remarks>Uses the spectral classes of Butkovič (2010), Chapter 4.</remarks>
    public static Spectral.ReducibleSpectrumResult Analyze(this MaxPlusMatrix matrix,
        double tolerance = MaxPlusTolerance.Default)
        => Spectral.ReducibleSpectrum.Analyze(matrix, tolerance);

    /// <summary>Finds the finite right spectrum without constructing eigenvectors.</summary>
    /// <param name="matrix">A square matrix of finite weights and ε entries.</param>
    /// <param name="tolerance">Finite non-negative tolerance for comparing cycle means.</param>
    /// <returns>Distinct finite eigenvalues in descending order.</returns>
    /// <remarks>See Gaubert (1992) and Butkovič (2010), Chapter 4.</remarks>
    public static IReadOnlyList<MaxPlus> AllEigenvalues(this MaxPlusMatrix matrix,
        double tolerance = MaxPlusTolerance.Default)
        => Spectral.ReducibleSpectrum.AllEigenvalues(matrix, tolerance);

    /// <summary>Finds fundamental right eigenvectors for a single eigenvalue.</summary>
    /// <param name="matrix">A square matrix of finite weights and ε entries.</param>
    /// <param name="eigenvalue">The spectral value to look up within tolerance.</param>
    /// <param name="tolerance">Finite non-negative tolerance for spectral comparisons and verification.</param>
    /// <returns>A minimal generating set, empty if no finite eigenvalue matches.</returns>
    /// <remarks>See Baccelli et al. (1992), Chapter 3, on critical Kleene columns.</remarks>
    public static IReadOnlyList<MaxPlusVector> EigenconeGenerators(this MaxPlusMatrix matrix, MaxPlus eigenvalue,
        double tolerance = MaxPlusTolerance.Default)
        => Spectral.ReducibleSpectrum.EigenconeGenerators(matrix, eigenvalue, tolerance);
}
