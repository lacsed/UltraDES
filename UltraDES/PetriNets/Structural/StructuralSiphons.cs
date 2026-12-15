#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.PetriNets.Structural
{
    /// <summary>
    /// Internal bitset-based enumeration of minimal siphons and minimal traps via problem partitioning
    /// (Cordone, Ferrarini, and Piroddi, 2005), plus maximal-trap extraction for Commoner's property.
    /// </summary>
    internal static class StructuralSiphons
    {
        public static List<Place[]> FindMinimalSiphons(IncidenceMatrices inc, bool reversed, int maxSiphons)
        {
            var bitsets = FindMinimalBitsets(inc, reversed, maxSiphons);
            var places = inc.Places;
            var result = new List<Place[]>(bitsets.Count);

            foreach (var bs in bitsets)
                result.Add(BitsetToPlaces(bs, places));

            result.Sort(ComparePlaceSets);
            return result;
        }

        public static bool IsCommonerSatisfied(IncidenceMatrices inc, Marking marking, int maxSiphons)
        {
            int m = inc.Places.Count;
            if (m == 0) return true;

            var siphonBitsets = FindMinimalBitsets(inc, reversed: false, maxSiphons);
            if (siphonBitsets.Count == 0) return true;

            // Build reversed adjacency (for MaxTrap inside each minimal siphon).
            BuildAdjacency(inc, reversed: true, out var trapPrePlace, out var trapPreTrans);

            var markedMask = new ulong[(m + 63) >> 6];
            for (int i = 0; i < m; i++)
            {
                var tokens = marking[inc.Places[i]];
                if (!tokens.HasValue || tokens.Value > 0u)
                    markedMask[i >> 6] |= 1UL << (i & 63);
            }

            foreach (var siphon in siphonBitsets)
            {
                var maxTrap = ComputeMaxSiphon(siphon, m, trapPrePlace, trapPreTrans);
                if (!Intersects(maxTrap, markedMask))
                    return false;
            }

            return true;
        }

        private static List<ulong[]> FindMinimalBitsets(IncidenceMatrices inc, bool reversed, int maxSiphons)
        {
            if (maxSiphons <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxSiphons), "Maximum siphon limit must be positive.");

            int m = inc.Places.Count;
            if (m == 0) return new List<ulong[]>();

            BuildAdjacency(inc, reversed, out var prePlace, out var preTrans);

            int words = (m + 63) >> 6;
            var allPlaces = new ulong[words];
            for (int i = 0; i < m; i++)
                allPlaces[i >> 6] |= 1UL << (i & 63);

            var req = new ulong[words];
            var found = new List<ulong[]>();

            Search(allPlaces, req, m, prePlace, preTrans, found, maxSiphons);
            return found;
        }

        private static void BuildAdjacency(
            IncidenceMatrices inc,
            bool reversed,
            out int[][] prePlace,
            out ulong[][] preTrans)
        {
            int m = inc.Places.Count;
            int n = inc.Transitions.Count;
            int words = (m + 63) >> 6;

            var prePlaceLists = new List<int>[m];
            for (int i = 0; i < m; i++)
                prePlaceLists[i] = new List<int>();

            preTrans = new ulong[n][];
            for (int j = 0; j < n; j++)
                preTrans[j] = new ulong[words];

            for (int i = 0; i < m; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    if (!reversed)
                    {
                        // Siphon: •p has t iff Post[i, j] > 0; •t has p iff Pre[i, j] > 0.
                        if (inc.Post[i, j] > 0)
                            prePlaceLists[i].Add(j);
                        if (inc.Pre[i, j] > 0)
                            preTrans[j][i >> 6] |= 1UL << (i & 63);
                    }
                    else
                    {
                        // Trap (siphon of reversed net): swap Pre and Post.
                        if (inc.Pre[i, j] > 0)
                            prePlaceLists[i].Add(j);
                        if (inc.Post[i, j] > 0)
                            preTrans[j][i >> 6] |= 1UL << (i & 63);
                    }
                }
            }

            prePlace = new int[m][];
            for (int i = 0; i < m; i++)
                prePlace[i] = prePlaceLists[i].ToArray();
        }

        private static void Search(
            ulong[] avail,
            ulong[] req,
            int m,
            int[][] prePlace,
            ulong[][] preTrans,
            List<ulong[]> found,
            int maxSiphons)
        {
            // Step 1: Reduce avail to its maximal contained siphon.
            var sMax = ComputeMaxSiphon(avail, m, prePlace, preTrans);
            if (IsEmpty(sMax) || !IsSubset(req, sMax))
                return;

            // Step 2: Unit propagation — any unsatisfied input transition of req with a single candidate
            // place in sMax forces that place into req.
            var curReq = Clone(req);
            bool changed;
            do
            {
                changed = false;
                for (int p = 0; p < m; p++)
                {
                    if (!HasBit(curReq, p)) continue;
                    var ins = prePlace[p];
                    for (int k = 0; k < ins.Length; k++)
                    {
                        int t = ins[k];
                        var pt = preTrans[t];
                        if (Intersects(pt, curReq)) continue;

                        int singlePlace = FindSingleIntersectionBit(pt, sMax);
                        if (singlePlace >= 0)
                        {
                            SetBit(curReq, singlePlace);
                            changed = true;
                        }
                    }
                }
            } while (changed);

            // Step 3: Prune if an already-discovered siphon is contained in curReq.
            for (int i = 0; i < found.Count; i++)
            {
                if (IsSubset(found[i], curReq))
                    return;
            }

            // Step 4: If curReq is non-empty, either it is already a siphon or we branch on the
            // unsatisfied transition with the fewest candidate input places in sMax.
            if (!IsEmpty(curReq))
            {
                int bestTrans = -1;
                int bestCount = int.MaxValue;

                for (int p = 0; p < m; p++)
                {
                    if (!HasBit(curReq, p)) continue;
                    var ins = prePlace[p];
                    for (int k = 0; k < ins.Length; k++)
                    {
                        int t = ins[k];
                        var pt = preTrans[t];
                        if (Intersects(pt, curReq)) continue;

                        int cnt = IntersectionPopCount(pt, sMax);
                        if (cnt < bestCount)
                        {
                            bestCount = cnt;
                            bestTrans = t;
                            if (cnt <= 2) break;
                        }
                    }
                    if (bestCount <= 2) break;
                }

                if (bestTrans < 0)
                {
                    // curReq is a non-empty siphon; filter out any previously recorded supersets.
                    for (int i = found.Count - 1; i >= 0; i--)
                    {
                        if (IsSubset(curReq, found[i]))
                            found.RemoveAt(i);
                    }
                    found.Add(curReq);
                    if (found.Count > maxSiphons)
                        throw new InvalidOperationException($"Minimal siphon enumeration exceeded the limit of {maxSiphons} siphons.");
                    return;
                }

                // Partition into disjoint branches over candidates q_1, ..., q_k in (•bestTrans ∩ sMax).
                var branchAvail = Clone(sMax);
                var candMask = preTrans[bestTrans];
                for (int q = 0; q < m; q++)
                {
                    if (!HasBit(candMask, q) || !HasBit(sMax, q)) continue;

                    var nextReq = Clone(curReq);
                    SetBit(nextReq, q);
                    Search(branchAvail, nextReq, m, prePlace, preTrans, found, maxSiphons);
                    ClearBit(branchAvail, q);
                }

                return;
            }

            // Step 5: curReq is empty — choose a place p in sMax (preferring fewest input transitions)
            // and partition into siphons containing p vs siphons excluding p.
            int pivotPlace = -1;
            int minInDegree = int.MaxValue;
            for (int p = 0; p < m; p++)
            {
                if (!HasBit(sMax, p)) continue;
                int deg = prePlace[p].Length;
                if (deg < minInDegree)
                {
                    minInDegree = deg;
                    pivotPlace = p;
                    if (deg == 0) break;
                }
            }

            if (pivotPlace < 0) return;

            // Branch 1: Include pivotPlace.
            var withPivotReq = new ulong[sMax.Length];
            SetBit(withPivotReq, pivotPlace);
            Search(sMax, withPivotReq, m, prePlace, preTrans, found, maxSiphons);

            // Branch 2: Exclude pivotPlace.
            var withoutPivotAvail = Clone(sMax);
            ClearBit(withoutPivotAvail, pivotPlace);
            Search(withoutPivotAvail, curReq, m, prePlace, preTrans, found, maxSiphons);
        }

        private static ulong[] ComputeMaxSiphon(
            ulong[] subset,
            int m,
            int[][] prePlace,
            ulong[][] preTrans)
        {
            var s = Clone(subset);
            bool changed;
            do
            {
                changed = false;
                for (int p = 0; p < m; p++)
                {
                    if (!HasBit(s, p)) continue;
                    var ins = prePlace[p];
                    for (int k = 0; k < ins.Length; k++)
                    {
                        if (!Intersects(preTrans[ins[k]], s))
                        {
                            ClearBit(s, p);
                            changed = true;
                            break;
                        }
                    }
                }
            } while (changed);

            return s;
        }

        private static Place[] BitsetToPlaces(ulong[] bs, IReadOnlyList<Place> places)
        {
            var list = new List<Place>();
            for (int i = 0; i < places.Count; i++)
            {
                if (HasBit(bs, i))
                    list.Add(places[i]);
            }
            return list.ToArray();
        }

        private static int ComparePlaceSets(Place[] a, Place[] b)
        {
            int lenCmp = a.Length.CompareTo(b.Length);
            if (lenCmp != 0) return lenCmp;
            for (int i = 0; i < a.Length; i++)
            {
                int cmp = StringComparer.Ordinal.Compare(a[i].ToString(), b[i].ToString());
                if (cmp != 0) return cmp;
            }
            return 0;
        }

        private static ulong[] Clone(ulong[] src)
        {
            var dst = new ulong[src.Length];
            Array.Copy(src, dst, src.Length);
            return dst;
        }

        private static bool HasBit(ulong[] bs, int i) => (bs[i >> 6] & (1UL << (i & 63))) != 0UL;
        private static void SetBit(ulong[] bs, int i) => bs[i >> 6] |= 1UL << (i & 63);
        private static void ClearBit(ulong[] bs, int i) => bs[i >> 6] &= ~(1UL << (i & 63));

        private static bool IsEmpty(ulong[] bs)
        {
            for (int w = 0; w < bs.Length; w++)
                if (bs[w] != 0UL) return false;
            return true;
        }

        private static bool IsSubset(ulong[] sub, ulong[] super)
        {
            for (int w = 0; w < sub.Length; w++)
                if ((sub[w] & ~super[w]) != 0UL) return false;
            return true;
        }

        private static bool Intersects(ulong[] a, ulong[] b)
        {
            for (int w = 0; w < a.Length; w++)
                if ((a[w] & b[w]) != 0UL) return true;
            return false;
        }

        private static int IntersectionPopCount(ulong[] a, ulong[] b)
        {
            int count = 0;
            for (int w = 0; w < a.Length; w++)
                count += PopCount(a[w] & b[w]);
            return count;
        }

        /// <summary>
        /// If <c>a &amp; b</c> has exactly one set bit, returns its bit index; otherwise returns <c>-1</c>.
        /// </summary>
        private static int FindSingleIntersectionBit(ulong[] a, ulong[] b)
        {
            int foundIdx = -1;
            for (int w = 0; w < a.Length; w++)
            {
                ulong v = a[w] & b[w];
                if (v == 0UL) continue;
                if ((v & (v - 1UL)) != 0UL) return -1; // More than one bit in this word.
                if (foundIdx >= 0) return -1;          // Already found a bit in an earlier word.
                foundIdx = (w << 6) + TrailingZeroCount(v);
            }
            return foundIdx;
        }

        private static int PopCount(ulong x)
        {
#if NET8_0_OR_GREATER
            return BitOperations.PopCount(x);
#else
            x -= (x >> 1) & 0x5555555555555555UL;
            x = (x & 0x3333333333333333UL) + ((x >> 2) & 0x3333333333333333UL);
            x = (x + (x >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
            return (int)((x * 0x0101010101010101UL) >> 56);
#endif
        }

        private static int TrailingZeroCount(ulong x)
        {
#if NET8_0_OR_GREATER
            return BitOperations.TrailingZeroCount(x);
#else
            int c = 0;
            while ((x & 1UL) == 0UL)
            {
                x >>= 1;
                c++;
            }
            return c;
#endif
        }
    }
}
