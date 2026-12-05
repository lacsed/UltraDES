using System;
using System.Collections.Generic;

namespace UltraDES.Cif;

internal sealed class CifParser
{
    private readonly List<CifToken> _tokens;
    private readonly string _fileName;
    private int _pos;

    private CifParser(List<CifToken> tokens, string fileName)
    {
        _tokens = tokens;
        _fileName = fileName;
    }

    public static CifFileAst Parse(string source, string fileName)
    {
        var tokens = CifLexer.Tokenize(source, fileName);
        var parser = new CifParser(tokens, fileName);
        return parser.ParseFile();
    }

    private CifToken Current => _tokens[_pos];

    private CifToken Peek(int offset)
    {
        int idx = _pos + offset;
        return idx < _tokens.Count ? _tokens[idx] : _tokens[_tokens.Count - 1];
    }

    private CifToken Advance()
    {
        var tok = _tokens[_pos];
        if (_pos < _tokens.Count - 1)
            _pos++;
        return tok;
    }

    private bool Match(CifTokenKind kind)
    {
        if (Current.Kind == kind)
        {
            Advance();
            return true;
        }
        return false;
    }

    private CifToken Expect(CifTokenKind kind, string expected)
    {
        if (Current.Kind == kind)
            return Advance();
        throw ParseError($"Expected {expected}, found '{Current.Text}' ({Current.Kind}).", Current.Span);
    }

    private CifParseException ParseError(string message, CifSourceSpan span) =>
        new CifParseException(message, span.FileName, span.Line, span.Column);

    private CifUnsupportedException Unsupported(string construct, CifSourceSpan span) =>
        new CifUnsupportedException(construct, span.FileName, span.Line, span.Column);

    private CifFileAst ParseFile()
    {
        var decls = new List<CifDeclAst>();
        while (Current.Kind != CifTokenKind.Eof)
        {
            ParseDeclInto(decls, isAutomaton: false, isTopLevel: true);
        }
        return new CifFileAst(_fileName, decls);
    }

    private List<CifDeclAst> ParseBody(bool isAutomaton)
    {
        var decls = new List<CifDeclAst>();
        while (Current.Kind != CifTokenKind.KwEnd && Current.Kind != CifTokenKind.Eof)
        {
            ParseDeclInto(decls, isAutomaton, isTopLevel: false);
        }
        Expect(CifTokenKind.KwEnd, "'end'");
        return decls;
    }

