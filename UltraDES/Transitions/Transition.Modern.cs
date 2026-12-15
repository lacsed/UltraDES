#nullable enable

using System;

namespace UltraDES
{
    /// <summary>
    /// Modern C# conveniences for <see cref="Transition"/>, implementing <see cref="IEquatable{T}"/>.
    /// </summary>
    public partial class Transition : IEquatable<Transition>
    {
        /// <summary>
        /// Determines whether this transition has the same <see cref="Origin"/>, <see cref="Trigger"/>, and
        /// <see cref="Destination"/> as <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The transition to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-<c>null</c> and has equal origin, trigger, and
        /// destination; otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Delegates to <see cref="Equals(object)"/> to preserve existing equality semantics without change.
        /// </remarks>
        public bool Equals(Transition? other) => Equals((object?)other);
    }
}
