using System;
using System.Collections.Generic;
using System.IO;

namespace UltraDES;

/// <summary>
/// Structural MS-NRBF pre-pass that expands <c>ObjectNullMultiple256</c> (record 13) and <c>ObjectNullMultiple</c>
/// (record 14) runs into that many single <c>ObjectNull</c> (record 10) records, producing a semantically identical
/// stream that <c>System.Formats.Nrbf.NrbfDecoder</c> accepts everywhere.
/// </summary>
/// <remarks>
/// <para>
/// <c>NrbfDecoder</c> accepts null-run records inside single-dimensional object/string arrays, but rejects them when
/// they appear as elements of a jagged or rectangular array. Genuine <c>BinaryFormatter</c> output can contain such
/// runs (for example a <see cref="List{T}"/> whose backing-array capacity exceeds its element count), so the safe
/// legacy reader expands them before decoding. The walk follows the record grammar of [MS-NRBF] (.NET Remoting:
/// Binary Format Data Structure); it never scans for the raw byte values 13/14, which also occur inside strings,
/// primitive values and identifiers.
/// </para>
/// <para>
/// The input is copied verbatim except for the expanded runs. If the payload contains no null-run record the original
/// array is returned unchanged. A structurally malformed payload, a null count that exceeds the remaining elements of
/// its array, or an expansion beyond the size or nesting limit is rejected with <see cref="InvalidDataException"/>.
/// </para>
/// </remarks>
internal static class NrbfNullRunExpander
{
    // Upper bound on the rewritten payload so a hostile null count cannot blow up memory.
    private const int MaxExpandedLength = 64 * 1024 * 1024;
    private const int MaxNestingDepth = 64;

    /// <summary>
    /// Returns <paramref name="payload"/> with every null-run record expanded into single <c>ObjectNull</c> records,
    /// or the original array when no expansion is needed.
    /// </summary>
    /// <exception cref="InvalidDataException">The payload is not a structurally valid MS-NRBF stream.</exception>
    public static byte[] ExpandNullRuns(byte[] payload)
    {
        var walker = new Walker(payload);
        return walker.Run();
    }

    private sealed class Walker
    {
        private readonly byte[] _input;
        private int _pos;
        private readonly MemoryStream _output = new();
        private bool _expanded;

        // Class metadata (member binary types and primitive codes) keyed by the metadata object id, so that
        // ClassWithId records can be parsed with the member layout of their defining class record.
        private readonly Dictionary<int, ClassMeta> _classes = new();

        private readonly struct ClassMeta
        {
            public readonly byte[] BinaryTypes;
            public readonly byte[] PrimitiveTypes;

            public ClassMeta(byte[] binaryTypes, byte[] primitiveTypes)
            {
                BinaryTypes = binaryTypes;
                PrimitiveTypes = primitiveTypes;
            }
        }

        public Walker(byte[] input) => _input = input;

        public byte[] Run()
        {
            if (ReadByte() != 0) // SerializedStreamHeader
                throw Malformed();
            CopyBytes(16); // RootId, HeaderId, MajorVersion, MinorVersion

            while (true)
            {
                var record = Peek();
                if (record == 11) // MessageEnd
                {
                    ReadByte();
                    break;
                }

                ReadRecord(0);
            }

            if (_pos != _input.Length)
                throw Malformed();

            return _expanded ? _output.ToArray() : _input;
        }

