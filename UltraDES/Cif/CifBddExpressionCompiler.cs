using System;
using System.Collections.Generic;
using UltraDES.Symbolic;

namespace UltraDES.Cif;

/// <summary>
/// Two's-complement signed bit-vector of BDD handles representing an integer-valued CIF expression.
/// Index 0 is the LSB; index <c>Width - 1</c> is the MSB (sign bit). All handles are reference-counted.
/// </summary>
internal readonly struct BddIntVector
{
    public int[] Bits { get; }
    public long MinValue { get; }
    public long MaxValue { get; }

    public int Width => Bits.Length;
    public int SignBit => Bits[Bits.Length - 1];

    public BddIntVector(int[] bits, long minValue, long maxValue)
    {
        Bits = bits;
        MinValue = minValue;
        MaxValue = maxValue;
    }

    public int BitAt(int index) => index < Bits.Length ? Bits[index] : Bits[Bits.Length - 1];

    public void Dispose(BddManager bdd)
    {
        for (var i = 0; i < Bits.Length; i++)
            bdd.DelRef(Bits[i]);
    }
}

/// <summary>
/// Compiles <see cref="CifExpression"/> trees to BDD predicates and signed two's-complement
/// <see cref="BddIntVector"/> representations over current-state BDD variables.
/// </summary>
internal sealed class CifBddExpressionCompiler
{
    private readonly BddManager _bdd;
    private readonly int[] _bitCount;
    private readonly int[] _firstVar;

    public CifBddExpressionCompiler(BddManager bdd, int[] bitCount, int[] firstVar)
    {
        _bdd = bdd;
        _bitCount = bitCount;
        _firstVar = firstVar;
    }

    /// <summary>
    /// Collects the <see cref="CifVariable.Index"/> of every variable referenced in <paramref name="expr"/>.
    /// </summary>
    public static void CollectVariables(CifExpression expr, HashSet<int> result)
    {
        switch (expr)
        {
            case CifBoolConstant:
            case CifIntConstant:
                return;
            case CifVariableReference vr:
                result.Add(vr.Variable.Index);
                return;
            case CifUnaryExpression u:
                CollectVariables(u.Operand, result);
                return;
            case CifBinaryExpression b:
                CollectVariables(b.Left, result);
                CollectVariables(b.Right, result);
                return;
            case CifIfExpression ife:
                for (var i = 0; i < ife.Conditions.Count; i++)
                {
                    CollectVariables(ife.Conditions[i], result);
                    CollectVariables(ife.Values[i], result);
                }
                CollectVariables(ife.ElseValue, result);
                return;
            default:
                throw new NotSupportedException($"Unsupported CIF expression node '{expr?.GetType().Name}'.");
        }
    }

    /// <summary>
    /// Encodes the equality <c>var == value</c> on current (<paramref name="isNext"/> = <c>false</c>)
    /// or next (<paramref name="isNext"/> = <c>true</c>) BDD bits. Returns a referenced BDD handle.
    /// </summary>
    public int EncodeVarValue(CifVariable variable, int value, bool isNext)
    {
        if (value < variable.Lower || value > variable.Upper)
            return BddManager.False;

        var bits = _bitCount[variable.Index];
        if (bits == 0)
            return BddManager.True;

        var code = value - variable.Lower;
        var offset = isNext ? 1 : 0;
        var baseVar = _firstVar[variable.Index];
        var acc = BddManager.True;
        _bdd.AddRef(acc);

        for (var k = bits - 1; k >= 0; k--)
        {
            var varIdx = baseVar + 2 * k + offset;
            var bitVal = ((code >> (bits - 1 - k)) & 1) != 0;
            var lit = bitVal ? _bdd.Var(varIdx) : _bdd.NotVar(varIdx);
            ReplaceRef(ref acc, _bdd.And(lit, acc));
        }

        return acc;
    }

    /// <summary>
    /// Encodes the identity relation <c>next(var) == var</c> for a variable. Returns a referenced BDD handle.
    /// </summary>
    public int EncodeVarIdentity(CifVariable variable)
    {
        var bits = _bitCount[variable.Index];
        if (bits == 0)
            return BddManager.True;

        var baseVar = _firstVar[variable.Index];
        var acc = BddManager.True;
        _bdd.AddRef(acc);

        for (var k = bits - 1; k >= 0; k--)
        {
            var curVar = baseVar + 2 * k;
            var eq = _bdd.AddRef(_bdd.Equiv(_bdd.Var(curVar), _bdd.Var(curVar + 1)));
            ReplaceRef(ref acc, _bdd.And(eq, acc));
            _bdd.DelRef(eq);
        }

        return acc;
    }

