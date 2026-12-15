#nullable enable
using UltraDES.PetriNets;
using UltraDES.PetriNets.Stochastic;
using UltraDES.Systems;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for the GSPN/SPN to CTMC reduction and steady-state solution
/// (<see cref="GeneralizedStochasticPetriNet"/>, <see cref="ContinuousTimeMarkovChain"/>,
/// <see cref="GspnSolution"/>): closed-form textbook queues and machines, weighted free-choice and priority
/// GSPNs against hand-reduced CTMCs, vanishing loops and timeless traps, infinite-server and marking-dependent
/// rates, a multiprocessor bus GSPN, and 40 seeded random bounded nets cross-checked against π Q = 0, flow
/// balance, direct-vs-iterative agreement and a large-rate SPN approximation.
/// </summary>
/// <remarks>
/// References: M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, "Modelling with
/// Generalized Stochastic Petri Nets", Wiley, 1995; M. Ajmone Marsan, G. Conte and G. Balbo, "A class of
/// generalized stochastic Petri nets for the performance evaluation of multiprocessor systems", ACM TOCS
/// 2(2):93-122, 1984; M. K. Molloy, "Performance analysis using stochastic Petri nets", IEEE Trans. Computers
/// C-31(9), 1982.
/// </remarks>
[Trait("Area", "PetriGspn")]
public class PetriGspnTests
{
    private static PetriMarking Mk(params (Place place, uint tokens)[] entries) => PetriMarking.Of(entries);

    private static double Binomial(int n, int k)
    {
        double c = 1.0;
        for (int i = 0; i < k; i++)
            c = c * (n - i) / (i + 1);
        return c;
    }

    // ---------------------------------------------------------------- SPN: two-state failure/repair

    [Fact]
    public void Spn_TwoStateFailureRepair_MatchesClosedForm()
    {
        // Classic machine reliability model: up --λ--> down, down --μ--> up. π_up = μ/(λ+μ).
        var up = new Place("up");
        var down = new Place("down");
        var fail = new PetriTransition("fail");
        var repair = new PetriTransition("repair");
        var net = new PetriNet(new[]
        {
            new Arc(up, fail), new Arc(fail, down),
            new Arc(down, repair), new Arc(repair, up),
        }, "FailureRepair");

        const double lambda = 0.5, mu = 2.0;
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(fail, lambda)
            .WithTimedTransition(repair, mu);

        Assert.True(gspn.IsSpn);
        Assert.True(gspn.IsTimed(fail));
        Assert.False(gspn.IsImmediate(fail));
        Assert.Equal(new[] { fail, repair }, gspn.TimedTransitions.ToArray());
        Assert.Empty(gspn.ImmediateTransitions);

        var m0 = Mk((up, 1));
        var sol = gspn.Solve(m0);

        double piUp = mu / (lambda + mu); // 0.8
        Assert.Equal(2, sol.Chain.StateCount);
        Assert.Empty(sol.VanishingMarkings);
        Assert.Equal(piUp, sol.Probability(Mk((up, 1))), 10);
        Assert.Equal(1 - piUp, sol.Probability(Mk((down, 1))), 10);
        Assert.Equal(0.0, sol.Probability(Mk((up, 2)))); // unreachable
        Assert.Equal(piUp, sol.MeanTokens(up), 10);
        Assert.Equal(1 - piUp, sol.MeanTokens(down), 10);
        Assert.Equal(lambda * piUp, sol.Throughput(fail), 10);
        Assert.Equal(mu * (1 - piUp), sol.Throughput(repair), 10);
        Assert.Equal(piUp, sol.ProbabilityThat(m => m[up] == 1), 10);
        Assert.Equal(1.0, sol.SteadyState.Values.Sum(), 10);
        Assert.Same(net, gspn.Net);
        Assert.Equal(m0, sol.InitialMarking);

        // RateOf returns 0 when disabled and the constant rate when enabled.
        Assert.Equal(lambda, gspn.RateOf(fail, Mk((up, 1))), 10);
        Assert.Equal(0.0, gspn.RateOf(fail, Mk((down, 1))));
    }

    // ---------------------------------------------------------------- SPN: M/M/1/K queue

