using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>Selects the control condition required of a hierarchical abstraction.</summary>
/// <remarks>See Schmidt and Breindl (2008, 2011), cited in <see cref="HierarchicalControlAlgorithms"/>.</remarks>
public enum HierarchicalConsistencyCriterion
{
    /// <summary>Require an uncontrollable silent alternative for each reachable uncontrollable report.</summary>
    /// <remarks>LCC permits other realizations to contain controllable events.</remarks>
    LocalControlConsistency,

    /// <summary>Require every silent prefix of an uncontrollable report to be uncontrollable.</summary>
    /// <remarks>OCC implies LCC, but the converse need not hold.</remarks>
    OutputControlConsistency
}

/// <summary>Maps each low-level event to one report or the empty word.</summary>
/// <remarks>Extending the map by concatenation gives the event reporter of Wong and Wonham (1996);
/// see <see cref="HierarchicalControlAlgorithms"/> for the references. Missing entries are silent.</remarks>
public sealed class ReporterMap
{
    private ReporterMap(Dictionary<AbstractEvent, AbstractEvent> reports)
    {
        EventMap = new ReadOnlyDictionary<AbstractEvent, AbstractEvent>(reports);
        HighLevelAlphabet = Array.AsReadOnly(reports.Values.Distinct().ToArray());
        IsNaturalProjection = reports.All(pair => pair.Key == pair.Value);
    }

    /// <summary>Gets the non-silent input-to-output pairs.</summary>
    /// <remarks>This is a read-only snapshot, independent of the caller's dictionary.</remarks>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent> EventMap { get; }

    /// <summary>Gets the distinct reported events.</summary>
    /// <remarks>The empty word is never an alphabet member.</remarks>
    public IReadOnlyCollection<AbstractEvent> HighLevelAlphabet { get; }

    /// <summary>Gets whether every non-silent input reports itself.</summary>
    /// <remarks>This includes projection onto the empty alphabet.</remarks>
    public bool IsNaturalProjection { get; }

    /// <summary>Creates a natural projection that retains just the given events.</summary>
    /// <param name="highLevelEvents">Events to report unchanged.</param>
    /// <returns>A reporter erasing every other event.</returns>
    /// <exception cref="ArgumentNullException">The sequence is null.</exception>
    /// <exception cref="ArgumentException">A member is null or epsilon.</exception>
    /// <remarks>Repeated events are retained only once. See Wong and Wonham (1996).</remarks>
    public static ReporterMap NaturalProjection(IEnumerable<AbstractEvent> highLevelEvents) =>
        Extend(new Dictionary<AbstractEvent, AbstractEvent>(), highLevelEvents, nameof(highLevelEvents));

    /// <summary>Creates a reporter from explicit output assignments.</summary>
    /// <param name="eventMap">Low-level inputs and their outputs; epsilon and null outputs mean silence.</param>
    /// <returns>A snapshot of the non-silent assignments.</returns>
    /// <exception cref="ArgumentNullException">The dictionary is null.</exception>
    /// <exception cref="ArgumentException">An input is null or epsilon.</exception>
    /// <remarks>Several inputs may produce the same report. Its controllability is that of the output event.</remarks>
    public static ReporterMap FromEventMap(IDictionary<AbstractEvent, AbstractEvent> eventMap)
    {
        if (eventMap == null) throw new ArgumentNullException(nameof(eventMap));
        var reports = new Dictionary<AbstractEvent, AbstractEvent>();
        foreach (var pair in eventMap)
        {
            if (pair.Key == null || pair.Key is Epsilon)
                throw new ArgumentException("Inputs must be events other than epsilon.", nameof(eventMap));
            if (pair.Value != null && !(pair.Value is Epsilon))
                reports.Add(pair.Key, pair.Value);
        }
        return new ReporterMap(reports);
    }

    /// <summary>Looks up the report produced by a low-level event.</summary>
    /// <param name="lowLevelEvent">Input to examine.</param>
    /// <param name="highLevelEvent">The output event, or null for a silent input.</param>
    /// <returns>True exactly when the input produces a report.</returns>
    /// <exception cref="ArgumentNullException">The input is null.</exception>
    /// <remarks>Silent inputs contribute no symbol to the reported word.</remarks>
    public bool TryMap(AbstractEvent lowLevelEvent, out AbstractEvent highLevelEvent)
    {
        if (lowLevelEvent == null) throw new ArgumentNullException(nameof(lowLevelEvent));
        return EventMap.TryGetValue(lowLevelEvent, out highLevelEvent);
    }

    /// <summary>Tests whether the reporter erases an input.</summary>
    /// <param name="lowLevelEvent">Input to examine.</param>
    /// <returns>True if the output is the empty word.</returns>
    /// <exception cref="ArgumentNullException">The input is null.</exception>
    /// <remarks>Unlisted inputs are silent even for a custom reporter.</remarks>
    public bool IsSilent(AbstractEvent lowLevelEvent) => !TryMap(lowLevelEvent, out _);

    /// <summary>Extends the reporter by making additional silent inputs report themselves.</summary>
    /// <param name="events">Low-level events to expose.</param>
    /// <returns>A new reporter preserving existing non-silent assignments.</returns>
    /// <exception cref="ArgumentNullException">The sequence is null.</exception>
    /// <exception cref="ArgumentException">A member is null or epsilon.</exception>
    /// <remarks>The original reporter is unchanged.</remarks>
    public ReporterMap WithAdditionalHighLevelEvents(IEnumerable<AbstractEvent> events) =>
        Extend(EventMap.ToDictionary(p => p.Key, p => p.Value), events, nameof(events));

