using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "CompletelyReachableAndSyncGame")]
public class CompletelyReachableAndSyncGameTests
{
    private static bool SetEquals(IEnumerable<AbstractState> a, IEnumerable<AbstractState> b)
    {
        var setA = new HashSet<AbstractState>(a);
        var setB = new HashSet<AbstractState>(b);
        return setA.SetEquals(setB);
    }

    private static DFA BuildSyncButNotCompletelyReachable_AllNMinus1Reachable()
    {
        // 4 states: q0, q1, q2, q3
        // a: swaps (q0 <-> q1) and (q2 <-> q3)
        // b: q3 -> q0, fixes q0, q1, q2  (image {q0, q1, q2})
        // c: q1 -> q0, fixes q0, q2, q3  (image {q0, q2, q3})
        // Every 3-subset is reachable ({0,1,2} via b, {0,1,3} via ba, {0,2,3} via c, {1,2,3} via ca).
        // Automaton is synchronizing (b a b c resets to {q0}).
        // However, every reachable subset intersects {q0, q1}, so {q2, q3} is an unreachable maximal witness!
        var q = Enumerable.Range(0, 4).Select(i => new State($"q{i}", i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var transitions = new List<Transition>
        {
            new(q[0], a, q[1]), new(q[1], a, q[0]), new(q[2], a, q[3]), new(q[3], a, q[2]),
            new(q[0], b, q[0]), new(q[1], b, q[1]), new(q[2], b, q[2]), new(q[3], b, q[0]),
            new(q[0], c, q[0]), new(q[1], c, q[0]), new(q[2], c, q[2]), new(q[3], c, q[3]),
        };

        return new DFA(transitions, q[0], "SyncNotCR_AllNMinus1");
    }

    private static DFA BuildConstantResetAutomaton(int n)
    {
        var q = Enumerable.Range(0, n).Select(i => new State($"q{i}", i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var r = new Event("r", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var transitions = new List<Transition>();
        for (int i = 0; i < n; i++)
        {
            transitions.Add(new Transition(q[i], r, q[0]));
            transitions.Add(new Transition(q[i], c, q[(i + 1) % n]));
        }
        return new DFA(transitions, q[0], $"ConstantReset({n})");
    }

    private static DFA BuildPureCycleAutomaton(int n, bool markFirst)
    {
        var q = Enumerable.Range(0, n).Select(i => new State($"q{i}", markFirst && i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var a = new Event("a", Controllability.Controllable);
        var transitions = new List<Transition>();
        for (int i = 0; i < n; i++)
            transitions.Add(new Transition(q[i], a, q[(i + 1) % n]));
        return new DFA(transitions, q[0], $"Cycle({n})");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void CernyAutomata_AreCompletelyReachable_AndSynchronizing(int n)
    {
        var cerny = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(n);

        Assert.True(cerny.IsCompleteAutomaton());
        Assert.True(cerny.IsSynchronizing());
        Assert.True(cerny.IsCompletelyReachable());

        var cr = cerny.CheckCompleteReachability();
        Assert.True(cr.IsComplete);
        Assert.True(cr.IsCompletelyReachable);
        Assert.Equal(n, cr.StateCount);
        Assert.Equal(2, cr.AlphabetSize);
        Assert.Empty(cr.WitnessUnreachableSubset);
        Assert.Empty(cr.MaximalWitnesses);
        Assert.Single(cr.ReductionBlocks);
        Assert.Equal(n, cr.ReductionBlocks[0].Count);
        Assert.InRange(cr.ReductionUpdates, 1, 2 * n - 2);

        var greedyReset = cerny.FindSynchronizingWord();
        Assert.True(greedyReset.IsComplete);
        Assert.True(greedyReset.IsSynchronizing);
        Assert.NotNull(greedyReset.SynchronizedState);
        Assert.Null(greedyReset.UnmergeablePair);
        Assert.True(cerny.IsSynchronizingWord(greedyReset.Word));
        Assert.True(greedyReset.Word.Count <= (n * n * n - n) / 6);
    }

    [Theory]
    [InlineData(3, 4)]
    [InlineData(4, 9)]
    [InlineData(5, 16)]
    public void CernyAutomata_ShortestSynchronizingWord_MatchesResetThreshold(int n, int expectedThreshold)
    {
        var cerny = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(n);
        var shortest = cerny.FindShortestSynchronizingWord();

        Assert.True(shortest.IsSynchronizing);
        Assert.Equal(expectedThreshold, shortest.Word.Count);
        Assert.True(cerny.IsSynchronizingWord(shortest.Word));
        var img = cerny.ImageOfWord(shortest.Word);
        Assert.Single(img);
        Assert.Equal(shortest.SynchronizedState, img[0]);
    }

    private static DFA BuildExtendedCerny(int[] extraLetter, out State[] states)
    {
        int n = extraLetter.Length;
        states = Enumerable.Range(0, n).Select(i => new State($"q{i}")).ToArray();
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var transitions = new List<Transition>();
        for (int i = 0; i < n; i++)
        {
            transitions.Add(new Transition(states[i], a, states[i == n - 1 ? 0 : i]));
            transitions.Add(new Transition(states[i], b, states[(i + 1) % n]));
            transitions.Add(new Transition(states[i], c, states[extraLetter[i]]));
        }
        return new DFA(transitions, states[0], "ExtendedCerny");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void Cerny_FindWordForSubset_ReachesEveryNonemptySubsetWithinBound(int n)
    {
        AssertAllSubsetWords(CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(n));
    }

    [Fact]
    public void FindWordForSubset_RandomCompletelyReachableAutomata_ReachEveryNonemptySubsetWithinBound()
    {
        // The Černý letters guarantee complete reachability regardless of the random third letter.
        var random = new Random(220805956);
        for (int n = 4; n <= 8; n++)
        for (int sample = 0; sample < 8; sample++)
        {
            var extraLetter = Enumerable.Range(0, n).Select(_ => random.Next(n)).ToArray();
            AssertAllSubsetWords(BuildExtendedCerny(extraLetter, out _));
        }
    }

    private static void AssertAllSubsetWords(DFA dfa)
    {
        Assert.True(dfa.IsCompletelyReachable());
        var states = dfa.States.ToArray();
        int n = states.Length;

        for (int mask = 1; mask < (1 << n); mask++)
        {
            var target = new List<AbstractState>();
            for (int i = 0; i < n; i++)
            {
                if ((mask & (1 << i)) != 0)
                    target.Add(states[i]);
            }

            var res = dfa.FindWordForSubset(target, maxFallbackBfsStates: 1);
            Assert.True(res.IsReachable);
            Assert.True(SetEquals(target, res.TargetSubset));
            Assert.True(SetEquals(target, res.ReachedSubset));
            Assert.True(SetEquals(target, dfa.ImageOfWord(res.Word)));
            Assert.Equal(2 * n * (n - target.Count), res.QuadraticUpperBound);
            Assert.True(
                res.Word.Count <= res.QuadraticUpperBound,
                $"Word length {res.Word.Count} exceeded quadratic bound {res.QuadraticUpperBound} for mask {mask}.");
        }
    }

    [Theory]
    [InlineData(5, 6, 8)]
    [InlineData(5, 7, 8)]
    public void FindWordForSubset_ReusesEarlierTraceEntriesAcrossRestarts(int i, int j, int k)
    {
        // Discarding earlier phases took 52 and 41 letters respectively on these targets.
        var dfa = BuildExtendedCerny(new[] { 4, 7, 4, 5, 0, 8, 9, 6, 2, 4 }, out var q);
        var target = new[] { q[i], q[j], q[k] };
        var result = dfa.FindWordForSubset(target, maxFallbackBfsStates: 1);

        Assert.True(result.IsReachable);
        Assert.True(SetEquals(target, dfa.ImageOfWord(result.Word)));
        Assert.Equal(ShortestReachingLength(dfa, target), result.Word.Count);
    }

    private static int ShortestReachingLength(DFA dfa, IEnumerable<AbstractState> target)
    {
        var full = dfa.States.ToHashSet();
        var seen = new HashSet<HashSet<AbstractState>>(HashSet<AbstractState>.CreateSetComparer()) { full };
        var queue = new Queue<(HashSet<AbstractState> Subset, int Length)>();
        queue.Enqueue((full, 0));
        while (queue.TryDequeue(out var node))
        {
            if (node.Subset.SetEquals(target))
                return node.Length;
            foreach (var letter in dfa.Events)
            {
                var next = dfa.ApplyWordToStates(node.Subset, new[] { letter }).ToHashSet();
                if (seen.Add(next))
                    queue.Enqueue((next, node.Length + 1));
            }
        }
        throw new InvalidOperationException("Target is unreachable.");
    }

    [Fact]
    public void Cerny6_FindWordForSubset_SampledSubsets_SatisfyExactImageAndQuadraticBound()
    {
        var cerny = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(6);
        var states = cerny.States.ToArray();
        int n = states.Length;

        var sampledSubsets = new[]
        {
            new[] { states[0] },
            new[] { states[3] },
            new[] { states[5] },
            new[] { states[0], states[3] },
            new[] { states[1], states[4] },
            new[] { states[0], states[2], states[4] },
            new[] { states[1], states[2], states[5] },
            new[] { states[0], states[1], states[3], states[5] },
            new[] { states[0], states[1], states[2], states[3], states[4] },
            states
        };

        foreach (var target in sampledSubsets)
        {
            var res = cerny.FindWordForSubset(target);
            Assert.True(res.IsReachable);
            Assert.True(SetEquals(target, cerny.ImageOfWord(res.Word)));
            Assert.True(res.Word.Count <= 2 * n * (n - target.Length));
        }
    }

    [Fact]
    public void SynchronizingButNotCompletelyReachable_ConstantReset_ReportsMaximalWitness()
    {
        var dfa = BuildConstantResetAutomaton(4);

        Assert.True(dfa.IsCompleteAutomaton());
        Assert.True(dfa.IsSynchronizing());
        Assert.False(dfa.IsCompletelyReachable());

        var cr = dfa.CheckCompleteReachability();
        Assert.True(cr.IsComplete);
        Assert.False(cr.IsCompletelyReachable);
        Assert.Equal(3, cr.WitnessUnreachableSubset.Count);
        Assert.NotEmpty(cr.MaximalWitnesses);

        // Verify the reported witness is genuinely unreachable via fallback subset BFS.
        var subsetRes = dfa.FindWordForSubset(cr.WitnessUnreachableSubset);
        Assert.False(subsetRes.IsReachable);
        Assert.Empty(subsetRes.Word);
    }

    [Fact]
    public void SynchronizingButNotCompletelyReachable_AllNMinus1Reachable_DetectsSize2MaximalWitness()
    {
        var dfa = BuildSyncButNotCompletelyReachable_AllNMinus1Reachable();

        Assert.True(dfa.IsSynchronizing());
        var sync = dfa.FindSynchronizingWord();
        Assert.True(sync.IsSynchronizing);
        Assert.True(dfa.IsSynchronizingWord(sync.Word));

        var cr = dfa.CheckCompleteReachability();
        Assert.True(cr.IsComplete);
        Assert.False(cr.IsCompletelyReachable);
        Assert.Equal(2, cr.WitnessUnreachableSubset.Count);

        var expectedWitness = dfa.States.Where(s => s.ToString() == "q2" || s.ToString() == "q3").ToArray();
        Assert.True(SetEquals(expectedWitness, cr.WitnessUnreachableSubset));

        // Confirm witness is unreachable while every 3-subset IS reachable.
        Assert.False(dfa.FindWordForSubset(cr.WitnessUnreachableSubset).IsReachable);
        var states = dfa.States.ToArray();
        for (int omit = 0; omit < 4; omit++)
        {
            var threeSet = states.Where((_, idx) => idx != omit).ToArray();
            var res = dfa.FindWordForSubset(threeSet);
            Assert.True(res.IsReachable);
            Assert.True(SetEquals(threeSet, dfa.ImageOfWord(res.Word)));
        }
    }

    [Fact]
    public void NonSynchronizingAutomaton_ReportsNotSynchronizing_AndNotCompletelyReachable()
    {
        var cycle = BuildPureCycleAutomaton(4, markFirst: false);

        Assert.True(cycle.IsCompleteAutomaton());
        Assert.False(cycle.IsSynchronizing());
        Assert.False(cycle.IsCompletelyReachable());

        var syncRes = cycle.FindSynchronizingWord();
        Assert.True(syncRes.IsComplete);
        Assert.False(syncRes.IsSynchronizing);
        Assert.NotNull(syncRes.UnmergeablePair);
        Assert.NotEqual(syncRes.UnmergeablePair.Item1, syncRes.UnmergeablePair.Item2);

        var cr = cycle.CheckCompleteReachability();
        Assert.False(cr.IsCompletelyReachable);
        Assert.Equal(3, cr.WitnessUnreachableSubset.Count);
    }

    [Fact]
    public void IncompleteAndSingleStateAutomata_HandledCleanly()
    {
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var a = new Event("a", Controllability.Controllable);
        var incomplete = new DFA(new[] { new Transition(q0, a, q1) }, q0, "Incomplete");

        Assert.False(incomplete.IsCompleteAutomaton());
        Assert.False(incomplete.IsSynchronizing());
        Assert.False(incomplete.IsCompletelyReachable());
        Assert.False(incomplete.CheckCompleteReachability().IsComplete);
        Assert.False(incomplete.FindSynchronizingWord().IsComplete);
        Assert.False(incomplete.FindHomingWord().IsComplete);
        var incompleteGame = incomplete.SolveSynchronizationGame();
        Assert.False(incompleteGame.IsComplete);
        Assert.False(incompleteGame.ArenaLimitExceeded);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, incompleteGame.Winner);
        Assert.Null(incompleteGame.WinningStrategy);

        var single = new DFA(new[] { new Transition(q0, a, q0) }, q0, "Single");
        Assert.True(single.IsCompleteAutomaton());
        Assert.True(single.IsSynchronizing());
        Assert.True(single.IsCompletelyReachable());
        Assert.Empty(single.FindSynchronizingWord().Word);
        Assert.True(single.FindHomingWord().HasHomingWord);
        Assert.Empty(single.FindHomingWord().Word);

        var singleGame = single.SolveSynchronizationGame();
        Assert.True(singleGame.IsComplete);
        Assert.Equal(SynchronizationGamePlayer.Synchronizer, singleGame.Winner);
        Assert.Equal(0, singleGame.WorstCaseMovesToSynchronize);
    }

    [Fact]
    public void HomingWord_FindsPresetHomingSequence_EvenWhenNotSynchronizing()
    {
        // A 4-cycle with q0 marked is NOT synchronizing, yet has a preset homing word (e.g. a, a, a).
        var markedCycle = BuildPureCycleAutomaton(4, markFirst: true);
        Assert.False(markedCycle.IsSynchronizing());

        var homing = markedCycle.FindHomingWord();
        Assert.True(homing.IsComplete);
        Assert.True(homing.HasHomingWord);
        Assert.Null(homing.IndistinguishablePair);
        Assert.True(markedCycle.IsHomingWord(homing.Word));

        // A 4-cycle with all states unmarked has NO homing word.
        var unmarkedCycle = BuildPureCycleAutomaton(4, markFirst: false);
        var noHoming = unmarkedCycle.FindHomingWord();
        Assert.True(noHoming.IsComplete);
        Assert.False(noHoming.HasHomingWord);
        Assert.NotNull(noHoming.IndistinguishablePair);
    }

    [Fact]
    public void SynchronizationGame_SynchronizerWins_OnConstantResetAndMultiMoveAutomaton_VerifiedExhaustively()
    {
        // 1. Constant-reset automaton: Synchronizer wins in 1 move by playing 'r'.
        var constReset = BuildConstantResetAutomaton(4);
        var res1 = constReset.SolveSynchronizationGame();
        Assert.True(res1.IsComplete);
        Assert.False(res1.ArenaLimitExceeded);
        Assert.Equal(SynchronizationGamePlayer.Synchronizer, res1.Winner);
        Assert.Equal(1, res1.WorstCaseMovesToSynchronize);
        Assert.True(constReset.VerifySynchronizerWinningStrategy(res1.WinningStrategy, maxMoves: 1));

        // 2. Multi-move synchronizing game (a: q2->q1, q1->q0, q0->q0; b: q0<->q1, q2->q2).
        // Sync plays a -> {q0,q1}; Spoiler delays with b -> {q0,q1}; Sync plays a -> {q0}. Worst-case = 3 plies.
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var q2 = new State("q2");
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var multiMove = new DFA(
            new[]
            {
                new Transition(q0, a, q0), new Transition(q1, a, q0), new Transition(q2, a, q1),
                new Transition(q0, b, q1), new Transition(q1, b, q0), new Transition(q2, b, q2),
            },
            q0,
            "MultiMoveSyncGame");

        var resMulti = multiMove.SolveSynchronizationGame();
        Assert.True(resMulti.IsComplete);
        Assert.False(resMulti.ArenaLimitExceeded);
        Assert.Equal(SynchronizationGamePlayer.Synchronizer, resMulti.Winner);
        Assert.Equal(3, resMulti.WorstCaseMovesToSynchronize);
        Assert.True(multiMove.VerifySynchronizerWinningStrategy(
            resMulti.WinningStrategy,
            resMulti.Options,
            resMulti.WorstCaseMovesToSynchronize));

        Assert.True(resMulti.WinningStrategy.TryGetWorstCaseMovesToWin(multiMove.States, out int startMoves));
        Assert.Equal(3, startMoves);

        // Simulate against every constant Spoiler policy and verify Synchronizer always wins within worst-case bound.
        foreach (var spoilerEv in multiMove.Events)
        {
            var sim = multiMove.SimulateSynchronizationGame(
                active => resMulti.WinningStrategy.ChooseMove(active),
                _ => spoilerEv,
                resMulti.Options);
            Assert.Equal(SynchronizationGamePlayer.Synchronizer, sim.Winner);
            Assert.True(sim.ReachedSingleton);
            Assert.Single(sim.FinalStates);
            Assert.True(sim.TotalMoves <= resMulti.WorstCaseMovesToSynchronize!.Value);
        }
    }

    [Fact]
    public void SynchronizationGame_DesynchronizerWins_OnSynchronizingCerny3Automaton()
    {
        // Classic result (Fominykh, Martyugin & Volkov, 2013): Cerny(3) is synchronizing,
        // yet Desynchronizer wins the alternating-turn synchronization game by keeping the active set at {q0, q1}.
        var c3 = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(3);
        Assert.True(c3.IsSynchronizing());

        var resC3 = c3.SolveSynchronizationGame();
        Assert.True(resC3.IsComplete);
        Assert.False(resC3.ArenaLimitExceeded);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, resC3.Winner);
        Assert.Null(resC3.WorstCaseMovesToSynchronize);
        Assert.NotNull(resC3.WinningStrategy);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, resC3.WinningStrategy.Player);

        // Verify Desynchronizer's winning strategy prevents synchronization against constant Synchronizer policies.
        foreach (var syncEv in c3.Events)
        {
            var sim = c3.SimulateSynchronizationGame(
                _ => syncEv,
                active => resC3.WinningStrategy.ChooseMove(active),
                resC3.Options);
            Assert.Equal(SynchronizationGamePlayer.Desynchronizer, sim.Winner);
            Assert.False(sim.ReachedSingleton);
            Assert.True(sim.ReachedCycle);
        }
    }

    [Fact]
    public void SynchronizationGame_DesynchronizerWins_OnNonSynchronizingAutomaton()
    {
        var cycle = BuildPureCycleAutomaton(4, markFirst: true);
        var res = cycle.SolveSynchronizationGame();

        Assert.True(res.IsComplete);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, res.Winner);
        Assert.Null(res.WorstCaseMovesToSynchronize);
        Assert.NotNull(res.WinningStrategy);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, res.WinningStrategy.Player);

        var onlyEvent = cycle.Events.First();
        var sim = cycle.SimulateSynchronizationGame(
            _ => onlyEvent,
            active => res.WinningStrategy.ChooseMove(active),
            res.Options);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, sim.Winner);
        Assert.False(sim.ReachedSingleton);
        Assert.True(sim.ReachedCycle);
    }

    [Fact]
    public void SynchronizationGame_PartitionedAlphabets_AndAdversarialDisturbanceMode()
    {
        // Build a 3-state synchronizing DFA:
        // a: q2 -> q0, fixes q0, q1 (merges {q0, q2} only)
        // b: swaps q0 <-> q1, fixes q2
        // c: q1 -> q0, fixes q0, q2 (merges {q0, q1})
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1");
        var q2 = new State("q2");
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);

        var dfa = new DFA(
            new[]
            {
                new Transition(q0, a, q0), new Transition(q1, a, q1), new Transition(q2, a, q0),
                new Transition(q0, b, q1), new Transition(q1, b, q0), new Transition(q2, b, q2),
                new Transition(q0, c, q0), new Transition(q1, c, q0), new Transition(q2, c, q2),
            },
            q0,
            "PartitionedGame");

        Assert.True(dfa.IsSynchronizing());

        // Partition 1: Synchronizer has {a}, Desynchronizer has {b}.
        // Active set shrinks from {q0,q1,q2} to {q0,q1}, and neither a nor b can merge {q0,q1} -> Desynchronizer wins!
        var optsDesyncWins = new SynchronizationGameOptions
        {
            SynchronizerAlphabet = new AbstractEvent[] { a },
            DesynchronizerAlphabet = new AbstractEvent[] { b },
            Mode = SynchronizationGameMode.AlternatingTurn
        };
        var r1 = dfa.SolveSynchronizationGame(optsDesyncWins);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, r1.Winner);
        Assert.Null(r1.WorstCaseMovesToSynchronize);

        var sim1 = dfa.SimulateSynchronizationGame(
            _ => a,
            active => r1.WinningStrategy.ChooseMove(active),
            optsDesyncWins);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, sim1.Winner);
        Assert.True(sim1.ReachedCycle);

        // Partition 2: Synchronizer has {a, c}, Desynchronizer has {b}, AdversarialDisturbance mode (can pass or play b).
        // Synchronizer plays a -> {q0, q1}; whether Spoiler plays b or passes, active set stays {q0, q1}; Synchronizer plays c -> {q0}!
        // Exact worst-case moves = 3 plies (Sync: a, Desync: b/pass, Sync: c).
        var optsSyncWins = new SynchronizationGameOptions
        {
            SynchronizerAlphabet = new AbstractEvent[] { a, c },
            DesynchronizerAlphabet = new AbstractEvent[] { b },
            Mode = SynchronizationGameMode.AdversarialDisturbance
        };
        var r2 = dfa.SolveSynchronizationGame(optsSyncWins);
        Assert.Equal(SynchronizationGamePlayer.Synchronizer, r2.Winner);
        Assert.Equal(3, r2.WorstCaseMovesToSynchronize);
        Assert.True(dfa.VerifySynchronizerWinningStrategy(r2.WinningStrategy, optsSyncWins, maxMoves: 3));

        // Simulate with Desynchronizer passing (returning null).
        var simPass = dfa.SimulateSynchronizationGame(
            active => r2.WinningStrategy.ChooseMove(active),
            _ => null,
            optsSyncWins);
        Assert.Equal(SynchronizationGamePlayer.Synchronizer, simPass.Winner);
        Assert.True(simPass.ReachedSingleton);
        Assert.Equal(3, simPass.TotalMoves);

        // Partition 3: Synchronizer has only permutation {b}, Desynchronizer has {a, c} in AdversarialDisturbance mode.
        // Desynchronizer can pass forever -> Desynchronizer wins!
        var optsPassWins = new SynchronizationGameOptions
        {
            SynchronizerAlphabet = new AbstractEvent[] { b },
            DesynchronizerAlphabet = new AbstractEvent[] { a, c },
            Mode = SynchronizationGameMode.AdversarialDisturbance
        };
        var r3 = dfa.SolveSynchronizationGame(optsPassWins);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, r3.Winner);

