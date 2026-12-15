#nullable enable

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// The four diagnosis states of the fault detection approach of M. P. Cabasino, A. Giua and C. Seatzu,
    /// "Fault detection for discrete event systems using Petri nets with unobservable transitions",
    /// Automatica 46(9):1531-1539, 2010, doi:10.1016/j.automatica.2010.06.013 (Definition 4.1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Given an observed word <c>w</c> (a sequence of observable event labels) and a fault class
    /// <c>T_f^i</c> of unobservable transitions, the diagnoser function
    /// <c>Δ(w, T_f^i) ∈ {0, 1, 2, 3}</c> distinguishes four cases of increasing alarm level.
    /// Let <c>L(w)</c> be the set of all firing sequences whose observable projection is <c>w</c>
    /// (including sequences that continue with unobservable transitions after the last observed event),
    /// and let <c>J(w)</c> be the set of <em>justifications</em> of <c>w</c>, i.e. the unobservable firing
    /// sequences interleaved with <c>w</c> whose firing vector is minimal (Definition 3.4 of the paper).
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="NoFault"/> (0): no sequence in <c>L(w)</c> contains a transition of <c>T_f^i</c>;
    /// the fault cannot have occurred.
    /// </description></item>
    /// <item><description>
    /// <see cref="FaultPossible"/> (1): some sequence in <c>L(w)</c> contains a transition of <c>T_f^i</c>,
    /// but no justification of <c>w</c> does. The fault may have occurred (in an unobservable continuation
    /// of the observed behavior), yet all minimal explanations of the observation are fault free.
    /// </description></item>
    /// <item><description>
    /// <see cref="FaultUncertain"/> (2): some justification of <c>w</c> contains a transition of
    /// <c>T_f^i</c> and some other justification does not. The fault may have occurred, and at least one
    /// minimal explanation of the observation requires it.
    /// </description></item>
    /// <item><description>
    /// <see cref="FaultCertain"/> (3): every sequence in <c>L(w)</c> contains a transition of <c>T_f^i</c>;
    /// the fault must have occurred. Equivalently (Corollary 4.3), every justification contains it.
    /// </description></item>
    /// </list>
    /// <para>
    /// States 1 and 2 both represent uncertainty about whether the fault occurred; they differ in whether
    /// a fault transition appears in at least one minimal justification of the observed word.
    /// </para>
    /// </remarks>
    public enum DiagnosisState
    {
        /// <summary>
        /// Diagnosis state 0: no firing sequence consistent with the observation contains a fault transition
        /// of the class; the fault cannot have occurred.
        /// </summary>
        NoFault = 0,

        /// <summary>
        /// Diagnosis state 1: a fault transition of the class may have fired (in some sequence consistent
        /// with the observation, possibly after the last observed event), but no justification of the
        /// observed word contains a fault transition of the class.
        /// </summary>
        FaultPossible = 1,

        /// <summary>
        /// Diagnosis state 2: a fault transition of the class is contained in some, but not all,
        /// justifications of the observed word.
        /// </summary>
        FaultUncertain = 2,

        /// <summary>
        /// Diagnosis state 3: every firing sequence consistent with the observation contains a fault
        /// transition of the class; the fault must have occurred.
        /// </summary>
        FaultCertain = 3,
    }
}
