using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace UltraDES.MaxPlus;

/// <summary>
/// An immutable dense matrix over the (completed) max-plus semiring <c>ℝmax^(m×n)</c>.
/// </summary>
/// <remarks>
/// <para>
/// Entries are stored densely in row-major order as <see cref="double"/> carrier values
/// (<see cref="double.NegativeInfinity"/> = <c>ε</c>, <c>0</c> = <c>e</c>,
/// <see cref="double.PositiveInfinity"/> = <c>⊤</c>). NaN is rejected and negative zero is normalized
/// to zero. Zero-sized dimensions (<c>Rows == 0</c> or <c>Columns == 0</c>) are supported.
/// </para>
/// <para>
/// <b>Precedence graph convention (Baccelli et al.):</b> an entry <c>A[i, j] ≠ ε</c> corresponds to a
/// directed arc <c>j → i</c> of weight <c>A[i, j]</c> in the precedence graph <c>G(A)</c>, reflecting
/// the recurrence <c>x_i(k + 1) = ⊕_j (A[i, j] ⊗ x_j(k))</c> where <c>x_i(k + 1)</c> depends on
/// <c>x_j(k)</c>. This follows Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2, and
/// Heidergott, Olsder and van der Woude (2006), Chapter 2 (note that Butkovič 2010 uses the
/// transposed convention <c>i → j</c>).
/// </para>
/// <para>
/// All multiplication kernels (<c>A * B</c>, <c>A * x</c>, <c>c * A</c>, <c>A * c</c>) enforce the
/// complete-dioid absorbing convention <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c> (Baccelli et al. 1992, Section 4.4).
/// </para>
/// <para>
/// Equality (<see cref="Equals(MaxPlusMatrix?)"/>, <c>==</c>) is exact value equality; use
/// <see cref="ApproximatelyEquals(MaxPlusMatrix?, double)"/> for computed matrices and
/// <see cref="LessThanOrEqual(MaxPlusMatrix, double)"/> for the entrywise natural dioid order.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Sections 3.2–3.4 and 4.4; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
/// Princeton University Press, Chapters 1–2; Butkovič (2010), <i>Max-linear Systems: Theory and
/// Algorithms</i>, Springer, Chapter 1; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer.
/// </para>
/// </remarks>
public sealed partial class MaxPlusMatrix : IEquatable<MaxPlusMatrix>, IFormattable
{
    /// <summary>
    /// Row-major backing array of length <c>Rows * Columns</c> (<c>−∞</c> = <c>ε</c>, <c>+∞</c> = <c>⊤</c>).
    /// Never mutated after construction.
    /// </summary>
    internal readonly double[] _data;

    /// <summary>Gets a read-only span view of the row-major underlying carrier values.</summary>
    internal ReadOnlySpan<double> DataSpan => _data;

