using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace UltraDES.Symbolic;

/// <summary>
/// A self-contained, dependency-free manager of reduced ordered binary decision diagrams (ROBDDs)
/// with BuDDy-style integer node handles.
/// </summary>
/// <remarks>
/// <para>
/// <b>Representation.</b> Every BDD node is identified by an <see cref="int"/> handle. The handles
/// <see cref="False"/> (0) and <see cref="True"/> (1) are the terminal nodes. Variables are numbered
/// <c>0 .. VariableCount - 1</c> and the variable index is also its level in the fixed variable order:
/// variable 0 is closest to the root. There is no dynamic variable reordering. Terminals are reported at level
/// <see cref="VariableCount"/>. Nodes are stored in a struct-of-arrays node table with a hashed unique table, so
/// two handles are equal if and only if they denote the same Boolean function (canonicity).
/// </para>
/// <para>
/// <b>Reference counting and garbage collection contract.</b> Garbage collection can only run (a) when a new node
/// must be allocated and the node table is full, or (b) when <see cref="CollectGarbage"/> is called explicitly.
/// The roots of the mark phase are: every node whose external reference count is positive (see
/// <see cref="AddRef"/> / <see cref="DelRef"/>), the operands of every public operation currently executing, and
/// every intermediate result currently held on the recursion stack of the running operation (these are kept on an
/// internal protection stack). All nodes reachable from these roots survive a collection; every other node may be
/// freed and its handle reused later.
/// </para>
/// <para>
/// A node returned by an operation is <b>not</b> referenced. It stays valid until the next operation that may
/// allocate nodes (or the next explicit collection). A caller that keeps a node across later operations must call
/// <see cref="AddRef"/> on it, and <see cref="DelRef"/> when it no longer needs it. Passing a handle of a node that
/// has been freed is detected when the slot is still free (an <see cref="ArgumentOutOfRangeException"/> is thrown),
/// but cannot be detected once the slot has been reused by a different node.
/// </para>
/// <para>
/// After every collection all operation caches are cleared, so no cache entry can ever refer to a freed or reused
/// node. If, after a collection, fewer than 20% of the slots of the node table are free, the table capacity is
/// doubled and the unique table is rehashed.
/// </para>
/// <para>
/// <b>Metrics.</b> <see cref="OperationCount"/> counts recursive expansion steps (non-terminal cases that missed
/// the computed table) of all recursive operations; this is the "BDD operation count" metric of Thuijsman,
/// Hendriks and Reniers (2024), Discrete Event Dynamic Systems 34:689-732, Section 3.2. <see cref="PeakUsedNodes"/>
/// approximates (or, with <see cref="ExactPeakTracking"/>, computes exactly) the "peak used BDD nodes" metric of the
/// same paper, Section 3.1.
/// </para>
/// <para>
/// <b>Thread safety.</b> This class is not thread safe. A manager and all its nodes must be used by a single
/// thread at a time.
/// </para>
/// </remarks>
public sealed class BddManager
{
    /// <summary>Handle of the constant-false terminal node.</summary>
    public const int False = 0;

    /// <summary>Handle of the constant-true terminal node.</summary>
    public const int True = 1;

    // Operation tags used as keys of the computed tables (0 is reserved for "empty entry").
    private const int OpAnd = 1;
    private const int OpOr = 2;
    private const int OpXor = 3;
    private const int OpEquiv = 4;
    private const int OpDiff = 5;
    private const int OpImplies = 6;
    private const int OpNot = 7;
    private const int OpIte = 8;
    private const int OpExists = 9;
    private const int OpForAll = 10;
    private const int OpAndExists = 11;
    private const int OpRename = 12;
    private const int OpRestrict = 13;

    private const int MinCapacity = 4;
    private const int MaxCapacity = 1 << 30;
    private const int MaxCacheSizeLimit = 1 << 26;
    private const int FreeLevel = -1;

    private readonly int _variableCount;
    private readonly int _maxCacheSize;

    // Node table (struct of arrays). Slots 0 and 1 are the terminals. A slot with level == FreeLevel is free.
    private int[] _level;
    private int[] _low;
    private int[] _high;
    private int[] _refCount;
    private int[] _next; // hash chain for live nodes, free list for free slots; 0 terminates both lists
    private bool[] _mark;
    private int _capacity;

    // Unique table bucket heads (0 = empty chain; terminals are never stored in chains).
    private int[] _buckets;
    private int _bucketMask;

    // Free list (0 = empty).
    private int _freeHead;
    private int _freeCount;

    // Protection stack: operands of running public operations and live intermediate results.
    private int[] _protect;
    private int _protectTop;

    // Scratch buffers for traversals.
    private int[] _markStack;
    private int[] _visit;
    private int _visitCount;

    // Computed tables.
    private readonly OperationCache _applyCache;
    private readonly OperationCache _iteCache;
    private readonly OperationCache _quantCache;
    private readonly OperationCache _andExistsCache;
    private readonly OperationCache _miscCache;

    private readonly List<Renaming> _renamings = new List<Renaming>();

    // Statistics.
    private long _operationCount;
    private int _peakAllocatedNodes;
    private int _peakUsedNodes;
    private int _garbageCollections;

    /// <summary>
    /// Creates a new BDD manager with fixed-size operation caches.
    /// </summary>
    /// <param name="variableCount">Number of Boolean variables (levels); must be non-negative.</param>
    /// <param name="initialNodeCapacity">
    /// Initial number of slots of the node table (including the two terminal slots); must be positive. Values below 4
    /// are raised to 4. The table grows automatically when needed.
    /// </param>
    /// <param name="cacheSize">
    /// Fixed number of entries of each operation cache (computed table); must be positive. It is rounded up to a power of two.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="variableCount"/> is negative, or <paramref name="initialNodeCapacity"/> or
    /// <paramref name="cacheSize"/> is not positive.
    /// </exception>
    public BddManager(int variableCount, int initialNodeCapacity = 1 << 16, int cacheSize = 1 << 16)
    {
        if (variableCount < 0 || variableCount >= int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(variableCount), variableCount, "The number of variables must be non-negative.");
        if (initialNodeCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialNodeCapacity), initialNodeCapacity, "The initial node capacity must be positive.");
        if (cacheSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(cacheSize), cacheSize, "The cache size must be positive.");

