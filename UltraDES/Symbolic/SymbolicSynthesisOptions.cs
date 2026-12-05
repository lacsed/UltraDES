using System;
using System.Collections.Generic;

namespace UltraDES.Symbolic;

/// <summary>
/// Specifies the automaton-level BDD variable ordering heuristic used during symbolic supervisor synthesis.
/// </summary>
/// <remarks>
/// <para>
/// Each automaton (or CIF variable group) is assigned a contiguous block of interleaved current-state and next-state
/// MSB-first Boolean variables in the <see cref="BddManager"/> according to the selected permutation. Graph-based
/// heuristics operate on the automaton interaction graph whose edge weight between two automata is the number of
/// shared events (the Numerical Design Structure Matrix, NDSM), ordering connected components by descending size
/// (ties broken by ascending smallest automaton index).
/// </para>
/// <para>
/// References:
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4;
/// S. W. Sloan, "A FORTRAN program for profile and wavefront reduction", International Journal for Numerical Methods
/// in Engineering 28(11), 2651-2679, 1989. doi:10.1002/nme.1620281111
/// </para>
/// </remarks>
public enum SymbolicVariableOrder
{
    /// <summary>
    /// Places plants in the order supplied to synthesis, followed by specifications in the order supplied.
    /// </summary>
    Natural,

    /// <summary>
    /// Reverses <see cref="Natural"/>.
    /// </summary>
    ReverseNatural,

    /// <summary>
    /// Weighted Cuthill-McKee ordering on the Numerical Design Structure Matrix (Algorithm 3 of Thuijsman, Hendriks
    /// and Reniers, 2024): per connected component, runs breadth-first search from a pseudo-peripheral vertex, sorting
    /// unvisited neighbors by descending shared-event weight, then ascending unweighted degree, then ascending index.
    /// </summary>
    WeightedCuthillMcKee,

    /// <summary>
    /// Reverses <see cref="WeightedCuthillMcKee"/>.
    /// </summary>
    ReverseWeightedCuthillMcKee,

    /// <summary>
    /// Sloan (1989) profile and wavefront reduction ordering on the unweighted interaction graph with priority weights
    /// <c>W1 = 1</c> and <c>W2 = 2</c>, computed per connected component from a pseudo-peripheral vertex pair.
    /// </summary>
    Sloan,

    /// <summary>
    /// Reverses <see cref="Sloan"/>.
    /// </summary>
    ReverseSloan,

    /// <summary>
    /// DCSH combined heuristic (Section 4.2 of Thuijsman, Hendriks and Reniers, 2024): computes
    /// <see cref="WeightedCuthillMcKee"/>, <see cref="ReverseWeightedCuthillMcKee"/>, <see cref="Sloan"/>, and
    /// <see cref="ReverseSloan"/>, and selects the candidate with the lowest Weighted Event Span
    /// (<see cref="SymbolicSynthesisStatistics.WeightedEventSpan"/>), breaking ties in that order.
    /// </summary>
    Dcsh
}

/// <summary>
/// Specifies the base order in which event transition relations (edges) are processed during symbolic backward and
/// forward reachability and state-exclusion application.
/// </summary>
/// <remarks>
/// <para>
/// Directly determines the sweep order for <see cref="SymbolicReachabilityAlgorithm.Chaining"/> and
/// <see cref="SymbolicReachabilityAlgorithm.Legacy"/>, and serves as the deterministic tie-breaker for edges sharing
/// the same topmost BDD variable level in <see cref="SymbolicReachabilityAlgorithm.Saturation"/>.
/// </para>
/// <para>
/// Reference:
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public enum SymbolicEdgeOrder
{
    /// <summary>
    /// Orders events by first appearance when scanning plants followed by specifications (each automaton's
    /// <see cref="DeterministicFiniteAutomaton.Events"/> followed by its
    /// <see cref="DeterministicFiniteAutomaton.Transitions"/>).
    /// </summary>
    Model,

    /// <summary>
    /// Reverses <see cref="Model"/>.
    /// </summary>
    ReverseModel,

    /// <summary>
    /// Orders events lexicographically using <see cref="StringComparer.Ordinal"/> on <see cref="object.ToString()"/>,
    /// breaking ties by <see cref="Model"/> order.
    /// </summary>
    Sorted,

    /// <summary>
    /// Reverses <see cref="Sorted"/>.
    /// </summary>
    ReverseSorted,

    /// <summary>
    /// Applies a deterministic Fisher-Yates shuffle seeded by <see cref="SymbolicSynthesisOptions.RandomSeed"/>.
    /// </summary>
    Random
}

