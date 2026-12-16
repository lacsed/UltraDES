using System.Globalization;
using System.Numerics;
using UltraDES.Cif;
using UltraDES.Efa;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Round-trip tests for <see cref="EfaSystem.ToCifModel"/> and <see cref="EfaSystem.FromCifModel"/>
/// with integer/boolean variables, non-trivial initial values, marked values, unassigned and shared variables,
/// plant/specification roles, and component-level <c>initial</c> predicates.
/// </summary>
[Trait("Area", "Efa")]
public class EfaCifRoundTripTests
{
    private static Event Ev(string name, bool controllable) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    private static ExtendedFiniteAutomaton MachineEfa(
        string name,
        Event start,
        Event finish,
        EfaUpdate? onStart = null,
        EfaUpdate? onFinish = null)
    {
        var m = new ExtendedFiniteAutomaton(name, new[] { "idle", "busy" }, "idle", new[] { "idle" });
        if (onStart != null) m.AddTransition("idle", start, "busy", onStart);
        else m.AddTransition("idle", start, "busy");
        if (onFinish != null) m.AddTransition("busy", finish, "idle", onFinish);
        else m.AddTransition("busy", finish, "idle");
        return m;
    }

    private static void AssertEquivalentRoundTrip(EfaSystem original, EfaSystem roundTripped, bool checkCifExplicit = true)
    {
        Assert.Equal(original.Plants.Count, roundTripped.Plants.Count);
        Assert.Equal(original.Specifications.Count, roundTripped.Specifications.Count);
        Assert.Equal(original.Variables.Count, roundTripped.Variables.Count);
        Assert.Equal(original.StateSpaceSize, roundTripped.StateSpaceSize);

        var origVars = original.Variables.ToDictionary(v => v.Name, StringComparer.Ordinal);
        var rtVars = roundTripped.Variables.ToDictionary(v => v.Name, StringComparer.Ordinal);
        Assert.Equal(origVars.Keys.OrderBy(x => x, StringComparer.Ordinal), rtVars.Keys.OrderBy(x => x, StringComparer.Ordinal));

        foreach (var (name, ov) in origVars)
        {
            var rv = rtVars[name];
            Assert.Equal(ov.IsBoolean, rv.IsBoolean);
            Assert.Equal(ov.Lower, rv.Lower);
            Assert.Equal(ov.Upper, rv.Upper);
            Assert.Equal(ov.InitialValue, rv.InitialValue);
            Assert.Equal(ov.MarkedValues, rv.MarkedValues);
            Assert.Equal(original.RoleOf(ov), roundTripped.RoleOf(rv));
        }

        var origAuts = original.Automata.ToDictionary(a => a.Name, StringComparer.Ordinal);
        var rtAuts = roundTripped.Automata.ToDictionary(a => a.Name, StringComparer.Ordinal);
        Assert.Equal(origAuts.Keys.OrderBy(x => x, StringComparer.Ordinal), rtAuts.Keys.OrderBy(x => x, StringComparer.Ordinal));

        foreach (var (name, oa) in origAuts)
        {
            var ra = rtAuts[name];
            Assert.Equal(oa.InitialLocation, ra.InitialLocation);
            Assert.Equal(oa.Locations, ra.Locations);
            Assert.Equal(oa.MarkedLocations.OrderBy(x => x, StringComparer.Ordinal), ra.MarkedLocations.OrderBy(x => x, StringComparer.Ordinal));
        }

        var flatOrig = original.FlattenedMonolithicSupervisor();
        var flatRt = roundTripped.FlattenedMonolithicSupervisor();
        var symOrig = original.SymbolicSupervisor();
        var symRt = roundTripped.SymbolicSupervisor();
        var cifModel = original.ToCifModel();
        var cifSym = CifSynthesis.Synthesize(cifModel);

        Assert.Equal(symOrig.IsEmpty, symRt.IsEmpty);
        Assert.Equal(symOrig.IsEmpty, cifSym.IsEmpty);
        Assert.Equal(symOrig.ReachableStates, symRt.ReachableStates);
        Assert.Equal(symOrig.ReachableStates, cifSym.ReachableStates);
        Assert.Equal(symOrig.ControlledBehaviorStates, symRt.ControlledBehaviorStates);

        if (flatOrig.Size == 0)
        {
            Assert.Equal(0, flatRt.Size);
            Assert.True(symOrig.IsEmpty);
            return;
        }

        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flatOrig, flatRt), "Flattened supervisors differ.");
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flatOrig, symRt.ToDeterministicFiniteAutomaton()), "Symbolic supervisor differs from flattened.");
        Assert.Equal(new BigInteger(flatOrig.Size), symRt.ReachableStates);

        if (checkCifExplicit)
        {
            var (cifPlant, cifSpec) = CifExplicit.ToPlantAndSpecification(cifModel);
            var cifExplicitSup = DFA.MonolithicSupervisor(new[] { cifPlant }, new[] { cifSpec }, true);
            Assert.True(AutomataTestHelpers.AreLanguageEquivalent(flatOrig, cifExplicitSup), "CifExplicit supervisor differs.");
        }

        // Verify guard equivalence on all reachable care-set states.
        EfaState MapState(EfaState s) => new(
            s.Automata.ToDictionary(a => rtAuts[a.Name], a => s.Location(a)),
            s.Variables.ToDictionary(v => rtVars[v.Name], v => s[v]));

        foreach (var ev in symOrig.ControllableEvents)
        {
            var gOrig = symOrig.GetGuard(ev);
            var rtEv = symRt.ControllableEvents.Single(e => e.ToString() == ev.ToString());
            var gRt = symRt.GetGuard(rtEv);
            Assert.Equal(gOrig.AllowedStateCount, gRt.AllowedStateCount);
            Assert.Equal(gOrig.ForbiddenStateCount, gRt.ForbiddenStateCount);

            if (gOrig.AllowedStateCount + gOrig.ForbiddenStateCount <= 10_000)
            {
                foreach (var st in gOrig.AllowedStates(10_000))
                {
                    var mapped = MapState(st);
                    Assert.True(gRt.Holds(mapped));
                    Assert.True(gRt.Expression.EvaluateBoolean(mapped));
                }
                foreach (var st in gOrig.ForbiddenStates(10_000))
                {
                    var mapped = MapState(st);
                    Assert.False(gRt.Holds(mapped));
                    Assert.False(gRt.Expression.EvaluateBoolean(mapped));
                }
            }
        }
    }

    [Fact]
    public void RoundTrip_IntAndBoolVariables_WithNonTrivialInitialValues_Succeeds()
    {
        var inc = Ev("inc", true);
        var dec = Ev("dec", false);
        var toggle = Ev("toggle", true);

        // Neither count nor flag starts at its domain lower bound.
        var count = new EfaVariable("count", -2, 3, initialValue: 1);
        var flag = EfaVariable.Boolean("flag", initialValue: true);

        var p = new ExtendedFiniteAutomaton("P", new[] { "run", "hold" }, "hold", new[] { "run", "hold" })
            .AddTransition("hold", inc, "run", count < 2, count.Increment())
            .AddTransition("run", dec, "hold", count > -1, count.Decrement())
            .AddTransition("hold", toggle, "hold", flag.Assign(!flag));

        var spec = new ExtendedFiniteAutomaton("Spec", new[] { "ok" }, "ok", new[] { "ok" })
            .AddTransition("ok", toggle, "ok", count.NotEqualTo(0));

        var system = new EfaSystem().AddPlant(p).AddSpecification(spec);
        var cif = system.ToCifModel();

        // Single-owner discrete variables fold into their owning automaton's InitialPredicate.
        Assert.Empty(cif.AdditionalInitialPredicates);

        var roundTripped = EfaSystem.FromCifModel(cif);
        AssertEquivalentRoundTrip(system, roundTripped);
    }

    [Fact]
    public void RoundTrip_VariablesWithMarkedValues_AndGeneralMarkingCondition_PreservesMarkedValues()
    {
        var s1 = Ev("s1", true);
        var f1 = Ev("f1", false);
        var s2 = Ev("s2", true);
        var f2 = Ev("f2", false);
        var flip = Ev("flip", true);

        var level = new EfaVariable("level", 0, 4, initialValue: 2, markedValues: new[] { 1, 3 });
        var ready = EfaVariable.Boolean("ready", initialValue: false, markedValues: new[] { true });

        var m1 = MachineEfa("M1", s1, f1);
        var m2 = MachineEfa("M2", s2, f2);
        var spec = new ExtendedFiniteAutomaton("Buf", new[] { "b" }, "b", new[] { "b" })
            .AddTransition("b", f1, "b", level < 4, level.Increment())
            .AddTransition("b", s2, "b", level > 0, level.Decrement())
            .AddTransition("b", flip, "b", ready.Assign(!ready));
        m2.AddEvents(flip);
        m2.AddTransition("idle", flip, "idle");

        var system = new EfaSystem()
            .AddPlant(m1)
            .AddPlant(m2)
            .AddSpecification(spec)
            // Also keep a multi-variable marking condition that cannot collapse to a single variable's MarkedValues.
            .AddMarkingCondition(!(m1.At("busy") & level.EqualTo(3)));

        var roundTripped = EfaSystem.FromCifModel(system.ToCifModel());
        AssertEquivalentRoundTrip(system, roundTripped);

        var rtLevel = roundTripped.Variables.Single(v => v.Name == "level");
        var rtReady = roundTripped.Variables.Single(v => v.Name == "ready");
        Assert.Equal(new[] { 1, 3 }, rtLevel.MarkedValues);
        Assert.Equal(new[] { 1 }, rtReady.MarkedValues);
        Assert.Single(roundTripped.MarkingConditions);
    }

    [Fact]
    public void RoundTrip_SingleOwnerUnassignedAndSharedVariables_PreservesRolesAndSupervisors()
    {
        var a = Ev("a", true);
        var b = Ev("b", false);
        var c = Ev("c", true);
        var d = Ev("d", false);

        var plantOwned = new EfaVariable("plantOwned", 0, 2, initialValue: 1, markedValues: new[] { 1 });
        var specOwned = new EfaVariable("specOwned", 0, 2, initialValue: 2, markedValues: new[] { 2 });
        var unassignedPlantRead = new EfaVariable("unassignedPlant", 0, 3, initialValue: 2);
        var unassignedSpecOnly = new EfaVariable("unassignedSpec", 0, 3, initialValue: 3);
        var unusedVar = new EfaVariable("unusedVar", -1, 1, initialValue: 0);
        var sharedPlant = new EfaVariable("sharedPlant", 0, 3, initialValue: 1, markedValues: new[] { 1 });

        var p1 = new ExtendedFiniteAutomaton("P1", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", a, "busy", unassignedPlantRead >= 2, plantOwned.Assign(2), sharedPlant.Increment())
            .AddTransition("busy", b, "idle", sharedPlant.Decrement());

        var p2 = new ExtendedFiniteAutomaton("P2", new[] { "idle", "busy" }, "idle", new[] { "idle" })
            .AddTransition("idle", c, "busy", sharedPlant > 0, sharedPlant.Decrement())
            .AddTransition("busy", d, "idle", sharedPlant.Increment());

        var r1 = new ExtendedFiniteAutomaton("R1", new[] { "r0", "r1" }, "r0", new[] { "r0" })
            .AddTransition("r0", a, "r1", unassignedSpecOnly.EqualTo(3), specOwned.Assign(1))
            .AddTransition("r1", d, "r0", specOwned.Assign(2));

        var system = new EfaSystem()
            .AddPlant(p1)
            .AddPlant(p2)
            .AddSpecification(r1)
            .AddVariable(unassignedPlantRead)
            .AddVariable(unassignedSpecOnly)
            .AddVariable(unusedVar)
            .AddStateInvariant(EfaRole.Specification, !(p1.At("busy") & p2.At("busy")))
            .AddEventCondition(EfaRole.Plant, c, plantOwned >= 1);

        Assert.Equal(EfaRole.Plant, system.RoleOf(plantOwned));
        Assert.Equal(EfaRole.Specification, system.RoleOf(specOwned));
        Assert.Equal(EfaRole.Plant, system.RoleOf(unassignedPlantRead));
        Assert.Equal(EfaRole.Specification, system.RoleOf(unassignedSpecOnly));
        Assert.Equal(EfaRole.Specification, system.RoleOf(unusedVar));
        Assert.Equal(EfaRole.Plant, system.RoleOf(sharedPlant));

        var cif = system.ToCifModel();
        // Single-owner variables (plantOwned, specOwned) are folded into automaton InitialPredicates;
        // unassigned and shared variables appear in AdditionalInitialPredicates.
        Assert.Equal(4, cif.AdditionalInitialPredicates.Count);

        var roundTripped = EfaSystem.FromCifModel(cif);
        AssertEquivalentRoundTrip(system, roundTripped, checkCifExplicit: false);

        // Second round-trip remains identical.
        var doubleRoundTripped = EfaSystem.FromCifModel(roundTripped.ToCifModel());
        AssertEquivalentRoundTrip(system, doubleRoundTripped, checkCifExplicit: false);
    }

    [Fact]
    public void RoundTrip_SharedSpecificationVariable_PreservesRoleAndSupervisors()
    {
        var s1 = Ev("s1", true);
        var f1 = Ev("f1", false);
        var s2 = Ev("s2", true);
        var f2 = Ev("f2", false);

        var sharedSpec = new EfaVariable("sharedSpec", 0, 2, initialValue: 1, markedValues: new[] { 1 });

        var m1 = MachineEfa("M1", s1, f1);
        var m2 = MachineEfa("M2", s2, f2);

        var r1 = new ExtendedFiniteAutomaton("R1", new[] { "q" }, "q", new[] { "q" })
            .AddTransition("q", f1, "q", sharedSpec < 2, sharedSpec.Increment());
        var r2 = new ExtendedFiniteAutomaton("R2", new[] { "q" }, "q", new[] { "q" })
            .AddTransition("q", s2, "q", sharedSpec > 0, sharedSpec.Decrement());

        var system = new EfaSystem()
            .AddPlant(m1)
            .AddPlant(m2)
            .AddSpecification(r1)
            .AddSpecification(r2);

        Assert.Equal(EfaRole.Specification, system.RoleOf(sharedSpec));

        var roundTripped = EfaSystem.FromCifModel(system.ToCifModel());
        AssertEquivalentRoundTrip(system, roundTripped, checkCifExplicit: false);
    }

    [Fact]
    public void FromCifModel_AcceptsSupportedComponentInitialPredicates_AndMatchesCifExplicit()
    {
        const string cifText = @"
plant P:
  controllable c_inc, c_flip;
  uncontrollable u_dec;
  disc int[-1..3] x in any;
  disc bool b in any;
  disc bool flag in any;
  location l0: initial; marked;
    edge c_inc when x < 3 do x := x + 1 goto l1;
    edge c_flip do b := not b;
  location l1: initial; marked;
    edge u_dec when x > -1 do x := x - 1 goto l0;
end

plant Q:
  controllable c_q;
  disc bool qflag in any;
  location q0: marked;
  location q1: initial; marked;
    edge c_q when P.b do qflag := not qflag goto q0;
end

requirement invariant P.x >= 0;

initial P.x = 2;
initial true;
initial P.b and (not P.flag and P.l1);
initial false = Q.qflag;
";
        var model = CifImporter.FromString(cifText);
        Assert.Equal(4, model.AdditionalInitialPredicates.Count);

        var efa = EfaSystem.FromCifModel(model);
        var (cifPlant, cifSpec) = CifExplicit.ToPlantAndSpecification(model);
        var expected = DFA.MonolithicSupervisor(new[] { cifPlant }, new[] { cifSpec }, true);

        var flat = efa.FlattenedMonolithicSupervisor();
        var sym = efa.SymbolicSupervisor();
        var cifSym = CifSynthesis.Synthesize(model);

        Assert.Equal(expected.Size, flat.Size);
        Assert.Equal(new BigInteger(expected.Size), sym.ReachableStates);
        Assert.Equal(cifSym.ReachableStates, sym.ReachableStates);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, flat));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, sym.ToDeterministicFiniteAutomaton()));

        var px = efa.Variables.Single(v => v.Name == "P.x");
        var pb = efa.Variables.Single(v => v.Name == "P.b");
        var pflag = efa.Variables.Single(v => v.Name == "P.flag");
        var qflag = efa.Variables.Single(v => v.Name == "Q.qflag");
        Assert.Equal(2, px.InitialValue);
        Assert.Equal(1, pb.InitialValue);
        Assert.Equal(0, pflag.InitialValue);
        Assert.Equal(0, qflag.InitialValue);
        Assert.Equal("l1", efa.Plants.Single(a => a.Name == "P").InitialLocation);
    }

    [Fact]
    public void FromCifModel_AcceptsReversedConstantEquality_AndNegativeIntInitial()
    {
        const string cifText = @"
plant P:
  controllable c_go;
  disc int[-3..3] x in any;
  disc bool b in any;
  location l0: initial; marked;
    edge c_go when x < 0 do x := x + 1, b := true;
end
initial -2 = P.x and P.b = true;
";
        var model = CifImporter.FromString(cifText);
        var efa = EfaSystem.FromCifModel(model);

        var px = efa.Variables.Single(v => v.Name == "P.x");
        var pb = efa.Variables.Single(v => v.Name == "P.b");
        Assert.Equal(-2, px.InitialValue);
        Assert.Equal(1, pb.InitialValue);

        var (cifPlant, cifSpec) = CifExplicit.ToPlantAndSpecification(model);
        var expected = DFA.MonolithicSupervisor(new[] { cifPlant }, new[] { cifSpec }, true);
        Assert.Equal(new BigInteger(expected.Size), efa.SymbolicSupervisor().ReachableStates);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, efa.FlattenedMonolithicSupervisor()));
    }

    [Theory]
    [InlineData("initial P.x = 1 or P.y = 2;", "P.x = 1 or P.y = 2")]
    [InlineData("initial P.x > 0;", "P.x > 0")]
    [InlineData("initial P.x != 0;", "P.x != 0")]
    [InlineData("initial P.x = P.y;", "P.x = P.y")]
    [InlineData("initial P.x + 1 = 2;", "P.x + 1 = 2")]
    [InlineData("initial not P.l0;", "not (P = 0)")]
    public void FromCifModel_RejectsUnsupportedAdditionalInitialPredicates_WithDescriptiveMessage(
        string initialClause,
        string expectedPredicateFragment)
    {
        var cifText = @"
plant P:
  controllable c_a;
  disc int[0..3] x = 0;
  disc int[0..3] y = 0;
  location l0: initial; marked; edge c_a;
end
" + initialClause;
        var model = CifImporter.FromString(cifText);
        var ex = Assert.Throws<NotSupportedException>(() => EfaSystem.FromCifModel(model));
        Assert.Contains(expectedPredicateFragment, ex.Message, StringComparison.Ordinal);
        Assert.Contains("conjunctions", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("disc int[0..3] x in any; location l0: initial; marked; end initial P.x = 1 and P.x = 2;", "P.x")]
    [InlineData("disc int[0..3] x = 0; location l0: initial; marked; end initial P.x = 1;", "additional initial predicates")]
    [InlineData("disc int[0..3] x = 0; location l0: initial; marked; location l1: end initial P.l1;", "additional initial predicates")]
    [InlineData("disc int[0..3] x in any; location l0: initial; marked; end initial P.x = 5;", "outside domain")]
    [InlineData("disc int[0..3] x in any; location l0: initial; marked; end initial false;", "unsatisfiable")]
    [InlineData("disc int[0..3] x in any; location l0: initial; marked; end", "more than one initial state")]
    public void FromCifModel_RejectsConflictingOutOfDomainOrAmbiguousInitialPredicates(
        string body,
        string expectedMessageFragment)
    {
        var cifText = $"plant P:\n  {body}\n";
        var model = CifImporter.FromString(cifText);
        var ex = Assert.Throws<NotSupportedException>(() => EfaSystem.FromCifModel(model));
        Assert.Contains(expectedMessageFragment, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FromCifModel_SingletonVariableInAnyWithoutInitialPredicate_Succeeds()
    {
        const string cifText = @"
plant P:
  controllable c_a;
  disc int[3..3] singleton in any;
  location l0: initial; marked; edge c_a when singleton = 3;
end";
        var model = CifImporter.FromString(cifText);
        var efa = EfaSystem.FromCifModel(model);
        var rtVar = Assert.Single(efa.Variables);
        Assert.Equal("P.singleton", rtVar.Name);
        Assert.Equal(3, rtVar.InitialValue);
    }

    public static IEnumerable<object[]> RandomRoundTripSeeds() =>
        Enumerable.Range(0, 20).Select(i => new object[] { 2000 + i });

    [Theory]
    [MemberData(nameof(RandomRoundTripSeeds))]
    public void RoundTrip_RandomEfaSystems_PreserveSupervisors(int seed)
    {
        var rng = new Random(seed);
        var events = Enumerable.Range(0, 5).Select(i => Ev("e" + i, rng.Next(3) != 0)).ToArray();
        var plantVars = Enumerable.Range(0, 2).Select(i =>
        {
            var hi = rng.Next(1, 4);
            return new EfaVariable(
                "x" + i,
                0,
                hi,
                rng.Next(hi + 1),
                rng.Next(2) == 0 ? null : new[] { rng.Next(hi + 1) });
        }).ToArray();
        var boolVar = EfaVariable.Boolean("flag", rng.Next(2) == 0, rng.Next(2) == 0 ? null : new[] { true });
        var specVar = new EfaVariable("y", 0, 2, rng.Next(3), rng.Next(2) == 0 ? null : new[] { 0, 2 });
        var assigner = new Dictionary<(AbstractEvent, EfaVariable), string>();

        EfaExpression RandomGuard(EfaVariable[] vars)
        {
            if (rng.Next(2) == 0) return EfaExpression.True;
            var v = vars[rng.Next(vars.Length)];
            if (v.IsBoolean) return rng.Next(2) == 0 ? v : !v;
            var c = rng.Next(v.Lower, v.Upper + 1);
            return rng.Next(3) switch { 0 => v < c + 1, 1 => v > c - 1, _ => v.NotEqualTo(c) };
        }

        EfaUpdate? RandomUpdate(string owner, AbstractEvent e, EfaVariable[] vars)
        {
            if (rng.Next(5) >= 2) return null;
            var v = vars[rng.Next(vars.Length)];
            if (assigner.TryGetValue((e, v), out var who) && who != owner) return null;
            assigner[(e, v)] = owner;
            if (v.IsBoolean) return v.Assign(!v);
            return rng.Next(3) switch
            {
                0 => v.Increment(),
                1 => v.Decrement(),
                _ => v.Assign(rng.Next(v.Lower, v.Upper + 1))
            };
        }

        ExtendedFiniteAutomaton RandomEfa(string name, EfaVariable[] readable, EfaVariable[] writable, AbstractEvent[] pool)
        {
            var n = rng.Next(1, 4);
            var locs = Enumerable.Range(0, n).Select(i => "q" + i).ToArray();
            var initLoc = locs[rng.Next(n)];
            var marked = locs.Where(l => l == initLoc ? rng.Next(4) != 0 : rng.Next(2) == 0).ToArray();
            var efa = new ExtendedFiniteAutomaton(name, locs, initLoc, marked);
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
        var plantReadable = plantVars.Append(boolVar).ToArray();
        for (var p = 0; p < 2; p++)
            system.AddPlant(RandomEfa("P" + p, plantReadable, plantReadable, events));
        var plantEvents = system.Plants.SelectMany(p => p.Alphabet).Distinct().ToArray();
        system.AddSpecification(RandomEfa("S", plantReadable.Append(specVar).ToArray(), new[] { specVar }, plantEvents));
        foreach (var v in plantReadable) system.AddVariable(v);
        system.AddVariable(specVar);

        var roundTripped = EfaSystem.FromCifModel(system.ToCifModel());
        AssertEquivalentRoundTrip(system, roundTripped, checkCifExplicit: false);
    }
}
