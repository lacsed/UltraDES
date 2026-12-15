// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-21-2020

using System;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a place in a <see cref="PetriNet"/>, which holds a non-negative (or unbounded <c>ω</c>) number of
    /// tokens in a <see cref="Marking"/>.
    /// </summary>
    /// <remarks>
    /// Equality and hashing are value-based on <see cref="Node.ALIAS"/>. Two <see cref="Place"/> instances with the
    /// same alias represent the same place when used as keys in markings or Petri net adjacency structures.
    /// </remarks>
    [Serializable]
    public partial class Place : Node, IEquatable<Place>
    {
        /// <summary>
        /// Initializes a new <see cref="Place"/> with the specified alias.
        /// </summary>
        /// <param name="alias">
        /// The identifier for this place, used for equality comparison, hashing, and display in
        /// <see cref="ToString()"/>.
        /// </param>
        public Place(string alias):base(alias)
        { }
        /// <summary>
        /// Determines whether two <see cref="Place"/> instances have equal aliases.
        /// </summary>
        /// <param name="t1">The first place to compare, or <c>null</c>.</param>
        /// <param name="t2">The second place to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c>, refer to the same instance, or have equal aliases;
        /// otherwise, <c>false</c>.
        /// </returns>
        public static bool operator ==(Place t1, Place t2) => ReferenceEquals(t1, t2) || (!ReferenceEquals(t1, null) && t1.Equals(t2));
        /// <summary>
        /// Determines whether two <see cref="Place"/> instances are not equal.
        /// </summary>
        /// <param name="t1">The first place to compare, or <c>null</c>.</param>
        /// <param name="t2">The second place to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="t1"/> and <paramref name="t2"/> do not compare equal; otherwise,
        /// <c>false</c>.
        /// </returns>
        public static bool operator !=(Place t1, Place t2) => !(t1 == t2);

        /// <summary>
        /// Determines whether the specified object is a <see cref="Place"/> of the exact same runtime type with the
        /// same alias.
        /// </summary>
        /// <param name="obj">The object to compare with this place, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is non-null, has the same runtime type as this instance, and has an
        /// equal alias; otherwise, <c>false</c>.
        /// </returns>
        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != this.GetType()) return false;
            return Equals((Place) obj);
        }
        /// <summary>
        /// Returns a hash code derived from this place's alias.
        /// </summary>
        /// <returns>
        /// The hash code of <see cref="Node.ALIAS"/>, or <c>0</c> if the alias is <c>null</c>.
        /// </returns>
        public override int GetHashCode()
        {
            return (ALIAS != null ? ALIAS.GetHashCode() : 0);
        }

        /// <summary>
        /// Returns the alias of this place.
        /// </summary>
        /// <returns>The string alias supplied at construction.</returns>
        public override string ToString() => ALIAS;

        /// <summary>
        /// Determines whether this place has the same alias as <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The other <see cref="Place"/> to compare with, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-null and has the same alias as this place; otherwise,
        /// <c>false</c>.
        /// </returns>
        public bool Equals(Place other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return ALIAS == other.ALIAS;
        }
    }
}
