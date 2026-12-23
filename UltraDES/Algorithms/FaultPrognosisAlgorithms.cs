using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Represents the online fault prediction status assigned to a predictor state or observation trace.
/// </summary>
public enum FaultPredictionStatus
{
    /// <summary>
    /// At least one non-indicator fault-free state remains consistent with the observation,
    /// so a fault is not yet guaranteed to occur.
    /// </summary>
    Safe = 0,

    /// <summary>
    /// Every fault-free state consistent with the observation is an indicator state (a fault is
    /// inevitable within a bounded number of steps), while at least one fault-free state remains possible.
    /// </summary>
    FaultPredicted = 1,

    /// <summary>
    /// Every state consistent with the observation has already experienced a fault event.
    /// </summary>
    FaultOccurred = 2
}

/// <summary>
/// Selects the verification algorithm used for predictability and copredictability checks.
/// </summary>
public enum PrognosisVerificationMethod
{
    /// <summary>
    /// Polynomial-time verifier automaton operating over the non-faulty plant and non-indicator twins.
    /// </summary>
    Verifier = 0,

    /// <summary>
    /// Predictor/observer-based test automaton construction that tracks online prediction decisions directly.
    /// </summary>
    TestAutomaton = 1
}

/// <summary>
/// Partition of the fault-free reachable states of a plant into boundary, indicator, and non-indicator sets.
/// </summary>
/// <remarks>
/// Following Genc and Lafortune (2009) and Barcelos and Basilio (2023), a fault-free state is a
/// <em>boundary state</em> if a fault event is immediately enabled from it, a <em>non-indicator state</em>
/// if it can avoid faults indefinitely (by reaching a fault-free cycle or a fault-free deadlock of the plant),
/// and an <em>indicator state</em> otherwise (every continuation inevitably reaches a fault within bounded steps).
/// </remarks>
public sealed class PrognosisStateClassification
{
    internal PrognosisStateClassification(
        IReadOnlyCollection<AbstractState> nonFaultyStates,
        IReadOnlyCollection<AbstractState> boundaryStates,
        IReadOnlyCollection<AbstractState> indicatorStates,
        IReadOnlyCollection<AbstractState> nonIndicatorStates)
    {
        NonFaultyStates = nonFaultyStates;
        BoundaryStates = boundaryStates;
        IndicatorStates = indicatorStates;
        NonIndicatorStates = nonIndicatorStates;
    }

    /// <summary>
    /// Gets all states reachable from the initial state without executing any fault event.
    /// </summary>
    /// <value>The non-faulty reachable state set <c>X_N</c>.</value>
    public IReadOnlyCollection<AbstractState> NonFaultyStates { get; }

    /// <summary>
    /// Gets the non-faulty reachable states from which at least one fault event is enabled in the plant.
    /// </summary>
    /// <value>The boundary state set <c>X_B</c>.</value>
    public IReadOnlyCollection<AbstractState> BoundaryStates { get; }

    /// <summary>
    /// Gets the non-faulty reachable states from which a fault occurrence is inevitable within bounded steps.
    /// </summary>
    /// <value>The indicator state set <c>X_I</c>.</value>
    public IReadOnlyCollection<AbstractState> IndicatorStates { get; }

    /// <summary>
    /// Gets the non-faulty reachable states from which a fault-free infinite continuation (or fault-free deadlock) exists.
    /// </summary>
    /// <value>The non-indicator state set <c>X_NI</c>.</value>
    public IReadOnlyCollection<AbstractState> NonIndicatorStates { get; }
}

/// <summary>
/// Online deterministic fault predictor mapping observed event sequences to prediction decisions.
/// </summary>
public sealed class FaultPredictor
{
    private readonly HashSet<AbstractEvent> _observableEvents;
    private readonly Dictionary<(AbstractState State, AbstractEvent Event), AbstractState> _transitionMap;

    internal FaultPredictor(
        DFA automaton,
        HashSet<AbstractEvent> observableEvents,
        Dictionary<AbstractState, FaultPredictionStatus> stateStatuses)
    {
        Automaton = automaton;
        _observableEvents = observableEvents;
        StateStatuses = stateStatuses;
        _transitionMap = new Dictionary<(AbstractState, AbstractEvent), AbstractState>();
        foreach (var t in automaton.Transitions)
            _transitionMap[(t.Origin, t.Trigger)] = t.Destination;
    }

    /// <summary>
    /// Gets the deterministic predictor automaton defined over the observable alphabet.
    /// </summary>
    /// <value>The online predictor DFA.</value>
    public DFA Automaton { get; }

    /// <summary>
    /// Gets the observable events tracked by this predictor.
    /// </summary>
    /// <value>The observable alphabet <c>Sigma_o</c>.</value>
    public IReadOnlyCollection<AbstractEvent> ObservableEvents => _observableEvents;

    /// <summary>
    /// Gets the prediction status assigned to each state of <see cref="Automaton"/>.
    /// </summary>
    /// <value>A read-only mapping from predictor states to <see cref="FaultPredictionStatus"/>.</value>
    public IReadOnlyDictionary<AbstractState, FaultPredictionStatus> StateStatuses { get; }

    /// <summary>
    /// Returns the prediction status of the specified predictor state.
    /// </summary>
    /// <param name="state">A state belonging to <see cref="Automaton"/>.</param>
    /// <returns>The <see cref="FaultPredictionStatus"/> associated with <paramref name="state"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <c>null</c>.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="state"/> is not a state of <see cref="Automaton"/>.</exception>
    public FaultPredictionStatus GetStatus(AbstractState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        return StateStatuses[state];
    }

    /// <summary>
    /// Simulates the predictor on a system event trace (automatically projecting out unobservable events).
    /// </summary>
    /// <param name="trace">Sequence of system events (observable and/or unobservable).</param>
    /// <param name="reachedState">The predictor state reached after processing the observable projection of <paramref name="trace"/>.</param>
    /// <returns>The <see cref="FaultPredictionStatus"/> at <paramref name="reachedState"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="trace"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">An observable event in <paramref name="trace"/> is not defined from the current predictor state.</exception>
    public FaultPredictionStatus Evaluate(IEnumerable<AbstractEvent> trace, out AbstractState reachedState)
    {
        if (trace == null) throw new ArgumentNullException(nameof(trace));
        if (Automaton.Size == 0)
            throw new InvalidOperationException("The predictor automaton is empty.");

        var current = Automaton.InitialState;
        foreach (var e in trace)
        {
            if (e == null) throw new ArgumentException("Trace cannot contain null events.", nameof(trace));
            if (!_observableEvents.Contains(e)) continue;
            if (!_transitionMap.TryGetValue((current, e), out var next))
                throw new InvalidOperationException($"Observable event '{e}' is not feasible from predictor state '{current}'.");
            current = next;
        }

        reachedState = current;
        return StateStatuses[current];
    }
}