/// <summary>
/// Specifies the fixpoint iteration strategy used for symbolic forward and backward reachability during supervisor
/// synthesis and symbolic conflict checking.
/// </summary>
/// <remarks>
/// <para>
/// All three strategies compute the exact same reachability fixpoint and therefore produce identical synthesized
/// supervisors; they differ only in intermediate BDD sizes and iteration effort.
/// </para>
/// <para>
/// References:
/// G. Ciardo, G. Luettgen and R. Siminiceanu, "Saturation: An Efficient Iteration Strategy for Symbolic State-Space
/// Generation", TACAS 2001, LNCS 2031, 328-342. doi:10.1007/3-540-45319-9_23;
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public enum SymbolicReachabilityAlgorithm
{
    /// <summary>
    /// Legacy strategy: uses frontier-based breadth-first search for forward reachability and chaining sweeps over
    /// edges in <see cref="SymbolicEdgeOrder"/> for backward reachability.
    /// </summary>
    Legacy,

    /// <summary>
    /// Chaining strategy: repeatedly sweeps over all edges in the configured <see cref="SymbolicEdgeOrder"/>, applying
    /// each edge to the entire accumulated state set and merging newly discovered states immediately before advancing
    /// to the next edge, until a full sweep makes no change.
    /// </summary>
    Chaining,

    /// <summary>
    /// Saturation strategy (inspired by Ciardo, Luettgen and Siminiceanu, 2001): orders edges deepest-first by the
    /// BDD level of their topmost participating current-state variable (breaking ties by
    /// <see cref="SymbolicEdgeOrder"/>), saturating each edge to its local fixpoint on the incremental frontier and
    /// restarting from the deepest edge whenever a higher-level edge discovers new states.
    /// </summary>
    Saturation
}

/// <summary>
/// Specifies how state-exclusion requirements (<see cref="SymbolicStateExclusion"/>) and CIF state invariants are
/// incorporated into symbolic supervisor synthesis.
/// </summary>
/// <remarks>
/// <para>
/// Both modes enforce the exact same forbidden state combinations on the synthesized supervisor;
/// <see cref="Efficient"/> typically produces smaller intermediate BDDs during fixpoint synthesis.
/// </para>
/// <para>
/// Reference:
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public enum StateExclusionApplication
{
    /// <summary>
    /// Applies state-exclusion requirements via Algorithm 6 of Thuijsman, Hendriks and Reniers (2024): for each
    /// exclusion predicate <c>E</c> and edge <c>e</c> where <c>(G_e AND E) =&gt; pre_e(E)</c> does not hold, restricts
    /// the transition relation <c>T_e</c> by <c>pre_e(E)</c> for controllable edges or restricts the safe-state
    /// predicate <c>P</c> by <c>G_e =&gt; pre_e(E)</c> for uncontrollable edges, and restricts initial states by <c>E</c>.
    /// </summary>
    Efficient,

    /// <summary>
    /// Conjoins all negated forbidden-combination predicates directly into the initial safe-state predicate <c>P</c>
    /// and initial state predicate <c>X0</c> before running the fixpoint loop (baseline approach in Section 6.1 of
    /// Thuijsman, Hendriks and Reniers, 2024).
    /// </summary>
    Naive
}

/// <summary>
/// Represents an immutable state-exclusion requirement specifying a forbidden conjunction of local automaton states:
/// the controlled system must never simultaneously occupy all listed states.
/// </summary>
/// <remarks>
/// Used in <see cref="SymbolicSynthesisOptions.StateExclusions"/> for DFA symbolic synthesis. Each referenced
/// <see cref="DeterministicFiniteAutomaton"/> is matched by object reference equality against the plants and
/// specifications passed to synthesis.
/// </remarks>
public sealed class SymbolicStateExclusion
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SymbolicStateExclusion"/> class from a non-empty list of
    /// <c>(Automaton, State)</c> pairs that must not hold simultaneously.
    /// </summary>
    /// <param name="forbiddenCombination">
    /// One or more <c>(Automaton, State)</c> pairs forming the forbidden state combination. Defensively copied upon
    /// construction. Automata are matched by reference equality against the plants and specifications supplied to
    /// synthesis.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="forbiddenCombination"/> is <c>null</c>, has length zero, or contains a tuple with a <c>null</c>
    /// automaton or <c>null</c> state.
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
    /// Gets a non-empty read-only list of the <c>(Automaton, State)</c> pairs that must not occur simultaneously.
    /// </summary>
    public IReadOnlyList<(DeterministicFiniteAutomaton Automaton, AbstractState State)> ForbiddenCombination { get; }
}

