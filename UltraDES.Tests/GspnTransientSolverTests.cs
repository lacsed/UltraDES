#nullable enable
using System;
using System.Linq;
using UltraDES.PetriNets;
using UltraDES.PetriNets.Stochastic;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Analytical and integration tests for transient CTMC and GSPN solutions.</summary>
/// <remarks>
/// Checks Jensen's randomization (1953), scaled Poisson weights (Fox and Glynn, 1988), and
/// immediate-transition reduction (Ajmone Marsan et al., Modelling with Generalized Stochastic Petri Nets, 1995).
/// </remarks>
[Trait("Area", "PetriGspn")]
public sealed class GspnTransientSolverTests
{
    private static ContinuousTimeMarkovChain Chain(double[,] generator)
    {
        var place = new Place("state");
        var states = Enumerable.Range(0, generator.GetLength(0))
            .Select(i => PetriMarking.Of((place, (uint)i))).ToArray();
        return new ContinuousTimeMarkovChain(states, generator);
    }

    private static ContinuousTimeMarkovChain BirthDeath(double lambda, double mu) =>
        Chain(new double[,] { { -lambda, lambda }, { mu, -mu } });

    private static void Close(double expected, double actual, double tolerance = 1e-10) =>
        Assert.InRange(Math.Abs(actual - expected), 0.0, tolerance);

    private static void CheckConservation(CtmcTransientResult result)
    {
        Assert.All(result.StateProbabilities, p => Assert.InRange(p, 0.0, 1.0));
        Assert.All(result.CumulativeSojournTimes, t => Assert.InRange(t, 0.0, result.Time));
        Close(1, result.StateProbabilities.Sum(), 1e-13);
        Close(result.Time, result.CumulativeSojournTimes.Sum(), 1e-13 * Math.Max(1, result.Time));
    }

    /// <summary>Compares the distribution, its integral and two signed rewards with a two-state solution.</summary>
    /// <param name="lambda">Birth rate.</param>
    /// <param name="mu">Death rate.</param>
    /// <param name="time">Elapsed time.</param>
    /// <param name="safety">Fractional increase in the Poisson clock rate.</param>
    [Theory]
    [InlineData(2.0, 3.0, 0.75, 0.0)]
    [InlineData(1.0, 1.0, 1.0, 0.0)]
    [InlineData(8.0, 0.25, 0.003, 0.5)]
    [InlineData(0.1, 0.3, 4.0, 1000.0)]
    public void BirthDeathMatchesAnalyticalProbabilitiesSojournsAndRewards(double lambda, double mu, double time, double safety)
    {
        var options = new GspnTransientOptions { UniformizationSafetyFactor = safety, Tolerance = 1e-13 };
        var result = BirthDeath(lambda, mu).SolveTransient(time, options: options);
        double sum = lambda + mu;
        double decay = Math.Exp(-sum * time);
        double p0 = (mu + lambda * decay) / sum;
        double l0 = mu * time / sum + lambda * (1 - decay) / (sum * sum);

        Assert.Equal(time, result.Time);
        Assert.Equal(Math.Max(lambda, mu) * (1 + safety), result.UniformizationRate);
        Close(p0, result.StateProbabilities[0], 1e-12);
        Close(1 - p0, result.StateProbabilities[1], 1e-12);
        Close(l0, result.CumulativeSojournTimes[0], 1e-12);
        Close(time - l0, result.CumulativeSojournTimes[1], 1e-12);
        var rewards = new[] { -2.0, 3.0 };
        Close(3 - 5 * p0, result.ExpectedReward(rewards));
        Close(3 * time - 5 * l0, result.ExpectedCumulativeReward(rewards));
        Close(time, result.ExpectedCumulativeReward(new[] { 1.0, 1.0 }));
        CheckConservation(result);
    }