/// <summary>
/// Result of evaluating a system trace across decentralized local predictors using disjunctive fusion.
/// </summary>
public sealed class DisjunctiveFaultPredictionResult
{
    internal DisjunctiveFaultPredictionResult(
        FaultPredictionStatus decision,
        IReadOnlyList<FaultPredictionStatus> siteStatuses,
        IReadOnlyList<int> predictingSites)
    {
        Decision = decision;
        SiteStatuses = siteStatuses;
        PredictingSites = predictingSites;
    }

    /// <summary>
    /// Gets the fused disjunctive decision across all observation sites.
    /// </summary>
    /// <value>
    /// <see cref="FaultPredictionStatus.FaultOccurred"/> if any site detects that the fault occurred;
    /// otherwise <see cref="FaultPredictionStatus.FaultPredicted"/> if at least one site predicts the fault;
    /// otherwise <see cref="FaultPredictionStatus.Safe"/>.
    /// </value>
    public FaultPredictionStatus Decision { get; }

    /// <summary>
    /// Gets the individual prediction status reported by each local site in index order.
    /// </summary>
    /// <value>Per-site <see cref="FaultPredictionStatus"/> values.</value>
    public IReadOnlyList<FaultPredictionStatus> SiteStatuses { get; }

    /// <summary>
    /// Gets the zero-based indices of all sites that have predicted or detected the fault.
    /// </summary>
    /// <value>Indices of sites reporting <see cref="FaultPredictionStatus.FaultPredicted"/> or <see cref="FaultPredictionStatus.FaultOccurred"/>.</value>
    public IReadOnlyList<int> PredictingSites { get; }
}

/// <summary>
/// Decentralized disjunctive fault predictor combining multiple local site predictors via OR fusion.
/// </summary>
/// <remarks>
/// Implements the decentralized disjunctive predictor architecture of R. J. Barcelos and J. C. Basilio,
/// "Disjunctive fault prediction of decentralized discrete event systems: Verification, predictor design
/// and K-copredictability", Automatica 148: 110769, 2023.
/// </remarks>
public sealed class DisjunctiveFaultPredictor
{
    internal DisjunctiveFaultPredictor(IReadOnlyList<FaultPredictor> localPredictors)
    {
        LocalPredictors = localPredictors;
    }

    /// <summary>
    /// Gets the local fault predictors, one per decentralized observation site.
    /// </summary>
    /// <value>The ordered list of local <see cref="FaultPredictor"/> instances.</value>
    public IReadOnlyList<FaultPredictor> LocalPredictors { get; }

    /// <summary>
    /// Evaluates a system event trace across all local predictors and fuses their decisions disjunctively.
    /// </summary>
    /// <param name="trace">System event sequence to evaluate.</param>
    /// <returns>The fused <see cref="DisjunctiveFaultPredictionResult"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="trace"/> is <c>null</c>.</exception>
    public DisjunctiveFaultPredictionResult Evaluate(IEnumerable<AbstractEvent> trace)
    {
        if (trace == null) throw new ArgumentNullException(nameof(trace));
        var events = trace as IReadOnlyList<AbstractEvent> ?? trace.ToArray();
        var statuses = new FaultPredictionStatus[LocalPredictors.Count];
        var predicting = new List<int>();
        var decision = FaultPredictionStatus.Safe;

        for (var i = 0; i < LocalPredictors.Count; i++)
        {
            var status = LocalPredictors[i].Evaluate(events, out _);
            statuses[i] = status;
            if (status >= FaultPredictionStatus.FaultPredicted)
                predicting.Add(i);
            if (status > decision)
                decision = status;
        }

        return new DisjunctiveFaultPredictionResult(decision, statuses, predicting.AsReadOnly());
    }
}

/// <summary>
/// Provides centralized fault predictability (prognosability), K-predictability, decentralized disjunctive
/// copredictability / K-copredictability, weak prognosability, and online fault predictor synthesis for
/// deterministic discrete-event systems.
/// </summary>
/// <remarks>
/// <para>
/// References:
/// </para>
/// <list type="bullet">
/// <item><description>
/// S. Genc and S. Lafortune, "Predictability of event occurrences in partially-observed discrete-event systems",
/// Automatica 45(2), 301-311, 2009. doi:10.1016/j.automatica.2008.06.022
/// </description></item>
/// <item><description>
/// R. J. Barcelos and J. C. Basilio, "Disjunctive fault prediction of decentralized discrete event systems:
/// Verification, predictor design and K-copredictability", Automatica 148, 110769, 2023.
/// doi:10.1016/j.automatica.2022.110769
/// </description></item>
/// <item><description>
/// S. Miao, P. Jancar, J. Komenda, T. Masopust, A. Lai and Y. Ji, "Weak Prognosability of Discrete Event Systems",
/// Proceedings of WODES 2026, pp. 217-222, doi:10.1109/WODES69290.2026.11598042.
/// </description></item>
/// </list>
/// </remarks>
public static class FaultPrognosisAlgorithms
{
    private sealed class NonFaultyModel
    {
        internal readonly AbstractState Initial;
        internal readonly HashSet<AbstractState> NonFaultyStates;
        internal readonly HashSet<AbstractState> BoundaryStates;
        internal readonly HashSet<AbstractState> NonIndicatorStates;
        internal readonly HashSet<AbstractState> IndicatorStates;
        internal readonly Dictionary<AbstractState, List<(AbstractEvent Event, AbstractState To)>> NonFaultyEdges;
        internal readonly Dictionary<AbstractState, List<(AbstractEvent Event, AbstractState To)>> AllEdges;
        internal readonly Dictionary<AbstractState, int> DistanceToBoundary;
        internal readonly Dictionary<AbstractState, (AbstractEvent Event, AbstractState Next)> NextToBoundary;

