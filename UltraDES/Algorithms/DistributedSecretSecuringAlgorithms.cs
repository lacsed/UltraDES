using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Result of decentralized conjunctive supervisory control for current-state opacity.
/// </summary>
/// <remarks>
/// See <see cref="DistributedSecretSecuringAlgorithms"/> for the distinction from distributed secret securing.
/// </remarks>
public sealed class DistributedSecretSecuringResult
{
    internal DistributedSecretSecuringResult(
        bool isFeasible,
        bool isAlreadyOpaque,
        bool isCentrallyEnforceable,
        IReadOnlyList<DecentralizedControlSite> agents,
        IReadOnlyDictionary<string, DFA> localSupervisors,
        DFA closedLoopAutomaton,
        string failureReason)
    {
        IsFeasible = isFeasible;
        IsAlreadyOpaque = isAlreadyOpaque;
        IsCentrallyEnforceable = isCentrallyEnforceable;
        Agents = agents;
        LocalSupervisors = localSupervisors;
        ClosedLoopAutomaton = closedLoopAutomaton;
        FailureReason = failureReason;
    }

    /// <summary>Gets whether the search found local supervisors enforcing current-state opacity.</summary>
    public bool IsFeasible { get; }

    /// <summary>Gets whether the uncontrolled plant already satisfies current-state opacity against the intruder.</summary>
    public bool IsAlreadyOpaque { get; }

    /// <summary>
    /// Gets whether current-state opacity can be enforced centrally using the union of all agents' controllable events.
    /// </summary>
    public bool IsCentrallyEnforceable { get; }

    /// <summary>Gets the local control agents supplied to the verification or synthesis call.</summary>
    public IReadOnlyList<DecentralizedControlSite> Agents { get; }

    /// <summary>
    /// Gets the synthesized local supervisor automaton for each agent (keyed by <see cref="DecentralizedControlSite.Name"/>),
    /// or an empty dictionary when <see cref="IsFeasible"/> is <c>false</c>. Each supervisor retains the entire
    /// plant alphabet, including events disabled everywhere, for synchronization with the plant.
    /// </summary>
    public IReadOnlyDictionary<string, DFA> LocalSupervisors { get; }

    /// <summary>
    /// Gets the closed-loop automaton <c>G || S_1 || ... || S_m</c> when <see cref="IsFeasible"/> is <c>true</c>;
    /// otherwise <c>null</c>. Current-step opacity and candidate verification recognize the original plant
    /// secrets even when distinct local observation histories require multiple copies of a plant state.
    /// </summary>
    public DFA ClosedLoopAutomaton { get; }

    /// <summary>Gets a human-readable explanation when <see cref="IsFeasible"/> is <c>false</c>; otherwise <c>null</c>.</summary>
    public string FailureReason { get; }
}

/// <summary>
/// Verifies and synthesizes decentralized conjunctive supervisory control for current-state opacity.
/// </summary>
/// <remarks>
/// <para>
/// Related work only: S. Matsui, K. Cai, and K. Rudie, "Distributed Secret Securing in Discrete-Event Systems",
/// ACC 2024, doi:10.23919/ACC60939.2024.10644775, arXiv:2402.08878, studies minimum-cost protection
/// policies for pieces of global secrets stored in local agents, not supervisory control for opacity.
/// </para>
/// <para>
/// Multiple local agents <c>A_1, ..., A_m</c> with distinct observation projections <c>P_k: Sigma* -&gt; Sigma_{o,k}*</c>
/// and local control authorities <c>Sigma_{c,k}</c> coordinate under conjunctive fusion to ensure that the
/// closed-loop system <c>G || S_1 || ... || S_m</c> is current-state opaque with respect to an intruder observing
/// <c>Sigma_{o,I}</c> and secret states <c>X_S</c>.
/// </para>
/// </remarks>
public static class DistributedSecretSecuringAlgorithms
{
    private const int DefaultMaxSearchNodes = 5000;

    /// <summary>
    /// Searches for a decentralized opacity-enforcing policy for <paramref name="plant"/> under the
    /// given local agents, and returns diagnostic details and synthesized local supervisors in <paramref name="result"/>.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="secretStates">Secret states to conceal from the intruder.</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_{o,I}</c>).</param>
    /// <param name="agents">Local control agents with their observation and control alphabets.</param>
    /// <param name="result">Receives the detailed verification and synthesis result.</param>
    /// <returns><c>true</c> if an opacity-enforcing policy was found; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a collection is invalid or agent names are duplicated.</exception>
    public static bool VerifyDistributedSecretSecuring(
        DFA plant,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        IEnumerable<DecentralizedControlSite> agents,
        out DistributedSecretSecuringResult result) =>
        SynthesizeDistributedSecretSecuring(plant, secretStates, intruderObservableEvents, agents, out result);

