using System;
using System.Collections.Generic;
using System.Linq;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>Checks marked finite-word languages by forward antichain search with epsilon closure.</summary>
/// <remarks>
/// M. De Wulf, L. Doyen, T. A. Henzinger and J.-F. Raskin, “Antichains: A New Algorithm
/// for Checking Universality of Finite Automata”, CAV 2006. See also F. Bonchi and D. Pous,
/// “Checking NFA Equivalence with Bisimulations up to Congruence”, POPL 2013, for the
/// connection between inclusion, equivalence and subsumption. This implementation uses
/// subset subsumption, not congruence closure. Worst-case space and time are exponential.
/// </remarks>
public static class NfaAntichainAlgorithms
{
    /// <summary>Tests whether every finite word over the given alphabet is accepted.</summary>
    /// <param name="nfa">The automaton whose marked language is tested.</param>
    /// <param name="alphabet">Input letters; duplicates and epsilon are ignored.</param>
    /// <returns>True exactly when the language includes the entire Kleene star.</returns>
    /// <remarks>Even an empty alphabet requires acceptance of the empty word.</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains a null letter.</exception>
    public static bool IsUniversal(this NFA nfa, IEnumerable<AbstractEvent> alphabet) =>
        IsUniversal(nfa, alphabet, out _);

    /// <summary>Tests universality and finds a shortest missing word.</summary>
    /// <param name="nfa">The automaton whose marked language is tested.</param>
    /// <param name="alphabet">Input letters; duplicates and epsilon are ignored.</param>
    /// <param name="witness">A shortest rejected word on failure, or an empty list on success.</param>
    /// <returns>True if every word is accepted; false even if the missing word is empty.</returns>
    /// <remarks>Inclusion from a one-state universal automaton specializes the pair antichain
    /// to the subset antichain of De Wulf et al. (CAV 2006).</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains a null letter.</exception>
    public static bool IsUniversal(this NFA nfa, IEnumerable<AbstractEvent> alphabet,
        out IReadOnlyList<AbstractEvent> witness)
    {
        if (nfa is null) throw new ArgumentNullException(nameof(nfa));
        if (alphabet is null) throw new ArgumentNullException(nameof(alphabet));
        var letters = new HashSet<AbstractEvent>(alphabet);
        if (letters.Contains(null)) throw new ArgumentException("A letter is null.", nameof(alphabet));
        letters.Remove(Epsilon.EpsilonEvent);
        var all = new State("Σ*", Marking.Marked);
        var star = new NFA(letters.Select(e => new Transition(all, e, all)), all, "Σ*");
        return IsSublanguageOf(star, nfa, out witness);
    }

    /// <summary>Tests inclusion of two marked languages.</summary>
    /// <param name="lhs">The candidate sublanguage automaton.</param>
    /// <param name="rhs">The candidate superlanguage automaton.</param>
    /// <returns>True if every word accepted on the left is accepted on the right.</returns>
    /// <remarks>Epsilon transitions on either side consume no letters.</remarks>
    /// <exception cref="ArgumentNullException">An automaton is null.</exception>
    public static bool IsSublanguageOf(this NFA lhs, NFA rhs) => IsSublanguageOf(lhs, rhs, out _);

    /// <summary>Tests inclusion by keeping minimal right-hand subsets per left state.</summary>
    /// <param name="lhs">The candidate sublanguage automaton.</param>
    /// <param name="rhs">The candidate superlanguage automaton.</param>
    /// <param name="witness">A shortest word accepted only on the left on failure; empty on success.</param>
    /// <returns>True exactly when the marked language of the left is included in the right.</returns>
    /// <remarks>Missing initial states denote empty languages. A missing right-hand move
    /// yields an empty subset, which must still be explored until the left can accept.</remarks>
    /// <exception cref="ArgumentNullException">An automaton is null.</exception>
    public static bool IsSublanguageOf(this NFA lhs, NFA rhs, out IReadOnlyList<AbstractEvent> witness)
    {
        if (lhs is null) throw new ArgumentNullException(nameof(lhs));
        if (rhs is null) throw new ArgumentNullException(nameof(rhs));
        var left = new Index(lhs);
        return Included(left, ReferenceEquals(lhs, rhs) ? left : new Index(rhs), out witness);
    }