        internal NonFaultyModel(DFA plant, HashSet<AbstractEvent> faults)
        {
            AllEdges = new Dictionary<AbstractState, List<(AbstractEvent, AbstractState)>>();
            foreach (var s in plant.States) AllEdges[s] = new List<(AbstractEvent, AbstractState)>();
            foreach (var t in plant.Transitions) AllEdges[t.Origin].Add((t.Trigger, t.Destination));

            NonFaultyStates = new HashSet<AbstractState>();
            BoundaryStates = new HashSet<AbstractState>();
            NonIndicatorStates = new HashSet<AbstractState>();
            IndicatorStates = new HashSet<AbstractState>();
            NonFaultyEdges = new Dictionary<AbstractState, List<(AbstractEvent, AbstractState)>>();
            DistanceToBoundary = new Dictionary<AbstractState, int>();
            NextToBoundary = new Dictionary<AbstractState, (AbstractEvent, AbstractState)>();

            if (plant.Size == 0) return;
            Initial = plant.InitialState;

            // Reachable states without executing any fault event (G_N).
            var queue = new Queue<AbstractState>();
            NonFaultyStates.Add(Initial);
            queue.Enqueue(Initial);
            while (queue.Count != 0)
            {
                var q = queue.Dequeue();
                var nfEdges = new List<(AbstractEvent, AbstractState)>();
                NonFaultyEdges[q] = nfEdges;
                foreach (var (ev, to) in AllEdges[q])
                {
                    if (faults.Contains(ev))
                    {
                        BoundaryStates.Add(q);
                        continue;
                    }
                    nfEdges.Add((ev, to));
                    if (NonFaultyStates.Add(to))
                        queue.Enqueue(to);
                }
            }

            // Compute SCCs of G_N using Tarjan's algorithm to identify states on cycles.
            var index = 0;
            var indices = new Dictionary<AbstractState, int>();
            var lowlink = new Dictionary<AbstractState, int>();
            var onStack = new HashSet<AbstractState>();
            var stack = new Stack<AbstractState>();
            var seeds = new HashSet<AbstractState>();

            void StrongConnect(AbstractState v)
            {
                indices[v] = index;
                lowlink[v] = index;
                index++;
                stack.Push(v);
                onStack.Add(v);

                foreach (var (_, w) in NonFaultyEdges[v])
                {
                    if (!indices.ContainsKey(w))
                    {
                        StrongConnect(w);
                        if (lowlink[w] < lowlink[v]) lowlink[v] = lowlink[w];
                    }
                    else if (onStack.Contains(w))
                    {
                        if (indices[w] < lowlink[v]) lowlink[v] = indices[w];
                    }
                }

                if (lowlink[v] == indices[v])
                {
                    var scc = new List<AbstractState>();
                    while (true)
                    {
                        var w = stack.Pop();
                        onStack.Remove(w);
                        scc.Add(w);
                        if (w.Equals(v)) break;
                    }

                    if (scc.Count > 1 || NonFaultyEdges[v].Any(e => e.To.Equals(v)))
                    {
                        foreach (var w in scc) seeds.Add(w);
                    }
                }
            }

            foreach (var s in NonFaultyStates)
                if (!indices.ContainsKey(s)) StrongConnect(s);

            // Any state in G_N that is a true deadlock of G (no outgoing transitions at all)
            // also allows avoiding faults forever, so it is a non-indicator seed.
            foreach (var s in NonFaultyStates)
                if (AllEdges[s].Count == 0) seeds.Add(s);

            // Backward BFS in G_N from cycle/deadlock seeds yields X_NI.
            var reverse = new Dictionary<AbstractState, List<(AbstractEvent Event, AbstractState From)>>();
            foreach (var s in NonFaultyStates) reverse[s] = new List<(AbstractEvent, AbstractState)>();
            foreach (var s in NonFaultyStates)
                foreach (var (ev, to) in NonFaultyEdges[s])
                    reverse[to].Add((ev, s));

            var backQueue = new Queue<AbstractState>();
            foreach (var s in seeds)
            {
                if (NonIndicatorStates.Add(s)) backQueue.Enqueue(s);
            }
            while (backQueue.Count != 0)
            {
                var cur = backQueue.Dequeue();
                foreach (var (_, prev) in reverse[cur])
                {
                    if (NonIndicatorStates.Add(prev)) backQueue.Enqueue(prev);
                }
            }

            foreach (var s in NonFaultyStates)
                if (!NonIndicatorStates.Contains(s)) IndicatorStates.Add(s);

            // Backward BFS from BoundaryStates in G_N to compute shortest distance to X_B.
            var distQueue = new Queue<AbstractState>();
            foreach (var b in BoundaryStates)
            {
                DistanceToBoundary[b] = 0;
                distQueue.Enqueue(b);
            }
            while (distQueue.Count != 0)
            {
                var cur = distQueue.Dequeue();
                var nextDist = DistanceToBoundary[cur] + 1;
                foreach (var (ev, prev) in reverse[cur])
                {
                    if (!DistanceToBoundary.ContainsKey(prev))
                    {
                        DistanceToBoundary[prev] = nextDist;
                        NextToBoundary[prev] = (ev, cur);
                        distQueue.Enqueue(prev);
                    }
                }
            }
        }

        internal List<AbstractEvent> ShortestPathToBoundary(AbstractState from)
        {
            var path = new List<AbstractEvent>();
            var cur = from;
            while (!BoundaryStates.Contains(cur))
            {
                var (ev, next) = NextToBoundary[cur];
                path.Add(ev);
                cur = next;
            }
            return path;
        }
    }

    private sealed class StateArrayComparer : IEqualityComparer<AbstractState[]>
    {
        public bool Equals(AbstractState[] x, AbstractState[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (!x[i].Equals(y[i])) return false;
            return true;
        }

        public int GetHashCode(AbstractState[] obj)
        {
            var hash = 17;
            for (var i = 0; i < obj.Length; i++)
                hash = unchecked(hash * 31 + obj[i].GetHashCode());
            return hash;
        }
    }

    private sealed class IntArrayComparer : IEqualityComparer<int[]>
    {
        public bool Equals(int[] x, int[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            var hash = 17;
            for (var i = 0; i < obj.Length; i++)
                hash = unchecked(hash * 31 + obj[i]);
            return hash;
        }
    }

    private static HashSet<AbstractEvent> ToEventSet(IEnumerable<AbstractEvent> events, string paramName)
    {
        if (events == null) throw new ArgumentNullException(paramName);
        var set = new HashSet<AbstractEvent>();
        foreach (var e in events)
        {
            if (e == null) throw new ArgumentException("Event collection cannot contain null.", paramName);
            set.Add(e);
        }
        return set;
    }

