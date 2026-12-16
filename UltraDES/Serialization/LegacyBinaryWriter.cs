using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;

namespace UltraDES;

/// <summary>
/// Writes a <see cref="DeterministicFiniteAutomaton"/> in the MS-NRBF (<c>BinaryFormatter</c>) binary format without
/// invoking <c>System.Runtime.Serialization.Formatters.Binary.BinaryFormatter</c>, for runtimes where
/// <c>BinaryFormatter</c> is disabled or has been removed (.NET 8 default and .NET 9+).
/// </summary>
/// <remarks>
/// <para>
/// Implements the wire format defined in <c>[MS-NRBF]: .NET Remoting: Binary Format Data Structure</c> (Microsoft
/// Open Specifications) and matches the default output of <c>BinaryFormatter</c> (<c>FormatterTypeStyle.TypesAlways</c>,
/// <c>FormatterAssemblyStyle.Full</c>, <c>TypeFilterLevel.Full</c>, <c>StreamingContextStates.All</c>).
/// </para>
/// <para>
/// Only an explicit allow-list of UltraDES <c>[Serializable]</c> / enum types and reachable BCL types (<see cref="List{T}"/>,
/// <see cref="SortedList{TKey, TValue}"/>, <see cref="Dictionary{TKey, TValue}"/>, <see cref="KeyValuePair{TKey, TValue}"/>,
/// <see cref="BitArray"/>, comparers, <see cref="object"/>, <see cref="string"/>, primitives, and arrays thereof) is
/// permitted; any other concrete type is rejected with <see cref="NotSupportedException"/>.
/// </para>
/// </remarks>
internal static class LegacyBinaryWriter
{
    private const string CoreAssemblyLegacyName =
        "mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

    private static readonly Assembly CoreAssembly = typeof(object).Assembly;
    private static readonly Assembly UltraDesAssembly = typeof(DeterministicFiniteAutomaton).Assembly;
    private static readonly UTF8Encoding Utf8NoBom =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly Dictionary<Type, SerializableMember[]> MemberCache = new();
    private static readonly object MemberCacheLock = new();

    private enum BinaryHeaderRecord : byte
    {
        SerializedStreamHeader = 0,
        ClassWithId = 1,
        SystemClassWithMembersAndTypes = 4,
        ClassWithMembersAndTypes = 5,
        BinaryObjectString = 6,
        BinaryArray = 7,
        MemberPrimitiveTyped = 8,
        MemberReference = 9,
        ObjectNull = 10,
        MessageEnd = 11,
        BinaryLibrary = 12,
        ObjectNullMultiple256 = 13,
        ObjectNullMultiple = 14,
        ArraySinglePrimitive = 15,
        ArraySingleObject = 16,
        ArraySingleString = 17
    }

    private enum BinaryType : byte
    {
        Primitive = 0,
        String = 1,
        Object = 2,
        SystemClass = 3,
        Class = 4,
        ObjectArray = 5,
        StringArray = 6,
        PrimitiveArray = 7
    }

    private enum PrimitiveType : byte
    {
        Boolean = 1,
        Byte = 2,
        Char = 3,
        Decimal = 5,
        Double = 6,
        Int16 = 7,
        Int32 = 8,
        Int64 = 9,
        SByte = 10,
        Single = 11,
        TimeSpan = 12,
        DateTime = 13,
        UInt16 = 14,
        UInt32 = 15,
        UInt64 = 16,
        String = 18
    }

    private enum BinaryArrayType : byte
    {
        Single = 0,
        Jagged = 1,
        Rectangular = 2,
        SingleOffset = 3,
        JaggedOffset = 4,
        RectangularOffset = 5
    }

    private readonly struct SerializableMember
    {
        public readonly string Name;
        public readonly FieldInfo Field;

        public SerializableMember(string name, FieldInfo field)
        {
            Name = name;
            Field = field;
        }
    }

    private readonly struct BinaryTypeInfo
    {
        public readonly BinaryType BinaryType;
        public readonly PrimitiveType PrimitiveType;
        public readonly string TypeName;
        public readonly int AssemblyId;

        public BinaryTypeInfo(
            BinaryType binaryType,
            PrimitiveType primitiveType = 0,
            string typeName = null,
            int assemblyId = 0)
        {
            BinaryType = binaryType;
            PrimitiveType = primitiveType;
            TypeName = typeName;
            AssemblyId = assemblyId;
        }
    }

