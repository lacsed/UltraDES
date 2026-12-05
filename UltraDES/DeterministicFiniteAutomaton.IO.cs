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
using Newtonsoft.Json.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Partial implementation of the <see cref="DeterministicFiniteAutomaton"/> class that handles
/// serialization, deserialization, and conversion of automata to/from various formats (XML, ADS, FSM, Wmod, and JSON).
/// This class cannot be inherited.
/// </summary>
partial class DeterministicFiniteAutomaton
{
    static DeterministicFiniteAutomaton()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Gets an XML string representation of the automaton.
    /// </summary>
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
    /// Deserializes an automaton from a binary file. The format is detected automatically: files written by
    /// <see cref="SerializeAutomaton(string)"/> use the UltraDES binary format (<c>ULDS</c> v1), and files written by
    /// older versions of UltraDES with <c>BinaryFormatter</c> are read transparently.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Legacy files are never deserialized with <c>BinaryFormatter</c>, which is insecure and unavailable by default
    /// in .NET 8 and removed from .NET 9: the stream is parsed with the safe MS-NRBF reader
    /// (<c>System.Formats.Nrbf.NrbfDecoder</c>) and the automaton is rebuilt only from an allow-list of types, so
    /// reading works on every supported runtime without any compatibility switch. See [MS-NRBF]: .NET Remoting:
    /// Binary Format Data Structure (Microsoft Open Specifications) and the .NET "BinaryFormatter migration guide".
    /// </para>
    /// <para>Time and memory are linear in the file size.</para>
    /// </remarks>
    /// <param name="filepath">The path of the file to deserialize.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the file.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="NotSupportedException">Thrown when the file uses an unsupported <c>ULDS</c> format version.</exception>
    /// <exception cref="InvalidDataException">
    /// Thrown when the file does not contain a valid <c>ULDS</c> or legacy payload, is truncated or corrupted, or a
    /// legacy payload refers to a type that is not allowed.
    /// </exception>
    /// <exception cref="FileNotFoundException">Thrown when the file does not exist.</exception>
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
    /// Serializes the automaton into a binary file using <c>BinaryFormatter</c>, exactly as versions of UltraDES
    /// before the <c>ULDS</c> format did with <c>SerializeAutomaton</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>BinaryFormatter</c> is insecure and obsolete. On .NET 8 it is disabled unless the application sets
    /// <c>EnableUnsafeBinaryFormatterSerialization</c> to <c>true</c>; on .NET 9 and later the runtime implementation
    /// was removed, so this method throws <see cref="NotSupportedException"/> unless the application references the
    /// <c>System.Runtime.Serialization.Formatters</c> compatibility package and enables the same switch.
    /// Use <see cref="SerializeAutomaton(string)"/>; its files can be read back with
    /// <see cref="DeserializeAutomaton(string)"/> on every runtime.
    /// </para>
    /// <para>Time and memory are linear in the size of the object graph of the automaton.</para>
    /// </remarks>
    /// <param name="filepath">The file path where the automaton will be saved.</param>
    /// <exception cref="NotSupportedException"><c>BinaryFormatter</c> is disabled or not available on the current runtime.</exception>
    [Obsolete("BinaryFormatter is insecure and unsupported on .NET 9 and later; SerializeAutomatonLegacy will be removed in a future version; use SerializeAutomaton instead.")]
    public void SerializeAutomatonLegacy(string filepath)
    {
        if (filepath is null)
            throw new ArgumentNullException(nameof(filepath));

        IFormatter formatter = new BinaryFormatter();
        using Stream stream = new FileStream(filepath, FileMode.Create, FileAccess.Write, FileShare.None);
        formatter.Serialize(stream, this);
    }

