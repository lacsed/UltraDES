using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Numerics;

namespace UltraDES.Symbolic;

/// <summary>
/// Selects the symbolic-to-DFA supervisor reduction strategy used by
/// <see cref="SymbolicSupervisorReduction.ReduceToDeterministicFiniteAutomaton(SymbolicSupervisor, SymbolicReductionOptions)"/>
/// and <see cref="SymbolicSupervisorReduction.LocalizeByEvent(SymbolicSupervisor, SymbolicReductionOptions)"/>.
/// </summary>
public enum SymbolicDfaReductionStrategy
{
    /// <summary>
    /// Computes the symbolic control-congruence quotient via BDD partition refinement over reachable states and
    /// extracts the quotient automaton directly, without subsequent greedy block merging.
    /// </summary>
    PartitionRefinement = 0,

    /// <summary>
    /// Computes the symbolic control-congruence quotient via BDD partition refinement and then applies greedy
    /// BDD-block control-cover merging (Su and Wonham, 2004, lifted to symbolic blocks) to further minimize the
    /// resulting explicit automaton without ever enumerating the full supervisor state space.
    /// </summary>
    SymbolicControlCover = 1
}

/// <summary>
/// Configuration options for symbolic-to-DFA supervisor reduction and event localization.
/// </summary>
public sealed class SymbolicReductionOptions
{
    /// <summary>
    /// Gets or sets the symbolic reduction strategy. Defaults to
    /// <see cref="SymbolicDfaReductionStrategy.SymbolicControlCover"/>.
    /// </summary>
    public SymbolicDfaReductionStrategy Strategy { get; set; } = SymbolicDfaReductionStrategy.SymbolicControlCover;

    /// <summary>
    /// Gets or sets a value indicating whether exact closed-loop marked language equivalence
    /// (<c>L_m(G || S_red) = L_m(G || S)</c>) is enforced in addition to generated language equivalence
    /// (<c>L(G || S_red) = L(G || S)</c>). Defaults to <c>true</c>.
    /// </summary>
    /// <remarks>
    /// Following Su and Wonham (2004), marking consistency separates reachable states that are marked in both the
    /// plant and supervisor (<c>M_S = R AND Xm</c>) from states marked in the plant but unmarked in the supervisor
    /// (<c>D_M = R AND Xm_G AND NOT Xm</c>), while treating states unmarked in the plant as don't-cares.
    /// In event localization, when <c>D_M</c> is non-empty and this option is <c>true</c>, a dedicated compact
    /// <see cref="SymbolicLocalizationResult.MarkingController"/> is synthesized alongside the per-event controllers
    /// (Cai and Wonham, 2010).
    /// </remarks>
    public bool PreserveMarking { get; set; } = true;

    /// <summary>
    /// Gets or sets the positive upper bound on the number of symbolic BDD blocks allowed during partition refinement.
    /// Defaults to <c>10_000</c>.
    /// </summary>
    public int MaxBlocks { get; set; } = 10_000;

    /// <summary>
    /// Gets or sets the positive upper bound on cumulative mergibility queue steps during
    /// <see cref="SymbolicDfaReductionStrategy.SymbolicControlCover"/> merging. Defaults to <see cref="long.MaxValue"/>.
    /// </summary>
    public long MaxMergeIterations { get; set; } = long.MaxValue;

    /// <summary>
    /// Gets or sets a value indicating whether controllable event guards are preprocessed with
    /// <see cref="SymbolicSupervisorReduction.ReduceGuards(SymbolicSupervisor, SymbolicGuardReductionOptions)"/>
    /// prior to symbolic-to-DFA reduction. Defaults to <c>false</c>.
    /// </summary>
    public bool ReduceGuardsFirst { get; set; }

    /// <summary>
    /// Gets or sets optional guard reduction settings used when <see cref="ReduceGuardsFirst"/> is <c>true</c>.
    /// </summary>
    public SymbolicGuardReductionOptions GuardReductionOptions { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the greedy BDD-block control-cover merging uses the pair-memoized
    /// backward-propagation engine with rollback union-find instead of the
    /// original Su-Wonham merging loop. Defaults to <c>false</c>, which preserves the historical behaviour exactly.
    /// </summary>
    /// <remarks>
    /// The fast mode keeps a non-mergeable table of block pairs and propagates incompatibilities backwards through
    /// predecessor blocks. Inspired by Liu, Wu, Zhang, Cai and Cai (IJC 98(2), 481-491, 2025), this is
    /// not FLA: repeated tentative closures can take O(|Sigma| n^3) time. It is ignored when
    /// <see cref="MaxMergeIterations"/> is set to a finite value, because the fast algorithm does not count merge
    /// iterations. Reference: doi:10.1080/00207179.2024.2332518
    /// </remarks>
    public bool UseFastPairMemoization { get; set; }
}

/// <summary>
/// Result of reducing a <see cref="SymbolicSupervisor"/> to a compact explicit
/// <see cref="DeterministicFiniteAutomaton"/>.
/// </summary>
public sealed class SymbolicDfaReductionResult
{
    internal SymbolicDfaReductionResult(
        DeterministicFiniteAutomaton reducedSupervisor,
        BigInteger originalReachableStates,
        int quotientBlockCount,
        int reducedStateCount,
        SymbolicDfaReductionStrategy strategyUsed,
        bool preservedMarking)
    {
        ReducedSupervisor = reducedSupervisor;
        OriginalReachableStates = originalReachableStates;
        QuotientBlockCount = quotientBlockCount;
        ReducedStateCount = reducedStateCount;
        StrategyUsed = strategyUsed;
        PreservedMarking = preservedMarking;
    }

    /// <summary>
    /// Gets the reduced explicit supervisor automaton whose synchronous composition with the original plants
    /// realizes the exact closed-loop behavior of the symbolic supervisor.
    /// </summary>
    public DeterministicFiniteAutomaton ReducedSupervisor { get; }

    /// <summary>
    /// Gets the number of reachable composite states in the original <see cref="SymbolicSupervisor"/>.
    /// </summary>
    public BigInteger OriginalReachableStates { get; }

    /// <summary>
    /// Gets the number of symbolic BDD blocks produced by control-congruence partition refinement prior to
    /// control-cover merging.
    /// </summary>
    public int QuotientBlockCount { get; }

    /// <summary>
    /// Gets the number of states in <see cref="ReducedSupervisor"/>.
    /// </summary>
    public int ReducedStateCount { get; }

    /// <summary>
    /// Gets the <see cref="SymbolicDfaReductionStrategy"/> used to compute <see cref="ReducedSupervisor"/>.
    /// </summary>
    public SymbolicDfaReductionStrategy StrategyUsed { get; }

    /// <summary>
    /// Gets a value indicating whether marking consistency was enforced during reduction.
    /// </summary>
    public bool PreservedMarking { get; }
}

/// <summary>
/// Localization result for a single controllable event produced by
/// <see cref="SymbolicSupervisorReduction.LocalizeByEvent(SymbolicSupervisor, SymbolicReductionOptions)"/>.
/// </summary>
public sealed class SymbolicLocalizedEventResult
{
    internal SymbolicLocalizedEventResult(
        AbstractEvent ev,
        bool requiresControl,
        DeterministicFiniteAutomaton controller,
        int quotientBlockCount,
        int reducedStateCount,
        AbstractEvent[] communicationEvents)
    {
        Event = ev;
        RequiresControl = requiresControl;
        Controller = controller;
        QuotientBlockCount = quotientBlockCount;
        ReducedStateCount = reducedStateCount;
        CommunicationEvents = Array.AsReadOnly(communicationEvents);
    }

    /// <summary>
    /// Gets the controllable event targeted by this localization result.
    /// </summary>
    public AbstractEvent Event { get; }

    /// <summary>
    /// Gets a value indicating whether the supervisor ever disables <see cref="Event"/> at a reachable plant-enabled
    /// state. When <c>false</c>, no local controller is required for <see cref="Event"/> and <see cref="Controller"/>
    /// is <c>null</c>.
    /// </summary>
    public bool RequiresControl { get; }

    /// <summary>
    /// Gets the compact localized explicit DFA controller for <see cref="Event"/>, or <c>null</c> when
    /// <see cref="RequiresControl"/> is <c>false</c>.
    /// </summary>
    public DeterministicFiniteAutomaton Controller { get; }