    private static ReporterMap Extend(Dictionary<AbstractEvent, AbstractEvent> reports,
        IEnumerable<AbstractEvent> events, string parameter)
    {
        if (events == null) throw new ArgumentNullException(parameter);
        foreach (var e in events)
        {
            if (e == null || e is Epsilon)
                throw new ArgumentException("The alphabet cannot contain null or epsilon.", parameter);
            reports.TryAdd(e, e);
        }
        return new ReporterMap(reports);
    }
}

/// <summary>Contains the state-output construction and its deterministic reported behavior.</summary>
/// <remarks>See Zhong and Wonham (1990), cited in <see cref="HierarchicalControlAlgorithms"/>.</remarks>
public sealed class VocalizationResult
{
    internal VocalizationResult(DFA vocalizedPlant, ReporterMap reporterMap)
    {
        VocalizedPlant = vocalizedPlant;
        ReporterMap = reporterMap;
        HighLevelPlant = vocalizedPlant.BuildHighLevelPlant(reporterMap);
    }

    /// <summary>Gets the plant with explicit report transitions.</summary>
    /// <remarks>An entry awaiting its report is unmarked.</remarks>
    public DFA VocalizedPlant { get; }

    /// <summary>Gets the deterministic output automaton.</summary>
    /// <remarks>Only the report events remain visible.</remarks>
    public DFA HighLevelPlant { get; }

    /// <summary>Gets the projection onto the inserted outputs.</summary>
    /// <remarks>The original plant events are silent.</remarks>
    public ReporterMap ReporterMap { get; }

    /// <summary>Gets the high-level alphabet.</summary>
    /// <remarks>Each distinct non-silent output appears once.</remarks>
    public IReadOnlyCollection<AbstractEvent> HighLevelAlphabet => ReporterMap.HighLevelAlphabet;
}

/// <summary>Describes a control consistency check and, on failure, a concrete counterexample.</summary>
/// <remarks>Read the silent trace from the boundary state, then observe the triggering output.
/// See Schmidt and Breindl (2008, 2011), cited in <see cref="HierarchicalControlAlgorithms"/>.</remarks>
public sealed class ControlConsistencyResult
{
    internal ControlConsistencyResult(string property, AbstractState boundary = null,
        List<AbstractEvent> trace = null, AbstractEvent trigger = null)
    {
        PropertyName = property;
        ViolatingState = boundary;
        TriggeringHighLevelEvent = trigger;
        SilentTrace = trace == null ? Array.Empty<AbstractEvent>() : trace.AsReadOnly();
        SuggestedEventsToPromote = Array.AsReadOnly(SilentTrace.Where(e => e.IsControllable).Distinct().ToArray());
        BlockingControllableEvent = SuggestedEventsToPromote.FirstOrDefault();
        DiagnosticMessage = IsConsistent ? $"{property} holds." :
            $"{property} fails at {boundary}: silent [{string.Join(", ", SilentTrace)}] enables {trigger}" +
            (property == "LCC" ? " without an uncontrollable silent alternative." : " after a controllable event.");
    }

    /// <summary>Gets whether every boundary passes the check.</summary>
    /// <remarks>On success the witness is empty.</remarks>
    public bool IsConsistent => ViolatingState == null;

    /// <summary>Gets the tested property name.</summary>
    /// <remarks>The name is either OCC or LCC.</remarks>
    public string PropertyName { get; }

    /// <summary>Gets the boundary where the counterexample starts.</summary>
    /// <remarks>Null on success; the boundary is initial or immediately follows a report.</remarks>
    public AbstractState ViolatingState { get; }

    /// <summary>Gets the silent low-level prefix of the counterexample.</summary>
    /// <remarks>The triggering transition is excluded; the list is empty on success.</remarks>
    public IReadOnlyList<AbstractEvent> SilentTrace { get; }

    /// <summary>Gets the uncontrollable output enabled after the trace.</summary>
    /// <remarks>This is the reported label, not necessarily its low-level input; null on success.</remarks>
    public AbstractEvent TriggeringHighLevelEvent { get; }

    /// <summary>Gets the first controllable input on the silent trace.</summary>
    /// <remarks>Null on success; disabling this event interrupts this particular realization.</remarks>
    public AbstractEvent BlockingControllableEvent { get; }

    /// <summary>Gets the distinct controllable inputs on the trace.</summary>
    /// <remarks>These are candidates for alphabet extension, not a minimum repair.</remarks>
    public IReadOnlyCollection<AbstractEvent> SuggestedEventsToPromote { get; }

    /// <summary>Gets a description of the outcome.</summary>
    /// <remarks>Failure messages identify the boundary, trace and output.</remarks>
    public string DiagnosticMessage { get; }
}

/// <summary>Describes a natural abstraction and the properties of its final alphabet.</summary>
/// <remarks>See Feng and Wonham (2010) and Schmidt and Breindl (2011) in <see cref="HierarchicalControlAlgorithms"/>.</remarks>
public sealed class HierarchicalAbstractionResult
{
    internal HierarchicalAbstractionResult(DFA plant, ReporterMap reporter, ReporterMap initial,
        bool observer, bool occ, bool lcc)
    {
        LowLevelPlant = plant;
        HighLevelPlant = plant.BuildHighLevelPlant(reporter);
        ReporterMap = reporter;
        AddedEvents = Array.AsReadOnly(HighLevelAlphabet.Except(initial.HighLevelAlphabet).ToArray());
        SatisfiesObserverProperty = observer;
        SatisfiesOCC = occ;
        SatisfiesLCC = lcc;
    }

    /// <summary>Gets the plant before abstraction.</summary>
    /// <remarks>This is the input to the current level.</remarks>
    public DFA LowLevelPlant { get; }

