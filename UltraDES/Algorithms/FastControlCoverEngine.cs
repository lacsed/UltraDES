using System;
using System.Collections.Generic;

namespace UltraDES;

/// <summary>
/// Pair-memoized backward propagation with rollback union-find for Su-Wonham (2004) control covers.
/// Inspired by Liu, Wu, Zhang, Cai and Cai (International Journal of Control 98(2), 481-491, 2025,
/// doi:10.1080/00207179.2024.2332518), not an implementation of their FLA pseudocode.
/// </summary>
/// <remarks>
/// <para>
/// Direct conflicts seed a symmetric bit table. If two states cannot merge, neither can any two
/// predecessors under a common event. Propagation uses immutable predecessor lists and queues a
/// permanent state pair only once. Tentative roots aggregate decisions and force shared successors
/// to agree. The cache is only an early rejection test: a missed inherited entry during speculation
/// cannot hide a conflict because the entire successor closure is checked before commit.
/// </para>
/// <para>
/// With fixed machine words (w = 64), the non-repeated-rollback regime costs O(|Sigma| n^2 / w + n^2).
/// This is a fixed-word bound, not a w-fold speedup of scalar event scans: each event has at most n^2
/// predecessor products over all distinct destination pairs. At most n-1 committed unions scan n
/// cache entries each, and inherited bits are inserted only once. Repeated rollback can instead
/// require O(|Sigma| n^3) time: O(n^2) attempts, each forcing up to n-1 unions with alphabet-sized
/// work and bounded rank on integer indices. See <see cref="FastLocalizationAlgorithmEngine"/> for
/// the alternative with a quadratic worst-case bound in n.
/// </para>
/// </remarks>
internal sealed class FastControlCoverEngine
{
    private readonly int _n;
    private readonly int _eventCount;
    private readonly int _words;
    private readonly int[][] _succ;          // [node][event] -> node or -1
    private readonly bool[][] _enables;      // [node][target]
    private readonly bool[][] _disables;     // [node][target]
    private readonly bool[] _mustMark;
    private readonly bool[] _mustNotMark;
    private readonly bool _enforceMarking;
    private bool[][] _markingGroups;
    private bool _useMarkingGroups;

    private readonly int[] _parent;
    private readonly int[] _rank;
    private readonly List<int>[] _members;

    private readonly bool[][] _gEnables;
    private readonly bool[][] _gDisables;
    private readonly bool[] _gMustMark;
    private readonly bool[] _gMustNotMark;
    private bool[][] _gGroups;
    private readonly int[][] _gSucc;
    private readonly List<int>[][] _pred;  // [state][event] original predecessors
    private readonly ulong[][] _nonMergeable; // Permanent incompatibilities between original states

    private long _pairChecks;
    private long _cacheHits;
    private long _directConflicts;
    private long _propagated;

    /// <summary>
    /// Creates a Su-Wonham control-cover engine for supervisor states or symbolic blocks. Successor rows
    /// use -1 for absent transitions. Decision columns describe localization targets. Optional marking
    /// obligations are used by symbolic reduction; explicit reduction supplies M/T groups instead.
    /// </summary>
    public FastControlCoverEngine(
        int nodeCount,
        int eventCount,
        int[][] succ,
        bool[][] enables,
        bool[][] disables,
        bool[] mustMark,
        bool[] mustNotMark,
        bool enforceMarking)
    {
        _n = nodeCount;
        _eventCount = eventCount;
        _words = Math.Max(1, (nodeCount + 63) / 64);
        _succ = succ;
        _enables = enables;
        _disables = disables;
        _mustMark = mustMark;
        _mustNotMark = mustNotMark;
        _enforceMarking = enforceMarking;

        _parent = new int[_n];
        _rank = new int[_n];
        _members = new List<int>[_n];
        _gEnables = new bool[_n][];
        _gDisables = new bool[_n][];
        _gMustMark = new bool[_n];
        _gMustNotMark = new bool[_n];
        _gSucc = new int[_n][];
        _pred = new List<int>[_n][];
        _nonMergeable = new ulong[_n][];
    }

