using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES
{
    /// <summary>
    /// Symbolic adjacency matrix implementation backed by one <see cref="MTBDD"/> per state mapping binary-encoded
    /// event indices to destination state indices (with <c>-1</c> denoting an undefined transition).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each event index is encoded using <c>ceil(log2(EventsNum))</c> decision variables. Because <see cref="MTBDD"/>
    /// nodes are canonicalized and immutable via <see cref="MTBDDManager"/>, identical transition subfunctions are
    /// shared across states and cloning shares root references in O(|Q|) time.
    /// </para>
    /// <para>
    /// Reference: R. E. Bryant, "Graph-Based Algorithms for Boolean Function Manipulation", IEEE Transactions on
    /// Computers C-35(8), 677-691, 1986. doi:10.1109/TC.1986.1676819
    /// </para>
    /// </remarks>
    [Serializable]
    internal sealed class AdjacencyMatrixBDDImpl : IAdjacencyMatrixImplementation
    {
        private readonly MTBDD[] _stateFunctions;
        /// <inheritdoc/>
        public int Length { get; }
        /// <inheritdoc/>
        public int EventsNum { get; }
        private readonly int numVars; // Number of bits used to represent eventsNum.

        /// <summary>
        /// Initializes a new <see cref="AdjacencyMatrixBDDImpl"/> for the given state and event counts.
        /// </summary>
        /// <param name="states">The number of states (rows).</param>
        /// <param name="eventsNum">The number of events (columns).</param>
        /// <param name="preAllocate">
        /// If <c>true</c>, initializes every state slot to the canonical <c>-1</c> terminal <see cref="MTBDD"/>;
        /// otherwise, leaves slots <c>null</c> until first accessed.
        /// </param>
        public AdjacencyMatrixBDDImpl(int states, int eventsNum, bool preAllocate = false)
        {
            Length = states;
            EventsNum = eventsNum;
            numVars = (int)Math.Ceiling(Math.Log(eventsNum, 2));

            _stateFunctions = new MTBDD[states];

            if (preAllocate)
            {
                for (int i = 0; i < states; i++)
                {
                    // All terminals initially -1.
                    _stateFunctions[i] = MTBDD.FullTree(0, numVars, -1);
                }
            }
        }

        /// <summary>
        /// Gets the destination state index for state <paramref name="s"/> and event <paramref name="e"/> by
        /// evaluating the state's <see cref="MTBDD"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns>The destination state index, or <c>-1</c> if undefined.</returns>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown when <paramref name="s"/> is outside <c>[0, Length)</c> or <paramref name="e"/> is outside
        /// <c>[0, EventsNum)</c>.
        /// </exception>
        /// <remarks>
        /// Lazily initializes an empty row to the <c>-1</c> terminal and evaluates the decision diagram in
        /// O(log |Σ|) worst-case time.
        /// </remarks>
        public int this[int s, int e]
        {
            get
            {
                if (s < 0 || s >= Length || e < 0 || e >= EventsNum)
                    throw new IndexOutOfRangeException();

                // Creates it if it does not exist yet
                _stateFunctions[s] ??= MTBDD.FullTree(0, numVars, -1);
                // Evaluates
                return _stateFunctions[s].Evaluate(e, numVars);
            }
        }

        /// <summary>
        /// Gets all defined outgoing <c>(event, destination)</c> transitions for state <paramref name="s"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <returns>
        /// A new list of <c>(e, s)</c> pairs with destination not equal to <c>-1</c>, ordered by ascending event index.
        /// </returns>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown when <paramref name="s"/> is outside <c>[0, Length)</c>.
        /// </exception>
        public List<(int e, int s)> this[int s]
        {
            get
            {
                var transitions = new List<(int e, int s)>();
                if (s < 0 || s >= Length)
                    throw new IndexOutOfRangeException();

                var func = _stateFunctions[s] ?? MTBDD.FullTree(0, numVars, -1);
                func.CollectNonDefault(0, numVars, EventsNum, -1, transitions);
                return transitions;
            }
        }


        /// <summary>
        /// Determines whether state <paramref name="s"/> has an outgoing transition on event <paramref name="e"/>.
        /// </summary>
        /// <param name="s">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <returns><c>true</c> if a transition is defined for <c>(s, e)</c>; otherwise, <c>false</c>.</returns>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown when <paramref name="s"/> is outside <c>[0, Length)</c> or <paramref name="e"/> is outside
        /// <c>[0, EventsNum)</c>.
        /// </exception>
        /// <remarks>Runs in O(log |Σ|) worst-case time without mutating unallocated rows.</remarks>
        public bool HasEvent(int s, int e)
        {
            if (s < 0 || s >= Length || e < 0 || e >= EventsNum)
                throw new IndexOutOfRangeException();

            return _stateFunctions[s] != null && _stateFunctions[s].Evaluate(e, numVars) != -1;
        }

        /// <summary>
        /// Adds a deterministic transition from <paramref name="origin"/> on event <paramref name="e"/> to
        /// <paramref name="dest"/> by functionally updating the state's <see cref="MTBDD"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <param name="dest">The zero-based destination state index.</param>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown when <paramref name="origin"/> is outside <c>[0, Length)</c> or <paramref name="e"/> is outside
        /// <c>[0, EventsNum)</c>.
        /// </exception>
        /// <exception cref="Exception">
        /// Thrown when <c>(origin, e)</c> already maps to a destination other than <paramref name="dest"/>.
        /// </exception>
        /// <remarks>Runs in O(log |Σ|) worst-case time.</remarks>
        public void Add(int origin, int e, int dest)
        {
            if (origin < 0 || origin >= Length || e < 0 || e >= EventsNum)
                throw new IndexOutOfRangeException();

            _stateFunctions[origin] ??= MTBDD.FullTree(0, numVars, -1);

            var current = _stateFunctions[origin].Evaluate(e, numVars);
            if (current == -1)
            {
                // update
                _stateFunctions[origin] = _stateFunctions[origin].Update(e, dest, 0, numVars);
            }
            else if (current != dest)
            {
                throw new Exception("Automaton is not deterministic.");
            }
        }

        /// <summary>
        /// Adds a batch of <c>(event, destination)</c> transitions for state <paramref name="origin"/>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="values">The array of <c>(event, destination)</c> pairs to insert. Must not be <c>null</c>.</param>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown when <paramref name="origin"/> is outside <c>[0, Length)</c> or any event index in
        /// <paramref name="values"/> is outside <c>[0, EventsNum)</c>.
        /// </exception>
        /// <exception cref="Exception">
        /// Thrown when an event is mapped to two conflicting destination states.
        /// </exception>
        /// <remarks>
        /// When the row has not yet been initialized, builds the reduced sparse <see cref="MTBDD"/> directly in
        /// O(k log |Σ|) time where <c>k = values.Length</c>; otherwise updates the existing diagram element by element.
        /// </remarks>
        public void Add(int origin, (int, int)[] values)
        {
            if (origin < 0 || origin >= Length)
                throw new IndexOutOfRangeException();

            if (_stateFunctions[origin] != null)
            {
                foreach (var tuple in values)
                    Add(origin, tuple.Item1, tuple.Item2);

                return;
            }

            var transitions = new Dictionary<int, int>(values.Length);
            foreach (var (e, dest) in values)
            {
                if (e < 0 || e >= EventsNum)
                    throw new IndexOutOfRangeException();

                if (transitions.TryGetValue(e, out var current))
                {
                    if (current != dest)
                        throw new Exception("Automaton is not deterministic.");
                }
                else
                {
                    transitions.Add(e, dest);
                }
            }

            _stateFunctions[origin] = BuildSparseTree(transitions.Select(kvp => (kvp.Key, kvp.Value)).ToList(), 0);
        }

        private MTBDD BuildSparseTree(List<(int e, int dest)> values, int level)
        {
            if (values.Count == 0)
                return MTBDD.Terminal(-1);

            if (level == numVars)
                return MTBDD.Terminal(values[0].dest);

            var low = new List<(int e, int dest)>();
            var high = new List<(int e, int dest)>();

            foreach (var value in values)
            {
                var bit = (value.e >> (numVars - 1 - level)) & 1;
                if (bit == 0)
                    low.Add(value);
                else
                    high.Add(value);
            }

            return MTBDD.Node(level, BuildSparseTree(low, level + 1), BuildSparseTree(high, level + 1));
        }

        /// <summary>
        /// Removes the transition on event <paramref name="e"/> from state <paramref name="origin"/> by resetting its
        /// mapping in the state's <see cref="MTBDD"/> to <c>-1</c>.
        /// </summary>
        /// <param name="origin">The zero-based origin state index.</param>
        /// <param name="e">The zero-based event index.</param>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown when <paramref name="origin"/> is outside <c>[0, Length)</c> or <paramref name="e"/> is outside
        /// <c>[0, EventsNum)</c>.
        /// </exception>
        /// <remarks>Runs in O(log |Σ|) worst-case time.</remarks>
        public void Remove(int origin, int e)
        {
            if (origin < 0 || origin >= Length || e < 0 || e >= EventsNum)
                throw new IndexOutOfRangeException();

            if (_stateFunctions[origin] == null)
                return;

            // Sets the entry back to -1.
            _stateFunctions[origin] = _stateFunctions[origin].Update(e, -1, 0, numVars);
        }

        /// <summary>
        /// Creates a copy of this matrix by sharing the immutable <see cref="MTBDD"/> root references for each state.
        /// </summary>
        /// <returns>A new <see cref="AdjacencyMatrixBDDImpl"/> representing the same transitions.</returns>
        /// <remarks>Runs in O(|Q|) time and O(|Q|) auxiliary space.</remarks>
        public IAdjacencyMatrixImplementation Clone()
        {
            var clone = new AdjacencyMatrixBDDImpl(Length, EventsNum);
            for (int i = 0; i < Length; i++)
            {
                // MTBDD is immutable, so we can share the same reference
                clone._stateFunctions[i] = _stateFunctions[i];
            }
            return clone;
        }

        /// <summary>
        /// No-op for the BDD backend because <see cref="MTBDD"/> nodes are already canonicalized in the unique table.
        /// </summary>
        public void TrimExcess()
        {
            // If desired, we could try to reorder variables or
            // force additional minimizations. For now, nothing is done.
        }
    }
}
