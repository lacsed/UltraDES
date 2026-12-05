using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Benchmarks;

internal static class Program
{
    private const int Iterations = 3;

    private static readonly MethodInfo LegacyMethod =
        typeof(DFA).GetMethod("IsConflictingFullComposition", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("Failed to locate private static IsConflictingFullComposition.");

    private static bool RunLegacy(IEnumerable<DFA> supervisors)
    {
        try
        {
            return (bool)LegacyMethod.Invoke(null, new object[] { supervisors })!;
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }

    private sealed record Scenario(string Name, int K, long ExpectedProductStates, Func<DFA[]> Builder);

    private static int Main()
    {
        var scenarios = new[]
        {
            // Chain family (neighbor-synchronized pipeline; reachable product = L^k)
            new Scenario("Chain k=3 L=12 (nonconflicting)", 3, 1_728,
                () => BuildChain(k: 3, length: 12, earlyExit: false)),
            new Scenario("Chain k=4 L=10 (nonconflicting)", 4, 10_000,
                () => BuildChain(k: 4, length: 10, earlyExit: false)),
            new Scenario("Chain k=5 L=7 (nonconflicting)", 5, 16_807,
                () => BuildChain(k: 5, length: 7, earlyExit: false)),
            new Scenario("Chain k=6 L=6 (nonconflicting)", 6, 46_656,
                () => BuildChain(k: 6, length: 6, earlyExit: false)),

            // Phased ring family (k components of phases*stepsPerPhase states; reachable product = phases * steps^k)
            new Scenario("Ring k=5 P=4 L=6 (nonconflicting)", 5, 31_104,
                () => BuildPhasedRing(k: 5, phases: 4, stepsPerPhase: 6, variant: RingVariant.Nonconflicting)),
            new Scenario("Ring k=6 P=4 L=5 (nonconflicting)", 6, 62_500,
                () => BuildPhasedRing(k: 6, phases: 4, stepsPerPhase: 5, variant: RingVariant.Nonconflicting)),
            new Scenario("Ring k=6 P=3 L=6 (nonconflicting)", 6, 139_968,
                () => BuildPhasedRing(k: 6, phases: 3, stepsPerPhase: 6, variant: RingVariant.Nonconflicting)),

            // Conflicting variants: late conflict (all components locally coaccessible; requires full exploration)
            new Scenario("Ring k=5 P=4 L=6 (late conflict)", 5, 31_104,
                () => BuildPhasedRing(k: 5, phases: 4, stepsPerPhase: 6, variant: RingVariant.LateConflict)),
            new Scenario("Ring k=6 P=4 L=5 (late conflict)", 6, 62_500,
                () => BuildPhasedRing(k: 6, phases: 4, stepsPerPhase: 5, variant: RingVariant.LateConflict)),

            // Conflicting variants: early exit (reachable local unmarked dead end near initial tuple)
            new Scenario("Ring k=5 P=4 L=6 (early exit)", 5, 31_104,
                () => BuildPhasedRing(k: 5, phases: 4, stepsPerPhase: 6, variant: RingVariant.EarlyExit)),
            new Scenario("Ring k=6 P=4 L=5 (early exit)", 6, 62_500,
                () => BuildPhasedRing(k: 6, phases: 4, stepsPerPhase: 5, variant: RingVariant.EarlyExit)),
        };

        Console.WriteLine("| Scenario | k | Product States | Result | New Time (ms) | Legacy Time (ms) | Speedup | New Alloc | Legacy Alloc | Alloc Ratio |");
        Console.WriteLine("| --- | ---: | ---: | :---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        var anyMismatch = false;

        foreach (var scenario in scenarios)
        {
            var newStats = Measure(scenario.Builder, DFA.IsConflicting);
            var legacyStats = Measure(scenario.Builder, RunLegacy);

            if (newStats.Result != legacyStats.Result)
            {
                anyMismatch = true;
                Console.Error.WriteLine($"MISMATCH in '{scenario.Name}': new={newStats.Result}, legacy={legacyStats.Result}");
            }

            var speedup = newStats.MedianMs > 0 ? legacyStats.MedianMs / newStats.MedianMs : 0;
            var allocRatio = newStats.MedianBytes > 0 ? (double)legacyStats.MedianBytes / newStats.MedianBytes : 0;
            var resultStr = newStats.Result == legacyStats.Result
                ? (newStats.Result ? "true" : "false")
                : $"MISMATCH ({newStats.Result}/{legacyStats.Result})";

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1} | {2:N0} | {3} | {4:F2} | {5:F2} | {6:F2}x | {7} | {8} | {9:F1}x |",
                scenario.Name,
                scenario.K,
                scenario.ExpectedProductStates,
                resultStr,
                newStats.MedianMs,
                legacyStats.MedianMs,
                speedup,
                FormatBytes(newStats.MedianBytes),
                FormatBytes(legacyStats.MedianBytes),
                allocRatio));
        }

        if (anyMismatch)
        {
            Console.Error.WriteLine("BENCHMARK FAILED: One or more scenarios had result MISMATCH!");
            return 1;
        }

        return 0;
    }

    private readonly record struct BenchResult(bool Result, double MedianMs, long MedianBytes);

