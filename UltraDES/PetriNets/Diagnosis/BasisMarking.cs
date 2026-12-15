#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// A pair <c>(M_b, y)</c> of a basis marking <c>M_b</c> and its justification vector (j-vector) <c>y</c>,
    /// as defined by M. P. Cabasino, A. Giua and C. Seatzu, "Fault detection for discrete event systems using
    /// Petri nets with unobservable transitions", Automatica 46(9):1531-1539, 2010,
    /// doi:10.1016/j.automatica.2010.06.013 (Definitions 3.5 and 3.6).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The basis marking is the marking reached from the initial marking by firing the observed word
    /// interleaved with a minimal justification, and the j-vector is the firing vector of that justification
    /// over the unobservable transitions. Two different j-vectors may correspond to the same basis marking,
    /// so the pair (and not the marking alone) is the meaningful diagnosis information.
    /// </para>
    /// <para>
    /// The justification is stored sparsely: only unobservable transitions with a strictly positive firing
    /// count appear in <see cref="Justification"/>; a transition absent from the dictionary has count zero.
    /// Instances have value equality over the marking and the firing counts.
    /// </para>
    /// </remarks>
    public sealed class BasisMarking : IEquatable<BasisMarking>
    {
        /// <summary>
        /// Initializes a new basis marking pair.
        /// </summary>
        /// <param name="marking">The basis marking <c>M_b</c>. Must not be <c>null</c>.</param>
        /// <param name="justification">
        /// The j-vector as a sparse mapping from unobservable transitions to firing counts. Must not be
        /// <c>null</c>, must not contain <c>null</c> keys or negative counts. Entries with count zero are
        /// dropped. The dictionary is copied.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> or <paramref name="justification"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="justification"/> contains a <c>null</c> key or a negative count.
        /// </exception>
        public BasisMarking(Marking marking, IReadOnlyDictionary<Transition, int> justification)
        {
            Marking = marking ?? throw new ArgumentNullException(nameof(marking));
            if (justification is null) throw new ArgumentNullException(nameof(justification));

            var sparse = new Dictionary<Transition, int>();
            foreach (var kvp in justification)
            {
                if (kvp.Key is null)
                    throw new ArgumentException("Justification cannot contain a null transition key.", nameof(justification));
                if (kvp.Value < 0)
                    throw new ArgumentException($"Justification count for transition '{kvp.Key}' must be non-negative.", nameof(justification));
                if (kvp.Value > 0)
                    sparse[kvp.Key] = kvp.Value;
            }

            Justification = new ReadOnlyDictionary<Transition, int>(sparse);
        }

        /// <summary>
        /// Gets the basis marking <c>M_b</c>.
        /// </summary>
        public Marking Marking { get; }

        /// <summary>
        /// Gets the j-vector of this basis marking as a sparse read-only dictionary mapping unobservable
        /// transitions with a strictly positive firing count to that count. Transitions absent from the
        /// dictionary have count zero.
        /// </summary>
        public IReadOnlyDictionary<Transition, int> Justification { get; }

        /// <summary>
        /// Returns the firing count of transition <paramref name="transition"/> in the j-vector.
        /// </summary>
        /// <param name="transition">The transition to query. Must not be <c>null</c>.</param>
        /// <returns>The firing count, or <c>0</c> if the transition does not appear in the justification.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transition"/> is <c>null</c>.</exception>
        public int Count(Transition transition)
        {
            if (transition is null) throw new ArgumentNullException(nameof(transition));
            return Justification.TryGetValue(transition, out var count) ? count : 0;
        }

        /// <summary>
        /// Determines whether this pair has the same basis marking and the same firing count for every
        /// unobservable transition as <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The pair to compare with, or <c>null</c>.</param>
        /// <returns><c>true</c> if the markings are equal and all justification counts agree; otherwise, <c>false</c>.</returns>
        public bool Equals(BasisMarking? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            if (!Marking.Equals(other.Marking)) return false;

            foreach (var kvp in Justification)
                if (other.Count(kvp.Key) != kvp.Value) return false;
            foreach (var kvp in other.Justification)
                if (Count(kvp.Key) != kvp.Value) return false;
            return true;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => Equals(obj as BasisMarking);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Marking.GetHashCode();
                foreach (var kvp in Justification)
                    hash += kvp.Key.GetHashCode() * 397 ^ kvp.Value.GetHashCode();
                return hash;
            }
        }

        /// <summary>
        /// Returns a string of the form <c>"M_b (j: t1 + 2*t2)"</c> listing the marking and the positive
        /// justification counts in transition-name order.
        /// </summary>
        /// <returns>A human-readable representation of the pair.</returns>
        public override string ToString()
        {
            var terms = Justification
                .OrderBy(kvp => kvp.Key.ToString(), StringComparer.Ordinal)
                .Select(kvp => kvp.Value == 1 ? kvp.Key.ToString() : $"{kvp.Value}*{kvp.Key}");
            var j = string.Join(" + ", terms);
            return $"{Marking} (j: {(j.Length == 0 ? "0" : j)})";
        }
    }
}
