using System;
using System.Collections.Generic;

namespace UltraDES.Symbolic;

/// <summary>
/// Specifies the BDD variable ordering heuristic used for symbolic supervisor synthesis.
/// </summary>
public enum SymbolicVariableOrder
{
    /// <summary>
    /// Plants in the order given, followed by specifications in the order given.
    /// </summary>
    Natural,

    /// <summary>
    /// The reverse of <see cref="Natural"/>.
    /// </summary>
    ReverseNatural,

    /// <summary>
    /// Weighted Cuthill-McKee ordering on the Numerical Design Structure Matrix (Algorithm 3 of
    /// Thuijsman, Hendriks and Reniers, 2024).
    /// </summary>
    WeightedCuthillMcKee,

    /// <summary>
    /// The reverse of <see cref="WeightedCuthillMcKee"/>.
    /// </summary>
    ReverseWeightedCuthillMcKee,

    /// <summary>
    /// Sloan (1989) profile and wavefront reduction ordering on the unweighted interaction graph.
    /// </summary>
    Sloan,

    /// <summary>
    /// The reverse of <see cref="Sloan"/>.
    /// </summary>
    ReverseSloan,

    /// <summary>
    /// DCSH heuristic (Section 4.2 of Thuijsman, Hendriks and Reniers, 2024): evaluates
    /// <see cref="WeightedCuthillMcKee"/>, <see cref="ReverseWeightedCuthillMcKee"/>,
    /// <see cref="Sloan"/> and <see cref="ReverseSloan"/>, and selects the one with the lowest
    /// Weighted Event Span (ties broken in that order).
    /// </summary>
    Dcsh
}

/// <summary>
/// Specifies the order in which event transition relations (edges) are processed during
/// symbolic backward and forward reachability.
/// </summary>
public enum SymbolicEdgeOrder
{
    /// <summary>
    /// Events in order of first appearance when scanning plants then specifications
    /// (each automaton's <see cref="DeterministicFiniteAutomaton.Events"/> followed by its transitions).
    /// </summary>
    Model,

    /// <summary>
    /// The reverse of <see cref="Model"/>.
    /// </summary>
    ReverseModel,

    /// <summary>
    /// Events sorted by <see cref="StringComparer.Ordinal"/> on <see cref="object.ToString()"/>.
    /// </summary>
    Sorted,

    /// <summary>
    /// The reverse of <see cref="Sorted"/>.
    /// </summary>
    ReverseSorted,

    /// <summary>
    /// A deterministic pseudo-random permutation controlled by
    /// <see cref="SymbolicSynthesisOptions.RandomSeed"/>.
    /// </summary>
    Random
}

/// <summary>
/// Specifies the fixpoint exploration strategy used for symbolic forward and backward reachability.
/// </summary>
public enum SymbolicReachabilityAlgorithm
{
    /// <summary>
    /// Legacy strategy: frontier-based breadth-first search for forward reachability and repeated sweeps over all
    /// edges in the configured <see cref="SymbolicEdgeOrder"/> for backward reachability.
    /// </summary>
    Legacy,

    /// <summary>
    /// Chaining strategy: repeated sweeps over the edges in the configured <see cref="SymbolicEdgeOrder"/>, applying
    /// each edge to the entire current state set and merging newly reached states immediately before moving to the
    /// next edge.
    /// </summary>
    Chaining,

    /// <summary>
    /// Saturation strategy (CIF / Ciardo-style): sorts edges deepest-first by the BDD level of their topmost
    /// participating current-state variable (breaking ties by the configured <see cref="SymbolicEdgeOrder"/>),
    /// saturating each edge exhaustively and restarting from the deepest edge whenever a higher-level edge adds new
    /// states.
    /// </summary>
    Saturation
}

/// <summary>
/// Specifies how state-exclusion requirements (<see cref="SymbolicStateExclusion"/>) are applied
/// during symbolic supervisor synthesis.
/// </summary>
public enum StateExclusionApplication
{
    /// <summary>
    /// Applies state-exclusion requirements efficiently via Algorithm 6 of Thuijsman, Hendriks and
    /// Reniers (2024), restricting guards of controllable edges and the safe-state predicate for
    /// uncontrollable edges.
    /// </summary>
    Efficient,

