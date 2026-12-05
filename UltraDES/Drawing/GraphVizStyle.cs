namespace UltraDES
{
    /// <summary>
    /// The line styles that Graphviz accepts for the <c>style</c> attribute of nodes and edges, used when drawing automata.
    /// </summary>
    /// <remarks>
    /// The member names are the literal Graphviz style keywords (see the Graphviz attribute documentation, "style").
    /// </remarks>
    public enum GraphVizStyle
    {
        /// <summary>Solid line (the Graphviz default).</summary>
        solid,
        /// <summary>Dashed line.</summary>
        dashed,
        /// <summary>Dotted line.</summary>
        dotted,
        /// <summary>Thick (bold) line.</summary>
        bold
    }
}
