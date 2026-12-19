#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UltraDES.PetriNets.Stochastic;

namespace UltraDES.PetriNets;

/// <summary>Controls Poisson truncation and the starting marking for transient analysis.</summary>
/// <remarks>
/// Jensen's randomization (1953) permits any rate at least as large as the maximum exit rate.
/// See W. J. Stewart, Introduction to the Numerical Solution of Markov Chains (1994).
/// </remarks>
public sealed class GspnTransientOptions
{
    /// <summary>Creates options with the default truncation, rate and initial marking.</summary>
    public GspnTransientOptions() { }

    /// <summary>Gets or sets the permitted Poisson tail mass, strictly between zero and one. Defaults to 1e-10.</summary>
    public double Tolerance { get; set; } = 1e-10;

    /// <summary>Gets or sets the positive limit on sparse matrix products per solve or series. Defaults to one million.</summary>
    public int MaxIterations { get; set; } = 1_000_000;

    /// <summary>Gets or sets the finite, nonnegative fractional increase over the maximum exit rate. Defaults to zero.</summary>
    public double UniformizationSafetyFactor { get; set; }

    /// <summary>Gets or sets the finite starting marking for GSPN calls without an explicit marking. Defaults to zero tokens everywhere.</summary>
    public Marking InitialMarking { get; set; } = Marking.Of();
}

/// <summary>State probabilities and integrated state occupancies at one CTMC observation time.</summary>
/// <remarks>
/// Vectors follow generator order. See D. Gross and D. R. Miller, The randomization technique as a
/// modeling tool and solution procedure for transient Markov processes, Operations Research 32 (1984).
/// </remarks>
public sealed class CtmcTransientResult
{
    internal CtmcTransientResult(double time, double[] probabilities, double[] sojourns, double rate,
        int left, int right, double errorBound)
    {
        Time = time;
        StateProbabilities = Array.AsReadOnly(probabilities);
        CumulativeSojournTimes = Array.AsReadOnly(sojourns);
        UniformizationRate = rate;
        LeftTruncation = left;
        RightTruncation = right;
        ErrorBound = errorBound;
    }

    /// <summary>Gets the elapsed time since initialization.</summary>
    public double Time { get; }

    /// <summary>Gets the distribution at the observation time, in CTMC state order.</summary>
    public IReadOnlyList<double> StateProbabilities { get; }

    /// <summary>Gets the expected time spent in each state from zero to <see cref="Time"/>, summing to that time.</summary>
    public IReadOnlyList<double> CumulativeSojournTimes { get; }

    /// <summary>Gets the Poisson clock rate, or zero for a chain with no exits.</summary>
    public double UniformizationRate { get; }

    /// <summary>Gets the first retained Poisson count, inclusive.</summary>
    public int LeftTruncation { get; }

    /// <summary>Gets the last retained Poisson count, inclusive.</summary>
    public int RightTruncation { get; }

    /// <summary>Gets an upper bound on omitted Poisson mass, excluding floating-point roundoff.</summary>
    /// <remarks>Also bounds each probability error and, multiplied by time, each sojourn error.</remarks>
    public double ErrorBound { get; }
}

/// <summary>Transient marking, token and firing statistics for a generalized stochastic Petri net.</summary>
/// <remarks>
/// Immediate firings take zero time. The distribution at zero is the distribution after resolving
/// initial immediate choices. See M. Ajmone Marsan et al., Modelling with Generalized Stochastic
/// Petri Nets (1995), Chapters 3 and 6.
/// </remarks>
public sealed class GspnTransientResult
{
    internal GspnTransientResult(CtmcTransientResult result, GspnReduction reduction, IEnumerable<Place> places,
        Dictionary<Transition, double> throughputs)
    {
        CtmcResult = result;
        var probabilities = new Dictionary<Marking, double>();
        var sojourns = new Dictionary<Marking, double>();
        var tokens = places.ToDictionary(p => p, p => 0.0);
        var cumulative = new Dictionary<Place, double>(tokens);
        for (int i = 0; i < reduction.Tangible.Length; i++)
        {
            var marking = reduction.Tangible[i];
            double probability = result.StateProbabilities[i];
            double duration = result.CumulativeSojournTimes[i];
            probabilities[marking] = probability;
            sojourns[marking] = duration;
            foreach (var place in places)
            {
                double count = marking[place] ?? 0u;
                tokens[place] += probability * count;
                cumulative[place] += duration * count;
            }

            foreach (var (transition, rate) in reduction.TimedFirings[i])
                throughputs[transition] += probability * rate;
        }

        foreach (var marking in reduction.Vanishing)
            probabilities[marking] = sojourns[marking] = 0.0;

        MarkingProbabilities = new ReadOnlyDictionary<Marking, double>(probabilities);
        CumulativeSojournTimes = new ReadOnlyDictionary<Marking, double>(sojourns);
        ExpectedTokensByPlace = new ReadOnlyDictionary<Place, double>(tokens);
        CumulativeExpectedTokensByPlace = new ReadOnlyDictionary<Place, double>(cumulative);
        ExpectedTransitionThroughput = new ReadOnlyDictionary<Transition, double>(throughputs);
    }