    /// <summary>
    /// Verifies whether a specific candidate sublanguage <paramref name="candidateSupervisor"/> secures the secret
    /// in a distributed manner: non-empty, current-state opaque against the intruder, controllable with respect to
    /// the union of agents' controllable events, and coobservable with respect to <paramref name="agents"/>.
    /// </summary>
    /// <param name="plant">The uncontrolled plant automaton.</param>
    /// <param name="candidateSupervisor">Candidate sublanguage automaton to verify.</param>
    /// <param name="secretStates">Candidate secrets, or original plant secrets for a synthesized closed loop.</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_{o,I}</c>).</param>
    /// <param name="agents">Local control agents.</param>
    /// <param name="failureReason">Receives the first violated requirement when returning <c>false</c>; otherwise <c>null</c>.</param>
    /// <returns>
    /// <c>true</c> if <paramref name="candidateSupervisor"/> is non-empty, current-state opaque, controllable,
    /// and coobservable for <paramref name="agents"/>; otherwise <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a collection is invalid or agent names are duplicated.</exception>
    public static bool VerifyDistributedSecretSecuring(
        DFA plant,
        DFA candidateSupervisor,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        IEnumerable<DecentralizedControlSite> agents,
        out string failureReason)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (candidateSupervisor == null) throw new ArgumentNullException(nameof(candidateSupervisor));
        var secrets = OpacityObfuscationAlgorithms.ValidateSet(secretStates, nameof(secretStates));
        var intruderObs = OpacityObfuscationAlgorithms.ValidateSet(intruderObservableEvents, nameof(intruderObservableEvents));
        var agentList = ValidateAgents(agents);

        failureReason = null;
        if (plant.Size == 0 || candidateSupervisor.Size == 0)
        {
            failureReason = "Plant or candidate supervisor is empty.";
            return false;
        }

        // 1. Check current-state opacity of candidateSupervisor w.r.t. intruder
        var unobsIntruder = new HashSet<AbstractEvent>(candidateSupervisor.Events.Where(e => !intruderObs.Contains(e)));
        var obsI = OpacityObfuscationAlgorithms.IndexedObserver.Build(candidateSupervisor, secrets, unobsIntruder);
        for (var i = 0; i < obsI.IsSecret.Length; i++)
        {
            if (obsI.IsSecret[i])
            {
                failureReason = "Candidate supervisor violates current-state opacity against the intruder.";
                return false;
            }
        }

        // 2. Check controllability of candidateSupervisor w.r.t. plant and global controllable alphabet
        var globalControllable = new HashSet<AbstractEvent>();
        foreach (var ag in agentList)
        {
            foreach (var ev in ag.ControllableEvents)
                if (ev.IsControllable) globalControllable.Add(ev);
        }

        if (!IsControllableSublanguage(plant, candidateSupervisor, globalControllable))
        {
            failureReason = "Candidate supervisor is not controllable with respect to the plant and agents' controllable events.";
            return false;
        }