    [Theory]
    [InlineData(5, 2.0, 3.0)]
    [InlineData(4, 3.0, 1.0)]
    [InlineData(6, 1.0, 1.0)] // ρ = 1: uniform
    [InlineData(3, 0.5, 2.0)]
    public void Spn_MM1K_Queue_MatchesBirthDeathClosedForm(int k, double lambda, double mu)
    {
        // SPN model of an M/M/1/K queue: a customer place bounded by a complementary "slots" place
        // (customers + slots = K). Arrival λ (enabled while slots > 0), service μ (single server).
        // π_n = ρ^n (1−ρ)/(1−ρ^{K+1}), ρ = λ/μ; uniform 1/(K+1) when ρ = 1.
        var customers = new Place("customers");
        var slots = new Place("slots");
        var arrive = new PetriTransition("arrive");
        var serve = new PetriTransition("serve");
        var net = new PetriNet(new[]
        {
            new Arc(slots, arrive), new Arc(arrive, customers),
            new Arc(customers, serve), new Arc(serve, slots),
        }, "MM1K");

        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(arrive, lambda)
            .WithTimedTransition(serve, mu);

        var m0 = Mk((slots, (uint)k));
        var sol = gspn.Solve(m0);

        double rho = lambda / mu;
        double[] pi = new double[k + 1];
        if (Math.Abs(rho - 1.0) < 1e-12)
        {
            for (int n = 0; n <= k; n++) pi[n] = 1.0 / (k + 1);
        }
        else
        {
            double norm = (1 - rho) / (1 - Math.Pow(rho, k + 1));
            for (int n = 0; n <= k; n++) pi[n] = norm * Math.Pow(rho, n);
        }

        Assert.Equal(k + 1, sol.Chain.StateCount);
        for (int n = 0; n <= k; n++)
            Assert.Equal(pi[n], sol.Probability(Mk((customers, (uint)n), (slots, (uint)(k - n)))), 9);

        double mean = 0.0;
        for (int n = 0; n <= k; n++) mean += n * pi[n];
        Assert.Equal(mean, sol.MeanTokens(customers), 9);
        Assert.Equal(k - mean, sol.MeanTokens(slots), 9);

        // Flow balance: accepted arrivals = departures.
        double accepted = lambda * (1 - pi[k]);
        double departures = mu * (1 - pi[0]);
        Assert.Equal(accepted, sol.Throughput(arrive), 9);
        Assert.Equal(departures, sol.Throughput(serve), 9);
        Assert.Equal(accepted, departures, 9);
        Assert.Equal(pi[k], sol.ProbabilityThat(m => m[slots] == 0), 9); // blocking probability
    }

    // ---------------------------------------------------------------- SPN: infinite-server semantics

    [Fact]
    public void Spn_InfiniteServer_BinomialDistribution()
    {
        // N independent tokens cycling p --λ--> q --μ--> p under infinite-server semantics: the number in p is
        // Binomial(N, μ/(λ+μ)) in steady state.
        const int n = 4;
        const double lambda = 1.0, mu = 3.0;
        var p = new Place("p");
        var q = new Place("q");
        var toQ = new PetriTransition("toQ");
        var toP = new PetriTransition("toP");
        var net = new PetriNet(new[]
        {
            new Arc(p, toQ), new Arc(toQ, q),
            new Arc(q, toP), new Arc(toP, p),
        }, "InfiniteServer");

        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(toQ, lambda, infiniteServer: true)
            .WithTimedTransition(toP, mu, infiniteServer: true);

        var sol = gspn.Solve(Mk((p, n)));
        double probP = mu / (lambda + mu); // 0.75

        Assert.Equal(n + 1, sol.Chain.StateCount);
        for (int kp = 0; kp <= n; kp++)
        {
            double expected = Binomial(n, kp) * Math.Pow(probP, kp) * Math.Pow(1 - probP, n - kp);
            Assert.Equal(expected, sol.Probability(Mk((p, (uint)kp), (q, (uint)(n - kp)))), 9);
        }

        Assert.Equal(n * probP, sol.MeanTokens(p), 9);
        Assert.Equal(n * (1 - probP), sol.MeanTokens(q), 9);
        // Infinite-server throughput = rate × mean enabling degree.
        Assert.Equal(lambda * n * probP, sol.Throughput(toQ), 9);
        Assert.Equal(mu * n * (1 - probP), sol.Throughput(toP), 9);

        // Enabling degree scaling of RateOf.
        Assert.Equal(lambda * 3, gspn.RateOf(toQ, Mk((p, 3), (q, 1))), 9);
        Assert.Equal(0.0, gspn.RateOf(toQ, Mk((q, 4))));
    }

    // ---------------------------------------------------------------- SPN: marking-dependent rate

    [Fact]
    public void Spn_MarkingDependentRate_TruncatedMMInfinity()
    {
        // M/M/∞ truncated to K customers: service rate n·μ when n customers present. π_n ∝ ρ^n/n!, ρ = λ/μ.
        const int k = 4;
        const double lambda = 2.0, mu = 1.0;
        var customers = new Place("customers");
        var slots = new Place("slots");
        var arrive = new PetriTransition("arrive");
        var serve = new PetriTransition("serve");
        var net = new PetriNet(new[]
        {
            new Arc(slots, arrive), new Arc(arrive, customers),
            new Arc(customers, serve), new Arc(serve, slots),
        }, "MMInfTruncated");

        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(arrive, lambda)
            .WithTimedTransition(serve, m => mu * (m[customers] ?? 0u));

        var sol = gspn.Solve(Mk((slots, k)));
        double rho = lambda / mu;
        double[] w = new double[k + 1];
        double fact = 1.0;
        double z = 0.0;
        for (int n = 0; n <= k; n++)
        {
            if (n > 0) fact *= n;
            w[n] = Math.Pow(rho, n) / fact;
            z += w[n];
        }

        for (int n = 0; n <= k; n++)
            Assert.Equal(w[n] / z, sol.Probability(Mk((customers, (uint)n), (slots, (uint)(k - n)))), 9);

        double mean = 0.0;
        for (int n = 0; n <= k; n++) mean += n * w[n] / z;
        Assert.Equal(mean, sol.MeanTokens(customers), 9);
        // Flow balance: accepted arrivals = total service completion rate.
        Assert.Equal(lambda * (1 - w[k] / z), sol.Throughput(serve), 9);
        Assert.Equal(sol.Throughput(arrive), sol.Throughput(serve), 9);
    }

