#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// Computes the limiting state distribution <c>π = lim_{t→∞} P(X(t) = · | X(0) ~ initial)</c> of a finite
    /// CTMC with generator <c>Q</c>, solving <c>π Q = 0</c>, <c>Σ π = 1</c> on each terminal strongly connected
    /// component and combining them with absorption probabilities when the chain is reducible.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For an irreducible chain the stationary distribution is unique and independent of the initial
    /// distribution. For a reducible chain (for example one with absorbing deadlock markings) the limiting
    /// distribution depends on the initial distribution: it is the mixture, over the terminal SCCs, of each
    /// SCC's stationary distribution weighted by the probability of being absorbed into that SCC.
    /// </para>
    /// <para>
    /// Irreducible systems are solved either by Gaussian elimination with partial pivoting (one equation of the
    /// singular system <c>π Q = 0</c> is replaced by <c>Σ π = 1</c>) or by power iteration on the uniformized
    /// chain <c>P = I + Q / ν</c> with <c>ν = 1.5 · max_i (−Q[i,i])</c>, whose diagonal entries are all at least
    /// <c>1/3</c>, guaranteeing aperiodicity.
    /// </para>
    /// <para>
    /// References: W. J. Stewart, "Introduction to the Numerical Solution of Markov Chains", Princeton
    /// University Press, 1994; A. Jensen, "Markoff chains as an aid in the study of Markoff processes",
    /// Skandinavisk Aktuarietidskrift 36, 87-91, 1953; R. E. Tarjan, "Depth-first search and linear graph
    /// algorithms", SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010
    /// </para>
    /// </remarks>
    internal static class GspnSteadyStateSolver
    {
        /// <summary>
        /// Solves for the limiting distribution of the chain with generator <paramref name="q"/> started from
        /// the distribution <paramref name="initial"/>.
        /// </summary>
        /// <param name="q">The generator matrix (rows sum to zero, non-negative off-diagonal entries).</param>
        /// <param name="initial">The initial probability distribution over the states.</param>
        /// <param name="options">Solver tuning parameters.</param>
        /// <returns>The limiting probability distribution, summing to one.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a linear system is numerically singular or the iterative solver does not converge within
        /// <see cref="GspnSolverOptions.MaxIterations"/> iterations.
        /// </exception>
        public static double[] Solve(double[,] q, double[] initial, GspnSolverOptions options)
        {
            int n = initial.Length;
            if (n == 1)
                return new[] { 1.0 };

            var adjacency = new (int TransitionIndex, int Target)[n][];
            for (int i = 0; i < n; i++)
            {
                var edges = new List<(int, int)>();
                for (int j = 0; j < n; j++)
                    if (j != i && q[i, j] > 0.0)
                        edges.Add((0, j));
                adjacency[i] = edges.ToArray();
            }

            var scc = BehaviourScc.Compute(n, adjacency);
            var terminalIds = scc.TerminalSccIds;

            var terminalVectors = new double[terminalIds.Length][];
            for (int s = 0; s < terminalIds.Length; s++)
            {
                int[] members = scc.Sccs[terminalIds[s]];
                terminalVectors[s] = TerminalSccDistribution(q, members, options);
            }

            if (terminalIds.Length == 1)
            {
                // A single terminal SCC absorbs all probability mass, regardless of transient states.
                return terminalVectors[0];
            }

            // Reducible with several terminal SCCs: weight each by its absorption probability from the initial
            // distribution. Transient states feed the terminal SCCs through the embedded jump chain.
            var transient = new List<int>();
            for (int i = 0; i < n; i++)
                if (!scc.IsTerminal[scc.VertexToScc[i]])
                    transient.Add(i);

            var weights = new double[terminalIds.Length];
            if (transient.Count == 0)
            {
                for (int s = 0; s < terminalIds.Length; s++)
                    foreach (int i in scc.Sccs[terminalIds[s]])
                        weights[s] += initial[i];
            }
            else
            {
                int tCount = transient.Count;
                var transientPos = new int[n];
                for (int i = 0; i < tCount; i++)
                    transientPos[transient[i]] = i;

                var a = new double[tCount, tCount];
                var rhs = new double[tCount, terminalIds.Length];
                for (int i = 0; i < tCount; i++)
                {
                    int state = transient[i];
                    double exit = -q[state, state];
                    a[i, i] = 1.0;
                    for (int j = 0; j < n; j++)
                    {
                        if (j == state || q[state, j] <= 0.0) continue;
                        double probability = q[state, j] / exit;
                        int cj = scc.VertexToScc[j];
                        if (!scc.IsTerminal[cj])
                            a[i, transientPos[j]] -= probability;
                        else
                            rhs[i, Array.IndexOf(terminalIds, cj)] += probability;
                    }
                }

                var absorption = GspnLinearAlgebra.SolveMultiple(a, rhs);
                for (int s = 0; s < terminalIds.Length; s++)
                {
                    foreach (int i in scc.Sccs[terminalIds[s]])
                        weights[s] += initial[i];
                    for (int i = 0; i < tCount; i++)
                        weights[s] += initial[transient[i]] * absorption[i, s];
                }
            }

            var pi = new double[n];
            for (int s = 0; s < terminalIds.Length; s++)
                for (int i = 0; i < n; i++)
                    pi[i] += weights[s] * terminalVectors[s][i];

            return Normalize(pi);
        }

        private static double[] TerminalSccDistribution(double[,] q, int[] members, GspnSolverOptions options)
        {
            int k = members.Length;
            var full = new double[q.GetLength(0)];
            if (k == 1)
            {
                full[members[0]] = 1.0;
                return full;
            }

            var sub = new double[k, k];
            for (int i = 0; i < k; i++)
                for (int j = 0; j < k; j++)
                    sub[i, j] = q[members[i], members[j]];

            var pi = StationaryIrreducible(sub, options);
            for (int i = 0; i < k; i++)
                full[members[i]] = pi[i];
            return full;
        }

        private static double[] StationaryIrreducible(double[,] q, GspnSolverOptions options)
        {
            int k = q.GetLength(0);
            bool useDirect = options.Method switch
            {
                GspnSolverMethod.Direct => true,
                GspnSolverMethod.Iterative => false,
                _ => k <= options.DirectThreshold
            };

            return useDirect ? StationaryDirect(q, k) : StationaryIterative(q, k, options);
        }

        private static double[] StationaryDirect(double[,] q, int k)
        {
            // Solve π Q = 0 with the last balance equation replaced by Σ π = 1: A = Q^T, last row all ones.
            var a = new double[k, k];
            for (int i = 0; i < k; i++)
                for (int j = 0; j < k; j++)
                    a[i, j] = q[j, i];
            for (int j = 0; j < k; j++)
                a[k - 1, j] = 1.0;

            var b = new double[k];
            b[k - 1] = 1.0;

            var pi = GspnLinearAlgebra.Solve(a, b);
            return Normalize(pi);
        }

        private static double[] StationaryIterative(double[,] q, int k, GspnSolverOptions options)
        {
            double maxExit = 0.0;
            for (int i = 0; i < k; i++)
                if (-q[i, i] > maxExit)
                    maxExit = -q[i, i];

            // ν strictly larger than every exit rate keeps all diagonal entries of P = I + Q/ν positive,
            // making the uniformized chain aperiodic so power iteration converges.
            double nu = 1.5 * maxExit;
            var p = new double[k, k];
            for (int i = 0; i < k; i++)
                for (int j = 0; j < k; j++)
                    p[i, j] = (i == j ? 1.0 : 0.0) + q[i, j] / nu;

            var pi = new double[k];
            for (int i = 0; i < k; i++)
                pi[i] = 1.0 / k;

            var next = new double[k];
            for (int iteration = 0; iteration < options.MaxIterations; iteration++)
            {
                Array.Clear(next, 0, k);
                for (int i = 0; i < k; i++)
                {
                    double mass = pi[i];
                    if (mass == 0.0) continue;
                    for (int j = 0; j < k; j++)
                        next[j] += mass * p[i, j];
                }

                double diff = 0.0;
                for (int i = 0; i < k; i++)
                    diff += Math.Abs(next[i] - pi[i]);

                var normalized = Normalize(next);
                if (diff < options.Tolerance)
                    return normalized;

                Array.Copy(normalized, pi, k);
            }

            throw new InvalidOperationException(
                $"The iterative steady-state solver did not converge within {options.MaxIterations} iterations " +
                $"(tolerance {options.Tolerance}). Increase MaxIterations or use the Direct solver.");
        }

        private static double[] Normalize(double[] vector)
        {
            double sum = 0.0;
            for (int i = 0; i < vector.Length; i++)
            {
                if (vector[i] < 0.0) vector[i] = 0.0;
                sum += vector[i];
            }

            if (sum > 0.0)
                for (int i = 0; i < vector.Length; i++)
                    vector[i] /= sum;

            return vector;
        }
    }
}
