using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>Defines a command-pair interface between a parent and a child module.</summary>
/// <remarks>
/// Event identity includes controllability. The alphabets are copied; the automaton is retained by reference.
/// See Leduc et al., Part I, Definition 3, cited in <see cref="InterfaceHierarchicalControlAlgorithms"/>.
/// </remarks>
public sealed class InterfaceSpecification
{
    /// <summary>Declares the two directions of an interface, using the automaton's name.</summary>
    /// <param name="automaton">The interface automaton.</param>
    /// <param name="requestEvents">Commands sent by the parent.</param>
    /// <param name="answerEvents">Responses sent by the child.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The event sets overlap or contain a null event.</exception>
    /// <remarks>Use the four-argument constructor to supply a separate diagnostic name.</remarks>
    public InterfaceSpecification(DFA automaton, IEnumerable<AbstractEvent> requestEvents,
        IEnumerable<AbstractEvent> answerEvents)
        : this(automaton, requestEvents, answerEvents, automaton?.Name ?? "Interface") { }

    /// <summary>Declares a named request/answer protocol.</summary>
    /// <param name="automaton">The interface automaton.</param>
    /// <param name="requestEvents">Commands sent by the parent.</param>
    /// <param name="answerEvents">Responses sent by the child.</param>
    /// <param name="name">The diagnostic name of this interface.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The event sets overlap or contain a null event.</exception>
    /// <remarks>Empty sets and behavioral defects are reported by
    /// <see cref="InterfaceHierarchicalControlAlgorithms.ValidateInterfaceStructure"/>.</remarks>
    public InterfaceSpecification(DFA automaton, IEnumerable<AbstractEvent> requestEvents,
        IEnumerable<AbstractEvent> answerEvents, string name)
    {
        Automaton = automaton ?? throw new ArgumentNullException(nameof(automaton));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        if (requestEvents == null) throw new ArgumentNullException(nameof(requestEvents));
        if (answerEvents == null) throw new ArgumentNullException(nameof(answerEvents));
        var requests = requestEvents.Distinct().ToArray();
        var answers = answerEvents.Distinct().ToArray();
        if (requests.Contains(null)) throw new ArgumentException("Null request.", nameof(requestEvents));
        if (answers.Contains(null)) throw new ArgumentException("Null answer.", nameof(answerEvents));
        if (requests.Intersect(answers).Any())
            throw new ArgumentException("Requests and answers must be disjoint.", nameof(answerEvents));
        RequestEvents = Array.AsReadOnly(requests);
        AnswerEvents = Array.AsReadOnly(answers);
        InterfaceEvents = Array.AsReadOnly(requests.Concat(answers).ToArray());
    }

    /// <summary>Gets the automaton defining permitted exchanges.</summary>
    /// <remarks>Its initial and completed command states must be marked.</remarks>
    public DFA Automaton { get; }

    /// <summary>Gets the request alphabet.</summary>
    /// <remarks>The child must accept requests offered by the interface.</remarks>
    public IReadOnlyCollection<AbstractEvent> RequestEvents { get; }

    /// <summary>Gets the answer alphabet.</summary>
    /// <remarks>The parent must accept answers offered by the interface.</remarks>
    public IReadOnlyCollection<AbstractEvent> AnswerEvents { get; }

    /// <summary>Gets the union of both alphabets.</summary>
    /// <remarks>Events outside this set are private with respect to this link.</remarks>
    public IReadOnlyCollection<AbstractEvent> InterfaceEvents { get; }

    /// <summary>Gets the diagnostic interface name.</summary>
    /// <remarks>Names need not be unique; links are identified by instance.</remarks>
    public string Name { get; }
}

/// <summary>Reports one local HISC obligation and, when possible, a witness to failure.</summary>
/// <remarks>Point labels follow the API grouping of the conditions of Leduc et al., Part I,
/// documented in <see cref="InterfaceHierarchicalControlAlgorithms"/>.</remarks>
public sealed class InterfaceConsistencyPointReport
{
    internal InterfaceConsistencyPointReport(string point, bool passed, string message, List<AbstractEvent> trace = null)
    {
        PointName = point;
        Passed = passed;
        DiagnosticMessage = message;
        CounterexampleTrace = trace == null ? Array.Empty<AbstractEvent>() : trace.AsReadOnly();
    }

    /// <summary>Gets the name of the checked condition.</summary>
    /// <remarks>Use this label to distinguish failures on the same trace.</remarks>
    public string PointName { get; }

    /// <summary>Gets whether this obligation was satisfied.</summary>
    /// <remarks>A failure is accompanied by a diagnostic.</remarks>
    public bool Passed { get; }

    /// <summary>Gets the witness in execution order.</summary>
    /// <remarks>For a disabled event the final symbol is the attempted extension. An empty trace denotes success, an initial-state failure or a defect without a reachable witness.</remarks>
    public IReadOnlyList<AbstractEvent> CounterexampleTrace { get; }

    /// <summary>Gets the explanation of this verdict.</summary>
    /// <remarks>For a missing continuation the message identifies the unfulfilled obligation.</remarks>
    public string DiagnosticMessage { get; }
}