    /// <summary>
    /// Gets the number of symbolic BDD quotient blocks computed for <see cref="Event"/> (<c>0</c> when
    /// <see cref="RequiresControl"/> is <c>false</c>).
    /// </summary>
    public int QuotientBlockCount { get; }

    /// <summary>
    /// Gets the number of states in <see cref="Controller"/> (<c>0</c> when <see cref="RequiresControl"/> is
    /// <c>false</c>).
    /// </summary>
    public int ReducedStateCount { get; }

    /// <summary>
    /// Gets the communication events (events other than <see cref="Event"/> that label non-self-loop transitions in
    /// <see cref="Controller"/>) included in <see cref="Controller"/>'s alphabet.
    /// </summary>
    public IReadOnlyList<AbstractEvent> CommunicationEvents { get; }
}

/// <summary>
/// Aggregate result of symbolic supervisor localization by controllable event (Cai and Wonham, 2010).
/// </summary>
public sealed class SymbolicLocalizationResult
{
    internal SymbolicLocalizationResult(
        SymbolicLocalizedEventResult[] eventResults,
        Dictionary<AbstractEvent, DeterministicFiniteAutomaton> controllers,
        DeterministicFiniteAutomaton markingController,
        DeterministicFiniteAutomaton[] allControllers,
        BigInteger originalReachableStates,
        int totalReducedStates,
        bool preservedMarking)
    {
        EventResults = Array.AsReadOnly(eventResults);
        Controllers = new ReadOnlyDictionary<AbstractEvent, DeterministicFiniteAutomaton>(controllers);
        MarkingController = markingController;
        AllControllers = Array.AsReadOnly(allControllers);
        OriginalReachableStates = originalReachableStates;
        TotalReducedStates = totalReducedStates;
        PreservedMarking = preservedMarking;
    }

    /// <summary>
    /// Gets the per-event localization results for all targeted controllable events, in order.
    /// </summary>
    public IReadOnlyList<SymbolicLocalizedEventResult> EventResults { get; }

    /// <summary>
    /// Gets a read-only dictionary mapping each controllable event that requires control to its localized DFA
    /// controller.
    /// </summary>
    public IReadOnlyDictionary<AbstractEvent, DeterministicFiniteAutomaton> Controllers { get; }

    /// <summary>
    /// Gets the optional localized marking controller synthesized when
    /// <see cref="SymbolicReductionOptions.PreserveMarking"/> is <c>true</c> and the supervisor unmarks at least one
    /// reachable plant-marked state; otherwise <c>null</c>.
    /// </summary>
    public DeterministicFiniteAutomaton MarkingController { get; }

    /// <summary>
    /// Gets all non-null localized controllers (every entry in <see cref="Controllers"/> plus
    /// <see cref="MarkingController"/> when non-null). Composing these automata with the original plants reproduces
    /// the exact closed-loop language (and marked language when <see cref="PreservedMarking"/> is <c>true</c>) of the
    /// symbolic supervisor.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> AllControllers { get; }

    /// <summary>
    /// Gets the number of reachable composite states in the original <see cref="SymbolicSupervisor"/>.
    /// </summary>
    public BigInteger OriginalReachableStates { get; }

    /// <summary>
    /// Gets the sum of state counts across all automata in <see cref="AllControllers"/>.
    /// </summary>
    public int TotalReducedStates { get; }

