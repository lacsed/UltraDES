#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.PetriNets;
using UltraDES.Systems;
using Xunit;
using PetriMarking = UltraDES.PetriNets.Marking;
using T = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>Exercises bounded verifier nets, including replay of both projections of a counterexample.</summary>
/// <remarks>Checks the finite-delay condition of Sampath et al. (1995) with the verifier of Cabasino et al. (2012).</remarks>
[Trait("Area", "PetriNet")]
public sealed class PetriDiagnosabilityVerifierTests
{
    /// <summary>A required alarm after a finite silent delay distinguishes every continuing faulty run.</summary>
    /// <remarks>Pre-fault cycles do not violate finite delay (Sampath et al., 1995).</remarks>
    [Fact]
    public void ForcedAlarmAfterSilentDelayIsDiagnosable()
    {
        var ready = new Place("ready");
        var failed = new Place("failed");
        var pending = new Place("pending");
        var tick = new T("tick");
        var fault = new T("fault");
        var delay = new T("delay");
        var alarm = new T("alarm");
        var net = Net((ready, tick, ready), (ready, fault, failed), (failed, delay, pending), (pending, alarm, ready));
        var m0 = PetriMarking.Of((ready, 1));
        var observable = new[] { tick, alarm };

        Assert.True(net.IsDiagnosable(m0, observable, new[] { fault }, out var witness));
        Assert.Null(witness);
        var result = net.CheckDiagnosability(m0, observable, new[] { fault });
        Assert.True(result.IsDiagnosable);
        Assert.Null(result.Witness);
        Assert.Equal(3, result.ClassResults["F"].VerifierStateCount);
    }

    /// <summary>Replays a nonempty observed prefix and a two-step cycle with an optional exit.</summary>
    /// <remarks>Indeterminate cycles need not be terminal components (Sampath et al., 1995).</remarks>
    [Fact]
    public void IndeterminateCycleProducesExecutableMatchingRuns()
    {
        var start = new Place("start");
        var ready = new Place("ready");
        var permit = new Place("permit");
        var left = new Place("left");
        var right = new Place("right");
        var enter = new T("enter");
        var fault = new T("fault");
        var begin = new T("begin");
        var forward = new T("forward");
        var back = new T("back");
        var exit = new T("exit");
        var net = new PetriNet(new[]
        {
            new Arc(start, enter), new Arc(enter, ready), new Arc(enter, permit), new Arc(permit, fault),
            new Arc(ready, fault), new Arc(fault, ready),
            new Arc(ready, begin), new Arc(begin, left), new Arc(left, forward), new Arc(forward, right),
            new Arc(right, back), new Arc(back, left), new Arc(left, exit)
        }, "Two-step cycle");
        var m0 = PetriMarking.Of((start, 1));
        var observable = new[] { enter, begin, forward, back, exit };
        var faults = new[] { fault };

        Assert.False(net.IsDiagnosable(m0, observable, faults, out var witness));
        Assert.NotNull(witness);
        Replay(net, m0, faults, AliasLabels(observable), witness);
        Assert.Equal(new[] { enter, begin }, witness.NormalPrefix);
        Assert.Equal(new[] { enter, fault, begin }, witness.FaultyPrefix);
        Assert.Equal(new[] { forward, back }, witness.FaultyCycle);
        Assert.Equal(new[] { "enter", "begin" }, witness.SharedObservablePrefix.Select(e => e.ToString()));
        Assert.Equal(new[] { "forward", "back" }, witness.SharedObservableCycle.Select(e => e.ToString()));
    }

    /// <summary>Distinct transitions can match by event value, including across a normal-only silent step.</summary>
    /// <remarks>The twin plant synchronizes observations, not transition names (Cabasino et al., 2012).</remarks>
    [Fact]
    public void SharedLabelsCreateAmbiguityThatUniqueLabelsRemove()
    {
        var start = new Place("start");
        var normal = new Place("normal");
        var waiting = new Place("waiting");
        var failed = new Place("failed");
        var choose = new T("choose");
        var fault = new T("fault");
        var good = new T("good");
        var reset = new T("reset");
        var bad = new T("bad");
        var net = Net((start, choose, normal), (start, fault, failed), (normal, good, waiting),
            (waiting, reset, normal), (failed, bad, failed));
        var m0 = PetriMarking.Of((start, 1));
        var labels = new Dictionary<T, AbstractEvent>
        {
            [good] = new Event("pulse", Controllability.Uncontrollable),
            [bad] = new Event("pulse", Controllability.Uncontrollable),
            [reset] = Epsilon.EpsilonEvent
        };
        var labeled = new LabeledPetriNet(net, labels, m0, finalMarkings: Array.Empty<PetriMarking>());
        var faults = new[] { fault };
        var result = labeled.CheckDiagnosability(faults);

        Assert.False(result.IsDiagnosable);
        var witness = Assert.IsType<PetriDiagnosabilityWitness>(result.Witness);
        Replay(net, m0, faults, labeled.Label, witness);
        Assert.Contains(choose, witness.NormalPrefix);
        Assert.Contains(good, witness.NormalCycle);
        Assert.Contains(reset, witness.NormalCycle);
        Assert.Equal(bad, Assert.Single(witness.FaultyCycle));
        Assert.Equal(labels[good], Assert.Single(witness.SharedObservableCycle));

        labels[bad] = new Event("alarm", Controllability.Uncontrollable);
        Assert.True(new LabeledPetriNet(net, labels, m0).CheckDiagnosability(faults).IsDiagnosable);
        Assert.True(net.CheckDiagnosability(m0, new[] { good, bad }, faults).IsDiagnosable);
    }

