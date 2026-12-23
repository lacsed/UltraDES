using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Identifies a player in the two-player synchronization game.
/// </summary>
public enum SynchronizationGamePlayer
{
    /// <summary>
    /// Player 1 (Alice): aims to drive the active state set to a singleton <c>|S| = 1</c>.
    /// </summary>
    Synchronizer,

    /// <summary>
    /// Player 2 (Bob / Spoiler): aims to prevent synchronization indefinitely (or maximize the number of moves).
    /// </summary>
    Desynchronizer
}

/// <summary>
/// Selects the turn and disturbance rules of the synchronization game.
/// </summary>
public enum SynchronizationGameMode
{
    /// <summary>
    /// Players strictly alternate choosing one letter from their respective alphabets.
    /// </summary>
    AlternatingTurn,

    /// <summary>
    /// UltraDES extension: players alternate, but the Desynchronizer may pass (<c>null</c>) instead of
    /// applying a letter. A pass counts as one move and leaves the active subset unchanged.
    /// </summary>
    AdversarialDisturbance
}

/// <summary>
/// Configuration options for <see cref="SynchronizationGameAlgorithms.SolveSynchronizationGame"/>.
/// </summary>
/// <remarks>
/// The defaults match Fominykh, Martyugin and Volkov (IJFCS 2013) and Fernau, Haase, Hoffmann and Volkov
/// (NCMA 2024): in <see cref="SynchronizationGameMode.AlternatingTurn"/>, the Synchronizer (Alice) moves
/// first and the players alternate, each choosing a letter from the full alphabet Σ (both alphabets
/// <c>null</c>). Neither paper defines the UltraDES extensions: allowing the Desynchronizer to pass,
/// restricting either player's alphabet or letting the Desynchronizer start.
/// </remarks>
public sealed class SynchronizationGameOptions
{
    /// <summary>
    /// Gets or sets which player makes the first move from the full state set <c>Q</c>.
    /// Defaults to <see cref="SynchronizationGamePlayer.Synchronizer"/>. Starting with
    /// <see cref="SynchronizationGamePlayer.Desynchronizer"/> is an UltraDES extension.
    /// </summary>
    public SynchronizationGamePlayer FirstPlayer { get; set; } = SynchronizationGamePlayer.Synchronizer;

    /// <summary>
    /// Gets or sets the game mode. Defaults to <see cref="SynchronizationGameMode.AlternatingTurn"/>.
    /// </summary>
    public SynchronizationGameMode Mode { get; set; } = SynchronizationGameMode.AlternatingTurn;

    /// <summary>
    /// Gets or sets the subset of events available to the Synchronizer, or <c>null</c> to use the full automaton alphabet.
    /// Restricting this alphabet is an UltraDES extension.
    /// </summary>
    public IReadOnlyCollection<AbstractEvent> SynchronizerAlphabet { get; set; }

    /// <summary>
    /// Gets or sets the subset of events available to the Desynchronizer, or <c>null</c> to use the full automaton alphabet.
    /// Restricting this alphabet is an UltraDES extension.
    /// </summary>
    public IReadOnlyCollection<AbstractEvent> DesynchronizerAlphabet { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of arena states <c>(S, turn)</c> explored before stopping.
    /// Defaults to <c>100000</c>.
    /// </summary>
    /// <remarks>
    /// If another state would exceed this limit, the game is undecided. The solver sets
    /// <see cref="SynchronizationGameResult.ArenaLimitExceeded"/> to <c>true</c> and returns no strategy.
    /// Check <c>IsComplete &amp;&amp; !ArenaLimitExceeded</c> before using <see cref="SynchronizationGameResult.Winner"/>;
    /// otherwise <c>Desynchronizer</c> is only a placeholder, not a game outcome.
    /// </remarks>
    public int MaxArenaStates { get; set; } = 100000;

    internal SynchronizationGameOptions Clone()
    {
        return new SynchronizationGameOptions
        {
            FirstPlayer = FirstPlayer,
            Mode = Mode,
            SynchronizerAlphabet = SynchronizerAlphabet == null ? null : Array.AsReadOnly(SynchronizerAlphabet.ToArray()),
            DesynchronizerAlphabet = DesynchronizerAlphabet == null ? null : Array.AsReadOnly(DesynchronizerAlphabet.ToArray()),
            MaxArenaStates = MaxArenaStates
        };
    }
}

/// <summary>
/// Memoryless winning strategy for a player in the synchronization game, mapping active state subsets <c>S &lt;= Q</c>
/// to optimal moves.
/// </summary>
public sealed class SynchronizationGameStrategy
{
    private readonly IndexedDfa _dfa;
    private readonly Dictionary<StateSubset, int> _moves;
    private readonly Dictionary<StateSubset, int> _distances;