    /// <summary>
    /// Compiles a variable update <c>next(variable) := valueExpr</c> (evaluated on current-state bits).
    /// Returns referenced handles for the transition relation (already restricted to in-range states)
    /// and the out-of-range violation predicate on current-state bits.
    /// </summary>
    public (int Relation, int RangeViolation) CompileUpdate(CifVariable variable, CifExpression valueExpr)
    {
        var bits = _bitCount[variable.Index];
        if (variable.IsBoolean)
        {
            var rhs = CompileBool(valueExpr);
            if (bits == 0)
            {
                // Degenerate 1-value boolean domain (should not occur in CIF, handle defensively).
                var expected = variable.Lower != 0 ? BddManager.True : BddManager.False;
                var ok = _bdd.AddRef(_bdd.Equiv(rhs, expected));
                var viol = _bdd.AddRef(_bdd.Not(ok));
                _bdd.DelRef(rhs);
                return (ok, viol);
            }

            var nextLit = _bdd.Var(_firstVar[variable.Index] + 1);
            var rel = _bdd.AddRef(_bdd.Equiv(nextLit, rhs));
            _bdd.DelRef(rhs);
            return (rel, BddManager.False);
        }

        if (TryEvaluateConstant(valueExpr, out var constVal))
        {
            if (constVal < variable.Lower || constVal > variable.Upper)
                return (BddManager.False, BddManager.True);

            return (EncodeVarValue(variable, constVal, isNext: true), BddManager.False);
        }

        var vec = CompileInt(valueExpr);
        try
        {
            var inRange = BddManager.True;
            _bdd.AddRef(inRange);

            if (vec.MinValue < variable.Lower)
            {
                var loVec = MakeConstantVector(variable.Lower);
                var ge = CompareGreaterOrEqual(vec, loVec);
                loVec.Dispose(_bdd);
                ReplaceRef(ref inRange, _bdd.And(inRange, ge));
                _bdd.DelRef(ge);
            }

            if (vec.MaxValue > variable.Upper && inRange != BddManager.False)
            {
                var hiVec = MakeConstantVector(variable.Upper);
                var le = CompareLessOrEqual(vec, hiVec);
                hiVec.Dispose(_bdd);
                ReplaceRef(ref inRange, _bdd.And(inRange, le));
                _bdd.DelRef(le);
            }

            var rangeViolation = _bdd.AddRef(_bdd.Not(inRange));
            if (inRange == BddManager.False)
            {
                _bdd.DelRef(inRange);
                return (BddManager.False, rangeViolation);
            }

            if (bits == 0)
            {
                // Single-value domain: inRange already checks vec == Lower.
                return (inRange, rangeViolation);
            }

            BddIntVector shifted;
            bool disposeShifted;
            if (variable.Lower == 0)
            {
                shifted = vec;
                disposeShifted = false;
            }
            else
            {
                var loVec = MakeConstantVector(variable.Lower);
                shifted = SubtractVectors(vec, loVec);
                loVec.Dispose(_bdd);
                disposeShifted = true;
            }

            try
            {
                var baseVar = _firstVar[variable.Index];
                var assign = BddManager.True;
                _bdd.AddRef(assign);

                for (var k = bits - 1; k >= 0; k--)
                {
                    var shift = bits - 1 - k;
                    var nextVar = baseVar + 2 * k + 1;
                    var rhsBit = shifted.BitAt(shift);
                    var eq = _bdd.AddRef(_bdd.Equiv(_bdd.Var(nextVar), rhsBit));
                    ReplaceRef(ref assign, _bdd.And(eq, assign));
                    _bdd.DelRef(eq);
                }

                ReplaceRef(ref assign, _bdd.And(inRange, assign));
                _bdd.DelRef(inRange);
                return (assign, rangeViolation);
            }
            finally
            {
                if (disposeShifted)
                    shifted.Dispose(_bdd);
            }
        }
        finally
        {
            vec.Dispose(_bdd);
        }
    }

    /// <summary>
    /// Compiles a boolean <see cref="CifExpression"/> into a referenced BDD handle over current-state bits.
    /// </summary>
    public int CompileBool(CifExpression expr)
    {
        switch (expr)
        {
            case CifBoolConstant bc:
                return bc.Value ? BddManager.True : BddManager.False;

            case CifVariableReference vr:
                if (!vr.Variable.IsBoolean)
                    throw new InvalidOperationException($"Variable '{vr.Variable.Name}' is not boolean.");
                if (_bitCount[vr.Variable.Index] == 0)
                    return vr.Variable.Lower != 0 ? BddManager.True : BddManager.False;
                return _bdd.AddRef(_bdd.Var(_firstVar[vr.Variable.Index]));

            case CifUnaryExpression u:
                if (u.Op != CifUnaryOperator.Not)
                    throw new InvalidOperationException($"Unexpected unary operator '{u.Op}' in boolean expression.");
                var op = CompileBool(u.Operand);
                var neg = _bdd.AddRef(_bdd.Not(op));
                _bdd.DelRef(op);
                return neg;

            case CifBinaryExpression b:
                return CompileBinaryBool(b);

            case CifIfExpression ife:
            {
                var acc = CompileBool(ife.ElseValue);
                for (var i = ife.Conditions.Count - 1; i >= 0; i--)
                {
                    var cond = CompileBool(ife.Conditions[i]);
                    var val = CompileBool(ife.Values[i]);
                    var next = _bdd.AddRef(_bdd.Ite(cond, val, acc));
                    _bdd.DelRef(cond);
                    _bdd.DelRef(val);
                    _bdd.DelRef(acc);
                    acc = next;
                }
                return acc;
            }

            default:
                throw new InvalidOperationException($"Unexpected expression '{expr?.GetType().Name}' in boolean context.");
        }
    }