/// <summary>Collects interface and level-wise verdicts for a local check or a synthesized link.</summary>
/// <remarks>Interface obligations and level properties are separate, as in Leduc et al., Parts I and II.
/// See <see cref="InterfaceHierarchicalControlAlgorithms"/> for references.</remarks>
public sealed class InterfaceConsistencyResult
{
    internal InterfaceConsistencyResult(string name, IEnumerable<InterfaceConsistencyPointReport> structures,
        IEnumerable<InterfaceConsistencyPointReport> behavior, IEnumerable<InterfaceConsistencyPointReport> controls,
        IEnumerable<InterfaceConsistencyPointReport> nonblocking)
    {
        var points = structures.ToList();
        IsCommandPairValid = points.All(p => p.Passed);
        points.AddRange(behavior);
        IsInterfaceConsistent = points.All(p => p.Passed);
        var control = controls.ToArray();
        var marking = nonblocking.ToArray();
        IsLevelWiseControllable = control.All(p => p.Passed);
        IsLevelWiseNonblocking = marking.All(p => p.Passed);
        points.AddRange(control);
        points.AddRange(marking);
        Points = points.AsReadOnly();
        Violations = points.FindAll(p => !p.Passed).AsReadOnly();
        DiagnosticSummary = name + ": " + (Violations.Count == 0 ? "All checks passed." :
            string.Join("; ", Violations.Select(p => $"{p.PointName}: {p.DiagnosticMessage}")));
    }

    /// <summary>Gets whether structure and directional interface obligations passed.</summary>
    /// <remarks>Level-wise controllability and nonblocking are reported separately.</remarks>
    public bool IsInterfaceConsistent { get; }

    /// <summary>Gets whether all checked protocols have command-pair structure.</summary>
    /// <remarks>This verdict depends only on the interfaces.</remarks>
    public bool IsCommandPairValid { get; }

    /// <summary>Gets whether every checked level passed controllability.</summary>
    /// <remarks>For a synthesized link this includes both endpoints.</remarks>
    public bool IsLevelWiseControllable { get; }

    /// <summary>Gets whether all checked local closed loops are nonblocking.</summary>
    /// <remarks>An empty closed loop fails this check.</remarks>
    public bool IsLevelWiseNonblocking { get; }

    /// <summary>Gets all individual reports.</summary>
    /// <remarks>Structural and behavioral checks precede the level-wise checks.</remarks>
    public IReadOnlyList<InterfaceConsistencyPointReport> Points { get; }

    /// <summary>Gets the failed reports.</summary>
    /// <remarks>Their order matches the complete report list.</remarks>
    public IReadOnlyList<InterfaceConsistencyPointReport> Violations { get; }

    /// <summary>Gets a summary of the local checks.</summary>
    /// <remarks>The summary names the checked subsystem or interface.</remarks>
    public string DiagnosticSummary { get; }
}

/// <summary>Describes one independently synthesized child in a two-level hierarchy.</summary>
/// <remarks>See the parallel architecture of Leduc et al., Part II, cited in
/// <see cref="InterfaceHierarchicalControlAlgorithms"/>.</remarks>
public sealed class LowLevelSubsystemSpec
{
    /// <summary>Associates a workstation with its requirements and parent interface.</summary>
    /// <param name="name">The workstation name.</param>
    /// <param name="plant">The local plant.</param>
    /// <param name="specification">The local control requirements.</param>
    /// <param name="interfaceSpec">The protocol shared with the coordinator.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>Alphabet separation is checked when the full hierarchy is supplied.</remarks>
    public LowLevelSubsystemSpec(string name, DFA plant, DFA specification, InterfaceSpecification interfaceSpec)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Plant = plant ?? throw new ArgumentNullException(nameof(plant));
        Specification = specification ?? throw new ArgumentNullException(nameof(specification));
        Interface = interfaceSpec ?? throw new ArgumentNullException(nameof(interfaceSpec));
    }

    /// <summary>Gets the subsystem name.</summary>
    /// <remarks>Used to identify the child in diagnostics.</remarks>
    public string Name { get; }

    /// <summary>Gets the local plant.</summary>
    /// <remarks>It is composed only with this child's protocol and requirements.</remarks>
    public DFA Plant { get; }

    /// <summary>Gets the local specification.</summary>
    /// <remarks>It may constrain private and interface events.</remarks>
    public DFA Specification { get; }

    /// <summary>Gets the protocol shared with the parent.</summary>
    /// <remarks>Its alphabet must be disjoint from those of sibling interfaces.</remarks>
    public InterfaceSpecification Interface { get; }
}

/// <summary>Describes a module in a rooted hierarchy of arbitrary depth.</summary>
/// <remarks>Use the same interface instance at both ends of each link, following the tree architecture of
/// Hill et al. (2010), cited in <see cref="InterfaceHierarchicalControlAlgorithms"/>.</remarks>
public sealed class MultiLevelHiscLevelSpec
{
    /// <summary>Defines one module and the interfaces incident on it.</summary>
    /// <param name="levelName">The module name for diagnostics.</param>
    /// <param name="plant">The module's plant.</param>
    /// <param name="specification">The module's specification.</param>
    /// <param name="upperInterface">The parent protocol, or null at the root.</param>
    /// <param name="lowerInterfaces">Child protocols, or null for no children.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">A child protocol is null.</exception>
    /// <remarks>The collection of child protocols is copied in enumeration order.</remarks>
    public MultiLevelHiscLevelSpec(string levelName, DFA plant, DFA specification,
        InterfaceSpecification upperInterface = null, IEnumerable<InterfaceSpecification> lowerInterfaces = null)
    {
        LevelName = levelName ?? throw new ArgumentNullException(nameof(levelName));
        Plant = plant ?? throw new ArgumentNullException(nameof(plant));
        Specification = specification ?? throw new ArgumentNullException(nameof(specification));
        UpperInterface = upperInterface;
        var children = lowerInterfaces?.ToArray() ?? Array.Empty<InterfaceSpecification>();
        if (children.Contains(null)) throw new ArgumentException("Null child interface.", nameof(lowerInterfaces));
        LowerInterfaces = Array.AsReadOnly(children);
    }