        // 3. Check coobservability w.r.t. agents under conjunctive-permissive fusion
        if (!CoobservabilityAlgorithms.IsCoobservable(plant, candidateSupervisor, agentList,
                CoobservabilityArchitecture.ConjunctivePermissive, out _))
        {
            failureReason = "Candidate supervisor is not coobservable with respect to the distributed agents.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Synthesizes local supervisors <c>S_1, ..., S_m</c> for <paramref name="agents"/> such that the
    /// closed-loop system <c>G || S_1 || ... || S_m</c> is non-empty and current-state opaque against
    /// an intruder observing <paramref name="intruderObservableEvents"/>.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="secretStates">Secret states to conceal from the intruder.</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_{o,I}</c>).</param>
    /// <param name="agents">Local control agents with their observation and control alphabets.</param>
    /// <param name="result">Receives the synthesis result, including local supervisors and closed-loop automaton when feasible.</param>
    /// <returns><c>true</c> if distributed local supervisors securing the secret were synthesized; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a collection is invalid or agent names are duplicated.</exception>
    public static bool SynthesizeDistributedSecretSecuring(
        DFA plant,
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        IEnumerable<DecentralizedControlSite> agents,
        out DistributedSecretSecuringResult result)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var secrets = OpacityObfuscationAlgorithms.ValidateSet(secretStates, nameof(secretStates));
        var intruderObs = OpacityObfuscationAlgorithms.ValidateSet(intruderObservableEvents, nameof(intruderObservableEvents));
        var agentList = ValidateAgents(agents);

        var emptySups = new ReadOnlyDictionary<string, DFA>(new Dictionary<string, DFA>());
        if (plant.Size == 0)
        {
            result = new DistributedSecretSecuringResult(
                false, false, false, agentList.AsReadOnly(), emptySups, null, "Plant is empty.");
            return false;
        }

        // Index plant states and events
        var plantStates = plant.States.ToArray();
        var plantStateToIdx = new Dictionary<AbstractState, int>(plantStates.Length);
        var isSecretPlant = new bool[plantStates.Length];
        for (var i = 0; i < plantStates.Length; i++)
        {
            plantStateToIdx[plantStates[i]] = i;
            isSecretPlant[i] = IsSecret(plantStates[i], secrets);
        }

        var plantEvents = plant.Events.ToArray();
        var plantEventToIdx = new Dictionary<AbstractEvent, int>(plantEvents.Length);
        var isIntruderObs = new bool[plantEvents.Length];
        for (var i = 0; i < plantEvents.Length; i++)
        {
            plantEventToIdx[plantEvents[i]] = i;
            isIntruderObs[i] = intruderObs.Contains(plantEvents[i]);
        }

        var plantAdj = new List<(int EvIdx, int Dest)>[plantStates.Length];
        for (var i = 0; i < plantStates.Length; i++)
            plantAdj[i] = new List<(int, int)>();
        foreach (var t in plant.Transitions)
            plantAdj[plantStateToIdx[t.Origin]].Add((plantEventToIdx[t.Trigger], plantStateToIdx[t.Destination]));

        var initPlantIdx = plantStateToIdx[plant.InitialState];

        // Build each agent's local observer Obs_k(G)
        var m = agentList.Count;
        var agentObservers = new OpacityObfuscationAlgorithms.IndexedObserver[m];
        var agentObsFlag = new bool[m][];
        var agentCtrlFlag = new bool[m][];
        var agentEventToObsIdx = new int[m][];
        var globalCtrlFlag = new bool[plantEvents.Length];

        for (var k = 0; k < m; k++)
        {
            var agObsSet = new HashSet<AbstractEvent>(agentList[k].ObservableEvents);
            var agCtrlSet = new HashSet<AbstractEvent>(agentList[k].ControllableEvents);
            var unobsK = new HashSet<AbstractEvent>(plantEvents.Where(e => !agObsSet.Contains(e)));
            agentObservers[k] = OpacityObfuscationAlgorithms.IndexedObserver.Build(plant, secrets, unobsK);

            agentObsFlag[k] = new bool[plantEvents.Length];
            agentCtrlFlag[k] = new bool[plantEvents.Length];
            agentEventToObsIdx[k] = new int[plantEvents.Length];

            for (var e = 0; e < plantEvents.Length; e++)
            {
                agentObsFlag[k][e] = agObsSet.Contains(plantEvents[e]);
                agentCtrlFlag[k][e] = plantEvents[e].IsControllable && agCtrlSet.Contains(plantEvents[e]);
                if (agentCtrlFlag[k][e]) globalCtrlFlag[e] = true;
                agentEventToObsIdx[k][e] = agentObservers[k].EventToIndex.TryGetValue(plantEvents[e], out var oi) ? oi : -1;
            }
        }

        // Map each controllable local decision (agent k, obsState q_k, event e) to a dense bit index
        var decisionIndex = new Dictionary<(int Agent, int ObsState, int EvIdx), int>();
        var decisionList = new List<(int Agent, int ObsState, int EvIdx)>();
        for (var k = 0; k < m; k++)
        {
            var qCount = agentObservers[k].Estimates.Length;
            for (var q = 0; q < qCount; q++)
            {
                for (var e = 0; e < plantEvents.Length; e++)
                {
                    if (!agentCtrlFlag[k][e]) continue;
                    decisionIndex[(k, q, e)] = decisionList.Count;
                    decisionList.Add((k, q, e));
                }
            }
        }

        // Check open-loop CSO
        var openLoopWitness = EvaluateClosedLoop(
            initPlantIdx, plantAdj, isSecretPlant, isIntruderObs,
            agentObservers, agentObsFlag, agentCtrlFlag, agentEventToObsIdx,
            decisionIndex, new HashSet<int>(), out _);

        if (openLoopWitness.IsOpaque)
        {
            var sups = BuildLocalSupervisors(
                plantEvents, agentList, agentObservers, agentObsFlag, agentCtrlFlag, agentEventToObsIdx,
                decisionIndex, new HashSet<int>());
            result = new DistributedSecretSecuringResult(
                true, true, true, agentList.AsReadOnly(), sups, plant, null);
            return true;
        }

        // Check centralized enforceability upper bound (necessary condition)
        var centrallyEnforceable = CheckCentralizedEnforceability(
            initPlantIdx, plantStates.Length, plantAdj, isSecretPlant, isIntruderObs, globalCtrlFlag);
        if (!centrallyEnforceable)
        {
            result = new DistributedSecretSecuringResult(
                false, false, false, agentList.AsReadOnly(), emptySups, null,
                "Secret cannot be secured even by a centralized supervisor with full observation.");
            return false;
        }

        // Conflict-driven backtracking search over local observer-based disablements.
        // Because disabling transitions monotonically shrinks intruder observer estimates,
        // any secret-only observer state qBad must become unreachable: every witness trace
        // reaching qBad must be blocked at some controllable local decision along the trace.
        var visitedPolicies = new HashSet<string>();
        var exploredNodes = 0;
        HashSet<int> winningPolicy = null;

        bool Search(HashSet<int> disabled)
        {
            if (exploredNodes >= DefaultMaxSearchNodes) return false;

            var key = PolicyKey(disabled);
            if (!visitedPolicies.Add(key)) return false;
            exploredNodes++;

            var eval = EvaluateClosedLoop(
                initPlantIdx, plantAdj, isSecretPlant, isIntruderObs,
                agentObservers, agentObsFlag, agentCtrlFlag, agentEventToObsIdx,
                decisionIndex, disabled, out _);

            if (eval.IsOpaque)
            {
                winningPolicy = new HashSet<int>(disabled);
                return true;
            }

            if (eval.InitialEstimateSecret)
                return false;

            // Collect candidate local disablements along the shortest witness trace to a secret-only estimate.
            // Prefer disablements closer to the end of the trace to retain maximum permissiveness.
            var candidates = new List<int>();
            var seenCand = new HashSet<int>();
            for (var stepIdx = eval.WitnessTrace.Count - 1; stepIdx >= 0; stepIdx--)
            {
                var (agentObsStates, evIdx) = eval.WitnessTrace[stepIdx];
                for (var k = 0; k < m; k++)
                {
                    if (!agentCtrlFlag[k][evIdx]) continue;
                    if (decisionIndex.TryGetValue((k, agentObsStates[k], evIdx), out var dId) &&
                        !disabled.Contains(dId) && seenCand.Add(dId))
                    {
                        candidates.Add(dId);
                    }
                }
            }

            foreach (var dId in candidates)
            {
                disabled.Add(dId);
                if (Search(disabled)) return true;
                disabled.Remove(dId);
            }

            return false;
        }

        if (!Search(new HashSet<int>()))
        {
            result = new DistributedSecretSecuringResult(
                false, false, true, agentList.AsReadOnly(), emptySups, null,
                "No distributed observer-based local supervisor policy secures the secret under the given agent observations and control authorities.");
            return false;
        }

        var localSups = BuildLocalSupervisors(
            plantEvents, agentList, agentObservers, agentObsFlag, agentCtrlFlag, agentEventToObsIdx,
            decisionIndex, winningPolicy);

        EvaluateClosedLoop(
            initPlantIdx, plantAdj, isSecretPlant, isIntruderObs,
            agentObservers, agentObsFlag, agentCtrlFlag, agentEventToObsIdx,
            decisionIndex, winningPolicy, out var clGraph);

        var closedLoopDfa = BuildClosedLoopDfa(plant, plantStates, plantEvents, clGraph);
        result = new DistributedSecretSecuringResult(
            true, false, true, agentList.AsReadOnly(), localSups, closedLoopDfa, null);
        return true;
    }

