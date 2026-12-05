using System.Numerics;
using UltraDES.Cif;
using UltraDES.Symbolic;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Data-based symbolic synthesis of CIF models: hand-written specifications against supervisors built independently with
/// MonolithicSupervisor on hand-built DFAs, the small Table 1 models against the explicit expansion (CifExplicit) and
/// against the controlled-behaviour sizes printed by ESCET v0.9 cifdatasynth, and invariance under the options.
/// </summary>
[Trait("Area", "Cif")]
public class CifSynthesisTests
{
    private static Event Ev(string name, bool controllable) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    private static DFA Machine(string m)
    {
        var i = new State(m + ".i", Marking.Marked);
        var w = new State(m + ".w", Marking.Unmarked);
        return new DFA(new[]
        {
            new Transition(i, Ev(m + ".c_s", true), w),
            new Transition(w, Ev(m + ".u_e", false), i),
        }, i, m);
    }

    private const string Machines = @"
plant def Machine():
  controllable c_s; uncontrollable u_e;
  location i: initial; marked; edge c_s goto w;
  location w: edge u_e goto i;
end
M1: Machine(); M2: Machine();
";

    private static DFA Buffer1()
    {
        var e = new State("e", Marking.Marked);
        var f = new State("f", Marking.Unmarked);
        return new DFA(new[]
        {
            new Transition(e, Ev("M1.u_e", false), f),
            new Transition(f, Ev("M2.c_s", true), e),
        }, e, "B");
    }

