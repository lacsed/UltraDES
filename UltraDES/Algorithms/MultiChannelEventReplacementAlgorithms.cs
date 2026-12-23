using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using OperModel = UltraDES.OpacityObfuscationAlgorithms.OperModel;
using OperState = (int Plant, UltraDES.AbstractEvent Pending, int Attacker, int Counters);

namespace UltraDES;

/// <summary>One plant occurrence and its immediate transmission under a multi-channel obfuscation policy.</summary>
public sealed class MultiChannelEventReplacementStep
{
    internal MultiChannelEventReplacementStep(AbstractEvent input, int source, AbstractEvent report, int destination)
    {
        InputEvent = input;
        InputChannel = source;
        ReportedEvent = report;
        ReportedChannel = destination;
    }

    /// <summary>Gets the event that occurred in the plant.</summary>
    public AbstractEvent InputEvent { get; }

    /// <summary>Gets the zero-based channel of the plant event.</summary>
    public int InputChannel { get; }

    /// <summary>Gets the transmitted event in the original plant alphabet.</summary>
    public AbstractEvent ReportedEvent { get; }

    /// <summary>Gets the zero-based channel on which the report was transmitted.</summary>
    public int ReportedChannel { get; }
}

/// <summary>A deterministic obfuscation policy using event replacements (OPER) and its synthesis automata.</summary>
/// <remarks>
/// L. N. R. Reis, L. K. Carvalho, and M. V. Moreira, "Enforcing current-state opacity of Cyber-Physical
/// Systems with multiple channels using event replacements", IFAC-PapersOnLine 58(1), 7-12, 2024,
/// doi:10.1016/j.ifacol.2024.07.002, Algorithms 1-3 and Theorem 1. The attacker starts with all plant
/// states (A1) and sees only reports on attacked channels (A2). The extracted policy also checks the
/// literal projection of the language from the plant's designated initial state (O2).
/// </remarks>
public sealed class MultiChannelEventReplacementOpacityEnforcer
{
    private readonly OperModel _model;
    private readonly Dictionary<(AbstractState, AbstractEvent), (AbstractState Next, AbstractEvent Report)> _policy;

    internal MultiChannelEventReplacementOpacityEnforcer(OperModel model, DFA combined, DFA map, DFA enforcer,
        Dictionary<(AbstractState, AbstractEvent), (AbstractState, AbstractEvent)> policy)
    {
        _model = model;
        CombinedAutomaton = combined;
        ObfuscationMapAutomaton = map;
        EnforcerAutomaton = enforcer;
        _policy = policy;
    }

    /// <summary>Gets the accessible product G_M = G || G_r || G_{r,a} || G_b, before safety pruning.</summary>
    public DFA CombinedAutomaton { get; }

    /// <summary>Gets the accessible fixed point G_O of Algorithm 3, alternating occurrences and reports.</summary>
    public DFA ObfuscationMapAutomaton { get; }

    /// <summary>Gets the same G_O as <see cref="ObfuscationMapAutomaton"/>.</summary>
    public DFA AllEnforcementAutomaton => ObfuscationMapAutomaton;

    /// <summary>
    /// Gets the extracted deterministic policy over plant inputs, one transition per occurrence.
    /// It prefers identity, then the first winning report in channel and member enumeration order.
    /// </summary>
    public DFA EnforcerAutomaton { get; }

    /// <summary>Gets the ordered partition of plant events. Channel indices start at zero.</summary>
    public IReadOnlyList<IReadOnlyList<AbstractEvent>> Channels => _model.Channels;

    /// <summary>Gets the zero-based indices of the channels observed by the attacker.</summary>
    public IReadOnlyCollection<int> AttackedChannels => _model.Bounds.Keys;

    /// <summary>Gets the maximum consecutive diversions allowed for each attacked source channel.</summary>
    public IReadOnlyDictionary<int, int> SilenceBounds => _model.Bounds;

    /// <summary>Maps each plant event to its distinct report label in G_M and G_O.</summary>
    public IReadOnlyDictionary<AbstractEvent, AbstractEvent> ReportEvents => _model.Reports;

