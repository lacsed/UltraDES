using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES
{
    /// <summary>
    /// Adjacency matrix implementation for alphabets of arbitrary size, pairing a per-state
    /// <see cref="SortedList{TKey, TValue}"/> of transitions with a per-state <see cref="BitArray"/> for O(1) event
    /// membership checks.
    /// </summary>
    [Serializable]
    internal sealed class AdjacencyMatrixBitArrayImpl : IAdjacencyMatrixImplementation, ISortedTransitionRows
    {
        private readonly SortedList<int, int>[] _internal;
        SortedList<int, int> ISortedTransitionRows.Row(int state) => _internal[state];
        private readonly BitArray[] _events; // Each state has a BitArray to mark events

        /// <inheritdoc/>
        public int Length => _internal.Length;
        /// <inheritdoc/>
        public int EventsNum { get; }

        /// <summary>
        /// Initializes a new <see cref="AdjacencyMatrixBitArrayImpl"/> for the specified state and event counts.
        /// </summary>
        /// <param name="states">The number of states (rows).</param>
        /// <param name="eventsNum">The number of events (columns).</param>
        /// <param name="preAllocate">
        /// If <c>true</c>, eagerly allocates the <see cref="SortedList{TKey, TValue}"/> and <see cref="BitArray"/>
        /// for every state; otherwise, allocates rows lazily on first write.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="preAllocate"/> is <c>true</c> and <paramref name="eventsNum"/> is negative.
        /// </exception>
        public AdjacencyMatrixBitArrayImpl(int states, int eventsNum, bool preAllocate = false)
        {
            EventsNum = eventsNum;
            _internal = new SortedList<int, int>[states];
            _events = new BitArray[states];

            if (!preAllocate) return;
            for (int i = 0; i < states; i++)
            {
                _internal[i] = new SortedList<int, int>();
                _events[i] = new BitArray(eventsNum, false);
            }
        }

        /// <summary>
        /// Gets the destination state index for state <paramref name="s"/> and event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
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
        /// Determines in O(1) time whether state <paramref name="s"/> has an outgoing transition on event
        /// <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns><c>true</c> if the corresponding bit is set; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when row <paramref name="s"/> is allocated and <paramref name="e"/> is outside <c>[0, EventsNum)</c>.
        /// </exception>
        public bool HasEvent(int s, int e)
        {
            return _events[s] != null && _events[s][e];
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
            if (_internal[origin] == null)
            {
                _internal[origin] = new SortedList<int, int>(values.Length);
                _events[origin] = new BitArray(EventsNum, false);
            }

            foreach (var tuple in values)
            {
                int e = tuple.Item1;
                int dest = tuple.Item2;

                if (!_events[origin][e])
                {
                    _internal[origin].Add(e, dest);
                    _events[origin][e] = true;
                }
                else
                {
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
        /// <param name="e">The zero-based event index.</param>
        /// <param name="dest">The zero-based destination state index.</param>
        /// <exception cref="Exception">
        /// Thrown when <c>(origin, e)</c> already maps to a destination other than <paramref name="dest"/>.
        /// </exception>
        public void Add(int origin, int e, int dest)
        {
            if (_internal[origin] == null)
            {
                _internal[origin] = new SortedList<int, int>();
                _events[origin] = new BitArray(EventsNum, false);
            }

            if (!_events[origin][e])
            {
                _internal[origin].Add(e, dest);
                _events[origin][e] = true;
            }
            else
            {
                if (_internal[origin][e] != dest)
                    throw new Exception("Automaton is not deterministic.");
            }
        }

        /// <summary>
        /// Removes the transition on event <paramref name="e"/> from state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">
        /// The zero-based origin state index. Its row must have been initialized (via <c>preAllocate</c> or a prior
        /// <see cref="Add(int, int, int)"/>).
        /// </param>
        /// <param name="e">The zero-based event index.</param>
        public void Remove(int origin, int e)
        {
            if (_events[origin] == null) return;
            _events[origin][e] = false;
            _internal[origin]?.Remove(e);
        }

        /// <summary>
        /// Creates a deep copy of this matrix, cloning every allocated <see cref="BitArray"/> and
        /// <see cref="SortedList{TKey, TValue}"/>.
        /// </summary>
        /// <returns>A new <see cref="AdjacencyMatrixBitArrayImpl"/> with identical transitions.</returns>
        /// <remarks>Runs in O(|Q| * (|Σ| / 32) + |δ|) time and space.</remarks>
        public IAdjacencyMatrixImplementation Clone()
        {
            var clone = new AdjacencyMatrixBitArrayImpl(Length, EventsNum);

            for (int i = 0; i < Length; i++)
            {
                if (_events[i] != null) clone._events[i] = (BitArray)_events[i].Clone();

                if (_internal[i] == null) continue;
                clone._internal[i] = new SortedList<int, int>();
                foreach (var kv in _internal[i])
                {
                    clone._internal[i].Add(kv.Key, kv.Value);
                }
            }

            return clone;
        }

        /// <summary>
        /// Calls <see cref="SortedList{TKey, TValue}.TrimExcess"/> on every allocated state row.
        /// </summary>
        public void TrimExcess()
        {
            foreach (var sl in _internal) sl?.TrimExcess();
        }
    }
}
