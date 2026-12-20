using Xunit;
using static UltraDES.InterfaceHierarchicalControlAlgorithms;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Exercises command-pair validation, two-level synthesis and multi-level verification.</summary>
/// <remarks>
/// The fixtures use the local conditions of Leduc et al., Parts I and II (2005), and Hill et al. (2010),
/// cited in <see cref="InterfaceHierarchicalControlAlgorithms"/>. Small flat products provide independent checks.
/// </remarks>
public sealed class InterfaceHierarchicalControlTests
{
    private static Event C(string name) => new(name, Controllability.Controllable);
    private static Event U(string name) => new(name, Controllability.Uncontrollable);
    private static State Idle(string name = "idle") => new(name, Marking.Marked);

    private static DFA Loops(params AbstractEvent[] events)
    {
        var q = Idle();
        return new DFA(events.Select(e => new Transition(q, e, q)), q, "loops");
    }

    private static DFA Cycle(params AbstractEvent[] events)
    {
        var states = Enumerable.Range(0, events.Length)
            .Select(i => i == 0 ? Idle() : new State(i.ToString())).ToArray();
        return new DFA(events.Select((e, i) => new Transition(states[i], e, states[(i + 1) % states.Length])),
            states[0], "cycle");
    }

    private static InterfaceSpecification Link(string name, bool controllableAnswer = false)
    {
        var request = C(name + ".request");
        var answer = controllableAnswer ? C(name + ".answer") : U(name + ".answer");
        return new InterfaceSpecification(Cycle(request, answer), new[] { request }, new[] { answer }, name);
    }

    private static LowLevelSubsystemSpec Cell(string name)
    {
        var link = Link(name);
        var r = link.RequestEvents.Single();
        var a = link.AnswerEvents.Single();
        var load = C(name + ".load");
        var finish = U(name + ".finish");
        var bypass = C(name + ".bypass");
        var idle = Idle();
        var assigned = new State("assigned");
        var busy = new State("busy");
        var ready = new State("ready");
        var plant = new DFA(new Transition[]
        {
            (idle, r, assigned), (assigned, load, busy), (busy, finish, ready),
            (assigned, bypass, ready), (ready, a, idle)
        }, idle, name);
        // Bypass is in the specification alphabet but cannot fire before loading.
        var spec = new DFA(new Transition[]
        {
            (idle, load, busy), (busy, bypass, busy), (busy, a, idle)
        }, idle, name + ".requirements");
        return new LowLevelSubsystemSpec(name, plant, spec, link);
    }

    private static InterfaceConsistencyPointReport Violation(InterfaceConsistencyResult result, string condition) =>
        Assert.Single(result.Violations, p => p.PointName.Contains(condition, StringComparison.Ordinal));

    private static void CheckFlat(DFA coordinator, IReadOnlyList<LowLevelSubsystemSpec> cells,
        HiscSynthesisResult result)
    {
        var plants = coordinator.ParallelCompositionWith(cells.Select(c => c.Plant));
        var supervisors = result.HighLevelSupervisor.ParallelCompositionWith(result.LowLevelSupervisors);
        var flat = plants.ParallelCompositionWith(supervisors);
        Assert.True(supervisors.IsControllable(plants));
        Assert.False(DFA.IsConflicting(new[] { flat }));
        Assert.True(flat.Size > 1);
        Assert.Equal(flat.Size, flat.Trim.Size);
        foreach (var cell in cells)
        {
            Assert.Contains(flat.Transitions, t => t.Trigger == cell.Interface.AnswerEvents.Single());
            Assert.DoesNotContain(flat.Transitions, t => t.Trigger == C(cell.Name + ".bypass"));
        }
    }

    /// <summary>Accepts an accessible idle/pending cycle and snapshots distinct event sets.</summary>
    /// <remarks>Equal events need not be the same instance.</remarks>
    [Fact]
    public void CommandPairAcceptsAlternationAndCopiesAlphabets()
    {
        var requests = new List<AbstractEvent> { C("start"), C("start") };
        var spec = new InterfaceSpecification(Cycle(C("start"), U("done")), requests, new[] { U("done") });
        requests.Clear();
        Assert.Single(spec.RequestEvents);
        Assert.Equal(2, spec.InterfaceEvents.Count);
        var report = ValidateInterfaceStructure(spec);
        Assert.True(report.Passed, report.DiagnosticMessage);
        Assert.Empty(report.CounterexampleTrace);
    }

