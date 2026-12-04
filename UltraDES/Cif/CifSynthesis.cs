using System;
using UltraDES.Symbolic;

namespace UltraDES.Cif;

/// <summary>
/// Entry point for data-based symbolic supervisor synthesis of elaborated <see cref="CifModel"/> specifications
/// (ESCET v0.9 CIF data-based synthesis semantics).
/// </summary>
public static class CifSynthesis
{
    /// <summary>
    /// Synthesizes a monolithic data-based symbolic supervisor for the given <see cref="CifModel"/> using ROBDDs.
    /// </summary>
    /// <param name="model">The elaborated CIF model to synthesize a supervisor for.</param>
    /// <param name="options">
    /// Optional synthesis configuration controlling variable ordering, edge ordering, reachability fixpoint algorithm,
    /// nonblocking synthesis, state-invariant application strategy, and BDD manager sizing. When <c>null</c>,
    /// <c>new SymbolicSynthesisOptions()</c> is used.
    /// </param>
    /// <returns>The synthesized <see cref="CifSymbolicSupervisor"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <see cref="SymbolicSynthesisOptions.StateExclusions"/> is non-empty (DFA state exclusions are not applicable to CIF models).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">An unsupported option enum value is supplied.</exception>
    /// <exception cref="CifUnsupportedException">
    /// An expression contains division or modulo by zero or by a non-constant divisor.
    /// </exception>
    public static CifSymbolicSupervisor Synthesize(CifModel model, SymbolicSynthesisOptions options = null)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        return CifSynthesisEngine.Synthesize(model, options ?? new SymbolicSynthesisOptions());
    }
}
