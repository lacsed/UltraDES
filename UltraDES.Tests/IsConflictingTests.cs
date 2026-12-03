using System.Reflection;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

public class IsConflictingTests
{
    private static readonly MethodInfo LegacyIsConflictingMethod =
        typeof(DFA).GetMethod("IsConflictingFullComposition", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("Could not find private static IsConflictingFullComposition via reflection.");

    /// <summary>
    /// Oracle (A): legacy full-composition implementation invoked via reflection.
    /// Caller MUST pass freshly constructed DFA instances because the legacy method mutates inputs.
    /// </summary>
    private static bool OracleLegacy(IEnumerable<DFA> freshSupervisors)
    {
        try
        {
            return (bool)LegacyIsConflictingMethod.Invoke(null, new object[] { freshSupervisors })!;
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// Oracle (B): completely independent explicit synchronous-product nonblocking check
    /// built purely from each DFA's public API (InitialState, Events, Transitions, States/IsMarked).
    /// </summary>
    private static bool OracleExplicit(IReadOnlyList<DFA> supervisors) =>
        OracleExplicitDetailed(supervisors).IsConflicting;

    private static (bool IsConflicting, bool HasReachableMarked) OracleExplicitDetailed(IReadOnlyList<DFA> supervisors)
    {
        var k = supervisors.Count;
        var alphabets = new HashSet<AbstractEvent>[k];
        var trans = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>[k];
        var unionEvents = new HashSet<AbstractEvent>();

        for (var i = 0; i < k; i++)
        {
            var g = supervisors[i];
            if (g.Size == 0 || g.InitialState == null)
                return (true, false);

            alphabets[i] = new HashSet<AbstractEvent>(g.Events);
            unionEvents.UnionWith(alphabets[i]);

            var map = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>();
            foreach (var s in g.States)
                map[s] = new Dictionary<AbstractEvent, AbstractState>();

            foreach (var t in g.Transitions)
            {
                if (!map.TryGetValue(t.Origin, out var outgoing))
                {
                    outgoing = new Dictionary<AbstractEvent, AbstractState>();
                    map[t.Origin] = outgoing;
                }

                outgoing[t.Trigger] = t.Destination;
            }

            trans[i] = map;
        }

        var allEvents = unionEvents.ToArray();
        var comparer = new StateTupleComparer();

        var init = new AbstractState[k];
        for (var i = 0; i < k; i++)
            init[i] = supervisors[i].InitialState;

        var tupleToId = new Dictionary<AbstractState[], int>(comparer) { { init, 0 } };
        var idToTuple = new List<AbstractState[]> { init };
        var reverseAdj = new List<List<int>> { new() };
        var marked = new List<int>();
        if (init.All(s => s.IsMarked))
            marked.Add(0);

        var queue = new Queue<int>();
        queue.Enqueue(0);

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            var cur = idToTuple[u];

            foreach (var e in allEvents)
            {
                var enabled = true;
                var next = new AbstractState[k];
                for (var i = 0; i < k; i++)
                {
                    if (!alphabets[i].Contains(e))
                    {
                        next[i] = cur[i];
                    }
                    else if (trans[i].TryGetValue(cur[i], out var outgoing) && outgoing.TryGetValue(e, out var dest))
                    {
                        next[i] = dest;
                    }
                    else
                    {
                        enabled = false;
                        break;
                    }
                }

                if (!enabled)
                    continue;

                if (!tupleToId.TryGetValue(next, out var v))
                {
                    v = idToTuple.Count;
                    tupleToId.Add(next, v);
                    idToTuple.Add(next);
                    reverseAdj.Add(new List<int>());
                    if (next.All(s => s.IsMarked))
                        marked.Add(v);
                    queue.Enqueue(v);
                }

                reverseAdj[v].Add(u);
            }
        }

        if (marked.Count == 0)
            return (true, false);

        var coreachable = new bool[idToTuple.Count];
        var backQueue = new Queue<int>();
        foreach (var m in marked)
        {
            coreachable[m] = true;
            backQueue.Enqueue(m);
        }

        var visitedCount = marked.Count;
        while (backQueue.Count > 0)
        {
            var v = backQueue.Dequeue();
            foreach (var u in reverseAdj[v])
            {
                if (!coreachable[u])
                {
                    coreachable[u] = true;
                    visitedCount++;
                    backQueue.Enqueue(u);
                }
            }
        }

        return (visitedCount < idToTuple.Count, true);
    }

    /// <summary>
    /// Cross-check oracle via public ParallelComposition + AccessiblePart + Trim.
    /// Caller MUST pass freshly constructed DFA instances.
    /// </summary>
    private static bool OraclePublicComposition(IEnumerable<DFA> freshSupervisors)
    {
        var comp = DFA.ParallelComposition(freshSupervisors);
        var acc = comp.AccessiblePart;
        return acc.Trim.Size != acc.Size;
    }

    private sealed class StateTupleComparer : IEqualityComparer<AbstractState[]>
    {
        public bool Equals(AbstractState[]? x, AbstractState[]? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
            {
                if (x[i] != y[i]) return false;
            }

            return true;
        }

        public int GetHashCode(AbstractState[] obj)
        {
            var hc = new HashCode();
            for (var i = 0; i < obj.Length; i++)
                hc.Add(obj[i]);
            return hc.ToHashCode();
        }
    }

    private static void AssertAllOraclesAgree(Func<DFA[]> factory, bool? expected = null)
    {
        var inputsForNew = factory();
        var actual = DFA.IsConflicting(inputsForNew);
        var explicitOracle = OracleExplicit(inputsForNew);
        var legacyOracle = OracleLegacy(factory());
        var pubCompOracle = OraclePublicComposition(factory());

        Assert.Equal(explicitOracle, actual);
        Assert.Equal(legacyOracle, actual);
        Assert.Equal(pubCompOracle, actual);
        if (expected.HasValue)
            Assert.Equal(expected.Value, actual);
    }

    // -----------------------------------------------------------------------
    // 1. Classic small examples
    // -----------------------------------------------------------------------

    [Fact]
    public void NonconflictingPair_ReturnsFalse()
    {
        DFA[] Build()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Uncontrollable);
            var s0 = new State("s0", Marking.Marked);
            var s1 = new State("s1", Marking.Unmarked);
            var t0 = new State("t0", Marking.Marked);
            var t1 = new State("t1", Marking.Unmarked);

            var g1 = new DFA(new Transition[] { (s0, a, s1), (s1, b, s0) }, s0, "G1");
            var g2 = new DFA(new Transition[] { (t0, a, t1), (t1, b, t0) }, t0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(Build, expected: false);
    }

    [Fact]
    public void SynchronizationDeadlock_EachIndividuallyNonblocking_ReturnsTrue()
    {
        // G1: q0 --a--> q1 --b--> q0 (marked: q0)
        // G2: r0 --b--> r1 --a--> r0 (marked: r0)
        // Individually both are nonblocking, but wait — (q0, r0) IS marked!
        // Make initial states unmarked so (q0, r0) deadlocks without reaching a marked tuple:
        // G1: q0(U) --a--> q1(M) --b--> q0(U)
        // G2: r0(U) --b--> r1(M) --a--> r0(U)
        // Initial tuple (q0, r0) is unmarked and neither a nor b is enabled -> deadlock -> conflicting!
        DFA[] Build()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Controllable);
            var q0 = new State("q0", Marking.Unmarked);
            var q1 = new State("q1", Marking.Marked);
            var r0 = new State("r0", Marking.Unmarked);
            var r1 = new State("r1", Marking.Marked);

            var g1 = new DFA(new Transition[] { (q0, a, q1), (q1, b, q0) }, q0, "G1");
            var g2 = new DFA(new Transition[] { (r0, b, r1), (r1, a, r0) }, r0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(Build, expected: true);
    }

    [Fact]
    public void SynchronizationDeadlockAfterSharedPrefix_ReturnsTrue()
    {
        // Both start marked at 0, fire shared event c to unmarked state 1,
        // then G1 requires a then b while G2 requires b then a -> deadlock at (1, 1).
        DFA[] Build()
        {
            var c = new Event("c", Controllability.Controllable);
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Controllable);
            var q0 = new State("q0", Marking.Marked);
            var q1 = new State("q1", Marking.Unmarked);
            var q2 = new State("q2", Marking.Unmarked);
            var r0 = new State("r0", Marking.Marked);
            var r1 = new State("r1", Marking.Unmarked);
            var r2 = new State("r2", Marking.Unmarked);

            var g1 = new DFA(new Transition[] { (q0, c, q1), (q1, a, q2), (q2, b, q0) }, q0, "G1");
            var g2 = new DFA(new Transition[] { (r0, c, r1), (r1, b, r2), (r2, a, r0) }, r0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(Build, expected: true);
    }

    [Fact]
    public void SmallFactory_NonconflictingAndConflictingVariants()
    {
        // Two machines M1, M2 and a 1-slot buffer B between them:
        // M1: idle(M) --a1--> work(U) --b1--> idle(M)
        // M2: idle(M) --a2--> work(U) --b2--> idle(M)
        // B:  empty(M) --b1--> full(U) --a2--> empty(M)
        DFA[] BuildNonconflicting()
        {
            var a1 = new Event("a1", Controllability.Controllable);
            var b1 = new Event("b1", Controllability.Uncontrollable);
            var a2 = new Event("a2", Controllability.Controllable);
            var b2 = new Event("b2", Controllability.Uncontrollable);

            var m1i = new State("m1_i", Marking.Marked);
            var m1w = new State("m1_w", Marking.Unmarked);
            var m2i = new State("m2_i", Marking.Marked);
            var m2w = new State("m2_w", Marking.Unmarked);
            var be = new State("b_e", Marking.Marked);
            var bf = new State("b_f", Marking.Unmarked);

            var m1 = new DFA(new Transition[] { (m1i, a1, m1w), (m1w, b1, m1i) }, m1i, "M1");
            var m2 = new DFA(new Transition[] { (m2i, a2, m2w), (m2w, b2, m2i) }, m2i, "M2");
            var buf = new DFA(new Transition[] { (be, b1, bf), (bf, a2, be) }, be, "B");
            return new[] { m1, m2, buf };
        }

        AssertAllOraclesAgree(BuildNonconflicting, expected: false);

        // Conflicting variant: add a second spec S2 enforcing alternation a2 before a1 after the first cycle,
        // or a second buffer B2 that requires b2 before a1 once a1 fires -> when M1 starts and fills B,
        // M2 starts and B2 requires b2 before a1, while another spec blocks b2 until b1 -> deadlock!
        DFA[] BuildConflicting()
        {
            var a1 = new Event("a1", Controllability.Controllable);
            var b1 = new Event("b1", Controllability.Uncontrollable);
            var a2 = new Event("a2", Controllability.Controllable);
            var b2 = new Event("b2", Controllability.Uncontrollable);

            var m1i = new State("m1_i", Marking.Marked);
            var m1w = new State("m1_w", Marking.Unmarked);
            var m2i = new State("m2_i", Marking.Marked);
            var m2w = new State("m2_w", Marking.Unmarked);
            var be = new State("b_e", Marking.Marked);
            var bf = new State("b_f", Marking.Unmarked);
            // S_bad allows a1 then requires b2 before b1, but b2 cannot happen before b1 fills B!
            var s0 = new State("s0", Marking.Marked);
            var s1 = new State("s1", Marking.Unmarked);
            var s2 = new State("s2", Marking.Unmarked);

            var m1 = new DFA(new Transition[] { (m1i, a1, m1w), (m1w, b1, m1i) }, m1i, "M1");
            var m2 = new DFA(new Transition[] { (m2i, a2, m2w), (m2w, b2, m2i) }, m2i, "M2");
            var buf = new DFA(new Transition[] { (be, b1, bf), (bf, a2, be) }, be, "B");
            var spec = new DFA(new Transition[] { (s0, a1, s1), (s1, b2, s2), (s2, b1, s0) }, s0, "S_bad");
            return new[] { m1, m2, buf, spec };
        }

        AssertAllOraclesAgree(BuildConflicting, expected: true);
    }

    [Fact]
    public void SupervisorWithUnmarkedDeadEnd_ReturnsTrue()
    {
        DFA[] Build()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Controllable);
            var q0 = new State("q0", Marking.Marked);
            var q1 = new State("q1", Marking.Unmarked); // dead end
            var r0 = new State("r0", Marking.Marked);

            var g1 = new DFA(new Transition[] { (q0, a, q0), (q0, b, q1) }, q0, "G1");
            var g2 = new DFA(new Transition[] { (r0, a, r0), (r0, b, r0) }, r0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(Build, expected: true);
    }

    [Fact]
    public void ComponentWithNoMarkedState_ReturnsTrue()
    {
        // Case 1: second component has no marked state (legacy handles this only when first has 1 marked state).
        DFA[] BuildLastUnmarked()
        {
            var a = new Event("a", Controllability.Controllable);
            var q0 = new State("q0", Marking.Marked);
            var r0 = new State("r0", Marking.Unmarked);
            var r1 = new State("r1", Marking.Unmarked);

            var g1 = new DFA(new Transition[] { (q0, a, q0) }, q0, "G1");
            var g2 = new DFA(new Transition[] { (r0, a, r1), (r1, a, r0) }, r0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(BuildLastUnmarked, expected: true);

        // Case 2: first component has no marked state (legacy RemoveBlockingStates throws
        // ArgumentOutOfRangeException when markedStates[0] is empty and markedStates[1] is non-empty,
        // whereas our on-the-fly checker and the explicit oracle cleanly return true).
        var aEv = new Event("a", Controllability.Controllable);
        var u0 = new State("u0", Marking.Unmarked);
        var u1 = new State("u1", Marking.Unmarked);
        var m0 = new State("m0", Marking.Marked);
        var firstUnmarked = new[]
        {
            new DFA(new Transition[] { (u0, aEv, u1), (u1, aEv, u0) }, u0, "UnmarkedFirst"),
            new DFA(new Transition[] { (m0, aEv, m0) }, m0, "MarkedSecond")
        };

        Assert.True(DFA.IsConflicting(firstUnmarked));
        Assert.True(OracleExplicit(firstUnmarked));
    }

    [Fact]
    public void InitialStateNotCoaccessibleLocally_ReturnsTrue()
    {
        // G2 has a marked state r2, but r2 is unreachable from r0 (so G2 passes "has marked state"
        // and triggers early exit (b): initial state not locally coaccessible).
        DFA[] Build()
        {
            var a = new Event("a", Controllability.Controllable);
            var q0 = new State("q0", Marking.Marked);
            var r0 = new State("r0", Marking.Unmarked);
            var r1 = new State("r1", Marking.Unmarked);
            var r2 = new State("r2", Marking.Marked);

            var g1 = new DFA(new Transition[] { (q0, a, q0) }, q0, "G1");
            var g2 = new DFA(new Transition[] { (r0, a, r1), (r1, a, r0), (r2, a, r2) }, r0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(Build, expected: true);
    }

    [Fact]
    public void LivelockInProduct_CycleWithoutReachableMarkedState_ReturnsTrue()
    {
        // Each component is individually nonblocking (from state 1 each can reach marked 0 via c/d),
        // but in the product, after firing a -> (1, 1), only b-loop exists while c and d are mutually blocked!
        DFA[] Build()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Controllable);
            var c = new Event("c", Controllability.Controllable);
            var d = new Event("d", Controllability.Controllable);

            var q0 = new State("q0", Marking.Marked);
            var q1 = new State("q1", Marking.Unmarked);
            var q2 = new State("q2", Marking.Unmarked);
            var r0 = new State("r0", Marking.Marked);
            var r1 = new State("r1", Marking.Unmarked);
            var r2 = new State("r2", Marking.Unmarked);

            // G1: q0 --a--> q1 --b--> q2 --b--> q1; q1 --c--> q0; q0 --d--> q0 (so d is in alphabet of G1 but disabled at q1,q2)
            var g1 = new DFA(new Transition[] { (q0, a, q1), (q1, b, q2), (q2, b, q1), (q1, c, q0), (q0, d, q0) }, q0, "G1");
            // G2: r0 --a--> r1 --b--> r2 --b--> r1; r1 --d--> r0; r0 --c--> r0 (so c is in alphabet of G2 but disabled at r1,r2)
            var g2 = new DFA(new Transition[] { (r0, a, r1), (r1, b, r2), (r2, b, r1), (r1, d, r0), (r0, c, r0) }, r0, "G2");
            return new[] { g1, g2 };
        }

        AssertAllOraclesAgree(Build, expected: true);
    }

    [Fact]
    public void SharedEventsWithDifferentAlphabetsAndPrivateEvents_ReturnsFalse()
    {
        // G1 has {p1, s}, G2 has {p2, s, t}, G3 has {p3, t}.
        // Private events p1, p2, p3 move independently; s synchronizes G1 & G2; t synchronizes G2 & G3.
        DFA[] Build()
        {
            var p1 = new Event("p1", Controllability.Controllable);
            var p2 = new Event("p2", Controllability.Controllable);
            var p3 = new Event("p3", Controllability.Controllable);
            var s = new Event("s", Controllability.Controllable);
            var t = new Event("t", Controllability.Controllable);

            var a0 = new State("a0", Marking.Marked);
            var a1 = new State("a1", Marking.Unmarked);
            var b0 = new State("b0", Marking.Marked);
            var b1 = new State("b1", Marking.Unmarked);
            var b2 = new State("b2", Marking.Unmarked);
            var c0 = new State("c0", Marking.Marked);
            var c1 = new State("c1", Marking.Unmarked);

            var g1 = new DFA(new Transition[] { (a0, p1, a1), (a1, s, a0) }, a0, "G1");
            var g2 = new DFA(new Transition[] { (b0, s, b1), (b1, p2, b2), (b2, t, b0) }, b0, "G2");
            var g3 = new DFA(new Transition[] { (c0, p3, c1), (c1, t, c0) }, c0, "G3");
            return new[] { g1, g2, g3 };
        }

        AssertAllOraclesAgree(Build, expected: false);
    }

    [Fact]
    public void SingleStateNoTransitions_MarkedAndUnmarked()
    {
        DFA[] BuildMarked()
        {
            var q0 = new State("q0", Marking.Marked);
            var r0 = new State("r0", Marking.Marked);
            return new[]
            {
                new DFA(Array.Empty<Transition>(), q0, "G1"),
                new DFA(Array.Empty<Transition>(), r0, "G2")
            };
        }

        AssertAllOraclesAgree(BuildMarked, expected: false);

        DFA[] BuildUnmarked()
        {
            var q0 = new State("q0", Marking.Marked);
            var r0 = new State("r0", Marking.Unmarked);
            return new[]
            {
                new DFA(Array.Empty<Transition>(), q0, "G1"),
                new DFA(Array.Empty<Transition>(), r0, "G2")
            };
        }

        AssertAllOraclesAgree(BuildUnmarked, expected: true);
    }

    // -----------------------------------------------------------------------
    // 2. Single supervisor cases
    // -----------------------------------------------------------------------

    [Fact]
    public void SingleSupervisor_AccessibleNonblockingAndBlocking_AgreeWithOracles()
    {
        DFA[] BuildNonblocking()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Uncontrollable);
            var q0 = new State("q0", Marking.Marked);
            var q1 = new State("q1", Marking.Unmarked);
            return new[] { new DFA(new Transition[] { (q0, a, q1), (q1, b, q0) }, q0, "SingleOk") };
        }

        AssertAllOraclesAgree(BuildNonblocking, expected: false);

        DFA[] BuildBlocking()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Uncontrollable);
            var q0 = new State("q0", Marking.Marked);
            var q1 = new State("q1", Marking.Unmarked);
            var q2 = new State("q2", Marking.Unmarked);
            return new[] { new DFA(new Transition[] { (q0, a, q1), (q1, b, q2) }, q0, "SingleBlock") };
        }

        AssertAllOraclesAgree(BuildBlocking, expected: true);
    }

    [Fact]
    public void SingleSupervisor_InaccessibleBlockingState_IgnoredByAccessiblePartSemantics()
    {
        // Deliberate difference from legacy: q_dead is unreachable from q0.
        // Accessible part {q0} is nonblocking, so new IsConflicting returns false (matching OracleExplicit & Trim).
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var qDead1 = new State("q_dead1", Marking.Unmarked);
        var qDead2 = new State("q_dead2", Marking.Unmarked);

        var g = new DFA(new Transition[] { (q0, a, q0), (qDead1, b, qDead2) }, q0, "SingleWithUnreachable");
        var actual = DFA.IsConflicting(new[] { g });
        Assert.False(actual);
        Assert.Equal(OracleExplicit(new[] { g }), actual);
        Assert.Equal(3, g.Size); // Input was NOT mutated.
    }

    // -----------------------------------------------------------------------
    // 3. Argument validation
    // -----------------------------------------------------------------------

    [Fact]
    public void EmptyAndNullArguments_ThrowExpectedExceptions()
    {
        Assert.Throws<ArgumentNullException>(() => DFA.IsConflicting(null!));
        Assert.Throws<InvalidOperationException>(() => DFA.IsConflicting(Array.Empty<DFA>()));

        var q0 = new State("q0", Marking.Marked);
        var g = new DFA(Array.Empty<Transition>(), q0, "G");
        Assert.Throws<ArgumentNullException>(() => DFA.IsConflicting(new DFA[] { g, null! }));
    }

    // -----------------------------------------------------------------------
    // 4. Inputs are not mutated
    // -----------------------------------------------------------------------

    [Fact]
    public void InputsAreNotMutated_SingleMultiAndFilteredDfas()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var r0 = new State("r0", Marking.Marked);
        var r1 = new State("r1", Marking.Unmarked);
        var r2 = new State("r2", Marking.Unmarked);

        var g1 = new DFA(new Transition[] { (q0, a, q1), (q1, b, q0), (q1, c, q2) }, q0, "G1");
        var g2 = new DFA(new Transition[] { (r0, a, r1), (r1, b, r0), (r2, c, r2) }, r0, "G2");
        // AccessiblePart produces a DFA with _validStates != null.
        var g3 = g2.AccessiblePart;
        // ParallelComposition produces a multi-component DFA with _validStates != null.
        var g4 = DFA.ParallelComposition(g1.Clone(), g2.Clone());

        static (long size, int stateCount, int transCount, AbstractEvent[] events) Snapshot(DFA d) =>
            (d.Size, d.States.Count(), d.Transitions.Count(), d.Events.ToArray());

        var inputs = new[] { g1, g2, g3, g4 };
        var before = inputs.Select(Snapshot).ToArray();

        // Single-supervisor calls
        _ = DFA.IsConflicting(new[] { g1 });
        _ = DFA.IsConflicting(new[] { g2 });
        _ = DFA.IsConflicting(new[] { g3 });
        _ = DFA.IsConflicting(new[] { g4 });

        // Multi-supervisor calls
        _ = DFA.IsConflicting(new[] { g1, g2 });
        _ = DFA.IsConflicting(new[] { g1, g3 });
        _ = DFA.IsConflicting(new[] { g3, g4 });

        var after = inputs.Select(Snapshot).ToArray();
        for (var i = 0; i < inputs.Length; i++)
        {
            Assert.Equal(before[i].size, after[i].size);
            Assert.Equal(before[i].stateCount, after[i].stateCount);
            Assert.Equal(before[i].transCount, after[i].transCount);
            Assert.Equal(before[i].events, after[i].events);
        }
    }

