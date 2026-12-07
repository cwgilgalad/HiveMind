# HiveMind Phase 1 (Find & Understand) Overview

> **For agentic workers:** this overview has no tasks. Execute the milestone plans it points to;
> each one starts with the REQUIRED SUB-SKILL line and is written in the checkbox format.

**Goal:** Ship v0.1 "Find & Understand" (spec section 10): a medium-IL WinUI 3 registry editor that
browses, edits through a staged and journaled change engine, searches the whole registry and
explains what it finds, so an admin can use it instead of regedit every day. The first release is
a read-only pre-release after M1 (R145).

**Architecture:**
- **Projects:**
  - `HiveMind.Core` (net10.0, platform-neutral): the registry model and the `IRegistrySource`
    abstraction, value decoding, exporters, settings, favorites, session state and the per-user
    journal. M2 adds the change engine, M3 the search engine and index, M4 the knowledge model.
  - `HiveMind.Interop` (Windows-only): `LiveSource` over the Reg* and Nt* registry APIs, the
    install-folder audit, elevation status and the existing trust and DPAPI code.
  - `HiveMind.ViewModels` (new in M1, net10.0, CommunityToolkit.Mvvm): every screen's logic,
    UI-agnostic, tested on Linux and Windows with a fake registry source.
  - `HiveMind.App` (WinUI 3): views, composition and platform services only.
  - `HiveMind.Broker` (M2): the elevated, on-demand writer behind a verified named pipe.
- **Data flow:** views bind to ViewModels; ViewModels read through `IRegistrySource` and record
  actions through `IAuditSink`; from M2 every write goes through the change engine, which stages,
  applies (in-process or through the broker), verifies and journals.
- **Test seams:** registry roots are injectable (spec 12.2). Writing tests use the Phase 0
  throwaway app hives (`TempHive`), never the live registry.

**Tech Stack:** C# / .NET 10; WinUI 3 (Windows App SDK WinUI 2.7.0, unpackaged, self-contained,
ReadyToRun); CsWin32; CommunityToolkit.Mvvm; xUnit v3; FlaUI.UIA3; Axe.Windows; BenchmarkDotNet;
System.Text.Json source generation; GitHub Actions on windows-latest, windows-11-arm and
ubuntu-latest.

**Spec:** `docs/superpowers/specs/2026-11-24-hivemind-design.md`, Phase 1 in section 10, with the
UI in section 6, the architecture in section 7, security in section 8 and budgets in section 12.1.
Also: the feature audit (`docs/superpowers/specs/2026-11-24-hivemind-feature-audit.md`, regedit
parity list in section 1), the decision logs (`docs/superpowers/decisions/`: R1 to R89 for
Phase 0, R90 onward for Phase 1) and the threat model (`docs/security/threat-model.md`, open risks OR1 to OR32).

## Global Constraints

Every milestone plan copies this section and adds its own lines. Every task's requirements include
it.

**Platform**
- .NET 10; `global.json` pins SDK `10.0.100` with `rollForward` `latestFeature`. Windows 10 1809+
  (`TargetPlatformMinVersion` `10.0.17763.0`), Windows 11, Server 2019/2022/2025 with Desktop
  Experience; x64 and ARM64.
- Warnings are errors. Central package management with lock files; restore runs `--locked-mode`.
  New packages are added at their latest stable version and must pass the license gate (MIT,
  Apache-2.0, BSD-2/3-Clause, ISC, Zlib; MS-PL only by reviewed override; no GPL family).

**Security rules (spec 8.1, 8.2)**
- Product code (`src/`) never uses `Microsoft.Win32.Registry` or `RegistryKey` (RS0030). Registry
  access goes through `IRegistrySource` and, in Interop, through CsWin32 Reg* declarations or the
  hand-written Nt* declarations of spec 7.3.
