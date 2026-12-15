# UltraDES

UltraDES is a .NET library for **modeling, analysis and control of discrete-event systems**. It is developed at [LACSED](http://www.lacsed.eng.ufmg.br) | UFMG.

The package targets `netstandard2.1` and `net8.0`:

- **.NET Core 3.0 and later, .NET 5 and later, Mono 6.4 and later, and Unity 2021.2 and later** use the `netstandard2.1` build.
- **.NET 8 and later** use the optimized `net8.0` build, which adds the .NET 8-only conveniences.
- **.NET Framework is not supported.** .NET Framework does not implement `netstandard2.1`.
- Building from source requires the .NET 9 SDK.

```bash
dotnet add package UltraDES
```

```csharp
using UltraDES;

var idle = new State("Idle", Marking.Marked);
var busy = new State("Busy");
var start = new Event("start", Controllability.Controllable);
var finish = new Event("finish", Controllability.Uncontrollable);

var machine = new DeterministicFiniteAutomaton(
    new[] { new Transition(idle, start, busy), new Transition(busy, finish, idle) },
    idle, "Machine");

var supervisor = DeterministicFiniteAutomaton.MonolithicSupervisor(
    new[] { machine },
    new[] { /* specifications */ });
```

## Features

- Deterministic and nondeterministic automata, regular expressions, and Petri nets
- Supervisory control (Ramadge–Wonham): monolithic, local modular, reduced and localized supervisors
- Compositional nonblocking verification and modular synthesis
- Symbolic (BDD) and CIF data-based supervisor synthesis
- Opacity, diagnosability, detectability, observers, and bisimulation
- Import and export: ADS, FSM, WMod, XML, JSON, and the UltraDES binary format (ULDS)

## Documentation

- [Wiki](https://github.com/lacsed/UltraDES/tree/master/wiki) (modeling, operations, supervisory control, symbolic synthesis, CIF, I/O)
- [Changelog](https://github.com/lacsed/UltraDES/blob/master/CHANGELOG.md) (behaviour changes and migration notes for 3.0.0)
- [References](https://github.com/lacsed/UltraDES/blob/master/wiki/References.md) cited by the XML documentation
- XML IntelliSense documentation is included in this package (`lib/netstandard2.1/UltraDES.xml` and `lib/net8.0/UltraDES.xml`)

## Licence

GNU General Public License v3.0. See [LICENSE](https://github.com/lacsed/UltraDES/blob/master/LICENSE).
