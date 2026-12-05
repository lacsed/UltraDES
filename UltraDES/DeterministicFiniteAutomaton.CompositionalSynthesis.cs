using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltraDES.Symbolic;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Holds immutable run statistics collected by
/// <see cref="DeterministicFiniteAutomaton.CompositionalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, out CompositionalSynthesisStatistics)"/>
/// and
/// <see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions, out CompositionalSynthesisStatistics)"/>.
/// </summary>
/// <remarks>
/// Instances are immutable, thread-safe for concurrent reads, and created only by the library.
/// </remarks>
public sealed class CompositionalSynthesisStatistics
{
    internal CompositionalSynthesisStatistics(
        int initialModules,
        int finalModules,
        int merges,
        int conflictChecks,
        long largestSupervisorStates,
        long totalSupervisorStates,
        int largestConflictCheckStates)
    {
        InitialModules = initialModules;
        FinalModules = finalModules;
        Merges = merges;
        ConflictChecks = conflictChecks;
        LargestSupervisorStates = largestSupervisorStates;
        TotalSupervisorStates = totalSupervisorStates;
        LargestConflictCheckStates = largestConflictCheckStates;
    }

    /// <summary>
    /// Gets the number of synthesis modules created before any conflict-driven merging.
    /// </summary>
    /// <value>
    /// A positive integer equal to the number of effective specifications (including any converted
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> specifications in symbolic runs) plus
    /// one module per remaining uncovered plant group closed under uncontrollable events; equal to
    /// <c>1</c> when a symbolic state exclusion forbids the initial state combination and exits
    /// before module construction.
    /// </value>
    public int InitialModules { get; }

    /// <summary>
    /// Gets the number of modules (and therefore of returned supervisors) at the end of the run.
    /// </summary>
    /// <value>
    /// An integer satisfying <c>1 &lt;= FinalModules &lt;= InitialModules</c>; equal to <c>1</c>
    /// when the result is a single empty supervisor (empty closed-loop behavior).
    /// </value>
    public int FinalModules { get; }

    /// <summary>
    /// Gets the number of merge operations performed during conflict-driven merging.
    /// </summary>
    /// <value>
    /// The non-negative number of times a minimal conflicting subset of modules was replaced by a
    /// single merged module and resynthesized (at most <c>InitialModules - 1</c>).
    /// </value>
    public int Merges { get; }

    /// <summary>
    /// Gets the total number of nonconflict checks performed during synthesis.
    /// </summary>
    /// <value>
    /// For explicit synthesis, the number of calls to
    /// <see cref="DeterministicFiniteAutomaton.IsConflictingCompositional(IEnumerable{DeterministicFiniteAutomaton}, out int)"/>;
    /// for symbolic synthesis, the number of calls to
    /// <see cref="SymbolicSupervisor.IsConflicting(IReadOnlyList{SymbolicSupervisor}, out BigInteger)"/>
    /// (counting both global nonconflict checks and deletion checks used to minimize conflicting
    /// subsets). Equal to <c>0</c> if only one module exists or an early empty result ends the run
    /// before conflict checking.
    /// </value>
    public int ConflictChecks { get; }

    /// <summary>
    /// Gets the state count of the largest returned supervisor.
    /// </summary>
    /// <value>
    /// The maximum <see cref="DeterministicFiniteAutomaton.Size"/> across all returned supervisors
    /// for explicit synthesis, or the maximum <see cref="SymbolicSupervisor.ReachableStateCount"/>
    /// (saturated at <see cref="long.MaxValue"/>) for symbolic synthesis; <c>0</c> when the result
    /// is an empty supervisor.
    /// </value>
    public long LargestSupervisorStates { get; }

    /// <summary>
    /// Gets the sum of the state counts of all returned supervisors.
    /// </summary>
    /// <value>
    /// The sum of <see cref="DeterministicFiniteAutomaton.Size"/> across all returned supervisors
    /// for explicit synthesis, or the sum of <see cref="SymbolicSupervisor.ReachableStateCount"/>
    /// (saturated at <see cref="long.MaxValue"/>) for symbolic synthesis; <c>0</c> when the result
    /// is an empty supervisor.
    /// </value>
    public long TotalSupervisorStates { get; }

    /// <summary>
    /// Gets the largest intermediate or reachable state count reported by any conflict check
    /// during the run.
    /// </summary>
    /// <value>
    /// For explicit synthesis, the maximum <c>largestIntermediateStates</c> output across all calls
    /// to
    /// <see cref="DeterministicFiniteAutomaton.IsConflictingCompositional(IEnumerable{DeterministicFiniteAutomaton}, out int)"/>;
    /// for symbolic synthesis, the maximum reachable state count across all symbolic conflict
    /// checks (saturated at <see cref="int.MaxValue"/>); <c>0</c> if no conflict check was
    /// performed.
    /// </value>
    public int LargestConflictCheckStates { get; }
}

