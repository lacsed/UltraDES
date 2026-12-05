// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-22-2020
using System;

namespace UltraDES
{
    
    /// <summary>
    /// Represents the abstract base class for discrete event symbols that label transitions in an automaton.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Inherits from <see cref="Symbol"/> so that events can be used directly as atomic symbols in regular
    /// expressions. In the Ramadge–Wonham supervisory control framework, the event alphabet is partitioned into
    /// controllable and uncontrollable events, captured by <see cref="Controllability"/>.
    /// </para>
    /// <para>
    /// Reference: P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes",
    /// SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013
    /// </para>
    /// </remarks>
    

    [Serializable]
    public abstract class AbstractEvent : Symbol
    {
        
        /// <summary>
        /// Gets or sets the controllability classification of this event.
        /// </summary>
        /// <value>
        /// <see cref="UltraDES.Controllability.Controllable"/> if a supervisor is permitted to disable this event;
        /// otherwise, <see cref="UltraDES.Controllability.Uncontrollable"/>.
        /// </value>
        

        public Controllability Controllability { get; protected set; }

        
        /// <summary>
        /// Gets a value indicating whether this event can be disabled by a supervisor.
        /// </summary>
        /// <value>
        /// <c>true</c> if <see cref="Controllability"/> is <see cref="UltraDES.Controllability.Controllable"/>;
        /// otherwise, <c>false</c>.
        /// </value>
        

        public bool IsControllable
        {
            get { return Controllability == Controllability.Controllable; }
        }

        
        /// <summary>
        /// Returns the textual label representing this event.
        /// </summary>
        /// <returns>A string that identifies this event.</returns>
        

        public abstract override string ToString();

        
        /// <summary>
        /// Returns a hash code consistent with <see cref="Equals(object)"/> for this event.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this event.</returns>
        

        public abstract override int GetHashCode();

        
        /// <summary>
        /// Determines whether the specified object represents an event equal to this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this event, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is an equivalent event; otherwise, <c>false</c>.
        /// </returns>
        

        public abstract override bool Equals(object obj);

        
        /// <summary>
        /// Determines whether two <see cref="AbstractEvent"/> instances are equal.
        /// </summary>
        /// <param name="a">The first event to compare, or <c>null</c>.</param>
        /// <param name="b">The second event to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c> or if <paramref name="a"/> is non-<c>null</c> and
        /// <c>a.Equals(b)</c> returns <c>true</c>; otherwise, <c>false</c>.
        /// </returns>
        

        public static bool operator ==(AbstractEvent a, AbstractEvent b)
        {
            if (!ReferenceEquals(a, null) && !ReferenceEquals(a, null))
            {
                return a.Equals(b);
            }
            return ReferenceEquals(a, b);
        }

        
        /// <summary>
        /// Determines whether two <see cref="AbstractEvent"/> instances are not equal.
        /// </summary>
        /// <param name="a">The first event to compare, or <c>null</c>.</param>
        /// <param name="b">The second event to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="a"/> and <paramref name="b"/> are not equal; otherwise, <c>false</c>.
        /// </returns>
        

        public static bool operator !=(AbstractEvent a, AbstractEvent b)
        {
            return !(a == b);
        }
    }

    
    /// <summary>
    /// Specifies whether an event in a discrete event system can be prevented (disabled) by a supervisor.
    /// </summary>
    /// <remarks>
    /// Partitions the event alphabet into controllable events and uncontrollable events as defined in supervisory
    /// control theory (Ramadge and Wonham, 1987).
    /// </remarks>
    

    public enum Controllability : byte
    {
        /// <summary>
        /// Indicates a controllable event that a supervisor is allowed to disable.
        /// </summary>
        Controllable = 1,
        /// <summary>
        /// Indicates an uncontrollable event that occurs spontaneously and cannot be disabled by a supervisor.
        /// </summary>
        Uncontrollable = 0
    }
}