#if NET8_0_OR_GREATER
using System;
using System.Numerics;

namespace UltraDES.MaxPlus;

/// <summary>
/// A semiring <c>(T, ⊕, ⊗, ε, e)</c> expressed with .NET generic math: <c>⊕</c> is
/// <c>operator +</c> with identity <see cref="IAdditiveIdentity{TSelf, TResult}.AdditiveIdentity"/>
/// (the zero element <c>ε</c>), and <c>⊗</c> is <c>operator *</c> with identity
/// <see cref="IMultiplicativeIdentity{TSelf, TResult}.MultiplicativeIdentity"/> (the unit <c>e</c>).
/// </summary>
/// <typeparam name="T">The implementing scalar type (curiously recurring template pattern).</typeparam>
/// <remarks>
/// <para>
/// Implementations must satisfy the semiring axioms: <c>⊕</c> is associative and commutative with
/// identity <c>ε</c>; <c>⊗</c> is associative with identity <c>e</c>; <c>⊗</c> distributes over
/// <c>⊕</c>; and <c>ε</c> is absorbing for <c>⊗</c>. A semiring is a <i>dioid</i> when, in addition,
/// <c>⊕</c> is idempotent (<c>a ⊕ a = a</c>), which is reported by <see cref="IsIdempotent"/>.
/// </para>
/// <para>
/// This interface exists only on .NET 8 or later (static abstract interface members are not
/// available on netstandard2.1). It is implemented by <see cref="MaxPlus"/> and <see cref="MinPlus"/>.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Section 4.2 (dioids), and Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
/// Springer, Section 1.1.
/// </para>
/// </remarks>
public interface ISemiring<T> :
    IAdditionOperators<T, T, T>,
    IMultiplyOperators<T, T, T>,
    IAdditiveIdentity<T, T>,
    IMultiplicativeIdentity<T, T>,
    IEquatable<T>
    where T : ISemiring<T>
{
    /// <summary>
    /// Gets a value indicating whether the addition <c>⊕</c> of the semiring is idempotent
    /// (<c>a ⊕ a = a</c> for every <c>a</c>), i.e. whether the semiring is a dioid.
    /// </summary>
    /// <value><see langword="true"/> for idempotent semirings such as max-plus and min-plus.</value>
    /// <remarks>
    /// Idempotent semirings carry the natural order <c>a ≼ b ⇔ a ⊕ b = b</c>, which underlies
    /// residuation. See Baccelli, Cohen, Olsder and Quadrat (1992), Sections 4.2 and 4.4.
    /// </remarks>
    static abstract bool IsIdempotent { get; }
}
#endif
