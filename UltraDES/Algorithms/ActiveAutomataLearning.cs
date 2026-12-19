using System;
using System.Collections.Generic;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using Word = UltraDES.AbstractEvent[];

namespace UltraDES;

/// <summary>Answers membership queries for a fixed regular language.</summary>
/// <remarks>D. Angluin, “Learning Regular Sets from Queries and Counterexamples”, Information and Computation 75 (1987).</remarks>
public interface IMembershipOracle
{
    /// <summary>Tests whether a word belongs to the target language.</summary>
    /// <param name="word">Input events in order; an empty list denotes epsilon.</param>
    /// <returns>True exactly for accepted words.</returns>
    /// <exception cref="ArgumentNullException">The word is null.</exception>
    bool IsMember(IReadOnlyList<AbstractEvent> word);
}

/// <summary>Checks conjectured DFAs against a fixed regular language.</summary>
/// <remarks>Uses the minimally adequate teacher model of Angluin (Information and Computation, 1987).</remarks>
public interface IEquivalenceOracle
{
    /// <summary>Compares the marked language of a conjecture with the target language.</summary>
    /// <param name="hypothesis">The conjectured DFA.</param>
    /// <param name="counterexample">On failure, a word accepted by exactly one side; ignored on success.</param>
    /// <returns>True if the languages agree on the learning alphabet.</returns>
    /// <exception cref="ArgumentNullException">The hypothesis is null.</exception>
    bool IsEquivalent(DFA hypothesis, out IReadOnlyList<AbstractEvent> counterexample);
}

/// <summary>A membership and equivalence teacher backed by a DFA's marked language.</summary>
/// <remarks>Implements Angluin's teacher (Information and Computation, 1987). Missing transitions and
/// missing initial states enter an implicit rejecting sink. Equivalence queries do not incur membership queries.</remarks>
public sealed class DfaTeacher : IMembershipOracle, IEquivalenceOracle
{
    private readonly DFA _target;
    private readonly AbstractEvent[] _alphabet;
    private readonly HashSet<AbstractEvent> _letters;

    /// <summary>Creates a teacher over the indicated alphabet.</summary>
    /// <param name="target">The DFA defining the target marked language.</param>
    /// <param name="alphabet">The consuming events, in preferred counterexample order.</param>
    /// <remarks>Duplicates are ignored. Words containing letters outside the alphabet are rejected.</remarks>
    /// <exception cref="ArgumentNullException">The target, alphabet or an alphabet element is null.</exception>
    /// <exception cref="ArgumentException">An alphabet element is epsilon or the empty language.</exception>
    public DfaTeacher(DFA target, IEnumerable<AbstractEvent> alphabet)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _alphabet = LanguageSearch.Alphabet(alphabet);
        _letters = new HashSet<AbstractEvent>(_alphabet);
    }

    /// <summary>Gets the cumulative number of membership queries.</summary>
    /// <value>One per call, including repeated words.</value>
    public int MembershipQueries { get; private set; }

    /// <summary>Gets the cumulative number of equivalence queries.</summary>
    /// <value>One per submitted hypothesis, including successful conjectures.</value>
    public int EquivalenceQueries { get; private set; }

    /// <summary>Runs a word from the target's initial state.</summary>
    /// <param name="word">A sequence of consuming letters; an empty list denotes epsilon.</param>
    /// <returns>True if the word is in the alphabet's Kleene closure and ends in a marked state.</returns>
    /// <remarks>Only a complete, defined run can accept.</remarks>
    /// <exception cref="ArgumentNullException">The word or a letter is null.</exception>
    public bool IsMember(IReadOnlyList<AbstractEvent> word)
    {
        if (word is null) throw new ArgumentNullException(nameof(word));
        MembershipQueries++;
        var state = _target.InitialState;
        foreach (var e in word)
        {
            if (e is null) throw new ArgumentNullException(nameof(word));
            state = _letters.Contains(e) ? Step(_target, state, e) : null;
        }
        return state?.IsMarked == true;
    }

    private static AbstractState Step(DFA dfa, AbstractState state, AbstractEvent e) =>
        state != null && dfa.TryStep(state, e, out var next) ? next : null;

    /// <summary>Searches the target–hypothesis product breadth first for a marking disagreement.</summary>
    /// <param name="hypothesis">The candidate DFA.</param>
    /// <param name="counterexample">A shortest separating word on failure, possibly epsilon; empty on success.</param>
    /// <returns>True when no reachable pair differs in acceptance.</returns>
    /// <remarks>Only the configured alphabet is explored; missing edges do not stop the other side's run.</remarks>
    /// <exception cref="ArgumentNullException">The hypothesis is null.</exception>
    public bool IsEquivalent(DFA hypothesis, out IReadOnlyList<AbstractEvent> counterexample)
    {
        if (hypothesis is null) throw new ArgumentNullException(nameof(hypothesis));
        EquivalenceQueries++;
        return LanguageSearch.Equivalent((_target.InitialState, hypothesis.InitialState), _alphabet,
            q => q?.IsMarked == true, (q, e) => Step(_target, q, e), (q, e) => Step(hypothesis, q, e),
            out counterexample);
    }
}

