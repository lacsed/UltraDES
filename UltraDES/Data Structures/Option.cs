// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020


using System;

namespace UltraDES
{
    
    /// <summary>
    /// Represents an optional value of type <typeparamref name="T"/> that is either present (<see cref="Some{T}"/>) or
    /// absent (<see cref="None{T}"/>).
    /// </summary>
    /// <typeparam name="T">The type of the optional value.</typeparam>
    

    public interface Option<T>
    {
        
        /// <summary>
        /// Gets a value indicating whether this option contains a value.
        /// </summary>
        /// <value><c>true</c> if this instance is a <see cref="Some{T}"/>; otherwise, <c>false</c>.</value>
        

        bool IsSome { get; }

        
        /// <summary>
        /// Gets a value indicating whether this option has no value.
        /// </summary>
        /// <value><c>true</c> if this instance is a <see cref="None{T}"/>; otherwise, <c>false</c>.</value>
        

        bool IsNone { get; }

        
        /// <summary>
        /// Gets the underlying value if present, or <c>default(T)</c> if this option is <see cref="None{T}"/>.
        /// </summary>
        /// <value>The wrapped value of type <typeparamref name="T"/>, or the default value of <typeparamref name="T"/> when absent.</value>
        

        T Value { get; }
    }

    
    /// <summary>
    /// Represents an <see cref="Option{T}"/> containing a present value of type <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The type of the wrapped value.</typeparam>
    /// <remarks>
    /// Instantiate via <see cref="Create(T)"/>.
    /// </remarks>
    

    [Serializable]
    public class Some<T> : Option<T>
    {
        
        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <remarks>Lucas Alves, 18/01/2016.</remarks>
        

        private Some(T value) => Value = value;


        /// <summary>
        /// Gets a value indicating whether this option is empty; always returns <c>false</c>.
        /// </summary>
        /// <value>Always <c>false</c>.</value>
        

        public bool IsNone => false;


        /// <summary>
        /// Gets a value indicating whether this option contains a value; always returns <c>true</c>.
        /// </summary>
        /// <value>Always <c>true</c>.</value>
        

        public bool IsSome => true;


        /// <summary>
        /// Gets the value wrapped by this <see cref="Some{T}"/> instance.
        /// </summary>
        /// <value>The value supplied to <see cref="Create(T)"/>.</value>
        

        public T Value { get; private set; }

        
        /// <summary>
        /// Creates a new <see cref="Some{T}"/> wrapping the specified value.
        /// </summary>
        /// <param name="value">The value to wrap (may be <c>null</c> for reference types).</param>
        /// <returns>A new <see cref="Some{T}"/> exposed as <see cref="Option{T}"/>.</returns>
        

        public static Option<T> Create(T value) => new Some<T>(value);
    }

    
    /// <summary>
    /// Represents an empty <see cref="Option{T}"/> indicating the absence of a value.
    /// </summary>
    /// <typeparam name="T">The type parameter of the absent value.</typeparam>
    /// <remarks>
    /// Accessed via <see cref="Create"/>, which returns a shared singleton instance per closed type
    /// <typeparamref name="T"/>.
    /// </remarks>
    

    [Serializable]
    public class None<T> : Option<T>
    {
        /// <summary>
        /// The singleton.
        /// </summary>
        private static readonly None<T> Singleton = new None<T>();

        
        /// <summary>
        /// Constructor that prevents a default instance of this class from being created.
        /// </summary>
        /// <remarks>Lucas Alves, 18/01/2016.</remarks>
        

        private None() { }

        
        /// <summary>
        /// Gets a value indicating whether this option is empty; always returns <c>true</c>.
        /// </summary>
        /// <value>Always <c>true</c>.</value>
        

        public bool IsNone => true;


        /// <summary>
        /// Gets a value indicating whether this option contains a value; always returns <c>false</c>.
        /// </summary>
        /// <value>Always <c>false</c>.</value>
        

        public bool IsSome => false;


        /// <summary>
        /// Gets the default value of <typeparamref name="T"/> because this option holds no value.
        /// </summary>
        /// <value>Always <c>default(T)</c>.</value>
        

        public T Value => default(T);


        /// <summary>
        /// Returns the shared singleton <see cref="None{T}"/> instance representing an absent value.
        /// </summary>
        /// <returns>The singleton <see cref="None{T}"/> exposed as <see cref="Option{T}"/>.</returns>
        

        public static Option<T> Create() => Singleton;
    }
}