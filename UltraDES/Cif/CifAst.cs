using System.Collections.Generic;

namespace UltraDES.Cif;

internal readonly struct CifSourceSpan
{
    public string FileName { get; }
    public int Line { get; }
    public int Column { get; }

    public CifSourceSpan(string fileName, int line, int column)
    {
        FileName = fileName;
        Line = line;
        Column = column;
    }

    public string FormatSource()
    {
        string shortName = System.IO.Path.GetFileName(FileName);
        if (string.IsNullOrEmpty(shortName))
            shortName = FileName;
        return $"{shortName}:{Line}";
    }
}

internal sealed class CifFileAst
{
    public string FileName { get; }
    public List<CifDeclAst> Declarations { get; }

    public CifFileAst(string fileName, List<CifDeclAst> declarations)
    {
        FileName = fileName;
        Declarations = declarations;
    }
}

internal abstract class CifDeclAst
{
    public CifSourceSpan Span { get; }

    protected CifDeclAst(CifSourceSpan span)
    {
        Span = span;
    }
}

internal sealed class CifImportDeclAst : CifDeclAst
{
    public string ImportPath { get; }

    public CifImportDeclAst(string importPath, CifSourceSpan span) : base(span)
    {
        ImportPath = importPath;
    }
}

internal sealed class CifGroupDeclAst : CifDeclAst
{
    public string Name { get; }
    public List<CifDeclAst> Body { get; }

    public CifGroupDeclAst(string name, List<CifDeclAst> body, CifSourceSpan span) : base(span)
    {
        Name = name;
        Body = body;
    }
}

internal sealed class CifGroupDefAst : CifDeclAst
{
    public string Name { get; }
    public List<CifParamAst> Parameters { get; }
    public List<CifDeclAst> Body { get; }

    public CifGroupDefAst(string name, List<CifParamAst> parameters, List<CifDeclAst> body, CifSourceSpan span)
        : base(span)
    {
        Name = name;
        Parameters = parameters;
        Body = body;
    }
}

internal sealed class CifAutomatonDeclAst : CifDeclAst
{
    public CifComponentKind Kind { get; }
    public string Name { get; }
    public List<CifDeclAst> Body { get; }

    public CifAutomatonDeclAst(CifComponentKind kind, string name, List<CifDeclAst> body, CifSourceSpan span)
        : base(span)
    {
        Kind = kind;
        Name = name;
        Body = body;
    }
}

internal sealed class CifAutomatonDefAst : CifDeclAst
{
    public CifComponentKind Kind { get; }
    public string Name { get; }
    public List<CifParamAst> Parameters { get; }
    public List<CifDeclAst> Body { get; }

    public CifAutomatonDefAst(
        CifComponentKind kind,
        string name,
        List<CifParamAst> parameters,
        List<CifDeclAst> body,
        CifSourceSpan span) : base(span)
    {
        Kind = kind;
        Name = name;
        Parameters = parameters;
        Body = body;
    }
}

internal sealed class CifInstantiationDeclAst : CifDeclAst
{
    public string Name { get; }
    public CifNameRefAst Definition { get; }
    public List<CifExprAst> Arguments { get; }

    public CifInstantiationDeclAst(
        string name,
        CifNameRefAst definition,
        List<CifExprAst> arguments,
        CifSourceSpan span) : base(span)
    {
        Name = name;
        Definition = definition;
        Arguments = arguments;
    }
}

internal enum CifEventControllability
{
    Unspecified,
    Controllable,
    Uncontrollable
}

internal abstract class CifParamAst
{
    public string Name { get; }
    public CifSourceSpan Span { get; }

    protected CifParamAst(string name, CifSourceSpan span)
    {
        Name = name;
        Span = span;
    }
}

internal sealed class CifEventParamAst : CifParamAst
{
    public CifEventControllability Controllability { get; }

    public CifEventParamAst(string name, CifEventControllability controllability, CifSourceSpan span)
        : base(name, span)
    {
        Controllability = controllability;
    }
}

internal sealed class CifAlgParamAst : CifParamAst
{
    public CifTypeAst Type { get; }

    public CifAlgParamAst(string name, CifTypeAst type, CifSourceSpan span)
        : base(name, span)
    {
        Type = type;
    }
}

internal sealed class CifEventDeclAst : CifDeclAst
{
    public string Name { get; }
    public CifEventControllability Controllability { get; }

    public CifEventDeclAst(string name, CifEventControllability controllability, CifSourceSpan span)
        : base(span)
    {
        Name = name;
        Controllability = controllability;
    }
}

internal sealed class CifConstDeclAst : CifDeclAst
{
    public CifTypeAst Type { get; }
    public string Name { get; }
    public CifExprAst Value { get; }

    public CifConstDeclAst(CifTypeAst type, string name, CifExprAst value, CifSourceSpan span)
        : base(span)
    {
        Type = type;
        Name = name;
        Value = value;
    }
}

internal sealed class CifAlgDeclAst : CifDeclAst
{
    public CifTypeAst Type { get; }
    public string Name { get; }
    public CifExprAst Value { get; }

