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
    /// Represents a transition in a <see cref="PetriNet"/>, which consumes tokens from its input places and deposits
    /// tokens into its output places when fired.
    /// </summary>
    /// <remarks>
    /// Equality and hashing are value-based on <see cref="Node.ALIAS"/>. Two <see cref="Transition"/> instances with
    /// the same alias represent the same transition in a Petri net.
    /// </remarks>
    [Serializable]
    public partial class Transition: Node, IEquatable<Transition>
    {


        /// <summary>
        /// Initializes a new <see cref="Transition"/> with the specified alias.
        /// </summary>
        /// <param name="alias">
        /// The identifier for this transition, used for equality comparison, hashing, and display in
        /// <see cref="ToString()"/>.
        /// </param>
        public Transition(string alias):base(alias)
        { }

        /// <summary>
        /// Determines whether the specified object is a <see cref="Transition"/> of the exact same runtime type with
        /// the same alias.
        /// </summary>
        /// <param name="obj">The object to compare with this transition, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is non-null, has the same runtime type as this instance, and has an
        /// equal alias; otherwise, <c>false</c>.
        /// </returns>
        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != this.GetType()) return false;
            return Equals((Transition) obj);
        }

        /// <summary>
        /// Determines whether this transition has the same alias as <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The other <see cref="Transition"/> to compare with, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-null and has the same alias as this transition; otherwise,
        /// <c>false</c>.
        /// </returns>
        public bool Equals(Transition other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return ALIAS == other.ALIAS;
        }

        /// <summary>
        /// Determines whether two <see cref="Transition"/> instances have equal aliases.
        /// </summary>
        /// <param name="t1">The first transition to compare, or <c>null</c>.</param>
        /// <param name="t2">The second transition to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c>, refer to the same instance, or have equal aliases;
        /// otherwise, <c>false</c>.
        /// </returns>
        public static bool operator ==(Transition t1, Transition t2) => ReferenceEquals(t1, t2) || (!ReferenceEquals(t1, null) && t1.Equals(t2));
        /// <summary>
        /// Determines whether two <see cref="Transition"/> instances are not equal.
        /// </summary>
        /// <param name="t1">The first transition to compare, or <c>null</c>.</param>
        /// <param name="t2">The second transition to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="t1"/> and <paramref name="t2"/> do not compare equal; otherwise,
        /// <c>false</c>.
        /// </returns>
        public static bool operator !=(Transition t1, Transition t2) => !(t1 == t2);

        /// <summary>
        /// Returns a hash code derived from this transition's alias.
        /// </summary>
        /// <returns>
        /// The hash code of <see cref="Node.ALIAS"/>, or <c>0</c> if the alias is <c>null</c>.
        /// </returns>
        public override int GetHashCode()
        {
            return (ALIAS != null ? ALIAS.GetHashCode() : 0);
        }

        /// <summary>
        /// Returns the alias of this transition.
        /// </summary>
        /// <returns>The string alias supplied at construction.</returns>
        public override string ToString() => ALIAS;

    }


}
