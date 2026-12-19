using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using NFA = UltraDES.NondeterministicFiniteAutomaton;
using Regex = UltraDES.RegularExpression;

namespace UltraDES;

/// <summary>Computes regular-language quotients and constructs deterministic and epsilon-free automata.</summary>
/// <remarks>
/// J. A. Brzozowski, “Derivatives of Regular Expressions”, JACM 11 (1964);
/// V. M. Antimirov, “Partial Derivatives of Regular Expressions and Finite Automaton Constructions”,
/// Theoretical Computer Science 155 (1996); V. M. Glushkov, “The Abstract Theory of Automata”,
/// Russian Mathematical Surveys 16 (1961); G. Berry and R. Sethi, “From Regular Expressions to
/// Deterministic Automata”, Theoretical Computer Science 48 (1986).
/// All acceptance tests concern the marked language. Neither epsilon nor the empty language is an input letter.
/// </remarks>
public static class RegexDerivativeAlgorithms
{
    // The three immutable operator classes expose neither operands nor a visitor. Keep the
    // dependency on their representation here; parsing ToString would lose event identity.
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo UnionLeft = typeof(Union).GetField("_a", Fields);
    private static readonly FieldInfo UnionRight = typeof(Union).GetField("_b", Fields);
    private static readonly FieldInfo ProductLeft = typeof(Concatenation).GetField("_a", Fields);
    private static readonly FieldInfo ProductRight = typeof(Concatenation).GetField("_b", Fields);
    private static readonly FieldInfo StarBody = typeof(KleeneStar).GetField("_a", Fields);

    private static (Regex Left, Regex Right) Operands(Regex r) => r switch
    {
        Union => ((Regex)UnionLeft.GetValue(r), (Regex)UnionRight.GetValue(r)),
        Concatenation => ((Regex)ProductLeft.GetValue(r), (Regex)ProductRight.GetValue(r)),
        KleeneStar => ((Regex)StarBody.GetValue(r), null),
        _ => throw new NotSupportedException($"Unsupported regular expression: {r.GetType()}.")
    };

    /// <summary>Tests whether the empty word belongs to a regular language.</summary>
    /// <param name="expression">The expression to inspect.</param>
    /// <returns>True precisely when the expression accepts epsilon.</returns>
    /// <remarks>Uses the structural nullability equations of Brzozowski (JACM, 1964).</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is null.</exception>
    public static bool IsNullable(Regex expression)
    {
        if (expression is null) throw new ArgumentNullException(nameof(expression));
        if (expression is Epsilon or KleeneStar) return true;
        if (expression is Symbol) return false;
        var (left, right) = Operands(expression);
        return expression is Union ? IsNullable(left) || IsNullable(right) : IsNullable(left) && IsNullable(right);
    }

    /// <summary>Computes the canonical Brzozowski derivative by one input letter.</summary>
    /// <param name="expression">The expression to differentiate.</param>
    /// <param name="symbol">A consuming event.</param>
    /// <returns>An expression accepting exactly the suffixes whose prefix by the letter is accepted.</returns>
    /// <remarks>Brzozowski (JACM, 1964): union is associative, commutative and idempotent;
    /// canonicalizing modulo these laws ensures finitely many dissimilar derivatives.</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The letter is epsilon or the empty language.</exception>
    public static Regex BrzozowskiDerivative(Regex expression, AbstractEvent symbol)
    {
        LanguageSearch.CheckLetter(symbol);
        var context = new Derivatives();
        return context.Step(context.Normalize(expression), symbol);
    }

    /// <summary>Builds a complete DFA directly from reachable Brzozowski derivatives.</summary>
    /// <param name="expression">The initial regular expression.</param>
    /// <param name="alphabet">The input alphabet, or null to infer all letters in the original expression.</param>
    /// <returns>A DFA marking exactly the nullable derivatives, including a rejecting sink if reached.</returns>
    /// <remarks>Uses Brzozowski's construction (JACM, 1964) without an intermediate NFA.</remarks>
    /// <exception cref="ArgumentNullException">The expression or an alphabet element is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains epsilon or the empty language.</exception>
    public static DFA ToBrzozowskiDfa(Regex expression, IEnumerable<AbstractEvent> alphabet = null)
    {
        var context = new Derivatives();
        var start = context.Normalize(expression);
        var letters = LanguageSearch.Alphabet(alphabet ?? context.Letters);
        var graph = Explore(start, letters, (r, e) => new[] { context.Step(r, e) });
        return DFA.FromTransitionList(graph.Edges, graph.States[0], "Brzozowski", letters);
    }

