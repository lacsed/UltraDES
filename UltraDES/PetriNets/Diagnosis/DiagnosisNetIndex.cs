#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// Internal indexed representation of a labelled Petri net for basis-marking diagnosis: deterministic
    /// place/transition ordering (reusing <see cref="BehaviourNetIndex"/>), the partition into observable and
    /// unobservable transitions, a topological order of the acyclic unobservable subnet, and the per-transition
    /// firing bounds used to enumerate minimal explanations.
    /// </summary>
    /// <remarks>
    /// The acyclicity of the <c>T_u</c>-induced subnet is the standing assumption of M. P. Cabasino, A. Giua
    /// and C. Seatzu, "Fault detection for discrete event systems using Petri nets with unobservable
    /// transitions", Automatica 46(9):1531-1539, 2010, doi:10.1016/j.automatica.2010.06.013. It makes the
    /// state equation of the unobservable subnet a complete characterization of its reachability
    /// (Theorem 2.1 of the paper, due to D. Corona, A. Giua and C. Seatzu, "Marking estimation of Petri nets
    /// with silent transitions", IEEE Transactions on Automatic Control 52(9):1695-1699, 2007).
    /// </remarks>
    internal sealed class DiagnosisNetIndex
    {
        /// <summary>The underlying indexed net (deterministic ordinal name ordering, sparse Pre/Post).</summary>
        public BehaviourNetIndex Index { get; }

        /// <summary>Transition indices of the unobservable transitions, in topological order of the subnet.</summary>
        public int[] Unobservable { get; }

        /// <summary>
        /// Maps a transition index to its position in <see cref="Unobservable"/>, or <c>-1</c> for observable
        /// transitions.
        /// </summary>
        public int[] UnobservablePosition { get; }

        /// <summary>Transition indices of the observable transitions, in deterministic name order.</summary>
        public int[] Observable { get; }

        /// <summary>Observable transition indices grouped by event label, each group in name order.</summary>
        public Dictionary<AbstractEvent, int[]> ObservableByEvent { get; }

        // Places marked in the initial marking but incident to no arc are not tracked by the net's place set;
        // their token count is invariant (no transition touches them), so they are carried as a constant overlay.
        private readonly (Place Place, uint Tokens)[] _isolatedMarkedPlaces;

        public DiagnosisNetIndex(LabeledPetriNet net)
        {
            Index = new BehaviourNetIndex(net.Net);

            var isolated = new List<(Place, uint)>();
            foreach (var (p, val) in net.InitialMarking.Values)
                if (val.HasValue && val.Value > 0 && !Index.PlaceToIndex.ContainsKey(p))
                    isolated.Add((p, val.Value));
            _isolatedMarkedPlaces = isolated.ToArray();

            var unobservable = new List<int>();
            var observable = new List<int>();
            UnobservablePosition = new int[Index.Transitions.Length];
            for (int t = 0; t < Index.Transitions.Length; t++)
            {
                if (net.Label(Index.Transitions[t]).Equals(Epsilon.EpsilonEvent))
                {
                    UnobservablePosition[t] = unobservable.Count;
                    unobservable.Add(t);
                }
                else
                {
                    UnobservablePosition[t] = -1;
                    observable.Add(t);
                }
            }

            Observable = observable.ToArray();
            ObservableByEvent = new Dictionary<AbstractEvent, int[]>();
            foreach (var group in observable.GroupBy(t => net.Label(Index.Transitions[t])))
                ObservableByEvent[group.Key] = group.ToArray();

            // producers[p] = positions (in the unobservable list) of transitions depositing tokens into p.
            var producers = new List<int>[Index.Places.Length];
            for (int p = 0; p < producers.Length; p++) producers[p] = new List<int>();
            for (int i = 0; i < unobservable.Count; i++)
                foreach (var (p, _) in Index.Post[unobservable[i]])
                    producers[p].Add(i);

            // Deterministic topological sort: repeatedly pick the name-first unobservable transition whose
            // input places have no remaining unobservable producer. Failure proves a directed cycle.
            // `sorted` holds positions into the unobservable list, ordered by the transition name at each position.
            var sorted = Enumerable.Range(0, unobservable.Count)
                .OrderBy(pos => Index.Transitions[unobservable[pos]].ToString(), StringComparer.Ordinal)
                .ToArray();
            var remaining = new HashSet<int>(Enumerable.Range(0, sorted.Length));
            var order = new List<int>(sorted.Length);
            while (remaining.Count > 0)
            {
                int pick = -1;
                foreach (var pos in sorted)
                {
                    if (!remaining.Contains(pos)) continue;
                    bool ready = true;
                    foreach (var (p, _) in Index.Pre[unobservable[pos]])
                    {
                        foreach (var prod in producers[p])
                        {
                            if (remaining.Contains(prod)) { ready = false; break; }
                        }
                        if (!ready) break;
                    }
                    if (ready) { pick = pos; break; }
                }

                if (pick < 0)
                    throw new ArgumentException(
                        "The subnet induced by the unobservable (silent) transitions contains a directed cycle; " +
                        "basis-marking diagnosis requires an acyclic unobservable subnet " +
                        "(Cabasino, Giua, Seatzu, Automatica 2010).");

                remaining.Remove(pick);
                order.Add(unobservable[pick]);
            }

            Unobservable = order.ToArray();
            for (int i = 0; i < Unobservable.Length; i++)
                UnobservablePosition[Unobservable[i]] = i;
        }

        /// <summary>Number of unobservable transitions.</summary>
        public int UnobservableCount => Unobservable.Length;

        /// <summary>Number of places.</summary>
        public int PlaceCount => Index.Places.Length;

        /// <summary>
        /// Computes an upper bound on the firing count of every unobservable transition in any minimal
        /// explanation of the target transition <paramref name="target"/> from marking <paramref name="m"/>.
        /// </summary>
        /// <param name="m">The finite marking vector the explanation starts from.</param>
        /// <param name="target">Index of the transition to be enabled.</param>
        /// <returns>
        /// A vector indexed by position in <see cref="Unobservable"/>. The bound combines a backward
        /// "demand" propagation (tokens usefully consumed downstream, including by the target) with a
        /// forward "supply" propagation (tokens ever available in the input places). Sink unobservable
        /// transitions get bound zero: firing them never helps enable the target.
        /// </returns>
        /// <exception cref="OverflowException">
        /// Thrown when the bound computation exceeds <see cref="long"/> arithmetic, i.e. the net is too
        /// large for exact enumeration.
        /// </exception>
        public long[] ExplanationBounds(uint[] m, int target)
        {
            int nu = Unobservable.Length;
            var need = new long[PlaceCount];
            foreach (var (p, w) in Index.Pre[target]) need[p] = w;

            var demand = new long[nu];
            for (int i = nu - 1; i >= 0; i--)
            {
                int t = Unobservable[i];
                long max = 0;
                foreach (var (p, w) in Index.Post[t])
                    max = Math.Max(max, (need[p] + w - 1) / w);
                demand[i] = max;
                foreach (var (p, w) in Index.Pre[t])
                    checked { need[p] += w * demand[i]; }
            }

            var supply = new long[PlaceCount];
            for (int p = 0; p < PlaceCount; p++) supply[p] = m[p];

            var bounds = new long[nu];
            for (int i = 0; i < nu; i++)
            {
                int t = Unobservable[i];
                long s;
                if (Index.Pre[t].Length == 0)
                {
                    s = demand[i];
                }
                else
                {
                    s = long.MaxValue;
                    foreach (var (p, w) in Index.Pre[t])
                        s = Math.Min(s, supply[p] / w);
                }

                bounds[i] = Math.Min(demand[i], s);
                foreach (var (p, w) in Index.Post[t])
                    checked { supply[p] += w * bounds[i]; }
            }

            return bounds;
        }

        /// <summary>
        /// Computes suffix production capacities: entry <c>[i][p]</c> is the maximum number of tokens that
        /// unobservable transitions at positions <c>i .. nu-1</c> can still deposit into place <c>p</c>
        /// under the given firing bounds. Row <c>nu</c> is all zeros.
        /// </summary>
        public long[][] SuffixProduction(long[] bounds)
        {
            int nu = Unobservable.Length;
            var suffix = new long[nu + 1][];
            suffix[nu] = new long[PlaceCount];
            for (int i = nu - 1; i >= 0; i--)
            {
                var row = (long[])suffix[i + 1].Clone();
                foreach (var (p, w) in Index.Post[Unobservable[i]])
                    checked { row[p] += w * bounds[i]; }
                suffix[i] = row;
            }
            return suffix;
        }

        /// <summary>
        /// Fires the unobservable firing vector <paramref name="vector"/> (indexed by position in
        /// <see cref="Unobservable"/>) from <paramref name="m"/>, in topological order. For an acyclic
        /// subnet this is firable whenever <c>m + C_u · vector ≥ 0</c> (Theorem 2.1, Cabasino et al. 2010).
        /// </summary>
        public uint[] FireUnobservableVector(uint[] m, int[] vector)
        {
            var cur = m;
            for (int i = 0; i < Unobservable.Length; i++)
                for (int k = 0; k < vector[i]; k++)
                    cur = Index.FireFinite(cur, Unobservable[i]);
            return cur;
        }

        /// <summary>
        /// Reconstructs a <see cref="Marking"/> from a finite token vector over <see cref="Index"/>'s places,
        /// re-adding the invariant tokens of initially marked isolated places (which the net does not track).
        /// </summary>
        public Marking ToMarking(uint[] vector)
        {
            var dic = new Dictionary<Place, uint?>(Index.Places.Length + _isolatedMarkedPlaces.Length);
            for (int i = 0; i < Index.Places.Length; i++)
                dic[Index.Places[i]] = vector[i];
            foreach (var (p, tokens) in _isolatedMarkedPlaces)
                dic[p] = tokens;
            return new Marking(dic);
        }

        /// <summary>
        /// Reads a finite token vector over <see cref="Index"/>'s places from a marking. Isolated marked places
        /// are invariant and restored by <see cref="ToMarking"/>, so they need not appear in the vector.
        /// </summary>
        public uint[] ToFiniteVector(Marking m) => Index.ToFiniteVector(m);
    }
}