    [Fact]
    public void MultiComponentAndFilteredInputs_AgreeWithOracles()
    {
        // Exercises the fallback flattening path (_statesList.Count > 1 and/or _validStates != null),
        // including DFAs produced by MonolithicSupervisor (as called by LocalModularSupervisor).
        DFA[] BuildFromComposed()
        {
            var a = new Event("a", Controllability.Controllable);
            var b = new Event("b", Controllability.Uncontrollable);
            var c = new Event("c", Controllability.Controllable);
            var d = new Event("d", Controllability.Uncontrollable);

            var p0 = new State("p0", Marking.Marked);
            var p1 = new State("p1", Marking.Unmarked);
            var m1 = new DFA(new Transition[] { (p0, a, p1), (p1, b, p0) }, p0, "M1");

            var q0 = new State("q0", Marking.Marked);
            var q1 = new State("q1", Marking.Unmarked);
            var m2 = new DFA(new Transition[] { (q0, c, q1), (q1, d, q0) }, q0, "M2");

            var b0 = new State("b0", Marking.Marked);
            var b1 = new State("b1", Marking.Unmarked);
            var buf = new DFA(new Transition[] { (b0, b, b1), (b1, c, b0) }, b0, "Buf");

            var sup1 = DFA.MonolithicSupervisor(new[] { m1.Clone(), m2.Clone() }, new[] { buf.Clone() });
            var sup2 = m1.Clone().ParallelCompositionWith(m2.Clone());
            return new[] { sup1, sup2 };
        }

        AssertAllOraclesAgree(BuildFromComposed, expected: false);
    }

