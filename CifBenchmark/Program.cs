using System.Diagnostics;
using System.Globalization;
using UltraDES.Cif;
using UltraDES.Symbolic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

// Benchmark of the symbolic (BDD) synthesis of CIF models (the 17 models of Table 1 of Thuijsman, Hendriks & Reniers 2024).
// Usage: CifBenchmark <model.cif> <name> [variableOrder=Dcsh] [edgeOrder=Model] [reachability=Chaining] [exclusions=Efficient] [budgetSeconds=20] [computeReachable=false]
//        CifBenchmark <model.cif> <name> verify      (explicit MonolithicSupervisor on CifExplicit plant/spec vs the symbolic supervisor)
// One JSON line per run. Times: parse once; synthesis = warm-up run + repetitions while the total stays within the budget (median).

var path = args[0];
var name = args[1];
var mode = args.Length > 2 ? args[2] : "Dcsh";

var info = new Dictionary<string, object> { ["model"] = name, ["file"] = Path.GetFileName(path) };
var sw = Stopwatch.StartNew();
var model = CifImporter.FromFile(path);
info["parse_ms"] = sw.Elapsed.TotalMilliseconds;
info["automata"] = model.Automata.Count;
info["plants"] = model.Automata.Count(a => a.Kind == CifComponentKind.Plant);
info["events"] = model.Events.Count;
info["controllable"] = model.Events.Count(e => e.IsControllable);
info["variables"] = model.Variables.Count;
info["invariants"] = model.Invariants.Count;
info["plant_state_space"] = (double)model.PlantStateSpaceSize;
info["state_space"] = (double)model.StateSpaceSize;

if (mode == "verify")
{
    info["method"] = "verify";
    sw.Restart();
    var sym = CifSynthesis.Synthesize(model);
    info["sym_ms_once"] = sw.Elapsed.TotalMilliseconds;
    info["ctrl_states"] = (double)sym.ControlledBehaviorStates;
    info["reach_states"] = (double)sym.ReachableStates;
    sw.Restart();
    var (plant, spec) = CifExplicit.ToPlantAndSpecification(model, 5_000_000);
    info["explicit_plant_states"] = plant.Size;
    info["explicit_spec_states"] = spec.Size;
    var mono = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
    info["mono_ms_once"] = sw.Elapsed.TotalMilliseconds;
    var monoEmpty = !mono.States.Any();
    info["mono_states"] = mono.Size;
    if (sym.IsEmpty || monoEmpty) info["equal"] = sym.IsEmpty == monoEmpty;
    else info["equal"] = Lang.SameLanguages(mono, sym.ToDeterministicFiniteAutomaton(5_000_000));
    info["peak_mb"] = PeakMb();
    Emit(info);
    return;
}

var vo = Enum.Parse<SymbolicVariableOrder>(mode);
var eo = args.Length > 3 ? Enum.Parse<SymbolicEdgeOrder>(args[3]) : SymbolicEdgeOrder.Model;
var ra = args.Length > 4 ? Enum.Parse<SymbolicReachabilityAlgorithm>(args[4]) : SymbolicReachabilityAlgorithm.Chaining;
var ex = args.Length > 5 ? Enum.Parse<StateExclusionApplication>(args[5]) : StateExclusionApplication.Efficient;
var budget = args.Length > 6 ? double.Parse(args[6], CultureInfo.InvariantCulture) : 20.0;
var computeReach = args.Length > 7 && bool.Parse(args[7]);
info["method"] = "sym"; info["compute_reach"] = computeReach ? "true" : "false";
info["vorder"] = vo.ToString(); info["eorder"] = eo.ToString(); info["reach"] = ra.ToString(); info["excl"] = ex.ToString();
SymbolicSynthesisOptions Options() => new() { VariableOrder = vo, EdgeOrder = eo, ReachabilityAlgorithm = ra, StateExclusionApplication = ex, RandomSeed = 1, ComputeReachableStates = computeReach };

