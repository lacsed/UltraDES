using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace UltraDES.Cif;

/// <summary>
/// Unary operators supported in elaborated CIF expressions.
/// </summary>
public enum CifUnaryOperator
{
    /// <summary>Logical negation (<c>not</c>).</summary>
    Not,

    /// <summary>Arithmetic unary negation (<c>-</c>).</summary>
    Negate
}

/// <summary>
/// Binary operators supported in elaborated CIF expressions.
/// </summary>
public enum CifBinaryOperator
{
    /// <summary>Logical conjunction (<c>and</c>).</summary>
    And,

    /// <summary>Logical disjunction (<c>or</c>).</summary>
    Or,

    /// <summary>Logical implication (<c>=&gt;</c>).</summary>
    Implies,

    /// <summary>Logical equivalence (<c>&lt;=&gt;</c>).</summary>
    Equivalent,

    /// <summary>Equality comparison (<c>=</c>).</summary>
    Equal,

    /// <summary>Inequality comparison (<c>!=</c>).</summary>
    NotEqual,

    /// <summary>Less-than comparison (<c>&lt;</c>).</summary>
    Less,

    /// <summary>Less-than-or-equal comparison (<c>&lt;=</c>).</summary>
    LessEqual,

    /// <summary>Greater-than comparison (<c>&gt;</c>).</summary>
    Greater,

    /// <summary>Greater-than-or-equal comparison (<c>&gt;=</c>).</summary>
    GreaterEqual,

    /// <summary>Integer addition (<c>+</c>).</summary>
    Add,

    /// <summary>Integer subtraction (<c>-</c>).</summary>
    Subtract,

    /// <summary>Integer multiplication (<c>*</c>).</summary>
    Multiply,

    /// <summary>Integer division truncated toward zero (<c>div</c>).</summary>
    Div,

    /// <summary>Integer remainder with the sign of the dividend (<c>mod</c>).</summary>
    Mod,

    /// <summary>Minimum of two integers (<c>min</c>).</summary>
    Min,

    /// <summary>Maximum of two integers (<c>max</c>).</summary>
    Max
}

/// <summary>
/// Base class for immutable elaborated CIF expressions over model variables.
/// </summary>
public abstract class CifExpression
{
    /// <summary>
    /// Gets a value indicating whether this expression evaluates to a boolean value (<c>0</c> or <c>1</c>).
    /// </summary>
    public abstract bool IsBoolean { get; }

    /// <summary>
    /// Evaluates this expression under the given variable valuation.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/>.
    /// Boolean variables and results are represented as <c>0</c> (<c>false</c>) and <c>1</c> (<c>true</c>).
    /// </param>
    /// <returns>The integer result (or <c>0</c>/<c>1</c> for boolean expressions).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A referenced variable index is outside <paramref name="valuation"/>.</exception>
    /// <exception cref="CifEvaluationException">Division by zero or integer overflow occurs.</exception>
    public abstract int Evaluate(IReadOnlyList<int> valuation);

    /// <summary>
    /// Formats this expression in CIF syntax.
    /// </summary>
    /// <returns>A string representation of this expression in CIF syntax.</returns>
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
    /// Shared instance representing <c>true</c>.
    /// </summary>
    public static readonly CifBoolConstant True = new CifBoolConstant(true);

    /// <summary>
    /// Shared instance representing <c>false</c>.
    /// </summary>
    public static readonly CifBoolConstant False = new CifBoolConstant(false);

    /// <summary>
    /// Gets the boolean constant value.
    /// </summary>
    public bool Value { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifBoolConstant"/> class.
    /// </summary>
    /// <param name="value">The boolean value.</param>
    public CifBoolConstant(bool value)
    {
        Value = value;
    }

    /// <inheritdoc />
    public override bool IsBoolean => true;

    internal override int Precedence => 100;

    /// <inheritdoc />
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));
        return Value ? 1 : 0;
    }

    /// <inheritdoc />
    public override string ToString() => Value ? "true" : "false";
}