    private static void AssertSameAsMonolithic(CifSymbolicSupervisor sym, IEnumerable<DFA> plants, IEnumerable<DFA> specs)
    {
        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var dfa = sym.ToDeterministicFiniteAutomaton();
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(mono, dfa));
        Assert.Equal(new BigInteger(mono.Size), sym.ReachableStates);
        Assert.True(sym.ControlledBehaviorStates >= sym.ReachableStates);
    }

    [Theory]
    [InlineData("disc int[0..1] n = 0; location: initial; marked n = 0; edge M1.u_e do n := n + 1; edge M2.c_s when n > 0 do n := n - 1;")]
    [InlineData("location e: initial; marked; edge M1.u_e goto f; location f: edge M2.c_s goto e;")]
    [InlineData("disc bool full; location: initial; marked not full; edge M1.u_e when not full do full := true; edge M2.c_s when full do full := false;")]
    public void SmallFactory_EqualsMonolithicOnHandBuiltAutomata(string bufferBody)
    {
        var model = CifImporter.FromString(Machines + "requirement B:\n" + bufferBody + "\nend");
        foreach (var excl in new[] { StateExclusionApplication.Efficient, StateExclusionApplication.Naive })
        {
            var sym = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { StateExclusionApplication = excl });
            Assert.False(sym.IsEmpty);
            AssertSameAsMonolithic(sym, new[] { Machine("M1"), Machine("M2") }, new[] { Buffer1() });
        }
    }

    [Fact]
    public void SmallFactory_IntegerOverflowOfAnUncontrollableUpdate_IsAvoided()
    {
        // Without the requirement automaton, the implicit range requirement alone gives the same supervisor: the
        // controller must prevent M1 from starting while the one-place buffer is full.
        var model = CifImporter.FromString(Machines + @"
requirement B:
  disc int[0..1] n = 0;
  location: initial; marked;
  edge M1.u_e do n := n + 1;
  edge M2.c_s when n > 0 do n := n - 1;
end");
        var sym = CifSynthesis.Synthesize(model);
        var vals = new int[model.Variables.Count];
        vals[model.FindVariable("B.n").Index] = 1;
        Assert.False(sym.IsEnabled(vals, model.FindEvent("M1.c_s"))); // M1 idle, buffer full: start disabled
        vals[model.FindVariable("B.n").Index] = 0;
        Assert.True(sym.IsEnabled(vals, model.FindEvent("M1.c_s")));
        Assert.False(sym.IsEnabled(vals, model.FindEvent("M2.c_s")));
    }

    [Fact]
    public void MutualExclusion_StateInvariant_EqualsSpecificationAutomaton()
    {
        var model = CifImporter.FromString(Machines + "requirement invariant not (M1.w and M2.w);");
        var idle = new State("0", Marking.Marked);
        var b1 = new State("1", Marking.Marked);
        var b2 = new State("2", Marking.Marked);
        var mutex = new DFA(new[]
        {
            new Transition(idle, Ev("M1.c_s", true), b1), new Transition(b1, Ev("M1.u_e", false), idle),
            new Transition(idle, Ev("M2.c_s", true), b2), new Transition(b2, Ev("M2.u_e", false), idle),
        }, idle, "mutex");
        foreach (var excl in new[] { StateExclusionApplication.Efficient, StateExclusionApplication.Naive })
        {
            var sym = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { StateExclusionApplication = excl });
            AssertSameAsMonolithic(sym, new[] { Machine("M1"), Machine("M2") }, new[] { mutex });
            // Naive puts the invariant into N; Efficient (Algorithm 6) only restricts the guards, so N keeps the
            // unreachable state (M1.w, M2.w), as in ESCET's "per-edge" mode.
            Assert.Equal(new BigInteger(excl == StateExclusionApplication.Naive ? 3 : 4), sym.ControlledBehaviorStates);
        }
    }

    [Fact]
    public void ControllableStateEventInvariant_OnlyRestrictsTheGuard()
    {
        var model = CifImporter.FromString(Machines + "requirement M2.c_s needs M1.w;");
        var sym = CifSynthesis.Synthesize(model);
        Assert.Equal(new BigInteger(4), sym.ControlledBehaviorStates);
        Assert.Equal(new BigInteger(4), sym.ReachableStates);
        var vals = new int[model.Variables.Count];
        Assert.False(sym.IsEnabled(vals, model.FindEvent("M2.c_s")));
        vals[model.FindAutomaton("M1").LocationVariable.Index] = 1;
        Assert.True(sym.IsEnabled(vals, model.FindEvent("M2.c_s")));
    }

    [Fact]
    public void UncontrollableEventDisabledByARequirement_MakesTheSourceStatesBad()
    {
        // M1.u_e may only happen while M2 works: M1 may never start unless M2 is working; then M2 may not finish while
        // M1 works (uncontrollable, so the states where M2 could finish first... are fine), but M1 in w with M2 in i is bad.
        var model = CifImporter.FromString(Machines + "requirement M1.u_e needs M2.w;");
        var sym = CifSynthesis.Synthesize(model);
        var m1 = model.FindAutomaton("M1").LocationVariable.Index;
        var m2 = model.FindAutomaton("M2").LocationVariable.Index;
        var vals = new int[model.Variables.Count];
        vals[m1] = 1; vals[m2] = 0;
        Assert.False(sym.IsAllowed(vals));
        vals[m2] = 1;
        Assert.False(sym.IsAllowed(vals)); // M2 can finish (uncontrollable) and lead to the bad state
        vals[m1] = 0; vals[m2] = 0;
        Assert.True(sym.IsAllowed(vals));
        Assert.False(sym.IsEnabled(vals, model.FindEvent("M1.c_s")));
        Assert.Equal(new BigInteger(2), sym.ReachableStates);
    }

    [Fact]
    public void MonitoredEvent_IsNeverBlockedByTheRequirementAutomaton()
    {
        var blocking = CifImporter.FromString(Machines + @"
requirement R: location a: initial; marked; edge M1.u_e goto b; location b: marked; edge M2.c_s goto a; end");
        var monitored = CifImporter.FromString(Machines + @"
requirement R: monitor M1.u_e; location a: initial; marked; edge M1.u_e goto b; location b: marked; edge M2.c_s goto a; end");
        var sb = CifSynthesis.Synthesize(blocking);
        var sm = CifSynthesis.Synthesize(monitored);
        Assert.True(sm.ReachableStates > sb.ReachableStates);
        var vals = new int[monitored.Variables.Count];
        vals[monitored.FindAutomaton("R").LocationVariable.Index] = 1;
        vals[monitored.FindAutomaton("M1").LocationVariable.Index] = 0;
        Assert.True(sm.IsEnabled(vals, monitored.FindEvent("M1.c_s")));
        Assert.False(sb.IsEnabled(vals, blocking.FindEvent("M1.c_s")));
    }

    [Fact]
    public void ImpossibleRequirement_GivesAnEmptySupervisor()
    {
        var model = CifImporter.FromString(Machines + "requirement invariant M1.w;");
        var sym = CifSynthesis.Synthesize(model);
        Assert.True(sym.IsEmpty);
        Assert.Equal(BigInteger.Zero, sym.ReachableStates);
    }

    // Small Table 1 models: explicit MonolithicSupervisor on the expanded plant/specification.
    public static IEnumerable<object[]> SmallModels() => new[]
    {
        new object[] { "swarm/swarm_aggregation.cif" },
        new object[] { "swarm/swarm_clustering.cif" },
        new object[] { "swarm/swarm_segregation.cif" },
        new object[] { "swarm/swarm_formation.cif" },
        // multi_agent_formation (explicit plant: 34,633 states, ~45 s in CifExplicit) and agv (millions of states) are left
        // out to keep the suite fast; the explicit check of multi_agent_formation runs in the CifBenchmark "verify" mode, and
        // both are checked against ESCET below.
    };

    [Theory]
    [MemberData(nameof(SmallModels))]
    public void SmallTableOneModel_SymbolicEqualsExplicitMonolithic(string file)
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath(file));
        var sym = CifSynthesis.Synthesize(model);
        var (plant, spec) = CifExplicit.ToPlantAndSpecification(model);
        var mono = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
        if (sym.IsEmpty)
        {
            Assert.Equal(0, mono.Size);
            return;
        }
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(mono, sym.ToDeterministicFiniteAutomaton()), file);
        Assert.Equal(new BigInteger(mono.Size), sym.ReachableStates);
    }

    // "Controlled system: at most N states" printed by ESCET v0.9 cifdatasynth (-m debug, DCSH, model orders).
    public static IEnumerable<object[]> EscetReference() => new[]
    {
        new object[] { "swarm/swarm_aggregation.cif", "16" },
        new object[] { "swarm/swarm_clustering.cif", "64" },
        new object[] { "swarm/swarm_segregation.cif", "224" },
        new object[] { "swarm/swarm_formation.cif", "43380" },
        new object[] { "multi_agent_formation/multi_agent_formation.cif", "150014" },
        new object[] { "agv/agv.cif", "28790" },
    };

    [Theory]
    [MemberData(nameof(EscetReference))]
    public void TableOneModel_ControlledBehaviourSize_MatchesEscet(string file, string expected)
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath(file));
        var sym = CifSynthesis.Synthesize(model);
        Assert.Equal(BigInteger.Parse(expected), sym.ControlledBehaviorStates);
    }

    // A subset of the combinations on two small models (the full sweep is in the Colab benchmark).
    public static IEnumerable<object[]> OptionCombinations() => new[]
    {
        new object[] { "swarm/swarm_segregation.cif", SymbolicVariableOrder.Natural, SymbolicEdgeOrder.ReverseModel, SymbolicReachabilityAlgorithm.Saturation, StateExclusionApplication.Naive },
        new object[] { "swarm/swarm_segregation.cif", SymbolicVariableOrder.Sloan, SymbolicEdgeOrder.Random, SymbolicReachabilityAlgorithm.Legacy, StateExclusionApplication.Efficient },
        new object[] { "swarm/swarm_formation.cif", SymbolicVariableOrder.ReverseWeightedCuthillMcKee, SymbolicEdgeOrder.Sorted, SymbolicReachabilityAlgorithm.Chaining, StateExclusionApplication.Naive },
        new object[] { "swarm/swarm_formation.cif", SymbolicVariableOrder.ReverseNatural, SymbolicEdgeOrder.ReverseSorted, SymbolicReachabilityAlgorithm.Saturation, StateExclusionApplication.Efficient },
        new object[] { "swarm/swarm_formation.cif", SymbolicVariableOrder.ReverseSloan, SymbolicEdgeOrder.Model, SymbolicReachabilityAlgorithm.Legacy, StateExclusionApplication.Naive },
    };

    [Theory]
    [MemberData(nameof(OptionCombinations))]
    public void OrdersAlgorithmsAndExclusionModes_GiveTheSameSupervisor(
        string file, SymbolicVariableOrder vo, SymbolicEdgeOrder eo, SymbolicReachabilityAlgorithm ra, StateExclusionApplication ex)
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath(file));
        var reference = CifSynthesis.Synthesize(model);
        var s = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions
        {
            VariableOrder = vo, EdgeOrder = eo, ReachabilityAlgorithm = ra, StateExclusionApplication = ex, RandomSeed = 7
        });
        Assert.Equal(reference.ControlledBehaviorStates, s.ControlledBehaviorStates);
        Assert.Equal(reference.ReachableStates, s.ReachableStates);
        Assert.Equal(ra, s.Statistics.ReachabilityAlgorithm);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(reference.ToDeterministicFiniteAutomaton(), s.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void Statistics_AreFilled()
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath("agv/agv.cif"));
        var s = CifSynthesis.Synthesize(model);
        var st = s.Statistics;
        Assert.Equal(model.Variables.Count, st.AutomatonOrder.Count);
        Assert.True(st.PeakUsedBddNodes > 0);
        Assert.True(st.BddOperationCount > 0);
        Assert.True(st.SupervisorBddNodes > 0);
        Assert.Equal(s.ReachableStates, st.ReachableStates);
        Assert.NotEqual(SymbolicVariableOrder.Dcsh, st.VariableOrderUsed);
    }

    [Fact]
    public void ComputeReachableStates_DefaultsToTrue_AndIsFilledEagerly()
    {
        Assert.True(new SymbolicSynthesisOptions().ComputeReachableStates);
        var model = CifImporter.FromFile(CifImporterTests.ModelPath("swarm/swarm_formation.cif"));
        var s = CifSynthesis.Synthesize(model);
        Assert.Equal(new BigInteger(138), s.Statistics.ReachableStates);
    }

    [Theory]
    [InlineData("swarm/swarm_segregation.cif", StateExclusionApplication.Efficient)]
    [InlineData("swarm/swarm_formation.cif", StateExclusionApplication.Naive)]
    [InlineData("cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif", StateExclusionApplication.Efficient)]
    [InlineData("cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif", StateExclusionApplication.Naive)]
    public void ComputeReachableStatesFalse_GivesTheSameSupervisor_AndComputesReachabilityOnDemand(string file, StateExclusionApplication ex)
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath(file));
        var eager = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { StateExclusionApplication = ex });
        var lazy = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { StateExclusionApplication = ex, ComputeReachableStates = false });

        Assert.Equal(eager.ControlledBehaviorStates, lazy.ControlledBehaviorStates);
        Assert.Equal(eager.IsEmpty, lazy.IsEmpty);
        Assert.Equal(BigInteger.Zero, lazy.Statistics.ReachableStates);                  // not computed during synthesis
        Assert.True(lazy.Statistics.BddOperationCount < eager.Statistics.BddOperationCount); // no forward reachability in the counters
        Assert.Equal(eager.Statistics.SupervisorBddNodes, lazy.Statistics.SupervisorBddNodes);

        // Pointwise queries that do not need reachability agree (on the all-lower-bounds valuation).
        var init = model.Variables.Select(v => v.Lower).ToArray();
        Assert.Equal(eager.IsAllowed(init), lazy.IsAllowed(init));
        Assert.Equal(eager.EnabledEvents(init).Select(e => e.Name), lazy.EnabledEvents(init).Select(e => e.Name));

        // On demand: the first query computes the reachable set, the result equals the eager one.
        Assert.Equal(eager.IsReachable(init), lazy.IsReachable(init));
        Assert.Equal(eager.ReachableStates, lazy.ReachableStates);
        Assert.Equal(eager.ReachableStates, lazy.ReachableStates);                        // computed once, reused
        if (eager.ReachableStates <= 20_000)
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(eager.ToDeterministicFiniteAutomaton(), lazy.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void ComputeReachableStatesFalse_EmptySupervisor_HasNoReachableStates()
    {
        var model = CifImporter.FromString(Machines + "requirement invariant M1.w;");
        var sym = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { ComputeReachableStates = false });
        Assert.True(sym.IsEmpty);
        Assert.Equal(BigInteger.Zero, sym.ReachableStates);
        Assert.Throws<InvalidOperationException>(() => sym.ToDeterministicFiniteAutomaton());
    }

    // ESCET v0.9 cifdatasynth references (Colab run, -m debug, DCSH, model orders): all-ctrl-beh (default) is our Naive,
    // per-edge is our Efficient. Reachable states are the same under both modes (and under both ComputeReachableStates values).
    // Efficient applies the requirement state invariants per edge combination, as ESCET does (cmt_v1: 11,222 states in N).
    [Theory]
    [InlineData("cat_mouse_tower/cat_mouse_tower_v2_n3_k1.cif", StateExclusionApplication.Naive, 523456L, 303488L)]
    [InlineData("cat_mouse_tower/cat_mouse_tower_v2_n3_k1.cif", StateExclusionApplication.Efficient, 2324480L, 303488L)]
    [InlineData("cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif", StateExclusionApplication.Naive, 9373L, 8612L)]
    [InlineData("cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif", StateExclusionApplication.Efficient, 11222L, 8612L)]
    public void CatAndMouseTower_MatchesEscetControlledBehaviour(string file, StateExclusionApplication ex, long controlled, long reachable)
    {
        var model = CifImporter.FromFile(CifImporterTests.ModelPath(file));
        var s = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { StateExclusionApplication = ex, ComputeReachableStates = false });
        Assert.Equal(new BigInteger(controlled), s.ControlledBehaviorStates);
        Assert.Equal(new BigInteger(reachable), s.ReachableStates);
    }

    [Fact]
    public void NullModel_Throws() => Assert.Throws<ArgumentNullException>(() => CifSynthesis.Synthesize(null!));
}