    #region Internal Helpers

    private sealed class ClosedLoopGraph
    {
        public List<int[]> States; // [plantIdx, q_0, ..., q_{m-1}]
        public List<List<(int EvIdx, int Dest)>> Adj;
    }

    private sealed class EvalOutcome
    {
        public bool IsOpaque;
        public bool InitialEstimateSecret;
        public List<(int[] AgentObsStates, int EvIdx)> WitnessTrace;
    }

    private static EvalOutcome EvaluateClosedLoop(
        int initPlantIdx,
        List<(int EvIdx, int Dest)>[] plantAdj,
        bool[] isSecretPlant,
        bool[] isIntruderObs,
        OpacityObfuscationAlgorithms.IndexedObserver[] agentObservers,
        bool[][] agentObsFlag,
        bool[][] agentCtrlFlag,
        int[][] agentEventToObsIdx,
        Dictionary<(int Agent, int ObsState, int EvIdx), int> decisionIndex,
        HashSet<int> disabled,
        out ClosedLoopGraph graph)
    {
        var m = agentObservers.Length;
        var comparer = new OpacityObfuscationAlgorithms.IntArrayComparer();
        var stateToId = new Dictionary<int[], int>(comparer);
        var states = new List<int[]>();
        var adj = new List<List<(int EvIdx, int Dest)>>();
        var parent = new List<(int PrevState, int EvIdx)>();
        var queue = new Queue<int>();

        int Intern(int[] tuple, int prev, int evIdx)
        {
            if (stateToId.TryGetValue(tuple, out var id)) return id;
            id = states.Count;
            stateToId[tuple] = id;
            states.Add(tuple);
            adj.Add(new List<(int, int)>());
            parent.Add((prev, evIdx));
            queue.Enqueue(id);
            return id;
        }

        var initTuple = new int[m + 1];
        initTuple[0] = initPlantIdx;
        Intern(initTuple, -1, -1);

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            var cur = states[id];
            var x = cur[0];

            foreach (var (evIdx, xNext) in plantAdj[x])
            {
                var blocked = false;
                for (var k = 0; k < m; k++)
                {
                    if (agentCtrlFlag[k][evIdx] &&
                        decisionIndex.TryGetValue((k, cur[k + 1], evIdx), out var dId) &&
                        disabled.Contains(dId))
                    {
                        blocked = true;
                        break;
                    }
                }
                if (blocked) continue;

                var nextTuple = new int[m + 1];
                nextTuple[0] = xNext;
                for (var k = 0; k < m; k++)
                {
                    var qk = cur[k + 1];
                    if (agentObsFlag[k][evIdx])
                    {
                        var oi = agentEventToObsIdx[k][evIdx];
                        nextTuple[k + 1] = oi >= 0 && agentObservers[k].Next[qk].TryGetValue(oi, out var qkNext) ? qkNext : qk;
                    }
                    else
                    {
                        nextTuple[k + 1] = qk;
                    }
                }

                var dstId = Intern(nextTuple, id, evIdx);
                adj[id].Add((evIdx, dstId));
            }
        }

