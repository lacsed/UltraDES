using System;

namespace UltraDES.Cif;

/// <summary>
/// Exception thrown when a CIF source file contains a syntax or semantic error.
/// </summary>
public sealed class CifParseException : FormatException
{
    /// <summary>
    /// Gets the name of the CIF file where the error occurred.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// Gets the 1-based line number where the error occurred.
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Gets the 1-based column number where the error occurred.
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifParseException"/> class.
    /// </summary>
    /// <param name="message">The error description.</param>
    /// <param name="fileName">The CIF file name.</param>
    /// <param name="line">The 1-based line number.</param>
    /// <param name="column">The 1-based column number.</param>
    public CifParseException(string message, string fileName, int line, int column)
        : base($"{fileName}:{line}:{column}: {message}")
    {
        FileName = fileName ?? "<unknown>";
        Line = line;
        Column = column;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifParseException"/> class with an inner exception.
    /// </summary>
    /// <param name="message">The error description.</param>
    /// <param name="fileName">The CIF file name.</param>
    /// <param name="line">The 1-based line number.</param>
    /// <param name="column">The 1-based column number.</param>
    /// <param name="innerException">The underlying exception.</param>
    public CifParseException(string message, string fileName, int line, int column, Exception innerException)
        : base($"{fileName}:{line}:{column}: {message}", innerException)
    {
        FileName = fileName ?? "<unknown>";
        Line = line;
        Column = column;
    }
}

/// <summary>
/// Exception thrown when a CIF source file uses a language construct outside the supported finite-domain subset.
/// </summary>
public sealed class CifUnsupportedException : NotSupportedException
{
    /// <summary>
    /// Gets the name of the unsupported CIF construct.
    /// </summary>
    public string Construct { get; }

    /// <summary>
    /// Gets the name of the CIF file where the construct appeared.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// Gets the 1-based line number where the construct appeared.
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Gets the 1-based column number where the construct appeared.
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifUnsupportedException"/> class.
    /// </summary>
    /// <param name="construct">The name of the unsupported construct.</param>
    /// <param name="fileName">The CIF file name.</param>
    /// <param name="line">The 1-based line number.</param>
    /// <param name="column">The 1-based column number.</param>
    public CifUnsupportedException(string construct, string fileName, int line, int column = 1)
        : base($"Unsupported CIF construct '{construct}' at {fileName}:{line}")
    {
        Construct = construct ?? string.Empty;
        FileName = fileName ?? "<unknown>";
        Line = line;
        Column = column;
    }
}

/// <summary>
/// Exception thrown when evaluating a <see cref="CifExpression"/> fails at runtime
/// (for example, due to division by zero or integer overflow).
/// </summary>
public sealed class CifEvaluationException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CifEvaluationException"/> class.
    /// </summary>
    /// <param name="message">The error description.</param>
    public CifEvaluationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifEvaluationException"/> class with an inner exception.
    /// </summary>
    /// <param name="message">The error description.</param>
    /// <param name="innerException">The underlying exception.</param>
    public CifEvaluationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
