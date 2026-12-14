using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltraDES.Cif;
using UltraDES.Symbolic;

namespace UltraDES.Efa;

/// <summary>
/// Supervisor of an <see cref="EfaSystem"/> synthesized symbolically: the plant plus one BDD guard per controllable
/// event, with readable guard expressions.
/// </summary>
/// <remarks>
/// <para>
/// Produced by <see cref="EfaSystem.SymbolicSupervisor"/>. Locations and variables are encoded in BDD bits and the
/// maximally permissive controllable and nonblocking supervisor is computed by the symbolic fixpoint of the CIF engine
/// (Thuijsman, Hendriks and Reniers, DEDS 34, 2024, doi:10.1007/s10626-024-00403-4), which for EFA models is the
/// synthesis of Ouedraogo, Kumar, Malik and Åkesson, "Nonblocking and safe control of discrete-event systems modeled as
/// extended finite automata", IEEE T-ASE 8(3), 2011, pp. 560-569, doi:10.1109/TASE.2011.2124457.
/// </para>
/// <para>
/// Following Miremadi, Åkesson and Lennartson, "Extraction and representation of a supervisor using guards in extended
/// finite automata", WODES 2008, pp. 193-199, doi:10.1109/WODES.2008.4605944, the supervisor is represented by attaching
/// to every controllable event <c>e</c> the guard <c>G_e = N and pre_e(N)</c> (<c>N</c>: the controlled-behaviour
/// predicate). <see cref="GetGuard"/> turns each guard into a compact <see cref="EfaExpression"/> by using the states
/// that cannot occur in the controlled system as don't-cares.
/// </para>
/// </remarks>
public sealed class EfaSymbolicSupervisor
{
    private readonly EfaCompiledSystem _compiled;
    private readonly Dictionary<AbstractEvent, EfaGuard> _guards = new Dictionary<AbstractEvent, EfaGuard>();
    private readonly object _lock = new object();

    internal EfaSymbolicSupervisor(EfaSystem system, EfaCompiledSystem compiled, CifSymbolicSupervisor cif)
    {
        System = system;
        _compiled = compiled;
        CifSupervisor = cif;
    }

    /// <summary>Gets the system the supervisor was synthesized for.</summary>
    public EfaSystem System { get; }

    /// <summary>Gets the underlying CIF symbolic supervisor (BDD predicates, queries and statistics).</summary>
    public CifSymbolicSupervisor CifSupervisor { get; }

    /// <summary>Gets a value indicating whether no initial state survives synthesis (no supervisor exists).</summary>
    public bool IsEmpty => CifSupervisor.IsEmpty;

    /// <summary>Gets the number of states reachable in the controlled system.</summary>
    public BigInteger ReachableStates => CifSupervisor.ReachableStates;

    /// <summary>Gets the number of states satisfying the controlled-behaviour predicate <c>N</c> (reachable or not).</summary>
    public BigInteger ControlledBehaviorStates => CifSupervisor.ControlledBehaviorStates;

    /// <summary>Gets the synthesis statistics (BDD variables, peak nodes, time).</summary>
    public SymbolicSynthesisStatistics Statistics => CifSupervisor.Statistics;

    /// <summary>Gets the controllable events of the system, which are the events that carry supervisor guards.</summary>
    public IReadOnlyList<AbstractEvent> ControllableEvents => _compiled.Events.Where(e => e.IsControllable).ToList();

    /// <summary>Gets the initial state of the system.</summary>
    public EfaState InitialState => _compiled.ToState(_compiled.InitialValuation());

