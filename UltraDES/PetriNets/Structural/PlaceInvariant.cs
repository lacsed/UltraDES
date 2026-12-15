#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a semipositive place invariant (P-invariant / S-invariant) <c>y ≥ 0, y ≠ 0</c> satisfying
    /// <c>y^T · C = 0</c>, which defines a weighted token conservation law <c>y^T · M = y^T · M_0</c> across all
    /// reachable markings <c>M</c>.
    /// </summary>
    /// <param name="Weights">
    /// The non-negative integer weight assigned to each place in the invariant. Places absent from this dictionary
    /// implicitly have weight <c>0</c>.
    /// </param>
    /// <remarks>
    /// <para>
    /// Invariants returned by <see cref="PetriNet.PlaceInvariants(int)"/> store only strictly positive weights
    /// (the support) in canonical form (divided by the greatest common divisor of all weights).
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989. doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public sealed record PlaceInvariant(IReadOnlyDictionary<Place, int> Weights)
    {
        private IReadOnlyCollection<Place>? _support;

        /// <summary>
        /// Gets the weight assigned to <paramref name="place"/>, or <c>0</c> if the place is outside the support.
        /// </summary>
        /// <param name="place">The place to query. Must not be <c>null</c>.</param>
        /// <returns>The integer weight for <paramref name="place"/>, or <c>0</c> if absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <c>null</c>.</exception>
        public int this[Place place]
        {
            get
            {
                if (place is null) throw new ArgumentNullException(nameof(place));
                return Weights.TryGetValue(place, out int w) ? w : 0;
            }
        }

        /// <summary>
        /// Gets the support <c>||y|| = { p ∈ P : y(p) &gt; 0 }</c> of this place invariant, sorted deterministically
        /// by place name (<see cref="StringComparer.Ordinal"/>).
        /// </summary>
        public IReadOnlyCollection<Place> Support =>
            _support ??= Weights
                .Where(kvp => kvp.Value > 0)
                .Select(kvp => kvp.Key)
                .OrderBy(p => p.ToString(), StringComparer.Ordinal)
                .ToArray();

        /// <summary>
        /// Evaluates the weighted token sum <c>y^T · M = Σ_p y(p) · M(p)</c> at marking <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The marking to evaluate. Must not be <c>null</c>.</param>
        /// <returns>The weighted token sum across all places with non-zero weight.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when any place with a non-zero weight in this invariant is marked with <c>ω</c> (<c>null</c>).
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when the weighted token sum overflows <see cref="int"/>.
        /// </exception>
        public int Evaluate(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));

            long sum = 0;
            foreach (var kvp in Weights)
            {
                if (kvp.Value == 0) continue;
                var tokens = marking[kvp.Key];
                if (!tokens.HasValue)
                    throw new ArgumentException(
                        $"Cannot evaluate place invariant on marking containing ω at place '{kvp.Key}'.",
                        nameof(marking));

                sum = checked(sum + (long)kvp.Value * tokens.Value);
            }

            return checked((int)sum);
        }

        /// <inheritdoc />
        public bool Equals(PlaceInvariant? other)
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
        /// Formats the invariant as a linear expression over its support, e.g. <c>"p1 + 2*p3"</c>.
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
                var (place, w) = (terms[i].Key, terms[i].Value);
                if (i > 0)
                    sb.Append(w < 0 ? " - " : " + ");
                else if (w < 0)
                    sb.Append('-');

                int absW = Math.Abs(w);
                if (absW == 1)
                    sb.Append(place);
                else
                    sb.Append(absW).Append('*').Append(place);
            }

            return sb.ToString();
        }
    }
}
