#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// A generalized stochastic Petri net (GSPN): a <see cref="PetriNets.PetriNet"/> in which every transition
    /// is either <em>timed</em> (firing delay exponentially distributed with a positive rate) or <em>immediate</em>
    /// (fires in zero time with a positive weight and a priority level), together with the reduction to a
    /// continuous-time Markov chain and its steady-state solution.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Immediate transitions have priority over timed ones: a marking enabling at least one immediate transition
    /// is <em>vanishing</em> (the process spends zero time there), while a marking enabling only timed transitions
    /// is <em>tangible</em>. Among the immediate transitions enabled at a vanishing marking, only those of the
    /// highest priority level can fire, and the conflict is resolved probabilistically with probabilities
    /// proportional to the weights. Timed transitions fire with their configured rate under single-server
    /// semantics, or with rate multiplied by the enabling degree under infinite-server semantics; a
    /// marking-dependent rate function may be supplied instead of a constant.
    /// </para>
    /// <para>
    /// A GSPN without immediate transitions is an ordinary stochastic Petri net (SPN), whose reachable markings
    /// are all tangible and directly form the states of the embedded CTMC.
    /// </para>
    /// <para>
    /// References: M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, "Modelling with
    /// Generalized Stochastic Petri Nets", Wiley, 1995; M. Ajmone Marsan, G. Conte and G. Balbo, "A class of
    /// generalized stochastic Petri nets for the performance evaluation of multiprocessor systems", ACM
    /// Transactions on Computer Systems 2(2), 93-122, 1984; M. K. Molloy, "Performance analysis using stochastic
    /// Petri nets", IEEE Transactions on Computers C-31(9), 827-832, 1982.
    /// </para>
    /// </remarks>
    public sealed class GeneralizedStochasticPetriNet
    {
        private const int DefaultMaxMarkings = 1_000_000;

        private readonly Dictionary<Transition, TimedInfo> _timed = new Dictionary<Transition, TimedInfo>();
        private readonly Dictionary<Transition, ImmediateInfo> _immediate = new Dictionary<Transition, ImmediateInfo>();

        /// <summary>
        /// Initializes a new GSPN wrapping <paramref name="net"/>. All transitions must be configured as timed
        /// or immediate (via <see cref="WithTimedTransition(Transition, double, bool)"/>,
        /// <see cref="WithTimedTransition(Transition, Func{Marking, double}, bool)"/> or
        /// <see cref="WithImmediateTransition(Transition, double, int)"/>) before calling
        /// <see cref="Solve(Marking, int, GspnSolverOptions?)"/>.
        /// </summary>
        /// <param name="net">The underlying place/transition net. Must not be <see langword="null"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="net"/> is <see langword="null"/>.</exception>
        public GeneralizedStochasticPetriNet(PetriNet net)
        {
            Net = net ?? throw new ArgumentNullException(nameof(net));
        }

        /// <summary>Gets the underlying place/transition <see cref="PetriNets.PetriNet"/>.</summary>
        public PetriNet Net { get; }

        /// <summary>
        /// Gets the transitions configured as timed, in ordinal alias order.
        /// </summary>
        public IReadOnlyCollection<Transition> TimedTransitions =>
            _timed.Keys.OrderBy(t => t.Alias, StringComparer.Ordinal).ToArray();

        /// <summary>
        /// Gets the transitions configured as immediate, in ordinal alias order.
        /// </summary>
        public IReadOnlyCollection<Transition> ImmediateTransitions =>
            _immediate.Keys.OrderBy(t => t.Alias, StringComparer.Ordinal).ToArray();

        /// <summary>
        /// Gets a value indicating whether this net is a plain stochastic Petri net (SPN), i.e., no transition
        /// has been configured as immediate.
        /// </summary>
        public bool IsSpn => _immediate.Count == 0;

        /// <summary>
        /// Determines whether <paramref name="t"/> has been configured as a timed transition.
        /// </summary>
        /// <param name="t">The transition to test. Must not be <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if <paramref name="t"/> is timed; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        public bool IsTimed(Transition t)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            return _timed.ContainsKey(t);
        }

        /// <summary>
        /// Determines whether <paramref name="t"/> has been configured as an immediate transition.
        /// </summary>
        /// <param name="t">The transition to test. Must not be <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if <paramref name="t"/> is immediate; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        public bool IsImmediate(Transition t)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            return _immediate.ContainsKey(t);
        }

        /// <summary>
        /// Configures <paramref name="t"/> as a timed transition with constant exponential firing rate
        /// <paramref name="rate"/>.
        /// </summary>
        /// <param name="t">
        /// A transition of <see cref="Net"/> not yet configured. Must not be <see langword="null"/>.
        /// </param>
        /// <param name="rate">
        /// The firing rate <c>λ &gt; 0</c> (inverse of the mean firing delay). Must be finite and strictly
        /// positive.
        /// </param>
        /// <param name="infiniteServer">
        /// When <see langword="true"/>, the effective firing rate at marking <c>M</c> is <c>λ</c> times the
        /// enabling degree of <paramref name="t"/> at <c>M</c> (infinite-server semantics); when
        /// <see langword="false"/> (the default), the rate is <c>λ</c> regardless of the enabling degree
        /// (single-server semantics).
        /// </param>
        /// <returns>This GSPN instance, for fluent configuration.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> does not belong to <see cref="Net"/> or is already configured.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="rate"/> is not finite or not strictly positive.
        /// </exception>
        public GeneralizedStochasticPetriNet WithTimedTransition(Transition t, double rate, bool infiniteServer = false)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(rate), rate, "A timed transition rate must be finite and strictly positive.");
            return WithTimedTransition(t, _ => rate, infiniteServer);
        }

        /// <summary>
        /// Configures <paramref name="t"/> as a timed transition whose firing rate depends on the current
        /// marking through <paramref name="rate"/>.
        /// </summary>
        /// <param name="t">
        /// A transition of <see cref="Net"/> not yet configured. Must not be <see langword="null"/>.
        /// </param>
        /// <param name="rate">
        /// A function returning the base firing rate at a marking. It must return a finite, strictly positive
        /// value at every reachable marking where <paramref name="t"/> is enabled; this is validated during
        /// <see cref="Solve(Marking, int, GspnSolverOptions?)"/>. Must not be <see langword="null"/>.
        /// </param>
        /// <param name="infiniteServer">
        /// When <see langword="true"/>, the effective rate at marking <c>M</c> is <c>rate(M)</c> times the
        /// enabling degree of <paramref name="t"/> at <c>M</c>; otherwise it is <c>rate(M)</c>.
        /// </param>
        /// <returns>This GSPN instance, for fluent configuration.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="t"/> or <paramref name="rate"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> does not belong to <see cref="Net"/> or is already configured.
        /// </exception>
        public GeneralizedStochasticPetriNet WithTimedTransition(Transition t, Func<Marking, double> rate, bool infiniteServer = false)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (rate is null) throw new ArgumentNullException(nameof(rate));
            ValidateConfigurable(t);
            _timed.Add(t, new TimedInfo(rate, infiniteServer));
            return this;
        }

        /// <summary>
        /// Configures <paramref name="t"/> as an immediate transition with firing weight
        /// <paramref name="weight"/> and priority level <paramref name="priority"/>.
        /// </summary>
        /// <param name="t">
        /// A transition of <see cref="Net"/> not yet configured. Must not be <see langword="null"/>.
        /// </param>
        /// <param name="weight">
        /// The firing weight <c>w &gt; 0</c> used to resolve conflicts among enabled immediate transitions of
        /// the same priority: the firing probability is proportional to the weight. Defaults to <c>1</c>. Must
        /// be finite and strictly positive.
        /// </param>
        /// <param name="priority">
        /// The priority level, at least <c>1</c>. At a vanishing marking only the enabled immediate transitions
        /// of the highest priority level can fire. Defaults to <c>1</c>.
        /// </param>
        /// <returns>This GSPN instance, for fluent configuration.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> does not belong to <see cref="Net"/> or is already configured.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="weight"/> is not finite or not strictly positive, or when
        /// <paramref name="priority"/> is less than <c>1</c>.
        /// </exception>
        public GeneralizedStochasticPetriNet WithImmediateTransition(Transition t, double weight = 1.0, int priority = 1)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (double.IsNaN(weight) || double.IsInfinity(weight) || weight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(weight), weight, "An immediate transition weight must be finite and strictly positive.");
            if (priority < 1)
                throw new ArgumentOutOfRangeException(nameof(priority), priority, "An immediate transition priority level must be at least 1.");
            ValidateConfigurable(t);
            _immediate.Add(t, new ImmediateInfo(weight, priority));
            return this;
        }

        /// <summary>
        /// Returns the effective firing rate of the timed transition <paramref name="t"/> at marking
        /// <paramref name="m"/>: the base rate (constant or marking-dependent), multiplied by the enabling degree
        /// when <paramref name="t"/> uses infinite-server semantics.
        /// </summary>
        /// <param name="t">A transition configured as timed. Must not be <see langword="null"/>.</param>
        /// <param name="m">The marking at which to evaluate the rate. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// The effective firing rate, or <c>0</c> when <paramref name="t"/> is not enabled at <paramref name="m"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="t"/> or <paramref name="m"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> is not configured as a timed transition of this GSPN.
        /// </exception>
        /// <remarks>
        /// The enabling degree is <c>min_p floor(m[p] / W(p,t))</c> over the input places with positive arc
        /// weight; places marked with <c>ω</c> do not constrain it, and a transition without input places has
        /// enabling degree <c>1</c>. This method does not validate that a marking-dependent rate is positive;
        /// <see cref="Solve(Marking, int, GspnSolverOptions?)"/> performs that check on reachable markings.
        /// </remarks>
        public double RateOf(Transition t, Marking m)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (m is null) throw new ArgumentNullException(nameof(m));
            if (!_timed.TryGetValue(t, out var info))
                throw new ArgumentException($"Transition '{t}' is not configured as a timed transition.", nameof(t));

            if (!IsEnabledAt(t, m))
                return 0.0;

            double baseRate = info.Rate(m);
            return info.InfiniteServer ? baseRate * EnablingDegree(t, m) : baseRate;
        }

        /// <summary>
        /// Returns the firing weight of the immediate transition <paramref name="t"/>.
        /// </summary>
        /// <param name="t">A transition configured as immediate. Must not be <see langword="null"/>.</param>
        /// <returns>The strictly positive firing weight of <paramref name="t"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> is not configured as an immediate transition.
        /// </exception>
        public double WeightOf(Transition t)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (!_immediate.TryGetValue(t, out var info))
                throw new ArgumentException($"Transition '{t}' is not configured as an immediate transition.", nameof(t));
            return info.Weight;
        }

        /// <summary>
        /// Returns the priority level of the immediate transition <paramref name="t"/>.
        /// </summary>
        /// <param name="t">A transition configured as immediate. Must not be <see langword="null"/>.</param>
        /// <returns>The priority level (at least <c>1</c>) of <paramref name="t"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="t"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="t"/> is not configured as an immediate transition.
        /// </exception>
        public int PriorityOf(Transition t)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (!_immediate.TryGetValue(t, out var info))
                throw new ArgumentException($"Transition '{t}' is not configured as an immediate transition.", nameof(t));
            return info.Priority;
        }

        /// <summary>
        /// Builds the reachability graph from <paramref name="m0"/>, eliminates the vanishing markings, and
        /// solves the steady state of the resulting continuous-time Markov chain over the tangible markings.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of distinct reachable markings allowed before aborting exploration. Defaults to
        /// <c>1_000_000</c>. Must be at least <c>1</c>.
        /// </param>
        /// <param name="options">
        /// Steady-state solver tuning parameters, or <see langword="null"/> for the defaults (direct Gaussian
        /// elimination up to <c>100</c> states, power iteration with tolerance <c>1e-12</c> above that).
        /// </param>
        /// <returns>
        /// A <see cref="GspnSolution"/> exposing the reduced CTMC, the steady-state probability of every
        /// reachable marking, mean token counts, transition throughputs and marking-predicate probabilities.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> contains <c>ω</c> (<see langword="null"/>) tokens.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>, or when <paramref name="options"/>
        /// has a non-positive tolerance, a non-positive iteration limit or a non-positive direct threshold.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when some transition of <see cref="Net"/> is not configured, when a marking-dependent rate is
        /// not finite and strictly positive at an enabled reachable marking, or when the net contains a
        /// <em>timeless trap</em> (a closed set of vanishing markings with no path to a tangible marking).
        /// </exception>
        /// <exception cref="UltraDES.Systems.StateSpaceLimitExceededException">
        /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered (including
        /// when the net is unbounded from <paramref name="m0"/>).
        /// </exception>
        /// <remarks>
        /// <para>
        /// Vanishing markings are eliminated by solving the absorption system <c>(I − P_VV) B = P_VT</c> exactly
        /// (Gaussian elimination with partial pivoting), which handles loops of immediate transitions; the
        /// reduced generator over tangible markings is then assembled from the timed firing rates weighted by
        /// <c>B</c>. The steady state is the unique stationary distribution when the reduced chain is
        /// irreducible; when it is reducible (for example with absorbing deadlock markings), the returned
        /// distribution is the limiting distribution reached from <paramref name="m0"/>, a mixture of the
        /// terminal components' stationary distributions weighted by absorption probabilities.
        /// </para>
        /// <para>
        /// References: M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, "Modelling with
        /// Generalized Stochastic Petri Nets", Wiley, 1995, Chapters 3 and 6; M. Ajmone Marsan, G. Conte and
        /// G. Balbo, "A class of generalized stochastic Petri nets for the performance evaluation of
        /// multiprocessor systems", ACM Transactions on Computer Systems 2(2), 93-122, 1984; M. K. Molloy,
        /// "Performance analysis using stochastic Petri nets", IEEE Transactions on Computers C-31(9), 827-832,
        /// 1982.
        /// </para>
        /// </remarks>
        public GspnSolution Solve(Marking m0, int maxMarkings = DefaultMaxMarkings, GspnSolverOptions? options = null)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            options ??= new GspnSolverOptions();
            if (double.IsNaN(options.Tolerance) || double.IsInfinity(options.Tolerance) || options.Tolerance <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(options), options.Tolerance, "Solver tolerance must be finite and strictly positive.");
            if (options.MaxIterations < 1)
                throw new ArgumentOutOfRangeException(nameof(options), options.MaxIterations, "Solver MaxIterations must be at least 1.");
            if (options.DirectThreshold < 1)
                throw new ArgumentOutOfRangeException(nameof(options), options.DirectThreshold, "Solver DirectThreshold must be at least 1.");

            var unconfigured = Net.Transitions.Where(t => !_timed.ContainsKey(t) && !_immediate.ContainsKey(t)).ToList();
            if (unconfigured.Count > 0)
                throw new InvalidOperationException(
                    "Every transition must be configured as timed or immediate before solving. Missing: " +
                    string.Join(", ", unconfigured.Select(t => $"'{t}'")) + ".");

            var graph = Net.ReachabilityGraph(m0, maxMarkings);
            var reduction = GspnVanishingElimination.Reduce(this, graph);

            int n = reduction.Tangible.Length;
            int m = reduction.Vanishing.Length;
            var chain = new ContinuousTimeMarkovChain(reduction.Tangible, reduction.Generator, reduction.TangibleIndex);

            var initial = new double[n];
            if (reduction.InitialTangibleIndex >= 0)
                initial[reduction.InitialTangibleIndex] = 1.0;
            else
                for (int k = 0; k < n; k++)
                    initial[k] = reduction.Absorption[reduction.InitialVanishingIndex, k];

            var pi = GspnSteadyStateSolver.Solve(reduction.Generator, initial, options);

            var steadyState = new Dictionary<Marking, double>(n + m);
            for (int i = 0; i < n; i++)
                steadyState[reduction.Tangible[i]] = pi[i];
            for (int v = 0; v < m; v++)
                steadyState[reduction.Vanishing[v]] = 0.0;

            var throughputs = ComputeThroughputs(reduction, pi);

            return new GspnSolution(chain, reduction.Vanishing, steadyState, throughputs, graph.Initial);
        }

        private Dictionary<Transition, double> ComputeThroughputs(GspnReduction reduction, double[] pi)
        {
            int n = reduction.Tangible.Length;
            int m = reduction.Vanishing.Length;
            var throughputs = new Dictionary<Transition, double>();

            // Timed transitions: X(t) = Σ_i π(i) · rate(t, M_i) over tangible markings enabling t.
            foreach (var t in _timed.Keys)
                throughputs[t] = 0.0;
            for (int i = 0; i < n; i++)
                foreach (var (t, rate) in reduction.TimedFirings[i])
                    throughputs[t] += pi[i] * rate;

            // Immediate transitions: X(t) = Σ_v f(v) · p_v(t), where f(v) is the steady-state visit rate of
            // vanishing marking v, satisfying f = inflow + f · P_VV with inflow(v) = Σ_i π(i) · R(i,v).
            foreach (var t in _immediate.Keys)
                throughputs[t] = 0.0;

            if (m > 0)
            {
                var inflow = new double[m];
                for (int v = 0; v < m; v++)
                    for (int i = 0; i < n; i++)
                        inflow[v] += pi[i] * reduction.TimedToVanishing[i, v];

                var a = new double[m, m];
                for (int i = 0; i < m; i++)
                    for (int j = 0; j < m; j++)
                        a[i, j] = (i == j ? 1.0 : 0.0) - reduction.VanishingJump[j, i];

                var visitRates = GspnLinearAlgebra.Solve(a, inflow);
                for (int v = 0; v < m; v++)
                    foreach (var (t, probability) in reduction.Switching[v])
                        throughputs[t] += visitRates[v] * probability;
            }

            return throughputs;
        }

        private void ValidateConfigurable(Transition t)
        {
            if (!Net.Transitions.Contains(t))
                throw new ArgumentException($"Transition '{t}' does not belong to Petri net '{Net.Name}'.", nameof(t));
            if (_timed.ContainsKey(t) || _immediate.ContainsKey(t))
                throw new ArgumentException($"Transition '{t}' is already configured as timed or immediate.", nameof(t));
        }

        private bool IsEnabledAt(Transition t, Marking m)
        {
            foreach (var p in Net.Inputs(t))
            {
                var tokens = m[p];
                if (tokens.HasValue && tokens.Value < Net.Weight(p, t))
                    return false;
            }

            return true;
        }

        private int EnablingDegree(Transition t, Marking m)
        {
            int degree = int.MaxValue;
            foreach (var p in Net.Inputs(t))
            {
                var tokens = m[p];
                if (!tokens.HasValue) continue; // ω does not constrain the enabling degree.
                int d = (int)(tokens.Value / Net.Weight(p, t));
                if (d < degree) degree = d;
            }

            return degree == int.MaxValue ? 1 : degree;
        }

        private sealed class TimedInfo
        {
            public TimedInfo(Func<Marking, double> rate, bool infiniteServer)
            {
                Rate = rate;
                InfiniteServer = infiniteServer;
            }

            public Func<Marking, double> Rate { get; }
            public bool InfiniteServer { get; }
        }

        private sealed class ImmediateInfo
        {
            public ImmediateInfo(double weight, int priority)
            {
                Weight = weight;
                Priority = priority;
            }

            public double Weight { get; }
            public int Priority { get; }
        }
    }
}
