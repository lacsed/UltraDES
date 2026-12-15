#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UltraDES;
using UltraDES.Efa;
using UltraDES.PetriNets;
using UltraDES.Systems;
using UltraDES.Timed;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

public class RunPipeTests
{
    private static Event Ev(string name, bool controllable = true) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    private static AbstractState St(string name, bool marked = false) =>
        new State(name, marked ? UltraDES.Marking.Marked : UltraDES.Marking.Unmarked);

    // ---------- DFA Run, pipe |, strict >>, Execute, TryExecute ----------

    [Fact]
    public void DfaRun_LenientStrictPatternMatchingDeconstructionAndStuckIdempotence()
    {
        var a = Ev("a");
        var b = Ev("b", false);
        var c = Ev("c");

        var q0 = St("q0", true);
        var q1 = St("q1", false);
        var q2 = St("q2", true);

        var dfa = new DFA(
            new[]
            {
                (q0, (AbstractEvent)a, q1),
                (q1, (AbstractEvent)b, q2),
                (q2, (AbstractEvent)a, q0)
            },
            q0,
            "Sample");

        // Lenient pipe from Start() and directly from DFA
        var r1 = dfa.Start() | a | b;
        var r2 = dfa | a | b;
        Assert.Equal(r1, r2);
        Assert.True(r1 == r2);
        Assert.False(r1 != r2);
        Assert.Equal(r1.GetHashCode(), r2.GetHashCode());

        // Pattern matching
        Assert.True(r1 is { IsDefined: true, IsMarked: true, HasFailed: false });
        Assert.Equal(q2, r1.State);
        Assert.Equal(new AbstractEvent[] { a, b }, r1.Trace);
        Assert.Equal(new AbstractEvent[] { a }, r1.Enabled.ToArray());

        // Sequence pipe
        var rSeq = dfa | new AbstractEvent[] { a, b, a };
        Assert.True(rSeq is { IsDefined: true, IsMarked: true });
        Assert.Equal(q0, rSeq.State);
        Assert.Equal(3, rSeq.Trace.Count);

        // Stuck run is idempotent and records only the FIRST failure
        var stuck1 = dfa.Start() | a | c;
        Assert.True(stuck1 is { IsDefined: false, IsMarked: false, HasFailed: true });
        Assert.Equal(c, stuck1.FailedLabel);
        Assert.Equal(new AbstractEvent[] { a }, stuck1.Trace);
        Assert.Empty(stuck1.Enabled);
        Assert.Throws<InvalidOperationException>(() => _ = stuck1.State);

        var stuck2 = stuck1 | b | a;
        Assert.Equal(stuck1, stuck2);
        Assert.Equal(c, stuck2.FailedLabel);
        Assert.Equal(new AbstractEvent[] { a }, stuck2.Trace);

        // Deconstruction (defined and stuck — stuck must NOT throw)
        var (sOk, ok1) = r1;
        Assert.True(ok1);
        Assert.Equal(q2, sOk);

        var (sOk2, ok2, tr2) = r1;
        Assert.True(ok2);
        Assert.Equal(q2, sOk2);
        Assert.Equal(new AbstractEvent[] { a, b }, tr2);

        var (sBad, okBad, trBad) = stuck1;
        Assert.False(okBad);
        Assert.Null(sBad);
        Assert.Equal(new AbstractEvent[] { a }, trBad);

        // Strict stepping >> and Step
        var strict = dfa.Start() >> a >> b;
        Assert.Equal(q2, strict.State);
        Assert.Equal(r1, strict);

        var strictDirect = dfa >> a >> b;
        Assert.Equal(r1, strictDirect);

        var ex = Assert.Throws<UndefinedTransitionException>(() => _ = dfa.Start() >> a >> c);
        Assert.Equal(q1, ex.State);
        Assert.Equal(c, ex.Label);
        Assert.IsAssignableFrom<InvalidOperationException>(ex);

        // Strict step on already stuck run also throws UndefinedTransitionException
        Assert.Throws<UndefinedTransitionException>(() => _ = stuck1 >> b);

        // TryStep
        Assert.True(dfa.Start().TryStep(a, out var afterA));
        Assert.Equal(q1, afterA.State);
        Assert.False(afterA.TryStep(c, out var afterFail));
        Assert.False(afterFail.IsDefined);

        // StartAt
        var fromQ1 = dfa.StartAt(q1) | b;
        Assert.True(fromQ1.IsDefined);
        Assert.Equal(q2, fromQ1.State);

        // Execute & TryExecute
        Assert.Equal(q2, dfa.Execute(a, b));
        Assert.Equal(q0, dfa.Execute(new List<AbstractEvent> { a, b, a }));
        var execEx = Assert.Throws<UndefinedTransitionException>(() => dfa.Execute(a, c));
        Assert.Equal(q1, execEx.State);
        Assert.Equal(c, execEx.Label);

        Assert.True(dfa.TryExecute([a, b], out var last));
        Assert.Equal(q2, last);
        Assert.False(dfa.TryExecute([a, c], out var none));
        Assert.Null(none);
    }

