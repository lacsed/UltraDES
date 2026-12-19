using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Newtonsoft.Json;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Partial implementation of <see cref="DeterministicFiniteAutomaton"/> providing file and string serialization,
/// deserialization, and format conversion across UltraDES binary (<c>ULDS</c> v1 and legacy <c>BinaryFormatter</c>),
/// UltraDES XML, TCT/CTCT ADS, FSM, FM, Waters Wmod, and JSON formats.
/// </summary>
partial class DeterministicFiniteAutomaton
{
    static DeterministicFiniteAutomaton()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Gets an indented XML string representation of this automaton in the UltraDES XML schema.
    /// </summary>
    /// <value>
    /// A newly generated XML document string (UTF-16 declaration, tab-indented, CRLF line endings) with root element
    /// <c>&lt;Automaton&gt;</c> containing <c>&lt;States&gt;</c>, <c>&lt;InitialState&gt;</c>,
    /// <c>&lt;Events&gt;</c>, and <c>&lt;Transitions&gt;</c> sections.
    /// </value>
    /// <remarks>
    /// <para>
    /// Not cached; regenerated on every access without mutating this automaton. States in <see cref="States"/> and
    /// events in <see cref="Events"/> are assigned sequential zero-based integer <c>Id</c> attributes.
    /// The <c>&lt;InitialState&gt;</c> element has no <c>Id</c> for an empty automaton.
    /// </para>
    /// <para>
    /// Worst-case time complexity is O(|Q| * |Sigma| * n * log |Sigma|) across n components (dominated by enumerating
    /// <see cref="Transitions"/>), and space complexity is O(|Q| + |Sigma| + |delta|) for the index dictionaries and
    /// output string.
    /// </para>
    /// </remarks>
    public string ToXML
    {
        get
        {
            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "\t",
                NewLineChars = "\r\n"
            };

            var xmlStr = new StringBuilder();
            // The writer must be disposed (flushed) BEFORE the builder is read.
            using (var writer = XmlWriter.Create(xmlStr, settings))
                AutomatonToXML(writer);

            return xmlStr.ToString();
        }
    }

    // Custom little-endian binary format ("ULDS" v1) used by SerializeAutomaton / DeserializeAutomaton.
    // Replaces legacy System.Runtime.Serialization.Formatters.Binary.BinaryFormatter (insecure; removed in .NET 9).
    //
    // Layout (little-endian integers, UTF-8 length-prefixed strings via BinaryWriter/BinaryReader):
    //   [0..3]  Magic: 4 ASCII bytes 'U', 'L', 'D', 'S'
    //   [4..5]  Version: UInt16 (currently 1)
    //   Name:   string (automaton name, empty string if null)
    //   Events: Int32 count, followed by `count` entries:
    //             byte kind (0 = Event, 1 = Epsilon, 2 = Empty)
    //             if kind == 0: string alias, byte controllability (0 = Uncontrollable, 1 = Controllable)
    //   States: Int32 count, followed by `count` recursively encoded states:
    //             byte kind (0 = State, 1 = CompoundState)
    //             byte marking (0 = Unmarked, 1 = Marked)
    //             if kind == 0: string alias
    //             if kind == 1: Int32 componentCount, followed by `componentCount` child states
    //   InitialStateIndex: Int32 (-1 if StateCount == 0; otherwise 0 <= index < StateCount)
    //   Transitions: Int32 count, followed by `count` triples of (Int32 originIdx, Int32 eventIdx, Int32 destIdx)
    private static readonly byte[] BinaryMagic = { (byte)'U', (byte)'L', (byte)'D', (byte)'S' };
    private const ushort BinaryFormatVersion = 1;
    private const byte EventKindStandard = 0;
    private const byte EventKindEpsilon = 1;
    private const byte EventKindEmpty = 2;
    private const byte StateKindSimple = 0;
    private const byte StateKindCompound = 1;
    private const int MaxStateNestingDepth = 64;
    private static readonly UTF8Encoding BinaryUtf8Encoding = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Deserializes an automaton from a binary file, automatically detecting both the UltraDES binary format
    /// (<c>ULDS</c> v1) written by <see cref="SerializeAutomaton(string)"/> and legacy <c>BinaryFormatter</c> files
    /// written by earlier versions of UltraDES.
    /// </summary>
    /// <param name="filepath">The path of the binary file to read. Must not be <c>null</c>.</param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> loaded from <paramref name="filepath"/>. For <c>ULDS</c> v1
    /// files, returns an empty automaton when the stored state count is 0, or a single-component automaton otherwise;
    /// for legacy files, restores the original internal (possibly multi-component) representation directly.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file at <paramref name="filepath"/> does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when read access is denied or <paramref name="filepath"/> refers to a directory.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when a <c>ULDS</c> file specifies an unsupported format version (other than version <c>1</c>), or when
    /// <paramref name="filepath"/> is in an invalid path format.
    /// </exception>
    /// <exception cref="InvalidDataException">
    /// Thrown when the file is too short, has an unrecognized header, is truncated or contains invalid UTF-8 or
    /// malformed string lengths, has negative or out-of-range counts or indices, contains unknown event/state kinds or
    /// controllability/marking values, nests compound states deeper than 64 levels, or when a legacy payload is
    /// malformed, references a type outside the allow-list, or fails structural validation.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when a non-empty <c>ULDS</c> v1 file defines nondeterministic transitions.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Inspects up to the first 17 bytes of the file to distinguish the 4-byte <c>ULDS</c> magic header from an
    /// MS-NRBF <c>SerializedStreamHeader</c>. Legacy files are never passed to <c>BinaryFormatter</c> (which is
    /// insecure, disabled by default on .NET 8, and removed in .NET 9): instead, the stream is decoded safely via
    /// <c>System.Formats.Nrbf.NrbfDecoder</c>, reconstructed solely from an allow-list of UltraDES and BCL types, and
    /// validated before returning.
    /// </para>
    /// <para>
    /// Legacy decoding is linear in the file size. The <c>ULDS</c> v1 reader indexes states and events once
    /// and retains declared events even when no transition uses them.
    /// </para>
    /// </remarks>
    public static DFA DeserializeAutomaton(string filepath)
    {
        if (filepath is null)
            throw new ArgumentNullException(nameof(filepath));

        using var stream = new FileStream(filepath, FileMode.Open, FileAccess.Read, FileShare.Read);

        var header = new byte[17];
        var bytesRead = ReadUpTo(stream, header, 0, header.Length);

        if (bytesRead >= BinaryMagic.Length &&
            header[0] == BinaryMagic[0] &&
            header[1] == BinaryMagic[1] &&
            header[2] == BinaryMagic[2] &&
            header[3] == BinaryMagic[3])
        {
            stream.Seek(BinaryMagic.Length, SeekOrigin.Begin);
            using var reader = new BinaryReader(stream, BinaryUtf8Encoding, leaveOpen: true);
            try
            {
                return ReadAutomatonBinary(reader);
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException(
                    "Invalid automaton binary file: unexpected end of file while reading automaton data.", ex);
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException(
                    "Invalid automaton binary file: invalid UTF-8 string data.", ex);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException(
                    "Invalid automaton binary file: malformed string length encoding.", ex);
            }
        }

        if (LooksLikeBinaryFormatterStream(header, bytesRead))
        {
            stream.Seek(0, SeekOrigin.Begin);
            return LegacyBinaryReader.ReadAutomaton(stream);
        }

        if (bytesRead < BinaryMagic.Length)
        {
            throw new InvalidDataException(
                "Invalid automaton binary file: file is too short to contain a valid 'ULDS' header.");
        }

        throw new InvalidDataException(
            "Invalid automaton binary file: unrecognized format header (expected 'ULDS').");
    }

    /// <summary>
    /// Internal test hook to force the legacy writer fallback. Reads always use the allow-listed decoder.
    /// </summary>
    [ThreadStatic]
    internal static bool ForceLegacyBinaryFallback;

    /// <summary>
    /// Serializes this automaton into a binary file using the legacy <c>BinaryFormatter</c> (<c>[MS-NRBF]</c>) wire
    /// format produced by UltraDES versions prior to <c>ULDS</c> v1.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when the automaton's object graph contains a non-serializable or disallowed type (such as disk-backed
    /// storage), or when <paramref name="filepath"/> is in an invalid path format.
    /// </exception>
    /// <exception cref="SerializationException">
    /// Thrown when <c>BinaryFormatter</c> fails to serialize this automaton's object graph on a runtime where
    /// <c>BinaryFormatter</c> is enabled.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filepath"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// <para>
    /// Obsolete. <c>BinaryFormatter</c> is insecure, disabled by default on .NET 8 (requiring
    /// <c>EnableUnsafeBinaryFormatterSerialization</c>), and removed from .NET 9 and later (requiring the
    /// <c>System.Runtime.Serialization.Formatters</c> compatibility package). Prefer
    /// <see cref="SerializeAutomaton(string)"/>, whose <c>ULDS</c> v1 files can be read back on every runtime with
    /// <see cref="DeserializeAutomaton(string)"/>.
    /// </para>
    /// <para>
    /// Calls <c>BinaryFormatter</c> first so runtimes where it is enabled retain identical behavior. When
    /// <c>BinaryFormatter</c> throws <see cref="NotSupportedException"/> (including
    /// <see cref="PlatformNotSupportedException"/> on .NET 9+), this method automatically falls back to UltraDES's
    /// internal allow-listed <c>[MS-NRBF]</c> writer (<c>LegacyBinaryWriter</c>), emitting the exact byte sequence
    /// of <c>BinaryFormatter</c> for reachable UltraDES and BCL types. Output is buffered in memory before opening
    /// <paramref name="filepath"/> so a serialization error never leaves a truncated file.
    /// </para>
    /// <para>
    /// Does not mutate this automaton. Time and auxiliary memory are linear in the size of the internal object graph
    /// of this automaton.
    /// </para>
    /// </remarks>
    [Obsolete("BinaryFormatter is insecure and unsupported on .NET 9 and later; SerializeAutomatonLegacy will be removed in a future version; use SerializeAutomaton instead.")]
    public void SerializeAutomatonLegacy(string filepath)
    {
        if (filepath is null)
            throw new ArgumentNullException(nameof(filepath));

        using var buffer = new MemoryStream();
        var serialized = false;

        if (!ForceLegacyBinaryFallback)
        {
            try
            {
                IFormatter formatter = new BinaryFormatter();
                formatter.Serialize(buffer, this);
                serialized = true;
            }
            catch (NotSupportedException)
            {
                buffer.SetLength(0);
            }
        }

        if (!serialized)
            LegacyBinaryWriter.WriteAutomaton(buffer, this);

        buffer.Position = 0;
        using Stream fileStream = new FileStream(filepath, FileMode.Create, FileAccess.Write, FileShare.None);
        buffer.CopyTo(fileStream);
    }

    /// <summary>
    /// Deserializes an automaton from a legacy <c>BinaryFormatter</c> (<c>[MS-NRBF]</c>) binary file.
    /// </summary>
    /// <param name="filepath">The path of the legacy binary file to read. Must not be <c>null</c>.</param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> restored from the legacy payload.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file at <paramref name="filepath"/> does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when read access is denied or <paramref name="filepath"/> refers to a directory.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when <paramref name="filepath"/> is in an invalid path format.
    /// </exception>
    /// <exception cref="InvalidDataException">
    /// Thrown when the payload is malformed, references a type outside the allow-list, or fails structural validation.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Uses the same allow-listed NRBF reader as <see cref="DeserializeAutomaton(string)"/>, even when
    /// <c>BinaryFormatter</c> is explicitly enabled by the caller.
    /// </para>
    /// <para>
    /// Prefer <see cref="DeserializeAutomaton(string)"/>, which reads both legacy files and <c>ULDS</c> v1 files
    /// safely on every runtime without ever invoking <c>BinaryFormatter</c>.
    /// </para>
    /// <para>Time and memory are linear in the size of the serialized file and restored object graph.</para>
    /// </remarks>
    [Obsolete("BinaryFormatter is insecure and unsupported on .NET 9 and later; DeserializeAutomatonLegacy will be removed in a future version; use DeserializeAutomaton instead (it also reads legacy files).")]
    public static DFA DeserializeAutomatonLegacy(string filepath)
    {
        if (filepath is null)
            throw new ArgumentNullException(nameof(filepath));

        using var stream = new FileStream(filepath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return LegacyBinaryReader.ReadAutomaton(stream);
    }

    /// <summary>
    /// Checks the invariants of an automaton restored from a legacy payload, so that a corrupt file fails here
    /// instead of later in an unrelated operation.
    /// </summary>
    /// <exception cref="InvalidDataException">An internal structure is missing or inconsistent.</exception>
    internal void ValidateRestoredStructure()
    {
        if (_statesList == null || _adjacencyList == null || _eventsList == null || _eventsUnion == null ||
            _statesList.Count == 0 || _statesList.Count != _adjacencyList.Count || _statesList.Count != _eventsList.Count ||
            _numberOfPlants < 1 || _numberOfPlants > _statesList.Count)
            throw new InvalidDataException("Invalid automaton binary file: inconsistent automaton structure.");

        for (var k = 0; k < _statesList.Count; k++)
        {
            var states = _statesList[k];
            if (states == null || Array.IndexOf(states, null) >= 0 || _adjacencyList[k] == null ||
                _adjacencyList[k].Length != states.Length || _eventsList[k] == null ||
                _eventsList[k].Length != _eventsUnion.Length)
                throw new InvalidDataException("Invalid automaton binary file: inconsistent automaton structure.");
        }

        if (Array.IndexOf(_eventsUnion, null) >= 0)
            throw new InvalidDataException("Invalid automaton binary file: missing event.");
    }

    private static int ReadUpTo(Stream stream, byte[] buffer, int offset, int count)
    {
        var totalRead = 0;
        while (totalRead < count)
        {
            var n = stream.Read(buffer, offset + totalRead, count - totalRead);
            if (n == 0)
                break;
            totalRead += n;
        }

        return totalRead;
    }

    private static bool LooksLikeBinaryFormatterStream(byte[] header, int bytesRead)
    {
        // MS-NRBF SerializedStreamHeader (17 bytes):
        //   [0]      RecordTypeEnum = 0x00 (SerializedStreamHeader)
        //   [1..4]   TopId (Int32, typically 1)
        //   [5..8]   HeaderId (Int32, typically -1)
        //   [9..12]  MajorVersion (Int32, 1)
        //   [13..16] MinorVersion (Int32, 0)
        if (bytesRead >= 17 && header[0] == 0x00)
        {
            var majorVersion = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(9, 4));
            var minorVersion = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(13, 4));
            if (majorVersion == 1 && minorVersion == 0)
                return true;
        }

        // Also recognize shorter streams starting with SerializedStreamHeader (0x00) and root id 1.
        if (bytesRead >= 5 && header[0] == 0x00)
        {
            var topId = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1, 4));
            if (topId == 1)
                return true;
        }

        return false;
    }

    private static DFA ReadAutomatonBinary(BinaryReader reader)
    {
        var version = reader.ReadUInt16();
        if (version != BinaryFormatVersion)
        {
            throw new NotSupportedException(
                $"Unsupported UltraDES binary format version {version}. Supported version: {BinaryFormatVersion}.");
        }

        var name = reader.ReadString();

        var eventCount = reader.ReadInt32();
        if (eventCount < 0)
            throw new InvalidDataException($"Invalid automaton binary file: negative event count ({eventCount}).");
        if (reader.BaseStream.CanSeek && eventCount > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Invalid automaton binary file: event count exceeds remaining file length.");

        var events = new AbstractEvent[eventCount];
        for (var i = 0; i < eventCount; ++i)
            events[i] = ReadBinaryEvent(reader);

        var stateCount = reader.ReadInt32();
        if (stateCount < 0)
            throw new InvalidDataException($"Invalid automaton binary file: negative state count ({stateCount}).");
        if (reader.BaseStream.CanSeek && stateCount * 2L > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Invalid automaton binary file: state count exceeds remaining file length.");

        var states = new AbstractState[stateCount];
        for (var i = 0; i < stateCount; ++i)
            states[i] = ReadBinaryState(reader);

        var initialStateIndex = reader.ReadInt32();
        if (stateCount == 0)
        {
            if (initialStateIndex != -1)
            {
                throw new InvalidDataException(
                    $"Invalid automaton binary file: empty automaton must have initial state index -1 (found {initialStateIndex}).");
            }
        }
        else if (initialStateIndex < 0 || initialStateIndex >= stateCount)
        {
            throw new InvalidDataException(
                $"Invalid automaton binary file: initial state index {initialStateIndex} is out of range [0, {stateCount - 1}].");
        }

        var transitionCount = reader.ReadInt32();
        if (transitionCount < 0)
            throw new InvalidDataException($"Invalid automaton binary file: negative transition count ({transitionCount}).");
        if (reader.BaseStream.CanSeek && transitionCount * 12L > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Invalid automaton binary file: transition count exceeds remaining file length.");

        var transitions = new List<Transition>(transitionCount);
        for (var i = 0; i < transitionCount; ++i)
        {
            var originIdx = reader.ReadInt32();
            var eventIdx = reader.ReadInt32();
            var destIdx = reader.ReadInt32();

            if (originIdx < 0 || originIdx >= stateCount)
                throw new InvalidDataException($"Invalid automaton binary file: transition {i} origin index {originIdx} is out of range.");
            if (eventIdx < 0 || eventIdx >= eventCount)
                throw new InvalidDataException($"Invalid automaton binary file: transition {i} event index {eventIdx} is out of range.");
            if (destIdx < 0 || destIdx >= stateCount)
                throw new InvalidDataException($"Invalid automaton binary file: transition {i} destination index {destIdx} is out of range.");

            transitions.Add(new Transition(states[originIdx], events[eventIdx], states[destIdx]));
        }

        return stateCount == 0
            ? EmptyFromAlphabet(name, events)
            : FromTransitionList(transitions, states[initialStateIndex], name, events);
    }

    private static DFA EmptyFromAlphabet(string name, AbstractEvent[] alphabet) =>
        new DFA(0) { Name = name, _eventsUnion = alphabet, Size = 0 };

    private static void WriteBinaryEvent(BinaryWriter writer, AbstractEvent ev)
    {
        if (ev is Epsilon)
        {
            writer.Write(EventKindEpsilon);
            return;
        }

        if (ev is Empty)
        {
            writer.Write(EventKindEmpty);
            return;
        }

        writer.Write(EventKindStandard);
        writer.Write((ev is Event standard ? standard.Alias : ev.ToString()) ?? string.Empty);
        writer.Write((byte)ev.Controllability);
    }

    private static AbstractEvent ReadBinaryEvent(BinaryReader reader)
    {
        var kind = reader.ReadByte();
        switch (kind)
        {
            case EventKindStandard:
                var alias = reader.ReadString();
                var controllabilityByte = reader.ReadByte();
                if (controllabilityByte != (byte)UltraDES.Controllability.Uncontrollable &&
                    controllabilityByte != (byte)UltraDES.Controllability.Controllable)
                {
                    throw new InvalidDataException(
                        $"Invalid automaton binary file: unrecognized event controllability value {controllabilityByte}.");
                }

                return new Event(alias, (Controllability)controllabilityByte);

            case EventKindEpsilon:
                return Epsilon.EpsilonEvent;

            case EventKindEmpty:
                return Empty.EmptyEvent;

            default:
                throw new InvalidDataException(
                    $"Invalid automaton binary file: unrecognized event kind {kind}.");
        }
    }

    private static void WriteBinaryState(BinaryWriter writer, AbstractState state)
    {
        if (state is AbstractCompoundState compound)
        {
            writer.Write(StateKindCompound);
            writer.Write((byte)compound.Marking);
            var components = compound.S ?? Array.Empty<AbstractState>();
            writer.Write(components.Length);
            foreach (var component in components)
                WriteBinaryState(writer, component);
            return;
        }

        writer.Write(StateKindSimple);
        writer.Write((byte)state.Marking);
        writer.Write((state is State simple ? simple.Alias : state.ToString()) ?? string.Empty);
    }

    private static AbstractState ReadBinaryState(BinaryReader reader, int depth = 0)
    {
        if (depth > MaxStateNestingDepth)
        {
            throw new InvalidDataException(
                $"Invalid automaton binary file: compound state nesting depth exceeds maximum allowed ({MaxStateNestingDepth}).");
        }

        var kind = reader.ReadByte();
        var markingByte = reader.ReadByte();
        if (markingByte != (byte)Marking.Unmarked && markingByte != (byte)Marking.Marked)
        {
            throw new InvalidDataException(
                $"Invalid automaton binary file: unrecognized state marking value {markingByte}.");
        }

        var marking = (Marking)markingByte;

        switch (kind)
        {
            case StateKindSimple:
                var alias = reader.ReadString();
                return new State(alias, marking);

            case StateKindCompound:
                var componentCount = reader.ReadInt32();
                if (componentCount < 0)
                {
                    throw new InvalidDataException(
                        $"Invalid automaton binary file: negative compound state component count ({componentCount}).");
                }

                if (reader.BaseStream.CanSeek && componentCount * 2L > reader.BaseStream.Length - reader.BaseStream.Position)
                {
                    throw new InvalidDataException(
                        "Invalid automaton binary file: compound state component count exceeds remaining file length.");
                }

                var components = new AbstractState[componentCount];
                for (var i = 0; i < componentCount; ++i)
                    components[i] = ReadBinaryState(reader, depth + 1);
                return new CompoundState(components, marking);

            default:
                throw new InvalidDataException(
                    $"Invalid automaton binary file: unrecognized state kind {kind}.");
        }
    }

    /// <summary>
    /// Loads a single-component automaton from a TCT/CTCT ADS text file.
    /// </summary>
    /// <param name="adsStr">The path of the ADS file to read. Must not be <c>null</c>.</param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> whose initial state is state <c>"0"</c>.
    /// When the file omits a name line before <c>State size</c>, <see cref="Name"/> is set to the file name without
    /// its extension.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="adsStr"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="adsStr"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file at <paramref name="adsStr"/> does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="adsStr"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when read access is denied or <paramref name="adsStr"/> refers to a directory.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <exception cref="Exception">
    /// Thrown when the file does not conform to ADS format (missing <c>State size</c>, <c>Marker states</c>,
    /// <c>Vocal states</c>, or <c>Transitions</c> sections; non-positive state size; out-of-range marker or
    /// transition state indices; malformed transition lines) or defines nondeterministic transitions.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Strips <c>#</c> line comments and blank lines, accepts both standard TCT/CTCT layout (no name line, one marker
    /// state per line, or <c>*</c> to mark all states) and older UltraDES ADS layout (optional name line before
    /// <c>State size</c>, multiple marker states per line). The <c>Vocal states</c> section is skipped.
    /// </para>
    /// <para>
    /// States are created as <see cref="State"/> instances named <c>"0"</c> through <c>"N-1"</c>, with <c>"0"</c> as
    /// the initial state. Event labels are integers following the TCT convention: odd integers produce
    /// <see cref="UltraDES.Controllability.Controllable"/> events and even integers produce
    /// <see cref="UltraDES.Controllability.Uncontrollable"/> events. Because the resulting automaton is built via the
    /// transition-based constructor, non-initial states with no incident transitions are omitted from the state set.
    /// </para>
    /// <para>
    /// Parsing and indexing use O(L + |Q| + |delta|) space, where L is the character length of the file,
    /// excluding the resulting adjacency matrix.
    /// </para>
    /// </remarks>
    public static DFA FromAdsFile(string adsStr)
    {
        using var reader = File.OpenText(adsStr);
        return AdsToAutomaton(reader, Path.GetFileNameWithoutExtension(adsStr));
    }

    /// <summary>
    /// Parses a single-component automaton from a TCT/CTCT ADS-formatted string.
    /// </summary>
    /// <param name="adsStr">A string containing ADS-formatted automaton data. Must not be <c>null</c>.</param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> whose initial state is state <c>"0"</c>.
    /// When <paramref name="adsStr"/> omits a name line before <c>State size</c>, <see cref="Name"/> defaults to
    /// <c>"ADS"</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="adsStr"/> is <c>null</c>.</exception>
    /// <exception cref="Exception">
    /// Thrown when <paramref name="adsStr"/> does not conform to ADS format (missing required sections, non-positive
    /// state size, out-of-range marker or transition states, or malformed transitions) or defines nondeterministic
    /// transitions.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Uses the same parser as <see cref="FromAdsFile(string)"/>: strips <c>#</c> comments and blank lines, ignores
    /// the <c>Vocal states</c> section, interprets <c>*</c> as marking all states, assigns odd integer event labels as
    /// <see cref="UltraDES.Controllability.Controllable"/> and even integer labels as
    /// <see cref="UltraDES.Controllability.Uncontrollable"/>, and sets state <c>"0"</c> as the initial state. Non-initial
    /// states with no incident transitions are omitted by the transition-based constructor.
    /// </para>
    /// <para>
    /// Parsing and indexing use the same storage as <see cref="FromAdsFile(string)"/>.
    /// </para>
    /// </remarks>
    public static DFA FromAdsString(string adsStr)
    {
        if (adsStr == null) throw new ArgumentNullException(nameof(adsStr));
        using var reader = new StringReader(adsStr);
        return AdsToAutomaton(reader, "ADS");
    }

    /// <summary>
    /// Converts an ADS-formatted input into a DFA.
    /// </summary>
    /// <remarks>
    /// Accepts the TCT/CTCT layout (comments starting with <c>#</c>; <c>State size</c> followed by the state count on
    /// the same or the next line; <c>Marker states</c> with one state per line, <c>*</c> for all states or nothing for
    /// none; <c>Vocal states</c> (ignored); <c>Transitions</c> as <c>source label target</c> triples; odd labels are
    /// controllable, even labels are uncontrollable) and the files written by older UltraDES versions (an automaton
    /// name before <c>State size</c>, several marker states on one line). When there is no name line the name is the
    /// file name (without extension) or <c>ADS</c> for strings.
    /// </remarks>
    /// <param name="reader">The reader with the ADS data.</param>
    /// <param name="defaultName">The automaton name used when the data has no name line.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/>.</returns>
    /// <exception cref="Exception">Thrown if the data is not in ADS format.</exception>
    private static DFA AdsToAutomaton(TextReader reader, string defaultName)
    {
        // Logical lines: comments (from '#') removed, trimmed, blank lines dropped.
        var lines = new List<string>();
        string raw;
        while ((raw = reader.ReadLine()) != null)
        {
            var ind = raw.IndexOf('#');
            if (ind != -1) raw = raw.Remove(ind);
            raw = raw.Trim();
            if (raw.Length > 0) lines.Add(raw);
        }

        var pos = 0;
        if (lines.Count == 0)
            throw new Exception("File is not on ADS Format.");

        // The name line is optional (files written by TCT have none).
        string vName;
        if (lines[pos].Contains("State size"))
            vName = defaultName;
        else
            vName = lines[pos++];

        if (pos >= lines.Count || !lines[pos].Contains("State size"))
            throw new Exception("File is not on ADS Format.");

        // The state count follows the header, on the same line or on the next one.
        var header = lines[pos++];
        var colon = header.LastIndexOf(':');
        var countText = colon >= 0 ? header.Substring(colon + 1).Trim() : string.Empty;
        if (countText.Length == 0)
        {
            if (pos >= lines.Count) throw new Exception("File is not on ADS Format: missing state size.");
            countText = lines[pos++];
        }

        if (!int.TryParse(countText, out var states) || states <= 0)
            throw new Exception($"File is not on ADS Format: invalid state size '{countText}'.");

        if (pos >= lines.Count || !lines[pos].Contains("Marker states"))
            throw new Exception("File is not on ADS Format.");
        ++pos;

        // Marker states: '*' (all), or integers, one per line (TCT) or several per line (old UltraDES files).
        var marked = new bool[states];
        while (pos < lines.Count && !lines[pos].Contains("Vocal states"))
        {
            foreach (var token in lines[pos].Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == "*")
                {
                    for (var i = 0; i < states; ++i) marked[i] = true;
                }
                else if (int.TryParse(token, out var m) && m >= 0 && m < states)
                {
                    marked[m] = true;
                }
                else
                {
                    throw new Exception($"File is not on ADS Format: invalid marker state '{token}' (state size {states}).");
                }
            }

            ++pos;
        }

        if (pos >= lines.Count)
            throw new Exception("File is not on ADS Format: missing 'Vocal states' section.");
        ++pos;

        var vStateSet = new AbstractState[states];
        for (var i = 0; i < states; ++i)
            vStateSet[i] = new State(i.ToString(), marked[i] ? Marking.Marked : Marking.Unmarked);

        // Vocal states (ignored) up to the "Transitions" header.
        while (pos < lines.Count && !lines[pos].Contains("Transitions"))
            ++pos;
        if (pos >= lines.Count)
            throw new Exception("File is not on ADS Format: missing 'Transitions' section.");
        ++pos;

        var evs = new Dictionary<int, AbstractEvent>();
        var transitions = new List<Transition>();

        for (; pos < lines.Count; ++pos)
        {
            var parts = lines[pos].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3
                || !int.TryParse(parts[0], out var origin)
                || !int.TryParse(parts[1], out var label)
                || !int.TryParse(parts[2], out var destination))
                throw new Exception($"File is not on ADS Format: invalid transition '{lines[pos]}'.");
            if (origin < 0 || origin >= states || destination < 0 || destination >= states)
                throw new Exception($"File is not on ADS Format: transition '{lines[pos]}' uses a state outside 0..{states - 1}.");

            if (!evs.ContainsKey(label))
            {
                evs.Add(label, new Event(label.ToString(),
                    label % 2 == 0
                        ? UltraDES.Controllability.Uncontrollable
                        : UltraDES.Controllability.Controllable));
            }

            transitions.Add(new Transition(vStateSet[origin], evs[label], vStateSet[destination]));
        }

        return FromTransitionList(transitions, vStateSet[0], vName, null);
    }

    /// <summary>
    /// Loads a single-component automaton from an FSM text file.
    /// </summary>
    /// <param name="fileName">
    /// The path of the FSM file to read. Must not be <c>null</c> and must refer to an existing file.
    /// </param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> loaded from <paramref name="fileName"/>.
    /// Its <see cref="Name"/> is derived from the substring after the last <c>'/'</c> and before the first <c>'.'</c>
    /// in <paramref name="fileName"/>.
    /// </returns>
    /// <exception cref="Exception">
    /// Thrown when <paramref name="fileName"/> is <c>null</c>, the file does not exist, or the file defines
    /// nondeterministic transitions.
    /// </exception>
    /// <exception cref="FormatException">
    /// Thrown when the file violates FSM syntax (missing or invalid state count, missing or malformed state or
    /// transition lines, duplicate state names, negative transition counts, or transitions targeting undeclared states).
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when read access to the file is denied.</exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <remarks>
    /// <para>
    /// Parses the file in a single pass, skipping blank lines. Expects the state count on the first non-blank line,
    /// followed by one block per state consisting of a 3-field header (<c>name</c>, <c>marked</c> where <c>"1"</c>
    /// means marked, and outgoing transition count) and that many 4-field transition lines (<c>event</c>,
    /// <c>destination</c>, <c>controllability</c> where <c>"c"</c> means controllable, and an observability token
    /// that is validated for presence and ignored). Fields are split on tabs, falling back to arbitrary whitespace.
    /// </para>
    /// <para>
    /// The first declared state becomes <see cref="InitialState"/>. The controllability of each event name is fixed
    /// by its first occurrence in the file. Non-initial states with no incident transitions are omitted by the
    /// transition-based constructor.
    /// </para>
    /// <para>
    /// Parsing buffers unresolved transitions until all state names are known, then builds the adjacency
    /// matrix using state and event indices.
    /// </para>
    /// </remarks>
    public static DFA FromFsmFile(string fileName)
    {
        if (fileName == null)
            throw new Exception("Filename cannot be null.");

        if (!File.Exists(fileName))
            throw new Exception("File not found.");

        using var reader = new StreamReader(fileName);
        var automatonName = fileName.Split('/').Last().Split('.').First();
        return FsmToAutomaton(reader, automatonName);
    }

    /// <summary>
    /// Parses a single-component automaton from an FSM-formatted string.
    /// </summary>
    /// <param name="fsmStr">A string containing FSM-formatted automaton data. Must not be <c>null</c>.</param>
    /// <param name="name">The display name to assign to <see cref="Name"/>. May be <c>null</c> or empty.</param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> with the first declared state as
    /// <see cref="InitialState"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fsmStr"/> is <c>null</c>.</exception>
    /// <exception cref="FormatException">
    /// Thrown when <paramref name="fsmStr"/> violates FSM syntax (missing or invalid state count, missing or
    /// malformed state or transition lines, duplicate state names, negative transition counts, or transitions
    /// targeting undeclared states).
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when <paramref name="fsmStr"/> defines nondeterministic transitions.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Uses the same single-pass parser as <see cref="FromFsmFile(string)"/>: expects a state count followed by
    /// 3-field state headers (<c>name</c>, <c>1</c>/<c>0</c> marking, transition count) and 4-field transition lines
    /// (<c>event</c>, <c>destination</c>, <c>c</c>/<c>uc</c> controllability, and an ignored fourth field). The first
    /// occurrence of each event determines its controllability, and non-initial states with no incident transitions
    /// are omitted by the transition-based constructor.
    /// </para>
    /// <para>
    /// Parsing and indexing use O(|Q| + |Sigma| + |delta|) auxiliary space.
    /// </para>
    /// </remarks>
    public static DFA FromFsmString(string fsmStr, string name)
    {
        if (fsmStr == null) throw new ArgumentNullException(nameof(fsmStr));
        using var reader = new StringReader(fsmStr);
        return FsmToAutomaton(reader, name);
    }

    /// <summary>
    /// Converts FSM formatted data from a reader into a DFA (single pass: no seeking is needed).
    /// </summary>
    /// <param name="reader">The reader with FSM data.</param>
    /// <param name="automatonName">The name to assign to the automaton.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/>.</returns>
    /// <exception cref="Exception">Thrown if the input format is invalid.</exception>
    private static DeterministicFiniteAutomaton FsmToAutomaton(TextReader reader, string automatonName)
    {
        static string NextNonBlank(TextReader r)
        {
            string line;
            do
            {
                line = r.ReadLine();
            } while (line != null && line.Trim().Length == 0);

            return line;
        }

        // Fields are tab separated; fall back to any whitespace for hand-edited files.
        static string[] Fields(string line, int expected)
        {
            var parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length != expected)
                parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == expected ? parts : null;
        }

        var statesList = new Dictionary<string, AbstractState>();
        var eventsList = new Dictionary<string, AbstractEvent>();
        var pending = new List<(string origin, string trigger, string destination, bool controllable)>();
        AbstractState initialState = null;

        var numberOfStates = NextNonBlank(reader);
        if (string.IsNullOrEmpty(numberOfStates))
            throw new FormatException("Invalid FSM format: the first line must be the number of states.");
        if (!int.TryParse(numberOfStates.Trim(), out var numStates) || numStates < 0)
            throw new FormatException($"Invalid FSM format: '{numberOfStates.Trim()}' is not a valid number of states.");

        for (var i = 0; i < numStates; ++i)
        {
            var stateLine = NextNonBlank(reader);
            if (stateLine == null)
                throw new FormatException($"Invalid FSM format: expected {numStates} states but found {i}.");

            var stateInfo = Fields(stateLine, 3);
            if (stateInfo == null)
                throw new FormatException($"Invalid FSM format: state line '{stateLine.Trim()}' must have 3 fields (name, marked, number of transitions).");
            if (statesList.ContainsKey(stateInfo[0]))
                throw new FormatException($"Invalid FSM format: duplicated state '{stateInfo[0]}'.");
            if (!int.TryParse(stateInfo[2], out var numTransitions) || numTransitions < 0)
                throw new FormatException($"Invalid FSM format: invalid number of transitions in '{stateLine.Trim()}'.");

            var state = new State(stateInfo[0], stateInfo[1] == "1" ? Marking.Marked : Marking.Unmarked);
            statesList.Add(stateInfo[0], state);
            initialState ??= state;

            for (var t = 0; t < numTransitions; ++t)
            {
                var transitionLine = NextNonBlank(reader);
                if (transitionLine == null)
                    throw new FormatException($"Invalid FSM format: state '{stateInfo[0]}' declares {numTransitions} transitions but the input ended.");
                var transition = Fields(transitionLine, 4);
                if (transition == null)
                    throw new FormatException($"Invalid FSM format: transition line '{transitionLine.Trim()}' must have 4 fields.");
                pending.Add((stateInfo[0], transition[0], transition[1], transition[2] == "c"));
            }
        }

        var transitionsList = new List<Transition>(pending.Count);
        foreach (var (origin, trigger, destination, controllable) in pending)
        {
            if (!statesList.TryGetValue(destination, out var destinationState))
                throw new FormatException($"Invalid FSM format: transition from '{origin}' by '{trigger}' goes to unknown state '{destination}'.");

            if (!eventsList.TryGetValue(trigger, out var ev))
            {
                ev = new Event(trigger,
                    controllable ? UltraDES.Controllability.Controllable : UltraDES.Controllability.Uncontrollable);
                eventsList.Add(trigger, ev);
            }

            transitionsList.Add(new Transition(statesList[origin], ev, destinationState));
        }

        return initialState == null
            ? EmptyFromAlphabet(automatonName, Array.Empty<AbstractEvent>())
            : FromTransitionList(transitionsList, initialState, automatonName, null);
    }

    /// <summary>
    /// Loads plant and specification automata from a Waters/Supremica Wmod XML file.
    /// </summary>
    /// <param name="filename">The path of the Wmod XML file to read. Must not be <c>null</c>.</param>
    /// <param name="plants">
    /// When this method returns, contains a new <see cref="List{T}"/> of all <c>SimpleComponent</c> automata declared
    /// with <c>Kind="PLANT"</c>, in document order (empty if none are present).
    /// </param>
    /// <param name="specs">
    /// When this method returns, contains a new <see cref="List{T}"/> of all other <c>SimpleComponent</c> automata
    /// (such as <c>Kind="SPEC"</c>), in document order (empty if none are present).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filename"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filename"/> is empty or invalid, or when the Wmod document declares duplicate event
    /// names or duplicate node names within a component.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file at <paramref name="filename"/> does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filename"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when read access is denied or <paramref name="filename"/> refers to a directory.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <exception cref="XmlException">Thrown when the file does not contain well-formed XML.</exception>
    /// <exception cref="FormatException">
    /// Thrown when a <c>SimpleNode</c> <c>Initial</c> attribute cannot be parsed as a boolean.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Thrown when a component lacks an initial node or an edge references an undeclared source node, target node, or
    /// event name.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when required sections (<c>&lt;EventDeclList&gt;</c>, <c>&lt;ComponentList&gt;</c>,
    /// <c>&lt;NodeList&gt;</c>, or <c>&lt;EdgeList&gt;</c>) are missing, or when a component contains nondeterministic
    /// transitions.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Parses the Wmod XML stream in a single forward pass: <c>EventDecl</c> elements with
    /// <c>Kind="PROPOSITION"</c> are skipped, <c>Kind="CONTROLLABLE"</c> maps to
    /// <see cref="UltraDES.Controllability.Controllable"/>, and all other event kinds map to
    /// <see cref="UltraDES.Controllability.Uncontrollable"/>. Within each <c>SimpleComponent</c>, a <c>SimpleNode</c> is
    /// marked if its <c>&lt;EventList&gt;</c> starts with a <c>&lt;SimpleIdentifier Name=":accepting" /&gt;</c>, and
    /// each <c>&lt;Edge&gt;</c> creates one transition per <c>&lt;SimpleIdentifier&gt;</c> label. Non-initial nodes
    /// with no incident edges are omitted by the transition-based constructor.
    /// </para>
    /// <para>
    /// The parser indexes event declarations once for the module and builds each component using only
    /// its own edge labels.
    /// </para>
    /// </remarks>
    public static void FromWmodFile(string filename, out List<DFA> plants, out List<DFA> specs)
    {
        using var reader = XmlReader.Create(filename, new XmlReaderSettings());
        WmodToAutomata(out plants, out specs, reader);
    }

    /// <summary>
    /// Parses plant and specification automata from a Waters/Supremica Wmod XML string.
    /// </summary>
    /// <param name="wmodStr">A string containing Wmod XML data. Must not be <c>null</c>.</param>
    /// <param name="plants">
    /// When this method returns, contains a new <see cref="List{T}"/> of all <c>SimpleComponent</c> automata declared
    /// with <c>Kind="PLANT"</c>, in document order (empty if none are present).
    /// </param>
    /// <param name="specs">
    /// When this method returns, contains a new <see cref="List{T}"/> of all other <c>SimpleComponent</c> automata
    /// (such as <c>Kind="SPEC"</c>), in document order (empty if none are present).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="wmodStr"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the Wmod document declares duplicate event names or duplicate node names within a component.
    /// </exception>
    /// <exception cref="XmlException">Thrown when <paramref name="wmodStr"/> is not well-formed XML.</exception>
    /// <exception cref="FormatException">
    /// Thrown when a <c>SimpleNode</c> <c>Initial</c> attribute cannot be parsed as a boolean.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Thrown when a component lacks an initial node or an edge references an undeclared source node, target node, or
    /// event name.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when required sections (<c>&lt;EventDeclList&gt;</c>, <c>&lt;ComponentList&gt;</c>,
    /// <c>&lt;NodeList&gt;</c>, or <c>&lt;EdgeList&gt;</c>) are missing, or when a component contains nondeterministic
    /// transitions.
    /// </exception>
    /// <remarks>
    /// Uses the same streaming Wmod parser and mapping rules as <see cref="FromWmodFile"/>.
    /// </remarks>
    public static void FromWmodString(string wmodStr, out List<DFA> plants, out List<DFA> specs)
    {
        using var reader = XmlReader.Create(new StringReader(wmodStr), new XmlReaderSettings());
        WmodToAutomata(out plants, out specs, reader);
    }

    /// <summary>
    /// Converts Wmod XML data into plant and specification automata.
    /// </summary>
    /// <param name="plants">Output list of plant automata.</param>
    /// <param name="specs">Output list of specification automata.</param>
    /// <param name="reader">The XML reader containing the Wmod data.</param>
    private static void WmodToAutomata(out List<DeterministicFiniteAutomaton> plants, out List<DeterministicFiniteAutomaton> specs, XmlReader reader)
    {
        plants = new List<DFA>();
        specs = new List<DFA>();
        var vEventsMap = new Dictionary<string, AbstractEvent>();

        if (!reader.ReadToFollowing("EventDeclList"))
            throw new Exception("Invalid Format.");
        var eventsReader = reader.ReadSubtree();
        while (eventsReader.ReadToFollowing("EventDecl"))
        {
            eventsReader.MoveToAttribute("Kind");
            var vKind = eventsReader.Value;
            if (vKind == "PROPOSITION")
                continue;
            eventsReader.MoveToAttribute("Name");
            var vName = eventsReader.Value;
            var ev = new Event(vName,
                vKind == "CONTROLLABLE"
                    ? UltraDES.Controllability.Controllable
                    : UltraDES.Controllability.Uncontrollable);

            vEventsMap.Add(vName, ev);
        }

        if (!reader.ReadToFollowing("ComponentList"))
            throw new Exception("Invalid Format.");

        var componentsReader = reader.ReadSubtree();

        while (componentsReader.ReadToFollowing("SimpleComponent"))
        {
            componentsReader.MoveToAttribute("Kind");
            var vKind = componentsReader.Value;
            componentsReader.MoveToAttribute("Name");
            var DName = componentsReader.Value;

            if (!componentsReader.ReadToFollowing("NodeList"))
                throw new Exception("Invalid Format.");
            var statesReader = componentsReader.ReadSubtree();

            var states = new Dictionary<string, AbstractState>();
            var initial = "";
            while (statesReader.ReadToFollowing("SimpleNode"))
            {
                var evList = statesReader.ReadSubtree();

                statesReader.MoveToAttribute("Name");
                var vName = statesReader.Value;
                var vMarked = false;
                if (statesReader.MoveToAttribute("Initial") && statesReader.ReadContentAsBoolean())
                    initial = vName;

                if (evList.ReadToFollowing("EventList"))
                {
                    evList.ReadToFollowing("SimpleIdentifier");
                    evList.MoveToAttribute("Name");
                    vMarked = evList.Value == ":accepting";
                }

                states.Add(vName, new State(vName, vMarked ? Marking.Marked : Marking.Unmarked));
            }

            if (!componentsReader.ReadToFollowing("EdgeList"))
                throw new Exception("Invalid Format.");

            var edgesReader = componentsReader.ReadSubtree();
            var transitions = new List<Transition>();
            while (edgesReader.ReadToFollowing("Edge"))
            {
                eventsReader = componentsReader.ReadSubtree();

                edgesReader.MoveToAttribute("Source");
                var vSource = edgesReader.Value;
                edgesReader.MoveToAttribute("Target");
                var vTarget = edgesReader.Value;

                while (eventsReader.ReadToFollowing("SimpleIdentifier"))
                {
                    eventsReader.MoveToAttribute("Name");
                    var vEvent = eventsReader.Value;
                    transitions.Add(new Transition(states[vSource], vEventsMap[vEvent], states[vTarget]));
                }
            }

            // Event declarations are module-wide; only edge labels belong to this component.
            var G = FromTransitionList(transitions, states[initial], DName, null);
            if (vKind == "PLANT")
                plants.Add(G);
            else
                specs.Add(G);
        }
    }

    /// <summary>
    /// Loads a single-component automaton from an UltraDES XML file.
    /// </summary>
    /// <param name="filePath">The path of the XML file to read. Must not be <c>null</c>.</param>
    /// <param name="stateName">
    /// <c>true</c> (default) to name each created <see cref="State"/> using the <c>Name</c> attribute of its
    /// <c>&lt;State&gt;</c> element; <c>false</c> to use its <c>Id</c> attribute instead.
    /// </param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> loaded from <paramref name="filePath"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filePath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filePath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file at <paramref name="filePath"/> does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filePath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when read access is denied or <paramref name="filePath"/> refers to a directory.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <exception cref="XmlException">Thrown when the file does not contain well-formed XML.</exception>
    /// <exception cref="FormatException">
    /// Thrown when the XML document violates the UltraDES schema (root element is not <c>&lt;Automaton&gt;</c>;
    /// missing required sections or attributes; duplicate state or event <c>Id</c>; missing or multiple
    /// <c>&lt;InitialState&gt;</c> elements; or initial state or transition referencing an unknown state or event
    /// <c>Id</c>).
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when the XML transitions are nondeterministic.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Loads the XML document via <see cref="XDocument.Load(string)"/> and validates the root
    /// <c>&lt;Automaton Name="..."&gt;</c> structure produced by <see cref="ToXML"/> and
    /// <see cref="ToXMLFile(string)"/>. A state is marked if and only if <c>Marking="Marked"</c>; an event is
    /// controllable if and only if <c>Controllability="Controllable"</c>. Non-initial states with no incident
    /// transitions are omitted by the transition-based constructor.
    /// </para>
    /// <para>
    /// Declared events are retained even if unused. An empty automaton has an empty <c>&lt;InitialState&gt;</c>
    /// element; the historical placeholder <c>Id="0"</c> is also accepted.
    /// </para>
    /// </remarks>
    public static DFA FromXMLFile(string filePath, bool stateName = true) =>
        XMLtoAutomaton(stateName, XDocument.Load(filePath));

    /// <summary>
    /// Parses a single-component automaton from an UltraDES XML string.
    /// </summary>
    /// <param name="xmlStr">A string containing XML-formatted automaton data. Must not be <c>null</c>.</param>
    /// <param name="stateName">
    /// <c>true</c> (default) to name each created <see cref="State"/> using the <c>Name</c> attribute of its
    /// <c>&lt;State&gt;</c> element; <c>false</c> to use its <c>Id</c> attribute instead.
    /// </param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> parsed from <paramref name="xmlStr"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="xmlStr"/> is <c>null</c>.</exception>
    /// <exception cref="XmlException">Thrown when <paramref name="xmlStr"/> is not well-formed XML.</exception>
    /// <exception cref="FormatException">
    /// Thrown when the XML document violates the UltraDES schema (wrong root element, missing required sections or
    /// attributes, duplicate state or event IDs, missing or multiple <c>&lt;InitialState&gt;</c> elements, or
    /// references to unknown state or event IDs).
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when the XML transitions are nondeterministic.
    /// </exception>
    /// <remarks>
    /// Parses <paramref name="xmlStr"/> via <see cref="XDocument.Parse(string)"/> using the same schema and
    /// construction rules as <see cref="FromXMLFile(string, bool)"/>.
    /// </remarks>
    public static DFA FromXMLString(string xmlStr, bool stateName = true) =>
        XMLtoAutomaton(stateName, XDocument.Parse(xmlStr));

    /// <summary>
    /// Converts an XML document into a DFA.
    /// </summary>
    /// <param name="statesName">
    /// If true, state names are used; otherwise, state IDs are used as state names.
    /// </param>
    /// <param name="xmlDoc">The XML document containing automaton data.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/>.</returns>
    private static DFA XMLtoAutomaton(bool statesName, XDocument xmlDoc)
    {
        var root = xmlDoc.Root;
        if (root == null || root.Name.LocalName != "Automaton")
            throw new FormatException(
                $"Invalid XML automaton: the root element must be <Automaton> but it is <{root?.Name.LocalName ?? "(none)"}>.");

        static string Attr(XElement element, string attribute) =>
            element.Attribute(attribute)?.Value
            ?? throw new FormatException($"Invalid XML automaton: <{element.Name.LocalName}> is missing the '{attribute}' attribute.");

        static XElement Section(XElement parent, string name) =>
            parent.Element(name)
            ?? throw new FormatException($"Invalid XML automaton: the <{name}> section is missing.");

        var vName = Attr(root, "Name");

        var vStates = new Dictionary<string, AbstractState>();
        foreach (var s in Section(root, "States").Elements("State"))
        {
            var id = Attr(s, "Id");
            var marking = Attr(s, "Marking");
            var name = Attr(s, "Name");
            if (vStates.ContainsKey(id))
                throw new FormatException($"Invalid XML automaton: duplicated state Id '{id}'.");
            vStates.Add(id, new State(statesName ? name : id, marking == "Marked" ? Marking.Marked : Marking.Unmarked));
        }

        var vEvents = new Dictionary<string, AbstractEvent>();
        foreach (var e in Section(root, "Events").Elements("Event"))
        {
            var id = Attr(e, "Id");
            var name = Attr(e, "Name");
            var controllability = Attr(e, "Controllability");
            if (vEvents.ContainsKey(id))
                throw new FormatException($"Invalid XML automaton: duplicated event Id '{id}'.");
            vEvents.Add(id, new Event(name,
                controllability == "Controllable" ? UltraDES.Controllability.Controllable : UltraDES.Controllability.Uncontrollable));
        }

        var initials = root.Elements("InitialState").ToArray();
        if (initials.Length != 1)
            throw new FormatException($"Invalid XML automaton: expected exactly one <InitialState> but found {initials.Length}.");
        // Older writers emitted Id="0" even when the state set was empty.
        var initialId = initials[0].Attribute("Id")?.Value;
        var empty = vStates.Count == 0 && (initialId == null || initialId == "0");
        AbstractState vInitial = null;
        if (!empty && (initialId == null || !vStates.TryGetValue(initialId, out vInitial)))
            throw new FormatException($"Invalid XML automaton: the initial state Id '{initialId}' does not exist.");

        var vTransitions = new List<Transition>();
        foreach (var t in Section(root, "Transitions").Elements("Transition"))
        {
            var origin = Attr(t, "Origin");
            var trigger = Attr(t, "Trigger");
            var destination = Attr(t, "Destination");
            if (!vStates.TryGetValue(origin, out var o))
                throw new FormatException($"Invalid XML automaton: transition origin state Id '{origin}' does not exist.");
            if (!vEvents.TryGetValue(trigger, out var ev))
                throw new FormatException($"Invalid XML automaton: transition event Id '{trigger}' does not exist.");
            if (!vStates.TryGetValue(destination, out var d))
                throw new FormatException($"Invalid XML automaton: transition destination state Id '{destination}' does not exist.");
            vTransitions.Add(new Transition(o, ev, d));
        }

        return vInitial == null
            ? EmptyFromAlphabet(vName, vEvents.Values.ToArray())
            : FromTransitionList(vTransitions, vInitial, vName, vEvents.Values);
    }

    /// <summary>
    /// Serializes this automaton to a binary file in the UltraDES little-endian binary format (<c>ULDS</c> v1),
    /// readable on all supported runtimes via <see cref="DeserializeAutomaton(string)"/>.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filepath"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when <paramref name="filepath"/> is in an invalid path format.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// <para>
    /// Writes a custom little-endian binary layout beginning with the 4-byte ASCII magic <c>ULDS</c> and a 16-bit
    /// version number (<c>1</c>), followed by the UTF-8 automaton name, the deduplicated event table (standard
    /// <see cref="Event"/> with controllability, <see cref="Epsilon"/>, and <see cref="Empty"/>), the deduplicated
    /// state table (preserving simple <see cref="State"/> and recursively nested <see cref="AbstractCompoundState"/>
    /// hierarchies together with markings), the initial state index (<c>-1</c> if empty), and the transition index
    /// triples. Does not use <c>BinaryFormatter</c> and does not mutate this automaton.
    /// </para>
    /// <para>
    /// Multi-component automata are serialized via their explicit enumerated <see cref="States"/>,
    /// <see cref="Events"/>, and <see cref="Transitions"/> rather than their internal component arrays. Worst-case
    /// time complexity is O(|Q| * |Sigma| * n * log |Sigma| + |delta| + B) across n components (where B is the total
    /// serialized string and compound-state payload size), and space complexity is O(|Q| + |Sigma| + |delta|).
    /// </para>
    /// </remarks>
    public void SerializeAutomaton(string filepath)
    {
        if (filepath is null)
            throw new ArgumentNullException(nameof(filepath));

        var events = new List<AbstractEvent>();
        var eventIndex = new Dictionary<AbstractEvent, int>();
        foreach (var ev in Events)
        {
            if (!eventIndex.ContainsKey(ev))
            {
                eventIndex.Add(ev, events.Count);
                events.Add(ev);
            }
        }

        var states = new List<AbstractState>();
        var stateIndex = new Dictionary<AbstractState, int>();
        foreach (var state in States)
        {
            if (!stateIndex.ContainsKey(state))
            {
                stateIndex.Add(state, states.Count);
                states.Add(state);
            }
        }

        var initialStateIndex = -1;
        var initialState = InitialState;
        if (initialState != null)
        {
            if (!stateIndex.TryGetValue(initialState, out initialStateIndex))
            {
                initialStateIndex = states.Count;
                stateIndex.Add(initialState, initialStateIndex);
                states.Add(initialState);
            }
        }

        var transitions = new List<(int Origin, int Trigger, int Destination)>();
        foreach (var t in Transitions)
        {
            if (!stateIndex.TryGetValue(t.Origin, out var originIdx))
            {
                originIdx = states.Count;
                stateIndex.Add(t.Origin, originIdx);
                states.Add(t.Origin);
            }

            if (!eventIndex.TryGetValue(t.Trigger, out var triggerIdx))
            {
                triggerIdx = events.Count;
                eventIndex.Add(t.Trigger, triggerIdx);
                events.Add(t.Trigger);
            }

            if (!stateIndex.TryGetValue(t.Destination, out var destIdx))
            {
                destIdx = states.Count;
                stateIndex.Add(t.Destination, destIdx);
                states.Add(t.Destination);
            }

            transitions.Add((originIdx, triggerIdx, destIdx));
        }

        using var stream = new FileStream(filepath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream, BinaryUtf8Encoding, leaveOpen: false);

        writer.Write(BinaryMagic);
        writer.Write(BinaryFormatVersion);
        writer.Write(Name ?? string.Empty);

        writer.Write(events.Count);
        foreach (var ev in events)
            WriteBinaryEvent(writer, ev);

        writer.Write(states.Count);
        foreach (var state in states)
            WriteBinaryState(writer, state);

        writer.Write(initialStateIndex);

        writer.Write(transitions.Count);
        foreach (var (origin, trigger, destination) in transitions)
        {
            writer.Write(origin);
            writer.Write(trigger);
            writer.Write(destination);
        }
    }

    /// <summary>
    /// Exports this automaton to a TCT/CTCT ADS text file at the specified path.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <param name="odd">
    /// The starting integer label assigned to controllable events, incremented by 2 for each distinct controllable
    /// event. Should be an odd integer (default <c>1</c>) to satisfy the TCT/CTCT controllability convention.
    /// </param>
    /// <param name="even">
    /// The starting integer label assigned to uncontrollable events, incremented by 2 for each distinct
    /// uncontrollable event. Should be an even integer (default <c>2</c>) to satisfy the TCT/CTCT controllability
    /// convention.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filepath"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// Delegates to
    /// <see cref="ToAdsFile(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{string}, int, int)"/>. Clones and
    /// flattens this automaton internally without mutating the receiver; this automaton must be non-empty
    /// (<see cref="Size"/> &gt; 0). Written as UTF-8 without BOM.
    /// </remarks>
    public void ToAdsFile(string filepath, int odd = 1, int even = 2) =>
        ToAdsFile(new[] { this }, new[] { filepath }, odd, even);

    /// <summary>
    /// Obsolete alias for <see cref="ToFmFile(string)"/>. Exports this automaton in FM text format to disk.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; <c>".fm"</c> is appended if not already present.
    /// </param>
    /// <exception cref="NullReferenceException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is invalid.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or the resolved path refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    [Obsolete("Method ToFM is obsolete and will be removed, use ToFmFile instead.")]
    public void ToFM(string filepath) => ToFmFile(filepath);

    /// <summary>
    /// Exports this automaton in Grail/FM text format and writes it to disk.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; if it does not already end with <c>".fm"</c>
    /// (case-sensitive), <c>".fm"</c> is appended automatically. An existing file at the resolved path is overwritten.
    /// </param>
    /// <exception cref="NullReferenceException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the resolved file path contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or the resolved path refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// <para>
    /// Writes <c>(START) |- &lt;InitialState&gt;</c>, followed by one <c>&lt;Origin&gt; &lt;Trigger&gt; &lt;Destination&gt;</c>
    /// line for each transition in <see cref="Transitions"/>, followed by one <c>&lt;State&gt; -| (FINAL)</c> line for
    /// each state in <see cref="MarkedStates"/>. Does not mutate this automaton. For an empty automaton, only
    /// <c>(START) |- </c> is written.
    /// </para>
    /// <para>
    /// Worst-case time complexity is O(|Q| * |Sigma| * n * log |Sigma|) across n components (streaming directly to the
    /// file), with O(n + |Sigma_u|) auxiliary space.
    /// </para>
    /// </remarks>
    public void ToFmFile(string filepath)
    {
        var G = this;
        filepath = filepath.EndsWith(".fm") ? filepath : filepath + ".fm";

        using var writer = new StreamWriter(filepath, false);
        writer.WriteLine($"(START) |- {G.InitialState}");
        foreach (var (o, ev, d) in G.Transitions)
            writer.WriteLine($"{o} {ev} {d}");
        foreach (var m in G.MarkedStates)
            writer.WriteLine($"{m} -| (FINAL)");
    }

    /// <summary>
    /// Exports a sequence of automata to TCT/CTCT ADS text files using a single shared integer event numbering across
    /// all exported automata.
    /// </summary>
    /// <param name="automata">
    /// The non-empty automata to export, matched positionally with <paramref name="filepaths"/>. Must not be
    /// <c>null</c> and must not contain <c>null</c> or empty (<see cref="Size"/> == 0) automata.
    /// </param>
    /// <param name="filepaths">
    /// The destination file paths corresponding to each automaton in <paramref name="automata"/>. Must not be
    /// <c>null</c>, must have the same length as <paramref name="automata"/>, and must not contain <c>null</c> paths.
    /// Existing files are overwritten.
    /// </param>
    /// <param name="odd">
    /// The starting integer label assigned to controllable events across all automata, incremented by 2 per distinct
    /// controllable event (default <c>1</c>).
    /// </param>
    /// <param name="even">
    /// The starting integer label assigned to uncontrollable events across all automata, incremented by 2 per distinct
    /// uncontrollable event (default <c>2</c>).
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="automata"/>, <paramref name="filepaths"/>, or any file path element is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="automata"/> and <paramref name="filepaths"/> have different counts, or when any
    /// file path is empty or contains invalid path characters.
    /// </exception>
    /// <exception cref="NullReferenceException">
    /// Thrown when an element of <paramref name="automata"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of an output file path does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or a path refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing an output file.</exception>
    /// <remarks>
    /// <para>
    /// Clones and flattens each input automaton into a single-component copy so the input instances are never mutated.
    /// Distinct events across all automata receive consistent integer labels in encounter order (controllable events
    /// from <paramref name="odd"/> in steps of 2; uncontrollable events from <paramref name="even"/> in steps of 2).
    /// Each file is written in UTF-8 without BOM using the TCT ADS layout: header comment, automaton name,
    /// <c>State size</c>, one-per-line <c>Marker states</c>, empty <c>Vocal states</c>, and <c>Transitions</c> triples
    /// using zero-based state indices (with state <c>0</c> as the initial state). Original state and event names are
    /// replaced by integers.
    /// </para>
    /// <para>
    /// Worst-case time complexity is O(sum_i (|Q_i| * |Sigma_i| * n_i * log |Sigma_i| + |delta_i|)) (flattening is
    /// parallelized per state when <see cref="Multicore"/> is <c>true</c>), and auxiliary space complexity is
    /// O(sum_i (|Q_i| + |delta_i|) + |Sigma_total|) (or O(sum_i |Q_i| * |Sigma_i|) when <see cref="UseDiskStorage"/>
    /// is <c>true</c>).
    /// </para>
    /// </remarks>
    public static void ToAdsFile(IEnumerable<DFA> automata, IEnumerable<string> filepaths, int odd = 1, int even = 2)
    {
        if (automata == null) throw new ArgumentNullException(nameof(automata));
        if (filepaths == null) throw new ArgumentNullException(nameof(filepaths));

        var inputs = automata.ToArray();
        var vFilepaths = filepaths.ToArray();
        if (inputs.Length != vFilepaths.Length)
            throw new ArgumentException("The number of automata and the number of file paths must be equal.", nameof(filepaths));

        // Work on flattened copies: the input automata must not be modified.
        var flat = new DFA[inputs.Length];
        for (var i = 0; i < inputs.Length; ++i)
        {
            flat[i] = inputs[i].Clone();
            flat[i].Simplify();
        }

        // Event numbers are shared by all automata of the call: controllable events get odd numbers
        // (starting at `odd`), uncontrollable events even numbers (starting at `even`).
        var vEvents = new Dictionary<AbstractEvent, int>();
        foreach (var e in flat.SelectMany(g => g._eventsUnion))
        {
            if (vEvents.ContainsKey(e)) continue;
            if (!e.IsControllable)
            {
                vEvents.Add(e, even);
                even += 2;
            }
            else
            {
                vEvents.Add(e, odd);
                odd += 2;
            }
        }

        for (var i = 0; i < flat.Length; ++i)
        {
            using var file = new StreamWriter(vFilepaths[i], false, new UTF8Encoding(false));
            WriteAds(file, flat[i], vEvents);
        }
    }

    /// <summary>
    /// Writes a flattened (single component) automaton in the TCT ADS layout: markers one per line, every list
    /// ended by a blank line.
    /// </summary>
    private static void WriteAds(TextWriter file, DFA g, Dictionary<AbstractEvent, int> numbering)
    {
        var states = g._statesList[0];
        file.WriteLine("# UltraDES ADS FILE - LACSED | UFMG");
        file.WriteLine();
        file.WriteLine(g.Name);
        file.WriteLine();
        file.WriteLine("State size (State set will be (0,1....,size-1)):");
        file.WriteLine(states.Length);
        file.WriteLine();
        file.WriteLine("Marker states:");
        for (var s = 0; s < states.Length; ++s)
            if (states[s].IsMarked)
                file.WriteLine(s);
        file.WriteLine(); // the (possibly empty) marker list ends with a blank line
        file.WriteLine("Vocal states:");
        file.WriteLine();
        file.WriteLine("Transitions:");
        for (var s = 0; s < states.Length; ++s)
            foreach (var t in g._adjacencyList[0][s])
                file.WriteLine($"{s,-5} {numbering[g._eventsUnion[t.e]],-3} {t.s,-5}");
    }

    /// <summary>
    /// Exports this automaton in FSM text format and writes it to disk.
    /// </summary>
    /// <param name="fileName">
    /// The destination file path, or <c>null</c> to use <see cref="Name"/>. Any <c>'|'</c> character in the path is
    /// replaced with <c>'_'</c>, and <c>".fsm"</c> is appended if not already present (case-sensitive). An existing
    /// file at the resolved path is overwritten.
    /// </param>
    /// <exception cref="NullReferenceException">
    /// Thrown when both <paramref name="fileName"/> and <see cref="Name"/> are <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the resolved file path contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of the resolved file path does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or the resolved path refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// <para>
    /// Writes <see cref="Size"/> followed by a blank line, then one block per state starting with
    /// <see cref="InitialState"/>: a tab-separated header (<c>state</c>, <c>1</c>/<c>0</c> marking, outgoing
    /// transition count) and one tab-separated line per transition (<c>trigger</c>, <c>destination</c>,
    /// <c>c</c>/<c>uc</c> controllability, and <c>o</c> for observability), separated by blank lines with <c>\n</c>
    /// line endings. For an empty automaton, only <c>0\n\n</c> is written. Does not mutate this automaton.
    /// </para>
    /// <para>
    /// Worst-case time complexity is O(|Q| * |Sigma| * n * log |Sigma|) across n components, and auxiliary space
    /// complexity is O(n + |Sigma|) because states are streamed directly to the file.
    /// </para>
    /// </remarks>
    public void ToFsmFile(string fileName = null)
    {
        fileName ??= Name;
        fileName = fileName.Replace('|', '_');
        if (!fileName.EndsWith(".fsm"))
            fileName += ".fsm";

        using var writer = new StreamWriter(fileName);
        AutomatonToFsm(writer);
        writer.Close();
    }

    /// <summary>
    /// Gets an FSM-formatted string representation of this automaton.
    /// </summary>
    /// <value>
    /// A newly built FSM string starting with <see cref="Size"/> and a blank line, followed by tab-separated state and
    /// transition blocks using <c>\n</c> line endings with <see cref="InitialState"/> emitted first (or <c>"0\n\n"</c>
    /// if this automaton is empty).
    /// </value>
    /// <remarks>
    /// Not cached; regenerated on every access without mutating this automaton. Uses the same layout as
    /// <see cref="ToFsmFile(string)"/>, always emitting <c>"o"</c> as the fourth (observability) transition field.
    /// Worst-case time complexity is O(|Q| * |Sigma| * n * log |Sigma|) across n components, and space complexity is
    /// O(|Q| + |delta|) for the resulting string.
    /// </remarks>
    public string ToFsm
    {
        get
        {
            using var writer = new StringWriter();
            AutomatonToFsm(writer);
            return writer.ToString();
        }
    }

    /// <summary>
    /// Writes the automaton in FSM format to the specified stream writer.
    /// </summary>
    /// <param name="writer">The stream writer to output FSM data.</param>
    private void AutomatonToFsm(TextWriter writer)
    {
        int n = _statesList.Count;
        var pos = new int[n];
        writer.Write($"{Size}\n\n");

        // Local function to write a state and its transitions.
        var writeState = new Action<AbstractState, Transition[]>((s, transitions) =>
        {
            writer.Write($"{s}\t{(s.IsMarked ? 1 : 0)}\t{transitions.Length}\n");
            foreach (var t in transitions)
                writer.Write($"{t.Trigger}\t{t.Destination}\t{(t.Trigger.IsControllable ? "c" : "uc")}\to\n");
            writer.Write("\n");
        });

        if (IsEmpty())
            return;

        if (_validStates != null)
        {
            writeState(ComposeState(pos), GetTransitionsFromState(pos).ToArray());
            foreach (var sT in _validStates)
            {
                sT.Key.Get(pos, _bits, _maxSize);
                for (var i = 0; i < n; ++i)
                {
                    if (pos[i] == 0)
                        continue;
                    writeState(ComposeState(pos), GetTransitionsFromState(pos).ToArray());
                    break;
                }
            }
        }
        else
        {
            do
                writeState(ComposeState(pos), GetTransitionsFromState(pos).ToArray());
            while (IncrementPosition(pos));
        }
    }

    /// <summary>
    /// Exports plant and specification automata into a Waters/Supremica Wmod XML file.
    /// </summary>
    /// <param name="filename">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <param name="plants">
    /// The plant automata to write as <c>SimpleComponent</c> elements with <c>Kind="PLANT"</c>. Must not be
    /// <c>null</c> and must not contain <c>null</c> elements; enumerated twice.
    /// </param>
    /// <param name="specifications">
    /// The specification automata to write as <c>SimpleComponent</c> elements with <c>Kind="SPEC"</c>. Must not be
    /// <c>null</c> and must not contain <c>null</c> elements; enumerated twice.
    /// </param>
    /// <param name="moduleName">
    /// The value written to the <c>Name</c> attribute of the root <c>&lt;Module&gt;</c> element (default
    /// <c>"UltraDES"</c>).
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="filename"/>, <paramref name="plants"/>, or <paramref name="specifications"/> is
    /// <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filename"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="NullReferenceException">
    /// Thrown when an element of <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filename"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filename"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// <para>
    /// Writes a standalone, tab-indented, CRLF-delimited UTF-8 XML document in the Waters module namespace
    /// (<c>http://waters.sourceforge.net/xsd/module</c>), declaring <c>:accepting</c> and <c>:forbidden</c>
    /// propositions together with the union of events across all plants and specifications, followed by each
    /// automaton's nodes (marking initial states with <c>Initial="true"</c> and marked states with
    /// <c>:accepting</c>) and edges. Does not mutate the input automata.
    /// </para>
    /// <para>
    /// Both <paramref name="plants"/> and <paramref name="specifications"/> are iterated twice (once to build the
    /// event union and once to emit components).
    /// </para>
    /// <para>
    /// Worst-case time complexity across M total automata is
    /// O(M * |Sigma_total| + sum_i |Q_i| * |Sigma_i| * n_i * log |Sigma_i|), and auxiliary space complexity is
    /// O(|Sigma_total| + max_i (n_i + |Sigma_{u,i}|)).
    /// </para>
    /// </remarks>
    public static void ToWmodFile(string filename, IEnumerable<DFA> plants, IEnumerable<DFA> specifications, string moduleName = "UltraDES")
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\r\n"
        };

        using (var writer = XmlWriter.Create(filename, settings))
            AutomatonToWmod(plants, specifications, moduleName, writer);
    }

    /// <summary>
    /// Serializes plant and specification automata into a Waters/Supremica Wmod XML string.
    /// </summary>
    /// <param name="plants">
    /// The plant automata to emit with <c>Kind="PLANT"</c>. Must not be <c>null</c> and must not contain <c>null</c>
    /// elements; enumerated twice.
    /// </param>
    /// <param name="specifications">
    /// The specification automata to emit with <c>Kind="SPEC"</c>. Must not be <c>null</c> and must not contain
    /// <c>null</c> elements; enumerated twice.
    /// </param>
    /// <param name="moduleName">
    /// The value written to the <c>Name</c> attribute of the root <c>&lt;Module&gt;</c> element (default
    /// <c>"UltraDES"</c>).
    /// </param>
    /// <returns>
    /// A newly constructed, tab-indented, CRLF-delimited Wmod XML string (with a UTF-16 XML declaration) representing
    /// the module.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="NullReferenceException">
    /// Thrown when an element of <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <remarks>
    /// Uses the same Wmod XML structure as <see cref="ToWmodFile"/> without mutating the input automata.
    /// Enumerates both <paramref name="plants"/> and <paramref name="specifications"/> twice. Worst-case time complexity across M
    /// total automata is O(M * |Sigma_total| + sum_i |Q_i| * |Sigma_i| * n_i * log |Sigma_i|), and space complexity is
    /// O(|Sigma_total| + sum_i (|Q_i| + |delta_i|)) for the output string.
    /// </remarks>
    public static string ToWmodString(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, string moduleName = "UltraDES")
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\r\n"
        };

        var xmlStr = new StringBuilder();
        using (var writer = XmlWriter.Create(xmlStr, settings))
            AutomatonToWmod(plants, specifications, moduleName, writer);

        return xmlStr.ToString();
    }

    /// <summary>
    /// Writes automata data in Wmod XML format to the specified XML writer.
    /// </summary>
    /// <param name="plants">A collection of plant automata.</param>
    /// <param name="specifications">A collection of specification automata.</param>
    /// <param name="moduleName">The module name to assign.</param>
    /// <param name="writer">The XML writer to output Wmod data.</param>
    private static void AutomatonToWmod(IEnumerable<DeterministicFiniteAutomaton> plants, IEnumerable<DeterministicFiniteAutomaton> specifications, string moduleName, XmlWriter writer)
    {
        writer.WriteStartDocument(true);
        writer.WriteStartElement("Module", "http://waters.sourceforge.net/xsd/module");
        writer.WriteAttributeString("Name", moduleName);
        writer.WriteAttributeString("xmlns", "ns2", null, "http://waters.sourceforge.net/xsd/base");

        writer.WriteElementString("ns2", "Comment", null, "By UltraDES");

        writer.WriteStartElement("EventDeclList");

        // Write predefined events.
        writer.WriteStartElement("EventDecl");
        writer.WriteAttributeString("Kind", "PROPOSITION");
        writer.WriteAttributeString("Name", ":accepting");
        writer.WriteEndElement();
        writer.WriteStartElement("EventDecl");
        writer.WriteAttributeString("Kind", "PROPOSITION");
        writer.WriteAttributeString("Name", ":forbidden");
        writer.WriteEndElement();

        var vEvents = new List<AbstractEvent>();
        vEvents = plants.Aggregate(vEvents, (current, v_plant) => current.Union(v_plant.Events).ToList());
        vEvents = specifications.Aggregate(vEvents, (current, v_spec) => current.Union(v_spec.Events).ToList());

        foreach (var vEvent in vEvents)
        {
            writer.WriteStartElement("EventDecl");
            writer.WriteAttributeString("Kind", vEvent.IsControllable ? "CONTROLLABLE" : "UNCONTROLLABLE");
            writer.WriteAttributeString("Name", vEvent.ToString());
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // End EventDeclList

        writer.WriteStartElement("ComponentList");

        // Local function to add an automaton to the XML.
        void AddAutomaton(DFA G, string kind, XmlWriter w)
        {
            w.WriteStartElement("SimpleComponent");
            w.WriteAttributeString("Kind", kind);
            w.WriteAttributeString("Name", G.Name);
            w.WriteStartElement("Graph");
            w.WriteStartElement("NodeList");
            foreach (var state in G.States)
            {
                w.WriteStartElement("SimpleNode");
                w.WriteAttributeString("Name", state.ToString());
                if (state == G.InitialState)
                    writer.WriteAttributeString("Initial", "true");

                if (state.IsMarked)
                {
                    writer.WriteStartElement("EventList");
                    writer.WriteStartElement("SimpleIdentifier");
                    writer.WriteAttributeString("Name", ":accepting");
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement(); // End NodeList

            writer.WriteStartElement("EdgeList");
            foreach (var t in G.Transitions)
            {
                writer.WriteStartElement("Edge");
                writer.WriteAttributeString("Source", t.Origin.ToString());
                writer.WriteAttributeString("Target", t.Destination.ToString());
                writer.WriteStartElement("LabelBlock");
                writer.WriteStartElement("SimpleIdentifier");
                writer.WriteAttributeString("Name", t.Trigger.ToString());
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
            }
            writer.WriteEndElement(); // End EdgeList

            writer.WriteEndElement(); // End Graph
            writer.WriteEndElement(); // End SimpleComponent
        }

        foreach (var plant in plants)
            AddAutomaton(plant, "PLANT", writer);
        foreach (var spec in specifications)
            AddAutomaton(spec, "SPEC", writer);

        writer.WriteEndElement(); // End ComponentList
        writer.WriteEndElement(); // End Module
        writer.WriteEndDocument();
    }

    /// <summary>
    /// Writes this automaton to an XML file in the UltraDES XML schema.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filepath"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// <para>
    /// Writes a UTF-8, tab-indented, CRLF-delimited XML document using the same schema as <see cref="ToXML"/>, readable back via
    /// <see cref="FromXMLFile(string, bool)"/>. Does not mutate this automaton.
    /// </para>
    /// <para>
    /// Worst-case time complexity is O(|Q| * |Sigma| * n * log |Sigma|) across n components, and auxiliary space complexity is
    /// O(|Q| + |Sigma|) for the state and event ID dictionaries.
    /// </para>
    /// </remarks>
    public void ToXMLFile(string filepath)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\r\n"
        };

        using (var writer = XmlWriter.Create(filepath, settings))
            AutomatonToXML(writer);
    }

    /// <summary>
    /// Writes the XML representation of the automaton using the provided XML writer.
    /// </summary>
    /// <param name="writer">The XML writer used to output the automaton data.</param>
    private void AutomatonToXML(XmlWriter writer)
    {
        writer.WriteStartElement("Automaton");
        writer.WriteAttributeString("Name", Name);

        writer.WriteStartElement("States");
        var stateDic = new Dictionary<AbstractState, int>();
        int idState = 0;
        foreach (var state in States)
        {
            stateDic.Add(state, idState++);
            writer.WriteStartElement("State");
            writer.WriteAttributeString("Name", state.ToString());
            writer.WriteAttributeString("Marking", state.Marking.ToString());
            writer.WriteAttributeString("Id", stateDic[state].ToString());
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // End States

        writer.WriteStartElement("InitialState");
        var initial = InitialState;
        if (initial != null)
            writer.WriteAttributeString("Id", stateDic[initial].ToString());
        writer.WriteEndElement();

        writer.WriteStartElement("Events");
        var eventDic = new Dictionary<AbstractEvent, int>();
        int idEvent = 0;
        foreach (var ev in Events)
        {
            eventDic.Add(ev, idEvent++);
            writer.WriteStartElement("Event");
            writer.WriteAttributeString("Name", ev.ToString());
            writer.WriteAttributeString("Controllability", ev.Controllability.ToString());
            writer.WriteAttributeString("Id", eventDic[ev].ToString());
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // End Events

        writer.WriteStartElement("Transitions");
        foreach (var t in Transitions)
        {
            writer.WriteStartElement("Transition");
            writer.WriteAttributeString("Origin", stateDic[t.Origin].ToString());
            writer.WriteAttributeString("Trigger", eventDic[t.Trigger].ToString());
            writer.WriteAttributeString("Destination", stateDic[t.Destination].ToString());
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // End Transitions

        writer.WriteEndElement(); // End Automaton
    }

    /// <summary>
    /// Serializes one or more automata as a JSON array and writes the result to a file.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <param name="automata">
    /// The automata to serialize. Must not be <c>null</c> and must not contain <c>null</c> elements; an empty array
    /// writes <c>"[]"</c>.
    /// </param>
    /// <exception cref="NullReferenceException">
    /// Thrown when <paramref name="automata"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filepath"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// Delegates to <see cref="ToJsonFile(string, IEnumerable{DeterministicFiniteAutomaton})"/>.
    /// </remarks>
    public static void ToJsonFile(string filepath, params DFA[] automata) =>
        ToJsonFile(filepath, (IEnumerable<DFA>)automata);

    /// <summary>
    /// Serializes a sequence of automata as an indented JSON array and writes it to a file.
    /// </summary>
    /// <param name="filepath">
    /// The destination file path. Must not be <c>null</c>; an existing file at this path is overwritten.
    /// </param>
    /// <param name="automata">
    /// The automata to serialize. Must not be <c>null</c> and must not contain <c>null</c> elements; an empty sequence
    /// writes <c>"[]"</c>.
    /// </param>
    /// <exception cref="NullReferenceException">
    /// Thrown when <paramref name="automata"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when write access is denied or <paramref name="filepath"/> refers to a directory or read-only file.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while creating or writing the file.</exception>
    /// <remarks>
    /// Streams the same JSON as <see cref="ToJsonString(IEnumerable{DeterministicFiniteAutomaton})"/> directly
    /// to the file as UTF-8 without BOM. Does not mutate the input automata.
    /// </remarks>
    public static void ToJsonFile(string filepath, IEnumerable<DFA> automata)
    {
        using var sw = new StreamWriter(filepath, false);
        WriteJsonAutomata(sw, automata);
    }

    /// <summary>
    /// Serializes one or more automata into an indented JSON array string.
    /// </summary>
    /// <param name="automata">
    /// The automata to serialize. Must not be <c>null</c> and must not contain <c>null</c> elements; an empty array
    /// produces <c>"[]"</c>.
    /// </param>
    /// <returns>
    /// A formatted JSON array string containing one JSON object per automaton, readable back via
    /// <see cref="FromJsonString(string)"/>.
    /// </returns>
    /// <exception cref="NullReferenceException">
    /// Thrown when <paramref name="automata"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <remarks>
    /// Delegates to <see cref="ToJsonString(IEnumerable{DeterministicFiniteAutomaton})"/>.
    /// </remarks>
    public static string ToJsonString(params DFA[] automata) =>
        ToJsonString((IEnumerable<DFA>)automata);

    /// <summary>
    /// Serializes a sequence of automata into an indented JSON array string in the UltraDES JSON schema.
    /// </summary>
    /// <param name="automata">
    /// The automata to serialize. Must not be <c>null</c> and must not contain <c>null</c> elements; an empty sequence
    /// produces <c>"[]"</c>.
    /// </param>
    /// <returns>
    /// A formatted JSON array string containing one object per automaton with properties <c>name</c>, <c>states</c>,
    /// <c>initial_state</c>, <c>events</c>, and <c>transitions</c> (or <c>"[]"</c> if <paramref name="automata"/> is
    /// empty).
    /// </returns>
    /// <exception cref="NullReferenceException">
    /// Thrown when <paramref name="automata"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <remarks>
    /// <para>
    /// For each automaton, assigns sequential zero-based integer IDs to <see cref="States"/> and
    /// <see cref="Events"/>, records <c>marking</c> as <c>"marked"</c>/<c>"unmarked"</c> and <c>controllability</c> as
    /// <c>"controllable"</c>/<c>"uncontrollable"</c>, stores <c>initial_state</c> as the state index (<c>null</c> if the
    /// automaton is empty), and emits each transition by looking up its origin, trigger, and destination indices. Does
    /// not mutate the input automata.
    /// </para>
    /// <para>
    /// Apart from enumeration and the output text, writing uses O(|Q| + |Sigma|) auxiliary space per automaton
    /// and an expected constant number of dictionary lookups per transition.
    /// </para>
    /// </remarks>
    public static string ToJsonString(IEnumerable<DFA> automata)
    {
        using var output = new StringWriter();
        WriteJsonAutomata(output, automata);
        return output.ToString();
    }

    private static void WriteJsonAutomata(TextWriter output, IEnumerable<DFA> automata)
    {
        using var writer = new JsonTextWriter(output) { Formatting = Newtonsoft.Json.Formatting.Indented };
        writer.WriteStartArray();
        foreach (var automaton in automata)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("name");
            writer.WriteValue(automaton.Name);

            var stateIndex = new Dictionary<AbstractState, int>();
            writer.WritePropertyName("states");
            writer.WriteStartArray();
            foreach (var state in automaton.States)
            {
                var id = stateIndex.Count;
                stateIndex.Add(state, id);
                writer.WriteStartObject();
                writer.WritePropertyName("name");
                writer.WriteValue(state.ToString());
                writer.WritePropertyName("marking");
                writer.WriteValue(state.IsMarked ? "marked" : "unmarked");
                writer.WritePropertyName("id");
                writer.WriteValue(id);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WritePropertyName("initial_state");
            var initial = automaton.InitialState;
            if (initial == null) writer.WriteNull();
            else writer.WriteValue(stateIndex[initial]);

            var eventIndex = new Dictionary<AbstractEvent, int>();
            writer.WritePropertyName("events");
            writer.WriteStartArray();
            foreach (var ev in automaton.Events)
            {
                var id = eventIndex.Count;
                eventIndex.Add(ev, id);
                writer.WriteStartObject();
                writer.WritePropertyName("name");
                writer.WriteValue(ev.ToString());
                writer.WritePropertyName("controllability");
                writer.WriteValue(ev.IsControllable ? "controllable" : "uncontrollable");
                writer.WritePropertyName("id");
                writer.WriteValue(id);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WritePropertyName("transitions");
            writer.WriteStartArray();
            foreach (var transition in automaton.Transitions)
            {
                writer.WriteStartObject();
                writer.WritePropertyName("origin");
                writer.WriteValue(stateIndex[transition.Origin]);
                writer.WritePropertyName("trigger");
                writer.WriteValue(eventIndex[transition.Trigger]);
                writer.WritePropertyName("destination");
                writer.WriteValue(stateIndex[transition.Destination]);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    /// <summary>
    /// Eagerly parses a sequence of single-component automata from an UltraDES JSON array string.
    /// </summary>
    /// <param name="jsonStr">
    /// A JSON string whose root value is an array of automaton objects as produced by
    /// <see cref="ToJsonString(IEnumerable{DeterministicFiniteAutomaton})"/>. Must not be <c>null</c>.
    /// </param>
    /// <returns>
    /// A newly materialized <see cref="List{T}"/> (returned as <see cref="IEnumerable{T}"/>) of single-component
    /// <see cref="DeterministicFiniteAutomaton"/> instances in array order, or an empty collection if
    /// <paramref name="jsonStr"/> is <c>"[]"</c>. Execution is eager, not deferred.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="jsonStr"/> is <c>null</c>.</exception>
    /// <exception cref="Newtonsoft.Json.JsonReaderException">
    /// Thrown when <paramref name="jsonStr"/> is not valid JSON or its root token is not a JSON array.
    /// </exception>
    /// <exception cref="FormatException">
    /// Thrown when any automaton object is missing a required property (<c>name</c>, <c>states</c>, <c>events</c>,
    /// <c>initial_state</c>, <c>transitions</c>, or element fields), has a non-array collection property, has a
    /// non-integer ID, or references an unknown state or event ID.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when any parsed automaton defines nondeterministic transitions.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Parses and validates the entire JSON input immediately before returning. A state is marked if and only if its
    /// <c>marking</c> value is <c>"marked"</c>; an event is controllable if and only if its <c>controllability</c>
    /// value is <c>"controllable"</c>. Duplicate state or event IDs within an automaton overwrite earlier entries.
    /// Unused events are retained; non-initial states with no incident transitions are omitted. Empty automata
    /// accept either <c>null</c> or the historical <c>-1</c> for <c>initial_state</c>.
    /// </para>
    /// <para>
    /// The reader processes one automaton at a time, retaining its ID tables and transition references
    /// until all properties are available. Property order does not matter.
    /// </para>
    /// </remarks>
    public static IEnumerable<DFA> FromJsonString(string jsonStr)
    {
        using var input = new StringReader(jsonStr);
        return ReadJsonAutomata(input);
    }

    private static List<DFA> ReadJsonAutomata(TextReader input)
    {
        using var reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None };
        if (NextJsonToken(reader) != JsonToken.StartArray)
            throw new JsonReaderException("Expected a JSON array of automata.");

        var result = new List<DFA>();
        while (ReadJsonObjectStart(reader))
            result.Add(JsonToAutomaton(reader));

        // Consume trailing comments and let JsonTextReader reject any additional content.
        while (reader.Read()) { }
        return result;
    }

    private static JsonToken NextJsonToken(JsonTextReader reader)
    {
        while (reader.Read())
            if (reader.TokenType != JsonToken.Comment) return reader.TokenType;
        throw new JsonReaderException("Unexpected end of JSON input.");
    }

    private static bool ReadJsonObjectStart(JsonTextReader reader) => NextJsonToken(reader) switch
    {
        JsonToken.StartObject => true,
        JsonToken.EndArray => false,
        _ => throw new FormatException("Invalid JSON automaton: expected an object in the array.")
    };

    // Leave the reader on the property's value, or on EndObject when there are no more properties.
    private static string ReadJsonProperty(JsonTextReader reader)
    {
        if (NextJsonToken(reader) == JsonToken.EndObject) return null;
        if (reader.TokenType != JsonToken.PropertyName)
            throw new JsonReaderException("Expected a JSON property name.");
        var property = (string)reader.Value;
        NextJsonToken(reader);
        return property;
    }

    private static FormatException MissingJsonProperty(string property) =>
        new($"Invalid JSON automaton: missing property '{property}'.");

    private static int ReadJsonId(JsonTextReader reader, string property)
    {
        if (reader.Value is long number && number >= int.MinValue && number <= int.MaxValue)
            return (int)number;
        if (reader.Value is string text && int.TryParse(text, out var id)) return id;
        throw new FormatException($"Invalid JSON automaton: property '{property}' must be an integer.");
    }

    private static string ReadJsonText(JsonTextReader reader)
    {
        if (reader.TokenType is JsonToken.StartObject or JsonToken.StartArray or JsonToken.StartConstructor)
            throw new FormatException("Invalid JSON automaton: expected a scalar value.");
        return reader.Value?.ToString() ?? string.Empty;
    }

    private static Dictionary<int, T> ReadJsonDeclarations<T>(JsonTextReader reader, string attribute,
        Func<string, string, T> create)
    {
        var declarations = new Dictionary<int, T>();
        while (ReadJsonObjectStart(reader))
        {
            int? id = null;
            string name = null, value = null;
            while (ReadJsonProperty(reader) is string property)
            {
                if (property == "id") id = ReadJsonId(reader, property);
                else if (property == "name") name = ReadJsonText(reader);
                else if (property == attribute) value = ReadJsonText(reader);
                else reader.Skip();
            }
            declarations[id ?? throw MissingJsonProperty("id")] = create(
                name ?? throw MissingJsonProperty("name"), value ?? throw MissingJsonProperty(attribute));
        }
        return declarations;
    }

    private static List<(int Origin, int Trigger, int Destination)> ReadJsonTransitions(JsonTextReader reader)
    {
        var transitions = new List<(int, int, int)>();
        while (ReadJsonObjectStart(reader))
        {
            int? origin = null, trigger = null, destination = null;
            while (ReadJsonProperty(reader) is string property)
            {
                switch (property)
                {
                    case "origin": origin = ReadJsonId(reader, property); break;
                    case "trigger": trigger = ReadJsonId(reader, property); break;
                    case "destination": destination = ReadJsonId(reader, property); break;
                    default: reader.Skip(); break;
                }
            }
            transitions.Add((origin ?? throw MissingJsonProperty("origin"),
                trigger ?? throw MissingJsonProperty("trigger"),
                destination ?? throw MissingJsonProperty("destination")));
        }
        return transitions;
    }

    private static DFA JsonToAutomaton(JsonTextReader reader)
    {
        string name = null;
        int? initialId = null;
        var hasInitial = false;
        Dictionary<int, AbstractState> states = null;
        Dictionary<int, AbstractEvent> events = null;
        List<(int Origin, int Trigger, int Destination)> pending = null;

        while (ReadJsonProperty(reader) is string property)
        {
            if (property is ("states" or "events" or "transitions") && reader.TokenType != JsonToken.StartArray)
                throw new FormatException($"Invalid JSON automaton: property '{property}' must be an array.");

            switch (property)
            {
                case "name":
                    name = ReadJsonText(reader);
                    break;
                case "initial_state":
                    hasInitial = true;
                    initialId = reader.TokenType == JsonToken.Null ? null : ReadJsonId(reader, property);
                    break;
                case "states":
                    states = ReadJsonDeclarations<AbstractState>(reader, "marking", (label, marking) =>
                        new State(label, marking == "marked" ? Marking.Marked : Marking.Unmarked));
                    break;
                case "events":
                    events = ReadJsonDeclarations<AbstractEvent>(reader, "controllability", (label, controllability) =>
                        new Event(label, controllability == "controllable"
                            ? UltraDES.Controllability.Controllable
                            : UltraDES.Controllability.Uncontrollable));
                    break;
                case "transitions":
                    pending = ReadJsonTransitions(reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        if (name == null) throw MissingJsonProperty("name");
        if (states == null) throw MissingJsonProperty("states");
        if (events == null) throw MissingJsonProperty("events");
        if (!hasInitial) throw MissingJsonProperty("initial_state");
        if (pending == null) throw MissingJsonProperty("transitions");

        // Older writers used -1 for an empty automaton. It is still a valid ID in a non-empty one.
        if (states.Count == 0 && pending.Count == 0 && (initialId == null || initialId == -1))
            return EmptyFromAlphabet(name, events.Values.ToArray());

        AbstractState Lookup(int id) => states.TryGetValue(id, out var state)
            ? state : throw new FormatException($"Invalid JSON automaton: unknown state id {id}.");

        var initial = Lookup(initialId ?? throw new FormatException("Invalid JSON automaton: expected an initial state ID."));
        var transitions = new List<Transition>(pending.Count);
        foreach (var (origin, trigger, destination) in pending)
        {
            if (!events.TryGetValue(trigger, out var ev))
                throw new FormatException($"Invalid JSON automaton: unknown event id {trigger}.");
            transitions.Add(new Transition(Lookup(origin), ev, Lookup(destination)));
        }
        return FromTransitionList(transitions, initial, name, events.Values);
    }

    /// <summary>
    /// Loads and eagerly parses a sequence of single-component automata from an UltraDES JSON file.
    /// </summary>
    /// <param name="filepath">The path of the JSON file to read. Must not be <c>null</c>.</param>
    /// <returns>
    /// A newly materialized <see cref="List{T}"/> (returned as <see cref="IEnumerable{T}"/>) of single-component
    /// <see cref="DeterministicFiniteAutomaton"/> instances in array order, or an empty collection if the file contains
    /// <c>"[]"</c>. Execution is eager, not deferred.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="filepath"/> is empty, whitespace-only, or contains invalid path characters.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file at <paramref name="filepath"/> does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">
    /// Thrown when a directory component of <paramref name="filepath"/> does not exist.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when read access is denied or <paramref name="filepath"/> refers to a directory.
    /// </exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs while opening or reading the file.</exception>
    /// <exception cref="Newtonsoft.Json.JsonReaderException">
    /// Thrown when the file does not contain valid JSON or its root token is not a JSON array.
    /// </exception>
    /// <exception cref="FormatException">
    /// Thrown when any automaton entry violates the UltraDES JSON schema or references an unknown state or event ID.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown when any parsed automaton defines nondeterministic transitions.
    /// </exception>
    /// <remarks>
    /// Streams the file through the same eager parser as <see cref="FromJsonString(string)"/> without
    /// retaining the full JSON text.
    /// </remarks>
    public static IEnumerable<DFA> FromJsonFile(string filepath)
    {
        using var sr = new StreamReader(filepath);
        return ReadJsonAutomata(sr);
    }
}