    /// <summary>Gets the deterministic image of the plant.</summary>
    /// <remarks>Its marked language is the image of the low-level marked language.</remarks>
    public DFA HighLevelPlant { get; }

    /// <summary>Gets the high-level alphabet.</summary>
    /// <remarks>Each distinct non-silent output appears once.</remarks>
    public IReadOnlyCollection<AbstractEvent> HighLevelAlphabet => ReporterMap.HighLevelAlphabet;

    /// <summary>Gets the natural projection used at this level.</summary>
    /// <remarks>The map includes any promoted events.</remarks>
    public ReporterMap ReporterMap { get; }

    /// <summary>Gets whether the projection is an observer.</summary>
    /// <remarks>The check includes marked behavior (Feng and Wonham, 2010).</remarks>
    public bool SatisfiesObserverProperty { get; }

    /// <summary>Gets whether output control consistency holds.</summary>
    /// <remarks>All silent realizations are checked, even when only LCC was requested.</remarks>
    public bool SatisfiesOCC { get; }

    /// <summary>Gets whether local control consistency holds.</summary>
    /// <remarks>This tests for uncontrollable alternatives at each boundary (Schmidt and Breindl, 2011).</remarks>
    public bool SatisfiesLCC { get; }

    /// <summary>Gets the events added to the initial alphabet.</summary>
    /// <remarks>These are original plant events, not verifier labels.</remarks>
    public IReadOnlyCollection<AbstractEvent> AddedEvents { get; }
}

/// <summary>Contains one level of supervision, its refinement and the measured closed-loop properties.</summary>
/// <remarks>See Wong and Wonham (1996, 1998) and Schmidt, Moor and Perk (2008)
/// in <see cref="HierarchicalControlAlgorithms"/>. The checks are independent of the design criterion.</remarks>
public sealed class HierarchicalSynthesisResult
{
    internal HierarchicalSynthesisResult(HierarchicalAbstractionResult abstraction, DFA specification,
        DFA supervisor, DFA refined, DFA closedLoop, bool consistent, bool controllable, bool nonblocking)
    {
        Abstraction = abstraction;
        HighLevelSpecification = specification;
        HighLevelSupervisor = supervisor;
        RefinedLowLevelSupervisor = refined;
        ClosedLoopSystem = closedLoop;
        IsHierarchicallyConsistent = consistent;
        IsControllable = controllable;
        IsNonblocking = nonblocking;
        DiagnosticMessage = $"Observer: {SatisfiesObserverProperty}; OCC: {SatisfiesOCC}; LCC: {SatisfiesLCC}; " +
            $"hierarchically consistent: {consistent}; controllable: {controllable}; nonblocking: {nonblocking}.";
    }

    private HierarchicalAbstractionResult Abstraction { get; }

    /// <summary>Gets the plant before abstraction.</summary>
    /// <remarks>This is the input to the current level.</remarks>
    public DFA LowLevelPlant => Abstraction.LowLevelPlant;

    /// <summary>Gets the deterministic image of the plant.</summary>
    /// <remarks>Its marked language is the image of the low-level marked language.</remarks>
    public DFA HighLevelPlant => Abstraction.HighLevelPlant;

    /// <summary>Gets the high-level alphabet.</summary>
    /// <remarks>Each distinct non-silent output appears once.</remarks>
    public IReadOnlyCollection<AbstractEvent> HighLevelAlphabet => Abstraction.HighLevelAlphabet;

    /// <summary>Gets the natural projection used at this level.</summary>
    /// <remarks>The map includes any promoted events.</remarks>
    public ReporterMap ReporterMap => Abstraction.ReporterMap;

    /// <summary>Gets whether the projection is an observer.</summary>
    /// <remarks>The check includes marked behavior (Feng and Wonham, 2010).</remarks>
    public bool SatisfiesObserverProperty => Abstraction.SatisfiesObserverProperty;

    /// <summary>Gets whether output control consistency holds.</summary>
    /// <remarks>All silent realizations are checked, even when only LCC was requested.</remarks>
    public bool SatisfiesOCC => Abstraction.SatisfiesOCC;

    /// <summary>Gets whether local control consistency holds.</summary>
    /// <remarks>This tests for uncontrollable alternatives at each boundary (Schmidt and Breindl, 2011).</remarks>
    public bool SatisfiesLCC => Abstraction.SatisfiesLCC;

    /// <summary>Gets the requested specification at this level.</summary>
    /// <remarks>Events outside its alphabet do not change its state.</remarks>
    public DFA HighLevelSpecification { get; }

    /// <summary>Gets the effective high-level supervisor.</summary>
    /// <remarks>In a hierarchy this includes restrictions imposed by higher levels.</remarks>
    public DFA HighLevelSupervisor { get; }

    /// <summary>Gets the inverse projection of the supervisor.</summary>
    /// <remarks>Erased plant events act as self-loops.</remarks>
    public DFA RefinedLowLevelSupervisor { get; }

    /// <summary>Gets the plant synchronized with the high-level supervisor.</summary>
    /// <remarks>Only reachable behavior is retained.</remarks>
    public DFA ClosedLoopSystem { get; }

    /// <summary>Gets whether the projected closed loop agrees with the supervisor.</summary>
    /// <remarks>Both generated and marked languages must coincide.</remarks>
    public bool IsHierarchicallyConsistent { get; }

    /// <summary>Gets whether the closed loop is controllable relative to the plant.</summary>
    /// <remarks>This is checked at the low level.</remarks>
    public bool IsControllable { get; }