    private static HashSet<AbstractEvent>[] ToSiteEventSets(
        IReadOnlyList<IEnumerable<AbstractEvent>> siteObservableEvents,
        string paramName)
    {
        if (siteObservableEvents == null) throw new ArgumentNullException(paramName);
        if (siteObservableEvents.Count == 0)
            throw new ArgumentException("At least one observation site is required.", paramName);
        var result = new HashSet<AbstractEvent>[siteObservableEvents.Count];
        for (var i = 0; i < siteObservableEvents.Count; i++)
        {
            if (siteObservableEvents[i] == null)
                throw new ArgumentNullException(paramName, $"Site {i} observable event collection is null.");
            result[i] = ToEventSet(siteObservableEvents[i], paramName);
        }
        return result;
    }

    /// <summary>
    /// Classifies the fault-free reachable states of <paramref name="plant"/> into boundary,
    /// indicator, and non-indicator sets with respect to <paramref name="faultEvents"/>.
    /// </summary>
    /// <param name="plant">The deterministic finite automaton modeling the plant.</param>
    /// <param name="faultEvents">The set of fault events defining the failure class.</param>
    /// <returns>A <see cref="PrognosisStateClassification"/> containing <c>X_N</c>, <c>X_B</c>, <c>X_I</c>, and <c>X_NI</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plant"/> or <paramref name="faultEvents"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="faultEvents"/> contains a <c>null</c> event.</exception>
    public static PrognosisStateClassification ClassifyPrognosisStates(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var model = new NonFaultyModel(plant, faults);
        return new PrognosisStateClassification(
            model.NonFaultyStates.ToArray(),
            model.BoundaryStates.ToArray(),
            model.IndicatorStates.ToArray(),
            model.NonIndicatorStates.ToArray());
    }

    /// <summary>
    /// Verifies centralized fault predictability (prognosability) of <paramref name="plant"/> under partial observation.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events to predict before occurrence.</param>
    /// <param name="observableEvents">The set of observable events retained by projection <c>P</c>.</param>
    /// <param name="counterexampleWitness">
    /// When predictability fails, a boundary trace <c>s</c> (leading to a state where a fault is enabled)
    /// that has a same-projection non-indicator twin; empty when predictable.
    /// </param>
    /// <param name="method">
    /// Selects between the polynomial-time verifier (<see cref="PrognosisVerificationMethod.Verifier"/>) and
    /// the online predictor test automaton (<see cref="PrognosisVerificationMethod.TestAutomaton"/>).
    /// </param>
    /// <returns><c>true</c> if every fault occurrence can be predicted before it happens; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static bool IsPredictable(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        out IReadOnlyList<AbstractEvent> counterexampleWitness,
        PrognosisVerificationMethod method = PrognosisVerificationMethod.Verifier)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var observable = ToEventSet(observableEvents, nameof(observableEvents));
        return VerifyDecentralized(plant, faults, new[] { observable }, method, out counterexampleWitness);
    }