        private void ReadRecord(int depth)
        {
            if (depth > MaxNestingDepth)
                throw new InvalidDataException("Invalid automaton binary file: the legacy payload is nested too deeply.");

            var record = ReadByte();
            switch (record)
            {
                case 1: // ClassWithId
                    ReadInt32(); // ObjectId
                    var metadataId = ReadInt32();
                    if (!_classes.TryGetValue(metadataId, out var meta))
                        throw Malformed();
                    ReadMemberValues(meta, depth);
                    break;
                case 4: // SystemClassWithMembersAndTypes
                case 5: // ClassWithMembersAndTypes
                    ReadClassWithMembersAndTypes(record == 5, depth);
                    break;
                case 6: // BinaryObjectString
                    ReadInt32(); // ObjectId
                    SkipString();
                    break;
                case 7: // BinaryArray
                    ReadBinaryArray(depth);
                    break;
                case 8: // MemberPrimitiveTyped
                    SkipPrimitive(ReadByte());
                    break;
                case 9: // MemberReference
                    ReadInt32();
                    break;
                case 10: // ObjectNull
                    break;
                case 12: // BinaryLibrary
                    ReadInt32(); // LibraryId
                    SkipString();
                    break;
                case 15: // ArraySinglePrimitive
                    ReadInt32(); // ObjectId
                    var length = ReadInt32();
                    if (length < 0)
                        throw Malformed();
                    var primitive = ReadByte();
                    for (var i = 0; i < length; i++)
                        SkipPrimitive(primitive);
                    break;
                case 16: // ArraySingleObject
                case 17: // ArraySingleString
                    ReadInt32(); // ObjectId
                    ReadRecordElements(ReadInt32(), depth);
                    break;
                default:
                    // Records 2/3 (class records without type info) are not emitted by BinaryFormatter; null-run
                    // records are only legal inside an array element sequence and are handled there.
                    throw Malformed();
            }
        }

        private void ReadClassWithMembersAndTypes(bool hasLibraryId, int depth)
        {
            var objectId = ReadInt32();
            SkipString(); // type name
            var memberCount = ReadInt32();
            if (memberCount < 0)
                throw Malformed();
            for (var i = 0; i < memberCount; i++)
                SkipString(); // member names

            var binaryTypes = new byte[memberCount];
            for (var i = 0; i < memberCount; i++)
                binaryTypes[i] = ReadByte();

            var primitiveTypes = new byte[memberCount];
            for (var i = 0; i < memberCount; i++)
            {
                switch (binaryTypes[i])
                {
                    case 0: // Primitive
                    case 7: // PrimitiveArray
                        primitiveTypes[i] = ReadByte();
                        break;
                    case 3: // SystemClass
                        SkipString();
                        break;
                    case 4: // Class
                        SkipString();
                        ReadInt32(); // LibraryId
                        break;
                    case 1: // String
                    case 2: // Object
                    case 5: // ObjectArray
                    case 6: // StringArray
                        break;
                    default:
                        throw Malformed();
                }
            }

            if (hasLibraryId)
                ReadInt32();

            var meta = new ClassMeta(binaryTypes, primitiveTypes);
            _classes[objectId] = meta;
            ReadMemberValues(meta, depth);
        }

        private void ReadMemberValues(ClassMeta meta, int depth)
        {
            for (var i = 0; i < meta.BinaryTypes.Length; i++)
            {
                if (meta.BinaryTypes[i] == 0) // Primitive members are stored inline, without a record header.
                    SkipPrimitive(meta.PrimitiveTypes[i]);
                else
                    ReadRecord(depth + 1);
            }
        }

        private void ReadBinaryArray(int depth)
        {
            ReadInt32(); // ObjectId
            var arrayType = ReadByte();
            var rank = ReadInt32();
            if (rank < 1)
                throw Malformed();

            long total = 1;
            for (var d = 0; d < rank; d++)
            {
                var length = ReadInt32();
                if (length < 0)
                    throw Malformed();
                total *= length;
                if (total > MaxExpandedLength)
                    throw Malformed();
            }

            if (arrayType >= 3) // SingleOffset / JaggedOffset / RectangularOffset
                for (var d = 0; d < rank; d++)
                    ReadInt32(); // lower bounds

            var elementType = ReadByte();
            var elementPrimitive = (byte)0;
            switch (elementType)
            {
                case 0: // Primitive
                case 7: // PrimitiveArray
                    elementPrimitive = ReadByte();
                    break;
                case 3: // SystemClass
                    SkipString();
                    break;
                case 4: // Class
                    SkipString();
                    ReadInt32(); // LibraryId
                    break;
                case 1: // String
                case 2: // Object
                case 5: // ObjectArray
                case 6: // StringArray
                    break;
                default:
                    throw Malformed();
            }

            if (elementType == 0)
            {
                for (long i = 0; i < total; i++)
                    SkipPrimitive(elementPrimitive);
            }
            else
            {
                ReadRecordElements(total, depth);
            }
        }

