using System.Text;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

// The tests call the tab on the UI thread, as the view does, and wait on its tasks; none sleeps.
public sealed class CopyPathTests
{
    private static readonly RegistryPath _software = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE");
    private static readonly RegistryPath _contoso = _software.Child("Contoso");

    [Fact]
    public async Task CopyPath_Default_UsesTheAbbreviationSetting()
    {
        using (var t = new TestServices())
        {
            AddContoso(t.Fake);
            using var tab = await NewTabAtAsync(t, _contoso);

            await CopyAsync(t, tab);

            Assert.Equal(@"HKLM\SOFTWARE\Contoso", t.Clipboard.Text);
        }

        using (var t = new TestServices())
        {
            AddContoso(t.Fake);
            t.Settings.Save(t.Settings.Load() with { UseAbbreviations = false });
            using var tab = await NewTabAtAsync(t, _contoso);

            await CopyAsync(t, tab);

            Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", t.Clipboard.Text);
        }
    }

    [Fact]
    public async Task CopyPath_GivenFormat_UsesIt()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = await NewTabAtAsync(t, _contoso);

        await CopyAsync(t, tab, PathFormat.Native);

        Assert.Equal(PathFormatter.Format(_contoso, PathFormat.Native, FakeRegistrySource.CurrentUserSid), t.Clipboard.Text);
    }

    [Fact]
    public async Task CopyPath_AtThisPC_CopiesNothing()
    {
        using var t = new TestServices();
        using var tab = t.NewTab();

        await CopyAsync(t, tab);

        Assert.Null(t.Clipboard.Text);
    }

    [Fact]
    public async Task CopyPath_NameWithNul_CopiesNothing()
    {
        using var t = new TestServices();
        var nulNamed = _software.Child("Con\0toso");
        t.Fake.AddKey(nulNamed);
        using var tab = await NewTabAtAsync(t, nulNamed);
        Assert.Equal(nulNamed, tab.CurrentKey);

        await CopyAsync(t, tab);

        Assert.Null(t.Clipboard.Text);
    }

    [Fact]
    public async Task CopyPath_IsNotJournaled()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = await NewTabAtAsync(t, _contoso);
        var segment = t.Journal.CurrentSegmentPath;

        await CopyAsync(t, tab);

        Assert.NotNull(t.Clipboard.Text);
        Assert.Empty(JournalReader.ReadRecords(segment));
    }

    private static async Task<KeyTabViewModel> NewTabAtAsync(TestServices t, RegistryPath key)
    {
        var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(key));
        return tab;
    }

    private static Task<bool> CopyAsync(TestServices t, KeyTabViewModel tab, PathFormat? format = null) =>
        t.RunOnUiAsync(() =>
        {
            tab.CopyPath(format);
            return true;
        });

    private static void AddContoso(FakeRegistrySource fake) =>
        fake.SetValue(_contoso, "Version", RegValueType.Sz, Encoding.Unicode.GetBytes("1.0\0"));
}
