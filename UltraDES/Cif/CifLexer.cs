using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UltraDES.Cif;

internal enum CifTokenKind
{
    Eof,
    Identifier,
    IntLiteral,
    StringLiteral,

    // Supported keywords
    KwImport,
    KwGroup,
    KwDef,
    KwEnd,
    KwPlant,
    KwRequirement,
    KwSupervisor,
    KwAutomaton,
    KwEvent,
    KwControllable,
    KwUncontrollable,
    KwConst,
    KwAlg,
    KwDisc,
    KwType,
    KwEnum,
    KwBool,
    KwInt,
    KwAlphabet,
    KwMonitor,
    KwLocation,
    KwInitial,
    KwMarked,
    KwInvariant,
    KwNeeds,
    KwDisables,
    KwEdge,
    KwWhen,
    KwDo,
    KwGoto,
    KwIn,
    KwAny,
    KwTrue,
    KwFalse,
    KwNot,
    KwAnd,
    KwOr,
    KwDiv,
    KwMod,
    KwIf,
    KwElif,
    KwElse,
    KwSwitch,
    KwCase,

    // Unsupported CIF keywords (recognized to emit clear CifUnsupportedException)
    KwTau,
    KwCont,
    KwInput,
    KwDer,
    KwUrgent,
    KwNow,
    KwReal,
    KwString,
    KwList,
    KwSet,
    KwDict,
    KwTuple,
    KwFunc,
    KwVoid,
    KwDist,
    KwSub,
    KwSvgFile,
    KwSvgOut,
    KwSvgIn,
    KwSvgCopy,
    KwSvgMove,
    KwPrint,
    KwPrintFile,
    KwEquation,
    KwSelf,
    KwTime,

    // Punctuation & operators
    Colon,
    Semicolon,
    Comma,
    Dot,
    DotDot,
    LParen,
    RParen,
    LBrace,
    RBrace,
    LBracket,
    RBracket,
    Assign,       // :=
    Implies,      // =>
    Equivalent,   // <=>
    Equal,        // =
    NotEqual,     // !=
    Less,         // <
    LessEqual,    // <=
    Greater,      // >
    GreaterEqual, // >=
    Plus,         // +
    Minus,        // -
    Star,         // *
    Slash,        // /
    Bang,         // !
    Question,     // ?
    At,           // @
    Caret         // ^
}

internal readonly struct CifToken
{
    public CifTokenKind Kind { get; }
    public string Text { get; }
    public long IntValue { get; }
    public CifSourceSpan Span { get; }

    public CifToken(CifTokenKind kind, string text, CifSourceSpan span, long intValue = 0)
    {
        Kind = kind;
        Text = text;
        Span = span;
        IntValue = intValue;
    }

    public override string ToString() => $"{Kind}('{Text}') at {Span.FileName}:{Span.Line}:{Span.Column}";
}

