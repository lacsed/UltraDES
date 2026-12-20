// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using static System.Math;

namespace UltraDES
{
    /// <summary>
    /// Internal helper implementing a force-directed layout and SVG/LaTeX figure export for
    /// <see cref="DeterministicFiniteAutomaton"/> instances.
    /// </summary>
    internal static class Drawing
    {
        /// <summary>
        /// Rounds both coordinates of <paramref name="v"/> to <see cref="Constants.NUMBER_OF_DIGITS_TO_ROUND"/>
        /// decimal places.
        /// </summary>
        /// <param name="v">The vector whose coordinates are to be rounded.</param>
        /// <returns>
        /// A new <see cref="Vector"/> with rounded <see cref="Vector.X"/> and <see cref="Vector.Y"/> components.
        /// </returns>
        public static Vector RoundVector(Vector v)
        {
            double x = Round(v.X, Constants.NUMBER_OF_DIGITS_TO_ROUND);
            double y = Round(v.Y, Constants.NUMBER_OF_DIGITS_TO_ROUND);
            return new Vector(x, y);
        }

        /// <summary>
        /// Rounds <paramref name="p"/> to the specified number of fractional digits and formats it as an
        /// invariant-culture decimal string using <c>'.'</c> as the decimal separator.
        /// </summary>
        /// <param name="p">The floating-point value to round and format.</param>
        /// <param name="precision">
        /// The number of fractional digits (<c>0</c> to <c>15</c>), or <c>-1</c> (the default) to use
        /// <see cref="Constants.NUMBER_OF_DIGITS_TO_ROUND"/>.
        /// </param>
        /// <returns>The rounded number formatted with a dot decimal separator.</returns>
        /// <exception cref="System.ArgumentOutOfRangeException">
        /// Thrown when <paramref name="precision"/> is negative (other than <c>-1</c>) or greater than <c>15</c>.
        /// </exception>
        public static string round(double p, int precision = -1)
        {
            if (precision == -1) precision = Constants.NUMBER_OF_DIGITS_TO_ROUND;
            return Round(p, precision).ToString(CultureInfo.InvariantCulture).Replace(',', '.');
        }

        // Places the states in the initial configuration, arranged on a circle.
        /// <summary>
        /// Places the initial state at the left of a circle of the given radius and distributes the remaining states evenly along that circle.
        /// </summary>
        /// <param name="statesList">The drawing states, keyed by state name, whose positions are set.</param>
        /// <param name="radius">The radius of the initial circular layout, in drawing units.</param>
        /// <param name="center">The center of the initial circular layout.</param>
        private static void initialConfiguration(Dictionary<string, DrawingState> statesList, double radius, Vector center)
        {
            var angleUnit = (2 * PI) / (statesList.Count());
            var pos = 1;

            foreach (var item in statesList)
            {
                if (item.Value.initialState)
                {
                    item.Value.position = new Vector(center.X - radius, center.Y);
                }
                else
                {
                    var x = center.X - radius * Cos(pos * angleUnit);
                    var y = center.Y - radius * Sin(pos * angleUnit);
                    item.Value.position = new Vector(x, y);
                    ++pos;
                }
            }
        }

        // Computes the signed offset from the inclination angle (in radians) between two states.
        /// <summary>
        /// Computes a signed 2D offset vector perpendicular to a transition direction based on the inclination angle
        /// <paramref name="theta"/> between two states.
        /// </summary>
        /// <param name="offset">The offset magnitude, in drawing units.</param>
        /// <param name="theta">The inclination angle in radians, expected in <c>[0, 2π)</c>.</param>
        /// <returns>
        /// A <see cref="Vector"/> whose X and Y components are each <c>-offset</c>, <c>0</c>, or <c>+offset</c>
        /// depending on the quadrant of <paramref name="theta"/> (with a <c>0.3</c>-radian deadband around cardinal
        /// axes).
        /// </returns>
        public static Vector getOffset(int offset, double theta)
        {
            double xd, yd;
            var margin = 0.3;

            if (theta > margin && theta < PI - margin)
                xd = -offset;
            else if (theta > PI + margin && theta < 2 * PI - margin)
                xd = offset;
            else
                xd = 0;

            if ((theta >= 0 && theta < PI / 2 - margin) || (theta > 3 * PI / 2 + margin && theta < 2 * PI))
                yd = -offset;
            else if (theta > PI / 2 + margin && theta < 3 * PI / 2 - margin)
                yd = offset;
            else
                yd = 0;

            var spacing = new Vector(xd, yd);
            return spacing;

        }

