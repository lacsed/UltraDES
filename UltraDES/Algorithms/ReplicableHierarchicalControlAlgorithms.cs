using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>Describes a controllability-preserving bijection from a prototype alphabet to one instance.</summary>
/// <remarks>Shared symbols are fixed points. The same bijection applies to every automaton of the module,
/// following the isomorphism approach of Moormann et al. (2021); see <see cref="ReplicableHierarchicalControlAlgorithms"/>.</remarks>
public sealed class EventRenamingMap
{
    /// <summary>Gets the image of each prototype event, including shared events.</summary>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent> ForwardMap { get; }

    /// <summary>Gets the unique prototype event corresponding to each instance event.</summary>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent> ReverseMap { get; }

    /// <summary>Gets the symbols deliberately retained for synchronization across instances.</summary>
    public IReadOnlyCollection<AbstractEvent> SharedEvents { get; }

    /// <summary>Gets the index passed to the private-event renamer.</summary>
    public int InstanceIndex { get; }

    internal EventRenamingMap(IEnumerable<AbstractEvent> alphabet, int index, IEnumerable<AbstractEvent> sharedEvents,
        Func<AbstractEvent, int, AbstractEvent> eventRenamer)
    {
        InstanceIndex = index;
        var shared = new HashSet<AbstractEvent>(sharedEvents ?? Array.Empty<AbstractEvent>());
        var forward = new Dictionary<AbstractEvent, AbstractEvent>();
        var reverse = new Dictionary<AbstractEvent, AbstractEvent>();
        foreach (var e in alphabet.Distinct())
        {
            var image = shared.Contains(e) ? e : eventRenamer == null
                ? new Event($"{e}_{index}", e.Controllability)
                : eventRenamer(e, index);
            if (image == null || image.Controllability != e.Controllability || !reverse.TryAdd(image, e))
                throw new ArgumentException("Event images must be non-null, distinct and preserve controllability.", nameof(eventRenamer));
            forward.Add(e, image);
        }
        if (!shared.IsSubsetOf(forward.Keys))
            throw new ArgumentException("Shared events must belong to the alphabet.", nameof(sharedEvents));
        ForwardMap = new ReadOnlyDictionary<AbstractEvent, AbstractEvent>(forward);
        ReverseMap = new ReadOnlyDictionary<AbstractEvent, AbstractEvent>(reverse);
        SharedEvents = Array.AsReadOnly(shared.ToArray());
    }

    /// <summary>Translates a prototype event into the instance alphabet.</summary>
    /// <param name="templateEvent">The prototype event to translate.</param>
    /// <returns>The corresponding instance event, unchanged for a shared event.</returns>
    /// <exception cref="ArgumentNullException">The event is null.</exception>
    /// <exception cref="KeyNotFoundException">The event is outside the prototype alphabet.</exception>
    /// <remarks>Use <see cref="TryMap"/> when alphabet membership is unknown.</remarks>
    public AbstractEvent Map(AbstractEvent templateEvent) => ForwardMap[templateEvent];

    /// <summary>Looks up the instance image of a prototype event.</summary>
    /// <param name="templateEvent">The event to look up in the prototype alphabet.</param>
    /// <param name="instanceEvent">Receives the image, or null if the event is absent.</param>
    /// <returns>True if the prototype alphabet contains the event.</returns>
    /// <exception cref="ArgumentNullException">The input event is null.</exception>
    /// <remarks>Lookup uses event equality, not reference identity.</remarks>
    public bool TryMap(AbstractEvent templateEvent, out AbstractEvent instanceEvent) =>
        ForwardMap.TryGetValue(templateEvent, out instanceEvent);

    /// <summary>Recovers the prototype event for an instance symbol.</summary>
    /// <param name="instanceEvent">The event to look up in the instance alphabet.</param>
    /// <param name="templateEvent">Receives the original event, or null if the image is absent.</param>
    /// <returns>True if the event belongs to this instance's alphabet.</returns>
    /// <exception cref="ArgumentNullException">The input event is null.</exception>
    /// <remarks>This is the inverse of <see cref="TryMap"/> on its image.</remarks>
    public bool TryReverseMap(AbstractEvent instanceEvent, out AbstractEvent templateEvent) =>
        ReverseMap.TryGetValue(instanceEvent, out templateEvent);
}

