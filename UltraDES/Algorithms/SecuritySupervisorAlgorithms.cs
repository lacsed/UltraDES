using System;
using System.Collections.Generic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Specifies Man-in-the-Middle (MITM) attacker capabilities on sensor and actuator channels for NA-Security analysis
/// and security supervisor synthesis.
/// </summary>
/// <remarks>
/// Related work on security supervisors: P. M. Lima, M. V. S. Alves, L. K. Carvalho and M. V. Moreira,
/// "Security of Cyber-Physical Systems: Design of a Security Supervisor to Thwart Attacks",
/// IEEE Transactions on Automation Science and Engineering 19(3), 2030-2041, 2022.
/// doi:10.1109/TASE.2021.3076697.
/// </remarks>
public sealed class MitmAttackCapabilities
{
    /// <summary>
    /// Initializes a new <see cref="MitmAttackCapabilities"/> instance.
    /// </summary>
    /// <param name="unobservableEvents">Events unobservable to the supervisor, or <c>null</c> if all events are observable.</param>
    /// <param name="vulnerableActuatorEnablement">Controllable events that a MITM attacker can forcibly enable, or <c>null</c> for none.</param>
    /// <param name="vulnerableActuatorDisablement">Controllable events that a MITM attacker can forcibly disable, or <c>null</c> for none.</param>
    /// <param name="vulnerableSensorErasure">Observable events whose sensor readings a MITM attacker can erase, or <c>null</c> for none.</param>
    /// <param name="vulnerableSensorInsertion">Observable events whose sensor readings a MITM attacker can insert, or <c>null</c> for none.</param>
    /// <param name="vulnerableSensorReplacements">Mapping from real observable events to replacement observations a MITM attacker can substitute, or <c>null</c> for none.</param>
    /// <exception cref="ArgumentException">Thrown when any collection contains <c>null</c> or <see cref="Epsilon"/>.</exception>
    public MitmAttackCapabilities(
        IEnumerable<AbstractEvent> unobservableEvents = null,
        IEnumerable<AbstractEvent> vulnerableActuatorEnablement = null,
        IEnumerable<AbstractEvent> vulnerableActuatorDisablement = null,
        IEnumerable<AbstractEvent> vulnerableSensorErasure = null,
        IEnumerable<AbstractEvent> vulnerableSensorInsertion = null,
        IDictionary<AbstractEvent, IEnumerable<AbstractEvent>> vulnerableSensorReplacements = null)
    {
        UnobservableEvents = CyberAttackInternalHelpers.ToReadOnlyEventSet(unobservableEvents, nameof(unobservableEvents));
        VulnerableActuatorEnablement = CyberAttackInternalHelpers.ToReadOnlyEventSet(vulnerableActuatorEnablement, nameof(vulnerableActuatorEnablement));
        VulnerableActuatorDisablement = CyberAttackInternalHelpers.ToReadOnlyEventSet(vulnerableActuatorDisablement, nameof(vulnerableActuatorDisablement));
        VulnerableSensorErasure = CyberAttackInternalHelpers.ToReadOnlyEventSet(vulnerableSensorErasure, nameof(vulnerableSensorErasure));
        VulnerableSensorInsertion = CyberAttackInternalHelpers.ToReadOnlyEventSet(vulnerableSensorInsertion, nameof(vulnerableSensorInsertion));
        VulnerableSensorReplacements = CyberAttackInternalHelpers.ToReadOnlyReplacementMap(vulnerableSensorReplacements, nameof(vulnerableSensorReplacements));
    }

    /// <summary>Gets the set of events unobservable to the supervisor.</summary>
    public IReadOnlyCollection<AbstractEvent> UnobservableEvents { get; }

    /// <summary>Gets the controllable events vulnerable to MITM actuator enablement attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> VulnerableActuatorEnablement { get; }

    /// <summary>Gets the controllable events vulnerable to MITM actuator disablement attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> VulnerableActuatorDisablement { get; }

    /// <summary>Gets the observable events vulnerable to MITM sensor erasure attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> VulnerableSensorErasure { get; }

