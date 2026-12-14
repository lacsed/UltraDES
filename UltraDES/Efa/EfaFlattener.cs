using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.Cif;

namespace UltraDES.Efa;

/// <summary>
/// Explicit expansion of an EFA system into an ordinary automaton over (location, valuation) states
/// (Sköldstam, Åkesson and Fabian, CDC 2007, doi:10.1109/CDC.2007.4434894).
/// </summary>
internal static class EfaFlattener
{
    internal const string OutOfRangeStateName = "<out_of_range>";

    public static DeterministicFiniteAutomaton Flatten(EfaCompiledSystem c, bool plantOnly, int maxStates)
    {
        var name = plantOnly ? "Plant" : "Specification";
        var included = Enumerable.Range(0, c.AutomatonCount).Where(a => !plantOnly || c.AutomatonRoles[a] == EfaRole.Plant).ToArray();
        var eventSet = Enumerable.Range(0, c.Events.Length).Where(e => included.Any(a => c.InAlphabet[a][e])).ToArray();
        var alphabet = eventSet.Select(e => c.Events[e]).ToArray();

        var init = c.InitialValuation();
        if (!Holds(c.PlantInvariants, init) || (!plantOnly && !Holds(c.SpecInvariants, init)))
            return Empty(name, alphabet);

        var states = new Dictionary<int[], State>(CifExplicit.IntArrayEqualityComparer.Instance);
        var queue = new Queue<int[]>();
        State MakeState(int[] val)
        {
            var marked = IsMarked(c, val, plantOnly);
            return new State(c.Format(val, plantOnly), marked ? Marking.Marked : Marking.Unmarked);
        }

        var initState = MakeState(init);
        states[init] = initState;
        queue.Enqueue(init);
        State sink = null;
        var transitions = new List<Transition>();
        var participants = eventSet.ToDictionary(e => e, e => included.Where(a => c.InAlphabet[a][e]).ToArray());

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            var curState = states[cur];
            foreach (var e in eventSet)
            {
                if (!Holds(c.PlantConditions[e], cur)) continue;
                if (!plantOnly && !Holds(c.SpecConditions[e], cur)) continue;

                var successors = new List<int[]>();
                var outOfRange = false;
                Expand(c, participants[e], e, cur, plantOnly, successors, ref outOfRange);

                int[] next = null;
                State nextState = null;
                foreach (var s in successors)
                {
                    if (next != null && !CifExplicit.IntArrayEqualityComparer.Instance.Equals(next, s))
                        throw new InvalidOperationException(
                            $"The EFA composition is nondeterministic: event '{c.Events[e]}' has several successors from state '{curState}'.");
                    next = s;
                }

                if (next != null)
                {
                    if (outOfRange)
                        throw new InvalidOperationException(
                            $"The EFA composition is nondeterministic: event '{c.Events[e]}' from state '{curState}' has an in-range and an out-of-range successor.");
                    if (!states.TryGetValue(next, out nextState))
                    {
                        if (states.Count >= maxStates)
                            throw new InvalidOperationException($"Flattening exceeded maxStates ({maxStates}).");
                        nextState = MakeState(next);
                        states[next] = nextState;
                        queue.Enqueue(next);
                    }
                }
                else if (outOfRange && plantOnly)
                {
                    sink ??= new State(OutOfRangeStateName, Marking.Unmarked);
                    nextState = sink;
                }

                if (nextState != null) transitions.Add(new Transition(curState, c.Events[e], nextState));
            }
        }

        return DeterministicFiniteAutomaton.FromTransitionList(transitions, initState, name, alphabet);
    }

    private static void Expand(EfaCompiledSystem c, int[] participants, int e, int[] cur, bool plantOnly,
        List<int[]> successors, ref bool outOfRange)
    {
        // Enabled transitions of every participant; any participant without one blocks the event.
        var choices = new List<EfaCompiledSystem.Edge>[participants.Length];
        for (var i = 0; i < participants.Length; i++)
        {
            var a = participants[i];
            List<EfaCompiledSystem.Edge> enabled = null;
            foreach (var edge in c.Edges[a][e])
            {
                if (edge.Source != cur[a] || edge.Guard.Evaluate(cur) == 0) continue;
                (enabled ??= new List<EfaCompiledSystem.Edge>()).Add(edge);
            }
            if (enabled == null) return;
            choices[i] = enabled;
        }

        var pick = new int[participants.Length];
        while (true)
        {
            var next = (int[])cur.Clone();
            var assigned = new Dictionary<int, int>();
            var consistent = true;
            var violated = false;
            for (var i = 0; i < participants.Length && consistent; i++)
            {
                var edge = choices[i][pick[i]];
                next[participants[i]] = edge.Target;
                foreach (var (slot, expr) in edge.Updates)
                {
                    int value;
                    try { value = expr.Evaluate(cur); }
                    catch (CifEvaluationException) { violated = true; continue; }
                    if (assigned.TryGetValue(slot, out var other) && other != value) { consistent = false; break; }
                    assigned[slot] = value;
                    var variable = c.Variables[slot - c.AutomatonCount];
                    if (value < variable.Lower || value > variable.Upper) violated = true;
                    else next[slot] = value;
                }
            }

            if (consistent)
            {
                if (violated) outOfRange = true;
                else if (Holds(c.PlantInvariants, next) && (plantOnly || Holds(c.SpecInvariants, next)))
                    successors.Add(next);
            }

            var pos = 0;
            while (pos < pick.Length && pick[pos] == choices[pos].Count - 1) { pick[pos] = 0; pos++; }
            if (pos == pick.Length) break;
            pick[pos]++;
        }
    }

    private static bool IsMarked(EfaCompiledSystem c, int[] val, bool plantOnly)
    {
        for (var a = 0; a < c.AutomatonCount; a++)
        {
            if (plantOnly && c.AutomatonRoles[a] != EfaRole.Plant) continue;
            if (!c.Automata[a].IsMarked(c.Automata[a].Locations[val[a]])) return false;
        }
        for (var v = 0; v < c.Variables.Length; v++)
        {
            if (plantOnly && c.VariableRoles[v] != EfaRole.Plant) continue;
            if (!c.Variables[v].IsMarkedValue(val[c.AutomatonCount + v])) return false;
        }
        return plantOnly || Holds(c.MarkingConditions, val);
    }

    private static bool Holds(List<CifExpression> predicates, int[] val)
    {
        for (var i = 0; i < predicates.Count; i++)
            if (predicates[i].Evaluate(val) == 0) return false;
        return true;
    }

    private static DeterministicFiniteAutomaton Empty(string name, AbstractEvent[] alphabet)
    {
        var dummy = new State("<empty>", Marking.Unmarked);
        return new DeterministicFiniteAutomaton(Array.Empty<Transition>(), dummy, name, alphabet).Trim;
    }
}
