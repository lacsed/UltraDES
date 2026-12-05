using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.Symbolic;

/// <summary>
/// Immutable snapshot of BDD, ordering, fixpoint, and state-space metrics collected during symbolic supervisor
/// synthesis (for both DFA and CIF models).
/// </summary>
/// <remarks>
/// <para>
/// Captures the performance and representation metrics defined in Thuijsman, Hendriks and Reniers (2024), including
/// Weighted Event Span (Section 4.1), peak used BDD nodes (Section 3.1), BDD operation count (Section 3.2), and
/// final supervisor BDD node counts.
/// </para>
/// <para>
/// Reference:
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public sealed class SymbolicSynthesisStatistics
{
    internal SymbolicSynthesisStatistics(
        int bddVariables,
        SymbolicVariableOrder variableOrderUsed,
        double weightedEventSpan,
        IReadOnlyList<string> automatonOrder,
        IReadOnlyList<string> edgeOrder,
        int fixpointIterations,
        long bddOperationCount,
        int peakUsedBddNodes,
        int peakAllocatedBddNodes,
        int garbageCollections,
        int controlledBehaviorBddNodes,
        int supervisorBddNodes,
        BigInteger reachableStates,
        SymbolicReachabilityAlgorithm reachabilityAlgorithm = SymbolicReachabilityAlgorithm.Saturation,
        long imageOperations = 0)
    {
        BddVariables = bddVariables;
        VariableOrderUsed = variableOrderUsed;
        WeightedEventSpan = weightedEventSpan;
        AutomatonOrder = automatonOrder;
        EdgeOrder = edgeOrder;
        FixpointIterations = fixpointIterations;
        BddOperationCount = bddOperationCount;
        PeakUsedBddNodes = peakUsedBddNodes;
        PeakAllocatedBddNodes = peakAllocatedBddNodes;
        GarbageCollections = garbageCollections;
        ControlledBehaviorBddNodes = controlledBehaviorBddNodes;
        SupervisorBddNodes = supervisorBddNodes;
        ReachableStates = reachableStates;
        ReachabilityAlgorithm = reachabilityAlgorithm;
        ImageOperations = imageOperations;
    }

    /// <summary>
    /// Gets the total number of Boolean variables (interleaved current-state and next-state variables) allocated in
    /// the <see cref="BddManager"/>.
    /// </summary>
    public int BddVariables { get; }

    /// <summary>
    /// Gets the concrete variable ordering selected and used for synthesis.
    /// Never equals <see cref="SymbolicVariableOrder.Dcsh"/>: when <see cref="SymbolicVariableOrder.Dcsh"/> was
    /// requested, reports the winning candidate (<see cref="SymbolicVariableOrder.WeightedCuthillMcKee"/>,
    /// <see cref="SymbolicVariableOrder.ReverseWeightedCuthillMcKee"/>, <see cref="SymbolicVariableOrder.Sloan"/>, or
    /// <see cref="SymbolicVariableOrder.ReverseSloan"/>).
    /// </summary>
    public SymbolicVariableOrder VariableOrderUsed { get; }

    /// <summary>
    /// Gets the Weighted Event Span (WES) quality metric (Eq. 5 of Thuijsman, Hendriks and Reniers, 2024) of
    /// <see cref="AutomatonOrder"/>, or <c>0.0</c> when there are no automata or no participating events.
    /// Lower values indicate tighter clustering of interacting variables near the bottom of the BDD.
    /// </summary>
    public double WeightedEventSpan { get; }

    /// <summary>
    /// Gets a read-only list of the automaton (or CIF variable) names ordered from top (lowest BDD variable index)
    /// to bottom (highest BDD variable index).
    /// </summary>
    public IReadOnlyList<string> AutomatonOrder { get; }

    /// <summary>
    /// Gets a read-only list of the event names in the base edge traversal order configured for synthesis.
    /// </summary>
    public IReadOnlyList<string> EdgeOrder { get; }

    /// <summary>
    /// Gets the number of outer fixpoint iterations performed by the symbolic synthesis loop (Algorithm 1 of
    /// Thuijsman, Hendriks and Reniers, 2024). Equal to <c>1</c> when <see cref="SymbolicSynthesisOptions.NonBlocking"/>
    /// is <c>false</c>.
    /// </summary>
    public int FixpointIterations { get; }

    /// <summary>
    /// Gets the total number of recursive BDD expansion steps (computed-table misses, <see cref="BddManager.OperationCount"/>)
    /// performed during synthesis (Thuijsman, Hendriks and Reniers, 2024, Section 3.2).
    /// </summary>
    /// <remarks>
    /// When a single <see cref="BddManager"/> is shared across modules in modular symbolic synthesis
    /// (<see cref="SymbolicSynthesisOptions.ShareBddManagerAcrossModules"/>), reports the delta performed for this
    /// module.
    /// </remarks>
    public long BddOperationCount { get; }

    /// <summary>
    /// Gets the peak number of live (used) non-terminal BDD nodes observed during synthesis
    /// (<see cref="BddManager.PeakUsedNodes"/>; Thuijsman, Hendriks and Reniers, 2024, Section 3.1).
    /// </summary>
    /// <remarks>
    /// Exact when <see cref="SymbolicSynthesisOptions.ExactPeakTracking"/> is <c>true</c>; otherwise sampled at
    /// garbage collections and at the end of synthesis. When the <see cref="BddManager"/> is shared across modules,
    /// reports the manager-wide peak observed up to the completion of this module.
    /// </remarks>
    public int PeakUsedBddNodes { get; }

    /// <summary>
    /// Gets the peak number of allocated non-terminal BDD node slots (<see cref="BddManager.PeakAllocatedNodes"/>)
    /// observed during synthesis, including uncollected dead nodes.
    /// </summary>
    /// <remarks>
    /// When the <see cref="BddManager"/> is shared across modules in modular symbolic synthesis, reports the
    /// manager-wide peak observed up to the completion of this module.
    /// </remarks>
    public int PeakAllocatedBddNodes { get; }

    /// <summary>
    /// Gets the number of BDD garbage collections performed during synthesis (including the final collection prior to
    /// statistics extraction).
    /// </summary>
    /// <remarks>
    /// When the <see cref="BddManager"/> is shared across modules in modular symbolic synthesis, reports the delta of
    /// <see cref="BddManager.GarbageCollections"/> performed for this module.
    /// </remarks>
    public int GarbageCollections { get; }

    /// <summary>
    /// Gets the number of distinct non-terminal BDD nodes in the final controlled-behavior (allowed-state) predicate <c>N</c>.
    /// </summary>
    public int ControlledBehaviorBddNodes { get; }

    /// <summary>
    /// Gets the number of distinct non-terminal BDD nodes shared across the final controlled-behavior predicate <c>N</c>
    /// and all controllable event guard predicates <c>G_e</c>.
    /// </summary>
    public int SupervisorBddNodes { get; }

    /// <summary>
    /// Gets the exact number of reachable closed-loop states computed during synthesis (<see cref="BigInteger.Zero"/>
    /// when the supervisor is empty).
    /// </summary>
    /// <remarks>
    /// For CIF synthesis with <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to <c>false</c>,
    /// forward reachability is deferred and this property is <see cref="BigInteger.Zero"/>; access
    /// <see cref="Cif.CifSymbolicSupervisor.ReachableStates"/> to compute the reachable state count on demand.
    /// </remarks>
    public BigInteger ReachableStates { get; }

    /// <summary>
    /// Gets the <see cref="SymbolicReachabilityAlgorithm"/> used for forward and backward reachability during synthesis.
    /// </summary>
    public SymbolicReachabilityAlgorithm ReachabilityAlgorithm { get; }

    /// <summary>
    /// Gets the total number of symbolic image and pre-image relational product operations performed during
    /// state-exclusion processing, fixpoint synthesis, guard extraction, and forward reachability.
    /// </summary>
    public long ImageOperations { get; }
}
