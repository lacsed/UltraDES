using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.Symbolic;

/// <summary>
/// Statistics collected during symbolic monolithic supervisor synthesis.
/// </summary>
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
    /// Gets the total number of Boolean variables (current and next) allocated in the BDD manager.
    /// </summary>
    public int BddVariables { get; }

    /// <summary>
    /// Gets the concrete variable ordering used for synthesis (never <see cref="SymbolicVariableOrder.Dcsh"/>).
    /// </summary>
    public SymbolicVariableOrder VariableOrderUsed { get; }

    /// <summary>
    /// Gets the Weighted Event Span (WES) of the chosen automaton variable order.
    /// </summary>
    public double WeightedEventSpan { get; }

    /// <summary>
    /// Gets the names of the automata in their BDD variable order (from top to bottom).
    /// </summary>
    public IReadOnlyList<string> AutomatonOrder { get; }

    /// <summary>
    /// Gets the names of the events in the edge traversal order used during synthesis.
    /// </summary>
    public IReadOnlyList<string> EdgeOrder { get; }

    /// <summary>
    /// Gets the number of outer fixpoint iterations performed by Algorithm 1.
    /// </summary>
    public int FixpointIterations { get; }

    /// <summary>
    /// Gets the total number of BDD recursive operation steps performed during synthesis.
    /// When the <see cref="BddManager"/> is shared across modules in modular symbolic synthesis, this
    /// reports the delta of <see cref="BddManager.OperationCount"/> performed for this module.
    /// </summary>
    public long BddOperationCount { get; }

    /// <summary>
    /// Gets the peak number of live (used) BDD nodes observed during synthesis.
    /// When the <see cref="BddManager"/> is shared across modules in modular symbolic synthesis, this
    /// reports the manager-wide peak observed up to the completion of this module.
    /// </summary>
    public int PeakUsedBddNodes { get; }

    /// <summary>
    /// Gets the peak number of allocated BDD nodes observed during synthesis.
    /// When the <see cref="BddManager"/> is shared across modules in modular symbolic synthesis, this
    /// reports the manager-wide peak observed up to the completion of this module.
    /// </summary>
    public int PeakAllocatedBddNodes { get; }

    /// <summary>
    /// Gets the number of BDD garbage collections performed during synthesis.
    /// When the <see cref="BddManager"/> is shared across modules in modular symbolic synthesis, this
    /// reports the delta of <see cref="BddManager.GarbageCollections"/> performed for this module.
    /// </summary>
    public int GarbageCollections { get; }

    /// <summary>
    /// Gets the number of BDD nodes in the final controlled-behavior predicate <c>N</c>.
    /// </summary>
    public int ControlledBehaviorBddNodes { get; }

    /// <summary>
    /// Gets the shared BDD node count of the controlled-behavior predicate <c>N</c> and all
    /// controllable event guard predicates.
    /// </summary>
    public int SupervisorBddNodes { get; }

    /// <summary>
    /// Gets the number of reachable closed-loop states of the synthesized supervisor. For CIF synthesis with
    /// <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to <c>false</c> it is <c>0</c> (not computed);
    /// use <c>CifSymbolicSupervisor.ReachableStates</c>, which computes it on demand.
    /// </summary>
    public BigInteger ReachableStates { get; }

    /// <summary>
    /// Gets the reachability fixpoint algorithm used during synthesis.
    /// </summary>
    public SymbolicReachabilityAlgorithm ReachabilityAlgorithm { get; }

    /// <summary>
    /// Gets the total number of image and pre-image relational product operations performed during synthesis.
    /// </summary>
    public long ImageOperations { get; }
}
