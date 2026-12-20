using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UltraDES.Cif;

namespace UltraDES.Efa;

/// <summary>
/// Operators of <see cref="EfaExpression"/> trees (guards, update right-hand sides and predicates of extended finite
/// automata).
/// </summary>
/// <remarks>
/// The operator set follows the integer and Boolean expressions used for guards and actions by Sköldstam, Åkesson and
/// Fabian, "Modeling of discrete event systems using finite automata with variables", 46th IEEE Conference on Decision
/// and Control, 2007, pp. 3387-3392, doi:10.1109/CDC.2007.4434894, and maps one to one onto the CIF expression subset
/// supported by <see cref="CifExpression"/>. Integer division and modulo truncate toward zero, as in CIF.
/// </remarks>
public enum EfaOperator
{
    /// <summary>Boolean negation (one operand).</summary>
    Not,
    /// <summary>Integer negation (one operand).</summary>
    Negate,
    /// <summary>Boolean conjunction.</summary>
    And,
    /// <summary>Boolean disjunction.</summary>
    Or,
    /// <summary>Boolean implication.</summary>
    Implies,
    /// <summary>Boolean equivalence.</summary>
    Equivalent,
    /// <summary>Integer equality.</summary>
    Equal,
    /// <summary>Integer inequality.</summary>
    NotEqual,
    /// <summary>Integer less-than.</summary>
    Less,
    /// <summary>Integer less-than-or-equal.</summary>
    LessEqual,
    /// <summary>Integer greater-than.</summary>
    Greater,
    /// <summary>Integer greater-than-or-equal.</summary>
    GreaterEqual,
    /// <summary>Integer addition.</summary>
    Add,
    /// <summary>Integer subtraction.</summary>
    Subtract,
    /// <summary>Integer multiplication.</summary>
    Multiply,
    /// <summary>Integer division truncating toward zero (the divisor must be a non-zero constant for symbolic synthesis).</summary>
    Div,
    /// <summary>Integer remainder (the divisor must be a non-zero constant for symbolic synthesis).</summary>
    Mod,
    /// <summary>Integer minimum.</summary>
    Min,
    /// <summary>Integer maximum.</summary>
    Max
}

/// <summary>
/// Kind of an <see cref="EfaExpression"/> node.
/// </summary>
public enum EfaExpressionKind
{
    /// <summary>An integer or Boolean constant (<see cref="EfaExpression.Value"/>).</summary>
    Constant,
    /// <summary>A bounded integer variable; the node is the <see cref="EfaVariable"/> itself.</summary>
    Variable,
    /// <summary>The current location index of <see cref="EfaExpression.Automaton"/> (an integer).</summary>
    Location,
    /// <summary>A unary operator applied to <see cref="EfaExpression.Operands"/>[0].</summary>
    Unary,
    /// <summary>A binary operator applied to <see cref="EfaExpression.Operands"/>[0] and [1].</summary>
    Binary,
    /// <summary><c>if Operands[0] then Operands[1] else Operands[2]</c>.</summary>
    Conditional,
    /// <summary>Set membership: <c>Operands[0] in Values</c>.</summary>
    Membership
}

/// <summary>
/// Immutable expression over the bounded integer variables and the locations of extended finite automata (EFAs), used
/// for transition guards, update right-hand sides, state invariants and event conditions.
/// </summary>
/// <remarks>
/// <para>
/// EFAs (Sköldstam, Åkesson and Fabian, "Modeling of discrete event systems using finite automata with variables",
/// 46th IEEE CDC, 2007, pp. 3387-3392, doi:10.1109/CDC.2007.4434894) label transitions with a guard, a Boolean
/// expression over the variables, and an action, a set of assignments. This class is the expression language for both.
/// Boolean values are the integers 0 and 1. An expression can also refer to the current location of an EFA
/// (<see cref="LocationOf"/>, <see cref="ExtendedFiniteAutomaton.At(string)"/>), which is how guards extracted from a
/// symbolic supervisor are expressed (Miremadi, Åkesson and Lennartson, "Extraction and representation of a supervisor
/// using guards in extended finite automata", WODES 2008, pp. 193-199, doi:10.1109/WODES.2008.4605944).
/// </para>
/// <para>
/// C# operators are overloaded: <c>+ - *</c> and unary <c>-</c> build integer expressions, <c>&lt; &lt;= &gt; &gt;=</c>
/// build comparisons, and <c>&amp; | !</c> build Boolean connectives. Equality uses <see cref="EqualTo"/> and
/// <see cref="NotEqualTo"/> so that <c>==</c> keeps its reference meaning. Integers and <see cref="EfaVariable"/>
/// objects convert implicitly to expressions.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var count = new EfaVariable("count", 0, 3, initialValue: 0);
/// EfaExpression guard = count &lt; 3 &amp; machine.At("idle");
/// EfaUpdate update = count.Assign(count + 1);
/// </code>
/// </example>
public class EfaExpression
{
    private static readonly IReadOnlyList<EfaExpression> NoOperands = Array.Empty<EfaExpression>();

