// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020

namespace UltraDES
{
    /// <summary>
    /// Holds global layout and rendering parameters used by the force-directed SVG and LaTeX/TikZ automaton drawing
    /// routines.
    /// </summary>
    /// <remarks>
    /// All fields are mutable static settings; changing them affects subsequent layout and rendering operations
    /// process-wide and is not thread-safe.
    /// </remarks>
    public static class Constants
    {
        /// <summary>
        /// Default number of decimal places used when rounding coordinates and angles for SVG and LaTeX output
        /// (defaults to <c>2</c>).
        /// </summary>
        public static int NUMBER_OF_DIGITS_TO_ROUND = 2;      
        /// <summary>
        /// Radius, in drawing units, of each drawn state circle (defaults to <c>25</c>).
        /// </summary>
        public static int STATE_RADIUS = 25;
        /// <summary>
        /// Hooke's-law spring stiffness constant controlling attractive forces between connected states during
        /// force-directed layout (defaults to <c>0.02893</c>).
        /// </summary>
        public static double SPRING_CONSTANT = 0.02893;//0.00063;
        /// <summary>
        /// Rest (natural) spring length between connected states, also used to scale the initial circular layout
        /// radius (defaults to <c>7 * STATE_RADIUS</c>).
        /// </summary>
        public static double SPRING_LENGTH = 7 * STATE_RADIUS;
        /// <summary>
        /// Coulomb-like repulsion constant governing pairwise repulsive forces between states during force-directed
        /// layout (defaults to <c>220 * STATE_RADIUS</c>).
        /// </summary>
        public static double CONSTANT_OF_REPULSION = 220 * STATE_RADIUS; // Original value: 5000.
        /// <summary>
        /// Maximum distance threshold within which pairwise repulsive forces between states are evaluated
        /// (defaults to <c>60000 * STATE_RADIUS</c>).
        /// </summary>
        public static double REPULSION_RADIUS = 60000 * STATE_RADIUS;

        /// <summary>
        /// Margin padding, in drawing units, added around the bounding box of states to keep circles and labels inside
        /// the canvas (defaults to <c>100</c>).
        /// </summary>
        public static int AREA_LIMIT_OFFSET = 100;    // Margin that guarantees drawing area.
        /// <summary>
        /// Step-size factor multiplying each state's net force vector to compute its displacement per layout iteration
        /// (defaults to <c>5</c>).
        /// </summary>
        public static double DELTA = 5;           // Displacement rate of the state (replaces PARAMETRODESLOCAMENTO).

        /// <summary>
        /// Maximum number of iterations executed by the force-directed layout simulation before terminating
        /// (defaults to <c>100</c>).
        /// </summary>
        public static int MAX_ITERATIONS = 100;   // Maximum number of iterations.

        /// <summary>
        /// Threshold <see cref="Vector"/> whose Euclidean norm (<see cref="Vector.Length"/>) defines the maximum
        /// residual force below which the force-directed layout stops early (defaults to <c>(0.01, 0.01)</c>).
        /// </summary>
        public static Vector STOP_CRITERION = new Vector(0.01, 0.01); // Magnitude of the resultant force at which the layout stops.

        /// <summary>
        /// Perpendicular separation distance, in drawing units, used to offset parallel or bidirectional transitions
        /// from the center-to-center line between two states (defaults to <c>8</c>).
        /// </summary>
        public static int TRANSITION_OFFSET = 8; // Sets the distance between two transitions.
        /// <summary>
        /// Perpendicular clearance, in drawing units, between a transition line or curve and its event label
        /// (defaults to <c>TRANSITION_OFFSET + 2</c>).
        /// </summary>
        public static int TEXT_OFFSET = TRANSITION_OFFSET+2; // Sets the distance between the text (transition name) and the arrow.
        /// <summary>
        /// Extra gap, in drawing units, between a state circle's boundary and the start or end point of an incident
        /// transition arrow (defaults to <c>0</c>).
        /// </summary>
        public static int DISTANCE = 00; // Distance from the border of the state to the start or end of the arrow.
    }
}
