#nullable enable

using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Modern C# conveniences for <see cref="Arc"/>, including value-based <see cref="IEquatable{T}"/>,
    /// equality operators, 2-element deconstruction, and readable string formatting.
    /// </summary>
    public partial class Arc : IEquatable<Arc>
    {
        /// <summary>
        /// Deconstructs this arc into its source and destination nodes, discarding its weight.
        /// </summary>
        /// <param name="n1">When this method returns, contains <see cref="N1"/>.</param>
        /// <param name="n2">When this method returns, contains <see cref="N2"/>.</param>
        public void Deconstruct(out Node n1, out Node n2)
        {
            n1 = N1;
            n2 = N2;
        }

        /// <summary>
        /// Determines whether this arc has the same <see cref="N1"/>, <see cref="N2"/>, and <see cref="Weight"/> as
        /// <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The arc to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-<c>null</c> and has equal endpoints and weight;
        /// otherwise, <c>false</c>.
        /// </returns>
        public bool Equals(Arc? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return Weight == other.Weight
                && EqualityComparer<Node>.Default.Equals(N1, other.N1)
                && EqualityComparer<Node>.Default.Equals(N2, other.N2);
        }

        /// <summary>
        /// Determines whether the specified object is an <see cref="Arc"/> equal to this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this arc, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is an <see cref="Arc"/> with equal endpoints and weight;
        /// otherwise, <c>false</c>.
        /// </returns>
        public override bool Equals(object? obj) => obj is Arc other && Equals(other);

        /// <summary>
        /// Returns a hash code derived from <see cref="N1"/>, <see cref="N2"/>, and <see cref="Weight"/>.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code consistent with <see cref="Equals(Arc?)"/>.</returns>
        public override int GetHashCode() => HashCode.Combine(N1, N2, Weight);

        /// <summary>
        /// Determines whether two <see cref="Arc"/> instances are equal.
        /// </summary>
        /// <param name="left">The first arc to compare, or <c>null</c>.</param>
        /// <param name="right">The second arc to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c> or compare equal via <see cref="Equals(Arc?)"/>;
        /// otherwise, <c>false</c>.
        /// </returns>
        public static bool operator ==(Arc? left, Arc? right) =>
            ReferenceEquals(left, right) || (left is not null && left.Equals(right));

        /// <summary>
        /// Determines whether two <see cref="Arc"/> instances are not equal.
        /// </summary>
        /// <param name="left">The first arc to compare, or <c>null</c>.</param>
        /// <param name="right">The second arc to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="left"/> and <paramref name="right"/> are not equal; otherwise,
        /// <c>false</c>.
        /// </returns>
        public static bool operator !=(Arc? left, Arc? right) => !(left == right);

        /// <summary>
        /// Returns a human-readable arrow representation of this arc.
        /// </summary>
        /// <returns>
        /// <c>"N1 -&gt; N2"</c> when <see cref="Weight"/> is <c>1</c>, or <c>"N1 -(Weight)-&gt; N2"</c> otherwise.
        /// </returns>
        public override string ToString() => Weight == 1 ? $"{N1} -> {N2}" : $"{N1} -({Weight})-> {N2}";
    }
}
