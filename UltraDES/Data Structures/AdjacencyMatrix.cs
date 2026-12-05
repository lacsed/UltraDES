using System;
using System.Collections.Generic;

namespace UltraDES
{

    /// <summary>
    /// Facade over interchangeable <see cref="IAdjacencyMatrixImplementation"/> backends storing a deterministic
    /// automaton's transition function over integer-indexed states and events.
    /// </summary>
    /// <remarks>
    /// Selects a concrete backend automatically based on <see cref="DeterministicFiniteAutomaton.UseDiskStorage"/>,
    /// the <c>ULTRADES_ADJACENCY_MATRIX_IMPL</c> environment variable, or the alphabet size.
    /// </remarks>
    [Serializable]
    internal sealed class AdjacencyMatrix
    {
        // Keeps a reference to the selected implementation
        private readonly IAdjacencyMatrixImplementation _impl;

        /// <summary>
        /// Initializes a new <see cref="AdjacencyMatrix"/> for the specified state count and alphabet size, choosing
        /// the backing implementation automatically or according to configuration.
        /// </summary>
        /// <param name="states">The number of states (rows) in the matrix.</param>
        /// <param name="eventsNum">The number of events (columns) in the alphabet.</param>
        /// <param name="preAllocate">
        /// If <c>true</c>, eagerly initializes per-state storage containers where supported by the chosen backend;
        /// otherwise, allocates rows lazily on first write.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when the <c>ULTRADES_ADJACENCY_MATRIX_IMPL</c> environment variable specifies an unknown backend
        /// name or a bitmask backend whose bit width is smaller than <paramref name="eventsNum"/>.
        /// </exception>
        /// <remarks>
        /// Backend selection priority: (1) <see cref="DeterministicFiniteAutomaton.UseDiskStorage"/> forces
        /// <see cref="AdjacencyMatrixDiskImpl"/>; (2) the <c>ULTRADES_ADJACENCY_MATRIX_IMPL</c> environment variable
        /// accepts <c>Auto</c>, <c>USHORT</c> (&lt;= 16 events), <c>UINT</c> (&lt;= 32 events), <c>BITMASK</c>
        /// (&lt;= 64 events), <c>BDD</c>, <c>BITARRAY</c>, <c>BOOLARRAY</c>, or <c>DISK</c>; (3) default auto-selection
        /// chooses <see cref="AdjacencyMatrixUShortImpl"/> for &lt;= 16 events, <see cref="AdjacencyMatrixUIntImpl"/>
        /// for &lt;= 32 events, <see cref="AdjacencyMatrixBitMask"/> for &lt;= 64 events, and
        /// <see cref="AdjacencyMatrixBitArrayImpl"/> otherwise.
        /// </remarks>
        public AdjacencyMatrix(int states, int eventsNum, bool preAllocate = false)
        {
            _impl = CreateImplementation(states, eventsNum, preAllocate);
            //_impl = new AdjacencyMatrixBDDImpl(states, eventsNum, preAllocate);
            //_impl = new AdjacencyMatrixBitArrayImpl(states, eventsNum, preAllocate);
        }

