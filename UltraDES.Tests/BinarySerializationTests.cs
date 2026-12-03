using System.Text;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class BinarySerializationTests
{
    private sealed class TempFileScope : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"ultrades-test-{Guid.NewGuid():N}.bin");

        public void Dispose()
        {
            if (File.Exists(Path))
                File.Delete(Path);
        }
    }

    private static Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>> BuildTransitionMap(DFA dfa)
    {
        var map = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>();
        foreach (var s in dfa.States)
            map[s] = new Dictionary<AbstractEvent, AbstractState>();

        foreach (var t in dfa.Transitions)
        {
            if (!map.TryGetValue(t.Origin, out var inner))
            {
                inner = new Dictionary<AbstractEvent, AbstractState>();
                map[t.Origin] = inner;
            }
            inner[t.Trigger] = t.Destination;
        }

        return map;
    }

    private static bool AreLanguageEquivalent(DFA a, DFA b)
    {
        var events = a.Events.Union(b.Events).Distinct().ToArray();
        var transA = BuildTransitionMap(a);
        var transB = BuildTransitionMap(b);

        var visited = new HashSet<(AbstractState, AbstractState)>();
        var queue = new Queue<(AbstractState, AbstractState)>();
        var start = (a.InitialState, b.InitialState);
        visited.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var (qa, qb) = queue.Dequeue();
            if (qa.IsMarked != qb.IsMarked)
                return false;

            var outA = transA[qa];
            var outB = transB[qb];

            foreach (var e in events)
            {
                var hasA = outA.TryGetValue(e, out var nextA);
                var hasB = outB.TryGetValue(e, out var nextB);
                if (hasA != hasB)
                    return false;

                if (hasA)
                {
                    var pair = (nextA!, nextB!);
                    if (visited.Add(pair))
                        queue.Enqueue(pair);
                }
            }
        }

        return true;
    }

    private static DFA RoundTrip(DFA original, out byte[] rawBytes)
    {
        using var tmp = new TempFileScope();
        original.SerializeAutomaton(tmp.Path);
        rawBytes = File.ReadAllBytes(tmp.Path);
        return DFA.DeserializeAutomaton(tmp.Path);
    }

    [Fact]
    public void RoundTrip_SimpleDfa_PreservesMetadataStatesEventsMarkingsAndLanguage()
    {
        var s0 = new State("idle", Marking.Marked);
        var s1 = new State("working", Marking.Unmarked);
        var s2 = new State("down_αβ", Marking.Unmarked);
        var start = new Event("start", Controllability.Controllable);
        var finish = new Event("finish", Controllability.Uncontrollable);
        var fail = new Event("fail_⚡", Controllability.Uncontrollable);
        var repair = new Event("repair", Controllability.Controllable);

        var original = new DFA(
            new[]
            {
                new Transition(s0, start, s1),
                new Transition(s1, finish, s0),
                new Transition(s1, fail, s2),
                new Transition(s2, repair, s0)
            },
            s0,
            "Machine_1");

        var copy = RoundTrip(original, out var rawBytes);

        // Verify ULDS magic + version 1 little-endian header.
        Assert.True(rawBytes.Length >= 6);
        Assert.Equal((byte)'U', rawBytes[0]);
        Assert.Equal((byte)'L', rawBytes[1]);
        Assert.Equal((byte)'D', rawBytes[2]);
        Assert.Equal((byte)'S', rawBytes[3]);
        Assert.Equal(1, BitConverter.ToUInt16(rawBytes, 4));

        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(original.Size, copy.Size);
        Assert.Equal(original.States.Count(), copy.States.Count());
        Assert.Equal(original.InitialState, copy.InitialState);
        Assert.True(copy.InitialState.IsMarked);
        Assert.Equal(original.MarkedStates.ToHashSet(), copy.MarkedStates.ToHashSet());

        var origEvents = original.Events.ToDictionary(e => e.ToString(), e => e.Controllability);
        var copyEvents = copy.Events.ToDictionary(e => e.ToString(), e => e.Controllability);
        Assert.Equal(origEvents, copyEvents);

        Assert.Equal(original.Transitions.ToHashSet(), copy.Transitions.ToHashSet());
        Assert.True(AreLanguageEquivalent(original, copy));
        Assert.True(DFA.Isomorphism(original, copy));
    }

    [Fact]
    public void RoundTrip_ManyStatesAndManyEvents_PreservesFullStructure()
    {
        const int numStates = 120;
        const int numEvents = 30;
        var rng = new Random(12345);

        var states = Enumerable.Range(0, numStates)
            .Select(i => new State($"q_{i}", i % 4 == 0 ? Marking.Marked : Marking.Unmarked))
            .ToArray();

        var events = Enumerable.Range(0, numEvents)
            .Select(i => new Event($"ev_{i}", i % 2 == 0 ? Controllability.Controllable : Controllability.Uncontrollable))
            .ToArray();

        var transitions = new List<Transition>();
        // Ensure every state and event participates in at least one transition.
        for (var i = 0; i < numStates; i++)
        {
            var next = (i + 1) % numStates;
            var ev = events[i % numEvents];
            transitions.Add(new Transition(states[i], ev, states[next]));

            // Add a few extra deterministic transitions per state.
            for (var k = 1; k <= 3; k++)
            {
                var extraEv = events[(i + k * 7) % numEvents];
                if (extraEv == ev) continue;
                var dest = rng.Next(0, numStates);
                transitions.Add(new Transition(states[i], extraEv, states[dest]));
            }
        }

        // Deduplicate by (Origin, Trigger) so DFA transitions are deterministic.
        var detTransitions = transitions
            .GroupBy(t => (t.Origin, t.Trigger))
            .Select(g => g.First())
            .ToArray();

        var original = new DFA(detTransitions, states[0], "LargeAutomaton");
        var copy = RoundTrip(original, out _);

        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(numStates, copy.Size);
        Assert.Equal(numEvents, copy.Events.Count());
        Assert.Equal(original.MarkedStates.Count(), copy.MarkedStates.Count());
        Assert.Equal(original.Transitions.Count(), copy.Transitions.Count());
        Assert.Equal(
            original.Events.ToDictionary(e => e.ToString(), e => e.Controllability),
            copy.Events.ToDictionary(e => e.ToString(), e => e.Controllability));
        Assert.True(AreLanguageEquivalent(original, copy));
    }

    [Fact]
    public void RoundTrip_LargeCompoundStateTuplesFromParallelComposition_PreservesCompoundStatesAndLanguage()
    {
        // Build 5 small automata and take their parallel composition to produce 5-tuple CompoundStates.
        var shared = new Event("sync", Controllability.Controllable);
        var components = new List<DFA>();

        for (var k = 0; k < 5; k++)
        {
            var s0 = new State($"m{k}_0", Marking.Marked);
            var s1 = new State($"m{k}_1", k % 2 == 0 ? Marking.Marked : Marking.Unmarked);
            var s2 = new State($"m{k}_2", Marking.Unmarked);
            var a = new Event($"a{k}", Controllability.Controllable);
            var b = new Event($"b{k}", Controllability.Uncontrollable);

            var g = new DFA(
                new[]
                {
                    new Transition(s0, a, s1),
                    new Transition(s1, shared, s2),
                    new Transition(s2, b, s0)
                },
                s0,
                $"M{k}");
            components.Add(g);
        }

        var composed = components[0].ParallelCompositionWith(components.Skip(1).ToArray());
        Assert.True(composed.Size > 10);
        Assert.IsType<CompoundState>(composed.InitialState);

        var copy = RoundTrip(composed, out _);

        Assert.Equal(composed.Name, copy.Name);
        Assert.Equal(composed.Size, copy.Size);
        Assert.Equal(composed.States.Count(), copy.States.Count());
        Assert.Equal(composed.Transitions.Count(), copy.Transitions.Count());
        Assert.IsType<CompoundState>(copy.InitialState);
        Assert.Equal(composed.InitialState.S.Length, copy.InitialState.S.Length);
        Assert.Equal(composed.InitialState.ToString(), copy.InitialState.ToString());
        Assert.Equal(5, copy.InitialState.ToString().Split('|').Length);
        Assert.Equal(composed.InitialState, copy.InitialState);
        Assert.Equal(composed.States.ToHashSet(), copy.States.ToHashSet());
        Assert.Equal(composed.MarkedStates.ToHashSet(), copy.MarkedStates.ToHashSet());
        Assert.True(AreLanguageEquivalent(composed, copy));

        // Also test an un-simplified 5-way product whose CompoundState has 5 direct components.
        var flatComposed = DFA.ParallelComposition(components, removeNoAccessibleStates: false);
        Assert.IsType<CompoundState>(flatComposed.InitialState);
        Assert.Equal(5, flatComposed.InitialState.S.Length);

        var flatCopy = RoundTrip(flatComposed, out _);
        Assert.Equal(flatComposed.Size, flatCopy.Size);
        Assert.IsType<CompoundState>(flatCopy.InitialState);
        Assert.Equal(5, flatCopy.InitialState.S.Length);
        Assert.Equal(flatComposed.InitialState, flatCopy.InitialState);
        Assert.True(AreLanguageEquivalent(flatComposed, flatCopy));
    }

    [Fact]
    public void RoundTrip_NestedCompoundStates_PreservesHierarchyAndExplicitMarking()
    {
        var a = new State("a", Marking.Unmarked);
        var b = new State("b", Marking.Marked);
        var c = new State("c", Marking.Unmarked);
        var inner = new CompoundState(new AbstractState[] { a, b }, Marking.Unmarked);
        // Outer compound state has explicit Marked marking even though components are unmarked.
        var nestedMarked = new CompoundState(new AbstractState[] { inner, c }, Marking.Marked);
        var nestedUnmarked = new CompoundState(new AbstractState[] { c, inner }, Marking.Unmarked);
        var ev = new Event("step", Controllability.Controllable);

        var original = new DFA(
            new[]
            {
                new Transition(nestedMarked, ev, nestedUnmarked),
                new Transition(nestedUnmarked, ev, nestedMarked)
            },
            nestedMarked,
            "NestedCompound");

        var copy = RoundTrip(original, out _);

        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(2, copy.Size);
        var init = Assert.IsType<CompoundState>(copy.InitialState);
        Assert.True(init.IsMarked);
        Assert.Equal(2, init.S.Length);
        var restoredInner = Assert.IsType<CompoundState>(init.S[0]);
        Assert.False(restoredInner.IsMarked);
        Assert.Equal(2, restoredInner.S.Length);
        Assert.Equal(nestedMarked, init);
        Assert.True(AreLanguageEquivalent(original, copy));
    }

    [Fact]
    public void RoundTrip_SingleStateNoTransitions_AndEmptyAutomaton()
    {
        var markedOnly = new State("s0", Marking.Marked);
        var singleMarked = new DFA(Array.Empty<Transition>(), markedOnly, "SingleMarked");
        var copyMarked = RoundTrip(singleMarked, out _);

        Assert.Equal("SingleMarked", copyMarked.Name);
        Assert.Equal(1, copyMarked.Size);
        Assert.Single(copyMarked.States);
        Assert.Empty(copyMarked.Transitions);
        Assert.True(copyMarked.InitialState.IsMarked);
        Assert.Equal(markedOnly, copyMarked.InitialState);
        Assert.True(AreLanguageEquivalent(singleMarked, copyMarked));

        var unmarkedOnly = new State("u0", Marking.Unmarked);
        var singleUnmarked = new DFA(Array.Empty<Transition>(), unmarkedOnly, "SingleUnmarked");
        var copyUnmarked = RoundTrip(singleUnmarked, out _);

        Assert.Equal("SingleUnmarked", copyUnmarked.Name);
        Assert.Equal(1, copyUnmarked.Size);
        Assert.False(copyUnmarked.InitialState.IsMarked);
        Assert.Empty(copyUnmarked.Transitions);

        // CoaccessiblePart of an automaton with no marked states produces an empty (Size == 0) DFA.
        var emptyDfa = singleUnmarked.CoaccessiblePart;
        Assert.Equal(0, emptyDfa.Size);
        Assert.Null(emptyDfa.InitialState);

        var copyEmpty = RoundTrip(emptyDfa, out _);
        Assert.Equal(emptyDfa.Name, copyEmpty.Name);
        Assert.Equal(0, copyEmpty.Size);
        Assert.Null(copyEmpty.InitialState);
        Assert.Empty(copyEmpty.States);
        Assert.Empty(copyEmpty.Transitions);
    }

    [Fact]
    public void Deserialize_LegacyBinaryFormatterStream_ThrowsClearNotSupportedException()
    {
        // Standard 17-byte MS-NRBF SerializedStreamHeader:
        // RecordType=0x00, TopId=1, HeaderId=-1, MajorVersion=1, MinorVersion=0
        var fullNrbfHeader = new byte[]
        {
            0x00,
            0x01, 0x00, 0x00, 0x00,
            0xFF, 0xFF, 0xFF, 0xFF,
            0x01, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x0C, 0x02, 0x00, 0x00, 0x00 // BinaryLibrary record start
        };

        using (var tmp = new TempFileScope())
        {
            File.WriteAllBytes(tmp.Path, fullNrbfHeader);

            var ex = Assert.Throws<NotSupportedException>(() => DFA.DeserializeAutomaton(tmp.Path));
            Assert.Contains("BinaryFormatter", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("no longer supported", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        // Minimal header fixture starting with 0x00 SerializedStreamHeader + root id 1.
        var minimalNrbfHeader = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00 };
        using (var tmp = new TempFileScope())
        {
            File.WriteAllBytes(tmp.Path, minimalNrbfHeader);

            var ex = Assert.Throws<NotSupportedException>(() => DFA.DeserializeAutomaton(tmp.Path));
            Assert.Contains("BinaryFormatter", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("no longer supported", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Deserialize_InvalidMagicTruncatedAndUnknownVersion_ThrowClearExceptions()
    {
        // 1. Invalid magic (e.g., XML or random bytes).
        using (var tmp = new TempFileScope())
        {
            File.WriteAllBytes(tmp.Path, Encoding.ASCII.GetBytes("NOPE123456"));
            var ex = Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(tmp.Path));
            Assert.Contains("ULDS", ex.Message);
        }

        // 2. Empty file.
        using (var tmp = new TempFileScope())
        {
            File.WriteAllBytes(tmp.Path, Array.Empty<byte>());
            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(tmp.Path));
        }

        // 3. Unknown ULDS version (version 99).
        using (var tmp = new TempFileScope())
        {
            using (var fs = File.Create(tmp.Path))
            using (var bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(Encoding.ASCII.GetBytes("ULDS"));
                bw.Write((ushort)99);
            }

            var ex = Assert.Throws<NotSupportedException>(() => DFA.DeserializeAutomaton(tmp.Path));
            Assert.Contains("99", ex.Message);
            Assert.Contains("1", ex.Message);
        }

        // 4. Truncated ULDS file (cut in the middle of a valid serialized DFA).
        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Unmarked);
        var e0 = new Event("e0", Controllability.Controllable);
        var dfa = new DFA(new[] { new Transition(s0, e0, s1) }, s0, "TruncateMe");

        using (var tmp = new TempFileScope())
        {
            dfa.SerializeAutomaton(tmp.Path);
            var full = File.ReadAllBytes(tmp.Path);
            // Cut off the last half of the payload.
            File.WriteAllBytes(tmp.Path, full.Take(full.Length / 2).ToArray());

            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(tmp.Path));
        }

        // 5. Out-of-range initial state index.
        using (var tmp = new TempFileScope())
        {
            using (var fs = File.Create(tmp.Path))
            using (var bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(Encoding.ASCII.GetBytes("ULDS"));
                bw.Write((ushort)1);
                bw.Write("BadInit");
                bw.Write(0); // 0 events
                bw.Write(1); // 1 state
                bw.Write((byte)0); // StateKindSimple
                bw.Write((byte)0); // Unmarked
                bw.Write("q0");
                bw.Write(5); // invalid initial state index
                bw.Write(0); // 0 transitions
            }

            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(tmp.Path));
        }
    }

    [Fact]
    public void RoundTrip_NonTrivialDfa_MinimalAgreesOnOriginalAndCopy()
    {
        // Classic 6-state DFA with cyclic equivalent states that minimizes to 3 states.
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Marked);
        var q5 = new State("q5", Marking.Unmarked);
        var e0 = new Event("0", Controllability.Controllable);
        var e1 = new Event("1", Controllability.Uncontrollable);

        var original = new DFA(
            new[]
            {
                new Transition(q0, e0, q1), new Transition(q0, e1, q2),
                new Transition(q1, e0, q0), new Transition(q1, e1, q3),
                new Transition(q2, e0, q4), new Transition(q2, e1, q5),
                new Transition(q3, e0, q4), new Transition(q3, e1, q5),
                new Transition(q4, e0, q4), new Transition(q4, e1, q5),
                new Transition(q5, e0, q5), new Transition(q5, e1, q5)
            },
            q0,
            "MinimalCheck");

        var copy = RoundTrip(original, out _);

        var origMin = original.Minimal;
        var copyMin = copy.Minimal;

        Assert.Equal(3, origMin.Size);
        Assert.Equal(origMin.Size, copyMin.Size);
        Assert.Equal(origMin.States.Count(), copyMin.States.Count());
        Assert.True(AreLanguageEquivalent(origMin, copyMin));
        Assert.True(DFA.Isomorphism(origMin, copyMin));
    }

    [Fact]
    public void RoundTrip_DeterminizedNfa_PreservesLanguageAndCompoundStates()
    {
        var q0 = new State("q0", Marking.Unmarked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);

        var nfa = new NFA(
            new[]
            {
                new Transition(q0, a, q0),
                new Transition(q0, a, q1),
                new Transition(q1, b, q2),
                new Transition(q2, a, q2)
            },
            q0,
            "SampleNfa");

        var det = nfa.Determinize;
        var copy = RoundTrip(det, out _);

        Assert.Equal(det.Name, copy.Name);
        Assert.Equal(det.Size, copy.Size);
        Assert.Equal(det.States.ToHashSet(), copy.States.ToHashSet());
        Assert.Equal(det.MarkedStates.ToHashSet(), copy.MarkedStates.ToHashSet());
        Assert.True(AreLanguageEquivalent(det, copy));
        Assert.Equal(det.Minimal.Size, copy.Minimal.Size);
    }
}
