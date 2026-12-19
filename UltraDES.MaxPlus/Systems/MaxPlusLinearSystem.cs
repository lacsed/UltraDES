using System;
using System.Collections.Generic;

namespace UltraDES.MaxPlus;

/// <summary>
/// A max-plus linear time-invariant system in state-space form
/// <c>x(k + 1) = A ⊗ x(k) ⊕ B ⊗ u(k)</c>, <c>y(k) = C ⊗ x(k)</c>.
/// </summary>
/// <param name="A">The <c>n × n</c> state matrix.</param>
/// <param name="B">The <c>n × p</c> input matrix.</param>
/// <param name="C">The <c>q × n</c> output matrix.</param>
/// <remarks>
/// <para>
/// In a timed discrete-event interpretation, <c>x_i(k)</c> is the date of the <c>k</c>-th occurrence of
/// internal event <c>i</c>, <c>u_j(k)</c> the date at which external input <c>j</c> is made available
/// for the <c>(k + 1)</c>-th occurrence, and <c>y_l(k)</c> the date of the <c>k</c>-th output. The
/// entry <c>A[i, j]</c> is the minimal delay between <c>x_j(k)</c> and <c>x_i(k + 1)</c> (Baccelli
/// convention: arc <c>j → i</c> in the precedence graph).
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Chapter 5 (Sections 5.2 and 5.6); Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
/// Princeton University Press, Chapters 5 and 11; Cohen, Moller, Quadrat and Viot (1989),
/// "Algebraic tools for the performance evaluation of discrete event systems", <i>Proceedings of the
/// IEEE</i> 77(1).
/// </para>
/// </remarks>
public sealed record MaxPlusLinearSystem(MaxPlusMatrix A, MaxPlusMatrix B, MaxPlusMatrix C)
{
    private readonly MaxPlusMatrix _a = Validate(A, B, C);
    private readonly MaxPlusMatrix _b = B;
    private readonly MaxPlusMatrix _c = C;

    /// <summary>The <c>n × n</c> state matrix (validated: square, no <c>⊤</c> entries).</summary>
    /// <remarks>See Baccelli et al. (1992), Section 5.2.</remarks>
    public MaxPlusMatrix A
    {
        get => _a;
        init => _a = Validate(value, _b, _c);
    }

    /// <summary>The <c>n × p</c> input matrix.</summary>
    public MaxPlusMatrix B
    {
        get => _b;
        init
        {
            Validate(_a, value, _c);
            _b = value;
        }
    }

    /// <summary>The <c>q × n</c> output matrix.</summary>
    public MaxPlusMatrix C
    {
        get => _c;
        init
        {
            Validate(_a, _b, value);
            _c = value;
        }
    }

    /// <summary>Number of state components <c>n</c>.</summary>
    /// <remarks>See Baccelli et al. (1992), Section 5.2.</remarks>
    public int StateCount => A.Rows;

    /// <summary>Number of inputs <c>p</c> (columns of <see cref="B"/>).</summary>
    /// <remarks>See Baccelli et al. (1992), Section 5.2.</remarks>
    public int InputCount => B.Columns;

    /// <summary>Number of outputs <c>q</c> (rows of <see cref="C"/>).</summary>
    /// <remarks>See Baccelli et al. (1992), Section 5.2.</remarks>
    public int OutputCount => C.Rows;

    private static MaxPlusMatrix Validate(MaxPlusMatrix a, MaxPlusMatrix b, MaxPlusMatrix c)
    {
        if (a is null) throw new ArgumentNullException(nameof(A));
        if (b is null) throw new ArgumentNullException(nameof(B));
        if (c is null) throw new ArgumentNullException(nameof(C));
        if (!a.IsSquare) throw new ArgumentException("The state matrix A must be square.", nameof(A));
        if (b.Rows != a.Rows) throw new ArgumentException($"B must have {a.Rows} rows (it has {b.Rows}).", nameof(B));
        if (c.Columns != a.Rows) throw new ArgumentException($"C must have {a.Rows} columns (it has {c.Columns}).", nameof(C));
        foreach (var m in new[] { a, b, c })
            foreach (var v in m._data)
                if (double.IsPositiveInfinity(v))
                    throw new ArgumentException("System matrices must not contain ⊤ (+∞) entries.");
        return a;
    }