    // -----------------------------------------------------------------------
    // 5. Randomized differential test (>= 300 deterministic seeds)
    // -----------------------------------------------------------------------

    private static DFA[] BuildRandomInstance(int seed)
    {
        var rng = new Random(seed);
        var k = rng.Next(2, 5); // 2..4 DFAs
        var poolSize = rng.Next(3, 8); // 3..7 events in shared pool
        var eventPool = new AbstractEvent[poolSize];
        for (var e = 0; e < poolSize; e++)
            eventPool[e] = new Event($"e{e}", e % 2 == 0 ? Controllability.Controllable : Controllability.Uncontrollable);

        var dfas = new DFA[k];
        // Bias some seeds to have higher transition density and markings so we get plenty of nonconflicting cases.
        var denseMode = (seed % 3) != 0;

        for (var i = 0; i < k; i++)
        {
            var nStates = rng.Next(3, 8); // 3..7 states
            var allUnmarked = !denseMode && rng.Next(20) == 0;
            var states = new AbstractState[nStates];
            for (var s = 0; s < nStates; s++)
            {
                bool marked;
                if (allUnmarked)
                    marked = false;
                else if (denseMode)
                    marked = s == 0 || rng.NextDouble() < 0.35;
                else
                    marked = rng.NextDouble() < 0.3;

                states[s] = new State($"g{i}_s{s}", marked ? Marking.Marked : Marking.Unmarked);
            }

            // Pick a subset of 2..min(6, poolSize) events for this DFA's alphabet.
            var alphaSize = rng.Next(2, Math.Min(6, poolSize) + 1);
            var perm = Enumerable.Range(0, poolSize).OrderBy(_ => rng.Next()).Take(alphaSize).ToArray();
            var transitions = new List<Transition>();
            var used = new HashSet<(int s, int e)>();

            // Ensure each alphabet event is used at least once so Events == chosen alphabet (and >= 1 transition).
            foreach (var evIdx in perm)
            {
                var orig = rng.Next(nStates);
                var dest = rng.Next(nStates);
                if (used.Add((orig, evIdx)))
                    transitions.Add(new Transition(states[orig], eventPool[evIdx], states[dest]));
            }

            // In denseMode, add a cycle through states to make nonblocking cases frequent.
            if (denseMode)
            {
                for (var s = 0; s < nStates; s++)
                {
                    var evIdx = perm[rng.Next(alphaSize)];
                    if (used.Add((s, evIdx)))
                        transitions.Add(new Transition(states[s], eventPool[evIdx], states[(s + 1) % nStates]));
                }
            }

            // Add additional random transitions.
            var density = denseMode ? 0.55 : 0.35;
            for (var s = 0; s < nStates; s++)
            {
                foreach (var evIdx in perm)
                {
                    if (rng.NextDouble() < density && used.Add((s, evIdx)))
                    {
                        var dest = rng.Next(nStates);
                        transitions.Add(new Transition(states[s], eventPool[evIdx], states[dest]));
                    }
                }
            }

            dfas[i] = new DFA(transitions, states[0], $"R{i}_{seed}");
        }

        return dfas;
    }