    public CifAlgDeclAst(CifTypeAst type, string name, CifExprAst value, CifSourceSpan span)
        : base(span)
    {
        Type = type;
        Name = name;
        Value = value;
    }
}

internal enum CifDiscInitKind
{
    Default,
    SingleValue,
    Any,
    ValueSet
}

internal sealed class CifDiscDeclAst : CifDeclAst
{
    public CifTypeAst Type { get; }
    public string Name { get; }
    public CifDiscInitKind InitKind { get; }
    public List<CifExprAst> InitValues { get; }

    public CifDiscDeclAst(
        CifTypeAst type,
        string name,
        CifDiscInitKind initKind,
        List<CifExprAst> initValues,
        CifSourceSpan span) : base(span)
    {
        Type = type;
        Name = name;
        InitKind = initKind;
        InitValues = initValues;
    }
}

internal sealed class CifTypeDeclAst : CifDeclAst
{
    public string Name { get; }
    public CifTypeAst Type { get; }

    public CifTypeDeclAst(string name, CifTypeAst type, CifSourceSpan span)
        : base(span)
    {
        Name = name;
        Type = type;
    }
}

internal sealed class CifEnumDeclAst : CifDeclAst
{
    public string Name { get; }
    public List<(string Name, CifSourceSpan Span)> Literals { get; }

    public CifEnumDeclAst(string name, List<(string Name, CifSourceSpan Span)> literals, CifSourceSpan span)
        : base(span)
    {
        Name = name;
        Literals = literals;
    }
}

internal sealed class CifAlphabetDeclAst : CifDeclAst
{
    public List<CifNameRefAst> Events { get; }

    public CifAlphabetDeclAst(List<CifNameRefAst> events, CifSourceSpan span)
        : base(span)
    {
        Events = events;
    }
}

internal sealed class CifMonitorDeclAst : CifDeclAst
{
    /// <summary>Null when <c>monitor;</c> (monitors the whole alphabet).</summary>
    public List<CifNameRefAst> Events { get; }

    public CifMonitorDeclAst(List<CifNameRefAst> events, CifSourceSpan span)
        : base(span)
    {
        Events = events;
    }
}

internal sealed class CifInitialDeclAst : CifDeclAst
{
    public List<CifExprAst> Predicates { get; }

    public CifInitialDeclAst(List<CifExprAst> predicates, CifSourceSpan span)
        : base(span)
    {
        Predicates = predicates;
    }
}

internal sealed class CifMarkedDeclAst : CifDeclAst
{
    public List<CifExprAst> Predicates { get; }

    public CifMarkedDeclAst(List<CifExprAst> predicates, CifSourceSpan span)
        : base(span)
    {
        Predicates = predicates;
    }
}

internal enum CifInvariantForm
{
    State,
    Needs,
    Disables
}

internal sealed class CifInvariantDeclAst : CifDeclAst
{
    public CifComponentKind? Kind { get; }
    public string Name { get; }
    public CifInvariantForm Form { get; }
    public CifExprAst Predicate { get; }
    public List<CifNameRefAst> Events { get; }

    public CifInvariantDeclAst(
        CifComponentKind? kind,
        string name,
        CifInvariantForm form,
        CifExprAst predicate,
        List<CifNameRefAst> events,
        CifSourceSpan span) : base(span)
    {
        Kind = kind;
        Name = name;
        Form = form;
        Predicate = predicate;
        Events = events;
    }
}

internal sealed class CifLocationDeclAst : CifDeclAst
{
    /// <summary>Null for a nameless single location.</summary>
    public string Name { get; }
    public List<CifInitialDeclAst> Initials { get; }
    public List<CifMarkedDeclAst> Markeds { get; }
    public List<CifInvariantDeclAst> Invariants { get; }
    public List<CifEdgeAst> Edges { get; }

    public CifLocationDeclAst(
        string name,
        List<CifInitialDeclAst> initials,
        List<CifMarkedDeclAst> markeds,
        List<CifInvariantDeclAst> invariants,
        List<CifEdgeAst> edges,
        CifSourceSpan span) : base(span)
    {
        Name = name;
        Initials = initials;
        Markeds = markeds;
        Invariants = invariants;
        Edges = edges;
    }
}

internal sealed class CifEdgeAst
{
    public List<CifNameRefAst> Events { get; }
    public List<CifExprAst> Guards { get; }
    public List<CifUpdateAst> Updates { get; }
    public string TargetLocation { get; }
    public CifSourceSpan TargetSpan { get; }
    public CifSourceSpan Span { get; }

    public CifEdgeAst(
        List<CifNameRefAst> events,
        List<CifExprAst> guards,
        List<CifUpdateAst> updates,
        string targetLocation,
        CifSourceSpan targetSpan,
        CifSourceSpan span)
    {
        Events = events;
        Guards = guards;
        Updates = updates;
        TargetLocation = targetLocation;
        TargetSpan = targetSpan;
        Span = span;
    }
}

internal abstract class CifUpdateAst
{
    public CifSourceSpan Span { get; }