    private void ParseDeclInto(List<CifDeclAst> decls, bool isAutomaton, bool isTopLevel)
    {
        var tok = Current;
        switch (tok.Kind)
        {
            // Unsupported top-level/component constructs
            case CifTokenKind.At:
                throw Unsupported("annotation", tok.Span);
            case CifTokenKind.KwCont:
                throw Unsupported("cont", tok.Span);
            case CifTokenKind.KwInput:
                throw Unsupported("input", tok.Span);
            case CifTokenKind.KwFunc:
                throw Unsupported("func", tok.Span);
            case CifTokenKind.KwEquation:
                throw Unsupported("equation", tok.Span);
            case CifTokenKind.KwUrgent:
                throw Unsupported("urgent", tok.Span);
            case CifTokenKind.KwSvgFile:
            case CifTokenKind.KwSvgOut:
            case CifTokenKind.KwSvgIn:
            case CifTokenKind.KwSvgCopy:
            case CifTokenKind.KwSvgMove:
            case CifTokenKind.KwPrint:
            case CifTokenKind.KwPrintFile:
                throw Unsupported(tok.Text, tok.Span);

            case CifTokenKind.KwImport:
            {
                if (!isTopLevel)
                    throw ParseError("'import' is only allowed at the top level.", tok.Span);
                Advance();
                var pathTok = Expect(CifTokenKind.StringLiteral, "import file path string");
                Expect(CifTokenKind.Semicolon, "';'");
                decls.Add(new CifImportDeclAst(pathTok.Text, tok.Span));
                return;
            }

            case CifTokenKind.KwGroup:
            {
                if (isAutomaton)
                    throw ParseError("'group' cannot be declared inside an automaton.", tok.Span);
                Advance();
                if (Match(CifTokenKind.KwDef))
                {
                    var nameTok = Expect(CifTokenKind.Identifier, "group definition name");
                    var parameters = ParseParameters();
                    Expect(CifTokenKind.Colon, "':'");
                    var body = ParseBody(isAutomaton: false);
                    decls.Add(new CifGroupDefAst(nameTok.Text, parameters, body, tok.Span));
                }
                else
                {
                    var nameTok = Expect(CifTokenKind.Identifier, "group name");
                    Expect(CifTokenKind.Colon, "':'");
                    var body = ParseBody(isAutomaton: false);
                    decls.Add(new CifGroupDeclAst(nameTok.Text, body, tok.Span));
                }
                return;
            }

            case CifTokenKind.KwPlant:
            case CifTokenKind.KwRequirement:
            case CifTokenKind.KwSupervisor:
            {
                CifComponentKind kind = tok.Kind switch
                {
                    CifTokenKind.KwPlant => CifComponentKind.Plant,
                    CifTokenKind.KwRequirement => CifComponentKind.Requirement,
                    _ => CifComponentKind.Supervisor
                };
                Advance();

                if (!isAutomaton && Match(CifTokenKind.KwAutomaton))
                {
                    if (Match(CifTokenKind.KwDef))
                        decls.Add(ParseAutomatonDef(kind, tok.Span));
                    else
                        decls.Add(ParseAutomatonDecl(kind, tok.Span));
                    return;
                }

                if (!isAutomaton && Match(CifTokenKind.KwDef))
                {
                    decls.Add(ParseAutomatonDef(kind, tok.Span));
                    return;
                }

                if (Match(CifTokenKind.KwInvariant))
                {
                    ParseInvariantsInto(decls, kind, allowNamed: true, tok.Span);
                    return;
                }

                if (!isAutomaton && Current.Kind == CifTokenKind.Identifier && Peek(1).Kind == CifTokenKind.Colon)
                {
                    decls.Add(ParseAutomatonDecl(kind, tok.Span));
                    return;
                }

                ParseInvariantsInto(decls, kind, allowNamed: false, tok.Span);
                return;
            }

            case CifTokenKind.KwAutomaton:
            {
                if (isAutomaton)
                    throw ParseError("Nested automata are not allowed.", tok.Span);
                Advance();
                if (Match(CifTokenKind.KwDef))
                    decls.Add(ParseAutomatonDef(CifComponentKind.Plant, tok.Span));
                else
                    decls.Add(ParseAutomatonDecl(CifComponentKind.Plant, tok.Span));
                return;
            }

            case CifTokenKind.KwInvariant:
            {
                Advance();
                ParseInvariantsInto(decls, kind: null, allowNamed: true, tok.Span);
                return;
            }

            case CifTokenKind.KwControllable:
            case CifTokenKind.KwUncontrollable:
            case CifTokenKind.KwEvent:
            {
                ParseEventDeclsInto(decls);
                return;
            }

            case CifTokenKind.KwConst:
            {
                ParseConstDeclsInto(decls);
                return;
            }

            case CifTokenKind.KwAlg:
            {
                ParseAlgDeclsInto(decls);
                return;
            }

            case CifTokenKind.KwDisc:
            {
                if (!isAutomaton)
                    throw ParseError("'disc' variables may only be declared inside an automaton.", tok.Span);
                ParseDiscDeclsInto(decls);
                return;
            }

            case CifTokenKind.KwType:
            {
                ParseTypeDeclsInto(decls);
                return;
            }

            case CifTokenKind.KwEnum:
            {
                ParseEnumDeclInto(decls);
                return;
            }

            case CifTokenKind.KwInitial:
            {
                Advance();
                var preds = ParseExpressionList();
                Expect(CifTokenKind.Semicolon, "';'");
                decls.Add(new CifInitialDeclAst(preds, tok.Span));
                return;
            }

            case CifTokenKind.KwMarked:
            {
                Advance();
                var preds = ParseExpressionList();
                Expect(CifTokenKind.Semicolon, "';'");
                decls.Add(new CifMarkedDeclAst(preds, tok.Span));
                return;
            }

            case CifTokenKind.KwAlphabet:
            {
                if (!isAutomaton)
                    throw ParseError("'alphabet' may only be declared inside an automaton.", tok.Span);
                Advance();
                var events = new List<CifNameRefAst>();
                if (Current.Kind != CifTokenKind.Semicolon)
                {
                    do
                    {
                        events.Add(ParseNameRef());
                    } while (Match(CifTokenKind.Comma));
                }
                Expect(CifTokenKind.Semicolon, "';'");
                decls.Add(new CifAlphabetDeclAst(events, tok.Span));
                return;
            }

            case CifTokenKind.KwMonitor:
            {
                if (!isAutomaton)
                    throw ParseError("'monitor' may only be declared inside an automaton.", tok.Span);
                Advance();
                List<CifNameRefAst> events = null;
                if (Current.Kind != CifTokenKind.Semicolon)
                {
                    events = new List<CifNameRefAst>();
                    do
                    {
                        events.Add(ParseNameRef());
                    } while (Match(CifTokenKind.Comma));
                }
                Expect(CifTokenKind.Semicolon, "';'");
                decls.Add(new CifMonitorDeclAst(events, tok.Span));
                return;
            }

            case CifTokenKind.KwLocation:
            {
                if (!isAutomaton)
                    throw ParseError("'location' may only be declared inside an automaton.", tok.Span);
                decls.Add(ParseLocationDecl());
                return;
            }

            case CifTokenKind.Identifier:
            {
                if (isAutomaton)
                    throw ParseError($"Unexpected identifier '{tok.Text}' inside automaton.", tok.Span);
                ParseInstantiationsInto(decls);
                return;
            }

            default:
                throw ParseError($"Unexpected token '{tok.Text}' ({tok.Kind}).", tok.Span);
        }
    }

    private CifAutomatonDeclAst ParseAutomatonDecl(CifComponentKind kind, CifSourceSpan span)
    {
        var nameTok = Expect(CifTokenKind.Identifier, "automaton name");
        Expect(CifTokenKind.Colon, "':'");
        var body = ParseBody(isAutomaton: true);
        return new CifAutomatonDeclAst(kind, nameTok.Text, body, span);
    }

