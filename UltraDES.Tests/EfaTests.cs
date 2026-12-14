using System.Numerics;
using UltraDES.Cif;
using UltraDES.Efa;
using UltraDES.Symbolic;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Extended finite automata (Sköldstam, Åkesson and Fabian, CDC 2007): flattening and symbolic synthesis against
/// MonolithicSupervisor on hand-built automata, against each other on random EFA systems, and against CifExplicit on CIF
/// models; guard extraction (Miremadi, Åkesson and Lennartson, WODES 2008).
/// </summary>
[Trait("Area", "Efa")]
public class EfaTests
{
    private static Event Ev(string name, bool controllable) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    private static readonly Event S1 = Ev("s1", true), F1 = Ev("f1", false), S2 = Ev("s2", true), F2 = Ev("f2", false);

    private static ExtendedFiniteAutomaton MachineEfa(string name, Event s, Event f, EfaUpdate? onStart = null, EfaUpdate? onFinish = null)
    {
        var m = new ExtendedFiniteAutomaton(name, new[] { "idle", "busy" }, "idle", new[] { "idle" });
        if (onStart != null) m.AddTransition("idle", s, "busy", onStart); else m.AddTransition("idle", s, "busy");
        if (onFinish != null) m.AddTransition("busy", f, "idle", onFinish); else m.AddTransition("busy", f, "idle");
        return m;
    }

    private static DFA MachineDfa(string name, Event s, Event f)
    {
        var idle = new State(name + ".idle", Marking.Marked);
        var busy = new State(name + ".busy");
        return new DFA(new[] { new Transition(idle, s, busy), new Transition(busy, f, idle) }, idle, name);
    }

