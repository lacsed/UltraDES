// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020
// ***********************************************************************

using System;
using System.Collections.Generic;

namespace UltraDES
{
    /// <summary>
    /// Extends <see cref="State"/> with 2D coordinates, transition adjacency maps, and force-directed graph layout
    /// calculations for rendering automata.
    /// </summary>
    /// <remarks>
    /// Used by UltraDES's force-directed drawing engine, where connected states attract each other as Hookean springs
    /// (<see cref="attractionForce"/>) and nearby states repel each other with an inverse-square force
    /// (<see cref="repulsionForce"/>). Equality and hashing are inherited from <see cref="State"/> (based on
    /// <see cref="State.Alias"/> and <see cref="AbstractState.Marking"/>).
    /// </remarks>
    public class DrawingState : State
    {
        /// <summary>
        /// Gets or sets the 2D position of this state node in the drawing canvas.
        /// </summary>
        /// <value>A <see cref="Vector"/> representing the current (X, Y) coordinates of this state.</value>
        public Vector position { get; set; }
        /// <summary>
        /// Gets or sets a value indicating whether this state should be rendered as the automaton's initial state.
        /// </summary>
        /// <value><c>true</c> if this state is the initial state; otherwise, <c>false</c>.</value>
        public bool initialState { get; set; }

        /// <summary>
        /// Maps each outgoing neighbor state to a pair containing the comma-separated event labels (<c>Item1</c>) and
        /// the number of transitions (<c>Item2</c>) from this state to that neighbor.
        /// </summary>
        public Dictionary<DrawingState, Tuple<string, int>> destinationStates;
        /// <summary>
        /// Maps each incoming neighbor state to the number of transitions originating at that neighbor and targeting
        /// this state.
        /// </summary>
        public Dictionary<DrawingState, int> originStates;

        /// <summary>
        /// Initializes a new instance of the <see cref="DrawingState"/> class at the origin with empty adjacency maps.
        /// </summary>
        /// <param name="name">The state alias passed to <see cref="State.State(string, Marking)"/>.</param>
        /// <param name="marking">The marking status of the state.</param>
        public DrawingState(string name, Marking marking) : base(name, marking)
        {
            this.position = new Vector();
            this.initialState = false;
            this.destinationStates = new Dictionary<DrawingState, Tuple<string, int>>();
            this.originStates = new Dictionary<DrawingState, int>();
        }

        // Checks whether the given state is one of the predecessor states.
        /// <summary>
        /// Determines whether the specified state has at least one recorded incoming transition into this state.
        /// </summary>
        /// <param name="state">The candidate predecessor state to check.</param>
        /// <returns><c>true</c> if <paramref name="state"/> is a key in <see cref="originStates"/>; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <c>null</c>.</exception>
        public bool isAOrigin(DrawingState state)
        {
            return originStates.ContainsKey(state);
        }

        // Checks whether the given state is one of the destination states.
        /// <summary>
        /// Determines whether this state has at least one recorded outgoing transition to the specified state.
        /// </summary>
        /// <param name="state">The candidate successor state to check.</param>
        /// <returns><c>true</c> if <paramref name="state"/> is a key in <see cref="destinationStates"/>; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <c>null</c>.</exception>
        public bool IsADestination(DrawingState state)
        {
            return destinationStates.ContainsKey(state);
        }

        // Adds a state to the list of destination states.
        /// <summary>
        /// Records an outgoing transition from this state to <paramref name="state"/> labeled with
        /// <paramref name="eventName"/>.
        /// </summary>
        /// <param name="state">The destination state of the transition.</param>
        /// <param name="eventName">The event label to associate with the transition.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <c>null</c>.</exception>
        /// <remarks>
        /// If a transition to <paramref name="state"/> was already recorded, <paramref name="eventName"/> is appended
        /// with a <c>", "</c> separator and the transition multiplicity is incremented by 1.
        /// </remarks>
        public void addDestination (DrawingState state, string eventName)
        {
            Tuple<string, int> value;
            if (destinationStates.TryGetValue(state, out value))
            {
                value = new Tuple<string, int>(value.Item1 + ", " + eventName, value.Item2 + 1);
                destinationStates[state] = value;
            }
            else
            {
                destinationStates.Add(state, new Tuple<string, int>(eventName, 1));
            }
        }

        // Adds a state to the list of predecessor states.
        /// <summary>
        /// Records an incoming transition from <paramref name="state"/> into this state, incrementing its transition
        /// multiplicity if already present.
        /// </summary>
        /// <param name="state">The origin state of the incoming transition.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is <c>null</c>.</exception>
        public void addOrigin(DrawingState state)
        {
            int value;
            if(originStates.TryGetValue(state, out value))
            {
                originStates[state] = value + 1;
            }
            else
            {
                originStates.Add(state, 1);
            }
        }

