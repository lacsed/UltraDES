using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UltraDES
{
    /// <summary>
    /// Composite lookup key <c>(Variable, Low, High)</c> used to canonicalize internal <see cref="MTBDD"/> nodes in
    /// the <see cref="MTBDDManager"/> unique table.
    /// </summary>
    /// <param name="variable">The decision variable index (level) of the internal node.</param>
    /// <param name="low">The low (0-branch) child node.</param>
    /// <param name="high">The high (1-branch) child node.</param>
    [Serializable]
    internal readonly struct NodeKey(int variable, MTBDD low, MTBDD high) : IEquatable<NodeKey>
    {
        /// <summary>
        /// The decision variable index (level) of the internal node.
        /// </summary>
        public readonly int Variable = variable;
        /// <summary>
        /// The low (0-branch) child <see cref="MTBDD"/> node.
        /// </summary>
        public readonly MTBDD Low = low;
        /// <summary>
        /// The high (1-branch) child <see cref="MTBDD"/> node.
        /// </summary>
        public readonly MTBDD High = high;

        /// <summary>
        /// Determines whether this key matches <paramref name="other"/> in variable index and both child references.
        /// </summary>
        /// <param name="other">The key to compare with this instance.</param>
        /// <returns><c>true</c> if <see cref="Variable"/>, <see cref="Low"/>, and <see cref="High"/> are equal; otherwise, <c>false</c>.</returns>
        public bool Equals(NodeKey other)
        {
            return Variable == other.Variable
                && Low == other.Low
                && High == other.High;
        }

        /// <summary>
        /// Determines whether the specified object is a <see cref="NodeKey"/> equal to this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this key, or <c>null</c>.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> is a matching <see cref="NodeKey"/>; otherwise, <c>false</c>.</returns>
        public override bool Equals(object obj) => obj is NodeKey nk && Equals(nk);

        /// <summary>
        /// Returns a combined hash code for <see cref="Variable"/>, <see cref="Low"/>, and <see cref="High"/>.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this node key.</returns>
        public override int GetHashCode()
        {
            // Combine the hashes (HashCode.Combine is available in .NET Standard 2.1+).
            return HashCode.Combine(Variable, Low, High);
        }
    }

    /// <summary>
    /// Thread-safe global unique-table manager responsible for interning and reducing <see cref="MTBDD"/> nodes.
    /// </summary>
    /// <remarks>
    /// Maintains separate <see cref="ConcurrentDictionary{TKey, TValue}"/> tables for terminal values and internal
    /// decision nodes so that structurally identical reduced subgraphs share a single canonical instance.
    /// </remarks>
    internal sealed class MTBDDManager
    {
        // Table for internal nodes (variable != -1).
        private readonly ConcurrentDictionary<NodeKey, MTBDD> _uniqueTable = new();

        // Table for terminal nodes.
        private readonly ConcurrentDictionary<int, MTBDD> _terminals = new();

        // Singleton manager instance.
        /// <summary>
        /// Gets the process-wide singleton <see cref="MTBDDManager"/> instance.
        /// </summary>
        /// <value>The global <see cref="MTBDDManager"/>.</value>
        public static MTBDDManager Instance { get; } = new();

        private MTBDDManager() { }

        /// <summary>
        /// Returns the canonical terminal <see cref="MTBDD"/> node for <paramref name="value"/>, creating and caching
        /// it if it does not yet exist.
        /// </summary>
        /// <param name="value">The integer terminal value to intern.</param>
        /// <returns>The canonical terminal <see cref="MTBDD"/> node representing <paramref name="value"/>.</returns>
        public MTBDD Terminal(int value)
        {
            // If many different integer values were possible, it might be more efficient
            // to create nodes without caching. Here, however, terminals are cached anyway.
            return _terminals.GetOrAdd(value, v => new MTBDD(v));
        }

        /// <summary>
        /// Returns the canonical reduced <see cref="MTBDD"/> node for <c>(variable, low, high)</c>.
        /// </summary>
        /// <param name="variable">The decision variable index (level).</param>
        /// <param name="low">The low (0-branch) child node. Must not be <c>null</c>.</param>
        /// <param name="high">The high (1-branch) child node. Must not be <c>null</c>.</param>
        /// <returns>
        /// <paramref name="low"/> if <paramref name="low"/> and <paramref name="high"/> are the same reference or
        /// terminals with identical values (redundancy elimination); otherwise, the unique interned internal node for
        /// <c>(variable, low, high)</c>.
        /// </returns>
        public MTBDD Node(int variable, MTBDD low, MTBDD high)
        {
            // Apply reduction.
            if (ReferenceEquals(low, high))
                return low;
            if (low.IsTerminal && high.IsTerminal && low.Value == high.Value)
                return low;

            // General case: look up the unique table.
            var key = new NodeKey(variable, low, high);
            return _uniqueTable.GetOrAdd(key, k => new MTBDD(k.Variable, k.Low, k.High));
        }
    }

    /// <summary>
    /// Represents an immutable node in a reduced, canonicalized Multi-Terminal Binary Decision Diagram (MTBDD)
    /// mapping binary-encoded integer keys to integer terminal values.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nodes created through <see cref="Terminal(int)"/> and <see cref="Node(int, MTBDD, MTBDD)"/> are interned and
    /// reduced by <see cref="MTBDDManager.Instance"/>, enabling O(1) structural equality checks via reference
    /// equality and sharing of identical subfunctions across states in <see cref="AdjacencyMatrixBDDImpl"/>.
    /// </para>
    /// <para>
    /// Reference: R. E. Bryant, "Graph-Based Algorithms for Boolean Function Manipulation", IEEE Transactions on
    /// Computers C-35(8), 677-691, 1986. doi:10.1109/TC.1986.1676819
    /// </para>
    /// </remarks>
    [Serializable]
    internal sealed class MTBDD
    {
        #region Campos
        /// <summary>
        /// Gets a value indicating whether this node is a terminal (leaf) node.
        /// </summary>
        /// <value><c>true</c> for a terminal node; <c>false</c> for an internal decision node.</value>
        public bool IsTerminal { get; }
        /// <summary>
        /// Gets the integer value stored at this terminal node (meaningful only when <see cref="IsTerminal"/> is
        /// <c>true</c>).
        /// </summary>
        /// <value>The terminal integer value, or <c>0</c> for internal nodes.</value>
        public int Value { get; }       // Value, if terminal.
        /// <summary>
        /// Gets the zero-based decision variable index tested at this internal node (meaningful only when
        /// <see cref="IsTerminal"/> is <c>false</c>).
        /// </summary>
        /// <value>The bit-level variable index, where <c>0</c> is the most significant bit.</value>
        public int Variable { get; }    // Variable index, if non-terminal.
        /// <summary>
        /// Gets the child node followed when the tested bit at <see cref="Variable"/> is <c>0</c>.
        /// </summary>
        /// <value>The low-branch <see cref="MTBDD"/> node, or <c>null</c> for terminal nodes.</value>
        public MTBDD Low { get; }
        /// <summary>
        /// Gets the child node followed when the tested bit at <see cref="Variable"/> is <c>1</c>.
        /// </summary>
        /// <value>The high-branch <see cref="MTBDD"/> node, or <c>null</c> for terminal nodes.</value>
        public MTBDD High { get; }
        #endregion

        #region Construtores internos

        // Terminal node.
        internal MTBDD(int value)
        {
            IsTerminal = true;
            Value = value;
        }

        // Non-terminal node.
        internal MTBDD(int variable, MTBDD low, MTBDD high)
        {
            IsTerminal = false;
            Variable = variable;
            Low = low;
            High = high;
        }

        #endregion

        #region Criação de Nós (API externa)

        // Delegates to the manager.
        /// <summary>
        /// Returns the canonical terminal <see cref="MTBDD"/> node representing <paramref name="value"/>.
        /// </summary>
        /// <param name="value">The integer terminal value.</param>
        /// <returns>The interned terminal node from <see cref="MTBDDManager.Instance"/>.</returns>
        public static MTBDD Terminal(int value)
            => MTBDDManager.Instance.Terminal(value);

        /// <summary>
        /// Returns the canonical reduced <see cref="MTBDD"/> node for <paramref name="variable"/>,
        /// <paramref name="low"/>, and <paramref name="high"/>.
        /// </summary>
        /// <param name="variable">The decision variable index (level).</param>
        /// <param name="low">The 0-branch child node. Must not be <c>null</c>.</param>
        /// <param name="high">The 1-branch child node. Must not be <c>null</c>.</param>
        /// <returns>The reduced, interned <see cref="MTBDD"/> node from <see cref="MTBDDManager.Instance"/>.</returns>
        public static MTBDD Node(int variable, MTBDD low, MTBDD high)
            => MTBDDManager.Instance.Node(variable, low, high);

        /// <summary>
        /// Constructs an <see cref="MTBDD"/> representing the constant function equal to <paramref name="value"/> over
        /// levels <paramref name="level"/> through <paramref name="numVars"/>.
        /// </summary>
        /// <param name="level">The starting variable level.</param>
        /// <param name="numVars">The total number of binary decision variables.</param>
        /// <param name="value">The constant integer value for all leaves.</param>
        /// <param name="reduce">
        /// If <c>true</c> (default), immediately returns the canonical terminal <see cref="Terminal(int)"/> in O(1)
        /// time; if <c>false</c>, recursively builds an unreduced complete binary tree of depth
        /// <c>numVars - level</c> bypassing <see cref="MTBDDManager"/>.
        /// </param>
        /// <returns>The root <see cref="MTBDD"/> node of the constant function.</returns>
        /// <remarks>
        /// When <paramref name="reduce"/> is <c>false</c>, time and space complexity are
        /// O(2^(<paramref name="numVars"/> - <paramref name="level"/>)).
        /// </remarks>
        public static MTBDD FullTree(int level, int numVars, int value, bool reduce = true)
        {
            if (reduce)
                return Terminal(value);

            if (level == numVars)
                return Terminal(value);

            // The tree can be built iteratively or recursively.
            // This is the recursive version (beware of large numVars); the recursion depth
            // could be mitigated with tail recursion or a breadth-first approach.
            var left = FullTree(level + 1, numVars, value, reduce);
            var right = FullTree(level + 1, numVars, value, reduce);

            // Builds the node without using the manager.
            return new MTBDD(level, left, right);
        }

        #endregion

        #region Evaluate (iterativo)

        /// <summary>
        /// Iteratively evaluates this <see cref="MTBDD"/> for the <paramref name="numVars"/>-bit integer input
        /// <paramref name="e"/>.
        /// </summary>
        /// <param name="e">The non-negative integer input whose bits select branches from MSB to LSB.</param>
        /// <param name="numVars">The number of decision variables (bits) encoding the domain.</param>
        /// <returns>The integer <see cref="Value"/> of the reached terminal node.</returns>
        /// <remarks>
        /// Runs iteratively in O(<paramref name="numVars"/>) worst-case time and O(1) auxiliary space.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Evaluate(int e, int numVars)
        {
            var current = this;
            while (!current.IsTerminal)
            {
                int bit = (e >> (numVars - 1 - current.Variable)) & 1;
                current = (bit == 0) ? current.Low : current.High;
            }
            return current.Value;
        }

        #endregion

        #region Update (recursivo + gerenciado)

        /// <summary>
        /// Functionally returns a new reduced <see cref="MTBDD"/> identical to this diagram except that input
        /// <paramref name="e"/> maps to <paramref name="dest"/>.
        /// </summary>
        /// <param name="e">The binary-encoded input key to update.</param>
        /// <param name="dest">The new terminal integer value for <paramref name="e"/>.</param>
        /// <param name="level">The current decision level (pass <c>0</c> at the root).</param>
        /// <param name="numVars">The total number of binary decision variables.</param>
        /// <returns>The root of the updated, canonicalized <see cref="MTBDD"/>.</returns>
        /// <remarks>
        /// Materializes only the path for <paramref name="e"/> and shares all untouched subtrees (including skipped
        /// levels and terminal default branches), then applies reduction bottom-up via <see cref="Node"/>. For
        /// ordered diagrams, worst-case time and space complexity are O(<paramref name="numVars"/> -
        /// <paramref name="level"/>).
        /// </remarks>
        public MTBDD Update(int e, int dest, int level, int numVars)
        {
            // If the bottom has been reached, create (or retrieve) the terminal node.
            if (level == numVars)
                return Terminal(dest);

            // If the current node is terminal and there are still levels to descend, do not build
            // a complete tree. For sparse adjacency matrices, an update usually changes only one
            // event among many absent ones; creating the complete tree makes the insertion
            // exponential in the number of variables. Instead, only the path to the updated event
            // is materialized, and the current terminal is kept as the default branch for the
            // rest of the domain.
            if (IsTerminal)
            {
                int bitAtLevel = (e >> (numVars - 1 - level)) & 1;
                var updatedBranch = Update(e, dest, level + 1, numVars);
                return bitAtLevel == 0
                    ? Node(level, updatedBranch, this)
                    : Node(level, this, updatedBranch);
            }

            // If the variable of the current node is greater than 'level', the function does not
            // depend explicitly on the intermediate levels. Create only the node of the missing
            // level on the updated path and share the current node as the default branch.
            if (Variable > level)
            {
                int bitAtLevel = (e >> (numVars - 1 - level)) & 1;
                var updatedBranch = Update(e, dest, level + 1, numVars);
                return bitAtLevel == 0
                    ? Node(level, updatedBranch, this)
                    : Node(level, this, updatedBranch);
            }

            // If the variable of the node equals 'level', descend into the appropriate child.
            if (Variable == level)
            {
                int bitAtLevel = (e >> (numVars - 1 - level)) & 1;
                if (bitAtLevel == 0)
                {
                    var newLow = Low.Update(e, dest, level + 1, numVars);
                    return Node(Variable, newLow, High);
                }
                else
                {
                    var newHigh = High.Update(e, dest, level + 1, numVars);
                    return Node(Variable, Low, newHigh);
                }
            }
            else
            {
                // Unlikely case in which Variable < level; it can be handled by recursively
                // calling Update on the next level, or simply by resuming Evaluate and forcing a patch.
                // Here, recursion is used:
                var newLow2 = Low.Update(e, dest, level, numVars);
                var newHigh2 = High.Update(e, dest, level, numVars);
                return Node(Variable, newLow2, newHigh2);
            }
        }

        #endregion

        #region Enumeration

        /// <summary>
        /// Enumerates all <c>(e, value)</c> pairs in <c>[0, eventsNum)</c> whose terminal value differs from
        /// <paramref name="defaultValue"/> and appends them to <paramref name="values"/> in ascending order of
        /// <c>e</c>.
        /// </summary>
        /// <param name="level">The current decision level (pass <c>0</c> at the root).</param>
        /// <param name="numVars">The total number of binary decision variables.</param>
        /// <param name="eventsNum">The exclusive upper bound on valid event indices.</param>
        /// <param name="defaultValue">The sentinel value (such as <c>-1</c>) omitted from the collected results.</param>
        /// <param name="values">The output list to which non-default <c>(e, value)</c> pairs are appended. Must not be <c>null</c>.</param>
        /// <param name="prefix">The bit prefix accumulated along the path from the root (default <c>0</c>).</param>
        /// <remarks>
        /// Prunes any terminal subtree equal to <paramref name="defaultValue"/> and expands non-default terminals
        /// across all valid indices matching <paramref name="prefix"/>.
        /// </remarks>
        public void CollectNonDefault(
            int level,
            int numVars,
            int eventsNum,
            int defaultValue,
            List<(int e, int value)> values,
            int prefix = 0)
        {
            if (level == numVars)
            {
                if (prefix < eventsNum && (!IsTerminal || Value != defaultValue))
                    values.Add((prefix, Evaluate(prefix, numVars)));

                return;
            }

            if (IsTerminal)
            {
                if (Value == defaultValue)
                    return;

                AddTerminalRange(level, numVars, eventsNum, Value, values, prefix);
                return;
            }

            if (Variable > level)
            {
                CollectNonDefault(level + 1, numVars, eventsNum, defaultValue, values, prefix << 1);
                CollectNonDefault(level + 1, numVars, eventsNum, defaultValue, values, (prefix << 1) | 1);
                return;
            }

            if (Variable == level)
            {
                Low.CollectNonDefault(level + 1, numVars, eventsNum, defaultValue, values, prefix << 1);
                High.CollectNonDefault(level + 1, numVars, eventsNum, defaultValue, values, (prefix << 1) | 1);
                return;
            }

            Low.CollectNonDefault(level, numVars, eventsNum, defaultValue, values, prefix);
            High.CollectNonDefault(level, numVars, eventsNum, defaultValue, values, prefix);
        }

        private static void AddTerminalRange(
            int level,
            int numVars,
            int eventsNum,
            int value,
            List<(int e, int value)> values,
            int prefix)
        {
            var remainingBits = numVars - level;
            var start = prefix << remainingBits;
            var end = Math.Min(eventsNum, start + (1 << remainingBits));

            for (var e = start; e < end; e++)
                values.Add((e, value));
        }

        #endregion

        #region Equality & HashCode

        /// <summary>
        /// Determines whether the specified object is the exact same interned <see cref="MTBDD"/> node instance.
        /// </summary>
        /// <param name="obj">The object to compare with this node, or <c>null</c>.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> refers to the same instance; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Because canonical nodes are interned by <see cref="MTBDDManager"/>, reference equality coincides with
        /// functional equality in O(1) time.
        /// </remarks>
        public override bool Equals(object obj)
        {
            // Because nodes are interned, ReferenceEquals suffices to distinguish distinct nodes.
            return ReferenceEquals(this, obj);
        }

        /// <summary>
        /// Returns a hash code derived from <see cref="Value"/> for terminal nodes or from
        /// <c>(Variable, Low, High)</c> for internal nodes.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this node.</returns>
        public override int GetHashCode()
        {
            // If IsTerminal, return Value.GetHashCode(); otherwise, combine (Variable, Low, High).
            // However, since nodes are kept in the unique table, GetHashCode is rarely called manually.
            return IsTerminal ? Value.GetHashCode()
                              : HashCode.Combine(Variable, Low, High);
        }

        #endregion
    }
}