    private static DFA BufferDfa(int capacity)
    {
        var states = Enumerable.Range(0, capacity + 1).Select(i => new State("B" + i, i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var ts = new List<Transition>();
        for (var i = 0; i < capacity; i++)
        {
            ts.Add(new Transition(states[i], F1, states[i + 1]));
            ts.Add(new Transition(states[i + 1], S2, states[i]));
        }
        return new DFA(ts, states[0], "Buffer");
    }

    private static (EfaSystem System, EfaVariable Count) BufferSystem(int capacity)
    {
        var count = new EfaVariable("count", 0, capacity, 0, new[] { 0 });
        var buffer = new ExtendedFiniteAutomaton("Buffer", new[] { "b" }, "b", new[] { "b" })
            .AddTransition("b", F1, "b", count < capacity, count.Increment())
            .AddTransition("b", S2, "b", count > 0, count.Decrement());
        var system = new EfaSystem()
            .AddPlant(MachineEfa("M1", S1, F1))
            .AddPlant(MachineEfa("M2", S2, F2))
            .AddSpecification(buffer);
        return (system, count);
    }

    private static void AssertSameSupervisor(DFA expected, EfaSystem system)
    {
        var flat = system.FlattenedMonolithicSupervisor();
        var sym = system.SymbolicSupervisor();
        if (expected.Size == 0)
        {
            Assert.Equal(0, flat.Size);
            Assert.True(sym.IsEmpty);
            return;
        }
        Assert.False(sym.IsEmpty);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, flat), "flattening");
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, sym.ToDeterministicFiniteAutomaton()), "symbolic");
        Assert.Equal(new BigInteger(flat.Size), sym.ReachableStates);
    }

    private static void AssertGuardsConsistent(EfaSymbolicSupervisor sup)
    {
        foreach (var e in sup.ControllableEvents)
        {
            var g = sup.GetGuard(e);
            var allowed = g.AllowedStates(100_000);
            var forbidden = g.ForbiddenStates(100_000);
            Assert.Equal(g.AllowedStateCount, new BigInteger(allowed.Count));
            Assert.Equal(g.ForbiddenStateCount, new BigInteger(forbidden.Count));
            foreach (var s in allowed)
            {
                Assert.True(g.Holds(s));
                Assert.True(g.Expression.EvaluateBoolean(s), $"{g} must hold in {s}");
                Assert.True(sup.IsReachable(s));
                Assert.True(sup.IsEnabled(s, e));
            }
            foreach (var s in forbidden)
            {
                Assert.False(g.Holds(s));
                Assert.False(g.Expression.EvaluateBoolean(s), $"{g} must not hold in {s}");
                Assert.True(sup.IsReachable(s));
                Assert.False(sup.IsEnabled(s, e));
            }
        }
    }

    [Fact]
    public void Expression_RendersAndEvaluates()
    {
        var x = new EfaVariable("x", 0, 5, 2);
        var b = EfaVariable.Boolean("b", true);
        var m = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy", "down" }, "idle", new[] { "idle" });
        var e = (x + 1 < 4 & b) | m.At("down");
        Assert.Equal("x + 1 < 4 and b or M = down", e.ToString());
        Assert.Equal("(x + 1) * 2", ((x + 1) * 2).ToString());
        Assert.Equal("x != 3", x.In(0, 1, 2, 4, 5).ToString());
        Assert.Equal("x >= 1 and x <= 3", x.In(1, 2, 3).ToString());
        Assert.Equal("M != busy", m.AtAny("idle", "down").ToString());
        var m4 = new ExtendedFiniteAutomaton("M4", new[] { "idle", "busy", "down", "off" }, "idle", new[] { "idle" });
        Assert.Equal("M4 in {idle, down}", m4.AtAny("idle", "down").ToString());
        var state = new EfaState(new Dictionary<ExtendedFiniteAutomaton, string> { [m] = "busy" },
            new Dictionary<EfaVariable, int> { [x] = 2, [b] = 1 });
        Assert.True(e.EvaluateBoolean(state));
        Assert.Equal(7, (x * 3 + 1).Evaluate(state));
        Assert.Equal(1, EfaExpression.LocationOf(m).Evaluate(state));
        Assert.Throws<ArgumentException>(() => x & b);
        Assert.Throws<ArgumentException>(() => new EfaVariable("y", 0, 3, 4));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void BufferWithCounter_SpecificationVariable_MatchesExplicit(int capacity)
    {
        var expected = DFA.MonolithicSupervisor(
            new[] { MachineDfa("M1", S1, F1), MachineDfa("M2", S2, F2) }, new[] { BufferDfa(capacity) }, true);
        var (system, _) = BufferSystem(capacity);
        AssertSameSupervisor(expected, system);
        AssertGuardsConsistent(system.SymbolicSupervisor());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void BufferWithCounter_SharedPlantVariable_RangeViolationActsAsSpecification(int capacity)
    {
        // The counter is a plant variable updated by two EFAs; leaving its domain is the specification (CIF convention).
        var count = new EfaVariable("count", 0, capacity, 0, new[] { 0 });
        var system = new EfaSystem()
            .AddPlant(MachineEfa("M1", S1, F1, onFinish: count.Increment()))
            .AddPlant(MachineEfa("M2", S2, F2, onStart: count.Decrement()));
        Assert.Equal(EfaRole.Plant, system.RoleOf(count));
        var expected = DFA.MonolithicSupervisor(
            new[] { MachineDfa("M1", S1, F1), MachineDfa("M2", S2, F2) }, new[] { BufferDfa(capacity) }, true);
        AssertSameSupervisor(expected, system);
        var (plant, _) = system.Flatten();
        Assert.Contains(plant.States, s => s.ToString() == "<out_of_range>");
    }

    [Fact]
    public void GuardExtraction_BufferGuardsAreReadableAndExact()
    {
        var (system, count) = BufferSystem(2);
        var sup = system.SymbolicSupervisor();
        var g1 = sup.GetGuard(S1);
        Assert.Equal("count <= 1", g1.Expression.ToString());
        Assert.Equal("s1: [count <= 1]", g1.ToString());
        Assert.False(g1.IsAlwaysTrue);
        Assert.True(g1.ForbiddenStateCount > 0);
        Assert.All(g1.ForbiddenStates(), s => Assert.Equal(2, s[count]));
        Assert.All(g1.AllowedStates(), s => Assert.True(s[count] < 2));
        // The guard of s2 carries the specification guard (count > 0): plant plus guards give the controlled system.
        Assert.Equal("count >= 1", sup.GetGuard(S2).Expression.ToString());
        // Without specifications the supervisor never disables anything.
        var free = new EfaSystem().AddPlant(MachineEfa("M1", S1, F1)).SymbolicSupervisor();
        Assert.True(free.GetGuard(S1).IsAlwaysTrue);
        Assert.Throws<ArgumentException>(() => sup.GetGuard(F1));
        Assert.Equal(2, sup.Guards().Count);
        AssertGuardsConsistent(sup);
    }

    [Fact]
    public void GuardExtraction_UsesLocationsOfOtherAutomata()
    {
        // Two users share a resource; the specification forbids both working at once.
        var a = Ev("a", true); var ra = Ev("ra", false); var b = Ev("b", true); var rb = Ev("rb", false);
        var u1 = MachineEfa("U1", a, ra);
        var u2 = MachineEfa("U2", b, rb);
        var system = new EfaSystem().AddPlant(u1).AddPlant(u2)
            .AddStateInvariant(EfaRole.Specification, !(u1.At("busy") & u2.At("busy")));
        var sup = system.SymbolicSupervisor();
        Assert.Equal("U2 = idle", sup.GetGuard(a).Expression.ToString());
        Assert.Equal("U1 = idle", sup.GetGuard(b).Expression.ToString());
        AssertGuardsConsistent(sup);
        var mutex = new State("free", Marking.Marked); var used = new State("used");
        var spec = new DFA(new[] { new Transition(mutex, a, used), new Transition(used, ra, mutex),
            new Transition(mutex, b, used), new Transition(used, rb, mutex) }, mutex, "Mutex");
        var expected = DFA.MonolithicSupervisor(new[] { MachineDfa("U1", a, ra), MachineDfa("U2", b, rb) }, new[] { spec }, true);
        AssertSameSupervisor(expected, system);
    }

    [Fact]
    public void SynchronizedUpdates_MustAgree()
    {
        var go = Ev("go", true);
        var x = new EfaVariable("x", 0, 3, 0);
        var p1 = new ExtendedFiniteAutomaton("P1", new[] { "l" }, "l", new[] { "l" }).AddTransition("l", go, "l", x < 3, x.Assign(x + 1));
        var p2 = new ExtendedFiniteAutomaton("P2", new[] { "l" }, "l", new[] { "l" }).AddTransition("l", go, "l", x.Assign(EfaExpression.Min(x + 1, 2)));
        var system = new EfaSystem().AddPlant(p1).AddPlant(p2);
        var (plant, _) = system.Flatten();
        // x: 0 -> 1 -> 2 agree; from 2 P1 wants 3 and P2 wants 2, so the joint step is impossible.
        Assert.Equal(3, plant.Size);
        var sym = system.SymbolicSupervisor();
        Assert.Equal(new BigInteger(3), sym.ReachableStates);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(system.FlattenedMonolithicSupervisor(), sym.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void SharedAssignment_RequiresEveryTransitionToAssign()
    {
        var go = Ev("go", true);
        var x = new EfaVariable("x", 0, 3, 0);
        var p1 = new ExtendedFiniteAutomaton("P1", new[] { "l" }, "l", new[] { "l" }).AddTransition("l", go, "l", x.Assign(1));
        var p2 = new ExtendedFiniteAutomaton("P2", new[] { "l", "m" }, "l", new[] { "l" })
            .AddTransition("l", go, "m", x.Assign(1)).AddTransition("m", go, "l");
        Assert.Throws<NotSupportedException>(() => new EfaSystem().AddPlant(p1).AddPlant(p2).Validate());
    }

    [Fact]
    public void Validation_RejectsIllFormedSystems()
    {
        var (system, count) = BufferSystem(2);
        system.Validate();
        Assert.Equal(EfaRole.Specification, system.RoleOf(count));
        // A plant guard may not read a specification variable.
        var cheat = new ExtendedFiniteAutomaton("Cheat", new[] { "l" }, "l", new[] { "l" }).AddTransition("l", Ev("z", true), "l", count > 0);
        Assert.Throws<ArgumentException>(() => BufferSystem(2).System.AddPlant(cheat).Validate());
        // Specification events must belong to a plant.
        var spec = new ExtendedFiniteAutomaton("Spec", new[] { "l" }, "l", new[] { "l" }).AddTransition("l", Ev("ghost", true), "l");
        Assert.Throws<ArgumentException>(() => BufferSystem(2).System.AddSpecification(spec).Validate());
        // Same event name with different controllability.
        var odd = new ExtendedFiniteAutomaton("Odd", new[] { "l" }, "l", new[] { "l" }).AddTransition("l", Ev("s1", false), "l");
        Assert.Throws<ArgumentException>(() => BufferSystem(2).System.AddPlant(odd).Validate());
        var dup = MachineEfa("M1", S1, F1);
        Assert.Throws<ArgumentException>(() => system.AddPlant(system.Plants[0]));
        Assert.Throws<ArgumentException>(() => BufferSystem(2).System.AddPlant(dup).Validate());
    }

    [Fact]
    public void InvariantsAndEventConditions_MatchExplicit()
    {
        // Plant event condition: M2 can only start after M1 has produced something (a plant counter).
        var made = new EfaVariable("made", 0, 2, 0);
        var m1 = MachineEfa("M1", S1, F1, onFinish: made.Assign(EfaExpression.Min(made + 1, 2)));
        var m2 = MachineEfa("M2", S2, F2);
        var system = new EfaSystem().AddPlant(m1).AddPlant(m2)
            .AddEventCondition(EfaRole.Plant, S2, made > 0)
            .AddEventCondition(EfaRole.Specification, S1, m2.At("idle"))
            .AddStateInvariant(EfaRole.Specification, !(m1.At("busy") & made.EqualTo(2)));
        var flat = system.FlattenedMonolithicSupervisor();
        var sym = system.SymbolicSupervisor();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flat, sym.ToDeterministicFiniteAutomaton()));
        Assert.Equal(new BigInteger(flat.Size), sym.ReachableStates);
        AssertGuardsConsistent(sym);
        // s1 is never allowed while M2 works; M1 must not start again once made = 2.
        Assert.False(AutomataTestHelpers.RunWord(flat, S1, F1, S2, S1).defined);
        Assert.True(AutomataTestHelpers.RunWord(flat, S1, F1, S2, F2).defined);
        Assert.True(AutomataTestHelpers.RunWord(flat, S1, F1, S1, F1).defined);
        Assert.False(AutomataTestHelpers.RunWord(flat, S1, F1, S1, F1, S1).defined);
        Assert.False(sym.IsEnabled(sym.InitialState, S2));
    }

    [Fact]
    public void UncontrollableRangeViolation_PropagatesBadStates()
    {
        // An uncontrollable overflow can only be avoided by disabling the controllable event before it.
        var x = new EfaVariable("x", 0, 1, 0);
        var put = Ev("put", true); var spill = Ev("spill", false);
        var p = new ExtendedFiniteAutomaton("P", new[] { "a", "b" }, "a", new[] { "a" })
            .AddTransition("a", put, "b", x.Increment())
            .AddTransition("b", spill, "a", x.Increment());
        var system = new EfaSystem().AddPlant(p);
        var sup = system.SymbolicSupervisor();
        Assert.True(sup.IsEmpty == (system.FlattenedMonolithicSupervisor().Size == 0));
        // put leads to x = 1 where the uncontrollable spill overflows, so put is disabled forever.
        Assert.False(sup.IsEmpty);
        Assert.Equal(BigInteger.One, sup.ReachableStates);
        Assert.True(sup.GetGuard(put).IsAlwaysFalse);
    }

    [Fact]
    public void ClockHelper_ModelsDiscreteTime()
    {
        var tick = DiscreteClock.DefaultTick;
        var start = Ev("start", true); var done = Ev("done", false);
        var clock = new DiscreteClock("c", 3);
        var m = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", start, "busy", clock.Reset())
            .AddTransition("busy", done, "idle", clock.AtLeast(2));
        clock.AddTickSelfLoops(m, tick, "busy");
        m.AddTransition("idle", tick, "idle");
        var dfa = m.Flatten();
        Assert.True(AutomataTestHelpers.RunWord(dfa, start, tick, tick, done).marked);
        Assert.False(AutomataTestHelpers.RunWord(dfa, start, tick, done).defined);
        Assert.False(AutomataTestHelpers.RunWord(dfa, start, tick, tick, tick, tick).defined); // the deadline blocks tick
    }

    // ---------- Random EFA systems: flattening against symbolic synthesis ----------

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 80).Select(i => new object[] { 1000 + i });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomSystems_FlatteningEqualsSymbolic(int seed)
    {
        var system = RandomSystem(new Random(seed));
        var flat = system.FlattenedMonolithicSupervisor();
        var sym = system.SymbolicSupervisor();
        if (flat.Size == 0)
        {
            Assert.True(sym.IsEmpty, $"seed {seed}: flattening is empty but symbolic is not");
            return;
        }
        Assert.False(sym.IsEmpty, $"seed {seed}: symbolic is empty but flattening is not");
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flat, sym.ToDeterministicFiniteAutomaton()), $"seed {seed}");
        Assert.Equal(new BigInteger(flat.Size), sym.ReachableStates);
        AssertGuardsConsistent(sym);
    }

    [Fact]
    public void RandomSystems_CoverInterestingOutcomes()
    {
        int empty = 0, restricted = 0, unrestricted = 0;
        foreach (var o in Seeds())
        {
            var system = RandomSystem(new Random((int)o[0]));
            var sup = system.SymbolicSupervisor();
            if (sup.IsEmpty) { empty++; continue; }
            if (sup.Guards().Values.Any(g => g.ForbiddenStateCount > 0)) restricted++; else unrestricted++;
        }
        Assert.True(empty > 0 && restricted > 0 && unrestricted > 0, $"empty {empty}, restricted {restricted}, unrestricted {unrestricted}");
    }

    private static EfaSystem RandomSystem(Random rng)
    {
        var events = Enumerable.Range(0, 6).Select(i => Ev("e" + i, rng.Next(3) != 0)).ToArray();
        var plantVars = Enumerable.Range(0, rng.Next(1, 3)).Select(i =>
        {
            var hi = rng.Next(1, 4);
            return new EfaVariable("x" + i, 0, hi, rng.Next(hi + 1), rng.Next(2) == 0 ? null : new[] { rng.Next(hi + 1) });
        }).ToArray();
        var specVar = new EfaVariable("y", 0, 2, 0, rng.Next(2) == 0 ? null : new[] { 0, 1 });
        var assigner = new Dictionary<(AbstractEvent, EfaVariable), string>();

        EfaExpression RandomGuard(EfaVariable[] vars)
        {
            if (rng.Next(2) == 0) return EfaExpression.True;
            var v = vars[rng.Next(vars.Length)];
            var c = rng.Next(v.Lower, v.Upper + 1);
            return rng.Next(3) switch { 0 => v < c + 1, 1 => v > c - 1, _ => v.NotEqualTo(c) };
        }

        EfaUpdate? RandomUpdate(string owner, AbstractEvent e, EfaVariable[] vars)
        {
            if (rng.Next(5) >= 2) return null;
            var v = vars[rng.Next(vars.Length)];
            if (assigner.TryGetValue((e, v), out var who) && who != owner) return null;
            assigner[(e, v)] = owner;
            return rng.Next(3) switch { 0 => v.Increment(), 1 => v.Decrement(), _ => v.Assign(rng.Next(v.Lower, v.Upper + 1)) };
        }

        ExtendedFiniteAutomaton RandomEfa(string name, EfaVariable[] readable, EfaVariable[] writable, AbstractEvent[] pool)
        {
            var n = rng.Next(1, 4);
            var locs = Enumerable.Range(0, n).Select(i => "q" + i).ToArray();
            var marked = locs.Where((_, i) => i == 0 ? rng.Next(4) != 0 : rng.Next(2) == 0).ToArray();
            var efa = new ExtendedFiniteAutomaton(name, locs, "q0", marked);
            var alphabet = pool.Where(_ => rng.Next(2) == 0).ToArray();
            if (alphabet.Length == 0) alphabet = new[] { pool[rng.Next(pool.Length)] };
            foreach (var l in locs)
                foreach (var e in alphabet)
                {
                    if (rng.Next(10) >= 6) continue;
                    var u = RandomUpdate(name, e, writable);
                    var guard = RandomGuard(readable);
                    if (u != null) efa.AddTransition(l, e, locs[rng.Next(n)], guard, u);
                    else efa.AddTransition(l, e, locs[rng.Next(n)], guard);
                }
            efa.AddEvents(alphabet);
            return efa;
        }

        var system = new EfaSystem();
        var plantCount = rng.Next(2, 4);
        for (var p = 0; p < plantCount; p++)
            system.AddPlant(RandomEfa("P" + p, plantVars, plantVars, events));
        var plantEvents = system.Plants.SelectMany(p => p.Alphabet).Distinct().ToArray();
        system.AddSpecification(RandomEfa("S", plantVars.Append(specVar).ToArray(), new[] { specVar }, plantEvents));
        if (rng.Next(2) == 0)
        {
            var v = plantVars[rng.Next(plantVars.Length)];
            system.AddStateInvariant(EfaRole.Specification, v.NotEqualTo(rng.Next(v.Lower, v.Upper + 1)));
        }
        foreach (var v in plantVars) system.AddVariable(v);
        return system;
    }

    // ---------- CIF models (with discrete variables) through the EFA API ----------

    private const string Machines = @"
