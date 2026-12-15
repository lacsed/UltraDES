#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Modern C# conveniences for <see cref="Marking"/>, including explicit
    /// <see cref="IReadOnlyDictionary{TKey, TValue}"/> support, collection-expression creation via
    /// <see cref="MarkingBuilder"/>, name-based indexing, fluent updates, and token summary properties.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Marking"/> implements <see cref="IReadOnlyDictionary{TKey, TValue}"/> explicitly so that the
    /// existing <see cref="Values"/> property (which yields <c>(Place place, uint? val)</c> tuples) remains unchanged
    /// and unambiguous. When accessed through <see cref="IReadOnlyDictionary{TKey, TValue}"/>, lookups reflect the
    /// entries explicitly stored in the marking (so <c>ContainsKey</c>, <c>TryGetValue</c>, and the interface indexer
    /// do not synthesize <c>0</c> for absent places, matching standard dictionary semantics), whereas the public
    /// <see cref="this[Place]"/> and <see cref="this[string]"/> indexers continue to return <c>0</c> for absent
    /// places.
    /// </para>
    /// <para>
    /// Collection expressions are supported via <see cref="MarkingBuilder.Create"/> with
    /// <see cref="KeyValuePair{TKey, TValue}"/> elements, for example:
    /// <code>
    /// Marking m = [new(p1, 1), new(p2, 0), new(p3, null)];
    /// </code>
    /// Tuple-based construction is available via <see cref="Of"/>:
    /// <code>
    /// Marking m = Marking.Of((p1, 1), (p2, 0));
    /// </code>
    /// </para>
    /// </remarks>
    [CollectionBuilder(typeof(MarkingBuilder), nameof(MarkingBuilder.Create))]
    public partial class Marking : IReadOnlyDictionary<Place, uint?>, IFormattable
#if NET8_0_OR_GREATER
        , ISpanFormattable