    private int CompileBinaryBool(CifBinaryExpression b)
    {
        switch (b.Op)
        {
            case CifBinaryOperator.And:
            {
                var l = CompileBool(b.Left);
                if (l == BddManager.False) return BddManager.False;
                var r = CompileBool(b.Right);
                var res = _bdd.AddRef(_bdd.And(l, r));
                _bdd.DelRef(l);
                _bdd.DelRef(r);
                return res;
            }
            case CifBinaryOperator.Or:
            {
                var l = CompileBool(b.Left);
                if (l == BddManager.True) return BddManager.True;
                var r = CompileBool(b.Right);
                var res = _bdd.AddRef(_bdd.Or(l, r));
                _bdd.DelRef(l);
                _bdd.DelRef(r);
                return res;
            }
            case CifBinaryOperator.Implies:
            {
                var l = CompileBool(b.Left);
                if (l == BddManager.False) return BddManager.True;
                var r = CompileBool(b.Right);
                var res = _bdd.AddRef(_bdd.Implies(l, r));
                _bdd.DelRef(l);
                _bdd.DelRef(r);
                return res;
            }
            case CifBinaryOperator.Equivalent:
            {
                var l = CompileBool(b.Left);
                var r = CompileBool(b.Right);
                var res = _bdd.AddRef(_bdd.Equiv(l, r));
                _bdd.DelRef(l);
                _bdd.DelRef(r);
                return res;
            }
            case CifBinaryOperator.Equal:
            case CifBinaryOperator.NotEqual:
            {
                if (b.Left.IsBoolean && b.Right.IsBoolean)
                {
                    var l = CompileBool(b.Left);
                    var r = CompileBool(b.Right);
                    var res = _bdd.AddRef(b.Op == CifBinaryOperator.Equal ? _bdd.Equiv(l, r) : _bdd.Xor(l, r));
                    _bdd.DelRef(l);
                    _bdd.DelRef(r);
                    return res;
                }

                // Fast path for var == const or var != const (covers all location tests A.L).
                if (TryExtractVarConst(b.Left, b.Right, out var vr, out var constVal))
                {
                    var eq = EncodeVarValue(vr, constVal, isNext: false);
                    if (b.Op == CifBinaryOperator.Equal) return eq;
                    var neq = _bdd.AddRef(_bdd.Not(eq));
                    _bdd.DelRef(eq);
                    return neq;
                }

                var lv = CompileInt(b.Left);
                var rv = CompileInt(b.Right);
                try
                {
                    var eq = CompareEqual(lv, rv);
                    if (b.Op == CifBinaryOperator.Equal) return eq;
                    var neq = _bdd.AddRef(_bdd.Not(eq));
                    _bdd.DelRef(eq);
                    return neq;
                }
                finally
                {
                    lv.Dispose(_bdd);
                    rv.Dispose(_bdd);
                }
            }
            case CifBinaryOperator.Less:
            case CifBinaryOperator.LessEqual:
            case CifBinaryOperator.Greater:
            case CifBinaryOperator.GreaterEqual:
            {
                var lv = CompileInt(b.Left);
                var rv = CompileInt(b.Right);
                try
                {
                    return b.Op switch
                    {
                        CifBinaryOperator.Less => CompareLess(lv, rv),
                        CifBinaryOperator.LessEqual => CompareLessOrEqual(lv, rv),
                        CifBinaryOperator.Greater => CompareLess(rv, lv),
                        CifBinaryOperator.GreaterEqual => CompareGreaterOrEqual(lv, rv),
                        _ => throw new InvalidOperationException()
                    };
                }
                finally
                {
                    lv.Dispose(_bdd);
                    rv.Dispose(_bdd);
                }
            }
            default:
                throw new InvalidOperationException($"Unexpected binary operator '{b.Op}' in boolean expression.");
        }
    }

    private bool TryExtractVarConst(CifExpression left, CifExpression right, out CifVariable variable, out int constValue)
    {
        if (left is CifVariableReference lvr && TryEvaluateConstant(right, out constValue))
        {
            variable = lvr.Variable;
            return true;
        }
        if (right is CifVariableReference rvr && TryEvaluateConstant(left, out constValue))
        {
            variable = rvr.Variable;
            return true;
        }
        variable = null;
        constValue = 0;
        return false;
    }

