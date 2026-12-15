#nullable enable

namespace UltraDES.PetriNets;

/// <summary>
/// Represents a place collapsed into a direct transition-to-transition timed dependency in a
/// <see cref="TimedEventGraph"/>.
/// </summary>
/// <param name="From">The unique upstream (input) transition feeding <paramref name="Via"/>.</param>
/// <param name="To">The unique downstream (output) transition consuming from <paramref name="Via"/>.</param>
/// <param name="Via">The underlying <see cref="Place"/> of the marked graph represented by this arc.</param>
/// <param name="HoldingTime">
/// The non-negative minimum sojourn (holding) time <c>τ(Via)</c> that a token must spend in <paramref name="Via"/>
/// before enabling <paramref name="To"/>.
/// </param>
/// <param name="Tokens">
/// The initial token count <c>M0(Via)</c> (event-domain lag / shift) in <paramref name="Via"/>.
/// </param>
/// <remarks>
/// In the dater representation of a timed event graph (F. Baccelli, G. Cohen, G. J. Olsder, and J.-P. Quadrat,
/// <em>Synchronization and Linearity: An Algebra for Discrete Event Systems</em>, Wiley, 1992, Chapter 2), each arc
/// <c>(From, To, Via, τ, m)</c> contributes the precedence constraint
/// <c>x_To(k) &gt;= x_From(k - m) + d(From) + τ</c>, where <c>d(From)</c> is the firing time of
/// <paramref name="From"/>.
/// </remarks>
public readonly record struct TimedEventGraphArc(
    Transition From,
    Transition To,
    Place Via,
    double HoldingTime,
    uint Tokens);
