using System.Collections.Generic;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

public partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Reduces <paramref name="supervisor"/> with respect to <paramref name="plant"/> using the pair-memoized O(n^2)
    /// control-cover algorithm of Liu, Wu, Zhang, Cai and Cai (International Journal of Control 98(2), 2025).
    /// </summary>
    /// <param name="plant">The plant automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="supervisor">The supervisor automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="options">Optional settings. When <c>null</c>, defaults are used.</param>
    /// <returns>
    /// A <see cref="FastSupervisorReductionResult"/> containing the reduced supervisor, which is closed-loop
    /// equivalent to <paramref name="supervisor"/>, and statistics such as the number of mergeability queries and
    /// non-mergeable cache hits.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="plant"/> or <paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="System.InvalidOperationException"><paramref name="plant"/> or <paramref name="supervisor"/> is empty.</exception>
    /// <remarks>
    /// Unlike <see cref="ReduceSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, long)"/>, whose
    /// signature and behaviour are unchanged, this method never repeats a control-consistency test: confirmed
    /// non-mergeable class pairs are stored in a table and propagated backwards through predecessor classes.
    /// See <see cref="FastSupervisorReductionAlgorithms.ReduceSupervisorFast"/>.
    /// </remarks>
    public static FastSupervisorReductionResult ReduceSupervisorFast(DFA plant, DFA supervisor, FastSupervisorReductionOptions options = null) =>
        FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, supervisor, options);

    /// <summary>
    /// Localises <paramref name="supervisor"/> with respect to <paramref name="plant"/> using the pair-memoized O(n^2)
    /// control-cover algorithm, producing one controller per controllable event by default (Cai and Wonham, 2010,
    /// accelerated by Liu, Wu, Zhang, Cai and Cai, 2025).
    /// </summary>
    /// <param name="plant">The global plant automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="supervisor">The supervisor automaton. Must not be <c>null</c> or empty.</param>
    /// <param name="options">
    /// Optional settings. Set <see cref="FastSupervisorReductionOptions.LocalizeByEvent"/> to <c>false</c> and supply
    /// <see cref="FastSupervisorReductionOptions.Agents"/> to obtain one localised supervisor per agent, as in
    /// <see cref="LocalizeSupervisor"/>.
    /// </param>
    /// <returns>
    /// A <see cref="FastSupervisorLocalizationResult"/> whose controllers, composed with <paramref name="plant"/>,
    /// reproduce the closed-loop behaviour of <paramref name="supervisor"/>.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="plant"/> or <paramref name="supervisor"/> is <c>null</c>.</exception>
    /// <exception cref="System.ArgumentException">Per-agent localisation was requested without agents, or a target event is invalid.</exception>
    /// <exception cref="System.InvalidOperationException"><paramref name="plant"/> or <paramref name="supervisor"/> is empty.</exception>
    /// <remarks>See <see cref="FastSupervisorReductionAlgorithms.LocalizeSupervisorFast"/>.</remarks>
    public static FastSupervisorLocalizationResult LocalizeSupervisorFast(DFA plant, DFA supervisor, FastSupervisorReductionOptions options = null) =>
        FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, supervisor, options);
}
