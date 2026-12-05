using System.Diagnostics;
using System.Globalization;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

// Benchmark of DFA.CompositionalModularSupervisor vs DFA.MonolithicSupervisor.
// Usage: SynthesisBenchmark <family> <n> <mono|csynth|verify|diag> [budgetSeconds]
//   mono / csynth : timing (warm-up + up to 7 repetitions within the budget), sizes, peak RSS; one JSON line.
//   verify        : runs both once and checks that the conjunction of the modular supervisors has the same
//                   generated and marked languages as the monolithic supervisor (BFS over pairs of states).
//   diag          : cluster family only; times and measures each phase (local syntheses, conflict checks, merge).

var family = args[0];
var n = int.Parse(args[1], CultureInfo.InvariantCulture);
var method = args[2];
var budget = args.Length > 3 ? double.Parse(args[3], CultureInfo.InvariantCulture) : 30.0;

(List<DFA> plants, List<DFA> specs) Build() => family switch
{
    "transfer" => Models.TransferLine(n),
    "cluster" => Models.ClusterTool(n),
    "phil-deadlock" => Models.Philosophers(n, fixedOrder: false),
    "phil-fixed" => Models.Philosophers(n, fixedOrder: true),
    "random" => Models.RandomChain(n, seed: 2000 + n),
    _ => throw new ArgumentException("unknown family " + family)
};

var (p0, s0) = Build();
var baseInfo = new Dictionary<string, object>
{
    ["family"] = family, ["n"] = n, ["method"] = method, ["plants"] = p0.Count, ["specs"] = s0.Count,
    ["component_states"] = p0.Concat(s0).Sum(g => g.States.Count())
};

if (method == "diag")
{
    // Phase-by-phase replay of the cluster-tool run (public API only): local syntheses, conflict checks, merge.
    var (pl, sp) = Build();
    var sw = Stopwatch.StartNew();
    var robot = pl[0];
    var locals = sp.Select((s, i) => DFA.MonolithicSupervisor(new[] { robot, pl[i + 1] }, new[] { s })).ToList();
    Console.Error.WriteLine($"local: {sw.Elapsed.TotalMilliseconds:F0} ms sizes={string.Join(",", locals.Select(l => l.Size))} peak={PeakMb():F0} MB gc={GC.GetTotalMemory(false) >> 20} MB");
    sw.Restart();
    var conf = DFA.IsConflictingCompositional(locals, out var largest);
    Console.Error.WriteLine($"check(all): {conf} {sw.Elapsed.TotalMilliseconds:F0} ms largest={largest} peak={PeakMb():F0} MB gc={GC.GetTotalMemory(false) >> 20} MB");
    sw.Restart();
    var c1 = DFA.IsConflictingCompositional(locals.Skip(1), out var largest1);
    Console.Error.WriteLine($"check(n-1): {c1} {sw.Elapsed.TotalMilliseconds:F0} ms largest={largest1} peak={PeakMb():F0} MB gc={GC.GetTotalMemory(false) >> 20} MB");
    sw.Restart();
    var merged = DFA.MonolithicSupervisor(pl, sp);
    Console.Error.WriteLine($"merge(mono): {sw.Elapsed.TotalMilliseconds:F0} ms size={merged.Size} peak={PeakMb():F0} MB gc={GC.GetTotalMemory(false) >> 20} MB");
    GC.Collect();
    Console.Error.WriteLine($"after GC: gc={GC.GetTotalMemory(true) >> 20} MB");
    return;
}

if (method == "verify")
{
    var (pa, sa) = Build();
    var sw = Stopwatch.StartNew();
    var mono = DFA.MonolithicSupervisor(pa, sa);
    var tMono = sw.Elapsed.TotalMilliseconds;
    var (pb, sb) = Build();
    sw.Restart();
    var mods = DFA.CompositionalModularSupervisor(pb, sb, out var st).ToList();
    var tComp = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var conj = mods.Count == 1 ? mods[0] : DFA.ParallelComposition(mods);
    var (equal, pairs) = Models.SameLanguages(mono, conj);
    baseInfo["equal"] = equal; baseInfo["checked_pairs"] = pairs;
    baseInfo["mono_states"] = mono.Size; baseInfo["conjunction_states"] = conj.Size;
    baseInfo["mono_empty"] = Models.IsEmpty(mono);
    baseInfo["mono_ms_once"] = tMono; baseInfo["csynth_ms_once"] = tComp; baseInfo["verify_ms"] = sw.Elapsed.TotalMilliseconds;
    baseInfo["merges"] = st.Merges; baseInfo["peak_mb"] = PeakMb();
    Emit(baseInfo);
    return;
}

