<picture>
  <source media="(prefers-color-scheme: dark)" srcset="imgs/ultrades_dark.png">
  <source media="(prefers-color-scheme: light)" srcset="imgs/ultrades_white.png">
  <img alt="UltraDES" src="img/ultrades_white.png">
</picture>

<h2 align="center">UltraDES</h2>

<p align="center">
  <b>UltraDES is a library for modeling, analysis and control of Discrete Event Systems. It has been developed at LACSED | <a href="http://www.lacsed.eng.ufmg.br">UFMG</a>.</b>
  <br>
  <a href="https://www.nuget.org/packages/UltraDES"><img alt="Nuget (with prereleases)" src="https://img.shields.io/nuget/vpre/UltraDES?color=blue&label=NuGet&logo=nuget&style=flat-square"></a>
  <a href="https://www.nuget.org/packages/UltraDES"><img alt="Nuget" src="https://img.shields.io/nuget/dt/UltraDES?color=darkblue&label=Downloads&style=flat-square"></a>
  <img alt="Nuget" src="https://img.shields.io/github/license/lacsed/UltraDES?style=flat-square">
 
</p>

## Before using UltraDES

Requirements: 
- Supported OS: Windows, MAC OS or Linux (Mono or .Net Core).
- Your computer must have a C# capable IDE (Visual Studio, VSCode, LinqPad, etc.).
- Download the latest version of UltraDES (https://github.com/lacsed/UltraDES.git), by clicking on *Clone or Download* and then *Download Zip*, or install the [UltraDES NuGet package](https://www.nuget.org/packages/UltraDES).

## First steps

- Extract all the files of the zip or tar.gz file in your working directory. 
- Double click on the *UltraDES.sln* file.
- Congratulations, you are ready to use UltraDES!

## What's new in 3.1.0

Version 3.1.0 targets netstandard2.1 and net8.0 and extends Petri nets with structural and behavioural analysis, extended arcs, labelled nets, GMEC monitors and their admissible transformation, basis-marking diagnosis, S³PR deadlock prevention, GSPN steady-state solution and timed event graphs. Automata and Petri nets share new interfaces, generic algorithms and pipe-style runs (`dfa | e`, `net.Start(m0) | t`). The API is additive only. See [CHANGELOG.md](CHANGELOG.md).

## What's new in 3.0.0

Version 3.0.0 added compositional and symbolic (BDD) supervisor synthesis, a CIF importer, detectability, bisimulation, and complete XML documentation. Two existing methods change behaviour: `SerializeAutomaton` writes the ULDS v1 format (legacy `BinaryFormatter` files still load), and opacity defaults to `X0 = { InitialState }`. See [CHANGELOG.md](CHANGELOG.md) for the full list and migration notes.

Install or update the package with:

```bash
dotnet add package UltraDES
```

## What is inside

The solution `UltraDES.sln` contains:

- **UltraDES** — the library (not executable)
- **UltraDES.Tests** — the xUnit test suite
- **Examples** — `DFA Functions and Properties`, `Supervisor Synthesis`, `Reading Files`, `Algorithms`, `Opacity and Diagnosability`, `Petri Nets`
- **Benchmarks** — `UltraDES.Benchmarks`, `AdjacencyMatrix Benchmark`, `CifBenchmark`, `CompositionalBenchmark`, `SymbolicBenchmark`, `SynthesisBenchmark`
- **linqpad-samples** — interactive introductory and control examples

To read the examples, open the `.cs` file inside each project. The wiki (`wiki/`) documents the API by topic.


## How to run the projects

- Before running the code, you need to set the project as Startup Project. 
    - On Solution Explorer select the project you want to run.
    - On the menu Project, select Set as Startup Project - Project>Set as Startup Project.
- To run the code, click on Debug menu - Debug>Start Debugging.

## Creating a new project

The packages target `netstandard2.1` and `net8.0`, and **.NET Framework is not supported** (.NET Framework does not implement `netstandard2.1`). Create a **Console App** that targets **.NET 8 or later**; it is the recommended choice.

- In Visual Studio: on the menu File, select New > Project, choose **Console App** (C#, for .NET, not ".NET Framework"), give your project a name and click on Next. Then select **.NET 8.0** or a later target framework and click on Create.
- On the command line:

  ```bash
  dotnet new console -n MyUltraDESApp
  cd MyUltraDESApp
  ```

- Install UltraDES from NuGet:

  ```bash
  dotnet add package UltraDES
  ```

  If you use max-plus algebra, also install the companion package:

  ```bash
  dotnet add package UltraDES.MaxPlus
  ```

- Platform support:
  - **.NET 8 and later** use the optimized `net8.0` build.
  - **.NET Core 3.0 and later, .NET 5 and later, Mono 6.4 and later, and Unity 2021.2 and later** use the `netstandard2.1` build.
  - **.NET Framework is not supported.**
- Building UltraDES from source requires the .NET 9 SDK.

- Congratulations, you just created your project!

### Inside your project

- To write your code, open the `Program.cs` file of your project.
- Add the UltraDES library in the header (```using UltraDES;```).
- If you cloned this repository and added your project to `UltraDES.sln` instead of installing the NuGet package, add a project reference to UltraDES: right click on your project in the Solution Explorer, select Add > Project Reference..., select UltraDES and click on OK. Remember to set your project as Startup Project (see How to run the projects).

In your `Program.cs` file, add the code below to create and see your first Automaton.

### Creating States

```cs
State s1 = new State("s1", Marking.Marked);
State s2 = new State("s2", Marking.Unmarked);
```

### Creating Events

```cs
Event e1 = new Event("e1", Controllability.Controllable);
Event e2 = new Event("e2", Controllability.Uncontrollable);

Event e3 = new Event("e3", Controllability.Controllable);
Event e4 = new Event("e4", Controllability.Uncontrollable);
```

### Creating Transitions

```cs
var t = new Transition(s1, e1, s2);
```

### Creating an Automaton

```cs
var G1 = new DeterministicFiniteAutomaton(new[]
  {
    new Transition(s1, e1, s2), 
    new Transition(s2, e2, s1)
  }, s1, "G1");
  
  var G2 = new DeterministicFiniteAutomaton(new[]
  {
    new Transition(s1, e3, s2), 
    new Transition(s2, e4, s1)
  }, s1, "G2");
```

## Operations with Automata

### Making a Parallel composition

```cs

var Gp = G1.ParallelCompositionWith(G2); 

```
### Showing the Automaton

```cs
 G.ShowAutomaton("G");
 ```

## Extended finite automata and timed DES

`UltraDES.Efa` models extended finite automata (EFAs) with bounded integer/Boolean variables, guards, updates, invariants, explicit flattening, and symbolic (BDD) supervisor synthesis with readable guards. `UltraDES.Timed` implements discrete-time timed DES (Brandin and Wonham) with time-bounded activity transition graphs, forcible events, and tick preemption. See [wiki/EFA-and-timed-DES.md](wiki/EFA-and-timed-DES.md) for full details and conventions.

### Extended finite automata (`UltraDES.Efa`)

```cs
using UltraDES;
using UltraDES.Efa;

var s1 = new Event("s1", Controllability.Controllable);
var f1 = new Event("f1", Controllability.Uncontrollable);
var s2 = new Event("s2", Controllability.Controllable);
var f2 = new Event("f2", Controllability.Uncontrollable);

var m1 = new ExtendedFiniteAutomaton("M1", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", s1, "busy").AddTransition("busy", f1, "idle");
var m2 = new ExtendedFiniteAutomaton("M2", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", s2, "busy").AddTransition("busy", f2, "idle");

var count = new EfaVariable("count", 0, 2, initialValue: 0, markedValues: new[] { 0 });
var buffer = new ExtendedFiniteAutomaton("Buffer", new[] { "b" }, "b", new[] { "b" })
    .AddTransition("b", f1, "b", count < 2, count.Increment())
    .AddTransition("b", s2, "b", count > 0, count.Decrement());

var system = new EfaSystem().AddPlant(m1).AddPlant(m2).AddSpecification(buffer);
EfaSymbolicSupervisor sup = system.SymbolicSupervisor();
Console.WriteLine(sup.GetGuard(s1)); // s1: [count <= 1]
```

### Timed discrete-event systems (`UltraDES.Timed`)

```cs
using UltraDES;
using UltraDES.Timed;

var tick = TdesSupervisoryControl.DefaultTick;
var j = new Event("j", Controllability.Controllable);
var p = new Event("p", Controllability.Uncontrollable);

var car = new ActivityTransitionGraph("CAR", new[] { "a", "g" }, "a", new[] { "g" })
    .AddTransition("a", p, "g", lower: 2, upper: 2).ToTimedTransitionGraph();
var ped = new ActivityTransitionGraph("PED", new[] { "r", "c" }, "r", new[] { "c" })
    .AddTransition("r", j, "c", lower: 1, upper: null).ToTimedTransitionGraph();

var s0 = new State("s0", Marking.Marked);
var s1 = new State("s1", Marking.Marked);
var spec = new DeterministicFiniteAutomaton(new[]
{
    new Transition(s0, tick, s0), new Transition(s0, j, s1),
    new Transition(s1, tick, s1), new Transition(s1, p, s1)
}, s0, "JumpFirst");

var sup = TdesSupervisoryControl.MonolithicSupervisor(new[] { car, ped }, new[] { spec }, new[] { j });
var preemptions = TdesSupervisoryControl.TickPreemptions(car.ParallelCompositionWith(ped), sup, new[] { j });
```

## Other examples

For more examples on how to create more complex automata or how to use the methods, read the other projects. 

## Try UltraDES

<a href="https://github.com/lacsed/UltraDES-Python"><img src="https://img.shields.io/static/v1?label=Go%20to&message=UltraDES%20Python&color=orange&style=for-the-badge"></a>
</br>
<a href="https://lacsed.github.io/UltraDES/"><img src="https://img.shields.io/static/v1?label=Go%20to&message=UltraDES%20Online&color=purple&style=for-the-badge"></a>

## Releasing

UltraDES and UltraDES.MaxPlus are published to nuget.org automatically by the [`Publish NuGet packages`](.github/workflows/publish-nuget.yml) workflow when a GitHub release is published. The workflow authenticates with [NuGet Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) (OIDC), so no API key is stored in the repository.

1. Bump the version in `UltraDES/UltraDES.csproj` and `UltraDES.MaxPlus/UltraDES.MaxPlus.csproj` (`<Version>`, `<PackageVersion>`, `<AssemblyVersion>`, `<FileVersion>` and `<InformationalVersion>`; the MaxPlus version follows the core package), update the package release notes, and add the release entry to `CHANGELOG.md`. Merge these changes into `master`.
2. Create a GitHub release whose tag is `vX.Y.Z`, where `X.Y.Z` is the `<Version>` in both projects (for example tag `v3.1.2` for version 3.1.2).
3. Publishing the release starts the workflow. It checks out the tag, fails if the tag (without the leading `v`) differs from the `<Version>` of either project, builds in Release, runs the test suites, packs both projects, and pushes the `.nupkg` and `.snupkg` files of UltraDES and UltraDES.MaxPlus to nuget.org. It then attaches the packages and `SHA256SUMS.txt` to the GitHub release. Packages that are already on nuget.org are skipped.
4. To re-run a publication, for example after fixing the Trusted Publishing policy, start the workflow manually from the Actions tab (**Publish NuGet packages**, **Run workflow**) and enter the release tag.

## Research

If you use UltraDES in your paper, please cite using:

```
@article{UltraDES2017,
  title={UltraDES-A Library for Modeling, Analysis and Control of Discrete Event Systems},
  author={Alves, Lucas V. R. and Martins, Lucas R. R. and Pena, Patrícia N.},
  journal = {Proceedings of the 20th World Congress of the International Federation of Automatic Control},
  pages={5831--5836},
  year={2017},
}
 ```
