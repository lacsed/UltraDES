using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class CoreFixesAndPerfTests
{
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);
    private static readonly State Start = new("start");
    private static readonly State End = new("end", Marking.Marked);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReductionAndLocalization_RetainDisabledEventsAndTerminalRows(bool localize)
    {
        var plant = new DFA(new Transition[] { (Start, A, End), (Start, B, Start) }, Start, "P");
        var spec = new DFA(new Transition[] { (Start, A, End) }, Start, "S", new[] { B });
        var result = localize
            ? Assert.Single(DFA.LocalizeSupervisor(plant, spec, new[] { plant }))
            : DFA.ReduceSupervisor(plant, spec);

        Assert.Contains(B, result.Events);
        Assert.DoesNotContain(result.Transitions, t => t.Trigger == B);
        var closed = plant.ParallelCompositionWith(result);
        Assert.Equal((false, false), RunWord(closed, B));
        Assert.True(AreLanguageEquivalent(spec, closed));
    }

    [Fact]
    public void TerminalOnlySupervisor_StillDisablesTheEntireAlphabet()
    {
        var plant = new DFA(new Transition[] { (End, A, End) }, End, "P");
        var supervisor = new DFA(Array.Empty<Transition>(), End, "S", new[] { A });
        var local = Assert.Single(DFA.LocalizeSupervisor(plant, supervisor, new[] { plant }));
        foreach (var result in new[] { local, DFA.ReduceSupervisor(plant, supervisor) })
        {
            Assert.Equal(A, Assert.Single(result.Events));
            Assert.Empty(plant.ParallelCompositionWith(result).Transitions);
        }
    }

    [Fact]
    public void SimplifyingAfterCoaccessibility_ReservesIndexZeroForTheInitialState()
    {
        var middle = new State("middle");
        var original = new DFA(new Transition[] { (Start, A, middle), (middle, B, End), (End, U, Start) }, Start, "G");
        var filtered = original.CoaccessiblePart;
        var flat = filtered.SimplifyStatesName(out var map);
        Assert.Equal(map[Start], flat.InitialState);
        Assert.Equal("0", flat.InitialState.ToString());
        Assert.True(AreLanguageEquivalent(original, flat));
        Assert.True(AreLanguageEquivalent(original, filtered));
    }

    [Fact]
    public void PrefixClosure_PreservesDistinctIndicesAndUnusedEvents()
    {
        var q = new State("q");
        var marked = new State("q", Marking.Marked);
        var g = new DFA(new Transition[] { (q, A, marked), (marked, B, End) }, q, "G", new[] { U });
        var prefix = g.PrefixClosure;
        Assert.Equal(3, prefix.Size);
        Assert.Equal(3, prefix.States.Distinct().Count());
        Assert.All(prefix.States, s => Assert.True(s.IsMarked));
        Assert.Contains(U, prefix.Events);
        Assert.Equal((true, true), RunWord(prefix, A, B));
        Assert.Equal((false, false), RunWord(prefix, A, A));
        Assert.Equal((false, false), RunWord(prefix, B));
        Assert.False(g.InitialState.IsMarked);
    }

    [Fact]
    public void EmptyOperands_AnnihilateProductsAndParallelCompositionsInEitherOrder()
    {
        var empty = new DFA(new Transition[] { (Start, A, Start) }, Start, "Empty").CoaccessiblePart;
        var live = new DFA(new Transition[] { (End, B, End) }, End, "Live");
        foreach (var result in new[]
                 {
                     DFA.Product(empty, live), DFA.Product(live, empty),
                     empty.ParallelCompositionWith(live), live.ParallelCompositionWith(empty),
                     live.ParallelCompositionWith(empty, false).AccessiblePart,
                     DFA.Product(new[] { live, empty, live })
                 })
        {
            Assert.Equal(0, result.Size);
            Assert.Null(result.InitialState);
            Assert.Empty(result.States);
            Assert.Empty(result.Transitions);
            Assert.Empty(result.CoaccessiblePart.States);
            Assert.True(result.Events.ToHashSet().SetEquals(new[] { A, B }));
        }
    }

    [Fact]
    public void DiskMatrix_ConcurrentReadersSurviveClockEvictionsAndDirtyRows()
    {
        const int count = 101;
        using var matrix = new AdjacencyMatrixDiskImpl(count, 7, cacheCapacity: 2);
        for (var s = 0; s < count; ++s) matrix.Add(s, s % 7, (s + 1) % count);
        Parallel.For(0, 16, worker =>
        {
            for (var i = 0; i < count * 3; ++i)
            {
                var s = (worker + i * 13) % count;
                Assert.Equal((s + 1) % count, matrix[s, s % 7]);
                Assert.False(matrix.HasEvent(s, (s + 1) % 7));
                Assert.Equal((s % 7, (s + 1) % count), Assert.Single(matrix[s]));
            }
        });
    }

    [Fact]
    public void LocalModularSupervisor_SharedFilteredInputsAreNeverFlattenedInPlace()
    {
        var machine = new DFA(new Transition[] { (End, A, Start), (Start, U, End) }, End, "G");
        var shared = machine.ParallelCompositionWith(machine);
        var spec = machine.AccessiblePart;
        var specs = Enumerable.Repeat(spec, 3).ToArray();
        var before = LegacyBinaryWriter.SerializeToBytes(shared);
        Parallel.For(0, 4, i =>
        {
            var supervisors = i % 2 == 0
                ? DFA.LocalModularSupervisor(new[] { shared }, specs)
                : DFA.LocalModularSupervisor(new[] { shared }, specs, out _);
            var results = supervisors.ToArray();
            Assert.Equal(specs.Length, results.Length);
            Assert.All(results, s => Assert.True(AreLanguageEquivalent(machine, s)));
        });
        Assert.Equal(before, LegacyBinaryWriter.SerializeToBytes(shared));
    }

    [Fact]
    public void Clone_ExtraCapacityDoesNotChangePackingOrFilteredTransitions()
    {
        var g = new DFA(new Transition[] { (End, A, Start), (Start, U, End) }, End, "G");
        var composite = g.ParallelCompositionWith(g);
        var copy = composite.Clone(80);
        Assert.True(AreLanguageEquivalent(g, copy));
        Assert.True(copy.TransitionFunction(copy.InitialState, A).IsSome);
        Assert.True(AreLanguageEquivalent(g, copy.AccessiblePart.CoaccessiblePart.SimplifyStatesName()));
    }

    [Fact]
    public void LegacySupervisor_RepeatsControllabilityAfterRemovingBlockingStates()
    {
        var dead = new State("dead");
        var plant = new DFA(new Transition[] { (End, A, Start), (Start, U, dead), (Start, B, End) }, End, "G");
        var spec = new DFA(new Transition[] { (End, A, End), (End, U, End), (End, B, End) }, End, "S");
#pragma warning disable CS0618 // Exercise the legacy fixed point explicitly.
        var result = DFA.MonolithicSupervisorLegacy(plant, spec);
        var empty = DFA.MonolithicSupervisorLegacy(new DFA(new Transition[] { (End, U, dead) }, End, "P"), spec);
#pragma warning restore CS0618
        Assert.Equal(1, result.Size);
        Assert.Empty(result.Transitions);
        Assert.True(AreLanguageEquivalent(DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }), result));
        Assert.Equal(0, empty.Size);
        Assert.Null(empty.InitialState);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(257)]
    public void CompactRows_MatchReferenceBeforeAndAfterMutations(int events)
    {
        const int count = 9;
        var matrix = new AdjacencyMatrix(count, events);
        var reference = new Dictionary<(int, int), int>();
        for (var s = 0; s < count - 1; ++s)
        for (var e = events - 1; e >= 0; --e)
        {
            if (s != 0 && (e + s) % 5 != 0) continue;
            matrix.Add(s, e, reference[(s, e)] = (e + s) % count);
        }
        matrix.TrimExcess();
        Check();
        var clone = matrix.Clone();
        matrix.Remove(0, events - 1);
        reference.Remove((0, events - 1));
        Check();
        Assert.Equal((events - 1) % count, clone[0, events - 1]);
        matrix.Add(0, events - 1, reference[(0, events - 1)] = 3);
        Check();
        matrix.Add(count - 1, new[] { (0, 4), (0, 4) });
        reference[(count - 1, 0)] = 4;
        Check();

        void Check()
        {
            for (var s = 0; s < count; ++s)
            {
                var expected = new List<(int, int)>();
                for (var e = 0; e < events; ++e)
                {
                    var hit = reference.TryGetValue((s, e), out var target);
                    Assert.Equal(hit, matrix.HasEvent(s, e));
                    Assert.Equal(hit, matrix.TryGet(s, e, out var actual));
                    Assert.Equal(hit ? target : -1, actual);
                    if (hit) expected.Add((e, target));
                }
                var row = new List<(int, int)>();
                foreach (var edge in matrix.EnumerateTransitions(s)) row.Add(edge);
                Assert.Equal(expected, row);
                Assert.Equal(expected, matrix[s]);
            }
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(70)]
    public void CompactRows_DoNotChangeLegacyPayloadAndRebuildAfterLoading(int count)
    {
        var alphabet = Enumerable.Range(0, count).Select(i => new Event($"e{i}", Controllability.Controllable)).ToArray();
        var g = new DFA(new Transition[] { (Start, alphabet[0], End), (End, alphabet[1], Start) }, Start, "G", alphabet);
        var bytes = LegacyBinaryWriter.SerializeToBytes(g);
        Assert.True(g.TransitionFunction(Start, alphabet[0]).IsSome);
        Assert.Equal(bytes, LegacyBinaryWriter.SerializeToBytes(g));
        using var stream = new MemoryStream(bytes);
        var restored = LegacyBinaryReader.ReadAutomaton(stream);
        Assert.True(AreLanguageEquivalent(g, restored));
        Assert.Equal(g.Events, restored.Events);
    }

    [Fact]
    public void IndexedConstruction_EnumeratesOnceAndPreservesIsolatedInitialAndExplicitAlphabet()
    {
        const int count = 12000;
        var states = Enumerable.Range(0, count).Select(i => new State(i.ToString())).ToArray();
        var passes = 0;
        IEnumerable<Transition> Edges()
        {
            ++passes;
            for (var i = 1; i < count; ++i) yield return new Transition(states[i - 1], A, states[i]);
            yield return new Transition(states[0], A, states[1]);
            yield return new Transition(states[count - 1], U, states[0]);
        }

        var g = new DFA(Edges(), End, "large", new[] { B, A });
        Assert.Equal(1, passes);
        Assert.Equal(count + 1, g.Size);
        Assert.Equal(End, g.InitialState);
        Assert.Equal(new AbstractEvent[] { U, A, B }, g.Events);
        Assert.Equal(count, g.Transitions.Count());
        var step = g.TransitionFunction;
        Assert.True(step(End, A).IsNone);
        Assert.Equal(states[0], step(states[count - 1], U).Value);
        for (var i = 1; i < count; ++i) Assert.Equal(states[i], step(states[i - 1], A).Value);
        Assert.Throws<Exception>(() => new DFA(new Transition[] { (Start, A, End), (Start, A, Start) }, Start, "bad"));
    }

    [Fact]
    public void ReverseSearch_CombinesAllSharedPredecessorsAndImplicitPrivateLoops()
    {
        var other = new State("other");
        var dead = new State("dead");
        var left = new DFA(new Transition[] { (Start, A, other), (Start, B, End), (other, B, End) }, Start, "L");
        var right = new DFA(new Transition[] { (Start, U, other), (Start, B, End), (other, B, End), (End, U, dead) }, Start, "R");
        var product = left.ParallelCompositionWith(right, false);
        var coaccessible = product.CoaccessiblePart;
        Assert.Equal(5, coaccessible.Size);
        Assert.Equal((true, true), RunWord(coaccessible, A, U, B));
        Assert.Equal((true, true), RunWord(coaccessible, U, A, B));
        Assert.Equal((true, true), RunWord(coaccessible, B));
        Assert.Equal((false, false), RunWord(coaccessible, B, U));
        Assert.True(AreLanguageEquivalent(coaccessible, product.Trim));
    }

    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    public void PackedAndMultiWordSearch_KeepOnlySynchronizedMarkedTuples(int components)
    {
        var q = new State("q", Marking.Marked);
        var toggle = new DFA(new Transition[] { (End, A, q), (q, A, End) }, End, "T");
        var group = DFA.ParallelComposition(Enumerable.Repeat(toggle, components), false);
        var reachable = group.AccessiblePart;
        Assert.Equal(2, reachable.Size);
        Assert.Equal(2, reachable.CoaccessiblePart.Size);
        Assert.True(AreLanguageEquivalent(toggle, reachable));
        Assert.True(toggle.IsControllable(reachable));
    }
}