    /// <summary>The first fault enables a unique pulse; the second has no effect on that pulse.</summary>
    /// <remarks>A normal explanation for the second class must be allowed to use the first (Sampath et al., 1995).</remarks>
    [Fact]
    public void ClassesAreCheckedIndependentlyAndOtherFaultsRemainAvailable()
    {
        var start = new Place("start");
        var running = new Place("running");
        var armed = new Place("armed");
        var first = new T("first");
        var second = new T("second");
        var pulse = new T("pulse");
        var net = new PetriNet(new[]
        {
            new Arc(start, first), new Arc(first, running), new Arc(first, armed),
            new Arc(armed, second), new Arc(running, pulse), new Arc(pulse, running)
        }, "Two classes");
        var m0 = PetriMarking.Of((start, 1));
        var observable = new[] { pulse };
        var classes = new Dictionary<string, IEnumerable<T>>
        {
            ["second"] = new[] { second }, ["first"] = new[] { first }, ["both"] = new[] { first, second }
        };
        var result = net.CheckDiagnosability(observable, classes, new PetriDiagnosabilityOptions { InitialMarking = m0 });

        Assert.False(result.IsDiagnosable);
        Assert.Equal(new[] { "both", "first", "second" }, result.ClassResults.Keys);
        Assert.True(result.ClassResults["both"].IsDiagnosable);
        Assert.True(result.ClassResults["first"].IsDiagnosable);
        Assert.Null(result.ClassResults["first"].Witness);
        Assert.False(result.ClassResults["second"].IsDiagnosable);
        Assert.Equal("second", result.ClassResults["second"].ClassName);
        var witness = Assert.IsType<PetriDiagnosabilityWitness>(result.ClassResults["second"].Witness);
        Assert.Same(witness, result.Witness);
        Assert.Contains(first, witness.NormalPrefix);
        Replay(net, m0, classes["second"], AliasLabels(observable), witness);

        var labeled = net.ToLabeledPetriNet(m0, AliasLabels(observable));
        var labeledResult = labeled.CheckDiagnosability(classes);
        Assert.True(labeledResult.ClassResults["first"].IsDiagnosable);
        Assert.False(labeledResult.ClassResults["second"].IsDiagnosable);
    }

    /// <summary>A silent two-transition cycle is ambiguous even with no normal continuation.</summary>
    /// <remarks>Faulty progress need not be observable (Sampath et al., 1995).</remarks>
    [Fact]
    public void SilentFaultyCycleWithDeadlockedNormalCopyIsNotDiagnosable()
    {
        var start = new Place("start");
        var left = new Place("left");
        var right = new Place("right");
        var fault = new T("fault");
        var forward = new T("forward");
        var back = new T("back");
        var net = Net((start, fault, left), (left, forward, right), (right, back, left));
        var m0 = PetriMarking.Of((start, 1));
        var faults = new[] { fault };
        var result = net.CheckDiagnosability(Array.Empty<T>(), faults,
            new PetriDiagnosabilityOptions { InitialMarking = m0 });

        Assert.False(result.IsDiagnosable);
        var witness = Assert.IsType<PetriDiagnosabilityWitness>(result.Witness);
        Replay(net, m0, faults, _ => Epsilon.EpsilonEvent, witness);
        Assert.Empty(witness.NormalPrefix);
        Assert.Empty(witness.NormalCycle);
        Assert.Empty(witness.SharedObservablePrefix);
        Assert.Empty(witness.SharedObservableCycle);
        Assert.Equal(new[] { forward, back }, witness.FaultyCycle);
    }

    /// <summary>Only the normal component can loop after a finite faulty continuation.</summary>
    /// <remarks>A normal-only cycle does not increase faulty delay (Sampath et al., 1995).</remarks>
    [Fact]
    public void NormalOnlyLoopAndTransientFaultyProgressDoNotRefuteDiagnosability()
    {
        var start = new Place("start");
        var failed = new Place("failed");
        var done = new Place("done");
        var wait = new T("wait");
        var fault = new T("fault");
        var stop = new T("stop");
        var net = Net((start, wait, start), (start, fault, failed), (failed, stop, done));
        var result = net.CheckDiagnosability(PetriMarking.Of((start, 1)), Array.Empty<T>(), new[] { fault });

        Assert.True(result.IsDiagnosable);
        Assert.Null(result.Witness);
        Assert.Equal(3, result.ClassResults["F"].VerifierStateCount);
    }

