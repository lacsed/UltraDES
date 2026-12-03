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
    /// Class PetriNet.
    /// </summary>
    public class PetriNet
    {
        /// <summary>
        /// Gets the name.
        /// </summary>
        /// <value>The name.</value>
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
        /// Gets the places.
        /// </summary>
        /// <value>The places.</value>
        public IEnumerable<Place> Places => _places;
        /// <summary>
        /// Gets the transitions.
        /// </summary>
        /// <value>The transitions.</value>
        public IEnumerable<Transition> Transitions => _transitions;

        /// <summary>
        /// Initializes a new instance of the <see cref="PetriNet"/> class.
        /// </summary>
        /// <param name="inputs">The inputs.</param>
        /// <param name="outputs">The outputs.</param>
        /// <param name="name">The name.</param>
        public PetriNet(IEnumerable<(Place p, Transition t, uint weight)> inputs, IEnumerable<(Place p, Transition t, uint weight)> outputs, string name)
        :this(inputs.Select(i => ((Node)i.p, (Node)i.t, i.weight)).Union(outputs.Select(o => ((Node)o.t,(Node)o.p,o.weight ))), name)
        { }

        /// <summary>
        /// Initializes a new instance of the <see cref="PetriNet"/> class.
        /// </summary>
        /// <param name="arcs">The arcs.</param>
        /// <param name="name">The name.</param>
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
        /// Initializes a new instance of the <see cref="PetriNet"/> class.
        /// </summary>
        /// <param name="arcs">The arcs.</param>
        /// <param name="name">The name.</param>
        public PetriNet(IEnumerable<Arc> arcs, string name) : this(arcs.Select(a => (a.N1, a.N2, a.Weight)), name) { }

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

        public IEnumerable<(Node x, Node y)> Arcs => _weights.SelectMany(kvp1 => kvp1.Value.Select(kvp2 => (kvp1.Key, kvp2.Key)));
        //public IEnumerable<(Node y, Node x)> InverseArcs => _weights.SelectMany(kvp1 => kvp1.Value.Select(kvp2 => (kvp2.Key, kvp1.Key)));
        public IEnumerable<Node> Inputs(Node b) => Arcs.Where(arc => arc.y == b && Weight(arc.x,arc.y)>0).Select(arc => arc.x);
        public IEnumerable<Node> Outputs(Node b) => Arcs.Where(arc => arc.x == b && Weight(arc.x, arc.y) > 0).Select(arc => arc.y);
        public IEnumerable<Transition> Inputs(Place p) => Inputs(p as Node).OfType<Transition>();
        public IEnumerable<Transition> Outputs(Place p) => Outputs(p as Node).OfType<Transition>();
        public IEnumerable<Place> Inputs(Transition p) => Inputs(p as Node).OfType<Place>();
        public IEnumerable<Place> Outputs(Transition p) => Outputs(p as Node).OfType<Place>();

        public uint Weight(Node x, Node y) => _weights.ContainsKey(x) ? _weights[x].ContainsKey(y) ? _weights[x][y] : 0u : 0u;
        public uint Input(Place p, Transition t) => Weight(p, t);
        public uint Output(Place p, Transition t) => Weight(t, p);
        public IEnumerable<Transition> EnabledTransitions(Marking m) => _transitions.Where(t => Inputs(t).All(p => m[p] >= _weights[p][t] || m[p] == null));

        /// <summary>
        /// Fires a single enabled transition <paramref name="t"/> from marking <paramref name="m"/>,
        /// consuming <c>Weight(p, t)</c> tokens from each input place and producing <c>Weight(t, p)</c>
        /// tokens in each output place. Places marked with ω (<c>null</c>) are always sufficient and remain ω.
        /// </summary>
        /// <param name="m">The current marking.</param>
        /// <param name="t">The transition to fire.</param>
        /// <returns>The resulting marking after firing <paramref name="t"/>.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown if <paramref name="t"/> is not enabled at <paramref name="m"/> (some input place has a finite token count strictly less than the input arc weight).
        /// </exception>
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
        /// Fires a sequence of transitions in order starting from marking <paramref name="m"/> by aggregating <see cref="Fire(Marking, Transition)"/>.
        /// Places marked with ω (<c>null</c>) are always sufficient and remain ω.
        /// </summary>
        /// <param name="m">The initial marking.</param>
        /// <param name="transitions">The sequence of transitions to fire.</param>
        /// <returns>The resulting marking after firing all transitions in <paramref name="transitions"/>.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown if any transition in <paramref name="transitions"/> is not enabled at the intermediate marking when it is fired.
        /// </exception>
        public Marking Fire(Marking m, IEnumerable<Transition> transitions) => transitions.Aggregate(m, Fire);

        /// <summary>
        /// Determines whether the given set of places <c>S</c> is a siphon, i.e. <c>•S ⊆ S•</c>
        /// (every transition that puts tokens into <c>S</c> also takes tokens from <c>S</c>).
        /// </summary>
        /// <param name="places">The set of places <c>S</c>.</param>
        /// <returns><c>true</c> if <c>•S ⊆ S•</c>; otherwise, <c>false</c>.</returns>
        public bool IsSiphon(IEnumerable<Place> places)
        {
            var sInput = new HashSet<Transition>(places.SelectMany(Inputs));
            var sOutput = new HashSet<Transition>(places.SelectMany(Outputs));

            return sInput.IsSubsetOf(sOutput);
        }

        /// <summary>
        /// Determines whether the given set of places <c>S</c> is a trap, i.e. <c>S• ⊆ •S</c>
        /// (every transition that takes tokens from <c>S</c> also puts tokens into <c>S</c>).
        /// </summary>
        /// <param name="places">The set of places <c>S</c>.</param>
        /// <returns><c>true</c> if <c>S• ⊆ •S</c>; otherwise, <c>false</c>.</returns>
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
        /// Builds the Karp–Miller coverability tree starting from initial marking <paramref name="m0"/>
        /// using breadth-first exploration with ω-acceleration (<c>null</c> represents ω / unboundedness).
        /// Duplicate markings already expanded are left as leaves.
        /// </summary>
        /// <param name="m0">The initial marking.</param>
        /// <returns>The directed edges <c>(o, t, d)</c> of the coverability tree in BFS discovery order.</returns>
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
        /// Builds the Karp–Miller coverability graph starting from initial marking <paramref name="m0"/>
        /// by merging equal-labelled nodes of the coverability tree (deduplicating edges <c>(o, t, d)</c>
        /// while preserving first-occurrence order).
        /// </summary>
        /// <param name="m0">The initial marking.</param>
        /// <returns>The distinct directed edges <c>(o, t, d)</c> of the coverability graph.</returns>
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
        /// Computes the reachability tree starting from initial marking <paramref name="m0"/>.
        /// Returns <c>null</c> for unbounded nets (when any coverability tree edge contains ω,
        /// since the reachability tree would be infinite).
        /// </summary>
        /// <param name="m0">The initial marking.</param>
        /// <returns>
        /// The edges of the reachability tree if the net is bounded from <paramref name="m0"/>;
        /// otherwise, <c>null</c>.
        /// </returns>
        public IEnumerable<(Marking o, Transition t , Marking d)> ReachabilityTree(Marking m0)
        {
            var aux = CoverabilityTree(m0);

            return aux.Any(a => a.o.Values.Any(v => v.val == null) || a.d.Values.Any(v => v.val == null)) ? null : aux;
        }

        /// <summary>
        /// Computes the incidence matrix <c>C = Post − Pre</c>, where
        /// <c>C[i, j] = Weight(t_j, p_i) − Weight(p_i, t_j)</c> is the net token change in place <c>p_i</c>
        /// when transition <c>t_j</c> fires (so <c>M' = M + C · u</c>).
        /// </summary>
        /// <param name="placeIdx">Maps each place to its row index in the returned matrix.</param>
        /// <param name="transitionIdx">Maps each transition to its column index in the returned matrix.</param>
        /// <returns>The incidence matrix <c>C = Post − Pre</c> indexed by <c>[placeIdx[p], transitionIdx[t]]</c>.</returns>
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

        public void ShowPetriNet(string name, Marking m = null)
        {
            Draw.ShowDotCode(ToDotCode(m), name);
        }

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
