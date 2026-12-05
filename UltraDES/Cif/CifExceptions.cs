using System;

namespace UltraDES.Cif;

/// <summary>
/// Exception thrown when lexing, parsing, or elaborating a CIF source fails due to a syntax error,
/// semantic error (such as an unresolved identifier, type mismatch, or duplicate declaration), or a missing imported file.
/// </summary>
/// <remarks>
/// The 1-based source location (<see cref="FileName"/>, <see cref="Line"/>, and <see cref="Column"/>) is prepended to
/// <see cref="Exception.Message"/> in the form <c>"{FileName}:{Line}:{Column}: {message}"</c>.
/// </remarks>
public sealed class CifParseException : FormatException
{
    /// <summary>
    /// Gets the name or path of the CIF source file where the error occurred, or <c>"&lt;unknown&gt;"</c>
    /// if no file name was supplied.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// Gets the 1-based line number in <see cref="FileName"/> where the error occurred.
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Gets the 1-based column number on <see cref="Line"/> where the error occurred.
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifParseException"/> class with a diagnostic message and source location.
    /// </summary>
    /// <param name="message">The human-readable error description appended after the location prefix; may be <c>null</c>.</param>
    /// <param name="fileName">
    /// The CIF file name or virtual source identifier; if <c>null</c>, <see cref="FileName"/> is set to <c>"&lt;unknown&gt;"</c>.
    /// </param>
    /// <param name="line">The 1-based line number where the error occurred.</param>
    /// <param name="column">The 1-based column number where the error occurred.</param>
    public CifParseException(string message, string fileName, int line, int column)
        : base($"{fileName}:{line}:{column}: {message}")
    {
        FileName = fileName ?? "<unknown>";
        Line = line;
        Column = column;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifParseException"/> class with a diagnostic message,
    /// source location, and inner exception.
    /// </summary>
    /// <param name="message">The human-readable error description appended after the location prefix; may be <c>null</c>.</param>
    /// <param name="fileName">
    /// The CIF file name or virtual source identifier; if <c>null</c>, <see cref="FileName"/> is set to <c>"&lt;unknown&gt;"</c>.
    /// </param>
    /// <param name="line">The 1-based line number where the error occurred.</param>
    /// <param name="column">The 1-based column number where the error occurred.</param>
    /// <param name="innerException">The underlying exception that caused this error, or <c>null</c> if none.</param>
    public CifParseException(string message, string fileName, int line, int column, Exception innerException)
        : base($"{fileName}:{line}:{column}: {message}", innerException)
    {
        FileName = fileName ?? "<unknown>";
        Line = line;
        Column = column;
    }
}

/// <summary>
/// Exception thrown when a CIF source file or expression uses a language construct outside the supported finite-domain subset
/// (for example, continuous variables, channels, unbounded integers, annotations, or division by a non-constant divisor).
/// </summary>
/// <remarks>
/// <see cref="Exception.Message"/> is formatted as <c>"Unsupported CIF construct '{construct}' at {fileName}:{line}"</c>,
/// while <see cref="Column"/> additionally records the 1-based column number.
/// </remarks>
public sealed class CifUnsupportedException : NotSupportedException
{
    /// <summary>
    /// Gets the name or description of the unsupported CIF construct (empty string if <c>null</c> was supplied).
    /// </summary>
    public string Construct { get; }

    /// <summary>
    /// Gets the name or path of the CIF source file where the unsupported construct appeared, or <c>"&lt;unknown&gt;"</c>
    /// if no file name was supplied.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// Gets the 1-based line number in <see cref="FileName"/> where the unsupported construct appeared.
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Gets the 1-based column number on <see cref="Line"/> where the unsupported construct appeared.
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifUnsupportedException"/> class for an unsupported CIF construct
    /// at the specified source location.
    /// </summary>
    /// <param name="construct">
    /// The name or description of the unsupported construct; if <c>null</c>, <see cref="Construct"/> is set to <see cref="string.Empty"/>.
    /// </param>
    /// <param name="fileName">
    /// The CIF file name or virtual source identifier; if <c>null</c>, <see cref="FileName"/> is set to <c>"&lt;unknown&gt;"</c>.
    /// </param>
    /// <param name="line">The 1-based line number where the construct appeared.</param>
    /// <param name="column">The 1-based column number where the construct appeared. Defaults to <c>1</c>.</param>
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
/// Exception thrown when evaluating a <see cref="CifExpression"/> against a variable valuation fails at runtime
/// (for example, due to division or modulo by zero, signed 32-bit integer overflow, or an unrecognized operator).
/// </summary>
public sealed class CifEvaluationException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CifEvaluationException"/> class with a diagnostic message.
    /// </summary>
    /// <param name="message">The error description; may be <c>null</c>.</param>
    public CifEvaluationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CifEvaluationException"/> class with a diagnostic message
    /// and an inner exception.
    /// </summary>
    /// <param name="message">The error description; may be <c>null</c>.</param>
    /// <param name="innerException">
    /// The underlying exception (such as <see cref="OverflowException"/>) that caused the evaluation failure, or <c>null</c> if none.
    /// </param>
    public CifEvaluationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