    /// <summary>Gets the module name.</summary>
    /// <remarks>This label identifies the local level-wise checks.</remarks>
    public string LevelName { get; }

    /// <summary>Gets the local plant.</summary>
    /// <remarks>Only adjacent protocols are included in synthesis.</remarks>
    public DFA Plant { get; }

    /// <summary>Gets the local requirements.</summary>
    /// <remarks>These constrain the module's own closed loop.</remarks>
    public DFA Specification { get; }

    /// <summary>Gets the parent protocol.</summary>
    /// <remarks>Only the root has a null parent protocol.</remarks>
    public InterfaceSpecification UpperInterface { get; }

    /// <summary>Gets the child protocols.</summary>
    /// <remarks>The collection is empty at a leaf.</remarks>
    public IReadOnlyList<InterfaceSpecification> LowerInterfaces { get; }
}

/// <summary>Contains the supervisors and verification results for an entire interface tree.</summary>
/// <remarks>Validity is a local certificate in the sense of Hill et al. (2010);
/// see <see cref="InterfaceHierarchicalControlAlgorithms"/>.</remarks>
public sealed class MultiLevelHiscResult
{
    internal MultiLevelHiscResult(DFA[] supervisors, List<InterfaceConsistencyResult> links,
        InterfaceConsistencyPointReport[] controls, InterfaceConsistencyPointReport[] nonblocking)
    {
        LevelSupervisors = Array.AsReadOnly(supervisors);
        InterfaceConsistencyResults = links.AsReadOnly();
        Controls = controls;
        Nonblocking = nonblocking;
        AllLevelsControllable = controls.All(p => p.Passed);
        AllLevelsNonblocking = nonblocking.All(p => p.Passed);
        AllInterfacesConsistent = links.All(r => r.IsInterfaceConsistent);
        DiagnosticSummary = IsGloballyValid ? "All HISC checks passed." : string.Join("; ",
            links.Where(r => !r.IsInterfaceConsistent).Select(r => r.DiagnosticSummary)
                .Concat(controls.Concat(nonblocking).Where(p => !p.Passed).Select(p => p.DiagnosticMessage)).Distinct());
    }

    internal InterfaceConsistencyPointReport[] Controls { get; }
    internal InterfaceConsistencyPointReport[] Nonblocking { get; }

    /// <summary>Gets one supervisor per module.</summary>
    /// <remarks>The order matches the supplied modules, independent of tree depth.</remarks>
    public IReadOnlyList<DFA> LevelSupervisors { get; }

    /// <summary>Gets one report per link.</summary>
    /// <remarks>Reports follow the input order of non-root modules and cover both endpoints.</remarks>
    public IReadOnlyList<InterfaceConsistencyResult> InterfaceConsistencyResults { get; }

    /// <summary>Gets whether every local control check passed.</summary>
    /// <remarks>This includes intermediate modules.</remarks>
    public bool AllLevelsControllable { get; }

    /// <summary>Gets whether every module can complete from every reachable state.</summary>
    /// <remarks>Joint marking includes all neighboring protocols.</remarks>
    public bool AllLevelsNonblocking { get; }

    /// <summary>Gets whether every link satisfies the interface conditions.</summary>
    /// <remarks>The root alone has no link obligations.</remarks>
    public bool AllInterfacesConsistent { get; }

    /// <summary>Gets whether all interface and level-wise conditions hold.</summary>
    /// <remarks>No flat product is built to compute this sufficient certificate.</remarks>
    public bool IsGloballyValid => AllLevelsControllable && AllLevelsNonblocking && AllInterfacesConsistent;

    /// <summary>Gets a summary of the hierarchy checks.</summary>
    /// <remarks>Failures identify the affected modules or links.</remarks>
    public string DiagnosticSummary { get; }
}

/// <summary>Contains the independently synthesized coordinator and workstation supervisors.</summary>
/// <remarks>Based on Leduc et al., Parts I and II, cited in
/// <see cref="InterfaceHierarchicalControlAlgorithms"/>. Inspect the verdict before using the supervisors.</remarks>
public sealed class HiscSynthesisResult
{
    internal HiscSynthesisResult(MultiLevelHiscResult tree, IReadOnlyList<InterfaceSpecification> interfaces)
    {
        HighLevelSupervisor = tree.LevelSupervisors[0];
        LowLevelSupervisors = Array.AsReadOnly(tree.LevelSupervisors.Skip(1).ToArray());
        Interfaces = interfaces;
        ConsistencyResults = tree.InterfaceConsistencyResults;
        IsHighLevelControllable = tree.Controls[0].Passed;
        IsHighLevelNonblocking = tree.Nonblocking[0].Passed;
        AreLowLevelsControllable = tree.Controls.Skip(1).All(p => p.Passed);
        AreLowLevelsNonblocking = tree.Nonblocking.Skip(1).All(p => p.Passed);
        AllInterfacesConsistent = tree.AllInterfacesConsistent;
        IsGloballyValid = tree.IsGloballyValid;
        DiagnosticSummary = tree.DiagnosticSummary;
    }

