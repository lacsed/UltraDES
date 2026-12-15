#if NET8_0_OR_GREATER
using System;
using System.Numerics;
using System.Text;

namespace UltraDES.MaxPlus;

/// <summary>
/// An immutable dense matrix over an arbitrary semiring <typeparamref name="T"/> expressed with
/// .NET generic math, generalizing <see cref="MaxPlusMatrix"/> and <see cref="MinPlusMatrix"/>.
/// </summary>
/// <typeparam name="T">
/// The scalar semiring type, implementing <see cref="ISemiring{T}"/> (so <c>⊕</c> is <c>operator +</c>
/// with identity <c>T.AdditiveIdentity</c> and <c>⊗</c> is <c>operator *</c> with identity
/// <c>T.MultiplicativeIdentity</c>).
/// </typeparam>
/// <remarks>
/// <para>
/// Entries are stored densely in row-major order. The matrix sum is entrywise <c>⊕</c> and the
/// matrix product is <c>(A ⊗ B)[i, j] = ⊕_k (A[i, k] ⊗ B[k, j])</c>, computed generically through the
/// scalar operators. Zero-sized dimensions are supported.
/// </para>
/// <para>
/// This type exists only on .NET 8 or later because it relies on static abstract interface members.
/// For <c>T = MaxPlus</c> it agrees with <see cref="MaxPlusMatrix"/> and for <c>T = MinPlus</c> with
/// <see cref="MinPlusMatrix"/>; the helpers on <see cref="SemiringMatrix"/> convert between the
/// specialized and generic representations.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Sections 3.2 and 4.2 (dioids and matrices over semirings); Butkovič (2010), <i>Max-linear Systems:
/// Theory and Algorithms</i>, Springer, Section 1.1; Heidergott, Olsder and van der Woude (2006),
/// <i>Max Plus at Work</i>, Princeton University Press, Chapter 1.
/// </para>
/// </remarks>
public sealed class SemiringMatrix<T> : IEquatable<SemiringMatrix<T>>
    where T : ISemiring<T>
{
    /// <summary>Row-major backing array of length <c>Rows * Columns</c>; never mutated after construction.</summary>
    private readonly T[] _data;

    /// <summary>Creates a semiring matrix from a rectangular 2D array of scalars.</summary>
    /// <param name="entries">The 2D array indexed as <c>[row, col]</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public SemiringMatrix(T[,] entries)
    {
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        var rows = entries.GetLength(0);
        var cols = entries.GetLength(1);
        var total = checked(rows * cols);
        Rows = rows;
        Columns = cols;
        if (total == 0)
        {
            _data = Array.Empty<T>();
            return;
        }
        _data = new T[total];
        for (var r = 0; r < rows; r++)
        {
            var offset = r * cols;
            for (var c = 0; c < cols; c++) _data[offset + c] = entries[r, c];
        }
    }

    private SemiringMatrix(int rows, int cols, T[] data)
    {
        Rows = rows;
        Columns = cols;
        _data = data;
    }

    /// <summary>Creates the <paramref name="rows"/>-by-<paramref name="cols"/> zero matrix (all <c>ε</c>).</summary>
    /// <param name="rows">The number of rows (must be non-negative).</param>
    /// <param name="cols">The number of columns (must be non-negative).</param>
    /// <returns>The matrix whose every entry is <c>T.AdditiveIdentity</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> or <paramref name="cols"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static SemiringMatrix<T> Zero(int rows, int cols)
    {
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), rows, "Row count must be non-negative.");
        if (cols < 0) throw new ArgumentOutOfRangeException(nameof(cols), cols, "Column count must be non-negative.");
        var total = checked(rows * cols);
        if (total == 0) return new SemiringMatrix<T>(rows, cols, Array.Empty<T>());
        var data = new T[total];
        Array.Fill(data, T.AdditiveIdentity);
        return new SemiringMatrix<T>(rows, cols, data);
    }

    /// <summary>Creates the <paramref name="size"/>-by-<paramref name="size"/> identity matrix <c>E</c>.</summary>
    /// <param name="size">The order of the square matrix (must be non-negative).</param>
    /// <returns>The matrix with <c>T.MultiplicativeIdentity</c> on the diagonal and <c>T.AdditiveIdentity</c> elsewhere.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static SemiringMatrix<T> Identity(int size)
    {
        if (size < 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Matrix size must be non-negative.");
        var total = checked(size * size);
        if (total == 0) return new SemiringMatrix<T>(0, 0, Array.Empty<T>());
        var data = new T[total];
        Array.Fill(data, T.AdditiveIdentity);
        for (var i = 0; i < size; i++) data[i * size + i] = T.MultiplicativeIdentity;
        return new SemiringMatrix<T>(size, size, data);
    }

    /// <summary>Gets the number of rows in this matrix.</summary>
    /// <value>A non-negative integer.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public int Rows { get; }

    /// <summary>Gets the number of columns in this matrix.</summary>
    /// <value>A non-negative integer.</value>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public int Columns { get; }

    /// <summary>Gets a value indicating whether this matrix is square (<c>Rows == Columns</c>).</summary>
    /// <value><see langword="true"/> when <see cref="Rows"/> equals <see cref="Columns"/>.</value>
    /// <remarks>Square matrices admit powers (<see cref="Power(int)"/>).</remarks>
    public bool IsSquare => Rows == Columns;

    /// <summary>Gets the scalar entry at row <paramref name="row"/> and column <paramref name="col"/>.</summary>
    /// <param name="row">The zero-based row index.</param>
    /// <param name="col">The zero-based column index.</param>
    /// <value>The entry <c>A[row, col]</c>.</value>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="row"/> is outside <c>[0, Rows - 1]</c> or <paramref name="col"/> is outside <c>[0, Columns - 1]</c>.
    /// </exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public T this[int row, int col]
    {
        get
        {
            if ((uint)row >= (uint)Rows)
                throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be in [0, {Rows - 1}].");
            if ((uint)col >= (uint)Columns)
                throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be in [0, {Columns - 1}].");
            return _data[row * Columns + col];
        }
    }

    /// <summary>Entrywise semiring addition <c>(A ⊕ B)[i, j] = A[i, j] ⊕ B[i, j]</c>.</summary>
    /// <param name="left">The left matrix.</param>
    /// <param name="right">The right matrix (must have the same dimensions).</param>
    /// <returns>The entrywise sum matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException">The two matrices have different dimensions.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2.</remarks>
    public static SemiringMatrix<T> operator +(SemiringMatrix<T> left, SemiringMatrix<T> right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left.Rows != right.Rows || left.Columns != right.Columns)
            throw new ArgumentException($"Matrix dimensions must match ({left.Rows}x{left.Columns} vs {right.Rows}x{right.Columns}).", nameof(right));
        var n = left._data.Length;
        if (n == 0) return new SemiringMatrix<T>(left.Rows, left.Columns, Array.Empty<T>());
        var result = new T[n];
        for (var i = 0; i < n; i++) result[i] = left._data[i] + right._data[i];
        return new SemiringMatrix<T>(left.Rows, left.Columns, result);
    }

    /// <summary>Semiring matrix multiplication <c>(A ⊗ B)[i, j] = ⊕_k (A[i, k] ⊗ B[k, j])</c>.</summary>
    /// <param name="left">The left <c>m × p</c> matrix.</param>
    /// <param name="right">The right <c>p × n</c> matrix.</param>
    /// <returns>The <c>m × n</c> product matrix (all <c>ε</c> when <c>p = 0</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException"><c>left.Columns != right.Rows</c>.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2.</remarks>
    public static SemiringMatrix<T> operator *(SemiringMatrix<T> left, SemiringMatrix<T> right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left.Columns != right.Rows)
            throw new ArgumentException($"Inner dimensions must match ({left.Rows}x{left.Columns} * {right.Rows}x{right.Columns}).", nameof(right));

        var m = left.Rows;
        var p = left.Columns;
        var n = right.Columns;
        var total = checked(m * n);
        if (total == 0) return new SemiringMatrix<T>(m, n, Array.Empty<T>());

        var result = new T[total];
        Array.Fill(result, T.AdditiveIdentity);
        if (p == 0) return new SemiringMatrix<T>(m, n, result);

        var a = left._data;
        var b = right._data;
        for (var i = 0; i < m; i++)
        {
            var aRow = i * p;
            var rRow = i * n;
            for (var j = 0; j < n; j++)
            {
                var acc = T.AdditiveIdentity;
                for (var k = 0; k < p; k++) acc += a[aRow + k] * b[k * n + j];
                result[rRow + j] = acc;
            }
        }
        return new SemiringMatrix<T>(m, n, result);
    }

    /// <summary>Semiring matrix–vector product <c>(A ⊗ x)_i = ⊕_j (A[i, j] ⊗ x_j)</c>.</summary>
    /// <param name="matrix">The <c>m × n</c> matrix.</param>
    /// <param name="vector">The vector of length <c>n</c>.</param>
    /// <returns>The product vector of length <c>m</c> (all <c>ε</c> when <c>n = 0</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> or <paramref name="vector"/> is null.</exception>
    /// <exception cref="ArgumentException"><c>matrix.Columns != vector.Length</c>.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static T[] operator *(SemiringMatrix<T> matrix, T[] vector)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        if (vector is null) throw new ArgumentNullException(nameof(vector));
        return matrix.Multiply(vector.AsSpan());
    }

    /// <summary>Semiring matrix–vector product <c>(A ⊗ x)_i = ⊕_j (A[i, j] ⊗ x_j)</c> over a span.</summary>
    /// <param name="matrix">The <c>m × n</c> matrix.</param>
    /// <param name="vector">The vector of length <c>n</c>.</param>
    /// <returns>The product vector of length <c>m</c> (all <c>ε</c> when <c>n = 0</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <exception cref="ArgumentException"><c>matrix.Columns != vector.Length</c>.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static T[] operator *(SemiringMatrix<T> matrix, ReadOnlySpan<T> vector)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        return matrix.Multiply(vector);
    }

    private T[] Multiply(ReadOnlySpan<T> vector)
    {
        if (Columns != vector.Length)
            throw new ArgumentException($"Matrix columns ({Columns}) must match vector length ({vector.Length}).", nameof(vector));
        var m = Rows;
        var n = Columns;
        if (m == 0) return Array.Empty<T>();
        var result = new T[m];
        for (var i = 0; i < m; i++)
        {
            var rowOffset = i * n;
            var acc = T.AdditiveIdentity;
            for (var j = 0; j < n; j++) acc += _data[rowOffset + j] * vector[j];
            result[i] = acc;
        }
        return result;
    }

    /// <summary>Computes the non-negative semiring matrix power <c>A^⊗k</c> by repeated squaring.</summary>
    /// <param name="matrix">A square matrix.</param>
    /// <param name="exponent">A non-negative integer exponent (<c>A^0 = Identity(n)</c>).</param>
    /// <returns>The semiring power <c>A^⊗k</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="matrix"/> is not square.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static SemiringMatrix<T> operator ^(SemiringMatrix<T> matrix, int exponent)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        return matrix.Power(exponent);
    }

    /// <summary>Computes the non-negative semiring matrix power <c>A^⊗k</c> by repeated squaring.</summary>
    /// <param name="exponent">A non-negative integer exponent (<c>A^0 = Identity(n)</c>).</param>
    /// <returns>The semiring power <c>A^⊗k</c>.</returns>
    /// <exception cref="InvalidOperationException">This matrix is not square.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is negative.</exception>
    /// <remarks>Uses <c>O(log k)</c> matrix multiplications. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public SemiringMatrix<T> Power(int exponent)
    {
        if (!IsSquare)
            throw new InvalidOperationException($"Matrix power requires a square matrix (got {Rows}x{Columns}).");
        if (exponent < 0)
            throw new ArgumentOutOfRangeException(nameof(exponent), exponent, "Matrix exponent must be non-negative.");
        if (exponent == 0) return Identity(Rows);
        if (exponent == 1) return this;

        SemiringMatrix<T>? result = null;
        var baseMatrix = this;
        var k = exponent;
        while (k > 0)
        {
            if ((k & 1) != 0) result = result is null ? baseMatrix : result * baseMatrix;
            k >>= 1;
            if (k > 0) baseMatrix = baseMatrix * baseMatrix;
        }
        return result!;
    }

    /// <summary>Returns the transpose <c>Aᵀ</c>, where <c>Aᵀ[j, i] = A[i, j]</c>.</summary>
    /// <returns>A <see cref="Columns"/>-by-<see cref="Rows"/> matrix.</returns>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public SemiringMatrix<T> Transpose()
    {
        if (_data.Length == 0) return new SemiringMatrix<T>(Columns, Rows, Array.Empty<T>());
        var result = new T[_data.Length];
        for (var r = 0; r < Rows; r++)
        {
            var srcRow = r * Columns;
            for (var c = 0; c < Columns; c++) result[c * Rows + r] = _data[srcRow + c];
        }
        return new SemiringMatrix<T>(Columns, Rows, result);
    }

    /// <summary>Determines exact value equality with another matrix.</summary>
    /// <param name="other">The matrix to compare with.</param>
    /// <returns><see langword="true"/> when both matrices have the same dimensions and equal entries.</returns>
    /// <remarks>Equality uses <see cref="IEquatable{T}.Equals(T)"/> on each scalar.</remarks>
    public bool Equals(SemiringMatrix<T>? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Rows != other.Rows || Columns != other.Columns) return false;
        for (var i = 0; i < _data.Length; i++)
        {
            if (!_data[i].Equals(other._data[i])) return false;
        }
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is SemiringMatrix<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Rows);
        hc.Add(Columns);
        for (var i = 0; i < _data.Length; i++) hc.Add(_data[i]);
        return hc.ToHashCode();
    }

    /// <summary>Formats the matrix as <c>"[a00 a01; a10 a11]"</c> using each scalar's <c>ToString()</c>.</summary>
    /// <returns>The text representation; <c>"[]"</c> for a matrix with a zero dimension.</returns>
    /// <remarks>For <c>MaxPlus</c> and <c>MinPlus</c> scalars this prints the symbolic <c>ε</c>, <c>e</c> and <c>⊤</c>.</remarks>
    public override string ToString()
    {
        if (Rows == 0 || Columns == 0) return "[]";
        var sb = new StringBuilder();
        sb.Append('[');
        for (var r = 0; r < Rows; r++)
        {
            if (r > 0) sb.Append("; ");
            var offset = r * Columns;
            for (var c = 0; c < Columns; c++)
            {
                if (c > 0) sb.Append(' ');
                sb.Append(_data[offset + c].ToString());
            }
        }
        sb.Append(']');
        return sb.ToString();
    }
}

