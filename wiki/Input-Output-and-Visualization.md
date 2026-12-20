# Input, Output, and Visualization

## Overview

Use the **UltraDES** package to save a deterministic finite automaton (DFA), exchange models with other tools, or produce a diagram for review. Choose binary for an UltraDES snapshot, JSON for a collection you want to inspect, and a tool-specific format when collaborating. A drawing is a view of the model, not a reloadable model file.

## Quick Example

This .NET 8 console program saves a two-state machine, reloads it, and writes a Graphviz description. Run each example separately in a writable directory; the examples use UltraDES 3.1.2.

```csharp
using System;
using System.IO;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("Idle", Marking.Marked);
var busy = new State("Busy");
var start = new Event("start", Controllability.Controllable);
var done = new Event("done", Controllability.Uncontrollable);
var machine = new DFA(new[] {
    new Transition(idle, start, busy),
    new Transition(busy, done, idle)
}, idle, "Machine");

machine.SerializeAutomaton("machine.ulds");
var copy = DFA.DeserializeAutomaton("machine.ulds");
Console.WriteLine(copy.Execute(start, done).IsMarked); // True
File.WriteAllText("machine.dot", copy.ToDotCode);
```

If Graphviz is installed, run this in the output directory:

```bash
dot -Tsvg machine.dot -o machine-graphviz.svg
```

## Core Concepts & Usage Guide

### Choose an interchange format

Here and below, `DFA` is a C# alias for `DeterministicFiniteAutomaton`. Readers are static. The table distinguishes properties from method calls.

| Format | Write | Read | Use it for |
|---|---|---|---|
| ULDS v1 | `g.SerializeAutomaton(path)` | `DFA.DeserializeAutomaton(path)` | One DFA, including compound states |
| UltraDES XML | `g.ToXML`, `g.ToXMLFile(path)` | `FromXMLString`, `FromXMLFile` | One human-readable model |
| JSON | `DFA.ToJsonString`, `DFA.ToJsonFile` | `FromJsonString`, `FromJsonFile` | An array of DFAs, even for one model |
| ADS | `g.ToAdsFile`, `DFA.ToAdsFile` | `FromAdsString`, `FromAdsFile` | TCT numeric models |
| FSM | `g.ToFsm`, `g.ToFsmFile` | `FromFsmString`, `FromFsmFile` | State blocks with named events |
| WMOD | `DFA.ToWmodString`, `DFA.ToWmodFile` | `FromWmodString`, `FromWmodFile` | Waters/Supremica plants and specifications |
| FM | `g.ToFmFile(path)` | No matching FM reader | Text export; distinct from FSM |

### Inspect XML and exchange a JSON batch

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var ready = new State("Ready", Marking.Marked);
var tick = new Event("tick", Controllability.Uncontrollable);
var clock = new DFA(new[] { new Transition(ready, tick, ready) }, ready, "Clock");
clock.ToXMLFile("clock.xml");
var byName = DFA.FromXMLFile("clock.xml");
var byId = DFA.FromXMLString(clock.ToXML, stateName: false);
Console.WriteLine($"{byName.InitialState} vs {byId.InitialState}"); // Ready vs 0

string json = DFA.ToJsonString(clock, byId);
var batch = DFA.FromJsonString(json).ToArray();
DFA.ToJsonFile("clocks.json", batch);
Console.WriteLine(DFA.FromJsonFile("clocks.json").Count()); // 2
```

XML uses local integer IDs to connect `States`, `InitialState`, `Events` and `Transitions`. The default `stateName: true` reads display names; use IDs when the names are ambiguous. Prefer the file writer over re-encoding an XML string with a different encoding declaration.

JSON objects contain `name`, `states`, `events`, `initial_state` and `transitions`. Keep IDs unique within each table: later duplicates overwrite earlier records. The reader validates references before returning. Use the exact values `marked` and `controllable` for those flags. Unused events survive JSON import, but isolated non-initial states do not.

### Share event numbers across TCT files

If a plant and a specification share events, export them **in one call**. Separate calls can assign the same number to unrelated events.

```csharp
using System;
using System.IO;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q = new State("Ready", Marking.Marked);
var run = new Event("run", Controllability.Controllable);
var trip = new Event("trip", Controllability.Uncontrollable);
var plant = new DFA(new[] {
    new Transition(q, run, q), new Transition(q, trip, q)
}, q, "Drive");
var spec = new DFA(new[] { new Transition(q, run, q) }, q, "Permit");
DFA.ToAdsFile(new[] { plant, spec }, new[] { "drive.ads", "permit.ads" });
var drive = DFA.FromAdsFile("drive.ads");
var permit = DFA.FromAdsString(File.ReadAllText("permit.ads"));
Console.WriteLine(string.Join(", ", drive.Events));
Console.WriteLine(string.Join(", ", permit.Events)); // 1
```

ADS state 0 is initial. Odd event numbers are controllable, even numbers uncontrollable. The optional `odd` and `even` starting values default to 1 and 2 and advance by two. Keep a separate mapping if you need the original names. The reader strips `#` comments, ignores vocal states and recognizes `*` for all states marked.