    private CifAutomatonDefAst ParseAutomatonDef(CifComponentKind kind, CifSourceSpan span)
    {
        var nameTok = Expect(CifTokenKind.Identifier, "automaton definition name");
        var parameters = ParseParameters();
        Expect(CifTokenKind.Colon, "':'");
        var body = ParseBody(isAutomaton: true);
        return new CifAutomatonDefAst(kind, nameTok.Text, parameters, body, span);
    }

    private List<CifParamAst> ParseParameters()
    {
        var result = new List<CifParamAst>();
        Expect(CifTokenKind.LParen, "'('");
        if (Match(CifTokenKind.RParen))
            return result;

        do
        {
            var tok = Current;
            if (tok.Kind == CifTokenKind.KwEvent ||
                tok.Kind == CifTokenKind.KwControllable ||
                tok.Kind == CifTokenKind.KwUncontrollable)
            {
                CifEventControllability ctrl = tok.Kind switch
                {
                    CifTokenKind.KwControllable => CifEventControllability.Controllable,
                    CifTokenKind.KwUncontrollable => CifEventControllability.Uncontrollable,
                    _ => CifEventControllability.Unspecified
                };
                Advance();
                if (ctrl != CifEventControllability.Unspecified)
                    Match(CifTokenKind.KwEvent);

                CheckNotChannelType(tok.Span, "channel parameter");

                do
                {
                    var nameTok = Expect(CifTokenKind.Identifier, "event parameter name");
                    if (Current.Kind == CifTokenKind.Bang || Current.Kind == CifTokenKind.Question)
                        throw Unsupported("channel parameter", Current.Span);
                    result.Add(new CifEventParamAst(nameTok.Text, ctrl, nameTok.Span));
                } while (Match(CifTokenKind.Comma));
            }
            else if (tok.Kind == CifTokenKind.KwAlg)
            {
                Advance();
                var type = ParseType();
                do
                {
                    var nameTok = Expect(CifTokenKind.Identifier, "algebraic parameter name");
                    result.Add(new CifAlgParamAst(nameTok.Text, type, nameTok.Span));
                } while (Match(CifTokenKind.Comma));
            }
            else if (tok.Kind == CifTokenKind.KwLocation)
            {
                throw Unsupported("location parameter", tok.Span);
            }
            else if (tok.Kind == CifTokenKind.KwInput)
            {
                throw Unsupported("input parameter", tok.Span);
            }
            else if (tok.Kind == CifTokenKind.Identifier || tok.Kind == CifTokenKind.Caret)
            {
                throw Unsupported("component parameter", tok.Span);
            }
            else
            {
                throw ParseError($"Unexpected token '{tok.Text}' in parameter list.", tok.Span);
            }
        } while (Match(CifTokenKind.Semicolon));

        Expect(CifTokenKind.RParen, "')'");
        return result;
    }

    private void CheckNotChannelType(CifSourceSpan span, string construct)
    {
        switch (Current.Kind)
        {
            case CifTokenKind.KwBool:
            case CifTokenKind.KwInt:
            case CifTokenKind.KwReal:
            case CifTokenKind.KwString:
            case CifTokenKind.KwList:
            case CifTokenKind.KwSet:
            case CifTokenKind.KwDict:
            case CifTokenKind.KwTuple:
            case CifTokenKind.KwFunc:
            case CifTokenKind.KwVoid:
            case CifTokenKind.KwDist:
                throw Unsupported(construct, Current.Span);
            case CifTokenKind.Caret:
                throw Unsupported(construct, Current.Span);
            case CifTokenKind.Identifier:
                // If followed by Identifier or Dot (e.g. "event MyType e;" or "event G.MyType e;"), it is a channel type.
                if (Peek(1).Kind == CifTokenKind.Identifier || Peek(1).Kind == CifTokenKind.Dot)
                    throw Unsupported(construct, span);
                break;
        }
    }

    private void ParseInstantiationsInto(List<CifDeclAst> decls)
    {
        var names = new List<(string Name, CifSourceSpan Span)>();
        do
        {
            var nameTok = Expect(CifTokenKind.Identifier, "component instantiation name");
            names.Add((nameTok.Text, nameTok.Span));
        } while (Match(CifTokenKind.Comma));

        Expect(CifTokenKind.Colon, "':'");
        var defRef = ParseNameRef();
        Expect(CifTokenKind.LParen, "'('");
        var args = new List<CifExprAst>();
        if (Current.Kind != CifTokenKind.RParen)
        {
            do
            {
                args.Add(ParseExpression());
            } while (Match(CifTokenKind.Comma));
        }
        Expect(CifTokenKind.RParen, "')'");
        Expect(CifTokenKind.Semicolon, "';'");

        foreach (var (name, span) in names)
        {
            decls.Add(new CifInstantiationDeclAst(name, defRef, args, span));
        }
    }

    private void ParseEventDeclsInto(List<CifDeclAst> decls)
    {
        var tok = Advance();
        CifEventControllability ctrl = tok.Kind switch
        {
            CifTokenKind.KwControllable => CifEventControllability.Controllable,
            CifTokenKind.KwUncontrollable => CifEventControllability.Uncontrollable,
            _ => CifEventControllability.Unspecified
        };
        if (ctrl != CifEventControllability.Unspecified)
            Match(CifTokenKind.KwEvent);

        CheckNotChannelType(tok.Span, "channel event");

        do
        {
            var nameTok = Expect(CifTokenKind.Identifier, "event name");
            decls.Add(new CifEventDeclAst(nameTok.Text, ctrl, nameTok.Span));
        } while (Match(CifTokenKind.Comma));

        Expect(CifTokenKind.Semicolon, "';'");
    }

