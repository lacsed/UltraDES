#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// A finite homogeneous continuous-time Markov chain (CTMC) whose states are Petri net
    /// <see cref="Marking"/>s, represented by its infinitesimal generator matrix <c>Q</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The generator satisfies <c>Q[i,j] ≥ 0</c> for <c>i ≠ j</c> (the transition rate from state <c>i</c> to
    /// state <c>j</c>), <c>Q[i,i] = −Σ_{j≠i} Q[i,j] ≤ 0</c>, and every row sums to zero. A state with
    /// <c>Q[i,i] = 0</c> is absorbing. The chain produced by
    /// <see cref="GeneralizedStochasticPetriNet.Solve(Marking, int, GspnSolverOptions?)"/> ranges over the
    /// <em>tangible</em> markings of the GSPN (markings in which no immediate transition is enabled), after
    /// elimination of the vanishing markings.
    /// </para>
    /// <para>
    /// References: M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, "Modelling with
    /// Generalized Stochastic Petri Nets", Wiley, 1995, Chapter 6; M. K. Molloy, "Performance analysis using
    /// stochastic Petri nets", IEEE Transactions on Computers C-31(9), 827-832, 1982.
    /// </para>
    /// </remarks>
    public sealed class ContinuousTimeMarkovChain
    {
        private const double ValidationTolerance = 1e-8;

        private readonly GspnSparseMatrix _generator;
        private readonly Dictionary<Marking, int> _stateToIndex;

        /// <summary>
        /// Initializes a new CTMC from an explicit list of states and a generator matrix, validating the
        /// generator sign pattern and zero row sums.
        /// </summary>
        /// <param name="states">
        /// The distinct states of the chain, in the order used by the rows and columns of
        /// <paramref name="generator"/>. Must not be <see langword="null"/>, must contain at least one state, and
        /// must not contain <see langword="null"/> or duplicate markings.
        /// </param>
        /// <param name="generator">
        /// The square generator matrix <c>Q</c> of order <c>states.Count</c>. Off-diagonal entries must be
        /// non-negative, diagonal entries non-positive, and each row must sum to zero (within a tolerance of
        /// <c>1e-8</c> relative to the row's absolute sum). The matrix is copied defensively.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="states"/> or <paramref name="generator"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="states"/> is empty, contains <see langword="null"/> or duplicate markings,
        /// when <paramref name="generator"/> is not square of the right order, or when it violates the generator
        /// sign pattern or zero-row-sum property.
        /// </exception>
        public ContinuousTimeMarkovChain(IReadOnlyList<Marking> states, double[,] generator)
        {
            if (states is null) throw new ArgumentNullException(nameof(states));
            if (generator is null) throw new ArgumentNullException(nameof(generator));
            if (states.Count == 0)
                throw new ArgumentException("A continuous-time Markov chain must have at least one state.", nameof(states));

            int n = states.Count;
            if (generator.GetLength(0) != n || generator.GetLength(1) != n)
                throw new ArgumentException(
                    $"The generator must be a square matrix of order {n} (the number of states).", nameof(generator));

            var index = new Dictionary<Marking, int>(n);
            for (int i = 0; i < n; i++)
            {
                var state = states[i];
                if (state is null)
                    throw new ArgumentException($"State at index {i} is null.", nameof(states));
                if (!index.TryAdd(state, i))
                    throw new ArgumentException($"Duplicate state '{state}' at index {i}.", nameof(states));
            }

            var rows = new Dictionary<int, double>[n];
            for (int i = 0; i < n; i++)
            {
                rows[i] = new Dictionary<int, double>();
                double rowSum = 0.0;
                double absSum = 0.0;
                for (int j = 0; j < n; j++)
                {
                    double v = generator[i, j];
                    if (double.IsNaN(v) || double.IsInfinity(v))
                        throw new ArgumentException($"Generator entry [{i},{j}] is not finite.", nameof(generator));
                    if (i != j && v < -ValidationTolerance)
                        throw new ArgumentException(
                            $"Off-diagonal generator entry [{i},{j}] = {v} is negative.", nameof(generator));
                    if (i == j && v > ValidationTolerance)
                        throw new ArgumentException(
                            $"Diagonal generator entry [{i},{i}] = {v} is positive.", nameof(generator));
                    if (v != 0.0) rows[i].Add(j, v);
                    rowSum += v;
                    absSum += Math.Abs(v);
                }

                if (Math.Abs(rowSum) > ValidationTolerance * Math.Max(1.0, absSum))
                    throw new ArgumentException(
                        $"Generator row {i} sums to {rowSum}, not zero.", nameof(generator));
            }

            States = states;
            _generator = new GspnSparseMatrix(rows);
            _stateToIndex = index;
        }

        /// <summary>
        /// Initializes a CTMC from data already validated by the GSPN reduction (no defensive copies).
        /// </summary>
        internal ContinuousTimeMarkovChain(Marking[] states, GspnSparseMatrix generator, Dictionary<Marking, int> stateToIndex)
        {
            States = Array.AsReadOnly(states);
            _generator = generator;
            _stateToIndex = stateToIndex;
        }

        /// <summary>
        /// Gets the states of the chain in generator row/column order. For a chain obtained from a GSPN these
        /// are the tangible reachable markings, in reachability-graph discovery order.
        /// </summary>
        public IReadOnlyList<Marking> States { get; }

        /// <summary>Gets the number of states of the chain.</summary>
        public int StateCount => States.Count;

        /// <summary>
        /// Gets a defensive copy of the infinitesimal generator matrix <c>Q</c>, where <c>Q[i,j]</c> is the
        /// transition rate from <see cref="States"/> <c>[i]</c> to <see cref="States"/> <c>[j]</c> for
        /// <c>i ≠ j</c>, and <c>Q[i,i] = −Σ_{j≠i} Q[i,j]</c>.
        /// </summary>
        public double[,] Generator => _generator.ToDense();

        /// <summary>
        /// Gets the internal sparse generator without copying, for use by the transient solver.
        /// </summary>
        internal GspnSparseMatrix SparseGenerator => _generator;

        /// <summary>
        /// Returns the generator entry <c>Q[i,j]</c>: the transition rate from state <paramref name="i"/> to
        /// state <paramref name="j"/> when <c>i ≠ j</c>, or the negative total exit rate when <c>i == j</c>.
        /// </summary>
        /// <param name="i">The source state index.</param>
        /// <param name="j">The target state index.</param>
        /// <returns>The generator entry <c>Q[i,j]</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="i"/> or <paramref name="j"/> is outside <c>[0, StateCount)</c>.
        /// </exception>
        public double Rate(int i, int j)
        {
            if ((uint)i >= (uint)StateCount) throw new ArgumentOutOfRangeException(nameof(i));
            if ((uint)j >= (uint)StateCount) throw new ArgumentOutOfRangeException(nameof(j));
            return _generator[i, j];
        }

        /// <summary>
        /// Returns the total exit rate <c>−Q[i,i] = Σ_{j≠i} Q[i,j]</c> of state <paramref name="i"/>. A zero
        /// exit rate characterizes an absorbing state.
        /// </summary>
        /// <param name="i">The state index.</param>
        /// <returns>The non-negative total exit rate of state <paramref name="i"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="i"/> is outside <c>[0, StateCount)</c>.
        /// </exception>
        public double ExitRate(int i)
        {
            if ((uint)i >= (uint)StateCount) throw new ArgumentOutOfRangeException(nameof(i));
            return -_generator[i, i];
        }

        /// <summary>
        /// Attempts to find the generator index of <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The marking to look up. Must not be <see langword="null"/>.</param>
        /// <param name="index">
        /// When this method returns <see langword="true"/>, contains the index of <paramref name="marking"/> in
        /// <see cref="States"/>; otherwise <c>−1</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if <paramref name="marking"/> is a state of this chain; otherwise
        /// <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> is <see langword="null"/>.
        /// </exception>
        public bool TryGetStateIndex(Marking marking, out int index)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _stateToIndex.TryGetValue(marking, out index);
        }

    }
}
