using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;
using Node = ObservationState;

/// <summary>Two indistinguishable prefixes violating relative observability.</summary>
/// <remarks>Corresponds to the extension and marking conditions of K. Cai, R. Zhang and W. M. Wonham,
/// “Relative Observability of Discrete-Event Systems and Its Supremal Sublanguages,” IEEE TAC, 2015.</remarks>
public sealed class RelativeObservabilityWitness
{
    internal RelativeObservabilityWitness(List<AbstractEvent> trace, List<AbstractEvent> other, AbstractEvent e)
    {
        Trace = trace.AsReadOnly();
        ConfusingTrace = other.AsReadOnly();
        Event = e;
    }

    /// <summary>Gets the prefix in the candidate language's prefix closure.</summary>
    /// <value>The enabling prefix, or the marked string for a marking violation.</value>
    public IReadOnlyList<AbstractEvent> Trace { get; }

    /// <summary>Gets the ambient prefix with the same observation as <see cref="Trace"/>.</summary>
    /// <value>The prefix missing the extension, or a plant-marked string not marked by the candidate.</value>
    public IReadOnlyList<AbstractEvent> ConfusingTrace { get; }

    /// <summary>Gets the disputed extension, which is not included in either prefix.</summary>
    /// <value>An event for an extension violation; null for a marking violation.</value>
    public AbstractEvent Event { get; }
}

// A private graph per invocation. In a restricted graph, Plant still records all physically possible moves.
internal sealed class ObservationState
{
    internal readonly Dictionary<AbstractEvent, Node> Next = new();
    internal readonly Node Plant;
    internal bool Marked;

    internal ObservationState(bool marked, Node plant = null)
    {
        Marked = marked;
        Plant = plant;
    }

    internal Node Step(AbstractEvent e) => Next.TryGetValue(e, out var q) ? q : null;

    internal static Node Read(DFA automaton, string parameter)
    {
        if (automaton == null) throw new ArgumentNullException(parameter);
        if (automaton.Size == 0) return null;
        var nodes = automaton.States.ToDictionary(q => q, q => new Node(q.IsMarked));
        foreach (var t in automaton.Transitions) nodes[t.Origin].Next[t.Trigger] = nodes[t.Destination];
        return nodes[automaton.InitialState];
    }

    internal static Node Restrict(Node plant, Node language, bool trim)
    {
        if (plant == null || language == null) return null;
        var pairs = new Dictionary<(Node, Node), Node>();
        var pending = new Queue<(Node, Node)>();
        Node Add(Node g, Node k)
        {
            if (pairs.TryGetValue((g, k), out var existing)) return existing;
            var q = new Node(g.Marked && k.Marked, g);
            pairs.Add((g, k), q);
            pending.Enqueue((g, k));
            return q;
        }

        var start = Add(plant, language);
        while (pending.Count != 0)
        {
            var (g, k) = pending.Dequeue();
            foreach (var edge in k.Next)
                if (g.Next.TryGetValue(edge.Key, out var next))
                    pairs[(g, k)].Next.Add(edge.Key, Add(next, edge.Value));
        }

        if (!trim) return start;
        var live = Coreachable(pairs.Values);
        foreach (var q in live)
            foreach (var e in q.Next.Where(t => !live.Contains(t.Value)).Select(t => t.Key).ToArray())
                q.Next.Remove(e);
        return live.Contains(start) ? start : null;
    }

    internal static HashSet<Node> Coreachable(IEnumerable<Node> states)
    {
        var reverse = states.ToDictionary(q => q, _ => new List<Node>());
        foreach (var q in reverse.Keys)
            foreach (var target in q.Next.Values)
                if (reverse.TryGetValue(target, out var predecessors)) predecessors.Add(q);

        var live = new HashSet<Node>(reverse.Keys.Where(q => q.Marked));
        var pending = new Stack<Node>(live);
        while (pending.Count != 0)
            foreach (var q in reverse[pending.Pop()])
                if (live.Add(q)) pending.Push(q);
        return live;
    }

    internal static HashSet<AbstractEvent> Events(IEnumerable<AbstractEvent> events, string parameter)
    {
        if (events == null) throw new ArgumentNullException(parameter);
        var set = new HashSet<AbstractEvent>(events);
        if (set.Contains(null)) throw new ArgumentException("An event cannot be null.", parameter);
        return set;
    }
}