    private sealed class ReferenceIdentityComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceIdentityComparer Instance = new();

        public new bool Equals(object x, object y) => ReferenceEquals(x, y);

        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    /// <summary>
    /// Serializes <paramref name="automaton"/> into <paramref name="stream"/> using MS-NRBF encoding.
    /// </summary>
    /// <param name="stream">The writable destination stream.</param>
    /// <param name="automaton">The automaton to serialize.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="stream"/> or <paramref name="automaton"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// Thrown when the reachable object graph contains a disallowed or non-serializable type (such as
    /// <see cref="AdjacencyMatrixDiskImpl"/>).
    /// </exception>
    internal static void WriteAutomaton(Stream stream, DeterministicFiniteAutomaton automaton)
    {
        if (stream is null)
            throw new ArgumentNullException(nameof(stream));
        if (automaton is null)
            throw new ArgumentNullException(nameof(automaton));

        var session = new WriterSession(stream);
        session.WriteRoot(automaton);
    }

    /// <summary>
    /// Serializes <paramref name="automaton"/> into an MS-NRBF byte array.
    /// </summary>
    /// <param name="automaton">The automaton to serialize.</param>
    /// <returns>The encoded MS-NRBF payload bytes.</returns>
    internal static byte[] SerializeToBytes(DeterministicFiniteAutomaton automaton)
    {
        using var ms = new MemoryStream();
        WriteAutomaton(ms, automaton);
        return ms.ToArray();
    }

    private sealed class WriterSession
    {
        private readonly BinaryWriter _writer;
        private readonly Dictionary<object, int> _objectIds = new(ReferenceIdentityComparer.Instance);
        private readonly Dictionary<string, int> _assemblyIds = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, int> _typeMetadataIds = new();
        private readonly Queue<(object Obj, int Id)> _queue = new();
        private object _previousObj;
        private int _previousId;
        private int _nextId = 1;

        public WriterSession(Stream stream)
        {
            _writer = new BinaryWriter(stream, Utf8NoBom, leaveOpen: true);
        }

        public void WriteRoot(object root)
        {
            var rootId = GetOrAssignObjectId(root, isValueTypeInline: false, out _);
            _queue.Enqueue((root, rootId));

            // SerializedStreamHeader: recordType(0), topId(1), headerId(-1), majorVersion(1), minorVersion(0)
            _writer.Write((byte)BinaryHeaderRecord.SerializedStreamHeader);
            _writer.Write(rootId);
            _writer.Write(-1);
            _writer.Write(1);
            _writer.Write(0);

            while (_queue.Count > 0)
            {
                var (obj, id) = _queue.Dequeue();
                if (obj is Array arr)
                    WriteArrayRecord(arr, id);
                else
                    WriteObjectRecord(obj, id, isInlineValueType: false);
            }

            _writer.Write((byte)BinaryHeaderRecord.MessageEnd);
            _writer.Flush();
        }

        private int GetOrAssignObjectId(object obj, bool isValueTypeInline, out bool isNew)
        {
            // Emulate ObjectWriter.InternalGetId:
            // - Fast path returns _previousId without advancing _nextId when obj is the same reference as previous.
            // - Inline value types allocate a negative ID from _nextId++ without inserting into _objectIds.
            // - Otherwise _nextId is pre-incremented even if obj is already in _objectIds (isNew == false), and
            //   _previousObj/_previousId are updated.
            if (ReferenceEquals(obj, _previousObj))
            {
                isNew = false;
                return _previousId;
            }

            if (isValueTypeInline)
            {
                isNew = true;
                return -(_nextId++);
            }

            var assignedId = _nextId++;
            if (_objectIds.TryGetValue(obj, out var existingId))
            {
                isNew = false;
                _previousObj = obj;
                _previousId = existingId;
                return existingId;
            }

            _objectIds.Add(obj, assignedId);
            isNew = true;
            _previousObj = obj;
            _previousId = assignedId;
            return assignedId;
        }