    /// <summary>Rejects a second request before an answer.</summary>
    /// <remarks>The witness must include the offending second command.</remarks>
    [Fact]
    public void ConsecutiveRequestsHaveATwoEventWitness()
    {
        var r = C("request");
        var a = U("answer");
        var spec = new InterfaceSpecification(Cycle(r, r, a), new[] { r }, new[] { a });
        var report = ValidateInterfaceStructure(spec);
        Assert.False(report.Passed);
        Assert.Equal(new AbstractEvent[] { r, r }, report.CounterexampleTrace);
    }

    /// <summary>Rejects marked pending states and answers before a request.</summary>
    /// <remarks>Both errors are reachable in one step.</remarks>
    [Fact]
    public void InvalidFirstMoveOrMarkedAnswerStateIsRejected()
    {
        var r = C("request");
        var a = U("answer");
        var idle = Idle();
        var pending = Idle("pending");
        var marked = new DFA(new Transition[] { (idle, r, pending), (pending, a, idle) }, idle, "marked");
        foreach (var dfa in new[] { marked, Cycle(a, r) })
        {
            var report = ValidateInterfaceStructure(new InterfaceSpecification(dfa, new[] { r }, new[] { a }));
            Assert.False(report.Passed);
            Assert.Single(report.CounterexampleTrace);
        }
    }

    /// <summary>Rejects blocking, inaccessible and improperly declared interfaces.</summary>
    /// <remarks>Structural defects without a reachable prefix also produce diagnostics.</remarks>
    [Fact]
    public void StructureChecksAlphabetAccessibilityAndNonblocking()
    {
        var r = C("request");
        var a = U("answer");
        var idle = Idle();
        var pending = new State("pending");
        var other = Idle("other");
        var blocked = new DFA(new Transition[] { (idle, r, pending) }, idle, "blocked");
        var unreachable = new DFA(new Transition[]
        {
            (idle, r, pending), (pending, a, idle), (other, r, pending)
        }, idle, "unreachable");
        foreach (var dfa in new[] { blocked, unreachable, Cycle(r, C("foreign")) })
            Assert.False(ValidateInterfaceStructure(new InterfaceSpecification(dfa, new[] { r }, new[] { a })).Passed);
        Assert.False(ValidateInterfaceStructure(new InterfaceSpecification(Loops(), Array.Empty<Event>(), new[] { a })).Passed);
    }

    /// <summary>Synthesizes the coordinator and workstation of a manufacturing cell.</summary>
    /// <remarks>Checks that the flat controller is controllable, permits completion and removes the bypass.</remarks>
    [Fact]
    public void SerialCellAgreesWithFlatClosedLoop()
    {
        var cell = Cell("mill");
        var link = cell.Interface;
        var dispatch = C("dispatch");
        var plant = Loops(dispatch, link.RequestEvents.Single(), link.AnswerEvents.Single());
        var spec = Cycle(dispatch, link.RequestEvents.Single(), link.AnswerEvents.Single());
        var result = SynthesizeSerialHisc(plant, spec, cell.Plant, cell.Specification, link);
        Assert.True(result.IsGloballyValid, result.DiagnosticSummary);
        Assert.True(result.IsHighLevelControllable && result.IsHighLevelNonblocking);
        Assert.True(result.AreLowLevelsControllable && result.AreLowLevelsNonblocking);
        Assert.True(result.AllInterfacesConsistent);
        Assert.Same(link, Assert.Single(result.Interfaces));
        Assert.Empty(Assert.Single(result.ConsistencyResults).Violations);
        Assert.DoesNotContain(dispatch, Assert.Single(result.LowLevelSupervisors).Events);
        Assert.DoesNotContain(C("mill.load"), result.HighLevelSupervisor.Events);
        CheckFlat(plant, new[] { cell }, result);
    }

    /// <summary>Finds a deadlocked workstation immediately after a request.</summary>
    /// <remarks>The unavailable answer belongs to the plant alphabet but has no transition at the deadlock.</remarks>
    [Fact]
    public void MissingAnswerHasRequestWitnessAndFailsNonblocking()
    {
        var spec = Link("cell");
        var r = spec.RequestEvents.Single();
        var a = spec.AnswerEvents.Single();
        var idle = Idle();
        var plant = new DFA(new Transition[]
        {
            (idle, r, new State("deadlock")), (new State("other"), a, idle)
        }, idle, "deadlock");
        var result = VerifyLowLevelInterfaceConsistency(plant, Loops(), spec);
        Assert.False(result.IsInterfaceConsistent);
        Assert.True(result.IsCommandPairValid);
        Assert.False(result.IsLevelWiseNonblocking);
        Assert.Equal(r, Assert.Single(Violation(result, "Answer Availability").CounterexampleTrace));
        Assert.Equal(r, Assert.Single(Violation(result, "Nonblocking").CounterexampleTrace));
    }