    /// <summary>Gets the observable events vulnerable to MITM sensor insertion attacks.</summary>
    public IReadOnlyCollection<AbstractEvent> VulnerableSensorInsertion { get; }

    /// <summary>Gets the mapping from observable events to fabricated replacement observations.</summary>
    public IReadOnlyDictionary<AbstractEvent, IReadOnlyCollection<AbstractEvent>> VulnerableSensorReplacements { get; }
}

/// <summary>
/// Reports the outcome of an NA-Security verification check against MITM attacks.
/// </summary>
public sealed class NaSecurityResult
{
    internal NaSecurityResult(
        bool isNaSecure,
        IReadOnlyList<CyberAttackStep> counterexampleTrace,
        AbstractState reachedUnsafeState,
        int exploredStates)
    {
        IsNaSecure = isNaSecure;
        CounterexampleTrace = counterexampleTrace;
        ReachedUnsafeState = reachedUnsafeState;
        ExploredStates = exploredStates;
    }

    /// <summary>
    /// Gets a value indicating whether the supervised system is NA-secure (no stealthy MITM attack can reach an unsafe state).
    /// </summary>
    public bool IsNaSecure { get; }

    /// <summary>
    /// Gets a concrete stealthy MITM attack trace reaching an unsafe state when <see cref="IsNaSecure"/> is <c>false</c>;
    /// otherwise an empty list.
    /// </summary>
    public IReadOnlyList<CyberAttackStep> CounterexampleTrace { get; }

    /// <summary>Gets the unsafe plant state reached by <see cref="CounterexampleTrace"/>, or <c>null</c> when secure.</summary>
    public AbstractState ReachedUnsafeState { get; }

    /// <summary>Gets the number of product states explored during verification.</summary>
    public int ExploredStates { get; }
}

/// <summary>
/// Reports the outcome of synthesizing a Security Supervisor against MITM attacks.
/// </summary>
public sealed class SecuritySupervisorSynthesisResult
{
    internal SecuritySupervisorSynthesisResult(
        bool success,
        DFA securitySupervisor,
        int exploredBeliefStates,
        int winningBeliefStates,
        string message)
    {
        Success = success;
        SecuritySupervisor = securitySupervisor;
        ExploredBeliefStates = exploredBeliefStates;
        WinningBeliefStates = winningBeliefStates;
        Message = message;
    }

    /// <summary>Gets a value indicating whether the search found a security supervisor.</summary>
    public bool Success { get; }

    /// <summary>Gets the synthesized security supervisor automaton, or <c>null</c> if synthesis failed.</summary>
    public DFA SecuritySupervisor { get; }

    /// <summary>Gets the total number of reachable belief states explored in the safety game.</summary>
    public int ExploredBeliefStates { get; }

    /// <summary>Gets the number of winning belief states retained after fixed-point pruning.</summary>
    public int WinningBeliefStates { get; }

    /// <summary>Gets a human-readable diagnostic summary of the synthesis outcome.</summary>
    public string Message { get; }
}

