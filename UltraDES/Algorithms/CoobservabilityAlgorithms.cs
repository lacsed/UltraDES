using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;
using Node = ObservationState;

/// <summary>A local supervisor's observation and control alphabets.</summary>
/// <remarks>Local observation and authority are independent, as in K. Rudie and W. M. Wonham,
/// “Think Globally, Act Locally: Decentralized Supervisory Control,” IEEE TAC, 1992.</remarks>
public sealed class DecentralizedControlSite
{
    /// <summary>Creates a site with read-only snapshots of both alphabets.</summary>
    /// <param name="name">Nonblank identifier, unique within a verifier call.</param>
    /// <param name="observableEvents">Events retained by this site's natural projection.</param>
    /// <param name="controllableEvents">Events on which the site has control authority.</param>
    /// <remarks>Repeated events are collapsed. Local authority cannot override plant uncontrollability.</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The name is blank or an alphabet contains null.</exception>
    public DecentralizedControlSite(string name, IReadOnlyCollection<AbstractEvent> observableEvents,
        IReadOnlyCollection<AbstractEvent> controllableEvents)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Expected a site name.", nameof(name));
        Name = name;
        ObservableEvents = Array.AsReadOnly(Node.Events(observableEvents, nameof(observableEvents)).ToArray());
        ControllableEvents = Array.AsReadOnly(Node.Events(controllableEvents, nameof(controllableEvents)).ToArray());
    }

    /// <summary>Gets the site identifier used in counterexamples.</summary>
    /// <value>The supplied case-sensitive name.</value>
    public string Name { get; }

    /// <summary>Gets the local observation alphabet.</summary>
    /// <value>Distinct events visible to this site.</value>
    public IReadOnlyCollection<AbstractEvent> ObservableEvents { get; }

    /// <summary>Gets the local control alphabet.</summary>
    /// <value>Distinct events assigned to this site.</value>
    public IReadOnlyCollection<AbstractEvent> ControllableEvents { get; }
}

/// <summary>Specifies how local control decisions are fused.</summary>
/// <remarks>T.-S. Yoo and S. Lafortune, “A General Architecture for Decentralized Supervisory Control
/// of Discrete-Event Systems,” Discrete Event Dynamic Systems, 2002.</remarks>
public enum CoobservabilityArchitecture
{
    /// <summary>Sites enable by default; one certain veto suffices to disable an event.</summary>
    ConjunctivePermissive,

    /// <summary>Sites disable by default; one certain authorization suffices to enable an event.</summary>
    DisjunctiveAntiPermissive
}

/// <summary>An event decision that no responsible control site can make with certainty.</summary>
/// <remarks>Each local lookalike projects to the same observation as the actual trace at its own site.
/// The lookalikes need not coincide across sites (Rudie and Wonham, IEEE TAC, 1992).</remarks>
public sealed class CoobservabilityWitness
{
    internal CoobservabilityWitness(AbstractEvent e, List<AbstractEvent> trace,
        Dictionary<string, IReadOnlyList<AbstractEvent>> alternatives, CoobservabilityArchitecture architecture)
    {
        Event = e;
        Trace = trace.AsReadOnly();
        ConfusingTraces = new ReadOnlyDictionary<string, IReadOnlyList<AbstractEvent>>(alternatives);
        Architecture = architecture;
    }

    /// <summary>Gets the disputed controllable event.</summary>
    /// <value>The extension to append to each prefix when replaying the counterexample.</value>
    public AbstractEvent Event { get; }

    /// <summary>Gets the actual specification prefix, excluding the disputed event.</summary>
    /// <value>A prefix requiring a veto for C&amp;P or an authorization for D&amp;A.</value>
    public IReadOnlyList<AbstractEvent> Trace { get; }

    /// <summary>Gets one opposing prefix for each site controlling the disputed event.</summary>
    /// <value>Prefixes keyed by site name, excluding the event. Empty if no site has authority.</value>
    public IReadOnlyDictionary<string, IReadOnlyList<AbstractEvent>> ConfusingTraces { get; }

    /// <summary>Gets the fusion rule that failed.</summary>
    /// <value>The architecture supplied to the verifier.</value>
    public CoobservabilityArchitecture Architecture { get; }
}

