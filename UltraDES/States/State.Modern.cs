#nullable enable

using System;

namespace UltraDES
{
    /// <summary>
    /// Modern C# conveniences for <see cref="State"/>, implementing <see cref="IEquatable{T}"/> and tuple
    /// deconstruction.
    /// </summary>
    public partial class State : IEquatable<State>
    {
        /// <summary>
        /// Determines whether this state has the same <see cref="Alias"/> and <see cref="AbstractState.Marking"/> as
        /// <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The state to compare with this instance, or <c>null</c>.</param>
        /// <returns>
        /// <c>true</c> if <paramref name="other"/> is non-<c>null</c> and has equal alias and marking; otherwise,
        /// <c>false</c>.
        /// </returns>
        /// <remarks>
        /// Delegates to <see cref="Equals(object)"/> to preserve existing equality semantics without change.
        /// </remarks>
        public bool Equals(State? other) => Equals((object?)other);

        /// <summary>
        /// Deconstructs this state into its alias and <see cref="UltraDES.Marking"/> status.
        /// </summary>
        /// <param name="alias">When this method returns, contains <see cref="Alias"/>.</param>
        /// <param name="marking">When this method returns, contains <see cref="AbstractState.Marking"/>.</param>
        public void Deconstruct(out string alias, out Marking marking)
        {
            alias = Alias;
            marking = Marking;
        }
    }
}