    /// <summary>Compares two expressions over the union of their alphabets.</summary>
    /// <param name="a">The first expression.</param>
    /// <param name="b">The second expression.</param>
    /// <param name="counterexample">A shortest separating word on failure; empty on success.</param>
    /// <returns>True if the two languages coincide.</returns>
    /// <remarks>Different nullabilities give an empty counterexample (Brzozowski, JACM, 1964).</remarks>
    /// <exception cref="ArgumentNullException">An expression is null.</exception>
    public static bool AreEquivalent(Regex a, Regex b, out IReadOnlyList<AbstractEvent> counterexample) =>
        AreEquivalent(a, b, null, out counterexample);

    /// <summary>Checks language equivalence by breadth-first bisimulation of derivative pairs.</summary>
    /// <param name="a">The first expression.</param>
    /// <param name="b">The second expression.</param>
    /// <param name="alphabet">Letters to explore, or null for the union of both inferred alphabets.</param>
    /// <param name="counterexample">A shortest separating word on failure; empty on success.</param>
    /// <returns>True if every reachable pair has matching nullability.</returns>
    /// <remarks>Each pair of canonical Brzozowski derivatives (JACM, 1964) is visited at most once.</remarks>
    /// <exception cref="ArgumentNullException">An expression or an alphabet element is null.</exception>
    /// <exception cref="ArgumentException">The alphabet contains epsilon or the empty language.</exception>
    public static bool AreEquivalent(Regex a, Regex b, IEnumerable<AbstractEvent> alphabet,
        out IReadOnlyList<AbstractEvent> counterexample)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        var context = new Derivatives();
        var start = (context.Normalize(a), context.Normalize(b));
        return LanguageSearch.Equivalent(start, LanguageSearch.Alphabet(alphabet ?? context.Letters),
            IsNullable, context.Step, context.Step, out counterexample);
    }

    /// <summary>Computes the set of Antimirov partial derivatives by one input event.</summary>
    /// <param name="expression">The expression to differentiate.</param>
    /// <param name="symbol">A consuming event.</param>
    /// <returns>Distinct continuations whose union denotes the left quotient; an empty set for no match.</returns>
    /// <remarks>Antimirov (Theoretical Computer Science, 1996) retains alternative continuations separately.</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The letter is epsilon or the empty language.</exception>
    public static IReadOnlyCollection<Regex> AntimirovPartialDerivatives(Regex expression, AbstractEvent symbol)
    {
        LanguageSearch.CheckLetter(symbol);
        var context = new Derivatives();
        return Partial(context.Normalize(expression), symbol);
    }

    /// <summary>Builds the epsilon-free NFA of reachable partial derivatives.</summary>
    /// <param name="expression">The initial expression.</param>
    /// <returns>An NFA with one state per reachable continuation, marking nullable expressions.</returns>
    /// <remarks>Uses Antimirov's construction (Theoretical Computer Science, 1996).</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is null.</exception>
    public static ExpressionNfa ToAntimirovNfa(Regex expression)
    {
        var context = new Derivatives();
        var start = context.Normalize(expression);
        var graph = Explore(start, context.Letters.ToArray(), Partial);
        return new ExpressionNfa(graph.Edges, graph.States[0], "Antimirov", graph.States);
    }

    private static (List<Transition> Edges, State[] States) Explore(Regex start, AbstractEvent[] letters,
        Func<Regex, AbstractEvent, IEnumerable<Regex>> successors)
    {
        var index = new Dictionary<Regex, State>();
        var pending = new List<Regex>();
        var edges = new List<Transition>();
        State Visit(Regex r)
        {
            if (index.TryGetValue(r, out var known)) return known;
            var state = NewState(index.Count, IsNullable(r));
            index.Add(r, state);
            pending.Add(r);
            return state;
        }

        Visit(start);
        for (var i = 0; i < pending.Count; i++)
        {
            var r = pending[i];
            var origin = index[r];
            foreach (var letter in letters)
                foreach (var next in successors(r, letter))
                    edges.Add(new Transition(origin, letter, Visit(next)));
        }
        return (edges, pending.Select(r => index[r]).ToArray());
    }

    private static State NewState(int id, bool marked) => new State($"q{id}", marked ? Marking.Marked : Marking.Unmarked);

    private static Regex Product(Regex left, Regex right)
    {
        if (left is Empty || right is Empty) return Symbol.Empty;
        if (left is Epsilon) return right;
        return right is Epsilon ? left : left * right;
    }

    private static HashSet<Regex> Partial(Regex r, AbstractEvent letter)
    {
        var result = new HashSet<Regex>();
        void Collect(Regex node, Regex continuation)
        {
            if (node is Symbol)
            {
                if (node == letter) result.Add(continuation);
                return;
            }
            var (left, right) = Operands(node);
            if (node is KleeneStar) Collect(left, Product(node, continuation));
            else if (node is Union)
            {
                Collect(left, continuation);
                Collect(right, continuation);
            }
            else
            {
                Collect(left, Product(right, continuation));
                if (IsNullable(left)) Collect(right, continuation);
            }
        }
        Collect(r, Symbol.Epsilon);
        return result;
    }

    // The order is structural, not based on the (potentially ambiguous) printed regex.
    private sealed class Derivatives
    {
        private readonly Dictionary<AbstractEvent, int> _ids = new Dictionary<AbstractEvent, int>();
        private readonly Dictionary<(Regex, AbstractEvent), Regex> _steps = new Dictionary<(Regex, AbstractEvent), Regex>();
        internal IEnumerable<AbstractEvent> Letters => _ids.Keys;

        internal Regex Normalize(Regex expression)
        {
            if (expression is null) throw new ArgumentNullException(nameof(expression));
            if (expression is Empty or Epsilon) return expression;
            if (expression is Symbol symbol)
            {
                var e = Letter(symbol);
                if (!_ids.ContainsKey(e)) _ids.Add(e, _ids.Count);
                return e;
            }
            var (a, b) = Operands(expression);
            var left = Normalize(a);
            if (expression is KleeneStar)
                return left is Empty or Epsilon ? Symbol.Epsilon : left is KleeneStar ? left : left.Kleene;
            var right = Normalize(b);
            return expression is Union ? Sum(left, right) : Product(left, right);
        }

        private int Compare(Regex x, Regex y)
        {
            if (ReferenceEquals(x, y)) return 0;
            static int Kind(Regex r) => r switch { Epsilon => 0, AbstractEvent => 1, KleeneStar => 2, Concatenation => 3, _ => 4 };
            var order = Kind(x).CompareTo(Kind(y));
            if (order != 0) return order;
            if (x is Epsilon) return 0;
            if (x is AbstractEvent a && y is AbstractEvent b)
            {
                order = string.CompareOrdinal(a.ToString(), b.ToString());
                if (order != 0) return order;
                order = a.Controllability.CompareTo(b.Controllability);
                return order != 0 ? order : _ids[a].CompareTo(_ids[b]);
            }
            var (xl, xr) = Operands(x);
            var (yl, yr) = Operands(y);
            order = Compare(xl, yl);
            return order == 0 ? Compare(xr, yr) : order;
        }

        private Regex Sum(Regex a, Regex b)
        {
            if (a is Empty || a == b) return b;
            if (b is Empty) return a;
            var terms = new HashSet<Regex>();
            void Flatten(Regex r)
            {
                if (r is not Union) { terms.Add(r); return; }
                var (left, right) = Operands(r);
                Flatten(left);
                Flatten(right);
            }
            Flatten(a);
            Flatten(b);
            var ordered = terms.ToArray();
            Array.Sort(ordered, Compare);
            var result = ordered[ordered.Length - 1];
            for (var i = ordered.Length - 2; i >= 0; --i) result = ordered[i] + result;
            return result;
        }

        internal Regex Step(Regex r, AbstractEvent letter)
        {
            if (r is Symbol) return r == letter ? Symbol.Epsilon : Symbol.Empty;
            if (_steps.TryGetValue((r, letter), out var cached)) return cached;
            var (left, right) = Operands(r);
            var d = Step(left, letter);
            var next = r switch
            {
                Union => Sum(d, Step(right, letter)),
                KleeneStar => Product(d, r),
                _ when IsNullable(left) => Sum(Product(d, right), Step(right, letter)),
                _ => Product(d, right)
            };
            return _steps[(r, letter)] = next;
        }
    }

    private static AbstractEvent Letter(Symbol symbol) =>
        symbol as AbstractEvent ?? new Event(symbol.ToString(), Controllability.Controllable);

    /// <summary>An epsilon-free expression NFA retaining even states without incident edges.</summary>
    /// <remarks>The base NFA enumerates only transition endpoints. Use this type's state properties for
    /// the full Glushkov (1961) or Antimirov (1996) construction, including isolated positions.</remarks>
    public sealed class ExpressionNfa : NFA
    {
        internal ExpressionNfa(List<Transition> edges, State initial, string name, State[] states)
            : base(edges.AsReadOnly(), initial, name) => States = Array.AsReadOnly(states);

        /// <summary>Gets all constructed states, including the initial state even when there are no edges.</summary>
        /// <value>The complete read-only state list.</value>
        public new IReadOnlyList<AbstractState> States { get; }

        /// <summary>Gets the accepting states, including an isolated accepting initial state.</summary>
        /// <value>The marked subset of the complete state list.</value>
        public new IEnumerable<AbstractState> MarkedStates => States.Where(q => q.IsMarked);
    }

    /// <summary>Constructs the epsilon-free Glushkov position automaton.</summary>
    /// <param name="expression">The expression to linearize, without simplification.</param>
    /// <returns>An initial state and one additional state per consuming symbol occurrence.</returns>
    /// <remarks>Computes nullability, first, last and follow sets as in Glushkov (1961) and Berry and
    /// Sethi (Theoretical Computer Science, 1986). Reused subtrees receive fresh positions on each visit.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is null.</exception>
    public static ExpressionNfa ToGlushkovNfa(Regex expression)
    {
        if (expression is null) throw new ArgumentNullException(nameof(expression));
        var labels = new List<AbstractEvent> { null }; // Position zero is the initial state.
        var follow = new List<HashSet<int>> { new HashSet<int>() };

        (bool Nullable, HashSet<int> First, HashSet<int> Last) Scan(Regex r)
        {
            if (r is Empty or Epsilon) return (r is Epsilon, new HashSet<int>(), new HashSet<int>());
            if (r is Symbol symbol)
            {
                var id = labels.Count;
                labels.Add(Letter(symbol));
                follow.Add(new HashSet<int>());
                return (false, new HashSet<int> { id }, new HashSet<int> { id });
            }
            var (a, b) = Operands(r);
            var left = Scan(a);
            if (r is KleeneStar)
            {
                foreach (var p in left.Last) follow[p].UnionWith(left.First);
                return (true, left.First, left.Last);
            }
            var right = Scan(b);
            if (r is Union)
            {
                left.First.UnionWith(right.First);
                left.Last.UnionWith(right.Last);
                return (left.Nullable || right.Nullable, left.First, left.Last);
            }
            foreach (var p in left.Last) follow[p].UnionWith(right.First);
            if (left.Nullable) left.First.UnionWith(right.First);
            if (right.Nullable) right.Last.UnionWith(left.Last);
            return (left.Nullable && right.Nullable, left.First, right.Last);
        }

        var root = Scan(expression);
        follow[0] = root.First;
        var states = Enumerable.Range(0, labels.Count)
            .Select(i => NewState(i, i == 0 ? root.Nullable : root.Last.Contains(i))).ToArray();
        var edges = new List<Transition>();
        for (var i = 0; i < states.Length; ++i)
            foreach (var j in follow[i]) edges.Add(new Transition(states[i], labels[j], states[j]));
        return new ExpressionNfa(edges, states[0], "Glushkov", states);
    }
}

