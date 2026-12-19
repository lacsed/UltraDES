using UltraDES;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Exercises marked and generated language operations and replays their diagnostic traces.</summary>
/// <remarks>Examples use the language conventions of C. G. Cassandras and S. Lafortune, Introduction to
/// Discrete Event Systems, Springer, 2008, and J. E. Hopcroft and J. D. Ullman, Introduction to Automata
/// Theory, Languages, and Computation, Addison-Wesley, 1979.</remarks>
public class LanguageComparisonAndBooleanAlgebraTests
{
    private static readonly AbstractEvent A = new Event("a", Controllability.Controllable);
    private static readonly AbstractEvent B = new Event("b", Controllability.Controllable);
    private static readonly AbstractEvent U = new Event("u", Controllability.Uncontrollable);
    private static readonly AbstractEvent[] Sigma = { A, B };

    // Reuse names across calls to exercise disjoint copying, including self-concatenation.
    private static DFA Singleton(params AbstractEvent[] word)
    {
        var states = Enumerable.Range(0, word.Length + 1)
            .Select(i => new State($"q{i}", i == word.Length ? Marking.Marked : Marking.Unmarked)).ToArray();
        return new DFA(word.Select((e, i) => new Transition(states[i], e, states[i + 1])), states[0], "word");
    }

    private static DFA Unmarked() => new(Array.Empty<Transition>(), new State("q0"), "unmarked");
    private static DFA EmptyDfa() => Unmarked().CoaccessiblePart;

    private static DFA EvenAs()
    {
        var even = new State("even", Marking.Marked);
        var odd = new State("odd");
        return new DFA(new Transition[] { (even, A, odd), (odd, A, even), (even, B, even), (odd, B, odd) }, even, "even");
    }

    /// <summary>Generated inclusion compares prefixes even when the longer word is the only marker.</summary>
    [Fact]
    public void GeneratedInclusion_UsesFirstUndefinedTransition()
    {
        var shortWord = Singleton(A, B);
        var longWord = Singleton(A, B, A, B);
        Assert.True(shortWord.IsGeneratedLanguageSubsetOf(longWord, out var none));
        Assert.Empty(none);
        Assert.False(longWord.IsGeneratedLanguageSubsetOf(shortWord, out var witness));
        Assert.Equal(new[] { A, B, A }, witness);
        Assert.True(RunWord(longWord, witness).defined);
        Assert.False(RunWord(shortWord, witness).defined);
        Assert.False(shortWord.IsGeneratedLanguageEquivalent(longWord, out var separator));
        Assert.Equal(witness.ToArray(), separator);
        Assert.True(longWord.TryFindSeparatingWord(shortWord, out var reverse));
        Assert.Equal(witness.ToArray(), reverse);
        Assert.False(shortWord.IsMarkedLanguageSubsetOf(longWord));
    }

    /// <summary>Marked inclusion follows a prefix beyond the other side's implicit rejecting sink.</summary>
    [Fact]
    public void MarkedComparison_ChoosesShortestAcrossBothDirections()
    {
        var left = Singleton(A, A, A);
        var right = Singleton(B, B);
        Assert.False(left.IsMarkedLanguageSubsetOf(right, out var longer));
        Assert.Equal(new[] { A, A, A }, longer);
        Assert.False(left.IsMarkedLanguageEquivalent(right, out var shorter));
        Assert.Equal(new[] { B, B }, shorter);
        Assert.True(left.TryFindSeparatingWord(right, out var separator, marked: true));
        Assert.Equal(shorter.ToArray(), separator);
        foreach (var prefix in EnumerateWords(Sigma, shorter.Count - 1))
            Assert.Equal(RunWord(left, prefix).marked, RunWord(right, prefix).marked);
    }

