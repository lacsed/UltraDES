using UltraDES;
using Xunit;
using static UltraDES.RegexDerivativeAlgorithms;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using Learning = UltraDES.ActiveAutomataLearning;

namespace UltraDES.Tests;

/// <summary>Language and structural checks for derivatives, position automata and active DFA learners.</summary>
/// <remarks>Uses Thompson's construction and UltraDES's independent marked-language comparison as references.</remarks>
[Trait("Area", "RegexAndLearning")]
public class RegexDerivativesAndActiveLearningTests
{
    private static readonly AbstractEvent A = new Event("a", Controllability.Controllable);
    private static readonly AbstractEvent B = new Event("b", Controllability.Uncontrollable);
    private static readonly AbstractEvent[] Alphabet = { A, B };
    private static RegularExpression Abb => (A + B).Kleene * A * B * B;

    private static IEnumerable<(RegularExpression Expression, int Positions, bool Nullable)> Examples()
    {
        yield return (Symbol.Empty, 0, false);
        yield return (Symbol.Epsilon, 0, true);
        yield return (A, 1, false);
        yield return (A + B, 2, false);
        yield return (A * B, 2, false);
        yield return (A.Kleene.Kleene, 1, true);
        yield return (Abb, 5, false);
        yield return ((A.Kleene * B.Kleene).Kleene, 2, true);
        yield return ((Symbol.Epsilon + A) * (B + Symbol.Epsilon), 2, true);
        yield return (Symbol.Empty.Kleene, 0, true);
        yield return (Symbol.Empty * A * Symbol.Empty, 1, false);
        yield return ((A + A) * (A + A), 4, false);
        yield return ((A * B + B * A + A.Kleene).Kleene * B, 6, false);
    }

    /// <summary>Checks structural nullability, positions, silent-edge freedom and exact marked languages.</summary>
    [Fact]
    public void AllConstructionsAgreeWithThompson()
    {
        foreach (var (expression, positions, nullable) in Examples())
        {
            var expected = expression.ToDFA;
            Assert.Equal(nullable, IsNullable(expression));
            var dfa = ToBrzozowskiDfa(expression);
            Assert.True(expected.IsMarkedLanguageEquivalent(dfa), expression.ToString());
            Assert.Equal(dfa.Size * dfa.Events.Count(), dfa.Transitions.LongCount());
            var position = ToGlushkovNfa(expression);
            Assert.Equal(positions + 1, position.States.Count);
            Assert.Equal(positions + 1, position.States.Distinct().Count());
            foreach (var nfa in new[] { position, ToAntimirovNfa(expression) })
            {
                Assert.Contains(nfa.InitialState, nfa.States);
                Assert.Equal(nullable, nfa.InitialState.IsMarked);
                Assert.DoesNotContain(nfa.Events, e => e is Epsilon or Empty);
                Assert.True(expected.IsMarkedLanguageEquivalent(nfa.Determinize), expression.ToString());
            }
        }
    }

    /// <summary>Checks the Glushkov first, last and follow sets for repeated occurrences and nullable factors.</summary>
    [Fact]
    public void GlushkovKeepsDistinctPositionsAndFollowLoops()
    {
        var shared = A + Symbol.Epsilon;
        var nfa = ToGlushkovNfa(shared * B.Kleene * shared);
        var q = nfa.States;
        Assert.Equal(4, q.Count);
        Assert.All(q, s => Assert.True(s.IsMarked));
        var expected = new Transition[]
        {
            (q[0], A, q[1]), (q[0], B, q[2]), (q[0], A, q[3]),
            (q[1], B, q[2]), (q[1], A, q[3]), (q[2], B, q[2]), (q[2], A, q[3])
        };
        Assert.Equal(expected.Length, nfa.Transitions.Count());
        Assert.True(expected.ToHashSet().SetEquals(nfa.Transitions));
    }

    /// <summary>Tests Brzozowski identities and Antimirov branching without conflating same-name events.</summary>
    [Fact]
    public void AtomicAndBranchingDerivativesRespectEventIdentity()
    {
        var other = new Event("a", Controllability.Uncontrollable);
        Assert.Equal(Symbol.Epsilon, BrzozowskiDerivative(A, A));
        foreach (var atom in new RegularExpression[] { Symbol.Empty, Symbol.Epsilon, other })
        {
            Assert.Equal(Symbol.Empty, BrzozowskiDerivative(atom, A));
            Assert.Empty(AntimirovPartialDerivatives(atom, A));
        }
        Assert.Equal(A.Kleene, BrzozowskiDerivative(A.Kleene, A));
        Assert.Equal(B, BrzozowskiDerivative(A * B, A));
        Assert.Equal(A * B + B, BrzozowskiDerivative((Symbol.Epsilon + A) * (A * B), A));
        var r = A * B + A * other + A * B + A * Symbol.Empty;
        Assert.Equal(B + other, BrzozowskiDerivative(r, A));
        var partials = AntimirovPartialDerivatives(r, A);
        Assert.Equal(2, partials.Count);
        Assert.Contains(B, partials);
        Assert.Contains(other, partials);
        Assert.Equal(2, ToAntimirovNfa(r).Transitions.Count(t => t.Trigger == A));
        Assert.False(AreEquivalent(A, other, out var witness));
        Assert.Single(witness);
    }