    /// <summary>
    /// Gets a value indicating whether marking preservation was requested for this localization.
    /// </summary>
    public bool PreservedMarking { get; }
}

/// <summary>
/// Provides symbolic supervisor reduction algorithms for <see cref="SymbolicSupervisor"/> instances:
/// (1) BDD-level don't-care guard minimization preserving the symbolic representation (Coudert and Madre, 1990), and
/// (2) symbolic-to-DFA supervisor reduction via BDD partition refinement, symbolic control-cover merging
/// (Su and Wonham, 2004), and per-event supervisor localization (Cai and Wonham, 2010).
/// </summary>
/// <remarks>
/// <para>
/// References:
/// O. Coudert and J. C. Madre, "A Unified Framework for the Formal Verification of Sequential Circuits",
/// Proceedings of the IEEE International Conference on Computer-Aided Design (ICCAD), 126-129, 1990.
/// doi:10.1109/ICCAD.1990.129859;
/// R. Su and W. M. Wonham, "Supervisor Reduction for Discrete-Event Systems",
/// Discrete Event Dynamic Systems 14(1), 31-53, 2004. doi:10.1023/B:DISC.0000005009.40749.b6;
/// K. Cai and W. M. Wonham, "Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event
/// Systems", IEEE Transactions on Automatic Control 55(3), 605-618, 2010. doi:10.1109/TAC.2009.2039237;
/// Z. Fei, S. Miremadi, K. Akesson and B. Lennartson, "Efficient Symbolic Supervisor Synthesis for Extended Finite
/// Automata", IEEE Transactions on Control Systems Technology 22(6), 2368-2375, 2014. doi:10.1109/TCST.2014.2303134
/// </para>
/// </remarks>
public static class SymbolicSupervisorReduction
{
    /// <summary>
    /// Minimizes the controllable event guard BDDs of <paramref name="supervisor"/> with respect to the care domain
    /// where the plant enables each event, using Coudert and Madre (1990) don't-care operators
    /// (<see cref="BddManager.Restrict(int, int)"/> and/or <see cref="BddManager.Constrain(int, int)"/>).
    /// </summary>
    /// <param name="supervisor">The symbolic supervisor whose guards are to be reduced. Must not be <c>null</c>.</param>
    /// <param name="options">
    /// Optional guard-reduction configuration. When <c>null</c>, default <see cref="SymbolicGuardReductionOptions"/>
    /// are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicGuardReductionResult"/> containing a new guard-reduced <see cref="SymbolicSupervisor"/>
    /// and per-event BDD node and support statistics.
    /// </returns>
    /// <remarks>
    /// <para>
    /// For each controllable event <c>e</c>, let <c>D</c> be <c>R</c> (reachable states) when
    /// <see cref="SymbolicGuardReductionOptions.RestrictToReachableStates"/> is <c>true</c> or <c>N</c> otherwise,
    /// and let <c>PlantEnable_e</c> be the predicate of states where every plant component sharing <c>e</c> defines an
    /// outgoing <c>e</c>-transition. Setting <c>Enable_e = D AND G_e</c>,
    /// <c>Disable_e = D AND PlantEnable_e AND NOT G_e</c>, and <c>Care_e = Enable_e OR Disable_e</c>, any Boolean
    /// function <c>G'_e</c> agreeing with <c>Enable_e</c> on <c>Care_e</c> preserves the exact closed-loop generated
    /// and marked languages with <see cref="SymbolicSupervisor.Plants"/>.
    /// </para>
    /// <para>
    /// Does not mutate <paramref name="supervisor"/>. The returned <see cref="SymbolicSupervisor"/> acquires its own
    /// referenced handles in <see cref="SymbolicSupervisor.Manager"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="SymbolicGuardReductionOptions.Method"/> is not a valid <see cref="SymbolicGuardReductionMethod"/>.
    /// </exception>
    public static SymbolicGuardReductionResult ReduceGuards(
        SymbolicSupervisor supervisor,
        SymbolicGuardReductionOptions options = null)
    {
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        options ??= new SymbolicGuardReductionOptions();
        if (!Enum.IsDefined(typeof(SymbolicGuardReductionMethod), options.Method))
            throw new ArgumentOutOfRangeException(nameof(options), options.Method, "Unsupported guard reduction method.");

        var manager = supervisor.Manager;
        var events = supervisor.EventsArray;
        var origGuards = supervisor.ControllableGuards;
        var newGuards = new int[events.Length];
        var origGuardRoots = new List<int>();
        var newGuardRoots = new List<int>();
        var eventInfos = new List<SymbolicEventGuardReductionInfo>();

        var baseDomain = options.RestrictToReachableStates
            ? supervisor.ReachablePredicate
            : supervisor.ControlledBehavior;

        var varToAut = BuildVarToAutomatonMap(supervisor);

        for (var e = 0; e < events.Length; e++)
        {
            if (!events[e].IsControllable)
            {
                newGuards[e] = manager.AddRef(BddManager.False);
                continue;
            }

            var origGuard = origGuards[e];
            origGuardRoots.Add(origGuard);
            var origNodes = manager.NodeCount(origGuard);

            int chosen;
            if (supervisor.IsEmpty || baseDomain == BddManager.False)
            {
                chosen = manager.AddRef(BddManager.False);
            }
            else
            {
                var plantEnable = BuildPlantEnablePredicate(supervisor, e);
                var enable = manager.AddRef(manager.And(baseDomain, origGuard));
                var plantInDomain = manager.AddRef(manager.And(baseDomain, plantEnable));
                var disable = manager.AddRef(manager.Diff(plantInDomain, origGuard));
                var care = manager.AddRef(manager.Or(enable, disable));

                try
                {
                    if (disable == BddManager.False)
                    {
                        chosen = manager.AddRef(BddManager.True);
                    }
                    else if (enable == BddManager.False)
                    {
                        chosen = manager.AddRef(BddManager.False);
                    }
                    else if (options.Method == SymbolicGuardReductionMethod.Restrict)
                    {
                        chosen = manager.AddRef(manager.Restrict(enable, care));
                    }
                    else if (options.Method == SymbolicGuardReductionMethod.Constrain)
                    {
                        chosen = manager.AddRef(manager.Constrain(enable, care));
                    }
                    else
                    {
                        var rCand = manager.AddRef(manager.Restrict(enable, care));
                        var cCand = manager.AddRef(manager.Constrain(enable, care));
                        try
                        {
                            var rNodes = manager.NodeCount(rCand);
                            var cNodes = manager.NodeCount(cCand);
                            if (rNodes <= cNodes && rNodes <= origNodes)
                                chosen = manager.AddRef(rCand);
                            else if (cNodes <= origNodes)
                                chosen = manager.AddRef(cCand);
                            else
                                chosen = manager.AddRef(origGuard);
                        }
                        finally
                        {
                            manager.DelRef(rCand);
                            manager.DelRef(cCand);
                        }
                    }
                }
                finally
                {
                    manager.DelRef(plantEnable);
                    manager.DelRef(enable);
                    manager.DelRef(plantInDomain);
                    manager.DelRef(disable);
                    manager.DelRef(care);
                }
            }

            newGuards[e] = chosen;
            newGuardRoots.Add(chosen);

            var reducedNodes = manager.NodeCount(chosen);
            var supportAutIndices = ExtractSupportAutomataIndices(manager, chosen, varToAut);
            var supportAutomata = new DeterministicFiniteAutomaton[supportAutIndices.Length];
            for (var i = 0; i < supportAutIndices.Length; i++)
                supportAutomata[i] = supervisor.AutomataArray[supportAutIndices[i]];

            eventInfos.Add(new SymbolicEventGuardReductionInfo(
                supervisor,
                events[e],
                origNodes,
                reducedNodes,
                chosen,
                supportAutIndices,
                supportAutomata));
        }

        var origTotalGuardNodes = origGuardRoots.Count > 0 ? manager.NodeCount(origGuardRoots) : 0;
        var reducedTotalGuardNodes = newGuardRoots.Count > 0 ? manager.NodeCount(newGuardRoots) : 0;

        var newSupRoots = new List<int>(newGuardRoots.Count + 1) { supervisor.ControlledBehavior };
        newSupRoots.AddRange(newGuardRoots);
        var reducedSupNodes = manager.NodeCount(newSupRoots);

        var origStats = supervisor.Statistics;
        var newStats = new SymbolicSynthesisStatistics(
            origStats.BddVariables,
            origStats.VariableOrderUsed,
            origStats.WeightedEventSpan,
            origStats.AutomatonOrder,
            origStats.EdgeOrder,
            origStats.FixpointIterations,
            origStats.BddOperationCount,
            origStats.PeakUsedBddNodes,
            origStats.PeakAllocatedBddNodes,
            origStats.GarbageCollections,
            origStats.ControlledBehaviorBddNodes,
            reducedSupNodes,
            origStats.ReachableStates,
            origStats.ReachabilityAlgorithm,
            origStats.ImageOperations);

        var plantsArr = new DeterministicFiniteAutomaton[supervisor.Plants.Count];
        for (var i = 0; i < plantsArr.Length; i++) plantsArr[i] = supervisor.Plants[i];
        var specsArr = new DeterministicFiniteAutomaton[supervisor.Specifications.Count];
        for (var i = 0; i < specsArr.Length; i++) specsArr[i] = supervisor.Specifications[i];

        var newTransitions = new int[supervisor.TransitionsArray.Length];
        for (var i = 0; i < newTransitions.Length; i++)
            newTransitions[i] = manager.AddRef(supervisor.TransitionsArray[i]);

        var reducedSup = new SymbolicSupervisor(
            plantsArr,
            specsArr,
            supervisor.AutomataArray,
            events,
            supervisor.EventToIndex,
            supervisor.AutomatonStates,
            supervisor.StateToCode,
            supervisor.BitCount,
            supervisor.FirstVar,
            supervisor.EventAutomata,
            supervisor.TransitionsByAutomaton,
            manager,
            manager.AddRef(supervisor.ControlledBehavior),
            manager.AddRef(supervisor.ReachablePredicate),
            newGuards,
            newTransitions,
            manager.AddRef(supervisor.InitialPredicate),
            manager.AddRef(supervisor.MarkedPredicate),
            supervisor.IsEmpty,
            supervisor.ReachableStateCount,
            supervisor.InitialStateInternal == null ? null : (AbstractState[])supervisor.InitialStateInternal.Clone(),
            newStats,
            supervisor.SharedContext,
            supervisor.SharedBlocks);

        return new SymbolicGuardReductionResult(
            supervisor,
            reducedSup,
            options.Method,
            origTotalGuardNodes,
            reducedTotalGuardNodes,
            supervisor.SupervisorBddNodes,
            reducedSupNodes,
            eventInfos.ToArray());
    }

    /// <summary>
    /// Reduces <paramref name="supervisor"/> directly to a compact explicit <see cref="DeterministicFiniteAutomaton"/>
    /// by operating on symbolic BDD state blocks (control-congruence partition refinement and optional BDD-block
    /// control-cover merging) without materializing the full explicit supervisor state space.
    /// </summary>
    /// <param name="supervisor">The non-empty symbolic supervisor to reduce. Must not be <c>null</c>.</param>
    /// <param name="options">
    /// Optional reduction configuration. When <c>null</c>, default <see cref="SymbolicReductionOptions"/> are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicDfaReductionResult"/> containing the reduced explicit supervisor automaton and reduction
    /// metrics.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Algorithm.</b> Starting from the reachable state BDD <c>R</c>:
    /// (1) Builds per-event control predicates <c>Enable_e = R AND G_e</c> and
    /// <c>Disable_e = R AND PlantEnable_e AND NOT G_e</c>, plus marking predicates
    /// <c>MustMark = R AND Xm</c> and <c>MustNotMark = R AND Xm_G AND NOT Xm</c> when
    /// <see cref="SymbolicReductionOptions.PreserveMarking"/> is <c>true</c>.
    /// (2) Splits <c>R</c> into a coarse control-consistent (and marking-consistent) BDD partition and refines blocks
    /// symbolically via factored per-automaton pre-images until every block has deterministic closed-loop transitions
    /// for all events.
    /// (3) When <see cref="SymbolicReductionOptions.Strategy"/> is
    /// <see cref="SymbolicDfaReductionStrategy.SymbolicControlCover"/>, greedily merges compatible BDD blocks and
    /// their transitive successor closures (Su and Wonham, 2004).
    /// (4) Extracts the resulting minimal explicit DFA preserving the full supervisor alphabet.
    /// </para>
    /// <para>
    /// References:
    /// R. Su and W. M. Wonham, "Supervisor Reduction for Discrete-Event Systems",
    /// Discrete Event Dynamic Systems 14(1), 31-53, 2004. doi:10.1023/B:DISC.0000005009.40749.b6
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An option value (<see cref="SymbolicReductionOptions.Strategy"/>,
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>, or <see cref="SymbolicReductionOptions.MaxMergeIterations"/>)
    /// is invalid.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisor"/> is empty, or the symbolic block count exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public static SymbolicDfaReductionResult ReduceToDeterministicFiniteAutomaton(
        SymbolicSupervisor supervisor,
        SymbolicReductionOptions options = null)
    {
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        options = ValidateReductionOptions(options);
        if (supervisor.IsEmpty)
            throw new InvalidOperationException("Cannot reduce an empty symbolic supervisor to a DeterministicFiniteAutomaton.");

        var workingSup = options.ReduceGuardsFirst
            ? ReduceGuards(supervisor, options.GuardReductionOptions).ReducedSupervisor
            : supervisor;

        var controllableIndices = new List<int>();
        var events = workingSup.EventsArray;
        for (var e = 0; e < events.Length; e++)
        {
            if (events[e].IsControllable)
                controllableIndices.Add(e);
        }

        using var ctx = new SymbolicReductionContext(workingSup, options.PreserveMarking);
        var (dfa, quotientBlocks, reducedStates, _) = ReduceWithCriteria(
            ctx,
            controllableIndices.ToArray(),
            enforceMarking: options.PreserveMarking,
            localizeAlphabet: false,
            primaryEventIndex: -1,
            name: $"SymRed({supervisor.SupervisorName})",
            options: options);

        return new SymbolicDfaReductionResult(
            dfa,
            supervisor.ReachableStateCount,
            quotientBlocks,
            reducedStates,
            options.Strategy,
            options.PreserveMarking);
    }