plant def Machine():
  controllable c_s; uncontrollable u_e;
  location i: initial; marked; edge c_s goto w;
  location w: edge u_e goto i;
end
M1: Machine(); M2: Machine();
";

    [Theory]
    [InlineData("requirement B: disc int[0..1] n = 0; location: initial; marked n = 0; edge M1.u_e do n := n + 1; edge M2.c_s when n > 0 do n := n - 1; end")]
    [InlineData("requirement B: disc int[0..3] n = 0; location: initial; marked n = 0; edge M1.u_e do n := n + 1; edge M2.c_s when n > 0 do n := n - 1; end")]
    [InlineData("requirement B: disc bool full; location: initial; marked not full; edge M1.u_e when not full do full := true; edge M2.c_s when full do full := false; end")]
    [InlineData("plant P: disc int[0..2] k = 0; location: initial; marked; edge M1.u_e do k := min(k + 1, 2); edge M2.c_s when k > 0 do k := k - 1; end requirement invariant P.k < 2 or M2.w;")]
    [InlineData("requirement invariant M1.c_s needs M2.i; requirement invariant not (M1.w and M2.w);")]
    public void CifModelsWithVariables_FlatteningSymbolicAndCifExplicitAgree(string text)
    {
        var model = CifImporter.FromString(Machines + text);
        var (plant, spec) = CifExplicit.ToPlantAndSpecification(model);
        var expected = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
        var system = EfaSystem.FromCifModel(model);
        AssertSameSupervisor(expected, system);
        Assert.Equal(CifSynthesis.Synthesize(model).ReachableStates, system.SymbolicSupervisor().ReachableStates);
        AssertGuardsConsistent(system.SymbolicSupervisor());
    }

    public static IEnumerable<object[]> BenchmarkModels() => new[]
    {
        new object[] { "swarm/swarm_aggregation.cif" },
        new object[] { "swarm/swarm_clustering.cif" },
        new object[] { "cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif" },
        new object[] { "festo/station6.cif" },
    };

    [Theory]
    [MemberData(nameof(BenchmarkModels))]
    public void CifBenchmarkModels_FlatteningEqualsSymbolicAndCifExplicit(string file)
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath(file));
        var system = EfaSystem.FromCifModel(model);
        var (plant, spec) = CifExplicit.ToPlantAndSpecification(model);
        var expected = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
        AssertSameSupervisor(expected, system);
        Assert.Equal(CifSynthesis.Synthesize(model).ReachableStates, system.SymbolicSupervisor().ReachableStates);
    }

    [Fact]
    public void ToCifModel_RoundTripsThroughCifSynthesis()
    {
        var (system, _) = BufferSystem(3);
        var model = system.ToCifModel();
        Assert.Equal(3, model.Automata.Count);
        Assert.Equal(4, model.Variables.Count);
        var cif = CifSynthesis.Synthesize(model);
        Assert.Equal(system.SymbolicSupervisor().ReachableStates, cif.ReachableStates);
        Assert.Equal(new BigInteger(2 * 2 * 1 * 4), system.StateSpaceSize);
    }
}
