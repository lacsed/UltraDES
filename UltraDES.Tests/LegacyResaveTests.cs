using System.Formats.Nrbf;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Regression tests for the legacy (<c>BinaryFormatter</c> / MS-NRBF) load -> resave -> re-read pipeline. A legacy
/// fixture loaded with the safe reader must be resaved so that it can be read again, and the resaved bytes must match
/// a <c>BinaryFormatter</c> resave of the same fixture (capacity and null-run handling included).
/// </summary>
public class LegacyResaveTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "LegacySerialization", name.Replace('/', Path.DirectorySeparatorChar) + ".bin");

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), $"ultrades-resave-{Guid.NewGuid():N}.bin");

    /// <summary>The 12 original fixtures plus the 14 v3 fixtures, as paths relative to LegacySerialization.</summary>
    public static IEnumerable<object[]> AllFixtures()
    {
        string[] old = { "g1", "g2", "ring", "ev20", "ev40", "ev70", "eps", "par", "par_with", "sup", "trim", "single" };
        string[] v3 = { "g1", "g2", "par", "par_with", "sup", "eps", "empty_ev", "ring", "ev20", "ev40", "ev70", "trim", "single", "unicode" };
        foreach (var name in old)
            yield return new object[] { name };
        foreach (var name in v3)
            yield return new object[] { "v3/" + name };
    }

    private static byte[] SerializeWithBinaryFormatter(DFA dfa)
    {
        using var ms = new MemoryStream();
        new BinaryFormatter().Serialize(ms, dfa);
        return ms.ToArray();
    }

    private static DFA DeserializeWithBinaryFormatter(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return (DFA)new BinaryFormatter().Deserialize(ms);
    }

    private static DFA LoadWithFallback(string path)
    {
        DFA.ForceLegacyBinaryFallback = true;
        try
        {
            return DFA.DeserializeAutomatonLegacy(path);
        }
        finally
        {
            DFA.ForceLegacyBinaryFallback = false;
        }
    }

    private static void SaveWithFallback(DFA dfa, string path)
    {
        DFA.ForceLegacyBinaryFallback = true;
        try
        {
            dfa.SerializeAutomatonLegacy(path);
        }
        finally
        {
            DFA.ForceLegacyBinaryFallback = false;
        }
    }

    private static void AssertSameAutomaton(DFA expected, DFA actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Size, actual.Size);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, actual));
    }

    private static void AssertEqualBytes(byte[] expected, byte[] actual)
    {
        if (expected.AsSpan().SequenceEqual(actual))
            return;

        var minLen = Math.Min(expected.Length, actual.Length);
        var diffIdx = minLen;
        for (var i = 0; i < minLen; i++)
        {
            if (expected[i] != actual[i])
            {
                diffIdx = i;
                break;
            }
        }

        Assert.Fail(
            $"Byte mismatch at offset {diffIdx} (expected length {expected.Length}, actual length {actual.Length}): " +
            $"expected=0x{(diffIdx < expected.Length ? expected[diffIdx].ToString("X2") : "--")}, " +
            $"actual=0x{(diffIdx < actual.Length ? actual[diffIdx].ToString("X2") : "--")}.");
    }