/// <summary>Verifies normality and relative observability and synthesizes nonblocking supervisors.</summary>
/// <remarks>
/// <para>Single automata denote languages: an absent transition is forbidden, even for events absent
/// from the alphabet. Observable events are those retained by the natural projection. Inputs are not modified.</para>
/// <para>F. Lin and W. M. Wonham, “On Observability of Discrete-Event Systems,” Information Sciences, 1988;
/// H. Cho and S. I. Marcus, “Supremal and Maximal Sublanguages Arising in Supervisor Synthesis Problems
/// with Partial Observations,” Mathematical Systems Theory, 1989; R. D. Brandt, V. Garg, R. Kumar, F. Lin,
/// S. I. Marcus and W. M. Wonham, “Formulas for Calculating Supremal Controllable and Normal Sublanguages,”
/// Systems &amp; Control Letters, 1990; K. Cai, R. Zhang and W. M. Wonham, “Relative Observability of
/// Discrete-Event Systems and Its Supremal Sublanguages,” IEEE TAC, 2015.</para>
/// </remarks>
public static class PartialObservationSynthesis
{
    // Estimates are immutable after interning. Only visible events change the estimate.
    private sealed class Estimate
    {
        internal readonly Dictionary<Node, Node> Copies = new();
        internal readonly Dictionary<AbstractEvent, Estimate> Next = new();
    }

    private static List<Estimate> Observer(Node start, HashSet<AbstractEvent> visible)
    {
        var estimates = new List<Estimate>();
        var index = new Dictionary<HashSet<Node>, Estimate>(HashSet<Node>.CreateSetComparer());
        Estimate Intern(IEnumerable<Node> seeds)
        {
            var closure = new HashSet<Node>(seeds);
            var pending = new Stack<Node>(closure);
            while (pending.Count != 0)
                foreach (var edge in pending.Pop().Next)
                    if (!visible.Contains(edge.Key) && closure.Add(edge.Value)) pending.Push(edge.Value);

            if (index.TryGetValue(closure, out var known)) return known;
            var estimate = new Estimate();
            foreach (var q in closure) estimate.Copies.Add(q, new Node(q.Marked, q.Plant));
            index.Add(closure, estimate);
            estimates.Add(estimate);
            return estimate;
        }

        Intern(new[] { start });
        for (var i = 0; i < estimates.Count; i++)
        {
            var estimate = estimates[i];
            foreach (var group in estimate.Copies.Keys.SelectMany(q => q.Next).Where(t => visible.Contains(t.Key))
                         .GroupBy(t => t.Key, t => t.Value))
                estimate.Next.Add(group.Key, Intern(group));
        }
        return estimates;
    }

    /// <summary>Tests Lin–Wonham normality of the generated language of a specification.</summary>
    /// <param name="plant">Plant generating the reference language.</param>
    /// <param name="spec">Specification generating the candidate language.</param>
    /// <param name="observableEvents">Events retained by projection P.</param>
    /// <param name="witness">A shortest plant string outside L(spec) whose projection belongs to P(L(spec));
    /// empty on success.</param>
    /// <returns>True iff P⁻¹(P(L(spec))) ∩ L(plant) is contained in L(spec).</returns>
    /// <remarks>Marking is ignored for this prefix-language test. A 0–1 breadth-first search on at
    /// most |G| (|K| + 1) |K| triples counts actual plant events, including hidden ones, but does
    /// not count unobservable events of the second copy of the specification, which tracks a string with the
    /// same projection.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The observation alphabet contains null.</exception>
    public static bool IsNormal(this DFA plant, DFA spec, IEnumerable<AbstractEvent> observableEvents,
        out IReadOnlyList<AbstractEvent> witness)
    {
        var g = Node.Read(plant, nameof(plant));
        var k = Node.Read(spec, nameof(spec));
        var visible = Node.Events(observableEvents, nameof(observableEvents));
        witness = Array.Empty<AbstractEvent>();
        if (g == null || k == null) return true;

        // Settle on removal, not insertion: a later zero-cost edge can improve a queued path.
        var start = (g, k, k);
        var parents = new Dictionary<(Node, Node, Node), ((Node, Node, Node) Previous, AbstractEvent Event)>();
        var queue = new LinkedList<((Node, Node, Node) State, (Node, Node, Node) Previous, AbstractEvent Event)>();
        queue.AddFirst((start, default, null));
        while (queue.First != null)
        {
            var (current, previous, trigger) = queue.First.Value;
            queue.RemoveFirst();
            if (!parents.TryAdd(current, (previous, trigger))) continue;
            var (p, q, other) = current;
            if (q == null)
            {
                var trace = new List<AbstractEvent>();
                while (current != start)
                {
                    var step = parents[current];
                    if (step.Event != null) trace.Add(step.Event);
                    current = step.Previous;
                }
                trace.Reverse();
                witness = trace.AsReadOnly();
                return false;
            }

            foreach (var edge in other.Next)
                if (!visible.Contains(edge.Key)) queue.AddFirst(((p, q, edge.Value), current, null));
            foreach (var edge in p.Next)
            {
                var e = edge.Key;
                var next = visible.Contains(e) ? other.Step(e) : other;
                if (next != null) queue.AddLast(((edge.Value, q.Step(e), next), current, e));
            }
        }
        return true;
    }

