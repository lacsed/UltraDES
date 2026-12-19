using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES
{
    /// <summary>
    /// Provides static graph-theoretic extension methods over directed edge sequences, including breadth-first search,
    /// reachability intervals, strongly connected components, and Graphviz DOT export.
    /// </summary>
    public static class Graph
    {
        /// <summary>
        /// Projects a sequence of labeled directed edges onto unlabeled <c>(origin, destination)</c> pairs by dropping
        /// each edge label.
        /// </summary>
        /// <typeparam name="TNode">The vertex type.</typeparam>
        /// <typeparam name="TLabel">The edge label type.</typeparam>
        /// <param name="edges">The sequence of labeled directed edges.</param>
        /// <returns>
        /// A lazily evaluated (deferred) sequence of unlabeled <c>(o, d)</c> edge tuples in the same order as
        /// <paramref name="edges"/> (duplicate pairs are preserved).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        public static IEnumerable<(TNode o, TNode d)> ToUnlabeledEdges<TNode, TLabel>(this IEnumerable<(TNode o, TLabel l, TNode d)> edges) => edges.Select(e => (e.o, e.d));
        /// <summary>
        /// Reverses the direction of every edge in a directed graph.
        /// </summary>
        /// <typeparam name="T">The vertex type.</typeparam>
        /// <param name="edges">The sequence of directed edges <c>(o, d)</c>.</param>
        /// <returns>
        /// A newly materialized <see cref="List{T}"/> containing <c>(d, o)</c> for each edge <c>(o, d)</c> in
        /// <paramref name="edges"/>, or an empty list if <paramref name="edges"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        public static IEnumerable<(T o, T d)> ReverseEdges<T>(this IEnumerable<(T o, T d)> edges) => edges.Select(e => (e.d, e.o)).ToList();
        /// <summary>
        /// Performs a breadth-first search starting at <paramref name="v0"/> using <see cref="object.Equals(object)"/>
        /// to compare vertices.
        /// </summary>
        /// <typeparam name="T">The vertex type.</typeparam>
        /// <param name="edges">
        /// The directed edges of the graph. Must be safely re-enumerable because it is traversed once per discovered
        /// vertex.
        /// </param>
        /// <param name="v0">The starting vertex. Must not be <c>null</c>.</param>
        /// <returns>
        /// A materialized list of all vertices reachable from <paramref name="v0"/> (always beginning with
        /// <paramref name="v0"/>), ordered by non-decreasing unweighted distance from <paramref name="v0"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Delegates to <see cref="BreadthFirstSearch{T}(IEnumerable{ValueTuple{T, T}}, T, Func{T, T, bool})"/> with
        /// <c>(i, j) =&gt; i.Equals(j)</c>.
        /// </remarks>
        public static IEnumerable<T> BreadthFirstSearch<T>(this IEnumerable<(T o, T d)> edges, T v0) => edges.BreadthFirstSearch(v0, (i, j) => i.Equals(j));
        /// <summary>
        /// Performs a breadth-first search from <paramref name="v0"/> using a custom vertex equality predicate.
        /// </summary>
        /// <typeparam name="T">The vertex type.</typeparam>
        /// <param name="edges">
        /// The directed edges of the graph. Must be safely re-enumerable and safe for parallel enumeration (PLINQ).
        /// </param>
        /// <param name="v0">The starting vertex.</param>
        /// <param name="equals">
        /// A thread-safe equivalence predicate returning <c>true</c> if two vertices should be treated as equal. Must
        /// not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A materialized list of all vertices reachable from <paramref name="v0"/> in breadth-first frontier order,
        /// always containing <paramref name="v0"/> as its first element even if <paramref name="edges"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Standard level-by-level breadth-first search implemented directly over the edge sequence using PLINQ
        /// scans against <paramref name="edges"/> and the visited/frontier lists. Worst-case sequential work is
        /// O(|V| * |E|) and auxiliary space is O(|V|), where |V| is the number of reachable vertices and |E| is the
        /// number of edges in <paramref name="edges"/>.
        /// </remarks>
        public static IEnumerable<T> BreadthFirstSearch<T>(this IEnumerable<(T o, T d)> edges, T v0, Func<T,T,bool> equals)
        {
            var visited = new List<T>();
            var frontier = new List<T> {v0};

            while (frontier.Any())
            {
                var newFrontier = new List<T>();
                visited.AddRange(frontier);

                foreach (var v1 in frontier)
                {
                    foreach (var (_, v2) in edges.AsParallel().Where(t => equals(t.o, v1)))
                    {
                        if(visited.AsParallel().Any(v => equals(v, v2))) continue;
                        if(!newFrontier.AsParallel().Any(v => equals(v, v2))) newFrontier.Add(v2);
                    }
                }

                frontier = newFrontier;
            }

            return visited;
        }
        /// <summary>
        /// Finds all vertices that lie on at least one directed path from <paramref name="v1"/> to
        /// <paramref name="v2"/> using <see cref="object.Equals(object)"/> for vertex comparison.
        /// </summary>
        /// <typeparam name="T">The vertex type.</typeparam>
        /// <param name="edges">The directed edges of the graph. Must be safely re-enumerable.</param>
        /// <param name="v1">The source vertex. Must not be <c>null</c>.</param>
        /// <param name="v2">The target vertex. Must not be <c>null</c>.</param>
        /// <returns>
        /// A lazily evaluated sequence of distinct vertices reachable from <paramref name="v1"/> that can also reach
        /// <paramref name="v2"/>, or an empty sequence if <paramref name="v2"/> is not reachable from
        /// <paramref name="v1"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        public static IEnumerable<T> VerticesBetween<T>(this IEnumerable<(T o, T d)> edges, T v1, T v2) => edges.VerticesBetween(v1, v2, (i, j) => i.Equals(j));
        /// <summary>
        /// Finds all vertices that lie on at least one directed path from <paramref name="v1"/> to
        /// <paramref name="v2"/> using a custom equality predicate for reachability searches.
        /// </summary>
        /// <typeparam name="T">The vertex type.</typeparam>
        /// <param name="edges">The directed edges of the graph. Must be safely re-enumerable.</param>
        /// <param name="v1">The source vertex.</param>
        /// <param name="v2">The target vertex.</param>
        /// <param name="equals">
        /// A thread-safe vertex equality predicate used during the forward and backward breadth-first searches. Must
        /// not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A deferred sequence of distinct vertices in the intersection of the forward reachable set from
        /// <paramref name="v1"/> and the backward reachable set from <paramref name="v2"/>. Returns an empty sequence
        /// if no path connects <paramref name="v1"/> to <paramref name="v2"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Computes forward <see cref="BreadthFirstSearch{T}(IEnumerable{ValueTuple{T, T}}, T, Func{T, T, bool})"/>
        /// from <paramref name="v1"/> and backward BFS from <paramref name="v2"/> on <see cref="ReverseEdges{T}"/>,
        /// then intersects the results with <see cref="Enumerable.Intersect{TSource}(IEnumerable{TSource}, IEnumerable{TSource})"/>
        /// (note that the final intersection uses <see cref="EqualityComparer{T}.Default"/> rather than
        /// <paramref name="equals"/>). Worst-case time complexity is O(|V| * |E|) and auxiliary space is O(|V| + |E|).
        /// </remarks>
        public static IEnumerable<T> VerticesBetween<T>(this IEnumerable<(T o, T d)> edges, T v1, T v2, Func<T, T, bool> equals) => BreadthFirstSearch(edges, v1, @equals).Intersect(BreadthFirstSearch(edges.ReverseEdges(), v2, @equals));
        /// <summary>
        /// Exports an unlabeled directed graph to Graphviz DOT format, writes an HTML visualization file, and opens it
        /// using the system viewer.
        /// </summary>
        /// <typeparam name="TNode">The vertex type.</typeparam>
        /// <param name="edges">The directed edges of the graph.</param>
        /// <param name="name">The base filename (without extension) for the generated HTML file.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <exception cref="System.IO.IOException">Thrown if writing the output HTML file fails.</exception>
        public static void ShowGraph<TNode>(this IEnumerable<(TNode o, TNode d)> edges, string name) => Draw.ShowDotCode(edges.ToDotCode(), name);
        /// <summary>
        /// Exports a labeled directed graph to Graphviz DOT format, writes an HTML visualization file, and opens it
        /// using the system viewer.
        /// </summary>
        /// <typeparam name="TNode">The vertex type.</typeparam>
        /// <typeparam name="TLabel">The edge label type.</typeparam>
        /// <param name="edges">The labeled directed edges of the graph.</param>
        /// <param name="name">The base filename (without extension) for the generated HTML file.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <exception cref="System.IO.IOException">Thrown if writing the output HTML file fails.</exception>
        public static void ShowGraph<TNode, TLabel>(this IEnumerable<(TNode o, TLabel l, TNode d)> edges, string name) => Draw.ShowDotCode(edges.ToDotCode(), name);
        /// <summary>
        /// Serializes an unlabeled directed graph into a Graphviz DOT <c>digraph</c> definition with empty edge labels.
        /// </summary>
        /// <typeparam name="TNode">The vertex type.</typeparam>
        /// <param name="edges">The directed edges of the graph. Must be safely re-enumerable.</param>
        /// <returns>A Graphviz DOT source string representing the directed graph.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        public static string ToDotCode<TNode>(this IEnumerable<(TNode o, TNode d)> edges) => edges.Select(e => (e.o, "", e.d)).ToDotCode();
        /// <summary>
        /// Serializes a labeled directed graph into a Graphviz DOT <c>digraph</c> definition.
        /// </summary>
        /// <typeparam name="TNode">The vertex type; rendered via <see cref="object.ToString"/>.</typeparam>
        /// <typeparam name="TLabel">The edge label type; rendered via <see cref="object.ToString"/>.</typeparam>
        /// <param name="edges">The labeled directed edges of the graph. Must be safely re-enumerable.</param>
        /// <returns>
        /// A Graphviz DOT string declaring one rectangular node per distinct endpoint and one labeled directed edge per
        /// tuple in <paramref name="edges"/>. Returns a valid empty <c>digraph</c> if <paramref name="edges"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Enumerates <paramref name="edges"/> three times (to collect distinct origins, distinct destinations, and
        /// emit edge statements). Time and space complexity are O(|V| + |E|).
        /// </remarks>
        public static string ToDotCode<TNode, TLabel>(this IEnumerable<(TNode o, TLabel l, TNode d)> edges)
        {
            var nodes = edges.Select(e => e.o).Distinct().Union(edges.Select(e => e.d).Distinct()).ToList();

            var dot = new System.Text.StringBuilder(@"digraph
{
    
forcelabels = TRUE;
splines = FALSE;
");

            dot.Append("node [shape = rectangle, label = \"\"];\n");
            foreach (var n in nodes)
            {
                dot.Append($"\"{n}\" [ label = \"{n}\" ];\n");
            }



            foreach (var (o, l,d) in edges)
            {
                dot.Append($"\"{o}\" -> \"{d}\" [ label = \"{l}\" ];\n");
            }

            dot.Append("}");
            return dot.ToString();
        }
        /// <summary>
        /// Computes all strongly connected components of a labeled directed graph by ignoring edge labels.
        /// </summary>
        /// <typeparam name="TNode">The vertex type.</typeparam>
        /// <typeparam name="TLabel">The edge label type.</typeparam>
        /// <param name="edges">The labeled directed edges of the graph, enumerated once.</param>
        /// <param name="equals">An equivalence predicate compatible with the default vertex hash code. Must not be <c>null</c>.</param>
        /// <returns>
        /// A list of strongly connected components (each represented as a <see cref="List{T}"/> of vertices) in
        /// reverse topological order, or an empty list if <paramref name="edges"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// Strips edge labels via <see cref="ToUnlabeledEdges{TNode, TLabel}"/> and delegates to
        /// <see cref="StronglyConnectedComponents{TNode}(IEnumerable{ValueTuple{TNode, TNode}}, Func{TNode, TNode, bool})"/>
        /// (Tarjan, 1972).
        /// </remarks>
        public static List<List<TNode>> StronglyConnectedComponents<TNode, TLabel>(this IEnumerable<(TNode o, TLabel l, TNode d)> edges, Func<TNode, TNode, bool> equals) =>
            edges.ToUnlabeledEdges().StronglyConnectedComponents(equals);
        /// <summary>
        /// Computes all strongly connected components (SCCs) of a directed graph using Tarjan's depth-first search
        /// algorithm.
        /// </summary>
        /// <typeparam name="TNode">
        /// The vertex type. Vertices equivalent under <paramref name="equals"/> must have equal hash codes.
        /// </typeparam>
        /// <param name="edges">
        /// The directed edges of the graph, enumerated once. Isolated vertices that do not appear in any edge are not included.
        /// </param>
        /// <param name="equals">
        /// A vertex equality predicate compatible with the default hash code. Must
        /// not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A new list containing one <see cref="List{T}"/> per strongly connected component in reverse topological
        /// order, or an empty list if <paramref name="edges"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// <para>
        /// Performs iterative depth-first search maintaining discovery indices, low-link values, and an active vertex
        /// stack. Whenever a vertex finishes with <c>index == lowlink</c>, vertices are popped from the stack until
        /// that root is reached, forming one strongly connected component.
        /// </para>
        /// <para>
        /// Indexing the edges and traversing adjacency lists takes O(|V| + |E|) expected time and space.
        /// </para>
        /// <para>
        /// Reference: R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms", SIAM Journal on Computing 1(2),
        /// 146-160, 1972. doi:10.1137/0201010
        /// </para>
        /// </remarks>
        public static List<List<TNode>> StronglyConnectedComponents<TNode>(this IEnumerable<(TNode Origin, TNode Destination)> edges, Func<TNode, TNode, bool> equals)
        {
            if (edges == null) throw new ArgumentNullException(nameof(edges));
            if (equals == null) throw new ArgumentNullException(nameof(equals));
            var ids = new Dictionary<TNode, int>(new VertexComparer<TNode>(equals));
            var vertices = new List<TNode>();
            var adjacency = new List<List<int>>();
            int Id(TNode vertex)
            {
                if (ids.TryGetValue(vertex, out var id)) return id;
                id = vertices.Count;
                ids.Add(vertex, id);
                vertices.Add(vertex);
                adjacency.Add(null);
                return id;
            }

            foreach (var (origin, destination) in edges)
            {
                var u = Id(origin);
                var v = Id(destination);
                (adjacency[u] ??= new List<int>()).Add(v);
            }

            var components = new List<List<TNode>>();
            foreach (var component in TarjanComponents(adjacency))
                components.Add(component.ConvertAll(i => vertices[i]));
            return components;
        }

        private sealed class VertexComparer<T> : IEqualityComparer<T>
        {
            private readonly Func<T, T, bool> _equals;
            public VertexComparer(Func<T, T, bool> equals) => _equals = equals;
            public bool Equals(T x, T y) => _equals(x, y);
            public int GetHashCode(T obj) => EqualityComparer<T>.Default.GetHashCode(obj);
        }

        private static IEnumerable<List<int>> TarjanComponents(IReadOnlyList<List<int>> adjacency)
        {
            var n = adjacency.Count;
            var index = new int[n];
            Array.Fill(index, -1);
            var lowlink = new int[n];
            var onStack = new bool[n];
            var tarjanStack = new Stack<int>();
            var callStack = new Stack<(int Node, int NextEdge)>();
            var currentIndex = 0;

            for (var start = 0; start < n; start++)
            {
                if (index[start] != -1) continue;

                index[start] = lowlink[start] = currentIndex++;
                tarjanStack.Push(start);
                onStack[start] = true;
                callStack.Push((start, 0));

                while (callStack.Count > 0)
                {
                    var (v, edgePos) = callStack.Pop();
                    var adj = adjacency[v];

                    if (adj != null && edgePos < adj.Count)
                    {
                        callStack.Push((v, edgePos + 1));
                        var w = adj[edgePos];
                        if (index[w] == -1)
                        {
                            index[w] = lowlink[w] = currentIndex++;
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
                        if (lowlink[v] == index[v])
                        {
                            var component = new List<int>();
                            while (true)
                            {
                                var w = tarjanStack.Pop();
                                onStack[w] = false;
                                component.Add(w);
                                if (w == v) break;
                            }
                            yield return component;
                        }

                        if (callStack.Count > 0)
                        {
                            var parent = callStack.Peek().Node;
                            if (lowlink[v] < lowlink[parent])
                                lowlink[parent] = lowlink[v];
                        }
                    }
                }
            }
        }

        // Tarjan emits sinks first: every external successor already has its full silent closure.
        internal static int[][] SilentClosures(List<int>[] adjacency)
        {
            var closures = new int[adjacency.Length][];
            if (!Array.Exists(adjacency, edges => edges != null && edges.Count != 0))
            {
                for (var v = 0; v < closures.Length; v++) closures[v] = new[] { v };
                return closures;
            }

            var seen = new bool[adjacency.Length];
            var reached = new List<int>();
            foreach (var component in TarjanComponents(adjacency))
            {
                reached.Clear();
                foreach (var v in component)
                {
                    seen[v] = true;
                    reached.Add(v);
                }
                foreach (var v in component)
                {
                    if (adjacency[v] == null) continue;
                    foreach (var w in adjacency[v])
                    {
                        if (seen[w]) continue;
                        foreach (var y in closures[w])
                        {
                            if (seen[y]) continue;
                            seen[y] = true;
                            reached.Add(y);
                        }
                    }
                }
                var closure = reached.ToArray();
                foreach (var v in component) closures[v] = closure;
                foreach (var v in reached) seen[v] = false;
            }
            return closures;
        }
    }
}
