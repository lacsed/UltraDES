#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets.Behaviour
{
    /// <summary>
    /// Result of iterative Tarjan strongly connected components (SCC) decomposition on an indexed directed graph.
    /// </summary>
    internal sealed class BehaviourSccResult
    {
        public int SccCount => Sccs.Length;
        public int[] VertexToScc { get; }
        public int[][] Sccs { get; }
        public bool[] IsTerminal { get; }
        public int[] TerminalSccIds { get; }

        public BehaviourSccResult(int[] vertexToScc, int[][] sccs, bool[] isTerminal, int[] terminalSccIds)
        {
            VertexToScc = vertexToScc;
            Sccs = sccs;
            IsTerminal = isTerminal;
            TerminalSccIds = terminalSccIds;
        }
    }

    /// <summary>
    /// Iterative Tarjan algorithm for strongly connected components and terminal (bottom/sink) SCC identification.
    /// </summary>
    /// <remarks>
    /// Reference: R. E. Tarjan, "Depth-first search and linear graph algorithms", SIAM Journal on Computing 1(2),
    /// 146-160, 1972. doi:10.1137/0201010
    /// </remarks>
    internal static class BehaviourScc
    {
        public static BehaviourSccResult Compute(int vertexCount, (int TransitionIndex, int Target)[][] adjacency)
        {
            var index = new int[vertexCount];
            Array.Fill(index, -1);
            var lowlink = new int[vertexCount];
            var onStack = new bool[vertexCount];
            var tarjanStack = new Stack<int>();
            var callStack = new Stack<(int Node, int EdgePos)>();
            int nextIndex = 0;

            var vertexToScc = new int[vertexCount];
            var sccs = new List<int[]>();

            for (int start = 0; start < vertexCount; start++)
            {
                if (index[start] != -1)
                    continue;

                index[start] = lowlink[start] = nextIndex++;
                tarjanStack.Push(start);
                onStack[start] = true;
                callStack.Push((start, 0));

                while (callStack.Count > 0)
                {
                    var (v, edgePos) = callStack.Pop();
                    var edges = adjacency[v];

                    if (edgePos < edges.Length)
                    {
                        callStack.Push((v, edgePos + 1));
                        int w = edges[edgePos].Target;

                        if (index[w] == -1)
                        {
                            index[w] = lowlink[w] = nextIndex++;
                            tarjanStack.Push(w);
                            onStack[w] = true;
                            callStack.Push((w, 0));
                        }
                        else if (onStack[w])
                        {
                            if (index[w] < lowlink[v])
                                lowlink[v] = index[w];
                        }
                    }
                    else
                    {
                        if (callStack.Count > 0)
                        {
                            int parent = callStack.Peek().Node;
                            if (lowlink[v] < lowlink[parent])
                                lowlink[parent] = lowlink[v];
                        }

                        if (lowlink[v] == index[v])
                        {
                            int sccId = sccs.Count;
                            var component = new List<int>();
                            while (true)
                            {
                                int w = tarjanStack.Pop();
                                onStack[w] = false;
                                vertexToScc[w] = sccId;
                                component.Add(w);
                                if (w == v)
                                    break;
                            }
                            component.Sort();
                            sccs.Add(component.ToArray());
                        }
                    }
                }
            }

            var isTerminal = new bool[sccs.Count];
            Array.Fill(isTerminal, true);

            for (int u = 0; u < vertexCount; u++)
            {
                int cu = vertexToScc[u];
                if (!isTerminal[cu])
                    continue;

                var edges = adjacency[u];
                for (int i = 0; i < edges.Length; i++)
                {
                    if (vertexToScc[edges[i].Target] != cu)
                    {
                        isTerminal[cu] = false;
                        break;
                    }
                }
            }

            var terminalIds = new List<int>();
            for (int c = 0; c < isTerminal.Length; c++)
            {
                if (isTerminal[c])
                    terminalIds.Add(c);
            }

            return new BehaviourSccResult(vertexToScc, sccs.ToArray(), isTerminal, terminalIds.ToArray());
        }
    }
}
