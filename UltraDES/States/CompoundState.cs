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
using System.Text;

namespace UltraDES
{

    /// <summary>
    /// Represents a compound state formed by an ordered array of constituent <see cref="AbstractState"/> instances.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The component array passed to the constructors is stored by reference without defensive copying, and its
    /// hash code is precomputed once during construction so that <see cref="GetHashCode"/> runs in O(1) time.
    /// Callers must not mutate the array returned by <see cref="S"/> after constructing a <see cref="CompoundState"/>.
    /// </para>
    /// <para>
    /// Two <see cref="CompoundState"/> instances are equal if and only if they have the same number of components,
    /// pairwise-equal components in the same order, and identical <see cref="AbstractState.Marking"/>.
    /// </para>
    /// </remarks>
    [Serializable]
    public class CompoundState : AbstractCompoundState
    {

        /// <summary>
        /// The hashcode
        /// </summary>
        private readonly int _hashcode;


        /// <summary>
        /// Initializes a new instance of the <see cref="CompoundState"/> class from an array of component states,
        /// deriving its marking from the components.
        /// </summary>
        /// <param name="s">
        /// The ordered array of constituent states. Stored directly without copying; must not be <c>null</c> and must
        /// not contain <c>null</c> elements.
        /// </param>
        /// <param name="allMarked">
        /// If <c>true</c>, this state is marked only if every element of <paramref name="s"/> is marked (conjunction;
        /// vacuously marked if <paramref name="s"/> is empty). If <c>false</c>, this state is marked if at least one
        /// element of <paramref name="s"/> is marked (disjunction; unmarked if <paramref name="s"/> is empty).
        /// </param>
        /// <remarks>
        /// Precomputes the cached hash code and marking in O(|<paramref name="s"/>|) time and O(1) auxiliary space.
        /// </remarks>
        public CompoundState(AbstractState[] s, bool allMarked = true)
        {
            S = s;
            _hashcode = 0;
            var marked = allMarked;
            foreach (var q in S)
            {
                if(allMarked) marked &= q.IsMarked;
                else marked |= q.IsMarked;
                var hash = q.GetHashCode();
                _hashcode = 7 * (_hashcode ^ hash) + 3 * hash;
            }
            Marking = marked ? Marking.Marked : Marking.Unmarked;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="CompoundState"/> class from an array of component states with
        /// an explicit marking.
        /// </summary>
        /// <param name="s">
        /// The ordered array of constituent states. Stored directly without copying; must not be <c>null</c> and must
        /// not contain <c>null</c> elements.
        /// </param>
        /// <param name="marking">The explicit <see cref="Marking"/> to assign to this compound state.</param>
        /// <remarks>
        /// Precomputes the cached hash code in O(|<paramref name="s"/>|) time and O(1) auxiliary space.
        /// </remarks>
        public CompoundState(AbstractState[] s, Marking marking)
        {
            S = s;
            _hashcode = 0;
            foreach (var t in S)
            {
                var hash = t.GetHashCode();
                _hashcode = 7 * (_hashcode ^ hash) + 3 * hash;
            }
            Marking = marking;
        }


        /// <summary>
        /// Gets the backing array of constituent states that form this compound state.
        /// </summary>
        /// <value>
        /// The ordered <see cref="AbstractState"/> array supplied at construction. The returned array is the live
        /// backing reference and should not be modified.
        /// </value>
        public override AbstractState[] S { get; }



        /// <summary>
        /// Gets a newly created atomic <see cref="State"/> whose alias is the pipe-delimited string returned by
        /// <see cref="ToString"/> and whose marking matches <see cref="AbstractState.Marking"/>.
        /// </summary>
        /// <value>A new atomic <see cref="State"/> representing this compound state.</value>
        public override AbstractState Flatten => new State(this.ToString(), this.Marking);



        /// <summary>
        /// Gets a marked representation of this compound state.
        /// </summary>
        /// <value>
        /// This instance if it is already marked; otherwise, a new <see cref="CompoundState"/> sharing the same
        /// <see cref="S"/> array with <see cref="UltraDES.Marking.Marked"/>.
        /// </value>
        public override AbstractState ToMarked => IsMarked ? this : new CompoundState(S, Marking.Marked);


        /// <summary>
        /// Gets an unmarked representation of this compound state.
        /// </summary>
        /// <value>
        /// This instance if it is already unmarked; otherwise, a new <see cref="CompoundState"/> sharing the same
        /// <see cref="S"/> array with <see cref="UltraDES.Marking.Unmarked"/>.
        /// </value>
        public override AbstractState ToUnmarked => !IsMarked ? this : new CompoundState(S, Marking.Unmarked);


        /// <summary>
        /// Determines whether the specified object is a <see cref="CompoundState"/> with equal components in the same
        /// order and equal <see cref="AbstractState.Marking"/>.
        /// </summary>
        /// <param name="obj">The object to compare with this compound state, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="CompoundState"/> with matching component sequence
        /// and marking; otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Short-circuits on reference equality, cached hash code mismatch, and component count mismatch before
        /// comparing elements pairwise. Worst-case time complexity is O(|<see cref="S"/>|) and space complexity is O(1).
        /// </remarks>
        public override bool Equals(object obj)
        {
            if (ReferenceEquals(this, obj)) return true;

            // If parameter cannot be cast to Point return false.
            var p = obj as CompoundState;
            if ((object) p == null) return false;

            if (_hashcode != p._hashcode || S.Length != p.S.Length) return false;

            if (S.Where((t, i) => t != p.S[i]).Any())
            {
                return false;
            }

            return Marking == p.Marking;
        }


        /// <summary>
        /// Merges this compound state with another state by concatenating their component arrays.
        /// </summary>
        /// <param name="s2">The state whose components are appended after <see cref="S"/>. Must not be <c>null</c>.</param>
        /// <param name="allMarked">
        /// If <c>true</c>, the merged state is marked only if both this state and <paramref name="s2"/> are marked;
        /// if <c>false</c>, it is marked if at least one of them is marked.
        /// </param>
        /// <returns>
        /// A new <see cref="CompoundState"/> containing all elements of <see cref="S"/> followed by all elements of
        /// <c>s2.S</c>.
        /// </returns>
        /// <remarks>
        /// Time and space complexity are O(|<see cref="S"/>| + |<paramref name="s2"/>.S|).
        /// </remarks>
        public override AbstractCompoundState MergeWith(AbstractState s2, bool allMarked = true)
        {
            var marked = allMarked ? IsMarked && s2.IsMarked : IsMarked || s2.IsMarked;
            return new CompoundState(S.Concat(s2.S).ToArray(), marked ? Marking.Marked : Marking.Unmarked);
        }



        /// <summary>
        /// Returns the precomputed hash code of this compound state's component sequence.
        /// </summary>
        /// <returns>The cached 32-bit signed integer hash code computed at construction in O(1) time.</returns>
        public override int GetHashCode() => _hashcode;

        /// <summary>
        /// Returns a pipe-delimited string formed by concatenating the string representations of all component states.
        /// </summary>
        /// <returns>
        /// A string of the form <c>"s0|s1|...|sk"</c> built from <see cref="S"/>.
        /// </returns>
        /// <exception cref="IndexOutOfRangeException">Thrown if <see cref="S"/> is empty.</exception>
        public override string ToString()
        {
            var sb = new StringBuilder(S[0].ToString());
            for (var i = 1; i < S.Length; ++i)
            {
                sb.Append("|");
                sb.Append(S[i]);
            }
            return sb.ToString();
        }
    }
}