using System.Text.RegularExpressions;
using HiveMind.Testing;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

public sealed partial class CommandTableTests
{
    private const string MenusTable = "design/mockups/README.md";

    // Phase 1 rows of the Menus table that later milestones bring, as "Menu | Item".
    private static readonly string[] _m2Rows =
    [
        "File | Import...",
        "File | Load hive...",
        "File | Unload hive",
        "Edit | Undo staged edit",
        "Edit | Redo staged edit",
        "Edit | New > Key",
        "Edit | New > String value",
        "Edit | New > DWORD (32-bit) value",
        "Edit | New > QWORD (64-bit) value",
        "Edit | New > Binary value",
        "Edit | New > Multi-string value",
        "Edit | New > Expandable string value",
        "Edit | Modify...",
        "Edit | Modify raw...",
        "Edit | Rename",
        "Edit | Delete",
        "Edit | Copy",
        "Edit | Paste",
        "Edit | Permissions...",
        "Edit | Review and apply...",
        "Edit | Discard pending changes...",
        "Go | History",
        "Tools | Drop admin rights",
        "Help | Why was this denied?",
    ];

    private static readonly string[] _m3Rows =
    [
        "Edit | Find...",
        "Edit | Find next",
        "Edit | Search everything...",
    ];

    [Fact] public void NoTwoCommandsShareAGesture() =>
        Assert.DoesNotContain(CommandTable.All.SelectMany(c => new[] { c.Gesture, c.AlternateGesture }).OfType<KeyGesture>()
            .GroupBy(g => g), g => g.Count() > 1);

    [Theory]
    [InlineData("F", KeyModifiers.Ctrl)]
    [InlineData("F3", KeyModifiers.None)]
    [InlineData("K", KeyModifiers.Ctrl)]
    [InlineData("Z", KeyModifiers.Ctrl)]
    [InlineData("Y", KeyModifiers.Ctrl)]
    [InlineData("F2", KeyModifiers.None)]
    [InlineData("Delete", KeyModifiers.None)]
    [InlineData("C", KeyModifiers.Ctrl)]
    [InlineData("V", KeyModifiers.Ctrl)]
    [InlineData("Enter", KeyModifiers.Ctrl | KeyModifiers.Shift)]
    public void LaterMilestoneGestures_AreUnbound(string key, KeyModifiers m) =>
        Assert.Null(CommandTable.FindByGesture(new KeyGesture(key, m)));

    [Fact] public void TooltipFor_Back_IsBackAltLeft() =>
        Assert.Equal("Back (Alt+Left)", CommandTable.TooltipFor(CommandId.Back, EnUs.Get));

    [Fact] public void KeyGesture_DeleteKey_ShowsAsDel()
    {
        Assert.Equal("Del", new KeyGesture("Delete", KeyModifiers.None).ToString());
        Assert.Equal("Num *", new KeyGesture("Multiply", KeyModifiers.None).ToString());
    }

    [Fact] public void KeyGesture_ShowsModifiersAndDigitsAsTheMenusTableDoes()
    {
        Assert.Equal("Ctrl+Shift+P", new KeyGesture("P", KeyModifiers.Ctrl | KeyModifiers.Shift).ToString());
        Assert.Equal("Alt+Left", new KeyGesture("Left", KeyModifiers.Alt).ToString());
        Assert.Equal("Ctrl+1", new KeyGesture("Number1", KeyModifiers.Ctrl).ToString());
        Assert.Equal("F5", new KeyGesture("F5", KeyModifiers.None).ToString());
    }

    [Fact] public void EveryCommandId_IsInTheTableOnce() =>
        Assert.Equal(Enum.GetValues<CommandId>().Order(), CommandTable.All.Select(c => c.Id).Order());

    [Fact] public void Get_ReturnsTheCommandsDefinition() =>
        Assert.All(Enum.GetValues<CommandId>(), id => Assert.Equal(id, CommandTable.Get(id).Id));