/// <summary>
/// Mutable configuration options controlling BDD variable ordering, edge traversal order, reachability fixpoint
/// strategy, nonblocking synthesis, state-exclusion handling, and <see cref="BddManager"/> sizing for symbolic
/// supervisor synthesis.
/// </summary>
/// <remarks>
/// Shared across DFA monolithic synthesis
/// (<see cref="DeterministicFiniteAutomaton.SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>),
/// compositional modular symbolic synthesis
/// (<see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>),
/// and CIF data-based synthesis (<see cref="Cif.CifSynthesis.Synthesize"/>).
/// </remarks>
public sealed class SymbolicSynthesisOptions
{
    /// <summary>
    /// Gets or sets the BDD variable ordering heuristic. Defaults to <see cref="SymbolicVariableOrder.Dcsh"/>.
    /// </summary>
    public SymbolicVariableOrder VariableOrder { get; set; } = SymbolicVariableOrder.Dcsh;

    /// <summary>
    /// Gets or sets the base edge traversal order used during symbolic reachability and state-exclusion application.
    /// Defaults to <see cref="SymbolicEdgeOrder.Model"/>.
    /// </summary>
    /// <remarks>
    /// Combined with <see cref="SymbolicVariableOrder.Dcsh"/>, <see cref="SymbolicEdgeOrder.Model"/> exhibited the
    /// lowest geometric-mean slowdown in internal benchmark ordering studies compared to
    /// <see cref="SymbolicEdgeOrder.ReverseModel"/>.
    /// </remarks>
    public SymbolicEdgeOrder EdgeOrder { get; set; } = SymbolicEdgeOrder.Model;

    /// <summary>
    /// Gets or sets the reachability fixpoint algorithm used during synthesis and symbolic conflict checking.
    /// Defaults to <see cref="SymbolicReachabilityAlgorithm.Chaining"/>.
    /// </summary>
    /// <remarks>
    /// All choices produce identical supervisors; <see cref="SymbolicReachabilityAlgorithm.Chaining"/> is the fastest
    /// general-purpose default, whereas <see cref="SymbolicReachabilityAlgorithm.Saturation"/> can be faster on
    /// highly local models such as dining philosophers.
    /// </remarks>
    public SymbolicReachabilityAlgorithm ReachabilityAlgorithm { get; set; } = SymbolicReachabilityAlgorithm.Chaining;

