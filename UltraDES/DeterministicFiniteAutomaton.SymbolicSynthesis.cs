using System;
using System.Collections.Generic;
using UltraDES.Symbolic;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

public sealed partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Synthesizes a monolithic supervisor symbolically using ROBDDs without constructing the explicit
    /// synchronous product, following Thuijsman, Hendriks and Reniers (2024),
    /// "Reducing the computational effort of symbolic supervisor synthesis", DEDS 34:689-732.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The resulting <see cref="SymbolicSupervisor"/> has the exact same closed-loop generated and marked
    /// languages as <see cref="MonolithicSupervisor(IEnumerable{DFA}, IEnumerable{DFA}, bool)"/>
    /// (further constrained by any <see cref="SymbolicSynthesisOptions.StateExclusions"/>).
    /// </para>
    /// <para>
    /// Empty <paramref name="specifications"/> is permitted; in that case only the plants' marking
    /// (when <see cref="SymbolicSynthesisOptions.NonBlocking"/> is <c>true</c>) and any state exclusions
    /// constrain the closed-loop behavior.
    /// </para>
    /// </remarks>
    /// <param name="plants">The plant automata (their synchronous composition forms the plant).</param>
    /// <param name="specifications">The specification automata (may be empty).</param>
    /// <param name="options">
    /// Optional synthesis configuration (variable ordering, edge ordering, nonblocking, state exclusions,
    /// and BDD manager settings). When <c>null</c>, default <see cref="SymbolicSynthesisOptions"/> are used.
    /// </param>
    /// <returns>The synthesized <see cref="SymbolicSupervisor"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>, contains a <c>null</c>
    /// element, or <see cref="SymbolicSynthesisOptions.StateExclusions"/> contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="plants"/> contains no elements.</exception>
    /// <exception cref="ArgumentException">
    /// A state exclusion references an automaton not present in <paramref name="plants"/> or
    /// <paramref name="specifications"/>, or a state not belonging to that automaton.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An option value (such as <see cref="SymbolicSynthesisOptions.InitialNodeCapacity"/>,
    /// <see cref="SymbolicSynthesisOptions.CacheSize"/>, or an enum setting) is out of range.
    /// </exception>
    public static SymbolicSupervisor SymbolicMonolithicSupervisor(
        IEnumerable<DFA> plants,
        IEnumerable<DFA> specifications,
        SymbolicSynthesisOptions options = null)
    {
        if (plants == null)
            throw new ArgumentNullException(nameof(plants));
        if (specifications == null)
            throw new ArgumentNullException(nameof(specifications));

        var plantList = new List<DFA>();
        foreach (var p in plants)
        {
            if (p == null)
                throw new ArgumentNullException(nameof(plants), "Plant collection cannot contain null elements.");
            plantList.Add(p);
        }

        if (plantList.Count == 0)
            throw new InvalidOperationException("Sequence contains no elements.");

        var specList = new List<DFA>();
        foreach (var s in specifications)
        {
            if (s == null)
                throw new ArgumentNullException(nameof(specifications), "Specification collection cannot contain null elements.");
            specList.Add(s);
        }

        options ??= new SymbolicSynthesisOptions();

        return SymbolicSynthesisEngine.Synthesize(plantList.ToArray(), specList.ToArray(), options);
    }
}
