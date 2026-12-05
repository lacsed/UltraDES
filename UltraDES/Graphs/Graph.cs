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
        /// <param name="edges">The labeled directed edges of the graph. Must be safely re-enumerable.</param>
        /// <param name="equals">An equivalence predicate for comparing vertices. Must not be <c>null</c>.</param>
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
        /// The vertex type. Must implement value-consistent <see cref="object.Equals(object)"/> and
        /// <see cref="object.GetHashCode"/> compatible with <paramref name="equals"/>, because internal dictionaries,
        /// deduplication, and stack membership checks use <see cref="EqualityComparer{T}.Default"/>.
        /// </typeparam>
        /// <param name="edges">
        /// The directed edges of the graph. Must be safely re-enumerable because outgoing edges are scanned from this
        /// sequence for every vertex. Isolated vertices that do not appear in any edge are not included.
        /// </param>
        /// <param name="equals">
        /// A vertex equality predicate used to match edge origins and detect SCC roots while popping the stack. Must
        /// not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A new list containing one <see cref="List{T}"/> per strongly connected component in reverse topological
        /// order, or an empty list if <paramref name="edges"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="edges"/> is <c>null</c>.</exception>
        /// <remarks>
        /// <para>
        /// Performs recursive depth-first search maintaining discovery indices, low-link values, and an active vertex
        /// stack. Whenever a vertex finishes with <c>index == lowlink</c>, vertices are popped from the stack until
        /// that root is reached, forming one strongly connected component.
        /// </para>
        /// <para>
        /// Because outgoing neighbors are found by linearly scanning <paramref name="edges"/> and stack membership is
        /// tested with <see cref="Stack{T}.Contains"/>, the worst-case time complexity of this edge-list
        /// implementation is O(|V| * |E|) (rather than the textbook O(|V| + |E|) adjacency-list bound), with O(|V|)
        /// auxiliary space and up to O(|V|) recursion depth.
        /// </para>
        /// <para>
        /// Reference: R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms", SIAM Journal on Computing 1(2),
        /// 146-160, 1972. doi:10.1137/0201010
        /// </para>
        /// </remarks>
        public static List<List<TNode>> StronglyConnectedComponents<TNode>(this IEnumerable<(TNode Origin, TNode Destination)> edges, Func<TNode, TNode, bool> equals)
        {
            //Tarjan Algorithm
            var components = new List<List<TNode>>();
            var stateIndex = new Dictionary<TNode, int>();
            var stateLowlink = new Dictionary<TNode, int>();
            var states = edges.SelectMany(t => new[] { t.Origin, t.Destination }).Distinct().ToArray();

            var index = 0;
            var S = new Stack<TNode>();

            void StrongConnect(TNode v)
            {
                stateIndex.Add(v, index);
                stateLowlink.Add(v, index);

                index += 1;
                S.Push(v);

                foreach (var w in edges.Where(t => equals(t.Origin, v)).Select(t => t.Destination))
                {
                    if (!stateIndex.TryGetValue(w, out var value))
                    {
                        StrongConnect(w);
                        stateLowlink[v] = (int)Math.Min(stateLowlink[v], stateLowlink[w]);
                    }
                    else if (S.Contains(w))
                    {
                        stateLowlink[v] = (int)Math.Min(stateLowlink[v], value);
                    }
                }

                if (stateIndex[v] != stateLowlink[v]) return;
                {
                    var component = new List<TNode>();
                    TNode w;
                    do
                    {
                        w = S.Pop();
                        component.Add(w);
                    } while (!equals(w, v));
                    components.Add(component);
                }

            }

            foreach (var s in states)
            {
                if (!stateIndex.ContainsKey(s)) StrongConnect(s);
            }

            return components;
        }

    }
}