    /// <summary>Gets the elapsed time since initialization.</summary>
    public double Time => CtmcResult.Time;

    /// <summary>Gets probabilities for all reachable markings, including zero for vanishing markings.</summary>
    public IReadOnlyDictionary<Marking, double> MarkingProbabilities { get; }

    /// <summary>Gets expected time in each reachable marking, including zero for vanishing markings.</summary>
    public IReadOnlyDictionary<Marking, double> CumulativeSojournTimes { get; }

    /// <summary>Gets the mean number of tokens in each place at the observation time.</summary>
    public IReadOnlyDictionary<Place, double> ExpectedTokensByPlace { get; }

    /// <summary>Gets the integral of each place's expected token count from zero to the observation time.</summary>
    public IReadOnlyDictionary<Place, double> CumulativeExpectedTokensByPlace { get; }

    /// <summary>Gets expected firings per unit time for each timed and immediate transition.</summary>
    /// <remarks>Includes immediate cascades due to timed firings, excluding the initial zero-time burst.</remarks>
    public IReadOnlyDictionary<Transition, double> ExpectedTransitionThroughput { get; }

    /// <summary>Gets the underlying CTMC result in tangible marking discovery order.</summary>
    public CtmcTransientResult CtmcResult { get; }
}

/// <summary>Computes transient distributions and integrated rewards by sparse uniformization.</summary>
/// <remarks>
/// <para>For a Poisson clock of rate q, each tick applies P = I + Q/q. Conditional on k ticks by
/// time t, the k+1 intervals have equal mean length t/(k+1). Thus the same Poisson weights mix
/// both the final distributions and the running averages of the first k+1 distributions.</para>
/// <para>References: A. Jensen, Markoff chains as an aid in the study of Markoff processes (1953);
/// D. Gross and D. R. Miller, Operations Research 32 (1984), 343-361; B. L. Fox and P. W. Glynn,
/// Computing Poisson Probabilities, CACM 31 (1988), 440-445; W. J. Stewart, Introduction to the
/// Numerical Solution of Markov Chains (1994).</para>
/// </remarks>
public static class GspnTransientSolver
{
    /// <summary>Computes a CTMC distribution and cumulative sojourn times by Jensen's uniformization.</summary>
    /// <param name="ctmc">The finite chain in generator order.</param>
    /// <param name="time">Finite, nonnegative elapsed time.</param>
    /// <param name="initialDistribution">Nonnegative probabilities summing to one, or null for a start in state zero.</param>
    /// <param name="options">Numerical settings, or null for defaults.</param>
    /// <returns>The transient solution and Poisson truncation diagnostics.</returns>
    /// <remarks>Uses Jensen's randomization (1953) with mode-scaled weights following Fox and Glynn (1988).</remarks>
    /// <exception cref="ArgumentNullException">The chain is null.</exception>
    /// <exception cref="ArgumentException">The supplied vector is not a probability distribution over the states.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time or numerical settings are invalid.</exception>
    /// <exception cref="InvalidOperationException">The required rate is not finite or the iteration limit is insufficient.</exception>
    public static CtmcTransientResult SolveTransient(this ContinuousTimeMarkovChain ctmc, double time,
        double[]? initialDistribution = null, GspnTransientOptions? options = null) =>
        ctmc.SolveTransientSeries(new[] { time }, initialDistribution, options)[0];