        graph = new ClosedLoopGraph { States = states, Adj = adj };

        // Build intruder's observer on the closed-loop graph via BFS to find shortest secret-revealing trace
        int[] UnobsReach(IEnumerable<int> seeds)
        {
            var vis = new HashSet<int>();
            var q = new Queue<int>();
            foreach (var s in seeds)
                if (vis.Add(s)) q.Enqueue(s);
            while (q.Count > 0)
            {
                var u = q.Dequeue();
                foreach (var (evIdx, v) in adj[u])
                {
                    if (!isIntruderObs[evIdx] && vis.Add(v)) q.Enqueue(v);
                }
            }
            var arr = vis.ToArray();
            Array.Sort(arr);
            return arr;
        }

        bool IsAllSecret(int[] clStates)
        {
            if (clStates.Length == 0) return false;
            for (var i = 0; i < clStates.Length; i++)
                if (!isSecretPlant[states[clStates[i]][0]]) return false;
            return true;
        }

        var estToId = new Dictionary<int[], int>(comparer);
        var obsQueue = new Queue<int[]>();
        var initEst = UnobsReach(new[] { 0 });
        if (IsAllSecret(initEst))
        {
            return new EvalOutcome
            {
                IsOpaque = false,
                InitialEstimateSecret = true,
                WitnessTrace = new List<(int[], int)>()
            };
        }

        estToId[initEst] = 0;
        obsQueue.Enqueue(initEst);

        while (obsQueue.Count > 0)
        {
            var est = obsQueue.Dequeue();
            var byEvent = new Dictionary<int, List<int>>();
            foreach (var u in est)
            {
                foreach (var (evIdx, v) in adj[u])
                {
                    if (!isIntruderObs[evIdx]) continue;
                    if (!byEvent.TryGetValue(evIdx, out var list))
                    {
                        list = new List<int>();
                        byEvent[evIdx] = list;
                    }
                    list.Add(v);
                }
            }

            foreach (var kvp in byEvent)
            {
                var nextEst = UnobsReach(kvp.Value);
                if (IsAllSecret(nextEst))
                {
                    // Reconstruct shortest trace in CL reaching nextEst[0]
                    var witness = new List<(int[] AgentObsStates, int EvIdx)>();
                    var curNode = nextEst[0];
                    while (parent[curNode].PrevState >= 0)
                    {
                        var (prevNode, evIdx) = parent[curNode];
                        var agObs = new int[m];
                        for (var k = 0; k < m; k++)
                            agObs[k] = states[prevNode][k + 1];
                        witness.Add((agObs, evIdx));
                        curNode = prevNode;
                    }
                    witness.Reverse();
                    return new EvalOutcome
                    {
                        IsOpaque = false,
                        InitialEstimateSecret = false,
                        WitnessTrace = witness
                    };
                }

                if (!estToId.ContainsKey(nextEst))
                {
                    estToId[nextEst] = estToId.Count;
                    obsQueue.Enqueue(nextEst);
                }
            }
        }

