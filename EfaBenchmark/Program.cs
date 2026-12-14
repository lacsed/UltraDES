using System.Diagnostics;
using System.Globalization;
using UltraDES;
using UltraDES.Efa;

// Scaling benchmark: EFA synthesis by flattening (explicit MonolithicSupervisor) versus symbolic BDD synthesis.
// Usage: EfaBenchmark <family> <machines> <capacity> <flat|sym>
//   family "line":  transfer line of n machines and n-1 buffers; each buffer is a plant counter shared by the machine
//                   that fills it and the one that empties it; leaving the domain 0..capacity is the specification.
//   family "spec":  same line, but each buffer is a specification EFA with its own counter (classic buffer spec).
// Prints one JSON line with the timings and the supervisor size.
var family = args[0];
var n = int.Parse(args[1], CultureInfo.InvariantCulture);
var k = int.Parse(args[2], CultureInfo.InvariantCulture);
var mode = args[3];

var system = Build(family, n, k);
var sw = Stopwatch.StartNew();
string json;
if (mode == "flat")
{
    var (plant, spec) = system.Flatten(int.MaxValue);
    var tFlatten = sw.Elapsed.TotalSeconds;
    var sup = plant.Size == 0 || spec.Size == 0 ? (spec.Size == 0 ? spec : plant)
        : DeterministicFiniteAutomaton.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
    var total = sw.Elapsed.TotalSeconds;
    json = $"{{\"family\":\"{family}\",\"n\":{n},\"k\":{k},\"mode\":\"flat\",\"plant_states\":{plant.Size},\"spec_states\":{spec.Size},\"sup_states\":{sup.Size},\"t_flatten\":{F(tFlatten)},\"t_total\":{F(total)},\"peak_mb\":{Peak()}}}";
}
else
{
    var sup = system.SymbolicSupervisor();
    var tSynth = sw.Elapsed.TotalSeconds;
    var guards = sup.Guards();
    var total = sw.Elapsed.TotalSeconds;
    var longest = guards.Values.Max(g => g.Expression.ToString().Length);
    json = $"{{\"family\":\"{family}\",\"n\":{n},\"k\":{k},\"mode\":\"sym\",\"state_space\":\"{system.StateSpaceSize}\",\"sup_states\":\"{sup.ReachableStates}\",\"t_synth\":{F(tSynth)},\"t_total\":{F(total)},\"guards\":{guards.Count},\"longest_guard_chars\":{longest},\"peak_mb\":{Peak()}}}";
}
Console.WriteLine(json);

static string F(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
static long Peak() => Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024);

static EfaSystem Build(string family, int n, int k)
{
    var s = Enumerable.Range(1, n).Select(i => new Event("s" + i, Controllability.Controllable)).ToArray();
    var f = Enumerable.Range(1, n).Select(i => new Event("f" + i, Controllability.Uncontrollable)).ToArray();
    var system = new EfaSystem();
    if (family == "line")
    {
        var buffers = Enumerable.Range(1, n - 1).Select(i => new EfaVariable("b" + i, 0, k, 0, new[] { 0 })).ToArray();
        for (var i = 0; i < n; i++)
        {
            var m = new ExtendedFiniteAutomaton("M" + (i + 1), new[] { "idle", "busy" }, "idle", new[] { "idle" });
            if (i > 0) m.AddTransition("idle", s[i], "busy", buffers[i - 1].Decrement()); else m.AddTransition("idle", s[i], "busy");
            if (i < n - 1) m.AddTransition("busy", f[i], "idle", buffers[i].Increment()); else m.AddTransition("busy", f[i], "idle");
            system.AddPlant(m);
        }
    }
    else if (family == "spec")
    {
        for (var i = 0; i < n; i++)
        {
            var m = new ExtendedFiniteAutomaton("M" + (i + 1), new[] { "idle", "busy" }, "idle", new[] { "idle" });
            m.AddTransition("idle", s[i], "busy").AddTransition("busy", f[i], "idle");
            system.AddPlant(m);
        }
        for (var i = 0; i < n - 1; i++)
        {
            var c = new EfaVariable("c" + (i + 1), 0, k, 0, new[] { 0 });
            var b = new ExtendedFiniteAutomaton("B" + (i + 1), new[] { "l" }, "l", new[] { "l" })
                .AddTransition("l", f[i], "l", c < k, c.Increment())
                .AddTransition("l", s[i + 1], "l", c > 0, c.Decrement());
            system.AddSpecification(b);
        }
    }
    else throw new ArgumentException("unknown family " + family);
    return system;
}