    /// <summary>
    /// Deserializes an automaton from a binary file with <c>BinaryFormatter</c>, exactly as versions of UltraDES
    /// before the <c>ULDS</c> format did with <c>DeserializeAutomaton</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>BinaryFormatter</c> must never be used on untrusted data. On .NET 8 it is disabled unless the application
    /// sets <c>EnableUnsafeBinaryFormatterSerialization</c> to <c>true</c>, and on .NET 9 and later it is only
    /// available through the <c>System.Runtime.Serialization.Formatters</c> compatibility package.
    /// <see cref="DeserializeAutomaton(string)"/> reads the same legacy files without <c>BinaryFormatter</c>, on
    /// every runtime, and also reads <c>ULDS</c> files.
    /// </para>
    /// <para>Time and memory are linear in the file size.</para>
    /// </remarks>
    /// <param name="filepath">The path of the file to deserialize.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the file.</returns>
    /// <exception cref="NotSupportedException"><c>BinaryFormatter</c> is disabled or not available on the current runtime.</exception>
    /// <exception cref="System.Runtime.Serialization.SerializationException">The file is not a valid <c>BinaryFormatter</c> stream.</exception>
    [Obsolete("BinaryFormatter is insecure and unsupported on .NET 9 and later; DeserializeAutomatonLegacy will be removed in a future version; use DeserializeAutomaton instead (it also reads legacy files).")]
    public static DFA DeserializeAutomatonLegacy(string filepath)
    {
        if (filepath is null)
            throw new ArgumentNullException(nameof(filepath));

        IFormatter formatter = new BinaryFormatter();
        using Stream stream = new FileStream(filepath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return (DFA)formatter.Deserialize(stream);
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

        if (stateCount == 0)
            return new DFA(0) { Name = name, _eventsUnion = events, Size = 0 };

        return new DFA(transitions, states[initialStateIndex], name);
    }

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
    /// Reads an automaton from an ADS file.
    /// </summary>
    /// <param name="adsStr">The file path of the ADS file.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the ADS file.</returns>
    /// <exception cref="Exception">Thrown if the file is not in ADS format.</exception>
    public static DFA FromAdsFile(string adsStr)
    {
        using var reader = File.OpenText(adsStr);
        return AdsToAutomaton(reader, Path.GetFileNameWithoutExtension(adsStr));
    }

    /// <summary>
    /// Reads an automaton from an ADS string.
    /// </summary>
    /// <param name="adsStr">A string containing ADS formatted automaton data.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the string.</returns>
    /// <exception cref="Exception">Thrown if the string is not in ADS format.</exception>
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

        return new DFA(transitions, vStateSet[0], vName);
    }

    /// <summary>
    /// Reads an automaton from a FSM file.
    /// </summary>
    /// <param name="fileName">The FSM file path.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the file.</returns>
    /// <exception cref="Exception">Thrown if the file does not exist or has an invalid format.</exception>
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
    /// Reads an automaton from a FSM string.
    /// </summary>
    /// <param name="fsmStr">A string containing FSM formatted automaton data.</param>
    /// <param name="name">The name to assign to the automaton.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the string.</returns>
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

