using System.Collections.Generic;

namespace UltraDES;

/// <summary>
/// Corrected iterative MAIN and CHECK_MERGE of Liu, Wu, Zhang, Cai and Cai, International Journal of
/// Control 98(2), 481-491 (2025), Algorithm 1, doi:10.1080/00207179.2024.2332518. The consistency
/// relation is that of Su and Wonham (2004), restricted to the localization targets (Cai and Wonham, 2010).
/// </summary>
/// <remarks>
/// <para>
/// Counterexample to lines 11-13, 15-16 and 37: with event a, states 0 (M=1,T=0,a to 3),
/// 1 (M=1,T=1), 2 (M=0,T=1,a to 0), 3 (M=1,T=0) have only one inconsistent pair, (1,2).
/// After (0,1) merges {0,1}, (0,2) enters W. CHECK_MERGE(3,0,W,0) expands x_q via W to {0,1,2}
/// and prematurely puts (3,0),(3,1),(3,2) in ok_list at line 37. CHECK_MERGE(0,2) fails on (1,2),
/// but MAIN line 13 merges the intersection of W and ok_list, joining all four states, including 1 and 2.
/// </para>
/// <para>
/// Deviation 1: rollback union-find represents the full transitive closure of W, not one-hop neighbors.
/// Before splicing two lists, test every cross-pair against R_k. Each such pair also imposes successor
/// obligations for every shared event. An explicit stack of continuations replaces recursion.
/// </para>
/// <para>
/// Deviation 2: commit W only on complete success. On failure undo all splices and blacklist W, the
/// candidate and the failing pair in x_list. This conservative pruning can forgo other valid merges;
/// a rejected pair need not be intrinsically inconsistent. No minimum-size claim is made.
/// </para>
/// <para>
/// Each unordered pair enters W at most once: it remains united or is blacklisted. A cache hit ends
/// the attempt. List splice and undo cost O(1) per union; flat representative updates are charged to
/// cross-pairs and generation tags discard all temporary labels at once. Thus finds are O(1) too.
/// Each pair needs at most one alphabet scan for consistency and one for successors. MAIN takes O(n^2)
/// iterations, giving O(|Sigma| n^2) worst-case time (count an empty alphabet as one) and O(n^2)
/// auxiliary space instead of O(n^4) dynamic lists. Input and quotient transitions are excluded.
/// </para>
/// </remarks>
internal sealed class FastLocalizationAlgorithmEngine
{
    private readonly int[][] _succ;
    private readonly bool[][] _enables, _disables;
    private readonly bool[] _marked, _plantMarked;
    private readonly bool _enforceMarking;
    private readonly ulong[][] _excluded;
    private readonly int[] _head, _tentative, _tail, _next;
    private readonly long[] _generation;
    private long _attempt;
    private readonly List<(int X, int Y)> _waiting = new();
    private readonly Stack<(int Root, int Tail)> _undo = new();
    private readonly Stack<(int Pair, int Event)> _pending = new();

    /// <summary>
    /// Initializes Liu et al.'s singleton partition and empty x_list. Rows of the successor table use
    /// -1 for undefined transitions; enable/disable columns refer only to the chosen targets.
    /// The two marking vectors are the M and T flags in the Su-Wonham consistency predicate.
    /// </summary>
    internal FastLocalizationAlgorithmEngine(int[][] succ, bool[][] enables, bool[][] disables,
        bool[] marked, bool[] plantMarked, bool enforceMarking)
    {
        _succ = succ;
        _enables = enables;
        _disables = disables;
        _marked = marked;
        _plantMarked = plantMarked;
        _enforceMarking = enforceMarking;
        var n = succ.Length;
        _excluded = new ulong[n][];
        _head = new int[n];
        _tentative = new int[n];
        _generation = new long[n];
        _tail = new int[n];
        _next = new int[n];
        for (var i = 0; i < n; i++)
        {
            _head[i] = _tail[i] = i;
            _next[i] = -1;
            _excluded[i] = new ulong[(n + 63) / 64];
        }
    }

