using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Builds the same single-component DFA as the internal transition-list constructor (same state order, initial
    /// state at index 0, same alphabet order), but indexes states and events with hash maps, so construction takes
    /// O(|delta| + |Q| + |Sigma|) expected time instead of O(|delta| * |Q|). Used by the EFA flattening and the TDES
    /// constructions, which produce large automata state by state.
    /// </summary>
    internal static DeterministicFiniteAutomaton FromTransitionList(IReadOnlyList<Transition> transitions,
        AbstractState initial, string name, IEnumerable<AbstractEvent> alphabet)
    {
        var dfa = new DeterministicFiniteAutomaton(1) { Name = name };

        var stateIndex = new Dictionary<AbstractState, int>();
        var states = new List<AbstractState>();
        void AddState(AbstractState s)
        {
            if (stateIndex.ContainsKey(s)) return;
            stateIndex[s] = states.Count;
            states.Add(s);
        }
        foreach (var t in transitions) { AddState(t.Origin); AddState(t.Destination); }
        AddState(initial);
        var statesArray = states.ToArray();
        var initialIdx = stateIndex[initial];
        if (initialIdx != 0)
        {
            (statesArray[0], statesArray[initialIdx]) = (statesArray[initialIdx], statesArray[0]);
            stateIndex[statesArray[0]] = 0;
            stateIndex[statesArray[initialIdx]] = initialIdx;
        }
        dfa._statesList.Add(statesArray);

        var triggers = transitions.Select(t => t.Trigger);
        if (alphabet != null) triggers = triggers.Concat(alphabet);
        dfa._eventsUnion = triggers.Distinct().OrderBy(i => i.Controllability).ToArray();
        var eventIndex = new Dictionary<AbstractEvent, int>();
        for (var i = 0; i < dfa._eventsUnion.Length; i++) eventIndex[dfa._eventsUnion[i]] = i;

        dfa._adjacencyList.Add(new AdjacencyMatrix(statesArray.Length, dfa._eventsUnion.Length));
        dfa._eventsList.Add(Enumerable.Repeat(true, dfa._eventsUnion.Length).ToArray());
        dfa.Size = statesArray.Length;
        dfa._bits[0] = 0;
        dfa._maxSize[0] = (1 << MinNumOfBits(statesArray.Length)) - 1;
        dfa._tupleSize = 1;

        var outgoing = new List<(int, int)>[statesArray.Length];
        foreach (var t in transitions)
        {
            var o = stateIndex[t.Origin];
            (outgoing[o] ??= new List<(int, int)>()).Add((eventIndex[t.Trigger], stateIndex[t.Destination]));
        }
        for (var i = 0; i < statesArray.Length; i++)
            dfa._adjacencyList[0].Add(i, outgoing[i]?.ToArray() ?? System.Array.Empty<(int, int)>());
        return dfa;
    }
}
