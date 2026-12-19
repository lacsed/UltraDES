#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets;

/// <summary>Optional resource limits for target-directed backward coverability.</summary>
/// <remarks>
/// The backward procedure of Abdulla, Čerāns, Jonsson and Tsay (LICS 1996) terminates by
/// well-quasi-ordering, but its finite basis can be large. Exceeding a limit throws
/// <see cref="InvalidOperationException"/> and never constitutes a negative decision.
/// </remarks>
public sealed class BackwardCoverabilityOptions
{
    /// <summary>Creates options with both search limits disabled.</summary>
    public BackwardCoverabilityOptions() { }

    /// <summary>Gets or sets the maximum number of active basis elements to expand.</summary>
    /// <value>A positive integer, or <see langword="null"/> for no explicit limit.</value>
    /// <remarks>Testing the initial marking against the target generators costs no iterations.</remarks>
    public int? MaxIterations { get; set; }

    /// <summary>Gets or sets the maximum number of simultaneous minimal basis elements.</summary>
    /// <value>A positive integer, or <see langword="null"/> for no explicit limit.</value>
    /// <remarks>Applies during target insertion as well as expansion, after removing dominated elements.</remarks>
    public int? MaxBasisSize { get; set; }
}

/// <summary>The decision, verified forward witness and backward basis for a coverability query.</summary>
/// <remarks>
/// The basis generates an upward-closed set of possible starting markings (Finkel and
/// Schnoebelen, 2001), not the downward closure of reachable markings used in a forward graph.
/// All returned markings include every place of the net, with omitted counts normalized to zero.
/// </remarks>
public sealed class BackwardCoverabilityResult
{
    internal BackwardCoverabilityResult(Marking initialMarking, Marking target, Marking? reachedMarking,
        IReadOnlyList<Transition> witness, IReadOnlyList<Marking> basis, int iterations)
    {
        InitialMarking = initialMarking;
        Target = target;
        ReachedMarking = reachedMarking;
        WitnessSequence = witness;
        MinimalBasis = basis;
        Iterations = iterations;
    }

    /// <summary>Gets whether some reachable marking covers a target generator.</summary>
    public bool IsCoverable => ReachedMarking is not null;

    /// <summary>Gets the generator covered by the witness, or the first supplied generator on failure.</summary>
    public Marking Target { get; }

    /// <summary>Gets the starting marking from which the witness was verified.</summary>
    public Marking InitialMarking { get; }

    /// <summary>Gets the transitions in forward firing order.</summary>
    /// <remarks>Empty both on failure and when the initial marking already covers the target.</remarks>
    public IReadOnlyList<Transition> WitnessSequence { get; }

    /// <summary>Gets the exact marking reached by the witness, or <see langword="null"/> on failure.</summary>
    public Marking? ReachedMarking { get; }

    /// <summary>Gets the componentwise minimal backward generators in lexicographic place order.</summary>
    /// <remarks>
    /// On success this is the antichain at early termination. On failure it generates the entire
    /// fixed point of markings from which the target can be covered (Abdulla et al., 1996).
    /// </remarks>
    public IReadOnlyList<Marking> MinimalBasis { get; }

    /// <summary>Gets the number of active elements whose expansion started, excluding pruned queue entries.</summary>
    public int Iterations { get; }

    /// <summary>Gets the number of elements in <see cref="MinimalBasis"/> at termination.</summary>
    public int BasisSize => MinimalBasis.Count;
}

/// <summary>Decides coverability of upward-closed targets without constructing a forward graph.</summary>
/// <remarks>
/// <para>
/// For a generator <c>m</c> and transition <c>t</c>, the least marking enabling <c>t</c>
/// and reaching a marking above <c>m</c> is <c>pre(t) + max(0, m - post(t))</c> componentwise.
/// Monotonicity permits discarding any generator above another. Each insertion strictly enlarges
/// the upward closure, so Dickson's lemma guarantees termination even for unbounded nets.
/// </para>
/// <para>
/// References: P. A. Abdulla, K. Čerāns, B. Jonsson and Y.-K. Tsay, "General Decidability Theorems
/// for Infinite-State Systems", LICS 1996, pp. 313–321; A. Finkel and P. Schnoebelen,
/// "Well-structured transition systems everywhere!", Theoretical Computer Science 256, 2001, pp. 63–92.
/// </para>
/// </remarks>
public static class PetriBackwardCoverability
{
    /// <summary>Checks coverability from the all-zero marking and returns a forward witness.</summary>
    /// <param name="net">The weighted place/transition net.</param>
    /// <param name="target">A finite lower bound on the final marking.</param>
    /// <param name="witness">A verified firing sequence on success, or an empty list on failure.</param>
    /// <returns>Whether a reachable marking covers <paramref name="target"/>.</returns>
    /// <remarks>A bare <see cref="PetriNet"/> stores no initial marking. Supply one explicitly for a marked net.</remarks>
    public static bool IsCoverableBackward(this PetriNet net, Marking target, out IReadOnlyList<Transition> witness) =>
        net.IsCoverableBackward(Marking.Of(), target, out witness);