    /// <summary>Gets the coordinator supervisor.</summary>
    /// <remarks>It was synthesized without any child plant.</remarks>
    public DFA HighLevelSupervisor { get; }

    /// <summary>Gets the workstation supervisors.</summary>
    /// <remarks>The order matches the input subsystems.</remarks>
    public IReadOnlyList<DFA> LowLevelSupervisors { get; }

    /// <summary>Gets the protocols used in synthesis.</summary>
    /// <remarks>Each corresponds to the child supervisor at the same index.</remarks>
    public IReadOnlyList<InterfaceSpecification> Interfaces { get; }

    /// <summary>Gets the two-sided verification reports.</summary>
    /// <remarks>Each corresponds to the interface at the same index.</remarks>
    public IReadOnlyList<InterfaceConsistencyResult> ConsistencyResults { get; }

    /// <summary>Gets whether the coordinator is controllable.</summary>
    /// <remarks>The augmented plant includes every child interface.</remarks>
    public bool IsHighLevelControllable { get; }

    /// <summary>Gets whether the coordinator closed loop is nonblocking.</summary>
    /// <remarks>Marking includes all child interfaces.</remarks>
    public bool IsHighLevelNonblocking { get; }

    /// <summary>Gets whether all workstation control checks passed.</summary>
    /// <remarks>Each check uses only one workstation and its interface.</remarks>
    public bool AreLowLevelsControllable { get; }

    /// <summary>Gets whether all workstation closed loops are nonblocking.</summary>
    /// <remarks>An empty supervisor cannot pass this check.</remarks>
    public bool AreLowLevelsNonblocking { get; }

    /// <summary>Gets whether all protocol checks passed.</summary>
    /// <remarks>Both parent and child obligations are included.</remarks>
    public bool AllInterfacesConsistent { get; }

    /// <summary>Gets whether all local HISC conditions hold.</summary>
    /// <remarks>A false verdict means the local checks did not certify the system.</remarks>
    public bool IsGloballyValid { get; }

    /// <summary>Gets the combined synthesis verdict.</summary>
    /// <remarks>Failure details are available in the per-interface reports.</remarks>
    public string DiagnosticSummary { get; }
}

/// <summary>Verifies command-pair protocols and synthesizes local HISC supervisors.</summary>
/// <remarks>
/// <para>Only one module and its incident interfaces are explored at a time. Each local supervisor
/// is synthesized once; incompatible protocols are diagnosed, not automatically redesigned.</para>
/// <para>[1] R. J. Leduc, B. A. Brandin, M. Lawford, and W. M. Wonham, "Hierarchical Interface-Based Supervisory Control - Part I: Serial Case", IEEE Transactions on Automatic Control, 50(9), 1322-1335, 2005.</para>
/// <para>[2] R. J. Leduc, M. Lawford, and W. M. Wonham, "Hierarchical Interface-Based Supervisory Control - Part II: Parallel Case", IEEE Transactions on Automatic Control, 50(9), 1336-1348, 2005.</para>
/// <para>[3] R. C. Hill, J. E. R. Cury, M. H. de Queiroz, D. M. Tilbury, and S. Lafortune, "Multi-level hierarchical interface-based supervisory control", Automatica, 46(7), 1152-1164, 2010.</para>
/// </remarks>
public static class InterfaceHierarchicalControlAlgorithms
{
    private const string Structure = "Point 1: Command-Pair Structure";
    private const string Freedom = "High-Level Answer Freedom";
    private const string Acceptance = "Point 2: Request Acceptance";
    private const string Availability = "Point 3: Answer Availability";
    private const string Exit = "Point 4: Marking Consistency";

    /// <summary>Checks accessibility, nonblocking and the alternating command-pair discipline.</summary>
    /// <param name="interfaceSpec">The protocol to validate.</param>
    /// <returns>A structural verdict with a reachable counterexample when one exists.</returns>
    /// <exception cref="ArgumentNullException">The interface is null.</exception>
    /// <remarks>By [1], Definition 3, precisely the idle states are marked. Thus every request
    /// leads from a marked to an unmarked state and every answer does the reverse.</remarks>
    public static InterfaceConsistencyPointReport ValidateInterfaceStructure(InterfaceSpecification interfaceSpec)
    {
        if (interfaceSpec == null) throw new ArgumentNullException(nameof(interfaceSpec));
        var spec = interfaceSpec;
        var requests = new HashSet<AbstractEvent>(spec.RequestEvents);
        var answers = new HashSet<AbstractEvent>(spec.AnswerEvents);
        if (requests.Count == 0 || answers.Count == 0 || requests.Overlaps(answers))
            return Fail(Structure, "Request and answer sets must be nonempty and disjoint.");

        var graph = Explore(new[] { spec.Automaton });
        if (graph.Count == 0 || !graph[0].State.IsMarked)
            return Fail(Structure, "The initial state must exist and be marked (idle).");

        foreach (var q in graph)
        {
            foreach (var (e, next) in q.Next)
            {
                if (!requests.Contains(e) && !answers.Contains(e))
                    return Fail(Structure, $"Undeclared interface event {e}.", q, e);
                if (requests.Contains(e) != q.State.IsMarked)
                    return Fail(Structure, $"Unexpected {e}: requests and answers must alternate.", q, e);
                if (q.State.IsMarked == next.State.IsMarked)
                    return Fail(Structure, $"Event {e} must switch between marked idle and unmarked pending states.", q, e);
            }
            // With the alternation invariant a pending state is coaccessible iff it has an answer.
            if (!q.State.IsMarked && q.Next.Count == 0)
                return Fail(Structure, "The pending request has no answer.", q);
        }
        if (spec.Automaton.Events.Except(spec.InterfaceEvents).Any())
            return Fail(Structure, "The automaton alphabet contains an undeclared event.");
        if (graph.Count != spec.Automaton.Size)
            return Fail(Structure, "The interface contains inaccessible states.");
        return Pass(Structure, $"{spec.Name} is an accessible, nonblocking command-pair interface.");
    }

