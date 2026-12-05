using System;

namespace UltraDES.Cif;

/// <summary>
/// Entry point for parsing and elaborating Eclipse ESCET CIF specifications into flat, finite-domain
/// <see cref="CifModel"/> instances suitable for symbolic (<see cref="CifSynthesis"/>) or explicit
/// (<see cref="CifExplicit"/>) supervisory control.
/// </summary>
/// <remarks>
/// <para>
/// Supports the finite-domain discrete-event subset of Eclipse ESCET CIF (version 0.9): top-level <c>import</c>
/// directives, <c>group</c> and <c>group def</c> declarations and instantiations, <c>plant</c>, <c>requirement</c>,
/// and <c>supervisor</c> automata and automaton definitions, <c>controllable</c> and <c>uncontrollable</c> events,
/// <c>const</c>, <c>alg</c>, <c>type</c>, and <c>enum</c> declarations, finite-domain discrete variables (<c>bool</c>,
/// ranged <c>int[lo..hi]</c>, and <c>enum</c>), locations with <c>initial</c>, <c>marked</c>, and guarded/updating
/// <c>edge</c> clauses, explicit <c>alphabet</c> and <c>monitor</c> declarations, component-level <c>initial</c> and
/// <c>marked</c> predicates, and state or state-event exclusion invariants (<c>needs</c> and <c>disables</c>).
/// </para>
/// <para>
/// Constructs outside this finite-domain subset (such as <c>cont</c>, <c>input</c>, <c>func</c>, <c>equation</c>,
/// <c>urgent</c>, annotations, SVG/print I/O, channels, unbounded integers, and real/string/collection types) cause
/// <see cref="CifUnsupportedException"/> to be thrown.
/// </para>
/// <para>
/// References:
/// D. A. van Beek, W. J. Fokkink, D. Hendriks and A. Hofkamp, "CIF 3: Model-Based Engineering of Supervisory Controllers",
/// TACAS 2014, LNCS 8413, 575-580. doi:10.1007/978-3-642-54862-8_48;
/// W. J. Fokkink, Y. Goorden, D. Hendriks, D. A. van Beek et al., "Eclipse ESCET: The Eclipse Supervisory Control Engineering Toolkit",
/// TACAS 2023 (Lecture Notes in Computer Science), 44-52. doi:10.1007/978-3-031-30820-8_6;
/// Eclipse ESCET documentation, "CIF language reference", https://eclipse.dev/escet/cif/ (version 0.9).
/// </para>
/// </remarks>
public static class CifImporter
{
    /// <summary>
    /// Reads, parses, and elaborates a CIF specification from a file on disk, recursively resolving top-level
    /// <c>import</c> statements relative to each importing file's directory.
    /// </summary>
    /// <param name="path">Absolute or relative file-system path to the root CIF file. Must not be <c>null</c> or empty.</param>
    /// <returns>A newly constructed, immutable <see cref="CifModel"/> representing the elaborated specification.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is empty, consists only of whitespace, or contains invalid path characters.
    /// </exception>
    /// <exception cref="System.IO.FileNotFoundException">The root CIF file at <paramref name="path"/> does not exist.</exception>
    /// <exception cref="System.IO.IOException">An I/O error occurs while reading the root file or an imported file.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller lacks permission to read the root file or an imported file.</exception>
    /// <exception cref="CifParseException">
    /// A loaded CIF file contains a lexical, syntax, or semantic error, or an <c>import</c> target file does not exist.
    /// </exception>
    /// <exception cref="CifUnsupportedException">
    /// A loaded CIF file uses a language construct outside the supported finite-domain subset.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Each canonicalized file path is imported at most once (cyclic or duplicate imports are ignored after the first
    /// inclusion). After import expansion, elaboration runs in passes: static scope registration, source-order
    /// template instantiation, constant/type/variable resolution, algebraic variable and parameter validation, and
    /// automaton/invariant elaboration.
    /// </para>
    /// <para>
    /// Time and memory are linear in the size of the post-instantiation AST; deeply nested group or automaton
    /// template definitions can expand super-linearly with respect to source text size.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// CifModel model = CifImporter.FromFile("plant_and_req.cif");
    /// CifSymbolicSupervisor supervisor = CifSynthesis.Synthesize(model);
    /// </code>
    /// </example>
    public static CifModel FromFile(string path) =>
        CifElaborator.ElaborateFromFile(path);

    /// <summary>
    /// Parses and elaborates a CIF specification from an in-memory string, optionally resolving top-level
    /// <c>import</c> statements via <paramref name="importResolver"/>.
    /// </summary>
    /// <param name="text">The CIF source text to parse. Must not be <c>null</c>.</param>
    /// <param name="fileName">
    /// Optional virtual file name or path used in diagnostics, <see cref="CifInvariant.Source"/>, and relative
    /// <c>import</c> path resolution. When <c>null</c> or empty, defaults to <c>"&lt;string&gt;"</c>.
    /// </param>
    /// <param name="importResolver">
    /// Optional callback receiving a normalized virtual path (forward slashes with <c>.</c> and <c>..</c> collapsed
    /// relative to the importing source's virtual directory) and returning the imported CIF source text, or <c>null</c>
    /// if the target does not exist. May be <c>null</c> when the source contains no <c>import</c> directives.
    /// </param>
    /// <returns>A newly constructed, immutable <see cref="CifModel"/> representing the elaborated specification.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    /// <exception cref="CifParseException">
    /// The CIF source contains a lexical, syntax, or semantic error, or an <c>import</c> directive is encountered
    /// while <paramref name="importResolver"/> is <c>null</c> or returns <c>null</c>.
    /// </exception>
    /// <exception cref="CifUnsupportedException">
    /// The CIF source uses a language construct outside the supported finite-domain subset.
    /// </exception>
    /// <remarks>
    /// Duplicate or cyclic imports resolving to the same normalized virtual path are skipped after the first inclusion.
    /// Performs the same multi-pass elaboration as <see cref="FromFile(string)"/>, taking time and space linear in the
    /// size of the expanded AST.
    /// </remarks>
    public static CifModel FromString(string text, string fileName = "<string>", Func<string, string> importResolver = null) =>
        CifElaborator.ElaborateFromString(text, fileName, importResolver);
}
