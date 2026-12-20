using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace UltraDES.MaxPlus;

/// <summary>
/// An immutable dense column vector over the (completed) max-plus semiring <c>ℝmax^n</c>.
/// </summary>
/// <remarks>
/// <para>
/// Entries are stored densely as <see cref="double"/> carrier values (with
/// <see cref="double.NegativeInfinity"/> representing <c>ε</c>, <c>0</c> representing <c>e</c>, and
/// <see cref="double.PositiveInfinity"/> representing <c>⊤</c>). NaN is never allowed and negative
/// zero is normalized to zero. Vectors of length <c>0</c> are supported.
/// </para>
/// <para>
/// C# 12 collection expressions are supported via <see cref="Create(ReadOnlySpan{MaxPlus})"/>,
/// allowing concise initialization such as <c>MaxPlusVector x0 = [0, 3, MaxPlus.Epsilon];</c>.
/// </para>
/// <para>
/// Equality (<see cref="Equals(MaxPlusVector?)"/>, <c>==</c>) is exact value equality; use
/// <see cref="ApproximatelyEquals(MaxPlusVector?, double)"/> for computed vectors and
/// <see cref="LessThanOrEqual(MaxPlusVector, double)"/> for the componentwise natural dioid order.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Section 3.2; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton
/// University Press, Chapter 1; Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
/// Springer, Chapter 1.
/// </para>
/// </remarks>
[CollectionBuilder(typeof(MaxPlusVector), nameof(Create))]
public sealed class MaxPlusVector : IEquatable<MaxPlusVector>, IReadOnlyList<MaxPlus>, IFormattable
{
    /// <summary>
    /// Backing dense array of carrier values (<c>−∞</c> = <c>ε</c>, <c>+∞</c> = <c>⊤</c>).
    /// Never mutated after construction.
    /// </summary>
    internal readonly double[] _data;

    /// <summary>Gets a read-only span view of the underlying carrier values.</summary>
    internal ReadOnlySpan<double> DataSpan => _data;

