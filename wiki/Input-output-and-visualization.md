# Input, output, and visualization

## Supported formats

| Format | Read | Write | Purpose |
|---|---|---|---|
| ADS | `FromAdsFile`, `FromAdsString` | `ToAdsFile` | Import/export ADS automata |
| FSM | `FromFsmFile`, `FromFsmString` | `ToFsmFile`, `ToFsm` | Exchange textual finite-state machines |
| WMod | `FromWmodFile`, `FromWmodString` | `ToWmodFile`, `ToWmodString` | Exchange plants and specifications with Supremica-style modules |
| XML | `FromXMLFile`, `FromXMLString` | `ToXMLFile`, `ToXML` | Persist one automaton in XML |
| Binary (ULDS) | `DeserializeAutomaton` | `SerializeAutomaton` | Compact binary persistence of one automaton (default binary format; also reads legacy files) |
| JSON | `FromJsonFile`, `FromJsonString` | `ToJsonFile`, `ToJsonString` | Persist a collection of automata |
| FM | — | `ToFmFile` | Export the FM representation (`ToFM` is a legacy alias) |

## Reading and writing models

```csharp
using DFA = UltraDES.DeterministicFiniteAutomaton;

DFA.FromWmodFile("model.wmod", out var plants, out var specs);
var supervisor = DFA.MonolithicSupervisor(plants, specs);
supervisor.ToFsmFile("supervisor.fsm");
```

WMod readers separate plant and specification automata. The `From...File` methods read a path, whereas `From...String` methods parse document content.

```csharp
DFA.ToJsonFile("models.json", plants.Concat(specs));
var models = DFA.FromJsonFile("models.json");

string xml = supervisor.ToXML;
var restored = DFA.FromXMLString(xml);
```

JSON methods support multiple automata. XML members are convenient for a single DFA; `SerializeAutomaton` and `DeserializeAutomaton` are file-based alternatives.

## DOT and figures

```csharp
string dot = supervisor.ToDotCode;
supervisor.ShowAutomaton("Supervisor");
supervisor.drawSVGFigure("supervisor.svg", openAfterFinish: false);
supervisor.drawLatexFigure("supervisor.tex", openAfterFinish: false);
```

`ToDotCode` returns a Graphviz description. `ShowAutomaton` opens the available viewer. The figure methods render SVG or LaTeX output; set `openAfterFinish` to `false` on CI servers or other headless environments.

## Highlighting states, events, and transitions

```csharp
var states = new[] { (supervisor.InitialState, SVGColors.LightBlue) };
var dot = supervisor.ToFormattedDotCode(states);
supervisor.ShowFormattedAutomaton(states, name: "Highlighted supervisor");
```

Formatting overloads accept `(Transition, SVGColors, GraphVizStyle)` to style individual transitions, or `(AbstractEvent, SVGColors)` to style every transition triggered by an event. `SVGColors` supplies named colors and `GraphVizStyle` selects line styles.

## Binary serialization and legacy files

`SerializeAutomaton` writes the UltraDES binary format (`ULDS`, version 1), a compact and safe format that does not use `BinaryFormatter`. This has been the default since UltraDES 3.0.0; files written by 2.2.5.3 and earlier still load as described below.

`DeserializeAutomaton` detects the format of the file:

- `ULDS` files are read directly.
- Files written by older versions of UltraDES, which used `BinaryFormatter`, are read transparently. They are parsed with the safe MS-NRBF reader (`System.Formats.Nrbf`) and the automaton is rebuilt only from an allow-list of UltraDES and BCL types, so no `BinaryFormatter` and no compatibility switch is needed on .NET 8 or .NET 9. Malformed files, or files that mention any other type, throw `InvalidDataException`.

Re-save a legacy file with `SerializeAutomaton` to migrate it:

```csharp
var dfa = DFA.DeserializeAutomaton("old-model.bin"); // legacy BinaryFormatter file
dfa.SerializeAutomaton("model.ulds");                // ULDS v1
```

`SerializeAutomatonLegacy` and `DeserializeAutomatonLegacy` are `[Obsolete]` and will be removed in a future version; use `SerializeAutomaton` and `DeserializeAutomaton` instead. Behavior by runtime:

- Where `BinaryFormatter` is available and enabled (.NET 8 with `<EnableUnsafeBinaryFormatterSerialization>true</EnableUnsafeBinaryFormatterSerialization>`, or .NET 9+ with the `System.Runtime.Serialization.Formatters` package and the same property), both methods call `BinaryFormatter` directly so existing behavior is preserved.
- Where `BinaryFormatter` is disabled (.NET 8 default) or unavailable (.NET 9+ without the compatibility package, including hosts such as `pythonnet` loading the `net8.0` library on the .NET 9 runtime), both methods automatically fall back without throwing: `DeserializeAutomatonLegacy` uses UltraDES's safe `System.Formats.Nrbf` reader, and `SerializeAutomatonLegacy` uses UltraDES's internal allow-listed MS-NRBF writer, producing byte-identical legacy payloads.
- Never call `DeserializeAutomatonLegacy` on untrusted files when `BinaryFormatter` is enabled (`DeserializeAutomaton` never invokes `BinaryFormatter`).
