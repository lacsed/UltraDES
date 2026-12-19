#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UltraDES.Systems;

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// Fault detection for a labelled Petri net with unobservable transitions using basis markings and
    /// justifications, following M. P. Cabasino, A. Giua and C. Seatzu, "Fault detection for discrete event
    /// systems using Petri nets with unobservable transitions", Automatica 46(9):1531-1539, 2010,
    /// doi:10.1016/j.automatica.2010.06.013, and its labelled-net extension with the basis reachability graph
    /// in M. P. Cabasino, A. Giua, M. Pocci and C. Seatzu, "Discrete event diagnosis using labeled Petri nets.
    /// An application to manufacturing systems", Control Engineering Practice 19(9):989-1001, 2011.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The net transitions are partitioned into observable transitions (those carrying a non-silent
    /// <see cref="AbstractEvent"/> label in the <see cref="LabeledPetriNet"/>) and unobservable transitions
    /// (those labelled <see cref="Epsilon.EpsilonEvent"/>). Fault transitions are unobservable transitions
    /// grouped into named fault classes supplied at construction. The observable labelling may be
    /// non-injective: several observable transitions may share the same event label, and an observed event
    /// then branches over all transitions carrying it.
    /// </para>
    /// <para>
    /// The standing assumption (checked at construction) is that the subnet induced by the unobservable
    /// transitions is acyclic. Under this assumption the state equation of the unobservable subnet
    /// completely characterizes its reachability (Theorem 2.1 of the 2010 paper), which makes the set of
    /// markings consistent with an observation finitely describable from the basis markings
    /// (Corollary 3.9) and the diagnosis states computable (Corollary 4.3 and Proposition 4.5).
    /// </para>
    /// <para>
    /// This implementation computes minimal explanations and justifications by exact enumeration of
    /// unobservable firing count vectors in topological order, with dominance and feasibility pruning.
    /// Enumeration is finite because the unobservable subnet is acyclic, but its worst-case cost is
    /// exponential in the number of unobservable transitions; it is intended for small to medium nets.
    /// For bounded nets the most burdensome part can be moved off-line by building a
    /// <see cref="BasisReachabilityGraph"/> with <see cref="BuildBasisReachabilityGraph"/>.
    /// </para>
    /// </remarks>
    public sealed class BasisMarkingDiagnoser
    {
        private readonly DiagnosisNetIndex _index;
        private readonly (string Name, int[] Transitions)[] _faultClasses;
        private readonly uint[] _initial;

        /// <summary>
        /// Initializes a new diagnoser for the labelled net <paramref name="net"/> and the given fault classes.
        /// </summary>
        /// <param name="net">
        /// The labelled Petri net. Its silent (<see cref="Epsilon.EpsilonEvent"/>) transitions are the
        /// unobservable transitions. Must not be <c>null</c>.
        /// </param>
        /// <param name="faultClasses">
        /// A mapping from fault class names to the fault transitions of each class. Every fault transition
        /// must belong to <paramref name="net"/> and be unobservable. Classes may overlap and may be empty
        /// (an empty class is always diagnosed as <see cref="DiagnosisState.NoFault"/>). Must not be
        /// <c>null</c>, and must not contain <c>null</c> or empty names, <c>null</c> collections or
        /// <c>null</c> transitions.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="net"/> or <paramref name="faultClasses"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a class name is <c>null</c> or empty, a class collection or transition is <c>null</c>,
        /// a fault transition does not belong to the net or is observable, or the subnet induced by the
        /// unobservable transitions contains a directed cycle.
        /// </exception>
        public BasisMarkingDiagnoser(
            LabeledPetriNet net,
            IReadOnlyDictionary<string, IReadOnlyCollection<Transition>> faultClasses)
        {
            Net = net ?? throw new ArgumentNullException(nameof(net));
            if (faultClasses is null) throw new ArgumentNullException(nameof(faultClasses));

            foreach (var kvp in faultClasses)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                    throw new ArgumentException("Fault class names must not be null or empty.", nameof(faultClasses));
                if (kvp.Value is null)
                    throw new ArgumentException($"Fault class '{kvp.Key}' has a null transition collection.", nameof(faultClasses));
            }

            _index = new DiagnosisNetIndex(net);
            _initial = _index.ToFiniteVector(net.InitialMarking);

            var classes = new List<(string Name, int[] Transitions)>();
            var publicClasses = new Dictionary<string, IReadOnlyCollection<Transition>>(StringComparer.Ordinal);
            foreach (var kvp in faultClasses.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var indices = new List<int>();
                var transitions = new List<Transition>();
                foreach (var t in kvp.Value)
                {
                    if (t is null)
                        throw new ArgumentException($"Fault class '{kvp.Key}' contains a null transition.", nameof(faultClasses));
                    if (!_index.Index.TransitionToIndex.TryGetValue(t, out var idx))
                        throw new ArgumentException($"Fault transition '{t}' of class '{kvp.Key}' does not belong to the net.", nameof(faultClasses));
                    if (_index.UnobservablePosition[idx] < 0)
                        throw new ArgumentException($"Fault transition '{t}' of class '{kvp.Key}' is observable; fault transitions must be unobservable (silent).", nameof(faultClasses));
                    if (!indices.Contains(idx))
                    {
                        indices.Add(idx);
                        transitions.Add(_index.Index.Transitions[idx]);
                    }
                }

                classes.Add((kvp.Key, indices.ToArray()));
                publicClasses[kvp.Key] = new ReadOnlyCollection<Transition>(transitions);
            }

            _faultClasses = classes.ToArray();
            FaultClasses = new ReadOnlyDictionary<string, IReadOnlyCollection<Transition>>(publicClasses);
            ObservableTransitions = new ReadOnlyCollection<Transition>(_index.Observable.Select(t => _index.Index.Transitions[t]).ToList());
            UnobservableTransitions = new ReadOnlyCollection<Transition>(_index.Unobservable.Select(t => _index.Index.Transitions[t]).ToList());
        }

        /// <summary>Gets the labelled Petri net this diagnoser operates on.</summary>
        public LabeledPetriNet Net { get; }

        /// <summary>
        /// Gets the fault classes as a read-only mapping from class name to its fault transitions, in
        /// ordinal class-name order.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyCollection<Transition>> FaultClasses { get; }

        /// <summary>Gets the observable transitions (non-silent labels), in deterministic name order.</summary>
        public IReadOnlyCollection<Transition> ObservableTransitions { get; }

        /// <summary>Gets the unobservable (silent) transitions, in topological order of the acyclic subnet.</summary>
        public IReadOnlyCollection<Transition> UnobservableTransitions { get; }

        /// <summary>
        /// Computes the set <c>Y_min(M, t)</c> of minimal e-vectors of the observable transition
        /// <paramref name="t"/> at marking <paramref name="m"/> (Definition 3.2 of Cabasino et al. 2010):
        /// the firing vectors of the minimal unobservable sequences whose firing at <paramref name="m"/>
        /// enables <paramref name="t"/>.
        /// </summary>
        /// <param name="m">The marking at which the explanations are sought. Must be finite (no <c>ω</c>).</param>
        /// <param name="t">An observable transition of the net.</param>
        /// <returns>
        /// A read-only collection of sparse firing vectors over the unobservable transitions (only strictly
        /// positive counts appear; absent transitions have count zero). The vectors are pairwise incomparable
        /// (componentwise minimal). Empty if <paramref name="t"/> cannot be enabled at <paramref name="m"/>
        /// by any unobservable sequence.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m"/> or <paramref name="t"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m"/> contains <c>ω</c>, or <paramref name="t"/> does not belong to the
        /// net or is unobservable.
        /// </exception>
        /// <remarks>
        /// Computed by exact enumeration of unobservable firing count vectors in topological order, bounded
        /// per transition and pruned by dominance and by a token-feasibility test. Worst-case exponential in
        /// the number of unobservable transitions. If the unobservable subnet is also backward conflict-free,
        /// the result has at most one element (Theorem 3.3 of the paper).
        /// </remarks>
        public IReadOnlyCollection<IReadOnlyDictionary<Transition, int>> MinimalExplanations(Marking m, Transition t)
        {
            if (m is null) throw new ArgumentNullException(nameof(m));
            if (t is null) throw new ArgumentNullException(nameof(t));
            if (m.HasOmega)
                throw new ArgumentException("Minimal explanations require a finite marking (no ω).", nameof(m));
            if (!_index.Index.TransitionToIndex.TryGetValue(t, out var idx))
                throw new ArgumentException($"Transition '{t}' does not belong to the net.", nameof(t));
            if (_index.UnobservablePosition[idx] >= 0)
                throw new ArgumentException($"Transition '{t}' is unobservable; minimal explanations are defined for observable transitions.", nameof(t));

            var vectors = MinimalEVectors(_index.ToFiniteVector(m), idx);
            return new ReadOnlyCollection<IReadOnlyDictionary<Transition, int>>(vectors.Select(ToSparseVector).ToList());
        }

        /// <summary>
        /// Computes the set <c>M(w)</c> of pairs (basis marking, j-vector) consistent with the observed word
        /// <paramref name="observedWord"/> (Definition 3.6 of Cabasino et al. 2010), using the recursive
        /// characterization of Corollary 3.10 extended to non-injective labellings.
        /// </summary>
        /// <param name="observedWord">
        /// The observed word as a sequence of observable event labels. Must not be <c>null</c> or contain
        /// <c>null</c> or <see cref="Epsilon.EpsilonEvent"/> elements. The empty sequence yields the single
        /// pair (initial marking, zero j-vector).
        /// </param>
        /// <returns>
        /// A read-only collection of <see cref="BasisMarking"/> pairs whose j-vectors are exactly the minimal
        /// justification vectors of the word. Empty if the word is not generatable by the net (no firing
        /// sequence produces it).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="observedWord"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="observedWord"/> contains a <c>null</c> or silent event.
        /// </exception>
        public IReadOnlyCollection<BasisMarking> ConsistentBasisMarkings(IEnumerable<AbstractEvent> observedWord)
        {
            var states = MinimalJustifications(StatesForWord(observedWord));
            var result = states.Select(s => ToBasisMarking(s.Marking, s.JVector)).ToList();
            result.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Marking.ToString(), b.Marking.ToString());
                if (c != 0) return c;
                return CompareVectors(ToVector(a.Justification), ToVector(b.Justification));
            });
            return new ReadOnlyCollection<BasisMarking>(result);
        }

        /// <summary>
        /// Computes the diagnosis state <c>Δ(w, T_f^i)</c> of every fault class for the observed word
        /// <paramref name="observedWord"/> (Definition 4.1, Corollary 4.3 and Proposition 4.5 of
        /// Cabasino et al. 2010).
        /// </summary>
        /// <param name="observedWord">
        /// The observed word as a sequence of observable event labels. Must not be <c>null</c> or contain
        /// <c>null</c> or <see cref="Epsilon.EpsilonEvent"/> elements.
        /// </param>
        /// <returns>
        /// A read-only dictionary mapping each fault class name to its <see cref="DiagnosisState"/>, in
        /// ordinal class-name order.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="observedWord"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="observedWord"/> contains a <c>null</c> or silent event.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the observed word is not generatable by the net (no firing sequence produces it).
        /// </exception>
        public IReadOnlyDictionary<string, DiagnosisState> Diagnose(IEnumerable<AbstractEvent> observedWord) =>
            DiagnoseStates(StatesForWord(observedWord));

        /// <summary>
        /// Creates a mutable online observer that starts at the initial marking with an empty observation and
        /// is advanced one observable event at a time with <see cref="BasisMarkingObserver.Observe"/>.
        /// </summary>
        /// <returns>A new <see cref="BasisMarkingObserver"/> independent of any other observer.</returns>
        public BasisMarkingObserver CreateObserver() => new BasisMarkingObserver(this);

        /// <summary>
        /// Builds the basis reachability graph (BRG) of the net system (Definition 5.1 and Algorithm 5.2 of
        /// Cabasino et al. 2010; labelled-net version in Cabasino et al. 2011), moving the computation of
        /// minimal explanations and fault-class feasibility off-line.
        /// </summary>
        /// <param name="maxMarkings">
        /// Maximum number of distinct basis markings allowed before throwing
        /// <see cref="StateSpaceLimitExceededException"/>. Must be at least <c>1</c>. Defaults to
        /// <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// A <see cref="BasisReachabilityGraph"/> whose nodes are the reachable basis markings (each tagged
        /// with the fault classes that may fire from it through unobservable transitions) and whose arcs are
        /// labelled with an observable event, the firing observable transition and a minimal e-vector.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.</exception>
        /// <exception cref="StateSpaceLimitExceededException">
        /// Thrown when the number of distinct basis markings exceeds <paramref name="maxMarkings"/>. The BRG
        /// is finite for bounded net systems; for unbounded systems it may be infinite and this limit guards
        /// the exploration.
        /// </exception>
        public BasisReachabilityGraph BuildBasisReachabilityGraph(int maxMarkings = 1_000_000)
        {
            if (maxMarkings < 1)
                throw new ArgumentOutOfRangeException(nameof(maxMarkings), "Maximum markings limit must be at least 1.");

            var comparer = Behaviour.BehaviourNetIndex.FiniteVectorEqualityComparer.Instance;
            var feasibility = new Dictionary<uint[], IReadOnlyDictionary<string, bool>>(comparer);
            var nodeOrder = new List<uint[]>();
            var edges = new List<BasisReachabilityEdge>();
            var queue = new Queue<uint[]>();

            var m0 = (uint[])_initial.Clone();
            feasibility[m0] = FaultFeasibility(m0);
            nodeOrder.Add(m0);
            queue.Enqueue(m0);

            while (queue.Count > 0)
            {
                var m = queue.Dequeue();
                foreach (var t in _index.Observable)
                {
                    foreach (var e in MinimalEVectors(m, t))
                    {
                        var m2 = _index.Index.FireFinite(_index.FireUnobservableVector(m, e), t);
                        edges.Add(new BasisReachabilityEdge(
                            _index.ToMarking(m),
                            Net.Label(_index.Index.Transitions[t]),
                            _index.Index.Transitions[t],
                            ToSparseVector(e),
                            _index.ToMarking(m2)));

                        if (!feasibility.ContainsKey(m2))
                        {
                            if (feasibility.Count >= maxMarkings)
                                throw new StateSpaceLimitExceededException(maxMarkings);
                            feasibility[m2] = FaultFeasibility(m2);
                            nodeOrder.Add(m2);
                            queue.Enqueue(m2);
                        }
                    }
                }
            }

            var markings = new ReadOnlyCollection<Marking>(nodeOrder.Select(m => _index.ToMarking(m)).ToList());
            var tags = new ReadOnlyDictionary<Marking, IReadOnlyDictionary<string, bool>>(
                feasibility.ToDictionary(kvp => _index.ToMarking(kvp.Key), kvp => kvp.Value));
            return new BasisReachabilityGraph(this, _index.ToMarking(m0), markings, tags,
                new ReadOnlyCollection<BasisReachabilityEdge>(edges));
        }

        // ---- internal core shared with the observer and the basis reachability graph ----

        internal DiagnosisNetIndex Index => _index;

        internal (string Name, int[] Transitions)[] FaultClassList => _faultClasses;

        internal List<(uint[] Marking, int[] JVector)> InitialStates() =>
            new List<(uint[], int[])> { ((uint[])_initial.Clone(), new int[_index.UnobservableCount]) };

        internal List<(uint[] Marking, int[] JVector)> StatesForWord(IEnumerable<AbstractEvent> word)
        {
            var events = ValidateWord(word);
            var states = InitialStates();
            foreach (var ev in events)
                states = Step(states, ev);
            return states;
        }

        internal List<(uint[] Marking, int[] JVector)> Step(List<(uint[] Marking, int[] JVector)> states, AbstractEvent ev)
        {
            var candidates = new List<(uint[] Marking, int[] JVector)>();
            if (_index.ObservableByEvent.TryGetValue(ev, out var transitions))
            {
                foreach (var (m, y) in states)
                {
                    foreach (var t in transitions)
                    {
                        foreach (var e in MinimalEVectors(m, t))
                        {
                            var m2 = _index.Index.FireFinite(_index.FireUnobservableVector(m, e), t);
                            var y2 = (int[])y.Clone();
                            for (int i = 0; i < y2.Length; i++) y2[i] += e[i];
                            candidates.Add((m2, y2));
                        }
                    }
                }
            }

            return FilterMinimal(candidates);
        }

        internal List<(uint[] Marking, int[] JVector)> FilterMinimal(List<(uint[] Marking, int[] JVector)> candidates)
        {
            var result = new List<(uint[] Marking, int[] JVector)>();
            foreach (var c in candidates)
            {
                bool dominated = false;
                foreach (var d in candidates)
                {
                    // Shared labels can lead to different markings with different continuations.
                    if (VectorEqual(c.Marking, d.Marking) && StrictlyDominates(c.JVector, d.JVector))
                    {
                        dominated = true;
                        break;
                    }
                }
                if (dominated) continue;

                bool duplicate = false;
                foreach (var r in result)
                {
                    if (VectorEqual(r.Marking, c.Marking) && VectorEqual(r.JVector, c.JVector)) { duplicate = true; break; }
                }
                if (!duplicate) result.Add(c);
            }
            return result;
        }

        // The whole-word definition compares all justifications. Apply it only when
        // reporting results, never to the frontier used for subsequent observations.
        private static List<(uint[] Marking, int[] JVector)> MinimalJustifications(
            List<(uint[] Marking, int[] JVector)> states) =>
            states.Where(s => !states.Any(other => StrictlyDominates(s.JVector, other.JVector))).ToList();

        internal IReadOnlyDictionary<string, DiagnosisState> DiagnoseStates(List<(uint[] Marking, int[] JVector)> states)
        {
            if (states.Count == 0)
                throw new InvalidOperationException(
                    "The observed word is not generatable by the labelled Petri net: no firing sequence produces it.");

            var minimal = MinimalJustifications(states);
            var result = new Dictionary<string, DiagnosisState>(StringComparer.Ordinal);
            foreach (var (name, transitions) in _faultClasses)
            {
                if (transitions.Length == 0)
                {
                    result[name] = DiagnosisState.NoFault;
                    continue;
                }

                bool any = false, all = true;
                foreach (var (_, y) in minimal)
                {
                    bool has = false;
                    foreach (var tf in transitions)
                    {
                        if (y[_index.UnobservablePosition[tf]] > 0) { has = true; break; }
                    }
                    any |= has;
                    all &= has;
                }

                if (all)
                {
                    result[name] = DiagnosisState.FaultCertain;
                }
                else if (any)
                {
                    result[name] = DiagnosisState.FaultUncertain;
                }
                else
                {
                    bool feasible = false;
                    foreach (var (m, y) in states)
                    {
                        foreach (var tf in transitions)
                        {
                            if (y[_index.UnobservablePosition[tf]] > 0 || HasExplanation(m, tf)) { feasible = true; break; }
                        }
                        if (feasible) break;
                    }
                    result[name] = feasible ? DiagnosisState.FaultPossible : DiagnosisState.NoFault;
                }
            }

            return new ReadOnlyDictionary<string, DiagnosisState>(result);
        }

        internal IReadOnlyDictionary<string, bool> FaultFeasibility(uint[] m)
        {
            var result = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var (name, transitions) in _faultClasses)
            {
                bool feasible = false;
                foreach (var tf in transitions)
                {
                    if (HasExplanation(m, tf)) { feasible = true; break; }
                }
                result[name] = feasible;
            }
            return new ReadOnlyDictionary<string, bool>(result);
        }

        internal BasisMarking ToBasisMarking(uint[] m, int[] y) =>
            new BasisMarking(_index.ToMarking(m), ToSparseVector(y));

        internal IReadOnlyDictionary<Transition, int> ToSparseVector(int[] vector)
        {
            var dic = new Dictionary<Transition, int>();
            for (int i = 0; i < vector.Length; i++)
                if (vector[i] > 0)
                    dic[_index.Index.Transitions[_index.Unobservable[i]]] = vector[i];
            return new ReadOnlyDictionary<Transition, int>(dic);
        }

        internal int[] ToVector(IReadOnlyDictionary<Transition, int> sparse)
        {
            var vector = new int[_index.UnobservableCount];
            foreach (var kvp in sparse)
                vector[_index.UnobservablePosition[_index.Index.TransitionToIndex[kvp.Key]]] = kvp.Value;
            return vector;
        }

        internal uint[] ToVector(Marking m) => _index.ToFiniteVector(m);

        internal static List<AbstractEvent> ValidateWord(IEnumerable<AbstractEvent> word)
        {
            if (word is null) throw new ArgumentNullException(nameof(word));
            var events = new List<AbstractEvent>();
            foreach (var ev in word)
            {
                if (ev is null)
                    throw new ArgumentException("The observed word cannot contain a null event.", nameof(word));
                if (ev.Equals(Epsilon.EpsilonEvent))
                    throw new ArgumentException("The observed word cannot contain the silent event ε; only observable events are observed.", nameof(word));
                events.Add(ev);
            }
            return events;
        }

        /// <summary>
        /// Enumerates the minimal e-vectors of <paramref name="target"/> at <paramref name="m"/> as dense
        /// vectors indexed by position in <see cref="DiagnosisNetIndex.Unobservable"/>.
        /// </summary>
        internal List<int[]> MinimalEVectors(uint[] m, int target)
        {
            int nu = _index.UnobservableCount;
            var bounds = _index.ExplanationBounds(m, target);
            var suffix = _index.SuffixProduction(bounds);
            var antichain = new List<int[]>();
            var vector = new int[nu];

            void Dfs(int i, uint[] cur)
            {
                foreach (var a in antichain)
                    if (Dominates(vector, a)) return;

                if (_index.Index.IsEnabledFinite(cur, target))
                {
                    Record(vector);
                    return;
                }

                if (i == nu) return;

                foreach (var (p, w) in _index.Index.Pre[target])
                    if (cur[p] + suffix[i][p] < w) return;

                int t = _index.Unobservable[i];
                if (t == target)
                {
                    // The target is never fired in its own explanation (it is observable, or for fault
                    // feasibility we want the prefix before the first fault firing).
                    Dfs(i + 1, cur);
                    return;
                }

                long maxK = Math.Min(bounds[i], int.MaxValue);
                var next = cur;
                for (long k = 0; k <= maxK; k++)
                {
                    if (k > 0)
                    {
                        if (!_index.Index.IsEnabledFinite(next, t)) break;
                        next = _index.Index.FireFinite(next, t);
                        vector[i] = (int)k;
                    }
                    Dfs(i + 1, next);
                }
                vector[i] = 0;
            }

            void Record(int[] v)
            {
                // v is non-minimal if some recorded explanation is componentwise <= v (smaller).
                foreach (var a in antichain)
                    if (Dominates(v, a)) return;
                // Drop recorded explanations that v strictly improves upon (they are larger, hence non-minimal).
                antichain.RemoveAll(a => Dominates(a, v));
                antichain.Add((int[])v.Clone());
            }

            Dfs(0, m);
            return antichain;
        }

        /// <summary>
        /// Decides whether some unobservable sequence fired at <paramref name="m"/> enables
        /// <paramref name="target"/> (equivalently, whether the constraint set <c>T_i(M)</c> of
        /// Proposition 4.5 is feasible when the target ranges over a fault class). Early-exit enumeration.
        /// </summary>
        internal bool HasExplanation(uint[] m, int target)
        {
            int nu = _index.UnobservableCount;
            var bounds = _index.ExplanationBounds(m, target);
            var suffix = _index.SuffixProduction(bounds);
            bool found = false;

            void Dfs(int i, uint[] cur)
            {
                if (found) return;
                if (_index.Index.IsEnabledFinite(cur, target)) { found = true; return; }
                if (i == nu) return;

                foreach (var (p, w) in _index.Index.Pre[target])
                    if (cur[p] + suffix[i][p] < w) return;

                int t = _index.Unobservable[i];
                if (t == target)
                {
                    Dfs(i + 1, cur);
                    return;
                }

                long maxK = Math.Min(bounds[i], int.MaxValue);
                var next = cur;
                for (long k = 0; k <= maxK && !found; k++)
                {
                    if (k > 0)
                    {
                        if (!_index.Index.IsEnabledFinite(next, t)) break;
                        next = _index.Index.FireFinite(next, t);
                    }
                    Dfs(i + 1, next);
                }
            }

            Dfs(0, m);
            return found;
        }

        internal static bool Dominates(int[] a, int[] b)
        {
            for (int i = 0; i < a.Length; i++)
                if (a[i] < b[i]) return false;
            return true;
        }

        internal static bool StrictlyDominates(int[] a, int[] b)
        {
            bool strict = false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] < b[i]) return false;
                if (a[i] > b[i]) strict = true;
            }
            return strict;
        }

        internal static bool VectorEqual(uint[] a, uint[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        internal static bool VectorEqual(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        internal static int CompareVectors(int[] a, int[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            }
            return 0;
        }
    }
}
