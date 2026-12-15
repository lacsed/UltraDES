#nullable enable

using System.Collections.Generic;

namespace UltraDES.Efa;

/// <summary>
/// Modern C# conveniences for <see cref="EfaTransition"/>, providing 3-element and 5-element tuple deconstruction.
/// </summary>
public sealed partial class EfaTransition
{
    /// <summary>
    /// Deconstructs this transition into its source location, triggering event, and target location.
    /// </summary>
    /// <param name="source">When this method returns, contains <see cref="Source"/>.</param>
    /// <param name="trigger">When this method returns, contains <see cref="Event"/>.</param>
    /// <param name="target">When this method returns, contains <see cref="Target"/>.</param>
    public void Deconstruct(out string source, out AbstractEvent trigger, out string target)
    {
        source = Source;
        trigger = Event;
        target = Target;
    }

    /// <summary>
    /// Deconstructs this transition into its source location, triggering event, target location, guard expression,
    /// and update list.
    /// </summary>
    /// <param name="source">When this method returns, contains <see cref="Source"/>.</param>
    /// <param name="trigger">When this method returns, contains <see cref="Event"/>.</param>
    /// <param name="target">When this method returns, contains <see cref="Target"/>.</param>
    /// <param name="guard">When this method returns, contains <see cref="Guard"/>.</param>
    /// <param name="updates">When this method returns, contains <see cref="Updates"/>.</param>
    public void Deconstruct(
        out string source,
        out AbstractEvent trigger,
        out string target,
        out EfaExpression guard,
        out IReadOnlyList<EfaUpdate> updates)
    {
        source = Source;
        trigger = Event;
        target = Target;
        guard = Guard;
        updates = Updates;
    }
}
