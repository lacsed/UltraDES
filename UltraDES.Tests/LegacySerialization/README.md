# Legacy `BinaryFormatter` fixtures

These `.bin` files were written by the **original** `DeterministicFiniteAutomaton.SerializeAutomaton` of UltraDES
`master` (commit `8a67eba`, `BinaryFormatter`), running on .NET 8 with `EnableUnsafeBinaryFormatterSerialization`.
They are test inputs only: `LegacySerializationTests` checks that `DeserializeAutomaton` reads them transparently
(without `BinaryFormatter`) on every runtime.

`generate-fixtures.cs.txt` is the program that produced them. To regenerate, check out `8a67eba`, reference
`UltraDES/UltraDES.csproj` from a net8.0 console project with `<EnableUnsafeBinaryFormatterSerialization>true</EnableUnsafeBinaryFormatterSerialization>`,
use that file as `Program.cs` and run it with the output directory as the only argument.
The contents (automata definitions) are mirrored in `LegacySerializationTests.cs`.

## `v3/` fixtures (current UltraDES 3.1.x class layout)

The `v3/*.bin` files were written using `BinaryFormatter` on .NET 8 against the current UltraDES class layout
(where `Event`, `State`, `DeterministicFiniteAutomaton`, and adjacency matrix backends match the current assembly
version and fields). `LegacyBinaryWriterTests` verifies that:

- `LegacyBinaryWriter` reproduces the `v3/*.bin` fixtures byte-for-byte on .NET 8 (and matches in-process
  `BinaryFormatter` byte-for-byte on .NET 9+, where `System.Collections` carries `Version=9.0.0.0`).
- `LegacyBinaryReader`, `DeserializeAutomaton`, and the `DeserializeAutomatonLegacy` fallback read every `v3/*.bin`
  fixture cleanly.

To regenerate `v3/*.bin` on .NET 8, reference `UltraDES/UltraDES.csproj` from a `net8.0` console project with
`<EnableUnsafeBinaryFormatterSerialization>true</EnableUnsafeBinaryFormatterSerialization>`, use
`v3/generate-v3-fixtures.cs.txt` as `Program.cs`, and run it with `UltraDES.Tests/LegacySerialization/v3` as the
sole argument.
