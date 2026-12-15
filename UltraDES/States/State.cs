// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 05-20-2020
// ***********************************************************************

using System;
using System.Linq;

namespace UltraDES
{

    /// <summary>
    /// Represents an atomic (single-component) state of a finite-state automaton, identified by a string alias and a
    /// <see cref="Marking"/>.
    /// </summary>
    /// <remarks>
    /// Two <see cref="State"/> instances are considered equal when both their <see cref="Alias"/> and
    /// <see cref="AbstractState.Marking"/> match. Instances are immutable in their alias and marking once constructed.
    /// </remarks>
    [Serializable]
    public partial class State : AbstractState
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="State"/> class with the specified alias and marking.
        /// </summary>
        /// <param name="alias">
        /// The textual name identifying the state. Should be non-<c>null</c> because <see cref="GetHashCode"/>
        /// delegates to <see cref="string.GetHashCode()"/>.
        /// </param>
        /// <param name="marking">
        /// The marking status of the state. Defaults to <see cref="UltraDES.Marking.Unmarked"/>.
        /// </param>
        public State(string alias, Marking marking = Marking.Unmarked)
        {
            Alias = alias;
            Marking = marking;
        }


        /// <summary>
        /// Gets the textual name identifying this state.
        /// </summary>
        /// <value>The string alias supplied at construction.</value>
        public string Alias { get; }

        /// <summary>
        /// Gets a marked representation of this state.
        /// </summary>
        /// <value>
        /// This instance if it is already marked; otherwise, a new <see cref="State"/> with the same
        /// <see cref="Alias"/> and <see cref="UltraDES.Marking.Marked"/>.
        /// </value>
        public override AbstractState ToMarked => IsMarked ? this : new State(Alias, Marking.Marked);


        /// <summary>
        /// Gets an unmarked representation of this state.
        /// </summary>
        /// <value>
        /// This instance if it is already unmarked; otherwise, a new <see cref="State"/> with the same
        /// <see cref="Alias"/> and <see cref="UltraDES.Marking.Unmarked"/>.
        /// </value>
        public override AbstractState ToUnmarked => !IsMarked ? this : new State(Alias, Marking.Unmarked);

        /// <summary>
        /// Gets a newly allocated single-element array containing this state.
        /// </summary>
        /// <value>An array of length 1 whose sole element is this <see cref="State"/> instance.</value>
        public override AbstractState[] S => new AbstractState[] {this};
        /// <summary>
        /// Gets this atomic state directly, as it is already flattened.
        /// </summary>
        /// <value>This <see cref="State"/> instance.</value>
        public override AbstractState Flatten => this;



        /// <summary>
        /// Determines whether the specified object is a <see cref="State"/> with the same <see cref="Alias"/> and
        /// <see cref="AbstractState.Marking"/> as this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this state, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="State"/> (or derived type) with equal
        /// <see cref="Alias"/> and <see cref="AbstractState.Marking"/>; otherwise, <c>false</c>.
        /// </returns>
        public override bool Equals(object obj)
        {
            if (ReferenceEquals(this, obj)) return true;

            // If parameter cannot be cast to Point return false.
            var p = obj as State;
            if ((object) p == null) return false;

            // Return true if the fields match:
            return Alias == p.Alias && Marking == p.Marking;
        }



        /// <summary>
        /// Merges this state with another state into a <see cref="CompoundState"/>.
        /// </summary>
        /// <param name="s2">The state to append after this state. Must not be <c>null</c>.</param>
        /// <param name="allMarked">
        /// If <c>true</c>, the merged state is marked only if both this state and <paramref name="s2"/> are marked;
        /// if <c>false</c>, it is marked if at least one of them is marked.
        /// </param>
        /// <returns>
        /// A new <see cref="CompoundState"/> whose components are this state followed by <c>s2.S</c>.
        /// </returns>
        /// <remarks>
        /// The resulting marking is computed from the markings of this state and <paramref name="s2"/> directly,
        /// rather than recomputing from the individual components of <paramref name="s2"/>. Time and space complexity
        /// are O(|<paramref name="s2"/>.S|).
        /// </remarks>
        //public override AbstractCompoundState MergeWith(AbstractState s2, bool allMarked) => new CompoundState(new[] { this, s2 }, allMarked);
        public override AbstractCompoundState MergeWith(AbstractState s2, bool allMarked)
        {
            // Use the marking of the two states themselves: s2 may be a compound state whose own marking differs
            // from the marking of its components (e.g. a subset state marked because ONE member is marked).
            var marked = allMarked ? IsMarked && s2.IsMarked : IsMarked || s2.IsMarked;
            return new CompoundState(S.Concat(s2.S).ToArray(), marked ? Marking.Marked : Marking.Unmarked);
        }


        /// <summary>
        /// Returns a hash code derived from <see cref="Alias"/>.
        /// </summary>
        /// <returns>The hash code of <see cref="Alias"/>.</returns>
        public override int GetHashCode() => Alias.GetHashCode();


        /// <summary>
        /// Returns <see cref="Alias"/> as the string representation of this state.
        /// </summary>
        /// <returns>The value of <see cref="Alias"/>.</returns>
        public override string ToString() => Alias;
    }
}