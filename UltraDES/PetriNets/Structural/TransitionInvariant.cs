#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a semipositive transition invariant (T-invariant) <c>x ≥ 0, x ≠ 0</c> satisfying
    /// <c>C · x = 0</c>, which represents a firing-count vector whose execution returns a marking to itself
    /// whenever an enabling firing sequence exists.
    /// </summary>
    /// <param name="Weights">
    /// The non-negative integer firing count assigned to each transition in the invariant. Transitions absent
    /// from this dictionary implicitly have count <c>0</c>.
    /// </param>
    /// <remarks>
    /// <para>
    /// Invariants returned by <see cref="PetriNet.TransitionInvariants(int)"/> store only strictly positive counts
    /// (the support) in canonical form (divided by the greatest common divisor of all counts).
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989. doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public sealed record TransitionInvariant(IReadOnlyDictionary<Transition, int> Weights)
    {
        private IReadOnlyCollection<Transition>? _support;

        /// <summary>
        /// Gets the firing count assigned to <paramref name="transition"/>, or <c>0</c> if the transition is
        /// outside the support.
        /// </summary>
        /// <param name="transition">The transition to query. Must not be <c>null</c>.</param>
        /// <returns>The integer firing count for <paramref name="transition"/>, or <c>0</c> if absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transition"/> is <c>null</c>.</exception>
        public int this[Transition transition]
        {
            get
            {
                if (transition is null) throw new ArgumentNullException(nameof(transition));
                return Weights.TryGetValue(transition, out int w) ? w : 0;
            }
        }

        /// <summary>
        /// Gets the support <c>||x|| = { t ∈ T : x(t) &gt; 0 }</c> of this transition invariant, sorted
        /// deterministically by transition name (<see cref="StringComparer.Ordinal"/>).
        /// </summary>
        public IReadOnlyCollection<Transition> Support =>
            _support ??= Weights
                .Where(kvp => kvp.Value > 0)
                .Select(kvp => kvp.Key)
                .OrderBy(t => t.ToString(), StringComparer.Ordinal)
                .ToArray();

        /// <inheritdoc />
        public bool Equals(TransitionInvariant? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;

            int nonZeroThis = 0;
            foreach (var kvp in Weights)
            {
                if (kvp.Value == 0) continue;
                nonZeroThis++;
                if (!other.Weights.TryGetValue(kvp.Key, out int ov) || ov != kvp.Value)
                    return false;
            }

            int nonZeroOther = 0;
            foreach (var kvp in other.Weights)
                if (kvp.Value != 0) nonZeroOther++;

            return nonZeroThis == nonZeroOther;
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 0;
                foreach (var kvp in Weights)
                {
                    if (kvp.Value == 0) continue;
                    hash ^= (kvp.Key.GetHashCode() * 397) ^ kvp.Value.GetHashCode();
                }
                return hash;
            }
        }

        /// <summary>
        /// Formats the invariant as a linear expression over its support, e.g. <c>"t1 + 2*t3"</c>.
        /// </summary>
        /// <returns>A human-readable string representation of the invariant.</returns>
        public override string ToString()
        {
            var terms = Weights
                .Where(kvp => kvp.Value != 0)
                .OrderBy(kvp => kvp.Key.ToString(), StringComparer.Ordinal)
                .ToArray();

            if (terms.Length == 0) return "0";

            var sb = new StringBuilder();
            for (int i = 0; i < terms.Length; i++)
            {
                var (transition, w) = (terms[i].Key, terms[i].Value);
                if (i > 0)
                    sb.Append(w < 0 ? " - " : " + ");
                else if (w < 0)
                    sb.Append('-');

                int absW = Math.Abs(w);
                if (absW == 1)
                    sb.Append(transition);
                else
                    sb.Append(absW).Append('*').Append(transition);
            }

            return sb.ToString();
        }
    }
}
