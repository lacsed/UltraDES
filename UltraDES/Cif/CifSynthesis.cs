using System;
using UltraDES.Symbolic;

namespace UltraDES.Cif;

/// <summary>
/// Entry point for data-based symbolic monolithic supervisor synthesis of elaborated <see cref="CifModel"/>
/// specifications using reduced ordered binary decision diagrams (ROBDDs).
/// </summary>
/// <remarks>
/// <para>
/// Implements Eclipse ESCET v0.9 CIF data-based synthesis semantics together with DSM-based variable ordering
/// (Weighted Cuthill-McKee, Sloan, and DCSH), partitioned per-event transition relations, per-edge requirement
/// state-invariant application (Algorithm 6), and symbolic fixpoint synthesis (Algorithm 1) supporting legacy,
/// chaining, and Ciardo-style saturation reachability.
/// </para>
/// <para>
/// References:
/// P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes", SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013;
/// W. M. Wonham and P. J. Ramadge, "On the Supremal Controllable Sublanguage of a Given Language", SIAM Journal on Control and Optimization 25(3), 637-659, 1987. doi:10.1137/0325036;
/// R. E. Bryant, "Graph-Based Algorithms for Boolean Function Manipulation", IEEE Transactions on Computers C-35(8), 677-691, 1986. doi:10.1109/TC.1986.1676819;
/// G. Ciardo, G. Luettgen and R. Siminiceanu, "Saturation: An Efficient Iteration Strategy for Symbolic State-Space Generation", TACAS 2001, LNCS 2031, 328-342. doi:10.1007/3-540-45319-9_23;
/// S. W. Sloan, "A FORTRAN program for profile and wavefront reduction", International Journal for Numerical Methods in Engineering 28(11), 2651-2679, 1989. doi:10.1002/nme.1620281111;
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4;
/// Eclipse ESCET documentation, "CIF data-based synthesis tool", https://eclipse.dev/escet/cif/ (version 0.9).
/// </para>
/// </remarks>
public static class CifSynthesis
{
    /// <summary>
    /// Synthesizes a monolithic data-based symbolic supervisor for <paramref name="model"/> using ROBDDs.
    /// </summary>
    /// <param name="model">The elaborated CIF model to synthesize a supervisor for. Must not be <c>null</c>.</param>
    /// <param name="options">
    /// Optional synthesis configuration controlling variable ordering (<see cref="SymbolicSynthesisOptions.VariableOrder"/>),
    /// edge traversal order (<see cref="SymbolicSynthesisOptions.EdgeOrder"/>), reachability fixpoint algorithm
    /// (<see cref="SymbolicSynthesisOptions.ReachabilityAlgorithm"/>), nonblocking enforcement
    /// (<see cref="SymbolicSynthesisOptions.NonBlocking"/>), eager versus on-demand forward reachability
    /// (<see cref="SymbolicSynthesisOptions.ComputeReachableStates"/>), requirement state-invariant application
    /// (<see cref="SymbolicSynthesisOptions.StateExclusionApplication"/>), and <see cref="BddManager"/> sizing.
    /// When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// </param>
    /// <returns>
    /// A newly constructed <see cref="CifSymbolicSupervisor"/> encapsulating the controlled-behavior predicate
    /// <c>N</c>, per-event controllable guards, optional forward-reachable state set, and
    /// <see cref="SymbolicSynthesisStatistics"/>. If no initial state survives synthesis,
    /// <see cref="CifSymbolicSupervisor.IsEmpty"/> is <c>true</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="options"/>.<see cref="SymbolicSynthesisOptions.StateExclusions"/> is non-empty
    /// (DFA state exclusions are not applicable to CIF models; express them as CIF requirement state invariants instead).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An unsupported enum value is supplied for <see cref="SymbolicSynthesisOptions.VariableOrder"/>,
    /// <see cref="SymbolicSynthesisOptions.EdgeOrder"/>, <see cref="SymbolicSynthesisOptions.ReachabilityAlgorithm"/>,
    /// or <see cref="SymbolicSynthesisOptions.StateExclusionApplication"/>, or any of
    /// <see cref="SymbolicSynthesisOptions.InitialNodeCapacity"/>, <see cref="SymbolicSynthesisOptions.CacheSize"/>,
    /// or <see cref="SymbolicSynthesisOptions.MaxCacheSize"/> is not positive.
    /// </exception>
    /// <exception cref="CifUnsupportedException">
    /// An expression in <paramref name="model"/> contains integer division (<c>div</c>) or modulo (<c>mod</c>) by zero
    /// or by a non-constant divisor.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Algorithm.</b> Synthesis proceeds in five stages (Thuijsman, Hendriks and Reniers, 2024):
    /// </para>
    /// <list type="number">
    /// <item><description>
    /// <b>Variable and edge ordering:</b> Builds hyper-edges from each event's participating variables (alphabet
    /// automaton location variables and edge guard/update variables) and each invariant's variables, computes the CIF
    /// variable order according to <see cref="SymbolicSynthesisOptions.VariableOrder"/> (default
    /// <see cref="SymbolicVariableOrder.Dcsh"/>), and allocates interleaved current/next Boolean BDD variables
    /// (<c>2 * ceil(log2(|D_v|))</c> bits per variable <c>v</c>).
    /// </description></item>
    /// <item><description>
    /// <b>Symbolic encoding:</b> Encodes the valid-domain predicate <c>V</c>, plant state invariants, initial predicate
    /// <c>X0</c>, marked predicate <c>Xm</c>, partitioned per-event transition relations <c>T(e)</c> (treating
    /// requirement/supervisor automata as monitoring in the plant relation and integer-range update overflows as
    /// implicit requirements), and the immediate uncontrollable-violation predicate <c>BAD_unc</c>.
    /// </description></item>
    /// <item><description>
    /// <b>Requirement state invariants:</b> Applied either per edge combination via Algorithm 6 when
    /// <see cref="SymbolicSynthesisOptions.StateExclusionApplication"/> is
    /// <see cref="StateExclusionApplication.Efficient"/> (matching ESCET <c>cifdatasynth --state-req-invs=per-edge</c>),
    /// or conjoined directly into the initial safe-state predicate <c>P</c> when
    /// <see cref="StateExclusionApplication.Naive"/> is selected.
    /// </description></item>
    /// <item><description>
    /// <b>Fixpoint synthesis (Algorithm 1):</b> Starting from <c>N := P</c>, alternates backward reachability from
    /// <c>Xm AND N</c> over all edges and backward reachability from <c>V_plant AND NOT N</c> over uncontrollable edges
    /// until convergence when <see cref="SymbolicSynthesisOptions.NonBlocking"/> is <c>true</c>, or performs a single
    /// uncontrollable bad-state backward reachability pass when <c>false</c>.
    /// </description></item>
    /// <item><description>
    /// <b>Guard extraction and forward reachability:</b> Computes controllable event guards
    /// <c>G_e = N AND pre_e(N)</c>, counts <see cref="CifSymbolicSupervisor.ControlledBehaviorStates"/>, checks
    /// emptiness on <c>X0 AND N</c>, and computes forward reachability eagerly or configures on-demand evaluation
    /// according to <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/>.
    /// </description></item>
    /// </list>
    /// <para>
    /// <b>Complexity and side effects.</b> Worst-case time and memory are exponential in the total number of BDD
    /// variables <c>B = 2 * sum_v ceil(log2(|D_v|))</c> (due to worst-case ROBDD growth), though typically compact when
    /// variable ordering keeps event spans small. Each call creates an isolated <see cref="BddManager"/> and does not
    /// mutate <paramref name="model"/> or <paramref name="options"/>.
    /// </para>
    /// <para>
    /// References: Ramadge and Wonham (1987); Wonham and Ramadge (1987); Bryant (1986); Ciardo, Luettgen and
    /// Siminiceanu (2001); Sloan (1989); Thuijsman, Hendriks and Reniers (2024).
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// CifModel model = CifImporter.FromFile("bridge.cif");
    /// var options = new SymbolicSynthesisOptions { ComputeReachableStates = false };
    /// CifSymbolicSupervisor supervisor = CifSynthesis.Synthesize(model, options);
    /// </code>
    /// </example>
    public static CifSymbolicSupervisor Synthesize(CifModel model, SymbolicSynthesisOptions options = null)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        return CifSynthesisEngine.Synthesize(model, options ?? new SymbolicSynthesisOptions());
    }
}