        // Computes the total attraction force given the spring length, a constant, and the reference state.
        /// <summary>
        /// Computes the net spring attraction force acting on this state from all distinct adjacent states.
        /// </summary>
        /// <param name="springConstant">The spring stiffness coefficient multiplying each displacement.</param>
        /// <param name="springLength">The rest (natural) length of each spring edge.</param>
        /// <returns>
        /// A <see cref="Vector"/> representing the sum of attraction forces contributed by all non-self entries in
        /// <see cref="destinationStates"/> and <see cref="originStates"/>.
        /// </returns>
        /// <remarks>
        /// For each neighbor <c>u</c> not equal to this state, the displacement <c>d = u.position - this.position</c>
        /// contributes <c>springConstant * (d - springLength * unit(d)) * multiplicity</c>. Self-loops are ignored.
        /// Time complexity is O(|<see cref="destinationStates"/>| + |<see cref="originStates"/>|) and auxiliary
        /// space complexity is O(1).
        /// </remarks>
        public Vector attractionForce( double springConstant, double springLength)
        {
            Vector springLengthVector = new Vector();       // Spring length represented as a vector.
            Vector distance = new Vector();
            double theta;

            Vector destinationForce = new Vector(0, 0);
            Vector originForce = new Vector(0, 0);

            foreach (var item in this.destinationStates)
            {
                if (!this.Equals(item.Key))
                {
                    distance = item.Key.position - this.position;
                    theta = Math.Atan2(distance.Y, distance.X);
                    springLengthVector.X = springLength * Math.Cos(theta);
                    springLengthVector.Y = springLength * Math.Sin(theta);

                    destinationForce += springConstant * (distance - springLengthVector) * item.Value.Item2;
                }
            }

            foreach (var item in this.originStates)
            {
                if (!this.Equals(item.Key))
                {
                    distance = item.Key.position - this.position;
                    theta = Math.Atan2(distance.Y, distance.X);
                    springLengthVector.X = springLength * Math.Cos(theta);
                    springLengthVector.Y = springLength * Math.Sin(theta);

                    originForce += springConstant * (distance - springLengthVector) * item.Value;
                }
            }

            return (destinationForce + originForce);
        }

        // Computes the total repulsion force given a constant, the reference state, and the list of all states.
        /// <summary>
        /// Computes the net inverse-square repulsion force acting on this state from all other states within
        /// <c>Constants.REPULSION_RADIUS</c>.
        /// </summary>
        /// <param name="repulsionConstant">The Coulomb-like repulsion coefficient.</param>
        /// <param name="statesList">
        /// A dictionary containing all states in the drawing canvas (keyed by state name). Must not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A <see cref="Vector"/> representing the resultant repulsion force pushing this state away from nearby
        /// states.
        /// </returns>
        /// <remarks>
        /// For every other state in <paramref name="statesList"/> whose Euclidean distance <c>r</c> from this state
        /// is strictly less than <c>Constants.REPULSION_RADIUS</c>, adds a repulsive force of magnitude
        /// <c>repulsionConstant / (r * r)</c> directed away from that state. If another state occupies the exact same
        /// coordinates (<c>r == 0</c>), division by zero yields <see cref="double.NaN"/> or infinite components.
        /// Time complexity is O(|<paramref name="statesList"/>|) and auxiliary space complexity is O(1).
        /// </remarks>
        public Vector repulsionForce(double repulsionConstant, Dictionary<string, DrawingState> statesList)
        {
            double forceModule;
            Vector resultantForce = new Vector(0, 0);
            Vector force = new Vector(0, 0);
            Vector distance = new Vector();
            double theta;                // Radians.


            foreach (var item in statesList)
            {
                distance = item.Value.position - this.position;

                if (!this.Equals(item.Value) && distance.Length < Constants.REPULSION_RADIUS)
                {
                    theta = Math.Atan2(distance.Y, distance.X);              // Angle of the force direction.
                    forceModule = repulsionConstant / (distance.Length * distance.Length);

                    // Sets the direction of the force using the sign method.
                    force.X = -Math.Sign(distance.X) * Math.Abs(forceModule * Math.Cos(theta));
                    force.Y = -Math.Sign(distance.Y) * Math.Abs(forceModule * Math.Sin(theta));

                    resultantForce += force;
                }
            }

            return resultantForce;
        }
    }
}
