using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.MaxPlus;

/// <summary>
/// A place of a <see cref="TimedEventGraph"/>: an arc from transition <paramref name="From"/> to
/// transition <paramref name="To"/> with a holding time and an initial marking.
/// </summary>
/// <param name="Name">The place name (unique within the graph).</param>
/// <param name="From">The name of its unique upstream transition (an internal transition or an input).</param>
/// <param name="To">The name of its unique downstream (internal) transition.</param>
/// <param name="HoldingTime">The minimal time a token must stay in the place before it enables
/// <paramref name="To"/> (finite, non-negative).</param>
/// <param name="InitialTokens">The number of tokens initially in the place (non-negative).</param>
/// <remarks>
/// In an event graph every place has exactly one input and one output transition, so a place is fully
/// described by this record; this keeps the model easy to obtain from any Petri-net representation
/// (map each place with one pre- and one post-transition to a <see cref="TegPlace"/>). Firing times of
/// transitions can be modelled as holding times of their output places. See Baccelli, Cohen, Olsder and
/// Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley, Sections 2.3 and 2.5; Murata (1989),
/// "Petri nets: properties, analysis and applications", <i>Proceedings of the IEEE</i> 77(4).
/// </remarks>
public sealed record TegPlace(string Name, string From, string To, double HoldingTime, int InitialTokens);

/// <summary>
/// A timed event graph (a timed Petri net in which every place has exactly one upstream and one
/// downstream transition), with optional external input transitions and observed output transitions.
/// Its dater equations are max-plus linear.
/// </summary>
/// <remarks>
/// <para>
/// With <c>x_i(k)</c> the date of the <c>k</c>-th firing of internal transition <c>i</c> (<c>k ≥ 1</c>)
/// and <c>u_j(k)</c> that of input transition <c>j</c>, earliest firing gives
/// <c>x_i(k) = ⊕_(p : j → i) h_p ⊗ x_j(k − m_p)</c> (and the same with <c>u_j</c> for input places),
/// where <c>h_p</c> is the holding time and <c>m_p</c> the initial marking of place <c>p</c>; terms with
/// <c>k − m_p ≤ 0</c> refer to the initial condition (the dates <c>x(0), x(−1), …</c> at which the initial
/// tokens entered their places; <c>ε</c> means they are available from the start). Grouping by marking gives
/// <c>x(k) = ⊕_(m = 0)^M A_m ⊗ x(k − m) ⊕ ⊕_(m = 0)^M B_m ⊗ u(k − m)</c>
/// (<see cref="ImplicitMatrices"/> and <see cref="InputMatrices"/>), and eliminating the implicit term
/// with <c>A_0*</c> yields a first-order system (<see cref="ToFirstOrderSystem"/>).
/// </para>
/// <para>
/// Matrix convention (Baccelli et al.): entry <c>A_m[i, j]</c> is the maximal holding time of the places
/// from transition <c>j</c> to transition <c>i</c> holding <c>m</c> tokens (arc <c>j → i</c>). Transition
/// <c>i</c> is row/column <c>i</c> in the order of <see cref="Transitions"/>.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), Chapter 2 (Sections 2.5.2–2.5.3) and Section 3.7;
/// Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton University Press,
/// Chapter 7; Cohen, Moller, Quadrat and Viot (1989), <i>Proceedings of the IEEE</i> 77(1).
/// </para>
/// </remarks>
public sealed class TimedEventGraph
{
    private readonly Dictionary<string, int> _transitionIndex;
    private readonly Dictionary<string, int> _inputIndex;

