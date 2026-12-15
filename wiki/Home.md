# UltraDES Wiki

**UltraDES** is a .NET library for modeling, analysis, and supervisory control of Discrete Event Systems (DES). This wiki groups the public features by task and illustrates them with small C# examples. The current library version is 3.1.0; behaviour changes and migration notes are in [CHANGELOG.md](../CHANGELOG.md).

## Suggested reading order

1. [Installation and first steps](Installation-and-first-steps.md)
2. [Automata modeling](Automata-modeling.md)
3. [Automata operations](Automata-operations.md)
4. [Supervisory control](Supervisory-control.md)
5. [Extended finite automata and timed DES](EFA-and-timed-DES.md)
6. [Input, output, and visualization](Input-output-and-visualization.md)
7. [Regular expressions](Regular-expressions.md)
8. [Observer, diagnosability, and opacity](Observer-diagnosability-and-opacity.md)
9. [Petri nets](Petri-nets.md) and [pipe operators and common interfaces](Pipe-operators-and-common-interfaces.md); see also [model conversions](Model-conversions.md)
10. [Max-plus algebra (UltraDES.MaxPlus package)](Max-Plus-algebra.md)
11. [Graph algorithms](Graph-algorithms.md)
12. [References](References.md)

## Conventions used in this wiki

- `DFA` is an alias for `DeterministicFiniteAutomaton`.
- Operations normally return a new automaton. Keep the original reference if the unmodified model is still needed.

> `KleeneClosure` is present in the DFA but currently throws `NotImplementedException`. To express closure at the language level, use `ToRegularExpression` followed by `RegularExpression.Kleene`.
