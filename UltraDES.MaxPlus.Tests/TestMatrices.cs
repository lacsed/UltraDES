namespace UltraDES.MaxPlus.Tests;

/// <summary>Seeded random max-plus matrices for the reviewer cross-checks.</summary>
internal static class TestMatrices
{
    public static MaxPlusMatrix Random(Random rng, int rows, int cols, double density, bool integer, bool everyRowFinite = false)
    {
        var d = new double[rows, cols];
        for (var i = 0; i < rows; i++)
        {
            for (var j = 0; j < cols; j++)
                d[i, j] = rng.NextDouble() < density ? Weight(rng, integer) : double.NegativeInfinity;
            if (everyRowFinite && cols > 0)
                d[i, rng.Next(cols)] = Weight(rng, integer);
        }
        return new MaxPlusMatrix(d);
    }

    public static MaxPlusVector RandomVector(Random rng, int n, bool integer)
        => MaxPlusVector.FromValues(Enumerable.Range(0, n).Select(_ => Weight(rng, integer)));

    private static double Weight(Random rng, bool integer)
        => integer ? rng.Next(-5, 10) : Math.Round(rng.NextDouble() * 20 - 5, 3);

    /// <summary>Strongly connected: a Hamiltonian circuit plus random arcs.</summary>
    public static MaxPlusMatrix RandomIrreducible(Random rng, int n, double density, bool integer)
    {
        var m = Random(rng, n, n, density, integer);
        var perm = Enumerable.Range(0, n).OrderBy(_ => rng.Next()).ToArray();
        for (var t = 0; t < n; t++)
        {
            int from = perm[t], to = perm[(t + 1) % n];
            if (m[to, from].IsEpsilon) m = m.With(to, from, Weight(rng, integer));
        }
        return m;
    }

    /// <summary>λ(A) = max over k ≤ n and i of (A^k)_ii / k (definition of the maximum cycle mean).</summary>
    public static double BruteForceLambda(MaxPlusMatrix a)
    {
        var best = double.NegativeInfinity;
        var p = a;
        for (var k = 1; k <= a.Rows; k++)
        {
            for (var i = 0; i < a.Rows; i++)
                best = Math.Max(best, p[i, i].Value / k);
            p = p * a;
        }
        return best;
    }

    public static double[] BruteForceCycleTimeVector(MaxPlusMatrix a)
    {
        var n = a.Rows;
        var local = new double[n];
        var p = a;
        for (var i = 0; i < n; i++) local[i] = double.NegativeInfinity;
        for (var k = 1; k <= n; k++)
        {
            for (var i = 0; i < n; i++) local[i] = Math.Max(local[i], p[i, i].Value / k);
            p = p * a;
        }
        // reach[j, i]: path j -> ... -> i (Baccelli: A[i, j] finite is arc j -> i), reflexive.
        var reach = new bool[n, n];
        for (var i = 0; i < n; i++)
        {
            reach[i, i] = true;
            for (var j = 0; j < n; j++) if (!a[i, j].IsEpsilon) reach[j, i] = true;
        }
        for (var k = 0; k < n; k++) for (var i = 0; i < n; i++) for (var j = 0; j < n; j++)
            if (reach[i, k] && reach[k, j]) reach[i, j] = true;
        var eta = new double[n];
        for (var i = 0; i < n; i++)
        {
            eta[i] = double.NegativeInfinity;
            for (var j = 0; j < n; j++) if (reach[j, i]) eta[i] = Math.Max(eta[i], local[j]);
        }
        return eta;
    }
}
