#nullable enable

using System;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Modern C# conveniences for Petri net <see cref="Transition"/>, including public <see cref="Alias"/> access,
    /// deconstruction, and span-based formatting on .NET 8 and later.
    /// </summary>
    public partial class Transition : IFormattable
#if NET8_0_OR_GREATER
        , ISpanFormattable
#endif
    {
        /// <summary>
        /// Gets the string alias identifying this transition.
        /// </summary>
        /// <value>The identifier supplied at construction.</value>
        public string Alias => ALIAS;

        /// <summary>
        /// Deconstructs this transition into its string alias.
        /// </summary>
        /// <param name="alias">When this method returns, contains <see cref="Alias"/>.</param>
        public void Deconstruct(out string alias) => alias = ALIAS;

        /// <summary>
        /// Formats this transition using the specified format specifier.
        /// </summary>
        /// <param name="format">
        /// The format specifier. <c>null</c>, empty, or <c>"G"</c>/<c>"g"</c> returns <see cref="Alias"/>.
        /// </param>
        /// <param name="formatProvider">Unused; accepted to satisfy <see cref="IFormattable"/>.</param>
        /// <returns>The value of <see cref="Alias"/>.</returns>
        /// <exception cref="FormatException">
        /// Thrown when <paramref name="format"/> is not <c>null</c>, empty, or <c>"G"</c>/<c>"g"</c>.
        /// </exception>
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            ValidateTransitionFormat(format.AsSpan());
            return ALIAS ?? string.Empty;
        }

        /// <summary>
        /// Attempts to write this transition's alias directly into the specified character span.
        /// </summary>
        /// <param name="destination">The span into which to write the alias.</param>
        /// <param name="charsWritten">
        /// When this method returns, contains the number of characters written, or <c>0</c> if
        /// <paramref name="destination"/> was too short.
        /// </param>
        /// <param name="format">
        /// The format specifier. Empty or <c>"G"</c>/<c>"g"</c> writes <see cref="Alias"/>.
        /// </param>
        /// <param name="provider">Unused; accepted for <c>ISpanFormattable</c> compatibility.</param>
        /// <returns>
        /// <c>true</c> if the alias fit into <paramref name="destination"/>; otherwise, <c>false</c>.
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
            ValidateTransitionFormat(format);
            var text = (ALIAS ?? string.Empty).AsSpan();
            if (!text.TryCopyTo(destination))
            {
                charsWritten = 0;
                return false;
            }
            charsWritten = text.Length;
            return true;
        }

        private static void ValidateTransitionFormat(ReadOnlySpan<char> format)
        {
            if (format.IsEmpty) return;
            if (format.Length == 1 && (format[0] == 'G' || format[0] == 'g')) return;
            throw new FormatException($"Unsupported format specifier '{format.ToString()}' for Transition. Supported specifier is 'G'.");
        }
    }
}