        var sim3 = dfa.SimulateSynchronizationGame(
            _ => b,
            active => r3.WinningStrategy.ChooseMove(active),
            optsPassWins);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, sim3.Winner);
        Assert.True(sim3.ReachedCycle);
    }

    [Fact]
    public void SynchronizationGame_ArenaLimitReportsPlaceholderEvenWhenSynchronizerCanWin()
    {
        var dfa = BuildConstantResetAutomaton(3);
        var result = dfa.SolveSynchronizationGame(new SynchronizationGameOptions { MaxArenaStates = 1 });

        Assert.True(result.IsComplete);
        Assert.True(result.ArenaLimitExceeded);
        Assert.Equal(SynchronizationGamePlayer.Desynchronizer, result.Winner);
        Assert.Null(result.WinningStrategy);
        Assert.Null(result.WorstCaseMovesToSynchronize);
        Assert.Equal(SynchronizationGamePlayer.Synchronizer, dfa.SolveSynchronizationGame().Winner);
    }

    [Fact]
    public void SynchronizationGame_ArenaLimitGuard_SetsArenaLimitExceeded()
    {
        var c4 = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(4);
        var res = c4.SolveSynchronizationGame(new SynchronizationGameOptions { MaxArenaStates = 2 });

        Assert.True(res.IsComplete);
        Assert.True(res.ArenaLimitExceeded);
        Assert.Null(res.WinningStrategy);
    }
}
