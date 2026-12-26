using System.Globalization;
using System.Security.Principal;
using HiveMind.Core.Registry;
using HiveMind.Interop.Registry;
using HiveMind.TestKit;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.Interop.Tests.Registry;

// Every test maps a throwaway app hive to a root with LiveSource.ForRoots, so nothing here reads or
// writes the live registry (R120).
public sealed class LiveSourceTests
{
    const RegistryBitness Bits64 = RegistryBitness.Bits64;
    const RegistryBitness Bits32 = RegistryBitness.Bits32;
    // An app hive refuses a value of 1 MiB or more (ERROR_NO_SYSTEM_RESOURCES), so the large value
    // stays just under it: still sixteen times the preview.
    const int LargeValueLength = 1_040_000;

    static RegistryPath Root => RegistryPath.ForRoot(RootKey.LocalMachine);
    static RegistryPath Hklm(params string[] names) => RegistryPath.Create(RootKey.LocalMachine, names);
    static CancellationToken Token => TestContext.Current.CancellationToken;

    static LiveSource Over(TempHive hive, RootKey root = RootKey.LocalMachine) =>
        LiveSource.ForRoots(new Dictionary<RootKey, SafeRegistryHandle> { [root] = hive.Root });

    static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(i * 7 + i / 251);
        return bytes;
    }

    static byte[] Bytes(params byte[] bytes) => bytes;

    // Whether Windows follows the link at this path in the hive, opened as RegOpenKeyEx opens any
    // key. The kernel reopens a link's target by its full name, and Windows refuses names under
    // \REGISTRY\A, where app hives live, so a link inside an app hive may never be followed.
    internal static bool FollowsLink(TempHive hive, string linkPath)
    {
        using var root = hive.OpenRoot();
        try
        {
            using var followed = root.OpenSubKey(linkPath);
            return followed is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    static void CreateKeys(TempHive hive, params string[] paths)
    {
        using var root = hive.OpenRoot();
        foreach (var path in paths) root.CreateSubKey(path).Dispose();
    }

    [Fact] public void EnumerateSubKeys_ReturnsNamesWithLastWriteTimes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var before = DateTimeOffset.UtcNow.AddMinutes(-5);
        CreateKeys(hive, "Alpha", "Beta", "Gamma");
        var keys = Over(hive).EnumerateSubKeys(Root, Bits64, Token).ToList();
        Assert.Equal(["Alpha", "Beta", "Gamma"], keys.Select(k => k.Name).Order(StringComparer.Ordinal));
        Assert.All(keys, k => Assert.InRange(k.LastWriteTime!.Value, before, DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.All(keys, k => Assert.Equal(TimeSpan.Zero, k.LastWriteTime!.Value.Offset));
    }

    [Fact] public void EnumerateSubKeys_NulNamedKey_ReturnsTheExactName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        NulNames.CreateKey(hive.Root, "a\0b").Dispose();
        Assert.Contains(Over(hive).EnumerateSubKeys(Root, Bits64, Token), k => k.Name == "a\0b");
    }

    [Fact] public void QueryKey_NulNamedKey_OpensThroughTheNtApi()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        // A decoy named like the part before the NUL: opening "a" instead would report its subkey.
        CreateKeys(hive, @"a\child");
        using (var nul = NulNames.CreateKey(hive.Root, "a\0b")) NulNames.SetValue(nul, "v", 4, [1, 0, 0, 0]);
        var details = Over(hive).QueryKey(Root.Child("a\0b"), Bits64);
        Assert.Equal(0, details.SubKeyCount);
        Assert.Equal(1, details.ValueCount);
        Assert.Equal(Root.Child("a\0b"), details.Path);
    }

    [Fact] public void QueryKey_KeysBelowAndAfterNulNames_Open()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using (var nul = NulNames.CreateKey(hive.Root, "a\0b")) NulNames.CreateKey(nul, "below").Dispose();
        CreateKeys(hive, @"plain\inner");
        using (var root = hive.OpenRoot()) using (var inner = root.OpenSubKey(@"plain\inner", writable: true)!)
            NulNames.CreateKey(inner.Handle, "x\0y").Dispose();
        var source = Over(hive);
        Assert.Equal(0, source.QueryKey(Hklm("a\0b", "below"), Bits64).SubKeyCount);
        Assert.Equal(0, source.QueryKey(Hklm("plain", "inner", "x\0y"), Bits64).SubKeyCount);
        Assert.Equal(["below"], source.EnumerateSubKeys(Hklm("a\0b"), Bits64, Token).Select(k => k.Name));
    }

    [Fact] public void QueryKey_255CharacterName_Works()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var name = new string('k', RegistryNames.MaxKeyNameLength);
        CreateKeys(hive, name + @"\child");
        var source = Over(hive);
        Assert.Equal(1, source.QueryKey(Root.Child(name), Bits64).SubKeyCount);
        Assert.Equal(name, source.EnumerateSubKeys(Root, Bits64, Token).Single().Name);
    }

    [Fact] public void QueryKey_PathDeeperThan32Names_Opens()
    {
        // The kernel opens at most 32 names in one call, so a deeper path opens in parts.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var names = Enumerable.Range(0, 40).Select(i => $"level{i}").ToArray();
        CreateKeys(hive, string.Join('\\', names));
        var source = Over(hive);
        Assert.Equal(0, source.QueryKey(Hklm(names), Bits64).SubKeyCount);
        Assert.Equal(1, source.QueryKey(Hklm(names[..^1]), Bits64).SubKeyCount);
    }

    [Fact] public void QueryKey_PathOfAbout30000Characters_Opens()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        // 120 names of 250 characters: past 131 the kernel's 32,767-character limit on a key's full
        // name refuses to create the key at all.
        var names = Enumerable.Range(0, 120)
            .Select(i => i.ToString("D3", CultureInfo.InvariantCulture) + new string('n', 247))
            .ToArray();
        var handles = new List<SafeRegistryHandle>();
        try
        {
            var parent = hive.Root;
            foreach (var name in names)
            {
                parent = NulNames.CreateKey(parent, name);
                handles.Add(parent);
            }

            NulNames.SetValue(parent, "deep", 4, [1, 0, 0, 0]);
        }
        finally
        {
            foreach (var handle in handles) handle.Dispose();
        }

        var source = Over(hive);
        Assert.Equal(1, source.QueryKey(Hklm(names), Bits64).ValueCount);
        Assert.Equal("deep", source.ReadValues(Hklm(names), Bits64, Token).Single().Name);
    }

    [Fact] public void QueryKey_Bits32PathOver1000Characters_Opens()
    {
        // KEY_WOW64_32KEY makes RegOpenKeyEx fail past about 1,000 characters; the source then opens
        // the rest name by name.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var names = Enumerable.Range(0, 6)
            .Select(i => i.ToString("D1", CultureInfo.InvariantCulture) + new string('w', 249))
            .ToArray();
        CreateKeys(hive, string.Join('\\', names));
        var source = Over(hive);
        Assert.Equal(0, source.QueryKey(Hklm(names), Bits32).SubKeyCount);
        Assert.Equal([names[^1]], source.EnumerateSubKeys(Hklm(names[..^1]), Bits32, Token).Select(k => k.Name));
    }

    [Fact] public void ReadValues_16383CharacterValueName_Works()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var name = new string('v', RegistryNames.MaxValueNameLength);
        using (var root = hive.OpenRoot()) using (var key = root.CreateSubKey("k")) key.SetValue(name, 5);
        var values = Over(hive).ReadValues(Hklm("k"), Bits64, Token);
        Assert.Equal(16_383, values.Single().Name.Length);
        Assert.Equal(RegValueType.DWord, values.Single().Type);
    }

    [Fact] public void ReadValues_NulNamedValue_ReturnsTheExactName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using (var key = NulNames.CreateKey(hive.Root, "k"))
        {
            NulNames.SetValue(key, "x\0y", 4, [7, 0, 0, 0]);
            NulNames.SetValue(key, "x", 4, [8, 0, 0, 0]);
        }

        var source = Over(hive);
        var value = Assert.Single(source.ReadValues(Hklm("k"), Bits64, Token), v => v.Name == "x\0y");
        Assert.Equal(RegValueType.DWord, value.Type);
        Assert.Equal(4, value.DataLength);
        Assert.Equal(Bytes(7, 0, 0, 0), value.Preview.ToArray());
        Assert.Equal(Bytes(7, 0, 0, 0), source.ReadValueData(Hklm("k"), "x\0y", Bits64));
    }

    [Fact] public void ReadValues_HugeValue_ReadsOnlyThePreview()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var data = Pattern(LargeValueLength);
        using (var root = hive.OpenRoot()) using (var key = root.CreateSubKey("k"))
            key.SetValue("big", data, RegistryValueKind.Binary);
        var v = Over(hive).ReadValues(Hklm("k"), Bits64, Token).Single();
        Assert.Equal(LargeValueLength, v.DataLength);
        Assert.Equal(ValueEntry.PreviewLimit, v.Preview.Length);
        Assert.True(v.Preview.Span.SequenceEqual(data.AsSpan(0, ValueEntry.PreviewLimit)));
    }

    [Fact] public void ReadValues_DefaultAndSmallValues_ReadWhole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using (var root = hive.OpenRoot()) using (var key = root.CreateSubKey("k"))
        {
            key.SetValue(string.Empty, "default");
            key.SetValue("empty", Array.Empty<byte>(), RegistryValueKind.Binary);
        }

        var values = Over(hive).ReadValues(Hklm("k"), Bits64, Token).ToDictionary(v => v.Name);
        Assert.Equal(RegValueType.Sz, values[string.Empty].Type);
        Assert.Equal("default\0", System.Text.Encoding.Unicode.GetString(values[string.Empty].Preview.Span));
        Assert.Equal(0, values["empty"].DataLength);
        Assert.True(values["empty"].Preview.IsEmpty);
    }

    [Fact] public void ReadValueData_ReturnsAllBytes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var data = Pattern(LargeValueLength);
        using (var root = hive.OpenRoot()) using (var key = root.CreateSubKey("k"))
            key.SetValue("big", data, RegistryValueKind.Binary);
        var read = Over(hive).ReadValueData(Hklm("k"), "big", Bits64);
        Assert.Equal(LargeValueLength, read.Length);
        Assert.True(read.AsSpan().SequenceEqual(data));
    }

    [Fact] public void ReadValueData_MissingValue_ThrowsNotFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "k");
        var ex = Assert.Throws<RegistrySourceException>(() => Over(hive).ReadValueData(Hklm("k"), "nope", Bits64));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
        Assert.Equal(2, ex.NativeError);
    }

    [Fact] public void QueryKey_ClassNameCountsAndVolatileFlag()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using (var key = NulNames.CreateKey(hive.Root, "c", "HiveMindClass", isVolatile: true))
        {
            NulNames.CreateKey(key, "s1", isVolatile: true).Dispose();
            NulNames.CreateKey(key, "s2", isVolatile: true).Dispose();
            NulNames.SetValue(key, "a", 3, new byte[10]);
            NulNames.SetValue(key, "b", 3, new byte[300]);
            NulNames.SetValue(key, "c", 3, new byte[20]);
        }

        var d = Over(hive).QueryKey(Hklm("c"), Bits64);
        Assert.Equal("HiveMindClass", d.ClassName);
        Assert.True(d.Flags.HasFlag(KeyAttributes.Volatile));
        Assert.False(d.Flags.HasFlag(KeyAttributes.SymbolicLink));
        Assert.Equal(2, d.SubKeyCount);
        Assert.Equal(3, d.ValueCount);
        Assert.Equal(300, d.MaxValueDataLength);
        Assert.NotNull(d.LastWriteTime);
        Assert.Null(d.LinkTarget);
    }

    [Fact] public void QueryKey_KeyWithoutClass_HasNullClassName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "plain");
        var d = Over(hive).QueryKey(Hklm("plain"), Bits64);
        Assert.Null(d.ClassName);
        Assert.Equal(KeyAttributes.None, d.Flags);
    }

    [Fact] public void QueryKey_SymbolicLink_ReportsFlagAndTarget()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using var target = NulNames.CreateKey(hive.Root, "target");
        var targetPath = NulNames.GetNtPath(target);
        using var link = NulNames.TryCreateLink(hive.Root, "link", targetPath);
        Assert.SkipWhen(link is null, "App hives refuse symbolic links on this Windows build");
        var d = Over(hive).QueryKey(Hklm("link"), Bits64);
        Assert.True(d.Flags.HasFlag(KeyAttributes.SymbolicLink));
        Assert.Equal(targetPath, d.LinkTarget);
    }

    [Fact] public void QueryKey_PlainKey_NativePathIsTheKernelName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using var plain = NulNames.CreateKey(hive.Root, "plain");
        // Past the first 256-byte answer, so the name's buffer has to grow.
        var longName = new string('n', 200);
        using var deep = NulNames.CreateKey(plain, longName);
        var source = Over(hive);
        Assert.Equal(NulNames.GetNtPath(hive.Root), source.QueryKey(Root, Bits64).NativePath);
        Assert.Equal(NulNames.GetNtPath(plain), source.QueryKey(Hklm("plain"), Bits64).NativePath);
        Assert.Equal(NulNames.GetNtPath(deep), source.QueryKey(Hklm("plain", longName), Bits64).NativePath);
    }

    [Fact] public void QueryKey_SymbolicLink_NativePathIsTheTargets()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using var target = NulNames.CreateKey(hive.Root, "target");
        var targetPath = NulNames.GetNtPath(target);
        using var link = NulNames.TryCreateLink(hive.Root, "link", targetPath);
        Assert.SkipWhen(link is null, "App hives refuse symbolic links on this Windows build");
        Assert.SkipWhen(!FollowsLink(hive, "link"), "App hives refuse symbolic links on this Windows build");
        var d = Over(hive).QueryKey(Hklm("link"), Bits64);
        Assert.True(d.Flags.HasFlag(KeyAttributes.SymbolicLink));
        Assert.Equal(targetPath, d.LinkTarget);
        Assert.Equal(targetPath, d.NativePath);
    }

    [Fact] public void QueryKey_LinkIntoSam_IsNotFollowed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        const string Sam = @"\REGISTRY\MACHINE\SAM\SAM";
        using var hive = TempHive.Create();
        using var link = NulNames.TryCreateLink(hive.Root, "evil", Sam);
        Assert.SkipWhen(link is null, "App hives refuse symbolic links on this Windows build");
        var d = Over(hive).QueryKey(Hklm("evil"), Bits64);
        Assert.True(d.Flags.HasFlag(KeyAttributes.SymbolicLink));
        Assert.Equal(Sam, d.LinkTarget);
        Assert.Equal(NulNames.GetNtPath(link!), d.NativePath);
    }

    [Fact] public void QueryKey_DeniedKey_ThrowsAccessDeniedWithNativeError5()
    {
        // A loaded app hive refuses DACL changes (SetAccessControl throws UnauthorizedAccessException),
        // and RegLoadAppKey fails with ERROR_BADDB unless the loader may read every key. So the hive is
        // written offline with offreg.dll, the key grants read only to Everyone, and the call runs under
        // a copy of this process's token in which Everyone is deny-only.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.SkipUnless(OffregPresent, "offreg.dll not present");
        using var me = WindowsIdentity.GetCurrent();
        var user = me.User!.Value;
        using var hive = TempHive.CreateFrom(path => OfflineHive.Write(
            path,
            $"O:{user}G:{user}D:P(A;OICI;KA;;;WD)",
            [("locked", "O:SYG:SYD:P(A;;KA;;;SY)(A;;KR;;;WD)")]));
        var source = Over(hive);
        Assert.Equal(1, source.QueryKey(Root, Bits64).SubKeyCount);
        Assert.Equal(0, source.QueryKey(Hklm("locked"), Bits64).SubKeyCount);
        using var token = RestrictedToken.WithoutEveryone();
        var thrown = WindowsIdentity.RunImpersonated(
            token, () => Record.Exception(() => source.QueryKey(Hklm("locked"), Bits64)));
        var ex = Assert.IsType<RegistrySourceException>(thrown);
        Assert.Equal(RegistrySourceFailure.AccessDenied, ex.Failure);
        Assert.Equal(5, ex.NativeError);
        Assert.Equal(Hklm("locked"), ex.Path);
    }

    [Fact] public void QueryKey_DeletedKey_ThrowsNotFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "gone");
        using (var root = hive.OpenRoot()) root.DeleteSubKey("gone");
        var ex = Assert.Throws<RegistrySourceException>(() => Over(hive).QueryKey(Hklm("gone"), Bits64));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
        Assert.Equal(2, ex.NativeError);
    }

    [Fact] public void EnumerateSubKeys_KeyDeletedBeforeFirstMoveNext_ThrowsNotFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "gone");
        var items = Over(hive).EnumerateSubKeys(Hklm("gone"), Bits64, Token);
        using (var root = hive.OpenRoot()) root.DeleteSubKey("gone");
        using var e = items.GetEnumerator();
        var ex = Assert.Throws<RegistrySourceException>(() => e.MoveNext());
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
    }

    [Fact] public void EnumerateSubKeys_CancelledToken_Throws()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "a", "b");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var source = Over(hive);
        Assert.ThrowsAny<OperationCanceledException>(() => source.EnumerateSubKeys(Root, Bits64, cts.Token).ToList());
        Assert.ThrowsAny<OperationCanceledException>(() => source.ReadValues(Root, Bits64, cts.Token));
    }

    [Fact] public void GetSecuritySummary_OwnerAndAccess()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "owned");
        var s = Over(hive).GetSecuritySummary(Hklm("owned"), Bits64);
        // The token's default owner (TokenOwner), not TokenUser: an elevated runner's is Administrators.
        using var me = WindowsIdentity.GetCurrent();
        Assert.Equal(me.Owner!.Value, s.OwnerSid);
        Assert.Equal(KeyAccess.ReadWrite, s.CurrentUserAccess);
        Assert.True(s.AceCount > 0);
    }

    [Fact] public void GetSecuritySummary_ReadOnlyDacl_ReportsReadOnly()
    {
        // The hive file is written with offreg.dll, because a loaded app hive refuses DACL changes.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.SkipUnless(OffregPresent, "offreg.dll not present");
        using var me = WindowsIdentity.GetCurrent();
        var user = me.User!.Value;
        using var hive = TempHive.CreateFrom(path => OfflineHive.Write(
            path, $"O:{user}G:{user}D:P(A;OICI;KA;;;WD)", [("ro", $"O:{user}G:{user}D:P(A;;KR;;;WD)")]));
        var s = Over(hive).GetSecuritySummary(Hklm("ro"), Bits64);
        Assert.Equal(KeyAccess.ReadOnly, s.CurrentUserAccess);
        Assert.Equal(user, s.OwnerSid);
        Assert.Equal(1, s.AceCount);
        Assert.True(s.HasExplicitAces);
        Assert.True(s.InheritanceProtected);
        Assert.Null(s.IntegrityLabel);
        Assert.Equal(KeyAccess.ReadWrite, Over(hive).GetSecuritySummary(Root, Bits64).CurrentUserAccess);
    }

    [Fact] public void QueryKey_ProtectedPath_ThrowsAccessDeniedWithoutOpening()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        // The hive has a SAM key the source could open, so only the refusal explains the failure.
        CreateKeys(hive, @"SAM\Domains", "SECURITY");
        var source = Over(hive);
        var ex = Assert.Throws<RegistrySourceException>(() => source.QueryKey(Hklm("SAM"), Bits64));
        Assert.Equal(RegistrySourceFailure.AccessDenied, ex.Failure);
        Assert.Equal(5, ex.NativeError);
        Assert.StartsWith("SAM and SECURITY are locked", ex.Message, StringComparison.Ordinal);
    }

    [Fact] public void EveryCall_ProtectedPath_IsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, @"SAM\Domains", "SECURITY");
        var source = Over(hive);
        Action[] calls =
        [
            () => source.QueryKey(Hklm("SECURITY"), Bits64),
            () => _ = source.EnumerateSubKeys(Hklm("SAM"), Bits64, Token).ToList(),
            () => source.ReadValues(Hklm("sam", "Domains"), Bits32, Token),
            () => source.ReadValueData(Hklm("SAM"), string.Empty, Bits64),
            () => source.GetSecuritySummary(Hklm("SAM"), Bits64),
            () => source.Watch(Hklm("SAM"), Bits64, () => { }).Dispose(),
        ];
        foreach (var call in calls)
        {
            var ex = Assert.Throws<RegistrySourceException>(call);
            Assert.Equal(RegistrySourceFailure.AccessDenied, ex.Failure);
        }

        Assert.Equal(
            ["SAM", "SECURITY"],
            source.EnumerateSubKeys(Root, Bits64, Token).Select(k => k.Name).Order(StringComparer.Ordinal));
    }

    [Fact] public async Task Watch_ValueAdded_RaisesChangedWithin2Seconds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "w");
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (Over(hive).Watch(Hklm("w"), Bits64, () => changed.TrySetResult()))
        {
            using (var root = hive.OpenRoot()) using (var key = root.OpenSubKey("w", writable: true)!)
                key.SetValue("added", 1);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(2), Token);
        }
    }

    [Fact] public void Watch_SecondChange_RaisesAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "w");
        using var signal = new SemaphoreSlim(0);
        using var watch = Over(hive).Watch(Hklm("w"), Bits64, () => signal.Release());
        using var root = hive.OpenRoot();
        using var key = root.OpenSubKey("w", writable: true)!;
        key.SetValue("first", 1);
        Assert.True(signal.Wait(TimeSpan.FromSeconds(2), Token));
        key.SetValue("second", 2);
        Assert.True(signal.Wait(TimeSpan.FromSeconds(2), Token));
    }

    [Fact] public void Watch_Dispose_StopsCallbacks()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "w");
        var calls = 0;
        var watch = Over(hive).Watch(Hklm("w"), Bits64, () => Interlocked.Increment(ref calls));
        watch.Dispose();
        using (var root = hive.OpenRoot()) using (var key = root.OpenSubKey("w", writable: true)!)
            key.SetValue("after", 1);
        Thread.Sleep(500);
        Assert.Equal(0, Volatile.Read(ref calls));
        watch.Dispose();
    }

    [Fact] public void Watch_DisposedInsideCallback_DoesNotDeadlock()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "w");
        using var done = new ManualResetEventSlim();
        IDisposable? watch = null;
        watch = Over(hive).Watch(Hklm("w"), Bits64, () =>
        {
            Volatile.Read(ref watch)?.Dispose();
            done.Set();
        });
        using (var root = hive.OpenRoot()) using (var key = root.OpenSubKey("w", writable: true)!) key.SetValue("x", 1);
        Assert.True(done.Wait(TimeSpan.FromSeconds(2), Token));
        watch.Dispose();
    }

    [Fact] public void Watch_MissingKey_ThrowsNotFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var ex = Assert.Throws<RegistrySourceException>(() => Over(hive).Watch(Hklm("nope"), Bits64, () => { }));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
    }

    [Fact] public void AccessMask_MapsViewToWow64Flag()
    {
        Assert.Equal(0x20019u | 0x0100u, LiveSource.AccessMask(RegistryBitness.Bits64));
        Assert.Equal(0x20019u | 0x0200u, LiveSource.AccessMask(RegistryBitness.Bits32));
    }

    [Fact] public void QueryKey_ForRootsSource_NeverSetsHiveRoot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        CreateKeys(hive, "k");
        var source = Over(hive);
        Assert.False(source.QueryKey(Root, Bits64).Flags.HasFlag(KeyAttributes.HiveRoot));
        Assert.False(source.QueryKey(Hklm("k"), Bits64).Flags.HasFlag(KeyAttributes.HiveRoot));
    }

    [Fact] public void ForRoots_DescribesItself()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var first = TempHive.Create();
        using var second = TempHive.Create();
        var source = LiveSource.ForRoots(
            new Dictionary<RootKey, SafeRegistryHandle>
            {
                [RootKey.Users] = second.Root,
                [RootKey.ClassesRoot] = first.Root,
            });
        Assert.Equal("Test hives", source.DisplayName);
        Assert.Equal([RootKey.ClassesRoot, RootKey.Users], source.Roots);
        Assert.Equal(
            SourceCapabilities.Read | SourceCapabilities.Watch
                | SourceCapabilities.LastWriteTime | SourceCapabilities.Security,
            source.Capabilities);
        var ex = Assert.Throws<RegistrySourceException>(() => source.QueryKey(Root, Bits64));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
    }

    // Under HKCR every read goes through the Win32 functions on the merged handle (R130). Mapping a
    // hive to ClassesRoot runs that path without touching the live HKCR.
    [Fact] public void ClassesRootSource_ReadsThroughWin32()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        var data = Pattern(LargeValueLength);
        using (var key = NulNames.CreateKey(hive.Root, "k\0z", "Cls"))
        {
            NulNames.CreateKey(key, "sub").Dispose();
            NulNames.SetValue(key, "v\0w", 4, [9, 0, 0, 0]);
            NulNames.SetValue(key, "big", 3, data);
            NulNames.SetValue(key, "small", 1, System.Text.Encoding.Unicode.GetBytes("text\0"));
        }

        var source = Over(hive, RootKey.ClassesRoot);
        var root = RegistryPath.ForRoot(RootKey.ClassesRoot);
        var path = root.Child("k\0z");
        var entry = Assert.Single(source.EnumerateSubKeys(root, Bits64, Token));
        Assert.Equal("k\0z", entry.Name);
        Assert.NotNull(entry.LastWriteTime);
        Assert.Equal(["sub"], source.EnumerateSubKeys(path, Bits64, Token).Select(k => k.Name));
        var d = source.QueryKey(path, Bits64);
        Assert.Equal(("Cls", 1, 3, LargeValueLength), (d.ClassName, d.SubKeyCount, d.ValueCount, d.MaxValueDataLength));
        var values = source.ReadValues(path, Bits64, Token).ToDictionary(v => v.Name);
        Assert.Equal((RegValueType.DWord, 4L), (values["v\0w"].Type, values["v\0w"].DataLength));
        Assert.Equal(Bytes(9, 0, 0, 0), values["v\0w"].Preview.ToArray());
        Assert.Equal(LargeValueLength, values["big"].DataLength);
        Assert.True(values["big"].Preview.IsEmpty);
        Assert.Equal("text\0", System.Text.Encoding.Unicode.GetString(values["small"].Preview.Span));
        Assert.Equal(Bytes(9, 0, 0, 0), source.ReadValueData(path, "v\0w", Bits64));
        Assert.True(source.ReadValueData(path, "big", Bits64).AsSpan().SequenceEqual(data));
        Assert.Equal(KeyAccess.ReadWrite, source.GetSecuritySummary(path, Bits64).CurrentUserAccess);
    }

    static bool OffregPresent => File.Exists(Path.Combine(Environment.SystemDirectory, "offreg.dll"));
}