    [Fact] public void FindByGesture_FindsTheAlternateGestureToo()
    {
        Assert.Equal(CommandId.AddressBar, CommandTable.FindByGesture(new KeyGesture("L", KeyModifiers.Ctrl))?.Id);
        Assert.Equal(CommandId.AddressBar, CommandTable.FindByGesture(new KeyGesture("D", KeyModifiers.Alt))?.Id);
    }

    // The App binds with Enum.Parse<VirtualKey>(Key) (R127), so a key is a VirtualKey member name.
    [Fact] public void EveryGestureKey_IsAVirtualKeyName() =>
        Assert.All(Gestures(), g => Assert.Matches(VirtualKeyName(), g.Key));

    [Fact] public void EveryLabelAndTooltip_ExistsInEnUsResw()
    {
        Assert.All(CommandTable.All, c =>
        {
            Assert.Equal($"Command_{c.Id}_Label", c.LabelKey);
            Assert.Equal($"Command_{c.Id}_Tooltip", c.TooltipKey);
            Assert.False(string.IsNullOrWhiteSpace(EnUs.Get(c.LabelKey)));
            Assert.False(string.IsNullOrWhiteSpace(EnUs.Get(c.TooltipKey)));
        });

        // And the other way: no command string in the .resw outlives its command.
        var keys = CommandTable.All.SelectMany(c => new[] { c.LabelKey, c.TooltipKey }).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(EnUs.Keys, k => k.StartsWith("Command_", StringComparison.Ordinal) && !keys.Contains(k));
    }

    // ResourceLoader reads a dot in a key as an x:Uid property path, so no key holds one.
    [Fact] public void NoReswKey_HoldsADot() =>
        Assert.DoesNotContain(EnUs.Keys, k => k.Contains('.', StringComparison.Ordinal));

    [Fact] public void EveryTooltip_IsAtMost25Words() =>
        Assert.All(CommandTable.All, c =>
            Assert.True(CommandTable.TooltipFor(c.Id, EnUs.Get).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 25,
                $"{c.TooltipKey} is longer than 25 words."));

    [Fact] public void EveryPhase1MenuRow_IsInTheTableOrListedForALaterMilestone()
    {
        var rows = Phase1MenuRows();
        var later = _m2Rows.Concat(_m3Rows).ToHashSet(StringComparer.Ordinal);

        // Every row the test holds back is still in the Menus table, so the lists can't go stale.
        Assert.Empty(later.Except(rows.Select(r => r.Name), StringComparer.Ordinal));

        Assert.All(rows, row =>
        {
            var command = Match(row);
            if (later.Contains(row.Name))
            {
                Assert.True(command is null, $"'{row.Name}' is held for a later milestone but is in the command table.");
            }
            else
            {
                Assert.True(command is not null, $"'{row.Name}' is neither in the command table nor held for a later milestone.");
            }
        });
    }

    // Menu order is the Menus table's order, and a command's gestures are its row's shortcuts.
    [Fact] public void Commands_FollowTheMenusTablesOrderAndShortcuts()
    {
        var matched = Phase1MenuRows().Select(row => (Row: row, Command: Match(row))).Where(m => m.Command is not null).ToList();

        // Every command has its row, but for the favorite hotkeys past the table's three samples.
        CommandId[] sampleless = [CommandId.Favorite4, CommandId.Favorite5, CommandId.Favorite6,
            CommandId.Favorite7, CommandId.Favorite8, CommandId.Favorite9];
        Assert.Equal(sampleless, CommandTable.All.Select(c => c.Id).Where(id => !matched.Any(m => m.Command!.Id == id)));

        Assert.Equal(
            matched.Select(m => m.Command!.Id),
            CommandTable.All.Select(c => c.Id).Where(id => matched.Any(m => m.Command!.Id == id)));

        Assert.All(matched, m =>
        {
            var shown = new[] { m.Command!.Gesture, m.Command.AlternateGesture }.OfType<KeyGesture>().Select(g => g.ToString());
            Assert.Equal(m.Row.Shortcuts, shown);
        });
    }

