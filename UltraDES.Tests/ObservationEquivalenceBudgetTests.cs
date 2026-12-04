using System.Reflection;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// The compositional conflict check replaces the observation-equivalence quotient by the strong-bisimulation quotient
/// when the saturation would be too large (quadratic in the tau-closures; see KNOWN_BUGS.md, "Fixed"). These tests cover
/// the size estimate, the strong-bisimulation partition and the verdicts on cluster-tool systems, whose many hidden
/// events used to make the saturation take gigabytes.
/// </summary>
[Trait("Area", "CompositionalNonblocking")]
public class ObservationEquivalenceBudgetTests
{
    private static readonly System.Type Algorithms =
        typeof(DFA).Assembly.GetType("UltraDES.Bisimulation.BisimulationAlgorithms", throwOnError: true)!;

    private static bool Exceeds(int n, List<(int, int, int)> transitions, long budget) =>
        (bool)Algorithms.GetMethod("ObservationEquivalenceSaturationExceeds", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { n, transitions, budget })!;

    private static int[] StrongPartition(int n, int events, bool[] marked, List<(int, int, int)> transitions)
    {
        var result = Algorithms.GetMethod("ComputeStrongBisimulationPartitionCore", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { n, events, marked, transitions })!;
        return ((int[], int))result is var (blockOf, _) ? blockOf : throw new System.InvalidOperationException();
    }

    [Fact]
    public void SaturationEstimate_TauChain_IsQuadratic()
    {
        // 0 -tau-> 1 -tau-> ... -tau-> 99: sum of closure sizes is 100*101/2 = 5050.
        var tr = Enumerable.Range(0, 99).Select(i => (i, -1, i + 1)).ToList();
        Assert.True(Exceeds(100, tr, 5049));
        Assert.False(Exceeds(100, tr, 5050));
    }

    [Fact]
    public void SaturationEstimate_CountsWeakObservableMoves()
    {
        // 0 -tau-> 1 -a-> 2 -tau-> 3: eps moves 2+1+2+1 = 6; weak a-moves from 0 and 1 reach {2,3}: 4. Total 10.
        var tr = new List<(int, int, int)> { (0, -1, 1), (1, 0, 2), (2, -1, 3) };
        Assert.True(Exceeds(4, tr, 9));
        Assert.False(Exceeds(4, tr, 10));
    }

    [Fact]
    public void StrongBisimulation_SplitsMarkingAndTreatsTauAsLabel()
    {
        // 0 -tau-> 1 (marked), 2 -a-> 3 (marked), 4 -tau-> 5 (marked): 0 ~ 4 and 1 ~ 3 ~ 5 but 0 !~ 2 (tau is not a).
        var tr = new List<(int, int, int)> { (0, -1, 1), (2, 0, 3), (4, -1, 5) };
        var marked = new[] { false, true, false, true, false, true };
        var b = StrongPartition(6, 1, marked, tr);

        Assert.Equal(b[0], b[4]);
        Assert.Equal(b[1], b[3]);
        Assert.Equal(b[1], b[5]);
        Assert.NotEqual(b[0], b[2]);
        Assert.NotEqual(b[0], b[1]);
    }

    private static List<DFA> ClusterLocalSupervisors(int n, int take)
    {
        Event C(string s) => new(s, Controllability.Controllable);
        Event U(string s) => new(s, Controllability.Uncontrollable);
        var input = C("in"); var output = C("out");
        var ld = Enumerable.Range(0, n).Select(i => C($"ld{i}")).ToArray();
        var dn = Enumerable.Range(0, n).Select(i => U($"dn{i}")).ToArray();
        var ul = Enumerable.Range(0, n).Select(i => C($"ul{i}")).ToArray();
        State r0 = new("R0", Marking.Marked), r1 = new("R1"), r2 = new("R2");
        var rt = new List<Transition> { (r0, input, r1), (r2, output, r0) };
        for (var i = 0; i < n; i++) { rt.Add((r1, ld[i], r0)); rt.Add((r0, ul[i], r2)); }
        var robot = new DFA(rt, r0, "Robot");
        var result = new List<DFA>();
        for (var i = 0; i < take; i++)
        {
            State e = new($"C{i}E", Marking.Marked), p = new($"C{i}P"), d = new($"C{i}D");
            var chamber = new DFA(new Transition[] { (e, ld[i], p), (p, dn[i], d), (d, ul[i], e) }, e, $"C{i}");
            State a = new($"S{i}a", Marking.Marked), b = new($"S{i}b");
            var spec = new DFA(new Transition[] { (a, ld[i], b), (b, ul[i], a) }, a, $"Alt{i}");
            result.Add(DFA.MonolithicSupervisor(new[] { robot, chamber }, new[] { spec }));
        }

        return result;
    }

    [Theory]
    [InlineData(3, 3, true)]
    [InlineData(6, 6, true)]
    [InlineData(8, 8, true)]
    [InlineData(8, 7, false)]
    [InlineData(9, 9, true)]
    public void ClusterTool_LocalSupervisors_VerdictMatchesMonolithic(int n, int take, bool expected)
    {
        var sups = ClusterLocalSupervisors(n, take);

        Assert.Equal(expected, DFA.IsConflicting(sups));
        Assert.Equal(expected, DFA.IsConflictingCompositional(sups, out var largest));
        Assert.True(largest <= 3 << take, $"largest intermediate {largest}");
    }
}