    /// <summary>Identical generated languages can disagree on epsilon, and identical marked languages can have different prefixes.</summary>
    [Fact]
    public void MarkedAndGeneratedLanguages_AreIndependent()
    {
        var epsilon = Singleton();
        var unmarked = Unmarked();
        Assert.True(epsilon.IsGeneratedLanguageEquivalent(unmarked, out var none));
        Assert.Empty(none);
        Assert.False(epsilon.IsMarkedLanguageSubsetOf(unmarked, out var witness));
        Assert.Empty(witness);
        Assert.True(unmarked.TryFindSeparatingWord(epsilon, out var empty, marked: true));
        Assert.Empty(empty);

        var start = new State("start", Marking.Marked);
        var trap = new State("trap");
        var withTrap = new DFA(new Transition[] { (start, A, trap), (trap, B, trap) }, start, "trap");
        Assert.False(epsilon.IsGeneratedLanguageEquivalent(withTrap));
        Assert.True(epsilon.IsMarkedLanguageEquivalent(withTrap));
        Assert.False(withTrap.TryFindSeparatingWord(epsilon, out var absent, marked: true));
        Assert.Empty(absent);
    }

    /// <summary>A zero-state DFA generates nothing, unlike an unmarked isolated initial state.</summary>
    [Fact]
    public void EmptyDfa_HasNoGeneratedEpsilon()
    {
        var empty = EmptyDfa();
        var unmarked = Unmarked();
        Assert.Equal(0, empty.Size);
        Assert.True(empty.IsGeneratedLanguageEquivalent(EmptyDfa()));
        Assert.True(empty.IsGeneratedLanguageSubsetOf(unmarked));
        Assert.False(unmarked.IsGeneratedLanguageSubsetOf(empty, out var epsilon));
        Assert.Empty(epsilon);
        Assert.True(empty.IsMarkedLanguageEquivalent(unmarked));
        Assert.True(empty.IsMarkedLanguageSubsetOf(Singleton()));
        Assert.True(empty.FindConflictWitness(out var trace));
        Assert.Empty(trace);
        Assert.True(DFA.FindConflictWitness(new[] { Singleton(), empty }, out _));
    }

    /// <summary>Replays a shortest violation on both automata and checks the uncontrollable extension separately.</summary>
    /// <remarks>See P. J. Ramadge and W. M. Wonham, Supervisory Control of a Class of Discrete Event Processes,
    /// SIAM Journal on Control and Optimization 25(1), 1987.</remarks>
    [Fact]
    public void ControllabilityViolation_ReportsCommonPrefixAndDisabledEvent()
    {
        var p = new State("idle", Marking.Marked);
        var q = new State("busy");
        var r = new State("waiting");
        var plant = new DFA(new Transition[] { (p, B, r), (r, A, q), (p, A, q), (q, U, p) }, p, "plant");
        var supervisor = new DFA(new Transition[] { (p, B, r), (r, A, q), (p, A, q), (p, U, p) }, p, "supervisor");
        Assert.True(DFA.FindControllabilityViolation(plant, supervisor, out var trace, out var illegal));
        Assert.Equal(new[] { A }, trace);
        Assert.Equal(U, illegal);
        Assert.False(illegal.IsControllable);
        Assert.True(RunWord(plant, trace).defined);
        Assert.True(RunWord(supervisor, trace).defined);
        var extension = trace.Append(illegal).ToArray();
        Assert.True(RunWord(plant, extension).defined);
        Assert.False(RunWord(supervisor, extension).defined);
        Assert.False(plant.TryStep(plant.InitialState, illegal, out _));
    }

    /// <summary>An absent uncontrollable event is disabled, but prefixes disabled earlier by control do not count.</summary>
    [Fact]
    public void ControllabilityViolation_HandlesEmptyTraceAndAbsentEvents()
    {
        var plant = Singleton(U);
        Assert.True(plant.FindControllabilityViolation(Singleton(), out var trace, out var illegal));
        Assert.Empty(trace);
        Assert.Equal(U, illegal);
        Assert.False(Singleton(A, U).FindControllabilityViolation(Singleton(), out var none, out var disabled));
        Assert.Empty(none);
        Assert.Null(disabled);
        Assert.False(plant.FindControllabilityViolation(plant, out _, out _));
        Assert.False(plant.FindControllabilityViolation(EmptyDfa(), out _, out _));
        Assert.False(EmptyDfa().FindControllabilityViolation(plant, out _, out _));
    }

