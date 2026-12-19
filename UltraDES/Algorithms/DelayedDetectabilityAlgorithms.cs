using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>Computes observer bounds for strong, pair-specific and delayed state determination.</summary>
/// <remarks>
/// S. Shu, F. Lin and H. Ying, “Detectability of Discrete Event Systems,” IEEE TAC, 2007;
/// S. Shu and F. Lin, “Generalized Detectability for Discrete Event Systems,” Systems &amp; Control
/// Letters, 2011, and “Delayed Detectability of Discrete Event Systems,” IEEE TAC, 2013.
/// Bounds are inclusive and quantify over all feasible observations, including finite histories.
/// </remarks>
public static class DelayedDetectabilityAlgorithms
{
    /// <summary>Checks eventual permanent separation of every designated pair of states.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="distinguishablePairs">Pairs forbidden together in any sufficiently late estimate, in either order.</param>
    /// <param name="unobservableEvents">Events erased by the observation map.</param>
    /// <param name="witness">An observable path including a repeatable cycle and ending at a forbidden pair, or empty on success.</param>
    /// <returns>True if one finite bound suffices for all pairs.</returns>
    /// <remarks>Shu and Lin's (2011) strong D-detectability allows ambiguity outside the designated relation.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">An event or a pair component is null.</exception>
    public static bool IsDDetectable(DFA plant, IEnumerable<(AbstractState First, AbstractState Second)> distinguishablePairs,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> witness)
    {
        if (distinguishablePairs == null) throw new ArgumentNullException(nameof(distinguishablePairs));
        var pairs = distinguishablePairs.ToArray();
        if (pairs.Any(p => p.First == null || p.Second == null))
            throw new ArgumentException("Pair components cannot be null.", nameof(distinguishablePairs));
        return Bound(plant, unobservableEvents,
            set => pairs.Any(p => set.Contains(p.First) && set.Contains(p.Second)), out witness).HasValue;
    }

    /// <summary>Computes the first observation count from which every estimate is a singleton.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="unobservableEvents">Events erased by the observation map.</param>
    /// <param name="witness">An observable path through a cycle to ambiguity, or empty for a finite bound.</param>
    /// <returns>Zero if never ambiguous, null for unbounded ambiguity, otherwise one plus the latest ambiguous length.</returns>
    /// <remarks>For the strong property of Shu, Lin and Ying (2007), even a singleton cycle
    /// matters if it can be followed by an ambiguous observation.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The event collection contains null.</exception>
    public static int? ComputeMinimumDetectionDelay(DFA plant, IEnumerable<AbstractEvent> unobservableEvents,
        out IReadOnlyList<AbstractEvent> witness)
    {
        return Bound(plant, unobservableEvents, set => set.Count > 1, out witness);
    }

    private static int? Bound(DFA plant, IEnumerable<AbstractEvent> unobservableEvents,
        Func<HashSet<AbstractState>, bool> ambiguous, out IReadOnlyList<AbstractEvent> witness)
    {
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        var observer = ProjectionSearch.Forward(plant, hidden);
        var bounds = LongestPaths(observer);
        witness = Array.Empty<AbstractEvent>();
        var delay = 0;
        for (var i = 0; i < observer.Estimates.Count; i++)
        {
            if (!ambiguous(observer.Estimates[i])) continue;
            if (bounds.Length[i] is not int length)
            {
                witness = bounds.Walk(i);
                return null;
            }
            delay = Math.Max(delay, length + 1);
        }
        return delay;
    }

    private static ObservationBounds LongestPaths(ProjectedObserver<AbstractState> observer) =>
        new ObservationBounds(observer.Parents, i => observer.Next[i].Select(edge => (edge.Key, edge.Value)));

