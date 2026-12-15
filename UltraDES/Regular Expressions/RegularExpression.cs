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
    /// Abstract base class representing a regular expression over an alphabet of discrete-event symbols.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Regular expressions are constructed from atomic <see cref="Symbol"/> leaves (including
    /// <see cref="Symbol.Epsilon"/> and <see cref="Symbol.Empty"/>) combined with <see cref="Union"/> (<c>+</c>),
    /// <see cref="Concatenation"/> (<c>*</c>), and <see cref="KleeneStar"/> (<see cref="Kleene"/>).
    /// Expressions support syntactic simplification (<see cref="Simplify"/>), natural projection onto observable
    /// events (<see cref="Projection(HashSet{AbstractEvent})"/>), and conversion to a deterministic finite automaton
    /// (<see cref="ToDFA"/>).
    /// </para>
    /// <para>
    /// Reference: J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and
    /// Computation", 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
    /// </para>
    /// </remarks>
    

    [Serializable]
    public abstract partial class RegularExpression
    {
        /// <summary>
        /// Monotonically incremented counter used to generate unique state names (<c>I_n</c> and <c>F_n</c>)
        /// during Thompson-style epsilon-NFA construction in <see cref="AutomatonTransitions"/>.
        /// </summary>
        /// <remarks>
        /// Reset to <c>0</c> under an internal synchronization lock by <see cref="ToDFA"/> before building an
        /// automaton. Subclasses that allocate fresh intermediate states in <see cref="AutomatonTransitions"/>
        /// increment this counter.
        /// </remarks>
        protected static int stateNumber = 0;
        private static object obj = new object();

        /// <summary>
        /// Computes the natural projection of this regular expression by erasing every event in
        /// <paramref name="unobservableEvents"/> (replacing each matching symbol with <see cref="Symbol.Epsilon"/>).
        /// </summary>
        /// <param name="unobservableEvents">
        /// The set of unobservable events to erase. Must not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A <see cref="RegularExpression"/> denoting the projected language over the remaining observable events.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="unobservableEvents"/> is <c>null</c> and a leaf <see cref="Symbol"/> is visited.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Recursively traverses the expression tree and replaces every leaf symbol found in
        /// <paramref name="unobservableEvents"/> with <see cref="Symbol.Epsilon"/>. The returned expression is not
        /// automatically simplified; access <see cref="Simplify"/> to apply algebraic reductions.
        /// </para>
        /// <para>
        /// Time complexity is O(|E| · |Sigma_uo|), where |E| is the number of nodes in the expression tree and
        /// |Sigma_uo| is the cardinality of <paramref name="unobservableEvents"/> (each leaf performs a linear scan).
        /// Space complexity is O(|E|) for the newly allocated expression tree.
        /// </para>
        /// <para>
        /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
        /// 2008. doi:10.1007/978-0-387-68612-7
        /// </para>
        /// </remarks>
        public abstract RegularExpression Projection(HashSet<AbstractEvent> unobservableEvents);

        /// <summary>
        /// Gets the result of applying one pass of local algebraic simplification rules to this regular expression.
        /// </summary>
        /// <value>
        /// A <see cref="RegularExpression"/> after a single simplification pass, or an equal expression if no local
        /// rewrite rule applies.
        /// </value>
        /// <remarks>
        /// Applies identities for <see cref="Symbol.Empty"/> and <see cref="Symbol.Epsilon"/>, right-association of
        /// left-nested unions and concatenations, immediate union idempotence (<c>a + a = a</c>), and trivial Kleene
        /// closures (<c>∅* = ε</c>, <c>ε* = ε</c>). Use <see cref="Simplify"/> to iterate until a fixed point.
        /// </remarks>


        public abstract RegularExpression StepSimplify { get; }

        
        /// <summary>
        /// Gets the simplified form of this regular expression obtained by iterating <see cref="StepSimplify"/> until
        /// a fixed point is reached.
        /// </summary>
        /// <value>
        /// A <see cref="RegularExpression"/> invariant under <see cref="StepSimplify"/> (i.e.,
        /// <c>result.StepSimplify == result</c>).
        /// </value>
        /// <remarks>
        /// <para>
        /// Algorithm: Repeatedly computes <c>sim = exp.StepSimplify</c> while <c>sim != exp</c> under structural
        /// equality. The receiver is not mutated.
        /// </para>
        /// <para>
        /// Because the rewrite rules are purely syntactic (without distributivity or full language equivalence),
        /// distinct expressions denoting the same language may simplify to different forms. Each pass takes up to
        /// O(|E|²) time in the worst case on deeply left-nested trees (where |E| is the number of nodes), and the
        /// iteration terminates because every rewrite decreases node count or left-nesting depth.
        /// </para>
        /// </remarks>
        

        public RegularExpression Simplify
        {
            get
            {
                var exp = this;
                var sim = exp.StepSimplify;

                while (sim != exp)
                {
                    exp = sim;
                    sim = exp.StepSimplify;
                }

                return sim;
            }
        }

        
        /// <summary>
        /// Returns a hash code for this regular expression based on its syntactic structure.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code consistent with <see cref="Equals(object)"/>.</returns>
        

        public abstract override int GetHashCode();

        
        /// <summary>
        /// Returns an algebraic string representation of this regular expression.
        /// </summary>
        /// <returns>
        /// A string formatting unions with <c>+</c>, concatenations with <c>.</c>, and Kleene closures with
        /// <c>(...)*</c>.
        /// </returns>
        

        public abstract override string ToString();

        
        /// <summary>
        /// Determines whether the specified object is structurally equal to this regular expression.
        /// </summary>
        /// <param name="obj">The object to compare with this regular expression, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="RegularExpression"/> of the same syntactic kind with
        /// equal operands; otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Comparison is syntactic rather than language-theoretic, except that <see cref="Union"/> treats its two
        /// immediate alternatives symmetrically.
        /// </remarks>
        

        public abstract override bool Equals(object obj);

        
        /// <summary>
        /// Determines whether two <see cref="RegularExpression"/> instances are structurally equal.
        /// </summary>
        /// <param name="a">The first regular expression to compare, or <c>null</c>.</param>
        /// <param name="b">The second regular expression to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both operands are <c>null</c>, refer to the same instance, or compare equal via
        /// <see cref="Equals(object)"/>; otherwise, <c>false</c>.
        /// </returns>
        

        public static bool operator ==(RegularExpression a, RegularExpression b)
        {
            if (ReferenceEquals(a, b)) return true;
            return !ReferenceEquals(a, null) && a.Equals(b);
        }

        
        /// <summary>
        /// Determines whether two <see cref="RegularExpression"/> instances are not structurally equal.
        /// </summary>
        /// <param name="a">The first regular expression to compare, or <c>null</c>.</param>
        /// <param name="b">The second regular expression to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="a"/> and <paramref name="b"/> are not structurally equal; otherwise,
        /// <c>false</c>.
        /// </returns>
        

        public static bool operator !=(RegularExpression a, RegularExpression b)
        {
            return !(a == b);
        }

        
        /// <summary>
        /// Constructs the union (alternation) of two regular expressions, denoting <c>L(a) ∪ L(b)</c>.
        /// </summary>
        /// <param name="a">The left-hand regular expression operand.</param>
        /// <param name="b">The right-hand regular expression operand.</param>
        /// <returns>A new <see cref="Union"/> combining <paramref name="a"/> and <paramref name="b"/>.</returns>
        

        public static RegularExpression operator +(RegularExpression a, RegularExpression b)
        {
            return new Union(a, b);
        }

        
        /// <summary>
        /// Constructs the concatenation of two regular expressions, denoting <c>L(a) · L(b)</c>.
        /// </summary>
        /// <param name="a">The prefix (left-hand) regular expression operand.</param>
        /// <param name="b">The suffix (right-hand) regular expression operand.</param>
        /// <returns>A new <see cref="Concatenation"/> of <paramref name="a"/> followed by <paramref name="b"/>.</returns>
        

        public static RegularExpression operator *(RegularExpression a, RegularExpression b)
        {
            return new Concatenation(a, b);
        }

        /// <summary>
        /// Gets a new <see cref="KleeneStar"/> representing zero or more repetitions of this regular expression.
        /// </summary>
        /// <value>A new <see cref="KleeneStar"/> wrapping this expression.</value>
        public RegularExpression Kleene => new KleeneStar(this);

        /// <summary>
        /// Gets the Thompson-style epsilon-NFA fragment for this regular expression, consisting of a single initial
        /// state, a single accepting state, and its transitions.
        /// </summary>
        /// <value>
        /// A tuple <c>(initial, final, trans)</c> giving the entry state, the unique accepting state, and the
        /// transition sequence (which may include <see cref="Epsilon.EpsilonEvent"/> transitions).
        /// </value>
        /// <remarks>
        /// <para>
        /// Recursively builds an epsilon-NFA fragment following the structure of the expression tree, allocating
        /// uniquely named states via <see cref="stateNumber"/>. Note that <see cref="KleeneStar.AutomatonTransitions"/>
        /// deviates from textbook Thompson construction by reusing the inner initial state directly instead of adding
        /// fresh outer entry/exit states.
        /// </para>
        /// <para>
        /// Reference: K. Thompson, "Programming Techniques: Regular expression search algorithm", Communications of
        /// the ACM 11(6), 419-422, 1968. doi:10.1145/363347.363387
        /// </para>
        /// </remarks>
        protected internal abstract (AbstractState initial, AbstractState final, IEnumerable<Transition> trans) AutomatonTransitions { get; }

        /// <summary>
        /// Converts this regular expression into an equivalent <see cref="DeterministicFiniteAutomaton"/> whose marked
        /// language equals the language denoted by this expression.
        /// </summary>
        /// <value>
        /// A newly constructed <see cref="DeterministicFiniteAutomaton"/> named after <see cref="ToString()"/>.
        /// </value>
        /// <remarks>
        /// <para>
        /// Algorithm: Acquires a static lock, resets <see cref="stateNumber"/> to <c>0</c>, builds the epsilon-NFA
        /// fragment via <see cref="AutomatonTransitions"/>, replaces the fragment's <c>final</c> state with its marked
        /// counterpart (<c>final.ToMarked</c>), wraps the transitions in a
        /// <see cref="NondeterministicFiniteAutomaton"/>, and applies subset construction via
        /// <see cref="NondeterministicFiniteAutomaton.Determinize"/>.
        /// </para>
        /// <para>
        /// Thread safety and caching: Calls are serialized via an internal static lock because
        /// <see cref="stateNumber"/> is static. Results are not cached; each access builds a new DFA.
        /// </para>
        /// <para>
        /// Complexity: The intermediate NFA has O(|E|) states and transitions, where |E| is the number of nodes in the
        /// expression tree. Determinization via subset construction takes O(2^|Q_N| · |Sigma|) worst-case time and
        /// space, where |Q_N| = O(|E|) is the NFA state count and |Sigma| is the alphabet size.
        /// </para>
        /// <para>
        /// Reference: K. Thompson, "Programming Techniques: Regular expression search algorithm", Communications of
        /// the ACM 11(6), 419-422, 1968. doi:10.1145/363347.363387
        /// </para>
        /// </remarks>
        public DeterministicFiniteAutomaton ToDFA
        {
            get
            {
                lock (obj)
                {
                    stateNumber = 0;
                    var (initial, final, trans) = AutomatonTransitions;

                    var finalm = final.ToMarked;
                    if (initial == final) initial = finalm;

                    trans = trans.Select(t => new Transition(t.Origin == final ? finalm : t.Origin, t.Trigger,
                        t.Destination == final ? finalm : t.Destination)).ToArray();

                    return new NondeterministicFiniteAutomaton(trans, initial, $"{ToString()}").Determinize;
                }
            }
        }


    }
}