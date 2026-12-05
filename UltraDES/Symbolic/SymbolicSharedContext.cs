using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UltraDES.Symbolic;

/// <summary>
/// Distinguishes the role of an automaton in a shared symbolic synthesis context, since the same
/// <see cref="DeterministicFiniteAutomaton"/> instance may appear as both a plant and a specification
/// (for example, an uncovered plant acting as its own specification).
/// </summary>
internal enum AutomatonRole : byte
{
    Plant = 0,
    Specification = 1
}

/// <summary>
/// Shared BDD manager, global variable allocation, and renaming cache for a single
/// <see cref="DeterministicFiniteAutomaton.CompositionalModularSymbolicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>
/// run when <see cref="SymbolicSynthesisOptions.ShareBddManagerAcrossModules"/> is enabled.
/// </summary>
internal sealed class SymbolicSharedContext
{
    private readonly Dictionary<BlockKey, AutomatonBlock> _blocks;
    private readonly Dictionary<int[], int> _swapRenamingCache;

    public SymbolicSharedContext(
        DeterministicFiniteAutomaton[] plants,
        IEnumerable<DeterministicFiniteAutomaton> specifications,
        SymbolicSynthesisOptions options)
    {
        if (options.StateExclusionApplication != StateExclusionApplication.Efficient &&
            options.StateExclusionApplication != StateExclusionApplication.Naive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.StateExclusionApplication,
                "Unsupported state exclusion application mode.");
        }

