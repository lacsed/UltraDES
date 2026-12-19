using System;

namespace UltraDES
{
    /// <summary>
    /// Represents a compact bit-packed tuple of integer state indices from multiple component automata, stored inside
    /// an array of 32-bit unsigned integers.
    /// </summary>
    /// <remarks>
    /// Used during parallel composition, product, and supervisor synthesis to represent composite state vectors with
    /// minimal memory overhead. Compare instances by value using <see cref="StatesTupleComparator"/>.
    /// </remarks>
    [Serializable]
    public struct StatesTuple
    {

        /// <summary>
        /// Gets the underlying array of 32-bit unsigned integer words holding the bit-packed component state indices.
        /// </summary>
        /// <value>
        /// The backing <see cref="uint"/> array, or <c>null</c> for a default-constructed instance.
        /// </value>
        public uint[] MData { get; private set; }

        /// <summary>
        /// Initializes an unallocated <see cref="StatesTuple"/> whose <see cref="MData"/> is <c>null</c>.
        /// </summary>
        public StatesTuple()
        {}

        /// <summary>
        /// Initializes a new <see cref="StatesTuple"/> with a backing array of <paramref name="size"/> 32-bit words
        /// and immediately packs <paramref name="states"/> according to <paramref name="bits"/>.
        /// </summary>
        /// <param name="states">The array of non-negative component state indices to pack. Must not be <c>null</c>.</param>
        /// <param name="bits">
        /// The per-component bit-shift offsets within each 32-bit word. Each entry equal to <c>0</c> starts a new
        /// word in <see cref="MData"/>; <c>bits[0]</c> must be <c>0</c>.
        /// </param>
        /// <param name="size">
        /// The number of 32-bit words to allocate for <see cref="MData"/>; must be at least the number of zero entries
        /// in <paramref name="bits"/>.
        /// </param>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown if <c>bits[0]</c> is non-zero, if <paramref name="size"/> is too small, or if
        /// <paramref name="states"/> is shorter than <paramref name="bits"/>.
        /// </exception>
        public StatesTuple(int[] states, int[] bits, int size) : this()
        {
            MData = new uint[size];
            Set(states, bits);
        }

        /// <summary>
        /// Initializes a new <see cref="StatesTuple"/> with a zero-initialized backing array of
        /// <paramref name="size"/> 32-bit words.
        /// </summary>
        /// <param name="size">The number of 32-bit words to allocate for <see cref="MData"/>.</param>
        public StatesTuple(int size) : this() => MData = new uint[size];

        // A scratch tuple may be looked up repeatedly, but only an owned copy may escape into a collection.
        internal StatesTuple Copy() => new StatesTuple { MData = (uint[])MData.Clone() };

        /// <summary>
        /// Packs component state indices from <paramref name="states"/> into <see cref="MData"/> using the bit-shift
        /// layout specified by <paramref name="bits"/>.
        /// </summary>
        /// <param name="states">
        /// The component state indices to encode; each value must fit within its allocated bit field to avoid
        /// overflowing into neighboring fields. Must not be <c>null</c>.
        /// </param>
        /// <param name="bits">
        /// The bit-shift offset for each component within its 32-bit word. Whenever <c>bits[i] == 0</c>, packing
        /// advances to the next word in <see cref="MData"/> and clears it to <c>0</c>; <c>bits[0]</c> must be
        /// <c>0</c>.
        /// </param>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown if <c>bits[0]</c> is non-zero, if <see cref="MData"/> has fewer words than zero entries in
        /// <paramref name="bits"/>, or if <paramref name="states"/> is shorter than <paramref name="bits"/>.
        /// </exception>
        /// <remarks>Runs in O(|<paramref name="bits"/>|) time and O(1) auxiliary space.</remarks>
        public void Set(int[] states, int[] bits)
        {
            var j = -1;
            for (var i = 0; i < bits.Length; i++)
            {
                if (bits[i] == 0)
                {
                    ++j;
                    MData[j] = 0;
                }
                unchecked
                {
                    MData[j] += ((uint)states[i] << bits[i]);
                }
            }
        }
        /// <summary>
        /// Unpacks the bit-packed component state indices from <see cref="MData"/> into <paramref name="states"/>.
        /// </summary>
        /// <param name="states">
        /// The destination array overwritten with the decoded component state indices. Must not be <c>null</c>.
        /// </param>
        /// <param name="bits">
        /// The bit-shift offset for each component within its 32-bit word (matching the layout passed to
        /// <see cref="Set"/>); <c>bits[0]</c> must be <c>0</c>.
        /// </param>
        /// <param name="maxSize">
        /// The per-component bitmask (typically <c>(1 &lt;&lt; width) - 1</c>) applied after right-shifting to isolate
        /// each component's state index.
        /// </param>
        /// <exception cref="IndexOutOfRangeException">
        /// Thrown if <c>bits[0]</c> is non-zero, if <see cref="MData"/> has too few words, or if
        /// <paramref name="bits"/> or <paramref name="maxSize"/> is shorter than <paramref name="states"/>.
        /// </exception>
        /// <remarks>Runs in O(|<paramref name="states"/>|) time and O(1) auxiliary space.</remarks>
        public void Get(int[] states, int[] bits, int[] maxSize)
        {
            var j = -1;
            for (var i = 0; i < states.Length; i++)
            {
                if (bits[i] == 0) j++;
                unchecked
                {
                    states[i] = (int)(MData[j] >> bits[i]) & maxSize[i];
                }
                
            }
        }

    }


}
