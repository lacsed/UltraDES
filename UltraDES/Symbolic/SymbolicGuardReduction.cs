using System;
using System.Collections.Generic;
using System.Text;

namespace UltraDES.Symbolic;

/// <summary>
/// Selects the don't-care ROBDD minimization operator used by
/// <see cref="SymbolicSupervisorReduction.ReduceGuards(SymbolicSupervisor, SymbolicGuardReductionOptions)"/>.
/// </summary>
public enum SymbolicGuardReductionMethod
{
    /// <summary>
    /// Applies the Coudert and Madre (1990) <see cref="BddManager.Restrict(int, int)"/> operator, which never
    /// introduces Boolean variables outside the support of the enabled-state predicate.
    /// </summary>
    Restrict = 0,

    /// <summary>
    /// Applies the Coudert and Madre (1990) generalized cofactor <see cref="BddManager.Constrain(int, int)"/>.
    /// </summary>
    Constrain = 1,

    /// <summary>
    /// Evaluates both <see cref="BddManager.Restrict(int, int)"/> and <see cref="BddManager.Constrain(int, int)"/>
    /// alongside the original guard BDD and selects the representation with the fewest BDD nodes (ties broken in favor
    /// of <see cref="Restrict"/>, then <see cref="Constrain"/>, then the original guard). Guarantees the reduced guard
    /// never exceeds the original BDD node count.
    /// </summary>
    BestOfBoth = 2
}

/// <summary>
/// Configuration options for symbolic guard reduction via
/// <see cref="SymbolicSupervisorReduction.ReduceGuards(SymbolicSupervisor, SymbolicGuardReductionOptions)"/>.
/// </summary>
public sealed class SymbolicGuardReductionOptions
{
    /// <summary>
    /// Gets or sets the don't-care minimization operator applied to each controllable event guard.
    /// Defaults to <see cref="SymbolicGuardReductionMethod.BestOfBoth"/>.
    /// </summary>
    public SymbolicGuardReductionMethod Method { get; set; } = SymbolicGuardReductionMethod.BestOfBoth;

    /// <summary>
    /// Gets or sets a value indicating whether the care domain is restricted to the forward-reachable closed-loop
    /// state set <c>R</c> (<c>true</c>) or covers the full controlled-behavior predicate <c>N</c> (<c>false</c>).
    /// Defaults to <c>true</c>.
    /// </summary>
    /// <remarks>
    /// Restricting to <c>R</c> treats unreachable composite states as don't-cares while preserving the exact
    /// closed-loop behavior starting from <see cref="SymbolicSupervisor.InitialState"/>.
    /// </remarks>
    public bool RestrictToReachableStates { get; set; } = true;
}

/// <summary>
/// Per-event diagnostics and formatting utilities produced by
/// <see cref="SymbolicSupervisorReduction.ReduceGuards(SymbolicSupervisor, SymbolicGuardReductionOptions)"/>.
/// </summary>
public sealed class SymbolicEventGuardReductionInfo
{
    private readonly SymbolicSupervisor _supervisor;
    private readonly int[] _supportAutomataIndices;
    private readonly DeterministicFiniteAutomaton[] _supportAutomata;

    internal SymbolicEventGuardReductionInfo(
        SymbolicSupervisor supervisor,
        AbstractEvent ev,
        int originalBddNodes,
        int reducedBddNodes,
        int reducedGuardHandle,
        int[] supportAutomataIndices,
        DeterministicFiniteAutomaton[] supportAutomata)
    {
        _supervisor = supervisor;
        Event = ev;
        OriginalBddNodes = originalBddNodes;
        ReducedBddNodes = reducedBddNodes;
        ReducedGuardHandle = reducedGuardHandle;
        _supportAutomataIndices = supportAutomataIndices;
        _supportAutomata = supportAutomata;
    }

    /// <summary>
    /// Gets the controllable event whose guard was reduced.
    /// </summary>
    public AbstractEvent Event { get; }

    /// <summary>
    /// Gets the number of non-terminal BDD nodes in the event's original guard BDD.
    /// </summary>
    public int OriginalBddNodes { get; }

    /// <summary>
    /// Gets the number of non-terminal BDD nodes in the event's reduced guard BDD.
    /// </summary>
    public int ReducedBddNodes { get; }

    /// <summary>
    /// Gets a value indicating whether the reduced guard simplified to the constant <see cref="BddManager.True"/>
    /// (meaning the supervisor never needs to disable <see cref="Event"/> on the care domain).
    /// </summary>
    public bool IsAlwaysEnabled => ReducedGuardHandle == BddManager.True;

