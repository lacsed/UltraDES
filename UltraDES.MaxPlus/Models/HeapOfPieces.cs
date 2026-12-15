using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES.MaxPlus;

/// <summary>
/// A piece of a heap of pieces: a resource-occupancy pattern described by a lower and an upper
/// contour over the set of slots (resources) <c>R(a)</c> it occupies.
/// </summary>
/// <remarks>
/// <para>
/// A piece <c>a</c> occupies the slots <c>R(a)</c> = the (common) key set of <see cref="Lower"/> and
/// <see cref="Upper"/>. When dropped on a heap whose upper contour is <c>x</c>, it falls until its
/// lower contour rests on the heap: its upper contour becomes
/// <c>y_r = max_{s ∈ R(a)} (Upper(a, r) − Lower(a, s) + x_s)</c> for <c>r ∈ R(a)</c>, while slots
/// outside <c>R(a)</c> are unchanged. This is exactly the max-plus linear map
/// <see cref="HeapModel.Morphism"/>. The rectangular piece <see cref="Task"/> (lower contour 0,
/// upper contour equal to the duration on every occupied slot) models a task that holds all its
/// resources simultaneously for the whole duration.
/// </para>
/// <para>
/// See Gaubert and Mairesse (1999), "Modeling and analysis of timed Petri nets using heaps of
/// pieces", <i>IEEE Transactions on Automatic Control</i> 44(4), 683–697, Sections II–III;
/// Viennot (1986), "Heaps of pieces, I: basic definitions and combinatorial lemmas";
/// Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton University
/// Press, Chapter 11.
/// </para>
/// </remarks>
public sealed record HeapPiece
{
    /// <summary>
    /// Creates a piece from its lower and upper contours.
    /// </summary>
    /// <param name="lower">
    /// The lower contour: a map from slot name to the (finite) height at which the piece rests on
    /// that slot. Its key set is the set of occupied slots <c>R(a)</c>.
    /// </param>
    /// <param name="upper">
    /// The upper contour: a map from slot name to the (finite) height of the top of the piece on
    /// that slot. Must have exactly the same key set as <paramref name="lower"/>, with
    /// <c>lower[r] ≤ upper[r]</c> on every slot.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="lower"/> or <paramref name="upper"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A slot name is null, a contour value is NaN or infinite, the two key sets differ, or
    /// <c>lower[r] &gt; upper[r]</c> for some slot <c>r</c>.
    /// </exception>
    /// <remarks>
    /// Both dictionaries are copied, so later mutation of the caller's dictionaries does not affect
    /// the piece. See Gaubert and Mairesse (1999), Sections II–III; Heidergott et al. (2006),
    /// Chapter 11.
    /// </remarks>
    public HeapPiece(IReadOnlyDictionary<string, double> lower, IReadOnlyDictionary<string, double> upper)
    {
        if (lower is null) throw new ArgumentNullException(nameof(lower));
        if (upper is null) throw new ArgumentNullException(nameof(upper));
        if (lower.Count != upper.Count)
            throw new ArgumentException("The lower and upper contours must occupy the same set of slots.", nameof(upper));

        var lowerCopy = new Dictionary<string, double>(lower.Count, StringComparer.Ordinal);
        foreach (var (slot, value) in lower)
        {
            if (slot is null) throw new ArgumentException("Slot names must not be null.", nameof(lower));
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"Lower contour of slot '{slot}' must be finite.", nameof(lower));
            lowerCopy[slot] = value == 0.0 ? 0.0 : value;
        }
        var upperCopy = new Dictionary<string, double>(upper.Count, StringComparer.Ordinal);
        foreach (var (slot, value) in upper)
        {
            if (slot is null) throw new ArgumentException("Slot names must not be null.", nameof(upper));
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"Upper contour of slot '{slot}' must be finite.", nameof(upper));
            if (!lowerCopy.TryGetValue(slot, out var low))
                throw new ArgumentException($"Slot '{slot}' appears in the upper contour but not in the lower contour.", nameof(upper));
            if (low > value)
                throw new ArgumentException($"Slot '{slot}': the lower contour ({low}) exceeds the upper contour ({value}).", nameof(upper));
            upperCopy[slot] = value == 0.0 ? 0.0 : value;
        }
        Lower = lowerCopy;
        Upper = upperCopy;
    }

    /// <summary>
    /// The lower contour of the piece: for each occupied slot <c>r ∈ R(a)</c>, the height at which
    /// the piece rests on that slot. Its key set is the set of occupied slots.
    /// </summary>
    /// <value>A read-only map from slot name to finite contour height.</value>
    /// <remarks>See Gaubert and Mairesse (1999), Section II.</remarks>
    public IReadOnlyDictionary<string, double> Lower { get; }

    /// <summary>
    /// The upper contour of the piece: for each occupied slot <c>r ∈ R(a)</c>, the height of the top
    /// of the piece on that slot, with <c>Lower[r] ≤ Upper[r]</c>.
    /// </summary>
    /// <value>A read-only map from slot name to finite contour height, with the same key set as <see cref="Lower"/>.</value>
    /// <remarks>See Gaubert and Mairesse (1999), Section II.</remarks>
    public IReadOnlyDictionary<string, double> Upper { get; }

    /// <summary>
    /// Creates the rectangular piece of a task that holds all the given slots simultaneously for
    /// <paramref name="duration"/> time units: lower contour 0 and upper contour
    /// <paramref name="duration"/> on every slot.
    /// </summary>
    /// <param name="duration">The task duration (finite and non-negative).</param>
    /// <param name="slots">
    /// The slots (resources) the task occupies; names must be non-null and distinct. An empty list
    /// yields the empty piece, which acts as the identity of the heap monoid.
    /// </param>
    /// <returns>The piece with <c>Lower[r] = 0</c> and <c>Upper[r] = duration</c> for every slot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="slots"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="duration"/> is NaN or infinite, a slot name is null, or a slot name is duplicated.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative.</exception>
    /// <remarks>
    /// This is the "task" model of Gaubert and Mairesse (1999), Section III (see also the
    /// resource-sharing examples of Heidergott et al. 2006, Chapter 11): the task starts when all its
    /// resources are free and releases them after <paramref name="duration"/>.
    /// </remarks>
    public static HeapPiece Task(double duration, params string[] slots)
    {
        if (double.IsNaN(duration) || double.IsInfinity(duration))
            throw new ArgumentException("Duration must be finite.", nameof(duration));
        if (duration < 0)
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Duration must be non-negative.");
        if (slots is null) throw new ArgumentNullException(nameof(slots));
        var lower = new Dictionary<string, double>(slots.Length, StringComparer.Ordinal);
        var upper = new Dictionary<string, double>(slots.Length, StringComparer.Ordinal);
        foreach (var slot in slots)
        {
            if (slot is null) throw new ArgumentException("Slot names must not be null.", nameof(slots));
            if (lower.ContainsKey(slot)) throw new ArgumentException($"Duplicate slot '{slot}'.", nameof(slots));
            lower[slot] = 0.0;
            upper[slot] = duration == 0.0 ? 0.0 : duration;
        }
        return new HeapPiece(lower, upper);
    }
}

