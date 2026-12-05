// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020


using System.Collections.Generic;
using System.Linq;

namespace UltraDES
{
    
    /// <summary>
    /// Provides LINQ-style extension methods for working with <see cref="Option{T}"/> sequences and converting
    /// enumerables to sets.
    /// </summary>
    

    public static class Extensions
    {
        /// <summary>
        /// Filters a sequence of <see cref="Option{T}"/> values to those that are <see cref="Some{T}"/> and unwraps
        /// their underlying values.
        /// </summary>
        /// <typeparam name="T">The type of the value wrapped by each <see cref="Option{T}"/>.</typeparam>
        /// <param name="list">The sequence of optional values to filter and unwrap.</param>
        /// <returns>
        /// A lazily evaluated (deferred) <see cref="IEnumerable{T}"/> yielding the <see cref="Some{T}.Value"/> of each
        /// <see cref="Some{T}"/> element in <paramref name="list"/>, preserving original order and skipping
        /// <see cref="None{T}"/> and <c>null</c> elements. Returns an empty sequence if no elements are
        /// <see cref="Some{T}"/>.
        /// </returns>
        /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
        public static IEnumerable<T> OptionToValue<T>(this IEnumerable<Option<T>> list) => list.OfType<Some<T>>().Select(op => op.Value);


        /// <summary>
        /// Filters a sequence of <see cref="Option{T}"/> values, retaining only elements of type <see cref="Some{T}"/>.
        /// </summary>
        /// <typeparam name="T">The type of the value wrapped by each <see cref="Option{T}"/>.</typeparam>
        /// <param name="list">The sequence of optional values to filter.</param>
        /// <returns>
        /// A lazily evaluated (deferred) sequence containing only the <see cref="Some{T}"/> elements from
        /// <paramref name="list"/> in their original order. Returns an empty sequence if none match.
        /// </returns>
        /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
        public static IEnumerable<Some<T>> OnlySome<T>(this IEnumerable<Option<T>> list) => list.OfType<Some<T>>();

        /// <summary>
        /// Materializes a sequence into a new <see cref="HashSet{T}"/> using the default equality comparer for
        /// <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The element type of the sequence.</typeparam>
        /// <param name="list">The sequence of elements to copy into the set.</param>
        /// <returns>
        /// A new <see cref="HashSet{T}"/> containing the distinct elements of <paramref name="list"/>, or an empty set
        /// if <paramref name="list"/> is empty.
        /// </returns>
        /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
        public static HashSet<T> ToSet<T>(this IEnumerable<T> list) => new HashSet<T>(list);
    }
}