    [Fact]
    public void Spn_MarkingDependentRate_ZeroWhenEnabled_Throws()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p) }, "ZeroRate");
        // Rate 0 at the marking with 2 tokens in p (enabled there) must be rejected.
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(t, m => (m[p] ?? 0u) == 2 ? 0.0 : 1.0);
        Assert.Throws<InvalidOperationException>(() => gspn.Solve(Mk((p, 2))));
    }

    // ---------------------------------------------------------------- GSPN: weighted free choice

    [Fact]
    public void Gspn_WeightedFreeChoice_MatchesHandReducedCtmc()
    {
        // p0 --start(λ)--> choice; choice resolves by immediate weights to p1 (w=3) or p2 (w=1);
        // p1 --r1(μ1)--> p0; p2 --r2(μ2)--> p0. The choice marking is vanishing.
        var p0 = new Place("p0");
        var choice = new Place("choice");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var start = new PetriTransition("start");
        var i1 = new PetriTransition("i1");
        var i2 = new PetriTransition("i2");
        var r1 = new PetriTransition("r1");
        var r2 = new PetriTransition("r2");
        var net = new PetriNet(new[]
        {
            new Arc(p0, start), new Arc(start, choice),
            new Arc(choice, i1), new Arc(i1, p1),
            new Arc(choice, i2), new Arc(i2, p2),
            new Arc(p1, r1), new Arc(r1, p0),
            new Arc(p2, r2), new Arc(r2, p0),
        }, "FreeChoice");

        const double lambda = 2.0, mu1 = 1.0, mu2 = 4.0, w1 = 3.0, w2 = 1.0;
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(start, lambda)
            .WithImmediateTransition(i1, w1)
            .WithImmediateTransition(i2, w2)
            .WithTimedTransition(r1, mu1)
            .WithTimedTransition(r2, mu2);

        Assert.False(gspn.IsSpn);
        Assert.True(gspn.IsImmediate(i1));
        Assert.Equal(w1, gspn.WeightOf(i1));
        Assert.Equal(1, gspn.PriorityOf(i1));

        var sol = gspn.Solve(Mk((p0, 1)));

        // Hand-reduced CTMC over {p0, p1, p2}: p0→p1 at λ·w1/(w1+w2), p0→p2 at λ·w2/(w1+w2).
        double a = lambda * w1 / (w1 + w2); // 1.5
        double b = lambda * w2 / (w1 + w2); // 0.5
        double ratio1 = a / mu1;            // 1.5
        double ratio2 = b / mu2;            // 0.125
        double norm = 1 + ratio1 + ratio2;  // 2.625
        double pi0 = 1 / norm, pi1 = ratio1 / norm, pi2 = ratio2 / norm;

        Assert.Equal(3, sol.Chain.StateCount);
        Assert.Single(sol.VanishingMarkings);
        Assert.Equal(Mk((choice, 1)), sol.VanishingMarkings[0]);
        Assert.Equal(pi0, sol.Probability(Mk((p0, 1))), 9);
        Assert.Equal(pi1, sol.Probability(Mk((p1, 1))), 9);
        Assert.Equal(pi2, sol.Probability(Mk((p2, 1))), 9);
        Assert.Equal(0.0, sol.Probability(Mk((choice, 1)))); // vanishing
        Assert.Equal(0.0, sol.SteadyState[Mk((choice, 1))]);
        Assert.Equal(1.0, sol.SteadyState.Values.Sum(), 9);

        // Generator entries of the reduced chain.
        Assert.True(sol.Chain.TryGetStateIndex(Mk((p0, 1)), out int s0));
        Assert.True(sol.Chain.TryGetStateIndex(Mk((p1, 1)), out int s1));
        Assert.True(sol.Chain.TryGetStateIndex(Mk((p2, 1)), out int s2));
        Assert.Equal(a, sol.Chain.Rate(s0, s1), 9);
        Assert.Equal(b, sol.Chain.Rate(s0, s2), 9);
        Assert.Equal(mu1, sol.Chain.Rate(s1, s0), 9);
        Assert.Equal(mu2, sol.Chain.Rate(s2, s0), 9);
        Assert.Equal(-(a + b), sol.Chain.Rate(s0, s0), 9);

        // Throughputs: immediate firings equal the downstream timed firings (flow balance).
        Assert.Equal(lambda * pi0, sol.Throughput(start), 9);
        Assert.Equal(a * pi0, sol.Throughput(i1), 9);
        Assert.Equal(b * pi0, sol.Throughput(i2), 9);
        Assert.Equal(mu1 * pi1, sol.Throughput(r1), 9);
        Assert.Equal(mu2 * pi2, sol.Throughput(r2), 9);
        Assert.Equal(sol.Throughput(i1), sol.Throughput(r1), 9);
        Assert.Equal(sol.Throughput(i2), sol.Throughput(r2), 9);
        Assert.Equal(pi1, sol.ProbabilityThat(m => m[p1] == 1), 9);
    }

    [Fact]
    public void Gspn_PriorityOverridesWeights_MakesLowerPriorityTransient()
    {
        var p0 = new Place("p0");
        var choice = new Place("choice");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var start = new PetriTransition("start");
        var i1 = new PetriTransition("i1");
        var i2 = new PetriTransition("i2");
        var r1 = new PetriTransition("r1");
        var r2 = new PetriTransition("r2");
        var net = new PetriNet(new[]
        {
            new Arc(p0, start), new Arc(start, choice),
            new Arc(choice, i1), new Arc(i1, p1),
            new Arc(choice, i2), new Arc(i2, p2),
            new Arc(p1, r1), new Arc(r1, p0),
            new Arc(p2, r2), new Arc(r2, p0),
        }, "Priority");

        const double lambda = 2.0, mu1 = 1.0;
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(start, lambda)
            .WithImmediateTransition(i1, weight: 1.0, priority: 2) // always wins
            .WithImmediateTransition(i2, weight: 100.0, priority: 1)
            .WithTimedTransition(r1, mu1)
            .WithTimedTransition(r2, 4.0);

        Assert.Equal(2, gspn.PriorityOf(i1));
        var sol = gspn.Solve(Mk((p0, 1)));

        // p2 is reachable in the reachability graph but transient in the CTMC (no incoming rate).
        double pi0 = mu1 / (lambda + mu1); // 1/3
        double pi1 = lambda / (lambda + mu1); // 2/3
        Assert.Equal(pi0, sol.Probability(Mk((p0, 1))), 9);
        Assert.Equal(pi1, sol.Probability(Mk((p1, 1))), 9);
        Assert.Equal(0.0, sol.Probability(Mk((p2, 1))), 9);
        Assert.Equal(0.0, sol.Throughput(i2), 9);
        Assert.Equal(lambda * pi0, sol.Throughput(i1), 9);
        Assert.True(sol.Chain.TryGetStateIndex(Mk((p2, 1)), out int s2));
        Assert.Equal(0.0, sol.Chain.Rate(0, s2) + sol.Chain.Rate(1, s2), 9); // no flow into p2
    }

    // ---------------------------------------------------------------- GSPN: vanishing loop

    [Fact]
    public void Gspn_VanishingLoop_AbsorptionAndImmediateThroughput()
    {
        // p0 --start(λ)--> v1; v1 --ia(w1)--> p1 or --ib(w1)--> v2; v2 --ic(w1)--> v1; p1 --back(μ)--> p0.
        // The vanishing loop v1↔v2 is resolved exactly by the absorption linear solve.
        var p0 = new Place("p0");
        var v1 = new Place("v1");
        var v2 = new Place("v2");
        var p1 = new Place("p1");
        var start = new PetriTransition("start");
        var ia = new PetriTransition("ia");
        var ib = new PetriTransition("ib");
        var ic = new PetriTransition("ic");
        var back = new PetriTransition("back");
        var net = new PetriNet(new[]
        {
            new Arc(p0, start), new Arc(start, v1),
            new Arc(v1, ia), new Arc(ia, p1),
            new Arc(v1, ib), new Arc(ib, v2),
            new Arc(v2, ic), new Arc(ic, v1),
            new Arc(p1, back), new Arc(back, p0),
        }, "VanishingLoop");

        const double lambda = 2.0, mu = 3.0;
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(start, lambda)
            .WithImmediateTransition(ia)
            .WithImmediateTransition(ib)
            .WithImmediateTransition(ic)
            .WithTimedTransition(back, mu);

        var sol = gspn.Solve(Mk((p0, 1)));
        double pi0 = mu / (lambda + mu); // 0.6
        double pi1 = lambda / (lambda + mu); // 0.4

        Assert.Equal(2, sol.Chain.StateCount);
        Assert.Equal(2, sol.VanishingMarkings.Count);
        Assert.Equal(pi0, sol.Probability(Mk((p0, 1))), 9);
        Assert.Equal(pi1, sol.Probability(Mk((p1, 1))), 9);

        // Every immediate transition carries the same throughput λ·π0 (flow conservation through the loop).
        double flow = lambda * pi0; // 1.2
        Assert.Equal(flow, sol.Throughput(start), 9);
        Assert.Equal(flow, sol.Throughput(ia), 9);
        Assert.Equal(flow, sol.Throughput(ib), 9);
        Assert.Equal(flow, sol.Throughput(ic), 9);
        Assert.Equal(flow, sol.Throughput(back), 9);
    }

    [Fact]
    public void Gspn_ImmediateInitialMarking_AbsorbsIntoTangible()
    {
        var p0 = new Place("p0");
        var choice = new Place("choice");
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var start = new PetriTransition("start");
        var i1 = new PetriTransition("i1");
        var i2 = new PetriTransition("i2");
        var r1 = new PetriTransition("r1");
        var r2 = new PetriTransition("r2");
        var net = new PetriNet(new[]
        {
            new Arc(p0, start), new Arc(start, choice),
            new Arc(choice, i1), new Arc(i1, p1),
            new Arc(choice, i2), new Arc(i2, p2),
            new Arc(p1, r1), new Arc(r1, p0),
            new Arc(p2, r2), new Arc(r2, p0),
        }, "ImmediateInitial");

        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(start, 2.0)
            .WithImmediateTransition(i1, 3.0)
            .WithImmediateTransition(i2, 1.0)
            .WithTimedTransition(r1, 1.0)
            .WithTimedTransition(r2, 4.0);

        // Start in the vanishing choice marking; the chain is irreducible so the stationary law is unchanged.
        var m0 = Mk((choice, 1));
        var sol = gspn.Solve(m0);
        Assert.Equal(m0, sol.InitialMarking);
        Assert.Contains(Mk((choice, 1)), sol.VanishingMarkings);
        Assert.Equal(0.0, sol.Probability(m0));

        double norm = 1 + 1.5 + 0.125;
        Assert.Equal(1 / norm, sol.Probability(Mk((p0, 1))), 9);
        Assert.Equal(1.5 / norm, sol.Probability(Mk((p1, 1))), 9);
        Assert.Equal(0.125 / norm, sol.Probability(Mk((p2, 1))), 9);
    }

    // ---------------------------------------------------------------- GSPN: timeless traps

    [Fact]
    public void Gspn_TimelessTrap_Throws()
    {
        var p0 = new Place("p0");
        var v1 = new Place("v1");
        var v2 = new Place("v2");
        var start = new PetriTransition("start");
        var ia = new PetriTransition("ia");
        var ib = new PetriTransition("ib");
        var net = new PetriNet(new[]
        {
            new Arc(p0, start), new Arc(start, v1),
            new Arc(v1, ia), new Arc(ia, v2),
            new Arc(v2, ib), new Arc(ib, v1),
        }, "TimelessTrap");

        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(start, 1.0)
            .WithImmediateTransition(ia)
            .WithImmediateTransition(ib);

        var ex = Assert.Throws<InvalidOperationException>(() => gspn.Solve(Mk((p0, 1))));
        Assert.Contains("Timeless trap", ex.Message);
    }

    [Fact]
    public void Gspn_AllVanishing_NoTangible_Throws()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p) }, "AllVanishing");
        var gspn = new GeneralizedStochasticPetriNet(net).WithImmediateTransition(t);
        var ex = Assert.Throws<InvalidOperationException>(() => gspn.Solve(Mk((p, 1))));
        Assert.Contains("no tangible", ex.Message);
    }

    // ---------------------------------------------------------------- GSPN: multiprocessor bus (1984)

    [Fact]
    public void Gspn_MultiprocessorBus_MatchesLargeRateSpnApproximation()
    {
        // Two processors sharing one bus (Ajmone Marsan, Conte, Balbo, ACM TOCS 1984): each processor works
        // (timed λ_i), requests the bus (immediate get_i consuming the bus token), accesses memory (timed μ_i)
        // and releases the bus. Cross-checked against an SPN that replaces immediate transitions by timed ones
        // with a very large rate (the vanishing-marking limit).
        var work1 = new Place("work1");
        var work2 = new Place("work2");
        var bus = new Place("bus");
        var req1 = new Place("req1");
        var req2 = new Place("req2");
        var mem1 = new Place("mem1");
        var mem2 = new Place("mem2");
        var w1 = new PetriTransition("w1");
        var w2 = new PetriTransition("w2");
        var get1 = new PetriTransition("get1");
        var get2 = new PetriTransition("get2");
        var m1 = new PetriTransition("m1");
        var m2 = new PetriTransition("m2");
        var net = new PetriNet(new[]
        {
            new Arc(work1, w1), new Arc(w1, req1),
            new Arc(work2, w2), new Arc(w2, req2),
            new Arc(req1, get1), new Arc(bus, get1), new Arc(get1, mem1),
            new Arc(req2, get2), new Arc(bus, get2), new Arc(get2, mem2),
            new Arc(mem1, m1), new Arc(m1, work1), new Arc(m1, bus),
            new Arc(mem2, m2), new Arc(m2, work2), new Arc(m2, bus),
        }, "MultiprocessorBus");

        const double lambda1 = 1.0, lambda2 = 2.0, mu1 = 3.0, mu2 = 4.0;
        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(w1, lambda1)
            .WithTimedTransition(w2, lambda2)
            .WithImmediateTransition(get1)
            .WithImmediateTransition(get2)
            .WithTimedTransition(m1, mu1)
            .WithTimedTransition(m2, mu2);

        var m0 = Mk((work1, 1), (work2, 1), (bus, 1));
        var sol = gspn.Solve(m0);
        Assert.NotEmpty(sol.VanishingMarkings);
        Assert.Equal(1.0, sol.SteadyState.Values.Sum(), 9);

        // Large-rate SPN approximation: get_i becomes timed with rate Λ (Λ → ∞ recovers the GSPN).
        const double big = 1e7;
        var spn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(w1, lambda1)
            .WithTimedTransition(w2, lambda2)
            .WithTimedTransition(get1, big)
            .WithTimedTransition(get2, big)
            .WithTimedTransition(m1, mu1)
            .WithTimedTransition(m2, mu2);
        var approx = spn.Solve(m0);

        foreach (var tangible in sol.TangibleMarkings)
            Assert.Equal(sol.Probability(tangible), approx.Probability(tangible), 4);

        // Steady-state flow balance at every place.
        foreach (var place in net.Places)
        {
            double balance = 0.0;
            foreach (var t in net.Transitions)
                balance += sol.Throughput(t) * ((double)net.Output(place, t) - net.Input(place, t));
            Assert.Equal(0.0, balance, 7);
        }

        // The bus is conserved: bus + mem1 + mem2 = 1 always, so mean tokens sum to 1.
        Assert.Equal(1.0, sol.MeanTokens(bus) + sol.MeanTokens(mem1) + sol.MeanTokens(mem2), 9);
    }

    // ---------------------------------------------------------------- Absorbing / single-state chains

    [Fact]
    public void Spn_AbsorbingDeadlock_AllMassAtDeadlock()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, q) }, "Deadlock");
        var gspn = new GeneralizedStochasticPetriNet(net).WithTimedTransition(t, 1.0);

        var sol = gspn.Solve(Mk((p, 1)));
        Assert.Equal(2, sol.Chain.StateCount);
        Assert.Equal(1.0, sol.Probability(Mk((q, 1))), 9);
        Assert.Equal(0.0, sol.Probability(Mk((p, 1))), 9);
        Assert.Equal(0.0, sol.Throughput(t), 9);
        Assert.Equal(1.0, sol.MeanTokens(q), 9);
        Assert.True(sol.Chain.TryGetStateIndex(Mk((q, 1)), out int dead));
        Assert.Equal(0.0, sol.Chain.ExitRate(dead));
    }

    [Fact]
    public void Spn_SingleMarkingSelfLoop_UnitProbability()
    {
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p) }, "SelfLoop");
        var gspn = new GeneralizedStochasticPetriNet(net).WithTimedTransition(t, 2.5);
        var sol = gspn.Solve(Mk((p, 1)));
        Assert.Equal(1, sol.Chain.StateCount);
        Assert.Equal(1.0, sol.Probability(Mk((p, 1))), 9);
        Assert.Equal(2.5, sol.Throughput(t), 9);
        Assert.Equal(1.0, sol.MeanTokens(p), 9);
        Assert.Equal(0.0, sol.Chain.Rate(0, 0));
    }

    // ---------------------------------------------------------------- Random cross-checks

    [Fact]
    public void Random_SmallStateMachines_PropertiesAndCrossChecks()
    {
        var rng = new Random(20240615);
        int solved = 0, traps = 0, approxChecks = 0;

        for (int iter = 0; iter < 40; iter++)
        {
            int np = rng.Next(3, 5);
            int nt = rng.Next(3, 5);
            var builder = new PetriNetBuilder("rand");
            var places = new Place[np];
            for (int i = 0; i < np; i++)
            {
                builder.Place($"p{i}");
                places[i] = builder.GetPlace($"p{i}");
            }

            var transitions = new PetriTransition[nt];
            var inPlace = new int[nt];
            var outPlace = new int[nt];
            for (int t = 0; t < nt; t++)
            {
                builder.Transition($"t{t}");
                transitions[t] = builder.GetTransition($"t{t}");
                inPlace[t] = rng.Next(np);
                outPlace[t] = rng.Next(np);
                builder.Arc(places[inPlace[t]], transitions[t]);
                builder.Arc(transitions[t], places[outPlace[t]]);
            }

            var tokens = new uint[np];
            tokens[rng.Next(np)]++;
            tokens[rng.Next(np)]++;
            var m0 = builder.CreateMarking(places.Select((p, i) => (p.Alias, tokens[i])).ToArray());
            var net = builder.Build();

            var gspn = new GeneralizedStochasticPetriNet(net);
            var isImmediate = new bool[nt];
            var rates = new double[nt];
            var weights = new double[nt];
            for (int t = 0; t < nt; t++)
            {
                if (rng.NextDouble() < 0.4)
                {
                    isImmediate[t] = true;
                    weights[t] = 0.5 + 2.5 * rng.NextDouble();
                    gspn.WithImmediateTransition(transitions[t], weights[t]);
                }
                else
                {
                    rates[t] = 0.5 + 2.5 * rng.NextDouble();
                    gspn.WithTimedTransition(transitions[t], rates[t]);
                }
            }

            GspnSolution sol;
            try
            {
                sol = gspn.Solve(m0);
            }
            catch (InvalidOperationException)
            {
                traps++; // timeless trap: a closed set of immediate transitions
                continue;
            }

            solved++;

            // π sums to 1 and is non-negative.
            Assert.Equal(1.0, sol.SteadyState.Values.Sum(), 8);
            Assert.All(sol.SteadyState.Values, p => Assert.True(p >= -1e-12));

            // π Q = 0 within tolerance.
            var q = sol.Chain.Generator;
            int n = sol.Chain.StateCount;
            var pi = new double[n];
            for (int i = 0; i < n; i++) pi[i] = sol.Probability(sol.TangibleMarkings[i]);
            for (int j = 0; j < n; j++)
            {
                double balance = 0.0;
                for (int i = 0; i < n; i++) balance += pi[i] * q[i, j];
                Assert.Equal(0.0, balance, 7);
            }

            // Direct and iterative solvers agree.
            var direct = gspn.Solve(m0, options: new GspnSolverOptions { Method = GspnSolverMethod.Direct });
            var iterative = gspn.Solve(m0, options: new GspnSolverOptions
            {
                Method = GspnSolverMethod.Iterative,
                Tolerance = 1e-13,
                MaxIterations = 200_000
            });
            foreach (var tangible in sol.TangibleMarkings)
                Assert.Equal(direct.Probability(tangible), iterative.Probability(tangible), 6);

            // Steady-state flow balance at every place (checks immediate throughputs too).
            foreach (var place in places)
            {
                double balance = 0.0;
                for (int t = 0; t < nt; t++)
                    balance += sol.Throughput(transitions[t]) *
                        ((double)net.Output(place, transitions[t]) - net.Input(place, transitions[t]));
                Assert.Equal(0.0, balance, 6);
            }

            // Large-rate SPN approximation of the GSPN (immediate → timed at rate w·Λ). This converges to the
            // GSPN only when the reduced chain is irreducible: for reducible chains, preemption by immediate
            // transitions can change which terminal component is reached
            // (lim_{Λ→∞} lim_{t→∞} ≠ lim_{t→∞} lim_{Λ→∞}), so the check is gated on irreducibility.
            if (IsIrreducible(sol.Chain))
            {
                approxChecks++;
                const double big = 1e6;
                var spn = new GeneralizedStochasticPetriNet(net);
                for (int t = 0; t < nt; t++)
                {
                    if (isImmediate[t]) spn.WithTimedTransition(transitions[t], weights[t] * big);
                    else spn.WithTimedTransition(transitions[t], rates[t]);
                }

                var approx = spn.Solve(m0);
                foreach (var tangible in sol.TangibleMarkings)
                    Assert.Equal(sol.Probability(tangible), approx.Probability(tangible), 3);
            }
        }

        Assert.True(solved >= 15, $"Expected at least 15 solvable random nets, got {solved} (traps: {traps}).");
        Assert.True(approxChecks >= 5, $"Expected at least 5 irreducible large-rate cross-checks, got {approxChecks}.");
    }

    private static bool IsIrreducible(ContinuousTimeMarkovChain chain)
    {
        int n = chain.StateCount;
        if (n <= 1) return true;
        var q = chain.Generator;
        return ReachesAll(0, n, (i, j) => q[i, j] > 0.0) && ReachesAll(0, n, (i, j) => q[j, i] > 0.0);
    }

    private static bool ReachesAll(int start, int n, Func<int, int, bool> edge)
    {
        var seen = new bool[n];
        var queue = new Queue<int>();
        seen[start] = true;
        queue.Enqueue(start);
        int count = 1;
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            for (int v = 0; v < n; v++)
            {
                if (!seen[v] && edge(u, v))
                {
                    seen[v] = true;
                    count++;
                    queue.Enqueue(v);
                }
            }
        }

        return count == n;
    }

    // ---------------------------------------------------------------- CTMC public constructor

    [Fact]
    public void Ctmc_PublicConstructor_ValidationAndAccessors()
    {
        var m0 = Mk((new Place("a"), 1));
        var m1 = Mk((new Place("b"), 1));
        var states = new[] { m0, m1 };
        var q = new double[,] { { -1, 1 }, { 2, -2 } };
        var chain = new ContinuousTimeMarkovChain(states, q);

        Assert.Equal(2, chain.StateCount);
        Assert.Equal(1.0, chain.Rate(0, 1));
        Assert.Equal(-1.0, chain.Rate(0, 0));
        Assert.Equal(1.0, chain.ExitRate(0));
        Assert.Equal(2.0, chain.ExitRate(1));
        Assert.True(chain.TryGetStateIndex(m0, out int idx));
        Assert.Equal(0, idx);
        Assert.False(chain.TryGetStateIndex(Mk((new Place("c"), 1)), out _));

        // Generator is a defensive copy.
        var copy = chain.Generator;
        copy[0, 1] = 99.0;
        Assert.Equal(1.0, chain.Rate(0, 1));

        Assert.Throws<ArgumentOutOfRangeException>(() => chain.Rate(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => chain.Rate(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => chain.ExitRate(2));
        Assert.Throws<ArgumentNullException>(() => chain.TryGetStateIndex(null!, out _));

        Assert.Throws<ArgumentNullException>(() => new ContinuousTimeMarkovChain(null!, q));
        Assert.Throws<ArgumentNullException>(() => new ContinuousTimeMarkovChain(states, null!));
        Assert.Throws<ArgumentException>(() => new ContinuousTimeMarkovChain(Array.Empty<PetriMarking>(), new double[0, 0]));
        Assert.Throws<ArgumentException>(() => new ContinuousTimeMarkovChain(new[] { m0, m0 }, new double[,] { { -1, 1 }, { 1, -1 } }));
        Assert.Throws<ArgumentException>(() => new ContinuousTimeMarkovChain(states, new double[,] { { -1, 1 } }));
        Assert.Throws<ArgumentException>(() => new ContinuousTimeMarkovChain(states, new double[,] { { -1, -1 }, { 2, -2 } })); // negative off-diagonal
        Assert.Throws<ArgumentException>(() => new ContinuousTimeMarkovChain(states, new double[,] { { 1, 1 }, { 2, -2 } })); // positive diagonal
        Assert.Throws<ArgumentException>(() => new ContinuousTimeMarkovChain(states, new double[,] { { -1, 2 }, { 2, -2 } })); // row sum ≠ 0
    }

    // ---------------------------------------------------------------- Validation

    [Fact]
    public void Validation_Throws()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var u = new PetriTransition("u");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, q), new Arc(q, u), new Arc(u, p) }, "Validation");

        Assert.Throws<ArgumentNullException>(() => new GeneralizedStochasticPetriNet(null!));

        var gspn = new GeneralizedStochasticPetriNet(net);
        var foreign = new PetriTransition("foreign");
        Assert.Throws<ArgumentException>(() => gspn.WithTimedTransition(foreign, 1.0));
        Assert.Throws<ArgumentException>(() => gspn.WithImmediateTransition(foreign));
        Assert.Throws<ArgumentNullException>(() => gspn.WithTimedTransition(null!, 1.0));
        Assert.Throws<ArgumentNullException>(() => gspn.WithTimedTransition(t, (Func<PetriMarking, double>)null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.WithTimedTransition(t, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.WithTimedTransition(t, -1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.WithTimedTransition(t, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.WithTimedTransition(t, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.WithImmediateTransition(t, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.WithImmediateTransition(t, 1.0, priority: 0));

        gspn.WithTimedTransition(t, 1.0);
        Assert.Throws<ArgumentException>(() => gspn.WithTimedTransition(t, 2.0)); // already configured
        Assert.Throws<ArgumentException>(() => gspn.WithImmediateTransition(t));

        // u is unconfigured.
        Assert.Throws<InvalidOperationException>(() => gspn.Solve(Mk((p, 1))));
        gspn.WithTimedTransition(u, 1.0);

        Assert.Throws<ArgumentNullException>(() => gspn.Solve(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.Solve(Mk((p, 1)), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.Solve(Mk((p, 1)), options: new GspnSolverOptions { Tolerance = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.Solve(Mk((p, 1)), options: new GspnSolverOptions { MaxIterations = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => gspn.Solve(Mk((p, 1)), options: new GspnSolverOptions { DirectThreshold = 0 }));

        var omega = new PetriMarking(new (Place, uint?)[] { (p, null) });
        Assert.Throws<ArgumentException>(() => gspn.Solve(omega));

        Assert.Throws<ArgumentException>(() => gspn.WeightOf(t));
        Assert.Throws<ArgumentException>(() => gspn.PriorityOf(t));
        Assert.Throws<ArgumentNullException>(() => gspn.IsTimed(null!));

        // RateOf rejects an immediate transition; WeightOf/PriorityOf reject a timed one.
        var ip = new Place("ip");
        var it = new PetriTransition("it");
        var immediateNet = new PetriNet(new[] { new Arc(ip, it), new Arc(it, ip) }, "ImmediateOnly");
        var immediateGspn = new GeneralizedStochasticPetriNet(immediateNet).WithImmediateTransition(it);
        Assert.Throws<ArgumentException>(() => immediateGspn.RateOf(it, Mk((ip, 1))));
        Assert.Throws<ArgumentNullException>(() => immediateGspn.RateOf(null!, Mk((ip, 1))));
        Assert.Throws<ArgumentNullException>(() => immediateGspn.RateOf(it, null!));

        var sol = gspn.Solve(Mk((p, 1)));
        Assert.Throws<ArgumentException>(() => sol.Throughput(foreign));
        Assert.Throws<ArgumentNullException>(() => sol.Throughput(null!));
        Assert.Throws<ArgumentNullException>(() => sol.Probability(null!));
        Assert.Throws<ArgumentNullException>(() => sol.MeanTokens(null!));
        Assert.Throws<ArgumentNullException>(() => sol.ProbabilityThat(null!));
    }

    [Fact]
    public void Solve_UnboundedNet_ThrowsStateSpaceLimit()
    {
        var p = new Place("p");
        var q = new Place("q");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { new Arc(p, t), new Arc(t, p), new Arc(t, q) }, "Unbounded");
        var gspn = new GeneralizedStochasticPetriNet(net).WithTimedTransition(t, 1.0);
        var ex = Assert.Throws<StateSpaceLimitExceededException>(() => gspn.Solve(Mk((p, 1)), maxMarkings: 20));
        Assert.Equal(20, ex.Limit);
    }
}