var times = new List<double>();
CompositionalSynthesisStatistics? stats = null;
long supStates = 0;
bool empty = false;
var total = Stopwatch.StartNew();
for (var rep = 0; ; rep++)
{
    var (pl, sp) = Build();
    if (rep > 0) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    var sw = Stopwatch.StartNew();
    if (method == "mono")
    {
        var sup = DFA.MonolithicSupervisor(pl, sp);
        sw.Stop();
        supStates = sup.Size; empty = Models.IsEmpty(sup);
    }
    else if (method == "csynth")
    {
        var sups = DFA.CompositionalModularSupervisor(pl, sp, out var st).ToList();
        sw.Stop();
        stats = st; supStates = st.TotalSupervisorStates; empty = sups.Count == 1 && Models.IsEmpty(sups[0]);
    }
    else throw new ArgumentException("unknown method " + method);
    var ms = sw.Elapsed.TotalMilliseconds;
    if (rep == 0) { if (ms > budget * 1000 / 3) times.Add(ms); }   // warm-up counts only if already slow
    else times.Add(ms);
    if (times.Count >= 7 || (times.Count > 0 && total.Elapsed.TotalSeconds > budget)) break;
}
times.Sort();
var median = times.Count % 2 == 1 ? times[times.Count / 2] : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2;
baseInfo["median_ms"] = median; baseInfo["min_ms"] = times[0]; baseInfo["max_ms"] = times[^1]; baseInfo["reps"] = times.Count;
baseInfo["empty"] = empty; baseInfo["supervisor_states"] = supStates;
if (stats != null)
{
    baseInfo["initial_modules"] = stats.InitialModules; baseInfo["final_modules"] = stats.FinalModules;
    baseInfo["merges"] = stats.Merges; baseInfo["conflict_checks"] = stats.ConflictChecks;
    baseInfo["largest_supervisor_states"] = stats.LargestSupervisorStates;
    baseInfo["largest_conflict_check_states"] = stats.LargestConflictCheckStates;
}
baseInfo["peak_mb"] = PeakMb();
Emit(baseInfo);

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
        double x => x.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        var o => $"\"{o}\""
    })) + "}");

internal static class Models
{
    private static Event C(string name) => new(name, Controllability.Controllable);
    private static Event U(string name) => new(name, Controllability.Uncontrollable);

    public static bool IsEmpty(DFA g) => g.Size == 0 || g.InitialState == null || !g.MarkedStates.Any();

