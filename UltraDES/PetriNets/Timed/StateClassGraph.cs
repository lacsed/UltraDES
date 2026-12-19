#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets;

/// <summary>Represents closed difference constraints on firing delays with reference variable zero.</summary>
/// <remarks>
/// Entry <c>[i,j]</c> bounds <c>theta_i - theta_j</c> from above. Floyd-Warshall closure gives
/// the tightest implied bounds for a consistent domain. See D. L. Dill, "Timing Assumptions and
/// Verification of Finite-State Concurrent Systems", LNCS 407, 1989.
/// </remarks>
public sealed class DifferenceBoundMatrix : IEquatable<DifferenceBoundMatrix>
{
    private const double Epsilon = 1e-9;
    private readonly double[,] _bounds;

    // Internal callers transfer ownership of the array.
    internal DifferenceBoundMatrix(double[,] bounds)
    {
        _bounds = bounds;
        IsConsistent = Close(bounds);
    }

    /// <summary>Copies and canonicalizes a square matrix of upper bounds.</summary>
    /// <param name="bounds">Bounds including the reference row and column. Use positive infinity for no bound.</param>
    /// <returns>A closed matrix, or a matrix with <see cref="IsConsistent"/> false for an empty domain.</returns>
    /// <exception cref="ArgumentNullException">The matrix is null.</exception>
    /// <exception cref="ArgumentException">The matrix is empty, nonsquare or contains NaN or negative infinity.</exception>
    public static DifferenceBoundMatrix Canonicalize(double[,] bounds)
    {
        if (bounds is null) throw new ArgumentNullException(nameof(bounds));
        if (bounds.Length == 0 || bounds.GetLength(0) != bounds.GetLength(1))
            throw new ArgumentException("A nonempty square matrix is required.", nameof(bounds));
        foreach (double bound in bounds)
            if (double.IsNaN(bound) || double.IsNegativeInfinity(bound))
                throw new ArgumentException("Expected finite bounds or positive infinity.", nameof(bounds));
        return new DifferenceBoundMatrix((double[,])bounds.Clone());
    }

    /// <summary>Gets the number of rows (and columns), including the reference variable.</summary>
    public int Dimension => _bounds.GetLength(0);

    /// <summary>Gets whether the domain has no negative cycle below the absolute tolerance of 1e-9.</summary>
    public bool IsConsistent { get; }

    /// <summary>Gets the upper bound on the difference between two variables.</summary>
    /// <param name="i">The minuend index, with zero denoting the reference.</param>
    /// <param name="j">The subtrahend index, with zero denoting the reference.</param>
    /// <value>The bound, or positive infinity if unbounded.</value>
    public double this[int i, int j] => _bounds[i, j];

    private static bool Close(double[,] d)
    {
        int n = d.GetLength(0);
        for (int i = 0; i < n; i++)
        {
            if (d[i, i] < -Epsilon) return false;
            d[i, i] = 0;
        }

        for (int k = 0; k < n; k++)
        for (int i = 0; i < n; i++)
        {
            if (double.IsPositiveInfinity(d[i, k])) continue;
            for (int j = 0; j < n; j++)
            {
                if (double.IsPositiveInfinity(d[k, j])) continue;
                double via = d[i, k] + d[k, j];
                if (via >= d[i, j]) continue;
                if (i == j)
                {
                    // Do not amplify round-off on a zero-length cycle.
                    if (via < -Epsilon)
                    {
                        d[i, i] = via;
                        return false;
                    }
                }
                else d[i, j] = via;
            }
        }
        return true;
    }

    internal DifferenceBoundMatrix RequireFirst(int fired)
    {
        var constrained = (double[,])_bounds.Clone();
        for (int j = 1; j < Dimension; j++)
            constrained[fired, j] = Math.Min(0, constrained[fired, j]);
        return new DifferenceBoundMatrix(constrained);
    }

