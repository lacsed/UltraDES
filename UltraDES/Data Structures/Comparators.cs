using System;
using System.Collections.Generic;

namespace UltraDES
{
    /// <summary>
    /// Provides value-based equality comparison and hashing for <see cref="StatesTuple"/> instances by comparing their
    /// bit-packed <see cref="StatesTuple.MData"/> arrays.
    /// </summary>
    /// <remarks>
    /// Accessed as a lazily created singleton via <see cref="GetInstance"/>. Intended for use as the comparer in hash
    /// tables and dictionaries indexing composite states during automaton composition and synthesis.
    /// </remarks>
    [Serializable]
    public class StatesTupleComparator : IEqualityComparer<StatesTuple>
    {
        /// <summary>
        /// The m instance
        /// </summary>
        private static StatesTupleComparator _mInstance;

        /// <summary>
        /// Prevents a default instance of the <see cref="StatesTupleComparator"/> class from being created.
        /// </summary>
        private StatesTupleComparator() { }

        /// <summary>
        /// Gets the shared singleton instance of <see cref="StatesTupleComparator"/>.
        /// </summary>
        /// <returns>The singleton <see cref="StatesTupleComparator"/> instance.</returns>
        public static StatesTupleComparator GetInstance() => _mInstance ??= new StatesTupleComparator();

        /// <summary>
        /// Determines whether two <see cref="StatesTuple"/> values have identical non-<c>null</c>
        /// <see cref="StatesTuple.MData"/> arrays.
        /// </summary>
        /// <param name="a">The first state tuple to compare.</param>
        /// <param name="b">The second state tuple to compare.</param>
        /// <returns>
        /// <c>true</c> if both <see cref="StatesTuple.MData"/> arrays are non-<c>null</c>, have the same length, and
        /// contain equal elements at every index; otherwise, <c>false</c> (including when both backing arrays are
        /// <c>null</c>).
        /// </returns>
        /// <remarks>Runs in O(|<c>MData</c>|) time and O(1) space.</remarks>
        public bool Equals(StatesTuple a, StatesTuple b)
        {
            if (a.MData == null || b.MData == null) return false;
#if NET8_0_OR_GREATER
            return a.MData.AsSpan().SequenceEqual(b.MData);
#else
            if (a.MData.Length != b.MData.Length) return false;
            for (var i = a.MData.Length - 1; i >= 0; --i)
            {
                if (a.MData[i] != b.MData[i])
                    return false;
            }
            return true;
#endif
        }

        /// <summary>
        /// Computes a hash code from the packed words of <see cref="StatesTuple.MData"/>.
        /// </summary>
        /// <param name="obj">The <see cref="StatesTuple"/> to hash.</param>
        /// <returns>
        /// <c>0</c> if <c>obj.MData</c> is <c>null</c>; otherwise, a polynomial rolling hash (base 31, seed 17) over
        /// all elements of <c>obj.MData</c>.
        /// </returns>
        /// <remarks>Runs in O(|<c>MData</c>|) time and O(1) space.</remarks>
        public int GetHashCode(StatesTuple obj)
        {
            if (obj.MData == null) return 0;
            unchecked
            {
                int hash = 17;
                foreach (var x in obj.MData) hash = hash * 31 + (int)x;
                return hash;
            }
        }
    }

    /// <summary>
    /// Provides element-wise sequence equality comparison and hashing for <see cref="List{T}"/> instances of
    /// <see cref="int"/>.
    /// </summary>
    /// <remarks>
    /// Accessed as a lazily created singleton via <see cref="getInstance"/>.
    /// </remarks>
    [Serializable]
    public class IntListComparator : IEqualityComparer<List<int>>
    {
        /// <summary>
        /// The m instance
        /// </summary>
        private static IntListComparator _mInstance;

        /// <summary>
        /// Prevents a default instance of the <see cref="IntListComparator"/> class from being created.
        /// </summary>
        private IntListComparator() { }

        /// <summary>
        /// Gets the shared singleton instance of <see cref="IntListComparator"/>.
        /// </summary>
        /// <returns>The singleton <see cref="IntListComparator"/> instance.</returns>
        public static IntListComparator getInstance() => _mInstance ??= new IntListComparator();

        /// <summary>
        /// Determines whether two <see cref="List{T}"/> instances of <see cref="int"/> contain the same elements in
        /// the same order.
        /// </summary>
        /// <param name="a">The first list to compare, or <c>null</c>.</param>
        /// <param name="b">The second list to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c>, refer to the same instance, or have equal length and
        /// equal elements at every position; otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>Runs in O(n) time and O(1) space, where n is the list count.</remarks>
        public bool Equals(List<int> a, List<int> b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a.Count != b.Count) return false;

            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }


        /// <summary>
        /// Computes a sequence-dependent hash code for a <see cref="List{T}"/> of <see cref="int"/>.
        /// </summary>
        /// <param name="obj">The list to hash. Must not be <c>null</c>.</param>
        /// <returns>A polynomial rolling hash (base 31, seed 17) combining all elements of <paramref name="obj"/>.</returns>
        /// <remarks>Runs in O(n) time and O(1) space, where n is <c>obj.Count</c>.</remarks>
        public int GetHashCode(List<int> obj)
        {
            unchecked
            {
                int hash = 17;
                foreach (var x in obj) hash = hash * 31 + x;
                return hash;
            }
        }
    }
}

/// <summary>
/// Provides element-wise sequence equality comparison and hashing for <see cref="int"/> arrays.
/// </summary>
/// <remarks>
/// Accessed as a lazily created singleton via <see cref="GetInstance"/>.
/// </remarks>
[Serializable]
public class IntArrayComparator : IEqualityComparer<int[]>
{
    /// <summary>
    /// The m instance
    /// </summary>
    private static IntArrayComparator _mInstance;

    /// <summary>
    /// Prevents a default instance of the <see cref="IntArrayComparator"/> class from being created.
    /// </summary>
    private IntArrayComparator() { }

    /// <summary>
    /// Gets the shared singleton instance of <see cref="IntArrayComparator"/>.
    /// </summary>
    /// <returns>The singleton <see cref="IntArrayComparator"/> instance.</returns>
    public static IntArrayComparator GetInstance() => _mInstance ??= new IntArrayComparator();

    /// <summary>
    /// Determines whether two <see cref="int"/> arrays contain the same elements in the same order.
    /// </summary>
    /// <param name="a">The first array to compare, or <c>null</c>.</param>
    /// <param name="b">The second array to compare, or <c>null</c>.</param>
    /// <returns>
    /// <c>true</c> if both references are <c>null</c>, refer to the same array, or have equal length and equal
    /// elements at every index; otherwise, <c>false</c>.
    /// </returns>
    /// <remarks>Runs in O(n) time and O(1) space, where n is the array length.</remarks>
    public bool Equals(int[] a, int[] b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
#if NET8_0_OR_GREATER
        return a.AsSpan().SequenceEqual(b);
#else
        if (a.Length != b.Length) return false;

        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
#endif
    }


    /// <summary>
    /// Computes a sequence-dependent hash code for an <see cref="int"/> array.
    /// </summary>
    /// <param name="obj">The array to hash. Must not be <c>null</c>.</param>
    /// <returns>A polynomial rolling hash (base 31, seed 17) combining all elements of <paramref name="obj"/>.</returns>
    /// <remarks>Runs in O(n) time and O(1) space, where n is <c>obj.Length</c>.</remarks>
    public int GetHashCode(int[] obj)
    {
        unchecked
        {
            int hash = 17;
            foreach (var x in obj) hash = hash * 31 + x;
            return hash;
        }
    }
}