    /// <summary>A silent fault that preserves both markings still creates a separate post-fault state.</summary>
    /// <remarks>The verifier tracks fault history, not just markings (Jiang et al., 2001).</remarks>
    [Fact]
    public void FaultFlagSeparatesIdenticalPairsAndStateLimitIsInclusivePerClass()
    {
        var place = new Place("p");
        var fault = new T("fault");
        var net = Net((place, fault, place));
        var m0 = PetriMarking.Of((place, 1));
        var faults = new[] { fault };
        var classes = new Dictionary<string, IEnumerable<T>> { ["A"] = faults, ["B"] = faults };
        var options = new PetriDiagnosabilityOptions { MaxVerifierStates = 2 };
        var result = net.CheckDiagnosability(m0, Array.Empty<T>(), classes, options);

        Assert.All(result.ClassResults.Values, item =>
        {
            Assert.Equal(2, item.VerifierStateCount);
            Assert.False(item.IsDiagnosable);
            var witness = Assert.IsType<PetriDiagnosabilityWitness>(item.Witness);
            Assert.Equal(fault, Assert.Single(witness.FaultyPrefix));
            Assert.Equal(fault, Assert.Single(witness.FaultyCycle));
        });
        Assert.Same(result.ClassResults["A"].Witness, result.Witness);
        options.MaxVerifierStates = 1;
        var error = Assert.Throws<StateSpaceLimitExceededException>(() =>
            net.CheckDiagnosability(m0, Array.Empty<T>(), faults, options));
        Assert.Equal(1L, error.Limit);
        options.MaxVerifierStates = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() => net.CheckDiagnosability(m0, Array.Empty<T>(), faults, options));
    }

    /// <summary>Tests weighted enabling, initial marking selection and value-based transition equality.</summary>
    /// <remarks>Both copies use the same weighted firing rule (Cabasino et al., 2012).</remarks>
    [Fact]
    public void WeightedFaultRequiresEnoughTokensAndExplicitMarkingTakesPrecedence()
    {
        var place = new Place("p");
        var fault = new T("fault");
        var net = new PetriNet(new[] { new Arc(place, fault, 2), new Arc(fault, place, 2) }, "Weighted");
        var faults = new[] { new T("fault"), fault };
        var silent = Array.Empty<T>();
        var one = PetriMarking.Of((place, 1));
        var two = PetriMarking.Of((place, 2));
        var options = new PetriDiagnosabilityOptions { InitialMarking = two };

        Assert.True(net.IsDiagnosable(silent, faults, out var witness));
        Assert.Null(witness);
        Assert.True(net.CheckDiagnosability(silent, faults).IsDiagnosable);
        Assert.True(net.CheckDiagnosability(one, silent, faults, options).IsDiagnosable);
        Assert.True(net.ToLabeledPetriNet(one).CheckDiagnosability(faults, options).IsDiagnosable);
        Assert.False(net.CheckDiagnosability(silent, faults, options).IsDiagnosable);
    }

    /// <summary>An observed fault can remain ambiguous only with a matching non-fault event.</summary>
    /// <remarks>Equal labels permit different synchronized transitions (Cabasino et al., 2012).</remarks>
    [Fact]
    public void ObservableFaultMustSynchronizeAndSetTheFaultFlag()
    {
        var place = new Place("p");
        var fault = new T("fault");
        var tick = new T("tick");
        var net = Net((place, fault, place), (place, tick, place));
        var m0 = PetriMarking.Of((place, 1));
        var faults = new[] { fault };
        var pulse = new Event("pulse", Controllability.Controllable);
        var labeled = net.ToLabeledPetriNet(m0, _ => pulse);
        var result = labeled.CheckDiagnosability(faults);

        Assert.False(result.IsDiagnosable);
        var witness = Assert.IsType<PetriDiagnosabilityWitness>(result.Witness);
        Replay(net, m0, faults, labeled.Label, witness);
        Assert.Equal(pulse, Assert.Single(witness.SharedObservablePrefix));
        Assert.True(net.CheckDiagnosability(m0, new[] { tick, fault }, faults).IsDiagnosable);
    }

    /// <summary>Empty and unreachable fault classes cannot have an ambiguous post-fault cycle.</summary>
    /// <remarks>The cycle must be reachable after an actual occurrence (Sampath et al., 1995).</remarks>
    [Fact]
    public void EmptyAndUnreachableClassesAreDiagnosableEvenWithSilentLoops()
    {
        var active = new Place("active");
        var idle = new Place("idle");
        var wait = new T("wait");
        var fault = new T("fault");
        var net = Net((active, wait, active), (idle, fault, idle));
        var labeled = net.ToLabeledPetriNet(PetriMarking.Of((active, 1)));
        var classes = new Dictionary<string, IEnumerable<T>>();
        var none = labeled.CheckDiagnosability(classes);
        Assert.True(none.IsDiagnosable);
        Assert.Empty(none.ClassResults);

        classes.Add("empty", Array.Empty<T>());
        classes.Add("unreachable", new[] { fault });
        var result = labeled.CheckDiagnosability(classes);
        Assert.True(result.IsDiagnosable);
        Assert.Null(result.Witness);
        Assert.All(result.ClassResults.Values, item => Assert.Equal(1, item.VerifierStateCount));
    }

    /// <summary>Rejects invalid observations, faults, class definitions and non-finite markings.</summary>
    /// <remarks>The verifier requires a well-defined pair of finite plant markings (Cabasino et al., 2012).</remarks>
    [Fact]
    public void InvalidInputsAreRejectedBeforeExploration()
    {
        var place = new Place("p");
        var fault = new T("fault");
        var net = Net((place, fault, place));
        var m0 = PetriMarking.Of((place, 1));
        var silent = Array.Empty<T>();
        var faults = new[] { fault };
        var unknown = new[] { new T("absent") };
        var labeled = net.ToLabeledPetriNet(m0);
        Assert.Throws<ArgumentNullException>(() => ((PetriNet)null!).CheckDiagnosability(silent, faults));
        Assert.Throws<ArgumentNullException>(() => ((LabeledPetriNet)null!).CheckDiagnosability(faults));
        Assert.Throws<ArgumentNullException>(() => net.CheckDiagnosability(null!, faults));
        Assert.Throws<ArgumentNullException>(() => labeled.CheckDiagnosability((IEnumerable<T>)null!));
        Assert.Throws<ArgumentNullException>(() => labeled.CheckDiagnosability((IReadOnlyDictionary<string, IEnumerable<T>>)null!));
        Assert.Throws<ArgumentException>(() => net.CheckDiagnosability(m0.With(place, null), silent, faults));
        Assert.Throws<ArgumentException>(() => net.CheckDiagnosability(unknown, faults));
        Assert.Throws<ArgumentException>(() => net.CheckDiagnosability(new T[] { null! }, faults));
        Assert.Throws<ArgumentException>(() => labeled.CheckDiagnosability(unknown));
        Assert.Throws<ArgumentException>(() => labeled.CheckDiagnosability(new T[] { null! }));
        Assert.Throws<ArgumentException>(() => labeled.CheckDiagnosability(
            new Dictionary<string, IEnumerable<T>> { [string.Empty] = faults }));
        Assert.Throws<ArgumentException>(() => labeled.CheckDiagnosability(
            new Dictionary<string, IEnumerable<T>> { ["F"] = null! }));
    }

    private static PetriNet Net(params (Place From, T Transition, Place To)[] steps) =>
        new PetriNet(steps.SelectMany(s => new[] { new Arc(s.From, s.Transition), new Arc(s.Transition, s.To) }),
            "Verifier example");

    private static Func<T, AbstractEvent> AliasLabels(IEnumerable<T> observable) =>
        t => observable.Contains(t) ? new Event(t.Alias, Controllability.Controllable) : Epsilon.EpsilonEvent;

    private static void Replay(PetriNet net, PetriMarking m0, IEnumerable<T> faults, Func<T, AbstractEvent> label,
        PetriDiagnosabilityWitness witness)
    {
        var faultSet = new HashSet<T>(faults);
        Assert.DoesNotContain(witness.NormalPrefix.Concat(witness.NormalCycle), faultSet.Contains);
        Assert.Contains(witness.FaultyPrefix, faultSet.Contains);
        Assert.NotEmpty(witness.FaultyCycle);

        IEnumerable<AbstractEvent> Observe(IEnumerable<T> path) =>
            path.Select(label).Where(e => !e.Equals(Epsilon.EpsilonEvent));

        void CheckRun(IReadOnlyList<T> prefix, IReadOnlyList<T> cycle)
        {
            var entry = net.Fire(m0, prefix);
            var afterCycle = net.Fire(entry, cycle);
            Assert.True(entry.Equals(afterCycle), $"Cycle changed the marking from {entry} to {afterCycle}.");
            Assert.Equal(witness.SharedObservablePrefix, Observe(prefix));
            Assert.Equal(witness.SharedObservableCycle, Observe(cycle));
        }

        CheckRun(witness.NormalPrefix, witness.NormalCycle);
        CheckRun(witness.FaultyPrefix, witness.FaultyCycle);
    }
}