#pragma warning disable CS0618 // These tests intentionally exercise the obsolete legacy methods.

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Resave_FallbackPath_LoadResaveReload_PreservesAutomaton(string fixture)
    {
        var path = FixturePath(fixture);
        var loaded = LoadWithFallback(path);

        var resaved = TempPath();
        try
        {
            SaveWithFallback(loaded, resaved);

            // Re-read through the fallback and through the transparent reader.
            AssertSameAutomaton(loaded, LoadWithFallback(resaved));
            AssertSameAutomaton(loaded, DFA.DeserializeAutomaton(resaved));
        }
        finally
        {
            File.Delete(resaved);
        }
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Resave_TransparentLoad_FallbackResave_ReReadPreservesAutomaton(string fixture)
    {
        var path = FixturePath(fixture);
        var loaded = DFA.DeserializeAutomaton(path);

        var resaved = TempPath();
        try
        {
            SaveWithFallback(loaded, resaved);
            AssertSameAutomaton(loaded, DFA.DeserializeAutomaton(resaved));
        }
        finally
        {
            File.Delete(resaved);
        }
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void Resave_SafeReaderGraph_ByteIdenticalToBinaryFormatterResave(string fixture)
    {
        var fixtureBytes = File.ReadAllBytes(FixturePath(fixture));

        // Reference: BinaryFormatter load + BinaryFormatter save. Normalize the per-process Event/CompoundState hash
        // codes to the current process (the safe reader recomputes them on load) so only capacity/layout is compared.
        var bfLoaded = DeserializeWithBinaryFormatter(fixtureBytes);
        NormalizeHashCodes(bfLoaded);
        var bfResave = SerializeWithBinaryFormatter(bfLoaded);

        // Safe pipeline: safe reader load + fallback writer save.
        DFA safeLoaded;
        using (var ms = new MemoryStream(fixtureBytes))
            safeLoaded = LegacyBinaryReader.ReadAutomaton(ms);
        var writerResave = LegacyBinaryWriter.SerializeToBytes(safeLoaded);

        AssertEqualBytes(bfResave, writerResave);
    }

    [Theory]
    [InlineData(5)]    // 2..255 consecutive nulls -> ObjectNullMultiple256 (record 13)
    [InlineData(300)]  // >= 256 consecutive nulls -> ObjectNullMultiple (record 14)
    public void NullRunsInsideJaggedArray_AreReadBySafeReaderAndFallback(int spareCapacity)
    {
        // Load a fixture, then inflate a List<AbstractState[]> backing array beyond its count so the jagged
        // _statesList._items array carries trailing nulls. The fallback writer coalesces those nulls into a
        // null-run record (BinaryFormatter itself writes jagged-array nulls one ObjectNull at a time).
        var loaded = DFA.DeserializeAutomaton(FixturePath("g1"));
        var statesList = (object)typeof(DFA).GetField("_statesList", PrivateInstance)!.GetValue(loaded)!;
        var listType = statesList.GetType();
        var itemsField = listType.GetField("_items", PrivateInstance)!;
        var items = (Array)itemsField.GetValue(statesList)!;
        var enlarged = Array.CreateInstance(items.GetType().GetElementType()!, items.Length + spareCapacity);
        Array.Copy(items, enlarged, items.Length);
        itemsField.SetValue(statesList, enlarged);

        var bytes = LegacyBinaryWriter.SerializeToBytes(loaded);

        // NrbfDecoder rejects the null run inside the jagged array; confirm the payload really contains one.
        var rawError = Record.Exception(() => NrbfDecoder.Decode(new MemoryStream(bytes)));
        Assert.IsType<SerializationException>(rawError);
        Assert.Contains("Invalid value", rawError.Message);

        var path = TempPath();
        try
        {
            File.WriteAllBytes(path, bytes);
            AssertSameAutomaton(loaded, DFA.DeserializeAutomaton(path));
            AssertSameAutomaton(loaded, LoadWithFallback(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MalformedNullRunCount_ExceedingArrayElements_ThrowsInvalidDataException()
    {
        // Minimal MS-NRBF: header + a jagged BinaryArray of 2 object elements whose first element is an
        // ObjectNullMultiple256 claiming 200 nulls (more than the 2 remaining elements).
        var payload = new byte[]
        {
            0x00, 0x01, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x07, 0x01, 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02,
            0x0D, 0xC8
        };
        AssertHostilePayloadRejected(payload);
    }

    [Fact]
    public void MalformedNullRunCount_Zero_ThrowsInvalidDataException()
    {
        var payload = new byte[]
        {
            0x00, 0x01, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x07, 0x01, 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02,
            0x0D, 0x00
        };
        AssertHostilePayloadRejected(payload);
    }

    [Fact]
    public void MalformedNullRunCount_Huge_ThrowsInvalidDataException()
    {
        // ObjectNullMultiple (record 14) with an Int32 count of int.MaxValue: bounded by the expansion size limit.
        var payload = new byte[]
        {
            0x00, 0x01, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x07, 0x01, 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02,
            0x0E, 0xFF, 0xFF, 0xFF, 0x7F
        };
        AssertHostilePayloadRejected(payload);
    }

    [Fact]
    public void TruncatedNullRunRecord_ThrowsInvalidDataException()
    {
        // ObjectNullMultiple256 with the count byte missing, and ObjectNullMultiple with a partial count.
        var header = new byte[]
        {
            0x00, 0x01, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x07, 0x01, 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02
        };
        AssertHostilePayloadRejected(header.Concat(new byte[] { 0x0D }).ToArray());
        AssertHostilePayloadRejected(header.Concat(new byte[] { 0x0E, 0x05, 0x00 }).ToArray());
    }

    private static void AssertHostilePayloadRejected(byte[] payload)
    {
        var path = TempPath();
        try
        {
            File.WriteAllBytes(path, payload);
            Assert.Throws<InvalidDataException>(() => DFA.DeserializeAutomaton(path));
            Assert.Throws<InvalidDataException>(() => LoadWithFallback(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

#pragma warning restore CS0618

    /// <summary>
    /// Recomputes the cached <c>Event</c>/<c>CompoundState</c> hash codes of a restored graph for the current process,
    /// mirroring <c>LegacyBinaryReader.RestoreCachedHashCodes</c>, so a BinaryFormatter-loaded graph can be compared
    /// byte-for-byte with a safe-reader-loaded graph. Visits children before parents (post-order) because a compound
    /// state's hash is derived from its components' hash codes.
    /// </summary>
    private static void NormalizeHashCodes(object root)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(root, visited);
    }

    private static void Visit(object obj, HashSet<object> visited)
    {
        if (obj is null || obj is string || obj.GetType().IsPrimitive || !visited.Add(obj))
            return;

        if (obj is Array array)
        {
            foreach (var element in array)
                Visit(element, visited);
        }
        else
        {
            for (var t = obj.GetType(); t is not null && t != typeof(object); t = t.BaseType)
            {
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType == typeof(string))
                        continue;
                    Visit(field.GetValue(obj), visited);
                }
            }
        }

        switch (obj)
        {
            case Event ev:
                typeof(Event).GetField("_hashcode", PrivateInstance)!.SetValue(ev, ev.Alias.GetHashCode());
                break;
            case CompoundState cs:
                var hashCode = 0;
                foreach (var q in cs.S)
                {
                    var hash = q.GetHashCode();
                    hashCode = 7 * (hashCode ^ hash) + 3 * hash;
                }

                typeof(CompoundState).GetField("_hashcode", PrivateInstance)!.SetValue(cs, hashCode);
                break;
        }
    }
}
