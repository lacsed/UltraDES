#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a Generalized Mutual Exclusion Constraint (GMEC) <c>L · M ≤ B</c> on Petri net markings,
    /// where <see cref="L"/> specifies integer place weights and <see cref="B"/> is the upper bound.
    /// </summary>
    /// <param name="L">
    /// A mapping from places to integer weights (positive, negative, or zero). Places absent from this dictionary
    /// implicitly have weight <c>0</c>. Must not be <c>null</c>.
    /// </param>
    /// <param name="B">The right-hand-side integer upper bound of the linear inequality <c>L · M ≤ B</c>.</param>
    /// <remarks>
    /// <para>
    /// References:
    /// K. Yamalidou, J. Moody, M. Lemmon, and P. Antsaklis, "Feedback control of Petri nets based on place
    /// invariants", Automatica 32(1), 15-28, 1996. doi:10.1016/0005-1098(95)00103-4;
    /// J. O. Moody and P. J. Antsaklis, <em>Supervisory Control of Discrete Event Systems Using Petri Nets</em>,
    /// Kluwer Academic Publishers, 1998.
    /// </para>
    /// </remarks>
    public sealed record Gmec(IReadOnlyDictionary<Place, int> L, int B)
    {
        /// <summary>
        /// Evaluates the linear combination <c>L · M</c> at marking <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The marking to evaluate. Must not be <c>null</c>.</param>
        /// <returns>The integer value <c>Σ_p L(p) · M(p)</c>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when any place with a non-zero coefficient in <see cref="L"/> has <c>ω</c> (<c>null</c>) tokens.
        /// </exception>
        /// <exception cref="OverflowException">
        /// Thrown when the weighted sum overflows <see cref="int"/>.
        /// </exception>
        public int Evaluate(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            if (L is null) throw new InvalidOperationException("Constraint weight map L cannot be null.");

            long sum = 0;
            foreach (var kvp in L)
            {
                if (kvp.Value == 0) continue;
                var tokens = marking[kvp.Key];
                if (!tokens.HasValue)
                    throw new ArgumentException(
                        $"Cannot evaluate GMEC on marking containing ω at place '{kvp.Key}'.",
                        nameof(marking));

                sum = checked(sum + (long)kvp.Value * tokens.Value);
            }

            return checked((int)sum);
        }

        /// <summary>
        /// Determines whether <paramref name="marking"/> satisfies this constraint (<c>L · M ≤ B</c>).
        /// </summary>
        /// <param name="marking">The marking to test. Must not be <c>null</c>.</param>
        /// <returns><c>true</c> if <c>L · M ≤ B</c>; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when any place with a non-zero coefficient in <see cref="L"/> has <c>ω</c> (<c>null</c>) tokens.
        /// </exception>
        public bool IsSatisfiedBy(Marking marking) => Evaluate(marking) <= B;

        /// <inheritdoc />
        public bool Equals(Gmec? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            if (B != other.B) return false;
            if (L is null || other.L is null) return ReferenceEquals(L, other.L);

            int nonZeroThis = 0;
            foreach (var kvp in L)
            {
                if (kvp.Value == 0) continue;
                nonZeroThis++;
                if (!other.L.TryGetValue(kvp.Key, out int ov) || ov != kvp.Value)
                    return false;
            }

            int nonZeroOther = 0;
            foreach (var kvp in other.L)
                if (kvp.Value != 0) nonZeroOther++;

            return nonZeroThis == nonZeroOther;
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = B.GetHashCode();
                if (L is not null)
                {
                    int mapHash = 0;
                    foreach (var kvp in L)
                    {
                        if (kvp.Value == 0) continue;
                        mapHash ^= (kvp.Key.GetHashCode() * 397) ^ kvp.Value.GetHashCode();
                    }
                    hash = (hash * 397) ^ mapHash;
                }
                return hash;
            }
        }

        /// <summary>
        /// Formats the GMEC as a linear inequality, e.g. <c>"p1 + 2*p2 &lt;= 3"</c>.
        /// </summary>
        /// <returns>A human-readable string representation of the constraint.</returns>
        public override string ToString()
        {
            if (L is null) return $"0 <= {B}";

            var terms = L
                .Where(kvp => kvp.Value != 0)
                .OrderBy(kvp => kvp.Key.ToString(), StringComparer.Ordinal)
                .ToArray();

            if (terms.Length == 0) return $"0 <= {B}";

            var sb = new StringBuilder();
            for (int i = 0; i < terms.Length; i++)
            {
                var (place, w) = (terms[i].Key, terms[i].Value);
                if (i > 0)
                    sb.Append(w < 0 ? " - " : " + ");
                else if (w < 0)
                    sb.Append('-');

                long absW = Math.Abs((long)w);
                if (absW == 1L)
                    sb.Append(place);
                else
                    sb.Append(absW).Append('*').Append(place);
            }

            sb.Append(" <= ").Append(B);
            return sb.ToString();
        }
    }
}
