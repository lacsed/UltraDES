using System.Numerics;
using UltraDES.Symbolic;
using Xunit;

namespace UltraDES.Tests;

/// <summary>
/// Unit tests of the BDD package: every operation is checked against truth tables over all assignments, canonicity
/// (equivalent functions get the same node), quantification, relational product, renaming (also order-violating),
/// model counting, reference counting and garbage collection under memory pressure (tiny tables force collections in
/// the middle of recursive operations).
/// </summary>
[Trait("Area", "Bdd")]
public class BddManagerTests
{
    // ---------- random Boolean expressions with a direct evaluator ----------
    private abstract record Expr;
    private sealed record VarE(int V) : Expr;
    private sealed record ConstE(bool B) : Expr;
    private sealed record NotE(Expr A) : Expr;
    private sealed record BinE(char Op, Expr A, Expr B) : Expr;
    private sealed record IteE(Expr C, Expr T, Expr E) : Expr;

    private static Expr RandomExpr(Random r, int vars, int depth)
    {
        if (depth == 0 || r.Next(5) == 0)
            return r.Next(12) == 0 ? new ConstE(r.Next(2) == 0) : new VarE(r.Next(vars));
        return r.Next(7) switch
        {
            0 => new NotE(RandomExpr(r, vars, depth - 1)),
            1 => new IteE(RandomExpr(r, vars, depth - 1), RandomExpr(r, vars, depth - 1), RandomExpr(r, vars, depth - 1)),
            _ => new BinE("&|^>=-"[r.Next(6)], RandomExpr(r, vars, depth - 1), RandomExpr(r, vars, depth - 1)),
        };
    }

    private static bool Eval(Expr e, bool[] a) => e switch
    {
        VarE v => a[v.V],
        ConstE c => c.B,
        NotE n => !Eval(n.A, a),
        IteE i => Eval(i.C, a) ? Eval(i.T, a) : Eval(i.E, a),
        BinE b => b.Op switch
        {
            '&' => Eval(b.A, a) && Eval(b.B, a),
            '|' => Eval(b.A, a) || Eval(b.B, a),
            '^' => Eval(b.A, a) ^ Eval(b.B, a),
            '>' => !Eval(b.A, a) || Eval(b.B, a),
            '=' => Eval(b.A, a) == Eval(b.B, a),
            _ => Eval(b.A, a) && !Eval(b.B, a),
        },
        _ => throw new InvalidOperationException(),
    };

    // Builds the BDD following the reference-counting contract: anything kept across another operation is referenced.
    private static int Build(BddManager m, Expr e)
    {
        switch (e)
        {
            case VarE v: return m.Var(v.V);
            case ConstE c: return c.B ? BddManager.True : BddManager.False;
            case NotE n: return m.Not(Build(m, n.A));
            case IteE i:
            {
                var c = m.AddRef(Build(m, i.C));
                var t = m.AddRef(Build(m, i.T));
                var f = Build(m, i.E);
                var res = m.Ite(c, t, f);
                m.DelRef(c); m.DelRef(t);
                return res;
            }
            case BinE b:
            {
                var x = m.AddRef(Build(m, b.A));
                var y = Build(m, b.B);
                var res = b.Op switch
                {
                    '&' => m.And(x, y), '|' => m.Or(x, y), '^' => m.Xor(x, y),
                    '>' => m.Implies(x, y), '=' => m.Equiv(x, y), _ => m.Diff(x, y),
                };
                m.DelRef(x);
                return res;
            }
            default: throw new InvalidOperationException();
        }
    }

    private static IEnumerable<bool[]> Assignments(int n)
    {
        for (var k = 0; k < 1 << n; k++)
            yield return Enumerable.Range(0, n).Select(i => ((k >> i) & 1) == 1).ToArray();
    }