        return new DFA(transitionsList, initialState, automatonName);
    }

    /// <summary>
    /// Reads automata from a Wmod file.
    /// </summary>
    /// <param name="filename">The path of the Wmod file.</param>
    /// <param name="plants">Output list of plant automata.</param>
    /// <param name="specs">Output list of specification automata.</param>
    public static void FromWmodFile(string filename, out List<DFA> plants, out List<DFA> specs)
    {
        using var reader = XmlReader.Create(filename, new XmlReaderSettings());
        WmodToAutomata(out plants, out specs, reader);
    }

    /// <summary>
    /// Reads automata from a Wmod string.
    /// </summary>
    /// <param name="wmodStr">A string containing Wmod formatted data.</param>
    /// <param name="plants">Output list of plant automata.</param>
    /// <param name="specs">Output list of specification automata.</param>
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
        var vEvents = new List<AbstractEvent>();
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

            vEvents.Add(ev);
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

            var G = new DFA(transitions, states[initial], DName);
            if (vKind == "PLANT")
                plants.Add(G);
            else
                specs.Add(G);
        }
    }

    /// <summary>
    /// Reads an automaton from an XML file.
    /// </summary>
    /// <param name="filePath">The XML file path.</param>
    /// <param name="stateName">
    /// If true, the state names will be loaded from the file; otherwise, state IDs are used.
    /// </param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the XML file.</returns>
    public static DFA FromXMLFile(string filePath, bool stateName = true) =>
        XMLtoAutomaton(stateName, XDocument.Load(filePath));

    /// <summary>
    /// Reads an automaton from an XML string.
    /// </summary>
    /// <param name="xmlStr">A string containing XML formatted automaton data.</param>
    /// <param name="stateName">
    /// If true, the state names will be loaded from the XML; otherwise, state IDs are used.
    /// </param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the XML string.</returns>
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
        var initialId = Attr(initials[0], "Id");
        if (!vStates.TryGetValue(initialId, out var vInitial))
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

        return new DFA(vTransitions, vInitial, vName);
    }

    /// <summary>
    /// Serializes the automaton into a binary file using the UltraDES little-endian binary format (<c>ULDS</c> v1).
    /// </summary>
    /// <remarks>
    /// This method writes a custom little-endian binary format starting with the 4-byte ASCII magic
    /// <c>ULDS</c> and a 16-bit version header (currently <c>1</c>), storing the automaton name, UTF-8 events
    /// and controllability, simple and nested compound states with markings, initial state index, and transitions.
    /// It does not use <c>BinaryFormatter</c> (which is insecure and was removed in .NET 9).
    /// </remarks>
    /// <param name="filepath">The file path where the automaton will be saved.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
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
    /// Converts the automaton to an ADS file and writes it to the specified file path.
    /// </summary>
    /// <param name="filepath">The file path to write the ADS file.</param>
    /// <param name="odd">The starting odd number for controllable events.</param>
    /// <param name="even">The starting even number for uncontrollable events.</param>
    public void ToAdsFile(string filepath, int odd = 1, int even = 2) =>
        ToAdsFile(new[] { this }, new[] { filepath }, odd, even);

    /// <summary>
    /// (Obsolete) Converts the automaton to an FM file.
    /// Use <see cref="ToFmFile(string)"/> instead.
    /// </summary>
    /// <param name="filepath">The file path for the FM file.</param>
    [Obsolete("Method ToFM is obsolete and will be removed, use ToFmFile instead.")]
    public void ToFM(string filepath) => ToFmFile(filepath);

    /// <summary>
    /// Converts the automaton to an FM file and writes it to disk.
    /// </summary>
    /// <param name="filepath">The file path to write the FM file.</param>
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
    /// Converts the automaton to an ADS file and writes it to disk.
    /// </summary>
    /// <param name="automata">The collection of automata to convert.</param>
    /// <param name="filepaths">The file paths where each ADS file will be written.</param>
    /// <param name="odd">The starting odd number for controllable events.</param>
    /// <param name="even">The starting even number for uncontrollable events.</param>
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
    /// Converts the automaton to an FSM file and writes it to disk.
    /// </summary>
    /// <param name="fileName">The file name to write the FSM file.</param>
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
    /// Gets an FSM formatted string representation of the automaton.
    /// </summary>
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
    /// Converts the automaton to a Wmod file and writes it to disk.
    /// </summary>
    /// <param name="filename">The output file path.</param>
    /// <param name="plants">A collection of plant automata.</param>
    /// <param name="specifications">A collection of specification automata.</param>
    /// <param name="moduleName">The module name to assign.</param>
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

        GC.Collect();
    }

    /// <summary>
    /// Converts the automata to a Wmod formatted string.
    /// </summary>
    /// <param name="plants">A collection of plant automata.</param>
    /// <param name="specifications">A collection of specification automata.</param>
    /// <param name="moduleName">The module name to assign.</param>
    /// <returns>A string containing the Wmod formatted data.</returns>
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

        GC.Collect();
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
    /// Writes the XML representation of the automaton to the specified file.
    /// </summary>
    /// <param name="filepath">The file path where the XML file will be saved.</param>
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

        GC.Collect();
        GC.Collect();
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
        writer.WriteAttributeString("Id", "0");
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
    /// Writes the automata in JSON format to a file.
    /// </summary>
    /// <param name="filepath">The file path where the JSON will be saved.</param>
    /// <param name="automata">A collection of automata to write.</param>
    public static void ToJsonFile(string filepath, params DFA[] automata) =>
        ToJsonFile(filepath, (IEnumerable<DFA>)automata);

    /// <summary>
    /// Writes the automata in JSON format to a file.
    /// </summary>
    /// <param name="filepath">The file path where the JSON will be saved.</param>
    /// <param name="automata">A collection of automata to write.</param>
    public static void ToJsonFile(string filepath, IEnumerable<DFA> automata)
    {
        var json = ToJsonString(automata);
        using var sw = new StreamWriter(filepath, false);
        sw.Write(json);
    }

    /// <summary>
    /// Converts the automata to a JSON string.
    /// </summary>
    /// <param name="automata">A collection of automata.</param>
    /// <returns>A JSON string representing the automata.</returns>
    public static string ToJsonString(params DFA[] automata) =>
        ToJsonString((IEnumerable<DFA>)automata);

    /// <summary>
    /// Converts the automata to a JSON string.
    /// </summary>
    /// <param name="automata">A collection of automata.</param>
    /// <returns>A JSON string representing the automata.</returns>
    public static string ToJsonString(IEnumerable<DFA> automata)
    {
        var elements = new JArray();
        foreach (var G in automata)
        {
            var states = G.States.ToArray();
            var events = G.Events.ToArray();
            var aut = new JObject
            {
                ["name"] = G.Name
            };

            var jstates = new JArray();
            for (var i = 0; i < states.Length; i++)
            {
                var s = new JObject
                {
                    ["name"] = states[i].ToString(),
                    ["marking"] = states[i].IsMarked ? "marked" : "unmarked",
                    ["id"] = i
                };
                jstates.Add(s);
            }
            aut["states"] = jstates;
            aut["initial_state"] = Array.IndexOf(states, G.InitialState);

            var jevents = new JArray();
            for (var i = 0; i < events.Length; i++)
            {
                var ev = new JObject
                {
                    ["name"] = events[i].ToString(),
                    ["controllability"] = events[i].IsControllable ? "controllable" : "uncontrollable",
                    ["id"] = i
                };
                jevents.Add(ev);
            }
            aut["events"] = jevents;

            var jtrans = new JArray();
            foreach (var trans in G.Transitions)
            {
                var t = new JObject
                {
                    ["origin"] = Array.IndexOf(states, trans.Origin),
                    ["trigger"] = Array.IndexOf(events, trans.Trigger),
                    ["destination"] = Array.IndexOf(states, trans.Destination)
                };
                jtrans.Add(t);
            }
            aut["transitions"] = jtrans;

            elements.Add(aut);
        }

        return elements.ToString();
    }

    /// <summary>
    /// Reads automata from a JSON formatted string.
    /// </summary>
    /// <param name="jsonStr">A JSON string containing automata data.</param>
    /// <returns>An enumerable collection of automata.</returns>
    public static IEnumerable<DFA> FromJsonString(string jsonStr)
    {
        // Eager: the whole text is parsed and validated here, not lazily during enumeration.
        var elements = JArray.Parse(jsonStr);
        var result = new List<DFA>(elements.Count);
        foreach (var aut in elements)
            result.Add(JsonToAutomaton(aut));
        return result;
    }

    private static DFA JsonToAutomaton(JToken aut)
    {
        static JToken Require(JToken token, string property) =>
            (token as JObject)?[property]
            ?? throw new FormatException($"Invalid JSON automaton: missing property '{property}'.");

        static JArray RequireArray(JToken token, string property) =>
            Require(token, property) as JArray
            ?? throw new FormatException($"Invalid JSON automaton: property '{property}' must be an array.");

        static int Id(JToken token, string property) =>
            int.TryParse(Require(token, property).ToString(), out var v)
                ? v
                : throw new FormatException($"Invalid JSON automaton: property '{property}' must be an integer.");

        var states = new Dictionary<int, AbstractState>();
        foreach (var s in RequireArray(aut, "states"))
            states[Id(s, "id")] = new State(Require(s, "name").ToString(),
                Require(s, "marking").ToString() == "marked" ? Marking.Marked : Marking.Unmarked);

        var events = new Dictionary<int, AbstractEvent>();
        foreach (var ev in RequireArray(aut, "events"))
            events[Id(ev, "id")] = new Event(Require(ev, "name").ToString(),
                Require(ev, "controllability").ToString() == "controllable"
                    ? UltraDES.Controllability.Controllable
                    : UltraDES.Controllability.Uncontrollable);

        AbstractState Lookup(int id) =>
            states.TryGetValue(id, out var st) ? st : throw new FormatException($"Invalid JSON automaton: unknown state id {id}.");

        var initialState = Lookup(Id(aut, "initial_state"));
        var name = Require(aut, "name").ToString();

        var transitions = new List<Transition>();
        foreach (var t in RequireArray(aut, "transitions"))
        {
            var trigger = Id(t, "trigger");
            if (!events.TryGetValue(trigger, out var ev))
                throw new FormatException($"Invalid JSON automaton: unknown event id {trigger}.");
            transitions.Add(new Transition(Lookup(Id(t, "origin")), ev, Lookup(Id(t, "destination"))));
        }

        return new DFA(transitions, initialState, name);
    }

    /// <summary>
    /// Reads automata from a JSON file.
    /// </summary>
    /// <param name="filepath">The JSON file path.</param>
    /// <returns>An enumerable collection of automata loaded from the file.</returns>
    public static IEnumerable<DFA> FromJsonFile(string filepath)
    {
        using var sr = new StreamReader(filepath);
        return FromJsonString(sr.ReadToEnd());
    }
}
