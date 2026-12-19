#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets;

/// <summary>Specifies the static delay interval of a transition in a time Petri net.</summary>
/// <remarks>
/// In the model of P. Merlin and D. Farber (1976), delays are measured from enabling.
/// Both finite endpoints are included; positive infinity denotes the absence of a deadline.
/// </remarks>
public readonly struct FiringInterval
{
    /// <summary>Creates a closed firing interval, optionally unbounded above.</summary>
    /// <param name="EarliestFiringTime">The finite, nonnegative minimum delay.</param>
    /// <param name="LatestFiringTime">The maximum delay, possibly positive infinity.</param>
    /// <exception cref="ArgumentOutOfRangeException">A bound is NaN, the minimum is negative or
    /// infinite, or the maximum is less than the minimum.</exception>
    public FiringInterval(double EarliestFiringTime, double LatestFiringTime)
    {
        if (double.IsNaN(EarliestFiringTime) || double.IsInfinity(EarliestFiringTime) || EarliestFiringTime < 0)
            throw new ArgumentOutOfRangeException(nameof(EarliestFiringTime));
        if (double.IsNaN(LatestFiringTime) || LatestFiringTime < EarliestFiringTime)
            throw new ArgumentOutOfRangeException(nameof(LatestFiringTime));

        this.EarliestFiringTime = EarliestFiringTime;
        this.LatestFiringTime = LatestFiringTime;
    }

    /// <summary>Gets the minimum delay after enabling.</summary>
    public double EarliestFiringTime { get; }

    /// <summary>Gets the deadline after enabling, or positive infinity if there is none.</summary>
    public double LatestFiringTime { get; }
}

/// <summary>Equips a weighted place/transition net with an initial marking and static firing intervals.</summary>
/// <remarks>
/// Each enabled transition has one clock. A transition must fire by its deadline unless disabled first.
/// See P. Merlin and D. Farber, "Recoverability of Communication Protocols: Implications of a Theoretical
/// Study", IEEE Transactions on Communications 24(9), 1976, and B. Berthomieu and M. Diaz, "Modeling and
/// Verification of Time Dependent Systems Using Time Petri Nets", IEEE TSE 17(3), 259-273, 1991.
/// </remarks>
public sealed class TimePetriNet
{
    internal BehaviourNetIndex Index { get; }

    /// <summary>Creates a time Petri net, taking snapshots of the marking and interval assignments.</summary>
    /// <param name="net">The underlying weighted Petri net.</param>
    /// <param name="initialMarking">Finite initial token counts. Omitted places start empty.</param>
    /// <param name="intervals">Static delays by transition. Missing entries default to <c>[0, +infinity)</c>.</param>
    /// <exception cref="ArgumentNullException">The net or initial marking is null.</exception>
    /// <exception cref="ArgumentException">The marking contains omega or a place outside the net,
    /// or an interval refers to a transition outside the net.</exception>
    public TimePetriNet(PetriNet net, Marking initialMarking,
        IReadOnlyDictionary<Transition, FiringInterval>? intervals = null)
    {
        Net = net ?? throw new ArgumentNullException(nameof(net));
        ExtendedPetriNet.ValidateFiniteMarking(initialMarking, nameof(initialMarking));
        Index = new BehaviourNetIndex(net);
        foreach (var (place, _) in initialMarking.Values)
            if (!Index.PlaceToIndex.ContainsKey(place))
                throw new ArgumentException($"Unknown place '{place}'.", nameof(initialMarking));
        InitialMarking = new Marking(initialMarking.Values);

        var assignments = new Dictionary<Transition, FiringInterval>();
        foreach (var transition in Index.Transitions)
            assignments.Add(transition, new FiringInterval(0, double.PositiveInfinity));
        if (intervals != null)
        {
            foreach (var entry in intervals)
            {
                if (!assignments.ContainsKey(entry.Key))
                    throw new ArgumentException($"Unknown transition '{entry.Key}'.", nameof(intervals));
                assignments[entry.Key] = entry.Value;
            }
        }
        Intervals = new ReadOnlyDictionary<Transition, FiringInterval>(assignments);
    }

    /// <summary>Gets the underlying place/transition net.</summary>
    public PetriNet Net { get; }

    /// <summary>Gets the finite initial marking.</summary>
    public Marking InitialMarking { get; }

    /// <summary>Gets the static interval for every transition, including defaults.</summary>
    public IReadOnlyDictionary<Transition, FiringInterval> Intervals { get; }

    /// <summary>Explores reachable state classes under strong firing semantics.</summary>
    /// <param name="options">Optional exploration limits; null selects the defaults.</param>
    /// <returns>The Berthomieu-Diaz graph, possibly truncated at an exploration limit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The class limit is less than one.</exception>
    /// <remarks>Check <see cref="StateClassGraph.IsTruncated"/> before interpreting negative query results.</remarks>
    public StateClassGraph BuildStateClassGraph(StateClassGraphOptions? options = null) =>
        new StateClassGraph(this, options ?? new StateClassGraphOptions());
}
