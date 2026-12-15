using System.Globalization;
using System.Reflection;
using System.Runtime.Versioning;
using UltraDES.Efa;
using UltraDES.PetriNets;
using Xunit;
using DfaMarking = UltraDES.Marking;
using DfaTransition = UltraDES.Transition;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// Tests for modern C# conveniences across Petri net, automaton, event, state, transition, and EFA types.
/// </summary>
[Trait("Area", "ModernApi")]
public class ModernApiTests
{
    // -------------------------------------------------------------------------
    // Marking.Modern.cs & MarkingBuilder
    // -------------------------------------------------------------------------

    [Fact]
    public void Marking_CollectionExpression_ConstructsFiniteAndOmegaEntries()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");

        PetriMarking m = [new(p1, 2), new(p2, 0), new(p3, null)];

        Assert.Equal(2u, m[p1]);
        Assert.Equal(0u, m[p2]);
        Assert.Null(m[p3]);
        Assert.Equal(0u, m[new Place("absent")]);

        PetriMarking empty = [];
        Assert.Empty(empty.Places);
        Assert.Equal(0L, empty.TokenCount);
        Assert.False(empty.HasOmega);
    }

    [Fact]
    public void MarkingBuilder_RejectsNullKeyAndDuplicates()
    {
        var p1 = new Place("p1");

        Assert.Throws<ArgumentException>(() =>
        {
            PetriMarking _ = [new(p1, 1), new(p1, 2)];
        });

        Assert.Throws<ArgumentNullException>(() =>
        {
            PetriMarking _ = [new(null!, 1)];
        });
    }

    [Fact]
    public void Marking_ExplicitReadOnlyDictionary_PreservesLegacyValuesProperty()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var m = PetriMarking.Of((p1, 3), (p2, 0));

        // Existing public Values property still yields (Place, uint?) tuples
        var tupleValues = m.Values.ToDictionary(v => v.place, v => v.val);
        Assert.Equal(2, tupleValues.Count);
        Assert.Equal(3u, tupleValues[p1]);
        Assert.Equal(0u, tupleValues[p2]);

        // Explicit IReadOnlyDictionary<Place, uint?> view
        IReadOnlyDictionary<Place, uint?> dict = m;
        Assert.Equal(2, dict.Count);
        Assert.True(dict.ContainsKey(p1));
        Assert.True(dict.ContainsKey(p2));
        Assert.False(dict.ContainsKey(p3));
        Assert.Equal(3u, dict[p1]);
        Assert.Equal(0u, dict[p2]);
        Assert.Throws<KeyNotFoundException>(() => _ = dict[p3]);

        Assert.True(dict.TryGetValue(p1, out var v1));
        Assert.Equal(3u, v1);
        Assert.False(dict.TryGetValue(p3, out _));

        Assert.Equal(new HashSet<Place> { p1, p2 }, dict.Keys.ToHashSet());
        Assert.Equal(new uint?[] { 0u, 3u }, dict.Values.OrderBy(v => v).ToArray());

        // foreach over Marking uses IEnumerable<KeyValuePair<Place, uint?>>
        var collected = new Dictionary<Place, uint?>();
        foreach (var kvp in m)
            collected.Add(kvp.Key, kvp.Value);
        Assert.Equal(2, collected.Count);
        Assert.Equal(3u, collected[p1]);
        Assert.Equal(0u, collected[p2]);
    }

    [Fact]
    public void Marking_StringIndexer_With_Of_Places_HasOmega_TokenCount()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");

        var m0 = PetriMarking.Of((p1, 2), (p2, 5));
        Assert.Equal(2u, m0["p1"]);
        Assert.Equal(5u, m0["p2"]);
        Assert.Equal(0u, m0["missing"]);
        Assert.Throws<ArgumentNullException>(() => _ = m0[(string)null!]);

        Assert.Equal(2, m0.Places.Count);
        Assert.Contains(p1, m0.Places);
        Assert.Contains(p2, m0.Places);
        Assert.False(m0.HasOmega);
        Assert.Equal(7L, m0.TokenCount);

        // With is immutable and chains fluently
        var m1 = m0.With(p1, 4).With(p3, null);
        Assert.Equal(2u, m0[p1]);
        Assert.False(m0.HasOmega);
        Assert.Equal(4u, m1["p1"]);
        Assert.Null(m1["p3"]);
        Assert.True(m1.HasOmega);
        Assert.Null(m1.TokenCount);

        Assert.Throws<ArgumentNullException>(() => m0.With(null!, 1));
        Assert.Throws<ArgumentNullException>(() => PetriMarking.Of(null!));
        Assert.Throws<ArgumentException>(() => PetriMarking.Of((p1, 1), (p1, 2)));

        // Large token sum does not overflow 32-bit uint
        var huge = PetriMarking.Of((p1, uint.MaxValue), (p2, uint.MaxValue));
        Assert.Equal(2L * uint.MaxValue, huge.TokenCount);
    }

    [Fact]
    public void Marking_SpanFormatting_MatchesToStringAndHandlesSmallBuffers()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        PetriMarking m = [new(p1, 12), new(p2, null)];

        Assert.Equal(m.ToString(), m.ToString("G", CultureInfo.InvariantCulture));
        Assert.Equal(m.ToString(), m.ToString(null, CultureInfo.InvariantCulture));
        Assert.Throws<FormatException>(() => m.ToString("X", CultureInfo.InvariantCulture));

        Span<char> buffer = stackalloc char[64];
        Assert.True(m.TryFormat(buffer, out int written, default, CultureInfo.InvariantCulture));
        Assert.Equal(m.ToString(), new string(buffer.Slice(0, written)));

        Span<char> tooSmall = stackalloc char[4];
        Assert.False(m.TryFormat(tooSmall, out int smallWritten, default, CultureInfo.InvariantCulture));
        Assert.Equal(0, smallWritten);

        PetriMarking empty = [];
        Assert.True(empty.TryFormat(Span<char>.Empty, out int emptyWritten, default, CultureInfo.InvariantCulture));
        Assert.Equal(0, emptyWritten);
    }

    // -------------------------------------------------------------------------
    // Place.Modern.cs, PetriNets/Transition.Modern.cs, Arc.Modern.cs
    // -------------------------------------------------------------------------

    [Fact]
    public void PetriPlaceAndTransition_AliasDeconstructPatternMatchingAndSpanFormat()
    {
        var p = new Place("buf");
        var t = new PetriTransition("send");

        Assert.Equal("buf", p.Alias);
        Assert.Equal("send", t.Alias);

        p.Deconstruct(out var pAlias);
        t.Deconstruct(out var tAlias);
        Assert.Equal("buf", pAlias);
        Assert.Equal("send", tAlias);

        Assert.True(p is { Alias: "buf" });
        Assert.True(p is Place("buf"));
        Assert.True(t is { Alias: "send" });
        Assert.True(t is PetriTransition("send"));

        Span<char> buf = stackalloc char[16];
        Assert.True(p.TryFormat(buf, out int pw, "G", null));
        Assert.Equal("buf", new string(buf.Slice(0, pw)));
        Assert.False(p.TryFormat(buf.Slice(0, 2), out pw, default, null));
        Assert.Equal(0, pw);
        Assert.Throws<FormatException>(() => p.ToString("Z", null));

        Assert.True(t.TryFormat(buf, out int tw, "G", null));
        Assert.Equal("send", new string(buf.Slice(0, tw)));
        Assert.False(t.TryFormat(buf.Slice(0, 2), out tw, default, null));
        Assert.Equal(0, tw);
        Assert.Throws<FormatException>(() => t.ToString("Z", null));
    }

    [Fact]
    public void PetriArc_EqualityDeconstructAndToString()
    {
        var p1 = new Place("p1");
        var t1 = new PetriTransition("t1");
        var a1 = new Arc(p1, t1, 2);
        var a2 = new Arc(new Place("p1"), new PetriTransition("t1"), 2);
        var a3 = new Arc(p1, t1, 1);

        Assert.True(a1.Equals(a2));
        Assert.True(a1.Equals((object)a2));
        Assert.True(a1 == a2);
        Assert.False(a1 != a2);
        Assert.Equal(a1.GetHashCode(), a2.GetHashCode());

        Assert.False(a1.Equals(a3));
        Assert.False(a1 == a3);
        Assert.True(a1 != a3);
        Assert.False(a1.Equals((Arc?)null));

        var (src, dst) = a1;
        Assert.Equal(p1, src);
        Assert.Equal(t1, dst);

        var (src3, dst3, w3) = a1;
        Assert.Equal(p1, src3);
        Assert.Equal(t1, dst3);
        Assert.Equal(2u, w3);

        Assert.Equal("p1 -(2)-> t1", a1.ToString());
        Assert.Equal("p1 -> t1", a3.ToString());
    }

    // -------------------------------------------------------------------------
    // PetriNetBuilder & PetriNet.Create
    // -------------------------------------------------------------------------

    [Fact]
    public void PetriNetBuilder_FluentBuild_InfersBipartiteNodesAndReusesInstances()
    {
        var builder = new PetriNetBuilder("Pipeline")
            .Place("p1")
            .Transition("t1")
            .Arc("p1", "t1", 2)
            .Arc("t1", "p2");

        var net = builder.Build();

        Assert.Equal("Pipeline", net.Name);
        Assert.Equal(2, builder.Places.Count);
        Assert.Single(builder.Transitions);
        Assert.Contains("p1", builder.Places.Keys);
        Assert.Contains("p2", builder.Places.Keys);
        Assert.Contains("t1", builder.Transitions.Keys);

        var p1 = builder.GetPlace("p1");
        var p2 = builder.GetPlace("p2");
        var t1 = builder.GetTransition("t1");

        // Re-declaring an existing node reuses the exact same instance
        builder.Place("p1", out var p1Again).Transition("t1", out var t1Again);
        Assert.Same(p1, p1Again);
        Assert.Same(t1, t1Again);

        Assert.Equal(2u, net.Input(p1, t1));
        Assert.Equal(1u, net.Output(p2, t1));

        // Fire tokens through the built net
        var m0 = builder.CreateMarking(("p1", 3));
        var m1 = net.Fire(m0, t1);
        Assert.Equal(1u, m1["p1"]);
        Assert.Equal(1u, m1["p2"]);
    }

    [Fact]
    public void PetriNetBuilder_ReverseInferenceAndTypedArcOverloads()
    {
        var p1 = new Place("p1");
        var t1 = new PetriTransition("t1");
        var p2 = new Place("p2");
        var t2 = new PetriTransition("t2");

        var builder = new PetriNetBuilder("Typed")
            .Place(p1)
            .Arc("t0", "p1")               // infers t0 as Transition from known Place target
            .Arc(p1, t1, 2)                // typed Place -> Transition
            .Arc(t1, p2)                   // typed Transition -> Place
            .Arc("p2", "t2")               // infers t2 as Transition from known Place source
            .Arc(new Arc(t2, p1, 3));      // Arc overload

        var net = builder.Build();
        Assert.Same(p1, builder.Places["p1"]);
        Assert.Same(t1, builder.Transitions["t1"]);
        Assert.True(builder.Transitions.ContainsKey("t0"));
        Assert.Equal(1u, net.Output(p1, builder.Transitions["t0"]));
        Assert.Equal(2u, net.Input(p1, t1));
        Assert.Equal(1u, net.Output(p2, t1));
        Assert.Equal(1u, net.Input(p2, builder.Transitions["t2"]));
        Assert.Equal(3u, net.Output(p1, builder.Transitions["t2"]));

        // Multiple Build() calls produce independent nets
        var net2 = builder.Build();
        Assert.NotSame(net, net2);
        Assert.Equal(net.Places.Count(), net2.Places.Count());
    }

    [Fact]
    public void PetriNetBuilder_ValidatesBipartiteStructureAndErrors()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        // Place -> Place and Transition -> Transition rejected
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Place("p1").Place("p2").Arc("p1", "p2"));
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Transition("t1").Transition("t2").Arc("t1", "t2"));
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Arc((Node)p1, (Node)p2));
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Arc((Node)t1, (Node)t2));

        // Same alias as both Place and Transition rejected
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Place("x").Transition("x"));
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Transition("x").Place("x"));

        // Neither endpoint declared -> cannot infer node kinds
        Assert.Throws<InvalidOperationException>(() =>
            new PetriNetBuilder("Bad").Arc("unknown1", "unknown2"));

        // Duplicate directed arc rejected
        Assert.Throws<ArgumentException>(() =>
            new PetriNetBuilder("Bad").Place("p1").Arc("p1", "t1").Arc("p1", "t1", 2));

        // Zero weight rejected
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PetriNetBuilder("Bad").Place("p1").Arc("p1", "t1", 0));

        // Null / empty names rejected
        Assert.Throws<ArgumentNullException>(() => new PetriNetBuilder(null!));
        Assert.Throws<ArgumentNullException>(() => new PetriNetBuilder("N").Place((string)null!));
        Assert.Throws<ArgumentException>(() => new PetriNetBuilder("N").Place(""));
        Assert.Throws<KeyNotFoundException>(() => new PetriNetBuilder("N").GetPlace("missing"));
        Assert.Throws<KeyNotFoundException>(() => new PetriNetBuilder("N").GetTransition("missing"));
    }

    [Fact]
    public void PetriNet_Create_FactoryWorksAndValidatesArguments()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");

        var net = PetriNet.Create("Simple", new Arc(p1, t1, 2), new Arc(t1, p2));
        Assert.Equal("Simple", net.Name);
        Assert.Equal(2u, net.Input(p1, t1));
        Assert.Equal(1u, net.Output(p2, t1));

        var empty = PetriNet.Create("Empty");
        Assert.Equal("Empty", empty.Name);
        Assert.Empty(empty.Places);
        Assert.Empty(empty.Transitions);

        Assert.Throws<ArgumentNullException>(() => PetriNet.Create(null!));
        Assert.Throws<ArgumentNullException>(() => PetriNet.Create("N", (Arc[])null!));
        Assert.Throws<ArgumentNullException>(() => PetriNet.Create("N", new Arc(p1, t1), null!));
    }

    // -------------------------------------------------------------------------
    // Event.Modern.cs: Deconstruct, IEquatable, Parse/TryParse, IParsable, ISpanFormattable
    // -------------------------------------------------------------------------

    [Fact]
    public void Event_Deconstruct_PatternMatching_AndIEquatable()
    {
        var e1 = new Event("start", Controllability.Controllable);
        var e2 = new Event("start", Controllability.Controllable);
        var e3 = new Event("start", Controllability.Uncontrollable);
        var e4 = new Event("stop", Controllability.Controllable);

        var (alias, controllability) = e1;
        Assert.Equal("start", alias);
        Assert.Equal(Controllability.Controllable, controllability);

        Assert.True(e1 is { IsControllable: true, Alias: "start" });
        Assert.True(e1 is ("start", Controllability.Controllable));
        Assert.True(e3 is { IsControllable: false });

        IEquatable<Event> eq = e1;
        Assert.True(eq.Equals(e1));
        Assert.True(eq.Equals(e2));
        Assert.False(eq.Equals(e3));
        Assert.False(eq.Equals(e4));
        Assert.False(eq.Equals(null));
    }

    [Theory]
    [InlineData("start", "start", Controllability.Controllable)]
    [InlineData("start:c", "start", Controllability.Controllable)]
    [InlineData("start:C", "start", Controllability.Controllable)]
    [InlineData("fail:u", "fail", Controllability.Uncontrollable)]
    [InlineData("fail:U", "fail", Controllability.Uncontrollable)]
    [InlineData("  load:u  ", "load", Controllability.Uncontrollable)]
    [InlineData("m1:start:c", "m1:start", Controllability.Controllable)]
    [InlineData("m1:fail:u", "m1:fail", Controllability.Uncontrollable)]
    public void Event_ParseAndTryParse_ValidInputs(string input, string expectedAlias, Controllability expectedCtrl)
    {
        var parsed = Event.Parse(input);
        Assert.Equal(expectedAlias, parsed.Alias);
        Assert.Equal(expectedCtrl, parsed.Controllability);

        Assert.True(Event.TryParse(input, out var tryParsed));
        Assert.Equal(parsed, tryParsed);

        var spanParsed = Event.Parse(input.AsSpan());
        Assert.Equal(parsed, spanParsed);

        Assert.True(Event.TryParse(input.AsSpan(), out var spanTryParsed));
        Assert.Equal(parsed, spanTryParsed);

        // Generic IParsable<T> and ISpanParsable<T> when core targets net8.0+
        if (IsCoreNet8OrGreater())
        {
            Assert.Equal(parsed, InvokeGenericParsable(typeof(Event), input));
            Assert.Equal(parsed, InvokeGenericSpanParsable(typeof(Event), input));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(":c")]
    [InlineData(":u")]
    [InlineData("  :u")]
    [InlineData("start:")]
    [InlineData("start:x")]
    [InlineData("start:cu")]
    [InlineData("m1:start")]
    public void Event_ParseAndTryParse_InvalidInputs(string input)
    {
        Assert.Throws<FormatException>(() => Event.Parse(input));
        Assert.Throws<FormatException>(() => Event.Parse(input.AsSpan()));

        Assert.False(Event.TryParse(input, out var r1));
        Assert.Null(r1);

        Assert.False(Event.TryParse(input.AsSpan(), out var r2));
        Assert.Null(r2);
    }

    [Fact]
    public void Event_ParseAndTryParse_NullInput()
    {
        Assert.Throws<ArgumentNullException>(() => Event.Parse((string)null!));
        Assert.False(Event.TryParse((string?)null, out var result));
        Assert.Null(result);
    }

    [Fact]
    public void Event_SpanFormatting_AndRoundTrip()
    {
        var cEvt = new Event("start", Controllability.Controllable);
        var uEvt = new Event("m1:fail", Controllability.Uncontrollable);

        Assert.Equal("start", cEvt.ToString("G", null));
        Assert.Equal("start", cEvt.ToString(null, null));
        Assert.Equal("start:c", cEvt.ToString("R", null));
        Assert.Equal("start:c", cEvt.ToString("F", null));
        Assert.Equal("m1:fail", uEvt.ToString("G", null));
        Assert.Equal("m1:fail:u", uEvt.ToString("R", null));
        Assert.Throws<FormatException>(() => cEvt.ToString("X", null));

        // Round-trip through R format
        Assert.Equal(cEvt, Event.Parse(cEvt.ToString("R", null)));
        Assert.Equal(uEvt, Event.Parse(uEvt.ToString("R", null)));

        // ISpanFormattable via generic helper when core targets net8.0+
        if (IsCoreNet8OrGreater())
        {
            Assert.Equal("m1:fail:u", InvokeGenericSpanFormattable(uEvt, "R"));
            Assert.Equal("m1:fail", InvokeGenericSpanFormattable(uEvt, "G"));
        }

        Span<char> small = stackalloc char[4];
        Assert.False(uEvt.TryFormat(small, out int written, "R", null));
        Assert.Equal(0, written);
    }

    [Fact]
    public void Event_SeededRandomRoundTrip_ParseAndFormatAgree()
    {
        var rng = new Random(20261215);
        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789_";

        Span<char> buffer = stackalloc char[64];
        for (int i = 0; i < 100; i++)
        {
            int len = rng.Next(1, 12);
            var chars = new char[len];
            for (int j = 0; j < len; j++)
                chars[j] = alphabet[rng.Next(alphabet.Length)];
            var alias = new string(chars);
            if (i % 5 == 0) alias = $"comp{i}:{alias}";

            var ctrl = rng.Next(2) == 0 ? Controllability.Controllable : Controllability.Uncontrollable;
            var original = new Event(alias, ctrl);

            var formatted = original.ToString("R", CultureInfo.InvariantCulture);
            var reparsed = Event.Parse(formatted);
            Assert.Equal(original, reparsed);

            Assert.True(original.TryFormat(buffer, out int written, "R", CultureInfo.InvariantCulture));
            Assert.Equal(formatted.Length, written);
            Assert.True(Event.TryParse(buffer.Slice(0, written), out var fromSpan));
            Assert.Equal(original, fromSpan);
        }
    }

    // -------------------------------------------------------------------------
    // State.Modern.cs, Transitions/Transition.Modern.cs
    // -------------------------------------------------------------------------

    [Fact]
    public void State_Deconstruct_PatternMatching_AndIEquatable()
    {
        var s1 = new State("idle", DfaMarking.Marked);
        var s2 = new State("idle", DfaMarking.Marked);
        var s3 = new State("idle", DfaMarking.Unmarked);
        var s4 = new State("busy", DfaMarking.Marked);

        var (alias, marking) = s1;
        Assert.Equal("idle", alias);
        Assert.Equal(DfaMarking.Marked, marking);

        Assert.True(s1 is ("idle", DfaMarking.Marked));
        Assert.True(s1 is { IsMarked: true, Alias: "idle" });
        Assert.True(s3 is { IsMarked: false });

        IEquatable<State> eq = s1;
        Assert.True(eq.Equals(s1));
        Assert.True(eq.Equals(s2));
        Assert.False(eq.Equals(s3));
        Assert.False(eq.Equals(s4));
        Assert.False(eq.Equals(null));
    }

    [Fact]
    public void DfaTransition_IEquatable_MatchesObjectEquals()
    {
        var q0 = new State("q0", DfaMarking.Marked);
        var q1 = new State("q1", DfaMarking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);

        var t1 = new DfaTransition(q0, a, q1);
        var t2 = new DfaTransition(new State("q0", DfaMarking.Marked), new Event("a", Controllability.Controllable), new State("q1", DfaMarking.Unmarked));
        var t3 = new DfaTransition(q0, b, q1);

        IEquatable<DfaTransition> eq = t1;
        Assert.True(eq.Equals(t1));
        Assert.True(eq.Equals(t2));
        Assert.False(eq.Equals(t3));
        Assert.False(eq.Equals(null));
        Assert.Equal(t1.Equals((object)t2), eq.Equals(t2));
        Assert.Equal(t1.Equals((object)t3), eq.Equals(t3));
    }

    // -------------------------------------------------------------------------
    // EfaTransition.Modern.cs
    // -------------------------------------------------------------------------

    [Fact]
    public void EfaTransition_Deconstruct3And5Elements_AndPatternMatching()
    {
        var count = new EfaVariable("count", 0, 3, 0);
        var start = new Event("start", Controllability.Controllable);
        var efa = new ExtendedFiniteAutomaton("Counter", new[] { "idle", "busy" }, "idle", new[] { "idle" });
        efa.AddTransition("idle", start, "busy", count < 3, new[] { count.Assign(count + 1) });

        var tr = Assert.Single(efa.Transitions);

        var (src, ev, dst) = tr;
        Assert.Equal("idle", src);
        Assert.Equal(start, ev);
        Assert.Equal("busy", dst);

        var (src5, ev5, dst5, guard, updates) = tr;
        Assert.Equal("idle", src5);
        Assert.Equal(start, ev5);
        Assert.Equal("busy", dst5);
        Assert.Same(tr.Guard, guard);
        Assert.Single(updates);
        Assert.Same(count, updates[0].Variable);

        Assert.True(tr is ("idle", _, "busy"));
        Assert.True(tr is { Source: "idle", Target: "busy", Updates.Count: 1 });
    }

    // -------------------------------------------------------------------------
    // DeterministicFiniteAutomaton.Modern.cs
    // -------------------------------------------------------------------------

    [Fact]
    public void DeterministicFiniteAutomaton_Deconstruct_NonEmptyAndEmpty()
    {
        var q0 = new State("q0", DfaMarking.Marked);
        var q1 = new State("q1", DfaMarking.Unmarked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);

        var dfa = new DeterministicFiniteAutomaton(
            new[] { new DfaTransition(q0, a, q1), new DfaTransition(q1, b, q0) },
            q0,
            "Cycle");

        var (states, events, initial) = dfa;
        Assert.Equal(q0, initial);
        Assert.Equal(new HashSet<AbstractState> { q0, q1 }, states.ToHashSet());
        Assert.Equal(new HashSet<AbstractEvent> { a, b }, events.ToHashSet());

        var empty = new DeterministicFiniteAutomaton(Array.Empty<DfaTransition>(), q1, "NoMarked").CoaccessiblePart;
        var (emptyStates, emptyEvents, emptyInitial) = empty;
        Assert.Empty(emptyStates);
        Assert.Empty(emptyEvents);
        Assert.Null(emptyInitial);
    }

    [Fact]
    public void Net8Interfaces_ImplementedWhenCoreTargetsNet8()
    {
        if (!IsCoreNet8OrGreater()) return;

        Assert.True(typeof(IParsable<>).MakeGenericType(typeof(Event)).IsAssignableFrom(typeof(Event)));
        Assert.True(typeof(ISpanParsable<>).MakeGenericType(typeof(Event)).IsAssignableFrom(typeof(Event)));
        Assert.True(typeof(ISpanFormattable).IsAssignableFrom(typeof(Event)));
        Assert.True(typeof(ISpanFormattable).IsAssignableFrom(typeof(PetriMarking)));
        Assert.True(typeof(ISpanFormattable).IsAssignableFrom(typeof(Place)));
        Assert.True(typeof(ISpanFormattable).IsAssignableFrom(typeof(PetriTransition)));

        var p1 = new Place("p1");
        PetriMarking m = [new(p1, 7)];
        Assert.Equal("p1: 7", InvokeGenericSpanFormattable(m, "G"));
    }

    private static bool IsCoreNet8OrGreater()
    {
        var tfm = typeof(Event).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
        return tfm is not null && tfm.StartsWith(".NETCoreApp", StringComparison.OrdinalIgnoreCase);
    }

    private static object InvokeGenericParsable(Type type, string input) =>
        typeof(ModernApiTests)
            .GetMethod(nameof(ParseViaIParsable), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type)
            .Invoke(null, new object[] { input })!;

    private static object InvokeGenericSpanParsable(Type type, string input) =>
        typeof(ModernApiTests)
            .GetMethod(nameof(ParseViaISpanParsable), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type)
            .Invoke(null, new object[] { input })!;

    private static string InvokeGenericSpanFormattable(object value, string format) =>
        (string)typeof(ModernApiTests)
            .GetMethod(nameof(FormatViaISpanFormattable), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(value.GetType())
            .Invoke(null, new object[] { value, format })!;

    private static T ParseViaIParsable<T>(string s) where T : IParsable<T> =>
        T.Parse(s, CultureInfo.InvariantCulture);

    private static T ParseViaISpanParsable<T>(string s) where T : ISpanParsable<T> =>
        T.Parse(s.AsSpan(), CultureInfo.InvariantCulture);

    private static string FormatViaISpanFormattable<T>(T value, string format) where T : ISpanFormattable
    {
        Span<char> buf = stackalloc char[64];
        Assert.True(value.TryFormat(buf, out int written, format, CultureInfo.InvariantCulture));
        return new string(buf.Slice(0, written));
    }
}