    /// <summary>The Boolean constant <c>true</c> (integer 1).</summary>
    public static readonly EfaExpression True = new EfaExpression(EfaExpressionKind.Constant, 1, true);

    /// <summary>The Boolean constant <c>false</c> (integer 0).</summary>
    public static readonly EfaExpression False = new EfaExpression(EfaExpressionKind.Constant, 0, true);

    private EfaExpression(EfaExpressionKind kind, int value, bool isBoolean)
    {
        Kind = kind;
        Value = value;
        IsBoolean = isBoolean;
        Operands = NoOperands;
        Values = Array.Empty<int>();
    }

    private EfaExpression(EfaExpressionKind kind, EfaOperator op, bool isBoolean, params EfaExpression[] operands)
    {
        Kind = kind;
        Operator = op;
        IsBoolean = isBoolean;
        Operands = operands;
        Values = Array.Empty<int>();
    }

    /// <summary>
    /// Creates the variable node of an <see cref="EfaVariable"/> (used only by the <see cref="EfaVariable"/> constructor).
    /// </summary>
    /// <param name="isBoolean">Whether the variable is Boolean (domain <c>[0, 1]</c> shown as <c>false</c>/<c>true</c>).</param>
    private protected EfaExpression(bool isBoolean)
    {
        Kind = EfaExpressionKind.Variable;
        IsBoolean = isBoolean;
        Operands = NoOperands;
        Values = Array.Empty<int>();
    }

    /// <summary>Gets the node kind.</summary>
    public EfaExpressionKind Kind { get; }

    /// <summary>Gets the operator of a <see cref="EfaExpressionKind.Unary"/> or <see cref="EfaExpressionKind.Binary"/> node.</summary>
    public EfaOperator Operator { get; }

    /// <summary>Gets the constant value of a <see cref="EfaExpressionKind.Constant"/> node (0 or 1 for Booleans).</summary>
    public int Value { get; }

    /// <summary>Gets the automaton of a <see cref="EfaExpressionKind.Location"/> node; <c>null</c> otherwise.</summary>
    public ExtendedFiniteAutomaton Automaton { get; private set; }

    /// <summary>Gets the operands of the node (empty for leaves).</summary>
    public IReadOnlyList<EfaExpression> Operands { get; }

    /// <summary>Gets the sorted value set of a <see cref="EfaExpressionKind.Membership"/> node; empty otherwise.</summary>
    public IReadOnlyList<int> Values { get; private set; }

    /// <summary>Gets a value indicating whether the expression is Boolean (a guard or predicate) rather than an integer.</summary>
    public bool IsBoolean { get; }

    /// <summary>Creates an integer constant.</summary>
    /// <param name="value">The constant value.</param>
    /// <returns>A new constant expression.</returns>
    public static EfaExpression Constant(int value) => new EfaExpression(EfaExpressionKind.Constant, value, false);

    /// <summary>Returns the Boolean constant <see cref="True"/> or <see cref="False"/>.</summary>
    /// <param name="value">The Boolean value.</param>
    /// <returns><see cref="True"/> if <paramref name="value"/> is <c>true</c>; otherwise <see cref="False"/>.</returns>
    public static EfaExpression Constant(bool value) => value ? True : False;