/// <summary>Exact tuple verifiers for decentralized control with partial observation.</summary>
/// <remarks>
/// <para>K. Rudie and W. M. Wonham, “Think Globally, Act Locally: Decentralized Supervisory Control,”
/// IEEE TAC, 1992; T.-S. Yoo and S. Lafortune, “A General Architecture for Decentralized Supervisory
/// Control of Discrete-Event Systems,” Discrete Event Dynamic Systems, 2002; K. Cai, R. Zhang and
/// W. M. Wonham, “Relative Coobservability for Decentralized Supervisory Control of Discrete-Event
/// Systems,” 2016 preprint, SIAM Journal on Control and Optimization, 2019.</para>
/// <para>The verifier uses generated languages intersected with the plant, without trimming or implicit
/// self-loops. It checks only globally controllable events. An event requiring a decision but assigned
/// to no site fails. Controllability and nonblocking are separate properties.</para>
/// </remarks>
public static class CoobservabilityAlgorithms
{
    /// <summary>Checks decentralized coobservability of a generated specification language.</summary>
    /// <param name="plant">Plant defining possible extensions.</param>
    /// <param name="spec">Generator of legal prefixes K.</param>
    /// <param name="sites">Sites with distinct names and possibly overlapping alphabets.</param>
    /// <param name="architecture">Decision fusion rule.</param>
    /// <param name="witness">An actual prefix, disputed event and local lookalikes; null on success.</param>
    /// <returns>True if some responsible site can make each required decision with certainty.</returns>
    /// <remarks>For C&amp;P, every illegal feasible extension requires a site with no legal lookalike
    /// extension. For D&amp;A, every legal extension requires a site with no illegal feasible lookalike
    /// extension. The tuple search is polynomial for a fixed number of sites, exponential in that number.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A site is null or a name is repeated.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The architecture is unknown.</exception>
    public static bool IsCoobservable(DFA plant, DFA spec, IReadOnlyList<DecentralizedControlSite> sites,
        CoobservabilityArchitecture architecture, out CoobservabilityWitness witness)
    {
        if (spec == null) throw new ArgumentNullException(nameof(spec));
        return Verify(plant, spec, spec, sites, architecture, out witness);
    }

    /// <summary>Checks coobservability without returning a counterexample.</summary>
    /// <param name="plant">Plant defining possible extensions.</param>
    /// <param name="spec">Generator of legal prefixes K.</param>
    /// <param name="sites">Sites with distinct names.</param>
    /// <param name="architecture">Decision fusion rule.</param>
    /// <returns>True if all required local decisions can be made.</returns>
    /// <remarks>Uses the same generated-language conditions as the witness overload.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A site is null or a name is repeated.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The architecture is unknown.</exception>
    public static bool IsCoobservable(DFA plant, DFA spec, IReadOnlyList<DecentralizedControlSite> sites,
        CoobservabilityArchitecture architecture) => IsCoobservable(plant, spec, sites, architecture, out _);

    /// <summary>Checks architecture-specific relative coobservability against a fixed ambient language.</summary>
    /// <param name="plant">Plant defining possible extensions.</param>
    /// <param name="sublanguage">Generator of legal prefixes K, assumed contained in C.</param>
    /// <param name="ambientLanguage">Generator of ambient prefixes C.</param>
    /// <param name="sites">Sites with distinct names.</param>
    /// <param name="architecture">Decision fusion rule.</param>
    /// <param name="witness">An actual K prefix and opposing ambient prefixes, or null on success.</param>
    /// <returns>True if each required decision has at least one unconfused responsible site.</returns>
    /// <remarks>Uses the ambient lookalikes of Cai, Zhang and Wonham with an existential site decision
    /// for the selected fusion rule, not the stronger requirement that every site agree. A C&amp;P
    /// lookalike must still extend in K. A D&amp;A lookalike can leave K before the disputed event.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A site is null or a name is repeated.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The architecture is unknown.</exception>
    public static bool IsRelativelyCoobservable(DFA plant, DFA sublanguage, DFA ambientLanguage,
        IReadOnlyList<DecentralizedControlSite> sites, CoobservabilityArchitecture architecture,
        out CoobservabilityWitness witness) => Verify(plant, sublanguage, ambientLanguage, sites, architecture, out witness);

