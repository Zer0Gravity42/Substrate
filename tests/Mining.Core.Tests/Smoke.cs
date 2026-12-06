namespace Mining.Core.Tests;

public class Smoke
{
    [Fact]
    public void AssemblyLoads()
    {
        Assert.Equal("Mining.Core", typeof(Mining.Core.AssemblyMarker).Assembly.GetName().Name);
    }
}
