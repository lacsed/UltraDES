// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 05-20-2020
// ***********************************************************************

using System;

namespace UltraDES
{

    /// <summary>
    /// Represents the abstract base class for states of a finite-state automaton in a discrete event system.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each state carries a <see cref="Marking"/> indicating whether it is a marked (accepting/final) or unmarked
    /// state in the Ramadge–Wonham supervisory control framework. Concrete subclasses represent either atomic states
    /// (<see cref="State"/>) or composite states (<see cref="AbstractCompoundState"/>, <see cref="CompoundState"/>)
    /// produced by operations such as parallel composition, product, or observer construction.
    /// </para>
    /// <para>
    /// Reference: P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes",
    /// SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013
    /// </para>
    /// </remarks>
    [Serializable]
    public abstract class AbstractState
    {

        /// <summary>
        /// Gets or sets the marking status of this state.
        /// </summary>
        /// <value>
        /// <see cref="UltraDES.Marking.Marked"/> if this state is marked (accepting); otherwise,
        /// <see cref="UltraDES.Marking.Unmarked"/>.
        /// </value>
        public Marking Marking { get; protected set; }

        /// <summary>
        /// Gets a value indicating whether this state is marked (accepting).
        /// </summary>
        /// <value>
        /// <c>true</c> if <see cref="Marking"/> is <see cref="UltraDES.Marking.Marked"/>; otherwise, <c>false</c>.
        /// </value>
        public bool IsMarked => Marking == Marking.Marked;

        /// <summary>
        /// Gets a marked representation of this state.
        /// </summary>
        /// <value>
        /// This instance if it is already marked; otherwise, a new state with the same identity and
        /// <see cref="UltraDES.Marking.Marked"/>.
        /// </value>
        public abstract AbstractState ToMarked { get; }

        /// <summary>
        /// Gets an unmarked representation of this state.
        /// </summary>
        /// <value>
        /// This instance if it is already unmarked; otherwise, a new state with the same identity and
        /// <see cref="UltraDES.Marking.Unmarked"/>.
        /// </value>
        public abstract AbstractState ToUnmarked { get; }

        /// <summary>
        /// Gets the ordered array of constituent states that form this state.
        /// </summary>
        /// <value>
        /// For an atomic state, a single-element array containing this instance; for a compound state, the array of
        /// its component states.
        /// </value>
        public abstract AbstractState[] S { get; }

        /// <summary>
        /// Gets an atomic (non-compound) <see cref="State"/> representation of this state.
        /// </summary>
        /// <value>
        /// This instance if it is already an atomic <see cref="State"/>; otherwise, a new <see cref="State"/> whose
        /// alias is <see cref="ToString"/> and whose marking matches <see cref="Marking"/>.
        /// </value>
        public abstract AbstractState Flatten { get; }

        /// <summary>
        /// Returns the textual label representing this state.
        /// </summary>
        /// <returns>A string that identifies this state.</returns>
        public abstract override string ToString();

        /// <summary>
        /// Returns a hash code consistent with <see cref="Equals(object)"/> for this state.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this state.</returns>
        public abstract override int GetHashCode();

        /// <summary>
        /// Determines whether the specified object represents a state equal to this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this state, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is an equivalent state with matching identity and marking;
        /// otherwise, <c>false</c>.
        /// </returns>
        public abstract override bool Equals(object obj);


        /// <summary>
        /// Combines this state with another state into a compound state.
        /// </summary>
        /// <param name="s2">The state to append to this state's components. Must not be <c>null</c>.</param>
        /// <param name="allMarked">
        /// If <c>true</c>, the resulting compound state is marked only when both this state and <paramref name="s2"/>
        /// are marked; if <c>false</c>, it is marked when at least one of them is marked.
        /// </param>
        /// <returns>
        /// A new <see cref="AbstractCompoundState"/> containing the concatenated component states of this instance
        /// followed by those of <paramref name="s2"/>.
        /// </returns>
        public abstract AbstractCompoundState MergeWith(AbstractState s2, bool allMarked = true);

        /// <summary>
        /// Determines whether two <see cref="AbstractState"/> instances are equal.
        /// </summary>
        /// <param name="a">The first state to compare, or <c>null</c>.</param>
        /// <param name="b">The second state to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c>, refer to the same instance, or are value-equal according
        /// to <see cref="Equals(object)"/>; otherwise, <c>false</c>.
        /// </returns>
        public static bool operator ==(AbstractState a, AbstractState b)
        {
            if (ReferenceEquals(a, b)) return true;
            return !ReferenceEquals(a, null) && a.Equals(b);
        }

        /// <summary>
        /// Determines whether two <see cref="AbstractState"/> instances are not equal.
        /// </summary>
        /// <param name="a">The first state to compare, or <c>null</c>.</param>
        /// <param name="b">The second state to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="a"/> and <paramref name="b"/> are not equal; otherwise, <c>false</c>.
        /// </returns>
        public static bool operator !=(AbstractState a, AbstractState b)
        {
            return !(a == b);
        }

        
    }


    /// <summary>
    /// Specifies whether a state in a discrete event system automaton is marked (accepting) or unmarked.
    /// </summary>
    public enum Marking : byte
    {
        /// <summary>
        /// Indicates a marked (accepting/final) state, typically representing the completion of a task.
        /// </summary>
        Marked = 1,

        /// <summary>
        /// Indicates an unmarked (non-accepting) state.
        /// </summary>
        Unmarked = 0
    }
}