    /// <summary>A blocking cycle can have outgoing transitions; an unmarked coaccessible prefix is not blocking.</summary>
    [Fact]
    public void Conflict_FindsShortestReachableTrap()
    {
        var start = new State("start");
        var good = new State("good", Marking.Marked);
        var bad = new State("bad");
        var g = new DFA(new Transition[] { (start, A, good), (good, A, bad), (start, B, bad), (bad, A, bad) }, start, "G");
        Assert.True(g.FindConflictWitness(out var trace));
        Assert.Equal(new[] { B }, trace);
        Assert.Equal(bad, g.Execute(trace));
        Assert.True(Unmarked().FindConflictWitness(out var initial));
        Assert.Empty(initial);
        var disconnected = new DFA(new Transition[] { (start, A, good), (bad, B, bad) }, start, "disconnected");
        Assert.False(disconnected.FindConflictWitness(out var none));
        Assert.Empty(none);
        Assert.True(disconnected.IsGeneratedLanguageEquivalent(Singleton(A)));
        Assert.True(disconnected.IsMarkedLanguageEquivalent(Singleton(A)));
    }

    /// <summary>Two individually nonblocking machines can lose their return paths when synchronized.</summary>
    [Fact]
    public void Conflict_SynchronizesSharedEventsAndInterleavesPrivateOnes()
    {
        var ready = new State("ready", Marking.Marked);
        var busy = new State("busy");
        var left = new DFA(new Transition[] { (ready, A, busy), (busy, B, ready) }, ready, "left");
        var right = new DFA(new Transition[] { (ready, A, busy), (ready, B, ready), (busy, A, ready) }, ready, "right");
        Assert.False(left.FindConflictWitness(out _));
        Assert.False(right.FindConflictWitness(out _));
        Assert.True(DFA.FindConflictWitness(new[] { left, right }, out var trace));
        Assert.Equal(new[] { A }, trace);
        Assert.Equal(busy, left.Execute(trace));
        Assert.Equal(busy, right.Execute(trace));
        Assert.False(DFA.FindConflictWitness(new[] { left, Singleton(U) }, out var none));
        Assert.Empty(none);
        Assert.True(DFA.FindConflictWitness(new[] { Singleton(A, B), Singleton(B, A) }, out var epsilon));
        Assert.Empty(epsilon);
    }

    /// <summary>Completion fills exactly the holes, respects an explicit sink and leaves the original untouched.</summary>
    [Fact]
    public void Totalize_CompletesUnionAlphabetAndPreservesMarkers()
    {
        var source = Singleton(A);
        var sink = new State("custom");
        var total = source.Totalize(new[] { B, B }, sink);
        Assert.Equal(3, total.Size);
        Assert.True(total.Events.ToHashSet().SetEquals(Sigma));
        Assert.Equal(sink, total.Execute(new[] { B }));
        Assert.Equal(sink, total.Execute(new[] { A, A }));
        Assert.True(total.IsMarkedLanguageEquivalent(source));
        Assert.False(source.IsGeneratedLanguageEquivalent(total));
        Assert.Single(source.Transitions);
        Assert.Single(source.Events);
        foreach (var state in total.States)
            foreach (var e in Sigma)
            {
                Assert.True(total.TryStep(state, e, out var next));
                if (state == sink) Assert.Equal(sink, next);
            }

        var again = total.Totalize();
        Assert.NotSame(total, again);
        Assert.Equal(total.Size, again.Size);
        Assert.True(AreLanguageEquivalent(total, again));
        Assert.Single(Singleton().Totalize().States);
    }

