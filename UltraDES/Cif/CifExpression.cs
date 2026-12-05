using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace UltraDES.Cif;

/// <summary>
/// Unary operators supported in elaborated <see cref="CifExpression"/> trees.
/// </summary>
public enum CifUnaryOperator
{
    /// <summary>
    /// Logical negation (<c>not</c>); maps <c>0</c> to <c>1</c> and any non-zero value to <c>0</c>.
    /// </summary>
    Not,

    /// <summary>
    /// Checked signed 32-bit integer arithmetic negation (<c>-</c>); throws <see cref="CifEvaluationException"/>
    /// when applied to <see cref="int.MinValue"/>.
    /// </summary>
    Negate
}

/// <summary>
/// Binary operators supported in elaborated <see cref="CifExpression"/> trees.
/// </summary>
public enum CifBinaryOperator
{
    /// <summary>Short-circuiting logical conjunction (<c>and</c>).</summary>
    And,

    /// <summary>Short-circuiting logical disjunction (<c>or</c>).</summary>
    Or,

    /// <summary>Short-circuiting logical implication (<c>=&gt;</c>).</summary>
    Implies,

    /// <summary>Logical biconditional / equivalence (<c>&lt;=&gt;</c>); evaluates both operands.</summary>
    Equivalent,

    /// <summary>Equality comparison (<c>=</c>) yielding <c>1</c> when equal and <c>0</c> otherwise.</summary>
    Equal,

    /// <summary>Inequality comparison (<c>!=</c>) yielding <c>1</c> when unequal and <c>0</c> otherwise.</summary>
    NotEqual,

    /// <summary>Signed integer less-than comparison (<c>&lt;</c>).</summary>
    Less,

    /// <summary>Signed integer less-than-or-equal comparison (<c>&lt;=</c>).</summary>
    LessEqual,

    /// <summary>Signed integer greater-than comparison (<c>&gt;</c>).</summary>
    Greater,

    /// <summary>Signed integer greater-than-or-equal comparison (<c>&gt;=</c>).</summary>
    GreaterEqual,

    /// <summary>Checked 32-bit signed integer addition (<c>+</c>).</summary>
    Add,

    /// <summary>Checked 32-bit signed integer subtraction (<c>-</c>).</summary>
    Subtract,

    /// <summary>Checked 32-bit signed integer multiplication (<c>*</c>).</summary>
    Multiply,

    /// <summary>Signed integer division truncated toward zero (<c>div</c>).</summary>
    Div,

    /// <summary>Signed integer remainder with the sign of the dividend (<c>mod</c>).</summary>
    Mod,

    /// <summary>Minimum of two signed integers (<c>min</c>).</summary>
    Min,

    /// <summary>Maximum of two signed integers (<c>max</c>).</summary>
    Max
}

/// <summary>
/// Base class for immutable, elaborated CIF expression trees evaluated over finite-domain model variables.
/// </summary>
/// <remarks>
/// <para>
/// All concrete node types (<see cref="CifBoolConstant"/>, <see cref="CifIntConstant"/>,
/// <see cref="CifVariableReference"/>, <see cref="CifUnaryExpression"/>, <see cref="CifBinaryExpression"/>, and
/// <see cref="CifIfExpression"/>) are immutable and safe for concurrent read-only evaluation and formatting.
/// </para>
/// <para>
/// Boolean values are represented uniformly as integers (<c>0</c> for <c>false</c>, <c>1</c> for <c>true</c>) so that
/// every expression evaluates to a 32-bit signed <see cref="int"/> over the flat variable valuation vector of a
/// <see cref="CifModel"/>.
/// </para>
/// <para>
/// Reference: Eclipse ESCET documentation, "CIF language reference", https://eclipse.dev/escet/cif/ (version 0.9).
/// </para>
/// </remarks>
public abstract class CifExpression
{
    /// <summary>
    /// Gets a value indicating whether this expression has boolean type (evaluating to <c>0</c> for <c>false</c>
    /// or <c>1</c> for <c>true</c>) rather than integer type.
    /// </summary>
    public abstract bool IsBoolean { get; }

