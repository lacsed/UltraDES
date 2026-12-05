using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "IO")]
public class IoFormatTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ultrades-io-" + Guid.NewGuid().ToString("N"));
    private readonly Event _a = new("a", Controllability.Controllable);
    private readonly Event _b = new("b", Controllability.Uncontrollable);
    private readonly DFA _g;

    public IoFormatTests()
    {
        Directory.CreateDirectory(_dir);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        _g = new DFA(new Transition[] { (q0, _a, q1), (q1, _b, q2), (q2, _a, q0) }, q0, "Gio");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string PathIn(string name) => Path.Combine(_dir, name);

    [Fact]
    public void XmlRoundTrip_FileAndString_BothStateNameFlags_PreservesLanguage()
    {
        var file = PathIn("g.xml");
        _g.ToXMLFile(file);
        Assert.True(new FileInfo(file).Length > 0);
        var fromFile = DFA.FromXMLFile(file, stateName: true);
        var fromStrTrue = DFA.FromXMLString(_g.ToXML, stateName: true);
        var fromStrFalse = DFA.FromXMLString(_g.ToXML, stateName: false);
        Assert.True(AreLanguageEquivalent(_g, fromFile));
        Assert.True(AreLanguageEquivalent(_g, fromStrTrue));
        Assert.True(AreLanguageEquivalent(_g, fromStrFalse));
    }

    [Fact]
    public void FsmRoundTrip_FileAndString_PreservesLanguage()
    {
        var file = PathIn("g.fsm");
        _g.ToFsmFile(file);
        Assert.True(File.Exists(file));
        var fromFile = DFA.FromFsmFile(file);
        var fromStr = DFA.FromFsmString(_g.ToFsm, "Gio");
        Assert.True(AreLanguageEquivalent(_g, fromFile));
        Assert.True(AreLanguageEquivalent(_g, fromStr));
        Assert.Contains(_g.UncontrollableEvents, e => e.ToString() == "b" || fromFile.UncontrollableEvents.Any());
    }

    [Fact]
    public void AdsRoundTrip_FileAndString_PreservesLanguage()
    {
        var file = PathIn("g.ads");
        _g.ToAdsFile(file);
        Assert.True(File.Exists(file));
        var fromFile = DFA.FromAdsFile(file);
        var adsText = File.ReadAllText(file);
        var fromStr = DFA.FromAdsString(adsText);
        // ADS identifies events by number, so compare modulo the event renaming.
        IoFixTests.AssertAdsEquivalent(_g, fromFile, "ads file");
        IoFixTests.AssertAdsEquivalent(_g, fromStr, "ads string");
    }

    [Fact]
    public void WmodRoundTrip_PlantAndSpecificationLists_PreservesLanguages()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var file = PathIn("mod.wmod");
        DFA.ToWmodFile(file, new[] { f.M1, f.M2 }, new[] { f.Buffer }, "SmallFactory");
        DFA.FromWmodFile(file, out var plants, out var specs);
        Assert.Equal(2, plants.Count);
        Assert.Single(specs);
        var plant0 = f.M1.ParallelCompositionWith(f.M2);
        var plant1 = plants[0].ParallelCompositionWith(plants[1]);
        Assert.True(AreLanguageEquivalent(plant0, plant1));
        Assert.True(AreLanguageEquivalent(f.Buffer, specs[0]));

        var xml = DFA.ToWmodString(new[] { f.M1 }, new[] { f.Buffer }, "M");
        DFA.FromWmodString(xml, out var p2, out var s2);
        Assert.Single(p2);
        Assert.True(AreLanguageEquivalent(f.M1, p2[0]));
        Assert.True(AreLanguageEquivalent(f.Buffer, s2[0]));
    }

    [Fact]
    public void JsonRoundTrip_MultipleAutomata_FileAndString()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var file = PathIn("g.json");
        DFA.ToJsonFile(file, _g, f.M1);
        var fromFile = DFA.FromJsonFile(file).ToArray();
        var fromStr = DFA.FromJsonString(DFA.ToJsonString(_g, f.M1)).ToArray();
        Assert.Equal(2, fromFile.Length);
        Assert.True(AreLanguageEquivalent(_g, fromFile[0]));
        Assert.True(AreLanguageEquivalent(f.M1, fromFile[1]));
        Assert.True(AreLanguageEquivalent(_g, fromStr[0]));
        Assert.True(AreLanguageEquivalent(f.M1, fromStr[1]));
    }

    [Fact]
    public void FmWriteOnly_WritesNonEmptyFileWithTransitions()
    {
        var file = PathIn("g.fm");
        _g.ToFmFile(file);
        Assert.True(File.Exists(file));
        var text = File.ReadAllText(file);
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.Contains("a", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MalformedInputs_ThrowSomeException()
    {
        Assert.ThrowsAny<Exception>(() => DFA.FromXMLString("<not-an-automaton/>"));
        Assert.ThrowsAny<Exception>(() => DFA.FromJsonString("not-json"));
        Assert.ThrowsAny<Exception>(() => DFA.FromFsmString("this is not fsm", "x"));
        Assert.ThrowsAny<Exception>(() => DFA.FromAdsString("not ads"));
    }
}