    /// <summary>
    /// Simulates the system from the initial state <c>x(0)</c> under the input sequence
    /// <c>u(0), u(1), …, u(N − 1)</c>.
    /// </summary>
    /// <param name="initialState">The initial state <c>x(0)</c> (length <see cref="StateCount"/>).</param>
    /// <param name="inputs">The inputs <c>u(0), …, u(N − 1)</c>, each of length <see cref="InputCount"/>.</param>
    /// <returns>
    /// The <c>N + 1</c> pairs <c>(x(k), y(k))</c> for <c>k = 0, …, N</c>, with <c>y(k) = C ⊗ x(k)</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A vector has the wrong length.</exception>
    /// <remarks>
    /// Direct evaluation of the recurrence, <c>O(N (n² + n p + q n))</c>. See Baccelli et al. (1992),
    /// Section 5.2; Heidergott et al. (2006), Chapter 5.
    /// </remarks>
    public IReadOnlyList<(MaxPlusVector X, MaxPlusVector Y)> Simulate(MaxPlusVector initialState, IEnumerable<MaxPlusVector> inputs)
    {
        if (initialState is null) throw new ArgumentNullException(nameof(initialState));
        if (inputs is null) throw new ArgumentNullException(nameof(inputs));
        if (initialState.Length != StateCount)
            throw new ArgumentException($"The initial state must have length {StateCount}.", nameof(initialState));
        var x = initialState;
        var result = new List<(MaxPlusVector, MaxPlusVector)> { (x, C * x) };
        foreach (var u in inputs)
        {
            if (u is null) throw new ArgumentNullException(nameof(inputs), "An input vector is null.");
            if (u.Length != InputCount)
                throw new ArgumentException($"Every input must have length {InputCount}.", nameof(inputs));
            x = A * x + B * u;
            result.Add((x, C * x));
        }
        return result;
    }

    /// <summary>
    /// Computes the first <paramref name="horizon"/> Markov parameters (impulse response matrices)
    /// <c>H_m = C ⊗ A^m ⊗ B</c>, <c>m = 0, …, horizon − 1</c>.
    /// </summary>
    /// <param name="horizon">The number of Markov parameters to compute (non-negative).</param>
    /// <returns>
    /// The list <c>H_0, …, H_(horizon − 1)</c>. With <c>x(0) = ε</c> the input–output map is the
    /// max-plus convolution <c>y(k) = ⊕_(j = 0)^(k − 1) H_(k − 1 − j) ⊗ u(j)</c>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="horizon"/> is negative.</exception>
    /// <remarks>
    /// The <c>q × p</c> entry <c>H_m[l, j]</c> is the response of output <c>l</c> to an impulse
    /// (<c>e</c> at one step, <c>ε</c> elsewhere) on input <c>j</c>, <c>m + 1</c> steps later. See
    /// Baccelli et al. (1992), Section 5.2 (transfer functions and impulse responses); Heidergott et al.
    /// (2006), Chapter 11.
    /// </remarks>
    public IReadOnlyList<MaxPlusMatrix> ImpulseResponse(int horizon)
    {
        if (horizon < 0) throw new ArgumentOutOfRangeException(nameof(horizon));
        var list = new List<MaxPlusMatrix>(horizon);
        var akb = B;
        for (var m = 0; m < horizon; m++)
        {
            list.Add(C * akb);
            akb = A * akb;
        }
        return list;
    }

