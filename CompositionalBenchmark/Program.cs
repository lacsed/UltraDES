using System.Diagnostics;
using System.Globalization;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

// Benchmark of DFA.IsConflictingCompositional vs DFA.IsConflicting (on-the-fly product).
// Usage: CompositionalBenchmark <family> <n> <otf|comp|size> [budgetSeconds]
// One case per process (the driver enforces a hard timeout and reads peak memory per process).
// Prints one JSON line.

var family = args[0];
var n = int.Parse(args[1], CultureInfo.InvariantCulture);
var method = args[2];
var budget = args.Length > 3 ? double.Parse(args[3], CultureInfo.InvariantCulture) : 60.0;

List<DFA> Build() => family switch
{
    "transfer" => Models.TransferLine(n),
    "cluster" => Models.ClusterTool(n, withCapacityGuard: true),
    "cluster-deadlock" => Models.ClusterTool(n, withCapacityGuard: false),
    "phil-deadlock" => Models.Philosophers(n, fixedOrder: false),
    "phil-fixed" => Models.Philosophers(n, fixedOrder: true),
    "random" => Models.RandomChain(n, seed: 1000 + n),
    _ => throw new ArgumentException("unknown family " + family)
};

var sys0 = Build();
var components = sys0.Count;
var totalComponentStates = sys0.Sum(g => g.States.Count());

if (method == "size")
{
    var sw0 = Stopwatch.StartNew();
    var (count, capped) = Models.ReachableProductStates(sys0, 40_000_000);
    sw0.Stop();
    Emit(new()
    {
        ["family"] = family, ["n"] = n, ["method"] = method, ["components"] = components,
        ["component_states"] = totalComponentStates, ["product_states"] = count, ["capped"] = capped,
        ["ms"] = sw0.Elapsed.TotalMilliseconds, ["peak_mb"] = PeakMb()
    });
    return;
}

bool RunOnce(List<DFA> sys, out int largest)
{
    largest = -1;
    return method switch
    {
        "otf" => DFA.IsConflicting(sys),
        "comp" => DFA.IsConflictingCompositional(sys, out largest),
        _ => throw new ArgumentException("unknown method " + method)
    };
}

var times = new List<double>();
bool? answer = null;
var largestSeen = -1;
var total = Stopwatch.StartNew();
// warm-up run (counted as the only sample if it is already slow)
{
    var sys = Build();
    var sw = Stopwatch.StartNew();
    answer = RunOnce(sys, out largestSeen);
    sw.Stop();
    if (sw.Elapsed.TotalSeconds > budget / 3) times.Add(sw.Elapsed.TotalMilliseconds);
}
while (times.Count < 7 && (times.Count == 0 || total.Elapsed.TotalSeconds < budget))
{
    var sys = Build();
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var sw = Stopwatch.StartNew();
    var a = RunOnce(sys, out var largest);
    sw.Stop();
    if (a != answer) throw new Exception("non-deterministic answer");
    largestSeen = largest;
    times.Add(sw.Elapsed.TotalMilliseconds);
}
times.Sort();
var median = times.Count % 2 == 1 ? times[times.Count / 2] : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2;
Emit(new()
{
    ["family"] = family, ["n"] = n, ["method"] = method, ["components"] = components,
    ["component_states"] = totalComponentStates, ["conflicting"] = answer!.Value, ["median_ms"] = median,
    ["min_ms"] = times[0], ["max_ms"] = times[^1], ["reps"] = times.Count,
    ["largest_intermediate"] = largestSeen, ["peak_mb"] = PeakMb()
});

