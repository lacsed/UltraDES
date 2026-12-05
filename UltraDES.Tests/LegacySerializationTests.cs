using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Tests for the legacy (<c>BinaryFormatter</c>) serialization support: transparent reading of files written by the
/// original master implementation, and the obsolete <c>*Legacy</c> methods.
/// </summary>
public class LegacySerializationTests
{
    private static readonly State S0 = new("idle", Marking.Marked);
    private static readonly State S1 = new("busy");
    private static readonly State S2 = new("down");
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Uncontrollable);
    private static readonly Event C = new("c", Controllability.Controllable);

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "LegacySerialization", name + ".bin");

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

    /// <summary>Expected automata, built in code with the definitions used by the fixture generator.</summary>
    public static IEnumerable<object[]> ExactFixtures()
    {
        yield return new object[] { "g1", (Func<DFA>)G1 };
        yield return new object[] { "g2", (Func<DFA>)G2 };
        yield return new object[] { "ring", (Func<DFA>)Ring };
        yield return new object[] { "ev20", (Func<DFA>)(() => ManyEvents(20)) };   // 16 < events <= 32
        yield return new object[] { "ev40", (Func<DFA>)(() => ManyEvents(40)) };   // 32 < events <= 64
        yield return new object[] { "ev70", (Func<DFA>)(() => ManyEvents(70)) };   // events > 64
        yield return new object[]
        {
            "eps", (Func<DFA>)(() => new DFA(new[]
            {
                new Transition(S0, Epsilon.EpsilonEvent, S1), new Transition(S1, A, S0)
            }, S0, "WithEps"))
        };
    }

    public static IEnumerable<object[]> ComposedFixtures()
    {
        yield return new object[] { "par", (Func<DFA>)(() => DFA.ParallelComposition(new[] { G1(), G2() })) };
        yield return new object[] { "par_with", (Func<DFA>)(() => G1().ParallelCompositionWith(G2())) };
        yield return new object[]
        {
            "sup",
            (Func<DFA>)(() => DFA.MonolithicSupervisor(new[] { G1(), G2() }, new[] { Restriction() }, false))
        };
        yield return new object[]
        {
            "trim", (Func<DFA>)(() => DFA.ParallelComposition(new[] { Component(), G1() }).Trim)
        };
    }

    private static string Signature(DFA dfa)
    {
        var states = dfa.States.Select(s => s.ToString() + (s.IsMarked ? "*" : "")).OrderBy(x => x, StringComparer.Ordinal);
        var events = dfa.Events.Select(e => e.ToString() + "/" + e.Controllability).OrderBy(x => x, StringComparer.Ordinal);
        var transitions = dfa.Transitions.Select(t => $"{t.Origin}-{t.Trigger}->{t.Destination}")
            .OrderBy(x => x, StringComparer.Ordinal);
        return $"{dfa.Name}|{dfa.InitialState}|{string.Join(",", states)}|{string.Join(",", events)}|{string.Join(";", transitions)}";
    }

    [Theory]
    [MemberData(nameof(ExactFixtures))]
    public void Deserialize_FixtureWrittenByOriginalMaster_MatchesExpectedAutomaton(string fixture, Func<DFA> expectedFactory)
    {
        var expected = expectedFactory();

        var loaded = DFA.DeserializeAutomaton(FixturePath(fixture));

        Assert.Equal(Signature(expected), Signature(loaded));
        Assert.Equal(expected.Size, loaded.Size);
        Assert.Equal(expected.Transitions.Count(), loaded.Transitions.Count());
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, loaded));
    }

    [Theory]
    [MemberData(nameof(ComposedFixtures))]
    public void Deserialize_ComposedFixtureWrittenByOriginalMaster_IsLanguageEquivalentToRebuiltAutomaton(
        string fixture, Func<DFA> expectedFactory)
    {
        var expected = expectedFactory();

        var loaded = DFA.DeserializeAutomaton(FixturePath(fixture));

        Assert.Equal(expected.Size, loaded.Size);
        Assert.Equal(expected.Transitions.Count(), loaded.Transitions.Count());
        Assert.Equal(expected.Events.Select(e => e.ToString()).OrderBy(x => x), loaded.Events.Select(e => e.ToString()).OrderBy(x => x));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, loaded));
    }

    [Fact]
    public void Deserialize_OneStateFixtureWithoutTransitions_LoadsInitialState()
    {
        var loaded = DFA.DeserializeAutomaton(FixturePath("single"));

        Assert.Equal("single", loaded.Name);
        Assert.Equal(S0, loaded.InitialState);
        Assert.Empty(loaded.Transitions);
    }

    [Fact]
    public void Deserialize_LegacyFixture_RestoresEqualityAndHashCodesOfEventsAndStates()
    {
        var loaded = DFA.DeserializeAutomaton(FixturePath("g1"));

        // The cached string hash codes stored in the file belong to the process that wrote it.
        var events = new HashSet<AbstractEvent>(loaded.Events);
        Assert.Contains(A, events);
        Assert.Contains(B, events);
        Assert.Contains(C, events);
        Assert.Contains(S2, new HashSet<AbstractState>(loaded.States));
        Assert.Equal(A.GetHashCode(), loaded.Events.Single(e => e.ToString() == "a").GetHashCode());
    }

    [Fact]
    public void Deserialize_LegacyCompositeFixture_RestoresCompoundStateHashCodes()
    {
        var expected = DFA.ParallelComposition(new[] { G1(), G2() });
        var loaded = DFA.DeserializeAutomaton(FixturePath("par"));

        var expectedKeys = new HashSet<AbstractState>(expected.States);
        Assert.All(loaded.States, s => Assert.Contains(s, expectedKeys));
    }

    [Fact]
    public void Deserialize_LegacyFixture_ResultIsUsableByAlgorithms()
    {
        var loaded = DFA.DeserializeAutomaton(FixturePath("g1"));
        var other = DFA.DeserializeAutomaton(FixturePath("g2"));

        var composed = DFA.ParallelComposition(new[] { loaded, other });
        var expected = DFA.ParallelComposition(new[] { G1(), G2() });

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, composed));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(G1(), loaded.Minimal));
    }

    [Fact]
    public void Deserialize_LegacyFixtureResavedInUltraDesFormat_RoundTrips()
    {
        var loaded = DFA.DeserializeAutomaton(FixturePath("ev40"));
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        try
        {
            loaded.SerializeAutomaton(path);
            var reloaded = DFA.DeserializeAutomaton(path);

            Assert.Equal(Signature(loaded), Signature(reloaded));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_LegacyFixtureStream_IsReadFromCurrentPositionIndependentApi()
    {
        // Reading must not depend on how the file is opened: same bytes copied to another path.
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        try
        {
            File.Copy(FixturePath("g1"), path);
            Assert.Equal(Signature(G1()), Signature(DFA.DeserializeAutomaton(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_LegacyPayloadWithDisallowedType_ThrowsInvalidDataException()
    {
        var bytes = File.ReadAllBytes(FixturePath("g1"));
        // Same-length replacement keeps the length-prefixed NRBF strings valid but names an unknown type.
        var patched = ReplaceAscii(bytes, "UltraDES.Event", "UltraDES.Evil!");
        Assert.NotEqual(bytes, patched);

        var path = WriteTemp(patched);
        try
        {
            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_LegacyPayloadWithOtherRootType_ThrowsInvalidDataException()
    {
        var bytes = File.ReadAllBytes(FixturePath("g1"));
        var patched = ReplaceAscii(bytes, "UltraDES.DeterministicFiniteAutomaton", "UltraDES.DeterministicFiniteAutomatoN");
        var path = WriteTemp(patched);
        try
        {
            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_TruncatedLegacyFixture_AlwaysThrowsInvalidDataException()
    {
        var bytes = File.ReadAllBytes(FixturePath("g1"));
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        try
        {
            for (var length = 0; length < bytes.Length; length += Math.Max(1, bytes.Length / 120))
            {
                File.WriteAllBytes(path, bytes.Take(length).ToArray());
                Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(path));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_CorruptedLegacyFixture_NeverThrowsAnythingButInvalidDataException()
    {
        var original = File.ReadAllBytes(FixturePath("g1"));
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        var random = new Random(12345);
        try
        {
            for (var round = 0; round < 400; round++)
            {
                var bytes = (byte[])original.Clone();
                for (var k = 0; k < 1 + round % 4; k++)
                    bytes[random.Next(bytes.Length)] = (byte)random.Next(256);

                File.WriteAllBytes(path, bytes);
                try
                {
                    DFA.DeserializeAutomaton(path); // may legitimately succeed (e.g. a changed state alias)
                }
                catch (InvalidDataException)
                {
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_BinaryFormatterStreamOfUnrelatedObject_ThrowsInvalidDataException()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        try
        {
            using (var fs = File.Create(path))
#pragma warning disable SYSLIB0011
                new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter().Serialize(fs, new List<int> { 1, 2, 3 });
#pragma warning restore SYSLIB0011

            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

#pragma warning disable CS0618 // The tests below intentionally exercise the obsolete methods.

    [Theory]
    [MemberData(nameof(ExactFixtures))]
    public void SerializeAutomatonLegacy_RoundTrip_PreservesAutomaton(string fixture, Func<DFA> expectedFactory)
    {
        _ = fixture;
        var expected = expectedFactory();
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        try
        {
            expected.SerializeAutomatonLegacy(path);

            Assert.Equal(Signature(expected), Signature(DFA.DeserializeAutomatonLegacy(path)));
            // The new reader must understand what the legacy writer produced, with no BinaryFormatter involved.
            Assert.Equal(Signature(expected), Signature(DFA.DeserializeAutomaton(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [MemberData(nameof(ComposedFixtures))]
    public void SerializeAutomatonLegacy_RoundTripOfComposedAutomata_PreservesLanguage(string fixture, Func<DFA> expectedFactory)
    {
        _ = fixture;
        var expected = expectedFactory();
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        try
        {
            expected.SerializeAutomatonLegacy(path);

            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, DFA.DeserializeAutomatonLegacy(path)));
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, DFA.DeserializeAutomaton(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("g1")]
    [InlineData("par")]
    [InlineData("ev70")]
    public void DeserializeAutomatonLegacy_FixtureWrittenByOriginalMaster_MatchesTransparentRead(string fixture)
    {
        var viaBinaryFormatter = DFA.DeserializeAutomatonLegacy(FixturePath(fixture));
        var viaNrbf = DFA.DeserializeAutomaton(FixturePath(fixture));

        Assert.Equal(Signature(viaBinaryFormatter), Signature(viaNrbf));
    }

    [Fact]
    public void LegacyMethods_NullPath_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => G1().SerializeAutomatonLegacy(null!));
        Assert.Throws<ArgumentNullException>(() => DFA.DeserializeAutomatonLegacy(null!));
    }

    [Fact]
    public void LegacyMethods_AreMarkedObsoleteWithReplacementHint()
    {
        var write = typeof(DFA).GetMethod(nameof(DFA.SerializeAutomatonLegacy))!;
        var read = typeof(DFA).GetMethod(nameof(DFA.DeserializeAutomatonLegacy))!;

        var writeAttr = (ObsoleteAttribute)Attribute.GetCustomAttribute(write, typeof(ObsoleteAttribute))!;
        var readAttr = (ObsoleteAttribute)Attribute.GetCustomAttribute(read, typeof(ObsoleteAttribute))!;

        Assert.False(writeAttr.IsError);
        Assert.False(readAttr.IsError);
        Assert.Contains("will be removed in a future version", writeAttr.Message);
        Assert.Contains("use SerializeAutomaton instead", writeAttr.Message);
        Assert.Contains("will be removed in a future version", readAttr.Message);
        Assert.Contains("use DeserializeAutomaton instead", readAttr.Message);
    }

#pragma warning restore CS0618

    private static byte[] ReplaceAscii(byte[] bytes, string oldText, string newText)
    {
        Assert.Equal(oldText.Length, newText.Length);
        var result = (byte[])bytes.Clone();
        var oldBytes = System.Text.Encoding.ASCII.GetBytes(oldText);
        var newBytes = System.Text.Encoding.ASCII.GetBytes(newText);
        for (var i = 0; i <= result.Length - oldBytes.Length; i++)
        {
            if (result.AsSpan(i, oldBytes.Length).SequenceEqual(oldBytes))
                newBytes.CopyTo(result, i);
        }

        return result;
    }

    private static string WriteTemp(byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"ultrades-legacy-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, content);
        return path;
    }
}