    /// <summary>Looks up the deterministic report for a policy state and an enabled input.</summary>
    /// <param name="enforcerState">A state of <see cref="EnforcerAutomaton"/>.</param>
    /// <param name="inputEvent">The plant occurrence.</param>
    /// <returns>The selected report in the original plant alphabet.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="KeyNotFoundException">The state and input do not define a policy transition.</exception>
    public AbstractEvent GetReplacement(AbstractState enforcerState, AbstractEvent inputEvent)
    {
        if (enforcerState == null) throw new ArgumentNullException(nameof(enforcerState));
        if (inputEvent == null) throw new ArgumentNullException(nameof(inputEvent));
        return _policy[(enforcerState, inputEvent)].Report;
    }

    /// <summary>Applies the policy, including transmissions invisible to the attacker.</summary>
    /// <param name="plantTrace">A trace generated by the plant.</param>
    /// <returns>One reported plant-alphabet event per input.</returns>
    /// <exception cref="ArgumentNullException">The trace is null.</exception>
    /// <exception cref="ArgumentException">An input is null.</exception>
    /// <exception cref="InvalidOperationException">The trace is infeasible.</exception>
    public IReadOnlyList<AbstractEvent> Apply(IEnumerable<AbstractEvent> plantTrace) =>
        Array.AsReadOnly(Simulate(plantTrace).Select(step => step.ReportedEvent).ToArray());

    /// <summary>Runs the policy from its initial state and records each routing decision.</summary>
    /// <param name="plantTrace">A trace generated by the plant.</param>
    /// <returns>Ordered input and report pairs with their channel indices.</returns>
    /// <exception cref="ArgumentNullException">The trace is null.</exception>
    /// <exception cref="ArgumentException">An input is null.</exception>
    /// <exception cref="InvalidOperationException">The trace is infeasible.</exception>
    public IReadOnlyList<MultiChannelEventReplacementStep> Simulate(IEnumerable<AbstractEvent> plantTrace)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        var state = EnforcerAutomaton.InitialState;
        var steps = new List<MultiChannelEventReplacementStep>();
        foreach (var input in plantTrace)
        {
            if (input == null) throw new ArgumentException("Trace cannot contain null events.", nameof(plantTrace));
            if (!_policy.TryGetValue((state, input), out var action))
                throw new InvalidOperationException($"Event '{input}' is not enabled at policy state '{state}'.");
            steps.Add(new MultiChannelEventReplacementStep(input, _model.ChannelOf[input],
                action.Report, _model.ChannelOf[action.Report]));
            state = action.Next;
        }
        return steps.AsReadOnly();
    }

    /// <summary>Checks O1, O2 and O3 at every completed step of the extracted policy.</summary>
    /// <param name="plantTrace">A trace generated by the plant.</param>
    /// <returns>Whether all prefixes satisfy the three objectives.</returns>
    /// <exception cref="ArgumentNullException">The trace is null.</exception>
    /// <exception cref="ArgumentException">An input is null.</exception>
    /// <exception cref="InvalidOperationException">The trace is infeasible.</exception>
    public bool VerifyOutputTraceOpacity(IEnumerable<AbstractEvent> plantTrace)
    {
        var steps = Simulate(plantTrace);
        return VerifyOutputTraceOpacity(steps.Select(s => s.InputEvent), steps.Select(s => s.ReportedEvent));
    }

    /// <summary>
    /// Checks a proposed report stream independently of the policy. At a secret state the all-states
    /// estimator must admit a nonsecret explanation (O1); the observed reports must belong to P_a(L(G))
    /// from the actual initial state (O2); and each attacked channel must respect its silence bound (O3).
    /// </summary>
    /// <param name="plantTrace">The sequence of plant occurrences.</param>
    /// <param name="reportedEvents">One report per occurrence, expressed in the original plant alphabet.</param>
    /// <returns>False for an invalid input, alignment, routing decision or objective violation.</returns>
    /// <exception cref="ArgumentNullException">Either trace is null.</exception>
    public bool VerifyOutputTraceOpacity(IEnumerable<AbstractEvent> plantTrace, IEnumerable<AbstractEvent> reportedEvents)
    {
        if (plantTrace == null) throw new ArgumentNullException(nameof(plantTrace));
        if (reportedEvents == null) throw new ArgumentNullException(nameof(reportedEvents));
        var state = _model.Initial;
        var attacker = 0;
        var projection = 0;
        var silent = new int[Channels.Count];
        if (_model.Discloses(state, attacker)) return false;
        using var reports = reportedEvents.GetEnumerator();
        foreach (var input in plantTrace)
        {
            if (input == null || !_model.Next[state].TryGetValue(input, out state) || !reports.MoveNext()) return false;
            var report = reports.Current;
            if (report == null || !_model.ChannelOf.TryGetValue(report, out var destination)) return false;
            var source = _model.ChannelOf[input];
            if (SilenceBounds.TryGetValue(source, out var bound))
            {
                if (source == destination) silent[source] = 0;
                else if (silent[source] == bound) return false; // O3: only the source counter changes.
                else silent[source]++;
            }
            else if (input != report && !SilenceBounds.ContainsKey(destination)) return false;

            if (SilenceBounds.ContainsKey(destination) &&
                (!_model.Projection.TryStep(projection, report, out projection) || // O2
                 !_model.Attacker.TryStep(attacker, report, out attacker))) return false;
            if (_model.Discloses(state, attacker)) return false; // O1 also applies after invisible reports.
        }
        return !reports.MoveNext();
    }
}