    /// <summary>
    /// Internal constructor taking ownership of a pre-validated row-major array or cloning and validating it.
    /// </summary>
    /// <param name="rows">The number of rows (non-negative).</param>
    /// <param name="cols">The number of columns (non-negative).</param>
    /// <param name="data">The row-major carrier array of length <c>rows * cols</c>.</param>
    /// <param name="takeOwnership">
    /// If <see langword="true"/>, adopts <paramref name="data"/> without copying (caller guarantees no
    /// NaN and no negative zero, and will not mutate it further); otherwise copies and validates it.
    /// </param>
    internal MaxPlusMatrix(int rows, int cols, double[] data, bool takeOwnership)
    {
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), rows, "Row count must be non-negative.");
        if (cols < 0) throw new ArgumentOutOfRangeException(nameof(cols), cols, "Column count must be non-negative.");
        if (data is null) throw new ArgumentNullException(nameof(data));
        if ((long)rows * cols != data.Length)
            throw new ArgumentException($"Data length {data.Length} does not match dimensions {rows}x{cols}.", nameof(data));

        Rows = rows;
        Columns = cols;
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
                    throw new ArgumentOutOfRangeException(nameof(data), v, $"Entry at flat index {i} is NaN.");
                _data[i] = v == 0.0 ? 0.0 : v;
            }
        }
    }

    /// <summary>
    /// Creates a <paramref name="rows"/>-by-<paramref name="cols"/> matrix initialized to
    /// <see cref="MaxPlus.Epsilon"/> (<c>ε</c>).
    /// </summary>
    /// <param name="rows">The number of rows (must be non-negative).</param>
    /// <param name="cols">The number of columns (must be non-negative).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> or <paramref name="cols"/> is negative.</exception>
    /// <exception cref="OverflowException"><c>rows * cols</c> exceeds <see cref="int.MaxValue"/>.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MaxPlusMatrix(int rows, int cols)
    {
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), rows, "Row count must be non-negative.");
        if (cols < 0) throw new ArgumentOutOfRangeException(nameof(cols), cols, "Column count must be non-negative.");
        var total = checked(rows * cols);
        Rows = rows;
        Columns = cols;
        if (total == 0)
        {
            _data = Array.Empty<double>();
        }
        else
        {
            _data = new double[total];
            Array.Fill(_data, double.NegativeInfinity);
        }
    }

    /// <summary>Creates a max-plus matrix from a rectangular 2D array of <see cref="MaxPlus"/> scalars.</summary>
    /// <param name="entries">The 2D array indexed as <c>[row, col]</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
    /// <remarks>
    /// Under the Baccelli convention, <c>entries[i, j] ≠ ε</c> represents arc <c>j → i</c> in <c>G(A)</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public MaxPlusMatrix(MaxPlus[,] entries)
    {
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        var rows = entries.GetLength(0);
        var cols = entries.GetLength(1);
        var total = checked(rows * cols);
        Rows = rows;
        Columns = cols;
        if (total == 0)
        {
            _data = Array.Empty<double>();
            return;
        }
        _data = new double[total];
        for (var r = 0; r < rows; r++)
        {
            var offset = r * cols;
            for (var c = 0; c < cols; c++) _data[offset + c] = entries[r, c].Value;
        }
    }

    /// <summary>Creates a max-plus matrix from a rectangular 2D array of carrier <see cref="double"/> values.</summary>
    /// <param name="entries">
    /// The 2D array indexed as <c>[row, col]</c>, where <see cref="double.NegativeInfinity"/> is <c>ε</c>,
    /// <c>0</c> is <c>e</c>, and <see cref="double.PositiveInfinity"/> is <c>⊤</c>. Negative zero is normalized to zero.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Any element is NaN.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MaxPlusMatrix(double[,] entries)
    {
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        var rows = entries.GetLength(0);
        var cols = entries.GetLength(1);
        var total = checked(rows * cols);
        Rows = rows;
        Columns = cols;
        if (total == 0)
        {
            _data = Array.Empty<double>();
            return;
        }
        _data = new double[total];
        for (var r = 0; r < rows; r++)
        {
            var offset = r * cols;
            for (var c = 0; c < cols; c++)
            {
                var v = entries[r, c];
                if (double.IsNaN(v))
                    throw new ArgumentOutOfRangeException(nameof(entries), v, $"Entry at ({r}, {c}) is NaN.");
                _data[offset + c] = v == 0.0 ? 0.0 : v;
            }
        }
    }

    /// <summary>
    /// Creates the <paramref name="size"/>-by-<paramref name="size"/> max-plus identity matrix <c>E</c>
    /// with <c>e = 0</c> on the diagonal and <c>ε = −∞</c> off the diagonal.
    /// </summary>
    /// <param name="size">The order of the square matrix (must be non-negative).</param>
    /// <returns>The identity matrix <c>E</c> satisfying <c>E ⊗ A = A</c> and <c>A ⊗ E = A</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlusMatrix Identity(int size)
    {
        if (size < 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Matrix size must be non-negative.");
        var total = checked(size * size);
        if (total == 0) return new MaxPlusMatrix(0, 0, Array.Empty<double>(), takeOwnership: true);
        var data = new double[total];
        Array.Fill(data, double.NegativeInfinity);
        for (var i = 0; i < size; i++) data[i * size + i] = 0.0;
        return new MaxPlusMatrix(size, size, data, takeOwnership: true);
    }

    /// <summary>
    /// Creates the <paramref name="rows"/>-by-<paramref name="cols"/> max-plus zero matrix <c>ε</c>,
    /// whose entries are all <see cref="MaxPlus.Epsilon"/>.
    /// </summary>
    /// <param name="rows">The number of rows (must be non-negative).</param>
    /// <param name="cols">The number of columns (must be non-negative).</param>
    /// <returns>The all-<c>ε</c> matrix, neutral for <c>⊕</c> and absorbing for <c>⊗</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> or <paramref name="cols"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlusMatrix Zero(int rows, int cols) => new(rows, cols);

    /// <summary>Creates a matrix from a jagged array of rows of carrier <see cref="double"/> values.</summary>
    /// <param name="rows">The rows, all of equal length (empty produces a <c>0×0</c> matrix).</param>
    /// <returns>The constructed matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> or any row is null.</exception>
    /// <exception cref="ArgumentException">The rows do not all have the same length.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Any entry is NaN.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public static MaxPlusMatrix FromRows(params double[][] rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        if (rows.Length == 0) return new MaxPlusMatrix(0, 0, Array.Empty<double>(), takeOwnership: true);
        if (rows[0] is null) throw new ArgumentNullException(nameof(rows), "Row 0 is null.");
        var cols = rows[0].Length;
        var total = checked(rows.Length * cols);
        var data = total == 0 ? Array.Empty<double>() : new double[total];
        for (var r = 0; r < rows.Length; r++)
        {
            var row = rows[r] ?? throw new ArgumentNullException(nameof(rows), $"Row {r} is null.");
            if (row.Length != cols)
                throw new ArgumentException($"Row {r} has length {row.Length}, expected {cols}.", nameof(rows));
            var offset = r * cols;
            for (var c = 0; c < cols; c++)
            {
                var v = row[c];
                if (double.IsNaN(v))
                    throw new ArgumentOutOfRangeException(nameof(rows), v, $"Entry at ({r}, {c}) is NaN.");
                data[offset + c] = v == 0.0 ? 0.0 : v;
            }
        }
        return new MaxPlusMatrix(rows.Length, cols, data, takeOwnership: true);
    }

    /// <summary>Creates a matrix from a jagged array of rows of <see cref="MaxPlus"/> scalars.</summary>
    /// <param name="rows">The rows, all of equal length (empty produces a <c>0×0</c> matrix).</param>
    /// <returns>The constructed matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> or any row is null.</exception>
    /// <exception cref="ArgumentException">The rows do not all have the same length.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public static MaxPlusMatrix FromRows(params MaxPlus[][] rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        if (rows.Length == 0) return new MaxPlusMatrix(0, 0, Array.Empty<double>(), takeOwnership: true);
        if (rows[0] is null) throw new ArgumentNullException(nameof(rows), "Row 0 is null.");
        var cols = rows[0].Length;
        var total = checked(rows.Length * cols);
        var data = total == 0 ? Array.Empty<double>() : new double[total];
        for (var r = 0; r < rows.Length; r++)
        {
            var row = rows[r] ?? throw new ArgumentNullException(nameof(rows), $"Row {r} is null.");
            if (row.Length != cols)
                throw new ArgumentException($"Row {r} has length {row.Length}, expected {cols}.", nameof(rows));
            var offset = r * cols;
            for (var c = 0; c < cols; c++) data[offset + c] = row[c].Value;
        }
        return new MaxPlusMatrix(rows.Length, cols, data, takeOwnership: true);
    }

    /// <summary>
    /// Parses a max-plus matrix from text such as <c>"[3 7; 2 4]"</c> or multi-line rows.
    /// </summary>
    /// <param name="text">
    /// The text: entries within a row separated by white space or commas, rows separated by <c>';'</c>
    /// or line breaks, enclosing square brackets optional. <c>"[]"</c> parses to a <c>0×0</c> matrix.
    /// Accepts symbolic tokens (<c>"ε"</c>, <c>"eps"</c>, <c>"e"</c>, <c>"⊤"</c>, <c>"top"</c>,
    /// <c>"-inf"</c>, <c>"inf"</c>) and numbers.
    /// </param>
    /// <param name="provider">The format provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="text"/> is malformed or has ragged rows.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public static MaxPlusMatrix Parse(string text, IFormatProvider? provider = null)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        if (!TryParse(text, provider, out var result))
            throw new FormatException($"'{text}' is not a valid max-plus matrix.");
        return result;
    }

    /// <summary>Tries to parse a max-plus matrix using the invariant culture.</summary>
    /// <param name="text">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed matrix, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out MaxPlusMatrix? result)
        => TryParse(text, null, out result);

    /// <summary>Tries to parse a max-plus matrix.</summary>
    /// <param name="text">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The format provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed matrix, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? text, IFormatProvider? provider, [NotNullWhen(true)] out MaxPlusMatrix? result)
    {
        if (MaxPlusFormat.TryParseMatrix(text, provider, out var rows, out var cols, out var data))
        {
            result = new MaxPlusMatrix(rows, cols, data, takeOwnership: true);
            return true;
        }
        result = null;
        return false;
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
    /// <remarks>Square matrices admit powers (<see cref="Power(int)"/>), Kleene star and spectral analysis.</remarks>
    public bool IsSquare => Rows == Columns;

    /// <summary>Gets the scalar entry at row <paramref name="row"/> and column <paramref name="col"/>.</summary>
    /// <param name="row">The zero-based row index.</param>
    /// <param name="col">The zero-based column index.</param>
    /// <value>The entry <c>A[row, col]</c>.</value>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="row"/> is outside <c>[0, Rows - 1]</c> or <paramref name="col"/> is outside <c>[0, Columns - 1]</c>.
    /// </exception>
    /// <remarks>
    /// Under the Baccelli convention, a non-<c>ε</c> entry <c>A[i, j]</c> represents the weight of arc
    /// <c>j → i</c> in the precedence graph <c>G(A)</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public MaxPlus this[int row, int col]
    {
        get
        {
            if ((uint)row >= (uint)Rows)
                throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be in [0, {Rows - 1}].");
            if ((uint)col >= (uint)Columns)
                throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be in [0, {Columns - 1}].");
            return new MaxPlus(_data[row * Columns + col]);
        }
    }

    /// <summary>Extracts the specified row as a <see cref="MaxPlusVector"/> of length <see cref="Columns"/>.</summary>
    /// <param name="row">The zero-based row index.</param>
    /// <returns>A vector containing <c>[A[row, 0], ..., A[row, Columns - 1]]</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> is outside <c>[0, Rows - 1]</c>.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MaxPlusVector Row(int row)
    {
        if ((uint)row >= (uint)Rows)
            throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be in [0, {Rows - 1}].");
        if (Columns == 0) return new MaxPlusVector(Array.Empty<double>(), takeOwnership: true);
        var slice = new double[Columns];
        Array.Copy(_data, row * Columns, slice, 0, Columns);
        return new MaxPlusVector(slice, takeOwnership: true);
    }

    /// <summary>Extracts the specified column as a <see cref="MaxPlusVector"/> of length <see cref="Rows"/>.</summary>
    /// <param name="col">The zero-based column index.</param>
    /// <returns>A vector containing <c>[A[0, col], ..., A[Rows - 1, col]]</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="col"/> is outside <c>[0, Columns - 1]</c>.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MaxPlusVector Column(int col)
    {
        if ((uint)col >= (uint)Columns)
            throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be in [0, {Columns - 1}].");
        if (Rows == 0) return new MaxPlusVector(Array.Empty<double>(), takeOwnership: true);
        var slice = new double[Rows];
        for (var r = 0; r < Rows; r++) slice[r] = _data[r * Columns + col];
        return new MaxPlusVector(slice, takeOwnership: true);
    }

    /// <summary>Entrywise max-plus matrix addition <c>(A ⊕ B)[i, j] = max(A[i, j], B[i, j])</c>.</summary>
    /// <param name="left">The left matrix.</param>
    /// <param name="right">The right matrix (must have the same dimensions).</param>
    /// <returns>The entrywise maximum matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException">The two matrices have different dimensions.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MaxPlusMatrix operator +(MaxPlusMatrix left, MaxPlusMatrix right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left.Rows != right.Rows || left.Columns != right.Columns)
            throw new ArgumentException($"Matrix dimensions must match ({left.Rows}x{left.Columns} vs {right.Rows}x{right.Columns}).", nameof(right));
        var n = left._data.Length;
        if (n == 0) return new MaxPlusMatrix(left.Rows, left.Columns, Array.Empty<double>(), takeOwnership: true);
        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var a = left._data[i];
            var b = right._data[i];
            result[i] = a >= b ? a : b;
        }
        return new MaxPlusMatrix(left.Rows, left.Columns, result, takeOwnership: true);
    }

    /// <summary>
    /// Max-plus matrix multiplication <c>(A ⊗ B)[i, j] = ⊕_k (A[i, k] ⊗ B[k, j])</c>,
    /// enforcing <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>.
    /// </summary>
    /// <param name="left">The left <c>m × p</c> matrix.</param>
    /// <param name="right">The right <c>p × n</c> matrix.</param>
    /// <returns>The <c>m × n</c> product matrix (all <c>ε</c> when <c>p = 0</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException"><c>left.Columns != right.Rows</c>.</exception>
    /// <remarks>
    /// Associative with identity <see cref="Identity(int)"/> and distributes over <c>⊕</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.4; Heidergott, Olsder and
    /// van der Woude (2006), Section 1.2.
    /// </remarks>
    public static MaxPlusMatrix operator *(MaxPlusMatrix left, MaxPlusMatrix right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left.Columns != right.Rows)
            throw new ArgumentException($"Inner dimensions must match ({left.Rows}x{left.Columns} * {right.Rows}x{right.Columns}).", nameof(right));

        var m = left.Rows;
        var p = left.Columns;
        var n = right.Columns;
        var total = checked(m * n);
        if (total == 0) return new MaxPlusMatrix(m, n, Array.Empty<double>(), takeOwnership: true);

        var result = new double[total];
        Array.Fill(result, double.NegativeInfinity);
        if (p == 0) return new MaxPlusMatrix(m, n, result, takeOwnership: true);

        var a = left._data;
        var b = right._data;
        for (var i = 0; i < m; i++)
        {
            var aRow = i * p;
            var rRow = i * n;
            for (var k = 0; k < p; k++)
            {
                var aik = a[aRow + k];
                if (double.IsNegativeInfinity(aik)) continue; // ε ⊗ b_kj = ε (even when b_kj = ⊤)
                var bRow = k * n;
                for (var j = 0; j < n; j++)
                {
                    var bkj = b[bRow + j];
                    if (double.IsNegativeInfinity(bkj)) continue; // a_ik ⊗ ε = ε (even when a_ik = ⊤)
                    var prod = aik + bkj;
                    if (prod == 0.0) prod = 0.0;
                    if (prod > result[rRow + j]) result[rRow + j] = prod;
                }
            }
        }
        return new MaxPlusMatrix(m, n, result, takeOwnership: true);
    }

    /// <summary>
    /// Max-plus matrix–vector product <c>(A ⊗ x)_i = ⊕_j (A[i, j] ⊗ x_j)</c>,
    /// enforcing <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>.
    /// </summary>
    /// <param name="matrix">The <c>m × n</c> matrix.</param>
    /// <param name="vector">The vector of length <c>n</c>.</param>
    /// <returns>The product vector of length <c>m</c> (all <c>ε</c> when <c>n = 0</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> or <paramref name="vector"/> is null.</exception>
    /// <exception cref="ArgumentException"><c>matrix.Columns != vector.Length</c>.</exception>
    /// <remarks>
    /// Represents one step of the linear recurrence <c>x(k + 1) = A ⊗ x(k)</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2; Heidergott, Olsder and van der
    /// Woude (2006), Section 1.2.
    /// </remarks>
    public static MaxPlusVector operator *(MaxPlusMatrix matrix, MaxPlusVector vector)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        if (vector is null) throw new ArgumentNullException(nameof(vector));
        if (matrix.Columns != vector.Length)
            throw new ArgumentException($"Matrix columns ({matrix.Columns}) must match vector length ({vector.Length}).", nameof(vector));

        var m = matrix.Rows;
        var n = matrix.Columns;
        if (m == 0) return new MaxPlusVector(Array.Empty<double>(), takeOwnership: true);
        if (n == 0) return MaxPlusVector.Epsilon(m);

        var result = new double[m];
        var a = matrix._data;
        var x = vector._data;
        for (var i = 0; i < m; i++)
        {
            var rowOffset = i * n;
            var acc = double.NegativeInfinity;
            for (var j = 0; j < n; j++)
            {
                var aij = a[rowOffset + j];
                if (double.IsNegativeInfinity(aij)) continue;
                var xj = x[j];
                if (double.IsNegativeInfinity(xj)) continue;
                var prod = aij + xj;
                if (prod > acc) acc = prod;
            }
            result[i] = acc == 0.0 ? 0.0 : acc;
        }
        return new MaxPlusVector(result, takeOwnership: true);
    }

    /// <summary>Left scalar multiplication <c>(c ⊗ A)[i, j] = c ⊗ A[i, j]</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.</summary>
    /// <param name="scalar">The scalar factor.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>The scaled matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.4.</remarks>
    public static MaxPlusMatrix operator *(MaxPlus scalar, MaxPlusMatrix matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        if (matrix._data.Length == 0) return new MaxPlusMatrix(matrix.Rows, matrix.Columns, Array.Empty<double>(), takeOwnership: true);
        if (scalar.IsEpsilon) return Zero(matrix.Rows, matrix.Columns);
        var c = scalar.Value;
        var result = new double[matrix._data.Length];
        for (var i = 0; i < matrix._data.Length; i++)
        {
            var v = MaxPlus.Otimes(c, matrix._data[i]);
            result[i] = v == 0.0 ? 0.0 : v;
        }
        return new MaxPlusMatrix(matrix.Rows, matrix.Columns, result, takeOwnership: true);
    }

    /// <summary>Right scalar multiplication <c>(A ⊗ c)[i, j] = A[i, j] ⊗ c</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.</summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="scalar">The scalar factor.</param>
    /// <returns>The scaled matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>Because scalar max-plus multiplication is commutative, <c>A ⊗ c = c ⊗ A</c>.</remarks>
    public static MaxPlusMatrix operator *(MaxPlusMatrix matrix, MaxPlus scalar) => scalar * matrix;

    /// <summary>
    /// Computes the non-negative max-plus matrix power <c>A^⊗k</c> by repeated squaring (binary exponentiation).
    /// </summary>
    /// <param name="matrix">A square matrix.</param>
    /// <param name="exponent">A non-negative integer exponent (<c>A^0 = Identity(n)</c>).</param>
    /// <returns>The max-plus power <c>A^⊗k</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="matrix"/> is not square.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is negative.</exception>
    /// <remarks>
    /// <c>(A^⊗k)[i, j]</c> equals the maximum weight over all walks of length <c>k</c> from <c>j</c> to
    /// <c>i</c> in <c>G(A)</c> (or <c>ε</c> if none exists).
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2; Heidergott, Olsder and van der
    /// Woude (2006), Chapter 2.
    /// </remarks>
    public static MaxPlusMatrix operator ^(MaxPlusMatrix matrix, int exponent)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        return matrix.Power(exponent);
    }

    /// <summary>
    /// Computes the non-negative max-plus matrix power <c>A^⊗k</c> by repeated squaring (binary exponentiation).
    /// </summary>
    /// <param name="exponent">A non-negative integer exponent (<c>A^0 = Identity(n)</c>).</param>
    /// <returns>The max-plus power <c>A^⊗k</c>.</returns>
    /// <exception cref="InvalidOperationException">This matrix is not square.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is negative.</exception>
    /// <remarks>
    /// Uses <c>O(log k)</c> matrix multiplications. Under the Baccelli convention, <c>(A^⊗k)[i, j]</c>
    /// is the maximum weight over all walks of length <c>k</c> from <c>j</c> to <c>i</c> in <c>G(A)</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2; Heidergott, Olsder and van der
    /// Woude (2006), Chapter 2.
    /// </remarks>
    public MaxPlusMatrix Power(int exponent)
    {
        if (!IsSquare)
            throw new InvalidOperationException($"Matrix power requires a square matrix (got {Rows}x{Columns}).");
        if (exponent < 0)
            throw new ArgumentOutOfRangeException(nameof(exponent), exponent, "Matrix exponent must be non-negative.");
        if (exponent == 0) return Identity(Rows);
        if (exponent == 1) return this;

        MaxPlusMatrix? result = null;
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
    /// <remarks>
    /// Satisfies <c>(A ⊗ B)ᵀ = Bᵀ ⊗ Aᵀ</c> and reverses every arc in the precedence graph <c>G(A)</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public MaxPlusMatrix Transpose()
    {
        if (_data.Length == 0) return new MaxPlusMatrix(Columns, Rows, Array.Empty<double>(), takeOwnership: true);
        var result = new double[_data.Length];
        for (var r = 0; r < Rows; r++)
        {
            var srcRow = r * Columns;
            for (var c = 0; c < Columns; c++) result[c * Rows + r] = _data[srcRow + c];
        }
        return new MaxPlusMatrix(Columns, Rows, result, takeOwnership: true);
    }

    /// <summary>Returns a new matrix identical to this one except at <c>(row, col)</c>.</summary>
    /// <param name="row">The zero-based row index.</param>
    /// <param name="col">The zero-based column index.</param>
    /// <param name="value">The replacement scalar.</param>
    /// <returns>A new <see cref="MaxPlusMatrix"/> with <c>result[row, col] == value</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="row"/> is outside <c>[0, Rows - 1]</c> or <paramref name="col"/> is outside <c>[0, Columns - 1]</c>.
    /// </exception>
    /// <remarks>Non-destructive functional update preserving immutability.</remarks>
    public MaxPlusMatrix With(int row, int col, MaxPlus value)
    {
        if ((uint)row >= (uint)Rows)
            throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be in [0, {Rows - 1}].");
        if ((uint)col >= (uint)Columns)
            throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be in [0, {Columns - 1}].");
        var copy = (double[])_data.Clone();
        copy[row * Columns + col] = value.Value;
        return new MaxPlusMatrix(Rows, Columns, copy, takeOwnership: true);
    }

    /// <summary>Deconstructs the matrix into its row and column counts.</summary>
    /// <param name="rows">Receives <see cref="Rows"/>.</param>
    /// <param name="cols">Receives <see cref="Columns"/>.</param>
    /// <remarks>Enables <c>var (r, c) = A;</c>.</remarks>
    public void Deconstruct(out int rows, out int cols)
    {
        rows = Rows;
        cols = Columns;
    }

    /// <summary>Determines whether this matrix equals <paramref name="other"/> up to the given tolerance.</summary>
    /// <param name="other">The matrix to compare with.</param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance; absolute for magnitudes up to one and relative beyond
    /// (see <see cref="MaxPlusTolerance"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> when <paramref name="other"/> is non-null, has the same dimensions, and
    /// every entry pair is close under <paramref name="tolerance"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <remarks>See <see cref="MaxPlusTolerance"/>.</remarks>
    public bool ApproximatelyEquals(MaxPlusMatrix? other, double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (other is null || Rows != other.Rows || Columns != other.Columns) return false;
        for (var i = 0; i < _data.Length; i++)
        {
            if (!MaxPlusTolerance.AreCloseUnchecked(_data[i], other._data[i], tolerance)) return false;
        }
        return true;
    }

    /// <summary>
    /// Determines whether this matrix is entrywise less than or equal to <paramref name="other"/>
    /// in the natural dioid order (<c>this ⊕ other = other</c>), up to an optional tolerance.
    /// </summary>
    /// <param name="other">The upper-bound matrix (must have the same dimensions).</param>
    /// <param name="tolerance">A finite, non-negative tolerance (default <c>0</c>, exact comparison).</param>
    /// <returns>
    /// <see langword="true"/> when every entry satisfies <c>this[i, j] &lt;= other[i, j]</c> (or is close
    /// within <paramref name="tolerance"/>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <exception cref="ArgumentException">The two matrices have different dimensions.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 4.3.</remarks>
    public bool LessThanOrEqual(MaxPlusMatrix other, double tolerance = 0.0)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        MaxPlusTolerance.Validate(tolerance);
        if (Rows != other.Rows || Columns != other.Columns)
            throw new ArgumentException($"Matrix dimensions must match ({Rows}x{Columns} vs {other.Rows}x{other.Columns}).", nameof(other));
        for (var i = 0; i < _data.Length; i++)
        {
            if (!MaxPlusTolerance.LessOrCloseUnchecked(_data[i], other._data[i], tolerance)) return false;
        }
        return true;
    }

    /// <summary>Determines exact value equality with another matrix.</summary>
    /// <param name="other">The matrix to compare with.</param>
    /// <returns><see langword="true"/> when both matrices have the same dimensions and identical entries.</returns>
    /// <remarks>Use <see cref="ApproximatelyEquals(MaxPlusMatrix?, double)"/> for floating-point tolerances.</remarks>
    public bool Equals(MaxPlusMatrix? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Rows != other.Rows || Columns != other.Columns) return false;
        for (var i = 0; i < _data.Length; i++)
        {
            if (_data[i] != other._data[i]) return false;
        }
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MaxPlusMatrix other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Rows);
        hc.Add(Columns);
        for (var i = 0; i < _data.Length; i++) hc.Add(_data[i]);
        return hc.ToHashCode();
    }

    /// <summary>Determines exact value equality of two matrices.</summary>
    /// <param name="left">The left matrix.</param>
    /// <param name="right">The right matrix.</param>
    /// <returns><see langword="true"/> when both are null or have identical dimensions and entries.</returns>
    /// <remarks>See <see cref="Equals(MaxPlusMatrix?)"/>.</remarks>
    public static bool operator ==(MaxPlusMatrix? left, MaxPlusMatrix? right)
        => ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    /// <summary>Determines exact value inequality of two matrices.</summary>
    /// <param name="left">The left matrix.</param>
    /// <param name="right">The right matrix.</param>
    /// <returns><see langword="true"/> when the matrices differ.</returns>
    /// <remarks>See <see cref="Equals(MaxPlusMatrix?)"/>.</remarks>
    public static bool operator !=(MaxPlusMatrix? left, MaxPlusMatrix? right) => !(left == right);

    /// <summary>Formats the matrix as <c>"[a00 a01; a10 a11]"</c> with symbolic special elements.</summary>
    /// <returns>A round-trippable text representation accepted by <see cref="Parse(string, IFormatProvider?)"/>.</returns>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public override string ToString() => ToString(null, null);

    /// <summary>Formats the matrix as <c>"[a00 a01; a10 a11]"</c> using the supplied scalar format and provider.</summary>
    /// <param name="format">The scalar format string (see <see cref="MaxPlus.ToString(string?, IFormatProvider?)"/>).</param>
    /// <param name="formatProvider">The format provider; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The formatted matrix.</returns>
    /// <exception cref="FormatException"><paramref name="format"/> is not a valid numeric format.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public string ToString(string? format, IFormatProvider? formatProvider)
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
                sb.Append(MaxPlusFormat.FormatScalar(_data[offset + c], double.NegativeInfinity, format, formatProvider));
            }
        }
        sb.Append(']');
        return sb.ToString();
    }
}