- No token borrowing, impersonation, injection or dynamic loading (HM0001, RS0030). No `reg.exe`,
  `regedit.exe`, `cmd.exe`, PowerShell or other LOLBins. `Process.Start` needs a reviewed exception.
- No telemetry, and no network call the user didn't ask for.
- HiveMind keeps its own state out of the registry (UX-11): settings, favorites, session state and
  notifications live in files under the data root, never in HKCU.
- SAM and SECURITY are locked (SEC-06): shown with a lock, never read, and excluded from search,
  the index, exports and every other bulk feature. The opt-in viewer is Phase 3.

**Registry access (spec 7.3)**
- No MAX_PATH assumptions. Key names up to 255 characters, value names up to 16,383. NUL-named keys
  and values are first-class: shown with U+2400 in place of each NUL and reached through
  `NtOpenKeyEx`.
- 32/64-bit view per tab with `KEY_WOW64_64KEY` / `KEY_WOW64_32KEY`. The UI thread never calls the
  registry.

**Crypto, audit and privacy (spec 7.9, 7.10)**
- .NET built-in crypto only: AES-256-GCM, HKDF-SHA256 store keys, a DPAPI (CurrentUser) wrapped
  master key, PBKDF2-HMAC-SHA256 at 600,000 iterations or more.
- Always journaled: RegistryWrite, Privilege, DataMovement, Boundary, Configuration. Navigation and
  Search only in Verbose audit, which is off by default. Clipboard value copies record the path
  only. Diagnostic logs never contain value data. Sensitive values are masked by default and
  redacted from logs.

**UI (spec 6)**
- Menus File, Edit, View, Go, Favorites, Tools, Help (R71), matching the "Menus" table in
  `design/mockups/README.md` for the features that have shipped.
- InfoBars instead of modal error dialogs; every error has "Copy details"; background completions
  show in-app toasts. Tooltips follow WCAG 2.2 SC 1.4.13 and stay within about 25 words.
- Strings in `.resw` from day one; UIA names and patterns on every custom control; Compact density
  and Simple mode by default.

**Releases**
- The first release is a pre-release prepared after M1 reaches `main` (R145, amending R75). It
  ships unsigned (R89), and an unsigned build never elevates: the peer verifier keeps no bypass
  and no "trust unsigned" switch.
- Public repository: plans, tests, fixtures and results carry no personal names, personal paths,
  machine names or email addresses other than `hivemindregedit@protonmail.com`.

**Performance (spec 12.1)**

| Scenario | Budget | Milestone that first measures it |
|---|---|---|
| Cold start | 1.5 s (ReadyToRun) | M1 |
| Navigate to a key | 50 ms | M1 |
| Expand 10,000 subkeys | first rows 150 ms, all 500 ms, UI never blocks | M1 |
| Memory | 300 MB | M1 |
| Apply 100 operations | 1 s | M2 |
| First search result | 250 ms | M3 |
| Full scan | 20 s on 8 cores and an SSD | M3 |
| Indexed search | 100 ms | M3 |

**Workflow**
- One branch per milestone, `phase-1/m<n>-<slug>`, from the previous milestone's merge. Each task
  ends in a commit (`git add <files>`, `git commit -m "<conventional message>"`).
- Decisions are logged with decision, why and cost if wrong; risks are cited by OR number.
- Tests that write the registry use `TempHive` app hives only. Read-only checks against live hives
  happen only in the UI tests and benchmarks, as Phase 0's smoke test and `budget` command do.

## How Phase 1 is planned

- **One detailed plan per milestone.** M1's plan is
  `docs/superpowers/plans/2026-12-01-phase-1-m1-read-only-browsing.md`.
- **Each later milestone's detailed plan is written when the previous milestone merges**, from this
  overview plus the code that exists then. M2's plan is written after M1 merges, M3's after M2, and
  M4's after M3. A later plan may refine a name below; if it does, it says so and updates this
  overview in the same pull request.
