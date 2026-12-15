#nullable enable
using UltraDES.PetriNets;
using UltraDES.PetriNets.Diagnosis;
using UltraDES.Systems;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for basis-marking fault diagnosis (M. P. Cabasino, A. Giua, C. Seatzu, "Fault detection for discrete
/// event systems using Petri nets with unobservable transitions", Automatica 46(9):1531-1539, 2010,
/// doi:10.1016/j.automatica.2010.06.013; labelled-net BRG in Cabasino, Giua, Pocci, Seatzu, Control
/// Engineering Practice 19(9):989-1001, 2011). Reproduces the published worked examples and cross-checks the
/// diagnosis function against an independent brute-force enumeration on seeded random nets.
/// </summary>
[Trait("Area", "PetriDiagnosis")]
public class PetriBasisMarkingDiagnosisTests
{
    // ---------------------------------------------------------------------------------------------
    // Model builders
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The production-line net of Fig. 1 (Examples 2.5, 3.11, 4.2, 5.3, 5.5) of Cabasino et al. 2010.
    /// t1: p1 -> 2*p2 + p7; t2: p6 + p11 -> p12; upper line e3..e6 (p2..p6); lower line e7..e10 (p7..p11);
    /// e11: p3 + p13 -> p8; e12: p10 + p13 -> p5; e13: p14 -> p4. M0 marks p1, p13, p14.
    /// Fault classes Tf1 = {e11, e12}, Tf2 = {e13}. Observable events a1 (t1), a2 (t2).
    /// </summary>
    private static (PetriNetBuilder B, LabeledPetriNet Lpn, BasisMarkingDiagnoser Diag, Event A1, Event A2)
        BuildProductionLine()
    {
        var b = new PetriNetBuilder("ProductionLine");
        for (int i = 1; i <= 14; i++) b.Place("p" + i);
        b.Transition("t1");
        b.Transition("t2");
        for (int i = 3; i <= 13; i++) b.Transition("e" + i);

        b.Arc("p1", "t1");
        b.Arc("t1", "p2", 2);
        b.Arc("t1", "p7");
        b.Arc("p2", "e3"); b.Arc("e3", "p3");
        b.Arc("p3", "e4"); b.Arc("e4", "p4");
        b.Arc("p4", "e5"); b.Arc("e5", "p5");
        b.Arc("p5", "e6"); b.Arc("e6", "p6");
        b.Arc("p7", "e7"); b.Arc("e7", "p8");
        b.Arc("p8", "e8"); b.Arc("e8", "p9");
        b.Arc("p9", "e9"); b.Arc("e9", "p10");
        b.Arc("p10", "e10"); b.Arc("e10", "p11");
        b.Arc("p3", "e11"); b.Arc("p13", "e11"); b.Arc("e11", "p8");
        b.Arc("p10", "e12"); b.Arc("p13", "e12"); b.Arc("e12", "p5");
        b.Arc("p14", "e13"); b.Arc("e13", "p4");
        b.Arc("p6", "t2"); b.Arc("p11", "t2"); b.Arc("t2", "p12");

        var net = b.Build();
        var m0 = b.CreateMarking(("p1", 1), ("p13", 1), ("p14", 1));
        var a1 = new Event("a1", Controllability.Controllable);
        var a2 = new Event("a2", Controllability.Controllable);
        var labels = new Dictionary<PetriTransition, AbstractEvent>
        {
            [b.GetTransition("t1")] = a1,
            [b.GetTransition("t2")] = a2,
        };
        var lpn = new LabeledPetriNet(net, labels, m0);
        var faults = new Dictionary<string, IReadOnlyCollection<PetriTransition>>
        {
            ["Tf1"] = new[] { b.GetTransition("e11"), b.GetTransition("e12") },
            ["Tf2"] = new[] { b.GetTransition("e13") },
        };
        var diag = new BasisMarkingDiagnoser(lpn, faults);
        return (b, lpn, diag, a1, a2);
    }

    /// <summary>
    /// The bounded cyclic net of Example 5.6 (Fig. 3): p1 ->t1-> p2 ->e3-> p3 ->t2-> p1, Tf1 = {e3}.
    /// Repetitive sequence t1 e3 t2; cyclic BRG with two nodes.
    /// </summary>
    private static (PetriNetBuilder B, LabeledPetriNet Lpn, BasisMarkingDiagnoser Diag, Event A1, Event A2)
        BuildCyclicExample()
    {
        var b = new PetriNetBuilder("Cyclic");
        b.Place("p1"); b.Place("p2"); b.Place("p3");
        b.Transition("t1"); b.Transition("t2"); b.Transition("e3");
        b.Arc("p1", "t1"); b.Arc("t1", "p2");
        b.Arc("p2", "e3"); b.Arc("e3", "p3");
        b.Arc("p3", "t2"); b.Arc("t2", "p1");
        var net = b.Build();
        var m0 = b.CreateMarking(("p1", 1));
        var a1 = new Event("a1", Controllability.Controllable);
        var a2 = new Event("a2", Controllability.Controllable);
        var labels = new Dictionary<PetriTransition, AbstractEvent>
        {
            [b.GetTransition("t1")] = a1,
            [b.GetTransition("t2")] = a2,
        };
        var lpn = new LabeledPetriNet(net, labels, m0);
        var faults = new Dictionary<string, IReadOnlyCollection<PetriTransition>>
        {
            ["Tf1"] = new[] { b.GetTransition("e3") },
        };
        return (b, lpn, new BasisMarkingDiagnoser(lpn, faults), a1, a2);
    }

    private static PetriMarking M(PetriNetBuilder b, params (string p, uint n)[] entries) =>
        b.CreateMarking(entries);

    private static Dictionary<PetriTransition, int> Vec(params (PetriTransition t, int n)[] entries)
    {
        var d = new Dictionary<PetriTransition, int>();
        foreach (var (t, n) in entries) if (n > 0) d[t] = n;
        return d;
    }

    private static int Count(IReadOnlyDictionary<PetriTransition, int> v, PetriTransition t) =>
        v.TryGetValue(t, out var n) ? n : 0;

    private static bool SameVector(IReadOnlyDictionary<PetriTransition, int> a, IReadOnlyDictionary<PetriTransition, int> b)
    {
        foreach (var k in a.Keys.Concat(b.Keys).Distinct())
            if (Count(a, k) != Count(b, k)) return false;
        return true;
    }

    private static void AssertVectorSetEqual(
        IEnumerable<IReadOnlyDictionary<PetriTransition, int>> expected,
        IEnumerable<IReadOnlyDictionary<PetriTransition, int>> actual)
    {
        var exp = expected.ToList();
        var act = actual.ToList();
        Assert.Equal(exp.Count, act.Count);
        foreach (var e in exp)
            Assert.Contains(act, a => SameVector(e, a));
    }

    /// <summary>Unobservable closure of a set of markings (BFS firing only silent transitions).</summary>
    private static HashSet<PetriMarking> UnobservableClosure(LabeledPetriNet lpn, IEnumerable<PetriMarking> seeds)
    {
        var silent = lpn.Net.Transitions.Where(t => lpn.Label(t).Equals(Epsilon.EpsilonEvent)).ToList();
        var seen = new HashSet<PetriMarking>(seeds);
        var queue = new Queue<PetriMarking>(seen);
        while (queue.Count > 0)
        {
            var m = queue.Dequeue();
            foreach (var t in silent)
            {
                if (lpn.Net.IsEnabled(m, t))
                {
                    var next = lpn.Net.Fire(m, t);
                    if (seen.Add(next)) queue.Enqueue(next);
                }
            }
        }
        return seen;
    }

    // ---------------------------------------------------------------------------------------------
    // Independent brute-force reference (uses only the public PetriNet / LabeledPetriNet API)
    // ---------------------------------------------------------------------------------------------

    private sealed class BruteResult
    {
        public Dictionary<string, DiagnosisState> States { get; } = new();
        public List<(PetriMarking Marking, Dictionary<PetriTransition, int> Y)> MinimalPairs { get; } = new();
        public bool Generatable { get; set; }
        public bool Truncated { get; set; }
    }

    /// <summary>
    /// Computes Δ(w, T_f^i) directly from Definition 4.1 by enumerating every firing sequence whose observable
    /// projection is w (including unobservable continuations), with a per-unobservable-transition firing cap.
    /// Also returns the minimal (basis marking, j-vector) pairs. Independent of the Diagnosis implementation.
    /// </summary>
    private static BruteResult BruteForce(
        LabeledPetriNet lpn,
        IReadOnlyDictionary<string, IReadOnlyCollection<PetriTransition>> faults,
        IReadOnlyList<AbstractEvent> word,
        int cap)
    {
        var net = lpn.Net;
        var silent = new HashSet<PetriTransition>(net.Transitions.Where(t => lpn.Label(t).Equals(Epsilon.EpsilonEvent)));
        var completions = new List<(PetriMarking M, Dictionary<PetriTransition, int> Y)>();
        var result = new BruteResult();

        // Deduplicate by (marking, position, firing vector): different interleavings reaching the same state
        // are equivalent for diagnosis, so collapsing them avoids a combinatorial explosion of sequences.
        var places = net.Places.OrderBy(p => p.Alias, StringComparer.Ordinal).ToArray();
        var silentArr = silent.OrderBy(t => t.Alias, StringComparer.Ordinal).ToArray();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        string Key(PetriMarking m, int pos, Dictionary<PetriTransition, int> y) =>
            pos + "#" + string.Join(",", places.Select(p => m[p])) + "#" +
            string.Join(",", silentArr.Select(t => y.TryGetValue(t, out var c) ? c : 0));

        void Dfs(PetriMarking m, int pos, Dictionary<PetriTransition, int> y)
        {
            if (!visited.Add(Key(m, pos, y))) return;

            if (pos == word.Count)
                completions.Add((m, new Dictionary<PetriTransition, int>(y)));

            foreach (var t in net.EnabledTransitions(m))
            {
                if (silent.Contains(t))
                {
                    int c = y.TryGetValue(t, out var v) ? v : 0;
                    if (c >= cap) { result.Truncated = true; continue; }
                    var y2 = new Dictionary<PetriTransition, int>(y) { [t] = c + 1 };
                    Dfs(net.Fire(m, t), pos, y2);
                }
                else if (pos < word.Count && lpn.Label(t).Equals(word[pos]))
                {
                    Dfs(net.Fire(m, t), pos + 1, y);
                }
            }
        }

        Dfs(lpn.InitialMarking, 0, new Dictionary<PetriTransition, int>());

        result.Generatable = completions.Count > 0;
        if (!result.Generatable) return result;

        bool StrictlyDominates(Dictionary<PetriTransition, int> a, Dictionary<PetriTransition, int> b)
        {
            bool strict = false;
            foreach (var k in a.Keys.Concat(b.Keys).Distinct())
            {
                int av = a.TryGetValue(k, out var x) ? x : 0;
                int bv = b.TryGetValue(k, out var w) ? w : 0;
                if (av < bv) return false;
                if (av > bv) strict = true;
            }
            return strict;
        }

        // A pair is non-minimal if its j-vector is strictly greater than another completion's j-vector.
        var minimal = completions
            .Where(p => !completions.Any(q => StrictlyDominates(p.Y, q.Y)))
            .ToList();
        result.MinimalPairs.AddRange(minimal);

        foreach (var (name, transitions) in faults)
        {
            bool HasFault(Dictionary<PetriTransition, int> y) =>
                transitions.Any(tf => y.TryGetValue(tf, out var c) && c > 0);

            bool anyJust = minimal.Any(p => HasFault(p.Y));
            bool allJust = minimal.All(p => HasFault(p.Y));
            bool anyInLw = completions.Any(p => HasFault(p.Y));

            result.States[name] =
                allJust ? DiagnosisState.FaultCertain :
                anyJust ? DiagnosisState.FaultUncertain :
                anyInLw ? DiagnosisState.FaultPossible :
                DiagnosisState.NoFault;
        }

        return result;
    }

    // ---------------------------------------------------------------------------------------------
    // Paper worked example: minimal explanations, basis markings, diagnosis states
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ProductionLine_MinimalExplanationsAtM1ForT2_AreTheFourPublishedEVectors()
    {
        var (b, lpn, diag, _, _) = BuildProductionLine();
        var t2 = b.GetTransition("t2");
        var m1 = M(b, ("p2", 2), ("p7", 1), ("p13", 1), ("p14", 1));

        // Table 2 of the paper, over (e3,e4,e5,e6,e7,e8,e9,e10,e11,e12,e13).
        var e1 = Vec((b.GetTransition("e3"), 1), (b.GetTransition("e4"), 1), (b.GetTransition("e5"), 1), (b.GetTransition("e6"), 1), (b.GetTransition("e7"), 1), (b.GetTransition("e8"), 1), (b.GetTransition("e9"), 1), (b.GetTransition("e10"), 1));
        var e2 = Vec((b.GetTransition("e3"), 2), (b.GetTransition("e4"), 1), (b.GetTransition("e5"), 1), (b.GetTransition("e6"), 1), (b.GetTransition("e8"), 1), (b.GetTransition("e9"), 1), (b.GetTransition("e10"), 1), (b.GetTransition("e11"), 1));
        var e3 = Vec((b.GetTransition("e3"), 1), (b.GetTransition("e5"), 1), (b.GetTransition("e6"), 1), (b.GetTransition("e8"), 1), (b.GetTransition("e9"), 1), (b.GetTransition("e10"), 1), (b.GetTransition("e11"), 1), (b.GetTransition("e13"), 1));
        var e4 = Vec((b.GetTransition("e5"), 1), (b.GetTransition("e6"), 1), (b.GetTransition("e7"), 1), (b.GetTransition("e8"), 1), (b.GetTransition("e9"), 1), (b.GetTransition("e10"), 1), (b.GetTransition("e13"), 1));

        var actual = diag.MinimalExplanations(m1, t2);
        AssertVectorSetEqual(new[] { e1, e2, e3, e4 }, actual);

        // t1 is enabled at M0 with the empty explanation.
        var m0 = M(b, ("p1", 1), ("p13", 1), ("p14", 1));
        var exT1 = diag.MinimalExplanations(m0, b.GetTransition("t1"));
        Assert.Single(exT1);
        Assert.Empty(exT1.Single());

        // t2 cannot be enabled at M0 by any unobservable sequence.
        Assert.Empty(diag.MinimalExplanations(m0, t2));
    }

    [Fact]
    public void ProductionLine_ConsistentBasisMarkings_MatchPublishedPairs()
    {
        var (b, lpn, diag, a1, a2) = BuildProductionLine();
        var t = b.GetTransition;
        var e1 = Vec((t("e3"), 1), (t("e4"), 1), (t("e5"), 1), (t("e6"), 1), (t("e7"), 1), (t("e8"), 1), (t("e9"), 1), (t("e10"), 1));
        var e2 = Vec((t("e3"), 2), (t("e4"), 1), (t("e5"), 1), (t("e6"), 1), (t("e8"), 1), (t("e9"), 1), (t("e10"), 1), (t("e11"), 1));
        var e3 = Vec((t("e3"), 1), (t("e5"), 1), (t("e6"), 1), (t("e8"), 1), (t("e9"), 1), (t("e10"), 1), (t("e11"), 1), (t("e13"), 1));
        var e4 = Vec((t("e5"), 1), (t("e6"), 1), (t("e7"), 1), (t("e8"), 1), (t("e9"), 1), (t("e10"), 1), (t("e13"), 1));

        // w = epsilon: {(M0, 0)}.
        var w0 = diag.ConsistentBasisMarkings(Array.Empty<AbstractEvent>());
        Assert.Single(w0);
        Assert.Equal(M(b, ("p1", 1), ("p13", 1), ("p14", 1)), w0.Single().Marking);
        Assert.Empty(w0.Single().Justification);

        // w = t1: {(M1, 0)}.
        var w1 = diag.ConsistentBasisMarkings(new[] { a1 });
        Assert.Single(w1);
        Assert.Equal(M(b, ("p2", 2), ("p7", 1), ("p13", 1), ("p14", 1)), w1.Single().Marking);
        Assert.Empty(w1.Single().Justification);

        // w = t1 t2: four pairs (Example 3.11).
        var w2 = diag.ConsistentBasisMarkings(new[] { a1, a2 });
        Assert.Equal(4, w2.Count);
        var expected2 = new[]
        {
            (M(b, ("p2", 1), ("p12", 1), ("p13", 1), ("p14", 1)), e1),
            (M(b, ("p7", 1), ("p12", 1), ("p14", 1)), e2),
            (M(b, ("p2", 1), ("p7", 1), ("p12", 1)), e3),
            (M(b, ("p2", 2), ("p12", 1), ("p13", 1)), e4),
        };
        foreach (var (mk, y) in expected2)
            Assert.Contains(w2, bm => bm.Marking.Equals(mk) && SameVector(bm.Justification, y));

        // w = t1 t2 t2 (Example 5.5): the four paths yield y5 = e1+e3 = e3+e1 and y6 = e2+e4 = e4+e2,
        // which coincide componentwise, so M(w) is the single distinct pair (M6, y5) with y5 = y6.
        var w3 = diag.ConsistentBasisMarkings(new[] { a1, a2, a2 });
        Assert.Single(w3);
        var m6 = M(b, ("p12", 2));
        var y5 = Add(e1, e3);
        var y6 = Add(e2, e4);
        Assert.True(SameVector(y5, y6));
        Assert.Equal(m6, w3.Single().Marking);
        Assert.True(SameVector(w3.Single().Justification, y5));
        Assert.Equal(1, Count(w3.Single().Justification, t("e11")));
        Assert.Equal(1, Count(w3.Single().Justification, t("e13")));

        // w = t2 alone is not generatable.
        Assert.Empty(diag.ConsistentBasisMarkings(new[] { a2 }));
    }

    private static Dictionary<PetriTransition, int> Add(IReadOnlyDictionary<PetriTransition, int> a, IReadOnlyDictionary<PetriTransition, int> b)
    {
        var d = new Dictionary<PetriTransition, int>(a);
        foreach (var kvp in b) d[kvp.Key] = Count(d, kvp.Key) + kvp.Value;
        return d;
    }

    [Fact]
    public void ProductionLine_DiagnosisStates_MatchPublishedTable()
    {
        var (_, _, diag, a1, a2) = BuildProductionLine();

        // Examples 4.2 / 4.6 / 5.5: (Delta(w,Tf1), Delta(w,Tf2)).
        var eps = diag.Diagnose(Array.Empty<AbstractEvent>());
        Assert.Equal(DiagnosisState.NoFault, eps["Tf1"]);
        Assert.Equal(DiagnosisState.FaultPossible, eps["Tf2"]);

        var t1 = diag.Diagnose(new[] { a1 });
        Assert.Equal(DiagnosisState.FaultPossible, t1["Tf1"]);
        Assert.Equal(DiagnosisState.FaultPossible, t1["Tf2"]);

        var t1t2 = diag.Diagnose(new[] { a1, a2 });
        Assert.Equal(DiagnosisState.FaultUncertain, t1t2["Tf1"]);
        Assert.Equal(DiagnosisState.FaultUncertain, t1t2["Tf2"]);

        var t1t2t2 = diag.Diagnose(new[] { a1, a2, a2 });
        Assert.Equal(DiagnosisState.FaultCertain, t1t2t2["Tf1"]);
        Assert.Equal(DiagnosisState.FaultCertain, t1t2t2["Tf2"]);

        // t2 alone is not generatable -> throws.
        Assert.Throws<InvalidOperationException>(() => diag.Diagnose(new[] { a2 }));
    }

    [Fact]
    public void ProductionLine_ConsistentMarkingsClosure_MatchesPublishedSets()
    {
        var (b, lpn, diag, a1, a2) = BuildProductionLine();

        // C(epsilon) = {M0, M1, M2, M3} (Example 2.5), via Corollary 3.9 closure of the basis marking M0.
        var basis0 = diag.ConsistentBasisMarkings(Array.Empty<AbstractEvent>()).Select(bm => bm.Marking);
        var c0 = UnobservableClosure(lpn, basis0);
        var expectedC0 = new HashSet<PetriMarking>
        {
            M(b, ("p1", 1), ("p13", 1), ("p14", 1)),
            M(b, ("p1", 1), ("p4", 1), ("p13", 1)),
            M(b, ("p1", 1), ("p5", 1), ("p13", 1)),
            M(b, ("p1", 1), ("p6", 1), ("p13", 1)),
        };
        Assert.Equal(expectedC0, c0);

        // C(t1 t2) contains the four published markings (Example 2.5) and equals the basis-marking closure.
        var basis2 = diag.ConsistentBasisMarkings(new[] { a1, a2 }).Select(bm => bm.Marking);
        var c2 = UnobservableClosure(lpn, basis2);
        Assert.Contains(M(b, ("p2", 1), ("p12", 1), ("p13", 1), ("p14", 1)), c2);
        Assert.Contains(M(b, ("p2", 1), ("p5", 1), ("p12", 1), ("p13", 1)), c2);
        Assert.Contains(M(b, ("p2", 1), ("p7", 1), ("p12", 1)), c2);
        Assert.Contains(M(b, ("p2", 1), ("p3", 1), ("p12", 1), ("p13", 1)), c2);
    }

    [Fact]
    public void ProductionLine_E12NeverAppearsInAnyJustification()
    {
        var (b, _, diag, a1, a2) = BuildProductionLine();
        var e12 = b.GetTransition("e12");
        var words = new[]
        {
            Array.Empty<AbstractEvent>(),
            new[] { a1 },
            new[] { a1, a2 },
            new[] { a1, a2, a2 },
        };
        foreach (var w in words)
            foreach (var bm in diag.ConsistentBasisMarkings(w))
                Assert.Equal(0, Count(bm.Justification, e12));

        var brg = diag.BuildBasisReachabilityGraph();
        Assert.All(brg.Edges, edge => Assert.Equal(0, Count(edge.Explanation, e12)));
    }

    // ---------------------------------------------------------------------------------------------
    // Basis reachability graph (paper Fig. 2 / Tables 1-2 and Example 5.6)
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ProductionLine_BasisReachabilityGraph_MatchesPublishedNodesEdgesAndTags()
    {
        var (b, lpn, diag, a1, a2) = BuildProductionLine();
        var brg = diag.BuildBasisReachabilityGraph();

        var m0 = M(b, ("p1", 1), ("p13", 1), ("p14", 1));
        var m1 = M(b, ("p2", 2), ("p7", 1), ("p13", 1), ("p14", 1));
        var m2 = M(b, ("p2", 1), ("p12", 1), ("p13", 1), ("p14", 1));
        var m3 = M(b, ("p7", 1), ("p12", 1), ("p14", 1));
        var m4 = M(b, ("p2", 1), ("p7", 1), ("p12", 1));
        var m5 = M(b, ("p2", 2), ("p12", 1), ("p13", 1));
        var m6 = M(b, ("p12", 2));

        Assert.Equal(7, brg.Markings.Count);
        Assert.Equal(m0, brg.InitialMarking);
        foreach (var mk in new[] { m0, m1, m2, m3, m4, m5, m6 })
            Assert.Contains(mk, brg.Markings);
        Assert.Equal(9, brg.Edges.Count);

        // Binary fault-feasibility tags of Fig. 2: (Tf1, Tf2).
        var expectedTags = new Dictionary<PetriMarking, (bool, bool)>
        {
            [m0] = (false, true),
            [m1] = (true, true),
            [m2] = (true, true),
            [m3] = (false, true),
            [m4] = (false, false),
            [m5] = (true, false),
            [m6] = (false, false),
        };
        foreach (var (mk, (f1, f2)) in expectedTags)
        {
            Assert.Equal(f1, brg.FaultFeasibility[mk]["Tf1"]);
            Assert.Equal(f2, brg.FaultFeasibility[mk]["Tf2"]);
        }

        // Arc M0 -> M1 labelled (t1, empty).
        var arc01 = brg.EdgesFrom(m0).Single();
        Assert.Equal(a1, arc01.Event);
        Assert.Equal(b.GetTransition("t1"), arc01.Transition);
        Assert.Empty(arc01.Explanation);
        Assert.Equal(m1, arc01.To);

        // Four arcs M1 -> {M2,M3,M4,M5} labelled t2 (compare by marking value equality, not text order).
        var arcs1 = brg.EdgesFrom(m1);
        Assert.Equal(4, arcs1.Count);
        Assert.All(arcs1, e => Assert.Equal(a2, e.Event));
        foreach (var target in new[] { m2, m3, m4, m5 })
            Assert.Contains(arcs1, e => e.To.Equals(target));
        Assert.Equal(4, arcs1.Select(e => e.To).Distinct().Count());

        // Diagnosis via the graph equals the batch diagnoser (Algorithm 5.4).
        foreach (var w in new[] { Array.Empty<AbstractEvent>(), new[] { a1 }, new[] { a1, a2 }, new[] { a1, a2, a2 } })
        {
            var viaGraph = brg.Diagnose(w);
            var batch = diag.Diagnose(w);
            Assert.Equal(batch["Tf1"], viaGraph["Tf1"]);
            Assert.Equal(batch["Tf2"], viaGraph["Tf2"]);
        }

        Assert.Throws<InvalidOperationException>(() => brg.Diagnose(new[] { a2 }));
    }

    [Fact]
    public void CyclicExample_DiagnosisAndCyclicBrg_TrackJVectorsOnline()
    {
        var (b, lpn, diag, a1, a2) = BuildCyclicExample();

        Assert.Equal(DiagnosisState.NoFault, diag.Diagnose(Array.Empty<AbstractEvent>())["Tf1"]);
        Assert.Equal(DiagnosisState.FaultPossible, diag.Diagnose(new[] { a1 })["Tf1"]);
        Assert.Equal(DiagnosisState.FaultCertain, diag.Diagnose(new[] { a1, a2 })["Tf1"]);
        Assert.Equal(DiagnosisState.FaultCertain, diag.Diagnose(new[] { a1, a2, a1, a2 })["Tf1"]);

        var brg = diag.BuildBasisReachabilityGraph();
        var m0 = M(b, ("p1", 1));
        var m1 = M(b, ("p2", 1));
        Assert.Equal(2, brg.Markings.Count);
        Assert.Equal(2, brg.Edges.Count);
        // x(M0) = 0 but after t1 t2 the same basis marking M0 has j-vector [1] -> Delta = 3 (Example 5.6).
        Assert.False(brg.FaultFeasibility[m0]["Tf1"]);
        Assert.True(brg.FaultFeasibility[m1]["Tf1"]);
        Assert.Equal(DiagnosisState.NoFault, brg.Diagnose(Array.Empty<AbstractEvent>())["Tf1"]);
        Assert.Equal(DiagnosisState.FaultCertain, brg.Diagnose(new[] { a1, a2 })["Tf1"]);

        // The arc M1 -> M0 carries the explanation e3 = 1.
        var arc = brg.EdgesFrom(m1).Single();
        Assert.Equal(m0, arc.To);
        Assert.Equal(1, Count(arc.Explanation, b.GetTransition("e3")));
    }

    [Fact]
    public void Brg_LimitExceeded_Throws()
    {
        var (_, _, diag, _, _) = BuildProductionLine();
        Assert.Throws<StateSpaceLimitExceededException>(() => diag.BuildBasisReachabilityGraph(maxMarkings: 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => diag.BuildBasisReachabilityGraph(maxMarkings: 0));
    }

    // ---------------------------------------------------------------------------------------------
    // Online observer
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Observer_StepByStep_MatchesBatchDiagnosis()
    {
        var (_, _, diag, a1, a2) = BuildProductionLine();
        var obs = diag.CreateObserver();
        Assert.Equal(DiagnosisState.NoFault, obs.Diagnose()["Tf1"]);
        Assert.Equal(DiagnosisState.FaultPossible, obs.Diagnose()["Tf2"]);
        Assert.Empty(obs.ObservedWord);

        var s1 = obs.Observe(a1);
        Assert.Single(s1);
        Assert.Equal(DiagnosisState.FaultPossible, obs.Diagnose()["Tf1"]);

        var s2 = obs.Observe(a2);
        Assert.Equal(4, s2.Count);
        Assert.Equal(DiagnosisState.FaultUncertain, obs.Diagnose()["Tf1"]);
        Assert.Equal(DiagnosisState.FaultUncertain, obs.Diagnose()["Tf2"]);

        var s3 = obs.Observe(a2);
        Assert.Single(s3);
        Assert.Equal(DiagnosisState.FaultCertain, obs.Diagnose()["Tf1"]);
        Assert.Equal(new AbstractEvent[] { a1, a2, a2 }, obs.ObservedWord);

        // States property agrees with the batch consistent basis markings.
        var batch = diag.ConsistentBasisMarkings(new[] { a1, a2, a2 });
        Assert.Equal(batch.Count, obs.States.Count);
        foreach (var bm in batch)
            Assert.Contains(obs.States, s => s.Marking.Equals(bm.Marking) && SameVector(s.Justification, bm.Justification));

        obs.Reset();
        Assert.Empty(obs.ObservedWord);
        Assert.Equal(DiagnosisState.NoFault, obs.Diagnose()["Tf1"]);

        // Non-generatable observation empties the state set and makes Diagnose throw until reset.
        obs.Observe(a2);
        Assert.Empty(obs.States);
        Assert.Throws<InvalidOperationException>(() => obs.Diagnose());
        obs.Reset();
        Assert.Single(obs.States);
    }

    // ---------------------------------------------------------------------------------------------
    // Validation and edge cases
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Constructor_CyclicUnobservableSubnet_Throws()
    {
        // e1: p -> q, e2: q -> p forms a cycle in the unobservable subnet.
        var p = new Place("p");
        var q = new Place("q");
        var e1 = new PetriTransition("e1");
        var e2 = new PetriTransition("e2");
        var net = new PetriNet(new[] { new Arc(p, e1), new Arc(e1, q), new Arc(q, e2), new Arc(e2, p) }, "Cyclic");
        var lpn = new LabeledPetriNet(net, new Dictionary<PetriTransition, AbstractEvent>(), new PetriMarking(new (Place, uint)[] { (p, 1) }));
        var faults = new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { e1 } };
        var ex = Assert.Throws<ArgumentException>(() => new BasisMarkingDiagnoser(lpn, faults));
        Assert.Contains("cycle", ex.Message);
    }

    [Fact]
    public void Constructor_SelfLoopUnobservable_Throws()
    {
        var p = new Place("p");
        var e1 = new PetriTransition("e1");
        var net = new PetriNet(new[] { new Arc(p, e1), new Arc(e1, p) }, "SelfLoop");
        var lpn = new LabeledPetriNet(net, new Dictionary<PetriTransition, AbstractEvent>(), new PetriMarking(new (Place, uint)[] { (p, 1) }));
        var faults = new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { e1 } };
        Assert.Throws<ArgumentException>(() => new BasisMarkingDiagnoser(lpn, faults));
    }

    [Fact]
    public void Constructor_InvalidFaultClasses_Throw()
    {
        var (_, lpn, _, _, _) = BuildProductionLine();
        var t1 = lpn.Net.Transitions.First(t => lpn.Label(t).Equals(new Event("a1", Controllability.Controllable)));

        // Observable fault transition.
        Assert.Throws<ArgumentException>(() => new BasisMarkingDiagnoser(lpn,
            new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { t1 } }));

        // Transition not in the net.
        Assert.Throws<ArgumentException>(() => new BasisMarkingDiagnoser(lpn,
            new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { new PetriTransition("ghost") } }));

        // Null arguments.
        Assert.Throws<ArgumentNullException>(() => new BasisMarkingDiagnoser(null!, new Dictionary<string, IReadOnlyCollection<PetriTransition>>()));
        Assert.Throws<ArgumentNullException>(() => new BasisMarkingDiagnoser(lpn, null!));

        // Empty class is allowed and always diagnosed NoFault.
        var diag = new BasisMarkingDiagnoser(lpn, new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["Empty"] = Array.Empty<PetriTransition>() });
        Assert.Equal(DiagnosisState.NoFault, diag.Diagnose(Array.Empty<AbstractEvent>())["Empty"]);
    }

    [Fact]
    public void MinimalExplanations_InvalidArguments_Throw()
    {
        var (b, lpn, diag, _, _) = BuildProductionLine();
        var t2 = b.GetTransition("t2");
        var m0 = M(b, ("p1", 1), ("p13", 1), ("p14", 1));
        Assert.Throws<ArgumentNullException>(() => diag.MinimalExplanations(null!, t2));
        Assert.Throws<ArgumentNullException>(() => diag.MinimalExplanations(m0, null!));
        Assert.Throws<ArgumentException>(() => diag.MinimalExplanations(m0, new PetriTransition("ghost")));
        // Unobservable target rejected by the public API.
        Assert.Throws<ArgumentException>(() => diag.MinimalExplanations(m0, b.GetTransition("e3")));
        // Omega marking rejected.
        var omega = m0.With(b.GetPlace("p1"), null);
        Assert.Throws<ArgumentException>(() => diag.MinimalExplanations(omega, t2));
    }

    [Fact]
    public void Diagnose_InvalidWords_Throw()
    {
        var (_, _, diag, a1, _) = BuildProductionLine();
        Assert.Throws<ArgumentNullException>(() => diag.Diagnose(null!));
        Assert.Throws<ArgumentException>(() => diag.Diagnose(new AbstractEvent[] { null! }));
        Assert.Throws<ArgumentException>(() => diag.Diagnose(new[] { Epsilon.EpsilonEvent }));
        Assert.Throws<ArgumentException>(() => diag.ConsistentBasisMarkings(new[] { Epsilon.EpsilonEvent }));
    }

    [Fact]
    public void BackwardConflictFreeAcyclic_Subnet_HasUniqueMinimalExplanation()
    {
        // Theorem 3.3: acyclic + backward conflict-free unobservable subnet => |Y_min(M,t)| = 1.
        // Chain p1 -e1-> p2 -e2-> p3, observable t: p3 -> p4. Each place has one input unobservable transition.
        var p1 = new Place("p1"); var p2 = new Place("p2"); var p3 = new Place("p3"); var p4 = new Place("p4");
        var e1 = new PetriTransition("e1"); var e2 = new PetriTransition("e2"); var t = new PetriTransition("t");
        var net = new PetriNet(new[]
        {
            new Arc(p1, e1), new Arc(e1, p2), new Arc(p2, e2), new Arc(e2, p3), new Arc(p3, t, 2), new Arc(t, p4),
        }, "BCF");
        var ev = new Event("a", Controllability.Controllable);
        var lpn = new LabeledPetriNet(net, new Dictionary<PetriTransition, AbstractEvent> { [t] = ev }, new PetriMarking(new (Place, uint)[] { (p1, 2) }));
        var diag = new BasisMarkingDiagnoser(lpn, new Dictionary<string, IReadOnlyCollection<PetriTransition>>());
        var ex = diag.MinimalExplanations(new PetriMarking(new (Place, uint)[] { (p1, 2) }), t);
        Assert.Single(ex);
        Assert.Equal(2, Count(ex.Single(), e1));
        Assert.Equal(2, Count(ex.Single(), e2));
    }

    [Fact]
    public void WeightedUnobservableArcs_ExplanationCountsRespectWeights()
    {
        // e1: p1 -> p2 (weight 2 output); t: p2 -> p3 requires 3 tokens. Minimal explanation fires e1 twice (4 tokens).
        var p1 = new Place("p1"); var p2 = new Place("p2"); var p3 = new Place("p3");
        var e1 = new PetriTransition("e1"); var t = new PetriTransition("t");
        var net = new PetriNet(new[]
        {
            new Arc(p1, e1), new Arc(e1, p2, 2), new Arc(p2, t, 3), new Arc(t, p3),
        }, "Weighted");
        var ev = new Event("a", Controllability.Controllable);
        var lpn = new LabeledPetriNet(net, new Dictionary<PetriTransition, AbstractEvent> { [t] = ev }, new PetriMarking(new (Place, uint)[] { (p1, 3) }));
        var diag = new BasisMarkingDiagnoser(lpn, new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { e1 } });
        var ex = diag.MinimalExplanations(new PetriMarking(new (Place, uint)[] { (p1, 3) }), t);
        Assert.Single(ex);
        Assert.Equal(2, Count(ex.Single(), e1));
        // After observing a, the justification contains e1 twice -> fault certain.
        Assert.Equal(DiagnosisState.FaultCertain, diag.Diagnose(new[] { ev })["F"]);
    }

    [Fact]
    public void NonInjectiveLabelling_BranchesOverAllTransitionsWithTheLabel()
    {
        // Two observable transitions share label 'a': tA: p1->p2, tB: p1->p3. Silent e: p2->p4 (fault).
        var p1 = new Place("p1"); var p2 = new Place("p2"); var p3 = new Place("p3"); var p4 = new Place("p4");
        var tA = new PetriTransition("tA"); var tB = new PetriTransition("tB"); var e = new PetriTransition("e");
        var net = new PetriNet(new[]
        {
            new Arc(p1, tA), new Arc(tA, p2), new Arc(p1, tB), new Arc(tB, p3), new Arc(p2, e), new Arc(e, p4),
        }, "NonInjective");
        var a = new Event("a", Controllability.Controllable);
        var lpn = new LabeledPetriNet(net, new Dictionary<PetriTransition, AbstractEvent> { [tA] = a, [tB] = a }, new PetriMarking(new (Place, uint)[] { (p1, 1) }));
        var diag = new BasisMarkingDiagnoser(lpn, new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { e } });

        var pairs = diag.ConsistentBasisMarkings(new[] { a });
        Assert.Equal(2, pairs.Count); // one basis marking per observable transition
        // Fault possible (e firable from the p2 branch) but not in any justification -> state 1.
        Assert.Equal(DiagnosisState.FaultPossible, diag.Diagnose(new[] { a })["F"]);

        var brg = diag.BuildBasisReachabilityGraph();
        Assert.Equal(DiagnosisState.FaultPossible, brg.Diagnose(new[] { a })["F"]);
    }

    // ---------------------------------------------------------------------------------------------
    // Seeded random cross-checks against brute force
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Generates a small random net whose unobservable subnet is acyclic by construction: every place has a
    /// rank, and each unobservable transition consumes only lower-ranked places and produces only higher-ranked
    /// places, so every directed path strictly increases rank. Observable transitions may be arbitrary and may
    /// share labels (non-injective labelling).
    /// </summary>
    private static (LabeledPetriNet Lpn, Dictionary<string, IReadOnlyCollection<PetriTransition>> Faults, List<Event> Pool)
        RandomNet(Random rng)
    {
        int np = rng.Next(3, 6);
        var places = Enumerable.Range(0, np).Select(i => new Place("p" + i)).ToArray();
        var rank = places.Select(_ => rng.Next(0, 4)).ToArray();
        rank[0] = 0; // guarantee a rank-0 place so every unobservable transition can have an input

        var b = new PetriNetBuilder("Random");
        foreach (var p in places) b.Place(p);

        int nu = rng.Next(2, 5);
        var unobservable = new List<PetriTransition>();
        for (int i = 0; i < nu; i++)
        {
            var t = new PetriTransition("u" + i);
            b.Transition(t);
            unobservable.Add(t);
            int tr = rng.Next(1, 4);
            var inputs = Enumerable.Range(0, np).Where(k => rank[k] < tr).ToArray();
            var outputs = Enumerable.Range(0, np).Where(k => rank[k] > tr).ToArray();
            // At least one input (no silent sources) so silent firings are bounded; unit silent weights.
            int ni = rng.Next(1, Math.Min(2, inputs.Length) + 1);
            int no = outputs.Length == 0 ? 0 : rng.Next(0, Math.Min(1, outputs.Length) + 1);
            foreach (var k in inputs.OrderBy(_ => rng.Next()).Take(ni))
                b.Arc(places[k], t);
            foreach (var k in outputs.OrderBy(_ => rng.Next()).Take(no))
                b.Arc(t, places[k]);
        }

        var pool = new List<Event> { new Event("a", Controllability.Controllable), new Event("b", Controllability.Controllable) };
        int noObs = rng.Next(1, 4);
        for (int i = 0; i < noObs; i++)
        {
            var t = new PetriTransition("o" + i);
            b.Transition(t);
            int ni = rng.Next(0, Math.Min(2, np) + 1);
            int no = rng.Next(0, Math.Min(2, np) + 1);
            foreach (var k in Enumerable.Range(0, np).OrderBy(_ => rng.Next()).Take(ni))
                b.Arc(places[k], t, (uint)rng.Next(1, 3));
            foreach (var k in Enumerable.Range(0, np).OrderBy(_ => rng.Next()).Take(no))
                b.Arc(t, places[k], (uint)rng.Next(1, 3));
        }

        var net = b.Build();
        // Ensure at least one arc exists so the net is non-trivial; if empty, add a self-contained observable.
        if (!net.Transitions.Any())
        {
            b.Arc(places[0], new PetriTransition("fallback"));
            b.Arc(new PetriTransition("fallback"), places[0]);
            net = b.Build();
        }

        var m0 = b.CreateMarking(places.Select(p => (p.Alias, (uint)rng.Next(0, 3))).ToArray());
        var labels = new Dictionary<PetriTransition, AbstractEvent>();
        foreach (var t in net.Transitions)
        {
            if (t.Alias.StartsWith("o") || t.Alias == "fallback")
                labels[t] = pool[rng.Next(pool.Count)];
        }

        var lpn = new LabeledPetriNet(net, labels, m0);

        // Fault classes: a random subset of unobservable transitions split into 1-2 classes.
        var faultTransitions = unobservable.Where(t => net.Transitions.Contains(t) && rng.Next(2) == 0).ToList();
        var faults = new Dictionary<string, IReadOnlyCollection<PetriTransition>>();
        if (faultTransitions.Count > 0)
        {
            var f1 = faultTransitions.Where((_, i) => i % 2 == 0).ToList();
            var f2 = faultTransitions.Where((_, i) => i % 2 == 1).ToList();
            if (f1.Count > 0) faults["F1"] = f1;
            if (f2.Count > 0) faults["F2"] = f2;
        }
        if (faults.Count == 0) faults["F1"] = Array.Empty<PetriTransition>();

        return (lpn, faults, pool);
    }

    [Fact]
    public void RandomNets_DiagnosisAndBasisMarkings_MatchBruteForce()
    {
        int checkedWords = 0;
        for (int seed = 0; seed < 120; seed++)
        {
            var rng = new Random(seed);
            var (lpn, faults, pool) = RandomNet(rng);
            var diag = new BasisMarkingDiagnoser(lpn, faults);

            for (int trial = 0; trial < 6; trial++)
            {
                int len = rng.Next(0, 4);
                var word = Enumerable.Range(0, len).Select(_ => (AbstractEvent)pool[rng.Next(pool.Count)]).ToArray();

                var brute = BruteForce(lpn, faults, word, cap: 30);
                Assert.False(brute.Truncated, $"Brute force hit the firing cap (seed {seed}); increase cap or shrink net.");

                if (!brute.Generatable)
                {
                    Assert.Empty(diag.ConsistentBasisMarkings(word));
                    Assert.Throws<InvalidOperationException>(() => diag.Diagnose(word));
                    continue;
                }

                checkedWords++;
                var actual = diag.Diagnose(word);
                foreach (var name in faults.Keys)
                    Assert.Equal(brute.States[name], actual[name]);

                // Minimal (basis marking, j-vector) pairs agree as a set.
                var pairs = diag.ConsistentBasisMarkings(word);
                Assert.Equal(brute.MinimalPairs.Count, pairs.Count);
                foreach (var (mk, y) in brute.MinimalPairs)
                    Assert.Contains(pairs, bm => bm.Marking.Equals(mk) && SameVector(bm.Justification, y));
            }
        }

        Assert.True(checkedWords > 100, $"Expected many generatable words to be cross-checked, got {checkedWords}.");
    }

    [Fact]
    public void RandomNets_MinimalExplanations_AreSoundMinimalAndComplete()
    {
        for (int seed = 100; seed < 180; seed++)
        {
            var rng = new Random(seed);
            var (lpn, _, _) = RandomNet(rng);
            var diag = new BasisMarkingDiagnoser(lpn, new Dictionary<string, IReadOnlyCollection<PetriTransition>>());
            var net = lpn.Net;
            var silent = net.Transitions.Where(t => lpn.Label(t).Equals(Epsilon.EpsilonEvent)).ToList();
            var observable = net.Transitions.Where(t => !lpn.Label(t).Equals(Epsilon.EpsilonEvent)).ToList();
            if (observable.Count == 0) continue;

            // Reach a few markings by random firing, then check explanations of each observable transition.
            var m = lpn.InitialMarking;
            for (int step = 0; step < 4; step++)
            {
                var enabled = net.EnabledTransitions(m).ToList();
                if (enabled.Count == 0) break;
                m = net.Fire(m, enabled[rng.Next(enabled.Count)]);

                foreach (var t in observable)
                {
                    var explanations = diag.MinimalExplanations(m, t);

                    // Soundness: firing the e-vector (in topological order) enables t; and pairwise incomparable.
                    var list = explanations.ToList();
                    for (int i = 0; i < list.Count; i++)
                    {
                        var reached = FireVector(net, silent, m, list[i]);
                        Assert.True(net.IsEnabled(reached, t), $"Explanation does not enable target (seed {seed}).");
                        for (int j = 0; j < list.Count; j++)
                        {
                            if (i == j) continue;
                            Assert.False(Dominates(list[i], list[j]), $"Non-minimal explanation pair (seed {seed}).");
                        }
                    }

                    // Completeness vs brute force: enumerate all unobservable sequences up to a cap that enable t.
                    var bruteMinimal = BruteMinimalExplanations(net, silent, m, t, cap: 30);
                    AssertVectorSetEqual(bruteMinimal, list);
                }
            }
        }
    }

    private static bool Dominates(IReadOnlyDictionary<PetriTransition, int> a, IReadOnlyDictionary<PetriTransition, int> b)
    {
        foreach (var k in a.Keys.Concat(b.Keys).Distinct())
            if (Count(a, k) < Count(b, k)) return false;
        return true;
    }

    private static PetriMarking FireVector(PetriNet net, List<PetriTransition> silent, PetriMarking m, IReadOnlyDictionary<PetriTransition, int> vector)
    {
        // Fire in a topological order of the acyclic silent subnet (repeatedly pick a transition whose input
        // places have no remaining silent producer).
        var remaining = new HashSet<PetriTransition>(silent);
        var order = new List<PetriTransition>();
        while (remaining.Count > 0)
        {
            var pick = remaining.First(t => net.Inputs(t).All(p => !net.Inputs(p).Any(prod => remaining.Contains(prod))));
            remaining.Remove(pick);
            order.Add(pick);
        }

        var cur = m;
        foreach (var t in order)
            for (int k = 0; k < Count(vector, t); k++)
                cur = net.Fire(cur, t);
        return cur;
    }

    private static List<Dictionary<PetriTransition, int>> BruteMinimalExplanations(
        PetriNet net, List<PetriTransition> silent, PetriMarking m, PetriTransition target, int cap)
    {
        var found = new List<Dictionary<PetriTransition, int>>();
        var places = net.Places.OrderBy(p => p.Alias, StringComparer.Ordinal).ToArray();
        var silentArr = silent.OrderBy(t => t.Alias, StringComparer.Ordinal).ToArray();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        string Key(PetriMarking cur, Dictionary<PetriTransition, int> y) =>
            string.Join(",", places.Select(p => cur[p])) + "#" +
            string.Join(",", silentArr.Select(t => y.TryGetValue(t, out var c) ? c : 0));

        void Dfs(PetriMarking cur, Dictionary<PetriTransition, int> y)
        {
            if (!visited.Add(Key(cur, y))) return;

            if (net.IsEnabled(cur, target))
            {
                found.Add(new Dictionary<PetriTransition, int>(y));
                return; // extensions are dominated
            }
            foreach (var t in silent)
            {
                if (t == target) continue;
                int c = y.TryGetValue(t, out var v) ? v : 0;
                if (c >= cap) continue;
                if (!net.IsEnabled(cur, t)) continue;
                var y2 = new Dictionary<PetriTransition, int>(y) { [t] = c + 1 };
                Dfs(net.Fire(cur, t), y2);
            }
        }

        Dfs(m, new Dictionary<PetriTransition, int>());

        bool StrictlyDominates(Dictionary<PetriTransition, int> a, Dictionary<PetriTransition, int> b)
        {
            bool strict = false;
            foreach (var k in a.Keys.Concat(b.Keys).Distinct())
            {
                int av = a.TryGetValue(k, out var x) ? x : 0;
                int bv = b.TryGetValue(k, out var w) ? w : 0;
                if (av < bv) return false;
                if (av > bv) strict = true;
            }
            return strict;
        }

        // e is non-minimal if it is strictly greater than another found explanation vector.
        return found.Where(e => !found.Any(o => StrictlyDominates(e, o))).ToList();
    }

    [Fact]
    public void RandomBoundedNets_BrgDiagnosis_MatchesBatchAndBruteForce()
    {
        for (int seed = 200; seed < 280; seed++)
        {
            var rng = new Random(seed);
            var (lpn, faults, pool) = RandomNet(rng);
            var diag = new BasisMarkingDiagnoser(lpn, faults);

            BasisReachabilityGraph brg;
            try
            {
                brg = diag.BuildBasisReachabilityGraph(maxMarkings: 500);
            }
            catch (StateSpaceLimitExceededException)
            {
                continue; // unbounded basis marking set; skip
            }

            for (int trial = 0; trial < 5; trial++)
            {
                int len = rng.Next(0, 4);
                var word = Enumerable.Range(0, len).Select(_ => (AbstractEvent)pool[rng.Next(pool.Count)]).ToArray();
                var brute = BruteForce(lpn, faults, word, cap: 30);
                if (brute.Truncated || !brute.Generatable) continue;

                var viaGraph = brg.Diagnose(word);
                var batch = diag.Diagnose(word);
                foreach (var name in faults.Keys)
                {
                    Assert.Equal(brute.States[name], viaGraph[name]);
                    Assert.Equal(batch[name], viaGraph[name]);
                }
            }
        }
    }
}
