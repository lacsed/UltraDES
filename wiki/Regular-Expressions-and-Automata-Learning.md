# Regular Expressions and Automata Learning

## Overview

Use a regular expression when you can describe the event sequences that count as completed tasks. Use active learning when you can test sequences but do not know the machine that accepts them. Both routes produce automata whose **marked language** you can compare.

UltraDES expressions operate on events, not text patterns.

Each example is a separate .NET 8 console program. Sections labeled **source build** use APIs present in this checkout but absent from the 3.1.2 NuGet package. Both report the same version. Follow the project-reference instructions in [Getting Started](Getting-Started.md) for those examples.

## Quick Example

A request can be retried any number of times before acknowledgment. Follow one exchange and check when it becomes complete.

```csharp
using System;
using UltraDES;

var send = new Event("send", Controllability.Controllable);
var retry = new Event("retry", Controllability.Controllable);
var ack = new Event("ack", Controllability.Uncontrollable);
RegularExpression exchange = send * retry.Kleene * ack;
var machine = exchange.ToDFA;
var state = machine.InitialState;
foreach (var e in new[] { send, retry, ack })
{
    if (!machine.TryStep(state, e, out var next))
        throw new InvalidOperationException($"Unexpected event: {e}");
    state = next;
    Console.WriteLine($"{e}: complete = {state.IsMarked}");
}
```

## Core Concepts & Usage Guide

### Build and simplify a language

| Expression | Meaning |
| --- | --- |
| `Symbol s = 'a';` | A single controllable event. Use `Event` for explicit control status or longer names. |
| `a + b` or `new Union(a, b)` | Either language |
| `a * b` or `new Concatenation(a, b)` | A word from the first followed by one from the second |
| `a.Kleene` or `new KleeneStar(a)` | Zero or more repetitions |
| `Symbol.Empty` (`Empty.EmptyEvent`) | ∅: no words |
| `Symbol.Epsilon` (`Epsilon.EpsilonEvent`) | {ε}: one word of length zero |

`StepSimplify` makes one simplification pass. `Simplify` repeats until stable. `Projection` replaces hidden symbols with ε, so it can make a nonempty sequence disappear from view.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;

Symbol scan = 's';
var log = new Event("log", Controllability.Uncontrollable);
RegularExpression record = (Symbol.Empty + scan) * (log + Symbol.Epsilon);
var visible = record.Projection(new HashSet<AbstractEvent> { log }).Simplify;
Console.WriteLine(visible); // s
Console.WriteLine(Symbol.Empty.ToDFA.InitialState.IsMarked);        // False
Console.WriteLine(Symbol.Empty.Kleene.ToDFA.InitialState.IsMarked); // True
```

### Choose a conversion (source build)

`ToDFA` builds an intermediate ε-NFA and determinizes it. `ToDeterministicFiniteAutomaton()` is the method form. For an explicit ε-free NFA, use partial derivatives or the Glushkov position construction. The examples from here on use the repository build.

```csharp
using System;
using UltraDES;
using static UltraDES.RegexDerivativeAlgorithms;

Symbol a = 'a';
Symbol b = 'b';
RegularExpression cycle = (a * b).Kleene;
var dfa = cycle.ToDFA;
var partial = ToAntimirovNfa(cycle);
var positions = ToGlushkovNfa(cycle);
Console.WriteLine(positions.States.Count); // Initial state plus two positions
Console.WriteLine(dfa.IsMarkedLanguageEquivalent(partial.Determinize));
Console.WriteLine(dfa.IsMarkedLanguageEquivalent(positions.Determinize));

RegularExpression fromDfa = dfa.ToRegularExpression;
RegularExpression fromNfa = partial.ToRegularExpression();
Console.WriteLine(AreEquivalent(fromDfa, fromNfa, out _));
```

Notice the parentheses: `ToRegularExpression` is a DFA property but an NFA method that determinizes first. `RegularExpression.FromAutomaton(dfa)` also accepts a DFA. State elimination can produce a much larger expression than the original, even for an equivalent machine.

### Inspect derivatives and find a distinguishing word (source build)

After `open`, either `save` or `cancel` can finish this protocol. A Brzozowski derivative combines the alternatives; Antimirov keeps them separate.

```csharp
using System;
using UltraDES;
using static UltraDES.RegexDerivativeAlgorithms;

var open = new Event("open", Controllability.Controllable);
var save = new Event("save", Controllability.Controllable);
var cancel = new Event("cancel", Controllability.Controllable);
RegularExpression protocol = open * save + open * cancel;
Console.WriteLine(BrzozowskiDerivative(protocol, open));
Console.WriteLine(AntimirovPartialDerivatives(protocol, open).Count); // 2
var dfa = ToBrzozowskiDfa(protocol);
Console.WriteLine(dfa.IsMarkedLanguageEquivalent(protocol.ToDFA));
if (!AreEquivalent(protocol, open * save, out var word))
    Console.WriteLine(string.Join(" ", word)); // open cancel