    /// <summary>Sink naming cannot conflate an existing state with the new absorbing state.</summary>
    [Fact]
    public void Totalize_HandlesNameCollisionsAndDisconnectedStates()
    {
        var initial = new State("sink");
        var marker = new State("sink#1", Marking.Marked);
        var isolated = new State("sink#1");
        var source = new DFA(new Transition[] { (initial, A, marker), (isolated, B, isolated) }, initial, "source");
        var total = source.Totalize();
        Assert.Equal(4, total.Size);
        Assert.False(RunWord(total, B, A).marked);
        Assert.True(total.TryStep(isolated, A, out var destination));
        Assert.False(destination.IsMarked);
        Assert.NotEqual(initial, destination);
        Assert.NotEqual(isolated, destination);
        Assert.Throws<ArgumentException>(() => source.Totalize(sinkState: initial));
        var custom = source.Totalize(sinkState: new State("dead", Marking.Marked));
        Assert.Equal(new State("dead"), custom.Execute(new[] { B }));
        Assert.True(source.IsMarkedLanguageEquivalent(source.Complement().Complement()));
    }

    /// <summary>Complement accepts missing transitions and is an involution on marked languages.</summary>
    [Fact]
    public void Complement_FlipsEveryWordIncludingEpsilonAndUndefinedPaths()
    {
        var source = Singleton(A, B);
        var complement = source.Complement();
        foreach (var word in EnumerateWords(Sigma, 4))
        {
            var result = RunWord(complement, word);
            Assert.True(result.defined);
            Assert.Equal(!RunWord(source, word).marked, result.marked);
        }
        Assert.True(source.IsMarkedLanguageEquivalent(complement.Complement()));
        Assert.False(source.IsGeneratedLanguageEquivalent(complement.Complement()));
        Assert.True(RunWord(Singleton(A).Complement(new[] { B }), B, A).marked);
    }

    /// <summary>Both De Morgan laws hold on a fixed common alphabet.</summary>
    [Fact]
    public void BooleanOperations_SatisfyDeMorganLaws()
    {
        var left = EvenAs();
        var right = Singleton(A, A);
        var notLeft = left.Complement(Sigma);
        var notRight = right.Complement(Sigma);

        // Union is the disjoint union of the symmetric difference and intersection.
        static DFA Union(DFA x, DFA y) => x.SymmetricDifference(y).SymmetricDifference(x.ProductWith(y));

        var notUnion = Union(left, right).Complement(Sigma);
        Assert.True(notUnion.IsMarkedLanguageEquivalent(notLeft.ProductWith(notRight)));
        var notIntersection = left.ProductWith(right).Complement(Sigma);
        Assert.True(notIntersection.IsMarkedLanguageEquivalent(Union(notLeft, notRight)));
    }

    /// <summary>Independent membership checks cover partial alphabets, overlapping languages and cyclic inputs.</summary>
    [Fact]
    public void Differences_RespectTruthTablesAndSetIdentities()
    {
        var pairs = new[] { (Singleton(A), Singleton(B)), (EvenAs(), Singleton(B)), (Singleton(), EvenAs()) };
        foreach (var (left, right) in pairs)
        {
            var difference = left.Difference(right, new[] { U });
            var xor = left.SymmetricDifference(right, new[] { U });
            Assert.Contains(U, difference.Events);
            Assert.Contains(U, xor.Events);
            foreach (var word in EnumerateWords(new[] { A, B, U }, 3))
            {
                var x = RunWord(left, word).marked;
                var y = RunWord(right, word).marked;
                Assert.Equal(x && !y, RunWord(difference, word).marked);
                Assert.Equal(x ^ y, RunWord(xor, word).marked);
            }
            Assert.True(difference.IsMarkedLanguageSubsetOf(left));
            Assert.True(xor.IsMarkedLanguageEquivalent(right.SymmetricDifference(left)));
            Assert.True(xor.SymmetricDifference(right).IsMarkedLanguageEquivalent(left));
            Assert.True(left.Difference(left).IsMarkedLanguageEquivalent(Unmarked()));
            Assert.True(left.SymmetricDifference(left).IsMarkedLanguageEquivalent(Unmarked()));
        }
    }

