using UltraDES;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>Keeps the code snippets of wiki/Max-Plus-algebra.md compiling and correct.</summary>
public class WikiExamplesTests
{
    [Fact]
    public void ScalarsMatricesAndSpectralSnippets()
    {
        MaxPlus a = 3, b = 5;
        Assert.Equal(new MaxPlus(5), a + b);
        Assert.Equal(new MaxPlus(8), a * b);
        Assert.Equal(MaxPlus.Epsilon, MaxPlus.Epsilon * a);
        Assert.Equal(new MaxPlus(2), b / a);
        Assert.Equal("e", MaxPlus.E.ToString());

        var A = MaxPlusMatrix.Parse("[3 7; 2 4]");
        MaxPlusVector x0 = [0, 0];
        Assert.Equal(new MaxPlusVector([7, 4]), A * x0);
        var (rows, cols) = A;
        Assert.Equal((2, 2), (rows, cols));
        Assert.Equal(new MaxPlusVector([1.5, double.NegativeInfinity]), MaxPlusVector.FromValues(1.5, double.NegativeInfinity));

        Assert.Equal(4.5, Spectral.KarpEigenvalue(A).Value, 12);
        Assert.Equal(2, Spectral.Cyclicity(A));
        Assert.True(Spectral.CycleTimeVector(A).ApproximatelyEquals(new MaxPlusVector([4.5, 4.5])));
    }

    [Fact]
    public void MinPlusAndEventGraphSnippets()
    {
        var D = MinPlusMatrix.Parse("[e 4 ε; ε e 1; 2 ε e]");
        var shortest = D.Star();
        Assert.Equal(5.0, shortest[0, 2].Value, 12);   // 0 -> 1 -> 2 : 4 + 1
        Assert.Equal(3.0, shortest[1, 0].Value, 12);   // 1 -> 2 -> 0 : 1 + 2

        var teg = new TimedEventGraph(
            transitions: ["t1", "t2"],
            places: [new TegPlace("p12", From: "t1", To: "t2", HoldingTime: 3, InitialTokens: 0),
                     new TegPlace("p21", From: "t2", To: "t1", HoldingTime: 2, InitialTokens: 1)],
            inputs: null, outputs: ["t2"]);
        Assert.True(teg.IsLive);
        Assert.Equal(5.0, teg.CycleTime().Value, 12);
    }

    [Fact]
    public void HeapSnippet()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var model = new HeapModel(["r1", "r2"], new Dictionary<AbstractEvent, HeapPiece>
        {
            [a] = HeapPiece.Task(1, "r1"),
            [b] = HeapPiece.Task(2, "r1", "r2"),
        });
        Assert.Equal(new MaxPlus(3), model.Height([a, b]));

        var s = new State("s", Marking.Marked);
        var g = new DeterministicFiniteAutomaton(new (AbstractState, AbstractEvent, AbstractState)[] { (s, a, s), (s, b, s) }, s, "G");
        var heaps = new HeapAutomaton(model);
        var heights = heaps.WorstCaseHeights(g, maxLength: 4);
        Assert.Equal(new MaxPlus(8), heights[4]);           // b b b b
        Assert.Equal(new MaxPlus(2), heaps.WorstCaseGrowthRate(g));
        Assert.Equal(new MaxPlus(2), heaps.BestCaseHeight(g, length: 2));   // a a on r1
    }
}