    /// <summary>
    /// Attempts to evaluate an integer expression as a compile-time constant (containing no variables).
    /// Throws <see cref="CifUnsupportedException"/> if division/modulo by zero is encountered in a constant expression.
    /// </summary>
    public static bool TryEvaluateConstant(CifExpression expr, out int value)
    {
        switch (expr)
        {
            case CifIntConstant ic:
                value = ic.Value;
                return true;

            case CifBoolConstant bc:
                value = bc.Value ? 1 : 0;
                return true;

            case CifVariableReference:
                value = 0;
                return false;

            case CifUnaryExpression u:
                if (!TryEvaluateConstant(u.Operand, out var ov))
                {
                    value = 0;
                    return false;
                }
                if (u.Op == CifUnaryOperator.Not)
                {
                    value = ov == 0 ? 1 : 0;
                    return true;
                }
                if (ov == int.MinValue)
                {
                    value = 0;
                    return false;
                }
                value = -ov;
                return true;

            case CifBinaryExpression b:
            {
                var lConst = TryEvaluateConstant(b.Left, out var lv);
                var rConst = TryEvaluateConstant(b.Right, out var rv);
                if (!lConst || !rConst)
                {
                    value = 0;
                    return false;
                }

                switch (b.Op)
                {
                    case CifBinaryOperator.Div:
                        if (rv == 0)
                            throw new CifUnsupportedException("division by zero", "<model>", 1);
                        if (lv == int.MinValue && rv == -1) { value = 0; return false; }
                        value = lv / rv;
                        return true;
                    case CifBinaryOperator.Mod:
                        if (rv == 0)
                            throw new CifUnsupportedException("modulo by zero", "<model>", 1);
                        value = (lv == int.MinValue && rv == -1) ? 0 : lv % rv;
                        return true;
                    case CifBinaryOperator.Add:
                    {
                        long s = (long)lv + rv;
                        if (s < int.MinValue || s > int.MaxValue) { value = 0; return false; }
                        value = (int)s;
                        return true;
                    }
                    case CifBinaryOperator.Subtract:
                    {
                        long s = (long)lv - rv;
                        if (s < int.MinValue || s > int.MaxValue) { value = 0; return false; }
                        value = (int)s;
                        return true;
                    }
                    case CifBinaryOperator.Multiply:
                    {
                        long s = (long)lv * rv;
                        if (s < int.MinValue || s > int.MaxValue) { value = 0; return false; }
                        value = (int)s;
                        return true;
                    }
                    case CifBinaryOperator.Min:
                        value = Math.Min(lv, rv);
                        return true;
                    case CifBinaryOperator.Max:
                        value = Math.Max(lv, rv);
                        return true;
                    case CifBinaryOperator.And:
                        value = (lv != 0 && rv != 0) ? 1 : 0;
                        return true;
                    case CifBinaryOperator.Or:
                        value = (lv != 0 || rv != 0) ? 1 : 0;
                        return true;
                    case CifBinaryOperator.Implies:
                        value = (lv == 0 || rv != 0) ? 1 : 0;
                        return true;
                    case CifBinaryOperator.Equivalent:
                        value = ((lv != 0) == (rv != 0)) ? 1 : 0;
                        return true;
                    case CifBinaryOperator.Equal:
                        value = lv == rv ? 1 : 0;
                        return true;
                    case CifBinaryOperator.NotEqual:
                        value = lv != rv ? 1 : 0;
                        return true;
                    case CifBinaryOperator.Less:
                        value = lv < rv ? 1 : 0;
                        return true;
                    case CifBinaryOperator.LessEqual:
                        value = lv <= rv ? 1 : 0;
                        return true;
                    case CifBinaryOperator.Greater:
                        value = lv > rv ? 1 : 0;
                        return true;
                    case CifBinaryOperator.GreaterEqual:
                        value = lv >= rv ? 1 : 0;
                        return true;
                    default:
                        value = 0;
                        return false;
                }
            }

            case CifIfExpression ife:
            {
                for (var i = 0; i < ife.Conditions.Count; i++)
                {
                    if (!TryEvaluateConstant(ife.Conditions[i], out var cv))
                    {
                        value = 0;
                        return false;
                    }
                    if (cv != 0)
                        return TryEvaluateConstant(ife.Values[i], out value);
                }
                return TryEvaluateConstant(ife.ElseValue, out value);
            }

            default:
                value = 0;
                return false;
        }
    }

