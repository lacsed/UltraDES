// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020


using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES
{
    
    /// <summary>
    /// Abstract base class for atomic regular expression symbols, including discrete events
    /// (<see cref="AbstractEvent"/>), the empty string (<see cref="Epsilon"/>), and the empty language
    /// (<see cref="Empty"/>).
    /// </summary>
    /// <remarks>
    /// Serves as a leaf node in a <see cref="RegularExpression"/> tree. Any <see cref="char"/> converts implicitly to
    /// a controllable <see cref="Event"/> symbol via the implicit conversion operator.
    /// </remarks>
    
    [Serializable]
    public abstract class Symbol : RegularExpression
    {

        /// <summary>
        /// Projects this symbol by replacing it with <see cref="Epsilon"/> if it belongs to
        /// <paramref name="unobservableEvents"/>, or returning this symbol unchanged otherwise.
        /// </summary>
        /// <param name="unobservableEvents">
        /// The set of unobservable events to erase. Must not be <c>null</c>.
        /// </param>
        /// <returns>
        /// <see cref="Epsilon"/> if any event in <paramref name="unobservableEvents"/> compares equal to this symbol
        /// under <c>==</c>; otherwise, this <see cref="Symbol"/> instance.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="unobservableEvents"/> is <c>null</c>.
        /// </exception>
        /// <remarks>
        /// Performs a linear scan over <paramref name="unobservableEvents"/> in O(|Sigma_uo|) time.
        /// </remarks>
        public override RegularExpression Projection(HashSet<AbstractEvent> unobservableEvents) =>
            unobservableEvents.Any(uo => uo == this) ? Epsilon : this;

        /// <summary>
        /// Gets this symbol unchanged, as atomic symbols are already in simplest syntactic form.
        /// </summary>
        /// <value>This <see cref="Symbol"/> instance.</value>

        public override RegularExpression StepSimplify => this;


        /// <summary>
        /// Gets the singleton symbol representing the empty string (<c>ε</c>), denoting the language <c>{ε}</c>.
        /// </summary>
        /// <value>The shared <see cref="UltraDES.Epsilon.EpsilonEvent"/> instance.</value>
        

        public static Symbol Epsilon => UltraDES.Epsilon.EpsilonEvent;


        /// <summary>
        /// Gets the singleton symbol representing the empty language (<c>∅</c>), which contains no strings.
        /// </summary>
        /// <value>The shared <see cref="UltraDES.Empty.EmptyEvent"/> instance.</value>
        

        public static Symbol Empty => UltraDES.Empty.EmptyEvent;


        /// <summary>
        /// Returns the string representation of this symbol.
        /// </summary>
        /// <returns>A string identifying this symbol.</returns>
        
        

        public abstract override string ToString();

        
        /// <summary>
        /// Returns a hash code for this symbol.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code consistent with <see cref="Equals(object)"/>.</returns>
        
        

        public abstract override int GetHashCode();

        
        /// <summary>
        /// Determines whether the specified object is equal to this symbol.
        /// </summary>
        /// <param name="obj">The object to compare with this symbol, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> represents the same symbol; otherwise, <c>false</c>.
        /// </returns>
        
        

        public abstract override bool Equals(object obj);

        /// <summary>
        /// Implicitly converts a character into a controllable <see cref="Event"/> symbol whose alias is that single
        /// character.
        /// </summary>
        /// <param name="d">The character to wrap as an event symbol.</param>
        /// <returns>
        /// A new <see cref="Event"/> with alias <c>d.ToString()</c> and
        /// <see cref="Controllability.Controllable"/> controllability.
        /// </returns>
        public static implicit operator Symbol(char d) => new Event(d.ToString(), Controllability.Controllable);

        /// <summary>
        /// Builds the atomic Thompson-style epsilon-NFA fragment for this symbol with fresh initial and final states.
        /// </summary>
        /// <value>
        /// A tuple containing new states <c>I_n</c> and <c>F_n</c> and either an empty transition array (when this
        /// symbol is <see cref="UltraDES.Empty"/>, leaving <c>F_n</c> unreachable) or a single transition from
        /// <c>I_n</c> to <c>F_n</c> triggered by this symbol's event.
        /// </value>
        /// <remarks>
        /// Increments <see cref="RegularExpression.stateNumber"/> to allocate unique state names. If this instance is
        /// already an <see cref="AbstractEvent"/> (including <see cref="UltraDES.Epsilon"/>), it is used directly as
        /// the trigger; otherwise a new controllable <see cref="Event"/> is created from <see cref="ToString()"/>.
        /// Implements the base case of Thompson's construction (Thompson, 1968) in O(1) time and space.
        /// </remarks>
        protected internal override (AbstractState initial, AbstractState final, IEnumerable<Transition> trans) AutomatonTransitions
        {
            get
            {
                stateNumber++;
                var initial = new State($"I_{stateNumber}");
                var final = new State($"F_{stateNumber}");

                // The regular expression ∅ denotes the empty language: it has no transition at all
                // (its final state is unreachable) and must not introduce a pseudo-event in the alphabet.
                if (this is UltraDES.Empty) return (initial, final, new Transition[0]);

                var e = this is AbstractEvent ev
                    ? ev
                    : new Event(ToString(), Controllability.Controllable);

                return (initial, final, new Transition[] {(initial, e, final)});
            }
        }

    }
}