    /// <summary>Gets whether the closed loop is nonempty and every reachable state can reach a marker.</summary>
    /// <remarks>An empty supervisor is treated as blocking.</remarks>
    public bool IsNonblocking { get; }

    /// <summary>Gets a summary of the abstraction and closed-loop checks.</summary>
    /// <remarks>Each property is reported separately.</remarks>
    public string DiagnosticMessage { get; }
}

/// <summary>Collects the results of synthesis across a hierarchy of natural projections.</summary>
/// <remarks>See Wong and Wonham (1996) and Schmidt, Moor and Perk (2008) in <see cref="HierarchicalControlAlgorithms"/>.</remarks>
public sealed class MultiLevelHierarchicalSynthesisResult
{
    internal MultiLevelHierarchicalSynthesisResult(HierarchicalSynthesisResult[] levels)
    {
        Levels = Array.AsReadOnly(levels);
    }

    /// <summary>Gets the synthesis results from bottom to top.</summary>
    /// <remarks>Each entry represents one abstraction and refinement step.</remarks>
    public IReadOnlyList<HierarchicalSynthesisResult> Levels { get; }

    /// <summary>Gets the supervisor at the highest level.</summary>
    /// <remarks>It controls the coarsest abstraction.</remarks>
    public DFA TopLevelSupervisor => Levels[Levels.Count - 1].HighLevelSupervisor;

    /// <summary>Gets the controlled base plant.</summary>
    /// <remarks>All levels contribute to its behavior.</remarks>
    public DFA BottomLevelClosedLoop => Levels[0].ClosedLoopSystem;

    /// <summary>Gets whether the final base closed loop is nonblocking.</summary>
    /// <remarks>This is measured after all refinements.</remarks>
    public bool IsGloballyNonblocking => Levels[0].IsNonblocking;

    /// <summary>Gets whether the final closed loop is controllable relative to the base plant.</summary>
    /// <remarks>This is not inferred from local checks.</remarks>
    public bool IsGloballyControllable => Levels[0].IsControllable;
}

/// <summary>Constructs hierarchical abstractions, checks their control consistency and refines supervisors.</summary>
/// <remarks>
/// <para>References for state and event reporting, consistency and refinement:</para>
/// <para>H. Zhong and W. M. Wonham, "On the Consistency of Hierarchical Supervision in Discrete-Event Systems",
/// IEEE Transactions on Automatic Control, 35(10), 1125-1134, 1990.</para>
/// <para>K. C. Wong and W. M. Wonham, "Hierarchical Control of Discrete-Event Systems",
/// Discrete Event Dynamic Systems, 6(3), 241-273, 1996.</para>
/// <para>K. C. Wong and W. M. Wonham, "Modular Control and Coordination of Discrete-Event Systems",
/// Discrete Event Dynamic Systems, 8(3), 247-297, 1998.</para>
/// <para>K. Schmidt, T. Moor, and S. Perk, "Nonblocking Hierarchical Control of Decentralized Discrete Event Systems",
/// IEEE Transactions on Automatic Control, 53(10), 2252-2265, 2008.</para>
/// <para>K. Schmidt and C. Breindl, "On Maximal Permissiveness of Hierarchical and Modular Supervisory Control
/// Approaches for Discrete Event Systems", Proc. WODES 2008, pp. 462-467, 2008.</para>
/// <para>K. Schmidt and C. Breindl, "Maximally Permissive Hierarchical Control of Decentralized Discrete Event Systems",
/// IEEE Transactions on Automatic Control, 56(4), 723-737, 2011.</para>
/// <para>L. Feng and W. M. Wonham, "On the Computation of Natural Observers in Discrete-Event Systems",
/// Discrete Event Dynamic Systems, 20(1), 63-102, 2010.</para>
/// </remarks>
public static class HierarchicalControlAlgorithms
{
    /// <summary>Computes the deterministic image of a plant under an event reporter.</summary>
    /// <param name="lowLevelPlant">Plant whose generated and marked languages are to be mapped.</param>
    /// <param name="reporterMap">Assignment of inputs to outputs or silence.</param>
    /// <param name="name">Optional name for the image; defaults to the projection name.</param>
    /// <returns>The reachable high-level automaton over the reporter's output alphabet.</returns>
    /// <exception cref="ArgumentNullException">The plant or reporter is null.</exception>
    /// <remarks>Following the reporting model of Wong and Wonham (1996), a silent edge becomes an
    /// epsilon transition. Subset construction retains all realizations of a shared report. A subset
    /// is marked if any member is marked, including in the initial epsilon closure.</remarks>
    public static DFA BuildHighLevelPlant(this DFA lowLevelPlant, ReporterMap reporterMap, string name = null)
    {
        if (lowLevelPlant == null) throw new ArgumentNullException(nameof(lowLevelPlant));
        if (reporterMap == null) throw new ArgumentNullException(nameof(reporterMap));
        var alphabet = reporterMap.HighLevelAlphabet;
        if (lowLevelPlant.Size == 0)
            return new DFA(Array.Empty<Transition>(), new State("empty"), name ?? $"P({lowLevelPlant.Name})",
                alphabet).CoaccessiblePart;

        var image = reporterMap.IsNaturalProjection
            ? lowLevelPlant.Projection(lowLevelPlant.Events.Except(alphabet))
            : new NondeterministicFiniteAutomaton(lowLevelPlant.Transitions.Select(t =>
                new Transition(t.Origin, reporterMap.TryMap(t.Trigger, out var output) ? output : Epsilon.EpsilonEvent,
                    t.Destination)), lowLevelPlant.InitialState, lowLevelPlant.Name).Determinize;

        // Determinization emits only reachable labels. Disabled labels must still synchronize.
        if (name == null && image.Events.Count() == alphabet.Count) return image;
        return new DFA(image.Transitions, image.InitialState, name ?? image.Name, alphabet);
    }

