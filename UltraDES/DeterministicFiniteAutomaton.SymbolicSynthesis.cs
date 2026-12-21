using System;
using System.Collections.Generic;
using UltraDES.Symbolic;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Synthesizes a monolithic supervisory controller symbolically using reduced ordered binary decision diagrams
    /// (ROBDDs) without constructing the explicit synchronous product of the plants and specifications.
    /// </summary>
    /// <param name="plants">
    /// Non-empty sequence of plant automata whose synchronous composition defines the uncontrolled plant.
    /// </param>
    /// <param name="specifications">
    /// Sequence of specification automata imposing safety and marking requirements; may be empty, in which case only
    /// plant marking (when <see cref="SymbolicSynthesisOptions.NonBlocking"/> is <c>true</c>) and any
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> constrain the controlled behavior.
    /// </param>
    /// <param name="options">
    /// Optional synthesis configuration controlling variable ordering, edge traversal order, reachability fixpoint
    /// algorithm, nonblocking synthesis, state-exclusion requirements, and <see cref="BddManager"/> sizing. When
    /// <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// </param>
    /// <returns>
    /// A new <see cref="SymbolicSupervisor"/> encoding the supremal controllable (and, when
    /// <see cref="SymbolicSynthesisOptions.NonBlocking"/> is <c>true</c>, nonblocking) closed-loop behavior. If no
    /// allowed initial state exists or any input automaton has a <c>null</c> initial state, the returned supervisor
    /// has <see cref="SymbolicSupervisor.IsEmpty"/> set to <c>true</c>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The synthesized supervisor realizes the exact same closed-loop generated and marked languages as
    /// <see cref="MonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, bool)"/>, further constrained by any
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/>. None of the input automata are mutated.
    /// </para>
    /// <para>
    /// <b>Algorithm.</b> Follows Algorithm 1 (Section 2.2), DCSH variable ordering (Section 4.2), edge ordering
    /// (Section 5), and efficient state-exclusion application (Algorithm 6, Section 6.2) of Thuijsman, Hendriks and
    /// Reniers (2024):
    /// (1) Extracts local states (initial state assigned code <c>0</c>), alphabets, and deterministic transitions of
    /// all plants and specifications, computes the automaton variable order and edge order, and allocates interleaved
    /// current/next-state Boolean variables (<c>2 * ceil(log2(|Q_a|))</c> variables per automaton).
    /// (2) Encodes valid-code states <c>V</c>, initial state <c>X0</c>, marked states <c>Xm</c>, per-event transition
    /// relations <c>T_e = TP_e AND TS_e</c>, and uncontrollable specification violations (states where an
    /// uncontrollable event is enabled in the plants but disabled in the specifications).
    /// (3) Forms the safe-state predicate <c>P = V \ violations</c> and applies any
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> according to
    /// <see cref="SymbolicSynthesisOptions.StateExclusionApplication"/> (<see cref="StateExclusionApplication.Naive"/>
    /// conjoins negated exclusions into <c>P</c>; <see cref="StateExclusionApplication.Efficient"/> restricts
    /// controllable transition relations and the uncontrollable safe-state predicate via Algorithm 6).
    /// (4) Iterates backward reachability using <see cref="SymbolicSynthesisOptions.ReachabilityAlgorithm"/>: when
    /// <see cref="SymbolicSynthesisOptions.NonBlocking"/> is <c>true</c>, alternates coreachability
    /// <c>BRS(N, edges, Xm AND N)</c> and uncontrollable bad-state removal <c>N := N \ BRS(V, uncontrollable, V \ N)</c>
    /// until <c>N</c> converges; when <c>false</c>, executes a single uncontrollable bad-state pass.
    /// (5) Extracts controllable event guards <c>G_e = N AND pre_e(N)</c>, tests emptiness (<c>X0 AND N == False</c>),
    /// computes the forward-reachable closed-loop state set from <c>X0 AND N</c>, counts
    /// <see cref="SymbolicSupervisor.ReachableStateCount"/>, triggers garbage collection, and records
    /// <see cref="SymbolicSupervisor.Statistics"/>.
    /// </para>
    /// <para>
    /// <b>Complexity.</b> Let <c>V = sum_a 2 * ceil(log2(|Q_a|))</c> be the total number of BDD variables across all
    /// input automata. In the worst case, ROBDD sizes and fixpoint computation require time and space exponential in
    /// <c>V</c> (up to the product state space size <c>prod_a |Q_a|</c>), though symbolic representation and DCSH
    /// variable ordering often scale to systems whose explicit synchronous product is intractable.
    /// </para>
    /// <para>
    /// References:
    /// P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes",
    /// SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013;
    /// W. M. Wonham and P. J. Ramadge, "On the Supremal Controllable Sublanguage of a Given Language",
    /// SIAM Journal on Control and Optimization 25(3), 637-659, 1987. doi:10.1137/0325036;
    /// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
    /// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>, contains a <c>null</c>
    /// element, or <see cref="SymbolicSynthesisOptions.StateExclusions"/> contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plants"/> contains no elements.</exception>
    /// <exception cref="ArgumentException">
    /// A <see cref="SymbolicStateExclusion"/> in <see cref="SymbolicSynthesisOptions.StateExclusions"/> references an
    /// automaton not present (by reference equality) in <paramref name="plants"/> or <paramref name="specifications"/>,
    /// or references a state not belonging to that automaton.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An option value (<see cref="SymbolicSynthesisOptions.VariableOrder"/>,
    /// <see cref="SymbolicSynthesisOptions.EdgeOrder"/>, <see cref="SymbolicSynthesisOptions.ReachabilityAlgorithm"/>,
    /// <see cref="SymbolicSynthesisOptions.StateExclusionApplication"/>,
    /// <see cref="SymbolicSynthesisOptions.InitialNodeCapacity"/>, <see cref="SymbolicSynthesisOptions.CacheSize"/>,
    /// or <see cref="SymbolicSynthesisOptions.MaxCacheSize"/>) is invalid or not positive.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// The underlying <see cref="BddManager"/> node table reaches maximum capacity (<c>2^30</c> slots) and garbage
    /// collection cannot reclaim any slots.
    /// </exception>
    public static SymbolicSupervisor SymbolicMonolithicSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions options = null)
    {
        if (plants == null)
            throw new ArgumentNullException(nameof(plants));
        if (specifications == null)
            throw new ArgumentNullException(nameof(specifications));

        var plantList = new List<DFA>();
        foreach (var p in plants)
        {
            if (p == null)
                throw new ArgumentNullException(nameof(plants), "Plant collection cannot contain null elements.");
            plantList.Add(p);
        }

        if (plantList.Count == 0)
            throw new InvalidOperationException("Sequence contains no elements.");

        var specList = new List<DFA>();
        foreach (var s in specifications)
        {
            if (s == null)
                throw new ArgumentNullException(nameof(specifications), "Specification collection cannot contain null elements.");
            specList.Add(s);
        }

        options ??= new SymbolicSynthesisOptions();

        return SymbolicSynthesisEngine.Synthesize(plantList.ToArray(), specList.ToArray(), options);
    }

    /// <summary>
    /// Synthesizes a monolithic supervisor symbolically with
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/> and
    /// immediately reduces it to a compact explicit <see cref="DeterministicFiniteAutomaton"/> without materializing
    /// the full explicit supervisor state space.
    /// </summary>
    /// <param name="plants">Non-empty sequence of plant automata.</param>
    /// <param name="specifications">Sequence of specification automata (may be empty).</param>
    /// <param name="synthesisOptions">
    /// Optional symbolic synthesis options. When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// </param>
    /// <param name="reductionOptions">
    /// Optional symbolic-to-DFA reduction options. When <c>null</c>, default <see cref="SymbolicReductionOptions"/>
    /// are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicDfaReductionResult"/> containing the reduced explicit supervisor automaton and reduction
    /// metrics.
    /// </returns>
    /// <remarks>
    /// Combines <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>
    /// with <see cref="SymbolicSupervisorReduction.ReduceToDeterministicFiniteAutomaton(SymbolicSupervisor, SymbolicReductionOptions)"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or contains a <c>null</c> element.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="plants"/> is empty, the synthesized symbolic supervisor is empty, or reduction exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public static SymbolicDfaReductionResult SymbolicMonolithicReducedSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions synthesisOptions = null,
        SymbolicReductionOptions reductionOptions = null)
    {
        var sup = SymbolicMonolithicSupervisor(plants, specifications, synthesisOptions);
        return SymbolicSupervisorReduction.ReduceToDeterministicFiniteAutomaton(sup, reductionOptions);
    }

    /// <summary>
    /// Synthesizes a monolithic supervisor symbolically with
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/> and
    /// immediately decomposes it into compact per-event localized explicit DFA controllers (Cai and Wonham, 2010)
    /// without materializing the full explicit supervisor state space.
    /// </summary>
    /// <param name="plants">Non-empty sequence of plant automata.</param>
    /// <param name="specifications">Sequence of specification automata (may be empty).</param>
    /// <param name="synthesisOptions">
    /// Optional symbolic synthesis options. When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// </param>
    /// <param name="reductionOptions">
    /// Optional symbolic localization options. When <c>null</c>, default <see cref="SymbolicReductionOptions"/> are
    /// used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicLocalizationResult"/> containing per-event localized controllers, an optional marking
    /// controller when required, and reduction metrics.
    /// </returns>
    /// <remarks>
    /// Combines <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>
    /// with <see cref="SymbolicSupervisorReduction.LocalizeByEvent(SymbolicSupervisor, SymbolicReductionOptions)"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or contains a <c>null</c> element.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="plants"/> is empty, the synthesized symbolic supervisor is empty, or localization exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public static SymbolicLocalizationResult SymbolicMonolithicLocalizedSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions synthesisOptions = null,
        SymbolicReductionOptions reductionOptions = null)
    {
        var sup = SymbolicMonolithicSupervisor(plants, specifications, synthesisOptions);
        return SymbolicSupervisorReduction.LocalizeByEvent(sup, reductionOptions);
    }
}