    /// <summary>
    /// Returns the supervisor guard of a controllable event in readable form (Miremadi, Åkesson and Lennartson,
    /// WODES 2008, doi:10.1109/WODES.2008.4605944).
    /// </summary>
    /// <param name="e">A controllable event of the system.</param>
    /// <returns>The guard (computed once and cached).</returns>
    /// <exception cref="ArgumentException"><paramref name="e"/> is not a controllable event of the system.</exception>
    /// <remarks>
    /// The readable <see cref="EfaGuard.Expression"/> is exact on the reachable states of the controlled system where the
    /// plant enables <paramref name="e"/>; elsewhere it may differ from the BDD guard, which never matters for the
    /// controlled behaviour. It is built by a multi-valued decision procedure over the variables in BDD order, grouping
    /// the values of each variable whose cofactors give the same sub-expression.
    /// </remarks>
    public EfaGuard GetGuard(AbstractEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        if (!_compiled.EventIndex.TryGetValue(e, out var idx) || !e.IsControllable)
            throw new ArgumentException($"'{e}' is not a controllable event of the system.", nameof(e));
        lock (_lock)
        {
            if (!_guards.TryGetValue(e, out var guard))
            {
                guard = new EfaGuard(this, e, idx);
                _guards[e] = guard;
            }
            return guard;
        }
    }

    /// <summary>Returns the guards of all controllable events.</summary>
    /// <returns>A new dictionary from event to guard.</returns>
    public IReadOnlyDictionary<AbstractEvent, EfaGuard> Guards() => ControllableEvents.ToDictionary(e => e, GetGuard);

    /// <summary>Determines whether a state satisfies the controlled-behaviour predicate <c>N</c>.</summary>
    /// <param name="state">A global state covering every automaton and variable.</param>
    /// <returns><c>true</c> if the state is allowed.</returns>
    public bool IsAllowed(EfaState state) => CifSupervisor.IsAllowed(ToValuation(state));

    /// <summary>Determines whether a state is reachable in the controlled system.</summary>
    /// <param name="state">A global state covering every automaton and variable.</param>
    /// <returns><c>true</c> if reachable under supervision.</returns>
    public bool IsReachable(EfaState state) => CifSupervisor.IsReachable(ToValuation(state));

    /// <summary>Determines whether event <paramref name="e"/> is enabled in the controlled system at a state.</summary>
    /// <param name="state">A global state covering every automaton and variable.</param>
    /// <param name="e">An event of the system.</param>
    /// <returns><c>true</c> if the state is allowed and <paramref name="e"/> can occur there under supervision.</returns>
    public bool IsEnabled(EfaState state, AbstractEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        if (!_compiled.EventIndex.TryGetValue(e, out var idx)) return false;
        return CifSupervisor.IsEnabled(ToValuation(state), CifSupervisor.Model.Events[idx]);
    }

    /// <summary>
    /// Expands the controlled system into an explicit automaton (for validation against
    /// <see cref="EfaSystem.FlattenedMonolithicSupervisor"/>).
    /// </summary>
    /// <param name="maxStates">Maximum number of reachable states.</param>
    /// <returns>The controlled system as a <see cref="DeterministicFiniteAutomaton"/>.</returns>
    /// <exception cref="InvalidOperationException">The supervisor is empty or too large.</exception>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton(int maxStates = 1_000_000) =>
        CifSupervisor.ToDeterministicFiniteAutomaton(maxStates);

    internal EfaCompiledSystem Compiled => _compiled;

    internal int[] ToValuation(EfaState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        var val = new int[_compiled.SlotCount];
        for (var a = 0; a < _compiled.AutomatonCount; a++) val[a] = state.LocationIndex(_compiled.Automata[a]);
        for (var v = 0; v < _compiled.Variables.Length; v++) val[_compiled.AutomatonCount + v] = state[_compiled.Variables[v]];
        return val;
    }
}

/// <summary>
/// The supervisor guard of one controllable event of an <see cref="EfaSymbolicSupervisor"/>.
/// </summary>
/// <remarks>
/// Representation of Miremadi, Åkesson and Lennartson, "Extraction and representation of a supervisor using guards in
/// extended finite automata", WODES 2008, pp. 193-199, doi:10.1109/WODES.2008.4605944: the controlled system is the
/// plant in which <see cref="Event"/> may only occur when the guard holds. The care set is the set of states reachable
/// under supervision where the plant EFAs enable the event (source location current, guard and plant event conditions
/// true); there, <see cref="AllowedStates"/> are the states where the supervisor allows it and
/// <see cref="ForbiddenStates"/> those where it disables it. The guard therefore includes everything the specification
/// imposes on the event (specification guards, invariants, domain bounds and the synthesized restrictions), so the plant
/// EFAs, the specification EFAs as state observers and the guards together give the controlled system.
/// </remarks>
public sealed class EfaGuard
{
    private readonly EfaSymbolicSupervisor _owner;
    private readonly int _eventIndex;
    private readonly int[] _order;
    private readonly int _allowed;
    private readonly int _forbidden;
    private readonly int _exact;