### Exchange FSM blocks and WMOD modules

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

string blocks = "2\n\nIdle\t1\t1\nstart\tBusy\tc\to\n\nBusy\t0\t1\ndone\tIdle\tuc\to\n";
var plant = DFA.FromFsmString(blocks, "Machine");
plant.ToFsmFile("machine.fsm");
var copy = DFA.FromFsmFile("machine.fsm");
Console.WriteLine(copy.ToFsm);

var spec = DFA.FromFsmString(blocks, "Sequence");
string module = DFA.ToWmodString(new[] { plant }, new[] { spec }, "Cell");
DFA.FromWmodString(module, out var plants, out var specs);
DFA.ToWmodFile("cell.wmod", plants, specs, "Cell");
DFA.FromWmodFile("cell.wmod", out var p, out var s);
Console.WriteLine($"{p.Count} plant, {s.Count} specification");
```

FSM starts with the state count. Each state block gives the name, marking bit and outgoing count, followed by event, destination, controllability and observability fields. The first state is initial. Keep controllability consistent: the first occurrence defines the event. The reader requires the fourth field but ignores it; the writer always emits `o`. Store hidden-event sets separately.

WMOD keeps plant and specification roles separate. The reader handles simple components, skips proposition declarations, and recognizes a leading `:accepting` identifier in a node's event list as marking. Each edge label becomes a transition. Check the imported alphabets: each component uses its own edge labels. Do not assume an arbitrary extended Waters model will round-trip.

### Migrate old BinaryFormatter files on .NET 8, 9, or 10

Start with `DeserializeAutomaton` for **both** generations of files. Leave unsafe formatter support disabled. Write to a fresh path, reload, and check representative traces before retiring the original. This example creates a small legacy fixture so it runs without a historical file. For real data, pass your existing path to `Migrate` and omit the fixture creation.

```csharp
using System;
using System.IO;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var folder = Directory.CreateTempSubdirectory();
var oldPath = Path.Combine(folder.FullName, "archive.bin");
var newPath = Path.Combine(folder.FullName, "converted.ulds");
var q = new State("Ready", Marking.Marked);
var pulse = new Event("pulse", Controllability.Controllable);
var fixture = new DFA(new[] { new Transition(q, pulse, q) }, q, "Counter");
#pragma warning disable CS0618
fixture.SerializeAutomatonLegacy(oldPath);
#pragma warning restore CS0618
var restored = Migrate(oldPath, newPath);
Console.WriteLine(restored.Execute(pulse).IsMarked);
Console.WriteLine(newPath);

static DFA Migrate(string source, string destination)
{
    var original = DFA.DeserializeAutomaton(source);
    original.SerializeAutomaton(destination);
    var check = DFA.DeserializeAutomaton(destination);
    if (original.Size != check.Size)
        throw new InvalidDataException("State count changed during migration.");
    return check;
}
```

- **.NET 8:** the obsolete `SerializeAutomatonLegacy` tries the formatter first. When unavailable, it catches `NotSupportedException` and uses the internal `LegacyBinaryWriter`. Only use this API if an older consumer requires MS-NRBF.
- **.NET 9 and later:** the built-in formatter no longer provides serialization. The fallback writer handles supported UltraDES and framework types. Neither the automatic reader nor the obsolete legacy-only `DeserializeAutomatonLegacy` calls the formatter.
- **.NET 10:** version 3.1.2 adapts old integer-backed `BitArray` data to byte storage, preserving length and version. This matters for older automata with more than 64 events. The writer also reuses serialization metadata for repeated instances. See the [changelog](https://github.com/lacsed/UltraDES/blob/master/CHANGELOG.md).

### Highlight transitions and export publication figures

Both DFAs and NFAs expose the `ToDotCode` property and `ShowAutomaton` method. For a Petri net, call `ToDotCode()` or pass a marking to show the tokens. The following DFA example adds styling and exports two independent layouts.

```csharp
using System.IO;
using UltraDES;

