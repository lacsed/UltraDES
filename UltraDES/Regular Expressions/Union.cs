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
    /// Represents the union (alternation, <c>a + b</c>) of two regular expressions, denoting the set union of their
    /// languages.
    /// </summary>
    /// <remarks>
    /// Instances are immutable expression tree nodes and can also be created using the <c>+</c> operator on
    /// <see cref="RegularExpression"/>. Structural equality via <see cref="Equals(object)"/> is commutative with
    /// respect to the two immediate alternatives.
    /// </remarks>
    

    [Serializable]
    public class Union : RegularExpression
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
        /// Initializes a new <see cref="Union"/> representing the alternation of <paramref name="a"/> and
        /// <paramref name="b"/>.
        /// </summary>
        /// <param name="a">
        /// The first alternative regular expression. Must not be <c>null</c> for subsequent operations.
        /// </param>
        /// <param name="b">
        /// The second alternative regular expression. Must not be <c>null</c> for subsequent operations.
        /// </param>
        

        public Union(RegularExpression a, RegularExpression b)
        {
            _a = a;
            _b = b;
        }


        /// <summary>
        /// Computes the natural projection of this union by recursively projecting both alternatives onto events not
        /// in <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <param name="unobservableEvents">
        /// The set of unobservable events to erase (replace with <see cref="Symbol.Epsilon"/>). Must not be <c>null</c>.
        /// </param>
        /// <returns>A new <see cref="Union"/> of the projected alternatives.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="unobservableEvents"/> is <c>null</c> and a leaf <see cref="Symbol"/> is visited.
        /// </exception>
        public override RegularExpression Projection(HashSet<AbstractEvent> unobservableEvents) =>
                    new Union(_a.Projection(unobservableEvents), _b.Projection(unobservableEvents));


        /// <summary>
        /// Gets the result of one algebraic simplification pass on this union.
        /// </summary>
        /// <value>
        /// A simplified <see cref="RegularExpression"/> obtained by applying idempotence, right-association, and
        /// empty-language identity rules.
        /// </value>
        /// <remarks>
        /// Applies rules in order: (1) collapses equal alternatives (<c>a + a = a</c>); (2) re-associates
        /// <c>(x + y) + b</c> into <c>x + (y + b)</c> and immediately invokes <see cref="StepSimplify"/> on the
        /// result; (3) drops <see cref="Symbol.Empty"/> on either side; (4) otherwise recursively simplifies both
        /// alternatives. Takes O(|E|) time on balanced trees and up to O(|E|²) time on deeply left-nested unions,
        /// where |E| is the number of nodes in the subtree.
        /// </remarks>


        public override RegularExpression StepSimplify
        {
            get
            {
                if (_a == _b) return _a;
                if (_a is Union)
                {
                    var u = (Union) _a;
                    return new Union(u._a, new Union(u._b, _b)).StepSimplify;
                }
                if (_a == Symbol.Empty) return _b;
                return _b == Symbol.Empty ? _a : new Union(_a.StepSimplify, _b.StepSimplify);
            }
        }

        
        /// <summary>
        /// Computes an order-independent hash code for this union by XOR-ing the hash codes of its two alternatives.
        /// </summary>
        /// <returns>
        /// A 32-bit signed integer hash code consistent with the commutative <see cref="Equals(object)"/> comparison.
        /// </returns>
        

        public override int GetHashCode() => _a.GetHashCode() ^ _b.GetHashCode();


        /// <summary>
        /// Returns the parenthesized string representation of this union in the form <c>"({a} + {b})"</c>.
        /// </summary>
        /// <returns>A string representing the alternation of the two operands.</returns>
        

        public override string ToString() => $"({_a} + {_b})";


        /// <summary>
        /// Determines whether <paramref name="obj"/> is a <see cref="Union"/> containing the same two alternatives in
        /// either order.
        /// </summary>
        /// <param name="obj">The object to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="Union"/> whose alternatives match this instance's
        /// alternatives in the same or swapped order; otherwise, <c>false</c>.
        /// </returns>
        

        public override bool Equals(object obj)
        {
            if (!(obj is Union)) return false;
            var union1 = this;
            var union2 = (Union) obj;

            return (union1._a == union2._a && union1._b == union2._b) ||
                   (union1._a == union2._b && union1._b == union2._a);
        }

        /// <summary>
        /// Builds the Thompson-style epsilon-NFA fragment for this union by introducing fresh wrapper states
        /// (<c>I_n</c> and <c>F_n</c>) linked via <see cref="Epsilon.EpsilonEvent"/> transitions to both operand
        /// fragments.
        /// </summary>
        /// <value>
        /// A tuple containing the new entry state <c>I_n</c>, the new exit state <c>F_n</c>, and the deferred sequence
        /// combining both child transition sets with the four branching and merging epsilon transitions.
        /// </value>
        /// <remarks>
        /// Increments <see cref="RegularExpression.stateNumber"/> to name the new wrapper states, following Thompson's
        /// construction (Thompson, 1968).
        /// </remarks>
        protected internal override (AbstractState initial, AbstractState final, IEnumerable<Transition> trans) AutomatonTransitions
        {
            get
            {
                stateNumber++;
                var initial = new State($"I_{stateNumber}");
                var final = new State($"F_{stateNumber}");

                var (initial1, final1, trans1) = _a.AutomatonTransitions;
                var (initial2, final2, trans2) = _b.AutomatonTransitions;
                return (initial, final,
                    trans1.Union(trans2).Concat(new Transition[]
                    {
                        (initial, Epsilon.EpsilonEvent, initial1), (initial, Epsilon.EpsilonEvent, initial2),
                        (final1, Epsilon.EpsilonEvent, final), (final2, Epsilon.EpsilonEvent, final)
                    }));
            }
        }

    }
}