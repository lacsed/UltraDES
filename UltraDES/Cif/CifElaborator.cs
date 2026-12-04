using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;

namespace UltraDES.Cif;

internal sealed class CifElaborator
{
    private readonly List<CifEvent> _events = new List<CifEvent>();
    private readonly List<CifVariable> _variables = new List<CifVariable>();
    private readonly List<AutomatonBuilder> _automataBuilders = new List<AutomatonBuilder>();
    private readonly List<VariableSlot> _variableSlots = new List<VariableSlot>();
    private readonly List<PendingInvariant> _pendingInvariants = new List<PendingInvariant>();
    private readonly List<(CifInitialDeclAst Ast, CifScope Scope)> _componentInitials = new List<(CifInitialDeclAst, CifScope)>();
    private readonly List<(CifMarkedDeclAst Ast, CifScope Scope)> _componentMarkeds = new List<(CifMarkedDeclAst, CifScope)>();
    private readonly List<CifScope> _allScopes = new List<CifScope>();

    private CifElaborator() { }

    public static CifModel ElaborateFromFile(string path)
    {
        if (path == null)
            throw new ArgumentNullException(nameof(path));
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"CIF file not found: '{fullPath}'.", fullPath);

        var imported = new HashSet<string>(StringComparer.Ordinal) { fullPath };
        var decls = new List<CifDeclAst>();
        LoadFileRecursive(fullPath, imported, decls);