```

`ToBrzozowskiDfa` produces a complete DFA over its alphabet, including the rejecting residual if reachable. It and `AreEquivalent` infer the alphabet unless you supply one. The latter accepts an explicit alphabet **before** the `out` argument. A restricted alphabet can hide differences.

### Learn from a teacher (source build)

Here the target recognizes words ending in `abb`. Only the teacher has access to the target. Compare two learners using the same questions and inspect the cost of each session.

```csharp
using System;
using UltraDES;
using static UltraDES.ActiveAutomataLearning;

AbstractEvent a = new Event("a", Controllability.Controllable);
AbstractEvent b = new Event("b", Controllability.Uncontrollable);
var alphabet = new[] { a, b };
var target = ((a + b).Kleene * a * b * b).ToDFA;
var teacher = new DfaTeacher(target, alphabet);
IMembershipOracle membership = teacher;
IEquivalenceOracle equivalence = teacher;
var table = LearnDfaLStar(alphabet, membership, equivalence, "Suffix");
var tree = LearnDfaTtt(alphabet, membership, equivalence);
foreach (ActiveLearningResult run in new[] { table, tree })
{
    var model = run.LearnedAutomaton;
    Console.WriteLine($"{model.Name}: {model.Size} states, {run.Rounds} rounds");
    Console.WriteLine($"Membership queries: {run.MembershipQueries}");
    Console.WriteLine(model.IsMarkedLanguageEquivalent(target)); // True
}
Console.WriteLine($"Total equivalence queries: {teacher.EquivalenceQueries}");
```

To replace `DfaTeacher` with a simulator or device, implement two contracts:

- `IMembershipOracle.IsMember(IReadOnlyList<AbstractEvent> word)` returns a Boolean. Reset to the same starting condition for every query and test acceptance **after the whole word**. The built-in teacher rejects undefined transitions and letters outside its alphabet.
- `IEquivalenceOracle.IsEquivalent(DeterministicFiniteAutomaton hypothesis, out IReadOnlyList<AbstractEvent> counterexample)` returns true on agreement. Otherwise supply a word accepted by exactly one side. The learners already query ε and require a nonempty, in-alphabet counterexample that actually distinguishes the hypothesis.

`ActiveLearningResult.MembershipQueries` counts distinct cached questions in that run. `Rounds` equals `EquivalenceQueries`, including the final successful check. The teacher's two counters accumulate across runs. Testing only a finite sample of device traces gives evidence, not an exact equivalence guarantee.

## How the Techniques Work

- **Derivatives.** The residual after event a contains exactly the suffixes w for which aw belongs to the original language. A residual is marked when `IsNullable` says it accepts ε. For a product RS, consume a in R and keep S; if R accepts ε, also try consuming a in S. Partial derivatives represent the union as multiple NFA destinations.
- **Construction and comparison.** Glushkov assigns a state to each symbol occurrence plus a start state. Repeated letters occupy distinct positions. Determinization can require exponentially many subsets. Equivalence instead explores reachable pairs of residuals breadth first, stopping at the first nullability mismatch. This gives a shortest separating word without constructing both full DFAs.
- **Angluin's L\*.** Rows represent prefixes; columns are suffix experiments. Each cell asks whether their concatenation is accepted. Closure gives every one-event extension a representative row. Consistency ensures equal rows stay equal under the same event. Distinct rows become states. A failed conjecture adds all counterexample prefixes. Table cost grows with both dimensions and the alphabet. TTT uses a discrimination tree of suffix tests instead.

## Practical Tips & Common Pitfalls

- `*` means concatenation, not repetition. Parenthesize unions before applying `.Kleene`.
- Use an empty event array for ε in a query. Neither ε nor ∅ is a consuming letter. The same event name with different controllability denotes different letters.
- Check the Boolean from `AreEquivalent` first: an empty output can mean success or a disagreement on ε.
- Compare marked languages, not expression text or state counts. Learners can omit a noninitial rejecting sink. A complete derivative DFA may generate traces the partial machine cannot execute.

## References

- J. A. Brzozowski (1964). “Derivatives of Regular Expressions.” *Journal of the ACM*.
- V. M. Antimirov (1996). “Partial Derivatives of Regular Expressions and Finite Automaton Constructions.” *Theoretical Computer Science*.
- D. Angluin (1987). “Learning Regular Sets from Queries and Counterexamples.” *Information and Computation*.
- M. Isberner, F. Howar and B. Steffen (2014). “The TTT Algorithm: A Redundancy-Free Approach to Active Automata Learning.” *Runtime Verification*.

See [References](References.md) for further reading.

## See Also

- [Automata Modeling](Automata-Modeling.md)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences.md)
- [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
- [Supervisory Control](Supervisory-Control.md)
