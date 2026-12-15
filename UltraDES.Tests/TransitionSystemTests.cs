#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using UltraDES.Efa;
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

public class TransitionSystemTests
{
    private static Event Ev(string name, bool controllable = true) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    private static AbstractState St(string name, bool marked = false) =>
        new State(name, marked ? UltraDES.Marking.Marked : UltraDES.Marking.Unmarked);

    private static NFA BuildRandomNfa(
        Random rng,
        AbstractEvent[] observableEvents,
        string name,
        int minStates = 3,
        int maxStates = 6,
        double edgeProb = 0.3,
        double epsProb = 0.25,
        double markProb = 0.35)
    {
        var nStates = rng.Next(minStates, maxStates + 1);
        var states = Enumerable.Range(0, nStates)
            .Select(i => (AbstractState)St($"{name}_q{i}", rng.NextDouble() < markProb))
            .ToArray();

        var transitions = new List<UltraDES.Transition>();
        for (var s = 0; s < nStates; s++)
        {
            for (var d = 0; d < nStates; d++)
            {
                if (rng.NextDouble() < epsProb)
                    transitions.Add(new UltraDES.Transition(states[s], Epsilon.EpsilonEvent, states[d]));

                foreach (var e in observableEvents)
                {
                    if (rng.NextDouble() < edgeProb)
                        transitions.Add(new UltraDES.Transition(states[s], e, states[d]));
                }
            }
        }

        return new NFA(transitions, states[0], name);
    }

    // ---------- DFA interface, TryStep, EnabledEvents, Reachable, IsNonblocking, Accepts, Generates ----------

