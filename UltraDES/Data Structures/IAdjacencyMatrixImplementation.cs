using System;
using System.Collections.Generic;

namespace UltraDES
{
    // In-memory backends expose their sorted rows only to build a read-only snapshot.
    internal interface ISortedTransitionRows
    {
        SortedList<int, int> Row(int state);
    }

    /// <summary>
    /// Defines the internal storage contract for the deterministic transition function (adjacency matrix) of a
    /// finite-state automaton indexed by integer state and event IDs.
    /// </summary>
    internal interface IAdjacencyMatrixImplementation
    {
        /// <summary>
        /// Gets the number of states (rows) in the adjacency matrix.
        /// </summary>
        /// <value>The total state count allocated in this matrix.</value>
        int Length { get; }
        /// <summary>
        /// Gets the number of events (columns) in the alphabet supported by this matrix.
        /// </summary>
        /// <value>The alphabet size.</value>
        int EventsNum { get; }

        // Indexer [s, e] => returns the destination, or -1.
        /// <summary>
        /// Gets the destination state index for the transition from state <paramref name="s"/> on event
        /// <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns>The destination state index, or <c>-1</c> if no transition is defined.</returns>
        int this[int s, int e] { get; }

        // Indexer [s] => returns the SortedList (with the <event, destination> pairs).
        /// <summary>
        /// Gets all outgoing transitions from state <paramref name="s"/> as <c>(event, destination)</c> pairs.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <returns>
        /// A newly created list of <c>(e, s)</c> pairs sorted by ascending event index, or an empty list if state
        /// <paramref name="s"/> has no outgoing transitions.
        /// </returns>
        List<(int e, int s)> this[int s] { get; }
        /// <summary>
        /// Determines whether state <paramref name="s"/> has an outgoing transition labeled with event
        /// <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns><c>true</c> if a transition is defined for <c>(s, e)</c>; otherwise, <c>false</c>.</returns>
        bool HasEvent(int s, int e);

        /// <summary>
        /// Adds a batch of <c>(event, destination)</c> transitions originating at state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="values">An array of <c>(event, destination)</c> pairs to insert. Must not be <c>null</c>.</param>
        /// <exception cref="Exception">
        /// Thrown when an event is already mapped to a different destination state (violating determinism).
        /// </exception>
        void Add(int origin, (int, int)[] values);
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
        void Add(int origin, int e, int dest);
        /// <summary>
        /// Removes the outgoing transition on event <paramref name="e"/> from state <paramref name="origin"/>, if any.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        void Remove(int origin, int e);

        /// <summary>
        /// Creates an independent copy of this adjacency matrix implementation.
        /// </summary>
        /// <returns>A new <see cref="IAdjacencyMatrixImplementation"/> containing the same transitions.</returns>
        IAdjacencyMatrixImplementation Clone();
        /// <summary>
        /// Releases unused capacity or flushes pending buffers in the underlying storage representation.
        /// </summary>
        void TrimExcess();
    }
}
