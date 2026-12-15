using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>
/// Regression tests for constructor overload resolution with C# 12 collection expressions.
/// The expressions below must compile unambiguously (previously <c>new MaxPlusVector([7, 4])</c>
/// failed with CS0121 between <c>IEnumerable&lt;double&gt;</c> and <c>ReadOnlySpan&lt;MaxPlus&gt;</c>).
/// </summary>
public class VectorConstructorTests
{
    [Fact]
    public void CollectionExpression_IntElements_ResolvesAndBuildsCorrectVector()
    {
        var v = new MaxPlusVector([7, 4]);
        Assert.Equal(2, v.Length);
        Assert.Equal(new MaxPlus(7), v[0]);
        Assert.Equal(new MaxPlus(4), v[1]);
    }

    [Fact]
    public void CollectionExpression_DoubleElements_IncludingEpsilon()
    {
        var v = new MaxPlusVector([1.5, double.NegativeInfinity]);
        Assert.Equal(2, v.Length);
        Assert.Equal(new MaxPlus(1.5), v[0]);
        Assert.Equal(MaxPlus.Epsilon, v[1]);
    }

    [Fact]
    public void CollectionExpression_MixedMaxPlusAndIntElements()
    {
        var v = new MaxPlusVector([MaxPlus.Epsilon, 3]);
        Assert.Equal(2, v.Length);
        Assert.Equal(MaxPlus.Epsilon, v[0]);
        Assert.Equal(new MaxPlus(3), v[1]);
    }

    [Fact]
    public void CollectionExpression_TargetTypedAssignment()
    {
        MaxPlusVector v = [7, 4];
        Assert.Equal(2, v.Length);
        Assert.Equal(new MaxPlus(7), v[0]);
        Assert.Equal(new MaxPlus(4), v[1]);
        Assert.Equal(new MaxPlusVector([7, 4]), v);
    }

    [Fact]
    public void DoubleArray_FromValues()
    {
        var v = MaxPlusVector.FromValues(new double[] { 1, 2 });
        Assert.Equal(2, v.Length);
        Assert.Equal(new MaxPlus(1), v[0]);
        Assert.Equal(new MaxPlus(2), v[1]);
    }

    [Fact]
    public void DoubleList_FromValues()
    {
        var v = MaxPlusVector.FromValues(new List<double> { 1, 2 });
        Assert.Equal(2, v.Length);
        Assert.Equal(new MaxPlus(1), v[0]);
        Assert.Equal(new MaxPlus(2), v[1]);
    }

    [Fact]
    public void MaxPlusArray_Constructor()
    {
        var v = new MaxPlusVector(new[] { MaxPlus.E });
        Assert.Equal(1, v.Length);
        Assert.Equal(MaxPlus.E, v[0]);
    }

    [Fact]
    public void SpanFromValues_NormalizesNegativeZeroAndRejectsNaN()
    {
        var v = MaxPlusVector.FromValues(new double[] { -0.0, 2.5 }.AsSpan());
        Assert.Equal(MaxPlus.E, v[0]);
        Assert.Equal(new MaxPlus(2.5), v[1]);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => MaxPlusVector.FromValues(new double[] { double.NaN }.AsSpan()));
    }

    [Fact]
    public void CollectionExpression_AllFormsAgree()
    {
        var expected = MaxPlusVector.Parse("[7 4]");
        Assert.Equal(expected, new MaxPlusVector([7, 4]));
        Assert.Equal(expected, new MaxPlusVector([7.0, 4.0]));
        Assert.Equal(expected, MaxPlusVector.FromValues(new double[] { 7, 4 }));
        Assert.Equal(expected, MaxPlusVector.FromValues(new List<double> { 7, 4 }));
        Assert.Equal(expected, new MaxPlusVector(new[] { new MaxPlus(7), new MaxPlus(4) }));
        Assert.Equal(expected, new MaxPlusVector([new MaxPlus(7), new MaxPlus(4)]));
    }
}