        private static IAdjacencyMatrixImplementation CreateImplementation(int states, int eventsNum, bool preAllocate)
        {
            // Static flag on DFA takes highest priority
            if (DeterministicFiniteAutomaton.UseDiskStorage)
                return new AdjacencyMatrixDiskImpl(states, eventsNum, preAllocate);

            var requestedImplementation = Environment.GetEnvironmentVariable("ULTRADES_ADJACENCY_MATRIX_IMPL");

            if (!string.IsNullOrWhiteSpace(requestedImplementation)
                && !requestedImplementation.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            {
                return requestedImplementation.ToUpperInvariant() switch
                {
                    "USHORT" when eventsNum <= 16 => new AdjacencyMatrixUShortImpl(states, eventsNum, preAllocate),
                    "UINT" when eventsNum <= 32 => new AdjacencyMatrixUIntImpl(states, eventsNum, preAllocate),
                    "BITMASK" when eventsNum <= 64 => new AdjacencyMatrixBitMask(states, eventsNum, preAllocate),
                    "BDD" => new AdjacencyMatrixBDDImpl(states, eventsNum, preAllocate),
                    "BITARRAY" => new AdjacencyMatrixBitArrayImpl(states, eventsNum, preAllocate),
                    "BOOLARRAY" => new AdjacencyMatrixBoolArrayImpl(states, eventsNum, preAllocate),
                    "DISK" => new AdjacencyMatrixDiskImpl(states, eventsNum, preAllocate),
                    _ => throw new ArgumentException(
                        $"Unsupported adjacency matrix implementation '{requestedImplementation}' for {eventsNum} events.",
                        nameof(requestedImplementation))
                };
            }

            return eventsNum switch
            {
                <= 16 => new AdjacencyMatrixUShortImpl(states, eventsNum, preAllocate),
                <= 32 => new AdjacencyMatrixUIntImpl(states, eventsNum, preAllocate),
                <= 64 => new AdjacencyMatrixBitMask(states, eventsNum, preAllocate),
                _ => new AdjacencyMatrixBitArrayImpl(states, eventsNum, preAllocate)
            };
        }

        // Constructor used internally for cloning:
        private AdjacencyMatrix(IAdjacencyMatrixImplementation impl) => _impl = impl;

        /// <summary>
        /// Gets the number of states (rows) in this adjacency matrix.
        /// </summary>
        /// <value>The state count managed by the underlying implementation.</value>
        public int Length => _impl.Length;

        /// <summary>
        /// Gets the destination state index for state <paramref name="s"/> and event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns>The destination state index, or <c>-1</c> if no transition is defined.</returns>
        public int this[int s, int e] => _impl[s, e];

        /// <summary>
        /// Attempts to look up the destination state for state <paramref name="s"/> and event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <param name="value">
        /// When this method returns, contains the destination state index if defined, or <c>-1</c> otherwise.
        /// </param>
        /// <returns><c>true</c> if a transition exists for <c>(s, e)</c>; otherwise, <c>false</c>.</returns>
        public bool TryGet(int s, int e, out int value)
        {
            value = this[s, e];
            return value != -1;
        }

        /// <summary>
        /// Gets all outgoing <c>(event, destination)</c> transitions for state <paramref name="s"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <returns>
        /// A new list of <c>(e, s)</c> pairs ordered by event index, or an empty list if state <paramref name="s"/>
        /// has no outgoing transitions.
        /// </returns>
        public List<(int e, int s)> this[int s] => _impl[s];

        /// <summary>
        /// Determines whether state <paramref name="s"/> has an outgoing transition on event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns><c>true</c> if a transition is defined for <c>(s, e)</c>; otherwise, <c>false</c>.</returns>
        public bool HasEvent(int s, int e) => _impl.HasEvent(s, e);

        /// <summary>
        /// Adds multiple <c>(event, destination)</c> transitions originating from state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="values">The array of <c>(event, destination)</c> transition pairs to insert.</param>
        /// <exception cref="Exception">
        /// Thrown when an event is already mapped to a different destination state.
        /// </exception>
        public void Add(int origin, (int, int)[] values) => _impl.Add(origin, values);

        /// <summary>
        /// Adds a single transition from <paramref name="origin"/> on event <paramref name="e"/> to
        /// <paramref name="dest"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <param name="dest">The zero-based destination state index.</param>
        /// <exception cref="Exception">
        /// Thrown when <c>(origin, e)</c> already maps to a different destination state.
        /// </exception>
        public void Add(int origin, int e, int dest) => _impl.Add(origin, e, dest);

        /// <summary>
        /// Removes the transition on event <paramref name="e"/> from state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        public void Remove(int origin, int e) => _impl.Remove(origin, e);

        /// <summary>
        /// Creates a deep copy of this adjacency matrix and its underlying backend.
        /// </summary>
        /// <returns>A new <see cref="AdjacencyMatrix"/> containing the same transitions.</returns>
        public AdjacencyMatrix Clone()
        {
            var clonedImpl = _impl.Clone();
            return new AdjacencyMatrix(clonedImpl);
        }

        /// <summary>
        /// Trims excess allocated capacity (or flushes pending writes on disk-backed storage) in the underlying
        /// backend.
        /// </summary>
        public void TrimExcess() => _impl.TrimExcess();
    }
}
