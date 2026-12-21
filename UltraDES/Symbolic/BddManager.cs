using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace UltraDES.Symbolic;

/// <summary>
/// Manages reduced ordered binary decision diagrams (ROBDDs) using integer node handles,
/// a hashed unique table, direct-mapped operation caches, and mark-and-sweep garbage collection.
/// </summary>
/// <remarks>
/// <para>
/// <b>Representation.</b> Every BDD node is identified by an <see cref="int"/> handle. The handles
/// <see cref="False"/> (<c>0</c>) and <see cref="True"/> (<c>1</c>) are the permanently alive terminal nodes.
/// Boolean variables are numbered <c>0 .. VariableCount - 1</c>, where the variable index is also its level in the
/// fixed variable order (variable <c>0</c> is closest to the root; dynamic variable reordering is not supported).
/// Terminals are reported at level <see cref="VariableCount"/>. Non-terminal nodes obey the standard ROBDD
/// reduction rules (no redundant node with equal low and high children, and no duplicate <c>(level, low, high)</c>
/// triples) and are stored in a struct-of-arrays node table indexed by a power-of-two chained unique table, ensuring
/// canonical representation: two handles are equal if and only if they represent the same Boolean function.
/// </para>
/// <para>
/// <b>Operation caches and sizing.</b> Five separate direct-mapped computed tables cache results for unary/binary
/// Boolean operations, if-then-else (<see cref="Ite"/>), quantification (<see cref="Exists"/>, <see cref="ForAll"/>),
/// relational products (<see cref="AndExists"/>), and miscellaneous operations (<see cref="Rename"/>,
/// <see cref="Restrict(int, int, bool)"/>, <see cref="Restrict(int, int)"/>, <see cref="Constrain(int, int)"/>). The node table capacity is bounded between <c>4</c> and <c>2^30</c> slots, and each
/// cache size is a power of two bounded by <c>2^26</c>.
/// </para>
/// <para>
/// <b>Reference counting and garbage collection contract.</b> Garbage collection runs only when (a) a new node must
/// be allocated while the free list is empty, or (b) <see cref="CollectGarbage"/> is called explicitly. The mark
/// roots are: every node with a positive external reference count (managed via <see cref="AddRef"/> and
/// <see cref="DelRef"/>), the operands of every currently executing public operation, and all live intermediate
/// results held on the internal protection stack. Reachable nodes survive collection; unreachable slots are reclaimed
/// and may later be reused.
/// </para>
/// <para>
/// Handles returned by operations are <b>not</b> externally referenced and remain valid only until the next operation
/// that allocates nodes or triggers collection. Callers that retain handles across subsequent operations must protect
/// them with <see cref="AddRef"/> and release them with <see cref="DelRef"/>. Passing a handle whose slot is
/// currently free throws <see cref="ArgumentOutOfRangeException"/>, but reuse of a previously freed slot by a newer
/// node cannot be detected. After every collection, all operation caches are cleared; if fewer than 20% of slots
/// remain free, the node table capacity doubles (up to <c>2^30</c>), the unique table is rehashed, and adaptive
/// caches double up to <see cref="MaxCacheSize"/>.
/// </para>
/// <para>
/// <b>Metrics.</b> <see cref="OperationCount"/> counts recursive expansion steps (non-terminal cases that missed
/// their computed table) across all recursive operations, matching the BDD operation count metric of Thuijsman,
/// Hendriks and Reniers (2024), Section 3.2. <see cref="PeakUsedNodes"/> tracks the peak live node count reachable
/// from external roots (approximated at collections and <see cref="CountUsedNodes"/> calls, or computed exactly when
/// <see cref="ExactPeakTracking"/> is <c>true</c>), matching Section 3.1 of the same work.
/// </para>
/// <para>
/// <b>Thread safety.</b> Instances are not thread-safe. A manager and all handles allocated by it must be accessed
/// from a single thread at a time.
/// </para>
/// <para>
/// References:
/// R. E. Bryant, "Graph-Based Algorithms for Boolean Function Manipulation", IEEE Transactions on Computers C-35(8),
/// 677-691, 1986. doi:10.1109/TC.1986.1676819;
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public sealed class BddManager
{
    /// <summary>Handle (<c>0</c>) of the constant-false terminal node, permanently alive at level <see cref="VariableCount"/>.</summary>
    public const int False = 0;

    /// <summary>Handle (<c>1</c>) of the constant-true terminal node, permanently alive at level <see cref="VariableCount"/>.</summary>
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
    private const int OpRelProdRename = 14;
    private const int OpRenameRelProd = 15;
    private const int OpConstrain = 16;
    private const int OpRestrictCare = 17;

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
    private int[] _allocated; // Dense handles, compacted during collection; length in use is AllocatedNodes.
    private readonly HashSet<int> _roots = new HashSet<int>();
    private int _usedNodes; // Immutable subgraphs: only root membership changes invalidate this count.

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
    /// Initializes a new <see cref="BddManager"/> with fixed-size operation caches.
    /// </summary>
    /// <param name="variableCount">
    /// Number of Boolean variables (levels); must be in the range <c>[0, int.MaxValue)</c>.
    /// </param>
    /// <param name="initialNodeCapacity">
    /// Initial number of slots in the node table, including the two terminal slots; must be positive.
    /// Values below <c>4</c> are raised to <c>4</c> and values above <c>2^30</c> are clamped to <c>2^30</c>.
    /// The table grows automatically when needed.
    /// </param>
    /// <param name="cacheSize">
    /// Fixed number of entries in each of the five operation caches; must be positive.
    /// Rounded up to the next power of two, capped at <c>2^26</c>.
    /// </param>
    /// <remarks>
    /// Allocates the node table, unique-table buckets, traversal scratch buffers, and five fixed-size direct-mapped
    /// computed tables in O(C + S) time and space, where C is the clamped initial node capacity and S is the rounded
    /// cache size.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="variableCount"/> is negative or equal to <see cref="int.MaxValue"/>, or
    /// <paramref name="initialNodeCapacity"/> or <paramref name="cacheSize"/> is less than or equal to zero.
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
    /// Initializes a new <see cref="BddManager"/> with adaptive operation caches that start at
    /// <paramref name="initialCacheSize"/> and double whenever the node table grows, up to
    /// <paramref name="maxCacheSize"/>.
    /// </summary>
    /// <param name="variableCount">
    /// Number of Boolean variables (levels); must be in the range <c>[0, int.MaxValue)</c>.
    /// </param>
    /// <param name="initialNodeCapacity">
    /// Initial number of slots in the node table, including the two terminal slots; must be positive.
    /// Values below <c>4</c> are raised to <c>4</c> and values above <c>2^30</c> are clamped to <c>2^30</c>.
    /// The table grows automatically when needed.
    /// </param>
    /// <param name="initialCacheSize">
    /// Initial number of entries in each of the five operation caches; must be positive.
    /// Rounded up to the next power of two, capped at <c>2^26</c>.
    /// </param>
    /// <param name="maxCacheSize">
    /// Maximum number of entries in each operation cache; must be positive.
    /// Rounded up to the next power of two, capped at <c>2^26</c>. If less than or equal to the rounded
    /// <paramref name="initialCacheSize"/>, the caches remain fixed at the initial size.
    /// </param>
    /// <remarks>
    /// Allocates the node table, unique-table buckets, traversal scratch buffers, and five direct-mapped computed
    /// tables in O(C + S) time and space, where C is the clamped initial node capacity and S is the rounded initial
    /// cache size. Whenever the node table grows to a new capacity C', each cache whose size is strictly less than
    /// <c>min(MaxCacheSize, C')</c> doubles in size.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="variableCount"/> is negative or equal to <see cref="int.MaxValue"/>, or
    /// <paramref name="initialNodeCapacity"/>, <paramref name="initialCacheSize"/>, or
    /// <paramref name="maxCacheSize"/> is less than or equal to zero.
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
        _allocated = new int[_capacity];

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

    /// <summary>
    /// Gets the fixed number of Boolean variables managed by this instance.
    /// Valid variable indices are <c>0</c> through <c>VariableCount - 1</c>; terminals lie at level <c>VariableCount</c>.
    /// </summary>
    public int VariableCount => _variableCount;

    /// <summary>
    /// Gets the cumulative number of recursive expansion steps (non-terminal cases that missed their computed table)
    /// performed by all recursive operations since construction or the last call to <see cref="ResetStatistics"/>.
    /// </summary>
    /// <remarks>
    /// Corresponds to the BDD operation count metric of Thuijsman, Hendriks and Reniers (2024), Section 3.2.
    /// </remarks>
    public long OperationCount => _operationCount;

    /// <summary>
    /// Gets the number of currently allocated non-terminal slots in the node table, including both live and
    /// uncollected dead nodes.
    /// </summary>
    public int AllocatedNodes => _capacity - 2 - _freeCount;

    /// <summary>
    /// Gets the maximum value of <see cref="AllocatedNodes"/> observed since construction or the last call to
    /// <see cref="ResetStatistics"/>.
    /// </summary>
    public int PeakAllocatedNodes => _peakAllocatedNodes;

    /// <summary>
    /// Gets the maximum number of live used non-terminal nodes observed since construction or the last call to
    /// <see cref="ResetStatistics"/>, where used nodes are non-terminal nodes reachable from externally referenced
    /// nodes (positive reference count; the internal protection stack is excluded).
    /// </summary>
    /// <remarks>
    /// Updated at every garbage collection and every call to <see cref="CountUsedNodes"/>. When
    /// <see cref="ExactPeakTracking"/> is <c>true</c>, it is additionally updated immediately before every
    /// <see cref="DelRef"/> that decrements a node's reference count to zero, yielding the exact peak used BDD nodes
    /// metric of Thuijsman, Hendriks and Reniers (2024), Section 3.1.
    /// </remarks>
    public int PeakUsedNodes => _peakUsedNodes;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="DelRef"/> recounts live used nodes immediately before
    /// any reference count drops from <c>1</c> to <c>0</c>, ensuring that <see cref="PeakUsedNodes"/> is exact.
    /// Defaults to <c>false</c>.
    /// </summary>
    /// <remarks>
    /// Each recount executes <see cref="CountUsedNodes"/> in time proportional to the live graph, which can add
    /// substantial overhead when enabled during large symbolic computations.
    /// </remarks>
    public bool ExactPeakTracking { get; set; }

    /// <summary>
    /// Gets the number of garbage collections performed (automatically during allocation or via
    /// <see cref="CollectGarbage"/>) since construction or the last call to <see cref="ResetStatistics"/>.
    /// </summary>
    public int GarbageCollections => _garbageCollections;

    /// <summary>Gets the current total number of slots in the node table, including the two reserved terminal slots.</summary>
    public int Capacity => _capacity;

    /// <summary>Gets the current number of entries (always a power of two) in each of the five operation caches.</summary>
    public int CacheSize => _applyCache.Size;

    /// <summary>
    /// Gets the upper bound (a power of two, at most <c>2^26</c>) to which each operation cache may grow as the
    /// node table expands.
    /// </summary>
    public int MaxCacheSize => _maxCacheSize;

    /// <summary>
    /// Resets the recorded statistics counters in O(1) time: sets <see cref="OperationCount"/>,
    /// <see cref="GarbageCollections"/>, and <see cref="PeakUsedNodes"/> to <c>0</c>, and sets
    /// <see cref="PeakAllocatedNodes"/> to the current <see cref="AllocatedNodes"/>.
    /// </summary>
    public void ResetStatistics()
    {
        _operationCount = 0;
        _garbageCollections = 0;
        _peakAllocatedNodes = AllocatedNodes;
        _peakUsedNodes = 0;
    }

    /// <summary>
    /// Counts the distinct non-terminal nodes reachable from all nodes with a positive external reference count
    /// (excluding the internal protection stack) and updates <see cref="PeakUsedNodes"/> if the count exceeds it.
    /// </summary>
    /// <returns>The number of currently used non-terminal nodes.</returns>
    /// <remarks>
    /// Traverses the live graph from active roots and clears only visited marks. Does not allocate BDD nodes
    /// or modify reference counts. O(live nodes) time and scratch space, O(1) for an unchanged root set.
    /// </remarks>
    public int CountUsedNodes()
    {
        if (_usedNodes < 0)
        {
            MarkExternalRoots(record: true);
            UnmarkVisited();
        }
        if (_usedNodes > _peakUsedNodes) _peakUsedNodes = _usedNodes;
        return _usedNodes;
    }

    #endregion

    #region Reference counting and garbage collection

    /// <summary>
    /// Increments the external reference count of a node, protecting it and all nodes reachable from it from garbage
    /// collection. Calling this method on <see cref="False"/> or <see cref="True"/> has no effect.
    /// </summary>
    /// <param name="f">The handle of a live BDD node owned by this manager.</param>
    /// <returns><paramref name="f"/> unchanged, for convenient inline usage.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
    public int AddRef(int f)
    {
        ValidateNode(f, nameof(f));
        if (f >= 2 && _refCount[f]++ == 0)
        {
            _roots.Add(f);
            _usedNodes = -1;
        }
        return f;
    }

    /// <summary>
    /// Decrements the external reference count of a node. Calling this method on <see cref="False"/> or
    /// <see cref="True"/> has no effect.
    /// </summary>
    /// <param name="f">The handle of a live BDD node owned by this manager.</param>
    /// <remarks>
    /// When <see cref="ExactPeakTracking"/> is <c>true</c> and the reference count of <paramref name="f"/> is
    /// dropping from <c>1</c> to <c>0</c>, <see cref="CountUsedNodes"/> is invoked before decrementing, increasing
    /// the time complexity of that call from O(1) to O(live nodes) in the worst case.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="f"/> is a non-terminal node whose external reference count is already zero.
    /// </exception>
    public void DelRef(int f)
    {
        ValidateNode(f, nameof(f));
        if (f < 2) return;
        var count = _refCount[f];
        if (count <= 0)
            throw new InvalidOperationException($"The reference count of node {f} is already zero.");
        if (count == 1)
        {
            if (ExactPeakTracking) CountUsedNodes();
            _roots.Remove(f);
            _usedNodes = -1;
        }
        _refCount[f] = count - 1;
    }

    /// <summary>
    /// Runs a mark-and-sweep garbage collection immediately, reclaiming unreachable non-terminal nodes, clearing all
    /// operation caches, and growing the node table if fewer than 20% of slots remain free.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The collection marks all nodes reachable from external roots (updating <see cref="PeakUsedNodes"/>), marks
    /// nodes on the internal protection stack, sweeps allocated non-terminal slots to rebuild unique-table hash chains and
    /// the free list, increments <see cref="GarbageCollections"/>, and clears all five computed tables. If fewer than
    /// 20% of slots are free after sweeping, the node table capacity doubles (up to <c>2^30</c>), the unique table is
    /// rehashed, and each adaptive cache below <c>min(MaxCacheSize, newCapacity)</c> doubles.
    /// </para>
    /// <para>
    /// Complexity: O(<see cref="AllocatedNodes"/> + <see cref="CacheSize"/>) time, plus O(<see cref="Capacity"/>) array
    /// reallocation when the node table grows.
    /// </para>
    /// </remarks>
    /// <exception cref="OutOfMemoryException">
    /// The node table is already at maximum capacity (<c>2^30</c> slots) and no slots could be reclaimed.
    /// </exception>
    public void CollectGarbage() => CollectGarbageInternal();

    private void CollectGarbageInternal()
    {
        MarkExternalRoots(record: false);
        if (_usedNodes > _peakUsedNodes) _peakUsedNodes = _usedNodes;
        var live = _usedNodes;
        for (var i = 0; i < _protectTop; i++) live += MarkFrom(_protect[i], false);

        // Choose the final bucket count before inserting any survivors. Keep existing free slots linked.
        var allocated = AllocatedNodes;
        var remaining = _capacity - 2 - live;
        if ((long)remaining * 5 < _capacity && _capacity < MaxCapacity)
            Grow();
        else if (allocated >= _capacity / 8)
            Array.Clear(_buckets, 0, _buckets.Length);
        else
        {
            for (var i = 0; i < allocated; i++)
            {
                var n = _allocated[i];
                _buckets[BucketOf(_level[n], _low[n], _high[n])] = 0;
            }
        }

        var kept = 0;
        for (var i = 0; i < allocated; i++)
        {
            var n = _allocated[i];
            if (_mark[n])
            {
                _mark[n] = false;
                _allocated[kept++] = n;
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

        if (_freeCount == 0) throw new OutOfMemoryException("The BDD node table is full and cannot grow any further.");
    }

    private void MarkExternalRoots(bool record)
    {
        _usedNodes = 0;
        foreach (var root in _roots) _usedNodes += MarkFrom(root, record);
    }

    private void Grow()
    {
        var oldCap = _capacity;
        var newCap = (int)Math.Min((long)oldCap * 2, MaxCapacity);
        Array.Resize(ref _level, newCap);
        Array.Resize(ref _low, newCap);
        Array.Resize(ref _high, newCap);
        Array.Resize(ref _refCount, newCap);
        Array.Resize(ref _next, newCap);
        Array.Resize(ref _mark, newCap);
        Array.Resize(ref _allocated, newCap);

        for (var n = newCap - 1; n >= oldCap; n--)
        {
            _level[n] = FreeLevel;
            _next[n] = _freeHead;
            _freeHead = n;
            _freeCount++;
        }

        _capacity = newCap;

        var bucketCount = RoundUpToPowerOfTwo(newCap, MaxCapacity);
        _buckets = new int[bucketCount];
        _bucketMask = bucketCount - 1;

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
        _allocated[allocated - 1] = r;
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

    /// <summary>Returns the unreferenced BDD handle of the positive literal for variable <paramref name="v"/>.</summary>
    /// <param name="v">Zero-based variable index in <c>[0, VariableCount)</c>.</param>
    /// <returns>An unreferenced handle representing the Boolean function <c>x_v</c>.</returns>
    /// <remarks>
    /// Looks up or creates the unique node <c>(v, False, True)</c> in O(1) expected amortized time
    /// (O(<see cref="Capacity"/> + <see cref="CacheSize"/>) if node allocation triggers garbage collection).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="v"/> is outside <c>[0, VariableCount)</c>.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Var(int v)
    {
        ValidateVariable(v, nameof(v));
        return MakeNode(v, False, True);
    }

    /// <summary>Returns the unreferenced BDD handle of the negative literal for variable <paramref name="v"/>.</summary>
    /// <param name="v">Zero-based variable index in <c>[0, VariableCount)</c>.</param>
    /// <returns>An unreferenced handle representing the Boolean function <c>not x_v</c>.</returns>
    /// <remarks>
    /// Looks up or creates the unique node <c>(v, True, False)</c> in O(1) expected amortized time
    /// (O(<see cref="Capacity"/> + <see cref="CacheSize"/>) if node allocation triggers garbage collection).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="v"/> is outside <c>[0, VariableCount)</c>.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int NotVar(int v)
    {
        ValidateVariable(v, nameof(v));
        return MakeNode(v, True, False);
    }

    /// <summary>Computes the logical negation of a Boolean function.</summary>
    /// <param name="f">Handle of a live BDD node owned by this manager.</param>
    /// <returns>An unreferenced handle representing <c>not f</c>.</returns>
    /// <remarks>
    /// Performs memoized top-down recursion over the ROBDD using the apply computed table, protecting
    /// <paramref name="f"/> and intermediate cofactors on the internal protection stack.
    /// Complexity: O(|f|) time and space with an uncolliding computed table, where |f| is the number of nodes in
    /// <paramref name="f"/> (direct-mapped cache collisions can trigger recomputation in the worst case).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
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

    /// <summary>Computes the logical conjunction of two Boolean functions.</summary>
    /// <param name="f">Handle of the first live BDD operand.</param>
    /// <param name="g">Handle of the second live BDD operand.</param>
    /// <returns>An unreferenced handle representing <c>f and g</c>.</returns>
    /// <remarks>
    /// Uses Bryant's top-down memoized <c>Apply</c> recursion (Bryant, 1986) with terminal/identity short-circuiting
    /// and commutative operand canonicalization (<c>f &lt;= g</c>) for cache sharing.
    /// Complexity: O(|f| * |g|) time and space with an uncolliding computed table, where |f| and |g| are the node
    /// counts of the operands (direct-mapped cache collisions can increase work in the worst case).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> or <paramref name="g"/> is not a live node handle.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int And(int f, int g) => Apply(OpAnd, f, g);

    /// <summary>Computes the logical disjunction of two Boolean functions.</summary>
    /// <param name="f">Handle of the first live BDD operand.</param>
    /// <param name="g">Handle of the second live BDD operand.</param>
    /// <returns>An unreferenced handle representing <c>f or g</c>.</returns>
    /// <remarks>
    /// Uses Bryant's top-down memoized <c>Apply</c> recursion (Bryant, 1986) with terminal/identity short-circuiting
    /// and commutative operand canonicalization (<c>f &lt;= g</c>).
    /// Complexity: O(|f| * |g|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> or <paramref name="g"/> is not a live node handle.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Or(int f, int g) => Apply(OpOr, f, g);

    /// <summary>Computes the exclusive disjunction (XOR) of two Boolean functions.</summary>
    /// <param name="f">Handle of the first live BDD operand.</param>
    /// <param name="g">Handle of the second live BDD operand.</param>
    /// <returns>An unreferenced handle representing <c>f xor g</c>.</returns>
    /// <remarks>
    /// Uses Bryant's top-down memoized <c>Apply</c> recursion (Bryant, 1986) with commutative operand canonicalization
    /// and delegation to negation when either operand is <see cref="True"/>.
    /// Complexity: O(|f| * |g|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> or <paramref name="g"/> is not a live node handle.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Xor(int f, int g) => Apply(OpXor, f, g);

    /// <summary>Computes the logical implication of two Boolean functions.</summary>
    /// <param name="f">Handle of the antecedent live BDD operand.</param>
    /// <param name="g">Handle of the consequent live BDD operand.</param>
    /// <returns>An unreferenced handle representing <c>(not f) or g</c>.</returns>
    /// <remarks>
    /// Uses Bryant's top-down memoized <c>Apply</c> recursion (Bryant, 1986) with terminal/identity short-circuiting.
    /// Complexity: O(|f| * |g|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> or <paramref name="g"/> is not a live node handle.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Implies(int f, int g) => Apply(OpImplies, f, g);

    /// <summary>Computes the logical equivalence (XNOR / biconditional) of two Boolean functions.</summary>
    /// <param name="f">Handle of the first live BDD operand.</param>
    /// <param name="g">Handle of the second live BDD operand.</param>
    /// <returns>An unreferenced handle representing <c>f iff g</c>.</returns>
    /// <remarks>
    /// Uses Bryant's top-down memoized <c>Apply</c> recursion (Bryant, 1986) with commutative operand canonicalization
    /// and delegation to negation when either operand is <see cref="False"/>.
    /// Complexity: O(|f| * |g|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> or <paramref name="g"/> is not a live node handle.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Equiv(int f, int g) => Apply(OpEquiv, f, g);

    /// <summary>Computes the Boolean difference (set subtraction) of two Boolean functions.</summary>
    /// <param name="f">Handle of the minuend live BDD operand.</param>
    /// <param name="g">Handle of the subtrahend live BDD operand.</param>
    /// <returns>An unreferenced handle representing <c>f and not g</c>.</returns>
    /// <remarks>
    /// Uses Bryant's top-down memoized <c>Apply</c> recursion (Bryant, 1986) with terminal/identity short-circuiting.
    /// Complexity: O(|f| * |g|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> or <paramref name="g"/> is not a live node handle.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Diff(int f, int g) => Apply(OpDiff, f, g);

    /// <summary>Computes the ternary if-then-else operation of three Boolean functions.</summary>
    /// <param name="f">Handle of the condition live BDD operand.</param>
    /// <param name="g">Handle of the branch selected where <paramref name="f"/> evaluates to <c>true</c>.</param>
    /// <param name="h">Handle of the branch selected where <paramref name="f"/> evaluates to <c>false</c>.</param>
    /// <returns>An unreferenced handle representing <c>(f and g) or (not f and h)</c>.</returns>
    /// <remarks>
    /// Evaluates Shannon expansion recursively over the smallest top variable among <paramref name="f"/>,
    /// <paramref name="g"/>, and <paramref name="h"/>, delegating degenerate two-operand cases to the binary apply
    /// operators and caching general triples in the dedicated ITE computed table (Bryant, 1986).
    /// Complexity: O(|f| * |g| * |h|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/>, <paramref name="g"/>, or <paramref name="h"/> is not a live node handle.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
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

    /// <summary>Builds the conjunction of the positive literals for the specified variable indices.</summary>
    /// <param name="variables">
    /// Sequence of variable indices in <c>[0, VariableCount)</c>; duplicates are ignored and order is irrelevant.
    /// An empty sequence yields <see cref="True"/>.
    /// </param>
    /// <returns>
    /// An unreferenced handle representing the positive-literal cube suitable for <see cref="Exists"/>,
    /// <see cref="ForAll"/>, and <see cref="AndExists"/>.
    /// </returns>
    /// <remarks>
    /// Marks present variables in a boolean array and builds the linear chain bottom-up from
    /// <c>VariableCount - 1</c> down to <c>0</c>, producing a node with <see cref="Low"/> equal to <see cref="False"/>
    /// for each distinct variable.
    /// Complexity: O(<see cref="VariableCount"/> + k) time and O(<see cref="VariableCount"/>) temporary space, where k
    /// is the number of elements in <paramref name="variables"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="variables"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An element of <paramref name="variables"/> is outside <c>[0, VariableCount)</c>.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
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

    /// <summary>Existentially quantifies out all variables present in a positive-literal cube.</summary>
    /// <param name="f">Handle of the live BDD function to quantify.</param>
    /// <param name="cube">
    /// Handle of a positive-literal cube (as produced by <see cref="Cube"/>, or <see cref="True"/> for the empty set)
    /// specifying the variables to eliminate.
    /// </param>
    /// <returns>An unreferenced handle representing <c>exists cube . f</c>.</returns>
    /// <remarks>
    /// Traverses <paramref name="f"/> top-down using the quantification computed table, advancing past cube variables
    /// above the current node level. At a quantified variable, computes the disjunction of its quantified low and high
    /// cofactors with early short-circuiting when the low branch yields <see cref="True"/>.
    /// Complexity: worst-case exponential in the number of quantified variables because the resulting ROBDD can grow
    /// exponentially relative to <paramref name="f"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> or <paramref name="cube"/> is not a live node handle of this manager.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="cube"/> is not a conjunction of positive literals (i.e. <see cref="False"/> or a DAG with a
    /// non-<see cref="False"/> low branch).
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Exists(int f, int cube) => Quantify(OpExists, f, cube);

    /// <summary>Universally quantifies out all variables present in a positive-literal cube.</summary>
    /// <param name="f">Handle of the live BDD function to quantify.</param>
    /// <param name="cube">
    /// Handle of a positive-literal cube (as produced by <see cref="Cube"/>, or <see cref="True"/> for the empty set)
    /// specifying the variables to eliminate.
    /// </param>
    /// <returns>An unreferenced handle representing <c>forall cube . f</c>.</returns>
    /// <remarks>
    /// Traverses <paramref name="f"/> top-down using the quantification computed table, advancing past cube variables
    /// above the current node level. At a quantified variable, computes the conjunction of its quantified low and high
    /// cofactors with early short-circuiting when the low branch yields <see cref="False"/>.
    /// Complexity: worst-case exponential in the number of quantified variables.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> or <paramref name="cube"/> is not a live node handle of this manager.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="cube"/> is not a conjunction of positive literals.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int ForAll(int f, int cube) => Quantify(OpForAll, f, cube);

    /// <summary>
    /// Computes the relational product <c>exists cube . (f and g)</c> in a single recursive pass without explicitly
    /// constructing the intermediate conjunction <c>f and g</c>.
    /// </summary>
    /// <param name="f">Handle of the first live BDD operand of the conjunction.</param>
    /// <param name="g">Handle of the second live BDD operand of the conjunction.</param>
    /// <param name="cube">
    /// Handle of a positive-literal cube (as produced by <see cref="Cube"/>, or <see cref="True"/> for the empty set)
    /// specifying the variables to existentially quantify.
    /// </param>
    /// <returns>An unreferenced handle representing <c>exists cube . (f and g)</c>.</returns>
    /// <remarks>
    /// Uses a dedicated relational-product computed table with commutative canonicalization (<c>f &lt;= g</c>),
    /// delegating to <see cref="Exists"/> when an operand is <see cref="True"/> or <c>f == g</c>, delegating to
    /// <see cref="And"/> once all remaining cube variables are exhausted, and short-circuiting to <see cref="True"/>
    /// whenever the quantified low branch evaluates to <see cref="True"/>.
    /// Complexity: worst-case exponential in the number of quantified variables, though typically far more compact in
    /// symbolic image and pre-image computations than separating <see cref="And"/> and <see cref="Exists"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/>, <paramref name="g"/>, or <paramref name="cube"/> is not a live node handle.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="cube"/> is not a conjunction of positive literals.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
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

    // The synthesis engine supplies a set over current (even) levels and an interleaved
    // swap map. Its moved pairs identify the quantification cube as well as the rename.
    // Unmoved levels are frame variables and must survive both operations unchanged.
    internal int RelProdRename(int relation, int stateSet, int swapId) =>
        InterleavedProduct(OpRelProdRename, relation, stateSet, swapId);

    internal int RenameRelProd(int relation, int stateSet, int swapId) =>
        InterleavedProduct(OpRenameRelProd, relation, stateSet, swapId);

    private int InterleavedProduct(int op, int relation, int stateSet, int swapId)
    {
        ValidateNode(relation, nameof(relation));
        ValidateNode(stateSet, nameof(stateSet));
        var swap = _renamings[swapId];
        if (swap.IsIdentity) return And(relation, stateSet);

        var top = _protectTop;
        Push(relation);
        Push(stateSet);
        try
        {
            return InterleavedProductRec(op, relation, stateSet, swapId, swap);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int InterleavedProductRec(int op, int relation, int states, int swapId, Renaming map)
    {
        if (relation == False || states == False) return False;
        if (relation == True && _level[states] >= map.End) return states;
        if (_andExistsCache.TryGet(op, relation, states, swapId, out var result)) return result;
        _operationCount++;

        // For preimage, read the set as if its participating bits were already primed.
        // For image, unprime on output. Both substitutions preserve order because
        // only one member of each adjacent pair occurs in the input/output state set.
        var backward = op == OpRenameRelProd;
        var lr = _level[relation];
        var ls = backward ? map[_level[states]] : _level[states];
        var level = Math.Min(lr, ls);
        var quantify = map[level] != level && (level & 1) == (backward ? 1 : 0);
        var low = InterleavedProductRec(op, lr == level ? _low[relation] : relation,
            ls == level ? _low[states] : states, swapId, map);
        if (quantify && low == True)
        {
            result = True;
        }
        else
        {
            Push(low);
            var high = InterleavedProductRec(op, lr == level ? _high[relation] : relation,
                ls == level ? _high[states] : states, swapId, map);
            if (quantify)
            {
                Push(high);
                result = ApplyRec(OpOr, low, high);
                _protectTop--;
            }
            else
            {
                result = MakeNode(backward ? level : map[level], low, high);
            }
            _protectTop--;
        }

        _andExistsCache.Put(op, relation, states, swapId, result);
        return result;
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

    // Intern by participating current levels, independently of event or component order.
    private Dictionary<int[], int> _swapRenamingCache;

    internal int GetOrCreateSwapRenaming(List<int> currentLevels)
    {
        var key = currentLevels.ToArray();
        Array.Sort(key);
        var unique = 0;
        foreach (var level in key)
        {
            if (level < 0 || level >= _variableCount - 1 || (level & 1) != 0)
                throw new ArgumentException("Expected a current level with an adjacent next level.", nameof(currentLevels));
            if (unique == 0 || key[unique - 1] != level) key[unique++] = level;
        }
        if (unique != key.Length) Array.Resize(ref key, unique);
        _swapRenamingCache ??= new Dictionary<int[], int>(IntArrayEqualityComparer.Instance);
        if (_swapRenamingCache.TryGetValue(key, out var id)) return id;

        // Particularly for local partitions, avoid a manager-wide table for a small block.
        var first = key.Length == 0 ? 0 : key[0];
        var map = key.Length == 0 ? Array.Empty<int>() : new int[key[key.Length - 1] + 2 - first];
        for (var i = 0; i < map.Length; i++) map[i] = first + i;
        foreach (var x in key)
        {
            map[x - first] = x + 1;
            map[x - first + 1] = x;
        }

        id = _renamings.Count;
        _renamings.Add(new Renaming(map, key.Length == 0, first));
        _swapRenamingCache.Add(key, id);
        return id;
    }

    /// <summary>
    /// Registers a simultaneous variable-to-variable substitution table and returns its zero-based identifier for use
    /// with <see cref="Rename"/>.
    /// </summary>
    /// <param name="map">
    /// Mapping from source variable index to target variable index (all keys and values in <c>[0, VariableCount)</c>).
    /// No two keys in <paramref name="map"/> may map to the same target variable. Variables not present as keys in
    /// <paramref name="map"/> are left mapped to themselves. The map need not preserve variable ordering.
    /// </param>
    /// <returns>A zero-based renaming identifier valid for the lifetime of this manager.</returns>
    /// <remarks>
    /// Allocates and stores an array of length <see cref="VariableCount"/> inside this manager (renamings are retained
    /// until the manager is discarded). Note that injectivity is checked among the values present in
    /// <paramref name="map"/>; to avoid collisions with unmapped variables, callers should include full cycles (e.g.
    /// both <c>x -&gt; x'</c> and <c>x' -&gt; x</c> for swaps).
    /// Complexity: O(<see cref="VariableCount"/> + |<paramref name="map"/>|) time and O(<see cref="VariableCount"/>)
    /// stored space.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A key or value in <paramref name="map"/> is outside <c>[0, VariableCount)</c>.
    /// </exception>
    /// <exception cref="ArgumentException">Two distinct keys in <paramref name="map"/> map to the same variable.</exception>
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
    /// Applies a registered variable renaming so that every variable <c>v</c> in the support of <paramref name="f"/>
    /// is simultaneously replaced by <c>map[v]</c>.
    /// </summary>
    /// <param name="f">Handle of the live BDD function to rename.</param>
    /// <param name="renamingId">Identifier previously returned by <see cref="CreateRenaming"/> on this manager.</param>
    /// <returns>An unreferenced handle representing the renamed Boolean function.</returns>
    /// <remarks>
    /// Returns <paramref name="f"/> immediately in O(1) time when <paramref name="f"/> is a terminal or the renaming
    /// is the identity. Otherwise performs memoized bottom-up reconstruction using the miscellaneous computed table:
    /// when the mapped level lies strictly above both renamed cofactors (locally order-preserving), the new node is
    /// created directly; otherwise <see cref="Ite"/> is invoked to restore ROBDD variable ordering.
    /// Complexity: O(|f|) time and space with an uncolliding cache when the renaming preserves the relative order of
    /// all variables in the support of <paramref name="f"/>; worst-case exponential if variables are inverted across
    /// levels.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> is not a live node handle, or <paramref name="renamingId"/> is not a registered renaming id.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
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
            return RenameRec(f, renamingId, renaming);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int RenameRec(int f, int renamingId, Renaming map)
    {
        if (_level[f] >= map.End) return f;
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

    /// <summary>Computes the Shannon cofactor of a function with respect to a single Boolean variable assignment.</summary>
    /// <param name="f">Handle of the live BDD function to restrict.</param>
    /// <param name="variable">Zero-based index of the variable to fix, in <c>[0, VariableCount)</c>.</param>
    /// <param name="value">Boolean constant assigned to <paramref name="variable"/>.</param>
    /// <returns>An unreferenced handle representing <c>f[variable := value]</c>.</returns>
    /// <remarks>
    /// Traverses nodes above <paramref name="variable"/> recursively using the miscellaneous computed table, returning
    /// immediately whenever a node's level is greater than or equal to <paramref name="variable"/> (Bryant, 1986).
    /// Complexity: O(|f|) time and space with an uncolliding computed table.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> is not a live node handle, or <paramref name="variable"/> is outside
    /// <c>[0, VariableCount)</c>.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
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


    /// <summary>
    /// Minimizes the Boolean function <paramref name="f"/> with respect to the care set <paramref name="careSet"/>
    /// using the generalized cofactor (<c>Constrain</c>) operator of Coudert and Madre (1990).
    /// </summary>
    /// <param name="f">Handle of the live BDD function to simplify.</param>
    /// <param name="careSet">
    /// Handle of the live BDD predicate defining the care domain on which the result must agree with
    /// <paramref name="f"/>; assignments where <paramref name="careSet"/> evaluates to <c>false</c> are treated as
    /// don't-cares.
    /// </param>
    /// <returns>
    /// An unreferenced handle representing <c>Constrain(f, careSet)</c>, which evaluates identically to
    /// <paramref name="f"/> on every assignment satisfying <paramref name="careSet"/> (and returns <see cref="False"/>
    /// when <paramref name="careSet"/> is <see cref="False"/>).
    /// </returns>
    /// <remarks>
    /// <para>
    /// Recursively descends along the top variable <c>v</c> of <paramref name="f"/> and <paramref name="careSet"/>:
    /// whenever one cofactor of <paramref name="careSet"/> is <see cref="False"/>, the branch is eliminated and the
    /// result projects onto the non-empty cofactor. Unlike <see cref="Restrict(int, int)"/>, <c>Constrain</c> may
    /// introduce variables from the support of <paramref name="careSet"/> that do not appear in <paramref name="f"/>.
    /// </para>
    /// <para>
    /// Complexity: O(|f| * |careSet|) time and space with an uncolliding computed table.
    /// </para>
    /// <para>
    /// Reference:
    /// O. Coudert and J. C. Madre, "A Unified Framework for the Formal Verification of Sequential Circuits",
    /// Proceedings of the IEEE International Conference on Computer-Aided Design (ICCAD), 126-129, 1990.
    /// doi:10.1109/ICCAD.1990.129859
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> or <paramref name="careSet"/> is not a live node handle.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Constrain(int f, int careSet)
    {
        ValidateNode(f, nameof(f));
        ValidateNode(careSet, nameof(careSet));
        if (careSet == False) return False;
        if (careSet == True || f == False || f == True) return f;
        if (f == careSet) return True;

        var top = _protectTop;
        Push(f);
        Push(careSet);
        try
        {
            return ConstrainRec(f, careSet);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int ConstrainRec(int f, int careSet)
    {
        if (careSet == False) return False;
        if (careSet == True || f == False || f == True) return f;
        if (f == careSet) return True;
        if (_miscCache.TryGet(OpConstrain, f, careSet, 0, out var r)) return r;
        _operationCount++;

        var lf = _level[f];
        var lc = _level[careSet];
        int top, f0, f1, c0, c1;
        if (lf == lc)
        {
            top = lf;
            f0 = _low[f];
            f1 = _high[f];
            c0 = _low[careSet];
            c1 = _high[careSet];
        }
        else if (lf < lc)
        {
            top = lf;
            f0 = _low[f];
            f1 = _high[f];
            c0 = c1 = careSet;
        }
        else
        {
            top = lc;
            f0 = f1 = f;
            c0 = _low[careSet];
            c1 = _high[careSet];
        }

        if (c0 == False)
        {
            r = ConstrainRec(f1, c1);
        }
        else if (c1 == False)
        {
            r = ConstrainRec(f0, c0);
        }
        else
        {
            var low = ConstrainRec(f0, c0);
            Push(low);
            var high = ConstrainRec(f1, c1);
            r = MakeNode(top, low, high);
            _protectTop--;
        }

        _miscCache.Put(OpConstrain, f, careSet, 0, r);
        return r;
    }

    /// <summary>
    /// Minimizes the Boolean function <paramref name="f"/> with respect to the care set <paramref name="careSet"/>
    /// using the <c>Restrict</c> operator of Coudert and Madre (1990), without introducing variables outside the
    /// support of <paramref name="f"/>.
    /// </summary>
    /// <param name="f">Handle of the live BDD function to simplify.</param>
    /// <param name="careSet">
    /// Handle of the live BDD predicate defining the care domain on which the result must agree with
    /// <paramref name="f"/>; assignments where <paramref name="careSet"/> evaluates to <c>false</c> are treated as
    /// don't-cares.
    /// </param>
    /// <returns>
    /// An unreferenced handle representing <c>Restrict(f, careSet)</c>, which evaluates identically to
    /// <paramref name="f"/> on every assignment satisfying <paramref name="careSet"/>, satisfies
    /// <c>supp(Restrict(f, careSet)) &lt;= supp(f)</c>, and returns <see cref="False"/> when
    /// <paramref name="careSet"/> is <see cref="False"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Whenever the top variable of <paramref name="careSet"/> is strictly above the top variable of
    /// <paramref name="f"/>, that variable is existentially quantified out of <paramref name="careSet"/> via
    /// <c>c0 OR c1</c> rather than branching on it. Consequently, <c>Restrict</c> never introduces variables outside
    /// the support of <paramref name="f"/> and is well suited for simplifying symbolic supervisor guards while
    /// eliminating irrelevant component variables.
    /// </para>
    /// <para>
    /// Complexity: Worst-case exponential in the number of variables due to existential projection of care-set
    /// variables, though typically fast and compact in practice.
    /// </para>
    /// <para>
    /// Reference:
    /// O. Coudert and J. C. Madre, "A Unified Framework for the Formal Verification of Sequential Circuits",
    /// Proceedings of the IEEE International Conference on Computer-Aided Design (ICCAD), 126-129, 1990.
    /// doi:10.1109/ICCAD.1990.129859
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> or <paramref name="careSet"/> is not a live node handle.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Restrict(int f, int careSet)
    {
        ValidateNode(f, nameof(f));
        ValidateNode(careSet, nameof(careSet));
        if (careSet == False) return False;
        if (careSet == True || f == False || f == True) return f;
        if (f == careSet) return True;

        var top = _protectTop;
        Push(f);
        Push(careSet);
        try
        {
            return RestrictCareRec(f, careSet);
        }
        finally
        {
            _protectTop = top;
        }
    }

    private int RestrictCareRec(int f, int careSet)
    {
        if (careSet == False) return False;
        if (careSet == True || f == False || f == True) return f;
        if (f == careSet) return True;
        if (_miscCache.TryGet(OpRestrictCare, f, careSet, 0, out var r)) return r;
        _operationCount++;

        var lf = _level[f];
        var lc = _level[careSet];
        if (lc < lf)
        {
            var projected = ApplyRec(OpOr, _low[careSet], _high[careSet]);
            Push(projected);
            r = RestrictCareRec(f, projected);
            _protectTop--;
            _miscCache.Put(OpRestrictCare, f, careSet, 0, r);
            return r;
        }

        var f0 = _low[f];
        var f1 = _high[f];
        var c0 = lc == lf ? _low[careSet] : careSet;
        var c1 = lc == lf ? _high[careSet] : careSet;

        if (c0 == False)
        {
            r = RestrictCareRec(f1, c1);
        }
        else if (c1 == False)
        {
            r = RestrictCareRec(f0, c0);
        }
        else
        {
            var low = RestrictCareRec(f0, c0);
            Push(low);
            var high = RestrictCareRec(f1, c1);
            r = MakeNode(lf, low, high);
            _protectTop--;
        }

        _miscCache.Put(OpRestrictCare, f, careSet, 0, r);
        return r;
    }

    #endregion

    #region Counting, support and inspection

    /// <summary>
    /// Counts the exact number of Boolean assignments to the variables in <paramref name="variables"/> that satisfy
    /// <paramref name="f"/>.
    /// </summary>
    /// <param name="f">Handle of a live BDD node owned by this manager.</param>
    /// <param name="variables">
    /// Distinct variable indices (each in <c>[0, VariableCount)</c>) over which assignments are counted; must be a
    /// superset of the support of <paramref name="f"/>. Order is irrelevant.
    /// </param>
    /// <returns>
    /// The exact count of satisfying assignments as a non-negative <see cref="BigInteger"/> (<c>0</c> for
    /// <see cref="False"/>, and <c>2^variables.Count</c> for <see cref="True"/>).
    /// </returns>
    /// <remarks>
    /// Validates that <paramref name="variables"/> contains no duplicates and covers every variable reachable in
    /// <paramref name="f"/>, computes prefix ranks over the listed variables, and performs memoized bottom-up dynamic
    /// programming over the DAG of <paramref name="f"/> scaling each edge by <c>2^(skipped listed variables)</c>
    /// (Bryant, 1986). Does not allocate BDD nodes or trigger garbage collection.
    /// Complexity: O(<see cref="VariableCount"/> + |<paramref name="variables"/>| + |f|) graph operations (up to
    /// O(|f| * |<paramref name="variables"/>|) bit operations for arbitrary-precision arithmetic) and
    /// O(<see cref="VariableCount"/> + |f|) auxiliary space.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="variables"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="f"/> is not a live node handle, or an element of <paramref name="variables"/> is outside
    /// <c>[0, VariableCount)</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="variables"/> contains duplicate variable indices, or <paramref name="f"/> depends on a variable
    /// not listed in <paramref name="variables"/>.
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

    /// <summary>Counts the distinct non-terminal nodes reachable from <paramref name="f"/>.</summary>
    /// <param name="f">Handle of a live BDD root node owned by this manager.</param>
    /// <returns>The number of non-terminal nodes in the ROBDD rooted at <paramref name="f"/> (<c>0</c> for terminals).</returns>
    /// <remarks>
    /// Performs an iterative depth-first traversal using internal mark and visit scratch buffers, then unmarks all
    /// visited nodes. Does not allocate BDD nodes.
    /// Complexity: O(|f|) time and O(|f|) auxiliary scratch space.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
    public int NodeCount(int f)
    {
        ValidateNode(f, nameof(f));
        _visitCount = 0;
        var count = MarkFrom(f, true);
        UnmarkVisited();
        return count;
    }

    /// <summary>
    /// Counts the distinct non-terminal nodes reachable from any root in <paramref name="roots"/>, counting shared
    /// subgraphs once.
    /// </summary>
    /// <param name="roots">Sequence of live BDD root handles owned by this manager (may be empty).</param>
    /// <returns>
    /// The number of distinct non-terminal nodes in the shared ROBDD rooted at <paramref name="roots"/> (<c>0</c> if
    /// <paramref name="roots"/> is empty or contains only terminals).
    /// </returns>
    /// <remarks>
    /// Validates all handles up front, traverses all reachable non-terminal nodes via iterative depth-first search,
    /// and unmarks visited nodes. Does not allocate BDD nodes.
    /// Complexity: O(r + |DAG|) time and space, where r is the number of roots and |DAG| is the number of distinct
    /// reachable non-terminal nodes.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="roots"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An element of <paramref name="roots"/> is not a live node handle.</exception>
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

    /// <summary>
    /// Builds the positive-literal cube of all variables on which <paramref name="f"/> depends (its support).
    /// </summary>
    /// <param name="f">Handle of a live BDD node owned by this manager.</param>
    /// <returns>
    /// An unreferenced handle representing the support cube, or <see cref="True"/> for constant terminals.
    /// </returns>
    /// <remarks>
    /// Traverses all reachable nodes of <paramref name="f"/> to record their variable levels, then constructs the
    /// positive-literal cube bottom-up. May allocate BDD nodes and trigger garbage collection.
    /// Complexity: O(|f| + <see cref="VariableCount"/>) time and space.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
    /// <exception cref="OutOfMemoryException">
    /// Node allocation required growing the node table beyond maximum capacity (<c>2^30</c> slots) with no free slots.
    /// </exception>
    public int Support(int f) => CubeFromFlags(SupportFlags(f));

    /// <summary>Returns the distinct variables on which <paramref name="f"/> depends, sorted in ascending order.</summary>
    /// <param name="f">Handle of a live BDD node owned by this manager.</param>
    /// <returns>
    /// A newly allocated array (as <see cref="IReadOnlyList{T}"/>) of strictly increasing variable indices in the
    /// support of <paramref name="f"/>, or an empty list for constant terminals.
    /// </returns>
    /// <remarks>
    /// Traverses all reachable nodes of <paramref name="f"/> without allocating BDD nodes.
    /// Complexity: O(|f| + <see cref="VariableCount"/>) time and space.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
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

    /// <summary>Returns the zero-based variable index (level) labeling a BDD node.</summary>
    /// <param name="node">Handle of a live BDD node owned by this manager.</param>
    /// <returns>
    /// The variable index of <paramref name="node"/> in <c>[0, VariableCount)</c>, or <see cref="VariableCount"/> if
    /// <paramref name="node"/> is a terminal.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a live node handle of this manager.</exception>
    public int VariableOf(int node)
    {
        ValidateNode(node, nameof(node));
        return _level[node];
    }

    /// <summary>Returns the low (else, variable = <c>false</c>) child handle of a non-terminal node.</summary>
    /// <param name="node">Handle of a live non-terminal BDD node owned by this manager.</param>
    /// <returns>The live handle of the low child of <paramref name="node"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a live node handle of this manager.</exception>
    /// <exception cref="ArgumentException"><paramref name="node"/> is <see cref="False"/> or <see cref="True"/>.</exception>
    public int Low(int node)
    {
        ValidateNode(node, nameof(node));
        if (node < 2) throw new ArgumentException("Terminal nodes have no children.", nameof(node));
        return _low[node];
    }

    /// <summary>Returns the high (then, variable = <c>true</c>) child handle of a non-terminal node.</summary>
    /// <param name="node">Handle of a live non-terminal BDD node owned by this manager.</param>
    /// <returns>The live handle of the high child of <paramref name="node"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a live node handle of this manager.</exception>
    /// <exception cref="ArgumentException"><paramref name="node"/> is <see cref="False"/> or <see cref="True"/>.</exception>
    public int High(int node)
    {
        ValidateNode(node, nameof(node));
        if (node < 2) throw new ArgumentException("Terminal nodes have no children.", nameof(node));
        return _high[node];
    }

    /// <summary>Determines whether <paramref name="node"/> is one of the terminal handles <see cref="False"/> or <see cref="True"/>.</summary>
    /// <param name="node">Handle of a live BDD node owned by this manager.</param>
    /// <returns><c>true</c> if <paramref name="node"/> is <see cref="False"/> or <see cref="True"/>; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> is not a live node handle of this manager.</exception>
    public bool IsTerminal(int node)
    {
        ValidateNode(node, nameof(node));
        return node < 2;
    }

    /// <summary>Evaluates a Boolean function under the specified variable assignment.</summary>
    /// <param name="f">Handle of a live BDD node owned by this manager.</param>
    /// <param name="assignment">
    /// Boolean values indexed by variable level. Must define every variable index tested along the evaluated root-to-leaf
    /// path (a list of length <see cref="VariableCount"/> is always sufficient).
    /// </param>
    /// <returns>The Boolean value of <paramref name="f"/> under <paramref name="assignment"/>.</returns>
    /// <remarks>
    /// Follows high or low edges iteratively from <paramref name="f"/> to a terminal without allocating nodes or
    /// mutating manager state.
    /// Complexity: O(depth(f)) &lt;= O(<see cref="VariableCount"/>) time and O(1) space.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="assignment"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
    /// <exception cref="ArgumentException">
    /// A variable tested along the evaluation path has an index greater than or equal to
    /// <see cref="IReadOnlyCollection{T}.Count"/> of <paramref name="assignment"/>.
    /// </exception>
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

    /// <summary>Finds one deterministic partial satisfying assignment of <paramref name="f"/>, if any exists.</summary>
    /// <param name="f">Handle of a live BDD node owned by this manager.</param>
    /// <param name="assignment">
    /// When this method returns <c>true</c>, receives a newly allocated array of length <see cref="VariableCount"/>
    /// containing the assigned value for each variable tested along the chosen path to <see cref="True"/> and
    /// <c>null</c> for don't-care variables (all entries are <c>null</c> when <paramref name="f"/> is
    /// <see cref="True"/>); receives <c>null</c> when this method returns <c>false</c>.
    /// </param>
    /// <returns><c>true</c> if <paramref name="f"/> is satisfiable (<paramref name="f"/> != <see cref="False"/>); otherwise <c>false</c>.</returns>
    /// <remarks>
    /// Walks a single path from <paramref name="f"/> to <see cref="True"/>, always preferring the low (<c>false</c>)
    /// branch whenever <see cref="Low"/> is not <see cref="False"/> and taking the high (<c>true</c>) branch
    /// otherwise. Because ROBDDs are reduced, every non-<see cref="False"/> node has a path to <see cref="True"/>.
    /// Complexity: O(<see cref="VariableCount"/>) time and space.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="f"/> is not a live node handle of this manager.</exception>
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

    private sealed class IntArrayEqualityComparer : IEqualityComparer<int[]>
    {
        public static readonly IntArrayEqualityComparer Instance = new IntArrayEqualityComparer();

        public bool Equals(int[] x, int[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < obj.Length; i++)
                    hash = hash * 31 + obj[i];
                return hash;
            }
        }
    }

    private sealed class Renaming
    {
        private readonly int[] _map;
        private readonly int _first;

        public Renaming(int[] map, bool isIdentity, int first = 0)
        {
            _map = map;
            _first = first;
            IsIdentity = isIdentity;
        }

        public int End => _first + _map.Length;

        public int this[int level] => (uint)(level - _first) < (uint)_map.Length ? _map[level - _first] : level;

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