    /// <summary>Inserts a report after each transition entering a vocal state.</summary>
    /// <param name="lowLevelPlant">Plant whose states carry outputs.</param>
    /// <param name="stateOutputs">State-to-report assignments. Missing, null and epsilon outputs are silent.</param>
    /// <param name="name">Optional name for the plant with explicit output transitions.</param>
    /// <returns>The expanded plant, its output projection and its deterministic high-level image.</returns>
    /// <exception cref="ArgumentNullException">The plant or output dictionary is null.</exception>
    /// <exception cref="ArgumentException">The plant has no initial state, a key is not a plant state,
    /// or a report is also a plant input.</exception>
    /// <remarks>In the state reporter of Zhong and Wonham (1990), an output follows a move.
    /// Initialization itself emits nothing; re-entry to the initial state can emit a report.
    /// Only the original state after the compulsory output retains the original marking.</remarks>
    public static VocalizationResult VocalizeByStates(this DFA lowLevelPlant,
        IDictionary<AbstractState, AbstractEvent> stateOutputs, string name = null)
    {
        if (lowLevelPlant == null) throw new ArgumentNullException(nameof(lowLevelPlant));
        if (stateOutputs == null) throw new ArgumentNullException(nameof(stateOutputs));
        if (lowLevelPlant.Size == 0) throw new ArgumentException("An initial state is required.", nameof(lowLevelPlant));

        var states = new HashSet<AbstractState>(lowLevelPlant.States);
        var inputs = new HashSet<AbstractEvent>(lowLevelPlant.Events);
        var outputs = new Dictionary<AbstractState, AbstractEvent>();
        foreach (var pair in stateOutputs)
        {
            if (!states.Contains(pair.Key))
                throw new ArgumentException("An output refers to an unknown state.", nameof(stateOutputs));
            if (pair.Value == null || pair.Value is Epsilon) continue;
            if (inputs.Contains(pair.Value))
                throw new ArgumentException("Report events must be distinct from plant inputs.", nameof(stateOutputs));
            outputs.Add(pair.Key, pair.Value);
        }

        var entries = new Dictionary<AbstractState, AbstractState>();
        var transitions = new List<Transition>();
        int id = 0;
        foreach (var edge in lowLevelPlant.Transitions)
        {
            if (!outputs.TryGetValue(edge.Destination, out var output))
            {
                transitions.Add(edge);
                continue;
            }
            if (!entries.TryGetValue(edge.Destination, out var entry))
            {
                do { entry = new State($"pending#{id++}"); } while (!states.Add(entry));
                entries.Add(edge.Destination, entry);
                transitions.Add(new Transition(entry, output, edge.Destination));
            }
            transitions.Add(new Transition(edge.Origin, edge.Trigger, entry));
        }
        var vocalized = new DFA(transitions, lowLevelPlant.InitialState, name ?? $"V({lowLevelPlant.Name})",
            inputs.Concat(outputs.Values));
        return new VocalizationResult(vocalized, ReporterMap.NaturalProjection(outputs.Values));
    }

    /// <summary>Checks output control consistency (OCC) for a natural projection.</summary>
    /// <param name="lowLevelPlant">Plant to examine.</param>
    /// <param name="highLevelEvents">Events retained by the projection.</param>
    /// <returns>The OCC decision and a silent counterexample on failure.</returns>
    /// <exception cref="ArgumentNullException">The plant or alphabet is null.</exception>
    /// <exception cref="ArgumentException">An alphabet member is null or epsilon.</exception>
    /// <remarks>No silent path to an uncontrollable report may contain a controllable event.
    /// See Zhong and Wonham (1990) and Schmidt and Breindl (2008).</remarks>
    public static ControlConsistencyResult VerifyOutputControlConsistency(this DFA lowLevelPlant,
        IEnumerable<AbstractEvent> highLevelEvents) =>
        lowLevelPlant.VerifyOutputControlConsistency(ReporterMap.NaturalProjection(highLevelEvents));

    /// <summary>Checks output control consistency (OCC) for a general event reporter.</summary>
    /// <param name="lowLevelPlant">Plant to examine from the initial state and each target of a reported transition.</param>
    /// <param name="reporterMap">Reporter defining silent inputs and output controllability.</param>
    /// <returns>The OCC decision, with a boundary, silent path and uncontrollable report on failure.</returns>
    /// <exception cref="ArgumentNullException">The plant or reporter is null.</exception>
    /// <remarks>A controllable silent cycle counts even if an uncontrollable alternative exists.
    /// See Zhong and Wonham (1990) and Schmidt and Breindl (2008).</remarks>
    public static ControlConsistencyResult VerifyOutputControlConsistency(this DFA lowLevelPlant,
        ReporterMap reporterMap) => Verify(lowLevelPlant, reporterMap, local: false);

    /// <summary>Enlarges a natural projection until output control consistency holds.</summary>
    /// <param name="lowLevelPlant">Plant whose OCC violations are to be eliminated.</param>
    /// <param name="highLevelEvents">Initial events to retain.</param>
    /// <returns>A read-only superset of the initial alphabet satisfying OCC.</returns>
    /// <exception cref="ArgumentNullException">The plant or alphabet is null.</exception>
    /// <exception cref="ArgumentException">An alphabet member is null or epsilon.</exception>
    /// <remarks>Each failed check promotes the controllable events of its witness and creates new
    /// boundaries. The result need not be minimal. See Zhong and Wonham (1990) and Schmidt and Breindl (2008).</remarks>
    public static IReadOnlyCollection<AbstractEvent> EnforceOutputControlConsistency(this DFA lowLevelPlant,
        IEnumerable<AbstractEvent> highLevelEvents) =>
        Enforce(lowLevelPlant, ReporterMap.NaturalProjection(highLevelEvents), local: false).HighLevelAlphabet;

