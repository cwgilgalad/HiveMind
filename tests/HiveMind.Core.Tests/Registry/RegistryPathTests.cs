using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class RegistryPathTests
{
    [Fact]
    public void Child_ThenParent_RoundTrips()
    {
        var p = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Microsoft");
        Assert.Equal("Microsoft", p.Leaf);
        Assert.Equal(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE"), p.Parent);
        Assert.Equal(2, p.Depth);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", p.ToString());
    }

    [Fact]
    public void Equality_IgnoresCase_AndHashMatches()
    {
        var a = RegistryPath.ForRoot(RootKey.LocalMachine).Child("Software");
        var b = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void EqualityOperators_CompareByValue()
    {
        var a = RegistryPath.ForRoot(RootKey.LocalMachine).Child("Software");
        var b = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE");
        RegistryPath? none = null;
        Assert.True(a == b);
        Assert.False(a != b);
        Assert.True(a != a.Parent);
        Assert.False(a == none);
        Assert.True(none == null);
    }

    [Fact]
    public void Root_IsRoot_HasNoParent_LeafIsFullName()
    {
        var r = RegistryPath.ForRoot(RootKey.CurrentUser);
        Assert.True(r.IsRoot);
        Assert.Null(r.Parent);
        Assert.Equal("HKEY_CURRENT_USER", r.Leaf);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"a\b")]
    public void Child_InvalidName_Throws(string name) =>
        Assert.Throws<ArgumentException>(() => RegistryPath.ForRoot(RootKey.Users).Child(name));

    [Fact]
    public void Child_InvalidName_ParamNameIsName()
    {
        var ex = Assert.Throws<ArgumentException>(() => RegistryPath.ForRoot(RootKey.Users).Child(@"a\b"));
        Assert.Equal("name", ex.ParamName);
    }

    [Fact]
    public void Child_256Characters_Throws_255Accepted()
    {
        var root = RegistryPath.ForRoot(RootKey.LocalMachine);
        Assert.Equal(255, root.Child(new string('k', 255)).Leaf.Length);
        Assert.Throws<ArgumentException>(() => root.Child(new string('k', 256)));
    }

    [Fact]
    public void Child_NameWithNulOrSpaces_IsKeptExactly()
    {
        var p = RegistryPath.ForRoot(RootKey.LocalMachine).Child(" a\0b ");
        Assert.Equal(" a\0b ", p.Leaf);
    }

    [Fact]
    public void IsSameOrDescendantOf_SegmentBoundary()
    {
        var sam = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SAM");
        Assert.True(sam.Child("SAM").IsSameOrDescendantOf(sam));
        Assert.False(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SAMPLE").IsSameOrDescendantOf(sam));
    }

    [Fact]
    public void Create_EqualsTheChildChain()
    {
        var created = RegistryPath.Create(RootKey.LocalMachine, ["SOFTWARE", "Microsoft"]);
        Assert.Equal(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Microsoft"), created);
        Assert.Equal(["SOFTWARE", "Microsoft"], created.Segments);
    }

    [Fact]
    public void Create_InvalidSegment_Throws() =>
        Assert.Throws<ArgumentException>(() => RegistryPath.Create(RootKey.LocalMachine, ["SOFTWARE", ""]));

    [Fact]
    public void ForRoot_UndefinedRoot_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RegistryPath.ForRoot((RootKey)99));
}
