using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
            using var writer = XmlWriter.Create(xmlStr, settings);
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
    /// Deserializes an automaton from a binary file written in the UltraDES binary format (<c>ULDS</c> v1).
    /// </summary>
    /// <remarks>
    /// Files produced by older versions of UltraDES using <c>BinaryFormatter</c> are no longer supported
    /// because <c>BinaryFormatter</c> is insecure and was removed in .NET 9. If a legacy <c>BinaryFormatter</c>
    /// stream is detected, a <see cref="NotSupportedException"/> is thrown with migration guidance.
    /// </remarks>
    /// <param name="filepath">The path of the file to deserialize.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the file.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filepath"/> is <c>null</c>.</exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when the file is a legacy <c>BinaryFormatter</c> stream or uses an unsupported <c>ULDS</c> format version.
    /// </exception>
    /// <exception cref="InvalidDataException">
    /// Thrown when the file does not contain a valid <c>ULDS</c> header or is truncated or corrupted.
    /// </exception>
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
            throw new NotSupportedException(
                "This file appears to have been written by an older version of UltraDES using BinaryFormatter. " +
                "BinaryFormatter format is no longer supported because it is insecure and was removed in .NET 9. " +
                "Re-export the automaton from a previous version of UltraDES via XML, JSON, ADS, or FSM, " +
                "or rewrite it using the current SerializeAutomaton method.");
        }

        if (bytesRead < BinaryMagic.Length)
        {
            throw new InvalidDataException(
                "Invalid automaton binary file: file is too short to contain a valid 'ULDS' header.");
        }

        throw new InvalidDataException(
            "Invalid automaton binary file: unrecognized format header (expected 'ULDS').");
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
    public static DFA FromAdsFile(string adsStr) => AdsToAutomaton(File.OpenText(adsStr));

    /// <summary>
    /// Reads an automaton from an ADS string.
    /// </summary>
    /// <param name="adsStr">A string containing ADS formatted automaton data.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/> loaded from the string.</returns>
    /// <exception cref="Exception">Thrown if the string is not in ADS format.</exception>
    public static DFA FromAdsString(string adsStr)
    {
        var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(adsStr);
            writer.Flush();
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream);
        return AdsToAutomaton(reader);
    }

    /// <summary>
    /// Converts an ADS-formatted input from a stream reader into a DFA.
    /// </summary>
    /// <param name="stream">The stream reader for ADS data.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/>.</returns>
    /// <exception cref="Exception">Thrown if the file is not in ADS format.</exception>
    private static DFA AdsToAutomaton(StreamReader stream)
    {
        // Helper function that reads the next non-empty, non-comment line.
        static string NextValidLine(StreamReader file)
        {
            var line = string.Empty;
            while (line == string.Empty && !file.EndOfStream)
            {
                line = file.ReadLine();
                if (line == "" || line[0] == '#')
                {
                    line = string.Empty;
                    continue;
                }

                var ind = line.IndexOf('#');
                if (ind != -1) line = line.Remove(ind);
                line = line.Trim();
            }

            return line;
        }

        // Read automaton name.
        var vName = NextValidLine(stream);

        if (!NextValidLine(stream).Contains("State size"))
            throw new Exception("File is not on ADS Format.");

        // Read number of states.
        var states = int.Parse(NextValidLine(stream));

        if (!NextValidLine(stream).Contains("Marker states"))
            throw new Exception("File is not on ADS Format.");

        string vMarked = string.Empty;
        var vLine = NextValidLine(stream);
        if (!vLine.Contains("Vocal states"))
        {
            vMarked = vLine;
            vLine = NextValidLine(stream);
        }

        AbstractState[] vStateSet;
        switch (vMarked)
        {
            case "*":
                vStateSet = Enumerable.Range(0, states)
                    .Select(i => new State(i.ToString(), Marking.Marked))
                    .ToArray();
                break;
            case "":
                vStateSet = Enumerable.Range(0, states)
                    .Select(i => new State(i.ToString()))
                    .ToArray();
                break;
            default:
                var markedSet = vMarked.Split().Select(int.Parse).ToList();
                vStateSet = Enumerable.Range(0, states)
                    .Select(i => markedSet.Contains(i)
                        ? new State(i.ToString(), Marking.Marked)
                        : new State(i.ToString()))
                    .ToArray();
                break;
        }

        if (!vLine.Contains("Vocal states"))
            throw new Exception("File is not on ADS Format.");

        // Skip lines until reaching the "Transitions" section.
        vLine = NextValidLine(stream);
        while (!vLine.Contains("Transitions"))
            vLine = NextValidLine(stream);

        var evs = new Dictionary<int, AbstractEvent>();
        var transitions = new List<Transition>();

        // Read transitions.
        while (!stream.EndOfStream)
        {
            vLine = NextValidLine(stream);
            if (vLine == string.Empty) continue;

            var trans = vLine.Split().Where(txt => txt != string.Empty).Select(int.Parse).ToArray();

            if (!evs.ContainsKey(trans[1]))
            {
                var e = new Event(trans[1].ToString(),
                    trans[1] % 2 == 0
                        ? UltraDES.Controllability.Uncontrollable
                        : UltraDES.Controllability.Controllable);
                evs.Add(trans[1], e);
            }

            transitions.Add(new Transition(vStateSet[trans[0]], evs[trans[1]], vStateSet[trans[2]]));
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
        var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(fsmStr);
            writer.Flush();
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream);
        return FsmToAutomaton(reader, name);
    }

    /// <summary>
    /// Converts FSM formatted data from a stream reader into a DFA.
    /// </summary>
    /// <param name="reader">The stream reader for FSM data.</param>
    /// <param name="automatonName">The name to assign to the automaton.</param>
    /// <returns>A new instance of <see cref="DeterministicFiniteAutomaton"/>.</returns>
    /// <exception cref="Exception">Thrown if the input format is invalid.</exception>
    private static DeterministicFiniteAutomaton FsmToAutomaton(StreamReader reader, string automatonName)
    {
        var statesList = new Dictionary<string, AbstractState>();
        var eventsList = new Dictionary<string, AbstractEvent>();
        var transitionsList = new List<Transition>();
        AbstractState initialState = null;

        var numberOfStates = reader.ReadLine();
        if (string.IsNullOrEmpty(numberOfStates))
            throw new Exception("Invalid Format.");
        var numStates = int.Parse(numberOfStates);

        // Read state definitions.
        for (var i = 0; i < numStates; ++i)
        {
            string stateLine;
            do
            {
                stateLine = reader.ReadLine();
            } while (stateLine == "");

            if (stateLine == null)
                throw new Exception("Invalid Format.");
            var stateInfo = stateLine.Split('\t');
            if (stateInfo.Length != 3)
                throw new Exception("Invalid Format.");
            if (statesList.ContainsKey(stateInfo[0]))
                throw new Exception("Invalid Format: Duplicated state.");
            var state = new State(stateInfo[0], stateInfo[1] == "1" ? Marking.Marked : Marking.Unmarked);
            statesList.Add(stateInfo[0], state);

            if (initialState == null)
                initialState = state;

            var numTransitions = int.Parse(stateInfo[2]);
            for (var t = 0; t < numTransitions; ++t)
                reader.ReadLine();
        }

        // Reset the reader to process transitions.
        reader.DiscardBufferedData();
        reader.BaseStream.Seek(0, SeekOrigin.Begin);
        reader.ReadLine();

        // Read transitions for each state.
        for (var i = 0; i < numStates; ++i)
        {
            string stateLine;
            do
            {
                stateLine = reader.ReadLine();
            } while (stateLine == "");

            var stateInfo = stateLine.Split('\t');
            var numTransitions = int.Parse(stateInfo[2]);
            for (var t = 0; t < numTransitions; ++t)
            {
                var transition = reader.ReadLine().Split('\t');
                if (transition.Length != 4)
                    throw new Exception("Invalid Format.");
                if (!eventsList.ContainsKey(transition[0]))
                {
                    eventsList.Add(transition[0],
                        new Event(transition[0],
                            transition[2] == "c"
                                ? UltraDES.Controllability.Controllable
                                : UltraDES.Controllability.Uncontrollable));
                }

                if (!statesList.ContainsKey(transition[1]))
                    throw new Exception("Invalid transition. Destination state not found.");
                transitionsList.Add(new Transition(statesList[stateInfo[0]], eventsList[transition[0]],
                    statesList[transition[1]]));
            }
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
        var vName = xmlDoc.Descendants("Automaton")
                          .Select(dfa => dfa.Attribute("Name").Value)
                          .Single();
        var vStates = xmlDoc.Descendants("State")
                            .ToDictionary(s => s.Attribute("Id").Value,
                                s => new State(
                                    statesName ? s.Attribute("Name").Value : s.Attribute("Id").Value,
                                    s.Attribute("Marking").Value == "Marked" ? Marking.Marked : Marking.Unmarked));
        var vEvents = xmlDoc.Descendants("Event")
                            .ToDictionary(e => e.Attribute("Id").Value,
                                e => new Event(
                                    e.Attribute("Name").Value,
                                    e.Attribute("Controllability").Value == "Controllable"
                                        ? UltraDES.Controllability.Controllable
                                        : UltraDES.Controllability.Uncontrollable));
        var vInitial = xmlDoc.Descendants("InitialState")
                             .Select(i => vStates[i.Attribute("Id").Value])
                             .Single();
        var vTransitions = xmlDoc.Descendants("Transition")
                                 .Select(t =>
                                     new Transition(
                                         vStates[t.Attribute("Origin").Value],
                                         vEvents[t.Attribute("Trigger").Value],
                                         vStates[t.Attribute("Destination").Value]));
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
        foreach (var g in automata)
            g.Simplify();

        var vEventsUnion = automata.SelectMany(g => g.Events)
                                    .Distinct();
        var vEvents = new Dictionary<AbstractEvent, int>();

        foreach (var e in vEventsUnion)
        {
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

        var vFilepaths = filepaths.ToArray();
        int i = -1;
        foreach (var g in automata)
        {
            ++i;
            var vEventsMaps = new Dictionary<int, int>();
            for (var e = 0; e < g._eventsUnion.Length; ++e)
                vEventsMaps.Add(e, vEvents[g._eventsUnion[e]]);

            var file = File.CreateText(vFilepaths[i]);
            file.WriteLine("# UltraDES ADS FILE - LACSED | UFMG\r\n");
            file.WriteLine($"{g.Name}\r\n");
            file.WriteLine("State size (State set will be (0,1....,size-1)):");
            file.WriteLine($"{g.Size}\r\n");
            file.WriteLine("Marker states:");
            string vMarkedStates = "";
            bool vFirst = true;
            for (var s = 0; s < g._statesList[0].Length; ++s)
            {
                if (!g._statesList[0][s].IsMarked)
                    continue;
                if (vFirst)
                {
                    vFirst = false;
                    vMarkedStates = s.ToString();
                }
                else
                    vMarkedStates += "\r\n" + s;
            }
            file.WriteLine($"{vMarkedStates}\r\n");
            file.WriteLine("Vocal states:\r\n");
            file.WriteLine("Transitions:");
            for (var s = 0; s < g._statesList[0].Length; ++s)
                foreach (var t in g._adjacencyList[0][s])
                    file.WriteLine($"{s,-5} {vEventsMaps[t.e],-3} {t.s,-5}");
            file.Close();
        }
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
            var stream = new MemoryStream();
            var writer = new StreamWriter(stream);
            AutomatonToFsm(writer);
            writer.Close();
            return (new StreamReader(stream)).ReadToEnd();
        }
    }

    /// <summary>
    /// Writes the automaton in FSM format to the specified stream writer.
    /// </summary>
    /// <param name="writer">The stream writer to output FSM data.</param>
    private void AutomatonToFsm(StreamWriter writer)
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
        var elements = JArray.Parse(jsonStr);
        foreach (var aut in elements)
        {
            var states = ((JArray)aut["states"]).ToDictionary(
                s => int.Parse(s["id"].ToString()),
                s => new State(s["name"].ToString(),
                    s["marking"].ToString() == "marked" ? Marking.Marked : Marking.Unmarked));

            var events = ((JArray)aut["events"]).ToDictionary(
                ev => int.Parse(ev["id"].ToString()),
                ev => new Event(ev["name"].ToString(),
                    ev["controllability"].ToString() == "controllable"
                        ? UltraDES.Controllability.Controllable
                        : UltraDES.Controllability.Uncontrollable));

            var initialState = states[int.Parse(aut["initial_state"].ToString())];
            var name = aut["name"].ToString();

            var transitions = aut["transitions"].Select(t => new Transition(
                states[int.Parse(t["origin"].ToString())],
                events[int.Parse(t["trigger"].ToString())],
                states[int.Parse(t["destination"].ToString())])
            );
            yield return new DFA(transitions, initialState, name);
        }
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
