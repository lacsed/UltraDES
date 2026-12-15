#nullable enable

using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Fluent builder for constructing a <see cref="PetriNet"/> by declaring places, transitions, and weighted
    /// bipartite arcs while reusing <see cref="PetriNets.Place"/> and <see cref="PetriNets.Transition"/> instances
    /// by name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Places and transitions can be declared explicitly via <see cref="Place(string)"/> and
    /// <see cref="Transition(string)"/> or inferred automatically when one endpoint of
    /// <see cref="Arc(string, string, uint)"/> is already known (because a Petri net is bipartite, a place connects
    /// only to transitions and a transition connects only to places).
    /// </para>
    /// <para>
    /// Example:
    /// <code>
    /// var builder = new PetriNetBuilder("ProducerConsumer")
    ///     .Place("p1")
    ///     .Transition("t1")
    ///     .Arc("p1", "t1", 2)
    ///     .Arc("t1", "p2");
    /// PetriNet net = builder.Build();
    /// Place p2 = builder.Places["p2"];
    /// </code>
    /// </para>
    /// <para>
    /// Note that <see cref="PetriNet"/> is defined by its arcs; places or transitions declared on the builder with
    /// no incident arcs are still accessible through <see cref="Places"/> and <see cref="Transitions"/> on the
    /// builder, but will not appear in <see cref="PetriNet.Places"/> or <see cref="PetriNet.Transitions"/> of the
    /// built net.
    /// </para>
    /// </remarks>
    public sealed class PetriNetBuilder
    {
        private readonly Dictionary<string, Place> _places = new Dictionary<string, Place>(StringComparer.Ordinal);
        private readonly Dictionary<string, Transition> _transitions = new Dictionary<string, Transition>(StringComparer.Ordinal);
        private readonly HashSet<(Node Source, Node Target)> _arcPairs = new HashSet<(Node, Node)>();
        private readonly List<Arc> _arcs = new List<Arc>();

        /// <summary>
        /// Initializes a new <see cref="PetriNetBuilder"/> for a Petri net with the specified name.
        /// </summary>
        /// <param name="name">The name assigned to the resulting <see cref="PetriNet"/>. Must not be <c>null</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        public PetriNetBuilder(string name = "")
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        /// <summary>
        /// Gets the name that will be assigned to the built <see cref="PetriNet"/>.
        /// </summary>
        /// <value>The Petri net name supplied at construction.</value>
        public string Name { get; }

        /// <summary>
        /// Gets a read-only dictionary mapping place names to their canonical <see cref="PetriNets.Place"/>
        /// instances in this builder.
        /// </summary>
        /// <value>A read-only name-to-place lookup table.</value>
        public IReadOnlyDictionary<string, Place> Places => _places;

        /// <summary>
        /// Gets a read-only dictionary mapping transition names to their canonical
        /// <see cref="PetriNets.Transition"/> instances in this builder.
        /// </summary>
        /// <value>A read-only name-to-transition lookup table.</value>
        public IReadOnlyDictionary<string, Transition> Transitions => _transitions;

        /// <summary>
        /// Gets the registered <see cref="PetriNets.Place"/> with the specified name.
        /// </summary>
        /// <param name="name">The place alias to look up. Must not be <c>null</c>.</param>
        /// <returns>The registered <see cref="PetriNets.Place"/> instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        /// <exception cref="KeyNotFoundException">
        /// Thrown when no place named <paramref name="name"/> has been declared or inferred.
        /// </exception>
        public Place GetPlace(string name)
        {
            if (name is null) throw new ArgumentNullException(nameof(name));
            return _places[name];
        }

        /// <summary>
        /// Gets the registered <see cref="PetriNets.Transition"/> with the specified name.
        /// </summary>
        /// <param name="name">The transition alias to look up. Must not be <c>null</c>.</param>
        /// <returns>The registered <see cref="PetriNets.Transition"/> instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        /// <exception cref="KeyNotFoundException">
        /// Thrown when no transition named <paramref name="name"/> has been declared or inferred.
        /// </exception>
        public Transition GetTransition(string name)
        {
            if (name is null) throw new ArgumentNullException(nameof(name));
            return _transitions[name];
        }

        /// <summary>
        /// Declares a place with the given <paramref name="name"/>, reusing an existing <see cref="PetriNets.Place"/>
        /// instance if one with the same name is already registered.
        /// </summary>
        /// <param name="name">The non-empty place alias. Must not be <c>null</c> or empty.</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="name"/> is empty or is already registered as a transition.
        /// </exception>
        public PetriNetBuilder Place(string name) => Place(name, out _);

        /// <summary>
        /// Declares a place with the given <paramref name="name"/>, reusing an existing <see cref="PetriNets.Place"/>
        /// instance if already registered, and outputs the canonical instance.
        /// </summary>
        /// <param name="name">The non-empty place alias. Must not be <c>null</c> or empty.</param>
        /// <param name="place">
        /// When this method returns, contains the canonical <see cref="PetriNets.Place"/> instance for
        /// <paramref name="name"/>.
        /// </param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="name"/> is empty or is already registered as a transition.
        /// </exception>
        public PetriNetBuilder Place(string name, out Place place)
        {
            ValidateNodeName(name, nameof(name));
            if (_transitions.ContainsKey(name))
                throw new ArgumentException($"Node '{name}' is already declared as a Transition.", nameof(name));

            if (!_places.TryGetValue(name, out var existing))
            {
                existing = new Place(name);
                _places.Add(name, existing);
            }

            place = existing;
            return this;
        }

        /// <summary>
        /// Registers an existing <see cref="PetriNets.Place"/> instance by its alias, reusing an already-registered
        /// instance if one with the same alias exists.
        /// </summary>
        /// <param name="place">The place to register. Must not be <c>null</c> and must have a non-empty alias.</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="place"/> has a <c>null</c> or empty alias, or its alias is already registered
        /// as a transition.
        /// </exception>
        public PetriNetBuilder Place(Place place)
        {
            if (place is null) throw new ArgumentNullException(nameof(place));
            GetOrRegisterPlace(place, nameof(place));
            return this;
        }

        /// <summary>
        /// Declares a transition with the given <paramref name="name"/>, reusing an existing
        /// <see cref="PetriNets.Transition"/> instance if one with the same name is already registered.
        /// </summary>
        /// <param name="name">The non-empty transition alias. Must not be <c>null</c> or empty.</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="name"/> is empty or is already registered as a place.
        /// </exception>
        public PetriNetBuilder Transition(string name) => Transition(name, out _);

        /// <summary>
        /// Declares a transition with the given <paramref name="name"/>, reusing an existing
        /// <see cref="PetriNets.Transition"/> instance if already registered, and outputs the canonical instance.
        /// </summary>
        /// <param name="name">The non-empty transition alias. Must not be <c>null</c> or empty.</param>
        /// <param name="transition">
        /// When this method returns, contains the canonical <see cref="PetriNets.Transition"/> instance for
        /// <paramref name="name"/>.
        /// </param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="name"/> is empty or is already registered as a place.
        /// </exception>
        public PetriNetBuilder Transition(string name, out Transition transition)
        {
            ValidateNodeName(name, nameof(name));
            if (_places.ContainsKey(name))
                throw new ArgumentException($"Node '{name}' is already declared as a Place.", nameof(name));

            if (!_transitions.TryGetValue(name, out var existing))
            {
                existing = new Transition(name);
                _transitions.Add(name, existing);
            }

            transition = existing;
            return this;
        }

        /// <summary>
        /// Registers an existing <see cref="PetriNets.Transition"/> instance by its alias, reusing an
        /// already-registered instance if one with the same alias exists.
        /// </summary>
        /// <param name="transition">
        /// The transition to register. Must not be <c>null</c> and must have a non-empty alias.
        /// </param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transition"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="transition"/> has a <c>null</c> or empty alias, or its alias is already
        /// registered as a place.
        /// </exception>
        public PetriNetBuilder Transition(Transition transition)
        {
            if (transition is null) throw new ArgumentNullException(nameof(transition));
            GetOrRegisterTransition(transition, nameof(transition));
            return this;
        }

        /// <summary>
        /// Adds a weighted directed arc between two nodes identified by name.
        /// </summary>
        /// <param name="from">The alias of the source node. Must not be <c>null</c> or empty.</param>
        /// <param name="to">The alias of the destination node. Must not be <c>null</c> or empty.</param>
        /// <param name="weight">The positive multiplicity of the arc (defaults to <c>1</c>).</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="from"/> or <paramref name="to"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="weight"/> is <c>0</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when either name is empty, both endpoints have the same node kind (violating the bipartite
        /// structure of a Petri net), or a directed arc from <paramref name="from"/> to <paramref name="to"/> has
        /// already been added.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when neither <paramref name="from"/> nor <paramref name="to"/> has been declared yet, so their
        /// place/transition kinds cannot be inferred.
        /// </exception>
        /// <remarks>
        /// If one endpoint is already registered as a <see cref="PetriNets.Place"/> (respectively,
        /// <see cref="PetriNets.Transition"/>) and the other endpoint is not yet registered, the unknown endpoint is
        /// automatically inferred and registered as a <see cref="PetriNets.Transition"/> (respectively,
        /// <see cref="PetriNets.Place"/>).
        /// </remarks>
        public PetriNetBuilder Arc(string from, string to, uint weight = 1)
        {
            ValidateNodeName(from, nameof(from));
            ValidateNodeName(to, nameof(to));
            if (weight == 0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Arc weight must be at least 1.");

            var fromPlace = _places.TryGetValue(from, out var fp);
            var fromTrans = _transitions.TryGetValue(from, out var ft);
            var toPlace = _places.TryGetValue(to, out var tp);
            var toTrans = _transitions.TryGetValue(to, out var tt);

            Node source;
            Node target;

            if (fromPlace)
            {
                if (toPlace)
                    throw new ArgumentException($"Bipartite violation: cannot connect Place '{from}' to Place '{to}'.");
                if (!toTrans)
                {
                    tt = new Transition(to);
                    _transitions.Add(to, tt);
                }
                source = fp!;
                target = tt!;
            }
            else if (fromTrans)
            {
                if (toTrans)
                    throw new ArgumentException($"Bipartite violation: cannot connect Transition '{from}' to Transition '{to}'.");
                if (!toPlace)
                {
                    tp = new Place(to);
                    _places.Add(to, tp);
                }
                source = ft!;
                target = tp!;
            }
            else if (toPlace)
            {
                ft = new Transition(from);
                _transitions.Add(from, ft);
                source = ft;
                target = tp!;
            }
            else if (toTrans)
            {
                fp = new Place(from);
                _places.Add(from, fp);
                source = fp;
                target = tt!;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Cannot infer node kinds for arc '{from}' -> '{to}': declare at least one endpoint with Place(...) or Transition(...) first.");
            }

            AddArcCore(source, target, weight);
            return this;
        }

        /// <summary>
        /// Adds a weighted directed input arc from <paramref name="from"/> to <paramref name="to"/>.
        /// </summary>
        /// <param name="from">The source place. Must not be <c>null</c>.</param>
        /// <param name="to">The destination transition. Must not be <c>null</c>.</param>
        /// <param name="weight">The positive multiplicity of the arc (defaults to <c>1</c>).</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="from"/> or <paramref name="to"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="weight"/> is <c>0</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a node alias conflicts with an existing node of the opposite kind, or the directed arc already
        /// exists.
        /// </exception>
        public PetriNetBuilder Arc(Place from, Transition to, uint weight = 1)
        {
            if (from is null) throw new ArgumentNullException(nameof(from));
            if (to is null) throw new ArgumentNullException(nameof(to));
            if (weight == 0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Arc weight must be at least 1.");

            var p = GetOrRegisterPlace(from, nameof(from));
            var t = GetOrRegisterTransition(to, nameof(to));
            AddArcCore(p, t, weight);
            return this;
        }

        /// <summary>
        /// Adds a weighted directed output arc from <paramref name="from"/> to <paramref name="to"/>.
        /// </summary>
        /// <param name="from">The source transition. Must not be <c>null</c>.</param>
        /// <param name="to">The destination place. Must not be <c>null</c>.</param>
        /// <param name="weight">The positive multiplicity of the arc (defaults to <c>1</c>).</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="from"/> or <paramref name="to"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="weight"/> is <c>0</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a node alias conflicts with an existing node of the opposite kind, or the directed arc already
        /// exists.
        /// </exception>
        public PetriNetBuilder Arc(Transition from, Place to, uint weight = 1)
        {
            if (from is null) throw new ArgumentNullException(nameof(from));
            if (to is null) throw new ArgumentNullException(nameof(to));
            if (weight == 0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Arc weight must be at least 1.");

            var t = GetOrRegisterTransition(from, nameof(from));
            var p = GetOrRegisterPlace(to, nameof(to));
            AddArcCore(t, p, weight);
            return this;
        }

        /// <summary>
        /// Adds a weighted directed arc between two <see cref="Node"/> instances after validating the bipartite
        /// constraint.
        /// </summary>
        /// <param name="from">The source node (a <see cref="PetriNets.Place"/> or <see cref="PetriNets.Transition"/>).</param>
        /// <param name="to">The destination node (must be the complementary node kind).</param>
        /// <param name="weight">The positive multiplicity of the arc (defaults to <c>1</c>).</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="from"/> or <paramref name="to"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="weight"/> is <c>0</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="from"/> and <paramref name="to"/> are not a Place/Transition pair, an alias
        /// conflicts with an existing node of the opposite kind, or the directed arc already exists.
        /// </exception>
        public PetriNetBuilder Arc(Node from, Node to, uint weight = 1)
        {
            if (from is null) throw new ArgumentNullException(nameof(from));
            if (to is null) throw new ArgumentNullException(nameof(to));

            if (from is Place fp && to is Transition tt)
                return Arc(fp, tt, weight);
            if (from is Transition ft && to is Place tp)
                return Arc(ft, tp, weight);

            throw new ArgumentException(
                $"Bipartite violation: an arc must connect a Place and a Transition, but got {from.GetType().Name} ('{from}') -> {to.GetType().Name} ('{to}').");
        }

        /// <summary>
        /// Adds an existing <see cref="PetriNets.Arc"/> instance to this builder after validating the bipartite
        /// constraint and positive weight.
        /// </summary>
        /// <param name="arc">The arc to add. Must not be <c>null</c>.</param>
        /// <returns>This builder instance for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="arc"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="arc"/> has weight <c>0</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="arc"/> violates the bipartite constraint or duplicates an existing arc.
        /// </exception>
        public PetriNetBuilder Arc(Arc arc)
        {
            if (arc is null) throw new ArgumentNullException(nameof(arc));
            return Arc(arc.N1, arc.N2, arc.Weight);
        }

        /// <summary>
        /// Builds a finite <see cref="Marking"/> referencing the canonical <see cref="PetriNets.Place"/> instances
        /// registered in this builder.
        /// </summary>
        /// <param name="entries">
        /// Pairs of <c>(placeName, tokens)</c>. Every <c>placeName</c> must refer to a place registered in this
        /// builder; places omitted from <paramref name="entries"/> are implicitly <c>0</c> when queried.
        /// </param>
        /// <returns>A new <see cref="Marking"/> mapped to this builder's canonical place instances.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="entries"/> is <c>null</c> or any entry has a <c>null</c> place name.
        /// </exception>
        /// <exception cref="KeyNotFoundException">
        /// Thrown when an entry references a place name not registered in this builder.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="entries"/> contains duplicate place names.
        /// </exception>
        public Marking CreateMarking(params (string placeName, uint tokens)[] entries)
        {
            if (entries is null) throw new ArgumentNullException(nameof(entries));
            var dic = new Dictionary<Place, uint?>(entries.Length);
            foreach (var (placeName, tokens) in entries)
            {
                if (placeName is null)
                    throw new ArgumentNullException(nameof(entries), "Place name in marking entry must not be null.");
                var place = _places[placeName];
                if (!dic.TryAdd(place, tokens))
                    throw new ArgumentException($"Duplicate place '{placeName}' in marking.", nameof(entries));
            }
            return new Marking(dic);
        }

        /// <summary>
        /// Materializes a new <see cref="PetriNet"/> containing all arcs added to this builder.
        /// </summary>
        /// <returns>A newly constructed <see cref="PetriNet"/> with name <see cref="Name"/>.</returns>
        /// <remarks>
        /// Does not clear or mutate the builder; calling <see cref="Build"/> multiple times produces independent
        /// <see cref="PetriNet"/> instances sharing the same canonical node instances.
        /// </remarks>
        public PetriNet Build() => new PetriNet(_arcs, Name);

        private Place GetOrRegisterPlace(Place place, string paramName)
        {
            var name = place.Alias;
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Place alias must not be null or empty.", paramName);
            if (_transitions.ContainsKey(name))
                throw new ArgumentException($"Node '{name}' is already declared as a Transition.", paramName);

            if (!_places.TryGetValue(name, out var existing))
            {
                _places.Add(name, place);
                return place;
            }
            return existing;
        }

        private Transition GetOrRegisterTransition(Transition transition, string paramName)
        {
            var name = transition.Alias;
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Transition alias must not be null or empty.", paramName);
            if (_places.ContainsKey(name))
                throw new ArgumentException($"Node '{name}' is already declared as a Place.", paramName);

            if (!_transitions.TryGetValue(name, out var existing))
            {
                _transitions.Add(name, transition);
                return transition;
            }
            return existing;
        }

        private void AddArcCore(Node source, Node target, uint weight)
        {
            if (!_arcPairs.Add((source, target)))
                throw new ArgumentException($"Duplicate arc '{source}' -> '{target}' in Petri net '{Name}'.");
            _arcs.Add(new Arc(source, target, weight));
        }

        private static void ValidateNodeName(string name, string paramName)
        {
            if (name is null) throw new ArgumentNullException(paramName);
            if (name.Length == 0) throw new ArgumentException("Node name must not be empty.", paramName);
        }
    }

    public partial class PetriNet
    {
        /// <summary>
        /// Creates a new <see cref="PetriNet"/> from the specified name and sequence of <see cref="Arc"/> instances.
        /// </summary>
        /// <param name="name">The name of the Petri net. Must not be <c>null</c>.</param>
        /// <param name="arcs">
        /// The weighted directed arcs defining the net. Each arc must connect a <see cref="Place"/> and a
        /// <see cref="Transition"/> with no duplicate directed pairs. Must not be <c>null</c>.
        /// </param>
        /// <returns>A newly constructed <see cref="PetriNet"/>.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="name"/> or <paramref name="arcs"/> is <c>null</c>, or when an arc is
        /// <c>null</c> or has a <c>null</c> source node.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="arcs"/> contains duplicate directed endpoint pairs.
        /// </exception>
        /// <exception cref="Exception">
        /// Thrown when an arc does not connect a <see cref="Place"/> with a <see cref="Transition"/>.
        /// </exception>
        public static PetriNet Create(string name, params Arc[] arcs)
        {
            if (name is null) throw new ArgumentNullException(nameof(name));
            if (arcs is null) throw new ArgumentNullException(nameof(arcs));
            foreach (var arc in arcs)
            {
                if (arc is null)
                    throw new ArgumentNullException(nameof(arcs), "Arc element must not be null.");
            }
            return new PetriNet(arcs, name);
        }
    }
}
