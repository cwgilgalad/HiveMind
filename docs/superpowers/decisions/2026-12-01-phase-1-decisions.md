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

- The owner reviews the plans and chooses how M1 is executed before any M1 task starts.
- M1 runs on its own branch, `phase-1/m1-read-only-browsing`, cut from `main` once the planning
  pull request merges. Each later milestone gets its own branch and plan (R90).
- Merging any milestone's pull request needs the owner's OK. Nothing is released in Phase 1 (R75).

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
- **Cost if wrong:** a rename before the first release. The owner may still change the names
  (open question 2 in the M1 plan).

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
- **Cost if wrong:** a later visual pass swaps the glyphs, if the Fluent UI System Icons font the
  spec names is wanted (open question 5 in the M1 plan).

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

## Open questions for the owner

From the M1 plan; none blocks M1's first tasks.

1. Encrypted exports (spec 7.9): in which milestone, or in a later phase?
2. Keep the portable marker name `HiveMind.portable` and the per-SID folder layout (R100)?
3. After the R85 sessions: keep the classic menu bar, or move to a compact menu button?
4. Help topics opens `docs/user-guide.md` on GitHub. Is that acceptable, or should the guide ship
   in the ZIP?
5. Should a later milestone bundle the Fluent UI System Icons font (MIT) (R104)?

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
- Spec 7.9 describes encrypted exports, but no Phase 1 feature ID owns them (open question 1).
- The spec names the Fluent UI System Icons font (R104).
- Spec 7.9's sensitive-export warning needs M4's packs (R95).
- The spec is silent on file dialogs (R108).
- Spec 6.10's 225% text scaling, high contrast and Narrator / NVDA checks can't be automated
  without changing system settings, so they are manual checks at Phase 1 wrap-up.

## Task log

No M1 task has started.