    private void ParseConstDeclsInto(List<CifDeclAst> decls)
    {
        Advance(); // const
        var type = ParseType();
        do
        {
            var nameTok = Expect(CifTokenKind.Identifier, "constant name");
            Expect(CifTokenKind.Equal, "'='");
            var val = ParseExpression();
            decls.Add(new CifConstDeclAst(type, nameTok.Text, val, nameTok.Span));
        } while (Match(CifTokenKind.Comma));
        Expect(CifTokenKind.Semicolon, "';'");
    }

    private void ParseAlgDeclsInto(List<CifDeclAst> decls)
    {
        Advance(); // alg
        var type = ParseType();
        do
        {
            var nameTok = Expect(CifTokenKind.Identifier, "algebraic variable name");
            if (!Match(CifTokenKind.Equal))
                throw Unsupported("algebraic variable without inline value (equation)", nameTok.Span);
            var val = ParseExpression();
            decls.Add(new CifAlgDeclAst(type, nameTok.Text, val, nameTok.Span));
        } while (Match(CifTokenKind.Comma));
        Expect(CifTokenKind.Semicolon, "';'");
    }

    private void ParseDiscDeclsInto(List<CifDeclAst> decls)
    {
        Advance(); // disc
        var type = ParseType();
        do
        {
            var nameTok = Expect(CifTokenKind.Identifier, "discrete variable name");
            CifDiscInitKind initKind = CifDiscInitKind.Default;
            List<CifExprAst> initValues = null;

            if (Match(CifTokenKind.Equal))
            {
                initKind = CifDiscInitKind.SingleValue;
                initValues = new List<CifExprAst> { ParseExpression() };
            }
            else if (Match(CifTokenKind.KwIn))
            {
                if (Match(CifTokenKind.KwAny))
                {
                    initKind = CifDiscInitKind.Any;
                }
                else
                {
                    Expect(CifTokenKind.LBrace, "'any' or '{'");
                    initKind = CifDiscInitKind.ValueSet;
                    initValues = new List<CifExprAst>();
                    if (Current.Kind != CifTokenKind.RBrace)
                    {
                        do
                        {
                            initValues.Add(ParseExpression());
                        } while (Match(CifTokenKind.Comma));
                    }
                    Expect(CifTokenKind.RBrace, "'}'");
                    if (initValues.Count == 0)
                        throw ParseError("Empty initial value set '{}' for discrete variable.", nameTok.Span);
                }
            }

            decls.Add(new CifDiscDeclAst(type, nameTok.Text, initKind, initValues, nameTok.Span));
        } while (Match(CifTokenKind.Comma));

        Expect(CifTokenKind.Semicolon, "';'");
    }

    private void ParseTypeDeclsInto(List<CifDeclAst> decls)
    {
        Advance(); // type
        do
        {
            var nameTok = Expect(CifTokenKind.Identifier, "type name");
            Expect(CifTokenKind.Equal, "'='");
            var type = ParseType();
            decls.Add(new CifTypeDeclAst(nameTok.Text, type, nameTok.Span));
        } while (Match(CifTokenKind.Comma));
        Expect(CifTokenKind.Semicolon, "';'");
    }

    private void ParseEnumDeclInto(List<CifDeclAst> decls)
    {
        var kwTok = Advance(); // enum
        var nameTok = Expect(CifTokenKind.Identifier, "enum name");
        Expect(CifTokenKind.Equal, "'='");
        var literals = new List<(string Name, CifSourceSpan Span)>();
        do
        {
            var litTok = Expect(CifTokenKind.Identifier, "enum literal");
            literals.Add((litTok.Text, litTok.Span));
        } while (Match(CifTokenKind.Comma));
        Expect(CifTokenKind.Semicolon, "';'");
        decls.Add(new CifEnumDeclAst(nameTok.Text, literals, kwTok.Span));
    }

    private void ParseInvariantsInto(List<CifDeclAst> target, CifComponentKind? kind, bool allowNamed, CifSourceSpan startSpan)
    {
        var invs = ParseInvariantsList(kind, allowNamed, startSpan);
        for (int i = 0; i < invs.Count; i++)
            target.Add(invs[i]);
    }

