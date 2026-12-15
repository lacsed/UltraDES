#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// The steady-state solution of a <see cref="GeneralizedStochasticPetriNet"/>: the reduced continuous-time
    /// Markov chain over tangible markings together with steady-state marking probabilities, mean token counts,
    /// transition throughputs and probabilities of marking predicates.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Vanishing markings have steady-state probability zero (the process spends zero time in them); they are
    /// reported in <see cref="SteadyState"/> with probability <c>0</c> for completeness. When the reduced chain
    /// is irreducible, <see cref="SteadyState"/> is its unique stationary distribution; when it is reducible
    /// (for example with absorbing deadlock markings), it is the limiting distribution reached from the initial
    /// marking used in <see cref="GeneralizedStochasticPetriNet.Solve(Marking, int, GspnSolverOptions?)"/>.
    /// </para>
    /// <para>
    /// References: M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, "Modelling with
    /// Generalized Stochastic Petri Nets", Wiley, 1995, Chapter 6; M. K. Molloy, "Performance analysis using
    /// stochastic Petri nets", IEEE Transactions on Computers C-31(9), 827-832, 1982.
    /// </para>
    /// </remarks>
    public sealed class GspnSolution
    {
        private readonly IReadOnlyDictionary<Marking, double> _steadyState;
        private readonly IReadOnlyDictionary<Transition, double> _throughputs;

        /// <summary>
        /// Initializes a solution from the reduced chain and the precomputed steady-state quantities.
        /// </summary>
        internal GspnSolution(
            ContinuousTimeMarkovChain chain,
            IReadOnlyList<Marking> vanishingMarkings,
            IReadOnlyDictionary<Marking, double> steadyState,
            IReadOnlyDictionary<Transition, double> throughputs,
            Marking initialMarking)
        {
            Chain = chain;
            VanishingMarkings = vanishingMarkings;
            _steadyState = steadyState;
            _throughputs = throughputs;
            InitialMarking = initialMarking;
        }

        /// <summary>
        /// Gets the reduced continuous-time Markov chain whose states are the tangible reachable markings.
        /// </summary>
        public ContinuousTimeMarkovChain Chain { get; }

        /// <summary>Gets the initial marking from which the solution was computed.</summary>
        public Marking InitialMarking { get; }

        /// <summary>
        /// Gets the tangible reachable markings (the states of <see cref="Chain"/>), in reachability-graph
        /// discovery order.
        /// </summary>
        public IReadOnlyList<Marking> TangibleMarkings => Chain.States;

        /// <summary>
        /// Gets the vanishing reachable markings (markings enabling at least one immediate transition), in
        /// reachability-graph discovery order. Each has steady-state probability zero.
        /// </summary>
        public IReadOnlyList<Marking> VanishingMarkings { get; }

        /// <summary>
        /// Gets the steady-state probability of every reachable marking: the stationary (or limiting)
        /// probability for tangible markings, and <c>0</c> for vanishing markings.
        /// </summary>
        public IReadOnlyDictionary<Marking, double> SteadyState => _steadyState;

        /// <summary>
        /// Returns the steady-state probability of <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The marking to query. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// The steady-state probability of <paramref name="marking"/>, or <c>0</c> if it is vanishing or not
        /// reachable from the initial marking.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public double Probability(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _steadyState.TryGetValue(marking, out double p) ? p : 0.0;
        }

        /// <summary>
        /// Returns the steady-state mean number of tokens in place <paramref name="p"/>:
        /// <c>Σ_M π(M) · M[p]</c> over the tangible markings.
        /// </summary>
        /// <param name="p">The place to query. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// The expected token count of <paramref name="p"/> in steady state (<c>0</c> for a place that never
        /// holds tokens).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="p"/> is <see langword="null"/>.</exception>
        public double MeanTokens(Place p)
        {
            if (p is null) throw new ArgumentNullException(nameof(p));
            double mean = 0.0;
            for (int i = 0; i < TangibleMarkings.Count; i++)
            {
                var marking = TangibleMarkings[i];
                double tokens = marking[p] ?? 0u;
                mean += _steadyState[marking] * tokens;
            }

            return mean;
        }

        /// <summary>
        /// Returns the steady-state throughput (expected number of firings per unit time) of transition
        /// <paramref name="t"/>.
        /// </summary>
        /// <param name="t">
        /// A transition of the underlying net. Must not be <see langword="null"/>.
        /// </param>
        /// <returns>
        /// For a timed transition, <c>Σ_M π(M) · rate(t, M)</c> over the tangible markings enabling
        /// <paramref name="t"/>. For an immediate transition, the throughput derived from the steady-state visit
        /// rates of the vanishing markings and the switching probabilities, <c>Σ_v f(v) · p_v(t)</c>. Returns
        /// <c>0</c> for a transition that never fires in steady state.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> is not a transition of the underlying net.
        /// </exception>
        /// <remarks>
        /// Throughputs satisfy the steady-state flow balance at every place: the weighted sum of throughputs of
        /// transitions producing tokens equals the weighted sum of throughputs of transitions consuming them
        /// (M. Ajmone Marsan et al., "Modelling with Generalized Stochastic Petri Nets", Wiley, 1995, Chapter 6).
        /// </remarks>
        public double Throughput(Transition t)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (!_throughputs.TryGetValue(t, out double x))
                throw new ArgumentException($"Transition '{t}' is not a transition of the solved GSPN.", nameof(t));
            return x;
        }

        /// <summary>
        /// Returns the steady-state probability that the marking satisfies <paramref name="predicate"/>:
        /// <c>Σ_{M : predicate(M)} π(M)</c> over the tangible markings.
        /// </summary>
        /// <param name="predicate">
        /// A predicate on markings. Must not be <see langword="null"/>. It is evaluated only on tangible
        /// markings, since vanishing markings have steady-state probability zero.
        /// </param>
        /// <returns>The steady-state probability of the set of markings satisfying <paramref name="predicate"/>.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="predicate"/> is <see langword="null"/>.
        /// </exception>
        public double ProbabilityThat(Func<Marking, bool> predicate)
        {
            if (predicate is null) throw new ArgumentNullException(nameof(predicate));
            double probability = 0.0;
            for (int i = 0; i < TangibleMarkings.Count; i++)
            {
                var marking = TangibleMarkings[i];
                if (predicate(marking))
                    probability += _steadyState[marking];
            }

            return probability;
        }
    }
}