    /// <summary>Verifies the coordinator against its plant and child protocols.</summary>
    /// <param name="highLevelPlant">The coordinator plant.</param>
    /// <param name="highLevelSupervisor">The coordinator supervisor to check.</param>
    /// <param name="interfaces">The pairwise disjoint child interfaces.</param>
    /// <returns>The structural, answer-freedom, controllability and nonblocking reports.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A protocol is null or interface alphabets overlap.</exception>
    /// <remarks>Per [1], property 3, and [2], even a controllable answer must be accepted by
    /// the coordinator when offered. No low-level plant is needed.</remarks>
    public static InterfaceConsistencyResult VerifyHighLevelSubsystem(DFA highLevelPlant,
        DFA highLevelSupervisor, IReadOnlyList<InterfaceSpecification> interfaces)
    {
        if (highLevelPlant == null) throw new ArgumentNullException(nameof(highLevelPlant));
        if (highLevelSupervisor == null) throw new ArgumentNullException(nameof(highLevelSupervisor));
        if (interfaces == null) throw new ArgumentNullException(nameof(interfaces));
        CheckInterfaceAlphabets(interfaces, nameof(interfaces));
        var check = Verify("High level", highLevelPlant, highLevelSupervisor, null, interfaces, false);
        return new InterfaceConsistencyResult("High level", interfaces.Select(ValidateInterfaceStructure),
            check.FreedomReports.Values, new[] { check.Control }, new[] { check.Nonblocking });
    }

    /// <summary>Verifies a workstation against its own plant and parent protocol.</summary>
    /// <param name="lowLevelPlant">The workstation plant.</param>
    /// <param name="lowLevelSupervisor">The workstation supervisor.</param>
    /// <param name="interfaceSpec">The interface with the coordinator.</param>
    /// <returns>Individual reports for the four interface checks and the two level-wise checks.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>Properties 4–6 of [1] require immediate request acceptance, private reachability
    /// of each offered answer just after a request, and private completion at every idle state.
    /// Events outside a component's alphabet interleave as in UltraDES parallel composition.</remarks>
    public static InterfaceConsistencyResult VerifyLowLevelInterfaceConsistency(DFA lowLevelPlant,
        DFA lowLevelSupervisor, InterfaceSpecification interfaceSpec)
    {
        if (lowLevelPlant == null) throw new ArgumentNullException(nameof(lowLevelPlant));
        if (lowLevelSupervisor == null) throw new ArgumentNullException(nameof(lowLevelSupervisor));
        if (interfaceSpec == null) throw new ArgumentNullException(nameof(interfaceSpec));
        var check = Verify("Low level", lowLevelPlant, lowLevelSupervisor, interfaceSpec,
            Array.Empty<InterfaceSpecification>(), false);
        return new InterfaceConsistencyResult(interfaceSpec.Name, new[] { ValidateInterfaceStructure(interfaceSpec) },
            check.ChildReports, new[] { check.Control }, new[] { check.Nonblocking });
    }

    /// <summary>Synthesizes and verifies one coordinator and one workstation independently.</summary>
    /// <param name="highLevelPlant">The coordinator plant.</param>
    /// <param name="highLevelSpecification">The coordinator requirements.</param>
    /// <param name="lowLevelPlant">The workstation plant.</param>
    /// <param name="lowLevelSpecification">The workstation requirements.</param>
    /// <param name="interfaceSpec">Their shared command-pair interface.</param>
    /// <returns>Both supervisors and the local certificate or failure diagnostics.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The modules share a private event.</exception>
    /// <remarks>Uses the serial architecture of [1]. Each local plant is augmented by the interface.</remarks>
    public static HiscSynthesisResult SynthesizeSerialHisc(DFA highLevelPlant, DFA highLevelSpecification,
        DFA lowLevelPlant, DFA lowLevelSpecification, InterfaceSpecification interfaceSpec)
    {
        if (lowLevelPlant == null) throw new ArgumentNullException(nameof(lowLevelPlant));
        if (lowLevelSpecification == null) throw new ArgumentNullException(nameof(lowLevelSpecification));
        if (interfaceSpec == null) throw new ArgumentNullException(nameof(interfaceSpec));
        var child = new LowLevelSubsystemSpec("Low level", lowLevelPlant, lowLevelSpecification, interfaceSpec);
        return SynthesizeParallelHisc(highLevelPlant, highLevelSpecification, new[] { child });
    }

