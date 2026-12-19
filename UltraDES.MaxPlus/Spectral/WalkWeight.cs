using System;

namespace UltraDES.MaxPlus;

public static partial class Spectral
{
    // Keep the low part through path comparisons and subtraction. Rounding a path
    // to a single double before closing a circuit can turn (1e16 + 1) - 1e16 into 0.
    private readonly struct WalkWeight
    {
        internal static readonly WalkWeight Missing = new(double.NegativeInfinity);
        internal readonly double Value;
        private readonly double _low;

        internal WalkWeight(double value, double low = 0)
        {
            Value = value;
            _low = low;
        }

        internal bool GreaterThan(WalkWeight other) =>
            Value > other.Value || (Value == other.Value && _low > other._low);

        // Knuth's TwoSum recovers the rounding error without assuming which
        // operand is larger. Renormalize after including the two low parts.
        private static WalkWeight TwoSum(double a, double b)
        {
            var sum = a + b;
            if (double.IsInfinity(sum))
                throw new InvalidOperationException("A finite spectral walk weight overflowed.");
            var part = sum - a;
            return new WalkWeight(sum, (a - (sum - part)) + (b - part));
        }

        internal WalkWeight Add(double weight)
        {
            var sum = TwoSum(Value, weight);
            return _low == 0 ? sum : TwoSum(sum.Value, sum._low + _low);
        }

        internal WalkWeight Add(WalkWeight other)
        {
            var sum = TwoSum(Value, other.Value);
            return TwoSum(sum.Value, sum._low + (_low + other._low));
        }

        internal double Difference(WalkWeight other) => Add(new WalkWeight(-other.Value, -other._low)).Value;
    }
}