    /// <summary>
    /// Verifies centralized fault prognosability of <paramref name="plant"/> under partial observation.
    /// This is an alias for <see cref="IsPredictable"/>.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events to predict before occurrence.</param>
    /// <param name="observableEvents">The set of observable events retained by projection <c>P</c>.</param>
    /// <param name="counterexampleWitness">
    /// When prognosability fails, a non-predictable boundary trace; empty when prognosable.
    /// </param>
    /// <param name="method">Verification method to use.</param>
    /// <returns><c>true</c> if the plant is prognosable; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static bool IsPrognosable(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        out IReadOnlyList<AbstractEvent> counterexampleWitness,
        PrognosisVerificationMethod method = PrognosisVerificationMethod.Verifier) =>
        IsPredictable(plant, faultEvents, observableEvents, out counterexampleWitness, method);

    /// <summary>
    /// Computes the maximum guaranteed prediction horizon <c>K</c> (minimum number of system events occurring
    /// after prediction and before the fault event) for centralized fault prediction.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="observableEvents">The set of observable events.</param>
    /// <param name="witness">
    /// If not predictable, a non-predictable boundary trace; if predictable with finite horizon <c>K</c>,
    /// a boundary trace attaining the minimum horizon <c>K</c>; empty when no fault is reachable.
    /// </param>
    /// <returns>
    /// <c>null</c> if the plant is not predictable; <see cref="int.MaxValue"/> if no fault is reachable;
    /// otherwise the exact nonnegative integer <c>K</c> such that the plant is <c>K</c>-predictable and not <c>(K + 1)</c>-predictable.
    /// </returns>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static int? ComputePredictionHorizon(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        out IReadOnlyList<AbstractEvent> witness)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var observable = ToEventSet(observableEvents, nameof(observableEvents));
        return ComputeHorizonVerifier(plant, faults, new[] { observable }, out witness);
    }

    /// <summary>
    /// Verifies whether <paramref name="plant"/> is <paramref name="k"/>-predictable, meaning every fault
    /// occurrence is predicted at least <paramref name="k"/> system events before the fault occurs.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="observableEvents">The set of observable events.</param>
    /// <param name="k">Minimum required number of system events between prediction and fault occurrence (nonnegative; <c>0</c> is standard predictability).</param>
    /// <param name="counterexampleWitness">
    /// A boundary trace whose prediction horizon is strictly less than <paramref name="k"/> (or that is not predictable); empty on success.
    /// </param>
    /// <returns><c>true</c> if the plant is <paramref name="k"/>-predictable; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="k"/> is negative.</exception>
    public static bool IsKPredictable(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        int k,
        out IReadOnlyList<AbstractEvent> counterexampleWitness)
    {
        if (k < 0) throw new ArgumentOutOfRangeException(nameof(k), "Prediction horizon k must be nonnegative.");
        var horizon = ComputePredictionHorizon(plant, faultEvents, observableEvents, out var witness);
        if (horizon.HasValue && horizon.Value >= k)
        {
            counterexampleWitness = Array.Empty<AbstractEvent>();
            return true;
        }
        counterexampleWitness = witness;
        return false;
    }

    /// <summary>
    /// Constructs the online deterministic fault predictor DFA for <paramref name="plant"/> under <paramref name="observableEvents"/>.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="observableEvents">The set of observable events tracked by the predictor.</param>
    /// <returns>A <see cref="FaultPredictor"/> mapping observable prefixes to <see cref="FaultPredictionStatus"/>.</returns>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static FaultPredictor BuildFaultPredictor(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var observable = ToEventSet(observableEvents, nameof(observableEvents));
        var model = new NonFaultyModel(plant, faults);
        return BuildPredictorInternal(plant, faults, observable, model, "Predictor");
    }

    /// <summary>
    /// Verifies decentralized disjunctive fault copredictability across multiple observation sites
    /// (Barcelos and Basilio, Automatica 2023).
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="siteObservableEvents">The observable event set <c>Sigma_o,i</c> for each decentralized site.</param>
    /// <param name="counterexampleWitness">
    /// When copredictability fails, a boundary trace that cannot be predicted by any site before the fault occurs; empty on success.
    /// </param>
    /// <param name="method">
    /// Selects between the polynomial-time verifier (<see cref="PrognosisVerificationMethod.Verifier"/>) and
    /// the disjunctive test automaton (<see cref="PrognosisVerificationMethod.TestAutomaton"/>).
    /// </param>
    /// <returns><c>true</c> if for every fault occurrence at least one site predicts the fault before it occurs; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Any required argument or site collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">No sites are supplied or an event collection contains <c>null</c>.</exception>
    public static bool IsCopredictable(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteObservableEvents,
        out IReadOnlyList<AbstractEvent> counterexampleWitness,
        PrognosisVerificationMethod method = PrognosisVerificationMethod.Verifier)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var sites = ToSiteEventSets(siteObservableEvents, nameof(siteObservableEvents));
        return VerifyDecentralized(plant, faults, sites, method, out counterexampleWitness);
    }

    /// <summary>
    /// Computes the maximum guaranteed disjunctive coprediction horizon <c>K</c> across decentralized sites.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="siteObservableEvents">The observable event set for each decentralized site.</param>
    /// <param name="witness">
    /// If not copredictable, a non-copredictable boundary trace; if copredictable with finite horizon <c>K</c>,
    /// a boundary trace attaining the minimum horizon <c>K</c>; empty when no fault is reachable.
    /// </param>
    /// <returns>
    /// <c>null</c> if not copredictable; <see cref="int.MaxValue"/> if no fault is reachable;
    /// otherwise the exact maximum nonnegative horizon <c>K</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Any required argument or site collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">No sites are supplied or an event collection contains <c>null</c>.</exception>
    public static int? ComputeCopredictionHorizon(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteObservableEvents,
        out IReadOnlyList<AbstractEvent> witness)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var sites = ToSiteEventSets(siteObservableEvents, nameof(siteObservableEvents));
        return ComputeHorizonVerifier(plant, faults, sites, out witness);
    }

    /// <summary>
    /// Verifies decentralized disjunctive <paramref name="k"/>-copredictability across multiple observation sites
    /// (Barcelos and Basilio, Automatica 2023).
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="siteObservableEvents">The observable event set for each decentralized site.</param>
    /// <param name="k">Minimum required number of system events between disjunctive prediction and fault occurrence (nonnegative).</param>
    /// <param name="counterexampleWitness">
    /// A boundary trace whose disjunctive prediction horizon is strictly less than <paramref name="k"/> (or that is not copredictable); empty on success.
    /// </param>
    /// <returns><c>true</c> if for every fault occurrence at least one site predicts it at least <paramref name="k"/> steps ahead; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Any required argument or site collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">No sites are supplied or an event collection contains <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="k"/> is negative.</exception>
    public static bool IsKCopredictable(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteObservableEvents,
        int k,
        out IReadOnlyList<AbstractEvent> counterexampleWitness)
    {
        if (k < 0) throw new ArgumentOutOfRangeException(nameof(k), "Coprediction horizon k must be nonnegative.");
        var horizon = ComputeCopredictionHorizon(plant, faultEvents, siteObservableEvents, out var witness);
        if (horizon.HasValue && horizon.Value >= k)
        {
            counterexampleWitness = Array.Empty<AbstractEvent>();
            return true;
        }
        counterexampleWitness = witness;
        return false;
    }

    /// <summary>
    /// Synthesizes local online fault predictors for each decentralized site with disjunctive (OR) fusion logic.
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="siteObservableEvents">The observable event set for each decentralized site.</param>
    /// <returns>A <see cref="DisjunctiveFaultPredictor"/> containing all local predictors and disjunctive evaluation logic.</returns>
    /// <exception cref="ArgumentNullException">Any required argument or site collection is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">No sites are supplied or an event collection contains <c>null</c>.</exception>
    public static DisjunctiveFaultPredictor BuildDisjunctiveFaultPredictors(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IReadOnlyList<IEnumerable<AbstractEvent>> siteObservableEvents)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var sites = ToSiteEventSets(siteObservableEvents, nameof(siteObservableEvents));
        var model = new NonFaultyModel(plant, faults);
        var predictors = new FaultPredictor[sites.Length];
        for (var i = 0; i < sites.Length; i++)
            predictors[i] = BuildPredictorInternal(plant, faults, sites[i], model, $"Site{i + 1}Predictor");
        return new DisjunctiveFaultPredictor(predictors);
    }

    /// <summary>
    /// Verifies weak prognosability of <paramref name="plant"/> under partial observation
    /// (Miao, Jancar, Komenda, Masopust, Lai and Ji, WODES 2026, pp. 217-222, doi:10.1109/WODES69290.2026.11598042).
    /// </summary>
    /// <param name="plant">The deterministic plant automaton.</param>
    /// <param name="faultEvents">The set of fault events.</param>
    /// <param name="observableEvents">The set of observable events.</param>
    /// <param name="witness">
    /// When weakly prognosable and a fault is reachable, a concrete boundary trace <c>s</c>
    /// whose fault occurrence can be predicted in advance; empty otherwise.
    /// </param>
    /// <returns>
    /// <c>true</c> if there exists at least one fault occurrence that can be predicted before it happens
    /// (or vacuously if no fault is reachable); otherwise <c>false</c>.
    /// </returns>
    /// <remarks>
    /// Unlike strong prognosability (<see cref="IsPredictable"/>), which requires every fault occurrence to be
    /// predicted in advance, weak prognosability only requires that <em>some</em> fault-causing behavior admits
    /// an observable prefix whose fault-free state estimate lies entirely within the indicator set <c>X_I</c>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Any required argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">An event collection contains <c>null</c>.</exception>
    public static bool IsWeaklyPrognosable(
        this DFA plant,
        IEnumerable<AbstractEvent> faultEvents,
        IEnumerable<AbstractEvent> observableEvents,
        out IReadOnlyList<AbstractEvent> witness)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        var faults = ToEventSet(faultEvents, nameof(faultEvents));
        var observable = ToEventSet(observableEvents, nameof(observableEvents));
        witness = Array.Empty<AbstractEvent>();

        if (plant.Size == 0) return true;
        var model = new NonFaultyModel(plant, faults);
        if (model.BoundaryStates.Count == 0) return true;
        if (model.IndicatorStates.Count == 0) return false;

        // Subset construction over G_N (fault-free plant) searching for a reachable nonempty subset Q subseteq X_I.
        HashSet<AbstractState> UnobservableClosure(IEnumerable<AbstractState> seeds)
        {
            var closure = new HashSet<AbstractState>(seeds);
            var stack = new Stack<AbstractState>(closure);
            while (stack.Count != 0)
            {
                var q = stack.Pop();
                foreach (var (ev, to) in model.NonFaultyEdges[q])
                {
                    if (!observable.Contains(ev) && closure.Add(to))
                        stack.Push(to);
                }
            }
            return closure;
        }

        var comparer = HashSet<AbstractState>.CreateSetComparer();
        var visited = new Dictionary<HashSet<AbstractState>, int>(comparer);
        var subsets = new List<HashSet<AbstractState>>();
        var obsParents = new List<(int Parent, AbstractEvent Event)>();
        var queue = new Queue<int>();

        var initSubset = UnobservableClosure(new[] { model.Initial });
        visited[initSubset] = 0;
        subsets.Add(initSubset);
        obsParents.Add((-1, null));
        queue.Enqueue(0);

        int foundIndex = -1;
        while (queue.Count != 0)
        {
            var idx = queue.Dequeue();
            var subset = subsets[idx];
            if (subset.Count > 0 && subset.All(s => model.IndicatorStates.Contains(s)))
            {
                foundIndex = idx;
                break;
            }

            var outgoing = new Dictionary<AbstractEvent, HashSet<AbstractState>>();
            foreach (var q in subset)
            {
                foreach (var (ev, to) in model.NonFaultyEdges[q])
                {
                    if (!observable.Contains(ev)) continue;
                    if (!outgoing.TryGetValue(ev, out var nextSet))
                    {
                        nextSet = new HashSet<AbstractState>();
                        outgoing[ev] = nextSet;
                    }
                    nextSet.Add(to);
                }
            }

            foreach (var kv in outgoing)
            {
                var closed = UnobservableClosure(kv.Value);
                if (!visited.ContainsKey(closed))
                {
                    var nextIdx = subsets.Count;
                    visited[closed] = nextIdx;
                    subsets.Add(closed);
                    obsParents.Add((idx, kv.Key));
                    queue.Enqueue(nextIdx);
                }
            }
        }

        if (foundIndex < 0) return false;

        // Reconstruct the observable predicting word w, lift it to a concrete trace t in G_N reaching some x in X_I,
        // and extend t via shortest path to X_B.
        var obsWord = new List<AbstractEvent>();
        for (var cur = foundIndex; cur != 0; cur = obsParents[cur].Parent)
            obsWord.Add(obsParents[cur].Event);
        obsWord.Reverse();

        var trace = LiftObservableWordInNonFaultyPlant(model, observable, obsWord, out var reachedIndicator);
        trace.AddRange(model.ShortestPathToBoundary(reachedIndicator));
        witness = trace.AsReadOnly();
        return true;
    }

    private static List<AbstractEvent> LiftObservableWordInNonFaultyPlant(
        NonFaultyModel model,
        HashSet<AbstractEvent> observable,
        List<AbstractEvent> obsWord,
        out AbstractState reachedState)
    {
        // BFS over (state in G_N, matched prefix length in obsWord).
        var start = (State: model.Initial, Pos: 0);
        var parents = new Dictionary<(AbstractState State, int Pos), ((AbstractState State, int Pos) Prev, AbstractEvent Event)>();
        var queue = new Queue<(AbstractState State, int Pos)>();
        parents[start] = (default, null);
        queue.Enqueue(start);

        while (queue.Count != 0)
        {
            var cur = queue.Dequeue();
            if (cur.Pos == obsWord.Count && model.IndicatorStates.Contains(cur.State))
            {
                reachedState = cur.State;
                var trace = new List<AbstractEvent>();
                var node = cur;
                while (!node.Equals(start))
                {
                    var step = parents[node];
                    trace.Add(step.Event);
                    node = step.Prev;
                }
                trace.Reverse();
                return trace;
            }

            foreach (var (ev, to) in model.NonFaultyEdges[cur.State])
            {
                if (!observable.Contains(ev))
                {
                    var next = (to, cur.Pos);
                    if (!parents.ContainsKey(next))
                    {
                        parents[next] = (cur, ev);
                        queue.Enqueue(next);
                    }
                }
                else if (cur.Pos < obsWord.Count && ev.Equals(obsWord[cur.Pos]))
                {
                    var next = (to, cur.Pos + 1);
                    if (!parents.ContainsKey(next))
                    {
                        parents[next] = (cur, ev);
                        queue.Enqueue(next);
                    }
                }
            }
        }

        throw new InvalidOperationException("Failed to lift observable word in non-faulty plant.");
    }

    private static bool VerifyDecentralized(
        DFA plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent>[] sites,
        PrognosisVerificationMethod method,
        out IReadOnlyList<AbstractEvent> counterexampleWitness)
    {
        if (method == PrognosisVerificationMethod.Verifier)
        {
            var horizon = ComputeHorizonVerifier(plant, faults, sites, out var witness);
            if (horizon.HasValue)
            {
                counterexampleWitness = Array.Empty<AbstractEvent>();
                return true;
            }
            counterexampleWitness = witness;
            return false;
        }

        return VerifyViaTestAutomaton(plant, faults, sites, out counterexampleWitness);
    }

    private static int? ComputeHorizonVerifier(
        DFA plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent>[] sites,
        out IReadOnlyList<AbstractEvent> witness)
    {
        witness = Array.Empty<AbstractEvent>();
        if (plant.Size == 0) return int.MaxValue;

        var model = new NonFaultyModel(plant, faults);
        if (model.BoundaryStates.Count == 0) return int.MaxValue;

        // If the initial state itself is an indicator state, X_NI is empty and the fault is predicted at epsilon.
        if (model.IndicatorStates.Contains(model.Initial))
        {
            var path = model.ShortestPathToBoundary(model.Initial);
            witness = path.AsReadOnly();
            return path.Count;
        }

        // Deferred silent-move transition lookup restricted to X_NI for each site.
        var matchCache = new Dictionary<(int Site, AbstractState State, AbstractEvent Event), AbstractState[]>();

        AbstractState[] MatchNonIndicator(int site, AbstractState q, AbstractEvent label)
        {
            var key = (site, q, label);
            if (matchCache.TryGetValue(key, out var cached)) return cached;

            if (!sites[site].Contains(label))
                return matchCache[key] = new[] { q };

            var destinations = new HashSet<AbstractState>();
            var reached = new HashSet<AbstractState> { q };
            var stack = new Stack<AbstractState>();
            stack.Push(q);
            while (stack.Count != 0)
            {
                var cur = stack.Pop();
                foreach (var (ev, to) in model.NonFaultyEdges[cur])
                {
                    if (!model.NonIndicatorStates.Contains(to)) continue;
                    if (ev.Equals(label))
                    {
                        destinations.Add(to);
                    }
                    else if (!sites[site].Contains(ev) && reached.Add(to))
                    {
                        stack.Push(to);
                    }
                }
            }

            return matchCache[key] = destinations.ToArray();
        }

        // BFS in the (m+1)-tuple verifier V_m: (x_plant in X_N, x_1 in X_NI, ..., x_m in X_NI).
        var visited = new Dictionary<AbstractState[], int>(new StateArrayComparer());
        var vertices = new List<AbstractState[]>();
        var parents = new List<(int From, AbstractEvent Event)>();
        var queue = new Queue<int>();

        var initTuple = new AbstractState[sites.Length + 1];
        for (var i = 0; i < initTuple.Length; i++) initTuple[i] = model.Initial;

        visited[initTuple] = 0;
        vertices.Add(initTuple);
        parents.Add((-1, null));
        queue.Enqueue(0);

        var minDist = int.MaxValue;
        var minVertex = -1;

        while (queue.Count != 0)
        {
            var vIdx = queue.Dequeue();
            var tuple = vertices[vIdx];
            var plantState = tuple[0];

            if (model.DistanceToBoundary.TryGetValue(plantState, out var dist) && dist < minDist)
            {
                minDist = dist;
                minVertex = vIdx;
                if (minDist == 0) break;
            }

            foreach (var (ev, nextPlant) in model.NonFaultyEdges[plantState])
            {
                var choices = new AbstractState[sites.Length][];
                var feasible = true;
                for (var s = 0; s < sites.Length; s++)
                {
                    choices[s] = MatchNonIndicator(s, tuple[s + 1], ev);
                    if (choices[s].Length == 0)
                    {
                        feasible = false;
                        break;
                    }
                }
                if (!feasible) continue;

                // Enumerate Cartesian product of site choices.
                var nextTuple = new AbstractState[sites.Length + 1];
                nextTuple[0] = nextPlant;

                void Expand(int siteIdx)
                {
                    if (siteIdx == sites.Length)
                    {
                        var copy = (AbstractState[])nextTuple.Clone();
                        if (!visited.ContainsKey(copy))
                        {
                            var newIdx = vertices.Count;
                            visited[copy] = newIdx;
                            vertices.Add(copy);
                            parents.Add((vIdx, ev));
                            queue.Enqueue(newIdx);
                        }
                        return;
                    }

                    var siteChoices = choices[siteIdx];
                    for (var c = 0; c < siteChoices.Length; c++)
                    {
                        nextTuple[siteIdx + 1] = siteChoices[c];
                        Expand(siteIdx + 1);
                    }
                }

                Expand(0);
            }
        }

        if (minVertex < 0)
            return int.MaxValue;

        var trace = new List<AbstractEvent>();
        for (var cur = minVertex; cur != 0; cur = parents[cur].From)
            trace.Add(parents[cur].Event);
        trace.Reverse();
        trace.AddRange(model.ShortestPathToBoundary(vertices[minVertex][0]));
        witness = trace.AsReadOnly();

        if (minDist == 0) return null;
        return minDist - 1;
    }

    private static bool VerifyViaTestAutomaton(
        DFA plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent>[] sites,
        out IReadOnlyList<AbstractEvent> counterexampleWitness)
    {
        counterexampleWitness = Array.Empty<AbstractEvent>();
        if (plant.Size == 0) return true;

        var model = new NonFaultyModel(plant, faults);
        if (model.BoundaryStates.Count == 0) return true;

        // Build local predictor automata and index their states & transitions as integers for fast product BFS.
        var m = sites.Length;
        var sitePreds = new FaultPredictor[m];
        var stateToId = new Dictionary<AbstractState, int>[m];
        var idToStatus = new FaultPredictionStatus[m][];
        var idTransitions = new Dictionary<(int, AbstractEvent), int>[m];
        var initPredIds = new int[m];

        for (var i = 0; i < m; i++)
        {
            sitePreds[i] = BuildPredictorInternal(plant, faults, sites[i], model, $"Site{i + 1}Predictor");
            var states = sitePreds[i].Automaton.States.ToArray();
            stateToId[i] = new Dictionary<AbstractState, int>();
            idToStatus[i] = new FaultPredictionStatus[states.Length];
            for (var j = 0; j < states.Length; j++)
            {
                stateToId[i][states[j]] = j;
                idToStatus[i][j] = sitePreds[i].GetStatus(states[j]);
            }
            idTransitions[i] = new Dictionary<(int, AbstractEvent), int>();
            foreach (var t in sitePreds[i].Automaton.Transitions)
                idTransitions[i][(stateToId[i][t.Origin], t.Trigger)] = stateToId[i][t.Destination];
            initPredIds[i] = stateToId[i][sitePreds[i].Automaton.InitialState];
        }

        // Index G_N states.
        var nfStates = model.NonFaultyStates.ToArray();
        var nfToId = new Dictionary<AbstractState, int>();
        for (var i = 0; i < nfStates.Length; i++) nfToId[nfStates[i]] = i;

        // State tuple: [plantStateId, predId_0, ..., predId_{m-1}].
        // Only explore unpredicted states (all sites still reporting Safe).
        bool AnyPredicted(int[] tuple)
        {
            for (var i = 0; i < m; i++)
                if (idToStatus[i][tuple[i + 1]] >= FaultPredictionStatus.FaultPredicted)
                    return true;
            return false;
        }

        var start = new int[m + 1];
        start[0] = nfToId[model.Initial];
        for (var i = 0; i < m; i++) start[i + 1] = initPredIds[i];

        if (AnyPredicted(start)) return true;

        var visited = new Dictionary<int[], int>(new IntArrayComparer());
        var vertices = new List<int[]>();
        var parents = new List<(int From, AbstractEvent Event)>();
        var queue = new Queue<int>();

        visited[start] = 0;
        vertices.Add(start);
        parents.Add((-1, null));
        queue.Enqueue(0);

        while (queue.Count != 0)
        {
            var idx = queue.Dequeue();
            var tuple = vertices[idx];
            var plantState = nfStates[tuple[0]];

            if (model.BoundaryStates.Contains(plantState))
            {
                var trace = new List<AbstractEvent>();
                for (var cur = idx; cur != 0; cur = parents[cur].From)
                    trace.Add(parents[cur].Event);
                trace.Reverse();
                counterexampleWitness = trace.AsReadOnly();
                return false;
            }

            foreach (var (ev, to) in model.NonFaultyEdges[plantState])
            {
                var next = new int[m + 1];
                next[0] = nfToId[to];
                for (var i = 0; i < m; i++)
                {
                    next[i + 1] = sites[i].Contains(ev)
                        ? idTransitions[i][(tuple[i + 1], ev)]
                        : tuple[i + 1];
                }

                if (AnyPredicted(next)) continue;

                if (!visited.ContainsKey(next))
                {
                    var nextIdx = vertices.Count;
                    visited[next] = nextIdx;
                    vertices.Add(next);
                    parents.Add((idx, ev));
                    queue.Enqueue(nextIdx);
                }
            }
        }

        return true;
    }

    private static FaultPredictor BuildPredictorInternal(
        DFA plant,
        HashSet<AbstractEvent> faults,
        HashSet<AbstractEvent> observable,
        NonFaultyModel model,
        string name)
    {
        if (plant.Size == 0)
        {
            var empty = DFA.FromTransitionList(Array.Empty<Transition>(), new State("empty"), name, observable).CoaccessiblePart;
            return new FaultPredictor(empty, new HashSet<AbstractEvent>(observable), new Dictionary<AbstractState, FaultPredictionStatus>());
        }

        // Augmented state: (plantState, hasFaulted).
        HashSet<(AbstractState State, bool Faulted)> Closure(IEnumerable<(AbstractState State, bool Faulted)> seeds)
        {
            var set = new HashSet<(AbstractState, bool)>(seeds);
            var stack = new Stack<(AbstractState, bool)>(set);
            while (stack.Count != 0)
            {
                var (q, faulted) = stack.Pop();
                foreach (var (ev, to) in model.AllEdges[q])
                {
                    if (observable.Contains(ev)) continue;
                    var nextFaulted = faulted || faults.Contains(ev);
                    if (set.Add((to, nextFaulted)))
                        stack.Push((to, nextFaulted));
                }
            }
            return set;
        }

        FaultPredictionStatus ClassifyEstimate(HashSet<(AbstractState State, bool Faulted)> estimate)
        {
            var hasNormal = false;
            var hasNonIndicator = false;
            foreach (var (q, faulted) in estimate)
            {
                if (!faulted)
                {
                    hasNormal = true;
                    if (model.NonIndicatorStates.Contains(q))
                        hasNonIndicator = true;
                }
            }
            if (!hasNormal) return FaultPredictionStatus.FaultOccurred;
            return hasNonIndicator ? FaultPredictionStatus.Safe : FaultPredictionStatus.FaultPredicted;
        }

        string FormatEstimate(int id, FaultPredictionStatus status)
        {
            var tag = status == FaultPredictionStatus.FaultOccurred
                ? "F"
                : status == FaultPredictionStatus.FaultPredicted ? "P" : "S";
            return $"q{id}_{tag}";
        }

        var comparer = HashSet<(AbstractState, bool)>.CreateSetComparer();
        var visited = new Dictionary<HashSet<(AbstractState, bool)>, int>(comparer);
        var estimates = new List<HashSet<(AbstractState, bool)>>();
        var dfaStates = new List<AbstractState>();
        var statusMap = new Dictionary<AbstractState, FaultPredictionStatus>();
        var transitions = new List<Transition>();
        var queue = new Queue<int>();

        var initSet = Closure(new[] { (plant.InitialState, false) });
        var initStatus = ClassifyEstimate(initSet);
        var initDfaState = new State(FormatEstimate(0, initStatus), Marking.Marked);
        visited[initSet] = 0;
        estimates.Add(initSet);
        dfaStates.Add(initDfaState);
        statusMap[initDfaState] = initStatus;
        queue.Enqueue(0);

        while (queue.Count != 0)
        {
            var idx = queue.Dequeue();
            var estimate = estimates[idx];
            var outgoing = new Dictionary<AbstractEvent, HashSet<(AbstractState, bool)>>();

            foreach (var (q, faulted) in estimate)
            {
                foreach (var (ev, to) in model.AllEdges[q])
                {
                    if (!observable.Contains(ev)) continue;
                    var nextFaulted = faulted || faults.Contains(ev);
                    if (!outgoing.TryGetValue(ev, out var target))
                    {
                        target = new HashSet<(AbstractState, bool)>();
                        outgoing[ev] = target;
                    }
                    target.Add((to, nextFaulted));
                }
            }

            foreach (var kv in outgoing)
            {
                var closed = Closure(kv.Value);
                if (!visited.TryGetValue(closed, out var targetIdx))
                {
                    targetIdx = estimates.Count;
                    visited[closed] = targetIdx;
                    estimates.Add(closed);
                    var st = ClassifyEstimate(closed);
                    var dfaSt = new State(FormatEstimate(targetIdx, st), Marking.Marked);
                    dfaStates.Add(dfaSt);
                    statusMap[dfaSt] = st;
                    queue.Enqueue(targetIdx);
                }
                transitions.Add(new Transition(dfaStates[idx], kv.Key, dfaStates[targetIdx]));
            }
        }

        var dfa = DFA.FromTransitionList(transitions, dfaStates[0], $"{name}({plant.Name})", observable);
        return new FaultPredictor(dfa, new HashSet<AbstractEvent>(observable), statusMap);
    }
}