/// <summary>Pairs an isomorphic DFA copy with its event and state correspondences.</summary>
/// <remarks>Both maps run from prototype to instance; the event map also supplies the inverse.</remarks>
public sealed class RenamedAutomatonResult
{
    /// <summary>Gets the new automaton, with the prototype's marking and control classifications preserved.</summary>
    public DFA Automaton { get; }

    /// <summary>Gets the alphabet bijection used to label the copy.</summary>
    public EventRenamingMap EventMap { get; }

    /// <summary>Gets the image of each original state, including the initial state when present.</summary>
    public IReadOnlyDictionary<AbstractState, AbstractState> StateMap { get; }

    /// <summary>Gets the index used for both state and event renaming.</summary>
    public int InstanceIndex => EventMap.InstanceIndex;

    internal RenamedAutomatonResult(DFA automaton, EventRenamingMap map, Dictionary<AbstractState, AbstractState> states)
    {
        Automaton = automaton;
        EventMap = map;
        StateMap = new ReadOnlyDictionary<AbstractState, AbstractState>(states);
    }
}

/// <summary>Defines one plant, its optional local requirement and its interface to a coordinator.</summary>
/// <remarks>Sharing controls renaming; visibility controls projection. Include all synchronization events in
/// the high-level alphabet when applying the decentralized hierarchy of Schmidt and Breindl (2011).</remarks>
public sealed class ReplicableModuleTemplate
{
    /// <summary>Gets the base name used to identify each replica.</summary>
    public string Name { get; }

    /// <summary>Gets the unsupervised prototype plant.</summary>
    public DFA Plant { get; }

    /// <summary>Gets the local requirement, or null when the plant is simply trimmed.</summary>
    public DFA LocalSpecification { get; }

    /// <summary>Gets the requested visible events before any observer or consistency refinement.</summary>
    public IReadOnlyCollection<AbstractEvent> HighLevelEvents { get; }

    /// <summary>Gets the events that retain their identity across all replicas, empty by default.</summary>
    public IReadOnlyCollection<AbstractEvent> SharedEvents { get; }

    /// <summary>Defines a module with an optional local specification.</summary>
    /// <param name="name">The base name of the module.</param>
    /// <param name="plant">The prototype plant.</param>
    /// <param name="localSpecification">The local specification, or null for trimming only.</param>
    /// <param name="highLevelEvents">Events initially visible to the coordinator.</param>
    /// <param name="sharedEvents">Symbols to synchronize without renaming; null means none.</param>
    /// <exception cref="ArgumentNullException">The name, plant or high-level alphabet is null.</exception>
    /// <exception cref="ArgumentException">A supplied event does not belong to the module alphabet.</exception>
    /// <remarks>The event sets are copied and deduplicated. The automata are retained by reference.</remarks>
    public ReplicableModuleTemplate(string name, DFA plant, DFA localSpecification,
        IEnumerable<AbstractEvent> highLevelEvents, IEnumerable<AbstractEvent> sharedEvents = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Plant = plant ?? throw new ArgumentNullException(nameof(plant));
        LocalSpecification = localSpecification;
        if (highLevelEvents == null) throw new ArgumentNullException(nameof(highLevelEvents));
        HighLevelEvents = Array.AsReadOnly(highLevelEvents.Distinct().ToArray());
        SharedEvents = Array.AsReadOnly((sharedEvents ?? Array.Empty<AbstractEvent>()).Distinct().ToArray());
        var alphabet = new HashSet<AbstractEvent>(plant.Events);
        if (localSpecification != null) alphabet.UnionWith(localSpecification.Events);
        if (!alphabet.IsSupersetOf(HighLevelEvents))
            throw new ArgumentException("High-level events must belong to the module.", nameof(highLevelEvents));
        if (!alphabet.IsSupersetOf(SharedEvents))
            throw new ArgumentException("Shared events must belong to the module.", nameof(sharedEvents));
    }

