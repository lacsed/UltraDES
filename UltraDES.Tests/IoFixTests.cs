using System.Reflection;
using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Round-trip tests of every text/binary format as file and as string (where a string API exists), with several
/// marked states, compound states and uncontrollable events, plus ADS/TCT compatibility and error handling.
/// </summary>
[Trait("Area", "IoFixes")]
public class IoFixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ultrades-iofix-" + Guid.NewGuid().ToString("N"));
    private static readonly Event A = new("a", Controllability.Controllable);
    private static readonly Event B = new("b", Controllability.Controllable);
    private static readonly Event U = new("u", Controllability.Uncontrollable);
    private static readonly Event V = new("v", Controllability.Uncontrollable);

    public IoFixTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string P(string name) => Path.Combine(_dir, name);
    private static State S(string n, bool m) => new(n, m ? Marking.Marked : Marking.Unmarked);

    /// <summary>5 states, 3 marked (one of them not the initial), controllable and uncontrollable events.</summary>
    private static DFA MultiMarked()
    {
        var q = new[] { S("s0", true), S("s1", false), S("s2", true), S("s3", false), S("s4", true) };
        return new DFA(new Transition[]
        {
            (q[0], A, q[1]), (q[1], U, q[2]), (q[2], B, q[3]), (q[3], V, q[4]), (q[4], A, q[0]),
            (q[2], A, q[2]), (q[4], U, q[1])
        }, q[0], "Multi");
    }

    /// <summary>Compound states ("I1|I2", ...) from a parallel composition of the Wonham small factory machines.</summary>
    private static DFA Compound()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        return f.M1.ParallelCompositionWith(f.M2);
    }

    private static DFA SingleMarkedState()
    {
        var q = S("only", true);
        return new DFA(new Transition[] { (q, A, q), (q, U, q) }, q, "One");
    }

    private static DFA NoMarkedState()
    {
        var p = S("p0", false);
        var q = S("p1", false);
        return new DFA(new Transition[] { (p, A, q), (q, U, p) }, p, "None");
    }

    private static DFA AllMarked()
    {
        var p = S("m0", true);
        var q = S("m1", true);
        return new DFA(new Transition[] { (p, A, q), (q, V, p), (q, B, q) }, p, "All");
    }

    public static IEnumerable<object[]> Automata() => new[]
    {
        new object[] { "multi" },
        new object[] { "compound" },
        new object[] { "single" },
        new object[] { "none" },
        new object[] { "all" },
    };

    private static DFA Make(string kind) => kind switch
    {
        "multi" => MultiMarked(),
        "compound" => Compound(),
        "single" => SingleMarkedState(),
        "none" => NoMarkedState(),
        "all" => AllMarked(),
        _ => throw new ArgumentException(kind)
    };

    private static int MarkedCount(DFA d) => d.States.Count(s => s.IsMarked);

    private static void AssertSameLanguageAndAlphabet(DFA expected, DFA actual, string ctx)
    {
        Assert.True(AreLanguageEquivalent(expected, actual), $"{ctx}: language differs");
        Assert.Equal(expected.Events.Select(e => e.ToString() + e.IsControllable).OrderBy(x => x),
                     actual.Events.Select(e => e.ToString() + e.IsControllable).OrderBy(x => x));
        Assert.Equal(expected.States.Count(), actual.States.Count());
        Assert.Equal(MarkedCount(expected), MarkedCount(actual));
        Assert.Equal(expected.UncontrollableEvents.Count(), actual.UncontrollableEvents.Count());
    }

    // ------------------------------------------------------------------ XML

    [Theory, MemberData(nameof(Automata))]
    public void Xml_FileAndString_RoundTrip(string kind)
    {
        var g = Make(kind);
        var text = g.ToXML;
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.Contains("<Automaton", text);
        var file = P($"{kind}.xml");
        g.ToXMLFile(file);
        // The string is UTF-16 (StringBuilder) and the file UTF-8, so compare the documents, not the text.
        Assert.True(System.Xml.Linq.XNode.DeepEquals(System.Xml.Linq.XDocument.Parse(text).Root, System.Xml.Linq.XDocument.Load(file).Root));
        foreach (var names in new[] { true, false })
        {
            AssertSameLanguageAndAlphabet(g, DFA.FromXMLString(text, names), $"xml string names={names}");
            AssertSameLanguageAndAlphabet(g, DFA.FromXMLFile(file, names), $"xml file names={names}");
        }
        Assert.Equal(g.Name, DFA.FromXMLString(text).Name);
        Assert.Equal(g.InitialState.ToString(), DFA.FromXMLString(text).InitialState.ToString());
        if (kind == "compound")
            Assert.Contains(DFA.FromXMLString(text).States, s => s.ToString().Contains('|'));
    }

    [Fact]
    public void Xml_MalformedOrWrongStructure_ThrowsClearErrors()
    {
        var valid = MultiMarked().ToXML;
        Assert.Throws<FormatException>(() => DFA.FromXMLString("<not-an-automaton/>"));
        Assert.Throws<FormatException>(() => DFA.FromXMLString("<Automaton Name=\"x\"/>"));
        Assert.Throws<FormatException>(() => DFA.FromXMLString("<Other><Automaton Name=\"x\"/></Other>"));
        Assert.ThrowsAny<System.Xml.XmlException>(() => DFA.FromXMLString("this is not xml"));
        Assert.ThrowsAny<System.Xml.XmlException>(() => DFA.FromXMLString(""));
        // dangling references and missing attributes
        var dangling = valid.Replace("Destination=\"1\"", "Destination=\"99\"");
        Assert.NotEqual(valid, dangling);
        Assert.Throws<FormatException>(() => DFA.FromXMLString(dangling));
        var noMarking = System.Text.RegularExpressions.Regex.Replace(valid, " Marking=\"[A-Za-z]+\"", "");
        Assert.Throws<FormatException>(() => DFA.FromXMLString(noMarking));
        var file = P("bad.xml");
        File.WriteAllText(file, "<not-an-automaton/>");
        Assert.Throws<FormatException>(() => DFA.FromXMLFile(file));
        foreach (var e in new[] { Record.Exception(() => DFA.FromXMLString("<not-an-automaton/>")) })
        {
            Assert.IsNotType<NullReferenceException>(e);
            Assert.False(string.IsNullOrWhiteSpace(e!.Message));
        }
    }

    // ------------------------------------------------------------------ FSM

    [Theory, MemberData(nameof(Automata))]
    public void Fsm_FileAndString_RoundTrip(string kind)
    {
        var g = Make(kind);
        var text = g.ToFsm;
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.StartsWith(g.States.Count().ToString(), text);
        var file = P($"{kind}.fsm");
        g.ToFsmFile(file);
        Assert.Equal(text, File.ReadAllText(file));
        var fromStr = DFA.FromFsmString(text, g.Name);
        var fromFile = DFA.FromFsmFile(file);
        AssertSameLanguageAndAlphabet(g, fromStr, "fsm string");
        AssertSameLanguageAndAlphabet(g, fromFile, "fsm file");
        Assert.Equal(g.Name, fromStr.Name);
        Assert.Equal(g.InitialState.ToString(), fromStr.InitialState.ToString());
        // CRLF files (Windows tools) must load too
        var crlf = DFA.FromFsmString(text.Replace("\n", "\r\n"), g.Name);
        AssertSameLanguageAndAlphabet(g, crlf, "fsm crlf");
    }

    [Fact]
    public void Fsm_Malformed_ThrowsClearErrorsAndFromStringCanBeCalledRepeatedly()
    {
        foreach (var bad in new[] { "", "this is not fsm", "2\n\nA\t1\t0\n", "1\n\nA\t1\t1\nx\tZ\tc\to\n", "1\n\nA\t1\t2\nx\tA\tc\to\n" })
        {
            var ex = Record.Exception(() => DFA.FromFsmString(bad, "x"));
            Assert.NotNull(ex);
            Assert.IsNotType<NullReferenceException>(ex);
            Assert.IsNotType<IndexOutOfRangeException>(ex);
            Assert.IsNotType<ArgumentOutOfRangeException>(ex);
        }
        var good = MultiMarked().ToFsm;
        for (var i = 0; i < 3; i++) Assert.NotNull(DFA.FromFsmString(good, "r"));
    }

    // ------------------------------------------------------------------ ADS

    /// <summary>Compares after renaming events: ADS stores events as numbers (odd = controllable, even = uncontrollable).</summary>
    internal static void AssertAdsEquivalent(DFA original, DFA loaded, string ctx)
    {
        var oe = original.Events.ToArray();
        var le = loaded.Events.ToArray();
        Assert.Equal(oe.Length, le.Length);
        Assert.Equal(original.States.Count(), loaded.States.Count());
        Assert.Equal(MarkedCount(original), MarkedCount(loaded));
        Assert.Equal(oe.Count(e => !e.IsControllable), le.Count(e => !e.IsControllable));
        foreach (var l in le) Assert.Equal(int.Parse(l.ToString()) % 2 == 1, l.IsControllable);

        // some bijection preserving controllability must make the languages equal
        var ok = false;
        foreach (var perm in Permutations(le.ToList()))
        {
            if (oe.Where((e, i) => e.IsControllable != perm[i].IsControllable).Any()) continue;
            var map = oe.Select((e, i) => (e, n: perm[i])).ToDictionary(x => (AbstractEvent)x.e, x => x.n);
            var renamed = new DFA(original.Transitions.Select(t => new Transition(t.Origin, map[t.Trigger], t.Destination)),
                                  original.InitialState, original.Name);
            if (AreLanguageEquivalent(renamed, loaded)) { ok = true; break; }
        }
        Assert.True(ok, $"{ctx}: no event bijection gives language equality");
    }

    private static IEnumerable<List<AbstractEvent>> Permutations(List<AbstractEvent> items)
    {
        if (items.Count <= 1) { yield return new List<AbstractEvent>(items); yield break; }
        for (var i = 0; i < items.Count; i++)
        {
            var rest = new List<AbstractEvent>(items);
            var head = rest[i];
            rest.RemoveAt(i);
            foreach (var p in Permutations(rest))
            {
                p.Insert(0, head);
                yield return p;
            }
        }
    }

    [Theory, MemberData(nameof(Automata))]
    public void Ads_FileAndString_RoundTrip(string kind)
    {
        var g = Make(kind);
        var file = P($"{kind}.ads");
        g.ToAdsFile(file);
        var text = File.ReadAllText(file);
        AssertAdsEquivalent(g, DFA.FromAdsFile(file), "ads file");
        AssertAdsEquivalent(g, DFA.FromAdsString(text), "ads string");
        Assert.Equal(g.Name, DFA.FromAdsString(text).Name);
        // writer layout is TCT-correct: one marker per line, list ended by a blank line, before "Vocal states:"
        var lines = text.Replace("\r", "").Split('\n');
        var mi = Array.FindIndex(lines, l => l.StartsWith("Marker states"));
        var vi = Array.FindIndex(lines, l => l.StartsWith("Vocal states"));
        Assert.True(mi >= 0 && vi > mi);
        var markerLines = lines.Skip(mi + 1).Take(vi - mi - 1).Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("#")).ToArray();
        Assert.Equal(MarkedCount(g), markerLines.Length);
        Assert.All(markerLines, l => Assert.True(int.TryParse(l.Trim(), out _), $"marker line '{l}'"));
        Assert.Equal(string.Empty, lines[vi - 1].Trim());           // blank line ends the marker list
    }

    [Fact]
    public void Ads_SeveralAutomataShareEventNumbering()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var files = new[] { P("m1.ads"), P("m2.ads"), P("b.ads") };
        DFA.ToAdsFile(new[] { f.M1, f.M2, f.Buffer }, files);
        var m1 = DFA.FromAdsFile(files[0]);
        var m2 = DFA.FromAdsFile(files[1]);
        var b = DFA.FromAdsFile(files[2]);
        // f1 is shared by M1 and the buffer, s2 by M2 and the buffer: the numbers must agree
        Assert.Contains(m1.Events, e => b.Events.Contains(e));
        Assert.Contains(m2.Events, e => b.Events.Contains(e));
        Assert.Empty(m1.Events.Intersect(m2.Events));
    }

    [Fact]
    public void Ads_ReadsRealTctStyleFile_WithoutNameLineAndMarkersOnePerLine()
    {
        const string tct = @"# CTCT ADS auto-generated example

State size (State set will be (0,1 ... ,size-1)): # <-- Enter state size, in range 0 to 2000000, on line below.
4

Marker states:
# <-- Enter marker states, one per line.
# To mark all states, enter *.
# If no marker states, leave line blank.
# End marker list with blank line.
0
2
3

Vocal states:
# <-- Enter vocal output states, one per line.
# Format: State Vocal_Output. Vocal_Output in range 10 to 99.
# Example: 0 10
# If no vocal states, leave line blank.
# End vocal list with blank line.
1 10

Transitions:
# <-- Enter transition triple, one per line.
# Format: Exit_(Source)_State Transition_Label Entrance_(Target)_State.
# Transition_Label in range 0 to 999.
# Example: 2 0 1 (for transition labeled 0 from state 2 to state 1).
0 1 1
1 2 2
2 3 3
3 4 0
";
        var g = DFA.FromAdsString(tct);
        Assert.Equal(4, g.States.Count());
        Assert.Equal(3, MarkedCount(g));
        Assert.Equal(4, g.Events.Count());
        Assert.Equal(2, g.UncontrollableEvents.Count());        // labels 2 and 4 are even
        Assert.True(g.InitialState.IsMarked);
        AbstractEvent Ev(string label) => g.Events.First(e => e.ToString() == label);
        Assert.Equal((true, false), RunWord(g, Ev("1")));            // state 1 is not marked
        Assert.Equal((true, true), RunWord(g, Ev("1"), Ev("2")));    // state 2 is marked
        Assert.Equal((true, true), RunWord(g, Ev("1"), Ev("2"), Ev("3"), Ev("4"))); // back to state 0
        var file = P("tct.ads");
        File.WriteAllText(file, tct);
        var viaFile = DFA.FromAdsFile(file);
        Assert.Equal("tct", viaFile.Name);
        Assert.Equal(3, MarkedCount(viaFile));
    }

    [Fact]
    public void Ads_ReadsOldUltraDesStyleFiles_MarkersOnOneLine_StarAndNone()
    {
        string Build(string markers) =>
            "# UltraDES ADS FILE - LACSED | UFMG\r\n\r\nOld\r\n\r\nState size (State set will be (0,1....,size-1)):\r\n3\r\n\r\nMarker states:\r\n"
            + markers + "\r\n\r\nVocal states:\r\n\r\nTransitions:\r\n0     1   1    \r\n1     2   2    \r\n2     1   0    \r\n";
        var one = DFA.FromAdsString(Build("0 2"));
        Assert.Equal("Old", one.Name);
        Assert.Equal(2, MarkedCount(one));
        Assert.Equal(3, MarkedCount(DFA.FromAdsString(Build("*"))));
        Assert.Equal(0, MarkedCount(DFA.FromAdsString(Build(""))));
        Assert.Equal(1, MarkedCount(DFA.FromAdsString(Build("1"))));
    }

    [Fact]
    public async Task Ads_Malformed_ThrowsAndDoesNotHang()
    {
        var bad = new[]
        {
            "", "not ads", "name\n\nState size (...):\n2\n\nMarker states:\n\nVocal states:\n\nTransitions:\n0 1 5\n",
            "name\n\nState size (...):\n2\n\nMarker states:\n7\n\nVocal states:\n\nTransitions:\n0 1 1\n",
            "name\n\nState size (...):\n2\n\nMarker states:\n\nVocal states:\n\n",     // no Transitions header
            "name\n\nState size (...):\n2\n\nMarker states:\n\nVocal states:\n\nTransitions:\n0 1\n",
        };
        foreach (var text in bad)
        {
            var t = Task.Run(() => Record.Exception(() => DFA.FromAdsString(text)));
            Assert.Same(t, await Task.WhenAny(t, Task.Delay(TimeSpan.FromSeconds(20))));   // would hang before the fix
            var ex = await t;
            Assert.NotNull(ex);
            Assert.IsNotType<NullReferenceException>(ex);
            Assert.IsNotType<IndexOutOfRangeException>(ex);
            Assert.IsNotType<KeyNotFoundException>(ex);
        }
    }

    [Fact]
    public void Ads_Writer_DoesNotMutateInputAutomata()
    {
        var composite = Compound();
        var f = ClassicPlants.WonhamSmallFactory();
        var plain = MultiMarked();
        var fieldStates = typeof(DFA).GetField("_statesList", BindingFlags.NonPublic | BindingFlags.Instance);
        var fieldValid = typeof(DFA).GetField("_validStates", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(fieldStates);
        Assert.NotNull(fieldValid);
        var componentsBefore = ((System.Collections.ICollection)fieldStates!.GetValue(composite)!).Count;
        var validBefore = fieldValid!.GetValue(composite);
        var transBefore = composite.Transitions.Select(t => t.ToString()).OrderBy(x => x).ToList();
        var statesBefore = composite.States.Select(s => s.ToString()).OrderBy(x => x).ToList();
        var sizeBefore = composite.Size;
        var namesBefore = f.M1.States.Select(s => s.ToString()).ToList();

        composite.ToAdsFile(P("c.ads"));
        DFA.ToAdsFile(new[] { composite, f.M1, plain }, new[] { P("c2.ads"), P("m1b.ads"), P("p.ads") });

        Assert.True(componentsBefore > 1);
        Assert.Equal(componentsBefore, ((System.Collections.ICollection)fieldStates.GetValue(composite)!).Count);
        Assert.Same(validBefore, fieldValid.GetValue(composite));
        Assert.Equal(sizeBefore, composite.Size);
        Assert.Equal(transBefore, composite.Transitions.Select(t => t.ToString()).OrderBy(x => x).ToList());
        Assert.Equal(statesBefore, composite.States.Select(s => s.ToString()).OrderBy(x => x).ToList());
        Assert.Equal(namesBefore, f.M1.States.Select(s => s.ToString()).ToList());
        // and the composite still composes with another automaton exactly as a fresh copy does
        var again = composite.ParallelCompositionWith(f.Buffer);
        var fresh = Compound().ParallelCompositionWith(f.Buffer);
        Assert.True(AreLanguageEquivalent(again, fresh));
    }

    [Fact]
    public void Ads_Writer_AlphabetEventWithoutTransitions_DoesNotThrow()
    {
        // G1 || G2 where an event of G2 never occurs jointly: the composite alphabet has an event without transitions.
        var f = ClassicPlants.WonhamSmallFactory();
        var comp = f.M1.ParallelCompositionWith(f.Buffer);      // s2 is in the buffer alphabet but blocked
        var file = P("alpha.ads");
        var ex = Record.Exception(() => comp.ToAdsFile(file));
        Assert.Null(ex);
        var back = DFA.FromAdsFile(file);
        Assert.Equal(comp.States.Count(), back.States.Count());
    }

    [Fact]
    public void Ads_Writer_WrongArguments_Throw()
    {
        Assert.ThrowsAny<ArgumentException>(() => DFA.ToAdsFile(new[] { MultiMarked(), AllMarked() }, new[] { P("only-one.ads") }));
    }

    // ------------------------------------------------------------------ JSON

    [Theory, MemberData(nameof(Automata))]
    public void Json_FileAndString_RoundTrip(string kind)
    {
        var g = Make(kind);
        var other = AllMarked();
        var text = DFA.ToJsonString(g, other);
        var file = P($"{kind}.json");
        DFA.ToJsonFile(file, g, other);
        foreach (var loaded in new[] { DFA.FromJsonString(text).ToArray(), DFA.FromJsonFile(file).ToArray() })
        {
            Assert.Equal(2, loaded.Length);
            AssertSameLanguageAndAlphabet(g, loaded[0], "json 0");
            AssertSameLanguageAndAlphabet(other, loaded[1], "json 1");
            Assert.Equal(g.Name, loaded[0].Name);
        }
    }

    [Fact]
    public void Json_Malformed_ThrowsAtTheCall_NotAtEnumeration()
    {
        Assert.ThrowsAny<Exception>(() => DFA.FromJsonString("not-json"));
        Assert.ThrowsAny<Exception>(() => DFA.FromJsonString("[{\"name\":\"x\"}]"));
        var ok = DFA.FromJsonString(DFA.ToJsonString(MultiMarked()));
        Assert.Single(ok);
        Assert.Single(ok);   // re-enumeration works and does not re-parse
    }

    // ------------------------------------------------------------------ WMOD

    [Theory, MemberData(nameof(Automata))]
    public void Wmod_FileAndString_RoundTrip(string kind)
    {
        var g = Make(kind);
        var f = ClassicPlants.WonhamSmallFactory();
        var xml = DFA.ToWmodString(new[] { g }, new[] { f.Buffer }, "Mod");
        var file = P($"{kind}.wmod");
        DFA.ToWmodFile(file, new[] { g }, new[] { f.Buffer }, "Mod");
        DFA.FromWmodString(xml, out var p1, out var s1);
        DFA.FromWmodFile(file, out var p2, out var s2);
        foreach (var (plants, specs) in new[] { (p1, s1), (p2, s2) })
        {
            Assert.Single(plants);
            Assert.Single(specs);
            Assert.True(AreLanguageEquivalent(g, plants[0]), $"{kind}: plant language");
            Assert.True(AreLanguageEquivalent(f.Buffer, specs[0]), $"{kind}: spec language");
            Assert.Equal(MarkedCount(g), MarkedCount(plants[0]));
            Assert.Equal(g.UncontrollableEvents.Count(), plants[0].UncontrollableEvents.Count());
        }
    }

    // ------------------------------------------------------------------ ULDS (binary)

    [Theory, MemberData(nameof(Automata))]
    public void Ulds_File_RoundTrip(string kind)
    {
        var g = Make(kind);
        var file = P($"{kind}.ulds");
        g.SerializeAutomaton(file);
        var bytes = File.ReadAllBytes(file);
        Assert.Equal("ULDS", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        var back = DFA.DeserializeAutomaton(file);
        AssertSameLanguageAndAlphabet(g, back, "ulds");
        Assert.Equal(g.Name, back.Name);
        // copy through bytes (the "string" form of a binary format) and reload
        var copy = P($"{kind}-copy.ulds");
        File.WriteAllBytes(copy, bytes);
        AssertSameLanguageAndAlphabet(g, DFA.DeserializeAutomaton(copy), "ulds copy");
    }

    // ------------------------------------------------------------------ cross-format

    [Theory, MemberData(nameof(Automata))]
    public void AllFormats_AgreeOnLanguage(string kind)
    {
        var g = Make(kind);
        var viaXml = DFA.FromXMLString(g.ToXML);
        var viaFsm = DFA.FromFsmString(g.ToFsm, "n");
        var viaJson = DFA.FromJsonString(DFA.ToJsonString(g)).Single();
        Assert.True(AreLanguageEquivalent(viaXml, viaFsm));
        Assert.True(AreLanguageEquivalent(viaXml, viaJson));
        Assert.True(AreLanguageEquivalent(g, viaXml));
    }
}