    /// <summary>Synthesizes a coordinator and independent children without composing their plants.</summary>
    /// <param name="highLevelPlant">The coordinator plant.</param>
    /// <param name="highLevelSpecification">The coordinator requirements.</param>
    /// <param name="lowLevelSubsystems">One or more children in the desired result order.</param>
    /// <returns>The coordinator, the ordered child supervisors and the verification reports.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The child list is empty, contains null, or violates alphabet separation.</exception>
    /// <remarks>In [2] the parent sees every interface, but each child sees only its own.
    /// Private event separation includes both plants and specifications.</remarks>
    public static HiscSynthesisResult SynthesizeParallelHisc(DFA highLevelPlant, DFA highLevelSpecification,
        IReadOnlyList<LowLevelSubsystemSpec> lowLevelSubsystems)
    {
        if (highLevelPlant == null) throw new ArgumentNullException(nameof(highLevelPlant));
        if (highLevelSpecification == null) throw new ArgumentNullException(nameof(highLevelSpecification));
        if (lowLevelSubsystems == null) throw new ArgumentNullException(nameof(lowLevelSubsystems));
        if (lowLevelSubsystems.Count == 0 || lowLevelSubsystems.Contains(null))
            throw new ArgumentException("Supply one or more non-null children.", nameof(lowLevelSubsystems));

        var root = new MultiLevelHiscLevelSpec("High level", highLevelPlant, highLevelSpecification,
            lowerInterfaces: lowLevelSubsystems.Select(s => s.Interface));
        var levels = new[] { root }.Concat(lowLevelSubsystems.Select(s =>
            new MultiLevelHiscLevelSpec(s.Name, s.Plant, s.Specification, s.Interface))).ToArray();
        return new HiscSynthesisResult(Synthesize(levels, false), root.LowerInterfaces);
    }

    /// <summary>Synthesizes and checks one supervisor per module of a rooted interface tree.</summary>
    /// <param name="levels">Modules in result order, with each link instance shared by its two endpoints.</param>
    /// <returns>The ordered supervisors, link reports and aggregate level-wise verdicts.</returns>
    /// <exception cref="ArgumentNullException">The module list is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, contains null, does not describe a rooted tree,
    /// or allows event sharing outside a link.</exception>
    /// <remarks>Uses the weak interface conditions of [3], Definition 4. A child may prepare for
    /// a request by events private to its parent link. These include exchanges with its own children.
    /// All incident interfaces participate in local synthesis and marking.</remarks>
    public static MultiLevelHiscResult SynthesizeMultiLevelHisc(IReadOnlyList<MultiLevelHiscLevelSpec> levels)
    {
        if (levels == null) throw new ArgumentNullException(nameof(levels));
        return Synthesize(levels, true);
    }

    private static MultiLevelHiscResult Synthesize(IReadOnlyList<MultiLevelHiscLevelSpec> levels, bool weak)
    {
        var parents = ValidateTree(levels);
        var supervisors = new DFA[levels.Count];
        var checks = new LevelCheck[levels.Count];
        for (int i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            var plants = new[] { level.Plant }.Concat(Incident(level).Select(s => s.Automaton));
            supervisors[i] = DFA.MonolithicSupervisor(plants, new[] { level.Specification });
            checks[i] = Verify(level.LevelName, level.Plant, supervisors[i], level.UpperInterface,
                level.LowerInterfaces, weak);
        }

        var links = new List<InterfaceConsistencyResult>();
        for (int i = 0; i < levels.Count; i++)
        {
            var spec = levels[i].UpperInterface;
            if (spec == null) continue;
            var parent = checks[parents[spec]];
            var child = checks[i];
            links.Add(new InterfaceConsistencyResult(spec.Name, new[] { ValidateInterfaceStructure(spec) },
                child.ChildReports.Concat(new[] { parent.FreedomReports[spec] }),
                new[] { parent.Control, child.Control }, new[] { parent.Nonblocking, child.Nonblocking }));
        }
        return new MultiLevelHiscResult(supervisors, links, checks.Select(c => c.Control).ToArray(),
            checks.Select(c => c.Nonblocking).ToArray());
    }

    private static IEnumerable<InterfaceSpecification> Incident(MultiLevelHiscLevelSpec level)
    {
        if (level.UpperInterface != null) yield return level.UpperInterface;
        foreach (var child in level.LowerInterfaces) yield return child;
    }

    private static void CheckInterfaceAlphabets(IEnumerable<InterfaceSpecification> interfaces, string parameter)
    {
        var events = new HashSet<AbstractEvent>();
        foreach (var spec in interfaces)
        {
            if (spec == null) throw new ArgumentException("Null interface.", parameter);
            foreach (var e in spec.InterfaceEvents.Union(spec.Automaton.Events))
                if (!events.Add(e))
                    throw new ArgumentException($"Interface alphabets overlap at {e}.", parameter);
        }
    }

