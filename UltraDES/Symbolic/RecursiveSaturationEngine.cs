using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Symbolic;

/// <summary>Holds a reachable-state BDD and measurements from one recursive saturation run.</summary>
/// <remarks>
/// G. Ciardo, R. Marmorstein and R. Siminiceanu, “The Saturation Algorithm for Symbolic State-Space
/// Exploration”, International Journal on Software Tools for Technology Transfer 8, 2006, pp. 4–25.
/// The result owns one external reference to its root. Dispose it when finished with a shared manager.
/// </remarks>
public sealed class RecursiveSaturationResult : IDisposable
{
    private bool _disposed;

    internal RecursiveSaturationResult(BddManager manager, int root, int[] current, BigInteger count,
        long saturationCalls, long fireCalls, long cacheHits, TimeSpan elapsed)
    {
        Manager = manager;
        ReachableStatesBdd = manager.AddRef(root);
        CurrentVariables = Array.AsReadOnly(current);
        StateCount = count;
        SaturationCalls = saturationCalls;
        FireCalls = fireCalls;
        CacheHits = cacheHits;
        Elapsed = elapsed;
    }

    /// <summary>Gets the manager owning <see cref="ReachableStatesBdd"/>.</summary>
    public BddManager Manager { get; }

    /// <summary>Gets the current-state variables in increasing BDD level order, including skipped levels.</summary>
    public IReadOnlyList<int> CurrentVariables { get; }

    /// <summary>Gets the reachable predicate over <see cref="CurrentVariables"/>, valid until disposal.</summary>
    /// <remarks>Call <see cref="BddManager.AddRef"/> to retain an independent reference beyond disposal.</remarks>
    public int ReachableStatesBdd { get; }

    /// <summary>Gets the exact number of reachable assignments, computed with <see cref="BddManager.SatCount"/>.</summary>
    public BigInteger StateCount { get; }

    /// <summary>Gets the number of recursive saturation invocations, including terminals and cache hits.</summary>
    public long SaturationCalls { get; }

    /// <summary>Gets the number of event firing invocations, including recursive relational products.</summary>
    public long FireCalls { get; }

    /// <summary>Gets the combined number of successful saturation and firing memo lookups.</summary>
    public long CacheHits { get; }

    /// <summary>Gets wall-clock time through the exact count, including encoding for the component overload.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>Releases the result's external BDD reference once, without disposing the manager.</summary>
    /// <remarks>Subsequent calls have no effect. Use the same thread as for the manager.</remarks>
    public void Dispose()
    {
        if (_disposed) return;
        Manager.DelRef(ReachableStatesBdd);
        _disposed = true;
    }
}

/// <summary>Computes forward reachability by bottom-up, level-local saturation of reduced ordered BDDs.</summary>
/// <remarks>
/// G. Ciardo, G. Lüttgen and R. Siminiceanu, “Saturation: An Efficient Iteration Strategy for Symbolic
/// State-Space Generation”, TACAS 2001, LNCS 2031, pp. 328–342; G. Ciardo, R. Marmorstein and
/// R. Siminiceanu, “The Saturation Algorithm for Symbolic State-Space Exploration”, International Journal
/// on Software Tools for Technology Transfer 8, 2006, pp. 4–25. Here each Boolean state bit is one logical
/// level. A level skipped by BDD reduction has two identical cofactors, not an absent event partition.
/// </remarks>
public sealed class RecursiveSaturationEngine
{
    private readonly BddManager _manager;