    /// <summary>Checks coverability from a supplied marking and returns a forward witness.</summary>
    /// <param name="net">The weighted place/transition net.</param>
    /// <param name="m0">The finite initial marking.</param>
    /// <param name="target">A finite lower bound on the final marking.</param>
    /// <param name="witness">A verified firing sequence on success, or an empty list on failure.</param>
    /// <returns>Whether a marking reachable from <paramref name="m0"/> covers <paramref name="target"/>.</returns>
    /// <remarks>As in Abdulla et al. (1996), the search stops at the first proof of membership.</remarks>
    public static bool IsCoverableBackward(this PetriNet net, Marking m0, Marking target,
        out IReadOnlyList<Transition> witness)
    {
        var result = net.CheckCoverabilityBackward(m0, target);
        witness = result.WitnessSequence;
        return result.IsCoverable;
    }

    /// <summary>Checks a single target from the all-zero marking.</summary>
    /// <param name="net">The weighted place/transition net.</param>
    /// <param name="target">A finite lower bound on the final marking.</param>
    /// <param name="options">Optional search limits.</param>
    /// <returns>The decision, backward basis and, on success, a verified witness.</returns>
    /// <remarks>A bare <see cref="PetriNet"/> has no stored initial marking.</remarks>
    public static BackwardCoverabilityResult CheckCoverabilityBackward(this PetriNet net, Marking target,
        BackwardCoverabilityOptions? options = null) => net.CheckCoverabilityBackward(Marking.Of(), target, options);

    /// <summary>Checks a union of upward-closed targets from the all-zero marking.</summary>
    /// <param name="net">The weighted place/transition net.</param>
    /// <param name="targetBasis">A nonempty finite sequence of finite generators.</param>
    /// <param name="options">Optional search limits.</param>
    /// <returns>The decision for the union and a verified witness if any generator can be covered.</returns>
    /// <remarks>A bare <see cref="PetriNet"/> has no stored initial marking.</remarks>
    public static BackwardCoverabilityResult CheckCoverabilityBackward(this PetriNet net,
        IEnumerable<Marking> targetBasis, BackwardCoverabilityOptions? options = null) =>
        net.CheckCoverabilityBackward(Marking.Of(), targetBasis, options);

    /// <summary>Checks a single target from a supplied marking.</summary>
    /// <param name="net">The weighted place/transition net.</param>
    /// <param name="m0">The finite initial marking.</param>
    /// <param name="target">A finite lower bound on the final marking.</param>
    /// <param name="options">Optional search limits.</param>
    /// <returns>The decision, backward basis and, on success, a verified witness.</returns>
    /// <remarks>Coverability allows surplus tokens; it does not require exact reachability (Finkel and Schnoebelen, 2001).</remarks>
    public static BackwardCoverabilityResult CheckCoverabilityBackward(this PetriNet net, Marking m0,
        Marking target, BackwardCoverabilityOptions? options = null)
    {
        if (target is null) throw new ArgumentNullException(nameof(target));
        return net.CheckCoverabilityBackward(m0, new[] { target }, options);
    }

