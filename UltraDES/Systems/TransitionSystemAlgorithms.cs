#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.Systems;

/// <summary>
/// Generic reachability, language, structural and conversion algorithms over the common transition-system
/// interfaces (<see cref="ILabelledTransitionSystem{TState, TLabel}"/> and its refinements).
/// </summary>
/// <remarks>
/// <para>
/// Every algorithm works uniformly on any model implementing <see cref="ILabelledTransitionSystem{TState, TLabel}"/>
/// (deterministic and nondeterministic automata, Petri net systems, extended finite automata, explicit finite
/// transition systems, etc.). Native indexed algorithms on <see cref="DeterministicFiniteAutomaton"/> (such as
/// <see cref="DeterministicFiniteAutomaton.AccessiblePart"/> and <see cref="DeterministicFiniteAutomaton.Trim"/>)
/// are never replaced; where a concrete type defines an instance member with the same name as an extension method
/// here, C# overload resolution selects the instance member.
/// </para>
/// <para>
/// References:
/// C. G. Cassandras and S. Lafortune, <i>Introduction to Discrete Event Systems</i>, 2nd ed., Springer, 2008,
/// §2.2-§2.5;
/// R. E. Tarjan, "Depth-first search and linear graph algorithms", SIAM Journal on Computing 1(2), 146-160, 1972,
/// doi:10.1137/0201010;
/// T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4), 541-580, 1989,
/// doi:10.1109/5.24143.
/// </para>
/// </remarks>
public static class TransitionSystemAlgorithms
{
    /// <summary>
    /// Computes all states reachable from <see cref="ILabelledTransitionSystem{TState, TLabel}.InitialStates"/> by
    /// breadth-first search (BFS).
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system to explore.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted before aborting. Must be positive.</param>
    /// <returns>The distinct reachable states in breadth-first discovery order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when the reachable state set contains more than <paramref name="maxStates"/> states.
    /// </exception>
    /// <remarks>
    /// Time complexity is O(|X_r| + |δ_r|) transitions evaluated; space complexity is O(|X_r|).
    /// Reference: Cassandras and Lafortune (2008), §2.3.1 (Accessible component Ac(G)).
    /// </remarks>
    public static IReadOnlyList<TState> Reachable<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates), "State limit must be positive.");

        var visited = new HashSet<TState>();
        var list = new List<TState>();
        var queue = new Queue<TState>();

        foreach (var init in system.InitialStates)
        {
            if (visited.Add(init))
            {
                if (list.Count >= maxStates)
                    throw new StateSpaceLimitExceededException(maxStates);
                list.Add(init);
                queue.Enqueue(init);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var label in system.Enabled(current))
            {
                foreach (var next in system.Successors(current, label))
                {
                    if (visited.Add(next))
                    {
                        if (list.Count >= maxStates)
                            throw new StateSpaceLimitExceededException(maxStates);
                        list.Add(next);
                        queue.Enqueue(next);
                    }
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Explores the reachable state space from <see cref="ILabelledTransitionSystem{TState, TLabel}.InitialStates"/>
    /// by BFS and materializes it as an immutable <see cref="FiniteTransitionSystem{TState, TLabel}"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system to explore.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted before aborting. Must be positive.</param>
    /// <returns>An immutable <see cref="FiniteTransitionSystem{TState, TLabel}"/> containing the reachable subgraph.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when the reachable state set contains more than <paramref name="maxStates"/> states.
    /// </exception>
    /// <remarks>
    /// Time and space complexity are O(|X_r| + |δ_r|).
    /// Reference: Cassandras and Lafortune (2008), §2.3.1.
    /// </remarks>
    public static FiniteTransitionSystem<TState, TLabel> ReachabilityGraph<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates), "State limit must be positive.");

        var visited = new HashSet<TState>();
        var states = new List<TState>();
        var initialStates = new List<TState>();
        var markedStates = new List<TState>();
        var edges = new List<(TState Source, TLabel Label, TState Target)>();
        var queue = new Queue<TState>();

        foreach (var init in system.InitialStates)
        {
            if (visited.Add(init))
            {
                if (states.Count >= maxStates)
                    throw new StateSpaceLimitExceededException(maxStates);
                states.Add(init);
                initialStates.Add(init);
                if (system.IsMarked(init)) markedStates.Add(init);
                queue.Enqueue(init);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var label in system.Enabled(current))
            {
                foreach (var next in system.Successors(current, label))
                {
                    edges.Add((current, label, next));
                    if (visited.Add(next))
                    {
                        if (states.Count >= maxStates)
                            throw new StateSpaceLimitExceededException(maxStates);
                        states.Add(next);
                        if (system.IsMarked(next)) markedStates.Add(next);
                        queue.Enqueue(next);
                    }
                }
            }
        }

        return new FiniteTransitionSystem<TState, TLabel>(
            system.Name,
            states,
            initialStates,
            system.Alphabet,
            edges,
            markedStates);
    }

    /// <summary>
    /// Returns all reachable deadlock states—states from which no transition is defined.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted. Must be positive.</param>
    /// <returns>The reachable states with empty outgoing transition sets, in BFS discovery order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">Thrown when the reachable state set exceeds <paramref name="maxStates"/>.</exception>
    /// <remarks>
    /// A state <c>x</c> is a deadlock when <c>Γ(x) = ∅</c> (Cassandras and Lafortune 2008, §2.5.2; Murata 1989, §IV-C).
    /// Note that a marked state with no outgoing transitions is still a deadlock state; see <see cref="IsNonblocking{TState, TLabel}"/>
    /// for blocking (livelock and unmarked deadlock).
    /// </remarks>
    public static IReadOnlyList<TState> Deadlocks<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates), "State limit must be positive.");

        var visited = new HashSet<TState>();
        var queue = new Queue<TState>();
        var deadlocks = new List<TState>();

        foreach (var init in system.InitialStates)
        {
            if (visited.Add(init))
            {
                if (visited.Count > maxStates)
                    throw new StateSpaceLimitExceededException(maxStates);
                queue.Enqueue(init);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var hasOutgoing = false;

            foreach (var label in system.Enabled(current))
            {
                foreach (var next in system.Successors(current, label))
                {
                    hasOutgoing = true;
                    if (visited.Add(next))
                    {
                        if (visited.Count > maxStates)
                            throw new StateSpaceLimitExceededException(maxStates);
                        queue.Enqueue(next);
                    }
                }
            }

            if (!hasOutgoing)
                deadlocks.Add(current);
        }

        return deadlocks;
    }

    /// <summary>
    /// Determines whether every reachable state of <paramref name="system"/> has at least one outgoing transition.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted. Must be positive.</param>
    /// <returns><see langword="true"/> if no reachable deadlock exists; <see langword="false"/> if a reachable deadlock is found.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">
    /// Thrown when <paramref name="maxStates"/> is exceeded before any deadlock is discovered.
    /// </exception>
    /// <remarks>
    /// Performs BFS from <see cref="ILabelledTransitionSystem{TState, TLabel}.InitialStates"/> and returns
    /// <see langword="false"/> as soon as a reachable state with no outgoing transitions is encountered.
    /// </remarks>
    public static bool IsDeadlockFree<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates), "State limit must be positive.");

        var visited = new HashSet<TState>();
        var queue = new Queue<TState>();

        foreach (var init in system.InitialStates)
        {
            if (visited.Add(init))
            {
                if (visited.Count > maxStates)
                    throw new StateSpaceLimitExceededException(maxStates);
                queue.Enqueue(init);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var hasOutgoing = false;

            foreach (var label in system.Enabled(current))
            {
                foreach (var next in system.Successors(current, label))
                {
                    hasOutgoing = true;
                    if (visited.Add(next))
                    {
                        if (visited.Count > maxStates)
                            throw new StateSpaceLimitExceededException(maxStates);
                        queue.Enqueue(next);
                    }
                }
            }

            if (!hasOutgoing)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Determines whether <paramref name="system"/> is nonblocking: every reachable state can reach at least one
    /// marked state (<c>L(G) = \overline{L_m(G)}</c>).
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted. Must be positive.</param>
    /// <returns>
    /// <see langword="true"/> if every reachable state is coaccessible (including vacuously when the system has no
    /// initial states); otherwise, <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">Thrown when the reachable state space exceeds <paramref name="maxStates"/>.</exception>
    /// <remarks>
    /// Explores the reachable graph in O(|X_r| + |δ_r|) time and performs a reverse BFS from all marked reachable
    /// states to test whether every reachable state is coaccessible.
    /// Reference: C. G. Cassandras and S. Lafortune, <i>Introduction to Discrete Event Systems</i>, 2nd ed.,
    /// Springer, 2008, §2.5.2.
    /// </remarks>
    public static bool IsNonblocking<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        var graph = BuildIndexedGraph(system, maxStates);
        if (graph.Count == 0) return true;

        var coaccessible = new bool[graph.Count];
        var queue = new Queue<int>();
        var reachedCount = 0;

        for (var i = 0; i < graph.Count; i++)
        {
            if (graph.IsMarked[i])
            {
                coaccessible[i] = true;
                queue.Enqueue(i);
                reachedCount++;
            }
        }

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            var preds = graph.ReverseAdj[u];
            for (var i = 0; i < preds.Count; i++)
            {
                var p = preds[i];
                if (!coaccessible[p])
                {
                    coaccessible[p] = true;
                    queue.Enqueue(p);
                    reachedCount++;
                }
            }
        }

        return reachedCount == graph.Count;
    }

    /// <summary>
    /// Determines whether <paramref name="system"/> is reversible: from every reachable state it is possible to
    /// return to an initial state.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted. Must be positive.</param>
    /// <returns>
    /// <see langword="true"/> if an initial state is reachable from every reachable state (vacuously <see langword="true"/>
    /// for an empty system); otherwise, <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">Thrown when the reachable state space exceeds <paramref name="maxStates"/>.</exception>
    /// <remarks>
    /// Performs a reverse BFS on the reachable graph starting from <see cref="ILabelledTransitionSystem{TState, TLabel}.InitialStates"/>
    /// in O(|X_r| + |δ_r|) time and space. For a system with a single initial state <c>x0</c> (such as a DFA or Petri net
    /// system), this checks <c>∀x ∈ R(x0): x0 ∈ R(x)</c>.
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proc. IEEE 77(4), 541-580, 1989, §IV-C.
    /// </remarks>
    public static bool IsReversible<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        var graph = BuildIndexedGraph(system, maxStates);
        if (graph.Count == 0) return true;

        var canReturn = new bool[graph.Count];
        var queue = new Queue<int>();
        var reachedCount = 0;

        for (var i = 0; i < graph.InitialIndices.Count; i++)
        {
            var idx = graph.InitialIndices[i];
            if (!canReturn[idx])
            {
                canReturn[idx] = true;
                queue.Enqueue(idx);
                reachedCount++;
            }
        }

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            var preds = graph.ReverseAdj[u];
            for (var i = 0; i < preds.Count; i++)
            {
                var p = preds[i];
                if (!canReturn[p])
                {
                    canReturn[p] = true;
                    queue.Enqueue(p);
                    reachedCount++;
                }
            }
        }

        return reachedCount == graph.Count;
    }

    /// <summary>
    /// Determines whether the label sequence <paramref name="labels"/> belongs to the generated language <c>L(G)</c>
    /// of <paramref name="system"/> (i.e., there exists a valid execution from an initial state labelled by
    /// <paramref name="labels"/>).
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="labels">The sequence of labels to test.</param>
    /// <returns><see langword="true"/> if the sequence can be executed from an initial state; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// When <typeparamref name="TLabel"/> is <see cref="AbstractEvent"/> (or a supertype of <see cref="Epsilon"/>),
    /// silent <see cref="Epsilon.EpsilonEvent"/> transitions are closed over automatically, matching the language
    /// semantics of <see cref="NondeterministicFiniteAutomaton.Determinize"/> (Cassandras and Lafortune 2008, §2.2.2).
    /// </remarks>
    public static bool Generates<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        IEnumerable<TLabel> labels)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (labels is null) throw new ArgumentNullException(nameof(labels));

        var reached = ExecuteLabels(system, labels);
        return reached.Count > 0;
    }

    /// <summary>
    /// Determines whether the label sequence <paramref name="labels"/> belongs to the generated language <c>L(G)</c>
    /// of <paramref name="system"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="labels">The sequence of labels to test.</param>
    /// <returns><see langword="true"/> if the sequence can be executed from an initial state; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    public static bool Generates<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        params TLabel[] labels)
        where TState : notnull
        where TLabel : notnull =>
        Generates(system, (IEnumerable<TLabel>)labels);

    /// <summary>
    /// Determines whether the label sequence <paramref name="labels"/> belongs to the marked (accepted) language
    /// <c>L_m(G)</c> of <paramref name="system"/> (i.e., there exists an execution from an initial state labelled by
    /// <paramref name="labels"/> ending in a marked state).
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="labels">The sequence of labels to test.</param>
    /// <returns><see langword="true"/> if the sequence reaches at least one marked state; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// Automatically computes <see cref="Epsilon.EpsilonEvent"/> closures when <typeparamref name="TLabel"/> accepts
    /// <see cref="Epsilon"/>, matching <see cref="NondeterministicFiniteAutomaton.Determinize"/> (Cassandras and
    /// Lafortune 2008, §2.2.2).
    /// </remarks>
    public static bool Accepts<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        IEnumerable<TLabel> labels)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (labels is null) throw new ArgumentNullException(nameof(labels));

        var reached = ExecuteLabels(system, labels);
        foreach (var s in reached)
        {
            if (system.IsMarked(s)) return true;
        }
        return false;
    }

    /// <summary>
    /// Determines whether the label sequence <paramref name="labels"/> belongs to the marked (accepted) language
    /// <c>L_m(G)</c> of <paramref name="system"/>.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="labels">The sequence of labels to test.</param>
    /// <returns><see langword="true"/> if the sequence reaches at least one marked state; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="system"/> or <paramref name="labels"/> is <see langword="null"/>.
    /// </exception>
    public static bool Accepts<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        params TLabel[] labels)
        where TState : notnull
        where TLabel : notnull =>
        Accepts(system, (IEnumerable<TLabel>)labels);

    /// <summary>
    /// Enumerates all distinct label sequences in the generated language <c>L(G)</c> of length at most
    /// <paramref name="maxLength"/>, in breadth-first (non-decreasing length) order.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="maxLength">Maximum trace length (inclusive). Must be non-negative.</param>
    /// <returns>
    /// A deferred sequence of distinct traces <c>w ∈ L(G)</c> with <c>0 ≤ |w| ≤ maxLength</c>, starting with the
    /// empty trace whenever <see cref="ILabelledTransitionSystem{TState, TLabel}.InitialStates"/> is non-empty.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxLength"/> is negative.</exception>
    /// <remarks>
    /// Explores traces via subset tracking with <see cref="Epsilon.EpsilonEvent"/> closure (when
    /// <typeparamref name="TLabel"/> accepts <see cref="Epsilon"/>), so nondeterministic systems yield each
    /// generated word exactly once and silent epsilon-cycles do not produce infinite loops; for an NFA, the traces
    /// coincide with those of <see cref="NondeterministicFiniteAutomaton.Determinize"/>.
    /// </remarks>
    public static IEnumerable<IReadOnlyList<TLabel>> Traces<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxLength)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxLength < 0) throw new ArgumentOutOfRangeException(nameof(maxLength), "Maximum trace length must be non-negative.");

        return TracesIterator(system, maxLength);
    }

    private static IEnumerable<IReadOnlyList<TLabel>> TracesIterator<TState, TLabel>(
        ILabelledTransitionSystem<TState, TLabel> system,
        int maxLength)
        where TState : notnull
        where TLabel : notnull
    {
        var hasEps = TryGetEpsilon<TLabel>(out var eps);
        var initial = new HashSet<TState>(system.InitialStates);
        if (initial.Count == 0) yield break;

        if (hasEps)
            ExpandEpsilonClosure(system, initial, eps!);

        var empty = Array.Empty<TLabel>();
        yield return empty;
        if (maxLength == 0) yield break;

        var queue = new Queue<(HashSet<TState> States, TLabel[] Word)>();
        queue.Enqueue((initial, empty));

        while (queue.Count > 0)
        {
            var (curStates, word) = queue.Dequeue();
            if (word.Length >= maxLength) continue;

            var byLabel = new Dictionary<TLabel, HashSet<TState>>();
            var labelOrder = new List<TLabel>();

            foreach (var s in curStates)
            {
                foreach (var lbl in system.Enabled(s))
                {
                    if (hasEps && EqualityComparer<TLabel>.Default.Equals(lbl, eps!))
                        continue;

                    foreach (var next in system.Successors(s, lbl))
                    {
                        if (!byLabel.TryGetValue(lbl, out var nextSet))
                        {
                            nextSet = new HashSet<TState>();
                            byLabel[lbl] = nextSet;
                            labelOrder.Add(lbl);
                        }
                        nextSet.Add(next);
                    }
                }
            }

            foreach (var lbl in labelOrder)
            {
                var nextSet = byLabel[lbl];
                if (hasEps)
                    ExpandEpsilonClosure(system, nextSet, eps!);

                var nextWord = new TLabel[word.Length + 1];
                Array.Copy(word, nextWord, word.Length);
                nextWord[word.Length] = lbl;

                yield return nextWord;
                if (nextWord.Length < maxLength)
                    queue.Enqueue((nextSet, nextWord));
            }
        }
    }

    /// <summary>
    /// Computes the strongly connected components (SCCs) of the reachable state graph of <paramref name="system"/>
    /// using an iterative implementation of Tarjan's algorithm.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <typeparam name="TLabel">The transition label type.</typeparam>
    /// <param name="system">The labelled transition system.</param>
    /// <param name="maxStates">Maximum number of reachable states permitted. Must be positive.</param>
    /// <returns>
    /// The strongly connected components of the reachable subgraph in reverse topological order (sink/terminal SCCs
    /// first).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">Thrown when the reachable state space exceeds <paramref name="maxStates"/>.</exception>
    /// <remarks>
    /// <para>
    /// Uses an explicit call stack rather than runtime recursion so arbitrarily deep reachable chains never cause a
    /// <see cref="StackOverflowException"/>. Runs in O(|X_r| + |δ_r|) time and space.
    /// </para>
    /// <para>
    /// Reference: R. E. Tarjan, "Depth-first search and linear graph algorithms", SIAM Journal on Computing 1(2),
    /// 146-160, 1972, doi:10.1137/0201010.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<IReadOnlyList<TState>> StronglyConnectedComponents<TState, TLabel>(
        this ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates = 1_000_000)
        where TState : notnull
        where TLabel : notnull
    {
        var graph = BuildIndexedGraph(system, maxStates);
        var n = graph.Count;
        var result = new List<IReadOnlyList<TState>>();
        if (n == 0) return result;

        var index = new int[n];
        Array.Fill(index, -1);
        var lowlink = new int[n];
        var onStack = new bool[n];
        var tarjanStack = new Stack<int>();
        var callStack = new Stack<(int Node, int NextEdge)>();
        var currentIndex = 0;

        for (var start = 0; start < n; start++)
        {
            if (index[start] != -1) continue;

            index[start] = lowlink[start] = currentIndex++;
            tarjanStack.Push(start);
            onStack[start] = true;
            callStack.Push((start, 0));

            while (callStack.Count > 0)
            {
                var (v, edgePos) = callStack.Pop();
                var adj = graph.ForwardAdj[v];

                if (edgePos < adj.Count)
                {
                    callStack.Push((v, edgePos + 1));
                    var w = adj[edgePos];
                    if (index[w] == -1)
                    {
                        index[w] = lowlink[w] = currentIndex++;
                        tarjanStack.Push(w);
                        onStack[w] = true;
                        callStack.Push((w, 0));
                    }
                    else if (onStack[w])
                    {
                        if (index[w] < lowlink[v])
                            lowlink[v] = index[w];
                    }
                }
                else
                {
                    if (lowlink[v] == index[v])
                    {
                        var component = new List<TState>();
                        while (true)
                        {
                            var w = tarjanStack.Pop();
                            onStack[w] = false;
                            component.Add(graph.States[w]);
                            if (w == v) break;
                        }
                        result.Add(component);
                    }

                    if (callStack.Count > 0)
                    {
                        var parent = callStack.Peek().Node;
                        if (lowlink[v] < lowlink[parent])
                            lowlink[parent] = lowlink[v];
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Converts a finite-state event-labelled transition system into an equivalent
    /// <see cref="DeterministicFiniteAutomaton"/> over its reachable state space.
    /// </summary>
    /// <typeparam name="TState">The state type.</typeparam>
    /// <param name="system">The event-labelled transition system to convert.</param>
    /// <param name="stateNamer">
    /// Optional function assigning a display name to each reachable state; defaults to <c>s =&gt; s.ToString()</c>.
    /// Name collisions between distinct states are disambiguated automatically.
    /// </param>
    /// <param name="maxStates">Maximum number of reachable states permitted before aborting. Must be positive.</param>
    /// <returns>
    /// A <see cref="DeterministicFiniteAutomaton"/> recognizing the same generated and marked languages as
    /// <paramref name="system"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="StateSpaceLimitExceededException">Thrown when the reachable state space exceeds <paramref name="maxStates"/>.</exception>
    /// <remarks>
    /// <para>
    /// If the reachable transition system is deterministic, has a single initial state, and contains no
    /// <see cref="Epsilon.EpsilonEvent"/> transitions, the DFA is constructed directly in linear time via indexed
    /// state/event maps. Otherwise (multiple initial states, nondeterministic branching, or silent transitions), the
    /// explored graph is converted via <see cref="NondeterministicFiniteAutomaton.Determinize"/> (subset construction
    /// with epsilon-closure), preserving the system name and observable alphabet.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, <i>Introduction to Discrete Event Systems</i>, 2nd ed.,
    /// Springer, 2008, §2.2-§2.3; J. E. Hopcroft, R. Motwani and J. D. Ullman, <i>Introduction to Automata Theory,
    /// Languages, and Computation</i>, 3rd ed., Pearson, 2006.
    /// </para>
    /// </remarks>
    public static DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton<TState>(
        this ILabelledTransitionSystem<TState, AbstractEvent> system,
        Func<TState, string>? stateNamer = null,
        int maxStates = 1_000_000)
        where TState : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates), "State limit must be positive.");

        var namer = stateNamer ?? (static s => s.ToString() ?? string.Empty);
        var name = system.Name ?? string.Empty;

        var nonEpsilonAlphabet = new List<AbstractEvent>();
        var alphaSeen = new HashSet<AbstractEvent>();
        foreach (var ev in system.Alphabet)
        {
            if (ev != Epsilon.EpsilonEvent && alphaSeen.Add(ev))
                nonEpsilonAlphabet.Add(ev);
        }

        var stateToIdx = new Dictionary<TState, int>();
        var states = new List<TState>();
        var initialIndices = new List<int>();
        var queue = new Queue<int>();

        foreach (var init in system.InitialStates)
        {
            if (!stateToIdx.TryGetValue(init, out var idx))
            {
                if (states.Count >= maxStates)
                    throw new StateSpaceLimitExceededException(maxStates);
                idx = states.Count;
                stateToIdx[init] = idx;
                states.Add(init);
                queue.Enqueue(idx);
            }
            if (!initialIndices.Contains(idx))
                initialIndices.Add(idx);
        }

        if (initialIndices.Count == 0)
        {
            var dummy = new State("<empty>", Marking.Unmarked);
            return new DeterministicFiniteAutomaton(Array.Empty<Transition>(), dummy, name, nonEpsilonAlphabet).Trim;
        }

        var rawEdges = new List<(int Origin, AbstractEvent Trigger, int Dest)>();
        var isNondeterministicOrEpsilon = initialIndices.Count > 1;
        var seenDeterministicTarget = new Dictionary<AbstractEvent, int>();

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            var uState = states[u];
            seenDeterministicTarget.Clear();

            foreach (var ev in system.Enabled(uState))
            {
                if (ev == Epsilon.EpsilonEvent)
                    isNondeterministicOrEpsilon = true;
                else if (alphaSeen.Add(ev))
                    nonEpsilonAlphabet.Add(ev);

                foreach (var next in system.Successors(uState, ev))
                {
                    if (!stateToIdx.TryGetValue(next, out var v))
                    {
                        if (states.Count >= maxStates)
                            throw new StateSpaceLimitExceededException(maxStates);
                        v = states.Count;
                        stateToIdx[next] = v;
                        states.Add(next);
                        queue.Enqueue(v);
                    }

                    if (!isNondeterministicOrEpsilon)
                    {
                        if (seenDeterministicTarget.TryGetValue(ev, out var prevDest))
                        {
                            if (prevDest != v)
                                isNondeterministicOrEpsilon = true;
                            else
                                continue; // ignore duplicate identical transition
                        }
                        else
                        {
                            seenDeterministicTarget[ev] = v;
                        }
                    }

                    rawEdges.Add((u, ev, v));
                }
            }
        }

        // Materialize unique UltraDES State objects for each reachable TState.
        var usedStates = new HashSet<AbstractState>();
        var dfaStates = new State[states.Count];
        for (var i = 0; i < states.Count; i++)
        {
            var baseName = namer(states[i]) ?? string.Empty;
            var marking = system.IsMarked(states[i]) ? Marking.Marked : Marking.Unmarked;
            var candidate = new State(baseName, marking);
            if (!usedStates.Add(candidate))
            {
                var suffix = 1;
                do
                {
                    candidate = new State($"{baseName}#{suffix++}", marking);
                } while (!usedStates.Add(candidate));
            }
            dfaStates[i] = candidate;
        }

        if (!isNondeterministicOrEpsilon)
        {
            var transitions = new List<Transition>(rawEdges.Count);
            for (var i = 0; i < rawEdges.Count; i++)
            {
                var (o, e, d) = rawEdges[i];
                transitions.Add(new Transition(dfaStates[o], e, dfaStates[d]));
            }

            return DeterministicFiniteAutomaton.FromTransitionList(
                transitions,
                dfaStates[initialIndices[0]],
                name,
                nonEpsilonAlphabet);
        }

        // Nondeterministic, epsilon-labelled, or multi-initial: route through NFA.Determinize.
        var nfaTransitions = new List<Transition>(rawEdges.Count + initialIndices.Count);
        AbstractState nfaInitial;

        if (initialIndices.Count == 1)
        {
            nfaInitial = dfaStates[initialIndices[0]];
        }
        else
        {
            var synthName = "<init>";
            var suffix = 1;
            var synth = new State(synthName, Marking.Unmarked);
            while (!usedStates.Add(synth))
                synth = new State($"{synthName}#{suffix++}", Marking.Unmarked);
            nfaInitial = synth;
            foreach (var initIdx in initialIndices)
                nfaTransitions.Add(new Transition(nfaInitial, Epsilon.EpsilonEvent, dfaStates[initIdx]));
        }

        for (var i = 0; i < rawEdges.Count; i++)
        {
            var (o, e, d) = rawEdges[i];
            nfaTransitions.Add(new Transition(dfaStates[o], e, dfaStates[d]));
        }

        var nfa = new NondeterministicFiniteAutomaton(nfaTransitions, nfaInitial, name);
        var det = nfa.Determinize;

        // Preserve system name and any non-epsilon alphabet events that had no transitions.
        return DeterministicFiniteAutomaton.FromTransitionList(
            det.Transitions.ToList(),
            det.InitialState,
            name,
            nonEpsilonAlphabet);
    }

    private sealed class SystemsIndexedGraph<TState>
    {
        public readonly List<TState> States;
        public readonly List<int> InitialIndices;
        public readonly List<bool> IsMarked;
        public readonly List<List<int>> ForwardAdj;
        public readonly List<List<int>> ReverseAdj;

        public int Count => States.Count;

        public SystemsIndexedGraph(
            List<TState> states,
            List<int> initialIndices,
            List<bool> isMarked,
            List<List<int>> forwardAdj,
            List<List<int>> reverseAdj)
        {
            States = states;
            InitialIndices = initialIndices;
            IsMarked = isMarked;
            ForwardAdj = forwardAdj;
            ReverseAdj = reverseAdj;
        }
    }

    private static SystemsIndexedGraph<TState> BuildIndexedGraph<TState, TLabel>(
        ILabelledTransitionSystem<TState, TLabel> system,
        int maxStates)
        where TState : notnull
        where TLabel : notnull
    {
        if (system is null) throw new ArgumentNullException(nameof(system));
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates), "State limit must be positive.");

        var stateToIdx = new Dictionary<TState, int>();
        var states = new List<TState>();
        var initialIndices = new List<int>();
        var isMarked = new List<bool>();
        var forwardAdj = new List<List<int>>();
        var reverseAdj = new List<List<int>>();
        var queue = new Queue<int>();

        int GetOrAdd(TState s)
        {
            if (stateToIdx.TryGetValue(s, out var idx))
                return idx;
            if (states.Count >= maxStates)
                throw new StateSpaceLimitExceededException(maxStates);
            idx = states.Count;
            stateToIdx[s] = idx;
            states.Add(s);
            isMarked.Add(system.IsMarked(s));
            forwardAdj.Add(new List<int>());
            reverseAdj.Add(new List<int>());
            queue.Enqueue(idx);
            return idx;
        }

        foreach (var init in system.InitialStates)
        {
            var idx = GetOrAdd(init);
            if (!initialIndices.Contains(idx))
                initialIndices.Add(idx);
        }

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            var uState = states[u];
            var uForward = forwardAdj[u];

            foreach (var label in system.Enabled(uState))
            {
                foreach (var next in system.Successors(uState, label))
                {
                    var v = GetOrAdd(next);
                    uForward.Add(v);
                    reverseAdj[v].Add(u);
                }
            }
        }

        return new SystemsIndexedGraph<TState>(states, initialIndices, isMarked, forwardAdj, reverseAdj);
    }

    private static HashSet<TState> ExecuteLabels<TState, TLabel>(
        ILabelledTransitionSystem<TState, TLabel> system,
        IEnumerable<TLabel> labels)
        where TState : notnull
        where TLabel : notnull
    {
        var hasEps = TryGetEpsilon<TLabel>(out var eps);

        // Fast path for deterministic systems with no epsilon transitions possible.
        if (!hasEps && system is IDeterministicTransitionSystem<TState, TLabel> det)
        {
            var result = new HashSet<TState>();
            using var initEnum = det.InitialStates.GetEnumerator();
            if (!initEnum.MoveNext()) return result;

            var current = initEnum.Current;
            foreach (var label in labels)
            {
                if (!det.TryStep(current, label, out var next))
                    return result;
                current = next;
            }
            result.Add(current);
            return result;
        }

        var currentSet = new HashSet<TState>(system.InitialStates);
        if (currentSet.Count == 0) return currentSet;

        if (hasEps)
            ExpandEpsilonClosure(system, currentSet, eps!);

        var nextSet = new HashSet<TState>();
        foreach (var label in labels)
        {
            if (hasEps && EqualityComparer<TLabel>.Default.Equals(label, eps!))
                continue;

            nextSet.Clear();
            foreach (var state in currentSet)
            {
                foreach (var succ in system.Successors(state, label))
                    nextSet.Add(succ);
            }

            if (nextSet.Count == 0)
                return nextSet;

            if (hasEps)
                ExpandEpsilonClosure(system, nextSet, eps!);

            (currentSet, nextSet) = (nextSet, currentSet);
        }

        return currentSet;
    }

    internal static bool TryGetEpsilon<TLabel>(out TLabel? epsilon)
        where TLabel : notnull
    {
        if (Epsilon.EpsilonEvent is TLabel eps)
        {
            epsilon = eps;
            return true;
        }

        epsilon = default;
        return false;
    }

    internal static void ExpandEpsilonClosure<TState, TLabel>(
        ITransitionRelation<TState, TLabel> relation,
        HashSet<TState> states,
        TLabel epsilon)
        where TState : notnull
        where TLabel : notnull
    {
        var stack = new Stack<TState>(states);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (var next in relation.Successors(current, epsilon))
            {
                if (states.Add(next))
                    stack.Push(next);
            }
        }
    }
}