    /// <summary>Distinguishes missing outcomes from deadlock after a command.</summary>
    /// <remarks>Each answer must be reachable at request entry, but a private decision can commit to one.</remarks>
    [Fact]
    public void AllOfferedAnswersMustBePossibleBeforePrivateChoice()
    {
        var r = C("inspect");
        var ok = C("ok");
        var reject = C("reject");
        var idle = Idle();
        var pending = new State("pending");
        var pass = new State("pass");
        var fail = new State("fail");
        var protocol = new DFA(new Transition[] { (idle, r, pending), (pending, ok, idle), (pending, reject, idle) },
            idle, "inspection");
        var spec = new InterfaceSpecification(protocol, new[] { r }, new[] { ok, reject });
        var transitions = new List<Transition>
        {
            (idle, r, pending), (pending, U("good"), pass), (pass, ok, idle), (fail, reject, idle)
        };
        var result = VerifyLowLevelInterfaceConsistency(new DFA(transitions, idle, "one"), Loops(), spec);
        Assert.True(result.IsLevelWiseNonblocking);
        Assert.Contains("reject", Violation(result, "Answer Availability").DiagnosticMessage);
        transitions.Add((pending, U("bad"), fail));
        var valid = VerifyLowLevelInterfaceConsistency(new DFA(transitions, idle, "both"), Loops(), spec);
        Assert.Empty(valid.Violations);
    }

    /// <summary>Checks immediate request freedom against the relaxed multi-level requirement.</summary>
    /// <remarks>The child must perform private preparation before accepting a command.</remarks>
    [Fact]
    public void PreparationBeforeRequestFailsStrictButPassesWeakAcceptance()
    {
        var link = Link("machine");
        var r = link.RequestEvents.Single();
        var a = link.AnswerEvents.Single();
        // Preparation must also permit private cleanup if no request arrives.
        var idle = Idle();
        var ready = Idle("ready");
        var busy = new State("busy");
        var prepared = new DFA(new Transition[]
        {
            (idle, C("prepare"), ready), (ready, r, busy), (busy, a, idle)
        }, idle, "prepared");
        var strict = VerifyLowLevelInterfaceConsistency(prepared, Loops(), link);
        Assert.False(strict.IsInterfaceConsistent);
        Assert.Equal(r, Assert.Single(Violation(strict, "Request Acceptance").CounterexampleTrace));
        var weak = SynthesizeMultiLevelHisc(new[]
        {
            new MultiLevelHiscLevelSpec("parent", Loops(), Loops(), lowerInterfaces: new[] { link }),
            new MultiLevelHiscLevelSpec("child", prepared, Loops(), link)
        });
        Assert.True(weak.IsGloballyValid, weak.DiagnosticSummary);
    }

    /// <summary>Rejects a child that needs another command to finish local cleanup.</summary>
    /// <remarks>The complete local loop is nonblocking despite the private marking failure.</remarks>
    [Fact]
    public void MarkingCannotDependOnAnotherRequest()
    {
        var spec = Link("cell");
        var r = spec.RequestEvents.Single();
        var a = spec.AnswerEvents.Single();
        var result = VerifyLowLevelInterfaceConsistency(Cycle(r, a, r, a), Loops(), spec);
        Assert.True(result.IsLevelWiseNonblocking);
        Assert.False(result.IsInterfaceConsistent);
        Assert.Equal(new[] { r, a }, Violation(result, "Marking Consistency").CounterexampleTrace);
    }

    /// <summary>Rejects a coordinator that suppresses an answer even when it is controllable.</summary>
    /// <param name="controllable">Whether the physical answer is controllable.</param>
    /// <remarks>Only the uncontrollable case also violates ordinary controllability.</remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CoordinatorMustAcceptEveryAnswer(bool controllable)
    {
        var spec = Link("cell", controllable);
        var r = spec.RequestEvents.Single();
        var a = spec.AnswerEvents.Single();
        // The request is allowed at the initial state but the answer is forbidden after it.
        var idle = Idle();
        var pending = new State("pending");
        var supervisor = new DFA(new Transition[] { (idle, r, pending), (idle, a, idle) }, idle, "blocked");
        var result = VerifyHighLevelSubsystem(Loops(), supervisor, new[] { spec });
        Assert.False(result.IsInterfaceConsistent);
        Assert.Equal(controllable, result.IsLevelWiseControllable);
        Assert.False(result.IsLevelWiseNonblocking);
        Assert.Equal(new[] { r, a }, Violation(result, "Answer Freedom").CounterexampleTrace);
        if (!controllable)
            Assert.Equal(new[] { r, a }, Violation(result, "Controllability").CounterexampleTrace);
    }

