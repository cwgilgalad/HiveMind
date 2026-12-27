using HiveMind.Core.Storage;
using HiveMind.Testing;
using HiveMind.ViewModels.Help;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

public sealed class HelpViewModelTests : IDisposable
{
    private static readonly LinkRun _link = new("a link", new Uri("https://example.com/a"), Anchor: null);

    private readonly TempDirectory _directory = new();
    private readonly FakeClipboard _clipboard = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task Load_ShowsTheGuide()
    {
        var help = NewHelp();

        await help.LoadAsync(Write("guide.md", "# Title"));

        Assert.Equal(new HeadingBlock(1, "Title", "title"), Assert.Single(help.Guide!.Blocks));
        Assert.Null(help.LoadError);
    }

    [Theory]
    [InlineData(GuideDocument.MaxBytes, false)]
    [InlineData(GuideDocument.MaxBytes + 1, true)]
    public async Task Load_FileOverMaxBytes_SetsLoadErrorAndLeavesGuideNull(int length, bool tooLarge)
    {
        var help = NewHelp();

        await help.LoadAsync(Write("guide.md", new string('a', length)));

        Assert.Equal(tooLarge ? EnUs.Get("Help_TooLarge") : null, help.LoadError);
        Assert.Equal(tooLarge, help.Guide is null);
    }

    [Theory]
    [InlineData("missing.md")]
    [InlineData("missing/guide.md")]
    public async Task Load_MissingFile_SetsLoadError(string name)
    {
        var help = NewHelp();

        await help.LoadAsync(Path.Combine(_directory.Path, name));

        Assert.Equal(EnUs.Get("Help_Missing"), help.LoadError);
        Assert.Null(help.Guide);
    }

    [Fact]
    public async Task Load_FileThatCantBeRead_SetsLoadError()
    {
        var help = NewHelp();

        // Opening a folder as a file is refused on both systems.
        await help.LoadAsync(_directory.Path);

        Assert.Equal(EnUs.Get("Help_Unreadable"), help.LoadError);
        Assert.Null(help.Guide);
    }

    [Fact]
    public async Task Load_BadUtf8_ShowsReplacementCharacters()
    {
        var help = NewHelp();
        var path = Path.Combine(_directory.Path, "guide.md");
        await File.WriteAllBytesAsync(path, [(byte)'a', 0xFF, (byte)'b'], TestContext.Current.CancellationToken);

        await help.LoadAsync(path);

        var paragraph = Assert.IsType<ParagraphBlock>(Assert.Single(help.Guide!.Blocks));
        Assert.Equal(new TextRun("a\uFFFDb", Bold: false, Code: false), Assert.Single(paragraph.Inlines));
    }

    [Fact]
    public async Task Load_Twice_ShowsTheSecondFile()
    {
        // Each result comes back through the context the load was started on, so this one decides the order.
        using var context = new HoldingContext();
        var help = NewHelp();
        var first = Write("first.md", "# First");
        var second = Write("second.md", "# Second");
        var (firstLoad, secondLoad) = context.Run(() => (help.LoadAsync(first), help.LoadAsync(second)));
        await context.WaitForAsync(2);

        // Both files are read. Whichever result comes first, the second file is the one that shows.
        context.RunHeld(newestFirst: true);
        await Task.WhenAll(firstLoad, secondLoad);

        Assert.Equal("Second", Assert.IsType<HeadingBlock>(help.Guide!.Blocks[0]).Text);
    }

    [Fact]
    public async Task Load_AfterAnError_ClearsTheError()
    {
        var help = NewHelp();
        await help.LoadAsync(Path.Combine(_directory.Path, "missing.md"));

        await help.LoadAsync(Write("guide.md", "text"));

        Assert.Null(help.LoadError);
        Assert.NotNull(help.Guide);
    }

    [Fact]
    public async Task Load_ClearsTheAddress()
    {
        var help = NewHelp(elevated: true);
        help.FollowLink(_link);

        await help.LoadAsync(Write("guide.md", "text"));

        Assert.Null(help.CopyableAddress);
    }

    [Fact]
    public void FollowLink_Elevated_SetsCopyableAddressAndNeverLaunches()
    {
        var help = NewHelp(elevated: true);
        var launched = new List<Uri>();
        help.LaunchRequested += (_, address) => launched.Add(address);

        help.FollowLink(_link);

        Assert.Equal("https://example.com/a", help.CopyableAddress);
        Assert.Empty(launched);
    }

    [Fact]
    public void FollowLink_NotElevated_RaisesLaunchRequested()
    {
        var help = NewHelp();
        var launched = new List<Uri>();
        help.LaunchRequested += (_, address) => launched.Add(address);
        help.ShowAddress(new Uri("https://example.com/old"));

        help.FollowLink(_link);

        Assert.Equal([_link.Target!], launched);
        Assert.Null(help.CopyableAddress);
    }

    [Fact]
    public void FollowLink_Anchor_RaisesAnchorRequested()
    {
        var help = NewHelp(elevated: true);
        var anchors = new List<string>();
        help.AnchorRequested += (_, anchor) => anchors.Add(anchor);
        help.FollowLink(_link);

        help.FollowLink(new LinkRun("a jump", Target: null, "tabs"));

        Assert.Equal(["tabs"], anchors);
        Assert.Null(help.CopyableAddress);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://example.com/")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("relative")]
    public void FollowLink_NoTarget_DoesNothing(string? target)
    {
        // The parser keeps https addresses only; the last check before a launch doesn't rely on it.
        var help = NewHelp();
        help.LaunchRequested += (_, _) => Assert.Fail("Nothing may open.");
        help.AnchorRequested += (_, _) => Assert.Fail("There is no heading to go to.");

        help.FollowLink(new LinkRun("text", target is null ? null : new Uri(target, UriKind.RelativeOrAbsolute), Anchor: null));

        Assert.Null(help.CopyableAddress);
    }

    [Fact]
    public void CopyAddress_PutsTheAddressOnTheClipboard()
    {
        var help = NewHelp();
        help.CopyAddress();
        Assert.Null(_clipboard.Text);

        help.ShowAddress(_link.Target!);
        help.CopyAddress();

        Assert.Equal("https://example.com/a", _clipboard.Text);
    }

    private HelpViewModel NewHelp(bool elevated = false) => new(
        new HostInfo(
            IsElevated: elevated,
            InstallFolderAdminOnly: true,
            InstallFolderProblem: null,
            DataRoot: new DataRootInfo(_directory.Path, IsPortable: false, DataRootFallback.None),
            DataVolumeFileSystem: "NTFS",
            UserSid: "S-1-5-21-1-2-3-1001"),
        _clipboard,
        EnUs.Get);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_directory.Path, name);
        File.WriteAllText(path, text);
        return path;
    }

    // Keeps what is posted to it until the test runs it.
    private sealed class HoldingContext : SynchronizationContext, IDisposable
    {
        private readonly Lock _gate = new();
        private readonly List<Action> _held = [];
        private readonly SemaphoreSlim _posted = new(0);

        public void Dispose() => _posted.Dispose();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_gate)
            {
                _held.Add(() => d(state));
            }

            _posted.Release();
        }

        public T Run<T>(Func<T> call)
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                return call();
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }

        public async Task WaitForAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.True(await _posted.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
            }
        }

        public void RunHeld(bool newestFirst)
        {
            List<Action> held;
            lock (_gate)
            {
                held = [.. _held];
                _held.Clear();
            }

            if (newestFirst)
            {
                held.Reverse();
            }

            held.ForEach(action => action());
        }
    }
}