    /// <summary>Tests marked-language equality by searching for an inclusion failure in either direction.</summary>
    /// <param name="a">The first automaton.</param>
    /// <param name="b">The second automaton.</param>
    /// <param name="witness">A word accepted by exactly one automaton on failure; empty on success.</param>
    /// <returns>True if the two automata accept exactly the same finite words.</returns>
    /// <remarks>Searches the first difference before reversing the inclusion, reusing both indexes.</remarks>
    /// <exception cref="ArgumentNullException">An automaton is null.</exception>
    public static bool AreLanguageEquivalent(this NFA a, NFA b, out IReadOnlyList<AbstractEvent> witness)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        var left = new Index(a);
        var right = ReferenceEquals(a, b) ? left : new Index(b);
        return Included(left, right, out witness) && Included(right, left, out witness);
    }

    private sealed class Index
    {
        private readonly ILookup<(AbstractState, AbstractEvent), AbstractState> _moves;
        internal readonly ILookup<AbstractState, AbstractEvent> Letters;
        internal readonly HashSet<AbstractState> Initial;

        internal Index(NFA nfa)
        {
            _moves = nfa.Transitions.ToLookup(t => (t.Origin, t.Trigger), t => t.Destination);
            Letters = _moves.Select(g => g.Key).Where(k => k.Item2 != Epsilon.EpsilonEvent)
                .ToLookup(k => k.Item1, k => k.Item2);
            Initial = nfa.InitialState is null ? new HashSet<AbstractState>() : Close(new[] { nfa.InitialState });
        }

        internal HashSet<AbstractState> Step(AbstractState state, AbstractEvent letter) =>
            Close(_moves[(state, letter)]);

        internal HashSet<AbstractState> Step(HashSet<AbstractState> states, AbstractEvent letter) =>
            Close(states.SelectMany(s => _moves[(s, letter)]));

        private HashSet<AbstractState> Close(IEnumerable<AbstractState> seeds)
        {
            var closure = new HashSet<AbstractState>(seeds);
            var pending = new Stack<AbstractState>(closure);
            while (pending.Count != 0)
                foreach (var next in _moves[(pending.Pop(), Epsilon.EpsilonEvent)])
                    if (closure.Add(next)) pending.Push(next);
            return closure;
        }
    }

    private sealed class Trace(AbstractEvent letter, Trace previous)
    {
        private readonly AbstractEvent _letter = letter;
        private readonly Trace _previous = previous;

        internal IReadOnlyList<AbstractEvent> Word()
        {
            var word = new List<AbstractEvent>();
            for (var t = this; t != null; t = t._previous) word.Add(t._letter);
            word.Reverse();
            return word;
        }
    }

    private static bool Included(Index left, Index right, out IReadOnlyList<AbstractEvent> witness)
    {
        var minima = new Dictionary<AbstractState, List<HashSet<AbstractState>>>();
        var queue = new Queue<(AbstractState, HashSet<AbstractState>, Trace)>();

        void Visit(AbstractState q, HashSet<AbstractState> subset, Trace trace)
        {
            if (!minima.TryGetValue(q, out var sets))
                minima.Add(q, sets = new List<HashSet<AbstractState>>());
            if (sets.Any(s => s.IsSubsetOf(subset))) return;

            // A smaller subset can only make rejection easier. Remove supersets from
            // the index, but never cancel earlier queued paths: they can be shorter.
            sets.RemoveAll(s => subset.IsSubsetOf(s));
            sets.Add(subset);
            queue.Enqueue((q, subset, trace));
        }

        foreach (var q in left.Initial) Visit(q, right.Initial, null);
        while (queue.Count != 0)
        {
            var (q, subset, trace) = queue.Dequeue();
            if (q.IsMarked && !subset.Any(s => s.IsMarked))
            {
                witness = trace?.Word() ?? Array.Empty<AbstractEvent>();
                return false;
            }

            foreach (var letter in left.Letters[q])
            {
                var next = right.Step(subset, letter);
                var path = new Trace(letter, trace);
                foreach (var target in left.Step(q, letter)) Visit(target, next, path);
            }
        }

        witness = Array.Empty<AbstractEvent>();
        return true;
    }
}