    /// <summary>
    /// Evaluates this expression tree under the specified variable valuation.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/>. Boolean variables are encoded as <c>0</c> (<c>false</c>)
    /// or non-zero (<c>true</c>), and location or enumeration variables as their integer codes. Must not be <c>null</c>.
    /// </param>
    /// <returns>
    /// The signed 32-bit integer value of the expression, or <c>0</c> (<c>false</c>) / <c>1</c> (<c>true</c>) when
    /// <see cref="IsBoolean"/> is <c>true</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A referenced <see cref="CifVariable.Index"/> is negative or greater than or equal to
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Evaluation fails due to division or modulo by zero, signed 32-bit integer overflow, or an unrecognized operator.
    /// </exception>
    /// <remarks>
    /// Evaluates recursively in <c>O(|E|)</c> time and <c>O(d)</c> call-stack space, where <c>|E|</c> is the number of
    /// expression nodes and <c>d</c> is the tree depth. Short-circuiting operators and conditional branches avoid
    /// evaluating untaken subexpressions.
    /// </remarks>
    public abstract int Evaluate(IReadOnlyList<int> valuation);

    /// <summary>
    /// Formats this expression in CIF syntax with minimal parenthesization based on operator precedence.
    /// </summary>
    /// <returns>A CIF-syntax string representation of this expression.</returns>
    /// <exception cref="InvalidOperationException">
    /// A unary or binary subexpression holds an unrecognized operator enum value.
    /// </exception>
    public abstract override string ToString();

    internal abstract int Precedence { get; }

    internal static string FormatChild(CifExpression child, int parentPrecedence, bool isRightOperand)
    {
        bool needParens = isRightOperand
            ? child.Precedence <= parentPrecedence
            : child.Precedence < parentPrecedence;
        return needParens ? $"({child})" : child.ToString();
    }
}

/// <summary>
/// Immutable boolean constant expression (<c>true</c> or <c>false</c>).
/// </summary>
public sealed class CifBoolConstant : CifExpression
{
    /// <summary>
    /// Shared singleton instance representing the boolean constant <c>true</c>.
    /// </summary>
    public static readonly CifBoolConstant True = new CifBoolConstant(true);

    /// <summary>
    /// Shared singleton instance representing the boolean constant <c>false</c>.
    /// </summary>
    public static readonly CifBoolConstant False = new CifBoolConstant(false);

