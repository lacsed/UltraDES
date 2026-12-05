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
    /// Represents the concatenation (<c>a · b</c>) of two regular expressions, denoting all strings formed by a string
    /// from the first expression followed by a string from the second.
    /// </summary>
    /// <remarks>
    /// Instances are immutable expression tree nodes and can also be created using the <c>*</c> operator on
    /// <see cref="RegularExpression"/>.
    /// </remarks>
    

    [Serializable]
    public class Concatenation : RegularExpression
    {
        /// <summary>
        /// a.
        /// </summary>
        private readonly RegularExpression _a;
        /// <summary>
        /// The b.
        /// </summary>
        private readonly RegularExpression _b;

        
        /// <summary>
        /// Initializes a new <see cref="Concatenation"/> representing <paramref name="a"/> followed by
        /// <paramref name="b"/>.
        /// </summary>
        /// <param name="a">
        /// The prefix (left-hand) regular expression. Must not be <c>null</c> for subsequent operations.
        /// </param>
        /// <param name="b">
        /// The suffix (right-hand) regular expression. Must not be <c>null</c> for subsequent operations.
        /// </param>
        

        public Concatenation(RegularExpression a, RegularExpression b)
        {
            _a = a;
            _b = b;
        }

        /// <summary>
        /// Computes the natural projection of this concatenation by recursively projecting both operands onto events
        /// not in <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <param name="unobservableEvents">
        /// The set of unobservable events to erase (replace with <see cref="Symbol.Epsilon"/>). Must not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A new <see cref="Concatenation"/> of the projected prefix and suffix subexpressions.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="unobservableEvents"/> is <c>null</c> and a leaf <see cref="Symbol"/> is visited.
        /// </exception>
        public override RegularExpression Projection(HashSet<AbstractEvent> unobservableEvents) =>
            new Concatenation(_a.Projection(unobservableEvents), _b.Projection(unobservableEvents));



        /// <summary>
        /// Gets the result of one algebraic simplification pass on this concatenation.
        /// </summary>
        /// <value>
        /// A simplified <see cref="RegularExpression"/> obtained by applying right-association, epsilon identity, and
        /// empty-language annihilation rules.
        /// </value>
        /// <remarks>
        /// Applies rules in order: (1) re-associates <c>(x · y) · b</c> into <c>x · (y · b)</c> and immediately
        /// invokes <see cref="StepSimplify"/> on the result; (2) eliminates <see cref="Symbol.Epsilon"/> on either
        /// side; (3) returns <see cref="Symbol.Empty"/> if either operand is <see cref="Symbol.Empty"/>; (4) otherwise
        /// simplifies both operands recursively. Takes O(|E|) time on balanced trees and up to O(|E|²) time on deeply
        /// left-nested concatenations, where |E| is the number of nodes in the subtree.
        /// </remarks>


        public override RegularExpression StepSimplify
        {
            get
            {
                if (_a is Concatenation)
                {
                    var c = (Concatenation) _a;
                    return new Concatenation(c._a, new Concatenation(c._b, _b)).StepSimplify;
                }
                if (_a == Symbol.Epsilon) return _b.StepSimplify;
                if (_b == Symbol.Epsilon) return _a.StepSimplify;
                if (_a == Symbol.Empty) return Symbol.Empty;
                if (_b == Symbol.Empty) return Symbol.Empty;
                return new Concatenation(_a.StepSimplify, _b.StepSimplify);
            }
        }

        
        /// <summary>
        /// Computes a hash code for this concatenation by combining the hash codes of its two operands with bitwise XOR.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code for this concatenation.</returns>
        

        public override int GetHashCode()
        {
            return _a.GetHashCode() ^ _b.GetHashCode();
        }

        
        /// <summary>
        /// Returns the dot-separated string representation of this concatenation (<c>"{a}.{b}"</c>).
        /// </summary>
        /// <returns>A string representing the concatenation of the two operands.</returns>
        

        public override string ToString() => $"{_a}.{_b}";


        /// <summary>
        /// Determines whether <paramref name="obj"/> is a <see cref="Concatenation"/> with structurally equal prefix
        /// and suffix operands in the same order.
        /// </summary>
        /// <param name="obj">The object to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="Concatenation"/> whose left and right subexpressions
        /// equal those of this instance; otherwise, <c>false</c>.
        /// </returns>
        

        public override bool Equals(object obj)
        {
            if (!(obj is Concatenation)) return false;
            var concat1 = this;
            var concat2 = (Concatenation) obj;

            return concat1._a == concat2._a && concat1._b == concat2._b;
        }

        /// <summary>
        /// Builds the Thompson-style epsilon-NFA fragment for this concatenation by linking the left fragment's final
        /// state to the right fragment's initial state via an <see cref="Epsilon.EpsilonEvent"/> transition.
        /// </summary>
        /// <value>
        /// A tuple containing the left fragment's initial state, the right fragment's final state, and the combined
        /// deferred transition sequence.
        /// </value>
        /// <remarks>
        /// Follows Thompson's construction (Thompson, 1968) for concatenation without introducing extra wrapper states.
        /// </remarks>
        protected internal override (AbstractState initial, AbstractState final, IEnumerable<Transition> trans) AutomatonTransitions
        {
            get
            {
                var (initial1, final1, trans1) = _a.AutomatonTransitions;
                var (initial2, final2, trans2) = _b.AutomatonTransitions;
                return (initial1, final2, trans1.Union(trans2).Append((final1, Epsilon.EpsilonEvent, initial2)));
            }
        }

    }
}