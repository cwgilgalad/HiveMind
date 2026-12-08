# HiveMind Phase 1 M1 (Read-Only Browsing) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build M1 of Phase 1: a WinUI 3 window that browses the live registry read-only (tree, value
list, address bar, tabs, favorites, key details, exports, settings), journals what spec 7.10 always
logs, and meets the spec 12.1 budgets for cold start, navigation, expanding 10,000 subkeys and
memory, on x64 and ARM64, without writing the registry or elevating.

**Architecture:** Core gains the registry model, path parsing and formatting, value decoding, the
`IRegistrySource` contract, the data root, the per-user journal, the JSON stores and the exporters,
all platform-neutral. Interop gains `LiveSource` over CsWin32 Reg* calls and hand-written Nt* calls,
the install-folder audit and elevation status. A new `HiveMind.ViewModels` project holds every
screen's logic and is tested on Linux and Windows against a fake source; `HiveMind.App` only binds
views to it and supplies platform services.

**Tech Stack:** C# / .NET 10; WinUI 3 (Windows App SDK WinUI 2.7.0, unpackaged, self-contained,
ReadyToRun); CsWin32 0.3.371; CommunityToolkit.Mvvm; System.Text.Json source generation; xUnit v3;
FlaUI.UIA3 5.0.0; Axe.Windows; BenchmarkDotNet 0.15.8.

**Spec:** `docs/superpowers/specs/2026-11-24-hivemind-design.md` (sections 6.1 to 6.11, 7.2, 7.3,
7.9, 7.10, 8.4, 10 Phase 1, 12.1, 12.2). This plan implements the M1 part of
`docs/superpowers/plans/2026-12-01-phase-1-overview.md`; the overview's cross-milestone names are
used here with the same spelling. Also read the feature audit's regedit parity list
(`docs/superpowers/specs/2026-11-24-hivemind-feature-audit.md`, section 1), the decision log
(`docs/superpowers/decisions/`) and the threat model (`docs/security/threat-model.md`).

**Features (30):** NAV-01, NAV-02, NAV-03, NAV-04, NAV-05, NAV-06, NAV-07, NAV-08, NAV-09, NAV-11,
NAV-13, VIEW-01, VIEW-02, VIEW-03, VIEW-04, VIEW-05, VIEW-06, VIEW-08, SEC-06, PRIV-05, IO-01, IO-02,
ENT-01, UX-01, UX-02, UX-03, UX-04, UX-06, UX-09, UX-11.

## Global Constraints

The overview's Global Constraints apply in full. Restated here, with M1's own lines added.

**Platform**
- .NET 10; `global.json` pins SDK `10.0.100` with `rollForward` `latestFeature`. Windows 10 1809+
  (`TargetPlatformMinVersion` `10.0.17763.0`), Windows 11, Server 2019/2022/2025 with Desktop
  Experience; x64 and ARM64.
- Warnings are errors. Central package management with lock files; restore runs `--locked-mode`.
  New packages are added at their latest stable version and must pass the license gate (MIT,
  Apache-2.0, BSD-2/3-Clause, ISC, Zlib; MS-PL only by reviewed override; no GPL family).
- M1 adds two packages, both MIT: `CommunityToolkit.Mvvm` (ViewModels) and `Axe.Windows`
  (UI tests only). Nothing else is added without a logged decision.

**Security rules (spec 8.1, 8.2)**
- Product code (`src/`) never uses `Microsoft.Win32.Registry` or `RegistryKey` (RS0030). Registry
  access goes through `IRegistrySource` and, in Interop, through CsWin32 Reg* declarations or the
  hand-written Nt* declarations of spec 7.3. Test projects may use `RegistryKey` on `TempHive`.
- No token borrowing, impersonation, injection or dynamic loading (HM0001, RS0030). No `reg.exe`,
  `regedit.exe`, `cmd.exe`, PowerShell or other LOLBins. `Process.Start` needs a reviewed exception;
  M1 needs none (URIs open through `Windows.System.Launcher`).
- No telemetry, and no network call the user didn't ask for.
- HiveMind keeps its own state out of the registry (UX-11): settings, favorites, session state and
  notifications live in files under the data root, never in HKCU.
- SAM and SECURITY are locked (SEC-06): shown with a lock, never read, and excluded from search,
  the index, exports and every other bulk feature.
