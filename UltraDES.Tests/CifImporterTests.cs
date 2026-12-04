using System.Numerics;
using UltraDES.Cif;
using Xunit;

namespace UltraDES.Tests;

/// <summary>
/// Parser and elaborator for the CIF subset: the 17 benchmark models of Table 1 (Thuijsman, Hendriks and Reniers 2024)
/// and small hand-written specifications for each construct.
/// </summary>
[Trait("Area", "Cif")]
public class CifImporterTests
{
    internal static string ModelPath(string relative) => Path.Combine(AppContext.BaseDirectory, "CifModels", relative);

    // Table 1 name, file, worst-case state space size as printed in the paper (two significant digits).
    public static IEnumerable<object[]> TableOne() => new[]
    {
        new object[] { "swarm_aggregation", "swarm/swarm_aggregation.cif", 1.0, 0 },
        new object[] { "swarm_clustering", "swarm/swarm_clustering.cif", 1.0, 0 },
        new object[] { "swarm_segregation", "swarm/swarm_segregation.cif", 6.4, 1 },
        new object[] { "swarm_formation", "swarm/swarm_formation.cif", 8.0, 1 },
        new object[] { "multi_agent_formation", "multi_agent_formation/multi_agent_formation.cif", 1.0, 3 },
        new object[] { "agv", "agv/agv.cif", 3.1, 3 },
        new object[] { "ball_sorting", "ball_sorting/ball_sorting_adapted.cif", 7.4, 4 },
        new object[] { "themepark", "themepark/themepark.cif", 2.9, 5 },
        new object[] { "cluster_tool", "cluster_tool/cluster_tool.cif", 2.7, 8 },
        new object[] { "production_cell", "production_cell/production_cell.cif", 7.5, 8 },
        new object[] { "cmt_v2_n3_k1", "cat_mouse_tower/cat_mouse_tower_v2_n3_k1.cif", 1.1, 9 },
        new object[] { "adas", "adas/adas.cif", 3.4, 9 },
        new object[] { "cmt_v1_n3_k2", "cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif", 2.1, 14 },
        new object[] { "lithography_init", "lithography_init/lithography_init.cif", 1.8, 16 },
        new object[] { "bridge", "bridge/requirements.cif", 2.8, 27 },
        new object[] { "festo", "festo/all_stations.cif", 1.3, 28 },
        new object[] { "waterway_lock", "waterway_lock/waterway_lock.cif", 6.0, 32 },
    };

    [Theory]
    [MemberData(nameof(TableOne))]
    public void TableOneModel_ParsesAndHasThePaperWorstCaseStateSpace(string name, string file, double mantissa, int exponent)
    {
        var model = CifImporter.FromFile(ModelPath(file));
        Assert.NotEmpty(model.Automata);
        Assert.Contains(model.Automata, a => a.Kind == CifComponentKind.Plant);
        Assert.All(model.Events, e => Assert.Equal(e, model.Events[e.Index]));
        Assert.All(model.Variables, v => Assert.Equal(v, model.Variables[v.Index]));
        Assert.All(model.Variables, v => Assert.True(v.Upper >= v.Lower, name));

        // The paper rounds to two significant digits. Bridge: Table 1 gives 2.8e27, the product of the plant location counts
        // only; the model also has 21 boolean fault variables in plant FTC.D, so the full plant state space is 2^21 times larger.
        var size = model.PlantStateSpaceSize;
        if (name == "bridge")
        {
            var locations = model.Automata.Where(a => a.Kind == CifComponentKind.Plant)
                .Aggregate(BigInteger.One, (acc, a) => acc * a.Locations.Count);
            Assert.Equal(21, model.Variables.Count(v => !v.IsLocationVariable));
            Assert.Equal(locations * BigInteger.Pow(2, 21), size);
            size = locations;
        }
        var exact = (double)size;
        var rounded = Math.Round(exact / Math.Pow(10, exponent), 1);
        Assert.True(Math.Abs(rounded - mantissa) < 1e-9, $"{name}: {size} = {exact:E2}, paper {mantissa}e{exponent}");
        Assert.True(model.StateSpaceSize >= size);
    }