    internal EfaGuard(EfaSymbolicSupervisor owner, AbstractEvent e, int eventIndex)
    {
        _owner = owner;
        Event = e;
        _eventIndex = eventIndex;
        var cif = owner.CifSupervisor;
        var bdd = cif.Bdd;
        var c = owner.Compiled;

        _order = Enumerable.Range(0, c.SlotCount).Where(s => cif.BitCount[s] > 0).OrderBy(s => cif.FirstVar[s]).ToArray();

        _exact = bdd.AddRef(cif.ControllableGuardNode(eventIndex));
        if (cif.IsEmpty)
        {
            _allowed = BddManager.False;
            _forbidden = BddManager.False;
            Expression = EfaExpression.False;
            return;
        }

        var enabled = PlantEnabled(cif, c, eventIndex);
        var reach = cif.ReachableNode;
        var care = bdd.AddRef(bdd.And(reach, enabled));
        bdd.DelRef(enabled);
        _allowed = bdd.AddRef(bdd.And(care, _exact));
        _forbidden = bdd.AddRef(bdd.Diff(care, _exact));
        bdd.DelRef(care);

        var refs = new List<int>();
        var memo = new Dictionary<(int, int, int), EfaExpression>();
        try
        {
            Expression = Build(_allowed, _forbidden, 0, memo, refs);
        }
        finally
        {
            foreach (var r in refs) bdd.DelRef(r);
        }

        var vars = AllCurrentVariables();
        AllowedStateCount = bdd.SatCount(_allowed, vars);
        ForbiddenStateCount = bdd.SatCount(_forbidden, vars);
    }

    /// <summary>Gets the guarded controllable event.</summary>
    public AbstractEvent Event { get; }

    /// <summary>
    /// Gets the readable guard: exact on the care set (reachable states where the plant enables the event), simplified
    /// elsewhere. <see cref="EfaExpression.True"/> means the supervisor never disables the event.
    /// </summary>
    public EfaExpression Expression { get; }

    /// <summary>Gets a value indicating whether the supervisor never disables the event in the controlled system.</summary>
    public bool IsAlwaysTrue => Expression.Kind == EfaExpressionKind.Constant && Expression.Value != 0;

    /// <summary>Gets a value indicating whether the supervisor always disables the event in the controlled system.</summary>
    public bool IsAlwaysFalse => Expression.Kind == EfaExpressionKind.Constant && Expression.Value == 0;

    /// <summary>Gets the number of reachable controlled states where the plant enables the event and the guard allows it.</summary>
    public BigInteger AllowedStateCount { get; }

    /// <summary>Gets the number of reachable controlled states where the plant enables the event but the guard disables it.</summary>
    public BigInteger ForbiddenStateCount { get; }

    /// <summary>Evaluates the exact BDD guard <c>G_e = N and pre_e(N)</c> in a state.</summary>
    /// <param name="state">A global state covering every automaton and variable.</param>
    /// <returns><c>true</c> if the guard holds.</returns>
    public bool Holds(EfaState state)
    {
        var val = _owner.ToValuation(state);
        var cif = _owner.CifSupervisor;
        var assignment = new bool[cif.Bdd.VariableCount];
        for (var s = 0; s < val.Length; s++)
        {
            var bits = cif.BitCount[s];
            var code = val[s] - _owner.CifSupervisor.Model.Variables[s].Lower;
            for (var k = 0; k < bits; k++)
                assignment[cif.FirstVar[s] + 2 * k] = ((code >> (bits - 1 - k)) & 1) != 0;
        }
        return cif.Bdd.Evaluate(_exact, assignment);
    }