public static partial class OpacityObfuscationAlgorithms
{
    /// <summary>Synthesizes a multi-channel OPER following Reis, Carvalho and Moreira (IFAC 2024).</summary>
    /// <remarks>
    /// The map uses the all-states estimator of Algorithms 1-3. For O2, extraction restricts that map
    /// to reports possible from the plant's initial state. If no total policy survives this restriction,
    /// synthesis returns false even if the all-states estimator alone admits a policy.
    /// </remarks>
    /// <param name="plant">Plant with a designated initial state.</param>
    /// <param name="secretStates">Plant states to conceal.</param>
    /// <param name="channels">Ordered partition of the entire plant alphabet into nonempty channels.</param>
    /// <param name="silenceBounds">Zero-based attacked channel indices mapped to nonnegative bounds n_i.</param>
    /// <param name="enforcer">The two paper automata and an extracted policy on success; otherwise null.</param>
    /// <returns>Whether a total policy exists satisfying O1, O2 and O3 for all plant traces.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">A collection contains null, the channels are not a partition,
    /// or a channel index or bound is out of range.</exception>
    public static bool SynthesizeMultiChannelEventReplacementOpacityEnforcer(DFA plant,
        IEnumerable<AbstractState> secretStates, IEnumerable<IEnumerable<AbstractEvent>> channels,
        IReadOnlyDictionary<int, int> silenceBounds, out MultiChannelEventReplacementOpacityEnforcer enforcer)
    {
        if (plant == null) throw new ArgumentNullException(nameof(plant));
        if (channels == null) throw new ArgumentNullException(nameof(channels));
        if (silenceBounds == null) throw new ArgumentNullException(nameof(silenceBounds));
        var secrets = ValidateSet(secretStates, nameof(secretStates));
        enforcer = null;
        if (plant.Size == 0) return false;

        var model = new OperModel(plant, secrets, channels, silenceBounds);
        var combined = OperArena.Combine(model);
        var map = combined.Prune();
        if (map == null) return false;

        // Algorithm 3 uses the all-states estimator throughout. Its language can strictly contain
        // P_a(L(G)): preserve the published map, but refine it for extraction from a known plant start.
        var policyMap = map.TrackProjection(model).Prune();
        if (policyMap == null) return false;
        var policy = policyMap.ExtractPolicy(plant.Name, model, out var policyAutomaton);
        enforcer = new MultiChannelEventReplacementOpacityEnforcer(model,
            combined.ToAutomaton($"GM({plant.Name})", model), map.ToAutomaton($"GO({plant.Name})", model),
            policyAutomaton, policy);
        return true;
    }