    /// <summary>Checks both conditions of Cai, Zhang and Wonham's C-relative observability.</summary>
    /// <param name="plant">Reference plant G.</param>
    /// <param name="sublanguage">Generator of K, assumed contained in C.</param>
    /// <param name="ambientLanguage">Generator of the fixed ambient marked language C.</param>
    /// <param name="observableEvents">Events retained by projection.</param>
    /// <param name="witness">A pair of lookalikes and the disputed event, or null on success.</param>
    /// <returns>True iff extension and marking consistency hold for every pair of lookalikes.</returns>
    /// <remarks>Languages are intersected with the marked plant language and trimmed. For P(s) = P(t),
    /// t in the prefix closure of C, every extension of s in the prefix closure of K must be present
    /// after t if physically possible. If s is in K and t is plant-marked then t must be in K too.
    /// A twin product advances independently on hidden events and synchronizes on visible events.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The observation alphabet contains null.</exception>
    public static bool IsRelativelyObservable(this DFA plant, DFA sublanguage, DFA ambientLanguage,
        IEnumerable<AbstractEvent> observableEvents, out RelativeObservabilityWitness witness)
    {
        var g = Node.Read(plant, nameof(plant));
        var k = Node.Restrict(g, Node.Read(sublanguage, nameof(sublanguage)), true);
        var c = Node.Restrict(g, Node.Read(ambientLanguage, nameof(ambientLanguage)), true);
        var visible = Node.Events(observableEvents, nameof(observableEvents));
        witness = null;
        if (k == null || c == null) return true;

        // The third coordinate follows the ambient word in K, including its rejecting sink (null).
        var start = (k, c, k);
        var queue = new Queue<(Node, Node, Node)>();
        var parents = new Dictionary<(Node, Node, Node),
            ((Node, Node, Node) Previous, AbstractEvent Left, AbstractEvent Right)>();
        parents.Add(start, default);
        queue.Enqueue(start);
        while (queue.Count != 0)
        {
            var current = queue.Dequeue();
            var (left, right, candidate) = current;
            var violation = left.Next.Keys.FirstOrDefault(e => right.Plant.Next.ContainsKey(e) && candidate?.Step(e) == null);
            if (violation != null || (left.Marked && right.Plant.Marked && candidate?.Marked != true))
            {
                var trace = new List<AbstractEvent>();
                var other = new List<AbstractEvent>();
                while (current != start)
                {
                    var step = parents[current];
                    if (step.Left != null) trace.Add(step.Left);
                    if (step.Right != null) other.Add(step.Right);
                    current = step.Previous;
                }
                trace.Reverse();
                other.Reverse();
                witness = new RelativeObservabilityWitness(trace, other, violation);
                return false;
            }

            void Visit(Node a, Node b, AbstractEvent first, AbstractEvent second)
            {
                var next = (a, b, second == null ? candidate : candidate?.Step(second));
                if (parents.TryAdd(next, (current, first, second))) queue.Enqueue(next);
            }

            foreach (var edge in left.Next)
                if (!visible.Contains(edge.Key)) Visit(edge.Value, right, edge.Key, null);
                else if (right.Next.TryGetValue(edge.Key, out var target)) Visit(edge.Value, target, edge.Key, edge.Key);
            foreach (var edge in right.Next)
                if (!visible.Contains(edge.Key)) Visit(left, edge.Value, null, edge.Key);
        }
        return true;
    }

