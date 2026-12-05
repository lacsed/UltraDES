using UltraDES.PetriNets;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Incidence matrix (C = Post − Pre) and siphons/traps (Murata 1989) against direct definitions.</summary>
[Trait("Area", "PetriFixes")]
public class PetriFixTests
{
    private static (PetriNet net, Place[] places, PetriTransition[] transitions) RandomNet(int seed)
    {
        var rng = new Random(seed);
        var places = Enumerable.Range(0, rng.Next(2, 6)).Select(i => new Place($"p{i}")).ToArray();
        var transitions = Enumerable.Range(0, rng.Next(1, 5)).Select(i => new PetriTransition($"t{i}")).ToArray();
        var arcs = new List<Arc>();
        foreach (var p in places)
            foreach (var t in transitions)
            {
                if (rng.NextDouble() < 0.35) arcs.Add(new Arc(p, t, (uint)rng.Next(1, 3)));
                if (rng.NextDouble() < 0.35) arcs.Add(new Arc(t, p, (uint)rng.Next(1, 3)));
            }
        // every node in at least one arc so that it belongs to the net
        foreach (var p in places.Where(p => !arcs.Any(a => a.N1 == p || a.N2 == p)))
            arcs.Add(new Arc(p, transitions[rng.Next(transitions.Length)], 1));
        foreach (var t in transitions.Where(t => !arcs.Any(a => a.N1 == t || a.N2 == t)))
            arcs.Add(new Arc(t, places[rng.Next(places.Length)], 1));
        return (new PetriNet(arcs, $"N{seed}"), places, transitions);
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 40).Select(i => new object[] { 4200 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void IncidenceMatrix_IsPostMinusPre_AndGivesTheStateEquation(int seed)
    {
        var (net, places, transitions) = RandomNet(seed);
        var c = net.IncidenceMatrix(out var pi, out var ti);
        Assert.Equal(net.Places.Count(), c.GetLength(0));
        Assert.Equal(net.Transitions.Count(), c.GetLength(1));
        foreach (var p in net.Places)
            foreach (var t in net.Transitions)
                Assert.Equal((int)net.Weight(t, p) - (int)net.Weight(p, t), c[pi[p], ti[t]]);

        // M' = M + C·e_t for every enabled transition
        var rng = new Random(seed);
        var m0 = new PetriMarking(net.Places.Select(p => (p, (uint)rng.Next(0, 4))));
        foreach (var t in net.EnabledTransitions(m0))
        {
            var m1 = net.Fire(m0, t);
            foreach (var p in net.Places)
                Assert.Equal((long)m0[p]!.Value + c[pi[p], ti[t]], (long)m1[p]!.Value);
        }
    }

    [Theory, MemberData(nameof(Seeds))]
    public void SiphonsAndTraps_MatchDefinitionOnEverySubset(int seed)
    {
        var (net, _, _) = RandomNet(seed);
        var places = net.Places.ToArray();
        HashSet<PetriTransition> Pre(IEnumerable<Place> s) =>   // •S: transitions with an arc into S
            new(net.Transitions.Where(t => s.Any(p => net.Weight(t, p) > 0)));
        HashSet<PetriTransition> Post(IEnumerable<Place> s) =>  // S•: transitions with an arc out of S
            new(net.Transitions.Where(t => s.Any(p => net.Weight(p, t) > 0)));

        for (var mask = 1; mask < 1 << places.Length; mask++)
        {
            var s = places.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            Assert.Equal(Pre(s).IsSubsetOf(Post(s)), net.IsSiphon(s));
            Assert.Equal(Post(s).IsSubsetOf(Pre(s)), net.IsTrap(s));
        }
    }

    [Fact]
    public void Siphon_EmptiedStaysEmpty_Trap_MarkedStaysMarked()
    {
        // p1 -t1-> p2 -t2-> p1 plus a source transition t0 -> p3 and p3 -t3-> (sink).
        // {p3}: •S = {t0} ⊄ S• = {t3}: not a siphon; S• = {t3} ⊄ •S: not a trap.
        // {p1,p2}: siphon and trap. A sink place q (only inputs): {q} is a trap and not a siphon.
        var p1 = new Place("p1"); var p2 = new Place("p2"); var p3 = new Place("p3"); var q = new Place("q");
        var t0 = new PetriTransition("t0"); var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var t3 = new PetriTransition("t3");
        var net = new PetriNet(new[]
        {
            new Arc(p1, t1), new Arc(t1, p2), new Arc(p2, t2), new Arc(t2, p1),
            new Arc(t0, p3), new Arc(p3, t3), new Arc(t1, q)
        }, "N");
        Assert.True(net.IsSiphon(new[] { p1, p2 }));
        Assert.True(net.IsTrap(new[] { p1, p2 }));
        Assert.False(net.IsSiphon(new[] { p3 }));
        Assert.False(net.IsTrap(new[] { p3 }));
        Assert.True(net.IsTrap(new[] { q }));
        Assert.False(net.IsSiphon(new[] { q }));
        // {p1,p2,q}: •S = {t1, t2} ⊆ S• = {t1, t2}: siphon (t1 feeds q but also takes from p1).
        Assert.True(net.IsSiphon(new[] { p1, p2, q }));
    }
}