    /// <summary>
    /// Decomposes <paramref name="supervisor"/> into one compact explicit local DFA controller per controllable event
    /// using symbolic event localization (Cai and Wonham, 2010), without materializing the full explicit supervisor.
    /// </summary>
    /// <param name="supervisor">The non-empty symbolic supervisor to localize. Must not be <c>null</c>.</param>
    /// <param name="options">
    /// Optional reduction configuration. When <c>null</c>, default <see cref="SymbolicReductionOptions"/> are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicLocalizationResult"/> containing per-event localized controllers, an optional marking
    /// controller when <see cref="SymbolicReductionOptions.PreserveMarking"/> requires one, and reduction metrics.
    /// </returns>
    /// <remarks>
    /// <para>
    /// For each controllable event <c>e</c> with non-empty <c>Disable_e</c>, computes a symbolic reduction using only
    /// <c>(Enable_e, Disable_e)</c> as the control criterion and restricts the localized controller's alphabet to
    /// <c>{e}</c> together with those communication events that label at least one non-self-loop transition in the
    /// reduced automaton. Controllable events with <c>Disable_e == False</c> never require control and need no local
    /// controller.
    /// </para>
    /// <para>
    /// Reference:
    /// K. Cai and W. M. Wonham, "Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event
    /// Systems", IEEE Transactions on Automatic Control 55(3), 605-618, 2010. doi:10.1109/TAC.2009.2039237
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option value in <paramref name="options"/> is invalid.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisor"/> is empty, or the symbolic block count exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public static SymbolicLocalizationResult LocalizeByEvent(
        SymbolicSupervisor supervisor,
        SymbolicReductionOptions options = null)
    {
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        var controllable = new List<AbstractEvent>();
        var events = supervisor.EventsArray;
        for (var e = 0; e < events.Length; e++)
        {
            if (events[e].IsControllable)
                controllable.Add(events[e]);
        }

        return LocalizeByEvent(supervisor, controllable, options);
    }

    /// <summary>
    /// Decomposes <paramref name="supervisor"/> into compact explicit local DFA controllers for the specified
    /// <paramref name="targetEvents"/> using symbolic event localization (Cai and Wonham, 2010).
    /// </summary>
    /// <param name="supervisor">The non-empty symbolic supervisor to localize. Must not be <c>null</c>.</param>
    /// <param name="targetEvents">
    /// Controllable events in <see cref="SymbolicSupervisor.Events"/> for which localized controllers are computed.
    /// </param>
    /// <param name="options">
    /// Optional reduction configuration. When <c>null</c>, default <see cref="SymbolicReductionOptions"/> are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicLocalizationResult"/> containing localized controllers for <paramref name="targetEvents"/>
    /// and an optional marking controller when <see cref="SymbolicReductionOptions.PreserveMarking"/> requires one.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisor"/>, <paramref name="targetEvents"/>, or an element of
    /// <paramref name="targetEvents"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// An event in <paramref name="targetEvents"/> is not controllable or does not belong to
    /// <see cref="SymbolicSupervisor.Events"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">An option value in <paramref name="options"/> is invalid.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisor"/> is empty, or the symbolic block count exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public static SymbolicLocalizationResult LocalizeByEvent(
        SymbolicSupervisor supervisor,
        IEnumerable<AbstractEvent> targetEvents,
        SymbolicReductionOptions options = null)
    {
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        if (targetEvents == null) throw new ArgumentNullException(nameof(targetEvents));
        options = ValidateReductionOptions(options);
        if (supervisor.IsEmpty)
            throw new InvalidOperationException("Cannot localize an empty symbolic supervisor.");

        var targetIndices = new List<int>();
        var seen = new HashSet<int>();
        foreach (var ev in targetEvents)
        {
            if (ev == null)
                throw new ArgumentNullException(nameof(targetEvents), "Target event collection cannot contain null elements.");
            if (!ev.IsControllable)
                throw new ArgumentException($"Event '{ev}' is not controllable and cannot be localized.", nameof(targetEvents));
            if (!supervisor.EventToIndex.TryGetValue(ev, out var evIdx))
                throw new ArgumentException($"Event '{ev}' does not belong to this symbolic supervisor's alphabet.", nameof(targetEvents));
            if (seen.Add(evIdx))
                targetIndices.Add(evIdx);
        }

        var workingSup = options.ReduceGuardsFirst
            ? ReduceGuards(supervisor, options.GuardReductionOptions).ReducedSupervisor
            : supervisor;

        using var ctx = new SymbolicReductionContext(workingSup, options.PreserveMarking);

        var eventResults = new List<SymbolicLocalizedEventResult>(targetIndices.Count);
        var controllers = new Dictionary<AbstractEvent, DeterministicFiniteAutomaton>();
        var allControllers = new List<DeterministicFiniteAutomaton>();
        var totalStates = 0;

        for (var i = 0; i < targetIndices.Count; i++)
        {
            var evIdx = targetIndices[i];
            var ev = workingSup.EventsArray[evIdx];

            if (ctx.Disable[evIdx] == BddManager.False)
            {
                eventResults.Add(new SymbolicLocalizedEventResult(
                    ev,
                    requiresControl: false,
                    controller: null,
                    quotientBlockCount: 0,
                    reducedStateCount: 0,
                    communicationEvents: Array.Empty<AbstractEvent>()));
                continue;
            }

            var (dfa, quotientBlocks, reducedStates, commEvents) = ReduceWithCriteria(
                ctx,
                new[] { evIdx },
                enforceMarking: false,
                localizeAlphabet: true,
                primaryEventIndex: evIdx,
                name: $"SymLoc({supervisor.SupervisorName}, {ev})",
                options: options);

            eventResults.Add(new SymbolicLocalizedEventResult(
                ev,
                requiresControl: true,
                controller: dfa,
                quotientBlockCount: quotientBlocks,
                reducedStateCount: reducedStates,
                communicationEvents: commEvents));
            controllers[ev] = dfa;
            allControllers.Add(dfa);
            totalStates += reducedStates;
        }

        DeterministicFiniteAutomaton markingController = null;
        if (options.PreserveMarking && ctx.MustNotMark != BddManager.False)
        {
            var (mDfa, _, mStates, _) = ReduceWithCriteria(
                ctx,
                Array.Empty<int>(),
                enforceMarking: true,
                localizeAlphabet: true,
                primaryEventIndex: -1,
                name: $"SymLoc({supervisor.SupervisorName}, Marking)",
                options: options);
            markingController = mDfa;
            allControllers.Add(mDfa);
            totalStates += mStates;
        }

        return new SymbolicLocalizationResult(
            eventResults.ToArray(),
            controllers,
            markingController,
            allControllers.ToArray(),
            supervisor.ReachableStateCount,
            totalStates,
            options.PreserveMarking);
    }

    private static SymbolicReductionOptions ValidateReductionOptions(SymbolicReductionOptions options)
    {
        options ??= new SymbolicReductionOptions();
        if (!Enum.IsDefined(typeof(SymbolicDfaReductionStrategy), options.Strategy))
            throw new ArgumentOutOfRangeException(nameof(options), options.Strategy, "Unsupported symbolic reduction strategy.");
        if (options.MaxBlocks <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxBlocks, "MaxBlocks must be positive.");
        if (options.MaxMergeIterations <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxMergeIterations, "MaxMergeIterations must be positive.");
        return options;
    }

    private static (DeterministicFiniteAutomaton Dfa, int QuotientBlocks, int ReducedStates, AbstractEvent[] CommEvents) ReduceWithCriteria(
        SymbolicReductionContext ctx,
        int[] targetControllableIndices,
        bool enforceMarking,
        bool localizeAlphabet,
        int primaryEventIndex,
        string name,
        SymbolicReductionOptions options)
    {
        var manager = ctx.Manager;
        var blocks = new List<int> { manager.AddRef(ctx.Reachable) };

        try
        {
            // 1. Build initial control-consistent (and marking-consistent) BDD partition of R.
            for (var t = 0; t < targetControllableIndices.Length; t++)
            {
                var evIdx = targetControllableIndices[t];
                var en = ctx.Enable[evIdx];
                var dis = ctx.Disable[evIdx];
                if (en == BddManager.False || dis == BddManager.False) continue;

                SplitPartitionByConflict(manager, blocks, en, dis, options.MaxBlocks);
            }

            if (enforceMarking && ctx.MustMark != BddManager.False && ctx.MustNotMark != BddManager.False)
                SplitPartitionByConflict(manager, blocks, ctx.MustMark, ctx.MustNotMark, options.MaxBlocks);

            // 2. Refine partition symbolically until every block has deterministic closed-loop transitions.
            var inQueue = new HashSet<int>();
            var queue = new Queue<int>();
            for (var i = 0; i < blocks.Count; i++)
            {
                inQueue.Add(i);
                queue.Enqueue(i);
            }

            while (queue.Count > 0)
            {
                var targetIdx = queue.Dequeue();
                inQueue.Remove(targetIdx);
                var targetBlock = manager.AddRef(blocks[targetIdx]);

                try
                {
                    for (var e = 0; e < ctx.EventCount; e++)
                    {
                        var active = ctx.Active[e];
                        if (active == BddManager.False) continue;

                        var pre = ctx.PreClosed(targetBlock, e);
                        if (pre == BddManager.False) continue;

                        try
                        {
                            var currentCount = blocks.Count;
                            for (var i = 0; i < currentCount; i++)
                            {
                                var b = blocks[i];
                                var p = manager.AddRef(manager.And(b, pre));
                                if (p == BddManager.False) continue;

                                var bActive = manager.AddRef(manager.And(b, active));
                                var q = manager.AddRef(manager.Diff(bActive, p));
                                manager.DelRef(bActive);

                                if (q == BddManager.False)
                                {
                                    manager.DelRef(p);
                                    continue;
                                }

                                manager.DelRef(q);

                                if (blocks.Count >= options.MaxBlocks)
                                {
                                    manager.DelRef(p);
                                    throw new InvalidOperationException(
                                        $"Symbolic partition refinement exceeded MaxBlocks ({options.MaxBlocks}).");
                                }

                                var rest = manager.AddRef(manager.Diff(b, p));
                                manager.DelRef(blocks[i]);
                                blocks[i] = rest;
                                var newIdx = blocks.Count;
                                blocks.Add(p);

                                if (inQueue.Add(i)) queue.Enqueue(i);
                                if (inQueue.Add(newIdx)) queue.Enqueue(newIdx);
                            }
                        }
                        finally
                        {
                            manager.DelRef(pre);
                        }
                    }
                }
                finally
                {
                    manager.DelRef(targetBlock);
                }
            }

            var quotientCount = blocks.Count;

            // 3. Extract quotient block attributes and deterministic transition table via symbolic post-images.
            var initialBlock = -1;
            var blockSucc = new int[quotientCount][];
            var blockEnables = new bool[quotientCount][];
            var blockDisables = new bool[quotientCount][];
            var blockMustMark = new bool[quotientCount];
            var blockMustNotMark = new bool[quotientCount];

            for (var i = 0; i < quotientCount; i++)
            {
                var b = blocks[i];
                if (initialBlock < 0 && Intersects(manager, b, ctx.Initial))
                    initialBlock = i;

                blockEnables[i] = new bool[targetControllableIndices.Length];
                blockDisables[i] = new bool[targetControllableIndices.Length];
                for (var t = 0; t < targetControllableIndices.Length; t++)
                {
                    var evIdx = targetControllableIndices[t];
                    blockEnables[i][t] = Intersects(manager, b, ctx.Enable[evIdx]);
                    blockDisables[i][t] = Intersects(manager, b, ctx.Disable[evIdx]);
                }

                if (enforceMarking)
                {
                    blockMustMark[i] = Intersects(manager, b, ctx.MustMark);
                    blockMustNotMark[i] = Intersects(manager, b, ctx.MustNotMark);
                }

                var succ = new int[ctx.EventCount];
                for (var e = 0; e < ctx.EventCount; e++)
                {
                    succ[e] = -1;
                    if (ctx.Active[e] == BddManager.False) continue;

                    var post = ctx.PostClosed(b, e);
                    if (post == BddManager.False) continue;

                    try
                    {
                        for (var j = 0; j < quotientCount; j++)
                        {
                            if (Intersects(manager, post, blocks[j]))
                            {
                                succ[e] = j;
                                break;
                            }
                        }
                    }
                    finally
                    {
                        manager.DelRef(post);
                    }
                }

                blockSucc[i] = succ;
            }

            if (initialBlock < 0)
                throw new InvalidOperationException("Initial state was not found in the symbolic reachable partition.");

            // 4. Optional greedy BDD-block control-cover merging (Su & Wonham 2004 lifted to BDD blocks).
            int[] blockToGroup;
            int groupCount;
            int[][] groupSucc;
            bool[] groupMarked;

            if (options.Strategy == SymbolicDfaReductionStrategy.SymbolicControlCover && quotientCount > 1)
            {
                if (options.UseFastPairMemoization && options.MaxMergeIterations == long.MaxValue)
                {
                    (blockToGroup, groupCount, groupSucc, groupMarked) = MergeSymbolicBlocksFast(
                        quotientCount,
                        blockSucc,
                        blockEnables,
                        blockDisables,
                        blockMustMark,
                        blockMustNotMark,
                        enforceMarking);
                }
                else
                {
                    (blockToGroup, groupCount, groupSucc, groupMarked) = MergeSymbolicBlocks(
                        manager,
                        blocks,
                        blockSucc,
                        blockEnables,
                        blockDisables,
                        blockMustMark,
                        blockMustNotMark,
                        enforceMarking,
                        options.MaxMergeIterations);
                }
            }
            else
            {
                blockToGroup = new int[quotientCount];
                groupSucc = blockSucc;
                groupMarked = new bool[quotientCount];
                for (var i = 0; i < quotientCount; i++)
                {
                    blockToGroup[i] = i;
                    groupMarked[i] = !enforceMarking || blockMustMark[i];
                }

                groupCount = quotientCount;
            }

            // 5. Build the explicit reduced DFA.
            var initGroup = blockToGroup[initialBlock];
            var orderedGroups = new int[groupCount];
            var groupToStateIdx = new int[groupCount];
            orderedGroups[0] = initGroup;
            groupToStateIdx[initGroup] = 0;
            var nextSlot = 1;
            for (var g = 0; g < groupCount; g++)
            {
                if (g == initGroup) continue;
                orderedGroups[nextSlot] = g;
                groupToStateIdx[g] = nextSlot;
                nextSlot++;
            }

            var states = new State[groupCount];
            for (var s = 0; s < groupCount; s++)
            {
                var g = orderedGroups[s];
                states[s] = new State($"q{s}", groupMarked[g] ? Marking.Marked : Marking.Unmarked);
            }

            var rawTransitions = new List<Transition>();
            var hasNonSelfLoop = new bool[ctx.EventCount];
            for (var s = 0; s < groupCount; s++)
            {
                var g = orderedGroups[s];
                var succ = groupSucc[g];
                for (var e = 0; e < ctx.EventCount; e++)
                {
                    var destGroup = succ[e];
                    if (destGroup < 0) continue;
                    var destStateIdx = groupToStateIdx[destGroup];
                    if (destStateIdx != s)
                        hasNonSelfLoop[e] = true;
                    rawTransitions.Add(new Transition(states[s], ctx.Events[e], states[destStateIdx]));
                }
            }

            var alphabet = new HashSet<AbstractEvent>();
            var commEvents = new List<AbstractEvent>();
            if (localizeAlphabet)
            {
                if (primaryEventIndex >= 0)
                    alphabet.Add(ctx.Events[primaryEventIndex]);

                for (var e = 0; e < ctx.EventCount; e++)
                {
                    if (e == primaryEventIndex) continue;
                    if (hasNonSelfLoop[e])
                    {
                        alphabet.Add(ctx.Events[e]);
                        commEvents.Add(ctx.Events[e]);
                    }
                }
            }
            else
            {
                for (var e = 0; e < ctx.EventCount; e++)
                    alphabet.Add(ctx.Events[e]);
            }

            var filteredTransitions = localizeAlphabet
                ? FilterTransitionsByAlphabet(rawTransitions, alphabet)
                : rawTransitions;

            var dfa = new DeterministicFiniteAutomaton(filteredTransitions, states[0], name, alphabet);
            return (dfa, quotientCount, groupCount, commEvents.ToArray());
        }
        finally
        {
            for (var i = 0; i < blocks.Count; i++)
                manager.DelRef(blocks[i]);
        }
    }

    private static List<Transition> FilterTransitionsByAlphabet(List<Transition> transitions, HashSet<AbstractEvent> alphabet)
    {
        var result = new List<Transition>(transitions.Count);
        for (var i = 0; i < transitions.Count; i++)
        {
            if (alphabet.Contains(transitions[i].Trigger))
                result.Add(transitions[i]);
        }

        return result;
    }

    private static void SplitPartitionByConflict(
        BddManager manager,
        List<int> blocks,
        int positivePred,
        int negativePred,
        int maxBlocks)
    {
        var count = blocks.Count;
        for (var i = 0; i < count; i++)
        {
            var b = blocks[i];
            if (!Intersects(manager, b, positivePred) || !Intersects(manager, b, negativePred))
                continue;

            if (blocks.Count >= maxBlocks)
                throw new InvalidOperationException(
                    $"Initial symbolic partition exceeded MaxBlocks ({maxBlocks}).");

            var bPos = manager.AddRef(manager.And(b, positivePred));
            var bRest = manager.AddRef(manager.Diff(b, bPos));
            manager.DelRef(blocks[i]);
            blocks[i] = bRest;
            blocks.Add(bPos);
        }
    }

    /// <summary>
    /// Greedy control-cover merging of symbolic blocks using backward propagation and rollback union-find,
    /// inspired by Liu et al. (2025), not their FLA. See <see cref="FastControlCoverEngine"/>.
    /// </summary>
    private static (int[] BlockToGroup, int GroupCount, int[][] GroupSucc, bool[] GroupMarked) MergeSymbolicBlocksFast(
        int m,
        int[][] blockSucc,
        bool[][] blockEnables,
        bool[][] blockDisables,
        bool[] blockMustMark,
        bool[] blockMustNotMark,
        bool enforceMarking)
    {
        var order = new int[m];
        for (var i = 0; i < m; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var da = CountTrue(blockDisables[a]);
            var db = CountTrue(blockDisables[b]);
            if (da != db) return da.CompareTo(db);
            var ea = CountTrue(blockEnables[a]);
            var eb = CountTrue(blockEnables[b]);
            if (ea != eb) return eb.CompareTo(ea);
            return a.CompareTo(b);
        });

        var engine = new FastControlCoverEngine(
            m,
            blockSucc[0].Length,
            blockSucc,
            blockEnables,
            blockDisables,
            blockMustMark,
            blockMustNotMark,
            enforceMarking);
        var blockToGroup = engine.Compute(order, out var groupCount);
        var groupMarked = new bool[groupCount];
        for (var g = 0; g < groupCount; g++)
            groupMarked[g] = !enforceMarking || engine.ClassMustMark[g];
        return (blockToGroup, groupCount, engine.ClassSucc, groupMarked);
    }

    private static (int[] BlockToGroup, int GroupCount, int[][] GroupSucc, bool[] GroupMarked) MergeSymbolicBlocks(
        BddManager manager,
        List<int> blocks,
        int[][] blockSucc,
        bool[][] blockEnables,
        bool[][] blockDisables,
        bool[] blockMustMark,
        bool[] blockMustNotMark,
        bool enforceMarking,
        long maxMergeIterations)
    {
        var m = blocks.Count;
        var eventCount = blockSucc[0].Length;
        var targetCount = blockEnables[0].Length;

        // Order candidate blocks by increasing disable count, then decreasing enable count (Su & Wonham 2004 heuristic).
        var order = new int[m];
        for (var i = 0; i < m; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var da = CountTrue(blockDisables[a]);
            var db = CountTrue(blockDisables[b]);
            if (da != db) return da.CompareTo(db);
            var ea = CountTrue(blockEnables[a]);
            var eb = CountTrue(blockEnables[b]);
            if (ea != eb) return eb.CompareTo(ea);
            return a.CompareTo(b);
        });

        var parent = new int[m];
        var alive = new bool[m];
        var gEnables = new bool[m][];
        var gDisables = new bool[m][];
        var gMustMark = new bool[m];
        var gMustNotMark = new bool[m];
        var gSucc = new int[m][];

        for (var i = 0; i < m; i++)
        {
            parent[i] = i;
            alive[i] = true;
            gEnables[i] = (bool[])blockEnables[i].Clone();
            gDisables[i] = (bool[])blockDisables[i].Clone();
            gMustMark[i] = blockMustMark[i];
            gMustNotMark[i] = blockMustNotMark[i];
            gSucc[i] = (int[])blockSucc[i].Clone();
        }

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        long iterations = 0;
        var tentativeParent = new Dictionary<int, int>();
        var tentativeState = new Dictionary<int, TentativeGroup>();
        var mergeQueue = new Queue<(int U, int V)>();
        var committedPairs = new List<(int Root, int Absorbed)>();

        int FindTentative(int x)
        {
            var r = Find(x);
            while (tentativeParent.TryGetValue(r, out var next) && next != r)
                r = next;
            return r;
        }

        TentativeGroup GetTentative(int root)
        {
            if (tentativeState.TryGetValue(root, out var state))
                return state;

            return new TentativeGroup(
                (bool[])gEnables[root].Clone(),
                (bool[])gDisables[root].Clone(),
                gMustMark[root],
                gMustNotMark[root],
                (int[])gSucc[root].Clone());
        }

        bool TryMerge(int rootA, int rootB)
        {
            tentativeParent.Clear();
            tentativeState.Clear();
            mergeQueue.Clear();
            committedPairs.Clear();

            mergeQueue.Enqueue((rootA, rootB));

            while (mergeQueue.Count > 0)
            {
                if (++iterations > maxMergeIterations)
                    return false;

                var (u, v) = mergeQueue.Dequeue();
                var ru = FindTentative(u);
                var rv = FindTentative(v);
                if (ru == rv) continue;

                var su = GetTentative(ru);
                var sv = GetTentative(rv);

                // Control-consistency check.
                for (var t = 0; t < targetCount; t++)
                {
                    if ((su.Enables[t] && sv.Disables[t]) || (sv.Enables[t] && su.Disables[t]))
                        return false;
                }

                // Marking-consistency check.
                if (enforceMarking &&
                    ((su.MustMark && sv.MustNotMark) || (sv.MustMark && su.MustNotMark)))
                    return false;

                // Merge rv into ru tentatively.
                for (var t = 0; t < targetCount; t++)
                {
                    su.Enables[t] |= sv.Enables[t];
                    su.Disables[t] |= sv.Disables[t];
                }

                su.MustMark |= sv.MustMark;
                su.MustNotMark |= sv.MustNotMark;

                for (var e = 0; e < eventCount; e++)
                {
                    var dstU = su.Succ[e];
                    var dstV = sv.Succ[e];
                    if (dstU >= 0 && dstV >= 0)
                    {
                        var tu = FindTentative(dstU);
                        var tv = FindTentative(dstV);
                        su.Succ[e] = tu;
                        if (tu != tv)
                            mergeQueue.Enqueue((tu, tv));
                    }
                    else if (dstV >= 0)
                    {
                        su.Succ[e] = dstV;
                    }
                }

                tentativeParent[rv] = ru;
                tentativeState[ru] = su;
                committedPairs.Add((ru, rv));
            }

            // Commit tentative merges to live groups and BDD blocks.
            foreach (var (ru, rv) in committedPairs)
            {
                parent[rv] = ru;
                alive[rv] = false;

                var mergedBdd = manager.AddRef(manager.Or(blocks[ru], blocks[rv]));
                manager.DelRef(blocks[ru]);
                manager.DelRef(blocks[rv]);
                blocks[ru] = mergedBdd;
                blocks[rv] = BddManager.False;
            }

            foreach (var pair in tentativeState)
            {
                var r = pair.Key;
                if (!alive[r]) continue;
                gEnables[r] = pair.Value.Enables;
                gDisables[r] = pair.Value.Disables;
                gMustMark[r] = pair.Value.MustMark;
                gMustNotMark[r] = pair.Value.MustNotMark;
                gSucc[r] = pair.Value.Succ;
            }

            // Remap all live transitions through updated representatives.
            for (var i = 0; i < m; i++)
            {
                if (!alive[i]) continue;
                var succ = gSucc[i];
                for (var e = 0; e < eventCount; e++)
                {
                    if (succ[e] >= 0)
                        succ[e] = Find(succ[e]);
                }
            }

            return true;
        }

        for (var idxA = 0; idxA < m && iterations <= maxMergeIterations; idxA++)
        {
            var ra = Find(order[idxA]);
            if (!alive[ra]) continue;

            for (var idxB = idxA + 1; idxB < m && iterations <= maxMergeIterations; idxB++)
            {
                var rb = Find(order[idxB]);
                if (!alive[rb] || ra == rb) continue;

                if (TryMerge(ra, rb))
                    ra = Find(ra);
            }
        }

        // Compact surviving groups into 0 .. groupCount - 1.
        var rootToCompact = new Dictionary<int, int>();
        var compactRoots = new List<int>();
        for (var i = 0; i < m; i++)
        {
            var r = Find(i);
            if (!rootToCompact.ContainsKey(r))
            {
                rootToCompact[r] = compactRoots.Count;
                compactRoots.Add(r);
            }
        }

        var groupCount = compactRoots.Count;
        var blockToGroup = new int[m];
        for (var i = 0; i < m; i++)
            blockToGroup[i] = rootToCompact[Find(i)];

        var finalSucc = new int[groupCount][];
        var finalMarked = new bool[groupCount];
        for (var g = 0; g < groupCount; g++)
        {
            var r = compactRoots[g];
            finalMarked[g] = !enforceMarking || gMustMark[r];
            var succ = new int[eventCount];
            for (var e = 0; e < eventCount; e++)
                succ[e] = gSucc[r][e] >= 0 ? rootToCompact[Find(gSucc[r][e])] : -1;
            finalSucc[g] = succ;
        }

        return (blockToGroup, groupCount, finalSucc, finalMarked);
    }

    private sealed class TentativeGroup
    {
        public readonly bool[] Enables;
        public readonly bool[] Disables;
        public bool MustMark;
        public bool MustNotMark;
        public readonly int[] Succ;

        public TentativeGroup(bool[] enables, bool[] disables, bool mustMark, bool mustNotMark, int[] succ)
        {
            Enables = enables;
            Disables = disables;
            MustMark = mustMark;
            MustNotMark = mustNotMark;
            Succ = succ;
        }
    }

    private static int CountTrue(bool[] flags)
    {
        var count = 0;
        for (var i = 0; i < flags.Length; i++)
            if (flags[i]) count++;
        return count;
    }

    private static bool Intersects(BddManager manager, int a, int b)
    {
        if (a == BddManager.False || b == BddManager.False) return false;
        var inter = manager.And(a, b);
        return inter != BddManager.False;
    }

    private static int[] BuildVarToAutomatonMap(SymbolicSupervisor supervisor)
    {
        var map = new int[supervisor.Manager.VariableCount];
        for (var v = 0; v < map.Length; v++) map[v] = -1;

        var bitCount = supervisor.BitCount;
        var firstVar = supervisor.FirstVar;
        for (var a = 0; a < bitCount.Length; a++)
        {
            var bits = bitCount[a];
            var baseVar = firstVar[a];
            for (var k = 0; k < bits; k++)
            {
                map[baseVar + 2 * k] = a;
                map[baseVar + 2 * k + 1] = a;
            }
        }

        return map;
    }

    private static int[] ExtractSupportAutomataIndices(BddManager manager, int bdd, int[] varToAut)
    {
        var vars = manager.SupportVariables(bdd);
        if (vars.Count == 0) return Array.Empty<int>();

        var seen = new HashSet<int>();
        var list = new List<int>();
        for (var i = 0; i < vars.Count; i++)
        {
            var a = varToAut[vars[i]];
            if (a >= 0 && seen.Add(a))
                list.Add(a);
        }

        list.Sort();
        return list.ToArray();
    }

    internal static int BuildPlantEnablePredicate(SymbolicSupervisor supervisor, int eventIndex)
    {
        var manager = supervisor.Manager;
        var plantCount = supervisor.Plants.Count;
        var involved = supervisor.EventAutomata[eventIndex];
        var acc = manager.AddRef(BddManager.True);

        for (var i = 0; i < involved.Length; i++)
        {
            var a = involved[i];
            if (a >= plantCount) continue;

            var localEn = BuildAutomatonEnablePredicate(supervisor, a, eventIndex);
            var next = manager.AddRef(manager.And(acc, localEn));
            manager.DelRef(acc);
            manager.DelRef(localEn);
            acc = next;
            if (acc == BddManager.False) break;
        }

        return acc;
    }

    private static int BuildAllAutomataEnablePredicate(SymbolicSupervisor supervisor, int eventIndex)
    {
        var manager = supervisor.Manager;
        var involved = supervisor.EventAutomata[eventIndex];
        var acc = manager.AddRef(BddManager.True);

        for (var i = 0; i < involved.Length; i++)
        {
            var a = involved[i];
            var localEn = BuildAutomatonEnablePredicate(supervisor, a, eventIndex);
            var next = manager.AddRef(manager.And(acc, localEn));
            manager.DelRef(acc);
            manager.DelRef(localEn);
            acc = next;
            if (acc == BddManager.False) break;
        }

        return acc;
    }

    private static int BuildAutomatonEnablePredicate(SymbolicSupervisor supervisor, int a, int eventIndex)
    {
        var manager = supervisor.Manager;
        if (!supervisor.TransitionsByAutomaton[a].TryGetValue(eventIndex, out var trans) || trans.Count == 0)
            return manager.AddRef(BddManager.False);

        if (supervisor.BitCount[a] == 0)
            return manager.AddRef(BddManager.True);

        var items = new List<int>(trans.Count);
        foreach (var pair in trans)
            items.Add(EncodeState(manager, supervisor.BitCount[a], supervisor.FirstVar[a], pair.Key, isNext: false));

        return BalancedOrConsume(manager, items);
    }

    private static int BuildPlantMarkedPredicate(SymbolicSupervisor supervisor, int reachable)
    {
        var manager = supervisor.Manager;
        var plantCount = supervisor.Plants.Count;
        var acc = manager.AddRef(reachable);

        for (var a = 0; a < plantCount; a++)
        {
            var states = supervisor.AutomatonStates[a];
            var items = new List<int>();
            for (var q = 0; q < states.Length; q++)
            {
                if (states[q].IsMarked)
                    items.Add(EncodeState(manager, supervisor.BitCount[a], supervisor.FirstVar[a], q, isNext: false));
            }

            if (items.Count == 0)
            {
                manager.DelRef(acc);
                return manager.AddRef(BddManager.False);
            }

            var markedA = BalancedOrConsume(manager, items);
            var next = manager.AddRef(manager.And(acc, markedA));
            manager.DelRef(acc);
            manager.DelRef(markedA);
            acc = next;
            if (acc == BddManager.False) break;
        }

        return acc;
    }

    private static int BuildLocalTransition(SymbolicSupervisor supervisor, int a, int eventIndex)
    {
        var manager = supervisor.Manager;
        if (!supervisor.TransitionsByAutomaton[a].TryGetValue(eventIndex, out var trans) || trans.Count == 0)
            return manager.AddRef(BddManager.False);

        if (supervisor.BitCount[a] == 0)
            return manager.AddRef(BddManager.True);

        var bits = supervisor.BitCount[a];
        var baseVar = supervisor.FirstVar[a];
        var items = new List<int>(trans.Count);
        foreach (var pair in trans)
            items.Add(EncodeTransitionPair(manager, bits, baseVar, pair.Key, pair.Value));

        return BalancedOrConsume(manager, items);
    }

    private static int EncodeState(BddManager manager, int bits, int baseVar, int code, bool isNext)
    {
        if (bits == 0) return manager.AddRef(BddManager.True);

        var offset = isNext ? 1 : 0;
        var acc = manager.AddRef(BddManager.True);
        for (var k = bits - 1; k >= 0; k--)
        {
            var varIdx = baseVar + 2 * k + offset;
            var bitVal = ((code >> (bits - 1 - k)) & 1) != 0;
            var lit = bitVal ? manager.Var(varIdx) : manager.NotVar(varIdx);
            var next = manager.AddRef(manager.And(lit, acc));
            manager.DelRef(acc);
            acc = next;
        }

        return acc;
    }

    private static int EncodeTransitionPair(BddManager manager, int bits, int baseVar, int srcCode, int dstCode)
    {
        if (bits == 0) return manager.AddRef(BddManager.True);

        var acc = manager.AddRef(BddManager.True);
        for (var k = bits - 1; k >= 0; k--)
        {
            var shift = bits - 1 - k;
            var srcBit = ((srcCode >> shift) & 1) != 0;
            var dstBit = ((dstCode >> shift) & 1) != 0;

            var nextLit = dstBit ? manager.Var(baseVar + 2 * k + 1) : manager.NotVar(baseVar + 2 * k + 1);
            var step1 = manager.AddRef(manager.And(nextLit, acc));
            manager.DelRef(acc);

            var curLit = srcBit ? manager.Var(baseVar + 2 * k) : manager.NotVar(baseVar + 2 * k);
            acc = manager.AddRef(manager.And(curLit, step1));
            manager.DelRef(step1);
        }

        return acc;
    }

    private static int BalancedOrConsume(BddManager manager, List<int> items)
    {
        if (items.Count == 0) return manager.AddRef(BddManager.False);
        while (items.Count > 1)
        {
            var next = new List<int>((items.Count + 1) / 2);
            for (var i = 0; i < items.Count; i += 2)
            {
                if (i + 1 < items.Count)
                {
                    var or = manager.AddRef(manager.Or(items[i], items[i + 1]));
                    manager.DelRef(items[i]);
                    manager.DelRef(items[i + 1]);
                    next.Add(or);
                }
                else
                {
                    next.Add(items[i]);
                }
            }

            items = next;
        }

        return items[0];
    }

    private sealed class SymbolicReductionContext : IDisposable
    {
        private readonly (int Relation, int SwapId)[][] _eventFactors;

        public BddManager Manager { get; }
        public AbstractEvent[] Events { get; }
        public int EventCount => Events.Length;
        public int Reachable { get; }
        public int Initial { get; }
        public int[] Enable { get; }
        public int[] Disable { get; }
        public int[] Active { get; }
        public int MustMark { get; }
        public int MustNotMark { get; }

        public SymbolicReductionContext(SymbolicSupervisor supervisor, bool computeMarking)
        {
            Manager = supervisor.Manager;
            Events = supervisor.EventsArray;
            Reachable = supervisor.ReachablePredicate;
            Initial = supervisor.InitialPredicate;

            var eventCount = Events.Length;
            Enable = new int[eventCount];
            Disable = new int[eventCount];
            Active = new int[eventCount];
            _eventFactors = new (int Relation, int SwapId)[eventCount][];

            var swapByAutomaton = new int[supervisor.AutomataArray.Length];
            var levels = new List<int>();
            for (var a = 0; a < swapByAutomaton.Length; a++)
            {
                var bits = supervisor.BitCount[a];
                if (bits == 0)
                {
                    swapByAutomaton[a] = -1;
                }
                else
                {
                    levels.Clear();
                    var baseVar = supervisor.FirstVar[a];
                    for (var k = 0; k < bits; k++)
                        levels.Add(baseVar + 2 * k);
                    swapByAutomaton[a] = Manager.GetOrCreateSwapRenaming(levels);
                }
            }

            for (var e = 0; e < eventCount; e++)
            {
                var involved = supervisor.EventAutomata[e];
                var factors = new (int Relation, int SwapId)[involved.Length];
                for (var i = 0; i < involved.Length; i++)
                {
                    var a = involved[i];
                    var local = BuildLocalTransition(supervisor, a, e);
                    factors[i] = (local, swapByAutomaton[a]);
                }

                _eventFactors[e] = factors;

                if (Events[e].IsControllable)
                {
                    var allEn = BuildAllAutomataEnablePredicate(supervisor, e);
                    var plantEn = BuildPlantEnablePredicate(supervisor, e);
                    var rAndAll = Manager.AddRef(Manager.And(Reachable, allEn));
                    var rAndPlant = Manager.AddRef(Manager.And(Reachable, plantEn));
                    var guard = supervisor.ControllableGuards[e];

                    Enable[e] = Manager.AddRef(Manager.And(rAndAll, guard));
                    Disable[e] = Manager.AddRef(Manager.Diff(rAndPlant, Enable[e]));
                    Active[e] = Manager.AddRef(Enable[e]);

                    Manager.DelRef(allEn);
                    Manager.DelRef(plantEn);
                    Manager.DelRef(rAndAll);
                    Manager.DelRef(rAndPlant);
                }
                else
                {
                    var allEn = BuildAllAutomataEnablePredicate(supervisor, e);
                    Enable[e] = Manager.AddRef(BddManager.False);
                    Disable[e] = Manager.AddRef(BddManager.False);
                    Active[e] = Manager.AddRef(Manager.And(Reachable, allEn));
                    Manager.DelRef(allEn);
                }
            }

            if (computeMarking)
            {
                var xm = supervisor.MarkedPredicate;
                var plantMarked = BuildPlantMarkedPredicate(supervisor, Reachable);
                MustMark = Manager.AddRef(Manager.And(Reachable, xm));
                MustNotMark = Manager.AddRef(Manager.Diff(plantMarked, xm));
                Manager.DelRef(plantMarked);
            }
            else
            {
                MustMark = Manager.AddRef(BddManager.False);
                MustNotMark = Manager.AddRef(BddManager.False);
            }
        }

        public int PreClosed(int targetSet, int eventIndex)
        {
            if (targetSet == BddManager.False || Active[eventIndex] == BddManager.False)
                return Manager.AddRef(BddManager.False);

            var factors = _eventFactors[eventIndex];
            var cur = Manager.AddRef(targetSet);

            for (var i = 0; i < factors.Length; i++)
            {
                var (rel, swapId) = factors[i];
                if (rel == BddManager.False)
                {
                    Manager.DelRef(cur);
                    return Manager.AddRef(BddManager.False);
                }

                if (swapId < 0) continue;

                var next = Manager.AddRef(Manager.RenameRelProd(rel, cur, swapId));
                Manager.DelRef(cur);
                cur = next;
                if (cur == BddManager.False)
                    return cur;
            }

            var restricted = Manager.AddRef(Manager.And(cur, Active[eventIndex]));
            Manager.DelRef(cur);
            return restricted;
        }

        public int PostClosed(int sourceSet, int eventIndex)
        {
            if (sourceSet == BddManager.False || Active[eventIndex] == BddManager.False)
                return Manager.AddRef(BddManager.False);

            var cur = Manager.AddRef(Manager.And(sourceSet, Active[eventIndex]));
            if (cur == BddManager.False) return cur;

            var factors = _eventFactors[eventIndex];
            for (var i = 0; i < factors.Length; i++)
            {
                var (rel, swapId) = factors[i];
                if (rel == BddManager.False)
                {
                    Manager.DelRef(cur);
                    return Manager.AddRef(BddManager.False);
                }

                if (swapId < 0) continue;

                var next = Manager.AddRef(Manager.RelProdRename(rel, cur, swapId));
                Manager.DelRef(cur);
                cur = next;
                if (cur == BddManager.False)
                    return cur;
            }

            var restricted = Manager.AddRef(Manager.And(cur, Reachable));
            Manager.DelRef(cur);
            return restricted;
        }

        public void Dispose()
        {
            for (var e = 0; e < EventCount; e++)
            {
                Manager.DelRef(Enable[e]);
                Manager.DelRef(Disable[e]);
                Manager.DelRef(Active[e]);
                var factors = _eventFactors[e];
                for (var i = 0; i < factors.Length; i++)
                    Manager.DelRef(factors[i].Relation);
            }

            Manager.DelRef(MustMark);
            Manager.DelRef(MustNotMark);
        }
    }
}