    /// <summary>Computes the supremal controllable and normal marked sublanguage (supCN).</summary>
    /// <param name="plant">Plant G defining feasibility, marking and controllability.</param>
    /// <param name="spec">Specification of the allowed marked strings.</param>
    /// <param name="observableEvents">Events retained by projection.</param>
    /// <returns>A trim generator over the plant alphabet, with no states when the resulting language is empty.</returns>
    /// <remarks>For K = Lm(spec) ∩ Lm(G), returns the greatest H contained in K whose prefix closure is
    /// controllable and normal with respect to L(G), and whose marked strings are normal with respect
    /// to Lm(G). Marking can be withdrawn without deleting a prefix. With all states marked this is the
    /// prefix-closed Lin–Wonham problem. See Brandt et al. (1990) for the two supremal operations.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The observation alphabet contains null.</exception>
    public static DFA SupremalControllableNormal(this DFA plant, DFA spec, IEnumerable<AbstractEvent> observableEvents) =>
        Synthesize(plant, spec, observableEvents, true);

    /// <summary>Computes the supremal controllable, K-relatively observable sublanguage (supCRO).</summary>
    /// <param name="plant">Plant G defining feasibility, marking and controllability.</param>
    /// <param name="spec">Specification of the allowed marked strings.</param>
    /// <param name="observableEvents">Events retained by projection.</param>
    /// <returns>A trim generator over the plant alphabet, with no states when the resulting language is empty.</returns>
    /// <remarks>The ambient language K = Lm(spec) ∩ Lm(G) stays fixed throughout the iteration.
    /// Controllability applies to the prefix closure. Both relative-observability conditions apply,
    /// including to uncontrollable events and plant-marked lookalikes (Cai, Zhang and Wonham, 2015).
    /// Unlike normality, this permits consistent disabling of hidden controllable events.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The observation alphabet contains null.</exception>
    public static DFA SupremalControllableRelativelyObservable(this DFA plant, DFA spec,
        IEnumerable<AbstractEvent> observableEvents) => Synthesize(plant, spec, observableEvents, false);

    /// <summary>Computes supCN for parallel plant and specification components.</summary>
    /// <param name="plants">Nonempty family of plant generators.</param>
    /// <param name="specs">Nonempty family of specification generators.</param>
    /// <param name="observableEvents">Events retained by projection.</param>
    /// <returns>The trim controllable and normal generator, possibly empty.</returns>
    /// <remarks>Private events interleave within each family. The two resulting languages are intersected
    /// as in the single-plant overload.</remarks>
    /// <exception cref="ArgumentNullException">An input collection is null.</exception>
    /// <exception cref="ArgumentException">A family is empty or a collection contains null.</exception>
    public static DFA SupremalControllableNormal(IEnumerable<DFA> plants, IEnumerable<DFA> specs,
        IEnumerable<AbstractEvent> observableEvents) =>
        SupremalControllableNormal(Compose(plants, nameof(plants)), Compose(specs, nameof(specs)), observableEvents);

    /// <summary>Computes supCRO for parallel plant and specification components.</summary>
    /// <param name="plants">Nonempty family of plant generators.</param>
    /// <param name="specs">Nonempty family of specification generators.</param>
    /// <param name="observableEvents">Events retained by projection.</param>
    /// <returns>The trim controllable and relatively observable generator, possibly empty.</returns>
    /// <remarks>Composes each family independently before fixing the ambient marked language.</remarks>
    /// <exception cref="ArgumentNullException">An input collection is null.</exception>
    /// <exception cref="ArgumentException">A family is empty or a collection contains null.</exception>
    public static DFA SupremalControllableRelativelyObservable(IEnumerable<DFA> plants, IEnumerable<DFA> specs,
        IEnumerable<AbstractEvent> observableEvents) =>
        SupremalControllableRelativelyObservable(Compose(plants, nameof(plants)), Compose(specs, nameof(specs)), observableEvents);

    private static DFA Compose(IEnumerable<DFA> components, string parameter)
    {
        if (components == null) throw new ArgumentNullException(parameter);
        var list = components.ToArray();
        if (list.Length == 0 || list.Any(a => a == null))
            throw new ArgumentException("Expected one or more non-null automata.", parameter);
        if (list.Length == 1) return list[0];
        if (list.Any(a => a.Size == 0)) return Empty("Empty composition", list.SelectMany(a => a.Events));
        return DFA.ParallelComposition(list.Select(a => a.Clone()));
    }