    /// <summary>Exposes an uncontrollable private event disabled by the low-level supervisor.</summary>
    /// <remarks>The trace includes both the enabling command and the disabled event.</remarks>
    [Fact]
    public void LowLevelControlFailureIncludesTheAttemptedExtension()
    {
        var link = Link("cell");
        var r = link.RequestEvents.Single();
        var finish = U("finish");
        var plant = Cycle(r, finish, link.AnswerEvents.Single());
        var supervisor = Cycle(C("permit"), finish);
        var report = VerifyLowLevelInterfaceConsistency(plant, supervisor, link);
        Assert.False(report.IsLevelWiseControllable);
        Assert.Equal(new AbstractEvent[] { r, finish }, Violation(report, "Controllability").CounterexampleTrace);
    }

    /// <summary>Checks a shared round-robin coordinator with independent workstations.</summary>
    /// <param name="count">The number of workstations.</param>
    /// <remarks>The two-child case also checks the explicit flat product.</remarks>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ParallelCellsShareOnlyTheCoordinator(int count)
    {
        var cells = Enumerable.Range(1, count).Select(i => Cell("cell" + i)).ToArray();
        var sequence = cells.SelectMany(c => new[]
        {
            c.Interface.RequestEvents.Single(), c.Interface.AnswerEvents.Single()
        }).ToArray();
        var plant = Loops(sequence);
        var result = SynthesizeParallelHisc(plant, Cycle(sequence), cells);
        Assert.True(result.IsGloballyValid, result.DiagnosticSummary);
        Assert.Equal(count, result.LowLevelSupervisors.Count);
        Assert.Equal(count, result.ConsistencyResults.Count);
        Assert.All(result.ConsistencyResults, r => Assert.Empty(r.Violations));
        for (int i = 0; i < count; i++)
        {
            Assert.Same(cells[i].Interface, result.Interfaces[i]);
            Assert.Contains(C(cells[i].Name + ".load"), result.LowLevelSupervisors[i].Events);
            Assert.DoesNotContain(C(cells[i].Name + ".load"), result.HighLevelSupervisor.Events);
        }
        if (count == 2) CheckFlat(plant, cells, result);
    }

    /// <summary>Verifies a three-module chain in which the middle delegates to the bottom.</summary>
    /// <remarks>The lower protocol is private with respect to the top link and participates in middle marking.</remarks>
    [Fact]
    public void MiddleLevelCanDelegateWorkBeforeAnswering()
    {
        var upper = Link("order");
        var cell = Cell("drill");
        var lower = cell.Interface;
        var middle = Cycle(upper.RequestEvents.Single(), lower.RequestEvents.Single(),
            lower.AnswerEvents.Single(), upper.AnswerEvents.Single());
        var levels = new[]
        {
            new MultiLevelHiscLevelSpec("top", Loops(), Loops(), lowerInterfaces: new[] { upper }),
            new MultiLevelHiscLevelSpec("middle", middle, Loops(), upper, new[] { lower }),
            new MultiLevelHiscLevelSpec("bottom", cell.Plant, cell.Specification, lower)
        };
        var result = SynthesizeMultiLevelHisc(levels);
        Assert.True(result.IsGloballyValid, result.DiagnosticSummary);
        Assert.True(result.AllLevelsControllable && result.AllLevelsNonblocking);
        Assert.True(result.AllInterfacesConsistent);
        Assert.Equal(3, result.LevelSupervisors.Count);
        Assert.Equal(2, result.InterfaceConsistencyResults.Count);
        Assert.All(result.InterfaceConsistencyResults, r => Assert.Empty(r.Violations));
        Assert.DoesNotContain(lower.RequestEvents.Single(), result.LevelSupervisors[0].Events);
        Assert.DoesNotContain(upper.RequestEvents.Single(), result.LevelSupervisors[2].Events);
        Assert.DoesNotContain(C("drill.load"), result.LevelSupervisors[1].Events);
    }

    /// <summary>Propagates a failed child obligation even if local synthesis is nonblocking.</summary>
    /// <remarks>A locally feasible supervisor is insufficient for global certification.</remarks>
    [Fact]
    public void SerialSynthesisReportsInconsistentNonblockingChild()
    {
        var link = Link("cell");
        var r = link.RequestEvents.Single();
        var a = link.AnswerEvents.Single();
        var result = SynthesizeSerialHisc(Loops(), Loops(), Cycle(r, a, r, a), Loops(), link);
        Assert.False(result.IsGloballyValid);
        Assert.False(result.AllInterfacesConsistent);
        Assert.True(result.AreLowLevelsNonblocking);
        Assert.Contains("Marking Consistency", result.DiagnosticSummary);
    }

