# Phase 1 decisions

This file records how Phase 1 (v0.1 "Find & Understand") is planned and carried out. It continues
the Phase 0 log (`docs/superpowers/decisions/2026-11-24-phase-0-decisions.md`, R1 to R89), and its
rulings are numbered on from there. The spec (`docs/superpowers/specs/2026-11-24-hivemind-design.md`)
is the authority; the plans argue from it:

- `docs/superpowers/plans/2026-12-01-phase-1-overview.md`: the Phase 1 map (milestones, shared
  interfaces, carried-in items, exit criteria, owner actions).
- `docs/superpowers/plans/2026-12-01-phase-1-m1-read-only-browsing.md`: the detailed M1 plan.

A ruling settles something the plans or the spec leave open, or get wrong, and says what it costs
if it turns out to be wrong. The file is updated and committed at every task boundary.

## How the plan is run

- The owner reviewed the plans and chose how M1 is executed on 2026-12-02 (R116).
- M1 runs on its own branch, `phase-1/m1-read-only-browsing` (R117). Each later milestone gets its
  own branch and plan (R90).
- Merging any milestone's pull request needs the owner's OK. The first release follows M1 (R145).

## Rulings

### R90: Phase 1 is planned as an overview plus one detailed plan per milestone

- **Decision:** Phase 1 has four milestones, each shipping working software that the next builds
  on: M1 read-only browsing, M2 safe editing (staging, the broker, the journal for writes), M3
  search, M4 guidance.
  - Every one of the 64 Phase 1 feature IDs in spec section 10 belongs to exactly one milestone:
    30 in M1, 20 in M2, 6 in M3 and 8 in M4. The overview lists them, with a reason wherever the
    spec doesn't make the choice obvious.
  - The overview fixes scope, order, the interfaces M1 establishes for later milestones, where each
    carried-in item lands, and how each exit criterion is verified. It has no task-level steps for
    M2 to M4.
  - Only M1 has a detailed plan now. Each later milestone's plan is written when the previous
    milestone merges, from the overview and the code that exists then. A later plan that refines
    a shared name says so and updates the overview in the same pull request.
  - Phase 1's decisions get this new file instead of extending the Phase 0 log, which is already
    long and records a finished phase. This settles one of the planning agent's open questions.
- **Why:** a detailed plan for all of Phase 1 would be written against code that doesn't exist
  yet, and M2 to M4 depend on names and seams M1 will only settle while it's built. Planning each
  milestone at the previous merge keeps every detailed plan grounded in real code, while the
  overview keeps the shared names and the scope fixed.
- **Cost if wrong:** each milestone pays one planning step at its start, and a name M1 settles
  differently from the overview means an overview update in M1's pull request.

### R91: The first Dependabot pull requests