    [Fact]
    public void Automaton_LocationsEdgesInitialMarked()
    {
        var m = CifImporter.FromString(@"
plant M:
  controllable c_start; uncontrollable u_end;
  location idle: initial; marked; edge c_start goto busy;
  location busy: edge u_end goto idle;
end
requirement R:
  location a: initial; marked; edge M.u_end goto b;
  location b: edge M.c_start goto a;
end");
        Assert.Equal(2, m.Automata.Count);
        var mach = m.FindAutomaton("M");
        Assert.Equal(CifComponentKind.Plant, mach.Kind);
        Assert.Equal(new[] { "idle", "busy" }, mach.Locations);
        Assert.Equal(2, mach.Edges.Count);
        Assert.True(m.FindEvent("M.c_start").IsControllable);
        Assert.False(m.FindEvent("M.u_end").IsControllable);
        Assert.Equal(CifComponentKind.Requirement, m.FindAutomaton("R").Kind);
        Assert.Equal(2, m.FindAutomaton("R").Alphabet.Count);
        var vals = new int[m.Variables.Count];
        Assert.Equal(1, mach.InitialPredicate.Evaluate(vals));
        Assert.Equal(1, mach.MarkedPredicate.Evaluate(vals));
        vals[mach.LocationVariable.Index] = 1;
        Assert.Equal(0, mach.InitialPredicate.Evaluate(vals));
        Assert.Equal(new BigInteger(2), m.PlantStateSpaceSize);
        Assert.Equal(new BigInteger(4), m.StateSpaceSize);
    }

    [Fact]
    public void Definitions_EventAndAlgParameters_AreInstantiated()
    {
        var m = CifImporter.FromString(@"
plant def Machine():
  controllable c_on; uncontrollable u_off;
  location off: initial; marked; edge c_on goto on;
  location on: edge u_off goto off;
end
m1: Machine(); m2: Machine();
alg bool both_on = m1.on and m2.on;
requirement def Alt(event a, b; alg bool cond):
  location x: initial; marked; edge a when cond goto y;
  location y: edge b goto x;
end
alt: Alt(m1.c_on, m2.c_on, not both_on);
requirement m2.c_on needs m1.off;
plant m1.u_off needs true;
requirement both_on disables {m1.c_on};");
        Assert.Equal(3, m.Automata.Count);
        Assert.Equal(new[] { "m1.c_on", "m1.u_off", "m2.c_on", "m2.u_off" }, m.Events.Select(e => e.Name));
        var alt = m.FindAutomaton("alt");
        Assert.Equal(new[] { "m1.c_on", "m2.c_on" }, alt.Alphabet.Select(e => e.Name).OrderBy(x => x, StringComparer.Ordinal));
        var guarded = alt.Edges.Single(e => e.Event.Name == "m1.c_on");
        var v = new int[m.Variables.Count];
        Assert.Equal(1, guarded.Guard.Evaluate(v));
        v[m.FindAutomaton("m1").LocationVariable.Index] = 1;
        v[m.FindAutomaton("m2").LocationVariable.Index] = 1;
        Assert.Equal(0, guarded.Guard.Evaluate(v));

        Assert.Equal(3, m.Invariants.Count);
        var needs = m.Invariants.Single(i => i.Kind == CifComponentKind.Requirement && i.Event?.Name == "m2.c_on");
        var disables = m.Invariants.Single(i => i.Kind == CifComponentKind.Requirement && i.Event?.Name == "m1.c_on");
        Assert.Equal(0, disables.Predicate.Evaluate(v)); // both on => m1.c_on disabled
        v[m.FindAutomaton("m1").LocationVariable.Index] = 0;
        Assert.Equal(1, needs.Predicate.Evaluate(v));
        Assert.Equal(1, disables.Predicate.Evaluate(v));
        Assert.Single(m.Invariants, i => i.Kind == CifComponentKind.Plant);
    }

    [Fact]
    public void Groups_Imports_DiscreteVariables_Updates()
    {
        var files = new Dictionary<string, string>
        {
            ["lib.cif"] = @"
group def Counter():
  plant C:
    controllable c_inc; uncontrollable u_reset;
    disc int[0..3] n = 1;
    disc bool flag in any;
    location: initial; marked n = 0;
      edge c_inc when n < 3 do n := n + 1, flag := not flag;
      edge u_reset do n := 0;
  end
end",
        };
        var m = CifImporter.FromString(@"import ""lib.cif"";
cnt: Counter();
requirement invariant cnt.C.n != 2 or cnt.C.flag;", "main.cif", f => files[Path.GetFileName(f)]);
        var c = m.FindAutomaton("cnt.C");
        Assert.Equal(new[] { "cnt.C", "cnt.C.n", "cnt.C.flag" }, m.Variables.Select(x => x.Name));
        var n = m.FindVariable("cnt.C.n");
        Assert.Equal((0, 3), (n.Lower, n.Upper));
        Assert.True(m.Variables[0].IsLocationVariable);
        Assert.Equal(new BigInteger(1 * 4 * 2), m.PlantStateSpaceSize);
        Assert.Equal(2, c.DiscreteVariables.Count);

        var vals = new int[3];
        vals[n.Index] = 1;
        Assert.Equal(1, c.InitialPredicate.Evaluate(vals));
        vals[m.FindVariable("cnt.C.flag").Index] = 1; // "in any"
        Assert.Equal(1, c.InitialPredicate.Evaluate(vals));
        vals[n.Index] = 2;
        Assert.Equal(0, c.InitialPredicate.Evaluate(vals));
        Assert.Equal(0, c.MarkedPredicate.Evaluate(vals));
        vals[n.Index] = 0;
        Assert.Equal(1, c.MarkedPredicate.Evaluate(vals));

        var inc = c.Edges.Single(e => e.Event.Name == "cnt.C.c_inc");
        Assert.Equal(2, inc.Updates.Count);
        vals[n.Index] = 2;
        Assert.Equal(3, inc.Updates.Single(u => u.Variable == n).Value.Evaluate(vals));
        Assert.Single(m.Invariants);
    }

    [Fact]
    public void Expressions_IfSwitchArithmeticAndEnums()
    {
        var m = CifImporter.FromString(@"
enum Mode = AUTO, MANUAL, OFF;
const int K = 2;
plant P:
  controllable c_go;
  disc Mode mode = MANUAL;
  disc int[0..9] x = K * 3 - 1;
  location: initial; marked;
    edge c_go when mode != OFF do x := if x >= 5: x div 2 elif x = 0: 9 else x mod 3 end, mode := switch mode: case AUTO: MANUAL case MANUAL: OFF else AUTO end;
end");
        var x = m.FindVariable("P.x");
        var mode = m.FindVariable("P.mode");
        Assert.Equal(new[] { "AUTO", "MANUAL", "OFF" }, mode.ValueNames);
        var vals = new int[m.Variables.Count];
        vals[x.Index] = 5; vals[mode.Index] = 1;
        var p = m.FindAutomaton("P");
        Assert.Equal(1, p.InitialPredicate.Evaluate(vals));
        var edge = p.Edges.Single();
        Assert.Equal(1, edge.Guard.Evaluate(vals));
        Assert.Equal(2, edge.Updates.Single(u => u.Variable == x).Value.Evaluate(vals));
        Assert.Equal(2, edge.Updates.Single(u => u.Variable == mode).Value.Evaluate(vals));
        vals[x.Index] = 0;
        Assert.Equal(9, edge.Updates.Single(u => u.Variable == x).Value.Evaluate(vals));
        vals[x.Index] = 4;
        Assert.Equal(1, edge.Updates.Single(u => u.Variable == x).Value.Evaluate(vals));
        vals[mode.Index] = 2;
        Assert.Equal(0, edge.Guard.Evaluate(vals));
    }

    [Fact]
    public void MonitorsAndAlphabet()
    {
        var m = CifImporter.FromString(@"
plant P: controllable c_a, c_b; location: initial; marked; edge c_a, c_b; end
requirement R:
  alphabet P.c_a, P.c_b;
  monitor P.c_b;
  location q0: initial; marked; edge P.c_a goto q1;
  location q1: edge P.c_b goto q0;
end
requirement S: monitor; location: initial; marked; edge P.c_a; end");
        var r = m.FindAutomaton("R");
        Assert.Equal(2, r.Alphabet.Count);
        Assert.Equal(new[] { "P.c_b" }, r.Monitors.Select(e => e.Name));
        Assert.Equal(new[] { "P.c_a" }, m.FindAutomaton("S").Monitors.Select(e => e.Name));
        Assert.Equal(2, m.FindAutomaton("P").Edges.Count);
    }

    [Fact]
    public void LocationInvariant_IsImpliedByTheLocation()
    {
        var m = CifImporter.FromString(@"
plant P: controllable c_a; disc bool b;
  location l0: initial; marked; edge c_a do b := true goto l1;
  location l1: requirement invariant not b;
end");
        var inv = Assert.Single(m.Invariants);
        Assert.Null(inv.Event);
        Assert.Equal(CifComponentKind.Requirement, inv.Kind);
        var vals = new int[m.Variables.Count];
        vals[m.FindVariable("P.b").Index] = 1;
        Assert.Equal(1, inv.Predicate.Evaluate(vals)); // in l0
        vals[m.FindAutomaton("P").LocationVariable.Index] = 1;
        Assert.Equal(0, inv.Predicate.Evaluate(vals));
    }

    [Theory]
    [InlineData("plant P: controllable c_a; location: initial; edge c_a when Q.x; end")]
    [InlineData("plant P: controllable c_a; controllable c_a; location: initial; end")]
    [InlineData("plant P: controllable c_a; disc int[0..3] x = 7; location: initial; end")]
    [InlineData("plant P: controllable c_a; disc bool b; location: initial; edge c_a do b := 3; end")]
    [InlineData("plant P: controllable c_a; location: initial; edge c_a goto nowhere; end")]
    [InlineData("plant P: controllable c_a; location: initial edge c_a; end")]
    public void InvalidSpecifications_ThrowCifParseException(string text) =>
        Assert.Throws<CifParseException>(() => CifImporter.FromString(text));

    [Theory]
    [InlineData("plant P: cont t der 1.0; location: initial; end")]
    [InlineData("func int f(int x): return x; end plant P: location: initial; end")]
    [InlineData("plant P: controllable c_a; disc real r; location: initial; end")]
    [InlineData("plant P: controllable c_a; disc int x; location: initial; end")]
    [InlineData("plant P: location: initial; edge tau; end")]
    public void UnsupportedConstructs_ThrowCifUnsupportedException(string text) =>
        Assert.Throws<CifUnsupportedException>(() => CifImporter.FromString(text));
}