    internal SynchronizationGameStrategy(
        IndexedDfa dfa,
        SynchronizationGamePlayer player,
        Dictionary<StateSubset, int> moves,
        Dictionary<StateSubset, int> distances)
    {
        _dfa = dfa;
        Player = player;
        _moves = moves;
        _distances = distances;
    }

    /// <summary>Gets the player for whom this strategy is defined.</summary>
    public SynchronizationGamePlayer Player { get; }

    /// <summary>Gets the number of active state subsets covered by this strategy.</summary>
    public int StrategyStateCount => _moves.Count;

    /// <summary>
    /// Attempts to look up the strategy's move for the given <paramref name="activeStates"/>.
    /// </summary>
    /// <param name="activeStates">The current active subset of states.</param>
    /// <param name="move">
    /// When this method returns <c>true</c>, contains the chosen event, or <c>null</c> when
    /// <see cref="Player"/> is <see cref="SynchronizationGamePlayer.Desynchronizer"/> and passes in
    /// <see cref="SynchronizationGameMode.AdversarialDisturbance"/> mode.
    /// </param>
    /// <returns><c>true</c> if <paramref name="activeStates"/> is in the strategy's winning domain; otherwise <c>false</c>.</returns>
    public bool TryChooseMove(IEnumerable<AbstractState> activeStates, out AbstractEvent move)
    {
        if (activeStates == null)
            throw new ArgumentNullException(nameof(activeStates));

        if (!TryBuildSubset(activeStates, out var subset) || !_moves.TryGetValue(subset, out int evIdx))
        {
            move = null;
            return false;
        }

        move = evIdx < 0 ? null : _dfa.Events[evIdx];
        return true;
    }

    /// <summary>
    /// Returns the strategy's move for <paramref name="activeStates"/>.
    /// </summary>
    /// <param name="activeStates">The current active subset of states.</param>
    /// <returns>
    /// The chosen event, or <c>null</c> when the Desynchronizer chooses to pass in
    /// <see cref="SynchronizationGameMode.AdversarialDisturbance"/> mode.
    /// </returns>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="activeStates"/> is not in the strategy domain.</exception>
    public AbstractEvent ChooseMove(IEnumerable<AbstractState> activeStates)
    {
        if (!TryChooseMove(activeStates, out var move))
            throw new KeyNotFoundException("The specified active state set is not in this strategy's winning domain.");
        return move;
    }

    /// <summary>
    /// Attempts to retrieve the exact worst-case number of moves remaining to synchronize from
    /// <paramref name="activeStates"/> under optimal play.
    /// </summary>
    /// <param name="activeStates">The current active subset of states.</param>
    /// <param name="moves">When this method returns <c>true</c>, contains the minimax move count.</param>
    /// <returns><c>true</c> if a finite minimax distance is recorded for <paramref name="activeStates"/>; otherwise <c>false</c>.</returns>
    public bool TryGetWorstCaseMovesToWin(IEnumerable<AbstractState> activeStates, out int moves)
    {
        if (activeStates == null)
            throw new ArgumentNullException(nameof(activeStates));

        if (_distances == null || !TryBuildSubset(activeStates, out var subset))
        {
            moves = -1;
            return false;
        }

        return _distances.TryGetValue(subset, out moves);
    }

    internal bool TryChooseMoveIndex(StateSubset subset, out int eventIndex)
    {
        return _moves.TryGetValue(subset, out eventIndex);
    }