    /// <summary>Number of candidate class-pair mergeability queries answered by the engine.</summary>
    public long PairChecks => _pairChecks;

    /// <summary>Number of mergeability queries answered directly from the non-mergeable table.</summary>
    public long NonMergeableCacheHits => _cacheHits;

    /// <summary>Number of class pairs declared non-mergeable because of a direct control or marking conflict.</summary>
    public long DirectConflicts => _directConflicts;

    /// <summary>Number of class pairs declared non-mergeable by backward propagation through predecessors.</summary>
    public long PropagatedIncompatibilities => _propagated;

    /// <summary>
    /// Configures the marking convention of <see cref="DeterministicFiniteAutomaton.ReduceSupervisor"/>: each node
    /// carries four flags (plant marked and supervisor marked, plant marked and supervisor unmarked, plant unmarked
    /// and supervisor marked, plant unmarked and supervisor unmarked). Two classes conflict when their union has both
    /// flags of the first pair or both flags of the second pair.
    /// </summary>
    public void SetMarkingGroups(bool[][] flags, bool enforce)
    {
        _markingGroups = flags;
        _useMarkingGroups = enforce;
    }

    private int Find(int x)
    {
        while (_parent[x] != x) x = _parent[x];
        return x;
    }

    private static bool Get(ulong[] bits, int i) => (bits[i >> 6] & (1UL << (i & 63))) != 0;

    private static void Set(ulong[] bits, int i) => bits[i >> 6] |= 1UL << (i & 63);

    // Undo log for tentative merges. Entry kinds:
    // 0 union (x = survivor, y = absorbed, z = 1 if rank[x] was incremented)
    // 1 enables[x][y] changed, 2 disables[x][y] changed, 3 mustMark[x], 4 mustNotMark[x], 5 group flag [x][y]
    // 6 succ[x][y] changed from z. No cache or propagation work is done speculatively.
    private readonly List<(byte Kind, int X, int Y, int Z)> _log = new List<(byte, int, int, int)>();
    private bool _logging;

    private void Rollback(int mark)
    {
        for (var k = _log.Count - 1; k >= mark; k--)
        {
            var (kind, x, y, z) = _log[k];
            switch (kind)
            {
                case 0:
                    _parent[y] = y;
                    if (z == 1) _rank[x]--;
                    break;
                case 1: _gEnables[x][y] = false; break;
                case 2: _gDisables[x][y] = false; break;
                case 3: _gMustMark[x] = false; break;
                case 4: _gMustNotMark[x] = false; break;
                case 5: _gGroups[x][y] = false; break;
                case 6: _gSucc[x][y] = z; break;
            }
        }

        _log.RemoveRange(mark, _log.Count - mark);
    }

    private readonly Queue<(int X, int Y)> _queue = new();

    private void RecordPair(int x, int y)
    {
        Set(_nonMergeable[x], y);
        Set(_nonMergeable[y], x);
        _queue.Enqueue((x, y));
    }

    // Only called on a settled partition. Each class rectangle is either entirely set or entirely clear.
    private void MarkNonMergeable(int a, int b, bool direct)
    {
        a = Find(a);
        b = Find(b);
        if (a == b || Get(_nonMergeable[a], b)) return;
        if (direct) _directConflicts++; else _propagated++;
        foreach (var x in _members[a])
        foreach (var y in _members[b])
            RecordPair(x, y);
    }

    private void Propagate()
    {
        while (_queue.Count > 0)
        {
            var (x, y) = _queue.Dequeue();
            for (var e = 0; e < _eventCount; e++)
            {
                var px = _pred[x][e];
                var py = _pred[y][e];
                if (px == null || py == null) continue;
                foreach (var p in px)
                foreach (var q in py)
                    MarkNonMergeable(p, q, false);
            }
        }
    }

