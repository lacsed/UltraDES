#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets.Stochastic;

/// <summary>
/// Routes inflow through transient states to absorbing columns (indices >= row count).
/// Factors only the internal edges of each SCC. No all-pairs absorption matrix is needed.
/// </summary>
internal sealed class GspnTransientFlow
{
    private readonly GspnSparseMatrix _edges;
    private readonly BehaviourSccResult _components;
    private readonly double[] _exit;
    private readonly GspnSparseMatrix _forward;
    private readonly GspnSparseMatrix _backward;
    private readonly double[] _flow;
    private readonly SortedSet<int> _pending = new();

    public GspnTransientFlow(GspnSparseMatrix edges, BehaviourSccResult? components = null)
    {
        _edges = edges;
        _components = components ?? edges.Components();
        int n = edges.Count;
        _flow = new double[n];
        _exit = new double[n];
        var outgoing = new Dictionary<int, double>[n];
        var incoming = new Dictionary<int, double>[n];
        for (int i = 0; i < n; i++)
        {
            outgoing[i] = new();
            incoming[i] = new();
        }
        for (int i = 0; i < n; i++)
        {
            foreach (var (j, weight) in edges.Row(i))
            {
                if (j == i) continue;
                if (j >= n || _components.VertexToScc[i] != _components.VertexToScc[j])
                    _exit[i] += weight;
                else
                {
                    outgoing[i].Add(j, weight);
                    incoming[j].Add(i, weight);
                }
            }
        }

        // Eliminate low-degree states first to avoid turning sparse hubs into cliques.
        foreach (var members in _components.Sccs)
            if (members.Length > 1)
                Array.Sort(members, (i, j) =>
                    ((long)incoming[i].Count * outgoing[i].Count).CompareTo((long)incoming[j].Count * outgoing[j].Count));

        // Sum non-self edges instead of subtracting a
        // near-unit return probability from one, which would lose small exits.
        foreach (var members in _components.Sccs)
        foreach (int i in members)
        {
            double externalExit = _exit[i];
            foreach (double weight in outgoing[i].Values) _exit[i] += weight;
            foreach (var (source, rate) in incoming[i])
            {
                outgoing[source].Remove(i);
                _exit[source] += rate * (externalExit / _exit[i]);
                foreach (var (target, weight) in outgoing[i])
                {
                    if (target == source) continue;
                    double bypass = rate * (weight / _exit[i]);
                    GspnSparseMatrix.Add(outgoing[source], target, bypass);
                    GspnSparseMatrix.Add(incoming[target], source, bypass);
                }
            }
            foreach (int target in outgoing[i].Keys) incoming[target].Remove(i);
        }
        _forward = new GspnSparseMatrix(outgoing);
        _backward = new GspnSparseMatrix(incoming);
    }

    public void AddInflow(int state, double amount)
    {
        if (amount == 0.0) return;
        _flow[state] += amount;
        _pending.Add(_components.VertexToScc[state]);
    }

    public void Drain(Dictionary<int, double> absorbed, double[]? visits = null)
    {
        // Tarjan numbers sinks first, so every predecessor contributes before a component is solved.
        while (_pending.Count > 0)
        {
            int id = _pending.Max;
            _pending.Remove(id);
            var members = _components.Sccs[id];
            foreach (int i in members)
            {
                if (_exit[i] <= 0.0)
                    throw new InvalidOperationException("The transient flow system has no numerically positive exit.");
                foreach (var (j, weight) in _forward.Row(i))
                    _flow[j] += _flow[i] * (weight / _exit[i]);
            }
            for (int k = members.Length - 1; k >= 0; k--)
            {
                int i = members[k];
                foreach (var (j, weight) in _backward.Row(i))
                    _flow[i] += _flow[j] * weight;
                _flow[i] /= _exit[i];
            }
            foreach (int i in members)
            {
                if (visits != null) visits[i] = _flow[i];
                foreach (var (j, weight) in _edges.Row(i))
                {
                    if (j >= _edges.Count)
                        GspnSparseMatrix.Add(absorbed, j - _edges.Count, _flow[i] * weight);
                    else if (_components.VertexToScc[j] != id)
                        AddInflow(j, _flow[i] * weight);
                }
                _flow[i] = 0.0;
            }
        }
    }
}
