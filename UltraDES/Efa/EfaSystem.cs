using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using UltraDES.Cif;
using UltraDES.Symbolic;

namespace UltraDES.Efa;

/// <summary>
/// Supervisory control role of an extended finite automaton or predicate in an <see cref="EfaSystem"/>.
/// </summary>
public enum EfaRole
{
    /// <summary>Part of the plant (the uncontrolled system).</summary>
    Plant,
    /// <summary>Part of the specification (the requirements the supervisor must enforce).</summary>
    Specification
}

/// <summary>
/// A system of extended finite automata (EFAs) sharing global bounded variables, each acting as plant or specification,
/// together with optional state invariants and event conditions. Provides flattening into ordinary automata and both
/// supervisor synthesis approaches: by flattening and symbolically with guards.
/// </summary>
/// <remarks>
/// <para>
/// <b>Semantics (synchronous composition of EFAs).</b> Following Sköldstam, Åkesson and Fabian, "Modeling of discrete
/// event systems using finite automata with variables", 46th IEEE Conference on Decision and Control, 2007,
/// pp. 3387-3392, doi:10.1109/CDC.2007.4434894, a global state is a location of every EFA plus a value of every variable.
/// An event occurs when every EFA whose alphabet contains it has an enabled transition (source location current and
/// guard true); the participating EFAs move together, all update right-hand sides are evaluated in the source state, and
/// unassigned variables keep their values. Two synchronizing transitions that assign the same variable must assign the
/// same value (otherwise the joint step is impossible); to keep this well defined, when several EFAs assign a variable on
/// the same event, every one of their transitions on that event must assign it.
/// </para>
/// <para>
/// <b>Roles.</b> Plant EFAs, plant state invariants and plant event conditions describe what can physically happen; they
/// may only refer to plant variables (variables updated by plants, or never updated and read by a plant) and plant
/// locations. Specification EFAs, invariants and conditions describe what is allowed and may refer to everything. Every
/// event of a specification must belong to some plant alphabet. An update that leaves a variable's domain counts as a
/// specification violation (the CIF convention), so a plant transition with such an update is disabled by the supervisor,
/// or makes its source state bad when the event is uncontrollable.
/// </para>
/// <para>
/// <b>Synthesis.</b> <see cref="FlattenedMonolithicSupervisor"/> expands the system into automata over
/// (location, valuation) pairs and reuses <see cref="DeterministicFiniteAutomaton.MonolithicSupervisor"/>.
/// <see cref="SymbolicSupervisor"/> encodes locations and variables in BDD bits and runs the symbolic fixpoint of the
/// CIF data-based synthesis engine (Thuijsman, Hendriks and Reniers, "Reducing the computational effort of symbolic
/// supervisor synthesis", Discrete Event Dynamic Systems 34, 2024, pp. 689-732, doi:10.1007/s10626-024-00403-4), which
/// computes the maximally permissive, controllable and nonblocking supervisor of EFA models in the sense of Ouedraogo,
/// Kumar, Malik and Åkesson, "Nonblocking and safe control of discrete-event systems modeled as extended finite
/// automata", IEEE Transactions on Automation Science and Engineering 8(3), 2011, pp. 560-569,
/// doi:10.1109/TASE.2011.2124457. The result is the plant plus one guard per controllable event, which
/// <see cref="EfaSymbolicSupervisor.GetGuard"/> returns in readable form (Miremadi, Åkesson and Lennartson, "Extraction
/// and representation of a supervisor using guards in extended finite automata", WODES 2008, pp. 193-199,
/// doi:10.1109/WODES.2008.4605944). Both approaches give the same controlled language.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var system = new EfaSystem()
///     .AddPlant(machine1).AddPlant(machine2)
///     .AddSpecification(bufferSpec);
/// DeterministicFiniteAutomaton explicitSup = system.FlattenedMonolithicSupervisor();
/// EfaSymbolicSupervisor symbolicSup = system.SymbolicSupervisor();
/// Console.WriteLine(symbolicSup.GetGuard(start1));
/// </code>
/// </example>
public sealed partial class EfaSystem
{
    private readonly List<ExtendedFiniteAutomaton> _plants = new List<ExtendedFiniteAutomaton>();
    private readonly List<ExtendedFiniteAutomaton> _specifications = new List<ExtendedFiniteAutomaton>();
    private readonly List<EfaVariable> _declaredVariables = new List<EfaVariable>();
    private readonly List<(EfaRole Role, EfaExpression Predicate)> _stateInvariants = new List<(EfaRole, EfaExpression)>();
    private readonly List<(EfaRole Role, AbstractEvent Event, EfaExpression Predicate)> _eventConditions = new List<(EfaRole, AbstractEvent, EfaExpression)>();
    private readonly List<EfaExpression> _markingConditions = new List<EfaExpression>();

    /// <summary>Creates an empty system.</summary>
    public EfaSystem()
    {
    }

    /// <summary>Creates a system with the given plants and specifications.</summary>
    /// <param name="plants">The extended finite automata that model the plant.</param>
    /// <param name="specifications">The extended finite automata that model the specifications.</param>
    public EfaSystem(IEnumerable<ExtendedFiniteAutomaton> plants, IEnumerable<ExtendedFiniteAutomaton> specifications)
    {
        foreach (var p in plants ?? throw new ArgumentNullException(nameof(plants))) AddPlant(p);
        foreach (var s in specifications ?? throw new ArgumentNullException(nameof(specifications))) AddSpecification(s);
    }

    /// <summary>Gets the plant EFAs.</summary>
    public IReadOnlyList<ExtendedFiniteAutomaton> Plants => _plants;

    /// <summary>Gets the specification EFAs.</summary>
    public IReadOnlyList<ExtendedFiniteAutomaton> Specifications => _specifications;

    /// <summary>Gets all EFAs, plants first.</summary>
    public IReadOnlyList<ExtendedFiniteAutomaton> Automata => _plants.Concat(_specifications).ToList();

    /// <summary>
    /// Gets the variables of the system: those declared with <see cref="AddVariable"/> and those referenced by
    /// transitions, invariants, event conditions and marking conditions, in order of first occurrence.
    /// </summary>
    public IReadOnlyList<EfaVariable> Variables
    {
        get
        {
            var result = new List<EfaVariable>();
            var seen = new HashSet<EfaVariable>();
            void Add(EfaVariable v) { if (seen.Add(v)) result.Add(v); }
            void AddExpr(EfaExpression e) { foreach (var v in e.ReferencedVariables()) Add(v); }
            foreach (var v in _declaredVariables) Add(v);
            foreach (var a in _plants.Concat(_specifications))
                foreach (var t in a.Transitions)
                {
                    AddExpr(t.Guard);
                    foreach (var u in t.Updates) { Add(u.Variable); AddExpr(u.Value); }
                }
            foreach (var i in _stateInvariants) AddExpr(i.Predicate);
            foreach (var c in _eventConditions) AddExpr(c.Predicate);
            foreach (var m in _markingConditions) AddExpr(m);
            return result;
        }
    }