    /// <summary>Tests whether a bounded amount of future observation resolves every sufficiently late state.</summary>
    /// <param name="plant">The partially observed generator.</param>
    /// <param name="unobservableEvents">Events erased by the observation map.</param>
    /// <param name="delayK1">Minimum observed prefix length at the instant being estimated.</param>
    /// <param name="delayK2">Number of further observations available to resolve that instant.</param>
    /// <param name="witness">A violating observation with exactly delayK2 symbols after the split, or empty on success or an epsilon violation.</param>
    /// <returns>True if all feasible delayed estimates at these bounds have exactly one member.</returns>
    /// <remarks>For Shu and Lin's (2013) delayed estimate, intersect the forward prefix estimate
    /// with the reverse suffix estimate. Longer suffixes only remove candidates. Considering
    /// lengths at least the two bounds therefore also tests the exact lookahead budget.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The event collection contains null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Either delay is negative.</exception>
    public static bool IsDelayedDetectable(DFA plant, IEnumerable<AbstractEvent> unobservableEvents,
        int delayK1, int delayK2, out IReadOnlyList<AbstractEvent> witness)
    {
        if (delayK1 < 0) throw new ArgumentOutOfRangeException(nameof(delayK1));
        if (delayK2 < 0) throw new ArgumentOutOfRangeException(nameof(delayK2));
        var hidden = ProjectionSearch.Set(unobservableEvents, nameof(unobservableEvents));
        var forward = ProjectionSearch.Forward(plant, hidden);
        var prefixes = LongestPaths(forward);
        witness = Array.Empty<AbstractEvent>();
        var candidates = Enumerable.Range(0, forward.Estimates.Count)
            .Where(i => forward.Estimates[i].Count > 1 && !(prefixes.Length[i] < delayK1)).ToArray();
        if (candidates.Length == 0) return true;
        if (delayK2 == 0)
        {
            witness = prefixes.Walk(candidates[0], delayK1);
            return false;
        }

        var backward = ProjectionSearch.Backward(plant, hidden);
        var suffixes = LongestPaths(backward);
        for (var j = 0; j < backward.Estimates.Count; j++)
        {
            if (suffixes.Length[j] < delayK2) continue;
            foreach (var i in candidates)
            {
                if (!forward.Estimates[i].Where(backward.Estimates[j].Contains).Skip(1).Any()) continue;
                var trace = prefixes.Walk(i, delayK1);
                var suffix = suffixes.Walk(j, delayK2);
                suffix.Reverse();
                trace.AddRange(suffix.Take(delayK2));
                witness = trace;
                return false;
            }
        }
        return true;
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Checks eventual permanent separation of every designated pair of states.</summary>
    /// <param name="distinguishablePairs">Pairs forbidden together in any sufficiently late estimate, in either order.</param>
    /// <param name="unobservableEvents">Events erased by the observation map.</param>
    /// <param name="witness">An observable path including a repeatable cycle and ending at a forbidden pair, or empty on success.</param>
    /// <returns>True if one finite bound suffices for all pairs.</returns>
    /// <remarks>Shu and Lin's (2011) strong D-detectability allows ambiguity outside the designated relation.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">An event or a pair component is null.</exception>
    public bool IsDDetectable(IEnumerable<(AbstractState First, AbstractState Second)> distinguishablePairs,
        IEnumerable<AbstractEvent> unobservableEvents, out IReadOnlyList<AbstractEvent> witness) =>
        DelayedDetectabilityAlgorithms.IsDDetectable(this, distinguishablePairs, unobservableEvents, out witness);

    /// <summary>Computes the first observation count from which every estimate is a singleton.</summary>
    /// <param name="unobservableEvents">Events erased by the observation map.</param>
    /// <param name="witness">An observable path through a cycle to ambiguity, or empty for a finite bound.</param>
    /// <returns>Zero if never ambiguous, null for unbounded ambiguity, otherwise one plus the latest ambiguous length.</returns>
    /// <remarks>For the strong property of Shu, Lin and Ying (2007), even a singleton cycle
    /// matters if it can be followed by an ambiguous observation.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The event collection contains null.</exception>
    public int? ComputeMinimumDetectionDelay(IEnumerable<AbstractEvent> unobservableEvents,
        out IReadOnlyList<AbstractEvent> witness) =>
        DelayedDetectabilityAlgorithms.ComputeMinimumDetectionDelay(this, unobservableEvents, out witness);

    /// <summary>Tests whether a bounded amount of future observation resolves every sufficiently late state.</summary>
    /// <param name="unobservableEvents">Events erased by the observation map.</param>
    /// <param name="delayK1">Minimum observed prefix length at the instant being estimated.</param>
    /// <param name="delayK2">Number of further observations available to resolve that instant.</param>
    /// <param name="witness">A violating observation with exactly delayK2 symbols after the split, or empty on success or an epsilon violation.</param>
    /// <returns>True if all feasible delayed estimates at these bounds have exactly one member.</returns>
    /// <remarks>For Shu and Lin's (2013) delayed estimate, intersect the forward prefix estimate
    /// with the reverse suffix estimate. Longer suffixes only remove candidates. Considering
    /// lengths at least the two bounds therefore also tests the exact lookahead budget.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The event collection contains null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Either delay is negative.</exception>
    public bool IsDelayedDetectable(IEnumerable<AbstractEvent> unobservableEvents,
        int delayK1, int delayK2, out IReadOnlyList<AbstractEvent> witness) =>
        DelayedDetectabilityAlgorithms.IsDelayedDetectable(this, unobservableEvents, delayK1, delayK2, out witness);
}
