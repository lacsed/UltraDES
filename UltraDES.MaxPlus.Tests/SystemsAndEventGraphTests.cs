using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class SystemsAndEventGraphTests
{
    private const double Tol = 1e-9;

    private static MaxPlusLinearSystem SampleSystem() => new(
        MaxPlusMatrix.Parse("[3 7; 2 4]"),
        MaxPlusMatrix.Parse("[1; ε]"),
        MaxPlusMatrix.Parse("[ε 0]"));

    [Fact]
    public void Simulate_FollowsTheRecurrence()
    {
        var sys = SampleSystem();
        var trace = sys.Simulate([0, 0], [[0], [10], [ε()]]);
        Assert.Equal(4, trace.Count);
        Assert.Equal(V(7, 4), trace[1].X);    // max(3+0, 7+0, 1+0), max(2, 4)
        Assert.Equal(V(11, 9), trace[2].X);   // max(10, 11, 11), max(9, 8)
        Assert.Equal(V(16, 13), trace[3].X);
        Assert.Equal(V(13), trace[3].Y);
        var (a, b, c) = sys;
        Assert.Equal(2, a.Rows); Assert.Equal(1, b.Columns); Assert.Equal(1, c.Rows);
    }

    private static MaxPlus ε() => MaxPlus.Epsilon;

    private static MaxPlusVector V(params double[] values) => MaxPlusVector.FromValues(values);

    [Fact]
    public void ImpulseResponse_IsTheMaxPlusConvolutionKernel()
    {
        var rng = new Random(11);
        for (var trial = 0; trial < 50; trial++)
        {
            int n = rng.Next(1, 5), p = rng.Next(1, 3), q = rng.Next(1, 3);
            var sys = new MaxPlusLinearSystem(
                TestMatrices.Random(rng, n, n, 0.6, true), TestMatrices.Random(rng, n, p, 0.7, true), TestMatrices.Random(rng, q, n, 0.7, true));
            var inputs = Enumerable.Range(0, 6).Select(_ => TestMatrices.RandomVector(rng, p, true)).ToList();
            var trace = sys.Simulate(MaxPlusVector.Epsilon(n), inputs);
            var h = sys.ImpulseResponse(6);
            for (var k = 1; k <= 6; k++)
            {
                var y = MaxPlusVector.Epsilon(q);
                for (var j = 0; j < k; j++) y += h[k - 1 - j] * inputs[j];
                Assert.True(y.ApproximatelyEquals(trace[k].Y, Tol));
            }
        }
    }

    [Fact]
    public void JustInTimeInput_IsFeasibleMaximalAndMatchesToeplitzResiduation()
    {
        var rng = new Random(5);
        for (var trial = 0; trial < 100; trial++)
        {
            int n = rng.Next(1, 5), p = rng.Next(1, 3), q = rng.Next(1, 3), horizon = rng.Next(1, 7);
            var sys = new MaxPlusLinearSystem(
                TestMatrices.Random(rng, n, n, 0.6, true, everyRowFinite: true),
                TestMatrices.Random(rng, n, p, 0.8, true, everyRowFinite: true),
                TestMatrices.Random(rng, q, n, 0.8, true, everyRowFinite: true));
            var z = Enumerable.Range(1, horizon).Select(k => MaxPlusVector.FromValues(Enumerable.Range(0, q).Select(_ => (double)(10 * k + rng.Next(0, 10))))).ToList();
            var u = sys.JustInTimeInput(z);

            // Block Toeplitz residuation: u(j) = ∧_(k > j) H_(k-1-j) \ z(k).
            var h = sys.ImpulseResponse(horizon);
            for (var j = 0; j < horizon; j++)
            {
                var expected = MaxPlusVector.Top(p);
                for (var k = j + 1; k <= horizon; k++)
                {
                    var r = h[k - 1 - j].GreatestSubsolution(z[k - 1]);
                    expected = MaxPlusVector.FromValues(expected.Zip(r, (x, y) => Math.Min(x.Value, y.Value)));
                }
                Assert.True(expected.ApproximatelyEquals(u[j], Tol));
            }

            var finiteU = u.Select(v => MaxPlusVector.FromValues(v.Select(x => x.IsTop ? 1e6 : x.Value))).ToList();
            var trace = sys.Simulate(MaxPlusVector.Epsilon(n), finiteU);
            for (var k = 1; k <= horizon; k++)
                Assert.True(trace[k].Y.LessThanOrEqual(z[k - 1], Tol));
            // Maximality: delaying any finite input by 1 violates some due date.
            for (var j = 0; j < horizon; j++)
                for (var i = 0; i < p; i++)
                {
                    if (u[j][i].IsTop) continue;
                    var later = finiteU.ToList();
                    later[j] = later[j].With(i, later[j][i].Value + 1);
                    var t2 = sys.Simulate(MaxPlusVector.Epsilon(n), later);
                    Assert.Contains(Enumerable.Range(1, horizon), k => !t2[k].Y.LessThanOrEqual(z[k - 1], Tol));
                }
        }
    }

    [Fact]
    public void SeriesParallelFeedback_MatchDirectInterconnection()
    {
        var s1 = SampleSystem();
        var s2 = new MaxPlusLinearSystem(MaxPlusMatrix.Parse("[2]"), MaxPlusMatrix.Parse("[1]"), MaxPlusMatrix.Parse("[0]"));
        var series = s1.Series(s2);
        var us = new List<MaxPlusVector> { V(0), V(5), V(9), V(20) };
        var t1 = s1.Simulate([0, 0], us);
        var t2 = s2.Simulate([0], t1.Take(us.Count).Select(t => t.Y));
        var ts = series.Simulate([0, 0, 0], us);
        for (var k = 0; k <= us.Count; k++) Assert.Equal(t2[k].Y, ts[k].Y);

        var s3 = new MaxPlusLinearSystem(MaxPlusMatrix.Parse("[1 ε; 0 1]"), MaxPlusMatrix.Parse("[0; ε]"), MaxPlusMatrix.Parse("[ε 2]"));
        var par = s1.Parallel(s3);
        var tp = par.Simulate([0, 0, 0, 0], us);
        var ta = s1.Simulate([0, 0], us); var tb = s3.Simulate([0, 0], us);
        for (var k = 0; k <= us.Count; k++) Assert.Equal(ta[k].Y + tb[k].Y, tp[k].Y);

        var fb = s1.Feedback(MaxPlusMatrix.Parse("[1]"));
        Assert.Equal(s1.A + s1.B * MaxPlusMatrix.Parse("[1]") * s1.C, fb.A);
        Assert.True(Spectral.KarpEigenvalue(fb.A) >= Spectral.KarpEigenvalue(s1.A));
    }

    [Fact]
    public void Constructor_RejectsInconsistentDimensions()
    {
        Assert.Throws<ArgumentException>(() => new MaxPlusLinearSystem(MaxPlusMatrix.Parse("[1 2]"), MaxPlusMatrix.Parse("[1]"), MaxPlusMatrix.Parse("[1]")));
        Assert.Throws<ArgumentException>(() => new MaxPlusLinearSystem(MaxPlusMatrix.Parse("[1]"), MaxPlusMatrix.Parse("[1; 2]"), MaxPlusMatrix.Parse("[1]")));
    }

    [Fact]
    public void TwoTransitionLoop_HasCycleTimeFive()
    {
        var teg = new TimedEventGraph(
            ["t1", "t2"],
            [new("p12", "t1", "t2", 3, 0), new("p21", "t2", "t1", 2, 1)]);
        Assert.True(teg.IsLive);
        var mats = teg.ImplicitMatrices();
        Assert.Equal(MaxPlusMatrix.Parse("[ε ε; 3 ε]"), mats[0]);
        Assert.Equal(MaxPlusMatrix.Parse("[ε 2; ε ε]"), mats[1]);
        var sys = teg.ToFirstOrderSystem();
        Assert.Equal(MaxPlusMatrix.Parse("[ε 2; ε 5]"), sys.A);
        Assert.Equal(5.0, teg.CycleTime().Value, 12);
    }

    [Fact]
    public void HeidergottTrainNetwork_CycleTimeFour()
    {
        // x1(k+1) = max(2 + x1(k), 5 + x2(k)), x2(k+1) = max(3 + x1(k), 3 + x2(k)) (Heidergott et al. 2006, Ch. 1).
        var teg = new TimedEventGraph(
            ["s1", "s2"],
            [new("a", "s1", "s1", 2, 1), new("b", "s2", "s1", 5, 1), new("c", "s1", "s2", 3, 1), new("d", "s2", "s2", 3, 1)],
            outputs: ["s2"]);
        var sys = teg.ToFirstOrderSystem();
        Assert.Equal(MaxPlusMatrix.Parse("[2 5; 3 3]"), sys.A);
        Assert.Equal(4.0, teg.CycleTime().Value, 12);
        Assert.Equal(4.0, Spectral.Howard(sys.A).CycleTime[0].Value, 9);
        Assert.Equal(MaxPlusMatrix.Parse("[ε 0]"), sys.C);
    }

    [Fact]
    public void DeadlockedGraph_IsNotLive()
    {
        var teg = new TimedEventGraph(["a", "b"], [new("p", "a", "b", 1, 0), new("q", "b", "a", 1, 0)]);
        Assert.False(teg.IsLive);
        Assert.Throws<InvalidOperationException>(() => teg.ToFirstOrderSystem());
    }

    [Fact]
    public void Constructor_ValidatesNamesAndValues()
    {
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(["a"], [new("p", "a", "zz", 1, 0)]));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(["a"], [new("p", "a", "a", -1, 1)]));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(["a"], [new("p", "a", "a", 1, -1)]));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(["a"], [new("p", "a", "u", 1, 1)], inputs: ["u"]));
        Assert.Throws<ArgumentException>(() => new TimedEventGraph(["a", "a"], []));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RandomEventGraphs_FirstOrderSystemReproducesDaterRecursion(int seed)
    {
        var rng = new Random(seed);
        for (var trial = 0; trial < 40; trial++)
        {
            var n = rng.Next(1, 5); var p = rng.Next(0, 3);
            var ts = Enumerable.Range(0, n).Select(i => $"t{i}").ToArray();
            var us = Enumerable.Range(0, p).Select(i => $"u{i}").ToArray();
            var places = new List<TegPlace>();
            var count = rng.Next(1, 3 * n + 2);
            for (var k = 0; k < count; k++)
            {
                var fromInput = p > 0 && rng.NextDouble() < 0.3;
                var from = fromInput ? us[rng.Next(p)] : ts[rng.Next(n)];
                var to = rng.Next(n);
                // Zero-token places only forward (from lower to higher index) so the graph stays live.
                var tokens = rng.Next(0, 4);
                if (!fromInput && tokens == 0 && int.Parse(from[1..]) >= to) tokens = 1;
                places.Add(new TegPlace($"p{k}", from, ts[to], rng.Next(0, 6), tokens));
            }
            var teg = new TimedEventGraph(ts, places, us, ts.Take(1));
            Assert.True(teg.IsLive);
            var sys = teg.ToFirstOrderSystem();
            var steps = 8;
            var inputs = Enumerable.Range(1, steps).Select(k => MaxPlusVector.FromValues(Enumerable.Range(0, p).Select(_ => (double)(3 * k + rng.Next(0, 4))))).ToList();

            // Brute-force dater recursion with an empty past (x(k) = u(k) = ε for k ≤ 0).
            var x = new double[steps + 1, n];
            for (var i = 0; i < n; i++) x[0, i] = double.NegativeInfinity;
            for (var k = 1; k <= steps; k++)
            {
                for (var i = 0; i < n; i++) x[k, i] = double.NegativeInfinity;
                for (var sweep = 0; sweep <= n; sweep++)
                    foreach (var pl in places)
                    {
                        var i = Array.IndexOf(ts, pl.To);
                        var kk = k - pl.InitialTokens;
                        if (kk <= 0) continue;
                        var j = Array.IndexOf(ts, pl.From);
                        var src = j >= 0 ? x[kk, j] : inputs[kk - 1][Array.IndexOf(us, pl.From)].Value;
                        x[k, i] = Math.Max(x[k, i], pl.HoldingTime + src);
                    }
            }
            var trace = sys.Simulate(MaxPlusVector.Epsilon(sys.StateCount), inputs);
            for (var k = 1; k <= steps; k++)
            {
                for (var i = 0; i < n; i++)
                    Assert.Equal(x[k, i], trace[k].X[i].Value);
                Assert.Equal(x[k, 0], trace[k].Y[0].Value);
            }
        }
    }
}