    /// <summary>Solves a series of CTMC observations with one sequence of sparse matrix products.</summary>
    /// <param name="ctmc">The finite chain in generator order.</param>
    /// <param name="times">Finite, nonnegative elapsed times in any order.</param>
    /// <param name="initialDistribution">Initial probabilities in state order, or null for unit mass in state zero.</param>
    /// <param name="options">Numerical settings, or null for defaults.</param>
    /// <returns>One result per input time, preserving order and duplicates.</returns>
    /// <remarks>
    /// The embedded chain in Jensen's method (1953) is independent of time. The existing generator is
    /// scanned once without copying it; each subsequent product visits only the stored nonzero entries.
    /// </remarks>
    public static IReadOnlyList<CtmcTransientResult> SolveTransientSeries(this ContinuousTimeMarkovChain ctmc,
        IEnumerable<double> times, double[]? initialDistribution = null, GspnTransientOptions? options = null)
    {
        if (ctmc is null) throw new ArgumentNullException(nameof(ctmc));
        options ??= new GspnTransientOptions();
        var observations = Validate(times, options);
        int n = ctmc.StateCount;
        var initial = new double[n];
        if (initialDistribution is null)
            initial[0] = 1.0;
        else
        {
            if (initialDistribution.Length != n || initialDistribution.Any(p => !(p >= 0 && p <= 1)) ||
                Math.Abs(initialDistribution.Sum() - 1.0) > 1e-12)
                throw new ArgumentException("Expected one probability per state, summing to one.", nameof(initialDistribution));
            Array.Copy(initialDistribution, initial, n);
        }

        return Uniformize(ctmc.SparseGenerator, initial, observations, options);
    }

    /// <summary>Computes the expected state reward at the observation time.</summary>
    /// <param name="result">The transient solution.</param>
    /// <param name="rewardVector">One finite reward per state in generator order.</param>
    /// <returns>The dot product of the transient distribution and the rewards.</returns>
    /// <remarks>State rewards use the transient distribution of Gross and Miller (1984) without a new solve.</remarks>
    public static double ExpectedReward(this CtmcTransientResult result, double[] rewardVector) =>
        Dot((result ?? throw new ArgumentNullException(nameof(result))).StateProbabilities, rewardVector);

    /// <summary>Computes the expected integral of a state reward rate from zero to the observation time.</summary>
    /// <param name="result">The transient solution.</param>
    /// <param name="rewardVector">One finite reward rate per state in generator order.</param>
    /// <returns>The dot product of cumulative sojourn times and reward rates.</returns>
    /// <remarks>Integrating the state probabilities in Jensen's expansion (1953) gives the expected occupancies.</remarks>
    public static double ExpectedCumulativeReward(this CtmcTransientResult result, double[] rewardVector) =>
        Dot((result ?? throw new ArgumentNullException(nameof(result))).CumulativeSojournTimes, rewardVector);

    private static double Dot(IReadOnlyList<double> vector, double[] rewardVector)
    {
        if (rewardVector is null) throw new ArgumentNullException(nameof(rewardVector));
        if (rewardVector.Length != vector.Count)
            throw new ArgumentException("Expected one reward per state.", nameof(rewardVector));
        double sum = 0;
        for (int i = 0; i < vector.Count; i++)
        {
            if (double.IsNaN(rewardVector[i]) || double.IsInfinity(rewardVector[i]))
                throw new ArgumentException("Rewards must be finite.", nameof(rewardVector));
            sum += vector[i] * rewardVector[i];
        }
        return sum;
    }

    /// <summary>Solves a GSPN from the configured starting marking after resolving immediate choices.</summary>
    /// <param name="gspn">A fully configured stochastic net.</param>
    /// <param name="time">Finite, nonnegative elapsed time.</param>
    /// <param name="options">Settings including <see cref="GspnTransientOptions.InitialMarking"/>; null starts with zero tokens.</param>
    /// <returns>Marking probabilities, sojourns, token rewards and firing rates.</returns>
    /// <remarks>At zero, immediate choices have already been resolved as in Ajmone Marsan et al. (1995).</remarks>
    public static GspnTransientResult SolveTransient(this GeneralizedStochasticPetriNet gspn, double time,
        GspnTransientOptions? options = null) => gspn.SolveTransientSeries(new[] { time }, options)[0];

