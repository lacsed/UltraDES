using System;
using System.Collections;
using System.Collections.Generic;
using System.Formats.Nrbf;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;

namespace UltraDES;

/// <summary>
/// Reads automata written by older versions of UltraDES with <c>BinaryFormatter</c> without ever running the
/// formatter: the stream is parsed with <see cref="NrbfDecoder"/> (the safe MS-NRBF reader of
/// <c>System.Formats.Nrbf</c>) and the object graph is rebuilt only for an allow-list of types.
/// </summary>
/// <remarks>
/// <para>
/// This follows the guidance of Microsoft for replacing <c>BinaryFormatter</c> deserialization
/// ("BinaryFormatter migration guide" and the documentation of <c>System.Formats.Nrbf.NrbfDecoder</c>). The payload
/// format is specified in [MS-NRBF]: .NET Remoting: Binary Format Data Structure (Microsoft Open Specifications).
/// </para>
/// <para>
/// Only the types that the legacy automaton serializer could emit are accepted: the <c>[Serializable]</c> types of
/// this assembly, <see cref="List{T}"/>, <see cref="SortedList{TKey, TValue}"/>, <see cref="Dictionary{TKey, TValue}"/>,
/// <see cref="BitArray"/>, <see cref="KeyValuePair{TKey, TValue}"/>, <see cref="object"/>, primitives and arrays of them.
/// Any other type name is rejected with <see cref="InvalidDataException"/>; no type is ever loaded by name from the
/// payload, so the stream cannot instantiate arbitrary types.
/// </para>
/// <para>
/// The restored graph matches the internal state that <c>BinaryFormatter</c> would produce, including the stored
/// capacity and version of <see cref="List{T}"/>, <see cref="SortedList{TKey, TValue}"/>, <see cref="Dictionary{TKey, TValue}"/>
/// and <see cref="BitArray"/>, so that resaving a loaded automaton reproduces the original bytes. Because
/// <c>NrbfDecoder</c> rejects <c>ObjectNullMultiple</c>/<c>ObjectNullMultiple256</c> records inside jagged or
/// rectangular arrays, the payload is first passed through <see cref="NrbfNullRunExpander"/>, which structurally
/// expands any such null runs into single <c>ObjectNull</c> records before decoding.
/// </para>
/// </remarks>
internal static class LegacyBinaryReader
{
    private const string AutomatonTypeName = "UltraDES.DeterministicFiniteAutomaton";
    private const int MaxDepth = 64;

    /// <summary>Reads a legacy <c>BinaryFormatter</c> automaton from <paramref name="stream"/>.</summary>
    /// <param name="stream">A readable stream positioned at the start of the legacy payload.</param>
    /// <returns>The reconstructed automaton, with the same internal state that <c>BinaryFormatter</c> would restore.</returns>
    /// <exception cref="InvalidDataException">The payload is malformed, contains a type outside the allow-list, or is not an automaton.</exception>
    public static DeterministicFiniteAutomaton ReadAutomaton(Stream stream)
    {
        byte[] payload;
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            payload = buffer.ToArray();
        }

        SerializationRecord root;
        try
        {
            // NrbfDecoder rejects ObjectNullMultiple/ObjectNullMultiple256 records inside jagged/rectangular arrays,
            // but genuine BinaryFormatter output can contain them (e.g. a List<T> whose capacity exceeds its count).
            // Structurally expand any such null runs into single ObjectNull records before decoding.
            var expanded = NrbfNullRunExpander.ExpandNullRuns(payload);
            root = NrbfDecoder.Decode(new MemoryStream(expanded));
        }
        catch (Exception ex) when (ex is System.Runtime.Serialization.SerializationException or EndOfStreamException
                                       or NotSupportedException or ArgumentException or OverflowException
                                       or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Invalid automaton binary file: malformed legacy (BinaryFormatter) payload.", ex);
        }

        if (root is not ClassRecord rootClass || rootClass.TypeName.FullName != AutomatonTypeName)
            throw new InvalidDataException("Invalid automaton binary file: the legacy payload does not contain a DeterministicFiniteAutomaton.");

        var materializer = new Materializer();
        object result;
        try
        {
            result = materializer.Materialize(rootClass, 0);
        }
        catch (Exception ex) when (ex is InvalidCastException or ArgumentException or NullReferenceException
                                       or IndexOutOfRangeException or OverflowException or FormatException
                                       or InvalidOperationException or KeyNotFoundException or NotSupportedException
                                       or System.Runtime.Serialization.SerializationException or EndOfStreamException)
        {
            throw new InvalidDataException("Invalid automaton binary file: the legacy payload does not match the automaton layout.", ex);
        }