    /// <summary>
    /// Gets the boolean constant value represented by this node.
    /// </summary>
    public bool Value { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifBoolConstant"/> class with the specified value.
    /// </summary>
    /// <param name="value">The boolean literal value.</param>
    public CifBoolConstant(bool value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets a value indicating whether this expression is boolean; always returns <c>true</c>.
    /// </summary>
    public override bool IsBoolean => true;

    internal override int Precedence => 100;

    /// <summary>
    /// Returns <c>1</c> if <see cref="Value"/> is <c>true</c>, or <c>0</c> if <see cref="Value"/> is <c>false</c>.
    /// </summary>
    /// <param name="valuation">Variable valuation (unused, but must not be <c>null</c>).</param>
    /// <returns><c>1</c> for <c>true</c>; <c>0</c> for <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));
        return Value ? 1 : 0;
    }

    /// <summary>
    /// Returns <c>"true"</c> or <c>"false"</c>.
    /// </summary>
    /// <returns>The CIF boolean literal string.</returns>
    public override string ToString() => Value ? "true" : "false";
}

/// <summary>
/// Immutable signed 32-bit integer constant expression.
/// </summary>
public sealed class CifIntConstant : CifExpression
{
    /// <summary>
    /// Gets the signed 32-bit integer constant value represented by this node.
    /// </summary>
    public int Value { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifIntConstant"/> class with the specified integer value.
    /// </summary>
    /// <param name="value">The integer literal value.</param>
    public CifIntConstant(int value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets a value indicating whether this expression is boolean; always returns <c>false</c>.
    /// </summary>
    public override bool IsBoolean => false;

    internal override int Precedence => Value < 0 ? 80 : 100;

    /// <summary>
    /// Returns <see cref="Value"/> regardless of variable assignments.
    /// </summary>
    /// <param name="valuation">Variable valuation (unused, but must not be <c>null</c>).</param>
    /// <returns>The constant <see cref="Value"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));
        return Value;
    }

    /// <summary>
    /// Formats <see cref="Value"/> using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <returns>The invariant decimal representation of <see cref="Value"/>.</returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Immutable reference to an elaborated <see cref="CifVariable"/> (an automaton location variable or discrete variable).
/// </summary>
public sealed class CifVariableReference : CifExpression
{
    /// <summary>
    /// Gets the referenced finite-domain model variable.
    /// </summary>
    public CifVariable Variable { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifVariableReference"/> class for the specified variable.
    /// </summary>
    /// <param name="variable">The model variable to reference. Must not be <c>null</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="variable"/> is <c>null</c>.</exception>
    public CifVariableReference(CifVariable variable)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
    }

    /// <summary>
    /// Gets a value indicating whether this expression is boolean, equal to <see cref="CifVariable.IsBoolean"/>.
    /// </summary>
    public override bool IsBoolean => Variable.IsBoolean;

    internal override int Precedence => 100;

    /// <summary>
    /// Looks up the value of <see cref="Variable"/> at <see cref="CifVariable.Index"/> in <paramref name="valuation"/>.
    /// </summary>
    /// <param name="valuation">Variable values indexed by <see cref="CifVariable.Index"/>. Must not be <c>null</c>.</param>
    /// <returns>The integer value assigned to <see cref="Variable"/> in <paramref name="valuation"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="CifVariable.Index"/> is negative or greater than or equal to
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));
        if (Variable.Index < 0 || Variable.Index >= valuation.Count)
            throw new ArgumentOutOfRangeException(
                nameof(valuation),
                $"Variable '{Variable.Name}' index {Variable.Index} is outside valuation length {valuation.Count}.");
        return valuation[Variable.Index];
    }

    /// <summary>
    /// Returns the absolute dotted name of <see cref="Variable"/>.
    /// </summary>
    /// <returns><see cref="CifVariable.Name"/>.</returns>
    public override string ToString() => Variable.Name;
}

/// <summary>
/// Immutable unary expression applying <see cref="CifUnaryOperator.Not"/> or <see cref="CifUnaryOperator.Negate"/>
/// to a single operand expression.
/// </summary>
public sealed class CifUnaryExpression : CifExpression
{
    /// <summary>
    /// Gets the unary operator applied to <see cref="Operand"/>.
    /// </summary>
    public CifUnaryOperator Op { get; }

