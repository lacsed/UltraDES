#nullable enable
using System.Collections.Generic;

namespace UltraDES.PetriNets.Behaviour
{
    /// <summary>
    /// Computes the unique Minimal Coverability Set (MCS) of a Petri net using Karp-Miller exploration with
    /// monotone pruning (Reynier and Servais, 2011/2013).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Maintains a Karp-Miller exploration tree together with an active antichain <c>Active</c> of maximal
    /// <c>ω</c>-markings discovered so far. Whenever a newly accelerated marking <c>m</c> is not covered by any
    /// active node, it is added to <c>Active</c> and every active node strictly covered by <c>m</c> is deactivated
    /// (preventing its remaining queued transitions from being expanded while keeping the tree ancestry intact for
    /// future <c>ω</c>-accelerations). Because deactivated nodes are always covered by the newly added node, the
    /// downward closure <c>↓Active</c> grows monotonically, avoiding the incompleteness flaw of Finkel's original
    /// minimal coverability tree (Finkel, Geeraerts, Raskin, Van Begin, 2006) while guaranteeing soundness,
    /// completeness, and termination by Dickson's lemma.
    /// </para>
    /// <para>
    /// References:
    /// P.-A. Reynier and F. Servais, "Minimal coverability set for Petri nets: Karp and Miller algorithm with
    /// pruning", Fundamenta Informaticae 122(1-2), 1-30, 2013 (conference version: Petri Nets 2011, LNCS 6709);
    /// R. M. Karp and R. E. Miller, "Parallel program schemata", J. Comput. Syst. Sci. 3(2), 147-195, 1969;
    /// A. Finkel, "The minimal coverability graph for Petri nets", LNCS 674, 210-243, 1993.
    /// </para>
    /// </remarks>
    internal static class BehaviourMinimalCoverability
    {
        private const long Omega = BehaviourNetIndex.Omega;

        private sealed class TreeNode
        {
            public long[] Vector { get; }
            public TreeNode? Parent { get; }
            public bool IsActive { get; set; }

            public TreeNode(long[] vector, TreeNode? parent)
            {
                Vector = vector;
                Parent = parent;
                IsActive = true;
            }
        }

        public static List<long[]> ComputeMinimalCoverabilitySet(BehaviourNetIndex index, long[] initialVector)
        {
            var root = new TreeNode(initialVector, parent: null);
            var active = new List<TreeNode> { root };
            var wait = new Queue<(TreeNode Node, int TransitionIndex)>();

            EnqueueEnabled(index, root, wait);

            while (wait.Count > 0)
            {
                var (u, tIdx) = wait.Dequeue();
                if (!u.IsActive)
                    continue;

                var m = index.FireOmega(u.Vector, tIdx);
                Accelerate(u, m);

                if (IsCoveredByAny(m, active))
                    continue;

                var v = new TreeNode(m, parent: u);

                // Monotone pruning: deactivate every currently active node covered by m.
                // Since m is not covered by any active node, every deactivated node is strictly smaller than m,
                // so the downward closure ↓Active never shrinks and Active remains an antichain.
                for (int i = active.Count - 1; i >= 0; i--)
                {
                    if (BehaviourNetIndex.IsLessOrEqual(active[i].Vector, m))
                    {
                        active[i].IsActive = false;
                        active.RemoveAt(i);
                    }
                }

                active.Add(v);
                EnqueueEnabled(index, v, wait);
            }

            var result = new List<long[]>(active.Count);
            for (int i = 0; i < active.Count; i++)
                result.Add(active[i].Vector);

            result.Sort(BehaviourNetIndex.CompareOmegaLex);
            return result;
        }

        private static void EnqueueEnabled(BehaviourNetIndex index, TreeNode node, Queue<(TreeNode, int)> wait)
        {
            for (int t = 0; t < index.Transitions.Length; t++)
            {
                if (index.IsEnabledOmega(node.Vector, t))
                    wait.Enqueue((node, t));
            }
        }

        private static void Accelerate(TreeNode startAncestor, long[] m)
        {
            int placeCount = m.Length;
            bool changed;
            do
            {
                changed = false;
                for (var anc = startAncestor; anc != null; anc = anc.Parent)
                {
                    var av = anc.Vector;
                    if (!BehaviourNetIndex.IsLessOrEqual(av, m))
                        continue;

                    for (int p = 0; p < placeCount; p++)
                    {
                        if (av[p] != Omega && m[p] != Omega && av[p] < m[p])
                        {
                            m[p] = Omega;
                            changed = true;
                        }
                    }
                }
            } while (changed);
        }

        private static bool IsCoveredByAny(long[] m, List<TreeNode> active)
        {
            for (int i = 0; i < active.Count; i++)
            {
                if (BehaviourNetIndex.IsLessOrEqual(m, active[i].Vector))
                    return true;
            }
            return false;
        }
    }
}