/// <summary>
/// A heap model: a set of slots (resources) and a piece for each event, with the associated
/// max-plus morphism that maps words to heap upper contours and heights.
/// </summary>
/// <remarks>
/// <para>
/// Pieces pile up according to the heap-of-pieces monoid: pieces on disjoint slots commute, pieces
/// sharing a slot stack in the order of the word. The upper contour of the heap built by a word
/// <c>w = a_1 … a_n</c> is computed by the max-plus linear recursion
/// <c>x(w·a) = M(a) ⊗ x(w)</c>, <c>x(ε) = </c> the initial contour (default all <c>e = 0</c>), where
/// <c>M(a)</c> is the morphism matrix of <see cref="Morphism"/>. The height of the heap is
/// <c>max_r x(w)_r</c>: the completion time of the schedule described by the word when every task
/// starts as early as its resources allow.
/// </para>
/// <para>
/// Matrix convention (Baccelli et al.): a finite entry <c>M(a)[r, s]</c> is an arc <c>s → r</c>,
/// because <c>x_r</c> after dropping <c>a</c> depends on <c>x_s</c> before.
/// </para>
/// <para>
/// See Gaubert and Mairesse (1999), "Modeling and analysis of timed Petri nets using heaps of
/// pieces", <i>IEEE Transactions on Automatic Control</i> 44(4), 683–697, Sections II–III;
/// Gaubert (1995), "Performance evaluation of (max,+) automata", <i>IEEE Transactions on Automatic
/// Control</i> 40(12), 2014–2025; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at
/// Work</i>, Princeton University Press, Chapter 11.
/// </para>
/// </remarks>
public sealed class HeapModel
{
    private readonly Dictionary<AbstractEvent, MaxPlusMatrix> _morphisms;