    internal sealed class OperModel
    {
        internal readonly IReadOnlyList<IReadOnlyList<AbstractEvent>> Channels;
        internal readonly ReadOnlyDictionary<int, int> Bounds;
        internal readonly Dictionary<AbstractEvent, int> ChannelOf = new();
        internal readonly ReadOnlyDictionary<AbstractEvent, AbstractEvent> Reports;
        internal readonly Dictionary<AbstractEvent, int>[] Next;
        internal readonly IndexedObserver Attacker, Projection;
        internal readonly int Initial;
        private readonly bool[] _secret;
        private readonly Dictionary<AbstractEvent, AbstractEvent[]> _choices = new();

        internal OperModel(DFA plant, HashSet<AbstractState> secrets, IEnumerable<IEnumerable<AbstractEvent>> channels,
            IReadOnlyDictionary<int, int> silenceBounds)
        {
            var partition = new List<IReadOnlyList<AbstractEvent>>();
            foreach (var channel in channels)
            {
                if (channel == null) throw new ArgumentException("A channel cannot be null.", nameof(channels));
                var members = channel.ToArray();
                if (members.Length == 0) throw new ArgumentException("A channel cannot be empty.", nameof(channels));
                foreach (var ev in members)
                    if (ev == null || !ChannelOf.TryAdd(ev, partition.Count))
                        throw new ArgumentException("Channel events must be non-null and occur exactly once.", nameof(channels));
                partition.Add(Array.AsReadOnly(members));
            }
            if (!new HashSet<AbstractEvent>(plant.Events).SetEquals(ChannelOf.Keys))
                throw new ArgumentException("Channels must partition the plant alphabet.", nameof(channels));
            Channels = partition.AsReadOnly();
            Bounds = new ReadOnlyDictionary<int, int>(silenceBounds.ToDictionary(kv => kv.Key, kv => kv.Value));
            if (Bounds.Any(kv => kv.Key < 0 || kv.Key >= Channels.Count || kv.Value < 0))
                throw new ArgumentException("Invalid attacked channel index or negative bound.", nameof(silenceBounds));

            var alphabet = Channels.SelectMany(ch => ch).ToArray();
            var attacked = alphabet.Where(ev => Bounds.ContainsKey(ChannelOf[ev])).ToArray();
            var hidden = new HashSet<AbstractEvent>(alphabet.Except(attacked));
            var usedNames = new HashSet<string>(alphabet.Select(ev => ev.ToString()), StringComparer.Ordinal);
            var labels = new Dictionary<AbstractEvent, AbstractEvent>();
            foreach (var ev in alphabet)
            {
                var name = $"{ev}_r";
                while (!usedNames.Add(name)) name += "_r";
                labels.Add(ev, new Event(name, Controllability.Controllable));
                // Algorithm 1: an unattacked occurrence can only be reported truthfully or to an attacked channel.
                _choices[ev] = hidden.Contains(ev) ? attacked.Append(ev).ToArray() : alphabet;
            }
            Reports = new ReadOnlyDictionary<AbstractEvent, AbstractEvent>(labels);
            Attacker = IndexedObserver.Build(plant, secrets, hidden, initiallyAllStates: true);
            Projection = IndexedObserver.Build(plant, secrets, hidden);
            var states = Attacker.PlantStateToIndex;
            Initial = states[plant.InitialState];
            _secret = new bool[states.Count];
            Next = new Dictionary<AbstractEvent, int>[states.Count];
            foreach (var kv in states)
            {
                _secret[kv.Value] = DistributedSecretSecuringAlgorithms.IsSecret(kv.Key, secrets);
                Next[kv.Value] = new Dictionary<AbstractEvent, int>();
            }
            foreach (var t in plant.Transitions) Next[states[t.Origin]].Add(t.Trigger, states[t.Destination]);
        }

        internal bool Discloses(int actual, int estimate) => _secret[actual] && Attacker.IsSecret[estimate];
        internal AbstractEvent[] Choices(AbstractEvent input) => _choices[input];
    }

