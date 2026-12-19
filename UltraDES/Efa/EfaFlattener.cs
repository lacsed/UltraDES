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

    // One participant per (automaton, event), private to a single flattening run.
    private sealed class Participant
    {
        public readonly int Automaton;
        public readonly Dictionary<int, List<EfaCompiledSystem.Edge>> BySource = new();
        public readonly List<EfaCompiledSystem.Edge> Enabled = new();
        public int Pick;

        public Participant(EfaCompiledSystem c, int a, int e)
        {
            Automaton = a;
            foreach (var edge in c.Edges[a][e])
            {
                if (!BySource.TryGetValue(edge.Source, out var edges))
                    BySource[edge.Source] = edges = new List<EfaCompiledSystem.Edge>();
                edges.Add(edge);
            }
        }
    }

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
        var queue = new Queue<(int[] Valuation, State State)>();
        State MakeState(int[] val)
        {
            var marked = IsMarked(c, val, plantOnly);
            return new State(c.Format(val, plantOnly), marked ? Marking.Marked : Marking.Unmarked);
        }

        var initState = MakeState(init);
        states[init] = initState;
        queue.Enqueue((init, initState));
        State sink = null;
        var transitions = new List<Transition>();
        var participants = new Participant[c.Events.Length][];
        foreach (var e in eventSet)
            participants[e] = included.Where(a => c.InAlphabet[a][e]).Select(a => new Participant(c, a, e)).ToArray();
        var candidate = new int[c.SlotCount];
        var next = new int[c.SlotCount];
        var assigned = new bool[c.SlotCount];

        while (queue.Count > 0)
        {
            var (cur, curState) = queue.Dequeue();
            foreach (var e in eventSet)
            {
                if (!Holds(c.PlantConditions[e], cur)) continue;
                if (!plantOnly && !Holds(c.SpecConditions[e], cur)) continue;

                var (found, outOfRange) = Expand(c, participants[e], e, cur, curState, plantOnly, candidate, next, assigned);
                State nextState = null;
                if (found)
                {
                    if (outOfRange)
                        throw new InvalidOperationException(
                            $"The EFA composition is nondeterministic: event '{c.Events[e]}' from state '{curState}' has an in-range and an out-of-range successor.");
                    if (!states.TryGetValue(next, out nextState))
                    {
                        if (states.Count >= maxStates)
                            throw new InvalidOperationException($"Flattening exceeded maxStates ({maxStates}).");
                        var snapshot = (int[])next.Clone();
                        nextState = MakeState(snapshot);
                        states[snapshot] = nextState;
                        queue.Enqueue((snapshot, nextState));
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

    private static (bool Found, bool OutOfRange) Expand(EfaCompiledSystem c, Participant[] participants,
        int e, int[] cur, State curState, bool plantOnly, int[] candidate, int[] next, bool[] assigned)
    {
        // Enabled transitions of every participant; any participant without one blocks the event.
        foreach (var p in participants)
        {
            if (!p.BySource.TryGetValue(cur[p.Automaton], out var edges)) return (false, false);
            p.Enabled.Clear();
            p.Pick = 0;
            foreach (var edge in edges)
                if (edge.Guard.Evaluate(cur) != 0) p.Enabled.Add(edge);
            if (p.Enabled.Count == 0) return (false, false);
        }

        var found = false;
        var outOfRange = false;
        while (true)
        {
            // Preserve the first valid successor for comparison with later combinations.
            var target = found ? candidate : next;
            Array.Copy(cur, target, cur.Length);
            Array.Clear(assigned, 0, assigned.Length);
            var consistent = true;
            var violated = false;
            for (var i = 0; i < participants.Length && consistent; i++)
            {
                var p = participants[i];
                var edge = p.Enabled[p.Pick];
                target[p.Automaton] = edge.Target;
                foreach (var (slot, expr) in edge.Updates)
                {
                    int value;
                    try { value = expr.Evaluate(cur); }
                    catch (CifEvaluationException) { violated = true; continue; }
                    if (assigned[slot] && target[slot] != value) { consistent = false; break; }
                    assigned[slot] = true;
                    target[slot] = value;
                    var variable = c.Variables[slot - c.AutomatonCount];
                    if (value < variable.Lower || value > variable.Upper) violated = true;
                }
            }

            if (consistent)
            {
                if (violated) outOfRange = true;
                else if (Holds(c.PlantInvariants, target) && (plantOnly || Holds(c.SpecInvariants, target)))
                {
                    if (found && !CifExplicit.IntArrayEqualityComparer.Instance.Equals(next, target))
                        throw new InvalidOperationException(
                            $"The EFA composition is nondeterministic: event '{c.Events[e]}' has several successors from state '{curState}'.");
                    found = true;
                }
            }

            // Advance the Cartesian product of enabled edges, first participant fastest.
            var pos = 0;
            for (; pos < participants.Length; pos++)
            {
                var p = participants[pos];
                if (++p.Pick < p.Enabled.Count) break;
                p.Pick = 0;
            }
            if (pos == participants.Length) return (found, outOfRange);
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