    /// <summary>
    /// Creates a timed event graph.
    /// </summary>
    /// <param name="transitions">The internal transitions (unique names).</param>
    /// <param name="places">The places; <see cref="TegPlace.From"/> must be an internal transition or an
    /// input, <see cref="TegPlace.To"/> an internal transition.</param>
    /// <param name="inputs">Optional external input (source) transitions, disjoint from <paramref name="transitions"/>.</param>
    /// <param name="outputs">Optional observed internal transitions (default: none).</param>
    /// <exception cref="ArgumentNullException"><paramref name="transitions"/> or <paramref name="places"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Duplicate or unknown names, a place into an input transition, a negative or non-finite holding time,
    /// or a negative number of tokens.
    /// </exception>
    /// <remarks>See Baccelli et al. (1992), Section 2.5; Heidergott et al. (2006), Chapter 7.</remarks>
    public TimedEventGraph(IEnumerable<string> transitions, IEnumerable<TegPlace> places,
        IEnumerable<string>? inputs = null, IEnumerable<string>? outputs = null)
    {
        if (transitions is null) throw new ArgumentNullException(nameof(transitions));
        if (places is null) throw new ArgumentNullException(nameof(places));
        Transitions = transitions.ToArray();
        Inputs = (inputs ?? Array.Empty<string>()).ToArray();
        Outputs = (outputs ?? Array.Empty<string>()).ToArray();
        Places = places.ToArray();

        _transitionIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < Transitions.Count; i++)
        {
            var t = Transitions[i] ?? throw new ArgumentException("Transition names must not be null.", nameof(transitions));
            if (_transitionIndex.ContainsKey(t)) throw new ArgumentException($"Duplicate transition '{t}'.", nameof(transitions));
            _transitionIndex[t] = i;
        }
        _inputIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < Inputs.Count; i++)
        {
            var u = Inputs[i] ?? throw new ArgumentException("Input names must not be null.", nameof(inputs));
            if (_inputIndex.ContainsKey(u) || _transitionIndex.ContainsKey(u))
                throw new ArgumentException($"Input '{u}' is duplicated or also an internal transition.", nameof(inputs));
            _inputIndex[u] = i;
        }
        foreach (var o in Outputs)
            if (o is null || !_transitionIndex.ContainsKey(o))
                throw new ArgumentException($"Output '{o}' is not an internal transition.", nameof(outputs));

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in Places)
        {
            if (p is null) throw new ArgumentException("Places must not be null.", nameof(places));
            if (p.Name is null || !names.Add(p.Name)) throw new ArgumentException($"Duplicate or null place name '{p.Name}'.", nameof(places));
            if (p.From is null || (!_transitionIndex.ContainsKey(p.From) && !_inputIndex.ContainsKey(p.From)))
                throw new ArgumentException($"Place '{p.Name}': unknown upstream transition '{p.From}'.", nameof(places));
            if (p.To is null || !_transitionIndex.ContainsKey(p.To))
                throw new ArgumentException($"Place '{p.Name}': downstream '{p.To}' must be an internal transition.", nameof(places));
            if (double.IsNaN(p.HoldingTime) || double.IsInfinity(p.HoldingTime) || p.HoldingTime < 0)
                throw new ArgumentException($"Place '{p.Name}': holding time must be finite and non-negative.", nameof(places));
            if (p.InitialTokens < 0)
                throw new ArgumentException($"Place '{p.Name}': initial tokens must be non-negative.", nameof(places));
        }
        MaxInitialTokens = Places.Count == 0 ? 0 : Places.Max(p => p.InitialTokens);
    }

    /// <summary>The internal transitions, in matrix row/column order.</summary>
    /// <remarks>See Baccelli et al. (1992), Section 2.5.</remarks>
    public IReadOnlyList<string> Transitions { get; }

    /// <summary>The places of the graph.</summary>
    /// <remarks>See Baccelli et al. (1992), Section 2.5.</remarks>
    public IReadOnlyList<TegPlace> Places { get; }

    /// <summary>The external input transitions, in input-vector order.</summary>
    /// <remarks>See Baccelli et al. (1992), Section 2.5.3.</remarks>
    public IReadOnlyList<string> Inputs { get; }

    /// <summary>The observed (output) transitions, in output-vector order.</summary>
    /// <remarks>See Baccelli et al. (1992), Section 2.5.3.</remarks>
    public IReadOnlyList<string> Outputs { get; }

    /// <summary>The maximal initial marking <c>M</c> of a place (the order of the implicit recurrence).</summary>
    /// <remarks>See Baccelli et al. (1992), Section 2.5.2.</remarks>
    public int MaxInitialTokens { get; }

    /// <summary>
    /// The matrices <c>A_0, …, A_M</c> of the implicit dater equation
    /// <c>x(k) = ⊕_m A_m ⊗ x(k − m) ⊕ …</c>, with <c>M = </c><see cref="MaxInitialTokens"/>.
    /// </summary>
    /// <returns>A list of <c>M + 1</c> square matrices over the internal transitions.</returns>
    /// <remarks>
    /// <c>A_m[i, j]</c> is the maximum holding time over places from <c>j</c> to <c>i</c> with <c>m</c>
    /// initial tokens, or <c>ε</c> if there is none (Baccelli convention, arc <c>j → i</c>). See Baccelli et
    /// al. (1992), Section 2.5.2; Heidergott et al. (2006), Chapter 7.
    /// </remarks>
    public IReadOnlyList<MaxPlusMatrix> ImplicitMatrices() => Build(internalSources: true);

    /// <summary>
    /// The matrices <c>B_0, …, B_M</c> of the input terms <c>⊕_m B_m ⊗ u(k − m)</c> of the dater equation.
    /// </summary>
    /// <returns>A list of <c>M + 1</c> matrices of size (internal transitions) × (inputs).</returns>
    /// <remarks>
    /// <c>B_m[i, j]</c> is the maximum holding time over places from input <c>j</c> to transition <c>i</c>
    /// with <c>m</c> initial tokens. See Baccelli et al. (1992), Section 2.5.3.
    /// </remarks>
    public IReadOnlyList<MaxPlusMatrix> InputMatrices() => Build(internalSources: false);

    /// <summary>
    /// The output matrix <c>C</c> selecting the observed transitions: <c>y(k) = C ⊗ x(k)</c>.
    /// </summary>
    /// <returns>A (outputs) × (internal transitions) matrix with <c>e</c> at the observed transitions.</returns>
    /// <remarks>See Baccelli et al. (1992), Section 2.5.3.</remarks>
    public MaxPlusMatrix OutputMatrix()
    {
        var n = Transitions.Count;
        var data = new double[checked(Outputs.Count * n)];
        Array.Fill(data, double.NegativeInfinity);
        for (var l = 0; l < Outputs.Count; l++)
            data[l * n + _transitionIndex[Outputs[l]]] = 0.0;
        return new MaxPlusMatrix(Outputs.Count, n, data, takeOwnership: true);
    }

    private List<MaxPlusMatrix> Build(bool internalSources)
    {
        var n = Transitions.Count;
        var cols = internalSources ? n : Inputs.Count;
        var data = new double[MaxInitialTokens + 1][];
        for (var m = 0; m <= MaxInitialTokens; m++)
        {
            data[m] = new double[n * cols];
            for (var t = 0; t < data[m].Length; t++) data[m][t] = double.NegativeInfinity;
        }
        foreach (var p in Places)
        {
            int j;
            if (internalSources) { if (!_transitionIndex.TryGetValue(p.From, out j)) continue; }
            else { if (!_inputIndex.TryGetValue(p.From, out j)) continue; }
            var i = _transitionIndex[p.To];
            ref var cell = ref data[p.InitialTokens][i * cols + j];
            if (p.HoldingTime > cell) cell = p.HoldingTime == 0.0 ? 0.0 : p.HoldingTime;
        }
        return data.Select(d => new MaxPlusMatrix(n, cols, d, takeOwnership: true)).ToList();
    }

    /// <summary>
    /// Whether the event graph is live: every circuit holds at least one token, equivalently the
    /// sub-graph of places without initial tokens is acyclic (so <c>A_0</c> is nilpotent).
    /// </summary>
    /// <remarks>
    /// Liveness of event graphs (Commoner, Holt, Even and Pnueli 1971). Input transitions cannot lie on a
    /// circuit, so only internal transitions matter. See Baccelli et al. (1992), Theorem 2.38; Murata (1989),
    /// Section VI; Heidergott et al. (2006), Chapter 7.
    /// </remarks>
    public bool IsLive
    {
        get
        {
            // Kahn's algorithm on A_0 only. Neither delays nor positive markings
            // affect this graph; parallel places contribute separate edges.
            var n = Transitions.Count;
            var outgoing = new List<int>?[n];
            var indegree = new int[n];
            foreach (var place in Places)
            {
                if (place.InitialTokens != 0 || !_transitionIndex.TryGetValue(place.From, out var from))
                    continue;
                var to = _transitionIndex[place.To];
                (outgoing[from] ??= new List<int>()).Add(to);
                indegree[to]++;
            }

            var queue = new int[n];
            var tail = 0;
            for (var i = 0; i < n; i++)
                if (indegree[i] == 0) queue[tail++] = i;

            for (var head = 0; head < tail; head++)
            {
                if (outgoing[queue[head]] is not { } edges) continue;
                foreach (var to in edges)
                    if (--indegree[to] == 0) queue[tail++] = to;
            }
            return tail == n;
        }
    }

    /// <summary>
    /// Converts the dater equations into a first-order max-plus linear system
    /// <c>X(k + 1) = Â ⊗ X(k) ⊕ B̂ ⊗ w(k)</c>, <c>y(k) = Ĉ ⊗ X(k)</c>.
    /// </summary>
    /// <returns>
    /// The augmented system. With <c>n</c> internal transitions, <c>p</c> inputs and
    /// <c>M' = max(1, M)</c>, the state is
    /// <c>X(k) = (x(k), x(k − 1), …, x(k − M' + 1), u(k), u(k − 1), …, u(k − M' + 1))</c>
    /// (the input blocks are present only when <c>p &gt; 0</c>), the system input is
    /// <c>w(k) = u(k + 1)</c>, and the output is <c>y(k) = C x(k)</c>. Hence the first <c>n</c> state
    /// components after <c>k</c> steps from <c>X(0)</c> are the dates of the <c>k</c>-th firings.
