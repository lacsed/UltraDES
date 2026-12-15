#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// A mutable online observer for basis-marking fault diagnosis: it maintains the set <c>M(w)</c> of
    /// (basis marking, j-vector) pairs consistent with the observation accumulated so far, and advances it one
    /// observable event at a time. The on-line step is the recursion of Corollary 3.10 / Algorithm 5.4 of
    /// M. P. Cabasino, A. Giua and C. Seatzu, "Fault detection for discrete event systems using Petri nets
    /// with unobservable transitions", Automatica 46(9):1531-1539, 2010,
    /// doi:10.1016/j.automatica.2010.06.013.
    /// </summary>
    /// <remarks>
    /// Create an instance with <see cref="BasisMarkingDiagnoser.CreateObserver"/>. Observers are independent
    /// of one another and of the diagnoser's batch methods. If an observed event makes the word
    /// non-generatable, the state set becomes empty and stays empty; <see cref="Diagnose"/> then throws
    /// <see cref="InvalidOperationException"/> until <see cref="Reset"/> is called.
    /// </remarks>
    public sealed class BasisMarkingObserver
    {
        private readonly BasisMarkingDiagnoser _diagnoser;
        private readonly List<AbstractEvent> _word = new List<AbstractEvent>();
        private List<(uint[] Marking, int[] JVector)> _states;

        internal BasisMarkingObserver(BasisMarkingDiagnoser diagnoser)
        {
            _diagnoser = diagnoser;
            _states = diagnoser.InitialStates();
        }

        /// <summary>
        /// Gets the current set <c>M(w)</c> of (basis marking, j-vector) pairs consistent with the observed
        /// word, in deterministic order. Empty if the observed word is not generatable.
        /// </summary>
        public IReadOnlyCollection<BasisMarking> States =>
            new ReadOnlyCollection<BasisMarking>(_states.Select(s => _diagnoser.ToBasisMarking(s.Marking, s.JVector)).ToList());

        /// <summary>Gets the observable events accumulated so far, in observation order.</summary>
        public IReadOnlyList<AbstractEvent> ObservedWord => _word.AsReadOnly();

        /// <summary>
        /// Observes one observable event, advances the consistent state set, and returns the updated set.
        /// </summary>
        /// <param name="ev">
        /// The observed event label. Must not be <c>null</c> or <see cref="Epsilon.EpsilonEvent"/>.
        /// </param>
        /// <returns>
        /// The updated set <c>M(w · ev)</c> of (basis marking, j-vector) pairs. Empty if the extended word is
        /// not generatable by the net.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="ev"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="ev"/> is the silent event ε.</exception>
        public IReadOnlyCollection<BasisMarking> Observe(AbstractEvent ev)
        {
            if (ev is null) throw new ArgumentNullException(nameof(ev));
            if (ev.Equals(Epsilon.EpsilonEvent))
                throw new ArgumentException("Only observable events can be observed; ε is silent.", nameof(ev));

            _word.Add(ev);
            _states = _diagnoser.Step(_states, ev);
            return States;
        }

        /// <summary>
        /// Computes the diagnosis state of every fault class for the observation accumulated so far.
        /// </summary>
        /// <returns>
        /// A read-only dictionary mapping each fault class name to its <see cref="DiagnosisState"/>, in
        /// ordinal class-name order.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the accumulated observed word is not generatable by the net (empty state set).
        /// </exception>
        public IReadOnlyDictionary<string, DiagnosisState> Diagnose() => _diagnoser.DiagnoseStates(_states);

        /// <summary>Resets the observer to the initial marking and an empty observation.</summary>
        public void Reset()
        {
            _states = _diagnoser.InitialStates();
            _word.Clear();
        }
    }
}