    /// <summary>Solves a GSPN from an explicit starting marking, as in steady-state analysis.</summary>
    /// <param name="gspn">A fully configured stochastic net.</param>
    /// <param name="m0">Finite initial marking, overriding the marking in the options.</param>
    /// <param name="time">Finite, nonnegative elapsed time.</param>
    /// <param name="options">Numerical settings, or null for defaults.</param>
    /// <returns>Marking probabilities, sojourns, token rewards and firing rates.</returns>
    /// <remarks>Uses the tangible chain of Ajmone Marsan et al. (1995) without computing a stationary distribution.</remarks>
    public static GspnTransientResult SolveTransient(this GeneralizedStochasticPetriNet gspn, Marking m0,
        double time, GspnTransientOptions? options = null) => gspn.SolveTransientSeries(m0, new[] { time }, options)[0];

    /// <summary>Solves several GSPN observations using a single reachability graph and reduction.</summary>
    /// <param name="gspn">A fully configured stochastic net.</param>
    /// <param name="times">Finite, nonnegative elapsed times in any order.</param>
    /// <param name="options">Settings including <see cref="GspnTransientOptions.InitialMarking"/>; null starts with zero tokens.</param>
    /// <returns>One solution per input time, preserving order and duplicates.</returns>
    /// <remarks>All observations share the reduction of Ajmone Marsan et al. (1995) and Jensen's embedded chain (1953).</remarks>
    public static IReadOnlyList<GspnTransientResult> SolveTransientSeries(this GeneralizedStochasticPetriNet gspn,
        IEnumerable<double> times, GspnTransientOptions? options = null)
    {
        options ??= new GspnTransientOptions();
        return gspn.SolveTransientSeries(options.InitialMarking, times, options);
    }

    /// <summary>Solves a GSPN observation series from an explicit tangible or vanishing marking.</summary>
    /// <param name="gspn">A fully configured stochastic net.</param>
    /// <param name="m0">Finite initial marking, overriding the marking in the options.</param>
    /// <param name="times">Finite, nonnegative elapsed times in any order.</param>
    /// <param name="options">Numerical settings, or null for defaults.</param>
    /// <returns>One solution per input time, preserving order and duplicates.</returns>
    /// <remarks>Uses the absorption system of Ajmone Marsan et al. (1995) even for initial immediate loops.</remarks>
    public static IReadOnlyList<GspnTransientResult> SolveTransientSeries(this GeneralizedStochasticPetriNet gspn,
        Marking m0, IEnumerable<double> times, GspnTransientOptions? options = null)
    {
        if (gspn is null) throw new ArgumentNullException(nameof(gspn));
        if (m0 is null) throw new ArgumentNullException(nameof(m0));
        options ??= new GspnTransientOptions();
        var observations = Validate(times, options);
        if (observations.Length == 0) return Array.Empty<GspnTransientResult>();
        foreach (var transition in gspn.Net.Transitions)
            if (!gspn.IsTimed(transition) && !gspn.IsImmediate(transition))
                throw new InvalidOperationException($"Transition '{transition}' must be configured as timed or immediate.");

        var reduction = GspnVanishingElimination.Reduce(gspn, gspn.Net.ReachabilityGraph(m0));
        // The reduction already resolves a vanishing initial marking through its immediate cascade.
        var initial = (double[])reduction.Initial.Clone();

        var solutions = Uniformize(reduction.Generator, initial, observations, options);
        var rates = solutions.Select(_ => gspn.Net.Transitions.ToDictionary(t => t, t => 0.0)).ToArray();
        ImmediateThroughputs(reduction, solutions, rates);
        return solutions.Select((s, i) => new GspnTransientResult(s, reduction, gspn.Net.Places, rates[i])).ToArray();
    }