    protected CifUpdateAst(CifSourceSpan span)
    {
        Span = span;
    }
}

internal sealed class CifAssignUpdateAst : CifUpdateAst
{
    public string VariableName { get; }
    public CifExprAst Value { get; }

    public CifAssignUpdateAst(string variableName, CifExprAst value, CifSourceSpan span) : base(span)
    {
        VariableName = variableName;
        Value = value;
    }
}

internal sealed class CifIfUpdateAst : CifUpdateAst
{
    public List<(List<CifExprAst> Guards, List<CifUpdateAst> ThenUpdates)> Branches { get; }
    public List<CifUpdateAst> ElseUpdates { get; }

    public CifIfUpdateAst(
        List<(List<CifExprAst> Guards, List<CifUpdateAst> ThenUpdates)> branches,
        List<CifUpdateAst> elseUpdates,
        CifSourceSpan span) : base(span)
    {
        Branches = branches;
        ElseUpdates = elseUpdates;
    }
}

internal abstract class CifTypeAst
{
    public CifSourceSpan Span { get; }

    protected CifTypeAst(CifSourceSpan span)
    {
        Span = span;
    }
}

internal sealed class CifBoolTypeAst : CifTypeAst
{
    public CifBoolTypeAst(CifSourceSpan span) : base(span) { }
}

internal sealed class CifIntTypeAst : CifTypeAst
{
    /// <summary>Null when unbounded <c>int</c>.</summary>
    public CifExprAst Lower { get; }

    /// <summary>Null when unbounded <c>int</c>.</summary>
    public CifExprAst Upper { get; }

    public bool IsBounded => Lower != null && Upper != null;

    public CifIntTypeAst(CifExprAst lower, CifExprAst upper, CifSourceSpan span) : base(span)
    {
        Lower = lower;
        Upper = upper;
    }
}

internal sealed class CifNamedTypeAst : CifTypeAst
{
    public CifNameRefAst Reference { get; }

    public CifNamedTypeAst(CifNameRefAst reference, CifSourceSpan span) : base(span)
    {
        Reference = reference;
    }
}

internal abstract class CifExprAst
{
    public CifSourceSpan Span { get; }

    protected CifExprAst(CifSourceSpan span)
    {
        Span = span;
    }
}

internal sealed class CifBoolLitAst : CifExprAst
{
    public bool Value { get; }

    public CifBoolLitAst(bool value, CifSourceSpan span) : base(span)
    {
        Value = value;
    }
}

internal sealed class CifIntLitAst : CifExprAst
{
    public long RawValue { get; }

    public CifIntLitAst(long rawValue, CifSourceSpan span) : base(span)
    {
        RawValue = rawValue;
    }
}

internal sealed class CifNameRefAst : CifExprAst
{
    public bool IsAbsolute { get; }
    public List<string> Parts { get; }

    public CifNameRefAst(bool isAbsolute, List<string> parts, CifSourceSpan span) : base(span)
    {
        IsAbsolute = isAbsolute;
        Parts = parts;
    }

    public override string ToString()
    {
        string joined = string.Join(".", Parts);
        return IsAbsolute ? "^" + joined : joined;
    }
}

internal enum CifAstUnaryOp
{
    Not,
    Negate,
    Plus,
    Abs
}

internal sealed class CifUnaryExprAst : CifExprAst
{
    public CifAstUnaryOp Op { get; }
    public CifExprAst Operand { get; }

    public CifUnaryExprAst(CifAstUnaryOp op, CifExprAst operand, CifSourceSpan span) : base(span)
    {
        Op = op;
        Operand = operand;
    }
}

internal sealed class CifBinaryExprAst : CifExprAst
{
    public CifBinaryOperator Op { get; }
    public CifExprAst Left { get; }
    public CifExprAst Right { get; }

    public CifBinaryExprAst(CifBinaryOperator op, CifExprAst left, CifExprAst right, CifSourceSpan span)
        : base(span)
    {
        Op = op;
        Left = left;
        Right = right;
    }
}

internal sealed class CifIfExprAst : CifExprAst
{
    public List<(List<CifExprAst> Guards, CifExprAst Value)> Branches { get; }
    public CifExprAst ElseValue { get; }

    public CifIfExprAst(
        List<(List<CifExprAst> Guards, CifExprAst Value)> branches,
        CifExprAst elseValue,
        CifSourceSpan span) : base(span)
    {
        Branches = branches;
        ElseValue = elseValue;
    }
}

internal sealed class CifSwitchExprAst : CifExprAst
{
    public CifExprAst Control { get; }
    public List<(CifExprAst Key, CifExprAst Value, CifSourceSpan Span)> Cases { get; }
    public CifExprAst ElseValue { get; }

    public CifSwitchExprAst(
        CifExprAst control,
        List<(CifExprAst Key, CifExprAst Value, CifSourceSpan Span)> cases,
        CifExprAst elseValue,
        CifSourceSpan span) : base(span)
    {
        Control = control;
        Cases = cases;
        ElseValue = elseValue;
    }
}
