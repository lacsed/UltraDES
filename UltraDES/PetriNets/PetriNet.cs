// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-22-2020

using System;
using System.Collections.Generic;
using System.Linq;
using Weight = System.Collections.Generic.Dictionary<UltraDES.PetriNets.Node, System.Collections.Generic.Dictionary<UltraDES.PetriNets.Node, uint>>;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a weighted place/transition Petri net <c>N = (P, T, F, W)</c> supporting firing simulation,
    /// structural analysis (siphons, traps, incidence matrix), Karp-Miller coverability and reachability analysis,
    /// net composition, and Graphviz DOT visualization.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A Petri net is stored as a directed bipartite weighted graph whose vertices are <see cref="Place"/> and
    /// <see cref="Transition"/> nodes discovered from the arcs supplied at construction (isolated nodes without
    /// incident arcs are not tracked).
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989. doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public class PetriNet
    {
        /// <summary>
        /// Gets the name of this Petri net.
        /// </summary>
        /// <value>The identifier string assigned at construction.</value>
        public string Name { get; }

        /// <summary>
        /// The places
        /// </summary>
        private readonly HashSet<Place> _places = new HashSet<Place>();
        /// <summary>
        /// The transitions
        /// </summary>
        private readonly HashSet<Transition> _transitions = new HashSet<Transition>();
        /// <summary>
        /// The weights
        /// </summary>
        private readonly Weight _weights = new Dictionary<Node, Dictionary<Node, uint>>();

        /// <summary>
        /// Gets the places belonging to this Petri net.
        /// </summary>
        /// <value>
        /// A read-only view over the set of <see cref="Place"/> instances incident to at least one arc in the net.
        /// </value>
        public IEnumerable<Place> Places => _places;
        /// <summary>
        /// Gets the transitions belonging to this Petri net.
        /// </summary>
        /// <value>
        /// A read-only view over the set of <see cref="Transition"/> instances incident to at least one arc in the net.
        /// </value>
        public IEnumerable<Transition> Transitions => _transitions;

        /// <summary>
        /// Initializes a new <see cref="PetriNet"/> from separate collections of weighted place-to-transition input
        /// arcs and transition-to-place output arcs.
        /// </summary>
        /// <param name="inputs">
        /// Input arcs <c>(p, t, weight)</c> directed from place <c>p</c> to transition <c>t</c>. Must not be
        /// <c>null</c>.
        /// </param>
        /// <param name="outputs">
        /// Output arcs <c>(p, t, weight)</c> directed from transition <c>t</c> to place <c>p</c>. Must not be
        /// <c>null</c>.
        /// </param>
        /// <param name="name">The name of the Petri net.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="inputs"/> or <paramref name="outputs"/> is <c>null</c>, or when an arc has a
        /// <c>null</c> source node.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when duplicate arcs with the same directed endpoint pair but different weights are supplied.
        /// </exception>
        /// <exception cref="Exception">
        /// Thrown when an arc contains a <c>null</c> destination node (failing the bipartite endpoint check).
        /// </exception>
        public PetriNet(IEnumerable<(Place p, Transition t, uint weight)> inputs, IEnumerable<(Place p, Transition t, uint weight)> outputs, string name)
        :this(inputs.Select(i => ((Node)i.p, (Node)i.t, i.weight)).Union(outputs.Select(o => ((Node)o.t,(Node)o.p,o.weight ))), name)
        { }

        /// <summary>
        /// Initializes a new <see cref="PetriNet"/> from a collection of directed, weighted arcs connecting places
        /// and transitions.
        /// </summary>
        /// <param name="arcs">
        /// The directed weighted arcs <c>(x, y, weight)</c>. Each arc must connect a <see cref="Place"/> to a
        /// <see cref="Transition"/> or vice versa, with no duplicate <c>(x, y)</c> pairs. Must not be <c>null</c>.
        /// </param>
        /// <param name="name">The name of the Petri net.</param>
        /// <exception cref="Exception">
        /// Thrown when an arc does not connect a <see cref="Place"/> with a <see cref="Transition"/> (for example,
        /// place-to-place, transition-to-transition, or a <c>null</c> target node).
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="arcs"/> contains duplicate directed endpoint pairs <c>(x, y)</c>.
        /// </exception>
        /// <exception cref="ArgumentNullException">
        /// Thrown when an arc has a <c>null</c> source node <c>x</c>.
        /// </exception>
        /// <remarks>
        /// Populates internal place, transition, and adjacency structures in O(|F|) average time and space, where
        /// |F| is the number of arcs.
        /// </remarks>
        public PetriNet(IEnumerable<(Node x, Node y, uint weight)> arcs, string name)
        {
            Name = name;
            foreach (var (x, y,w) in arcs)
            {
                if (x is Place)
                {
                    _places.Add(x as Place);
                    if(!(y is Transition)) throw new Exception("An arc should be composed of a Place and a Transition");
                    _transitions.Add(y as Transition);
                }
                else
                {
                    _transitions.Add(x as Transition);
                    if (!(y is Place)) throw new Exception("An arc should be composed of a Place and a Transition");
                    _places.Add(y as Place);
                }

                if (!_weights.ContainsKey(x)) _weights.Add(x, new Dictionary<Node, uint>(1));
                _weights[x].Add(y, w);
            }
        }

        /// <summary>
        /// Initializes a new <see cref="PetriNet"/> from a collection of <see cref="Arc"/> instances.
        /// </summary>
        /// <param name="arcs">
        /// The directed weighted arcs defining the net. Each arc must connect a <see cref="Place"/> and a
        /// <see cref="Transition"/> with no duplicate directed pairs. Must not be <c>null</c>.
        /// </param>
        /// <param name="name">The name of the Petri net.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="arcs"/> is <c>null</c> or an arc has a <c>null</c> source node.
        /// </exception>
        /// <exception cref="Exception">
        /// Thrown when an arc does not connect a <see cref="Place"/> with a <see cref="Transition"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="arcs"/> contains duplicate directed endpoint pairs.
        /// </exception>
        public PetriNet(IEnumerable<Arc> arcs, string name) : this(arcs.Select(a => (a.N1, a.N2, a.Weight)), name) { }

        /// <summary>
        /// Initializes a new ordinary (unit-weight) <see cref="PetriNet"/> from a collection of directed arcs,
        /// assigning weight <c>1</c> to every arc.
        /// </summary>
        /// <param name="arcs">
        /// The directed arcs <c>(x, y)</c>, each connecting a <see cref="Place"/> and a <see cref="Transition"/>
        /// without duplicate directed pairs. Must not be <c>null</c>.
        /// </param>
        /// <param name="name">The name of the Petri net.</param>
        /// <exception cref="Exception">
        /// Thrown when an arc does not connect a <see cref="Place"/> with a <see cref="Transition"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="arcs"/> contains duplicate directed endpoint pairs <c>(x, y)</c>.
        /// </exception>
        /// <exception cref="ArgumentNullException">
        /// Thrown when an arc has a <c>null</c> source node <c>x</c>.
        /// </exception>
        /// <remarks>
        /// Populates internal structures in O(|F|) average time and space, where |F| is the number of arcs.
        /// </remarks>
        public PetriNet(IEnumerable<(Node x, Node y)> arcs, string name)
        {
            Name = name;
            foreach (var (x, y) in arcs)
            {
                var w = 1u;
                if (x is Place)
                {
                    _places.Add(x as Place);
                    if (!(y is Transition)) throw new Exception("An arc should be composed of a Place and a Transition");
                    _transitions.Add(y as Transition);
                }
                else
                {
                    _transitions.Add(x as Transition);
                    if (!(y is Place)) throw new Exception("An arc should be composed of a Place and a Transition");
                    _places.Add(y as Place);
                }

                if (!_weights.ContainsKey(x)) _weights.Add(x, new Dictionary<Node, uint>(1));
                _weights[x].Add(y, w);
            }
        }

        /// <summary>
        /// Gets a deferred sequence of all directed arcs <c>(x, y)</c> stored in this Petri net (including any arcs
        /// added with weight <c>0</c>).
        /// </summary>
        /// <value>A lazy <see cref="IEnumerable{T}"/> yielding every <c>(source, target)</c> pair.</value>
        public IEnumerable<(Node x, Node y)> Arcs => _weights.SelectMany(kvp1 => kvp1.Value.Select(kvp2 => (kvp1.Key, kvp2.Key)));
        //public IEnumerable<(Node y, Node x)> InverseArcs => _weights.SelectMany(kvp1 => kvp1.Value.Select(kvp2 => (kvp2.Key, kvp1.Key)));
        /// <summary>
        /// Returns the preset (<c>•b</c>) of node <paramref name="b"/>: all nodes with a strictly positive weighted
        /// arc directed into <paramref name="b"/>.
        /// </summary>
        /// <param name="b">The target node whose incoming neighbors are requested.</param>
        /// <returns>
        /// A deferred sequence of predecessor <see cref="Node"/> instances satisfying <c>Weight(x, b) &gt; 0</c>.
        /// </returns>
        /// <remarks>
        /// Scans all stored arcs in O(|F|) time upon enumeration, where |F| is the number of arcs in the net.
        /// </remarks>
        public IEnumerable<Node> Inputs(Node b) => Arcs.Where(arc => arc.y == b && Weight(arc.x,arc.y)>0).Select(arc => arc.x);
        /// <summary>
        /// Returns the postset (<c>b•</c>) of node <paramref name="b"/>: all nodes reachable from <paramref name="b"/>
        /// via a strictly positive weighted arc.
        /// </summary>
        /// <param name="b">The source node whose outgoing neighbors are requested.</param>
        /// <returns>
        /// A deferred sequence of successor <see cref="Node"/> instances satisfying <c>Weight(b, y) &gt; 0</c>.
        /// </returns>
        /// <remarks>
        /// Scans all stored arcs in O(|F|) time upon enumeration, where |F| is the number of arcs in the net.
        /// </remarks>
        public IEnumerable<Node> Outputs(Node b) => Arcs.Where(arc => arc.x == b && Weight(arc.x, arc.y) > 0).Select(arc => arc.y);
        /// <summary>
        /// Returns the preset transitions (<c>•p</c>) that deposit tokens into place <paramref name="p"/> via
        /// positively weighted arcs.
        /// </summary>
        /// <param name="p">The place whose input transitions are requested.</param>
        /// <returns>A deferred sequence of input <see cref="Transition"/> instances.</returns>
        public IEnumerable<Transition> Inputs(Place p) => Inputs(p as Node).OfType<Transition>();
        /// <summary>
        /// Returns the postset transitions (<c>p•</c>) that consume tokens from place <paramref name="p"/> via
        /// positively weighted arcs.
        /// </summary>
        /// <param name="p">The place whose output transitions are requested.</param>
        /// <returns>A deferred sequence of output <see cref="Transition"/> instances.</returns>
        public IEnumerable<Transition> Outputs(Place p) => Outputs(p as Node).OfType<Transition>();
        /// <summary>
        /// Returns the preset places (<c>•t</c>) from which transition <paramref name="p"/> consumes tokens via
        /// positively weighted arcs.
        /// </summary>
        /// <param name="p">The transition whose input places are requested.</param>
        /// <returns>A deferred sequence of input <see cref="Place"/> instances.</returns>
        public IEnumerable<Place> Inputs(Transition p) => Inputs(p as Node).OfType<Place>();
        /// <summary>
        /// Returns the postset places (<c>t•</c>) into which transition <paramref name="p"/> deposits tokens via
        /// positively weighted arcs.
        /// </summary>
        /// <param name="p">The transition whose output places are requested.</param>
        /// <returns>A deferred sequence of output <see cref="Place"/> instances.</returns>
        public IEnumerable<Place> Outputs(Transition p) => Outputs(p as Node).OfType<Place>();

        /// <summary>
        /// Returns the weight of the directed arc from <paramref name="x"/> to <paramref name="y"/>, or <c>0</c> if
        /// no such arc is present.
        /// </summary>
        /// <param name="x">The source node. Must not be <c>null</c>.</param>
        /// <param name="y">The destination node. Must not be <c>null</c> when <paramref name="x"/> has outgoing arcs.</param>
        /// <returns>The non-negative arc multiplicity, or <c>0</c> if the arc does not exist.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="x"/> is <c>null</c>, or when <paramref name="y"/> is <c>null</c> and
        /// <paramref name="x"/> has outgoing arcs.
        /// </exception>
        public uint Weight(Node x, Node y) => _weights.ContainsKey(x) ? _weights[x].ContainsKey(y) ? _weights[x][y] : 0u : 0u;
        /// <summary>
        /// Returns the pre-incidence weight <c>Pre(p, t) = Weight(p, t)</c> of the arc from place <paramref name="p"/>
        /// to transition <paramref name="t"/>.
        /// </summary>
        /// <param name="p">The input place. Must not be <c>null</c>.</param>
        /// <param name="t">The transition.</param>
        /// <returns>
        /// The number of tokens required and consumed from <paramref name="p"/> when <paramref name="t"/> fires, or
        /// <c>0</c> if no arc exists.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="p"/> is <c>null</c>, or when <paramref name="t"/> is <c>null</c> and
        /// <paramref name="p"/> has outgoing arcs.
        /// </exception>
        public uint Input(Place p, Transition t) => Weight(p, t);
        /// <summary>
        /// Returns the post-incidence weight <c>Post(p, t) = Weight(t, p)</c> of the arc from transition
        /// <paramref name="t"/> to place <paramref name="p"/>.
        /// </summary>
        /// <param name="p">The output place.</param>
        /// <param name="t">The transition. Must not be <c>null</c>.</param>
        /// <returns>
        /// The number of tokens deposited into <paramref name="p"/> when <paramref name="t"/> fires, or <c>0</c> if
        /// no arc exists.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="t"/> is <c>null</c>, or when <paramref name="p"/> is <c>null</c> and
        /// <paramref name="t"/> has outgoing arcs.
        /// </exception>
        public uint Output(Place p, Transition t) => Weight(t, p);
        /// <summary>
        /// Returns all transitions enabled at marking <paramref name="m"/>.
        /// </summary>
        /// <param name="m">The current marking. Must not be <c>null</c>.</param>
        /// <returns>
        /// A deferred sequence of <see cref="Transition"/> instances for which every input place <c>p</c> satisfies
        /// <c>m[p] &gt;= Weight(p, t)</c> or <c>m[p] == null</c> (<c>ω</c>). Transitions without positively weighted
        /// input places are always enabled.
        /// </returns>
        /// <remarks>
        /// Full enumeration takes O(|T| · |F|) time because <see cref="Inputs(Transition)"/> scans all arcs for each
        /// transition.
        /// </remarks>
        public IEnumerable<Transition> EnabledTransitions(Marking m) => _transitions.Where(t => Inputs(t).All(p => m[p] >= _weights[p][t] || m[p] == null));

        /// <summary>
        /// Fires a single enabled transition <paramref name="t"/> from marking <paramref name="m"/>,
        /// consuming <c>Weight(p, t)</c> tokens from each input place and producing <c>Weight(t, p)</c>
        /// tokens in each output place. Places marked with <c>ω</c> (<c>null</c>) are always sufficient and remain
        /// <c>ω</c>.
        /// </summary>
        /// <param name="m">The current marking. Must not be <c>null</c>.</param>
        /// <param name="t">The transition to fire.</param>
        /// <returns>
        /// A new <see cref="Marking"/> resulting from firing <paramref name="t"/>. The input marking
        /// <paramref name="m"/> is not mutated.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown if <paramref name="t"/> is not enabled at <paramref name="m"/> (some input place has a finite token
        /// count strictly less than the input arc weight).
        /// </exception>
        /// <remarks>
        /// First validates enabling over all input places, then subtracts input arc weights and adds output arc
        /// weights using nullable unsigned arithmetic (preserving <c>null</c> / <c>ω</c>). Runs in
        /// O(|F| + (|•t| + |t•|) · |P|) time because each <see cref="Marking.Update(Place, Nullable{uint})"/> copies the
        /// marking dictionary.
        /// </remarks>
        public Marking Fire(Marking m, Transition t)
        {
            foreach (var p in Inputs(t))
            {
                var weight = Weight(p, t);
                var tokens = m[p];
                if (tokens.HasValue && tokens.Value < weight)
                    throw new InvalidOperationException($"Transition '{t}' is not enabled at place '{p}': has {tokens.Value} token(s), requires {weight}.");
            }

            return Outputs(t).Aggregate(Inputs(t).Aggregate(m, (mark, p) => mark.Update(p, mark[p] - _weights[p][t])),
                (mark, p) => mark.Update(p, mark[p] + _weights[t][p]));
        }

        /// <summary>
        /// Fires a sequence of transitions in order starting from marking <paramref name="m"/> by repeatedly invoking
        /// <see cref="Fire(Marking, Transition)"/>. Places marked with <c>ω</c> (<c>null</c>) are always sufficient
        /// and remain <c>ω</c>.
        /// </summary>
        /// <param name="m">The initial marking. Must not be <c>null</c>.</param>
        /// <param name="transitions">The ordered sequence of transitions to fire. Must not be <c>null</c>.</param>
        /// <returns>
        /// The resulting <see cref="Marking"/> after firing every transition in <paramref name="transitions"/>, or
        /// <paramref name="m"/> unchanged if <paramref name="transitions"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="transitions"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown if any transition in <paramref name="transitions"/> is not enabled at the intermediate marking when
        /// it is fired.
        /// </exception>
        /// <remarks>
        /// Does not mutate <paramref name="m"/>. Runs in O(k · (|F| + d · |P|)) time, where k is the number of
        /// transitions fired and d is the maximum incident degree of a transition.
        /// </remarks>
        public Marking Fire(Marking m, IEnumerable<Transition> transitions) => transitions.Aggregate(m, Fire);

        /// <summary>
        /// Determines whether the given set of places <c>S</c> is a siphon, i.e., <c>•S ⊆ S•</c>
        /// (every transition that deposits tokens into <c>S</c> also removes tokens from <c>S</c>).
        /// </summary>
        /// <param name="places">The set of places <c>S</c>. Must not be <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <c>•S ⊆ S•</c> (including vacuously when <paramref name="places"/> is empty); otherwise,
        /// <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="places"/> is <c>null</c>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Builds the union of presets <c>•S</c> and postsets <c>S•</c> as hash sets and checks subset inclusion in
        /// O(|S| · |F|) time. Once a siphon becomes empty of tokens, it remains permanently empty under any firing
        /// sequence (Murata, 1989).
        /// </para>
        /// </remarks>
        public bool IsSiphon(IEnumerable<Place> places)
        {
            var sInput = new HashSet<Transition>(places.SelectMany(Inputs));
            var sOutput = new HashSet<Transition>(places.SelectMany(Outputs));

            return sInput.IsSubsetOf(sOutput);
        }

        /// <summary>
        /// Determines whether the given set of places <c>S</c> is a trap, i.e., <c>S• ⊆ •S</c>
        /// (every transition that removes tokens from <c>S</c> also deposits tokens into <c>S</c>).
        /// </summary>
        /// <param name="places">The set of places <c>S</c>. Must not be <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <c>S• ⊆ •S</c> (including vacuously when <paramref name="places"/> is empty); otherwise,
        /// <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="places"/> is <c>null</c>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Builds the union of presets <c>•S</c> and postsets <c>S•</c> as hash sets and checks subset inclusion in
        /// O(|S| · |F|) time. Once a trap is marked (in an ordinary net), it remains marked under every firing
        /// sequence (Murata, 1989).
        /// </para>
        /// </remarks>
        public bool IsTrap(IEnumerable<Place> places)
        {
            var sInput = new HashSet<Transition>(places.SelectMany(Inputs));
            var sOutput = new HashSet<Transition>(places.SelectMany(Outputs));

            return sOutput.IsSubsetOf(sInput);
        }

        private sealed class CoverNode
        {
            public Marking M { get; }
            public CoverNode Parent { get; }

            public CoverNode(Marking m, CoverNode parent)
            {
                M = m;
                Parent = parent;
            }
        }

        private sealed class MarkingEqualityComparer : IEqualityComparer<Marking>
        {
            private readonly Place[] _places;

            public MarkingEqualityComparer(Place[] places) => _places = places;

            public bool Equals(Marking x, Marking y)
            {
                if (ReferenceEquals(x, y)) return true;
                if (x is null || y is null) return false;
                foreach (var p in _places)
                    if (x[p] != y[p]) return false;
                return true;
            }

            public int GetHashCode(Marking obj)
            {
                if (obj is null) return 0;
                unchecked
                {
                    int hash = 17;
                    foreach (var p in _places)
                    {
                        var v = obj[p];
                        hash = hash * 31 + (v.HasValue ? v.Value.GetHashCode() : -1);
                    }
                    return hash;
                }
            }
        }

        private sealed class EdgeEqualityComparer : IEqualityComparer<(Marking o, Transition t, Marking d)>
        {
            private readonly MarkingEqualityComparer _markingComparer;

            public EdgeEqualityComparer(MarkingEqualityComparer markingComparer) => _markingComparer = markingComparer;

            public bool Equals((Marking o, Transition t, Marking d) x, (Marking o, Transition t, Marking d) y) =>
                EqualityComparer<Transition>.Default.Equals(x.t, y.t) &&
                _markingComparer.Equals(x.o, y.o) &&
                _markingComparer.Equals(x.d, y.d);

            public int GetHashCode((Marking o, Transition t, Marking d) obj)
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 31 + _markingComparer.GetHashCode(obj.o);
                    hash = hash * 31 + (obj.t != null ? obj.t.GetHashCode() : 0);
                    hash = hash * 31 + _markingComparer.GetHashCode(obj.d);
                    return hash;
                }
            }
        }

        private static bool IsLessOrEqual(Marking a, Marking b, Place[] places)
        {
            foreach (var p in places)
            {
                var av = a[p];
                var bv = b[p];
                if (bv.HasValue && (!av.HasValue || av.Value > bv.Value))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Builds the Karp-Miller coverability tree starting from initial marking <paramref name="m0"/> using
        /// breadth-first exploration with <c>ω</c>-acceleration (<c>null</c> represents <c>ω</c> / unboundedness).
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <c>null</c>.</param>
        /// <returns>
        /// A materialized list of directed edges <c>(o, t, d)</c> of the coverability tree in breadth-first discovery
        /// order, or an empty sequence if no transition is enabled at <paramref name="m0"/>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Algorithm: Normalizes <paramref name="m0"/> to the net's place set and explores reachable markings with a
        /// FIFO queue. Already-expanded markings are tracked in a hash set and left as leaf nodes when rediscovered.
        /// After firing each enabled transition to reach <c>m</c>, the algorithm repeatedly scans all ancestors
        /// <c>u</c> along the root-to-node path; whenever <c>u &lt;= m</c> and <c>u != m</c>, every finite place
        /// strictly increased relative to <c>u</c> is accelerated to <c>ω</c> (<c>null</c>) until a fixed point is
        /// reached.
        /// </para>
        /// <para>
        /// Complexity: Guaranteed to terminate for every finite Petri net by Dickson's lemma, though the worst-case
        /// tree size is non-primitive recursive in |P| and |T|. Does not mutate <paramref name="m0"/>.
        /// </para>
        /// <para>
        /// References: R. M. Karp and R. E. Miller, "Parallel program schemata", Journal of Computer and System
        /// Sciences 3(2), 147-195, 1969. doi:10.1016/S0022-0000(69)80011-5; T. Murata, "Petri nets: Properties,
        /// analysis and applications", Proceedings of the IEEE 77(4), 541-580, 1989. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public IEnumerable<(Marking o, Transition t, Marking d)> CoverabilityTree(Marking m0)
        {
            var places = _places.ToArray();
            var markingComparer = new MarkingEqualityComparer(places);
            var initial = new Marking(places.Select(p => (p, m0[p])));

            var queue = new Queue<CoverNode>();
            queue.Enqueue(new CoverNode(initial, null));

            var expanded = new HashSet<Marking>(markingComparer);
            var edges = new List<(Marking o, Transition t, Marking d)>();

            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                if (!expanded.Add(v.M)) continue;

                foreach (var t in EnabledTransitions(v.M))
                {
                    var m = Fire(v.M, t);

                    bool changed;
                    do
                    {
                        changed = false;
                        for (var u = v; u != null; u = u.Parent)
                        {
                            if (IsLessOrEqual(u.M, m, places) && !markingComparer.Equals(u.M, m))
                            {
                                foreach (var p in places)
                                {
                                    var uv = u.M[p];
                                    var mv = m[p];
                                    if (uv.HasValue && mv.HasValue && uv.Value < mv.Value)
                                    {
                                        m = m.Update(p, null);
                                        changed = true;
                                    }
                                }
                            }
                        }
                    } while (changed);

                    var child = new CoverNode(m, v);
                    edges.Add((v.M, t, m));
                    queue.Enqueue(child);
                }
            }

            return edges;
        }

        /// <summary>
        /// Builds the Karp-Miller coverability graph starting from initial marking <paramref name="m0"/> by merging
        /// equal-labeled nodes of the coverability tree.
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <c>null</c>.</param>
        /// <returns>
        /// A materialized list of distinct directed edges <c>(o, t, d)</c> of the coverability graph in
        /// first-occurrence breadth-first order, or an empty sequence if no transition is enabled at
        /// <paramref name="m0"/>.
        /// </returns>
        /// <remarks>
        /// Computes <see cref="CoverabilityTree(Marking)"/> and deduplicates edges <c>(o, t, d)</c> using a
        /// net-place-aware equality comparer (Karp and Miller, 1969; Murata, 1989).
        /// </remarks>
        public IEnumerable<(Marking o, Transition t, Marking d)> CoverabilityGraph(Marking m0)
        {
            var places = _places.ToArray();
            var seen = new HashSet<(Marking o, Transition t, Marking d)>(
                new EdgeEqualityComparer(new MarkingEqualityComparer(places)));
            var result = new List<(Marking o, Transition t, Marking d)>();

            foreach (var edge in CoverabilityTree(m0))
            {
                if (seen.Add(edge))
                    result.Add(edge);
            }

            return result;
        }

        /// <summary>
        /// Computes the finite reachability tree starting from initial marking <paramref name="m0"/>, or returns
        /// <c>null</c> if the net is unbounded from <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <c>null</c>.</param>
        /// <returns>
        /// The edges of the reachability tree (with previously expanded duplicate markings as leaves) if the net is
        /// bounded from <paramref name="m0"/>; otherwise, <c>null</c>.
        /// </returns>
        /// <remarks>
        /// Delegates to <see cref="CoverabilityTree(Marking)"/> and checks whether any edge endpoint contains
        /// <c>ω</c> (<c>null</c>). When the net is bounded, no <c>ω</c>-acceleration occurs and the coverability tree
        /// coincides with the reachability tree (Karp and Miller, 1969; Murata, 1989). Note that if no transition is
        /// enabled at <paramref name="m0"/>, an empty edge sequence is returned.
        /// </remarks>
        public IEnumerable<(Marking o, Transition t , Marking d)> ReachabilityTree(Marking m0)
        {
            var aux = CoverabilityTree(m0);

            return aux.Any(a => a.o.Values.Any(v => v.val == null) || a.d.Values.Any(v => v.val == null)) ? null : aux;
        }

        /// <summary>
        /// Computes the incidence matrix <c>C = Post − Pre</c>, where
        /// <c>C[i, j] = Weight(t_j, p_i) − Weight(p_i, t_j)</c> is the net token change in place <c>p_i</c> when
        /// transition <c>t_j</c> fires (yielding the state equation <c>M' = M + C · u</c>).
        /// </summary>
        /// <param name="placeIdx">
        /// When this method returns, contains a dictionary mapping each <see cref="Place"/> to its zero-based row
        /// index in the returned matrix.
        /// </param>
        /// <param name="transitionIdx">
        /// When this method returns, contains a dictionary mapping each <see cref="Transition"/> to its zero-based
        /// column index in the returned matrix.
        /// </param>
        /// <returns>
        /// A newly allocated <c>|P| × |T|</c> matrix indexed by <c>[placeIdx[p], transitionIdx[t]]</c>.
        /// </returns>
        /// <remarks>
        /// Row and column ordering follows the internal hash-set iteration order; use <paramref name="placeIdx"/> and
        /// <paramref name="transitionIdx"/> to map nodes to indices. Unsigned arc weights are cast to <see cref="int"/>.
        /// Time and space complexity are O(|P| · |T|) (Murata, 1989).
        /// </remarks>
        public int[,] IncidenceMatrix(out Dictionary<Place,int> placeIdx, out Dictionary<Transition, int> transitionIdx)
        {
            var p = _places.ToArray();
            var t = _transitions.ToArray();

            placeIdx = Enumerable.Range(0, p.Length).ToDictionary(i => p[i], i => i);
            transitionIdx = Enumerable.Range(0, t.Length).ToDictionary(j => t[j], j => j);

            var m = new int[p.Length, t.Length];

            for (int i = 0; i < p.Length; i++)
            {
                for (int j = 0; j < t.Length; j++)
                {
                    m[i, j] = (int) Weight(t[j], p[i]) - (int) Weight(p[i], t[j]);
                }   
            }

            return m;
        }


        /// <summary>
        /// Generates a Graphviz DOT description of this Petri net, optionally annotated with token counts from
        /// marking <paramref name="m"/>.
        /// </summary>
        /// <param name="m">
        /// The marking to display inside places, or <c>null</c> to treat all places as having <c>0</c> tokens.
        /// </param>
        /// <returns>
        /// A Graphviz <c>digraph</c> source string representing places as circles, transitions as filled black
        /// rectangles, and arcs labeled with their weight whenever the weight exceeds <c>1</c>.
        /// </returns>
        /// <remarks>
        /// Places with <c>ω</c> (<c>null</c>) tokens display <c>"ω"</c>, places with positive finite counts display
        /// the count, and places with <c>0</c> tokens have an empty interior label; node aliases are attached via
        /// <c>xlabel</c>.
        /// </remarks>
        public string ToDotCode(Marking m = null)
        {
            if(m == null) m = new Marking(_places.Select(p => (p, 0u)));

            var dot = @"digraph 
{
    
forcelabels = TRUE;
splines = FALSE;
";

            dot += "node [shape = circle, label = \"\"];\n";
            foreach (var p in _places)
            {
                if (m[p] == null) dot += $"\"{p}\" [ xlabel = <{p}>, label = \"ω\" ];\n";
                else if (m[p] > 0) dot += $"\"{p}\" [ xlabel = <{p}>, label = \"{m[p]}\" ];\n";
                else dot += $"\"{p}\" [ xlabel = <{p}>, label = \"\" ];\n";
            }

            dot += "node [shape = rectangle, style = filled, color = black, label = \"\",  width = 0.5, height = 0.05];\n";
            foreach (var t in _transitions)
            {
                dot += $"\"{t}\" [ xlabel = <{t}> ];\n";
            }

            foreach (var (x,y) in Arcs)
            {
                if (Weight(x, y) > 1) dot += $"\"{x}\" -> \"{y}\" [ label = \"{Weight(x, y)}\" ];\n";
                else dot += $"\"{x}\" -> \"{y}\" [ label = \"\" ];\n";
            }

            dot += "}";
            return dot;
        }

        /// <summary>
        /// Renders this Petri net as a standalone Graphviz HTML page via <see cref="ToDotCode(Marking)"/> and opens it
        /// in the system's default web browser.
        /// </summary>
        /// <param name="name">
        /// Base file name (without extension) for the generated <c>.html</c> file; invalid filename characters are
        /// replaced with underscores. Must not be <c>null</c>.
        /// </param>
        /// <param name="m">
        /// Optional marking to display inside places, or <c>null</c> for an empty (all-zero) marking.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="name"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="System.IO.IOException">
        /// Thrown if writing the output HTML file in the current working directory fails.
        /// </exception>
        /// <remarks>
        /// Side effects: creates <c>{name}.html</c> in the current working directory, launches the OS viewer
        /// (<c>xdg-open</c> on Linux or <c>cmd.exe</c> on Windows), and pauses the calling thread for 1 second.
        /// </remarks>
        public void ShowPetriNet(string name, Marking m = null)
        {
            Draw.ShowDotCode(ToDotCode(m), name);
        }

        /// <summary>
        /// Merges two Petri nets by taking the union of their weighted directed arcs, fusing places and transitions
        /// that share the same alias.
        /// </summary>
        /// <param name="p1">The first Petri net. Must not be <c>null</c>.</param>
        /// <param name="p2">The second Petri net. Must not be <c>null</c>.</param>
        /// <returns>
        /// A new <see cref="PetriNet"/> named <c>"{p1.Name}+{p2.Name}"</c> containing all arcs from both nets.
        /// Neither operand is mutated.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when both nets contain the same directed arc <c>(x, y)</c> with conflicting weights.
        /// </exception>
        /// <remarks>
        /// Runs in O(|F_1| + |F_2|) average time and space, where |F_1| and |F_2| are the arc counts of
        /// <paramref name="p1"/> and <paramref name="p2"/>.
        /// </remarks>
        public static PetriNet operator +(PetriNet p1, PetriNet p2)
        {
            var arcs = new Dictionary<(Node x, Node y), uint>();
            foreach (var (x, y) in p1.Arcs)
                arcs[(x, y)] = p1.Weight(x, y);

            foreach (var (x, y) in p2.Arcs)
            {
                var w2 = p2.Weight(x, y);
                if (arcs.TryGetValue((x, y), out var w1))
                {
                    if (w1 != w2)
                        throw new InvalidOperationException($"Arc ({x}, {y}) has conflicting weights ({w1} and {w2}) in nets '{p1.Name}' and '{p2.Name}'.");
                }
                else
                {
                    arcs[(x, y)] = w2;
                }
            }

            return new PetriNet(arcs.Select(kvp => (kvp.Key.x, kvp.Key.y, kvp.Value)), $"{p1.Name}+{p2.Name}");
        }

    }
}
