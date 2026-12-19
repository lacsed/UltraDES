using System.Globalization;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class SemiringsTests
{
    private static MaxPlus[] GenerateRandomMaxPlus(Random rng, int count)
    {
        var values = new MaxPlus[count];
        for (var i = 0; i < count; i++)
        {
            var r = rng.NextDouble();
            values[i] = r switch
            {
                < 0.15 => MaxPlus.Epsilon,
                < 0.25 => MaxPlus.E,
                < 0.35 => MaxPlus.Top,
                _ => new MaxPlus(Math.Round((rng.NextDouble() * 40.0) - 20.0, 4)),
            };
        }
        return values;
    }

    private static MinPlus[] GenerateRandomMinPlus(Random rng, int count)
    {
        var values = new MinPlus[count];
        for (var i = 0; i < count; i++)
        {
            var r = rng.NextDouble();
            values[i] = r switch
            {
                < 0.15 => MinPlus.Epsilon,
                < 0.25 => MinPlus.E,
                < 0.35 => MinPlus.Top,
                _ => new MinPlus(Math.Round((rng.NextDouble() * 40.0) - 20.0, 4)),
            };
        }
        return values;
    }

    [Fact]
    public void MaxPlus_ConstantsAndFlags_AreConsistent()
    {
        Assert.True(MaxPlus.Epsilon.IsEpsilon);
        Assert.False(MaxPlus.Epsilon.IsE);
        Assert.False(MaxPlus.Epsilon.IsTop);
        Assert.False(MaxPlus.Epsilon.IsFinite);
        Assert.Equal(double.NegativeInfinity, (double)MaxPlus.Epsilon);

        Assert.True(MaxPlus.E.IsE);
        Assert.True(MaxPlus.E.IsFinite);
        Assert.False(MaxPlus.E.IsEpsilon);
        Assert.False(MaxPlus.E.IsTop);
        Assert.Equal(0.0, (double)MaxPlus.E);
        Assert.Equal(MaxPlus.E, default(MaxPlus));

        Assert.True(MaxPlus.Top.IsTop);
        Assert.False(MaxPlus.Top.IsEpsilon);
        Assert.False(MaxPlus.Top.IsE);
        Assert.False(MaxPlus.Top.IsFinite);
        Assert.Equal(double.PositiveInfinity, (double)MaxPlus.Top);

        MaxPlus finite = 3.5;
        Assert.True(finite.IsFinite);
        Assert.Equal(3.5, finite.Value);

        // Negative zero is normalized to +0.0
        var negZero = new MaxPlus(-0.0);
        Assert.Equal(MaxPlus.E, negZero);
        Assert.Equal(MaxPlus.E.GetHashCode(), negZero.GetHashCode());
        Assert.False(double.IsNegative(negZero.Value));

        Assert.Throws<ArgumentOutOfRangeException>(() => new MaxPlus(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => { MaxPlus _ = double.NaN; });
    }

    [Fact]
    public void MinPlus_ConstantsAndFlags_AreConsistent()
    {
        Assert.True(MinPlus.Epsilon.IsEpsilon);
        Assert.False(MinPlus.Epsilon.IsE);
        Assert.False(MinPlus.Epsilon.IsTop);
        Assert.False(MinPlus.Epsilon.IsFinite);
        Assert.Equal(double.PositiveInfinity, (double)MinPlus.Epsilon);

        Assert.True(MinPlus.E.IsE);
        Assert.True(MinPlus.E.IsFinite);
        Assert.Equal(0.0, (double)MinPlus.E);
        Assert.Equal(MinPlus.E, default(MinPlus));

        Assert.True(MinPlus.Top.IsTop);
        Assert.False(MinPlus.Top.IsFinite);
        Assert.Equal(double.NegativeInfinity, (double)MinPlus.Top);

        var negZero = new MinPlus(-0.0);
        Assert.Equal(MinPlus.E, negZero);
        Assert.Equal(MinPlus.E.GetHashCode(), negZero.GetHashCode());
        Assert.False(double.IsNegative(negZero.Value));

        Assert.Throws<ArgumentOutOfRangeException>(() => new MinPlus(double.NaN));
    }

    [Fact]
    public void MaxPlus_AlgebraicLaws_HoldOnSeededRandomData()
    {
        var rng = new Random(42);
        var vals = GenerateRandomMaxPlus(rng, 60);

        // Explicit absorbing laws with Top
        Assert.Equal(MaxPlus.Epsilon, MaxPlus.Epsilon * MaxPlus.Top);
        Assert.Equal(MaxPlus.Epsilon, MaxPlus.Top * MaxPlus.Epsilon);
        Assert.Equal(MaxPlus.Top, MaxPlus.Top * MaxPlus.Top);
        Assert.Equal(MaxPlus.Top, MaxPlus.Top * new MaxPlus(-5.0));

        for (var i = 0; i < vals.Length; i++)
        {
            var a = vals[i];
            var b = vals[(i * 7 + 3) % vals.Length];
            var c = vals[(i * 13 + 5) % vals.Length];

            // Identities & idempotence
            Assert.Equal(a, a + MaxPlus.Epsilon);
            Assert.Equal(a, MaxPlus.Epsilon + a);
            Assert.Equal(a, a * MaxPlus.E);
            Assert.Equal(a, MaxPlus.E * a);
            Assert.Equal(a, a + a);
            Assert.Equal(MaxPlus.Epsilon, a * MaxPlus.Epsilon);
            Assert.Equal(MaxPlus.Epsilon, MaxPlus.Epsilon * a);

            // Commutativity
            Assert.Equal(a + b, b + a);
            Assert.True((a * b).ApproximatelyEquals(b * a, 1e-12));

            // Associativity
            Assert.Equal((a + b) + c, a + (b + c));
            Assert.True(((a * b) * c).ApproximatelyEquals(a * (b * c), 1e-12));

            // Distributivity of ⊗ over ⊕
            Assert.True((a * (b + c)).ApproximatelyEquals((a * b) + (a * c), 1e-12));
            Assert.True(((a + b) * c).ApproximatelyEquals((a * c) + (b * c), 1e-12));
        }
    }

    [Fact]
    public void MinPlus_AlgebraicLaws_HoldOnSeededRandomData()
    {
        var rng = new Random(101);
        var vals = GenerateRandomMinPlus(rng, 60);

        Assert.Equal(MinPlus.Epsilon, MinPlus.Epsilon * MinPlus.Top);
        Assert.Equal(MinPlus.Epsilon, MinPlus.Top * MinPlus.Epsilon);
        Assert.Equal(MinPlus.Top, MinPlus.Top * MinPlus.Top);

        for (var i = 0; i < vals.Length; i++)
        {
            var a = vals[i];
            var b = vals[(i * 5 + 1) % vals.Length];
            var c = vals[(i * 11 + 7) % vals.Length];

            Assert.Equal(a, a + MinPlus.Epsilon);
            Assert.Equal(a, MinPlus.Epsilon + a);
            Assert.Equal(a, a * MinPlus.E);
            Assert.Equal(a, MinPlus.E * a);
            Assert.Equal(a, a + a);
            Assert.Equal(MinPlus.Epsilon, a * MinPlus.Epsilon);
            Assert.Equal(MinPlus.Epsilon, MinPlus.Epsilon * a);

            Assert.Equal(a + b, b + a);
            Assert.True((a * b).ApproximatelyEquals(b * a, 1e-12));
            Assert.Equal((a + b) + c, a + (b + c));
            Assert.True(((a * b) * c).ApproximatelyEquals(a * (b * c), 1e-12));
            Assert.True((a * (b + c)).ApproximatelyEquals((a * b) + (a * c), 1e-12));
            Assert.True(((a + b) * c).ApproximatelyEquals((a * c) + (b * c), 1e-12));
        }
    }

    [Fact]
    public void MaxPlus_Residuation_AllNineCasesAndAdjunction()
    {
        MaxPlus eps = MaxPlus.Epsilon, f1 = 7.0, f2 = 2.5, top = MaxPlus.Top;

        // Complete 3x3 table over {ε, finite, ⊤}
        Assert.Equal(top, eps / eps);
        Assert.Equal(eps, eps / f2);
        Assert.Equal(eps, eps / top);

        Assert.Equal(top, f1 / eps);
        Assert.Equal(new MaxPlus(4.5), f1 / f2);
        Assert.Equal(eps, f1 / top);

        Assert.Equal(top, top / eps);
        Assert.Equal(top, top / f2);
        Assert.Equal(top, top / top);

        // Verify Galois adjunction: b ⊗ x <= a  <=>  x <= a / b
        MaxPlus[] probe = [eps, -10.0, 0.0, 2.5, 4.5, 7.0, 100.0, top];
        foreach (var a in probe)
        {
            foreach (var b in probe)
            {
                var q = a / b;
                // Subsolution property: b ⊗ (a / b) <= a
                Assert.True((b * q) <= a, $"Subsolution failed for a={a}, b={b}, q={q}");
                foreach (var x in probe)
                {
                    Assert.Equal((b * x) <= a, x <= q);
                }
            }
        }
    }

    [Fact]
    public void MinPlus_Residuation_AllNineCasesAndAdjunction()
    {
        MinPlus eps = MinPlus.Epsilon, f1 = 7.0, f2 = 2.5, top = MinPlus.Top;

        // Complete 3x3 table over {ε (+∞), finite, ⊤ (-∞)}
        Assert.Equal(top, eps / eps);
        Assert.Equal(eps, eps / f2);
        Assert.Equal(eps, eps / top);

        Assert.Equal(top, f1 / eps);
        Assert.Equal(new MinPlus(4.5), f1 / f2);
        Assert.Equal(eps, f1 / top);

        Assert.Equal(top, top / eps);
        Assert.Equal(top, top / f2);
        Assert.Equal(top, top / top);

        // Verify adjunction: b ⊗ x >= a  <=>  x >= a / b
        MinPlus[] probe = [top, -10.0, 0.0, 2.5, 4.5, 7.0, 100.0, eps];
        foreach (var a in probe)
        {
            foreach (var b in probe)
            {
                var q = a / b;
                Assert.True((b * q) >= a, $"Supersolution failed for a={a}, b={b}, q={q}");
                foreach (var x in probe)
                {
                    Assert.Equal((b * x) >= a, x >= q);
                }
            }
        }
    }

    [Fact]
    public void MinPlusMaxPlus_DualityByNegation_PreservesAllOperations()
    {
        Assert.Equal(MinPlus.Epsilon, (MinPlus)MaxPlus.Epsilon);
        Assert.Equal(MinPlus.E, (MinPlus)MaxPlus.E);
        Assert.Equal(MinPlus.Top, (MinPlus)MaxPlus.Top);
        Assert.Equal(MaxPlus.Epsilon, (MaxPlus)MinPlus.Epsilon);
        Assert.Equal(MaxPlus.E, (MaxPlus)MinPlus.E);
        Assert.Equal(MaxPlus.Top, (MaxPlus)MinPlus.Top);

        MaxPlus[] sample = [MaxPlus.Epsilon, -4.5, 0.0, 3.25, MaxPlus.Top];
        foreach (var a in sample)
        {
            var da = (MinPlus)a;
            Assert.Equal(a, (MaxPlus)da);
            Assert.Equal((MinPlus)a.Pow(2.5), da.Pow(2.5));
            Assert.Equal((MinPlus)a.Pow(-1.5), da.Pow(-1.5));
            Assert.Equal((MinPlus)a.Pow(0.0), da.Pow(0.0));

            foreach (var b in sample)
            {
                var db = (MinPlus)b;
                Assert.Equal((MinPlus)(a + b), da + db);
                Assert.Equal((MinPlus)(a * b), da * db);
                Assert.Equal((MinPlus)(a / b), da / db);
                Assert.Equal(a <= b, da >= db);
            }
        }
    }

    [Fact]
    public void Pow_EdgeCasesAndValidation()
    {
        Assert.Equal(new MaxPlus(12.0), new MaxPlus(3.0).Pow(4));
        Assert.Equal(MaxPlus.E, MaxPlus.Epsilon.Pow(0));
        Assert.Equal(MaxPlus.E, MaxPlus.Top.Pow(0));
        Assert.Equal(MaxPlus.Epsilon, MaxPlus.Epsilon.Pow(2));
        Assert.Equal(MaxPlus.Top, MaxPlus.Epsilon.Pow(-2));
        Assert.Equal(MaxPlus.Top, MaxPlus.Top.Pow(2));
        Assert.Equal(MaxPlus.Epsilon, MaxPlus.Top.Pow(-2));

        Assert.Throws<ArgumentOutOfRangeException>(() => new MaxPlus(2.0).Pow(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MaxPlus(2.0).Pow(double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MinPlus(2.0).Pow(double.NegativeInfinity));
    }

    [Fact]
    public void Comparisons_WorkForMaxPlusAndMinPlus()
    {
        Assert.True(MaxPlus.Epsilon < new MaxPlus(-100));
        Assert.True(new MaxPlus(-100) < MaxPlus.E);
        Assert.True(MaxPlus.E < new MaxPlus(5));
        Assert.True(new MaxPlus(5) < MaxPlus.Top);
        Assert.True(new MaxPlus(5) <= new MaxPlus(5));
        Assert.True(new MaxPlus(5) >= new MaxPlus(5));
        Assert.True(MaxPlus.Top > MaxPlus.Epsilon);
        Assert.True(MaxPlus.Epsilon.CompareTo(MaxPlus.Top) < 0);

        Assert.True(MinPlus.Top < new MinPlus(-100));
        Assert.True(new MinPlus(-100) < MinPlus.E);
        Assert.True(MinPlus.E < new MinPlus(5));
        Assert.True(new MinPlus(5) < MinPlus.Epsilon);
        Assert.True(MinPlus.Epsilon > MinPlus.Top);
        Assert.True(MinPlus.Top.CompareTo(MinPlus.Epsilon) < 0);
    }

    [Fact]
    public void Tolerance_HandlesSpecialValuesAndValidation()
    {
        Assert.True(MaxPlus.Epsilon.ApproximatelyEquals(MaxPlus.Epsilon));
        Assert.True(MaxPlus.Top.ApproximatelyEquals(MaxPlus.Top));
        Assert.False(MaxPlus.Epsilon.ApproximatelyEquals(MaxPlus.Top));
        Assert.False(MaxPlus.Epsilon.ApproximatelyEquals(new MaxPlus(-1e300)));
        Assert.False(MaxPlus.Top.ApproximatelyEquals(new MaxPlus(1e300)));
        Assert.True(new MaxPlus(1.0).ApproximatelyEquals(new MaxPlus(1.0 + 5e-10)));
        Assert.False(new MaxPlus(1.0).ApproximatelyEquals(new MaxPlus(1.0 + 1e-6)));
        Assert.True(new MaxPlus(1e6).ApproximatelyEquals(new MaxPlus(1e6 + 5e-4))); // relative tolerance

        Assert.False(MaxPlusTolerance.AreClose(double.NaN, double.NaN, 1e-9));
        Assert.False(MaxPlusTolerance.AreClose(double.NaN, 0.0, 1e-9));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusTolerance.AreClose(0, 0, -1e-9));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusTolerance.AreClose(0, 0, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusTolerance.AreClose(0, 0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlus.E.ApproximatelyEquals(MaxPlus.E, -1));
    }

    [Theory]
    [InlineData("ε", double.NegativeInfinity)]
    [InlineData(" eps ", double.NegativeInfinity)]
    [InlineData("EPSILON", double.NegativeInfinity)]
    [InlineData("-inf", double.NegativeInfinity)]
    [InlineData("-∞", double.NegativeInfinity)]
    [InlineData("-Infinity", double.NegativeInfinity)]
    [InlineData("e", 0.0)]
    [InlineData(" E ", 0.0)]
    [InlineData("0", 0.0)]
    [InlineData("-0", 0.0)]
    [InlineData("⊤", double.PositiveInfinity)]
    [InlineData("top", double.PositiveInfinity)]
    [InlineData("TOP", double.PositiveInfinity)]
    [InlineData("inf", double.PositiveInfinity)]
    [InlineData("+inf", double.PositiveInfinity)]
    [InlineData("∞", double.PositiveInfinity)]
    [InlineData("+∞", double.PositiveInfinity)]
    [InlineData("infinity", double.PositiveInfinity)]
    [InlineData("3.25", 3.25)]
    [InlineData("-12.5e-1", -1.25)]
    public void MaxPlus_Parse_AcceptsAllKeywordsAndNumbers(string text, double expected)
    {
        var parsed = MaxPlus.Parse(text);
        Assert.Equal(new MaxPlus(expected), parsed);
        Assert.True(MaxPlus.TryParse(text, out var tryParsed));
        Assert.Equal(parsed, tryParsed);
        Assert.True(MaxPlus.TryParse(text.AsSpan(), out var spanParsed));
        Assert.Equal(parsed, spanParsed);
    }

    [Theory]
    [InlineData("ε", double.PositiveInfinity)]
    [InlineData("eps", double.PositiveInfinity)]
    [InlineData("inf", double.PositiveInfinity)]
    [InlineData("+∞", double.PositiveInfinity)]
    [InlineData("e", 0.0)]
    [InlineData("⊤", double.NegativeInfinity)]
    [InlineData("top", double.NegativeInfinity)]
    [InlineData("-inf", double.NegativeInfinity)]
    [InlineData("-∞", double.NegativeInfinity)]
    [InlineData("4.5", 4.5)]
    public void MinPlus_Parse_AcceptsAllKeywordsAndNumbers(string text, double expected)
    {
        var parsed = MinPlus.Parse(text);
        Assert.Equal(new MinPlus(expected), parsed);
        Assert.True(MinPlus.TryParse(text, out var tryParsed));
        Assert.Equal(parsed, tryParsed);
    }

    [Fact]
    public void ParseAndFormat_RoundTripsAndFormatSpecifiers()
    {
        Assert.Equal("ε", MaxPlus.Epsilon.ToString());
        Assert.Equal("e", MaxPlus.E.ToString());
        Assert.Equal("⊤", MaxPlus.Top.ToString());
        Assert.Equal("0", MaxPlus.E.ToString("E", CultureInfo.InvariantCulture));
        Assert.Equal("0.00", MaxPlus.E.ToString("F2", CultureInfo.InvariantCulture));
        Assert.Equal("3.50", new MaxPlus(3.5).ToString("F2", CultureInfo.InvariantCulture));
        Assert.Equal("ε", MaxPlus.Epsilon.ToString("F2", CultureInfo.InvariantCulture));
        Assert.Equal("⊤", MaxPlus.Top.ToString("E", CultureInfo.InvariantCulture));

        // Round trip
        MaxPlus[] maxSamples = [MaxPlus.Epsilon, -123.456789, 0.0, 42.125, MaxPlus.Top];
        foreach (var v in maxSamples)
        {
            Assert.Equal(v, MaxPlus.Parse(v.ToString()));
            Assert.Equal(v, MaxPlus.Parse(v.ToString("E", CultureInfo.InvariantCulture)));
        }

        MinPlus[] minSamples = [MinPlus.Epsilon, -123.456789, 0.0, 42.125, MinPlus.Top];
        foreach (var v in minSamples)
        {
            Assert.Equal(v, MinPlus.Parse(v.ToString()));
            Assert.Equal(v, MinPlus.Parse(v.ToString("E", CultureInfo.InvariantCulture)));
        }

#if !MAXPLUS_NETSTANDARD2_1
        // TryFormat on net8+
        Span<char> buf = stackalloc char[16];
        Assert.True(MaxPlus.E.TryFormat(buf, out var written, "E".AsSpan(), CultureInfo.InvariantCulture));
        Assert.Equal("0", buf[..written].ToString());
        Assert.False(new MaxPlus(12345.6789).TryFormat(buf[..2], out written, default, CultureInfo.InvariantCulture));
        Assert.Equal(0, written);
#endif

        // Invalid inputs
        Assert.False(MaxPlus.TryParse((string?)null, out _));
        Assert.False(MaxPlus.TryParse("", out _));
        Assert.False(MaxPlus.TryParse("   ", out _));
        Assert.False(MaxPlus.TryParse("NaN", out _));
        Assert.False(MaxPlus.TryParse("abc", out _));
        Assert.Throws<ArgumentNullException>(() => MaxPlus.Parse((string)null!));
        Assert.Throws<FormatException>(() => MaxPlus.Parse("NaN"));
        Assert.Throws<FormatException>(() => MinPlus.Parse("not-a-number"));
    }

#if !MAXPLUS_NETSTANDARD2_1
    private static T SemiringDot<T>(T a, T b, T c, T d) where T : ISemiring<T>
    {
        Assert.True(T.IsIdempotent);
        var zero = T.AdditiveIdentity;
        var one = T.MultiplicativeIdentity;
        return ((a * b) + (c * d) + zero) * one;
    }

    [Fact]
    public void ISemiring_GenericMath_WorksForMaxPlusAndMinPlus()
    {
        Assert.Equal(new MaxPlus(9), SemiringDot<MaxPlus>(2, 3, 4, 5));
        Assert.Equal(new MinPlus(5), SemiringDot<MinPlus>(2, 3, 4, 5));
    }
#endif
}
