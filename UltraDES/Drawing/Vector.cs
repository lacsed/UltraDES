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
    /// Represents a mutable two-dimensional Euclidean vector with double-precision Cartesian components
    /// (<see cref="X"/>, <see cref="Y"/>), used for automaton layout and drawing geometry.
    /// </summary>
    public partial struct Vector
    {
        /// <summary>
        /// Gets or sets the horizontal (abscissa) coordinate of this vector.
        /// </summary>
        /// <value>The X component.</value>
        public double X { get; set; }
        /// <summary>
        /// Gets or sets the vertical (ordinate) coordinate of this vector.
        /// </summary>
        /// <value>The Y component.</value>
        public double Y { get; set; }

        /// <summary>
        /// Initializes a new <see cref="Vector"/> with the specified Cartesian components.
        /// </summary>
        /// <param name="x">The horizontal (X) component.</param>
        /// <param name="y">The vertical (Y) component.</param>
        public Vector(double x, double y)
        {
            X = x;
            Y = y;
        }

        /// <summary>
        /// Gets the Euclidean norm (magnitude) <c>sqrt(X² + Y²)</c> of this vector.
        /// </summary>
        /// <value>A non-negative <see cref="double"/> representing the vector's length.</value>
        public double Length => Math.Sqrt(X * X + Y * Y);

        /// <summary>
        /// Negates a vector by reversing the sign of both components.
        /// </summary>
        /// <param name="vector">The vector to negate.</param>
        /// <returns>A new <see cref="Vector"/> equal to <c>(-vector.X, -vector.Y)</c>.</returns>
        public static Vector operator -(Vector vector)
        {
            return new Vector(-vector.X, -vector.Y);
        }

        /// <summary>
        /// Gets the additive inverse of this vector, <c>(-X, -Y)</c>.
        /// </summary>
        /// <value>A new <see cref="Vector"/> with negated <see cref="X"/> and <see cref="Y"/> components.</value>
        public Vector Negate => new Vector(-X, -Y);


        /// <summary>
        /// Computes the componentwise sum of two vectors.
        /// </summary>
        /// <param name="v1">The first vector.</param>
        /// <param name="v2">The second vector.</param>
        /// <returns>A new <see cref="Vector"/> equal to <c>(v1.X + v2.X, v1.Y + v2.Y)</c>.</returns>
        public static Vector operator +(Vector v1, Vector v2)
        {
            return new Vector(v1.X + v2.X,v1.Y + v2.Y);
        }

        /// <summary>
        /// Computes the componentwise difference of two vectors.
        /// </summary>
        /// <param name="v1">The minuend vector.</param>
        /// <param name="v2">The subtrahend vector.</param>
        /// <returns>A new <see cref="Vector"/> equal to <c>(v1.X - v2.X, v1.Y - v2.Y)</c>.</returns>
        public static Vector operator -(Vector v1, Vector v2)
        {
            return new Vector(v1.X - v2.X,v1.Y - v2.Y);
        }

        /// <summary>
        /// Multiplies a vector by a scalar factor.
        /// </summary>
        /// <param name="vector">The vector to scale.</param>
        /// <param name="scalar">The scalar multiplier.</param>
        /// <returns>A new <see cref="Vector"/> equal to <c>(vector.X * scalar, vector.Y * scalar)</c>.</returns>
        public static Vector operator *(Vector vector, double scalar)
        {
            return new Vector(vector.X * scalar,vector.Y * scalar);
        }

        /// <summary>
        /// Multiplies a scalar factor by a vector.
        /// </summary>
        /// <param name="scalar">The scalar multiplier.</param>
        /// <param name="vector">The vector to scale.</param>
        /// <returns>A new <see cref="Vector"/> equal to <c>(vector.X * scalar, vector.Y * scalar)</c>.</returns>
        public static Vector operator *(double scalar, Vector vector)
        {
            return new Vector(vector.X * scalar,vector.Y * scalar);
        }

        /// <summary>
        /// Divides a vector by a scalar divisor.
        /// </summary>
        /// <param name="vector">The vector to divide.</param>
        /// <param name="scalar">
        /// The scalar divisor. Dividing by <c>0.0</c> produces IEEE 754 infinity or <see cref="double.NaN"/>
        /// components rather than throwing.
        /// </param>
        /// <returns>A new <see cref="Vector"/> computed as <c>vector * (1.0 / scalar)</c>.</returns>
        public static Vector operator /(Vector vector, double scalar)
        {
            return vector * (1.0 / scalar);
        }

        /// <summary>
        /// Computes the Euclidean dot (inner) product of two vectors.
        /// </summary>
        /// <param name="v1">The first vector.</param>
        /// <param name="v2">The second vector.</param>
        /// <returns>The scalar dot product <c>v1.X * v2.X + v1.Y * v2.Y</c>.</returns>
        public static double operator *(Vector v1, Vector v2)
        {
            return v1.X * v2.X + v1.Y * v2.Y;
        }

    }
}