    private List<CifInvariantDeclAst> ParseInvariantsList(CifComponentKind? kind, bool allowNamed, CifSourceSpan startSpan)
    {
        var result = new List<CifInvariantDeclAst>();
        do
        {
            var itemSpan = Current.Span;
            string invName = null;
            if (allowNamed && Current.Kind == CifTokenKind.Identifier && Peek(1).Kind == CifTokenKind.Colon)
            {
                invName = Advance().Text;
                Advance(); // ':'
            }

            if (Match(CifTokenKind.LBrace))
            {
                var events = ParseEventRefList();
                Expect(CifTokenKind.RBrace, "'}'");
                Expect(CifTokenKind.KwNeeds, "'needs'");
                var pred = ParseExpression();
                result.Add(new CifInvariantDeclAst(kind, invName, CifInvariantForm.Needs, pred, events, itemSpan));
            }
            else
            {
                var expr = ParseExpression();
                if (Match(CifTokenKind.KwNeeds))
                {
                    if (expr is not CifNameRefAst evRef)
                        throw ParseError("Expected event reference before 'needs'.", expr.Span);
                    var pred = ParseExpression();
                    result.Add(new CifInvariantDeclAst(kind, invName, CifInvariantForm.Needs, pred, new List<CifNameRefAst> { evRef }, itemSpan));
                }
                else if (Match(CifTokenKind.KwDisables))
                {
                    List<CifNameRefAst> events;
                    if (Match(CifTokenKind.LBrace))
                    {
                        events = ParseEventRefList();
                        Expect(CifTokenKind.RBrace, "'}'");
                    }
                    else
                    {
                        events = new List<CifNameRefAst> { ParseNameRef() };
                    }
                    result.Add(new CifInvariantDeclAst(kind, invName, CifInvariantForm.Disables, expr, events, itemSpan));
                }
                else
                {
                    result.Add(new CifInvariantDeclAst(kind, invName, CifInvariantForm.State, expr, null, itemSpan));
                }
            }
        } while (Match(CifTokenKind.Comma));

        Expect(CifTokenKind.Semicolon, "';'");
        return result;
    }

    private List<CifNameRefAst> ParseEventRefList()
    {
        var events = new List<CifNameRefAst>();
        if (Current.Kind == CifTokenKind.RBrace)
            throw ParseError("Empty event set '{}' in invariant.", Current.Span);
        do
        {
            if (Current.Kind == CifTokenKind.KwTau)
                throw Unsupported("tau in invariant", Current.Span);
            events.Add(ParseNameRef());
        } while (Match(CifTokenKind.Comma));
        return events;
    }

    private CifLocationDeclAst ParseLocationDecl()
    {
        var kwTok = Advance(); // location
        string name = null;
        if (Current.Kind == CifTokenKind.Identifier)
            name = Advance().Text;

        var initials = new List<CifInitialDeclAst>();
        var markeds = new List<CifMarkedDeclAst>();
        var invariants = new List<CifInvariantDeclAst>();
        var edges = new List<CifEdgeAst>();

        if (Match(CifTokenKind.Semicolon))
        {
            return new CifLocationDeclAst(name, initials, markeds, invariants, edges, kwTok.Span);
        }

        Expect(CifTokenKind.Colon, "':' or ';'");

        while (true)
        {
            var tok = Current;
            switch (tok.Kind)
            {
                case CifTokenKind.At:
                    throw Unsupported("annotation", tok.Span);
                case CifTokenKind.KwUrgent:
                    throw Unsupported("urgent", tok.Span);
                case CifTokenKind.KwEquation:
                    throw Unsupported("equation", tok.Span);

                case CifTokenKind.KwInitial:
                {
                    Advance();
                    var preds = Current.Kind == CifTokenKind.Semicolon
                        ? new List<CifExprAst>()
                        : ParseExpressionList();
                    Expect(CifTokenKind.Semicolon, "';'");
                    initials.Add(new CifInitialDeclAst(preds, tok.Span));
                    break;
                }

                case CifTokenKind.KwMarked:
                {
                    Advance();
                    var preds = Current.Kind == CifTokenKind.Semicolon
                        ? new List<CifExprAst>()
                        : ParseExpressionList();
                    Expect(CifTokenKind.Semicolon, "';'");
                    markeds.Add(new CifMarkedDeclAst(preds, tok.Span));
                    break;
                }

                case CifTokenKind.KwEdge:
                {
                    edges.Add(ParseEdge());
                    break;
                }

                case CifTokenKind.KwInvariant:
                {
                    Advance();
                    invariants.AddRange(ParseInvariantsList(kind: null, allowNamed: true, tok.Span));
                    break;
                }

                case CifTokenKind.KwPlant:
                case CifTokenKind.KwRequirement:
                case CifTokenKind.KwSupervisor:
                {
                    CifComponentKind kind = tok.Kind switch
                    {
                        CifTokenKind.KwPlant => CifComponentKind.Plant,
                        CifTokenKind.KwRequirement => CifComponentKind.Requirement,
                        _ => CifComponentKind.Supervisor
                    };
                    Advance();
                    bool hasInvKw = Match(CifTokenKind.KwInvariant);
                    invariants.AddRange(ParseInvariantsList(kind, allowNamed: hasInvKw, tok.Span));
                    break;
                }

                default:
                    return new CifLocationDeclAst(name, initials, markeds, invariants, edges, kwTok.Span);
            }
        }
    }