    /// <summary>
    /// Creates the integer expression whose value is the index, in <see cref="ExtendedFiniteAutomaton.Locations"/>, of
    /// the current location of <paramref name="automaton"/>.
    /// </summary>
    /// <param name="automaton">The automaton. Must not be <c>null</c>.</param>
    /// <returns>A new location expression.</returns>
    /// <remarks>Guards may refer to the locations of other EFAs, as allowed by Sköldstam et al. (2007).</remarks>
    public static EfaExpression LocationOf(ExtendedFiniteAutomaton automaton)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        return new EfaExpression(EfaExpressionKind.Location, 0, false) { Automaton = automaton };
    }

    /// <summary>Creates the Boolean negation of a predicate.</summary>
    /// <param name="operand">A Boolean expression.</param>
    /// <returns>The negation.</returns>
    public static EfaExpression Not(EfaExpression operand)
    {
        RequireBoolean(operand, nameof(operand));
        if (operand.Kind == EfaExpressionKind.Constant) return Constant(operand.Value == 0);
        return new EfaExpression(EfaExpressionKind.Unary, EfaOperator.Not, true, operand);
    }

    /// <summary>Creates the conjunction of predicates (<see cref="True"/> when empty).</summary>
    /// <param name="operands">Boolean expressions.</param>
    /// <returns>The conjunction, with constant operands simplified away.</returns>
    public static EfaExpression And(params EfaExpression[] operands) => Fold(EfaOperator.And, operands, True, False);

    /// <summary>Creates the disjunction of predicates (<see cref="False"/> when empty).</summary>
    /// <param name="operands">Boolean expressions.</param>
    /// <returns>The disjunction, with constant operands simplified away.</returns>
    public static EfaExpression Or(params EfaExpression[] operands) => Fold(EfaOperator.Or, operands, False, True);

    /// <summary>Creates the implication <paramref name="left"/> =&gt; <paramref name="right"/>.</summary>
    /// <param name="left">The antecedent (Boolean).</param>
    /// <param name="right">The consequent (Boolean).</param>
    /// <returns>The implication.</returns>
    public static EfaExpression Implies(EfaExpression left, EfaExpression right) => Binary(EfaOperator.Implies, left, right);

    /// <summary>Creates the equivalence of two predicates.</summary>
    /// <param name="left">A Boolean expression.</param>
    /// <param name="right">A Boolean expression.</param>
    /// <returns>The equivalence.</returns>
    public static EfaExpression Equivalent(EfaExpression left, EfaExpression right) => Binary(EfaOperator.Equivalent, left, right);

    /// <summary>Creates <c>min(left, right)</c>.</summary>
    /// <param name="left">An integer expression.</param>
    /// <param name="right">An integer expression.</param>
    /// <returns>The minimum.</returns>
    public static EfaExpression Min(EfaExpression left, EfaExpression right) => Binary(EfaOperator.Min, left, right);

    /// <summary>Creates <c>max(left, right)</c>.</summary>
    /// <param name="left">An integer expression.</param>
    /// <param name="right">An integer expression.</param>
    /// <returns>The maximum.</returns>
    public static EfaExpression Max(EfaExpression left, EfaExpression right) => Binary(EfaOperator.Max, left, right);

    /// <summary>Creates <c>left div right</c> (truncating integer division).</summary>
    /// <param name="left">An integer expression.</param>
    /// <param name="right">An integer expression; a non-zero constant for symbolic synthesis.</param>
    /// <returns>The quotient.</returns>
    public static EfaExpression Div(EfaExpression left, EfaExpression right) => Binary(EfaOperator.Div, left, right);

    /// <summary>Creates <c>left mod right</c>.</summary>
    /// <param name="left">An integer expression.</param>
    /// <param name="right">An integer expression; a non-zero constant for symbolic synthesis.</param>
    /// <returns>The remainder.</returns>
    public static EfaExpression Mod(EfaExpression left, EfaExpression right) => Binary(EfaOperator.Mod, left, right);

    /// <summary>Creates <c>if condition then whenTrue else whenFalse</c>.</summary>
    /// <param name="condition">A Boolean expression.</param>
    /// <param name="whenTrue">The value when the condition holds.</param>
    /// <param name="whenFalse">The value otherwise; same type (Boolean or integer) as <paramref name="whenTrue"/>.</param>
    /// <returns>The conditional expression.</returns>
    public static EfaExpression IfThenElse(EfaExpression condition, EfaExpression whenTrue, EfaExpression whenFalse)
    {
        RequireBoolean(condition, nameof(condition));
        if (whenTrue == null) throw new ArgumentNullException(nameof(whenTrue));
        if (whenFalse == null) throw new ArgumentNullException(nameof(whenFalse));
        if (whenTrue.IsBoolean != whenFalse.IsBoolean)
            throw new ArgumentException("Both branches of a conditional must have the same type.", nameof(whenFalse));
        return new EfaExpression(EfaExpressionKind.Conditional, default, whenTrue.IsBoolean, condition, whenTrue, whenFalse);
    }

    /// <summary>Creates the comparison <c>this = other</c>.</summary>
    /// <param name="other">The other operand.</param>
    /// <returns>The equality predicate.</returns>
    public EfaExpression EqualTo(EfaExpression other) => Binary(EfaOperator.Equal, this, other);

    /// <summary>Creates the comparison <c>this != other</c>.</summary>
    /// <param name="other">The other operand.</param>
    /// <returns>The inequality predicate.</returns>
    public EfaExpression NotEqualTo(EfaExpression other) => Binary(EfaOperator.NotEqual, this, other);

    /// <summary>Creates the membership predicate <c>this in {values}</c> for an integer expression.</summary>
    /// <param name="values">The admitted values (duplicates ignored). An empty set gives <see cref="False"/>.</param>
    /// <returns>The membership predicate.</returns>
    public EfaExpression In(IEnumerable<int> values)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        var sorted = values.Distinct().OrderBy(v => v).ToArray();
        if (sorted.Length == 0) return False;
        return new EfaExpression(EfaExpressionKind.Membership, default, true, this) { Values = sorted };
    }

    /// <summary>Creates the membership predicate <c>this in {values}</c>.</summary>
    /// <param name="values">The admitted values.</param>
    /// <returns>The membership predicate.</returns>
    public EfaExpression In(params int[] values) => In((IEnumerable<int>)values);

    /// <summary>Converts an integer to a constant expression.</summary>
    /// <param name="value">The integer to convert into a constant expression.</param>
    public static implicit operator EfaExpression(int value) => Constant(value);

    /// <summary>Converts a Boolean to <see cref="True"/> or <see cref="False"/>.</summary>
    /// <param name="value">The Boolean to convert into a constant expression.</param>
    public static implicit operator EfaExpression(bool value) => Constant(value);

    /// <summary>Integer addition.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a + b</c>.</returns>
    public static EfaExpression operator +(EfaExpression a, EfaExpression b) => Binary(EfaOperator.Add, a, b);
    /// <summary>Integer subtraction.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a - b</c>.</returns>
    public static EfaExpression operator -(EfaExpression a, EfaExpression b) => Binary(EfaOperator.Subtract, a, b);
    /// <summary>Integer multiplication.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a * b</c>.</returns>
    public static EfaExpression operator *(EfaExpression a, EfaExpression b) => Binary(EfaOperator.Multiply, a, b);
    /// <summary>Integer negation.</summary><param name="a">The integer operand.</param><returns><c>-a</c>.</returns>
    public static EfaExpression operator -(EfaExpression a)
    {
        RequireInteger(a, nameof(a));
        if (a.Kind == EfaExpressionKind.Constant) return Constant(-a.Value);
        return new EfaExpression(EfaExpressionKind.Unary, EfaOperator.Negate, false, a);
    }
    /// <summary>Less-than comparison.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a &lt; b</c>.</returns>
    public static EfaExpression operator <(EfaExpression a, EfaExpression b) => Binary(EfaOperator.Less, a, b);
    /// <summary>Greater-than comparison.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a &gt; b</c>.</returns>
    public static EfaExpression operator >(EfaExpression a, EfaExpression b) => Binary(EfaOperator.Greater, a, b);
    /// <summary>Less-than-or-equal comparison.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a &lt;= b</c>.</returns>
    public static EfaExpression operator <=(EfaExpression a, EfaExpression b) => Binary(EfaOperator.LessEqual, a, b);
    /// <summary>Greater-than-or-equal comparison.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a &gt;= b</c>.</returns>
    public static EfaExpression operator >=(EfaExpression a, EfaExpression b) => Binary(EfaOperator.GreaterEqual, a, b);
    /// <summary>Boolean conjunction.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a and b</c>.</returns>
    public static EfaExpression operator &(EfaExpression a, EfaExpression b) => And(a, b);
    /// <summary>Boolean disjunction.</summary><param name="a">Left operand.</param><param name="b">Right operand.</param><returns><c>a or b</c>.</returns>
    public static EfaExpression operator |(EfaExpression a, EfaExpression b) => Or(a, b);
    /// <summary>Boolean negation.</summary><param name="a">The Boolean operand.</param><returns><c>not a</c>.</returns>
    public static EfaExpression operator !(EfaExpression a) => Not(a);

    /// <summary>
    /// Evaluates the expression in a global state of an EFA system (Boolean results are 0 or 1).
    /// </summary>
    /// <param name="state">The state giving the current location of every automaton and the value of every variable.</param>
    /// <returns>The integer value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <c>null</c>.</exception>
    /// <exception cref="KeyNotFoundException">The expression refers to a variable or automaton missing from <paramref name="state"/>.</exception>
    /// <exception cref="DivideByZeroException">A division or modulo by zero occurs.</exception>
    public int Evaluate(EfaState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        switch (Kind)
        {
            case EfaExpressionKind.Constant: return Value;
            case EfaExpressionKind.Variable: return state[(EfaVariable)this];
            case EfaExpressionKind.Location: return state.LocationIndex(Automaton);
            case EfaExpressionKind.Membership:
                return Array.BinarySearch((int[])Values, Operands[0].Evaluate(state)) >= 0 ? 1 : 0;
            case EfaExpressionKind.Conditional:
                return Operands[0].Evaluate(state) != 0 ? Operands[1].Evaluate(state) : Operands[2].Evaluate(state);
            case EfaExpressionKind.Unary:
                var u = Operands[0].Evaluate(state);
                return Operator == EfaOperator.Not ? (u == 0 ? 1 : 0) : -u;
        }

        var l = Operands[0].Evaluate(state);
        switch (Operator)
        {
            case EfaOperator.And: return l == 0 ? 0 : (Operands[1].Evaluate(state) != 0 ? 1 : 0);
            case EfaOperator.Or: return l != 0 ? 1 : (Operands[1].Evaluate(state) != 0 ? 1 : 0);
            case EfaOperator.Implies: return l == 0 ? 1 : (Operands[1].Evaluate(state) != 0 ? 1 : 0);
        }

        var r = Operands[1].Evaluate(state);
        return Operator switch
        {
            EfaOperator.Equivalent => (l != 0) == (r != 0) ? 1 : 0,
            EfaOperator.Equal => l == r ? 1 : 0,
            EfaOperator.NotEqual => l != r ? 1 : 0,
            EfaOperator.Less => l < r ? 1 : 0,
            EfaOperator.LessEqual => l <= r ? 1 : 0,
            EfaOperator.Greater => l > r ? 1 : 0,
            EfaOperator.GreaterEqual => l >= r ? 1 : 0,
            EfaOperator.Add => checked(l + r),
            EfaOperator.Subtract => checked(l - r),
            EfaOperator.Multiply => checked(l * r),
            EfaOperator.Div => l / r,
            EfaOperator.Mod => l % r,
            EfaOperator.Min => Math.Min(l, r),
            EfaOperator.Max => Math.Max(l, r),
            _ => throw new InvalidOperationException($"Unknown operator {Operator}.")
        };
    }

    /// <summary>Evaluates a Boolean expression in a global state.</summary>
    /// <param name="state">The global state (locations and variable values) in which the expression is evaluated.</param>
    /// <returns><c>true</c> if the expression evaluates to a non-zero value.</returns>
    public bool EvaluateBoolean(EfaState state) => Evaluate(state) != 0;

    /// <summary>Returns the variables referenced by this expression, in order of first occurrence.</summary>
    /// <returns>A new list of distinct variables.</returns>
    public IReadOnlyList<EfaVariable> ReferencedVariables()
    {
        var result = new List<EfaVariable>();
        var seen = new HashSet<EfaVariable>();
        Walk(e => { if (e is EfaVariable v && seen.Add(v)) result.Add(v); });
        return result;
    }

    /// <summary>Returns the automata whose location this expression refers to, in order of first occurrence.</summary>
    /// <returns>A new list of distinct automata.</returns>
    public IReadOnlyList<ExtendedFiniteAutomaton> ReferencedAutomata()
    {
        var result = new List<ExtendedFiniteAutomaton>();
        var seen = new HashSet<ExtendedFiniteAutomaton>();
        Walk(e => { if (e.Kind == EfaExpressionKind.Location && seen.Add(e.Automaton)) result.Add(e.Automaton); });
        return result;
    }

    /// <summary>
    /// Returns a readable infix rendering (CIF-like syntax: <c>and</c>, <c>or</c>, <c>not</c>, <c>=</c>, <c>!=</c>,
    /// <c>in {...}</c>). Locations are printed as <c>Automaton = location</c>.
    /// </summary>
    /// <returns>The rendering.</returns>
    public override string ToString() => Render(0);

    internal virtual string Render(int parentPrecedence)
    {
        switch (Kind)
        {
            case EfaExpressionKind.Constant:
                return IsBoolean ? (Value != 0 ? "true" : "false") : Value.ToString(CultureInfo.InvariantCulture);
            case EfaExpressionKind.Location:
                return Automaton.Name;
            case EfaExpressionKind.Membership:
                return RenderMembership(parentPrecedence);
            case EfaExpressionKind.Conditional:
                return $"(if {Operands[0].Render(0)} then {Operands[1].Render(0)} else {Operands[2].Render(0)})";
            case EfaExpressionKind.Unary:
                var inner = Operands[0].Render(Precedence(EfaOperator.Not) + 1);
                return Wrap(Operator == EfaOperator.Not ? "not " + inner : "-" + inner, Precedence(EfaOperator.Not), parentPrecedence);
            case EfaExpressionKind.Binary:
                if (Operator == EfaOperator.Min || Operator == EfaOperator.Max)
                    return $"{(Operator == EfaOperator.Min ? "min" : "max")}({Operands[0].Render(0)}, {Operands[1].Render(0)})";
                var p = Precedence(Operator);
                var assoc = Operator == EfaOperator.And || Operator == EfaOperator.Or ||
                            Operator == EfaOperator.Add || Operator == EfaOperator.Multiply;
                var left = Operands[0].Render(assoc ? p : p + 1);
                var right = Operands[1].Render(p + 1);
                if (assoc && Operands[1].Kind == EfaExpressionKind.Binary && Operands[1].Operator == Operator)
                    right = Operands[1].Render(p);
                return Wrap($"{left} {Symbol(Operator)} {right}", p, parentPrecedence);
        }

        return "?";
    }

    private string RenderMembership(int parentPrecedence)
    {
        var operand = Operands[0];
        Func<int, string> name = v => v.ToString(CultureInfo.InvariantCulture);
        var low = int.MinValue;
        var high = int.MaxValue;
        if (operand.Kind == EfaExpressionKind.Location)
        {
            var locs = operand.Automaton.Locations;
            name = v => v >= 0 && v < locs.Count ? locs[v] : v.ToString(CultureInfo.InvariantCulture);
            low = 0;
            high = locs.Count - 1;
        }
        else if (operand is EfaVariable variable)
        {
            if (variable.IsBoolean) name = v => v != 0 ? "true" : "false";
            low = variable.Lower;
            high = variable.Upper;
        }

        var lhs = operand.Render(Precedence(EfaOperator.Equal) + 1);
        var p = Precedence(EfaOperator.Equal);
        var values = Values;
        if (values.Count == 1)
        {
            if (operand is EfaVariable bv && bv.IsBoolean)
                return values[0] != 0 ? Wrap(lhs, p, parentPrecedence) : Wrap("not " + lhs, Precedence(EfaOperator.Not), parentPrecedence);
            return Wrap($"{lhs} = {name(values[0])}", p, parentPrecedence);
        }

        // A contiguous range is printed as bounds, and a set missing one value of a small domain as an inequality.
        var contiguous = values[values.Count - 1] - values[0] == values.Count - 1;
        if (contiguous && operand.Kind != EfaExpressionKind.Location)
        {
            var parts = new List<string>();
            if (values[0] > low) parts.Add($"{lhs} >= {name(values[0])}");
            if (values[values.Count - 1] < high) parts.Add($"{lhs} <= {name(values[values.Count - 1])}");
            if (parts.Count == 0) return "true";
            return parts.Count == 1 ? Wrap(parts[0], p, parentPrecedence) : Wrap(string.Join(" and ", parts), Precedence(EfaOperator.And), parentPrecedence);
        }

        if (low != int.MinValue && (long)high - low + 1 == values.Count + 1)
        {
            for (var v = low; v <= high; v++)
                if (Array.BinarySearch((int[])values, v) < 0)
                    return Wrap($"{lhs} != {name(v)}", p, parentPrecedence);
        }

        return Wrap($"{lhs} in {{{string.Join(", ", values.Select(name))}}}", p, parentPrecedence);
    }

    internal CifExpression ToCif(Func<EfaVariable, CifVariable> variables, Func<ExtendedFiniteAutomaton, CifVariable> locations)
    {
        switch (Kind)
        {
            case EfaExpressionKind.Constant:
                return IsBoolean ? (Value != 0 ? CifBoolConstant.True : CifBoolConstant.False) : new CifIntConstant(Value);
            case EfaExpressionKind.Variable:
                return new CifVariableReference(variables((EfaVariable)this));
            case EfaExpressionKind.Location:
                return new CifVariableReference(locations(Automaton));
            case EfaExpressionKind.Membership:
            {
                if (Operands[0] is EfaVariable bv && bv.IsBoolean)
                {
                    var hasFalse = Array.BinarySearch((int[])Values, 0) >= 0;
                    var hasTrue = Array.BinarySearch((int[])Values, 1) >= 0;
                    if (hasFalse && hasTrue) return CifBoolConstant.True;
                    if (!hasFalse && !hasTrue) return CifBoolConstant.False;
                    var reference = new CifVariableReference(variables(bv));
                    return hasTrue ? reference : new CifUnaryExpression(CifUnaryOperator.Not, reference);
                }
                var operand = Operands[0].ToCif(variables, locations);
                CifExpression acc = null;
                foreach (var v in Values)
                {
                    CifExpression eq = new CifBinaryExpression(CifBinaryOperator.Equal, operand, new CifIntConstant(v));
                    acc = acc == null ? eq : new CifBinaryExpression(CifBinaryOperator.Or, acc, eq);
                }
                return acc ?? CifBoolConstant.False;
            }
            case EfaExpressionKind.Conditional:
                return new CifIfExpression(
                    new[] { Operands[0].ToCif(variables, locations) },
                    new[] { Operands[1].ToCif(variables, locations) },
                    Operands[2].ToCif(variables, locations));
            case EfaExpressionKind.Unary:
                return new CifUnaryExpression(
                    Operator == EfaOperator.Not ? CifUnaryOperator.Not : CifUnaryOperator.Negate,
                    Operands[0].ToCif(variables, locations));
            default:
                return new CifBinaryExpression(
                    ToCifOperator(Operator),
                    Operands[0].ToCif(variables, locations),
                    Operands[1].ToCif(variables, locations));
        }
    }

    internal static EfaExpression FromCif(CifExpression expression, Func<CifVariable, EfaExpression> variables)
    {
        switch (expression)
        {
            case CifBoolConstant b: return Constant(b.Value);
            case CifIntConstant i: return Constant(i.Value);
            case CifVariableReference r: return variables(r.Variable);
            case CifUnaryExpression u:
                var operand = FromCif(u.Operand, variables);
                return u.Op == CifUnaryOperator.Not ? Not(operand) : -operand;
            case CifBinaryExpression bin:
                var left = FromCif(bin.Left, variables);
                var right = FromCif(bin.Right, variables);
                var op = FromCifOperator(bin.Op);
                return op switch
                {
                    EfaOperator.And => And(left, right),
                    EfaOperator.Or => Or(left, right),
                    _ => Binary(op, left, right)
                };
            case CifIfExpression ife:
                var result = FromCif(ife.ElseValue, variables);
                for (var k = ife.Conditions.Count - 1; k >= 0; k--)
                    result = IfThenElse(FromCif(ife.Conditions[k], variables), FromCif(ife.Values[k], variables), result);
                return result;
            default:
                throw new NotSupportedException($"Unsupported CIF expression '{expression}'.");
        }
    }

    private void Walk(Action<EfaExpression> visit)
    {
        var stack = new Stack<EfaExpression>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            visit(e);
            for (var i = e.Operands.Count - 1; i >= 0; i--) stack.Push(e.Operands[i]);
        }
    }

    private static EfaExpression Binary(EfaOperator op, EfaExpression a, EfaExpression b)
    {
        if (a == null) throw new ArgumentNullException(nameof(a));
        if (b == null) throw new ArgumentNullException(nameof(b));
        bool boolOperands = op is EfaOperator.And or EfaOperator.Or or EfaOperator.Implies or EfaOperator.Equivalent;
        bool boolResult = boolOperands || op is EfaOperator.Equal or EfaOperator.NotEqual or EfaOperator.Less or
            EfaOperator.LessEqual or EfaOperator.Greater or EfaOperator.GreaterEqual;
        if (boolOperands)
        {
            RequireBoolean(a, nameof(a));
            RequireBoolean(b, nameof(b));
        }
        else if (op is not (EfaOperator.Equal or EfaOperator.NotEqual))
        {
            RequireInteger(a, nameof(a));
            RequireInteger(b, nameof(b));
        }

        return new EfaExpression(EfaExpressionKind.Binary, op, boolResult, a, b);
    }

    private static EfaExpression Fold(EfaOperator op, EfaExpression[] operands, EfaExpression unit, EfaExpression zero)
    {
        if (operands == null) throw new ArgumentNullException(nameof(operands));
        EfaExpression acc = null;
        foreach (var o in operands)
        {
            RequireBoolean(o, nameof(operands));
            if (o.Kind == EfaExpressionKind.Constant)
            {
                if (o.Value == zero.Value) return zero;
                continue;
            }
            acc = acc == null ? o : new EfaExpression(EfaExpressionKind.Binary, op, true, acc, o);
        }
        return acc ?? unit;
    }

    private static void RequireBoolean(EfaExpression e, string name)
    {
        if (e == null) throw new ArgumentNullException(name);
        if (!e.IsBoolean) throw new ArgumentException($"Expected a Boolean expression, got '{e}'.", name);
    }

    private static void RequireInteger(EfaExpression e, string name)
    {
        if (e == null) throw new ArgumentNullException(name);
        if (e.IsBoolean) throw new ArgumentException($"Expected an integer expression, got '{e}'.", name);
    }

    private static string Wrap(string text, int precedence, int parentPrecedence) =>
        precedence < parentPrecedence ? "(" + text + ")" : text;

    private static int Precedence(EfaOperator op) => op switch
    {
        EfaOperator.Implies or EfaOperator.Equivalent => 1,
        EfaOperator.Or => 2,
        EfaOperator.And => 3,
        EfaOperator.Equal or EfaOperator.NotEqual or EfaOperator.Less or EfaOperator.LessEqual or
            EfaOperator.Greater or EfaOperator.GreaterEqual => 4,
        EfaOperator.Add or EfaOperator.Subtract => 5,
        EfaOperator.Multiply or EfaOperator.Div or EfaOperator.Mod => 6,
        _ => 7
    };

    private static string Symbol(EfaOperator op) => op switch
    {
        EfaOperator.And => "and",
        EfaOperator.Or => "or",
        EfaOperator.Implies => "=>",
        EfaOperator.Equivalent => "<=>",
        EfaOperator.Equal => "=",
        EfaOperator.NotEqual => "!=",
        EfaOperator.Less => "<",
        EfaOperator.LessEqual => "<=",
        EfaOperator.Greater => ">",
        EfaOperator.GreaterEqual => ">=",
        EfaOperator.Add => "+",
        EfaOperator.Subtract => "-",
        EfaOperator.Multiply => "*",
        EfaOperator.Div => "div",
        EfaOperator.Mod => "mod",
        _ => op.ToString()
    };

    private static CifBinaryOperator ToCifOperator(EfaOperator op) => op switch
    {
        EfaOperator.And => CifBinaryOperator.And,
        EfaOperator.Or => CifBinaryOperator.Or,
        EfaOperator.Implies => CifBinaryOperator.Implies,
        EfaOperator.Equivalent => CifBinaryOperator.Equivalent,
        EfaOperator.Equal => CifBinaryOperator.Equal,
        EfaOperator.NotEqual => CifBinaryOperator.NotEqual,
        EfaOperator.Less => CifBinaryOperator.Less,
        EfaOperator.LessEqual => CifBinaryOperator.LessEqual,
        EfaOperator.Greater => CifBinaryOperator.Greater,
        EfaOperator.GreaterEqual => CifBinaryOperator.GreaterEqual,
        EfaOperator.Add => CifBinaryOperator.Add,
        EfaOperator.Subtract => CifBinaryOperator.Subtract,
        EfaOperator.Multiply => CifBinaryOperator.Multiply,
        EfaOperator.Div => CifBinaryOperator.Div,
        EfaOperator.Mod => CifBinaryOperator.Mod,
        EfaOperator.Min => CifBinaryOperator.Min,
        EfaOperator.Max => CifBinaryOperator.Max,
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    private static EfaOperator FromCifOperator(CifBinaryOperator op) => op switch
    {
        CifBinaryOperator.And => EfaOperator.And,
        CifBinaryOperator.Or => EfaOperator.Or,
        CifBinaryOperator.Implies => EfaOperator.Implies,
        CifBinaryOperator.Equivalent => EfaOperator.Equivalent,
        CifBinaryOperator.Equal => EfaOperator.Equal,
        CifBinaryOperator.NotEqual => EfaOperator.NotEqual,
        CifBinaryOperator.Less => EfaOperator.Less,
        CifBinaryOperator.LessEqual => EfaOperator.LessEqual,
        CifBinaryOperator.Greater => EfaOperator.Greater,
        CifBinaryOperator.GreaterEqual => EfaOperator.GreaterEqual,
        CifBinaryOperator.Add => EfaOperator.Add,
        CifBinaryOperator.Subtract => EfaOperator.Subtract,
        CifBinaryOperator.Multiply => EfaOperator.Multiply,
        CifBinaryOperator.Div => EfaOperator.Div,
        CifBinaryOperator.Mod => EfaOperator.Mod,
        CifBinaryOperator.Min => EfaOperator.Min,
        CifBinaryOperator.Max => EfaOperator.Max,
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };
}