    /// <summary>
    /// Computes the just-in-time (latest) input sequence: the greatest <c>u(0), …, u(N − 1)</c> such
    /// that, starting from <c>x(0) = ε</c>, the outputs satisfy <c>y(k) ≤ z(k)</c> for <c>k = 1, …, N</c>.
    /// </summary>
    /// <param name="desiredOutputs">
    /// The due dates <c>z(1), …, z(N)</c> (element <c>k − 1</c> bounds <c>y(k)</c>), each of length
    /// <see cref="OutputCount"/>. Use <c>⊤</c> for an unconstrained output.
    /// </param>
    /// <returns>
    /// The greatest inputs <c>u(0), …, u(N − 1)</c>. An entry equal to <c>⊤</c> means the corresponding
    /// input does not influence any constrained output and can be delayed indefinitely.
    /// </returns>
    /// <exception cref="ArgumentNullException">The argument or one of its vectors is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A due-date vector has the wrong length.</exception>
    /// <remarks>
    /// <para>
    /// The map <c>u ↦ y</c> is residuated (it is max-plus linear), so the greatest admissible input
    /// exists and is obtained by the backward co-state recursion
    /// <c>ξ(N) = C \ z(N)</c>, <c>ξ(k) = (C \ z(k)) ∧ (A \ ξ(k + 1))</c>, <c>u(k) = B \ ξ(k + 1)</c>,
    /// where <c>M \ v</c> is the left residual (greatest <c>w</c> with <c>M ⊗ w ≤ v</c>) and <c>∧</c> is
    /// the entrywise minimum. It equals the residuation of the block lower-triangular Toeplitz matrix of
    /// Markov parameters, but costs only <c>O(N n (n + p + q))</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 5.6 (optimal control, just-in-time);
    /// Cohen, Moller, Quadrat and Viot (1989); Heidergott et al. (2006), Chapter 11; Cuninghame-Green
    /// (1979), <i>Minimax Algebra</i>, Springer (residuation of max-linear maps).
    /// </para>
    /// </remarks>
    public IReadOnlyList<MaxPlusVector> JustInTimeInput(IReadOnlyList<MaxPlusVector> desiredOutputs)
    {
        if (desiredOutputs is null) throw new ArgumentNullException(nameof(desiredOutputs));
        var n = desiredOutputs.Count;
        var inputs = new MaxPlusVector[n];
        if (n == 0) return inputs;
        MaxPlusVector? xi = null;
        for (var k = n; k >= 1; k--)
        {
            var z = desiredOutputs[k - 1] ?? throw new ArgumentNullException(nameof(desiredOutputs), "A due-date vector is null.");
            if (z.Length != OutputCount)
                throw new ArgumentException($"Every due-date vector must have length {OutputCount}.", nameof(desiredOutputs));
            var bound = C.GreatestSubsolution(z);
            if (xi is not null)
                bound = Min(bound, A.GreatestSubsolution(xi));
            xi = bound;
            inputs[k - 1] = B.GreatestSubsolution(xi);
        }
        return inputs;
    }

    private static MaxPlusVector Min(MaxPlusVector a, MaxPlusVector b)
    {
        var d = new double[a.Length];
        for (var i = 0; i < d.Length; i++) d[i] = Math.Min(a._data[i], b._data[i]);
        return new MaxPlusVector(d, takeOwnership: true);
    }

    /// <summary>
    /// Series (cascade) connection: the output of this system feeds the input of <paramref name="next"/>.
    /// </summary>
    /// <param name="next">The downstream system; its <see cref="InputCount"/> must equal this <see cref="OutputCount"/>.</param>
    /// <returns>
    /// The system with state <c>(x₁, x₂)</c>, <c>A = [A₁ ε; B₂C₁ A₂]</c>, <c>B = [B₁; ε]</c>,
    /// <c>C = [ε C₂]</c>, i.e. <c>x₂(k + 1) = A₂ x₂(k) ⊕ B₂ y₁(k)</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="next"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The dimensions do not match.</exception>
    /// <remarks>
    /// Its transfer is the max-plus product of the two transfers delayed by one step (the coupling goes
    /// through <c>y₁(k) = C₁ x₁(k)</c>). See Baccelli et al. (1992), Section 5.2; Heidergott et al.
    /// (2006), Chapter 11.
    /// </remarks>
    public MaxPlusLinearSystem Series(MaxPlusLinearSystem next)
    {
        if (next is null) throw new ArgumentNullException(nameof(next));
        if (next.InputCount != OutputCount)
            throw new ArgumentException("The downstream input count must equal this output count.", nameof(next));
        var n1 = StateCount; var n2 = next.StateCount;
        var a = Blocks(n1 + n2, n1 + n2, (A, 0, 0), (next.A, n1, n1), (next.B * C, n1, 0));
        var b = Blocks(n1 + n2, InputCount, (B, 0, 0));
        var c = Blocks(next.OutputCount, n1 + n2, (next.C, 0, n1));
        return new MaxPlusLinearSystem(a, b, c);
    }

