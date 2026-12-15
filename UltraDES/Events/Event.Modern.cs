#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES
{
    /// <summary>
    /// Modern C# conveniences for <see cref="Event"/>, including <see cref="IEquatable{T}"/>, deconstruction,
    /// text parsing via <see cref="Parse(string)"/> and <see cref="TryParse(string?, out Event?)"/>, and (on .NET 8
    /// and later) <c>IParsable&lt;Event&gt;</c>, <c>ISpanParsable&lt;Event&gt;</c>, and <c>ISpanFormattable</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Parsing syntax:
    /// <list type="bullet">
    /// <item><description><c>"name"</c> — parses as a <see cref="Controllability.Controllable"/> event with alias <c>"name"</c> (when no colon is present).</description></item>
    /// <item><description><c>"name:c"</c> (or <c>"name:C"</c>) — parses as a <see cref="Controllability.Controllable"/> event with alias <c>"name"</c>.</description></item>
    /// <item><description><c>"name:u"</c> (or <c>"name:U"</c>) — parses as an <see cref="Controllability.Uncontrollable"/> event with alias <c>"name"</c>.</description></item>
    /// </list>
    /// Leading and trailing whitespace around the input is trimmed. When a colon is present, the text after the last
    /// colon must be <c>c</c> or <c>u</c> (case-insensitive) and the alias before it must be non-empty; aliases
    /// containing colons (such as <c>"m1:start"</c>) must include an explicit <c>:c</c> or <c>:u</c> suffix
    /// (for example, <c>"m1:start:u"</c>).
    /// </para>
    /// </remarks>
    public partial class Event : IEquatable<Event>, IFormattable
#if NET8_0_OR_GREATER
        , IParsable<Event>, ISpanParsable<Event>, ISpanFormattable
#endif
    {
        /// <summary>
        /// Determines whether this event has the same <see cref="Alias"/> and
        /// <see cref="AbstractEvent.Controllability"/> as <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The event to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-<c>null</c> and has equal alias and controllability;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Delegates to <see cref="Equals(object)"/> to preserve existing equality semantics without change.
        /// </remarks>
        public bool Equals(Event? other) => Equals((object?)other);

        /// <summary>
        /// Deconstructs this event into its alias and controllability classification.
        /// </summary>
        /// <param name="alias">When this method returns, contains <see cref="Alias"/>.</param>
        /// <param name="controllability">
        /// When this method returns, contains <see cref="AbstractEvent.Controllability"/>.
        /// </param>
        public void Deconstruct(out string alias, out Controllability controllability)
        {
            alias = Alias;
            controllability = Controllability;
        }

        /// <summary>
        /// Parses a string representation of an <see cref="Event"/>.
        /// </summary>
        /// <param name="s">
        /// The text to parse in the form <c>"name"</c> (controllable), <c>"name:c"</c> (controllable), or
        /// <c>"name:u"</c> (uncontrollable). Must not be <c>null</c>.
        /// </param>
        /// <returns>The parsed <see cref="Event"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="s"/> is <c>null</c>.</exception>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="s"/> is empty, whitespace-only, has an empty alias, or ends with an
        /// unrecognized colon suffix.
        /// </exception>
        public static Event Parse(string s) => Parse(s, provider: null);

        /// <summary>
        /// Parses a string representation of an <see cref="Event"/> using an optional format provider.
        /// </summary>
        /// <param name="s">
        /// The text to parse in the form <c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>. Must not be <c>null</c>.
        /// </param>
        /// <param name="provider">Unused; accepted for <see cref="IFormatProvider"/> compatibility.</param>
        /// <returns>The parsed <see cref="Event"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="s"/> is <c>null</c>.</exception>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="s"/> is not in a valid event format.
        /// </exception>
        public static Event Parse(string s, IFormatProvider? provider)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            return Parse(s.AsSpan(), provider);
        }

        /// <summary>
        /// Parses a character span representation of an <see cref="Event"/>.
        /// </summary>
        /// <param name="s">
        /// The character span to parse in the form <c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>.
        /// </param>
        /// <returns>The parsed <see cref="Event"/>.</returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="s"/> is not in a valid event format.
        /// </exception>
        public static Event Parse(ReadOnlySpan<char> s) => Parse(s, provider: null);

        /// <summary>
        /// Parses a character span representation of an <see cref="Event"/> using an optional format provider.
        /// </summary>
        /// <param name="s">
        /// The character span to parse in the form <c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>.
        /// </param>
        /// <param name="provider">Unused; accepted for <see cref="IFormatProvider"/> compatibility.</param>
        /// <returns>The parsed <see cref="Event"/>.</returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="s"/> is not in a valid event format.
        /// </exception>
        public static Event Parse(ReadOnlySpan<char> s, IFormatProvider? provider)
        {
            if (!TryParse(s, provider, out var result))
                throw new FormatException(
                    $"Cannot parse '{s.ToString()}' as an Event. Expected 'name', 'name:c', or 'name:u'.");
            return result;
        }

        /// <summary>
        /// Attempts to parse a string representation of an <see cref="Event"/>.
        /// </summary>
        /// <param name="s">
        /// The string to parse (<c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>), or <c>null</c>.
        /// </param>
        /// <param name="result">
        /// When this method returns <c>true</c>, contains the parsed <see cref="Event"/>; otherwise, <c>null</c>.
        /// </param>
        /// <returns><c>true</c> if <paramref name="s"/> was parsed successfully; otherwise, <c>false</c>.</returns>
        public static bool TryParse([NotNullWhen(true)] string? s, [MaybeNullWhen(false)] out Event result) =>
            TryParse(s, provider: null, out result);

        /// <summary>
        /// Attempts to parse a string representation of an <see cref="Event"/> using an optional format provider.
        /// </summary>
        /// <param name="s">
        /// The string to parse (<c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>), or <c>null</c>.
        /// </param>
        /// <param name="provider">Unused; accepted for <see cref="IFormatProvider"/> compatibility.</param>
        /// <param name="result">
        /// When this method returns <c>true</c>, contains the parsed <see cref="Event"/>; otherwise, <c>null</c>.
        /// </param>
        /// <returns><c>true</c> if <paramref name="s"/> was parsed successfully; otherwise, <c>false</c>.</returns>
        public static bool TryParse(
            [NotNullWhen(true)] string? s,
            IFormatProvider? provider,
            [MaybeNullWhen(false)] out Event result)
        {
            if (s is null)
            {
                result = null;
                return false;
            }
            return TryParse(s.AsSpan(), provider, out result);
        }

        /// <summary>
        /// Attempts to parse a character span representation of an <see cref="Event"/>.
        /// </summary>
        /// <param name="s">The character span to parse (<c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>).</param>
        /// <param name="result">
        /// When this method returns <c>true</c>, contains the parsed <see cref="Event"/>; otherwise, <c>null</c>.
        /// </param>
        /// <returns><c>true</c> if <paramref name="s"/> was parsed successfully; otherwise, <c>false</c>.</returns>
        public static bool TryParse(ReadOnlySpan<char> s, [MaybeNullWhen(false)] out Event result) =>
            TryParse(s, provider: null, out result);

        /// <summary>
        /// Attempts to parse a character span representation of an <see cref="Event"/> using an optional format
        /// provider.
        /// </summary>
        /// <param name="s">The character span to parse (<c>"name"</c>, <c>"name:c"</c>, or <c>"name:u"</c>).</param>
        /// <param name="provider">Unused; accepted for <see cref="IFormatProvider"/> compatibility.</param>
        /// <param name="result">
        /// When this method returns <c>true</c>, contains the parsed <see cref="Event"/>; otherwise, <c>null</c>.
        /// </param>
        /// <returns><c>true</c> if <paramref name="s"/> was parsed successfully; otherwise, <c>false</c>.</returns>
        public static bool TryParse(
            ReadOnlySpan<char> s,
            IFormatProvider? provider,
            [MaybeNullWhen(false)] out Event result)
        {
            var trimmed = s.Trim();
            if (trimmed.IsEmpty)
            {
                result = null;
                return false;
            }

            var lastColon = trimmed.LastIndexOf(':');
            if (lastColon >= 0)
            {
                var namePart = trimmed.Slice(0, lastColon);
                var suffix = trimmed.Slice(lastColon + 1);

                if (namePart.IsEmpty || namePart.IsWhiteSpace() || suffix.Length != 1)
                {
                    result = null;
                    return false;
                }

                Controllability controllability;
                if (suffix[0] == 'c' || suffix[0] == 'C')
                {
                    controllability = Controllability.Controllable;
                }
                else if (suffix[0] == 'u' || suffix[0] == 'U')
                {
                    controllability = Controllability.Uncontrollable;
                }
                else
                {
                    result = null;
                    return false;
                }

                result = new Event(namePart.ToString(), controllability);
                return true;
            }

            result = new Event(trimmed.ToString(), Controllability.Controllable);
            return true;
        }

        /// <summary>
        /// Formats this event using the specified format specifier.
        /// </summary>
        /// <param name="format">
        /// The format specifier:
        /// <list type="bullet">
        /// <item><description><c>null</c>, empty, or <c>"G"</c>/<c>"g"</c> — returns <see cref="Alias"/> (matching <see cref="ToString()"/>).</description></item>
        /// <item><description><c>"R"</c>/<c>"r"</c> or <c>"F"</c>/<c>"f"</c> — returns a round-trippable representation <c>"Alias:c"</c> or <c>"Alias:u"</c>.</description></item>
        /// </list>
        /// </param>
        /// <param name="formatProvider">Unused; accepted to satisfy <see cref="IFormattable"/>.</param>
        /// <returns>The formatted string representation of this event.</returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="format"/> is not a supported format specifier.
        /// </exception>
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            var includeControllability = ParseEventFormat(format.AsSpan());
            var alias = Alias ?? string.Empty;
            if (!includeControllability) return alias;
            return IsControllable ? $"{alias}:c" : $"{alias}:u";
        }

        /// <summary>
        /// Attempts to format this event directly into the provided character span without heap allocation.
        /// </summary>
        /// <param name="destination">The span into which to write the formatted event.</param>
        /// <param name="charsWritten">
        /// When this method returns, contains the number of characters written, or <c>0</c> if
        /// <paramref name="destination"/> was too short.
        /// </param>
        /// <param name="format">
        /// The format specifier: empty or <c>"G"</c>/<c>"g"</c> for alias only; <c>"R"</c>/<c>"r"</c> or
        /// <c>"F"</c>/<c>"f"</c> for round-trippable <c>"Alias:c"</c> / <c>"Alias:u"</c>.
        /// </param>
        /// <param name="provider">Unused; accepted for <c>ISpanFormattable</c> compatibility.</param>
        /// <returns>
        /// <c>true</c> if the formatted text fit into <paramref name="destination"/>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="format"/> is not a supported format specifier.
        /// </exception>
        public bool TryFormat(
            Span<char> destination,
            out int charsWritten,
            ReadOnlySpan<char> format,
            IFormatProvider? provider)
        {
            var includeControllability = ParseEventFormat(format);
            var alias = (Alias ?? string.Empty).AsSpan();
            var requiredLength = alias.Length + (includeControllability ? 2 : 0);

            if (destination.Length < requiredLength)
            {
                charsWritten = 0;
                return false;
            }

            alias.CopyTo(destination);
            if (includeControllability)
            {
                destination[alias.Length] = ':';
                destination[alias.Length + 1] = IsControllable ? 'c' : 'u';
            }

            charsWritten = requiredLength;
            return true;
        }

        private static bool ParseEventFormat(ReadOnlySpan<char> format)
        {
            if (format.IsEmpty) return false;
            if (format.Length == 1)
            {
                if (format[0] == 'G' || format[0] == 'g') return false;
                if (format[0] == 'R' || format[0] == 'r' || format[0] == 'F' || format[0] == 'f') return true;
            }
            throw new FormatException(
                $"Unsupported format specifier '{format.ToString()}' for Event. Supported specifiers are 'G' (alias only) and 'R'/'F' (round-trip with ':c' or ':u').");
        }
    }
}