    /// <summary>
    /// Creates a heap model over the given slots with one piece per event.
    /// </summary>
    /// <param name="slots">The slot (resource) names, in matrix row/column order; non-null and distinct.</param>
    /// <param name="pieces">
    /// The piece of each event. Every slot occupied by a piece must be declared in
    /// <paramref name="slots"/>. Events without a piece cannot appear in words.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="slots"/> or <paramref name="pieces"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A slot name is null or duplicated, an event key or piece value is null, or a piece occupies
    /// an undeclared slot.
    /// </exception>
    /// <remarks>
    /// The slot sequence and the piece dictionary are copied. The morphism matrix of every event is
    /// precomputed once. See Gaubert and Mairesse (1999), Sections II–III.
    /// </remarks>
    public HeapModel(IEnumerable<string> slots, IReadOnlyDictionary<AbstractEvent, HeapPiece> pieces)
    {
        if (slots is null) throw new ArgumentNullException(nameof(slots));
        if (pieces is null) throw new ArgumentNullException(nameof(pieces));
        Slots = slots.ToArray();
        var slotIndex = new Dictionary<string, int>(Slots.Count, StringComparer.Ordinal);
        for (var i = 0; i < Slots.Count; i++)
        {
            var slot = Slots[i] ?? throw new ArgumentException("Slot names must not be null.", nameof(slots));
            if (slotIndex.ContainsKey(slot)) throw new ArgumentException($"Duplicate slot '{slot}'.", nameof(slots));
            slotIndex[slot] = i;
        }

        var piecesCopy = new Dictionary<AbstractEvent, HeapPiece>(pieces.Count);
        _morphisms = new Dictionary<AbstractEvent, MaxPlusMatrix>(pieces.Count);
        var n = Slots.Count;
        foreach (var (a, piece) in pieces)
        {
            if (a is null) throw new ArgumentException("Event keys must not be null.", nameof(pieces));
            if (piece is null) throw new ArgumentException($"The piece of event '{a}' is null.", nameof(pieces));
            foreach (var slot in piece.Lower.Keys)
                if (!slotIndex.ContainsKey(slot))
                    throw new ArgumentException($"Event '{a}' occupies undeclared slot '{slot}'.", nameof(pieces));
            piecesCopy[a] = piece;

            // M(a)[r, s] = Upper(a, r) − Lower(a, s) for r, s ∈ R(a); e on the diagonal outside
            // R(a); ε elsewhere (Gaubert & Mairesse 1999, Sections II–III; Baccelli convention).
            var data = new double[n * n];
            Array.Fill(data, double.NegativeInfinity);
            var occupied = piece.Lower.Keys.Select(s => slotIndex[s]).ToArray();
            var isOccupied = new bool[n];
            foreach (var r in occupied) isOccupied[r] = true;
            foreach (var r in occupied)
            {
                var upper = piece.Upper[Slots[r]];
                foreach (var s in occupied)
                {
                    var v = upper - piece.Lower[Slots[s]];
                    data[r * n + s] = v == 0.0 ? 0.0 : v;
                }
            }
            for (var r = 0; r < n; r++)
                if (!isOccupied[r]) data[r * n + r] = 0.0;
            _morphisms[a] = new MaxPlusMatrix(n, n, data, takeOwnership: true);
        }
        Pieces = piecesCopy;
    }

    /// <summary>The declared slots (resources), in the row/column order of the morphism matrices.</summary>
    /// <value>The slot names in construction order.</value>
    /// <remarks>See Gaubert and Mairesse (1999), Section II.</remarks>
    public IReadOnlyList<string> Slots { get; }

    /// <summary>The piece associated with each event.</summary>
    /// <value>A read-only map from event to piece; events absent from this map cannot appear in words.</value>
    /// <remarks>See Gaubert and Mairesse (1999), Sections II–III.</remarks>
    public IReadOnlyDictionary<AbstractEvent, HeapPiece> Pieces { get; }