        private int GetOrWriteAssemblyId(string assemblyName)
        {
            if (IsSystemAssembly(assemblyName))
                return 0;

            if (_assemblyIds.TryGetValue(assemblyName, out var existingId))
                return existingId;

            var id = _nextId++;
            _assemblyIds.Add(assemblyName, id);

            _writer.Write((byte)BinaryHeaderRecord.BinaryLibrary);
            _writer.Write(id);
            _writer.Write(assemblyName);
            return id;
        }

        private void WriteObjectRecord(object obj, int objectId, bool isInlineValueType)
        {
            var type = obj.GetType();
            EnsureTypeAllowed(type, isConcreteInstance: true);

            if (obj is ISerializable serializable)
            {
                WriteISerializableRecord(serializable, type, objectId, isInlineValueType);
                return;
            }

            var members = GetSerializableMembers(type);

            if (_typeMetadataIds.TryGetValue(type, out var metadataId))
            {
                _writer.Write((byte)BinaryHeaderRecord.ClassWithId);
                _writer.Write(objectId);
                _writer.Write(metadataId);
            }
            else
            {
                var typeAsmName = GetClrAssemblyName(type);
                var assemId = GetOrWriteAssemblyId(typeAsmName);

                var memberTypes = new BinaryTypeInfo[members.Length];
                for (var i = 0; i < members.Length; i++)
                {
                    var field = members[i].Field;
                    var value = field.GetValue(obj);
                    memberTypes[i] = ResolveBinaryTypeInfo(field.FieldType, value);
                }

                _typeMetadataIds[type] = objectId;

                WriteClassWithMembersHeader(
                    objectId,
                    GetClrTypeFullName(type),
                    assemId,
                    members,
                    memberTypes);
            }

            for (var i = 0; i < members.Length; i++)
            {
                var field = members[i].Field;
                var value = field.GetValue(obj);
                WriteMemberValue(field.FieldType, value);
            }
        }

        private void WriteISerializableRecord(ISerializable serializable, Type type, int objectId, bool isInlineValueType)
        {
#pragma warning disable SYSLIB0050 // Emulating BinaryFormatter's ISerializable contract.
            var info = new SerializationInfo(type, new FormatterConverter());
            serializable.GetObjectData(info, new StreamingContext(StreamingContextStates.All));
#pragma warning restore SYSLIB0050

            var fullTypeName = info.IsFullTypeNameSetExplicit
                ? info.FullTypeName
                : GetClrTypeFullName(info.ObjectType);
            var assemblyName = info.IsAssemblyNameSetExplicit
                ? info.AssemblyName
                : GetClrAssemblyName(info.ObjectType);

            var count = info.MemberCount;
            var names = new string[count];
            var declaredTypes = new Type[count];
            var values = new object[count];
            var typeInfos = new BinaryTypeInfo[count];

            var enumerator = info.GetEnumerator();
            var idx = 0;
            while (enumerator.MoveNext())
            {
                var entry = enumerator.Current;
                names[idx] = entry.Name;
                declaredTypes[idx] = entry.ObjectType;
                values[idx] = entry.Value;
                typeInfos[idx] = ResolveBinaryTypeInfo(entry.ObjectType, entry.Value);
                idx++;
            }

            // BinaryFormatter writes the class metadata of an ISerializable type only once and refers to it with
            // ClassWithId afterwards. This matters on .NET 10, where BitArray implements ISerializable (it does not
            // on earlier runtimes), so repeated BitArray instances must reuse the metadata of the first one.
            if (!isInlineValueType && _typeMetadataIds.TryGetValue(type, out var metadataId))
            {
                _writer.Write((byte)BinaryHeaderRecord.ClassWithId);
                _writer.Write(objectId);
                _writer.Write(metadataId);
            }
            else
            {
                var assemId = GetOrWriteAssemblyId(assemblyName);
                if (!isInlineValueType)
                    _typeMetadataIds[type] = objectId;

                WriteClassWithMembersHeader(objectId, fullTypeName, assemId, names, typeInfos);
            }

            for (var i = 0; i < count; i++)
                WriteMemberValue(declaredTypes[i], values[i]);
        }