        if (options.ReachabilityAlgorithm != SymbolicReachabilityAlgorithm.Legacy &&
            options.ReachabilityAlgorithm != SymbolicReachabilityAlgorithm.Chaining &&
            options.ReachabilityAlgorithm != SymbolicReachabilityAlgorithm.Saturation)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.ReachabilityAlgorithm,
                "Unsupported reachability algorithm.");
        }

        _blocks = new Dictionary<BlockKey, AutomatonBlock>();
        var blockList = new List<AutomatonBlock>();

        var eventList = new List<AbstractEvent>();
        var eventToIndex = new Dictionary<AbstractEvent, int>();
        var eventBlockLists = new List<List<int>>();

        void AddBlock(DeterministicFiniteAutomaton aut, AutomatonRole role)
        {
            var key = new BlockKey(aut, role);
            if (_blocks.ContainsKey(key)) return;

            var globalIndex = blockList.Count;
            var block = ExtractBlock(aut, role, globalIndex, eventList, eventToIndex, eventBlockLists);
            _blocks[key] = block;
            blockList.Add(block);
        }

        for (var i = 0; i < plants.Length; i++)
            AddBlock(plants[i], AutomatonRole.Plant);

        foreach (var spec in specifications)
            AddBlock(spec, AutomatonRole.Specification);

        var blockCount = blockList.Count;
        var globalEventAutomata = new int[eventBlockLists.Count][];
        for (var e = 0; e < eventBlockLists.Count; e++)
            globalEventAutomata[e] = eventBlockLists[e].ToArray();

        var (globalOrder, variableOrderUsed, globalWes) =
            SymbolicVariableOrdering.ComputeOrder(blockCount, globalEventAutomata, options.VariableOrder);

        var totalVars = 0;
        for (var pos = 0; pos < blockCount; pos++)
        {
            var block = blockList[globalOrder[pos]];
            block.GlobalPosition = pos;
            block.FirstVar = totalVars;
            totalVars += 2 * block.BitCount;
        }

        VariableOrderUsed = variableOrderUsed;
        GlobalWeightedEventSpan = globalWes;
        Manager = new BddManager(totalVars, options.InitialNodeCapacity, options.CacheSize, options.MaxCacheSize)
        {
            ExactPeakTracking = options.ExactPeakTracking
        };

        _swapRenamingCache = new Dictionary<int[], int>(IntArrayEqualityComparer.Instance);
    }

    public BddManager Manager { get; }

    public SymbolicVariableOrder VariableOrderUsed { get; }

    public double GlobalWeightedEventSpan { get; }

    public AutomatonBlock GetBlock(DeterministicFiniteAutomaton automaton, AutomatonRole role) =>
        _blocks[new BlockKey(automaton, role)];

    public int GetOrCreateSwapRenaming(List<int> curVars)
    {
        int[] key;
        if (curVars.Count == 0)
        {
            key = Array.Empty<int>();
        }
        else
        {
            key = curVars.ToArray();
            Array.Sort(key);

            // Deduplicate in case a duplicate automaton reference appeared twice in the same role.
            var uniqueCount = 1;
            for (var i = 1; i < key.Length; i++)
            {
                if (key[i] != key[uniqueCount - 1])
                    key[uniqueCount++] = key[i];
            }

            if (uniqueCount != key.Length)
                Array.Resize(ref key, uniqueCount);
        }

        if (_swapRenamingCache.TryGetValue(key, out var renamingId))
            return renamingId;

        var swapMap = new Dictionary<int, int>(key.Length * 2);
        for (var i = 0; i < key.Length; i++)
        {
            var x = key[i];
            var xp = x + 1;
            swapMap[x] = xp;
            swapMap[xp] = x;
        }

        renamingId = Manager.CreateRenaming(swapMap);
        _swapRenamingCache[key] = renamingId;
        return renamingId;
    }

    private static AutomatonBlock ExtractBlock(
        DeterministicFiniteAutomaton aut,
        AutomatonRole role,
        int globalIndex,
        List<AbstractEvent> globalEventList,
        Dictionary<AbstractEvent, int> globalEventToIndex,
        List<List<int>> globalEventBlockLists)
    {
        var init = aut.InitialState;
        var map = new Dictionary<AbstractState, int>();
        var stateList = new List<AbstractState>();
        var isEmpty = init == null;

        if (init != null)
        {
            map[init] = 0;
            stateList.Add(init);
            foreach (var s in aut.States)
            {
                if (!map.ContainsKey(s))
                {
                    map[s] = stateList.Count;
                    stateList.Add(s);
                }
            }
        }

        var alphabetSet = new HashSet<AbstractEvent>();
        var alphabetList = new List<AbstractEvent>();

        void RegisterEvent(AbstractEvent ev)
        {
            if (!alphabetSet.Add(ev)) return;
            alphabetList.Add(ev);

            if (!globalEventToIndex.TryGetValue(ev, out var evIdx))
            {
                evIdx = globalEventList.Count;
                globalEventList.Add(ev);
                globalEventToIndex[ev] = evIdx;
                globalEventBlockLists.Add(new List<int>());
            }

            globalEventBlockLists[evIdx].Add(globalIndex);
        }

        foreach (var ev in aut.Events)
            RegisterEvent(ev);

        var transitionsByEvent = new Dictionary<AbstractEvent, Dictionary<int, int>>();
        foreach (var t in aut.Transitions)
        {
            RegisterEvent(t.Trigger);

            if (map.TryGetValue(t.Origin, out var origCode) && map.TryGetValue(t.Destination, out var destCode))
            {
                if (!transitionsByEvent.TryGetValue(t.Trigger, out var evTrans))
                {
                    evTrans = new Dictionary<int, int>();
                    transitionsByEvent[t.Trigger] = evTrans;
                }

                evTrans[origCode] = destCode;
            }
        }

        return new AutomatonBlock(
            aut,
            role,
            globalIndex,
            stateList.ToArray(),
            map,
            ComputeBitCount(stateList.Count),
            isEmpty,
            alphabetList.ToArray(),
            transitionsByEvent);
    }

    private static int ComputeBitCount(int stateCount)
    {
        if (stateCount <= 1) return 0;
        var bits = 0;
        long cap = 1;
        while (cap < stateCount)
        {
            cap <<= 1;
            bits++;
        }

        return bits;
    }

    internal readonly struct BlockKey : IEquatable<BlockKey>
    {
        public readonly DeterministicFiniteAutomaton Automaton;
        public readonly AutomatonRole Role;

        public BlockKey(DeterministicFiniteAutomaton automaton, AutomatonRole role)
        {
            Automaton = automaton;
            Role = role;
        }

        public bool Equals(BlockKey other) =>
            Role == other.Role && ReferenceEquals(Automaton, other.Automaton);

        public override bool Equals(object obj) => obj is BlockKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (RuntimeHelpers.GetHashCode(Automaton) * 397) ^ (int)Role;
            }
        }
    }

    internal sealed class AutomatonBlock
    {
        public AutomatonBlock(
            DeterministicFiniteAutomaton automaton,
            AutomatonRole role,
            int globalIndex,
            AbstractState[] states,
            Dictionary<AbstractState, int> stateToCode,
            int bitCount,
            bool isEmpty,
            AbstractEvent[] alphabet,
            Dictionary<AbstractEvent, Dictionary<int, int>> transitionsByEvent)
        {
            Automaton = automaton;
            Role = role;
            GlobalIndex = globalIndex;
            States = states;
            StateToCode = stateToCode;
            BitCount = bitCount;
            IsEmpty = isEmpty;
            Alphabet = alphabet;
            TransitionsByEvent = transitionsByEvent;
        }

        public DeterministicFiniteAutomaton Automaton { get; }

        public AutomatonRole Role { get; }

        public int GlobalIndex { get; }

        public int GlobalPosition { get; set; }

        public int FirstVar { get; set; }

        public AbstractState[] States { get; }

        public Dictionary<AbstractState, int> StateToCode { get; }

        public int BitCount { get; }

        public bool IsEmpty { get; }

        public AbstractEvent[] Alphabet { get; }

        public Dictionary<AbstractEvent, Dictionary<int, int>> TransitionsByEvent { get; }
    }

    private sealed class IntArrayEqualityComparer : IEqualityComparer<int[]>
    {
        public static readonly IntArrayEqualityComparer Instance = new IntArrayEqualityComparer();

        public bool Equals(int[] x, int[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < obj.Length; i++)
                    hash = hash * 31 + obj[i];
                return hash;
            }
        }
    }
}