AbstractState idle = new State("Idle", Marking.Marked);
AbstractState busy = new State("Busy");
AbstractEvent start = new Event("start", Controllability.Controllable);
AbstractEvent finish = new Event("finish", Controllability.Uncontrollable);
var enter = new Transition(idle, start, busy);
var leave = new Transition(busy, finish, idle);
var g = new DeterministicFiniteAutomaton(new[] { enter, leave }, idle, "Station");

var fills = new[] { (busy, SVGColors.lightblue) };
var edges = new[] { (leave, SVGColors.darkred, GraphVizStyle.dashed) };
var events = new[] { (finish, SVGColors.darkgreen) };
File.WriteAllText("edges.dot", g.ToFormattedDotCode(fills, edges));
File.WriteAllText("events.dot", g.ToFormattedDotCode(fills, events));
g.drawSVGFigure("station.svg", openAfterFinish: false);
g.drawLatexFigure("station.tex", openAfterFinish: false);

if (System.Environment.UserInteractive && System.Array.Exists(
    System.Environment.GetCommandLineArgs(), arg => arg == "--preview"))
{
    g.ShowAutomaton("plain");
    g.ShowFormattedAutomaton(fills, edges, "highlighted");
}
```

Use the transition overload to pick one edge (`solid`, `dashed`, `dotted`, `bold`) or the event overload to color every occurrence. Supply a typed second argument to disambiguate the overloads. These styles affect DOT, not the independent SVG and TikZ exporters.

The optional `--preview` branch uses the internal `Draw` helper. It writes HTML in the working directory and opens the default viewer. The page loads Viz.js from GitHub and offers SVG and PNG downloads. For offline builds use local Graphviz or the direct exporters. To include `station.tex`, load `\usepackage{tikz}` and insert `\input{station.tex}` in your document. The output is a `tikzpicture` fragment.

## How the Techniques Work

**Serialization.** The reader inspects up to 17 bytes to distinguish ULDS from a legacy stream. ULDS v1 stores a magic header, little-endian version, UTF-8 strings, indexed events and states, an initial index and transition triples. Compound states are encoded recursively. A composed model is enumerated explicitly, so storage depends on the expanded graph, not just the number of components.

**Legacy decoding.** The internal `LegacyBinaryReader` parses records with `System.Formats.Nrbf`, reconstructing only supported types. `NrbfNullRunExpander` handles compact runs of null entries in older array layouts. This is a compatibility path for automata, not a general object deserializer.

**Rendering.** DOT delegates placement to Graphviz. Direct drawing uses spring forces and repulsion to place states; the internal `FigureStream` writes shapes, arrows and labels. Pairwise repulsion can require quadratic work per iteration. For a dense model, draw a smaller component first.

## Practical Tips & Common Pitfalls

- Use distinct printable state names. The direct drawing routines index states by name. Check special characters in LaTeX labels before compiling.
- Pass `.tex` explicitly: without `.tex` or `.txt`, the LaTeX writer appends `.txt`. The SVG writer appends `.svg` when needed. Both open the file by default.
- Preserve source files and test marking, controllability and disabled sequences after interchange. Matching state counts alone do not establish equivalence.
- Limit input sizes when processing external models. A compact file or composition can still expand into a large graph.

## References

- E. R. Gansner, E. Koutsofios, S. C. North and K.-P. Vo (1993). “A Technique for Drawing Directed Graphs.” *IEEE Transactions on Software Engineering*, 19(3), 214–230.
- T. M. J. Fruchterman and E. M. Reingold (1991). “Graph Drawing by Force-directed Placement.” *Software: Practice and Experience*, 21(11), 1129–1164.
- See [References](References.md) for the library bibliography.

## See Also

[Getting Started](Getting-Started.md) · [Automata Modeling](Automata-Modeling.md) · [CIF Models](CIF-Models.md) · [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