    private static DFA Empty(string name, IEnumerable<AbstractEvent> alphabet) =>
        DFA.FromTransitionList(Array.Empty<Transition>(), new State("empty"), name, alphabet).CoaccessiblePart;

    private static DFA Synthesize(DFA plant, DFA spec, IEnumerable<AbstractEvent> observableEvents, bool normal)
    {
        var g = Node.Read(plant, nameof(plant));
        var ambient = Node.Restrict(g, Node.Read(spec, nameof(spec)), true);
        var visible = Node.Events(observableEvents, nameof(observableEvents));
        var name = $"{(normal ? "supCN" : "supCRO")}({plant.Name},{spec.Name})";
        if (ambient == null) return Empty(name, plant.Events);

        // Split histories before pruning: one ambient state can occur under different observations.
        // Keep the original estimates intact, even when some of their copies become unreachable.
        var estimates = Observer(ambient, visible);
        var start = estimates[0].Copies[ambient];
        foreach (var estimate in estimates)
            foreach (var pair in estimate.Copies)
                foreach (var edge in pair.Key.Next)
                {
                    var target = visible.Contains(edge.Key) ? estimate.Next[edge.Key] : estimate;
                    pair.Value.Next.Add(edge.Key, target.Copies[edge.Value]);
                }

        var live = new HashSet<Node>(estimates.SelectMany(t => t.Copies.Values));
        bool changed;
        do
        {
            changed = false;
            foreach (var estimate in estimates)
            {
                var states = estimate.Copies.Values;
                // Every plant-marked ambient lookalike must be marked, or none can be.
                if (states.Any(q => q.Plant.Marked && (!live.Contains(q) || !q.Marked)))
                    foreach (var q in states.Where(q => q.Marked))
                    {
                        q.Marked = false;
                        changed = true;
                    }

                // An enabled event commits *all* physically eligible ambient histories, even
                // those outside the current candidate. Disable the entire inconsistent class.
                var forbidden = new HashSet<AbstractEvent>();
                foreach (var q in states)
                    foreach (var e in q.Plant.Next.Keys)
                        if (!live.Contains(q) || !q.Next.TryGetValue(e, out var target) || !live.Contains(target))
                            forbidden.Add(e);

                foreach (var q in states)
                    foreach (var e in forbidden)
                    {
                        if (!q.Plant.Next.ContainsKey(e)) continue;
                        var hidden = !visible.Contains(e);
                        if (q.Next.TryGetValue(e, out var target))
                        {
                            q.Next.Remove(e);
                            changed = true;
                            // A hidden predecessor stays in this estimate. If its target retained
                            // a marked continuation, appending that continuation to the deleted
                            // history would violate marking consistency. A visible predecessor,
                            // in contrast, can be cut without invalidating other incoming estimates.
                            if (hidden) live.Remove(target);
                        }
                        if (!e.IsControllable || (normal && hidden)) changed |= live.Remove(q);
                    }

                // Normality saturates the whole generated observation class, not merely its edges.
                if (normal && states.Any(q => !live.Contains(q)))
                    foreach (var q in states) changed |= live.Remove(q);
            }

            var coreachable = Node.Coreachable(live);
            changed |= coreachable.Count != live.Count;
            live = coreachable;
            if (!live.Contains(start)) return Empty(name, plant.Events);
        } while (changed);

        return Export(start, name, plant.Events);
    }

    private static DFA Export(Node start, string name, IEnumerable<AbstractEvent> alphabet)
    {
        var states = new Dictionary<Node, State>();
        var pending = new Queue<Node>();
        State Add(Node q)
        {
            if (states.TryGetValue(q, out var existing)) return existing;
            var state = new State($"q{states.Count}", q.Marked ? Marking.Marked : Marking.Unmarked);
            states.Add(q, state);
            pending.Enqueue(q);
            return state;
        }

        var initial = Add(start);
        var transitions = new List<Transition>();
        while (pending.Count != 0)
        {
            var q = pending.Dequeue();
            foreach (var edge in q.Next)
                transitions.Add(new Transition(states[q], edge.Key, Add(edge.Value)));
        }
        return DFA.FromTransitionList(transitions, initial, name, alphabet);
    }
}