    /// <summary>Defines a module from its visible alphabet, defaulting to no local requirement.</summary>
    /// <param name="name">The base name of the module.</param>
    /// <param name="plant">The prototype plant.</param>
    /// <param name="highLevelEvents">The requested high-level alphabet.</param>
    /// <param name="specification">An optional local specification.</param>
    /// <param name="sharedEvents">Events exempt from renaming, or null for none.</param>
    /// <exception cref="ArgumentNullException">The name, plant or high-level alphabet is null.</exception>
    /// <exception cref="ArgumentException">An event is outside the module alphabet.</exception>
    /// <remarks>Omitting the specification selects the trimmed plant as local supervisor.</remarks>
    public ReplicableModuleTemplate(string name, DFA plant, IEnumerable<AbstractEvent> highLevelEvents,
        DFA specification = null, IEnumerable<AbstractEvent> sharedEvents = null)
        : this(name, plant, specification, highLevelEvents, sharedEvents) { }
}

/// <summary>Reports the local synthesis and projection checks performed once for a module family.</summary>
/// <remarks>Both consistency conditions refer to the final alphabet, even when only LCC was requested.</remarks>
public sealed class TemplateVerificationResult
{
    /// <summary>Gets the original module definition.</summary>
    public ReplicableModuleTemplate Template { get; }

    /// <summary>Gets the trimmed plant or nonblocking monolithic local supervisor.</summary>
    public DFA LocalSupervisor { get; }

    /// <summary>Gets the natural projection of the local supervisor onto the effective alphabet.</summary>
    public DFA HighLevelAbstraction { get; }

    /// <summary>Gets the final visible alphabet in prototype coordinates.</summary>
    public IReadOnlyCollection<AbstractEvent> EffectiveHighLevelEvents { get; }

    /// <summary>Gets the original events made visible during refinement.</summary>
    public IReadOnlyCollection<AbstractEvent> AddedHighLevelEvents { get; }

    /// <summary>Gets whether the supervisor respects uncontrollable plant events.</summary>
    public bool IsLocallyControllable { get; }

    /// <summary>Gets whether the supervisor is nonempty and every reachable state can reach a marker.</summary>
    public bool IsLocallyNonblocking { get; }

    /// <summary>Gets whether the final projection passes the natural observer verifier.</summary>
    public bool SatisfiesObserverProperty { get; }

    /// <summary>Gets whether every feasible hidden approach to a visible uncontrollable event has an uncontrollable alternative.</summary>
    public bool SatisfiesLocalControlConsistency { get; }

    /// <summary>Gets whether all such hidden approaches consist solely of uncontrollable events.</summary>
    public bool SatisfiesOutputControlConsistency { get; }

    /// <summary>Gets whether the local checks, observer property and selected consistency criterion all hold.</summary>
    public bool IsReplicable { get; }

    /// <summary>Gets a summary of the local checks and alphabet enlargement.</summary>
    public string DiagnosticSummary { get; }

    internal TemplateVerificationResult(ReplicableModuleTemplate template, DFA supervisor, DFA abstraction,
        AbstractEvent[] visible, bool controllable, bool nonblocking, bool observer, bool lcc, bool occ, bool requireOcc)
    {
        Template = template;
        LocalSupervisor = supervisor;
        HighLevelAbstraction = abstraction;
        EffectiveHighLevelEvents = Array.AsReadOnly(visible);
        AddedHighLevelEvents = Array.AsReadOnly(visible.Except(template.HighLevelEvents).ToArray());
        IsLocallyControllable = controllable;
        IsLocallyNonblocking = nonblocking;
        SatisfiesObserverProperty = observer;
        SatisfiesLocalControlConsistency = lcc;
        SatisfiesOutputControlConsistency = occ;
        IsReplicable = controllable && nonblocking && observer && (requireOcc ? occ : lcc);
        DiagnosticSummary = $"{template.Name}: controllable={controllable}, nonblocking={nonblocking}, " +
            $"observer={observer}, LCC={lcc}, OCC={occ}, required={(requireOcc ? "OCC" : "LCC")}, " +
            $"added=[{string.Join(", ", AddedHighLevelEvents)}], replicable={IsReplicable}.";
    }
}

/// <summary>Contains the consistently renamed automata and interface of one replica.</summary>
/// <remarks>No local synthesis or projection verification is repeated for this instance.</remarks>
public sealed class ReplicatedModuleInstance
{
    /// <summary>Gets the one-based position of this replica.</summary>
    public int InstanceIndex => EventMap.InstanceIndex;

    /// <summary>Gets the template name suffixed with the instance index.</summary>
    public string InstanceName { get; }