    /// <summary>
    /// Compiles an integer-valued <see cref="CifExpression"/> into a signed two's-complement <see cref="BddIntVector"/>.
    /// </summary>
    public BddIntVector CompileInt(CifExpression expr)
    {
        if (TryEvaluateConstant(expr, out var constVal))
            return MakeConstantVector(constVal);

        switch (expr)
        {
            case CifIntConstant ic:
                return MakeConstantVector(ic.Value);

            case CifVariableReference vr:
                return CompileVariableInt(vr.Variable);

            case CifUnaryExpression u:
            {
                if (u.Op != CifUnaryOperator.Negate)
                    throw new InvalidOperationException($"Unexpected unary operator '{u.Op}' in integer expression.");
                var op = CompileInt(u.Operand);
                try
                {
                    return NegateVector(op);
                }
                finally
                {
                    op.Dispose(_bdd);
                }
            }

            case CifBinaryExpression b:
                return CompileBinaryInt(b);

            case CifIfExpression ife:
            {
                var acc = CompileInt(ife.ElseValue);
                for (var i = ife.Conditions.Count - 1; i >= 0; i--)
                {
                    var cond = CompileBool(ife.Conditions[i]);
                    var val = CompileInt(ife.Values[i]);
                    var merged = IteVectors(cond, val, acc);
                    _bdd.DelRef(cond);
                    val.Dispose(_bdd);
                    acc.Dispose(_bdd);
                    acc = merged;
                }
                return acc;
            }

            default:
                throw new InvalidOperationException($"Unexpected expression '{expr?.GetType().Name}' in integer context.");
        }
    }

    private BddIntVector CompileVariableInt(CifVariable v)
    {
        var bits = _bitCount[v.Index];
        if (bits == 0)
            return MakeConstantVector(v.Lower);

        // Unsigned code in [0 .. DomainSize - 1], zero-extended with sign bit False.
        var codeBits = new int[bits + 1];
        var baseVar = _firstVar[v.Index];
        for (var s = 0; s < bits; s++)
        {
            var k = bits - 1 - s;
            codeBits[s] = _bdd.AddRef(_bdd.Var(baseVar + 2 * k));
        }
        codeBits[bits] = BddManager.False;

        var codeVec = new BddIntVector(codeBits, 0, v.DomainSize - 1);
        if (v.Lower == 0)
            return codeVec;

        var loVec = MakeConstantVector(v.Lower);
        try
        {
            return AddVectors(codeVec, loVec);
        }
        finally
        {
            codeVec.Dispose(_bdd);
            loVec.Dispose(_bdd);
        }
    }

    private BddIntVector CompileBinaryInt(CifBinaryExpression b)
    {
        if (b.Op == CifBinaryOperator.Div || b.Op == CifBinaryOperator.Mod)
        {
            if (!TryEvaluateConstant(b.Right, out var divisor))
                throw new CifUnsupportedException(
                    b.Op == CifBinaryOperator.Div ? "division by non-constant" : "modulo by non-constant",
                    "<model>", 1);
            if (divisor == 0)
                throw new CifUnsupportedException(
                    b.Op == CifBinaryOperator.Div ? "division by zero" : "modulo by zero",
                    "<model>", 1);

            var lhs = CompileInt(b.Left);
            try
            {
                return DivModByConstant(lhs, divisor, isMod: b.Op == CifBinaryOperator.Mod);
            }
            finally
            {
                lhs.Dispose(_bdd);
            }
        }

        var l = CompileInt(b.Left);
        var r = CompileInt(b.Right);
        try
        {
            switch (b.Op)
            {
                case CifBinaryOperator.Add:
                    return AddVectors(l, r);
                case CifBinaryOperator.Subtract:
                    return SubtractVectors(l, r);
                case CifBinaryOperator.Multiply:
                    return MultiplyVectors(l, r);
                case CifBinaryOperator.Min:
                {
                    var lt = CompareLess(l, r);
                    var res = IteVectors(lt, l, r, Math.Min(l.MinValue, r.MinValue), Math.Min(l.MaxValue, r.MaxValue));
                    _bdd.DelRef(lt);
                    return res;
                }
                case CifBinaryOperator.Max:
                {
                    var gt = CompareLess(r, l);
                    var res = IteVectors(gt, l, r, Math.Max(l.MinValue, r.MinValue), Math.Max(l.MaxValue, r.MaxValue));
                    _bdd.DelRef(gt);
                    return res;
                }
                default:
                    throw new InvalidOperationException($"Unexpected binary operator '{b.Op}' in integer expression.");
            }
        }
        finally
        {
            l.Dispose(_bdd);
            r.Dispose(_bdd);
        }
    }

    private BddIntVector MakeConstantVector(long value)
    {
        var w = RequiredSignedBits(value, value);
        var bits = new int[w];
        for (var i = 0; i < w; i++)
            bits[i] = (((value >> i) & 1L) != 0) ? BddManager.True : BddManager.False;
        return new BddIntVector(bits, value, value);
    }

    private BddIntVector AddVectors(BddIntVector a, BddIntVector b)
    {
        var min = a.MinValue + b.MinValue;
        var max = a.MaxValue + b.MaxValue;
        var w = RequiredSignedBits(min, max);
        var sum = new int[w];
        var carry = BddManager.False;
        _bdd.AddRef(carry);

        for (var i = 0; i < w; i++)
        {
            var ai = a.BitAt(i);
            var bi = b.BitAt(i);
            var axb = _bdd.AddRef(_bdd.Xor(ai, bi));
            sum[i] = _bdd.AddRef(_bdd.Xor(axb, carry));

            if (i + 1 < w)
            {
                var c1 = _bdd.AddRef(_bdd.And(ai, bi));
                var c2 = _bdd.AddRef(_bdd.And(axb, carry));
                var nextCarry = _bdd.AddRef(_bdd.Or(c1, c2));
                _bdd.DelRef(c1);
                _bdd.DelRef(c2);
                _bdd.DelRef(carry);
                carry = nextCarry;
            }

            _bdd.DelRef(axb);
        }

        _bdd.DelRef(carry);
        return new BddIntVector(sum, min, max);
    }

