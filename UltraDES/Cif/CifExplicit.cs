using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UltraDES.Cif;

/// <summary>
/// Explicit (enumerative) state-space construction for small elaborated <see cref="CifModel"/> instances,
/// intended for validation and comparison against explicit supervisory control algorithms in
/// <see cref="DeterministicFiniteAutomaton"/>.
/// </summary>
/// <remarks>
/// <para>
/// Global states are expanded over full variable valuations and formatted into <see cref="State"/> aliases.
/// A process-wide, thread-safe event cache (<see cref="ToEvent(CifEvent)"/>) is shared with
/// <see cref="CifSymbolicSupervisor.ToDeterministicFiniteAutomaton(int)"/> so explicit and symbolic outputs use
/// identical <see cref="AbstractEvent"/> object instances.
/// </para>
/// <para>
/// Reference: Eclipse ESCET documentation, "CIF language reference" and "CIF data-based synthesis tool",
/// https://eclipse.dev/escet/cif/ (version 0.9).
/// </para>
/// </remarks>
public static class CifExplicit
{
    private static readonly ConcurrentDictionary<(string Name, bool IsControllable), Event> EventCache = new();

    /// <summary>
    /// Converts a <see cref="CifEvent"/> to its cached UltraDES <see cref="AbstractEvent"/> (<see cref="Event"/>) instance.
    /// </summary>
    /// <remarks>
    /// Backed by a thread-safe static <see cref="ConcurrentDictionary{TKey, TValue}"/> keyed by
    /// <c>(e.Name, e.IsControllable)</c>, so any two events sharing name and controllability across
    /// <see cref="CifExplicit"/> and <see cref="CifSymbolicSupervisor.ToDeterministicFiniteAutomaton(int)"/> resolve
    /// to the same <see cref="Event"/> instance in <c>O(1)</c> amortized time. Cached entries live for the lifetime
    /// of the process.
    /// </remarks>
    /// <param name="e">The elaborated CIF event to convert. Must not be <c>null</c>.</param>
    /// <returns>
    /// The cached UltraDES <see cref="Event"/> instance whose alias is <see cref="CifEvent.Name"/> and whose
    /// controllability matches <see cref="CifEvent.IsControllable"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="e"/> is <c>null</c>.</exception>
    public static AbstractEvent ToEvent(CifEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        return EventCache.GetOrAdd(
            (e.Name, e.IsControllable),
            static key => new Event(
                key.Name,
                key.IsControllable ? Controllability.Controllable : Controllability.Uncontrollable));
    }