    private static Dictionary<InterfaceSpecification, int> ValidateTree(IReadOnlyList<MultiLevelHiscLevelSpec> levels)
    {
        if (levels.Count == 0 || levels.Contains(null) || levels.Count(l => l.UpperInterface == null) != 1)
            throw new ArgumentException("Supply non-null modules with exactly one root.", nameof(levels));

        var parents = new Dictionary<InterfaceSpecification, int>();
        var children = new Dictionary<InterfaceSpecification, int>();
        int root = 0;
        for (int i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            if (level.UpperInterface == null) root = i;
            else if (!children.TryAdd(level.UpperInterface, i))
                throw new ArgumentException("A link has multiple children.", nameof(levels));
            foreach (var spec in level.LowerInterfaces)
                if (!parents.TryAdd(spec, i))
                    throw new ArgumentException("Repeated child link.", nameof(levels));
        }

        if (parents.Count != children.Count || parents.Keys.Any(s => !children.ContainsKey(s)))
            throw new ArgumentException("Every interface must connect a parent and a child.", nameof(levels));

        // Each non-root module has exactly one incoming edge; cycles can only be disconnected.
        int visited = 0;
        var pending = new Stack<int>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            visited++;
            foreach (var spec in levels[pending.Pop()].LowerInterfaces) pending.Push(children[spec]);
        }
        if (visited != levels.Count)
            throw new ArgumentException("The interface tree is disconnected.", nameof(levels));