    private static void ImmediateThroughputs(GspnReduction reduction, CtmcTransientResult[] solutions,
        Dictionary<Transition, double>[] rates)
    {
        int m = reduction.Vanishing.Length;
        if (m == 0) return;

        // Route the inflow through the sparse vanishing cascade, one observation at a time,
        // as in the steady-state throughput computation. This system concerns only vanishing
        // markings, not the uniformized CTMC.
        for (int s = 0; s < solutions.Length; s++)
        {
            var probabilities = solutions[s].StateProbabilities;
            for (int i = 0; i < reduction.Tangible.Length; i++)
            {
                if (probabilities[i] == 0) continue;
                foreach (var (v, rate) in reduction.TimedToVanishing.Row(i))
                    reduction.Flow.AddInflow(v, probabilities[i] * rate);
            }

            var visits = new double[m];
            reduction.Flow.Drain(new Dictionary<int, double>(), visits);
            for (int v = 0; v < m; v++)
                foreach (var (transition, probability) in reduction.Switching[v])
                    rates[s][transition] += visits[v] * probability;
        }
    }

    private static double[] Validate(IEnumerable<double> times, GspnTransientOptions options)
    {
        if (times is null) throw new ArgumentNullException(nameof(times));
        if (!(options.Tolerance > 0 && options.Tolerance < 1))
            throw new ArgumentOutOfRangeException(nameof(options), "Tolerance must be strictly between zero and one.");
        if (options.MaxIterations < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxIterations must be positive.");
        if (!(options.UniformizationSafetyFactor >= 0) || double.IsInfinity(options.UniformizationSafetyFactor))
            throw new ArgumentOutOfRangeException(nameof(options), "The safety factor must be finite and nonnegative.");

        var observations = times.ToArray();
        foreach (double time in observations)
            if (!(time >= 0) || double.IsInfinity(time))
                throw new ArgumentOutOfRangeException(nameof(times), time, "Observation times must be finite and nonnegative.");
        return observations;
    }

    private static (int Target, double Probability)[][] SparseRows(GspnSparseMatrix generator, double rate)
    {
        // Builds the embedded chain P = I + Q/q directly from the CSR generator, in O(nnz).
        int n = generator.Count;
        var rows = new (int Target, double Probability)[n][];
        var row = new List<(int, double)>();
        for (int i = 0; i < n; i++)
        {
            row.Clear();
            bool hasDiagonal = false;
            foreach (var (j, entry) in generator.Row(i))
            {
                double probability;
                if (j == i)
                {
                    hasDiagonal = true;
                    probability = 1.0 + entry / rate;
                }
                else
                {
                    if (entry == 0) continue;
                    probability = entry / rate;
                }
                if (probability > 0) row.Add((j, probability));
            }
            if (!hasDiagonal) row.Add((i, 1.0));
            row.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            rows[i] = row.ToArray();
        }
        return rows;
    }

    private static CtmcTransientResult[] Uniformize(GspnSparseMatrix generator, double[] initial, double[] times,
        GspnTransientOptions options)
    {
        int n = initial.Length;
        double rate = 0;
        for (int i = 0; i < n; i++)
            rate = Math.Max(rate, -generator[i, i]);
        rate *= 1 + options.UniformizationSafetyFactor;
        if (double.IsInfinity(rate) || double.IsNaN(rate))
            throw new InvalidOperationException("The uniformization rate is not finite.");

        var results = new CtmcTransientResult[times.Length];
        var windows = new List<PoissonWindow>();
        for (int s = 0; s < times.Length; s++)
        {
            double mean = rate * times[s];
            if (mean == 0)
            {
                var durations = initial.Select(p => p * times[s]).ToArray();
                results[s] = new CtmcTransientResult(times[s], (double[])initial.Clone(), durations, rate, 0, 0, 0);
            }
            else
                windows.Add(new PoissonWindow(s, mean, n, options));
        }
        if (windows.Count == 0) return results;

        // Keep just two iterates and their compensated prefix sum, irrespective of the last tick.
        var rows = SparseRows(generator, rate);
        var current = initial;
        var next = new double[n];
        var prefix = new double[n];
        var correction = new double[n];
        windows.Sort((a, b) => a.Left.CompareTo(b.Left));
        var active = new List<PoissonWindow>();
        int pending = 0;
        for (int k = 0; ; k++)
        {
            for (int i = 0; i < n; i++)
            {
                double increment = current[i] - correction[i];
                double updated = prefix[i] + increment;
                correction[i] = (updated - prefix[i]) - increment;
                prefix[i] = updated;
            }

            while (pending < windows.Count && windows[pending].Left == k)
                active.Add(windows[pending++]);
            for (int j = active.Count - 1; j >= 0; j--)
            {
                var window = active[j];
                window.Accumulate(k, current, prefix);
                if (k == window.Right)
                {
                    int s = window.Index;
                    results[s] = window.Finish(times[s], rate);
                    active[j] = active[active.Count - 1];
                    active.RemoveAt(active.Count - 1);
                }
            }
            if (pending == windows.Count && active.Count == 0) return results;

            Array.Clear(next, 0, n);
            for (int i = 0; i < n; i++)
            {
                if (current[i] == 0) continue;
                foreach (var (target, probability) in rows[i])
                    next[target] += current[i] * probability;
            }
            (current, next) = (next, current);
        }
    }

    private sealed class PoissonWindow
    {
        internal readonly int Index;
        internal readonly int Left;
        internal readonly int Right;
        private readonly double _errorBound;
        private readonly double[] _weights;
        private readonly double[] _probabilities;
        private readonly double[] _sojourns;

        internal PoissonWindow(int index, double mean, int states, GspnTransientOptions options)
        {
            Index = index;
            if (mean > options.MaxIterations) throw IterationLimit(options.MaxIterations);
            int mode = (int)mean;

            // Scale the modal probability to one (Fox and Glynn). Outward ratios decrease,
            // so w*r/(1-r) bounds each omitted tail even before division by the total weight.
            double budget = options.Tolerance / 4;
            int left = mode;
            double weight = 1;
            double lower;
            while ((lower = left == 0 ? 0 : weight * left / (mean - left)) > budget)
            {
                weight *= left / mean;
                left--;
            }

            int right = mode;
            weight = 1;
            double upper;
            while ((upper = weight * mean / (right + 1.0 - mean)) > budget)
            {
                if (right == options.MaxIterations) throw IterationLimit(options.MaxIterations);
                right++;
                weight *= mean / right;
            }

            Left = left;
            Right = right;
            _errorBound = Math.Min(options.Tolerance, 2 * Math.Max(double.Epsilon, lower + upper));
            _weights = new double[right - left + 1];
            _weights[mode - left] = 1;
            for (int k = mode; k > left; k--)
                _weights[k - left - 1] = _weights[k - left] * (k / mean);
            for (int k = mode; k < right; k++)
                _weights[k - left + 1] = _weights[k - left] * (mean / (k + 1));
            _probabilities = new double[states];
            _sojourns = new double[states];
        }

        private static InvalidOperationException IterationLimit(int limit) =>
            new InvalidOperationException($"Poisson truncation requires more than MaxIterations ({limit}) matrix products.");

        internal void Accumulate(int k, double[] current, double[] prefix)
        {
            double weight = _weights[k - Left];
            // Reordering the full sum gives sum_{j>i} Pr(N=j)/q for the coefficient of pi(0) P^i.
            // Prefixes include all steps before Left and avoid cancellation in 1 - CDF.
            double intervalWeight = weight / (k + 1.0);
            for (int i = 0; i < current.Length; i++)
            {
                _probabilities[i] += weight * current[i];
                _sojourns[i] += intervalWeight * prefix[i];
            }
        }

        internal CtmcTransientResult Finish(double time, double rate)
        {
            // Condition both mixtures on the retained window. The discarded event has probability
            // at most ErrorBound; both conditional distributions have components in [0, 1].
            double mass = _probabilities.Sum();
            double duration = _sojourns.Sum();
            for (int i = 0; i < _probabilities.Length; i++)
            {
                _probabilities[i] /= mass;
                _sojourns[i] = time * (_sojourns[i] / duration);
            }
            return new CtmcTransientResult(time, _probabilities, _sojourns, rate, Left, Right, _errorBound);
        }
    }
}