        private void WriteClassWithMembersHeader(
            int objectId,
            string fullTypeName,
            int assemId,
            SerializableMember[] members,
            BinaryTypeInfo[] typeInfos)
        {
            var names = new string[members.Length];
            for (var i = 0; i < members.Length; i++)
                names[i] = members[i].Name;

            WriteClassWithMembersHeader(objectId, fullTypeName, assemId, names, typeInfos);
        }

        private void WriteClassWithMembersHeader(
            int objectId,
            string fullTypeName,
            int assemId,
            string[] memberNames,
            BinaryTypeInfo[] typeInfos)
        {
            _writer.Write((byte)(assemId == 0
                ? BinaryHeaderRecord.SystemClassWithMembersAndTypes
                : BinaryHeaderRecord.ClassWithMembersAndTypes));
            _writer.Write(objectId);
            _writer.Write(fullTypeName);
            _writer.Write(memberNames.Length);

            for (var i = 0; i < memberNames.Length; i++)
                _writer.Write(memberNames[i]);

            for (var i = 0; i < typeInfos.Length; i++)
                _writer.Write((byte)typeInfos[i].BinaryType);

            for (var i = 0; i < typeInfos.Length; i++)
                WriteAdditionalTypeInfo(typeInfos[i]);

            if (assemId != 0)
                _writer.Write(assemId);
        }

        private void WriteAdditionalTypeInfo(BinaryTypeInfo info)
        {
            switch (info.BinaryType)
            {
                case BinaryType.Primitive:
                case BinaryType.PrimitiveArray:
                    _writer.Write((byte)info.PrimitiveType);
                    break;
                case BinaryType.SystemClass:
                    _writer.Write(info.TypeName);
                    break;
                case BinaryType.Class:
                    _writer.Write(info.TypeName);
                    _writer.Write(info.AssemblyId);
                    break;
            }
        }

        private void WriteMemberValue(Type declaredType, object value)
        {
            if (TryGetPrimitiveType(declaredType, out var primType))
            {
                WritePrimitiveValue(primType, value);
                return;
            }

            if (value is null)
            {
                _writer.Write((byte)BinaryHeaderRecord.ObjectNull);
                return;
            }

            if (value is string str)
            {
                WriteStringRecord(str);
                return;
            }

            if (declaredType == typeof(object) && TryGetPrimitiveType(value.GetType(), out var boxedPrimType))
            {
                _writer.Write((byte)BinaryHeaderRecord.MemberPrimitiveTyped);
                _writer.Write((byte)boxedPrimType);
                WritePrimitiveValue(boxedPrimType, value);
                return;
            }

            if (declaredType.IsValueType)
            {
                var inlineId = GetOrAssignObjectId(value, isValueTypeInline: true, out _);
                WriteObjectRecord(value, inlineId, isInlineValueType: true);
                return;
            }

            var refId = GetOrAssignObjectId(value, isValueTypeInline: false, out var isNew);
            if (isNew)
                _queue.Enqueue((value, refId));

            _writer.Write((byte)BinaryHeaderRecord.MemberReference);
            _writer.Write(refId);
        }

        private void WriteStringRecord(string value)
        {
            var stringId = GetOrAssignObjectId(value, isValueTypeInline: false, out var isNew);
            if (isNew)
            {
                _writer.Write((byte)BinaryHeaderRecord.BinaryObjectString);
                _writer.Write(stringId);
                _writer.Write(value);
            }
            else
            {
                _writer.Write((byte)BinaryHeaderRecord.MemberReference);
                _writer.Write(stringId);
            }
        }