    private BddIntVector SubtractVectors(BddIntVector a, BddIntVector b)
    {
        var min = a.MinValue - b.MaxValue;
        var max = a.MaxValue - b.MinValue;
        var w = RequiredSignedBits(min, max);
        var diff = new int[w];
        var carry = BddManager.True;
        _bdd.AddRef(carry);

        for (var i = 0; i < w; i++)
        {
            var ai = a.BitAt(i);
            var nbi = _bdd.AddRef(_bdd.Not(b.BitAt(i)));
            var axb = _bdd.AddRef(_bdd.Xor(ai, nbi));
            diff[i] = _bdd.AddRef(_bdd.Xor(axb, carry));

            if (i + 1 < w)
            {
                var c1 = _bdd.AddRef(_bdd.And(ai, nbi));
                var c2 = _bdd.AddRef(_bdd.And(axb, carry));
                var nextCarry = _bdd.AddRef(_bdd.Or(c1, c2));
                _bdd.DelRef(c1);
                _bdd.DelRef(c2);
                _bdd.DelRef(carry);
                carry = nextCarry;
            }

            _bdd.DelRef(axb);
            _bdd.DelRef(nbi);
        }

        _bdd.DelRef(carry);
        return new BddIntVector(diff, min, max);
    }

    private BddIntVector NegateVector(BddIntVector a)
    {
        var min = -a.MaxValue;
        var max = -a.MinValue;
        var w = RequiredSignedBits(min, max);
        return NegateVectorToWidth(a, w, min, max);
    }

    private BddIntVector NegateVectorToWidth(BddIntVector a, int w, long min, long max)
    {
        var res = new int[w];
        var carry = BddManager.True;
        _bdd.AddRef(carry);

        for (var i = 0; i < w; i++)
        {
            var nai = _bdd.AddRef(_bdd.Not(a.BitAt(i)));
            res[i] = _bdd.AddRef(_bdd.Xor(nai, carry));
            if (i + 1 < w)
            {
                var nextCarry = _bdd.AddRef(_bdd.And(nai, carry));
                _bdd.DelRef(carry);
                carry = nextCarry;
            }
            _bdd.DelRef(nai);
        }

        _bdd.DelRef(carry);
        return new BddIntVector(res, min, max);
    }

    private BddIntVector MultiplyVectors(BddIntVector a, BddIntVector b)
    {
        var p1 = a.MinValue * b.MinValue;
        var p2 = a.MinValue * b.MaxValue;
        var p3 = a.MaxValue * b.MinValue;
        var p4 = a.MaxValue * b.MaxValue;
        var min = Math.Min(Math.Min(p1, p2), Math.Min(p3, p4));
        var max = Math.Max(Math.Max(p1, p2), Math.Max(p3, p4));
        var w = RequiredSignedBits(min, max);

        var acc = new int[w];
        for (var i = 0; i < w; i++) acc[i] = BddManager.False;

        for (var shift = 0; shift < w; shift++)
        {
            var bBit = b.BitAt(shift);
            if (bBit == BddManager.False) continue;

            var carry = BddManager.False;
            _bdd.AddRef(carry);
            for (var i = shift; i < w; i++)
            {
                var aBit = a.BitAt(i - shift);
                var prod = _bdd.AddRef(_bdd.And(aBit, bBit));
                var old = acc[i];
                var pxo = _bdd.AddRef(_bdd.Xor(old, prod));
                var sumBit = _bdd.AddRef(_bdd.Xor(pxo, carry));

                if (i + 1 < w)
                {
                    var c1 = _bdd.AddRef(_bdd.And(old, prod));
                    var c2 = _bdd.AddRef(_bdd.And(pxo, carry));
                    var nextCarry = _bdd.AddRef(_bdd.Or(c1, c2));
                    _bdd.DelRef(c1);
                    _bdd.DelRef(c2);
                    _bdd.DelRef(carry);
                    carry = nextCarry;
                }

                _bdd.DelRef(pxo);
                _bdd.DelRef(prod);
                _bdd.DelRef(old);
                acc[i] = sumBit;
            }
            _bdd.DelRef(carry);
        }

        return new BddIntVector(acc, min, max);
    }