    private static BenchResult Measure(Func<DFA[]> builder, Func<IEnumerable<DFA>, bool> action)
    {
        // Warm up once with fresh inputs.
        var expected = action(builder());

        var times = new double[Iterations];
        var allocs = new long[Iterations];

        for (var i = 0; i < Iterations; i++)
        {
            var inputs = builder();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var beforeBytes = GC.GetTotalAllocatedBytes(precise: true);
            var sw = Stopwatch.StartNew();
            var res = action(inputs);
            sw.Stop();
            var afterBytes = GC.GetTotalAllocatedBytes(precise: true);

            if (res != expected)
                throw new InvalidOperationException($"Non-deterministic result across runs: {res} vs {expected}");

            times[i] = sw.Elapsed.TotalMilliseconds;
            allocs[i] = afterBytes - beforeBytes;
        }

        Array.Sort(times);
        Array.Sort(allocs);
        return new BenchResult(expected, times[Iterations / 2], allocs[Iterations / 2]);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L)
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", bytes / (1024.0 * 1024.0));
        if (bytes >= 1024L)
            return string.Format(CultureInfo.InvariantCulture, "{0:F1} KB", bytes / 1024.0);
        return $"{bytes} B";
    }

    /// <summary>
    /// Neighbor-coupled chain of k components, each with <paramref name="length"/> states.
    /// Adjacent components i and i+1 synchronize on handoff event h_i; other transitions are private.
    /// Exact reachable product size is length^k.
    /// </summary>
    private static DFA[] BuildChain(int k, int length, bool earlyExit)
    {
        var handoffs = new Event[k - 1];
        for (var i = 0; i < k - 1; i++)
            handoffs[i] = new Event($"h_{i}", Controllability.Controllable);

        var dfas = new DFA[k];
        for (var i = 0; i < k; i++)
        {
            var priv = new Event($"p_{i}", Controllability.Controllable);
            var states = new State[length];
            for (var s = 0; s < length; s++)
                states[s] = new State($"ch{i}_s{s}", s == 0 ? Marking.Marked : Marking.Unmarked);

            var transitions = new List<Transition>();
            for (var s = 0; s < length; s++)
            {
                var next = (s + 1) % length;
                Event ev;
                if (i > 0 && s == 0)
                    ev = handoffs[i - 1];
                else if (i < k - 1 && s == length - 1)
                    ev = handoffs[i];
                else
                    ev = priv;

                transitions.Add(new Transition(states[s], ev, states[next]));
            }

            if (earlyExit && i == 0)
            {
                var badEv = new Event("dead_branch", Controllability.Controllable);
                var dead = new State("dead", Marking.Unmarked);
                transitions.Add(new Transition(states[1], badEv, dead));
            }

            dfas[i] = new DFA(transitions, states[0], $"Chain{i}");
        }

        return dfas;
    }

    private enum RingVariant
    {
        Nonconflicting,
        LateConflict,
        EarlyExit
    }

    /// <summary>
    /// Phased ring of k components, each with phases * stepsPerPhase states.
    /// Exact reachable product size is phases * (stepsPerPhase ^ k) (plus dead-end states in EarlyExit).
    /// </summary>
    private static DFA[] BuildPhasedRing(int k, int phases, int stepsPerPhase, RingVariant variant)
    {
        var syncEvents = new Event[phases];
        for (var p = 0; p < phases; p++)
            syncEvents[p] = new Event($"sync_{p}", Controllability.Controllable);

        var dead0 = new Event("dead_0", Controllability.Controllable);
        var dead1 = new Event("dead_1", Controllability.Controllable);

        var dfas = new DFA[k];
        for (var i = 0; i < k; i++)
        {
            var localStep = new Event($"step_{i}", Controllability.Controllable);
            var states = new State[phases, stepsPerPhase];
            for (var p = 0; p < phases; p++)
            {
                for (var s = 0; s < stepsPerPhase; s++)
                    states[p, s] = new State($"r{i}_p{p}_s{s}", (p == 0 && s == 0) ? Marking.Marked : Marking.Unmarked);
            }

            var transitions = new List<Transition>();
            for (var p = 0; p < phases; p++)
            {
                for (var s = 0; s < stepsPerPhase - 1; s++)
                    transitions.Add(new Transition(states[p, s], localStep, states[p, s + 1]));

                var nextPhase = (p + 1) % phases;
                if (variant == RingVariant.LateConflict && p == phases - 1 && (i == 0 || i == 1))
                {
                    if (i == 0)
                    {
                        transitions.Add(new Transition(states[p, stepsPerPhase - 1], dead0, states[0, 0]));
                        transitions.Add(new Transition(states[0, 0], dead1, states[0, 0]));
                    }
                    else
                    {
                        transitions.Add(new Transition(states[p, stepsPerPhase - 1], dead1, states[0, 0]));
                        transitions.Add(new Transition(states[0, 0], dead0, states[0, 0]));
                    }
                }
                else
                {
                    transitions.Add(new Transition(states[p, stepsPerPhase - 1], syncEvents[p], states[nextPhase, 0]));
                }
            }

            if (variant == RingVariant.EarlyExit && i == 0)
            {
                var badEv = new Event("enter_dead", Controllability.Controllable);
                var dead = new State("dead", Marking.Unmarked);
                transitions.Add(new Transition(states[0, 1], badEv, dead));
            }

            dfas[i] = new DFA(transitions, states[0, 0], $"Ring{i}");
        }

        return dfas;
    }
}