    /// <summary>Checks the exact initial distribution, zero duration and independence from the caller's array.</summary>
    [Fact]
    public void TimeZeroPreservesTheInitialDistributionExactly()
    {
        var chain = BirthDeath(2, 3);
        var initial = new[] { 0.125, 0.875 };
        var result = chain.SolveTransient(0, initial);
        initial[0] = 1;
        Assert.Equal(new[] { 0.125, 0.875 }, result.StateProbabilities);
        Assert.Equal(new[] { 0.0, 0.0 }, result.CumulativeSojournTimes);
        Assert.Equal(0, result.LeftTruncation);
        Assert.Equal(0, result.RightTruncation);
        Assert.Equal(0.0, result.ErrorBound);
        Assert.Equal(3.0, result.UniformizationRate);
        Assert.Equal(new[] { 1.0, 0.0 }, chain.SolveTransient(0).StateProbabilities);
    }

    /// <summary>Checks the no-clock case for a mixture of several absorbing states.</summary>
    [Fact]
    public void ZeroGeneratorSpendsTimeInTheStartingStates()
    {
        var initial = new[] { 0.25, 0.25, 0.5 };
        var result = Chain(new double[3, 3]).SolveTransient(16, initial);
        Assert.Equal(0.0, result.UniformizationRate);
        Assert.Equal(0.0, result.ErrorBound);
        Assert.Equal(0, result.RightTruncation);
        Assert.Equal(initial, result.StateProbabilities);
        Assert.Equal(new[] { 4.0, 4.0, 8.0 }, result.CumulativeSojournTimes);
        CheckConservation(result);
    }

    /// <summary>Verifies Erlang-2 survival, integrated reliability and the limiting mean time to failure.</summary>
    [Fact]
    public void ErlangTwoReliabilityAndMeanTimeToFailureAgreeWithClosedForm()
    {
        const double lambda = 2.5;
        var chain = Chain(new double[,]
        {
            { -lambda, lambda, 0 }, { 0, -lambda, lambda }, { 0, 0, 0 }
        });
        var working = new[] { 1.0, 1.0, 0.0 };
        var results = chain.SolveTransientSeries(new[] { 0.0, 0.01, 0.4, 2.0, 500.0 });
        foreach (var result in results)
        {
            double x = lambda * result.Time;
            Close((1 + x) * Math.Exp(-x), result.ExpectedReward(working));
            Close((2 - (2 + x) * Math.Exp(-x)) / lambda, result.ExpectedCumulativeReward(working));
            CheckConservation(result);
        }
        Close(2 / lambda, results[^1].ExpectedCumulativeReward(working));
        Close(1 / lambda, results[^1].CumulativeSojournTimes[0]);
        Close(1 / lambda, results[^1].CumulativeSojournTimes[1]);
    }

    /// <summary>Tests periodic embedded dynamics, including means where the zero-count weight underflows.</summary>
    /// <param name="mean">Poisson mean for a unit-rate alternating chain.</param>
    [Theory]
    [InlineData(500.0)]
    [InlineData(1000.0)]
    [InlineData(10000.0)]
    public void LargePoissonMeansRetainEarlySojournsAndConserveMass(double mean)
    {
        var result = BirthDeath(1, 1).SolveTransient(mean);
        Assert.True(result.LeftTruncation > 0);
        Assert.True(result.LeftTruncation < mean && result.RightTruncation > mean);
        Assert.InRange(result.ErrorBound, 0.0, 1e-10);
        Close(0.5, result.StateProbabilities[0]);
        Close(mean / 2 + 0.25, result.CumulativeSojournTimes[0]);
        Close(mean / 2 - 0.25, result.CumulativeSojournTimes[1]);
        CheckConservation(result);
    }

    /// <summary>Independently sums both omitted tails using the unscaled probability recurrence.</summary>
    /// <param name="mean">A Poisson mean with representable zero-count probability.</param>
    [Theory]
    [InlineData(1e-14)]
    [InlineData(0.7)]
    [InlineData(10.0)]
    [InlineData(500.5)]
    public void TruncationBoundCoversActualOmittedMass(double mean)
    {
        var options = new GspnTransientOptions { Tolerance = 1e-9 };
        var result = BirthDeath(1, 0).SolveTransient(mean, options: options);
        double probability = Math.Exp(-mean);
        double omitted = 0;
        for (int k = 0; k < 3000; k++)
        {
            if (k < result.LeftTruncation || k > result.RightTruncation) omitted += probability;
            probability *= mean / (k + 1);
        }
        Assert.InRange(result.ErrorBound, omitted, options.Tolerance);
        Close(Math.Exp(-mean), result.StateProbabilities[0], result.ErrorBound + 1e-14);
    }

