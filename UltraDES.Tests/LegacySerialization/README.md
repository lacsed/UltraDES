# Legacy `BinaryFormatter` fixtures

These `.bin` files were written by the **original** `DeterministicFiniteAutomaton.SerializeAutomaton` of UltraDES
`master` (commit `8a67eba`, `BinaryFormatter`), running on .NET 8 with `EnableUnsafeBinaryFormatterSerialization`.
They are test inputs only: `LegacySerializationTests` checks that `DeserializeAutomaton` reads them transparently
(without `BinaryFormatter`) on every runtime.

`generate-fixtures.cs.txt` is the program that produced them. To regenerate, check out `8a67eba`, reference
`UltraDES/UltraDES.csproj` from a net8.0 console project with `<EnableUnsafeBinaryFormatterSerialization>true</EnableUnsafeBinaryFormatterSerialization>`,
use that file as `Program.cs` and run it with the output directory as the only argument.
The contents (automata definitions) are mirrored in `LegacySerializationTests.cs`.
