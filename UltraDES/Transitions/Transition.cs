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
    /// Represents an immutable directed transition <c>(Origin, Trigger, Destination)</c> in a finite-state automaton.
    /// </summary>
    /// <remarks>
    /// Two <see cref="Transition"/> instances are equal when their <see cref="Origin"/>, <see cref="Trigger"/>, and
    /// <see cref="Destination"/> are pairwise equal. Supports implicit conversions to and from 3-element
    /// <see cref="ValueTuple{T1, T2, T3}"/> instances as well as C# tuple deconstruction.
    /// </remarks>
    [Serializable]
    public partial class Transition
    {

        /// <summary>
        /// Initializes a new instance of the <see cref="Transition"/> class with the specified origin state, trigger
        /// event, and destination state.
        /// </summary>
        /// <param name="origin">The source state from which the transition leaves. Must not be <c>null</c>.</param>
        /// <param name="trigger">The event that triggers the transition. Must not be <c>null</c>.</param>
        /// <param name="destination">The target state reached by the transition. Must not be <c>null</c>.</param>
        public Transition(AbstractState origin, AbstractEvent trigger, AbstractState destination)
        {
            Origin = origin;
            Destination = destination;
            Trigger = trigger;
        }


        /// <summary>
        /// Gets the source state from which this transition originates.
        /// </summary>
        /// <value>The origin <see cref="AbstractState"/>.</value>
        public AbstractState Origin { get; }


        /// <summary>
        /// Gets the target state reached when this transition fires.
        /// </summary>
        /// <value>The destination <see cref="AbstractState"/>.</value>
        public AbstractState Destination { get; }


        /// <summary>
        /// Gets the event that labels and triggers this transition.
        /// </summary>
        /// <value>The triggering <see cref="AbstractEvent"/>.</value>
        public AbstractEvent Trigger { get; }


        /// <summary>
        /// Gets a value indicating whether the triggering event of this transition is controllable.
        /// </summary>
        /// <value><c>true</c> if <see cref="Trigger"/> is controllable; otherwise, <c>false</c>.</value>
        public bool IsControllableTransition => Trigger.IsControllable;


        /// <summary>
        /// Determines whether the specified object is a <see cref="Transition"/> with equal <see cref="Origin"/>,
        /// <see cref="Trigger"/>, and <see cref="Destination"/>.
        /// </summary>
        /// <param name="obj">The object to compare with this transition, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="Transition"/> with matching origin, trigger, and
        /// destination; otherwise, <c>false</c>.
        /// </returns>
        public override bool Equals(object obj)
        {
            // If parameter cannot be cast to Point return false.
            var p = obj as Transition;
            if (p == null) return false;

            // Return true if the fields match:
            if (Trigger != p.Trigger) return false;

            return Origin == p.Origin && Destination == p.Destination;
        }


        /// <summary>
        /// Returns a hash code combined from <see cref="Origin"/>, <see cref="Destination"/>, and
        /// <see cref="Trigger"/>.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this transition.</returns>
        public override int GetHashCode() => Origin.GetHashCode()*2 + Destination.GetHashCode()*7 + Trigger.GetHashCode();


        /// <summary>
        /// Returns a human-readable arrow representation of this transition.
        /// </summary>
        /// <returns>A string formatted as <c>"(Origin --Trigger-&gt; Destination)"</c>.</returns>
        public override string ToString() => $"({Origin} --{Trigger}-> {Destination})";

        /// <summary>
        /// Implicitly converts an <c>(origin, trigger, destination)</c> tuple into a <see cref="Transition"/>.
        /// </summary>
        /// <param name="t">A 3-tuple containing the origin state, triggering event, and destination state.</param>
        /// <returns>A new <see cref="Transition"/> initialized from the elements of <paramref name="t"/>.</returns>
        public static implicit operator Transition((AbstractState, AbstractEvent, AbstractState) t) => new Transition(t.Item1, t.Item2, t.Item3);

        /// <summary>
        /// Implicitly converts a <see cref="Transition"/> into an <c>(origin, trigger, destination)</c> tuple.
        /// </summary>
        /// <param name="t">The transition to convert. Must not be <c>null</c>.</param>
        /// <returns>
        /// A <see cref="ValueTuple{T1, T2, T3}"/> containing <see cref="Origin"/>, <see cref="Trigger"/>, and
        /// <see cref="Destination"/>.
        /// </returns>
        public static implicit operator (AbstractState, AbstractEvent, AbstractState)(Transition t) => (t.Origin, t.Trigger, t.Destination);


        /// <summary>
        /// Deconstructs this transition into its origin state, triggering event, and destination state.
        /// </summary>
        /// <param name="origin">When this method returns, contains <see cref="Origin"/>.</param>
        /// <param name="trigger">When this method returns, contains <see cref="Trigger"/>.</param>
        /// <param name="destination">When this method returns, contains <see cref="Destination"/>.</param>
        public void Deconstruct(out AbstractState origin, out AbstractEvent trigger, out AbstractState destination)
        {
            origin = Origin;
            trigger = Trigger;
            destination = Destination;
        }

    }
}