static double PeakMb()
{
    // VmHWM = peak resident set size of this process (Linux)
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
    private static Event Ev(string name, bool controllable = true) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    /// <summary>n machines and n-1 unit buffers (Wonham small factory generalised; n = 2 is the small factory).</summary>
    public static List<DFA> TransferLine(int n)
    {
        var s = Enumerable.Range(0, n).Select(i => Ev($"s{i}")).ToArray();
        var f = Enumerable.Range(0, n).Select(i => Ev($"f{i}", false)).ToArray();
        var list = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}");
            list.Add(new DFA(new Transition[] { (idle, s[i], work), (work, f[i], idle) }, idle, $"M{i}"));
            if (i + 1 < n)
            {
                State e = new($"E{i}", Marking.Marked), full = new($"F{i}");
                list.Add(new DFA(new Transition[] { (e, f[i], full), (full, s[i + 1], e) }, e, $"B{i}"));
            }
        }
        return list;
    }

    /// <summary>Cluster tool: one robot (capacity 1) serving n process chambers. Without a guard the robot can pick a raw wafer
    /// while every chamber is busy and deadlock; the guard (a counter supervisor) admits at most n wafers in the tool.</summary>
    public static List<DFA> ClusterTool(int n, bool withCapacityGuard)
    {
        var input = Ev("in"); var output = Ev("out");
        var ld = Enumerable.Range(0, n).Select(i => Ev($"ld{i}")).ToArray();
        var dn = Enumerable.Range(0, n).Select(i => Ev($"dn{i}", false)).ToArray();
        var ul = Enumerable.Range(0, n).Select(i => Ev($"ul{i}")).ToArray();
        State r0 = new("R0", Marking.Marked), r1 = new("R1"), r2 = new("R2");
        var rt = new List<Transition> { (r0, input, r1), (r2, output, r0) };
        for (var i = 0; i < n; i++) { rt.Add((r1, ld[i], r0)); rt.Add((r0, ul[i], r2)); }
        var list = new List<DFA> { new(rt, r0, "Robot") };
        for (var i = 0; i < n; i++)
        {
            State e = new($"C{i}E", Marking.Marked), p = new($"C{i}P"), d = new($"C{i}D");
            list.Add(new DFA(new Transition[] { (e, ld[i], p), (p, dn[i], d), (d, ul[i], e) }, e, $"C{i}"));
        }
        if (withCapacityGuard)
        {
            var cnt = Enumerable.Range(0, n + 1).Select(i => new State($"N{i}", i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
            var ct = new List<Transition>();
            for (var i = 0; i < n; i++) { ct.Add((cnt[i], input, cnt[i + 1])); ct.Add((cnt[i + 1], output, cnt[i])); }
            list.Add(new DFA(ct, cnt[0], "Capacity"));
        }
        return list;
    }

    /// <summary>n dining philosophers; deadlock version takes left then right, fixed version reverses the last one.</summary>
    public static List<DFA> Philosophers(int n, bool fixedOrder)
    {
        Event Take(int p, int fork) => Ev($"t{p}_{fork}");
        var put = Enumerable.Range(0, n).Select(i => Ev($"p{i}")).ToArray();
        var list = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            var first = i; var second = (i + 1) % n;
            if (fixedOrder && i == n - 1) (first, second) = (second, first);
            State t = new($"T{i}", Marking.Marked), h = new($"H{i}"), e = new($"E{i}");
            list.Add(new DFA(new Transition[] { (t, Take(i, first), h), (h, Take(i, second), e), (e, put[i], t) }, t, $"P{i}"));
        }
        for (var j = 0; j < n; j++)
        {
            var left = j; var right = (j - 1 + n) % n; // fork j is philosopher j's left and philosopher j-1's right
            State free = new($"F{j}", Marking.Marked), byL = new($"F{j}L"), byR = new($"F{j}R");
            list.Add(new DFA(new Transition[] { (free, Take(left, j), byL), (byL, put[left], free), (free, Take(right, j), byR), (byR, put[right], free) }, free, $"Fork{j}"));
        }
        return list;
    }

    /// <summary>k random 4-state components, each sharing events with its chain neighbours (plus a few random links) and with 2 local events;
    /// every component has a cycle through all its states (locally nonblocking), extra random transitions on top.</summary>
    public static List<DFA> RandomChain(int k, int seed)
    {
        var rng = new Random(seed);
        var evs = Enumerable.Range(0, k).Select(_ => new List<Event>()).ToArray();
        void Link(int a, int b, string tag) { var e = Ev($"x{a}_{b}{tag}"); evs[a].Add(e); evs[b].Add(e); }
        for (var i = 0; i + 1 < k; i++) Link(i, i + 1, "");
        for (var r = 0; r < k / 4; r++) { var a = rng.Next(k); var b = rng.Next(k); if (a != b) Link(Math.Min(a, b), Math.Max(a, b), $"r{r}"); }
        var list = new List<DFA>();
        for (var i = 0; i < k; i++)
        {
            evs[i].Add(Ev($"l{i}a", false)); evs[i].Add(Ev($"l{i}b"));
            var st = Enumerable.Range(0, 4).Select(j => new State($"K{i}_{j}", j == 0 || rng.NextDouble() < 0.2 ? Marking.Marked : Marking.Unmarked)).ToArray();
            var used = new HashSet<(int, Event)>();
            var ts = new List<Transition>();
            void Add(int from, Event e, int to) { if (used.Add((from, e))) ts.Add(new Transition(st[from], e, st[to])); }
            for (var j = 0; j < 4; j++) Add(j, evs[i][rng.Next(evs[i].Count)], (j + 1) % 4);
            for (var j = 0; j < 4; j++) foreach (var e in evs[i]) if (rng.NextDouble() < 0.25) Add(j, e, rng.Next(4));
            foreach (var e in evs[i]) if (!ts.Any(t => t.Trigger.Equals(e))) Add(rng.Next(4), e, rng.Next(4));
            list.Add(new DFA(ts, st[0], $"K{i}"));
        }
        return list;
    }

    /// <summary>Counts reachable states of the synchronous product (independent BFS, 128-bit packed tuples).</summary>
    public static (long count, bool capped) ReachableProductStates(List<DFA> sys, long cap)
    {
        var k = sys.Count;
        var idx = sys.Select(g => g.States.Select((s, i) => (s, i)).ToDictionary(p => p.s, p => p.i)).ToArray();
        var events = sys.SelectMany(g => g.Events).Distinct().ToArray();
        var evId = events.Select((e, i) => (e, i)).ToDictionary(p => p.e, p => p.i);
        var delta = sys.Select((g, c) =>
        {
            var d = new int[idx[c].Count, events.Length];
            for (var a = 0; a < idx[c].Count; a++) for (var b = 0; b < events.Length; b++) d[a, b] = -2; // -2 = not in alphabet
            var alph = new HashSet<AbstractEvent>(g.Events);
            for (var a = 0; a < idx[c].Count; a++) foreach (var e in alph) d[a, evId[e]] = -1;
            foreach (var t in g.Transitions) d[idx[c][t.Origin], evId[t.Trigger]] = idx[c][t.Destination];
            return d;
        }).ToArray();
        var bits = idx.Select(m => Math.Max(1, (int)Math.Ceiling(Math.Log2(Math.Max(2, m.Count))))).ToArray();
        if (bits.Sum() > 128) throw new InvalidOperationException("tuple does not fit in 128 bits");
        var shift = new int[k]; for (var i = 1; i < k; i++) shift[i] = shift[i - 1] + bits[i - 1];
        (ulong, ulong) Pack(int[] t)
        {
            ulong lo = 0, hi = 0;
            for (var i = 0; i < k; i++)
            {
                var v = (ulong)t[i]; var s = shift[i];
                if (s < 64) { lo |= v << s; if (s + bits[i] > 64) hi |= v >> (64 - s); }
                else hi |= v << (s - 64);
            }
            return (lo, hi);
        }
        var init = sys.Select((g, c) => idx[c][g.InitialState!]).ToArray();
        var seen = new HashSet<(ulong, ulong)> { Pack(init) };
        var stack = new Stack<int[]>(); stack.Push(init);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            for (var e = 0; e < events.Length; e++)
            {
                int[]? next = null; var ok = true;
                for (var c = 0; c < k && ok; c++)
                {
                    var d = delta[c][cur[c], e];
                    if (d == -2) continue;
                    if (d == -1) { ok = false; break; }
                    next ??= (int[])cur.Clone();
                    next[c] = d;
                }
                if (!ok || next == null) continue;
                if (seen.Add(Pack(next)))
                {
                    if (seen.Count >= cap) return (seen.Count, true);
                    stack.Push(next);
                }
            }
        }
        return (seen.Count, false);
    }
}
