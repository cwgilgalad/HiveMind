using System.Globalization;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Details;

namespace HiveMind.ViewModels.Tests;

// The tests start every load on the UI thread, as the tab does, and wait for the task it returns.
// Shown text is built from the en-US .resw, never from an English literal (R122).
public sealed class KeyDetailsViewModelTests
{
    // Bounds every wait, so a broken load fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly RegistryPath _software = RegistryPath.ForRoot(RootKey.CurrentUser).Child("Software");
    private static readonly RegistryPath _key = _software.Child("Contoso");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Load_ShowsCountsClassLastWriteAndTotalSize()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key, className: "ContosoClass");
        fake.AddKey(_key.Child("First"));
        fake.AddKey(_key.Child("Second"));
        fake.SetValue(_key, "Small", RegValueType.Binary, new byte[10]);
        fake.SetValue(_key, "Large", RegValueType.Binary, new byte[300_000]);
        var values = fake.ReadValues(_key, RegistryBitness.Bits64, Token);
        var expectedLastWrite = fake.QueryKey(_key, RegistryBitness.Bits64).LastWriteTime;
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, _key, values: values);

        var shown = Assert.IsType<KeyDetails>(details.Details);
        Assert.Equal(
            ("ContosoClass", 2, 2, expectedLastWrite),
            (shown.ClassName, shown.SubKeyCount, shown.ValueCount, shown.LastWriteTime));
        Assert.NotNull(expectedLastWrite);
        Assert.Equal(300_010, details.TotalDataSize);
        Assert.Empty(details.FlagTexts);
        Assert.False(details.IsLocked);

        // R72: QueryKey and GetSecuritySummary ran on the thread pool, never on the UI thread.
        Assert.Equal(0, fake.CallsOnThread(ui.UiThreadId));
    }

    [Fact]
    public async Task Load_FlagTexts()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var volatileKey = _software.Child("Volatile");
        var system = _hklm.Child("SYSTEM");
        var link = system.Child("CurrentControlSet");
        var virtualized = _software.Child("Virtualized");
        fake.AddKey(volatileKey, KeyAttributes.Volatile);
        fake.AddKey(system.Child("ControlSet001"));
        fake.AddLink(link, system.Child("ControlSet001"));
        fake.AddKey(virtualized, KeyAttributes.VirtualizationEnabled);
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, volatileKey);
        Assert.Equal([EnUs.Get("Details_Flag_Volatile")], details.FlagTexts);

        await LoadAsync(ui, details, link);
        Assert.Equal(
            [Format(EnUs.Get("Details_Flag_SymbolicLink"), @"\REGISTRY\MACHINE\SYSTEM\ControlSet001")],
            details.FlagTexts);

        await LoadAsync(ui, details, virtualized);
        Assert.Equal([EnUs.Get("Details_Flag_VirtualizationOn")], details.FlagTexts);
    }

    [Theory]
    [InlineData(KeyAccess.ReadWrite, "Details_Access_ReadWrite")]
    [InlineData(KeyAccess.ReadOnly, "Details_Access_ReadOnly")]
    public async Task Load_AccessText(KeyAccess access, string resourceKey)
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key);
        fake.SetSecurity(_key, new KeySecuritySummary(
            "S-1-5-32-544", @"BUILTIN\Administrators", access, AceCount: 3, HasExplicitAces: false,
            InheritanceProtected: false, IntegrityLabel: null));
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, _key);

        Assert.True(details.ShowSecurity);
        Assert.Equal(EnUs.Get(resourceKey), details.AccessText);
        Assert.Equal(EnUs.Get("Details_Inheritance_Inherited"), details.InheritanceText);
    }

    [Fact]
    public async Task Load_NulsInRegistryTexts_AreDrawnVisibly()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var target = _hklm.Child("SOFTWARE").Child("Tar\0get");
        var link = _software.Child("Link");
        fake.AddKey(_key, className: "Con\0toso");
        fake.SetSecurity(_key, new KeySecuritySummary(
            "S-1-5-32-544", OwnerName: "Ad\0mins", KeyAccess.ReadOnly, AceCount: 1, HasExplicitAces: true,
            InheritanceProtected: false, IntegrityLabel: null));
        fake.AddKey(target);
        fake.AddLink(link, target);
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, _key);
        Assert.Equal("Con\u2400toso", details.ClassName);
        Assert.Equal(Format(EnUs.Get("Details_Owner"), "Ad\u2400mins"), details.OwnerText);

        await LoadAsync(ui, details, link);
        Assert.Null(details.ClassName);
        Assert.Equal(
            [Format(EnUs.Get("Details_Flag_SymbolicLink"), "\\REGISTRY\\MACHINE\\SOFTWARE\\Tar\u2400get")], details.FlagTexts);
    }

    [Fact]
    public async Task Load_Key_IsTheKeyTheDetailsAreOf()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var sam = _hklm.Child("SAM");
        var missing = _software.Child("Missing");
        fake.AddKey(_key);
        var details = NewDetails(fake, ui);
        Assert.Null(details.Key);

        await LoadAsync(ui, details, _key);
        Assert.Equal(_key, details.Key);

        await LoadAsync(ui, details, sam);
        Assert.Equal(sam, details.Key);

        await LoadAsync(ui, details, missing);
        Assert.Equal(missing, details.Key);
    }

    [Fact]
    public async Task Load_OwnerWithoutName_ShowsTheSid()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        const string sid = "S-1-5-21-1000-1000-1000-1001";
        fake.AddKey(_key);
        fake.SetSecurity(_key, new KeySecuritySummary(
            sid, OwnerName: null, KeyAccess.ReadOnly, AceCount: 2, HasExplicitAces: true,
            InheritanceProtected: false, IntegrityLabel: null));
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, _key);

        Assert.Equal(Format(EnUs.Get("Details_Owner"), sid), details.OwnerText);
        Assert.Equal(EnUs.Get("Details_Inheritance_Mixed"), details.InheritanceText);
    }

    [Fact]
    public async Task Load_Locked_NeverCallsTheSource()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var sam = _hklm.Child("SAM");
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, sam.Child("SAM"));

        Assert.True(details.IsLocked);
        Assert.Equal(EnUs.Get("Details_Access_Locked"), details.AccessText);
        Assert.Equal(0, fake.CallsFor(sam));
        Assert.Null(details.Details);
        Assert.Empty(details.FlagTexts);
        Assert.Null(details.OwnerText);
        Assert.Null(details.InheritanceText);
        Assert.True(details.ShowSecurity);
    }

    [Fact]
    public async Task Load_SourceWithoutSecurity_HidesTheSecuritySection()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key);
        var details = NewDetails(new CapabilityMaskingSource(fake, SourceCapabilities.Security), ui);

        await LoadAsync(ui, details, _key);

        Assert.False(details.ShowSecurity);
        Assert.Null(details.OwnerText);
        Assert.Null(details.AccessText);
        Assert.Null(details.InheritanceText);
        Assert.NotNull(details.Details);

        // Only QueryKey reached the source: no GetSecuritySummary.
        Assert.Equal(1, fake.CallsFor(_key));
    }

    [Fact]
    public async Task Load_QueryFails_ShowsTheRest()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Small", RegValueType.Binary, new byte[10]);
        fake.SetValue(_key, "Large", RegValueType.Binary, new byte[300_000]);
        var values = fake.ReadValues(_key, RegistryBitness.Bits64, Token);
        fake.Remove(_key);
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, _key, values: values);

        Assert.Null(details.Details);
        Assert.Empty(details.FlagTexts);
        Assert.Equal(300_010, details.TotalDataSize);
        Assert.Equal(EnUs.Get("Details_Access_Unreadable"), details.AccessText);
        Assert.Null(details.OwnerText);
        Assert.Null(details.InheritanceText);
    }

    [Fact]
    public async Task Load_NewerLoadWins()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var other = _software.Child("Other");
        fake.AddKey(_key);
        fake.AddKey(other);
        var source = new HeldQuerySource(fake);
        var gate = source.Hold(_key);
        var details = NewDetails(source, ui);

        var first = await RunOnUiAsync(ui, () => details.LoadAsync(_key, RegistryBitness.Bits64, [], Token));
        await gate.Entered.WaitAsync(_timeout, Token);
        await LoadAsync(ui, details, other);

        // The first QueryKey now returns, after the second key is shown; the first load ends quietly.
        gate.Open();
        await first.WaitAsync(_timeout, Token);
        await ui.DrainAsync();

        Assert.Equal(other, details.Details?.Path);
    }

    [Fact]
    public async Task Load_Wow64Text()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var contoso = _hklm.Child("SOFTWARE").Child("Contoso");
        var select = _hklm.Child("SYSTEM").Child("Select");
        fake.AddKey(contoso);
        fake.AddKey(select);
        var details = NewDetails(fake, ui);

        await LoadAsync(ui, details, contoso, RegistryBitness.Bits64);
        Assert.Equal(EnUs.Get("Details_Wow64_Redirected64"), details.Wow64Text);

        await LoadAsync(ui, details, contoso, RegistryBitness.Bits32);
        Assert.Equal(EnUs.Get("Details_Wow64_Redirected32"), details.Wow64Text);

        await LoadAsync(ui, details, select, RegistryBitness.Bits64);
        Assert.Null(details.Wow64Text);
    }

    private static KeyDetailsViewModel NewDetails(IRegistrySource source, TestDispatcher ui) => new(source, ui, EnUs.Get);

    // Starts a load on the UI thread, as the tab does, and waits for it.
    private static async Task LoadAsync(
        TestDispatcher ui,
        KeyDetailsViewModel details,
        RegistryPath key,
        RegistryBitness bitness = RegistryBitness.Bits64,
        IReadOnlyList<ValueEntry>? values = null)
    {
        var load = await RunOnUiAsync(ui, () => details.LoadAsync(key, bitness, values ?? [], Token));
        await load.WaitAsync(_timeout, Token);
    }

    private static string Format(string format, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);

    // Runs a call on the UI thread, as the view makes it, and returns what it returned.
    private static async Task<T> RunOnUiAsync<T>(TestDispatcher ui, Func<T> call)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            try
            {
                result.SetResult(call());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return await result.Task.WaitAsync(_timeout, Token);
    }

    // Holds a key's next QueryKey until the test opens the gate; every other call passes through.
    private sealed class HeldQuerySource(IRegistrySource inner) : IRegistrySource
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<RegistryPath, ScriptedValuesSource.Gate> _gates = new();

        public string DisplayName => inner.DisplayName;

        public SourceCapabilities Capabilities => inner.Capabilities;

        public IReadOnlyList<RootKey> Roots => inner.Roots;

        public ScriptedValuesSource.Gate Hold(RegistryPath path)
        {
            var gate = new ScriptedValuesSource.Gate();
            _gates[path] = gate;
            return gate;
        }

        public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
        {
            if (_gates.TryRemove(path, out var gate))
            {
                gate.Pass();
            }

            return inner.QueryKey(path, bitness);
        }

        public IEnumerable<KeyEntry> EnumerateSubKeys(
            RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default) =>
            inner.EnumerateSubKeys(path, bitness, cancellationToken);

        public IReadOnlyList<ValueEntry> ReadValues(
            RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default) =>
            inner.ReadValues(path, bitness, cancellationToken);

        public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness) =>
            inner.ReadValueData(path, valueName, bitness);

        public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness) =>
            inner.GetSecuritySummary(path, bitness);

        public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed) =>
            inner.Watch(path, bitness, changed);
    }
}