/// <summary>
/// Implements NA-Security verification and Security Supervisor synthesis against Man-in-the-Middle (MITM)
/// sensor and actuator attacks.
/// </summary>
/// <remarks>
/// Background on security supervisors (not an algorithm attribution): P. M. Lima, M. V. S. Alves, L. K. Carvalho and M. V. Moreira,
/// "Security of Cyber-Physical Systems: Design of a Security Supervisor to Thwart Attacks",
/// IEEE Transactions on Automation Science and Engineering 19(3), 2030-2041, 2022.
/// doi:10.1109/TASE.2021.3076697.
/// </remarks>
public static class SecuritySupervisorAlgorithms
{
    /// <summary>
    /// Verifies whether the supervised system <c>(plant, supervisor)</c> is NA-secure with respect to the given
    /// unsafe states and MITM attacker capabilities.
    /// </summary>
    /// <param name="plant">The uncontrolled plant automaton <c>G</c>.</param>
    /// <param name="supervisor">The supervisor automaton <c>S</c> to verify.</param>
    /// <param name="unsafeStates">The set of unsafe plant states <c>Q_unsafe</c>.</param>
    /// <param name="capabilities">The MITM attacker's sensor and actuator capabilities.</param>
    /// <returns>
    /// An <see cref="NaSecurityResult"/> indicating whether the system is NA-secure and, if not,
    /// a concrete stealthy MITM attack counterexample reaching an unsafe state.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when any required argument is <c>null</c>.</exception>
    public static NaSecurityResult IsNaSecure(
        this DFA plant,
        DFA supervisor,
        IEnumerable<AbstractState> unsafeStates,
        MitmAttackCapabilities capabilities)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (supervisor == null) throw new ArgumentNullException(nameof(supervisor));
        if (unsafeStates == null) throw new ArgumentNullException(nameof(unsafeStates));
        if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));

        var stealthCaps = ToStealthyCapabilities(capabilities);
        var synth = StealthyAttackSynthesisAlgorithms.SynthesizeStealthyAttack(
            plant,
            supervisor,
            unsafeStates,
            stealthCaps,
            StealthyAttackMode.Possibilistic);

        return new NaSecurityResult(
            isNaSecure: !synth.AttackExists,
            counterexampleTrace: synth.WitnessTrace,
            reachedUnsafeState: synth.ReachedUnsafeState,
            exploredStates: synth.ArenaStates);
    }

    /// <summary>
    /// Searches for a security supervisor that prevents stealthy MITM attacks from reaching <paramref name="unsafeStates"/>.
    /// </summary>
    /// <param name="plant">The uncontrolled plant automaton <c>G</c>.</param>
    /// <param name="unsafeStates">The set of unsafe plant states <c>Q_unsafe</c>.</param>
    /// <param name="capabilities">The MITM attacker's sensor and actuator capabilities.</param>
    /// <param name="nominalSupervisor">
    /// Optional nominal supervisor or specification automaton whose control restrictions are respected alongside
    /// MITM safety, or <c>null</c> to synthesize directly over <paramref name="plant"/>.
    /// </param>
    /// <param name="maxBeliefStates">Maximum number of belief states to explore before aborting (default 50,000).</param>
    /// <returns>A <see cref="SecuritySupervisorSynthesisResult"/> containing the synthesized supervisor on success.</returns>
    /// <remarks>
    /// Uses the resilient belief-state search. With more than six active optional controllable events at a
    /// belief state it tries only a heuristic subset of decisions, so failure need not mean nonexistence.
    /// Successful results passed randomized safety checks, but safety does not imply preservation of the
    /// nominal closed-loop language or maximal permissiveness. For example, with unobservable d in the
    /// Lima, Carvalho and Moreira example (IFAC-PapersOnLine 51(7), 179–185, 2018, Examples 5–6), this
    /// search disables b after a even though a safe supervisor can retain that nominal continuation.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plant"/>, <paramref name="unsafeStates"/>, or <paramref name="capabilities"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxBeliefStates"/> is not positive.</exception>
    public static SecuritySupervisorSynthesisResult SynthesizeSecuritySupervisor(
        this DFA plant,
        IEnumerable<AbstractState> unsafeStates,
        MitmAttackCapabilities capabilities,
        DFA nominalSupervisor = null,
        int maxBeliefStates = 50000)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (unsafeStates == null) throw new ArgumentNullException(nameof(unsafeStates));
        if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));
        if (maxBeliefStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxBeliefStates), "Must be positive.");

        var stealthCaps = ToStealthyCapabilities(capabilities);
        var res = StealthyAttackSynthesisAlgorithms.SynthesizeAttackResilientSupervisorCore(
            plant,
            unsafeStates,
            stealthCaps,
            nominalSupervisor,
            maxBeliefStates,
            $"SecuritySupervisor({plant.Name})");

        return new SecuritySupervisorSynthesisResult(
            res.Success,
            res.ResilientSupervisor,
            res.ExploredBeliefStates,
            res.WinningBeliefStates,
            res.Message);
    }

    internal static StealthyAttackCapabilities ToStealthyCapabilities(MitmAttackCapabilities cap) =>
        new StealthyAttackCapabilities(cap);
}
