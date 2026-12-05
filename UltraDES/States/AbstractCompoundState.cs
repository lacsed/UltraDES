// ***********************************************************************
// Assembly         : UltraDES
// Author           : Lucas Alves
// Created          : 04-20-2020
//
// Last Modified By : Lucas Alves
// Last Modified On : 05-20-2020
// ***********************************************************************

using System;

namespace UltraDES
{

    /// <summary>
    /// Represents the abstract base class for compound states composed of multiple constituent
    /// <see cref="AbstractState"/> instances.
    /// </summary>
    /// <remarks>
    /// Compound states arise when combining automata (for example via parallel composition or product) or when
    /// grouping states into equivalence classes or subsets (for example during minimization or observer construction).
    /// </remarks>
    [Serializable]
    public abstract class AbstractCompoundState : AbstractState
    {
        /// <summary>
        /// Collapses this compound state into a single atomic <see cref="State"/>.
        /// </summary>
        /// <returns>
        /// A new <see cref="State"/> whose <see cref="State.Alias"/> is <see cref="AbstractState.ToString"/> and
        /// whose <see cref="AbstractState.Marking"/> equals this instance's marking.
        /// </returns>
        public AbstractState Join()
        {
            return new State(ToString(), Marking);
        }
    }
}