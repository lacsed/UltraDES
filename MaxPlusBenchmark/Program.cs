using System.Diagnostics;
using System.Globalization;
using UltraDES.MaxPlus;

// Karp vs Howard on random irreducible max-plus matrices (Hamiltonian circuit + random arcs).
// Usage: dotnet run -c Release --project MaxPlusBenchmark -- <out.jsonl> [quick|large]
// The published numbers (wiki/Max-Plus-algebra.md) were measured on a Google Colab VM (AMD EPYC 7B13, 24 vCPU, 47 GB, .NET 8).
var outPath = args.Length > 0 ? args[0] : "results.jsonl";
var quick = args.Length > 1 && args[1] == "quick";
var large = args.Length > 1 && args[1] == "large";
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

var configs = new List<(string Kind, int N, double Degree, bool Integer)>();
int[] sparseSizes = quick ? [50, 100, 200] : large ? [16000, 32000] : [100, 250, 500, 1000, 2000, 4000, 8000];
int[] denseSizes = quick ? [50, 100] : large ? [2000, 3000] : [50, 100, 250, 500, 1000, 1500];
foreach (var n in sparseSizes) { configs.Add(("sparse-int", n, 5, true)); configs.Add(("sparse-real", n, 5, false)); }
foreach (var n in denseSizes) { configs.Add(("dense-int", n, n / 2.0, true)); configs.Add(("dense-real", n, n / 2.0, false)); }

var budget = TimeSpan.FromSeconds(quick ? 20 : large ? 600 : 120);
var skipKarp = new HashSet<string>();
using var w = new StreamWriter(outPath, append: true) { AutoFlush = true };
Console.WriteLine($"cpu={Environment.ProcessorCount} os={System.Runtime.InteropServices.RuntimeInformation.OSDescription} .net={Environment.Version}");

foreach (var (kind, n, degree, integer) in configs)
{
    for (var seed = 1; seed <= 3; seed++)
    {
        var rng = new Random(seed * 7919 + n);
        var a = RandomIrreducible(rng, n, degree, integer);
        var arcs = 0; for (var i = 0; i < n; i++) for (var j = 0; j < n; j++) if (!a[i, j].IsEpsilon) arcs++;

        // warm-up on a small matrix
        if (seed == 1) { var s = RandomIrreducible(new Random(1), 20, 3, true); Spectral.KarpEigenvalue(s); Spectral.Howard(s); }

        GC.Collect(); GC.WaitForPendingFinalizers();
        var sw = Stopwatch.StartNew();
        var h = Spectral.Howard(a);
        var howardMs = sw.Elapsed.TotalMilliseconds;
        var lambdaH = h.CycleTime.Max().Value;

        double? karpMs = null; double? lambdaK = null;
        if (!skipKarp.Contains(kind))
        {
            GC.Collect(); GC.WaitForPendingFinalizers();
            sw.Restart();
            lambdaK = Spectral.KarpEigenvalue(a).Value;
            karpMs = sw.Elapsed.TotalMilliseconds;
            if (sw.Elapsed > budget) skipKarp.Add(kind);
        }
        var agree = lambdaK is null ? (bool?)null : Math.Abs(lambdaK.Value - lambdaH) <= 1e-7 * Math.Max(1, Math.Abs(lambdaH));
        var line = string.Format(CultureInfo.InvariantCulture,
            "{{\"kind\":\"{0}\",\"n\":{1},\"arcs\":{2},\"seed\":{3},\"howard_ms\":{4:F3},\"howard_iter\":{5},\"karp_ms\":{6},\"lambda_howard\":{7:R},\"lambda_karp\":{8},\"agree\":{9}}}",
            kind, n, arcs, seed, howardMs, h.Iterations,
            karpMs is null ? "null" : karpMs.Value.ToString("F3", CultureInfo.InvariantCulture),
            lambdaH, lambdaK is null ? "null" : lambdaK.Value.ToString("R", CultureInfo.InvariantCulture),
            agree is null ? "null" : agree.Value ? "true" : "false");
        w.WriteLine(line); Console.WriteLine(line);
    }
}

static MaxPlusMatrix RandomIrreducible(Random rng, int n, double degree, bool integer)
{
    var d = new double[n, n];
    for (var i = 0; i < n; i++) for (var j = 0; j < n; j++) d[i, j] = double.NegativeInfinity;
    double W() => integer ? rng.Next(-100, 1000) : rng.NextDouble() * 1000 - 100;
    var p = Enumerable.Range(0, n).OrderBy(_ => rng.Next()).ToArray();
    for (var t = 0; t < n; t++) d[p[(t + 1) % n], p[t]] = W();
    var extra = (long)Math.Round(n * Math.Max(0, degree - 1));
    for (long e = 0; e < extra; e++) d[rng.Next(n), rng.Next(n)] = W();
    return new MaxPlusMatrix(d);
}
