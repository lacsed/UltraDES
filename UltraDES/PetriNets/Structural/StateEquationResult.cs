#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the outcome of solving the Petri net state equation <c>target = m0 + C · x</c> over
    /// non-negative integer firing-count vectors <c>x ∈ ℕ^|T|</c>.
    /// </summary>
    /// <param name="IsFeasible">
    /// <c>true</c> if a non-negative integer firing-count vector <c>x</c> satisfying <c>target = m0 + C · x</c>
    /// was found; <c>false</c> if the equation was proved infeasible or the solver node limit was reached.
    /// </param>
    /// <param name="IsConclusive">
    /// <c>true</c> if the solver conclusively proved feasibility or infeasibility; <c>false</c> if the
    /// branch-and-bound node limit was reached before deciding.
    /// </param>
    /// <param name="FiringCountVector">
    /// A feasible non-negative integer firing-count vector mapping every transition in the net to its firing
    /// count when <see cref="IsFeasible"/> is <c>true</c>; otherwise <c>null</c>.
    /// </param>
    /// <remarks>
    /// <para>
    /// Feasibility of the state equation is a <em>necessary</em>, but in general <em>not sufficient</em>, condition
    /// for reachability of <c>target</c> from <c>m0</c> (a spurious solution may have no executable firing
    /// sequence). Conversely, a conclusive infeasible result (<c>IsFeasible == false &amp;&amp; IsConclusive == true</c>)
    /// is a mathematical proof that <c>target</c> is unreachable from <c>m0</c>.
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989 (§VI-B). doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public sealed record StateEquationResult(
        bool IsFeasible,
        bool IsConclusive,
        IReadOnlyDictionary<Transition, int>? FiringCountVector)
    {
        /// <inheritdoc />
        public bool Equals(StateEquationResult? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            if (IsFeasible != other.IsFeasible || IsConclusive != other.IsConclusive) return false;
            if (FiringCountVector is null && other.FiringCountVector is null) return true;
            if (FiringCountVector is null || other.FiringCountVector is null) return false;
            if (FiringCountVector.Count != other.FiringCountVector.Count) return false;

            foreach (var kvp in FiringCountVector)
            {
                if (!other.FiringCountVector.TryGetValue(kvp.Key, out int ov) || ov != kvp.Value)
                    return false;
            }
            return true;
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + IsFeasible.GetHashCode();
                hash = hash * 31 + IsConclusive.GetHashCode();
                if (FiringCountVector is not null)
                {
                    int mapHash = 0;
                    foreach (var kvp in FiringCountVector)
                        mapHash ^= (kvp.Key.GetHashCode() * 397) ^ kvp.Value.GetHashCode();
                    hash = hash * 31 + mapHash;
                }
                return hash;
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            if (!IsConclusive) return "Inconclusive (node limit exceeded)";
            if (!IsFeasible || FiringCountVector is null) return "Infeasible";

            var nonZero = FiringCountVector
                .Where(kvp => kvp.Value != 0)
                .OrderBy(kvp => kvp.Key.ToString(), StringComparer.Ordinal)
                .ToArray();

            if (nonZero.Length == 0) return "Feasible (x = 0)";

            var sb = new StringBuilder("Feasible (");
            for (int i = 0; i < nonZero.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(nonZero[i].Key).Append('=').Append(nonZero[i].Value);
            }
            sb.Append(')');
            return sb.ToString();
        }
    }
}