    // A bipartite transition graph. Edge keys use the original event; the source phase determines
    // whether it denotes a plant occurrence or its disjoint report label. Node zero is always initial.
    private sealed class OperArena
    {
        private sealed class Node
        {
            internal bool AwaitingReport;
            internal bool Discloses;
            internal readonly Dictionary<AbstractEvent, int> Edges = new();
        }

        private readonly List<Node> _nodes = new();

        private static OperArena Reachable<TKey>(TKey initial, Func<TKey, bool> awaitingReport,
            Func<TKey, bool> discloses, Func<TKey, IEnumerable<(AbstractEvent Label, TKey Target)>> moves)
        {
            var arena = new OperArena();
            var ids = new Dictionary<TKey, int>();
            var states = new List<TKey>();
            int Intern(TKey key)
            {
                if (ids.TryGetValue(key, out var id)) return id;
                id = states.Count;
                ids.Add(key, id);
                states.Add(key);
                return id;
            }
            Intern(initial);
            for (var id = 0; id < states.Count; id++)
            {
                var key = states[id];
                var node = new Node { AwaitingReport = awaitingReport(key), Discloses = discloses(key) };
                foreach (var (label, target) in moves(key)) node.Edges.Add(label, Intern(target));
                arena._nodes.Add(node);
            }
            return arena;
        }

        internal static OperArena Combine(OperModel model)
        {
            // Intern only reachable counter vectors (no mixed-radix product size or n_i + 1 overflow).
            var counters = new List<int[]>();
            var vectors = new Dictionary<int[], int>(new IntArrayComparer());
            int Intern(int[] v)
            {
                if (vectors.TryGetValue(v, out var id)) return id;
                id = counters.Count;
                vectors.Add(v, id);
                counters.Add(v);
                return id;
            }
            OperState initial = (model.Initial, null, 0, Intern(new int[model.Channels.Count]));

            // On-the-fly parallel composition. The reporter records exactly one pending occurrence,
            // which also identifies the sole G_bi (if any) in its (e,c) rather than (epsilon,c) phase.
            IEnumerable<(AbstractEvent, OperState)> Moves(OperState s)
            {
                if (s.Pending == null)
                {
                    foreach (var (input, target) in model.Next[s.Plant])
                        yield return (input, (target, input, s.Attacker, s.Counters));
                    yield break;
                }
                var source = model.ChannelOf[s.Pending];
                foreach (var report in model.Choices(s.Pending))
                {
                    var dest = model.ChannelOf[report];
                    var estimate = s.Attacker;
                    if (model.Bounds.ContainsKey(dest) && !model.Attacker.TryStep(estimate, report, out estimate)) continue;
                    // Algorithm 2: all other bound automata self-loop on this report.
                    var vector = s.Counters;
                    if (model.Bounds.TryGetValue(source, out var bound))
                    {
                        var count = counters[vector][source];
                        if (source != dest && count == bound) continue;
                        var next = source == dest ? 0 : count + 1;
                        if (next != count)
                        {
                            var v = (int[])counters[vector].Clone();
                            v[source] = next;
                            vector = Intern(v);
                        }
                    }
                    yield return (report, (s.Plant, null, estimate, vector));
                }
            }
            return Reachable(initial, s => s.Pending != null,
                s => s.Pending == null && model.Discloses(s.Plant, s.Attacker), Moves);
        }

        internal OperArena TrackProjection(OperModel model)
        {
            IEnumerable<(AbstractEvent, (int, int))> Moves((int Id, int Estimate) s)
            {
                var node = _nodes[s.Id];
                foreach (var (ev, target) in node.Edges)
                {
                    var estimate = s.Estimate;
                    if (node.AwaitingReport && model.Bounds.ContainsKey(model.ChannelOf[ev]) &&
                        !model.Projection.TryStep(estimate, ev, out estimate)) continue;
                    yield return (ev, (target, estimate));
                }
            }
            return Reachable((Id: 0, Estimate: 0), s => _nodes[s.Id].AwaitingReport, s => false, Moves);
        }