    private bool TryBuildSubset(IEnumerable<AbstractState> activeStates, out StateSubset subset)
    {
        var indices = new List<int>();
        foreach (var s in activeStates)
        {
            if (s == null || !_dfa.StateIndex.TryGetValue(s, out int idx))
            {
                subset = default;
                return false;
            }
            indices.Add(idx);
        }
        subset = StateSubset.FromIndices(indices, _dfa.StateCount);
        return true;
    }
}

/// <summary>
/// Outcome of solving the two-player synchronization game on a deterministic finite automaton.
/// </summary>
public sealed class SynchronizationGameResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SynchronizationGameResult"/> class.
    /// </summary>
    /// <param name="winner">The winner from <c>(Q, FirstPlayer)</c>, or the <c>Desynchronizer</c> placeholder if undecided.</param>
    /// <param name="isComplete">Whether the input automaton is complete.</param>
    /// <param name="arenaLimitExceeded">Whether arena exploration stopped due to <see cref="SynchronizationGameOptions.MaxArenaStates"/>.</param>
    /// <param name="worstCaseMovesToSynchronize">Exact minimax move count to reach a singleton when Synchronizer wins, or <c>null</c>.</param>
    /// <param name="arenaStateCount">Total number of reachable <c>(S, turn)</c> arena states explored.</param>
    /// <param name="synchronizerWinningStateCount">Number of arena states in the Synchronizer's winning region.</param>
    /// <param name="desynchronizerWinningStateCount">Number of arena states in the Desynchronizer's winning region.</param>
    /// <param name="winningStrategy">A callable winning strategy for <paramref name="winner"/>, or <c>null</c> if incomplete/truncated.</param>
    /// <param name="options">Snapshot of the options used to solve the game.</param>
    public SynchronizationGameResult(
        SynchronizationGamePlayer winner,
        bool isComplete,
        bool arenaLimitExceeded,
        int? worstCaseMovesToSynchronize,
        int arenaStateCount,
        int synchronizerWinningStateCount,
        int desynchronizerWinningStateCount,
        SynchronizationGameStrategy winningStrategy,
        SynchronizationGameOptions options)
    {
        Winner = winner;
        IsComplete = isComplete;
        ArenaLimitExceeded = arenaLimitExceeded;
        WorstCaseMovesToSynchronize = worstCaseMovesToSynchronize;
        ArenaStateCount = arenaStateCount;
        SynchronizerWinningStateCount = synchronizerWinningStateCount;
        DesynchronizerWinningStateCount = desynchronizerWinningStateCount;
        WinningStrategy = winningStrategy;
        Options = options;
    }

    /// <summary>
    /// Gets the winner from <c>Q</c> only when <see cref="IsComplete"/> is <c>true</c> and
    /// <see cref="ArenaLimitExceeded"/> is <c>false</c>. Check both flags first. Otherwise the game is
    /// undecided: <see cref="SynchronizationGamePlayer.Desynchronizer"/> is a placeholder that conveys
    /// no information about who wins, and <see cref="WinningStrategy"/> is <c>null</c>.
    /// </summary>
    public SynchronizationGamePlayer Winner { get; }

    /// <summary>
    /// Gets whether the input automaton is complete, not whether exploration finished. For an incomplete
    /// automaton the solver returns no strategy and uses <c>Desynchronizer</c> as a placeholder.
    /// </summary>
    public bool IsComplete { get; }

    /// <summary>
    /// Gets whether another arena state would have exceeded <see cref="SynchronizationGameOptions.MaxArenaStates"/>.
    /// If <c>true</c>, the game is undecided, <see cref="WinningStrategy"/> is <c>null</c> and the
    /// <c>Desynchronizer</c> value of <see cref="Winner"/> is only a placeholder. Check that this flag is
    /// <c>false</c> and <see cref="IsComplete"/> is <c>true</c> before interpreting the winner.
    /// </summary>
    public bool ArenaLimitExceeded { get; }

    /// <summary>
    /// Gets the exact worst-case number of moves (plies) required by the Synchronizer to reach a singleton under
    /// optimal play by both players, or <c>null</c> if the Desynchronizer wins (or exploration was truncated).
    /// </summary>
    public int? WorstCaseMovesToSynchronize { get; }

    /// <summary>Gets the number of reachable arena states <c>(S, turn)</c> explored.</summary>
    public int ArenaStateCount { get; }

    /// <summary>Gets the number of arena states in the Synchronizer's winning region.</summary>
    public int SynchronizerWinningStateCount { get; }

    /// <summary>Gets the number of arena states in the Desynchronizer's winning region.</summary>
    public int DesynchronizerWinningStateCount { get; }

    /// <summary>Gets a memoryless winning strategy for <see cref="Winner"/>, or <c>null</c> if undecided.</summary>
    public SynchronizationGameStrategy WinningStrategy { get; }

    /// <summary>Gets a snapshot of the options used to solve the game.</summary>
    public SynchronizationGameOptions Options { get; }
}

/// <summary>
/// Records a single ply in a simulated synchronization game.
/// </summary>
public sealed class SynchronizationGameMove
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SynchronizationGameMove"/> class.
    /// </summary>
    /// <param name="step">One-based ply index.</param>
    /// <param name="player">The player who moved.</param>
    /// <param name="ev">The event played, or <c>null</c> if Desynchronizer passed.</param>
    /// <param name="resultingStates">The active state subset immediately after the move.</param>
    public SynchronizationGameMove(
        int step,
        SynchronizationGamePlayer player,
        AbstractEvent ev,
        IReadOnlyList<AbstractState> resultingStates)
    {
        Step = step;
        Player = player;
        Event = ev;
        ResultingStates = resultingStates;
    }

    /// <summary>Gets the one-based ply index.</summary>
    public int Step { get; }

    /// <summary>Gets the player who made this move.</summary>
    public SynchronizationGamePlayer Player { get; }

    /// <summary>Gets the event played, or <c>null</c> if the Desynchronizer passed.</summary>
    public AbstractEvent Event { get; }

    /// <summary>Gets the active state set immediately after this move.</summary>
    public IReadOnlyList<AbstractState> ResultingStates { get; }
}