    [Fact]
    public void Run_HasNoImplicitConversionToState()
    {
        var implicitOps = typeof(Run<AbstractState, AbstractEvent>)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == "op_Implicit")
            .ToArray();
        Assert.Empty(implicitOps);
    }

    [Fact]
    public void Run_PersistentTraceSharing_BranchingDoesNotInterfere()
    {
        var a = Ev("a");
        var b = Ev("b");
        var q0 = St("q0", true);
        var q1 = St("q1", false);
        var q2 = St("q2", true);
        var dfa = new DFA(
            new[]
            {
                (q0, (AbstractEvent)a, q1),
                (q1, (AbstractEvent)a, q0),
                (q1, (AbstractEvent)b, q2)
            },
            q0,
            "Branch");

        var prefix = dfa.Start() | a;
        var branchA = prefix | a;
        var branchB = prefix | b;

        Assert.Equal(new AbstractEvent[] { a }, prefix.Trace);
        Assert.Equal(new AbstractEvent[] { a, a }, branchA.Trace);
        Assert.Equal(new AbstractEvent[] { a, b }, branchB.Trace);
        Assert.Equal(q0, branchA.State);
        Assert.Equal(q2, branchB.State);
    }

    [Theory]
    [InlineData(4001)]
    [InlineData(4002)]
    [InlineData(4003)]
    public void RandomDfas_RunPipeAgreesWithRunWord(int seed)
    {
        var rng = new Random(seed);
        var events = new AbstractEvent[] { Ev("a"), Ev("b", false), Ev("c") };

        for (var trial = 0; trial < 10; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, events, $"R_{seed}_{trial}", minStates: 2, maxStates: 6);
            foreach (var word in AutomataTestHelpers.EnumerateWords(events, 3))
            {
                var (expectedDef, expectedMarked) = AutomataTestHelpers.RunWord(dfa, word);
                var run = dfa.Start() | word;
                Assert.Equal(expectedDef, run.IsDefined);
                Assert.Equal(expectedDef && expectedMarked, run.IsMarked);
                Assert.Equal(expectedDef, dfa.TryExecute(word, out _));

                if (expectedDef)
                {
                    Assert.Equal(word, run.Trace);
                    var strict = dfa.Start() >> word;
                    Assert.Equal(run.State, strict.State);
                    Assert.Equal(run.State, dfa.Execute(word));
                }
                else
                {
                    Assert.True(run.HasFailed);
                    Assert.Throws<UndefinedTransitionException>(() => _ = dfa.Start() >> word);
                    Assert.Throws<UndefinedTransitionException>(() => dfa.Execute(word));
                }
            }
        }
    }

    // ---------- NFA SetRun ----------

    [Theory]
    [InlineData(5001)]
    [InlineData(5002)]
    [InlineData(5003)]
    public void RandomEpsilonNfas_SetRunAgreesWithDeterminizeAndGroundTruth(int seed)
    {
        var rng = new Random(seed);
        var events = new AbstractEvent[] { Ev("a"), Ev("b", false) };

        for (var trial = 0; trial < 8; trial++)
        {
            var nStates = rng.Next(3, 6);
            var states = Enumerable.Range(0, nStates)
                .Select(i => (AbstractState)St($"q{i}", rng.NextDouble() < 0.35))
                .ToArray();
            var transitions = new List<UltraDES.Transition>();
            for (var s = 0; s < nStates; s++)
            {
                for (var d = 0; d < nStates; d++)
                {
                    if (rng.NextDouble() < 0.25)
                        transitions.Add(new UltraDES.Transition(states[s], Epsilon.EpsilonEvent, states[d]));
                    foreach (var e in events)
                        if (rng.NextDouble() < 0.3)
                            transitions.Add(new UltraDES.Transition(states[s], e, states[d]));
                }
            }

            var nfa = new NFA(transitions, states[0], $"NFA_{seed}_{trial}");
            var det = nfa.Determinize;

            foreach (var word in AutomataTestHelpers.EnumerateWords(events, 3))
            {
                var (def, marked) = AutomataTestHelpers.RunNfaWord(nfa, word);
                var setRun = nfa.Start() | word;
                var detRun = det.Start() | word;

                Assert.Equal(!def, setRun.IsEmpty);
                Assert.Equal(def && marked, setRun.ContainsMarked);
                Assert.Equal(detRun.IsDefined, !setRun.IsEmpty);
                Assert.Equal(detRun.IsMarked, setRun.ContainsMarked);

                if (def)
                    Assert.Equal(word, setRun.Trace);
            }
        }
    }

    [Fact]
    public void SetRun_EmptyIdempotenceAndValueEquality()
    {
        var a = Ev("a");
        var b = Ev("b");
        var q0 = St("q0");
        var q1 = St("q1", true);
        var q2 = St("q2");
        var nfa = new NFA(
            new[]
            {
                new UltraDES.Transition(q0, a, q1),
                new UltraDES.Transition(q0, a, q2)
            },
            q0,
            "BranchNfa");

        var r1 = nfa.Start() | a;
        var r2 = nfa | a;
        Assert.Equal(r1, r2);
        Assert.Equal(r1.GetHashCode(), r2.GetHashCode());
        Assert.Equal(2, r1.States.Count);
        Assert.True(r1.ContainsMarked);

        var empty1 = r1 | b;
        Assert.True(empty1.IsEmpty);
        Assert.False(empty1.ContainsMarked);
        Assert.Empty(empty1.States);

        var empty2 = empty1 | a;
        Assert.Equal(empty1, empty2);
    }

    // ---------- PetriNet Run, Pipe, and Fire overload resolution ----------

    [Fact]
    public void PetriNet_FireOverloadResolution_CompileAndRuntimeTest()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var p3 = new Place("p3");
        var t1 = new PetriTransition("t1");
        var t2 = new PetriTransition("t2");

        var net = new PetriNet(
            new (Node, Node)[]
            {
                (p1, t1), (t1, p2),
                (p2, t2), (t2, p3)
            },
            "Chain");

        var m0 = new UltraDES.PetriNets.Marking(new[] { (p1, 1u), (p2, 0u), (p3, 0u) });

        // 1. Existing Fire(Marking, Transition)
        var mSingle = net.Fire(m0, t1);
        Assert.Equal(1u, mSingle[p2]);

        // 2. New Fire(Marking, params Transition[]) with 2+ arguments
        var mParams = net.Fire(m0, t1, t2);
        Assert.Equal(1u, mParams[p3]);

        // 3. New Fire(Marking, params Transition[]) with 0 arguments
        var mZero = net.Fire(m0);
        Assert.Equal(m0, mZero);

        // 4. Existing Fire(Marking, IEnumerable<Transition>) with List<Transition>
        IEnumerable<PetriTransition> seq = new List<PetriTransition> { t1, t2 };
        var mEnum = net.Fire(m0, seq);
        Assert.Equal(mParams, mEnum);

        // 5. Array argument
        var mArray = net.Fire(m0, new[] { t1, t2 });
        Assert.Equal(mParams, mArray);

        // 6. C# 12/13 collection expression
        var mCollExpr = net.Fire(m0, [t1, t2]);
        Assert.Equal(mParams, mCollExpr);
    }

    [Fact]
    public void PetriNet_RunAndPetriNetSystem_AgreeWithFireOnRandomNets()
    {
        var rng = new Random(6060);

        for (var trial = 0; trial < 15; trial++)
        {
            var places = Enumerable.Range(0, 4).Select(i => new Place($"p{i}")).ToArray();
            var transitions = Enumerable.Range(0, 4).Select(i => new PetriTransition($"t{i}")).ToArray();

            var arcs = new List<(Node, Node, uint)>();
            var usedPairs = new HashSet<(Node, Node)>();
            foreach (var t in transitions)
            {
                // At least one input and one output so every transition is in the net.
                var pIn = places[rng.Next(places.Length)];
                var pOut = places[rng.Next(places.Length)];
                if (usedPairs.Add((pIn, t))) arcs.Add((pIn, t, (uint)rng.Next(1, 3)));
                if (usedPairs.Add((t, pOut))) arcs.Add((t, pOut, (uint)rng.Next(1, 3)));
            }

            var net = new PetriNet(arcs, $"PN_{trial}");
            var m0 = new UltraDES.PetriNets.Marking(places.Select(p => (p, (uint)rng.Next(0, 3))));
            var sys = net.WithInitialMarking(m0);

            for (var walk = 0; walk < 15; walk++)
            {
                var len = rng.Next(1, 6);
                var seq = Enumerable.Range(0, len).Select(_ => transitions[rng.Next(transitions.Length)]).ToArray();

                UltraDES.PetriNets.Marking? expected = null;
                var shouldSucceed = true;
                try
                {
                    expected = net.Fire(m0, (IEnumerable<PetriTransition>)seq);
                }
                catch (InvalidOperationException)
                {
                    shouldSucceed = false;
                }

                var run = net.Start(m0) | seq;
                var sysRun = sys | seq;

                Assert.Equal(shouldSucceed, run.IsDefined);
                Assert.Equal(shouldSucceed, sysRun.IsDefined);

                if (shouldSucceed)
                {
                    Assert.Equal(expected, run.State);
                    Assert.Equal(expected, sysRun.State);
                    Assert.True(sysRun.IsMarked); // prefix-closed
                    Assert.Equal(expected, (net.Start(m0) >> seq).State);
                    Assert.Equal(expected, (sys >> seq).State);
                }
                else
                {
                    Assert.True(run.HasFailed);
                    Assert.Throws<UndefinedTransitionException>(() => _ = net.Start(m0) >> seq);
                }
            }
        }
    }

    // ---------- EFA Run ----------

    [Fact]
    public void Efa_RunAndPipe_AgreeWithFlatten()
    {
        var load = Ev("load");
        var process = Ev("process");
        var unload = Ev("unload");
        var count = new EfaVariable("count", 0, 2, initialValue: 0, markedValues: new[] { 0 });

        var efa = new ExtendedFiniteAutomaton("Cell", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", load, "busy", count < 2, count.Increment())
            .AddTransition("busy", process, "idle")
            .AddTransition("idle", unload, "idle", count > 0, count.Decrement());

        var flat = efa.Flatten();

        var r = efa.Start() | load | process | load | process;
        Assert.True(r is { IsDefined: true, IsMarked: false });
        Assert.Equal("idle", r.State.Location);
        Assert.Equal(2, r.State[count]);
        Assert.Equal(2, r.State["count"]);
        Assert.Equal("idle{count=2}", r.State.ToString());

        // Cannot load a 3rd part (guard count < 2 fails)
        var stuck = r | load;
        Assert.False(stuck.IsDefined);
        Assert.Equal(load, stuck.FailedLabel);

        // Unloading twice returns to marked state
        var done = r >> unload >> unload;
        Assert.True(done is { IsDefined: true, IsMarked: true });
        Assert.Equal(0, done.State[count]);

        // Compare every word of length <= 4 against Flatten()
        var events = new AbstractEvent[] { load, process, unload };
        foreach (var word in AutomataTestHelpers.EnumerateWords(events, 4))
        {
            var (def, mk) = AutomataTestHelpers.RunWord(flat, word);
            var run = efa.Start() | word;
            Assert.Equal(def, run.IsDefined);
            Assert.Equal(def && mk, run.IsMarked);
        }
    }

    [Fact]
    public void EfaSystem_RunAndPipe_SharedVariableComposition()
    {
        var s1 = Ev("s1", true);
        var f1 = Ev("f1", false);
        var s2 = Ev("s2", true);
        var f2 = Ev("f2", false);
        var buf = new EfaVariable("buf", 0, 1, initialValue: 0, markedValues: new[] { 0 });

        var m1 = new ExtendedFiniteAutomaton("M1", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", s1, "busy")
            .AddTransition("busy", f1, "idle", buf < 1, buf.Increment());

        var m2 = new ExtendedFiniteAutomaton("M2", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", s2, "busy", buf > 0, buf.Decrement())
            .AddTransition("busy", f2, "idle");

        var sys = new EfaSystem().AddPlant(m1).AddPlant(m2);
        var run = sys.Start() | s1 | f1 | s2 | f2;
        Assert.True(run is { IsDefined: true, IsMarked: true });
        Assert.Equal(0, run.State[buf]);
        Assert.Equal("idle", run.State.LocationOf(m1));
        Assert.Equal("idle", run.State.LocationOf(m2));
        Assert.Equal("M1.idle, M2.idle{buf=0}", run.State.ToString());

        // s2 cannot start when buffer is empty
        var bad = sys.Start() | s2;
        Assert.False(bad.IsDefined);
        Assert.Equal(s2, bad.FailedLabel);
    }

    // ---------- TDES / TimedRun ----------

    [Fact]
    public void TimedRun_TickAndTicks_MatchActivityTransitionGraphBounds()
    {
        // Brandin & Wonham (1994): alpha has bounds [1, 1], beta has bounds [2, 3].
        var alpha = Ev("alpha", true);
        var beta = Ev("beta", false);
        var atg = new ActivityTransitionGraph("G", new[] { "idle", "done" }, "idle", new[] { "done" })
            .AddTransition("idle", alpha, "done", lower: 2, upper: 3)
            .AddTransition("done", beta, "idle", lower: 1, upper: null);

        var ttg = atg.ToTimedTransitionGraph();

        // Too early: alpha needs 2 ticks before it becomes enabled.
        var early = ttg.Start().Ticks(1) | alpha;
        Assert.False(early.IsDefined);
        Assert.Equal(alpha, early.FailedLabel);

        // After 2 ticks, alpha is enabled and leads to marked activity "done".
        var onTime = ttg.Start().Ticks(2) | alpha;
        Assert.True(onTime is { IsDefined: true, IsMarked: true });
        Assert.Equal(new AbstractEvent[] { TimedRun.DefaultTick, TimedRun.DefaultTick, alpha }, onTime.Trace);

        // After 3 ticks, alpha is STILL enabled, but a 4th tick is blocked by upper bound 3.
        var atDeadline = ttg.Start().Ticks(3);
        Assert.True(atDeadline.IsDefined);
        var pastDeadline = atDeadline.Tick();
        Assert.False(pastDeadline.IsDefined);
        Assert.Equal(TdesSupervisoryControl.DefaultTick, pastDeadline.FailedLabel);

        // Strict StepTicks throws when exceeding upper bound.
        var ex = Assert.Throws<UndefinedTransitionException>(() => _ = ttg.Start().StepTicks(4));
        Assert.Equal(TdesSupervisoryControl.DefaultTick, ex.Label);

        // Custom tick event support
        var customTick = Ev("tock", false);
        var customTtg = atg.ToTimedTransitionGraph(tick: customTick);
        var customRun = customTtg.Start().Ticks(2, customTick) | alpha;
        Assert.True(customRun is { IsDefined: true, IsMarked: true });
        Assert.Equal(new AbstractEvent[] { customTick, customTick, alpha }, customRun.Trace);
    }

    // ---------- Generic Run.From & RunExtensions on custom systems ----------

    private sealed class CounterSystem : DeterministicTransitionSystemBase<int, string>
    {
        private readonly int _max;
        public CounterSystem(int max) => _max = max;
        public override string Name => $"Counter({_max})";
        public override int InitialState => 0;
        public override IEnumerable<string> Alphabet => new[] { "inc", "dec" };
        public override IEnumerable<string> Enabled(int state)
        {
            if (state < _max) yield return "inc";
            if (state > 0) yield return "dec";
        }
        public override bool TryStep(int state, string label, out int next)
        {
            if (label == "inc" && state < _max) { next = state + 1; return true; }
            if (label == "dec" && state > 0) { next = state - 1; return true; }
            next = 0;
            return false;
        }
        public override bool IsMarked(int state) => state == 0;
    }

    [Fact]
    public void GenericRunFactoryAndExtensions_WorkOnCustomDeterministicSystem()
    {
        IDeterministicTransitionSystem<int, string> counter = new CounterSystem(3);

        var run = Run.From(counter) | "inc" | "inc" | "dec";
        Assert.True(run is { IsDefined: true, IsMarked: false });
        Assert.Equal(1, run.State);
        Assert.Same(counter, run.System);
        Assert.Same(counter, run.Relation);

        Assert.Equal(0, counter.Execute("inc", "dec"));
        Assert.True(counter.TryExecute(["inc", "inc", "inc"], out var top));
        Assert.Equal(3, top);
        Assert.False(counter.TryExecute(["dec"], out _));
        Assert.Equal(4, counter.Reachable().Count);
        Assert.True(counter.IsNonblocking());
        Assert.True(counter.IsReversible());
        Assert.True(counter.IsDeadlockFree());
    }
}