- This overview fixes scope, order, shared interfaces and verification. It holds no task-level
  steps for M2, M3 or M4.

## Milestone split

Every Phase 1 feature ID belongs to exactly one milestone (64 IDs).

**M1 read-only browsing (30):** NAV-01, NAV-02, NAV-03, NAV-04, NAV-05, NAV-06, NAV-07, NAV-08,
NAV-09, NAV-11, NAV-13, VIEW-01, VIEW-02, VIEW-03, VIEW-04, VIEW-05, VIEW-06, VIEW-08, SEC-06,
PRIV-05, IO-01, IO-02, ENT-01, UX-01, UX-02, UX-03, UX-04, UX-06, UX-09, UX-11.
- SEC-06: the lock has to exist before anything can browse, and before M1's exports.
- PRIV-05: an elevated start is a browsing concern (banner and status bar), and it carries the OR1
  warning for elevated copies HiveMind didn't start.
- IO-01, IO-02: exports only read. M3 reuses the same exporters for results, and EDIT-06 (M2) for
  selections.
- ENT-01: M1 already has actions that spec 7.10 always logs, namely exports (DataMovement) and
  settings changes (Configuration), so the per-user journal can't wait for M2.
- UX-02, UX-03, UX-04, UX-06: frameworks and baselines land in M1; each later milestone adds its
  shortcuts, accessibility checks, teaching tip and long operations to them.
- UX-09: portable mode and both architectures from the first build, which brings the R60 / OR15
  ARM64 smoke check into M1.

**M2 safe editing (20):** EDIT-01, EDIT-02, EDIT-04, EDIT-05, EDIT-06, SAFE-01, SAFE-02, SAFE-03,
SAFE-04, SAFE-05, SAFE-06, SAFE-07, SEC-01, OFF-04, PRIV-01, PRIV-02, PRIV-03, PRIV-04, ENT-02,
GUIDE-11.
- SEC-01, OFF-04, PRIV-02: permission changes and hive loads are writes and privileged actions, so
  they go through the change engine and the broker.
- ENT-02: the machine journal is written by the broker, which M2 builds.
- GUIDE-11: the risk model drives SAFE-06's confirmations, so M2 ships its built-in rules. M4 adds
  pack-declared risk to the same model.

**M3 search (6):** SRCH-01, SRCH-02, SRCH-03, SRCH-04, SRCH-05, SRCH-06.
- Edit > Find... (Ctrl+F) and Find next (F3) arrive here, built on SRCH-01 to SRCH-03. M1's value
  filter has no shortcut of its own, so the binding never changes meaning.
- SRCH-06's bulk actions stage through M2's change engine and export through M1's exporters.

**M4 guidance (8):** GUIDE-01, GUIDE-02, GUIDE-03, GUIDE-04, GUIDE-05, GUIDE-06, GUIDE-07, EDIT-03.
- EDIT-03: schema-aware editors need the ADMX reader and the starter pack, so they extend M2's
  typed editors here.
- GUIDE-01: M1 already builds the right-hand pane with the key details (VIEW-04, VIEW-05) and its
  Ctrl+I toggle; M4 fills it with guidance.
- Two items with no feature ID of their own also land here, at the owner's request:
  - Passphrase-encrypted exports (spec 7.9, R111), beside the sensitive-export warning (R95) that
    offers them as its remedy. M2's `.reg` import learns to open them. Recipient-certificate
    encryption waits for Phase 4.
  - The Fluent UI System Icons font as a setting (R115), swapping M1's glyph dictionary. The
    system symbol font stays the default.

## Cross-milestone interfaces M1 establishes

These names are defined in M1's plan with the same spelling. Later milestones consume them and may
extend them; they don't rename them without updating this list.

**Registry model (`HiveMind.Core.Registry`)**
- `RootKey` { ClassesRoot, CurrentUser, LocalMachine, Users, CurrentConfig } and
  `RegistryBitness` { Bits64, Bits32 }.