    /// <summary>Checks local control consistency (LCC) for a natural projection.</summary>
    /// <param name="lowLevelPlant">Plant to examine.</param>
    /// <param name="highLevelEvents">Events retained by the projection.</param>
    /// <returns>The LCC decision and a silent counterexample on failure.</returns>
    /// <exception cref="ArgumentNullException">The plant or alphabet is null.</exception>
    /// <exception cref="ArgumentException">An alphabet member is null or epsilon.</exception>
    /// <remarks>Each possible uncontrollable report must have an uncontrollable silent realization.
    /// See Schmidt and Breindl (2008, 2011).</remarks>
    public static ControlConsistencyResult VerifyLocalControlConsistency(this DFA lowLevelPlant,
        IEnumerable<AbstractEvent> highLevelEvents) =>
        lowLevelPlant.VerifyLocalControlConsistency(ReporterMap.NaturalProjection(highLevelEvents));

    /// <summary>Checks local control consistency (LCC) for a general event reporter.</summary>
    /// <param name="lowLevelPlant">Plant to examine from the initial state and each target of a reported transition.</param>
    /// <param name="reporterMap">Reporter defining silent inputs and output controllability.</param>
    /// <returns>The LCC decision, with a boundary, silent path and uncontrollable report on failure.</returns>
    /// <exception cref="ArgumentNullException">The plant or reporter is null.</exception>
    /// <remarks>Alternatives must start at the same boundary and produce the same output, but may end
    /// at different states or use different inputs.
    /// See Schmidt and Breindl (2008, 2011).</remarks>
    public static ControlConsistencyResult VerifyLocalControlConsistency(this DFA lowLevelPlant,
        ReporterMap reporterMap) => Verify(lowLevelPlant, reporterMap, local: true);

    /// <summary>Enlarges a natural projection until local control consistency holds.</summary>
    /// <param name="lowLevelPlant">Plant whose LCC violations are to be eliminated.</param>
    /// <param name="highLevelEvents">Initial events to retain.</param>
    /// <returns>A read-only superset of the initial alphabet satisfying LCC.</returns>
    /// <exception cref="ArgumentNullException">The plant or alphabet is null.</exception>
    /// <exception cref="ArgumentException">An alphabet member is null or epsilon.</exception>
    /// <remarks>Each failed check promotes the controllable events of its witness and creates new
    /// boundaries. The result need not be minimal. See Schmidt and Breindl (2008, 2011).</remarks>
    public static IReadOnlyCollection<AbstractEvent> EnforceLocalControlConsistency(this DFA lowLevelPlant,
        IEnumerable<AbstractEvent> highLevelEvents) =>
        Enforce(lowLevelPlant, ReporterMap.NaturalProjection(highLevelEvents), local: true).HighLevelAlphabet;

    private static ReporterMap Enforce(DFA plant, ReporterMap reporter, bool local)
    {
        while (true)
        {
            var result = Verify(plant, reporter, local);
            if (result.IsConsistent) return reporter;
            reporter = reporter.WithAdditionalHighLevelEvents(result.SuggestedEventsToPromote);
        }
    }

    private static ControlConsistencyResult Verify(DFA lowLevelPlant, ReporterMap reporterMap, bool local)
    {
        if (lowLevelPlant == null) throw new ArgumentNullException(nameof(lowLevelPlant));
        if (reporterMap == null) throw new ArgumentNullException(nameof(reporterMap));
        string property = local ? "LCC" : "OCC";
        if (lowLevelPlant.Size == 0) return new ControlConsistencyResult(property);

        var edges = lowLevelPlant.Transitions.ToLookup(t => t.Origin);
        var boundaries = edges.SelectMany(group => group).Where(t => !reporterMap.IsSilent(t.Trigger))
            .Select(t => t.Destination).Prepend(lowLevelPlant.InitialState).Distinct();

        // OCC is a multi-source search. LCC alternatives must belong to the same boundary.
        if (!local) return Search(boundaries) ?? new ControlConsistencyResult(property);
        foreach (var boundary in boundaries)
        {
            var failure = Search(new[] { boundary });
            if (failure != null) return failure;
        }
        return new ControlConsistencyResult(property);

        ControlConsistencyResult Search(IEnumerable<AbstractState> starts)
        {
            // Reaching the same state with and without a controllable input gives different witnesses.
            var queue = new Queue<(AbstractState State, bool Controlled)>();
            var parents = new Dictionary<(AbstractState, bool), (AbstractState State, bool Controlled, AbstractEvent Input)>();
            foreach (var start in starts)
            {
                parents.Add((start, false), default);
                queue.Enqueue((start, false));
            }

            ControlConsistencyResult Failure(AbstractState state, AbstractEvent output)
            {
                var trace = new List<AbstractEvent>();
                var controlled = true;
                while (parents[(state, controlled)].Input != null)
                {
                    var parent = parents[(state, controlled)];
                    trace.Add(parent.Input);
                    state = parent.State;
                    controlled = parent.Controlled;
                }
                trace.Reverse();
                return new ControlConsistencyResult(property, state, trace, output);
            }

            var alternatives = new HashSet<AbstractEvent>();
            var candidates = new Dictionary<AbstractEvent, AbstractState>();
            while (queue.Count > 0)
            {
                var (state, controlled) = queue.Dequeue();
                foreach (var edge in edges[state])
                {
                    if (!reporterMap.TryMap(edge.Trigger, out var output))
                    {
                        var next = (edge.Destination, controlled || edge.Trigger.IsControllable);
                        if (parents.TryAdd(next, (state, controlled, edge.Trigger))) queue.Enqueue(next);
                    }
                    else if (!output.IsControllable)
                    {
                        if (!controlled) alternatives.Add(output);
                        else if (!local) return Failure(state, output);
                        else candidates.TryAdd(output, state);
                    }
                }
            }
            // An uncontrollable alternative can be longer than the first controllable realization.
            foreach (var pair in candidates)
                if (!alternatives.Contains(pair.Key)) return Failure(pair.Value, pair.Key);
            return null;
        }
    }

