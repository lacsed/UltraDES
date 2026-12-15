#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.Efa;

public sealed partial class EfaSystem
{
    /// <summary>
    /// Builds an <see cref="EfaSystem"/> from ordinary deterministic automata, converting each plant and
    /// specification with <see cref="DeterministicFiniteAutomaton.ToExtendedFiniteAutomaton(string)"/>.
    /// </summary>
    /// <param name="plants">The plant automata (at least one for synthesis). Must not be <c>null</c>.</param>
    /// <param name="specifications">The specification automata (at least one for synthesis). Must not be <c>null</c>.</param>
    /// <returns>
    /// A new <see cref="EfaSystem"/> whose plants and specifications are variable-free EFA images of the input
    /// automata. EFA names are taken from the automaton names (fallback <c>"G"</c> for plants and <c>"E"</c> for
    /// specifications when a name is empty) and disambiguated with a <c>#suffix</c> so that all names in the
    /// system are unique, as required by <see cref="Validate"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when any element of <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when any input automaton is empty (no initial state).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Lets ordinary DFA models be synthesized with the EFA machinery of Sköldstam, Åkesson and Fabian, "Modeling
    /// of discrete event systems using finite automata with variables", 46th IEEE Conference on Decision and
    /// Control, 2007, pp. 3387–3392, doi:10.1109/CDC.2007.4434894. For DFA-derived systems,
    /// <see cref="FlattenedMonolithicSupervisor(bool, int)"/> is language-equivalent to
    /// <see cref="DeterministicFiniteAutomaton.MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    /// on the same plants and specifications (Ramadge &amp; Wonham, SIAM J. Control Optim. 25(1), 1987,
    /// doi:10.1137/0325013).
    /// </para>
    /// <para>
    /// The EFA well-formedness rules apply when the system is compiled (<see cref="Validate"/>,
    /// <see cref="Flatten(int)"/> or synthesis): events shared by several automata must have identical
    /// controllability, and every specification event must belong to at least one plant alphabet; violations
    /// throw <see cref="ArgumentException"/>.
    /// </para>
    /// </remarks>
    public static EfaSystem FromAutomata(
        IEnumerable<DeterministicFiniteAutomaton> plants,
        IEnumerable<DeterministicFiniteAutomaton> specifications)
    {
        if (plants is null) throw new ArgumentNullException(nameof(plants));
        if (specifications is null) throw new ArgumentNullException(nameof(specifications));

        var usedNames = new HashSet<string>(StringComparer.Ordinal);

        string UniqueName(string? baseName, string fallback)
        {
            var root = string.IsNullOrEmpty(baseName) ? fallback : baseName!;
            var candidate = root;
            var suffix = 1;
            while (!usedNames.Add(candidate))
                candidate = $"{root}#{suffix++}";
            return candidate;
        }

        var system = new EfaSystem();

        foreach (var plant in plants)
        {
            if (plant is null)
                throw new ArgumentException("The plants collection cannot contain null elements.", nameof(plants));
            system.AddPlant(plant.ToExtendedFiniteAutomaton(UniqueName(plant.Name, "G")));
        }

        foreach (var specification in specifications)
        {
            if (specification is null)
                throw new ArgumentException("The specifications collection cannot contain null elements.", nameof(specifications));
            system.AddSpecification(specification.ToExtendedFiniteAutomaton(UniqueName(specification.Name, "E")));
        }

        return system;
    }
}