- **M1 never writes the registry.** `LiveSource` opens every key with `KEY_READ` plus the tab's
  `KEY_WOW64_*` flag. Interop declares no Reg* or Nt* write API in M1 (Task 5's policy test).
- **M1 offers no elevation anywhere** (R89). Nothing starts the broker.

**Registry access (spec 7.3)**
- No MAX_PATH assumptions. Key names up to 255 characters, value names up to 16,383, data any size.
  NUL-named keys and values are first-class: shown with U+2400 in place of each NUL and reached
  through `NtOpenKeyEx`.
- 32/64-bit view per tab with `KEY_WOW64_64KEY` / `KEY_WOW64_32KEY`. The UI thread never calls the
  registry.

**Crypto, audit and privacy (spec 7.9, 7.10)**
- .NET built-in crypto only (Phase 0's `MasterKeyStore`, `KeyDerivation`, `RecordCipher`,
  `JournalWriter`).
- Always journaled: RegistryWrite, Privilege, DataMovement, Boundary, Configuration. Navigation and
  Search only in Verbose audit, which is off by default. Clipboard value copies record the path
  only. Diagnostic logs never contain value data.

**UI (spec 6)**
- Menus File, Edit, View, Go, Favorites, Tools, Help (R71), with the items of the "Menus" table in
  `design/mockups/README.md` that M1 ships (Task 9 lists them). Later milestones' items don't
  appear, and nothing shows a phase label.
- InfoBars instead of modal error dialogs; every error has "Copy details"; background completions
  show in-app toasts. Tooltips follow WCAG 2.2 SC 1.4.13 and stay within about 25 words.
- Strings in `.resw` from day one; UIA names and patterns on every custom control; Compact density
  and Simple mode by default.

**Releases and public files**
- The first release is a pre-release prepared after M1 reaches `main` (R145, amending R75). It
  ships unsigned (R89), and an unsigned build never elevates.
- Tests, fixtures, golden files and results carry no personal names, personal paths, machine
  names or email addresses other than `hivemindregedit@protonmail.com`.

**Performance (spec 12.1) measured in M1**

| Scenario | Budget |
|---|---|
| Cold start to interactive | 1.5 s (ReadyToRun) |
| Navigate to an existing key | 50 ms |
| Expand a key with 10,000 subkeys | first rows 150 ms, complete 500 ms, UI never blocks |
| Memory | 300 MB working set in typical use |

**Workflow**
- Branch `phase-1/m1-read-only-browsing`, cut from the planning branch's last commit, which holds
  everything on `main` plus the owner's answers (R117).
- Before every push: `dotnet build HiveMind.slnx -c Release` with zero warnings and
  `dotnet test HiveMind.slnx -c Release --no-build --filter "FullyQualifiedName!~UITests"` (R4).
  UI tests run against a publish folder named by `HIVEMIND_PUBLISH_DIR`. UI tests, the
  pseudo-localized run and the Defender gate run only in CI after the push: the implementer never
  publishes and launches `HiveMind.exe` locally (R123).
- Windows-only tests start with `Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only")`
  and their projects declare `[assembly: SupportedOSPlatform("windows10.0.17763")]`. Core.Tests
  runs on Linux and gets no assembly-level attribute: its Windows-only tests carry
  `[SupportedOSPlatform("windows")]` on the method (R127).
- Tests that touch a registry use `TempHive` app hives (`tests/HiveMind.TestKit`). Read-only checks
  against live hives happen only in the UI tests and the benchmarks.
- Decisions taken while executing go to the Phase 1 decision log
  (`docs/superpowers/decisions/2026-12-01-phase-1-decisions.md`, R118 onward) with decision, why
  and cost if wrong; risks are cited by OR number.

## Review Focus

The five input classes or failure modes the spec implies but no feature test below would naturally
exercise, most likely first. Each has its pinning test in the owning task.

1. **Indirect strings that point off the machine.** A value such as
   `@\\server\share\evil.dll,-1` or `@%TEMP%\x.dll,-1` in a key someone browses. Resolving it would
   make Windows contact the server over SMB (leaking the user's NTLM hash) or read an unexpected
   file. Expected: only absolute paths on a local fixed volume are resolved; everything else is
   shown raw with the note "Not resolved". Task 3
   (`Decode_IndirectString_ResolverRefuses_ShowsRawText`) and Task 5
   (`Resolve_UncOrRelativePath_ReturnsNull`, `IsAllowedResourcePath_RefusesNetworkAndRelative`).
2. **Names regedit can't carry.** Embedded NULs, 255-character key names, 16,383-character value
   names, leading or trailing spaces, and names that look like paths (`a/b`, `..`). Expected:
   shown with U+2400, never trimmed; formats that can't express them (`.reg` header, `reg.exe`) are
   disabled with a reason, and so is copying a NUL-named path in any format (R133); exports skip
   and list them instead of silently writing a different name. Task 2
   (`CanFormat_NameWithNul_FalseForRegHeaderAndRegExe`) and Task 8
   (`Export_NulNamedValue_IsSkippedAndReported`).
3. **Keys that change under the walk.** A key deleted, re-permissioned or unloaded between the
   listing and the open, during expand, Expand all, export or a watch. Expected: the row gets the
   lock badge or disappears on refresh, an export finishes and lists what it skipped, and nothing
   throws to the UI. Task 10 (`RealizeRow_ChildDeletedAfterListing_RowIsRemoved`,
   `RealizeRow_ChildDeniedAfterListing_RowShowsLock`) and Task 8
   (`Export_SubkeyDeniedMidWalk_ContinuesAndReportsIt`).
4. **Malformed or huge value data.** A REG_DWORD of 3 or 5 bytes, an odd-length REG_SZ, a REG_SZ
   without its terminator, a REG_MULTI_SZ without the final empty string, an unknown type code, and
   a 100 MB value. Expected: only a wrong-length number or an odd-length string falls back to hex
   with a "Malformed" note, and an unknown type code shows hex with no note (R128); a REG_SZ without
   its terminator shows its text with the note "Not NUL-terminated", and a REG_MULTI_SZ without the
   final empty string shows its strings with the note "Missing the final empty string" (R119). The
   list reads at most 65,536 bytes per value, and nothing throws. Task 3
   (`Decode_MalformedData_ShowsHexAndNote`, `String_WithoutTerminator_ShownWithNote`,
   `MultiString_WithoutFinalEmptyString_ShownWithNote`) and Task 5
   (`ReadValues_HugeValue_ReadsOnlyThePreview`). An empty string value has no note, and a
   REG_EXPAND_SZ whose expansion would pass 32,768 characters shows none (R129).
5. **HiveMind's own files damaged.** A torn journal record after a crash, a truncated or hand-edited
   `settings.json`, `favorites.json` or `session.json`, and a portable folder that is read-only.
   Expected: the journal keeps recording in a new segment chained to the last good hash, a bad
   JSON file is kept as `<name>.corrupt-<UTC timestamp>` and replaced by defaults, and the user gets
   one InfoBar for each. Task 6 (`Open_TornLastRecord_StartsNewSegmentChainedToLastGoodHash`) and
   Task 7 (`Load_CorruptFile_KeepsCopyAndReturnsDefaults`).

---

## File Structure

New projects:
- `src/HiveMind.ViewModels/HiveMind.ViewModels.csproj` (net10.0; references Core; package
  CommunityToolkit.Mvvm). It must not reference Interop, the Windows App SDK or WinRT.
- `tests/HiveMind.ViewModels.Tests/HiveMind.ViewModels.Tests.csproj` (net10.0, Exe; runs on Linux).

Where the work lands (each task's Files block lists the files and is the authority):

| Area | Folder | Tasks |
|---|---|---|
| Paths, names, values, the source contract | `src/HiveMind.Core/Registry/` | 1 to 4 |
| Data root, user journal, JSON stores | `src/HiveMind.Core/Storage/`, `Audit/`; `Journal/JournalWriter.cs` gets a stream seam | 6, 7 |
| Exporters and golden files | `src/HiveMind.Core/Export/`, `tests/HiveMind.Core.Tests/Export/Golden/` | 8 |
| Live registry, watching, indirect strings, key security | `src/HiveMind.Interop/Registry/`, `NativeMethods.txt` | 5 |
| Install-folder audit, elevation status, volumes, file dialogs | `src/HiveMind.Interop/Platform/` | 15, 17 |
| File-system notes (pure) | `src/HiveMind.Core/Platform/FileSystemProblems.cs` | 15 |
| Screen logic | `src/HiveMind.ViewModels/` (Services, Commands, Shell, Tree, Values, Address, Details, Favorites, Palette, Export, Settings, Help) | 9 to 16, 18 |
| Views, composition, automation peers, strings | `src/HiveMind.App/` (Composition, Views, Automation, Strings/en-US) | 9, 17, 18 |
| Shared test helpers | `tests/HiveMind.Testing/` (fake source, recording audit sink); `tests/HiveMind.TestKit/` (NUL names, junctions) | 4, 5, 7, 15 |
| UI tests | `tests/HiveMind.App.UITests/` | 17 to 20 |
| Policy tests | `tests/HiveMind.Policy.Tests/M1PolicyTests.cs`, `ResourcePolicyTests.cs` | 5, 9, 19 |
| Benchmarks | `benchmarks/HiveMind.Benchmarks/` | 21 |
| Build, packaging, Defender scenario | `eng/Publish-HiveMind.ps1`, `New-PseudoLocalization.ps1`, `New-PortableZip.ps1`, `release-gate/scenarios/03-browse-and-export.ps1` | 19, 20 |
| CI | `.github/workflows/ci.yml` | 9, 19, 20, 21 |
| Documentation | `docs/user-guide.md` (ships in the app, R114), `development.md`, `benchmarks/phase-1-m1.md`, `security/threat-model.md`, the Phase 1 decision log | 18, 20, 22 |

Task order: 1 to 22 in sequence. Tasks 1 to 8 are Core and Interop; 9 to 16 ViewModels; 17 to 20
the App, its tests and packaging; 21 and 22 measurement and handoff.

---

### Task 1: Registry paths and names

**Features:** groundwork for NAV-01, NAV-03, NAV-04, NAV-07.

**Files:**
- Create: `src/HiveMind.Core/Registry/RootKey.cs`, `RegistryBitness.cs`, `RegistryPath.cs`,
  `RegistryNames.cs`
- Test: `tests/HiveMind.Core.Tests/Registry/RegistryPathTests.cs`,
  `tests/HiveMind.Core.Tests/Registry/RegistryNamesTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces:
  - `public enum RootKey { ClassesRoot, CurrentUser, LocalMachine, Users, CurrentConfig }`
  - `public enum RegistryBitness { Bits64, Bits32 }`
  - `public sealed class RegistryPath : IEquatable<RegistryPath>` with
    `RootKey Root`, `IReadOnlyList<string> Segments`, `RegistryPath? Parent`, `string Leaf`
    (the root's full name for a root, else the last segment), `bool IsRoot`, `int Depth`,
    `static RegistryPath ForRoot(RootKey root)`, `RegistryPath Child(string name)`,
    `static RegistryPath Create(RootKey root, IEnumerable<string> segments)`,
    `bool IsSameOrDescendantOf(RegistryPath other)`, `string ToString()` (full form,
    `HKEY_LOCAL_MACHINE\SOFTWARE`). Equality and `GetHashCode` are ordinal-ignore-case per segment
    (`StringComparer.OrdinalIgnoreCase`).
  - `public static class RegistryNames` with `const int MaxKeyNameLength = 255`,
    `const int MaxValueNameLength = 16_383`, `const char NulSymbol = '\u2400'`,
    `string ForDisplay(string name)`, `string RootFullName(RootKey)`, `string RootShortName(RootKey)`,
    `bool IsValidKeyName(string name, out string? reason)`.

- [x] **Step 1: Write the failing tests**

```csharp
[Fact] public void Child_ThenParent_RoundTrips()
{
    var p = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Microsoft");
    Assert.Equal("Microsoft", p.Leaf);
    Assert.Equal(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE"), p.Parent);
    Assert.Equal(2, p.Depth);
    Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", p.ToString());
}
[Fact] public void Equality_IgnoresCase_AndHashMatches()
{
    var a = RegistryPath.ForRoot(RootKey.LocalMachine).Child("Software");
    var b = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE");
    Assert.Equal(a, b);
    Assert.Equal(a.GetHashCode(), b.GetHashCode());
}
[Fact] public void Root_IsRoot_HasNoParent_LeafIsFullName()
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
[Fact] public void Child_256Characters_Throws_255Accepted()
{
    var root = RegistryPath.ForRoot(RootKey.LocalMachine);
    Assert.Equal(255, root.Child(new string('k', 255)).Leaf.Length);
    Assert.Throws<ArgumentException>(() => root.Child(new string('k', 256)));
}
[Fact] public void Child_NameWithNulOrSpaces_IsKeptExactly()
{
    var p = RegistryPath.ForRoot(RootKey.LocalMachine).Child(" a\0b ");
    Assert.Equal(" a\0b ", p.Leaf);
}
[Fact] public void IsSameOrDescendantOf_SegmentBoundary()
{
    var sam = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SAM");
    Assert.True(sam.Child("SAM").IsSameOrDescendantOf(sam));
    Assert.False(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SAMPLE").IsSameOrDescendantOf(sam));
}
[Fact] public void ForDisplay_ReplacesEachNulWithU2400() =>
    Assert.Equal("a\u2400\u2400b", RegistryNames.ForDisplay("a\0\0b"));
[Fact] public void RootNames() 
{
    Assert.Equal("HKLM", RegistryNames.RootShortName(RootKey.LocalMachine));
    Assert.Equal("HKCC", RegistryNames.RootShortName(RootKey.CurrentConfig));
    Assert.Equal("HKEY_CLASSES_ROOT", RegistryNames.RootFullName(RootKey.ClassesRoot));
}
```

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~Registry"`
Expected: build error, `RegistryPath` is not defined.

- [x] **Step 3: Implement the four files**

`RegistryPath` is immutable, stores its segments in an array, and validates each new segment with
`RegistryNames.IsValidKeyName` (non-empty, no backslash, at most 255 UTF-16 code units; a NUL is
allowed). `ForDisplay` only replaces `'\0'` with U+2400 and changes nothing else.

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~Registry"`
Expected: PASS.

- [x] **Step 5: Commit**

```bash
git add src/HiveMind.Core/Registry tests/HiveMind.Core.Tests/Registry
git commit -m "feat(core): add registry paths, roots and display names"
```

---

### Task 2: Path parsing and formatting

**Features:** NAV-04 (paste-anything), NAV-07 (copy path as).

**Files:**
- Create: `src/HiveMind.Core/Registry/PathSyntax.cs`, `PathParseResult.cs`, `PathParser.cs`,
  `PathFormat.cs`, `PathFormatter.cs`
- Test: `tests/HiveMind.Core.Tests/Registry/PathParserTests.cs`,
  `tests/HiveMind.Core.Tests/Registry/PathFormatterTests.cs`

**Interfaces:**
- Consumes: Task 1's `RegistryPath`, `RootKey`, `RegistryNames`.
- Produces:
  - `public enum PathSyntax { Abbreviated, Full, RegeditAddress, PowerShellDrive,
    PowerShellProvider, Native, RegHeader, RegExeCommand, PowerShellCommand }`
  - `public sealed record PathParseResult(RegistryPath Key, string? ValueName, PathSyntax Syntax)`;
    `ValueName` is `""` for the default value and null when no value was named.
  - `public static class PathParser { public static PathParseResult? Parse(string text,
    string? currentUserSid = null); }` returns null for text that is not a registry path.
  - `public enum PathFormat { Abbreviated, Full, PowerShell, Native, RegHeader, RegExe }`
  - `public static class PathFormatter { public static string Format(RegistryPath path,
    PathFormat format, string? currentUserSid = null); public static bool CanFormat(RegistryPath
    path, PathFormat format, string? currentUserSid = null); public static string?
    CannotFormatReason(RegistryPath path, PathFormat format, string? currentUserSid = null); }`
    `Format` throws `ArgumentException` when `CanFormat` is false.

- [x] **Step 1: Write the failing parser tests**

```csharp
const string Sid = "S-1-5-21-1000-1000-1000-1001";
[Theory]
[InlineData(@"HKLM\SOFTWARE\Microsoft", PathSyntax.Abbreviated)]
[InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.Full)]
[InlineData(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.RegeditAddress)]
[InlineData(@"HKLM:\SOFTWARE\Microsoft", PathSyntax.PowerShellDrive)]
[InlineData(@"Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.PowerShellProvider)]
[InlineData(@"Microsoft.PowerShell.Core\Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.PowerShellProvider)]
[InlineData(@"\REGISTRY\MACHINE\SOFTWARE\Microsoft", PathSyntax.Native)]
[InlineData(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft]", PathSyntax.RegHeader)]
[InlineData(@"[-HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft]", PathSyntax.RegHeader)]
[InlineData(@"  ""hklm\software\microsoft\""  ", PathSyntax.Abbreviated)]
[InlineData(@"HKLM\\SOFTWARE\\Microsoft", PathSyntax.Abbreviated)]
public void Parse_EverySyntax_SameKey(string text, PathSyntax syntax)
{
    var r = PathParser.Parse(text)!;
    Assert.Equal(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Microsoft"), r.Key);
    Assert.Equal(syntax, r.Syntax);
    Assert.Null(r.ValueName);
}
[Theory]
[InlineData(@"reg add ""HKLM\SOFTWARE\Contoso"" /v Start /t REG_DWORD /d 3 /f", "Start")]
[InlineData(@"reg query HKLM\SOFTWARE\Contoso /ve", "")]
[InlineData(@"REG.EXE delete ""HKLM\SOFTWARE\Contoso"" /v ""Two Words"" /f", "Two Words")]
public void Parse_RegExeLine_KeyAndValue(string text, string value)
{
    var r = PathParser.Parse(text)!;
    Assert.Equal(PathSyntax.RegExeCommand, r.Syntax);
    Assert.Equal("Contoso", r.Key.Leaf);
    Assert.Equal(value, r.ValueName);
}
[Theory]
[InlineData(@"Set-ItemProperty -Path 'HKLM:\SOFTWARE\Contoso' -Name Start -Value 3", "Start")]
[InlineData(@"Get-ItemProperty -LiteralPath ""Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Contoso""", null)]
[InlineData(@"New-Item HKLM:\SOFTWARE\Contoso -Force", null)]
public void Parse_PowerShellLine(string text, string? value)
{
    var r = PathParser.Parse(text)!;
    Assert.Equal(PathSyntax.PowerShellCommand, r.Syntax);
    Assert.Equal("Contoso", r.Key.Leaf);
    Assert.Equal(value, r.ValueName);
}
[Fact] public void Parse_NativeUserPath_MapsCurrentUserSidToHkcu()
{
    Assert.Equal(RootKey.CurrentUser, PathParser.Parse($@"\REGISTRY\USER\{Sid}\Software", Sid)!.Key.Root);
    Assert.Equal(RootKey.Users, PathParser.Parse($@"\REGISTRY\USER\{Sid}\Software")!.Key.Root);
}
[Theory]
[InlineData(@"HKEY_CLASSES_ROOT", RootKey.ClassesRoot)]
[InlineData(@"HKCR\.txt", RootKey.ClassesRoot)]
[InlineData(@"HKU\.DEFAULT", RootKey.Users)]
[InlineData(@"HKCC\Software", RootKey.CurrentConfig)]
public void Parse_Roots(string text, RootKey root) => Assert.Equal(root, PathParser.Parse(text)!.Key.Root);
[Theory]
[InlineData("")]
[InlineData("hello world")]
[InlineData(@"C:\Windows\System32")]
[InlineData(@"HKXX\Software")]
public void Parse_NotARegistryPath_ReturnsNull(string text) => Assert.Null(PathParser.Parse(text));
[Fact] public void Parse_SegmentOver255_ReturnsNull() =>
    Assert.Null(PathParser.Parse(@"HKLM\" + new string('x', 256)));
[Fact] public void Parse_Over64KiBOfText_ReturnsNullWithoutScanning() =>
    Assert.Null(PathParser.Parse(@"HKLM\" + new string('x', 70_000)));
```

- [x] **Step 2: Write the failing formatter tests**

```csharp
static readonly RegistryPath Contoso = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Contoso");
[Theory]
[InlineData(PathFormat.Abbreviated, @"HKLM\SOFTWARE\Contoso")]
[InlineData(PathFormat.Full, @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso")]
[InlineData(PathFormat.PowerShell, @"HKLM:\SOFTWARE\Contoso")]
[InlineData(PathFormat.Native, @"\REGISTRY\MACHINE\SOFTWARE\Contoso")]
[InlineData(PathFormat.RegHeader, @"[HKEY_LOCAL_MACHINE\SOFTWARE\Contoso]")]
[InlineData(PathFormat.RegExe, @"""HKLM\SOFTWARE\Contoso""")]
public void Format_EachFormat(PathFormat format, string expected) =>
    Assert.Equal(expected, PathFormatter.Format(Contoso, format));
[Fact] public void Format_PowerShell_UsesProviderPathForRootsWithoutADrive() =>
    Assert.Equal(@"Registry::HKEY_USERS\.DEFAULT",
        PathFormatter.Format(RegistryPath.ForRoot(RootKey.Users).Child(".DEFAULT"), PathFormat.PowerShell));
[Fact] public void Native_Hkcu_NeedsTheSid()
{
    var p = RegistryPath.ForRoot(RootKey.CurrentUser).Child("Software");
    Assert.False(PathFormatter.CanFormat(p, PathFormat.Native));
    Assert.Equal(@"\REGISTRY\USER\" + Sid + @"\Software", PathFormatter.Format(p, PathFormat.Native, Sid));
}
[Fact] public void Native_Hkcr_IsNotOffered()
{
    var p = RegistryPath.ForRoot(RootKey.ClassesRoot).Child(".txt");
    Assert.False(PathFormatter.CanFormat(p, PathFormat.Native, Sid));
    Assert.Contains("merges", PathFormatter.CannotFormatReason(p, PathFormat.Native, Sid));
}
[Fact] public void Native_Hkcc_MapsToTheHardwareProfile() =>
    Assert.Equal(@"\REGISTRY\MACHINE\SYSTEM\CurrentControlSet\Hardware Profiles\Current\Software",
        PathFormatter.Format(RegistryPath.ForRoot(RootKey.CurrentConfig).Child("Software"), PathFormat.Native));
[Fact] public void CanFormat_NameWithNul_FalseForRegHeaderAndRegExe()
{
    var p = Contoso.Child("a\0b");
    Assert.False(PathFormatter.CanFormat(p, PathFormat.RegHeader));
    Assert.False(PathFormatter.CanFormat(p, PathFormat.RegExe));
    Assert.True(PathFormatter.CanFormat(p, PathFormat.Native));
}
[Theory]
[InlineData(PathFormat.Abbreviated)] [InlineData(PathFormat.Full)] [InlineData(PathFormat.PowerShell)]
[InlineData(PathFormat.Native)] [InlineData(PathFormat.RegHeader)] [InlineData(PathFormat.RegExe)]
public void FormatThenParse_RoundTrips(PathFormat format) =>
    Assert.Equal(Contoso, PathParser.Parse(PathFormatter.Format(Contoso, format, Sid), Sid)!.Key);
```

- [x] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~PathParser|FullyQualifiedName~PathFormatter"`
Expected: build error, `PathParser` is not defined.

- [x] **Step 4: Implement the parser and the formatter**

The parser trims whitespace and one pair of surrounding quotes, refuses input over 65,536
characters, recognises a command line by its first token (`reg`, `reg.exe`, any case; a PowerShell
verb-noun with `-Path`, `-LiteralPath` or a first positional argument), then strips the prefix
(`Computer\`, `Registry::`, `Microsoft.PowerShell.Core\Registry::`, the drive's `:`, `[` / `[-`
and `]`) and splits on runs of backslashes, so doubled separators collapse. Native paths map
`\REGISTRY\MACHINE` to HKLM, `\REGISTRY\USER\<currentUserSid>` to HKCU and other
`\REGISTRY\USER` paths to HKU. Each segment is checked with `RegistryNames.IsValidKeyName`. The
formatter quotes `reg.exe` paths always; HKCR has no native form ("HKCR merges HKLM\SOFTWARE\Classes
and the user's classes, so it has no single native path"); PowerShell drives exist only for HKLM
and HKCU.

- [x] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~PathParser|FullyQualifiedName~PathFormatter"`
Expected: PASS.

- [x] **Step 6: Commit**

```bash
git add src/HiveMind.Core/Registry tests/HiveMind.Core.Tests/Registry
git commit -m "feat(core): parse and format registry paths in every common syntax"
```

---

### Task 3: Value model and decoding

**Features:** VIEW-03 (MUI strings, expanded variables, decimal and hex, `REG_MULTI_SZ` preview).

**Files:**
- Create: `src/HiveMind.Core/Registry/RegValueType.cs`, `ValueEntry.cs`, `DecodedValue.cs`,
  `ValueNoteKind.cs`, `ValueDecoder.cs`, `IIndirectStringResolver.cs`
- Test: `tests/HiveMind.Core.Tests/Registry/ValueDecoderTests.cs`

**Interfaces:**
- Consumes: nothing beyond Task 1.
- Produces:
  - `public readonly record struct RegValueType(uint Code)` with static readonly fields `None` (0),
    `Sz` (1), `ExpandSz` (2), `Binary` (3), `DWord` (4), `DWordBigEndian` (5), `Link` (6),
    `MultiSz` (7), `ResourceList` (8), `FullResourceDescriptor` (9),
    `ResourceRequirementsList` (10), `QWord` (11); `string Name` (`REG_SZ`, `REG_EXPAND_SZ`,
    `REG_BINARY`, `REG_DWORD`, `REG_DWORD_BIG_ENDIAN`, `REG_LINK`, `REG_MULTI_SZ`,
    `REG_RESOURCE_LIST`, `REG_FULL_RESOURCE_DESCRIPTOR`, `REG_RESOURCE_REQUIREMENTS_LIST`,
    `REG_QWORD`, `REG_NONE`; any other code `REG_0x{Code:X8}`); `bool IsKnown`.
  - `public sealed record ValueEntry(string Name, RegValueType Type, long DataLength,
    ReadOnlyMemory<byte> Preview)` with `public const int PreviewLimit = 65_536`,
    `bool IsDefault` (name is empty), `bool IsTruncated` (`DataLength > Preview.Length`).
  - `public enum ValueNoteKind { None, Malformed, Truncated, NotResolved, NotNulTerminated,
    MissingFinalEmptyString }` (R128).
  - `public sealed record DecodedValue(string Data, string? Decoded, string? Note, bool IsMalformed,
    IReadOnlyList<string>? Items = null, ValueNoteKind NoteKind = ValueNoteKind.None)`.
  - `public interface IIndirectStringResolver { string? Resolve(string indirectString); }`
    (null means "not resolved").
  - `public static class ValueDecoder` with `const string DefaultValueName = "(Default)"`,
    `const string ValueNotSet = "(value not set)"`, `const string NotResolvedNote = "Not resolved"`,
    `static DecodedValue Decode(ValueEntry value, IIndirectStringResolver? resolver)`.

- [x] **Step 1: Write the failing tests**

```csharp
static ValueEntry V(RegValueType t, byte[] d, string name = "v", long? length = null) =>
    new(name, t, length ?? d.Length, d);
static byte[] Sz(string s) => Encoding.Unicode.GetBytes(s + "\0");

[Fact] public void DWord_ShowsHexAndDecimal() =>
    Assert.Equal("0x00000003 (3)", ValueDecoder.Decode(V(RegValueType.DWord, [3, 0, 0, 0]), null).Data);
[Fact] public void DWordBigEndian_ReadsBigEndian() =>
    Assert.Equal("0x00000003 (3)", ValueDecoder.Decode(V(RegValueType.DWordBigEndian, [0, 0, 0, 3]), null).Data);
[Fact] public void QWord_ShowsHexAndDecimal() =>
    Assert.Equal("0x0000000000000003 (3)",
        ValueDecoder.Decode(V(RegValueType.QWord, [3, 0, 0, 0, 0, 0, 0, 0]), null).Data);
[Fact] public void DWord_MaxValue_IsUnsigned() =>
    Assert.Equal("0xffffffff (4294967295)", ValueDecoder.Decode(V(RegValueType.DWord, [255, 255, 255, 255]), null).Data);
[Fact] public void Binary_IsLowercaseHexBytes() =>
    Assert.Equal("01 ab ff", ValueDecoder.Decode(V(RegValueType.Binary, [0x01, 0xAB, 0xFF]), null).Data);
[Fact] public void String_DropsTheTerminator() =>
    Assert.Equal("hello", ValueDecoder.Decode(V(RegValueType.Sz, Sz("hello")), null).Data);
[Fact] public void ExpandString_DecodedColumnIsExpanded()
{
    Environment.SetEnvironmentVariable("HIVEMIND_TEST_EXPAND", "expanded");
    var d = ValueDecoder.Decode(V(RegValueType.ExpandSz, Sz("%HIVEMIND_TEST_EXPAND%\\x")), null);
    Assert.Equal("%HIVEMIND_TEST_EXPAND%\\x", d.Data);
    Assert.Equal("expanded\\x", d.Decoded);
}
[Fact] public void MultiString_ItemsAndPreview()
{
    var d = ValueDecoder.Decode(V(RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b c\0\0")), null);
    Assert.Equal(["a", "b c"], d.Items);
    Assert.Equal("a b c", d.Data);
    Assert.Equal("2 items: a | b c", d.Decoded);
}
[Fact] public void IndirectString_ResolvedIntoDecoded()
{
    var d = ValueDecoder.Decode(V(RegValueType.Sz, Sz("@shell32.dll,-21769")), new StubResolver("Desktop"));
    Assert.Equal("@shell32.dll,-21769", d.Data);
    Assert.Equal("Desktop", d.Decoded);
}
[Fact] public void Decode_IndirectString_ResolverRefuses_ShowsRawText()
{
    var d = ValueDecoder.Decode(V(RegValueType.Sz, Sz(@"@\\server\share\x.dll,-1")), new StubResolver(null));
    Assert.Equal(@"@\\server\share\x.dll,-1", d.Data);
    Assert.Null(d.Decoded);
    Assert.Equal(ValueDecoder.NotResolvedNote, d.Note);
}
[Fact] public void Link_DecodesTheTargetPath() =>
    Assert.Equal(@"\REGISTRY\MACHINE\SYSTEM\ControlSet001",
        ValueDecoder.Decode(V(RegValueType.Link, Encoding.Unicode.GetBytes(@"\REGISTRY\MACHINE\SYSTEM\ControlSet001")), null).Decoded);
[Theory]
[InlineData(4u, new byte[] { 1, 2, 3 }, "Malformed: REG_DWORD with 3 bytes")]
[InlineData(4u, new byte[] { 1, 2, 3, 4, 5 }, "Malformed: REG_DWORD with 5 bytes")]
[InlineData(11u, new byte[] { 1, 2, 3, 4 }, "Malformed: REG_QWORD with 4 bytes")]
[InlineData(1u, new byte[] { 0x41, 0, 0x42 }, "Malformed: REG_SZ with an odd byte count")]
public void Decode_MalformedData_ShowsHexAndNote(uint code, byte[] data, string note)
{
    var d = ValueDecoder.Decode(V(new RegValueType(code), data), null);
    Assert.True(d.IsMalformed);
    Assert.Equal(note, d.Note);
    Assert.Equal(string.Join(' ', data.Select(b => b.ToString("x2"))), d.Data);
}
[Fact] public void String_WithoutTerminator_ShownWithNote()
{
    var d = ValueDecoder.Decode(V(RegValueType.Sz, Encoding.Unicode.GetBytes("abc")), null);
    Assert.Equal("abc", d.Data);
    Assert.False(d.IsMalformed);
    Assert.Equal("Not NUL-terminated", d.Note);
}
[Fact] public void MultiString_WithoutFinalEmptyString_ShownWithNote() =>
    Assert.Equal("Missing the final empty string",
        ValueDecoder.Decode(V(RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b\0")), null).Note);
[Fact] public void UnknownType_NamedByCode_ShownAsHex()
{
    Assert.Equal("REG_0x0000002A", new RegValueType(42).Name);
    var d = ValueDecoder.Decode(V(new RegValueType(42), [0xDE, 0xAD]), null);
    Assert.Equal("de ad", d.Data);
    Assert.False(d.IsMalformed);   // R128: vendors define their own type codes
    Assert.Null(d.Note);
}
[Fact] public void NoteKind_NamesEveryNote_OneNoteByPrecedence()
{
    Assert.Equal(ValueNoteKind.None, ValueDecoder.Decode(V(RegValueType.Sz, Sz("hello")), null).NoteKind);
    Assert.Equal(ValueNoteKind.Malformed, ValueDecoder.Decode(V(RegValueType.DWord, [1, 2, 3]), null).NoteKind);
    Assert.Equal(ValueNoteKind.NotNulTerminated,
        ValueDecoder.Decode(V(RegValueType.Sz, Encoding.Unicode.GetBytes("abc")), null).NoteKind);
    Assert.Equal(ValueNoteKind.MissingFinalEmptyString,
        ValueDecoder.Decode(V(RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b\0")), null).NoteKind);
    Assert.Equal(ValueNoteKind.NotResolved,
        ValueDecoder.Decode(V(RegValueType.Sz, Sz("@x.dll,-1")), new StubResolver(null)).NoteKind);
    // Malformed beats Truncated; a cut-short string is never resolved or called unterminated
    Assert.Equal(ValueNoteKind.Malformed,
        ValueDecoder.Decode(V(RegValueType.DWord, new byte[ValueEntry.PreviewLimit], length: 200_000), null).NoteKind);
    var cut = ValueDecoder.Decode(V(RegValueType.Sz, Encoding.Unicode.GetBytes("@x.dll,-1"), length: 200_000),
        new StubResolver("never"));
    Assert.Equal(ValueNoteKind.Truncated, cut.NoteKind);
    Assert.Null(cut.Decoded);
}
[Fact] public void Truncated_NotesHowMuchIsShown() =>
    Assert.Equal("Showing the first 65,536 of 104,857,600 bytes",
        ValueDecoder.Decode(V(RegValueType.Binary, new byte[ValueEntry.PreviewLimit], length: 104_857_600), null).Note);
```

`StubResolver` is a five-line test class in the same file returning its constructor argument.

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~ValueDecoder"`
Expected: build error, `ValueDecoder` is not defined.

- [x] **Step 3: Implement the five files**

`Decode` never throws: anything it can't interpret becomes hex with a note. Hex strings are built
with `Convert.ToHexStringLower` per byte, separated by single spaces. The decoder resolves an
indirect string only when a `REG_SZ` or `REG_EXPAND_SZ` starts with `@`, and passes the whole
string, unexpanded, to the resolver. Numbers format with `CultureInfo.InvariantCulture`; the
truncation note uses `N0`. A value carries at most one note, by precedence: Malformed, then
Truncated, then NotResolved, then the two string notes; a truncated string is never passed to the
resolver and never noted as unterminated. An unknown type code shows hex with no note and is not
malformed. `Note` and the multi-string summary in `Decoded` stay English: they serve tests, logs
and exports, and the UI words its own text from `NoteKind` (R128).
A string value with no data at all is empty and has no note, and a `REG_EXPAND_SZ` whose expansion
would pass `ValueDecoder.MaxExpandedLength` (32,768) characters shows no expansion (R129).

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~ValueDecoder"`
Expected: PASS.

- [x] **Step 5: Commit**

```bash
git add src/HiveMind.Core/Registry tests/HiveMind.Core.Tests/Registry
git commit -m "feat(core): decode registry values for display"
```

---

### Task 4: Key model, registry source contract and path classification

**Features:** SEC-06 (locked hives), NAV-08 (WOW6432Node indicators), groundwork for NAV-01,
VIEW-04, VIEW-05, NAV-09.

**Files:**
- Create: `src/HiveMind.Core/Registry/KeyEntry.cs`, `KeyDetails.cs`, `KeyAttributes.cs`,
  `KeyAccess.cs`, `KeySecuritySummary.cs`, `SourceCapabilities.cs`, `IRegistrySource.cs`,
  `RegistrySourceException.cs`, `ProtectedHives.cs`, `Wow64Keys.cs`
- Create: `tests/HiveMind.Testing/Registry/FakeRegistrySource.cs`
- Test: `tests/HiveMind.Core.Tests/Registry/ProtectedHivesTests.cs`, `Wow64KeysTests.cs`,
  `FakeRegistrySourceTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 3, and Task 2's `PathParser` (the `Classify` test parses its paths).
- Produces:
  - `public sealed record KeyEntry(string Name, DateTimeOffset? LastWriteTime)`.
  - `[Flags] public enum KeyAttributes { None = 0, Volatile = 1, SymbolicLink = 2, HiveRoot = 4,
    VirtualizationCandidate = 8, VirtualizationEnabled = 16, VirtualTarget = 32, VirtualStore = 64,
    VirtualSource = 128 }`.
  - `public enum KeyAccess { Unknown, ReadOnly, ReadWrite, Denied, Locked }`.
  - `public sealed record KeyDetails(RegistryPath Path, string? ClassName, int SubKeyCount,
    int ValueCount, DateTimeOffset? LastWriteTime, int MaxValueDataLength, KeyAttributes Flags,
    string? LinkTarget)`.
  - `public sealed record KeySecuritySummary(string OwnerSid, string? OwnerName,
    KeyAccess CurrentUserAccess, int AceCount, bool HasExplicitAces, bool InheritanceProtected,
    string? IntegrityLabel)`.
  - `[Flags] public enum SourceCapabilities { None = 0, Read = 1, Write = 2, Watch = 4,
    LastWriteTime = 8, Security = 16, Transactions = 32 }`.
  - `public interface IRegistrySource` with `string DisplayName`, `SourceCapabilities Capabilities`,
    `IReadOnlyList<RootKey> Roots`,
    `KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)`,
    `IEnumerable<KeyEntry> EnumerateSubKeys(RegistryPath path, RegistryBitness bitness,
    CancellationToken cancellationToken = default)` (streams; the open happens on the first
    `MoveNext`),
    `IReadOnlyList<ValueEntry> ReadValues(RegistryPath path, RegistryBitness bitness,
    CancellationToken cancellationToken = default)` (previews only),
    `byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness)` (all
    of it),
    `KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness)`,
    `IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed)`.
  - `public enum RegistrySourceFailure { NotFound, AccessDenied, Unavailable }` and
    `public sealed class RegistrySourceException : Exception` with `RegistryPath Path`,
    `RegistrySourceFailure Failure`, `int NativeError`, constructor
    `(RegistryPath path, RegistrySourceFailure failure, int nativeError, string message)`.
  - `public static class ProtectedHives { bool IsProtected(RegistryPath path); }`.
  - `public enum Wow64Status { NotAffected, Redirected, Shared, Wow64Node }` and
    `public static class Wow64Keys { Wow64Status Classify(RegistryPath path); }`.
  - `FakeRegistrySource : IRegistrySource` (test helper) with `AddKey(RegistryPath, KeyAttributes =
    None, string? className = null)`, `SetValue(RegistryPath, string name, RegValueType, byte[])`,
    `Deny(RegistryPath)`, `Remove(RegistryPath)`, `RaiseChanged(RegistryPath)`, `int
    CallsOnThread(int managedThreadId)`, `int CallsFor(RegistryPath path)` (every `IRegistrySource`
    call on that path or below it, including calls that threw) and `TimeSpan EnumerateDelayPerKey`.

- [x] **Step 1: Write the failing tests**

```csharp
static RegistryPath Hklm(params string[] s) => RegistryPath.Create(RootKey.LocalMachine, s);

[Theory]
[InlineData("SAM")] [InlineData("sam")] [InlineData("SECURITY")]
public void IsProtected_SamAndSecurity(string name) => Assert.True(ProtectedHives.IsProtected(Hklm(name)));
[Fact] public void IsProtected_Descendants() => Assert.True(ProtectedHives.IsProtected(Hklm("SAM", "SAM", "Domains")));
[Theory]
[InlineData("SAMPLE")] [InlineData("SOFTWARE")] [InlineData("SECURITYX")]
public void IsProtected_LookAlikes_AreNot(string name) => Assert.False(ProtectedHives.IsProtected(Hklm(name)));
[Fact] public void IsProtected_OtherRoots_AreNot() =>
    Assert.False(ProtectedHives.IsProtected(RegistryPath.ForRoot(RootKey.Users).Child("SAM")));

[Theory]
[InlineData(@"HKLM\SOFTWARE\Contoso", Wow64Status.Redirected)]
[InlineData(@"HKLM\SOFTWARE\WOW6432Node\Contoso", Wow64Status.Wow64Node)]
[InlineData(@"HKLM\SOFTWARE\Microsoft\Rpc", Wow64Status.Shared)]
[InlineData(@"HKLM\SOFTWARE\Microsoft\COM3", Wow64Status.Shared)]
[InlineData(@"HKLM\SOFTWARE\Microsoft\Cryptography\Calais\Readers", Wow64Status.Shared)]
[InlineData(@"HKCR\CLSID\{00000000-0000-0000-0000-000000000000}", Wow64Status.Redirected)]
[InlineData(@"HKCR\.txt", Wow64Status.Shared)]
[InlineData(@"HKLM\SYSTEM\CurrentControlSet", Wow64Status.NotAffected)]
[InlineData(@"HKLM\SOFTWARE", Wow64Status.NotAffected)]
public void Classify(string path, Wow64Status expected) =>
    Assert.Equal(expected, Wow64Keys.Classify(PathParser.Parse(path)!.Key));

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
        () => new FakeRegistrySource().ReadValues(Hklm("Nope"), RegistryBitness.Bits64));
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
    fake.ReadValues(key.Child("Child"), RegistryBitness.Bits64);
    Assert.Throws<RegistrySourceException>(
        () => fake.QueryKey(key.Child("Missing"), RegistryBitness.Bits64));
    Assert.Equal(3, fake.CallsFor(key));
    Assert.Equal(1, fake.CallsFor(key.Child("Child")));
    Assert.Equal(0, fake.CallsFor(Hklm("SYSTEM")));
}
```

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~ProtectedHives|FullyQualifiedName~Wow64Keys|FullyQualifiedName~FakeRegistrySource"`
Expected: build error, `ProtectedHives` is not defined.

- [x] **Step 3: Implement the Core types and the fake**

`Wow64Keys` holds the redirected and shared lists from Microsoft's "Registry Keys Affected by WOW64"
page as a static table, with the page named in a comment. Under HKCR, `CLSID`, `DirectShow`,
`Interface`, `Media Type` and `MediaFoundation` are redirected and the rest is shared; under
HKLM\SOFTWARE, the shared list wins over the redirected default; the `SOFTWARE` key itself and
everything outside it are `NotAffected`. Paths below HKLM\SOFTWARE\Classes, HKCU\Software\Classes,
`HKU\<SID>\Software\Classes` and `HKU\<SID>_Classes` classify as the same paths below HKCR do
(R131). The key-kind enum is `KeyAttributes`, as `FileAttributes` is named, because analyzer rule
CA1711 refuses a type name that ends in `Flags` (R131). The fake stores keys in a sorted dictionary
keyed by `RegistryPath`, raises `RegistrySourceException` with native errors 2 (NotFound) and 5
(AccessDenied), sleeps `EnumerateDelayPerKey` per key it yields, and records the path and the
managed thread ID of every call, before it can throw, so ViewModel tests can assert the UI thread
never called it. `CallsFor` counts the recorded paths that are the given path or a descendant of it
(`IsSameOrDescendantOf`); Tasks 8 and 10 use it.

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~ProtectedHives|FullyQualifiedName~Wow64Keys|FullyQualifiedName~FakeRegistrySource"`
Expected: PASS.

- [x] **Step 5: Commit**

```bash
git add src/HiveMind.Core/Registry tests/HiveMind.Testing/Registry tests/HiveMind.Core.Tests/Registry
git commit -m "feat(core): add the registry source contract, locked hives and WOW64 classification"
```

---

### Task 5: LiveSource over the native registry APIs

**Features:** NAV-01 (native-API reads, NUL names, links, volatile and inaccessible keys), NAV-08
(per-tab bitness), VIEW-03 (MUI resolution), VIEW-04 and VIEW-05 data, NAV-09 watching.

**Files:**
- Create: `src/HiveMind.Interop/Registry/LiveSource.cs`, `NtRegistry.cs` (hand-written ntdll
  declarations), `LiveWatch.cs`, `IndirectStringResolver.cs`, `KeySecurityReader.cs`
- Modify: `src/HiveMind.Interop/NativeMethods.txt` (add `RegOpenKeyEx`, `RegQueryInfoKey`,
  `RegEnumKeyEx`, `RegEnumValue`, `RegQueryValueEx`, `RegCloseKey`, `RegNotifyChangeKeyValue`,
  `RegGetKeySecurity`, `SHLoadIndirectString`, `GetDriveType`, `AuthzInitializeResourceManager`,
  `AuthzInitializeContextFromToken`, `AuthzAccessCheck`, `AuthzFreeContext`,
  `AuthzFreeResourceManager`, `OpenProcessToken`, `HKEY_*`, `KEY_*`, `REG_*`)
- Create: `tests/HiveMind.TestKit/NulNames.cs` (test-only `NtCreateKey` / `NtSetValueKey`
  wrappers that create NUL-named keys and values inside a `TempHive`)
- Test: `tests/HiveMind.Interop.Tests/Registry/LiveSourceTests.cs`,
  `tests/HiveMind.Interop.Tests/Registry/IndirectStringResolverTests.cs`,
  `tests/HiveMind.Policy.Tests/M1PolicyTests.cs`

**Interfaces:**
- Consumes: Task 4's `IRegistrySource` and types; `TempHive.Create()`, `TempHive.Root`,
  `TempHive.OpenRoot()`, `HiveFixtureBuilder.Populate(...)` from `tests/HiveMind.TestKit`.
- Produces:
  - `public sealed class LiveSource : IRegistrySource` with `static LiveSource Create()` (the five
    predefined roots, display name "This PC", capabilities `Read | Watch | LastWriteTime |
    Security`) and `static LiveSource ForRoots(IReadOnlyDictionary<RootKey, SafeRegistryHandle>
    roots, string displayName = "Test hives")`, and
    `public static uint AccessMask(RegistryBitness bitness)` (`KEY_READ` plus `KEY_WOW64_64KEY`
    or `KEY_WOW64_32KEY`).
  - `public sealed class IndirectStringResolver : IIndirectStringResolver` with
    `string? Resolve(string indirectString)` and
    `static bool IsAllowedResourcePath(string expandedPath)`.

- [x] **Step 1: Write the failing LiveSource tests**

Each test starts with `Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only")`, creates a
`TempHive`, populates it with `RegistryKey` or `NulNames`, and maps it to `RootKey.LocalMachine`
with `LiveSource.ForRoots`. No test reads the live registry (R120); `AccessMask_MapsViewToWow64Flag`
is a pure function and creates no hive.

```csharp
[Fact] public void EnumerateSubKeys_ReturnsNamesWithLastWriteTimes()
[Fact] public void EnumerateSubKeys_NulNamedKey_ReturnsTheExactName()
    // NulNames.CreateKey(hive.Root, "a\0b"); Assert.Contains(source.EnumerateSubKeys(root, Bits64), k => k.Name == "a\0b");
[Fact] public void QueryKey_NulNamedKey_OpensThroughNtOpenKeyEx()
    // Assert.Equal(0, source.QueryKey(root.Child("a\0b"), Bits64).SubKeyCount);
[Fact] public void QueryKey_255CharacterName_Works()
[Fact] public void ReadValues_16383CharacterValueName_Works()
    // Assert.Equal(16_383, values.Single().Name.Length);
[Fact] public void ReadValues_NulNamedValue_ReturnsTheExactName()
[Fact] public void ReadValues_HugeValue_ReadsOnlyThePreview()
    // 1,040,000-byte REG_BINARY (R134): Assert.Equal(1_040_000, v.DataLength);
    // Assert.Equal(ValueEntry.PreviewLimit, v.Preview.Length);
[Fact] public void ReadValueData_ReturnsAllBytes()
    // Assert.Equal(1_040_000, source.ReadValueData(key, "big", Bits64).Length);
[Fact] public void QueryKey_ClassNameCountsAndVolatileFlag()
    // key created with class "HiveMindClass" and REG_OPTION_VOLATILE: Assert.Equal("HiveMindClass", d.ClassName); Assert.True(d.Flags.HasFlag(KeyAttributes.Volatile));
[Fact] public void QueryKey_SymbolicLink_ReportsFlagAndTarget()
    // skips with "App hives refuse symbolic links on this Windows build" when REG_OPTION_CREATE_LINK fails
[Fact] public void QueryKey_DeniedKey_ThrowsAccessDeniedWithNativeError5()
    // hive written offline with offreg.dll, the key readable only through Everyone, queried under
    // a copy of the process token with Everyone deny-only (R134)
[Fact] public void QueryKey_DeletedKey_ThrowsNotFound()
[Fact] public void EnumerateSubKeys_KeyDeletedBeforeFirstMoveNext_ThrowsNotFound()
[Fact] public void GetSecuritySummary_OwnerAndAccess()
    // the token's default owner (TokenOwner), not TokenUser: an elevated runner's is Administrators
    // Assert.Equal(WindowsIdentity.GetCurrent().Owner!.Value, s.OwnerSid);
    // Assert.Equal(KeyAccess.ReadWrite, s.CurrentUserAccess);
[Fact] public void GetSecuritySummary_ReadOnlyDacl_ReportsReadOnly()
[Fact] public void QueryKey_ProtectedPath_ThrowsAccessDeniedWithoutOpening()
    // ForRoots maps HKLM; source.QueryKey(HKLM\SAM) throws AccessDenied, NativeError 5, message "SAM and SECURITY are locked"
[Fact] public async Task Watch_ValueAdded_RaisesChangedWithin2Seconds()
[Fact] public void Watch_Dispose_StopsCallbacks()
[Fact] public void AccessMask_MapsViewToWow64Flag()
    // Assert.Equal(0x20019u | 0x0100u, LiveSource.AccessMask(RegistryBitness.Bits64));
    // Assert.Equal(0x20019u | 0x0200u, LiveSource.AccessMask(RegistryBitness.Bits32));
    // the live 32-bit read is Task 21's navigation self-check (R120)
[Fact] public void QueryKey_ForRootsSource_NeverSetsHiveRoot()
    // Assert.False(source.QueryKey(root, Bits64).Flags.HasFlag(KeyAttributes.HiveRoot));
```

Write each test body with the assertion shown in its comment; the comments here are the
assertions, not optional notes.

- [x] **Step 2: Write the failing resolver and policy tests**

```csharp
[Theory]
[InlineData(@"\\server\share\x.dll")]
[InlineData(@"\\?\UNC\server\share\x.dll")]
[InlineData(@"\\.\pipe\x")]
[InlineData(@"x.dll")]
[InlineData(@"C:x.dll")]
[InlineData(@"..\x.dll")]
[InlineData(@"file://server/x.dll")]
public void IsAllowedResourcePath_RefusesNetworkAndRelative(string path) =>
    Assert.False(IndirectStringResolver.IsAllowedResourcePath(path));
[Fact] public void IsAllowedResourcePath_System32Dll_Allowed() =>
    Assert.True(IndirectStringResolver.IsAllowedResourcePath(
        Path.Combine(Environment.SystemDirectory, "shell32.dll")));
[Fact] public void Resolve_UncOrRelativePath_ReturnsNull()
{
    var r = new IndirectStringResolver();
    Assert.Null(r.Resolve(@"@\\hivemind-test.invalid\share\x.dll,-1"));
    Assert.Null(r.Resolve(@"@x.dll,-1"));
}
[Fact] public void Resolve_LocalShell32String_ReturnsText() =>
    Assert.False(string.IsNullOrEmpty(new IndirectStringResolver().Resolve(@"@%SystemRoot%\system32\shell32.dll,-21769")));
```

In `tests/HiveMind.Policy.Tests/M1PolicyTests.cs`:

```csharp
[Fact] public void Interop_DeclaresNoRegistryWriteApi()
{
    // Reads src/HiveMind.Interop/NativeMethods.txt and every [LibraryImport] in src/HiveMind.Interop/**/*.cs.
    string[] forbidden = ["RegSetValue", "RegSetKeyValue", "RegCreateKey", "RegDeleteKey", "RegDeleteValue",
        "RegDeleteTree", "RegRenameKey", "RegSetKeySecurity", "RegLoadKey", "RegUnLoadKey", "RegRestoreKey",
        "RegReplaceKey", "RegSaveKey", "NtSetValueKey", "NtCreateKey", "NtDeleteKey", "NtDeleteValueKey",
        "NtRenameKey", "NtLoadKey", "NtUnloadKey", "NtSetSecurityObject"];
    Assert.Empty(DeclaredEntryPoints().Where(e => forbidden.Any(f => e.StartsWith(f, StringComparison.OrdinalIgnoreCase))));
}
[Fact] public void LiveSource_OpensKeysWithReadAccessOnly()
{
    // Reads src/HiveMind.Interop/Registry/*.cs. Whole tokens only (R121): ERROR_KEY_DELETED and
    // STATUS_KEY_DELETED stay allowed, because '_' is a word character.
    var rights = new Regex(@"\b(DELETE|KEY_WRITE|KEY_SET_VALUE|KEY_CREATE_SUB_KEY|KEY_ALL_ACCESS|"
        + @"WRITE_DAC|WRITE_OWNER|GENERIC_WRITE|GENERIC_ALL|MAXIMUM_ALLOWED)\b");
    Assert.Empty(RegistrySourceFiles().Where(f => rights.IsMatch(File.ReadAllText(f))));
}
```

M2 replaces `Interop_DeclaresNoRegistryWriteApi` with its architecture test (only the change engine
and the broker reference write declarations).

- [x] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Interop.Tests -c Release --filter "FullyQualifiedName~Registry"`
Expected: build error, `LiveSource` is not defined.

- [x] **Step 4: Implement LiveSource and its helpers**

- Opening (R130): when no name in the path holds a NUL, one `RegOpenKeyEx` call opens the whole path
  below the root handle (a predefined root or a `ForRoots` handle) with `AccessMask(bitness)`:
  `KEY_READ` plus `KEY_WOW64_64KEY` or `KEY_WOW64_32KEY` from the tab, so Windows applies the WOW64
  view and the HKCR merge as it documents them. When a name holds a NUL, the names before it open
  that way and each name from it on opens with `NtOpenKeyEx` relative to the parent handle
  (`OBJECT_ATTRIBUTES.RootDirectory`), with a counted `UNICODE_STRING` so NULs survive. A path of
  more than 32,767 characters opens in parts, each relative to the last. Links are queried by
  opening with `OBJ_OPENLINK` and reading `SymbolicLinkValue`.
- Under HKCR every read goes through the Win32 functions on the merged handle (`RegEnumKeyEx`,
  `RegEnumValue`, `RegQueryInfoKey`, `RegQueryValueEx`), because `NtEnumerateKey` on that handle
  sees only one half of the merge (R130). A value there larger than `PreviewLimit` has an empty
  preview, `ReadValueData` finds its value by `RegEnumValue` index so NUL names still work, and key
  flags come from `NtQueryKey` on the merged handle. Everywhere else the reads use the `Nt` calls
  below.
- `NtRegistry.cs` declares, with `[LibraryImport("ntdll.dll")]`: `NtOpenKeyEx`, `NtEnumerateKey`,
  `NtEnumerateValueKey`, `NtQueryKey` (KeyBasicInformation, KeyFullInformation,
  KeyFlagsInformation, KeyVirtualizationInformation), `NtQueryValueKey` and `NtClose`. Status codes
  map to Win32 errors with `RtlNtStatusToDosError`, declared alongside.
- `ReadValues` asks for `KeyValuePartialInformation` with a buffer of `PreviewLimit` plus header,
  takes the true length from `STATUS_BUFFER_OVERFLOW`, and never allocates more than the preview.
- `HiveRoot` comes from `HKLM\SYSTEM\CurrentControlSet\Control\hivelist`, read once per source.
  `ForRoots` never reads the live hivelist, so its keys never carry `KeyAttributes.HiveRoot` (R120).
- `KeySecurityReader` reads owner, group, DACL and label with `RegGetKeySecurity` (KEY_READ
  includes `READ_CONTROL`) into `RawSecurityDescriptor`, and computes `CurrentUserAccess` with
  `AuthzAccessCheck` against the process token opened with `TOKEN_QUERY` only: no duplication, no
  impersonation, no opening the key for write. Owner names come from `SecurityIdentifier.Translate`;
  a name that can't be looked up is null (R134).
- `LiveWatch` uses `RegNotifyChangeKeyValue` with `REG_NOTIFY_THREAD_AGNOSTIC`, an event and
  `ThreadPool.RegisterWaitForSingleObject`, re-arming after each signal.
- `IndirectStringResolver.Resolve` expands environment variables in the path part, refuses it
  unless `IsAllowedResourcePath` holds (rooted `X:\` path, no `..` segments, not UNC, not a device
  path, and `GetDriveType` is `DRIVE_FIXED`), then calls `SHLoadIndirectString`. It also accepts
  `@{PackageFullName?ms-resource://...}` strings, which never name a file.
- Protected paths are refused before any native call (spec 8.4).

- [x] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Interop.Tests -c Release --filter "FullyQualifiedName~Registry"` and
`dotnet test tests/HiveMind.Policy.Tests -c Release --filter "FullyQualifiedName~M1Policy"`
Expected: PASS (the link test may report SKIP with its reason).

- [x] **Step 6: Commit**

```bash
git add src/HiveMind.Interop tests/HiveMind.TestKit/NulNames.cs tests/HiveMind.Interop.Tests/Registry tests/HiveMind.Policy.Tests/M1PolicyTests.cs
git commit -m "feat(interop): read the live registry through native APIs, read-only"
```

---

### Task 6: Data root and the per-user journal

**Features:** ENT-01; UX-09 (portable data root); carried-in R36 / OR13 (faulted-writer test).

**Files:**
- Create: `src/HiveMind.Core/Storage/DataRoot.cs`, `DataRootInfo.cs`,
  `src/HiveMind.Core/Audit/IAuditSink.cs`, `UserJournal.cs`, `AuditKinds.cs`
- Modify: `src/HiveMind.Core/Journal/JournalWriter.cs` (stream seam),
  `src/HiveMind.Core/HiveMind.Core.csproj` (`<InternalsVisibleTo Include="HiveMind.Core.Tests" />`)
- Test: `tests/HiveMind.Core.Tests/Storage/DataRootTests.cs`,
  `tests/HiveMind.Core.Tests/Audit/UserJournalTests.cs`,
  `tests/HiveMind.Core.Tests/Journal/JournalWriterFaultTests.cs`,
  `tests/HiveMind.Core.Tests/Journal/FaultingStream.cs`,
  `tests/HiveMind.Core.Tests/Journal/JournalTestData.cs`

**Interfaces:**
- Consumes: Phase 0's `JournalWriter.Create(string, ReadOnlySpan<byte>, byte[]?, TimeProvider?)`,
  `JournalWriter.OpenForAppend(string, ReadOnlySpan<byte>, TimeProvider?)`,
  `JournalRecord Append(JournalEntry)`, `JournalVerifier.Verify(string)` returning
  `JournalVerification(IsIntact, RecordCount, FirstBadSequence, Problem, LastGoodHash)`,
  `JournalCorruptException`, `JournalEntry(JournalAction, string ActorSid, bool Elevated,
  JournalBody)`, `JournalBody(string Kind, string? Target, string? Note, IReadOnlyDictionary<string,
  string>? Details)`, `KeyDerivation.DeriveStoreKey(MasterKey, StoreKind.Journal)`.
- Produces:
  - `public enum DataRootFallback { None, PortableFolderNotWritable }`;
    `public sealed record DataRootInfo(string Path, bool IsPortable, DataRootFallback Fallback)`.
  - `public static class DataRoot` with `const string PortableMarkerFileName = "HiveMind.portable"`,
    `const string PortableDataFolderName = "HiveMind-data"`,
    `static DataRootInfo Resolve(string appDirectory, string localAppDataDirectory, string userSid)`.
    Non-portable: `<localAppData>\HiveMind`. Portable: `<appDirectory>\HiveMind-data\<userSid>`.
  - `public interface IAuditSink { void Record(JournalAction action, JournalBody body); }`.
  - `public sealed class UserJournal : IAuditSink, IDisposable` with
    `static UserJournal Open(string journalDirectory, ReadOnlySpan<byte> journalKey, string actorSid,
    bool elevated, TimeProvider? timeProvider = null)`, `bool VerboseAudit { get; set; }`,
    `JournalProblem? RecoveredFrom { get; }`, `string CurrentSegmentPath { get; }`. `Open` throws
    `public sealed class JournalInUseException : IOException`, with `string JournalDirectory`,
    while another journal holds the folder (R139).
  - `public static class AuditKinds` with the `JournalBody.Kind` strings M1 writes:
    `ExportRegFile = "export.reg"`, `ExportCsv = "export.csv"`, `ExportJson = "export.json"`,
    `ExportFavorites = "export.favorites"`, `ExportRecoveryKey = "export.recovery-key"`,
    `SettingChanged = "settings.changed"`, `FavoritesImported = "favorites.imported"`,
    `Navigate = "navigate"`.
  - `JournalWriter` gains `internal static JournalWriter CreateOnStream(Stream stream,
    ReadOnlySpan<byte> journalKey, byte[]? previousSegmentHash = null, TimeProvider? timeProvider =
    null)`; its `_stream` field becomes `Stream`, and the flush calls `Flush(flushToDisk: true)` only
    when the stream is a `FileStream` (`Flush()` otherwise).

- [x] **Step 1: Write the failing faulted-writer tests (R36 / OR13)**

```csharp
[Fact] public void Append_AfterWriteFault_ThrowsInvalidOperationUntilReopened()
{
    var stream = new FaultingStream { FailWritesAfterBytes = JournalTestData.HeaderSize + 40 };
    using var writer = JournalWriter.CreateOnStream(stream, Key);
    Assert.Throws<IOException>(() => writer.Append(Entry()));
    var ex = Assert.Throws<InvalidOperationException>(() => writer.Append(Entry()));
    Assert.Contains("Reopen the segment with OpenForAppend", ex.Message);
}
[Fact] public void Append_AfterFlushFault_ThrowsInvalidOperation()
{
    var stream = new FaultingStream();
    using var writer = JournalWriter.CreateOnStream(stream, Key);
    stream.FailNextFlush = true; // after create: Phase 0's Create flushes the header
    Assert.Throws<IOException>(() => writer.Append(Entry()));
    Assert.Throws<InvalidOperationException>(() => writer.Append(Entry()));
}
[Fact] public void TornWrite_OnDisk_VerifyReportsTruncatedTail_AndOpenForAppendRefuses()
{
    using var dir = new TempDirectory();
    var path = Path.Combine(dir.Path, "segment.hmj");
    using (var w = JournalWriter.Create(path, Key)) { w.Append(Entry()); w.Append(Entry()); }
    using (var f = File.Open(path, FileMode.Open)) f.SetLength(f.Length - 7);
    var v = JournalVerifier.Verify(path);
    Assert.False(v.IsIntact);
    Assert.Equal(JournalProblem.TruncatedTail, v.Problem);
    Assert.Equal(1ul, v.RecordCount);
    Assert.Throws<JournalCorruptException>(() => JournalWriter.OpenForAppend(path, Key));
}
```

`FaultingStream` wraps a `MemoryStream` and throws `IOException("Simulated disk fault")` from
`Write` once `FailWritesAfterBytes` is passed and from the next `Flush` when `FailNextFlush` is set.
`JournalTestData.HeaderSize` is the constant `62`, with a comment that it pins the v1 format's
header size; it doesn't read the internal `JournalFormat.HeaderSize` (R127). The
`InternalsVisibleTo` above is for `CreateOnStream` (R107).

- [x] **Step 2: Write the failing data-root and user-journal tests**

```csharp
const string Sid = "S-1-5-21-1000-1000-1000-1001";
[Fact] public void Resolve_NoMarker_UsesLocalAppData()
{
    using var app = new TempDirectory(); using var local = new TempDirectory();
    var r = DataRoot.Resolve(app.Path, local.Path, Sid);
    Assert.Equal(Path.Combine(local.Path, "HiveMind"), r.Path);
    Assert.False(r.IsPortable);
    Assert.Equal(DataRootFallback.None, r.Fallback);
}
[Fact] public void Resolve_Marker_UsesPerUserFolderNextToTheExe()
{
    // File.WriteAllText(Path.Combine(app.Path, "HiveMind.portable"), "");
    // Assert.Equal(Path.Combine(app.Path, "HiveMind-data", Sid), r.Path); Assert.True(r.IsPortable);
}
[Fact, SupportedOSPlatform("windows")]
public void Resolve_MarkerButFolderNotWritable_FallsBackToLocalAppData()
    // Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only"); no assembly-level attribute
    // Windows: deny the current user write on app.Path through DirectorySecurity; Assert.Equal(DataRootFallback.PortableFolderNotWritable, r.Fallback); Assert.False(r.IsPortable)
[Fact] public void Resolve_InvalidSid_Throws() =>
    Assert.Throws<ArgumentException>(() => DataRoot.Resolve("a", "b", @"..\x"));

[Fact] public void Record_AlwaysLoggedAction_IsWrittenAndDecrypts()
{
    // journal.Record(JournalAction.DataMovement, new JournalBody(AuditKinds.ExportRegFile, @"HKLM\SOFTWARE\Contoso", Details: d));
    // var rec = JournalReader.ReadRecords(journal.CurrentSegmentPath).Single();
    // Assert.Equal(JournalAction.DataMovement, rec.Action); Assert.Equal(AuditKinds.ExportRegFile, JournalReader.DecryptBody(rec, Key).Kind);
}
[Fact] public void Record_NavigationWithoutVerboseAudit_IsNotWritten()
    // Assert.Empty(JournalReader.ReadRecords(path)); then VerboseAudit = true; Record again; Assert.Single(...)
[Fact] public void Open_ExistingIntactSegment_Appends()
    // two Open/Record/Dispose cycles; JournalVerifier.Verify(path).RecordCount == 2
[Fact] public void Open_TornLastRecord_StartsNewSegmentChainedToLastGoodHash()
{
    // first journal writes 2 records; truncate 7 bytes; reopen
    // Assert.Equal(JournalProblem.TruncatedTail, journal.RecoveredFrom);
    // Assert.NotEqual(oldPath, journal.CurrentSegmentPath);
    // Assert.Equal(Verify(oldPath).LastGoodHash, JournalReader.ReadHeader(journal.CurrentSegmentPath).PreviousSegmentHash);
    // the damaged segment is kept unchanged on disk
}
[Fact] public void Record_AfterDiskFault_ReopensOnceThenRecords()
```

- [x] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~JournalWriterFault|FullyQualifiedName~DataRoot|FullyQualifiedName~UserJournal"`
Expected: build error, `CreateOnStream` is not defined.

- [x] **Step 4: Implement**

- `DataRoot.Resolve` validates the SID with `^S-1-[0-9]+(-[0-9]+)+$`, creates the portable folder,
  and proves it is writable by creating and deleting `.write-test`; any `IOException` or
  `UnauthorizedAccessException` gives the fallback.
- `UserJournal` writes its segments, `<UTC yyyyMMdd'T'HHmmss'Z'>.hmj`, directly into the directory
  it is given (AppServices passes `<dataRoot>\journal`; R127). It appends to the newest one, and
  rolls to a new segment, chained to the old segment's `LastGoodHash`, when the old one fails
  verification or passes 64 MiB. It never repairs or
  deletes a damaged segment. On an `IOException` from `Append` it reopens once with
  `OpenForAppend` and retries; a second failure propagates to the caller.
- While it is open, `UserJournal` holds `journal.lock` in its folder, opened for writing and
  shared for reading only; a second `Open` on the folder throws `JournalInUseException` (R139).
- `Record` skips `JournalAction.Navigation` and `JournalAction.Search` unless `VerboseAudit` is true.

- [x] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release`
Expected: PASS, including every Phase 0 journal test unchanged.

- [x] **Step 6: Commit**

```bash
git add src/HiveMind.Core tests/HiveMind.Core.Tests
git commit -m "feat(core): add the data root and the per-user journal with a faulted-writer test"
```

---

### Task 7: Settings, favorites and session stores

**Features:** UX-11 (JSON settings, kept out of the registry), NAV-06 storage, NAV-13 storage.

**Files:**
- Create: `src/HiveMind.Core/Storage/AtomicFile.cs`, `JsonStore.cs`, `HiveMindSettings.cs`,
  `SettingsStore.cs`, `Favorite.cs`, `FavoritesStore.cs`, `SessionState.cs`, `SessionStore.cs`,
  `StorageJsonContext.cs`; `tests/HiveMind.Testing/RecordingAuditSink.cs`
- Test: `tests/HiveMind.Core.Tests/Storage/SettingsStoreTests.cs`, `FavoritesStoreTests.cs`,
  `SessionStoreTests.cs`, `AtomicFileTests.cs`

**Interfaces:**
- Consumes: Task 1 (`RegistryPath` is stored as its full-form string), Task 6 (`IAuditSink`,
  `AuditKinds.SettingChanged`).
- Produces:
  - `public enum ThemeSetting { System, Light, Dark }`, `public enum Density { Compact,
    Comfortable }`, `public enum UiMode { Simple, Expert }`.
  - `public sealed record HiveMindSettings` (init-only, `SchemaVersion = 1`) with `Theme`
    (System), `Density` (Compact), `Mode` (Simple), `UseAbbreviations` (true),
    `DataFontFamily` ("Cascadia Mono, Consolas"), `ShowStatusBar` (true), `ShowInspector` (true),
    `ShowTreeTimestamps` (false), `VerboseAudit` (false), `ExpandAllLimit` (10,000),
    `RestoreSession` (true), `ShowClipboardChip` (true), `FirstRunCompleted` (false),
    `TipsShown` (empty set of strings), `ValueColumnWidths` (empty map), `static HiveMindSettings
    Default`.
  - `public sealed class SettingsStore` with `SettingsStore(string dataRoot, IAuditSink audit)`,
    `HiveMindSettings Load()`, `void Save(HiveMindSettings settings)` (journals each changed
    property as Configuration with the property name as `Target` and old and new values in
    `Details`), `string? LastLoadProblem { get; }`.
  - `public sealed record Favorite(string Id, string Name, string Path, string? Folder, string?
    Note, string? Color, int? Hotkey)` (`Hotkey` 1 to 9 means Ctrl+1 to Ctrl+9) and
    `public sealed class FavoritesStore` with `FavoritesStore(string dataRoot)`,
    `IReadOnlyList<Favorite> Load()`, `void Save(IReadOnlyList<Favorite>)`,
    `string ExportJson(IReadOnlyList<Favorite>)`, `IReadOnlyList<Favorite> ImportJson(string json)`,
    `string? LastLoadProblem { get; }`.
  - `public sealed record TabState(string Path, RegistryBitness Bitness, string? SelectedValue)`,
    `public sealed record WindowLayout(double Width, double Height, double TreeWidth,
    double InspectorWidth, bool Maximized)`, `public sealed record SessionState(int SchemaVersion,
    IReadOnlyList<TabState> Tabs, int ActiveTab, WindowLayout Layout,
    IReadOnlyList<string> PathHistory)` and `public sealed class SessionStore` with
    `SessionStore(string dataRoot)`, `SessionState? Load()`, `void Save(SessionState)`,
    `string? LastLoadProblem { get; }`.
  - `HiveMindSettings.CurrentSchemaVersion` and `SessionState.CurrentSchemaVersion`, both 1, for
    building a value to save. Each store's `Save` throws `ArgumentException` for a value its
    `Load` would call damaged (R147).
  - `internal static class AtomicFile { void WriteAllText(string path, string text); }` (write
    `<path>.tmp`, flush to disk, `File.Move(tmp, path, overwrite: true)`).

- [x] **Step 1: Write the failing tests**

```csharp
[Fact] public void Load_NoFile_ReturnsDefaults()
{
    var s = new SettingsStore(dir.Path, audit).Load();
    Assert.Equal(ThemeSetting.System, s.Theme);
    Assert.Equal(Density.Compact, s.Density);
    Assert.Equal(UiMode.Simple, s.Mode);
    Assert.True(s.UseAbbreviations);
    Assert.Equal("Cascadia Mono, Consolas", s.DataFontFamily);
    Assert.False(s.ShowTreeTimestamps);
    Assert.False(s.VerboseAudit);
    Assert.Equal(10_000, s.ExpandAllLimit);
}
[Fact] public void SaveThenLoad_RoundTrips()
{
    // No Equals override on the records (R127): the set and the map compare by content.
    // saved = Default with { Density = Comfortable, TipsShown = { "tree.expand" },
    //     ValueColumnWidths = { ["Name"] = 240 } }; store.Save(saved); var loaded = store.Load();
    // Assert.Equal(saved with { TipsShown = loaded.TipsShown,
    //     ValueColumnWidths = loaded.ValueColumnWidths }, loaded);
    // Assert.True(saved.TipsShown.SetEquals(loaded.TipsShown));
    // Assert.Equal(saved.ValueColumnWidths, loaded.ValueColumnWidths);
}
[Fact] public void Save_JournalsEachChangedSettingAsConfiguration()
{
    store.Save(HiveMindSettings.Default with { Density = Density.Comfortable });
    var r = Assert.Single(audit.Records);
    Assert.Equal(JournalAction.Configuration, r.Action);
    Assert.Equal(AuditKinds.SettingChanged, r.Body.Kind);
    Assert.Equal("Density", r.Body.Target);
    Assert.Equal("Compact", r.Body.Details!["old"]);
    Assert.Equal("Comfortable", r.Body.Details!["new"]);
}
[Theory]
[InlineData("{ \"Theme\": ")]
[InlineData("not json")]
[InlineData("{ \"SchemaVersion\": 99 }")]
[InlineData("{ \"Theme\": \"Purple\" }")]
public void Load_CorruptFile_KeepsCopyAndReturnsDefaults(string content)
{
    File.WriteAllText(Path.Combine(dir.Path, "settings.json"), content);
    var s = store.Load();
    Assert.Equal(HiveMindSettings.Default, s);
    Assert.Single(Directory.GetFiles(dir.Path, "settings.json.corrupt-*"));
    Assert.NotNull(store.LastLoadProblem);
}
[Fact] public void Favorites_DuplicateHotkeys_RejectedOnSave() =>
    Assert.Throws<ArgumentException>(() => favorites.Save([F("a", hotkey: 1), F("b", hotkey: 1)]));
[Theory] [InlineData(0)] [InlineData(10)]
public void Favorites_HotkeyOutOfRange_Rejected(int hotkey)
[Fact] public void Favorites_ExportThenImport_RoundTrips()
[Fact] public void Favorites_ImportJson_SkipsEntriesWhosePathDoesNotParse()
[Fact] public void Favorites_CorruptFile_KeepsCopyAndReturnsEmpty()
[Fact] public void Session_SaveThenLoad_RoundTrips()
    // Tabs and PathHistory compare as sequences (Assert.Equal on the lists), not by record equality
[Fact] public void Session_CorruptFile_ReturnsNullAndKeepsCopy()
[Fact] public void Session_PathHistory_KeepsAtMost50()
[Fact] public void AtomicFile_ExistingFileSurvivesAFailedWrite()
    // a read-only <path>.tmp directory makes the write fail; the original content is unchanged
```

`audit` is a `RecordingAuditSink` (in `tests/HiveMind.Testing`) that keeps `(JournalAction Action,
JournalBody Body)` pairs in `Records`.

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~Storage"`
Expected: build error, `SettingsStore` is not defined.

- [x] **Step 3: Implement**

All three stores use `JsonStore<T>`: System.Text.Json with the `StorageJsonContext` source
generator, enums as strings, unknown properties ignored, an unknown `SchemaVersion` or an invalid
enum treated as corrupt. A corrupt file is renamed to `<name>.corrupt-<UTC yyyyMMdd'T'HHmmss'Z'>`
and `LastLoadProblem` says what was wrong, in words a user can act on. Files are `settings.json`,
`favorites.json` and `session.json` in the data root. Nothing here touches the registry. A missing
or corrupt `settings.json` gives the `HiveMindSettings.Default` instance itself, so
`Load_CorruptFile_KeepsCopyAndReturnsDefaults` holds under record equality.

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~Storage"`
Expected: PASS.

- [x] **Step 5: Commit**

```bash
git add src/HiveMind.Core/Storage tests/HiveMind.Core.Tests/Storage tests/HiveMind.Testing
git commit -m "feat(core): store settings, favorites and session state as JSON files"
```

---

### Task 8: Exporters

**Features:** IO-01 (REGEDIT5 UTF-16 and REGEDIT4), IO-02 (CSV and JSON); SEC-06 for exports.

**Files:**
- Create: `src/HiveMind.Core/Export/RegFileFormat.cs`, `RegFileExporter.cs`, `TabularFormat.cs`,
  `TabularExporter.cs`, `ExportScope.cs`, `ExportResult.cs`, `ExportProgress.cs`
- Test: `tests/HiveMind.Core.Tests/Export/RegFileExporterTests.cs`, `TabularExporterTests.cs`,
  golden files `tests/HiveMind.Core.Tests/Export/Golden/regedit5.reg`, `regedit4.reg`, `values.csv`,
  `values.json` (copied to output)
- Modify: `.gitattributes` (add `tests/HiveMind.Core.Tests/Export/Golden/* binary`, so Git never
  converts their CRLF line ends; R126)

**Interfaces:**
- Consumes: Task 4's `IRegistrySource` (`EnumerateSubKeys`, `ReadValues`, `ReadValueData`,
  `QueryKey`), `ProtectedHives` and `FakeRegistrySource.CallsFor`; Task 3's `RegValueType`.
- Produces:
  - `public enum RegFileFormat { Regedit5, Regedit4 }`; `public enum TabularFormat { Csv, Json }`.
  - `public sealed record ExportScope(RegistryPath Key, RegistryBitness Bitness, bool IncludeSubkeys,
    IReadOnlyList<string>? ValueNames = null)` (null means every value).
  - `public sealed record SkippedItem(RegistryPath Key, string? ValueName, string Reason)` and
    `public sealed record ExportResult(int KeysWritten, int ValuesWritten,
    IReadOnlyList<SkippedItem> Skipped)`.
  - `public sealed record ExportProgress(int KeysVisited, RegistryPath Current)`.
  - `public sealed class RegFileExporter` with `RegFileExporter(IRegistrySource source,
    Encoding? ansiEncoding = null)` (REGEDIT4's code page; null means the system ANSI code page) and
    `ExportResult Export(ExportScope scope, RegFileFormat format, Stream destination,
    IProgress<ExportProgress>? progress = null, CancellationToken cancellationToken = default)`.
  - `public sealed class TabularExporter` with `TabularExporter(IRegistrySource source)` and
    `ExportResult Export(ExportScope scope, TabularFormat format, Stream destination,
    IProgress<ExportProgress>? progress = null, CancellationToken cancellationToken = default)`.
  - Skip reasons (exact strings): `"SAM and SECURITY are locked"`, `"Access denied"`,
    `"The key was deleted during the export"`, `"The name contains a NUL character, which .reg
    files can't carry"`, `"REGEDIT4 can't carry these characters; export as REGEDIT5"`.

- [x] **Step 1: Write the failing tests**

The fixture is a `FakeRegistrySource` with `HKLM\SOFTWARE\Contoso` holding: the default value
`REG_SZ "Default text"`, `Path` `REG_SZ "C:\Program Files\Contoso"`, `Quote` `REG_SZ "say
""hi"""`, `Start` `REG_DWORD 3`, `Big` `REG_QWORD 0x0102030405060708`, `Blob` `REG_BINARY` of 40
bytes 0x00 to 0x27, `Expand` `REG_EXPAND_SZ "%SystemRoot%\x"`, `Multi` `REG_MULTI_SZ ["a","b"]`,
`None` `REG_NONE` of 2 bytes, and subkey `Child` with `REG_DWORD Flag 1`.

```csharp
[Fact] public void Regedit5_MatchesGolden()
{
    var bytes = Export(RegFileFormat.Regedit5);
    Assert.Equal(new byte[] { 0xFF, 0xFE }, bytes[..2]);
    Assert.Equal(Golden("regedit5.reg"), Encoding.Unicode.GetString(bytes[2..]));
}
[Fact] public void Regedit4_MatchesGolden_AndIsAnsi()
    // exporter built with Encoding.GetEncoding(1252); first line "REGEDIT4"; no BOM; bytes equal Golden("regedit4.reg")
[Fact] public void Regedit4_StringOutsideTheCodePage_IsSkippedAndReported()
    // a REG_SZ holding the single character U+4E2D with code page 1252: Skipped reason "REGEDIT4 can't carry these characters; export as REGEDIT5"
[Fact] public void Regedit5_Lines()
{
    var text = ExportText(RegFileFormat.Regedit5);
    Assert.StartsWith("Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso]\r\n", text);
    Assert.Contains("@=\"Default text\"\r\n", text);
    Assert.Contains("\"Path\"=\"C:\\\\Program Files\\\\Contoso\"\r\n", text);
    Assert.Contains("\"Quote\"=\"say \\\"hi\\\"\"\r\n", text);
    Assert.Contains("\"Start\"=dword:00000003\r\n", text);
    Assert.Contains("\"Big\"=hex(b):08,07,06,05,04,03,02,01\r\n", text);
    Assert.Contains("\"None\"=hex(0):", text);
    Assert.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\Child]\r\n\"Flag\"=dword:00000001\r\n", text);
}
[Fact] public void Regedit5_LongHex_WrapsAt80WithBackslashAndTwoSpaces()
{
    var lines = ExportText(RegFileFormat.Regedit5).Split("\r\n");
    var blob = lines.SkipWhile(l => !l.StartsWith("\"Blob\"")).TakeWhile(l => l.Length > 0 && !l.StartsWith("\"E")).ToList();
    Assert.True(blob.Count > 1);
    Assert.All(blob, l => Assert.True(l.Length <= 80));
    Assert.All(blob[..^1], l => Assert.EndsWith(",\\", l));
    Assert.All(blob[1..], l => Assert.StartsWith("  ", l));
}
[Fact] public void Export_NulNamedValue_IsSkippedAndReported()
{
    fake.SetValue(Contoso, "a\0b", RegValueType.Sz, Sz("x"));
    var r = Export(RegFileFormat.Regedit5, out var result);
    var s = Assert.Single(result.Skipped);
    Assert.Equal("a\0b", s.ValueName);
    Assert.Equal("The name contains a NUL character, which .reg files can't carry", s.Reason);
}
[Fact] public void Export_SubkeyDeniedMidWalk_ContinuesAndReportsIt()
    // fake.Deny(Contoso.Child("Child")); result.KeysWritten == 1; Skipped has Child with "Access denied"
[Fact] public void Export_KeyDeletedMidWalk_ContinuesAndReportsIt()
    // fake.Remove(Child) from a progress callback after the parent is written; reason "The key was deleted during the export"
[Fact] public void Export_HklmRoot_SkipsSamAndSecurityWithoutReadingThem()
    // fake has HKLM\SAM and HKLM\SECURITY; Skipped has both with "SAM and SECURITY are locked"; fake.CallsFor(HKLM\SAM) == 0
[Fact] public void Export_Cancelled_ThrowsOperationCanceled()
[Fact] public void Csv_MatchesGolden_Utf8WithBom()
    // header "Path,Name,Type,Data,LastWriteTime,ClassName"; RFC 4180 quoting; CRLF
[Theory]
[InlineData("=1+1")] [InlineData("+1")] [InlineData("-1")] [InlineData("@SUM(A1)")] [InlineData("\tx")] [InlineData("\rx")]
public void Csv_FormulaLeadingCharacter_IsPrefixedWithApostrophe(string data)
    // the Data cell for a REG_SZ with this text starts with "'"
[Fact] public void Json_MatchesGolden()
    // array of { "path", "name", "type", "data", "dataHex", "lastWriteTime", "className" }; NUL names kept with \u0000 escapes
```

Golden files are hand-written once from regedit's own export format and then compared byte for
byte; the plan's executor records in the commit message that they were checked against a regedit
export of the same values on a test machine.

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~Export"`
Expected: build error, `RegFileExporter` is not defined.

- [x] **Step 3: Implement both exporters**

- REGEDIT5: UTF-16 LE with BOM, CRLF, one blank line between keys. `REG_SZ` is quoted with `\\`
  and `\"` escapes; `REG_DWORD` is `dword:` with 8 lowercase hex digits; every other type is
  `hex:` (binary) or `hex(n):` with `n` the type code in lowercase hex (`hex(2)`, `hex(7)`,
  `hex(b)`, `hex(0)`), bytes as two lowercase digits separated by commas. Lines wrap before
  column 80 with `,\` and continue indented by two spaces, as regedit does.
- REGEDIT4: `REGEDIT4` header, no BOM, the ANSI code page (registered through
  `CodePagesEncodingProvider`). `REG_SZ` is written in that code page, and `hex(2)` and `hex(7)`
  data are converted to single-byte characters, as regedit does. A string the code page can't
  hold exactly (checked with an encoder whose fallback throws) is skipped with its reason rather
  than written with question marks.
- Both walk with `EnumerateSubKeys` and read full data with `ReadValueData`. A
  `RegistrySourceException` on a subkey adds a `SkippedItem` and the walk continues; on the
  scope's own key it propagates.
- CSV: UTF-8 with BOM, RFC 4180, the Data column from `ValueDecoder.Decode(...).Data` but with the
  full value. JSON: `Utf8JsonWriter` with
  `new JsonWriterOptions { Indented = true, NewLine = "\r\n" }`, `dataHex` always present so
  nothing is lost.
- Every exporter writes CRLF line ends on any OS (R126): `.reg` as regedit does, CSV per RFC 4180,
  JSON through `NewLine`. Nothing uses `Environment.NewLine`, so the golden tests pass on Linux.

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~Export"`
Expected: PASS.

- [x] **Step 5: Commit**

```bash
git add .gitattributes src/HiveMind.Core/Export tests/HiveMind.Core.Tests/Export
git commit -m "feat(core): export keys as .reg (REGEDIT5 and REGEDIT4), CSV and JSON"
```

---

### Task 9: ViewModels project, platform services and the command table

**Features:** UX-02 (one shortcut table), UX-06 (operation runner), groundwork for every screen.

**Files:**
- Create: `src/HiveMind.ViewModels/HiveMind.ViewModels.csproj`; `Services/IUiDispatcher.cs`,
  `IClipboard.cs`, `IFileDialogs.cs`, `INotificationService.cs`, `Notice.cs`, `IOperationRunner.cs`,
  `OperationProgress.cs`, `OperationRunner.cs`; `Commands/CommandId.cs`, `CommandDefinition.cs`,
  `CommandTable.cs`, `KeyGesture.cs`; `src/HiveMind.App/Strings/en-US/Resources.resw` (command
  labels and tooltips first; later tasks add their strings)
- Create: `tests/HiveMind.ViewModels.Tests/HiveMind.ViewModels.Tests.csproj`,
  `CommandTableTests.cs`, `OperationRunnerTests.cs`, `TestDispatcher.cs`, `EnUs.cs`
- Modify: `HiveMind.slnx`, `Directory.Packages.props` (CommunityToolkit.Mvvm at its latest stable
  version), `eng/licenses/` (its notice), `.github/workflows/ci.yml` (linux-tests runs
  `dotnet test tests/HiveMind.ViewModels.Tests -c Release`), `design/mockups/README.md` (Menus
  table: add Edit > Copy path as > reg.exe path and View > Font..., both phase 1),
  `tests/HiveMind.Policy.Tests/M1PolicyTests.cs`

**Interfaces:**
- Consumes: Tasks 1 to 8 through `HiveMind.Core`.
- Produces:
  - `IUiDispatcher { bool HasThreadAccess { get; } void Post(Action action); }`
  - `IClipboard { Task<string?> GetTextAsync(); void SetText(string text); }`
  - `public sealed record FileType(string Label, string Extension)`;
    `IFileDialogs { Task<string?> PickSaveFileAsync(string suggestedName, IReadOnlyList<FileType>
    types); Task<string?> PickOpenFileAsync(IReadOnlyList<FileType> types); }`
  - `public enum NoticeSeverity { Info, Success, Warning, Error }`;
    `public sealed record Notice(NoticeSeverity Severity, string Title, string Message,
    string? Details = null, string? ActionLabel = null, Action? Action = null)` (an Error without
    `Details` throws `ArgumentException`: every error has Copy details);
    `INotificationService { void Show(Notice notice); void Toast(Notice notice); void
    Dismiss(Notice notice); IReadOnlyList<Notice> Active { get; } }`
  - `public sealed record OperationProgress(string Title, double? Fraction, string? Detail)`;
    `IOperationRunner { Task<T> RunAsync<T>(string title, Func<IProgress<OperationProgress>,
    CancellationToken, T> work); IReadOnlyList<RunningOperation> Running { get; } }`;
    `OperationRunner : IOperationRunner` (`OperationRunner(IUiDispatcher, INotificationService,
    TimeProvider, Func<string, string> localize)`; its toast text comes through `localize`, the
    function Task 12's `ShellServices.Localize` carries, R122); `RunningOperation` with `Title`,
    `Progress`, `IsBackground`, `Cancel()`, `SendToBackground()`.
  - `public enum KeyModifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }` (flags);
    `public sealed record KeyGesture(string Key, KeyModifiers Modifiers)`. `Key` holds a
    `Windows.System.VirtualKey` member name (`Delete`, `Left`, `F5`, `P`, `Number1`, `Multiply`),
    so the App binds with `Enum.Parse<VirtualKey>(Key)`. `ToString()` gives the text tooltips and
    the palette show, as the mockups' Menus table writes it: `Ctrl+Shift+P`, `Alt+Left`, `Ctrl+1`,
    `Num *`, `Del` (R127).
  - Test helpers in `tests/HiveMind.ViewModels.Tests`: `TestDispatcher : IUiDispatcher` with
    `int UiThreadId` and `Task DrainAsync()`; `EnUs` with `static string Get(string key)`.
  - `public enum CommandId` with one member per M1 command: `NewTab, CloseTab, Export, ExportReg,
    ExportCsv, ExportJson, Exit, CopyPath, CopyPathShort, CopyPathFull, CopyPathPowerShell,
    CopyPathRegHeader, CopyPathNative, CopyPathRegExe, ToggleInspector, ToggleStatusBar,
    ToggleExpertMode, Columns, Font, DensityCompact, DensityComfortable, ThemeSystem, ThemeLight,
    ThemeDark, View64, View32, ExpandAllBelow, Refresh, Back, Forward, Parent, AddressBar,
    CommandPalette, NextTab, PreviousTab, SourcesThisPc, AddFavorite, RemoveFavorite,
    OrganizeFavorites, ImportRegeditFavorites, Favorite1` to `Favorite9`, `Settings,
    KeyboardShortcuts, ShowTipsAgain, HelpTopics, About`.
  - `public sealed record CommandDefinition(CommandId Id, string Menu, string? Submenu,
    string LabelKey, string TooltipKey, KeyGesture? Gesture, KeyGesture? AlternateGesture,
    bool InPalette)`.
  - `public static class CommandTable` with `IReadOnlyList<CommandDefinition> All`,
    `CommandDefinition Get(CommandId id)`, `CommandDefinition? FindByGesture(KeyGesture gesture)`,
    `string TooltipFor(CommandId id, Func<string, string> localize)` (`"Back (Alt+Left)"`).
    Menu order is the Menus table's order. Gestures: those in the Menus table for these items,
    plus `Alt+D` as the address bar's alternate. `Ctrl+F`, `F3`, `Ctrl+K`, `Ctrl+Z`, `Ctrl+Y`, `F2`,
    `Del`, `Ctrl+C`, `Ctrl+V` and `Ctrl+Shift+Enter` stay unbound until their milestone.

- [x] **Step 1: Write the failing tests**

```csharp
[Fact] public void NoTwoCommandsShareAGesture() =>
    Assert.Empty(CommandTable.All.SelectMany(c => new[] { c.Gesture, c.AlternateGesture }).OfType<KeyGesture>()
        .GroupBy(g => g).Where(g => g.Count() > 1));
[Theory]
[InlineData("F", KeyModifiers.Ctrl)] [InlineData("F3", KeyModifiers.None)] [InlineData("K", KeyModifiers.Ctrl)]
[InlineData("Z", KeyModifiers.Ctrl)] [InlineData("F2", KeyModifiers.None)] [InlineData("Delete", KeyModifiers.None)]
public void LaterMilestoneGestures_AreUnbound(string key, KeyModifiers m) =>
    Assert.Null(CommandTable.FindByGesture(new KeyGesture(key, m)));
[Fact] public void TooltipFor_Back_IsBackAltLeft() =>
    Assert.Equal("Back (Alt+Left)", CommandTable.TooltipFor(CommandId.Back, EnUs.Get));
[Fact] public void KeyGesture_DeleteKey_ShowsAsDel()
{
    Assert.Equal("Del", new KeyGesture("Delete", KeyModifiers.None).ToString());
    Assert.Equal("Num *", new KeyGesture("Multiply", KeyModifiers.None).ToString());
}
[Fact] public void EveryLabelAndTooltip_ExistsInEnUsResw()
[Fact] public void EveryTooltip_IsAtMost25Words()
[Fact] public void EveryPhase1MenuRow_IsInTheTableOrListedForALaterMilestone()
    // parses design/mockups/README.md; the test holds the M2 and M3 rows by name
[Fact] public void NoCommandOffersElevation()   // R89: no "administrator", "elevat" or "Drop admin rights" label in M1
[Fact] public void Notice_ErrorWithoutDetails_Throws()
[Fact] public async Task RunAsync_RunsWorkOffTheUiThread_AndReturnsItsResult()
[Fact] public async Task RunAsync_Cancel_ThrowsOperationCanceled_AndRemovesTheOperation()
[Fact] public async Task RunAsync_BackgroundOperationFinishes_PostsSuccessToast()
```

In `M1PolicyTests`: `ViewModels_ReferencesNeitherInteropNorWinUI` (reads the csproj and the
`project.assets.json`: no `HiveMind.Interop`, `Microsoft.WindowsAppSDK*` or `Microsoft.Windows.SDK.NET`).

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release`
Expected: build error, `CommandTable` is not defined.

- [x] **Step 3: Create the project and implement**

`HiveMind.ViewModels.csproj` targets `net10.0`, references `HiveMind.Core` and
`CommunityToolkit.Mvvm`, and carries the shared analyzers. `EnUs.Get` in the tests reads the
`.resw` with `XDocument` through `RepoFiles`; ViewModel tests from here on pass it as the localize
function and compare shown text with `EnUs.Get(key)`, never an English literal (R122). The runner
shows progress only after 500 ms, so quick operations don't flash.

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release` and
`dotnet test tests/HiveMind.Policy.Tests -c Release`
Expected: PASS. Then `pwsh -File eng/Invoke-LicenseGate.ps1` passes with the new package.

- [x] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels src/HiveMind.App/Strings tests/HiveMind.ViewModels.Tests tests/HiveMind.Policy.Tests HiveMind.slnx Directory.Packages.props eng/licenses .github/workflows/ci.yml design/mockups/README.md
git commit -m "feat(viewmodels): add the ViewModels project, platform services and command table"
```

---

### Task 10: The registry tree

**Features:** NAV-01 (lazy, virtualized, badges), VIEW-08 (timestamps in the tree), SEC-06 (lock),
carried-in R72 (expanding never blocks the UI).

**Files:**
- Create: `src/HiveMind.ViewModels/Tree/TreeViewModel.cs`, `TreeRowViewModel.cs`
- Test: `tests/HiveMind.ViewModels.Tests/TreeViewModelTests.cs`

**Interfaces:**
- Consumes: `IRegistrySource`, `KeyAttributes`, `KeyAccess`, `ProtectedHives`, `Wow64Keys`,
  `RegistryNames.ForDisplay`, `IUiDispatcher`, `OperationProgress`.
- Produces:
  - `TreeViewModel(IRegistrySource source, IUiDispatcher dispatcher, RegistryBitness bitness,
    int expandAllLimit, Func<string, string> localize)` (R122, R149; a limit below 1 means
    10,000, R147) with `const int BatchSize = 256`, `ObservableCollection<TreeRowViewModel>
    Rows` (the flattened visible rows, starting with the source's roots), `TreeRowViewModel?
    Selected`, `bool ShowTimestamps`, `Task ExpandAsync(TreeRowViewModel row, CancellationToken
    cancellationToken = default)`, `void Collapse(TreeRowViewModel row)`,
    `Task<TreeRowViewModel?> RevealAsync(RegistryPath path, CancellationToken cancellationToken =
    default)`, `Task<int> ExpandAllBelowAsync(TreeRowViewModel row, IProgress<OperationProgress>?
    progress, CancellationToken cancellationToken)` (returns keys expanded),
    `Task RefreshAsync(TreeRowViewModel row)`, `void OnRowRealized(TreeRowViewModel row)`.
  - `TreeRowViewModel` with `RegistryPath Path`, `string DisplayName`, `int Depth`, `bool
    IsExpanded`, `bool? HasChildren` (null until known), `bool IsLoading`, `KeyAccess Access`,
    `KeyAttributes Flags`, `Wow64Status Wow64`, `DateTimeOffset? LastWriteTime`, `bool
    ChangedExternally`, `string AutomationName`.

- [x] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Expand_PostsFirstBatchBeforeEnumerationEnds()
    // fake with 10,000 children and EnumerateDelayPerKey = 50 microseconds; after the first Post,
    // Assert.InRange(tree.Rows.Count - 1, TreeViewModel.BatchSize, 9_999) and row.IsLoading is true
[Fact] public async Task Expand_10000Children_AllRowsArriveInOrder()
[Fact] public async Task Expand_NeverCallsTheSourceOnTheUiThread()
    // Assert.Equal(0, fake.CallsOnThread(dispatcher.UiThreadId))
[Fact] public async Task Expand_SortsOrdinalIgnoreCase()
[Fact] public async Task Expand_DeniedKey_RowShowsLock_NoException()
    // Access == KeyAccess.Denied, HasChildren == false
[Fact] public void ProtectedKey_IsLocked_AndNeverQueried()
    // HKLM\SAM row: Access == KeyAccess.Locked; fake.CallsFor(HKLM\SAM) == 0 after OnRowRealized and ExpandAsync
[Fact] public async Task RealizeRow_ChildDeletedAfterListing_RowIsRemoved()
[Fact] public async Task RealizeRow_ChildDeniedAfterListing_RowShowsLock()
[Fact] public async Task RealizeRow_FlagsBecomeBadges()
    // Volatile, SymbolicLink and HiveRoot flags; AutomationName is built from EnUs.Get keys
    // (R149); en-US "Run, collapsed, level 4, volatile"
[Fact] public async Task RealizeRow_NulName_DisplaysU2400()
[Fact] public async Task ShowTimestamps_RowsCarryLastWriteTime()
[Fact] public async Task Reveal_DeepPath_ExpandsAncestorsAndSelects()
[Fact] public async Task Reveal_MissingPath_ReturnsNearestExistingAncestorSelected()
[Fact] public async Task ExpandAllBelow_StopsAtLimit_AndReturnsTheCount()
    // limit 100 on a fake with 500 keys below: returns 100
[Fact] public async Task ExpandAllBelow_Cancel_LeavesNoRowLoading()
[Fact] public async Task Collapse_RemovesDescendantRowsOnly()
[Fact] public async Task Wow6432NodeRow_In64BitView_IsMarkedWow64Node()
```

`TestDispatcher` (Task 9) runs posted actions on one dedicated thread and exposes `UiThreadId` and
`Task DrainAsync()`.

- [x] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~TreeViewModel"`
Expected: build error, `TreeViewModel` is not defined.

- [x] **Step 3: Implement**

Expansion enumerates on the thread pool, sorts each batch into place with
`StringComparer.OrdinalIgnoreCase`, and posts `BatchSize` rows at a time, so the first rows appear
long before a 10,000-key enumeration ends. `OnRowRealized` queues a background `QueryKey` for rows
the view actually shows, which fills `HasChildren`, flags and badges; nothing queries rows that
are never shown. A newer expand or collapse of the same row cancels the older one.

- [x] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~TreeViewModel"`
Expected: PASS.

- [x] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels/Tree tests/HiveMind.ViewModels.Tests
git commit -m "feat(viewmodels): add the lazy, batched registry tree"
```

---

### Task 11: The value list

**Features:** VIEW-01 (columns), VIEW-02 (filter-as-you-type), VIEW-03 (decoded column), VIEW-06
(Simple and Expert mode).

**Files:**
- Create: `src/HiveMind.ViewModels/Values/ValueListViewModel.cs`, `ValueRowViewModel.cs`,
  `ValueColumn.cs`
- Test: `tests/HiveMind.ViewModels.Tests/ValueListViewModelTests.cs`

**Interfaces:**
- Consumes: `IRegistrySource.ReadValues`, `ValueDecoder`, `IIndirectStringResolver`, `UiMode`.
- Produces:
  - `public enum ValueColumn { Name, Type, Data, Decoded, Size, LastWrite, Note }`.
  - `ValueListViewModel(IRegistrySource source, IUiDispatcher dispatcher,
    IIndirectStringResolver? resolver, Func<string, string> localize)` (R122, R128) with `Task LoadAsync(RegistryPath key, RegistryBitness
    bitness, DateTimeOffset? keyLastWrite, CancellationToken cancellationToken = default)`,
    `ObservableCollection<ValueRowViewModel> Rows`, `IReadOnlyList<ValueEntry> Entries`,
    `string FilterText`, `ValueColumn SortColumn`, `bool SortDescending`, `UiMode Mode`,
    `IReadOnlyList<ValueColumn> VisibleColumns`, `ValueRowViewModel? Selected`,
    `string? EmptyStateText`, `Notice? LoadProblem`.
  - `ValueRowViewModel` with `string Name` (display form; `Values_DefaultName` for the default
    value), `string TypeName`, `string Data`, `string? Decoded`, `long Size`,
    `DateTimeOffset? LastWrite`, `string? Note` (the M4 guide note, empty in M1),
    `string? DataNote` (the decoder's note, worded from `NoteKind`; R128), `bool IsDefault`,
    `bool IsMalformed`, `string AutomationName` (includes `DataNote` when there is one).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Load_KeyWithoutDefault_AddsDefaultRowValueNotSet()
    // first row: (EnUs.Get("Values_DefaultName"), "REG_SZ", EnUs.Get("Values_ValueNotSet"));
    // en-US "(Default)" and "(value not set)"
[Fact] public async Task Load_DefaultFirst_ThenNamesOrdinalIgnoreCase()
[Fact] public void Columns_SimpleMode_NameTypeData()
    // Assert.Equal([ValueColumn.Name, ValueColumn.Type, ValueColumn.Data], vm.VisibleColumns)
[Fact] public void Columns_ExpertMode_AddsDecodedSizeLastWrite_NeverNote()
[Fact] public async Task Filter_MatchesNameOrDataIgnoringCase()
[Fact] public async Task Filter_NoMatches_EmptyStateSaysSo()
    // string.Format(CultureInfo.CurrentCulture, EnUs.Get("Values_NoMatches"), "xyz", 12);
    // en-US "No values match \"{0}\". Clear the filter to see all {1}."
[Fact] public async Task Load_EmptyKey_EmptyStatePointsToSubkeys()
    // string.Format(CultureInfo.CurrentCulture, EnUs.Get("Values_NoValues"), 3);
    // en-US "This key has no values. Its {0} subkeys are in the tree."
[Fact] public async Task Sort_BySizeDescending()
[Fact] public async Task Load_AccessDenied_SetsLoadProblem_NoException()
[Fact] public async Task Load_CalledTwiceQuickly_OnlyTheLastKeyIsShown()
[Fact] public async Task Load_LastWriteColumn_IsTheKeysLastWriteTime()
[Fact] public async Task Load_MalformedValue_RowIsMarked()
    // a 3-byte REG_DWORD: IsMalformed; DataNote == string.Format(CultureInfo.CurrentCulture,
    // EnUs.Get("Values_Note_Malformed"), "REG_DWORD", 3); en-US "Malformed: {0} with {1:N0} bytes"
[Theory]
[InlineData(ValueNoteKind.Truncated, "Values_Note_Truncated")]
[InlineData(ValueNoteKind.NotResolved, "Values_Note_NotResolved")]
[InlineData(ValueNoteKind.NotNulTerminated, "Values_Note_NotNulTerminated")]
[InlineData(ValueNoteKind.MissingFinalEmptyString, "Values_Note_MissingFinalEmptyString")]
public async Task Load_DataNote_ComesFromResources(ValueNoteKind kind, string resourceKey)
    // DataNote is built from EnUs.Get(resourceKey), never from DecodedValue.Note; Truncated's
    // en-US text "Showing the first {0:N0} of {1:N0} bytes" takes Preview.Length and DataLength
[Fact] public async Task Load_MultiString_DecodedSummaryComesFromResources()
    // Decoded == string.Format(CultureInfo.CurrentCulture, EnUs.Get("Values_MultiStringSummary"),
    // 2, "a | b c"); en-US "{0} items: {1}"
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~ValueListViewModel"`
Expected: build error, `ValueListViewModel` is not defined.

- [ ] **Step 3: Implement**

Decoding runs on the thread pool with the values; the list holds previews only. Last write shows
the containing key's time because the registry keeps no per-value time; the column header's
tooltip says so. Note stays empty until GUIDE-07 (M4). The filter has no shortcut in M1 (overview,
M3 note). Every shown string comes through `localize`, including the default row and the decoder's
notes, which are worded from `ValueDecoder`'s `NoteKind`, the `ValueEntry` and the type name; the
English `DecodedValue.Note` is never shown (R128). Add each new key to the en-US `.resw` with a
comment.
R150 settles the rest: the default row stays first under every sort, counts count `Entries`
only, a count of one has its own empty-state strings, and rows arrive at most 256 at a time.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~ValueListViewModel"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels/Values tests/HiveMind.ViewModels.Tests
git commit -m "feat(viewmodels): add the value list with filter and display modes"
```

---

### Task 12: Address bar, navigation history and key tabs

**Features:** NAV-03 (breadcrumbs, siblings, autocomplete, path history), NAV-04 (paste anything,
clipboard chip), NAV-05 (back, forward, parent, history), NAV-08 (bitness per tab).

**Files:**
- Create: `src/HiveMind.ViewModels/Address/AddressBarViewModel.cs`,
  `src/HiveMind.ViewModels/Shell/NavigationHistory.cs`, `KeyTabViewModel.cs`, `ShellServices.cs`,
  `HostInfo.cs`
- Test: `tests/HiveMind.ViewModels.Tests/AddressBarViewModelTests.cs`,
  `NavigationHistoryTests.cs`, `KeyTabViewModelTests.cs`, `TestServices.cs` (builds a
  `ShellServices` from fakes and temp-folder stores)

**Interfaces:**
- Consumes: Tasks 2, 3, 6, 7, 9, 10, 11; `IAuditSink`, `INotificationService`, `IClipboard`.
- Produces:
  - `public sealed record HostInfo(bool IsElevated, bool InstallFolderAdminOnly,
    string? InstallFolderProblem, DataRootInfo DataRoot, string? DataVolumeFileSystem,
    string UserSid)`. ViewModels can't see Interop types, so the App copies Task 15's verdict in.
    `DataVolumeFileSystem` is read only through Core's `FileSystemProblems.Describe` (Task 15),
    never matched against FAT names in a ViewModel (R127).
  - `public sealed record ShellServices(IRegistrySource Source, IUiDispatcher Dispatcher,
    IClipboard Clipboard, IFileDialogs FileDialogs, INotificationService Notices,
    IOperationRunner Operations, IAuditSink Audit, SettingsStore Settings, FavoritesStore
    Favorites, SessionStore Session, IIndirectStringResolver? Resolver, HostInfo Host,
    Func<string, byte[]> ExportRecoveryKey, Func<string, string> Localize, TimeProvider Time)`.
    Later milestones add their services to it. `Localize` maps a `.resw` key to its text: the App
    wires the `.resw` loader, `TestServices` passes `EnUs.Get`. Every ViewModel that shows text
    (status bar, details, audit, toasts, dialogs) takes its strings through it (R122).
  - `NavigationHistory` with `const int Capacity = 100`, `void Push(RegistryPath path)`,
    `bool CanGoBack`, `bool CanGoForward`, `RegistryPath? Back()`, `RegistryPath? Forward()`,
    `IReadOnlyList<RegistryPath> Entries`.
  - `public sealed record BreadcrumbSegment(string Text, RegistryPath Path)`;
    `public sealed record ClipboardChip(string Text, PathParseResult Target)`.
  - `AddressBarViewModel(IRegistrySource source, string currentUserSid)` with
    `const int MaxSuggestions = 50`, `const int MaxPathHistory = 50`, `string Text`,
    `IReadOnlyList<BreadcrumbSegment> Segments`, `Task<IReadOnlyList<string>>
    GetSuggestionsAsync(string text, RegistryBitness bitness, CancellationToken
    cancellationToken)`, `Task<IReadOnlyList<string>> GetSiblingsAsync(BreadcrumbSegment segment,
    RegistryBitness bitness, CancellationToken cancellationToken)`, `IReadOnlyList<string>
    PathHistory`, `void Remember(RegistryPath path)`, `ClipboardChip? Chip`,
    `Task CheckClipboardAsync(IClipboard clipboard)`.
  - `KeyTabViewModel(ShellServices services, RegistryBitness bitness)` with `TreeViewModel Tree`,
    `ValueListViewModel Values`, `AddressBarViewModel Address`, `NavigationHistory History`, `RegistryBitness Bitness`, `RegistryPath? CurrentKey` (null means
    "This PC"), `string Title`, `Task NavigateAsync(RegistryPath path, string? valueName = null,
    bool addToHistory = true)`, `Task<bool> NavigateToTextAsync(string text)`,
    `Task GoBackAsync()`, `Task GoForwardAsync()`, `Task GoToParentAsync()`,
    `Task SetBitnessAsync(RegistryBitness bitness)`, `Task RefreshAsync()`,
    `void CopyPath(PathFormat? format = null)` (its body arrives in Task 14). Task 13 adds
    `KeyDetailsViewModel Details`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Contoso")]
[InlineData(@"HKLM:\SOFTWARE\Contoso")]
[InlineData(@"reg query ""HKLM\SOFTWARE\Contoso"" /v Start")]
public async Task NavigateToText_AnySyntax_ReachesTheKey(string text)
[Fact] public async Task NavigateToText_ValueName_SelectsTheValue()
[Fact] public async Task NavigateToText_MissingPath_OffersNearestExistingParent()
    // Warning notice; Message == EnUs.Get("Navigate_KeyMissing") with the typed path filled in
    // (en-US "... doesn't exist"); ActionLabel ==
    // string.Format(EnUs.Get("Navigate_GoToParent"), @"HKLM\SOFTWARE") (en-US "Go to {0}")
[Fact] public async Task NavigateToText_NotAPath_ReturnsFalse_ShowsFormatHint()
[Fact] public async Task BackForwardParent_Work_AndUpdateCanGoFlags()
[Fact] public void History_KeepsAtMost100()
[Fact] public async Task Suggestions_PrefixIgnoringCase_AtMost50()
[Fact] public async Task Siblings_ListTheSegmentsParentsChildren()
[Fact] public void PathHistory_MostRecentFirst_AtMost50_NoDuplicates()
[Fact] public async Task ClipboardChip_AppearsForARegistryPath_NotForOtherText()
[Fact] public async Task ClipboardChip_Over64KiBOfText_IsIgnored()
[Fact] public async Task Navigate_Default_RecordsNothing_VerboseAudit_RecordsNavigation()
[Fact] public async Task SetBitness32_ReloadsTheTreeInThe32BitView()
[Fact] public async Task Navigate_NeverCallsTheSourceOnTheUiThread()
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~AddressBar|FullyQualifiedName~NavigationHistory|FullyQualifiedName~KeyTab"`
Expected: build error, `NavigationHistory` is not defined.

- [ ] **Step 3: Implement**

`NavigateAsync` reveals the key in the tree, loads values and details, pushes history, remembers
the path, updates `Title` (the leaf name) and records `JournalAction.Navigation` with
`AuditKinds.Navigate` (the sink drops it unless Verbose audit is on). A missing key reveals the
nearest existing ancestor and shows the Warning notice.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels/Address src/HiveMind.ViewModels/Shell tests/HiveMind.ViewModels.Tests
git commit -m "feat(viewmodels): add the address bar, navigation history and key tabs"
```

---

### Task 13: Key details, security indicators and change watching

**Features:** VIEW-04 (key details), VIEW-05 (security indicators), NAV-09 (auto-refresh and the
"changed externally" badge).

**Files:**
- Create: `src/HiveMind.ViewModels/Details/KeyDetailsViewModel.cs`, `WatchCoordinator.cs`
- Modify: `src/HiveMind.ViewModels/Shell/KeyTabViewModel.cs` (adds `KeyDetailsViewModel Details`
  and wires watching), Task 10 and 11
  ViewModels (`ChangedExternally`)
- Test: `tests/HiveMind.ViewModels.Tests/KeyDetailsViewModelTests.cs`,
  `WatchCoordinatorTests.cs`

**Interfaces:**
- Consumes: `IRegistrySource.QueryKey`, `GetSecuritySummary`, `Watch`; `SourceCapabilities`.
- Produces:
  - `KeyDetailsViewModel(IRegistrySource source, IUiDispatcher dispatcher,
    Func<string, string> localize)` (the tab passes `ShellServices.Localize`; R122) with
    `Task LoadAsync(RegistryPath key, RegistryBitness bitness, IReadOnlyList<ValueEntry> values,
    CancellationToken cancellationToken = default)`, `KeyDetails? Details`, `long TotalDataSize`,
    `IReadOnlyList<string> FlagTexts`, `string? Wow64Text`, `bool ShowSecurity`,
    `string? OwnerText`, `string? AccessText`, `string? InheritanceText`, `bool IsLocked`.
  - `WatchCoordinator(IRegistrySource source, IUiDispatcher dispatcher)` with
    `const int MaxWatchedKeys = 64`, `void SetVisible(IReadOnlyList<RegistryPath> keys,
    RegistryBitness bitness)`, `event Action<RegistryPath>? KeyChanged`, `int WatchedCount`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Load_ShowsCountsClassLastWriteAndTotalSize()
[Fact] public async Task Load_FlagTexts()
    // each compared with EnUs.Get (R122); en-US: Volatile -> "Volatile: gone at restart";
    // SymbolicLink -> "Link to {0}" with \REGISTRY\MACHINE\SYSTEM\ControlSet001;
    // VirtualizationEnabled -> "Virtualization: on"
[Theory]
[InlineData(KeyAccess.ReadWrite, "Details_Access_ReadWrite")]
[InlineData(KeyAccess.ReadOnly, "Details_Access_ReadOnly")]
public async Task Load_AccessText(KeyAccess access, string resourceKey)
    // Assert.Equal(EnUs.Get(resourceKey), vm.AccessText); en-US ReadWrite "You can read and
    // change this key", ReadOnly "You can read this key but not change it"
[Fact] public async Task Load_Locked_NeverCallsTheSource()
    // AccessText == EnUs.Get("Details_Access_Locked"); en-US "Locked: SAM and SECURITY hold
    // account secrets, so HiveMind never reads them"
[Fact] public async Task Load_SourceWithoutSecurity_HidesTheSecuritySection()
[Fact] public void Watch_AtMost64Keys_LatestVisibleWin()
[Fact] public async Task Watch_Change_RaisesKeyChangedOnTheUiThread()
[Fact] public async Task KeyChanged_SetsBadge_KeepsSelectionAndFocus()
    // tab test: values reload; Selected value name unchanged; tree row ChangedExternally == true
[Fact] public async Task Refresh_ClearsTheBadge()
[Fact] public async Task Reselect_ClearsTheBadge()
[Fact] public void SetVisible_DisposesWatchesNoLongerVisible()
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~KeyDetails|FullyQualifiedName~WatchCoordinator"`
Expected: build error, `KeyDetailsViewModel` is not defined.

- [ ] **Step 3: Implement**

The tab tells the coordinator which keys are visible (the current key and the expanded rows on
screen); the coordinator keeps the 64 most recent and disposes the rest. A change refreshes values
in place, keeps the selection by name, never moves focus, and sets `ChangedExternally` until F5 or
until the user selects the key again.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels tests/HiveMind.ViewModels.Tests
git commit -m "feat(viewmodels): add key details, security indicators and change watching"
```

---

### Task 14: Copy path, favorites and the command palette

**Features:** NAV-06 (favorites, regedit import, JSON import and export, hotkeys), NAV-07 (copy
path as), NAV-11 (command palette).

**Files:**
- Create: `src/HiveMind.ViewModels/Favorites/FavoritesViewModel.cs`, `RegeditFavoritesImporter.cs`,
  `src/HiveMind.ViewModels/Palette/CommandPaletteViewModel.cs`, `FuzzyMatcher.cs`
- Modify: `src/HiveMind.ViewModels/Shell/KeyTabViewModel.cs` (`CopyPath`)
- Test: `tests/HiveMind.ViewModels.Tests/CopyPathTests.cs`, `FavoritesViewModelTests.cs`,
  `CommandPaletteTests.cs`

**Interfaces:**
- Consumes: `PathFormatter`, `FavoritesStore`, `Favorite`, `IAuditSink`, `IFileDialogs`,
  `CommandTable`.
- Produces:
  - `RegeditFavoritesImporter` with `const string FavoritesKey =
    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\Favorites"` and
    `static (IReadOnlyList<Favorite> Imported, int Skipped) Read(IRegistrySource source)`.
  - `FavoritesViewModel(FavoritesStore store, IAuditSink audit, INotificationService notices,
    IFileDialogs dialogs)` with `ObservableCollection<Favorite> Items`, `Favorite Add(RegistryPath
    path, string? name = null)`, `void Remove(string id)`, `void Update(Favorite favorite)`,
    `Favorite? ForHotkey(int hotkey)`, `Task ImportRegeditAsync(IRegistrySource source)`,
    `Task ExportJsonAsync()`, `Task ImportJsonAsync()`.
  - `public static class FuzzyMatcher { int? Score(string query, string candidate); }` (null is
    no match; prefix beats word start beats subsequence).
  - `public sealed record PaletteItem(string Label, string? GestureText, CommandId? Command,
    Favorite? Favorite, bool IsEnabled)`; `CommandPaletteViewModel(Func<CommandId, bool>
    canExecute, FavoritesViewModel favorites, Func<string, string> localize)` with `string Query`,
    `IReadOnlyList<PaletteItem> Results`, `PaletteItem? Selected`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void CopyPath_Default_UsesTheAbbreviationSetting()
    // UseAbbreviations true -> "HKLM\SOFTWARE\Contoso"; false -> "HKEY_LOCAL_MACHINE\SOFTWARE\Contoso"
[Fact] public void CopyPath_IsNotJournaled()   // audit.Records is empty: a path is not value data
[Fact] public async Task RegeditImport_ReadsValues_SkipsUnparseable()
    // "Services" = "Computer\HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", "Bad" = "nonsense":
    // one imported, Skipped == 1, notice "Imported 1 favorite from regedit. 1 entry wasn't a registry path."
[Fact] public async Task RegeditImport_NoFavoritesKey_SaysNoneFound()
[Fact] public async Task RegeditImport_IsJournaledAsConfiguration()
[Fact] public async Task ExportJson_IsJournaledAsDataMovement_WithDestination()
[Fact] public void Add_SamePathTwice_KeepsOne()
[Fact] public void ForHotkey_ReturnsTheFavorite()
[Fact] public void FuzzyMatcher_PrefixBeatsWordStartBeatsSubsequence()
{
    Assert.True(FuzzyMatcher.Score("tab", "Tab next") > FuzzyMatcher.Score("tab", "New tab"));
    Assert.True(FuzzyMatcher.Score("tab", "New tab") > FuzzyMatcher.Score("tab", "Toggle status bar"));
    Assert.Null(FuzzyMatcher.Score("tab", "Exit"));
}
[Fact] public void Palette_ListsCommandsWithGestures_AndFavorites()
[Fact] public void Palette_DisabledCommand_IsShownDisabled()
```

The NUL-name test, `CopyPath_NulName_EveryFormatDisabled_WithReason`, is Task 16's: that task owns
`CanExecute` and `DisabledReason` (R127).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~CopyPath|FullyQualifiedName~Favorites|FullyQualifiedName~CommandPalette"`
Expected: build error, `FavoritesViewModel` is not defined.

- [ ] **Step 3: Implement**

The regedit import only reads, through `IRegistrySource`, and never writes regedit's key. The
palette shows every `InPalette` command and every favorite, ranked by `FuzzyMatcher`, ties broken
by label.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels tests/HiveMind.ViewModels.Tests
git commit -m "feat(viewmodels): add copy path, favorites and the command palette"
```

---

### Task 15: Install-folder audit, elevation status and the elevated-session banner

**Features:** PRIV-05 (elevated-session banner and status bar); carried-in OR1 / R84 and OR11
(admin-only folder, final path, no reparse points); OR19 (FAT and exFAT).

**Files:**
- Create (namespace `HiveMind.Interop.Platform`; R127):
  `src/HiveMind.Interop/Platform/InstallFolderAudit.cs`, `InstallFolderVerdict.cs`,
  `ElevationStatus.cs`, `VolumeInfo.cs`; `src/HiveMind.Core/Platform/FileSystemProblems.cs`;
  `src/HiveMind.ViewModels/Shell/StatusBarViewModel.cs`; `tests/HiveMind.TestKit/Junctions.cs`
  (test-only junction creation with `FSCTL_SET_REPARSE_POINT`)
- Modify: `src/HiveMind.Interop/NativeMethods.txt` (`GetVolumeInformationByHandle`,
  `GetFileInformationByHandleEx`)
- Test: `tests/HiveMind.Interop.Tests/Platform/InstallFolderAuditTests.cs`,
  `tests/HiveMind.Core.Tests/Platform/FileSystemProblemsTests.cs`,
  `tests/HiveMind.ViewModels.Tests/StatusBarViewModelTests.cs`

**Interfaces:**
- Consumes: `CreateFile` and `GetFinalPathNameByHandle` (already in `NativeMethods.txt`),
  `DataRootInfo`, `HostInfo` (Task 12), `EnUs` (Task 9).
- Produces:
  - `public sealed record InstallFolderVerdict(bool AdminOnly, string? Reason, string FinalPath)`;
    `public enum AuditedFolder { InstallFolder, Ancestor }`;
    `public static class InstallFolderAudit { InstallFolderVerdict Check(string directory);
    string? DaclProblem(string sddl, AuditedFolder role); }`. `DaclProblem` is the pure ACE rule
    (R118): null when the DACL passes for that role, otherwise the reason. `Check` reads each
    descriptor and calls it.
  - `namespace HiveMind.Core.Platform; public static class FileSystemProblems { string?
    Describe(string fileSystemName); }`: the `.resw` key `FileSystem_NoPermissions` for FAT,
    FAT32 and exFAT in any case, null otherwise. A pure function in Core, so `InstallFolderAudit`
    and `StatusBarViewModel` share it (R127).
  - `public static class ElevationStatus { bool IsElevated(); }` (`Environment.IsPrivilegedProcess`).
  - `public static class VolumeInfo { string GetFileSystemName(string path); }`.
  - `StatusBarViewModel(HostInfo host, Func<string, string> localize)` (the shell passes
    `ShellServices.Localize`; R122) with `string SessionText`, `Notice? ElevatedBanner`,
    `Notice? FolderWarning`, `Notice? PortableWarning`, plus the current path, value count and
    selection text the shell feeds it.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Check_DriversEtc_IsAdminOnly()
    // Path.Combine(Environment.SystemDirectory, "drivers", "etc"): AdminOnly true (R118)
[Fact] public void Check_TempFolder_IsNot_AndSaysWho()
    // Reason starts with "Users who aren't administrators can change"
[Fact] public void Check_JunctionToDriversEtc_IsNot_ReparsePoint()
    // Reason contains "reparse point"; FinalPath is the drivers\etc path
[Fact] public void Check_UncPath_IsNot()
[Fact] public void Check_MissingFolder_IsNot()
[Fact] public void DaclProblem_InheritOnlyAceOnAncestor_IsIgnored()
    // Ancestor, "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;OICIIO;FA;;;BU)": null
[Fact] public void DaclProblem_AncestorGrantsUsersDeleteChild_Fails()
    // Ancestor, "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x40;;;BU)" (FILE_DELETE_CHILD): not null
[Fact] public void DaclProblem_AncestorLetsUsersAddFolders_Passes()
    // Ancestor, "D:(A;;FA;;;SY)(A;;0x4;;;AU)" (C:\'s FILE_ADD_SUBDIRECTORY): null
[Fact] public void VolumeInfo_SystemDrive_IsNtfsOrRefs()

// tests/HiveMind.Core.Tests/Platform/FileSystemProblemsTests.cs
[Theory] [InlineData("FAT32")] [InlineData("exFAT")] [InlineData("FAT")] [InlineData("fat32")]
public void Describe_FatFamily_HasNoPermissions(string fs)
    // Assert.Equal("FileSystem_NoPermissions", FileSystemProblems.Describe(fs))
[Fact] public void Describe_Ntfs_IsNull()

// StatusBarViewModel(host, EnUs.Get); text compared with EnUs.Get (R122)
[Fact] public void NotElevated_StandardUser_NoBanner()
    // SessionText == EnUs.Get("Status_StandardUser") (en-US "Standard user");
    // ElevatedBanner == null
[Fact] public void Elevated_ShowsBannerSuggestingANormalStart()
    // SessionText == EnUs.Get("Status_Elevated") (en-US "Elevated session");
    // banner Title == EnUs.Get("Banner_Elevated_Title") (en-US "Running as administrator")
[Fact] public void Elevated_FromAFolderOthersCanChange_WarnsWithTheReason()
[Fact] public void Portable_OnFat_WarnsThatFilesAreReadableByAnyone()
    // Message == EnUs.Get(FileSystemProblems.Describe("exFAT")!)
[Fact] public void Portable_FellBack_SaysWhereDataWent()
```

- [ ] **Step 2: Run the tests to verify they fail**

Run:
`dotnet test tests/HiveMind.Interop.Tests -c Release --filter "FullyQualifiedName~InstallFolder"`,
`dotnet test tests/HiveMind.Core.Tests -c Release --filter "FullyQualifiedName~FileSystemProblems"`,
`dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~StatusBar"`
Expected: build errors, `InstallFolderAudit`, `FileSystemProblems` and `StatusBarViewModel` are
not defined.

- [ ] **Step 3: Implement**

`Check` opens the folder with `FILE_FLAG_BACKUP_SEMANTICS`, takes its final path, refuses UNC and
device paths, and walks from the final path up to the volume root (R118, clarifying R84):
- Reparse points anywhere on the given path or the final path fail.
- The install folder itself and everything inside it: any write, append, create, delete,
  `WRITE_DAC` or `WRITE_OWNER` right held by anyone other than SYSTEM (`S-1-5-18`),
  Administrators (`S-1-5-32-544`) or TrustedInstaller
  (`S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464`) fails. Inherit-only
  CREATOR OWNER (`S-1-3-0`) stays allowed: it only reaches whoever creates a child, and creating
  one already needs a right the rule forbids.
- The folders above it: only `DELETE`, `FILE_DELETE_CHILD`, `WRITE_DAC`, `WRITE_OWNER`,
  `GENERIC_WRITE` and `GENERIC_ALL` fail, and only on ACEs that apply to that folder itself;
  inherit-only ACEs are skipped. Creating a sibling folder can't replace an existing one, so
  `C:\` passes.
- Every component's owner must be SYSTEM, Administrators or TrustedInstaller.
- A volume `FileSystemProblems.Describe` names fails with that reason.

Any check that can't run means `AdminOnly` false, with the reason. Strings live in the `.resw`;
the banner suggests running normally (spec 6.6) and never offers elevation (R89).
`StatusBarViewModel` takes every string through `localize` and reads `DataVolumeFileSystem` only
through `FileSystemProblems.Describe`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 commands. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.Interop src/HiveMind.Core/Platform src/HiveMind.ViewModels/Shell
git add tests/HiveMind.TestKit/Junctions.cs tests/HiveMind.Interop.Tests/Platform
git add tests/HiveMind.Core.Tests/Platform tests/HiveMind.ViewModels.Tests
git commit -m "feat: audit the install folder and show the elevated-session banner"
```

---

### Task 16: The shell, session restore, export flow, settings and onboarding

**Features:** NAV-02 (tabs, tear-out), NAV-13 (restore), NAV-04 (`hivemind <path>`), IO-01 and
IO-02 (export flow and journaling), UX-04 (onboarding, empty states), UX-06 (long exports),
UX-11 (settings UI logic), VIEW-06 (display options).

**Files:**
- Create: `src/HiveMind.ViewModels/Shell/ShellViewModel.cs`, `OnboardingViewModel.cs`, `TeachingTipCatalog.cs`, `src/HiveMind.ViewModels/Export/
  ExportViewModel.cs`, `src/HiveMind.ViewModels/Settings/SettingsViewModel.cs`
- Test: `tests/HiveMind.ViewModels.Tests/ShellViewModelTests.cs`, `ExportViewModelTests.cs`,
  `OnboardingViewModelTests.cs`, `SettingsViewModelTests.cs`

**Interfaces:**
- Consumes: everything from Tasks 6 to 15, including `ShellServices` and `HostInfo` (Task 12).
- Produces:
  - `ShellViewModel(ShellServices services)` with `ObservableCollection<KeyTabViewModel> Tabs`,
    `KeyTabViewModel ActiveTab`, `StatusBarViewModel StatusBar`, `FavoritesViewModel Favorites`,
    `CommandPaletteViewModel Palette`, `OnboardingViewModel Onboarding`, `ExportViewModel Export`,
    `SettingsViewModel SettingsPage`, `HiveMindSettings Settings`,
    `Task InitializeAsync(IReadOnlyList<string> commandLineArgs)`, `bool CanExecute(CommandId id)`,
    `string? DisabledReason(CommandId id)` (null when enabled; text through `Localize`),
    `Task ExecuteAsync(CommandId id)`, `KeyTabViewModel NewTab(RegistryPath? path = null)`,
    `void CloseTab(KeyTabViewModel tab)`, `event EventHandler<KeyTabViewModel>? TearOutRequested`,
    `void TearOut(KeyTabViewModel tab)`, `Task FlushSessionAsync()`.
  - `public enum ExportKind { RegFile5, RegFile4, Csv, Json }`; `ExportViewModel(ShellServices
    services)` with `Task<ExportResult?> ExportAsync(ExportScope scope, ExportKind kind)`.
  - `public sealed record TeachingTip(string Id, string TitleKey, string BodyKey, string Target)`;
    `TeachingTipCatalog.All` holds M1's one tip, `inspector` (target `InspectorToggle`).
  - `OnboardingViewModel(ShellServices services, FavoritesViewModel favorites)` with `bool
    IsFirstRun`, `Task ImportRegeditFavoritesAsync()`, `void ChooseDensity(Density density)`,
    `Task<bool> BackUpRecoveryKeyAsync(string passphrase, string confirmation)`, `void Finish()`,
    `TeachingTip? NextTip()`, `void MarkTipShown(string id)`, `void ShowTipsAgain()`.
  - `SettingsViewModel(SettingsStore store, Action<HiveMindSettings> apply)` with one property per
    `HiveMindSettings` field the UI edits, and `void Save()`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Initialize_NoSession_OneTabAtThisPc()
[Fact] public async Task Initialize_RestoresTabsActiveTabBitnessAndLayout()
[Fact] public async Task Initialize_RestoredKeyGone_NearestParentAndOneNotice()
[Fact] public async Task Initialize_RestoreSessionOff_StartsFresh()
[Fact] public async Task Initialize_CommandLinePath_OpensANewActiveTabAfterRestoredOnes()
    // args ["HKLM\\SOFTWARE\\Contoso"]: Tabs.Count == restored + 1; ActiveTab.CurrentKey is Contoso
[Fact] public async Task Initialize_CommandLineNotAPath_OnlyShowsANotice()
[Fact] public async Task Initialize_CorruptSettingsOrSession_ShowsOneNoticeEach()
[Fact] public async Task Initialize_JournalRecovered_ShowsANotice()
[Fact] public void CloseLastTab_OpensAFreshTab()
[Fact] public async Task Session_SaveIsDebouncedToOneWritePerSecond()   // FakeTimeProvider
[Fact] public void TearOut_RaisesTheRequestAndRemovesTheTab()
[Fact] public async Task NextAndPreviousTab_Wrap()
[Fact] public async Task Export_WritesTheFile_JournalsDataMovement()
    // Details: "scope" = "HKEY_LOCAL_MACHINE\SOFTWARE\Contoso (with subkeys)", "format" = "REGEDIT5", "destination" = the picked path
[Fact] public async Task Export_Skipped_ToastOffersTheList()
[Fact] public async Task Export_Cancelled_DeletesThePartialFile_JournalsNothing()
[Fact] public async Task Export_UserCancelsTheDialog_DoesNothing()
[Fact] public void Onboarding_FirstRun_OffersImportDensityAndRecoveryBackup()
[Fact] public async Task Onboarding_RecoveryBackup_MismatchedConfirmation_Refused()
[Fact] public async Task Onboarding_RecoveryBackup_WritesFile_JournalsDataMovement()
[Fact] public void Tips_InspectorOnce_ThenShowTipsAgainResets()
[Fact] public void Settings_DensityChange_AppliesAndJournals()
[Fact] public void Execute_ToggleExpertMode_ChangesColumnsInEveryTab()
[Fact] public async Task CopyPath_NulName_EveryFormatDisabled_WithReason()
    // from Task 14 (R127, R133); current key Contoso\"a\0b": CanExecute is false for CopyPath
    // and every CopyPath* format, CopyPathNative included (the clipboard ends text at a NUL);
    // DisabledReason(CopyPathRegExe) == DisabledReason(CopyPathNative)
    //     == EnUs.Get("CopyPath_NameHasNul")
```

Notices, toasts and dialog text are compared with `EnUs.Get(key)`, never an English literal
(R122).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~Shell|FullyQualifiedName~Export|FullyQualifiedName~Onboarding|FullyQualifiedName~SettingsViewModel"`
Expected: build error, `ShellViewModel` is not defined.

- [ ] **Step 3: Implement**

- Exports run through `IOperationRunner`, write to `<file>.partial` and rename on success, and
  journal `DataMovement` only after the file is complete (scope, format, destination, counts;
  never value data). Export scope is the selected key, with subkeys by default.
- The session saves on every tab, key or layout change, debounced by 1 s, and on close. With
  several windows or instances, the last save wins.
- `ExecuteAsync` maps every `CommandId` to the ViewModel call; `CanExecute` is false for copy
  formats `PathFormatter.CanFormat` rejects, and for every copy format when a name in the path
  holds a NUL (R133); `DisabledReason` says why.
- `ShellViewModel`, `ExportViewModel` and `OnboardingViewModel` take every notice, toast and
  dialog string through `services.Localize` (R122).
- Onboarding explains that history lives in an encrypted journal tied to the Windows profile
  (spec 7.9), and the recovery backup goes through `ExportRecoveryKey` (Phase 0's
  `MasterKeyBackup.Export` in the App) to a file the user picks.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.ViewModels tests/HiveMind.ViewModels.Tests
git commit -m "feat(viewmodels): add the shell, session restore, export flow and onboarding"
```

---

### Task 17: The main window

**Features:** UX-01 (Fluent shell: Mica, tabs in the title bar, light, dark and high contrast,
density), UX-02 (menu bar and accelerators from `CommandTable`), NAV-02 (tabs, tear-out windows),
VIEW-06 (status bar, font, density); the views for Tasks 10 to 16.

**Files:**
- Modify: `src/HiveMind.App/HiveMind.App.csproj` (references `HiveMind.ViewModels`),
  `Program.cs`, `App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `Strings/en-US/Resources.resw`,
  `src/HiveMind.Interop/NativeMethods.txt` (`FileSaveDialog`, `FileOpenDialog`, `IFileSaveDialog`,
  `IFileOpenDialog`)
- Create: `src/HiveMind.App/Composition/AppServices.cs`, `WinUiDispatcher.cs`, `WinUiClipboard.cs`,
  `WinUiFileDialogs.cs`, `InAppNotifications.cs`; `src/HiveMind.App/Views/KeyTabView.xaml`,
  `RegistryTreeView.xaml`, `ValueListView.xaml`, `AddressBar.xaml`, `InspectorPane.xaml`,
  `StatusBar.xaml`, `NavigationPane.xaml`, `MenuBarHost.cs`;
  `src/HiveMind.App/Themes/IconGlyphs.xaml`;
  `src/HiveMind.App/Automation/TreeRowAutomationPeer.cs`, `ValueRowAutomationPeer.cs`;
  `src/HiveMind.Interop/Platform/CommonFileDialog.cs`
- Test: `tests/HiveMind.App.UITests/AppSession.cs`, `MainWindowTests.cs`

**Interfaces:**
- Consumes: `ShellViewModel`, `ShellServices` (Task 16); `CommandTable` (Task 9);
  `LiveSource.Create()`, `IndirectStringResolver` (Task 5); `DataRoot.Resolve`, `UserJournal.Open`
  (Task 6); the stores (Task 7); `InstallFolderAudit`, `ElevationStatus`, `VolumeInfo` (Task 15);
  Phase 0's `MasterKeyStore.LoadOrCreate(string, IKeyProtector)`, `DpapiKeyProtector`,
  `KeyDerivation.DeriveStoreKey(MasterKey, StoreKind.Journal)`,
  `MasterKeyBackup.Export(MasterKey, string)`.
- Produces:
  - `internal static class AppServices { static ShellServices Create(Window window, string
    appDirectory); }`. Layout under the data root: `master.key`, `journal\`, `settings.json`,
    `favorites.json`, `session.json`. It passes `<dataRoot>\journal` to `UserJournal.Open`, which
    writes its segments directly there (R127). It opens the journal before it reads or writes a
    store; when `Open` throws `JournalInUseException`, the app shows the localized message
    "HiveMind is already open for this account." and exits (R139). `Localize` is the `.resw` loader
    (`Microsoft.Windows.ApplicationModel.Resources.ResourceLoader.GetString`; R122).
  - `WinUiDispatcher(DispatcherQueue queue) : IUiDispatcher`, `WinUiClipboard : IClipboard`,
    `WinUiFileDialogs(Window window) : IFileDialogs`, `InAppNotifications : INotificationService`.
  - `public static class CommonFileDialog` in Interop with `string? PickSave(nint owner, string
    suggestedName, IReadOnlyList<(string Label, string Extension)> types)` and `string?
    PickOpen(nint owner, IReadOnlyList<(string Label, string Extension)> types)`.
    `Windows.Storage.Pickers` isn't used: it fails in an elevated process, and CI runners are
    elevated.
  - Fixed AutomationIds that the UI tests and the Defender scenario use: `TabStrip`, `MenuBar`,
    `AddressBox`, `NavigationPane`, `RegistryTree`, `ValueList`, `ValueFilter`, `InspectorPane`,
    `InspectorToggle`, `StatusBar`, `NoticeArea`.
  - Test helper `AppSession` with `static AppSession Start(params string[] args)`, `Window`,
    `Automation`, `AppSession Restart()` and `Dispose()`; `Restart` waits for the old process to
    exit before it starts the new one (R139). Once per test run it copies
    `HIVEMIND_PUBLISH_DIR` into a temp folder and adds a `HiveMind.portable` marker to the copy, so
    settings, session and journal stay in the copy. It never writes into `HIVEMIND_PUBLISH_DIR`
    (CI's "app left its folder alone" check, R57), and it deletes the copy when the run ends.

- [ ] **Step 1: Write the failing UI tests**

```csharp
[Fact] public void Launch_ShowsTabTreeValueListInspectorAndStatusBar()
[Fact] public void MenuBar_IsFileEditViewGoFavoritesToolsHelp()
[Fact] public void Menus_HoldNoLaterMilestoneItem()
    // no item named "Find...", "New", "Delete", "Rename", "Permissions...", "Load Hive...",
    // "Run as administrator", and none containing "Phase"
[Fact] public void AddressBox_CurrentVersionPath_ShowsItsValues()
    // type "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", Enter: ValueList has a row "ProductName"
[Fact] public void Tree_ExpandHklm_SamIsLockedAndHasNoChildren()
[Fact] public void Tree_RowsExposeExpandCollapseLevelAndPosition()
[Fact] public void CtrlT_OpensATab_CtrlW_ClosesIt()
[Fact] public void CtrlI_TogglesTheInspector()
[Fact] public void Relaunch_RestoresTabsAndKeys()
[Fact] public void CommandLinePath_OpensItInANewTab()        // Start(@"HKCU\Control Panel\Desktop")
[Fact] public void DarkTheme_AppliesWithoutARestart()
```

Each test starts with
`Assert.SkipUnless(OperatingSystem.IsWindows() && PublishFolder.Path is not null, ...)`. The tests
only read the live registry, and they don't assume whether the runner is elevated.

- [ ] **Step 2: Record the failing state (no local run)**

The UI tests run only in CI (R123). Record in the task report that `MainWindowTests` was written
before the implementation; that is the RED step. Don't push this step on its own (R8).
Run: `dotnet build HiveMind.slnx -c Release`.
Expected: the build succeeds with `MainWindowTests` compiled; nothing publishes or launches
`HiveMind.exe`.

- [ ] **Step 3: Implement**

- The tree is a virtualizing `ListView` over `TreeViewModel.Rows`. `TreeRowAutomationPeer`
  reports control type TreeItem, the ExpandCollapse pattern, level, position in set and size of
  set. WinUI's `TreeView` isn't used because it needs a node object for every child before
  virtualization helps.
- Icons come from `SymbolThemeFontFamily`: Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on
  Windows 10. M1 bundles no icon font. Every glyph is named once, in
  `src/HiveMind.App/Themes/IconGlyphs.xaml`, and views use only those names, so M4's icon-font
  option (R115) swaps one dictionary. Badges have text equivalents in `AutomationName`.
- `MicaBackdrop` where it is supported, the theme background otherwise. The window title stays
  `HiveMind`, so `ShellSmokeTests` keeps passing.
- Menus, accelerators and tooltips are built from `CommandTable`. A disabled item stays visible
  and its tooltip gives the reason. M1 adds no Windows App SDK component beyond WinUI. A later
  milestone that adds one also adds a launch test for it (OR28).
- Help topics opens the Help page, which Task 18 adds. The guide ships inside the app (R114).
- The value list shows a row's `DataNote` as the Data cell's tooltip, with a warning glyph when
  `IsMalformed` (R128).

- [ ] **Step 4: Build, run the non-UI tests, and let CI run the UI tests**

Run: `dotnet build HiveMind.slnx -c Release` and
`dotnet test HiveMind.slnx -c Release --no-build --filter "FullyQualifiedName!~UITests"`.
Expected: zero warnings, PASS. GREEN for `MainWindowTests` and `ShellSmokeTests` is CI's "UI
smoke tests" step after the push (R123).

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.App src/HiveMind.Interop tests/HiveMind.App.UITests
git commit -m "feat(app): build the main window over the ViewModels"
```

---

### Task 18: Dialogs, settings, onboarding and help

**Features:** NAV-06 and NAV-11 (favorites dialog, command palette); IO-01 and IO-02 (export
dialog); UX-04 (first run, the Inspector teaching tip, empty states); UX-06 (progress and
background toasts); UX-11 (settings page); UX-02 (shortcuts window); the in-app user guide
(R114).

**Files:**
- Create: `src/HiveMind.App/Views/CommandPaletteDialog.xaml`, `ExportDialog.xaml`,
  `SettingsPage.xaml`, `FavoritesDialog.xaml`, `OnboardingDialog.xaml`, `AboutDialog.xaml`,
  `ShortcutsDialog.xaml`, `OperationProgressHost.xaml`, `HelpPage.xaml`
- Create: `src/HiveMind.ViewModels/Help/GuideDocument.cs`, `GuideBlock.cs`, `HelpViewModel.cs`;
  `docs/user-guide.md` (a stub: the title and the section headings Task 22 fills in)
- Modify: `src/HiveMind.App/MainWindow.xaml(.cs)`, `Strings/en-US/Resources.resw`,
  `src/HiveMind.App/HiveMind.App.csproj` (`docs/user-guide.md` as a `Content` item linked to
  `user-guide.md`, `CopyToPublishDirectory` `PreserveNewest`)
- Test: `tests/HiveMind.App.UITests/DialogTests.cs`,
  `tests/HiveMind.ViewModels.Tests/GuideDocumentTests.cs`

**Interfaces:**
- Consumes: `CommandPaletteViewModel` and `FavoritesViewModel` (Task 14); `ExportViewModel`,
  `OnboardingViewModel`, `SettingsViewModel` and `TeachingTipCatalog` (Task 16);
  `IOperationRunner.Running` (Task 9); `HostInfo.IsElevated` (Task 12).
- Produces:
  - AutomationIds `CommandPalette`, `ExportDialog`, `SettingsPage`, `FavoritesDialog`,
    `OnboardingDialog`, `ShortcutsDialog`, `AboutDialog`, `HelpPage` and `TeachingTip_inspector`.
  - `GuideDocument.Parse(string markdown) -> GuideDocument` with `IReadOnlyList<GuideBlock>
    Blocks` and `IReadOnlyList<int> UnsupportedLines` (1-based lines the subset can't express);
    `public const int MaxBytes = 1_048_576`.
  - Blocks: `HeadingBlock(int Level, string Text, string Anchor)`,
    `ParagraphBlock(IReadOnlyList<GuideInline> Inlines)`, `ListBlock(bool Ordered,
    IReadOnlyList<IReadOnlyList<GuideInline>> Items)`, `TableBlock(IReadOnlyList<string> Header,
    IReadOnlyList<IReadOnlyList<string>> Rows)`, `CodeBlock(string Text)`. Inlines:
    `TextRun(string Text, bool Bold, bool Code)`, `LinkRun(string Text, Uri? Target, string?
    Anchor)`.
  - `HelpViewModel(HostInfo host, IClipboard clipboard)` with `GuideDocument? Guide`,
    `string? LoadError`, `Task LoadAsync(string guidePath)`, `void FollowLink(LinkRun link)`,
    `string? CopyableAddress`, `event EventHandler<Uri>? LaunchRequested` and
    `event EventHandler<string>? AnchorRequested`. The App handles `LaunchRequested` with
    `Windows.System.Launcher`.
  - `docs/user-guide.md`, which ships as `user-guide.md` in the publish root. Task 22 writes it.

- [ ] **Step 1: Write the failing UI tests**

```csharp
[Fact] public void FirstRun_ShowsOnboarding_ThenTheInspectorTipOnce()
[Fact] public void CtrlShiftP_Palette_TypeNewTab_EnterOpensATab()
[Fact] public void Export_RegFile_WritesRegedit5Header()
    // HKCU\Control Panel\Desktop to a temp file: first line "Windows Registry Editor Version 5.00"
[Fact] public void Export_LongRun_ShowsProgressAndCanBeSentToTheBackground()
[Fact] public void Settings_ChangeDensity_PersistsAcrossRestart()
[Fact] public void Favorites_AddThenCtrl1_Navigates()
[Fact] public void ShortcutsWindow_ListsEveryCommandTableGesture()
[Fact] public void About_ShowsVersionLicenseAndNoticesLink()
[Fact] public void F1_OpensTheHelpPage_FromTheAppFolder()
    // HelpPage shows the heading "HiveMind user guide", read from the portable copy's user-guide.md
```

```csharp
// GuideDocumentTests (ViewModels, runs on Linux)
[Fact] public void Parse_HeadingsParagraphsListsTablesCodeAndLinks()
[Fact] public void Parse_RawHtmlAndImages_StayText()
    // "<script>x</script>" -> one ParagraphBlock with the TextRun "<script>x</script>";
    // "![logo](logo.png)" -> a TextRun, never an image
[Fact] public void Parse_OnlyHttpsLinksGetATarget()
    // https://example.org -> Target set; http:, file:, ms-settings: and javascript: -> Target null;
    // "#keyboard-shortcuts" -> Anchor "keyboard-shortcuts", Target null
[Fact] public void Parse_LinesOutsideTheSubset_AreReported()
    // "> quote" and "<details>" -> their line numbers in UnsupportedLines
[Fact] public async Task Load_FileOverMaxBytes_SetsLoadErrorAndLeavesGuideNull()
[Fact] public async Task Load_MissingFile_SetsLoadError()
[Fact] public void FollowLink_Elevated_SetsCopyableAddressAndNeverLaunches()
[Fact] public void FollowLink_NotElevated_RaisesLaunchRequested()
[Fact] public void UserGuide_UsesOnlyTheSupportedSubset()
    // GuideDocument.Parse(docs/user-guide.md).UnsupportedLines is empty
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~GuideDocument"`.
Expected: build error, `GuideDocument` is not defined.
`DialogTests` runs only in CI (R123): record in the task report that it was written before the
implementation, as its RED step. Don't push this step on its own (R8).

- [ ] **Step 3: Implement**

- Dialogs are `ContentDialog`s, except Settings and Help (pages in the navigation pane) and the
  palette (a light-dismiss flyout at the top of the window). The export dialog offers REGEDIT5,
  REGEDIT4, CSV and JSON, plus "Include subkeys" (on by default). About lists the version,
  Apache-2.0 and `THIRD-PARTY-NOTICES`; its only contact address is
  `hivemindregedit@protonmail.com`.
- Help topics (F1) opens the Help page, which loads `user-guide.md` from the app folder (R114).
  The subset is ATX headings (levels 1 to 3), paragraphs, `-` and `1.` lists one level deep, pipe
  tables, fenced code, inline code, `**bold**` and `[text](target)` links. Anchors are GitHub's
  (lowercase, spaces to `-`, punctuation dropped), so in-page links work in the app and on
  GitHub alike.
- `HelpPage` renders blocks with `RichTextBlock` and a `Grid` per table. No WebView, no HTML and
  no images. `FollowLink` with a `Target` raises `LaunchRequested`, or, when `HostInfo.IsElevated`,
  sets `CopyableAddress` instead, which the page shows with a Copy button, so no browser starts
  elevated. A link with an `Anchor` scrolls the page; any other link does nothing.

- [ ] **Step 4: Build, run the non-UI tests, and let CI run the UI tests**

Run: `dotnet build HiveMind.slnx -c Release` and
`dotnet test HiveMind.slnx -c Release --no-build --filter "FullyQualifiedName!~UITests"`.
Expected: zero warnings, PASS, `GuideDocumentTests` included. GREEN for `DialogTests` is CI's
"UI smoke tests" step after the push (R123).

- [ ] **Step 5: Commit**

```bash
git add src/HiveMind.App src/HiveMind.ViewModels docs/user-guide.md tests/HiveMind.App.UITests tests/HiveMind.ViewModels.Tests
git commit -m "feat(app): add the dialogs, settings page, onboarding and the in-app guide"
```

---

### Task 19: Accessibility, pseudo-localization and regedit parity

**Features:** UX-03 (UIA, Axe.Windows, the pseudo-localized build); the M1 rows of the regedit
parity list (spec 10 exit criterion).

**Files:**
- Create: `eng/New-PseudoLocalization.ps1`, `tests/HiveMind.App.UITests/AccessibilityTests.cs`,
  `RegeditParityTests.cs`, `tests/HiveMind.Policy.Tests/ResourcePolicyTests.cs`
- Modify:
  - `src/HiveMind.App/HiveMind.App.csproj`: when `HiveMindPseudoLocalize` is `true`, the build
    takes its `en-US` resources from the pseudo strings it generates in `obj`.
  - `eng/Publish-HiveMind.ps1`: a `-PseudoLocalize` switch that passes
    `-p:HiveMindPseudoLocalize=true` to the app's publish. Without it nothing changes.
  - `Directory.Packages.props` and `tests/HiveMind.App.UITests/HiveMind.App.UITests.csproj`
    (`Axe.Windows`), and `eng/licenses/`.
  - `.github/workflows/ci.yml`: publish a pseudo-localized win-x64 folder and run the pseudo test
    against it, with `HIVEMIND_PSEUDO_PUBLISH_DIR` set.

**Interfaces:**
- Consumes: the AutomationIds of Tasks 17 and 18; `AppSession`.
- Produces: `eng/New-PseudoLocalization.ps1 -Source <resw> -Destination <resw>`. It wraps each
  string in `[!! ` and ` !!]`, accents its letters and pads it to 140% of its length, keeping
  `{0}`-style placeholders.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Axe_MainWindow_NoErrors()
[Fact] public void Axe_EveryDialogAndTheSettingsPage_NoErrors()
    // Config.Builder.ForProcessId(pid).Build(); ScannerFactory.CreateScanner(config).Scan(); Assert.Equal(0, output.ErrorCount)
[Fact] public void Keyboard_TabOrderReachesEveryPaneWithVisibleFocus()
[Fact] public void Pseudo_EveryVisibleLabelComesFromResources()
    // HIVEMIND_PSEUDO_PUBLISH_DIR build: every menu item, button and header Name contains "[!!";
    // also saves a screenshot of each surface to artifacts/pseudo for the truncation review
[Fact] public void Resw_EveryKeyHasACommentAndNoKeyIsUnused()          // ResourcePolicyTests
[Fact] public void Parity_Nav01_FiveRootsWithLazyTree()
[Fact] public void Parity_Nav02_SecondWindowByTearOut()
[Fact] public void Parity_Nav03_AddressBarAcceptsComputerPrefix()
[Fact] public void Parity_Nav04_PasteRegeditPathNavigates()
[Fact] public void Parity_Nav06_FavoritesAndRegeditImport()   // reads regedit's favorites key only
[Fact] public void Parity_Nav07_CopyKeyName()                  // clipboard: "HKEY_CURRENT_USER\Control Panel\Desktop"
[Fact] public void Parity_Nav13_ReopensAtTheLastKey()
[Fact] public void Parity_View06_StatusBarToggleFontAndF5()
[Fact] public void Parity_Io01_ExportRegedit5AndRegedit4()
[Fact] public void Parity_Io02_TextExportHasLastWriteTimeAndClassName()
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build HiveMind.slnx -c Release`.
Expected: build error, `AxeWindows` isn't referenced. Don't push this step on its own (R8).
`AccessibilityTests`, `RegeditParityTests` and the pseudo-localized run run only in CI (R123):
record in the task report that they were written before the implementation, as their RED step.

- [ ] **Step 3: Implement**

Fix whatever the scans and parity tests find in the Task 17 and 18 views. The UI tests never
change system settings, so 225% text scaling, high contrast, Narrator and NVDA are manual checks.
They are recorded at the Phase 1 wrap-up (the overview's exit criteria).

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build HiveMind.slnx -c Release` and
`dotnet test HiveMind.slnx -c Release --no-build --filter "FullyQualifiedName!~UITests"`.
Expected: zero warnings, PASS, `ResourcePolicyTests` included. Never publish with
`-PseudoLocalize` locally. GREEN for the UI tests and the pseudo-localized run is CI after the
push (R123).

- [ ] **Step 5: Commit**

```bash
git add eng/New-PseudoLocalization.ps1 eng/Publish-HiveMind.ps1 eng/licenses src/HiveMind.App tests/HiveMind.App.UITests tests/HiveMind.Policy.Tests Directory.Packages.props .github/workflows/ci.yml
git commit -m "test(app): add accessibility scans, the pseudo-localized build and regedit parity"
```

---

### Task 20: Portable ZIP, import audit and the Defender scenario

**Features:** UX-09 (portable ZIP); carried-in OR2 and OR3 (import audit); the M1 Defender gate
scenario (spec 10 exit criterion); OR28.

**Files:**
- Create: `eng/New-PortableZip.ps1`, `eng/release-gate/scenarios/03-browse-and-export.ps1`,
  `tests/HiveMind.App.UITests/ImportAuditTests.cs`, `PeImports.cs`
- Modify: `.github/workflows/ci.yml` (build the ZIP after signing and check it; a "Defender
  scenario 03 (portable copy)" step on the x64 `windows` job), `docs/security/threat-model.md`
  (the OR2 and OR3 rows record the audit's result)
- Unchanged: `eng/release-gate/Invoke-DefenderGate.ps1` and its test mode, which runs no scenario;
  CI still asserts an empty `scenarios` array there (R124).

**Interfaces:**
- Consumes: the publish folders; the AutomationIds `AddressBox` and `RegistryTree`.
- Produces:
  - `eng/New-PortableZip.ps1 -PublishDirectory <dir> -OutputPath <zip>`: the folder's files plus an
    empty `HiveMind.portable` at the ZIP root. The marker goes into the ZIP, never into the folder.
  - `PeImports.Read(string path) -> IReadOnlyList<string>`: normal and delay-load imports, read with
    `System.Reflection.PortableExecutable.PEReader`.
  - Scenario 03 takes `-PublishDirectory`, like 01 and 02. Through `UIAutomationClient` it opens
    `HKEY_CURRENT_USER\Control Panel\Desktop` and exports it as REGEDIT5 to a temp file. It checks
    that the first line is `Windows Registry Editor Version 5.00`, closes the app and exits 0. On
    the release VMs the gate runs it with 01 and 02 (it runs every `*.ps1` in `scenarios`).
  - The CI step "Defender scenario 03 (portable copy)", after "UI smoke tests" and before "Check
    the app left its folder alone": it copies `artifacts/publish/win-x64` under `RUNNER_TEMP`, adds
    `HiveMind.portable` to the copy (R110), runs scenario 03 directly with `-PublishDirectory`
    set to the copy, and fails on a non-zero exit code (R124).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void WindowsAppRuntimeImports_ResolveFromSystem32OrTheAppFolder()
    // every import of Microsoft.WindowsAppRuntime.dll: an API set (api-ms-*, ext-ms-*), a KnownDLL,
    // a file in the publish folder or a file in System32
[Fact] public void EveryNativeImageInThePublishFolder_ImportsResolve()
```

In CI, "Check the portable ZIP" fails unless the ZIP holds every file in the signed folder's list,
`user-guide.md` among them (R114), plus `HiveMind.portable`, and no `HiveMind-data` folder.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build HiveMind.slnx -c Release`.
Expected: build error, `PeImports` is not defined. Don't push this step on its own (R8).
`ImportAuditTests` and scenario 03 run only in CI (R123): record in the task report that they
were written before the implementation, as their RED step.

- [ ] **Step 3: Implement**

`PeImports` maps RVAs through the section table and only reads. Record OR2's import list in the
threat model row. Scenario 03 follows the structure and exit codes of scenario 01, and runs on
Windows PowerShell 5.1 and PowerShell 7.

- [ ] **Step 4: Build, run the non-UI tests, and let CI run the rest**

Run: `dotnet build HiveMind.slnx -c Release` and
`dotnet test HiveMind.slnx -c Release --no-build --filter "FullyQualifiedName!~UITests"`.
Expected: zero warnings, PASS. Never run scenario 03 or the gate locally (R123). GREEN is CI after
the push: "UI smoke tests" passes `ImportAuditTests`, "Defender scenario 03 (portable copy)"
exits 0, and both gate test-mode steps still see an empty `scenarios` array (R124).

- [ ] **Step 5: Commit**

```bash
git add eng/New-PortableZip.ps1 eng/release-gate/scenarios/03-browse-and-export.ps1 tests/HiveMind.App.UITests .github/workflows/ci.yml docs/security/threat-model.md
git commit -m "build: add the portable ZIP, the import audit and the browse-and-export scenario"
```

---

### Task 21: Benchmarks and the signed ARM64 smoke check

**Features:** the spec 12.1 budgets for M1; carried-in R72 (expanding never blocks the UI), R60 /
OR15 (the signed ARM64 smoke check) and R86 (the laptop cold-start row is the owner's).

**Files:**
- Create: `benchmarks/HiveMind.Benchmarks/NavigationCheck.cs`
- Modify: `benchmarks/HiveMind.Benchmarks/BudgetCheck.cs`, `Program.cs`,
  `HiveMind.Benchmarks.csproj` (references `HiveMind.ViewModels` and `HiveMind.Interop`) and its
  `packages.lock.json` (R6, R127), `.github/workflows/ci.yml` (the `windows-arm64-tests` job)

**Interfaces:**
- Consumes: `TreeViewModel` (Task 10) and `KeyTabViewModel` (Task 12); `LiveSource.ForRoots`
  and `LiveSource.Create` (Task 5); `TempHive` (TestKit); Phase 0's `budget` and `startup`
  commands.
- Produces: `NavigationCheck.MeasureTreeExpand()` and `NavigationCheck.MeasureNavigate()`, both
  returning Phase 0's run summaries. Both run on a `TempHive`, through a single-thread dispatcher.
  They add two `budget` rows:
  - "tree expand 10,000": the first `BatchSize` rows within 150 ms, all rows within 500 ms, and
    the longest UI-thread batch within 16 ms.
  - "navigate": within 50 ms, median of 20 runs, to a depth-8 key with 200 values.

- [ ] **Step 1: Write the failing check**

`dotnet run --project benchmarks/HiveMind.Benchmarks -c Release -- self-check` gains three cases.
Two run one new measurement once, on a 100-key `TempHive`, and fail when its row is missing from
the report. The third is the live 32-bit read moved out of Task 5 (R120): it fails unless
`LiveSource.Create().EnumerateSubKeys(HKLM\SOFTWARE, RegistryBitness.Bits32)` holds no
`WOW6432Node`. It only reads, and it skips with a note on a 32-bit OS.

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet run --project benchmarks/HiveMind.Benchmarks -c Release -- self-check`.
Expected: FAIL, "tree expand 10,000" row missing.

- [ ] **Step 3: Implement, and extend the ARM64 job**

`windows-arm64-tests` gains steps on both sides of its Test step:
- Before it: "Trust fixtures", as in the x64 job, so the `PeerVerifier` fixture tests run on
  ARM64 (R125, amending R60). If the fixtures can't be built on the ARM64 runner, drop this step
  and step 4 below; R60 stands, and the task report says why.
- After it, in order:
  1. Publish win-arm64.
  2. Create the dev certificate.
  3. Run `Invoke-DevSign.ps1` and `New-ReleaseCatalog.ps1`, then sign the catalog.
  4. "Check the trust tests ran", with the x64 job's list.
  5. Run the UI tests (`ShellSmokeTests`, `BrokerSmokeTests`, `MainWindowTests`) with
     `HIVEMIND_PUBLISH_DIR` pointing at the signed folder.

Certificates exist only on the runner.

- [ ] **Step 4: Run it to verify it passes**

Run: the Step 2 command, then
`dotnet run --project benchmarks/HiveMind.Benchmarks -c Release -- budget`.
Expected: self-check PASS. `budget` prints both new rows; they are informational and it exits 0.

- [ ] **Step 5: Commit**

```bash
git add benchmarks/HiveMind.Benchmarks .github/workflows/ci.yml
git commit -m "perf: measure tree expand and navigation; add the signed ARM64 smoke check"
```

---

### Task 22: Documentation, decision log and handoff

**Features:** closes M1. No product code.

**Files:**
- Create: `docs/benchmarks/phase-1-m1.md`, `docs/ux/manual-accessibility-checklist.md` (R146)
- Modify:
  - `docs/user-guide.md`: Task 18's stub becomes the guide. It ships in the app (R114), so it
    stays inside the Markdown subset that `UserGuide_UsesOnlyTheSupportedSubset` checks.
  - `docs/superpowers/decisions/2026-12-01-phase-1-decisions.md`: the M1 task log and the
    decisions taken while executing.
  - `docs/development.md`: the ViewModels project, `AppSession`, the pseudo-localized build and
    the new budget rows.
  - `docs/security/threat-model.md`: OR13 and OR15 closed with their tests; OR1, OR11 and OR19
    partly done in M1.
  - `docs/superpowers/plans/2026-12-01-phase-1-overview.md`: M1 done, plus any name this plan
    refined.
  - `tests/HiveMind.ViewModels.Tests/CommandTableTests.cs`.
- Test: `UserGuide_ShortcutTable_MatchesCommandTable` in `CommandTableTests`

**Interfaces:**
- Consumes: everything above.
- Produces:
  - the decision log that M2's plan starts from;
  - the benchmark page, with CI rows for win-x64 and win-arm64 and an empty "Owner laptop" row
    (R86).

- [ ] **Step 1: Write the failing test**

```csharp
[Fact] public void UserGuide_ShortcutTable_MatchesCommandTable()
    // parses the "Keyboard shortcuts" table of docs/user-guide.md; every gesture and label in CommandTable appears once
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/HiveMind.ViewModels.Tests -c Release --filter "FullyQualifiedName~UserGuide"`.
Expected: FAIL, the stub guide has no "Keyboard shortcuts" table.

- [ ] **Step 3: Write the documents**

- The user guide covers:
  - browsing, and the syntaxes the address bar accepts;
  - tabs and the 32- and 64-bit views;
  - favorites and the regedit import;
  - the copy path formats;
  - exports and settings;
  - portable mode and the data root;
  - the journal and the recovery key;
  - the keyboard shortcuts table;
  - what M1 doesn't do yet: no editing, no search, no elevation.
- The manual accessibility checklist (R146) has numbered steps for an Accessibility Insights
  FastPass, text scaling at 225%, a high-contrast theme and a Narrator walk-through. Each step
  says where the setting is, what to look for and how to undo it, and the list ends with where to
  note a fault. A person who has never used these tools finishes it in about 15 minutes.
- The decision log already holds R90 to R115 from planning (the rulings below are R93 to R110;
  R111 to R115 record the owner's answers). Task 22 checks that the task log has an entry for
  every M1 task and that every decision taken while executing is logged, R118 onward, each with
  decision, why and cost if wrong.

- [ ] **Step 4: Run it to verify it passes**

Run: the Step 2 command, then the full Workflow commands (the build and all non-UI tests).
Expected: PASS, zero warnings.

- [ ] **Step 5: Commit**

```bash
git add docs tests/HiveMind.ViewModels.Tests
git commit -m "docs: add the user guide, M1 benchmarks and the Phase 1 decision log"
```

---

## Rulings to log

These rulings were taken while writing this plan. The Phase 1 decision log records them as R93 to
R110, in this order, each with decision, why and cost if wrong.

1. **M1 declares no registry write API.** `LiveSource` opens keys with `KEY_READ` only. Cost if
   wrong: M2 adds the write declarations it needs, behind the change engine.
2. **M1 offers no elevation and starts no broker (R89).** Cost if wrong: none in M1. M2 owns the
   InfoBar "Admin edits arrive with the signed release".
3. **Exports carry no sensitive-area warning until M4**, whose packs mark sensitive values (spec
   7.9). Cost if wrong: an M1 export of a sensitive key gets no warning. SAM and SECURITY stay
   excluded regardless.
4. **Expand all below stops at `ExpandAllLimit`** (10,000, a setting). Cost if wrong: one setting.
5. **Each tab watches at most 64 keys.** Cost if wrong: a key outside those 64 shows its changes
   only on F5.
6. **Copy path isn't journaled**, because a path isn't value data. Spec 7.10 journals value copies
   by their path. Cost if wrong: one `Record` call.
7. **HKCR has no Native path format.** The menu item is disabled, with the reason "HKCR merges two
   keys". Cost if wrong: one format option.
8. **Portable data lives in `HiveMind-data\<user SID>`**, beside a `HiveMind.portable` marker.
   This adds `userSid` to `DataRoot.Resolve`. Cost if wrong: a rename before the first release.
9. **"You can change this key" comes from an Authz access check** against the process token,
   never from opening the key for write. Cost if wrong: the indicator is wrong for unusual ACLs.
10. **REGEDIT4 uses the system ANSI code page** and lists the strings it can't hold as skipped.
    Cost if wrong: REGEDIT4 users see skipped items where regedit would have written `?`.
11. **The tree is a flattened, virtualized `ListView`** with its own automation peer. Cost if
    wrong: the peer is redone if a later milestone adopts WinUI's `TreeView`.
12. **Icons come from `SymbolThemeFontFamily`.** M1 doesn't bundle the Fluent UI System Icons
    font; M4 adds it as an option (R115). Cost if wrong: none for M1's look.
13. **The Menus table gains two phase-1 rows:** Edit > Copy path as > reg.exe path, and
    View > Font.... Cost if wrong: two menu rows.
14. **A new tab opens at "This PC".** Cost if wrong: one default.
15. **The faulted-writer test reaches `JournalWriter` through an internal `CreateOnStream` seam.**
    Cost if wrong: an internal API exists for tests.
16. **File dialogs use the Win32 common item dialog**, because `Windows.Storage.Pickers` fails
    when elevated. Cost if wrong: more interop than a picker call.
17. **The signed ARM64 smoke check signs on the ARM64 runner itself**, since CI uploads nothing
    signed. Cost if wrong: one more dev certificate, on a throwaway runner.
18. **UI tests run a portable copy of the publish folder**, never the folder itself (R57). Cost if
    wrong: test time spent copying.

## Owner actions and the owner's answers

After M1 merges (the overview's owner actions also apply):
1. **Laptop cold start (R86).** Restart the laptop, run
   `startup --app <win-x64 publish>\HiveMind.exe`, and fill in the "Owner laptop" row of
   `docs/benchmarks/phase-1-m1.md`.
2. **Usability sessions (R85).** Optional (R146). If admins are available, run them on the M1
   build before M2 builds Pending changes.
3. **Approve the M1 pull request.** The first release is prepared after it (R145) and published
   only on the owner's go.
4. **Manual accessibility checklist (R146).** Optional: run
   `docs/ux/manual-accessibility-checklist.md` on the release candidate.

The owner answered the plan's five questions on 2026-12-01. The decision log records the answers
as R111 to R115:
1. **Encrypted exports (R111).** Passphrase encryption arrives in M4, beside the sensitive-export
   warning; recipient certificates move to Phase 4. M1's exports are unencrypted.
2. **Portable layout (R112).** `HiveMind.portable` and `HiveMind-data\<user SID>` stand.
3. **Menu bar (R113).** The classic menu bar stays; the R85 sessions don't reopen it.
4. **User guide (R114).** The guide ships inside the app and Help topics shows it offline (Tasks
   18 and 22).
5. **Icon font (R115).** M4 adds the Fluent UI System Icons font as an option; the system symbol
   font stays the default.

Settled while planning: the Phase 1 decision log is a new file (R90). The owner chose how M1 is
executed on 2026-12-02 (R116).
