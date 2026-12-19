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

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a marking (token distribution) of a <see cref="PetriNet"/>, mapping each <see cref="Place"/> to a
    /// finite non-negative token count or to <c>null</c>, which denotes the unbounded symbol <c>ω</c> (omega).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Any place absent from the internal dictionary is treated as holding <c>0</c> tokens by the indexer
    /// (<see cref="this[Place]"/>), <see cref="Equals(Marking)"/>, and <see cref="GetHashCode()"/>.
    /// <see cref="Update(Place, Nullable{uint})"/> returns a new instance without mutating the receiver, whereas
    /// <see cref="Marking(Dictionary{Place, Nullable{uint}})"/> wraps the caller-supplied dictionary by reference.
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989. doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public partial class Marking:IEquatable<Marking>
    {
        /// <summary>
        /// The dic
        /// </summary>
        private readonly Dictionary<Place, uint?> _dic;

        /// <summary>
        /// Gets a deferred sequence of all <c>(place, val)</c> entries explicitly stored in this marking, where
        /// <c>null</c> represents <c>ω</c> (unbounded tokens).
        /// </summary>
        /// <value>
        /// A lazy <see cref="IEnumerable{T}"/> yielding each stored place and its nullable token count.
        /// </value>
        public IEnumerable<(Place place, uint? val)> Values => _dic.Select(kvp => (kvp.Key, kvp.Value));

        /// <summary>
        /// Initializes a new <see cref="Marking"/> with finite token counts from a sequence of
        /// <c>(place, val)</c> tuples.
        /// </summary>
        /// <param name="marking">
        /// The sequence of place-and-token-count pairs. Must not be <c>null</c> and must not contain duplicate or
        /// <c>null</c> places.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> is <c>null</c> or contains an entry with a <c>null</c> place.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="marking"/> contains duplicate places.
        /// </exception>
        public Marking(IEnumerable<(Place place, uint val)> marking)
        {
            _dic = marking.ToDictionary(m => m.place, m => (uint?)m.val);
        }

        /// <summary>
        /// Initializes a new <see cref="Marking"/> with finite token counts from a sequence of key-value pairs.
        /// </summary>
        /// <param name="marking">
        /// The sequence of <see cref="KeyValuePair{TKey, TValue}"/> entries mapping places to token counts. Must not
        /// be <c>null</c> and must not contain duplicate or <c>null</c> place keys.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> is <c>null</c> or contains a <c>null</c> place key.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="marking"/> contains duplicate place keys.
        /// </exception>
        public Marking(IEnumerable<KeyValuePair<Place,uint>> marking)
        {
            _dic = marking.ToDictionary(m => m.Key, m => (uint?)m.Value);
        }

        /// <summary>
        /// Initializes a new <see cref="Marking"/> with finite or unbounded (<c>ω</c>) token counts from a sequence of
        /// tuples.
        /// </summary>
        /// <param name="marking">
        /// The sequence of <c>(place, val)</c> pairs, where <c>null</c> denotes <c>ω</c>. Must not be <c>null</c> and
        /// must not contain duplicate or <c>null</c> places.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> is <c>null</c> or contains an entry with a <c>null</c> place.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="marking"/> contains duplicate places.
        /// </exception>
        public Marking(IEnumerable<(Place place, uint? val)> marking)
        {
            _dic = marking.ToDictionary(m => m.place, m => m.val);
        }
        /// <summary>
        /// Initializes a new <see cref="Marking"/> backed directly by an existing dictionary of place token counts.
        /// </summary>
        /// <param name="dic">
        /// The dictionary mapping each <see cref="Place"/> to a finite token count or <c>null</c> (<c>ω</c>).
        /// Stored by reference without copying; callers should avoid mutating <paramref name="dic"/> afterward.
        /// </param>
        public Marking(Dictionary<Place, uint?> dic)
        {
            _dic = dic;
        }

        /// <summary>
        /// Determines whether this marking assigns the same token count (or <c>ω</c>) to every place as
        /// <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The marking to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-null and every place in either marking has the same value
        /// (treating omitted places as <c>0</c>); otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Runs in O(|P_1| + |P_2|) average time, where |P_1| and |P_2| are the numbers of entries stored in the two
        /// markings.
        /// </remarks>
        public bool Equals(Marking other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            foreach (var entry in _dic)
                if (entry.Value != (other._dic.TryGetValue(entry.Key, out var value) ? value : 0u))
                    return false;
            foreach (var entry in other._dic)
                if (entry.Value != 0u && !_dic.TryGetValue(entry.Key, out _))
                    return false;
            return true;
        }

        /// <summary>
        /// Determines whether the specified object is a <see cref="Marking"/> of the exact same runtime type equal to
        /// this instance.
        /// </summary>
        /// <param name="obj">The object to compare with this marking, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="obj"/> is a <see cref="Marking"/> of the same runtime type with equal token
        /// counts at all places; otherwise, <c>false</c>.
        /// </returns>
        public override bool Equals(object obj)
        {
            if (obj is null) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != GetType()) return false;
            return Equals((Marking) obj);
        }

        /// <summary>
        /// Computes an order-independent hash code for this marking consistent with <see cref="Equals(Marking)"/>.
        /// </summary>
        /// <returns>
        /// A 32-bit signed integer hash code summing contributions from all places with non-zero finite or <c>ω</c>
        /// (<c>null</c>) values.
        /// </returns>
        /// <remarks>
        /// Places holding <c>0</c> tokens are ignored so that an explicitly stored <c>0</c> hashes identically to an
        /// absent place. Runs in O(|P|) time, where |P| is the number of stored entries.
        /// </remarks>
        public override int GetHashCode()
        {
            // Content based and consistent with Equals: order independent and ignoring places with 0 tokens.
            unchecked
            {
                var hash = 0;
                foreach (var kvp in _dic)
                {
                    if (kvp.Value == 0u) continue;
                    hash += kvp.Key.GetHashCode() * 397 ^ (kvp.Value.HasValue ? kvp.Value.Value.GetHashCode() : -1);
                }

                return hash;
            }
        }

        /// <summary>
        /// Gets the token count at place <paramref name="p"/>, or <c>null</c> if the place is marked with <c>ω</c>.
        /// </summary>
        /// <param name="p">The place to query. Must not be <c>null</c>.</param>
        /// <value>
        /// The finite token count at <paramref name="p"/>, <c>null</c> for <c>ω</c>, or <c>0</c> if <paramref name="p"/>
        /// is not explicitly present in this marking.
        /// </value>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="p"/> is <c>null</c>.</exception>
        public uint? this[Place p] => _dic.TryGetValue(p, out var value) ? value : 0u;

        internal Dictionary<Place, uint?> CopyTokens() => new Dictionary<Place, uint?>(_dic);

        /// <summary>
        /// Returns a new <see cref="Marking"/> identical to this instance except that place <paramref name="p"/> is
        /// set to <paramref name="value"/>.
        /// </summary>
        /// <param name="p">The place to update or add. Must not be <c>null</c>.</param>
        /// <param name="value">The new finite token count, or <c>null</c> to represent <c>ω</c>.</param>
        /// <returns>
        /// A new <see cref="Marking"/> containing the updated mapping. The receiver is not mutated.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="p"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Copies the underlying dictionary in O(|P|) time and space, where |P| is the number of stored places.
        /// </remarks>
        public Marking Update(Place p, uint? value)
        {
            var dic = new Dictionary<Place, uint?>(_dic);
            if (dic.ContainsKey(p)) dic[p] = value;
            else dic.Add(p, value);

            return new Marking(dic);
        }

        /// <summary>
        /// Determines whether two <see cref="Marking"/> instances are equal.
        /// </summary>
        /// <param name="t1">The first marking to compare, or <c>null</c>.</param>
        /// <param name="t2">The second marking to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if both references are <c>null</c>, refer to the same instance, or compare equal via
        /// <see cref="Equals(Marking)"/>; otherwise, <c>false</c>.
        /// </returns>
        public static bool operator ==(Marking t1, Marking t2) => ReferenceEquals(t1, t2) || (!ReferenceEquals(t1, null) && t1.Equals(t2));
        /// <summary>
        /// Determines whether two <see cref="Marking"/> instances are not equal.
        /// </summary>
        /// <param name="t1">The first marking to compare, or <c>null</c>.</param>
        /// <param name="t2">The second marking to compare, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="t1"/> and <paramref name="t2"/> are not equal; otherwise, <c>false</c>.
        /// </returns>
        public static bool operator !=(Marking t1, Marking t2) => !(t1 == t2);

        /// <summary>
        /// Determines whether <paramref name="t1"/> is strictly less than <paramref name="t2"/> in every place,
        /// treating <c>ω</c> (<c>null</c>) as strictly greater than every finite count and not strictly less than
        /// <c>ω</c>.
        /// </summary>
        /// <param name="t1">
        /// The left-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t2"/>.
        /// </param>
        /// <param name="t2">
        /// The right-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t1"/>.
        /// </param>
        /// <returns>
        /// <c>true</c> if for every place <c>p</c>, <c>t1[p]</c> is finite and either <c>t2[p]</c> is <c>ω</c> or
        /// <c>t1[p] &lt; t2[p]</c>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="Exception">
        /// Thrown when <paramref name="t1"/> and <paramref name="t2"/> do not contain the exact same set of place keys.
        /// </exception>
        /// <remarks>
        /// Note that unlike the standard Petri net strict dominance relation (<c>t1 &lt;= t2</c> and <c>t1 != t2</c>),
        /// this operator requires strict inequality at every place simultaneously. Runs in O(|P|) average time.
        /// </remarks>
        public static bool operator <(Marking t1, Marking t2)
        {
            if(t1._dic.Keys.Except(t2._dic.Keys).Any() || t2._dic.Keys.Except(t1._dic.Keys).Any())
                throw new Exception("The markings must have the same places");

            return t1._dic.Keys.All(p => t1[p] != null && (t2[p] == null || t1[p] < t2[p]));
        }

        /// <summary>
        /// Determines whether <paramref name="t1"/> is componentwise less than or equal to <paramref name="t2"/>
        /// across all places, with <c>ω</c> (<c>null</c>) greater than or equal to every value (including <c>ω</c>).
        /// </summary>
        /// <param name="t1">
        /// The left-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t2"/>.
        /// </param>
        /// <param name="t2">
        /// The right-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t1"/>.
        /// </param>
        /// <returns>
        /// <c>true</c> if for every place <c>p</c>, either <c>t2[p]</c> is <c>ω</c> or both are finite with
        /// <c>t1[p] &lt;= t2[p]</c>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="Exception">
        /// Thrown when <paramref name="t1"/> and <paramref name="t2"/> do not contain the exact same set of place keys.
        /// </exception>
        /// <remarks>
        /// Implements the componentwise coverability partial order on extended markings in O(|P|) average time.
        /// </remarks>
        public static bool operator <=(Marking t1, Marking t2)
        {
            if(t1._dic.Keys.Except(t2._dic.Keys).Any() || t2._dic.Keys.Except(t1._dic.Keys).Any())
                throw new Exception("The markings must have the same places");

            return t1._dic.Keys.All(p => t2[p] == null || (t1[p] != null && t1[p] <= t2[p]));
        }

        /// <summary>
        /// Determines whether <paramref name="t1"/> is componentwise greater than or equal to <paramref name="t2"/>
        /// across all places, with <c>ω</c> (<c>null</c>) greater than or equal to every value (including <c>ω</c>).
        /// </summary>
        /// <param name="t1">
        /// The left-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t2"/>.
        /// </param>
        /// <param name="t2">
        /// The right-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t1"/>.
        /// </param>
        /// <returns>
        /// <c>true</c> if for every place <c>p</c>, either <c>t1[p]</c> is <c>ω</c> or both are finite with
        /// <c>t1[p] &gt;= t2[p]</c>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="Exception">
        /// Thrown when <paramref name="t1"/> and <paramref name="t2"/> do not contain the exact same set of place keys.
        /// </exception>
        /// <remarks>
        /// Dual of <c>&lt;=</c> under the componentwise coverability partial order on extended markings, running in
        /// O(|P|) average time.
        /// </remarks>
        public static bool operator >=(Marking t1, Marking t2)
        {
            if (t1._dic.Keys.Except(t2._dic.Keys).Any() || t2._dic.Keys.Except(t1._dic.Keys).Any())
                throw new Exception("The markings must have the same places");

            return t1._dic.Keys.All(p => t1[p] == null || (t2[p] != null && t1[p] >= t2[p]));
        }

        /// <summary>
        /// Determines whether <paramref name="t1"/> is strictly greater than <paramref name="t2"/> in every place,
        /// treating <c>ω</c> (<c>null</c>) as strictly greater than every finite count and not strictly greater than
        /// <c>ω</c>.
        /// </summary>
        /// <param name="t1">
        /// The left-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t2"/>.
        /// </param>
        /// <param name="t2">
        /// The right-hand marking. Must not be <c>null</c> and must have the exact same place key set as
        /// <paramref name="t1"/>.
        /// </param>
        /// <returns>
        /// <c>true</c> if for every place <c>p</c>, <c>t2[p]</c> is finite and either <c>t1[p]</c> is <c>ω</c> or
        /// <c>t1[p] &gt; t2[p]</c>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="Exception">
        /// Thrown when <paramref name="t1"/> and <paramref name="t2"/> do not contain the exact same set of place keys.
        /// </exception>
        /// <remarks>
        /// Requires strict inequality at every place simultaneously (unlike standard strict marking dominance
        /// <c>t1 &gt;= t2</c> and <c>t1 != t2</c>). Runs in O(|P|) average time.
        /// </remarks>
        public static bool operator >(Marking t1, Marking t2)
        {
            if (t1._dic.Keys.Except(t2._dic.Keys).Any() || t2._dic.Keys.Except(t1._dic.Keys).Any())
                throw new Exception("The markings must have the same places");

            return t1._dic.Keys.All(p => t2[p] != null && (t1[p] == null || t1[p] > t2[p]));
        }

        /// <summary>
        /// Returns a pipe-separated string listing each explicitly stored place and its token count (displaying
        /// <c>ω</c> for <c>null</c>).
        /// </summary>
        /// <returns>
        /// A string formatted as <c>"p1: v1 | p2: v2"</c>, or an empty string if no places are stored.
        /// </returns>
        public override string ToString() => _dic.Aggregate("", (current, kvp) => current + $"{kvp.Key}: {(kvp.Value==null? "ω" : kvp.Value.ToString())} | ").Trim(' ', '|');
    }


}
