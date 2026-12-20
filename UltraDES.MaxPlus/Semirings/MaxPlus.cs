using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
#if NET8_0_OR_GREATER
using System.Numerics;
#endif

namespace UltraDES.MaxPlus;

/// <summary>
/// A scalar of the (completed) max-plus semiring <c>ℝmax = (ℝ ∪ {−∞, +∞}, ⊕, ⊗)</c>, where
/// <c>a ⊕ b = max(a, b)</c> and <c>a ⊗ b = a + b</c>. The zero element <see cref="Epsilon"/> is
/// <c>ε = −∞</c>, the unit <see cref="E"/> is <c>e = 0</c> and the top element <see cref="Top"/> is
/// <c>⊤ = +∞</c>.
/// </summary>
/// <remarks>
/// <para>
/// The C# operators map to the semiring operations: <c>+</c> is <c>⊕</c> (maximum), <c>*</c> is
/// <c>⊗</c> (conventional addition) and <c>/</c> is the residuation (the greatest <c>x</c> with
/// <c>b ⊗ x ≤ a</c>). The comparison operators use the natural order of the dioid, which for max-plus
/// coincides with the numeric order of <see cref="Value"/>.
/// </para>
/// <para>
/// The element <c>ε</c> is absorbing for <c>⊗</c>, including against <c>⊤</c>: <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>
/// (Baccelli et al. 1992, Section 4.4, convention for complete dioids). NaN is never a valid value.
/// Negative zero is normalized to zero, so equality, hashing and formatting never distinguish them.
/// The default value of the struct is <see cref="E"/> (<c>0</c>).
/// </para>
/// <para>
/// Equality (<see cref="Equals(MaxPlus)"/>, <c>==</c>) is exact; use
/// <see cref="ApproximatelyEquals(MaxPlus, double)"/> for computed quantities.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Chapter 3 and Section 4.4; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
/// Princeton University Press, Chapter 1; Butkovič (2010), <i>Max-linear Systems: Theory and
/// Algorithms</i>, Springer, Chapter 1; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// MaxPlus a = 3, b = 5;
/// var s = a + b;               // 5 (max)
/// var p = a * b;               // 8 (plus)
/// var z = MaxPlus.Epsilon * a; // ε
/// Console.WriteLine(MaxPlus.E); // "e"
/// </code>
/// </example>
public readonly record struct MaxPlus : IComparable<MaxPlus>, IFormattable
#if NET8_0_OR_GREATER
    , ISpanFormattable, IParsable<MaxPlus>, ISpanParsable<MaxPlus>,
    IAdditionOperators<MaxPlus, MaxPlus, MaxPlus>, IMultiplyOperators<MaxPlus, MaxPlus, MaxPlus>,
    IAdditiveIdentity<MaxPlus, MaxPlus>, IMultiplicativeIdentity<MaxPlus, MaxPlus>, ISemiring<MaxPlus>
