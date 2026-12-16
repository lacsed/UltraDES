using System.Collections;
using System.Reflection;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Regression tests for reading legacy (<c>BinaryFormatter</c> / MS-NRBF) automata that contain
/// <see cref="BitArray"/> instances on every runtime, including .NET 10.
/// </summary>
/// <remarks>
/// <para>
/// UltraDES stores the transitions of an adjacency matrix with more than 64 events in <see cref="BitArray"/>
/// instances (<c>AdjacencyMatrixBitArrayImpl</c>), so the <c>ev70</c> fixtures (70 events) are the only legacy
/// fixtures that contain <see cref="BitArray"/> records. The serialized form is always the .NET Framework layout
/// (<c>m_array</c> as <see cref="int"/>[], <c>m_length</c>, <c>_version</c>).
/// </para>
/// <para>
/// In .NET 10, <see cref="BitArray"/> moved to <c>System.Private.CoreLib</c> and changed its internal layout to a
/// <see cref="byte"/>[] <c>_array</c> and an <see cref="int"/> <c>_bitLength</c> (dotnet/runtime,
/// src/libraries/System.Private.CoreLib/src/System/Collections/BitArray.cs). The safe reader of UltraDES 3.1.1
/// assigned the serialized <see cref="int"/>[] to <c>_array</c> by name, which fails on .NET 10 with
/// "Object of type 'System.Int32[]' cannot be converted to type 'System.Byte[]'". The reader now detects the
/// backing field type and converts the serialized integers to bytes when needed.
/// </para>
/// </remarks>
public class LegacyBitArrayLayoutTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "LegacySerialization", name.Replace('/', Path.DirectorySeparatorChar) + ".bin");

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), $"ultrades-bitarray-{Guid.NewGuid():N}.bin");

    /// <summary>The old and v3 <c>ev70</c> fixtures, the only legacy fixtures that contain BitArray records.</summary>
    public static IEnumerable<object[]> Ev70Fixtures()
    {
        yield return new object[] { "ev70" };
        yield return new object[] { "v3/ev70" };
    }

    private static DFA ManyEvents(int n)
    {
        var evs = Enumerable.Range(0, n)
            .Select(i => new Event("e" + i, i % 3 == 0 ? Controllability.Uncontrollable : Controllability.Controllable))
            .ToArray();
        var st = Enumerable.Range(0, 6)
            .Select(i => new State("s" + i, i % 2 == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var trs = Enumerable.Range(0, n).Select(i => new Transition(st[i % 6], evs[i], st[(i * 7 + 1) % 6])).ToList();
        return new DFA(trs, st[0], "ev" + n);
    }

    private static string Signature(DFA dfa)
    {
        var states = dfa.States.Select(s => s.ToString() + (s.IsMarked ? "*" : "")).OrderBy(x => x, StringComparer.Ordinal);
        var events = dfa.Events.Select(e => e.ToString() + "/" + e.Controllability).OrderBy(x => x, StringComparer.Ordinal);
        var transitions = dfa.Transitions.Select(t => $"{t.Origin}-{t.Trigger}->{t.Destination}")
            .OrderBy(x => x, StringComparer.Ordinal);
        return $"{dfa.Name}|{dfa.InitialState}|{string.Join(",", states)}|{string.Join(",", events)}|{string.Join(";", transitions)}";
    }

#pragma warning disable CS0618 // These tests intentionally exercise the obsolete legacy methods.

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

    /// <summary>Collects every <see cref="BitArray"/> reachable from <paramref name="root"/> through instance fields.</summary>
    private static List<BitArray> CollectBitArrays(object root)
    {
        var result = new List<BitArray>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        void Walk(object? o, int depth)
        {
            if (o is null || depth > 40)
                return;
            var t = o.GetType();
            if (t.IsPrimitive || o is string)
                return;
            if (!t.IsValueType && !seen.Add(o))
                return;
            if (o is BitArray bits)
            {
                result.Add(bits);
                return;
            }
            if (o is IEnumerable items)
            {
                foreach (var item in items)
                    Walk(item, depth + 1);
                if (o is Array || t.IsGenericType)
                    return;
            }
            for (var type = t; type != null && type != typeof(object); type = type.BaseType)
                foreach (var field in type.GetFields(PrivateInstance | BindingFlags.DeclaredOnly))
                    Walk(field.GetValue(o), depth + 1);
        }

        Walk(root, 0);
        return result;
    }

    /// <summary>Describes each BitArray by its length, set bits and stored version, independent of the runtime layout.</summary>
    private static List<string> DescribeBitArrays(DFA dfa) =>
        CollectBitArrays(dfa)
            .Select(b =>
            {
                var set = new List<int>();
                for (var i = 0; i < b.Length; i++)
                    if (b.Get(i))
                        set.Add(i);
                var version = typeof(BitArray).GetField("_version", PrivateInstance)!.GetValue(b);
                return $"len={b.Length};version={version};set={string.Join(",", set)}";
            })
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();


    [Theory]
    [MemberData(nameof(Ev70Fixtures))]
    public void Ev70Fixture_SafeReaderAndLegacyFallback_RestoreExpectedAutomaton(string fixture)
    {
        var expected = ManyEvents(70);
        var path = FixturePath(fixture);

        var transparent = DFA.DeserializeAutomaton(path);
        var fallback = LoadWithFallback(path);

        Assert.Equal(Signature(expected), Signature(transparent));
        Assert.Equal(Signature(expected), Signature(fallback));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, transparent));
    }

    [Theory]
    [MemberData(nameof(Ev70Fixtures))]
    public void Ev70Fixture_RestoredBitArrays_KeepLengthBitsAndVersion(string fixture)
    {
        var loaded = DFA.DeserializeAutomaton(FixturePath(fixture));
        var descriptions = DescribeBitArrays(loaded);

        // ev70 stores the outgoing transitions of each of its 6 states as one BitArray of 70 bits (one bit per event).
        Assert.Equal(6, descriptions.Count);
        Assert.All(descriptions, d => Assert.StartsWith("len=70;", d));
        // The stored _version values of the fixture (11 and 12) must be restored, not reset.
        Assert.All(descriptions, d => Assert.True(d.Contains(";version=11;") || d.Contains(";version=12;"), d));
        Assert.All(descriptions, d => Assert.False(d.EndsWith(";set=", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Ev70Fixtures))]
    public void Ev70Fixture_LoadResaveReload_KeepsBitArraysAndResaveIsStable(string fixture)
    {
        var path = FixturePath(fixture);
        var loaded = LoadWithFallback(path);
        var first = TempPath();
        var second = TempPath();
        try
        {
            loaded.SerializeAutomatonLegacy(first);
            var reloaded = LoadWithFallback(first);
            reloaded.SerializeAutomatonLegacy(second);

            Assert.Equal(Signature(loaded), Signature(reloaded));
            Assert.Equal(DescribeBitArrays(loaded), DescribeBitArrays(reloaded));
            Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
            Assert.Equal(Signature(loaded), Signature(DFA.DeserializeAutomaton(first)));
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void FreshAutomatonWithBitArrayAdjacency_LegacyRoundTrip_WorksOnEveryRuntime()
    {
        var original = ManyEvents(70);
        var path = TempPath();
        var resaved = TempPath();
        try
        {
            original.SerializeAutomatonLegacy(path);
            var loaded = LoadWithFallback(path);
            loaded.SerializeAutomatonLegacy(resaved);

            Assert.Equal(Signature(original), Signature(loaded));
            Assert.NotEmpty(DescribeBitArrays(loaded));
            Assert.Equal(DescribeBitArrays(loaded), DescribeBitArrays(LoadWithFallback(resaved)));
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(resaved));
        }
        finally
        {
            File.Delete(path);
            File.Delete(resaved);
        }
    }

#pragma warning restore CS0618
}