    /// <summary>Gets the single alphabet bijection used by all four automata.</summary>
    public EventRenamingMap EventMap { get; }

    /// <summary>Gets the renamed unsupervised plant.</summary>
    public DFA Plant { get; }

    /// <summary>Gets the renamed local requirement, or null if none was supplied.</summary>
    public DFA LocalSpecification { get; }

    /// <summary>Gets the renamed prototype supervisor.</summary>
    public DFA LocalSupervisor { get; }

    /// <summary>Gets the renamed projected supervisor used in high-level synthesis.</summary>
    public DFA HighLevelAbstraction { get; }

    /// <summary>Gets the effective high-level alphabet in instance coordinates.</summary>
    public IReadOnlyCollection<AbstractEvent> HighLevelEvents { get; }

    internal ReplicatedModuleInstance(TemplateVerificationResult prototype, EventRenamingMap map, DFA plant,
        DFA specification, DFA supervisor, DFA abstraction)
    {
        EventMap = map;
        InstanceName = $"{prototype.Template.Name}_{InstanceIndex}";
        Plant = plant;
        LocalSpecification = specification;
        LocalSupervisor = supervisor;
        HighLevelAbstraction = abstraction;
        HighLevelEvents = Array.AsReadOnly(prototype.EffectiveHighLevelEvents.Select(map.Map).ToArray());
    }
}

/// <summary>Collects the replica family, its abstract coordination problem and the synthesis diagnostics.</summary>
/// <remarks>The consistency flag combines structural and supervisory checks. It is not a flat language
/// comparison and presupposes that cross-module synchronization is visible to the coordinator.</remarks>
public sealed class ReplicableHierarchicalSynthesisResult
{
    /// <summary>Gets the single verification result reused for every replica.</summary>
    public TemplateVerificationResult TemplateVerification { get; }

    /// <summary>Gets the number of instantiated modules.</summary>
    public int ReplicaCount => Replicas.Count;

    /// <summary>Gets the modules in ascending instance order.</summary>
    public IReadOnlyList<ReplicatedModuleInstance> Replicas { get; }

    /// <summary>Gets the synchronous composition of the renamed abstractions alone.</summary>
    public DFA ComposedHighLevelPlant { get; }

    /// <summary>Gets the requirement returned by the coordinator specification builder.</summary>
    public DFA HighLevelSpecification { get; }

    /// <summary>Gets the monolithic supervisor for the abstract coordination problem.</summary>
    public DFA HighLevelCoordinator { get; }

    /// <summary>Gets whether every nonshared event belongs to at most one instance.</summary>
    public bool ArePrivateAlphabetsDisjoint { get; }

    /// <summary>Gets whether the coordinator is controllable with respect to the composed abstraction.</summary>
    public bool IsHighLevelControllable { get; }

    /// <summary>Gets whether the coordinator is nonempty and all its reachable states are coaccessible.</summary>
    public bool IsHighLevelNonblocking { get; }

    /// <summary>Gets whether the template, private-alphabet and high-level checks all passed.</summary>
    public bool IsGloballyConsistentByReplication { get; }

    /// <summary>Gets the template and coordination diagnostics, including the replica count.</summary>
    public string DiagnosticSummary { get; }

    internal ReplicableHierarchicalSynthesisResult(TemplateVerificationResult prototype,
        IReadOnlyList<ReplicatedModuleInstance> replicas, DFA plant, DFA specification, DFA coordinator, bool disjoint)
    {
        TemplateVerification = prototype;
        Replicas = replicas;
        ComposedHighLevelPlant = plant;
        HighLevelSpecification = specification;
        HighLevelCoordinator = coordinator;
        ArePrivateAlphabetsDisjoint = disjoint;
        IsHighLevelControllable = coordinator.IsControllable(plant);
        IsHighLevelNonblocking = !coordinator.FindConflictWitness(out _);
        IsGloballyConsistentByReplication = prototype.IsReplicable && disjoint &&
            IsHighLevelControllable && IsHighLevelNonblocking;
        DiagnosticSummary = $"{prototype.DiagnosticSummary} Replicas={ReplicaCount}, private alphabets disjoint={disjoint}, " +
            $"high-level controllable={IsHighLevelControllable}, high-level nonblocking={IsHighLevelNonblocking}, " +
            $"consistent by replication={IsGloballyConsistentByReplication}.";
    }
}