        var elaborator = new CifElaborator();
        return elaborator.ElaborateDeclarations(decls);
    }

    public static CifModel ElaborateFromString(string text, string fileName, Func<string, string> importResolver)
    {
        if (text == null)
            throw new ArgumentNullException(nameof(text));
        string effectiveName = string.IsNullOrEmpty(fileName) ? "<string>" : fileName;

        var imported = new HashSet<string>(StringComparer.Ordinal) { effectiveName };
        var decls = new List<CifDeclAst>();
        LoadStringRecursive(text, effectiveName, importResolver, imported, decls);

        var elaborator = new CifElaborator();
        return elaborator.ElaborateDeclarations(decls);
    }

    private static void LoadFileRecursive(string fullPath, HashSet<string> imported, List<CifDeclAst> targetDecls)
    {
        string text = File.ReadAllText(fullPath);
        var fileAst = CifParser.Parse(text, fullPath);
        string baseDir = Path.GetDirectoryName(fullPath) ?? string.Empty;

        foreach (var decl in fileAst.Declarations)
        {
            if (decl is CifImportDeclAst imp)
            {
                string combined = Path.GetFullPath(Path.Combine(baseDir, imp.ImportPath));
                if (!imported.Add(combined))
                    continue;
                if (!File.Exists(combined))
                    throw new CifParseException($"Imported CIF file not found: '{imp.ImportPath}'.", imp.Span.FileName, imp.Span.Line, imp.Span.Column);
                LoadFileRecursive(combined, imported, targetDecls);
            }
            else
            {
                targetDecls.Add(decl);
            }
        }
    }

    private static void LoadStringRecursive(
        string text,
        string currentFileName,
        Func<string, string> importResolver,
        HashSet<string> imported,
        List<CifDeclAst> targetDecls)
    {
        var fileAst = CifParser.Parse(text, currentFileName);
        string currentDir = GetVirtualDirectory(currentFileName);

        foreach (var decl in fileAst.Declarations)
        {
            if (decl is CifImportDeclAst imp)
            {
                if (importResolver == null)
                    throw new CifParseException($"Cannot resolve import '{imp.ImportPath}' without an import resolver.", imp.Span.FileName, imp.Span.Line, imp.Span.Column);

                string key = string.IsNullOrEmpty(currentDir)
                    ? imp.ImportPath
                    : NormalizeVirtualPath(currentDir + "/" + imp.ImportPath);

                if (!imported.Add(key))
                    continue;

                string importedText = importResolver(key);
                if (importedText == null)
                    throw new CifParseException($"Imported CIF file not found: '{imp.ImportPath}'.", imp.Span.FileName, imp.Span.Line, imp.Span.Column);

                LoadStringRecursive(importedText, key, importResolver, imported, targetDecls);
            }
            else
            {
                targetDecls.Add(decl);
            }
        }
    }

    private static string GetVirtualDirectory(string name)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith("<"))
            return string.Empty;
        string normalized = name.Replace('\\', '/');
        int idx = normalized.LastIndexOf('/');
        return idx > 0 ? normalized.Substring(0, idx) : string.Empty;
    }

    private static string NormalizeVirtualPath(string path)
    {
        var parts = path.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part == ".")
                continue;
            if (part == ".." && stack.Count > 0 && stack[stack.Count - 1] != "..")
                stack.RemoveAt(stack.Count - 1);
            else
                stack.Add(part);
        }
        return string.Join("/", stack);
    }

    private CifModel ElaborateDeclarations(List<CifDeclAst> topDecls)
    {
        var root = new CifScope(string.Empty, null, null, false, null);
        _allScopes.Add(root);

        // Pass 1a: Register static skeleton (groups, definitions, automata, declarations).
        RegisterStaticSkeleton(root, topDecls);

        // Pass 1b: Expand declarations and instantiations in exact source order.
        var activeDefs = new HashSet<object>();
        ExpandGroupInOrder(root, topDecls, activeDefs);

        // Pass 2a: Resolve types, constants, and create all immutable CifVariable objects in declaration order.
        ValidateAllConstantsAndTypes();
        BuildVariables();

        // Pass 2b: Validate all algs and parameters, then elaborate automata, additional init/marked, and invariants.
        ValidateAllAlgsAndParams();

        var automata = new List<CifAutomaton>(_automataBuilders.Count);
        foreach (var builder in _automataBuilders)
        {
            automata.Add(ElaborateAutomaton(builder));
        }

        var addInits = new List<CifExpression>();
        foreach (var (initAst, scope) in _componentInitials)
        {
            foreach (var exprAst in initAst.Predicates)
            {
                var (expr, type) = ElaborateExpression(exprAst, scope, new HashSet<object>());
                RequireBool(type, exprAst.Span, "Component-level 'initial' predicate must be boolean.");
                addInits.Add(expr);
            }
        }

        var addMarkeds = new List<CifExpression>();
        foreach (var (markedAst, scope) in _componentMarkeds)
        {
            foreach (var exprAst in markedAst.Predicates)
            {
                var (expr, type) = ElaborateExpression(exprAst, scope, new HashSet<object>());
                RequireBool(type, exprAst.Span, "Component-level 'marked' predicate must be boolean.");
                addMarkeds.Add(expr);
            }
        }

        var invariants = new List<CifInvariant>();
        foreach (var pending in _pendingInvariants)
        {
            ElaborateInvariantInto(pending, invariants);
        }

        return new CifModel(_events, _variables, automata, invariants, addInits, addMarkeds);
    }

    // ==================== Pass 1: Structural Registration & Instantiation ====================

    private void RegisterStaticSkeleton(CifScope scope, List<CifDeclAst> body)
    {
        foreach (var decl in body)
        {
            switch (decl)
            {
                case CifGroupDefAst gd:
                    AddMember(scope, gd.Name, new GroupDefSymbol(gd, scope), gd.Span);
                    break;

                case CifAutomatonDefAst ad:
                    AddMember(scope, ad.Name, new AutomatonDefSymbol(ad, scope), ad.Span);
                    break;

                case CifGroupDeclAst g:
                {
                    var childScope = new CifScope(CombineName(scope.Prefix, g.Name), scope, scope.Root, false, null);
                    _allScopes.Add(childScope);
                    AddMember(scope, g.Name, new GroupScopeSymbol(childScope, g.Span), g.Span);
                    RegisterStaticSkeleton(childScope, g.Body);
                    break;
                }

                case CifAutomatonDeclAst a:
                {
                    string absName = CombineName(scope.Prefix, a.Name);
                    var autScope = new CifScope(absName, scope, scope.Root, true, a.Kind);
                    _allScopes.Add(autScope);
                    var builder = new AutomatonBuilder(absName, a.Kind, autScope, a.Body, a.Span);
                    AddMember(scope, a.Name, new AutomatonSymbol(builder, autScope, a.Span), a.Span);
                    RegisterAutomatonSkeleton(builder, autScope, a.Body);
                    break;
                }

                case CifEventDeclAst e:
                    RegisterEventSymbol(scope, e);
                    break;

                case CifConstDeclAst c:
                    AddMember(scope, c.Name, new ConstSymbol(c, scope), c.Span);
                    break;

                case CifAlgDeclAst alg:
                    AddMember(scope, alg.Name, new AlgSymbol(alg, scope), alg.Span);
                    break;

                case CifTypeDeclAst td:
                    AddMember(scope, td.Name, new TypeSymbol(td, scope), td.Span);
                    break;

                case CifEnumDeclAst ed:
                    RegisterEnumDecl(scope, ed);
                    break;

                // Instantiations, invariants, initial, marked handled in ExpandGroupInOrder
            }
        }
    }

    private void RegisterAutomatonSkeleton(AutomatonBuilder builder, CifScope autScope, List<CifDeclAst> body)
    {
        int locIndex = 0;
        int discIndex = 0;
        foreach (var decl in body)
        {
            switch (decl)
            {
                case CifEventDeclAst e:
                    RegisterEventSymbol(autScope, e);
                    break;

                case CifConstDeclAst c:
                    AddMember(autScope, c.Name, new ConstSymbol(c, autScope), c.Span);
                    break;

                case CifAlgDeclAst alg:
                    AddMember(autScope, alg.Name, new AlgSymbol(alg, autScope), alg.Span);
                    break;

                case CifTypeDeclAst td:
                    AddMember(autScope, td.Name, new TypeSymbol(td, autScope), td.Span);
                    break;

                case CifEnumDeclAst ed:
                    RegisterEnumDecl(autScope, ed);
                    break;

                case CifDiscDeclAst disc:
                {
                    var sym = new DiscVarSymbol(disc, builder, discIndex++);
                    AddMember(autScope, disc.Name, sym, disc.Span);
                    builder.DiscSymbols.Add(sym);
                    break;
                }

                case CifLocationDeclAst loc:
                {
                    int idx = locIndex++;
                    builder.Locations.Add(loc);
                    if (loc.Name != null)
                    {
                        AddMember(autScope, loc.Name, new LocationSymbol(builder, idx, loc.Span), loc.Span);
                    }
                    break;
                }

                case CifAlphabetDeclAst alpha:
                {
                    if (builder.AlphabetDecl != null)
                        throw ParseError($"Duplicate 'alphabet' declaration in automaton '{builder.Name}'.", alpha.Span);
                    builder.AlphabetDecl = alpha;
                    break;
                }

                case CifMonitorDeclAst mon:
                {
                    builder.MonitorDecls.Add(mon);
                    break;
                }
            }
        }
    }

    private void RegisterEventSymbol(CifScope scope, CifEventDeclAst e)
    {
        CifEventControllability effCtrl = e.Controllability;
        if (effCtrl == CifEventControllability.Unspecified)
        {
            if (e.Name.StartsWith("c_", StringComparison.Ordinal))
                effCtrl = CifEventControllability.Controllable;
            else if (e.Name.StartsWith("u_", StringComparison.Ordinal))
                effCtrl = CifEventControllability.Uncontrollable;
        }
        var sym = new EventSymbol(CombineName(scope.Prefix, e.Name), effCtrl, e.Span);
        AddMember(scope, e.Name, sym, e.Span);
    }

    private void RegisterEnumDecl(CifScope scope, CifEnumDeclAst ed)
    {
        var litNames = new string[ed.Literals.Count];
        for (int i = 0; i < ed.Literals.Count; i++)
            litNames[i] = ed.Literals[i].Name;
        var resolvedEnum = new ResolvedEnumType(CombineName(scope.Prefix, ed.Name), new ReadOnlyCollection<string>(litNames));
        AddMember(scope, ed.Name, new EnumTypeSymbol(ed, scope, resolvedEnum), ed.Span);

        for (int i = 0; i < ed.Literals.Count; i++)
        {
            AddMember(scope, ed.Literals[i].Name, new EnumLiteralSymbol(resolvedEnum, i, ed.Literals[i].Span), ed.Literals[i].Span);
        }
    }

    private void ExpandGroupInOrder(CifScope scope, List<CifDeclAst> body, HashSet<object> activeDefs)
    {
        foreach (var decl in body)
        {
            switch (decl)
            {
                case CifEventDeclAst e:
                    EmitEvent(scope, e.Name);
                    break;

                case CifGroupDeclAst g:
                {
                    var childSym = (GroupScopeSymbol)scope.Members[g.Name];
                    ExpandGroupInOrder(childSym.Scope, g.Body, activeDefs);
                    break;
                }

                case CifAutomatonDeclAst a:
                {
                    var autSym = (AutomatonSymbol)scope.Members[a.Name];
                    ExpandAutomatonInOrder(autSym.Builder);
                    break;
                }

                case CifInstantiationDeclAst inst:
                    ExpandInstantiation(scope, inst, activeDefs);
                    break;

                case CifInitialDeclAst init:
                    _componentInitials.Add((init, scope));
                    break;

                case CifMarkedDeclAst marked:
                    _componentMarkeds.Add((marked, scope));
                    break;

                case CifInvariantDeclAst inv:
                    _pendingInvariants.Add(new PendingInvariant(inv, scope, null, -1));
                    break;
            }
        }
    }

    private void ExpandAutomatonInOrder(AutomatonBuilder builder)
    {
        _automataBuilders.Add(builder);

        // Location variable first, then discrete variables in declaration order.
        _variableSlots.Add(new VariableSlot(builder, null));
        foreach (var discSym in builder.DiscSymbols)
        {
            _variableSlots.Add(new VariableSlot(builder, discSym));
        }

        int locIdx = 0;
        foreach (var decl in builder.Body)
        {
            switch (decl)
            {
                case CifEventDeclAst e:
                    EmitEvent(builder.Scope, e.Name);
                    break;

                case CifInitialDeclAst init:
                    _componentInitials.Add((init, builder.Scope));
                    break;

                case CifMarkedDeclAst marked:
                    _componentMarkeds.Add((marked, builder.Scope));
                    break;

                case CifInvariantDeclAst inv:
                    _pendingInvariants.Add(new PendingInvariant(inv, builder.Scope, builder, -1));
                    break;

                case CifLocationDeclAst loc:
                {
                    int currentLocIdx = locIdx++;
                    foreach (var locInv in loc.Invariants)
                    {
                        _pendingInvariants.Add(new PendingInvariant(locInv, builder.Scope, builder, currentLocIdx));
                    }
                    break;
                }
            }
        }
    }

    private void ExpandInstantiation(CifScope callSiteScope, CifInstantiationDeclAst inst, HashSet<object> activeDefs)
    {
        var defSym = ResolveSymbol(inst.Definition, callSiteScope);

        if (defSym is GroupDefSymbol gds)
        {
            if (!activeDefs.Add(gds.Ast))
                throw ParseError($"Cyclic instantiation of group definition '{gds.Ast.Name}'.", inst.Span);

            CheckArgCount(gds.Ast.Name, gds.Ast.Parameters.Count, inst.Arguments.Count, inst.Span);

            string absName = CombineName(callSiteScope.Prefix, inst.Name);
            var instanceScope = new CifScope(absName, gds.DefiningScope, callSiteScope.Root, false, null);
            _allScopes.Add(instanceScope);

            AddMember(callSiteScope, inst.Name, new GroupScopeSymbol(instanceScope, inst.Span), inst.Span);
            BindParameters(instanceScope, gds.Ast.Parameters, inst.Arguments, callSiteScope);
            RegisterStaticSkeleton(instanceScope, gds.Ast.Body);
            ExpandGroupInOrder(instanceScope, gds.Ast.Body, activeDefs);

            activeDefs.Remove(gds.Ast);
        }
        else if (defSym is AutomatonDefSymbol ads)
        {
            if (!activeDefs.Add(ads.Ast))
                throw ParseError($"Cyclic instantiation of automaton definition '{ads.Ast.Name}'.", inst.Span);

            CheckArgCount(ads.Ast.Name, ads.Ast.Parameters.Count, inst.Arguments.Count, inst.Span);

            string absName = CombineName(callSiteScope.Prefix, inst.Name);
            var instanceScope = new CifScope(absName, ads.DefiningScope, callSiteScope.Root, true, ads.Ast.Kind);
            _allScopes.Add(instanceScope);

            var builder = new AutomatonBuilder(absName, ads.Ast.Kind, instanceScope, ads.Ast.Body, inst.Span);
            AddMember(callSiteScope, inst.Name, new AutomatonSymbol(builder, instanceScope, inst.Span), inst.Span);
            BindParameters(instanceScope, ads.Ast.Parameters, inst.Arguments, callSiteScope);
            RegisterAutomatonSkeleton(builder, instanceScope, ads.Ast.Body);
            ExpandAutomatonInOrder(builder);

            activeDefs.Remove(ads.Ast);
        }
        else
        {
            throw ParseError($"'{inst.Definition}' is not a group or automaton definition.", inst.Definition.Span);
        }
    }

    private void BindParameters(CifScope instanceScope, List<CifParamAst> parameters, List<CifExprAst> args, CifScope callSiteScope)
    {
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            var arg = args[i];
            if (param is CifEventParamAst ep)
            {
                AddMember(instanceScope, ep.Name, new EventParamSymbol(ep.Controllability, arg, callSiteScope, ep.Span), ep.Span);
            }
            else if (param is CifAlgParamAst ap)
            {
                AddMember(instanceScope, ap.Name, new AlgParamSymbol(ap.Type, instanceScope, arg, callSiteScope, ap.Span), ap.Span);
            }
        }
    }

    private void EmitEvent(CifScope scope, string localName)
    {
        var sym = (EventSymbol)scope.Members[localName];
        if (sym.EffectiveCtrl != CifEventControllability.Unspecified && sym.Event == null)
        {
            var ev = new CifEvent(sym.AbsoluteName, sym.EffectiveCtrl == CifEventControllability.Controllable, _events.Count);
            _events.Add(ev);
            sym.Event = ev;
        }
    }

    private static void CheckArgCount(string defName, int expected, int actual, CifSourceSpan span)
    {
        if (expected != actual)
            throw ParseError($"Definition '{defName}' expects {expected} argument(s), but got {actual}.", span);
    }

    // ==================== Pass 2a: Types, Constants, Variables ====================

    private void ValidateAllConstantsAndTypes()
    {
        foreach (var scope in _allScopes)
        {
            foreach (var sym in scope.Members.Values)
            {
                if (sym is TypeSymbol ts)
                {
                    ResolveTypeSymbol(ts, new HashSet<object>());
                }
                else if (sym is ConstSymbol cs)
                {
                    ResolveConstSymbol(cs, new HashSet<object>());
                }
            }
        }
    }

    private void BuildVariables()
    {
        foreach (var slot in _variableSlots)
        {
            var builder = slot.Owner;
            if (slot.DiscVar == null)
            {
                // Location variable
                if (builder.Locations.Count == 0)
                    throw ParseError($"Automaton '{builder.Name}' must have at least one location.", builder.Span);

                bool hasNameless = false;
                var locNames = new string[builder.Locations.Count];
                for (int i = 0; i < builder.Locations.Count; i++)
                {
                    if (builder.Locations[i].Name == null)
                        hasNameless = true;
                    locNames[i] = builder.Locations[i].Name ?? string.Empty;
                }
                if (hasNameless && builder.Locations.Count > 1)
                    throw ParseError($"Automaton '{builder.Name}' cannot have a nameless location alongside other locations.", builder.Span);

                builder.LocationNames = new ReadOnlyCollection<string>(locNames);
                var locVar = new CifVariable(
                    name: builder.Name,
                    index: _variables.Count,
                    isLocationVariable: true,
                    isBoolean: false,
                    lower: 0,
                    upper: locNames.Length - 1,
                    valueNames: builder.LocationNames,
                    automatonName: builder.Name,
                    kind: builder.Kind);
                builder.LocationVariable = locVar;
                _variables.Add(locVar);
            }
            else
            {
                var dv = slot.DiscVar;
                var type = ResolveType(dv.Ast.Type, builder.Scope, new HashSet<object>());
                if (type.Kind == ResolvedTypeKind.Int && !type.IsBounded)
                    throw Unsupported("unbounded int", dv.Ast.Type.Span);

                bool isBool = type.Kind == ResolvedTypeKind.Bool;
                int lower;
                int upper;
                IReadOnlyList<string> valueNames = null;

                switch (type.Kind)
                {
                    case ResolvedTypeKind.Bool:
                        lower = 0;
                        upper = 1;
                        break;
                    case ResolvedTypeKind.Int:
                        lower = type.Lower;
                        upper = type.Upper;
                        break;
                    case ResolvedTypeKind.Enum:
                        lower = 0;
                        upper = type.EnumType.Literals.Count - 1;
                        valueNames = type.EnumType.Literals;
                        break;
                    default:
                        throw ParseError($"Unsupported discrete variable type in '{builder.Name}.{dv.Ast.Name}'.", dv.Ast.Type.Span);
                }

                dv.ResolvedType = type;
                dv.Variable = new CifVariable(
                    name: CombineName(builder.Name, dv.Ast.Name),
                    index: _variables.Count,
                    isLocationVariable: false,
                    isBoolean: isBool,
                    lower: lower,
                    upper: upper,
                    valueNames: valueNames,
                    automatonName: builder.Name,
                    kind: builder.Kind);
                builder.DiscreteVariables.Add(dv.Variable);
                _variables.Add(dv.Variable);
            }
        }
    }

    // ==================== Pass 2b: Validation, Automata, Invariants ====================

    private void ValidateAllAlgsAndParams()
    {
        foreach (var scope in _allScopes)
        {
            foreach (var sym in scope.Members.Values)
            {
                if (sym is AlgSymbol alg)
                {
                    ResolveAlgSymbol(alg, new HashSet<object>());
                }
                else if (sym is AlgParamSymbol ap)
                {
                    ResolveAlgParamSymbol(ap, new HashSet<object>());
                }
                else if (sym is EventParamSymbol ep)
                {
                    ValidateEventParamBinding(ep, new HashSet<object>());
                }
            }
        }
    }

    private CifAutomaton ElaborateAutomaton(AutomatonBuilder builder)
    {
        // 1. Explicit alphabet if declared
        List<CifEvent> explicitAlphabet = null;
        HashSet<CifEvent> explicitAlphabetSet = null;
        if (builder.AlphabetDecl != null)
        {
            explicitAlphabet = new List<CifEvent>(builder.AlphabetDecl.Events.Count);
            explicitAlphabetSet = new HashSet<CifEvent>();
            foreach (var evRef in builder.AlphabetDecl.Events)
            {
                var ev = ResolveEventRef(evRef, builder.Scope, evRef.Span);
                if (explicitAlphabetSet.Add(ev))
                    explicitAlphabet.Add(ev);
            }
        }

        // 2. Edges and implicit alphabet collection
        var edges = new List<CifEdge>();
        var implicitAlphabet = new List<CifEvent>();
        var implicitAlphabetSet = new HashSet<CifEvent>();

        for (int locIdx = 0; locIdx < builder.Locations.Count; locIdx++)
        {
            var loc = builder.Locations[locIdx];
            foreach (var edgeAst in loc.Edges)
            {
                // Target location
                int targetIdx = locIdx;
                if (edgeAst.TargetLocation != null)
                {
                    if (!builder.Scope.Members.TryGetValue(edgeAst.TargetLocation, out var targetSym) ||
                        targetSym is not LocationSymbol locSym ||
                        locSym.Owner != builder)
                    {
                        throw ParseError($"Unresolved target location '{edgeAst.TargetLocation}' in automaton '{builder.Name}'.", edgeAst.TargetSpan);
                    }
                    targetIdx = locSym.LocationIndex;
                }

                // Guard conjunction
                CifExpression guard = CifBoolConstant.True;
                if (edgeAst.Guards.Count > 0)
                {
                    CifExpression acc = null;
                    foreach (var gAst in edgeAst.Guards)
                    {
                        var (gExpr, gType) = ElaborateExpression(gAst, builder.Scope, new HashSet<object>());
                        RequireBool(gType, gAst.Span, "Edge guard must be a boolean expression.");
                        acc = acc == null ? gExpr : new CifBinaryExpression(CifBinaryOperator.And, acc, gExpr);
                    }
                    guard = acc;
                }

                // Updates
                var updates = ElaborateUpdates(edgeAst.Updates, builder);

                // Events (one CifEdge per event on the edge)
                foreach (var evRef in edgeAst.Events)
                {
                    var ev = ResolveEventRef(evRef, builder.Scope, evRef.Span);
                    if (explicitAlphabetSet != null && !explicitAlphabetSet.Contains(ev))
                    {
                        throw ParseError($"Edge uses event '{ev.Name}' which is not in the explicit alphabet of automaton '{builder.Name}'.", evRef.Span);
                    }
                    if (implicitAlphabetSet.Add(ev))
                        implicitAlphabet.Add(ev);

                    edges.Add(new CifEdge(ev, locIdx, targetIdx, guard, updates));
                }
            }
        }

        // 3. Monitors & final alphabet
        bool monitorAll = false;
        var explicitMonitors = new List<CifEvent>();
        var explicitMonitorSet = new HashSet<CifEvent>();

        foreach (var monDecl in builder.MonitorDecls)
        {
            if (monDecl.Events == null)
            {
                monitorAll = true;
            }
            else
            {
                foreach (var evRef in monDecl.Events)
                {
                    var ev = ResolveEventRef(evRef, builder.Scope, evRef.Span);
                    if (explicitAlphabetSet != null && !explicitAlphabetSet.Contains(ev))
                    {
                        throw ParseError($"Monitored event '{ev.Name}' is not in the explicit alphabet of automaton '{builder.Name}'.", evRef.Span);
                    }
                    if (explicitMonitorSet.Add(ev))
                        explicitMonitors.Add(ev);
                }
            }
        }

        List<CifEvent> finalAlphabet;
        if (explicitAlphabet != null)
        {
            finalAlphabet = explicitAlphabet;
        }
        else
        {
            finalAlphabet = implicitAlphabet;
            foreach (var monEv in explicitMonitors)
            {
                if (implicitAlphabetSet.Add(monEv))
                    finalAlphabet.Add(monEv);
            }
        }

        List<CifEvent> finalMonitors = monitorAll ? new List<CifEvent>(finalAlphabet) : explicitMonitors;

        // 4. Initial predicate (locations AND discrete variables)
        CifExpression locInit = BuildLocationPredicate(builder, isInitial: true);
        CifExpression initPred = locInit;

        if (!(initPred is CifBoolConstant bcInit && !bcInit.Value))
        {
            foreach (var dv in builder.DiscSymbols)
            {
                CifExpression varInit = BuildDiscVarInitialPredicate(dv, builder.Scope);
                if (varInit != null)
                    initPred = Conjoin(initPred, varInit);
            }
        }

        // 5. Marked predicate (locations)
        CifExpression markedPred = BuildLocationPredicate(builder, isInitial: false);

        return new CifAutomaton(
            name: builder.Name,
            kind: builder.Kind,
            locationVariable: builder.LocationVariable,
            locations: builder.LocationNames,
            discreteVariables: new ReadOnlyCollection<CifVariable>(builder.DiscreteVariables),
            alphabet: new ReadOnlyCollection<CifEvent>(finalAlphabet),
            monitors: new ReadOnlyCollection<CifEvent>(finalMonitors),
            edges: new ReadOnlyCollection<CifEdge>(edges),
            initialPredicate: initPred,
            markedPredicate: markedPred);
    }

    private CifExpression BuildLocationPredicate(AutomatonBuilder builder, bool isInitial)
    {
        CifExpression disj = null;
        var locVarRef = new CifVariableReference(builder.LocationVariable);

        for (int i = 0; i < builder.Locations.Count; i++)
        {
            var loc = builder.Locations[i];
            int count = isInitial ? loc.Initials.Count : loc.Markeds.Count;
            if (count == 0)
                continue;

            CifExpression cond = CifBoolConstant.True;
            if (isInitial)
            {
                foreach (var initDecl in loc.Initials)
                {
                    foreach (var pAst in initDecl.Predicates)
                    {
                        var (pExpr, pType) = ElaborateExpression(pAst, builder.Scope, new HashSet<object>());
                        RequireBool(pType, pAst.Span, "Location 'initial' predicate must be boolean.");
                        cond = Conjoin(cond, pExpr);
                    }
                }
            }
            else
            {
                foreach (var markedDecl in loc.Markeds)
                {
                    foreach (var pAst in markedDecl.Predicates)
                    {
                        var (pExpr, pType) = ElaborateExpression(pAst, builder.Scope, new HashSet<object>());
                        RequireBool(pType, pAst.Span, "Location 'marked' predicate must be boolean.");
                        cond = Conjoin(cond, pExpr);
                    }
                }
            }

            // Simplify constant location predicates (e.g., initial InitialOn / initial not InitialOn)
            if (TryEvaluateConstant(cond, loc.Span, out int constVal))
            {
                if (constVal == 0)
                    continue;
                cond = CifBoolConstant.True;
            }

            var atLoc = new CifBinaryExpression(CifBinaryOperator.Equal, locVarRef, new CifIntConstant(i));
            CifExpression term = cond is CifBoolConstant bc && bc.Value
                ? atLoc
                : new CifBinaryExpression(CifBinaryOperator.And, atLoc, cond);

            disj = disj == null ? term : new CifBinaryExpression(CifBinaryOperator.Or, disj, term);
        }

        return disj ?? CifBoolConstant.False;
    }

    private CifExpression BuildDiscVarInitialPredicate(DiscVarSymbol dv, CifScope scope)
    {
        var varRef = new CifVariableReference(dv.Variable);

        switch (dv.Ast.InitKind)
        {
            case CifDiscInitKind.Any:
                return null;

            case CifDiscInitKind.Default:
            {
                CifExpression defVal = dv.ResolvedType.Kind switch
                {
                    ResolvedTypeKind.Bool => CifBoolConstant.False,
                    ResolvedTypeKind.Enum => new CifIntConstant(0),
                    ResolvedTypeKind.Int => new CifIntConstant(dv.Variable.Lower <= 0 && dv.Variable.Upper >= 0 ? 0 : dv.Variable.Lower),
                    _ => new CifIntConstant(0)
                };
                return new CifBinaryExpression(CifBinaryOperator.Equal, varRef, defVal);
            }

            case CifDiscInitKind.SingleValue:
            {
                var initAst = dv.Ast.InitValues[0];
                var (valExpr, valType) = ElaborateExpression(initAst, scope, new HashSet<object>());
                CheckTypeCompatibility(dv.ResolvedType, valType, initAst.Span, $"Initial value type mismatch for discrete variable '{dv.Variable.Name}'.");
                CheckIntRangeIfConstant(dv.ResolvedType, valExpr, initAst.Span, $"Initial value for discrete variable '{dv.Variable.Name}'");
                return new CifBinaryExpression(CifBinaryOperator.Equal, varRef, valExpr);
            }

            case CifDiscInitKind.ValueSet:
            {
                CifExpression disj = null;
                foreach (var initAst in dv.Ast.InitValues)
                {
                    var (valExpr, valType) = ElaborateExpression(initAst, scope, new HashSet<object>());
                    CheckTypeCompatibility(dv.ResolvedType, valType, initAst.Span, $"Initial value type mismatch for discrete variable '{dv.Variable.Name}'.");
                    CheckIntRangeIfConstant(dv.ResolvedType, valExpr, initAst.Span, $"Initial value for discrete variable '{dv.Variable.Name}'");
                    var eq = new CifBinaryExpression(CifBinaryOperator.Equal, varRef, valExpr);
                    disj = disj == null ? eq : new CifBinaryExpression(CifBinaryOperator.Or, disj, eq);
                }
                return disj;
            }

            default:
                return null;
        }
    }

    private IReadOnlyList<CifUpdate> ElaborateUpdates(List<CifUpdateAst> updateAsts, AutomatonBuilder builder)
    {
        if (updateAsts.Count == 0)
            return Array.Empty<CifUpdate>();

        var assigned = new Dictionary<CifVariable, CifExpression>();
        var orderedVars = new List<CifVariable>();

        ElaborateUpdateListInto(updateAsts, builder, assigned, orderedVars);

        var result = new CifUpdate[orderedVars.Count];
        for (int i = 0; i < orderedVars.Count; i++)
        {
            var v = orderedVars[i];
            result[i] = new CifUpdate(v, assigned[v]);
        }
        return new ReadOnlyCollection<CifUpdate>(result);
    }

    private void ElaborateUpdateListInto(
        List<CifUpdateAst> updateAsts,
        AutomatonBuilder builder,
        Dictionary<CifVariable, CifExpression> assigned,
        List<CifVariable> orderedVars)
    {
        foreach (var upd in updateAsts)
        {
            if (upd is CifAssignUpdateAst assign)
            {
                if (assign.VariableName.IndexOf('.') >= 0 || assign.VariableName.StartsWith("^", StringComparison.Ordinal))
                    throw ParseError($"Cannot update '{assign.VariableName}': edges may only update discrete variables declared in the same automaton '{builder.Name}'.", assign.Span);

                if (!builder.Scope.Members.TryGetValue(assign.VariableName, out var sym))
                {
                    // Check if it exists in an outer scope for a clearer diagnostic.
                    if (TryLookupSimple(assign.VariableName, builder.Scope) != null)
                        throw ParseError($"Cannot update '{assign.VariableName}': variable is not declared in automaton '{builder.Name}'.", assign.Span);
                    throw ParseError($"Unresolved variable '{assign.VariableName}' in update.", assign.Span);
                }

                if (sym is not DiscVarSymbol dv || dv.Owner != builder)
                    throw ParseError($"Cannot assign to '{assign.VariableName}': target must be a discrete variable of automaton '{builder.Name}'.", assign.Span);

                var (rhsExpr, rhsType) = ElaborateExpression(assign.Value, builder.Scope, new HashSet<object>());
                CheckTypeCompatibility(dv.ResolvedType, rhsType, assign.Value.Span, $"Type mismatch in assignment to '{dv.Variable.Name}'.");

                if (assigned.ContainsKey(dv.Variable))
                    throw ParseError($"Duplicate assignment to variable '{dv.Variable.Name}' on the same edge.", assign.Span);

                assigned[dv.Variable] = rhsExpr;
                orderedVars.Add(dv.Variable);
            }
            else if (upd is CifIfUpdateAst ifUpd)
            {
                var branchConds = new List<CifExpression>(ifUpd.Branches.Count);
                var branchMaps = new List<Dictionary<CifVariable, CifExpression>>(ifUpd.Branches.Count);
                var touchedVars = new List<CifVariable>();
                var touchedSet = new HashSet<CifVariable>();

                foreach (var (guards, thenUpds) in ifUpd.Branches)
                {
                    CifExpression cond = null;
                    foreach (var gAst in guards)
                    {
                        var (gExpr, gType) = ElaborateExpression(gAst, builder.Scope, new HashSet<object>());
                        RequireBool(gType, gAst.Span, "Guard in 'if' update must be boolean.");
                        cond = cond == null ? gExpr : new CifBinaryExpression(CifBinaryOperator.And, cond, gExpr);
                    }
                    branchConds.Add(cond);

                    var bMap = new Dictionary<CifVariable, CifExpression>();
                    var bOrder = new List<CifVariable>();
                    ElaborateUpdateListInto(thenUpds, builder, bMap, bOrder);
                    branchMaps.Add(bMap);

                    foreach (var v in bOrder)
                    {
                        if (touchedSet.Add(v))
                            touchedVars.Add(v);
                    }
                }

                Dictionary<CifVariable, CifExpression> elseMap = null;
                if (ifUpd.ElseUpdates != null)
                {
                    elseMap = new Dictionary<CifVariable, CifExpression>();
                    var eOrder = new List<CifVariable>();
                    ElaborateUpdateListInto(ifUpd.ElseUpdates, builder, elseMap, eOrder);
                    foreach (var v in eOrder)
                    {
                        if (touchedSet.Add(v))
                            touchedVars.Add(v);
                    }
                }

                foreach (var v in touchedVars)
                {
                    if (assigned.ContainsKey(v))
                        throw ParseError($"Duplicate assignment to variable '{v.Name}' on the same edge.", ifUpd.Span);

                    var selfRef = new CifVariableReference(v);
                    var vals = new List<CifExpression>(branchMaps.Count);
                    foreach (var bMap in branchMaps)
                    {
                        vals.Add(bMap.TryGetValue(v, out var e) ? e : selfRef);
                    }
                    CifExpression elseExpr = elseMap != null && elseMap.TryGetValue(v, out var ee) ? ee : selfRef;

                    assigned[v] = new CifIfExpression(branchConds, vals, elseExpr);
                    orderedVars.Add(v);
                }
            }
        }
    }

    private void ElaborateInvariantInto(PendingInvariant pending, List<CifInvariant> output)
    {
        var ast = pending.Ast;
        CifComponentKind kind = ast.Kind ?? (pending.EnclosingAutomaton?.Kind ?? CifComponentKind.Requirement);
        string source = ast.Span.FormatSource();

        var (rawPred, predType) = ElaborateExpression(ast.Predicate, pending.Scope, new HashSet<object>());
        RequireBool(predType, ast.Predicate.Span, "Invariant predicate must be a boolean expression.");

        CifExpression WrapWithLocation(CifExpression inner)
        {
            if (pending.EnclosingAutomaton == null || pending.LocationIndex < 0)
                return inner;
            var atLoc = new CifBinaryExpression(
                CifBinaryOperator.Equal,
                new CifVariableReference(pending.EnclosingAutomaton.LocationVariable),
                new CifIntConstant(pending.LocationIndex));
            return new CifBinaryExpression(CifBinaryOperator.Implies, atLoc, inner);
        }

        switch (ast.Form)
        {
            case CifInvariantForm.State:
            {
                output.Add(new CifInvariant(kind, WrapWithLocation(rawPred), null, source));
                break;
            }

            case CifInvariantForm.Needs:
            {
                var pred = WrapWithLocation(rawPred);
                foreach (var evRef in ast.Events)
                {
                    var ev = ResolveEventRef(evRef, pending.Scope, evRef.Span);
                    output.Add(new CifInvariant(kind, pred, ev, source));
                }
                break;
            }

            case CifInvariantForm.Disables:
            {
                var notPred = new CifUnaryExpression(CifUnaryOperator.Not, rawPred);
                var pred = WrapWithLocation(notPred);
                foreach (var evRef in ast.Events)
                {
                    var ev = ResolveEventRef(evRef, pending.Scope, evRef.Span);
                    output.Add(new CifInvariant(kind, pred, ev, source));
                }
                break;
            }
        }
    }

    // ==================== Type, Constant, Alg, Event & Expression Resolution ====================

    private ResolvedType ResolveType(CifTypeAst typeAst, CifScope scope, HashSet<object> visitingTypes)
    {
        switch (typeAst)
        {
            case CifBoolTypeAst:
                return ResolvedType.Bool;

            case CifIntTypeAst it:
                if (!it.IsBounded)
                    return ResolvedType.UnboundedInt;
                int lo = EvaluateIntConst(it.Lower, scope, "Integer type lower bound must be a constant integer.");
                int hi = EvaluateIntConst(it.Upper, scope, "Integer type upper bound must be a constant integer.");
                if (lo > hi)
                    throw ParseError($"Invalid integer range [{lo}..{hi}]: lower bound exceeds upper bound.", it.Span);
                return ResolvedType.BoundedInt(lo, hi);

            case CifNamedTypeAst nt:
            {
                var sym = ResolveSymbol(nt.Reference, scope);
                if (sym is EnumTypeSymbol es)
                    return ResolvedType.Enum(es.ResolvedEnum);
                if (sym is TypeSymbol ts)
                    return ResolveTypeSymbol(ts, visitingTypes);
                throw ParseError($"'{nt.Reference}' does not refer to a type.", nt.Span);
            }

            default:
                throw ParseError("Unknown type construct.", typeAst.Span);
        }
    }

    private ResolvedType ResolveTypeSymbol(TypeSymbol ts, HashSet<object> visitingTypes)
    {
        if (ts.Resolved != null)
            return ts.Resolved;
        if (!visitingTypes.Add(ts))
            throw ParseError($"Cyclic type declaration '{ts.Ast.Name}'.", ts.Ast.Span);
        var resolved = ResolveType(ts.Ast.Type, ts.DeclScope, visitingTypes);
        visitingTypes.Remove(ts);
        ts.Resolved = resolved;
        return resolved;
    }

    private (CifExpression Expr, ResolvedType Type) ResolveConstSymbol(ConstSymbol cs, HashSet<object> visitingConsts)
    {
        if (cs.EvaluatedExpr != null)
            return (cs.EvaluatedExpr, cs.DeclaredType);
        if (!visitingConsts.Add(cs))
            throw ParseError($"Cyclic constant declaration '{cs.Ast.Name}'.", cs.Ast.Span);

        var declType = ResolveType(cs.Ast.Type, cs.DeclScope, new HashSet<object>());
        var (valExpr, valType) = EvaluateConstantExpression(cs.Ast.Value, cs.DeclScope, visitingConsts);
        visitingConsts.Remove(cs);

        CheckTypeCompatibility(declType, valType, cs.Ast.Value.Span, $"Type mismatch in constant '{cs.Ast.Name}'.");
        CheckIntRangeIfConstant(declType, valExpr, cs.Ast.Value.Span, $"Constant '{cs.Ast.Name}'");

        cs.DeclaredType = declType;
        cs.EvaluatedExpr = valExpr;
        return (valExpr, declType);
    }

    private (CifExpression Expr, ResolvedType Type) ResolveAlgSymbol(AlgSymbol alg, HashSet<object> activeAlgs)
    {
        if (alg.ElaboratedExpr != null)
            return (alg.ElaboratedExpr, alg.DeclaredType);
        if (!activeAlgs.Add(alg))
            throw ParseError($"Cyclic algebraic variable declaration '{alg.Ast.Name}'.", alg.Ast.Span);

        var declType = ResolveType(alg.Ast.Type, alg.DeclScope, new HashSet<object>());
        var (expr, exprType) = ElaborateExpression(alg.Ast.Value, alg.DeclScope, activeAlgs);
        activeAlgs.Remove(alg);

        CheckTypeCompatibility(declType, exprType, alg.Ast.Value.Span, $"Type mismatch in algebraic variable '{alg.Ast.Name}'.");

        alg.DeclaredType = declType;
        alg.ElaboratedExpr = expr;
        return (expr, declType);
    }

    private (CifExpression Expr, ResolvedType Type) ResolveAlgParamSymbol(AlgParamSymbol ap, HashSet<object> activeAlgs)
    {
        if (ap.ElaboratedExpr != null)
            return (ap.ElaboratedExpr, ap.DeclaredType);
        if (!activeAlgs.Add(ap))
            throw ParseError("Cyclic algebraic parameter reference.", ap.ParamSpan);

        var declType = ResolveType(ap.TypeAst, ap.ParamTypeScope, new HashSet<object>());
        var (expr, exprType) = ElaborateExpression(ap.ArgAst, ap.CallSiteScope, activeAlgs);
        activeAlgs.Remove(ap);

        CheckTypeCompatibility(declType, exprType, ap.ArgAst.Span, "Type mismatch in algebraic parameter argument.");

        ap.DeclaredType = declType;
        ap.ElaboratedExpr = expr;
        return (expr, declType);
    }

    private EventSymbol ValidateEventParamBinding(EventParamSymbol ep, HashSet<object> visited)
    {
        if (!visited.Add(ep))
            throw ParseError("Cyclic event parameter binding.", ep.ParamSpan);
        if (ep.ArgAst is not CifNameRefAst nr)
            throw ParseError("Expected an event reference for event parameter.", ep.ArgAst.Span);

        var sym = ResolveSymbol(nr, ep.CallSiteScope);
        EventSymbol resolved;
        if (sym is EventSymbol es)
        {
            resolved = es;
        }
        else if (sym is EventParamSymbol innerEp)
        {
            resolved = ValidateEventParamBinding(innerEp, visited);
        }
        else
        {
            throw ParseError($"'{nr}' is not an event.", nr.Span);
        }

        visited.Remove(ep);

        if (ep.RequiredCtrl == CifEventControllability.Controllable)
        {
            if (resolved.EffectiveCtrl == CifEventControllability.Uncontrollable)
                throw ParseError($"Uncontrollable event '{resolved.AbsoluteName}' cannot be passed to controllable parameter.", ep.ArgAst.Span);
            if (resolved.EffectiveCtrl == CifEventControllability.Unspecified)
                throw ParseError($"Event '{resolved.AbsoluteName}' without controllability cannot be passed to controllable parameter.", ep.ArgAst.Span);
        }
        else if (ep.RequiredCtrl == CifEventControllability.Uncontrollable)
        {
            if (resolved.EffectiveCtrl == CifEventControllability.Controllable)
                throw ParseError($"Controllable event '{resolved.AbsoluteName}' cannot be passed to uncontrollable parameter.", ep.ArgAst.Span);
            if (resolved.EffectiveCtrl == CifEventControllability.Unspecified)
                throw ParseError($"Event '{resolved.AbsoluteName}' without controllability cannot be passed to uncontrollable parameter.", ep.ArgAst.Span);
        }

        return resolved;
    }

    private CifEvent ResolveEventRef(CifNameRefAst nr, CifScope scope, CifSourceSpan useSpan)
    {
        var sym = ResolveSymbol(nr, scope);
        EventSymbol evSym;
        if (sym is EventSymbol es)
        {
            evSym = es;
        }
        else if (sym is EventParamSymbol ep)
        {
            evSym = ValidateEventParamBinding(ep, new HashSet<object>());
        }
        else
        {
            throw ParseError($"'{nr}' is not an event.", nr.Span);
        }

        if (evSym.EffectiveCtrl == CifEventControllability.Unspecified || evSym.Event == null)
            throw Unsupported("event without controllability", useSpan);

        return evSym.Event;
    }

    private int EvaluateIntConst(CifExprAst ast, CifScope scope, string errorMsg)
    {
        var (expr, type) = EvaluateConstantExpression(ast, scope, new HashSet<object>());
        if (type.Kind != ResolvedTypeKind.Int)
            throw ParseError(errorMsg, ast.Span);
        return ((CifIntConstant)expr).Value;
    }

    private (CifExpression Expr, ResolvedType Type) EvaluateConstantExpression(
        CifExprAst ast,
        CifScope scope,
        HashSet<object> visitingConsts)
    {
        switch (ast)
        {
            case CifBoolLitAst b:
                return (b.Value ? CifBoolConstant.True : CifBoolConstant.False, ResolvedType.Bool);

            case CifIntLitAst n:
                if (n.RawValue > int.MaxValue)
                    throw ParseError($"Integer literal '{n.RawValue}' is out of 32-bit signed range.", n.Span);
                return (new CifIntConstant((int)n.RawValue), ResolvedType.UnboundedInt);

            case CifNameRefAst nr:
            {
                var sym = ResolveSymbol(nr, scope);
                if (sym is ConstSymbol cs)
                    return ResolveConstSymbol(cs, visitingConsts);
                if (sym is EnumLiteralSymbol el)
                    return (new CifIntConstant(el.ValueIndex), ResolvedType.Enum(el.EnumType));
                throw ParseError($"'{nr}' is not a compile-time constant.", nr.Span);
            }

            case CifUnaryExprAst u:
            {
                if (u.Op == CifAstUnaryOp.Negate && u.Operand is CifIntLitAst lit && lit.RawValue == (long)int.MaxValue + 1L)
                    return (new CifIntConstant(int.MinValue), ResolvedType.UnboundedInt);

                var (opExpr, opType) = EvaluateConstantExpression(u.Operand, scope, visitingConsts);
                switch (u.Op)
                {
                    case CifAstUnaryOp.Not:
                        RequireBool(opType, u.Operand.Span, "'not' requires a boolean operand.");
                        return (((CifBoolConstant)opExpr).Value ? CifBoolConstant.False : CifBoolConstant.True, ResolvedType.Bool);
                    case CifAstUnaryOp.Plus:
                        RequireInt(opType, u.Operand.Span, "Unary '+' requires an integer operand.");
                        return (opExpr, ResolvedType.UnboundedInt);
                    case CifAstUnaryOp.Negate:
                    {
                        RequireInt(opType, u.Operand.Span, "Unary '-' requires an integer operand.");
                        int v = ((CifIntConstant)opExpr).Value;
                        if (v == int.MinValue)
                            throw ParseError("Integer overflow in constant negation.", u.Span);
                        return (new CifIntConstant(-v), ResolvedType.UnboundedInt);
                    }
                    case CifAstUnaryOp.Abs:
                    {
                        RequireInt(opType, u.Operand.Span, "'abs' requires an integer operand.");
                        int v = ((CifIntConstant)opExpr).Value;
                        if (v == int.MinValue)
                            throw ParseError("Integer overflow in constant abs().", u.Span);
                        return (new CifIntConstant(Math.Abs(v)), ResolvedType.UnboundedInt);
                    }
                    default:
                        throw ParseError("Unknown unary operator.", u.Span);
                }
            }

            case CifBinaryExprAst b:
            {
                var (lExpr, lType) = EvaluateConstantExpression(b.Left, scope, visitingConsts);
                var (rExpr, rType) = EvaluateConstantExpression(b.Right, scope, visitingConsts);
                var resType = ValidateBinaryTypes(b.Op, lType, rType, b.Span);
                var bin = new CifBinaryExpression(b.Op, lExpr, rExpr);
                int val;
                try
                {
                    val = bin.Evaluate(Array.Empty<int>());
                }
                catch (CifEvaluationException ex)
                {
                    throw ParseError(ex.Message, b.Span);
                }
                return resType.Kind == ResolvedTypeKind.Bool
                    ? (val != 0 ? CifBoolConstant.True : CifBoolConstant.False, ResolvedType.Bool)
                    : (new CifIntConstant(val), ResolvedType.UnboundedInt);
            }

            case CifIfExprAst ifAst:
            {
                var (elseExpr, elseType) = EvaluateConstantExpression(ifAst.ElseValue, scope, visitingConsts);
                CifExpression chosen = null;
                foreach (var (guards, valAst) in ifAst.Branches)
                {
                    bool allTrue = true;
                    foreach (var gAst in guards)
                    {
                        var (gExpr, gType) = EvaluateConstantExpression(gAst, scope, visitingConsts);
                        RequireBool(gType, gAst.Span, "'if' condition must be boolean.");
                        if (!((CifBoolConstant)gExpr).Value)
                            allTrue = false;
                    }
                    var (vExpr, vType) = EvaluateConstantExpression(valAst, scope, visitingConsts);
                    CheckTypeCompatibility(elseType, vType, valAst.Span, "Incompatible branch types in 'if' expression.");
                    if (allTrue && chosen == null)
                        chosen = vExpr;
                }
                return (chosen ?? elseExpr, elseType);
            }

            case CifSwitchExprAst swAst:
            {
                var (ctrlExpr, ctrlType) = EvaluateConstantExpression(swAst.Control, scope, visitingConsts);
                int ctrlVal = ctrlExpr.Evaluate(Array.Empty<int>());
                ResolvedType resultType = null;
                CifExpression matched = null;
                var covered = new HashSet<int>();

                foreach (var (keyAst, valAst, _) in swAst.Cases)
                {
                    var (kExpr, kType) = EvaluateConstantExpression(keyAst, scope, visitingConsts);
                    CheckTypeCompatibility(ctrlType, kType, keyAst.Span, "Incompatible case key type in constant 'switch' expression.");
                    int kVal = kExpr.Evaluate(Array.Empty<int>());
                    covered.Add(kVal);

                    var (vExpr, vType) = EvaluateConstantExpression(valAst, scope, visitingConsts);
                    if (resultType == null)
                        resultType = vType;
                    else
                        CheckTypeCompatibility(resultType, vType, valAst.Span, "Incompatible branch types in constant 'switch' expression.");

                    if (matched == null && kVal == ctrlVal)
                        matched = vExpr;
                }

                if (swAst.ElseValue != null)
                {
                    var (eExpr, eType) = EvaluateConstantExpression(swAst.ElseValue, scope, visitingConsts);
                    if (resultType == null)
                        resultType = eType;
                    else
                        CheckTypeCompatibility(resultType, eType, swAst.ElseValue.Span, "Incompatible 'else' branch type in constant 'switch' expression.");
                    return (matched ?? eExpr, resultType);
                }

                bool exhaustive = (ctrlType.Kind == ResolvedTypeKind.Bool && covered.Count == 2) ||
                                  (ctrlType.Kind == ResolvedTypeKind.Enum && covered.Count == ctrlType.EnumType.Literals.Count);
                if (!exhaustive || matched == null)
                    throw ParseError("Constant 'switch' expression is missing a matching case or 'else' branch.", swAst.Span);

                return (matched, resultType);
            }

            default:
                throw ParseError("Expected a constant expression.", ast.Span);
        }
    }

    private (CifExpression Expr, ResolvedType Type) ElaborateExpression(
        CifExprAst ast,
        CifScope scope,
        HashSet<object> activeAlgs)
    {
        switch (ast)
        {
            case CifBoolLitAst b:
                return (b.Value ? CifBoolConstant.True : CifBoolConstant.False, ResolvedType.Bool);

            case CifIntLitAst n:
                if (n.RawValue > int.MaxValue)
                    throw ParseError($"Integer literal '{n.RawValue}' is out of 32-bit signed range.", n.Span);
                return (new CifIntConstant((int)n.RawValue), ResolvedType.UnboundedInt);

            case CifNameRefAst nr:
            {
                var sym = ResolveSymbol(nr, scope);
                switch (sym)
                {
                    case LocationSymbol loc:
                        return (
                            new CifBinaryExpression(
                                CifBinaryOperator.Equal,
                                new CifVariableReference(loc.Owner.LocationVariable),
                                new CifIntConstant(loc.LocationIndex)),
                            ResolvedType.Bool);

                    case DiscVarSymbol dv:
                        return (new CifVariableReference(dv.Variable), dv.ResolvedType);

                    case ConstSymbol cs:
                        return ResolveConstSymbol(cs, new HashSet<object>());

                    case EnumLiteralSymbol el:
                        return (new CifIntConstant(el.ValueIndex), ResolvedType.Enum(el.EnumType));

                    case AlgSymbol alg:
                        return ResolveAlgSymbol(alg, activeAlgs);

                    case AlgParamSymbol ap:
                        return ResolveAlgParamSymbol(ap, activeAlgs);

                    default:
                        throw ParseError($"'{nr}' cannot be used as a value in an expression.", nr.Span);
                }
            }

            case CifUnaryExprAst u:
            {
                if (u.Op == CifAstUnaryOp.Negate && u.Operand is CifIntLitAst lit && lit.RawValue == (long)int.MaxValue + 1L)
                    return (new CifIntConstant(int.MinValue), ResolvedType.UnboundedInt);

                var (opExpr, opType) = ElaborateExpression(u.Operand, scope, activeAlgs);
                switch (u.Op)
                {
                    case CifAstUnaryOp.Not:
                        RequireBool(opType, u.Operand.Span, "'not' requires a boolean operand.");
                        return (new CifUnaryExpression(CifUnaryOperator.Not, opExpr), ResolvedType.Bool);

                    case CifAstUnaryOp.Plus:
                        RequireInt(opType, u.Operand.Span, "Unary '+' requires an integer operand.");
                        return (opExpr, ResolvedType.UnboundedInt);

                    case CifAstUnaryOp.Negate:
                        RequireInt(opType, u.Operand.Span, "Unary '-' requires an integer operand.");
                        if (opExpr is CifIntConstant ic && ic.Value != int.MinValue)
                            return (new CifIntConstant(-ic.Value), ResolvedType.UnboundedInt);
                        return (new CifUnaryExpression(CifUnaryOperator.Negate, opExpr), ResolvedType.UnboundedInt);

                    case CifAstUnaryOp.Abs:
                        RequireInt(opType, u.Operand.Span, "'abs' requires an integer operand.");
                        if (opExpr is CifIntConstant absConst)
                        {
                            if (absConst.Value == int.MinValue)
                                throw ParseError("Integer overflow in abs(-2147483648).", u.Span);
                            return (new CifIntConstant(Math.Abs(absConst.Value)), ResolvedType.UnboundedInt);
                        }
                        return (
                            new CifIfExpression(
                                new CifExpression[] { new CifBinaryExpression(CifBinaryOperator.Less, opExpr, new CifIntConstant(0)) },
                                new CifExpression[] { new CifUnaryExpression(CifUnaryOperator.Negate, opExpr) },
                                opExpr),
                            ResolvedType.UnboundedInt);

                    default:
                        throw ParseError("Unknown unary operator.", u.Span);
                }
            }

            case CifBinaryExprAst b:
            {
                var (lExpr, lType) = ElaborateExpression(b.Left, scope, activeAlgs);
                var (rExpr, rType) = ElaborateExpression(b.Right, scope, activeAlgs);
                var resType = ValidateBinaryTypes(b.Op, lType, rType, b.Span);
                return (new CifBinaryExpression(b.Op, lExpr, rExpr), resType);
            }

            case CifIfExprAst ifAst:
            {
                var conds = new List<CifExpression>(ifAst.Branches.Count);
                var vals = new List<CifExpression>(ifAst.Branches.Count);
                var (elseExpr, elseType) = ElaborateExpression(ifAst.ElseValue, scope, activeAlgs);

                foreach (var (guards, valAst) in ifAst.Branches)
                {
                    CifExpression cond = null;
                    foreach (var gAst in guards)
                    {
                        var (gExpr, gType) = ElaborateExpression(gAst, scope, activeAlgs);
                        RequireBool(gType, gAst.Span, "'if' condition must be boolean.");
                        cond = cond == null ? gExpr : new CifBinaryExpression(CifBinaryOperator.And, cond, gExpr);
                    }
                    var (vExpr, vType) = ElaborateExpression(valAst, scope, activeAlgs);
                    CheckTypeCompatibility(elseType, vType, valAst.Span, "Incompatible branch types in 'if' expression.");
                    conds.Add(cond);
                    vals.Add(vExpr);
                }

                return (new CifIfExpression(conds, vals, elseExpr), WidenType(elseType));
            }

            case CifSwitchExprAst swAst:
                return ElaborateSwitchExpression(swAst, scope, activeAlgs);

            default:
                throw ParseError("Unknown expression construct.", ast.Span);
        }
    }

    private (CifExpression Expr, ResolvedType Type) ElaborateSwitchExpression(
        CifSwitchExprAst swAst,
        CifScope scope,
        HashSet<object> activeAlgs)
    {
        // Check if switching on an automaton's location.
        if (swAst.Control is CifNameRefAst ctrlRef && TryResolveSymbol(ctrlRef, scope) is AutomatonSymbol autSym)
        {
            var aut = autSym.Builder;
            var locVarRef = new CifVariableReference(aut.LocationVariable);
            var conds = new List<CifExpression>(swAst.Cases.Count);
            var vals = new List<CifExpression>(swAst.Cases.Count);
            var coveredLocs = new HashSet<int>();
            ResolvedType resultType = null;

            foreach (var (keyAst, valAst, caseSpan) in swAst.Cases)
            {
                if (keyAst is not CifNameRefAst keyRef || keyRef.IsAbsolute || keyRef.Parts.Count != 1)
                    throw ParseError("Expected location name in automaton 'switch' case.", keyAst.Span);
                if (!aut.Scope.Members.TryGetValue(keyRef.Parts[0], out var locSymObj) ||
                    locSymObj is not LocationSymbol locSym ||
                    locSym.Owner != aut)
                    throw ParseError($"Unresolved location '{keyRef.Parts[0]}' of automaton '{aut.Name}' in 'switch'.", keyAst.Span);
                if (!coveredLocs.Add(locSym.LocationIndex))
                    throw ParseError($"Duplicate location '{keyRef.Parts[0]}' in 'switch'.", caseSpan);

                var (vExpr, vType) = ElaborateExpression(valAst, scope, activeAlgs);
                if (resultType == null)
                    resultType = vType;
                else
                    CheckTypeCompatibility(resultType, vType, valAst.Span, "Incompatible branch types in 'switch' expression.");

                conds.Add(new CifBinaryExpression(CifBinaryOperator.Equal, locVarRef, new CifIntConstant(locSym.LocationIndex)));
                vals.Add(vExpr);
            }

            CifExpression elseExpr;
            if (swAst.ElseValue != null)
            {
                var (eExpr, eType) = ElaborateExpression(swAst.ElseValue, scope, activeAlgs);
                if (resultType == null)
                    resultType = eType;
                else
                    CheckTypeCompatibility(resultType, eType, swAst.ElseValue.Span, "Incompatible 'else' branch type in 'switch' expression.");
                elseExpr = eExpr;
            }
            else
            {
                if (coveredLocs.Count != aut.Locations.Count)
                    throw ParseError($"'switch' on automaton '{aut.Name}' does not cover all locations and has no 'else' branch.", swAst.Span);
                if (vals.Count == 1)
                    return (vals[0], WidenType(resultType));
                elseExpr = vals[vals.Count - 1];
                conds.RemoveAt(conds.Count - 1);
                vals.RemoveAt(vals.Count - 1);
            }

            if (conds.Count == 0)
                return (elseExpr, WidenType(resultType));
            return (new CifIfExpression(conds, vals, elseExpr), WidenType(resultType));
        }

        // Value switch
        var (ctrlExpr, ctrlType) = ElaborateExpression(swAst.Control, scope, activeAlgs);
        var valConds = new List<CifExpression>(swAst.Cases.Count);
        var valResults = new List<CifExpression>(swAst.Cases.Count);
        var coveredValues = new HashSet<int>();
        ResolvedType valResultType = null;

        foreach (var (keyAst, valAst, _) in swAst.Cases)
        {
            var (kExpr, kType) = ElaborateExpression(keyAst, scope, activeAlgs);
            CheckTypeCompatibility(ctrlType, kType, keyAst.Span, "Incompatible case key type in 'switch' expression.");
            if (TryEvaluateConstant(kExpr, keyAst.Span, out int constKey))
                coveredValues.Add(constKey);

            var (vExpr, vType) = ElaborateExpression(valAst, scope, activeAlgs);
            if (valResultType == null)
                valResultType = vType;
            else
                CheckTypeCompatibility(valResultType, vType, valAst.Span, "Incompatible branch types in 'switch' expression.");

            valConds.Add(new CifBinaryExpression(CifBinaryOperator.Equal, ctrlExpr, kExpr));
            valResults.Add(vExpr);
        }

        CifExpression valElseExpr;
        if (swAst.ElseValue != null)
        {
            var (eExpr, eType) = ElaborateExpression(swAst.ElseValue, scope, activeAlgs);
            if (valResultType == null)
                valResultType = eType;
            else
                CheckTypeCompatibility(valResultType, eType, swAst.ElseValue.Span, "Incompatible 'else' branch type in 'switch' expression.");
            valElseExpr = eExpr;
        }
        else
        {
            bool exhaustive = (ctrlType.Kind == ResolvedTypeKind.Bool && coveredValues.Count == 2) ||
                              (ctrlType.Kind == ResolvedTypeKind.Enum && coveredValues.Count == ctrlType.EnumType.Literals.Count);
            if (!exhaustive)
                throw ParseError("'switch' expression is missing an 'else' branch.", swAst.Span);
            if (valResults.Count == 1)
                return (valResults[0], WidenType(valResultType));
            valElseExpr = valResults[valResults.Count - 1];
            valConds.RemoveAt(valConds.Count - 1);
            valResults.RemoveAt(valResults.Count - 1);
        }

        if (valConds.Count == 0)
            return (valElseExpr, WidenType(valResultType));
        return (new CifIfExpression(valConds, valResults, valElseExpr), WidenType(valResultType));
    }

    // ==================== Symbol Lookup & Type Checking Helpers ====================

    private static void AddMember(CifScope scope, string name, CifSymbol symbol, CifSourceSpan span)
    {
        if (scope.Members.ContainsKey(name))
        {
            string scopeDesc = string.IsNullOrEmpty(scope.Prefix) ? "global scope" : $"scope '{scope.Prefix}'";
            throw ParseError($"Duplicate declaration of '{name}' in {scopeDesc}.", span);
        }
        scope.Members[name] = symbol;
    }

    private static CifSymbol TryLookupSimple(string name, CifScope startScope)
    {
        for (var s = startScope; s != null; s = s.LexicalParent)
        {
            if (s.Members.TryGetValue(name, out var sym))
                return sym;
        }
        return null;
    }

    private static CifSymbol TryResolveSymbol(CifNameRefAst nr, CifScope scope)
    {
        CifSymbol current;
        if (nr.IsAbsolute)
        {
            if (!scope.Root.Members.TryGetValue(nr.Parts[0], out current))
                return null;
        }
        else
        {
            current = TryLookupSimple(nr.Parts[0], scope);
            if (current == null)
                return null;
        }

        for (int i = 1; i < nr.Parts.Count; i++)
        {
            CifScope nextScope;
            if (current is GroupScopeSymbol gs)
                nextScope = gs.Scope;
            else if (current is AutomatonSymbol aut)
                nextScope = aut.Scope;
            else
                return null;

            if (!nextScope.Members.TryGetValue(nr.Parts[i], out current))
                return null;
        }

        return current;
    }

    private static CifSymbol ResolveSymbol(CifNameRefAst nr, CifScope scope)
    {
        var sym = TryResolveSymbol(nr, scope);
        if (sym == null)
            throw ParseError($"Unresolved name '{nr}'.", nr.Span);
        return sym;
    }

    private static ResolvedType ValidateBinaryTypes(CifBinaryOperator op, ResolvedType left, ResolvedType right, CifSourceSpan span)
    {
        switch (op)
        {
            case CifBinaryOperator.And:
            case CifBinaryOperator.Or:
            case CifBinaryOperator.Implies:
            case CifBinaryOperator.Equivalent:
                RequireBool(left, span, $"Operator '{op}' requires boolean operands.");
                RequireBool(right, span, $"Operator '{op}' requires boolean operands.");
                return ResolvedType.Bool;

            case CifBinaryOperator.Equal:
            case CifBinaryOperator.NotEqual:
                CheckTypeCompatibility(left, right, span, $"Incompatible operand types for '{op}'.");
                return ResolvedType.Bool;

            case CifBinaryOperator.Less:
            case CifBinaryOperator.LessEqual:
            case CifBinaryOperator.Greater:
            case CifBinaryOperator.GreaterEqual:
                RequireInt(left, span, $"Operator '{op}' requires integer operands.");
                RequireInt(right, span, $"Operator '{op}' requires integer operands.");
                return ResolvedType.Bool;

            case CifBinaryOperator.Add:
            case CifBinaryOperator.Subtract:
            case CifBinaryOperator.Multiply:
            case CifBinaryOperator.Div:
            case CifBinaryOperator.Mod:
            case CifBinaryOperator.Min:
            case CifBinaryOperator.Max:
                RequireInt(left, span, $"Operator '{op}' requires integer operands.");
                RequireInt(right, span, $"Operator '{op}' requires integer operands.");
                return ResolvedType.UnboundedInt;

            default:
                throw ParseError($"Unknown binary operator '{op}'.", span);
        }
    }

    private static void RequireBool(ResolvedType type, CifSourceSpan span, string msg)
    {
        if (type.Kind != ResolvedTypeKind.Bool)
            throw ParseError(msg, span);
    }

    private static void RequireInt(ResolvedType type, CifSourceSpan span, string msg)
    {
        if (type.Kind != ResolvedTypeKind.Int)
            throw ParseError(msg, span);
    }

    private static void CheckTypeCompatibility(ResolvedType expected, ResolvedType actual, CifSourceSpan span, string msg)
    {
        if (expected.Kind != actual.Kind)
            throw ParseError(msg, span);
        if (expected.Kind == ResolvedTypeKind.Enum && !expected.EnumType.IsCompatibleWith(actual.EnumType))
            throw ParseError(msg, span);
    }

    private static void CheckIntRangeIfConstant(ResolvedType expected, CifExpression expr, CifSourceSpan span, string context)
    {
        if (expected.Kind == ResolvedTypeKind.Int && expected.IsBounded && TryEvaluateConstant(expr, span, out int val))
        {
            if (val < expected.Lower || val > expected.Upper)
                throw ParseError($"{context} has value {val}, which is out of range [{expected.Lower}..{expected.Upper}].", span);
        }
    }

    private static ResolvedType WidenType(ResolvedType t) =>
        t.Kind == ResolvedTypeKind.Int ? ResolvedType.UnboundedInt : t;

    private static bool TryEvaluateConstant(CifExpression expr, CifSourceSpan span, out int value)
    {
        if (ContainsVariable(expr))
        {
            value = 0;
            return false;
        }
        try
        {
            value = expr.Evaluate(Array.Empty<int>());
            return true;
        }
        catch (CifEvaluationException ex)
        {
            throw ParseError(ex.Message, span);
        }
    }

    private static bool ContainsVariable(CifExpression expr)
    {
        switch (expr)
        {
            case CifBoolConstant:
            case CifIntConstant:
                return false;
            case CifVariableReference:
                return true;
            case CifUnaryExpression u:
                return ContainsVariable(u.Operand);
            case CifBinaryExpression b:
                return ContainsVariable(b.Left) || ContainsVariable(b.Right);
            case CifIfExpression i:
                for (int k = 0; k < i.Conditions.Count; k++)
                {
                    if (ContainsVariable(i.Conditions[k]) || ContainsVariable(i.Values[k]))
                        return true;
                }
                return ContainsVariable(i.ElseValue);
            default:
                return true;
        }
    }

    private static CifExpression Conjoin(CifExpression a, CifExpression b)
    {
        if (a is CifBoolConstant ba)
            return ba.Value ? b : CifBoolConstant.False;
        if (b is CifBoolConstant bb)
            return bb.Value ? a : CifBoolConstant.False;
        return new CifBinaryExpression(CifBinaryOperator.And, a, b);
    }

    private static string CombineName(string prefix, string name) =>
        string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;

    private static CifParseException ParseError(string message, CifSourceSpan span) =>
        new CifParseException(message, span.FileName, span.Line, span.Column);

    private static CifUnsupportedException Unsupported(string construct, CifSourceSpan span) =>
        new CifUnsupportedException(construct, span.FileName, span.Line, span.Column);

    // ==================== Internal Data Structures ====================

    private sealed class CifScope
    {
        public string Prefix { get; }
        public CifScope LexicalParent { get; }
        public CifScope Root { get; }
        public bool IsAutomaton { get; }
        public CifComponentKind? AutomatonKind { get; }
        public Dictionary<string, CifSymbol> Members { get; } = new Dictionary<string, CifSymbol>(StringComparer.Ordinal);

        public CifScope(string prefix, CifScope lexicalParent, CifScope root, bool isAutomaton, CifComponentKind? automatonKind)
        {
            Prefix = prefix;
            LexicalParent = lexicalParent;
            Root = root ?? this;
            IsAutomaton = isAutomaton;
            AutomatonKind = automatonKind;
        }
    }

    private sealed class AutomatonBuilder
    {
        public string Name { get; }
        public CifComponentKind Kind { get; }
        public CifScope Scope { get; }
        public List<CifDeclAst> Body { get; }
        public CifSourceSpan Span { get; }
        public List<CifLocationDeclAst> Locations { get; } = new List<CifLocationDeclAst>();
        public List<DiscVarSymbol> DiscSymbols { get; } = new List<DiscVarSymbol>();
        public CifAlphabetDeclAst AlphabetDecl { get; set; }
        public List<CifMonitorDeclAst> MonitorDecls { get; } = new List<CifMonitorDeclAst>();

        public IReadOnlyList<string> LocationNames { get; set; }
        public CifVariable LocationVariable { get; set; }
        public List<CifVariable> DiscreteVariables { get; } = new List<CifVariable>();

        public AutomatonBuilder(string name, CifComponentKind kind, CifScope scope, List<CifDeclAst> body, CifSourceSpan span)
        {
            Name = name;
            Kind = kind;
            Scope = scope;
            Body = body;
            Span = span;
        }
    }

    private readonly struct VariableSlot
    {
        public AutomatonBuilder Owner { get; }
        public DiscVarSymbol DiscVar { get; } // null means location variable

        public VariableSlot(AutomatonBuilder owner, DiscVarSymbol discVar)
        {
            Owner = owner;
            DiscVar = discVar;
        }
    }

    private readonly struct PendingInvariant
    {
        public CifInvariantDeclAst Ast { get; }
        public CifScope Scope { get; }
        public AutomatonBuilder EnclosingAutomaton { get; }
        public int LocationIndex { get; }

        public PendingInvariant(CifInvariantDeclAst ast, CifScope scope, AutomatonBuilder enclosingAutomaton, int locationIndex)
        {
            Ast = ast;
            Scope = scope;
            EnclosingAutomaton = enclosingAutomaton;
            LocationIndex = locationIndex;
        }
    }

    private enum ResolvedTypeKind
    {
        Bool,
        Int,
        Enum
    }

    private sealed class ResolvedEnumType
    {
        public string Name { get; }
        public IReadOnlyList<string> Literals { get; }

        public ResolvedEnumType(string name, IReadOnlyList<string> literals)
        {
            Name = name;
            Literals = literals;
        }

        public bool IsCompatibleWith(ResolvedEnumType other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (Literals.Count != other.Literals.Count)
                return false;
            for (int i = 0; i < Literals.Count; i++)
            {
                if (!string.Equals(Literals[i], other.Literals[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
    }

    private sealed class ResolvedType
    {
        public static readonly ResolvedType Bool = new ResolvedType(ResolvedTypeKind.Bool, false, 0, 1, null);
        public static readonly ResolvedType UnboundedInt = new ResolvedType(ResolvedTypeKind.Int, false, 0, 0, null);

        public ResolvedTypeKind Kind { get; }
        public bool IsBounded { get; }
        public int Lower { get; }
        public int Upper { get; }
        public ResolvedEnumType EnumType { get; }

        private ResolvedType(ResolvedTypeKind kind, bool isBounded, int lower, int upper, ResolvedEnumType enumType)
        {
            Kind = kind;
            IsBounded = isBounded;
            Lower = lower;
            Upper = upper;
            EnumType = enumType;
        }

        public static ResolvedType BoundedInt(int lower, int upper) =>
            new ResolvedType(ResolvedTypeKind.Int, true, lower, upper, null);

        public static ResolvedType Enum(ResolvedEnumType enumType) =>
            new ResolvedType(ResolvedTypeKind.Enum, true, 0, enumType.Literals.Count - 1, enumType);
    }

    private abstract class CifSymbol { }

    private sealed class GroupScopeSymbol : CifSymbol
    {
        public CifScope Scope { get; }
        public CifSourceSpan Span { get; }
        public GroupScopeSymbol(CifScope scope, CifSourceSpan span) { Scope = scope; Span = span; }
    }

    private sealed class AutomatonSymbol : CifSymbol
    {
        public AutomatonBuilder Builder { get; }
        public CifScope Scope { get; }
        public CifSourceSpan Span { get; }
        public AutomatonSymbol(AutomatonBuilder builder, CifScope scope, CifSourceSpan span)
        {
            Builder = builder;
            Scope = scope;
            Span = span;
        }
    }

    private sealed class GroupDefSymbol : CifSymbol
    {
        public CifGroupDefAst Ast { get; }
        public CifScope DefiningScope { get; }
        public GroupDefSymbol(CifGroupDefAst ast, CifScope definingScope) { Ast = ast; DefiningScope = definingScope; }
    }

    private sealed class AutomatonDefSymbol : CifSymbol
    {
        public CifAutomatonDefAst Ast { get; }
        public CifScope DefiningScope { get; }
        public AutomatonDefSymbol(CifAutomatonDefAst ast, CifScope definingScope) { Ast = ast; DefiningScope = definingScope; }
    }

    private sealed class EventSymbol : CifSymbol
    {
        public string AbsoluteName { get; }
        public CifEventControllability EffectiveCtrl { get; }
        public CifSourceSpan Span { get; }
        public CifEvent Event { get; set; }

        public EventSymbol(string absoluteName, CifEventControllability effectiveCtrl, CifSourceSpan span)
        {
            AbsoluteName = absoluteName;
            EffectiveCtrl = effectiveCtrl;
            Span = span;
        }
    }

    private sealed class EventParamSymbol : CifSymbol
    {
        public CifEventControllability RequiredCtrl { get; }
        public CifExprAst ArgAst { get; }
        public CifScope CallSiteScope { get; }
        public CifSourceSpan ParamSpan { get; }

        public EventParamSymbol(CifEventControllability requiredCtrl, CifExprAst argAst, CifScope callSiteScope, CifSourceSpan paramSpan)
        {
            RequiredCtrl = requiredCtrl;
            ArgAst = argAst;
            CallSiteScope = callSiteScope;
            ParamSpan = paramSpan;
        }
    }

    private sealed class AlgParamSymbol : CifSymbol
    {
        public CifTypeAst TypeAst { get; }
        public CifScope ParamTypeScope { get; }
        public CifExprAst ArgAst { get; }
        public CifScope CallSiteScope { get; }
        public CifSourceSpan ParamSpan { get; }
        public ResolvedType DeclaredType { get; set; }
        public CifExpression ElaboratedExpr { get; set; }

        public AlgParamSymbol(CifTypeAst typeAst, CifScope paramTypeScope, CifExprAst argAst, CifScope callSiteScope, CifSourceSpan paramSpan)
        {
            TypeAst = typeAst;
            ParamTypeScope = paramTypeScope;
            ArgAst = argAst;
            CallSiteScope = callSiteScope;
            ParamSpan = paramSpan;
        }
    }

    private sealed class ConstSymbol : CifSymbol
    {
        public CifConstDeclAst Ast { get; }
        public CifScope DeclScope { get; }
        public ResolvedType DeclaredType { get; set; }
        public CifExpression EvaluatedExpr { get; set; }

        public ConstSymbol(CifConstDeclAst ast, CifScope declScope) { Ast = ast; DeclScope = declScope; }
    }

    private sealed class AlgSymbol : CifSymbol
    {
        public CifAlgDeclAst Ast { get; }
        public CifScope DeclScope { get; }
        public ResolvedType DeclaredType { get; set; }
        public CifExpression ElaboratedExpr { get; set; }

        public AlgSymbol(CifAlgDeclAst ast, CifScope declScope) { Ast = ast; DeclScope = declScope; }
    }

    private sealed class TypeSymbol : CifSymbol
    {
        public CifTypeDeclAst Ast { get; }
        public CifScope DeclScope { get; }
        public ResolvedType Resolved { get; set; }

        public TypeSymbol(CifTypeDeclAst ast, CifScope declScope) { Ast = ast; DeclScope = declScope; }
    }

    private sealed class EnumTypeSymbol : CifSymbol
    {
        public CifEnumDeclAst Ast { get; }
        public CifScope DeclScope { get; }
        public ResolvedEnumType ResolvedEnum { get; }

        public EnumTypeSymbol(CifEnumDeclAst ast, CifScope declScope, ResolvedEnumType resolvedEnum)
        {
            Ast = ast;
            DeclScope = declScope;
            ResolvedEnum = resolvedEnum;
        }
    }

    private sealed class EnumLiteralSymbol : CifSymbol
    {
        public ResolvedEnumType EnumType { get; }
        public int ValueIndex { get; }
        public CifSourceSpan Span { get; }

        public EnumLiteralSymbol(ResolvedEnumType enumType, int valueIndex, CifSourceSpan span)
        {
            EnumType = enumType;
            ValueIndex = valueIndex;
            Span = span;
        }
    }

    private sealed class DiscVarSymbol : CifSymbol
    {
        public CifDiscDeclAst Ast { get; }
        public AutomatonBuilder Owner { get; }
        public int LocalOrderIndex { get; }
        public ResolvedType ResolvedType { get; set; }
        public CifVariable Variable { get; set; }

        public DiscVarSymbol(CifDiscDeclAst ast, AutomatonBuilder owner, int localOrderIndex)
        {
            Ast = ast;
            Owner = owner;
            LocalOrderIndex = localOrderIndex;
        }
    }

    private sealed class LocationSymbol : CifSymbol
    {
        public AutomatonBuilder Owner { get; }
        public int LocationIndex { get; }
        public CifSourceSpan Span { get; }

        public LocationSymbol(AutomatonBuilder owner, int locationIndex, CifSourceSpan span)
        {
            Owner = owner;
            LocationIndex = locationIndex;
            Span = span;
        }
    }
}
