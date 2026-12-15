using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
#if NET8_0_OR_GREATER
using System.Numerics;
#endif

namespace UltraDES.MaxPlus;

/// <summary>
/// A scalar of the (completed) min-plus semiring <c>ℝmin = (ℝ ∪ {+∞, −∞}, ⊕, ⊗)</c>, the order dual
/// of <see cref="MaxPlus"/>, where <c>a ⊕ b = min(a, b)</c> and <c>a ⊗ b = a + b</c>. The zero element
/// <see cref="Epsilon"/> is <c>ε = +∞</c>, the unit <see cref="E"/> is <c>e = 0</c> and the top element
/// <see cref="Top"/> is <c>⊤ = −∞</c>.
/// </summary>
/// <remarks>
/// <para>
/// The C# operators map to the min-plus semiring operations: <c>+</c> is <c>⊕</c> (minimum), <c>*</c> is
/// <c>⊗</c> (conventional addition) and <c>/</c> is the min-plus residuation (the least numeric <c>x</c>,
/// i.e. greatest in the dioid order, such that <c>b ⊗ x ≥ a</c>). The comparison operators compare the
/// underlying extended real <see cref="Value"/> (which is the reverse of the dioid natural order
/// <c>a ≼ b ⇔ a ⊕ b = b ⇔ a ≥ b</c>).
/// </para>
/// <para>
/// Negation <c>v ↦ −v</c> establishes an isomorphism between <see cref="MinPlus"/> and
/// <see cref="MaxPlus"/>, exposed via explicit cast operators. The element <c>ε = +∞</c> is absorbing
/// for <c>⊗</c>, including against <c>⊤ = −∞</c>: <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>. NaN is rejected and
/// negative zero is normalized to zero. The default value of the struct is <see cref="E"/> (<c>0</c>).
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Section 3.2 and Section 4.4; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
/// Princeton University Press, Chapter 1; Butkovič (2010), <i>Max-linear Systems: Theory and
/// Algorithms</i>, Springer, Chapter 1; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer.
/// </para>
/// </remarks>
public readonly record struct MinPlus : IComparable<MinPlus>, IFormattable
#if NET8_0_OR_GREATER
    , ISpanFormattable, IParsable<MinPlus>, ISpanParsable<MinPlus>,
    IAdditionOperators<MinPlus, MinPlus, MinPlus>, IMultiplyOperators<MinPlus, MinPlus, MinPlus>,
    IAdditiveIdentity<MinPlus, MinPlus>, IMultiplicativeIdentity<MinPlus, MinPlus>, ISemiring<MinPlus>