    private CifEdgeAst ParseEdge()
    {
        var kwTok = Advance(); // edge
        var events = new List<CifNameRefAst>();

        if (Current.Kind != CifTokenKind.KwWhen &&
            Current.Kind != CifTokenKind.KwDo &&
            Current.Kind != CifTokenKind.KwGoto &&
            Current.Kind != CifTokenKind.KwNow &&
            Current.Kind != CifTokenKind.Semicolon)
        {
            do
            {
                if (Current.Kind == CifTokenKind.KwTau)
                    throw Unsupported("tau edge", Current.Span);
                var evRef = ParseNameRef();
                if (Current.Kind == CifTokenKind.Bang || Current.Kind == CifTokenKind.Question)
                    throw Unsupported("channel communication", Current.Span);
                events.Add(evRef);
            } while (Match(CifTokenKind.Comma));
        }

        if (events.Count == 0)
            throw Unsupported("tau edge", kwTok.Span);

        var guards = new List<CifExprAst>();
        var updates = new List<CifUpdateAst>();
        string targetLoc = null;
        CifSourceSpan targetSpan = kwTok.Span;

        if (Current.Kind == CifTokenKind.KwNow)
            throw Unsupported("urgent edge (now)", Current.Span);

        while (Match(CifTokenKind.KwWhen))
        {
            guards.AddRange(ParseExpressionList());
        }

        if (Current.Kind == CifTokenKind.KwNow)
            throw Unsupported("urgent edge (now)", Current.Span);

        if (Match(CifTokenKind.KwDo))
        {
            do
            {
                updates.Add(ParseUpdate());
            } while (Match(CifTokenKind.Comma));
        }

        if (Current.Kind == CifTokenKind.KwNow)
            throw Unsupported("urgent edge (now)", Current.Span);

        if (Match(CifTokenKind.KwGoto))
        {
            var tgtTok = Expect(CifTokenKind.Identifier, "target location name");
            targetLoc = tgtTok.Text;
            targetSpan = tgtTok.Span;
        }

        Expect(CifTokenKind.Semicolon, "';'");
        return new CifEdgeAst(events, guards, updates, targetLoc, targetSpan, kwTok.Span);
    }

    private CifUpdateAst ParseUpdate()
    {
        var tok = Current;
        if (tok.Kind == CifTokenKind.KwIf)
            return ParseIfUpdate();

        if (tok.Kind == CifTokenKind.LParen)
            throw Unsupported("tuple update", tok.Span);

        var targetRef = ParseNameRef();
        if (Current.Kind == CifTokenKind.LBracket)
            throw Unsupported("projection update", Current.Span);
        Expect(CifTokenKind.Assign, "':='");
        var rhs = ParseExpression();

        // Preserve full dotted name if user wrote A.x := ... so elaborator reports clear semantic error.
        return new CifAssignUpdateAst(targetRef.ToString(), rhs, tok.Span);
    }

    private CifIfUpdateAst ParseIfUpdate()
    {
        var startSpan = Advance().Span; // if
        var branches = new List<(List<CifExprAst> Guards, List<CifUpdateAst> ThenUpdates)>();

        var guards = ParseExpressionList();
        Expect(CifTokenKind.Colon, "':'");
        var thenUpdates = ParseUpdateList();
        branches.Add((guards, thenUpdates));

        while (Match(CifTokenKind.KwElif))
        {
            var elifGuards = ParseExpressionList();
            Expect(CifTokenKind.Colon, "':'");
            var elifUpdates = ParseUpdateList();
            branches.Add((elifGuards, elifUpdates));
        }

        List<CifUpdateAst> elseUpdates = null;
        if (Match(CifTokenKind.KwElse))
        {
            elseUpdates = ParseUpdateList();
        }

        Expect(CifTokenKind.KwEnd, "'end'");
        return new CifIfUpdateAst(branches, elseUpdates, startSpan);
    }

    private List<CifUpdateAst> ParseUpdateList()
    {
        var list = new List<CifUpdateAst>();
        do
        {
            list.Add(ParseUpdate());
        } while (Match(CifTokenKind.Comma));
        return list;
    }

    private CifTypeAst ParseType()
    {
        var tok = Current;
        switch (tok.Kind)
        {
            case CifTokenKind.KwBool:
                Advance();
                return new CifBoolTypeAst(tok.Span);

            case CifTokenKind.KwInt:
                Advance();
                if (Match(CifTokenKind.LBracket))
                {
                    var lower = ParseExpression();
                    Expect(CifTokenKind.DotDot, "'..'");
                    var upper = ParseExpression();
                    Expect(CifTokenKind.RBracket, "']'");
                    return new CifIntTypeAst(lower, upper, tok.Span);
                }
                return new CifIntTypeAst(null, null, tok.Span);

            case CifTokenKind.KwReal:
            case CifTokenKind.KwString:
            case CifTokenKind.KwList:
            case CifTokenKind.KwSet:
            case CifTokenKind.KwDict:
            case CifTokenKind.KwTuple:
            case CifTokenKind.KwFunc:
            case CifTokenKind.KwVoid:
            case CifTokenKind.KwDist:
                throw Unsupported($"type '{tok.Text}'", tok.Span);

            case CifTokenKind.Identifier:
            case CifTokenKind.Caret:
                var nameRef = ParseNameRef();
                return new CifNamedTypeAst(nameRef, tok.Span);

            default:
                throw ParseError($"Expected type, found '{tok.Text}'.", tok.Span);
        }
    }

    private CifNameRefAst ParseNameRef()
    {
        var startSpan = Current.Span;
        bool isAbsolute = Match(CifTokenKind.Caret);
        var parts = new List<string>(2);
        var first = Expect(CifTokenKind.Identifier, "identifier");
        parts.Add(first.Text);
        while (Match(CifTokenKind.Dot))
        {
            var next = Expect(CifTokenKind.Identifier, "identifier after '.'");
            parts.Add(next.Text);
        }
        return new CifNameRefAst(isAbsolute, parts, startSpan);
    }