    private static bool Verify(DFA plant, DFA sublanguage, DFA ambientLanguage,
        IReadOnlyList<DecentralizedControlSite> sites, CoobservabilityArchitecture architecture,
        out CoobservabilityWitness witness)
    {
        if (sites == null) throw new ArgumentNullException(nameof(sites));
        if (sites.Any(s => s == null) || sites.Select(s => s.Name).Distinct().Count() != sites.Count)
            throw new ArgumentException("Expected non-null sites with distinct names.", nameof(sites));
        if (architecture != CoobservabilityArchitecture.ConjunctivePermissive &&
            architecture != CoobservabilityArchitecture.DisjunctiveAntiPermissive)
            throw new ArgumentOutOfRangeException(nameof(architecture));

        var g = Node.Read(plant, nameof(plant));
        var k = Node.Restrict(g, Node.Read(sublanguage, nameof(sublanguage)), false);
        var c = ReferenceEquals(sublanguage, ambientLanguage) ? k :
            Node.Restrict(g, Node.Read(ambientLanguage, nameof(ambientLanguage)), false);
        witness = null;
        if (k == null || c == null) return true;

        // Only responsible sites need coordinates. Events with the same owners share a search.
        var groups = plant.Events.Where(e => e.IsControllable)
            .GroupBy(e => new HashSet<DecentralizedControlSite>(sites.Where(s => s.ControllableEvents.Contains(e))),
                HashSet<DecentralizedControlSite>.CreateSetComparer());
        foreach (var group in groups)
        {
            var owners = sites.Where(group.Key.Contains).ToArray();
            witness = Search(k, c, owners, group.ToArray(), architecture);
            if (witness != null) return false;
        }
        return true;
    }

    // Coordinate zero is the actual (G,K) state. Other coordinates carry both (G,C)
    // and the corresponding (G,K) state, null after the local trace leaves K.
    private sealed class Position : IEquatable<Position>
    {
        internal readonly (Node Context, Node Legal)[] Coordinates;
        internal readonly Position Previous;
        internal readonly AbstractEvent Event;
        internal readonly int MovingSite;

        internal Position((Node, Node)[] coordinates, Position previous, AbstractEvent e, int movingSite)
        {
            Coordinates = coordinates;
            Previous = previous;
            Event = e;
            MovingSite = movingSite;
        }

        /// <summary>Compares the automaton coordinates independently of the route taken.</summary>
        /// <param name="other">Another verifier position.</param>
        /// <returns>True for equal automaton tuples.</returns>
        public bool Equals(Position other) => other != null && Coordinates.SequenceEqual(other.Coordinates);