#endif
{
    /// <summary>
    /// Creates a max-plus scalar from its carrier value.
    /// </summary>
    /// <param name="value">
    /// The carrier value: <see cref="double.NegativeInfinity"/> for <c>ε</c>, <c>0</c> for <c>e</c>,
    /// <see cref="double.PositiveInfinity"/> for <c>⊤</c>, or any finite number. Negative zero is
    /// normalized to zero.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MaxPlus(double value)
    {
        if (double.IsNaN(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "NaN is not a max-plus scalar.");
        Value = value == 0.0 ? 0.0 : value;
    }

    /// <summary>Gets the carrier value (<c>−∞</c> for <c>ε</c>, <c>+∞</c> for <c>⊤</c>).</summary>
    /// <value>A non-NaN <see cref="double"/>; never negative zero.</value>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public double Value { get; }

    /// <summary>Gets the zero element <c>ε = −∞</c>: neutral for <c>⊕</c> and absorbing for <c>⊗</c>.</summary>
    /// <value>The max-plus scalar with value <see cref="double.NegativeInfinity"/>.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlus Epsilon => new(double.NegativeInfinity);

    /// <summary>Gets the unit element <c>e = 0</c>: neutral for <c>⊗</c>.</summary>
    /// <value>The max-plus scalar with value <c>0</c>.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlus E => new(0.0);

    /// <summary>Gets the top element <c>⊤ = +∞</c>, the greatest element of the completed semiring.</summary>
    /// <value>The max-plus scalar with value <see cref="double.PositiveInfinity"/>.</value>
    /// <remarks>
    /// The top element is required to make residuation total (e.g. <c>a / ε = ⊤</c>).
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.
    /// </remarks>
    public static MaxPlus Top => new(double.PositiveInfinity);

#if NET8_0_OR_GREATER
    /// <inheritdoc cref="Epsilon"/>
    static MaxPlus IAdditiveIdentity<MaxPlus, MaxPlus>.AdditiveIdentity => Epsilon;

    /// <inheritdoc cref="E"/>
    static MaxPlus IMultiplicativeIdentity<MaxPlus, MaxPlus>.MultiplicativeIdentity => E;

    /// <inheritdoc cref="ISemiring{T}.IsIdempotent"/>
    static bool ISemiring<MaxPlus>.IsIdempotent => true;
#endif

    /// <summary>Gets a value indicating whether this scalar is the zero element <c>ε</c> (−∞).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is negative infinity.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public bool IsEpsilon => double.IsNegativeInfinity(Value);

    /// <summary>Gets a value indicating whether this scalar is the unit element <c>e</c> (0).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is zero.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public bool IsE => Value == 0.0;

    /// <summary>Gets a value indicating whether this scalar is the top element <c>⊤</c> (+∞).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is positive infinity.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.</remarks>
    public bool IsTop => double.IsPositiveInfinity(Value);

    /// <summary>Gets a value indicating whether this scalar is finite (neither <c>ε</c> nor <c>⊤</c>).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is a finite number.</value>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public bool IsFinite => !double.IsInfinity(Value);

    /// <summary>Max-plus product of two carrier values with <c>ε</c> absorbing (also against <c>⊤</c>).</summary>
    /// <param name="a">The left carrier value.</param>
    /// <param name="b">The right carrier value.</param>
    /// <returns><c>−∞</c> if either operand is <c>−∞</c>; otherwise <c>a + b</c>.</returns>
    internal static double Otimes(double a, double b)
        => double.IsNegativeInfinity(a) || double.IsNegativeInfinity(b) ? double.NegativeInfinity : a + b;

    /// <summary>Max-plus residuation of carrier values: the greatest <c>x</c> with <c>b ⊗ x ≤ a</c>.</summary>
    /// <param name="a">The dividend carrier value.</param>
    /// <param name="b">The divisor carrier value.</param>
    /// <returns>The carrier value of <c>a / b</c>.</returns>
    internal static double Residuate(double a, double b)
    {
        if (double.IsNegativeInfinity(b)) return double.PositiveInfinity;
        if (double.IsPositiveInfinity(a)) return double.PositiveInfinity;
        if (double.IsNegativeInfinity(a)) return double.NegativeInfinity;
        if (double.IsPositiveInfinity(b)) return double.NegativeInfinity;
        var r = a - b;
        // Rounding the difference upward can violate the bound on adding b back.
        // One predecessor suffices: it is at or below the exact difference, so
        // even the rounded sum cannot exceed the representable bound a.
        if (b + r > a)
        {
#if NET8_0_OR_GREATER
            r = Math.BitDecrement(r);
#else
            var bits = BitConverter.DoubleToInt64Bits(r);
            r = r == 0.0 ? -double.Epsilon : BitConverter.Int64BitsToDouble(bits + (r < 0 ? 1 : -1));
#endif
        }
        return r == 0.0 ? 0.0 : r;
    }

    /// <summary>Max-plus addition <c>a ⊕ b = max(a, b)</c>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns>The larger of the two scalars.</returns>
    /// <remarks>
    /// Associative, commutative and idempotent with neutral element <c>ε</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public static MaxPlus operator +(MaxPlus a, MaxPlus b) => a.Value >= b.Value ? a : b;

    /// <summary>Max-plus multiplication <c>a ⊗ b = a + b</c>, with <c>ε</c> absorbing.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><c>ε</c> if either operand is <c>ε</c> (even if the other is <c>⊤</c>); otherwise the conventional sum.</returns>
    /// <remarks>
    /// Associative and commutative with neutral element <c>e</c>; distributes over <c>⊕</c>. The convention
    /// <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c> follows Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.
    /// Finite sums that overflow become <c>⊤</c>.
    /// </remarks>
    public static MaxPlus operator *(MaxPlus a, MaxPlus b) => new(Otimes(a.Value, b.Value));

    /// <summary>
    /// Max-plus residuation (right division) <c>a / b</c>: the greatest <c>x</c> such that <c>b ⊗ x ≤ a</c>.
    /// </summary>
    /// <param name="a">The dividend.</param>
    /// <param name="b">The divisor.</param>
    /// <returns>
    /// <c>⊤</c> if <c>b = ε</c>; otherwise <c>⊤</c> if <c>a = ⊤</c>; otherwise <c>ε</c> if <c>a = ε</c>;
    /// otherwise <c>ε</c> if <c>b = ⊤</c>; otherwise <c>a − b</c>, stepped down if needed to preserve the bound.
    /// </returns>
    /// <remarks>
    /// In particular <c>ε / ε = ⊤</c> and <c>⊤ / ⊤ = ⊤</c>. See Baccelli, Cohen, Olsder and Quadrat (1992),
    /// Section 4.4 (residuation), and Cuninghame-Green (1979), <i>Minimax Algebra</i>, Chapter 3 (dual operations).
    /// </remarks>
    public static MaxPlus operator /(MaxPlus a, MaxPlus b) => new(Residuate(a.Value, b.Value));

    /// <summary>Determines whether <paramref name="a"/> is strictly smaller than <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &lt; b.Value</c>.</returns>
    /// <remarks>
    /// The natural order of the dioid (<c>a ≼ b ⇔ a ⊕ b = b</c>) coincides with the numeric order.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.
    /// </remarks>
    public static bool operator <(MaxPlus a, MaxPlus b) => a.Value < b.Value;

    /// <summary>Determines whether <paramref name="a"/> is smaller than or equal to <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &lt;= b.Value</c>, i.e. <c>a ⊕ b = b</c>.</returns>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public static bool operator <=(MaxPlus a, MaxPlus b) => a.Value <= b.Value;

    /// <summary>Determines whether <paramref name="a"/> is strictly greater than <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &gt; b.Value</c>.</returns>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public static bool operator >(MaxPlus a, MaxPlus b) => a.Value > b.Value;

    /// <summary>Determines whether <paramref name="a"/> is greater than or equal to <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &gt;= b.Value</c>, i.e. <c>a ⊕ b = a</c>.</returns>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public static bool operator >=(MaxPlus a, MaxPlus b) => a.Value >= b.Value;

    /// <summary>Converts a carrier value into a max-plus scalar.</summary>
    /// <param name="value">The carrier value (<c>−∞</c> is <c>ε</c>, <c>+∞</c> is <c>⊤</c>).</param>
    /// <returns>The scalar <c>new MaxPlus(value)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN.</exception>
    /// <remarks>Enables <c>MaxPlus a = 3;</c>. See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public static implicit operator MaxPlus(double value) => new(value);

    /// <summary>Extracts the carrier value of a max-plus scalar.</summary>
    /// <param name="value">The max-plus scalar whose carrier value is extracted.</param>
    /// <returns><see cref="Value"/>.</returns>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public static explicit operator double(MaxPlus value) => value.Value;

    /// <summary>
    /// Computes the max-plus power <c>a^⊗r = r · a</c> (conventional multiplication of the carrier value).
    /// </summary>
    /// <param name="exponent">A finite real exponent.</param>
    /// <returns>
    /// <see cref="E"/> when <paramref name="exponent"/> is zero (also for <c>ε</c> and <c>⊤</c>);
    /// otherwise <c>r · a</c>. Hence <c>ε^r = ε</c> and <c>⊤^r = ⊤</c> for <c>r &gt; 0</c>, while
    /// <c>ε^r = ⊤</c> and <c>⊤^r = ε</c> for <c>r &lt; 0</c>. Finite results that overflow become infinite.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is NaN or infinite.</exception>
    /// <remarks>
    /// For integer <c>k ≥ 0</c> this is the k-fold product <c>a ⊗ ... ⊗ a</c>; rational exponents are the
    /// usual extension in ℝmax. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2, and Heidergott,
    /// Olsder and van der Woude (2006), Section 1.1.
    /// </remarks>
    public MaxPlus Pow(double exponent)
    {
        if (double.IsNaN(exponent) || double.IsInfinity(exponent))
            throw new ArgumentOutOfRangeException(nameof(exponent), exponent, "The exponent must be a finite number.");
        return exponent == 0.0 ? E : new MaxPlus(exponent * Value);
    }

    /// <summary>Determines whether this scalar equals another up to a tolerance.</summary>
    /// <param name="other">The scalar to compare with.</param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance; absolute for magnitudes up to one and relative beyond
    /// (see <see cref="MaxPlusTolerance"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> when both are the same special element, or both are finite and close.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public bool ApproximatelyEquals(MaxPlus other, double tolerance = MaxPlusTolerance.Default)
        => MaxPlusTolerance.AreClose(Value, other.Value, tolerance);

    /// <summary>Compares this scalar with another in the natural (numeric) order.</summary>
    /// <param name="other">The scalar to compare with.</param>
    /// <returns>A negative number, zero or a positive number when this scalar is smaller, equal or greater.</returns>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public int CompareTo(MaxPlus other) => Value.CompareTo(other.Value);

    /// <summary>Formats the scalar symbolically: <c>"ε"</c>, <c>"e"</c>, <c>"⊤"</c> or a round-trippable invariant number.</summary>
    /// <returns>The text representation.</returns>
    /// <remarks>See <see cref="MaxPlusFormat"/> and Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3.</remarks>
    public override string ToString() => ToString(null, null);

    /// <summary>Formats the scalar with a format string and provider.</summary>
    /// <param name="format">
    /// <see langword="null"/>, empty or <c>"G"</c>: symbolic (<c>"ε"</c>, <c>"e"</c>, <c>"⊤"</c>, round-trippable numbers);
    /// <c>"E"</c>: like symbolic but the unit is written as the number <c>"0"</c>; any other string is a numeric
    /// format applied to finite values (so the unit is written numerically). <c>ε</c> and <c>⊤</c> are always symbolic.
    /// </param>
    /// <param name="formatProvider">The culture-specific format provider; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The text representation.</returns>
    /// <exception cref="FormatException"><paramref name="format"/> is not a valid numeric format.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/> and Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3.</remarks>
    public string ToString(string? format, IFormatProvider? formatProvider)
        => MaxPlusFormat.FormatScalar(Value, double.NegativeInfinity, format, formatProvider);

#if NET8_0_OR_GREATER
    /// <summary>Tries to format the scalar into a span of characters.</summary>
    /// <param name="destination">The destination buffer.</param>
    /// <param name="charsWritten">The number of characters written.</param>
    /// <param name="format">The format, as in <see cref="ToString(string?, IFormatProvider?)"/>.</param>
    /// <param name="provider">The format provider; invariant culture when null.</param>
    /// <returns><see langword="true"/> when the buffer was large enough.</returns>
    /// <exception cref="FormatException"><paramref name="format"/> is not a valid numeric format.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        => MaxPlusFormat.TryFormatScalar(Value, double.NegativeInfinity, destination, out charsWritten, format, provider);
#endif

    /// <summary>Parses a max-plus scalar.</summary>
    /// <param name="s">
    /// The text: <c>"ε"</c>/<c>"eps"</c>/<c>"epsilon"</c>/<c>"-inf"</c>/<c>"-∞"</c>/<c>"-infinity"</c> for <c>ε</c>,
    /// <c>"e"</c> for the unit, <c>"⊤"</c>/<c>"top"</c>/<c>"inf"</c>/<c>"+inf"</c>/<c>"∞"</c>/<c>"+∞"</c>/<c>"infinity"</c>
    /// for <c>⊤</c> (case-insensitive, trimmed), or a finite number.
    /// </param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed scalar.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is not a valid max-plus scalar.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/> and Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3.</remarks>
    public static MaxPlus Parse(string s, IFormatProvider? provider = null)
    {
        if (s is null) throw new ArgumentNullException(nameof(s));
        return Parse(s.AsSpan(), provider);
    }

    /// <summary>Parses a max-plus scalar from a span of characters.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed scalar.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> is not a valid max-plus scalar.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public static MaxPlus Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
    {
        if (!TryParse(s, provider, out var result))
            throw new FormatException($"'{s.ToString()}' is not a valid max-plus scalar.");
        return result;
    }

    /// <summary>Tries to parse a max-plus scalar using the invariant culture.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise (including null input).</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? s, out MaxPlus result) => TryParse(s, null, out result);

    /// <summary>Tries to parse a max-plus scalar.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise (including null input).</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out MaxPlus result)
    {
        if (s is null)
        {
            result = default;
            return false;
        }
        return TryParse(s.AsSpan(), provider, out result);
    }

    /// <summary>Tries to parse a max-plus scalar from a span using the invariant culture.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse(ReadOnlySpan<char> s, out MaxPlus result) => TryParse(s, null, out result);

    /// <summary>Tries to parse a max-plus scalar from a span.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out MaxPlus result)
    {
        if (MaxPlusFormat.TryParseScalar(s, provider, double.NegativeInfinity, out var v))
        {
            result = new MaxPlus(v);
            return true;
        }
        result = default;
        return false;
    }
}