    /// <summary>Compares the consistency, dimensions and canonical bounds of two matrices.</summary>
    /// <param name="other">The matrix to compare.</param>
    /// <returns>True if the respective bounds agree to nine decimal places.</returns>
    /// <remarks>Quantizing only comparison keys keeps equality transitive without rounding elapsed delays.</remarks>
    public bool Equals(DifferenceBoundMatrix? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Dimension != other.Dimension || IsConsistent != other.IsConsistent) return false;
        for (int i = 0; i < Dimension; i++)
        for (int j = 0; j < Dimension; j++)
            if (Math.Round(this[i, j], 9) != Math.Round(other[i, j], 9)) return false;
        return true;
    }

    /// <summary>Compares this matrix with an object.</summary>
    /// <param name="obj">The object to compare.</param>
    /// <returns>True for an equivalent difference bound matrix.</returns>
    public override bool Equals(object? obj) => Equals(obj as DifferenceBoundMatrix);

    /// <summary>Hashes the same rounded bounds used by matrix equality.</summary>
    /// <returns>A hash code for this domain.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsConsistent);
        foreach (double bound in _bounds) hash.Add(Math.Round(bound, 9));
        return hash.ToHashCode();
    }
}

/// <summary>A reachable marking paired with a canonical domain of relative firing delays.</summary>
/// <remarks>
/// In the state classes of Berthomieu and Diaz (1991), two visits to one marking may admit
/// different continuations. Equality therefore includes the domain and its variable order.
/// </remarks>
public sealed class StateClass : IEquatable<StateClass>
{
    private readonly int _hashCode;

    internal StateClass(Marking marking, List<Transition> enabled, DifferenceBoundMatrix domain)
    {
        Marking = marking;
        EnabledTransitions = enabled.AsReadOnly();
        Domain = domain;
        _hashCode = HashCode.Combine(marking, domain);
    }

    /// <summary>Gets the common token distribution of the states in this class.</summary>
    public Marking Marking { get; }

    /// <summary>Gets structurally enabled transitions in ordinal alias order.</summary>
    /// <remarks>Transition at index <c>i</c> uses variable <c>i + 1</c> in the domain. It need not be firable next.</remarks>
    public IReadOnlyList<Transition> EnabledTransitions { get; }

    /// <summary>Gets the canonical DBM of remaining firing delays, including reference variable zero.</summary>
    public DifferenceBoundMatrix Domain { get; }

    /// <summary>Compares the marking, variable order and canonical domain.</summary>
    /// <param name="other">The class to compare.</param>
    /// <returns>True if both classes describe the same marking and firing constraints.</returns>
    public bool Equals(StateClass? other) => ReferenceEquals(this, other) ||
        (other != null && Marking.Equals(other.Marking) && Domain.Equals(other.Domain) &&
         EnabledTransitions.SequenceEqual(other.EnabledTransitions));

    /// <summary>Compares this state class with an object.</summary>
    /// <param name="obj">The object to compare.</param>
    /// <returns>True if the object is an equivalent state class.</returns>
    public override bool Equals(object? obj) => Equals(obj as StateClass);

    /// <summary>Hashes the marking and canonical domain.</summary>
    /// <returns>A hash code for this state class.</returns>
    public override int GetHashCode() => _hashCode;
}

/// <summary>A transition firing between two state classes.</summary>
/// <remarks>Edges record firing order, not a particular delay (Berthomieu and Diaz, 1991).</remarks>
public sealed class StateClassEdge
{
    internal StateClassEdge(StateClass source, Transition transition, StateClass target)
    {
        Source = source;
        Transition = transition;
        Target = target;
    }

    /// <summary>Gets the class before firing.</summary>
    public StateClass Source { get; }

    /// <summary>Gets the fired transition.</summary>
    public Transition Transition { get; }

    /// <summary>Gets the class after firing.</summary>
    public StateClass Target { get; }
}

/// <summary>Limits breadth-first exploration of a time Petri net.</summary>
/// <remarks>These are exploration limits, not additional enabling conditions in Merlin's model (1976).</remarks>
public sealed class StateClassGraphOptions
{
    /// <summary>Gets or sets the maximum number of distinct classes, including the initial class. Must be positive.</summary>
    public int MaxClasses { get; set; } = 100_000;

    /// <summary>Gets or sets the inclusive per-place token limit, or null for the full unsigned 32-bit range.</summary>
    /// <remarks>If the initial marking exceeds the limit, only its class is retained and the graph is truncated.</remarks>
    public uint? MaxTokensPerPlace { get; set; }
}