    private List<CifExprAst> ParseExpressionList()
    {
        var list = new List<CifExprAst>();
        do
        {
            list.Add(ParseExpression());
        } while (Match(CifTokenKind.Comma));
        return list;
    }

    private CifExprAst ParseExpression() => ParseEquiv();

    private CifExprAst ParseEquiv()
    {
        var left = ParseImplies();
        while (Current.Kind == CifTokenKind.Equivalent)
        {
            var opTok = Advance();
            var right = ParseImplies();
            left = new CifBinaryExprAst(CifBinaryOperator.Equivalent, left, right, opTok.Span);
        }
        return left;
    }

    private CifExprAst ParseImplies()
    {
        var left = ParseOr();
        while (Current.Kind == CifTokenKind.Implies)
        {
            var opTok = Advance();
            var right = ParseOr();
            left = new CifBinaryExprAst(CifBinaryOperator.Implies, left, right, opTok.Span);
        }
        return left;
    }

    private CifExprAst ParseOr()
    {
        var left = ParseAnd();
        while (Current.Kind == CifTokenKind.KwOr)
        {
            var opTok = Advance();
            var right = ParseAnd();
            left = new CifBinaryExprAst(CifBinaryOperator.Or, left, right, opTok.Span);
        }
        return left;
    }

    private CifExprAst ParseAnd()
    {
        var left = ParseCompare();
        while (Current.Kind == CifTokenKind.KwAnd)
        {
            var opTok = Advance();
            var right = ParseCompare();
            left = new CifBinaryExprAst(CifBinaryOperator.And, left, right, opTok.Span);
        }
        return left;
    }

    private CifExprAst ParseCompare()
    {
        var left = ParseAdd();
        while (true)
        {
            CifBinaryOperator op;
            switch (Current.Kind)
            {
                case CifTokenKind.Equal: op = CifBinaryOperator.Equal; break;
                case CifTokenKind.NotEqual: op = CifBinaryOperator.NotEqual; break;
                case CifTokenKind.Less: op = CifBinaryOperator.Less; break;
                case CifTokenKind.LessEqual: op = CifBinaryOperator.LessEqual; break;
                case CifTokenKind.Greater: op = CifBinaryOperator.Greater; break;
                case CifTokenKind.GreaterEqual: op = CifBinaryOperator.GreaterEqual; break;
                case CifTokenKind.KwSub:
                    throw Unsupported("sub", Current.Span);
                case CifTokenKind.KwIn:
                    throw Unsupported("in", Current.Span);
                default:
                    return left;
            }
            var opTok = Advance();
            var right = ParseAdd();
            left = new CifBinaryExprAst(op, left, right, opTok.Span);
        }
    }

    private CifExprAst ParseAdd()
    {
        var left = ParseMul();
        while (Current.Kind == CifTokenKind.Plus || Current.Kind == CifTokenKind.Minus)
        {
            var opTok = Advance();
            var op = opTok.Kind == CifTokenKind.Plus ? CifBinaryOperator.Add : CifBinaryOperator.Subtract;
            var right = ParseMul();
            left = new CifBinaryExprAst(op, left, right, opTok.Span);
        }
        return left;
    }

    private CifExprAst ParseMul()
    {
        var left = ParseUnary();
        while (true)
        {
            if (Current.Kind == CifTokenKind.Slash)
                throw Unsupported("real division '/'", Current.Span);

            CifBinaryOperator op;
            switch (Current.Kind)
            {
                case CifTokenKind.Star: op = CifBinaryOperator.Multiply; break;
                case CifTokenKind.KwDiv: op = CifBinaryOperator.Div; break;
                case CifTokenKind.KwMod: op = CifBinaryOperator.Mod; break;
                default:
                    return left;
            }
            var opTok = Advance();
            var right = ParseUnary();
            left = new CifBinaryExprAst(op, left, right, opTok.Span);
        }
    }

    private CifExprAst ParseUnary()
    {
        var tok = Current;
        if (tok.Kind == CifTokenKind.KwNot)
        {
            Advance();
            return new CifUnaryExprAst(CifAstUnaryOp.Not, ParseUnary(), tok.Span);
        }
        if (tok.Kind == CifTokenKind.Minus)
        {
            Advance();
            return new CifUnaryExprAst(CifAstUnaryOp.Negate, ParseUnary(), tok.Span);
        }
        if (tok.Kind == CifTokenKind.Plus)
        {
            Advance();
            return new CifUnaryExprAst(CifAstUnaryOp.Plus, ParseUnary(), tok.Span);
        }
        return ParsePostfix();
    }

    private CifExprAst ParsePostfix()
    {
        var expr = ParsePrimary();
        if (Current.Kind == CifTokenKind.LBracket)
            throw Unsupported("indexing/slicing", Current.Span);
        if (Current.Kind == CifTokenKind.LParen)
            throw Unsupported("function call", Current.Span);
        return expr;
    }

