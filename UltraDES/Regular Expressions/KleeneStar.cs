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
    /// Represents the Kleene closure (<c>a*</c>) of a regular expression, denoting zero or more repetitions of strings
    /// from the inner expression.
    /// </summary>
    /// <remarks>
    /// Instances are immutable expression tree nodes and can also be created via
    /// <see cref="RegularExpression.Kleene"/>.
    /// </remarks>
    

    [Serializable]
    public class KleeneStar : RegularExpression
    {
        /// <summary>
        /// a.
        /// </summary>
        private readonly RegularExpression _a;

        /// <summary>
        /// Computes the natural projection of this Kleene closure by projecting its inner expression onto events not in
        /// <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <param name="unobservableEvents">
        /// The set of unobservable events to erase (replace with <see cref="Symbol.Epsilon"/>). Must not be <c>null</c>.
        /// </param>
        /// <returns>A new <see cref="KleeneStar"/> wrapping the projected inner expression.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="unobservableEvents"/> is <c>null</c> and a leaf <see cref="Symbol"/> is visited.
        /// </exception>
        public override RegularExpression Projection(HashSet<AbstractEvent> unobservableEvents) =>
            new KleeneStar(_a.Projection(unobservableEvents));


        /// <summary>
        /// Initializes a new <see cref="KleeneStar"/> representing zero or more repetitions of <paramref name="a"/>.
        /// </summary>
        /// <param name="a">
        /// The inner regular expression to close under Kleene star. Must not be <c>null</c> for subsequent operations.
        /// </param>


        public KleeneStar(RegularExpression a)
        {
            _a = a;
        }

        
        /// <summary>
        /// Gets the result of one algebraic simplification pass on this Kleene closure.
        /// </summary>
        /// <value>
        /// <see cref="Symbol.Epsilon"/> if the inner expression is <see cref="Symbol.Empty"/> or
        /// <see cref="Symbol.Epsilon"/>; otherwise, a new <see cref="KleeneStar"/> wrapping the inner expression's
        /// <see cref="RegularExpression.StepSimplify"/>.
        /// </value>
        /// <remarks>
        /// Implements the identities <c>∅* = ε</c> and <c>ε* = ε</c>. Nested stars such as <c>(a*)*</c> are not
        /// collapsed by this rule.
        /// </remarks>
        

        public override RegularExpression StepSimplify
        {
            get
            {
                if (_a == Symbol.Empty) return Symbol.Epsilon;
                if (_a == Symbol.Epsilon) return Symbol.Epsilon;
                return new KleeneStar(_a.StepSimplify);
            }
        }

        
        /// <summary>
        /// Returns the hash code of the inner regular expression.
        /// </summary>
        /// <returns>The 32-bit signed integer hash code of the inner operand.</returns>
        

        public override int GetHashCode()
        {
            return _a.GetHashCode();
        }

        
        /// <summary>
        /// Returns the string representation of this Kleene closure in the form <c>"({a})*"</c>.
        /// </summary>
        /// <returns>The parenthesized inner expression followed by <c>*</c>.</returns>
        

        public override string ToString()
        {
            return string.Format("({0})*", _a);
        }

        
        /// <summary>
        /// Determines whether <paramref name="obj"/> is a <see cref="KleeneStar"/> with a structurally equal inner
        /// expression.
        /// </summary>
        /// <param name="obj">The object to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="KleeneStar"/> whose inner operand equals this
        /// instance's operand; otherwise, <c>false</c>.
        /// </returns>
        

        public override bool Equals(object obj)
        {
            if (!(obj is KleeneStar)) return false;
            return _a == ((KleeneStar) obj)._a;
        }

        /// <summary>
        /// Builds the epsilon-NFA fragment for this Kleene closure by adding a feedback
        /// <see cref="Epsilon.EpsilonEvent"/> transition from the inner fragment's final state back to its initial
        /// state.
        /// </summary>
        /// <value>
        /// A tuple whose <c>initial</c> and <c>final</c> states are both the inner fragment's initial state, together
        /// with the inner transitions plus the feedback epsilon transition.
        /// </value>
        /// <remarks>
        /// Unlike textbook Thompson construction (Thompson, 1968), which allocates dedicated outer entry and exit
        /// wrapper states, this implementation reuses the inner fragment's initial state as both the start and
        /// accepting state of the closure.
        /// </remarks>
        protected internal override (AbstractState initial, AbstractState final, IEnumerable<Transition> trans) AutomatonTransitions
        {
            get
            {
                var (initial, final, trans) = _a.AutomatonTransitions;
                return (initial, initial, trans.Append((final, Epsilon.EpsilonEvent, initial)));
            }
        }

    }
}