        private void WriteArrayRecord(Array array, int objectId)
        {
            var arrayType = array.GetType();
            var elementType = arrayType.GetElementType()!;
            EnsureTypeAllowed(elementType, isConcreteInstance: false);

            var rank = array.Rank;
            var isSingleDimZeroBased = rank == 1 && array.GetLowerBound(0) == 0;

            if (isSingleDimZeroBased && elementType.IsPrimitive && TryGetPrimitiveType(elementType, out var primCode))
            {
                _writer.Write((byte)BinaryHeaderRecord.ArraySinglePrimitive);
                _writer.Write(objectId);
                _writer.Write(array.Length);
                _writer.Write((byte)primCode);
                WritePrimitiveArrayElements(array, primCode);
                return;
            }

            if (isSingleDimZeroBased && elementType == typeof(object))
            {
                _writer.Write((byte)BinaryHeaderRecord.ArraySingleObject);
                _writer.Write(objectId);
                _writer.Write(array.Length);
                WriteObjectArrayElements(array, elementType);
                return;
            }

            if (isSingleDimZeroBased && elementType == typeof(string))
            {
                _writer.Write((byte)BinaryHeaderRecord.ArraySingleString);
                _writer.Write(objectId);
                _writer.Write(array.Length);
                WriteObjectArrayElements(array, elementType);
                return;
            }

            // Emit any BinaryLibrary required for elementType BEFORE writing BinaryArray.
            var elementTypeInfo = ResolveBinaryTypeInfo(elementType, sampleValue: null);

            var hasOffset = false;
            for (var d = 0; d < rank; d++)
            {
                if (array.GetLowerBound(d) != 0)
                {
                    hasOffset = true;
                    break;
                }
            }

            BinaryArrayType binaryArrayType;
            if (rank == 1)
            {
                binaryArrayType = elementType.IsArray
                    ? (hasOffset ? BinaryArrayType.JaggedOffset : BinaryArrayType.Jagged)
                    : (hasOffset ? BinaryArrayType.SingleOffset : BinaryArrayType.Single);
            }
            else
            {
                binaryArrayType = hasOffset ? BinaryArrayType.RectangularOffset : BinaryArrayType.Rectangular;
            }

            _writer.Write((byte)BinaryHeaderRecord.BinaryArray);
            _writer.Write(objectId);
            _writer.Write((byte)binaryArrayType);
            _writer.Write(rank);

            for (var d = 0; d < rank; d++)
                _writer.Write(array.GetLength(d));

            if (hasOffset)
            {
                for (var d = 0; d < rank; d++)
                    _writer.Write(array.GetLowerBound(d));
            }

            _writer.Write((byte)elementTypeInfo.BinaryType);
            WriteAdditionalTypeInfo(elementTypeInfo);

            WriteObjectArrayElements(array, elementType);
        }

        private void WritePrimitiveArrayElements(Array array, PrimitiveType primCode)
        {
            switch (primCode)
            {
                case PrimitiveType.Boolean:
                    var bools = (bool[])array;
                    for (var i = 0; i < bools.Length; i++) _writer.Write(bools[i]);
                    break;
                case PrimitiveType.Byte:
                    _writer.Write((byte[])array);
                    break;
                case PrimitiveType.SByte:
                    var sbytes = (sbyte[])array;
                    for (var i = 0; i < sbytes.Length; i++) _writer.Write(sbytes[i]);
                    break;
                case PrimitiveType.Char:
                    var chars = (char[])array;
                    for (var i = 0; i < chars.Length; i++) _writer.Write(chars[i]);
                    break;
                case PrimitiveType.Int16:
                    var i16s = (short[])array;
                    for (var i = 0; i < i16s.Length; i++) _writer.Write(i16s[i]);
                    break;
                case PrimitiveType.UInt16:
                    var u16s = (ushort[])array;
                    for (var i = 0; i < u16s.Length; i++) _writer.Write(u16s[i]);
                    break;
                case PrimitiveType.Int32:
                    var i32s = (int[])array;
                    for (var i = 0; i < i32s.Length; i++) _writer.Write(i32s[i]);
                    break;
                case PrimitiveType.UInt32:
                    var u32s = (uint[])array;
                    for (var i = 0; i < u32s.Length; i++) _writer.Write(u32s[i]);
                    break;
                case PrimitiveType.Int64:
                    var i64s = (long[])array;
                    for (var i = 0; i < i64s.Length; i++) _writer.Write(i64s[i]);
                    break;
                case PrimitiveType.UInt64:
                    var u64s = (ulong[])array;
                    for (var i = 0; i < u64s.Length; i++) _writer.Write(u64s[i]);
                    break;
                case PrimitiveType.Single:
                    var singles = (float[])array;
                    for (var i = 0; i < singles.Length; i++) _writer.Write(singles[i]);
                    break;
                case PrimitiveType.Double:
                    var doubles = (double[])array;
                    for (var i = 0; i < doubles.Length; i++) _writer.Write(doubles[i]);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported primitive array element type '{primCode}'.");
            }
        }