var times = new List<double>();
var total = Stopwatch.StartNew();
CifSymbolicSupervisor? last = null;
for (var rep = 0; ; rep++)
{
    sw.Restart();
    last = CifSynthesis.Synthesize(model, Options());
    var t = sw.Elapsed.TotalMilliseconds;
    if (rep == 0) info["first_ms"] = t;
    if (rep > 0 || t > budget * 1000 / 2) times.Add(t);
    if (times.Count >= 7 || total.Elapsed.TotalSeconds + t / 1000 > budget) break;
}
if (times.Count == 0) times.Add((double)info["first_ms"]);
times.Sort();
info["reps"] = times.Count;
info["time_ms"] = times[times.Count / 2];
var st = last!.Statistics;
info["empty"] = last.IsEmpty;
info["ctrl_states"] = (double)last.ControlledBehaviorStates;
info["reach_states"] = computeReach ? (double)last.ReachableStates : -1.0;
info["order_used"] = st.VariableOrderUsed.ToString();
info["wes"] = st.WeightedEventSpan;
info["bdd_vars"] = st.BddVariables;
info["iterations"] = st.FixpointIterations;
info["bdd_ops"] = st.BddOperationCount;
info["peak_nodes"] = st.PeakUsedBddNodes;
info["peak_alloc_nodes"] = st.PeakAllocatedBddNodes;
info["gcs"] = st.GarbageCollections;
info["image_ops"] = st.ImageOperations;
info["ctrl_bdd_nodes"] = st.ControlledBehaviorBddNodes;
info["sup_bdd_nodes"] = st.SupervisorBddNodes;
info["peak_mb"] = PeakMb();
Emit(info);

static double PeakMb()
{
    foreach (var line in File.ReadLines("/proc/self/status"))
        if (line.StartsWith("VmHWM:"))
            return double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture) / 1024.0;
    return Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0;
}

static void Emit(Dictionary<string, object> d) =>
    Console.WriteLine("{" + string.Join(", ", d.Select(kv => $"\"{kv.Key}\": " + kv.Value switch
    {
        string s => $"\"{s}\"",
        bool b => b ? "true" : "false",
        double x => double.IsFinite(x) ? x.ToString("R", CultureInfo.InvariantCulture) : "null",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        var o => $"\"{o}\""
    })) + "}");

static class Lang
{
    // Same generated and marked languages: synchronous product of the two (deterministic) automata from the initial states.
    public static bool SameLanguages(DFA a, DFA b)
    {
        var ta = Map(a); var tb = Map(b);
        var ma = a.MarkedStates.ToHashSet(); var mb = b.MarkedStates.ToHashSet();
        var start = (a.InitialState, b.InitialState);
        var seen = new HashSet<(UltraDES.AbstractState, UltraDES.AbstractState)> { start };
        var stack = new Stack<(UltraDES.AbstractState, UltraDES.AbstractState)>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var (x, y) = stack.Pop();
            if (ma.Contains(x) != mb.Contains(y)) return false;
            var ex = ta.TryGetValue(x, out var dx) ? dx : new();
            var ey = tb.TryGetValue(y, out var dy) ? dy : new();
            if (ex.Count != ey.Count) return false;
            foreach (var (e, nx) in ex)
            {
                var key = ey.Keys.FirstOrDefault(k => k.ToString() == e.ToString() && k.Controllability == e.Controllability);
                if (key is null) return false;
                var p = (nx, ey[key]);
                if (seen.Add(p)) stack.Push(p);
            }
        }
        return true;
    }

    static Dictionary<UltraDES.AbstractState, Dictionary<UltraDES.AbstractEvent, UltraDES.AbstractState>> Map(DFA d)
    {
        var m = new Dictionary<UltraDES.AbstractState, Dictionary<UltraDES.AbstractEvent, UltraDES.AbstractState>>();
        foreach (var t in d.Transitions)
        {
            if (!m.TryGetValue(t.Origin, out var row)) m[t.Origin] = row = new();
            row[t.Trigger] = t.Destination;
        }
        return m;
    }
}
