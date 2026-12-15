# Model conversions

UltraDES models can be converted into one another. Conversions that explore a state space take a limit (`maxStates` or `maxMarkings`, default 1,000,000) and throw `StateSpaceLimitExceededException` (namespace `UltraDES.Systems`) when it is exceeded. Unbounded Petri nets and markings with `ω` are rejected with `ArgumentException`, and conversions that cannot be represented faithfully throw `InvalidOperationException` with a hint to the right alternative. Naming follows two rules: instance methods are called `ToX(...)`, and static factories are called `X.FromY(...)`. There are no implicit conversion operators.

| From | To | API | Notes |
|---|---|---|---|
| DFA | NFA | `dfa.ToNondeterministicFiniteAutomaton()` | Same transitions, initial state and name |
| NFA | DFA | `nfa.ToDeterministicFiniteAutomaton()` or `nfa.Determinize` | Subset construction with ε-closure |
| DFA | Labelled Petri net | `dfa.ToPetriNet()` | Safe state-machine net |
| NFA | Labelled Petri net | `nfa.ToLabeledPetriNet()` | One place per state; ε transitions are silent |
| Labelled Petri net | NFA / DFA | `lpn.ToNondeterministicFiniteAutomaton(maxMarkings)`, `lpn.ToDeterministicFiniteAutomaton(maxMarkings)` | Through the reachability graph |
| Petri net | DFA / NFA | `net.ToDeterministicFiniteAutomaton(m0, eventOf, finalMarkings, maxMarkings, name)`, `net.ToNondeterministicFiniteAutomaton(...)` | One state per reachable marking. By default each transition becomes a controllable event with its own name, and every state is marked unless `finalMarkings` is given. The DFA route rejects silent or shared labels. |
| Petri net | Labelled Petri net | `net.ToLabeledPetriNet(m0, eventOf, finalMarkings)` | No exploration; a null label means a silent transition |
| Extended Petri net | DFA / NFA | `ext.ToDeterministicFiniteAutomaton(m0, ...)`, `ext.ToNondeterministicFiniteAutomaton(m0, ...)` | Inhibitor and reset arcs and capacities are respected |
| DFA | EFA | `dfa.ToExtendedFiniteAutomaton(name)` | No variables; locations are the state names, made unique when needed |
| DFA | EFA system | `dfa.ToEfaSystem()`, `EfaSystem.FromAutomata(plants, specifications)` | DFA models can then use EFA synthesis |
| EFA / EFA system | DFA | `efa.Flatten(maxStates)`, `system.Flatten(maxStates)` | Explicit state space |
| EFA system | CIF | `system.ToCifModel()`, `EfaSystem.FromCifModel(model)` | Both directions |
| Symbolic supervisors | DFA | `supervisor.ToDeterministicFiniteAutomaton(maxStates)` | SymbolicSupervisor, EfaSymbolicSupervisor and CifSymbolicSupervisor |
| Regular expression | DFA | `regex.ToDeterministicFiniteAutomaton()` or `regex.ToDFA` | Marked language |
| DFA / NFA | Regular expression | `dfa.ToRegularExpression`, `RegularExpression.FromAutomaton(dfa)`, `nfa.ToRegularExpression()` | Marked language, by state elimination |
| Activity transition graph | Timed transition graph | `atg.ToTimedTransitionGraph(tick, maxStates)` | Brandin and Wonham TDES |
| Timed event graph | Petri net | `teg.ToPetriNet()` | Returns `(Net, InitialMarking)`; timing is dropped |
| Petri net | Timed event graph | `TimedEventGraph.FromPetriNet(net, m0, holdingTimes, firingTimes)`, `TryFromPetriNet(...)` | The net must be an ordinary marked graph |
| Timed arcs | Timed event graph | `TimedEventGraph.FromArcs(arcs, firingTimes, name)` | One place per arc |
| Any labelled transition system | DFA | `TransitionSystemAlgorithms.ToDeterministicFiniteAutomaton(...)` | Generic, through the common interfaces |

```csharp
// A bounded Petri net becomes an automaton and can be composed with other DFAs.
DeterministicFiniteAutomaton g = net.ToDeterministicFiniteAutomaton(m0, maxMarkings: 10_000);

// A DFA plant and specification enter EFA synthesis.
var system = EfaSystem.FromAutomata(new[] { plant }, new[] { spec });
DeterministicFiniteAutomaton supervisor = system.FlattenedMonolithicSupervisor();

// Timed event graphs and marked graphs.
var (markedGraph, m0) = teg.ToPetriNet();
var again = TimedEventGraph.FromPetriNet(markedGraph, m0, holdingTimes);
```

Every conversion keeps event controllability. Max-plus analysis of timed event graphs is in the separate `UltraDES.MaxPlus` package; the core library does not depend on it.
