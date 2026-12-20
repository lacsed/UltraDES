# Getting Started

UltraDES models discrete-event systems: systems whose state changes when an event occurs. Use it to answer questions such as “Can the second machine start without a part?” and “Which starts must the controller prevent?” This tutorial builds a two-machine transfer line, synthesizes a controller and exports its graph.

## Quick Example

### Create a console app

With the .NET 8 SDK, run:

```bash
dotnet new console -n TransferLine -f net8.0
cd TransferLine
dotnet add package UltraDES --version 3.1.2
```

### Model the line and run the supervisor

Machine M1 puts a finished part in a one-slot buffer. M2 takes a part when it starts. We can withhold a start command, but once a machine is working, we cannot prevent it from finishing.

Replace `Program.cs` with this program:

```csharp
using System;
using System.IO;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var s1 = new Event("start1", Controllability.Controllable);
var f1 = new Event("finish1", Controllability.Uncontrollable);
var s2 = new Event("start2", Controllability.Controllable);
var f2 = new Event("finish2", Controllability.Uncontrollable);

static DFA Machine(string name, Event start, Event finish)
{
    var idle = new State(name + ".idle", Marking.Marked);
    var busy = new State(name + ".busy");
    return new DFA(new Transition[] {
        (idle, start, busy), (busy, finish, idle)
    }, idle, name);
}

var m1 = Machine("M1", s1, f1);
var m2 = Machine("M2", s2, f2);
var empty = new State("empty", Marking.Marked);
var full = new State("full");
var buffer = new DFA(new Transition[] {
    (empty, f1, full), (full, s2, empty)
}, empty, "E");

var plants = new[] { m1, m2 };
var sup = DFA.MonolithicSupervisor(plants, new[] { buffer }, nonBlocking: true);
Console.WriteLine($"States: {sup.Size}, events: {sup.Events.Count()}, edges: {sup.Transitions.Count()}");
Console.WriteLine($"Controllable: {sup.IsControllable(plants)}");
Console.WriteLine($"Events: {string.Join(", ", sup.Events)}");
foreach (var q in sup.States)
    Console.WriteLine($"{q} marked={q.IsMarked}");
foreach (var (from, label, to) in sup.Transitions)
    Console.WriteLine($"{from} --{label}--> {to}");

Console.WriteLine($"Restart while full: {sup.Start().Then(s1, f1, s1).IsDefined}");
Console.WriteLine($"Complete cycle: {sup.Start().Then(s1, f1, s2, f2).IsMarked}");
File.WriteAllText("supervisor.dot", sup.ToDotCode);
```

```bash
dotnet run
```

Look for **6 states, 4 events and 8 transitions**. The supervisor is controllable. Restarting M1 while the buffer is full returns `False`; completing a cycle returns `True`. Try swapping the last two events of the complete cycle. Why can't M2 finish before it starts?

The program writes Graphviz DOT text in the current directory. If you have Graphviz installed, render it with:

```bash
dot -Tsvg supervisor.dot -o supervisor.svg
```

## Core Concepts & Usage Guide

### Choose packages and a runtime

Both packages ship `net8.0` and `netstandard2.1` assemblies. .NET Standard is a library compatibility target, not a runtime. Use the core package for the tutorial. Add the companion package for timing calculations with max-plus or min-plus algebra; it references the core library.

```bash
dotnet add package UltraDES.MaxPlus --version 3.1.2
```

Alternatively, put these references inside the project’s `Project` element, omitting the second line of references if you only need the core:

```xml
<ItemGroup>
  <PackageReference Include="UltraDES" Version="3.1.2" />
  <PackageReference Include="UltraDES.MaxPlus" Version="3.1.2" />
</ItemGroup>
```

A .NET 10 app can consume the .NET 8 assemblies directly. For an already built, framework-dependent .NET 8 app on a machine with only the .NET 10 runtime, opt into major-version roll-forward for that launch:

```bash
dotnet --roll-forward Major bin/Debug/net8.0/TransferLine.dll
```

This changes runtime selection, not the build target. You still need an SDK and the appropriate targeting packs to compile.

### Run examples labeled “source build”