    /// <summary>
    /// Enumerates the reachable global state space of a small elaborated <see cref="CifModel"/> and builds explicit
    /// <see cref="DeterministicFiniteAutomaton"/> representations of its plant and specification over full variable valuations.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Algorithm.</b> First, initial valuations satisfying all automaton <see cref="CifAutomaton.InitialPredicate"/>,
    /// <see cref="CifModel.AdditionalInitialPredicates"/>, and plant state invariants are found by flattening top-level
    /// conjunctions, pruning single-variable domains, and backtracking until at most two solutions are discovered
    /// (models with multiple initial valuations are rejected). Two breadth-first searches then build the reachable
    /// global DFAs for <c>Plant</c> and (if the unique initial valuation also satisfies all requirement/supervisor
    /// state invariants) <c>Specification</c>.
    /// </para>
    /// <para>
    /// <b>Plant</b> is the synchronous product of all automata in <paramref name="model"/> (with requirement and
    /// supervisor automata treated as monitoring their entire alphabet so they track state without blocking events),
    /// restricted by plant state invariants and plant state-event invariants only. Transitions whose discrete-variable
    /// updates evaluate outside a variable's domain (or raise <see cref="CifEvaluationException"/>) are redirected to
    /// a shared unmarked sink state named <c>"&lt;out_of_range&gt;"</c>, which is omitted from the specification.
    /// </para>
    /// <para>
    /// <b>Specification</b> is the same synchronous product with all requirements enforced: requirement and supervisor
    /// automata block events in their alphabet that they do not explicitly monitor, requirement/supervisor state-event
    /// invariants restrict their events, and states violating requirement/supervisor state invariants or update
    /// integer-range bounds are omitted together with transitions leading to them.
    /// </para>
    /// <para>
    /// Both automata share the same marking predicate (conjunction of all automaton <see cref="CifAutomaton.MarkedPredicate"/>
    /// and <see cref="CifModel.AdditionalMarkedPredicates"/>), format global states as <c>"|"</c>-separated variable
    /// valuations, and share the cached <see cref="AbstractEvent"/> objects produced by <see cref="ToEvent(CifEvent)"/>.
    /// Neither <paramref name="model"/> nor its components are mutated.
    /// </para>
    /// <para>
    /// <b>Complexity.</b> Initial-state backtracking takes worst-case <c>O(Prod_v |D_v|)</c> time over the pruned
    /// variable domains. Each breadth-first search visits at most <c>|Q| &lt;= maxStates</c> states in
    /// <c>O(|Q| * |Sigma| * (|A| + |E_avg| + |I|))</c> time (excluding expression-tree depth) and
    /// <c>O(|Q| * |V| + |delta|)</c> space, where <c>|V|</c> is the number of variables, <c>|Sigma|</c> is the number
    /// of events, <c>|A|</c> is the number of automata, <c>|E_avg|</c> is the average number of candidate edges per
    /// event, <c>|I|</c> is the number of invariants, and <c>|delta|</c> is the number of discovered transitions.
    /// </para>
    /// </remarks>
    /// <param name="model">The elaborated CIF model to expand. Must not be <c>null</c>.</param>
    /// <param name="maxStates">
    /// Maximum number of reachable states permitted in either returned DFA (including the <c>"&lt;out_of_range&gt;"</c>
    /// sink state in <c>Plant</c>, if created). Must be strictly positive; defaults to <c>1_000_000</c>.
    /// </param>
    /// <returns>
    /// A tuple containing newly constructed <c>Plant</c> and <c>Specification</c> DFAs named <c>"Plant"</c> and
    /// <c>"Specification"</c>. If no valid initial valuation exists, both DFAs are empty; if the unique initial
    /// valuation violates a requirement/supervisor state invariant, <c>Specification</c> is empty while <c>Plant</c>
    /// is still constructed.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxStates"/> is less than or equal to zero.</exception>
    /// <exception cref="NotSupportedException">
    /// More than one initial valuation satisfies the model's initial predicates and plant state invariants.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// An automaton has nondeterministic transitions on an event from a reachable state, an update targets a variable
    /// not owned by its declaring automaton, or the reachable state count in either DFA exceeds <paramref name="maxStates"/>.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Evaluating an initial predicate, marked predicate, edge guard, or invariant fails at runtime (for example, due to
    /// division by zero or signed 32-bit integer overflow).
    /// </exception>
    public static (DeterministicFiniteAutomaton Plant, DeterministicFiniteAutomaton Specification)
        ToPlantAndSpecification(CifModel model, int maxStates = 1_000_000)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        if (maxStates <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStates), maxStates, "maxStates must be positive.");

        var allEvents = new AbstractEvent[model.Events.Count];
        for (var i = 0; i < model.Events.Count; i++)
            allEvents[i] = ToEvent(model.Events[i]);

        // Pre-index invariants and automaton event participation.
        var plantStateInvs = new List<CifExpression>();
        var reqStateInvs = new List<CifExpression>();
        var plantEventInvs = new List<CifExpression>[model.Events.Count];
        var reqEventInvs = new List<CifExpression>[model.Events.Count];
        for (var i = 0; i < model.Events.Count; i++)
        {
            plantEventInvs[i] = new List<CifExpression>();
            reqEventInvs[i] = new List<CifExpression>();
        }

        for (var i = 0; i < model.Invariants.Count; i++)
        {
            var inv = model.Invariants[i];
            if (inv.Event == null)
            {
                if (inv.Kind == CifComponentKind.Plant) plantStateInvs.Add(inv.Predicate);
                else reqStateInvs.Add(inv.Predicate);
            }
            else
            {
                if (inv.Kind == CifComponentKind.Plant) plantEventInvs[inv.Event.Index].Add(inv.Predicate);
                else reqEventInvs[inv.Event.Index].Add(inv.Predicate);
            }
        }

        // Find initial valuations satisfying all InitialPredicates, AdditionalInitialPredicates, and plant state invariants.
        var initialValuations = FindInitialValuations(model, plantStateInvs, maxResults: 2);
        if (initialValuations.Count > 1)
            throw new NotSupportedException(
                "CifExplicit.ToPlantAndSpecification does not support CIF models with multiple initial valuations.");

        if (initialValuations.Count == 0)
        {
            return (CreateEmptyDfa("Plant", allEvents), CreateEmptyDfa("Specification", allEvents));
        }

        var initVal = initialValuations[0];

        // Pre-index automata participating in each event and their edges per event.
        var eventCount = model.Events.Count;
        var autCount = model.Automata.Count;
        var autsForEvent = new List<int>[eventCount];
        for (var e = 0; e < eventCount; e++) autsForEvent[e] = new List<int>();

        var isMonitored = new HashSet<int>[autCount];
        var edgesByAutAndEvent = new Dictionary<int, List<CifEdge>>[autCount];
        for (var a = 0; a < autCount; a++)
        {
            var aut = model.Automata[a];
            isMonitored[a] = new HashSet<int>();
            for (var i = 0; i < aut.Monitors.Count; i++)
                isMonitored[a].Add(aut.Monitors[i].Index);

            for (var i = 0; i < aut.Alphabet.Count; i++)
                autsForEvent[aut.Alphabet[i].Index].Add(a);

            var edgeMap = new Dictionary<int, List<CifEdge>>();
            for (var i = 0; i < aut.Edges.Count; i++)
            {
                var edge = aut.Edges[i];
                if (!edgeMap.TryGetValue(edge.Event.Index, out var list))
                {
                    list = new List<CifEdge>();
                    edgeMap[edge.Event.Index] = list;
                }
                list.Add(edge);
            }
            edgesByAutAndEvent[a] = edgeMap;
        }

        var plant = BuildExplicitDfa(
            model,
            allEvents,
            initVal,
            applyRequirements: false,
            plantStateInvs,
            reqStateInvs,
            plantEventInvs,
            reqEventInvs,
            autsForEvent,
            isMonitored,
            edgesByAutAndEvent,
            maxStates,
            "Plant");

        DeterministicFiniteAutomaton spec;
        if (!SatisfiesAll(reqStateInvs, initVal))
        {
            spec = CreateEmptyDfa("Specification", allEvents);
        }
        else
        {
            spec = BuildExplicitDfa(
                model,
                allEvents,
                initVal,
                applyRequirements: true,
                plantStateInvs,
                reqStateInvs,
                plantEventInvs,
                reqEventInvs,
                autsForEvent,
                isMonitored,
                edgesByAutAndEvent,
                maxStates,
                "Specification");
        }

        return (plant, spec);
    }

    private static DeterministicFiniteAutomaton BuildExplicitDfa(
        CifModel model,
        AbstractEvent[] allEvents,
        int[] initVal,
        bool applyRequirements,
        List<CifExpression> plantStateInvs,
        List<CifExpression> reqStateInvs,
        List<CifExpression>[] plantEventInvs,
        List<CifExpression>[] reqEventInvs,
        List<int>[] autsForEvent,
        HashSet<int>[] isMonitored,
        Dictionary<int, List<CifEdge>>[] edgesByAutAndEvent,
        int maxStates,
        string name)
    {
        var initState = CreateState(model, initVal);
        var visited = new Dictionary<int[], State>(IntArrayEqualityComparer.Instance)
        {
            [initVal] = initState
        };

        var queue = new Queue<(int[] Val, State State)>();
        queue.Enqueue((initVal, initState));

        var transitions = new List<Transition>();
        State outOfRangeState = null;

        while (queue.Count > 0)
        {
            var (curVal, curState) = queue.Dequeue();

            for (var evIdx = 0; evIdx < model.Events.Count; evIdx++)
            {
                var involved = autsForEvent[evIdx];
                if (involved.Count == 0) continue;

                if (!SatisfiesAll(plantEventInvs[evIdx], curVal)) continue;
                if (applyRequirements && !SatisfiesAll(reqEventInvs[evIdx], curVal)) continue;

                // Evaluate each involved automaton's local transition(s) for evIdx.
                var blocked = false;
                var rangeViolation = false;
                var nextVal = (int[])curVal.Clone();

                for (var idx = 0; idx < involved.Count; idx++)
                {
                    var a = involved[idx];
                    var aut = model.Automata[a];
                    var curLoc = curVal[aut.LocationVariable.Index];

                    List<CifEdge> enabledEdges = null;
                    if (edgesByAutAndEvent[a].TryGetValue(evIdx, out var candidateEdges))
                    {
                        for (var j = 0; j < candidateEdges.Count; j++)
                        {
                            var edge = candidateEdges[j];
                            if (edge.Source != curLoc) continue;
                            if (edge.Guard.Evaluate(curVal) != 0)
                            {
                                enabledEdges ??= new List<CifEdge>(1);
                                enabledEdges.Add(edge);
                            }
                        }
                    }

                    if (enabledEdges == null || enabledEdges.Count == 0)
                    {
                        // Requirement automata act as monitoring plants in Plant mode.
                        var effectivelyMonitored =
                            (!applyRequirements && aut.Kind != CifComponentKind.Plant) ||
                            isMonitored[a].Contains(evIdx);

                        if (!effectivelyMonitored)
                        {
                            blocked = true;
                            break;
                        }
                        // Self-loop: automaton variables remain unchanged.
                        continue;
                    }

                    // Apply enabled edge(s), checking determinism and integer ranges.
                    int[] firstLocalTarget = null;
                    var firstLocalOutOfRange = false;

                    for (var j = 0; j < enabledEdges.Count; j++)
                    {
                        var edge = enabledEdges[j];
                        var localOutOfRange = false;

                        if (j == 0)
                        {
                            firstLocalTarget = ExtractAutomatonValues(aut, curVal);
                            firstLocalTarget[0] = edge.Target;
                            for (var u = 0; u < edge.Updates.Count; u++)
                            {
                                var upd = edge.Updates[u];
                                if (!TryEvalUpdateInRange(upd, curVal, out var newV))
                                {
                                    localOutOfRange = true;
                                    break;
                                }
                                SetLocalAutomatonValue(aut, firstLocalTarget, upd.Variable, newV);
                            }
                            firstLocalOutOfRange = localOutOfRange;
                        }
                        else
                        {
                            var otherTarget = ExtractAutomatonValues(aut, curVal);
                            otherTarget[0] = edge.Target;
                            for (var u = 0; u < edge.Updates.Count; u++)
                            {
                                var upd = edge.Updates[u];
                                if (!TryEvalUpdateInRange(upd, curVal, out var newV))
                                {
                                    localOutOfRange = true;
                                    break;
                                }
                                SetLocalAutomatonValue(aut, otherTarget, upd.Variable, newV);
                            }

                            if (localOutOfRange || firstLocalOutOfRange)
                            {
                                firstLocalOutOfRange = true;
                            }
                            else if (!IntArrayEqualityComparer.Instance.Equals(firstLocalTarget, otherTarget))
                            {
                                throw new InvalidOperationException(
                                    $"Nondeterministic transition on event '{model.Events[evIdx].Name}' in automaton '{aut.Name}'.");
                            }
                        }
                    }

                    if (firstLocalOutOfRange)
                    {
                        rangeViolation = true;
                    }
                    else
                    {
                        ApplyLocalAutomatonValues(aut, nextVal, firstLocalTarget);
                    }
                }

                if (blocked) continue;

                if (rangeViolation)
                {
                    if (applyRequirements) continue; // Out-of-range states are removed in Specification.

                    if (outOfRangeState == null)
                    {
                        if (visited.Count >= maxStates)
                            throw new InvalidOperationException(
                                $"Explicit state enumeration exceeded maxStates ({maxStates}).");
                        outOfRangeState = new State("<out_of_range>", Marking.Unmarked);
                    }
                    transitions.Add(new Transition(curState, allEvents[evIdx], outOfRangeState));
                    continue;
                }

                if (!SatisfiesAll(plantStateInvs, nextVal)) continue;
                if (applyRequirements && !SatisfiesAll(reqStateInvs, nextVal)) continue;

                if (!visited.TryGetValue(nextVal, out var nextState))
                {
                    var totalStates = visited.Count + (outOfRangeState != null ? 1 : 0);
                    if (totalStates >= maxStates)
                        throw new InvalidOperationException(
                            $"Explicit state enumeration exceeded maxStates ({maxStates}).");

                    nextState = CreateState(model, nextVal);
                    visited[nextVal] = nextState;
                    queue.Enqueue((nextVal, nextState));
                }

                transitions.Add(new Transition(curState, allEvents[evIdx], nextState));
            }
        }

        return new DeterministicFiniteAutomaton(transitions, initState, name, allEvents);
    }

    private static DeterministicFiniteAutomaton CreateEmptyDfa(string name, AbstractEvent[] allEvents)
    {
        var dummy = new State("<empty>", Marking.Unmarked);
        var dfa = new DeterministicFiniteAutomaton(Array.Empty<Transition>(), dummy, name, allEvents);
        return dfa.Trim;
    }

    private static List<int[]> FindInitialValuations(
        CifModel model,
        List<CifExpression> plantStateInvs,
        int maxResults)
    {
        var varCount = model.Variables.Count;

        // Collect all conjunct predicates that an initial valuation must satisfy.
        var conjuncts = new List<CifExpression>();
        for (var i = 0; i < model.Automata.Count; i++)
            FlattenAnd(model.Automata[i].InitialPredicate, conjuncts);
        for (var i = 0; i < model.AdditionalInitialPredicates.Count; i++)
            FlattenAnd(model.AdditionalInitialPredicates[i], conjuncts);
        for (var i = 0; i < plantStateInvs.Count; i++)
            FlattenAnd(plantStateInvs[i], conjuncts);

        // Compute candidate values per variable using single-variable predicates.
        var domains = new List<int>[varCount];
        for (var v = 0; v < varCount; v++)
        {
            var cifVar = model.Variables[v];
            var list = new List<int>(cifVar.DomainSize);
            for (var val = cifVar.Lower; val <= cifVar.Upper; val++)
                list.Add(val);
            domains[v] = list;
        }

        // Partition conjuncts by their highest referenced variable index (after filtering single-var conjuncts).
        var varSet = new HashSet<int>();
        var checksAtLevel = new List<CifExpression>[varCount + 1];
        for (var i = 0; i <= varCount; i++) checksAtLevel[i] = new List<CifExpression>();

        var probe = new int[varCount];
        for (var c = 0; c < conjuncts.Count; c++)
        {
            var expr = conjuncts[c];
            varSet.Clear();
            CifBddExpressionCompiler.CollectVariables(expr, varSet);
            if (varSet.Count == 0)
            {
                if (expr.Evaluate(probe) == 0)
                    return new List<int[]>();
                continue;
            }

            if (varSet.Count == 1)
            {
                var singleVar = -1;
                foreach (var idx in varSet) singleVar = idx;

                var dom = domains[singleVar];
                var filtered = new List<int>(dom.Count);
                for (var j = 0; j < dom.Count; j++)
                {
                    probe[singleVar] = dom[j];
                    if (expr.Evaluate(probe) != 0)
                        filtered.Add(dom[j]);
                }
                domains[singleVar] = filtered;
                if (filtered.Count == 0)
                    return new List<int[]>();
                continue;
            }

            var maxVar = -1;
            foreach (var idx in varSet)
                if (idx > maxVar) maxVar = idx;
            checksAtLevel[maxVar].Add(expr);
        }

        var results = new List<int[]>();
        var current = new int[varCount];

        void Backtrack(int vIdx)
        {
            if (results.Count >= maxResults) return;
            if (vIdx == varCount)
            {
                results.Add((int[])current.Clone());
                return;
            }

            var dom = domains[vIdx];
            var checks = checksAtLevel[vIdx];
            for (var i = 0; i < dom.Count; i++)
            {
                current[vIdx] = dom[i];
                var ok = true;
                for (var c = 0; c < checks.Count; c++)
                {
                    if (checks[c].Evaluate(current) == 0)
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                {
                    Backtrack(vIdx + 1);
                    if (results.Count >= maxResults) return;
                }
            }
        }

        Backtrack(0);
        return results;
    }

    private static void FlattenAnd(CifExpression expr, List<CifExpression> output)
    {
        if (expr is CifBinaryExpression b && b.Op == CifBinaryOperator.And)
        {
            FlattenAnd(b.Left, output);
            FlattenAnd(b.Right, output);
            return;
        }
        output.Add(expr);
    }

    private static bool SatisfiesAll(List<CifExpression> predicates, int[] valuation)
    {
        for (var i = 0; i < predicates.Count; i++)
            if (predicates[i].Evaluate(valuation) == 0)
                return false;
        return true;
    }

    private static int[] ExtractAutomatonValues(CifAutomaton aut, int[] fullValuation)
    {
        var arr = new int[1 + aut.DiscreteVariables.Count];
        arr[0] = fullValuation[aut.LocationVariable.Index];
        for (var i = 0; i < aut.DiscreteVariables.Count; i++)
            arr[i + 1] = fullValuation[aut.DiscreteVariables[i].Index];
        return arr;
    }

    private static void SetLocalAutomatonValue(CifAutomaton aut, int[] localValues, CifVariable target, int value)
    {
        for (var i = 0; i < aut.DiscreteVariables.Count; i++)
        {
            if (aut.DiscreteVariables[i].Index == target.Index)
            {
                localValues[i + 1] = value;
                return;
            }
        }
        throw new InvalidOperationException(
            $"Update target variable '{target.Name}' does not belong to automaton '{aut.Name}'.");
    }

    private static void ApplyLocalAutomatonValues(CifAutomaton aut, int[] fullValuation, int[] localValues)
    {
        fullValuation[aut.LocationVariable.Index] = localValues[0];
        for (var i = 0; i < aut.DiscreteVariables.Count; i++)
            fullValuation[aut.DiscreteVariables[i].Index] = localValues[i + 1];
    }

    internal static bool TryEvalUpdateInRange(CifUpdate update, IReadOnlyList<int> curVal, out int newValue)
    {
        try
        {
            newValue = update.Value.Evaluate(curVal);
        }
        catch (CifEvaluationException)
        {
            newValue = 0;
            return false;
        }

        return newValue >= update.Variable.Lower && newValue <= update.Variable.Upper;
    }

    internal static bool IsMarkedValuation(CifModel model, IReadOnlyList<int> valuation)
    {
        for (var i = 0; i < model.Automata.Count; i++)
            if (model.Automata[i].MarkedPredicate.Evaluate(valuation) == 0)
                return false;
        for (var i = 0; i < model.AdditionalMarkedPredicates.Count; i++)
            if (model.AdditionalMarkedPredicates[i].Evaluate(valuation) == 0)
                return false;
        return true;
    }

    internal static State CreateState(CifModel model, IReadOnlyList<int> valuation) =>
        new State(FormatValuation(model, valuation), IsMarkedValuation(model, valuation) ? Marking.Marked : Marking.Unmarked);

    internal static string FormatValuation(CifModel model, IReadOnlyList<int> valuation)
    {
        var count = model.Variables.Count;
        if (count == 0) return "()";

        var sb = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            if (i > 0) sb.Append('|');
            var v = model.Variables[i];
            var val = valuation[i];
            if (v.IsLocationVariable)
            {
                var locName = v.ValueNames != null && val >= 0 && val < v.ValueNames.Count
                    ? v.ValueNames[val]
                    : val.ToString(CultureInfo.InvariantCulture);
                sb.Append(v.Name);
                if (!string.IsNullOrEmpty(locName))
                {
                    sb.Append('.');
                    sb.Append(locName);
                }
            }
            else if (v.IsBoolean)
            {
                sb.Append(v.Name);
                sb.Append('=');
                sb.Append(val != 0 ? "true" : "false");
            }
            else if (v.ValueNames != null)
            {
                sb.Append(v.Name);
                sb.Append('=');
                var idx = val - v.Lower;
                sb.Append(idx >= 0 && idx < v.ValueNames.Count
                    ? v.ValueNames[idx]
                    : val.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(v.Name);
                sb.Append('=');
                sb.Append(val.ToString(CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }

    internal sealed class IntArrayEqualityComparer : IEqualityComparer<int[]>
    {
        public static readonly IntArrayEqualityComparer Instance = new();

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
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < obj.Length; i++)
                    hash = hash * 31 + obj[i];
                return hash;
            }
        }
    }
}