    /// <summary>
    /// Gets the operand subexpression.
    /// </summary>
    public CifExpression Operand { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifUnaryExpression"/> class.
    /// </summary>
    /// <param name="op">The unary operator to apply.</param>
    /// <param name="operand">The operand expression. Must not be <c>null</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="operand"/> is <c>null</c>.</exception>
    public CifUnaryExpression(CifUnaryOperator op, CifExpression operand)
    {
        Op = op;
        Operand = operand ?? throw new ArgumentNullException(nameof(operand));
    }

    /// <summary>
    /// Gets a value indicating whether this expression is boolean (<c>true</c> for <see cref="CifUnaryOperator.Not"/>;
    /// <c>false</c> otherwise).
    /// </summary>
    public override bool IsBoolean => Op == CifUnaryOperator.Not;

    internal override int Precedence => 80;

    /// <summary>
    /// Evaluates <see cref="Operand"/> under <paramref name="valuation"/> and applies <see cref="Op"/>.
    /// </summary>
    /// <param name="valuation">Variable values indexed by <see cref="CifVariable.Index"/>. Must not be <c>null</c>.</param>
    /// <returns>
    /// <c>1</c> if <see cref="Operand"/> evaluates to <c>0</c> and <c>0</c> otherwise for <see cref="CifUnaryOperator.Not"/>;
    /// the arithmetic negation of <see cref="Operand"/> for <see cref="CifUnaryOperator.Negate"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A variable referenced in <see cref="Operand"/> has an index outside <paramref name="valuation"/>.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// <see cref="Op"/> is <see cref="CifUnaryOperator.Negate"/> and <see cref="Operand"/> evaluates to
    /// <see cref="int.MinValue"/>, <see cref="Op"/> is unrecognized, or evaluating <see cref="Operand"/> fails.
    /// </exception>
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));

        int v = Operand.Evaluate(valuation);
        switch (Op)
        {
            case CifUnaryOperator.Not:
                return v == 0 ? 1 : 0;
            case CifUnaryOperator.Negate:
                if (v == int.MinValue)
                    throw new CifEvaluationException("Integer overflow in unary negation.");
                return -v;
            default:
                throw new CifEvaluationException($"Unknown unary operator '{Op}'.");
        }
    }

    /// <summary>
    /// Formats this unary expression in CIF syntax (<c>not ...</c> or <c>-...</c>), parenthesizing <see cref="Operand"/>
    /// when required by precedence.
    /// </summary>
    /// <returns>The CIF-syntax representation of this unary expression.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Op"/> is not a recognized <see cref="CifUnaryOperator"/>.</exception>
    public override string ToString()
    {
        switch (Op)
        {
            case CifUnaryOperator.Not:
                return Operand.Precedence < Precedence
                    ? $"not ({Operand})"
                    : $"not {Operand}";
            case CifUnaryOperator.Negate:
                return Operand.Precedence <= Precedence
                    ? $"-({Operand})"
                    : $"-{Operand}";
            default:
                throw new InvalidOperationException($"Unknown unary operator '{Op}'.");
        }
    }
}

/// <summary>
/// Immutable binary expression applying a <see cref="CifBinaryOperator"/> to two operand expressions.
/// </summary>
public sealed class CifBinaryExpression : CifExpression
{
    /// <summary>
    /// Gets the binary operator applied to <see cref="Left"/> and <see cref="Right"/>.
    /// </summary>
    public CifBinaryOperator Op { get; }

    /// <summary>
    /// Gets the left operand subexpression.
    /// </summary>
    public CifExpression Left { get; }