- `RegistryPath` (root plus segments, case-insensitive equality, `Parent`, `Child(string)`,
  `Leaf`, `IsRoot`, `ForRoot(RootKey)`) and `RegistryNames.ForDisplay(string)`.
- `PathParser.Parse(string text, string? currentUserSid = null)` returning `PathParseResult?`
  (`Key`, `ValueName`, `Syntax`); `PathFormatter.Format(RegistryPath, PathFormat, string?
  currentUserSid = null)` with `PathFormat` { Abbreviated, Full, PowerShell, Native, RegHeader,
  RegExe }, `PathFormatter.CanFormat(RegistryPath, PathFormat, string? currentUserSid = null)` and
  `PathFormatter.CannotFormatReason(...)` with the same parameters.
- `RegValueType` (a `readonly record struct` over the type code), `ValueEntry` (`PreviewLimit`
  65,536 bytes), `DecodedValue`, `ValueDecoder.Decode(ValueEntry, IIndirectStringResolver?)`.
- `KeyEntry`, `KeyDetails`, `KeyAttributes`, `KeyAccess`, `KeySecuritySummary`, `SourceCapabilities`
  { Read, Write, Watch, LastWriteTime, Security, Transactions }.
- `IRegistrySource` with `DisplayName`, `Capabilities`, `Roots`, `QueryKey`, `EnumerateSubKeys`,
  `ReadValues`, `ReadValueData`, `GetSecuritySummary` and `Watch`; failures throw
  `RegistrySourceException` (`Path`, `Failure` of type `RegistrySourceFailure` { NotFound,
  AccessDenied, Unavailable }, `NativeError`).
- `ProtectedHives.IsProtected(RegistryPath)` and `Wow64Keys.Classify(RegistryPath)`.
- M2 adds a write surface beside `IRegistrySource` for the change engine; M2's plan names it. Spec
  7.2's other sources (`AppHiveSource`, `OfflineInstallSource`, `SnapshotSource`, `RegFileSource`)
  implement `IRegistrySource` in later phases.

**Windows layer (`HiveMind.Interop`)**
- `LiveSource.Create()` for the product and `LiveSource.ForRoots(...)` for tests.
- `InstallFolderAudit.Check(string)` returning `InstallFolderVerdict(bool AdminOnly, string?
  Reason, string FinalPath)`. M2's broker launch path refuses to start the broker when
  `AdminOnly` is false.
- `ElevationStatus.IsElevated()` and `VolumeInfo.GetFileSystemName(string)`.
- `CommonFileDialog.PickSave(...)` and `PickOpen(...)` over the Win32 common item dialog, which
  works elevated, unlike `Windows.Storage.Pickers`. M2's `.reg` import opens files through it.

**Storage and audit (`HiveMind.Core`)**
- `DataRoot.Resolve(string appDirectory, string localAppDataDirectory, string userSid)` returning
  `DataRootInfo(string Path, bool IsPortable, DataRootFallback Fallback)`. Portable data lives in
  `HiveMind-data\<user SID>` beside the `HiveMind.portable` marker, so two admins sharing a USB
  copy never share a journal or a master key.
- `IAuditSink.Record(JournalAction, JournalBody)` and `UserJournal : IAuditSink`. M2 adds the
  machine-journal and Event Log sinks behind the same interface and decides whether per-user
  journal anchors also reach the Event Log.
- `SettingsStore` / `HiveMindSettings`, `FavoritesStore`, `SessionStore` / `SessionState`.
- `RegFileExporter` (`RegFileFormat` { Regedit5, Regedit4 }) and `TabularExporter` (CSV, JSON).
  M2's `.reg` import (SAFE-05) parses what `RegFileExporter` writes; M3 exports results with both.