        /// <summary>
        /// Computes the component-wise maximum and minimum coordinates of the state positions.
        /// </summary>
        /// <param name="states">The drawing states whose positions are inspected.</param>
        /// <param name="max">When the method returns, the component-wise maximum of the state positions.</param>
        /// <param name="min">When the method returns, the component-wise minimum of the state positions.</param>
        private static void getMaxAndMin(Dictionary<string, DrawingState> states, out Vector max, out Vector min)
        {
            min = new Vector(10000, 10000);
            max = new Vector();

            foreach (var item in states)
            {
                if (item.Value.position.Y < min.Y) min.Y = item.Value.position.Y;

                if (item.Value.position.X < min.X) min.X = item.Value.position.X;

                if (item.Value.position.Y > max.Y) max.Y = item.Value.position.Y;

                if (item.Value.position.X > max.X) max.X = item.Value.position.X;
            }
        }

        // Generates the drawing file of the automaton.
        /// <summary>
        /// Computes a force-directed layout for automaton <paramref name="G"/>, writes an SVG diagram to
        /// <paramref name="fileName"/>, and optionally opens the resulting file.
        /// </summary>
        /// <param name="G">The deterministic finite automaton to draw. Must not be <c>null</c>.</param>
        /// <param name="fileName">
        /// Output file path; <c>".svg"</c> is appended automatically if not already present. Must not be <c>null</c> or
        /// empty.
        /// </param>
        /// <param name="openAfterFinish">
        /// If <c>true</c> (the default), opens the saved SVG file in the default viewer after
        /// writing completes.
        /// </param>
        /// <exception cref="System.ArgumentNullException">
        /// Thrown when <paramref name="fileName"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="System.ArgumentException">
        /// Thrown when <paramref name="fileName"/> is empty or invalid, or when two distinct states in
        /// <paramref name="G"/> have identical <see cref="object.ToString()"/> representations.
        /// </exception>
        /// <exception cref="IOException">
        /// Thrown if creating or writing the output SVG file fails.
        /// </exception>
        /// <remarks>
        /// Places states on an initial circle (keeping the initial state fixed), annotates uncontrollable event labels
        /// with a trailing apostrophe (<c>'</c>), and runs up to <see cref="Constants.MAX_ITERATIONS"/> iterations of
        /// a spring-embedder (Hooke attraction and Coulomb repulsion) until the largest net force falls within
        /// <see cref="Constants.STOP_CRITERION"/>. Coordinates are then shifted into the positive quadrant with margin
        /// <see cref="Constants.AREA_LIMIT_OFFSET"/> and written via <see cref="FigureStream"/>. Time complexity is
        /// O(I · (|Q|² + |δ|)) and space complexity is O(|Q| + |δ|), where I is at most
        /// <see cref="Constants.MAX_ITERATIONS"/>, |Q| is the state count, and |δ| is the transition count.
        /// </remarks>
        public static void drawSVG(DeterministicFiniteAutomaton G, string fileName, bool openAfterFinish = true)
        {
            var statesList = prepare(G);
            getMaxAndMin(statesList, out var max, out var min);

            foreach (var item in statesList)
            {
                var y = item.Value.position.Y - min.Y + Constants.AREA_LIMIT_OFFSET;
                var x = item.Value.position.X - min.X + Constants.AREA_LIMIT_OFFSET;
                item.Value.position = new Vector(x, y);
            }

            if (!fileName.EndsWith(".svg")) fileName += ".svg";

            var writer = new StreamWriter(fileName);

            // Writes the file header.
            FigureStream.WriteSVGHeader(writer, max.X + Constants.AREA_LIMIT_OFFSET, 
                                      max.Y - min.Y + 2 * Constants.AREA_LIMIT_OFFSET);

            foreach (var item in statesList) FigureStream.drawSVGState(writer, item.Value, Constants.STATE_RADIUS);

            FigureStream.drawFigureSVG(writer, statesList);

            // Writes the end of the file.
            FigureStream.WriteSVGEnd(writer);
            writer.Close();

            if (openAfterFinish) Draw.OpenFile(fileName);
        }