/// <summary>
/// Outcome of simulating a synchronization game between two player policies.
/// </summary>
public sealed class SynchronizationGameSimulationResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SynchronizationGameSimulationResult"/> class.
    /// </summary>
    /// <param name="winner">The winner of the simulated play.</param>
    /// <param name="reachedSingleton">Whether the active state set reached size 1.</param>
    /// <param name="reachedCycle">Whether a configuration <c>(S, turn)</c> repeated without reaching a singleton.</param>
    /// <param name="totalMoves">The total number of plies played.</param>
    /// <param name="history">The sequence of moves played.</param>
    /// <param name="finalStates">The active state set at termination.</param>
    public SynchronizationGameSimulationResult(
        SynchronizationGamePlayer winner,
        bool reachedSingleton,
        bool reachedCycle,
        int totalMoves,
        IReadOnlyList<SynchronizationGameMove> history,
        IReadOnlyList<AbstractState> finalStates)
    {
        Winner = winner;
        ReachedSingleton = reachedSingleton;
        ReachedCycle = reachedCycle;
        TotalMoves = totalMoves;
        History = history;
        FinalStates = finalStates;
    }

    /// <summary>Gets the winner of the simulated play.</summary>
    public SynchronizationGamePlayer Winner { get; }

    /// <summary>Gets a value indicating whether a singleton state set was reached.</summary>
    public bool ReachedSingleton { get; }

    /// <summary>Gets a value indicating whether the simulation detected a repeated <c>(S, turn)</c> configuration.</summary>
    public bool ReachedCycle { get; }

    /// <summary>Gets the total number of moves (plies) executed.</summary>
    public int TotalMoves { get; }

    /// <summary>Gets the full move history of the simulation.</summary>
    public IReadOnlyList<SynchronizationGameMove> History { get; }

    /// <summary>Gets the active state subset when the simulation ended.</summary>
    public IReadOnlyList<AbstractState> FinalStates { get; }
}

/// <summary>
/// Exact attractor solver, winning strategy extractor, and simulator for two-player synchronization games on DFAs.
/// </summary>
/// <remarks>
/// <para>
/// References:
/// </para>
/// <list type="bullet">
/// <item>
/// <description>
/// H. Fernau, C. Haase, S. Hoffmann, and M. Volkov, "Winning Strategies for the Synchronization Game on Subclasses of Finite Automata",
/// <em>NCMA 2024</em>, arXiv:2409.06971.
/// </description>
/// </item>
/// <item>
/// <description>
/// F. M. Fominykh, P. V. Martyugin, and M. V. Volkov, "P(l)aying for Synchronization",
/// <em>International Journal of Foundations of Computer Science</em> 24(6), 765–780, 2013.
/// </description>
/// </item>
/// </list>
/// </remarks>
public static class SynchronizationGameAlgorithms
{
    private readonly struct ArenaNode : IEquatable<ArenaNode>
    {
        public StateSubset Subset { get; }
        public SynchronizationGamePlayer Turn { get; }

        public ArenaNode(StateSubset subset, SynchronizationGamePlayer turn)
        {
            Subset = subset;
            Turn = turn;
        }

        public bool Equals(ArenaNode other) => Turn == other.Turn && Subset.Equals(other.Subset);
        public override bool Equals(object obj) => obj is ArenaNode other && Equals(other);
        public override int GetHashCode() => unchecked((Subset.GetHashCode() * 397) ^ (int)Turn);
    }

