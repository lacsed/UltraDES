using System.Globalization;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class MaxPlusFixesAndPerfTests
{
    private const double Eps = double.NegativeInfinity;
    private const double Top = double.PositiveInfinity;

    [Theory]
    [InlineData(1e10)]
    [InlineData(1e16)]
    public void Howard_SeesUnitGainDespiteLargeBias(double m)
    {
        // Greedy policy [0,0] has mean zero and bias [0,m]. At node 1 the
        // self-loop improves the bias by one, even when m + 1 rounds to m.
        var a = new MaxPlusMatrix(new double[,] { { 0, -m }, { m, 1 } });
        var result = Spectral.Howard(a);
        Assert.Equal(new[] { 1, 1 }, result.Policy);
        Assert.All(result.CycleTime, eta => Assert.Equal(1, eta.Value));
        Assert.Equal(1, Spectral.KarpEigenvalue(a).Value);
        var graph = Spectral.CriticalGraph(a);
        Assert.Equal(new[] { 1 }, graph.Nodes);
        Assert.Equal((1, 1), Assert.Single(graph.Arcs));
    }

    [Fact]
    public void CriticalCycle_SurvivesCancellationInWalkSumsAndNormalization()
    {
        var a = new MaxPlusMatrix(new double[,]
        {
            { Eps, 1e16, Eps }, { Eps, Eps, 1 }, { -1e16, Eps, Eps }
        });
        Assert.Equal(1.0 / 3, Spectral.KarpEigenvalue(a).Value);
        Assert.All(Spectral.Howard(a).CycleTime, eta => Assert.Equal(1.0 / 3, eta.Value));
        var graph = Spectral.CriticalGraph(a);
        Assert.Equal(new[] { 0, 1, 2 }, graph.Nodes);
        Assert.Equal(new[] { (1, 0), (2, 1), (0, 2) }, graph.Arcs);
        Assert.Equal(3, Spectral.Cyclicity(a));
        Assert.Equal(0, Spectral.Transient(a, maxSteps: 3).K0);
    }

    [Fact]
    public void Transient_RejectsEmptyCriticalGraphWhenToleranceCannotRepresentThirds()
    {
        var a = MaxPlusMatrix.Parse("[eps 1 eps; eps eps 0; 0 eps eps]");
        Assert.Empty(Spectral.CriticalGraph(a, tolerance: 0).Components);
        var error = Assert.Throws<InvalidOperationException>(() => Spectral.Transient(a, tolerance: 0));
        Assert.Contains("critical graph", error.Message);
        Assert.Throws<InvalidOperationException>(() => Spectral.Transient(a, [0, 0, 0], tolerance: 0));
        Assert.Equal(0, Spectral.Transient(a).K0);
    }

    [Fact]
    public void Transient_RequiresAbsoluteCouplingForMatrixAndVector()
    {
        const double m = 1e10;
        var a = new MaxPlusMatrix(new double[,]
        {
            { 0, -2, 0 }, { -m - 2, Eps, Eps }, { -m, -1, -m - 1 }
        });
        Assert.True(a.Power(2).ApproximatelyEquals(a.Power(3)));
        Assert.NotEqual(a.Power(2), a.Power(3));
        Assert.Equal(a.Power(3), a.Power(4));
        Assert.Equal(3, Spectral.Transient(a).K0);
        Assert.Throws<InvalidOperationException>(() => Spectral.Transient(a, maxSteps: 3));
        var b = MaxPlusMatrix.Parse("[0 -10; 0 -1]");
        Assert.Equal(4, Spectral.Transient(b, [m, m + 4]).K0);
        Assert.Equal(4, Spectral.Transient(b, [1e16, 1e16 + 4]).K0);
        Assert.Equal(4, Spectral.Transient(b, [0, 4]).K0);
    }

    [Theory]
    [InlineData(64, 0.7)]
    [InlineData(257, 0.04)]
    public void Karp_ReplayedRowsMatchHowardOnStronglyConnectedGraphs(int n, double density)
    {
        var a = TestMatrices.RandomIrreducible(new Random(n), n, density, integer: false);
        var mean = Spectral.KarpEigenvalue(a);
        Assert.All(Spectral.Howard(a).CycleTime, eta => Assert.True(mean.ApproximatelyEquals(eta, 1e-12)));
    }

    [Fact]
    public void Karp_SparseRingUsesLinearWorkspaceAndKeepsLengthZeroPrefix()
    {
        const int n = 512;
        var data = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                data[i, j] = j == (i + 1) % n ? i : Eps;
        var a = new MaxPlusMatrix(data);
        Spectral.KarpEigenvalue(a);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var mean = Spectral.KarpEigenvalue(a);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal((n - 1) / 2.0, mean.Value);
        Assert.True(bytes < n * 1024, $"Allocated {bytes} bytes on a sparse ring.");
    }

    [Theory]
    [InlineData(-0.1, 0.2)]
    [InlineData(1.4, 0.1)]
    [InlineData(0.1, 1e-12)]
    [InlineData(1e16, -1)]
    [InlineData(-1e16, -1)]
    [InlineData(-double.MaxValue, double.MaxValue)]
    public void Residuation_RoundsTowardFeasibility(double weight, double bound)
    {
        Assert.True(weight + (bound - weight) > bound);
        var residual = new MaxPlus(bound) / new MaxPlus(weight);
        Assert.Equal(Math.BitDecrement(bound - weight), residual.Value);
        Assert.True(weight + residual.Value <= bound);
        Assert.Equal(-residual.Value, (new MinPlus(-bound) / new MinPlus(-weight)).Value);

        var a = new MaxPlusMatrix(new[,] { { weight, Eps }, { Eps, weight } });
        var b = new MaxPlusMatrix(new[,] { { bound, Top }, { bound, bound } });
        Assert.True((a * a.LeftDivide(b)).LessThanOrEqual(b));
        Assert.True((a.RightDivide(b) * a).LessThanOrEqual(b));
        var v = b.Column(0);
        Assert.True((a * a.GreatestSubsolution(v)).LessThanOrEqual(v));
    }

    [Fact]
    public void JustInTimeInput_MeetsDeadlinesWithoutTolerance()
    {
        var a = MaxPlusMatrix.Parse("[0.1]");
        var system = new MaxPlusLinearSystem(a, MaxPlusMatrix.Parse("[-0.1]"), MaxPlusMatrix.Identity(1));
        MaxPlusVector[] deadlines = [[0.2], [0.3], [0.4], [0.5]];
        var inputs = system.JustInTimeInput(deadlines);
        var trajectory = system.Simulate(MaxPlusVector.Epsilon(1), inputs);
        for (var k = 0; k < deadlines.Length; k++)
        {
            Assert.True(inputs[k][0].IsFinite);
            Assert.True(trajectory[k + 1].Y.LessThanOrEqual(deadlines[k]));
        }
    }

    [Fact]
    public void RecordUpdates_ValidateAllMatricesAndRetainDeconstruction()
    {
        var id = MaxPlusMatrix.Identity(2);
        var system = new MaxPlusLinearSystem(id, id, id);
        var bad = MaxPlusMatrix.Identity(3);
        var top = id.With(0, 0, MaxPlus.Top);
        Assert.Throws<ArgumentException>(() => system with { A = bad });
        Assert.Throws<ArgumentException>(() => system with { B = bad });
        Assert.Throws<ArgumentException>(() => system with { C = bad });
        Assert.Throws<ArgumentException>(() => system with { A = top });
        Assert.Throws<ArgumentException>(() => system with { B = top });
        Assert.Throws<ArgumentException>(() => system with { C = top });
        Assert.Throws<ArgumentNullException>(() => system with { B = null! });
        var updated = system with { A = id, B = new MaxPlusMatrix(2, 3), C = new MaxPlusMatrix(4, 2) };
        var (a, b, c) = updated;
        Assert.Same(id, a);
        Assert.Equal(3, b.Columns);
        Assert.Equal(4, c.Rows);
        Assert.Equal(2, system.InputCount);
    }

    [Fact]
    public void EventGraph_SelectsRepeatedOutputsAndChecksOnlyZeroTokenInternalArcs()
    {
        string[] nodes = ["a", "b", "c"];
        TegPlace[] places = [new("in", "u", "a", 0, 0), new("p", "a", "b", 1, 0),
            new("parallel", "a", "b", 2, 0), new("back", "b", "a", 0, int.MaxValue)];
        var graph = new TimedEventGraph(nodes, places, ["u"], ["c", "a", "c"]);
        Assert.True(graph.IsLive);
        Assert.Equal(MaxPlusMatrix.Parse("[eps eps e; e eps eps; eps eps e]"), graph.OutputMatrix());
        var cycle = new TimedEventGraph(nodes, [.. places, new("zero", "b", "a", 0, 0)], ["u"]);
        Assert.False(cycle.IsLive);
        Assert.Equal(new MaxPlusMatrix(0, 3), cycle.OutputMatrix());
        Assert.False(new TimedEventGraph(nodes, [new("loop", "c", "c", 0, 0)]).IsLive);
        Assert.True(new TimedEventGraph([], []).IsLive);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(17)]
    [InlineData(65)]
    public void Products_MatchScalarReferenceAcrossTilesAndVectorTails(int n)
    {
        var rng = new Random(n);
        double[,] Entries(int rows, int cols, bool special)
        {
            var values = new double[rows, cols];
            for (var i = 0; i < rows; i++)
                for (var j = 0; j < cols; j++)
                    values[i, j] = (special ? rng.Next(12) : 2) switch
                    {
                        0 => Eps, 1 => Top, _ => rng.NextDouble() * 10 - 5
                    };
            return values;
        }

        foreach (var special in new[] { false, true })
        {
            var left = Entries(n + 1, n, special);
            var right = Entries(n, n, special);
            if (special)
            {
                left[0, 0] = Top;
                left[1, 0] = Eps;
                right[0, 0] = Eps;
                right[0, n - 1] = Top;
            }
            var maxA = new MaxPlusMatrix(left);
            var maxB = new MaxPlusMatrix(right);
            var minA = new MinPlusMatrix(left);
            var minB = new MinPlusMatrix(right);
            var max = maxA * maxB;
            var min = minA * minB;
            for (var i = 0; i <= n; i++)
            for (var j = 0; j < n; j++)
            {
                var expectedMax = MaxPlus.Epsilon;
                var expectedMin = MinPlus.Epsilon;
                for (var k = 0; k < n; k++)
                {
                    expectedMax += maxA[i, k] * maxB[k, j];
                    expectedMin += minA[i, k] * minB[k, j];
                }
                Assert.Equal(expectedMax, max[i, j]);
                Assert.Equal(expectedMin, min[i, j]);
            }
#if !MAXPLUS_NETSTANDARD2_1
            Assert.Equal(max, (SemiringMatrix.FromMaxPlus(maxA) * SemiringMatrix.FromMaxPlus(maxB)).ToMaxPlus());
            Assert.Equal(min, (SemiringMatrix.FromMinPlus(minA) * SemiringMatrix.FromMinPlus(minB)).ToMinPlus());
#endif
        }
    }

#if !MAXPLUS_NETSTANDARD2_1
    [Theory]
    [InlineData(1.234567891234567, "")]
    [InlineData(Eps, "G")]
    [InlineData(Top, "F2")]
    [InlineData(0, "g")]
    [InlineData(0, "E")]
    [InlineData(3.25, "F2")]
    [InlineData(-42.125, "0.0000")]
    public void TryFormat_MatchesToStringWithoutAllocating(double number, string format)
    {
        var provider = CultureInfo.GetCultureInfo("fr-FR");
        var max = new MaxPlus(number);
        var min = new MinPlus(number);
        Span<char> buffer = stackalloc char[64];
        Assert.True(max.TryFormat(buffer, out var count, format, provider));
        Assert.Equal(max.ToString(format, provider), buffer[..count].ToString());
        Assert.True(min.TryFormat(buffer, out count, format, provider));
        Assert.Equal(min.ToString(format, provider), buffer[..count].ToString());
        Assert.False(max.TryFormat([], out count, format, provider));
        Assert.Equal(0, count);
        Assert.False(min.TryFormat([], out count, format, provider));
        Assert.Equal(0, count);
        // On .NET 8 without hardware intrinsics the runtime's numeric formatter
        // itself allocates for some formats. Measure that baseline separately.
        long baseline = 0;
        if (!System.Numerics.Vector.IsHardwareAccelerated && double.IsFinite(number) && number != 0)
        {
            var numericFormat = format.Length == 0 ? "R" : format;
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 200; i++)
                number.TryFormat(buffer, out _, numericFormat, provider);
            baseline = GC.GetAllocatedBytesForCurrentThread() - start;
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            max.TryFormat(buffer, out _, format, provider);
            min.TryFormat(buffer, out _, format, provider);
        }
        Assert.Equal(baseline, GC.GetAllocatedBytesForCurrentThread() - before);
    }
#endif
}