internal sealed class CifLexer
{
    private static readonly Dictionary<string, CifTokenKind> Keywords = new Dictionary<string, CifTokenKind>(StringComparer.Ordinal)
    {
        ["import"] = CifTokenKind.KwImport,
        ["group"] = CifTokenKind.KwGroup,
        ["def"] = CifTokenKind.KwDef,
        ["end"] = CifTokenKind.KwEnd,
        ["plant"] = CifTokenKind.KwPlant,
        ["requirement"] = CifTokenKind.KwRequirement,
        ["supervisor"] = CifTokenKind.KwSupervisor,
        ["automaton"] = CifTokenKind.KwAutomaton,
        ["event"] = CifTokenKind.KwEvent,
        ["controllable"] = CifTokenKind.KwControllable,
        ["uncontrollable"] = CifTokenKind.KwUncontrollable,
        ["const"] = CifTokenKind.KwConst,
        ["alg"] = CifTokenKind.KwAlg,
        ["disc"] = CifTokenKind.KwDisc,
        ["type"] = CifTokenKind.KwType,
        ["enum"] = CifTokenKind.KwEnum,
        ["bool"] = CifTokenKind.KwBool,
        ["int"] = CifTokenKind.KwInt,
        ["alphabet"] = CifTokenKind.KwAlphabet,
        ["monitor"] = CifTokenKind.KwMonitor,
        ["location"] = CifTokenKind.KwLocation,
        ["initial"] = CifTokenKind.KwInitial,
        ["marked"] = CifTokenKind.KwMarked,
        ["invariant"] = CifTokenKind.KwInvariant,
        ["needs"] = CifTokenKind.KwNeeds,
        ["disables"] = CifTokenKind.KwDisables,
        ["edge"] = CifTokenKind.KwEdge,
        ["when"] = CifTokenKind.KwWhen,
        ["do"] = CifTokenKind.KwDo,
        ["goto"] = CifTokenKind.KwGoto,
        ["in"] = CifTokenKind.KwIn,
        ["any"] = CifTokenKind.KwAny,
        ["true"] = CifTokenKind.KwTrue,
        ["false"] = CifTokenKind.KwFalse,
        ["not"] = CifTokenKind.KwNot,
        ["and"] = CifTokenKind.KwAnd,
        ["or"] = CifTokenKind.KwOr,
        ["div"] = CifTokenKind.KwDiv,
        ["mod"] = CifTokenKind.KwMod,
        ["if"] = CifTokenKind.KwIf,
        ["elif"] = CifTokenKind.KwElif,
        ["else"] = CifTokenKind.KwElse,
        ["switch"] = CifTokenKind.KwSwitch,
        ["case"] = CifTokenKind.KwCase,

        // Unsupported CIF constructs
        ["tau"] = CifTokenKind.KwTau,
        ["cont"] = CifTokenKind.KwCont,
        ["input"] = CifTokenKind.KwInput,
        ["der"] = CifTokenKind.KwDer,
        ["urgent"] = CifTokenKind.KwUrgent,
        ["now"] = CifTokenKind.KwNow,
        ["real"] = CifTokenKind.KwReal,
        ["string"] = CifTokenKind.KwString,
        ["list"] = CifTokenKind.KwList,
        ["set"] = CifTokenKind.KwSet,
        ["dict"] = CifTokenKind.KwDict,
        ["tuple"] = CifTokenKind.KwTuple,
        ["func"] = CifTokenKind.KwFunc,
        ["void"] = CifTokenKind.KwVoid,
        ["dist"] = CifTokenKind.KwDist,
        ["sub"] = CifTokenKind.KwSub,
        ["svgfile"] = CifTokenKind.KwSvgFile,
        ["svgout"] = CifTokenKind.KwSvgOut,
        ["svgin"] = CifTokenKind.KwSvgIn,
        ["svgcopy"] = CifTokenKind.KwSvgCopy,
        ["svgmove"] = CifTokenKind.KwSvgMove,
        ["print"] = CifTokenKind.KwPrint,
        ["printfile"] = CifTokenKind.KwPrintFile,
        ["equation"] = CifTokenKind.KwEquation,
        ["self"] = CifTokenKind.KwSelf,
        ["time"] = CifTokenKind.KwTime
    };

    private readonly string _source;
    private readonly string _fileName;
    private int _pos;
    private int _line = 1;
    private int _col = 1;

    private CifLexer(string source, string fileName)
    {
        _source = source ?? string.Empty;
        _fileName = fileName ?? "<string>";
        if (_source.Length > 0 && _source[0] == '\uFEFF')
            _pos = 1;
    }

    public static List<CifToken> Tokenize(string source, string fileName)
    {
        var lexer = new CifLexer(source, fileName);
        return lexer.ScanAll();
    }

    private List<CifToken> ScanAll()
    {
        var tokens = new List<CifToken>(Math.Max(16, _source.Length / 6));
        while (true)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _source.Length)
            {
                tokens.Add(new CifToken(CifTokenKind.Eof, string.Empty, CurrentSpan()));
                return tokens;
            }

