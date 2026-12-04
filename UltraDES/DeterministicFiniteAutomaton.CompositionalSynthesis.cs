using System;
using System.Collections.Generic;
using System.Linq;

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
    private sealed class CompositionalSynthesisModule
    {
        public readonly int[] Plants;
        public readonly List<DFA> Specifications;
        public DFA Supervisor;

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

        // Step 2: initial modules.
        var modules = new List<CompositionalSynthesisModule>();
        var covered = new bool[plantArray.Length];

        foreach (var specification in specificationArray)
        {
            var localPlants = CompositionalSynthesisPlantClosure(plantAlphabets, Array.Empty<int>(), specification._eventsUnion);
            foreach (var i in localPlants) covered[i] = true;
            modules.Add(new CompositionalSynthesisModule(localPlants, new List<DFA> { specification }));
        }

        for (var p = 0; p < plantArray.Length; p++)
        {
            if (covered[p]) continue;
            var localPlants = CompositionalSynthesisPlantClosure(plantAlphabets, Array.Empty<int>(), plantArray[p]._eventsUnion);
            foreach (var i in localPlants) covered[i] = true;
            modules.Add(new CompositionalSynthesisModule(localPlants, new List<DFA> { plantArray[p] }));
        }

        var initialModules = modules.Count;
        var merges = 0;
        var conflictChecks = 0;
        var largestConflictCheckStates = 0;

        bool IsConflictingCounted(IEnumerable<CompositionalSynthesisModule> subset)
        {
            conflictChecks++;
            var result = IsConflictingCompositional(subset.Select(m => m.Supervisor).ToArray(), out var largest);
            if (largest > largestConflictCheckStates) largestConflictCheckStates = largest;
            return result;
        }

        List<DFA> EmptyResult(DFA emptySupervisor, out CompositionalSynthesisStatistics stats)
        {
            stats = new CompositionalSynthesisStatistics(
                initialModules, 1, merges, conflictChecks,
                emptySupervisor.Size, emptySupervisor.Size, largestConflictCheckStates);
            return new List<DFA> { emptySupervisor };
        }

        // Step 3: local syntheses.
        foreach (var module in modules)
        {
            module.Supervisor = CompositionalSynthesisSolve(plantArray, module);
            if (CompositionalSynthesisIsEmpty(module.Supervisor))
                return EmptyResult(module.Supervisor, out statistics);
        }

        // Step 4: conflict-driven merging.
        while (modules.Count > 1 && IsConflictingCounted(modules))
        {
            // Minimal conflicting subset by deletion.
            var candidate = Enumerable.Range(0, modules.Count).ToList();
            var order = candidate
                .OrderByDescending(i => modules[i].Supervisor.Size)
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
            var merged = new CompositionalSynthesisModule(
                CompositionalSynthesisPlantClosure(plantAlphabets, seedPlants, specificationEvents),
                mergedSpecifications);
            merged.Supervisor = CompositionalSynthesisSolve(plantArray, merged);
            merges++;

            if (CompositionalSynthesisIsEmpty(merged.Supervisor))
                return EmptyResult(merged.Supervisor, out statistics);

            var position = candidate.Min();
            var members = new HashSet<int>(candidate);
            var next = new List<CompositionalSynthesisModule>(modules.Count - candidate.Count + 1);
            for (var j = 0; j < modules.Count; j++)
            {
                if (j == position) next.Add(merged);
                else if (!members.Contains(j)) next.Add(modules[j]);
            }

            modules = next;
        }

        var supervisors = modules.Select(m => m.Supervisor).ToList();
        statistics = new CompositionalSynthesisStatistics(
            initialModules,
            supervisors.Count,
            merges,
            conflictChecks,
            supervisors.Max(s => s.Size),
            supervisors.Sum(s => s.Size),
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
    private static DFA CompositionalSynthesisSolve(DFA[] plants, CompositionalSynthesisModule module) =>
        MonolithicSupervisor(module.Plants.Select(i => plants[i]).ToArray(), module.Specifications.ToArray());

    /// <summary>Whether a synthesized supervisor is empty.</summary>
    private static bool CompositionalSynthesisIsEmpty(DFA supervisor) =>
        supervisor.Size == 0 || supervisor.InitialState == null;
}