    /// <summary>Checks that unsorted, duplicate and overlapping windows agree with separate solves.</summary>
    [Fact]
    public void SeriesSharesPowersWithoutChangingInputOrderOrInitialMass()
    {
        var chain = BirthDeath(1.5, 3);
        var initial = new[] { 0.2, 0.8 };
        var times = new[] { 200.0, 0.5, 0.0, 200.0, 201.0, 0.001, 1.5, 500.0 };
        var results = chain.SolveTransientSeries(times, initial);
        Assert.Equal(times, results.Select(r => r.Time));
        Assert.Equal(new[] { 0.2, 0.8 }, initial);
        foreach (var result in results)
        {
            var single = chain.SolveTransient(result.Time, initial);
            Close(2.0 / 3 + (0.2 - 2.0 / 3) * Math.Exp(-4.5 * result.Time), result.StateProbabilities[0]);
            Close(single.StateProbabilities[0], result.StateProbabilities[0]);
            Close(single.CumulativeSojournTimes[0], result.CumulativeSojournTimes[0]);
            CheckConservation(result);
        }
        Assert.Empty(chain.SolveTransientSeries(Array.Empty<double>()));
    }

    /// <summary>Compares a multi-token model with independent-token dynamics and the existing steady-state solver.</summary>
    [Fact]
    public void InfiniteServerNetConvergesToSteadyStateAndIntegratesTokenCounts()
    {
        var up = new Place("up");
        var down = new Place("down");
        var fail = new PetriTransition("fail");
        var repair = new PetriTransition("repair");
        var net = new PetriNet(new[]
        {
            new Arc(up, fail), new Arc(fail, down), new Arc(down, repair), new Arc(repair, up)
        }, "Machines");
        int rateCalls = 0;
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(fail, _ => { rateCalls++; return 1.0; }, infiniteServer: true)
            .WithTimedTransition(repair, 3.0, infiniteServer: true);
        var initial = PetriMarking.Of((up, 4));
        var times = new[] { 100.0, 0.0, 0.25, 0.25, 1.0 };
        var results = gspn.SolveTransientSeries(initial, times);
        Assert.Equal(4, rateCalls); // Evaluated once per enabling marking for the entire series.
        Assert.Equal(times, results.Select(r => r.Time));
        foreach (var result in results)
        {
            double decay = Math.Exp(-4 * result.Time);
            double mean = 3 + decay;
            double integral = 3 * result.Time + (1 - decay) / 4;
            Close(mean, result.ExpectedTokensByPlace[up]);
            Close(4 - mean, result.ExpectedTokensByPlace[down]);
            Close(integral, result.CumulativeExpectedTokensByPlace[up]);
            Close(4 * result.Time - integral, result.CumulativeExpectedTokensByPlace[down]);
            Close(mean, result.ExpectedTransitionThroughput[fail]);
            Close(3 * (4 - mean), result.ExpectedTransitionThroughput[repair]);
            Close(1, result.MarkingProbabilities.Values.Sum());
            Close(result.Time, result.CumulativeSojournTimes.Values.Sum());
            CheckConservation(result.CtmcResult);
        }

        var steady = gspn.Solve(initial);
        foreach (var marking in steady.TangibleMarkings)
            Close(steady.Probability(marking), results[0].MarkingProbabilities[marking], 1e-12);
        Close(steady.Throughput(repair), results[0].ExpectedTransitionThroughput[repair], 1e-12);
        Close(steady.MeanTokens(up), results[0].ExpectedTokensByPlace[up], 1e-12);
    }