        private void WriteObjectArrayElements(Array array, Type elementType)
        {
            var isValueElement = elementType.IsValueType;
            var nullCount = 0;

            if (array.Rank == 1 && array.GetLowerBound(0) == 0)
            {
                var length = array.Length;
                for (var i = 0; i < length; i++)
                {
                    var elem = array.GetValue(i);
                    if (elem is null)
                    {
                        nullCount++;
                        continue;
                    }

                    FlushNullRun(ref nullCount);
                    WriteArrayElement(elementType, isValueElement, elem);
                }
            }
            else
            {
                foreach (var elem in array)
                {
                    if (elem is null)
                    {
                        nullCount++;
                        continue;
                    }

                    FlushNullRun(ref nullCount);
                    WriteArrayElement(elementType, isValueElement, elem);
                }
            }

            FlushNullRun(ref nullCount);
        }

        private void FlushNullRun(ref int nullCount)
        {
            if (nullCount <= 0)
                return;

            if (nullCount == 1)
            {
                _writer.Write((byte)BinaryHeaderRecord.ObjectNull);
            }
            else if (nullCount < 256)
            {
                _writer.Write((byte)BinaryHeaderRecord.ObjectNullMultiple256);
                _writer.Write((byte)nullCount);
            }
            else
            {
                _writer.Write((byte)BinaryHeaderRecord.ObjectNullMultiple);
                _writer.Write(nullCount);
            }

            nullCount = 0;
        }

        private void WriteArrayElement(Type elementType, bool isValueElement, object elem)
        {
            if (TryGetPrimitiveType(elementType, out var elemPrim))
            {
                WritePrimitiveValue(elemPrim, elem);
                return;
            }

            if (elem is string str)
            {
                WriteStringRecord(str);
                return;
            }

            if (elementType == typeof(object) && TryGetPrimitiveType(elem.GetType(), out var boxedPrim))
            {
                _writer.Write((byte)BinaryHeaderRecord.MemberPrimitiveTyped);
                _writer.Write((byte)boxedPrim);
                WritePrimitiveValue(boxedPrim, elem);
                return;
            }

            if (isValueElement)
            {
                var inlineId = GetOrAssignObjectId(elem, isValueTypeInline: true, out _);
                WriteObjectRecord(elem, inlineId, isInlineValueType: true);
                return;
            }

            var refId = GetOrAssignObjectId(elem, isValueTypeInline: false, out var isNew);
            if (isNew)
                _queue.Enqueue((elem, refId));

            _writer.Write((byte)BinaryHeaderRecord.MemberReference);
            _writer.Write(refId);
        }

        private BinaryTypeInfo ResolveBinaryTypeInfo(Type declaredType, object sampleValue)
        {
            var effectiveType = declaredType;
            if (declaredType.IsInterface)
                effectiveType = sampleValue?.GetType() ?? typeof(object);

            EnsureTypeAllowed(effectiveType, isConcreteInstance: false);

            if (effectiveType == typeof(string))
                return new BinaryTypeInfo(BinaryType.String);

            if (effectiveType == typeof(object))
                return new BinaryTypeInfo(BinaryType.Object);

            if (effectiveType == typeof(object[]))
                return new BinaryTypeInfo(BinaryType.ObjectArray);

            if (effectiveType == typeof(string[]))
                return new BinaryTypeInfo(BinaryType.StringArray);

            if (effectiveType.IsArray &&
                effectiveType.GetArrayRank() == 1 &&
                effectiveType.GetElementType()!.IsPrimitive &&
                TryGetPrimitiveType(effectiveType.GetElementType()!, out var arrayPrim))
            {
                return new BinaryTypeInfo(BinaryType.PrimitiveArray, primitiveType: arrayPrim);
            }

            if (TryGetPrimitiveType(effectiveType, out var prim))
                return new BinaryTypeInfo(BinaryType.Primitive, primitiveType: prim);

            var asmName = GetClrAssemblyName(effectiveType);
            var typeName = GetClrTypeFullName(effectiveType);

            if (IsSystemAssembly(asmName))
                return new BinaryTypeInfo(BinaryType.SystemClass, typeName: typeName);

            var assemId = GetOrWriteAssemblyId(asmName);
            return new BinaryTypeInfo(BinaryType.Class, typeName: typeName, assemblyId: assemId);
        }

