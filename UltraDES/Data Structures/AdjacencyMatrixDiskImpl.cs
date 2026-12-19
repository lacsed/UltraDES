using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace UltraDES
{
    /// <summary>
    /// Disk-backed adjacency matrix implementation using a <see cref="MemoryMappedFile"/> for secondary storage,
    /// paired with a fixed-capacity in-memory row cache managed by the Clock (second-chance) eviction policy.
    /// </summary>
    /// <remarks>
    /// Stores transitions in a dense row-major <c>int[Length * EventsNum]</c> temporary file initialized to <c>-1</c>
    /// under <see cref="DeterministicFiniteAutomaton.DiskStorageTempPath"/>. Instances hold unmanaged file-mapping
    /// resources and delete their temporary file upon <see cref="Dispose"/> (or finalization). Cache and file access are synchronized.
    /// </remarks>
    internal sealed class AdjacencyMatrixDiskImpl : IAdjacencyMatrixImplementation, IDisposable
    {
        private readonly object _gate = new();
        private readonly string _filePath;
        private readonly MemoryMappedFile _mmf;
        private readonly MemoryMappedViewAccessor _accessor;
        private readonly int _length;
        private readonly CacheSlot[] _cache;
        private readonly Dictionary<int, int> _cacheMap;
        private int _clockHand;
        private readonly int _cacheCapacity;
        private bool _disposed;

        /// <inheritdoc/>
        public int Length => _length;
        /// <inheritdoc/>
        public int EventsNum { get; }

        private struct CacheSlot
        {
            public int StateIndex;
            public int[] Row;
            public bool IsDirty;
            public bool UseFlag;
        }

        /// <summary>
        /// Initializes a new <see cref="AdjacencyMatrixDiskImpl"/> backed by a newly created temporary memory-mapped
        /// file filled with <c>-1</c> (no transition).
        /// </summary>
        /// <param name="states">The number of states (rows) in the matrix.</param>
        /// <param name="eventsNum">The number of events (columns) in the matrix.</param>
        /// <param name="preAllocate">
        /// Ignored by this implementation because the backing dense file is always pre-allocated on disk.
        /// </param>
        /// <param name="cacheCapacity">
        /// The number of state rows held simultaneously in the in-memory Clock cache. Must be positive; defaults to 512.
        /// </param>
        /// <exception cref="IOException">
        /// Thrown if creating, sizing, initializing, or memory-mapping the backing temporary file fails.
        /// </exception>
        /// <exception cref="UnauthorizedAccessException">
        /// Thrown if the process lacks permission to create the temporary directory or file.
        /// </exception>
        /// <remarks>
        /// Allocates and initializes <c>(long)states * eventsNum * sizeof(int)</c> bytes on disk in O(|Q| * |Σ|) time.
        /// </remarks>
        public AdjacencyMatrixDiskImpl(int states, int eventsNum, bool preAllocate = false, int cacheCapacity = 512)
        {
            _length = states;
            EventsNum = eventsNum;
            _cacheCapacity = cacheCapacity;
            _cache = new CacheSlot[_cacheCapacity];
            _cacheMap = new Dictionary<int, int>(_cacheCapacity);
            _clockHand = 0;

            // Initialize cache slots
            for (int i = 0; i < _cacheCapacity; i++)
            {
                _cache[i] = new CacheSlot
                {
                    StateIndex = -1,
                    Row = null,
                    IsDirty = false,
                    UseFlag = false
                };
            }

            // Create temporary file in the configured disk storage path
            var tempPath = DeterministicFiniteAutomaton.DiskStorageTempPath;
            if (!Directory.Exists(tempPath))
            {
                Directory.CreateDirectory(tempPath);
            }

            _filePath = Path.Combine(tempPath, $"UltraDES_AdjMatrix_{Guid.NewGuid():N}.tmp");

            // Calculate file size: states * eventsNum * sizeof(int)
            long fileSize = Math.Max(sizeof(int), (long)states * eventsNum * sizeof(int));

            // Create file and initialize with -1 (no transition)
            using (var fs = new FileStream(_filePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                fs.SetLength(fileSize);

                // Initialize in chunks of 64 KB to avoid memory explosion
                var chunk = new byte[64 * 1024];
                Array.Fill(chunk, byte.MaxValue);
                for (long position = 0; position < fileSize; position += chunk.Length)
                    fs.Write(chunk, 0, (int)Math.Min(chunk.Length, fileSize - position));
            }

            // Open memory-mapped file
            _mmf = MemoryMappedFile.CreateFromFile(_filePath, FileMode.Open, null, fileSize, MemoryMappedFileAccess.ReadWrite);
            _accessor = _mmf.CreateViewAccessor(0, fileSize, MemoryMappedFileAccess.ReadWrite);
        }

        /// <summary>
        /// Gets the destination state index for state <paramref name="s"/> and event <paramref name="e"/>, loading the
        /// state's row into the in-memory cache if necessary.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns>The destination state index, or <c>-1</c> if undefined.</returns>
        /// <remarks>O(1) on a cache hit; O(|Σ|) disk read (plus possible dirty-row flush) on a cache miss.</remarks>
        public int this[int s, int e]
        {
            get
            {
                lock (_gate)
                {
                    var row = LoadRow(s);
                    return row[e];
                }
            }
        }

        /// <summary>
        /// Gets all defined outgoing <c>(event, destination)</c> transitions for state <paramref name="s"/> in
        /// ascending event order.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <returns>
        /// A new list of <c>(e, s)</c> pairs with destination not equal to <c>-1</c>, or an empty list if none exist.
        /// </returns>
        /// <remarks>Scans all <see cref="EventsNum"/> entries in the loaded row in O(|Σ|) time.</remarks>
        public List<(int e, int s)> this[int s]
        {
            get
            {
                lock (_gate)
                {
                    var row = LoadRow(s);
                    var result = new List<(int, int)>();

                    for (int e = 0; e < EventsNum; e++)
                    {
                        if (row[e] != -1)
                        {
                            result.Add((e, row[e]));
                        }
                    }

                    return result;
                }
            }
        }

        /// <summary>
        /// Determines whether state <paramref name="s"/> has an outgoing transition on event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns><c>true</c> if the transition entry is not <c>-1</c>; otherwise, <c>false</c>.</returns>
        public bool HasEvent(int s, int e)
        {
            return this[s, e] != -1;
        }

        /// <summary>
        /// Adds a single deterministic transition from <paramref name="origin"/> on event <paramref name="e"/> to
        /// <paramref name="dest"/>, marking the cached row dirty for deferred write-back.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <param name="dest">The zero-based destination state index.</param>
        /// <exception cref="Exception">
        /// Thrown when <c>(origin, e)</c> already maps to a destination other than <paramref name="dest"/>.
        /// </exception>
        public void Add(int origin, int e, int dest)
        {
            lock (_gate)
            {
                var row = LoadRow(origin, markDirty: true);

                if (row[e] != -1)
                {
                    if (row[e] != dest)
                    {
                        throw new Exception("Automaton is not deterministic.");
                    }
                }
                else
                {
                    row[e] = dest;
                }
            }
        }

        /// <summary>
        /// Adds multiple <c>(event, destination)</c> transitions for state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="values">The array of <c>(event, destination)</c> pairs to insert. Must not be <c>null</c>.</param>
        /// <exception cref="Exception">
        /// Thrown when an event is already mapped to a different destination state.
        /// </exception>
        public void Add(int origin, (int, int)[] values)
        {
            foreach (var (e, dest) in values)
            {
                Add(origin, e, dest);
            }
        }

        /// <summary>
        /// Removes the transition on event <paramref name="e"/> from state <paramref name="origin"/> by writing
        /// <c>-1</c> into the cached row and marking it dirty.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        public void Remove(int origin, int e)
        {
            lock (_gate)
            {
                var row = LoadRow(origin, markDirty: true);
                row[e] = -1;
            }
        }

        /// <summary>
        /// Loads a row (state) from cache or disk.
        /// </summary>
        private int[] LoadRow(int stateIndex, bool markDirty = false)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AdjacencyMatrixDiskImpl));
            // Check if already in cache
            if (_cacheMap.TryGetValue(stateIndex, out int slotIndex))
            {
                _cache[slotIndex].UseFlag = true;
                if (markDirty)
                {
                    _cache[slotIndex].IsDirty = true;
                }
                return _cache[slotIndex].Row;
            }

            // Cache miss: evict using Clock algorithm
            int victimSlot = EvictSlot();

            // Load row from disk
            var row = _cache[victimSlot].Row ?? new int[EventsNum];
            long offset = (long)stateIndex * EventsNum * sizeof(int);

            for (int i = 0; i < EventsNum; i++)
            {
                row[i] = _accessor.ReadInt32(offset + i * sizeof(int));
            }

            // Update cache
            _cache[victimSlot] = new CacheSlot
            {
                StateIndex = stateIndex,
                Row = row,
                IsDirty = markDirty,
                UseFlag = true
            };
            _cacheMap[stateIndex] = victimSlot;

            return row;
        }

        /// <summary>
        /// Evicts a slot using Clock (second chance) algorithm.
        /// </summary>
        private int EvictSlot()
        {
            while (true)
            {
                ref var slot = ref _cache[_clockHand];

                // Empty slot
                if (slot.StateIndex == -1)
                {
                    int victimIndex = _clockHand;
                    _clockHand = (_clockHand + 1) % _cacheCapacity;
                    return victimIndex;
                }

                // Second chance
                if (slot.UseFlag)
                {
                    slot.UseFlag = false;
                    _clockHand = (_clockHand + 1) % _cacheCapacity;
                    continue;
                }

                // Evict this slot
                if (slot.IsDirty)
                {
                    FlushSlot(_clockHand);
                }

                _cacheMap.Remove(slot.StateIndex);
                int victimIndex2 = _clockHand;
                _clockHand = (_clockHand + 1) % _cacheCapacity;
                return victimIndex2;
            }
        }

        /// <summary>
        /// Flushes a dirty slot to disk.
        /// </summary>
        private void FlushSlot(int slotIndex)
        {
            ref var slot = ref _cache[slotIndex];
            if (!slot.IsDirty || slot.Row == null)
            {
                return;
            }

            long offset = (long)slot.StateIndex * EventsNum * sizeof(int);

            for (int i = 0; i < EventsNum; i++)
            {
                _accessor.Write(offset + i * sizeof(int), slot.Row[i]);
            }

            slot.IsDirty = false;
        }

        /// <summary>
        /// Flushes all dirty slots to disk.
        /// </summary>
        private void FlushAll()
        {
            for (int i = 0; i < _cacheCapacity; i++)
            {
                if (_cache[i].IsDirty)
                {
                    FlushSlot(i);
                }
            }
        }

        /// <summary>
        /// Creates a deep copy of this disk-backed matrix in a new temporary memory-mapped file.
        /// </summary>
        /// <returns>
        /// A new <see cref="AdjacencyMatrixDiskImpl"/> containing a complete copy of all transitions.
        /// </returns>
        /// <exception cref="IOException">Thrown if creating or copying the backing temporary file fails.</exception>
        /// <remarks>
        /// Flushes all dirty cache slots first, then copies all <c>Length * EventsNum</c> entries in 64 KB chunks
        /// in O(|Q| * |Σ|) time.
        /// </remarks>
        public IAdjacencyMatrixImplementation Clone()
        {
            lock (_gate)
            {
                // Flush all dirty cache before cloning
                FlushAll();

                var clone = new AdjacencyMatrixDiskImpl(_length, EventsNum, false, _cacheCapacity);

                // Copy file content in chunks
                const int chunkSize = 64 * 1024 / sizeof(int); // 16384 ints
                int[] buffer = new int[chunkSize];
                long totalInts = (long)_length * EventsNum;
                long position = 0;

                while (position < totalInts)
                {
                    int intsToRead = (int)Math.Min(chunkSize, totalInts - position);
                    long byteOffset = position * sizeof(int);

                    for (int i = 0; i < intsToRead; i++)
                    {
                        buffer[i] = _accessor.ReadInt32(byteOffset + i * sizeof(int));
                    }

                    for (int i = 0; i < intsToRead; i++)
                    {
                        clone._accessor.Write(byteOffset + i * sizeof(int), buffer[i]);
                    }

                    position += intsToRead;
                }

                return clone;
            }
        }

        /// <summary>
        /// Flushes all dirty cached rows to the underlying memory-mapped file.
        /// </summary>
        public void TrimExcess()
        {
            lock (_gate) FlushAll();
        }

        /// <summary>
        /// Flushes pending cache writes, releases the memory-mapped file handles, and attempts to delete the backing
        /// temporary file.
        /// </summary>
        /// <remarks>
        /// Safe to call multiple times; subsequent calls are no-ops. Deletion errors are swallowed silently.
        /// </remarks>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;

                FlushAll();
                _accessor?.Dispose();
                _mmf?.Dispose();

                if (File.Exists(_filePath))
                {
                    try
                    {
                        File.Delete(_filePath);
                    }
                    catch
                    {
                        // Ignore deletion errors
                    }
                }

                _disposed = true;
                GC.SuppressFinalize(this);
            }
        }

        /// <summary>
        /// Finalizer to ensure file cleanup.
        /// </summary>
        ~AdjacencyMatrixDiskImpl()
        {
            Dispose();
        }
    }
}
