using System;

namespace UltraDES.MaxPlus;

/// <summary>
/// Floating-point tolerance conventions used by the approximate comparisons of the
/// UltraDES max-plus library (<see cref="MaxPlus.ApproximatelyEquals(MaxPlus, double)"/>,
/// <see cref="MaxPlusVector.ApproximatelyEquals(MaxPlusVector, double)"/>,
/// <see cref="MaxPlusMatrix.ApproximatelyEquals(MaxPlusMatrix, double)"/> and related members).
/// </summary>
/// <remarks>
/// <para>
/// Scalars are carried as <see cref="double"/> values (with <see cref="double.NegativeInfinity"/>
/// and <see cref="double.PositiveInfinity"/> encoding the special elements), so exact equality
/// (<see cref="MaxPlus.Equals(MaxPlus)"/>) is available but quantities obtained through divisions
/// (cycle means, eigenvalues) should be compared approximately.
/// </para>
/// <para>
/// Two finite numbers <c>a</c> and <c>b</c> are considered close under tolerance <c>tol</c> when
/// <c>|a - b| &lt;= tol * max(1, |a|, |b|)</c>, i.e. the tolerance is absolute for magnitudes up to one
/// and relative beyond. Infinite values are close only to the identical infinity, and NaN is never
/// close to anything.
/// </para>
/// <para>
/// See Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton University
/// Press, Chapter 1, and Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
/// Springer, Chapter 1, for the underlying algebra.
/// </para>
/// </remarks>
public static class MaxPlusTolerance
{
    /// <summary>
    /// The default tolerance (<c>1e-9</c>) used by every approximate comparison of the library
    /// when no tolerance is supplied.
    /// </summary>
    /// <remarks>
    /// The tolerance is absolute for magnitudes up to one and relative for larger magnitudes;
    /// see the remarks of <see cref="MaxPlusTolerance"/>. Following the numerical practice of
    /// Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998), "Numerical computation of
    /// spectral elements in max-plus algebra", IFAC SSC.
    /// </remarks>
    public const double Default = 1e-9;

    /// <summary>
    /// Validates a tolerance argument: it must be finite and non-negative.
    /// </summary>
    /// <param name="tolerance">The tolerance to validate.</param>
    /// <param name="paramName">The parameter name reported in the exception.</param>
    /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative, NaN or infinite.</exception>
    internal static void Validate(double tolerance, string paramName = "tolerance")
    {
        if (double.IsNaN(tolerance) || double.IsInfinity(tolerance) || tolerance < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, tolerance,
                "The tolerance must be a finite, non-negative number.");
        }
    }

    /// <summary>
    /// Determines whether two carrier values are equal up to the given tolerance.
    /// </summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <param name="tolerance">A finite, non-negative tolerance.</param>
    /// <returns>
    /// <see langword="true"/> when both values are the identical infinity, or both are finite and
    /// <c>|a - b| &lt;= tolerance * max(1, |a|, |b|)</c>; <see langword="false"/> when either value is NaN,
    /// when the infinities differ, or when one is finite and the other infinite.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The tolerance is negative, NaN or infinite.</exception>
    internal static bool AreClose(double a, double b, double tolerance)
    {
        Validate(tolerance);
        return AreCloseUnchecked(a, b, tolerance);
    }

    /// <summary>
    /// Same as <see cref="AreClose(double, double, double)"/> without validating the tolerance.
    /// </summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <param name="tolerance">A tolerance already validated by the caller.</param>
    /// <returns>Whether the two values are close.</returns>
    internal static bool AreCloseUnchecked(double a, double b, double tolerance)
    {
        if (double.IsNaN(a) || double.IsNaN(b)) return false;
        if (a == b) return true; // also covers identical infinities
        if (double.IsInfinity(a) || double.IsInfinity(b)) return false;
        var scale = Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
        return Math.Abs(a - b) <= tolerance * scale;
    }

    /// <summary>
    /// Determines whether <paramref name="a"/> is less than or equal to <paramref name="b"/>
    /// up to the given tolerance (i.e. <c>a &lt;= b</c> or <c>a</c> is close to <c>b</c>).
    /// </summary>
    /// <param name="a">The left value.</param>
    /// <param name="b">The right value.</param>
    /// <param name="tolerance">A tolerance already validated by the caller.</param>
    /// <returns>Whether <c>a &lt;= b</c> holds up to the tolerance; always false when a value is NaN.</returns>
    internal static bool LessOrCloseUnchecked(double a, double b, double tolerance)
        => a <= b || AreCloseUnchecked(a, b, tolerance);
}
