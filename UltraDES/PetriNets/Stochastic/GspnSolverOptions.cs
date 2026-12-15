#nullable enable
using System;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// Selects the numerical method used to compute the steady-state distribution of the continuous-time Markov
    /// chain embedded in a <see cref="GeneralizedStochasticPetriNet"/>.
    /// </summary>
    /// <remarks>
    /// Reference: W. J. Stewart, "Introduction to the Numerical Solution of Markov Chains", Princeton University
    /// Press, 1994.
    /// </remarks>
    public enum GspnSolverMethod
    {
        /// <summary>
        /// Use Gaussian elimination with partial pivoting for chains with at most
        /// <see cref="GspnSolverOptions.DirectThreshold"/> states, and power iteration on the uniformized chain
        /// for larger ones.
        /// </summary>
        Auto = 0,

        /// <summary>
        /// Always solve <c>π Q = 0</c>, <c>Σ π = 1</c> by Gaussian elimination with partial pivoting
        /// (dense, <c>O(n³)</c> time).
        /// </summary>
        Direct = 1,

        /// <summary>
        /// Always use power iteration on the uniformized embedded chain <c>P = I + Q / ν</c>
        /// (sparse-friendly, <c>O(n²)</c> per iteration with the dense representation used here).
        /// </summary>
        Iterative = 2
    }

    /// <summary>
    /// Tuning parameters for the steady-state solution of a <see cref="GeneralizedStochasticPetriNet"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The direct solver replaces one equation of the singular system <c>π Q = 0</c> by the normalization
    /// <c>Σ π = 1</c> and solves the resulting nonsingular system by Gaussian elimination with partial pivoting.
    /// The iterative solver performs power iteration on the uniformized chain <c>P = I + Q / ν</c> with
    /// <c>ν = 1.5 · max_i (−Q[i,i])</c>, which makes every diagonal entry of <c>P</c> at least <c>1/3</c> and hence
    /// guarantees aperiodicity and geometric convergence for irreducible chains.
    /// </para>
    /// <para>
    /// References: W. J. Stewart, "Introduction to the Numerical Solution of Markov Chains", Princeton University
    /// Press, 1994; A. Jensen, "Markoff chains as an aid in the study of Markoff processes", Skandinavisk
    /// Aktuarietidskrift 36, 87-91, 1953 (uniformization).
    /// </para>
    /// </remarks>
    public sealed class GspnSolverOptions
    {
        /// <summary>
        /// Gets or sets the numerical method used for irreducible (sub)chains. Defaults to
        /// <see cref="GspnSolverMethod.Auto"/>.
        /// </summary>
        public GspnSolverMethod Method { get; set; } = GspnSolverMethod.Auto;

        /// <summary>
        /// Gets or sets the maximum number of states for which <see cref="GspnSolverMethod.Auto"/> selects the
        /// direct Gaussian-elimination solver. Defaults to <c>100</c>. Must be at least <c>1</c>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown by <see cref="GeneralizedStochasticPetriNet.Solve(Marking, int, GspnSolverOptions?)"/> when the
        /// value is less than <c>1</c>.
        /// </exception>
        public int DirectThreshold { get; set; } = 100;

        /// <summary>
        /// Gets or sets the convergence tolerance (in the <c>L¹</c> norm) of the iterative solver. Defaults to
        /// <c>1e-12</c>. Must be finite and strictly positive.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown by <see cref="GeneralizedStochasticPetriNet.Solve(Marking, int, GspnSolverOptions?)"/> when the
        /// value is not finite or not strictly positive.
        /// </exception>
        public double Tolerance { get; set; } = 1e-12;

        /// <summary>
        /// Gets or sets the maximum number of power iterations before the iterative solver gives up. Defaults to
        /// <c>100_000</c>. Must be at least <c>1</c>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown by <see cref="GeneralizedStochasticPetriNet.Solve(Marking, int, GspnSolverOptions?)"/> when the
        /// value is less than <c>1</c>.
        /// </exception>
        public int MaxIterations { get; set; } = 100_000;
    }
}