    /// <summary>Universality detects a shortest rejection, epsilon failure, or words outside the specified alphabet.</summary>
    [Fact]
    public void Universality_UsesExactAlphabetAndReturnsShortestSeparator()
    {
        var allExceptAb = Singleton(A, B).Complement();
        Assert.False(allExceptAb.IsUniversal(Sigma, out var word));
        Assert.Equal(Sigma, word);
        Assert.False(Unmarked().IsUniversal(Sigma, out var epsilon));
        Assert.Empty(epsilon);
        Assert.True(Singleton().IsUniversal(Array.Empty<AbstractEvent>(), out _));
        var all = Unmarked().Complement(Sigma);
        Assert.True(all.IsUniversal(new[] { A, B, A }, out var none));
        Assert.Empty(none);
        Assert.False(all.IsUniversal(new[] { A }, out var extra));
        Assert.Equal(new[] { B }, extra);
        Assert.False(all.IsUniversal(new[] { A, B, U }, out var missing));
        Assert.Equal(new[] { U }, missing);
    }

    /// <summary>Zero-state operands obey the empty-set laws over both nonempty and empty alphabets.</summary>
    [Fact]
    public void EmptyDfa_ObeysBooleanAndRegularLanguageLaws()
    {
        var empty = EmptyDfa();
        var word = Singleton(A);
        var total = empty.Totalize(Sigma);
        Assert.Single(total.States);
        Assert.False(total.InitialState.IsMarked);
        Assert.True(total.IsMarkedLanguageEquivalent(empty));
        Assert.True(empty.Complement(Sigma).IsUniversal(Sigma, out _));
        Assert.True(empty.Complement().IsMarkedLanguageEquivalent(Singleton()));
        Assert.True(empty.Difference(word).IsMarkedLanguageEquivalent(empty));
        Assert.True(word.Difference(empty).IsMarkedLanguageEquivalent(word));
        Assert.True(empty.SymmetricDifference(word).IsMarkedLanguageEquivalent(word));
        Assert.True(empty.Concatenate(word).IsMarkedLanguageEquivalent(empty));
        Assert.True(word.Concatenate(empty).IsMarkedLanguageEquivalent(empty));
        Assert.True(empty.KleeneStar().IsMarkedLanguageEquivalent(Singleton()));
        Assert.True(Unmarked().KleeneStar().IsMarkedLanguageEquivalent(Singleton()));
    }

    /// <summary>Repeated state names must not allow either factor to be skipped or restarted.</summary>
    [Fact]
    public void Concatenation_OrdersFactorsAndHasEpsilonIdentity()
    {
        var a = Singleton(A);
        var b = Singleton(B);
        var ab = a.Concatenate(b);
        Assert.True(ab.IsMarkedLanguageEquivalent(Singleton(A, B)));
        Assert.False(ab.IsMarkedLanguageEquivalent(b.Concatenate(a)));
        Assert.True(a.Concatenate(a).IsMarkedLanguageEquivalent(Singleton(A, A)));
        Assert.True(ab.Concatenate(Singleton()).IsMarkedLanguageEquivalent(ab));
        Assert.True(Singleton().Concatenate(ab).IsMarkedLanguageEquivalent(ab));
        Assert.True(ab.Concatenate(Unmarked()).IsMarkedLanguageEquivalent(Unmarked()));
        Assert.True(Unmarked().Concatenate(ab).IsMarkedLanguageEquivalent(Unmarked()));
        Assert.True(ab.Concatenate(a).IsMarkedLanguageEquivalent(a.Concatenate(b.Concatenate(a))));
        Assert.DoesNotContain(Epsilon.EpsilonEvent, ab.Events);
    }

    /// <summary>Subset construction must consider every possible split, including zero and the full length.</summary>
    [Fact]
    public void Concatenation_AgreesWithAllSplitsOfShortWords()
    {
        var left = EvenAs();
        var right = Singleton(A, B).KleeneStar();
        var concatenated = left.Concatenate(right);
        foreach (var word in EnumerateWords(Sigma, 5))
        {
            var expected = Enumerable.Range(0, word.Length + 1).Any(i =>
                RunWord(left, word[..i]).marked && RunWord(right, word[i..]).marked);
            Assert.Equal(expected, RunWord(concatenated, word).marked);
        }
    }