        private void WritePrimitiveValue(PrimitiveType primType, object value)
        {
            switch (primType)
            {
                case PrimitiveType.Boolean: _writer.Write((bool)value); break;
                case PrimitiveType.Byte: _writer.Write((byte)value); break;
                case PrimitiveType.SByte: _writer.Write((sbyte)value); break;
                case PrimitiveType.Char: _writer.Write((char)value); break;
                case PrimitiveType.Int16: _writer.Write((short)value); break;
                case PrimitiveType.UInt16: _writer.Write((ushort)value); break;
                case PrimitiveType.Int32: _writer.Write((int)value); break;
                case PrimitiveType.UInt32: _writer.Write((uint)value); break;
                case PrimitiveType.Int64: _writer.Write((long)value); break;
                case PrimitiveType.UInt64: _writer.Write((ulong)value); break;
                case PrimitiveType.Single: _writer.Write((float)value); break;
                case PrimitiveType.Double: _writer.Write((double)value); break;
                case PrimitiveType.Decimal:
                    _writer.Write(((decimal)value).ToString(CultureInfo.InvariantCulture));
                    break;
                case PrimitiveType.DateTime:
                    _writer.Write(((DateTime)value).ToBinary());
                    break;
                case PrimitiveType.TimeSpan:
                    _writer.Write(((TimeSpan)value).Ticks);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported primitive type '{primType}'.");
            }
        }
    }

    private static bool TryGetPrimitiveType(Type type, out PrimitiveType primitiveType)
    {
        if (type.IsEnum)
        {
            primitiveType = 0;
            return false;
        }

        switch (Type.GetTypeCode(type))
        {
            case TypeCode.Boolean: primitiveType = PrimitiveType.Boolean; return true;
            case TypeCode.Byte: primitiveType = PrimitiveType.Byte; return true;
            case TypeCode.SByte: primitiveType = PrimitiveType.SByte; return true;
            case TypeCode.Char: primitiveType = PrimitiveType.Char; return true;
            case TypeCode.Int16: primitiveType = PrimitiveType.Int16; return true;
            case TypeCode.UInt16: primitiveType = PrimitiveType.UInt16; return true;
            case TypeCode.Int32: primitiveType = PrimitiveType.Int32; return true;
            case TypeCode.UInt32: primitiveType = PrimitiveType.UInt32; return true;
            case TypeCode.Int64: primitiveType = PrimitiveType.Int64; return true;
            case TypeCode.UInt64: primitiveType = PrimitiveType.UInt64; return true;
            case TypeCode.Single: primitiveType = PrimitiveType.Single; return true;
            case TypeCode.Double: primitiveType = PrimitiveType.Double; return true;
            case TypeCode.Decimal: primitiveType = PrimitiveType.Decimal; return true;
            case TypeCode.DateTime: primitiveType = PrimitiveType.DateTime; return true;
        }

        if (type == typeof(TimeSpan))
        {
            primitiveType = PrimitiveType.TimeSpan;
            return true;
        }

        primitiveType = 0;
        return false;
    }

    private static string GetClrAssemblyName(Type type)
    {
        var current = type;
        while (current.HasElementType)
            current = current.GetElementType()!;

        var forwarded = current.GetCustomAttribute<TypeForwardedFromAttribute>(inherit: false);
        if (forwarded != null)
            return forwarded.AssemblyFullName;

        if (current.Assembly == CoreAssembly)
            return CoreAssemblyLegacyName;

        return current.Assembly.FullName!;
    }

    private static bool IsSystemAssembly(string assemblyName) =>
        string.Equals(assemblyName, CoreAssemblyLegacyName, StringComparison.Ordinal) ||
        string.Equals(assemblyName, CoreAssembly.FullName, StringComparison.Ordinal);