/// <summary>
/// Partial implementation of <see cref="DeterministicFiniteAutomaton"/> providing explicit and
/// symbolic local modular supervisor synthesis with conflict-driven merging.
/// </summary>
public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// A synthesis module: a closed set of plant indices, the specifications assigned to it and its
    /// local supervisor.
    /// </summary>
    private sealed class CompositionalSynthesisModule<TSupervisor>
    {
        public readonly int[] Plants;
        public readonly List<DFA> Specifications;
        public TSupervisor Supervisor;

        public CompositionalSynthesisModule(int[] plants, List<DFA> specifications)
        {
            Plants = plants;
            Specifications = specifications;
        }
    }

    /// <summary>
    /// Synthesizes a set of nonconflicting modular supervisors whose synchronous composition is
    /// language-equivalent to the maximally permissive controllable and nonblocking supervisor
    /// computed by
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    /// using local modular synthesis with conflict-driven merging.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose synchronous composition forms the plant
    /// <c>G</c>. Must not be <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// The specification automata (may be empty). Must not be <c>null</c> or contain <c>null</c>
    /// elements, and every specification must share at least one event with at least one plant.
    /// </param>
    /// <returns>
    /// A materialized <see cref="List{T}"/> of final modular supervisors in deterministic order
    /// whose synchronous composition has the exact same generated and marked languages as
    /// <c>MonolithicSupervisor(plants, specifications)</c>. If the supremal controllable
    /// nonblocking sublanguage is empty, returns a single-element list containing an empty
    /// supervisor.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or
    /// contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> contains no elements, or when a compositional conflict
    /// check exceeds the maximum supported 32-bit state or edge capacity.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when a specification in <paramref name="specifications"/> shares no event with any
    /// plant in <paramref name="plants"/>.
    /// </exception>
    /// <remarks>
    /// Delegates to
    /// <see cref="CompositionalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, out CompositionalSynthesisStatistics)"/>
    /// and discards the run statistics (de Queiroz and Cury, 2000; Wonham and Ramadge, 1988;
    /// Flordal and Malik, 2009).
    /// </remarks>
    public static IEnumerable<DFA> CompositionalModularSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications) =>
        CompositionalModularSupervisor(plants, specifications, out _);

    /// <summary>
    /// Synthesizes a set of nonconflicting modular supervisors whose synchronous composition is
    /// language-equivalent to the maximally permissive controllable and nonblocking supervisor
    /// computed by
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    /// using local modular synthesis with conflict-driven merging, and reports run statistics.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose synchronous composition forms the plant
    /// <c>G</c>. Must not be <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// The specification automata (may be empty). Must not be <c>null</c> or contain <c>null</c>
    /// elements, and every specification must share at least one event with at least one plant.
    /// </param>
    /// <param name="statistics">
    /// When this method returns, contains a <see cref="CompositionalSynthesisStatistics"/> instance
    /// summarizing the module counts, merges, conflict checks, and supervisor sizes of the run.
    /// </param>
    /// <returns>
    /// A materialized <see cref="List{T}"/> of final modular supervisors in deterministic order
    /// whose synchronous composition has the exact same generated and marked languages as
    /// <c>MonolithicSupervisor(plants, specifications)</c>. If the supremal controllable
    /// nonblocking sublanguage is empty, returns a single-element list containing an empty
    /// supervisor.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or
    /// contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> contains no elements, or when a compositional conflict
    /// check exceeds the maximum supported 32-bit state or edge capacity.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when a specification in <paramref name="specifications"/> shares no event with any
    /// plant in <paramref name="plants"/>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Algorithm:</b> Every module owns a seed set of plants and events; its <em>local plant</em>
    /// is computed by an uncontrollable-event closure: start with the seed plants and every plant
    /// whose alphabet intersects the seed events, then repeatedly add every remaining plant whose
    /// alphabet contains an <em>uncontrollable</em> event belonging to the union of the alphabets
    /// collected so far. Closing only over uncontrollable events avoids needlessly merging plants
    /// coupled exclusively through controllable events, unlike
    /// <see cref="LocalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton})"/>.
    /// <list type="number">
    ///   <item><description>
    ///     Creates one module per specification; then, for each remaining plant not yet covered by
    ///     any module, creates a module seeded with that plant (and closed under uncontrollable
    ///     events) using that plant itself as its specification (<c>K = L_m(local plant)</c>).
    ///   </description></item>
    ///   <item><description>
    ///     Synthesizes each module locally via
    ///     <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    ///     (with <c>nonBlocking: true</c>). If any local supervisor is empty, the global supremal
    ///     sublanguage is empty and a single-element list containing that empty supervisor is
    ///     returned immediately.
    ///   </description></item>
    ///   <item><description>
    ///     While more than one module remains and the current local supervisors are conflicting
    ///     according to
    ///     <see cref="IsConflictingCompositional(IEnumerable{DeterministicFiniteAutomaton}, out int)"/>,
    ///     computes a minimal conflicting subset by greedy deletion: modules are tried for removal
    ///     in descending supervisor <see cref="Size"/> (breaking ties by ascending module index),
    ///     stopping deletion once only two candidates remain (since each trim local supervisor is
    ///     individually nonblocking). The resulting conflicting subset is merged into a single
    ///     module (union of plants re-closed under uncontrollable events; deduplicated union of
    ///     specifications by reference equality), resynthesized with
    ///     <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    ///     and placed at the lowest index of the merged subset (exiting early if empty).
    ///   </description></item>
    /// </list>
    /// Termination is guaranteed because every merge strictly decreases the number of modules; in
    /// the worst case all modules merge into the monolithic synthesis problem.
    /// </para>
    /// <para>
    /// <b>Correctness sketch:</b> Let <c>G = || plants</c>, <c>K = L_m(|| specs) intersect L_m(G)</c>,
    /// and <c>L = supC(G, K)</c>. For each module <c>m</c> with local plant <c>G_m</c> and natural
    /// projection <c>P_m</c> onto its alphabet <c>Sigma_m</c>:
    /// (a) each <c>S_m</c> is controllable with respect to <c>G_m</c>, and the synchronous
    /// composition of locally controllable languages is controllable with respect to <c>G</c>
    /// because every shared uncontrollable event is enabled by every local plant containing it;
    /// (b) maximality: <c>P_m(prefix(L))</c> is controllable with respect to <c>G_m</c> because
    /// every plant sharing an uncontrollable event of <c>Sigma_m</c> belongs to <c>G_m</c>, so
    /// <c>P_m(L)</c> is contained in <c>L_m(S_m)</c> and hence <c>L</c> is contained in
    /// <c>|| S_m</c>;
    /// (c) every plant belongs to some module and every specification to its module, so
    /// <c>|| S_m</c> is contained in <c>K</c>;
    /// (d) once the <c>S_m</c> are nonconflicting, <c>|| S_m</c> is nonblocking, controllable,
    /// contained in <c>K</c>, and contains <c>L</c>, hence equals <c>L</c>. Merging preserves
    /// (a)-(c) because the merged supervisor is the supremal solution of the merged local problem.
    /// </para>
    /// <para>
    /// <b>Side effects and conventions:</b> Empty <paramref name="specifications"/> is permitted
    /// and synthesizes a nonblocking supervisor for <c>K = L_m(G)</c>. The languages of input
    /// automata are never altered, though any plant or specification carrying an active internal
    /// valid-state filter may be flattened in place by
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    /// during local composition. Local synthesis honors <see cref="Multicore"/>, whereas
    /// compositional conflict checking runs single-threaded. Unlike abstraction-based compositional
    /// synthesis (such as Mohajerani, Malik and Fabian, 2014), local synthesis problems are never
    /// abstracted: abstraction is used only inside conflict checking, and local modules grow only
    /// when a conflict forces a merge.
    /// </para>
    /// <para>
    /// <b>Complexity:</b> Computing the uncontrollable plant closure for a module takes
    /// O(p^2 * |Sigma|) time, where <c>p</c> is the number of plants and <c>|Sigma|</c> is the
    /// union alphabet size. Each local synthesis has the worst-case time and space complexity of
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    /// on that module's components (exponential only in the module's component count). At most
    /// <c>m_0 - 1</c> merges and O(m_0^2) calls to
    /// <see cref="IsConflictingCompositional(IEnumerable{DeterministicFiniteAutomaton}, out int)"/>
    /// occur, where <c>m_0</c> is <see cref="CompositionalSynthesisStatistics.InitialModules"/>.
    /// In the worst case (e.g., cyclic deadlocks forcing all modules to merge), cost equals
    /// monolithic synthesis plus the conflict checks; on loosely coupled nonconflicting systems,
    /// no merges occur and no global explicit product is ever constructed.
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>M. H. de Queiroz and J. E. R. Cury, "Modular Supervisory Control of Large Scale Discrete Event Systems", in Discrete Event Systems: Analysis and Control (WODES 2000), Kluwer, 103-110, 2000. doi:10.1007/978-1-4615-4493-7_10</description></item>
    ///   <item><description>W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems", Mathematics of Control, Signals, and Systems 1(1), 13-30, 1988. doi:10.1007/BF02551233</description></item>
    ///   <item><description>H. Flordal and R. Malik, "Compositional Verification in Supervisory Control", SIAM Journal on Control and Optimization 48(3), 1914-1938, 2009. doi:10.1137/070695526</description></item>
    ///   <item><description>S. Mohajerani, R. Malik and M. Fabian, "A Framework for Compositional Synthesis of Modular Nonblocking Supervisors", IEEE Transactions on Automatic Control 59(1), 150-162, 2014. doi:10.1109/TAC.2013.2283109</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    public static IEnumerable<DFA> CompositionalModularSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        out CompositionalSynthesisStatistics statistics)
    {
        var (plantArray, specificationArray, plantAlphabets) = ValidateCompositionalSynthesisInputs(plants, specifications);
        var initialModules = BuildCompositionalInitialModules<DFA>(plantArray, specificationArray, plantAlphabets);

        return RunCompositionalModularSynthesis<DFA>(
            plantArray,
            plantAlphabets,
            initialModules,
            CompositionalSynthesisSolve,
            CompositionalSynthesisIsEmpty,
            subset =>
            {
                var result = IsConflictingCompositional(subset, out var largest);
                return (result, largest);
            },
            supervisor => new BigInteger(supervisor.Size),
            supervisors => (supervisors.Max(s => s.Size), supervisors.Sum(s => s.Size)),
            releaseSupervisor: null,
            onAfterRelease: null,
            out statistics);
    }

    /// <summary>
    /// Synthesizes a set of modular symbolic supervisors whose synchronous composition has the
    /// exact same closed-loop generated and marked languages as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>,
    /// using local modular synthesis with symbolic conflict-driven merging.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose synchronous composition forms the plant
    /// <c>G</c>. Must not be <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// The specification automata (may be empty). Must not be <c>null</c> or contain <c>null</c>
    /// elements, and every specification must share at least one event with at least one plant.
    /// </param>
    /// <param name="options">
    /// Optional symbolic synthesis configuration applied to every module synthesis and symbolic
    /// conflict check. When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// Any <see cref="SymbolicSynthesisOptions.StateExclusions"/> are enforced with the same
    /// semantics as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>
    /// without mutating <paramref name="options"/>.
    /// </param>
    /// <returns>
    /// A materialized <see cref="IReadOnlyList{T}"/> of final modular
    /// <see cref="SymbolicSupervisor"/> instances in deterministic order. If the supremal
    /// controllable sublanguage is empty, the list contains a single empty
    /// <see cref="SymbolicSupervisor"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or
    /// contains a <c>null</c> element, or when <see cref="SymbolicSynthesisOptions.StateExclusions"/>
    /// contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> contains no elements.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when a specification shares no event with any plant, or when a state exclusion
    /// references an automaton not present (by reference) in <paramref name="plants"/> or
    /// <paramref name="specifications"/>, or a state not belonging to that automaton.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when an option value in <paramref name="options"/> (such as an enum setting or a
    /// <see cref="BddManager"/> capacity/cache parameter) is out of range.
    /// </exception>
    /// <remarks>
    /// Delegates to
    /// <see cref="CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions, out CompositionalSynthesisStatistics)"/>
    /// and discards the run statistics (de Queiroz and Cury, 2000; Wonham and Ramadge, 1988;
    /// Thuijsman, Hendriks and Reniers, 2024).
    /// </remarks>
    public static IReadOnlyList<SymbolicSupervisor> CompositionalModularSymbolicSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions options = null) =>
        CompositionalModularSymbolicSupervisor(plants, specifications, options, out _);

    /// <summary>
    /// Synthesizes a set of modular symbolic supervisors whose synchronous composition has the
    /// exact same closed-loop generated and marked languages as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>,
    /// using local modular synthesis with symbolic conflict-driven merging, and reports run
    /// statistics.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose synchronous composition forms the plant
    /// <c>G</c>. Must not be <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// The specification automata (may be empty). Must not be <c>null</c> or contain <c>null</c>
    /// elements, and every specification must share at least one event with at least one plant.
    /// </param>
    /// <param name="options">
    /// Optional symbolic synthesis configuration applied to every module synthesis and symbolic
    /// conflict check. When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// Any <see cref="SymbolicSynthesisOptions.StateExclusions"/> are converted into equivalent
    /// specification automata without mutating <paramref name="options"/>.
    /// </param>
    /// <param name="statistics">
    /// When this method returns, contains a <see cref="CompositionalSynthesisStatistics"/> instance
    /// summarizing the module counts, merges, conflict checks, and saturated state counts of the
    /// run.
    /// </param>
    /// <returns>
    /// A materialized <see cref="IReadOnlyList{T}"/> of final modular
    /// <see cref="SymbolicSupervisor"/> instances in deterministic order. If the supremal
    /// controllable sublanguage is empty, the list contains a single empty
    /// <see cref="SymbolicSupervisor"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or
    /// contains a <c>null</c> element, or when <see cref="SymbolicSynthesisOptions.StateExclusions"/>
    /// contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> contains no elements.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when a specification shares no event with any plant, or when a state exclusion
    /// references an automaton not present (by reference) in <paramref name="plants"/> or
    /// <paramref name="specifications"/>, or a state not belonging to that automaton.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when an option value in <paramref name="options"/> (such as an enum setting or a
    /// <see cref="BddManager"/> capacity/cache parameter) is out of range.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Algorithm:</b> Follows the same module construction, uncontrollable-event plant closure,
    /// and greedy deletion-based conflict-driven merging algorithm as
    /// <see cref="CompositionalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, out CompositionalSynthesisStatistics)"/>,
    /// except that every local and merged module is synthesized symbolically via ROBDD fixed-point
    /// synthesis (as in
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>),
    /// deletion candidates are ordered by descending
    /// <see cref="SymbolicSupervisor.ReachableStateCount"/> (breaking ties by ascending module
    /// index), and every nonconflict check is performed symbolically via
    /// <see cref="SymbolicSupervisor.IsConflicting(IReadOnlyList{SymbolicSupervisor}, out BigInteger)"/>
    /// without ever building an explicit automaton for any module. Note that symbolic conflict
    /// checks always verify nonblocking whenever multiple modules exist, so exact equivalence with
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>
    /// assumes <see cref="SymbolicSynthesisOptions.NonBlocking"/> is <c>true</c> (the default).
    /// </para>
    /// <para>
    /// <b>State exclusions:</b> <see cref="SymbolicSynthesisOptions.StateExclusions"/> are
    /// validated by reference against <paramref name="plants"/> and
    /// <paramref name="specifications"/>. Contradictory exclusions (assigning two different states
    /// to the same automaton) are ignored as impossible. If any realizable exclusion forbids the
    /// initial state combination, a single empty <see cref="SymbolicSupervisor"/> is returned
    /// immediately (with <c>InitialModules = FinalModules = 1</c> and zero merges, checks, and
    /// states). Otherwise, each realizable exclusion whose involved automata have a non-empty union
    /// alphabet is converted via breadth-first search into an all-marked explicit specification
    /// automaton representing the reachable synchronous product of those distinct automata with
    /// transitions into the forbidden tuple omitted, appended to the specifications, and
    /// synthesized modularly with a cloned <see cref="SymbolicSynthesisOptions"/> whose exclusion
    /// list is empty.
    /// </para>
    /// <para>
    /// <b>Shared BDD manager and thread safety:</b> Neither the input automata nor
    /// <paramref name="options"/> are mutated. When
    /// <see cref="SymbolicSynthesisOptions.ShareBddManagerAcrossModules"/> is <c>true</c> (default),
    /// a single <see cref="BddManager"/> and global variable ordering are allocated across all
    /// plants and effective specifications, allowing zero-copy symbolic conflict checks; superseded
    /// module supervisors have their BDD root references released and garbage collection is invoked
    /// after merges or early exits. In this mode, all returned <see cref="SymbolicSupervisor"/>
    /// instances share that underlying <see cref="BddManager"/>, which is not thread-safe for
    /// concurrent queries across returned supervisors. When <c>false</c>, each module synthesis,
    /// merge, and conflict check creates its own independent <see cref="BddManager"/>.
    /// </para>
    /// <para>
    /// <b>Statistics and complexity:</b> In <paramref name="statistics"/>,
    /// <see cref="CompositionalSynthesisStatistics.LargestSupervisorStates"/> and
    /// <see cref="CompositionalSynthesisStatistics.TotalSupervisorStates"/> are computed from
    /// <see cref="SymbolicSupervisor.ReachableStateCount"/> (saturating at
    /// <see cref="long.MaxValue"/>), and
    /// <see cref="CompositionalSynthesisStatistics.LargestConflictCheckStates"/> is the maximum
    /// reachable state count across all symbolic conflict checks (saturating at
    /// <see cref="int.MaxValue"/>). At most <c>m_0 - 1</c> merges and O(m_0^2) symbolic conflict
    /// checks are executed, where <c>m_0</c> is
    /// <see cref="CompositionalSynthesisStatistics.InitialModules"/>. Converting each realizable
    /// state exclusion into an explicit specification automaton takes time and space proportional
    /// to the reachable synchronous product of the automata named in that exclusion; each symbolic
    /// module synthesis and symbolic conflict check depends on ROBDD sizes (exponential in the
    /// number of state-encoding bits in the worst case, though typically compact on structured
    /// modular systems).
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>M. H. de Queiroz and J. E. R. Cury, "Modular Supervisory Control of Large Scale Discrete Event Systems", in Discrete Event Systems: Analysis and Control (WODES 2000), Kluwer, 103-110, 2000. doi:10.1007/978-1-4615-4493-7_10</description></item>
    ///   <item><description>W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems", Mathematics of Control, Signals, and Systems 1(1), 13-30, 1988. doi:10.1007/BF02551233</description></item>
    ///   <item><description>S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4</description></item>
    ///   <item><description>R. E. Bryant, "Graph-Based Algorithms for Boolean Function Manipulation", IEEE Transactions on Computers C-35(8), 677-691, 1986. doi:10.1109/TC.1986.1676819</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    public static IReadOnlyList<SymbolicSupervisor> CompositionalModularSymbolicSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions options,
        out CompositionalSynthesisStatistics statistics)
    {
        var (plantArray, specificationArray, plantAlphabets) = ValidateCompositionalSynthesisInputs(plants, specifications);

        var effectiveOptions = options ?? new SymbolicSynthesisOptions();
        var effectiveSpecifications = specificationArray;
        if (effectiveOptions.StateExclusions != null && effectiveOptions.StateExclusions.Count > 0)
        {
            var (forbidsInitial, exclusionSpecifications) = ResolveCompositionalStateExclusions(
                plantArray,
                specificationArray,
                effectiveOptions);

            if (forbidsInitial)
            {
                var emptySupervisor = SymbolicMonolithicSupervisor(plantArray, specificationArray, effectiveOptions);
                statistics = new CompositionalSynthesisStatistics(
                    initialModules: 1,
                    finalModules: 1,
                    merges: 0,
                    conflictChecks: 0,
                    largestSupervisorStates: 0,
                    totalSupervisorStates: 0,
                    largestConflictCheckStates: 0);
                return new List<SymbolicSupervisor> { emptySupervisor };
            }

            if (exclusionSpecifications.Count > 0)
            {
                effectiveSpecifications = new DFA[specificationArray.Length + exclusionSpecifications.Count];
                Array.Copy(specificationArray, 0, effectiveSpecifications, 0, specificationArray.Length);
                for (var i = 0; i < exclusionSpecifications.Count; i++)
                    effectiveSpecifications[specificationArray.Length + i] = exclusionSpecifications[i];
            }

            effectiveOptions = CloneSymbolicSynthesisOptionsWithoutExclusions(effectiveOptions);
        }

        var initialModules = BuildCompositionalInitialModules<SymbolicSupervisor>(plantArray, effectiveSpecifications, plantAlphabets);
        SymbolicSharedContext sharedContext = null;
        if (effectiveOptions.ShareBddManagerAcrossModules)
        {
            sharedContext = new SymbolicSharedContext(
                plantArray,
                initialModules.SelectMany(m => m.Specifications),
                effectiveOptions);
        }

        return RunCompositionalModularSynthesis<SymbolicSupervisor>(
            plantArray,
            plantAlphabets,
            initialModules,
            (allPlants, module) => CompositionalSynthesisSolveSymbolic(allPlants, module, effectiveOptions, sharedContext),
            supervisor => supervisor.IsEmpty,
            subset =>
            {
                var result = SymbolicSupervisor.IsConflicting(subset, effectiveOptions, out var reachable);
                return (result, SaturateToInt32(reachable));
            },
            supervisor => supervisor.ReachableStateCount,
            ComputeSymbolicSizeStatistics,
            releaseSupervisor: sharedContext != null ? supervisor => supervisor.Release() : null,
            onAfterRelease: sharedContext != null ? () => sharedContext.Manager.CollectGarbage() : null,
            out statistics);
    }

    private static (DFA[] PlantArray, DFA[] SpecificationArray, HashSet<AbstractEvent>[] PlantAlphabets)
        ValidateCompositionalSynthesisInputs(IEnumerable<DFA> plants, IEnumerable<DFA> specifications)
    {
        if (plants == null)
            throw new ArgumentNullException(nameof(plants));
        if (specifications == null)
            throw new ArgumentNullException(nameof(specifications));

        var plantArray = plants.ToArray();
        var specificationArray = specifications.ToArray();

        if (plantArray.Any(p => p == null))
            throw new ArgumentNullException(nameof(plants), "Plant collection cannot contain null elements.");
        if (specificationArray.Any(s => s == null))
            throw new ArgumentNullException(nameof(specifications), "Specification collection cannot contain null elements.");
        if (plantArray.Length == 0)
            throw new InvalidOperationException("Sequence contains no elements.");

        var plantAlphabets = plantArray.Select(p => new HashSet<AbstractEvent>(p._eventsUnion)).ToArray();
        var allPlantEvents = new HashSet<AbstractEvent>();
        foreach (var alphabet in plantAlphabets)
            allPlantEvents.UnionWith(alphabet);

        foreach (var specification in specificationArray)
        {
            if (!specification._eventsUnion.Any(allPlantEvents.Contains))
                throw new ArgumentException(
                    $"Specification '{specification.Name}' shares no event with any plant.",
                    nameof(specifications));
        }

        return (plantArray, specificationArray, plantAlphabets);
    }

    private static List<CompositionalSynthesisModule<TSupervisor>> BuildCompositionalInitialModules<TSupervisor>(
        DFA[] plantArray,
        DFA[] specificationArray,
        HashSet<AbstractEvent>[] plantAlphabets)
    {
        var modules = new List<CompositionalSynthesisModule<TSupervisor>>();
        var covered = new bool[plantArray.Length];

        foreach (var specification in specificationArray)
        {
            var localPlants = CompositionalSynthesisPlantClosure(plantAlphabets, Array.Empty<int>(), specification._eventsUnion);
            foreach (var i in localPlants) covered[i] = true;
            modules.Add(new CompositionalSynthesisModule<TSupervisor>(localPlants, new List<DFA> { specification }));
        }

        for (var p = 0; p < plantArray.Length; p++)
        {
            if (covered[p]) continue;
            // Seed with p itself: a plant with an empty alphabet must still be in its own module.
            var localPlants = CompositionalSynthesisPlantClosure(plantAlphabets, new[] { p }, plantArray[p]._eventsUnion);
            foreach (var i in localPlants) covered[i] = true;
            modules.Add(new CompositionalSynthesisModule<TSupervisor>(localPlants, new List<DFA> { plantArray[p] }));
        }

        return modules;
    }

    private static List<TSupervisor> RunCompositionalModularSynthesis<TSupervisor>(
        DFA[] plantArray,
        HashSet<AbstractEvent>[] plantAlphabets,
        List<CompositionalSynthesisModule<TSupervisor>> modules,
        Func<DFA[], CompositionalSynthesisModule<TSupervisor>, TSupervisor> solve,
        Func<TSupervisor, bool> isEmpty,
        Func<TSupervisor[], (bool Conflicting, int LargestStates)> checkConflict,
        Func<TSupervisor, BigInteger> getOrderSize,
        Func<List<TSupervisor>, (long Largest, long Total)> computeSizeStatistics,
        Action<TSupervisor> releaseSupervisor,
        Action onAfterRelease,
        out CompositionalSynthesisStatistics statistics)
    {
        var initialModules = modules.Count;
        var merges = 0;
        var conflictChecks = 0;
        var largestConflictCheckStates = 0;

        bool IsConflictingCounted(IEnumerable<CompositionalSynthesisModule<TSupervisor>> subset)
        {
            conflictChecks++;
            var (result, largest) = checkConflict(subset.Select(m => m.Supervisor).ToArray());
            if (largest > largestConflictCheckStates) largestConflictCheckStates = largest;
            return result;
        }

        List<TSupervisor> EmptyResult(TSupervisor emptySupervisor, out CompositionalSynthesisStatistics stats)
        {
            var single = new List<TSupervisor> { emptySupervisor };
            var (largest, total) = computeSizeStatistics(single);
            stats = new CompositionalSynthesisStatistics(
                initialModules, 1, merges, conflictChecks,
                largest, total, largestConflictCheckStates);
            return single;
        }

        // Step 3: local syntheses.
        for (var m = 0; m < modules.Count; m++)
        {
            var module = modules[m];
            module.Supervisor = solve(plantArray, module);
            if (isEmpty(module.Supervisor))
            {
                if (releaseSupervisor != null)
                {
                    for (var prev = 0; prev < m; prev++)
                        releaseSupervisor(modules[prev].Supervisor);
                    onAfterRelease?.Invoke();
                }

                return EmptyResult(module.Supervisor, out statistics);
            }
        }

        // Step 4: conflict-driven merging.
        while (modules.Count > 1 && IsConflictingCounted(modules))
        {
            // Minimal conflicting subset by deletion.
            var candidate = Enumerable.Range(0, modules.Count).ToList();
            var order = candidate
                .OrderByDescending(i => getOrderSize(modules[i].Supervisor))
                .ThenBy(i => i)
                .ToList();

            foreach (var i in order)
            {
                // A single local supervisor is trim, hence nonconflicting: no need to check singletons.
                if (candidate.Count <= 2) break;

                var reduced = candidate.Where(j => j != i).ToList();
                if (IsConflictingCounted(reduced.Select(j => modules[j])))
                    candidate = reduced;
            }

            // Merge the conflicting subset into a single module.
            var mergedSpecifications = new List<DFA>();
            var seedPlants = new SortedSet<int>();
            foreach (var j in candidate)
            {
                seedPlants.UnionWith(modules[j].Plants);
                foreach (var specification in modules[j].Specifications)
                {
                    if (!mergedSpecifications.Any(s => ReferenceEquals(s, specification)))
                        mergedSpecifications.Add(specification);
                }
            }

            var specificationEvents = mergedSpecifications.SelectMany(s => s._eventsUnion);
            var merged = new CompositionalSynthesisModule<TSupervisor>(
                CompositionalSynthesisPlantClosure(plantAlphabets, seedPlants, specificationEvents),
                mergedSpecifications);

            var members = new HashSet<int>(candidate);
            if (releaseSupervisor != null)
            {
                foreach (var j in candidate)
                    releaseSupervisor(modules[j].Supervisor);
                onAfterRelease?.Invoke();
            }

            merged.Supervisor = solve(plantArray, merged);
            merges++;

            if (isEmpty(merged.Supervisor))
            {
                if (releaseSupervisor != null)
                {
                    for (var j = 0; j < modules.Count; j++)
                    {
                        if (!members.Contains(j))
                            releaseSupervisor(modules[j].Supervisor);
                    }

                    onAfterRelease?.Invoke();
                }

                return EmptyResult(merged.Supervisor, out statistics);
            }

            var position = candidate.Min();
            var next = new List<CompositionalSynthesisModule<TSupervisor>>(modules.Count - candidate.Count + 1);
            for (var j = 0; j < modules.Count; j++)
            {
                if (j == position) next.Add(merged);
                else if (!members.Contains(j)) next.Add(modules[j]);
            }

            modules = next;
        }

        var supervisors = modules.Select(m => m.Supervisor).ToList();
        var (largestSupervisorStates, totalSupervisorStates) = computeSizeStatistics(supervisors);
        statistics = new CompositionalSynthesisStatistics(
            initialModules,
            supervisors.Count,
            merges,
            conflictChecks,
            largestSupervisorStates,
            totalSupervisorStates,
            largestConflictCheckStates);

        return supervisors;
    }

    /// <summary>
    /// Computes the local plant of a module: the seed plants plus the plants whose alphabet intersects
    /// <paramref name="seedEvents"/>, closed under uncontrollable events of the collected alphabets.
    /// </summary>
    /// <returns>The sorted indices of the selected plants.</returns>
    private static int[] CompositionalSynthesisPlantClosure(
        HashSet<AbstractEvent>[] plantAlphabets,
        IEnumerable<int> seedPlants,
        IEnumerable<AbstractEvent> seedEvents)
    {
        var events = new HashSet<AbstractEvent>(seedEvents);
        var selected = new SortedSet<int>(seedPlants);

        for (var i = 0; i < plantAlphabets.Length; i++)
        {
            if (plantAlphabets[i].Overlaps(events))
                selected.Add(i);
        }

        foreach (var i in selected)
            events.UnionWith(plantAlphabets[i]);

        var changed = true;
        while (changed)
        {
            changed = false;
            for (var i = 0; i < plantAlphabets.Length; i++)
            {
                if (selected.Contains(i)) continue;

                var sharesUncontrollable = plantAlphabets[i].Any(e =>
                    e.Controllability != UltraDES.Controllability.Controllable && events.Contains(e));
                if (!sharesUncontrollable) continue;

                selected.Add(i);
                events.UnionWith(plantAlphabets[i]);
                changed = true;
            }
        }

        return selected.ToArray();
    }

    /// <summary>Solves the local synthesis problem of a module with <see cref="MonolithicSupervisor"/>.</summary>
    private static DFA CompositionalSynthesisSolve(DFA[] plants, CompositionalSynthesisModule<DFA> module) =>
        MonolithicSupervisor(module.Plants.Select(i => plants[i]).ToArray(), module.Specifications.ToArray());

    /// <summary>Solves the local synthesis problem of a module with <see cref="SymbolicMonolithicSupervisor"/> or the shared symbolic context.</summary>
    private static SymbolicSupervisor CompositionalSynthesisSolveSymbolic(
        DFA[] plants,
        CompositionalSynthesisModule<SymbolicSupervisor> module,
        SymbolicSynthesisOptions options,
        SymbolicSharedContext sharedContext)
    {
        var localPlants = module.Plants.Select(i => plants[i]).ToArray();
        var localSpecifications = module.Specifications.ToArray();
        return sharedContext == null
            ? SymbolicMonolithicSupervisor(localPlants, localSpecifications, options)
            : SymbolicSynthesisEngine.Synthesize(localPlants, localSpecifications, options, sharedContext);
    }

    /// <summary>Whether a synthesized explicit supervisor is empty.</summary>
    private static bool CompositionalSynthesisIsEmpty(DFA supervisor) =>
        supervisor.Size == 0 || supervisor.InitialState == null;

    private static (long Largest, long Total) ComputeSymbolicSizeStatistics(List<SymbolicSupervisor> supervisors)
    {
        var largest = BigInteger.Zero;
        var total = BigInteger.Zero;
        for (var i = 0; i < supervisors.Count; i++)
        {
            var count = supervisors[i].ReachableStateCount;
            if (count > largest) largest = count;
            total += count;
        }

        return (SaturateToInt64(largest), SaturateToInt64(total));
    }

    private static long SaturateToInt64(BigInteger value) =>
        value >= long.MaxValue ? long.MaxValue : (long)value;

    private static int SaturateToInt32(BigInteger value) =>
        value >= int.MaxValue ? int.MaxValue : (int)value;

    private sealed class ExclusionAutomatonData
    {
        public readonly Dictionary<AbstractState, int> StateToCode;
        public readonly AbstractEvent[] Alphabet;
        public readonly Dictionary<AbstractEvent, Dictionary<int, int>> Transitions;

        public ExclusionAutomatonData(
            Dictionary<AbstractState, int> stateToCode,
            AbstractEvent[] alphabet,
            Dictionary<AbstractEvent, Dictionary<int, int>> transitions)
        {
            StateToCode = stateToCode;
            Alphabet = alphabet;
            Transitions = transitions;
        }
    }

    private sealed class StateTupleEqualityComparer : IEqualityComparer<int[]>
    {
        public static readonly StateTupleEqualityComparer Instance = new StateTupleEqualityComparer();

        public bool Equals(int[] x, int[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < obj.Length; i++)
                    hash = hash * 31 + obj[i];
                return hash;
            }
        }
    }

    private static (bool ForbidsInitial, List<DFA> ExclusionSpecifications) ResolveCompositionalStateExclusions(
        DFA[] plantArray,
        DFA[] specificationArray,
        SymbolicSynthesisOptions options)
    {
        if (options.StateExclusionApplication != StateExclusionApplication.Efficient &&
            options.StateExclusionApplication != StateExclusionApplication.Naive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.StateExclusionApplication,
                "Unsupported state exclusion application mode.");
        }

        if (options.ReachabilityAlgorithm != SymbolicReachabilityAlgorithm.Legacy &&
            options.ReachabilityAlgorithm != SymbolicReachabilityAlgorithm.Chaining &&
            options.ReachabilityAlgorithm != SymbolicReachabilityAlgorithm.Saturation)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.ReachabilityAlgorithm,
                "Unsupported reachability algorithm.");
        }

        var allAutomata = new DFA[plantArray.Length + specificationArray.Length];
        Array.Copy(plantArray, 0, allAutomata, 0, plantArray.Length);
        Array.Copy(specificationArray, 0, allAutomata, plantArray.Length, specificationArray.Length);

        var extracted = new ExclusionAutomatonData[allAutomata.Length];

        ExclusionAutomatonData GetData(int autIndex) =>
            extracted[autIndex] ??= ExtractExclusionAutomatonData(allAutomata[autIndex]);

        var resolvedExclusions = new List<(int[] AutomatonIndices, int[] ForbiddenCodes)>();
        var forbidsInitial = false;
        var exclusions = options.StateExclusions;

        for (var i = 0; i < exclusions.Count; i++)
        {
            var exclusion = exclusions[i];
            if (exclusion == null)
                throw new ArgumentNullException(nameof(options), "StateExclusions cannot contain null elements.");

            var combo = exclusion.ForbiddenCombination;
            var autIndices = new List<int>(combo.Count);
            var forbiddenCodes = new List<int>(combo.Count);
            var seenAutomata = new Dictionary<int, int>(combo.Count);
            var impossible = false;

            for (var j = 0; j < combo.Count; j++)
            {
                var (aut, state) = combo[j];
                var autIndex = FindAutomatonByReference(allAutomata, aut);
                if (autIndex < 0)
                    throw new ArgumentException(
                        $"Automaton '{aut.Name}' in state exclusion is not among the synthesis plants or specifications.",
                        nameof(options));

                var data = GetData(autIndex);
                if (!data.StateToCode.TryGetValue(state, out var stateCode))
                    throw new ArgumentException(
                        $"State '{state}' in state exclusion does not belong to automaton '{aut.Name}'.",
                        nameof(options));

                if (seenAutomata.TryGetValue(autIndex, out var existingCode))
                {
                    if (existingCode != stateCode)
                        impossible = true;
                }
                else
                {
                    seenAutomata[autIndex] = stateCode;
                    autIndices.Add(autIndex);
                    forbiddenCodes.Add(stateCode);
                }
            }

            if (impossible)
                continue;

            var allInitial = true;
            for (var j = 0; j < forbiddenCodes.Count; j++)
            {
                if (forbiddenCodes[j] != 0)
                {
                    allInitial = false;
                    break;
                }
            }

            if (allInitial)
            {
                forbidsInitial = true;
                continue;
            }

            resolvedExclusions.Add((autIndices.ToArray(), forbiddenCodes.ToArray()));
        }

        if (forbidsInitial)
            return (true, new List<DFA>());

        var exclusionSpecifications = new List<DFA>(resolvedExclusions.Count);
        for (var k = 0; k < resolvedExclusions.Count; k++)
        {
            var (autIndices, forbiddenCodes) = resolvedExclusions[k];
            var components = new ExclusionAutomatonData[autIndices.Length];
            for (var r = 0; r < autIndices.Length; r++)
                components[r] = extracted[autIndices[r]];

            var spec = BuildExclusionSpecification(components, forbiddenCodes, exclusionSpecifications.Count);
            if (spec != null)
                exclusionSpecifications.Add(spec);
        }

        return (false, exclusionSpecifications);
    }

    private static int FindAutomatonByReference(DFA[] automata, DFA target)
    {
        for (var i = 0; i < automata.Length; i++)
            if (ReferenceEquals(automata[i], target)) return i;
        return -1;
    }

    private static ExclusionAutomatonData ExtractExclusionAutomatonData(DFA automaton)
    {
        var stateToCode = new Dictionary<AbstractState, int>();
        var init = automaton.InitialState;
        if (init != null)
        {
            stateToCode[init] = 0;
            var nextCode = 1;
            foreach (var s in automaton.States)
            {
                if (!stateToCode.ContainsKey(s))
                    stateToCode[s] = nextCode++;
            }
        }

        var alphabetSet = new HashSet<AbstractEvent>();
        var alphabetList = new List<AbstractEvent>();
        foreach (var ev in automaton.Events)
        {
            if (alphabetSet.Add(ev))
                alphabetList.Add(ev);
        }

        var transitions = new Dictionary<AbstractEvent, Dictionary<int, int>>();
        foreach (var t in automaton.Transitions)
        {
            if (alphabetSet.Add(t.Trigger))
                alphabetList.Add(t.Trigger);

            if (stateToCode.TryGetValue(t.Origin, out var origCode) &&
                stateToCode.TryGetValue(t.Destination, out var destCode))
            {
                if (!transitions.TryGetValue(t.Trigger, out var evTrans))
                {
                    evTrans = new Dictionary<int, int>();
                    transitions[t.Trigger] = evTrans;
                }

                evTrans[origCode] = destCode;
            }
        }

        return new ExclusionAutomatonData(stateToCode, alphabetList.ToArray(), transitions);
    }

    private static DFA BuildExclusionSpecification(
        ExclusionAutomatonData[] components,
        int[] forbiddenCodes,
        int exclusionIndex)
    {
        var componentCount = components.Length;
        var eventList = new List<AbstractEvent>();
        var eventToIndex = new Dictionary<AbstractEvent, int>();
        var eventComponentLists = new List<List<int>>();

        for (var r = 0; r < componentCount; r++)
        {
            var alpha = components[r].Alphabet;
            for (var i = 0; i < alpha.Length; i++)
            {
                var ev = alpha[i];
                if (!eventToIndex.TryGetValue(ev, out var evIdx))
                {
                    evIdx = eventList.Count;
                    eventList.Add(ev);
                    eventToIndex[ev] = evIdx;
                    eventComponentLists.Add(new List<int>());
                }

                eventComponentLists[evIdx].Add(r);
            }
        }

        var eventCount = eventList.Count;
        if (eventCount == 0)
            return null;

        var eventComponents = new int[eventCount][];
        var eventTransitions = new Dictionary<int, int>[eventCount][];
        var eventAlwaysDisabled = new bool[eventCount];

        for (var e = 0; e < eventCount; e++)
        {
            var involved = eventComponentLists[e].ToArray();
            eventComponents[e] = involved;
            var transArr = new Dictionary<int, int>[involved.Length];
            for (var i = 0; i < involved.Length; i++)
            {
                if (!components[involved[i]].Transitions.TryGetValue(eventList[e], out var trans) || trans.Count == 0)
                {
                    eventAlwaysDisabled[e] = true;
                    break;
                }

                transArr[i] = trans;
            }

            eventTransitions[e] = transArr;
        }

        var initCodes = new int[componentCount];
        var initState = new State("s0", Marking.Marked);

        var visited = new Dictionary<int[], State>(StateTupleEqualityComparer.Instance)
        {
            [initCodes] = initState
        };

        var queue = new Queue<(int[] Codes, State State)>();
        queue.Enqueue((initCodes, initState));

        var transitions = new List<Transition>();
        var nextStateId = 1;

        while (queue.Count > 0)
        {
            var (currentCodes, currentState) = queue.Dequeue();

            for (var e = 0; e < eventCount; e++)
            {
                if (eventAlwaysDisabled[e]) continue;

                var involved = eventComponents[e];
                var transArr = eventTransitions[e];

                var enabled = true;
                for (var i = 0; i < involved.Length; i++)
                {
                    if (!transArr[i].ContainsKey(currentCodes[involved[i]]))
                    {
                        enabled = false;
                        break;
                    }
                }

                if (!enabled) continue;

                var nextCodes = (int[])currentCodes.Clone();
                for (var i = 0; i < involved.Length; i++)
                {
                    var r = involved[i];
                    nextCodes[r] = transArr[i][currentCodes[r]];
                }

                if (StateCodesEqual(nextCodes, forbiddenCodes))
                    continue;

                if (!visited.TryGetValue(nextCodes, out var nextState))
                {
                    nextState = new State($"s{nextStateId++}", Marking.Marked);
                    visited[nextCodes] = nextState;
                    queue.Enqueue((nextCodes, nextState));
                }

                transitions.Add(new Transition(currentState, eventList[e], nextState));
            }
        }

        return new DFA(transitions, initState, $"Exclusion{exclusionIndex}", eventList);
    }

    private static bool StateCodesEqual(int[] left, int[] right)
    {
        for (var i = 0; i < left.Length; i++)
            if (left[i] != right[i]) return false;
        return true;
    }

    private static SymbolicSynthesisOptions CloneSymbolicSynthesisOptionsWithoutExclusions(
        SymbolicSynthesisOptions source) =>
        new SymbolicSynthesisOptions
        {
            VariableOrder = source.VariableOrder,
            EdgeOrder = source.EdgeOrder,
            ReachabilityAlgorithm = source.ReachabilityAlgorithm,
            NonBlocking = source.NonBlocking,
            RandomSeed = source.RandomSeed,
            StateExclusions = new List<SymbolicStateExclusion>(),
            StateExclusionApplication = source.StateExclusionApplication,
            ExactPeakTracking = source.ExactPeakTracking,
            InitialNodeCapacity = source.InitialNodeCapacity,
            CacheSize = source.CacheSize,
            MaxCacheSize = source.MaxCacheSize,
            ShareBddManagerAcrossModules = source.ShareBddManagerAcrossModules
        };
}