    [Fact]
    public void RandomizedDifferentialTest_AgreesWithLegacyAndExplicitOracles()
    {
        const int numCases = 350;
        var conflictingCount = 0;
        var nonconflictingCount = 0;
        var legacyCheckedCount = 0;
        var allUnmarkedComponentCases = 0;

        for (var seed = 1000; seed < 1000 + numCases; seed++)
        {
            var inputsNew = BuildRandomInstance(seed);
            var actual = DFA.IsConflicting(inputsNew);
            var (explicitRes, explicitHasMarked) = OracleExplicitDetailed(inputsNew);

            Assert.True(actual == explicitRes,
                $"Seed {seed}: new={actual} != explicitOracle={explicitRes}");

            if (inputsNew.Any(g => !g.MarkedStates.Any()))
                allUnmarkedComponentCases++;

            // Legacy RemoveBlockingStates has a pre-existing bug (ArgumentOutOfRangeException)
            // when any component (or an intermediate pairwise ParallelComposition) has 0 marked states
            // while a later component has >= 1 marked state. That can only occur when the full product
            // has no reachable marked state (so conflict == true).
            try
            {
                var legacyRes = OracleLegacy(BuildRandomInstance(seed));
                Assert.True(actual == legacyRes,
                    $"Seed {seed}: new={actual} != legacyOracle={legacyRes}");
                legacyCheckedCount++;

                // Also cross-check public ParallelComposition on a subset so the test stays very fast.
                if (seed % 5 == 0)
                {
                    var pubCompRes = OraclePublicComposition(BuildRandomInstance(seed));
                    Assert.True(actual == pubCompRes,
                        $"Seed {seed}: new={actual} != publicCompositionOracle={pubCompRes}");
                }
            }
            catch (ArgumentOutOfRangeException ex) when (ex.StackTrace?.Contains("RemoveBlockingStates") == true)
            {
                Assert.False(explicitHasMarked,
                    $"Seed {seed}: legacy RemoveBlockingStates threw unexpectedly despite reachable marked state.");
                Assert.True(actual,
                    $"Seed {seed}: expected true when no marked state is reachable.");
            }

            if (actual) conflictingCount++;
            else nonconflictingCount++;
        }

        Assert.True(allUnmarkedComponentCases >= 5, $"Expected >= 5 all-unmarked component cases, got {allUnmarkedComponentCases}");
        Assert.True(legacyCheckedCount >= 250, $"Expected >= 250 legacy-checked cases, got {legacyCheckedCount}");
        Assert.True(conflictingCount >= 20, $"Expected >= 20 conflicting cases, got {conflictingCount}");
        Assert.True(nonconflictingCount >= 20, $"Expected >= 20 nonconflicting cases, got {nonconflictingCount}");
    }