**ViewModels (`HiveMind.ViewModels`)**
- `IUiDispatcher`, `IClipboard`, `IFileDialogs`, `INotificationService` with `Notice` (always
  carries Copy details for errors), `IOperationRunner` with `OperationProgress` (UX-06).
- `CommandId`, `CommandDefinition` and `CommandTable` (menus, shortcuts and the palette, one source
  of truth). Each milestone registers its commands there.
- `ShellServices` (the record the App builds once and hands to `ShellViewModel`; later milestones
  add their services to it), `HostInfo` (elevation, install-folder verdict, data root).
- `ShellViewModel`, `KeyTabViewModel`, `NavigationHistory`, `TreeViewModel`, `TreeRowViewModel`,
  `ValueListViewModel`, `AddressBarViewModel`, `KeyDetailsViewModel`, `OnboardingViewModel` and
  `TeachingTipCatalog`. Spec 6.11 has four tips: M1 ships the Inspector tip, M2 adds Pending
  changes and the elevation shield, and M3 adds Search everything.

## Carried-in items

| Item | Milestone | Where |
|---|---|---|
| R89: unsigned builds never elevate; InfoBar "Admin edits arrive with the signed release" wherever elevation would be offered | M2 | M1 offers no elevation anywhere. M2's elevation availability check (peer verification of the broker plus `InstallFolderAudit`) drives the InfoBar on Apply, Load hive, Permissions and "Why was this denied?" |
| R36 / OR13: faulted-writer test before the broker writes the machine journal | M1 | M1 Task 6 adds it with the first product journal writer, ahead of M2's broker |
| OR4: environment settings reaching the broker | M2 | Broker: startup hooks off (`System.StartupHookProvider.IsSupported` false), refuse to run when `DOTNET_*`, `CORECLR_*` / `COR_*` profiler or `DOTNET_STARTUP_HOOKS` variables are set, never trust inherited `MICROSOFT_WINDOWSAPPRUNTIME_*` |
| R72 / Phase 0 Task 19 finding: wide keys split by index range; the tree must show expanding never blocks the UI | M1, M3 | M1 Tasks 10 and 21 (batched background expand plus a benchmark row); M3's scanner splits wide keys by index range |
| R60 / OR15: signed ARM64 smoke check in the phase that ships ARM64 | M1 | M1 Task 21 |
| OR1 / R84 (and OR11): admin-only launch folder, final path, no reparse points | M1, M2 | M1 Task 15 builds `InstallFolderAudit` and the warning for elevated copies HiveMind didn't start; M2 never starts the broker from a failing folder and shows the InfoBar offering read-only use or a per-machine install |
| R85: usability sessions with 3 to 5 admins | Owner | Optional (R146). Ideally before M2's Pending changes and M3's Search everything are built. No milestone and no release waits for them (this departs from spec 6.9) |
| R86: first-result budget on the owner's laptop; laptop cold start | M1, M3 | Laptop cold start after a reboot on the M1 build (owner action). M3 measures first result on CI and the laptop; if the laptop misses 250 ms, M3's plan chooses between changing the search order and naming a machine class |
| R75, amended by R145: the first release follows M1 | M1 | A pre-release, unsigned (R89), prepared after M1 reaches `main` and published on the owner's go |

**Other Phase 1 open risks**
- M1: OR2 and OR3's import audit (Windows App SDK runtime imports resolve from System32 or the app
  folder; M1 Task 20), OR11 (with OR1; M1 Task 15), OR19 (FAT and exFAT portable media warn; never
  elevate; M1 Task 15).
- M2: OR5 (ProgramData folder created with a protected DACL and checked each start), OR6 (random
  pipe name, `FILE_FLAG_FIRST_PIPE_INSTANCE`, `PIPE_REJECT_REMOTE_CLIENTS`, server PID, image and
  elevation checked), OR7 (decide the plugin-worker option before the pipe session settles), OR12
  (bounded retry plus InfoBar on sharing violations), OR16 (Event Log anchors).