    /// <summary>
    /// Gets a value indicating whether the reduced guard simplified to the constant <see cref="BddManager.False"/>
    /// (meaning <see cref="Event"/> is disabled throughout the care domain).
    /// </summary>
    public bool IsAlwaysDisabled => ReducedGuardHandle == BddManager.False;

    /// <summary>
    /// Gets the sorted distinct indices into <see cref="SymbolicSupervisor.Automata"/> whose Boolean encoding
    /// variables appear in the reduced guard BDD.
    /// </summary>
    public IReadOnlyList<int> SupportAutomataIndices => _supportAutomataIndices;

    /// <summary>
    /// Gets the component automata in <see cref="SymbolicSupervisor.Automata"/> on which the reduced guard depends.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> SupportAutomata => _supportAutomata;

    /// <summary>
    /// Gets the BDD handle of the reduced guard inside <see cref="SymbolicSupervisor.Manager"/> (for advanced
    /// inspection; do not call <see cref="BddManager.DelRef"/> on this handle).
    /// </summary>
    public int ReducedGuardHandle { get; }

    /// <summary>
    /// Formats the reduced guard BDD as a human-readable disjunctive normal form (DNF) Boolean expression over
    /// component automaton states.
    /// </summary>
    /// <param name="maxTerms">
    /// Positive upper bound on the number of conjunction terms (BDD paths to <see cref="BddManager.True"/>) emitted
    /// before truncating with <c>" || ..."</c>. Defaults to <c>64</c>.
    /// </param>
    /// <returns>
    /// <c>"true"</c>, <c>"false"</c>, or a DNF string such as <c>"(M1 == Idle &amp;&amp; B == Empty)"</c>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTerms"/> is less than or equal to zero.</exception>
    public string FormatExpression(int maxTerms = 64)
    {
        if (maxTerms <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxTerms), maxTerms, "maxTerms must be positive.");

        if (ReducedGuardHandle == BddManager.True) return "true";
        if (ReducedGuardHandle == BddManager.False) return "false";

        var manager = _supervisor.Manager;
        var automata = _supervisor.AutomataArray;
        var automatonStates = _supervisor.AutomatonStates;
        var bitCount = _supervisor.BitCount;
        var firstVar = _supervisor.FirstVar;

        var varToAut = new int[manager.VariableCount];
        var varToBit = new int[manager.VariableCount];
        for (var v = 0; v < varToAut.Length; v++)
        {
            varToAut[v] = -1;
            varToBit[v] = -1;
        }

        for (var a = 0; a < automata.Length; a++)
        {
            var bits = bitCount[a];
            var baseVar = firstVar[a];
            for (var k = 0; k < bits; k++)
            {
                var curVar = baseVar + 2 * k;
                varToAut[curVar] = a;
                varToBit[curVar] = bits - 1 - k;
            }
        }

        var terms = new List<string>();
        var truncated = false;
        var assignedVal = new sbyte[manager.VariableCount];
        for (var i = 0; i < assignedVal.Length; i++) assignedVal[i] = -1;

        void Collect(int node)
        {
            if (truncated || node == BddManager.False) return;
            if (node == BddManager.True)
            {
                if (terms.Count >= maxTerms)
                {
                    truncated = true;
                    return;
                }

                terms.Add(FormatCube(automata, automatonStates, bitCount, firstVar, assignedVal));
                return;
            }

            var v = manager.VariableOf(node);
            assignedVal[v] = 0;
            Collect(manager.Low(node));
            assignedVal[v] = 1;
            Collect(manager.High(node));
            assignedVal[v] = -1;
        }

        Collect(ReducedGuardHandle);

        if (terms.Count == 0) return "false";
        var joined = string.Join(" || ", terms);
        return truncated ? joined + " || ..." : joined;
    }

    private static string FormatCube(
        DeterministicFiniteAutomaton[] automata,
        AbstractState[][] automatonStates,
        int[] bitCount,
        int[] firstVar,
        sbyte[] assignedVal)
    {
        var clauses = new List<string>();
        for (var a = 0; a < automata.Length; a++)
        {
            var bits = bitCount[a];
            if (bits == 0) continue;

            var baseVar = firstVar[a];
            var constrained = false;
            for (var k = 0; k < bits; k++)
            {
                if (assignedVal[baseVar + 2 * k] >= 0)
                {
                    constrained = true;
                    break;
                }
            }

            if (!constrained) continue;

            var states = automatonStates[a];
            var matching = new List<AbstractState>();
            for (var q = 0; q < states.Length; q++)
            {
                var ok = true;
                for (var k = 0; k < bits; k++)
                {
                    var req = assignedVal[baseVar + 2 * k];
                    if (req < 0) continue;
                    var bit = (q >> (bits - 1 - k)) & 1;
                    if (bit != req)
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok) matching.Add(states[q]);
            }

            if (matching.Count == states.Length) continue;
            if (matching.Count == 0) return "false";

            if (matching.Count == 1)
            {
                clauses.Add($"{automata[a].Name} == {matching[0]}");
            }
            else
            {
                var sb = new StringBuilder();
                sb.Append(automata[a].Name).Append(" in {");
                for (var i = 0; i < matching.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(matching[i]);
                }

                sb.Append('}');
                clauses.Add(sb.ToString());
            }
        }

        if (clauses.Count == 0) return "true";
        return clauses.Count == 1 ? clauses[0] : "(" + string.Join(" && ", clauses) + ")";
    }
}