    /// <summary>Finds an observer alphabet satisfying the selected control consistency condition.</summary>
    /// <param name="lowLevelPlant">Plant to abstract.</param>
    /// <param name="initialHighLevelEvents">Plant events that must remain observable.</param>
    /// <param name="criterion">Control condition to enforce alongside the observer property.</param>
    /// <returns>The final projection, its deterministic image and the results of all three checks.</returns>
    /// <exception cref="ArgumentNullException">The plant or alphabet is null.</exception>
    /// <exception cref="ArgumentException">An alphabet member is null, epsilon or not a plant event.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The criterion is undefined.</exception>
    /// <remarks>Refinements from the observer search of Feng and Wonham (2010) and control consistency
    /// checks of Schmidt and Breindl (2008, 2011) are rechecked together. Each failed iteration adds
    /// a plant event, so the process terminates even when one refinement invalidates the other property.</remarks>
    public static HierarchicalAbstractionResult ComputeConsistentAbstraction(this DFA lowLevelPlant,
        IEnumerable<AbstractEvent> initialHighLevelEvents,
        HierarchicalConsistencyCriterion criterion = HierarchicalConsistencyCriterion.LocalControlConsistency) =>
        Abstract(lowLevelPlant, initialHighLevelEvents, criterion, true);

    private static HierarchicalAbstractionResult Abstract(DFA lowLevelPlant,
        IEnumerable<AbstractEvent> initialHighLevelEvents, HierarchicalConsistencyCriterion criterion, bool enforce)
    {
        if (lowLevelPlant == null) throw new ArgumentNullException(nameof(lowLevelPlant));
        if (initialHighLevelEvents == null) throw new ArgumentNullException(nameof(initialHighLevelEvents));
        if (criterion != HierarchicalConsistencyCriterion.LocalControlConsistency &&
            criterion != HierarchicalConsistencyCriterion.OutputControlConsistency)
            throw new ArgumentOutOfRangeException(nameof(criterion));

        var initial = ReporterMap.NaturalProjection(initialHighLevelEvents);
        if (initial.HighLevelAlphabet.Except(lowLevelPlant.Events).Any())
            throw new ArgumentException("Only plant events can be retained.", nameof(initialHighLevelEvents));
        var reporter = initial;
        bool local = criterion == HierarchicalConsistencyCriterion.LocalControlConsistency;
        while (true)
        {
            var alphabet = reporter.HighLevelAlphabet.ToArray();
            // The SCC verifier requires an incident edge or marking at the initial state.
            bool observer = lowLevelPlant.Size == 0 || !lowLevelPlant.EnabledEvents(lowLevelPlant.InitialState).Any()
                || lowLevelPlant.ObserverPropertyVerify(alphabet, out _);
            if (enforce && !observer)
            {
                var verifier = lowLevelPlant.ObserverPropertySearch(alphabet);
                reporter = PromoteObserverEvents(lowLevelPlant, reporter, verifier);
            }

            var next = enforce ? Enforce(lowLevelPlant, reporter, local) : reporter;
            if (next.HighLevelAlphabet.Count != alphabet.Length)
            {
                reporter = next;
                continue;
            }

            bool occ = lowLevelPlant.VerifyOutputControlConsistency(reporter).IsConsistent;
            bool lcc = occ || lowLevelPlant.VerifyLocalControlConsistency(reporter).IsConsistent;
            return new HierarchicalAbstractionResult(lowLevelPlant, reporter, initial, observer, occ, lcc);
        }
    }

    private static ReporterMap PromoteObserverEvents(DFA plant, ReporterMap reporter,
        NondeterministicFiniteAutomaton verifier)
    {
        // ObserverPropertySearch splits individual transitions, returning a verifier rather than
        // a new alphabet. Lift each fresh "{input}'_{k}" back to its whole original event class.
        var split = new HashSet<(string, Controllability)>();
        foreach (var label in verifier.Events.Except(plant.Events).OfType<Event>())
        {
            int separator = label.Alias.LastIndexOf("'_", StringComparison.Ordinal);
            if (separator >= 0) split.Add((label.Alias.Substring(0, separator), label.Controllability));
        }
        var hidden = plant.Events.Where(reporter.IsSilent).ToArray();
        var promotions = hidden.Where(e => split.Contains((e.ToString(), e.Controllability))).ToArray();
        // A different verifier naming scheme must not prevent progress.
        return reporter.WithAdditionalHighLevelEvents(promotions.Length == 0 ? hidden : promotions);
    }