        // Generates the drawing file of the automaton.
        /// <summary>
        /// Computes a force-directed layout for automaton <paramref name="G"/>, writes a LaTeX/TikZ
        /// <c>tikzpicture</c> diagram to <paramref name="fileName"/>, and optionally opens the resulting file.
        /// </summary>
        /// <param name="G">The deterministic finite automaton to draw. Must not be <c>null</c>.</param>
        /// <param name="fileName">
        /// Output file path; <c>".txt"</c> is appended automatically unless it already ends with <c>".txt"</c> or
        /// <c>".tex"</c>. Must not be <c>null</c> or empty.
        /// </param>
        /// <param name="openAfterFinish">
        /// If <c>true</c> (the default), opens the saved file in the default viewer after writing
        /// completes.
        /// </param>
        /// <exception cref="System.ArgumentNullException">
        /// Thrown when <paramref name="fileName"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="System.ArgumentException">
        /// Thrown when <paramref name="fileName"/> is empty or invalid, or when two distinct states in
        /// <paramref name="G"/> have identical <see cref="object.ToString()"/> representations.
        /// </exception>
        /// <exception cref="IOException">
        /// Thrown if creating or writing the output file fails.
        /// </exception>
        /// <remarks>
        /// Runs the same O(I · (|Q|² + |δ|)) force-directed layout as
        /// <see cref="drawSVG(DeterministicFiniteAutomaton, string, bool)"/>, then negates Y coordinates to match
        /// TikZ's upward Y-axis convention before emitting TikZ commands via <see cref="FigureStream"/>.
        /// </remarks>
        public static void drawLatexFigure(DeterministicFiniteAutomaton G, string fileName, bool openAfterFinish = true)
        {
            const string fontSize = "normalsize";
            var statesList = prepare(G);
            getMaxAndMin(statesList, out var max, out var min);

            foreach (var item in statesList)
            {
                var y = item.Value.position.Y - min.Y + Constants.AREA_LIMIT_OFFSET;
                var x = item.Value.position.X - min.X + Constants.AREA_LIMIT_OFFSET;
                item.Value.position = new Vector(x, y);
            }

            if (!fileName.EndsWith(".txt") && !fileName.EndsWith(".tex")) fileName += ".txt";

            var writer = new StreamWriter(fileName);

            // Writes the file header.
            FigureStream.WriteLatexHeader(writer, max.X + Constants.AREA_LIMIT_OFFSET,
                                      max.Y - max.Y + 2 * Constants.AREA_LIMIT_OFFSET);

            // Flips the Y coordinates for drawing in LaTeX.
            foreach (var item in statesList)
            {
                item.Value.position = new Vector(item.Value.position.X, -item.Value.position.Y);
                FigureStream.drawLatexState(writer, item.Value, Constants.STATE_RADIUS, fontSize);
            }

            FigureStream.drawFigureLatex(writer, statesList, fontSize);

            // Writes the end of the file.
            FigureStream.WriteLatexEnd(writer);
            writer.Close();

            if (openAfterFinish) Draw.OpenFile(fileName);
        }

        // Simulates the force dynamics of the system.
        /// <summary>
        /// Builds the drawing states of <paramref name="G"/>, places them on an initial circle, and runs the force-directed layout until it converges or the iteration limit is reached.
        /// </summary>
        /// <param name="G">The deterministic finite automaton whose states are laid out.</param>
        /// <returns>The drawing states of <paramref name="G"/>, keyed by state name, with their final positions.</returns>
        private static Dictionary<string, DrawingState> prepare(DeterministicFiniteAutomaton G)
        {
            var drawingStatesList = new Dictionary<string, DrawingState>();           // States with their drawing coordinates.

            // Creates the list of states with position data for drawing.
            foreach (var item in G.States)
            {
                var state = new DrawingState(item.ToString(), item.Marking) {initialState = item.Equals(G.InitialState)};
                drawingStatesList.Add(item.ToString(), state);
            }

            // Places the states on a circle whose radius and center are computed below.

            var radius = Constants.SPRING_LENGTH * drawingStatesList.Count;
            var center = new Vector(radius + Constants.AREA_LIMIT_OFFSET, radius + Constants.AREA_LIMIT_OFFSET);

            initialConfiguration(drawingStatesList, radius, center);

            // Uses the transition list to record, for each state, its successor states and its predecessor states.

            foreach (var item in G.Transitions)
            {
                if (drawingStatesList.TryGetValue(item.Origin.ToString(), out var state))
                {
                    var transitionName = item.Trigger + ((item.IsControllableTransition) ? "" : "'");
                    state.addDestination(drawingStatesList[item.Destination.ToString()], transitionName);
                }
                if (drawingStatesList.TryGetValue(item.Destination.ToString(), out state))
                    state.addOrigin(drawingStatesList[item.Origin.ToString()]);
            }


            var force = new Vector();
            var biggestForce = new Vector();
           
            for(int j = 0; j < Constants.MAX_ITERATIONS; ++j)
            {
                force.X = 0;
                force.Y = 0;

                foreach (var item in drawingStatesList)
                {
                    var attractionForce = item.Value.attractionForce(Constants.SPRING_CONSTANT, Constants.SPRING_LENGTH);
                    var repulsionForce = item.Value.repulsionForce(Constants.CONSTANT_OF_REPULSION, drawingStatesList);
                    force = attractionForce + repulsionForce;

                    if(force.Length > biggestForce.Length)
                    {
                        biggestForce = force;
                    }

                    // Moves the state to a better position.
                    if (item.Value.initialState) continue;
                    var position = item.Value.position + Constants.DELTA * force;
                    position.X = Max(position.X, Constants.AREA_LIMIT_OFFSET);
                    position.X = Min(position.X, Constants.AREA_LIMIT_OFFSET + 2 * radius);
                    position.Y = Max(position.Y, Constants.AREA_LIMIT_OFFSET);
                    position.Y = Min(position.Y, Constants.AREA_LIMIT_OFFSET + 2 * radius);
                    item.Value.position = position;
                }
                if (biggestForce.Length <= Constants.STOP_CRITERION.Length) break;
            }
            return drawingStatesList;
        }

    }
}
