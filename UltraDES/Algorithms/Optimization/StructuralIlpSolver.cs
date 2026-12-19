#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.Optimization
{
    internal enum StructuralIlpStatus
    {
        Feasible,
        Infeasible,
        NodeLimitExceeded
    }

    internal sealed class StructuralIlpResult
    {
        public StructuralIlpStatus Status { get; }
        public BigInteger[]? Solution { get; }

        public StructuralIlpResult(StructuralIlpStatus status, BigInteger[]? solution = null)
        {
            Status = status;
            Solution = solution;
        }
    }

    /// <summary>
    /// Exact branch-and-bound ILP solver for non-negative integer equality systems
    /// <c>C x = d, x in N^n</c>, backed by Hermite normal form Diophantine pre-checking,
    /// root Gomory fractional cuts, and exact rational Simplex.
    /// </summary>
    internal static class StructuralIlpSolver
    {
        private const int MaxRootCutRounds = 4;
        private const int MaxCutsPerRound = 2;
        private const int MaxCutBitLength = 128;

        /// <summary>
        /// Decides whether there exists a non-negative integer vector <c>x in Z_&gt;=0^n</c>
        /// satisfying <c>cMatrix * x = rhs</c>, exploring at most <paramref name="maxNodes"/>
        /// branch-and-bound nodes.
        /// </summary>
        public static StructuralIlpResult SolveNonNegativeIntegerEquality(int[,] cMatrix, long[] rhs, int maxNodes)
        {
            if (maxNodes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxNodes), "Node limit must be positive.");

            int m = cMatrix.GetLength(0);
            int n = cMatrix.GetLength(1);
            if (rhs.Length != m)
                throw new ArgumentException("RHS length must match number of rows.");

            bool allZeroRhs = true;
            for (int i = 0; i < m; i++)
            {
                if (rhs[i] != 0)
                {
                    allZeroRhs = false;
                    break;
                }
            }

            if (allZeroRhs)
                return new StructuralIlpResult(StructuralIlpStatus.Feasible, new BigInteger[n]);

            if (n == 0)
                return new StructuralIlpResult(StructuralIlpStatus.Infeasible);

            // Step 1: Exact Diophantine solvability check over Z^n via column Hermite Normal Form.
            if (!HasIntegerSolutionOverZ(cMatrix, rhs))
                return new StructuralIlpResult(StructuralIlpStatus.Infeasible);

            // Base integer constraint rows: sum_{j=0}^{n-1} coeff[j] * x_j + sum_{s} slackCoeff * slack_s = rhs.
            // Initially just C x = rhs with 0 cut slacks.
            var baseRows = new List<BigInteger[]>(m);
            var baseRhs = new List<BigInteger>(m);
            for (int i = 0; i < m; i++)
            {
                var row = new BigInteger[n];
                for (int j = 0; j < n; j++)
                    row[j] = cMatrix[i, j];
                baseRows.Add(row);
                baseRhs.Add(rhs[i]);
            }

            int numCutSlacks = 0;

            // Step 2: Root LP relaxation + bounded Gomory cut rounds.
            StructuralLpResult rootRes;
            for (int round = 0; ; round++)
            {
                rootRes = SolveRelaxation(baseRows, baseRhs, n, numCutSlacks, lb: null, ub: null);
                if (rootRes.Status == StructuralLpStatus.Infeasible)
                    return new StructuralIlpResult(StructuralIlpStatus.Infeasible);

                if (rootRes.Status != StructuralLpStatus.Optimal || rootRes.Solution is null)
                    return new StructuralIlpResult(StructuralIlpStatus.NodeLimitExceeded);

                if (TryExtractIntegerSolution(rootRes.Solution, n, out var intSol))
                    return new StructuralIlpResult(StructuralIlpStatus.Feasible, intSol);

                // Check Gomory cut immediate infeasibility and optionally add cuts at the root.
                if (rootRes.FinalTableau is null || rootRes.FinalBasis is null) break;
                if (HasImmediateGomoryInfeasibility(rootRes.FinalTableau, rootRes.FinalBasis))
                    return new StructuralIlpResult(StructuralIlpStatus.Infeasible);

                if (round == MaxRootCutRounds || TryAddRootGomoryCuts(rootRes.FinalTableau,
                    rootRes.FinalBasis, baseRows, baseRhs, n, ref numCutSlacks) == 0)
                    break;
            }

            // Step 3: Best-first branch-and-bound ordered by LP lower bound (min sum x_j).
            var heap = new NodeMinHeap();
            int seq = 0;
            heap.Push(new BbNode(
                new BigInteger[n],
                new BigInteger?[n],
                StructuralRational.Zero,
                seq++));

            int nodesVisited = 0;

            while (heap.Count > 0)
            {
                if (nodesVisited >= maxNodes)
                    return new StructuralIlpResult(StructuralIlpStatus.NodeLimitExceeded);

                var node = heap.Pop();
                nodesVisited++;

                // The final cut round already solved the root. Keep the same node-limit accounting.
                var lpRes = nodesVisited == 1 ? rootRes : SolveRelaxation(baseRows, baseRhs, n, numCutSlacks,
                    node.LowerBounds, node.UpperBounds, node.ParentBasis, node.NewUpperBound);
                if (lpRes.Status == StructuralLpStatus.Infeasible)
                    continue;

                if (lpRes.Status != StructuralLpStatus.Optimal || lpRes.Solution is null)
                    continue;

                // Reconstruct full x values for original variables 0..n-1.
                var branchValue = StructuralRational.Zero;
                var totalObj = StructuralRational.Zero;
                bool allInt = true;
                int branchVar = -1;
                StructuralRational bestScore = StructuralRational.Zero;

                for (int j = 0; j < n; j++)
                {
                    var xj = new StructuralRational(node.LowerBounds[j]) + lpRes.Solution[j];
                    totalObj += xj;

                    if (!xj.IsInteger)
                    {
                        allInt = false;
                        var frac = xj.FractionalPart();
                        var oneMinusFrac = StructuralRational.One - frac;
                        var score = frac < oneMinusFrac ? frac : oneMinusFrac;
                        if (branchVar < 0 || score > bestScore)
                        {
                            branchVar = j;
                            branchValue = xj;
                            bestScore = score;
                        }
                    }
                }

                if (allInt)
                {
                    var intSol = new BigInteger[n];
                    for (int j = 0; j < n; j++)
                        intSol[j] = node.LowerBounds[j] + lpRes.Solution[j].Numerator;
                    return new StructuralIlpResult(StructuralIlpStatus.Feasible, intSol);
                }

                // Prune immediately if any fractional tableau row yields 0 >= f0 > 0.
                if (nodesVisited != 1 && lpRes.FinalTableau is not null && lpRes.FinalBasis is not null &&
                    HasImmediateGomoryInfeasibility(lpRes.FinalTableau, lpRes.FinalBasis))
                {
                    continue;
                }

                var floorVal = branchValue.Floor();
                var ceilVal = floorVal + BigInteger.One;

                // Bounds and the optimal basis are immutable after enqueue. Copy only the side
                // being tightened. A first upper bound adds a slack; tightening one only changes b.
                if (floorVal >= node.LowerBounds[branchVar])
                {
                    var leftUb = (BigInteger?[])node.UpperBounds.Clone();
                    int newUpper = leftUb[branchVar].HasValue ? -1 : branchVar;
                    leftUb[branchVar] = floorVal;
                    heap.Push(new BbNode(node.LowerBounds, leftUb, totalObj, seq++, lpRes.FinalBasis, newUpper));
                }

                if (!node.UpperBounds[branchVar].HasValue || ceilVal <= node.UpperBounds[branchVar]!.Value)
                {
                    var rightLb = (BigInteger[])node.LowerBounds.Clone();
                    rightLb[branchVar] = ceilVal;
                    heap.Push(new BbNode(rightLb, node.UpperBounds, totalObj, seq++, lpRes.FinalBasis));
                }
            }

            return new StructuralIlpResult(StructuralIlpStatus.Infeasible);
        }

        /// <summary>
        /// Checks whether <c>C x = rhs</c> has at least one integer solution <c>x in Z^n</c>
        /// using unimodular column reduction to lower-triangular Hermite Normal Form.
        /// </summary>
        private static bool HasIntegerSolutionOverZ(int[,] cMatrix, long[] rhs)
        {
            int m = cMatrix.GetLength(0);
            int n = cMatrix.GetLength(1);
            var h = new BigInteger[m, n];
            for (int i = 0; i < m; i++)
                for (int j = 0; j < n; j++)
                    h[i, j] = cMatrix[i, j];

            var pivotCols = new int[m];
            int col = 0;

            for (int r = 0; r < m; r++)
            {
                if (col >= n)
                {
                    pivotCols[r] = -1;
                    continue;
                }

                // Euclidean column reduction on row r across columns col..n-1.
                while (true)
                {
                    int minCol = -1;
                    BigInteger minAbs = BigInteger.Zero;
                    int nonZeroCount = 0;

                    for (int j = col; j < n; j++)
                    {
                        var val = h[r, j];
                        if (val.IsZero) continue;
                        nonZeroCount++;
                        var absVal = BigInteger.Abs(val);
                        if (minCol < 0 || absVal < minAbs)
                        {
                            minCol = j;
                            minAbs = absVal;
                        }
                    }

                    if (nonZeroCount == 0)
                    {
                        pivotCols[r] = -1;
                        break;
                    }

                    if (minCol != col)
                        SwapColumns(h, m, col, minCol);

                    if (h[r, col].Sign < 0)
                        NegateColumn(h, m, col);

                    if (nonZeroCount == 1)
                    {
                        // Reduce entries to the left (0..col-1) modulo h[r, col] to keep entries small.
                        var pivot = h[r, col];
                        for (int j = 0; j < col; j++)
                        {
                            if (!h[r, j].IsZero)
                            {
                                var q = FloorDiv(h[r, j], pivot);
                                if (!q.IsZero)
                                    SubtractColumnMultiple(h, m, j, col, q);
                            }
                        }

                        pivotCols[r] = col;
                        col++;
                        break;
                    }

                    var pVal = h[r, col];
                    for (int j = col + 1; j < n; j++)
                    {
                        if (!h[r, j].IsZero)
                        {
                            var q = h[r, j] / pVal;
                            SubtractColumnMultiple(h, m, j, col, q);
                        }
                    }
                }
            }

            // Forward substitution on lower-triangular H y = rhs.
            var y = new BigInteger[col];
            for (int r = 0; r < m; r++)
            {
                int pCol = pivotCols[r];
                BigInteger rem = rhs[r];
                int limit = pCol >= 0 ? pCol : col;
                for (int j = 0; j < limit; j++)
                    rem -= h[r, j] * y[j];

                if (pCol < 0)
                {
                    if (!rem.IsZero)
                        return false;
                }
                else
                {
                    var div = BigInteger.DivRem(rem, h[r, pCol], out var mod);
                    if (!mod.IsZero)
                        return false;
                    y[pCol] = div;
                }
            }

            return true;
        }

        private static BigInteger FloorDiv(BigInteger a, BigInteger b)
        {
            var q = BigInteger.DivRem(a, b, out var r);
            if (!r.IsZero && (r.Sign < 0) != (b.Sign < 0))
                q -= BigInteger.One;
            return q;
        }

        private static void SwapColumns(BigInteger[,] h, int m, int c1, int c2)
        {
            for (int i = 0; i < m; i++)
            {
                var tmp = h[i, c1];
                h[i, c1] = h[i, c2];
                h[i, c2] = tmp;
            }
        }

        private static void NegateColumn(BigInteger[,] h, int m, int c)
        {
            for (int i = 0; i < m; i++)
                h[i, c] = BigInteger.Negate(h[i, c]);
        }

        private static void SubtractColumnMultiple(BigInteger[,] h, int m, int targetCol, int srcCol, BigInteger factor)
        {
            for (int i = 0; i < m; i++)
            {
                if (!h[i, srcCol].IsZero)
                    h[i, targetCol] -= factor * h[i, srcCol];
            }
        }

        private static StructuralLpResult SolveRelaxation(
            List<BigInteger[]> baseRows,
            List<BigInteger> baseRhs,
            int n,
            int numCutSlacks,
            BigInteger[]? lb,
            BigInteger?[]? ub,
            int[]? parentBasis = null,
            int newUpperBound = -1)
        {
            int numBaseRows = baseRows.Count;
            int baseCols = n + numCutSlacks;

            // Count upper-bound constraints u_j + s_j = ub[j] - lb[j] (for finite ub[j]).
            int numUbRows = 0;
            if (ub is not null && lb is not null)
            {
                for (int j = 0; j < n; j++)
                {
                    if (ub[j].HasValue)
                    {
                        if (ub[j]!.Value < lb[j])
                            return new StructuralLpResult(StructuralLpStatus.Infeasible);
                        numUbRows++;
                    }
                }
            }

            int totalRows = numBaseRows + numUbRows;
            int totalCols = baseCols + numUbRows;

            var a = new StructuralRational[totalRows, totalCols];
            var b = new StructuralRational[totalRows];
            var c = new StructuralRational[totalCols];

            for (int j = 0; j < n; j++)
                c[j] = StructuralRational.One;

            for (int i = 0; i < numBaseRows; i++)
            {
                var row = baseRows[i];
                var rhsVal = baseRhs[i];
                for (int j = 0; j < row.Length; j++)
                {
                    if (!row[j].IsZero)
                    {
                        a[i, j] = new StructuralRational(row[j]);
                        if (j < n && lb is not null && !lb[j].IsZero)
                            rhsVal -= row[j] * lb[j];
                    }
                }
                b[i] = new StructuralRational(rhsVal);
            }

            int insertedSlack = -1;
            if (ub is not null && lb is not null && numUbRows > 0)
            {
                int ubRowIdx = numBaseRows;
                int slackCol = baseCols;
                for (int j = 0; j < n; j++)
                {
                    if (!ub[j].HasValue) continue;
                    if (j == newUpperBound) insertedSlack = slackCol;
                    a[ubRowIdx, j] = StructuralRational.One;
                    a[ubRowIdx, slackCol] = StructuralRational.One;
                    b[ubRowIdx] = new StructuralRational(ub[j]!.Value - lb[j]);
                    ubRowIdx++;
                    slackCol++;
                }
            }

            return parentBasis == null
                ? StructuralSimplex.SolveMin(a, b, c)
                : StructuralSimplex.SolveMinWithBasis(a, b, c, parentBasis, insertedSlack);
        }

        private static bool TryExtractIntegerSolution(StructuralRational[] sol, int n, out BigInteger[] intSol)
        {
            for (int j = 0; j < n; j++)
            {
                if (!sol[j].IsInteger)
                {
                    intSol = Array.Empty<BigInteger>();
                    return false;
                }
            }

            intSol = new BigInteger[n];
            for (int j = 0; j < n; j++)
                intSol[j] = sol[j].Numerator;
            return true;
        }

        private static bool HasImmediateGomoryInfeasibility(StructuralRational[,] tableau, int[] basis)
        {
            int rows = tableau.GetLength(0);
            int numVars = tableau.GetLength(1) - 1;
            int rhsCol = numVars;

            for (int i = 0; i < rows; i++)
            {
                var f0 = tableau[i, rhsCol].FractionalPart();
                if (f0.IsZero) continue;

                bool allZeroFrac = true;
                for (int j = 0; j < numVars; j++)
                {
                    if (j == basis[i]) continue;
                    if (!tableau[i, j].FractionalPart().IsZero)
                    {
                        allZeroFrac = false;
                        break;
                    }
                }

                if (allZeroFrac)
                    return true; // Cut is 0 >= f0 > 0, proving infeasibility.
            }

            return false;
        }

        private static int TryAddRootGomoryCuts(
            StructuralRational[,] tableau,
            int[] basis,
            List<BigInteger[]> baseRows,
            List<BigInteger> baseRhs,
            int n,
            ref int numCutSlacks)
        {
            int rows = tableau.GetLength(0);
            int numVars = tableau.GetLength(1) - 1;
            int rhsCol = numVars;

            // Collect candidate fractional rows sorted by how close f0 is to 1/2.
            var candidates = new List<(int Row, StructuralRational Score)>();
            for (int i = 0; i < rows; i++)
            {
                var f0 = tableau[i, rhsCol].FractionalPart();
                if (f0.IsZero) continue;
                var oneMinus = StructuralRational.One - f0;
                var score = f0 < oneMinus ? f0 : oneMinus;
                candidates.Add((i, score));
            }

            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

            int added = 0;
            foreach (var (rowIdx, _) in candidates)
            {
                if (added >= MaxCutsPerRound) break;

                var f0 = tableau[rowIdx, rhsCol].FractionalPart();
                var lcm = f0.Denominator;
                bool tooLarge = f0.MaxBitLength() > MaxCutBitLength;

                for (int j = 0; j < numVars && !tooLarge; j++)
                {
                    if (j == basis[rowIdx]) continue;
                    var fj = tableau[rowIdx, j].FractionalPart();
                    if (fj.IsZero) continue;
                    lcm = Lcm(lcm, fj.Denominator);
                    if (new StructuralRational(lcm).MaxBitLength() > MaxCutBitLength)
                        tooLarge = true;
                }

                if (tooLarge) continue;

                // Cut: sum_{j != basis[rowIdx]} frac(a_ij) * x_j - s_cut = f0, s_cut >= 0 (integer).
                // Clear denominators by multiplying by lcm (note: lcm * s_cut is kept as integer coeff -lcm on s_cut).
                int newSlackIndex = n + numCutSlacks;
                var newRow = new BigInteger[newSlackIndex + 1];
                for (int j = 0; j < numVars; j++)
                {
                    if (j == basis[rowIdx]) continue;
                    var fj = tableau[rowIdx, j].FractionalPart();
                    if (!fj.IsZero)
                        newRow[j] = fj.Numerator * (lcm / fj.Denominator);
                }

                newRow[newSlackIndex] = BigInteger.Negate(lcm);
                var newRhs = f0.Numerator * (lcm / f0.Denominator);

                baseRows.Add(newRow);
                baseRhs.Add(newRhs);
                numCutSlacks++;
                added++;
            }

            return added;
        }

        private static BigInteger Lcm(BigInteger a, BigInteger b)
        {
            if (a.IsZero || b.IsZero) return BigInteger.Zero;
            return (a / BigInteger.GreatestCommonDivisor(a, b)) * b;
        }

        private sealed class BbNode
        {
            public BigInteger[] LowerBounds { get; }
            public BigInteger?[] UpperBounds { get; }
            public StructuralRational Bound { get; }
            public int Sequence { get; }
            public int[]? ParentBasis { get; }
            public int NewUpperBound { get; }

            public BbNode(BigInteger[] lb, BigInteger?[] ub, StructuralRational bound, int sequence,
                int[]? parentBasis = null, int newUpperBound = -1)
            {
                LowerBounds = lb;
                UpperBounds = ub;
                Bound = bound;
                Sequence = sequence;
                ParentBasis = parentBasis;
                NewUpperBound = newUpperBound;
            }
        }

        private sealed class NodeMinHeap
        {
            private readonly List<BbNode> _items = new List<BbNode>();

            public int Count => _items.Count;

            public void Push(BbNode node)
            {
                _items.Add(node);
                int i = _items.Count - 1;
                while (i > 0)
                {
                    int parent = (i - 1) >> 1;
                    if (Compare(_items[i], _items[parent]) >= 0) break;
                    var tmp = _items[i];
                    _items[i] = _items[parent];
                    _items[parent] = tmp;
                    i = parent;
                }
            }

            public BbNode Pop()
            {
                var root = _items[0];
                int last = _items.Count - 1;
                _items[0] = _items[last];
                _items.RemoveAt(last);

                int i = 0;
                while (true)
                {
                    int left = (i << 1) + 1;
                    int right = left + 1;
                    int smallest = i;

                    if (left < _items.Count && Compare(_items[left], _items[smallest]) < 0)
                        smallest = left;
                    if (right < _items.Count && Compare(_items[right], _items[smallest]) < 0)
                        smallest = right;

                    if (smallest == i) break;

                    var tmp = _items[i];
                    _items[i] = _items[smallest];
                    _items[smallest] = tmp;
                    i = smallest;
                }

                return root;
            }

            private static int Compare(BbNode a, BbNode b)
            {
                int cmp = a.Bound.CompareTo(b.Bound);
                return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
            }
        }
    }
}
