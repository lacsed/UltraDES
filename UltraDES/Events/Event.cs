// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020

using System;
using System.Collections.Generic;

namespace UltraDES
{
    
    /// <summary>
    /// Represents a named discrete event with an alias and a <see cref="Controllability"/> classification.
    /// </summary>
    /// <remarks>
    /// Two <see cref="Event"/> instances are equal if and only if both their <see cref="Alias"/> and
    /// <see cref="AbstractEvent.Controllability"/> match. The hash code is cached from <see cref="Alias"/> at
    /// construction for O(1) lookups.
    /// </remarks>
    

    [Serializable]
    public partial class Event : AbstractEvent
    {
        /// <summary>
        /// The hashcode.
        /// </summary>
        private readonly int _hashcode;

        
        /// <summary>
        /// Initializes a new instance of the <see cref="Event"/> class with the specified alias and controllability.
        /// </summary>
        /// <param name="alias">The textual name identifying this event. Must not be <c>null</c>.</param>
        /// <param name="controllability">Whether this event is controllable or uncontrollable.</param>
        public Event(string alias, Controllability controllability)
        {
            Alias = alias;
            Controllability = controllability;
            _hashcode = Alias.GetHashCode();
        }

        /// <summary>
        /// Gets the textual name identifying this event.
        /// </summary>
        /// <value>The string alias supplied at construction.</value>
        public string Alias { get; private set; }

        /// <summary>
        /// Determines whether the specified object is an <see cref="Event"/> with the same <see cref="Alias"/> and
        /// <see cref="AbstractEvent.Controllability"/> as this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this event, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is an <see cref="Event"/> with matching <see cref="Alias"/> and
        /// <see cref="AbstractEvent.Controllability"/>; otherwise, <c>false</c>.
        /// </returns>
        
        public override bool Equals(object obj)
        {
            if (ReferenceEquals(this, obj)) return true;

            // If parameter cannot be cast to Point return false.
            var p = obj as Event;
            if ((object) p == null) return false;

            // Return true if the fields match:
            return Alias == p.Alias && Controllability == p.Controllability;
        }

        /// <summary>
        /// Returns the cached hash code computed from <see cref="Alias"/>.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this event in O(1) time.</returns>
        
        public override int GetHashCode() => _hashcode;

        /// <summary>
        /// Returns <see cref="Alias"/> as the string representation of this event.
        /// </summary>
        /// <returns>The value of <see cref="Alias"/>.</returns>
        public override string ToString() => Alias;

        /// <summary>
        /// Implicitly converts an integer event code into an <see cref="Event"/> following the TCT parity convention.
        /// </summary>
        /// <param name="d">
        /// The integer event label. Odd values produce a <see cref="Controllability.Controllable"/> event; even
        /// values produce an <see cref="Controllability.Uncontrollable"/> event.
        /// </param>
        /// <returns>
        /// A new <see cref="Event"/> whose <see cref="Alias"/> is <c>d.ToString()</c> and whose controllability is
        /// determined by the parity of <paramref name="d"/>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Follows the TCT numeric event encoding convention, where odd integers denote controllable events and even
        /// integers denote uncontrollable events.
        /// </para>
        /// <para>
        /// Reference: W. M. Wonham and K. Cai, "Supervisory Control of Discrete-Event Systems", Springer
        /// (Communications and Control Engineering), 2019. doi:10.1007/978-3-319-77452-7
        /// </para>
        /// </remarks>
        public static implicit operator Event(int d) => new Event(d.ToString(), d % 2 == 0 ? Controllability.Uncontrollable : Controllability.Controllable);
    }
}