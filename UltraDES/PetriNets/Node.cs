// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 04-20-2020

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Abstract base class for nodes in the bipartite graph of a <see cref="PetriNet"/>, namely <see cref="Place"/>
    /// and <see cref="Transition"/>.
    /// </summary>
    /// <remarks>
    /// Each node carries a string identifier (<see cref="ALIAS"/>) used by concrete subclasses for value-based
    /// equality, hashing, and textual rendering.
    /// </remarks>
    public abstract class Node
    {
        /// <summary>
        /// The string identifier (alias) assigned to this Petri net node.
        /// </summary>
        protected readonly string ALIAS;

        /// <summary>
        /// Initializes a new <see cref="Node"/> with the specified string identifier.
        /// </summary>
        /// <param name="alias">The alias identifying this node.</param>
        protected Node(string alias) => ALIAS = alias;
    }
}