    /// <summary>
    /// Enumerates the reachable controlled states where the plant enables the event and the supervisor allows it (the
    /// "allowed valuations per location").
    /// </summary>
    /// <param name="maxCount">Maximum number of states returned.</param>
    /// <returns>The states, in BDD variable order.</returns>
    public IReadOnlyList<EfaState> AllowedStates(int maxCount = 10_000) => Enumerate(_allowed, maxCount);

    /// <summary>
    /// Enumerates the reachable controlled states where the plant enables the event but the supervisor disables it.
    /// </summary>
    /// <param name="maxCount">Maximum number of states returned.</param>
    /// <returns>The states, in BDD variable order.</returns>
    public IReadOnlyList<EfaState> ForbiddenStates(int maxCount = 10_000) => Enumerate(_forbidden, maxCount);

    /// <summary>Returns <c>event: [guard]</c>.</summary>
    /// <returns>The rendering.</returns>
    public override string ToString() => $"{Event}: [{Expression}]";

    // Plant enabling condition of the event: every plant automaton in whose alphabet the event is has an edge whose source
    // location is current and whose guard holds, and every plant event condition holds (plant state invariants on the
    // target are not included; where they block the event the guard is simply false). Returns a referenced handle.
    private static int PlantEnabled(CifSymbolicSupervisor cif, EfaCompiledSystem c, int eventIndex)
    {
        var bdd = cif.Bdd;
        var compiler = new CifBddExpressionCompiler(bdd, cif.BitCount, cif.FirstVar);
        var en = bdd.AddRef(BddManager.True);
        for (var a = 0; a < c.AutomatonCount; a++)
        {
            if (c.AutomatonRoles[a] != EfaRole.Plant || !c.InAlphabet[a][eventIndex]) continue;
            var any = bdd.AddRef(BddManager.False);
            foreach (var edge in c.Edges[a][eventIndex])
            {
                var loc = compiler.EncodeVarValue(c.CifVariables[a], edge.Source, isNext: false);
                var guard = compiler.CompileBool(edge.Guard);
                var both = bdd.AddRef(bdd.And(loc, guard));
                bdd.DelRef(loc);
                bdd.DelRef(guard);
                var next = bdd.AddRef(bdd.Or(any, both));
                bdd.DelRef(both);
                bdd.DelRef(any);
                any = next;
            }
            var conj = bdd.AddRef(bdd.And(en, any));
            bdd.DelRef(any);
            bdd.DelRef(en);
            en = conj;
        }
        foreach (var condition in c.PlantConditions[eventIndex])
        {
            var p = compiler.CompileBool(condition);
            var conj = bdd.AddRef(bdd.And(en, p));
            bdd.DelRef(p);
            bdd.DelRef(en);
            en = conj;
        }
        return en;
    }

    private int[] AllCurrentVariables()
    {
        var cif = _owner.CifSupervisor;
        var list = new List<int>();
        for (var s = 0; s < cif.BitCount.Length; s++)
            for (var k = 0; k < cif.BitCount[s]; k++) list.Add(cif.FirstVar[s] + 2 * k);
        list.Sort();
        return list.ToArray();
    }

    private int Cofactor(int f, int slot, int code, List<int> refs)
    {
        var cif = _owner.CifSupervisor;
        var bdd = cif.Bdd;
        var bits = cif.BitCount[slot];
        var cur = bdd.AddRef(f);
        for (var k = 0; k < bits; k++)
        {
            var next = bdd.AddRef(bdd.Restrict(cur, cif.FirstVar[slot] + 2 * k, ((code >> (bits - 1 - k)) & 1) != 0));
            bdd.DelRef(cur);
            cur = next;
        }
        refs.Add(cur);
        return cur;
    }

    private (int Lower, int Upper) Domain(int slot)
    {
        var v = _owner.CifSupervisor.Model.Variables[slot];
        return (v.Lower, v.Upper);
    }

    private EfaExpression SlotExpression(int slot)
    {
        var c = _owner.Compiled;
        return slot < c.AutomatonCount ? EfaExpression.LocationOf(c.Automata[slot]) : c.Variables[slot - c.AutomatonCount];
    }