    /// <summary>Rejects shared private events and overlapping or misrouted interface events.</summary>
    /// <remarks>Checks include specification-only sharing and distinct but equal event objects.</remarks>
    [Fact]
    public void ParallelAlphabetsMustBeDisjointOutsideTheirAssignedLinks()
    {
        var one = Cell("one");
        var two = Cell("two");
        var overlapping = new LowLevelSubsystemSpec("other", Loops(), Loops(), Link("one"));
        var shared = new LowLevelSubsystemSpec("two", two.Plant, Loops(C("one.load")), two.Interface);
        var crossed = new LowLevelSubsystemSpec("two", Loops(one.Interface.RequestEvents.Single()), Loops(), two.Interface);
        foreach (var other in new[] { overlapping, shared, crossed })
            Assert.Throws<ArgumentException>(() => SynthesizeParallelHisc(Loops(), Loops(), new[] { one, other }));
        Assert.Throws<ArgumentException>(() =>
            SynthesizeSerialHisc(Loops(C("one.load")), Loops(), one.Plant, one.Specification, one.Interface));
        Assert.Throws<ArgumentException>(() =>
            VerifyHighLevelSubsystem(Loops(), Loops(), new[] { one.Interface, overlapping.Interface }));
    }

    /// <summary>Rejects invalid hierarchies before local synthesis.</summary>
    /// <remarks>Covers missing endpoints, multiple roots and a disconnected cycle.</remarks>
    [Fact]
    public void HierarchyMustBeOneConnectedTree()
    {
        var root = new MultiLevelHiscLevelSpec("top", Loops(), Loops());
        var a = Link("a");
        var b = Link("b");
        var x = new MultiLevelHiscLevelSpec("x", Loops(), Loops(), a, new[] { b });
        var y = new MultiLevelHiscLevelSpec("y", Loops(), Loops(), b, new[] { a });
        Assert.Throws<ArgumentException>(() => SynthesizeMultiLevelHisc(new[] { root, root }));
        Assert.Throws<ArgumentException>(() => SynthesizeMultiLevelHisc(new[] { root, x }));
        Assert.Throws<ArgumentException>(() => SynthesizeMultiLevelHisc(new[] { root, x, y }));
        Assert.Throws<ArgumentException>(() => SynthesizeMultiLevelHisc(Array.Empty<MultiLevelHiscLevelSpec>()));
    }

    /// <summary>Checks required inputs and disjointness of requests and answers.</summary>
    /// <remarks>Null event elements are invalid even in otherwise well-formed alphabets.</remarks>
    [Fact]
    public void InvalidArgumentsAreRejected()
    {
        var link = Link("test");
        var r = link.RequestEvents;
        var a = link.AnswerEvents;
        Assert.Throws<ArgumentNullException>(() => new InterfaceSpecification(null!, r, a));
        Assert.Throws<ArgumentNullException>(() => new InterfaceSpecification(Loops(), null!, a));
        Assert.Throws<ArgumentNullException>(() => new InterfaceSpecification(Loops(), r, null!));
        Assert.Throws<ArgumentNullException>(() => new InterfaceSpecification(Loops(), r, a, null!));
        Assert.Throws<ArgumentException>(() => new InterfaceSpecification(Loops(), r, r));
        Assert.Throws<ArgumentException>(() => new InterfaceSpecification(Loops(), new AbstractEvent[] { null! }, a));
        Assert.Throws<ArgumentNullException>(() => new LowLevelSubsystemSpec("child", Loops(), Loops(), null!));
        Assert.Throws<ArgumentNullException>(() => new MultiLevelHiscLevelSpec("top", null!, Loops()));
        Assert.Throws<ArgumentNullException>(() => ValidateInterfaceStructure(null!));
        Assert.Throws<ArgumentNullException>(() => VerifyHighLevelSubsystem(Loops(), null!, new[] { link }));
        Assert.Throws<ArgumentNullException>(() => VerifyLowLevelInterfaceConsistency(null!, Loops(), link));
        Assert.Throws<ArgumentNullException>(() => SynthesizeSerialHisc(Loops(), Loops(), Loops(), null!, link));
        Assert.Throws<ArgumentNullException>(() => SynthesizeParallelHisc(Loops(), Loops(), null!));
        Assert.Throws<ArgumentException>(() => SynthesizeParallelHisc(Loops(), Loops(), Array.Empty<LowLevelSubsystemSpec>()));
        Assert.Throws<ArgumentNullException>(() => SynthesizeMultiLevelHisc(null!));
    }
}