// Both derivative equivalence and the active teacher compare two deterministic transition systems.
internal static class LanguageSearch
{
    internal static void CheckLetter(AbstractEvent symbol)
    {
        if (symbol is null) throw new ArgumentNullException(nameof(symbol));
        if (symbol is Empty or Epsilon) throw new ArgumentException("Expected a consuming event.", nameof(symbol));
    }

    internal static AbstractEvent[] Alphabet(IEnumerable<AbstractEvent> alphabet)
    {
        if (alphabet is null) throw new ArgumentNullException(nameof(alphabet));
        var letters = alphabet.Distinct().ToArray();
        foreach (var letter in letters) CheckLetter(letter);
        return letters;
    }

    internal static bool Equivalent<T>((T, T) start, AbstractEvent[] alphabet, Func<T, bool> marked,
        Func<T, AbstractEvent, T> left, Func<T, AbstractEvent, T> right, out IReadOnlyList<AbstractEvent> word)
    {
        var pending = new Queue<(T, T)>();
        var parents = new Dictionary<(T, T), ((T, T) Parent, AbstractEvent Letter)> { [start] = default };
        pending.Enqueue(start);
        while (pending.Count != 0)
        {
            var pair = pending.Dequeue();
            var (a, b) = pair;
            if (marked(a) != marked(b))
            {
                var path = new List<AbstractEvent>();
                while (parents[pair].Letter is AbstractEvent letter)
                {
                    path.Add(letter);
                    pair = parents[pair].Parent;
                }
                path.Reverse();
                word = path;
                return false;
            }
            foreach (var e in alphabet)
            {
                var next = (left(a, e), right(b, e));
                if (parents.TryAdd(next, (pair, e))) pending.Enqueue(next);
            }
        }
        word = Array.Empty<AbstractEvent>();
        return true;
    }
}