/// <summary>Represents the reachable state classes and feasible firings of a time Petri net.</summary>
/// <remarks>
/// The construction follows B. Berthomieu and M. Diaz, "Modeling and Verification of Time Dependent
/// Systems Using Time Petri Nets", IEEE TSE 17(3), 259-273, 1991. Each edge first restricts the
/// domain to valuations where its transition fires first (ties allowed), then changes the time origin
/// to that firing. Queries on a truncated graph refer only to the retained classes and edges.
/// </remarks>
public sealed class StateClassGraph
{
    private readonly Dictionary<StateClass, StateClassEdge> _parents = new();
    private readonly Dictionary<(StateClass, Transition), StateClass> _successors = new();

    internal StateClassGraph(TimePetriNet net, StateClassGraphOptions options)
    {
        if (options.MaxClasses < 1) throw new ArgumentOutOfRangeException(nameof(options.MaxClasses));
        uint limit = options.MaxTokensPerPlace ?? uint.MaxValue;
        var index = net.Index;
        var initial = index.ToFiniteVector(net.InitialMarking);
        InitialClass = CreateClass(net, initial);
        var classes = new List<StateClass> { InitialClass };
        var edges = new List<StateClassEdge>();
        var known = new Dictionary<StateClass, StateClass> { [InitialClass] = InitialClass };

        // The append-only class list doubles as a breadth-first queue.
        bool initialExceedsLimit = initial.Any(count => count > limit);
        IsTruncated = initialExceedsLimit;
        for (int c = 0; !initialExceedsLimit && c < classes.Count; c++)
        {
            var source = classes[c];
            var tokens = index.ToFiniteVector(source.Marking);
            for (int f = 1; f <= source.EnabledTransitions.Count; f++)
            {
                var restricted = source.Domain.RequireFirst(f);
                if (!restricted.IsConsistent) continue;

                var transition = source.EnabledTransitions[f - 1];
                var candidate = Fire(net, source, tokens, f, restricted, limit);
                if (candidate is null)
                {
                    IsTruncated = true;
                    continue;
                }

                bool discovered = !known.TryGetValue(candidate, out var target);
                if (discovered)
                {
                    if (classes.Count >= options.MaxClasses)
                    {
                        IsTruncated = true;
                        continue;
                    }
                    target = candidate;
                    known.Add(target, target);
                    classes.Add(target);
                }

                var edge = new StateClassEdge(source, transition, target!);
                edges.Add(edge);
                _successors.Add((source, transition), edge.Target);
                if (discovered) _parents.Add(edge.Target, edge);
            }
        }
        Classes = classes.AsReadOnly();
        Edges = edges.AsReadOnly();
        ReachableMarkings = classes.Select(c => c.Marking).Distinct().ToList().AsReadOnly();
    }

    /// <summary>Gets the initial marking and its domain of static intervals.</summary>
    public StateClass InitialClass { get; }

    /// <summary>Gets all discovered classes in breadth-first order.</summary>
    public IReadOnlyList<StateClass> Classes { get; }

    /// <summary>Gets all retained firings, ordered by source discovery and then transition alias.</summary>
    public IReadOnlyList<StateClassEdge> Edges { get; }

    /// <summary>Gets the distinct markings represented by the discovered classes.</summary>
    public IReadOnlyList<Marking> ReachableMarkings { get; }

    /// <summary>Gets whether a class or token limit prevented complete exploration.</summary>
    /// <remarks>Truncation alone does not establish unboundedness.</remarks>
    public bool IsTruncated { get; }

    private static StateClass? Fire(TimePetriNet net, StateClass source, uint[] tokens,
        int fired, DifferenceBoundMatrix restricted, uint limit)
    {
        var index = net.Index;
        int t = index.TransitionToIndex[source.EnabledTransitions[fired - 1]];
        var next = (uint[])tokens.Clone();
        foreach (var (place, weight) in index.Pre[t]) next[place] -= weight;

        // At M - pre(t), record the old DBM indices of the surviving clocks. Even when
        // multiple tokens enabled t, its own firing always starts a fresh interval.
        var persistent = new Dictionary<Transition, int>();
        for (int j = 1; j <= source.EnabledTransitions.Count; j++)
        {
            var other = source.EnabledTransitions[j - 1];
            if (j != fired && index.IsEnabledFinite(next, index.TransitionToIndex[other]))
                persistent.Add(other, j);
        }

        foreach (var (place, weight) in index.Post[t])
        {
            if (weight > limit - next[place]) return null;
            next[place] += weight;
        }
        return CreateClass(net, next, restricted, fired, persistent);
    }

