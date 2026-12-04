using System;

namespace UltraDES.Cif;

/// <summary>
/// Entry point for parsing and elaborating Eclipse ESCET CIF models into flat finite-domain <see cref="CifModel"/> instances.
/// </summary>
public static class CifImporter
{
    /// <summary>
    /// Parses and elaborates a CIF specification from a file on disk, resolving <c>import</c> statements
    /// relative to the importing file's directory.
    /// </summary>
    /// <param name="path">Path to the root CIF file.</param>
    /// <returns>The elaborated, immutable <see cref="CifModel"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <c>null</c>.</exception>
    /// <exception cref="System.IO.FileNotFoundException">The specified file does not exist.</exception>
    /// <exception cref="CifParseException">The CIF specification contains a syntax or semantic error.</exception>
    /// <exception cref="CifUnsupportedException">The CIF specification uses a construct outside the supported subset.</exception>
    public static CifModel FromFile(string path) =>
        CifElaborator.ElaborateFromFile(path);

    /// <summary>
    /// Parses and elaborates a CIF specification from an in-memory string.
    /// </summary>
    /// <param name="text">The CIF source text.</param>
    /// <param name="fileName">Optional virtual file name used in error diagnostics and invariant source locations.</param>
    /// <param name="importResolver">
    /// Optional callback that maps an imported file path to its CIF source text (returning <c>null</c> if not found).
    /// </param>
    /// <returns>The elaborated, immutable <see cref="CifModel"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    /// <exception cref="CifParseException">The CIF specification contains a syntax or semantic error.</exception>
    /// <exception cref="CifUnsupportedException">The CIF specification uses a construct outside the supported subset.</exception>
    public static CifModel FromString(string text, string fileName = "<string>", Func<string, string> importResolver = null) =>
        CifElaborator.ElaborateFromString(text, fileName, importResolver);
}