    private BddIntVector DivModByConstant(BddIntVector a, int divisor, bool isMod)
    {
        if (divisor == 1)
            return isMod ? MakeConstantVector(0) : CloneVector(a);
        if (divisor == -1)
            return isMod ? MakeConstantVector(0) : NegateVector(a);

        var absD = Math.Abs((long)divisor);
        var maxAbsA = Math.Max(Math.Abs(a.MinValue), Math.Abs(a.MaxValue));
        var uWidth = RequiredUnsignedBits(maxAbsA);

        var signA = _bdd.AddRef(a.SignBit);
        var negA = NegateVectorToWidth(a, uWidth + 1, -a.MaxValue, -a.MinValue);

        // Unsigned |a| in uWidth bits.
        var absA = new int[uWidth];
        for (var i = 0; i < uWidth; i++)
            absA[i] = _bdd.AddRef(_bdd.Ite(signA, negA.Bits[i], a.BitAt(i)));
        negA.Dispose(_bdd);

        // Unsigned restoring division of absA by absD.
        // Before subtraction, shifted remainder is at most 2 * (absD - 1) + 1 = 2 * absD - 1.
        var remWidth = RequiredUnsignedBits(2 * absD - 1);
        var rem = new int[remWidth];
        for (var i = 0; i < remWidth; i++) rem[i] = BddManager.False;

        var quot = new int[uWidth];
        for (var i = uWidth - 1; i >= 0; i--)
        {
            // Shift rem left by 1, bring in absA[i] at bit 0.
            _bdd.DelRef(rem[remWidth - 1]);
            for (var j = remWidth - 1; j >= 1; j--)
                rem[j] = rem[j - 1];
            rem[0] = _bdd.AddRef(absA[i]);

            var ge = UnsignedGreaterOrEqualConst(rem, absD);
            quot[i] = ge;

            if (ge != BddManager.False)
            {
                var remSub = UnsignedSubtractConst(rem, absD);
                for (var j = 0; j < remWidth; j++)
                {
                    var updated = _bdd.AddRef(_bdd.Ite(ge, remSub[j], rem[j]));
                    _bdd.DelRef(rem[j]);
                    _bdd.DelRef(remSub[j]);
                    rem[j] = updated;
                }
            }
        }

        for (var i = 0; i < uWidth; i++) _bdd.DelRef(absA[i]);

        if (isMod)
        {
            for (var i = 0; i < uWidth; i++) _bdd.DelRef(quot[i]);

            // Zero-extend rem to signed vector.
            var remSignedBits = new int[remWidth + 1];
            for (var i = 0; i < remWidth; i++) remSignedBits[i] = rem[i];
            remSignedBits[remWidth] = BddManager.False;
            var remSigned = new BddIntVector(remSignedBits, 0, absD - 1);

            var minR = a.MinValue < 0 ? -(absD - 1) : 0;
            var maxR = a.MaxValue > 0 ? absD - 1 : 0;
            var negRem = NegateVector(remSigned);
            var result = IteVectors(signA, negRem, remSigned, minR, maxR);

            remSigned.Dispose(_bdd);
            negRem.Dispose(_bdd);
            _bdd.DelRef(signA);
            return result;
        }
        else
        {
            for (var i = 0; i < remWidth; i++) _bdd.DelRef(rem[i]);

            // Zero-extend quot to signed vector.
            var qSignedBits = new int[uWidth + 1];
            for (var i = 0; i < uWidth; i++) qSignedBits[i] = quot[i];
            qSignedBits[uWidth] = BddManager.False;
            var qSigned = new BddIntVector(qSignedBits, 0, maxAbsA / absD);

            var q1 = a.MinValue / divisor;
            var q2 = a.MaxValue / divisor;
            var minQ = Math.Min(q1, q2);
            var maxQ = Math.Max(q1, q2);

            var quotSign = divisor < 0 ? _bdd.AddRef(_bdd.Not(signA)) : _bdd.AddRef(signA);
            var negQ = NegateVector(qSigned);
            var result = IteVectors(quotSign, negQ, qSigned, minQ, maxQ);

            qSigned.Dispose(_bdd);
            negQ.Dispose(_bdd);
            _bdd.DelRef(quotSign);
            _bdd.DelRef(signA);
            return result;
        }
    }

    private int UnsignedGreaterOrEqualConst(int[] bits, long c)
    {
        // Build from LSB up: ge starts True (equal at empty suffix).
        var ge = BddManager.True;
        _bdd.AddRef(ge);
        for (var i = 0; i < bits.Length; i++)
        {
            var cBit = ((c >> i) & 1L) != 0;
            var bi = bits[i];
            // If cBit == 1: need bi == 1 AND ge.
            // If cBit == 0: bi == 1 OR ge.
            var next = cBit ? _bdd.And(bi, ge) : _bdd.Or(bi, ge);
            ReplaceRef(ref ge, next);
        }
        return ge;
    }