/// <summary>The successful conjecture and query costs of one active learning session.</summary>
/// <remarks>Counts are local to this run, even when an oracle is shared by several sessions.</remarks>
public sealed class ActiveLearningResult
{
    internal ActiveLearningResult(DFA learned, int membership, int equivalence)
    {
        LearnedAutomaton = learned;
        MembershipQueries = membership;
        EquivalenceQueries = equivalence;
    }

    /// <summary>Gets the learned recognizer of the target marked language.</summary>
    /// <value>The reachable minimal DFA, with an implicit rejecting sink for partial languages.</value>
    public DFA LearnedAutomaton { get; }

    /// <summary>Gets the number of membership queries issued by this learner.</summary>
    /// <value>The number of cache misses, excluding equivalence checks.</value>
    public int MembershipQueries { get; }

    /// <summary>Gets the number of conjectures submitted to the equivalence oracle.</summary>
    /// <value>The number of calls including the successful final one.</value>
    public int EquivalenceQueries { get; }

    /// <summary>Gets the number of completed conjecture rounds.</summary>
    /// <value>One round per equivalence query, including the last.</value>
    public int Rounds => EquivalenceQueries;
}

/// <summary>Learns a regular language using membership and equivalence queries.</summary>
/// <remarks>
/// D. Angluin, “Learning Regular Sets from Queries and Counterexamples”, Information and Computation 75 (1987);
/// R. L. Rivest and R. E. Schapire, “Inference of Finite Automata Using Homing Sequences”, Information and
/// Computation 103 (1993); M. Isberner, F. Howar and B. Steffen, “The TTT Algorithm: A Redundancy-Free
/// Approach to Active Automata Learning”, Runtime Verification (RV 2014).
/// The oracles must describe the same language over the supplied finite alphabet.
/// </remarks>
public static class ActiveAutomataLearning
{
    private static readonly Word Eps = Array.Empty<AbstractEvent>();

    /// <summary>Learns a minimal DFA using Angluin's L* observation table.</summary>
    /// <param name="alphabet">The finite input alphabet, possibly empty.</param>
    /// <param name="membershipOracle">Answers table entries for prefix–suffix concatenations.</param>
    /// <param name="equivalenceOracle">Checks each closed, consistent conjecture.</param>
    /// <param name="automatonName">Name of the returned automaton.</param>
    /// <returns>The minimal recognizer and query counts.</returns>
    /// <remarks>Angluin (1987): S is prefix closed and E suffix closed. All counterexample prefixes enter S.</remarks>
    /// <exception cref="ArgumentNullException">An argument or alphabet element is null.</exception>
    /// <exception cref="ArgumentException">An alphabet element is epsilon or the empty language.</exception>
    /// <exception cref="InvalidOperationException">An oracle supplies an invalid counterexample.</exception>
    public static ActiveLearningResult LearnDfaLStar(IReadOnlyList<AbstractEvent> alphabet,
        IMembershipOracle membershipOracle, IEquivalenceOracle equivalenceOracle, string automatonName = "LearnedDFA")
    {
        var session = new Session(alphabet, membershipOracle, equivalenceOracle, automatonName);
        var prefixes = new List<Word> { Eps };
        var known = new HashSet<Word>(WordComparer.Instance) { Eps };
        var experiments = new List<Word> { Eps };
        var letters = session.Letters;
        while (true)
        {
            // Rows are bit strings, never event names. One representative per distinct upper row.
            string Row(Word prefix) => new string(experiments.Select(suffix =>
                session.Ask(Join(prefix, suffix)) ? '1' : '0').ToArray());
            var rows = prefixes.GroupBy(Row).ToArray();
            var ids = rows.Select((row, i) => (row.Key, i)).ToDictionary(p => p.Key, p => p.i);
            var delta = new int[rows.Length, letters.Length];
            var changed = false;
            for (var i = 0; i < rows.Length && !changed; ++i)
            {
                for (var j = 0; j < letters.Length && !changed; ++j)
                {
                    var e = letters[j];
                    var extension = Append(rows[i].First(), e);
                    var row = Row(extension);
                    if (!ids.TryGetValue(row, out delta[i, j]))
                    {
                        // Closure: promote an unrepresented boundary row.
                        prefixes.Add(extension);
                        known.Add(extension);
                        changed = true;
                        break;
                    }
                    foreach (var other in rows[i].Skip(1))
                    {
                        var next = Row(Append(other, e));
                        if (next == row) continue;
                        // Consistency: prepend the offending letter to a distinguishing column.
                        var k = 0;
                        while (row[k] == next[k]) ++k;
                        experiments.Add(Prepend(e, experiments[k]));
                        changed = true;
                        break;
                    }
                }
            }
            if (changed) continue;
            var result = session.Conjecture(rows.Select(r => r.Key[0] == '1').ToArray(), delta, out var witness);
            if (result != null) return result;
            for (var length = 1; length <= witness.Length; ++length)
            {
                var prefix = witness.Take(length).ToArray();
                if (known.Add(prefix)) prefixes.Add(prefix);
            }
        }
    }