    /// <summary>Checks whether any of the given lower bounds can be covered from a supplied marking.</summary>
    /// <param name="net">The weighted place/transition net.</param>
    /// <param name="m0">The finite initial marking.</param>
    /// <param name="targetBasis">A nonempty finite sequence of finite generators, possibly redundant.</param>
    /// <param name="options">Optional search limits. Both limits are disabled by default.</param>
    /// <returns>The decision for the union, the backward antichain and a verified witness on success.</returns>
    /// <exception cref="ArgumentNullException">The net, initial marking, basis or a generator is null.</exception>
    /// <exception cref="ArgumentException">The basis is empty or a marking contains omega or a foreign place.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A supplied limit is not positive.</exception>
    /// <exception cref="InvalidOperationException">A search limit was exceeded or witness verification failed.</exception>
    /// <exception cref="OverflowException">A basis or replay marking exceeds the token range of <see cref="Marking"/>.</exception>
    /// <remarks>
    /// The backward worklist (Abdulla et al., 1996) examines transitions in ordinal alias order.
    /// Following predecessor links gives the firing order directly; the witness need not be shortest.
    /// </remarks>
    public static BackwardCoverabilityResult CheckCoverabilityBackward(this PetriNet net, Marking m0,
        IEnumerable<Marking> targetBasis, BackwardCoverabilityOptions? options = null)
    {
        if (net is null) throw new ArgumentNullException(nameof(net));
        if (m0 is null) throw new ArgumentNullException(nameof(m0));
        if (targetBasis is null) throw new ArgumentNullException(nameof(targetBasis));
        int maxIterations = options?.MaxIterations ?? int.MaxValue;
        int maxBasisSize = options?.MaxBasisSize ?? int.MaxValue;
        if (maxIterations < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxIterations must be positive.");
        if (maxBasisSize < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxBasisSize must be positive.");

        var index = new BehaviourNetIndex(net);
        var initial = FiniteVector(index, m0, nameof(m0));
        var basis = new List<BasisNode>();
        var frontier = new Queue<BasisNode>();
        long[]? firstTarget = null;
        foreach (var target in targetBasis)
        {
            if (target is null) throw new ArgumentNullException(nameof(targetBasis), "A generator is null.");
            var vector = FiniteVector(index, target, nameof(targetBasis));
            firstTarget ??= vector;
            Insert(vector);
        }
        var fallbackTarget = firstTarget ??
            throw new ArgumentException("At least one target generator is required.", nameof(targetBasis));

        int iterations = 0;
        foreach (var root in basis)
        {
            if (BehaviourNetIndex.IsLessOrEqual(root.Vector, initial))
                return Finish(root);
            frontier.Enqueue(root);
        }

        while (frontier.Count > 0)
        {
            var node = frontier.Dequeue();
            if (!node.Active) continue;
            if (iterations == maxIterations)
                throw new InvalidOperationException($"Backward coverability exceeded MaxIterations ({maxIterations}).");
            iterations++;

            for (int t = 0; t < index.Transitions.Length; t++)
            {
                var pred = Predecessor(index, node.Vector, t);
                if (pred is null) continue;
                var child = Insert(pred, node, t);
                if (child is null) continue;
                if (BehaviourNetIndex.IsLessOrEqual(pred, initial))
                    return Finish(child);
                frontier.Enqueue(child);
            }
        }

        return Finish(null);

        BasisNode? Insert(long[] vector, BasisNode? parent = null, int transitionIndex = -1)
        {
            foreach (var existing in basis)
                if (BehaviourNetIndex.IsLessOrEqual(existing.Vector, vector))
                    return null;

            // Keep the links of pruned nodes intact: a descendant may still need their firing suffix.
            basis.RemoveAll(existing =>
            {
                if (!BehaviourNetIndex.IsLessOrEqual(vector, existing.Vector)) return false;
                existing.Active = false;
                return true;
            });
            if (basis.Count == maxBasisSize)
                throw new InvalidOperationException($"Backward coverability exceeded MaxBasisSize ({maxBasisSize}).");
            var candidate = new BasisNode(vector, parent, transitionIndex);
            basis.Add(candidate);
            return candidate;
        }

        BackwardCoverabilityResult Finish(BasisNode? match)
        {
            var witness = new List<Transition>();
            Marking? reached = null;
            var target = fallbackTarget;
            if (match is not null)
            {
                var current = initial;
                while (match.Parent is BasisNode parent)
                {
                    int t = match.TransitionIndex;
                    if (!index.IsEnabledOmega(current, t))
                        throw new InvalidOperationException("The backward witness contains a disabled transition.");
                    current = index.FireOmega(current, t);
                    witness.Add(index.Transitions[t]);
                    match = parent;
                }
                target = match.Vector;
                if (!BehaviourNetIndex.IsLessOrEqual(target, current))
                    throw new InvalidOperationException("The backward witness does not cover its target.");
                reached = index.ToMarking(current);
            }

            basis.Sort((a, b) => BehaviourNetIndex.CompareOmegaLex(a.Vector, b.Vector));
            // Keep wide intermediates for dominance tests; never truncate a returned generator to uint.
            var markings = basis.ConvertAll(n =>
            {
                for (int p = 0; p < n.Vector.Length; p++)
                    if (n.Vector[p] > uint.MaxValue)
                        throw new OverflowException($"Backward basis exceeds UInt32.MaxValue at '{index.Places[p]}'.");
                return index.ToMarking(n.Vector);
            });
            return new BackwardCoverabilityResult(index.ToMarking(initial), index.ToMarking(target), reached,
                witness.AsReadOnly(), markings.AsReadOnly(), iterations);
        }
    }

    private static long[] FiniteVector(BehaviourNetIndex index, Marking marking, string parameter)
    {
        foreach (var (place, count) in marking.Values)
        {
            if (!index.PlaceToIndex.ContainsKey(place))
                throw new ArgumentException($"Place '{place}' does not belong to the net.", parameter);
            if (!count.HasValue)
                throw new ArgumentException($"Place '{place}' must have a finite token count.", parameter);
        }
        return index.ToOmegaVector(marking);
    }

    private static long[]? Predecessor(BehaviourNetIndex index, long[] demand, int t)
    {
        // Without an output to a demanded place the predecessor is already above this generator.
        long[]? pred = null;
        // Subtract outputs before restoring inputs: even a balanced self-loop requires its full input.
        foreach (var (p, weight) in index.Post[t])
        {
            if (demand[p] == 0) continue;
            pred ??= (long[])demand.Clone();
            pred[p] = Math.Max(0L, demand[p] - weight);
        }
        if (pred is null) return null;
        foreach (var (p, weight) in index.Pre[t])
            pred[p] = checked(pred[p] + weight);
        return pred;
    }

    private sealed class BasisNode
    {
        internal readonly long[] Vector;
        internal readonly BasisNode? Parent;
        internal readonly int TransitionIndex;
        internal bool Active = true;

        internal BasisNode(long[] vector, BasisNode? parent, int transitionIndex)
        {
            Vector = vector;
            Parent = parent;
            TransitionIndex = transitionIndex;
        }
    }
}