    [Theory]
    [InlineData(1001)]
    [InlineData(1002)]
    [InlineData(1003)]
    [InlineData(1004)]
    [InlineData(1005)]
    public void RandomDfas_GenericAlgorithmsMatchNativeDfa(int seed)
    {
        var rng = new Random(seed);
        var events = new AbstractEvent[] { Ev("a"), Ev("b", false), Ev("c") };

        for (var trial = 0; trial < 15; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, events, $"G_{seed}_{trial}", minStates: 2, maxStates: 7);
            var map = AutomataTestHelpers.BuildTransitionMap(dfa);

            // TryStep & EnabledEvents agree with BuildTransitionMap on every state and event.
            foreach (var s in dfa.States)
            {
                var expectedEnabled = map[s].Keys.ToHashSet();
                var actualEnabled = dfa.EnabledEvents(s).ToHashSet();
                Assert.Equal(expectedEnabled, actualEnabled);

                foreach (var e in events)
                {
                    var expectedOk = map[s].TryGetValue(e, out var expectedNext);
                    var actualOk = dfa.TryStep(s, e, out var actualNext);
                    Assert.Equal(expectedOk, actualOk);
                    if (expectedOk)
                        Assert.Equal(expectedNext, actualNext);
                }
            }

            // Generic Reachable == AccessiblePart.States
            var expectedReachable = dfa.AccessiblePart.States.ToHashSet();
            var actualReachable = dfa.Reachable().ToHashSet();
            Assert.Equal(expectedReachable, actualReachable);

            // ReachabilityGraph matches reachable states, marked states, and edges.
            var rg = dfa.ReachabilityGraph();
            Assert.Equal(expectedReachable, rg.States.ToHashSet());
            foreach (var s in rg.States)
                Assert.Equal(s.IsMarked, rg.IsMarked(s));

            // Generic IsNonblocking agrees with native AccessiblePart.Size == Trim.Size.
            var expectedNonblocking = dfa.AccessiblePart.Size == dfa.Trim.Size;
            Assert.Equal(expectedNonblocking, dfa.IsNonblocking());

            // Deadlocks & IsDeadlockFree agree with reachable states having 0 outgoing edges.
            var expectedDeadlocks = expectedReachable.Where(s => map[s].Count == 0).ToHashSet();
            Assert.Equal(expectedDeadlocks, dfa.Deadlocks().ToHashSet());
            Assert.Equal(expectedDeadlocks.Count == 0, dfa.IsDeadlockFree());

            // Generates & Accepts agree with RunWord across all words of length <= 3.
            foreach (var word in AutomataTestHelpers.EnumerateWords(events, 3))
            {
                var (defined, marked) = AutomataTestHelpers.RunWord(dfa, word);
                Assert.Equal(defined, dfa.Generates(word));
                Assert.Equal(defined && marked, dfa.Accepts(word));
            }

            // Traces(3) matches CollectLanguages generated words.
            var (expectedGen, _) = AutomataTestHelpers.CollectLanguages(dfa, events, 3);
            var actualTraces = dfa.Traces(3).Select(AutomataTestHelpers.WordKey).ToHashSet();
            Assert.Equal(expectedGen, actualTraces);
        }
    }

    [Fact]
    public void ComposedAndMinimalDfas_TryStepAndGenericAlgorithmsWork()
    {
        var a = Ev("a");
        var b = Ev("b", false);
        var c = Ev("c");

        var q0 = St("q0", true);
        var q1 = St("q1");
        var g1 = new DFA(new[] { (q0, (AbstractEvent)a, q1), (q1, (AbstractEvent)b, q0) }, q0, "G1");

        var r0 = St("r0", true);
        var r1 = St("r1");
        var g2 = new DFA(new[] { (r0, (AbstractEvent)b, r1), (r1, (AbstractEvent)c, r0) }, r0, "G2");

        // Multi-component ParallelComposition
        var par = g1.ParallelCompositionWith(g2);
        Assert.Equal(par.AccessiblePart.States.ToHashSet(), par.Reachable().ToHashSet());
        Assert.True(par.IsNonblocking());
        Assert.True(par.IsReversible());
        Assert.True(par.IsDeadlockFree());
        Assert.True(par.Accepts(a, b, c));
        Assert.False(par.Generates(b));

        // Product
        var prod = g1.ProductWith(g2);
        Assert.Equal(prod.AccessiblePart.States.ToHashSet(), prod.Reachable().ToHashSet());

        // Minimal (can hold CompoundState elements inside a single-component _statesList[0])
        var m0 = St("m0", true);
        var m1 = St("m1", true);
        var m2 = St("m2", true);
        var cyclic = new DFA(
            new[]
            {
                (m0, (AbstractEvent)a, m1),
                (m1, (AbstractEvent)a, m2),
                (m2, (AbstractEvent)a, m0)
            },
            m0,
            "Cycle3");
        var minimal = cyclic.Minimal;
        Assert.Equal(1, minimal.Size);
        Assert.True(minimal.TryStep(minimal.InitialState, a, out var next));
        Assert.Equal(minimal.InitialState, next);
        Assert.Equal(new AbstractEvent[] { a }, minimal.EnabledEvents(minimal.InitialState).ToArray());
        Assert.True(minimal.Accepts(a, a, a));
    }

    [Fact]
    public void Dfa_CacheInvalidatesAfterInPlaceSimplify()
    {
        var a = Ev("a");
        var b = Ev("b");
        var c = Ev("c");
        var q0 = St("q0", true);
        var q1 = St("q1");
        var r0 = St("r0", true);
        var r1 = St("r1");

        var g1 = new DFA(new[] { (q0, (AbstractEvent)a, q1), (q1, (AbstractEvent)b, q0) }, q0, "G1");
        var g2 = new DFA(new[] { (r0, (AbstractEvent)b, r1), (r1, (AbstractEvent)c, r0) }, r0, "G2");
        var par = g1.ParallelCompositionWith(g2);

        // Prime cache before in-place mutation.
        Assert.True(par.TryStep(par.InitialState, a, out var nextBefore));

        // ToRegularExpression calls Simplify() in-place, collapsing multi-component DFA to 1 component.
        _ = par.ToRegularExpression;

        Assert.True(par.TryStep(par.InitialState, a, out var nextAfter));
        Assert.Equal(nextBefore, nextAfter);
        Assert.Equal(par.AccessiblePart.States.ToHashSet(), par.Reachable().ToHashSet());

        // Obsolete simplifyName() replaces _statesList[0] entries in-place; cache must still invalidate.
#pragma warning disable CS0618
        par.simplifyName();
#pragma warning restore CS0618
        Assert.True(par.TryStep(par.InitialState, a, out var nextAfterRename));
        Assert.True(par.TryStep(nextAfterRename, b, out _));
        Assert.Equal(par.AccessiblePart.States.ToHashSet(), par.Reachable().ToHashSet());
    }

    [Fact]
    public void EmptyDfa_ImplementsInterfaceCleanly()
    {
        var a = Ev("a");
        var q0 = St("q0", marked: false);
        var empty = new DFA(new[] { (q0, (AbstractEvent)a, q0) }, q0, "Empty").Trim;
        Assert.Equal(0, empty.Size);

        IDeterministicTransitionSystem<AbstractState, AbstractEvent> dts = empty;
        Assert.Empty(dts.InitialStates);
        Assert.Throws<InvalidOperationException>(() => _ = dts.InitialState);
        Assert.Empty(empty.Reachable());
        Assert.Empty(empty.Deadlocks());
        Assert.True(empty.IsDeadlockFree());
        Assert.True(empty.IsNonblocking());
        Assert.True(empty.IsReversible());
        Assert.False(empty.Generates());
        Assert.False(empty.Accepts());
        Assert.Empty(empty.Traces(3));
        Assert.Empty(empty.StronglyConnectedComponents());
        Assert.False(empty.TryStep(q0, a, out _));
        Assert.Empty(empty.EnabledEvents(q0));

        var converted = empty.ToDeterministicFiniteAutomaton();
        Assert.Equal(0, converted.Size);
    }

    [Fact]
    public void Dfa_ForeignOrRemovedState_TryStepAndEnabledReturnEmpty()
    {
        var a = Ev("a");
        var q0 = St("q0", true);
        var q1 = St("q1", false);
        var qUnreach = St("qU", false);
        var foreign = St("foreign", false);

        var dfa = new DFA(
            new[]
            {
                (q0, (AbstractEvent)a, q1),
                (qUnreach, (AbstractEvent)a, q0)
            },
            q0,
            "WithUnreach").AccessiblePart;

        Assert.False(dfa.TryStep(qUnreach, a, out _));
        Assert.Empty(dfa.EnabledEvents(qUnreach));
        Assert.False(dfa.TryStep(foreign, a, out _));
        Assert.Empty(dfa.EnabledEvents(foreign));
    }

    // ---------- NFA & Epsilon transitions ----------

    [Theory]
    [InlineData(2001)]
    [InlineData(2002)]
    [InlineData(2003)]
    public void RandomEpsilonNfas_AlgorithmsAndConversionAgreeWithDeterminize(int seed)
    {
        var rng = new Random(seed);
        var events = new AbstractEvent[] { Ev("a"), Ev("b", false) };

        for (var trial = 0; trial < 10; trial++)
        {
            var nfa = BuildRandomNfa(rng, events, $"N_{seed}_{trial}");
            var det = nfa.Determinize;

            // Generates & Accepts match ground-truth epsilon-NFA simulator and Determinize.
            foreach (var word in AutomataTestHelpers.EnumerateWords(events, 3))
            {
                var (def, mk) = AutomataTestHelpers.RunNfaWord(nfa, word);
                Assert.Equal(def, nfa.Generates(word));
                Assert.Equal(def && mk, nfa.Accepts(word));
                Assert.Equal(det.Generates(word), nfa.Generates(word));
                Assert.Equal(det.Accepts(word), nfa.Accepts(word));
            }

            // Traces(3) matches Determinize.Traces(3) even with epsilon cycles!
            var nfaTraces = nfa.Traces(3).Select(AutomataTestHelpers.WordKey).ToHashSet();
            var detTraces = det.Traces(3).Select(AutomataTestHelpers.WordKey).ToHashSet();
            Assert.Equal(detTraces, nfaTraces);

            // ToDeterministicFiniteAutomaton is language-equivalent to Determinize.
            var converted = nfa.ToDeterministicFiniteAutomaton();
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(det, converted));
        }
    }

    [Fact]
    public void Nfa_EpsilonSuccessorsExposedDirectlyOnInterface()
    {
        var a = Ev("a");
        var q0 = St("q0");
        var q1 = St("q1");
        var q2 = St("q2", true);
        var nfa = new NFA(
            new[]
            {
                new UltraDES.Transition(q0, Epsilon.EpsilonEvent, q1),
                new UltraDES.Transition(q1, a, q2)
            },
            q0,
            "Eps");

        IFiniteTransitionSystem<AbstractState, AbstractEvent> fts = nfa;
        Assert.Contains(q1, fts.Successors(q0, Epsilon.EpsilonEvent));
        Assert.Contains(Epsilon.EpsilonEvent, fts.Enabled(q0));
        Assert.True(nfa.Accepts(a));
        Assert.False(nfa.Accepts());
    }

    // ---------- Strongly Connected Components (Iterative Tarjan) & Reversibility ----------

    [Fact]
    public void StronglyConnectedComponents_MatchesMutualReachabilityAndTopologicalOrder()
    {
        var rng = new Random(3030);
        var events = new AbstractEvent[] { Ev("a"), Ev("b") };

        for (var trial = 0; trial < 20; trial++)
        {
            var dfa = AutomataTestHelpers.BuildRandomDfa(rng, events, $"SCC_{trial}", minStates: 4, maxStates: 9, edgeProb: 0.35);
            var sccs = dfa.StronglyConnectedComponents();
            var reachable = dfa.Reachable();

            // Partition covers every reachable state exactly once.
            var flat = sccs.SelectMany(c => c).ToList();
            Assert.Equal(reachable.Count, flat.Count);
            Assert.Equal(reachable.ToHashSet(), flat.ToHashSet());

            // Compute exact reachability matrix over reachable states.
            var map = AutomataTestHelpers.BuildTransitionMap(dfa);
            var canReach = new Dictionary<AbstractState, HashSet<AbstractState>>();
            foreach (var u in reachable)
            {
                var seen = new HashSet<AbstractState> { u };
                var q = new Queue<AbstractState>();
                q.Enqueue(u);
                while (q.Count > 0)
                {
                    var cur = q.Dequeue();
                    foreach (var nxt in map[cur].Values)
                        if (seen.Add(nxt)) q.Enqueue(nxt);
                }
                canReach[u] = seen;
            }

            var sccOf = new Dictionary<AbstractState, int>();
            for (var i = 0; i < sccs.Count; i++)
                foreach (var s in sccs[i])
                    sccOf[s] = i;

            // Same SCC iff mutually reachable; edges only go to <= SCC index (reverse topological).
            foreach (var u in reachable)
            {
                foreach (var v in reachable)
                {
                    var mutual = canReach[u].Contains(v) && canReach[v].Contains(u);
                    Assert.Equal(mutual, sccOf[u] == sccOf[v]);
                }

                foreach (var nxt in map[u].Values)
                    Assert.True(sccOf[nxt] <= sccOf[u], "Tarjan SCCs must be emitted in reverse topological order.");
            }

            // Reversibility matches brute-force check: initial state reachable from every reachable state.
            var expectedReversible = reachable.All(u => canReach[u].Contains(dfa.InitialState));
            Assert.Equal(expectedReversible, dfa.IsReversible());
        }
    }

    [Fact]
    public void StronglyConnectedComponents_DeepChain_DoesNotStackOverflow()
    {
        const int n = 20_000;
        var step = Ev("step");
        var edges = new (int, AbstractEvent, int)[n - 1];
        for (var i = 0; i < n - 1; i++)
            edges[i] = (i, step, i + 1);

        var chain = new FiniteTransitionSystem<int, AbstractEvent>(
            "DeepChain",
            Enumerable.Range(0, n),
            new[] { 0 },
            new AbstractEvent[] { step },
            edges,
            new[] { n - 1 });

        var sccs = chain.StronglyConnectedComponents(maxStates: n + 10);
        Assert.Equal(n, sccs.Count);
        Assert.Equal(n - 1, sccs[0][0]); // sink first
        Assert.Equal(0, sccs[n - 1][0]); // source last
        Assert.True(chain.IsNonblocking(maxStates: n + 10));
        Assert.False(chain.IsReversible(maxStates: n + 10));
        Assert.Equal(new[] { n - 1 }, chain.Deadlocks(maxStates: n + 10));
    }

    // ---------- StateSpaceLimitExceededException & Multi-Initial Conversion ----------

    [Fact]
    public void StateSpaceLimit_ThrowsWhenExceeded()
    {
        // Unbounded Petri net: t produces a token in p with no inputs.
        var p = new Place("p");
        var t = new PetriTransition("t");
        var net = new PetriNet(new[] { ((Node)t, (Node)p, 1u) }, "Unbounded");
        var sys = net.WithInitialMarking(new UltraDES.PetriNets.Marking(new[] { (p, 0u) }));

        var ex1 = Assert.Throws<StateSpaceLimitExceededException>(() => sys.Reachable(maxStates: 25));
        Assert.Equal(25, ex1.Limit);

        var ex2 = Assert.Throws<StateSpaceLimitExceededException>(() => sys.ReachabilityGraph(maxStates: 25));
        Assert.Equal(25, ex2.Limit);

        Assert.Throws<StateSpaceLimitExceededException>(() => sys.IsDeadlockFree(maxStates: 25));
        Assert.Throws<StateSpaceLimitExceededException>(() => sys.IsNonblocking(maxStates: 25));
        Assert.Throws<StateSpaceLimitExceededException>(() => sys.IsReversible(maxStates: 25));
        Assert.Throws<StateSpaceLimitExceededException>(() => sys.StronglyConnectedComponents(maxStates: 25));
    }

    [Fact]
    public void ToDeterministicFiniteAutomaton_MultiInitialAndNameCollisions()
    {
        var a = Ev("a");
        var b = Ev("b");
        var unused = Ev("unused");

        // Two initial states (0 and 1), both mapped to the same name by a custom namer.
        var fts = new FiniteTransitionSystem<int, AbstractEvent>(
            "MultiInit",
            new[] { 0, 1, 2, 3 },
            new[] { 0, 1 },
            new AbstractEvent[] { a, b, unused },
            new (int, AbstractEvent, int)[]
            {
                (0, a, 2),
                (1, b, 3)
            },
            new[] { 2, 3 });

        var dfa = fts.ToDeterministicFiniteAutomaton(stateNamer: _ => "same");
        Assert.Equal("MultiInit", dfa.Name);
        Assert.Contains(unused, dfa.Events);
        Assert.True(dfa.Accepts(a));
        Assert.True(dfa.Accepts(b));
        Assert.False(dfa.Accepts());
        Assert.False(dfa.Generates(a, b));
    }

    // ---------- PetriNetSystem ----------

    [Fact]
    public void PetriNetSystem_BoundedMutualExclusion_MatchesReachabilityTree()
    {
        // Classic 2-process mutual exclusion net (Murata 1989):
        // pIdle1(1), pCrit1(0), pIdle2(1), pCrit2(0), pMutex(1).
        var pIdle1 = new Place("idle1");
        var pCrit1 = new Place("crit1");
        var pIdle2 = new Place("idle2");
        var pCrit2 = new Place("crit2");
        var pMutex = new Place("mutex");

        var tEnter1 = new PetriTransition("enter1");
        var tExit1 = new PetriTransition("exit1");
        var tEnter2 = new PetriTransition("enter2");
        var tExit2 = new PetriTransition("exit2");

        var net = new PetriNet(
            new (Node, Node)[]
            {
                (pIdle1, tEnter1), (pMutex, tEnter1), (tEnter1, pCrit1),
                (pCrit1, tExit1), (tExit1, pIdle1), (tExit1, pMutex),
                (pIdle2, tEnter2), (pMutex, tEnter2), (tEnter2, pCrit2),
                (pCrit2, tExit2), (tExit2, pIdle2), (tExit2, pMutex)
            },
            "Mutex");

        var m0 = new UltraDES.PetriNets.Marking(new[]
        {
            (pIdle1, 1u), (pCrit1, 0u), (pIdle2, 1u), (pCrit2, 0u), (pMutex, 1u)
        });

        // Prefix-closed system (no final markings => every marking marked)
        var sys = net.WithInitialMarking(m0);
        var reachable = sys.Reachable();
        Assert.Equal(3, reachable.Count); // both idle, p1 in crit, p2 in crit
        Assert.All(reachable, m => Assert.True(sys.IsMarked(m)));
        Assert.All(reachable, m => Assert.True((m[pCrit1] ?? 0) + (m[pCrit2] ?? 0) <= 1));
        Assert.True(sys.IsDeadlockFree());
        Assert.True(sys.IsNonblocking());
        Assert.True(sys.IsReversible());
        Assert.Single(sys.StronglyConnectedComponents());
        Assert.True(sys.Accepts(tEnter1, tExit1, tEnter2));
        Assert.False(sys.Generates(tEnter1, tEnter2));

        // Matches native ReachabilityTree marking set
        var treeEdges = net.ReachabilityTree(m0)!.ToList();
        var treeMarkings = treeEdges.SelectMany(e => new[] { e.o, e.d }).ToHashSet();
        Assert.Equal(treeMarkings, reachable.ToHashSet());

        // Explicit final markings (only m0 is marked)
        var sysFinals = net.WithInitialMarking(m0, new[] { m0 });
        Assert.True(sysFinals.IsMarked(m0));
        Assert.True(sysFinals.Accepts(tEnter1, tExit1));
        Assert.False(sysFinals.Accepts(tEnter1));
        Assert.True(sysFinals.IsNonblocking());
    }

    [Fact]
    public void PetriNet_IsEnabledAndTryFire_HandleDisabledAndUnknownTransitions()
    {
        var p1 = new Place("p1");
        var p2 = new Place("p2");
        var t1 = new PetriTransition("t1");
        var tUnknown = new PetriTransition("unknown");

        var net = new PetriNet(new (Node, Node, uint)[] { (p1, t1, 2u), (t1, p2, 1u) }, "Weighted");
        var mLow = new UltraDES.PetriNets.Marking(new[] { (p1, 1u) });
        var mOk = new UltraDES.PetriNets.Marking(new[] { (p1, 2u) });

        Assert.False(net.IsEnabled(mLow, t1));
        Assert.False(net.TryFire(mLow, t1, out _));

        Assert.False(net.IsEnabled(mOk, tUnknown));
        Assert.False(net.TryFire(mOk, tUnknown, out _));

        Assert.True(net.IsEnabled(mOk, t1));
        Assert.True(net.TryFire(mOk, t1, out var next));
        Assert.Equal(0u, next[p1]);
        Assert.Equal(1u, next[p2]);
    }

    // ---------- EFA Configuration & EfaTransitionSystem ----------

    [Fact]
    public void EfaConfiguration_EqualityHashAndToString()
    {
        var count = new EfaVariable("count", 0, 5, 0);
        var flag = EfaVariable.Boolean("flag", false);
        var efa = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy" }, "idle", new[] { "idle" });

        var c1 = new EfaConfiguration(efa, "busy", new Dictionary<EfaVariable, int> { [count] = 2 });
        var c2 = new EfaConfiguration(efa, "busy", new Dictionary<EfaVariable, int> { [count] = 2 });
        var c3 = new EfaConfiguration(efa, "busy", new Dictionary<EfaVariable, int> { [count] = 3 });
        var c4 = new EfaConfiguration(efa, "idle", new Dictionary<EfaVariable, int> { [count] = 2 });

        Assert.Equal(c1, c2);
        Assert.True(c1 == c2);
        Assert.False(c1 != c2);
        Assert.Equal(c1.GetHashCode(), c2.GetHashCode());
        Assert.NotEqual(c1, c3);
        Assert.NotEqual(c1, c4);
        Assert.Equal("busy{count=2}", c1.ToString());
        Assert.Equal("busy", c1.Location);
        Assert.Equal(2, c1[count]);
        Assert.Equal(2, c1["count"]);
        Assert.Equal("busy", c1.LocationOf(efa));

        var cBool = new EfaConfiguration(efa, "busy", new Dictionary<EfaVariable, int> { [count] = 2, [flag] = 1 });
        Assert.Equal("busy{count=2, flag=true}", cBool.ToString());
        Assert.Equal(1, cBool.ToEfaState()[flag]);
    }

    [Fact]
    public void EfaTransitionSystem_SingleEfaAndComposedSystem_AgreeWithFlatten()
    {
        var start = Ev("start", true);
        var finish = Ev("finish", false);
        var parts = new EfaVariable("parts", 0, 2, initialValue: 0, markedValues: new[] { 0 });

        var machine = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", start, "busy", parts < 2)
            .AddTransition("busy", finish, "idle", parts < 2, parts.Increment());

        var ts = machine.AsTransitionSystem();
        var flat = machine.Flatten();
        var fromTs = ts.ToDeterministicFiniteAutomaton();

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flat, fromTs));
        Assert.Equal(flat.AccessiblePart.Size, ts.Reachable().Count);

        // Composed EfaSystem with shared variable, plant + specification, invariant, and marking condition.
        var s1 = Ev("s1", true);
        var f1 = Ev("f1", false);
        var s2 = Ev("s2", true);
        var f2 = Ev("f2", false);
        var buf = new EfaVariable("buf", 0, 2, initialValue: 0, markedValues: new[] { 0 });

        var m1 = new ExtendedFiniteAutomaton("M1", new[] { "idle", "work" }, "idle", new[] { "idle" })
            .AddTransition("idle", s1, "work")
            .AddTransition("work", f1, "idle", buf < 2, buf.Increment());

        var m2 = new ExtendedFiniteAutomaton("M2", new[] { "idle", "work" }, "idle", new[] { "idle" })
            .AddTransition("idle", s2, "work", buf > 0, buf.Decrement())
            .AddTransition("work", f2, "idle");

        var spec = new ExtendedFiniteAutomaton("Spec", new[] { "ok" }, "ok", new[] { "ok" })
            .AddTransition("ok", s1, "ok", buf < 2);

        var efaSys = new EfaSystem()
            .AddPlant(m1)
            .AddPlant(m2)
            .AddSpecification(spec)
            .AddStateInvariant(EfaRole.Specification, !(m1.At("work") & m2.At("work")));

        var (_, flatSpec) = efaSys.Flatten();
        var sysTs = efaSys.AsTransitionSystem();
        var sysDfa = sysTs.ToDeterministicFiniteAutomaton();

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flatSpec, sysDfa));
        Assert.Equal(flatSpec.AccessiblePart.Size, sysTs.Reachable().Count);
        Assert.True(sysTs.IsNonblocking());
        Assert.True(sysTs.IsReversible());
    }

    [Fact]
    public void EfaTransitionSystem_InitialViolatesInvariant_IsEmpty()
    {
        var a = Ev("a");
        var x = new EfaVariable("x", 0, 2, initialValue: 0);
        var m = new ExtendedFiniteAutomaton("M", new[] { "q0" }, "q0", new[] { "q0" })
            .AddTransition("q0", a, "q0", x < 2, x.Increment());
        var sys = new EfaSystem()
            .AddPlant(m)
            .AddStateInvariant(EfaRole.Specification, x > 0);

        var ts = sys.AsTransitionSystem();
        Assert.Empty(ts.InitialStates);
        Assert.Throws<InvalidOperationException>(() => _ = ts.InitialState);
        Assert.Empty(ts.Reachable());
        Assert.Equal(0, ts.ToDeterministicFiniteAutomaton().Size);
    }

    [Fact]
    public void EfaTransitionSystem_DiscreteClockExample_MatchesFlatten()
    {
        var tick = DiscreteClock.DefaultTick;
        var start = Ev("start", true);
        var done = Ev("done", false);
        var clock = new DiscreteClock("c", 3);
        var m = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", start, "busy", clock.Reset())
            .AddTransition("busy", done, "idle", clock.AtLeast(2));
        clock.AddTickSelfLoops(m, tick, "busy");
        m.AddTransition("idle", tick, "idle");

        var flat = m.Flatten();
        var ts = m.AsTransitionSystem();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flat, ts.ToDeterministicFiniteAutomaton()));
        Assert.True(ts.Accepts(start, tick, tick, done));
        Assert.False(ts.Generates(start, tick, done));
        Assert.False(ts.Generates(start, tick, tick, tick, tick));
    }
}