    private static StateClass CreateClass(TimePetriNet net, uint[] tokens,
        DifferenceBoundMatrix? restricted = null, int fired = 0, Dictionary<Transition, int>? persistent = null)
    {
        var index = net.Index;
        var enabled = new List<Transition>();
        for (int t = 0; t < index.Transitions.Length; t++)
            if (index.IsEnabledFinite(tokens, t)) enabled.Add(index.Transitions[t]);

        int n = enabled.Count + 1;
        var bounds = new double[n, n];
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
            if (i != j) bounds[i, j] = double.PositiveInfinity;

        for (int i = 1; i < n; i++)
        {
            var transition = enabled[i - 1];
            if (restricted is null || persistent is null || !persistent.TryGetValue(transition, out int old))
            {
                var interval = net.Intervals[transition];
                bounds[0, i] = -interval.EarliestFiringTime;
                bounds[i, 0] = interval.LatestFiringTime;
                continue;
            }

            // Closure already eliminated paths through discarded variables. Use theta_f as
            // the new origin and retain all differences, not just the marginal intervals.
            bounds[i, 0] = Math.Max(0, restricted[old, fired]);
            bounds[0, i] = restricted[fired, old];
            for (int j = 1; j < i; j++)
            {
                if (!persistent.TryGetValue(enabled[j - 1], out int other)) continue;
                bounds[i, j] = restricted[old, other];
                bounds[j, i] = restricted[other, old];
            }
        }
        return new StateClass(index.ToMarking(tokens), enabled, new DifferenceBoundMatrix(bounds));
    }

    /// <summary>Looks for a reachable class with the specified token counts.</summary>
    /// <param name="target">The target marking, with absent places treated as empty.</param>
    /// <param name="witness">A shortest firing sequence to the marking, or an empty list on failure.</param>
    /// <returns>True if the graph contains the target marking.</returns>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    public bool IsMarkingReachable(Marking target, out IReadOnlyList<Transition> witness)
    {
        if (target is null) throw new ArgumentNullException(nameof(target));
        var found = Classes.FirstOrDefault(c => c.Marking.Equals(target));
        witness = Witness(found);
        return found != null;
    }

    /// <summary>Finds a reachable class in which no transition can fire.</summary>
    /// <param name="deadlockClass">The first deadlock in breadth-first order, or null if none was found.</param>
    /// <param name="witness">A shortest firing sequence to the deadlock, or an empty list on failure.</param>
    /// <returns>True if a deadlock was discovered.</returns>
    /// <remarks>A nonempty consistent domain always admits a first firing when a transition is enabled.
    /// A class whose successors were pruned by a limit is therefore not mistaken for a deadlock.</remarks>
    public bool HasDeadlock(out StateClass? deadlockClass, out IReadOnlyList<Transition> witness)
    {
        deadlockClass = Classes.FirstOrDefault(c => c.EnabledTransitions.Count == 0);
        witness = Witness(deadlockClass);
        return deadlockClass != null;
    }

    private IReadOnlyList<Transition> Witness(StateClass? target)
    {
        var path = new List<Transition>();
        while (target != null && _parents.TryGetValue(target, out var edge))
        {
            path.Add(edge.Transition);
            target = edge.Source;
        }
        path.Reverse();
        return path.AsReadOnly();
    }

    /// <summary>Checks whether a sequence labels a path from the initial class.</summary>
    /// <param name="sequence">Transitions in firing order, possibly empty.</param>
    /// <returns>True if every firing is feasible along the path in the explored graph.</returns>
    /// <exception cref="ArgumentNullException">The sequence is null.</exception>
    public bool FiringSequenceIsFeasible(IEnumerable<Transition> sequence)
    {
        if (sequence is null) throw new ArgumentNullException(nameof(sequence));
        var current = InitialClass;
        foreach (var transition in sequence)
        {
            if (!_successors.TryGetValue((current, transition), out var target)) return false;
            current = target;
        }
        return true;
    }
}