    /// <summary>n machines (plants) and n-1 unit buffers (specifications): Wonham's small factory generalised.</summary>
    public static (List<DFA>, List<DFA>) TransferLine(int n)
    {
        var s = Enumerable.Range(0, n).Select(i => C($"s{i}")).ToArray();
        var f = Enumerable.Range(0, n).Select(i => U($"f{i}")).ToArray();
        var plants = new List<DFA>(); var specs = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}");
            plants.Add(new DFA(new Transition[] { (idle, s[i], work), (work, f[i], idle) }, idle, $"M{i}"));
            if (i + 1 < n)
            {
                State e = new($"E{i}", Marking.Marked), full = new($"F{i}");
                specs.Add(new DFA(new Transition[] { (e, f[i], full), (full, s[i + 1], e) }, e, $"B{i}"));
            }
        }
        return (plants, specs);
    }

    /// <summary>Cluster tool: robot (capacity 1) and n chambers as plants; one alternation spec per chamber.
    /// The robot can deadlock holding a raw wafer while every chamber is busy, which only a global view prevents.</summary>
    public static (List<DFA>, List<DFA>) ClusterTool(int n)
    {
        var input = C("in"); var output = C("out");
        var ld = Enumerable.Range(0, n).Select(i => C($"ld{i}")).ToArray();
        var dn = Enumerable.Range(0, n).Select(i => U($"dn{i}")).ToArray();
        var ul = Enumerable.Range(0, n).Select(i => C($"ul{i}")).ToArray();
        State r0 = new("R0", Marking.Marked), r1 = new("R1"), r2 = new("R2");
        var rt = new List<Transition> { (r0, input, r1), (r2, output, r0) };
        for (var i = 0; i < n; i++) { rt.Add((r1, ld[i], r0)); rt.Add((r0, ul[i], r2)); }
        var plants = new List<DFA> { new(rt, r0, "Robot") };
        var specs = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            State e = new($"C{i}E", Marking.Marked), p = new($"C{i}P"), d = new($"C{i}D");
            plants.Add(new DFA(new Transition[] { (e, ld[i], p), (p, dn[i], d), (d, ul[i], e) }, e, $"C{i}"));
            State a = new($"S{i}a", Marking.Marked), b = new($"S{i}b");
            specs.Add(new DFA(new Transition[] { (a, ld[i], b), (b, ul[i], a) }, a, $"Alt{i}"));
        }
        return (plants, specs);
    }

    /// <summary>n philosophers (plants; put is uncontrollable) and n forks (mutual-exclusion specifications).</summary>
    public static (List<DFA>, List<DFA>) Philosophers(int n, bool fixedOrder)
    {
        Event Take(int p, int fork) => C($"t{p}_{fork}");
        var put = Enumerable.Range(0, n).Select(i => U($"p{i}")).ToArray();
        var plants = new List<DFA>(); var specs = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            var first = i; var second = (i + 1) % n;
            if (fixedOrder && i == n - 1) (first, second) = (second, first);
            State t = new($"T{i}", Marking.Marked), h = new($"H{i}"), e = new($"E{i}");
            plants.Add(new DFA(new Transition[] { (t, Take(i, first), h), (h, Take(i, second), e), (e, put[i], t) }, t, $"P{i}"));
        }
        for (var j = 0; j < n; j++)
        {
            var left = j; var right = (j - 1 + n) % n;
            State free = new($"F{j}", Marking.Marked), byL = new($"F{j}L"), byR = new($"F{j}R");
            specs.Add(new DFA(new Transition[] { (free, Take(left, j), byL), (byL, put[left], free), (free, Take(right, j), byR), (byR, put[right], free) }, free, $"Fork{j}"));
        }
        return (plants, specs);
    }

    /// <summary>k random 3-state plants in a chain (local controllable + local uncontrollable event, one event shared with the next plant,
    /// every plant has a marked cycle) and one random 2-state specification per neighbouring pair over their shared/local events.</summary>
    public static (List<DFA>, List<DFA>) RandomChain(int k, int seed)
    {
        var rng = new Random(seed);
        var shared = Enumerable.Range(0, k).Select(i => rng.Next(3) == 0 ? U($"x{i}") : C($"x{i}")).ToArray();
        var plants = new List<DFA>();
        var alph = new List<Event[]>();
        for (var i = 0; i < k; i++)
        {
            var evs = new List<Event> { C($"c{i}"), U($"u{i}") };
            if (i > 0) evs.Add(shared[i - 1]);
            if (i + 1 < k) evs.Add(shared[i]);
            alph.Add(evs.ToArray());
            var st = Enumerable.Range(0, 3).Select(j => new State($"G{i}_{j}", j == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
            var used = new HashSet<(int, Event)>(); var ts = new List<Transition>();
            void Add(int from, Event e, int to) { if (used.Add((from, e))) ts.Add(new Transition(st[from], e, st[to])); }
            for (var j = 0; j < 3; j++) Add(j, evs[rng.Next(evs.Count)], (j + 1) % 3);
            foreach (var e in evs) Add(rng.Next(3), e, rng.Next(3));
            plants.Add(new DFA(ts, st[0], $"G{i}"));
        }
        var specs = new List<DFA>();
        for (var i = 0; i + 1 < k; i++)
        {
            var pool = new[] { shared[i], C($"c{i}"), C($"c{i + 1}") };
            State a = new($"E{i}a", Marking.Marked), b = new($"E{i}b");
            // alternation between the shared event and the next plant's local controllable event
            specs.Add(new DFA(new Transition[] { (a, pool[0], b), (b, pool[2], a), (a, pool[1], a), (b, pool[1], b) }, a, $"E{i}"));
        }
        return (plants, specs);
    }

    /// <summary>Same generated and marked languages from the initial states (BFS over pairs, both deterministic).</summary>
    public static (bool equal, long pairs) SameLanguages(DFA a, DFA b)
    {
        bool ea = IsEmpty(a), eb = IsEmpty(b);
        if (ea || eb) return (ea == eb, 0);
        var ma = Map(a); var mb = Map(b);
        var seen = new HashSet<(AbstractState, AbstractState)>();
        var q = new Queue<(AbstractState, AbstractState)>();
        q.Enqueue((a.InitialState!, b.InitialState!)); seen.Add((a.InitialState!, b.InitialState!));
        while (q.Count > 0)
        {
            var (x, y) = q.Dequeue();
            if (x.IsMarked != y.IsMarked) return (false, seen.Count);
            ma.TryGetValue(x, out var ox); mb.TryGetValue(y, out var oy);
            ox ??= new(); oy ??= new();
            if (ox.Count != oy.Count) return (false, seen.Count);
            foreach (var (e, dx) in ox)
            {
                if (!oy.TryGetValue(e, out var dy)) return (false, seen.Count);
                if (seen.Add((dx, dy))) q.Enqueue((dx, dy));
            }
        }
        return (true, seen.Count);
    }

    private static Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>> Map(DFA g)
    {
        var m = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>();
        foreach (var t in g.Transitions)
        {
            if (!m.TryGetValue(t.Origin, out var o)) m[t.Origin] = o = new();
            o[t.Trigger] = t.Destination;
        }
        return m;
    }
}