- M4: OR22 if the starter pack is checked against the catalog (SHA-256 lookup only).
- Every milestone that adds a Windows App SDK component: OR28 (its own launch UI test). OR3's
  handler working directory waits for the first handler registration (Phase 2).
- Accepted, no task: OR8, OR9, OR10. M2 keeps OR8's limits (fixed command set, journaling, idle
  timeout, Drop admin rights).

## Exit criteria and how each is verified

| Exit criterion (spec 10) | Verified by |
|---|---|
| Every Phase 1 item in the audit's regedit parity list works | `RegeditParityTests` in `tests/HiveMind.App.UITests`, one test per parity item, each added by the milestone that ships it: M1 (NAV-01, NAV-02, NAV-03, NAV-04, NAV-06 with regedit import, NAV-07 Copy Key Name, NAV-13, VIEW-06 / UX-02 status bar, address bar, font and F5, IO-01 REGEDIT5 and REGEDIT4, IO-02 with last write time and class name), M2 (EDIT-01, EDIT-02 with raw-hex resource lists, EDIT-04, SEC-01, SAFE-05, OFF-04), M3 (Find and F3 through SRCH-01 to SRCH-03). Phase 1 wrap-up runs the whole class on windows-latest and windows-11-arm |
| First search result within 250 ms; whole-registry scan within budget | M3 adds the real search to the benchmark `budget` command; CI (windows-latest) records it on every build; the owner runs it on the laptop (R86) |
| The Inspector explains every ADMX-backed value and every starter-pack key, with sources | M4 coverage tests: every starter-pack entry has a description, a risk and a source citation; every value in the runner's `PolicyDefinitions` resolves to an Inspector model with its ADMX source |
| 100% of writes are journaled and revertible | M2: a test per operation kind (set, create, rename, delete, ACL, owner, hive load) that applies on a `TempHive`, finds the journal record and reverts it to the original bytes; an architecture test that only the change engine and the broker reference the native write declarations |
| The Defender release gate is clean | M1 and M2 add scenarios to `eng/release-gate/scenarios` (browse and export; apply and revert on an app hive). CI runs the gate's test mode on every build. The real run needs the VMs, which R88 builds when the first release is prepared, so the wrap-up records "scenarios ready, real run at release preparation" unless the owner builds the VMs sooner |
| The accessibility checks pass | Axe.Windows scans in the UI tests (zero errors on every surface each milestone adds) and the pseudo-localized build's label test, plus manual checks that the UI tests can't make without changing system settings: an Accessibility Insights FastPass, text scaling at 225%, high contrast, and a Narrator / NVDA walk-through. M1 Task 22 writes them as a checklist anyone can follow. They don't hold up a release, and a release whose checklist wasn't run says so (R146) |

## Owner actions

1. **Usability sessions (R85), optional (R146).** Recruit 3 to 5 admins and run
   `docs/ux/usability-test-plan.md`, ideally before M2 builds Pending changes; record results in
   `docs/ux/usability-results.md`.
2. **Laptop cold start (R86).** After M1 merges: restart the laptop, then run the `startup`
   benchmark against the M1 `win-x64` publish and fill in the "Owner laptop" row of
   `docs/benchmarks/phase-1-m1.md`.
3. **Laptop search budget (R86).** After M3 merges: run the `budget` command on the laptop twice.
4. **Repository settings (OR27).** Re-check the R46 settings at Phase 1 wrap-up.
5. **Merge approvals.** Each milestone's pull request merges only with the owner's OK.
6. **The M1 plan's open questions.** Decided on 2026-12-01 (R111 to R115): passphrase exports in
   M4 and certificates in Phase 4, the portable layout stands, the classic menu bar stays, the
   user guide ships inside the app, and M4 adds the Fluent icon font as an option.
7. **M1 execution method.** Decided on 2026-12-02 (R116): one implementer agent per task, reviewed
   by the controller before the next task starts.
