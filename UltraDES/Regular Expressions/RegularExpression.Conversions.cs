#nullable enable
using System;

namespace UltraDES;

public abstract partial class RegularExpression
{
    /// <summary>
    /// Converts this regular expression into an equivalent <see cref="DeterministicFiniteAutomaton"/> whose
    /// marked language equals the language denoted by this expression.
    /// </summary>
    /// <returns>
    /// The same result as <see cref="ToDFA"/>: a newly constructed
    /// <see cref="DeterministicFiniteAutomaton"/> named after <see cref="ToString()"/>.
    /// </returns>
    /// <remarks>
    /// Method alias of the <see cref="ToDFA"/> property, provided for a uniform <c>ToX()</c> conversion API.
    /// Builds the Thompson-style epsilon-NFA fragment and applies subset construction with epsilon-closure;
    /// calls are serialized by an internal static lock and results are not cached. References: K. Thompson,
    /// "Programming Techniques: Regular expression search algorithm", Communications of the ACM 11(6), 419–422,
    /// 1968, doi:10.1145/363347.363387; J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata
    /// Theory, Languages, and Computation", 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
    /// </remarks>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton() => ToDFA;

    /// <summary>
    /// Builds a <see cref="RegularExpression"/> denoting the marked language of a deterministic finite automaton.
    /// </summary>
    /// <param name="dfa">The automaton. Must not be <c>null</c>.</param>
    /// <returns>
    /// The same result as <c>dfa.ToRegularExpression</c>: a simplified <see cref="RegularExpression"/> accepting
    /// exactly the marked language <c>Lm(dfa)</c> (or <see cref="Symbol.Empty"/> when <paramref name="dfa"/> is
    /// empty).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dfa"/> is <c>null</c>.</exception>
    /// <remarks>
    /// Static factory alias of <see cref="DeterministicFiniteAutomaton.ToRegularExpression"/>, provided for a
    /// uniform <c>X.FromY(...)</c> conversion API. Performs Arden's-rule state elimination in O(|Q|^3)
    /// expression-combination steps (intermediate expressions may grow exponentially). Note the side effect of
    /// the underlying property: a multi-component <paramref name="dfa"/> is flattened in place. Reference:
    /// J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and Computation",
    /// 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
    /// </remarks>
    public static RegularExpression FromAutomaton(DeterministicFiniteAutomaton dfa)
    {
        if (dfa is null) throw new ArgumentNullException(nameof(dfa));
        return dfa.ToRegularExpression;
    }
}
