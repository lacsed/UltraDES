using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES.Tests;

internal static class AutomataTestHelpers
{
    public static Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>> BuildTransitionMap(DFA dfa)
    {
        var map = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>();
        foreach (var s in dfa.States)
            map[s] = new Dictionary<AbstractEvent, AbstractState>();

        foreach (var t in dfa.Transitions)
        {
            if (!map.TryGetValue(t.Origin, out var inner))
            {
                inner = new Dictionary<AbstractEvent, AbstractState>();
                map[t.Origin] = inner;
            }
            inner[t.Trigger] = t.Destination;
        }

        return map;
    }

    public static (bool defined, bool marked) RunWord(DFA dfa, params AbstractEvent[] word) =>
        RunWord(dfa, (IReadOnlyList<AbstractEvent>)word);

    public static (bool defined, bool marked) RunWord(DFA dfa, IReadOnlyList<AbstractEvent> word)
    {
        if (dfa.Size == 0 || dfa.InitialState == null)
            return (false, false);

        var trans = BuildTransitionMap(dfa);
        var current = dfa.InitialState;
        if (!trans.ContainsKey(current))
            return (false, false);

        for (var i = 0; i < word.Count; i++)
        {
            if (!trans.TryGetValue(current, out var outgoing) || !outgoing.TryGetValue(word[i], out var next))
                return (false, false);
            current = next;
        }

        return (true, current.IsMarked);
    }