The examples on this page work with NuGet 3.1.2. The repository also contains changes after the 3.1.2 release tag, even though its project files still report that version. For examples labeled **source build**, use a fresh console project with project references instead of package references. From the root of this checkout, with the .NET 10 SDK and .NET 8 runtime installed:

```bash
dotnet new console -n SourceDemo -f net8.0 -o ../SourceDemo
dotnet add ../SourceDemo/SourceDemo.csproj reference UltraDES/UltraDES.csproj UltraDES.MaxPlus/UltraDES.MaxPlus.csproj
cd ../SourceDemo
```

Replace `Program.cs` with one example and run `dotnet run`. The newer SDK compiles the library's C# 13 source; the example still targets .NET 8.

### Read an UltraDES model

| In the program | Meaning |
| --- | --- |
| `DFA` | A local C# alias for `DeterministicFiniteAutomaton`. Include the alias in each file that uses it. |
| `State`, `Marking` | The constructor defaults to `Marking.Unmarked`. Mark a completed task, not necessarily a terminal state. |
| `Event`, `Controllability` | A supervisor can disable a controllable event. An enabled uncontrollable event must remain possible. |
| Observability | A separate modeling decision. Pass event sets to the analysis, for example `sup.Projection(f1)` to hide M1's finish. There is no observability flag on `Event`. |
| `Transition` | A directed edge in the order origin, trigger, destination. The DFA constructor takes edges, initial state and name. |

Keep the result of a transformation: `var reduced = sup.Minimal;` gives you another DFA. Operations such as minimization and trimming leave the original model available for comparison. This isn't a blanket immutability guarantee: avoid the obsolete mutating `simplifyName` method.

### Find the right namespace

Use `UltraDES` for automata and control, `UltraDES.Systems` for common transition-system interfaces, `UltraDES.Efa` for extended automata, and `UltraDES.Symbolic` for BDD-based analysis. The Petri net namespace `UltraDES.PetriNets` has its own `Marking` and `Transition` types. Qualify those names when mixing models.

Here is a separate program for `UltraDES.MaxPlus`. A job waits for both a part and a machine, then needs three time units to finish.

```csharp
using System;
using UltraDES.MaxPlus;

MaxPlus partReady = 4, machineReady = 7, duration = 3;
MaxPlus finish = (partReady + machineReady) * duration;
Console.WriteLine(finish.Value); // max(4, 7) + 3 = 10
```

## How the Techniques Work

The plants describe what the machines **can** do. Specification E describes what they **may** do together. Its two edges force `finish1` and `start2` to alternate, starting with a deposit. Events outside E's alphabet need no permission from E.

Composition alone still permits M1 to start while the buffer is full. At that point E would have to block an uncontrollable finish. Synthesis works backward from such violations and disables the earlier controllable start. Once M2 takes the part, M1 can start again immediately, even while M2 is busy.

With `nonBlocking: true`, synthesis also removes states that cannot reach a joint marker and repeats the checks until stable. Here the goal is both machines idle and the buffer empty. Nonblocking means a completion **exists** from each reachable state, not that every execution eventually completes.

## Practical Tips & Common Pitfalls

- Reuse shared events. A matching name with different controllability denotes a different event.
- Check `Size` before using `InitialState` on a synthesis result. A zero-state result has no initial state.
- The raw state space can grow as the product of component sizes. This line has at most 2 × 2 × 2 combinations. Inspect counts before exporting a large graph.
- Ordinary DFA constructors already index states and group edges by event. The internal `AdjacencyMatrix` selects storage by alphabet size; leave it on automatic selection until you have measurements.
- Save expensive results such as `sup.Trim` in a variable. Repeated property access can rerun the search, and enumerating all transitions can cost much more than reading `Size`.

## References

- P. J. Ramadge and W. M. Wonham (1987). “Supervisory Control of a Class of Discrete Event Processes.” *SIAM Journal on Control and Optimization*, 25(1), 206–230.
- C. G. Cassandras and S. Lafortune (2008). *Introduction to Discrete Event Systems*, 2nd ed. Springer.

See [References](References.md) for further reading.

## See Also

- [Automata Modeling](Automata-Modeling.md)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences.md)
- [Supervisory Control](Supervisory-Control.md)
- [Input, Output and Visualization](Input-Output-and-Visualization.md)
- [Max-Plus Algebra](Max-Plus-Algebra.md)