    /// <summary>
    /// Conjoins all state-exclusion predicates directly into the initial safe-state predicate
    /// (the baseline approach in Section 6.1 of Thuijsman, Hendriks and Reniers, 2024).
    /// </summary>
    Naive
}

/// <summary>
/// Represents a state-exclusion requirement specifying a forbidden combination of local states:
/// the controlled system must never simultaneously reside in all listed automaton states.
/// </summary>
public sealed class SymbolicStateExclusion
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SymbolicStateExclusion"/> class.
    /// </summary>
    /// <param name="forbiddenCombination">
    /// One or more <c>(Automaton, State)</c> pairs that must not hold simultaneously. Automata are
    /// matched by reference against the plants and specifications passed to synthesis.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="forbiddenCombination"/> is <c>null</c>, empty, or contains a <c>null</c>
    /// automaton or state.
    /// </exception>
    public SymbolicStateExclusion(params (DeterministicFiniteAutomaton Automaton, AbstractState State)[] forbiddenCombination)
    {
        if (forbiddenCombination == null || forbiddenCombination.Length == 0)
            throw new ArgumentException("The forbidden combination must be non-empty.", nameof(forbiddenCombination));

        var copy = new (DeterministicFiniteAutomaton Automaton, AbstractState State)[forbiddenCombination.Length];
        for (var i = 0; i < forbiddenCombination.Length; i++)
        {
            var entry = forbiddenCombination[i];
            if (entry.Automaton == null || entry.State == null)
                throw new ArgumentException("The forbidden combination cannot contain null automata or states.", nameof(forbiddenCombination));
            copy[i] = entry;
        }

        ForbiddenCombination = Array.AsReadOnly(copy);
    }

    /// <summary>
    /// Gets the list of <c>(Automaton, State)</c> pairs forming the forbidden state combination.
    /// </summary>
    public IReadOnlyList<(DeterministicFiniteAutomaton Automaton, AbstractState State)> ForbiddenCombination { get; }
}

/// <summary>
/// Configuration options for symbolic monolithic supervisor synthesis.
/// </summary>
public sealed class SymbolicSynthesisOptions
{
    /// <summary>
    /// Gets or sets the BDD variable ordering heuristic. Defaults to <see cref="SymbolicVariableOrder.Dcsh"/>.
    /// </summary>
    public SymbolicVariableOrder VariableOrder { get; set; } = SymbolicVariableOrder.Dcsh;

    /// <summary>
    /// Gets or sets the edge traversal order for symbolic reachability. Defaults to
    /// <see cref="SymbolicEdgeOrder.Model"/>, which combined with <see cref="SymbolicVariableOrder.Dcsh"/> had the
    /// lowest geometric-mean slowdown in the ordering study of the symbolic benchmark (1.27 versus 3.88 for
    /// <see cref="SymbolicEdgeOrder.ReverseModel"/>).
    /// </summary>
    public SymbolicEdgeOrder EdgeOrder { get; set; } = SymbolicEdgeOrder.Model;

    /// <summary>
    /// Gets or sets the reachability fixpoint algorithm used during synthesis and symbolic conflict checking.
    /// Defaults to <see cref="SymbolicReachabilityAlgorithm.Chaining"/>, the fastest strategy on the benchmark families
    /// (transfer line, cluster tool, random chains); <see cref="SymbolicReachabilityAlgorithm.Saturation"/> was up to
    /// ~1.8x faster on dining philosophers but much slower on transfer lines.
    /// </summary>
    public SymbolicReachabilityAlgorithm ReachabilityAlgorithm { get; set; } = SymbolicReachabilityAlgorithm.Chaining;