        CheckInterfaceAlphabets(parents.Keys, nameof(levels));
        var reserved = new HashSet<AbstractEvent>(parents.Keys.SelectMany(s => s.InterfaceEvents.Union(s.Automaton.Events)));
        foreach (var level in levels)
        {
            var shared = Incident(level).SelectMany(s => s.InterfaceEvents.Union(s.Automaton.Events));
            foreach (var e in level.Plant.Events.Union(level.Specification.Events).Except(shared))
                if (!reserved.Add(e))
                    throw new ArgumentException($"Private event {e} is shared outside a link at {level.LevelName}.", nameof(levels));
        }
        return parents;
    }

    // Keep component boundaries even when a plant or supervisor already has compound states.
    private sealed class Node
    {
        internal readonly CompoundState State;
        internal readonly Node Previous;
        internal readonly AbstractEvent Via;
        internal readonly Dictionary<AbstractEvent, Node> Next = new();
        internal readonly List<(AbstractEvent Event, Node Source)> Incoming = new();
        internal AbstractEvent Disabled;

        internal Node(CompoundState state, Node previous, AbstractEvent via)
        {
            State = state;
            Previous = previous;
            Via = via;
        }
    }

    // Either a lone protocol (structure check), or plant, supervisor, optional upper interface,
    // then child interfaces. The discovery tree gives shortest prefixes without copying traces.
    private static List<Node> Explore(DFA[] machines, bool hasUpper = false)
    {
        var nodes = new List<Node>();
        if (machines.Any(m => m.Size == 0)) return nodes;
        var steps = machines.Select(m => m.TransitionFunction).ToArray();
        var participants = machines.SelectMany((m, i) => m.Events.Select(e => (e, i)))
            .ToLookup(pair => pair.e, pair => pair.i);
        var seen = new Dictionary<CompoundState, Node>();

        Node Add(AbstractState[] tuple, Node previous, AbstractEvent e)
        {
            var state = new CompoundState(tuple);
            if (seen.TryGetValue(state, out var found)) return found;
            var node = new Node(state, previous, e);
            seen.Add(state, node);
            nodes.Add(node);
            return node;
        }

        Add(machines.Select(m => m.InitialState).ToArray(), null, null);
        for (int n = 0; n < nodes.Count; n++)
        {
            var q = nodes[n];
            foreach (var group in participants)
            {
                var e = group.Key;
                var tuple = (AbstractState[])q.State.S.Clone();
                bool plantEnabled = true, supervisorEnabled = true, upperEnabled = true;
                foreach (int i in group)
                {
                    var step = steps[i](tuple[i], e);
                    if (step.IsSome) tuple[i] = step.Value;
                    else if (i == 1) supervisorEnabled = false;
                    else if (hasUpper && i == 2) upperEnabled = false;
                    else
                    {
                        plantEnabled = false;
                        break;
                    }
                }
                if (!plantEnabled) continue;
                if (!supervisorEnabled || !upperEnabled)
                {
                    // S must not disable an uncontrollable move of the augmented plant.
                    // Additionally S || I_upper must not suppress a physical uncontrollable
                    // move of G || I_lower (Hill et al., Definition 3).
                    if (!e.IsControllable && (group.Contains(0) ||
                        (upperEnabled && group.Any(i => i >= 2))))
                        q.Disabled ??= e;
                    continue;
                }
                var next = Add(tuple, q, e);
                q.Next.Add(e, next);
                next.Incoming.Add((e, q));
            }
        }
        return nodes;
    }

    // A single backwards search covers every source state, including private cycles.
    private static HashSet<Node> CanReach(IEnumerable<Node> targets, HashSet<AbstractEvent> excluded = null)
    {
        var result = new HashSet<Node>(targets);
        var pending = new Stack<Node>(result);
        while (pending.Count > 0)
            foreach (var (e, source) in pending.Pop().Incoming)
                if ((excluded == null || !excluded.Contains(e)) && result.Add(source))
                    pending.Push(source);
        return result;
    }

    private static InterfaceConsistencyPointReport Pass(string point, string message) =>
        new InterfaceConsistencyPointReport(point, true, message);

    private static InterfaceConsistencyPointReport Fail(string point, string message, Node node = null,
        AbstractEvent extension = null)
    {
        var trace = new List<AbstractEvent>();
        if (extension != null) trace.Add(extension);
        for (var q = node; q?.Previous != null; q = q.Previous) trace.Add(q.Via);
        trace.Reverse();
        return new InterfaceConsistencyPointReport(point, false, message, trace);
    }

    private sealed class LevelCheck
    {
        internal InterfaceConsistencyPointReport Control;
        internal InterfaceConsistencyPointReport Nonblocking;
        internal readonly Dictionary<InterfaceSpecification, InterfaceConsistencyPointReport> FreedomReports = new();
        internal readonly List<InterfaceConsistencyPointReport> ChildReports = new();
    }

    private static LevelCheck Verify(string name, DFA plant, DFA supervisor, InterfaceSpecification upper,
        IReadOnlyList<InterfaceSpecification> lower, bool weak)
    {
        var machines = new List<DFA> { plant, supervisor };
        if (upper != null) machines.Add(upper.Automaton);
        int firstChild = machines.Count;
        machines.AddRange(lower.Select(s => s.Automaton));
        var graph = Explore(machines.ToArray(), upper != null);
        var disabled = graph.FirstOrDefault(q => q.Disabled != null);
        var marked = graph.Where(q => q.State.IsMarked);
        var live = CanReach(marked);
        var blocking = graph.FirstOrDefault(q => !live.Contains(q));
        var check = new LevelCheck
        {
            Control = disabled == null
                ? Pass("Controllability", $"{name} preserves all enabled uncontrollable events.")
                : Fail("Controllability", $"{name} disables uncontrollable event {disabled.Disabled}.", disabled, disabled.Disabled),
            Nonblocking = graph.Count == 0
                ? Fail("Nonblocking", $"{name} has an empty closed loop.")
                : blocking == null
                    ? Pass("Nonblocking", $"{name} can always reach joint marking.")
                    : Fail("Nonblocking", $"{name} cannot reach joint marking from this state.", blocking)
        };

        for (int i = 0; i < lower.Count; i++)
        {
            var spec = lower[i];
            check.FreedomReports.Add(spec, CheckFreedom(graph, spec, firstChild + i, false, false));
        }

        if (upper != null)
        {
            var alphabet = new HashSet<AbstractEvent>(upper.InterfaceEvents);
            check.ChildReports.Add(CheckFreedom(graph, upper, 2, true, weak));
            check.ChildReports.Add(CheckAnswers(graph, upper, alphabet));
            var complete = CanReach(marked, alphabet);
            var stuck = graph.FirstOrDefault(q => q.State.S[2].IsMarked && !complete.Contains(q));
            check.ChildReports.Add(stuck == null
                ? Pass(Exit, "Every idle state permits private completion.")
                : Fail(Exit, "Joint marking requires another interface event or is unreachable.", stuck));
        }
        return check;
    }

    private static InterfaceConsistencyPointReport CheckFreedom(List<Node> graph, InterfaceSpecification spec,
        int index, bool requests, bool weak)
    {
        string point = requests ? Acceptance : Freedom;
        string kind = requests ? "request" : "answer";
        var step = spec.Automaton.TransitionFunction;
        var excluded = weak ? new HashSet<AbstractEvent>(spec.InterfaceEvents) : null;
        foreach (var e in requests ? spec.RequestEvents : spec.AnswerEvents)
        {
            var ready = weak ? CanReach(graph.Where(q => q.Next.ContainsKey(e)), excluded) : null;
            foreach (var q in graph)
                if (!(weak ? ready.Contains(q) : q.Next.ContainsKey(e)) && step(q.State.S[index], e).IsSome)
                    return Fail(point, $"{spec.Name}: the offered {kind} {e} is blocked.", q, e);
        }
        return Pass(point, $"{spec.Name}: all offered {kind} events are accepted.");
    }

    private static InterfaceConsistencyPointReport CheckAnswers(List<Node> graph, InterfaceSpecification spec,
        HashSet<AbstractEvent> alphabet)
    {
        var requests = new HashSet<AbstractEvent>(spec.RequestEvents);
        var answers = new HashSet<AbstractEvent>(spec.AnswerEvents);
        var step = spec.Automaton.TransitionFunction;
        // Property 5 quantifies over request-ending strings, not just BFS discovery edges.
        // After private work has started the child may commit to a particular outcome.
        var entries = graph.Where(q => q.Incoming.Any(t => requests.Contains(t.Event))).ToArray();
        foreach (var answer in answers)
        {
            var ready = CanReach(graph.Where(q => q.Next.ContainsKey(answer)), alphabet);
            foreach (var q in entries)
            {
                if (ready.Contains(q) || step(q.State.S[2], answer).IsNone) continue;
                var edge = q.Incoming.First(t => requests.Contains(t.Event));
                return Fail(Availability, $"No private path enables answer {answer} after {edge.Event}.",
                    edge.Source, edge.Event);
            }
        }

        var responsive = CanReach(graph.Where(q => q.Next.Keys.Any(answers.Contains)), alphabet);
        var stuck = graph.FirstOrDefault(q => !q.State.S[2].IsMarked && !responsive.Contains(q));
        return stuck == null
            ? Pass(Availability, "All offered answers are reachable and no pending command is stuck.")
            : Fail(Availability, "A pending command can no longer reach any answer.", stuck);
    }
}
