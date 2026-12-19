using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using UltraDES.Cif;
using UltraDES.Efa;
using UltraDES.Timed;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Regression tests for automaton interchange, explicit state expansion, timed control,
/// subset construction and drawing. Expected graphs are independent of enumeration order.
/// </summary>
public class IoCifEfaTdesHardeningTests
{
    /// <summary>
    /// Compares the complete graph, including disabled events. State equality includes marking,
    /// and event equality includes controllability.
    /// </summary>
    private static void AssertGraph(DFA expected, DFA actual)
    {
        static IEnumerable<Transition> Edges(DFA dfa) => dfa.Transitions
            .OrderBy(t => t.Origin.ToString(), StringComparer.Ordinal)
            .ThenBy(t => t.Trigger.ToString(), StringComparer.Ordinal);

        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Size, actual.Size);
        Assert.Equal(expected.InitialState, actual.InitialState);
        Assert.Equal(expected.States.OrderBy(s => s.ToString()), actual.States.OrderBy(s => s.ToString()));
        Assert.Equal(expected.Events.OrderBy(e => e.ToString()), actual.Events.OrderBy(e => e.ToString()));
        Assert.Equal(Edges(expected), Edges(actual));
    }

    /// <summary>Uses the default ADS numbering so even the numeric format can be compared exactly.</summary>
    private static DFA Cycle(params AbstractEvent[] extraEvents)
    {
        var idle = new State("0", Marking.Marked);
        var busy = new State("1");
        var start = new Event("1", Controllability.Controllable);
        var finish = new Event("2", Controllability.Uncontrollable);
        return new DFA(new[] { new Transition(idle, start, busy), new Transition(busy, finish, idle) },
            idle, "Cycle", extraEvents);
    }

    /// <summary>Exercises file-only APIs without leaving test artifacts in the working directory.</summary>
    private static T WithFile<T>(string extension, Func<string, T> action)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{extension}");
        try { return action(path); }
        finally { File.Delete(path); }
    }

    /// <summary>Events with no edges must survive alongside enabled events of both control classes.</summary>
    [Theory]
    [InlineData("binary")]
    [InlineData("xml")]
    [InlineData("json")]
    public void RoundTrip_PreservesIsolatedEvents(string format)
    {
        var original = Cycle(new Event("unused & controllable", Controllability.Controllable),
            new Event("unused <external>", Controllability.Uncontrollable));
        var restored = format switch
        {
            "binary" => WithFile("bin", path =>
            {
                original.SerializeAutomaton(path);
                return DFA.DeserializeAutomaton(path);
            }),
            "xml" => DFA.FromXMLString(original.ToXML),
            "json" => Assert.Single(DFA.FromJsonString(DFA.ToJsonString(original))),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        AssertGraph(original, restored);
    }

    /// <summary>Trimming an unmarked automaton leaves no initial state but retains the alphabet.</summary>
    [Fact]
    public void EmptyAutomaton_XmlAndJsonPreserveNullInitialState()
    {
        var empty = new DFA(Array.Empty<Transition>(), new State("dead"), "Empty",
            new[] { new Event("disabled", Controllability.Uncontrollable) }).Trim;
        Assert.Equal(0, empty.Size);
        Assert.Null(empty.InitialState);
        Assert.Single(empty.Events);

        var json = DFA.ToJsonString(empty);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Null, document.RootElement[0].GetProperty("initial_state").ValueKind);
        AssertGraph(empty, Assert.Single(DFA.FromJsonString(json)));
        var xml = empty.ToXML;
        Assert.Null(XDocument.Parse(xml).Root!.Element("InitialState")!.Attribute("Id"));
        AssertGraph(empty, DFA.FromXMLString(xml));
    }

    /// <summary>Older empty graphs used placeholder IDs instead of a missing or null initial ID.</summary>
    [Fact]
    public void EmptyAutomaton_ReadsHistoricalInitialStatePlaceholders()
    {
        const string json = """
            [{"name":"Empty","states":[],"events":[],"initial_state":-1,"transitions":[]}]
            """;
        const string xml = """
            <Automaton Name="Empty"><States/><Events/><InitialState Id="0"/><Transitions/></Automaton>
            """;
        var empty = Assert.Single(DFA.FromJsonString(json));
        Assert.Equal(0, empty.Size);
        Assert.Null(empty.InitialState);
        AssertGraph(empty, DFA.FromXMLString(xml));
    }

    /// <summary>Forward references must resolve by ID even when transitions precede both declaration tables.</summary>
    [Fact]
    public void JsonReader_ResolvesOutOfOrderDeclarationsAndSparseIds()
    {
        const string json = """
            [{"transitions":[{"origin":-1,"trigger":17,"destination":42},
                             {"origin":42,"trigger":99,"destination":-1}],
              "extra":{"nested":[1,2]},"initial_state":-1,"name":"Cycle",
              "states":[{"id":42,"name":"1","marking":"unmarked"},
                        {"id":-1,"name":"0","marking":"marked"}],
              "events":[{"id":99,"name":"2","controllability":"uncontrollable"},
                        {"id":17,"name":"1","controllability":"controllable"}]}]
            """;
        AssertGraph(Cycle(), Assert.Single(DFA.FromJsonString(json)));
    }

    /// <summary>Streaming multiple graphs must reset the ID tables and preserve literal text in all names.</summary>
    [Fact]
    public void JsonRoundTrip_PreservesSpecialCharactersAndIndependentGraphs()
    {
        var idle = new State("idle \"A\"\n<&>");
        var done = new State("2026-01-01T00:00:00Z", Marking.Marked);
        var go = new Event("go\\\t'β'", Controllability.Controllable);
        var reset = new Event("reset & <return>", Controllability.Uncontrollable);
        var first = new DFA(new[]
        {
            new Transition(idle, go, done), new Transition(done, reset, idle), new Transition(done, go, done)
        }, idle, "Line \"α\" & <β> \\ 🛠\n");
        var second = Cycle();

        Assert.Collection(DFA.FromJsonString(DFA.ToJsonString(first, second)),
            graph => AssertGraph(first, graph), graph => AssertGraph(second, graph));
    }

    /// <summary>ADS retains the numbered graph, including odd/even event controllability.</summary>
    [Fact]
    public void AdsRoundTrip_PreservesNumberedGraph()
    {
        var original = Cycle();
        var restored = WithFile("ads", path =>
        {
            original.ToAdsFile(path);
            return DFA.FromAdsFile(path);
        });
        AssertGraph(original, restored);
    }

    /// <summary>FSM uses the caller's name and encodes the initial state first.</summary>
    [Fact]
    public void FsmRoundTrip_PreservesGraph()
    {
        var original = Cycle();
        AssertGraph(original, DFA.FromFsmString(original.ToFsm, original.Name));
    }

    /// <summary>Module-wide WMOD declarations must not introduce plant-only events into a specification.</summary>
    [Fact]
    public void WmodRoundTrip_PreservesRolesAndComponentAlphabets()
    {
        var plant = Cycle();
        var ready = new State("ready", Marking.Marked);
        var spec = new DFA(new[] { new Transition(ready, new Event("1", Controllability.Controllable), ready) },
            ready, "Monitor");
        var module = DFA.ToWmodString(new[] { plant }, new[] { spec });
        DFA.FromWmodString(module, out var plants, out var specifications);
        AssertGraph(plant, Assert.Single(plants));
        AssertGraph(spec, Assert.Single(specifications));
    }

    /// <summary>Builds a complete NRBF stream of nested one-element object arrays ending in a null.</summary>
    private static byte[] NestedArrays(int depth)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)0); // SerializedStreamHeader
        writer.Write(1);       // Root ID
        writer.Write(-1);      // No header object
        writer.Write(1);       // Major version
        writer.Write(0);       // Minor version
        for (var id = 1; id <= depth; id++)
        {
            writer.Write((byte)16); // ArraySingleObject
            writer.Write(id);
            writer.Write(1);
        }
        writer.Write((byte)10); // ObjectNull
        writer.Write((byte)11); // MessageEnd
        return stream.ToArray();
    }

    /// <summary>The same valid record layout is accepted at the depth limit and rejected just beyond it.</summary>
    [Fact]
    public void Nrbf_RejectsExcessiveNestingBeforeStackExhaustion()
    {
        var atLimit = NestedArrays(64);
        Assert.Equal(atLimit, NrbfNullRunExpander.ExpandNullRuns(atLimit));
        Assert.Throws<InvalidDataException>(() => NrbfNullRunExpander.ExpandNullRuns(NestedArrays(65)));
    }

    /// <summary>
    /// The two participants own the same CIF variable on different events. A non-writer must not
    /// restore its old value while committing its own local update, regardless of participant order.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CifExplicit_SharedWritesMatchSymbolicSynthesis(bool reverseOrder)
    {
        var put = new Event("put", Controllability.Controllable);
        var take = new Event("take", Controllability.Uncontrollable);
        var shared = new EfaVariable("shared", 0, 1, 0, new[] { 0 });
        var sent = new EfaVariable("sent", 0, 1, 0);
        var received = new EfaVariable("received", 0, 1, 0);
        var sender = new ExtendedFiniteAutomaton("Sender", new[] { "s" }, "s", new[] { "s" })
            .AddTransition("s", put, "s", shared.EqualTo(0), shared.Assign(1), sent.Assign(1))
            .AddTransition("s", take, "s", sent.EqualTo(1), sent.Assign(0));
        var receiver = new ExtendedFiniteAutomaton("Receiver", new[] { "r" }, "r", new[] { "r" })
            .AddTransition("r", put, "r", received.EqualTo(0), received.Assign(1))
            .AddTransition("r", take, "r", shared.EqualTo(1), shared.Assign(0), received.Assign(0));
        var system = reverseOrder ? new EfaSystem().AddPlant(receiver).AddPlant(sender)
                                  : new EfaSystem().AddPlant(sender).AddPlant(receiver);
        var model = system.ToCifModel();
        Assert.Empty(model.FindVariable("shared").AutomatonName);
        Assert.Equal("Sender", model.FindVariable("sent").AutomatonName);
        Assert.Equal("Receiver", model.FindVariable("received").AutomatonName);

        var (plant, spec) = CifExplicit.ToPlantAndSpecification(model);
        var symbolic = CifSynthesis.Synthesize(model).ToDeterministicFiniteAutomaton();
        Assert.Equal(2, symbolic.Size);
        foreach (var graph in new[] { plant, spec })
        {
            Assert.Equal(2, graph.Size);
            var full = Assert.Single(graph.States, s => !s.IsMarked).ToString()!.Split('|');
            Assert.Contains("shared=1", full);
            Assert.Contains("sent=1", full);
            Assert.Contains("received=1", full);
            Assert.Equal((true, true), AutomataTestHelpers.RunWord(graph, put, take));
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(symbolic, graph));
        }
    }

    /// <summary>Even an explicit self-assignment conflicts with a different simultaneous write.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CifExplicit_ConflictingWritesBlockTheEventEvenBeforeRangeChecking(int value)
    {
        var shared = new EfaVariable("shared", 0, 1, 0);
        var sync = new Event("sync", Controllability.Controllable);
        var first = new ExtendedFiniteAutomaton("First", new[] { "s" }, "s", new[] { "s" })
            .AddTransition("s", sync, "s", shared.Assign(shared));
        var second = new ExtendedFiniteAutomaton("Second", new[] { "s" }, "s", new[] { "s" })
            .AddTransition("s", sync, "s", shared.Assign(value));
        var system = new EfaSystem().AddPlant(first).AddPlant(second);
        var (plant, spec) = CifExplicit.ToPlantAndSpecification(system.ToCifModel());
        var flattened = system.Flatten();
        foreach (var graph in new[] { plant, spec, flattened.Plant, flattened.Specification })
        {
            Assert.Equal(sync, Assert.Single(graph.Events));
            Assert.Single(graph.States);
            Assert.Empty(graph.Transitions);
        }
    }

    /// <summary>Inclusive widths that exceed Int32 must not wrap to zero or a negative domain size.</summary>
    [Theory]
    [InlineData(int.MinValue, int.MaxValue)]
    [InlineData(0, int.MaxValue)]
    public void DomainSize_RejectsOverflowInBothModels(int lower, int upper)
    {
        var efa = new EfaVariable("x", lower, upper, 0);
        var cif = new CifVariable("x", 0, false, false, lower, upper, null, "P", CifComponentKind.Plant);
        Assert.Throws<OverflowException>(() => efa.DomainSize);
        Assert.Throws<OverflowException>(() => cif.DomainSize);
    }

    /// <summary>Checked arithmetic must still admit the largest representable inclusive domain.</summary>
    [Fact]
    public void DomainSize_AcceptsIntMaxValueEntries()
    {
        var efa = new EfaVariable("x", int.MinValue, -2, -2);
        var cif = new CifVariable("x", 0, false, false, int.MinValue, -2, null, "P", CifComponentKind.Plant);
        Assert.Equal(int.MaxValue, efa.DomainSize);
        Assert.Equal(int.MaxValue, cif.DomainSize);
    }

    /// <summary>
    /// Each synchronized step increments the counter and copies its old value. The guard blocks a
    /// third step; a local reset must leave the other participant's location and variable intact.
    /// </summary>
    [Fact]
    public void Flatten_ExpandsExactlyTheReachableLocationsAndValuations()
    {
        var step = new Event("step", Controllability.Controllable);
        var reset = new Event("reset", Controllability.Uncontrollable);
        var count = new EfaVariable("count", 0, 2, 0, new[] { 0 });
        var copy = new EfaVariable("copy", 0, 1, 0, new[] { 0 });
        var counter = new ExtendedFiniteAutomaton("Counter", new[] { "a", "b" }, "a", new[] { "a" })
            .AddTransition("a", step, "b", count < 2, count.Increment())
            .AddTransition("b", step, "a", count < 2, count.Increment())
            .AddTransition("a", reset, "a", count.EqualTo(2), count.Assign(0));
        var sampler = new ExtendedFiniteAutomaton("Sampler", new[] { "s" }, "s", new[] { "s" })
            .AddTransition("s", step, "s", copy.Assign(count));
        var system = new EfaSystem().AddPlant(counter).AddPlant(sampler);
        Assert.Equal(new[] { count, copy }, system.Variables);
        Assert.Equal(EfaRole.Plant, system.RoleOf(copy));

        var initial = new State("Counter.a|Sampler.s|count=0|copy=0", Marking.Marked);
        var one = new State("Counter.b|Sampler.s|count=1|copy=0");
        var two = new State("Counter.a|Sampler.s|count=2|copy=1");
        var cleared = new State("Counter.a|Sampler.s|count=0|copy=1");
        var edges = new[]
        {
            new Transition(initial, step, one), new Transition(one, step, two),
            new Transition(two, reset, cleared), new Transition(cleared, step, one)
        };
        var (plant, spec) = system.Flatten();
        AssertGraph(new DFA(edges, initial, "Plant"), plant);
        AssertGraph(new DFA(edges, initial, "Specification"), spec);
    }

    /// <summary>Only the last pair of enabled edges agrees, so both participant indices must advance.</summary>
    [Fact]
    public void Flatten_CombinesAllEnabledEdgesBeforeDiscardingAConflict()
    {
        var x = new EfaVariable("x", 0, 2, 0, new[] { 2 });
        var sync = new Event("sync", Controllability.Controllable);
        ExtendedFiniteAutomaton Participant(string name, int firstValue) =>
            new ExtendedFiniteAutomaton(name, new[] { "s" }, "s", new[] { "s" })
                .AddTransition("s", sync, "s", x.Assign(firstValue))
                .AddTransition("s", sync, "s", x.Assign(2));
        var system = new EfaSystem().AddPlant(Participant("A", 0)).AddPlant(Participant("B", 1));
        var initial = new State("A.s|B.s|x=0");
        var done = new State("A.s|B.s|x=2", Marking.Marked);
        var expected = new DFA(new[] { new Transition(initial, sync, done), new Transition(done, sync, done) },
            initial, "Plant");
        AssertGraph(expected, system.Flatten().Plant);
    }

    /// <summary>Invalid timer bounds must not reserve a transition, event or timer entry.</summary>
    [Theory]
    [InlineData(-1, 2)]
    [InlineData(3, 2)]
    public void AddTransition_InvalidBoundsLeaveGraphUnchanged(int lower, int upper)
    {
        var start = new Event("start", Controllability.Controllable);
        var finish = new Event("finish", Controllability.Uncontrollable);
        var graph = new ActivityTransitionGraph("Machine", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", start, "busy", 1, 2);
        var before = graph.ToTimedTransitionGraph();

        Assert.Throws<ArgumentOutOfRangeException>(() => graph.AddTransition("busy", finish, "idle", lower, upper));
        Assert.Equal(start, Assert.Single(graph.Events));
        Assert.Equal(("idle", (AbstractEvent)start, "busy"), Assert.Single(graph.Transitions));
        Assert.Throws<KeyNotFoundException>(() => graph.GetTimeBounds(finish));
        AssertGraph(before, graph.ToTimedTransitionGraph());

        // A conflicting bound for an existing event must leave its original timer intact too.
        Assert.Throws<ArgumentException>(() => graph.AddTransition("busy", start, "idle", 1, 3));
        Assert.Equal((1, (int?)2), graph.GetTimeBounds(start));
        Assert.Single(graph.Transitions);
        graph.AddTransition("busy", finish, "idle", 0, 1);
        Assert.Equal((0, (int?)1), graph.GetTimeBounds(finish));
    }

    /// <summary>
    /// Losing a mandatory successor removes its predecessor. Losing both a tick and its last
    /// forcing alternative then removes another state, but a surviving force saves the initial state.
    /// </summary>
    [Fact]
    public void TimedSupervisor_PropagatesLossOfTickSupportAndTrimsBlockingBranches()
    {
        var tick = TdesSupervisoryControl.DefaultTick;
        var force = new Event("force", Controllability.Controllable);
        var advance = new Event("advance", Controllability.Uncontrollable);
        var fault = new Event("fault", Controllability.Uncontrollable);
        var wait = new Event("wait", Controllability.Controllable);
        var start = new State("start");
        var safe = new State("safe", Marking.Marked);
        var late = new State("late", Marking.Marked);
        var pending = new State("pending", Marking.Marked);
        var bad = new State("bad", Marking.Marked);
        var blocked = new State("blocked");
        var plant = new DFA(new[]
        {
            new Transition(start, tick, late), new Transition(start, force, safe),
            new Transition(start, wait, blocked), new Transition(blocked, tick, blocked),
            new Transition(late, tick, pending), new Transition(late, force, bad),
            new Transition(pending, advance, bad), new Transition(bad, fault, bad),
            new Transition(safe, tick, safe)
        }, start, "Plant");
        // An isolated fault in the specification disables it everywhere; other events are private.
        var ok = new State("ok", Marking.Marked);
        var spec = new DFA(Array.Empty<Transition>(), ok, "NoFault", new[] { fault });
        var supervisor = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, new[] { force });

        var initial = new State("start|ok");
        var done = new State("safe|ok", Marking.Marked);
        var expected = new DFA(new[] { new Transition(initial, force, done), new Transition(done, tick, done) },
            initial, "TdesSup(Plant,NoFault)", plant.Events);
        AssertGraph(expected, supervisor);
        var preemption = Assert.Single(TdesSupervisoryControl.TickPreemptions(plant, supervisor, new[] { force }));
        Assert.Equal(initial, preemption.SupervisorState);
        Assert.Equal(force, Assert.Single(preemption.ForcedEvents));
        Assert.Equal(0, TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, Array.Empty<AbstractEvent>()).Size);
    }

    /// <summary>
    /// An epsilon cycle reaches every state except the final two. A nondeterministic step reaches
    /// both, and each provides a different way forward. The marked member occupies the highest index.
    /// </summary>
    [Theory]
    [InlineData(5)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(70)]
    public void Determinize_PreservesAlphabetAndBothLanguagesAcrossMaskBoundary(int count)
    {
        var states = Enumerable.Range(0, count)
            .Select(i => new State($"q{i}", i == count - 1 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var go = new Event("go", Controllability.Controllable);
        var back = new Event("back", Controllability.Uncontrollable);
        var edges = new List<Transition>();
        for (var i = 0; i < count - 2; i++)
            edges.Add(new Transition(states[i], Epsilon.EpsilonEvent, states[(i + 1) % (count - 2)]));
        edges.Add(new Transition(states[^3], go, states[^2]));
        edges.Add(new Transition(states[^3], go, states[^1]));
        edges.Add(new Transition(states[^2], go, states[^2]));
        edges.Add(new Transition(states[^1], back, states[0]));
        var nfa = new NFA(edges, states[0], "Choice");
        Assert.Equal(count, nfa.States.Count());

        var initial = new State("initial");
        var choice = new State("choice", Marking.Marked);
        var sink = new State("sink");
        var expected = new DFA(new[]
        {
            new Transition(initial, go, choice), new Transition(choice, back, initial),
            new Transition(choice, go, sink), new Transition(sink, go, sink)
        }, initial, "Expected");
        var actual = nfa.Determinize;
        Assert.Equal(expected.Events.OrderBy(e => e.ToString()), actual.Events.OrderBy(e => e.ToString()));
        Assert.Equal(expected.Size, actual.Size);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, actual));
    }

    /// <summary>SVG bytes, declaration and decoded state and event labels must agree on UTF-8.</summary>
    [Fact]
    public void Svg_EscapesStateAndEventLabelsAsXmlText()
    {
        const string special = "é &<>\"'";
        var source = new State("state " + special, Marking.Marked);
        var trigger = new Event("event " + special, Controllability.Controllable);
        var graph = new DFA(new[] { new Transition(source, trigger, new State("end")) }, source, "Drawing");
        var svg = WithFile("svg", path =>
        {
            graph.drawSVGFigure(path, openAfterFinish: false);
            return File.ReadAllText(path, new UTF8Encoding(false, true));
        });

        var document = XDocument.Parse(svg);
        Assert.Equal("UTF-8", document.Declaration?.Encoding);
        var labels = document.Descendants(XName.Get("text", "http://www.w3.org/2000/svg"))
            .Select(element => element.Value).ToArray();
        Assert.Contains(source.ToString(), labels);
        Assert.Contains(trigger.ToString(), labels);
        Assert.Contains("state é &amp;&lt;&gt;&quot;&apos;", svg);
        Assert.Contains("event é &amp;&lt;&gt;&quot;&apos;", svg);
    }

    /// <summary>Test the inline JavaScript encoder directly because ShowDotCode always launches a viewer.</summary>
    [Fact]
    public void Drawing_ScriptLiteralCannotTerminateTheScriptOrInjectHtml()
    {
        const string label = "</script><b title=\"'&'\">α</b>\\\n";
        var encoder = typeof(Draw).GetMethod("ScriptString", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(encoder);
        var literal = Assert.IsType<string>(encoder.Invoke(null, new object[] { label }));

        Assert.Equal(label, JsonSerializer.Deserialize<string>(literal));
        Assert.DoesNotContain("<", literal);
        Assert.DoesNotContain(">", literal);
        Assert.DoesNotContain("&", literal);
        Assert.DoesNotContain("'", literal);
        Assert.DoesNotContain("\"", literal[1..^1]);
    }
}