    private bool DirectConflict(int a, int b)
    {
        var ea = _gEnables[a];
        var da = _gDisables[a];
        var eb = _gEnables[b];
        var db = _gDisables[b];
        for (var t = 0; t < ea.Length; t++)
        {
            if ((ea[t] && db[t]) || (eb[t] && da[t])) return true;
        }

        if (_enforceMarking && ((_gMustMark[a] && _gMustNotMark[b]) || (_gMustMark[b] && _gMustNotMark[a])))
            return true;

        if (_useMarkingGroups)
        {
            var ga = _gGroups[a];
            var gb = _gGroups[b];
            if (((ga[0] || gb[0]) && (ga[1] || gb[1])) || ((ga[2] || gb[2]) && (ga[3] || gb[3])))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Tentatively combines control, marking and successor rows by rank. Defer cache inheritance and
    /// predecessor propagation until commit, so failed unions cost only one scan of the alphabet.
    /// </summary>
    private void Unite(int a, int b)
    {
        if (_rank[a] < _rank[b]) (a, b) = (b, a);

        // Aggregate control and marking information.
        var ea = _gEnables[a];
        var eb = _gEnables[b];
        var da = _gDisables[a];
        var db = _gDisables[b];
        for (var t = 0; t < ea.Length; t++)
        {
            if (!ea[t] && eb[t])
            {
                ea[t] = true;
                if (_logging) _log.Add((1, a, t, 0));
            }

            if (!da[t] && db[t])
            {
                da[t] = true;
                if (_logging) _log.Add((2, a, t, 0));
            }
        }

        if (!_gMustMark[a] && _gMustMark[b])
        {
            _gMustMark[a] = true;
            if (_logging) _log.Add((3, a, 0, 0));
        }

        if (!_gMustNotMark[a] && _gMustNotMark[b])
        {
            _gMustNotMark[a] = true;
            if (_logging) _log.Add((4, a, 0, 0));
        }

        if (_useMarkingGroups)
        {
            for (var k = 0; k < 4; k++)
            {
                if (!_gGroups[a][k] && _gGroups[b][k])
                {
                    _gGroups[a][k] = true;
                    if (_logging) _log.Add((5, a, k, 0));
                }
            }
        }

        // Successors are resolved through Find when used, not redirected across the entire graph.
        for (var e = 0; e < _eventCount; e++)
        {
            if (_gSucc[a][e] < 0 && _gSucc[b][e] >= 0)
            {
                if (_logging) _log.Add((6, a, e, -1));
                _gSucc[a][e] = _gSucc[b][e];
            }
        }

        _parent[b] = a;
        var rankIncreased = _rank[a] == _rank[b];
        if (rankIncreased) _rank[a]++;
        if (_logging) _log.Add((0, a, b, rankIncreased ? 1 : 0));

        _touched.Add((a, b));
    }

    private readonly List<(int Kept, int Absorbed)> _touched = new();

    /// <summary>
    /// Replays committed unions in order. At each step rows are uniform on the current member lists.
    /// Expand only the missing side of a conflict, including all its original predecessors. Direct
    /// conflicts distribute over union, so no additional direct conflict scan is needed.
    /// </summary>
    private void RefreshAfterMerge(List<(int Kept, int Absorbed)> touched)
    {
        foreach (var (a, b) in touched)
        {
            for (var z = 0; z < _n; z++)
            {
                var left = Get(_nonMergeable[a], z);
                if (left == Get(_nonMergeable[b], z)) continue;
                foreach (var x in _members[left ? b : a]) RecordPair(x, z);
            }
            _members[a].AddRange(_members[b]);
            _members[b].Clear();
        }

        for (var i = 0; i < _n; i++) _parent[i] = Find(i);
        Propagate();
    }

    /// <summary>
    /// Evaluates the congruence closure of merging roots <paramref name="a"/> and <paramref name="b"/> tentatively.
    /// The closure is committed when every union it forces is compatible, and rolled back otherwise, in which case
    /// the candidate pair is recorded in the non-mergeable table and the incompatibility is propagated backwards.
    /// </summary>
    /// <returns><c>true</c> when the merge was committed.</returns>
    private bool TryMergeClosure(int a, int b)
    {
        var mark = _log.Count;
        _logging = true;
        _touched.Clear();
        var stack = new Stack<(int, int)>();
        stack.Push((a, b));
        var ok = true;
        while (stack.Count > 0)
        {
            var (u, v) = stack.Pop();
            var ru = Find(u);
            var rv = Find(v);
            if (ru == rv) continue;

            if (Get(_nonMergeable[ru], rv) || DirectConflict(ru, rv))
            {
                ok = false;
                break;
            }

            // Record successor pairs before uniting.
            var su = _gSucc[ru];
            var sv = _gSucc[rv];
            for (var e = 0; e < _eventCount; e++)
            {
                var du = su[e];
                var dv = sv[e];
                if (du >= 0 && dv >= 0 && du != dv) stack.Push((du, dv));
            }

            Unite(ru, rv);
        }

        _logging = false;
        if (!ok)
        {
            Rollback(mark);
            MarkNonMergeable(a, b, false);
            Propagate();
            return false;
        }

        _log.RemoveRange(mark, _log.Count - mark);
        RefreshAfterMerge(_touched);
        return true;
    }

    /// <summary>
    /// Computes the Su-Wonham (2004) control cover.
    /// </summary>
    /// <param name="order">Order in which candidate classes are considered.</param>
    /// <param name="classCount">Receives the number of classes in the computed cover.</param>
    /// <returns>An array mapping every node to a compact class index in <c>0 .. ClassCount - 1</c>.</returns>
    public int[] Compute(int[] order, out int classCount)
    {
        for (var i = 0; i < _n; i++)
        {
            _parent[i] = i;
            _rank[i] = 0;
            _members[i] = new List<int> { i };
            _gEnables[i] = (bool[])_enables[i].Clone();
            _gDisables[i] = (bool[])_disables[i].Clone();
            _gMustMark[i] = _enforceMarking && _mustMark[i];
            _gMustNotMark[i] = _enforceMarking && _mustNotMark[i];
            _gSucc[i] = (int[])_succ[i].Clone();
            _nonMergeable[i] = new ulong[_words];
            if (_useMarkingGroups)
            {
                _gGroups ??= new bool[_n][];
                _gGroups[i] = (bool[])_markingGroups[i].Clone();
            }
            _pred[i] = new List<int>[_eventCount];
        }

        for (var i = 0; i < _n; i++)
        {
            for (var e = 0; e < _eventCount; e++)
            {
                var d = _succ[i][e];
                if (d >= 0) (_pred[d][e] ??= new List<int>()).Add(i);
            }
        }

        // Initial non-mergeable list: direct control and marking conflicts.
        for (var i = 0; i < _n; i++)
        {
            for (var j = i + 1; j < _n; j++)
            {
                if (DirectConflict(i, j)) MarkNonMergeable(i, j, true);
            }
        }

        Propagate();

        for (var ia = 0; ia < _n; ia++)
        {
            for (var ib = ia + 1; ib < _n; ib++)
            {
                var ra = Find(order[ia]);
                var rb = Find(order[ib]);
                if (ra == rb) continue;
                _pairChecks++;
                if (Get(_nonMergeable[ra], rb))
                {
                    _cacheHits++;
                    continue;
                }

                TryMergeClosure(ra, rb);
            }
        }

        var map = new Dictionary<int, int>();
        var result = new int[_n];
        for (var i = 0; i < _n; i++)
        {
            var r = Find(i);
            if (!map.TryGetValue(r, out var c))
            {
                c = map.Count;
                map[r] = c;
            }

            result[i] = c;
        }

        classCount = map.Count;
        _classMustMark = new bool[classCount];
        _classSucc = new int[classCount][];
        foreach (var kv in map)
        {
            _classMustMark[kv.Value] = _gMustMark[kv.Key];
            var succ = new int[_eventCount];
            for (var e = 0; e < _eventCount; e++)
            {
                var s = _gSucc[kv.Key][e];
                succ[e] = s >= 0 ? map[Find(s)] : -1;
            }

            _classSucc[kv.Value] = succ;
        }

        return result;
    }

    private bool[] _classMustMark;
    private int[][] _classSucc;

    /// <summary>For every class, whether it contains a node required to be marked.</summary>
    public bool[] ClassMustMark => _classMustMark;

    /// <summary>Class-level successor table (<c>-1</c> when the event is not active).</summary>
    public int[][] ClassSucc => _classSucc;
}
