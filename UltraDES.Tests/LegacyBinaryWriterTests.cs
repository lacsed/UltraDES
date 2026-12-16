using System.Reflection;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Byte-for-byte parity, v3 fixture, and fallback tests for <see cref="LegacyBinaryWriter"/>,
/// <see cref="DFA.SerializeAutomatonLegacy"/>, and <see cref="DFA.DeserializeAutomatonLegacy"/>.
/// </summary>
public class LegacyBinaryWriterTests
{
    private static readonly State S0 = new("idle", Marking.Marked);
    private static readonly State S1 = new("busy");
    private static readonly State S2 = new("down");
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Uncontrollable);
    private static readonly Event C = new("c", Controllability.Controllable);

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "LegacySerialization", name + ".bin");

    private static string V3FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "LegacySerialization", "v3", name + ".bin");

    private static byte[] SerializeWithBinaryFormatter(DFA dfa)
    {
        using var ms = new MemoryStream();
        new BinaryFormatter().Serialize(ms, dfa);
        return ms.ToArray();
    }

    private static DFA DeserializeWithBinaryFormatter(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return (DFA)new BinaryFormatter().Deserialize(ms);
    }

    private static DFA AssertByteForByteMatchesBinaryFormatter(DFA dfa, bool checkLanguageEquivalence = true)
    {
        var expected = SerializeWithBinaryFormatter(dfa);
        var actual = LegacyBinaryWriter.SerializeToBytes(dfa);

        AssertEqualBytes(expected, actual);

        // Verify safe NRBF reader also loads the output cleanly.
        using var ms = new MemoryStream(actual);
        var reloaded = LegacyBinaryReader.ReadAutomaton(ms);
        Assert.Equal(dfa.Name, reloaded.Name);
        Assert.Equal(dfa.Size, reloaded.Size);
        if (checkLanguageEquivalence)
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, reloaded));

        return reloaded;
    }

    private static void AssertEqualBytes(byte[] expected, byte[] actual)
    {
        if (expected.AsSpan().SequenceEqual(actual))
            return;

        var minLen = Math.Min(expected.Length, actual.Length);
        var diffIdx = minLen;
        for (var i = 0; i < minLen; i++)
        {
            if (expected[i] != actual[i])
            {
                diffIdx = i;
                break;
            }
        }

        Assert.Fail(
            $"Byte mismatch at offset {diffIdx} (expected length {expected.Length}, actual length {actual.Length}): " +
            $"expected=0x{(diffIdx < expected.Length ? expected[diffIdx].ToString("X2") : "--")}, " +
            $"actual=0x{(diffIdx < actual.Length ? actual[diffIdx].ToString("X2") : "--")}.");
    }

    private static DFA G1() => new(new[]
    {
        new Transition(S0, A, S1), new Transition(S1, B, S0), new Transition(S1, C, S2), new Transition(S2, A, S0)
    }, S0, "G1");

    private static DFA G2()
    {
        var t0 = new State("x", Marking.Marked);
        var t1 = new State("y");
        return new DFA(new[] { new Transition(t0, A, t1), new Transition(t1, C, t0) }, t0, "G2");
    }

    private static DFA Ring() => new(
        Enumerable.Range(0, 40).Select(i => new Transition(
            new State("q" + i, i % 5 == 0 ? Marking.Marked : Marking.Unmarked),
            i % 2 == 0 ? A : B,
            new State("q" + (i + 1) % 40, (i + 1) % 5 == 0 ? Marking.Marked : Marking.Unmarked))),
        new State("q0", Marking.Marked), "ring");

    private static DFA ManyEvents(int n)
    {
        var evs = Enumerable.Range(0, n)
            .Select(i => new Event("e" + i, i % 3 == 0 ? Controllability.Uncontrollable : Controllability.Controllable))
            .ToArray();
        var st = Enumerable.Range(0, 6)
            .Select(i => new State("s" + i, i % 2 == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var trs = Enumerable.Range(0, n).Select(i => new Transition(st[i % 6], evs[i], st[(i * 7 + 1) % 6])).ToList();
        return new DFA(trs, st[0], "ev" + n);
    }

    private static DFA Component()
    {
        var p = new State("p", Marking.Marked);
        var q = new State("q");
        return new DFA(new[] { new Transition(p, A, q), new Transition(q, B, p) }, p, "comp");
    }

    private static DFA Restriction()
    {
        var r0 = new State("r0", Marking.Marked);
        var r1 = new State("r1");
        return new DFA(new[]
        {
            new Transition(r0, A, r1),
            new Transition(new State("r1", Marking.Marked), C, new State("r0", Marking.Marked))
        }, r0, "E");
    }

    private static DFA UnicodeAutomaton()
    {
        var shared = "αβγ_🚀";
        var u0 = new State(shared, Marking.Marked);
        var u1 = new State("日本語_ε_∅");
        var u2 = new State(new string(shared.ToCharArray())); // distinct string instance, equal content
        var ev0 = new Event(shared, Controllability.Controllable);
        var ev1 = new Event("λ_μ", Controllability.Uncontrollable);
        return new DFA(new[]
        {
            new Transition(u0, ev0, u1),
            new Transition(u1, ev1, u2),
            new Transition(u2, ev0, u0)
        }, u0, "Automaton_Ω");
    }

    private static DFA RandomDfa(int seed, int stateCount, int eventCount, double edgeProb)
    {
        var rng = new Random(seed);
        var states = Enumerable.Range(0, stateCount)
            .Select(i => new State("s" + i, rng.Next(2) == 0 ? Marking.Marked : Marking.Unmarked))
            .ToArray();
        var events = Enumerable.Range(0, eventCount)
            .Select(i => new Event("e" + i, rng.Next(2) == 0 ? Controllability.Controllable : Controllability.Uncontrollable))
            .ToArray();

        var transitions = new List<Transition>();
        for (var s = 0; s < stateCount; s++)
        {
            for (var e = 0; e < eventCount; e++)
            {
                if (rng.NextDouble() < edgeProb)
                    transitions.Add(new Transition(states[s], events[e], states[rng.Next(stateCount)]));
            }
        }

        return new DFA(transitions, states[0], $"rnd_{seed}_{stateCount}_{eventCount}");
    }

    public static IEnumerable<object[]> V3FixtureData()
    {
        yield return new object[] { "g1", (Func<DFA>)G1 };
        yield return new object[] { "g2", (Func<DFA>)G2 };
        yield return new object[] { "par", (Func<DFA>)(() => DFA.ParallelComposition(new[] { G1(), G2() })) };
        yield return new object[] { "par_with", (Func<DFA>)(() => G1().ParallelCompositionWith(G2())) };
        yield return new object[] { "sup", (Func<DFA>)(() => DFA.MonolithicSupervisor(new[] { G1(), G2() }, new[] { Restriction() }, false)) };
        yield return new object[] { "eps", (Func<DFA>)(() => new DFA(new[] { new Transition(S0, Epsilon.EpsilonEvent, S1), new Transition(S1, A, S0) }, S0, "WithEps")) };
        yield return new object[] { "empty_ev", (Func<DFA>)(() => new DFA(new[] { new Transition(S0, Empty.EmptyEvent, S1), new Transition(S1, A, S0) }, S0, "WithEmpty")) };
        yield return new object[] { "ring", (Func<DFA>)Ring };
        yield return new object[] { "ev20", (Func<DFA>)(() => ManyEvents(20)) };
        yield return new object[] { "ev40", (Func<DFA>)(() => ManyEvents(40)) };
        yield return new object[] { "ev70", (Func<DFA>)(() => ManyEvents(70)) };
        yield return new object[] { "trim", (Func<DFA>)(() => DFA.ParallelComposition(new[] { Component(), G1() }).Trim) };
        yield return new object[] { "single", (Func<DFA>)(() => new DFA(Array.Empty<Transition>(), S0, "single")) };
        yield return new object[] { "unicode", (Func<DFA>)UnicodeAutomaton };
    }

    public static IEnumerable<object[]> StandardAutomata()
    {
        yield return new object[] { "G1", (Func<DFA>)G1 };
        yield return new object[] { "G2", (Func<DFA>)G2 };
        yield return new object[] { "Ring", (Func<DFA>)Ring };
        yield return new object[] { "SingleNoTransitions", (Func<DFA>)(() => new DFA(Array.Empty<Transition>(), S0, "single")) };
        yield return new object[] { "Ev20_UInt", (Func<DFA>)(() => ManyEvents(20)) };
        yield return new object[] { "Ev40_BitMask", (Func<DFA>)(() => ManyEvents(40)) };
        yield return new object[] { "Ev70_BitArray", (Func<DFA>)(() => ManyEvents(70)) };
        yield return new object[]
        {
            "EpsilonEvent",
            (Func<DFA>)(() => new DFA(new[]
            {
                new Transition(S0, Epsilon.EpsilonEvent, S1),
                new Transition(S1, A, S0)
            }, S0, "WithEps"))
        };
        yield return new object[]
        {
            "EmptyEvent",
            (Func<DFA>)(() => new DFA(new[]
            {
                new Transition(S0, Empty.EmptyEvent, S1),
                new Transition(S1, A, S0)
            }, S0, "WithEmpty"))
        };
        yield return new object[] { "UnicodeAndRepeatedStrings", (Func<DFA>)UnicodeAutomaton };
        yield return new object[]
        {
            "NestedCompoundStates",
            (Func<DFA>)(() =>
            {
                var inner = new CompoundState(new AbstractState[] { S0, S1 }, Marking.Marked);
                var outer0 = new CompoundState(new AbstractState[] { inner, S2 }, Marking.Marked);
                var outer1 = new CompoundState(new AbstractState[] { S1, inner }, Marking.Unmarked);
                return new DFA(new[]
                {
                    new Transition(outer0, A, outer1),
                    new Transition(outer1, B, outer0)
                }, outer0, "NestedCompound");
            })
        };
        yield return new object[] { "ParallelComposition", (Func<DFA>)(() => DFA.ParallelComposition(new[] { G1(), G2() })) };
        yield return new object[] { "ParallelCompositionWith", (Func<DFA>)(() => G1().ParallelCompositionWith(G2())) };
        yield return new object[]
        {
            "ParallelCompositionWith_MixedBackends",
            (Func<DFA>)(() => G1().ParallelCompositionWith(ManyEvents(20)))
        };
        yield return new object[]
        {
            "ProductWith",
            (Func<DFA>)(() => G1().ProductWith(G2()))
        };
        yield return new object[]
        {
            "MonolithicSupervisor",
            (Func<DFA>)(() => DFA.MonolithicSupervisor(new[] { G1(), G2() }, new[] { Restriction() }, false))
        };
        yield return new object[]
        {
            "Trim",
            (Func<DFA>)(() => DFA.ParallelComposition(new[] { Component(), G1() }).Trim)
        };
        yield return new object[]
        {
            "Minimal",
            (Func<DFA>)(() => DFA.ParallelComposition(new[] { G1(), G2() }).Minimal)
        };
        yield return new object[]
        {
            "Projection",
            (Func<DFA>)(() => DFA.ParallelComposition(new[] { G1(), G2() }).Projection(B))
        };
    }

    [Theory]
    [MemberData(nameof(StandardAutomata))]
    public void LegacyBinaryWriter_MatchesBinaryFormatter_ByteForByte(string label, Func<DFA> factory)
    {
        _ = label;
        AssertByteForByteMatchesBinaryFormatter(factory());
    }

    [Theory]
    [InlineData(1, 8, 5, 0.4)]
    [InlineData(2, 12, 16, 0.3)]
    [InlineData(3, 15, 25, 0.25)]
    [InlineData(4, 20, 48, 0.15)]
    [InlineData(5, 25, 80, 0.1)]
    public void LegacyBinaryWriter_RandomAutomataAcrossAllSizes_MatchBinaryFormatterByteForByte(
        int seed, int stateCount, int eventCount, double edgeProb)
    {
        AssertByteForByteMatchesBinaryFormatter(RandomDfa(seed, stateCount, eventCount, edgeProb));
    }

    [Fact]
    public void LegacyBinaryWriter_LargeSinkStateRun_UsesObjectNullMultiple_ByteForByte()
    {
        // Build an automaton with > 260 states having no outgoing transitions so _internal contains
        // consecutive null runs exercising ObjectNull, ObjectNullMultiple256, and ObjectNullMultiple.
        const int sinkCount = 270;
        var transitions = new List<Transition>(sinkCount);
        for (var i = 0; i < sinkCount; i++)
        {
            transitions.Add(new Transition(
                S0,
                new Event("e" + i, Controllability.Controllable),
                new State("sink_" + i, i % 2 == 0 ? Marking.Marked : Marking.Unmarked)));
        }

        var dfa = new DFA(transitions, S0, "LargeNullRun");
        AssertByteForByteMatchesBinaryFormatter(dfa);
    }

    [Fact]
    public void LegacyBinaryWriter_AfterPopulatingSystemsLookupCache_ExcludesNonSerializedFieldsByteForByte()
    {
        var dfa = DFA.ParallelComposition(new[] { G1(), G2() });
        // Populate [NonSerialized] _systemsLookupCache before serializing.
        Assert.True(dfa.TryStep(dfa.InitialState, A, out _));
        AssertByteForByteMatchesBinaryFormatter(dfa);
    }

    [Fact]
    public void LegacyBinaryWriter_BoolArrayAndBddAdjacencyBackends_MatchBinaryFormatterByteForByte()
    {
        var dfaBool = CreateDfaWithCustomBackend(new AdjacencyMatrixBoolArrayImpl(3, 3));
        AssertByteForByteMatchesBinaryFormatter(dfaBool);

        var dfaBdd = CreateDfaWithCustomBackend(new AdjacencyMatrixBDDImpl(3, 3));
        AssertByteForByteMatchesBinaryFormatter(dfaBdd);
    }

#pragma warning disable CS0618 // Tests intentionally exercise obsolete legacy methods.
    [Fact]
    public void LegacyBinaryWriter_DiskBackedAdjacencyBackend_ThrowsNotSupportedException()
    {
        using var diskImpl = new AdjacencyMatrixDiskImpl(3, 3);
        var dfaDisk = CreateDfaWithCustomBackend(diskImpl);

        Assert.Throws<NotSupportedException>(() => LegacyBinaryWriter.SerializeToBytes(dfaDisk));

        var path = Path.Combine(Path.GetTempPath(), $"ultrades-disk-fail-{Guid.NewGuid():N}.bin");
        try
        {
            DFA.ForceLegacyBinaryFallback = true;
            try
            {
                Assert.Throws<NotSupportedException>(() => dfaDisk.SerializeAutomatonLegacy(path));
                Assert.False(File.Exists(path));
            }
            finally
            {
                DFA.ForceLegacyBinaryFallback = false;
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void LegacyBinaryWriter_EmptyDictionary_RoundTripsWithLegacyBinaryReader()
    {
        // Construct a DFA with a non-null empty _validStates dictionary to test empty Dictionary<K,V> handling.
        var dfa = G1();
        var field = typeof(DFA).GetField("_validStates", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(dfa, new Dictionary<StatesTuple, bool>(StatesTupleComparator.GetInstance()));

        var reloaded = AssertByteForByteMatchesBinaryFormatter(dfa, checkLanguageEquivalence: false);
        Assert.Empty(reloaded.Transitions);
    }

    [Theory]
    [InlineData("g1")]
    [InlineData("g2")]
    [InlineData("par")]
    [InlineData("par_with")]
    [InlineData("sup")]
    [InlineData("eps")]
    [InlineData("ring")]
    [InlineData("ev20")]
    [InlineData("ev40")]
    [InlineData("ev70")]
    [InlineData("trim")]
    [InlineData("single")]
    public void LegacyFallback_ReadsOldFixtures_AndReproducesSameBytesAsBinaryFormatter(string fixture)
    {
        DFA.ForceLegacyBinaryFallback = true;
        DFA viaFallback;
        try
        {
            viaFallback = DFA.DeserializeAutomatonLegacy(FixturePath(fixture));
        }
        finally
        {
            DFA.ForceLegacyBinaryFallback = false;
        }

        var viaNrbf = DFA.DeserializeAutomaton(FixturePath(fixture));
        Assert.Equal(viaNrbf.Name, viaFallback.Name);
        Assert.Equal(viaNrbf.Size, viaFallback.Size);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(viaNrbf, viaFallback));

        // Compare BinaryFormatter vs LegacyBinaryWriter on the BinaryFormatter-deserialized v2 graph.
        // (Language equivalence is not checked against fromBf because BinaryFormatter preserves stale cross-process
        // Event/CompoundState hash codes from the v2 fixture.)
        var fromBf = DeserializeWithBinaryFormatter(File.ReadAllBytes(FixturePath(fixture)));
        AssertByteForByteMatchesBinaryFormatter(fromBf, checkLanguageEquivalence: false);
    }

    [Theory]
    [MemberData(nameof(V3FixtureData))]
    public void V3Fixtures_MatchLegacyBinaryWriter_AndLoadThroughFallback(string name, Func<DFA> expectedFactory)
    {
        var path = V3FixturePath(name);
        var fixtureBytes = File.ReadAllBytes(path);
        var expected = expectedFactory();

        // Re-serializing the BinaryFormatter-loaded fixture graph with LegacyBinaryWriter must reproduce the
        // committed .NET 8 fixture bytes byte-for-byte (adjusting System.Collections version on .NET 9+).
        var loadedFromBf = DeserializeWithBinaryFormatter(fixtureBytes);
        var writerBytes = LegacyBinaryWriter.SerializeToBytes(loadedFromBf);
        var runtimeCollectionsVer = typeof(SortedList<int, int>).Assembly.GetName().Version!.Major;
        var expectedFixtureBytes = runtimeCollectionsVer == 8
            ? fixtureBytes
            : ReplaceLengthPrefixedAscii(
                fixtureBytes,
                "System.Collections, Version=8.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a",
                $"System.Collections, Version={runtimeCollectionsVer}.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a");

        // The v3 fixtures were written with assembly version 3.1.0.0; BinaryFormatter embeds the assembly version
        // of UltraDES in the library records, so map it to the version of the assembly under test.
        var ultraDesVersion = typeof(DFA).Assembly.GetName().Version!;
        var ultraDesVersionText = $"UltraDES, Version={ultraDesVersion.Major}.{ultraDesVersion.Minor}.{ultraDesVersion.Build}.{ultraDesVersion.Revision}";
        expectedFixtureBytes = ReplaceAscii(expectedFixtureBytes, "UltraDES, Version=3.1.0.0", ultraDesVersionText);

        AssertEqualBytes(expectedFixtureBytes, writerBytes);
        AssertByteForByteMatchesBinaryFormatter(expected);

        // Both DeserializeAutomaton and DeserializeAutomatonLegacy fallback load the v3 fixture cleanly.
        var viaNrbf = DFA.DeserializeAutomaton(path);
        DFA viaFallback;
        DFA.ForceLegacyBinaryFallback = true;
        try
        {
            viaFallback = DFA.DeserializeAutomatonLegacy(path);
        }
        finally
        {
            DFA.ForceLegacyBinaryFallback = false;
        }

        Assert.Equal(expected.Name, viaNrbf.Name);
        Assert.Equal(expected.Size, viaNrbf.Size);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, viaNrbf));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, viaFallback));
    }

    [Fact]
    public void LegacyFallback_RoundTrips_MatchesBinaryFormatterBytesAndHandlesErrors()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-fallback-{Guid.NewGuid():N}.bin");
        var dfa = DFA.MonolithicSupervisor(new[] { G1(), G2() }, new[] { Restriction() }, false);
        try
        {
            DFA.ForceLegacyBinaryFallback = true;
            try
            {
                dfa.SerializeAutomatonLegacy(path);
                var reloaded = DFA.DeserializeAutomatonLegacy(path);
                Assert.True(AutomataTestHelpers.AreLanguageEquivalent(dfa, reloaded));
            }
            finally
            {
                DFA.ForceLegacyBinaryFallback = false;
            }

            // Bytes written by fallback must equal BinaryFormatter bytes.
            AssertEqualBytes(SerializeWithBinaryFormatter(dfa), File.ReadAllBytes(path));

            // Disallowed/malformed content must throw InvalidDataException in fallback reader.
            File.WriteAllBytes(path, new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF });
            DFA.ForceLegacyBinaryFallback = true;
            try
            {
                Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomatonLegacy(path));
                Assert.Throws<FileNotFoundException>(() => DFA.DeserializeAutomatonLegacy(path + ".missing"));
            }
            finally
            {
                DFA.ForceLegacyBinaryFallback = false;
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
#pragma warning restore CS0618

    private static byte[] ReplaceAscii(byte[] bytes, string oldText, string newText)
    {
        Assert.Equal(oldText.Length, newText.Length);
        var result = (byte[])bytes.Clone();
        var oldBytes = Encoding.ASCII.GetBytes(oldText);
        var newBytes = Encoding.ASCII.GetBytes(newText);
        for (var i = 0; i <= result.Length - oldBytes.Length; i++)
        {
            if (result.AsSpan(i, oldBytes.Length).SequenceEqual(oldBytes))
                newBytes.CopyTo(result, i);
        }

        return result;
    }

    /// <summary>
    /// Replaces every occurrence of a length-prefixed MS-NRBF string (such as the library name in a
    /// <c>BinaryLibrary</c> record) and updates its 7-bit encoded length prefix, so the replacement may have a
    /// different length. On .NET 10 the <c>System.Collections</c> library name carries <c>Version=10.0.0.0</c>,
    /// which is one character longer than the <c>Version=8.0.0.0</c> of the committed .NET 8 fixtures.
    /// See [MS-NRBF] sections 2.1.1.6 (LengthPrefixedString) and 2.6.2 (BinaryLibrary).
    /// </summary>
    private static byte[] ReplaceLengthPrefixedAscii(byte[] bytes, string oldText, string newText)
    {
        var oldRecord = LengthPrefixedAscii(oldText);
        var newRecord = LengthPrefixedAscii(newText);
        using var output = new MemoryStream();
        var i = 0;
        while (i < bytes.Length)
        {
            if (i + oldRecord.Length <= bytes.Length && bytes.AsSpan(i, oldRecord.Length).SequenceEqual(oldRecord))
            {
                output.Write(newRecord);
                i += oldRecord.Length;
            }
            else
            {
                output.WriteByte(bytes[i]);
                i++;
            }
        }

        return output.ToArray();
    }

    private static byte[] LengthPrefixedAscii(string text)
    {
        var textBytes = Encoding.ASCII.GetBytes(text);
        var result = new List<byte>();
        var length = textBytes.Length;
        while (length >= 0x80)
        {
            result.Add((byte)(length | 0x80));
            length >>= 7;
        }

        result.Add((byte)length);
        result.AddRange(textBytes);
        return result.ToArray();
    }

    private static DFA CreateDfaWithCustomBackend(IAdjacencyMatrixImplementation impl)
    {
        impl.Add(0, 0, 1);
        impl.Add(1, 1, 2);
        impl.Add(2, 2, 0);

        var adjCtor = typeof(AdjacencyMatrix).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            null,
            new[] { typeof(IAdjacencyMatrixImplementation) },
            null)!;
        var matrix = (AdjacencyMatrix)adjCtor.Invoke(new object[] { impl });

        var dfa = new DFA(new[]
        {
            new Transition(S0, A, S1),
            new Transition(S1, B, S2),
            new Transition(S2, C, S0)
        }, S0, "CustomBackend");

        var adjListField = typeof(DFA).GetField("_adjacencyList", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var list = (List<AdjacencyMatrix>)adjListField.GetValue(dfa)!;
        list[0] = matrix;
        return dfa;
    }
}