    /// <summary>
    /// Solves the two-player synchronization game on <paramref name="automaton"/> by exact attractor computation
    /// on the reachable subset-game arena.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="options">Optional game configuration (turn order, mode, player alphabets, arena state limit).</param>
    /// <returns>
    /// Check <c>IsComplete &amp;&amp; !ArenaLimitExceeded</c> before interpreting <see cref="SynchronizationGameResult.Winner"/>.
    /// If both conditions hold, the result gives the winner, a winning strategy and, for a Synchronizer win,
    /// the exact minimax move count. An incomplete automaton (<c>IsComplete = false</c>) or truncated exploration
    /// (<c>ArenaLimitExceeded = true</c>) leaves the game undecided. In either case <c>Winner = Desynchronizer</c>
    /// is a placeholder that says nothing about the outcome, and <c>WinningStrategy</c> is <c>null</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <see cref="SynchronizationGameOptions.MaxArenaStates"/> is not positive.</exception>
    /// <exception cref="ArgumentException">Thrown when a player alphabet contains an event outside <paramref name="automaton"/>.</exception>
    public static SynchronizationGameResult SolveSynchronizationGame(
        this DFA automaton,
        SynchronizationGameOptions options = null)
    {
        if (automaton == null)
            throw new ArgumentNullException(nameof(automaton));

        var opts = (options ?? new SynchronizationGameOptions()).Clone();
        if (opts.MaxArenaStates <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxArenaStates must be positive.");

        var dfa = IndexedDfa.From(automaton);
        if (!dfa.IsComplete)
        {
            return new SynchronizationGameResult(
                winner: SynchronizationGamePlayer.Desynchronizer,
                isComplete: false,
                arenaLimitExceeded: false,
                worstCaseMovesToSynchronize: null,
                arenaStateCount: 0,
                synchronizerWinningStateCount: 0,
                desynchronizerWinningStateCount: 0,
                winningStrategy: null,
                options: opts);
        }

        var syncAlphabet = ResolvePlayerAlphabet(dfa, opts.SynchronizerAlphabet, nameof(opts.SynchronizerAlphabet));
        var desyncAlphabet = ResolvePlayerAlphabet(dfa, opts.DesynchronizerAlphabet, nameof(opts.DesynchronizerAlphabet));
        bool allowDesyncPass = opts.Mode == SynchronizationGameMode.AdversarialDisturbance;

        var startSubset = StateSubset.Full(dfa.StateCount);
        var startNode = new ArenaNode(startSubset, opts.FirstPlayer);

        // 1. Explore reachable arena states via BFS.
        var nodeToId = new Dictionary<ArenaNode, int>();
        var nodes = new List<ArenaNode>();
        var outEdges = new List<List<(int TargetId, int EventIdx)>>();
        var inEdges = new List<List<(int SourceId, int EventIdx)>>();

        int GetOrAddNode(ArenaNode node, out bool added)
        {
            if (nodeToId.TryGetValue(node, out int id))
            {
                added = false;
                return id;
            }
            id = nodes.Count;
            nodeToId[node] = id;
            nodes.Add(node);
            outEdges.Add(new List<(int, int)>());
            inEdges.Add(new List<(int, int)>());
            added = true;
            return id;
        }

        var queue = new Queue<int>();
        int startId = GetOrAddNode(startNode, out _);
        queue.Enqueue(startId);

        bool truncated = false;
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            var node = nodes[u];
            if (node.Subset.Count <= 1)
                continue; // Terminal Synchronizer-winning state.

            var nextTurn = node.Turn == SynchronizationGamePlayer.Synchronizer
                ? SynchronizationGamePlayer.Desynchronizer
                : SynchronizationGamePlayer.Synchronizer;

            var allowed = node.Turn == SynchronizationGamePlayer.Synchronizer ? syncAlphabet : desyncAlphabet;
            for (int i = 0; i < allowed.Length; i++)
            {
                int evIdx = allowed[i];
                var nextSub = dfa.ApplyEvent(node.Subset, evIdx);
                var nextNode = new ArenaNode(nextSub, nextTurn);
                if (!nodeToId.ContainsKey(nextNode) && nodes.Count >= opts.MaxArenaStates)
                {
                    truncated = true;
                    break;
                }
                int v = GetOrAddNode(nextNode, out bool added);
                outEdges[u].Add((v, evIdx));
                inEdges[v].Add((u, evIdx));
                if (added)
                    queue.Enqueue(v);
            }

            if (truncated)
                break;

            if (allowDesyncPass && node.Turn == SynchronizationGamePlayer.Desynchronizer)
            {
                var nextNode = new ArenaNode(node.Subset, nextTurn);
                if (!nodeToId.ContainsKey(nextNode) && nodes.Count >= opts.MaxArenaStates)
                {
                    truncated = true;
                    break;
                }
                int v = GetOrAddNode(nextNode, out bool added);
                outEdges[u].Add((v, -1)); // -1 represents pass (no disturbance).
                inEdges[v].Add((u, -1));
                if (added)
                    queue.Enqueue(v);
            }
        }

        if (truncated)
        {
            return new SynchronizationGameResult(
                winner: SynchronizationGamePlayer.Desynchronizer,
                isComplete: true,
                arenaLimitExceeded: true,
                worstCaseMovesToSynchronize: null,
                arenaStateCount: nodes.Count,
                synchronizerWinningStateCount: 0,
                desynchronizerWinningStateCount: 0,
                winningStrategy: null,
                options: opts);
        }

        // 2. Exact minimax reachability attractor via backward BFS.
        int totalNodes = nodes.Count;
        var syncWins = new bool[totalNodes];
        var dist = new int[totalNodes];
        var bestMove = new int[totalNodes];
        var remainingDesyncChoices = new int[totalNodes];

        var bfsQueue = new Queue<int>();
        for (int i = 0; i < totalNodes; i++)
        {
            dist[i] = -1;
            bestMove[i] = int.MinValue;
            if (nodes[i].Subset.Count <= 1)
            {
                syncWins[i] = true;
                dist[i] = 0;
                bfsQueue.Enqueue(i);
            }
            else if (nodes[i].Turn == SynchronizationGamePlayer.Desynchronizer)
            {
                remainingDesyncChoices[i] = outEdges[i].Count;
                if (remainingDesyncChoices[i] == 0)
                {
                    // Desynchronizer has no legal moves at all: Synchronizer wins immediately.
                    syncWins[i] = true;
                    dist[i] = 0;
                    bfsQueue.Enqueue(i);
                }
            }
        }

        while (bfsQueue.Count > 0)
        {
            int v = bfsQueue.Dequeue();
            int nextDist = dist[v] + 1;
            var incoming = inEdges[v];
            for (int i = 0; i < incoming.Count; i++)
            {
                var (u, evIdx) = incoming[i];
                if (syncWins[u])
                    continue;

                if (nodes[u].Turn == SynchronizationGamePlayer.Synchronizer)
                {
                    syncWins[u] = true;
                    dist[u] = nextDist;
                    bestMove[u] = evIdx;
                    bfsQueue.Enqueue(u);
                }
                else
                {
                    remainingDesyncChoices[u]--;
                    if (remainingDesyncChoices[u] == 0)
                    {
                        syncWins[u] = true;
                        dist[u] = nextDist;
                        bestMove[u] = evIdx; // Last (delay-maximizing) successor.
                        bfsQueue.Enqueue(u);
                    }
                }
            }
        }

        int syncWinCount = 0;
        for (int i = 0; i < totalNodes; i++)
        {
            if (syncWins[i])
                syncWinCount++;
        }
        int desyncWinCount = totalNodes - syncWinCount;

        var winner = syncWins[startId]
            ? SynchronizationGamePlayer.Synchronizer
            : SynchronizationGamePlayer.Desynchronizer;

        SynchronizationGameStrategy strategy;
        if (winner == SynchronizationGamePlayer.Synchronizer)
        {
            var moveMap = new Dictionary<StateSubset, int>();
            var distMap = new Dictionary<StateSubset, int>();
            for (int i = 0; i < totalNodes; i++)
            {
                if (syncWins[i] && nodes[i].Turn == SynchronizationGamePlayer.Synchronizer && nodes[i].Subset.Count > 1)
                {
                    moveMap[nodes[i].Subset] = bestMove[i];
                    distMap[nodes[i].Subset] = dist[i];
                }
            }
            strategy = new SynchronizationGameStrategy(dfa, SynchronizationGamePlayer.Synchronizer, moveMap, distMap);
        }
        else
        {
            var moveMap = new Dictionary<StateSubset, int>();
            for (int i = 0; i < totalNodes; i++)
            {
                if (!syncWins[i] && nodes[i].Turn == SynchronizationGamePlayer.Desynchronizer && nodes[i].Subset.Count > 1)
                {
                    var edges = outEdges[i];
                    for (int j = 0; j < edges.Count; j++)
                    {
                        if (!syncWins[edges[j].TargetId])
                        {
                            moveMap[nodes[i].Subset] = edges[j].EventIdx;
                            break;
                        }
                    }
                }
            }
            strategy = new SynchronizationGameStrategy(dfa, SynchronizationGamePlayer.Desynchronizer, moveMap, null);
        }

        return new SynchronizationGameResult(
            winner: winner,
            isComplete: true,
            arenaLimitExceeded: false,
            worstCaseMovesToSynchronize: syncWins[startId] ? (int?)dist[startId] : null,
            arenaStateCount: totalNodes,
            synchronizerWinningStateCount: syncWinCount,
            desynchronizerWinningStateCount: desyncWinCount,
            winningStrategy: strategy,
            options: opts);
    }