    /// <summary>
    /// Verifies exact (L, L_m)-language equivalence between two DFAs via bisimulation BFS
    /// from their initial states. Handles empty DFAs (Size == 0).
    /// </summary>
    public static bool AreLanguageEquivalent(DFA a, DFA b)
    {
        var aEmpty = a.Size == 0 || a.InitialState == null;
        var bEmpty = b.Size == 0 || b.InitialState == null;
        if (aEmpty && bEmpty) return true;
        if (aEmpty != bEmpty) return false;

        var events = a.Events.Union(b.Events).Distinct().ToArray();
        var transA = BuildTransitionMap(a);
        var transB = BuildTransitionMap(b);

        if (!transA.ContainsKey(a.InitialState!) || !transB.ContainsKey(b.InitialState!))
            return false;

        var visited = new HashSet<(AbstractState, AbstractState)>();
        var queue = new Queue<(AbstractState, AbstractState)>();
        var start = (a.InitialState!, b.InitialState!);
        visited.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var (qa, qb) = queue.Dequeue();
            if (qa.IsMarked != qb.IsMarked)
                return false;

            var outA = transA[qa];
            var outB = transB[qb];

            foreach (var e in events)
            {
                var hasA = outA.TryGetValue(e, out var nextA);
                var hasB = outB.TryGetValue(e, out var nextB);
                if (hasA != hasB)
                    return false;

                if (hasA)
                {
                    var pair = (nextA!, nextB!);
                    if (visited.Add(pair))
                        queue.Enqueue(pair);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Independent ground-truth epsilon-NFA simulator using textbook epsilon-closure
    /// and subset stepping. Returns (defined, marked) for the given word.
    /// </summary>
    public static (bool defined, bool marked) RunNfaWord(NFA nfa, IReadOnlyList<AbstractEvent> word)
    {
        var byOrigin = new Dictionary<AbstractState, List<(AbstractEvent trigger, AbstractState dest)>>();
        foreach (var t in nfa.Transitions)
        {
            if (!byOrigin.TryGetValue(t.Origin, out var list))
            {
                list = new List<(AbstractEvent, AbstractState)>();
                byOrigin[t.Origin] = list;
            }
            list.Add((t.Trigger, t.Destination));
        }

        HashSet<AbstractState> EpsilonClosure(IEnumerable<AbstractState> seeds)
        {
            var closure = new HashSet<AbstractState>(seeds);
            var stack = new Stack<AbstractState>(closure);
            while (stack.Count > 0)
            {
                var q = stack.Pop();
                if (!byOrigin.TryGetValue(q, out var edges)) continue;
                foreach (var (ev, dest) in edges)
                {
                    if (ev == Epsilon.EpsilonEvent && closure.Add(dest))
                        stack.Push(dest);
                }
            }
            return closure;
        }

        var current = EpsilonClosure(new[] { nfa.InitialState });
        foreach (var e in word)
        {
            var nextSeeds = new HashSet<AbstractState>();
            foreach (var q in current)
            {
                if (!byOrigin.TryGetValue(q, out var edges)) continue;
                foreach (var (ev, dest) in edges)
                {
                    if (ev == e)
                        nextSeeds.Add(dest);
                }
            }

            if (nextSeeds.Count == 0)
                return (false, false);

            current = EpsilonClosure(nextSeeds);
        }

        return (true, current.Any(q => q.IsMarked));
    }

    public static (bool defined, bool marked) RunNfaWord(NFA nfa, params AbstractEvent[] word) =>
        RunNfaWord(nfa, (IReadOnlyList<AbstractEvent>)word);

    /// <summary>
    /// Enumerates all words over alphabet of length 0..maxLen (inclusive).
    /// </summary>
    public static IEnumerable<AbstractEvent[]> EnumerateWords(IReadOnlyList<AbstractEvent> alphabet, int maxLen)
    {
        yield return Array.Empty<AbstractEvent>();
        if (maxLen <= 0 || alphabet.Count == 0) yield break;

        var current = new List<AbstractEvent[]> { Array.Empty<AbstractEvent>() };
        for (var len = 1; len <= maxLen; len++)
        {
            var next = new List<AbstractEvent[]>(current.Count * alphabet.Count);
            foreach (var prefix in current)
            {
                foreach (var ev in alphabet)
                {
                    var w = new AbstractEvent[len];
                    Array.Copy(prefix, w, len - 1);
                    w[len - 1] = ev;
                    next.Add(w);
                    yield return w;
                }
            }
            current = next;
        }
    }

    /// <summary>
    /// Computes the exact (L, L_m) sets of words of length up to maxLen for a DFA.
    /// </summary>
    public static (HashSet<string> generated, HashSet<string> marked) CollectLanguages(
        DFA dfa, IReadOnlyList<AbstractEvent> alphabet, int maxLen)
    {
        var generated = new HashSet<string>();
        var marked = new HashSet<string>();
        if (dfa.Size == 0 || dfa.InitialState == null)
            return (generated, marked);

        var trans = BuildTransitionMap(dfa);
        if (!trans.ContainsKey(dfa.InitialState))
            return (generated, marked);

        foreach (var word in EnumerateWords(alphabet, maxLen))
        {
            var cur = dfa.InitialState;
            var ok = true;
            for (var i = 0; i < word.Length; i++)
            {
                if (!trans.TryGetValue(cur, out var outgoing) || !outgoing.TryGetValue(word[i], out var nxt))
                {
                    ok = false;
                    break;
                }
                cur = nxt;
            }

            if (ok)
            {
                var key = WordKey(word);
                generated.Add(key);
                if (cur.IsMarked)
                    marked.Add(key);
            }
        }

        return (generated, marked);
    }

    public static string WordKey(IEnumerable<AbstractEvent> word) =>
        string.Join(" ", word.Select(e => e.ToString()));

    /// <summary>
    /// Builds a small deterministic random DFA with 1..maxStates states and a subset of eventPool.
    /// </summary>
    public static DFA BuildRandomDfa(
        Random rng,
        AbstractEvent[] eventPool,
        string name,
        int minStates = 2,
        int maxStates = 6,
        double edgeProb = 0.4,
        double markProb = 0.4,
        bool ensureInitialMarked = false)
    {
        var nStates = rng.Next(minStates, maxStates + 1);
        var states = new AbstractState[nStates];
        for (var i = 0; i < nStates; i++)
        {
            var isMarked = (i == 0 && ensureInitialMarked) || rng.NextDouble() < markProb;
            states[i] = new State($"{name}_q{i}", isMarked ? Marking.Marked : Marking.Unmarked);
        }

        var transitions = new List<Transition>();
        for (var s = 0; s < nStates; s++)
        {
            for (var e = 0; e < eventPool.Length; e++)
            {
                if (rng.NextDouble() < edgeProb)
                {
                    var dest = rng.Next(0, nStates);
                    transitions.Add(new Transition(states[s], eventPool[e], states[dest]));
                }
            }
        }

        return new DFA(transitions, states[0], name);
    }
}