        return new EvalOutcome { IsOpaque = true, InitialEstimateSecret = false };
    }

    private static bool CheckCentralizedEnforceability(
        int initPlantIdx,
        int plantStateCount,
        List<(int EvIdx, int Dest)>[] plantAdj,
        bool[] isSecretPlant,
        bool[] isIntruderObs,
        bool[] globalCtrlFlag)
    {
        // Necessary condition: cannot reach an all-secret intruder estimate purely via uncontrollable events
        // from the initial state, and iterative centralized pruning on (plantState, intruderObs) must keep initial state.
        var removed = new HashSet<(int Src, int EvIdx, int Dst)>();
        var comparer = new OpacityObfuscationAlgorithms.IntArrayComparer();

        for (var iter = 0; iter <= plantStateCount * 4 + 10; iter++)
        {
            // Compute intruder observer on surviving transitions
            int[] UnobsReach(IEnumerable<int> seeds)
            {
                var vis = new HashSet<int>();
                var q = new Queue<int>();
                foreach (var s in seeds)
                    if (vis.Add(s)) q.Enqueue(s);
                while (q.Count > 0)
                {
                    var u = q.Dequeue();
                    foreach (var (ev, v) in plantAdj[u])
                    {
                        if (removed.Contains((u, ev, v))) continue;
                        if (!isIntruderObs[ev] && vis.Add(v)) q.Enqueue(v);
                    }
                }
                var arr = vis.ToArray();
                Array.Sort(arr);
                return arr;
            }

            bool AllSecret(int[] est)
            {
                for (var i = 0; i < est.Length; i++)
                    if (!isSecretPlant[est[i]]) return false;
                return est.Length > 0;
            }

            var initEst = UnobsReach(new[] { initPlantIdx });
            if (AllSecret(initEst)) return false;

            var estToId = new Dictionary<int[], int>(comparer) { [initEst] = 0 };
            var estList = new List<int[]> { initEst };
            var obsNext = new List<Dictionary<int, int>> { new Dictionary<int, int>() };
            var qObs = new Queue<int>();
            qObs.Enqueue(0);

            while (qObs.Count > 0)
            {
                var id = qObs.Dequeue();
                var byEv = new Dictionary<int, List<int>>();
                foreach (var u in estList[id])
                {
                    foreach (var (ev, v) in plantAdj[u])
                    {
                        if (removed.Contains((u, ev, v)) || !isIntruderObs[ev]) continue;
                        if (!byEv.TryGetValue(ev, out var list))
                        {
                            list = new List<int>();
                            byEv[ev] = list;
                        }
                        list.Add(v);
                    }
                }

                foreach (var kvp in byEv)
                {
                    var nextEst = UnobsReach(kvp.Value);
                    if (!estToId.TryGetValue(nextEst, out var nextId))
                    {
                        nextId = estList.Count;
                        estToId[nextEst] = nextId;
                        estList.Add(nextEst);
                        obsNext.Add(new Dictionary<int, int>());
                        qObs.Enqueue(nextId);
                    }
                    obsNext[id][kvp.Key] = nextId;
                }
            }

            // Build product (x, obsId) and find states that can uncontrollably reach a secret obsId
            var prodToId = new Dictionary<(int X, int Obs), int>();
            var prodList = new List<(int X, int Obs)>();
            var prodPredUnctrl = new List<List<int>>();
            var prodEdges = new List<List<(int EvIdx, int DstProd, int SrcX, int DstX)>>();
            var pQueue = new Queue<int>();

            int InternProd(int x, int obsId)
            {
                if (prodToId.TryGetValue((x, obsId), out var pid)) return pid;
                pid = prodList.Count;
                prodToId[(x, obsId)] = pid;
                prodList.Add((x, obsId));
                prodPredUnctrl.Add(new List<int>());
                prodEdges.Add(new List<(int, int, int, int)>());
                pQueue.Enqueue(pid);
                return pid;
            }

            InternProd(initPlantIdx, 0);
            while (pQueue.Count > 0)
            {
                var pid = pQueue.Dequeue();
                var (x, obsId) = prodList[pid];
                foreach (var (ev, v) in plantAdj[x])
                {
                    if (removed.Contains((x, ev, v))) continue;
                    var nextObs = isIntruderObs[ev] ? obsNext[obsId][ev] : obsId;
                    var dstPid = InternProd(v, nextObs);
                    prodEdges[pid].Add((ev, dstPid, x, v));
                    if (!globalCtrlFlag[ev])
                        prodPredUnctrl[dstPid].Add(pid);
                }
            }

            var bad = new bool[prodList.Count];
            var badQ = new Queue<int>();
            var anyBad = false;
            for (var i = 0; i < prodList.Count; i++)
            {
                if (AllSecret(estList[prodList[i].Obs]))
                {
                    bad[i] = true;
                    anyBad = true;
                    badQ.Enqueue(i);
                }
            }

            if (!anyBad) return true;

            while (badQ.Count > 0)
            {
                var b = badQ.Dequeue();
                foreach (var pred in prodPredUnctrl[b])
                {
                    if (!bad[pred])
                    {
                        bad[pred] = true;
                        badQ.Enqueue(pred);
                    }
                }
            }

            if (bad[0]) return false;

            // Remove controllable transitions leading into bad states
            var removedAny = false;
            for (var pid = 0; pid < prodList.Count; pid++)
            {
                if (bad[pid]) continue;
                foreach (var (ev, dstPid, srcX, dstX) in prodEdges[pid])
                {
                    if (bad[dstPid] && globalCtrlFlag[ev])
                    {
                        if (removed.Add((srcX, ev, dstX)))
                            removedAny = true;
                    }
                }
            }

            if (!removedAny) return false;
        }

        return false;
    }

    private static IReadOnlyDictionary<string, DFA> BuildLocalSupervisors(
        AbstractEvent[] plantEvents,
        List<DecentralizedControlSite> agents,
        OpacityObfuscationAlgorithms.IndexedObserver[] agentObservers,
        bool[][] agentObsFlag,
        bool[][] agentCtrlFlag,
        int[][] agentEventToObsIdx,
        Dictionary<(int Agent, int ObsState, int EvIdx), int> decisionIndex,
        HashSet<int> disabled)
    {
        var dict = new Dictionary<string, DFA>(agents.Count);
        for (var k = 0; k < agents.Count; k++)
        {
            var obs = agentObservers[k];
            var qCount = obs.Estimates.Length;
            var dfaStates = new AbstractState[qCount];
            for (var q = 0; q < qCount; q++)
                dfaStates[q] = new State($"{agents[k].Name}_q{q}", Marking.Marked);

            var transitions = new List<Transition>();
            for (var q = 0; q < qCount; q++)
            {
                for (var e = 0; e < plantEvents.Length; e++)
                {
                    if (agentCtrlFlag[k][e] &&
                        decisionIndex.TryGetValue((k, q, e), out var dId) &&
                        disabled.Contains(dId))
                    {
                        continue; // disabled by agent k at observer state q
                    }

                    if (agentObsFlag[k][e])
                    {
                        var oi = agentEventToObsIdx[k][e];
                        if (oi >= 0 && obs.Next[q].TryGetValue(oi, out var qNext))
                            transitions.Add(new Transition(dfaStates[q], plantEvents[e], dfaStates[qNext]));
                    }
                    else
                    {
                        // Unobservable to agent k and not disabled -> self-loop
                        transitions.Add(new Transition(dfaStates[q], plantEvents[e], dfaStates[q]));
                    }
                }
            }

            // An absent event would interleave freely instead of being blocked by this agent.
            dict[agents[k].Name] = new DFA(transitions, dfaStates[0], $"LocalSupervisor({agents[k].Name})", plantEvents);
        }

        return new ReadOnlyDictionary<string, DFA>(dict);
    }

    // Tag only copies created here. An arbitrary compound state need not represent its first component.
    [Serializable]
    private sealed class ClosedLoopCopy : CompoundState
    {
        internal ClosedLoopCopy(AbstractState original, int id)
            : base(new[] { original, new State($"cl_{id}") }, original.Marking) { }
    }

    internal static bool IsSecret(AbstractState state, HashSet<AbstractState> secrets)
    {
        while (!secrets.Contains(state))
        {
            if (!(state is ClosedLoopCopy copy)) return false;
            state = copy.S[0];
        }
        return true;
    }

    private static DFA BuildClosedLoopDfa(
        DFA plant,
        AbstractState[] plantStates,
        AbstractEvent[] plantEvents,
        ClosedLoopGraph clGraph)
    {
        var n = clGraph.States.Count;
        var dfaStates = new AbstractState[n];
        var usedOriginal = new HashSet<int>();
        var reserved = new HashSet<AbstractState>(plantStates);

        for (var i = 0; i < n; i++)
        {
            var xIdx = clGraph.States[i][0];
            var orig = plantStates[xIdx];
            if (usedOriginal.Add(xIdx))
            {
                dfaStates[i] = orig;
            }
            else
            {
                var id = i;
                do dfaStates[i] = new ClosedLoopCopy(orig, id++);
                while (!reserved.Add(dfaStates[i]));
            }
        }

        var transitions = new List<Transition>();
        for (var i = 0; i < n; i++)
        {
            foreach (var (evIdx, dst) in clGraph.Adj[i])
                transitions.Add(new Transition(dfaStates[i], plantEvents[evIdx], dfaStates[dst]));
        }

        return new DFA(transitions, dfaStates[0], $"DistributedOpaque({plant.Name})");
    }

    private static bool IsControllableSublanguage(
        DFA plant,
        DFA candidate,
        HashSet<AbstractEvent> globalControllable)
    {
        var plantAdj = plant.Transitions.ToLookup(t => t.Origin);
        var candAdj = candidate.Transitions.ToLookup(t => t.Origin);

        var visited = new HashSet<(AbstractState, AbstractState)>();
        var queue = new Queue<(AbstractState P, AbstractState C)>();
        visited.Add((plant.InitialState, candidate.InitialState));
        queue.Enqueue((plant.InitialState, candidate.InitialState));

        while (queue.Count > 0)
        {
            var (p, c) = queue.Dequeue();
            var candByEv = new Dictionary<AbstractEvent, AbstractState>();
            foreach (var t in candAdj[c])
                candByEv[t.Trigger] = t.Destination;

            var plantByEv = new Dictionary<AbstractEvent, AbstractState>();
            foreach (var t in plantAdj[p])
                plantByEv[t.Trigger] = t.Destination;

            // Every transition in candidate must exist in plant
            foreach (var kvp in candByEv)
            {
                if (!plantByEv.TryGetValue(kvp.Key, out var pNext))
                    return false;
                if (visited.Add((pNext, kvp.Value)))
                    queue.Enqueue((pNext, kvp.Value));
            }

            // Every uncontrollable transition enabled in plant must be enabled in candidate
            foreach (var kvp in plantByEv)
            {
                if (!globalControllable.Contains(kvp.Key) && !candByEv.ContainsKey(kvp.Key))
                    return false;
            }
        }

        return true;
    }

    private static List<DecentralizedControlSite> ValidateAgents(IEnumerable<DecentralizedControlSite> agents)
    {
        if (agents == null) throw new ArgumentNullException(nameof(agents));
        var list = new List<DecentralizedControlSite>();
        var names = new HashSet<string>();
        foreach (var ag in agents)
        {
            if (ag == null) throw new ArgumentException("Agents collection cannot contain null.", nameof(agents));
            if (!names.Add(ag.Name))
                throw new ArgumentException($"Duplicate agent name '{ag.Name}'.", nameof(agents));
            list.Add(ag);
        }
        if (list.Count == 0)
            throw new ArgumentException("At least one agent is required.", nameof(agents));
        return list;
    }

    private static string PolicyKey(HashSet<int> disabled)
    {
        if (disabled.Count == 0) return string.Empty;
        var arr = disabled.ToArray();
        Array.Sort(arr);
        return string.Join(",", arr);
    }

    #endregion
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Searches for a decentralized conjunctive opacity-enforcing policy for this automaton.
    /// </summary>
    /// <param name="secretStates">Secret states to conceal from the intruder.</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_{o,I}</c>).</param>
    /// <param name="agents">Local control agents with their observation and control alphabets.</param>
    /// <param name="result">Receives the verification and synthesis result.</param>
    /// <returns><c>true</c> if an opacity-enforcing policy was found; otherwise <c>false</c>.</returns>
    public bool VerifyDistributedSecretSecuring(
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        IEnumerable<DecentralizedControlSite> agents,
        out DistributedSecretSecuringResult result) =>
        DistributedSecretSecuringAlgorithms.VerifyDistributedSecretSecuring(
            this, secretStates, intruderObservableEvents, agents, out result);

    /// <summary>
    /// Synthesizes distributed local supervisors for <paramref name="agents"/> that enforce current-state opacity
    /// on this automaton against an intruder observing <paramref name="intruderObservableEvents"/>.
    /// </summary>
    /// <param name="secretStates">Secret states to conceal from the intruder.</param>
    /// <param name="intruderObservableEvents">Events observable to the intruder (<c>Sigma_{o,I}</c>).</param>
    /// <param name="agents">Local control agents with their observation and control alphabets.</param>
    /// <param name="result">Receives the synthesis result, including local supervisors and closed-loop automaton.</param>
    /// <returns><c>true</c> if distributed local supervisors securing the secret were synthesized; otherwise <c>false</c>.</returns>
    public bool SynthesizeDistributedSecretSecuring(
        IEnumerable<AbstractState> secretStates,
        IEnumerable<AbstractEvent> intruderObservableEvents,
        IEnumerable<DecentralizedControlSite> agents,
        out DistributedSecretSecuringResult result) =>
        DistributedSecretSecuringAlgorithms.SynthesizeDistributedSecretSecuring(
            this, secretStates, intruderObservableEvents, agents, out result);
}