    /// <summary>The star of the singleton ab accepts exactly zero or more complete ab blocks.</summary>
    [Fact]
    public void KleeneStar_AgreesWithBlocksAndClosureLaws()
    {
        var body = Singleton(A, B);
        var star = body.KleeneStar();
        foreach (var word in EnumerateWords(Sigma, 6))
        {
            var expected = word.Length % 2 == 0 && word.Select((e, i) => e == Sigma[i % 2]).All(x => x);
            Assert.Equal(expected, RunWord(star, word).marked);
        }
        Assert.True(body.IsMarkedLanguageSubsetOf(star));
        Assert.True(star.IsMarkedLanguageEquivalent(star.Concatenate(star)));
        Assert.True(star.IsMarkedLanguageEquivalent(star.KleeneStar()));
        Assert.True(Singleton().KleeneStar().IsMarkedLanguageEquivalent(Singleton()));
        Assert.True(EvenAs().KleeneStar().IsMarkedLanguageEquivalent(EvenAs()));
        Assert.DoesNotContain(Epsilon.EpsilonEvent, star.Events);
    }

    /// <summary>Only the fresh start accepts zero factors; a loop to the old unmarked start must not accept.</summary>
    [Fact]
    public void KleeneStar_DoesNotMarkOldInitialState()
    {
        var start = new State("start");
        var end = new State("end", Marking.Marked);
        var body = new DFA(new Transition[] { (start, B, start), (start, A, end) }, start, "b*a");
        var star = body.KleeneStar();
        Assert.True(star.InitialState.IsMarked);
        Assert.False(RunWord(star, B).marked);
        Assert.False(RunWord(star, A, B).marked);
        Assert.True(RunWord(star, B, A, B, B, A).marked);
        Assert.False(body.InitialState.IsMarked);
    }

    /// <summary>Required arguments and collection elements are validated before exploring either operand.</summary>
    [Fact]
    public void InvalidArguments_AreRejected()
    {
        var g = Singleton(A);
        Assert.Throws<ArgumentNullException>(() => g.IsGeneratedLanguageSubsetOf(null!));
        Assert.Throws<ArgumentNullException>(() => g.IsMarkedLanguageSubsetOf(null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsGeneratedLanguageEquivalent(null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsMarkedLanguageEquivalent(null!));
        Assert.Throws<ArgumentNullException>(() => g.TryFindSeparatingWord(null!, out _));
        Assert.Throws<ArgumentNullException>(() => DFA.FindControllabilityViolation(null!, g, out _, out _));
        Assert.Throws<ArgumentNullException>(() => g.FindControllabilityViolation(null!, out _, out _));
        Assert.Throws<ArgumentNullException>(() => DFA.FindConflictWitness(null!, out _));
        Assert.Throws<ArgumentNullException>(() => DFA.FindConflictWitness(new DFA[] { g, null! }, out _));
        Assert.Throws<InvalidOperationException>(() => DFA.FindConflictWitness(Array.Empty<DFA>(), out _));
        Assert.Throws<ArgumentNullException>(() => g.Difference(null!));
        Assert.Throws<ArgumentNullException>(() => g.SymmetricDifference(null!));
        Assert.Throws<ArgumentNullException>(() => g.Concatenate(null!));
        Assert.Throws<ArgumentNullException>(() => g.IsUniversal(null!, out _));
        var invalid = new AbstractEvent[] { A, null! };
        Assert.Throws<ArgumentException>(() => g.Totalize(invalid));
        Assert.Throws<ArgumentException>(() => g.Complement(invalid));
        Assert.Throws<ArgumentException>(() => g.Difference(g, invalid));
        Assert.Throws<ArgumentException>(() => g.SymmetricDifference(g, invalid));
        Assert.Throws<ArgumentException>(() => g.IsUniversal(invalid, out _));
    }
}