    /// <summary>Checks initial absorption, immediate priorities, repeated visits and timed self-returns.</summary>
    [Fact]
    public void VanishingInitialLoopSplitsMassAndCountsImmediateFirings()
    {
        var choice = new Place("choice");
        var retry = new Place("retry");
        var a = new Place("a");
        var b = new Place("b");
        var chooseA = new PetriTransition("chooseA");
        var chooseB = new PetriTransition("chooseB");
        var blocked = new PetriTransition("blocked");
        var repeat = new PetriTransition("repeat");
        var back = new PetriTransition("back");
        var leaveA = new PetriTransition("leaveA");
        var leaveB = new PetriTransition("leaveB");
        var net = new PetriNet(new[]
        {
            new Arc(choice, chooseA), new Arc(chooseA, a),
            new Arc(choice, chooseB), new Arc(chooseB, b),
            new Arc(choice, blocked), new Arc(blocked, a),
            new Arc(choice, repeat), new Arc(repeat, retry), new Arc(retry, back), new Arc(back, choice),
            new Arc(a, leaveA), new Arc(leaveA, choice), new Arc(b, leaveB), new Arc(leaveB, choice)
        }, "RepeatedChoice");
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithImmediateTransition(chooseA, 1, 2).WithImmediateTransition(chooseB, 3, 2)
            .WithImmediateTransition(blocked, 100, 1).WithImmediateTransition(repeat, 2, 2)
            .WithImmediateTransition(back).WithTimedTransition(leaveA, 2).WithTimedTransition(leaveB, 1);
        var m0 = PetriMarking.Of((choice, 1));
        var ma = PetriMarking.Of((a, 1));
        var mb = PetriMarking.Of((b, 1));
        var options = new GspnTransientOptions { InitialMarking = m0 };
        var results = gspn.SolveTransientSeries(new[] { 0.0, 0.5, 10.0 }, options);
        Close(0.25, results[0].MarkingProbabilities[ma]);
        Close(0.75, results[0].MarkingProbabilities[mb]);
        foreach (var result in results)
        {
            // After absorption the A-to-B rate is 2 * 3/4 and the B-to-A rate is 1 * 1/4.
            double decay = Math.Exp(-1.75 * result.Time);
            double pa = 1.0 / 7 + (0.25 - 1.0 / 7) * decay;
            double la = result.Time / 7 + (0.25 - 1.0 / 7) * (1 - decay) / 1.75;
            Close(pa, result.MarkingProbabilities[ma]);
            Close(1 - pa, result.MarkingProbabilities[mb]);
            Close(la, result.CumulativeSojournTimes[ma]);
            Close(result.Time - la, result.CumulativeExpectedTokensByPlace[b]);
            Assert.Equal(0.0, result.MarkingProbabilities[m0]);
            Assert.Equal(0.0, result.CumulativeSojournTimes[PetriMarking.Of((retry, 1))]);
            Assert.Equal(0.0, result.ExpectedTokensByPlace[choice]);
            double inflow = 2 * pa + (1 - pa);
            var rates = result.ExpectedTransitionThroughput;
            Close(2 * pa, rates[leaveA]);
            Close(1 - pa, rates[leaveB]);
            Close(0.25 * inflow, rates[chooseA]);
            Close(0.75 * inflow, rates[chooseB]);
            Close(0.5 * inflow, rates[repeat]);
            Close(0.5 * inflow, rates[back]);
            Assert.Equal(0.0, rates[blocked]);
            CheckConservation(result.CtmcResult);
        }
        Close(results[1].MarkingProbabilities[ma], gspn.SolveTransient(0.5, options).MarkingProbabilities[ma]);
        Close(1, gspn.SolveTransient(ma, 0, options).MarkingProbabilities[ma]);
    }

    /// <summary>Verifies that timed self-loops have throughput even when the generator is zero.</summary>
    [Fact]
    public void SingleTangibleMarkingCanHaveNonzeroThroughput()
    {
        var p = new Place("p");
        var tick = new PetriTransition("tick");
        var net = new PetriNet(new[] { new Arc(p, tick), new Arc(tick, p) }, "Clock");
        var gspn = new GeneralizedStochasticPetriNet(net).WithTimedTransition(tick, 5);
        var empty = gspn.SolveTransient(2);
        Assert.Equal(1.0, empty.MarkingProbabilities[PetriMarking.Of()]);
        Assert.Equal(0.0, empty.ExpectedTransitionThroughput[tick]);
        var result = gspn.SolveTransient(PetriMarking.Of((p, 2)), 2);
        Assert.Equal(0.0, result.CtmcResult.UniformizationRate);
        Assert.Equal(5.0, result.ExpectedTransitionThroughput[tick]);
        Assert.Equal(4.0, result.CumulativeExpectedTokensByPlace[p]);
    }