        var fixedCache = RoundUpToPowerOfTwo(cacheSize, MaxCacheSizeLimit);
        _variableCount = variableCount;
        _maxCacheSize = fixedCache;
        Initialize(variableCount, initialNodeCapacity, fixedCache, out _applyCache, out _iteCache, out _quantCache, out _andExistsCache, out _miscCache);
    }

    /// <summary>
    /// Creates a new BDD manager with adaptive operation caches that start at <paramref name="initialCacheSize"/>
    /// and double whenever the node table grows, up to <paramref name="maxCacheSize"/>.
    /// </summary>
    /// <param name="variableCount">Number of Boolean variables (levels); must be non-negative.</param>
    /// <param name="initialNodeCapacity">
    /// Initial number of slots of the node table (including the two terminal slots); must be positive. Values below 4
    /// are raised to 4. The table grows automatically when needed.
    /// </param>
    /// <param name="initialCacheSize">
    /// Initial number of entries of each operation cache (computed table); must be positive. It is rounded up to a power of two.
    /// </param>
    /// <param name="maxCacheSize">
    /// Maximum number of entries of each operation cache; must be positive. It is rounded up to a power of two. If
    /// less than or equal to <paramref name="initialCacheSize"/>, the caches remain fixed at the initial size.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="variableCount"/> is negative, or <paramref name="initialNodeCapacity"/>,
    /// <paramref name="initialCacheSize"/>, or <paramref name="maxCacheSize"/> is not positive.
    /// </exception>
    public BddManager(int variableCount, int initialNodeCapacity, int initialCacheSize, int maxCacheSize)
    {
        if (variableCount < 0 || variableCount >= int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(variableCount), variableCount, "The number of variables must be non-negative.");
        if (initialNodeCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialNodeCapacity), initialNodeCapacity, "The initial node capacity must be positive.");
        if (initialCacheSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialCacheSize), initialCacheSize, "The initial cache size must be positive.");
        if (maxCacheSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCacheSize), maxCacheSize, "The maximum cache size must be positive.");

        var initialCache = RoundUpToPowerOfTwo(initialCacheSize, MaxCacheSizeLimit);
        var maxCache = RoundUpToPowerOfTwo(maxCacheSize, MaxCacheSizeLimit);
        if (maxCache < initialCache) maxCache = initialCache;

        _variableCount = variableCount;
        _maxCacheSize = maxCache;
        Initialize(variableCount, initialNodeCapacity, initialCache, out _applyCache, out _iteCache, out _quantCache, out _andExistsCache, out _miscCache);
    }

    private void Initialize(
        int variableCount,
        int initialNodeCapacity,
        int initialCache,
        out OperationCache applyCache,
        out OperationCache iteCache,
        out OperationCache quantCache,
        out OperationCache andExistsCache,
        out OperationCache miscCache)
    {
        _capacity = Math.Min(Math.Max(initialNodeCapacity, MinCapacity), MaxCapacity);

        _level = new int[_capacity];
        _low = new int[_capacity];
        _high = new int[_capacity];
        _refCount = new int[_capacity];
        _next = new int[_capacity];
        _mark = new bool[_capacity];

        _level[False] = variableCount;
        _level[True] = variableCount;
        _low[False] = False;
        _high[False] = False;
        _low[True] = True;
        _high[True] = True;

        _freeHead = 0;
        _freeCount = 0;
        for (var n = _capacity - 1; n >= 2; n--)
        {
            _level[n] = FreeLevel;
            _next[n] = _freeHead;
            _freeHead = n;
            _freeCount++;
        }

        var bucketCount = RoundUpToPowerOfTwo(_capacity, MaxCapacity);
        _buckets = new int[bucketCount];
        _bucketMask = bucketCount - 1;

        _protect = new int[64];
        _markStack = new int[256];
        _visit = new int[256];

        applyCache = new OperationCache(initialCache);
        iteCache = new OperationCache(initialCache);
        quantCache = new OperationCache(initialCache);
        andExistsCache = new OperationCache(initialCache);
        miscCache = new OperationCache(initialCache);
    }

    #region Properties and statistics

    /// <summary>Gets the number of Boolean variables managed by this instance.</summary>
    public int VariableCount => _variableCount;

    /// <summary>
    /// Gets the number of recursive expansion steps (non-terminal cases that missed the computed table) performed by
    /// all recursive operations since construction or the last <see cref="ResetStatistics"/>.
    /// </summary>
    /// <remarks>
    /// This is the "BDD operation count" metric of Thuijsman, Hendriks and Reniers (2024), DEDS 34:689-732,
    /// Section 3.2.
    /// </remarks>
    public long OperationCount => _operationCount;

    /// <summary>Gets the number of currently allocated non-terminal nodes, whether still reachable or dead.</summary>
    public int AllocatedNodes => _capacity - 2 - _freeCount;

    /// <summary>
    /// Gets the maximum value of <see cref="AllocatedNodes"/> observed since construction or the last
    /// <see cref="ResetStatistics"/>.
    /// </summary>
    public int PeakAllocatedNodes => _peakAllocatedNodes;

    /// <summary>
    /// Gets the maximum number of used nodes observed, where the used nodes are the non-terminal nodes reachable from
    /// externally referenced nodes (reference count greater than zero; the internal protection stack is not considered).
    /// </summary>
    /// <remarks>
    /// The value is updated at every garbage collection and at every call of <see cref="CountUsedNodes"/>. When
    /// <see cref="ExactPeakTracking"/> is enabled it is additionally updated right before every <see cref="DelRef"/>
    /// that makes a reference count drop to zero, which yields the exact metric of Thuijsman, Hendriks and Reniers
    /// (2024), Section 3.1.
    /// </remarks>
    public int PeakUsedNodes => _peakUsedNodes;

    /// <summary>
    /// Gets or sets a value indicating whether the used nodes are counted right before every <see cref="DelRef"/>
    /// that makes a reference count drop to zero, so that <see cref="PeakUsedNodes"/> is exact. Each such count
    /// costs time proportional to the size of the node table, so this is disabled by default.
    /// </summary>
    public bool ExactPeakTracking { get; set; }

    /// <summary>
    /// Gets the number of garbage collections performed since construction or the last <see cref="ResetStatistics"/>.
    /// </summary>
    public int GarbageCollections => _garbageCollections;

    /// <summary>Gets the current number of slots of the node table, including the two terminal slots.</summary>
    public int Capacity => _capacity;

    /// <summary>Gets the current number of entries of each operation cache.</summary>
    public int CacheSize => _applyCache.Size;

    /// <summary>Gets the maximum number of entries to which each operation cache may grow.</summary>
    public int MaxCacheSize => _maxCacheSize;

    /// <summary>
    /// Resets the statistics: <see cref="OperationCount"/> and <see cref="GarbageCollections"/> become zero,
    /// <see cref="PeakAllocatedNodes"/> becomes the current <see cref="AllocatedNodes"/>, and
    /// <see cref="PeakUsedNodes"/> becomes zero.
    /// </summary>
    public void ResetStatistics()
    {
        _operationCount = 0;
        _garbageCollections = 0;
        _peakAllocatedNodes = AllocatedNodes;
        _peakUsedNodes = 0;
    }

    /// <summary>
    /// Counts the used nodes, i.e. the distinct non-terminal nodes reachable from the nodes whose external reference
    /// count is positive, and updates <see cref="PeakUsedNodes"/>.
    /// </summary>
    /// <returns>The number of used nodes.</returns>
    public int CountUsedNodes()
    {
        var used = MarkExternalRoots();
        Array.Clear(_mark, 0, _capacity);
        if (used > _peakUsedNodes) _peakUsedNodes = used;
        return used;
    }

    #endregion

    #region Reference counting and garbage collection

    /// <summary>
    /// Increments the external reference count of a node, protecting it (and all nodes reachable from it) from garbage
    /// collection. Terminals are always alive; calling this method on them has no effect.
    /// </summary>
    /// <param name="f">The node.</param>
    /// <returns><paramref name="f"/>, for convenience.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    public int AddRef(int f)
    {
        ValidateNode(f, nameof(f));
        if (f >= 2) _refCount[f]++;
        return f;
    }

    /// <summary>
    /// Decrements the external reference count of a node. Terminals are always alive; calling this method on them has
    /// no effect.
    /// </summary>
    /// <param name="f">The node.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    /// <exception cref="InvalidOperationException">The reference count of <paramref name="f"/> is already zero.</exception>
    public void DelRef(int f)
    {
        ValidateNode(f, nameof(f));
        if (f < 2) return;
        var count = _refCount[f];
        if (count <= 0)
            throw new InvalidOperationException($"The reference count of node {f} is already zero.");
        if (count == 1 && ExactPeakTracking) CountUsedNodes();
        _refCount[f] = count - 1;
    }

    /// <summary>
    /// Runs a garbage collection immediately: frees every node that is not reachable from a referenced node (or from
    /// the operands and intermediate results of a running operation), clears all operation caches and, if fewer than
    /// 20% of the slots are free afterwards, doubles the node table.
    /// </summary>
    public void CollectGarbage() => CollectGarbageInternal();

    private void CollectGarbageInternal()
    {
        var cap = _capacity;

        // Mark from external roots first: this is the "used nodes" count.
        var used = MarkExternalRoots();
        if (used > _peakUsedNodes) _peakUsedNodes = used;

        // Then mark from the protection stack (operands and intermediate results of running operations).
        for (var i = 0; i < _protectTop; i++) MarkFrom(_protect[i], false);

        // Sweep: rebuild hash chains and the free list.
        Array.Clear(_buckets, 0, _buckets.Length);
        _freeHead = 0;
        _freeCount = 0;
        for (var n = cap - 1; n >= 2; n--)
        {
            if (_mark[n])
            {
                _mark[n] = false;
                var b = BucketOf(_level[n], _low[n], _high[n]);
                _next[n] = _buckets[b];
                _buckets[b] = n;
            }
            else
            {
                _level[n] = FreeLevel;
                _low[n] = 0;
                _high[n] = 0;
                _refCount[n] = 0;
                _next[n] = _freeHead;
                _freeHead = n;
                _freeCount++;
            }
        }

        _garbageCollections++;
        ClearCaches();

        if ((long)_freeCount * 5 < cap) Grow();
    }

    private int MarkExternalRoots()
    {
        var used = 0;
        var cap = _capacity;
        for (var n = 2; n < cap; n++)
            if (_refCount[n] > 0 && !_mark[n]) used += MarkFrom(n, false);
        return used;
    }

    private void Grow()
    {
        var oldCap = _capacity;
        if (oldCap >= MaxCapacity)
        {
            if (_freeCount == 0) throw new OutOfMemoryException("The BDD node table is full and cannot grow any further.");
            return;
        }

        var newCap = (int)Math.Min((long)oldCap * 2, MaxCapacity);
        Array.Resize(ref _level, newCap);
        Array.Resize(ref _low, newCap);
        Array.Resize(ref _high, newCap);
        Array.Resize(ref _refCount, newCap);
        Array.Resize(ref _next, newCap);
        Array.Resize(ref _mark, newCap);

        for (var n = newCap - 1; n >= oldCap; n--)
        {
            _level[n] = FreeLevel;
            _next[n] = _freeHead;
            _freeHead = n;
            _freeCount++;
        }

        _capacity = newCap;

        var bucketCount = RoundUpToPowerOfTwo(newCap, MaxCapacity);
        if (bucketCount != _buckets.Length)
        {
            _buckets = new int[bucketCount];
            _bucketMask = bucketCount - 1;
            for (var n = 2; n < oldCap; n++)
            {
                if (_level[n] < 0) continue;
                var b = BucketOf(_level[n], _low[n], _high[n]);
                _next[n] = _buckets[b];
                _buckets[b] = n;
            }
        }

        var cacheTarget = Math.Min(_maxCacheSize, newCap);
        GrowCacheIfBelow(_applyCache, cacheTarget);
        GrowCacheIfBelow(_iteCache, cacheTarget);
        GrowCacheIfBelow(_quantCache, cacheTarget);
        GrowCacheIfBelow(_andExistsCache, cacheTarget);
        GrowCacheIfBelow(_miscCache, cacheTarget);
    }

    private static void GrowCacheIfBelow(OperationCache cache, int target)
    {
        if (cache.Size < target)
            cache.Resize(cache.Size << 1);
    }

    private void ClearCaches()
    {
        _applyCache.Clear();
        _iteCache.Clear();
        _quantCache.Clear();
        _andExistsCache.Clear();
        _miscCache.Clear();
    }

    /// <summary>
    /// Marks all unmarked nodes reachable from <paramref name="root"/> and returns how many were newly marked.
    /// If <paramref name="record"/> is true the newly marked nodes are appended to the visit buffer.
    /// </summary>
    private int MarkFrom(int root, bool record)
    {
        if (root < 2 || _mark[root]) return 0;
        var marked = 1;
        _mark[root] = true;
        if (record) AppendVisit(root);
        var sp = 0;
        _markStack[sp++] = root;
        while (sp > 0)
        {
            var n = _markStack[--sp];
            var c = _low[n];
            if (c >= 2 && !_mark[c])
            {
                _mark[c] = true;
                marked++;
                if (record) AppendVisit(c);
                if (sp == _markStack.Length) Array.Resize(ref _markStack, sp * 2);
                _markStack[sp++] = c;
            }

            c = _high[n];
            if (c >= 2 && !_mark[c])
            {
                _mark[c] = true;
                marked++;
                if (record) AppendVisit(c);
                if (sp == _markStack.Length) Array.Resize(ref _markStack, sp * 2);
                _markStack[sp++] = c;
            }
        }

        return marked;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AppendVisit(int n)
    {
        if (_visitCount == _visit.Length) Array.Resize(ref _visit, _visitCount * 2);
        _visit[_visitCount++] = n;
    }

    private void UnmarkVisited()
    {
        for (var i = 0; i < _visitCount; i++) _mark[_visit[i]] = false;
        _visitCount = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Push(int n)
    {
        if (_protectTop == _protect.Length) Array.Resize(ref _protect, _protectTop * 2);
        _protect[_protectTop++] = n;
    }

    #endregion

    #region Unique table

    /// <summary>
    /// Returns the unique node (level, low, high), creating it if necessary. Returns <paramref name="low"/> when
    /// <paramref name="low"/> == <paramref name="high"/>. May trigger a garbage collection, during which
    /// <paramref name="low"/> and <paramref name="high"/> are protected.
    /// </summary>
    private int MakeNode(int level, int low, int high)
    {
        if (low == high) return low;

        var b = BucketOf(level, low, high);
        for (var n = _buckets[b]; n != 0; n = _next[n])
            if (_level[n] == level && _low[n] == low && _high[n] == high)
                return n;

        if (_freeHead == 0)
        {
            Push(low);
            Push(high);
            CollectGarbageInternal();
            _protectTop -= 2;
            b = BucketOf(level, low, high);
        }

        var r = _freeHead;
        _freeHead = _next[r];
        _freeCount--;

        _level[r] = level;
        _low[r] = low;
        _high[r] = high;
        _refCount[r] = 0;
        _next[r] = _buckets[b];
        _buckets[b] = r;

        var allocated = _capacity - 2 - _freeCount;
        if (allocated > _peakAllocatedNodes) _peakAllocatedNodes = allocated;
        return r;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int BucketOf(int level, int low, int high) => (int)(HashTriple(level, low, high) & (uint)_bucketMask);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Mix(uint h)
    {
        unchecked
        {
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashTriple(int a, int b, int c)
    {
        unchecked
        {
            var h = (uint)a * 0x9E3779B1u;
            h ^= (uint)b * 0x85EBCA77u;
            h = (h << 13) | (h >> 19);
            h ^= (uint)c * 0xC2B2AE3Du;
            return Mix(h);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashQuad(int op, int a, int b, int c)
    {
        unchecked
        {
            var h = HashTriple(a, b, c);
            return Mix(h ^ ((uint)op * 0x27D4EB2Fu));
        }
    }

    private static int RoundUpToPowerOfTwo(int value, int max)
    {
        var p = 1;
        while (p < value && p < max) p <<= 1;
        return p;
    }

    #endregion

    #region Validation

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ValidateNode(int node, string paramName)
    {
        if ((uint)node >= (uint)_capacity || _level[node] < 0) ThrowInvalidNode(node, paramName);
    }

    private static void ThrowInvalidNode(int node, string paramName) =>
        throw new ArgumentOutOfRangeException(paramName, node, "The value is not the handle of a live BDD node of this manager.");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ValidateVariable(int v, string paramName)
    {
        if ((uint)v >= (uint)_variableCount)
            throw new ArgumentOutOfRangeException(paramName, v, $"The variable index must be in the range [0, {_variableCount}).");
    }

    private void ValidateCube(int cube, string paramName)
    {
        ValidateNode(cube, paramName);
        var n = cube;
        while (n >= 2)
        {
            if (_low[n] != False)
                throw new ArgumentException("The node is not a conjunction of positive literals (a cube).", paramName);
            n = _high[n];
        }

        if (n != True)
            throw new ArgumentException("The node is not a conjunction of positive literals (a cube).", paramName);
    }

    #endregion

    #region Literals and Boolean operations

    /// <summary>Returns the BDD of the positive literal of variable <paramref name="v"/>.</summary>
    /// <param name="v">The variable index.</param>
    /// <returns>The node representing the function <c>x_v</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="v"/> is not a valid variable index.</exception>
    public int Var(int v)
    {
        ValidateVariable(v, nameof(v));
        return MakeNode(v, False, True);
    }

    /// <summary>Returns the BDD of the negative literal of variable <paramref name="v"/>.</summary>
    /// <param name="v">The variable index.</param>
    /// <returns>The node representing the function <c>not x_v</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="v"/> is not a valid variable index.</exception>
    public int NotVar(int v)
    {
        ValidateVariable(v, nameof(v));
        return MakeNode(v, True, False);
    }

    /// <summary>Computes the negation of a function.</summary>
    /// <param name="f">The operand.</param>
    /// <returns>The node representing <c>not f</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    public int Not(int f)
    {
        ValidateNode(f, nameof(f));
        var top = _protectTop;
        Push(f);
        try
        {
            return NotRec(f);
        }
        finally
        {
            _protectTop = top;
        }
    }

    /// <summary>Computes the conjunction of two functions.</summary>
    /// <param name="f">The first operand.</param>
    /// <param name="g">The second operand.</param>
    /// <returns>The node representing <c>f and g</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int And(int f, int g) => Apply(OpAnd, f, g);

    /// <summary>Computes the disjunction of two functions.</summary>
    /// <param name="f">The first operand.</param>
    /// <param name="g">The second operand.</param>
    /// <returns>The node representing <c>f or g</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int Or(int f, int g) => Apply(OpOr, f, g);

    /// <summary>Computes the exclusive disjunction of two functions.</summary>
    /// <param name="f">The first operand.</param>
    /// <param name="g">The second operand.</param>
    /// <returns>The node representing <c>f xor g</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int Xor(int f, int g) => Apply(OpXor, f, g);

    /// <summary>Computes the implication of two functions.</summary>
    /// <param name="f">The antecedent.</param>
    /// <param name="g">The consequent.</param>
    /// <returns>The node representing <c>f implies g</c>, i.e. <c>(not f) or g</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int Implies(int f, int g) => Apply(OpImplies, f, g);

    /// <summary>Computes the equivalence (exclusive nor) of two functions.</summary>
    /// <param name="f">The first operand.</param>
    /// <param name="g">The second operand.</param>
    /// <returns>The node representing <c>f iff g</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int Equiv(int f, int g) => Apply(OpEquiv, f, g);

    /// <summary>Computes the difference of two functions.</summary>
    /// <param name="f">The first operand.</param>
    /// <param name="g">The second operand.</param>
    /// <returns>The node representing <c>f and not g</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int Diff(int f, int g) => Apply(OpDiff, f, g);

    /// <summary>Computes the if-then-else of three functions.</summary>
    /// <param name="f">The condition.</param>
    /// <param name="g">The function selected where <paramref name="f"/> is true.</param>
    /// <param name="h">The function selected where <paramref name="f"/> is false.</param>
    /// <returns>The node representing <c>(f and g) or (not f and h)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    public int Ite(int f, int g, int h)
    {
        ValidateNode(f, nameof(f));
        ValidateNode(g, nameof(g));
        ValidateNode(h, nameof(h));
        var top = _protectTop;
        Push(f);
        Push(g);
        Push(h);
        try
        {
            return IteRec(f, g, h);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int Apply(int op, int f, int g)
    {
        ValidateNode(f, nameof(f));
        ValidateNode(g, nameof(g));
        var top = _protectTop;
        Push(f);
        Push(g);
        try
        {
            return ApplyRec(op, f, g);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int NotRec(int f)
    {
        if (f < 2) return f ^ 1;
        if (_applyCache.TryGet(OpNot, f, 0, 0, out var r)) return r;
        _operationCount++;

        var low = NotRec(_low[f]);
        Push(low);
        var high = NotRec(_high[f]);
        r = MakeNode(_level[f], low, high);
        _protectTop--;

        _applyCache.Put(OpNot, f, 0, 0, r);
        return r;
    }

    private int ApplyRec(int op, int f, int g)
    {
        switch (op)
        {
            case OpAnd:
                if (f == g) return f;
                if (f == False || g == False) return False;
                if (f == True) return g;
                if (g == True) return f;
                if (f > g) (f, g) = (g, f);
                break;
            case OpOr:
                if (f == g) return f;
                if (f == True || g == True) return True;
                if (f == False) return g;
                if (g == False) return f;
                if (f > g) (f, g) = (g, f);
                break;
            case OpXor:
                if (f == g) return False;
                if (f == False) return g;
                if (g == False) return f;
                if (f == True) return NotRec(g);
                if (g == True) return NotRec(f);
                if (f > g) (f, g) = (g, f);
                break;
            case OpEquiv:
                if (f == g) return True;
                if (f == True) return g;
                if (g == True) return f;
                if (f == False) return NotRec(g);
                if (g == False) return NotRec(f);
                if (f > g) (f, g) = (g, f);
                break;
            case OpDiff:
                if (f == g || f == False || g == True) return False;
                if (g == False) return f;
                if (f == True) return NotRec(g);
                break;
            case OpImplies:
                if (f == g || f == False || g == True) return True;
                if (f == True) return g;
                if (g == False) return NotRec(f);
                break;
        }

        if (_applyCache.TryGet(op, f, g, 0, out var r)) return r;
        _operationCount++;

        var lf = _level[f];
        var lg = _level[g];
        int level, f0, f1, g0, g1;
        if (lf == lg)
        {
            level = lf;
            f0 = _low[f];
            f1 = _high[f];
            g0 = _low[g];
            g1 = _high[g];
        }
        else if (lf < lg)
        {
            level = lf;
            f0 = _low[f];
            f1 = _high[f];
            g0 = g1 = g;
        }
        else
        {
            level = lg;
            f0 = f1 = f;
            g0 = _low[g];
            g1 = _high[g];
        }

        var low = ApplyRec(op, f0, g0);
        Push(low);
        var high = ApplyRec(op, f1, g1);
        r = MakeNode(level, low, high);
        _protectTop--;

        _applyCache.Put(op, f, g, 0, r);
        return r;
    }

    private int IteRec(int f, int g, int h)
    {
        if (f == True) return g;
        if (f == False) return h;
        if (g == h) return g;
        if (f == g) g = True;
        else if (f == h) h = False;

        if (g == True)
            return h == False ? f : ApplyRec(OpOr, f, h);
        if (g == False)
            return h == True ? NotRec(f) : ApplyRec(OpDiff, h, f);
        if (h == False) return ApplyRec(OpAnd, f, g);
        if (h == True) return ApplyRec(OpImplies, f, g);

        if (_iteCache.TryGet(OpIte, f, g, h, out var r)) return r;
        _operationCount++;

        var lf = _level[f];
        var lg = _level[g];
        var lh = _level[h];
        var level = lf < lg ? lf : lg;
        if (lh < level) level = lh;

        int f0, f1, g0, g1, h0, h1;
        if (lf == level) { f0 = _low[f]; f1 = _high[f]; } else { f0 = f1 = f; }
        if (lg == level) { g0 = _low[g]; g1 = _high[g]; } else { g0 = g1 = g; }
        if (lh == level) { h0 = _low[h]; h1 = _high[h]; } else { h0 = h1 = h; }

        var low = IteRec(f0, g0, h0);
        Push(low);
        var high = IteRec(f1, g1, h1);
        r = MakeNode(level, low, high);
        _protectTop--;

        _iteCache.Put(OpIte, f, g, h, r);
        return r;
    }

    #endregion

    #region Cubes and quantification

    /// <summary>Builds the conjunction of the positive literals of the given variables.</summary>
    /// <param name="variables">The variables; duplicates are ignored. An empty sequence yields <see cref="True"/>.</param>
    /// <returns>The cube node.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="variables"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A variable index is out of range.</exception>
    public int Cube(IEnumerable<int> variables)
    {
        if (variables == null) throw new ArgumentNullException(nameof(variables));
        var present = new bool[_variableCount];
        foreach (var v in variables)
        {
            ValidateVariable(v, nameof(variables));
            present[v] = true;
        }

        return CubeFromFlags(present);
    }

    private int CubeFromFlags(bool[] present)
    {
        var r = True;
        for (var v = _variableCount - 1; v >= 0; v--)
            if (present[v]) r = MakeNode(v, False, r);
        return r;
    }

    /// <summary>Existentially quantifies the variables of a cube.</summary>
    /// <param name="f">The function.</param>
    /// <param name="cube">A conjunction of positive literals (see <see cref="Cube"/>) naming the variables to quantify.</param>
    /// <returns>The node representing <c>exists cube . f</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    /// <exception cref="ArgumentException"><paramref name="cube"/> is not a cube of positive literals.</exception>
    public int Exists(int f, int cube) => Quantify(OpExists, f, cube);

    /// <summary>Universally quantifies the variables of a cube.</summary>
    /// <param name="f">The function.</param>
    /// <param name="cube">A conjunction of positive literals (see <see cref="Cube"/>) naming the variables to quantify.</param>
    /// <returns>The node representing <c>forall cube . f</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    /// <exception cref="ArgumentException"><paramref name="cube"/> is not a cube of positive literals.</exception>
    public int ForAll(int f, int cube) => Quantify(OpForAll, f, cube);

    /// <summary>
    /// Computes the relational product <c>exists cube . (f and g)</c> in a single recursive pass, without building
    /// the intermediate conjunction.
    /// </summary>
    /// <param name="f">The first operand of the conjunction.</param>
    /// <param name="g">The second operand of the conjunction.</param>
    /// <param name="cube">A conjunction of positive literals naming the variables to quantify.</param>
    /// <returns>The node representing <c>exists cube . (f and g)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An operand is not a valid node handle.</exception>
    /// <exception cref="ArgumentException"><paramref name="cube"/> is not a cube of positive literals.</exception>
    public int AndExists(int f, int g, int cube)
    {
        ValidateNode(f, nameof(f));
        ValidateNode(g, nameof(g));
        ValidateCube(cube, nameof(cube));
        var top = _protectTop;
        Push(f);
        Push(g);
        Push(cube);
        try
        {
            return AndExistsRec(f, g, cube);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int Quantify(int op, int f, int cube)
    {
        ValidateNode(f, nameof(f));
        ValidateCube(cube, nameof(cube));
        var top = _protectTop;
        Push(f);
        Push(cube);
        try
        {
            return QuantRec(op, f, cube);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int QuantRec(int op, int f, int cube)
    {
        if (f < 2) return f;
        var lf = _level[f];
        while (_level[cube] < lf) cube = _high[cube];
        if (cube == True) return f;

        if (_quantCache.TryGet(op, f, cube, 0, out var r)) return r;
        _operationCount++;

        var f0 = _low[f];
        var f1 = _high[f];
        if (_level[cube] == lf)
        {
            var rest = _high[cube];
            var low = QuantRec(op, f0, rest);
            var absorbing = op == OpExists ? True : False;
            if (low == absorbing)
            {
                r = absorbing;
            }
            else
            {
                Push(low);
                var high = QuantRec(op, f1, rest);
                Push(high);
                r = ApplyRec(op == OpExists ? OpOr : OpAnd, low, high);
                _protectTop -= 2;
            }
        }
        else
        {
            var low = QuantRec(op, f0, cube);
            Push(low);
            var high = QuantRec(op, f1, cube);
            r = MakeNode(lf, low, high);
            _protectTop--;
        }

        _quantCache.Put(op, f, cube, 0, r);
        return r;
    }

    private int AndExistsRec(int f, int g, int cube)
    {
        if (f == False || g == False) return False;
        if (f == True) return g == True ? True : QuantRec(OpExists, g, cube);
        if (g == True || f == g) return QuantRec(OpExists, f, cube);
        if (f > g) (f, g) = (g, f);

        var lf = _level[f];
        var lg = _level[g];
        var level = lf < lg ? lf : lg;
        while (_level[cube] < level) cube = _high[cube];
        if (cube == True) return ApplyRec(OpAnd, f, g);

        if (_andExistsCache.TryGet(OpAndExists, f, g, cube, out var r)) return r;
        _operationCount++;

        int f0, f1, g0, g1;
        if (lf == level) { f0 = _low[f]; f1 = _high[f]; } else { f0 = f1 = f; }
        if (lg == level) { g0 = _low[g]; g1 = _high[g]; } else { g0 = g1 = g; }

        if (_level[cube] == level)
        {
            var rest = _high[cube];
            var low = AndExistsRec(f0, g0, rest);
            if (low == True)
            {
                r = True;
            }
            else
            {
                Push(low);
                var high = AndExistsRec(f1, g1, rest);
                Push(high);
                r = ApplyRec(OpOr, low, high);
                _protectTop -= 2;
            }
        }
        else
        {
            var low = AndExistsRec(f0, g0, cube);
            Push(low);
            var high = AndExistsRec(f1, g1, cube);
            r = MakeNode(level, low, high);
            _protectTop--;
        }

        _andExistsCache.Put(OpAndExists, f, g, cube, r);
        return r;
    }

    #endregion

    #region Renaming and restriction

    /// <summary>
    /// Registers a variable renaming (simultaneous substitution of variables by variables) and returns its id, to be
    /// used with <see cref="Rename"/>.
    /// </summary>
    /// <param name="map">
    /// Map from variable to variable. It must be injective (no two keys mapped to the same variable). Variables that
    /// are not keys of the map are left unchanged. The map does not need to preserve the variable order.
    /// </param>
    /// <returns>The renaming id.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A key or value is not a valid variable index.</exception>
    /// <exception cref="ArgumentException">The map is not injective.</exception>
    public int CreateRenaming(IReadOnlyDictionary<int, int> map)
    {
        if (map == null) throw new ArgumentNullException(nameof(map));
        var target = new int[_variableCount];
        for (var v = 0; v < _variableCount; v++) target[v] = v;
        var used = new bool[_variableCount];
        var identity = true;
        foreach (var pair in map)
        {
            ValidateVariable(pair.Key, nameof(map));
            ValidateVariable(pair.Value, nameof(map));
            if (used[pair.Value])
                throw new ArgumentException($"The renaming is not injective: variable {pair.Value} is the image of more than one variable.", nameof(map));
            used[pair.Value] = true;
            target[pair.Key] = pair.Value;
            if (pair.Key != pair.Value) identity = false;
        }

        _renamings.Add(new Renaming(target, identity));
        return _renamings.Count - 1;
    }

    /// <summary>
    /// Applies a renaming created by <see cref="CreateRenaming"/>: every variable <c>v</c> in the support of
    /// <paramref name="f"/> is simultaneously replaced by <c>map[v]</c>.
    /// </summary>
    /// <param name="f">The function.</param>
    /// <param name="renamingId">The id returned by <see cref="CreateRenaming"/>.</param>
    /// <returns>The renamed function.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> is not a valid node handle, or <paramref name="renamingId"/> is not a valid renaming id.
    /// </exception>
    public int Rename(int f, int renamingId)
    {
        ValidateNode(f, nameof(f));
        if ((uint)renamingId >= (uint)_renamings.Count)
            throw new ArgumentOutOfRangeException(nameof(renamingId), renamingId, "Unknown renaming id.");
        var renaming = _renamings[renamingId];
        if (f < 2 || renaming.IsIdentity) return f;

        var top = _protectTop;
        Push(f);
        try
        {
            return RenameRec(f, renamingId, renaming.Map);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int RenameRec(int f, int renamingId, int[] map)
    {
        if (f < 2) return f;
        if (_miscCache.TryGet(OpRename, f, renamingId, 0, out var r)) return r;
        _operationCount++;

        var low = RenameRec(_low[f], renamingId, map);
        Push(low);
        var high = RenameRec(_high[f], renamingId, map);
        Push(high);

        var newLevel = map[_level[f]];
        if (newLevel < _level[low] && newLevel < _level[high])
        {
            // The new variable is above both renamed cofactors: the node can be built directly.
            r = MakeNode(newLevel, low, high);
        }
        else
        {
            var v = MakeNode(newLevel, False, True);
            Push(v);
            r = IteRec(v, high, low);
            _protectTop--;
        }

        _protectTop -= 2;
        _miscCache.Put(OpRename, f, renamingId, 0, r);
        return r;
    }

    /// <summary>Computes the cofactor of a function with respect to a single variable assignment.</summary>
    /// <param name="f">The function.</param>
    /// <param name="variable">The variable to fix.</param>
    /// <param name="value">The value assigned to <paramref name="variable"/>.</param>
    /// <returns>The node representing <c>f[variable := value]</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> is not a valid node handle or <paramref name="variable"/> is out of range.
    /// </exception>
    public int Restrict(int f, int variable, bool value)
    {
        ValidateNode(f, nameof(f));
        ValidateVariable(variable, nameof(variable));
        var top = _protectTop;
        Push(f);
        try
        {
            return RestrictRec(f, variable, value ? 1 : 0);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int RestrictRec(int f, int variable, int value)
    {
        var lf = _level[f];
        if (lf > variable) return f;
        if (lf == variable) return value != 0 ? _high[f] : _low[f];
        if (_miscCache.TryGet(OpRestrict, f, variable, value, out var r)) return r;
        _operationCount++;

        var low = RestrictRec(_low[f], variable, value);
        Push(low);
        var high = RestrictRec(_high[f], variable, value);
        r = MakeNode(lf, low, high);
        _protectTop--;

        _miscCache.Put(OpRestrict, f, variable, value, r);
        return r;
    }

    #endregion

    #region Counting, support and inspection

    /// <summary>
    /// Counts the assignments to exactly the given variables that satisfy a function.
    /// </summary>
    /// <param name="f">The function.</param>
    /// <param name="variables">The variables over which assignments are counted; must contain the support of <paramref name="f"/>.</param>
    /// <returns>The number of satisfying assignments.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="variables"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> is not a valid node handle, or a variable index is out of range.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="variables"/> contains duplicates, or <paramref name="f"/> depends on a variable outside it.
    /// </exception>
    public BigInteger SatCount(int f, IReadOnlyList<int> variables)
    {
        ValidateNode(f, nameof(f));
        if (variables == null) throw new ArgumentNullException(nameof(variables));
        var inList = new bool[_variableCount];
        for (var i = 0; i < variables.Count; i++)
        {
            var v = variables[i];
            ValidateVariable(v, nameof(variables));
            if (inList[v]) throw new ArgumentException($"Variable {v} appears more than once.", nameof(variables));
            inList[v] = true;
        }

        _visitCount = 0;
        MarkFrom(f, true);
        var missing = -1;
        for (var i = 0; i < _visitCount; i++)
        {
            var lv = _level[_visit[i]];
            if (!inList[lv])
            {
                missing = lv;
                break;
            }
        }

        UnmarkVisited();
        if (missing >= 0)
            throw new ArgumentException($"The function depends on variable {missing}, which is not in the variable list.", nameof(variables));

        // rank[l] = number of listed variables with index lower than l; rank[VariableCount] = list size.
        var rank = new int[_variableCount + 1];
        for (var l = 0; l < _variableCount; l++) rank[l + 1] = rank[l] + (inList[l] ? 1 : 0);

        var memo = new Dictionary<int, BigInteger>();
        return SatCountRec(f, rank, memo) << rank[_level[f]];
    }

    private BigInteger SatCountRec(int n, int[] rank, Dictionary<int, BigInteger> memo)
    {
        if (n == False) return BigInteger.Zero;
        if (n == True) return BigInteger.One;
        if (memo.TryGetValue(n, out var cached)) return cached;

        var low = _low[n];
        var high = _high[n];
        var rn = rank[_level[n]];
        var result = (SatCountRec(low, rank, memo) << (rank[_level[low]] - rn - 1))
                     + (SatCountRec(high, rank, memo) << (rank[_level[high]] - rn - 1));
        memo[n] = result;
        return result;
    }

    /// <summary>Counts the distinct non-terminal nodes reachable from a node.</summary>
    /// <param name="f">The root node.</param>
    /// <returns>The number of non-terminal nodes of the BDD rooted at <paramref name="f"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    public int NodeCount(int f)
    {
        ValidateNode(f, nameof(f));
        _visitCount = 0;
        var count = MarkFrom(f, true);
        UnmarkVisited();
        return count;
    }

    /// <summary>Counts the distinct non-terminal nodes reachable from any of the given roots (shared nodes counted once).</summary>
    /// <param name="roots">The root nodes.</param>
    /// <returns>The number of distinct non-terminal nodes of the shared BDD.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="roots"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A root is not a valid node handle.</exception>
    public int NodeCount(IEnumerable<int> roots)
    {
        if (roots == null) throw new ArgumentNullException(nameof(roots));
        var list = new List<int>();
        foreach (var r in roots)
        {
            ValidateNode(r, nameof(roots));
            list.Add(r);
        }

        _visitCount = 0;
        var count = 0;
        for (var i = 0; i < list.Count; i++) count += MarkFrom(list[i], true);
        UnmarkVisited();
        return count;
    }

    /// <summary>Returns the cube (conjunction of positive literals) of the variables a function depends on.</summary>
    /// <param name="f">The function.</param>
    /// <returns>The support cube; <see cref="True"/> for constant functions.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    public int Support(int f) => CubeFromFlags(SupportFlags(f));

    /// <summary>Returns the variables a function depends on, sorted in increasing order.</summary>
    /// <param name="f">The function.</param>
    /// <returns>The sorted support variables; empty for constant functions.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    public IReadOnlyList<int> SupportVariables(int f)
    {
        var present = SupportFlags(f);
        var count = 0;
        for (var v = 0; v < present.Length; v++)
            if (present[v]) count++;
        var result = new int[count];
        var k = 0;
        for (var v = 0; v < present.Length; v++)
            if (present[v]) result[k++] = v;
        return result;
    }

    private bool[] SupportFlags(int f)
    {
        ValidateNode(f, nameof(f));
        var present = new bool[_variableCount];
        _visitCount = 0;
        MarkFrom(f, true);
        for (var i = 0; i < _visitCount; i++) present[_level[_visit[i]]] = true;
        UnmarkVisited();
        return present;
    }

    /// <summary>Returns the variable (level) labelling a node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The variable index of <paramref name="node"/>, or <see cref="VariableCount"/> for terminals.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a valid node handle.</exception>
    public int VariableOf(int node)
    {
        ValidateNode(node, nameof(node));
        return _level[node];
    }

    /// <summary>Returns the low (else, variable = false) child of a non-terminal node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The low child.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a valid node handle.</exception>
    /// <exception cref="ArgumentException"><paramref name="node"/> is a terminal.</exception>
    public int Low(int node)
    {
        ValidateNode(node, nameof(node));
        if (node < 2) throw new ArgumentException("Terminal nodes have no children.", nameof(node));
        return _low[node];
    }

    /// <summary>Returns the high (then, variable = true) child of a non-terminal node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The high child.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a valid node handle.</exception>
    /// <exception cref="ArgumentException"><paramref name="node"/> is a terminal.</exception>
    public int High(int node)
    {
        ValidateNode(node, nameof(node));
        if (node < 2) throw new ArgumentException("Terminal nodes have no children.", nameof(node));
        return _high[node];
    }

    /// <summary>Determines whether a node is one of the terminals <see cref="False"/> or <see cref="True"/>.</summary>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c> if <paramref name="node"/> is a terminal; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a valid node handle.</exception>
    public bool IsTerminal(int node)
    {
        ValidateNode(node, nameof(node));
        return node < 2;
    }

    /// <summary>Evaluates a function under a complete assignment of the variables.</summary>
    /// <param name="f">The function.</param>
    /// <param name="assignment">
    /// The assignment, indexed by variable. It must cover every variable tested along the evaluated path (a list with
    /// <see cref="VariableCount"/> entries is always sufficient).
    /// </param>
    /// <returns>The value of <paramref name="f"/> under <paramref name="assignment"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="assignment"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    /// <exception cref="ArgumentException"><paramref name="assignment"/> is too short.</exception>
    public bool Evaluate(int f, IReadOnlyList<bool> assignment)
    {
        ValidateNode(f, nameof(f));
        if (assignment == null) throw new ArgumentNullException(nameof(assignment));
        var n = f;
        while (n >= 2)
        {
            var lv = _level[n];
            if (lv >= assignment.Count)
                throw new ArgumentException($"The assignment does not define variable {lv}.", nameof(assignment));
            n = assignment[lv] ? _high[n] : _low[n];
        }

        return n == True;
    }

    /// <summary>Finds one satisfying (partial) assignment of a function.</summary>
    /// <param name="f">The function.</param>
    /// <param name="assignment">
    /// When the method returns <c>true</c>, an array indexed by variable with the value of every variable tested on
    /// a path to <see cref="True"/>, and <c>null</c> for don't-care variables; <c>null</c> when the method returns
    /// <c>false</c>.
    /// </param>
    /// <returns><c>true</c> if <paramref name="f"/> is satisfiable; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a valid node handle.</exception>
    public bool TryGetAnySatisfying(int f, out bool?[] assignment)
    {
        ValidateNode(f, nameof(f));
        if (f == False)
        {
            assignment = null;
            return false;
        }

        var result = new bool?[_variableCount];
        var n = f;
        while (n >= 2)
        {
            var lv = _level[n];
            if (_low[n] != False)
            {
                result[lv] = false;
                n = _low[n];
            }
            else
            {
                result[lv] = true;
                n = _high[n];
            }
        }

        assignment = result;
        return true;
    }

    #endregion

    #region Nested types

    private sealed class Renaming
    {
        public Renaming(int[] map, bool isIdentity)
        {
            Map = map;
            IsIdentity = isIdentity;
        }

        public int[] Map { get; }

        public bool IsIdentity { get; }
    }

    /// <summary>Direct-mapped computed table with entries (op, a, b, c) -&gt; result. Op 0 marks an empty entry.</summary>
    private sealed class OperationCache
    {
        private struct Entry
        {
            public int Op;
            public int A;
            public int B;
            public int C;
            public int Result;
        }

        private Entry[] _entries;
        private uint _mask;

        public OperationCache(int size)
        {
            _entries = new Entry[size];
            _mask = (uint)size - 1;
        }

        public int Size => _entries.Length;

        public void Resize(int newSize)
        {
            _entries = new Entry[newSize];
            _mask = (uint)newSize - 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGet(int op, int a, int b, int c, out int result)
        {
            ref var e = ref _entries[HashQuad(op, a, b, c) & _mask];
            if (e.Op == op && e.A == a && e.B == b && e.C == c)
            {
                result = e.Result;
                return true;
            }

            result = 0;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Put(int op, int a, int b, int c, int result)
        {
            ref var e = ref _entries[HashQuad(op, a, b, c) & _mask];
            e.Op = op;
            e.A = a;
            e.B = b;
            e.C = c;
            e.Result = result;
        }

        public void Clear() => Array.Clear(_entries, 0, _entries.Length);
    }

    #endregion
}
