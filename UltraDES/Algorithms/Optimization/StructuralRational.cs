#nullable enable
using System;
using System.Numerics;

namespace UltraDES.Optimization
{
    /// <summary>
    /// Exact arbitrary-precision rational number represented in lowest terms with a strictly positive denominator.
    /// The <c>default</c> value represents <c>0/1</c>.
    /// </summary>
    internal readonly struct StructuralRational : IEquatable<StructuralRational>, IComparable<StructuralRational>
    {
        private readonly BigInteger _num;
        private readonly BigInteger _den;

        public static readonly StructuralRational Zero = new StructuralRational(BigInteger.Zero, BigInteger.One, normalized: true);
        public static readonly StructuralRational One = new StructuralRational(BigInteger.One, BigInteger.One, normalized: true);
        public static readonly StructuralRational MinusOne = new StructuralRational(BigInteger.MinusOne, BigInteger.One, normalized: true);

        public BigInteger Numerator => _den.IsZero ? BigInteger.Zero : _num;
        public BigInteger Denominator => _den.IsZero ? BigInteger.One : _den;

        private StructuralRational(BigInteger num, BigInteger den, bool normalized)
        {
            _num = num;
            _den = den;
        }

        public StructuralRational(BigInteger numerator, BigInteger denominator)
        {
            if (denominator.IsZero)
                throw new DivideByZeroException("Rational denominator cannot be zero.");

            if (numerator.IsZero)
            {
                _num = BigInteger.Zero;
                _den = BigInteger.One;
                return;
            }

            if (denominator.Sign < 0)
            {
                numerator = BigInteger.Negate(numerator);
                denominator = BigInteger.Negate(denominator);
            }

            if (denominator.IsOne)
            {
                _num = numerator;
                _den = BigInteger.One;
                return;
            }

            var gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
            if (!gcd.IsOne)
            {
                numerator /= gcd;
                denominator /= gcd;
            }

            _num = numerator;
            _den = denominator;
        }

        public StructuralRational(BigInteger value)
        {
            _num = value;
            _den = BigInteger.One;
        }

        public StructuralRational(long value)
        {
            _num = new BigInteger(value);
            _den = BigInteger.One;
        }

        public static implicit operator StructuralRational(int value) => new StructuralRational(value);
        public static implicit operator StructuralRational(long value) => new StructuralRational(value);
        public static implicit operator StructuralRational(BigInteger value) => new StructuralRational(value);

        public bool IsZero => _den.IsZero || _num.IsZero;
        public bool IsOne => !_den.IsZero && _num.IsOne && _den.IsOne;
        public bool IsInteger => _den.IsZero || _den.IsOne;
        public int Sign => _den.IsZero ? 0 : _num.Sign;

        public StructuralRational Abs()
        {
            if (IsZero || _num.Sign >= 0) return this;
            return new StructuralRational(BigInteger.Negate(_num), _den, normalized: true);
        }

        /// <summary>Returns the greatest integer less than or equal to this rational.</summary>
        public BigInteger Floor()
        {
            if (IsZero) return BigInteger.Zero;
            if (_den.IsOne) return _num;

            var q = BigInteger.DivRem(_num, _den, out var r);
            if (r.Sign < 0) q -= BigInteger.One;
            return q;
        }

        /// <summary>Returns the least integer greater than or equal to this rational.</summary>
        public BigInteger Ceiling()
        {
            if (IsZero) return BigInteger.Zero;
            if (_den.IsOne) return _num;

            var q = BigInteger.DivRem(_num, _den, out var r);
            if (r.Sign > 0) q += BigInteger.One;
            return q;
        }

        /// <summary>Returns the fractional part <c>this - Floor(this)</c> in <c>[0, 1)</c>.</summary>
        public StructuralRational FractionalPart()
        {
            if (IsInteger) return Zero;
            var r = _num % _den;
            if (r.Sign < 0) r += _den;
            return new StructuralRational(r, _den, normalized: true);
        }

        /// <summary>Returns the larger magnitude bit length, counting zero as one bit.</summary>
        public int MaxBitLength()
        {
            if (IsZero) return 1;
            return Math.Max(BitLength(BigInteger.Abs(_num)), BitLength(_den));
        }

        // Both arguments to this helper are positive. Do not count a two's-complement sign byte.
        private static int BitLength(BigInteger value)
        {
#if NET8_0_OR_GREATER
            return checked((int)value.GetBitLength());
#else
            var bytes = value.ToByteArray(isUnsigned: true);
            var bits = (bytes.Length - 1) * 8;
            for (var high = bytes[bytes.Length - 1]; high != 0; high >>= 1) bits++;
            return bits;
#endif
        }

        public static StructuralRational operator -(StructuralRational a)
        {
            if (a.IsZero) return Zero;
            return new StructuralRational(BigInteger.Negate(a._num), a._den, normalized: true);
        }

        public static StructuralRational operator +(StructuralRational a, StructuralRational b)
        {
            if (a.IsZero) return b;
            if (b.IsZero) return a;
            if (a._den == b._den)
                return new StructuralRational(a._num + b._num, a._den);
            if (a._den.IsOne)
                return new StructuralRational(a._num * b._den + b._num, b._den);
            if (b._den.IsOne)
                return new StructuralRational(a._num + b._num * a._den, a._den);

            var g = BigInteger.GreatestCommonDivisor(a._den, b._den);
            var aDenDiv = a._den / g;
            var bDenDiv = b._den / g;
            var num = a._num * bDenDiv + b._num * aDenDiv;
            if (num.IsZero) return Zero;
            var den = aDenDiv * b._den;
            return new StructuralRational(num, den);
        }

        public static StructuralRational operator -(StructuralRational a, StructuralRational b)
        {
            if (b.IsZero) return a;
            if (a.IsZero) return -b;
            return a + (-b);
        }

        public static StructuralRational operator *(StructuralRational a, StructuralRational b)
        {
            if (a.IsZero || b.IsZero) return Zero;
            if (a.IsOne) return b;
            if (b.IsOne) return a;
            if (a._den.IsOne && b._den.IsOne)
                return new StructuralRational(a._num * b._num, BigInteger.One, normalized: true);

            // Cross-cancel before multiplying to keep intermediates smaller.
            var g1 = BigInteger.GreatestCommonDivisor(BigInteger.Abs(a._num), b._den);
            var g2 = BigInteger.GreatestCommonDivisor(BigInteger.Abs(b._num), a._den);
            var num = (a._num / g1) * (b._num / g2);
            var den = (a._den / g2) * (b._den / g1);
            return new StructuralRational(num, den, normalized: true);
        }

        public static StructuralRational operator /(StructuralRational a, StructuralRational b)
        {
            if (b.IsZero)
                throw new DivideByZeroException("Division by zero rational.");
            if (a.IsZero) return Zero;
            if (b.IsOne) return a;

            var bNum = b._num;
            var bDen = b._den;
            if (bNum.Sign < 0)
            {
                bNum = BigInteger.Negate(bNum);
                bDen = BigInteger.Negate(bDen);
            }
            var invB = new StructuralRational(bDen, bNum, normalized: true);
            return a * invB;
        }

        public int CompareTo(StructuralRational other)
        {
            int s1 = Sign;
            int s2 = other.Sign;
            if (s1 != s2) return s1.CompareTo(s2);
            if (s1 == 0) return 0;
            if (_den == other._den) return _num.CompareTo(other._num);
            return (_num * other._den).CompareTo(other._num * _den);
        }

        public bool Equals(StructuralRational other)
        {
            if (IsZero) return other.IsZero;
            if (other.IsZero) return false;
            return _num == other._num && _den == other._den;
        }

        public override bool Equals(object? obj) => obj is StructuralRational r && Equals(r);

        public override int GetHashCode()
        {
            if (IsZero) return 0;
            unchecked
            {
                return (_num.GetHashCode() * 397) ^ _den.GetHashCode();
            }
        }

        public static bool operator ==(StructuralRational a, StructuralRational b) => a.Equals(b);
        public static bool operator !=(StructuralRational a, StructuralRational b) => !a.Equals(b);
        public static bool operator <(StructuralRational a, StructuralRational b) => a.CompareTo(b) < 0;
        public static bool operator <=(StructuralRational a, StructuralRational b) => a.CompareTo(b) <= 0;
        public static bool operator >(StructuralRational a, StructuralRational b) => a.CompareTo(b) > 0;
        public static bool operator >=(StructuralRational a, StructuralRational b) => a.CompareTo(b) >= 0;

        public override string ToString()
        {
            if (IsZero) return "0";
            return _den.IsOne ? _num.ToString() : $"{_num}/{_den}";
        }
    }
}
