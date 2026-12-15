#nullable enable
using System;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Structural classification flags for a <see cref="PetriNet"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Following Murata (1989, §IV-A) and Desel and Esparza (1995), the graph-structural subclasses
    /// <see cref="StateMachine"/>, <see cref="MarkedGraph"/>, <see cref="FreeChoice"/>,
    /// <see cref="ExtendedFreeChoice"/>, and <see cref="AsymmetricChoice"/> are defined only for
    /// <see cref="Ordinary"/> Petri nets (all positive arc weights equal to <c>1</c>). Consequently,
    /// a non-ordinary net never carries any of those five flags, while <see cref="Pure"/>,
    /// <see cref="Conservative"/>, and <see cref="Consistent"/> apply to general weighted nets as well.
    /// </para>
    /// <para>
    /// Among ordinary nets, the classical inclusion hierarchy holds:
    /// <c>StateMachine ⇒ FreeChoice ⇒ ExtendedFreeChoice ⇒ AsymmetricChoice ⇒ Ordinary</c> and
    /// <c>MarkedGraph ⇒ FreeChoice ⇒ ExtendedFreeChoice ⇒ AsymmetricChoice ⇒ Ordinary</c>.
    /// </para>
    /// <para>
    /// References:
    /// T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4), 541-580,
    /// 1989 (§IV-A). doi:10.1109/5.24143;
    /// J. Desel and J. Esparza, <em>Free Choice Petri Nets</em>, Cambridge University Press, 1995.
    /// </para>
    /// </remarks>
    [Flags]
    public enum NetClass
    {
        /// <summary>No structural class flags hold.</summary>
        None = 0,

        /// <summary>All positively weighted arcs have weight equal to <c>1</c>.</summary>
        Ordinary = 1 << 0,

        /// <summary>The net is self-loop free: no pair <c>(p, t)</c> has both <c>Pre(p, t) &gt; 0</c> and <c>Post(p, t) &gt; 0</c>.</summary>
        Pure = 1 << 1,

        /// <summary>An ordinary net in which every transition has exactly one input place and one output place (<c>|•t| = |t•| = 1</c>).</summary>
        StateMachine = 1 << 2,

        /// <summary>An ordinary net in which every place has exactly one input transition and one output transition (<c>|•p| = |p•| = 1</c>).</summary>
        MarkedGraph = 1 << 3,

        /// <summary>An ordinary net in which every branching place <c>p</c> (<c>|p•| &gt; 1</c>) satisfies <c>•(p•) = {p}</c>.</summary>
        FreeChoice = 1 << 4,

        /// <summary>An ordinary net in which <c>p1• ∩ p2• ≠ ∅ ⇒ p1• = p2•</c> for all places <c>p1, p2</c>.</summary>
        ExtendedFreeChoice = 1 << 5,

        /// <summary>An ordinary net in which <c>p1• ∩ p2• ≠ ∅ ⇒ p1• ⊆ p2•</c> or <c>p2• ⊆ p1•</c> for all places <c>p1, p2</c>.</summary>
        AsymmetricChoice = 1 << 6,

        /// <summary>There exists a strictly positive place weight vector <c>y &gt; 0</c> with <c>y^T · C = 0</c>.</summary>
        Conservative = 1 << 7,

        /// <summary>There exists a strictly positive firing-count vector <c>x &gt; 0</c> with <c>C · x = 0</c>.</summary>
        Consistent = 1 << 8
    }
}