        /// <inheritdoc/>
        public override bool Equals(object obj) => Equals(obj as Position);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hash = 17;
            foreach (var pair in Coordinates) hash = unchecked(hash * 31 + pair.GetHashCode());
            return hash;
        }
    }

    private static CoobservabilityWitness Search(Node k, Node c, DecentralizedControlSite[] owners,
        AbstractEvent[] events, CoobservabilityArchitecture architecture)
    {
        var visible = owners.Select(s => new HashSet<AbstractEvent>(s.ObservableEvents)).ToArray();
        var coordinates = Enumerable.Repeat((c, k), owners.Length + 1).ToArray();
        coordinates[0] = (k, k);
        var start = new Position(coordinates, null, null, 0);
        var visited = new HashSet<Position> { start };
        var queue = new Queue<Position>();
        queue.Enqueue(start);
        void Visit(Position next)
        {
            if (visited.Add(next)) queue.Enqueue(next);
        }

        var requireLegal = architecture == CoobservabilityArchitecture.DisjunctiveAntiPermissive;
        while (queue.Count != 0)
        {
            var position = queue.Dequeue();
            var tuple = position.Coordinates;
            var actual = tuple[0].Legal;
            foreach (var e in events)
            {
                if (!actual.Plant.Next.ContainsKey(e) || actual.Next.ContainsKey(e) != requireLegal) continue;
                var confused = true;
                for (var i = 1; i < tuple.Length; i++)
                {
                    var (context, legal) = tuple[i];
                    if (context.Plant.Next.ContainsKey(e) && (legal?.Step(e) != null) != requireLegal) continue;
                    confused = false;
                    break;
                }
                if (confused) return Replay(position, e, owners, visible, architecture);
            }

            // A local hidden move changes just that coordinate, even if another site sees it.
            for (var i = 1; i < tuple.Length; i++)
                foreach (var edge in tuple[i].Context.Next)
                {
                    if (visible[i - 1].Contains(edge.Key)) continue;
                    var next = tuple.ToArray();
                    next[i] = (edge.Value, tuple[i].Legal?.Step(edge.Key));
                    Visit(new Position(next, position, edge.Key, i));
                }

            // The actual prefix synchronizes with exactly the sites observing this event.
            foreach (var edge in actual.Next)
            {
                var next = tuple.ToArray();
                next[0] = (edge.Value, edge.Value);
                var possible = true;
                for (var i = 1; i < tuple.Length; i++)
                {
                    if (!visible[i - 1].Contains(edge.Key)) continue;
                    if (!tuple[i].Context.Next.TryGetValue(edge.Key, out var target))
                    {
                        possible = false;
                        break;
                    }
                    next[i] = (target, tuple[i].Legal?.Step(edge.Key));
                }
                if (possible) Visit(new Position(next, position, edge.Key, 0));
            }
        }
        return null;
    }

    private static CoobservabilityWitness Replay(Position position, AbstractEvent e, DecentralizedControlSite[] owners,
        HashSet<AbstractEvent>[] visible, CoobservabilityArchitecture architecture)
    {
        var trace = new List<AbstractEvent>();
        var others = owners.Select(_ => new List<AbstractEvent>()).ToArray();
        for (var p = position; p.Previous != null; p = p.Previous)
        {
            if (p.MovingSite != 0) others[p.MovingSite - 1].Add(p.Event);
            else
            {
                trace.Add(p.Event);
                for (var i = 0; i < owners.Length; i++)
                    if (visible[i].Contains(p.Event)) others[i].Add(p.Event);
            }
        }

        trace.Reverse();
        var alternatives = new Dictionary<string, IReadOnlyList<AbstractEvent>>();
        for (var i = 0; i < owners.Length; i++)
        {
            others[i].Reverse();
            alternatives.Add(owners[i].Name, others[i].AsReadOnly());
        }
        return new CoobservabilityWitness(e, trace, alternatives, architecture);
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Checks coobservability with this automaton as the plant.</summary>
    /// <param name="spec">Generator of legal prefixes.</param>
    /// <param name="sites">Local observation and control assignments.</param>
    /// <param name="architecture">Decision fusion rule.</param>
    /// <param name="witness">A counterexample on failure, otherwise null.</param>
    /// <returns>True if every required decision can be resolved.</returns>
    /// <remarks>Uses the generated-language tuple verifier in <see cref="CoobservabilityAlgorithms"/>.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A site is null, a name is repeated or the architecture is invalid.</exception>
    public bool IsCoobservable(DFA spec, IReadOnlyList<DecentralizedControlSite> sites,
        CoobservabilityArchitecture architecture, out CoobservabilityWitness witness) =>
        CoobservabilityAlgorithms.IsCoobservable(this, spec, sites, architecture, out witness);

    /// <summary>Checks coobservability with this plant without returning a witness.</summary>
    /// <param name="spec">Generator of legal prefixes.</param>
    /// <param name="sites">Local observation and control assignments.</param>
    /// <param name="architecture">Decision fusion rule.</param>
    /// <returns>True if every required decision can be resolved.</returns>
    /// <remarks>Uses the same conditions as the witness overload.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A site is null, a name is repeated or the architecture is invalid.</exception>
    public bool IsCoobservable(DFA spec, IReadOnlyList<DecentralizedControlSite> sites,
        CoobservabilityArchitecture architecture) => IsCoobservable(spec, sites, architecture, out _);

    /// <summary>Checks architecture-specific relative coobservability with this plant.</summary>
    /// <param name="sublanguage">Generator of legal prefixes.</param>
    /// <param name="ambientLanguage">Generator of the ambient lookalikes.</param>
    /// <param name="sites">Local observation and control assignments.</param>
    /// <param name="architecture">Decision fusion rule.</param>
    /// <param name="witness">A counterexample on failure, otherwise null.</param>
    /// <returns>True if every required decision can be resolved against the ambient language.</returns>
    /// <remarks>Uses the ambient-prefix variant in <see cref="CoobservabilityAlgorithms"/>.</remarks>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">A site is null, a name is repeated or the architecture is invalid.</exception>
    public bool IsRelativelyCoobservable(DFA sublanguage, DFA ambientLanguage,
        IReadOnlyList<DecentralizedControlSite> sites, CoobservabilityArchitecture architecture,
        out CoobservabilityWitness witness) =>
        CoobservabilityAlgorithms.IsRelativelyCoobservable(this, sublanguage, ambientLanguage, sites, architecture, out witness);
}
