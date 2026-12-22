using System;
using System.Collections.Generic;

namespace UltraDES;

/// <summary>
/// Pair-memoized control-cover engine implementing the O(n^2) supervisor reduction and localisation algorithm of
/// Liu, Wu, Zhang, Cai and Cai (International Journal of Control 98(2), 2025).
/// </summary>
/// <remarks>
/// <para>
/// The engine receives a deterministic transition system whose nodes are supervisor states (or symbolic blocks) and,
/// for every node, the set of target events it enables, the set of target events it disables, and optional marking
/// requirements. It computes a control congruence by greedily merging classes, exactly as in the Su-Wonham control
/// cover procedure, but it never repeats a control-consistency test.
/// </para>
/// <para>
/// Two symmetric tables over the <em>current</em> classes are maintained:
/// <list type="bullet">
///   <item><description>
///     a <b>non-mergeable</b> table storing class pairs that are known to be incompatible, either because they
///     conflict directly (one enables a target event that the other disables, or their marking requirements differ)
///     or because merging them would, through the congruence requirement, force an incompatible pair of successors;
///   </description></item>
///   <item><description>
///     the predecessor lists of every class and event, which allow a newly discovered incompatibility to be pushed
///     backwards: if <c>X</c> and <c>Y</c> are non-mergeable, then for every event <c>e</c> every predecessor of
///     <c>X</c> under <c>e</c> is non-mergeable with every predecessor of <c>Y</c> under <c>e</c>.
///   </description></item>
/// </list>
/// Incompatibilities are propagated backwards as soon as they are discovered (initially from the direct conflicts,
/// later whenever a merge creates a new incompatibility between successor classes), so every class pair is declared
/// non-mergeable at most once and a mergeability query is a single table lookup. Every pair of elements of the
/// non-mergeable table is therefore examined a constant number of times over the whole run. All tables are bit sets
/// indexed by node identifiers; when two classes are united, the absorbed identifier is redirected to the surviving
/// one in every bit set, which costs O(n) per union and O(n^2) in total. With bit-parallel set operations the total
/// running time is O(|Sigma| n^2 / w + n^2) for machine word size <c>w</c>, that is, quadratic in the number of
/// nodes <c>n</c>, instead of the O(n^3) to O(n^4) behaviour of repeatedly re-exploring mergeability.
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
    private readonly bool[] _alive;

    private readonly bool[][] _gEnables;
    private readonly bool[][] _gDisables;
    private readonly bool[] _gMustMark;
    private readonly bool[] _gMustNotMark;
    private bool[][] _gGroups;
    private readonly int[][] _gSucc;
    private readonly ulong[][][] _pred;      // [root][event] bit set of predecessor roots
    private readonly ulong[][] _nonMergeable; // [root] bit set of roots non-mergeable with root

    private long _pairChecks;
    private long _cacheHits;
    private long _directConflicts;
    private long _propagated;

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
        _alive = new bool[_n];
        _gEnables = new bool[_n][];
        _gDisables = new bool[_n][];
        _gMustMark = new bool[_n];
        _gMustNotMark = new bool[_n];
        _gSucc = new int[_n][];
        _pred = new ulong[_n][][];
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

    private static void Clear(ulong[] bits, int i) => bits[i >> 6] &= ~(1UL << (i & 63));

    // Undo log for tentative merges. Entry kinds:
    // 0 union (x = survivor, y = absorbed, z = 1 if rank[x] was incremented)
    // 1 enables[x][y] changed, 2 disables[x][y] changed, 3 mustMark[x], 4 mustNotMark[x], 5 group flag [x][y]
    // 6 succ[x][y] changed from z, 7 bit y newly set in nonMergeable[x], 8 bit y newly set in pred[x][z]
    private readonly List<(byte Kind, int X, int Y, int Z)> _log = new List<(byte, int, int, int)>();
    private bool _logging;

    private void SetLogged(ulong[] bits, int i, byte kind, int x, int z)
    {
        if (!Get(bits, i))
        {
            Set(bits, i);
            if (_logging) _log.Add((kind, x, i, z));
        }
    }

    private void Rollback(int mark)
    {
        for (var k = _log.Count - 1; k >= mark; k--)
        {
            var (kind, x, y, z) = _log[k];
            switch (kind)
            {
                case 0:
                    _parent[y] = y;
                    _alive[y] = true;
                    if (z == 1) _rank[x]--;
                    break;
                case 1: _gEnables[x][y] = false; break;
                case 2: _gDisables[x][y] = false; break;
                case 3: _gMustMark[x] = false; break;
                case 4: _gMustNotMark[x] = false; break;
                case 5: _gGroups[x][y] = false; break;
                case 6: _gSucc[x][y] = z; break;
                case 7: Clear(_nonMergeable[x], y); break;
                case 8: Clear(_pred[x][z], y); break;
            }
        }

        _log.RemoveRange(mark, _log.Count - mark);
        _queue.Clear();
    }

    private readonly Queue<int> _queue = new Queue<int>();

    /// <summary>Declares two distinct live roots non-mergeable and schedules backward propagation.</summary>
    private void MarkNonMergeable(int a, int b, bool direct)
    {
        a = Find(a);
        b = Find(b);
        if (a == b) return;
        if (Get(_nonMergeable[a], b)) return;
        SetLogged(_nonMergeable[a], b, 7, a, 0);
        SetLogged(_nonMergeable[b], a, 7, b, 0);
        if (direct) _directConflicts++; else _propagated++;
        _queue.Enqueue(a);
        _queue.Enqueue(b);
    }

    private void Propagate()
    {
        while (_queue.Count > 0)
        {
            var x = Find(_queue.Dequeue());
            var y = Find(_queue.Dequeue());
            if (x == y) continue;

            for (var e = 0; e < _eventCount; e++)
            {
                var px = _pred[x][e];
                var py = _pred[y][e];
                if (IsZero(px) || IsZero(py)) continue;

                for (var w = 0; w < _words; w++)
                {
                    var bits = px[w];
                    while (bits != 0)
                    {
                        var bit = TrailingZeroCount(bits);
                        bits &= bits - 1;
                        var p = Find((w << 6) + bit);
                        MarkPredecessorsNonMergeable(p, py);
                    }
                }
            }
        }
    }

    private void MarkPredecessorsNonMergeable(int p, ulong[] predecessors)
    {
        for (var w = 0; w < _words; w++)
        {
            var bits = predecessors[w];
            while (bits != 0)
            {
                var bit = TrailingZeroCount(bits);
                bits &= bits - 1;
                var q = Find((w << 6) + bit);
                if (p == q) continue;
                if (Get(_nonMergeable[p], q)) continue;
                SetLogged(_nonMergeable[p], q, 7, p, 0);
                SetLogged(_nonMergeable[q], p, 7, q, 0);
                _propagated++;
                _queue.Enqueue(p);
                _queue.Enqueue(q);
            }
        }
    }

    private bool IsZero(ulong[] bits)
    {
        for (var w = 0; w < _words; w++)
            if (bits[w] != 0) return false;
        return true;
    }

    private static int TrailingZeroCount(ulong value)
    {
#if NET8_0_OR_GREATER
        return System.Numerics.BitOperations.TrailingZeroCount(value);
#else
        var count = 0;
        if ((value & 0xFFFFFFFFUL) == 0) { value >>= 32; count += 32; }
        if ((value & 0xFFFFUL) == 0) { value >>= 16; count += 16; }
        if ((value & 0xFFUL) == 0) { value >>= 8; count += 8; }
        if ((value & 0xFUL) == 0) { value >>= 4; count += 4; }
        if ((value & 0x3UL) == 0) { value >>= 2; count += 2; }
        if ((value & 0x1UL) == 0) { count += 1; }
        return count;
#endif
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
    /// Unites root <paramref name="b"/> into root <paramref name="a"/> (union by rank) and redirects the absorbed
    /// identifier to the survivor in every bit set and successor entry.
    /// </summary>
    private int Unite(int a, int b)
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

        // Successors and predecessors.
        for (var e = 0; e < _eventCount; e++)
        {
            if (_gSucc[a][e] < 0 && _gSucc[b][e] >= 0)
            {
                if (_logging) _log.Add((6, a, e, -1));
                _gSucc[a][e] = _gSucc[b][e];
            }

            var pa = _pred[a][e];
            var pb = _pred[b][e];
            for (var w = 0; w < _words; w++)
            {
                var add = pb[w] & ~pa[w];
                if (add == 0) continue;
                pa[w] |= add;
                if (_logging)
                {
                    var bits = add;
                    while (bits != 0)
                    {
                        var bit = TrailingZeroCount(bits);
                        bits &= bits - 1;
                        _log.Add((8, a, (w << 6) + bit, e));
                    }
                }
            }
        }

        // Non-mergeable entries of the absorbed class are inherited.
        var na = _nonMergeable[a];
        var nb = _nonMergeable[b];
        for (var w = 0; w < _words; w++)
        {
            var add = nb[w] & ~na[w];
            if (add == 0) continue;
            na[w] |= add;
            if (_logging)
            {
                var bits = add;
                while (bits != 0)
                {
                    var bit = TrailingZeroCount(bits);
                    bits &= bits - 1;
                    _log.Add((7, a, (w << 6) + bit, 0));
                }
            }
        }

        _parent[b] = a;
        _alive[b] = false;
        var rankIncreased = _rank[a] == _rank[b];
        if (rankIncreased) _rank[a]++;
        if (_logging) _log.Add((0, a, b, rankIncreased ? 1 : 0));

        // Redirect b -> a everywhere, and keep successors canonical.
        for (var i = 0; i < _n; i++)
        {
            if (!_alive[i]) continue;
            var row = _nonMergeable[i];
            if (Get(row, b)) SetLogged(row, a, 7, i, 0);
            var succ = _gSucc[i];
            for (var e = 0; e < _eventCount; e++)
            {
                var s = succ[e];
                if (s >= 0)
                {
                    s = Find(s);
                    if (s != succ[e])
                    {
                        if (_logging) _log.Add((6, i, e, succ[e]));
                        succ[e] = s;
                    }
                }

                var pred = _pred[i][e];
                if (Get(pred, b)) SetLogged(pred, a, 8, i, e);
            }
        }

        // Incompatibilities inherited from the absorbed class are new for the survivor: schedule
        // their backward propagation to predecessor classes.
        for (var z = 0; z < _n; z++)
        {
            if (!_alive[z] || z == a) continue;
            if (Get(_nonMergeable[a], z))
            {
                _queue.Enqueue(a);
                _queue.Enqueue(z);
            }
        }

        // Successors of the new class may themselves have been united earlier in the same closure.
        for (var e = 0; e < _eventCount; e++)
        {
            var s = _gSucc[a][e];
            if (s >= 0)
            {
                var f = Find(s);
                if (f != s)
                {
                    if (_logging) _log.Add((6, a, e, s));
                    _gSucc[a][e] = f;
                }
            }
        }

        return a;
    }

    /// <summary>
    /// After classes were united, checks the surviving roots touched by the unions against all other classes for
    /// newly created direct conflicts or successor incompatibilities.
    /// </summary>
    private void RefreshAfterMerge(List<int> touched)
    {
        foreach (var t0 in touched)
        {
            var a = Find(t0);
            if (!_alive[a]) continue;
            for (var z = 0; z < _n; z++)
            {
                if (!_alive[z] || z == a) continue;
                if (Get(_nonMergeable[a], z)) continue;

                var conflict = DirectConflict(a, z);
                if (!conflict)
                {
                    for (var e = 0; e < _eventCount; e++)
                    {
                        var sa = _gSucc[a][e];
                        var sz = _gSucc[z][e];
                        if (sa < 0 || sz < 0 || sa == sz) continue;
                        if (Get(_nonMergeable[sa], sz))
                        {
                            conflict = true;
                            break;
                        }
                    }
                }

                if (conflict) MarkNonMergeable(a, z, false);
            }
        }

        Propagate();
    }

    private readonly List<int> _touched = new List<int>();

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

            var kept = Unite(ru, rv);
            _touched.Add(kept);

            // Newly inherited incompatibilities of the united class may make it directly incompatible with others.
            RefreshTouchedClass(kept);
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
    /// Checks the class <paramref name="kept"/> against all other live classes for direct conflicts created by the
    /// union, recording and scheduling them for backward propagation.
    /// </summary>
    private void RefreshTouchedClass(int kept)
    {
        var a = Find(kept);
        for (var z = 0; z < _n; z++)
        {
            if (!_alive[z] || z == a) continue;
            if (Get(_nonMergeable[a], z)) continue;
            if (DirectConflict(a, z)) MarkNonMergeable(a, z, false);
        }

        Propagate();
    }

    /// <summary>
    /// Computes the control cover.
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
            _alive[i] = true;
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
            _pred[i] = new ulong[_eventCount][];
            for (var e = 0; e < _eventCount; e++) _pred[i][e] = new ulong[_words];
        }

        for (var i = 0; i < _n; i++)
        {
            for (var e = 0; e < _eventCount; e++)
            {
                var d = _succ[i][e];
                if (d >= 0) Set(_pred[d][e], i);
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