    // -----------------------------------------------------------------------
    // 6. Larger ring/phase-coupled case (~10^5 states): nonconflicting & conflicting
    // -----------------------------------------------------------------------

    /// <summary>
    /// Builds k components of (phases * stepsPerPhase) states each.
    /// Within each phase p, component i steps 0 -> 1 -> ... -> stepsPerPhase-1 via private event a_i
    /// (and can also cycle back to 0 in non-deadlock mode via r_i? No: wait at stepsPerPhase-1 for
    /// synchronized phase advance sync_p shared by all k components).
    /// Reachable product size is phases * (stepsPerPhase ^ k).
    /// With k = 6, phases = 3, stepsPerPhase = 6: 18 states/component, product = 3 * 6^6 = 139,968 states.
    /// With k = 6, phases = 4, stepsPerPhase = 5: 20 states/component, product = 4 * 5^6 = 62,500 states.
    /// </summary>
    private static DFA[] BuildPhasedRing(int k, int phases, int stepsPerPhase, bool lateConflict)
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
                {
                    var marking = (p == 0 && s == 0) ? Marking.Marked : Marking.Unmarked;
                    states[p, s] = new State($"c{i}_p{p}_s{s}", marking);
                }
            }

            var transitions = new List<Transition>();
            for (var p = 0; p < phases; p++)
            {
                for (var s = 0; s < stepsPerPhase - 1; s++)
                    transitions.Add(new Transition(states[p, s], localStep, states[p, s + 1]));

                var nextPhase = (p + 1) % phases;
                if (lateConflict && p == phases - 1 && (i == 0 || i == 1))
                {
                    // Component 0 offers dead_0 at the end of the last phase and puts dead_1 on (0,0),
                    // while Component 1 offers dead_1 at the end of the last phase and puts dead_0 on (0,0).
                    // Both components remain individually coaccessible, so local early-exit cannot trigger,
                    // yet the product deadlocks at phase (phases-1) when all reach stepsPerPhase-1!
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

            dfas[i] = new DFA(transitions, states[0, 0], $"RingComp{i}");
        }

        return dfas;
    }

    [Fact]
    public void LargePhasedRing_6Components20States_Nonconflicting_AgreesWithLegacy()
    {
        // k = 6, phases = 4, stepsPerPhase = 5 => 20 states per component, product = 4 * 5^6 = 62,500 states.
        DFA[] Build() => BuildPhasedRing(k: 6, phases: 4, stepsPerPhase: 5, lateConflict: false);

        var actual = DFA.IsConflicting(Build());
        var legacy = OracleLegacy(Build());

        Assert.False(actual);
        Assert.Equal(legacy, actual);
    }

    [Fact]
    public void LargePhasedRing_6Components20States_Conflicting_AgreesWithLegacy()
    {
        // k = 6, phases = 4, stepsPerPhase = 5 => 20 states per component, product = 4 * 5^6 = 62,500 states.
        // Late conflict in final phase; every component is individually nonblocking.
        DFA[] Build() => BuildPhasedRing(k: 6, phases: 4, stepsPerPhase: 5, lateConflict: true);

        var actual = DFA.IsConflicting(Build());
        var legacy = OracleLegacy(Build());

        Assert.True(actual);
        Assert.Equal(legacy, actual);
    }

    // -----------------------------------------------------------------------
    // 7. Early-exit sanity on astronomically large product
    // -----------------------------------------------------------------------

    [Fact]
    public void EarlyExit_HugeProductWithReachableLocalDeadEnd_ReturnsTrueImmediately()
    {
        // 10 independent components of 20 states each => full product would have 20^10 (~10^13) states,
        // impossible to materialize. Component 0 has a reachable unmarked dead-end 2 steps from initial state.
        // On-the-fly BFS discovers it immediately via local coaccessibility early exit!
        const int k = 10;
        const int n = 20;
        var dfas = new DFA[k];

        for (var i = 0; i < k; i++)
        {
            var step = new Event($"ev_{i}", Controllability.Controllable);
            var states = new State[n];
            for (var s = 0; s < n; s++)
                states[s] = new State($"c{i}_s{s}", s == 0 ? Marking.Marked : Marking.Unmarked);

            var trans = new List<Transition>();
            for (var s = 0; s < n; s++)
                trans.Add(new Transition(states[s], step, states[(s + 1) % n]));

            if (i == 0)
            {
                var badEv = new Event("enter_dead", Controllability.Controllable);
                var dead = new State("dead", Marking.Unmarked);
                trans.Add(new Transition(states[1], badEv, dead));
            }

            dfas[i] = new DFA(trans, states[0], $"Huge{i}");
        }

        Assert.True(DFA.IsConflicting(dfas));
    }

    // -----------------------------------------------------------------------
    // 8. Multi-word bit-packing path (totalBits > 64)
    // -----------------------------------------------------------------------

    [Fact]
    public void MultiWordBitPacking_Exceeds64Bits_NonconflictingAndConflicting()
    {
        // 17 components of 16 states each => 17 * 4 = 68 bits > 64 bits (forces multi-word packed path).
        // Synchronize all 17 components on shared event `tick` so the reachable product is small (16 states).
        DFA[] Build(bool conflicting)
        {
            const int k = 17;
            const int n = 16;
            var tick = new Event("tick", Controllability.Controllable);
            var extra = new Event("extra", Controllability.Controllable);
            var dfas = new DFA[k];

            for (var i = 0; i < k; i++)
            {
                var states = new State[n];
                for (var s = 0; s < n; s++)
                    states[s] = new State($"w{i}_s{s}", s == 0 ? Marking.Marked : Marking.Unmarked);

                var trans = new List<Transition>();
                for (var s = 0; s < n - 1; s++)
                    trans.Add(new Transition(states[s], tick, states[s + 1]));

                if (conflicting && i == k - 1)
                {
                    // Last component wraps on `extra` while component 0 has `extra` only at state 0
                    // -> all components are locally coaccessible, but product deadlocks at state 15.
                    trans.Add(new Transition(states[n - 1], extra, states[0]));
                }
                else
                {
                    trans.Add(new Transition(states[n - 1], tick, states[0]));
                    if (conflicting && i == 0)
                        trans.Add(new Transition(states[0], extra, states[0]));
                }

                dfas[i] = new DFA(trans, states[0], $"MW{i}");
            }

            return dfas;
        }

        AssertAllOraclesAgree(() => Build(conflicting: false), expected: false);
        AssertAllOraclesAgree(() => Build(conflicting: true), expected: true);
    }
}