        var dfa = (DeterministicFiniteAutomaton)result;
        dfa.ValidateRestoredStructure();
        return dfa;
    }

    private sealed class Materializer
    {
        private readonly Dictionary<SerializationRecordId, object> _objects = new();

        public object Materialize(object raw, int depth)
        {
            if (depth > MaxDepth)
                throw new InvalidDataException("Invalid automaton binary file: the legacy payload is nested too deeply.");

            switch (raw)
            {
                case null:
                    return null;
                case ClassRecord c:
                    return MaterializeClass(c, depth);
                case ArrayRecord a:
                    return MaterializeArray(a, depth);
                case PrimitiveTypeRecord p:
                    return p.Value;
                case SerializationRecord r when r.RecordType == SerializationRecordType.ObjectNull
                                                  || r.RecordType == SerializationRecordType.ObjectNullMultiple
                                                  || r.RecordType == SerializationRecordType.ObjectNullMultiple256:
                    return null;
                case SerializationRecord r:
                    throw new InvalidDataException($"Invalid automaton binary file: unsupported record type {r.RecordType}.");
                default:
                    return raw; // already a primitive (int, bool, string, ...)
            }
        }

        private object MaterializeClass(ClassRecord record, int depth)
        {
            if (_objects.TryGetValue(record.Id, out var existing))
                return existing;

            var typeName = record.TypeName;
            var simple = typeName.FullName;

            // Comparers created by the framework are replaced by the default comparer of the key type.
            if (typeName.IsConstructedGenericType && typeName.GetGenericTypeDefinition().FullName == "System.Collections.Generic.GenericComparer`1")
            {
                var keyType = ResolveType(typeName.GetGenericArguments()[0]);
                var cmp = typeof(Comparer<>).MakeGenericType(keyType).GetProperty("Default")!.GetValue(null);
                _objects[record.Id] = cmp;
                return cmp;
            }

            var type = ResolveType(typeName);

            if (type == typeof(object))
                return Remember(record.Id, new object());

            if (type.IsEnum)
                return Remember(record.Id, Enum.ToObject(type, record.GetRawValue("value__")));

            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                if (def == typeof(List<>)) return MaterializeList(record, type, depth);
                if (def == typeof(SortedList<,>)) return MaterializeSortedList(record, type, depth);
                if (def == typeof(Dictionary<,>)) return MaterializeDictionary(record, type, depth);
                if (def == typeof(KeyValuePair<,>)) return MaterializeKeyValuePair(record, type, depth);
            }

            if (type == typeof(BitArray))
                return MaterializeBitArray(record, depth);

            // [Serializable] types of this assembly: restore the fields by name.
            var instance = RuntimeHelpers.GetUninitializedObject(type);
            _objects[record.Id] = instance;
            foreach (var name in record.MemberNames)
            {
                var field = FindField(type, name)
                            ?? throw new InvalidDataException($"Invalid automaton binary file: unknown field '{name}' on {type.FullName}.");
                var value = Materialize(record.GetRawValue(name), depth + 1);
                field.SetValue(instance, Convert(value, field.FieldType));
            }

            RestoreCachedHashCodes(instance);
            return instance;
        }

        /// <summary>
        /// Events and compound states cache a hash code that, for strings, changes from process to process in .NET
        /// Core and later; the cached value stored in an old file would not match a freshly built equal object.
        /// </summary>
        private static void RestoreCachedHashCodes(object instance)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            switch (instance)
            {
                case Event ev:
                    typeof(Event).GetField("_hashcode", flags)!.SetValue(ev, ev.Alias.GetHashCode());
                    break;
                case CompoundState cs:
                    var hashCode = 0;
                    foreach (var q in cs.S)
                    {
                        var hash = q.GetHashCode();
                        hashCode = 7 * (hashCode ^ hash) + 3 * hash;
                    }

                    typeof(CompoundState).GetField("_hashcode", flags)!.SetValue(cs, hashCode);
                    break;
            }
        }

        private object Remember(SerializationRecordId id, object value)
        {
            _objects[id] = value;
            return value;
        }

        private object MaterializeList(ClassRecord record, Type listType, int depth)
        {
            // BinaryFormatter restores a List<T> by assigning its serialized backing array as-is, so the in-memory
            // capacity equals the stored _items length (not the element count). Rebuilding via Add would grow the
            // backing array to a different capacity and emit spare null slots on resave; restore the fields instead.
            var list = RuntimeHelpers.GetUninitializedObject(listType);
            _objects[record.Id] = list;

            var size = (int)record.GetRawValue("_size");
            var rawItems = record.GetRawValue("_items");
            Array items;
            if (rawItems is ArrayRecord itemsRecord)
            {
                items = (Array)Materialize(itemsRecord, depth + 1);
            }
            else if (rawItems is null or SerializationRecord
                     {
                         RecordType: SerializationRecordType.ObjectNull or SerializationRecordType.ObjectNullMultiple
                             or SerializationRecordType.ObjectNullMultiple256
                     })
            {
                items = Array.CreateInstance(listType.GetGenericArguments()[0], 0);
            }
            else
            {
                throw new InvalidDataException("Invalid automaton binary file: list backing array is missing.");
            }

            if (size < 0 || size > items.Length)
                throw new InvalidDataException("Invalid automaton binary file: list size exceeds its backing array.");

            SetField(list, "_items", items);
            SetField(list, "_size", size);
            if (record.HasMember("_version"))
                SetField(list, "_version", (int)record.GetRawValue("_version"));

            return list;
        }

        private object MaterializeSortedList(ClassRecord record, Type type, int depth)
        {
            // As with List<T>, BinaryFormatter restores the keys/values backing arrays with their stored capacity,
            // plus _size, version and comparer. Restore every serialized field so a resave is byte-identical.
            var sorted = RuntimeHelpers.GetUninitializedObject(type);
            _objects[record.Id] = sorted;
            foreach (var name in record.MemberNames)
            {
                var field = FindField(type, name)
                            ?? throw new InvalidDataException($"Invalid automaton binary file: unknown field '{name}' on {type.FullName}.");
                var value = Materialize(record.GetRawValue(name), depth + 1);
                field.SetValue(sorted, Convert(value, field.FieldType));
            }

            var size = (int)record.GetRawValue("_size");
            var keys = (Array)type.GetField("keys", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sorted)!;
            var values = (Array)type.GetField("values", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sorted)!;
            if (size < 0 || size > keys.Length || size > values.Length)
                throw new InvalidDataException("Invalid automaton binary file: sorted list size exceeds its backing arrays.");

            return sorted;
        }

        private static void SetField(object instance, string name, object value)
        {
            var field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                        ?? throw new InvalidDataException($"Invalid automaton binary file: missing field '{name}' on {instance.GetType().FullName}.");
            field.SetValue(instance, value);
        }

        private object MaterializeDictionary(ClassRecord record, Type type, int depth)
        {
            var args = type.GetGenericArguments();
            object comparer = args[0] == typeof(StatesTuple) ? StatesTupleComparator.GetInstance() : null;

            // BinaryFormatter restores the stored bucket capacity (HashSize) and Version; allocate with that
            // capacity so the rebuilt dictionary has the same internal array sizes, then restore the version.
            var hashSize = record.HasMember("HashSize") ? (int)record.GetRawValue("HashSize") : 0;
            var dictionary = (IDictionary)(comparer == null
                ? hashSize > 0 ? Activator.CreateInstance(type, hashSize)! : Activator.CreateInstance(type)!
                : hashSize > 0 ? Activator.CreateInstance(type, hashSize, comparer)! : Activator.CreateInstance(type, comparer)!);
            _objects[record.Id] = dictionary;
            if (record.HasMember("KeyValuePairs") && record.GetRawValue("KeyValuePairs") is ArrayRecord pairsRecord)
            {
                var pairs = (Array)Materialize(pairsRecord, depth + 1);
                var kvpType = typeof(KeyValuePair<,>).MakeGenericType(args);
                var keyProp = kvpType.GetProperty("Key")!;
                var valueProp = kvpType.GetProperty("Value")!;
                foreach (var pair in pairs)
                    dictionary.Add(keyProp.GetValue(pair)!, valueProp.GetValue(pair));
            }

            if (record.HasMember("Version"))
                SetField(dictionary, "_version", (int)record.GetRawValue("Version"));

            return dictionary;
        }

        private object MaterializeKeyValuePair(ClassRecord record, Type type, int depth)
        {
            var args = type.GetGenericArguments();
            var key = Convert(Materialize(record.GetRawValue("key"), depth + 1), args[0]);
            var value = Convert(Materialize(record.GetRawValue("value"), depth + 1), args[1]);
            return Remember(record.Id, Activator.CreateInstance(type, key, value)!);
        }

        private object MaterializeBitArray(ClassRecord record, int depth)
        {
            var names = new HashSet<string>(record.MemberNames);
            var arrayName = names.Contains("m_array") ? "m_array" : "_array";
            var lengthName = names.Contains("m_length") ? "m_length" : "_length";
            var versionName = names.Contains("m_version") ? "m_version" : "_version";
            var ints = (int[])Materialize(record.GetRawValue(arrayName), depth + 1);
            var length = (int)record.GetRawValue(lengthName);
            if (length < 0 || (long)length > (long)ints.Length * 32)
                throw new InvalidDataException("Invalid automaton binary file: BitArray length exceeds its backing array.");

            // Assign the stored fields directly (as BinaryFormatter does) so the backing array, length and version
            // match exactly; constructing via new BitArray(ints) would copy the array and bump the version.
            var bits = (BitArray)RuntimeHelpers.GetUninitializedObject(typeof(BitArray));
            _objects[record.Id] = bits;

            // The serialized form is always the .NET Framework layout (m_array as int[], m_length, _version), but the
            // runtime layout changed in .NET 10: BitArray moved to System.Private.CoreLib and now keeps its bits in a
            // byte[] _array plus an int _bitLength (its .NET 10 deserialization constructor converts m_array to bytes).
            // On .NET Framework, .NET Core and .NET 5-9 the backing field is an int[] (m_array).
            var arrayField = FindBitArrayField("_array", "m_array");
            if (arrayField.FieldType == typeof(byte[]))
            {
                arrayField.SetValue(bits, ConvertIntStorageToByteStorage(ints, length));
                SetBitArrayField(bits, new[] { "_bitLength" }, length);
            }
            else
            {
                SetBitArrayField(bits, new[] { "_array", "m_array" }, ints);
                SetBitArrayField(bits, new[] { "_length", "m_length" }, length);
            }

            if (names.Contains(versionName))
                SetBitArrayField(bits, new[] { "_version", "m_version" }, (int)record.GetRawValue(versionName));
            return bits;
        }

        /// <summary>
        /// Converts the <see cref="int"/> storage of a serialized <see cref="BitArray"/> (<c>m_array</c>) into the
        /// <see cref="byte"/> storage used by <see cref="BitArray"/> since .NET 10.
        /// </summary>
        /// <param name="ints">The serialized backing array, with 32 bits per element in little-endian bit order.</param>
        /// <param name="bitLength">The serialized number of bits (<c>m_length</c>).</param>
        /// <returns>A byte array holding the same bits, laid out as the .NET 10 <see cref="BitArray"/> expects.</returns>
        /// <remarks>
        /// This mirrors the .NET 10 deserialization constructor of <see cref="BitArray"/>
        /// (<c>BitArray(SerializationInfo, StreamingContext)</c> in dotnet/runtime,
        /// src/libraries/System.Private.CoreLib/src/System/Collections/BitArray.cs): the byte storage holds enough
        /// bytes for <paramref name="bitLength"/> bits, rounded up to a multiple of 4 bytes, and the serialized
        /// integers are copied into it as little-endian bytes (reversed per integer on big-endian machines). When the
        /// serialized array is longer than that (spare capacity), the storage keeps every serialized integer.
        /// </remarks>
        private static byte[] ConvertIntStorageToByteStorage(int[] ints, int bitLength)
        {
            var alignedLength = (((bitLength + 7) >> 3) + 3) & ~3;
            var bytes = new byte[Math.Max(alignedLength, ints.Length * 4)];
            if (BitConverter.IsLittleEndian)
            {
                Buffer.BlockCopy(ints, 0, bytes, 0, ints.Length * 4);
            }
            else
            {
                for (var i = 0; i < ints.Length; i++)
                {
                    var value = ints[i];
                    bytes[4 * i] = (byte)value;
                    bytes[4 * i + 1] = (byte)(value >> 8);
                    bytes[4 * i + 2] = (byte)(value >> 16);
                    bytes[4 * i + 3] = (byte)(value >> 24);
                }
            }

            return bytes;
        }

        private static FieldInfo FindBitArrayField(params string[] candidateNames)
        {
            foreach (var name in candidateNames)
            {
                var field = typeof(BitArray).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (field != null)
                    return field;
            }

            throw new InvalidDataException("Invalid automaton binary file: BitArray backing field not found.");
        }

        private static void SetBitArrayField(BitArray bits, string[] candidateNames, object value)
        {
            FindBitArrayField(candidateNames).SetValue(bits, value);
        }

        private object MaterializeArray(ArrayRecord record, int depth)
        {
            if (_objects.TryGetValue(record.Id, out var existing))
                return existing;

            if (record.Rank != 1)
                throw new InvalidDataException("Invalid automaton binary file: multi-dimensional arrays are not supported.");

            var arrayType = ResolveType(record.TypeName);
            if (!arrayType.IsArray)
                throw new InvalidDataException("Invalid automaton binary file: array record with a non-array type.");
            var elementType = arrayType.GetElementType()!;

            Array result;
            if (IsPrimitiveLike(elementType))
            {
                result = record.GetArray(arrayType);
                // NrbfDecoder returns the shared Array.Empty<T>() singleton for zero-length arrays, but
                // BinaryFormatter restores a distinct array per record. Allocate a fresh empty array so that
                // separate empty-array records do not collapse into one shared instance on resave.
                if (result.Length == 0)
                    result = Array.CreateInstance(elementType, 0);
            }
            else
            {
                // Arrays of objects, or jagged arrays: obtain the element records, then rebuild each element.
                var records = record is SZArrayRecord<SerializationRecord> sz ? sz.GetArray(allowNulls: true) : record.GetArray(arrayType);
                result = Array.CreateInstance(elementType, records.Length);
                _objects[record.Id] = result;
                var i = 0;
                foreach (var element in records)
                    result.SetValue(Convert(Materialize(element, depth + 1), elementType), i++);
            }

            _objects[record.Id] = result;
            return result;
        }

        private static bool IsPrimitiveLike(Type t) =>
            t.IsPrimitive || t == typeof(string);

        private static object Convert(object value, Type target)
        {
            if (value == null) return null;
            if (target.IsInstanceOfType(value)) return value;
            if (target.IsEnum) return Enum.ToObject(target, value);
            return System.Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static FieldInfo FindField(Type type, string recordName)
        {
            // Inherited fields are written as "DeclaringType+fieldName".
            string declaring = null;
            var name = recordName;
            var plus = recordName.IndexOf('+');
            if (plus >= 0)
            {
                declaring = recordName.Substring(0, plus);
                name = recordName.Substring(plus + 1);
            }

            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                if (declaring != null && t.Name != declaring) continue;
                var field = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }

            return null;
        }

        private static Type ResolveType(TypeName name)
        {
            if (name.IsArray)
            {
                if (!name.IsSZArray)
                    throw new InvalidDataException("Invalid automaton binary file: multi-dimensional arrays are not supported.");
                return ResolveType(name.GetElementType()).MakeArrayType();
            }

            if (name.IsConstructedGenericType)
            {
                var definition = name.GetGenericTypeDefinition().FullName switch
                {
                    "System.Collections.Generic.List`1" => typeof(List<>),
                    "System.Collections.Generic.SortedList`2" => typeof(SortedList<,>),
                    "System.Collections.Generic.Dictionary`2" => typeof(Dictionary<,>),
                    "System.Collections.Generic.KeyValuePair`2" => typeof(KeyValuePair<,>),
                    _ => throw Rejected(name)
                };
                var arguments = new List<Type>();
                foreach (var argument in name.GetGenericArguments())
                    arguments.Add(ResolveType(argument));
                return definition.MakeGenericType(arguments.ToArray());
            }

            var full = name.FullName;
            switch (full)
            {
                case "System.Object": return typeof(object);
                case "System.String": return typeof(string);
                case "System.Boolean": return typeof(bool);
                case "System.Byte": return typeof(byte);
                case "System.SByte": return typeof(sbyte);
                case "System.Int16": return typeof(short);
                case "System.UInt16": return typeof(ushort);
                case "System.Int32": return typeof(int);
                case "System.UInt32": return typeof(uint);
                case "System.Int64": return typeof(long);
                case "System.UInt64": return typeof(ulong);
                case "System.Char": return typeof(char);
                case "System.Single": return typeof(float);
                case "System.Double": return typeof(double);
                case "System.Collections.BitArray": return typeof(BitArray);
            }

            if (full.StartsWith("UltraDES.", StringComparison.Ordinal))
            {
                var type = typeof(LegacyBinaryReader).Assembly.GetType(full, throwOnError: false, ignoreCase: false);
#pragma warning disable SYSLIB0050 // Preserve the legacy format's Serializable metadata check, as in LegacyBinaryWriter.
                if (type != null && (type.IsSerializable || type.IsEnum))
                    return type;
#pragma warning restore SYSLIB0050
            }

            throw Rejected(name);
        }

        private static InvalidDataException Rejected(TypeName name) =>
            new($"Invalid automaton binary file: the legacy payload refers to the type '{name.FullName}', which is not allowed.");
    }
}
