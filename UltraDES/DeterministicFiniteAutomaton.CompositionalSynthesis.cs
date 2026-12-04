using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltraDES.Symbolic;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Statistics collected by
/// <see cref="DeterministicFiniteAutomaton.CompositionalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, out CompositionalSynthesisStatistics)"/>
/// (local modular synthesis with conflict-driven merging).
/// </summary>
/// <remarks>
/// Instances are immutable and are only created by the library.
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
    /// Gets the number of modules created before any merging: one per specification plus one per
    /// plant that was not covered by any specification module.
    /// </summary>
    public int InitialModules { get; }

    /// <summary>
    /// Gets the number of modules (and therefore of returned supervisors) at the end of the run.
    /// It is <c>1</c> when the result is a single empty supervisor (empty closed-loop behavior).
    /// </summary>
    public int FinalModules { get; }

    /// <summary>
    /// Gets the number of merge operations performed, i.e. how many times a minimal conflicting
    /// subset of modules was replaced by a single module and resynthesized.
    /// </summary>
    public int Merges { get; }

    /// <summary>
    /// Gets the number of calls made to
    /// <see cref="DeterministicFiniteAutomaton.IsConflictingCompositional(IEnumerable{DeterministicFiniteAutomaton}, out int)"/>
    /// (global nonconflict checks plus the checks used to minimize conflicting subsets).
    /// </summary>
    public int ConflictChecks { get; }

    /// <summary>
    /// Gets the number of states (<see cref="DeterministicFiniteAutomaton.Size"/>) of the largest
    /// returned supervisor.
    /// </summary>
    public long LargestSupervisorStates { get; }

    /// <summary>
    /// Gets the sum of the numbers of states (<see cref="DeterministicFiniteAutomaton.Size"/>) of all
    /// returned supervisors.
    /// </summary>
    public long TotalSupervisorStates { get; }

    /// <summary>
    /// Gets the largest intermediate state count reported by any conflict check (the maximum of the
    /// <c>largestIntermediateStates</c> output of every
    /// <see cref="DeterministicFiniteAutomaton.IsConflictingCompositional(IEnumerable{DeterministicFiniteAutomaton}, out int)"/>
    /// call); <c>0</c> if no check was needed.
    /// </summary>
    public int LargestConflictCheckStates { get; }
}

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
    /// Synthesizes a set of modular supervisors whose conjunction is exactly the maximally permissive
    /// controllable and nonblocking supervisor computed by
    /// <see cref="MonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, bool)"/>, using local modular
    /// synthesis with conflict-driven merging.
    /// </summary>
    /// <remarks>
    /// See
    /// <see cref="CompositionalModularSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, out CompositionalSynthesisStatistics)"/>
    /// for the algorithm, the correctness argument and complexity notes.
    /// </remarks>
    /// <param name="plants">The plant automata (their synchronous composition is the plant <c>G</c>).</param>
    /// <param name="specifications">The specification automata.</param>
    /// <returns>
    /// The final modular supervisors (a <see cref="List{T}"/> in deterministic order). Their synchronous
    /// composition has the same generated and marked languages as
    /// <c>MonolithicSupervisor(plants, specifications)</c>. If the supremal controllable sublanguage is
    /// empty, the list contains a single empty supervisor.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or contains a
    /// <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plants"/> contains no elements.</exception>
    /// <exception cref="ArgumentException">
    /// A specification shares no event with any plant.
    /// </exception>
    public static IEnumerable<DFA> CompositionalModularSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications) =>
        CompositionalModularSupervisor(plants, specifications, out _);

    /// <summary>
    /// Synthesizes a set of modular supervisors whose conjunction is exactly the maximally permissive
    /// controllable and nonblocking supervisor computed by
    /// <see cref="MonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, bool)"/>, using local modular
    /// synthesis with conflict-driven merging, and reports run statistics.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Algorithm.</b> Every module owns a set of events; its <i>local plant</i> is obtained by a
    /// closure: start with the plants whose alphabet intersects the module's events, then repeatedly add
    /// every plant whose alphabet contains an <i>uncontrollable</i> event of the union of the alphabets
    /// collected so far (plants and specifications of the module). Only uncontrollable events need
    /// closing, so loosely coupled plants (e.g. machines of a transfer line connected by controllable
    /// start events) are not merged needlessly, unlike
    /// <see cref="LocalModularSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, IEnumerable{DFA})"/>.
    /// <list type="number">
    ///   <item><description>One module per specification; then one module (with the plant itself used as
    ///   specification, i.e. <c>K = Lm(local plant)</c>) for every plant not yet covered by a module.</description></item>
    ///   <item><description>Each module is solved locally with <c>MonolithicSupervisor</c>. An empty local
    ///   supervisor means the global supervisor is empty: a list containing just that empty supervisor
    ///   is returned.</description></item>
    ///   <item><description>While the local supervisors are conflicting
    ///   (<see cref="IsConflictingCompositional(IEnumerable{DFA}, out int)"/>), a minimal conflicting subset
    ///   is found by deletion (modules tried in descending supervisor size, ties by position), merged into a
    ///   single module (union of plants, closed again; union of specifications) and resynthesized.</description></item>
    /// </list>
    /// The procedure terminates because every merge decreases the number of modules; in the worst case
    /// everything is merged into the monolithic problem.
    /// </para>
    /// <para>
    /// <b>Guarantee.</b> The synchronous composition of the returned supervisors has exactly the same
    /// generated and marked languages as <c>MonolithicSupervisor(plants, specifications)</c>. Sketch: let
    /// <c>G = ∥ plants</c>, <c>K = Lm(∥ specs) ∩ Lm(G)</c> and <c>L = supC(G, K)</c>. For a module <c>m</c>
    /// with local plant <c>G_m</c> and natural projection <c>P_m</c> onto its alphabet <c>Σ_m</c>:
    /// (a) each <c>S_m</c> is controllable w.r.t. <c>G_m</c>, and the composition of languages
    /// controllable w.r.t. their local plants is controllable w.r.t. <c>G</c>, because a shared
    /// uncontrollable event is enabled by every local plant containing it;
    /// (b) maximality: <c>P_m(L̄)</c> is controllable w.r.t. <c>G_m</c>, since every plant having an
    /// uncontrollable event of <c>Σ_m</c> belongs to <c>G_m</c>, so any <c>t ∈ L̄</c> with
    /// <c>P_m(t)σ ∈ L(G_m)</c> has <c>tσ ∈ L(G)</c> and hence <c>tσ ∈ L̄</c>; therefore
    /// <c>P_m(L) ⊆ Lm(S_m)</c> and <c>L ⊆ ∥ S_m</c>;
    /// (c) every plant belongs to some module and every specification to its module, so
    /// <c>∥ S_m ⊆ K</c>;
    /// (d) when the <c>S_m</c> are nonconflicting, <c>∥ S_m</c> is nonblocking, controllable, contained in
    /// <c>K</c> and contains <c>L</c>, hence equals <c>L</c>. A merge preserves (a)-(c) because the merged
    /// supervisor is the supremal solution of the merged local problem.
    /// </para>
    /// <para>
    /// <b>Complexity.</b> Each local synthesis is exponential only in the number of components of its
    /// module; conflict checks are compositional (local-event hiding and conflict-preserving abstraction).
    /// The worst case (everything merged) is the monolithic synthesis plus the conflict checks.
    /// The method helps on loosely coupled systems whose local supervisors do not conflict (then no merge
    /// happens and no global product is built). It degrades on cyclic conflicts, e.g. dining philosophers
    /// with a deadlock, where minimal conflicting subsets chain together until everything is merged.
    /// </para>
    /// <para>
    /// <b>Notes.</b> Input automata are not modified. Specifications must share at least one event with
    /// some plant. With no specifications, the result is the supervisor for <c>K = Lm(G)</c> (the plant
    /// made nonblocking by control). Unlike the abstraction-based compositional synthesis of Flordal,
    /// Malik and Åkesson or Mohajerani, Malik and Fabian, the local syntheses here are never abstracted:
    /// the compositional part is the conflict check, and local problems only grow when a conflict forces
    /// a merge.
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>M. H. de Queiroz and J. E. R. Cury, "Modular supervisory control of large scale discrete event systems," <em>Discrete Event Systems: Analysis and Control (WODES 2000)</em>, pp. 103–110, 2000.</description></item>
    ///   <item><description>W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems," <em>Mathematics of Control, Signals and Systems</em>, vol. 1, no. 1, pp. 13–30, 1988.</description></item>
    ///   <item><description>H. Flordal, R. Malik, M. Fabian, and K. Åkesson, "Compositional synthesis of maximally permissive supervisors using supervision equivalence," <em>Discrete Event Dynamic Systems</em>, vol. 17, no. 4, pp. 475–504, 2007.</description></item>
    ///   <item><description>S. Mohajerani, R. Malik, and M. Fabian, "A framework for compositional synthesis of modular nonblocking supervisors," <em>IEEE Transactions on Automatic Control</em>, vol. 59, no. 1, pp. 150–162, 2014.</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="plants">The plant automata (their synchronous composition is the plant <c>G</c>).</param>
    /// <param name="specifications">The specification automata.</param>
    /// <param name="statistics">Receives statistics about the run (modules, merges, conflict checks, sizes).</param>
    /// <returns>
    /// The final modular supervisors (a <see cref="List{T}"/> in deterministic order). Their synchronous
    /// composition has the same generated and marked languages as
    /// <c>MonolithicSupervisor(plants, specifications)</c>. If the supremal controllable sublanguage is
    /// empty, the list contains a single empty supervisor.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or contains a
    /// <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plants"/> contains no elements.</exception>
    /// <exception cref="ArgumentException">
    /// A specification shares no event with any plant.
    /// </exception>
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
    /// Synthesizes a set of modular symbolic supervisors whose synchronous composition has the exact same
    /// closed-loop generated and marked languages as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>,
    /// using local modular synthesis with symbolic conflict-driven merging (no explicit module automaton
    /// is ever constructed).
    /// </summary>
    /// <remarks>
    /// See
    /// <see cref="CompositionalModularSymbolicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions, out CompositionalSynthesisStatistics)"/>
    /// for details, including how <see cref="SymbolicSynthesisOptions.StateExclusions"/> are converted
    /// into equivalent specification automata.
    /// </remarks>
    /// <param name="plants">The plant automata (their synchronous composition is the plant <c>G</c>).</param>
    /// <param name="specifications">The specification automata.</param>
    /// <param name="options">
    /// Optional symbolic synthesis configuration applied to every module synthesis and symbolic conflict
    /// check. When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used. Any
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> are enforced with the same semantics as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>
    /// without mutating <paramref name="options"/>.
    /// </param>
    /// <returns>
    /// The final modular <see cref="SymbolicSupervisor"/> instances in deterministic order. If the supremal
    /// controllable sublanguage is empty, the list contains a single empty <see cref="SymbolicSupervisor"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or contains a
    /// <c>null</c> element, or <see cref="SymbolicSynthesisOptions.StateExclusions"/> contains a
    /// <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plants"/> contains no elements.</exception>
    /// <exception cref="ArgumentException">
    /// A specification shares no event with any plant, or a state exclusion references an automaton not
    /// present in <paramref name="plants"/> or <paramref name="specifications"/>, or a state not belonging
    /// to that automaton.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An option value in <paramref name="options"/> is out of range.
    /// </exception>
    public static IReadOnlyList<SymbolicSupervisor> CompositionalModularSymbolicSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions options = null) =>
        CompositionalModularSymbolicSupervisor(plants, specifications, options, out _);

    /// <summary>
    /// Synthesizes a set of modular symbolic supervisors whose synchronous composition has the exact same
    /// closed-loop generated and marked languages as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>,
    /// using local modular synthesis with symbolic conflict-driven merging, and reports run statistics.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Follows the same module construction, uncontrollable-event plant closure, and deletion-based
    /// conflict-driven merging algorithm as
    /// <see cref="CompositionalModularSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, out CompositionalSynthesisStatistics)"/>,
    /// except that every local and merged module is synthesized symbolically via
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>
    /// and every conflict check is performed symbolically without ever building an explicit automaton for
    /// any module.
    /// </para>
    /// <para>
    /// State exclusions (<see cref="SymbolicSynthesisOptions.StateExclusions"/>) are supported with the
    /// exact same semantics as
    /// <see cref="SymbolicMonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, SymbolicSynthesisOptions)"/>.
    /// Each exclusion is validated against <paramref name="plants"/> and <paramref name="specifications"/>.
    /// If any exclusion forbids the initial state combination, a single empty supervisor is returned
    /// immediately. Otherwise, each realizable exclusion is converted into an all-marked specification
    /// automaton equal to the reachable synchronous product of the distinct automata listed in the
    /// exclusion with the forbidden combination omitted (preserving the union of their alphabets), appended
    /// to the specifications, and synthesized modularly with a copy of <paramref name="options"/> whose
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> list is empty (without mutating
    /// <paramref name="options"/>).
    /// </para>
    /// <para>
    /// In <paramref name="statistics"/>, <see cref="CompositionalSynthesisStatistics.LargestSupervisorStates"/>
    /// and <see cref="CompositionalSynthesisStatistics.TotalSupervisorStates"/> are computed from
    /// <see cref="SymbolicSupervisor.ReachableStateCount"/> (saturating at <see cref="long.MaxValue"/>),
    /// and <see cref="CompositionalSynthesisStatistics.LargestConflictCheckStates"/> is the reachable state
    /// count of the largest symbolic conflict check (saturating at <see cref="int.MaxValue"/>).
    /// </para>
    /// </remarks>
    /// <param name="plants">The plant automata (their synchronous composition is the plant <c>G</c>).</param>
    /// <param name="specifications">The specification automata.</param>
    /// <param name="options">
    /// Optional symbolic synthesis configuration applied to every module synthesis and symbolic conflict
    /// check. When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used. Any
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> are converted into equivalent specification
    /// automata without mutating <paramref name="options"/>.
    /// </param>
    /// <param name="statistics">Receives statistics about the run (modules, merges, conflict checks, sizes).</param>
    /// <returns>
    /// The final modular <see cref="SymbolicSupervisor"/> instances in deterministic order. If the supremal
    /// controllable sublanguage is empty, the list contains a single empty <see cref="SymbolicSupervisor"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c> or contains a
    /// <c>null</c> element, or <see cref="SymbolicSynthesisOptions.StateExclusions"/> contains a
    /// <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plants"/> contains no elements.</exception>
    /// <exception cref="ArgumentException">
    /// A specification shares no event with any plant, or a state exclusion references an automaton not
    /// present in <paramref name="plants"/> or <paramref name="specifications"/>, or a state not belonging
    /// to that automaton.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An option value in <paramref name="options"/> is out of range.
    /// </exception>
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
