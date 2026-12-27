using HiveMind.ViewModels.Commands;

namespace HiveMind.ViewModels.Tests;

public sealed class ShortcutListTests
{
    [Fact]
    public void For_ListsEveryCommandWithAGesture_InTableOrder()
    {
        var rows = ShortcutList.For(EnUs.Get);

        Assert.Equal(
            CommandTable.All.Where(command => command.Gesture is not null).Select(command => EnUs.Get(command.LabelKey)),
            rows.Select(row => row.Label));
        Assert.All(rows, row => Assert.NotEmpty(row.Gesture));
    }

    [Fact]
    public void For_PutsBothGesturesInOneRow_AndNamesTheMenu()
    {
        var command = CommandTable.All.First(command => command.AlternateGesture is not null);

        var row = Assert.Single(ShortcutList.For(EnUs.Get), row => row.Label == EnUs.Get(command.LabelKey));

        Assert.Equal(
            EnUs.Get("Shortcuts_TwoGestures")
                .Replace("{0}", command.Gesture!.ToString(), StringComparison.Ordinal)
                .Replace("{1}", command.AlternateGesture!.ToString(), StringComparison.Ordinal),
            row.Gesture);
        Assert.Equal(EnUs.Get(MenuTable.All.Single(menu => menu.Name == command.Menu).LabelKey), row.Menu);
    }
}
