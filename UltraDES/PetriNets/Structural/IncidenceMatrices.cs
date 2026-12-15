#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the deterministically ordered pre-incidence (<see cref="Pre"/>), post-incidence
    /// (<see cref="Post"/>), and net incidence (<see cref="C"/> = <c>Post − Pre</c>) matrices of a
    /// <see cref="PetriNet"/>.
    /// </summary>
    /// <param name="Places">
    /// The places of the net sorted deterministically by name using <see cref="StringComparer.Ordinal"/>,
    /// corresponding to matrix rows <c>0 .. |P|-1</c>.
    /// </param>
    /// <param name="Transitions">
    /// The transitions of the net sorted deterministically by name using <see cref="StringComparer.Ordinal"/>,
    /// corresponding to matrix columns <c>0 .. |T|-1</c>.
    /// </param>
    /// <param name="Pre">
    /// The <c>|P| × |T|</c> input (pre-incidence) matrix where <c>Pre[i, j] = Weight(Places[i], Transitions[j])</c>.
    /// </param>
    /// <param name="Post">
    /// The <c>|P| × |T|</c> output (post-incidence) matrix where <c>Post[i, j] = Weight(Transitions[j], Places[i])</c>.
    /// </param>
    /// <param name="C">
    /// The <c>|P| × |T|</c> incidence matrix <c>C = Post − Pre</c> used in the Petri net state equation
    /// <c>M' = M + C · x</c>.
    /// </param>
    /// <remarks>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989. doi:10.1109/5.24143
    /// </remarks>
    public sealed record IncidenceMatrices(
        IReadOnlyList<Place> Places,
        IReadOnlyList<Transition> Transitions,
        int[,] Pre,
        int[,] Post,
        int[,] C)
    {
        private readonly IReadOnlyDictionary<Place, int> _placeIndices = BuildIndexMap(Places);
        private readonly IReadOnlyDictionary<Transition, int> _transitionIndices = BuildIndexMap(Transitions);

        /// <summary>
        /// Gets a read-only dictionary mapping each <see cref="Place"/> to its zero-based row index.
        /// </summary>
        public IReadOnlyDictionary<Place, int> PlaceIndices => _placeIndices;

        /// <summary>
        /// Gets a read-only dictionary mapping each <see cref="Transition"/> to its zero-based column index.
        /// </summary>
        public IReadOnlyDictionary<Transition, int> TransitionIndices => _transitionIndices;

        /// <summary>
        /// Returns the zero-based row index of <paramref name="place"/>, or <c>-1</c> if it is not present.
        /// </summary>
        /// <param name="place">The place to locate. Must not be <c>null</c>.</param>
        /// <returns>The row index in <c>0 .. Places.Count - 1</c>, or <c>-1</c> if absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <c>null</c>.</exception>
        public int IndexOf(Place place)
        {
            if (place is null) throw new ArgumentNullException(nameof(place));
            return _placeIndices.TryGetValue(place, out int idx) ? idx : -1;
        }

        /// <summary>
        /// Returns the zero-based column index of <paramref name="transition"/>, or <c>-1</c> if it is not present.
        /// </summary>
        /// <param name="transition">The transition to locate. Must not be <c>null</c>.</param>
        /// <returns>The column index in <c>0 .. Transitions.Count - 1</c>, or <c>-1</c> if absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transition"/> is <c>null</c>.</exception>
        public int IndexOf(Transition transition)
        {
            if (transition is null) throw new ArgumentNullException(nameof(transition));
            return _transitionIndices.TryGetValue(transition, out int idx) ? idx : -1;
        }

        /// <summary>
        /// Gets the net incidence entry <c>C[place, transition] = Post(place, transition) − Pre(place, transition)</c>.
        /// </summary>
        /// <param name="place">The place (row). Must not be <c>null</c>.</param>
        /// <param name="transition">The transition (column). Must not be <c>null</c>.</param>
        /// <returns>The net token change in <paramref name="place"/> caused by firing <paramref name="transition"/>.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="place"/> or <paramref name="transition"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="KeyNotFoundException">
        /// Thrown when <paramref name="place"/> or <paramref name="transition"/> does not belong to this net.
        /// </exception>
        public int this[Place place, Transition transition]
        {
            get
            {
                if (place is null) throw new ArgumentNullException(nameof(place));
                if (transition is null) throw new ArgumentNullException(nameof(transition));
                return C[_placeIndices[place], _transitionIndices[transition]];
            }
        }

        private static IReadOnlyDictionary<T, int> BuildIndexMap<T>(IReadOnlyList<T> items) where T : notnull
        {
            if (items is null) throw new ArgumentNullException(nameof(items));
            var dict = new Dictionary<T, int>(items.Count);
            for (int i = 0; i < items.Count; i++)
                dict[items[i]] = i;
            return dict;
        }
    }
}
