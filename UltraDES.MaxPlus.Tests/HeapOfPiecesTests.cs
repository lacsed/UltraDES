using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class HeapOfPiecesTests
{
    private const double NegInf = double.NegativeInfinity;

    private static readonly AbstractEvent A = new Event("a", Controllability.Uncontrollable);
    private static readonly AbstractEvent B = new Event("b", Controllability.Controllable);
    private static readonly AbstractEvent C = new Event("c", Controllability.Uncontrollable);

    private static MaxPlusVector V(params double[] values) => MaxPlusVector.FromValues(values);

    private static HeapModel TwoSlotModel() => new(
        ["r1", "r2"],
        new Dictionary<AbstractEvent, HeapPiece>
        {
            [A] = HeapPiece.Task(1, "r1"),
            [B] = HeapPiece.Task(2, "r1", "r2"),
            [C] = HeapPiece.Task(1, "r2"),
        });

    private static DeterministicFiniteAutomaton OneState(params AbstractEvent[] loops)
    {
        var q0 = new State("q0");
        return new DeterministicFiniteAutomaton(
            loops.Select(e => ((AbstractState)q0, e, (AbstractState)q0)).ToArray(), q0, "one");
    }

    private static DeterministicFiniteAutomaton Dfa(AbstractState initial,
        params (AbstractState, AbstractEvent, AbstractState)[] transitions)
        => new(transitions, initial, "g");

    // (a) Hand-computed two-slot example: a = Task(1, r1), b = Task(2, r1 r2), c = Task(1, r2).
    [Fact]
    public void TwoSlotTasks_MatchHandComputedHeights()
    {
        var model = TwoSlotModel();

        Assert.Equal(MaxPlusMatrix.FromRows(new[] { 1.0, NegInf }, new[] { NegInf, 0.0 }), model.Morphism(A));
        Assert.Equal(MaxPlusMatrix.FromRows(new[] { 2.0, 2.0 }, new[] { 2.0, 2.0 }), model.Morphism(B));
        Assert.Equal(MaxPlusMatrix.FromRows(new[] { 0.0, NegInf }, new[] { NegInf, 1.0 }), model.Morphism(C));

        Assert.Equal(new MaxPlus(0), model.Height([]));
        Assert.Equal(new MaxPlus(1), model.Height([A]));
        Assert.Equal(new MaxPlus(2), model.Height([B]));
        Assert.Equal(new MaxPlus(1), model.Height([C]));
        Assert.Equal(new MaxPlus(3), model.Height([A, B]));   // b waits for a on r1: 1 + 2
        Assert.Equal(new MaxPlus(3), model.Height([B, A]));   // a waits for b on r1: 2 + 1
        Assert.Equal(new MaxPlus(1), model.Height([A, C]));   // disjoint resources, parallel
        Assert.Equal(new MaxPlus(1), model.Height([C, A]));
        Assert.Equal(new MaxPlus(4), model.Height([A, B, C]));
        Assert.Equal(new MaxPlus(3), model.Height([A, C, B]));
        Assert.Equal(new MaxPlus(4), model.Height([B, B]));

        Assert.Equal(V(3, 3), model.UpperContour([A, B]));
        Assert.Equal(V(3, 4), model.UpperContour([A, B, C]));
        Assert.Equal(V(3, 2), model.UpperContour([B, A]));

        // Word morphism: M(ab) = M(b) ⊗ M(a), and x(w) = M(w) ⊗ x(ε).
        Assert.Equal(MaxPlusMatrix.FromRows(new[] { 3.0, 2.0 }, new[] { 3.0, 2.0 }), model.WordMorphism([A, B]));
        Assert.Equal(MaxPlusMatrix.Identity(2), model.WordMorphism([]));
        foreach (var word in new[] { new[] { A }, new[] { A, B, C }, new[] { B, B, A }, new[] { C, A, B } })
            Assert.Equal(model.UpperContour(word), model.WordMorphism(word) * MaxPlusVector.Unit(2));

        // Pieces on disjoint slots commute in the heap monoid.
        Assert.Equal(model.WordMorphism([A, C]), model.WordMorphism([C, A]));

        // Non-default initial contour: r1 already busy until time 5.
        var x0 = V(5, 0);
        Assert.Equal(new MaxPlus(6), model.Height([A], x0));
        Assert.Equal(new MaxPlus(5), model.Height([C], x0));
        Assert.Equal(new MaxPlus(7), model.Height([B], x0));
        Assert.Equal(V(6, 0), model.UpperContour([A], x0));
    }

    // (b) A general (non-rectangular) piece with different lower and upper contours.
    [Fact]
    public void GeneralPiece_MatchesHandComputedContours()
    {
        // p occupies r1, r2 with lower contour (1, 0) and upper contour (3, 2); r3 is untouched.
        var p = new HeapPiece(
            new Dictionary<string, double> { ["r1"] = 1, ["r2"] = 0 },
            new Dictionary<string, double> { ["r1"] = 3, ["r2"] = 2 });
        var P = new Event("p", Controllability.Controllable);
        var model = new HeapModel(["r1", "r2", "r3"], new Dictionary<AbstractEvent, HeapPiece>
        {
            [P] = p,
            [C] = HeapPiece.Task(1, "r3"),
        });

        // M(p)[r,s] = Upper(r) − Lower(s): rows (3−1, 3−0), (2−1, 2−0); identity on r3.
        Assert.Equal(MaxPlusMatrix.FromRows(
            new[] { 2.0, 3.0, NegInf }, new[] { 1.0, 2.0, NegInf }, new[] { NegInf, NegInf, 0.0 }), model.Morphism(P));

        Assert.Equal(V(3, 2, 0), model.UpperContour([P]));
        Assert.Equal(new MaxPlus(3), model.Height([P]));
        Assert.Equal(V(5, 4, 0), model.UpperContour([P, P]));
        Assert.Equal(new MaxPlus(5), model.Height([P, P]));
        Assert.Equal(V(7, 6, 0), model.UpperContour([P, P, P]));
        Assert.Equal(new MaxPlus(3), model.Height([P, C]));   // c runs in parallel on r3
        Assert.Equal(V(3, 2, 1), model.UpperContour([P, C]));

        // Asymptotic slope 2 = max cycle mean of M(p) (circuits of mean 2).
        var auto = new HeapAutomaton(model);
        Assert.Equal(new MaxPlus(2), auto.WorstCaseGrowthRate(OneState(P)));

        // A piece whose lower contour is strictly positive on its single slot.
        var q = new HeapPiece(
            new Dictionary<string, double> { ["r1"] = 2 },
            new Dictionary<string, double> { ["r1"] = 5 });
        var Q = new Event("q", Controllability.Uncontrollable);
        var model2 = new HeapModel(["r1"], new Dictionary<AbstractEvent, HeapPiece> { [Q] = q });
        Assert.Equal(new MaxPlus(3), model2.Morphism(Q)[0, 0]);
        Assert.Equal(new MaxPlus(7), model2.Height([Q], V(4)));   // 5 − 2 + 4
    }

    // (c) WorstCaseHeights (and BestCaseHeight) vs brute-force enumeration on random DFAs.
    [Fact]
    public void WorstCaseHeights_MatchBruteForceOnRandomDfas()
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var (g, model) = RandomDfa(new Random(seed));
            var auto = new HeapAutomaton(model);
            var heights = auto.WorstCaseHeights(g, 6);
            var (maxH, minH, exists) = BruteForce(g, model, 6);

            Assert.Equal(7, heights.Count);
            for (var k = 0; k <= 6; k++)
            {
                if (exists[k])
                {
                    Assert.Equal(new MaxPlus(maxH[k]), heights[k]);
                    if (k <= 4) Assert.Equal(new MaxPlus(minH[k]), auto.BestCaseHeight(g, k));
                }
                else
                {
                    Assert.True(heights[k].IsEpsilon);
                    if (k <= 4) Assert.Throws<InvalidOperationException>(() => auto.BestCaseHeight(g, k));
                }
            }
        }
    }

    [Fact]
    public void WorstCaseHeights_UseTheInitialContourAndIgnoreMarking()
    {
        var model = TwoSlotModel();
        var auto = new HeapAutomaton(model);
        var q0 = new State("q0", Marking.Marked);
        var g = Dfa(q0, (q0, A, q0));
        var heights = auto.WorstCaseHeights(g, 5, V(5, 0));
        for (var k = 0; k <= 5; k++) Assert.Equal(new MaxPlus(5 + k), heights[k]);
        Assert.Equal(new MaxPlus(0), auto.WorstCaseHeights(g, 0)[0]);
    }

    // (d) Growth rate vs slopes and vs Karp on the free monoid.
    [Fact]
    public void WorstCaseGrowthRate_MatchesSlopesAndKarp()
    {
        var model = TwoSlotModel();
        var auto = new HeapAutomaton(model);

        // One state, self-loops a, b: worst word is b^k, height 2k, rate 2.
        var g = OneState(A, B);
        var expected = Spectral.KarpEigenvalue(model.Morphism(A) + model.Morphism(B));
        Assert.Equal(new MaxPlus(2), expected);
        Assert.Equal(expected, auto.WorstCaseGrowthRate(g));
        var h = auto.WorstCaseHeights(g, 40);
        for (var k = 30; k <= 40; k++) Assert.Equal(2.0, h[k].Value - h[k - 1].Value);

        // Free monoid over {a, b, c}: rate = Karp(M(a) ⊕ M(b) ⊕ M(c)).
        var free = OneState(A, B, C);
        var sum = model.Morphism(A) + model.Morphism(B) + model.Morphism(C);
        Assert.Equal(Spectral.KarpEigenvalue(sum), auto.WorstCaseGrowthRate(free));

        // AutomatonMatrix of a one-state automaton is exactly the ⊕ of the morphisms.
        var big = auto.AutomatonMatrix(g, out var index);
        Assert.Equal(model.Morphism(A) + model.Morphism(B), big);
        Assert.Equal(2, index.Count);
        Assert.Equal("r1", index[0].Slot);
        Assert.Equal("r2", index[1].Slot);
        Assert.Equal(g.InitialState, index[0].State);

        // Two-state cycle q0 -a-> q1 -b-> q0: forced words (ab)^m, height 3m, rate 3/2.
        var (q0, q1) = (new State("q0"), new State("q1"));
        var cycle = Dfa(q0, (q0, A, q1), (q1, B, q0));
        Assert.Equal(new MaxPlus(1.5), auto.WorstCaseGrowthRate(cycle));
        var hc = auto.WorstCaseHeights(cycle, 40);
        for (var k = 20; k <= 40; k += 2)
            Assert.Equal(1.5, (hc[k].Value - hc[k - 2].Value) / 2);

        // Acyclic DFA: no circuit, rate ε, heights ε beyond the longest word.
        var acyclic = Dfa(q0, (q0, A, q1));
        Assert.True(auto.WorstCaseGrowthRate(acyclic).IsEpsilon);
        var ha = auto.WorstCaseHeights(acyclic, 3);
        Assert.Equal(new MaxPlus(0), ha[0]);
        Assert.Equal(new MaxPlus(1), ha[1]);
        Assert.True(ha[2].IsEpsilon && ha[3].IsEpsilon);
    }

    [Fact]
    public void WorstCaseGrowthRate_IgnoresUnreachableStates()
    {
        var model = TwoSlotModel();
        var auto = new HeapAutomaton(model);
        var (q0, q1) = (new State("q0"), new State("q1"));
        var z = new Event("z", Controllability.Controllable);   // no piece, but unreachable
        var g = Dfa(q0, (q0, A, q0), (q1, z, q1));
        Assert.Equal(new MaxPlus(1), auto.WorstCaseGrowthRate(g));
        Assert.Equal(2, auto.AutomatonMatrix(g, out var index).Rows);
        Assert.All(index, pair => Assert.Equal(q0, pair.State));
    }

    [Fact]
    public void BestCaseHeight_PicksTheCheapestWords()
    {
        // a = Task(3, r1), b = Task(1, r2): disjoint slots, so a word with i occurrences of a and
        // k − i of b has height max(3i, k − i); the best case balances them, the worst is a^k (3k).
        var model = new HeapModel(["r1", "r2"], new Dictionary<AbstractEvent, HeapPiece>
        {
            [A] = HeapPiece.Task(3, "r1"),
            [B] = HeapPiece.Task(1, "r2"),
        });
        var auto = new HeapAutomaton(model);
        var g = OneState(A, B);
        for (var k = 0; k <= 8; k++)
        {
            var best = Enumerable.Range(0, k + 1).Min(i => Math.Max(3 * i, k - i));
            Assert.Equal(new MaxPlus(best), auto.BestCaseHeight(g, k));
            Assert.Equal(new MaxPlus(3 * k), auto.WorstCaseHeights(g, k)[k]);
        }
        Assert.Throws<InvalidOperationException>(() => auto.BestCaseHeight(g, 10, maxWords: 5));
    }

    // (e) Argument validation.
    [Fact]
    public void HeapPiece_ValidatesContoursAndTasks()
    {
        var lower = new Dictionary<string, double> { ["r1"] = 0 };
        var upper = new Dictionary<string, double> { ["r1"] = 1 };
        Assert.Throws<ArgumentNullException>(() => new HeapPiece(null!, upper));
        Assert.Throws<ArgumentNullException>(() => new HeapPiece(lower, null!));
        Assert.Throws<ArgumentException>(() => new HeapPiece(lower, new Dictionary<string, double> { ["r2"] = 1 }));
        Assert.Throws<ArgumentException>(() => new HeapPiece(lower, new Dictionary<string, double>()));
        Assert.Throws<ArgumentException>(() => new HeapPiece(lower, new Dictionary<string, double> { ["r1"] = -1 }));
        Assert.Throws<ArgumentException>(() => new HeapPiece(
            new Dictionary<string, double> { ["r1"] = double.NaN }, upper));
        Assert.Throws<ArgumentException>(() => new HeapPiece(lower,
            new Dictionary<string, double> { ["r1"] = double.PositiveInfinity }));

        Assert.Throws<ArgumentOutOfRangeException>(() => HeapPiece.Task(-1, "r1"));
        Assert.Throws<ArgumentException>(() => HeapPiece.Task(double.NaN, "r1"));
        Assert.Throws<ArgumentException>(() => HeapPiece.Task(double.PositiveInfinity, "r1"));
        Assert.Throws<ArgumentNullException>(() => HeapPiece.Task(1, null!));
        Assert.Throws<ArgumentException>(() => HeapPiece.Task(1, "r1", "r1"));
        Assert.Throws<ArgumentException>(() => HeapPiece.Task(1, "r1", null!));

        // The empty piece is the identity of the heap monoid.
        var empty = HeapPiece.Task(0);
        Assert.Empty(empty.Lower);
        var model = new HeapModel(["r1"], new Dictionary<AbstractEvent, HeapPiece> { [A] = empty });
        Assert.Equal(MaxPlusMatrix.Identity(1), model.Morphism(A));
        Assert.Equal(new MaxPlus(0), model.Height([A, A]));
    }

    [Fact]
    public void HeapModel_ValidatesSlotsPiecesAndWords()
    {
        var pieces = new Dictionary<AbstractEvent, HeapPiece> { [A] = HeapPiece.Task(1, "r1") };
        Assert.Throws<ArgumentNullException>(() => new HeapModel(null!, pieces));
        Assert.Throws<ArgumentNullException>(() => new HeapModel(["r1"], null!));
        Assert.Throws<ArgumentException>(() => new HeapModel(["r1", "r1"], pieces));
        Assert.Throws<ArgumentException>(() => new HeapModel(["r2"], pieces));   // undeclared slot r1

        var model = TwoSlotModel();
        Assert.Throws<ArgumentNullException>(() => model.Morphism(null!));
        Assert.Throws<ArgumentException>(() => model.Morphism(new Event("unknown", Controllability.Controllable)));
        Assert.Throws<ArgumentNullException>(() => model.UpperContour(null!));
        Assert.Throws<ArgumentException>(() => model.UpperContour([A], V(0)));   // wrong contour length
        Assert.Throws<ArgumentException>(() => model.Height([new Event("unknown", Controllability.Controllable)]));
        Assert.Throws<ArgumentNullException>(() => model.WordMorphism(null!));
        Assert.Throws<ArgumentException>(() => model.WordMorphism([new Event("unknown", Controllability.Controllable)]));

        var slotless = new HeapModel([], new Dictionary<AbstractEvent, HeapPiece>());
        Assert.Throws<InvalidOperationException>(() => slotless.Height([]));
    }

    [Fact]
    public void HeapAutomaton_ValidatesArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new HeapAutomaton(null!));
        var auto = new HeapAutomaton(TwoSlotModel());
        var g = OneState(A);
        Assert.Throws<ArgumentNullException>(() => auto.WorstCaseHeights(null!, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => auto.WorstCaseHeights(g, -1));
        Assert.Throws<ArgumentException>(() => auto.WorstCaseHeights(g, 3, V(0)));
        Assert.Throws<ArgumentNullException>(() => auto.WorstCaseGrowthRate(null!));
        Assert.Throws<ArgumentNullException>(() => auto.AutomatonMatrix(null!, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => auto.BestCaseHeight(g, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => auto.BestCaseHeight(g, 2, maxWords: 0));

        // A reachable event without a piece is rejected.
        var z = new Event("z", Controllability.Controllable);
        var bad = OneState(A, z);
        Assert.Throws<ArgumentException>(() => auto.WorstCaseHeights(bad, 2));
        Assert.Throws<ArgumentException>(() => auto.WorstCaseGrowthRate(bad));
        Assert.Throws<ArgumentException>(() => auto.BestCaseHeight(bad, 1));
    }

    private static (DeterministicFiniteAutomaton G, HeapModel Model) RandomDfa(Random rng)
    {
        int nStates = rng.Next(2, 5), nEvents = rng.Next(2, 5), nSlots = rng.Next(2, 4);
        var slots = Enumerable.Range(0, nSlots).Select(i => $"r{i}").ToArray();
        var events = Enumerable.Range(0, nEvents)
            .Select(i => (AbstractEvent)new Event($"a{i}", i % 2 == 0 ? Controllability.Uncontrollable : Controllability.Controllable))
            .ToArray();
        var pieces = new Dictionary<AbstractEvent, HeapPiece>();
        foreach (var e in events)
        {
            var occupied = slots.Where(_ => rng.NextDouble() < 0.6).ToArray();
            if (occupied.Length == 0) occupied = [slots[rng.Next(nSlots)]];
            if (rng.NextDouble() < 0.5)
            {
                pieces[e] = HeapPiece.Task(rng.Next(1, 5), occupied);
            }
            else
            {
                var lower = occupied.ToDictionary(s => s, _ => (double)rng.Next(0, 3));
                var upper = occupied.ToDictionary(s => s, s => lower[s] + rng.Next(0, 4));
                pieces[e] = new HeapPiece(lower, upper);
            }
        }
        var model = new HeapModel(slots, pieces);

        var states = Enumerable.Range(0, nStates)
            .Select(i => new State($"q{i}", i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var transitions = new List<(AbstractState, AbstractEvent, AbstractState)>();
        foreach (var q in states)
            foreach (var e in events)
                if (rng.NextDouble() < 0.6)
                    transitions.Add((q, e, states[rng.Next(nStates)]));
        var g = new DeterministicFiniteAutomaton(transitions, states[0], "random");
        return (g, model);
    }

    private static (double[] Max, double[] Min, bool[] Exists) BruteForce(
        DeterministicFiniteAutomaton g, HeapModel model, int maxLength)
    {
        var outgoing = g.Transitions.GroupBy(t => t.Origin)
            .ToDictionary(gr => gr.Key, gr => gr.Select(t => (t.Trigger, t.Destination)).ToList());
        var max = new double[maxLength + 1];
        var min = new double[maxLength + 1];
        var exists = new bool[maxLength + 1];
        Array.Fill(max, NegInf);
        Array.Fill(min, double.PositiveInfinity);

        void Visit(AbstractState q, List<AbstractEvent> word)
        {
            var k = word.Count;
            var h = model.Height(word).Value;
            exists[k] = true;
            if (h > max[k]) max[k] = h;
            if (h < min[k]) min[k] = h;
            if (k == maxLength || !outgoing.TryGetValue(q, out var next)) return;
            foreach (var (trigger, to) in next)
            {
                word.Add(trigger);
                Visit(to, word);
                word.RemoveAt(word.Count - 1);
            }
        }

        Visit(g.InitialState, []);
        return (max, min, exists);
    }
}