    /// <summary>
    /// Internal constructor taking ownership of an already-validated array or cloning and validating it.
    /// </summary>
    /// <param name="data">The carrier array.</param>
    /// <param name="takeOwnership">
    /// If <see langword="true"/>, adopts <paramref name="data"/> without copying (caller guarantees no
    /// NaN and no negative zero, and will not mutate it further); otherwise copies and validates it.
    /// </param>
    internal MaxPlusVector(double[] data, bool takeOwnership)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (takeOwnership)
        {
            _data = data;
        }
        else
        {
            _data = new double[data.Length];
            for (var i = 0; i < data.Length; i++)
            {
                var v = data[i];
                if (double.IsNaN(v))
                    throw new ArgumentOutOfRangeException(nameof(data), v, $"Entry at index {i} is NaN.");
                _data[i] = v == 0.0 ? 0.0 : v;
            }
        }
    }

    /// <summary>
    /// Creates a max-plus vector of the specified length initialized to <see cref="MaxPlus.Epsilon"/> (<c>ε</c>).
    /// </summary>
    /// <param name="length">The number of entries (must be non-negative).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MaxPlusVector(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "Vector length must be non-negative.");
        _data = length == 0 ? Array.Empty<double>() : CreateFilled(length, double.NegativeInfinity);
    }

    /// <summary>Creates a max-plus vector from an array of <see cref="MaxPlus"/> scalars.</summary>
    /// <param name="values">The entries in index order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    /// <remarks>
    /// Provided alongside <see cref="MaxPlusVector(IEnumerable{MaxPlus})"/> and
    /// <see cref="MaxPlusVector(ReadOnlySpan{MaxPlus})"/> so passing a <c>MaxPlus[]</c> array resolves
    /// unambiguously. See Heidergott, Olsder and van der Woude (2006), Chapter 1.
    /// </remarks>
    public MaxPlusVector(MaxPlus[] values)
    {
        if (values is null) throw new ArgumentNullException(nameof(values));
        if (values.Length == 0)
        {
            _data = Array.Empty<double>();
            return;
        }
        _data = new double[values.Length];
        for (var i = 0; i < values.Length; i++) _data[i] = values[i].Value;
    }

    /// <summary>Creates a max-plus vector from a sequence of <see cref="MaxPlus"/> scalars.</summary>
    /// <param name="values">The entries in index order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MaxPlusVector(IEnumerable<MaxPlus> values)
    {
        if (values is null) throw new ArgumentNullException(nameof(values));
        if (values is MaxPlusVector existing)
        {
            _data = existing._data.Length == 0 ? Array.Empty<double>() : (double[])existing._data.Clone();
            return;
        }
        if (values is ICollection<MaxPlus> collection)
        {
            _data = collection.Count == 0 ? Array.Empty<double>() : new double[collection.Count];
            var i = 0;
            foreach (var v in collection) _data[i++] = v.Value;
        }
        else
        {
            var list = new List<double>();
            foreach (var v in values) list.Add(v.Value);
            _data = list.ToArray();
        }
    }

    /// <summary>Creates a max-plus vector from a sequence of carrier <see cref="double"/> values.</summary>
    /// <param name="values">
    /// The carrier values (<see cref="double.NegativeInfinity"/> for <c>ε</c>, <c>0</c> for <c>e</c>,
    /// <see cref="double.PositiveInfinity"/> for <c>⊤</c>). Negative zero is normalized to zero.
    /// </param>
    /// <returns>The vector with the given entries.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Any element is NaN.</exception>
    /// <remarks>
    /// <para>
    /// This is a factory method rather than a constructor on purpose: a constructor taking
    /// <c>IEnumerable&lt;double&gt;</c> makes <c>new MaxPlusVector([7, 4])</c> ambiguous under the C# 12
    /// overload rules for collection expressions (it competes with the
    /// <see cref="MaxPlusVector(ReadOnlySpan{MaxPlus})"/> constructor). Collection expressions with
    /// numeric literals bind to the <see cref="MaxPlus"/> constructors through the implicit conversion
    /// <c>double → MaxPlus</c>.
    /// </para>
    /// <para>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</para>
    /// </remarks>
    public static MaxPlusVector FromValues(IEnumerable<double> values)
    {
        if (values is null) throw new ArgumentNullException(nameof(values));
        return new MaxPlusVector(CarrierFrom(values), takeOwnership: true);
    }

    /// <summary>Creates a max-plus vector from a span of carrier <see cref="double"/> values.</summary>
    /// <param name="values">
    /// The carrier values (<see cref="double.NegativeInfinity"/> for <c>ε</c>, <c>0</c> for <c>e</c>,
    /// <see cref="double.PositiveInfinity"/> for <c>⊤</c>). Negative zero is normalized to zero.
    /// </param>
    /// <returns>The vector with the given entries.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Any element is NaN.</exception>
    /// <remarks>See <see cref="FromValues(IEnumerable{double})"/>; Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public static MaxPlusVector FromValues(ReadOnlySpan<double> values)
    {
        var data = new double[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i];
            if (double.IsNaN(v))
                throw new ArgumentOutOfRangeException(nameof(values), v, $"Entry at index {i} is NaN.");
            data[i] = v == 0.0 ? 0.0 : v;
        }
        return new MaxPlusVector(data, takeOwnership: true);
    }

    /// <summary>Creates a max-plus vector from an array of carrier <see cref="double"/> values.</summary>
    /// <param name="values">
    /// The carrier values (<see cref="double.NegativeInfinity"/> for <c>ε</c>, <c>0</c> for <c>e</c>,
    /// <see cref="double.PositiveInfinity"/> for <c>⊤</c>). Negative zero is normalized to zero. The
    /// array is copied.
    /// </param>
    /// <returns>The vector with the given entries.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Any element is NaN.</exception>
    /// <remarks>
    /// Exists so that <c>MaxPlusVector.FromValues(1, 2)</c> and arrays bind without ambiguity between the
    /// span and sequence overloads. See <see cref="FromValues(IEnumerable{double})"/>; Heidergott, Olsder
    /// and van der Woude (2006), Chapter 1.
    /// </remarks>
    public static MaxPlusVector FromValues(params double[] values)
    {
        if (values is null) throw new ArgumentNullException(nameof(values));
        return FromValues(new ReadOnlySpan<double>(values));
    }

    private static double[] CarrierFrom(IEnumerable<double> values)
    {
        var list = values is ICollection<double> c ? new List<double>(c.Count) : new List<double>();
        var idx = 0;
        foreach (var v in values)
        {
            if (double.IsNaN(v))
                throw new ArgumentOutOfRangeException(nameof(values), v, $"Entry at index {idx} is NaN.");
            list.Add(v == 0.0 ? 0.0 : v);
            idx++;
        }
        return list.ToArray();
    }

    /// <summary>Creates a max-plus vector from a read-only span of <see cref="MaxPlus"/> scalars.</summary>
    /// <param name="values">The entries in index order.</param>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MaxPlusVector(ReadOnlySpan<MaxPlus> values)
    {
        if (values.IsEmpty)
        {
            _data = Array.Empty<double>();
            return;
        }
        _data = new double[values.Length];
        for (var i = 0; i < values.Length; i++) _data[i] = values[i].Value;
    }

    private static double[] CreateFilled(int length, double fill)
    {
        if (length == 0) return Array.Empty<double>();
        var data = new double[length];
        if (fill != 0.0) Array.Fill(data, fill);
        return data;
    }

    /// <summary>
    /// Creates a max-plus vector from a read-only span of scalars. Used by the C# 12 collection
    /// expression builder (<c>MaxPlusVector v = [0, 3, MaxPlus.Epsilon];</c>).
    /// </summary>
    /// <param name="values">The entries in index order.</param>
    /// <returns>A new <see cref="MaxPlusVector"/> containing <paramref name="values"/>.</returns>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public static MaxPlusVector Create(ReadOnlySpan<MaxPlus> values) => new(values);

    /// <summary>Creates a vector of the specified length whose entries are all the unit element <c>e = 0</c>.</summary>
    /// <param name="length">The number of entries (must be non-negative).</param>
    /// <returns>The unit vector <c>[e, ..., e]ᵀ</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlusVector Unit(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "Vector length must be non-negative.");
        return new MaxPlusVector(CreateFilled(length, 0.0), takeOwnership: true);
    }

    /// <summary>Creates a vector of the specified length whose entries are all the zero element <c>ε = −∞</c>.</summary>
    /// <param name="length">The number of entries (must be non-negative).</param>
    /// <returns>The zero vector <c>[ε, ..., ε]ᵀ</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlusVector Epsilon(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "Vector length must be non-negative.");
        return new MaxPlusVector(CreateFilled(length, double.NegativeInfinity), takeOwnership: true);
    }

    /// <summary>Creates a vector of the specified length whose entries are all the top element <c>⊤ = +∞</c>.</summary>
    /// <param name="length">The number of entries (must be non-negative).</param>
    /// <returns>The top vector <c>[⊤, ..., ⊤]ᵀ</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.4.</remarks>
    public static MaxPlusVector Top(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "Vector length must be non-negative.");
        return new MaxPlusVector(CreateFilled(length, double.PositiveInfinity), takeOwnership: true);
    }

    /// <summary>
    /// Creates the standard max-plus basis vector <c>e_index</c> with <c>e = 0</c> at <paramref name="index"/>
    /// and <c>ε = −∞</c> everywhere else.
    /// </summary>
    /// <param name="length">The vector length (must be positive).</param>
    /// <param name="index">The zero-based index of the unit entry.</param>
    /// <returns>The basis vector with <c>v[index] = e</c> and <c>v[j] = ε</c> for <c>j ≠ index</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="length"/> is negative, or <paramref name="index"/> is outside <c>[0, length - 1]</c>.
    /// </exception>
    /// <remarks>See Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Section 1.2.</remarks>
    public static MaxPlusVector Basis(int length, int index)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "Vector length must be non-negative.");
        if ((uint)index >= (uint)length)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"Index must be in [0, {length - 1}].");
        var data = CreateFilled(length, double.NegativeInfinity);
        data[index] = 0.0;
        return new MaxPlusVector(data, takeOwnership: true);
    }

    /// <summary>Gets the number of entries in this vector.</summary>
    /// <value>A non-negative integer.</value>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public int Length => _data.Length;

    /// <summary>Gets the number of entries in this vector (same as <see cref="Length"/>).</summary>
    /// <value>A non-negative integer.</value>
    /// <remarks>Implements <see cref="IReadOnlyCollection{T}.Count"/>.</remarks>
    public int Count => _data.Length;

    /// <summary>Gets the scalar entry at the given zero-based index.</summary>
    /// <param name="index">The zero-based index.</param>
    /// <value>The <see cref="MaxPlus"/> scalar at <paramref name="index"/>.</value>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside <c>[0, Length - 1]</c>.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MaxPlus this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_data.Length)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"Index must be in [0, {_data.Length - 1}].");
            return new MaxPlus(_data[index]);
        }
    }

    /// <summary>Componentwise max-plus addition <c>(u ⊕ v)_i = max(u_i, v_i)</c>.</summary>
    /// <param name="left">The left vector.</param>
    /// <param name="right">The right vector (must have the same length).</param>
    /// <returns>The componentwise maximum vector.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException">The two vectors have different lengths.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlusVector operator +(MaxPlusVector left, MaxPlusVector right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left._data.Length != right._data.Length)
            throw new ArgumentException($"Vector lengths must match ({left.Length} vs {right.Length}).", nameof(right));
        var n = left._data.Length;
        if (n == 0) return new MaxPlusVector(Array.Empty<double>(), takeOwnership: true);
        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var a = left._data[i];
            var b = right._data[i];
            result[i] = a >= b ? a : b;
        }
        return new MaxPlusVector(result, takeOwnership: true);
    }

    /// <summary>Left scalar multiplication <c>(c ⊗ v)_i = c ⊗ v_i</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.</summary>
    /// <param name="scalar">The scalar factor.</param>
    /// <param name="vector">The max-plus vector to scale.</param>
    /// <returns>The scaled vector.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="vector"/> is null.</exception>
    /// <remarks>
    /// Enforces the complete-dioid convention <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.4.
    /// </remarks>
    public static MaxPlusVector operator *(MaxPlus scalar, MaxPlusVector vector)
    {
        if (vector is null) throw new ArgumentNullException(nameof(vector));
        var n = vector._data.Length;
        if (n == 0) return new MaxPlusVector(Array.Empty<double>(), takeOwnership: true);
        if (scalar.IsEpsilon) return Epsilon(n);
        var c = scalar.Value;
        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var v = MaxPlus.Otimes(c, vector._data[i]);
            result[i] = v == 0.0 ? 0.0 : v;
        }
        return new MaxPlusVector(result, takeOwnership: true);
    }

    /// <summary>Right scalar multiplication <c>(v ⊗ c)_i = v_i ⊗ c</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.</summary>
    /// <param name="vector">The max-plus vector to scale.</param>
    /// <param name="scalar">The scalar factor.</param>
    /// <returns>The scaled vector.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="vector"/> is null.</exception>
    /// <remarks>
    /// Because scalar max-plus multiplication is commutative, <c>v ⊗ c = c ⊗ v</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.4.
    /// </remarks>
    public static MaxPlusVector operator *(MaxPlusVector vector, MaxPlus scalar) => scalar * vector;

    /// <summary>
    /// Max-plus inner product <c>uᵀ ⊗ v = ⊕_i (u_i ⊗ v_i) = max_i (u_i + v_i)</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.
    /// </summary>
    /// <param name="left">The left vector.</param>
    /// <param name="right">The right vector (must have the same length).</param>
    /// <returns>
    /// The scalar inner product, or <see cref="MaxPlus.Epsilon"/> when both vectors have length zero.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException">The two vectors have different lengths.</exception>
    /// <remarks>
    /// Enforces <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2,
    /// and Heidergott, Olsder and van der Woude (2006), Section 1.2.
    /// </remarks>
    public static MaxPlus operator *(MaxPlusVector left, MaxPlusVector right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left._data.Length != right._data.Length)
            throw new ArgumentException($"Vector lengths must match ({left.Length} vs {right.Length}).", nameof(right));
        var acc = double.NegativeInfinity;
        for (var i = 0; i < left._data.Length; i++)
        {
            var a = left._data[i];
            if (double.IsNegativeInfinity(a)) continue;
            var b = right._data[i];
            if (double.IsNegativeInfinity(b)) continue;
            var prod = a + b;
            if (prod > acc) acc = prod;
        }
        return new MaxPlus(acc);
    }

    /// <summary>Returns a new vector identical to this one except at <paramref name="index"/>.</summary>
    /// <param name="index">The zero-based index to update.</param>
    /// <param name="value">The replacement scalar.</param>
    /// <returns>A new <see cref="MaxPlusVector"/> with <c>result[index] == value</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside <c>[0, Length - 1]</c>.</exception>
    /// <remarks>Non-destructive functional update preserving immutability.</remarks>
    public MaxPlusVector With(int index, MaxPlus value)
    {
        if ((uint)index >= (uint)_data.Length)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"Index must be in [0, {_data.Length - 1}].");
        var copy = (double[])_data.Clone();
        copy[index] = value.Value;
        return new MaxPlusVector(copy, takeOwnership: true);
    }

    /// <summary>Returns the greatest entry of the vector (<c>⊕_i v_i</c>).</summary>
    /// <returns>The maximum scalar among the entries.</returns>
    /// <exception cref="InvalidOperationException">The vector is empty (<see cref="Length"/> is zero).</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MaxPlus Max()
    {
        if (_data.Length == 0) throw new InvalidOperationException("Cannot compute the maximum of an empty vector.");
        var best = _data[0];
        for (var i = 1; i < _data.Length; i++)
        {
            if (_data[i] > best) best = _data[i];
        }
        return new MaxPlus(best);
    }

    /// <summary>Returns the least entry of the vector (<c>min_i v_i</c>).</summary>
    /// <returns>The minimum scalar among the entries.</returns>
    /// <exception cref="InvalidOperationException">The vector is empty (<see cref="Length"/> is zero).</exception>
    /// <remarks>See Butkovič (2010), Chapter 1.</remarks>
    public MaxPlus Min()
    {
        if (_data.Length == 0) throw new InvalidOperationException("Cannot compute the minimum of an empty vector.");
        var best = _data[0];
        for (var i = 1; i < _data.Length; i++)
        {
            if (_data[i] < best) best = _data[i];
        }
        return new MaxPlus(best);
    }

    /// <summary>Determines whether this vector equals <paramref name="other"/> up to the given tolerance.</summary>
    /// <param name="other">The vector to compare with.</param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance; absolute for magnitudes up to one and relative beyond
    /// (see <see cref="MaxPlusTolerance"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> when <paramref name="other"/> is non-null, has the same length, and every
    /// entry pair is close under <paramref name="tolerance"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <remarks>See <see cref="MaxPlusTolerance"/>.</remarks>
    public bool ApproximatelyEquals(MaxPlusVector? other, double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (other is null || _data.Length != other._data.Length) return false;
        for (var i = 0; i < _data.Length; i++)
        {
            if (!MaxPlusTolerance.AreCloseUnchecked(_data[i], other._data[i], tolerance)) return false;
        }
        return true;
    }

    /// <summary>
    /// Determines whether this vector is componentwise less than or equal to <paramref name="other"/>
    /// in the natural dioid order (<c>this ⊕ other = other</c>), up to an optional tolerance.
    /// </summary>
    /// <param name="other">The upper-bound vector (must have the same length).</param>
    /// <param name="tolerance">A finite, non-negative tolerance (default <c>0</c>, exact comparison).</param>
    /// <returns>
    /// <see langword="true"/> when every entry satisfies <c>this[i] &lt;= other[i]</c> (or is close within
    /// <paramref name="tolerance"/>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <exception cref="ArgumentException">The two vectors have different lengths.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public bool LessThanOrEqual(MaxPlusVector other, double tolerance = 0.0)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        MaxPlusTolerance.Validate(tolerance);
        if (_data.Length != other._data.Length)
            throw new ArgumentException($"Vector lengths must match ({Length} vs {other.Length}).", nameof(other));
        for (var i = 0; i < _data.Length; i++)
        {
            if (!MaxPlusTolerance.LessOrCloseUnchecked(_data[i], other._data[i], tolerance)) return false;
        }
        return true;
    }

    /// <summary>Parses a max-plus vector from text such as <c>"[0 3 ε]"</c> or <c>"[0, 3, eps]"</c>.</summary>
    /// <param name="text">
    /// The text: entries separated by white space or commas, enclosing square brackets optional;
    /// <c>"[]"</c> parses to the empty vector of length zero.
    /// </param>
    /// <param name="provider">The format provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed vector.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="text"/> is not a valid max-plus vector.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public static MaxPlusVector Parse(string text, IFormatProvider? provider = null)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        if (!TryParse(text, provider, out var result))
            throw new FormatException($"'{text}' is not a valid max-plus vector.");
        return result;
    }

    /// <summary>Tries to parse a max-plus vector using the invariant culture.</summary>
    /// <param name="text">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed vector, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out MaxPlusVector? result)
        => TryParse(text, null, out result);

    /// <summary>Tries to parse a max-plus vector.</summary>
    /// <param name="text">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The format provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed vector, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? text, IFormatProvider? provider, [NotNullWhen(true)] out MaxPlusVector? result)
    {
        if (MaxPlusFormat.TryParseVector(text, provider, out var values))
        {
            result = new MaxPlusVector(values, takeOwnership: true);
            return true;
        }
        result = null;
        return false;
    }

    /// <summary>Determines exact value equality with another vector.</summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> when both vectors have the same length and identical entries.</returns>
    /// <remarks>Use <see cref="ApproximatelyEquals(MaxPlusVector?, double)"/> for floating-point tolerances.</remarks>
    public bool Equals(MaxPlusVector? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || _data.Length != other._data.Length) return false;
        for (var i = 0; i < _data.Length; i++)
        {
            if (_data[i] != other._data[i]) return false;
        }
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MaxPlusVector other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(_data.Length);
        for (var i = 0; i < _data.Length; i++) hc.Add(_data[i]);
        return hc.ToHashCode();
    }

    /// <summary>Determines exact value equality of two vectors.</summary>
    /// <param name="left">The left vector.</param>
    /// <param name="right">The right vector.</param>
    /// <returns><see langword="true"/> when both are null or have equal entries.</returns>
    /// <remarks>See <see cref="Equals(MaxPlusVector?)"/>.</remarks>
    public static bool operator ==(MaxPlusVector? left, MaxPlusVector? right)
        => ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    /// <summary>Determines exact value inequality of two vectors.</summary>
    /// <param name="left">The left vector.</param>
    /// <param name="right">The right vector.</param>
    /// <returns><see langword="true"/> when the vectors differ.</returns>
    /// <remarks>See <see cref="Equals(MaxPlusVector?)"/>.</remarks>
    public static bool operator !=(MaxPlusVector? left, MaxPlusVector? right) => !(left == right);

    /// <summary>Returns an enumerator over the scalar entries of this vector.</summary>
    /// <returns>An enumerator of <see cref="MaxPlus"/>.</returns>
    /// <remarks>Implements <see cref="IEnumerable{T}.GetEnumerator"/>.</remarks>
    public IEnumerator<MaxPlus> GetEnumerator()
    {
        for (var i = 0; i < _data.Length; i++) yield return new MaxPlus(_data[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Formats the vector as <c>"[v0 v1 ...]"</c> with symbolic special elements.</summary>
    /// <returns>A round-trippable text representation accepted by <see cref="Parse(string, IFormatProvider?)"/>.</returns>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public override string ToString() => ToString(null, null);

    /// <summary>Formats the vector as <c>"[v0 v1 ...]"</c> using the supplied scalar format and provider.</summary>
    /// <param name="format">The scalar format string (see <see cref="MaxPlus.ToString(string?, IFormatProvider?)"/>).</param>
    /// <param name="formatProvider">The format provider; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The formatted vector.</returns>
    /// <exception cref="FormatException"><paramref name="format"/> is not a valid numeric format.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        if (_data.Length == 0) return "[]";
        var sb = new StringBuilder();
        sb.Append('[');
        for (var i = 0; i < _data.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(MaxPlusFormat.FormatScalar(_data[i], double.NegativeInfinity, format, formatProvider));
        }
        sb.Append(']');
        return sb.ToString();
    }
}
