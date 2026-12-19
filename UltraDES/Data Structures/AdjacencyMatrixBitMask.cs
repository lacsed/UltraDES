using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES
{
    /// <summary>
    /// Adjacency matrix implementation for alphabets of up to 64 events, pairing a per-state
    /// <see cref="SortedList{TKey, TValue}"/> of transitions with a 64-bit <see cref="ulong"/> event bitmask for O(1)
    /// membership tests.
    /// </summary>
    [Serializable]
    internal sealed class AdjacencyMatrixBitMask : IAdjacencyMatrixImplementation, ISortedTransitionRows
    {
        // Each state has a SortedList<event, destination>
        private readonly SortedList<int, int>[] _internal;
        SortedList<int, int> ISortedTransitionRows.Row(int state) => _internal[state];

        // Each state has a 'ulong' with marked bits indicating which events exist
        private readonly ulong[] _eventMask;

        /// <inheritdoc/>
        public int Length => _internal.Length;
        /// <inheritdoc/>
        public int EventsNum { get; }

        /// <summary>
        /// Initializes a new <see cref="AdjacencyMatrixBitMask"/> for the specified state and event counts.
        /// </summary>
        /// <param name="states">The number of states (rows).</param>
        /// <param name="eventsNum">The number of events (columns); must not exceed 64.</param>
        /// <param name="preAllocate">
        /// If <c>true</c>, eagerly allocates a <see cref="SortedList{TKey, TValue}"/> for every state; otherwise,
        /// allocates rows lazily on first write.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="eventsNum"/> is greater than 64.</exception>
        public AdjacencyMatrixBitMask(int states, int eventsNum, bool preAllocate = false)
        {
            if (eventsNum > 64)
                throw new ArgumentException("This implementation only supports up to 64 events.", nameof(eventsNum));

            EventsNum = eventsNum;
            _internal = new SortedList<int, int>[states];
            _eventMask = new ulong[states];

            if (preAllocate)
            {
                for (int i = 0; i < states; i++)
                {
                    _internal[i] = new SortedList<int, int>();
                    _eventMask[i] = 0UL;
                }
            }
        }

        /// <summary>
        /// Gets the destination state index for state <paramref name="s"/> and event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index (in <c>[0, 63]</c>).</param>
        /// <returns>The destination state index, or <c>-1</c> if undefined.</returns>
        /// <remarks>Runs in O(1) time on a miss and O(log d) time on a hit, where d is the out-degree of <paramref name="s"/>.</remarks>
        public int this[int s, int e]
            => HasEvent(s, e) ? _internal[s][e] : -1;

        /// <summary>
        /// Gets all outgoing <c>(event, destination)</c> transitions for state <paramref name="s"/> in ascending event
        /// order.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <returns>A new list of transitions, or an empty list if state <paramref name="s"/> has no transitions.</returns>
        public List<(int, int)> this[int s] => _internal[s] == null
            ? new List<(int, int)>()
            : _internal[s].Select(kvp => (kvp.Key, kvp.Value)).ToList();

        /// <summary>
        /// Determines in O(1) time via bitmask lookup whether state <paramref name="s"/> has an outgoing transition on
        /// event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index (in <c>[0, 63]</c>).</param>
        /// <returns><c>true</c> if bit <paramref name="e"/> is set in the mask for <paramref name="s"/>; otherwise, <c>false</c>.</returns>
        public bool HasEvent(int s, int e)
        {
            // Checks whether bit 'e' is marked for state 's'
            ulong mask = 1UL << e;
            return (_eventMask[s] & mask) != 0;
        }

        /// <summary>
        /// Adds multiple <c>(event, destination)</c> transitions originating at state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="values">The array of <c>(event, destination)</c> pairs to insert. Must not be <c>null</c>.</param>
        /// <exception cref="Exception">
        /// Thrown when an event is already mapped to a different destination state.
        /// </exception>
        public void Add(int origin, (int, int)[] values)
        {
            // Creates the row if it has not been allocated yet
            if (_internal[origin] == null)
            {
                _internal[origin] = new SortedList<int, int>(values.Length);
                _eventMask[origin] = 0UL;
            }

            foreach (var tuple in values)
            {
                int e = tuple.Item1;
                int dest = tuple.Item2;
                ulong mask = 1UL << e;

                if ((_eventMask[origin] & mask) == 0UL)
                {
                    _internal[origin].Add(e, dest);
                    _eventMask[origin] |= mask;
                }
                else
                {
                    // If it already exists, checks determinism
                    if (_internal[origin][e] != dest)
                        throw new Exception("Automaton is not deterministic.");
                }
            }
        }

        /// <summary>
        /// Adds a single deterministic transition from <paramref name="origin"/> on event <paramref name="e"/> to
        /// <paramref name="dest"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index (in <c>[0, 63]</c>).</param>
        /// <param name="dest">The zero-based destination state index.</param>
        /// <exception cref="Exception">
        /// Thrown when <c>(origin, e)</c> already maps to a destination other than <paramref name="dest"/>.
        /// </exception>
        public void Add(int origin, int e, int dest)
        {
            // Creates the row if it has not been allocated yet
            if (_internal[origin] == null)
            {
                _internal[origin] = new SortedList<int, int>();
                _eventMask[origin] = 0UL;
            }

            ulong mask = 1UL << e;
            if ((_eventMask[origin] & mask) == 0UL)
            {
                _internal[origin].Add(e, dest);
                _eventMask[origin] |= mask;
            }
            else
            {
                if (_internal[origin][e] != dest)
                    throw new Exception("Automaton is not deterministic.");
            }
        }

        /// <summary>
        /// Removes the transition on event <paramref name="e"/> from state <paramref name="origin"/> and clears its
        /// bit in the event mask.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index (in <c>[0, 63]</c>).</param>
        public void Remove(int origin, int e)
        {
            if (_internal[origin] != null)
            {
                _internal[origin].Remove(e);
            }

            ulong mask = 1UL << e;
            _eventMask[origin] &= ~mask;
        }

        /// <summary>
        /// Creates a deep copy of this matrix, duplicating all bitmasks and allocated
        /// <see cref="SortedList{TKey, TValue}"/> rows.
        /// </summary>
        /// <returns>A new <see cref="AdjacencyMatrixBitMask"/> with identical transitions.</returns>
        /// <remarks>Runs in O(|Q| + |δ|) time and space.</remarks>
        public IAdjacencyMatrixImplementation Clone()
        {
            var clone = new AdjacencyMatrixBitMask(Length, EventsNum);
            for (int i = 0; i < Length; i++)
            {
                // Clones the bitmask
                clone._eventMask[i] = _eventMask[i];
                if (_internal[i] != null)
                {
                    // Creates a new SortedList and copies values
                    clone._internal[i] = new SortedList<int, int>();
                    foreach (var kv in _internal[i])
                    {
                        clone._internal[i].Add(kv.Key, kv.Value);
                    }
                }
            }

            return clone;
        }

        /// <summary>
        /// Calls <see cref="SortedList{TKey, TValue}.TrimExcess"/> on every allocated state row.
        /// </summary>
        public void TrimExcess()
        {
            // Calls TrimExcess for each SortedList
            // (if it is too large, evaluate whether parallelization makes sense)
            foreach (var sl in _internal)
            {
                sl?.TrimExcess();
            }
        }

    }
}