    private static string GetClrTypeFullName(Type type)
    {
        if (type.IsArray)
        {
            var rank = type.GetArrayRank();
            var suffix = rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]";
            return GetClrTypeFullName(type.GetElementType()!) + suffix;
        }

        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            var args = type.GetGenericArguments();
            var sb = new StringBuilder();
            sb.Append(def.FullName);
            sb.Append('[');
            for (var i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('[');
                sb.Append(GetClrTypeFullName(args[i]));
                sb.Append(", ");
                sb.Append(GetClrAssemblyName(args[i]));
                sb.Append(']');
            }
            sb.Append(']');
            return sb.ToString();
        }

        return type.FullName!;
    }

    private static SerializableMember[] GetSerializableMembers(Type type)
    {
        lock (MemberCacheLock)
        {
            if (MemberCache.TryGetValue(type, out var cached))
                return cached;
        }

        const BindingFlags instanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var list = new List<SerializableMember>();

#pragma warning disable SYSLIB0050 // Emulating BinaryFormatter's NonSerialized field filtering.
        var directAndVisibleFields = type.GetFields(instanceFlags);
        for (var i = 0; i < directAndVisibleFields.Length; i++)
        {
            var field = directAndVisibleFields[i];
            if ((field.Attributes & FieldAttributes.NotSerialized) != 0)
                continue;

            list.Add(new SerializableMember(field.Name, field));
        }

        for (var parent = type.BaseType; parent != null && parent != typeof(object); parent = parent.BaseType)
        {
            var basePrivateFields = parent.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (var i = 0; i < basePrivateFields.Length; i++)
            {
                var field = basePrivateFields[i];
                if (!field.IsPrivate || (field.Attributes & FieldAttributes.NotSerialized) != 0)
                    continue;

                list.Add(new SerializableMember(parent.Name + "+" + field.Name, field));
            }
        }
#pragma warning restore SYSLIB0050

        var result = list.ToArray();
        lock (MemberCacheLock)
        {
            MemberCache[type] = result;
        }

        return result;
    }

    private static void EnsureTypeAllowed(Type type, bool isConcreteInstance)
    {
        var t = type;
        while (t.HasElementType)
            t = t.GetElementType()!;

        if (t == typeof(object) || t == typeof(string) || t == typeof(BitArray) || TryGetPrimitiveType(t, out _))
            return;

        if (t.IsGenericType)
        {
            var defFullName = t.GetGenericTypeDefinition().FullName;
            if (defFullName is "System.Collections.Generic.List`1"
                or "System.Collections.Generic.SortedList`2"
                or "System.Collections.Generic.Dictionary`2"
                or "System.Collections.Generic.KeyValuePair`2"
                or "System.Collections.Generic.IComparer`1"
                or "System.Collections.Generic.IEqualityComparer`1"
                or "System.Collections.Generic.SortedList`2+KeyList"
                or "System.Collections.Generic.SortedList`2+ValueList"
                or "System.Collections.Generic.GenericComparer`1"
                or "System.Collections.Generic.ObjectComparer`1"
                or "System.Collections.Generic.EnumComparer`1"
                or "System.Collections.Generic.GenericEqualityComparer`1"
                or "System.Collections.Generic.ObjectEqualityComparer`1"
                or "System.Collections.Generic.EnumEqualityComparer`1")
            {
                foreach (var arg in t.GetGenericArguments())
                    EnsureTypeAllowed(arg, isConcreteInstance: false);
                return;
            }
        }

        if (t.FullName == "System.Collections.Generic.ByteEqualityComparer")
            return;

        if (t.Assembly == UltraDesAssembly)
        {
#pragma warning disable SYSLIB0050 // Checking [Serializable] attribute metadata for allow-list enforcement.
            if (!isConcreteInstance || t.IsEnum || (t.Attributes & TypeAttributes.Serializable) != 0)
                return;
#pragma warning restore SYSLIB0050

            throw new NotSupportedException(
                $"Type '{t.FullName}' is not marked [Serializable] and cannot be serialized in the legacy binary format.");
        }

        throw new NotSupportedException(
            $"Legacy binary serialization does not support type '{t.FullName}'.");
    }
}