- **Decision:** after Phase 0 merged, Dependabot opened three version-update pull requests (R68).
  - **#3 (the grouped minor and patch updates) is closed, not merged.** It moved the
    `Microsoft.CodeAnalysis.*` packages past 5.0.0. R13 pins them at 5.0.0, the Roslyn in SDK
    10.0.100, because a newer Roslyn makes the analyzers fail to load (CS9057) on the older SDKs
    that `global.json` still allows, and warnings are errors. `.github/dependabot.yml` now ignores
    the four packages (`Microsoft.CodeAnalysis.Common`, `Microsoft.CodeAnalysis.CSharp`,
    `Microsoft.CodeAnalysis.CSharp.Workspaces`, `Microsoft.CodeAnalysis.Workspaces.Common`), so
    the group no longer carries them. The other updates in the group come back in its next run.
  - **#4 merged:** `Microsoft.Extensions.TimeProvider.Testing` 10.11.1 to 11.0.1. MIT, used only by
    tests.
  - **#5 merged:** `System.Security.Cryptography.ProtectedData` 10.0.15 to 11.0.0. MIT, and it
    ships (Interop's DPAPI protector). Dependabot updated only Interop's lock file. Central
    transitive pinning pins the package in every project that references Interop, so locked-mode
    restore failed (NU1004) until those lock files were regenerated too. That fix is the extra
    commit on the pull request. 11.0.0 has a net10.0 build with no dependencies.
  - The owner merged #4, #5 and the R89 pull request (#6) on github.com, as merge commits, with all
    required checks green.
- **Why:** R13's pin protects every allowed SDK; a Dependabot group shouldn't be able to undo it.
  The two single-package updates stay inside the allowed licences and pass the license gate.
- **Cost if wrong:** the Roslyn packages need a manual update when the SDK floor moves past
  10.0.100. Removing the ignore rule then is a one-line change.

### R92: A personal email address is removed from the public history

- **Decision:** a personal email address had reached the public commit metadata through merges
  made with the github.com merge button, which signs merges with the account's primary address.
  On 2026-12-01 the owner asked for it to be removed everywhere, and chose to rewrite the history
  at once.
  - **The smallest rewrite that removes it.** Only the commits that carried the address, and the
    commits that descend from them, were rewritten: 11 commits, 5 of them merge commits with the
    address and 6 that only needed new parent hashes. Every other commit keeps its hash and its
    signature. Every tree is identical to the one before, so no file changed. The rewritten
    commits lose their signatures, which could no longer verify, so GitHub stops showing them as
    Verified.
  - **Every branch on GitHub was force-pushed** with the new history. The "Protect main" ruleset
    blocks force pushes, so the owner approved a temporary bypass for this push only. The bypass
    was removed straight after, and the ruleset was checked to be exactly as it was before.
  - **Hashes.** The Phase 0 log cited one rewritten hash, the Phase 0 merge commit (item 11 of its
    wrap-up); it now cites the new one. Older pull request pages still show the old hashes.
  - **New commits** made on the development machine use the GitHub no-reply address, in this
    repository's own settings and globally.
  - **Owner actions.** Turn on GitHub's "Keep my email addresses private" (and "Block command line
    pushes that expose my email"), so later web merges use the no-reply address. Then ask GitHub
    Support to drop the cached copies of the old commits, which the pull request refs can still
    reach.
- **Why:** the repository is public, and an address in commit metadata is copied by every clone,
  mirror and archive. Removing it early, before the project has forks or users, is the cheapest it
  will ever be.
- **Cost if wrong:** the old commits stay reachable through the pull request pages until GitHub
  Support removes them, and anyone who cloned before the rewrite still has them. Links to the old
  hashes stop working once they are removed. The 11 rewritten commits lost their Verified badges.

### R93 to R110: rulings taken while writing the M1 plan

The M1 plan lists these under "Rulings to log", in the same order.

### R93: M1 declares no registry write API

- **Decision:** `LiveSource` opens every key with `KEY_READ` plus the tab's `KEY_WOW64_*` flag, and
  Interop declares no Reg* or Nt* write API in M1. Two policy tests pin both rules.
- **Why:** M1 is read-only by scope (R90). A write declaration with no change engine behind it
  would be unjournaled write surface.
- **Cost if wrong:** M2 adds the write declarations it needs behind the change engine and replaces
  the policy test with its architecture test.

### R94: M1 offers no elevation and never starts the broker

- **Decision:** nothing in M1 offers elevation or starts the broker (R89).
- **Why:** Phase 1 builds are unsigned, an unsigned build never elevates, and nothing M1 does
  needs admin rights.
- **Cost if wrong:** none in M1. M2 owns the InfoBar "Admin edits arrive with the signed release".

### R95: Exports carry no sensitive-area warning until M4

- **Decision:** M1's exports show no sensitive-area warning. SAM and SECURITY stay excluded
  regardless (SEC-06).
- **Why:** spec 7.9's warning depends on knowledge packs marking sensitive values, and the packs
  arrive in M4.
- **Cost if wrong:** an M1 export of a sensitive key gets no warning until M4.

### R96: Expand all below stops at a limit

- **Decision:** "Expand all below" stops at `ExpandAllLimit`, 10,000 keys by default, a setting.
- **Why:** unbounded recursive expansion of HKLM would exhaust memory and block for minutes.
- **Cost if wrong:** one setting to change.

### R97: Each tab watches at most 64 keys

- **Decision:** `WatchCoordinator.MaxWatchedKeys` is 64 per tab.
- **Why:** each `RegNotifyChangeKeyValue` holds a handle and a wait, so unbounded watching grows
  with the size of the tree.
- **Cost if wrong:** a key outside the watched 64 shows its changes only on F5.

### R98: Copying a path isn't journaled

- **Decision:** Copy path doesn't write a journal record.
- **Why:** a path isn't value data. Spec 7.10 journals value copies, recording their path only,
  not path copies.
- **Cost if wrong:** one `Record` call to add.

### R99: HKCR has no Native path format

- **Decision:** for keys under HKCR, the Native path format is disabled, with the reason "HKCR
  merges two keys".
- **Why:** HKCR is a merged view of `HKLM\SOFTWARE\Classes` and the user's classes, so no single
  `\REGISTRY` path is correct.
- **Cost if wrong:** one format option to add.

### R100: Portable data is kept per user

- **Decision:** portable data lives in `HiveMind-data\<user SID>` beside a `HiveMind.portable`
  marker, so `DataRoot.Resolve` takes the user's SID.
- **Why:** two admins sharing a USB copy must not share a journal or a DPAPI-wrapped master key.
- **Cost if wrong:** a rename before the first release. The owner accepted the names (R112).

### R101: "You can change this key" comes from an access check

- **Decision:** the indicator comes from an Authz access check against the process token, never
  from opening the key for write.
- **Why:** opening for write would break the read-only rule (R93) and can trigger auditing. Authz
  answers without side effects.
- **Cost if wrong:** the indicator is wrong for unusual ACLs (conditional ACEs, central access
  policies).

### R102: REGEDIT4 exports use the ANSI code page and skip what it can't hold

- **Decision:** a REGEDIT4 export uses the system ANSI code page, and lists the strings it can't
  hold as skipped.
- **Why:** that is what REGEDIT4 files are. Writing `?` silently, as regedit does, would corrupt
  data.
- **Cost if wrong:** REGEDIT4 users see skipped items where regedit would have written `?`.

### R103: The tree is a flattened, virtualized list

- **Decision:** the registry tree is a flattened, virtualized `ListView` with its own TreeItem
  automation peer, not WinUI's `TreeView`.
- **Why:** `TreeView` needs a node object for every child before virtualization helps, which
  breaks the budget for a key with 10,000 subkeys.
- **Cost if wrong:** the automation peer is redone if a later milestone adopts `TreeView`.

### R104: Icons come from the system symbol font

- **Decision:** icons use `SymbolThemeFontFamily`. M1 bundles no icon font.
- **Why:** no new dependency. Segoe Fluent Icons and Segoe MDL2 Assets ship with Windows.
- **Cost if wrong:** none for M1's look. The owner wants the Fluent UI System Icons font the spec
  names as an option, which M4 adds (R115).

### R105: Two rows join the mockups' Menus table

- **Decision:** the Menus table in `design/mockups/README.md` gains two Phase 1 rows: Edit > Copy
  path as > reg.exe path, and View > Font....
- **Why:** NAV-07 and VIEW-06 need them, and the table is the source of truth for the menus.
- **Cost if wrong:** two menu rows.

### R106: A new tab opens at "This PC"

- **Decision:** a new tab opens at the "This PC" root.
- **Why:** it matches regedit's Computer root and the session-restore fallback.
- **Cost if wrong:** one default.

### R107: The faulted-writer test uses an internal stream seam

- **Decision:** the R36 / OR13 faulted-writer test reaches `JournalWriter` through an internal
  `CreateOnStream(Stream, ...)` seam.
- **Why:** a `FileStream` can't be made to fail on demand. The seam makes the test deterministic.
- **Cost if wrong:** an internal API that exists for tests.

### R108: File dialogs use the Win32 common item dialog

- **Decision:** file dialogs go through the Win32 common item dialog (`CommonFileDialog` in
  Interop), not `Windows.Storage.Pickers`.
- **Why:** the pickers fail in an elevated process, and CI runners and users who start HiveMind
  elevated are elevated.
- **Cost if wrong:** more interop than a picker call.

### R109: The signed ARM64 smoke check signs on the ARM64 runner

- **Decision:** the R60 / OR15 check signs the ARM64 publish on the ARM64 runner itself, with a
  throwaway dev certificate.
- **Why:** CI uploads nothing signed, so the x64 job's signed folder can't be reused.
- **Cost if wrong:** one more throwaway certificate, on a throwaway runner.

### R110: UI tests run a portable copy of the publish folder

- **Decision:** UI tests copy the publish folder and run the copy in portable mode, never the
  folder itself.
- **Why:** R57's CI check proves the app leaves its folder alone. A portable copy also keeps
  settings, session and journal out of the runner's user profile.
- **Cost if wrong:** test time spent copying.

### R111 to R115: the owner's answers to the planning questions

The M1 plan asked the owner five questions. The owner answered them on 2026-12-01, and these
rulings record the answers, in the order the questions were asked.

### R111: Encrypted exports use a passphrase in M4 and certificates in Phase 4

- **Decision:** the owner left this to the planner's advice. Spec 7.9 offers two forms of export
  encryption but gives neither a phase, and no Phase 1 feature ID owns them.
  - **Passphrase encryption arrives in M4.** It is a choice in the export dialog and the remedy the
    sensitive-export warning offers (R95). It uses spec 7.9's values, PBKDF2-HMAC-SHA256 with at
    least 600,000 iterations and then AES-256-GCM, through Phase 0's `PassphraseKeyWrap` bounds and
    `StreamCipher`'s chunked format. It adds no dependency.
  - **M4 also lets M2's `.reg` import (SAFE-05) open an encrypted export**, after asking for its
    passphrase. An export that nothing can open again is no use as a backup.
  - **Recipient-certificate encryption (CMS `EnvelopedCms`) moves to Phase 4**, with the team
    features that need certificates anyway, such as the DPAPI-NG descriptor for shared journals.
- **Why:** the warning and its remedy belong together, and both need M4's packs to know which
  values are sensitive. Passphrase encryption is mostly Phase 0 code. Certificate encryption also
  needs a certificate picker, key-usage checks and a decrypt path through the user's certificate
  store, and teams are the people who need it.
- **Cost if wrong:** exports are unencrypted until M4, as regedit's are. Until Phase 4, an admin
  who hands an export to a colleague shares a passphrase rather than encrypting to their
  certificate.

### R112: The portable layout stands

- **Decision:** the owner accepted R100 as written: the `HiveMind.portable` marker beside
  `HiveMind-data\<user SID>`.
- **Why:** the per-user folders keep two admins who share a USB copy apart (R100).
- **Cost if wrong:** a rename before the first release, as R100 says.

### R113: The classic menu bar stays

- **Decision:** the menu bar from R71 stays: its own row under the tab title bar, with seven menus.
  No compact menu button is planned. The R85 usability sessions can still change what a menu holds
  or what an item is called, but not whether the menu bar exists.
- **Why:** the owner's call. It matches regedit and the full-featured programs R71 asked for, and
  every command stays reachable from the keyboard through Alt and an underlined letter.
- **Cost if wrong:** the menu row takes vertical space a compact button would save. If the sessions
  show that admins want the space back, a later ruling adds a compact option.

### R114: The user guide ships inside HiveMind

- **Decision:** `docs/user-guide.md` ships in the publish folder and the portable ZIP, and Help
  topics (F1) shows it in the app, offline.
  - The App project copies the file to the publish root. The release catalog
    (`eng/signing/New-ReleaseCatalog.ps1`) hashes every file in that folder, and the ZIP check (M1
    Task 20) compares against the same list, so the guide is covered like any other file.
  - A small parser in ViewModels, `GuideDocument`, reads a fixed Markdown subset: headings,
    paragraphs, lists, pipe tables, fenced code, inline code, bold and links. The Help page renders
    it with WinUI text controls.
  - The parser treats the file as untrusted text. There is no WebView and no HTML: raw HTML shows
    as text, images aren't loaded, and a file over 1 MiB isn't parsed. Only `https:` links open,
    through the same rule as before: in an elevated session the address is shown with a Copy
    button, so no browser starts elevated.
  - A test keeps the guide inside the subset. M1 Task 18 adds the parser, the Help page and a stub
    guide; Task 22 writes the guide.
- **Why:** the owner's call. A guide inside the build works offline, always matches the version
  it ships with, and doesn't send an admin to a browser. A Markdown library would be a new
  dependency for one file whose content the project controls.
- **Cost if wrong:** a small renderer to maintain, and a guide limited to the subset. The same
  file still reads normally on GitHub.

### R115: The Fluent UI System Icons font becomes an option in M4

- **Decision:** M4 adds a setting that switches HiveMind's icons to the Fluent UI System Icons font
  (MIT), bundled with the app. The system symbol font stays the default (R104).
  - From M1 on, every glyph is named in one resource dictionary (M1 Task 17), so the option swaps
    one dictionary rather than editing every view.
  - The font is a vendored file, not a NuGet package. M4's plan settles how the license gate and
    `THIRD-PARTY-NOTICES` account for it before the file is added.
- **Why:** the owner wants the option. M4 is the last Phase 1 milestone, so every Phase 1 screen
  exists by then and the glyph table is complete.
- **Cost if wrong:** a font file in every download, and a second glyph table to keep up.

### R116 onward: rulings taken while executing M1

### R116: Each M1 task is run by one agent and reviewed by the controller

- **Decision:** every M1 task runs as one implementer agent in a workflow of its own.
  - The agent works test-first from the task's text, checks its work against the plan's Review
    Focus, commits, pushes and watches CI until it is green.
  - Before the next task starts, the controller reviews the diff and the test results. Any fix it
    makes is a separate inspection commit, and its rulings go into this log.
  - There are no per-task reviewer agents. After Task 22 the controller reviews the whole branch
    before the M1 pull request opens, as in Phase 0.
- **Why:** the owner took the recommended method on 2026-12-02. It is how Phase 0 ran, and the
  owner wants as few agents as possible. A review after each task catches a wrong interface before
  later tasks build on it.
- **Cost if wrong:** the controller's review isn't independent, so a mistake the agent and the
  controller share can reach the pull request. The owner's review of that pull request is the
  backstop.

### R117: The M1 branch starts from the planning branch's last commit

- **Decision:** `phase-1/m1-read-only-browsing` starts from the last commit of
  `phase-1/find-and-understand` (the one that records R111 to R115), not from `main`. The M1 pull
  request carries that commit to `main`.
- **Why:** the planning pull request merged a few minutes before that commit was pushed, so `main`
  has the plans without the owner's answers. `main` holds nothing else the branch lacks.
- **Cost if wrong:** `main`'s plans and log show the five questions as open until M1 merges.

### R118: Install-folder audit: what counts as user-writable (clarifies R84)

- **Decision:** M1 Task 15's `InstallFolderAudit` reads R84's "only Administrators, SYSTEM and
  TrustedInstaller can write" as three rules, with fixtures to match.
  - The install folder and everything inside it: any write, append, create, delete, `WRITE_DAC` or
    `WRITE_OWNER` right held by anyone other than Administrators, SYSTEM or TrustedInstaller fails.
    An inherit-only CREATOR OWNER ACE stays allowed: it reaches only whoever creates a child, and
    creating one already needs a right this rule forbids.
  - The folders above it: only `DELETE`, `FILE_DELETE_CHILD`, `WRITE_DAC`, `WRITE_OWNER`,
    `GENERIC_WRITE` and `GENERIC_ALL` fail, and only on ACEs that apply to that folder itself;
    inherit-only ACEs are skipped. Creating a sibling folder can't replace an existing one, which
    is why `C:\` passes.
  - A reparse point anywhere on the path fails.
  - The live fixture is `C:\Windows\System32\drivers\etc` (`Check_DriversEtc_IsAdminOnly`),
    replacing `Check_System32_IsAdminOnly`. Pure `DaclProblem` tests show that an inherit-only
    ACE on an ancestor is ignored and that `FILE_DELETE_CHILD` for Users on an ancestor fails.
- **Why:** the scan found that the plan failed any write right on any ancestor, and `C:\` grants
  Authenticated Users folder creation, append and an inherit-only Modify ACE, so no real install
  path, `System32` included, could ever pass.
- **Cost if wrong:** if a right the ancestor rule lets through does let a user replace or redirect
  the install folder, a copy there passes the audit, and once a later milestone elevates from it
  the user sees a genuine UAC prompt for swapped files, the gap R84 closes. The ancestor list is
  one set in `DaclProblem` and its tests, so tightening it is a small change.

### R119: Malformed and unterminated value data

- **Decision:** Task 3 stands, and Review Focus 4 now matches it.
  - Only a number of the wrong length, an odd-length string or an unknown type code falls back to
    hex with a "Malformed" note.
  - A REG_SZ without its terminator shows its text with the note "Not NUL-terminated".
  - A REG_MULTI_SZ without the final empty string shows its strings with the note "Missing the
    final empty string".
- **Why:** the scan found Review Focus 4 asking for hex in both string cases while Task 3's tests
  decode them to text, so a reviewer following Review Focus 4 would reject correct Task 3 code.
  Showing the text loses nothing and matches VIEW-03's decoded display.
- **Cost if wrong:** a string whose data was cut short reads as ordinary text to anyone who misses
  the note; the note and the hex view are the only signs of the damage.

### R120: No live registry in unit tests; ForRoots skips the hivelist

- **Decision:**
  - Task 5's `Bitness32_OpensWithWow64_32Key` becomes `AccessMask_MapsViewToWow64Flag`, a pure
    test that `LiveSource.AccessMask` gives `KEY_READ` plus `KEY_WOW64_64KEY` or
    `KEY_WOW64_32KEY`. The live, read-only 32-bit read of `HKLM\SOFTWARE` moves to Task 21's
    benchmark self-check, which CI runs as "Benchmark self-check".
  - `LiveSource.ForRoots` never reads the live hivelist, so its keys never carry
    `KeyFlags.HiveRoot` (`QueryKey_ForRootsSource_NeverSetsHiveRoot`).
- **Why:** the scan found a Task 5 unit test reading the live `HKLM\SOFTWARE`, and a `ForRoots`
  source over a `TempHive` consulting the live hivelist, both against spec 12.2's rule that unit
  tests never touch the real registry; a `TempHive` can't hold a WOW64 redirect.
- **Cost if wrong:** a fault in opening the 32-bit view shows in the self-check, not in
  `dotnet test`, and no unit test checks `HiveRoot` on a real hive root, so a wrong hivelist
  lookup first shows in the UI tests or in use.

### R121: The no-write-rights policy test matches whole tokens

- **Decision:** `LiveSource_OpensKeysWithReadAccessOnly` matches access-right names as whole tokens
  with a `\b` regex: `DELETE`, `KEY_WRITE`, `KEY_SET_VALUE`, `KEY_CREATE_SUB_KEY`,
  `KEY_ALL_ACCESS`, `WRITE_DAC`, `WRITE_OWNER`, `GENERIC_WRITE`, `GENERIC_ALL` and
  `MAXIMUM_ALLOWED`. `_` is a word character, so `ERROR_KEY_DELETED` and `STATUS_KEY_DELETED` stay
  allowed.
- **Why:** the scan found the test searching for the substring `DELETE`, which also matches the two
  error names Task 5 needs to map a deleted key to NotFound, so the test would fail on correct
  code or the mapping would be dropped.
- **Cost if wrong:** a write right written as a number, such as `0x10000`, passes the test; the
  read-only rule then rests on review and on M2's architecture test.

### R122: ViewModels localize through ShellServices

- **Decision:** `ShellServices` (Task 12) gains `Func<string, string> Localize`.
  - The App wires it to the `.resw` loader (`ResourceLoader.GetString`); tests pass `EnUs.Get`,
    which reads the en-US `.resw`.
  - Every ViewModel that shows text takes its strings through it; Task 9's `OperationRunner`,
    which comes before `ShellServices`, takes the function directly.
  - Tests compare shown text with `EnUs.Get(key)`, never an English literal. Tasks 9, 12, 13, 15
    and 16 changed to match.
- **Why:** the scan found that only `CommandTable` and `PaletteViewModel` took a localize function,
  so the status bar, details, audit and toast ViewModels would hard-code English and their tests
  would pin it, against spec 6.10's "strings live in .resw from day one".
- **Cost if wrong:** one more constructor parameter on every ViewModel with text, and tests no
  longer catch a change to the English wording, only a missing key.

### R123: UI tests, the pseudo-localized run and the Defender gate run only in CI

- **Decision:** in Tasks 17 to 20 the implementer builds and runs the non-UI tests locally, as R4
  asks, and nothing more.
  - Never locally: publishing and launching `HiveMind.exe`, the UI tests, the pseudo-localized
    run, and the Defender gate or any of its scenarios.
  - Each of those tests' RED step is recorded in the task report as written before the
    implementation, and isn't pushed on its own (R8). GREEN is the CI run after the push.
- **Why:** the scan found Tasks 17 to 20 publishing and running the UI tests locally, and Task 20
  running the gate, so they would launch `HiveMind.exe` on the laptop. Phase 0 kept that work in
  CI (R5, R110), and the owner never wants an agent to launch `HiveMind.exe` on the laptop.
- **Cost if wrong:** every UI failure costs a push and a full CI run instead of a local rerun, and
  none of these tasks is done until its CI run is green.

### R124: Scenario 03 and the gate's test mode

- **Decision:** Task 20 leaves `Invoke-DefenderGate.ps1` and its test mode alone. Test mode runs no
  scenario, and CI still asserts an empty `scenarios` array in its PowerShell 7 and 5.1 steps.
  - `eng/release-gate/scenarios/03-browse-and-export.ps1` joins 01 and 02, so the gate runs it on
    the release VMs.
  - A separate step on the x64 `windows` job, "Defender scenario 03 (portable copy)", runs scenario
    03 against a portable copy of the signed publish folder (R110) and fails on a non-zero exit
    code.
  - Scenario 03 never runs locally (R123).
- **Why:** the scan found Task 20 expecting the gate's test mode to run and report scenario 03,
  which that mode can't do without breaking the contract CI checks, and the script wasn't in Task
  20's files.
- **Cost if wrong:** CI proves that scenario 03 works, not what Defender makes of it, so a
  detection it triggers shows up only on the release VMs, late in a release.

### R125: The ARM64 job builds the trust fixtures too (amends R60)

- **Decision:** Task 21 adds the "Trust fixtures" step to `windows-arm64-tests`, as in the x64
  job, so the `PeerVerifier` fixture tests run on ARM64, and the job checks that the trust tests
  ran. This amends R60. If the fixtures can't be built on the ARM64 runner, the step and that check
  are dropped, R60 stands, and the task report says why.
- **Why:** the scan found Task 21 adding the step although R60 keeps the fixtures in the x64 job.
  R109 already puts certificate work on the ARM64 runner, so the fixtures add no new kind of work
  there, and they test the signer, catalog hash and catalog lookup that R60 left unchecked on
  ARM64.
- **Cost if wrong:** a longer ARM64 job, and if the ARM64 image lacks a tool the fixture script
  needs, Task 21 spends CI runs finding out before it falls back to R60.

### R126: Export golden files are binary and exporters write CRLF

- **Decision:**
  - `.gitattributes` marks `tests/HiveMind.Core.Tests/Export/Golden/*` as `binary`, so git never
    converts their line ends.
  - Every exporter writes CRLF on any OS: `.reg` as regedit does, CSV per RFC 4180, and JSON
    through `JsonWriterOptions.NewLine = "\r\n"`.
- **Why:** the scan found that `* text=auto` and `*.json text` would give the golden CSV and JSON
  LF line ends on a Linux checkout, and that `Utf8JsonWriter` indents with `Environment.NewLine`,
  so the byte-for-byte golden tests would fail on the Linux job.
- **Cost if wrong:** JSON exports carry CRLF on every OS, which some Unix tools show as a stray
  `\r`, and git shows no line diff for a golden file that changes.

### R127: Plan fixes with one obvious answer, found by the M1 pre-flight scan

- **Decision:** the M1 plan takes these fixes, each with the one answer that fits:
  - F2: Task 4's `FakeRegistrySource` gains `int CallsFor(RegistryPath path)`, which counts calls
    on that path or below, with a test of its own; Tasks 8 and 10 assert with it.
  - F5: Task 5's owner test compares with `TokenOwner` (`WindowsIdentity.Owner`), not
    `TokenUser`: an elevated CI runner's default owner is BUILTIN\Administrators.
  - F8: `src/HiveMind.Interop/System/` becomes `src/HiveMind.Interop/Platform/` (namespace
    `HiveMind.Interop.Platform`), so it doesn't shadow `System` inside `HiveMind.Interop`.
  - F11: `KeyGesture.Key` holds `VirtualKey` names and the App binds with `Enum.Parse`; Delete
    shows as `Del`, and Task 9 asserts it (`KeyGesture_DeleteKey_ShowsAsDel`).
  - F12: Task 9's Produces lists `TestDispatcher.UiThreadId` and `Task DrainAsync()`.
  - F13: Task 14's import test is async; the CopyPath NUL-name reason test moves to Task 16.
  - F14: Task 4 consumes Task 2's `PathParser`, and its NotFound test asserts `NativeError == 2`.
  - F15: Task 7's round-trip tests compare sets and maps by set and map equality.
  - F16: Task 6's `Append_AfterFlushFault` arms `FailNextFlush` after `CreateOnStream` returns,
    since creating the journal flushes its header.
  - F17: Task 6 adds `tests/HiveMind.Core.Tests/Journal/JournalTestData.cs` with `HeaderSize = 62`.
  - F18: Task 6's `DirectorySecurity` test carries a method-level `[SupportedOSPlatform("windows")]`
    and `Assert.SkipUnless`; Core.Tests gets no assembly-level attribute.
  - F19: `UserJournal` writes segments directly into the directory it is given; AppServices passes
    `<dataRoot>\journal` (Tasks 6 and 17).
  - F22: Task 21's Benchmarks project also references `HiveMind.Interop`, and its
    `packages.lock.json` changes.
  - F24: `FileSystemProblem` moves to Core as `HiveMind.Core.Platform.FileSystemProblems.Describe`,
    which the status bar (Task 12's `HostInfo`) and `InstallFolderAudit` (Task 15) both use.
- **Why:** the scan found each one as a gap or contradiction between tasks with a single sensible
  fix: a member used before any task produced it, a test that fails on correct code, or a clashing
  name.
- **Cost if wrong:** each is a line or two of the plan; a wrong one shows as a build error or a
  failing test in the task that meets it, and the controller fixes it in that task's review.

### R128: The value list words the decoder's notes from resources (extends R122, amends R119)

- **Decision:** Task 3's `DecodedValue` gains `ValueNoteKind NoteKind` (None, Malformed,
  Truncated, NotResolved, NotNulTerminated, MissingFinalEmptyString), and Task 11's value list
  shows text only through `localize`.
  - A value carries at most one note, by precedence: Malformed, then Truncated, then NotResolved,
    then the two string notes. A truncated string is never resolved and never noted as
    unterminated.
  - Core's English `Note`, the multi-string summary and the `ValueDecoder` constants stay, for
    tests, logs and exports; the UI never shows them.
  - `ValueListViewModel` takes `Func<string, string> localize`, as R122 asks of every ViewModel
    with text. Its default row, empty states, multi-string summary and notes come from `.resw`
    keys, and its tests compare with `EnUs.Get`.
  - `ValueRowViewModel` gains `DataNote`, the decoder's note, which Task 17 shows as the Data
    cell's tooltip. `Note` stays the M4 guide note, empty in M1.
  - An unknown type code shows hex with no note and is not malformed. R119 grouped it with the
    malformed cases; vendors define their own codes, such as the device property types, so
    "Malformed" would mislead.
- **Why:** spec 6.10 keeps strings in `.resw` from day one, but R122 named the ViewModels of
  Tasks 9, 12, 13, 15 and 16 and missed Task 11, whose tests pinned "(Default)", "(value not set)"
  and both empty states in English. The decoder's notes had no place in the M1 UI at all, since
  the Note column is reserved for M4; R119 counts on that note as the only sign of damaged data.
- **Cost if wrong:** one enum and one row property, and Task 11 builds its own text from the kind,
  the entry and the type name. If the English notes and the `.resw` wording drift apart, the logs
  and the UI word the same problem differently.

### R129: Win32 names for the string types, a capped expansion, quiet empty strings (Task 3)

- **Decision:** the controller's inspection of Task 3 settles four things the plan left open.
  - `RegValueType` names the string types `Sz`, `ExpandSz` and `MultiSz`, as `DWord` and `QWord`
    already follow the Win32 names. Analyzer rule CA1720 refuses a member named `String`, and
    product code doesn't suppress analyzer rules.
  - `ValueDecoder` expands a `REG_EXPAND_SZ` with its own loop, which works as
    `ExpandEnvironmentStrings` does (a defined `%NAME%` is replaced; an undefined name or a lone
    percent sign stays as written) and gives up past `MaxExpandedLength`, 32,768 characters, the
    limit Windows documents for that call. Past it the value shows its raw text and no expansion.
  - A `REG_SZ`, `REG_EXPAND_SZ` or `REG_MULTI_SZ` of zero bytes is an empty string, or an empty
    list, with no note. A `REG_MULTI_SZ` of one NUL is also an empty list.
  - An `IIndirectStringResolver` returns null rather than throw; `Decode` doesn't catch what a
    resolver throws. Task 5's resolver owns that promise.
- **Why:** a value of a few thousand `%PATH%` references fits in the 64 KiB preview and expanded
  to millions of characters, for every row the list showed (Review Focus 4: crafted values must
  not exhaust memory). Programs write empty strings as zero bytes all the time, so a "Not
  NUL-terminated" note on each would be noise that hides the notes that matter.
- **Cost if wrong:** the expansion is one small loop to keep in step with Windows; a value whose
  real expansion passes 32,768 characters shows no expansion, as the API would fail on it too.

### R130: LiveSource opens keys through RegOpenKeyEx and reads HKCR through Win32 (Task 5)

- **Decision:** before Task 5, the controller amends how `LiveSource` reaches a key.
  - A path with no NUL in any name opens with one `RegOpenKeyEx` call from the root handle with
    `KEY_WOW64_64KEY` or `KEY_WOW64_32KEY`. Only the names from the first NUL on open with
    `NtOpenKeyEx`, relative to the handle before them.
  - Under HKCR, enumerating and querying use `RegEnumKeyEx`, `RegEnumValue`, `RegQueryInfoKey` and
    `RegQueryValueEx` on the merged handle. Elsewhere the `Nt` calls stay as planned, for counted
    names, key flags, link targets and partial value reads.
  - An HKCR value larger than the 64 KiB preview shows an empty preview until it is read in full,
    because `RegEnumValue` returns no data when its buffer is too small.
- **Why:** the spec (7.3) asks for the documented Win32 functions and keeps the `Nt` calls for NUL
  names, links and key flags. The plan had opened every name with `NtOpenKeyEx`. The HKCR merge of
  HKLM\SOFTWARE\Classes and the user's classes lives in the Win32 layer, so a kernel enumeration of
  an HKCR key lists one half: HKCR\CLSID would have shown only the user's few entries. The 32-bit
  view is documented for `RegOpenKeyEx` with `KEY_WOW64_32KEY`, not for `NtOpenKeyEx`.
- **Cost if wrong:** two code paths for reads, Win32 under HKCR and `Nt` elsewhere. A NUL-named key
  under HKCR opens in only one half of the merge, and its flags describe that half. Task 21's
  navigation self-check still proves the 32-bit view on a real machine.

### R131: KeyAttributes, and a user's classes below HKU (Task 4)

- **Decision:** the controller's inspection of Task 4 settles two things.
  - The key-kind enum is `KeyAttributes`, not `KeyFlags`, named as `FileAttributes` is. Analyzer
    rule CA1711 refuses a type name that ends in `Flags`, and product code doesn't suppress analyzer
    rules (as R129 ruled for CA1720). `KeyDetails` keeps the property name `Flags`. The plan's later
    tasks use the new name.
  - `Wow64Keys.Classify` treats `HKU\<SID>_Classes` and `HKU\<SID>\Software\Classes` as it treats
    HKCR and its two halves, so `CLSID` and the other redirected class keys are marked when a user's
    classes are browsed through HKU.
- **Why:** `HKU\<SID>_Classes` is the hive `HKCU\Software\Classes` shows. Without the rule the tree
  would have marked a key redirected under HKCU and left the same key unmarked under HKU (NAV-08).
- **Cost if wrong:** a key directly below HKU whose name ends in `_Classes` but isn't a user's
  classes hive would be marked as one; Windows gives that name only to those hives.

### R132: Copy forms are paths, not shell arguments (Tasks 2 and 14)

- **Decision:** the owner's review pass over Tasks 1 to 4 settles what the copy forms promise.
  - The reg.exe form stays as Task 2 wrote it: the key path in double quotes, as reg.exe reads its
    argument. It doesn't escape `%`, `$` or the backtick.
  - The PowerShell form is the provider path for `-LiteralPath`. It doesn't escape the wildcard
    characters `[`, `]`, `*` and `?`.
  - Pasting trims surrounding whitespace (NAV-04), so a key name that ends in a space survives a
    copy and a paste only in the quoted reg.exe form and the bracketed `.reg` header. A test pins
    this.
- **Why:** cmd.exe expands `%NAME%` inside double quotes and PowerShell expands `$name` inside
  them, so no one quoting serves both shells. Escaping wildcards with backticks for `-Path` would
  break the same text under `-LiteralPath`, which the parser also reads. Trimming is what makes a
  path copied from a web page or a document work. This settles the `%` item Task 2 parked.
- **Cost if wrong:** a rare key name with `%NAME%` or `$name` expands when pasted into a shell, and
  reg.exe reports that the key isn't found; a shell-specific form can be added later. A name with
  a trailing space, the kind used to hide a key next to a real one, pastes back without the space
  from the unquoted forms.

### R133: Nothing with a NUL goes to the clipboard (amends Task 16's test)

- **Decision:** when a name in the current key's path holds a NUL, every Copy path command is
  disabled, the native form included. `DisabledReason` is the `CopyPath_NameHasNul` string, which
  says that a name in the path has a NUL character and the clipboard can't carry one. Task 16's
  test becomes `CopyPath_NulName_EveryFormatDisabled_WithReason`. `PathFormatter` still
  formats such a path in the native form (Task 2's test), for logs and the journal.
- **Why:** the clipboard's text formats end at the first NUL, so a copied `HKLM\SOFTWARE\a<NUL>b`
  would paste as `HKLM\SOFTWARE\a`, a different key. The plan's Review Focus forbids silently
  writing a different name. Task 16's test had left the native form enabled.
- **Cost if wrong:** the path of a NUL-named key can't be copied. The address bar shows it with
  U+2400, and an export lists it.

### R134: Task 5's test route, its measured limits and an owner with no name (Task 5)

- **Decision:** the controller's inspection of Task 5 accepts four changes from the plan.
  - The denied-key test writes its hive offline with `offreg.dll` from System32, in the test kit
    only. The key grants Everyone read and the user nothing more, and the test queries it on a
    thread that impersonates a copy of the process token with Everyone set to deny-only. It skips
    only when System32 has no `offreg.dll`; both Windows CI legs ran it.
  - The huge values in the tests are 1,040,000 bytes, because a loaded app hive refuses a value of
    1 MiB or more. That is still about sixteen times the preview limit.
  - `KeySecuritySummary.OwnerName` is null when the owner's SID can't be looked up, as Task 4's
    contract says, rather than a copy of the SID. The details pane shows `OwnerSid` then.
  - A watch's `changed` callback runs on a thread-pool thread and must not throw, because an
    exception there ends the process. Task 13's `WatchCoordinator` only posts to the UI dispatcher
    from it.
- **Why:** a loaded app hive refuses `SetAccessControl`, and `RegLoadAppKey` refuses a hive that
  holds a key its loader can't read, so the plan's route couldn't build the test. The token only
  loses rights, only on the test's own thread: nothing is elevated and the live registry is never
  touched (R120). `offreg.dll` stays on the forbidden-binaries list, so it can't ship.
- **Cost if wrong:** a Windows image without `offreg.dll` would skip the denied-key and read-only
  tests; the CI log names the skip, and the inspection of each later CI change reads it.

### R135: Journal segment names stay unique and in order (Task 6)

- **Decision:** a journal segment is a file whose name matches `^[0-9]{8}T[0-9]{6}Z\.hmj$`; other
  files in the folder are ignored, and the newest segment is the ordinal maximum. A new segment's
  stamp is the later of the current time, to the second, and the newest existing stamp plus one
  second.
- **Why:** two segments in the same second, from a crash and a quick restart or a roll right after
  a recovery, would get the same name, and `JournalWriter.Create` never overwrites a file. A clock
  set back would make the newest segment by name an old one.
- **Cost if wrong:** a segment's name can run a few seconds ahead of the time it was created. Its
  header holds the true time.

### R136: A segment with a bad header chains to the one before it (Task 6)

- **Decision:** when the newest segment's header is bad, the new segment chains to the last good
  hash of the newest earlier segment that has one, or starts a fresh chain when there is none. The
  damaged file is kept unchanged.
- **Why:** the verifier reports an empty last good hash for a bad header, and `Create` rejects a
  hash that isn't 32 bytes. Without this, a crash while a segment was being created would stop the
  journal from opening again, and every later audit record would be lost.
- **Cost if wrong:** none known. A reader sees the chain skip the damaged segment, which is kept
  for inspection.

### R137: The per-user journal retries a failed write once (Task 6)

- **Decision:** `UserJournal.Record` holds its own lock. On an `IOException` from `Append`, it
  reopens the newest segment the way `Open` does, rolling to a new segment when the old one fails
  verification, and appends once more. An exception from the reopen or the retry reaches the
  caller, and the next `Record` reopens before it appends. The seam the tests use to inject the
  fault is internal.
- **Why:** a transient disk fault shouldn't lose an audit record or leave the journal unusable
  for the rest of the session. A record cut short on disk is the case a full disk leaves, and the
  recovery path for it already exists.
- **Cost if wrong:** the retry is at-least-once. When a fault strikes after the bytes landed, the
  record appears twice in the journal, which is better than an audit record lost.

### R138: The data root's checks are exact (Task 6)

- **Decision:** the SID pattern is anchored with `\A` and `\z`, because `$` in .NET also matches
  before a final newline. The portable folder's write probe opens `.write-test` with
  `FileMode.Create` and `FileOptions.DeleteOnClose`.
- **Why:** a SID that ends in a newline would otherwise pass and become part of a folder name. A
  probe file left by a crash would otherwise make the folder look unwritable and force the
  fallback.
- **Cost if wrong:** none known.

### R139: One journal writer per folder (Tasks 6 and 17)

- **Decision:** `UserJournal` holds `journal.lock` in its folder for as long as it is open,
  opened for writing and shared for reading only, as the segments are. A second
  `UserJournal.Open` on the folder throws `JournalInUseException`, an `IOException`. AppServices
  (Task 17) opens the journal before it reads or writes settings, favorites or the session; when
  the journal is in use, the app says "HiveMind is already open for this account." and exits.
  The UI tests' `AppSession.Restart` waits for the old process to exit before it starts the new
  one.
- **Why:** a second HiveMind for the same user, from a double-click or a second shortcut, would
  otherwise fail with a bare sharing error. When the newest segment had passed 64 MiB or was
  damaged, it would instead start a segment of its own, and the copy already running would find
  its own writes refused. A typed error lets the app give a plain message. The open handle is the
  lock, not the file, so a crash leaves nothing behind that blocks the next start.
- **Cost if wrong:** a second launch shows a message instead of bringing the first window
  forward. Handing the first window the second launch's path can come later without changing the
  journal. Outside Windows the lock is advisory and doesn't hold, and HiveMind runs only on
  Windows.

### R140: Settings changes are journaled against the last saved state (Task 7)

- **Decision:** `SettingsStore.Save` compares with the settings the store last loaded or saved,
  loading first when it hasn't, and writes one `settings.changed` record for each property that
  changed, with the old and new values. Enums are written by name, booleans as `true` or `false`
  and numbers in the invariant culture. The tips already shown and the value-column widths are
  saved but not journaled.
- **Why:** a diff against the defaults would journal settings the user never touched. Column
  widths change on every drag and tips on every dismissal, and a record for each would bury the
  changes an auditor looks for.
- **Cost if wrong:** an auditor can't see when a column was resized or a tip dismissed. Neither
  changes what HiveMind does to the registry.

### R141: A damaged settings file never stops HiveMind from starting (Task 7)

- **Decision:** a store file is damaged when it isn't JSON, has an unknown `SchemaVersion`, names
  an enum value that doesn't exist, or has a null where the type allows none. The file is renamed
  to `<name>.corrupt-<UTC stamp>`, with `-2`, `-3` and so on when that name is taken, and the
  store returns its defaults. `Load` never throws for a damaged or unreadable file; when the
  rename fails too, `LastLoadProblem` says so. `Save` creates the data folder when it is missing
  and writes through a `.tmp` file that is flushed to disk before it replaces the original.
- **Why:** a hand edit or a crash mid-write must not lock the user out of the app, and a kept
  copy lets them recover what they had. Two damaged loads in one second would otherwise collide
  on the copy's name.
- **Cost if wrong:** when the rename fails, the next save replaces the damaged file, and what it
  held is gone.

### R142: Favorites are checked on save, and an imported file is not trusted (Task 7)

- **Decision:** `FavoritesStore.Save` rejects a hotkey outside 1 to 9, a hotkey used twice, an
  empty or repeated id, and an empty name or path. `favorites.json` and the export file share one
  format. `ImportJson` throws `FormatException` for a file that isn't a favorites export, and
  otherwise returns a list `Save` accepts: it skips entries whose path doesn't parse, stores each
  path in its full form, clears a hotkey that is out of range or already taken, names an unnamed
  favorite after its key and gives a missing or repeated id a new one.
- **Why:** an import comes from outside HiveMind. One bad entry shouldn't cost the rest, and a
  list that `Save` would reject would leave the favorites pane unable to save.
- **Cost if wrong:** an imported favorite can lose its hotkey without a word. The pane shows the
  favorite, and the user can set the hotkey again.

### R143: The saved session is kept small and in range (Task 7)

- **Decision:** the path history is stored most recent first and capped at 50 entries on save
  and again on load. `SessionStore.Load` drops a tab whose path doesn't parse and moves the active
  tab back into range.
- **Why:** the address bar keeps 50 paths (Task 12), and a hand-edited `session.json` shouldn't
  restore a tab that can't open or point the active tab past the end of the list.
- **Cost if wrong:** a tab with a path that doesn't parse is lost from the restored session
  without a notice.

### R144: Tasks 1 to 6 reach main before M1 ends (owner request)

- **Decision:** on 2026-12-07 the owner asked for every branch to be merged. Every other branch was
  already in `main`, so the only merge was the M1 branch, carrying Tasks 1 to 6. It went through
  a pull request with a merge commit after `linux-tests`, `windows` and `windows-arm64-tests`
  passed, as R81 did for Phase 0. M1 goes on from the same branch, fast-forwarded to the merge,
  and the rest of the milestone reaches `main` by a second pull request after the whole-branch
  review. That review still starts where the branch began, so it covers all 22 tasks. Branches
  already merged stay on GitHub until the owner says to delete them.
- **Why:** R116 had M1 reach `main` in one pull request after Task 22, and the owner's request
  overrides that. Tasks 1 to 6 build and test on their own, and nothing in them writes to the
  registry or opens a window.
- **Cost if wrong:** until M1 ends, `main` holds libraries with no app on top of them. Nothing is
  released from `main` before the owner calls HiveMind finished (R75).

### R145: The first release follows M1 (amends R75)

- **Decision:** on 2026-12-07 the owner said: "As long as the program is functional, I'm ready for
  a release." HiveMind is functional once M1 is done: it opens, browses the live registry
  read-only, copies paths, keeps favorites and exports. So the first release is prepared after M1
  passes its whole-branch review and reaches `main`. It is a GitHub pre-release and ships unsigned
  (R89). The release checklist in `docs/release/release-process.md` still applies, including the
  full notices (R76), no `OWNER-TODO` (R44), the Defender gate on the VMs (R88) and the unsigned
  mode. Its notes say that M1 is read-only and that editing arrives with M2. The tag and the
  publish still wait for the owner's go, and the permissions audit still follows the release
  (R73).
- **Why:** M1 is the first build a person can use. Before it there is no window with registry
  content in it.
- **Cost if wrong:** someone who expects a registry editor to edit finds a read-only browser. The
  notes say so first.

### R146: Usability sessions and manual accessibility checks don't hold up a release (amends R85)

- **Decision:** the owner didn't know how to answer either question, so the controller decided
  both. The usability sessions in `docs/ux/usability-test-plan.md` stay optional: they run when
  the owner finds admins, and until then the release notes ask for feedback through GitHub
  issues. R85's rule that the results arrive before the first release is dropped. The manual
  accessibility checks (an Accessibility Insights FastPass, text at 225%, high contrast and a
  Narrator walk-through) become a step-by-step checklist, written in M1 Task 22, that a person
  who has never used those tools can follow in about 15 minutes. The owner runs it on the release
  candidate if they choose. If nobody has run it, the release notes say the manual checks weren't
  done.
- **Why:** the owner can't find admins on demand, and a read-only tool shouldn't wait for them. A
  short checklist makes the manual checks something anyone can do. The automated accessibility
  scans in CI still run on every build.
- **Cost if wrong:** an accessibility or usability fault reaches the first release. M1 can't change
  the registry, so the fault can't damage anything, and the fix ships in the next release.

### R147: What Task 7 settled beyond the plan (Task 7)

- **Decision:** a store file without a `SchemaVersion` reads as format 0, so it is damaged like
  any other unknown format. An enum value is accepted in any letter case, or as the number of a
  value that exists, and the next save writes it by name; a number with no value behind it is
  still damage. A session tab that is null, has no path or has an unknown bitness makes the whole
  `session.json` damaged, because R141 treats a null where the type allows none as damage; only
  a path that doesn't parse costs just its own tab (R143). Every store's `Save` refuses, with
  `ArgumentException`, a value its `Load` would call damaged. A property missing from
  `settings.json` keeps its default, which the source generator would otherwise reset. Nothing
  checks `ExpandAllLimit` or the window layout for range when they load: Task 10 treats a limit
  below 1 as the default, and Tasks 16 and 17 fit a restored window onto a screen.
  `LastLoadProblem` can quote a Windows message that names the file's full path. Only the user
  at the machine sees it, and it is never journaled.
- **Why:** a file without a version can't safely be read as any version. Refusing `dark` or `2`
  would set aside a whole settings file over a hand edit that names a real setting. A save never
  writes a file that the next start would set aside.
- **Cost if wrong:** a hand-edited session with one broken tab loses all of its tabs, not just
  that one. The damaged copy is kept, so the user can recover them.

### R148: What the exporters do where the plan leaves a choice (Task 8)

- **Decision:** `.reg` files wrap hex data the way regedit does: after a byte and its comma, a
  line that has reached 77 characters ends with a backslash and the next starts with two spaces,
  so a continuation line holds 25 bytes. A `REG_SZ` is written quoted only when its data ends in
  one NUL and holds no other NUL, CR or LF; otherwise REGEDIT5 writes it as `hex(1):` and
  REGEDIT4 skips it. A key or value name with a NUL is skipped in `.reg` files, with its
  subtree, and kept in CSV and JSON. A 32-bit-view export adds a comment line saying to import
  it with `reg import <file> /reg:32`. A key that can't be read for a reason other than access
  or deletion is skipped as "The key couldn't be read". `ExportScope.ValueNames` filters only
  the key the export starts from. A CSV field that starts with `=`, `+`, `-`, `@`, a tab or CR
  gets a leading apostrophe.
- **Amended at Task 8's inspection:** a `REG_SZ` is quoted whenever regedit's own export quotes
  it: its data is whole UTF-16 code units, and its text, up to the first NUL if there is one,
  holds no CR or LF and is followed only by NULs. So an empty, unterminated or NUL-padded string
  is quoted, and an import writes its text and one NUL. Only data regedit would cut short (an
  odd length, text after a NUL, a line break) stays `hex(1):` in REGEDIT5 and is skipped in
  REGEDIT4. A name with a CR or LF is left out of `.reg` files as "The name contains a line
  break, which .reg files can't carry". REGEDIT4 writes in the system's ANSI code page, or in
  1252 where the code-pages provider knows none. The CSV and JSON data column holds the whole
  value, not the value list's 64 KiB preview, and the last write time is UTC ending in `Z`.
  JSON keeps the default encoder, which writes `+`, `"` and every character past ASCII as
  Unicode escapes: valid JSON that reads back to the same text.
- **Why:** a file regedit and `reg import` read the same way HiveMind wrote it, and no value
  silently changed on the way out. Quoting a string with text after a NUL or a line break would
  cut it or break the file on import. Matching regedit wherever regedit is safe keeps a HiveMind
  file comparable with one regedit wrote: the REGEDIT5 output was checked byte for byte against
  `reg export` on six keys, one of them a 31-key subtree, and matched exactly. A raw line break
  in a name would start a line that an import reads as a key or a value of its own. A `+00:00`
  offset would have its plus sign escaped in JSON.
- **Cost if wrong:** a `.reg` file can differ from regedit's own export in layout. An
  unterminated or NUL-padded string comes back from an import with one terminating NUL, not its
  original bytes, as it does from regedit's own file.

### R149: The tree takes its strings through the localize function (Task 10)

- **Decision:** `TreeViewModel` takes `Func<string, string> localize` as its last constructor
  parameter. A row's `AutomationName` (its name, expanded or collapsed, its level and its badges)
  is built from `.resw` keys through it, and the test compares it with text built from
  `EnUs.Get`. Task 12's `KeyTabViewModel` passes `ShellServices.Localize`; Task 21's
  benchmark passes any function, since it reads no text.
- **Why:** R122 has every ViewModel that shows text take its strings through the function, and
  a screen reader speaks `AutomationName`. The plan's signature for the tree came before R122
  and wasn't changed with Tasks 9, 12, 13, 15 and 16.
- **Cost if wrong:** one more constructor parameter, and a test that no longer pins the
  English wording of a row's name.

### R150: What the value list counts, and how its empty states word a count of one (Task 11)

- **Decision:** the value list's rows and counts follow these rules.
  - The default row is always the first row, whatever the sort column and direction, as regedit
    shows it. A key with no default value shows the placeholder row (`Values_DefaultName`,
    `REG_SZ`, `Values_ValueNotSet`). The placeholder is a row, not an entry: `Entries` holds
    the key's own values only, and every count is a count of `Entries`.
  - A key with no values keeps the placeholder row and sets `EmptyStateText` from the key's
    subkey count, which the load reads with `QueryKey` on the thread pool: `Values_NoValues`
    for two or more, `Values_NoValuesOneSubkey` for one, and `Values_NoValuesOnly` ("This key
    has no values.") for none or when the count can't be read.
  - A filter that hides every row of a key with values sets `Values_NoMatches` with the filter
    text and the count, or `Values_NoMatchesOne` when the key has one value.
  - Names are shown through `RegistryNames.ForDisplay`, as the tree shows them.
  - No UI-thread action adds more than 256 rows, so a key with tens of thousands of values
    fills the list in batches, as the tree does (R72).
- **Why:** the plan's tests pin the two-or-more wording only. "Its 1 subkeys" and "see all
  1" read badly in English, and a translator needs a separate string for a count of one in
  most languages. Counting the placeholder would tell the user a key with no values has one.
- **Cost if wrong:** three more `.resw` strings, and a sort that never moves the default row.
- **Amended at Task 11's inspection:** a Data or Decoded cell shows at most 1,024 characters
  of its text (`ValueListViewModel.CellTextLimit`), never cut inside a surrogate pair, worded
  with `Values_Shortened`. The row's screen-reader name speaks the shortened text, and the
  filter still matches the whole data. A 64 KiB binary preview is about 196,000 characters of
  hex: no column is that wide, a screen reader would read all of it, and the view would lay it
  out again on every scroll. The whole value is in an export (R148) and in M2's value editor.

### R151: Exports follow symbolic links, but never around a loop (F-LOOP, after Task 11)

- **Decision:** an export follows a symbolic link below its scope key, as regedit does, within
  these limits.
  - The walk reads every key it reaches with `QueryKey`, so it knows which keys are links.
    `KeyDetails` gains `NativePath`: the key's full kernel name after any link is followed,
    such as `\REGISTRY\MACHINE\SOFTWARE\Contoso`, or null when the source can't tell.
  - A link below the scope key is skipped and reported (`SkipReasons.LinkLoop`) when its
    `NativePath` is the `NativePath` of a key on the walk's current chain, from the scope key
    down to the link's parent, or an ancestor of one. Where those paths are unknown, a link
    whose `LinkTarget` matches a link the chain already followed is skipped the same way.
  - A link whose target is in SAM or SECURITY is skipped as locked, the scope key included,
    and `LiveSource.QueryKey` describes such a link without following it (SEC-06).
  - The walk goes no deeper than 512 names below the root, the registry's own nesting limit
    (`ExportWalker.MaxDepth`); a key past it is skipped and reported (`SkipReasons.TooDeep`).
- **Why:** a link back to the scope key or an ancestor nests the same keys until the kernel
  gives up, and two such links grow the file exponentially, so an export would hang or fill
  the disk. Skipping every link would be simpler but would lose real data:
  `HKCU\Software\Classes` is a link, and an export of `HKCU\Software` must hold it. A walked
  path can run through links, so only the kernel's own name for a key tells two keys apart.
- **Cost if wrong:** one more `QueryKey` per key in a `.reg` export, and one more kernel call
  in each `QueryKey`.

### R152: Task 13 runs in two parts (Task 13)

- **Decision:** Task 13 runs as two tasks, each with its own commit.
  - 13a adds `KeyDetailsViewModel` and `WatchCoordinator` and their tests, in new files only.
  - 13b wires both into the tab: the details load, change watching, the `ChangedExternally`
    badge, `KeyTabViewModel : IDisposable`, the `RevealAsync` doc fix and the tab's tests.
  - The task runner gains a context discipline. After a reset, the implementer reads its state
    file first; it reads code a member at a time, never a whole source file; it has failing
    tests within 15 tool calls; and it writes its report as it goes.
  - Implementers run at high effort from 13a on, not at the session's maximum. The brief
    carries the design, and the controller inspects every task.
- **Why:** the first run of Task 13 stopped at the usage limit having written nothing. Most of
  its reads were whole files, read again and again, and one task's context could not hold the
  tab, the tree, the value list and two new classes at once.
- **Cost if wrong:** one extra dispatch and one extra commit, and some depth on a hard bug.

### R153: What Task 13a settled beyond the plan (Task 13a)

- **Decision:**
  - After each change it handles, `WatchCoordinator` replaces the key's watch: it opens a new
    watch, then disposes the old one, so the key is never unwatched in between. A key that
    can't be opened again leaves the watched set, and the tab adds it back the next time it
    sets the visible keys.
  - `WatchCoordinator.WhenOpenedAsync` joins the plan's interface. The opens run on the thread
    pool (R72), and tests need to wait for them; the app never awaits it.
  - The details pane takes 23 `Details_*` strings where the plan named six, among them a
    `Wow64Text` for each view, the order of the key's flags and the security texts.
  - The coordinator's change callback catches every exception, with a comment saying why.
    `LiveWatch` calls it on a pool thread with nothing around it (R134), so it is the only
    guard on that path, and it is the one swallowing catch-all the controller's inspection
    checklist allows.
  - Accepted: a cancelled load that is also the newest leaves the pane as it was. A source that
    breaks its own contract can leave a stale slot in the watched set until the next
    `SetVisible`.
- **Why:** a Group Policy refresh deletes and re-creates keys, which leaves a watch silent on a
  dead handle; a watch opened after each change follows the live key. Wording an implementer
  invents costs a review round, so the controller fixed every string in the task's brief.
- **Cost if wrong:** one key open per coalesced change, one public member, and wording the owner
  may prefer otherwise.

### R154: Navigation and search audits are best-effort (Task 17)

- **Decision:** the audit record of a navigation or a search never holds it up or fails it.
  - The tab doesn't await `Audit.Record` before it reveals the key. The record is written off
    the UI thread, and a failure is caught and shown in one notice per session.
  - `UserJournal.Record` checks whether it was disposed after its Verbose check, not before.
  - A registry write still needs its journal record (spec: "100% of writes are staged,
    journaled and revertible"); this ruling covers reads only.
  - Task 17 owns all of it, the tab's part included, since Task 17 opens the journal.
- **Why:** the critical review the owner asked for after Task 12 found that `NavigateAsync`
  awaits `Audit.Record` before `RevealAsync` and catches only cancellation. With Verbose on,
  every click waits for a flush to disk, and an `IOException` cancels the navigation. A closed
  journal throws before the Verbose check, so it would fail every navigation, Verbose or not.
- **Cost if wrong:** a Verbose record of a navigation can be lost on a disk fault.

### R155: The portable data folder is locked down (F-PORTACL, after Task 15)

- **Decision:** in portable mode, HiveMind secures the per-user data folder beside the app
  before it trusts it.
  - It sets a protected DACL on the folder: the user, SYSTEM and Administrators, nothing
    inherited.
  - It refuses a folder that is a reparse point, that another account owns, or that anyone but
    those three can write to, and falls back to the user's LocalAppData with the existing
    fallback notice.
  - On a volume that keeps no permissions (FAT or exFAT, as on many USB sticks), the data stays
    beside the app, since that is the point of a portable copy, and a one-time notice says the
    drive can't protect HiveMind's files. Reparse points are refused on every volume.
  - The threat model gains a row for it. A fix task right after Task 15 does the work, since
    Task 15 brings the file-system checks it reuses.
- **Why:** the critical review after Task 12 found that portable mode, the ZIP's default,
  creates `HiveMind-data\<SID>` beside the app with inherited permissions and only checks that
  it can write there. Unzipped under a folder at a drive's root, such as `C:\Tools`, the folder
  inherits Authenticated Users: Modify, so another local account could replace the settings or
  the favorites, or plant a junction.
- **Cost if wrong:** one small fix task.

### R156: Smaller rulings from the critical review after Task 12 (Tasks 17 and 21)

- **Decision:**
  - `KeySecurityReader.AccountName` gets a per-session cache from SID to name, with failures
    cached too (Task 21). Translating a domain SID can take seconds when the network is slow,
    and the details pane asks on every load; it already runs off the UI thread (R72).
  - Export progress reaches the UI through `OperationRunner`'s coalescing `DispatcherProgress`,
    never a plain `Progress<T>`, which would post to the dispatcher once per key (Task 17).
  - `ExpandAllLimit` is clamped at 100,000, and `TreeViewModel`'s `Rows.IndexOf` scans give way
    to an index before any limit above the 10,000 default is offered (Task 21). The scans run
    once per batch, so their cost grows with the square of the row count.
  - The whole-branch review at M1's end diffs from where M1 was cut, not from `main`, which
    already holds Tasks 1 to 6 (R144).
  - The controller inspects each task against a written checklist. The analyzers don't enforce
    CA1031 at this project's analysis level, so catch-all handlers are checked by eye.
- **Why:** the review found each of these; each is small, and each has a task that already
  owns its code.
- **Cost if wrong:** a slow details pane for domain-joined users until Task 21.

### R157: A symbolic link's target is capped and shown safely (F-LINKCAP, Task 21)

- **Decision:** `LiveSource.ReadLinkTarget` reads at most 65,534 bytes of a link's
  `SymbolicLinkValue`, the most a `UNICODE_STRING` can hold, and returns null past that, so the
  details pane shows only "Symbolic link" (`Details_Flag_SymbolicLinkUnnamed`). The pane shows
  the target through `RegistryNames.ForDisplay`. An Interop test on a link fixture and a
  view-model test prove both. Task 17 trims each line of the pane to its width, with the full
  text in the tooltip.
- **Why:** found at Task 13a's inspection. The read has no cap and the pane shows the target
  raw, so a link with a huge target, or one full of control characters, would reach the pane
  as it is.
- **Cost if wrong:** a link with a giant target shows only "Symbolic link".

### R158: How the tab wires details and change watching (Task 13b)

- **Decision:**
  - The details pane loads after the values: on a navigation, on F5 and after a change.
  - The tab watches its current key first, then the expanded rows nearest the selection, up to
    the coordinator's 64. It sets the visible keys again after a navigation or F5, once for each
    burst of changes to the tree's rows, after each change it handles, and when the view
    switches between 64-bit and 32-bit.
  - A change to the current key refreshes its tree row, its values and its details in place.
    The value list keeps its rows until the new ones arrive (`ValueListViewModel.ReloadAsync`),
    then selects the same value by name. The reload moves no focus, writes no audit record,
    shows no notice and leaves the history and the address as they were.
  - A change to another watched key refreshes that key's row in the tree.
  - Either change sets the row's `ChangedExternally` badge. F5 clears the current key's badge,
    selecting a key again clears its badge, and a new tree for the other view starts with none.
  - A key reloads one change at a time: a change that arrives during a reload queues one more
    reload, and any further changes fold into it.
  - The tab starts these reloads without awaiting them, and never through `async void`. A
    reload that faults posts its exception to the dispatcher, where a test sees it when it
    drains the dispatcher and the app's unhandled-exception handler sees it (Task 17).
  - When the current key is deleted, its row leaves the tree and the value list shows the
    problem; the tab stays on the key rather than navigating away.
  - `KeyTabViewModel` is `IDisposable`: it unhooks its events, disposes the coordinator and
    cancels a navigation in flight. Task 16 calls it when a tab closes.
  - `TreeViewModel.RevealAsync` may be called from any thread, and the class's remarks say so.
- **Why:** spec 7.3 asks that visible keys "refresh in place without stealing focus, and get a
  "changed externally" badge". Clearing the list first, as a navigation does, would drop the
  selected row, and the keyboard focus with it, on every change. An `async void` method that
  throws after a test's dispatcher is disposed falls back to the thread pool and ends the test
  host.
- **Cost if wrong:** a reload that faults leaves its key marked as reloading, so the tab won't
  reload that key again until it closes; only a bug can fault a reload. A deleted current key
  keeps the tab on a key that isn't there until the user moves on.

### R159: Four of December's NuGet patch updates ride on the M1 branch (after Task 13a)

- **Decision:** the M1 branch takes four updates from Dependabot's December group (#11), all
  MIT: CsWin32 0.3.374 (build time only), ProtectedData 11.0.1 (ships), and
  TimeProvider.Testing 11.1.0 and Microsoft.NET.Test.Sdk 18.13.0 (tests only). They reach
  `main` with the M1 part-2 pull request.
  - The group's fifth update, `Microsoft.WindowsAppSDK.WinUI` 2.7.2, waits for the owner. Four
    of the license overrides the owner approved (R70) pin its runtime packages at 2.7.0, and the
    license gate matches an override on its exact version, so taking it means re-pinning them.
- **Why:** #11 failed on both Windows jobs and was closed without a merge on 2026-12-22.
  Dependabot moved the central versions but left stale lock files in the projects that get
  ProtectedData through Interop (NU1004), as on #5 (R91); a restore on Windows regenerated
  them. None of the four moves a package an override pins, and the build and every test pass.
- **Cost if wrong:** the dependency changes sit in M1's diff, and Dependabot proposes the group
  again until the part-2 pull request merges.

### R160: Task 14 runs in two parts (after Task 13b)

- **Decision:** Task 14 runs as two tasks, each one agent run with its own brief and commit.
  - 14a gives `KeyTabViewModel.CopyPath` its body and adds `FavoritesViewModel`, with the
    regedit import (`RegeditFavoritesImporter`) and the JSON export and import. The view model
    takes a dispatcher and `localize` besides the plan's four services (R72, R122). `Add`
    returns null when the save fails, and `Items` changes only after a save succeeds.
  - An import merges by full path, drops a hotkey another favorite already has and gives a
    taken id a new one. `ImportJsonAsync` refuses a file over 4 MiB before reading it (R142).
    The export is journaled as data movement with its scope, count, format and destination; an
    import that adds a favorite is journaled as configuration.
  - `CopyPath` copies nothing at This PC or when a name in the path holds a NUL (R133; Task 16
    disables the command and gives the reason). It writes no journal record: a key's path is
    not value data.
  - 14b adds `FuzzyMatcher` and the palette. The matcher ranks in three tiers: prefix, word
    start, then letters in order. The palette lists every palette command and every favorite,
    by score, then label, then commands before favorites. A disabled command stays in the list,
    shown disabled, and the selection skips it. The palette gains `Refresh()`: the shell keeps
    one palette for the window and calls it each time the palette opens.
- **Why:** seven of the first thirteen tasks had a run stop at the usage limit (Tasks 2, 5, 7,
  9, 10, 12 and 13), and splitting Task 13 kept each half inside one run (R152). The palette
  lists 14a's favorites, so 14a goes first. Setting `Query` to the value it already holds
  raises nothing, so without `Refresh` the palette would keep stale command states and
  favorites between openings.
- **Cost if wrong:** one extra run and commit. Within the letters-in-order tier, the palette
  orders matches by label only, until a later milestone wants a finer score.

### R161: A refresh shows its key only while the key is still current (Task 13b)

- **Decision:** F5 and the reload after an outside change check, before each later step, that
  the tab isn't disposed, that no navigation started since they began, and that their key is
  still the current one. Before, they checked only the navigation number.
- **Why:** a navigation takes its number when it starts, but it changes the current key only
  when the tree reaches the key. A refresh that began while a navigation to another key was
  under way still passed the number check after that navigation showed its key. F5 could then
  fill the value list with the old key's values under the new key, and either refresh could
  load the old key's details over the new key's. The controller's inspection of Task 13b found
  it. Two tests hold a navigation while the tree lists the new key's parent, and reproduce it.
- **Cost if wrong:** none known. A step the check stops was for a key the tab no longer shows,
  and the navigation that moved on reads its own key fresh.

### R162: Task 15 runs as two tasks, and how the install-folder audit reads a folder

- **Decision:**
  - Task 15 runs as 15a and 15b. 15a adds the folder audit: a Core record that names a
    problem as a `.resw` key with its arguments, the file-system check, and the Interop audit,
    elevation and volume classes, plus a test helper that makes junctions. 15b adds the status
    bar's view model, the strings and the plan's ticks.
  - The audit's reason is a key and arguments, never English text. Interop has no strings, and
    the view model formats them (R122), as it does for the file-system check (R127).
  - The audit walks the folder's final path from the volume root. Each folder's DACL is checked
    before its owner. Then it checks every file and folder inside the install folder.
  - A link is a reparse point whose tag is a name surrogate: a junction, a mount point or a
    symbolic link. Data-only reparse points are ordinary files: WOF compression, deduplication
    and cloud placeholders. Network and device paths are refused before anything is opened.
    Every failure is a verdict, never an exception.
  - The status bar shows the session and the banners only. The plan's path, value count and
    selection text are left out.
- **Why:** splitting keeps each run inside one usage window (R152, R160). CompactOS and
  `compact /exe` put WOF reparse points on files in System32, so counting every reparse point
  would fail Windows' own folders. A profile folder grants its user full control whoever owns
  it, so checking the DACL first names the account that can change it. Spec 6.6 and the
  mockup's status bar show only the session segment, and the address bar and the value list
  already show the path and the count.
- **Cost if wrong:** one extra dispatch. A big install folder slows the audit at startup, so
  Task 17 times it before it decides when to run it.

### R163: Favorites are saved on the UI thread (Task 14a)

- **Decision:** the favorites view model saves its file on the UI thread when a favorite is
  added, removed or changed, and when an import merges. Its constructor reads the file there.
  Registry reads, the export and import files and the journal run on the thread pool.
- **Why:** the plan's members return what the save did: adding returns the favorite, or
  nothing when the save failed. The file holds a few kilobytes, edits are rare, and saves on
  one thread can't race each other. The Task 14a brief asked for these members and also for
  every file write on the pool. The implementer kept the members and reported the conflict.
- **Cost if wrong:** a pause on a slow or busy disk when a favorite changes. The three members
  would then become asynchronous.

### R164: A regedit path is read whatever language names its root (Task 14a)

- **Decision:** the path parser reads one leading name before a full root name (`HKEY_...`) as
  regedit's root, as it already read the English "Computer". A leading name with a colon, such
  as a drive, an abbreviated root after it, and two leading names are still refused.
- **Why:** regedit's address bar calls its root "Computer" only in English. French Windows
  writes "Ordinateur", older Windows wrote "My Computer", and regedit's favorites keep that
  text. The regedit import would have skipped every favorite on a Windows in another language,
  and the address bar refused a path pasted from one (NAV-04). The controller's inspection of
  Task 14a found it. The parser has had the gap since Task 2.
- **Cost if wrong:** odd text such as `Notes\HKEY_LOCAL_MACHINE\SOFTWARE` reads as a path.
  Browsing only reads, and the address bar shows what it read.

### R165: The install-folder audit counts every kind of allow entry (amends R118)

- **Decision:** the audit's permission rule reads every ACE type that can grant access: ordinary,
  conditional, object, conditional object and compound entries. It ignores the entry's condition
  and object type. Deny entries still count for nothing.
- **Why:** Task 15a followed its brief and skipped object entries. Whether Windows honors one on a
  file was not verified. An audit that decides whether a folder can be trusted must fail an entry
  it can't judge, not pass it.
- **Cost if wrong:** a folder with a harmless object entry for an ordinary user fails the audit,
  and an elevated session shows a warning it didn't need. Files rarely carry such entries.

### R166: How the portable data folder is locked, and what the user is told (details R155)

- **Decision:**
  - `DataRoot.Resolve` takes a required guard and calls it before it creates or writes anything
    in the portable folder. The guard lives in Interop, since Core has no Windows calls.
  - The guard gives a reason, not yes or no. "Not protected" means a link, another owner or a
    lock that failed. "Not writable" means the folder couldn't be created. Each has its own
    banner text.
  - A missing folder is created with its protected DACL in one step. The owner and the DACL are
    read back afterwards.
  - An existing folder that others could write to is locked, not refused, when the user, SYSTEM
    or Administrators owns it and everything in it, and no item in it is a link. R155 would have
    refused it. The items are checked before the lock and again after it.
  - After the lock, an item that still grants another account access is refused too. A permission
    set on a file itself survives the lock, and that account could open the file by its path.
  - The shared parent, `HiveMind-data`, keeps the permissions it inherits.
- **Why:** a required guard can't be forgotten by a caller. A copy in Program Files falls back
  because the user can't write there, and saying that other accounts could change it would be
  false. A portable copy moved from a USB stick to a drive inherits its permissions there, so
  refusing such a folder would lose the user's settings after an ordinary copy. The lock alone
  isn't enough: a planted junction still leads out of the folder, and the owner of a planted file
  can always give itself access again. Every user of a copy needs the parent.
- **Cost if wrong:** another account that can write to the folder can force the fallback by
  planting one file, and the user's portable settings then seem to be gone. What it changed inside
  the user's own files before the lock stays: settings and favorites are read as untrusted JSON,
  and the journal's chain is verified. Someone who can write to the shared parent can still
  rename it away, and HiveMind then starts with a new folder. A link planted in the moment
  between the first check and the lock is refused, but the lock may already have changed
  permissions behind it. An account that can write beside the program can also replace the
  program, so neither gap gives it anything new.

### R167: Task 16 runs as three tasks, and what each one settles

- **Decision:**
  - 16a adds the export flow and the settings page, 16b the onboarding, the recovery backup and
    the first teaching tip, and 16c the shell: tabs, session restore and the command table.
  - An export writes a partial file and renames it when it is complete. The operation runner can
    leave out its background toast, since the export shows its own notice.
  - The settings and favorites stores keep what they last loaded or saved, so a new tab doesn't
    read the disk again.
  - A recovery passphrase needs 12 characters and has no other rule.
  - A saved key that is gone opens its nearest existing parent, and one notice covers all such
    tabs.
  - Two windows share one process and one set of stores. A window takes over the other's changed
    settings and favorites when it is activated.
- **Why:** the plan's Task 16 is too big for one usage window (R152, R160). Length is what
  protects a file an attacker can test offline. Live updates between windows would need change
  events from every store, for a case that lasts until the user clicks the other window.
- **Cost if wrong:** two extra dispatches. A visible window that isn't active can show old
  settings. A tab torn off into its own window loses its Back and Forward history.

### R168: Task 17 runs as three tasks, with one audit wrapper and async file dialogs

- **Decision:**
  - 17a adds the queue that journals reads (R154) and the system file dialogs, with no XAML. 17b
    adds the app services, startup, the window frame, tabs, menus, status bar, notices and
    navigation pane. 17c adds the tree, value list, address bar and inspector, their automation
    peers, and the UI tests, one of which exports a key through the real save dialog.
  - The best-effort audit of reads is one wrapper around the journal, made once per process, so
    no caller can forget it.
  - The file dialogs are async and each runs on its own STA thread.
- **Why:** the plan's Task 17 is the biggest one left, and too big for one usage window. A dialog
  on the UI thread would run a message loop inside whatever called it, so the app could re-enter
  its own code while the dialog is open.
- **Cost if wrong:** two extra dispatches. The system dialog loads the machine's shell extensions
  into HiveMind's process, as it does for every app that uses it.

### R169: The publisher is Varangian Forge

- **Decision:** the company name in every file's properties, `BuildInfo.Publisher`, the README,
  the signing policy and the About page (Task 18) name Varangian Forge. The copyright line stays
  with the HiveMind contributors.
- **Why:** the owner asked for it. The copyright belongs to everyone who contributes under the
  DCO, so one publisher can't claim it.
- **Cost if wrong:** one line in the build file, one constant and two paragraphs to change.
  Windows prompts show the signer, not this name: an unknown publisher on the unsigned first
  release, and SignPath Foundation after that. The name is plain text and proves nothing.

### R170: The journal's master key stays open while HiveMind runs

- **Decision:** HiveMind opens the master key once at startup, keeps it for the life of the
  process, and exports that same key when the user makes a recovery backup.
- **Why:** opening the key again after its file went missing would make a new key, and the backup
  would then hold a key that can't open the journal.
- **Cost if wrong:** the key is in memory longer, in a process that already holds the journal's
  key made from it.

### R171: M1 can make a recovery backup but has no screen to restore one

- **Decision:** when the master key can't be opened, HiveMind says so, changes nothing and
  closes. The code that reads a backup is in Core and tested, but no M1 screen uses it.
- **Why:** the plan has no task for a restore, and it needs its own design: it replaces a key.
- **Cost if wrong:** a user who has a backup and has lost the key waits for a later version. The
  M1 report asks the owner when to build it.

### R172: A disabled menu command stays reachable and says why

- **Decision:** a command that can't run now looks disabled and reads as disabled to a screen
  reader, but the keyboard and the pointer can still reach it, and its tooltip says why.
- **Why:** the plan's Task 17 wants a disabled item's tooltip to give the reason, but WinUI shows
  no tooltip on a disabled menu item, and the arrow keys skip it.
- **Cost if wrong:** one small menu item class to replace with the standard one.

### R173: Windows App SDK WinUI 2.7.2, with its four license exceptions renewed

- **Decision:** the app moves from `Microsoft.WindowsAppSDK.WinUI` 2.7.0 to 2.7.2. The R70
  exceptions for that package and for the `Base`, `Foundation` and `InteractiveExperiences`
  packages it brings now name 2.7.2. The other six exceptions stay as they were.
- **Why:** it was the last of the five updates in R159, and it waited because the license gate
  matches exact versions. The license text of all four packages is the same, byte for byte, in
  both versions. The owner approved the renewal on 2026-12-24.
- **Cost if wrong:** one version and four exceptions to set back.

### R177: A saved path keeps white space at the end of a key name

- **Decision:** `PathParser.ParseSaved` reads a path that HiveMind saved or listed: a favorite, a
  tab, an entry of the address history, a suggestion, or one of regedit's favorites. White space
  at its end belongs to the key's name. Text the user types or pastes is still trimmed.
- **Why:** the registry allows a key named `Run ` beside `Run`. Trimming the saved path opened the
  twin without the space and showed its values as if they were the favorite's, and malware uses
  such names to be missed.
- **Cost if wrong:** a file edited by hand with a stray space at the end of a path names a key
  that isn't there, and HiveMind says so.

### R178: A journal that denies access fails like any other journal (after Task 17a)

- **Decision:** when Windows denies `UserJournal.Record` access to its files, it throws an
  `IOException` with the original inside, as it does for a full disk. The next record opens the
  journal again. `UserJournal.Open` still throws the original, since the start screen names it.
- **Why:** a segment's permissions can change while HiveMind runs. Every caller handles one kind
  of failure, so the other one would have ended the app: for a key the user only opened, with
  Verbose audit on, or for an export. The fix is in the journal, so no caller has to know both.
- **Cost if wrong:** a bug that shows up as denied access reads as a journal failure in a notice
  instead of ending the app. The notice carries the original message.

### R179: A file dialog that fails counts as cancelled, with a notice (after Task 17b)

- **Decision:** when Windows can't show the system's save or open dialog, `WinUiFileDialogs` shows
  a notice with Windows' message and returns what Cancel returns. The export or the backup that
  asked for the file does nothing.
- **Why:** a broken shell extension or a missing component can make the dialog fail, and nothing
  was written yet. Ending the app over it would cost the user the session. Asking each caller to
  handle a third outcome would add code to every one of them for the same result.
- **Cost if wrong:** a caller can't tell a failed dialog from a cancelled one. If one ever needs
  to, the interface gets a result type.

### R174: A tree row's accessible name is its name and badges (amends R149, Task 17)

- **Decision:** the name a screen reader gets for a tree row is the key's name and its badges.
  Expanded or collapsed, the level and the position come from the row's automation peer, not from
  text in the name. The strings for them are gone.
- **Why:** UI Automation has its own properties for these, and Narrator reads them in the user's
  language and order. With both, every row says them twice.
- **Cost if wrong:** a screen reader that ignores the properties says less. The Narrator check in
  Task 19 would show it, and the words can go back into the name.

### R175: The value list is a List until the accessibility task (Task 17)

- **Decision:** in Task 17 the value list is a List to UI Automation, and each row's name reads
  out all its cells. The Grid and Table patterns, for moving cell by cell, come with Task 19.
- **Why:** a WinUI list view offers neither pattern, so both need automation peers of our own.
  Task 19 is where Narrator and Axe check them.
- **Cost if wrong:** Task 19 adds two peers to a view that already works; nothing is thrown away.

### R180: Narrower default panes, so the Data column shows (after Task 17c, first part)

- **Decision:** the tree and the inspector start 280 pixels wide, not 320, and the Name column
  200, not 240. A width the user has set stays as it is.
- **Why:** the pictures from CI, on a screen 1024 pixels wide, showed names and types but no data
  while the inspector was open. Data is what people open a key for. In the default window of 1280
  pixels it now gets about 350, and about 90 on the narrow screen.
- **Cost if wrong:** long key and value names are cut sooner. The splitters widen both, and the
  numbers are three constants with a test.

### R181: Back that never showed its key leaves the history alone (after Task 17c, first part)

- **Decision:** Back and Forward still move through the tab's history at once, so that two quick
  presses go two keys. When the user goes elsewhere before the key shows, the history returns to
  the key on screen first.
- **Why:** found while inspecting the tree. The position stayed on a key the user never saw, so
  the next key was added after that one, and the key they had been on was lost from the history.
- **Cost if wrong:** the history is in memory only and holds no registry data beyond paths. The
  worst case is a Back button that goes one key too far.

### R176: The address box is always there, under the breadcrumbs (after Task 17c, second part)
- **Decision:** The breadcrumbs lie over the address box. While they show, the box stays in the
  tab order and in the accessibility tree; it is transparent and ignores the mouse until it has
  the keyboard. Then the breadcrumbs make way.
- **Why:** A box that is created or shown only on demand can't be reached with Tab, and a screen
  reader can't find the key's path as text. With both there, one Tab opens the box, and nobody
  needs to know Ctrl+L or that a click on the empty part does the same.
- **Cost if wrong:** An accessibility scan may object to a control at opacity 0. Task 19 runs one;
  the way out is to show the box in the breadcrumbs' place, a change inside one view.

## Planning questions

The M1 plan asked the owner five questions: encrypted exports, the portable layout, the menu bar,
where the user guide lives, and the icon font. The owner answered all five on 2026-12-01 (R111 to
R115). The owner chose how M1 is executed on 2026-12-02 (R116).

## Spec gaps found while planning

- The Menus table lacked Edit > Copy path as > reg.exe path and View > Font... (R105).
- VIEW-01 lists Last write and Note columns per value, but the registry keeps a last-write time
  per key only, and no per-value note exists before M4. M1 shows the key's last-write time and
  leaves Note empty until M4.
- The Menus table marks Edit > Find (Ctrl+F) and Find next (F3) as Phase 1, but they depend on
  SRCH-01 to SRCH-03, so they arrive in M3. M1 leaves both gestures unbound.
- Spec 6.9 runs the usability tests before UI work; R85 lets M1 go first.
- Spec 8.3 assumes signed builds elevate through the broker; R89's unsigned first release never
  elevates.
- Spec 8.1 asks for System32-only DLL loading, while R39 keeps the application directory in the
  search path and the Windows App SDK runtime loads from the app folder. M1 Task 20's import audit
  checks that every import resolves to an API set, a KnownDLL, System32 or the publish folder.
- Spec 7.9 describes encrypted exports, but no Phase 1 feature ID owns them (R111).
- The spec names the Fluent UI System Icons font (R104, R115).
- The spec doesn't say where the user guide lives (R114).
- Spec 7.9's sensitive-export warning needs M4's packs (R95).
- The spec is silent on file dialogs (R108).
- Spec 6.10's 225% text scaling, high contrast and Narrator / NVDA checks can't be automated
  without changing system settings, so they are manual checks at Phase 1 wrap-up.

## Task log

- Pre-flight: the conflict scan found 25 problems across tasks, the Global Constraints and the
  code; R118 to R127 settle them, and the plan carries each fix.
- Task 1, registry paths and names: done, CI green. The controller's inspection added `==` and
  `!=` to `RegistryPath`, so a later `a == b` compares paths by value, not by reference.
- Task 2, path parsing and formatting: done, CI green, after a first run stopped at the usage
  limit before it committed and a second run finished its draft. The inspection made PowerShell's
  `-Name '(default)'` name the default value, as the registry provider does. Parked: the reg.exe
  form doesn't escape `%`, so a key name like `a%PATH%b` would expand if pasted into cmd.exe.
- Before Task 3: R128.
- Task 3, value model and decoding: done, CI green. The inspection gave the string types their
  Win32 names, capped the expansion of `REG_EXPAND_SZ` and quieted empty strings (R129).
- Task 4, key model, source contract and path classification: done, CI green. `KeyFlags` became
  `KeyAttributes`, and the inspection marked a user's classes below HKU (R131).
- Before Task 5: R130.
- Review pass over Tasks 1 to 4, at the owner's request: no logic errors found. R132 settles
  the copy forms, including the `%` item Task 2 parked, and R133 keeps NUL off the clipboard.
  Two tests were added: path-like key names and a trailing space through copy and paste.
- Task 5, LiveSource over the native registry APIs: done, CI green, after a first run stopped at
  the usage limit and a second run adopted its work. The inspection found no defects. R134
  records the test route, the app-hive limits the task measured and two contract points.
- Before Task 6: R135 to R138.
- Task 6, data root and the per-user journal: done, CI green. The inspection added a lock on
  the journal folder, so a second HiveMind for the same user gets a plain message instead of a
  sharing error (R139).
- Before Task 7: R140 to R143.
- 2026-12-07: Tasks 1 to 6 reached `main` by a pull request at the owner's request (R144).
- 2026-12-07: the owner moved the first release to the end of M1 (R145). R146 made the usability
  sessions and the manual accessibility checks optional for a release.
- Task 7, settings, favorites and session stores: done, CI green. The inspection found no
  defects and corrected R143's pointer to the address bar, which is Task 12. R147 records what
  the task settled beyond the plan, among them that a file without a format version is damaged.
- Before Task 8: R148.
- Task 8, exporters: done, CI green. The inspection made the CSV and JSON data column hold the
  whole value, not the 64 KiB preview, quoted the strings regedit quotes (empty, unterminated or
  NUL-padded) where the task wrote them as hex, and ended timestamps in `Z`. R148 records the
  amendment, and the `.reg` output now matches `reg export` byte for byte on six keys.
- Task 9, ViewModels project, platform services and command table: done, CI green. The first
  run stopped at the usage limit and a second run finished its work. The inspection found no
  defects. The license gate now checks the ViewModels project's packages as a shipped project's,
  since its notices come from the restore closure, not from files under `eng/licenses`.
- Before Task 10: R149.
- Task 10, the registry tree: done, CI green. The run stopped at the usage limit after its
  commit; the controller rebuilt, ran the tests, inspected the diff and pushed it. No defects.
- Before Task 11: R150.
- Task 11, the value list: done, CI green. The inspection capped a cell's text at 1,024
  characters, so a large binary value no longer fills a cell and a screen-reader name with
  hex; R150 records the amendment.
- Before the F-LOOP fix: R151.
- The F-LOOP fix: done, CI green, inspection clean. Windows won't follow a link inside an app
  hive by name, so the real-loop test skips and the fake carries the loop proof; Task 21's
  read-only export benchmark is to cross a real link (`HKCU\Software\Classes`). Parked for the
  permissions audit: a read whose path crosses a link into SAM or SECURITY still reaches the
  kernel, which denies it to anyone short of SYSTEM.
- Task 12, the address bar, navigation history and key tabs: done, CI green, after a first run
  stopped at the usage limit before it committed and a second run adopted its work. The
  inspection found no defects. The tab calls the tree's `RevealAsync` off the UI thread, which
  is safe; Task 13b says so in its doc.
- Before Task 13a: R152. The first run of Task 13 stopped at the usage limit having written
  nothing.
- 2026-12-09: the critical review the owner asked for after Task 12. R154 to R156 settle what
  it found, among them the F-PORTACL fix task after Task 15 (R155).
- Task 13a, key details and the watch coordinator: done, CI green, inspection clean. R153
  records what it settled beyond the plan, and R157 caps a symbolic link's target (F-LINKCAP).
- 2026-12-23: four of December's NuGet patch updates (R159); the WinUI update waits for the
  owner.
- Before Task 13b: R158.
- Task 13b, the tab's key details and change watching: done, CI green. The controller's
  inspection found a refresh that could show a key the tab had left, and fixed it (R161).
- Before Task 14: R160.
- Task 14a, copy path and the favorites: done, CI green. The controller's inspection found
  regedit paths refused on a Windows in another language, and fixed them (R164). R163 settles
  where favorites are saved.
- Task 14b, the command palette: done, CI green, inspection clean. The run stopped at the usage
  limit after its push, with its report unfinished; the controller checked the code and CI.
- Before Task 15: R162.
- Task 15a, the install-folder audit: done, CI green. The inspection found one gap in its brief,
  allow entries the permission rule skipped, and fixed it (R165).
- Task 15b, the status bar's session text and the banners: done, CI green, inspection clean.
- Before F-PORTACL and Task 16: R166 and R167.
- F-PORTACL, the portable data folder's lock: done, CI green. The implementer found that a
  permission set on a file itself survives the lock, and made it a refusal (R166). The threat
  went into E6's tampering row, since the policy test allows one row for each STRIDE letter.
- Task 16a, the export flow and the settings page: done, CI green, inspection clean.
- Before Task 16b: R168 and R169. The publisher's name went in as its own commit.
- Task 16b, onboarding, the recovery backup and the first tip: done, CI green, inspection clean.
- Task 16c, the shell, session restore and the commands: done, CI green, inspection clean but for
  favorites whose key name ends in white space, fixed in its own commit (R177). That ends Task 16.
- Before Task 17: WinUI 2.7.2 (R173). R174 to R176 are kept for Task 17's views.
- Task 17a, the queue for audited reads and the system file dialogs: done, CI green, inspection
  clean but for a journal that denies access (R178), fixed in its own commit. Only the UI tests
  can prove the dialogs themselves.
- Task 17b, startup, the window, tabs, menus, notices and the navigation pane: done, CI green with
  14 UI tests, inspection clean. The first UI runs found a real fault: the process stayed alive
  after its last window closed, because the close was asked for inside the event that had just
  cancelled it. The next runs have to show that it stays fixed. Nobody has looked at the window
  yet, so its layout and colors are unproven.
- Before Task 17c: CsWin32 0.3.382, build time only. Its metadata packages keep their versions, so
  no license exception changed (R41, R70).
- Task 17c, first part: the tree, the value list, the splitters and their keyboard use. 22 UI
  tests in CI, and the window's pictures looked at for the first time (R174, R175). Inspection
  found panes that hid the data (R180) and a history that lost a key (R181), both fixed.
- Task 17c, second part: the address bar (breadcrumbs, keys beside each level, suggestions, the
  clipboard's path) and the inspector (R176). Two of its four CI runs failed and led to fixes,
  such as breadcrumbs that lost the keyboard as they changed. 29 UI tests in CI. Inspection
  changed the inspector: its lines wrap instead of ending in "...", and the data size says that
  it is in bytes. This ends Task 17.