    /// <summary>
    /// Parallel connection: both systems receive the same input and their outputs are combined with ⊕
    /// (the output is available when both have produced it).
    /// </summary>
    /// <param name="other">A system with the same <see cref="InputCount"/> and <see cref="OutputCount"/>.</param>
    /// <returns>The system <c>A = diag(A₁, A₂)</c>, <c>B = [B₁; B₂]</c>, <c>C = [C₁ C₂]</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The dimensions do not match.</exception>
    /// <remarks>
    /// Its transfer is the ⊕ of the two transfers. See Baccelli et al. (1992), Section 5.2; Heidergott
    /// et al. (2006), Chapter 11.
    /// </remarks>
    public MaxPlusLinearSystem Parallel(MaxPlusLinearSystem other)
    {
        if (other is null) throw new ArgumentNullException(nameof(other));
        if (other.InputCount != InputCount || other.OutputCount != OutputCount)
            throw new ArgumentException("Parallel systems must have the same input and output counts.", nameof(other));
        var n1 = StateCount; var n2 = other.StateCount;
        var a = Blocks(n1 + n2, n1 + n2, (A, 0, 0), (other.A, n1, n1));
        var b = Blocks(n1 + n2, InputCount, (B, 0, 0), (other.B, n1, 0));
        var c = Blocks(OutputCount, n1 + n2, (C, 0, 0), (other.C, 0, n1));
        return new MaxPlusLinearSystem(a, b, c);
    }

    /// <summary>
    /// Output feedback <c>u(k) = v(k) ⊕ K ⊗ y(k)</c>, giving
    /// <c>x(k + 1) = (A ⊕ B K C) ⊗ x(k) ⊕ B ⊗ v(k)</c>.
    /// </summary>
    /// <param name="k">The <c>p × q</c> feedback matrix (no <c>⊤</c> entries).</param>
    /// <returns>The closed-loop system with new input <c>v</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="k"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The dimensions of <paramref name="k"/> are not <c>p × q</c>.</exception>
    /// <remarks>
    /// In manufacturing terms the feedback limits work in progress (kanban-like synchronisation), and it
    /// can only slow the system down (the closed-loop eigenvalue is at least that of <c>A</c>). See
    /// Baccelli et al. (1992), Section 5.7; Cohen, Moller, Quadrat and Viot (1989).
    /// </remarks>
    public MaxPlusLinearSystem Feedback(MaxPlusMatrix k)
    {
        if (k is null) throw new ArgumentNullException(nameof(k));
        if (k.Rows != InputCount || k.Columns != OutputCount)
            throw new ArgumentException($"The feedback matrix must be {InputCount} × {OutputCount}.", nameof(k));
        return new MaxPlusLinearSystem(A + B * k * C, B, C);
    }

    internal static MaxPlusMatrix Blocks(int rows, int cols, params (MaxPlusMatrix M, int Row, int Col)[] blocks)
    {
        var d = new double[rows * cols];
#if NET5_0_OR_GREATER
        Array.Fill(d, double.NegativeInfinity);
#else
        for (var i = 0; i < d.Length; i++) d[i] = double.NegativeInfinity;
#endif
        foreach (var (m, r0, c0) in blocks)
            for (var i = 0; i < m.Rows; i++)
                for (var j = 0; j < m.Columns; j++)
                    d[(r0 + i) * cols + c0 + j] = m._data[i * m.Columns + j];
        return new MaxPlusMatrix(rows, cols, d, takeOwnership: true);
    }
}