            tokens.Add(ScanToken());
        }
    }

    private CifSourceSpan CurrentSpan() => new CifSourceSpan(_fileName, _line, _col);

    private char Peek(int offset = 0)
    {
        int idx = _pos + offset;
        return idx < _source.Length ? _source[idx] : '\0';
    }

    private char Advance()
    {
        char c = _source[_pos++];
        if (c == '\r')
        {
            if (_pos < _source.Length && _source[_pos] == '\n')
                _pos++;
            _line++;
            _col = 1;
        }
        else if (c == '\n')
        {
            _line++;
            _col = 1;
        }
        else
        {
            _col++;
        }
        return c;
    }

    private void SkipWhitespaceAndComments()
    {
        while (_pos < _source.Length)
        {
            char c = _source[_pos];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f')
            {
                Advance();
            }
            else if (c == '/' && Peek(1) == '/')
            {
                Advance();
                Advance();
                while (_pos < _source.Length && _source[_pos] != '\n' && _source[_pos] != '\r')
                    Advance();
            }
            else if (c == '/' && Peek(1) == '*')
            {
                var startSpan = CurrentSpan();
                Advance();
                Advance();
                bool closed = false;
                while (_pos < _source.Length)
                {
                    if (_source[_pos] == '*' && Peek(1) == '/')
                    {
                        Advance();
                        Advance();
                        closed = true;
                        break;
                    }
                    Advance();
                }
                if (!closed)
                    throw new CifParseException("Unterminated block comment.", startSpan.FileName, startSpan.Line, startSpan.Column);
            }
            else
            {
                break;
            }
        }
    }

    private CifToken ScanToken()
    {
        var span = CurrentSpan();
        char c = _source[_pos];

        // Identifiers & keywords
        if (IsIdentStart(c))
        {
            int start = _pos;
            Advance();
            while (_pos < _source.Length && IsIdentPart(_source[_pos]))
                Advance();
            string text = _source.Substring(start, _pos - start);
            if (Keywords.TryGetValue(text, out var kw))
                return new CifToken(kw, text, span);
            return new CifToken(CifTokenKind.Identifier, text, span);
        }

        // Escaped identifier ($keyword)
        if (c == '$')
        {
            Advance();
            if (_pos >= _source.Length || !IsIdentStart(_source[_pos]))
                throw new CifParseException("Expected identifier after '$'.", span.FileName, span.Line, span.Column);
            int start = _pos;
            Advance();
            while (_pos < _source.Length && IsIdentPart(_source[_pos]))
                Advance();
            string text = _source.Substring(start, _pos - start);
            return new CifToken(CifTokenKind.Identifier, text, span);
        }

        // Integer (and detect unsupported real literals)
        if (c >= '0' && c <= '9')
        {
            int start = _pos;
            while (_pos < _source.Length && _source[_pos] >= '0' && _source[_pos] <= '9')
                Advance();

            // Check for real literal: digits '.' digits or digits [eE][+-]?digits
            // Note: digits '..' is an integer followed by the range operator '..'
            if (_pos < _source.Length)
            {
                char next = _source[_pos];
                if (next == '.' && Peek(1) >= '0' && Peek(1) <= '9')
                    throw new CifUnsupportedException("real literal", span.FileName, span.Line, span.Column);
                if ((next == 'e' || next == 'E') &&
                    ((Peek(1) >= '0' && Peek(1) <= '9') ||
                     ((Peek(1) == '+' || Peek(1) == '-') && Peek(2) >= '0' && Peek(2) <= '9')))
                    throw new CifUnsupportedException("real literal", span.FileName, span.Line, span.Column);
            }

            string text = _source.Substring(start, _pos - start);
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long val) || val > (long)int.MaxValue + 1L)
                throw new CifParseException($"Integer literal '{text}' is out of 32-bit range.", span.FileName, span.Line, span.Column);

            return new CifToken(CifTokenKind.IntLiteral, text, span, val);
        }

        // String literal
        if (c == '"')
            return ScanString(span);

        // Multi-character and single-character operators/punctuation
        switch (c)
        {
            case '<':
                if (Peek(1) == '=' && Peek(2) == '>')
                {
                    Advance(); Advance(); Advance();
                    return new CifToken(CifTokenKind.Equivalent, "<=>", span);
                }
                if (Peek(1) == '=')
                {
                    Advance(); Advance();
                    return new CifToken(CifTokenKind.LessEqual, "<=", span);
                }
                Advance();
                return new CifToken(CifTokenKind.Less, "<", span);

            case '=':
                if (Peek(1) == '>')
                {
                    Advance(); Advance();
                    return new CifToken(CifTokenKind.Implies, "=>", span);
                }
                Advance();
                return new CifToken(CifTokenKind.Equal, "=", span);

            case '!':
                if (Peek(1) == '=')
                {
                    Advance(); Advance();
                    return new CifToken(CifTokenKind.NotEqual, "!=", span);
                }
                Advance();
                return new CifToken(CifTokenKind.Bang, "!", span);

            case '>':
                if (Peek(1) == '=')
                {
                    Advance(); Advance();
                    return new CifToken(CifTokenKind.GreaterEqual, ">=", span);
                }
                Advance();
                return new CifToken(CifTokenKind.Greater, ">", span);

            case ':':
                if (Peek(1) == '=')
                {
                    Advance(); Advance();
                    return new CifToken(CifTokenKind.Assign, ":=", span);
                }
                Advance();
                return new CifToken(CifTokenKind.Colon, ":", span);

            case '.':
                if (Peek(1) == '.')
                {
                    Advance(); Advance();
                    return new CifToken(CifTokenKind.DotDot, "..", span);
                }
                Advance();
                return new CifToken(CifTokenKind.Dot, ".", span);

            case ';': Advance(); return new CifToken(CifTokenKind.Semicolon, ";", span);
            case ',': Advance(); return new CifToken(CifTokenKind.Comma, ",", span);
            case '(': Advance(); return new CifToken(CifTokenKind.LParen, "(", span);
            case ')': Advance(); return new CifToken(CifTokenKind.RParen, ")", span);
            case '{': Advance(); return new CifToken(CifTokenKind.LBrace, "{", span);
            case '}': Advance(); return new CifToken(CifTokenKind.RBrace, "}", span);
            case '[': Advance(); return new CifToken(CifTokenKind.LBracket, "[", span);
            case ']': Advance(); return new CifToken(CifTokenKind.RBracket, "]", span);
            case '+': Advance(); return new CifToken(CifTokenKind.Plus, "+", span);
            case '-': Advance(); return new CifToken(CifTokenKind.Minus, "-", span);
            case '*': Advance(); return new CifToken(CifTokenKind.Star, "*", span);
            case '/': Advance(); return new CifToken(CifTokenKind.Slash, "/", span);
            case '?': Advance(); return new CifToken(CifTokenKind.Question, "?", span);
            case '@': Advance(); return new CifToken(CifTokenKind.At, "@", span);
            case '^': Advance(); return new CifToken(CifTokenKind.Caret, "^", span);

            default:
                throw new CifParseException($"Unexpected character '{c}'.", span.FileName, span.Line, span.Column);
        }
    }

    private CifToken ScanString(CifSourceSpan span)
    {
        Advance(); // opening '"'
        var sb = new StringBuilder();
        while (_pos < _source.Length)
        {
            char c = _source[_pos];
            if (c == '"')
            {
                Advance();
                return new CifToken(CifTokenKind.StringLiteral, sb.ToString(), span);
            }
            if (c == '\r' || c == '\n')
                throw new CifParseException("Unterminated string literal.", span.FileName, span.Line, span.Column);
            if (c == '\\')
            {
                Advance();
                if (_pos >= _source.Length)
                    throw new CifParseException("Unterminated escape sequence in string literal.", span.FileName, span.Line, span.Column);
                char esc = Advance();
                switch (esc)
                {
                    case '\\': sb.Append('\\'); break;
                    case '"': sb.Append('"'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    default:
                        throw new CifParseException($"Invalid escape sequence '\\{esc}' in string literal.", span.FileName, span.Line, span.Column);
                }
            }
            else
            {
                sb.Append(Advance());
            }
        }
        throw new CifParseException("Unterminated string literal.", span.FileName, span.Line, span.Column);
    }

    private static bool IsIdentStart(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';

    private static bool IsIdentPart(char c) =>
        IsIdentStart(c) || (c >= '0' && c <= '9');
}