    /// <summary>
    /// Gets the right operand subexpression.
    /// </summary>
    public CifExpression Right { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifBinaryExpression"/> class.
    /// </summary>
    /// <param name="op">The binary operator to apply.</param>
    /// <param name="left">The left operand expression. Must not be <c>null</c>.</param>
    /// <param name="right">The right operand expression. Must not be <c>null</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is <c>null</c>.</exception>
    public CifBinaryExpression(CifBinaryOperator op, CifExpression left, CifExpression right)
    {
        Op = op;
        Left = left ?? throw new ArgumentNullException(nameof(left));
        Right = right ?? throw new ArgumentNullException(nameof(right));
    }

    /// <summary>
    /// Gets a value indicating whether this expression is boolean (<c>true</c> for logical and relational operators;
    /// <c>false</c> for arithmetic, <c>min</c>, and <c>max</c> operators).
    /// </summary>
    public override bool IsBoolean => Op switch
    {
        CifBinaryOperator.And => true,
        CifBinaryOperator.Or => true,
        CifBinaryOperator.Implies => true,
        CifBinaryOperator.Equivalent => true,
        CifBinaryOperator.Equal => true,
        CifBinaryOperator.NotEqual => true,
        CifBinaryOperator.Less => true,
        CifBinaryOperator.LessEqual => true,
        CifBinaryOperator.Greater => true,
        CifBinaryOperator.GreaterEqual => true,
        _ => false
    };

    internal override int Precedence => Op switch
    {
        CifBinaryOperator.Equivalent => 10,
        CifBinaryOperator.Implies => 20,
        CifBinaryOperator.Or => 30,
        CifBinaryOperator.And => 40,
        CifBinaryOperator.Equal => 50,
        CifBinaryOperator.NotEqual => 50,
        CifBinaryOperator.Less => 50,
        CifBinaryOperator.LessEqual => 50,
        CifBinaryOperator.Greater => 50,
        CifBinaryOperator.GreaterEqual => 50,
        CifBinaryOperator.Add => 60,
        CifBinaryOperator.Subtract => 60,
        CifBinaryOperator.Multiply => 70,
        CifBinaryOperator.Div => 70,
        CifBinaryOperator.Mod => 70,
        CifBinaryOperator.Min => 100,
        CifBinaryOperator.Max => 100,
        _ => 100
    };

    /// <summary>
    /// Evaluates this binary expression under <paramref name="valuation"/> using CIF short-circuiting and
    /// checked 32-bit integer arithmetic semantics.
    /// </summary>
    /// <param name="valuation">Variable values indexed by <see cref="CifVariable.Index"/>. Must not be <c>null</c>.</param>
    /// <returns>
    /// The signed 32-bit integer result, or <c>0</c> / <c>1</c> for logical and relational operators.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A variable referenced in an evaluated operand has an index outside <paramref name="valuation"/>.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Division or modulo by zero occurs, checked signed 32-bit arithmetic overflows (including
    /// <c>int.MinValue div -1</c>), <see cref="Op"/> is unrecognized, or evaluating an operand fails.
    /// </exception>
    /// <remarks>
    /// <see cref="CifBinaryOperator.And"/>, <see cref="CifBinaryOperator.Or"/>, and
    /// <see cref="CifBinaryOperator.Implies"/> short-circuit left-to-right and do not evaluate <see cref="Right"/>
    /// when <see cref="Left"/> determines the result. For <see cref="CifBinaryOperator.Mod"/>,
    /// <c>int.MinValue mod -1</c> returns <c>0</c> without overflowing.
    /// </remarks>
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));

        // Short-circuit boolean operators match CIF semantics.
        if (Op == CifBinaryOperator.And)
            return Left.Evaluate(valuation) == 0 ? 0 : (Right.Evaluate(valuation) != 0 ? 1 : 0);
        if (Op == CifBinaryOperator.Or)
            return Left.Evaluate(valuation) != 0 ? 1 : (Right.Evaluate(valuation) != 0 ? 1 : 0);
        if (Op == CifBinaryOperator.Implies)
            return Left.Evaluate(valuation) == 0 ? 1 : (Right.Evaluate(valuation) != 0 ? 1 : 0);

        int l = Left.Evaluate(valuation);
        int r = Right.Evaluate(valuation);

        switch (Op)
        {
            case CifBinaryOperator.Equivalent:
                return (l != 0) == (r != 0) ? 1 : 0;
            case CifBinaryOperator.Equal:
                return l == r ? 1 : 0;
            case CifBinaryOperator.NotEqual:
                return l != r ? 1 : 0;
            case CifBinaryOperator.Less:
                return l < r ? 1 : 0;
            case CifBinaryOperator.LessEqual:
                return l <= r ? 1 : 0;
            case CifBinaryOperator.Greater:
                return l > r ? 1 : 0;
            case CifBinaryOperator.GreaterEqual:
                return l >= r ? 1 : 0;
            case CifBinaryOperator.Add:
                try { return checked(l + r); }
                catch (OverflowException ex) { throw new CifEvaluationException("Integer overflow in addition.", ex); }
            case CifBinaryOperator.Subtract:
                try { return checked(l - r); }
                catch (OverflowException ex) { throw new CifEvaluationException("Integer overflow in subtraction.", ex); }
            case CifBinaryOperator.Multiply:
                try { return checked(l * r); }
                catch (OverflowException ex) { throw new CifEvaluationException("Integer overflow in multiplication.", ex); }
            case CifBinaryOperator.Div:
                if (r == 0)
                    throw new CifEvaluationException("Division by zero.");
                if (l == int.MinValue && r == -1)
                    throw new CifEvaluationException("Integer overflow in division.");
                return l / r;
            case CifBinaryOperator.Mod:
                if (r == 0)
                    throw new CifEvaluationException("Division by zero in modulo.");
                if (l == int.MinValue && r == -1)
                    return 0;
                return l % r;
            case CifBinaryOperator.Min:
                return Math.Min(l, r);
            case CifBinaryOperator.Max:
                return Math.Max(l, r);
            default:
                throw new CifEvaluationException($"Unknown binary operator '{Op}'.");
        }
    }

    /// <summary>
    /// Formats this binary expression in CIF syntax (using <c>min(l, r)</c> / <c>max(l, r)</c> or infix operator notation
    /// with precedence-minimal parentheses).
    /// </summary>
    /// <returns>The CIF-syntax representation of this binary expression.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Op"/> is not a recognized <see cref="CifBinaryOperator"/>.</exception>
    public override string ToString()
    {
        if (Op == CifBinaryOperator.Min)
            return $"min({Left}, {Right})";
        if (Op == CifBinaryOperator.Max)
            return $"max({Left}, {Right})";

        string opStr = Op switch
        {
            CifBinaryOperator.And => "and",
            CifBinaryOperator.Or => "or",
            CifBinaryOperator.Implies => "=>",
            CifBinaryOperator.Equivalent => "<=>",
            CifBinaryOperator.Equal => "=",
            CifBinaryOperator.NotEqual => "!=",
            CifBinaryOperator.Less => "<",
            CifBinaryOperator.LessEqual => "<=",
            CifBinaryOperator.Greater => ">",
            CifBinaryOperator.GreaterEqual => ">=",
            CifBinaryOperator.Add => "+",
            CifBinaryOperator.Subtract => "-",
            CifBinaryOperator.Multiply => "*",
            CifBinaryOperator.Div => "div",
            CifBinaryOperator.Mod => "mod",
            _ => throw new InvalidOperationException($"Unknown binary operator '{Op}'.")
        };

        int prec = Precedence;
        bool isAssoc = Op == CifBinaryOperator.And ||
                       Op == CifBinaryOperator.Or ||
                       Op == CifBinaryOperator.Add ||
                       Op == CifBinaryOperator.Multiply;

        string leftStr = FormatChild(Left, prec, isRightOperand: false);
        string rightStr = isAssoc && Right is CifBinaryExpression rb && rb.Op == Op
            ? Right.ToString()
            : FormatChild(Right, prec, isRightOperand: true);

        return $"{leftStr} {opStr} {rightStr}";
    }
}