    /// <summary>Learns a minimal DFA with the TTT discrimination-tree algorithm.</summary>
    /// <param name="alphabet">The finite input alphabet, possibly empty.</param>
    /// <param name="membershipOracle">Classifies access sequences followed by discriminators.</param>
    /// <param name="equivalenceOracle">Checks each finalized conjecture.</param>
    /// <param name="automatonName">Name of the returned automaton.</param>
    /// <returns>The minimal recognizer and query counts.</returns>
    /// <remarks>Isberner, Howar and Steffen (RV 2014), with Rivest–Schapire (1993) binary search.
    /// Temporary discriminators are replaced by one-letter extensions of finalized separators.</remarks>
    /// <exception cref="ArgumentNullException">An argument or alphabet element is null.</exception>
    /// <exception cref="ArgumentException">An alphabet element is epsilon or the empty language.</exception>
    /// <exception cref="InvalidOperationException">An oracle supplies an invalid counterexample.</exception>
    public static ActiveLearningResult LearnDfaTtt(IReadOnlyList<AbstractEvent> alphabet,
        IMembershipOracle membershipOracle, IEquivalenceOracle equivalenceOracle, string automatonName = "LearnedDFA_TTT") =>
        new Ttt(new Session(alphabet, membershipOracle, equivalenceOracle, automatonName)).Learn();

    private static Word Join(Word prefix, Word suffix)
    {
        if (suffix.Length == 0) return prefix;
        if (prefix.Length == 0) return suffix;
        var word = new AbstractEvent[prefix.Length + suffix.Length];
        prefix.CopyTo(word, 0);
        suffix.CopyTo(word, prefix.Length);
        return word;
    }

    private static Word Append(Word prefix, AbstractEvent e) => Join(prefix, new[] { e });
    private static Word Prepend(AbstractEvent e, Word suffix) => Join(new[] { e }, suffix);

    private sealed class WordComparer : IEqualityComparer<Word>
    {
        internal static readonly WordComparer Instance = new WordComparer();
        bool IEqualityComparer<Word>.Equals(Word x, Word y) => x.SequenceEqual(y);
        int IEqualityComparer<Word>.GetHashCode(Word word)
        {
            var hash = 17;
            foreach (var e in word) hash = unchecked(hash * 31 + e.GetHashCode());
            return hash;
        }
    }

    private sealed class Session
    {
        internal readonly AbstractEvent[] Letters;
        private readonly IMembershipOracle _membership;
        private readonly IEquivalenceOracle _equivalence;
        private readonly string _name;
        private readonly Dictionary<Word, bool> _answers = new Dictionary<Word, bool>(WordComparer.Instance);
        private int _rounds;

