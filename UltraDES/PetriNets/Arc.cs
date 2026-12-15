using System;
using System.Collections.Generic;
using System.Text;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents a directed, weighted arc connecting two nodes in a <see cref="PetriNet"/>.
    /// </summary>
    /// <remarks>
    /// In a valid Petri net, one endpoint is a <see cref="Place"/> and the other is a <see cref="Transition"/>.
    /// This type does not validate the bipartite constraint at construction; validation is performed when building a
    /// <see cref="PetriNet"/>.
    /// </remarks>
    public partial class Arc
    {
        /// <summary>
        /// Initializes a new directed <see cref="Arc"/> from <paramref name="n1"/> to <paramref name="n2"/> with the
        /// specified weight.
        /// </summary>
        /// <param name="n1">The source node of the arc (a <see cref="Place"/> or a <see cref="Transition"/>).</param>
        /// <param name="n2">The destination node of the arc (the complementary node kind in a valid Petri net).</param>
        /// <param name="weight">
        /// The arc multiplicity (number of tokens consumed or produced when the incident transition fires). Defaults
        /// to <c>1</c>.
        /// </param>
        public Arc(Node n1, Node n2, uint weight = 1)
        {
            N1 = n1;
            N2 = n2;
            Weight = weight;
        }

        /// <summary>
        /// Gets the source node of this arc.
        /// </summary>
        /// <value>The originating <see cref="Node"/>.</value>
        public Node N1 { get; }
        /// <summary>
        /// Gets the destination node of this arc.
        /// </summary>
        /// <value>The target <see cref="Node"/>.</value>
        public Node N2 { get; }
        /// <summary>
        /// Gets the multiplicity (token weight) of this arc.
        /// </summary>
        /// <value>A non-negative integer weight.</value>
        public uint Weight { get; }

        /// <summary>
        /// Implicitly converts an <see cref="Arc"/> into a 3-tuple of its source node, destination node, and weight.
        /// </summary>
        /// <param name="t">The arc to convert. Must not be <c>null</c>.</param>
        /// <returns>A tuple <c>(t.N1, t.N2, t.Weight)</c>.</returns>
        public static implicit operator (Node n1, Node n2, uint weight)(Arc t) => (t.N1, t.N2, t.Weight);

        /// <summary>
        /// Deconstructs this arc into its source node, destination node, and weight.
        /// </summary>
        /// <param name="n1">When this method returns, contains <see cref="N1"/>.</param>
        /// <param name="n2">When this method returns, contains <see cref="N2"/>.</param>
        /// <param name="weight">When this method returns, contains <see cref="Weight"/>.</param>
        public void Deconstruct(out Node n1, out Node n2, out uint weight)
        {
            n1 = N1;
            n2 = N2;
            weight = Weight;
        }
    }
}