    private int[] UnsignedSubtractConst(int[] bits, long c)
    {
        var w = bits.Length;
        var res = new int[w];
        var carry = BddManager.True;
        _bdd.AddRef(carry);
        for (var i = 0; i < w; i++)
        {
            var nci = (((c >> i) & 1L) != 0) ? BddManager.False : BddManager.True;
            var ai = bits[i];
            var axb = _bdd.AddRef(_bdd.Xor(ai, nci));
            res[i] = _bdd.AddRef(_bdd.Xor(axb, carry));
            if (i + 1 < w)
            {
                var c1 = _bdd.AddRef(_bdd.And(ai, nci));
                var c2 = _bdd.AddRef(_bdd.And(axb, carry));
                var nextCarry = _bdd.AddRef(_bdd.Or(c1, c2));
                _bdd.DelRef(c1);
                _bdd.DelRef(c2);
                _bdd.DelRef(carry);
                carry = nextCarry;
            }
            _bdd.DelRef(axb);
        }
        _bdd.DelRef(carry);
        return res;
    }

    private BddIntVector CloneVector(BddIntVector a)
    {
        var copy = new int[a.Width];
        for (var i = 0; i < a.Width; i++)
            copy[i] = _bdd.AddRef(a.Bits[i]);
        return new BddIntVector(copy, a.MinValue, a.MaxValue);
    }

    private BddIntVector IteVectors(int cond, BddIntVector thenVec, BddIntVector elseVec) =>
        IteVectors(
            cond,
            thenVec,
            elseVec,
            Math.Min(thenVec.MinValue, elseVec.MinValue),
            Math.Max(thenVec.MaxValue, elseVec.MaxValue));

    private BddIntVector IteVectors(int cond, BddIntVector thenVec, BddIntVector elseVec, long min, long max)
    {
        var w = RequiredSignedBits(min, max);
        var bits = new int[w];
        for (var i = 0; i < w; i++)
            bits[i] = _bdd.AddRef(_bdd.Ite(cond, thenVec.BitAt(i), elseVec.BitAt(i)));
        return new BddIntVector(bits, min, max);
    }

    private int CompareEqual(BddIntVector a, BddIntVector b)
    {
        if (a.MaxValue < b.MinValue || a.MinValue > b.MaxValue)
            return BddManager.False;

        var w = Math.Max(a.Width, b.Width);
        var acc = BddManager.True;
        _bdd.AddRef(acc);
        for (var i = w - 1; i >= 0; i--)
        {
            var eq = _bdd.AddRef(_bdd.Equiv(a.BitAt(i), b.BitAt(i)));
            ReplaceRef(ref acc, _bdd.And(eq, acc));
            _bdd.DelRef(eq);
            if (acc == BddManager.False) break;
        }
        return acc;
    }

    private int CompareLess(BddIntVector a, BddIntVector b)
    {
        if (a.MaxValue < b.MinValue) return BddManager.True;
        if (a.MinValue >= b.MaxValue) return BddManager.False;

        var w = Math.Max(a.Width, b.Width);
        var lt = BddManager.False;
        _bdd.AddRef(lt);

        for (var i = 0; i < w - 1; i++)
        {
            var ai = a.BitAt(i);
            var bi = b.BitAt(i);
            var highBranch = _bdd.AddRef(_bdd.And(bi, lt));
            var lowBranch = _bdd.AddRef(_bdd.Or(bi, lt));
            var next = _bdd.Ite(ai, highBranch, lowBranch);
            ReplaceRef(ref lt, next);
            _bdd.DelRef(highBranch);
            _bdd.DelRef(lowBranch);
        }

        // Sign bit (MSB): a < b iff (sa=1 & sb=0) | (sa==sb & lt).
        var sa = a.BitAt(w - 1);
        var sb = b.BitAt(w - 1);
        var nsb = _bdd.AddRef(_bdd.Not(sb));
        var whenNeg = _bdd.AddRef(_bdd.Or(nsb, lt));
        var whenPos = _bdd.AddRef(_bdd.And(nsb, lt));
        var res = _bdd.AddRef(_bdd.Ite(sa, whenNeg, whenPos));
        _bdd.DelRef(nsb);
        _bdd.DelRef(whenNeg);
        _bdd.DelRef(whenPos);
        _bdd.DelRef(lt);
        return res;
    }

    private int CompareLessOrEqual(BddIntVector a, BddIntVector b)
    {
        var gt = CompareLess(b, a);
        var le = _bdd.AddRef(_bdd.Not(gt));
        _bdd.DelRef(gt);
        return le;
    }

    private int CompareGreaterOrEqual(BddIntVector a, BddIntVector b)
    {
        var lt = CompareLess(a, b);
        var ge = _bdd.AddRef(_bdd.Not(lt));
        _bdd.DelRef(lt);
        return ge;
    }

    private static int RequiredSignedBits(long min, long max)
    {
        var w = 1;
        while (w < 64)
        {
            var limit = 1L << (w - 1);
            if (min >= -limit && max < limit)
                return w;
            w++;
        }
        return 64;
    }

    private static int RequiredUnsignedBits(long maxValue)
    {
        if (maxValue <= 1) return 1;
        var w = 1;
        while (w < 63 && (1L << w) <= maxValue)
            w++;
        return w;
    }

    private void ReplaceRef(ref int target, int newNode)
    {
        _bdd.AddRef(newNode);
        _bdd.DelRef(target);
        target = newNode;
    }
}