/// <summary>
/// Immutable conditional (<c>if ... elif ... else ... end</c>) expression selecting a value from an ordered sequence
/// of guarded branches with a mandatory fallback.
/// </summary>
public sealed class CifIfExpression : CifExpression
{
    /// <summary>
    /// Gets the non-empty, read-only list of branch condition expressions evaluated in order.
    /// </summary>
    public IReadOnlyList<CifExpression> Conditions { get; }

    /// <summary>
    /// Gets the read-only list of branch result expressions corresponding positionally to <see cref="Conditions"/>.
    /// </summary>
    public IReadOnlyList<CifExpression> Values { get; }

    /// <summary>
    /// Gets the fallback <c>else</c> result expression evaluated when all <see cref="Conditions"/> evaluate to <c>0</c>.
    /// </summary>
    public CifExpression ElseValue { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifIfExpression"/> class, copying <paramref name="conditions"/>
    /// and <paramref name="values"/> into immutable collections.
    /// </summary>
    /// <param name="conditions">The non-empty ordered list of boolean condition expressions. Neither the list nor any element may be <c>null</c>.</param>
    /// <param name="values">The ordered list of branch result expressions matching <paramref name="conditions"/> in length. Neither the list nor any element may be <c>null</c>.</param>
    /// <param name="elseValue">The fallback <c>else</c> result expression. Must not be <c>null</c>.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="conditions"/>, <paramref name="values"/>, or <paramref name="elseValue"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="conditions"/> is empty, <paramref name="conditions"/> and <paramref name="values"/> have different counts,
    /// or any element in <paramref name="conditions"/> or <paramref name="values"/> is <c>null</c>.
    /// </exception>
    public CifIfExpression(
        IReadOnlyList<CifExpression> conditions,
        IReadOnlyList<CifExpression> values,
        CifExpression elseValue)
    {
        if (conditions == null)
            throw new ArgumentNullException(nameof(conditions));
        if (values == null)
            throw new ArgumentNullException(nameof(values));
        if (elseValue == null)
            throw new ArgumentNullException(nameof(elseValue));
        if (conditions.Count == 0)
            throw new ArgumentException("An if expression must have at least one condition.", nameof(conditions));
        if (conditions.Count != values.Count)
            throw new ArgumentException("Conditions and values must have the same count.", nameof(values));

        var condCopy = new CifExpression[conditions.Count];
        var valCopy = new CifExpression[values.Count];
        for (int i = 0; i < conditions.Count; i++)
        {
            condCopy[i] = conditions[i] ?? throw new ArgumentException("Condition cannot be null.", nameof(conditions));
            valCopy[i] = values[i] ?? throw new ArgumentException("Value cannot be null.", nameof(values));
        }

        Conditions = new ReadOnlyCollection<CifExpression>(condCopy);
        Values = new ReadOnlyCollection<CifExpression>(valCopy);
        ElseValue = elseValue;
    }

    /// <summary>
    /// Gets a value indicating whether this conditional expression is boolean, equal to <see cref="ElseValue"/>.<see cref="CifExpression.IsBoolean"/>.
    /// </summary>
    public override bool IsBoolean => ElseValue.IsBoolean;

    internal override int Precedence => 100;

    /// <summary>
    /// Evaluates <see cref="Conditions"/> in order and returns the value of the first matching branch in
    /// <see cref="Values"/>, or <see cref="ElseValue"/> if all conditions evaluate to <c>0</c>.
    /// </summary>
    /// <param name="valuation">Variable values indexed by <see cref="CifVariable.Index"/>. Must not be <c>null</c>.</param>
    /// <returns>The evaluated result of the selected branch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A variable referenced in an evaluated condition or the selected result branch has an index outside <paramref name="valuation"/>.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Evaluating a tested condition or the selected result branch fails at runtime.
    /// </exception>
    /// <remarks>
    /// Short-circuits once a condition evaluates to a non-zero value; subsequent conditions and unselected value
    /// branches are not evaluated.
    /// </remarks>
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));

        for (int i = 0; i < Conditions.Count; i++)
        {
            if (Conditions[i].Evaluate(valuation) != 0)
                return Values[i].Evaluate(valuation);
        }

        return ElseValue.Evaluate(valuation);
    }

    /// <summary>
    /// Formats this conditional expression in CIF <c>if ... elif ... else ... end</c> syntax.
    /// </summary>
    /// <returns>The CIF-syntax string representation of this conditional expression.</returns>
    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append("if ");
        sb.Append(Conditions[0]);
        sb.Append(": ");
        sb.Append(Values[0]);
        for (int i = 1; i < Conditions.Count; i++)
        {
            sb.Append(" elif ");
            sb.Append(Conditions[i]);
            sb.Append(": ");
            sb.Append(Values[i]);
        }
        sb.Append(" else ");
        sb.Append(ElseValue);
        sb.Append(" end");
        return sb.ToString();
    }
}