/// <c>X(0)</c> holds the initial condition: <c>X(0) = ε</c> means every initial token is available from
/// the start, and <c>e</c> (zero) on a block <c>x(1 − m)</c> means the tokens counted by <c>m</c> entered
/// their places at time 0 and must still respect their holding times.
/// </returns>
    /// <exception cref="InvalidOperationException">The graph is not live (<see cref="IsLive"/> is false).</exception>
    /// <remarks>
    /// <para>
    /// Since <c>A_0</c> is nilpotent for a live graph, <c>A_0* = E ⊕ A_0 ⊕ … ⊕ A_0^(n − 1)</c> and
    /// <c>x(k) = ⊕_(m ≥ 1) A_0* A_m x(k − m) ⊕ ⊕_(m ≥ 0) A_0* B_m u(k − m)</c>; stacking the delayed
    /// vectors gives the companion form returned here. The eigenvalue of <c>Â</c> is the cycle time of the
    /// graph (<see cref="CycleTime"/>).
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 2.5.2–2.5.3 and 3.7; Heidergott,
    /// Olsder and van der Woude (2006), Chapter 7.
    /// </para>
    /// </remarks>
    public MaxPlusLinearSystem ToFirstOrderSystem()
    {
        if (!IsLive) throw new InvalidOperationException("The timed event graph is not live: some circuit has no token.");
        var aMats = ImplicitMatrices();
        var bMats = InputMatrices();
        var n = Transitions.Count;
        var p = Inputs.Count;
        var mm = Math.Max(1, MaxInitialTokens);
        var star = aMats[0].Star();
        var size = n * mm + (p > 0 ? p * mm : 0);
        var uOff = n * mm;

        var blocks = new List<(MaxPlusMatrix, int, int)>();
        for (var m = 1; m <= MaxInitialTokens; m++)
            blocks.Add((star * aMats[m], 0, (m - 1) * n));
        for (var b = 1; b < mm; b++)
            blocks.Add((MaxPlusMatrix.Identity(n), b * n, (b - 1) * n));
        if (p > 0)
        {
            for (var m = 1; m <= MaxInitialTokens; m++)
                blocks.Add((star * bMats[m], 0, uOff + (m - 1) * p));
            for (var b = 1; b < mm; b++)
                blocks.Add((MaxPlusMatrix.Identity(p), uOff + b * p, uOff + (b - 1) * p));
        }
        var a = MaxPlusLinearSystem.Blocks(size, size, blocks.ToArray());
        var bHat = p > 0
            ? MaxPlusLinearSystem.Blocks(size, p, (star * bMats[0], 0, 0), (MaxPlusMatrix.Identity(p), uOff, 0))
            : new MaxPlusMatrix(size, 0);
        var c = MaxPlusLinearSystem.Blocks(Outputs.Count, size, (OutputMatrix(), 0, 0));
        return new MaxPlusLinearSystem(a, bHat, c);
    }

    /// <summary>
    /// The cycle time of the autonomous graph: the maximum over all circuits of
    /// (total holding time) / (total number of initial tokens), i.e. the max-plus eigenvalue of the
    /// first-order state matrix. Returns <c>ε</c> when the graph has no circuit.
    /// </summary>
    /// <returns>The cycle time <c>λ</c> (asymptotic time between successive firings of the slowest part).</returns>
    /// <exception cref="InvalidOperationException">The graph is not live.</exception>
    /// <remarks>
    /// Computed with Karp's algorithm on the companion matrix of <see cref="ToFirstOrderSystem"/>. For a
    /// strongly connected live graph every transition fires asymptotically once every <c>λ</c> time units.
    /// See Baccelli et al. (1992), Theorem 3.28 and Section 3.7; Heidergott et al. (2006), Chapters 3 and 7;
    /// Karp (1978), "A characterization of the minimum cycle mean in a digraph", <i>Discrete Mathematics</i> 23.
    /// </remarks>
    public MaxPlus CycleTime() => Spectral.KarpEigenvalue(ToFirstOrderSystem().A);
}