    /// <summary>Gets the events of the system (the union of the alphabets), in order of first occurrence.</summary>
    public IReadOnlyList<AbstractEvent> Events => _plants.Concat(_specifications).SelectMany(a => a.Alphabet).Distinct().ToList();

    /// <summary>Gets the size of the full state space: the product of all location counts and variable domain sizes.</summary>
    public BigInteger StateSpaceSize =>
        Automata.Aggregate(BigInteger.One, (acc, a) => acc * a.Locations.Count) *
        Variables.Aggregate(BigInteger.One, (acc, v) => acc * v.DomainSize);

    /// <summary>Adds a plant EFA.</summary>
    /// <param name="automaton">The automaton; not already in the system.</param>
    /// <returns>This system, for chaining.</returns>
    public EfaSystem AddPlant(ExtendedFiniteAutomaton automaton)
    {
        CheckNew(automaton);
        _plants.Add(automaton);
        return this;
    }

    /// <summary>Adds a specification EFA.</summary>
    /// <param name="automaton">The automaton; not already in the system.</param>
    /// <returns>This system, for chaining.</returns>
    public EfaSystem AddSpecification(ExtendedFiniteAutomaton automaton)
    {
        CheckNew(automaton);
        _specifications.Add(automaton);
        return this;
    }

    /// <summary>Declares a variable explicitly (needed only for variables that no expression references).</summary>
    /// <param name="variable">The variable to declare in the system. Must not be <see langword="null"/>.</param>
    /// <returns>This system, for chaining.</returns>
    public EfaSystem AddVariable(EfaVariable variable)
    {
        if (variable == null) throw new ArgumentNullException(nameof(variable));
        if (!_declaredVariables.Contains(variable)) _declaredVariables.Add(variable);
        return this;
    }

    /// <summary>
    /// Adds a state invariant: a plant invariant restricts the states the plant can be in (transitions into violating
    /// states do not exist), and a specification invariant forbids states (they must be avoided by the supervisor).
    /// </summary>
    /// <param name="role">Whether the invariant describes the plant or states a specification requirement.</param>
    /// <param name="predicate">A Boolean expression over variables and locations.</param>
    /// <returns>This system, for chaining.</returns>
    /// <remarks>
    /// Specification invariants are the forbidden-state specifications of Ouedraogo et al. (IEEE T-ASE 2011,
    /// doi:10.1109/TASE.2011.2124457) and the CIF requirement state invariants.
    /// </remarks>
    public EfaSystem AddStateInvariant(EfaRole role, EfaExpression predicate)
    {
        RequirePredicate(predicate);
        _stateInvariants.Add((role, predicate));
        return this;
    }