/// <summary>Verifies a module once, transports its supervisor by isomorphism and synthesizes an abstract coordinator.</summary>
/// <remarks>
/// <para>Symmetry and similarity: K. Rohloff and S. Lafortune, "Symmetry Reductions for a Class of Discrete-Event Systems",
/// Proc. 43rd IEEE Conference on Decision and Control (CDC), pp. 3488-3493, 2004;
/// K. Rohloff and S. Lafortune, "The Verification and Control of Interacting Similar Discrete-Event Systems",
/// SIAM Journal on Control and Optimization, 45(2), 634-667, 2006.</para>
/// <para>Reuse by isomorphism: L. Moormann, J. M. van de Mortel-Fronczak, W. J. Fokkink, P. Maessen, and J. E. Rooda,
/// "Supervisory control synthesis for large-scale systems with isomorphisms",
/// Control Engineering Practice, 115, 104902, 2021.</para>
/// <para>Projection and control consistency: K. Schmidt and C. Breindl, "Maximally Permissive Hierarchical Control
/// of Decentralized Discrete Event Systems", IEEE Transactions on Automatic Control, 56(4), 723-737, 2011;
/// L. Feng and W. M. Wonham, "On the Computation of Natural Observers in Discrete-Event Systems",
/// Discrete Event Dynamic Systems, 20(1), 63-102, 2010.</para>
/// <para>Replication avoids the low-level product. The reachable high-level product can still grow
/// exponentially with the number of instances.</para>
/// </remarks>
public static class ReplicableHierarchicalControlAlgorithms
{
    /// <summary>Creates a marking- and controllability-preserving copy of a DFA.</summary>
    /// <param name="automaton">The prototype automaton.</param>
    /// <param name="instanceIndex">The index passed to both renamers.</param>
    /// <param name="sharedEvents">Events kept unchanged, or null for an entirely private alphabet.</param>
    /// <param name="eventRenamer">Private-event renamer; the default appends an underscore and the index.</param>
    /// <param name="stateRenamer">State renamer; the default appends an underscore and the index.</param>
    /// <param name="name">Optional copy name, defaulting to the indexed automaton name.</param>
    /// <returns>The renamed automaton and its event and state correspondences.</returns>
    /// <exception cref="ArgumentNullException">The automaton is null.</exception>
    /// <exception cref="ArgumentException">A shared event is unknown, or a renamer returns null, merges symbols
    /// or states, changes controllability or changes marking.</exception>
    /// <remarks>The copy retains alphabet symbols with no enabled transitions, which still synchronize.</remarks>
    public static RenamedAutomatonResult RenameAutomaton(this DFA automaton, int instanceIndex,
        IEnumerable<AbstractEvent> sharedEvents = null, Func<AbstractEvent, int, AbstractEvent> eventRenamer = null,
        Func<AbstractState, int, AbstractState> stateRenamer = null, string name = null)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        var map = new EventRenamingMap(automaton.Events, instanceIndex, sharedEvents, eventRenamer);
        return Rename(automaton, map, stateRenamer, name);
    }

    private static RenamedAutomatonResult Rename(DFA source, EventRenamingMap map,
        Func<AbstractState, int, AbstractState> stateRenamer = null, string name = null)
    {
        var states = new Dictionary<AbstractState, AbstractState>();
        var images = new HashSet<AbstractState>();
        foreach (var state in source.States)
        {
            var image = stateRenamer == null
                ? new State($"{state}_{map.InstanceIndex}", state.Marking)
                : stateRenamer(state, map.InstanceIndex);
            if (image == null || image.Marking != state.Marking || !images.Add(image))
                throw new ArgumentException("State images must be non-null, distinct and preserve marking.", nameof(stateRenamer));
            states.Add(state, image);
        }

        name ??= $"{source.Name}_{map.InstanceIndex}";
        var alphabet = source.Events.Select(map.Map);
        var copy = source.Size == 0 ? Empty(name, alphabet) :
            new DFA(source.Transitions.Select(t => new Transition(states[t.Origin], map.Map(t.Trigger), states[t.Destination])),
                states[source.InitialState], name, alphabet);
        return new RenamedAutomatonResult(copy, map, states);
    }

    private static DFA Empty(string name, IEnumerable<AbstractEvent> alphabet) =>
        new DFA(Array.Empty<Transition>(), new State("empty"), name, alphabet).CoaccessiblePart;

    /// <summary>Tests exact structural isomorphism of the reachable parts of two deterministic automata.</summary>
    /// <param name="first">The prototype DFA.</param>
    /// <param name="second">The proposed image DFA.</param>
    /// <param name="eventMap">The prototype-to-instance bijection, or null to match identical events.</param>
    /// <returns>True if the alphabets correspond and a bijection preserves the initial state, markings
    /// and all reachable transitions in both directions.</returns>
    /// <exception cref="ArgumentNullException">Either automaton is null.</exception>
    /// <remarks>Determinism forces each successor pair. Checking injectivity prevents a language-equivalent
    /// state merger from passing. The map may also cover other automata of the same module.</remarks>
    public static bool AreAutomataIsomorphic(DFA first, DFA second, EventRenamingMap eventMap = null)
    {
        if (first == null) throw new ArgumentNullException(nameof(first));
        if (second == null) throw new ArgumentNullException(nameof(second));
        var alphabet = new HashSet<AbstractEvent>(second.Events);
        foreach (var e in first.Events)
        {
            var image = e;
            if (eventMap != null && !eventMap.TryMap(e, out image)) return false;
            if (!alphabet.Remove(image)) return false;
        }
        if (alphabet.Count != 0) return false;
        if (first.Size == 0 || second.Size == 0) return first.Size == second.Size;

        var forward = new Dictionary<AbstractState, AbstractState>();
        var images = new HashSet<AbstractState>();
        var pending = new Queue<(AbstractState, AbstractState)>();
        pending.Enqueue((first.InitialState, second.InitialState));
        while (pending.Count != 0)
        {
            var (left, right) = pending.Dequeue();
            if (forward.TryGetValue(left, out var known))
            {
                if (known != right) return false;
                continue;
            }
            if (left.Marking != right.Marking || !images.Add(right)) return false;
            forward.Add(left, right);
            var count = 0;
            foreach (var e in first.EnabledEvents(left))
            {
                if (!first.TryStep(left, e, out var nextLeft) ||
                    !second.TryStep(right, eventMap?.Map(e) ?? e, out var nextRight)) return false;
                pending.Enqueue((nextLeft, nextRight));
                count++;
            }
            if (count != second.EnabledEvents(right).Count()) return false;
        }
        return true;
    }

    /// <summary>Synthesizes the prototype supervisor and checks or refines its coordination alphabet.</summary>
    /// <param name="template">The module to prepare.</param>
    /// <param name="enforceObserverAndConsistency">If true, expose additional events until both projection checks pass.</param>
    /// <param name="requireOutputControlConsistency">If true, require OCC instead of the weaker LCC.</param>
    /// <returns>The supervisor, projected DFA, effective alphabet and individual verification results.</returns>
    /// <exception cref="ArgumentNullException">The template is null.</exception>
    /// <remarks>Feng and Wonham (2010) motivate observer refinement; Schmidt and Breindl (2011) distinguish
    /// LCC from OCC. Refinement adds original symbols monotonically, without modifying the supervisor or
    /// promising a minimum alphabet. An empty supervisor fails the nonblocking check.</remarks>
    public static TemplateVerificationResult VerifyAndPrepareTemplate(ReplicableModuleTemplate template,
        bool enforceObserverAndConsistency = true, bool requireOutputControlConsistency = false)
    {
        if (template == null) throw new ArgumentNullException(nameof(template));
        var supervisor = template.LocalSpecification == null
            ? template.Plant.Trim
            : DFA.MonolithicSupervisor(new[] { template.Plant }, new[] { template.LocalSpecification }, nonBlocking: true);
        var controllable = supervisor.IsControllable(template.Plant);
        var nonblocking = !supervisor.FindConflictWitness(out _);
        var visible = new HashSet<AbstractEvent>(template.HighLevelEvents);
        var edges = supervisor.Transitions.ToArray();
        while (true)
        {
            var alphabet = visible.ToArray();
            var observer = supervisor.Size != 0 && supervisor.ObserverPropertyVerify(alphabet, out _);
            var (lccViolation, occViolation) = ConsistencyViolations(edges, visible);
            var violation = requireOutputControlConsistency ? occViolation : lccViolation;
            if (!enforceObserverAndConsistency || supervisor.Size == 0 || (observer && violation == null))
            {
                var abstraction = Project(supervisor, alphabet);
                return new TemplateVerificationResult(template, supervisor, abstraction, alphabet, controllable,
                    nonblocking, observer, lccViolation == null, occViolation == null, requireOutputControlConsistency);
            }

            // Exposing a controllable witness may also fix an observer violation. Recheck both after every change.
            visible.Add(violation ?? ObserverRefinement(supervisor, alphabet));
        }
    }

    private static DFA Project(DFA supervisor, AbstractEvent[] visible)
    {
        if (supervisor.Size == 0) return Empty($"P({supervisor.Name})", visible);
        var projection = supervisor.Projection(supervisor.Events.Except(visible));
        // Determinization only emits events seen on edges. A disabled interface event must still synchronize.
        return visible.Except(projection.Events).Any()
            ? new DFA(projection.Transitions, projection.InitialState, projection.Name, visible)
            : projection;
    }

    private static AbstractEvent ObserverRefinement(DFA supervisor, AbstractEvent[] visible)
    {
        // Search splits individual edges with fresh "{event}'_{k}" labels. Use these only as hints
        // for selecting a whole original symbol; no artificial label enters the module alphabet.
        var hidden = supervisor.Events.Except(visible).ToArray();
        var verifier = supervisor.ObserverPropertySearch(visible);
        foreach (var label in verifier.Events.Except(supervisor.Events).OfType<Event>())
        {
            var suffix = label.Alias.LastIndexOf("'_", StringComparison.Ordinal);
            if (suffix < 0) continue;
            var original = label.Alias.Substring(0, suffix);
            foreach (var e in hidden)
                if (e.Controllability == label.Controllability && e.ToString() == original)
                    return e;
        }
        // Progress even if the verifier cannot expose an identifiable split label.
        return hidden.First();
    }

    private static (AbstractEvent Lcc, AbstractEvent Occ) ConsistencyViolations(
        Transition[] edges, HashSet<AbstractEvent> visible)
    {
        var incoming = edges.Where(t => !visible.Contains(t.Trigger)).ToLookup(t => t.Destination);
        var targets = edges.Where(t => visible.Contains(t.Trigger) && !t.Trigger.IsControllable)
            .GroupBy(t => t.Trigger, t => t.Origin);
        AbstractEvent occ = null;
        foreach (var target in targets)
        {
            // U contains states enabling this particular output after zero or more hidden uncontrollables.
            var uncontrollable = new HashSet<AbstractState>(target);
            var pending = new Queue<AbstractState>(uncontrollable);
            var controlled = new List<Transition>();
            while (pending.Count != 0)
            {
                foreach (var t in incoming[pending.Dequeue()])
                {
                    if (t.Trigger.IsControllable) controlled.Add(t);
                    else if (uncontrollable.Add(t.Origin)) pending.Enqueue(t.Origin);
                }
            }

            // The last controllable edge of any OCC counterexample enters U. LCC fails exactly when
            // some hidden edge enters U from outside: its origin has no uncontrollable alternative.
            foreach (var t in controlled)
            {
                occ ??= t.Trigger;
                if (!uncontrollable.Contains(t.Origin)) return (t.Trigger, t.Trigger);
            }
        }
        return (null, occ);
    }

    /// <summary>Instantiates a prepared module family by renaming each prototype automaton.</summary>
    /// <param name="verifiedTemplate">The result of the single prototype verification.</param>
    /// <param name="replicaCount">The positive number of copies to create.</param>
    /// <param name="eventRenamer">Optional private-event renamer, called once per symbol and instance.</param>
    /// <returns>The read-only list of replicas indexed from one through the requested count.</returns>
    /// <exception cref="ArgumentNullException">The verification result is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The replica count is not positive.</exception>
    /// <exception cref="ArgumentException">Renaming is not bijective or does not preserve control classifications or markings.</exception>
    /// <remarks>Following Moormann et al. (2021), one map transports all automata of an instance.
    /// Replication also permits inspection of failed templates; it does not upgrade their verification status.</remarks>
    public static IReadOnlyList<ReplicatedModuleInstance> ReplicateTemplate(TemplateVerificationResult verifiedTemplate,
        int replicaCount, Func<AbstractEvent, int, AbstractEvent> eventRenamer = null)
    {
        if (verifiedTemplate == null) throw new ArgumentNullException(nameof(verifiedTemplate));
        if (replicaCount <= 0) throw new ArgumentOutOfRangeException(nameof(replicaCount));
        var template = verifiedTemplate.Template;
        var alphabet = template.Plant.Events.Union(verifiedTemplate.LocalSupervisor.Events)
            .Union(template.LocalSpecification?.Events ?? Array.Empty<AbstractEvent>()).ToArray();
        var replicas = new ReplicatedModuleInstance[replicaCount];
        for (var i = 0; i < replicas.Length; i++)
        {
            var map = new EventRenamingMap(alphabet, i + 1, template.SharedEvents, eventRenamer);
            DFA Copy(DFA source) => source == null ? null : Rename(source, map).Automaton;
            replicas[i] = new ReplicatedModuleInstance(verifiedTemplate, map, Copy(template.Plant),
                Copy(template.LocalSpecification), Copy(verifiedTemplate.LocalSupervisor), Copy(verifiedTemplate.HighLevelAbstraction));
        }
        return Array.AsReadOnly(replicas);
    }

    /// <summary>Prepares a single prototype and synthesizes a coordinator over its replicated abstractions.</summary>
    /// <param name="template">The plant, local requirement and interface to replicate.</param>
    /// <param name="replicaCount">The positive number of modules to instantiate.</param>
    /// <param name="highLevelSpecificationBuilder">Builds the coordination requirement from the indexed modules.</param>
    /// <param name="enforceObserverAndConsistency">Whether to enlarge the prototype interface when necessary.</param>
    /// <param name="requireOutputControlConsistency">Whether to require OCC rather than LCC.</param>
    /// <param name="eventRenamer">Optional private-event renamer for each instance.</param>
    /// <returns>The verification, replicas, high-level plant, requirement, supervisor and consistency checks.</returns>
    /// <exception cref="ArgumentNullException">The template or specification builder is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The replica count is not positive.</exception>
    /// <exception cref="ArgumentException">Renaming violates an instance bijection, marking or controllability.</exception>
    /// <exception cref="InvalidOperationException">The builder returns null.</exception>
    /// <remarks>Only high-level abstractions are composed across replicas. The builder should use their
    /// visible events. A private-symbol collision between instances is reported in the result, not thrown.
    /// The replication check does not prove equivalence to an arbitrary flat specification.</remarks>
    public static ReplicableHierarchicalSynthesisResult SynthesizeReplicableHierarchicalControl(
        ReplicableModuleTemplate template, int replicaCount,
        Func<IReadOnlyList<ReplicatedModuleInstance>, DFA> highLevelSpecificationBuilder,
        bool enforceObserverAndConsistency = true, bool requireOutputControlConsistency = false,
        Func<AbstractEvent, int, AbstractEvent> eventRenamer = null)
    {
        if (template == null) throw new ArgumentNullException(nameof(template));
        if (replicaCount <= 0) throw new ArgumentOutOfRangeException(nameof(replicaCount));
        if (highLevelSpecificationBuilder == null) throw new ArgumentNullException(nameof(highLevelSpecificationBuilder));

        var verified = VerifyAndPrepareTemplate(template, enforceObserverAndConsistency, requireOutputControlConsistency);
        var replicas = ReplicateTemplate(verified, replicaCount, eventRenamer);
        var shared = new HashSet<AbstractEvent>(template.SharedEvents);
        var seen = new HashSet<AbstractEvent>();
        var disjoint = replicas.SelectMany(r => r.EventMap.ForwardMap.Values)
            .All(e => shared.Contains(e) || seen.Add(e));

        var plant = DFA.ParallelComposition(replicas.Select(r => r.HighLevelAbstraction));
        var specification = highLevelSpecificationBuilder(replicas)
            ?? throw new InvalidOperationException("The high-level specification builder returned null.");
        var coordinator = DFA.MonolithicSupervisor(new[] { plant }, new[] { specification }, nonBlocking: true);
        return new ReplicableHierarchicalSynthesisResult(verified, replicas, plant, specification, coordinator, disjoint);
    }
}