        internal Session(IReadOnlyList<AbstractEvent> alphabet, IMembershipOracle membershipOracle,
            IEquivalenceOracle equivalenceOracle, string automatonName)
        {
            Letters = LanguageSearch.Alphabet(alphabet);
            _membership = membershipOracle ?? throw new ArgumentNullException(nameof(membershipOracle));
            _equivalence = equivalenceOracle ?? throw new ArgumentNullException(nameof(equivalenceOracle));
            _name = automatonName ?? throw new ArgumentNullException(nameof(automatonName));
        }

        internal bool Ask(Word word)
        {
            if (!_answers.TryGetValue(word, out var answer))
                _answers.Add(word, answer = _membership.IsMember(word));
            return answer;
        }

        internal ActiveLearningResult Conjecture(bool[] marked, int[,] delta, out Word witness)
        {
            var states = marked.Select((m, i) => new State($"q{i}", m ? Marking.Marked : Marking.Unmarked)).ToArray();
            // Both learners work with total transition tables. Use UltraDES's partial DFA
            // convention for an empty residual, except when it is the initial state itself.
            var dead = -1;
            for (var i = 1; i < states.Length; i++)
            {
                if (marked[i]) continue;
                var j = 0;
                while (j < Letters.Length && delta[i, j] == i) j++;
                if (j == Letters.Length) { dead = i; break; }
            }
            var edges = new List<Transition>();
            for (var i = 0; i < states.Length; i++)
                for (var j = 0; j < Letters.Length; j++)
                    if (i != dead && delta[i, j] != dead)
                        edges.Add(new Transition(states[i], Letters[j], states[delta[i, j]]));
            var hypothesis = DFA.FromTransitionList(edges, states[0], _name, Letters);
            _rounds++;
            if (_equivalence.IsEquivalent(hypothesis, out var example))
            {
                witness = Eps;
                return new ActiveLearningResult(hypothesis, _answers.Count, _rounds);
            }
            if (example is null || example.Count == 0 || example.Any(e => e is null || !Letters.Contains(e)))
                throw new InvalidOperationException("The oracle returned no usable counterexample over the learning alphabet.");
            witness = example.ToArray();
            var state = 0;
            foreach (var e in witness) state = delta[state, Array.IndexOf(Letters, e)];
            if (Ask(witness) == marked[state])
                throw new InvalidOperationException("The counterexample does not distinguish the conjecture.");
            return null;
        }
    }

    private sealed class Ttt
    {
        // A leaf refers to a spanning-tree state. Inner nodes route by the answer
        // to access · Test; temporary subtrees are the blocks awaiting finalization.
        private sealed class Node
        {
            internal int State;
            internal Word Test;
            internal bool Temporary;
            internal Node No, Yes;

            internal Node Child(bool answer) => answer ? Yes : No;
        }

        private readonly Session _session;
        private readonly List<Word> _access = new List<Word>();
        private readonly Dictionary<(int State, AbstractEvent Letter), int> _tree =
            new Dictionary<(int, AbstractEvent), int>();
        private readonly Node _root = new Node { Test = Eps };
        private readonly AbstractEvent[] _letters;
        private int[,] _delta;

        internal Ttt(Session session)
        {
            _session = session;
            _letters = session.Letters;
            Sift(Eps, -1);
        }

        private Node NewLeaf(Word access, int parent)
        {
            var leaf = new Node { State = _access.Count };
            if (parent >= 0) _tree.Add((parent, access[access.Length - 1]), leaf.State);
            _access.Add(access);
            return leaf;
        }

        private bool Answer(int state, Word suffix) => _session.Ask(Join(_access[state], suffix));

        private Node Sift(Word word, int parent)
        {
            var node = _root;
            while (node.Test != null)
            {
                var answer = _session.Ask(Join(word, node.Test));
                // Only the initial epsilon discriminator can have an unexplored outcome.
                if (answer) node = node.Yes ??= NewLeaf(word, parent);
                else node = node.No ??= NewLeaf(word, parent);
            }
            return node;
        }

        private void Close()
        {
            // A split makes one non-tree transition into a permanent tree edge.
            // Re-sifting the remaining edges also handles any changed block roots.
            var rows = new List<int[]>();
            for (var i = 0; i < _access.Count; i++)
            {
                var row = new int[_letters.Length];
                for (var j = 0; j < row.Length; j++)
                {
                    var e = _letters[j];
                    if (!_tree.TryGetValue((i, e), out row[j]))
                        row[j] = Sift(Append(_access[i], e), i).State;
                }
                rows.Add(row);
            }
            _delta = new int[rows.Count, _letters.Length];
            for (var i = 0; i < rows.Count; i++)
                for (var j = 0; j < _letters.Length; j++) _delta[i, j] = rows[i][j];
        }