/// <summary>
/// Conversions between the specialized max-plus/min-plus matrices and the generic
/// <see cref="SemiringMatrix{T}"/> representation.
/// </summary>
/// <remarks>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Sections 3.2 and 4.2.
/// </remarks>
public static class SemiringMatrix
{
    /// <summary>Creates a generic <see cref="SemiringMatrix{T}"/> of <see cref="MaxPlus"/> from a <see cref="MaxPlusMatrix"/>.</summary>
    /// <param name="matrix">The max-plus matrix.</param>
    /// <returns>The equivalent generic matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static SemiringMatrix<MaxPlus> FromMaxPlus(MaxPlusMatrix matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        var entries = new MaxPlus[matrix.Rows, matrix.Columns];
        for (var r = 0; r < matrix.Rows; r++)
            for (var c = 0; c < matrix.Columns; c++)
                entries[r, c] = matrix[r, c];
        return new SemiringMatrix<MaxPlus>(entries);
    }

    /// <summary>Creates a generic <see cref="SemiringMatrix{T}"/> of <see cref="MinPlus"/> from a <see cref="MinPlusMatrix"/>.</summary>
    /// <param name="matrix">The min-plus matrix.</param>
    /// <returns>The equivalent generic matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static SemiringMatrix<MinPlus> FromMinPlus(MinPlusMatrix matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        var entries = new MinPlus[matrix.Rows, matrix.Columns];
        for (var r = 0; r < matrix.Rows; r++)
            for (var c = 0; c < matrix.Columns; c++)
                entries[r, c] = matrix[r, c];
        return new SemiringMatrix<MinPlus>(entries);
    }

    /// <summary>Converts a generic <see cref="SemiringMatrix{T}"/> of <see cref="MaxPlus"/> back to a <see cref="MaxPlusMatrix"/>.</summary>
    /// <param name="matrix">The generic max-plus matrix.</param>
    /// <returns>The equivalent specialized matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>Inverse of <see cref="FromMaxPlus(MaxPlusMatrix)"/>. See Baccelli et al. (1992), Section 3.2.</remarks>
    public static MaxPlusMatrix ToMaxPlus(this SemiringMatrix<MaxPlus> matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        var entries = new MaxPlus[matrix.Rows, matrix.Columns];
        for (var r = 0; r < matrix.Rows; r++)
            for (var c = 0; c < matrix.Columns; c++)
                entries[r, c] = matrix[r, c];
        return new MaxPlusMatrix(entries);
    }

    /// <summary>Converts a generic <see cref="SemiringMatrix{T}"/> of <see cref="MinPlus"/> back to a <see cref="MinPlusMatrix"/>.</summary>
    /// <param name="matrix">The generic min-plus matrix.</param>
    /// <returns>The equivalent specialized matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>Inverse of <see cref="FromMinPlus(MinPlusMatrix)"/>. See Baccelli et al. (1992), Section 3.2.</remarks>
    public static MinPlusMatrix ToMinPlus(this SemiringMatrix<MinPlus> matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        var entries = new MinPlus[matrix.Rows, matrix.Columns];
        for (var r = 0; r < matrix.Rows; r++)
            for (var c = 0; c < matrix.Columns; c++)
                entries[r, c] = matrix[r, c];
        return new MinPlusMatrix(entries);
    }
}
#endif