    /// <summary>Creates an engine for low-level reachability on an existing BDD manager.</summary>
    /// <param name="manager">Manager that owns all input and output node handles.</param>
    /// <remarks>Each call uses fresh event partitions and caches. The manager is not thread-safe.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="manager"/> is null.</exception>
    public RecursiveSaturationEngine(BddManager manager) =>
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));

    /// <summary>Computes the least set containing the initial states and closed under all event relations.</summary>
    /// <param name="initialStatesBdd">Initial predicate over current variables only.</param>
    /// <param name="eventTransitionBdds">Local transition relations, one per event, in firing order within a level.</param>
    /// <param name="currentVars">Distinct current-state variables, in any order.</param>
    /// <param name="nextVars">Distinct next-state variables paired by array position and disjoint from current variables.</param>
    /// <returns>A referenced reachable-state BDD, exact count and execution metrics.</returns>
    /// <remarks>
    /// Each event reads the current bits in its support and writes the bits whose next variables occur in
    /// that support. Other bits stutter, including read-only guards. This convention admits sparse local
    /// relations as well as explicit frame equalities. Within a relation, a branch skipping a written bit
    /// allows both values. Inputs must be live at entry; the engine does not consume caller references.
    /// </remarks>
    /// <exception cref="ArgumentNullException">A collection or mapping is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A variable index or BDD handle is invalid.</exception>
    /// <exception cref="ArgumentException">Mappings overlap, lengths differ, or a predicate uses an unmapped variable.</exception>
    public RecursiveSaturationResult ComputeReachable(int initialStatesBdd, IReadOnlyList<int> eventTransitionBdds,
        int[] currentVars, int[] nextVars) =>
        Compute(initialStatesBdd, eventTransitionBdds, currentVars, nextVars, Stopwatch.StartNew());

    /// <summary>Saturates the synchronous product of deterministic components without enumerating it.</summary>
    /// <param name="components">Nonempty collection of automata, in variable block order.</param>
    /// <returns>The reachable predicate and its manager, exact count and execution metrics.</returns>
    /// <remarks>
    /// Uses the natural order of <see cref="SymbolicSynthesisEngine"/>: initial state code zero, then remaining
    /// states in enumeration order, most significant bit first, even current and adjacent odd next variables.
    /// All events fire irrespective of controllability or marking. An empty component gives an empty product.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The collection or a component is null.</exception>
    /// <exception cref="ArgumentException">There are no components.</exception>
    public static RecursiveSaturationResult ComputeReachable(IEnumerable<DFA> components)
    {
        var timer = Stopwatch.StartNew();
        if (components == null) throw new ArgumentNullException(nameof(components));
        var models = components.ToArray();
        if (models.Length == 0) throw new ArgumentException("At least one component is required.", nameof(components));
        if (models.Any(c => c == null)) throw new ArgumentNullException(nameof(components));
        return SymbolicSynthesisEngine.SaturateComponents(models, timer);
    }

    internal RecursiveSaturationResult Compute(int initialStatesBdd, IReadOnlyList<int> eventTransitionBdds,
        int[] currentVars, int[] nextVars, Stopwatch timer)
    {
        if (eventTransitionBdds == null) throw new ArgumentNullException(nameof(eventTransitionBdds));
        if (currentVars == null) throw new ArgumentNullException(nameof(currentVars));
        if (nextVars == null) throw new ArgumentNullException(nameof(nextVars));
        if (currentVars.Length != nextVars.Length)
            throw new ArgumentException("Each current variable needs a next variable.", nameof(nextVars));

        var current = (int[])currentVars.Clone();
        var next = (int[])nextVars.Clone();
        Array.Sort(current, next);
        var levels = new Dictionary<int, int>();
        for (var i = 0; i < current.Length; i++)
        {
            if ((uint)current[i] >= (uint)_manager.VariableCount) throw new ArgumentOutOfRangeException(nameof(currentVars));
            if ((uint)next[i] >= (uint)_manager.VariableCount) throw new ArgumentOutOfRangeException(nameof(nextVars));
            if (!levels.TryAdd(current[i], i) || !levels.TryAdd(next[i], i))
                throw new ArgumentException("Variable pairs must be disjoint and unique.");
        }
        foreach (var v in _manager.SupportVariables(initialStatesBdd))
            if (!levels.TryGetValue(v, out var i) || current[i] != v)
                throw new ArgumentException("The initial predicate must use current variables only.", nameof(initialStatesBdd));

        var run = new Run(_manager, current, next);
        try
        {
            foreach (var relation in eventTransitionBdds) run.Partition(relation, levels);
            return run.Execute(initialStatesBdd, timer);
        }
        finally
        {
            run.ReleaseRoots();
        }
    }

    private sealed class EventRelation
    {
        internal readonly int Root;
        internal readonly HashSet<int> Writes;
        internal readonly int Last;
        internal readonly Dictionary<(int Level, int Node, int Relation), int> Products = new();

        internal EventRelation(int root, HashSet<int> writes, int last)
        {
            Root = root;
            Writes = writes;
            Last = last;
        }
    }

    private sealed class Run
    {
        private readonly BddManager _bdd;
        private readonly int[] _current;
        private readonly int[] _next;
        private readonly List<EventRelation>[] _atLevel;
        private readonly Dictionary<(int Level, int Node), int> _saturated = new();
        private readonly HashSet<int> _roots = new();
        private long _saturationCalls;
        private long _fireCalls;
        private long _hits;

        internal Run(BddManager bdd, int[] current, int[] next)
        {
            _bdd = bdd;
            _current = current;
            _next = next;
            _atLevel = new List<EventRelation>[current.Length];
        }

        // Keys as well as values must stay live: the manager can recycle a handle on any allocation.
        private int Keep(int node)
        {
            if (node > BddManager.True && _roots.Add(node)) _bdd.AddRef(node);
            return node;
        }

        internal void ReleaseRoots()
        {
            foreach (var root in _roots) _bdd.DelRef(root);
        }

        internal void Partition(int relation, Dictionary<int, int> levels)
        {
            var top = _current.Length;
            var last = -1;
            var writes = new HashSet<int>();
            foreach (var variable in _bdd.SupportVariables(relation))
            {
                if (!levels.TryGetValue(variable, out var level))
                    throw new ArgumentException($"Event relation uses unmapped variable {variable}.", nameof(relation));
                top = Math.Min(top, level);
                last = Math.Max(last, level);
                if (_next[level] == variable) writes.Add(level);
            }
            // False, identity and pure guards add no states.
            if (writes.Count == 0) return;
            (_atLevel[top] ??= new List<EventRelation>()).Add(new EventRelation(Keep(relation), writes, last));
        }

        internal RecursiveSaturationResult Execute(int initial, Stopwatch timer)
        {
            var root = Saturate(Keep(initial), 0);
            var count = _bdd.SatCount(root, _current);
            return new RecursiveSaturationResult(_bdd, root, _current, count, _saturationCalls, _fireCalls, _hits,
                timer.Elapsed);
        }

        private int Child(int node, int level, bool high)
        {
            if (_bdd.VariableOf(node) != _current[level]) return node;
            return high ? _bdd.High(node) : _bdd.Low(node);
        }

        private int Join(int level, int low, int high) =>
            low == high ? low : Keep(_bdd.Ite(_bdd.Var(_current[level]), high, low));

        private int Saturate(int node, int level)
        {
            _saturationCalls++;
            if (_bdd.IsTerminal(node)) return node;
            var key = (level, node);
            if (_saturated.TryGetValue(key, out var cached))
            {
                _hits++;
                return cached;
            }

            var low = Saturate(Child(node, level, false), level + 1);
            var high = Saturate(Child(node, level, true), level + 1);
            var result = Join(level, low, high);
            var events = _atLevel[level];
            if (events != null)
            {
                int before;
                do
                {
                    before = result;
                    foreach (var edge in events)
                    {
                        if (result == BddManager.True) break;
                        var image = Fire(result, edge, edge.Root, level);
                        // A union of sets closed under all deeper events is itself closed.
                        result = Keep(_bdd.Or(result, image));
                    }
                } while (result != before);
            }
            _saturated[key] = result;
            return result;
        }

        private int Fire(int node, EventRelation edge, int relation, int level)
        {
            _fireCalls++;
            if (node == BddManager.False || relation == BddManager.False) return BddManager.False;
            if (level > edge.Last) return node;
            var key = (level, node, relation);
            if (edge.Products.TryGetValue(key, out var cached))
            {
                _hits++;
                return cached;
            }

            // Boolean relational product: for each destination bit j, existentially sum the two
            // source branches i against R[i,j]. Non-written bits have only the diagonal i == j.
            // Use the original write set even if reduction removed a next bit in this cofactor.
            var writes = edge.Writes.Contains(level);
            int Destination(bool j)
            {
                var column = writes ? Keep(_bdd.Restrict(relation, _next[level], j)) : relation;
                if (column == BddManager.False) return BddManager.False;
                int From(bool i)
                {
                    var source = Child(node, level, i);
                    if (source == BddManager.False) return BddManager.False;
                    var subrelation = Keep(_bdd.Restrict(column, _current[level], i));
                    return Fire(source, edge, subrelation, level + 1);
                }

                var targets = writes ? Keep(_bdd.Or(From(false), From(true))) : From(j);
                return Saturate(targets, level + 1);
            }

            var image = Join(level, Destination(false), Destination(true));
            edge.Products[key] = image;
            return image;
        }
    }
}

internal sealed partial class SymbolicSynthesisEngine
{
    // Use exactly the ordinary symbolic DFA state codes and local transition relations, but no synthesis.
    internal static RecursiveSaturationResult SaturateComponents(DFA[] components, Stopwatch timer)
    {
        var options = new SymbolicSynthesisOptions { VariableOrder = SymbolicVariableOrder.Natural };
        var model = new SymbolicSynthesisEngine(components, Array.Empty<DFA>(), options, null);
        var initial = model._anyEmptyAutomaton ? BddManager.False : model.BuildInitialPredicate();
        for (var e = 0; e < model._events.Length; e++)
        {
            model._bdd.DelRef(model._curCube[e]);
            model._bdd.DelRef(model._nextCube[e]);
            if (!model._anyEmptyAutomaton)
                model._transitions[e] = model.BuildComponentGroupTransition(model._plantInvolved[e], e);
        }
        var next = model._allCurrentVars.Select(v => v + 1).ToArray();
        var result = new RecursiveSaturationEngine(model._bdd).Compute(initial, model._transitions,
            model._allCurrentVars, next, timer);
        model._bdd.DelRef(initial);
        foreach (var relation in model._transitions) model._bdd.DelRef(relation);
        return result;
    }
}
