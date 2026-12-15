#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets.Behaviour
{
    /// <summary>
    /// Internal indexed representation of a <see cref="PetriNet"/> for fast, deterministic behavioural analysis
    /// (reachability exploration, minimal coverability, boundedness, liveness, deadlocks, and home markings).
    /// </summary>
    internal sealed class BehaviourNetIndex
    {
        /// <summary>Sentinel value representing <c>ω</c> (unbounded tokens) in <see cref="long"/> marking vectors.</summary>
        public const long Omega = -1L;

        public Place[] Places { get; }
        public Dictionary<Place, int> PlaceToIndex { get; }
        public Transition[] Transitions { get; }
        public Dictionary<Transition, int> TransitionToIndex { get; }
        public (int PlaceIndex, uint Weight)[][] Pre { get; }
        public (int PlaceIndex, uint Weight)[][] Post { get; }
        public bool HasUnconditionallyEnabledTransition { get; }

        public BehaviourNetIndex(PetriNet net)
        {
            Places = net.Places
                .OrderBy(p => p.ToString() ?? string.Empty, StringComparer.Ordinal)
                .ToArray();

            PlaceToIndex = new Dictionary<Place, int>(Places.Length);
            for (int i = 0; i < Places.Length; i++)
                PlaceToIndex[Places[i]] = i;

            Transitions = net.Transitions
                .OrderBy(t => t.ToString() ?? string.Empty, StringComparer.Ordinal)
                .ToArray();

            TransitionToIndex = new Dictionary<Transition, int>(Transitions.Length);
            for (int i = 0; i < Transitions.Length; i++)
                TransitionToIndex[Transitions[i]] = i;

            var preLists = new List<(int PlaceIndex, uint Weight)>[Transitions.Length];
            var postLists = new List<(int PlaceIndex, uint Weight)>[Transitions.Length];
            for (int t = 0; t < Transitions.Length; t++)
            {
                preLists[t] = new List<(int, uint)>();
                postLists[t] = new List<(int, uint)>();
            }

            foreach (var (x, y) in net.Arcs)
            {
                uint w = net.Weight(x, y);
                if (w == 0u)
                    continue;

                if (x is Place p && y is Transition t)
                    preLists[TransitionToIndex[t]].Add((PlaceToIndex[p], w));
                else if (x is Transition t2 && y is Place p2)
                    postLists[TransitionToIndex[t2]].Add((PlaceToIndex[p2], w));
            }

            Pre = new (int PlaceIndex, uint Weight)[Transitions.Length][];
            Post = new (int PlaceIndex, uint Weight)[Transitions.Length][];
            bool hasUnconditional = false;

            for (int t = 0; t < Transitions.Length; t++)
            {
                preLists[t].Sort((a, b) => a.PlaceIndex.CompareTo(b.PlaceIndex));
                postLists[t].Sort((a, b) => a.PlaceIndex.CompareTo(b.PlaceIndex));
                Pre[t] = preLists[t].ToArray();
                Post[t] = postLists[t].ToArray();
                if (Pre[t].Length == 0)
                    hasUnconditional = true;
            }

            HasUnconditionallyEnabledTransition = hasUnconditional;
        }

        public static bool ContainsOmega(Marking m)
        {
            foreach (var (_, val) in m.Values)
            {
                if (!val.HasValue)
                    return true;
            }
            return false;
        }

        public uint[] ToFiniteVector(Marking m)
        {
            var vec = new uint[Places.Length];
            for (int i = 0; i < Places.Length; i++)
            {
                var v = m[Places[i]];
                if (!v.HasValue)
                    throw new ArgumentException($"Marking contains ω (null) at place '{Places[i]}'.", nameof(m));
                vec[i] = v.Value;
            }
            return vec;
        }

        public long[] ToOmegaVector(Marking m)
        {
            var vec = new long[Places.Length];
            for (int i = 0; i < Places.Length; i++)
            {
                var v = m[Places[i]];
                vec[i] = v.HasValue ? v.Value : Omega;
            }
            return vec;
        }

        public Marking ToMarking(uint[] vec)
        {
            var dic = new Dictionary<Place, uint?>(Places.Length);
            for (int i = 0; i < Places.Length; i++)
                dic.Add(Places[i], vec[i]);
            return new Marking(dic);
        }

        public Marking ToMarking(long[] vec)
        {
            var dic = new Dictionary<Place, uint?>(Places.Length);
            for (int i = 0; i < Places.Length; i++)
                dic.Add(Places[i], vec[i] == Omega ? null : (uint)vec[i]);
            return new Marking(dic);
        }

        public bool IsEnabledFinite(uint[] m, int tIdx)
        {
            var pre = Pre[tIdx];
            for (int i = 0; i < pre.Length; i++)
            {
                if (m[pre[i].PlaceIndex] < pre[i].Weight)
                    return false;
            }
            return true;
        }

        public uint[] FireFinite(uint[] m, int tIdx)
        {
            var next = new uint[m.Length];
            Array.Copy(m, next, m.Length);

            var pre = Pre[tIdx];
            for (int i = 0; i < pre.Length; i++)
                next[pre[i].PlaceIndex] -= pre[i].Weight;

            var post = Post[tIdx];
            for (int i = 0; i < post.Length; i++)
            {
                int p = post[i].PlaceIndex;
                next[p] = checked(next[p] + post[i].Weight);
            }

            return next;
        }

        public bool IsEnabledOmega(long[] m, int tIdx)
        {
            var pre = Pre[tIdx];
            for (int i = 0; i < pre.Length; i++)
            {
                long tokens = m[pre[i].PlaceIndex];
                if (tokens != Omega && tokens < pre[i].Weight)
                    return false;
            }
            return true;
        }

        public long[] FireOmega(long[] m, int tIdx)
        {
            var next = new long[m.Length];
            Array.Copy(m, next, m.Length);

            var pre = Pre[tIdx];
            for (int i = 0; i < pre.Length; i++)
            {
                int p = pre[i].PlaceIndex;
                if (next[p] != Omega)
                    next[p] -= pre[i].Weight;
            }

            var post = Post[tIdx];
            for (int i = 0; i < post.Length; i++)
            {
                int p = post[i].PlaceIndex;
                if (next[p] != Omega)
                {
                    long updated = next[p] + post[i].Weight;
                    if (updated > uint.MaxValue)
                        throw new OverflowException($"Token count at place '{Places[p]}' exceeded UInt32.MaxValue.");
                    next[p] = updated;
                }
            }

            return next;
        }

        /// <summary>
        /// Componentwise coverability comparison <c>a &lt;= b</c> over <c>(ℕ ∪ {ω})^P</c>, where <see cref="Omega"/>
        /// is greater than or equal to every value (including itself).
        /// </summary>
        public static bool IsLessOrEqual(long[] a, long[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                long bv = b[i];
                if (bv == Omega)
                    continue;

                long av = a[i];
                if (av == Omega || av > bv)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Deterministic total lexicographic order on <c>(ℕ ∪ {ω})^P</c> with <see cref="Omega"/> strictly greater
        /// than every finite value.
        /// </summary>
        public static int CompareOmegaLex(long[] a, long[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                long av = a[i];
                long bv = b[i];
                if (av == bv)
                    continue;
                if (av == Omega)
                    return 1;
                if (bv == Omega)
                    return -1;
                return av < bv ? -1 : 1;
            }
            return 0;
        }

        internal sealed class FiniteVectorEqualityComparer : IEqualityComparer<uint[]>
        {
            public static readonly FiniteVectorEqualityComparer Instance = new FiniteVectorEqualityComparer();

            public bool Equals(uint[]? x, uint[]? y)
            {
                if (ReferenceEquals(x, y)) return true;
                if (x is null || y is null || x.Length != y.Length) return false;
                return x.AsSpan().SequenceEqual(y.AsSpan());
            }

            public int GetHashCode(uint[] obj)
            {
                unchecked
                {
                    uint hash = 2166136261u;
                    for (int i = 0; i < obj.Length; i++)
                    {
                        hash ^= obj[i];
                        hash *= 16777619u;
                    }
                    return (int)hash;
                }
            }
        }
    }
}
