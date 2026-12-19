#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets.Stochastic;

/// <summary>Compressed sparse rows with sorted columns for indexed rate queries.</summary>
internal sealed class GspnSparseMatrix
{
    private readonly int[] _offsets;
    private readonly (int Column, double Value)[] _entries;

    public GspnSparseMatrix(Dictionary<int, double>[] rows)
    {
        _offsets = new int[rows.Length + 1];
        for (int i = 0; i < rows.Length; i++)
            _offsets[i + 1] = checked(_offsets[i] + rows[i].Count);
        _entries = new (int, double)[_offsets[rows.Length]];
        for (int i = 0; i < rows.Length; i++)
        {
            int pos = _offsets[i];
            foreach (var entry in rows[i])
                _entries[pos++] = (entry.Key, entry.Value);
            Array.Sort(_entries, _offsets[i], rows[i].Count);
        }
    }

    public int Count => _offsets.Length - 1;

    public ReadOnlySpan<(int Column, double Value)> Row(int i) =>
        _entries.AsSpan(_offsets[i], _offsets[i + 1] - _offsets[i]);

    public double this[int i, int j]
    {
        get
        {
            int lo = _offsets[i], hi = _offsets[i + 1] - 1;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                var (column, value) = _entries[mid];
                if (column == j) return value;
                if (column < j) lo = mid + 1;
                else hi = mid - 1;
            }
            return 0.0;
        }
    }

    public double[,] ToDense()
    {
        var result = new double[Count, Count];
        for (int i = 0; i < Count; i++)
            foreach (var (j, value) in Row(i)) result[i, j] = value;
        return result;
    }

    public BehaviourSccResult Components(double threshold = 0.0)
    {
        var adjacency = new (int, int)[Count][];
        for (int i = 0; i < Count; i++)
        {
            var edges = new List<(int, int)>();
            foreach (var (j, value) in Row(i))
                if (j < Count && j != i && value > threshold) edges.Add((0, j));
            adjacency[i] = edges.ToArray();
        }
        return BehaviourScc.Compute(Count, adjacency);
    }

    public static void Add(Dictionary<int, double> row, int column, double value)
    {
        if (value == 0.0) return;
        row.TryGetValue(column, out double previous);
        row[column] = previous + value;
    }
}