#endif
    {
        /// <summary>
        /// Gets the token count at the place with the specified <paramref name="placeName"/>, or <c>null</c> if that
        /// place is marked with <c>ω</c>.
        /// </summary>
        /// <param name="placeName">The alias of the place to query. Must not be <c>null</c>.</param>
        /// <value>
        /// The finite token count at the named place, <c>null</c> for <c>ω</c>, or <c>0</c> if no place with
        /// <paramref name="placeName"/> is explicitly stored in this marking.
        /// </value>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="placeName"/> is <c>null</c>.
        /// </exception>
        /// <remarks>
        /// Performs an O(1) average-time dictionary lookup using place alias equality.
        /// </remarks>
        public uint? this[string placeName]
        {
            get
            {
                if (placeName is null) throw new ArgumentNullException(nameof(placeName));
                return _dic.TryGetValue(new Place(placeName), out var value) ? value : 0u;
            }
        }

        /// <summary>
        /// Gets a read-only collection of all places explicitly stored in this marking.
        /// </summary>
        /// <value>
        /// An <see cref="IReadOnlyCollection{T}"/> over the <see cref="Place"/> keys stored in this marking,
        /// including any places explicitly stored with <c>0</c> or <c>ω</c> (<c>null</c>) tokens.
        /// </value>
        public IReadOnlyCollection<Place> Places => _dic.Keys;

        /// <summary>
        /// Gets a value indicating whether any place in this marking holds <c>ω</c> (<c>null</c>, unbounded tokens).
        /// </summary>
        /// <value>
        /// <c>true</c> if at least one stored place has a <c>null</c> token count; otherwise, <c>false</c>.
        /// </value>
        public bool HasOmega
        {
            get
            {
                foreach (var val in _dic.Values)
                {
                    if (!val.HasValue) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Gets the total number of tokens across all places in this marking, or <c>null</c> if any place holds
        /// <c>ω</c> (<c>null</c>).
        /// </summary>
        /// <value>
        /// The sum of all finite token counts (or <c>0</c> if the marking has no tokens), or <c>null</c> when
        /// <see cref="HasOmega"/> is <c>true</c>.
        /// </value>
        /// <exception cref="OverflowException">
        /// Thrown if the sum of finite token counts exceeds <see cref="long.MaxValue"/>.
        /// </exception>
        public long? TokenCount
        {
            get
            {
                long total = 0;
                foreach (var val in _dic.Values)
                {
                    if (!val.HasValue) return null;
                    checked { total += val.Value; }
                }
                return total;
            }
        }

        /// <summary>
        /// Returns a new <see cref="Marking"/> identical to this instance except that <paramref name="place"/> is
        /// assigned <paramref name="value"/> tokens.
        /// </summary>
        /// <param name="place">The place to update or add. Must not be <c>null</c>.</param>
        /// <param name="value">The new finite token count, or <c>null</c> to represent <c>ω</c>.</param>
        /// <returns>
        /// A new <see cref="Marking"/> reflecting the update. The receiver is not mutated.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Convenience alias for <see cref="Update(Place, uint?)"/> suited for fluent chaining.
        /// </remarks>
        public Marking With(Place place, uint? value)
        {
            if (place is null) throw new ArgumentNullException(nameof(place));
            return Update(place, value);
        }

        /// <summary>
        /// Creates a new finite <see cref="Marking"/> from a list of <c>(place, tokens)</c> tuples.
        /// </summary>
        /// <param name="entries">
        /// The place-and-token-count pairs to include. Must not be <c>null</c> and must not contain <c>null</c> or
        /// duplicate places.
        /// </param>
        /// <returns>A new <see cref="Marking"/> initialized with the supplied entries.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="entries"/> is <c>null</c> or contains an entry with a <c>null</c> place.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="entries"/> contains duplicate places.
        /// </exception>
        public static Marking Of(params (Place place, uint tokens)[] entries)
        {
            if (entries is null) throw new ArgumentNullException(nameof(entries));
            return new Marking(entries);
        }

        /// <inheritdoc />
        IEnumerable<Place> IReadOnlyDictionary<Place, uint?>.Keys => _dic.Keys;

        /// <inheritdoc />
        IEnumerable<uint?> IReadOnlyDictionary<Place, uint?>.Values => _dic.Values;

        /// <inheritdoc />
        int IReadOnlyCollection<KeyValuePair<Place, uint?>>.Count => _dic.Count;

        /// <inheritdoc />
        uint? IReadOnlyDictionary<Place, uint?>.this[Place key] => _dic[key];

        /// <inheritdoc />
        bool IReadOnlyDictionary<Place, uint?>.ContainsKey(Place key) => _dic.ContainsKey(key);

        /// <inheritdoc />
        bool IReadOnlyDictionary<Place, uint?>.TryGetValue(Place key, out uint? value) =>
            _dic.TryGetValue(key, out value);

        /// <inheritdoc />
        IEnumerator<KeyValuePair<Place, uint?>> IEnumerable<KeyValuePair<Place, uint?>>.GetEnumerator() =>
            _dic.GetEnumerator();

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator() => _dic.GetEnumerator();

        /// <summary>
        /// Formats this marking as a string using the specified format specifier and format provider.
        /// </summary>
        /// <param name="format">
        /// The format specifier. <c>null</c>, empty, or <c>"G"</c>/<c>"g"</c> produces the default
        /// <c>"p1: v1 | p2: v2"</c> representation (using <c>ω</c> for <c>null</c>).
        /// </param>
        /// <param name="formatProvider">An optional format provider used to format numeric token counts.</param>
        /// <returns>The formatted string representation of this marking.</returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="format"/> is not <c>null</c>, empty, or <c>"G"</c>/<c>"g"</c>.
        /// </exception>
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            ValidateMarkingFormat(format.AsSpan());
            if (_dic.Count == 0) return string.Empty;

            var sb = new System.Text.StringBuilder();
            bool first = true;
            foreach (var kvp in _dic)
            {
                if (!first) sb.Append(" | ");
                first = false;
                sb.Append(kvp.Key.ToString());
                sb.Append(": ");
                if (kvp.Value.HasValue)
                    sb.Append(kvp.Value.Value.ToString(formatProvider));
                else
                    sb.Append('ω');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Attempts to format this marking directly into the provided character span without heap allocation.
        /// </summary>
        /// <param name="destination">The span into which to write the formatted marking.</param>
        /// <param name="charsWritten">
        /// When this method returns, contains the number of characters written to <paramref name="destination"/>, or
        /// <c>0</c> if the buffer was too small.
        /// </param>
        /// <param name="format">
        /// The format specifier. Empty or <c>"G"</c>/<c>"g"</c> produces the default <c>"p1: v1 | p2: v2"</c>
        /// representation (using <c>ω</c> for <c>null</c>).
        /// </param>
        /// <param name="provider">An optional format provider used to format numeric token counts.</param>
        /// <returns>
        /// <c>true</c> if the formatting succeeded within <paramref name="destination"/>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="format"/> is not empty or <c>"G"</c>/<c>"g"</c>.
        /// </exception>
        public bool TryFormat(
            Span<char> destination,
            out int charsWritten,
            ReadOnlySpan<char> format,
            IFormatProvider? provider)
        {
            ValidateMarkingFormat(format);
            int pos = 0;
            bool first = true;

            foreach (var kvp in _dic)
            {
                if (!first)
                {
                    if (!" | ".AsSpan().TryCopyTo(destination.Slice(pos)))
                    {
                        charsWritten = 0;
                        return false;
                    }
                    pos += 3;
                }
                first = false;

                var keyText = kvp.Key.ToString() ?? string.Empty;
                if (!keyText.AsSpan().TryCopyTo(destination.Slice(pos)))
                {
                    charsWritten = 0;
                    return false;
                }
                pos += keyText.Length;

                if (!": ".AsSpan().TryCopyTo(destination.Slice(pos)))
                {
                    charsWritten = 0;
                    return false;
                }
                pos += 2;

                if (kvp.Value.HasValue)
                {
                    if (!kvp.Value.Value.TryFormat(destination.Slice(pos), out int numWritten, default, provider))
                    {
                        charsWritten = 0;
                        return false;
                    }
                    pos += numWritten;
                }
                else
                {
                    if (pos >= destination.Length)
                    {
                        charsWritten = 0;
                        return false;
                    }
                    destination[pos++] = 'ω';
                }
            }

            charsWritten = pos;
            return true;
        }

        private static void ValidateMarkingFormat(ReadOnlySpan<char> format)
        {
            if (format.IsEmpty) return;
            if (format.Length == 1 && (format[0] == 'G' || format[0] == 'g')) return;
            throw new FormatException($"Unsupported format specifier '{format.ToString()}' for Marking. Supported specifier is 'G'.");
        }
    }

    /// <summary>
    /// Provides the compiler-recognized collection-expression builder for <see cref="Marking"/>.
    /// </summary>
    /// <remarks>
    /// Enables constructing markings with C# collection expressions over <see cref="KeyValuePair{TKey, TValue}"/>
    /// entries, such as <c>Marking m = [new(p1, 1), new(p2, 0), new(p3, null)];</c>.
    /// </remarks>
    public static class MarkingBuilder
    {
        /// <summary>
        /// Creates a <see cref="Marking"/> from a span of <see cref="KeyValuePair{TKey, TValue}"/> entries mapping
        /// places to finite token counts or <c>null</c> (<c>ω</c>).
        /// </summary>
        /// <param name="entries">
        /// The span of place-to-token entries. Each key must be non-<c>null</c> and unique.
        /// </param>
        /// <returns>A new <see cref="Marking"/> containing the supplied entries.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when an entry has a <c>null</c> <see cref="KeyValuePair{TKey, TValue}.Key"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="entries"/> contains duplicate places.
        /// </exception>
        public static Marking Create(ReadOnlySpan<KeyValuePair<Place, uint?>> entries)
        {
            var dic = new Dictionary<Place, uint?>(entries.Length);
            foreach (var entry in entries)
            {
                if (entry.Key is null)
                    throw new ArgumentNullException(nameof(entries), "Marking entry place key must not be null.");
                if (!dic.TryAdd(entry.Key, entry.Value))
                    throw new ArgumentException($"Duplicate place '{entry.Key}' in marking.", nameof(entries));
            }
            return new Marking(dic);
        }
    }
}
