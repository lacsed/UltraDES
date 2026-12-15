using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace UltraDES.MaxPlus;

/// <summary>
/// An immutable dense matrix over the (completed) min-plus semiring <c>ℝmin^(m×n)</c>, the order
/// dual of <see cref="MaxPlusMatrix"/>.
/// </summary>
/// <remarks>
/// <para>
/// Entries are stored densely in row-major order as <see cref="double"/> carrier values
/// (<see cref="double.PositiveInfinity"/> = <c>ε</c>, <c>0</c> = <c>e</c>,
/// <see cref="double.NegativeInfinity"/> = <c>⊤</c>). NaN is rejected and negative zero is normalized
/// to zero. Zero-sized dimensions (<c>Rows == 0</c> or <c>Columns == 0</c>) are supported.
/// </para>
/// <para>
/// The semiring operations are <c>a ⊕ b = min(a, b)</c> (written <c>+</c>) and <c>a ⊗ b = a + b</c>
/// (written <c>*</c>). The matrix product is therefore the <i>min-plus</i> (distance) product
/// <c>(A ⊗ B)[i, j] = min_k (A[i, k] + B[k, j])</c>, and <see cref="Star(double)"/> computes
/// all-pairs shortest paths.
/// </para>
/// <para>
/// <b>Precedence graph convention (Baccelli et al.):</b> an entry <c>A[i, j] ≠ ε</c> corresponds to a
/// directed arc <c>j → i</c> of weight <c>A[i, j]</c>, mirroring <see cref="MaxPlusMatrix"/>. The
/// duality <c>x ↦ −x</c> (see the explicit conversion operators) maps a max-plus matrix to a min-plus
/// matrix entrywise by negation; the transpose is <b>not</b> applied.
/// </para>
/// <para>
/// All multiplication kernels enforce the complete-dioid absorbing convention
/// <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c> (Baccelli et al. 1992, Section 4.4).
/// </para>
/// <para>
/// Equality (<see cref="Equals(MinPlusMatrix?)"/>, <c>==</c>) is exact value equality; use
/// <see cref="ApproximatelyEquals(MinPlusMatrix?, double)"/> for computed matrices.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Sections 3.2 and 4.2; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
/// Princeton University Press, Chapter 1; Butkovič (2010), <i>Max-linear Systems: Theory and
/// Algorithms</i>, Springer, Chapter 1; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer.
/// </para>
/// </remarks>
public sealed class MinPlusMatrix : IEquatable<MinPlusMatrix>, IFormattable
{
    /// <summary>
    /// Row-major backing array of length <c>Rows * Columns</c> (<c>+∞</c> = <c>ε</c>, <c>−∞</c> = <c>⊤</c>).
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
    internal MinPlusMatrix(int rows, int cols, double[] data, bool takeOwnership)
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
    /// <see cref="MinPlus.Epsilon"/> (<c>ε = +∞</c>).
    /// </summary>
    /// <param name="rows">The number of rows (must be non-negative).</param>
    /// <param name="cols">The number of columns (must be non-negative).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> or <paramref name="cols"/> is negative.</exception>
    /// <exception cref="OverflowException"><c>rows * cols</c> exceeds <see cref="int.MaxValue"/>.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public MinPlusMatrix(int rows, int cols)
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
            Array.Fill(_data, double.PositiveInfinity);
        }
    }

    /// <summary>Creates a min-plus matrix from a rectangular 2D array of <see cref="MinPlus"/> scalars.</summary>
    /// <param name="entries">The 2D array indexed as <c>[row, col]</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
    /// <remarks>
    /// Under the Baccelli convention, <c>entries[i, j] ≠ ε</c> represents arc <c>j → i</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public MinPlusMatrix(MinPlus[,] entries)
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

    /// <summary>Creates a min-plus matrix from a rectangular 2D array of carrier <see cref="double"/> values.</summary>
    /// <param name="entries">
    /// The 2D array indexed as <c>[row, col]</c>, where <see cref="double.PositiveInfinity"/> is <c>ε</c>,
    /// <c>0</c> is <c>e</c>, and <see cref="double.NegativeInfinity"/> is <c>⊤</c>. Negative zero is normalized to zero.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Any element is NaN.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public MinPlusMatrix(double[,] entries)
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
    /// Creates the <paramref name="size"/>-by-<paramref name="size"/> min-plus identity matrix <c>E</c>
    /// with <c>e = 0</c> on the diagonal and <c>ε = +∞</c> off the diagonal.
    /// </summary>
    /// <param name="size">The order of the square matrix (must be non-negative).</param>
    /// <returns>The identity matrix <c>E</c> satisfying <c>E ⊗ A = A</c> and <c>A ⊗ E = A</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MinPlusMatrix Identity(int size)
    {
        if (size < 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Matrix size must be non-negative.");
        var total = checked(size * size);
        if (total == 0) return new MinPlusMatrix(0, 0, Array.Empty<double>(), takeOwnership: true);
        var data = new double[total];
        Array.Fill(data, double.PositiveInfinity);
        for (var i = 0; i < size; i++) data[i * size + i] = 0.0;
        return new MinPlusMatrix(size, size, data, takeOwnership: true);
    }

    /// <summary>
    /// Creates the <paramref name="rows"/>-by-<paramref name="cols"/> min-plus zero matrix <c>ε</c>,
    /// whose entries are all <see cref="MinPlus.Epsilon"/> (<c>+∞</c>).
    /// </summary>
    /// <param name="rows">The number of rows (must be non-negative).</param>
    /// <param name="cols">The number of columns (must be non-negative).</param>
    /// <returns>The all-<c>ε</c> matrix, neutral for <c>⊕</c> and absorbing for <c>⊗</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> or <paramref name="cols"/> is negative.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.</remarks>
    public static MinPlusMatrix Zero(int rows, int cols) => new(rows, cols);

    /// <summary>Creates a matrix from a jagged array of rows of carrier <see cref="double"/> values.</summary>
    /// <param name="rows">The rows, all of equal length (empty produces a <c>0×0</c> matrix).</param>
    /// <returns>The constructed matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> or any row is null.</exception>
    /// <exception cref="ArgumentException">The rows do not all have the same length.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Any entry is NaN.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public static MinPlusMatrix FromRows(params double[][] rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        if (rows.Length == 0) return new MinPlusMatrix(0, 0, Array.Empty<double>(), takeOwnership: true);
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
        return new MinPlusMatrix(rows.Length, cols, data, takeOwnership: true);
    }

    /// <summary>Creates a matrix from a jagged array of rows of <see cref="MinPlus"/> scalars.</summary>
    /// <param name="rows">The rows, all of equal length (empty produces a <c>0×0</c> matrix).</param>
    /// <returns>The constructed matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> or any row is null.</exception>
    /// <exception cref="ArgumentException">The rows do not all have the same length.</exception>
    /// <remarks>See Heidergott, Olsder and van der Woude (2006), Chapter 1.</remarks>
    public static MinPlusMatrix FromRows(params MinPlus[][] rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        if (rows.Length == 0) return new MinPlusMatrix(0, 0, Array.Empty<double>(), takeOwnership: true);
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
        return new MinPlusMatrix(rows.Length, cols, data, takeOwnership: true);
    }

    /// <summary>Parses a min-plus matrix from text such as <c>"[3 7; 2 4]"</c> or multi-line rows.</summary>
    /// <param name="text">
    /// The text: entries within a row separated by white space or commas, rows separated by <c>';'</c>
    /// or line breaks, enclosing square brackets optional. <c>"[]"</c> parses to a <c>0×0</c> matrix.
    /// Accepts symbolic tokens (<c>"ε"</c>, <c>"eps"</c>, <c>"e"</c>, <c>"⊤"</c>, <c>"top"</c>,
    /// <c>"inf"</c>, <c>"-inf"</c>) and numbers; in min-plus <c>"ε"</c>/<c>"inf"</c> denote <c>+∞</c>
    /// and <c>"⊤"</c>/<c>"-inf"</c> denote <c>−∞</c>.
    /// </param>
    /// <param name="provider">The format provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <returns>The parsed matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="text"/> is malformed or has ragged rows.</exception>
    /// <remarks>See <see cref="MaxPlusFormat"/>.</remarks>
    public static MinPlusMatrix Parse(string text, IFormatProvider? provider = null)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        if (!TryParse(text, provider, out var result))
            throw new FormatException($"'{text}' is not a valid min-plus matrix.");
        return result;
    }

    /// <summary>Tries to parse a min-plus matrix using the invariant culture.</summary>
    /// <param name="text">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="result">The parsed matrix, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out MinPlusMatrix? result)
        => TryParse(text, null, out result);

    /// <summary>Tries to parse a min-plus matrix.</summary>
    /// <param name="text">The text, with the syntax of <see cref="Parse(string, IFormatProvider?)"/>.</param>
    /// <param name="provider">The format provider for finite numbers; <see cref="CultureInfo.InvariantCulture"/> when null.</param>
    /// <param name="result">The parsed matrix, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> otherwise.</returns>
    /// <remarks>Never throws. See <see cref="MaxPlusFormat"/>.</remarks>
    public static bool TryParse([NotNullWhen(true)] string? text, IFormatProvider? provider, [NotNullWhen(true)] out MinPlusMatrix? result)
    {
        if (MaxPlusFormat.TryParseMatrix(text, provider, out var rows, out var cols, out var data, double.PositiveInfinity))
        {
            result = new MinPlusMatrix(rows, cols, data, takeOwnership: true);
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
    /// <remarks>Square matrices admit powers (<see cref="Power(int)"/>) and the Kleene star (<see cref="Star(double)"/>).</remarks>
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
    /// <c>j → i</c>. See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public MinPlus this[int row, int col]
    {
        get
        {
            if ((uint)row >= (uint)Rows)
                throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be in [0, {Rows - 1}].");
            if ((uint)col >= (uint)Columns)
                throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be in [0, {Columns - 1}].");
            return new MinPlus(_data[row * Columns + col]);
        }
    }

    /// <summary>Entrywise min-plus matrix addition <c>(A ⊕ B)[i, j] = min(A[i, j], B[i, j])</c>.</summary>
    /// <param name="left">The left matrix.</param>
    /// <param name="right">The right matrix (must have the same dimensions).</param>
    /// <returns>The entrywise minimum matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException">The two matrices have different dimensions.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2.</remarks>
    public static MinPlusMatrix operator +(MinPlusMatrix left, MinPlusMatrix right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left.Rows != right.Rows || left.Columns != right.Columns)
            throw new ArgumentException($"Matrix dimensions must match ({left.Rows}x{left.Columns} vs {right.Rows}x{right.Columns}).", nameof(right));
        var n = left._data.Length;
        if (n == 0) return new MinPlusMatrix(left.Rows, left.Columns, Array.Empty<double>(), takeOwnership: true);
        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var a = left._data[i];
            var b = right._data[i];
            result[i] = a <= b ? a : b;
        }
        return new MinPlusMatrix(left.Rows, left.Columns, result, takeOwnership: true);
    }

    /// <summary>
    /// Min-plus matrix multiplication <c>(A ⊗ B)[i, j] = min_k (A[i, k] + B[k, j])</c>,
    /// enforcing <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>.
    /// </summary>
    /// <param name="left">The left <c>m × p</c> matrix.</param>
    /// <param name="right">The right <c>p × n</c> matrix.</param>
    /// <returns>The <c>m × n</c> product matrix (all <c>ε</c> when <c>p = 0</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is null.</exception>
    /// <exception cref="ArgumentException"><c>left.Columns != right.Rows</c>.</exception>
    /// <remarks>
    /// This is the distance (shortest-path) product. Associative with identity <see cref="Identity(int)"/>
    /// and distributes over <c>⊕</c>. See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2;
    /// Heidergott, Olsder and van der Woude (2006), Chapter 1; Butkovič (2010), Chapter 1.
    /// </remarks>
    public static MinPlusMatrix operator *(MinPlusMatrix left, MinPlusMatrix right)
    {
        if (left is null) throw new ArgumentNullException(nameof(left));
        if (right is null) throw new ArgumentNullException(nameof(right));
        if (left.Columns != right.Rows)
            throw new ArgumentException($"Inner dimensions must match ({left.Rows}x{left.Columns} * {right.Rows}x{right.Columns}).", nameof(right));

        var m = left.Rows;
        var p = left.Columns;
        var n = right.Columns;
        var total = checked(m * n);
        if (total == 0) return new MinPlusMatrix(m, n, Array.Empty<double>(), takeOwnership: true);

        var result = new double[total];
        Array.Fill(result, double.PositiveInfinity);
        if (p == 0) return new MinPlusMatrix(m, n, result, takeOwnership: true);

        var a = left._data;
        var b = right._data;
        for (var i = 0; i < m; i++)
        {
            var aRow = i * p;
            var rRow = i * n;
            for (var k = 0; k < p; k++)
            {
                var aik = a[aRow + k];
                if (double.IsPositiveInfinity(aik)) continue; // ε ⊗ b_kj = ε (even when b_kj = ⊤)
                var bRow = k * n;
                for (var j = 0; j < n; j++)
                {
                    var bkj = b[bRow + j];
                    if (double.IsPositiveInfinity(bkj)) continue; // a_ik ⊗ ε = ε (even when a_ik = ⊤)
                    var prod = aik + bkj;
                    if (prod == 0.0) prod = 0.0;
                    if (prod < result[rRow + j]) result[rRow + j] = prod;
                }
            }
        }
        return new MinPlusMatrix(m, n, result, takeOwnership: true);
    }

    /// <summary>Left scalar multiplication <c>(c ⊗ A)[i, j] = c + A[i, j]</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.</summary>
    /// <param name="scalar">The scalar factor.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>The scaled matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.4.</remarks>
    public static MinPlusMatrix operator *(MinPlus scalar, MinPlusMatrix matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        if (matrix._data.Length == 0) return new MinPlusMatrix(matrix.Rows, matrix.Columns, Array.Empty<double>(), takeOwnership: true);
        if (scalar.IsEpsilon) return Zero(matrix.Rows, matrix.Columns);
        var c = scalar.Value;
        var result = new double[matrix._data.Length];
        for (var i = 0; i < matrix._data.Length; i++)
        {
            var v = MinPlus.Otimes(c, matrix._data[i]);
            result[i] = v == 0.0 ? 0.0 : v;
        }
        return new MinPlusMatrix(matrix.Rows, matrix.Columns, result, takeOwnership: true);
    }

    /// <summary>Right scalar multiplication <c>(A ⊗ c)[i, j] = A[i, j] + c</c>, enforcing <c>ε ⊗ ⊤ = ε</c>.</summary>
    /// <param name="matrix">The matrix.</param>
    /// <param name="scalar">The scalar factor.</param>
    /// <returns>The scaled matrix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>Because scalar min-plus multiplication is commutative, <c>A ⊗ c = c ⊗ A</c>.</remarks>
    public static MinPlusMatrix operator *(MinPlusMatrix matrix, MinPlus scalar) => scalar * matrix;

    /// <summary>Computes the non-negative min-plus matrix power <c>A^⊗k</c> by repeated squaring.</summary>
    /// <param name="matrix">A square matrix.</param>
    /// <param name="exponent">A non-negative integer exponent (<c>A^0 = Identity(n)</c>).</param>
    /// <returns>The min-plus power <c>A^⊗k</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="matrix"/> is not square.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is negative.</exception>
    /// <remarks>
    /// <c>(A^⊗k)[i, j]</c> equals the minimum weight over all walks of length <c>k</c> from <c>j</c> to
    /// <c>i</c> (or <c>ε</c> if none exists). See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2;
    /// Butkovič (2010), Chapter 1.
    /// </remarks>
    public static MinPlusMatrix operator ^(MinPlusMatrix matrix, int exponent)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        return matrix.Power(exponent);
    }

    /// <summary>Computes the non-negative min-plus matrix power <c>A^⊗k</c> by repeated squaring.</summary>
    /// <param name="exponent">A non-negative integer exponent (<c>A^0 = Identity(n)</c>).</param>
    /// <returns>The min-plus power <c>A^⊗k</c>.</returns>
    /// <exception cref="InvalidOperationException">This matrix is not square.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exponent"/> is negative.</exception>
    /// <remarks>
    /// Uses <c>O(log k)</c> matrix multiplications. Under the Baccelli convention, <c>(A^⊗k)[i, j]</c>
    /// is the minimum weight over all walks of length <c>k</c> from <c>j</c> to <c>i</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2; Butkovič (2010), Chapter 1.
    /// </remarks>
    public MinPlusMatrix Power(int exponent)
    {
        if (!IsSquare)
            throw new InvalidOperationException($"Matrix power requires a square matrix (got {Rows}x{Columns}).");
        if (exponent < 0)
            throw new ArgumentOutOfRangeException(nameof(exponent), exponent, "Matrix exponent must be non-negative.");
        if (exponent == 0) return Identity(Rows);
        if (exponent == 1) return this;

        MinPlusMatrix? result = null;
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
    /// Satisfies <c>(A ⊗ B)ᵀ = Bᵀ ⊗ Aᵀ</c> and reverses every arc in the precedence graph.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2.
    /// </remarks>
    public MinPlusMatrix Transpose()
    {
        if (_data.Length == 0) return new MinPlusMatrix(Columns, Rows, Array.Empty<double>(), takeOwnership: true);
        var result = new double[_data.Length];
        for (var r = 0; r < Rows; r++)
        {
            var srcRow = r * Columns;
            for (var c = 0; c < Columns; c++) result[c * Rows + r] = _data[srcRow + c];
        }
        return new MinPlusMatrix(Columns, Rows, result, takeOwnership: true);
    }

    /// <summary>Returns a new matrix identical to this one except at <c>(row, col)</c>.</summary>
    /// <param name="row">The zero-based row index.</param>
    /// <param name="col">The zero-based column index.</param>
    /// <param name="value">The replacement scalar.</param>
    /// <returns>A new <see cref="MinPlusMatrix"/> with <c>result[row, col] == value</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="row"/> is outside <c>[0, Rows - 1]</c> or <paramref name="col"/> is outside <c>[0, Columns - 1]</c>.
    /// </exception>
    /// <remarks>Non-destructive functional update preserving immutability.</remarks>
    public MinPlusMatrix With(int row, int col, MinPlus value)
    {
        if ((uint)row >= (uint)Rows)
            throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be in [0, {Rows - 1}].");
        if ((uint)col >= (uint)Columns)
            throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be in [0, {Columns - 1}].");
        var copy = (double[])_data.Clone();
        copy[row * Columns + col] = value.Value;
        return new MinPlusMatrix(Rows, Columns, copy, takeOwnership: true);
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
    public bool ApproximatelyEquals(MinPlusMatrix? other, double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (other is null || Rows != other.Rows || Columns != other.Columns) return false;
        for (var i = 0; i < _data.Length; i++)
        {
            if (!MaxPlusTolerance.AreCloseUnchecked(_data[i], other._data[i], tolerance)) return false;
        }
        return true;
    }

    /// <summary>Determines exact value equality with another matrix.</summary>
    /// <param name="other">The matrix to compare with.</param>
    /// <returns><see langword="true"/> when both matrices have the same dimensions and identical entries.</returns>
    /// <remarks>Use <see cref="ApproximatelyEquals(MinPlusMatrix?, double)"/> for floating-point tolerances.</remarks>
    public bool Equals(MinPlusMatrix? other)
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
    public override bool Equals(object? obj) => obj is MinPlusMatrix other && Equals(other);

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
    /// <remarks>See <see cref="Equals(MinPlusMatrix?)"/>.</remarks>
    public static bool operator ==(MinPlusMatrix? left, MinPlusMatrix? right)
        => ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    /// <summary>Determines exact value inequality of two matrices.</summary>
    /// <param name="left">The left matrix.</param>
    /// <param name="right">The right matrix.</param>
    /// <returns><see langword="true"/> when the matrices differ.</returns>
    /// <remarks>See <see cref="Equals(MinPlusMatrix?)"/>.</remarks>
    public static bool operator !=(MinPlusMatrix? left, MinPlusMatrix? right) => !(left == right);

    /// <summary>Formats the matrix as <c>"[a00 a01; a10 a11]"</c> with symbolic special elements.</summary>
    /// <returns>A round-trippable text representation accepted by <see cref="Parse(string, IFormatProvider?)"/>.</returns>
    /// <remarks>
    /// The zero element <c>ε = +∞</c> is shown as <c>"ε"</c> and the unit <c>e = 0</c> as <c>"e"</c>.
    /// See <see cref="MaxPlusFormat"/>.
    /// </remarks>
    public override string ToString() => ToString(null, null);

    /// <summary>Formats the matrix as <c>"[a00 a01; a10 a11]"</c> using the supplied scalar format and provider.</summary>
    /// <param name="format">The scalar format string (see <see cref="MinPlus.ToString(string?, IFormatProvider?)"/>).</param>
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
                sb.Append(MaxPlusFormat.FormatScalar(_data[offset + c], double.PositiveInfinity, format, formatProvider));
            }
        }
        sb.Append(']');
        return sb.ToString();
    }

    /// <summary>
    /// Computes the Kleene star <c>A* = E ⊕ A ⊕ A^⊗2 ⊕ …</c> of this square matrix using the
    /// <c>O(n³)</c> min-plus Floyd–Warshall algorithm (all-pairs shortest paths).
    /// </summary>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for negative-circuit detection. A circuit whose total weight
    /// is below <c>-tolerance</c> is treated as strictly negative and causes an exception; tiny
    /// negative residuals in <c>[-tolerance, 0)</c> on the diagonal are clamped to <c>e = 0</c>.
    /// </param>
    /// <returns>
    /// The Kleene star matrix <c>A*</c>, satisfying <c>A* = E ⊕ A ⊗ A* = E ⊕ A* ⊗ A</c>.
    /// For a <c>0×0</c> matrix, returns the <c>0×0</c> matrix.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <exception cref="InvalidOperationException">
    /// This matrix is not square, contains a <see cref="MinPlus.Top"/> (<c>−∞</c>) entry, or its
    /// precedence graph contains a circuit of strictly negative weight (below <c>-tolerance</c>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Under the Baccelli convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c> of weight <c>A[i, j]</c>),
    /// the entry <c>A*[i, j]</c> equals the minimum weight over all walks of length <c>≥ 0</c> from
    /// node <c>j</c> to node <c>i</c> (with <c>A*[i, i] = e = 0</c> and <c>A*[i, j] = ε</c> when
    /// <c>i</c> is unreachable from <c>j</c>). When there is no negative circuit, the series converges
    /// in at most <c>n − 1</c> powers.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Sections 3.2 and 4.2; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
    /// Princeton University Press, Chapter 1; Butkovič (2010), <i>Max-linear Systems: Theory and
    /// Algorithms</i>, Springer, Chapter 1.
    /// </para>
    /// </remarks>
    public MinPlusMatrix Star(double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (!TryComputeStarData(tolerance, out var data, out var failureReason))
            throw new InvalidOperationException(failureReason);

        var n = Rows;
        for (var i = 0; i < n; i++)
        {
            var diagIdx = i * n + i;
            if (data[diagIdx] > 0.0) data[diagIdx] = 0.0;
        }
        return new MinPlusMatrix(n, n, data, takeOwnership: true);
    }

    /// <summary>
    /// Attempts to compute the Kleene star <c>A*</c> of this matrix without throwing when the matrix
    /// is non-square, contains <see cref="MinPlus.Top"/>, or has a negative-weight circuit.
    /// </summary>
    /// <param name="star">
    /// When this method returns <see langword="true"/>, receives the Kleene star matrix <c>A*</c>;
    /// otherwise <see langword="null"/>.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for negative-circuit detection (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> if this matrix is square, contains no <see cref="MinPlus.Top"/> entries,
    /// and its precedence graph has no circuit of weight below <c>-tolerance</c>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative, NaN or infinite.</exception>
    /// <remarks>
    /// Under the Baccelli convention, <c>A*[i, j]</c> is the minimum weight of walks of length <c>≥ 0</c>
    /// from <c>j</c> to <c>i</c>. See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2;
    /// Butkovič (2010), Chapter 1.
    /// </remarks>
    public bool TryStar([NotNullWhen(true)] out MinPlusMatrix? star, double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (!TryComputeStarData(tolerance, out var data, out _))
        {
            star = null;
            return false;
        }

        var n = Rows;
        for (var i = 0; i < n; i++)
        {
            var diagIdx = i * n + i;
            if (data[diagIdx] > 0.0) data[diagIdx] = 0.0;
        }
        star = new MinPlusMatrix(n, n, data, takeOwnership: true);
        return true;
    }

    /// <summary>
    /// Computes the row-major carrier array of the Kleene star via min-plus Floyd–Warshall, detecting
    /// negative circuits. Mirrors the max-plus Kleene closure with the order reversed.
    /// </summary>
    /// <param name="tolerance">A validated finite non-negative tolerance.</param>
    /// <param name="star">Receives the carrier array on success, or <see langword="null"/> on failure.</param>
    /// <param name="failureReason">Receives a diagnostic message on failure.</param>
    /// <returns>Whether the star exists as a finite-or-<c>ε</c> matrix.</returns>
    private bool TryComputeStarData(
        double tolerance,
        [NotNullWhen(true)] out double[]? star,
        [NotNullWhen(false)] out string? failureReason)
    {
        if (!IsSquare)
        {
            star = null;
            failureReason = $"Kleene closure requires a square matrix (got {Rows}x{Columns}).";
            return false;
        }

        var n = Rows;
        if (n == 0)
        {
            star = Array.Empty<double>();
            failureReason = null;
            return true;
        }

        for (var idx = 0; idx < _data.Length; idx++)
        {
            if (double.IsNegativeInfinity(_data[idx]))
            {
                star = null;
                failureReason = "Kleene closure is undefined when the matrix contains a Top (−∞) entry.";
                return false;
            }
        }

        var p = (double[])_data.Clone();

        for (var k = 0; k < n; k++)
        {
            var kRow = k * n;
            var pkk = p[kRow + k];
            if (double.IsNegativeInfinity(pkk) || pkk < -tolerance)
            {
                star = null;
                failureReason = $"Matrix precedence graph contains a negative-weight circuit through node {k} (weight {pkk}).";
                return false;
            }

            // Clamp tiny negative rounding residuals within tolerance to 0 so in-place relaxation
            // preserves the invariant P[k, k] >= 0 and cannot amplify floating-point noise.
            if (pkk < 0.0)
            {
                p[kRow + k] = 0.0;
            }

            for (var i = 0; i < n; i++)
            {
                var iRow = i * n;
                var pik = p[iRow + k];
                if (double.IsPositiveInfinity(pik)) continue;

                for (var j = 0; j < n; j++)
                {
                    var pkj = p[kRow + j];
                    if (double.IsPositiveInfinity(pkj)) continue;

                    var cand = pik + pkj;
                    if (cand == 0.0) cand = 0.0;
                    if (cand < p[iRow + j])
                    {
                        p[iRow + j] = cand;
                    }
                }
            }
        }

        for (var i = 0; i < n; i++)
        {
            var diagIdx = i * n + i;
            var pii = p[diagIdx];
            if (double.IsNegativeInfinity(pii) || pii < -tolerance)
            {
                star = null;
                failureReason = $"Matrix precedence graph contains a negative-weight circuit through node {i} (weight {pii}).";
                return false;
            }

            if (pii < 0.0)
            {
                p[diagIdx] = 0.0;
            }
        }

        star = p;
        failureReason = null;
        return true;
    }

    /// <summary>
    /// Converts a <see cref="MaxPlusMatrix"/> into its <see cref="MinPlusMatrix"/> dual by negating
    /// every entry (<c>x ↦ −x</c>). The transpose is <b>not</b> applied.
    /// </summary>
    /// <param name="matrix">The max-plus matrix.</param>
    /// <returns>The dual min-plus matrix with <c>result[i, j] = -matrix[i, j]</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>
    /// Maps <c>ε = −∞</c> to <c>ε = +∞</c>, <c>e = 0</c> to <c>e = 0</c> and <c>⊤ = +∞</c> to
    /// <c>⊤ = −∞</c>, and intertwines the two semirings:
    /// <c>(MinPlusMatrix)(A ⊕ B) = (MinPlusMatrix)A ⊕ (MinPlusMatrix)B</c> and likewise for <c>⊗</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2; Cuninghame-Green (1979),
    /// <i>Minimax Algebra</i>, Chapter 1.
    /// </remarks>
    public static explicit operator MinPlusMatrix(MaxPlusMatrix matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        var src = matrix._data;
        var data = new double[src.Length];
        for (var i = 0; i < src.Length; i++)
        {
            var v = -src[i];
            data[i] = v == 0.0 ? 0.0 : v;
        }
        return new MinPlusMatrix(matrix.Rows, matrix.Columns, data, takeOwnership: true);
    }

    /// <summary>
    /// Converts a <see cref="MinPlusMatrix"/> into its <see cref="MaxPlusMatrix"/> dual by negating
    /// every entry (<c>x ↦ −x</c>). The transpose is <b>not</b> applied.
    /// </summary>
    /// <param name="matrix">The min-plus matrix.</param>
    /// <returns>The dual max-plus matrix with <c>result[i, j] = -matrix[i, j]</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <remarks>
    /// Inverse of <see cref="op_Explicit(MaxPlusMatrix)"/>; the round trip is the identity.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 3.2 and 4.2; Cuninghame-Green (1979),
    /// <i>Minimax Algebra</i>, Chapter 1.
    /// </remarks>
    public static explicit operator MaxPlusMatrix(MinPlusMatrix matrix)
    {
        if (matrix is null) throw new ArgumentNullException(nameof(matrix));
        var src = matrix._data;
        var data = new double[src.Length];
        for (var i = 0; i < src.Length; i++)
        {
            var v = -src[i];
            data[i] = v == 0.0 ? 0.0 : v;
        }
        return new MaxPlusMatrix(matrix.Rows, matrix.Columns, data, takeOwnership: true);
    }
}
