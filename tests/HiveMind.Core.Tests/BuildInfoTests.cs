using System.Reflection;

namespace HiveMind.Core.Tests;

public sealed class BuildInfoTests
{
    [Fact]
    public void ProductName_IsHiveMind() => Assert.Equal("HiveMind", BuildInfo.ProductName);

    [Fact]
    public void Publisher_IsTheCompanyNameInTheFile()
    {
        var company = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;

        Assert.Equal("Varangian Forge", BuildInfo.Publisher);
        Assert.Equal(BuildInfo.Publisher, company);
    }

    [Fact]
    public void InformationalVersion_StartsWithDevVersion() =>
        Assert.StartsWith("0.0.0-dev", BuildInfo.InformationalVersion);
}