    /// <summary>
    /// Gets or sets a value indicating whether the synthesized supervisor must be nonblocking.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool NonBlocking { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Cif.CifSynthesis.Synthesize"/> computes the states reachable
    /// from the allowed initial states (forward reachability) as part of synthesis. Defaults to <c>true</c>
    /// (the behavior before this option existed).
    /// <para>
    /// When <c>false</c>, the synthesis stops after the nonblocking and safety fixpoint, like ESCET's
    /// <c>cifdatasynth</c> without <c>--forward-reach</c>: the forward reachability BDD can be far larger than the
    /// supervisor itself (the CIF bridge model needs 2.8 s for the fixpoint and more than 1800 s for forward
    /// reachability). <see cref="Cif.CifSymbolicSupervisor.ControlledBehaviorStates"/>, the guards, <c>IsAllowed</c>,
    /// <c>IsEnabled</c>, <c>EnabledEvents</c> and <c>Successors</c> are identical in both modes. The reachable set is then
    /// computed on demand, once, the first time <see cref="Cif.CifSymbolicSupervisor.ReachableStates"/>,
    /// <see cref="Cif.CifSymbolicSupervisor.IsReachable"/> or
    /// <see cref="Cif.CifSymbolicSupervisor.ToDeterministicFiniteAutomaton"/> is used. In that mode
    /// <see cref="SymbolicSynthesisStatistics.ReachableStates"/> is <c>0</c> (not computed) and the node and operation
    /// counters of <see cref="Cif.CifSymbolicSupervisor.Statistics"/> cover only synthesis, not the on-demand step.
    /// </para>
    /// <para>This option is only used by CIF synthesis; DFA synthesis always computes the reachable supervisor.</para>
    /// </summary>
    public bool ComputeReachableStates { get; set; } = true;

    /// <summary>
    /// Gets or sets the random seed used when <see cref="EdgeOrder"/> is <see cref="SymbolicEdgeOrder.Random"/>.
    /// Defaults to <c>0</c>.
    /// </summary>
    public int RandomSeed { get; set; } = 0;

    /// <summary>
    /// Gets or sets the list of state-exclusion requirements to enforce during synthesis.
    /// </summary>
    public IList<SymbolicStateExclusion> StateExclusions { get; set; } = new List<SymbolicStateExclusion>();

    /// <summary>
    /// Gets or sets how <see cref="StateExclusions"/> are applied during synthesis. Defaults to
    /// <see cref="StateExclusionApplication.Efficient"/>.
    /// </summary>
    public StateExclusionApplication StateExclusionApplication { get; set; } = StateExclusionApplication.Efficient;

    /// <summary>
    /// Gets or sets a value indicating whether exact peak used BDD node tracking is enabled on the
    /// underlying <see cref="BddManager"/>. Defaults to <c>false</c>.
    /// </summary>
    public bool ExactPeakTracking { get; set; } = false;

    /// <summary>
    /// Gets or sets the initial node table capacity of the underlying <see cref="BddManager"/>.
    /// Defaults to <c>4096</c> (<c>1 &lt;&lt; 12</c>).
    /// </summary>
    public int InitialNodeCapacity { get; set; } = 1 << 12;

    /// <summary>
    /// Gets or sets the initial operation cache size (entries per cache) of the underlying
    /// <see cref="BddManager"/>. Caches grow with the node table up to <see cref="MaxCacheSize"/>.
    /// Defaults to <c>4096</c> (<c>1 &lt;&lt; 12</c>).
    /// </summary>
    public int CacheSize { get; set; } = 1 << 12;

    /// <summary>
    /// Gets or sets the maximum operation cache size (entries per cache) to which the underlying
    /// <see cref="BddManager"/> caches may grow as the node table expands. Must be positive. If less than
    /// or equal to <see cref="CacheSize"/>, the caches remain fixed at <see cref="CacheSize"/>.
    /// Defaults to <c>1048576</c> (<c>1 &lt;&lt; 20</c>).
    /// </summary>
    public int MaxCacheSize { get; set; } = 1 << 20;

    /// <summary>
    /// Gets or sets a value indicating whether
    /// <see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>
    /// shares a single <see cref="BddManager"/> across all modules, merges, and symbolic conflict checks.
    /// When <c>false</c>, the previous per-module behavior (a separate <see cref="BddManager"/> for each
    /// module, merge, and conflict check) is used instead, kept for comparison. This option only affects
    /// <see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool ShareBddManagerAcrossModules { get; set; } = true;
}
