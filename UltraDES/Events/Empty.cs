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
    /// Represents the singleton empty-language symbol (∅) used in regular expressions and formal language operations.
    /// </summary>
    /// <remarks>
    /// Accessed via <see cref="EmptyEvent"/>. Its <see cref="AbstractEvent.Controllability"/> is set to
    /// <see cref="Controllability.Controllable"/>. All instances of <see cref="Empty"/> (including deserialized
    /// copies) compare equal to one another.
    /// </remarks>
    [Serializable]
    public sealed class Empty : AbstractEvent
    {
        
        /// <summary>
        /// Constructor that prevents a default instance of this class from being created.
        /// </summary>
        /// <remarks>Lucas Alves, 11/01/2016.</remarks>
        private Empty() => Controllability = Controllability.Controllable;

        /// <summary>
        /// The instance
        /// </summary>
        private static readonly Empty Instance = new Empty();

        
        /// <summary>
        /// Gets the singleton instance of the <see cref="Empty"/> symbol.
        /// </summary>
        /// <value>The shared <see cref="Empty"/> instance representing the empty language (∅).</value>
        public static Empty EmptyEvent => Instance;


        /// <summary>
        /// Determines whether the specified object is an instance of <see cref="Empty"/>.
        /// </summary>
        /// <param name="obj">The object to compare with this instance, or <c>null</c>.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> is an <see cref="Empty"/> instance; otherwise, <c>false</c>.</returns>
        public override bool Equals(object obj)
        {
            if (ReferenceEquals(this, obj)) return true;
            var p = obj as Empty;
            return (object) p != null;

        }

        
        /// <summary>
        /// Returns a constant hash code shared by all <see cref="Empty"/> instances.
        /// </summary>
        /// <returns>The hash code of the literal string <c>"empty"</c>.</returns>
        

        public override int GetHashCode() => "empty".GetHashCode();


        /// <summary>
        /// Returns the Unicode empty-set symbol (<c>"∅"</c>, U+2205).
        /// </summary>
        /// <returns>The string <c>"\u2205"</c>.</returns>
        

        public override string ToString() => "\u2205";
    }
}