    /// <summary>
    /// The max-plus morphism matrix <c>M(a)</c> of the piece of event <paramref name="a"/>:
    /// <c>M(a)[r, s] = Upper(a, r) − Lower(a, s)</c> for <c>r, s ∈ R(a)</c>, <c>M(a)[r, r] = e</c>
    /// for <c>r ∉ R(a)</c>, and <c>ε</c> elsewhere.
    /// </summary>
    /// <param name="a">An event with a piece in this model.</param>
    /// <returns>The <c>|R| × |R|</c> matrix over <see cref="Slots"/> such that <c>x(w·a) = M(a) ⊗ x(w)</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="a"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="a"/> has no piece in this model.</exception>
    /// <remarks>
    /// Under the Baccelli convention a finite entry <c>M(a)[r, s]</c> is an arc <c>s → r</c>: the
    /// new upper contour on slot <c>r</c> depends on the previous contour on slot <c>s</c>. Slots
    /// outside <c>R(a)</c> keep their contour (identity diagonal). The returned matrix is shared
    /// and immutable. See Gaubert and Mairesse (1999), Sections II–III; Heidergott et al. (2006),
    /// Chapter 11.
    /// </remarks>
    public MaxPlusMatrix Morphism(AbstractEvent a)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (!_morphisms.TryGetValue(a, out var m))
            throw new ArgumentException($"Event '{a}' has no piece in this heap model.", nameof(a));
        return m;
    }

    /// <summary>
    /// The upper contour of the heap obtained by piling the pieces of a word:
    /// <c>x(w·a) = M(a) ⊗ x(w)</c> starting from the initial contour.
    /// </summary>
    /// <param name="word">The word (sequence of events, each with a piece in this model).</param>
    /// <param name="initialContour">
    /// The upper contour before the first piece, of length <c>|R|</c>; defaults to all <c>e = 0</c>
    /// (every resource free at time 0).
    /// </param>
    /// <returns>The upper contour <c>x(word)</c> over <see cref="Slots"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// An event of the word has no piece, or <paramref name="initialContour"/> has the wrong length.
    /// </exception>
    /// <remarks>See Gaubert and Mairesse (1999), Sections II–III; Heidergott et al. (2006), Chapter 11.</remarks>
    public MaxPlusVector UpperContour(IEnumerable<AbstractEvent> word, MaxPlusVector? initialContour = null)
    {
        if (word is null) throw new ArgumentNullException(nameof(word));
        if (initialContour is not null && initialContour.Length != Slots.Count)
            throw new ArgumentException($"The initial contour must have length {Slots.Count}.", nameof(initialContour));
        var x = initialContour ?? MaxPlusVector.Unit(Slots.Count);
        foreach (var a in word) x = Morphism(a) * x;
        return x;
    }

    /// <summary>
    /// The height of the heap built by a word: <c>max_r x(word)_r</c>, the completion time of the
    /// earliest schedule of the word.
    /// </summary>
    /// <param name="word">The word (sequence of events, each with a piece in this model).</param>
    /// <param name="initialContour">
    /// The upper contour before the first piece, of length <c>|R|</c>; defaults to all <c>e = 0</c>.
    /// </param>
    /// <returns>The height <c>⊕_r x(word)_r</c> of the heap.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// An event of the word has no piece, or <paramref name="initialContour"/> has the wrong length.
    /// </exception>
    /// <exception cref="InvalidOperationException">The model has no slots.</exception>
    /// <remarks>
    /// The height of the empty word is the maximum of the initial contour (0 by default). See
    /// Gaubert and Mairesse (1999), Sections II–III; Heidergott et al. (2006), Chapter 11.
    /// </remarks>
    public MaxPlus Height(IEnumerable<AbstractEvent> word, MaxPlusVector? initialContour = null)
        => UpperContour(word, initialContour).Max();

    /// <summary>
    /// The morphism matrix of a whole word: <c>M(w) = M(a_n) ⊗ … ⊗ M(a_1)</c> for
    /// <c>w = a_1 … a_n</c>, so that <c>x(w) = M(w) ⊗ x(ε)</c>.
    /// </summary>
    /// <param name="word">The word (sequence of events, each with a piece in this model).</param>
    /// <returns>The <c>|R| × |R|</c> product matrix; the identity for the empty word.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    /// <exception cref="ArgumentException">An event of the word has no piece in this model.</exception>
    /// <remarks>
    /// <c>w ↦ M(w)</c> is a monoid morphism from the free monoid of events to max-plus matrices; it
    /// factors through the heap monoid (pieces on disjoint slots commute). See Gaubert and Mairesse
    /// (1999), Sections II–III; Gaubert (1995), Section III.
    /// </remarks>
    public MaxPlusMatrix WordMorphism(IEnumerable<AbstractEvent> word)
    {
        if (word is null) throw new ArgumentNullException(nameof(word));
        var m = MaxPlusMatrix.Identity(Slots.Count);
        foreach (var a in word) m = Morphism(a) * m;
        return m;
    }
}
