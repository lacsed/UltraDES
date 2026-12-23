using System.Collections.Generic;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

public partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Reduces <paramref name="supervisor"/> with respect to <paramref name="plant"/> using a Su-Wonham (2004) control cover.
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
    /// The default is backward propagation with rollback union-find, inspired by Liu, Wu, Zhang, Cai and Cai
    /// (IJC 98(2), 481-491, 2025, doi:10.1080/00207179.2024.2332518), not their FLA pseudocode. Select
    /// <see cref="FastControlCoverAlgorithm.FastLocalizationAlgorithm"/> for corrected Algorithm 1 with
    /// O(|Sigma| n^2) worst-case cover time; repeated rollback can cost O(|Sigma| n^3) by default.
    /// See <see cref="FastSupervisorReductionAlgorithms.ReduceSupervisorFast"/>.
    /// </remarks>
    public static FastSupervisorReductionResult ReduceSupervisorFast(DFA plant, DFA supervisor, FastSupervisorReductionOptions options = null) =>
        FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, supervisor, options);

    /// <summary>
    /// Localises <paramref name="supervisor"/> with respect to <paramref name="plant"/> using the selected control cover,
    /// by default per controllable event as in Cai and Wonham (2010).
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
    /// <remarks>
    /// Standard SCT assumes Sigma_S is a subset of Sigma_G. Supervisor-only events are retained by
    /// one additional controller in AllControllers or folded into the first agent, when present.
    /// See <see cref="FastSupervisorReductionAlgorithms.LocalizeSupervisorFast"/>.
    /// </remarks>
    public static FastSupervisorLocalizationResult LocalizeSupervisorFast(DFA plant, DFA supervisor, FastSupervisorReductionOptions options = null) =>
        FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, supervisor, options);
}