    // R89: M1 offers no elevation anywhere.
    [Fact] public void NoCommandOffersElevation()
    {
        string[] forbidden = ["administrator", "elevat", "Drop admin rights"];
        Assert.All(CommandTable.All, c =>
        {
            foreach (var text in new[] { c.Id.ToString(), EnUs.Get(c.LabelKey), EnUs.Get(c.TooltipKey) })
            {
                Assert.DoesNotContain(forbidden, f => text.Contains(f, StringComparison.OrdinalIgnoreCase));
            }
        });
    }

    [Fact] public void Notice_ErrorWithoutDetails_Throws()
    {
        Assert.Throws<ArgumentException>(() => new Notice(NoticeSeverity.Error, "Title", "Message"));
        Assert.Throws<ArgumentException>(() => new Notice(NoticeSeverity.Error, "Title", "Message", Details: " "));
        Assert.Equal("Details", new Notice(NoticeSeverity.Error, "Title", "Message", Details: "Details").Details);
        Assert.Null(new Notice(NoticeSeverity.Warning, "Title", "Message").Details);
    }

    /// <summary>A phase 1 row of the Menus table.</summary>
    /// <param name="Menu">The menu, such as <c>Edit</c>.</param>
    /// <param name="Item">The item, with its submenu, such as <c>Copy path as &gt; .reg file header</c>.</param>
    /// <param name="Shortcuts">The shortcuts, in the order the row gives them.</param>
    private sealed record MenuRow(string Menu, string Item, IReadOnlyList<string> Shortcuts)
    {
        public string Name => $"{Menu} | {Item}";
    }

    private static IEnumerable<KeyGesture> Gestures() =>
        CommandTable.All.SelectMany(c => new[] { c.Gesture, c.AlternateGesture }).OfType<KeyGesture>();

    // The command a row stands for: the one with the row's menu, submenu and en-US label, or for a
    // sample favorite (Services, Ctrl+1) the favorite hotkey command with the row's shortcut.
    private static CommandDefinition? Match(MenuRow row)
    {
        var byLabel = CommandTable.All.SingleOrDefault(c =>
            c.Menu == row.Menu && (c.Submenu is null ? "" : c.Submenu + " > ") + EnUs.Get(c.LabelKey) == row.Item);
        if (byLabel is not null || row.Menu != "Favorites" || row.Shortcuts.Count != 1)
        {
            return byLabel;
        }

        return CommandTable.All.SingleOrDefault(c =>
            c.Id.ToString().StartsWith("Favorite", StringComparison.Ordinal) && c.Gesture?.ToString() == row.Shortcuts[0]);
    }

    private static List<MenuRow> Phase1MenuRows()
    {
        var rows = new List<MenuRow>();
        var inTable = false;
        foreach (var line in RepoFiles.ReadLines(MenusTable))
        {
            if (line.StartsWith("| Menu | Item | Shortcut |", StringComparison.Ordinal))
            {
                inTable = true;
                continue;
            }

            if (!inTable || line.StartsWith("|---", StringComparison.Ordinal))
            {
                continue;
            }

            if (!line.StartsWith('|'))
            {
                break;
            }

            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            if (cells[5] == "1")
            {
                var shortcuts = Shortcut().Matches(cells[3]).Select(m => m.Groups["key"].Value).ToList();
                rows.Add(new MenuRow(cells[1], cells[2].Replace(@"\\", @"\", StringComparison.Ordinal), shortcuts));
            }
        }

        Assert.NotEmpty(rows);
        return rows;
    }

    [GeneratedRegex("`(?<key>[^`]+)`")]
    private static partial Regex Shortcut();

    [GeneratedRegex("^([A-Z]|Number[0-9]|F([1-9]|1[0-9]|2[0-4])|Left|Right|Up|Down|Tab|Enter|Delete|Multiply)$")]
    private static partial Regex VirtualKeyName();
}