    /// <summary>
    /// Simulates a play of the synchronization game between two caller-supplied policies.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="synchronizerPolicy">Policy choosing an event for the Synchronizer given the current active state set.</param>
    /// <param name="desynchronizerPolicy">
    /// Policy choosing an event (or <c>null</c> to pass in <see cref="SynchronizationGameMode.AdversarialDisturbance"/> mode)
    /// for the Desynchronizer given the current active state set.
    /// </param>
    /// <param name="options">Optional game configuration.</param>
    /// <param name="maxSteps">Maximum number of plies before terminating in favor of the Desynchronizer.</param>
    /// <returns>A <see cref="SynchronizationGameSimulationResult"/> recording the full move history and outcome.</returns>
    public static SynchronizationGameSimulationResult SimulateSynchronizationGame(
        this DFA automaton,
        Func<IReadOnlyList<AbstractState>, AbstractEvent> synchronizerPolicy,
        Func<IReadOnlyList<AbstractState>, AbstractEvent> desynchronizerPolicy,
        SynchronizationGameOptions options = null,
        int maxSteps = 10000)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (synchronizerPolicy == null) throw new ArgumentNullException(nameof(synchronizerPolicy));
        if (desynchronizerPolicy == null) throw new ArgumentNullException(nameof(desynchronizerPolicy));
        if (maxSteps <= 0) throw new ArgumentOutOfRangeException(nameof(maxSteps), "maxSteps must be positive.");

