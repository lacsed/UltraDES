using System;
using System.Collections.Generic;
using System.Globalization;

namespace UltraDES.MaxPlus;

/// <summary>
/// Textual conventions shared by the max-plus and min-plus types: the symbols used when
/// formatting the special elements and the keywords accepted when parsing them.
/// </summary>
/// <remarks>
/// <para>
/// Formatting writes the zero element as <see cref="EpsilonSymbol"/> (<c>"ε"</c>), the unit as
/// <see cref="UnitSymbol"/> (<c>"e"</c>) and the top element as <see cref="TopSymbol"/> (<c>"⊤"</c>),
/// following the notation of Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and
/// Linearity</i>, Wiley, Chapter 3, and Heidergott, Olsder and van der Woude (2006), <i>Max Plus at
/// Work</i>, Princeton University Press, Chapter 1.
/// </para>
/// <para>
/// Parsing is case-insensitive and ignores surrounding white space. The semantic keywords
/// <c>"ε"</c>, <c>"eps"</c>, <c>"epsilon"</c> denote the zero element, <c>"e"</c> denotes the unit and
/// <c>"⊤"</c>, <c>"top"</c> denote the top element of the semiring being parsed. The numeric keywords
/// <c>"-inf"</c>, <c>"-∞"</c>, <c>"-infinity"</c> denote negative infinity and <c>"inf"</c>, <c>"+inf"</c>,
/// <c>"∞"</c>, <c>"+∞"</c>, <c>"infinity"</c> denote positive infinity (in max-plus these coincide with
/// <c>ε</c> and <c>⊤</c>; in min-plus they are swapped). Any other token is parsed as a finite number
/// with <see cref="NumberStyles.Float"/> and the supplied format provider
/// (<see cref="CultureInfo.InvariantCulture"/> when none is supplied); NaN is rejected.
/// </para>
/// </remarks>
public static class MaxPlusFormat
{
    /// <summary>The symbol <c>"ε"</c> used to format the zero element (neutral for ⊕, absorbing for ⊗).</summary>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public const string EpsilonSymbol = "ε";

    /// <summary>The symbol <c>"e"</c> used to format the unit element (neutral for ⊗).</summary>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public const string UnitSymbol = "e";

    /// <summary>The symbol <c>"⊤"</c> used to format the top element (greatest element, needed by residuation).</summary>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4 (complete dioids and residuation).</remarks>
    public const string TopSymbol = "⊤";

    /// <summary>Classification of a parsed scalar token.</summary>
    internal enum TokenKind
    {
        /// <summary>A number (possibly an explicit infinity).</summary>
        Number,
        /// <summary>The semantic zero element ε.</summary>
        Epsilon,
        /// <summary>The semantic unit element e.</summary>
        Unit,
        /// <summary>The semantic top element ⊤.</summary>
        Top,
    }

    private static readonly string[] EpsilonKeywords = { "ε", "eps", "epsilon" };
    private static readonly string[] TopKeywords = { "⊤", "top" };
    private static readonly string[] NegativeInfinityKeywords = { "-inf", "-∞", "-infinity" };
    private static readonly string[] PositiveInfinityKeywords = { "inf", "+inf", "∞", "+∞", "infinity", "+infinity" };
    private static readonly char[] ColumnSeparators = { ' ', '\t', ',' };
    private static readonly char[] RowSeparators = { ';', '\n', '\r' };