    /// <summary>Synthesizes a nonblocking high-level supervisor and checks its low-level realization.</summary>
    /// <param name="lowLevelPlant">Plant to control.</param>
    /// <param name="highLevelSpecification">Specification over a subset of the resulting high-level alphabet.</param>
    /// <param name="highLevelEvents">Initial observable plant events.</param>
    /// <param name="criterion">Control consistency condition used when refining the alphabet.</param>
    /// <param name="enforceConsistency">True to extend the alphabet; false to measure the given projection as is.</param>
    /// <returns>The abstraction, supervisor, inverse projection, closed loop and verification results.</returns>
    /// <exception cref="ArgumentNullException">The plant, specification or alphabet is null.</exception>
    /// <exception cref="ArgumentException">An alphabet member is null, epsilon or absent from the plant,
    /// or a specification event is absent from the final alphabet.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The criterion is undefined.</exception>
    /// <remarks>See Wong and Wonham (1996) and Schmidt, Moor and Perk (2008). Hierarchical consistency
    /// is measured by equality of both projected closed-loop languages with the supervisor languages;
    /// it is not inferred from the sufficient abstraction conditions.</remarks>
    public static HierarchicalSynthesisResult SynthesizeHierarchicalSupervisor(DFA lowLevelPlant,
        DFA highLevelSpecification, IEnumerable<AbstractEvent> highLevelEvents,
        HierarchicalConsistencyCriterion criterion = HierarchicalConsistencyCriterion.LocalControlConsistency,
        bool enforceConsistency = true)
    {
        if (highLevelSpecification == null) throw new ArgumentNullException(nameof(highLevelSpecification));
        if (highLevelEvents == null) throw new ArgumentNullException(nameof(highLevelEvents));
        var abstraction = Abstract(lowLevelPlant, highLevelEvents, criterion, enforceConsistency);
        var supervisor = Synthesize(abstraction, highLevelSpecification);
        return Refine(abstraction, highLevelSpecification, supervisor);
    }

    private static DFA Synthesize(HierarchicalAbstractionResult abstraction, DFA highLevelSpecification)
    {
        if (highLevelSpecification.Events.Except(abstraction.HighLevelAlphabet).Any())
            throw new ArgumentException("The specification must use only reported events.", nameof(highLevelSpecification));
        return DFA.MonolithicSupervisor(new[] { abstraction.HighLevelPlant }, new[] { highLevelSpecification });
    }

    private static HierarchicalSynthesisResult Refine(HierarchicalAbstractionResult abstraction,
        DFA specification, DFA supervisor)
    {
        var plant = abstraction.LowLevelPlant;
        var refined = supervisor.InverseProjection(plant.Events);
        var closedLoop = plant.ParallelCompositionWith(supervisor);
        var projected = closedLoop.BuildHighLevelPlant(abstraction.ReporterMap);
        bool consistent = projected.IsGeneratedLanguageEquivalent(supervisor)
            && projected.IsMarkedLanguageEquivalent(supervisor);
        return new HierarchicalSynthesisResult(abstraction, specification, supervisor, refined, closedLoop,
            consistent, closedLoop.IsControllable(plant), !closedLoop.FindConflictWitness(out _));
    }

    /// <summary>Synthesizes successive abstraction levels and propagates their restrictions to the base plant.</summary>
    /// <param name="basePlant">Plant at level zero.</param>
    /// <param name="levelAlphabets">One initial projection alphabet per step, ordered from bottom to top.</param>
    /// <param name="levelSpecifications">One specification per step, in the same order.</param>
    /// <param name="criterion">Control condition required at every step.</param>
    /// <returns>All refined levels and the global properties of the controlled base plant.</returns>
    /// <exception cref="ArgumentNullException">A required argument or a list entry is null.</exception>
    /// <exception cref="ArgumentException">The lists are empty or differ in length, an alphabet contains
    /// null, epsilon or an event unavailable at that level, or a specification uses an unreported event.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The criterion is undefined.</exception>
    /// <remarks>Following the hierarchical and modular design principles of Wong and Wonham (1996, 1998)
    /// and Schmidt and Breindl (2011), each upward step abstracts the preceding supervised behavior.
    /// On descent the upper closed loop is therefore already restricted by the lower specification
    /// and serves directly as the effective supervisor of the next lower plant.</remarks>
    public static MultiLevelHierarchicalSynthesisResult SynthesizeMultiLevelHierarchicalSupervisor(
        DFA basePlant, IReadOnlyList<IEnumerable<AbstractEvent>> levelAlphabets,
        IReadOnlyList<DFA> levelSpecifications,
        HierarchicalConsistencyCriterion criterion = HierarchicalConsistencyCriterion.LocalControlConsistency)
    {
        if (basePlant == null) throw new ArgumentNullException(nameof(basePlant));
        if (levelAlphabets == null) throw new ArgumentNullException(nameof(levelAlphabets));
        if (levelSpecifications == null) throw new ArgumentNullException(nameof(levelSpecifications));
        if (levelAlphabets.Count == 0 || levelAlphabets.Count != levelSpecifications.Count)
            throw new ArgumentException("Specify one alphabet and one specification for each of at least one level.");
        if (levelAlphabets.Any(a => a == null)) throw new ArgumentNullException(nameof(levelAlphabets));
        if (levelSpecifications.Any(s => s == null)) throw new ArgumentNullException(nameof(levelSpecifications));

        var abstractions = new HierarchicalAbstractionResult[levelAlphabets.Count];
        var current = basePlant;
        for (int i = 0; i < abstractions.Length; i++)
        {
            abstractions[i] = current.ComputeConsistentAbstraction(levelAlphabets[i], criterion);
            current = Synthesize(abstractions[i], levelSpecifications[i]);
        }

        var levels = new HierarchicalSynthesisResult[abstractions.Length];
        for (int i = levels.Length - 1; i >= 0; i--)
        {
            levels[i] = Refine(abstractions[i], levelSpecifications[i], current);
            current = levels[i].ClosedLoopSystem;
        }
        return new MultiLevelHierarchicalSynthesisResult(levels);
    }
}