    // Canonical BDD of a truth table, built from minterms (an independent construction).
    private static int FromTruthTable(BddManager m, int n, Func<bool[], bool> f)
    {
        var acc = m.AddRef(BddManager.False);
        foreach (var a in Assignments(n))
        {
            if (!f(a)) continue;
            var minterm = m.AddRef(BddManager.True);
            for (var i = 0; i < n; i++)
            {
                var next = m.AddRef(m.And(minterm, a[i] ? m.Var(i) : m.NotVar(i)));
                m.DelRef(minterm); minterm = next;
            }
            var acc2 = m.AddRef(m.Or(acc, minterm));
            m.DelRef(acc); m.DelRef(minterm); acc = acc2;
        }
        m.DelRef(acc);
        return acc;
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 40).Select(i => new object[] { 7000 + i });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomExpressions_MatchTruthTable_AndAreCanonical(int seed)
    {
        var r = new Random(seed);
        const int n = 7;
        var m = new BddManager(n);
        var e = RandomExpr(r, n, 6);
        var f = m.AddRef(Build(m, e));
        foreach (var a in Assignments(n))
            Assert.Equal(Eval(e, a), m.Evaluate(f, a));
        Assert.Equal(f, FromTruthTable(m, n, a => Eval(e, a)));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TinyTable_ForcesCollections_ResultsStillCorrectAndCanonical(int seed)
    {
        var r = new Random(seed);
        const int n = 8;
        var small = new BddManager(n, initialNodeCapacity: 8, cacheSize: 4);
        var big = new BddManager(n);
        for (var k = 0; k < 5; k++)
        {
            var e = RandomExpr(r, n, 7);
            var fs = small.AddRef(Build(small, e));
            var fb = big.AddRef(Build(big, e));
            foreach (var a in Assignments(n))
                Assert.Equal(Eval(e, a), small.Evaluate(fs, a));
            Assert.Equal(big.NodeCount(fb), small.NodeCount(fs));
            small.CollectGarbage();
            foreach (var a in Assignments(n).Where((_, i) => i % 7 == 0))
                Assert.Equal(Eval(e, a), small.Evaluate(fs, a));
            small.DelRef(fs);
        }
        Assert.True(small.GarbageCollections > 0);
    }

    [Fact]
    public void Canonicity_ClassicIdentities()
    {
        var m = new BddManager(4);
        int a = m.AddRef(m.Var(0)), b = m.AddRef(m.Var(1)), c = m.AddRef(m.Var(2));
        Assert.Equal(m.Not(m.And(a, b)), m.Or(m.Not(a), m.Not(b)));
        Assert.Equal(m.And(a, m.Or(b, c)), m.Or(m.And(a, b), m.And(a, c)));
        Assert.Equal(BddManager.True, m.Or(a, m.Not(a)));
        Assert.Equal(BddManager.False, m.And(a, m.Not(a)));
        Assert.Equal(a, m.Not(m.Not(a)));
        Assert.Equal(m.Ite(a, b, c), m.Or(m.And(a, b), m.And(m.Not(a), c)));
        Assert.Equal(m.Xor(a, b), m.Not(m.Equiv(a, b)));
        Assert.Equal(m.Implies(a, b), m.Or(m.Not(a), b));
        Assert.Equal(m.NotVar(1), m.Not(b));
        Assert.Equal(1, m.NodeCount(a));
        Assert.Equal(0, m.NodeCount(BddManager.True));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Quantifiers_AndRelationalProduct_MatchBruteForce(int seed)
    {
        var r = new Random(seed);
        const int n = 7;
        var m = new BddManager(n, initialNodeCapacity: 64);
        var e1 = RandomExpr(r, n, 5);
        var e2 = RandomExpr(r, n, 5);
        var f = m.AddRef(Build(m, e1));
        var g = m.AddRef(Build(m, e2));
        var qv = Enumerable.Range(0, n).Where(_ => r.Next(2) == 0).ToArray();
        var cube = m.AddRef(m.Cube(qv));

        bool Ex(Func<bool[], bool> p, bool[] a) => Assignments(qv.Length).Any(q =>
        {
            var b = (bool[])a.Clone();
            for (var i = 0; i < qv.Length; i++) b[qv[i]] = q[i];
            return p(b);
        });

        var ex = m.AddRef(m.Exists(f, cube));
        var fa = m.AddRef(m.ForAll(f, cube));
        var rp = m.AddRef(m.AndExists(f, g, cube));
        foreach (var a in Assignments(n))
        {
            Assert.Equal(Ex(x => Eval(e1, x), a), m.Evaluate(ex, a));
            Assert.Equal(!Ex(x => !Eval(e1, x), a), m.Evaluate(fa, a));
            Assert.Equal(Ex(x => Eval(e1, x) && Eval(e2, x), a), m.Evaluate(rp, a));
        }
        Assert.Equal(m.Exists(m.And(f, g), cube), rp);
        Assert.Empty(m.SupportVariables(ex).Intersect(qv));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Rename_ArbitraryInjectiveMaps_MatchBruteForce(int seed)
    {
        var r = new Random(seed);
        const int n = 8;
        var m = new BddManager(n, initialNodeCapacity: 32);
        // expression over variables 0..3, renamed by a random permutation into 0..7 (often order-violating)
        var e = RandomExpr(r, 4, 6);
        var f = m.AddRef(Build(m, e));
        var targets = Enumerable.Range(0, n).OrderBy(_ => r.Next()).Take(4).ToArray();
        var map = Enumerable.Range(0, 4).ToDictionary(i => i, i => targets[i]);
        var g = m.AddRef(m.Rename(f, m.CreateRenaming(map)));
        foreach (var a in Assignments(n))
        {
            var src = Enumerable.Range(0, 4).Select(i => a[targets[i]]).ToArray();
            Assert.Equal(Eval(e, src), m.Evaluate(g, a));
        }
    }

    [Fact]
    public void Rename_SwapVariables()
    {
        var m = new BddManager(3);
        var f = m.AddRef(m.And(m.Var(0), m.NotVar(2)));
        var swap = m.CreateRenaming(new Dictionary<int, int> { [0] = 2, [2] = 0 });
        Assert.Equal(m.And(m.Var(2), m.NotVar(0)), m.Rename(f, swap));
        Assert.Throws<ArgumentException>(() => m.CreateRenaming(new Dictionary<int, int> { [0] = 1, [2] = 1 }));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SatCount_Restrict_Support_MatchBruteForce(int seed)
    {
        var r = new Random(seed);
        const int n = 7;
        var m = new BddManager(n + 2);
        var e = RandomExpr(r, n, 6);
        var f = m.AddRef(Build(m, e));
        var all = Enumerable.Range(0, n).ToArray();
        Assert.Equal(new BigInteger(Assignments(n).Count(a => Eval(e, a))), m.SatCount(f, all));
        // two extra free variables double the count twice
        Assert.Equal(4 * m.SatCount(f, all), m.SatCount(f, Enumerable.Range(0, n + 2).ToArray()));

        var v = r.Next(n);
        var val = r.Next(2) == 1;
        var rf = m.AddRef(m.Restrict(f, v, val));
        foreach (var a in Assignments(n))
        {
            var b = (bool[])a.Clone(); b[v] = val;
            Assert.Equal(Eval(e, b), m.Evaluate(rf, a.Concat(new[] { false, false }).ToArray()));
        }

        var support = m.SupportVariables(f);
        foreach (var x in all)
        {
            var depends = Assignments(n).Any(a => { var b = (bool[])a.Clone(); b[x] = !b[x]; return Eval(e, a) != Eval(e, b); });
            Assert.Equal(depends, support.Contains(x));
        }
        Assert.Equal(m.Cube(support), m.Support(f));
        if (support.Count > 0)
            Assert.Throws<ArgumentException>(() => m.SatCount(f, all.Except(new[] { support[0] }).ToArray()));
    }

    [Fact]
    public void AnySatisfying_IsAModel()
    {
        var m = new BddManager(5);
        var f = m.AddRef(m.And(m.Or(m.Var(0), m.Var(3)), m.NotVar(1)));
        Assert.True(m.TryGetAnySatisfying(f, out var a));
        var full = a.Select(x => x ?? false).ToArray();
        Assert.True(m.Evaluate(f, full));
        Assert.False(m.TryGetAnySatisfying(BddManager.False, out _));
    }

    [Fact]
    public void ReferenceCounting_And_Collection()
    {
        var m = new BddManager(10, initialNodeCapacity: 1024);
        var keep = m.AddRef(Enumerable.Range(0, 10).Aggregate(BddManager.False, (acc, i) => m.Xor(acc, m.Var(i))));
        for (var i = 0; i < 9; i++) m.And(m.Var(i), m.Var(i + 1)); // garbage
        var before = m.AllocatedNodes;
        m.CollectGarbage();
        Assert.True(m.AllocatedNodes < before);
        Assert.Equal(m.NodeCount(keep), m.CountUsedNodes());
        Assert.True(m.PeakUsedNodes >= m.NodeCount(keep));
        Assert.True(m.PeakAllocatedNodes >= before);
        m.DelRef(keep);
        Assert.Throws<InvalidOperationException>(() => m.DelRef(keep));
        m.CollectGarbage();
        Assert.Equal(0, m.AllocatedNodes);
        Assert.Equal(0, m.CountUsedNodes());
    }

    [Fact]
    public void OperationCount_GrowsWithWork_AndCacheAvoidsRecomputation()
    {
        var m = new BddManager(12);
        var f = m.AddRef(Enumerable.Range(0, 12).Aggregate(BddManager.True, (acc, i) => m.And(acc, i % 2 == 0 ? m.Var(i) : m.NotVar(i))));
        var g = m.AddRef(Enumerable.Range(0, 12).Aggregate(BddManager.False, (acc, i) => m.Or(acc, m.Var(i))));
        m.ResetStatistics();
        Assert.Equal(0, m.OperationCount);
        var h = m.AddRef(m.Xor(f, g));
        var first = m.OperationCount;
        Assert.True(first > 0);
        Assert.Equal(h, m.Xor(f, g));
        Assert.Equal(first, m.OperationCount); // second identical call answered by the computed table
    }

    [Fact]
    public void ExactPeakTracking_SeesIntermediatePeak()
    {
        var m = new BddManager(16) { ExactPeakTracking = true };
        var big = m.AddRef(Enumerable.Range(0, 8).Aggregate(BddManager.False, (acc, i) => m.Or(acc, m.And(m.Var(i), m.Var(i + 8)))));
        var size = m.NodeCount(big);
        m.DelRef(big);
        Assert.True(m.PeakUsedNodes >= size);
        Assert.Equal(0, m.CountUsedNodes());
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BddManager(-1));
        var m = new BddManager(3);
        Assert.Throws<ArgumentOutOfRangeException>(() => m.Var(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => m.Not(123456));
        Assert.Equal(3, m.VariableOf(BddManager.True));
        Assert.True(m.IsTerminal(BddManager.False));
    }
}