    /// <summary>Verifies rejection of invalid times before exploration or iteration.</summary>
    /// <param name="time">An invalid observation time.</param>
    [Theory]
    [InlineData(-0.5)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    public void InvalidObservationTimesAreRejected(double time)
    {
        var chain = BirthDeath(1, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => chain.SolveTransient(time));
        Assert.Throws<ArgumentOutOfRangeException>(() => chain.SolveTransientSeries(new[] { 0.0, time }));
    }

    /// <summary>Checks vector shapes, sign constraints, normalization and non-finite values.</summary>
    [Fact]
    public void InvalidProbabilityAndRewardVectorsAreRejected()
    {
        var chain = BirthDeath(1, 1);
        foreach (var invalid in new[]
        {
            new[] { 1.0 }, new[] { -0.1, 1.1 }, new[] { 0.1, 0.2 }, new[] { double.NaN, 1.0 },
            new[] { 0.0, double.PositiveInfinity }
        })
            Assert.Throws<ArgumentException>(() => chain.SolveTransient(0, invalid));

        var result = chain.SolveTransient(1);
        Assert.Throws<ArgumentException>(() => result.ExpectedReward(new[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => result.ExpectedCumulativeReward(new[] { double.NaN, 0.0 }));
        Assert.Throws<ArgumentNullException>(() => result.ExpectedReward(null!));
        Assert.Throws<ArgumentNullException>(() => chain.SolveTransientSeries(null!));
        Assert.Throws<ArgumentNullException>(() => GspnTransientSolver.SolveTransient((ContinuousTimeMarkovChain)null!, 1));
    }

    /// <summary>Checks numerical parameter ranges, overflow and refusal to silently truncate past the limit.</summary>
    [Fact]
    public void InvalidOptionsAndInsufficientIterationBudgetsAreRejected()
    {
        var chain = BirthDeath(1, 2);
        foreach (double tolerance in new[] { -1.0, 0.0, 1.0, double.NaN, double.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                chain.SolveTransient(1, options: new GspnTransientOptions { Tolerance = tolerance }));
        foreach (double factor in new[] { -1.0, double.NaN, double.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                chain.SolveTransient(1, options: new GspnTransientOptions { UniformizationSafetyFactor = factor }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            chain.SolveTransient(1, options: new GspnTransientOptions { MaxIterations = 0 }));
        var limited = new GspnTransientOptions { MaxIterations = 2 };
        Assert.Throws<InvalidOperationException>(() => chain.SolveTransient(1, options: limited));
        Assert.Throws<InvalidOperationException>(() => chain.SolveTransient(double.MaxValue));
        Assert.Throws<InvalidOperationException>(() =>
            chain.SolveTransient(1, options: new GspnTransientOptions { UniformizationSafetyFactor = double.MaxValue }));
    }

    /// <summary>Ensures that configuration checks and the existing timeless-trap detection remain active.</summary>
    [Fact]
    public void MissingRatesAndTimelessTrapsAreRejected()
    {
        var place = new Place("loop");
        var repeat = new PetriTransition("repeat");
        var net = new PetriNet(new[] { new Arc(place, repeat), new Arc(repeat, place) }, "Loop");
        var gspn = new GeneralizedStochasticPetriNet(net);
        var initial = PetriMarking.Of((place, 1));
        Assert.Throws<InvalidOperationException>(() => gspn.SolveTransient(initial, 1));
        gspn.WithImmediateTransition(repeat);
        Assert.Throws<InvalidOperationException>(() => gspn.SolveTransient(initial, 0));
        Assert.Throws<ArgumentNullException>(() => gspn.SolveTransient(null!, 1));
        Assert.Throws<ArgumentNullException>(() => gspn.SolveTransientSeries(initial, null!));
        Assert.Empty(gspn.SolveTransientSeries(initial, Array.Empty<double>()));
    }
}