#endif
{
    /// <summary>
    /// Creates a min-plus scalar from its carrier value.
    /// </summary>
    /// <param name="value">
    /// The carrier value: <see cref="double.PositiveInfinity"/> for <c>ε</c>, <c>0</c> for <c>e</c>,
    /// <see cref="double.NegativeInfinity"/> for <c>⊤</c>, or any finite number. Negative zero is
    /// normalized to zero.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MinPlus(double value)
    {
        if (double.IsNaN(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "NaN is not a min-plus scalar.");
        Value = value == 0.0 ? 0.0 : value;
    }

    /// <summary>Gets the carrier value (<c>+∞</c> for <c>ε</c>, <c>−∞</c> for <c>⊤</c>).</summary>
    /// <value>A non-NaN <see cref="double"/>; never negative zero.</value>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public double Value { get; }

    /// <summary>Gets the zero element <c>ε = +∞</c>: neutral for <c>⊕</c> (min) and absorbing for <c>⊗</c>.</summary>
    /// <value>The min-plus scalar with value <see cref="double.PositiveInfinity"/>.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MinPlus Epsilon => new(double.PositiveInfinity);

    /// <summary>Gets the unit element <c>e = 0</c>: neutral for <c>⊗</c>.</summary>
    /// <value>The min-plus scalar with value <c>0</c>.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MinPlus E => new(0.0);

    /// <summary>Gets the top element <c>⊤ = −∞</c>, the greatest element in the min-plus dioid order.</summary>
    /// <value>The min-plus scalar with value <see cref="double.NegativeInfinity"/>.</value>
    /// <remarks>
    /// The top element completes the min-plus dioid so that residuation is total (e.g. <c>a / ε = ⊤</c>).
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.
    /// </remarks>
    public static MinPlus Top => new(double.NegativeInfinity);

#if NET8_0_OR_GREATER
    /// <inheritdoc cref="Epsilon"/>
    static MinPlus IAdditiveIdentity<MinPlus, MinPlus>.AdditiveIdentity => Epsilon;

    /// <inheritdoc cref="E"/>
    static MinPlus IMultiplicativeIdentity<MinPlus, MinPlus>.MultiplicativeIdentity => E;

    /// <inheritdoc cref="ISemiring{T}.IsIdempotent"/>
    static bool ISemiring<MinPlus>.IsIdempotent => true;
#endif

    /// <summary>Gets a value indicating whether this scalar is the zero element <c>ε</c> (+∞).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is positive infinity.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public bool IsEpsilon => double.IsPositiveInfinity(Value);

    /// <summary>Gets a value indicating whether this scalar is the unit element <c>e</c> (0).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is zero.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public bool IsE => Value == 0.0;

    /// <summary>Gets a value indicating whether this scalar is the top element <c>⊤</c> (−∞).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is negative infinity.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.</remarks>
    public bool IsTop => double.IsNegativeInfinity(Value);

    /// <summary>Gets a value indicating whether this scalar is finite (neither <c>ε</c> nor <c>⊤</c>).</summary>
    /// <value><see langword="true"/> when <see cref="Value"/> is a finite number.</value>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public bool IsFinite => !double.IsInfinity(Value);

    /// <summary>Min-plus product of two carrier values with <c>ε = +∞</c> absorbing (also against <c>⊤ = −∞</c>).</summary>
    /// <param name="a">The left carrier value.</param>
    /// <param name="b">The right carrier value.</param>
    /// <returns><c>+∞</c> if either operand is <c>+∞</c>; otherwise <c>a + b</c>.</returns>
    internal static double Otimes(double a, double b)
        => double.IsPositiveInfinity(a) || double.IsPositiveInfinity(b) ? double.PositiveInfinity : a + b;

    /// <summary>Min-plus residuation of carrier values: the least numeric <c>x</c> with <c>b ⊗ x ≥ a</c>.</summary>
    /// <param name="a">The dividend carrier value.</param>
    /// <param name="b">The divisor carrier value.</param>
    /// <returns>The carrier value of <c>a / b</c>.</returns>
    internal static double Residuate(double a, double b)
    {
        if (double.IsPositiveInfinity(b)) return double.NegativeInfinity;
        if (double.IsNegativeInfinity(a)) return double.NegativeInfinity;
        if (double.IsPositiveInfinity(a)) return double.PositiveInfinity;
        if (double.IsNegativeInfinity(b)) return double.PositiveInfinity;
        var r = a - b;
        return r == 0.0 ? 0.0 : r;
    }

    /// <summary>Min-plus addition <c>a ⊕ b = min(a, b)</c>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns>The smaller of the two scalars.</returns>
    /// <remarks>
    /// Associative, commutative and idempotent with neutral element <c>ε = +∞</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public static MinPlus operator +(MinPlus a, MinPlus b) => a.Value <= b.Value ? a : b;

    /// <summary>Min-plus multiplication <c>a ⊗ b = a + b</c>, with <c>ε = +∞</c> absorbing.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><c>ε</c> if either operand is <c>ε</c> (even if the other is <c>⊤</c>); otherwise the conventional sum.</returns>
    /// <remarks>
    /// Associative and commutative with neutral element <c>e = 0</c>; distributes over <c>⊕</c>. The convention
    /// <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c> follows Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.
    /// </remarks>
    public static MinPlus operator *(MinPlus a, MinPlus b) => new(Otimes(a.Value, b.Value));

    /// <summary>
    /// Min-plus residuation <c>a / b</c>: the least numeric <c>x</c> (greatest in the min-plus dioid order)
    /// such that <c>b ⊗ x ≥ a</c>.
    /// </summary>
    /// <param name="a">The dividend.</param>
    /// <param name="b">The divisor.</param>
    /// <returns>
    /// <c>⊤</c> if <c>b = ε</c>; otherwise <c>⊤</c> if <c>a = ⊤</c>; otherwise <c>ε</c> if <c>a = ε</c>;
    /// otherwise <c>ε</c> if <c>b = ⊤</c>; otherwise the conventional difference <c>a − b</c>.
    /// </returns>
    /// <remarks>
    /// Dual to <see cref="MaxPlus.operator /(MaxPlus, MaxPlus)"/> under negation:
    /// <c>(MinPlus)((MaxPlus)a / (MaxPlus)b) == a / b</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4, and Cuninghame-Green (1979),
    /// <i>Minimax Algebra</i>, Chapter 3.
    /// </remarks>
    public static MinPlus operator /(MinPlus a, MinPlus b) => new(Residuate(a.Value, b.Value));

    /// <summary>Determines whether <paramref name="a"/> is numerically smaller than <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &lt; b.Value</c>.</returns>
    /// <remarks>
    /// Compares the underlying real-extended values (the reverse of the min-plus dioid order
    /// <c>a ≼ b ⇔ a ≥ b</c>). See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.
    /// </remarks>
    public static bool operator <(MinPlus a, MinPlus b) => a.Value < b.Value;

    /// <summary>Determines whether <paramref name="a"/> is numerically less than or equal to <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &lt;= b.Value</c>.</returns>
    /// <remarks>Compares the underlying real-extended values. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public static bool operator <=(MinPlus a, MinPlus b) => a.Value <= b.Value;

    /// <summary>Determines whether <paramref name="a"/> is numerically greater than <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &gt; b.Value</c>.</returns>
    /// <remarks>Compares the underlying real-extended values. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public static bool operator >(MinPlus a, MinPlus b) => a.Value > b.Value;

    /// <summary>Determines whether <paramref name="a"/> is numerically greater than or equal to <paramref name="b"/>.</summary>
    /// <param name="a">The left operand.</param>
    /// <param name="b">The right operand.</param>
    /// <returns><see langword="true"/> when <c>a.Value &gt;= b.Value</c>.</returns>
    /// <remarks>Compares the underlying real-extended values. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public static bool operator >=(MinPlus a, MinPlus b) => a.Value >= b.Value;

    /// <summary>Converts a carrier value into a min-plus scalar.</summary>
    /// <param name="value">The carrier value (<c>+∞</c> is <c>ε</c>, <c>−∞</c> is <c>⊤</c>).</param>
    /// <returns>The scalar <c>new MinPlus(value)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN.</exception>
    /// <remarks>Enables <c>MinPlus a = 3;</c>. See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public static implicit operator MinPlus(double value) => new(value);

    /// <summary>Extracts the carrier value of a min-plus scalar.</summary>
    /// <param name="value">The scalar.</param>
    /// <returns><see cref="Value"/>.</returns>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Section 1.1.</remarks>
    public static explicit operator double(MinPlus value) => value.Value;

    /// <summary>
    /// Converts a <see cref="MaxPlus"/> scalar into its <see cref="MinPlus"/> dual by negation (<c>v ↦ −v</c>).
    /// </summary>
    /// <param name="value">The max-plus scalar.</param>
    /// <returns>The dual min-plus scalar with value <c>-value.Value</c>.</returns>
    /// <remarks>
    /// Maps <see cref="MaxPlus.Epsilon"/> to <see cref="Epsilon"/>, <see cref="MaxPlus.E"/> to <see cref="E"/>,
    /// and <see cref="MaxPlus.Top"/> to <see cref="Top"/>, preserving <c>⊕</c>, <c>⊗</c> and residuation.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2, and Cuninghame-Green (1979), Chapter 1.
    /// </remarks>
    public static explicit operator MinPlus(MaxPlus value) => new(-value.Value);

    /// <summary>
    /// Converts a <see cref="MinPlus"/> scalar into its <see cref="MaxPlus"/> dual by negation (<c>v ↦ −v</c>).
    /// </summary>
    /// <param name="value">The min-plus scalar.</param>
    /// <returns>The dual max-plus scalar with value <c>-value.Value</c>.</returns>
    /// <remarks>
    /// Maps <see cref="Epsilon"/> to <see cref="MaxPlus.Epsilon"/>, <see cref="E"/> to <see cref="MaxPlus.E"/>,
    /// and <see cref="Top"/> to <see cref="MaxPlus.Top"/>, preserving <c>⊕</c>, <c>⊗</c> and residuation.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2, and Cuninghame-Green (1979), Chapter 1.
    /// </remarks>
    public static explicit operator MaxPlus(MinPlus value) => new(-value.Value);

    /// <summary>
    /// Computes the min-plus power <c>a^⊗r = r · a</c> (conventional multiplication of the carrier value).
    /// </summary>
    /// <param name="exponent">A finite real exponent.</param>
    /// <returns>
    /// <see cref="E"/> when <paramref name="exponent"/> is zero (also for <c>ε</c> and <c>⊤</c>);
    /// otherwise <c>r · a</c>. Hence <c>ε^r = ε</c> and <c>⊤^r = ⊤</c> for <c>r &gt; 0</c>, while
    /// <c>ε^r = ⊤</c> and <c>⊤^r = ε</c> for <c>r &lt; 0</c>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is NaN or infinite.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MinPlus Pow(double exponent)
    {
        if (double.IsNaN(exponent) || double.IsInfinity(exponent))
            throw new ArgumentOutOfRangeException(nameof(exponent), exponent, "The exponent must be a finite number.");
        return exponent == 0.0 ? E : new MinPlus(exponent * Value);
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
    public bool ApproximatelyEquals(MinPlus other, double tolerance = MaxPlusTolerance.Default)
        => MaxPlusTolerance.AreClose(Value, other.Value, tolerance);

    /// <summary>Compares this scalar with another by their underlying numeric values.</summary>
    /// <param name="other">The scalar to compare with.</param>
    /// <returns>A negative number, zero or a positive number when this scalar's value is smaller, equal or greater.</returns>
    /// <remarks>
    /// Uses the standard numeric order (the reverse of the min-plus dioid order).
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.
    /// </remarks>
    public int CompareTo(MinPlus other) => Value.CompareTo(other.Value);

    /// <summary>Formats the scalar symbolically: <c>"ε"</c> (+∞), <c>"e"</c> (0), <c>"⊤"</c> (−∞) or a round-trippable invariant number.</summary>
    /// <returns>The text representation.</returns>
    /// <remarks>See <see cref="MaxPlusFormat"/> and Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3.</remarks>
    public override string ToString() => ToString(null, null);

    /// <summary>Formats the scalar with a format string and provider.</summary>
    /// <param name="format">
    /// <see langword="null"/>, empty or <c>"G"</c>: symbolic (<c>"ε"</c>, <c>"e"</c>, <c>"⊤"</c>, round-trippable numbers);
    /// <c>"E"</c>: like symbolic but the unit is written as the number <c>"0"</c>; any other string is a numeric
    /// format applied to finite values. <c>ε</c> and <c>⊤</c> are always symbolic.
    /// </param>
    /// <param name="formatProvider">The culture-specific format provider; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The text representation.</returns>
    /// <exception cref="FormatException"><paramref name="format"/> is not a valid numeric format.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/> and Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3.</remarks>
    public string ToString(string? format, IFormatProvider? formatProvider)
        => MaxPlusFormat.FormatScalar(Value, double.PositiveInfinity, format, formatProvider);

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
    {
        var text = ToString(format.IsEmpty ? null : format.ToString(), provider);
        if (text.Length > destination.Length)
        {
            charsWritten = 0;
            return false;
        }
        text.AsSpan().CopyTo(destination);
        charsWritten = text.Length;
        return true;
    }
#endif

    /// <summary>Parses a min-plus scalar.</summary>
    /// <param name="s">
    /// The text: <c>"ε"</c>/<c>"eps"</c>/<c>"epsilon"</c>/<c>"inf"</c>/<c>"+inf"</c>/<c>"∞"</c>/<c>"+∞"</c>/<c>"infinity"</c>
    /// for <c>ε = +∞</c>, <c>"e"</c> for the unit,
    /// <c>"⊤"</c>/<c>"top"</c>/<c>"-inf"</c>/<c>"-∞"</c>/<c>"-infinity"</c> for <c>⊤ = −∞</c>
    /// (case-insensitive, trimmed), or a finite number.
    /// </param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed scalar.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is not a valid min-plus scalar.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/> and Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 3.</remarks>
    public static MinPlus Parse(string s, IFormatProvider? provider = null)
    {
        if (s is null) throw new ArgumentNullException(nameof(s));
        return Parse(s.AsSpan(), provider);
    }

    /// <summary>Parses a min-plus scalar from a span of characters.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed scalar.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> is not a valid min-plus scalar.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public static MinPlus Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
    {
        if (!TryParse(s, provider, out var result))
            throw new FormatException($"'{s.ToString()}' is not a valid min-plus scalar.");
        return result;
    }

    /// <summary>Tries to parse a min-plus scalar using the invariant culture.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise (including null input).</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? s, out MinPlus result) => TryParse(s, null, out result);

    /// <summary>Tries to parse a min-plus scalar.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise (including null input).</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out MinPlus result)
    {
        if (s is null)
        {
            result = default;
            return false;
        }
        return TryParse(s.AsSpan(), provider, out result);
    }

    /// <summary>Tries to parse a min-plus scalar from a span using the invariant culture.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse(ReadOnlySpan<char> s, out MinPlus result) => TryParse(s, null, out result);

    /// <summary>Tries to parse a min-plus scalar from a span.</summary>
    /// <param name="s">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed scalar, or <see cref="E"/> on failure.</param>
    /// <returns><see langword="true"/> on success.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out MinPlus result)
    {
        if (MaxPlusFormat.TryParseScalar(s, provider, double.PositiveInfinity, out var v))
        {
            result = new MinPlus(v);
            return true;
        }
        result = default;
        return false;
    }
}
