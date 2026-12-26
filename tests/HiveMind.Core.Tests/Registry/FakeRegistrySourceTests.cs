using System.Diagnostics;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class FakeRegistrySourceTests
{
    static RegistryPath Hklm(params string[] s) => RegistryPath.Create(RootKey.LocalMachine, s);
    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact] public void Fake_DeniedKey_ThrowsAccessDeniedWithNativeError5()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Locked");
        fake.AddKey(key);
        fake.Deny(key);
        var ex = Assert.Throws<RegistrySourceException>(() => fake.QueryKey(key, RegistryBitness.Bits64));
        Assert.Equal(RegistrySourceFailure.AccessDenied, ex.Failure);
        Assert.Equal(5, ex.NativeError);
    }
    [Fact] public void Fake_MissingKey_ThrowsNotFoundWithNativeError2()
    {
        var ex = Assert.Throws<RegistrySourceException>(
            () => new FakeRegistrySource().ReadValues(Hklm("Nope"), RegistryBitness.Bits64, Token));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
        Assert.Equal(2, ex.NativeError);
    }
    [Fact] public void Fake_CallsFor_CountsThePathAndBelow()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Contoso");
        fake.AddKey(key);
        fake.AddKey(key.Child("Child"));
        fake.QueryKey(key, RegistryBitness.Bits64);
        fake.ReadValues(key.Child("Child"), RegistryBitness.Bits64, Token);
        Assert.Throws<RegistrySourceException>(
            () => fake.QueryKey(key.Child("Missing"), RegistryBitness.Bits64));
        Assert.Equal(3, fake.CallsFor(key));
        Assert.Equal(1, fake.CallsFor(key.Child("Child")));
        Assert.Equal(0, fake.CallsFor(Hklm("SYSTEM")));
    }

    // The semantics below are the ones later tasks rely on.

    [Fact] public void Fake_Properties_AndTheFiveRootsAlwaysExist()
    {
        var fake = new FakeRegistrySource();
        Assert.Equal("Fake", fake.DisplayName);
        Assert.Equal(
            SourceCapabilities.Read | SourceCapabilities.Watch | SourceCapabilities.LastWriteTime | SourceCapabilities.Security,
            fake.Capabilities);
        Assert.Equal(Enum.GetValues<RootKey>(), fake.Roots);
        foreach (var root in Enum.GetValues<RootKey>())
        {
            Assert.Equal(0, fake.QueryKey(RegistryPath.ForRoot(root), RegistryBitness.Bits64).SubKeyCount);
        }
    }

    [Fact] public void Fake_AddKey_CreatesAncestors_AndListsImmediateChildrenInOrder()
    {
        var fake = new FakeRegistrySource();
        fake.AddKey(Hklm("SOFTWARE", "b"));
        fake.AddKey(Hklm("SOFTWARE", "C", "Deep"));
        fake.AddKey(Hklm("SOFTWARE", "A"));
        var names = fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token).Select(e => e.Name);
        Assert.Equal(["A", "b", "C"], names);
        Assert.Equal(["SOFTWARE"], fake.EnumerateSubKeys(Hklm(), RegistryBitness.Bits64, Token).Select(e => e.Name));
    }

    [Fact] public void Fake_EnumerateSubKeys_OpensAtTheFirstMoveNext()
    {
        var fake = new FakeRegistrySource();
        var missing = Hklm("Nope");
        var keys = fake.EnumerateSubKeys(missing, RegistryBitness.Bits64, Token);
        Assert.Equal(0, fake.CallsFor(missing));
        using var e = keys.GetEnumerator();
        var ex = Assert.Throws<RegistrySourceException>(() => e.MoveNext());
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
        Assert.Equal(1, fake.CallsFor(missing));
    }

    [Fact] public void Fake_EnumerateSubKeys_ListsASnapshot()
    {
        var fake = new FakeRegistrySource();
        fake.AddKey(Hklm("SOFTWARE", "A"));
        fake.AddKey(Hklm("SOFTWARE", "B"));
        var names = new List<string>();
        foreach (var entry in fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token))
        {
            names.Add(entry.Name);
            fake.AddKey(Hklm("SOFTWARE", "C"));
            fake.Remove(Hklm("SOFTWARE", "B"));
        }

        Assert.Equal(["A", "B"], names);
    }

    [Fact] public void Fake_EnumerateDelayPerKey_SubMillisecondDelayTakesEffect()
    {
        var fake = new FakeRegistrySource { EnumerateDelayPerKey = TimeSpan.FromMicroseconds(500) };
        for (var i = 0; i < 20; i++)
        {
            fake.AddKey(Hklm("SOFTWARE", $"K{i}"));
        }

        var stopwatch = Stopwatch.StartNew();
        Assert.Equal(20, fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token).Count());
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(10), $"Took {stopwatch.Elapsed}.");
    }

    [Fact] public void Fake_Deny_AffectsExactlyThatKey()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Locked");
        fake.AddKey(key.Child("Open"));
        fake.Deny(key);
        Assert.Equal(["Locked"], fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token).Select(e => e.Name));
        Assert.Equal(0, fake.QueryKey(key.Child("Open"), RegistryBitness.Bits64).SubKeyCount);
        AssertDenied(() => fake.QueryKey(key, RegistryBitness.Bits64));
        AssertDenied(() => _ = fake.EnumerateSubKeys(key, RegistryBitness.Bits64, Token).ToList());
        AssertDenied(() => fake.ReadValues(key, RegistryBitness.Bits64, Token));
        AssertDenied(() => fake.ReadValueData(key, "", RegistryBitness.Bits64));
        AssertDenied(() => fake.GetSecuritySummary(key, RegistryBitness.Bits64));
        AssertDenied(() => fake.Watch(key, RegistryBitness.Bits64, () => { }));

        static void AssertDenied(Action call) =>
            Assert.Equal(RegistrySourceFailure.AccessDenied, Assert.Throws<RegistrySourceException>(call).Failure);
    }

    [Fact] public void Fake_Remove_DeletesTheKeyAndEverythingBelow()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Contoso");
        fake.SetValue(key.Child("Child"), "v", RegValueType.DWord, [1, 0, 0, 0]);
        fake.Remove(key);
        Assert.Empty(fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token));
        var ex = Assert.Throws<RegistrySourceException>(() => fake.ReadValues(key.Child("Child"), RegistryBitness.Bits64, Token));
        Assert.Equal(2, ex.NativeError);
        fake.AddKey(key);
        Assert.Equal(0, fake.QueryKey(key, RegistryBitness.Bits64).SubKeyCount);
    }

    [Fact] public void Fake_Values_ReplaceIgnoringCase_KeepInsertionOrder_PreviewIsCapped()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Contoso");
        var big = new byte[ValueEntry.PreviewLimit + 10];
        big[^1] = 7;
        fake.SetValue(key, "Zeta", RegValueType.Sz, [65, 0, 0, 0]);
        fake.SetValue(key, "Alpha", RegValueType.Binary, big);
        fake.SetValue(key, "zeta", RegValueType.DWord, [1, 0, 0, 0]);
        var values = fake.ReadValues(key, RegistryBitness.Bits64, Token);
        Assert.Equal(["Zeta", "Alpha"], values.Select(v => v.Name));
        Assert.Equal(RegValueType.DWord, values[0].Type);
        Assert.Equal(big.Length, values[1].DataLength);
        Assert.Equal(ValueEntry.PreviewLimit, values[1].Preview.Length);
        Assert.Equal(big, fake.ReadValueData(key, "ALPHA", RegistryBitness.Bits64));
        var ex = Assert.Throws<RegistrySourceException>(() => fake.ReadValueData(key, "Missing", RegistryBitness.Bits64));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
        Assert.Equal(2, ex.NativeError);
    }

    [Fact] public void Fake_KeepsNamesExactly()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", " a\0b ");
        fake.SetValue(key, " v\0 ", RegValueType.Sz, [0, 0]);
        Assert.Equal([" a\0b "], fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token).Select(e => e.Name));
        Assert.Equal([" v\0 "], fake.ReadValues(key, RegistryBitness.Bits64, Token).Select(v => v.Name));
    }

    [Fact] public void Fake_QueryKey_ReportsTheStoredData()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Contoso");
        fake.AddKey(key, KeyAttributes.Volatile, "MyClass");
        fake.AddKey(key.Child("A"));
        fake.SetValue(key, "", RegValueType.Sz, [65, 0, 0, 0]);
        fake.SetValue(key, "Big", RegValueType.Binary, new byte[300]);
        var details = fake.QueryKey(key, RegistryBitness.Bits64);
        Assert.Equal(key, details.Path);
        Assert.Equal("MyClass", details.ClassName);
        Assert.Equal(1, details.SubKeyCount);
        Assert.Equal(2, details.ValueCount);
        Assert.Equal(300, details.MaxValueDataLength);
        Assert.Equal(KeyAttributes.Volatile, details.Flags);
        Assert.Null(details.LinkTarget);
        Assert.NotNull(details.LastWriteTime);
        Assert.Equal(details.LastWriteTime, fake.QueryKey(Hklm(), RegistryBitness.Bits64).LastWriteTime);
        Assert.Equal(KeyAccess.ReadWrite, fake.GetSecuritySummary(key, RegistryBitness.Bits64).CurrentUserAccess);
    }

    [Fact] public void Fake_Watch_RaiseChangedCallsLiveCallbacksForThatPathOnly()
    {
        var fake = new FakeRegistrySource();
        var key = Hklm("SOFTWARE", "Contoso");
        fake.AddKey(key.Child("Child"));
        var calls = 0;
        var callerThread = Environment.CurrentManagedThreadId;
        var watch = fake.Watch(key, RegistryBitness.Bits64, () =>
        {
            Assert.Equal(callerThread, Environment.CurrentManagedThreadId);
            calls++;
        });
        fake.RaiseChanged(key);
        fake.RaiseChanged(key.Child("Child"));
        Assert.Equal(1, calls);
        watch.Dispose();
        fake.RaiseChanged(key);
        Assert.Equal(1, calls);
    }

    [Fact] public void Fake_CallsOnThread_CountsCallsByManagedThreadId()
    {
        var fake = new FakeRegistrySource();
        var token = Token;
        fake.QueryKey(Hklm(), RegistryBitness.Bits64);
        var other = new Thread(() =>
        {
            fake.ReadValues(Hklm(), RegistryBitness.Bits64, token);
            _ = fake.EnumerateSubKeys(Hklm(), RegistryBitness.Bits64, token).ToList();
        });
        other.Start();
        other.Join();
        Assert.Equal(1, fake.CallsOnThread(Environment.CurrentManagedThreadId));
        Assert.Equal(2, fake.CallsOnThread(other.ManagedThreadId));
    }

    // R151: links, and each root's kernel name.

    [Fact] public void AddLink_QueryKey_ReportsFlagTargetAndTargetsNativePath()
    {
        var fake = new FakeRegistrySource();
        var target = Hklm("SOFTWARE", "Contoso");
        var link = Hklm("SOFTWARE", "Current");
        fake.AddKey(target, KeyAttributes.Volatile, "MyClass");
        fake.AddKey(target.Child("Child"));
        fake.SetValue(target, "v", RegValueType.Binary, new byte[300]);
        fake.AddLink(link, target);
        Assert.Equal(["Contoso", "Current"], fake.EnumerateSubKeys(Hklm("SOFTWARE"), RegistryBitness.Bits64, Token).Select(e => e.Name));
        var details = fake.QueryKey(link, RegistryBitness.Bits64);
        Assert.Equal(link, details.Path);
        Assert.Equal(KeyAttributes.Volatile | KeyAttributes.SymbolicLink, details.Flags);
        Assert.Equal(@"\REGISTRY\MACHINE\SOFTWARE\Contoso", details.LinkTarget);
        Assert.Equal(@"\REGISTRY\MACHINE\SOFTWARE\Contoso", details.NativePath);
        Assert.Equal("MyClass", details.ClassName);
        Assert.Equal(1, details.SubKeyCount);
        Assert.Equal(1, details.ValueCount);
        Assert.Equal(300, details.MaxValueDataLength);

        // A root without kernel names gives the target's path as text, and no native path.
        var classes = RegistryPath.Create(RootKey.ClassesRoot, [".txt"]);
        fake.AddKey(classes);
        fake.AddLink(Hklm("SOFTWARE", "ToClasses"), classes);
        var toClasses = fake.QueryKey(Hklm("SOFTWARE", "ToClasses"), RegistryBitness.Bits64);
        Assert.Equal(@"HKEY_CLASSES_ROOT\.txt", toClasses.LinkTarget);
        Assert.Null(toClasses.NativePath);

        // A missing target, or one in SAM or SECURITY, describes the link key itself.
        foreach (var (name, gone) in new[] { ("Gone", Hklm("SOFTWARE", "Nope")), ("Evil", Hklm("SAM", "SAM")) })
        {
            fake.AddLink(Hklm("SOFTWARE", name), gone);
            var self = fake.QueryKey(Hklm("SOFTWARE", name), RegistryBitness.Bits64);
            Assert.Equal(KeyAttributes.SymbolicLink, self.Flags);
            Assert.Equal(@"\REGISTRY\MACHINE\" + string.Join(@"\", gone.Segments), self.LinkTarget);
            Assert.Equal(@"\REGISTRY\MACHINE\SOFTWARE\" + name, self.NativePath);
            Assert.Equal(0, self.SubKeyCount);
        }

        Assert.Equal(0, fake.CallsFor(Hklm("SAM")));
    }

    [Fact] public void AddLink_ReadsGoThroughTheLink()
    {
        var fake = new FakeRegistrySource();
        var target = Hklm("SOFTWARE", "Contoso");
        var link = Hklm("SOFTWARE", "Current");
        fake.SetValue(target, "v", RegValueType.Sz, [65, 0, 0, 0]);
        fake.SetValue(target.Child("Child"), "f", RegValueType.DWord, [1, 0, 0, 0]);
        fake.SetValue(target.Child("Child").Child("Deep"), "d", RegValueType.DWord, [2, 0, 0, 0]);
        fake.AddLink(link, target);
        Assert.Equal(["v"], fake.ReadValues(link, RegistryBitness.Bits64, Token).Select(v => v.Name));
        Assert.Equal(["Child"], fake.EnumerateSubKeys(link, RegistryBitness.Bits64, Token).Select(e => e.Name));
        Assert.Equal(["f"], fake.ReadValues(link.Child("Child"), RegistryBitness.Bits64, Token).Select(v => v.Name));
        Assert.Equal(["Deep"], fake.EnumerateSubKeys(link.Child("Child"), RegistryBitness.Bits64, Token).Select(e => e.Name));
        Assert.Equal(new byte[] { 2, 0, 0, 0 }, fake.ReadValueData(link.Child("Child").Child("Deep"), "d", RegistryBitness.Bits64));
        var below = fake.QueryKey(link.Child("Child"), RegistryBitness.Bits64);
        Assert.Equal(link.Child("Child"), below.Path);
        Assert.Equal(KeyAttributes.None, below.Flags);
        Assert.Equal(@"\REGISTRY\MACHINE\SOFTWARE\Contoso\Child", below.NativePath);

        // A call through the link counts for the target as well as for the path asked about.
        Assert.Equal(6, fake.CallsFor(target));
        Assert.Equal(4, fake.CallsFor(target.Child("Child")));
        Assert.Equal(6, fake.CallsFor(link));
    }

    [Theory]
    [InlineData(RootKey.LocalMachine, @"\REGISTRY\MACHINE")]
    [InlineData(RootKey.Users, @"\REGISTRY\USER")]
    [InlineData(RootKey.CurrentUser, @"\REGISTRY\USER\" + FakeRegistrySource.CurrentUserSid)]
    [InlineData(RootKey.ClassesRoot, null)]
    [InlineData(RootKey.CurrentConfig, null)]
    public void QueryKey_NativePath_PerRoot(RootKey root, string? expected)
    {
        var fake = new FakeRegistrySource();
        var key = RegistryPath.ForRoot(root).Child("Software").Child("Contoso");
        fake.AddKey(key);
        Assert.Equal(expected, fake.QueryKey(RegistryPath.ForRoot(root), RegistryBitness.Bits64).NativePath);
        Assert.Equal(expected is null ? null : expected + @"\Software\Contoso", fake.QueryKey(key, RegistryBitness.Bits64).NativePath);
    }

    [Fact] public void AddLink_SelfLink_ThrowsUnreadable()
    {
        var fake = new FakeRegistrySource();
        var self = Hklm("SOFTWARE", "Self");
        fake.AddLink(self, self);
        // Unavailable is the failure an export reports as "The key couldn't be read".
        var read = Assert.Throws<RegistrySourceException>(() => fake.ReadValues(self, RegistryBitness.Bits64, Token));
        Assert.Equal(RegistrySourceFailure.Unavailable, read.Failure);
        var list = Assert.Throws<RegistrySourceException>(
            () => fake.EnumerateSubKeys(self.Child("Below"), RegistryBitness.Bits64, Token).ToList());
        Assert.Equal(RegistrySourceFailure.Unavailable, list.Failure);

        // QueryKey describes the link itself, as it does for any target it can't reach.
        Assert.Equal(KeyAttributes.SymbolicLink, fake.QueryKey(self, RegistryBitness.Bits64).Flags);
    }
}