    private EfaExpression Build(int allowed, int forbidden, int k, Dictionary<(int, int, int), EfaExpression> memo, List<int> refs)
    {
        if (forbidden == BddManager.False) return EfaExpression.True;
        if (allowed == BddManager.False) return EfaExpression.False;
        if (k >= _order.Length) return EfaExpression.True; // Unreachable when allowed and forbidden are disjoint.
        if (memo.TryGetValue((allowed, forbidden, k), out var cached)) return cached;

        var slot = _order[k];
        var (lower, upper) = Domain(slot);
        var cofactors = new List<(int Value, int A, int F)>();
        var independent = true;
        for (var v = lower; v <= upper; v++)
        {
            var a = Cofactor(allowed, slot, v - lower, refs);
            var f = Cofactor(forbidden, slot, v - lower, refs);
            cofactors.Add((v, a, f));
            if (a != cofactors[0].A || f != cofactors[0].F) independent = false;
        }

        EfaExpression result;
        if (independent)
        {
            result = Build(cofactors[0].A, cofactors[0].F, k + 1, memo, refs);
        }
        else
        {
            var dontCare = new List<int>();
            var groups = new List<(EfaExpression Sub, List<int> Values)>();
            var byText = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (value, a, f) in cofactors)
            {
                if (a == BddManager.False && f == BddManager.False) { dontCare.Add(value); continue; }
                var sub = Build(a, f, k + 1, memo, refs);
                var text = sub.ToString();
                if (!byText.TryGetValue(text, out var gi))
                {
                    gi = groups.Count;
                    byText[text] = gi;
                    groups.Add((sub, new List<int>()));
                }
                groups[gi].Values.Add(value);
            }

            if (groups.Count == 1)
            {
                result = groups[0].Sub;
            }
            else
            {
                // Don't-care values join the "true" group (or the largest non-false group) to give simpler value sets.
                var target = groups.FindIndex(g => g.Sub.Kind == EfaExpressionKind.Constant && g.Sub.Value != 0);
                if (target < 0)
                {
                    var best = -1;
                    for (var g = 0; g < groups.Count; g++)
                        if (!(groups[g].Sub.Kind == EfaExpressionKind.Constant && groups[g].Sub.Value == 0) &&
                            (best < 0 || groups[g].Values.Count > groups[best].Values.Count))
                            best = g;
                    target = best;
                }
                if (target >= 0) groups[target].Values.AddRange(dontCare);

                var terms = new List<EfaExpression>();
                var slotExpr = SlotExpression(slot);
                foreach (var (sub, values) in groups)
                {
                    if (sub.Kind == EfaExpressionKind.Constant && sub.Value == 0) continue;
                    var condition = values.Count == upper - lower + 1 ? EfaExpression.True : slotExpr.In(values);
                    terms.Add(EfaExpression.And(condition, sub));
                }
                result = EfaExpression.Or(terms.ToArray());
            }
        }

        memo[(allowed, forbidden, k)] = result;
        return result;
    }

    private IReadOnlyList<EfaState> Enumerate(int root, int maxCount)
    {
        if (maxCount < 0) throw new ArgumentOutOfRangeException(nameof(maxCount));
        var result = new List<EfaState>();
        var c = _owner.Compiled;
        var cif = _owner.CifSupervisor;
        var all = Enumerable.Range(0, c.SlotCount).OrderBy(s => cif.BitCount[s] > 0 ? cif.FirstVar[s] : -1).ToArray();
        var val = new int[c.SlotCount];
        var refs = new List<int>();
        try
        {
            void Rec(int f, int k)
            {
                if (result.Count >= maxCount || f == BddManager.False) return;
                if (k == all.Length) { result.Add(c.ToState((int[])val.Clone())); return; }
                var slot = all[k];
                var (lower, upper) = Domain(slot);
                if (cif.BitCount[slot] == 0) { val[slot] = lower; Rec(f, k + 1); return; }
                for (var v = lower; v <= upper && result.Count < maxCount; v++)
                {
                    val[slot] = v;
                    Rec(Cofactor(f, slot, v - lower, refs), k + 1);
                }
            }
            Rec(root, 0);
        }
        finally
        {
            foreach (var r in refs) cif.Bdd.DelRef(r);
        }
        return result;
    }
}