/// <summary>
/// Result of symbolic guard reduction returned by
/// <see cref="SymbolicSupervisorReduction.ReduceGuards(SymbolicSupervisor, SymbolicGuardReductionOptions)"/>.
/// </summary>
public sealed class SymbolicGuardReductionResult
{
    private readonly Dictionary<AbstractEvent, SymbolicEventGuardReductionInfo> _byEvent;

    internal SymbolicGuardReductionResult(
        SymbolicSupervisor originalSupervisor,
        SymbolicSupervisor reducedSupervisor,
        SymbolicGuardReductionMethod methodUsed,
        int originalTotalGuardBddNodes,
        int reducedTotalGuardBddNodes,
        int originalSupervisorBddNodes,
        int reducedSupervisorBddNodes,
        SymbolicEventGuardReductionInfo[] eventGuards)
    {
        OriginalSupervisor = originalSupervisor;
        ReducedSupervisor = reducedSupervisor;
        MethodUsed = methodUsed;
        OriginalTotalGuardBddNodes = originalTotalGuardBddNodes;
        ReducedTotalGuardBddNodes = reducedTotalGuardBddNodes;
        OriginalSupervisorBddNodes = originalSupervisorBddNodes;
        ReducedSupervisorBddNodes = reducedSupervisorBddNodes;
        EventGuards = Array.AsReadOnly(eventGuards);

        _byEvent = new Dictionary<AbstractEvent, SymbolicEventGuardReductionInfo>(eventGuards.Length);
        for (var i = 0; i < eventGuards.Length; i++)
            _byEvent[eventGuards[i].Event] = eventGuards[i];
    }

    /// <summary>
    /// Gets the original (unmutated) <see cref="SymbolicSupervisor"/> passed to guard reduction.
    /// </summary>
    public SymbolicSupervisor OriginalSupervisor { get; }

    /// <summary>
    /// Gets the new <see cref="SymbolicSupervisor"/> whose controllable event guards have been replaced by their
    /// don't-care-minimized BDDs while preserving exact closed-loop behavior with
    /// <see cref="SymbolicSupervisor.Plants"/>.
    /// </summary>
    public SymbolicSupervisor ReducedSupervisor { get; }

    /// <summary>
    /// Gets the <see cref="SymbolicGuardReductionMethod"/> requested for this reduction.
    /// </summary>
    public SymbolicGuardReductionMethod MethodUsed { get; }

    /// <summary>
    /// Gets the number of distinct non-terminal BDD nodes shared across all controllable event guards prior to
    /// reduction.
    /// </summary>
    public int OriginalTotalGuardBddNodes { get; }

    /// <summary>
    /// Gets the number of distinct non-terminal BDD nodes shared across all controllable event guards after reduction.
    /// </summary>
    public int ReducedTotalGuardBddNodes { get; }

    /// <summary>
    /// Gets the shared BDD node count (<c>N</c> and all controllable event guards) of <see cref="OriginalSupervisor"/>.
    /// </summary>
    public int OriginalSupervisorBddNodes { get; }

    /// <summary>
    /// Gets the shared BDD node count (<c>N</c> and all reduced controllable event guards) of
    /// <see cref="ReducedSupervisor"/>.
    /// </summary>
    public int ReducedSupervisorBddNodes { get; }

    /// <summary>
    /// Gets the per-event guard reduction diagnostics for every controllable event in
    /// <see cref="SymbolicSupervisor.Events"/>, in model event order.
    /// </summary>
    public IReadOnlyList<SymbolicEventGuardReductionInfo> EventGuards { get; }

    /// <summary>
    /// Returns the <see cref="SymbolicEventGuardReductionInfo"/> for the specified controllable event.
    /// </summary>
    /// <param name="e">A controllable event in <see cref="SymbolicSupervisor.Events"/>.</param>
    /// <returns>The reduction info for <paramref name="e"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="e"/> is <c>null</c>.</exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="e"/> is not a controllable event present in <see cref="EventGuards"/>.
    /// </exception>
    public SymbolicEventGuardReductionInfo GetEventGuard(AbstractEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        return _byEvent[e];
    }
}
