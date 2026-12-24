namespace HiveMind.ViewModels.Commands;

/// <summary>
/// Every M1 command, in the Menus table's order. Later milestones add theirs (UX-02).
/// </summary>
public enum CommandId
{
    /// <summary>File &gt; New tab.</summary>
    NewTab,

    /// <summary>File &gt; Close tab.</summary>
    CloseTab,

    /// <summary>File &gt; Export..., in the format the dialog picks.</summary>
    Export,

    /// <summary>File &gt; Export as &gt; Registry file (.reg)...</summary>
    ExportReg,

    /// <summary>File &gt; Export as &gt; CSV...</summary>
    ExportCsv,

    /// <summary>File &gt; Export as &gt; JSON...</summary>
    ExportJson,

    /// <summary>File &gt; Exit.</summary>
    Exit,

    /// <summary>Edit &gt; Copy path, in the form the abbreviation setting picks.</summary>
    CopyPath,

    /// <summary>Edit &gt; Copy path as &gt; Short path.</summary>
    CopyPathShort,

    /// <summary>Edit &gt; Copy path as &gt; Full path.</summary>
    CopyPathFull,

    /// <summary>Edit &gt; Copy path as &gt; PowerShell path.</summary>
    CopyPathPowerShell,

    /// <summary>Edit &gt; Copy path as &gt; .reg file header.</summary>
    CopyPathRegHeader,

    /// <summary>Edit &gt; Copy path as &gt; Native path.</summary>
    CopyPathNative,

    /// <summary>Edit &gt; Copy path as &gt; reg.exe path.</summary>
    CopyPathRegExe,

    /// <summary>View &gt; Inspector.</summary>
    ToggleInspector,

    /// <summary>View &gt; Status bar.</summary>
    ToggleStatusBar,

    /// <summary>View &gt; Expert mode.</summary>
    ToggleExpertMode,

    /// <summary>View &gt; Columns...</summary>
    Columns,

    /// <summary>View &gt; Font...</summary>
    Font,

    /// <summary>View &gt; Density &gt; Compact.</summary>
    DensityCompact,

    /// <summary>View &gt; Density &gt; Comfortable.</summary>
    DensityComfortable,

    /// <summary>View &gt; Theme &gt; System.</summary>
    ThemeSystem,

    /// <summary>View &gt; Theme &gt; Light.</summary>
    ThemeLight,

    /// <summary>View &gt; Theme &gt; Dark.</summary>
    ThemeDark,

    /// <summary>View &gt; Registry view &gt; 64-bit.</summary>
    View64,

    /// <summary>View &gt; Registry view &gt; 32-bit (WOW6432Node).</summary>
    View32,

    /// <summary>View &gt; Expand all below.</summary>
    ExpandAllBelow,

    /// <summary>View &gt; Refresh.</summary>
    Refresh,

    /// <summary>Go &gt; Back.</summary>
    Back,

    /// <summary>Go &gt; Forward.</summary>
    Forward,

    /// <summary>Go &gt; Parent key.</summary>
    Parent,

    /// <summary>Go &gt; Address bar.</summary>
    AddressBar,

    /// <summary>Go &gt; Command palette...</summary>
    CommandPalette,

    /// <summary>Go &gt; Next tab.</summary>
    NextTab,

    /// <summary>Go &gt; Previous tab.</summary>
    PreviousTab,

    /// <summary>Go &gt; Sources &gt; This PC.</summary>
    SourcesThisPc,

    /// <summary>Favorites &gt; Add to favorites...</summary>
    AddFavorite,

    /// <summary>Favorites &gt; Remove from favorites.</summary>
    RemoveFavorite,

    /// <summary>Favorites &gt; Organize favorites...</summary>
    OrganizeFavorites,

    /// <summary>Favorites &gt; Import regedit favorites...</summary>
    ImportRegeditFavorites,

    /// <summary>Goes to the favorite with hotkey 1 (Ctrl+1).</summary>
    Favorite1,

    /// <summary>Goes to the favorite with hotkey 2 (Ctrl+2).</summary>
    Favorite2,

    /// <summary>Goes to the favorite with hotkey 3 (Ctrl+3).</summary>
    Favorite3,

    /// <summary>Goes to the favorite with hotkey 4 (Ctrl+4).</summary>
    Favorite4,

    /// <summary>Goes to the favorite with hotkey 5 (Ctrl+5).</summary>
    Favorite5,

    /// <summary>Goes to the favorite with hotkey 6 (Ctrl+6).</summary>
    Favorite6,

    /// <summary>Goes to the favorite with hotkey 7 (Ctrl+7).</summary>
    Favorite7,

    /// <summary>Goes to the favorite with hotkey 8 (Ctrl+8).</summary>
    Favorite8,

    /// <summary>Goes to the favorite with hotkey 9 (Ctrl+9).</summary>
    Favorite9,

    /// <summary>Tools &gt; Settings...</summary>
    Settings,

    /// <summary>Help &gt; Keyboard shortcuts.</summary>
    KeyboardShortcuts,

    /// <summary>Help &gt; Show teaching tips again.</summary>
    ShowTipsAgain,

    /// <summary>Help &gt; Help topics.</summary>
    HelpTopics,

    /// <summary>Help &gt; About HiveMind.</summary>
    About,
}