        var opts = (options ?? new SynchronizationGameOptions()).Clone();
        var dfa = IndexedDfa.From(automaton);
        if (!dfa.IsComplete)
            throw new InvalidOperationException("Cannot simulate synchronization game on an incomplete automaton.");

        var syncAllowed = new HashSet<int>(ResolvePlayerAlphabet(dfa, opts.SynchronizerAlphabet, nameof(opts.SynchronizerAlphabet)));
        var desyncAllowed = new HashSet<int>(ResolvePlayerAlphabet(dfa, opts.DesynchronizerAlphabet, nameof(opts.DesynchronizerAlphabet)));
        bool allowDesyncPass = opts.Mode == SynchronizationGameMode.AdversarialDisturbance;

        var current = StateSubset.Full(dfa.StateCount);
        var turn = opts.FirstPlayer;
        var history = new List<SynchronizationGameMove>();
        var visited = new HashSet<ArenaNode>();

        if (current.Count <= 1)
        {
            return new SynchronizationGameSimulationResult(
                SynchronizationGamePlayer.Synchronizer,
                reachedSingleton: true,
                reachedCycle: false,
                totalMoves: 0,
                history: Array.AsReadOnly(Array.Empty<SynchronizationGameMove>()),
                finalStates: dfa.ToStateList(current));
        }

        for (int step = 1; step <= maxSteps; step++)
        {
            var config = new ArenaNode(current, turn);
            if (!visited.Add(config))
            {
                return new SynchronizationGameSimulationResult(
                    SynchronizationGamePlayer.Desynchronizer,
                    reachedSingleton: false,
                    reachedCycle: true,
                    totalMoves: history.Count,
                    history: Array.AsReadOnly(history.ToArray()),
                    finalStates: dfa.ToStateList(current));
            }

            var currentStates = dfa.ToStateList(current);
            AbstractEvent chosen = turn == SynchronizationGamePlayer.Synchronizer
                ? synchronizerPolicy(currentStates)
                : desynchronizerPolicy(currentStates);

            if (chosen == null)
            {
                if (turn == SynchronizationGamePlayer.Desynchronizer && allowDesyncPass)
                {
                    history.Add(new SynchronizationGameMove(step, turn, null, currentStates));
                }
                else
                {
                    throw new InvalidOperationException(
                        $"Player {turn} returned a null move, which is only permitted for Desynchronizer in AdversarialDisturbance mode.");
                }
            }
            else
            {
                if (!dfa.EventIndex.TryGetValue(chosen, out int evIdx))
                    throw new ArgumentException($"Event '{chosen}' does not belong to automaton '{automaton.Name}'.");

                var allowedSet = turn == SynchronizationGamePlayer.Synchronizer ? syncAllowed : desyncAllowed;
                if (!allowedSet.Contains(evIdx))
                    throw new InvalidOperationException($"Event '{chosen}' is not in {turn}'s allowed alphabet.");

                current = dfa.ApplyEvent(current, evIdx);
                history.Add(new SynchronizationGameMove(step, turn, chosen, dfa.ToStateList(current)));
            }

            if (current.Count <= 1)
            {
                return new SynchronizationGameSimulationResult(
                    SynchronizationGamePlayer.Synchronizer,
                    reachedSingleton: true,
                    reachedCycle: false,
                    totalMoves: history.Count,
                    history: Array.AsReadOnly(history.ToArray()),
                    finalStates: dfa.ToStateList(current));
            }

            turn = turn == SynchronizationGamePlayer.Synchronizer
                ? SynchronizationGamePlayer.Desynchronizer
                : SynchronizationGamePlayer.Synchronizer;
        }

