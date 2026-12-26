using HiveMind.Core.Registry;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

public sealed class NavigationHistoryTests
{
    private static readonly RegistryPath _software = RegistryPath.Create(RootKey.LocalMachine, ["SOFTWARE"]);

    private static RegistryPath Key(int index) => _software.Child($"Key{index:D3}");

    [Fact]
    public void History_KeepsAtMost100()
    {
        var history = new NavigationHistory();

        for (var i = 0; i < 150; i++)
        {
            history.Push(Key(i));
        }

        Assert.Equal(NavigationHistory.Capacity, history.Entries.Count);
        Assert.Equal(100, NavigationHistory.Capacity);

        // The oldest go: the first entry left is the 51st pushed, and the current one is the last.
        Assert.Equal(Key(50), history.Entries[0]);
        Assert.Equal(Key(149), history.Entries[^1]);

        var steps = 0;
        while (history.Back() is not null)
        {
            steps++;
        }

        Assert.Equal(NavigationHistory.Capacity - 1, steps);
        Assert.False(history.CanGoBack);
    }

    [Fact]
    public void Revert_ReturnsToTheEntryLastConfirmed()
    {
        var history = new NavigationHistory();
        history.Revert();
        Assert.False(history.CanGoBack);

        history.Push(Key(1));
        history.Push(Key(2));
        history.Push(Key(3));
        history.Back();
        history.Confirm();
        history.Back();
        history.Revert();

        // At the second of three: Back gives the first, Forward the third.
        Assert.Equal(Key(3), history.Forward());
        history.Revert();
        Assert.Equal(Key(1), history.Back());
        Assert.Equal([Key(1), Key(2), Key(3)], history.Entries);
    }

    [Fact]
    public void Empty_CantMove_BackAndForwardReturnNull()
    {
        var history = new NavigationHistory();

        Assert.Empty(history.Entries);
        Assert.False(history.CanGoBack);
        Assert.False(history.CanGoForward);
        Assert.Null(history.Back());
        Assert.Null(history.Forward());
    }

    [Fact]
    public void BackAndForward_MoveThroughTheEntries_OldestFirst()
    {
        var history = new NavigationHistory();
        history.Push(Key(1));
        Assert.False(history.CanGoBack);
        history.Push(Key(2));
        history.Push(Key(3));

        Assert.Equal([Key(1), Key(2), Key(3)], history.Entries);
        Assert.True(history.CanGoBack);
        Assert.False(history.CanGoForward);
        Assert.Null(history.Forward());

        Assert.Equal(Key(2), history.Back());
        Assert.Equal(Key(1), history.Back());
        Assert.Null(history.Back());
        Assert.False(history.CanGoBack);
        Assert.True(history.CanGoForward);

        Assert.Equal(Key(2), history.Forward());
        Assert.Equal(Key(3), history.Forward());
        Assert.False(history.CanGoForward);

        // Moving changes where the user is, not what the history holds.
        Assert.Equal([Key(1), Key(2), Key(3)], history.Entries);
    }

    [Fact]
    public void Push_AfterBack_DropsTheForwardEntries()
    {
        var history = new NavigationHistory();
        history.Push(Key(1));
        history.Push(Key(2));
        history.Push(Key(3));
        history.Back();
        history.Back();

        history.Push(Key(4));

        Assert.Equal([Key(1), Key(4)], history.Entries);
        Assert.False(history.CanGoForward);
        Assert.Equal(Key(1), history.Back());
    }

    [Fact]
    public void Push_TheCurrentPathAgain_IgnoringCase_AddsNothing()
    {
        var history = new NavigationHistory();
        history.Push(Key(1));
        history.Push(Key(2));

        history.Push(_software.Child("KEY002"));

        Assert.Equal([Key(1), Key(2)], history.Entries);

        // Only the current entry counts: an older one is pushed again as a new step.
        history.Push(Key(1));
        Assert.Equal([Key(1), Key(2), Key(1)], history.Entries);
    }
}