    /// <summary>
    /// Gets or sets a value indicating whether the synthesized supervisor must be nonblocking (every allowed state
    /// can reach a marked state within the controlled behavior). Defaults to <c>true</c>.
    /// </summary>
    /// <remarks>
    /// When <c>false</c>, synthesis skips coreachability backward reachability and performs a single uncontrollable
    /// bad-state backward reachability pass to enforce safety and controllability only.
    /// </remarks>
    public bool NonBlocking { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Cif.CifSynthesis.Synthesize"/> eagerly computes the states
    /// forward-reachable from allowed initial states during synthesis. Defaults to <c>true</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Applies only to CIF synthesis; DFA synthesis always computes the reachable supervisor state set.
    /// </para>
    /// <para>
    /// When <c>false</c>, CIF synthesis stops after the safety and nonblocking fixpoint (matching Eclipse ESCET's
    /// <c>cifdatasynth</c> without <c>--forward-reach</c>; Fokkink et al., 2023), avoiding potentially huge
    /// forward-reachability BDDs. <see cref="Cif.CifSymbolicSupervisor.ControlledBehaviorStates"/>, controllable event
    /// guards, <see cref="Cif.CifSymbolicSupervisor.IsAllowed"/>, <see cref="Cif.CifSymbolicSupervisor.IsEnabled"/>,
    /// <see cref="Cif.CifSymbolicSupervisor.EnabledEvents"/>, and <see cref="Cif.CifSymbolicSupervisor.Successors"/>
    /// are unaffected. The reachable set is computed lazily once on the first call to
    /// <see cref="Cif.CifSymbolicSupervisor.ReachableStates"/>, <see cref="Cif.CifSymbolicSupervisor.IsReachable"/>,
    /// or <see cref="Cif.CifSymbolicSupervisor.ToDeterministicFiniteAutomaton"/>; until then
    /// <see cref="SymbolicSynthesisStatistics.ReachableStates"/> is <c>0</c>, and
    /// <see cref="Cif.CifSymbolicSupervisor.Statistics"/> covers only synthesis.
    /// </para>
    /// <para>
    /// Reference:
    /// W. J. Fokkink, Y. Goorden, D. Hendriks, D. A. van Beek et al., "Eclipse ESCET: The Eclipse Supervisory Control
    /// Engineering Toolkit", TACAS 2023 (Lecture Notes in Computer Science), 44-52. doi:10.1007/978-3-031-30820-8_6
    /// </para>
    /// </remarks>
    public bool ComputeReachableStates { get; set; } = true;

    /// <summary>
    /// Gets or sets the integer seed passed to <see cref="Random"/> when <see cref="EdgeOrder"/> is
    /// <see cref="SymbolicEdgeOrder.Random"/>. Defaults to <c>0</c>.
    /// </summary>
    public int RandomSeed { get; set; } = 0;

    /// <summary>
    /// Gets or sets the list of <see cref="SymbolicStateExclusion"/> requirements enforced during DFA symbolic
    /// synthesis. Defaults to an empty list; a <c>null</c> value is treated as no exclusions.
    /// </summary>
    /// <remarks>
    /// Not supported by <see cref="Cif.CifSynthesis.Synthesize"/>, which throws <see cref="ArgumentException"/> if
    /// this collection is non-empty (CIF models express exclusions via native state invariants).
    /// </remarks>
    public IList<SymbolicStateExclusion> StateExclusions { get; set; } = new List<SymbolicStateExclusion>();

    /// <summary>
    /// Gets or sets the strategy used to incorporate <see cref="StateExclusions"/> (and CIF state invariants) into
    /// synthesis. Defaults to <see cref="StateExclusionApplication.Efficient"/>.
    /// </summary>
    public StateExclusionApplication StateExclusionApplication { get; set; } = StateExclusionApplication.Efficient;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="BddManager.ExactPeakTracking"/> is enabled on the
    /// underlying <see cref="BddManager"/> during synthesis. Defaults to <c>false</c>.
    /// </summary>
    /// <remarks>
    /// Enabling exact tracking causes every reference-count drop to zero to scan the node table, adding O(Capacity)
    /// overhead per release.
    /// </remarks>
    public bool ExactPeakTracking { get; set; } = false;

    /// <summary>
    /// Gets or sets the initial node table capacity (in slots, including terminals) passed to the underlying
    /// <see cref="BddManager"/>. Must be positive; defaults to <c>4096</c> (<c>1 &lt;&lt; 12</c>).
    /// </summary>
    public int InitialNodeCapacity { get; set; } = 1 << 12;

    /// <summary>
    /// Gets or sets the initial size (in entries per computed table) of each operation cache in the underlying
    /// <see cref="BddManager"/>. Must be positive; rounded up to a power of two and allowed to grow up to
    /// <see cref="MaxCacheSize"/> as the node table expands. Defaults to <c>4096</c> (<c>1 &lt;&lt; 12</c>).
    /// </summary>
    public int CacheSize { get; set; } = 1 << 12;

    /// <summary>
    /// Gets or sets the maximum size (in entries per computed table) to which each operation cache in the underlying
    /// <see cref="BddManager"/> may grow as the node table expands. Must be positive; rounded up to a power of two
    /// (capped at <c>2^26</c>). If less than or equal to <see cref="CacheSize"/>, caches remain fixed at
    /// <see cref="CacheSize"/>. Defaults to <c>1048576</c> (<c>1 &lt;&lt; 20</c>).
    /// </summary>
    public int MaxCacheSize { get; set; } = 1 << 20;

    /// <summary>
    /// Gets or sets a value indicating whether
    /// <see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>
    /// allocates a single shared <see cref="BddManager"/> across all synthesized modules, merges, and symbolic
    /// conflict checks. Defaults to <c>true</c>.
    /// </summary>
    /// <remarks>
    /// When <c>false</c>, each module, merge, and conflict check creates its own isolated <see cref="BddManager"/> and
    /// structurally translates BDDs during conflict checks. This option affects only
    /// <see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>.
    /// </remarks>
    public bool ShareBddManagerAcrossModules { get; set; } = true;
}