    /// <summary>Checks canonical union ordering, duplications and identities under repeated differentiation.</summary>
    [Fact]
    public void CanonicalDerivativesAreStableUnderAci()
    {
        var c = new Event("c", Controllability.Controllable);
        var r = (A + B) + (c + A) + Symbol.Empty;
        var s = (c + (B + A)) + (B + c);
        Assert.Equal(BrzozowskiDerivative(A * r, A), BrzozowskiDerivative(A * s, A));
        Assert.Equal(BrzozowskiDerivative(A * r, A), BrzozowskiDerivative(A * Symbol.Epsilon * r, A));
        var star = (r.Kleene + s.Kleene).Kleene;
        Assert.Equal(1, ToBrzozowskiDfa(star).Size);
        Assert.Equal(4, ToBrzozowskiDfa(Abb).Size);
        var extended = ToBrzozowskiDfa(A.Kleene, new[] { A, A, B });
        Assert.Equal(2, extended.Size);
        Assert.Equal(4, extended.Transitions.Count());
        Assert.False(RunWord(extended, B, A).marked);
    }

    /// <summary>Verifies the left quotient law and the union-of-partials identity for both letters.</summary>
    [Fact]
    public void PartialAndFullDerivativesDenoteTheSameQuotient()
    {
        foreach (var (r, _, _) in Examples())
        {
            var reference = r.ToDFA;
            foreach (var letter in Alphabet)
            {
                var derivative = BrzozowskiDerivative(r, letter);
                var sum = AntimirovPartialDerivatives(r, letter)
                    .Aggregate((RegularExpression)Symbol.Empty, (acc, x) => acc + x);
                Assert.True(AreEquivalent(derivative, sum, out _));
                var quotient = derivative.ToDFA;
                foreach (var suffix in EnumerateWords(Alphabet, 3))
                    Assert.Equal(RunWord(reference, suffix.Prepend(letter).ToArray()).marked,
                        RunWord(quotient, suffix).marked);
            }
        }
    }

    /// <summary>Checks equivalent expressions, alphabet restriction and shortest distinguishing words.</summary>
    [Fact]
    public void EquivalenceReturnsShortestSeparatorsIncludingEpsilon()
    {
        Assert.True(AreEquivalent((A.Kleene * B.Kleene).Kleene, (A + B).Kleene, out var none));
        Assert.Empty(none);
        Assert.True(AreEquivalent(A * (A + B), A * A + A * B, Alphabet, out _));
        Assert.True(AreEquivalent(A + B, A, new[] { A }, out _));
        Assert.False(AreEquivalent(Symbol.Empty, Symbol.Epsilon, out var epsilon));
        Assert.Empty(epsilon);
        Assert.False(AreEquivalent(Abb, Symbol.Empty, Alphabet, out var word));
        Assert.Equal(new[] { A, B, B }, word);
        var reference = Abb.ToDFA;
        Assert.True(RunWord(reference, word).marked);
        Assert.False(RunWord(Symbol.Empty.ToDFA, word).marked);
        Assert.All(EnumerateWords(Alphabet, word.Count - 1), w => Assert.False(RunWord(reference, w).marked));
    }

    private static DFA Singleton(bool marked, bool loops)
    {
        var q = new State("s", marked ? Marking.Marked : Marking.Unmarked);
        var edges = loops ? new Transition[] { (q, A, q), (q, B, q) } : Array.Empty<Transition>();
        return new DFA(edges, q, "Singleton");
    }