    private CifExprAst ParsePrimary()
    {
        var tok = Current;
        switch (tok.Kind)
        {
            case CifTokenKind.KwTrue:
                Advance();
                return new CifBoolLitAst(true, tok.Span);

            case CifTokenKind.KwFalse:
                Advance();
                return new CifBoolLitAst(false, tok.Span);

            case CifTokenKind.IntLiteral:
                Advance();
                return new CifIntLitAst(tok.IntValue, tok.Span);

            case CifTokenKind.StringLiteral:
                throw Unsupported("string literal", tok.Span);
            case CifTokenKind.LBracket:
                throw Unsupported("list literal", tok.Span);
            case CifTokenKind.LBrace:
                throw Unsupported("set/dict literal", tok.Span);
            case CifTokenKind.KwNow:
                throw Unsupported("now", tok.Span);
            case CifTokenKind.KwTime:
                throw Unsupported("time", tok.Span);
            case CifTokenKind.KwSelf:
                throw Unsupported("self", tok.Span);
            case CifTokenKind.KwDer:
                throw Unsupported("der", tok.Span);
            case CifTokenKind.KwTau:
                throw Unsupported("tau", tok.Span);

            case CifTokenKind.LParen:
            {
                Advance();
                var inner = ParseExpression();
                if (Current.Kind == CifTokenKind.Comma)
                    throw Unsupported("tuple literal", Current.Span);
                Expect(CifTokenKind.RParen, "')'");
                return inner;
            }

            case CifTokenKind.KwIf:
                return ParseIfExpression();

            case CifTokenKind.KwSwitch:
                return ParseSwitchExpression();

            case CifTokenKind.Identifier:
            {
                if (Peek(1).Kind == CifTokenKind.LParen)
                {
                    if (tok.Text == "min" || tok.Text == "max")
                    {
                        Advance();
                        Advance(); // '('
                        var args = Current.Kind == CifTokenKind.RParen
                            ? new List<CifExprAst>()
                            : ParseExpressionList();
                        Expect(CifTokenKind.RParen, "')'");
                        if (args.Count != 2)
                            throw ParseError($"'{tok.Text}' requires exactly 2 arguments, got {args.Count}.", tok.Span);
                        var op = tok.Text == "min" ? CifBinaryOperator.Min : CifBinaryOperator.Max;
                        return new CifBinaryExprAst(op, args[0], args[1], tok.Span);
                    }
                    if (tok.Text == "abs")
                    {
                        Advance();
                        Advance(); // '('
                        var args = Current.Kind == CifTokenKind.RParen
                            ? new List<CifExprAst>()
                            : ParseExpressionList();
                        Expect(CifTokenKind.RParen, "')'");
                        if (args.Count != 1)
                            throw ParseError($"'abs' requires exactly 1 argument, got {args.Count}.", tok.Span);
                        return new CifUnaryExprAst(CifAstUnaryOp.Abs, args[0], tok.Span);
                    }
                    throw Unsupported($"function '{tok.Text}'", tok.Span);
                }

                var nameRef = ParseNameRef();
                if (Current.Kind == CifTokenKind.LParen)
                    throw Unsupported($"function '{nameRef}'", Current.Span);
                return nameRef;
            }

            case CifTokenKind.Caret:
            {
                var nameRef = ParseNameRef();
                if (Current.Kind == CifTokenKind.LParen)
                    throw Unsupported($"function '{nameRef}'", Current.Span);
                return nameRef;
            }

            default:
                throw ParseError($"Unexpected token '{tok.Text}' ({tok.Kind}) in expression.", tok.Span);
        }
    }

    private CifIfExprAst ParseIfExpression()
    {
        var startSpan = Advance().Span; // if
        var branches = new List<(List<CifExprAst> Guards, CifExprAst Value)>();

        var guards = ParseExpressionList();
        Expect(CifTokenKind.Colon, "':'");
        var val = ParseExpression();
        branches.Add((guards, val));

        while (Match(CifTokenKind.KwElif))
        {
            var elifGuards = ParseExpressionList();
            Expect(CifTokenKind.Colon, "':'");
            var elifVal = ParseExpression();
            branches.Add((elifGuards, elifVal));
        }

        Expect(CifTokenKind.KwElse, "'else'");
        var elseVal = ParseExpression();
        Expect(CifTokenKind.KwEnd, "'end'");
        return new CifIfExprAst(branches, elseVal, startSpan);
    }

    private CifSwitchExprAst ParseSwitchExpression()
    {
        var startSpan = Advance().Span; // switch
        var control = ParseExpression();
        Expect(CifTokenKind.Colon, "':'");

        var cases = new List<(CifExprAst Key, CifExprAst Value, CifSourceSpan Span)>();
        while (Current.Kind == CifTokenKind.KwCase)
        {
            var caseSpan = Advance().Span;
            var key = ParseExpression();
            Expect(CifTokenKind.Colon, "':'");
            var val = ParseExpression();
            cases.Add((key, val, caseSpan));
        }

        CifExprAst elseVal = null;
        if (Match(CifTokenKind.KwElse))
        {
            elseVal = ParseExpression();
        }

        Expect(CifTokenKind.KwEnd, "'end'");
        if (cases.Count == 0 && elseVal == null)
            throw ParseError("Empty 'switch' expression.", startSpan);

        return new CifSwitchExprAst(control, cases, elseVal, startSpan);
    }
}
