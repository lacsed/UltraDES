#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.PetriNets;

public partial class PetriNet
{
    /// <summary>
    /// Transforms this finite-capacity Petri net into an equivalent unbounded-capacity Petri net by introducing a
    /// complementary place <c>p'</c> for each place <c>p</c> in <paramref name="capacities"/>.
    /// </summary>
    /// <param name="capacities">
    /// The finite capacity <c>K(p)</c> for each capacity-constrained place <c>p</c>. Must not be <c>null</c> and
    /// must not contain <c>null</c> keys.
    /// </param>
    /// <param name="m0">
    /// The finite initial marking of this net. Must not be <c>null</c>, must not contain <c>ω</c> (<c>null</c>),
    /// and must satisfy <c>m0[p] &lt;= capacities[p]</c> for every place <c>p</c> in <paramref name="capacities"/>.
    /// </param>
    /// <param name="m0WithComplements">
    /// Receives the initial marking of the transformed net, which preserves all token counts of <paramref name="m0"/>
    /// and sets <c>M0(p') = K(p) - M0(p)</c> for every complemented place <c>p</c>.
    /// </param>
    /// <returns>
    /// A new <see cref="PetriNet"/> containing all original arcs together with the complementary places
    /// <c>p'</c> (named <c>p.ToString() + "'"</c>) and their dual arcs.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="capacities"/> or <paramref name="m0"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="m0"/> contains an <c>ω</c> (<c>null</c>) entry, when <paramref name="capacities"/>
    /// contains a <c>null</c> key, when <c>m0[p] &gt; K(p)</c> for some place <c>p</c>, or when a generated
    /// complement place name <c>p.ToString() + "'"</c> collides with an existing place in this net.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Implements the complementary-place transformation described in T. Murata, "Petri nets: Properties, analysis
    /// and applications", <em>Proceedings of the IEEE</em>, 77(4):541–580, 1989, §II, doi:10.1109/5.24143, and
    /// J. L. Peterson, <em>Petri Net Theory and the Modeling of Systems</em>, Prentice-Hall, 1981.
    /// </para>
    /// <para>
    /// For each capacity-constrained place <c>p</c> with capacity <c>K(p)</c>, a complementary place <c>p'</c> is
    /// created with initial marking <c>M0(p') = K(p) - M0(p)</c>. For every transition <c>t</c> of the net:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// When the net is pure at <c>(p, t)</c> (at most one of <c>W(p, t)</c> and <c>W(t, p)</c> is non-zero),
    /// <c>W(p', t) = W(t, p)</c> and <c>W(t, p') = W(p, t)</c>.
    /// </description></item>
    /// <item><description>
    /// When <c>(p, t)</c> forms a self-loop (<c>W(p, t) &gt; 0</c> and <c>W(t, p) &gt; 0</c>), the net change
    /// <c>Δ = W(t, p) - W(p, t)</c> is applied to <c>p'</c>: an input arc <c>(p', t, Δ)</c> if <c>Δ &gt; 0</c>,
    /// an output arc <c>(t, p', -Δ)</c> if <c>Δ &lt; 0</c>, or no arc if <c>Δ == 0</c>.
    /// </description></item>
    /// </list>
    /// <para>
    /// This preserves the place invariant <c>M(p) + M(p') = K(p)</c> at every reachable marking and yields the exact
    /// same firing sequences and projected reachable markings as the strict finite-capacity firing rule
    /// (<c>M'(p) &lt;= K(p)</c>). Note that classical complementary-place equivalence in the literature is stated for
    /// pure nets; under the strict firing rule, using the net change <c>Δ</c> on self-loops preserves exact
    /// equivalence, whereas under a weak capacity rule (<c>M(p) + W(t, p) &lt;= K(p)</c>) self-loops must first be
    /// eliminated into a pure net.
    /// </para>
    /// </remarks>
    public PetriNet WithComplementaryPlaces(
        IReadOnlyDictionary<Place, uint> capacities,
        Marking m0,
        out Marking m0WithComplements)
    {
        if (capacities is null) throw new ArgumentNullException(nameof(capacities));
        ExtendedPetriNet.ValidateFiniteMarking(m0, nameof(m0));

        var existingPlaces = new HashSet<Place>(_places);
        var complements = new List<(Place Original, Place Complement, uint Capacity, uint InitialTokens)>(capacities.Count);

        foreach (var kvp in capacities)
        {
            var p = kvp.Key ?? throw new ArgumentException("Capacities dictionary cannot contain a null place key.", nameof(capacities));
            var cap = kvp.Value;
            var tokens = m0[p]!.Value;
            if (tokens > cap)
            {
                throw new ArgumentException(
                    $"Initial marking at place '{p}' ({tokens}) exceeds its capacity ({cap}).",
                    nameof(m0));
            }

            var complement = new Place(p.ToString() + "'");
            if (existingPlaces.Contains(complement))
            {
                throw new ArgumentException(
                    $"Complement place '{complement}' collides with an existing place in the net.",
                    nameof(capacities));
            }

            complements.Add((p, complement, cap, tokens));
        }

        var arcs = new List<(Node x, Node y, uint weight)>();
        foreach (var (x, y) in Arcs)
            arcs.Add((x, y, Weight(x, y)));

        foreach (var (p, complement, _, _) in complements)
        {
            foreach (var t in _transitions)
            {
                var wIn = Input(p, t);
                var wOut = Output(p, t);
                if (wIn == 0u && wOut == 0u) continue;

                var delta = (long)wOut - (long)wIn;
                if (delta > 0)
                    arcs.Add((complement, t, (uint)delta));
                else if (delta < 0)
                    arcs.Add((t, complement, (uint)(-delta)));
            }
        }

        var m0Dic = new Dictionary<Place, uint?>();
        foreach (var (place, val) in m0.Values)
            m0Dic[place] = val;

        foreach (var (_, complement, cap, tokens) in complements)
            m0Dic[complement] = cap - tokens;

        m0WithComplements = new Marking(m0Dic);

        var newName = string.IsNullOrEmpty(Name) ? "Complements" : $"{Name}_complements";
        return new PetriNet(arcs, newName);
    }
}