        internal ActiveLearningResult Learn()
        {
            Close();
            while (true)
            {
                var result = _session.Conjecture(_access.Select(_session.Ask).ToArray(), _delta, out var witness);
                if (result != null) return result;
                Split(0, witness);
                Close();
                while (FinalizeBlock()) Close();
            }
        }

        private int[] Run(int start, Word word)
        {
            var path = new int[word.Length + 1];
            path[0] = start;
            for (var i = 0; i < word.Length; i++)
                path[i + 1] = _delta[path[i], Array.IndexOf(_letters, word[i])];
            return path;
        }

        private void Split(int start, Word word)
        {
            // f(i) = MQ(access(path[i]) · word[i..]). Opposite endpoint values
            // suffice for binary search; f need not be monotone.
            var path = Run(start, word);
            var lo = 0;
            var hi = word.Length;
            var first = Answer(start, word);
            while (hi - lo > 1)
            {
                var mid = lo + (hi - lo) / 2;
                if (Answer(path[mid], word.Skip(mid).ToArray()) == first) lo = mid;
                else hi = mid;
            }
            var access = Append(_access[path[lo]], word[lo]);
            var leaf = Sift(access, path[lo]);
            var old = new Node { State = leaf.State };
            var added = NewLeaf(access, path[lo]);
            leaf.Test = word.Skip(hi).ToArray();
            leaf.Temporary = true;
            leaf.Yes = first ? added : old;
            leaf.No = first ? old : added;
        }

        private static IEnumerable<Node> Blocks(Node node)
        {
            if (node?.Test == null) yield break;
            if (node.Temporary) yield return node;
            else
            {
                foreach (var block in Blocks(node.No)) yield return block;
                foreach (var block in Blocks(node.Yes)) yield return block;
            }
        }

        private static IEnumerable<int> States(Node node)
        {
            if (node.Test == null) yield return node.State;
            else
            {
                foreach (var state in States(node.No)) yield return state;
                foreach (var state in States(node.Yes)) yield return state;
            }
        }

        // The lowest common ancestor separates the successors only if it is final.
        private Word Separator(int a, int b)
        {
            if (a == b) return null;
            var node = _root;
            while (node.Test != null && !node.Temporary)
            {
                var answer = Answer(a, node.Test);
                if (answer != Answer(b, node.Test)) return node.Test;
                node = node.Child(answer);
            }
            return null;
        }

        // Extract each outcome subtree, dropping temporary tests that no longer
        // separate two nonempty sets of states (TTT's discriminator reduction).
        private Node Extract(Node node, Word test, bool outcome)
        {
            if (node.Test == null) return Answer(node.State, test) == outcome ? node : null;
            var no = Extract(node.No, test, outcome);
            var yes = Extract(node.Yes, test, outcome);
            if (no == null || yes == null) return no ?? yes;
            return new Node { Test = node.Test, Temporary = true, No = no, Yes = yes };
        }

        private bool FinalizeBlock()
        {
            var blocks = Blocks(_root).ToArray();
            if (blocks.Length == 0) return false;
            foreach (var block in blocks)
            {
                var states = States(block).ToArray();
                for (var j = 0; j < _letters.Length; j++)
                {
                    for (var i = 1; i < states.Length; i++)
                    {
                        var suffix = Separator(_delta[states[0], j], _delta[states[i], j]);
                        if (suffix == null) continue;
                        var test = Prepend(_letters[j], suffix);
                        var no = Extract(block, test, false);
                        var yes = Extract(block, test, true);
                        block.Test = test;
                        block.No = no;
                        block.Yes = yes;
                        block.Temporary = false;
                        return true;
                    }
                }
            }

            // No final splitter: the blocks form a congruence of the hypothesis.
            // Two leaves separated by a temporary test therefore have the same
            // predicted outcome. One supplies a local counterexample for another split.
            var pending = blocks[0];
            foreach (var state in States(pending))
            {
                var path = Run(state, pending.Test);
                if (Answer(state, pending.Test) == Answer(path[path.Length - 1], Eps)) continue;
                Split(state, pending.Test);
                return true;
            }
            throw new InvalidOperationException("Inconsistent discriminator answers.");
        }
    }
}
