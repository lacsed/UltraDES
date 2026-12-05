// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020

using System;

namespace UltraDES
{
    
    /// <summary>
    /// Represents the singleton silent/empty-string event (ε) used for ε-transitions in nondeterministic automata,
    /// natural projections, and regular expressions.
    /// </summary>
    /// <remarks>
    /// Accessed via <see cref="EpsilonEvent"/>. Its <see cref="AbstractEvent.Controllability"/> is set to
    /// <see cref="Controllability.Controllable"/>. All instances of <see cref="Epsilon"/> (including deserialized
    /// copies) compare equal to one another.
    /// </remarks>
    

    [Serializable]
    public sealed class Epsilon : AbstractEvent
    {
        
        /// <summary>
        /// Constructor that prevents a default instance of this class from being created.
        /// </summary>
        /// <remarks>Lucas Alves, 11/01/2016.</remarks>
        

        private Epsilon() => Controllability = Controllability.Controllable;

        /// <summary>
        /// The instance
        /// </summary>
        private static readonly Epsilon instance = new Epsilon();

        
        /// <summary>
        /// Gets the singleton instance of the <see cref="Epsilon"/> event.
        /// </summary>
        /// <value>The shared <see cref="Epsilon"/> instance representing the empty-string event (ε).</value>
        

        public static Epsilon EpsilonEvent => instance;


        /// <summary>
        /// Determines whether the specified object is an instance of <see cref="Epsilon"/>.
        /// </summary>
        /// <param name="obj">The object to compare with this instance, or <c>null</c>.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> is an <see cref="Epsilon"/> instance; otherwise, <c>false</c>.</returns>
        

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(this, obj)) return true;

            // If parameter cannot be cast to Point return false.
            var p = obj as Epsilon;
            return (object) p != null;
        }

        
        /// <summary>
        /// Returns a constant hash code shared by all <see cref="Epsilon"/> instances.
        /// </summary>
        /// <returns>The hash code of the literal string <c>"epsilon"</c>.</returns>
        

        public override int GetHashCode() => "epsilon".GetHashCode();


        /// <summary>
        /// Returns the Unicode Greek small letter epsilon (<c>"ε"</c>, U+03B5).
        /// </summary>
        /// <returns>The string <c>"\u03B5"</c>.</returns>
        

        public override string ToString() => "\u03B5";
    }
}