    private static bool MatchesAny(ReadOnlySpan<char> token, string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (token.Equals(keyword.AsSpan(), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Parses a single scalar token into its classification and numeric value.
    /// </summary>
    /// <param name="s">The token (surrounding white space is ignored).</param>
    /// <param name="provider">The provider for finite numbers; invariant culture when null.</param>
    /// <param name="kind">The classification of the token.</param>
    /// <param name="number">The numeric value when <paramref name="kind"/> is <see cref="TokenKind.Number"/>.</param>
    /// <returns>Whether the token was recognized.</returns>
    internal static bool TryParseToken(ReadOnlySpan<char> s, IFormatProvider? provider, out TokenKind kind, out double number)
    {
        kind = TokenKind.Number;
        number = 0.0;
        var token = s.Trim();
        if (token.IsEmpty) return false;
        if (MatchesAny(token, EpsilonKeywords)) { kind = TokenKind.Epsilon; return true; }
        if (token.Equals("e".AsSpan(), StringComparison.OrdinalIgnoreCase)) { kind = TokenKind.Unit; return true; }
        if (MatchesAny(token, TopKeywords)) { kind = TokenKind.Top; return true; }
        if (MatchesAny(token, NegativeInfinityKeywords)) { number = double.NegativeInfinity; return true; }
        if (MatchesAny(token, PositiveInfinityKeywords)) { number = double.PositiveInfinity; return true; }
        if (!double.TryParse(token, NumberStyles.Float, provider ?? CultureInfo.InvariantCulture, out var value)) return false;
        if (double.IsNaN(value)) return false;
        number = value;
        return true;
    }

    /// <summary>
    /// Parses a scalar token into a carrier value for a semiring with the given zero and top values.
    /// </summary>
    /// <param name="s">The scalar token to parse (surrounding white space is ignored).</param>
    /// <param name="provider">The provider for finite numbers; invariant culture when null.</param>
    /// <param name="epsilonValue">The carrier value of ε (−∞ in max-plus, +∞ in min-plus).</param>
    /// <param name="value">The parsed carrier value (normalized so that −0 becomes 0).</param>
    /// <returns>Whether parsing succeeded.</returns>
    internal static bool TryParseScalar(ReadOnlySpan<char> s, IFormatProvider? provider, double epsilonValue, out double value)
    {
        value = 0.0;
        if (!TryParseToken(s, provider, out var kind, out var number)) return false;
        value = kind switch
        {
            TokenKind.Epsilon => epsilonValue,
            TokenKind.Unit => 0.0,
            TokenKind.Top => -epsilonValue,
            _ => number == 0.0 ? 0.0 : number,
        };
        return true;
    }

    /// <summary>
    /// Formats a carrier value for a semiring with the given zero value.
    /// </summary>
    /// <param name="value">The carrier value to format.</param>
    /// <param name="epsilonValue">The carrier value of ε (−∞ in max-plus, +∞ in min-plus).</param>
    /// <param name="format">
    /// <see langword="null"/>, empty, <c>"G"</c> or <c>"g"</c>: symbolic (ε, e, ⊤, finite values round-trip);
    /// <c>"E"</c> or <c>"e"</c>: like symbolic but the unit is written as the number <c>0</c>;
    /// any other string: a standard or custom numeric format applied to finite values (ε and ⊤ stay symbolic).
    /// </param>
    /// <param name="provider">The provider; invariant culture when null.</param>
    /// <returns>The formatted text.</returns>
    internal static string FormatScalar(double value, double epsilonValue, string? format, IFormatProvider? provider)
    {
        if (value == epsilonValue) return EpsilonSymbol;
        if (value == -epsilonValue) return TopSymbol;
        provider ??= CultureInfo.InvariantCulture;
        if (value == 0.0) value = 0.0; // normalizes -0
        if (string.IsNullOrEmpty(format) || format == "G" || format == "g")
        {
            return value == 0.0 ? UnitSymbol : value.ToString("R", provider);
        }
        if (format == "E" || format == "e")
        {
            return value.ToString("R", provider);
        }
        return value.ToString(format, provider);
    }

#if NET8_0_OR_GREATER
    internal static bool TryFormatScalar(double value, double epsilonValue, Span<char> destination,
        out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        var symbolic = format.IsEmpty || format is "G" or "g";
        var symbol = value == epsilonValue ? EpsilonSymbol : value == -epsilonValue ? TopSymbol :
            symbolic && value == 0 ? UnitSymbol : null;
        if (symbol is not null)
        {
            var fits = symbol.AsSpan().TryCopyTo(destination);
            charsWritten = fits ? symbol.Length : 0;
            return fits;
        }

        if (symbolic || format is "E" or "e") format = "R";
        return value.TryFormat(destination, out charsWritten, format, provider ?? CultureInfo.InvariantCulture);
    }
#endif

    /// <summary>
    /// Strips optional enclosing square brackets.
    /// </summary>
    /// <param name="text">The input text, possibly enclosed in square brackets.</param>
    /// <param name="inner">The text between the brackets (or the whole trimmed text when there are none).</param>
    /// <param name="hadBrackets">Whether enclosing square brackets were present.</param>
    /// <returns>False when the text is empty/whitespace or the brackets are unbalanced or nested.</returns>
    private static bool TryStripBrackets(string text, out string inner, out bool hadBrackets)
    {
        var t = text.Trim();
        inner = t;
        hadBrackets = false;
        if (t.Length == 0) return false;
        var opens = t.StartsWith("[", StringComparison.Ordinal);
        var closes = t.EndsWith("]", StringComparison.Ordinal);
        if (opens != closes) return false;
        if (opens)
        {
            if (t.Length < 2) return false;
            hadBrackets = true;
            inner = t.Substring(1, t.Length - 2);
        }
        return inner.IndexOf('[') < 0 && inner.IndexOf(']') < 0;
    }

    /// <summary>
    /// Parses a sequence of scalar tokens separated by white space or commas.
    /// </summary>
    private static bool TryParseRow(string row, IFormatProvider? provider, double epsilonValue, List<double> sink)
    {
        foreach (var token in row.Split(ColumnSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParseScalar(token.AsSpan(), provider, epsilonValue, out var v)) return false;
            sink.Add(v);
        }
        return true;
    }

    /// <summary>
    /// Parses a max-plus vector written as <c>"[0 3 ε]"</c> or <c>"[0, 3, eps]"</c> (brackets optional,
    /// entries separated by white space, line breaks or commas; <c>';'</c> is rejected).
    /// </summary>
    /// <param name="text">The text containing the vector entries.</param>
    /// <param name="provider">The format provider used to parse finite numbers; invariant culture when null.</param>
    /// <param name="values">When parsing succeeds, the carrier values of the vector in index order.</param>
    /// <returns>Whether parsing succeeded.</returns>
    internal static bool TryParseVector(string? text, IFormatProvider? provider, out double[] values)
    {
        values = Array.Empty<double>();
        if (text is null || !TryStripBrackets(text, out var inner, out var hadBrackets)) return false;
        if (inner.IndexOf(';') >= 0) return false;
        var list = new List<double>();
        if (!TryParseRow(inner.Replace('\r', ' ').Replace('\n', ' '), provider, double.NegativeInfinity, list)) return false;
        if (list.Count == 0 && (!hadBrackets || inner.Trim().Length > 0)) return false;
        values = list.ToArray();
        return true;
    }

    /// <summary>
    /// Parses a max-plus matrix written as <c>"[3 7; 2 4]"</c>: columns separated by white space or
    /// commas, rows separated by <c>';'</c> or line breaks, enclosing brackets optional, blank rows ignored.
    /// </summary>
    /// <param name="text">The text containing the matrix entries.</param>
    /// <param name="provider">The format provider used to parse finite numbers; invariant culture when null.</param>
    /// <param name="rows">When parsing succeeds, the number of rows of the matrix.</param>
    /// <param name="cols">When parsing succeeds, the number of columns of the matrix.</param>
    /// <param name="data">The row-major carrier values.</param>
    /// <param name="epsilonValue">The carrier value of ε (−∞ in max-plus, +∞ in min-plus).</param>
    /// <returns>Whether parsing succeeded (false also for ragged rows).</returns>
    internal static bool TryParseMatrix(string? text, IFormatProvider? provider, out int rows, out int cols, out double[] data, double epsilonValue = double.NegativeInfinity)
    {
        rows = 0;
        cols = 0;
        data = Array.Empty<double>();
        if (text is null || !TryStripBrackets(text, out var inner, out var hadBrackets)) return false;
        var list = new List<double>();
        var rowCount = 0;
        var colCount = -1;
        foreach (var row in inner.Split(RowSeparators))
        {
            if (row.Trim().Length == 0) continue;
            var before = list.Count;
            if (!TryParseRow(row, provider, epsilonValue, list)) return false;
            var n = list.Count - before;
            if (n == 0) return false;
            if (colCount < 0) colCount = n;
            else if (colCount != n) return false;
            rowCount++;
        }
        if (rowCount == 0 && (!hadBrackets || inner.Trim().Length > 0)) return false;
        rows = rowCount;
        cols = Math.Max(colCount, 0);
        data = list.ToArray();
        return true;
    }
}