    /// <summary>Number of distinct unordered state pairs tested against R_k in Algorithm 1.</summary>
    internal long PairChecks { get; private set; }

    /// <summary>Number of CHECK_MERGE attempts rejected by Liu et al.'s x_list.</summary>
    internal long NonMergeableCacheHits { get; private set; }

    /// <summary>Number of failed Su-Wonham control or marking consistency tests.</summary>
    internal long DirectConflicts { get; private set; }

    private int Find(int x) => _generation[x] == _attempt ? _tentative[x] : _head[x];

    private void Exclude(int x, int y)
    {
        _excluded[x][y >> 6] |= 1UL << (y & 63);
        _excluded[y][x >> 6] |= 1UL << (x & 63);
    }

    private bool Consistent(int x, int y)
    {
        if (_enforceMarking && _plantMarked[x] == _plantMarked[y] && _marked[x] != _marked[y])
            return false;
        for (var t = 0; t < _enables[x].Length; t++)
            if ((_enables[x][t] && _disables[y][t]) || (_enables[y][t] && _disables[x][t]))
                return false;
        return true;
    }

    private bool TryUnite(int a, int b)
    {
        // The surviving root is always the head of its singly linked list.
        for (var x = a; x >= 0; x = _next[x])
        for (var y = b; y >= 0; y = _next[y])
        {
            if ((_excluded[x][y >> 6] & (1UL << (y & 63))) != 0)
            {
                NonMergeableCacheHits++;
                return false;
            }

            PairChecks++;
            if (!Consistent(x, y))
            {
                DirectConflicts++;
                Exclude(x, y);
                return false;
            }

            _pending.Push((_waiting.Count, 0));
            _waiting.Add((x, y));
            // Label the absorbed members during the first row of the cross-product. No find
            // occurs until the entire splice succeeds; failure invalidates these labels.
            if (x == a)
            {
                _generation[y] = _attempt;
                _tentative[y] = a;
            }
        }

        _undo.Push((a, _tail[a]));
        _next[_tail[a]] = b;
        _tail[a] = _tail[b];
        return true;
    }

    private bool CheckMerge(int a, int b)
    {
        if (!TryUnite(a, b)) return false;
        while (_pending.Count > 0)
        {
            var (pair, start) = _pending.Pop();
            var (x, y) = _waiting[pair];
            for (var e = start; e < _succ[x].Length; e++)
            {
                var u = _succ[x][e];
                var v = _succ[y][e];
                if (u < 0 || v < 0) continue;
                var ru = Find(u);
                var rv = Find(v);
                if (ru == rv) continue;
                // One continuation per waiting pair, independent of alphabet size.
                _pending.Push((pair, e + 1));
                if (!TryUnite(ru, rv)) return false;
                break;
            }
        }
        return true;
    }

    /// <summary>
    /// Runs Liu et al.'s MAIN in the supplied greedy order, returning a compact class identifier per
    /// original state and the number of cells. The engine is intended for one control-cover computation.
    /// </summary>
    internal int[] Compute(int[] order, out int classCount)
    {
        for (var i = 0; i < order.Length; i++)
        for (var j = i + 1; j < order.Length; j++)
        {
            var a = _head[order[i]];
            var b = _head[order[j]];
            if (a == b) continue;
            _attempt++;
            if (CheckMerge(a, b))
            {
                foreach (var (_, y) in _waiting) _head[y] = Find(y);
                _undo.Clear();
            }
            else
            {
                while (_undo.Count > 0)
                {
                    var (root, tail) = _undo.Pop();
                    _tail[root] = tail;
                    _next[tail] = -1;
                }
                Exclude(a, b);
                Exclude(order[i], order[j]);
                foreach (var (x, y) in _waiting) Exclude(x, y);
                _pending.Clear();
            }
            _waiting.Clear();
        }

        classCount = 0;
        var ids = new int[order.Length];
        var result = new int[order.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var root = _head[i];
            if (ids[root] == 0) ids[root] = ++classCount;
            result[i] = ids[root] - 1;
        }
        return result;
    }
}