        return new SynchronizationGameSimulationResult(
            SynchronizationGamePlayer.Desynchronizer,
            reachedSingleton: false,
            reachedCycle: false,
            totalMoves: history.Count,
            history: Array.AsReadOnly(history.ToArray()),
            finalStates: dfa.ToStateList(current));
    }

    /// <summary>
    /// Exhaustively verifies that <paramref name="strategy"/> forces synchronization against every possible
    /// Desynchronizer move sequence.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="strategy">The Synchronizer strategy to verify.</param>
    /// <param name="options">Optional game configuration matching the game for which <paramref name="strategy"/> was computed.</param>
    /// <param name="maxMoves">Optional upper bound on the worst-case number of moves allowed to reach a singleton.</param>
    /// <returns><c>true</c> if <paramref name="strategy"/> wins against all legal Desynchronizer plays; otherwise <c>false</c>.</returns>
    public static bool VerifySynchronizerWinningStrategy(
        this DFA automaton,
        SynchronizationGameStrategy strategy,
        SynchronizationGameOptions options = null,
        int? maxMoves = null)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (strategy == null) throw new ArgumentNullException(nameof(strategy));
        if (strategy.Player != SynchronizationGamePlayer.Synchronizer)
            throw new ArgumentException("Strategy must belong to the Synchronizer.", nameof(strategy));

        var opts = (options ?? new SynchronizationGameOptions()).Clone();
        var dfa = IndexedDfa.From(automaton);
        if (!dfa.IsComplete)
            return false;

        var syncAllowed = new HashSet<int>(ResolvePlayerAlphabet(dfa, opts.SynchronizerAlphabet, nameof(opts.SynchronizerAlphabet)));
        var desyncAllowed = ResolvePlayerAlphabet(dfa, opts.DesynchronizerAlphabet, nameof(opts.DesynchronizerAlphabet));
        bool allowDesyncPass = opts.Mode == SynchronizationGameMode.AdversarialDisturbance;

        var memo = new Dictionary<ArenaNode, int>();
        var visiting = new HashSet<ArenaNode>();

        int EvaluateWorstCase(ArenaNode node)
        {
            if (node.Subset.Count <= 1)
                return 0;
            if (memo.TryGetValue(node, out int cached))
                return cached;
            if (!visiting.Add(node))
                return -1; // Cycle reachable -> Desynchronizer can stall forever.

            int result;
            if (node.Turn == SynchronizationGamePlayer.Synchronizer)
            {
                if (!strategy.TryChooseMoveIndex(node.Subset, out int evIdx) || evIdx < 0 || !syncAllowed.Contains(evIdx))
                {
                    result = -1;
                }
                else
                {
                    var nextSub = dfa.ApplyEvent(node.Subset, evIdx);
                    int subDist = EvaluateWorstCase(new ArenaNode(nextSub, SynchronizationGamePlayer.Desynchronizer));
                    result = subDist < 0 ? -1 : subDist + 1;
                }
            }
            else
            {
                int worst = 0;
                bool ok = true;
                for (int i = 0; i < desyncAllowed.Length; i++)
                {
                    var nextSub = dfa.ApplyEvent(node.Subset, desyncAllowed[i]);
                    int subDist = EvaluateWorstCase(new ArenaNode(nextSub, SynchronizationGamePlayer.Synchronizer));
                    if (subDist < 0)
                    {
                        ok = false;
                        break;
                    }
                    if (subDist + 1 > worst)
                        worst = subDist + 1;
                }

                if (ok && allowDesyncPass)
                {
                    int passDist = EvaluateWorstCase(new ArenaNode(node.Subset, SynchronizationGamePlayer.Synchronizer));
                    if (passDist < 0)
                        ok = false;
                    else if (passDist + 1 > worst)
                        worst = passDist + 1;
                }

                result = ok ? worst : -1;
            }

            visiting.Remove(node);
            memo[node] = result;
            return result;
        }

        int worstCase = EvaluateWorstCase(new ArenaNode(StateSubset.Full(dfa.StateCount), opts.FirstPlayer));
        if (worstCase < 0)
            return false;
        if (maxMoves.HasValue && worstCase > maxMoves.Value)
            return false;
        return true;
    }

    private static int[] ResolvePlayerAlphabet(IndexedDfa dfa, IReadOnlyCollection<AbstractEvent> alphabet, string paramName)
    {
        if (alphabet == null)
        {
            var all = new int[dfa.AlphabetSize];
            for (int i = 0; i < all.Length; i++)
                all[i] = i;
            return all;
        }

        var list = new List<int>(alphabet.Count);
        var seen = new HashSet<int>();
        foreach (var ev in alphabet)
        {
            if (ev == null || !dfa.EventIndex.TryGetValue(ev, out int idx))
                throw new ArgumentException($"Event '{ev}' does not belong to the automaton alphabet.", paramName);
            if (seen.Add(idx))
                list.Add(idx);
        }
        return list.ToArray();
    }
}