        internal OperArena Prune()
        {
            // Algorithm 3 as a backwards worklist: loss of ANY plant move or of the LAST report
            // propagates loss. Unreachable nodes cannot influence a reachable predecessor, so Ac
            // after each round is equivalent to a single reachable traversal at the fixed point.
            var predecessors = _nodes.Select(_ => new List<int>()).ToArray();
            var remaining = _nodes.Select(n => n.Edges.Count).ToArray();
            var lost = new bool[_nodes.Count];
            var queue = new Queue<int>();
            void Lose(int id)
            {
                if (lost[id]) return;
                lost[id] = true;
                queue.Enqueue(id);
            }
            for (var id = 0; id < _nodes.Count; id++)
            {
                var node = _nodes[id];
                foreach (var target in node.Edges.Values) predecessors[target].Add(id);
                if (node.Discloses || (node.AwaitingReport && remaining[id] == 0)) Lose(id);
            }
            while (queue.Count > 0)
                foreach (var pred in predecessors[queue.Dequeue()])
                    if (!_nodes[pred].AwaitingReport || --remaining[pred] == 0) Lose(pred);

            return lost[0] ? null : Reachable(0, id => _nodes[id].AwaitingReport, id => false,
                id => _nodes[id].Edges.Where(kv => !lost[kv.Value]).Select(kv => (kv.Key, kv.Value)));
        }

        internal DFA ToAutomaton(string name, OperModel model)
        {
            var states = _nodes.Select((n, i) => new State(n.AwaitingReport ? $"report{i}" : $"plant{i}", Marking.Marked)).ToArray();
            var transitions = _nodes.SelectMany((node, i) => node.Edges.Select(kv => new Transition(states[i],
                node.AwaitingReport ? model.Reports[kv.Key] : kv.Key, states[kv.Value])));
            return new DFA(transitions, states[0], name, model.Reports.Keys.Concat(model.Reports.Values));
        }

        internal Dictionary<(AbstractState, AbstractEvent), (AbstractState, AbstractEvent)> ExtractPolicy(
            string plantName, OperModel model, out DFA automaton)
        {
            var policy = new Dictionary<(AbstractState State, AbstractEvent Input), (AbstractState Next, AbstractEvent Report)>();
            var states = new Dictionary<int, State>();
            var queue = new Queue<int>();
            State Intern(int id)
            {
                if (states.TryGetValue(id, out var state)) return state;
                state = new State($"oper{states.Count}", Marking.Marked);
                states.Add(id, state);
                queue.Enqueue(id);
                return state;
            }
            var initial = Intern(0);
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                foreach (var (input, pending) in _nodes[id].Edges)
                {
                    var choices = _nodes[pending].Edges;
                    var report = choices.ContainsKey(input) ? input : model.Choices(input).First(choices.ContainsKey);
                    policy.Add((states[id], input), (Intern(choices[report]), report));
                }
            }
            automaton = new DFA(policy.Select(kv => new Transition(kv.Key.State, kv.Key.Input, kv.Value.Next)),
                initial, $"OPER({plantName})", model.ChannelOf.Keys);
            return policy;
        }
    }
}

partial class DeterministicFiniteAutomaton
{
    /// <summary>Synthesizes the multi-channel event-replacement policy of Reis, Carvalho and Moreira (IFAC 2024).</summary>
    /// <param name="secretStates">Plant states to conceal from the attacker.</param>
    /// <param name="channels">Ordered partition of all plant events into nonempty channels.</param>
    /// <param name="silenceBounds">Zero-based attacked channel indices and their nonnegative silence bounds.</param>
    /// <param name="enforcer">The synthesized policy and the paper's automata on success; otherwise null.</param>
    /// <returns>Whether a policy satisfying O1, O2 and O3 exists.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">Invalid channel partition, bound, or collection element.</exception>
    public bool SynthesizeMultiChannelEventReplacementOpacityEnforcer(IEnumerable<AbstractState> secretStates,
        IEnumerable<IEnumerable<AbstractEvent>> channels, IReadOnlyDictionary<int, int> silenceBounds,
        out MultiChannelEventReplacementOpacityEnforcer enforcer) =>
        OpacityObfuscationAlgorithms.SynthesizeMultiChannelEventReplacementOpacityEnforcer(this, secretStates,
            channels, silenceBounds, out enforcer);
}