    /// <summary>
    /// Adds an event condition (CIF state-event invariant <c>e needs P</c>): event <paramref name="e"/> may occur only in
    /// states satisfying <paramref name="predicate"/>. With <see cref="EfaRole.Plant"/> the plant cannot do <c>e</c>
    /// elsewhere; with <see cref="EfaRole.Specification"/> it is a requirement.
    /// </summary>
    /// <param name="role">Whether the condition describes the plant or states a specification requirement.</param>
    /// <param name="e">An event of some plant.</param>
    /// <param name="predicate">A Boolean expression.</param>
    /// <returns>This system, for chaining.</returns>
    /// <remarks>Equivalent to strengthening the guards of <paramref name="e"/> (Sköldstam et al., CDC 2007).</remarks>
    public EfaSystem AddEventCondition(EfaRole role, AbstractEvent e, EfaExpression predicate)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        RequirePredicate(predicate);
        _eventConditions.Add((role, e, predicate));
        return this;
    }

    /// <summary>
    /// Adds a marking condition: a global state is marked only if it also satisfies <paramref name="predicate"/>
    /// (used for markings that are not a product of marked locations and marked values, e.g. imported CIF models).
    /// </summary>
    /// <param name="predicate">A Boolean expression.</param>
    /// <returns>This system, for chaining.</returns>
    /// <remarks>Marking conditions count as part of the specification marking.</remarks>
    public EfaSystem AddMarkingCondition(EfaExpression predicate)
    {
        RequirePredicate(predicate);
        _markingConditions.Add(predicate);
        return this;
    }

    /// <summary>Gets the state invariants.</summary>
    public IReadOnlyList<(EfaRole Role, EfaExpression Predicate)> StateInvariants => _stateInvariants;

    /// <summary>Gets the event conditions.</summary>
    public IReadOnlyList<(EfaRole Role, AbstractEvent Event, EfaExpression Predicate)> EventConditions => _eventConditions;

    /// <summary>Gets the marking conditions.</summary>
    public IReadOnlyList<EfaExpression> MarkingConditions => _markingConditions;

    /// <summary>
    /// Returns the role of a variable: <see cref="EfaRole.Plant"/> if a plant assigns it (or nobody assigns it and a
    /// plant reads it), otherwise <see cref="EfaRole.Specification"/>.
    /// </summary>
    /// <param name="variable">A variable of the system.</param>
    /// <returns>The role.</returns>
    public EfaRole RoleOf(EfaVariable variable)
    {
        var compiled = Compile();
        return compiled.VariableRoles[compiled.VariableIndex(variable)];
    }

    /// <summary>
    /// Checks the system: unique names, known locations, role rules and the shared-update rule described in the remarks
    /// of <see cref="EfaSystem"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The system is not well formed.</exception>
    /// <exception cref="NotSupportedException">Two EFAs assign the same variable on the same event in an unsupported way.</exception>
    public void Validate() => Compile();

    /// <summary>
    /// Flattens the system into ordinary automata over (location, valuation) pairs, as in Sköldstam, Åkesson and Fabian
    /// (CDC 2007, doi:10.1109/CDC.2007.4434894).
    /// </summary>
    /// <param name="maxStates">Maximum number of reachable states of each automaton.</param>
    /// <returns>
    /// <c>Plant</c>: the composition of the plant EFAs over plant variables, restricted by plant invariants and plant event
    /// conditions; a transition whose update leaves a domain leads to the unmarked sink state <c>&lt;out_of_range&gt;</c>.
    /// <c>Specification</c>: the composition of all EFAs with every invariant and condition enforced and range-violating
    /// transitions removed; its states also determine the plant state. If the initial state violates a plant invariant
    /// both automata are empty; if it violates a specification invariant the specification is empty.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The composition is nondeterministic (an event has two successors from a state), or a limit is exceeded.
    /// </exception>
    /// <remarks>
    /// <see cref="DeterministicFiniteAutomaton.MonolithicSupervisor"/> of the two automata is the supervisor of the EFA
    /// system (see <see cref="FlattenedMonolithicSupervisor"/>). Breadth-first search over reachable states;
    /// time <c>O(|Q| |Sigma| k)</c> where <c>k</c> is the number of candidate transition combinations per event.
    /// </remarks>
    public (DeterministicFiniteAutomaton Plant, DeterministicFiniteAutomaton Specification) Flatten(int maxStates = 1_000_000)
    {
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates));
        var c = Compile();
        return (EfaFlattener.Flatten(c, plantOnly: true, maxStates), EfaFlattener.Flatten(c, plantOnly: false, maxStates));
    }

    /// <summary>
    /// Synthesizes the supervisor by flattening (approach 1): <see cref="Flatten"/> followed by
    /// <see cref="DeterministicFiniteAutomaton.MonolithicSupervisor"/>.
    /// </summary>
    /// <param name="nonBlocking">Whether to enforce nonblocking (default <c>true</c>).</param>
    /// <param name="maxStates">Maximum number of states of each flattened automaton.</param>
    /// <returns>The supervisor as an explicit automaton over (location, valuation) states.</returns>
    /// <remarks>
    /// Exact but exponential in the number of variables and EFAs, as noted by Sköldstam et al. (CDC 2007,
    /// doi:10.1109/CDC.2007.4434894); use <see cref="SymbolicSupervisor"/> for large domains.
    /// </remarks>
    public DeterministicFiniteAutomaton FlattenedMonolithicSupervisor(bool nonBlocking = true, int maxStates = 1_000_000)
    {
        var (plant, spec) = Flatten(maxStates);
        if (plant.Size == 0 || spec.Size == 0) return spec.Size == 0 ? spec : plant;
        return DeterministicFiniteAutomaton.MonolithicSupervisor(new[] { plant }, new[] { spec }, nonBlocking);
    }

    /// <summary>
    /// Synthesizes the supervisor symbolically (approach 2): locations and variables are encoded in BDD bits and the
    /// maximally permissive controllable and nonblocking supervisor is computed by symbolic fixpoints, without building
    /// any explicit automaton. The result is the plant plus one guard per controllable event.
    /// </summary>
    /// <param name="options">Synthesis options (variable order, reachability algorithm, ...); <c>null</c> for defaults.</param>
    /// <returns>The symbolic supervisor.</returns>
    /// <remarks>
    /// The system is translated into an elaborated <see cref="CifModel"/> (<see cref="ToCifModel"/>) and synthesized by
    /// the CIF data-based synthesis engine (Thuijsman, Hendriks and Reniers, DEDS 2024, doi:10.1007/s10626-024-00403-4).
    /// The fixpoint is the one of Ouedraogo, Kumar, Malik and Åkesson (IEEE T-ASE 8(3), 2011,
    /// doi:10.1109/TASE.2011.2124457): alternate backward reachability of marked states and of uncontrollable bad states
    /// until stable. Guards are <c>G_e = N and pre_e(N)</c> and are extracted as readable expressions by
    /// <see cref="EfaSymbolicSupervisor.GetGuard"/> (Miremadi, Åkesson and Lennartson, WODES 2008,
    /// doi:10.1109/WODES.2008.4605944).
    /// </remarks>
    public EfaSymbolicSupervisor SymbolicSupervisor(SymbolicSynthesisOptions options = null)
    {
        var c = Compile();
        var cif = CifSynthesis.Synthesize(c.Model, options);
        return new EfaSymbolicSupervisor(this, c, cif);
    }

    /// <summary>
    /// Translates the system into an elaborated <see cref="CifModel"/>: one location variable per EFA, one discrete
    /// variable per EFA variable, edges with guards and updates, invariants and initial/marked predicates.
    /// </summary>
    /// <returns>
    /// A new elaborated <see cref="CifModel"/> usable with <see cref="CifSynthesis"/>, <see cref="CifExplicit"/>,
    /// and <see cref="FromCifModel"/>.
    /// </returns>
    /// <exception cref="ArgumentException">The system is not well formed (see <see cref="Validate"/>).</exception>
    /// <exception cref="NotSupportedException">
    /// Several EFAs assign the same variable on the same event without every transition on that event in those EFAs
    /// assigning it.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Following the CIF elaboration convention (Eclipse ESCET CIF 0.9,
    /// <see href="https://eclipse.dev/escet/cif/"/>), the initial value of each variable owned by a single automaton
    /// (updated only by that automaton) is conjoined into that automaton's <see cref="CifAutomaton.InitialPredicate"/>.
    /// Variables with no single owner (unassigned variables and variables updated by several automata) have their
    /// initial equality emitted in <see cref="CifModel.AdditionalInitialPredicates"/>. Non-null
    /// <see cref="EfaVariable.MarkedValues"/> and <see cref="MarkingConditions"/> are emitted in
    /// <see cref="CifModel.AdditionalMarkedPredicates"/>.
    /// </para>
    /// <para>
    /// Shared variables (assigned by several EFAs, Sköldstam, Åkesson and Fabian, CDC 2007,
    /// doi:10.1109/CDC.2007.4434894) are supported by per-event ownership inside the model. Simultaneous assignments
    /// to a shared variable must agree on its next value.
    /// </para>
    /// </remarks>
    public CifModel ToCifModel() => Compile().Model;

    /// <summary>
    /// Creates an EFA system from an elaborated CIF model: every CIF automaton becomes an EFA (plant, or specification for
    /// requirement and supervisor automata), every discrete variable an <see cref="EfaVariable"/>, and invariants become
    /// state invariants and event conditions.
    /// </summary>
    /// <param name="model">The elaborated CIF model. Must not be <c>null</c>. Monitored events are not supported.</param>
    /// <returns>A new <see cref="EfaSystem"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <c>null</c>.</exception>
    /// <exception cref="NotSupportedException">
    /// The model has monitored events, an unsupported entry in <see cref="CifModel.AdditionalInitialPredicates"/>
    /// (anything other than conjunctions of variable or location equalities to constants, or boolean variables / their
    /// negations), conflicting or out-of-domain initial values, an unowned non-singleton discrete variable without a
    /// fixed initial value, or an automaton without a unique initial state (or with more than 4,000,000 local states
    /// to solve the initial state).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Supports round-tripping <see cref="ToCifModel"/> systems with single-owner, unassigned, and shared variables, as
    /// well as CIF models whose component-level <c>initial</c> predicates (<see cref="CifModel.AdditionalInitialPredicates"/>)
    /// are conjunctions of simple atoms: <c>v = c</c> or <c>c = v</c> for a discrete or location variable <c>v</c> and
    /// constant <c>c</c>, and boolean <c>v</c> or <c>not v</c>.
    /// </para>
    /// <para>
    /// Events are the cached instances of <see cref="CifExplicit.ToEvent"/>. Marked predicates on automata that only
    /// depend on the location become marked locations; others become marking conditions (<see cref="AddMarkingCondition"/>).
    /// Entries in <see cref="CifModel.AdditionalMarkedPredicates"/> that constrain a single discrete variable via a
    /// disjunction of constant equalities (or boolean <c>v</c>/<c>not v</c>) are mapped back to
    /// <see cref="EfaVariable.MarkedValues"/>; all others become <see cref="AddMarkingCondition"/>.
    /// </para>
    /// </remarks>
    public static EfaSystem FromCifModel(CifModel model)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));

        var fixedInitials = ExtractAdditionalInitialPredicates(model);

        var system = new EfaSystem();
        var varMap = new Dictionary<CifVariable, EfaVariable>();
        var autOfLocVar = new Dictionary<CifVariable, ExtendedFiniteAutomaton>();
        var valuation = new int[model.Variables.Count];
        foreach (var v in model.Variables)
            valuation[v.Index] = fixedInitials.TryGetValue(v, out var fixedVal) ? fixedVal : v.Lower;

        foreach (var aut in model.Automata)
        {
            if (aut.Monitors.Count > 0)
                throw new NotSupportedException($"Automaton '{aut.Name}' monitors events; monitors are not supported by EFAs.");
        }

        // Solve the initial values of each automaton (location and local discrete variables),
        // respecting any values fixed by AdditionalInitialPredicates and waiting on external variables if needed.
        var initialLocations = new Dictionary<CifAutomaton, int>();
        var resolvedInitials = new Dictionary<CifVariable, int>();
        var remainingAutomata = new List<CifAutomaton>(model.Automata);
        var referenced = new HashSet<int>();

        while (remainingAutomata.Count > 0)
        {
            var nextRemaining = new List<CifAutomaton>();
            var progressed = false;

            foreach (var aut in remainingAutomata)
            {
                var local = new[] { aut.LocationVariable }.Concat(aut.DiscreteVariables).ToArray();
                var localIndices = new HashSet<int>(local.Select(v => v.Index));

                referenced.Clear();
                CifBddExpressionCompiler.CollectVariables(aut.InitialPredicate, referenced);
                var waitingOnExternal = false;
                foreach (var idx in referenced)
                {
                    if (localIndices.Contains(idx)) continue;
                    var extVar = model.Variables[idx];
                    if (!fixedInitials.ContainsKey(extVar) && !resolvedInitials.ContainsKey(extVar))
                    {
                        waitingOnExternal = true;
                        break;
                    }
                }
                if (waitingOnExternal)
                {
                    nextRemaining.Add(aut);
                    continue;
                }

                progressed = true;
                var lo = new int[local.Length];
                var hi = new int[local.Length];
                var constrainedByAdditional = false;
                var constrainedByOtherAut = false;
                for (var k = 0; k < local.Length; k++)
                {
                    var lv = local[k];
                    if (fixedInitials.TryGetValue(lv, out var fixedVal))
                    {
                        lo[k] = hi[k] = fixedVal;
                        constrainedByAdditional = true;
                    }
                    else if (resolvedInitials.TryGetValue(lv, out var resolvedVal))
                    {
                        lo[k] = hi[k] = resolvedVal;
                        constrainedByOtherAut = true;
                    }
                    else
                    {
                        lo[k] = lv.Lower;
                        hi[k] = lv.Upper;
                    }
                }

                BigInteger size = BigInteger.One;
                for (var k = 0; k < local.Length; k++)
                    size *= (hi[k] - lo[k] + 1);
                if (size > 4_000_000)
                    throw new NotSupportedException($"Automaton '{aut.Name}' has too many local states to solve its initial state.");

                int[] found = null;
                var cur = (int[])lo.Clone();
                while (true)
                {
                    for (var k = 0; k < local.Length; k++) valuation[local[k].Index] = cur[k];
                    if (aut.InitialPredicate.Evaluate(valuation) != 0)
                    {
                        if (found != null)
                            throw new NotSupportedException($"Automaton '{aut.Name}' has more than one initial state.");
                        found = (int[])cur.Clone();
                    }
                    var pos = 0;
                    while (pos < local.Length && cur[pos] == hi[pos]) { cur[pos] = lo[pos]; pos++; }
                    if (pos == local.Length) break;
                    cur[pos]++;
                }

                if (found == null)
                {
                    if (constrainedByAdditional)
                        throw new NotSupportedException($"Automaton '{aut.Name}' has no initial state consistent with the additional initial predicates.");
                    if (constrainedByOtherAut)
                        throw new NotSupportedException($"Automaton '{aut.Name}' has no initial state consistent with the other automata.");
                    throw new NotSupportedException($"Automaton '{aut.Name}' has no initial state.");
                }

                initialLocations[aut] = found[0];
                for (var k = 0; k < local.Length; k++)
                {
                    var lv = local[k];
                    if (resolvedInitials.TryGetValue(lv, out var existing) && existing != found[k])
                        throw new NotSupportedException(
                            $"Initial value conflict for variable '{lv.Name}': {FormatVariableValue(lv, existing)} vs {FormatVariableValue(lv, found[k])}.");
                    resolvedInitials[lv] = found[k];
                    valuation[lv.Index] = found[k];
                }
            }

            if (!progressed)
            {
                var blocked = nextRemaining[0];
                referenced.Clear();
                CifBddExpressionCompiler.CollectVariables(blocked.InitialPredicate, referenced);
                var localSet = new HashSet<int>(new[] { blocked.LocationVariable.Index }.Concat(blocked.DiscreteVariables.Select(v => v.Index)));
                var unresolvedNames = referenced.Where(i => !localSet.Contains(i))
                    .Select(i => model.Variables[i])
                    .Where(v => !fixedInitials.ContainsKey(v) && !resolvedInitials.ContainsKey(v))
                    .Select(v => v.Name);
                throw new NotSupportedException(
                    $"Automaton '{blocked.Name}' has an initial predicate referencing unresolved variable(s): {string.Join(", ", unresolvedNames)}.");
            }

            remainingAutomata = nextRemaining;
        }

        // Resolve discrete variables that belong to no automaton's DiscreteVariables.
        foreach (var cv in model.Variables)
        {
            if (cv.IsLocationVariable || resolvedInitials.ContainsKey(cv)) continue;
            if (fixedInitials.TryGetValue(cv, out var fixedVal))
                resolvedInitials[cv] = fixedVal;
            else if (cv.Lower == cv.Upper)
                resolvedInitials[cv] = cv.Lower;
            else
                throw new NotSupportedException(
                    $"Discrete variable '{cv.Name}' is not owned by any automaton and has no fixed initial value in additional initial predicates.");
        }

        // Recover EfaVariable.MarkedValues from simple single-variable AdditionalMarkedPredicates when possible.
        var markedValuesByVar = new Dictionary<CifVariable, HashSet<int>>();
        var remainingMarkedPredicates = new List<CifExpression>();
        foreach (var m in model.AdditionalMarkedPredicates)
        {
            if (TryExtractSingleVariableMarkedValues(m, model, out var targetVar, out var vals))
            {
                if (markedValuesByVar.TryGetValue(targetVar, out var existing))
                    existing.IntersectWith(vals);
                else
                    markedValuesByVar[targetVar] = vals;
            }
            else
            {
                remainingMarkedPredicates.Add(m);
            }
        }

        foreach (var cv in model.Variables)
        {
            if (cv.IsLocationVariable) continue;
            var initVal = resolvedInitials[cv];
            markedValuesByVar.TryGetValue(cv, out var markedSet);
            varMap[cv] = cv.IsBoolean
                ? EfaVariable.Boolean(cv.Name, initVal != 0, markedSet?.Select(x => x != 0))
                : new EfaVariable(cv.Name, cv.Lower, cv.Upper, initVal, markedSet);
        }

        var efas = new Dictionary<CifAutomaton, ExtendedFiniteAutomaton>();
        foreach (var aut in model.Automata)
        {
            var names = aut.Locations.Select((l, i) => string.IsNullOrEmpty(l) ? "loc" + i : l).ToArray();
            var markedOnLocation = OnlyReferences(aut.MarkedPredicate, aut.LocationVariable);
            var marked = new List<string>();
            var savedLoc = valuation[aut.LocationVariable.Index];
            for (var i = 0; i < names.Length; i++)
            {
                if (!markedOnLocation) { marked.Add(names[i]); continue; }
                valuation[aut.LocationVariable.Index] = i;
                if (aut.MarkedPredicate.Evaluate(valuation) != 0) marked.Add(names[i]);
            }
            valuation[aut.LocationVariable.Index] = savedLoc;
            var efa = new ExtendedFiniteAutomaton(aut.Name, names, names[initialLocations[aut]], marked);
            efas[aut] = efa;
            autOfLocVar[aut.LocationVariable] = efa;
        }

        EfaExpression Map(CifVariable v) => v.IsLocationVariable ? EfaExpression.LocationOf(autOfLocVar[v]) : varMap[v];
        EfaExpression Convert(CifExpression e) => EfaExpression.FromCif(e, Map);

        foreach (var aut in model.Automata)
        {
            var efa = efas[aut];
            foreach (var ev in aut.Alphabet) efa.AddEvents(CifExplicit.ToEvent(ev));
            foreach (var edge in aut.Edges)
            {
                efa.AddTransition(
                    efa.Locations[edge.Source],
                    CifExplicit.ToEvent(edge.Event),
                    efa.Locations[edge.Target],
                    Convert(edge.Guard),
                    edge.Updates.Select(u => new EfaUpdate(varMap[u.Variable], Convert(u.Value))).ToArray());
            }
            if (aut.Kind == CifComponentKind.Plant) system.AddPlant(efa); else system.AddSpecification(efa);
            if (!OnlyReferences(aut.MarkedPredicate, aut.LocationVariable))
                system.AddMarkingCondition(Convert(aut.MarkedPredicate));
        }

        foreach (var cv in varMap.Values) system.AddVariable(cv);
        foreach (var inv in model.Invariants)
        {
            var role = inv.Kind == CifComponentKind.Plant ? EfaRole.Plant : EfaRole.Specification;
            if (inv.Event == null) system.AddStateInvariant(role, Convert(inv.Predicate));
            else system.AddEventCondition(role, CifExplicit.ToEvent(inv.Event), Convert(inv.Predicate));
        }
        foreach (var m in remainingMarkedPredicates) system.AddMarkingCondition(Convert(m));
        return system;
    }

    private static Dictionary<CifVariable, int> ExtractAdditionalInitialPredicates(CifModel model)
    {
        var fixedInitials = new Dictionary<CifVariable, int>();
        var atoms = new List<CifExpression>();
        foreach (var pred in model.AdditionalInitialPredicates)
            FlattenAnd(pred, atoms);

        foreach (var atom in atoms)
        {
            if (atom is CifBoolConstant bc)
            {
                if (!bc.Value)
                    throw new NotSupportedException("Additional initial predicate 'false' is unsatisfiable; no initial state exists.");
                continue;
            }

            if (!TryExtractInitialAtom(atom, out var variable, out var value))
                throw new NotSupportedException(
                    $"Unsupported additional initial predicate '{atom}': only conjunctions of variable or location equalities to constants are supported.");

            if (variable.Index < 0 || variable.Index >= model.Variables.Count || !ReferenceEquals(model.Variables[variable.Index], variable))
                throw new NotSupportedException(
                    $"Additional initial predicate '{atom}' references variable '{variable.Name}' which does not belong to the model.");

            if (value < variable.Lower || value > variable.Upper)
                throw new NotSupportedException(
                    $"Additional initial predicate '{atom}' sets '{variable.Name}' to {FormatVariableValue(variable, value)}, outside domain [{variable.Lower}..{variable.Upper}].");

            if (fixedInitials.TryGetValue(variable, out var existing) && existing != value)
                throw new NotSupportedException(
                    $"Conflicting additional initial predicates for '{variable.Name}': {FormatVariableValue(variable, existing)} and {FormatVariableValue(variable, value)}.");

            fixedInitials[variable] = value;
        }

        return fixedInitials;
    }

    private static void FlattenAnd(CifExpression expr, List<CifExpression> output)
    {
        if (expr is CifBinaryExpression { Op: CifBinaryOperator.And } bin)
        {
            FlattenAnd(bin.Left, output);
            FlattenAnd(bin.Right, output);
            return;
        }
        output.Add(expr);
    }

    private static bool TryExtractInitialAtom(CifExpression expr, out CifVariable variable, out int value)
    {
        if (expr is CifVariableReference vr && vr.Variable.IsBoolean)
        {
            variable = vr.Variable;
            value = 1;
            return true;
        }

        if (expr is CifUnaryExpression { Op: CifUnaryOperator.Not, Operand: CifVariableReference nvr } && nvr.Variable.IsBoolean)
        {
            variable = nvr.Variable;
            value = 0;
            return true;
        }

        if (expr is CifBinaryExpression { Op: CifBinaryOperator.Equal } eq)
        {
            if (eq.Left is CifVariableReference lvr && TryExtractTypedConstant(eq.Right, lvr.Variable.IsBoolean, out value))
            {
                variable = lvr.Variable;
                return true;
            }
            if (eq.Right is CifVariableReference rvr && TryExtractTypedConstant(eq.Left, rvr.Variable.IsBoolean, out value))
            {
                variable = rvr.Variable;
                return true;
            }
        }

        variable = null;
        value = 0;
        return false;
    }

    private static bool TryExtractTypedConstant(CifExpression expr, bool expectBoolean, out int value)
    {
        if (expectBoolean)
        {
            if (expr is CifBoolConstant bc)
            {
                value = bc.Value ? 1 : 0;
                return true;
            }
            value = 0;
            return false;
        }

        if (expr is CifIntConstant ic)
        {
            value = ic.Value;
            return true;
        }

        if (expr is CifUnaryExpression { Op: CifUnaryOperator.Negate, Operand: CifIntConstant nic } && nic.Value != int.MinValue)
        {
            value = -nic.Value;
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryExtractSingleVariableMarkedValues(
        CifExpression expr,
        CifModel model,
        out CifVariable variable,
        out HashSet<int> values)
    {
        variable = null;
        values = null;

        var disjuncts = new List<CifExpression>();
        FlattenOr(expr, disjuncts);
        var set = new HashSet<int>();

        foreach (var d in disjuncts)
        {
            if (!TryExtractInitialAtom(d, out var v, out var val))
                return false;
            if (v.IsLocationVariable || v.Index < 0 || v.Index >= model.Variables.Count || !ReferenceEquals(model.Variables[v.Index], v))
                return false;
            if (val < v.Lower || val > v.Upper)
                return false;
            if (variable == null) variable = v;
            else if (!ReferenceEquals(variable, v)) return false;
            set.Add(val);
        }

        if (variable == null) return false;
        values = set;
        return true;
    }

    private static void FlattenOr(CifExpression expr, List<CifExpression> output)
    {
        if (expr is CifBinaryExpression { Op: CifBinaryOperator.Or } bin)
        {
            FlattenOr(bin.Left, output);
            FlattenOr(bin.Right, output);
            return;
        }
        output.Add(expr);
    }

    private static string FormatVariableValue(CifVariable v, int value)
    {
        if (v.IsBoolean) return value != 0 ? "true" : "false";
        if (v.ValueNames != null)
        {
            var idx = value - v.Lower;
            if (idx >= 0 && idx < v.ValueNames.Count) return v.ValueNames[idx];
        }
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static bool OnlyReferences(CifExpression e, CifVariable v)
    {
        var set = new HashSet<int>();
        CifBddExpressionCompiler.CollectVariables(e, set);
        return set.All(i => i == v.Index);
    }

    private void CheckNew(ExtendedFiniteAutomaton automaton)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (_plants.Contains(automaton) || _specifications.Contains(automaton))
            throw new ArgumentException($"Automaton '{automaton.Name}' is already in the system.", nameof(automaton));
    }

    private static void RequirePredicate(EfaExpression predicate)
    {
        if (predicate == null) throw new ArgumentNullException(nameof(predicate));
        if (!predicate.IsBoolean) throw new ArgumentException($"'{predicate}' is not a Boolean expression.", nameof(predicate));
    }

    internal EfaCompiledSystem Compile() => new EfaCompiledSystem(this);
}

/// <summary>
/// Validated, indexed form of an <see cref="EfaSystem"/> and its translation into a <see cref="CifModel"/>.
/// Valuations are arrays indexed like <see cref="CifModel.Variables"/>: first one location variable per automaton
/// (plants first), then one entry per <see cref="EfaVariable"/>.
/// </summary>
internal sealed class EfaCompiledSystem
{
    internal sealed class Edge
    {
        public int Source;
        public int Target;
        public CifExpression Guard;
        public (int Var, CifExpression Value)[] Updates;
    }

    public readonly EfaSystem Owner;
    public readonly ExtendedFiniteAutomaton[] Automata;
    public readonly EfaRole[] AutomatonRoles;
    public readonly EfaVariable[] Variables;
    public readonly EfaRole[] VariableRoles;
    public readonly AbstractEvent[] Events;
    public readonly Dictionary<AbstractEvent, int> EventIndex;
    public readonly bool[][] InAlphabet;            // [automaton][event]
    public readonly List<Edge>[][] Edges;           // [automaton][event]
    public readonly List<CifExpression> PlantInvariants = new List<CifExpression>();
    public readonly List<CifExpression> SpecInvariants = new List<CifExpression>();
    public readonly List<CifExpression>[] PlantConditions;
    public readonly List<CifExpression>[] SpecConditions;
    public readonly List<CifExpression> MarkingConditions = new List<CifExpression>();
    public readonly CifModel Model;
    public readonly CifVariable[] CifVariables;
    private readonly Dictionary<EfaVariable, int> _variableIndex = new Dictionary<EfaVariable, int>();
    private readonly Dictionary<ExtendedFiniteAutomaton, int> _automatonIndex = new Dictionary<ExtendedFiniteAutomaton, int>();

    public int AutomatonCount => Automata.Length;
    public int SlotCount => Automata.Length + Variables.Length;

    public int VariableIndex(EfaVariable v) =>
        _variableIndex.TryGetValue(v, out var i) ? i : throw new ArgumentException($"Variable '{v.Name}' is not in the system.");

    public int AutomatonIndex(ExtendedFiniteAutomaton a) =>
        _automatonIndex.TryGetValue(a, out var i) ? i : throw new ArgumentException($"Automaton '{a.Name}' is not in the system.");

    public EfaCompiledSystem(EfaSystem system)
    {
        Owner = system;
        Automata = system.Plants.Concat(system.Specifications).ToArray();
        AutomatonRoles = Automata.Select((a, i) => i < system.Plants.Count ? EfaRole.Plant : EfaRole.Specification).ToArray();
        Variables = system.Variables.ToArray();
        Events = Automata.SelectMany(a => a.Alphabet).Distinct().ToArray();

        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Automata.Length; i++)
        {
            if (!names.Add(Automata[i].Name)) throw new ArgumentException($"Duplicate automaton or variable name '{Automata[i].Name}'.");
            _automatonIndex[Automata[i]] = i;
        }
        for (var i = 0; i < Variables.Length; i++)
        {
            if (!names.Add(Variables[i].Name)) throw new ArgumentException($"Duplicate automaton or variable name '{Variables[i].Name}'.");
            _variableIndex[Variables[i]] = i;
        }

        EventIndex = new Dictionary<AbstractEvent, int>();
        var eventNames = new Dictionary<string, AbstractEvent>(StringComparer.Ordinal);
        for (var e = 0; e < Events.Length; e++)
        {
            var name = Events[e].ToString();
            if (eventNames.TryGetValue(name, out var other))
                throw new ArgumentException($"Events '{name}' with different controllability: {other.Controllability} and {Events[e].Controllability}.");
            eventNames[name] = Events[e];
            EventIndex[Events[e]] = e;
        }

        // Variable roles.
        var assignedByPlant = new bool[Variables.Length];
        var assignedBySpec = new bool[Variables.Length];
        var readByPlant = new bool[Variables.Length];
        for (var a = 0; a < Automata.Length; a++)
            foreach (var t in Automata[a].Transitions)
                foreach (var u in t.Updates)
                    if (AutomatonRoles[a] == EfaRole.Plant) assignedByPlant[VariableIndex(u.Variable)] = true;
                    else assignedBySpec[VariableIndex(u.Variable)] = true;

        void MarkRead(EfaExpression e) { foreach (var v in e.ReferencedVariables()) readByPlant[VariableIndex(v)] = true; }
        for (var a = 0; a < system.Plants.Count; a++)
            foreach (var t in Automata[a].Transitions) { MarkRead(t.Guard); foreach (var u in t.Updates) MarkRead(u.Value); }
        foreach (var (role, p) in system.StateInvariants) if (role == EfaRole.Plant) MarkRead(p);
        foreach (var (role, _, p) in system.EventConditions) if (role == EfaRole.Plant) MarkRead(p);

        VariableRoles = new EfaRole[Variables.Length];
        for (var v = 0; v < Variables.Length; v++)
        {
            if (assignedByPlant[v] && assignedBySpec[v])
                throw new ArgumentException($"Variable '{Variables[v].Name}' is assigned by both plant and specification automata.");
            VariableRoles[v] = assignedByPlant[v] || (!assignedBySpec[v] && readByPlant[v]) ? EfaRole.Plant : EfaRole.Specification;
        }

        void CheckPlantSide(EfaExpression e, string where)
        {
            foreach (var v in e.ReferencedVariables())
                if (VariableRoles[VariableIndex(v)] != EfaRole.Plant)
                    throw new ArgumentException($"{where} refers to specification variable '{v.Name}'.");
            foreach (var a in e.ReferencedAutomata())
                if (AutomatonRoles[AutomatonIndex(a)] != EfaRole.Plant)
                    throw new ArgumentException($"{where} refers to the location of specification automaton '{a.Name}'.");
        }
        void CheckKnown(EfaExpression e)
        {
            foreach (var v in e.ReferencedVariables()) VariableIndex(v);
            foreach (var a in e.ReferencedAutomata()) AutomatonIndex(a);
        }

        InAlphabet = new bool[Automata.Length][];
        Edges = new List<Edge>[Automata.Length][];
        var plantEvents = new HashSet<int>();
        for (var a = 0; a < Automata.Length; a++)
        {
            InAlphabet[a] = new bool[Events.Length];
            Edges[a] = new List<Edge>[Events.Length];
            for (var e = 0; e < Events.Length; e++) Edges[a][e] = new List<Edge>();
            foreach (var ev in Automata[a].Alphabet)
            {
                InAlphabet[a][EventIndex[ev]] = true;
                if (AutomatonRoles[a] == EfaRole.Plant) plantEvents.Add(EventIndex[ev]);
            }
        }

        for (var e = 0; e < Events.Length; e++)
            if (!plantEvents.Contains(e))
                throw new ArgumentException($"Event '{Events[e]}' belongs to no plant alphabet.");

        // CIF variables: location variables first, then EFA variables.
        CifVariables = new CifVariable[SlotCount];
        var kinds = AutomatonRoles.Select(r => r == EfaRole.Plant ? CifComponentKind.Plant : CifComponentKind.Requirement).ToArray();
        for (var a = 0; a < Automata.Length; a++)
            CifVariables[a] = new CifVariable(Automata[a].Name, a, true, false, 0, Automata[a].Locations.Count - 1,
                Automata[a].Locations.ToArray(), Automata[a].Name, kinds[a]);

        // Per-event ownership of variables (who assigns what on which event).
        var assigners = new Dictionary<(int Event, int Var), HashSet<int>>();
        // -1 means unassigned; -2 means shared across automata.
        var singleOwner = new int[Variables.Length];
        Array.Fill(singleOwner, -1);
        for (var a = 0; a < Automata.Length; a++)
            foreach (var t in Automata[a].Transitions)
                foreach (var u in t.Updates)
                {
                    var v = VariableIndex(u.Variable);
                    if (singleOwner[v] == -1) singleOwner[v] = a;
                    else if (singleOwner[v] != a) singleOwner[v] = -2;
                    var key = (EventIndex[t.Event], v);
                    if (!assigners.TryGetValue(key, out var set)) assigners[key] = set = new HashSet<int>();
                    set.Add(a);
                }
        foreach (var kv in assigners)
        {
            if (kv.Value.Count < 2) continue;
            foreach (var a in kv.Value)
                foreach (var t in Automata[a].Transitions)
                    if (EventIndex[t.Event] == kv.Key.Event && t.Updates.All(u => VariableIndex(u.Variable) != kv.Key.Var))
                        throw new NotSupportedException(
                            $"Variable '{Variables[kv.Key.Var].Name}' is assigned on event '{Events[kv.Key.Event]}' by several automata, " +
                            $"but transition '{t}' of '{Automata[a].Name}' does not assign it; every such transition must assign it.");
        }

        for (var v = 0; v < Variables.Length; v++)
        {
            var ownerName = singleOwner[v] >= 0 ? Automata[singleOwner[v]].Name : "";
            CifVariables[Automata.Length + v] = new CifVariable(Variables[v].Name, Automata.Length + v, false, Variables[v].IsBoolean,
                Variables[v].Lower, Variables[v].Upper, null, ownerName,
                VariableRoles[v] == EfaRole.Plant ? CifComponentKind.Plant : CifComponentKind.Requirement);
        }

        CifVariable VarOf(EfaVariable v) => CifVariables[Automata.Length + VariableIndex(v)];
        CifVariable LocOf(ExtendedFiniteAutomaton a) => CifVariables[AutomatonIndex(a)];
        CifExpression ToCif(EfaExpression e) => e.ToCif(VarOf, LocOf);

        var cifEvents = Events.Select((ev, i) => new CifEvent(ev.ToString(), ev.IsControllable, i)).ToArray();
        var cifAutomata = new List<CifAutomaton>(Automata.Length);
        for (var a = 0; a < Automata.Length; a++)
        {
            var aut = Automata[a];
            var cifEdges = new List<CifEdge>();
            foreach (var t in aut.Transitions)
            {
                CheckKnown(t.Guard);
                foreach (var u in t.Updates) CheckKnown(u.Value);
                if (AutomatonRoles[a] == EfaRole.Plant)
                {
                    CheckPlantSide(t.Guard, $"The guard of '{t}' in plant '{aut.Name}'");
                    foreach (var u in t.Updates) CheckPlantSide(u.Value, $"The update '{u}' in plant '{aut.Name}'");
                }
                var e = EventIndex[t.Event];
                var edge = new Edge
                {
                    Source = aut.IndexOfLocation(t.Source),
                    Target = aut.IndexOfLocation(t.Target),
                    Guard = ToCif(t.Guard),
                    Updates = t.Updates.Select(u => (Automata.Length + VariableIndex(u.Variable), ToCif(u.Value))).ToArray()
                };
                Edges[a][e].Add(edge);
                cifEdges.Add(new CifEdge(cifEvents[e], edge.Source, edge.Target, edge.Guard,
                    edge.Updates.Select(u => new CifUpdate(CifVariables[u.Var], u.Value)).ToList()));
            }

            var owned = new Dictionary<int, IReadOnlyList<CifVariable>>();
            foreach (var kv in assigners.Where(kv => kv.Value.Contains(a)).GroupBy(kv => kv.Key.Event))
                owned[kv.Key] = kv.Select(x => CifVariables[Automata.Length + x.Key.Var]).ToList();
            var discrete = owned.Values.SelectMany(l => l).Distinct().ToList();

            var locVar = CifVariables[a];
            CifExpression initial = new CifBinaryExpression(CifBinaryOperator.Equal, new CifVariableReference(locVar),
                new CifIntConstant(aut.IndexOfLocation(aut.InitialLocation)));
            for (var v = 0; v < Variables.Length; v++)
            {
                if (singleOwner[v] == a)
                    initial = new CifBinaryExpression(CifBinaryOperator.And, initial,
                        MakeInitialEquality(CifVariables[Automata.Length + v], Variables[v].InitialValue));
            }
            CifExpression marked = CifBoolConstant.False;
            foreach (var m in aut.MarkedLocations.Select(aut.IndexOfLocation).OrderBy(i => i))
            {
                CifExpression eq = new CifBinaryExpression(CifBinaryOperator.Equal, new CifVariableReference(locVar), new CifIntConstant(m));
                marked = marked is CifBoolConstant ? eq : new CifBinaryExpression(CifBinaryOperator.Or, marked, eq);
            }
            if (aut.MarkedLocations.Count == aut.Locations.Count) marked = CifBoolConstant.True;

            var cifAut = new CifAutomaton(aut.Name, kinds[a], locVar, aut.Locations.ToArray(), discrete,
                aut.Alphabet.Select(ev => cifEvents[EventIndex[ev]]).ToList(), new List<CifEvent>(), cifEdges, initial, marked)
            {
                EventOwnedVariables = owned
            };
            cifAutomata.Add(cifAut);
        }

        PlantConditions = new List<CifExpression>[Events.Length];
        SpecConditions = new List<CifExpression>[Events.Length];
        for (var e = 0; e < Events.Length; e++)
        {
            PlantConditions[e] = new List<CifExpression>();
            SpecConditions[e] = new List<CifExpression>();
        }

        var invariants = new List<CifInvariant>();
        foreach (var (role, p) in system.StateInvariants)
        {
            CheckKnown(p);
            if (role == EfaRole.Plant) CheckPlantSide(p, $"Plant invariant '{p}'");
            var cp = ToCif(p);
            (role == EfaRole.Plant ? PlantInvariants : SpecInvariants).Add(cp);
            invariants.Add(new CifInvariant(role == EfaRole.Plant ? CifComponentKind.Plant : CifComponentKind.Requirement, cp, null, p.ToString()));
        }
        foreach (var (role, ev, p) in system.EventConditions)
        {
            CheckKnown(p);
            if (!EventIndex.TryGetValue(ev, out var e)) throw new ArgumentException($"Event condition on unknown event '{ev}'.");
            if (role == EfaRole.Plant) CheckPlantSide(p, $"Plant condition of '{ev}'");
            var cp = ToCif(p);
            (role == EfaRole.Plant ? PlantConditions : SpecConditions)[e].Add(cp);
            invariants.Add(new CifInvariant(role == EfaRole.Plant ? CifComponentKind.Plant : CifComponentKind.Requirement, cp, cifEvents[e], p.ToString()));
        }

        var initialPredicates = new List<CifExpression>();
        var markedPredicates = new List<CifExpression>();
        for (var v = 0; v < Variables.Length; v++)
        {
            if (singleOwner[v] < 0)
                initialPredicates.Add(MakeInitialEquality(CifVariables[Automata.Length + v], Variables[v].InitialValue));
            if (Variables[v].MarkedValues != null)
                markedPredicates.Add(ToCif(((EfaExpression)Variables[v]).In(Variables[v].MarkedValues)));
        }
        foreach (var m in system.MarkingConditions)
        {
            CheckKnown(m);
            var cm = ToCif(m);
            MarkingConditions.Add(cm);
            markedPredicates.Add(cm);
        }

        // Single-owner variable initial values are conjoined into their owning automaton's InitialPredicate;
        // unassigned and shared variables stay in AdditionalInitialPredicates.
        Model = new CifModel(cifEvents, CifVariables, cifAutomata, invariants, initialPredicates, markedPredicates);
    }

    private static CifExpression MakeInitialEquality(CifVariable variable, int value) =>
        new CifBinaryExpression(
            CifBinaryOperator.Equal,
            new CifVariableReference(variable),
            variable.IsBoolean
                ? (CifExpression)(value != 0 ? CifBoolConstant.True : CifBoolConstant.False)
                : new CifIntConstant(value));

    public int[] InitialValuation()
    {
        var val = new int[SlotCount];
        for (var a = 0; a < Automata.Length; a++) val[a] = Automata[a].IndexOfLocation(Automata[a].InitialLocation);
        for (var v = 0; v < Variables.Length; v++) val[Automata.Length + v] = Variables[v].InitialValue;
        return val;
    }

    public EfaState ToState(IReadOnlyList<int> valuation, bool plantOnly = false)
    {
        var locs = new Dictionary<ExtendedFiniteAutomaton, int>();
        var vals = new Dictionary<EfaVariable, int>();
        for (var a = 0; a < Automata.Length; a++)
            if (!plantOnly || AutomatonRoles[a] == EfaRole.Plant) locs[Automata[a]] = valuation[a];
        for (var v = 0; v < Variables.Length; v++)
            if (!plantOnly || VariableRoles[v] == EfaRole.Plant) vals[Variables[v]] = valuation[Automata.Length + v];
        return new EfaState(locs, vals, true);
    }

    public string Format(IReadOnlyList<int> valuation, bool plantOnly)
    {
        var sb = new StringBuilder();
        for (var a = 0; a < Automata.Length; a++)
        {
            if (plantOnly && AutomatonRoles[a] != EfaRole.Plant) continue;
            if (sb.Length > 0) sb.Append('|');
            sb.Append(Automata[a].Name).Append('.').Append(Automata[a].Locations[valuation[a]]);
        }
        for (var v = 0; v < Variables.Length; v++)
        {
            if (plantOnly && VariableRoles[v] != EfaRole.Plant) continue;
            if (sb.Length > 0) sb.Append('|');
            var x = valuation[Automata.Length + v];
            sb.Append(Variables[v].Name).Append('=');
            sb.Append(Variables[v].IsBoolean ? (x != 0 ? "true" : "false") : x.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.Length == 0 ? "()" : sb.ToString();
    }
}