    private static DFA Counter(int modulus)
    {
        var q = Enumerable.Range(0, modulus)
            .Select(i => new State($"r{i}", i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var edges = new List<Transition>();
        for (var i = 0; i < modulus; i++)
        {
            edges.Add(new Transition(q[i], A, q[(i + 1) % modulus]));
            edges.Add(new Transition(q[i], B, q[i]));
        }
        return new DFA(edges, q[0], "Counter");
    }

    /// <summary>Tests product BFS through missing edges, a zero-state target and separate query counters.</summary>
    [Fact]
    public void TeacherCountsCallsAndFindsShortestCounterexamples()
    {
        var empty = Singleton(false, false).CoaccessiblePart;
        Assert.Equal(0, empty.Size);
        var teacher = new DfaTeacher(empty, Alphabet);
        Assert.False(teacher.IsMember(Array.Empty<AbstractEvent>()));
        Assert.False(teacher.IsMember(new[] { A }));
        Assert.False(teacher.IsEquivalent(Abb.ToDFA, out var witness));
        Assert.Equal(new[] { A, B, B }, witness);
        Assert.False(teacher.IsEquivalent(Singleton(true, true), out var epsilon));
        Assert.Empty(epsilon);
        Assert.True(teacher.IsEquivalent(Singleton(false, true), out var none));
        Assert.Empty(none);
        Assert.Equal(2, teacher.MembershipQueries);
        Assert.Equal(3, teacher.EquivalenceQueries);

        var restricted = new DfaTeacher(Singleton(true, true), new[] { B, B });
        Assert.True(restricted.IsMember(new[] { B, B }));
        Assert.False(restricted.IsMember(new[] { A }));
        Assert.True(restricted.IsEquivalent(B.Kleene.ToDFA, out _));
        var tie = new DfaTeacher((A + B).ToDFA, new[] { B, A });
        Assert.False(tie.IsEquivalent(empty, out var first));
        Assert.Equal(B, Assert.Single(first));
    }

    private static ActiveLearningResult Learn(bool ttt, AbstractEvent[] alphabet, IMembershipOracle membership,
        IEquivalenceOracle equivalence) => ttt
        ? Learning.LearnDfaTtt(alphabet, membership, equivalence, "TestDFA")
        : Learning.LearnDfaLStar(alphabet, membership, equivalence, "TestDFA");

    private static ActiveLearningResult CheckLearning(bool ttt, DFA target, AbstractEvent[] alphabet)
    {
        var teacher = new DfaTeacher(target, alphabet);
        var result = Learn(ttt, alphabet, teacher, teacher);
        Assert.Equal("TestDFA", result.LearnedAutomaton.Name);
        Assert.True(result.MembershipQueries > 0);
        Assert.True(result.EquivalenceQueries > 0);
        Assert.Equal(teacher.MembershipQueries, result.MembershipQueries);
        Assert.Equal(teacher.EquivalenceQueries, result.EquivalenceQueries);
        Assert.Equal(result.Rounds, result.EquivalenceQueries);
        Assert.True(target.IsMarkedLanguageEquivalent(result.LearnedAutomaton));
        Assert.Equal(target.Minimal.Size, result.LearnedAutomaton.Size);
        Assert.Equal(result.LearnedAutomaton.Size, result.LearnedAutomaton.Minimal.Size);
        return result;
    }

    /// <summary>Checks trivial languages, isolated states, empty alphabets and disconnected markers.</summary>
    /// <param name="ttt">True to exercise TTT, false for L*.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LearnersHandleDegenerateTargets(bool ttt)
    {
        Assert.Equal(1, CheckLearning(ttt, Singleton(false, true), Alphabet).Rounds);
        Assert.Equal(1, CheckLearning(ttt, Singleton(true, true), Alphabet).Rounds);
        CheckLearning(ttt, Singleton(false, false), Array.Empty<AbstractEvent>());
        CheckLearning(ttt, Singleton(true, false), Array.Empty<AbstractEvent>());
        CheckLearning(ttt, Singleton(true, false), Alphabet);
        var start = new State("unmarked");
        var unreachable = new State("disconnected", Marking.Marked);
        var disconnected = new DFA(new Transition[] { (start, A, start), (unreachable, B, unreachable) }, start, "G");
        CheckLearning(ttt, disconnected, Alphabet);

        // The zero-state automaton and the one-state rejecting DFA have identical membership answers.
        var empty = Singleton(false, false).CoaccessiblePart;
        var teacher = new DfaTeacher(empty, Alphabet);
        var result = Learn(ttt, Alphabet, teacher, teacher);
        Assert.True(empty.IsMarkedLanguageEquivalent(result.LearnedAutomaton));
        Assert.Single(result.LearnedAutomaton.States);
    }

    /// <summary>Checks parity, mod-three, a longer cycle, suffix recognition and a sparse long word.</summary>
    /// <param name="ttt">True to exercise TTT, false for L*.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LearnersRecoverMinimalRecognizers(bool ttt)
    {
        CheckLearning(ttt, Counter(2), Alphabet);
        CheckLearning(ttt, Counter(3), Alphabet);
        CheckLearning(ttt, Counter(9), new[] { A, A, B });
        var suffix = CheckLearning(ttt, Abb.ToDFA, Alphabet);
        Assert.Equal(4, suffix.LearnedAutomaton.Size);
        Assert.True(suffix.Rounds > 1);
        var singleton = (A * B * A * A * B * A * B * B * A).ToDFA;
        CheckLearning(ttt, singleton, Alphabet);
    }

    /// <summary>Checks learning of partial DFAs with controllable starts and uncontrollable completions.</summary>
    /// <param name="ttt">True to exercise TTT, false for L*.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LearnersRecoverWonhamPlantAndSupervisor(bool ttt)
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var letters = new AbstractEvent[] { f.S1, f.F1, f.S2, f.F2 };
        var plant = f.M1.ParallelCompositionWith(f.M2);
        var supervisor = DFA.MonolithicSupervisor(new[] { f.M1, f.M2 }, new[] { f.Buffer });
        Assert.True(supervisor.Size > 1);
        foreach (var target in new[] { plant, supervisor })
        {
            var result = CheckLearning(ttt, target, letters);
            Assert.True(target.IsGeneratedLanguageEquivalent(result.LearnedAutomaton));
        }
    }

    /// <summary>Checks independent oracles and per-session cache accounting with reused teachers.</summary>
    [Fact]
    public void QueryStatisticsBelongToTheCurrentRun()
    {
        var target = Counter(3);
        var membership = new DfaTeacher(target, Alphabet);
        var equivalence = new DfaTeacher(target, Alphabet);
        var first = Learning.LearnDfaLStar(Alphabet, membership, equivalence);
        var second = Learning.LearnDfaTtt(Alphabet, membership, equivalence);
        Assert.Equal("LearnedDFA", first.LearnedAutomaton.Name);
        Assert.Equal("LearnedDFA_TTT", second.LearnedAutomaton.Name);
        Assert.Equal(0, membership.EquivalenceQueries);
        Assert.Equal(0, equivalence.MembershipQueries);
        Assert.Equal(membership.MembershipQueries, first.MembershipQueries + second.MembershipQueries);
        Assert.Equal(equivalence.EquivalenceQueries, first.EquivalenceQueries + second.EquivalenceQueries);
    }

    /// <summary>Checks null arguments, pseudo-letters and inconsistent oracle answers.</summary>
    [Fact]
    public void InvalidInputsAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => IsNullable(null!));
        Assert.Throws<ArgumentNullException>(() => BrzozowskiDerivative(null!, A));
        Assert.Throws<ArgumentNullException>(() => BrzozowskiDerivative(A, null!));
        Assert.Throws<ArgumentNullException>(() => AntimirovPartialDerivatives(null!, A));
        Assert.Throws<ArgumentNullException>(() => AntimirovPartialDerivatives(A, null!));
        Assert.Throws<ArgumentNullException>(() => ToBrzozowskiDfa(null!));
        Assert.Throws<ArgumentNullException>(() => ToGlushkovNfa(null!));
        Assert.Throws<ArgumentNullException>(() => ToAntimirovNfa(null!));
        Assert.Throws<ArgumentNullException>(() => AreEquivalent(null!, A, out _));
        Assert.Throws<ArgumentNullException>(() => AreEquivalent(A, null!, Alphabet, out _));
        Assert.Throws<ArgumentException>(() => BrzozowskiDerivative(A, Epsilon.EpsilonEvent));
        Assert.Throws<ArgumentException>(() => AntimirovPartialDerivatives(A, Empty.EmptyEvent));
        Assert.Throws<ArgumentNullException>(() => ToBrzozowskiDfa(A, new AbstractEvent[] { null! }));
        var target = Counter(2);
        var teacher = new DfaTeacher(target, Alphabet);
        Assert.Throws<ArgumentNullException>(() => new DfaTeacher(null!, Alphabet));
        Assert.Throws<ArgumentNullException>(() => new DfaTeacher(target, null!));
        Assert.Throws<ArgumentNullException>(() => teacher.IsMember(null!));
        Assert.Throws<ArgumentNullException>(() => teacher.IsEquivalent(null!, out _));
        Assert.Throws<ArgumentNullException>(() => Learning.LearnDfaLStar(Alphabet, teacher, teacher, null!));
        Assert.Throws<ArgumentNullException>(() => Learning.LearnDfaTtt(Alphabet, teacher, teacher, null!));
        foreach (var ttt in new[] { false, true })
        {
            Assert.Throws<ArgumentNullException>(() => Learn(ttt, null!, teacher, teacher));
            Assert.Throws<ArgumentNullException>(() => Learn(ttt, Alphabet, null!, teacher));
            Assert.Throws<ArgumentNullException>(() => Learn(ttt, Alphabet, teacher, null!));
            Assert.Throws<ArgumentException>(() => Learn(ttt, new[] { A, Empty.EmptyEvent }, teacher, teacher));
            var inconsistent = new DfaTeacher(Singleton(false, true), Alphabet);
            Assert.Throws<InvalidOperationException>(() => Learn(ttt, Alphabet, teacher, inconsistent));
        }
    }
}
