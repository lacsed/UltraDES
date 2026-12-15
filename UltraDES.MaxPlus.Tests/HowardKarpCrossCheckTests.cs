using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class HowardKarpCrossCheckTests
{
    [Fact]
    public void HowardVsKarp_600SeededRandomMatrices_IntegerAndRealWeights()
    {
        var rng = new Random(20261215);
        const int totalCases = 600;
        var reducibleCount = 0;
        var irreducibleCount = 0;

        for (var trial = 0; trial < totalCases; trial++)
        {
            var n = 1 + rng.Next(40); // n in 1..40
            var realWeights = (trial & 1) == 1;
            // Vary density from very sparse (~1/n) to dense (0.8) so we cover both reducible and irreducible graphs.
            var density = (trial % 4) switch
            {
                0 => 0.05,
                1 => 0.15,
                2 => 0.35,
                _ => 0.70
            };

            var a = GenerateRandomRowNonEmptyMatrix(rng, n, density, realWeights, forceReducible: trial % 5 == 0 && n >= 4);

            var karpLambda = Spectral.KarpEigenvalue(a);
            var howard = Spectral.Howard(a);
            var expectedReachable = Spectral.SccMaxReachableEigenvalues(a);

            // Global spectral radius matches max cycle time across all nodes.
            var howardMax = howard.CycleTime.Max();
            Assert.True(
                howardMax.ApproximatelyEquals(karpLambda, 1e-7),
                $"Trial {trial} (n={n}, real={realWeights}): Howard max={howardMax} != Karp={karpLambda}");

            // Per-node cycle time matches Karp over all upstream reachable SCCs.
            for (var i = 0; i < n; i++)
            {
                Assert.True(
                    howard.CycleTime[i].ApproximatelyEquals(new MaxPlus(expectedReachable[i]), 1e-7),
                    $"Trial {trial} (n={n}), node {i}: Howard eta={howard.CycleTime[i]} != SccReachable={expectedReachable[i]}");
            }

            // Verify Howard Bellman optimality conditions on (eta, bias).
            VerifyHowardOptimality(a, howard, trial);

            if (Spectral.IsIrreducible(a))
            {
                irreducibleCount++;
                // For irreducible matrices, Bias is a genuine eigenvector: A ⊗ v = λ ⊗ v.
                Assert.True(
                    (a * howard.Bias).ApproximatelyEquals(karpLambda * howard.Bias, 1e-6),
                    $"Trial {trial} (n={n}): Irreducible Howard bias does not satisfy A ⊗ v = λ ⊗ v.");
            }
            else
            {
                reducibleCount++;
            }
        }

        // Sanity check that the random generator covered both regimes substantially.
        Assert.True(irreducibleCount >= 100, $"Expected >= 100 irreducible cases, got {irreducibleCount}.");
        Assert.True(reducibleCount >= 100, $"Expected >= 100 reducible cases, got {reducibleCount}.");
    }

    [Fact]
    public void BruteForceElementaryCycles_MatchesKarpAndHoward_ForSmallN()
    {
        var rng = new Random(987654321);

        for (var trial = 0; trial < 120; trial++)
        {
            var n = 1 + (trial % 6); // n in 1..6
            var realWeights = (trial & 1) == 1;
            var density = 0.25 + 0.55 * rng.NextDouble();

            var data = new double[n, n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    if (rng.NextDouble() < density)
                    {
                        data[i, j] = realWeights
                            ? Math.Round((rng.NextDouble() - 0.3) * 20.0, 3)
                            : rng.Next(-10, 15);
                    }
                    else
                    {
                        data[i, j] = double.NegativeInfinity;
                    }
                }
            }

            var a = new MaxPlusMatrix(data);
            var (bruteMax, brutePerNode) = BruteForceCycleMeans(a);
            var karp = Spectral.KarpEigenvalue(a);

            if (double.IsNegativeInfinity(bruteMax))
            {
                Assert.True(karp.IsEpsilon, $"Trial {trial} (n={n}): expected acyclic ε, got {karp}.");
            }
            else
            {
                Assert.True(
                    karp.ApproximatelyEquals(new MaxPlus(bruteMax), 1e-9),
                    $"Trial {trial} (n={n}): Karp={karp} != BruteForce={bruteMax}");
            }

            // Check per-node reachable cycle mean against brute force.
            var sccReachable = Spectral.SccMaxReachableEigenvalues(a);
            for (var i = 0; i < n; i++)
            {
                Assert.True(
                    new MaxPlus(sccReachable[i]).ApproximatelyEquals(new MaxPlus(brutePerNode[i]), 1e-9),
                    $"Trial {trial} (n={n}), node {i}: SccReachable={sccReachable[i]} != BruteForce={brutePerNode[i]}");
            }

            // If every row has at least one finite entry, also check Howard against brute force.
            var allRowsFinite = true;
            for (var i = 0; i < n && allRowsFinite; i++)
            {
                var rowHasFinite = false;
                for (var j = 0; j < n; j++)
                {
                    if (a[i, j].IsFinite)
                    {
                        rowHasFinite = true;
                        break;
                    }
                }
                if (!rowHasFinite) allRowsFinite = false;
            }

            if (allRowsFinite)
            {
                var h = Spectral.Howard(a);
                Assert.True(
                    h.CycleTime.Max().ApproximatelyEquals(new MaxPlus(bruteMax), 1e-8),
                    $"Trial {trial} (n={n}): Howard max != BruteForce={bruteMax}");
                for (var i = 0; i < n; i++)
                {
                    Assert.True(
                        h.CycleTime[i].ApproximatelyEquals(new MaxPlus(brutePerNode[i]), 1e-8),
                        $"Trial {trial} (n={n}), node {i}: Howard eta={h.CycleTime[i]} != BruteForce={brutePerNode[i]}");
                }
            }
        }
    }

    [Fact]
    public void Eigenvectors_SatisfyEigenEquation_AcrossRandomCyclicMatrices()
    {
        var rng = new Random(135792468);

        for (var trial = 0; trial < 150; trial++)
        {
            var n = 1 + rng.Next(18);
            var realWeights = (trial & 1) == 1;
            var makeIrreducible = trial < 100;

            var a = makeIrreducible
                ? GenerateRandomIrreducibleMatrix(rng, n, 0.3, realWeights)
                : GenerateRandomRowNonEmptyMatrix(rng, n, 0.2, realWeights, forceReducible: n >= 4);

            var lambda = Spectral.KarpEigenvalue(a);
            Assert.True(lambda.IsFinite);

            var cg = Spectral.CriticalGraph(a);
            Assert.NotEmpty(cg.Nodes);
            Assert.NotEmpty(cg.Arcs);
            Assert.NotEmpty(cg.Components);

            var vMat = Spectral.Eigenvectors(a);
            Assert.Equal(n, vMat.Rows);
            Assert.Equal(cg.Components.Count, vMat.Columns);

            for (var col = 0; col < vMat.Columns; col++)
            {
                var v = vMat.Column(col);
                var hasFinite = false;
                for (var i = 0; i < n; i++)
                {
                    if (v[i].IsFinite) hasFinite = true;
                    if (makeIrreducible)
                        Assert.True(v[i].IsFinite, $"Trial {trial}: irreducible eigenvector has ε at {i}.");
                }
                Assert.True(hasFinite);

                var lhs = a * v;
                var rhs = lambda * v;
                Assert.True(
                    lhs.ApproximatelyEquals(rhs, 1e-6),
                    $"Trial {trial} (n={n}, col={col}): A ⊗ v != λ ⊗ v (λ={lambda}).");
            }
        }
    }

    [Fact]
    public void NumericalStability_LargeNonDyadicEigenvalueAndMultiScaleHoward()
    {
        // 45-node complete 3-partite graph: layer 0 -> layer 1 (weight 1), layer 1 -> layer 2 (weight 0),
        // layer 2 -> layer 0 (weight 0). Every directed cycle has length divisible by 3 and mean 1/3.
        // Without diagonal clamping in Floyd-Warshall, +1e-16 rounding error in 1 - 1/3 would double
        // 45 times to ~1e-3 and corrupt CriticalGraph and Eigenvectors.
        const int n = 45;
        var data = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                var fromLayer = j % 3;
                var toLayer = i % 3;
                if (toLayer == (fromLayer + 1) % 3)
                    data[i, j] = fromLayer == 0 ? 1.0 : 0.0;
                else
                    data[i, j] = double.NegativeInfinity;
            }
        }

        var tripartite = new MaxPlusMatrix(data);
        var lambda = Spectral.KarpEigenvalue(tripartite);
        Assert.True(lambda.ApproximatelyEquals(1.0 / 3.0, 1e-12));

        var cg = Spectral.CriticalGraph(tripartite);
        Assert.Equal(n, cg.Nodes.Count);
        Assert.Single(cg.Components);
        Assert.Equal(3, Spectral.Cyclicity(tripartite));

        var evecs = Spectral.Eigenvectors(tripartite);
        Assert.Equal(1, evecs.Columns);
        var v = evecs.Column(0);
        Assert.True((tripartite * v).ApproximatelyEquals(lambda * v, 1e-9));

        // Multi-scale & highly degenerate Howard tests (weights in {0,1,2}, ~1e6, and ~1e-4).
        var rng = new Random(424242);
        var scales = new[] { 1.0, 1e6, 1e-4 };
        foreach (var scale in scales)
        {
            for (var t = 0; t < 20; t++)
            {
                var m = 10 + rng.Next(15);
                var raw = new double[m, m];
                for (var i = 0; i < m; i++)
                {
                    var count = 0;
                    for (var j = 0; j < m; j++)
                    {
                        if (rng.NextDouble() < 0.25)
                        {
                            raw[i, j] = rng.Next(0, 3) * scale;
                            count++;
                        }
                        else
                        {
                            raw[i, j] = double.NegativeInfinity;
                        }
                    }
                    if (count == 0)
                        raw[i, rng.Next(m)] = rng.Next(0, 3) * scale;
                }

                var mat = new MaxPlusMatrix(raw);
                var karp = Spectral.KarpEigenvalue(mat);
                var howard = Spectral.Howard(mat);
                var expected = Spectral.SccMaxReachableEigenvalues(mat);

                Assert.True(howard.CycleTime.Max().ApproximatelyEquals(karp, 1e-7));
                for (var i = 0; i < m; i++)
                    Assert.True(howard.CycleTime[i].ApproximatelyEquals(new MaxPlus(expected[i]), 1e-7));
            }
        }
    }

    private static MaxPlusMatrix GenerateRandomRowNonEmptyMatrix(
        Random rng,
        int n,
        double density,
        bool realWeights,
        bool forceReducible)
    {
        var data = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
                data[i, j] = double.NegativeInfinity;
        }

        // If forceReducible, split vertices into block-lower-triangular form so upper-right block is ε.
        var split = forceReducible ? 1 + rng.Next(n - 1) : 0;

        for (var i = 0; i < n; i++)
        {
            var maxAllowedCol = (forceReducible && i < split) ? split : n;
            var finiteCount = 0;
            for (var j = 0; j < maxAllowedCol; j++)
            {
                if (rng.NextDouble() < density)
                {
                    data[i, j] = NextWeight(rng, realWeights);
                    finiteCount++;
                }
            }

            if (finiteCount == 0)
            {
                var j = rng.Next(maxAllowedCol);
                data[i, j] = NextWeight(rng, realWeights);
            }
        }

        return new MaxPlusMatrix(data);
    }

    private static MaxPlusMatrix GenerateRandomIrreducibleMatrix(Random rng, int n, double density, bool realWeights)
    {
        var data = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                data[i, j] = rng.NextDouble() < density
                    ? NextWeight(rng, realWeights)
                    : double.NegativeInfinity;
            }
        }

        // Guarantee strong connectivity via a Hamiltonian cycle 0 -> 1 -> ... -> n-1 -> 0 (arc j -> i is A[i, j]).
        for (var j = 0; j < n; j++)
        {
            var i = (j + 1) % n;
            if (double.IsNegativeInfinity(data[i, j]))
                data[i, j] = NextWeight(rng, realWeights);
        }

        return new MaxPlusMatrix(data);
    }

    private static double NextWeight(Random rng, bool realWeights)
        => realWeights
            ? Math.Round((rng.NextDouble() - 0.25) * 40.0, 4)
            : rng.Next(-10, 25);

    private static void VerifyHowardOptimality(MaxPlusMatrix a, HowardResult h, int trial)
    {
        var n = a.Rows;
        const double tol = 1e-6;

        for (var i = 0; i < n; i++)
        {
            var etaI = h.CycleTime[i].Value;
            var biasI = h.Bias[i].Value;
            var pi = h.Policy[i];
            Assert.True(a[i, pi].IsFinite, $"Trial {trial}: policy[{i}]={pi} points to ε.");

            // Policy edge achieves eta[i] and bias[i].
            Assert.True(
                new MaxPlus(h.CycleTime[pi].Value).ApproximatelyEquals(new MaxPlus(etaI), tol),
                $"Trial {trial}: eta[pi[{i}]] != eta[{i}].");
            Assert.True(
                new MaxPlus(a[i, pi].Value - etaI + h.Bias[pi].Value).ApproximatelyEquals(new MaxPlus(biasI), tol),
                $"Trial {trial}: bias policy equation violated at node {i}.");

            var maxEta = double.NegativeInfinity;
            var maxBias = double.NegativeInfinity;
            for (var j = 0; j < n; j++)
            {
                if (!a[i, j].IsFinite) continue;
                var ej = h.CycleTime[j].Value;
                if (ej > maxEta) maxEta = ej;
                if (new MaxPlus(ej).ApproximatelyEquals(new MaxPlus(etaI), 1e-7))
                {
                    var cand = a[i, j].Value - etaI + h.Bias[j].Value;
                    if (cand > maxBias) maxBias = cand;
                }
            }

            Assert.True(maxEta <= etaI + tol * Math.Max(1.0, Math.Abs(etaI)),
                $"Trial {trial}: row {i} has strictly better cycle time {maxEta} > {etaI}.");
            Assert.True(maxBias <= biasI + tol * Math.Max(1.0, Math.Abs(biasI)),
                $"Trial {trial}: row {i} has strictly better bias {maxBias} > {biasI}.");
        }
    }

    private static (double GlobalMax, double[] PerNodeReachableMax) BruteForceCycleMeans(MaxPlusMatrix a)
    {
        var n = a.Rows;
        // Build reachability matrix reach[u, v] = true iff u can reach v in G(A) (Baccelli: A[i, j] is j -> i).
        var reach = new bool[n, n];
        for (var i = 0; i < n; i++)
            reach[i, i] = true;

        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if (a[i, j].IsFinite)
                    reach[j, i] = true;
            }
        }

        for (var k = 0; k < n; k++)
        {
            for (var u = 0; u < n; u++)
            {
                if (!reach[u, k]) continue;
                for (var v = 0; v < n; v++)
                {
                    if (reach[k, v]) reach[u, v] = true;
                }
            }
        }

        var globalMax = double.NegativeInfinity;
        var perNodeMax = new double[n];
        Array.Fill(perNodeMax, double.NegativeInfinity);

        var visited = new bool[n];
        for (var start = 0; start < n; start++)
        {
            visited[start] = true;
            DfsCycles(start, start, 0.0, 0);
            visited[start] = false;
        }

        return (globalMax, perNodeMax);

        void DfsCycles(int start, int u, double weightSum, int length)
        {
            // Outgoing arcs u -> v correspond to A[v, u] finite.
            for (var v = start; v < n; v++)
            {
                var entry = a[v, u];
                if (!entry.IsFinite) continue;

                var nextWeight = weightSum + entry.Value;
                var nextLen = length + 1;

                if (v == start)
                {
                    var mean = nextWeight / nextLen;
                    if (mean > globalMax) globalMax = mean;
                    for (var target = 0; target < n; target++)
                    {
                        if (reach[start, target] && mean > perNodeMax[target])
                            perNodeMax[target] = mean;
                    }
                }
                else if (!visited[v])
                {
                    visited[v] = true;
                    DfsCycles(start, v, nextWeight, nextLen);
                    visited[v] = false;
                }
            }
        }
    }
}