/// <summary>
/// Immutable integer constant expression.
/// </summary>
public sealed class CifIntConstant : CifExpression
{
    /// <summary>
    /// Gets the integer constant value.
    /// </summary>
    public int Value { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifIntConstant"/> class.
    /// </summary>
    /// <param name="value">The integer value.</param>
    public CifIntConstant(int value)
    {
        Value = value;
    }

    /// <inheritdoc />
    public override bool IsBoolean => false;

    internal override int Precedence => Value < 0 ? 80 : 100;

    /// <inheritdoc />
    public override int Evaluate(IReadOnlyList<int> valuation)
    {
        if (valuation == null)
            throw new ArgumentNullException(nameof(valuation));
        return Value;
    }

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Immutable reference to a model variable (location variable or discrete variable).
/// </summary>
public sealed class CifVariableReference : CifExpression
{
    /// <summary>
    /// Gets the referenced variable.
    /// </summary>
    public CifVariable Variable { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifVariableReference"/> class.
    /// </summary>
    /// <param name="variable">The referenced variable.</param>
    /// <exception cref="ArgumentNullException"><paramref name="variable"/> is <c>null</c>.</exception>
    public CifVariableReference(CifVariable variable)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
    }

    /// <inheritdoc />
    public override bool IsBoolean => Variable.IsBoolean;

    internal override int Precedence => 100;

    /// <inheritdoc />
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

    /// <inheritdoc />
    public override string ToString() => Variable.Name;
}

/// <summary>
/// Immutable unary expression (<c>not</c> or unary <c>-</c>).
/// </summary>
public sealed class CifUnaryExpression : CifExpression
{
    /// <summary>
    /// Gets the unary operator.
    /// </summary>
    public CifUnaryOperator Op { get; }

    /// <summary>
    /// Gets the operand expression.
    /// </summary>
    public CifExpression Operand { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifUnaryExpression"/> class.
    /// </summary>
    /// <param name="op">The unary operator.</param>
    /// <param name="operand">The operand expression.</param>
    /// <exception cref="ArgumentNullException"><paramref name="operand"/> is <c>null</c>.</exception>
    public CifUnaryExpression(CifUnaryOperator op, CifExpression operand)
    {
        Op = op;
        Operand = operand ?? throw new ArgumentNullException(nameof(operand));
    }

    /// <inheritdoc />
    public override bool IsBoolean => Op == CifUnaryOperator.Not;

    internal override int Precedence => 80;

    /// <inheritdoc />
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

    /// <inheritdoc />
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
/// Immutable binary expression over two operand expressions.
/// </summary>
public sealed class CifBinaryExpression : CifExpression
{
    /// <summary>
    /// Gets the binary operator.
    /// </summary>
    public CifBinaryOperator Op { get; }

    /// <summary>
    /// Gets the left operand expression.
    /// </summary>
    public CifExpression Left { get; }

    /// <summary>
    /// Gets the right operand expression.
    /// </summary>
    public CifExpression Right { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifBinaryExpression"/> class.
    /// </summary>
    /// <param name="op">The binary operator.</param>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <exception cref="ArgumentNullException"><paramref name="left"/> or <paramref name="right"/> is <c>null</c>.</exception>
    public CifBinaryExpression(CifBinaryOperator op, CifExpression left, CifExpression right)
    {
        Op = op;
        Left = left ?? throw new ArgumentNullException(nameof(left));
        Right = right ?? throw new ArgumentNullException(nameof(right));
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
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

    /// <inheritdoc />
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
/// Immutable conditional (<c>if ... elif ... else ... end</c>) expression.
/// </summary>
public sealed class CifIfExpression : CifExpression
{
    /// <summary>
    /// Gets the ordered list of branch conditions.
    /// </summary>
    public IReadOnlyList<CifExpression> Conditions { get; }

    /// <summary>
    /// Gets the ordered list of branch result expressions corresponding to <see cref="Conditions"/>.
    /// </summary>
    public IReadOnlyList<CifExpression> Values { get; }

    /// <summary>
    /// Gets the fallback <c>else</c> result expression.
    /// </summary>
    public CifExpression ElseValue { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifIfExpression"/> class.
    /// </summary>
    /// <param name="conditions">The non-empty list of boolean condition expressions.</param>
    /// <param name="values">The list of result expressions matching <paramref name="conditions"/> in length.</param>
    /// <param name="elseValue">The <c>else</c> result expression.</param>
    /// <exception cref="ArgumentNullException">Any argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="conditions"/> is empty or has a different count from <paramref name="values"/>.</exception>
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

    /// <inheritdoc />
    public override bool IsBoolean => ElseValue.IsBoolean;

    internal override int Precedence => 100;

    /// <inheritdoc />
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

    /// <inheritdoc />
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
