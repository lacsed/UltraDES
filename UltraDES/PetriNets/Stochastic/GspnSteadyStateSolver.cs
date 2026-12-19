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
    /// Irreducible systems are solved either by sparse elimination with one reference state
    /// or by power iteration on the uniformized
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
        public static double[] Solve(GspnSparseMatrix q, double[] initial, GspnSolverOptions options)
        {
            var scc = q.Components();
            var weights = TerminalWeights(q, scc, initial);
            var result = new double[q.Count];
            var position = new int[q.Count];
            foreach (int id in scc.TerminalSccIds)
            {
                if (weights[id] == 0.0) continue;
                var members = scc.Sccs[id];
                int k = members.Length;
                if (k == 1)
                {
                    result[members[0]] = weights[id];
                    continue;
                }
                for (int i = 0; i < k; i++) position[members[i]] = i;
                var local = q;
                if (k != q.Count)
                {
                    var rows = new Dictionary<int, double>[k];
                    for (int i = 0; i < k; i++)
                    {
                        rows[i] = new();
                        foreach (var (j, rate) in q.Row(members[i])) rows[i].Add(position[j], rate);
                    }
                    local = new GspnSparseMatrix(rows);
                }
                bool direct = options.Method == GspnSolverMethod.Direct ||
                    (options.Method != GspnSolverMethod.Iterative && k <= options.DirectThreshold);
                var pi = direct ? StationaryDirect(local) : StationaryIterative(local, options);
                for (int i = 0; i < k; i++) result[members[i]] = weights[id] * pi[i];
            }
            return Normalize(result);
        }

        private static double[] TerminalWeights(GspnSparseMatrix q, BehaviourSccResult scc, double[] initial)
        {
            var weights = new double[scc.SccCount];
            if (scc.TerminalSccIds.Length == 1)
            {
                weights[scc.TerminalSccIds[0]] = 1.0;
                return weights;
            }

            var position = new int[q.Count];
            int count = 0;
            for (int i = 0; i < q.Count; i++)
            {
                int id = scc.VertexToScc[i];
                if (scc.IsTerminal[id]) weights[id] += initial[i];
                else position[i] = count++;
            }
            if (count == 0) return weights;

            var rows = new Dictionary<int, double>[count];
            for (int i = 0; i < q.Count; i++)
            {
                if (scc.IsTerminal[scc.VertexToScc[i]]) continue;
                var row = rows[position[i]] = new Dictionary<int, double>();
                foreach (var (j, rate) in q.Row(i))
                {
                    if (j == i) continue;
                    int id = scc.VertexToScc[j];
                    GspnSparseMatrix.Add(row, scc.IsTerminal[id] ? count + id : position[j], rate);
                }
            }
            var flow = new GspnTransientFlow(new GspnSparseMatrix(rows));
            for (int i = 0; i < q.Count; i++)
                if (!scc.IsTerminal[scc.VertexToScc[i]]) flow.AddInflow(position[i], initial[i]);
            var absorbed = new Dictionary<int, double>();
            flow.Drain(absorbed);
            foreach (var (id, probability) in absorbed) weights[id] += probability;
            return weights;
        }

        private static double[] StationaryDirect(GspnSparseMatrix q)
        {
            // Fix the last state's mass at one. Its outgoing flow drives all other
            // balance equations, with returns to the reference state as exits.
            int root = q.Count - 1;
            var rows = new Dictionary<int, double>[root];
            for (int i = 0; i < root; i++)
            {
                rows[i] = new();
                foreach (var (j, rate) in q.Row(i))
                    if (i != j) rows[i].Add(j, rate);
            }
            var flow = new GspnTransientFlow(new GspnSparseMatrix(rows));
            foreach (var (j, rate) in q.Row(root))
                if (j != root) flow.AddInflow(j, rate);
            var pi = new double[q.Count];
            pi[root] = 1.0;
            flow.Drain(new Dictionary<int, double>(), pi);
            return Normalize(pi);
        }

        private static double[] StationaryIterative(GspnSparseMatrix q, GspnSolverOptions options)
        {
            int k = q.Count;
            var exit = new double[k];
            double maxExit = 0.0;
            for (int i = 0; i < k; i++)
            {
                exit[i] = -q[i, i];
                maxExit = Math.Max(maxExit, exit[i]);
            }
            double nu = 1.5 * maxExit;
            var pi = new double[k];
            Array.Fill(pi, 1.0 / k);
            var next = new double[k];
            var incoming = new double[k];
            var fast = q.Components(maxExit * Math.Sqrt(options.Tolerance));
            var mass = new double[fast.SccCount];
            var arrivals = new double[fast.SccCount];
            var departures = new double[fast.SccCount];
            for (int iteration = 0; iteration < options.MaxIterations; iteration++)
            {
                Array.Clear(incoming, 0, k);
                for (int i = 0; i < k; i++)
                    foreach (var (j, rate) in q.Row(i))
                        if (j != i) incoming[j] += pi[i] * rate;

                double diff = 0.0, residual = 0.0;
                for (int i = 0; i < k; i++)
                {
                    double outgoing = pi[i] * exit[i];
                    double balance = incoming[i] - outgoing;
                    next[i] = pi[i] + balance / nu;
                    diff += Math.Abs(next[i] - pi[i]);
                    double scale = incoming[i] + outgoing;
                    if (scale > 0.0) residual = Math.Max(residual, Math.Abs(balance) / scale);
                }
                if (diff < options.Tolerance)
                {
                    if (fast.SccCount > 1 && RebalanceSlowFlows(q, fast, pi, mass, arrivals, departures, options.Tolerance))
                        continue;
                    if (residual < options.Tolerance) return Normalize(pi);
                }
                Normalize(next);
                (pi, next) = (next, pi);
            }
            throw new InvalidOperationException(
                $"The iterative steady-state solver did not converge within {options.MaxIterations} iterations " +
                $"(tolerance {options.Tolerance}). Increase MaxIterations or use the Direct solver.");
        }

        // Large internal rates can mask an imbalance across a slow cut even in the
        // relative state residual. Take one uniformized step on the component masses
        // alone, then resume the full iteration and recheck both residuals.
        private static bool RebalanceSlowFlows(GspnSparseMatrix q, BehaviourSccResult fast, double[] pi,
            double[] mass, double[] arrivals, double[] departures, double tolerance)
        {
            Array.Clear(mass, 0, mass.Length);
            Array.Clear(arrivals, 0, arrivals.Length);
            Array.Clear(departures, 0, departures.Length);
            for (int i = 0; i < q.Count; i++)
            {
                int source = fast.VertexToScc[i];
                mass[source] += pi[i];
                foreach (var (j, rate) in q.Row(i))
                {
                    int target = fast.VertexToScc[j];
                    if (source == target) continue;
                    double flow = pi[i] * rate;
                    departures[source] += flow;
                    arrivals[target] += flow;
                }
            }
            double maxRate = 0.0;
            bool balanced = true;
            for (int c = 0; c < mass.Length; c++)
            {
                if (mass[c] > 0.0) maxRate = Math.Max(maxRate, departures[c] / mass[c]);
                if (Math.Abs(arrivals[c] - departures[c]) > tolerance * (arrivals[c] + departures[c]))
                    balanced = false;
            }
            if (balanced) return false;
            for (int i = 0; i < q.Count; i++)
            {
                int c = fast.VertexToScc[i];
                if (mass[c] > 0.0)
                    pi[i] *= 1.0 + (arrivals[c] - departures[c]) / (1.5 * maxRate * mass[c]);
            }
            Normalize(pi);
            return true;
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