        private void ReadRecordElements(long count, int depth)
        {
            if (count < 0)
                throw Malformed();

            long i = 0;
            while (i < count)
            {
                var record = Peek();
                if (record == 13) // ObjectNullMultiple256
                {
                    _pos++;
                    var nullCount = ReadByteRaw();
                    ExpandNulls(nullCount, count - i);
                    i += nullCount;
                }
                else if (record == 14) // ObjectNullMultiple
                {
                    _pos++;
                    var nullCount = ReadInt32Raw();
                    ExpandNulls(nullCount, count - i);
                    i += nullCount;
                }
                else
                {
                    ReadRecord(depth + 1);
                    i++;
                }
            }
        }

        private void ExpandNulls(int nullCount, long remaining)
        {
            if (nullCount < 1 || nullCount > remaining)
                throw Malformed();
            if (_output.Length + nullCount > MaxExpandedLength)
                throw Malformed();

            for (var i = 0; i < nullCount; i++)
                _output.WriteByte(10); // ObjectNull
            _expanded = true;
        }

        private void SkipPrimitive(byte primitive)
        {
            switch (primitive)
            {
                case 1: // Boolean
                case 2: // Byte
                case 10: // SByte
                    CopyBytes(1);
                    break;
                case 3: // Char (a single UTF-8 encoded character)
                    var lead = Peek();
                    var charLength = lead < 0x80 ? 1 : lead < 0xE0 ? 2 : lead < 0xF0 ? 3 : 4;
                    CopyBytes(charLength);
                    break;
                case 5: // Decimal (serialized as a length-prefixed string)
                    SkipString();
                    break;
                case 7: // Int16
                case 14: // UInt16
                    CopyBytes(2);
                    break;
                case 8: // Int32
                case 15: // UInt32
                case 11: // Single
                    CopyBytes(4);
                    break;
                case 9: // Int64
                case 16: // UInt64
                case 6: // Double
                case 12: // TimeSpan
                case 13: // DateTime
                    CopyBytes(8);
                    break;
                default:
                    throw Malformed();
            }
        }

        private void SkipString()
        {
            var length = 0;
            var shift = 0;
            while (true)
            {
                var b = ReadByte();
                length |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    break;
                shift += 7;
                if (shift > 28)
                    throw Malformed();
            }

            if (length < 0)
                throw Malformed();
            CopyBytes(length);
        }

        private byte Peek()
        {
            if (_pos >= _input.Length)
                throw Malformed();
            return _input[_pos];
        }

        private byte ReadByte()
        {
            var b = Peek();
            _pos++;
            WriteOutput(b);
            return b;
        }

        private byte ReadByteRaw()
        {
            if (_pos >= _input.Length)
                throw Malformed();
            return _input[_pos++];
        }

        private int ReadInt32()
        {
            CopyBytes(4);
            return _input[_pos - 4] | (_input[_pos - 3] << 8) | (_input[_pos - 2] << 16) | (_input[_pos - 1] << 24);
        }

        private int ReadInt32Raw()
        {
            if (_pos + 4 > _input.Length)
                throw Malformed();
            var value = _input[_pos] | (_input[_pos + 1] << 8) | (_input[_pos + 2] << 16) | (_input[_pos + 3] << 24);
            _pos += 4;
            return value;
        }

        private void CopyBytes(int count)
        {
            if (count < 0 || _pos + count > _input.Length)
                throw Malformed();
            if (_output.Length + count > MaxExpandedLength)
                throw Malformed();
            _output.Write(_input, _pos, count);
            _pos += count;
        }

        private void WriteOutput(byte b)
        {
            if (_output.Length + 1 > MaxExpandedLength)
                throw Malformed();
            _output.WriteByte(b);
        }

        private static InvalidDataException Malformed() =>
            new("Invalid automaton binary file: malformed legacy (BinaryFormatter) payload.");
    }
}
