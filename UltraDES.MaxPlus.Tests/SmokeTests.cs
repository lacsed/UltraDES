using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class SmokeTests
{
    [Fact]
    public void ProjectLoads() => Assert.Equal("UltraDES.MaxPlus", typeof(SmokeTests).Assembly.GetName().Name!.Replace(".Tests", ""));
}
