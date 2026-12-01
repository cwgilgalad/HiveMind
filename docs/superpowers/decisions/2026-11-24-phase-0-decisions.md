# Phase 0 execution decisions

This file is the record of how the Phase 0 plan
(`docs/superpowers/plans/2026-11-24-phase-0-foundations.md`) is being carried out on the
`phase-0/foundations` branch. It lists every decision taken along the way and what each task
delivered. The spec (`docs/superpowers/specs/2026-11-24-hivemind-design.md`) is the authority and the
plan argues from it. A ruling settles something the plan leaves open, or gets wrong, and says what it
costs if it turns out to be wrong.

The file is updated and committed at every task boundary.

## How the plan is run

- One agent per plan task (R1). It works test-first, checks itself against the plan's Review Focus,
  ticks the plan's checkboxes, commits, pushes and watches CI. Before the next task starts, the
  controller inspects the diff and the test results.
- Task order (R14, with R72 adding Task 19): 1–11, 14, 16, 17, 18, 19, 12, 13, 15, then wrap-up.
  Task 20 (R73) waits for the first release (R75).
- Before Task 1, every pair of tasks that shares a file or an interface was checked for conflicts.
  What that check found became R3, R7, R9, R13, R14, R15, R16 and R17.

## Rulings

### R1: One agent per task, no reviewer agents

- **Decision:** each plan task gets a single agent. No separate reviewer agents. The controller checks
  every diff and test result before the next task starts.
- **Why:** the owner chose the approach with the fewest agents.
- **Cost if wrong:** defects a separate reviewer would catch surface later, in CI, in the controller's
  check or in the final pass.

### R2: Repository-local commit identity

- **Decision:** commits use the repository-local noreply identity. The global git config is never
  changed, although the handoff's §5.3 said to set it globally.
- **Why:** the repository is public, and the global config serves other repositories.
- **Cost if wrong:** none.

### R3: Commit before pushing

- **Decision:** where a task's steps push before they commit (Tasks 7–14), the agent commits first and
  then pushes. CI fixes land as new commits.
- **Why:** CI can't check work that isn't committed.
- **Cost if wrong:** a few more commits in the history.

### R4: Full local build and test before every push

- **Decision:** `dotnet build HiveMind.slnx` with zero warnings and `dotnet test HiveMind.slnx` both run
  locally before every push.
- **Why:** the handoff's §6.
- **Cost if wrong:** slower tasks on a two-core laptop.

### R5: Nothing elevated, no trust-store changes on the laptop

- **Decision:** agents never run anything elevated and never touch a certificate trust store on the
  laptop. That rules out:
  - `New-DevCertificate` in either scope, and `-InstallDevCertificate`
  - `New-TrustFixtures`
  - the Defender gate outside test mode
  - the broker's RunAs

  Signing and peer verification are proven in CI only.
- **Why:** the handoff's §7 makes all of these ask-first.
- **Cost if wrong:** no local proof that signing works.

### R6: Commit every lock file a task touches

- **Decision:** commits include `Directory.Packages.props`, `HiveMind.slnx` and every
  `packages.lock.json` a task touches, even when the task's file list or `git add` line leaves them
  out.
- **Why:** CI restores with `--locked-mode`.
- **Cost if wrong:** none.

### R7: The arm64 job skips UI tests too

- **Decision:** Task 9's `--filter "FullyQualifiedName!~UITests"` also goes on the test step of the
  `windows-arm64-tests` job.
- **Why:** that job runs the same solution-wide test and has no publish folder.
- **Cost if wrong:** none.

### R8: Task 11's red step stays local

- **Decision:** Task 11's failing-first step, a compile error, is shown locally and never pushed.
- **Why:** a commit that doesn't compile would turn CI red.
- **Cost if wrong:** none.

### R9: Layout of the test-hive fixture

- **Decision:** `HiveFixtureBuilder` lays out keys and values this way:
  - Group keys are `g{group:D4}`, where group is the leaf index divided by 100.
  - Leaf keys are `k{leafIndex:D6}`, using the global leaf index.
  - Value names `v0` to `v{valuesPerKey-1}` start again for each key.
  - Value types cycle on a global zero-based value counter `i`. The cycle (`i % 5`) is REG_SZ,
    REG_DWORD, REG_QWORD, REG_BINARY, REG_MULTI_SZ.
  - Every value whose one-based global number is divisible by 97 is written as REG_SZ with data that
    contains `tls`. Task 14's walker matches REG_SZ data only.
  - The seed drives a `new Random(seed)` that is used for data payloads only, so names, structure and
    the fingerprint don't depend on it.
- **Why:** the plan's text is ambiguous here. This layout satisfies both Task 8's tests and Task 14's
  counts and first match.
- **Cost if wrong:** the fixture differs in detail from what the plan's author pictured.

### R10: The arm64 job runs

- **Decision:** the repository is public, so the `windows-arm64-tests` job runs. No change is needed.
- **Cost if wrong:** none.

### R11: Agents use the session's model

- **Decision:** task agents run on the same model as the session.
- **Why:** there is no reviewer seat to save for, and the code is security-critical.
- **Cost if wrong:** each task costs more.

### R12: Push after every task, and watch CI by run id

- **Decision:** from Task 2 on, every task pushes. The exception is Task 12, which doesn't push before
  its license overrides are approved. CI is watched by run id:
  1. List the runs with `gh run list --repo cwgilgalad/hivemind --branch phase-0/foundations --limit 10 --json databaseId,headSha,workflowName,status,conclusion,url`.
  2. Pick the runs for the pushed commit.
  3. Watch each with `gh run watch <id> --repo cwgilgalad/hivemind --exit-status`.

  A red run is fixed before the task counts as done.
- **Why:**
  - the handoff's §6
  - Actions minutes are free for a public repository
  - a watch that isn't interactive needs a run id
- **Cost if wrong:** more pushes.

### R13: Pin Roslyn to the floor SDK's compiler

- **Decision:** `Microsoft.CodeAnalysis.CSharp`, and every other `Microsoft.CodeAnalysis.*` package
  the repository pins, is pinned to the Roslyn version in SDK 10.0.100. That SDK is the floor
  `global.json` allows. The family is pinned together.
- **Why:**
  - an analyzer built against a newer Roslyn fails to load (CS9057) on the older SDKs that
    `global.json` allows
  - pinning the family together avoids NU1107
- **Cost if wrong:** slightly older Roslyn APIs.

### R14: Task order, with the one planned stop at the end

- **Decision:** the tasks run in the order 1–11, 14, 16, 17, 18, 12, 13, 15.
  1. Task 12 runs up to its license-override list, commits without the overrides, and doesn't push.
  2. The controller asks the owner to approve the exact list.
  3. After the answer, Task 12 is finished (overrides, push, CI), then Tasks 13 and 15.
- **Why:**
  - the handoff's §7 makes license overrides ask-first
  - Task 13's dry run needs Task 12's gate to pass
  - Task 15 extends the `release-process.md` that Task 13 creates
  - this order puts the only planned stop at the end
- **Cost if wrong:** Task 17 cites checks that land later. Their names come from the plan and are
  re-checked at wrap-up.

### R15: Playwright stays in a temporary folder

- **Decision:** Task 18 installs Playwright only inside the session's temporary folder. Both
  `PLAYWRIGHT_BROWSERS_PATH` and `NODE_PATH` point inside it, and nothing is installed globally. If
  the install fails, the screenshots are skipped and the report says so.
- **Why:** the handoff's §8.
- **Cost if wrong:** the screenshots may be missing.

### R16: Benchmark numbers come from CI

- **Decision:** Task 14 commits the harness with the plan's message, then records the CI runner's
  numbers in a follow-up commit. The "Owner laptop" row stays empty.
- **Why:** the handoff's §9 lists the laptop numbers as an owner action.
- **Cost if wrong:** none.

### R17: Shape of the release workflow

- **Decision:**
  - Task 13's `release.yml` puts the `v*` tag trigger and the `phase-*/**` branch trigger in one
    `push:` block. GitHub ignores `paths` for tag pushes.
  - A job-level `if:` can't read `env`, so the `publish` job repeats the DRY_RUN expression or reads
    a job output.
  - The SignPath action is pinned by commit SHA to the newest v3. If v3 doesn't exist, it is pinned to
    the newest major version, and that is noted as a deviation.
- **Why:** YAML can't repeat a key, and `env` isn't in scope for a job's `if`.
- **Cost if wrong:** none.

### R18: The final review is done inline

- **Decision:** the controller does the final whole-branch review, together with green CI, without an
  extra review agent. At wrap-up the owner is offered one.
- **Why:** the rule of using the fewest agents.
- **Cost if wrong:** a subtle defect spanning several tasks could reach the pull request.

### R19: CI turns off tooling telemetry (amended by R20)

- **Decision:** CI sets `DOTNET_CLI_TELEMETRY_OPTOUT=1` and `DOTNET_NOLOGO=1` at workflow level. It
  sets `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` only if R20's fallback is taken.
- **Why:** telemetry from CI tooling contradicts the project's no-telemetry stance.
- **Cost if wrong:** none.

### R20: Tests run through VSTest

- **Decision:** `xunit.v3.mtp-off` 4.0.3 (Apache-2.0) replaces `xunit.v3`, and `global.json` goes back
  to the plan's sdk-only content.
- **Why:**
  - `xunit.v3` 4.x makes a test project a Microsoft.Testing.Platform (MTP) app, and the .NET 10 SDK
    runs those only in MTP mode.
  - MTP mode accepts `--filter`, but it rejects the plan's `--logger trx` with exit code 5.
  - MTP mode adds `Microsoft.Testing.Extensions.Telemetry` and `Microsoft.ApplicationInsights` to the
    test graph, turned on by default for every contributor.
  - The plan's package trio and every test command in it are VSTest.
- **Cost if wrong:** Microsoft's recommended MTP runner is set aside for now. Moving back is a package
  rename plus one `global.json` section.

### R21: Decisions are kept under version control

- **Decision:** the decisions and each task's outcome are recorded in this tracked file, which is
  committed at every task boundary. The git-ignored working ledger under `.superpowers/` keeps only
  operational detail, such as run ids and retries.
- **Why:** on 2026-11-26 the owner asked for all work and every decision to be tracked in version
  control.
- **Cost if wrong:** a little more bookkeeping per task.

### R22: Two gaps in the banned lists are closed in Task 7

- **Decision:** Task 7 adds the following, each with tests:
  - RS0030 entries for the managed library loader: every overload of `NativeLibrary.Load` and
    `NativeLibrary.TryLoad`, plus `NativeLibrary.SetDllImportResolver`.
  - `LogonUserExEx` on HM0001's token list. It's added only if the installed Windows SDK headers
    declare `LogonUserExExW`.
- **Why:**
  - Spec §8.2 limits native calls to the short list in §7.3. Task 3's list bans `GetExport`, but not
    the managed loader. With a DLL-import resolver, the loader can point a reviewed import at
    another DLL.
  - `LogonUserExExW` creates a logon token. The trailing-A/W rule doesn't reach it, because it maps
    the name to `LogonUserExEx`, which isn't on the list.
  - Task 7 hardens DLL loading, so the bans belong with it. No code before Task 7 needs either API.
- **Cost if wrong:** a later task that really needs the managed loader has to add a reviewed
  suppression.

### R23: RS0030 doesn't flag a banned type that appears only in a signature

- **Decision:** no extra HM rule is added for this in Phase 0.
- **Why:**
  - RS0030 reports every member access, construction and `typeof` of a banned type.
  - A parameter, field or return type of type `RegistryKey` gets no diagnostic. But code can't get
    or use a key without a member access that is flagged.
  - Task 3's compile-only probe in a product project showed both behaviours.
- **Cost if wrong:** a declaration that names `RegistryKey` can reach product code without an
  error. Code review is the backstop, and an HM rule can close the gap later.

### R24: A NuGet audit failure is fixed with a patch pin, never with a suppression

- **Decision:** when a transitive package fails NuGet audit, pin it in `Directory.Packages.props`
  under "Security pins". Use the newest patch of the current .NET major, with a comment naming the
  advisories. Never suppress NU1901–NU1904.
- **Why:**
  - Warnings are errors, so an advisory blocks restore.
  - A patch pin keeps the dependency graph on the major the rest of the build uses.
  - Example: Task 3 pinned `System.Security.Cryptography.Pkcs` 10.0.15. It arrives through the
    analyzer-testing packages and was raised past GHSA-2fmv-rv2c-59x7 and GHSA-846f-f764-76mx.
- **Cost if wrong:** each pin needs a later look. Dependabot proposes the next major as its own pull
  request.

### R25: A master key file that can't be read is never replaced

- **Decision:**
  - `MasterKeyStore.LoadOrCreate` treats the key file as missing only when opening it throws
    `FileNotFoundException` or `DirectoryNotFoundException`. It never asks `File.Exists`.
  - Every other open, read, format or unprotect failure throws `MasterKeyUnavailableException` and
    leaves the file unchanged.
  - Creating a key writes a uniquely named temp file in the same folder, flushes it to disk, and
    moves it into place with `overwrite: false`. If a key file appeared in the meantime, the temp
    file is deleted and that key is loaded through the normal path.
  - Task 4 adds one test beyond the plan: a key file held open by another handle throws and stays
    byte-identical.
- **Why:** this is the plan's first Review Focus item. `File.Exists` returns false when access is
  denied. With the plan's `File.Move(..., overwrite: true)`, the real key would then be replaced by a
  new one, silently orphaning every encrypted store.
- **Cost if wrong:**
  - Two simultaneous first runs end up sharing one key, which is the intended outcome.
  - Key rotation, in a later phase, needs to overwrite. The move sits in a helper that takes an
    overwrite flag.

### R26: PBKDF2 iteration counts are capped at 10,000,000

- **Decision:**
  - `PassphraseKeyWrap` gains `MaximumIterations = 10_000_000`.
  - `Wrap` throws `ArgumentOutOfRangeException` above the cap.
  - `Unwrap` throws `CryptographicException` before PBKDF2 runs.
  - This lands in Task 5's run, as its own commit.
- **Why:**
  - The stored count is checked only after PBKDF2 has run with it.
  - In a damaged or crafted backup, the count field can read near `int.MaxValue`; one flipped high
    bit is enough. An import of that backup would stay busy for hours before failing.
  - The cap is about 16 times the minimum, which leaves room to raise the work factor later.
- **Cost if wrong:** a later version that needs more iterations raises the constant. Older builds
  then refuse the newer backups, with a message saying why.

### R27: An empty passphrase is refused

- **Decision:**
  - `PassphraseKeyWrap.Wrap`, and so `MasterKeyBackup.Export`, throws `ArgumentException` for an
    empty passphrase.
  - Rules on passphrase strength (length, guessability) belong to the recovery and export screens in
    a later phase.
  - This lands with R26.
- **Why:** with an empty passphrase, anyone can open the backup. The spec says the backup is
  "protected by a recovery passphrase". Refusing an empty one in Core costs one line.
- **Cost if wrong:** none in practice. A caller that really wants an unprotected export would use a
  different format.

### R28: Task 4's error paths get committed tests in Task 5's run

- **Decision:** the first commit of Task 5's run adds tests for:
  - `Unwrap` and `Import` on input that is too short, has the wrong magic or version, or stores an
    iteration count below the minimum or above R26's cap
  - a tampered ciphertext
  - R27's empty passphrase
  - two first runs at once, using a protector that creates the key file from inside `Protect`
- **Why:**
  - Task 4 proved these paths only with a throwaway harness, because the controller had kept the
    wrap tests to the plan's list.
  - Most of these cases fail before PBKDF2 runs, so the tests take milliseconds.
  - Task 5 works in the same folder, so the tests need no extra agent (R1).
- **Cost if wrong:** Task 5's run has two commits instead of one.

### R29: A temp file left behind by a failed cleanup is accepted

- **Decision:** after an error, if deleting the temp file also fails, `masterkey.bin.<guid>.tmp`
  stays behind. Phase 0 adds no sweep for it.
- **Why:** the temp file holds only the protector's output, never the plaintext key, so it is exactly
  as protected as the key file itself. The delete is best effort, so it never hides the original
  error.
- **Cost if wrong:** a stray file sits in the key folder until someone deletes it.

### R30: Stream decryption may allocate up to 32 MiB before the first chunk authenticates

- **Decision:** `StreamCipher.Decrypt` sizes its two buffers from the header's chunk size before any
  chunk is checked. Phase 0 adds no extra guard.
- **Why:**
  - The format already caps the chunk size at 16 MiB, and the header check rejects anything larger
    before allocating. So the worst case is two buffers of about 16 MiB each.
  - A crafted file can make HiveMind allocate that much once, then fail on the first tag. That is
    a brief memory spike, not a stall or a crash.
  - Streams HiveMind writes itself use 64 KiB chunks.
- **Cost if wrong:** if this ever matters, a later format version lowers the cap, or `Decrypt` grows
  its buffer as data arrives.

### R31: A `RecordCipher` instance is used by one thread at a time

- **Decision:** `RecordCipher` stays unsynchronised, and its XML doc says so. Task 6's journal, and
  every later store, either serialises access to one instance or gives each thread its own.
- **Why:** `AesGcm` keeps per-instance state on some platforms, so sharing an instance without a
  lock is unsafe. Each store already serialises its writes, so a lock inside the cipher would only
  add cost.
- **Cost if wrong:** a store that shares an instance across threads without a lock could produce
  failed decryptions or corrupt records. Task 6's dispatch states this rule, and its review checks it.

### R32: Two cipher guards get their tests in Task 6's run

- **Decision:** Task 6's run adds `StreamCipher_StoreKeyNot32Bytes_Throws` (both methods) and
  `RecordCipher_UseAfterDispose_Throws` as a small first commit. This follows the R28 pattern.
- **Why:** both guards are implemented but untested, because the controller told Task 5 to keep to
  the plan's test list. Task 6 works in the same area and consumes both types.
- **Cost if wrong:** Task 6's run has one extra small commit.

### R33: The journal's open questions, as ruled in Task 6's dispatch

- **Decision:** Task 6 implements the plan's segment format with these rulings for the points the
  plan leaves open:
  - `Verify` checks each record in this order and stops at the first problem: structure, then
    sequence, then the previous-hash link, then the record's own hash. Running past the end of the
    file is `TruncatedTail`. Lengths that don't add up, or that exceed a limit, are `HashMismatch`,
    because no writer produced those bytes. A header that is short, has the wrong magic or has an
    unknown version is `BadHeader`. A segment with only a header is intact.
  - Every length field is checked against its limit and against the bytes left in the file before
    anything is allocated.
  - `Create` uses `CreateNew` and never overwrites a segment. This follows the same reasoning as R25.
  - `OpenForAppend` opens its write handle first, so no second writer can get in, and only then
    verifies the segment. It refuses to append to a damaged segment and leaves the file as it is.
  - `Append` runs under a private lock (R31), writes each record in one call and flushes it to disk.
  - `ReadRecords` stops quietly at the first record whose structure is broken. Checking hashes and
    the chain is `Verify`'s job.
  - The body's JSON goes through a source-generated context only, with no reflection-based
    serializer.
- **Why:** a crash in the middle of an append has to be caught and has to stop further writes
  (plan Review Focus 2), and a crafted file must not be able to cause a huge allocation. With this
  check order, each of the plan's tampering tests reports the most specific problem.
- **Cost if wrong:** a later format version would need a migration. Phase 0 has no segments in
  the field yet.

### R34: The single-writer rule is enforced only on Windows

- **Decision:** accepted. On Linux, .NET emulates `FileShare` with advisory locks, so a second
  writer isn't blocked there.
- **Why:** HiveMind ships only for Windows. Linux runs the Core tests in CI, and no test depends on
  the lock.
- **Cost if wrong:** none for users. Any future cross-platform tool would need its own lock file.

### R35: Unknown flag bits fail authentication

- **Decision:** accepted as it is. `JournalRecord` keeps only the elevated bit. A record with other
  flag bits set passes `Verify`, because its hash covers the real bytes, but `DecryptBody` fails to
  authenticate it, because the associated data is rebuilt from the elevated bit alone.
- **Why:** HiveMind never writes other bits, so only tampered or foreign files have them, and
  failing closed is the right result for those. If a later format version defines a new bit, it
  will carry the raw flags byte through.
- **Cost if wrong:** a foreign or tampered record's body can't be read. Its header fields still can.

### R36: The faulted-writer path has no unit test in Phase 0

- **Decision:** accepted. If a write or flush throws, the writer marks itself faulted, and every
  later `Append` throws `InvalidOperationException` until the segment is reopened with
  `OpenForAppend`, which verifies it first. This isn't unit-tested.
- **Why:** testing it needs IO fault injection, and Phase 0 has no seam for that. The code path is
  four lines, and the inline check confirmed it.
- **Cost if wrong:** a live session could append after a torn write. The next `OpenForAppend` or
  `Verify` would still catch the damage. The final whole-branch review looks at this again.

### R37: The first package added in Phase 0

- **Decision:** `Microsoft.Extensions.TimeProvider.Testing` 10.11.1 is added, MIT-licensed,
  referenced only by `HiveMind.Core.Tests`. It brings no transitive packages, so the only lock-file
  change is one direct entry.
- **Why:** the plan names it, so tests can use a fake clock. It is test-only and never ships.
- **Cost if wrong:** none at runtime. Task 12's license gate will classify it along with the rest.

### R38: LogonUserExEx goes on the HM0001 list (amends R22)

- **Decision:** `LogonUserExEx` is added to the banned native API list, as R22 asked, even though
  the Windows SDK 10.0.26100 headers don't declare `LogonUserExExW`.
- **Why:** `advapi32.dll` still exports it, and a hand-written declaration could call it. An entry
  for a name no header declares costs nothing.
- **Cost if wrong:** none. It is one unused name in a list.

### R39: ProcessHardening keeps the plan's search flags

- **Decision:** `ProcessHardening.Apply` calls `SetDefaultDllDirectories` with
  `LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_SEARCH_APPLICATION_DIR`, as the plan says. The spec's
  §8 table names only System32.
- **Why:** the app is self-contained, so it loads its own signed DLLs from the app folder. Dropping
  the application directory would break that. The current directory and `PATH` are still excluded,
  which is the point of the rule.
- **Cost if wrong:** Task 9 drops the application-directory flag. It is a one-line change.

### R40: Task 16 runs while Task 7 waits on the owner

- **Decision:** while the owner decided R41, Task 16 ran out of the R14 order.
- **Why:** Tasks 16, 17 and 18 don't depend on Task 7, and the plan runs without idle waits.
- **Cost if wrong:** none. The order is a sequencing choice.

### R41: CsWin32's Windows SDK metadata packages are a build-time-only exception (owner decision)

- **Decision:** the owner accepted the packages CsWin32 brings in as a build-time-only exception
  to the allowed-license list. CsWin32 itself is MIT. Its build-time dependencies,
  `Microsoft.Windows.SDK.Win32Metadata`, `Microsoft.Windows.WDK.Win32Metadata` and
  `Microsoft.Windows.SDK.Win32Docs`, are prerelease packages under the Microsoft Windows SDK
  license. Conditions:
  - CsWin32 is referenced with `PrivateAssets="all"` in every project that uses it.
  - Nothing from these packages may appear in build output or release artifacts. Each task that
    adds CsWin32 checks this.
  - Task 12 adds one override entry per package, stating the license and the build-time-only
    reason, and lists them for the owner to review again.
- **Why:** the spec (§7.3, §7.13) names CsWin32 for the documented Win32 calls, and Tasks 7, 8, 9
  and 11 use it. The metadata packages only feed the source generator. The code it generates is
  part of HiveMind and ships under HiveMind's license, and SignPath's rule against proprietary
  binaries is about release artifacts.
- **Cost if wrong:** dropping CsWin32 later means hand-written declarations for every Win32 call,
  each checked by HM0001.

### R42: The code of conduct stays an owner action

- **Decision:** Task 16 doesn't add `CODE_OF_CONDUCT.md`, though spec §10 lists one.
- **Why:** the Task 16 brief leaves it out, and the handoff lists the code of conduct among the
  owner's actions, since the owner picks the text and the contact route.
- **Cost if wrong:** one file added later.

### R43: The code of conduct goes in now, with a placeholder (reverses R42)

- **Decision:** the owner chose the Contributor Covenant 2.1 and asked for it now, with a
  placeholder where the contact email goes. The text is the official 2.1 text, with the maintainer
  named as the enforcer. Until the email exists, the reporting line gives an interim route: a public
  issue that asks only for a private contact channel. An `OWNER-TODO` marker holds the email's
  place in `CODE_OF_CONDUCT.md` and in `SECURITY.md`.
- **Why:** spec §10 lists a code of conduct, and a dedicated project address keeps personal contact
  details out of a public repository.
- **Cost if wrong:** reports wait on the interim route until the address is published.

### R44: No release while an OWNER-TODO marker remains

- **Decision:** Task 13's release workflow fails early if `git grep OWNER-TODO` finds anything in
  the repository.
- **Why:** it turns "remind the owner later" into a gate no release can skip. The first marker is
  the code-of-conduct contact email (R43).
- **Cost if wrong:** a release waits until the owner fills in the marker.

### R45: The CsWin32 docs input is removed for every project

- **Decision:** Task 8 moves the `ProjectionDocs` removal from `HiveMind.Interop.csproj` into a
  root `Directory.Build.targets`, so every project that adds CsWin32 gets it. It has to be a
  `.targets` file, because it must run after the package's own props.
- **Why:** without it, `Microsoft.Windows.SDK.Win32Docs` copies Windows SDK documentation text into
  the generated doc comments, and from there into the XML doc file and the PDB. That would break
  R41's condition that nothing from those packages reaches build output.
- **Cost if wrong:** none. The removal is harmless in projects that don't use CsWin32.

### R46: Repository security settings turned on at the owner's request

- **Decision:** at the owner's explicit request, the controller turned on these GitHub settings and
  confirmed each one through the API afterwards:
  - private vulnerability reporting
  - secret scanning and push protection
  - Dependabot alerts and Dependabot security updates. Routine version updates stay off.
  - a ruleset protecting the default branch:
    - no deletion and no force pushes
    - a pull request is required, with 0 approvals, because the sole maintainer can't approve
      their own pull request
    - the required checks are `linux-tests`, `windows` and `windows-arm64-tests`, accepted only
      from GitHub Actions
    - no bypass list
- **Why:** these are the owner actions from the handoff that can be done through the API. The owner
  confirmed that two-factor authentication is already on.
- **Cost if wrong:** each setting can be switched off again. If CI breaks, the ruleset blocks
  merges until the owner edits it.

### R47: A test hive's second root handle comes from RegOpenKeyExW, never DuplicateHandle

- **Decision:** `TempHive.OpenRoot` gets its own handle to the hive's root by calling
  `RegOpenKeyExW(Root, "", 0, KEY_ALL_ACCESS)`. With an empty subkey name, that call returns a new
  handle to the same key.
- **Why:** the brief asks for "a duplicate of `Root`". HM0001 lists `DuplicateHandle` as handle
  duplication. The analyzer doesn't run on `tests/`, but the test kit follows the same rule as the
  product.
- **Cost if wrong:** none. Both calls give the same result.

### R48: A test hive closes every handle it gave out

- **Decision:** `TempHive` keeps a list of every handle it creates: `Root` and the handle behind each
  `OpenRoot` key. `Dispose` closes all of them, then deletes the folder, retrying for up to 2
  seconds. `Dispose` never throws (CA1065). If the folder still can't be deleted, it is left
  behind, and `Dispose_DeletesHiveFolderIncludingLogs` catches that case.
- **Why:** an `OpenRoot` key a caller forgets to dispose would otherwise keep the hive loaded and its
  files locked.
- **Cost if wrong:** a broken test can leave a folder in the temp directory.

### R49: Tests dispose every subkey they open

- **Decision:** a subkey opened from an `OpenRoot` key with `OpenSubKey` or `CreateSubKey` holds its
  own handle, and `TempHive` can't track it. Callers must dispose those subkeys. The brief's
  round-trip test left one open, so the hive stayed loaded and its folder leaked. The test now
  disposes the subkey and still makes the same assertion.
- **Why:** an app hive unloads only when every handle to it is closed. Windows has no forced unload
  for app hives.
- **Cost if wrong:** a test that forgets a subkey leaks a hive folder in the temp directory without
  failing. A check that the temp directory has no leftover `HiveMind-Hive-*` folders after a test
  run is parked for the final review.

### R50: Test hives work under paths longer than 260 characters

- **Decision:** `TempHive.Create` adds the `\\?\` prefix to drive-letter paths before calling
  `RegLoadAppKeyW`. A sixth test, `Create_UnderLongUnicodePath_Works`, covers a path over 300
  characters. UNC paths get no prefix.
- **Why:** Review Focus item 3 and spec §7.3 require temp hives to work under paths longer than 260
  characters, but the brief only prescribed the spaces-and-Unicode test. Without the prefix,
  `RegLoadAppKeyW` failed on a 386-character path.
- **Cost if wrong:** a UNC parent folder longer than 260 characters still fails. Test fixtures don't
  use UNC paths.

### R51: On build 26100, the shell preloads the components XAML activates at start

- **Decision:** we keep option (a) from Task 9. `Program.LoadResourceComponent()` reads one static
  from the Windows App SDK resource component through the C#/WinRT projection. The read sits
  between `InitializeComWrappers` and `Application.Start`. R39's flags and the "first statement"
  rule are unchanged. No banned API is used and no analyzer rule is relaxed. Each later feature that
  starts using another Windows App SDK component (pickers, notifications, WebView2 and the like)
  has to be run by a UI test on a build 26100 or later runner before it merges. If that test shows
  the same failure, the component gets a preload of its own, added the same way.
- **Why:** on build 26100 (Windows 11 24H2 and Server 2025; the SDK's code calls it "24H1"), the SDK
  leaves activation to Windows. Windows then loads each component by its bare name with
  `LOAD_WITH_ALTERED_SEARCH_PATH`. Under `SetDefaultDllDirectories` that load fails with error 87
  whenever the component needs a System32 DLL that isn't loaded yet. For the resource component
  that DLL is `bcp47mrm.dll`. The shell then failed fast with `0xC000027B`, as CI runs 46197886596
  and 46199717224 show. In the second run, the same build started cleanly once the hardening call
  was skipped under a debugger. The two other options were worse:
  - (b) would need an HM0001/RS0030 exception for full-path `LoadLibrary` calls.
  - (c) would weaken or delay R39.
- **Cost if wrong:**
  - The rescue relies on C#/WinRT loading a component by its full path when Windows' activation
    fails. That is implementation behaviour, not a documented contract, though
    `Microsoft.UI.Xaml.dll` already relies on it on build 26100. If C#/WinRT ever changes it, the
    CI shell smoke test fails at start, loudly.
  - A component used only after start fails only on the path that uses it. The UI-test rule above
    is what catches it.

### R52: The Windows App SDK's module initializer runs before the hardening

- **Decision:** accepted for Phase 0, and recorded as an input to Task 17's threat model. Before
  `Main`, `WindowsAppRuntimeAutoInitializer` (with only undocked reg-free WinRT on) does two things:
  - it sets `MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY` and `..._PID`, which child processes
    inherit
  - it loads `Microsoft.WindowsAppRuntime.dll` from the app folder

  The broker has no module initializer.
- **Why:** turning the initializer off breaks the self-contained activation the shell depends on.
  The DLL loads from the folder `HiveMind.exe` itself runs from. Anyone who can plant a DLL there
  can already replace the exe, and that is true of the portable ZIP too (spec distribution
  channels).
- **Cost if wrong:**
  - That DLL's own dependencies resolve under Windows' default search order, before the
    hardening. Task 17 has to weigh this.
  - The broker must never trust the inherited `MICROSOFT_WINDOWSAPPRUNTIME_*` variables.

### R53: The Windows App SDK's DLL redirection is switched on through an internal target

- **Decision:** accepted. Two targets set `PublishSingleFile` only for the length of the SDK's
  `CreateWinRTRegistration` target. That makes the manifest list each of the 28 component DLLs by
  its full path in the app folder (`loadFrom=`). A third target, `HiveMindCheckDllRedirection`,
  fails the build if the manifest has no `loadFrom` entries.
- **Why:** before build 26100 the SDK's own activation catalog otherwise loads components by bare
  name. That fails under the hardening with the same error 87. This covers every supported Windows
  version below 26100, the laptop's 22631 included.
- **Cost if wrong:** a Windows App SDK update that renames or reworks the target breaks the build,
  but loudly, through the guard. It can't silently ship a shell that won't start.

### R54: The Windows App SDK package set, and what Task 12 must classify

- **Decision:**
  - `Microsoft.WindowsAppSDK.WinUI` 2.7.0 is referenced on its own, not the metapackage. It brings
    `Foundation`, `InteractiveExperiences` and `Base` 2.7.0. These are accepted under spec §7.13,
    which allows the Windows App SDK runtime as redistributable.
  - `Microsoft.Windows.SDK.BuildTools` 10.0.26100.4654 and `Microsoft.Windows.SDK.BuildTools.MSIX`
    1.7.251221100 are build-time only, under the Windows SDK licence. They join R41's
    CsWin32 packages on Task 12's override list, for the owner to review.
  - `Microsoft.Web.WebView2` 1.0.3719.77 arrives through WinUI and ships in the publish folder,
    although nothing uses it. Task 12 classifies its licence and decides whether the publish can
    leave it out.
  - FlaUI 5.0.0 and its `System.*` 8.0.x dependencies are MIT and test-only.
- **Why:** the metapackage would also bring the AI, ML, Widgets and Search components, which the
  shell doesn't use. Fewer packages means fewer licences to classify and less to ship.
- **Cost if wrong:** the owner may reject one of the Microsoft licences at Task 12, and the package
  would then need a replacement or an override. The publish folders are about 215 MB (x64) and
  242 MB (arm64), with 465 files each: self-contained .NET plus the Windows App SDK and
  ReadyToRun. Any installer-size budget will have to reckon with that.

### R55: Task 10's signing scripts and CI chain, as built

- **Decision:** accepted as built. It goes beyond the brief in these ways:
  - New-DevCertificate creates the key as non-exportable. It reuses a certificate only if it has
    the exact subject, is valid now, has its private key and carries the Code Signing EKU.
  - The root and Trusted Publishers stores get the public certificate only.
  - Invoke-DevSign also looks in the machine store, and passes signtool `/sm` for it. It fails
    when nothing matches the first-party patterns.
  - Both certificate scripts import `Microsoft.PowerShell.Security` by path from `$PSHOME`.
  - CI signs win-x64 under PowerShell 7 and win-arm64 under Windows PowerShell 5.1, each with its
    own certificate. It also checks that a second run under 5.1 reuses the first certificate.
  - CI verifies every file in both folders against its catalog, not only the first-party files.
  - The UI smoke tests now run against the signed x64 build.
  - The development guide calls the scripts with `&`, so one set of commands works in both
    shells. It also warns about the trusted root and shows how to remove it.
- **Why:**
  - A dev root in the trust store shouldn't have a key that can be copied off the machine.
  - signtool searches only the user's store unless it's given `/sm`, and CI uses the machine
    store.
  - Windows PowerShell 5.1 started from PowerShell 7 inherits PowerShell 7's module folders and
    loses the `Cert:` drive.
  - Running each edition in CI is the only proof that the scripts work on both, because R5 keeps
    signing off the laptop.
  - Task 11 relies on the catalog listing every file.
- **Cost if wrong:** about 130 more lines in `ci.yml`, and a second dev certificate on each
  throwaway runner.

### R56: The release catalog also carries SHA-1 entries, so Task 11 looks files up by SHA-256 only

- **Decision:** accepted. Task 11 keeps the plan's step 5 exactly: hash with
  `CryptCATAdminAcquireContext2` (SHA256) and `CryptCATAdminCalcHashFromFileHandle2`, then pass
  that 64-character hash as the member tag. It must never fall back to the SHA-1 API or a SHA-1
  tag, even for a file that "isn't found". Task 17 records this.
- **Why:** makecat with `CatalogVersion=2` and `HashAlgorithms=SHA256` writes two entries per
  file, so HiveMind.cat holds 930 entries for 465 files. A `certutil -dump` at inspection showed
  the difference between them:
  - each 64-character (SHA-256) entry carries the SPC indirect data, and its digest equals the
    entry's tag
  - each 40-character (SHA-1) entry carries only an empty member-info attribute

  So a SHA-1 tag still finds an entry in the catalog. That was observed, not chosen.
- **Cost if wrong:** a verifier that looked files up by SHA-1 would trust a file made to collide
  with a listed one. A chosen-prefix collision needs control of the original file as well, so the
  risk is small, and the plan's SHA-256 lookup costs nothing.

### R57: Nothing checks yet that running HiveMind leaves its folder unchanged

- **Decision:** Task 11 adds a CI check after the UI smoke tests. It must confirm that the x64
  publish folder still holds exactly the files it had at signing time, and that every file still
  verifies against `HiveMind.cat`.
- **Why:** the smoke tests run the signed build after its catalog is made. If the shell or the
  Windows App SDK writes into its own folder (a cache, a log, a generated resource file), Task 11's
  catalog check would fail on users' machines. The smoke tests would never notice.
- **Cost if wrong:** one more CI step, which runs in seconds.

### R58: The per-user dev-certificate path has never run, by design

- **Decision:** accepted. The owner tries it once at wrap-up, on a dev machine of their choice:
  1. the three documented steps (`New-DevCertificate -Scope CurrentUser`, which shows Windows'
     trust prompt, then sign, then catalog)
  2. `Setup-DevMachine -InstallDevCertificate`
  3. the removal snippet

  The dev signatures stay untimestamped, as the plan specifies.
- **Why:** R5 keeps certificates and trust-store changes off the laptop, and CI can test only
  the elevated machine-store path. The two paths share every line except the store name and the
  trust prompt.
- **Cost if wrong:** a fault in the per-user path, such as the prompt being refused or the
  `CurrentUser\Root` write failing, shows up only when someone runs it. Untimestamped dev
  signatures stop validating when the certificate expires after a year. The development guide
  says so.

### R59: Task 11's peer verifier and trust fixtures, as built

- **Decision:** accepted, with these departures from the brief:
  1. `NativeMethods.txt` adds `CreateFile`, `SetFilePointerEx`, the `WINTRUST_*` structs,
     `CERT_NAME_ATTR_TYPE` and `BCRYPT_SHA256_ALGORITHM`. The calls need them. The common-name OID
     is a `u8` literal, so `szOID_COMMON_NAME` isn't generated.
  2. Every `WinVerifyTrust` call also sets `WTD_REVOCATION_CHECK_NONE |
     WTD_CACHE_ONLY_URL_RETRIEVAL`, so verifying never reaches the network.
  3. `Verify` accepts only fully qualified paths. A relative path, or one containing NUL, fails
     closed. Paths are opened in `\\?\` (or `\\?\UNC\`) form. A path already in `\\?\` or `\\.\`
     form is passed through, and the folder check then judges what it resolves to.
  4. Two CI steps the brief didn't ask for:
     - "Check the trust tests ran" reads the trx files and fails unless each of the 7 fixture tests
       ran once and passed. A skip fails it.
     - "Record the signed win-x64 folder" writes R57's baseline straight after signing. The
       baseline lists folders as well as files.
  5. The fixture script's signtool checks go beyond the brief's list. The passes pin the signer
     with `/sha1`. It also checks `TrustProbe.dll` against the catalog and the catalog's own
     signature, and it asserts the copies, the junction and the tampered byte.
  6. Each of the four probe publishes gets its own `obj` and `bin` folders. The `GITHUB_ENV` line
     is written as UTF-8.
- **Why:** each one makes a check stricter or easier to trust and loosens nothing. Item 2 follows
  the no-network rule for `src/`. Item 4 turns a broken fixture setup into a red build, where
  before it would have been seven quiet skips.
- **Cost if wrong:** item 2 can fail closed on a real release. If a SignPath signature needs a
  certificate the machine has neither in its stores nor cached, the chain can't be built, and
  HiveMind refuses its own peer. That loses the feature, not security. Authenticode signatures
  normally carry their intermediates, but no SignPath-signed build has been checked yet. Whether
  cache-only retrieval also stops Windows fetching a missing root on demand is untested. Task 13
  carries the check as a release-checklist item: verify the first SignPath-signed build on a clean
  machine, such as one of Task 15's Defender VMs.

### R60: The trust fixtures run only in the x64 CI job

- **Decision:** accepted. The `windows-arm64-tests` and `linux-tests` jobs don't build fixtures,
  so the 7 fixture tests skip there. Two tests that need no fixtures (a missing peer, and an
  unsigned file in the install folder) run on every Windows job and locally. They exercise
  `CreateFile`, `GetFinalPathNameByHandle` and the `WinVerifyTrust` call on ARM64.
- **Why:** building fixtures needs machine-store certificates, an elevated session and the SDK's
  signtool. R5 keeps all of that off the dev machine, and the x64 job already has it. The verifier
  is managed code over the same Win32 calls on both architectures.
- **Cost if wrong:** on ARM64 nothing runs past the signature check: not the signer's name, the
  catalog hash or the catalog lookup. A fault in those steps that happens only on ARM64 would show
  up the first time signed ARM64 bits run on ARM64 hardware. Both are 64-bit Windows with the same
  struct layouts, so the risk is low. The phase that ships ARM64 should add a signed ARM64 smoke
  check.

### R61: Where failing closed bites, and what Task 17 takes from it

- **Decision:** accepted as built. These go to the threat model (Task 17) as inputs, and the first
  two also go to the later work that calls `Verify`:
  1. **Contention.** The peer and the catalog are opened sharing read access only. If another
     process has either open for write (an updater, or some antivirus products), the open fails
     with Win32 error 32, and `Verify` returns `NotInInstallDirectory` or `CatalogInvalid`.
     `Verify` doesn't retry. Whether to retry, and for how long, is the caller's decision.
  2. **Verify, then launch.** `Verify` closes its handles before it returns. A caller that
     verifies a file and then starts it leaves a gap in which anyone who can write to the install
     folder could swap the file. The threat model should say how the launch path closes or accepts
     that gap, for a Program Files install and for a user-writable one.
  3. **Revocation** isn't checked, as the brief specifies.
  4. **The first common name wins.** `CertGetNameString` returns the first CN when a subject has
     more than one. Many projects share the release signer's name, which is why a peer must also
     be in the signed catalog.
  5. **A junction used as the install folder** resolves to its target, and peers in the target
     pass. Only a peer reached through a junction inside the folder fails.
- **Why:** refusing to trust is the safe default. A false refusal costs a retry or an error
  message. A false acceptance would hand the elevated broker to the wrong program. Callers and
  their retry policies arrive in later phases.
- **Cost if wrong:** until a caller retries, a machine whose antivirus holds files open could see
  HiveMind refuse its own peer now and then. If Task 17 doesn't carry item 2, the threat model
  misses a time-of-check gap.

### R62: BenchmarkDotNet 0.15.8 with its default toolchain

- **Decision:** the benchmark harness uses BenchmarkDotNet 0.15.8, the newest stable release. Only
  0.16.0 previews are newer. It asks for Microsoft.CodeAnalysis.CSharp 4.14.0 or later, and the
  transitive pinning of R13 lifts that to 5.0.0, so restore raises no NU1109. The default toolchain
  stays: a local dry run (`--filter * --job Dry`) built the generated project under this repo's
  locked restore, central package management and warnings-as-errors, ran both `Walk_Fixture`
  cases and finished in about 32 s. `InProcessEmitToolchain` wasn't needed. CI never runs the
  switcher, only `self-check` and `budget`.
- **Why:** a preview would bring its own churn into a dev-only tool, and the default toolchain
  measures in a separate process, which is the more trustworthy number.
- **Cost if wrong:** if a later SDK or package update breaks the generated project, the switcher
  fails locally while CI stays green. The fix then is one line: configure `InProcessEmitToolchain`.

### R63: What "inaccessible" counts, and how the walker handles a changing registry

- **Decision:** accepted as built. `Inaccessible` counts more than the brief's "keys it can't
  open":
  - a key the walk listed but couldn't open: access denied, or deleted since the listing;
  - a key whose subkey or value listing stopped early on an error, such as `ERROR_KEY_DELETED`.
    That includes the root of a walk, and a key counts once however many of its listings fail;
  - in `budget`, a top-level key that won't open, such as `HKLM\BCD00000000` without administrator
    rights.
  The name of a key that won't open is still searched for the match token, because the listing has
  already returned it. `ERROR_MORE_DATA` grows the buffer and retries the same index up to 8 times
  per index. Then that key's listing ends and the key counts as inaccessible, so a value that
  another process keeps growing can't loop the walk forever. Every key opens with `KEY_READ` and
  `REG_OPTION_OPEN_LINK`. A link counts as one key with one value and is never followed. The walk
  uses an explicit stack and per-walk heap buffers, with no recursion and no `stackalloc` inside
  the walk.
- **Why:** the live registry changes during a 30-second walk. A count that hides failed listings
  would overstate coverage. The baseline doc explains each rule, so the totals can be compared
  with other tools.
- **Cost if wrong:** totals differ from tools that follow links or retry with more rights. That is
  documented, not hidden.

### R64: Two small additions to the brief

- **Decision:** accepted as built:
  - CA1707 is off for `benchmarks/**`, as it already is for `tests/**`, because the brief names the
    benchmark method `Walk_Fixture`.
  - The informational budget step has `timeout-minutes: 5`. Before Task 14 the `windows` job took
    about 3 minutes; with the two benchmark steps it takes about 5 minutes 20 seconds, of its 30.
- **Why:** both keep the brief's names and keep a hung walk from eating the whole job. The job
  timeout was not raised.
- **Cost if wrong:** if a slower runner image ever needs more than 5 minutes for the walk, the step
  times out and the report says nothing about that run. The build stays green either way.

### R65: The CI runner misses the scan budget, and Phase 1 owns the answer

- **Decision:** the CI row stays as measured: 29.038 s for a full scan against the 20 s budget, and
  46.1 ms to the first result against 250 ms, on a 4-processor GitHub-hosted Windows Server 2025
  runner. The result is FAIL, and that is informational in Phase 0. Phase 1, which builds live
  search, owns the 20-second scan budget. If the owner laptop row also misses it, Phase 1 brings
  the walk under budget or the spec's budget changes by a recorded decision.
- **Why:** the spec's budget names a typical Windows 11 machine with 8 cores and an SSD. A hosted
  runner with half the cores and a build-tool registry isn't that machine. The row is a fixed
  reference for catching regressions in the walker.
- **Cost if wrong:** if desktop machines miss the budget too, Phase 1 starts with a known
  performance gap. Finding that out now, with a baseline in hand, is cheaper than finding it after
  search ships.

### R66: Dev-only packages and native binaries that Task 12 must account for

- **Decision:** every package in `benchmarks/HiveMind.Benchmarks/packages.lock.json` was checked
  against its nuspec in the local NuGet cache. All are MIT except the three Win32 metadata packages
  that CsWin32 already brings to the other CsWin32 projects. Those are under the Windows SDK
  licence and used at build time only (R41). Two MIT packages declare their licence as a file
  rather than an expression: `CommandLineParser` 2.9.1 (`License.md`) and
  `Microsoft.DotNet.PlatformAbstractions` 3.1.6 (`LICENSE.TXT`). Both files are MIT text. Two
  packages bundle native binaries:
  - `Microsoft.Diagnostics.Tracing.TraceEvent` 3.1.21: `KernelTraceControl.dll` and `msdia140.dll`
    for amd64, arm64 and x86;
  - `Gee.External.Capstone` 2.3.0: Capstone for Windows, Linux and macOS.
  The benchmarks never ship, and `Publish-HiveMind.ps1` publishes only the app and the broker.
- **Why:** handoff section 7 sends any dependency outside the allowed licences to the owner. None
  is outside it. Task 12's licence gate and binary scan still need to know which lock files and
  folders are dev-only, so they neither flag nor miss these files.
- **Cost if wrong:** if Task 12 scans every lock file the same way, it flags dev-only packages and
  needs an exclusion for `benchmarks/`. If it scans only shipped closures, nothing changes.

### R67: The threat model is accepted as built, and later tasks keep its rows current

- **Decision:** `docs/security/threat-model.md` and `ThreatModelPolicyTests` are accepted as built,
  with four departures from the brief:
  - The policy test has 32 cases instead of the brief's 7. Each element must have one table with
    rows S, T, R, I, D and E, six non-empty cells per row and a `spec N.N` citation. Each of the
    eight abuse cases must have a subsection. Every row marked `<N> (built)` must name a test or a
    CI step, and the named tests and steps must exist. The file must be ASCII.
  - The built-row rule matches any `<N> (built)`, not only `0 (built)`, so later phases get the
    same check.
  - Element headings are numbered (`E1.`) and capitalised. The test ignores numbering and case.
  - Checks that land later in Phase 0 are named by the plan's task titles and marked
    `(Task 12, later in Phase 0)` and the same for Tasks 13 and 15.
  Tasks 12, 13 and 15 each change their own rows to `0 (built)` and name the real CI step or test
  in the same commit that adds it. The policy test then checks that the names are real. The wrap-up
  checks that no `later in Phase 0` marker is left.
- **Why:** the stricter test makes the document's central claim checkable: a mitigation marked
  built has a check, and that check exists. A table that only exists can't promise that.
- **Cost if wrong:** renaming a test or a CI step now fails the policy test until the threat model
  is updated. That is intended, and the error names the missing check.

### R68: Dependabot version updates are on by the spec's choice, correcting R46

- **Decision:** `.github/dependabot.yml` stays as Task 2 wrote it: weekly NuGet updates, with minor
  and patch grouped, and weekly GitHub Actions updates. R46's line "Routine version updates stay
  off" described only the settings page, and it was wrong about the outcome. GitHub reads
  `dependabot.yml` from the default branch, so version-update pull requests start when this file
  reaches `main`. None has been opened yet. Threat model OR27 now points here and keeps only its
  other half: re-checking the repository settings at each phase wrap-up.
- **Why:** spec 12.3 lists Dependabot with the locked package versions, and the plan's Task 2
  creates this file. The spec and the plan win over a summary line in a ruling. Grouped updates
  arrive as pull requests that pass the same required checks as any other change.
- **Cost if wrong:** a weekly pull request or two to review or close. If the owner doesn't want
  them, deleting the file or narrowing its schedule turns them off. Security updates are unaffected
  either way.

### R69: The threat model's open questions go to Phase 1 or the owner, not into Phase 0

- **Decision:** Phase 0 adds no code for the threat model's open risks. Three need a person's
  call, and they go on the wrap-up's owner list:
  - **CodeQL (OR26):** spec 12.3 lists it among the pull request checks, and no Phase 0 task adds
    it. GitHub's default setup is a repository setting, which handoff section 7 reserves for the
    owner. The alternative is a workflow file in a later task.
  - **No elevation from a user-writable folder (OR1):** the threat model recommends that the broker
    never start from a folder that fails an admin-only ACL check. That changes portable mode
    (UX-09) and spec 6.6's one-prompt flow, so the owner confirms it when Phase 1 starts.
  - **Environment settings reaching the broker (OR4):** the spec is silent. Phase 1 decides,
    starting from the proposal to turn off startup hooks in the broker.
  Spec 8.1's table still says System32 only, while R39 also keeps the application folder. The
  threat model follows R39 and says so. The spec text is left for Phase 1, which owns the launch
  path.
- **Why:** none of these is reachable on the branch. Nothing launches the broker, and there is no
  pipe. Each one changes a product decision, not a Phase 0 check.
- **Cost if wrong:** if CodeQL should have been in Phase 0, it's one small task later. The
  repository is public, so code scanning costs nothing to turn on.

### R70: The owner approves ten licence overrides for Task 12

- **Decision:** asked first, as handoff section 7 requires, the owner approved overrides for every
  package in the shipped projects' closures (App, Broker, Core, Interop) that lacks an allowed SPDX
  expression. Each entry is pinned to the exact version, so every update is reviewed again:
  - **Ships, unused:** `Microsoft.Web.WebView2` 1.0.3719.77. The nuspec declares a licence file,
    `LICENSE.txt`, which is BSD-3-Clause text. Task 12 measured what reaches each publish folder:
    two native files, `WebView2Loader.dll` and `Microsoft.Web.WebView2.Core.dll`, plus
    `Microsoft.Web.WebView2.Core.Projection.dll`, which the build generates from WebView2's
    metadata. This entry first said one file; it was corrected at Task 12's inspection, and the
    override covers the whole package, so the licence call is unchanged. Nothing in HiveMind uses
    them (R54). The owner chose to keep WebView2 rather than try to strip it from the publish,
    which risks breaking WinUI at run time.
  - **Build time only, under the Windows SDK licence; nothing ships:**
    - `Microsoft.Windows.SDK.BuildTools` 10.0.26100.4654
    - `Microsoft.Windows.SDK.BuildTools.MSIX` 1.7.251221100
    - `Microsoft.Windows.SDK.Win32Docs` 0.1.42-alpha
    - `Microsoft.Windows.SDK.Win32Metadata` 71.0.45-preview
    - `Microsoft.Windows.WDK.Win32Metadata` 0.13.25-experimental
    The last three come with CsWin32 (R41). The first two come with the Windows App SDK (R54).
  - **Ships, under the Microsoft Windows App SDK licence, which allows redistribution:**
    `Microsoft.WindowsAppSDK.Base`, `.Foundation`, `.InteractiveExperiences` and `.WinUI`, all
    2.7.0. The spec's choice of WinUI 3 requires them.
  This answers threat model OR29: Task 12 marks WebView2's licence settled and leaves it in the
  publish. The benchmarks are dev-only (R66), so their packages are outside the gate.
- **Why:** each package declares a licence file or a URL instead of an SPDX expression, so a
  strict gate can't pass it without a reviewed entry. The three groups differ in what reaches users,
  and each justification says which group the package is in.
- **Cost if wrong:** if a Microsoft licence term turns out to conflict with Apache-2.0
  distribution, the affected packages need replacing. For the Windows App SDK that would mean
  revisiting the spec's UI framework.

### R71: A menu bar and tooltips (owner request)

- **Decision:** the owner asked for the menus of a full-featured open-source program, and for
  tooltips. Spec 6.2 drew no menu bar, so it now has one:
  - **Layout:** its own row under the tab title bar.
  - **Menus:** seven, in this order: File, Edit, View, Go, Favorites, Tools, Help.
  - **Coverage:** every command in the 6.8 keyboard table and every user-facing feature in 6.2 to
    6.7 and 6.11 can be reached from a menu.
  - **regedit habits:** regedit's commands stay in regedit's menus.
  - **Item list:** the full list, with shortcut, spec section and phase for each item, is the
    Menus table in `design/mockups/README.md`. Spec 6.2 gives the rules and points to that table.
    If the two disagree, the spec wins and the table is corrected.

  Spec 6.2 also gains a tooltip rule, which follows WCAG 2.2 SC 1.4.13 and never uses the `title`
  attribute. The usability test plan's observation sheet gets a "Path used" column (menu, shortcut,
  command palette, mouse), so the sessions show whether people use the menus.
- **Why:** admins coming from regedit expect its menus (principle 6). A menu bar lets people find
  every command without first learning the shortcuts or the command palette. Tooltips are how
  "explain in place" (principle 2) works for icon-only buttons. Keeping the full item list in one
  table, with the spec pointing at it, means only one copy needs updating.
- **Cost if wrong:** the usability sessions may show that the menu bar crowds the window. Phase 1
  can then turn it into a compact menu button, and the commands and the table stay the same.

### R72: Performance (owner request)

- **Decision:** the owner asked to optimize performance. There are two parts.
  - **The mockups (Task 18):**
    - No framework and no build step; one shared stylesheet and one shared script.
    - Under 150 KB without the screenshots.
    - The screenshot script fails if any page takes more than 1000 ms to load.
  - **The product (new Task 19, in Phase 0, before Task 12):** a performance pass against spec 12.1
    on the code that exists:
    - the benchmark walker, which Phase 1's scanner starts from;
    - ReadyToRun for the broker;
    - new measurements for cold start, memory, and expanding a key with 10,000 subkeys.

    The main target is the full scan. The Task 14 baseline missed its budget: 29.0 s against 20 s
    on a 4-processor CI runner (run 46219328553).
  - **Rules for both parts:**
    - The work and the answers stay the same.
    - The live registry is only read.
    - Tracked numbers come from CI only (R16).
- **Why:** Phase 0 has no product code that reads the registry, so the walker is the only thing to
  speed up. Settling its parallel design now shapes the scanner before Phase 1 writes it. Measuring
  cold start and memory now catches the WinUI shell growing heavier early.
- **Cost if wrong:** one extra task. If a 4-processor runner can't reach 20 s, the baseline
  document says where the time goes instead of bending the budget, and the budget is checked again
  on an 8-core machine.

### R73: The permissions audit waits for the first release (owner request)

- **Decision:** the owner asked to make sure all admin and other security permissions are good.
  The owner then asked to hold that work until HiveMind has a first release on GitHub. So far it
  has only been a read-only look at the repository settings, and nothing was changed. It becomes
  Task 20, after the first release, and covers two things:
  - the GitHub settings, where every change is asked first (handoff section 7);
  - a review of every elevation, token, ACL and privilege the code uses.
- **Why:** this was the owner's call. Permissions start to matter to users when there is something
  to install.
- **Cost if wrong:** a problem found later costs more to fix. The threat model (Task 17) already
  lists the known permission risks and gives each one an owner, so no known item is waiting on the
  audit.

### R74: The project contact address

- **Decision:** `hivemindregedit@protonmail.com` is the project's contact address, as the owner
  stated on 2026-11-30. It replaces the OWNER-TODO markers (R44):
  - In `CODE_OF_CONDUCT.md`, it is the enforcement contact.
  - In `SECURITY.md`, it is the private fallback alongside GitHub's private vulnerability
    reporting.

  The threat model's OR30 is resolved.
- **Why:** Contributor Covenant 2.1 needs a private address for reports. Reporters without a GitHub
  account need a security channel too. A project mailbox keeps the owner's personal address out of
  the repository.
- **Cost if wrong:** if nobody reads the mailbox, conduct and security reports go unanswered.
  Checking it is on the owner's list.

### R75: No release until HiveMind is a finished product

- **Decision:** the owner first approved a release. `CODE_SIGNING_POLICY.md` promises no binary
  releases until SignPath approves the project, so that release would have been a source-only
  pre-release. When asked about a test build instead, the owner chose to keep working until
  HiveMind is a finished product ready for an actual release. As a result:
  - There is no Phase 0 release, no source-only release and no test build.
  - The first GitHub release ships a finished product with SignPath-signed binaries.
  - The earlier go-ahead no longer applies. A pull request to `main`, a merge, a tag or a release
    is asked first again (handoff section 7).
  - Task 13 builds the SignPath-ready release workflow and its dry run, with no source-only mode.
  - Task 20 (R73) waits for that first release.
- **Why:** Phase 0 builds an empty window and a broker self-test. Releasing that gives users
  nothing to use, and an unsigned binary would break the signing policy.
- **Cost if wrong:** if the owner wants an early marker release, Task 13's workflow needs a
  source-only mode added later. That is a small change, because the notices and SBOM steps
  already exist.

### R76: The release notices need more than the CI notices

- **Decision:** the notices that Task 12 writes on every CI build stay as the brief describes:
  a table of each shipped package, its version, its licence and its project, plus each override's
  justification. They aren't enough for a binary release, so before the first release (R75) the
  release notices must also carry:
  - the full licence text and copyright line of every shipped package, which MIT and
    BSD-3-Clause require when binaries are redistributed;
  - the Windows App SDK licence terms;
  - the self-contained .NET runtime pack's `LICENSE.TXT` (MIT) and `THIRD-PARTY-NOTICES.TXT`.
    The runtime pack ships in every publish folder, including `coreclr.dll` and `hostfxr.dll`,
    but it isn't in the restore's package list, so neither the notices nor the SBOMs name it.

  Threat model OR31 tracks this. Task 13 adds a release-checklist item that holds the release
  until the notices are complete, and doesn't build it. Task 13's zip uses Task 12's notices
  until then.
- **Why:** Phase 0 ships nothing, and the first release is a finished product. Building full
  notices now would mean choosing where each licence text comes from (package files, nuspec URLs,
  or copied text). That choice belongs with the release work, after the dependency list has
  settled.
- **Cost if wrong:** a release made without the checklist would redistribute binaries without
  their required notices. The checklist item and OR31 both stand in its way, and the work itself
  is small: the licence files are already in the NuGet cache and the runtime pack.

### R77: The SignPath action runs without a declared licence, for now

- **Decision:** `release.yml` submits signing requests with
  `signpath/github-action-submit-signing-request`, pinned to commit `a2c5b60` (`v3.2`). Its
  repository has no LICENSE file, and GitHub reports no licence for it. It stays for now, because:
  - it runs only on the real signing path, which nothing reaches until SignPath approves the
    project and the owner tags a release (R75);
  - nothing from it ships. It's CI tooling, not a package in HiveMind's binaries, so the licence
    gate and its overrides (R70) don't apply;
  - its author is SignPath GmbH, the service that will hold the release key and receive the API
    token anyway, so it adds no new party to trust. The SHA pin stops its code changing underneath.

  Before the first release, the owner settles it: accept the action as SignPath's own integration,
  get a licence for it from SignPath, or have the workflow call SignPath's REST API directly. The
  release checklist item "R77: the SignPath action's licence" holds the release until then.
- **Why:** replacing it now would mean writing a client for an API the project can't call until
  SignPath approves it, so the code would ship untested. The choice is cheap to make once approval
  comes.
- **Cost if wrong:** if the owner won't accept the action, the two "Sign ... with SignPath" steps
  become a script that calls SignPath's REST API. That's a contained change to the sign job, made
  before any release.

### R78: A dry run keeps its binaries for one day

- **Decision:** the release workflow keeps its binary artifacts (`unsigned-win-x64`,
  `unsigned-win-arm64`, `signed-win-x64` and `signed-win-arm64`) for one day on a dry run and seven
  on a release. The notices and SBOMs stay seven days either way. CI uploads no binaries, so these
  are the only HiveMind builds a run offers.
- **Why:** the repository is public, so anyone signed in to GitHub can download a run's artifacts.
  A dry run's binaries are dev-signed with a certificate trusted nowhere, and R75 rules out a test
  build: seven days of downloadable builds after every dry run comes too close to one. The jobs
  pass the files to each other within minutes, so one day, GitHub's minimum, costs nothing.
- **Cost if wrong:** re-running one failed job of a dry run more than a day later fails at its
  download, and the whole workflow has to run again. The first dry run (46669172983) keeps its
  artifacts until they expire, seven days after 2026-12-01; deleting them sooner is the owner's
  call.

### R79: The Defender gate runs on files that carry Mark-of-the-Web

- **Decision:** the gate's runbook has the release candidate carry the mark Windows puts on a
  download (Mark-of-the-Web) before it's unzipped. A zip downloaded through a browser in the VM has
  it already, and a copied zip gets it from one `Set-Content -Stream Zone.Identifier` line. File
  Explorer's Extract All then carries it onto every file. If SmartScreen warns before the broker's
  UAC prompt, the person running the gate chooses Run anyway and records the warning in the release
  record. A SmartScreen warning doesn't block the release by itself; a Defender detection still
  does.
- **Why:** users download HiveMind, so their copy carries the mark, and Defender treats such files
  differently: block at first sight sends only files from the internet to its cloud backend. A
  copied, unmarked zip could pass a gate that a user's download would fail. SmartScreen warns about
  any signer with no reputation yet, which a first release can't avoid, so treating the warning as a
  blocker would hold every first release for a reason the project can't fix.
- **Cost if wrong:** if the owner wants a SmartScreen warning to block, the runbook's step 3 and
  "The rule" change, and the first release waits until the signer has built up some reputation. If
  marking the zip turns out to need something else on a VM, only the runbook changes.

### R80: CI fails when a test leaves a hive folder behind

- **Decision:** both Windows CI jobs get a step, "Check no test hive was left behind". It runs after
  the tests (in the `windows` job, after the benchmark self-check too) and fails if any
  `HiveMind-Hive-*` folder is left in the temp folder. This closes the check R49 parked for the
  final review.
- **Why:** `TempHive.Dispose` never throws. If a test leaves a handle open, the hive stays loaded,
  the folder can't be deleted, and the test still passes. Only `TempHiveTests` checked for the
  folder, and only for its own hives. A hosted runner starts with an empty temp folder, so any such
  folder at the end of a job came from that job. The laptop had one, from a benchmark run stopped
  during Task 19 before its cleanup ran; it was unloaded, and it has been deleted.
- **Cost if wrong:** if Windows takes longer than `TempHive`'s two-second retry to release a
  hive's files on a busy runner, the step fails on a slow unload rather than a leak. The step lists
  each folder it finds, so a rerun tells the two apart. If it turns out to be flaky, the step can be
  dropped without affecting anything else.

### R81: Phase 0 reaches `main` by a pull request with a merge commit

- **Decision:** the owner chose, on 2026-12-01, to open a pull request from `phase-0/foundations`
  to `main`, wait for `linux-tests`, `windows` and `windows-arm64-tests`, and merge it with a merge
  commit. No tag and no release follow (R75). The owner also declined a separate review agent, so
  the inline final review (R18) stands.
- **Why:** the ruleset requires a pull request. A merge commit keeps every commit this log cites
  reachable from `main`; a squash or a rebase would not. The pull request also carries the plan
  and the laptop handoff, the two `docs/owner-decisions` commits that pull request #1 didn't
  include.
- **Cost if wrong:** a merge can only be undone by a revert commit on `main`. Phase 1 starts from
  `main` either way.

### R82: The project mailbox works

- **Decision:** on 2026-12-01 the owner confirmed that `hivemindregedit@protonmail.com` receives
  mail. That closes the check R74 left on the wrap-up's owner list. On the same day the owner left
  the rest of that list (items 2 to 10) to the controller's judgment. R83 to R88 record those
  calls.
- **Why:** `SECURITY.md` and the Code of Conduct send reports to this address, so it has to work
  before anyone relies on it.
- **Cost if wrong:** none. If the mailbox stops working, both files change to a new address.

### R83: CodeQL's default setup is on

- **Decision:** CodeQL code scanning runs with GitHub's default setup and its default query suite,
  for GitHub Actions, C# and JavaScript/TypeScript. It was turned on on 2026-12-01 under the
  owner's go-ahead (R82), which settles OR26. Its first run on `main` passed and raised one alert,
  `js/xss-through-dom` in `design/mockups/app.js`: `placeIcons` put text from the page's
  attributes back into the page as HTML. It now builds each icon with DOM calls, and the three
  mockup pages render the same icons as before. CodeQL isn't a required check; the "Protect main"
  ruleset keeps its three.
- **Why:** spec 12.3 lists CodeQL among the pull request checks, and code scanning is free for a
  public repository. The default setup needs no workflow file to maintain, and it runs on pull
  requests to `main` and on pushes to it. The mockups never ship, and their attribute text comes
  from the mockups' own pages, so the alert couldn't be exploited. Fixing it was cheaper than
  dismissing it, and it keeps the alert list empty, so a new alert stands out.
- **Follow-up (2026-12-01, PR #6):** the first fix only moved the alert. CodeQL's check on the pull
  request flagged the same rule on the `<use>` element's `href`, which still took the page's
  attribute text. `placeIcons` now takes each link from a table built from the `ICONS` names and
  leaves an unknown name alone, so no page text reaches the markup or a URL. Every name the pages
  use is in `ICONS`, and headless Edge renders the three pages to byte-identical DOMs before and
  after the change.
- **Cost if wrong:** while CodeQL isn't required, a pull request with a new alert can still merge.
  Making it required is one ruleset change, which the owner makes (handoff section 7). If the
  default setup misses something a custom query would catch, a workflow file can replace it.

### R84: OR1 confirmed: no elevation from a user-writable folder

- **Decision:** the threat model's proposal for OR1 stands, settled on the owner's go-ahead (R82)
  rather than at the start of Phase 1. Phase 1's launch path:
  - resolves the install folder's final path, and checks that only Administrators, SYSTEM and
    TrustedInstaller can write to it, its files or the folders above it, and that nothing on the
    path is a reparse point;
  - accepts the verify-then-launch gap for a folder that passes, such as Program Files or an MSIX
    install;
  - never starts the broker from a folder that fails. It says why in an InfoBar and offers
    read-only use or a per-machine install instead;
  - warns when an elevated HiveMind process that it didn't start, such as the App run as
    administrator or `hm.exe` in an admin shell, runs from a folder that fails the check.

  So the portable ZIP (UX-09) elevates only when an administrator has put it in an admin-only
  folder. Extracted under the user's profile, in Downloads or on removable media, it browses,
  searches and edits what the user can already reach, and asks for nothing more. OR4, the
  environment settings that reach the broker, stays a Phase 1 decision (R69).
- **Why:** in a user-writable folder, code at the user's level can swap the broker or a DLL it
  loads after any check, and the user then sees a genuine HiveMind UAC prompt. No amount of
  checking closes that. In an admin-only folder, anyone who can swap the files already has the
  rights the broker would give them.
- **Cost if wrong:** portable users who expect one UAC prompt get an InfoBar instead. If that
  proves too strict, Phase 1 could copy the broker into an admin-only folder at its first
  elevation, which is a per-machine install by another name.

### R85: Phase 1 starts from the mockups; the usability sessions run when admins can be found

- **Decision:** the mockups in `design/mockups/` stand as Phase 1's starting design. The usability
  sessions in `docs/ux/usability-test-plan.md` still happen, on the mockups, as soon as the owner
  can find 3 to 5 admins. Phase 1 doesn't wait for them:
  - M1's screens (the tree, the value list and the address bar) can be built first, since the
    plan's five tasks hardly test them.
  - The results should arrive before M2's Pending changes and M3's Search everything are built,
    since the tasks test those screens most. If they arrive later, the same tasks run on the
    build.
  - They must arrive before the first release. The release checklist gets an item for
    `docs/ux/usability-results.md`.

  This departs from spec 6.9, which puts the test before any Phase 1 UI work.
- **Why:** the sessions need admins who didn't work on HiveMind, and only the owner can recruit
  them. The controller can't run them. Holding all of Phase 1 for them would stop work that the
  test doesn't cover.
- **Cost if wrong:** if the sessions find a problem in the main window's layout, M1's UI is
  reworked. M1 is read-only, so that rework is smaller than it would be after M2 or M3.

### R86: The owner laptop's benchmark rows

- **Decision:** the "Owner laptop" rows in `docs/benchmarks/phase-0-baseline.md` come from two runs
  of the `budget` command on 2026-12-01, a few minutes apart. The laptop is described there in
  words only: a 2015 dual-core laptop processor with 4 logical processors, about 12 GB of RAM, a
  SATA SSD, and Windows 11 23H2 (OS version 10.0.22631). The `budget` command only reads the live
  registry; its expand test uses a throwaway app hive, and no hive folder was left behind.
  - **Full scan:** 386,098 keys and 657,579 values, in 19.629 s and 17.968 s. Both runs are within
    the 20 s budget, but with little room, on a machine with 2 cores where the spec names 8.
  - **First result:** 310.2 ms, then 220.4 ms. The first run missed the 250 ms budget.
  - **Expand 10,000 subkeys:** first rows in under 1 ms and all names in under 85 ms in both runs,
    well within the budget.
  - **Cold start:** no laptop row. The `startup` command times the Phase 0 shell, which is an empty
    window, and the row was meant to be measured after a restart. The laptop's cold start is
    measured on the first Phase 1 build (M1), which has a tree and a value list worth timing.

  CI stays the record for spotting regressions (R16). Phase 1 measures its real search (M3) on
  this laptop as well as on CI. If the first result still misses 250 ms here, M3's plan decides
  between changing the search order and naming a machine class for that budget, as the scan
  budget does.
- **Why:** the CI runner is Windows Server with a build machine's registry. The laptop is a real
  Windows 11 desktop, and a slower one than the spec's typical machine, so what passes here should
  pass there. The missed first result is the finding these rows exist for.
- **Cost if wrong:** two runs say little about the spread. The same walker on CI took between
  10.9 s and 18.5 s, so one slow laptop run could be noise. Phase 1 adds more runs.

### R87: Signing: SignPath waits for a release, R77 is accepted, R58 closes untried

- **Decision:**
  - **No SignPath application yet.** SignPath Foundation's terms say that the project "must
    already be released in the form that should be signed", and that executables need "a certain
    verifiable reputation". HiveMind has no release, so an application now would fail. Task 13's
    SignPath setup (the project, the two artifact configurations, the policy, the secret and the
    variable) waits for approval, as before.
  - **That clashes with R75 and `CODE_SIGNING_POLICY.md`.** They promise that the first release
    ships SignPath-signed binaries, and that there are no binary releases before SignPath
    approves. Both can't hold. Nothing has to change while there's no release, but the owner
    chooses one way out before the first release:
    1. **Ask SignPath first (recommended).** One email from the project address: the source is
       public, CI and a signed dry run work, and there's no release yet. Does the project qualify,
       or what release would? If it qualifies, nothing changes.
    2. **Release without signatures first, then apply.** The zips ship with `SHA256SUMS` and
       GitHub's build attestations. The broker trusts only a signed App (the peer verifier checks
       the signature, the publisher and the catalog), so an unsigned build never elevates. It
       browses, searches and edits only what the user can already reach. `CODE_SIGNING_POLICY.md`,
       R75 and the release workflow change, and the workflow needs an unsigned mode.
    3. **A paid code-signing certificate or signing service instead of SignPath.** It costs money
       every year and an identity check, and the workflow's signing steps change.
  - **R77: accepted.** The release workflow keeps `signpath/github-action-submit-signing-request`
    as SignPath's own integration, pinned to `a2c5b60`. The release checklist's R77 item now only
    checks that the pin hasn't changed without a review.
  - **R58: closed without the run.** The per-user dev-certificate path stays untried. The
    development guide says so.
- **Why:** an application that the terms rule out would only use up the project's first contact.
  The choice between the three options affects the release workflow and the signing policy,
  which are the owner's promises to users, so it isn't the controller's to make. The SignPath
  action's author is the service that will hold the key anyway, and the pin stops its code
  changing underneath, so a licence for it adds nothing. R58's run would put a trusted root
  certificate on the owner's own machine, for a path only contributors without admin rights use.
  CI already tests the machine-store path, which shares every line except the store name and the
  trust prompt.
- **Cost if wrong:** if SignPath does take projects with no release, the first release waits for
  their review either way, so asking now only saves time. If the per-user path is broken, a
  contributor finds out on first use, and the guide's warning points them at the machine-store
  path.
- **Settled:** R89 (2026-12-01). The owner chose option 2: the first release ships unsigned, and
  SignPath signing follows as soon as SignPath approves.

### R88: The Defender gate: VMs at release time, win-arm64 by a static scan

- **Decision:**
  - **The two VMs are built when the first release is prepared, not now.** The gate runs only
    before a release. VMs built now would have stale snapshots by then, and this laptop has no
    Hyper-V (Windows 11 Home), so they need another machine or a cloud VM. The rehearsal on a dry
    run moves with them: it runs on the first release candidate's dry run.
  - **win-arm64 is gated by a static scan on the x64 VMs.** After the gate, each VM extracts the
    `win-arm64` zip, marked as downloaded, and runs a custom Defender scan of that folder.
    `Get-MpThreatDetection` must still print nothing. The behaviour scenarios run on x64 only.
    `docs/release/release-process.md` says how.
  - **R79 stands.** A SmartScreen warning is recorded and doesn't block a release; a Defender
    detection does.
- **Why:** Defender's signature and cloud checks look at a file's contents, which don't depend on
  the processor the file is built for. Only the scenarios need an ARM64 machine, and one would
  cost money for a single run before each release.
- **Cost if wrong:** a behaviour detection that shows up only on ARM64 would reach users before
  the gate saw it. If that happens once, an ARM64 VM joins the gate.

### R89: The first release ships unsigned; signing follows as soon as SignPath approves

- **Decision:** on 2026-12-01 the owner chose R87's option 2, in these words: "Ship the first
  release unsigned and then sign it as soon as possible afterward."
  - **R75 still holds.** The first release still waits until the owner says HiveMind is a finished
    product. R89 decides only how that release ships, so R75's line that it ships SignPath-signed
    binaries no longer applies.
  - **What the first release ships.** Its zips carry no Authenticode signatures. They come with
    `SHA256SUMS` and GitHub's build provenance attestations, which `release.yml` already
    produces. The release notes say plainly that the build is unsigned and that Windows
    SmartScreen will warn. They also say how to check a download: its SHA-256 hash against
    `SHA256SUMS`, with `Get-FileHash`, and its provenance with
    `gh attestation verify <zip> --repo cwgilgalad/HiveMind`. The SignPath attribution line
    doesn't appear on an unsigned release.
  - **Unsigned builds never elevate.** The peer verifier stays exactly as it is: no bypass, and no
    "trust unsigned" switch. So the first release browses, searches and edits only what the user
    can already reach. Phase 1's design must show this plainly, for example with an InfoBar saying
    that admin edits arrive with the signed release, instead of an elevation attempt that fails.
    Phase 1's planning carries this.
  - **The release workflow gets an unsigned mode.** It's an explicit, separate path that skips the
    SignPath steps and the SignPath signature check. It still runs the OWNER-TODO guard, the
    checksums and the attestations, and it marks the release as unsigned. The SignPath path stays
    as it is, for later. The unsigned mode is built during release preparation and proven by a dry
    run. It isn't built now: nothing is released before R75, and a release can't be tested yet.
  - **Signing follows as soon as possible.** On the day the first release is published, the owner
    applies to SignPath Foundation from the project mailbox, `hivemindregedit@protonmail.com`.
    Once SignPath approves, the settings in the "SignPath setup" section of
    `docs/release/release-process.md` are made, and the next release is signed. If no other
    release is due by then, a point release of the same code ships signed. The unsigned release's
    assets are never replaced in place, because that would break their checksums and attestations
    for anyone who already downloaded them.
  - **OR14 moves** to the first signed release, whose build is the one checked on a clean machine.
  - **OR32 is new.** The threat model records what an unsigned release costs: users can't check an
    Authenticode signature, SmartScreen warnings teach people to click through, and a repackaged
    copy hosted elsewhere is harder to spot.
  - **This departs from spec 8.3.** Its "Until approval" bullet says "no binary releases. CI
    builds stay internal, and developers use a local test certificate." Its "Attribution" bullet
    says releases carry the SignPath line, and its "Runtime verification" bullets say each release
    ships a signed catalog, and that the UI and the broker check each other's Authenticode
    signature. The first release ships no signatures, no signed catalog and no attribution line.
    The peer checks still run, and fail, which is why it never elevates.
    `CODE_SIGNING_POLICY.md`, the README, the development guide, the release process and the
    threat model now say so.
- **Why:** it's the owner's choice. SignPath's terms ask for a project that's "already released in
  the form that should be signed", and for executables with "a certain verifiable reputation". A
  public release with checksums and attestations is the free route that meets them, and it doesn't
  hold the first release back any further. Keeping the peer verifier as it is means the unsigned
  release opens no new way to elevate. Never replacing its assets keeps every check on them honest.
- **Cost if wrong:** early users get no admin edits, and see SmartScreen warnings, until the signed
  release. If SignPath declines anyway, the project falls back to R87's option 3, a paid
  certificate or signing service, and the unsigned mode carries releases meanwhile.

## Task log

### Task 1: Solution skeleton, standards and dev setup (done)

- **Commit:** `eaee326` "build: add solution skeleton, standards and dev setup".
- **Plan:** Steps 1–8 ticked.
- **Deviations from the plan, accepted at inspection:**
  - CA1707 is turned off for `tests/**` only, because test names use underscores.
  - A PascalCase naming rule applies to private constants.
  - `Setup-DevMachine.ps1` has two parameter sets, and it searches the Windows Kits folders for the
    newest version folder that actually contains `signtool.exe`.
  - The test file uses a file-scoped namespace.
  - The test projects set `OutputType` Exe, a global `using Xunit` and `IsTestProject=false` where
    needed.
- **Not accepted:** switching `dotnet test` to Microsoft.Testing.Platform in `global.json`. That
  change is undone under R20.
- **Interruptions:** the first attempt was cut off by a usage limit, and a second attempt finished the
  task.

### Task 2: CI on Windows and Linux (done)

- **Commits:**
  - `0483371` "build: run xUnit v3 through VSTest (xunit.v3.mtp-off)" (R20)
  - `912c797` "ci: build and test on Windows and Linux"
- **Plan:** Steps 1–3 ticked.
- **CI:** [run 45919213485](https://github.com/cwgilgalad/HiveMind/actions/runs/45919213485).
  `linux-tests`, `windows` and `windows-arm64-tests` were all green on the first push, 2 tests each.
- **SDK in CI:** setup-dotnet with `global-json-file` installed SDK 10.0.404 on all three runners.
  R13 still pins Roslyn to the floor SDK 10.0.100, because contributors may build with any SDK that
  `global.json` allows.
- **Test platform:** after R20, no `Microsoft.Testing.*` or `Microsoft.ApplicationInsights` package
  remains in any lock file, and `--logger trx` writes a TRX file.
- **Deviations from the plan, accepted at inspection:**
  - `DOTNET_CLI_TELEMETRY_OPTOUT` and `DOTNET_NOLOGO` are set at workflow level (R19).
  - Each checkout sets `persist-credentials: false`, because no job pushes.
  - CI is watched by run id (R12). The commit is made with a message file, then pushed.
  - The workflow is named `CI` and its steps are named. The upload artifact is called
    `windows-test-results`. Job ids are exactly `linux-tests`, `windows` and `windows-arm64-tests`,
    with no `name:` overrides, so branch protection can require them by those names.
  - Dependabot groups NuGet minor and patch updates with `patterns: ['*']` and
    `update-types: [minor, patch]`.
- **Noted, not changed:**
  - `linux-tests` runs `dotnet test` with an implicit restore and no `--locked-mode`, as the plan
    writes it. The two Windows jobs restore the whole solution in locked mode, so lock drift is still
    caught.
  - `dependabot.yml` takes effect only once it reaches `main`.
- **For the owner, later:** when branch protection on `main` is set up, require `linux-tests`,
  `windows` and `windows-arm64-tests`.
- **Interruptions:** the first attempt was cut off by a usage limit after it made R20's edits. The
  controller checked those edits, and a second attempt committed them and finished the task.

### Task 3: Banned-API enforcement, HM0001 and RS0030 (done)

- **Commit:** `b1c53af` "feat(security): ban token-borrowing, injection and dynamic-import APIs
  (HM0001, RS0030)".
- **Plan:** Steps 1–8 ticked.
- **CI:** [run 45921531376](https://github.com/cwgilgalad/HiveMind/actions/runs/45921531376).
  All three jobs were green. `linux-tests` ran all three test projects: 20 tests (2 Core, 10
  analyzer, 8 policy).
- **Packages:**
  - The Roslyn family is pinned at 5.0.0 (R13). The built analyzer references only
    `Microsoft.CodeAnalysis` 5.0.0.0. No build produced CS8032, CS9057 or AD0001.
  - `Microsoft.CodeAnalysis.BannedApiAnalyzers` is 5.6.0. Its analyzer DLLs reference Roslyn
    4.12.0.0, so they load on the floor SDK.
  - `Microsoft.CodeAnalysis.CSharp.Analyzer.Testing` is 1.1.4.
  - `System.Security.Cryptography.Pkcs` is pinned at 10.0.15 (R24).
  - `Microsoft.CodeAnalysis.Analyzers` 3.11.0 comes in transitively and isn't pinned. Release
    tracking (RS2008) uses `AnalyzerReleases.Shipped.md` and `AnalyzerReleases.Unshipped.md`.
- **Roslyn stays out of the product:**
  - `src/HiveMind.Core/packages.lock.json` holds only the BannedApiAnalyzers entry.
  - The Core build output has no `Microsoft.CodeAnalysis*.dll` and no `HiveMind.Analyzers.dll`.
- **Analyzers proven live:** a compile-only probe file in `HiveMind.Core` produced `error HM0001`
  and `error RS0030`. It was never executed and never committed.
- **Deviations from the plan, accepted at inspection:**
  - The analyzer also checks local functions, through an operation action plus a tenth test. C#
    accepts a `static extern` local function with `DllImport`, and symbol actions never see local
    functions.
  - Imports by ordinal get their own reason text.
  - The test files add `using` directives and file-scoped namespaces around the plan's class bodies,
    because the style rules require them.
  - The pull request template opens with a short "What this changes" section, above the plan's eight
    checklist items.
  - In the red step, the HM0001 release-tracking row was held back so that the first failure was
    the intended CS0246. It was restored before green.
  - The probe ran twice. The first run had a `RegistryKey` parameter only and produced HM0001
    alone (R23). The second run read a member, never executed, and produced both diagnostics.
    Neither file was ever staged.
- **Noted for later tasks:**
  - Task 7: the banned-list additions in R22.
  - Task 12: five packages declare a license URL instead of an SPDX expression, and the linked texts
    are all MIT. The license gate has to classify them:
    - `NETStandard.Library` 2.0.3 and `Microsoft.NETCore.Platforms` 1.1.0 are implicit SDK packages
      in the analyzer build. They're build-time only.
    - `Microsoft.VisualStudio.Validation` 15.0.82, `System.ComponentModel.Composition` 4.5.0 and
      `System.Security.Permissions` 4.5.0 are test-only.
  - The analyzer tests download `Microsoft.NETCore.App.Ref` 8.0 from nuget.org at test time. This
    worked locally and on all three CI jobs.

### Task 4: Key hierarchy (done)

- **Commit:** `cb01598` "feat(crypto): master key, store-key derivation and passphrase backup".
- **Plan:** Steps 1–5 ticked.
- **CI:** [run 45923422317](https://github.com/cwgilgalad/HiveMind/actions/runs/45923422317).
  All three jobs were green, with 38 tests each:
  - 20 Core: 18 new crypto tests and 2 build-info tests
  - 10 analyzer
  - 8 policy
- **Packages:** none were added and no lock file changed. Every primitive is built into .NET:
  AES-256-GCM with a 16-byte tag, HKDF-SHA256, PBKDF2-HMAC-SHA256 and `RandomNumberGenerator`.
- **Analyzers:**
  - HM0001, RS0030 and the CA53xx rules reported nothing on the new code, and nothing is suppressed.
  - One CA2000 warning in the green step was fixed by restructuring the code.
- **R25 applied:** the locked-file test also runs on Linux, with no skip. .NET's emulation of
  `FileShare.None` blocks the open there too.
- **Review Focus:**
  - Item 1 (a key that can't be unwrapped) is covered by four tests: corrupt file, unprotect
    failure, different protector, and locked file. Each one throws `MasterKeyUnavailableException`
    and leaves the file byte-identical.
  - Item 3 (awkward paths) is covered by two tests: Unicode with spaces, and a path longer than 300
    characters. Both pass on all three runners.
- **Deviations from the plan, accepted at inspection:**
  - The create path moves with `overwrite: false` (R25).
  - The six HKDF labels are written out as UTF-8 literals instead of being built from the enum
    names. The bytes are the same. Renaming a `StoreKind` member can't change a key, and an
    undefined store throws.
  - A tag mismatch in `Unwrap` is rethrown as a plain `CryptographicException`, with the original
    exception as the inner one. Every malformed-input case then throws the same type.
  - A failure while saving a new key also throws `MasterKeyUnavailableException`, so callers catch
    one type.
  - A protector id must be 1–255 ASCII characters, because the format stores a one-byte length. It
    is checked before any disk access.
  - A key file over 64 KiB is reported as damaged without being read.
  - `MasterKey` exposes its bytes only inside the assembly. Three buffers are zeroed after use: the
    `Unprotect` output, the `Unwrap` output inside `Import`, and the PBKDF2 wrap key.
- **Concerns raised by the agent, ruled on:** R26 (iteration cap), R27 (empty passphrase), R28
  (error-path tests) and R29 (stray temp file).
- **Checked inline:** `File.Exists` appears once, after a failed move. It decides only whether to
  load a key that another process has just created. If it wrongly returns false, the error
  propagates; no new key is written.

### Task 5: Record and stream encryption (done)

- **Commits:**
  - `f592bcc` "fix(crypto): cap PBKDF2 iterations, refuse empty passphrases, test error paths",
    which applies R26–R28
  - `13de484` "feat(crypto): AES-GCM record and chunked stream encryption"
- **Plan:** Task 5 Steps 1–5 ticked. The follow-up commit ticks nothing, as intended.
- **CI:** [run 46059147488](https://github.com/cwgilgalad/HiveMind/actions/runs/46059147488).
  All three jobs were green, with 81 tests each: 63 Core, 10 analyzer and 8 policy.
- **Packages:** none were added. Everything used is in `System.Security.Cryptography`.
- **Test-first evidence:**
  - Follow-up commit: with only the source changes stashed, three tests failed (the iteration cap
    and both empty-passphrase checks). The above-maximum `Unwrap` test passed on the old code, but
    only after running PBKDF2 at 10 million iterations, which is the stall R26 removes. A crafted
    backup now fails in about a millisecond.
  - Task 5: the cipher tests first failed to compile because the types didn't exist yet, as the
    plan expects.
- **Format choices the plan left open, as the controller ruled them in the dispatch:**
  - `Encrypt` marks a chunk final when a read returns fewer than chunk-size bytes, including zero.
  - `Decrypt` treats a full stored chunk as never final. A read shorter than one tag throws, so a
    stream cut at a chunk boundary is rejected.
  - Header problems throw `CryptographicException`: too short, wrong magic, unknown version, or a
    chunk size out of range. A chunk size that is still in range but was tampered with fails
    authentication, because every chunk's associated data includes the header.
  - Neither method closes, disposes or seeks the caller's streams.
  - `Decrypt` documents that any plaintext written before it throws is unauthenticated. Callers
    decrypt to a temporary destination, and Task 6 relies on this.
  - The stream key lives on the stack and is zeroed. Plaintext chunk buffers are zeroed.
- **Deviations from the plan, accepted at inspection:**
  - The agent added `Decrypt_MalformedHeader_Throws`, with five cases (cut short, wrong magic,
    version 2, chunk size 1,023, chunk size 16,777,217). The dispatch allowed extra tests for header
    checks that would otherwise go untested.
  - `Decrypt_TamperedHeaderChunkSize_Throws` changes the chunk size to 2,048, which is still in
    range, so it proves the header is authenticated rather than just range-checked.
  - Two of the plan's facts became theories under the plan's names: key lengths 16, 31 and 33, and
    sealed lengths for 0, 1 and 1,000 bytes. Key length 16 is included because `AesGcm` itself
    would accept a 16-byte key.
  - The race test's protector creates the other key from inside its first `Protect` call. The test
    checks that the outer call returns that key, a fresh load returns it too, and only
    `masterkey.bin` remains. It passes on Linux as well.
- **Concerns raised by the agent, ruled on:** R30 (allocation before authentication), R31 (one
  thread per `RecordCipher`) and R32 (two guards still untested).
- **Checked inline:**
  - Commit 1 makes no change to `MasterKeyStore.cs`, so no `File.Exists` was added to the load path.
  - Both commits use the repo's noreply identity.
  - The privacy grep is clean.

### Task 6: Audit journal (done)

- **Commits:**
  - `f78b1ec` "test(crypto): cover the store-key length and use-after-dispose guards", which
    applies R32
  - `1740b9e` "feat(audit): hash-chained, encrypted journal segment format"
- **Plan:** Task 6 Steps 1–5 ticked. The R32 commit ticks nothing, as intended.
- **CI:** [run 46061111974](https://github.com/cwgilgalad/HiveMind/actions/runs/46061111974).
  All three jobs were green, with 106 tests each: 88 Core, 10 analyzer and 8 policy. Both commits
  were pushed together, so CI ran once, on the second.
- **Packages:** R37.
- **Test-first evidence:**
  - The journal tests first failed to compile because the types didn't exist yet, as the plan
    expects. Then all 21 passed.
  - Mutation checks, all reverted: forcing the verifier's hash comparison to succeed made the
    flipped-body test fail; removing the stream cipher's store-key check made all three key-length
    cases fail.
  - `UseAfterDispose_Throws` still passes with `RecordCipher`'s own guard removed, because the
    disposed `AesGcm` throws `ObjectDisposedException` by itself. The guard stays as a clear,
    documented first check.
- **Format:** byte offsets were checked against a real file with a throwaway probe test that
  wasn't committed. Header: magic 0, version 4, segment id 6, previous-segment hash 22, created
  time 54, 62 bytes in all. Record, from its start: length 0, sequence 4, ticks 12, action 20,
  flags 22, SID length 23, SID 25, previous hash 25+n, body length 57+n, body 61+n, hash 61+n+m.
- **Deviations from the plan, accepted at inspection:**
  - The test key is a static get-only property instead of a static readonly field, because the
    repo's naming rule (an error) requires `_camelCase` for private fields. The brief's test code
    is otherwise unchanged.
  - `Header_ActionSidAndTimeReadableWithoutKey` also checks `ReadHeader`, which no other test covers.
  - The feature commit also stages the test project, its lock file and the plan's ticked
    checkboxes, which the plan's `git add` line leaves out.
  - Three extra verifier tests, within the dispatch's limit: unknown version, header-only segment,
    and an inconsistent record length.
  - Ticks outside the range a `DateTimeOffset` can hold count as malformed (`HashMismatch` for a
    record, `BadHeader` for the header), so a crafted file can't make the reader throw
    `ArgumentOutOfRangeException`.
  - The actor SID is encoded as strict UTF-8, so an unpaired surrogate throws (an
    `ArgumentException`) instead of being replaced. This keeps the SID round-tripping byte for byte
    into the associated data.
  - Records returned by `Append` carry their own copies of the hash arrays, so a caller can't
    corrupt the writer's chain.
  - `LastGoodHash` is an empty array when the header is bad, and its XML doc says so.
- **Concerns raised by the agent, ruled on:** R34 (Linux file sharing is advisory), R35 (unknown
  flag bits) and R36 (the faulted-writer path is untested).
- **Checked inline:**
  - The parser checks the length field, then the SID length, then the body length, each against
    its limit and the bytes left in the file, and allocates only once the record length equals the
    sum of checked fields.
  - `OpenForAppend` opens its handle before calling `Verify`, `Create` uses `CreateNew`, and
    `Append` validates everything before taking the lock and zeroes the JSON in `finally`.
  - Readers open with `FileShare.ReadWrite`.
  - Both commits use the repo's noreply identity, and the privacy grep is clean.

### Task 7: Windows interop library (paused after its first commit)

- **Commit:** `101eb9b` "build(analyzers): ban the managed library loader and LogonUserExEx", which
  applies R22 and R38. It adds five RS0030 entries (`NativeLibrary.Load` twice, `TryLoad` twice,
  `SetDllImportResolver`), with documentation IDs taken from the 10.0 reference pack, plus
  `LogonUserExEx` on HM0001, each with tests.
- **CI:** [run 46062358566](https://github.com/cwgilgalad/HiveMind/actions/runs/46062358566), all
  three jobs green, 113 tests.
- **Test-first evidence:** the five new policy rows and two new analyzer tests failed first, then
  passed.
- **Paused:** the interop library itself wasn't committed. CsWin32's metadata packages fell outside
  the allowed licenses, so the agent stopped, as its dispatch required. The owner decided R41, and
  the task resumes from here.

### Task 16: Open-source governance (done)

- **Commit:** `52ceec1` "docs: contributing, security and code-signing policies; DCO check for forks"
- **Plan:** Task 16 Steps 1–5 ticked.
- **CI:** [run 46063336697](https://github.com/cwgilgalad/HiveMind/actions/runs/46063336697).
  linux-tests, windows and windows-arm64-tests are green, with 119 tests each (88 Core, 12
  analyzer, 19 policy). The `dco` job was skipped, as it should be on a push.
- **Test-first evidence:** all six governance test cases failed first (missing file, missing links),
  then passed.
- **DCO job:**
  - Runs only for pull requests from forks, on `pull_request` and never `pull_request_target`.
  - Read-only permissions, no secrets, the same pinned checkout without persisted credentials.
  - Pull request data reaches the shell only through environment variables, and only short SHAs
    are printed.
  - Merge commits are skipped. A bad commit range fails the step.
  - The script was tested locally in a scratch repository: unsigned commits fail, signed commits
    with an unsigned sync merge pass, and an unknown base fails.
- **Deviations from the plan, accepted at inspection:**
  - The pull request template already existed from Task 3. It was extended with clean-room,
    zero-warning and no-telemetry items instead of being created.
  - The README's stale "prerequisites arrive in Phase 0" paragraph became the link to the
    development guide, and a short Contributing section holds the other links.
  - `SECURITY.md` names a fallback for when private reporting isn't available: a public issue that
    asks only for a private channel. It has no email address.
  - `CODE_SIGNING_POLICY.md` says plainly that SignPath hasn't approved the project and nothing is
    signed yet.
- **Concerns raised by the agent, ruled on:** R42 (the code of conduct).
- **Owner actions this task depends on:** private vulnerability reporting must be turned on for
  `SECURITY.md`'s main route to work.
- **Checked inline:** the workflow diff, the security policy text, the signing-policy wording, the
  commit identity and the privacy grep.

### Task 7: Windows interop library (done)

- **Commits:** `101eb9b` (see the paused entry above) and `1943fc5` "feat(interop): DLL search
  hardening and DPAPI key protector"
- **Plan:** Task 7 Steps ticked in `1943fc5`.
- **CI:** [run 46191031743](https://github.com/cwgilgalad/HiveMind/actions/runs/46191031743).
  All three jobs are green. Both Windows jobs ran 127 tests (8 interop, 88 Core, 12 analyzer, 19
  policy); linux-tests ran 119, without the Windows-only interop tests.
- **Packages:** CsWin32 0.3.371 (MIT, build-time only) and ProtectedData 10.0.15 (MIT). CsWin32
  brings in `Microsoft.Windows.SDK.Win32Metadata` 71.0.45-preview,
  `Microsoft.Windows.WDK.Win32Metadata` 0.13.25-experimental and `Microsoft.Windows.SDK.Win32Docs`
  0.1.42-alpha, all under the Windows SDK license (R41). They appear only in the interop project's
  lock file. Central transitive pinning also raised the analyzer tests' transitive ProtectedData
  from 9.0.6 to 10.0.15.
- **Test-first evidence:**
  - The interop tests first failed to compile because the types didn't exist, then all 8 passed.
  - A control process without the hardening loaded the planted DLL from the current directory, so
    the hardening test proves something.
  - Listing a banned API in `NativeMethods.txt` made HM0001 fail the build inside the generated
    code, which shows the analyzer covers CsWin32 output. The probe was reverted.
- **R41 check:** the interop build output holds only HiveMind's own assemblies, PDBs, XML doc files
  and `deps.json`. There is no `.winmd`, no docs file and no DLL from the three packages. After the
  R45 fix, neither the XML doc file nor the PDB's embedded sources contain SDK documentation text.
- **Deviations from the plan, accepted at inspection:**
  - The `ProjectionDocs` removal (R45).
  - CA1711 is suppressed on the test class `ProcessWideCollection` only, with a justification,
    because the brief names that class. Nothing in `src/` is relaxed.
  - The test project gets a `Properties/AssemblyInfo.cs` for its platform attribute, and
    `AllowUnsafeBlocks` for the brief's `LoadLibraryW` declaration.
  - One extra test: an unknown DPAPI scope throws `ArgumentOutOfRangeException`.
  - `NativeMethods.json` holds only the schema and `"public": false`. The brief gives it no content.
- **Concerns raised by the agent, ruled on:** R45. The three override entries were already in R41.
- **Checked inline:** `src/` has no hand-written imports. `ProcessHardening` uses the R39 flags.
  `DpapiKeyProtector` matches the brief's IDs and entropy and rejects other scopes. CsWin32 is
  referenced with `PrivateAssets="all"`. The commit uses the noreply identity.

### Code of conduct (between tasks)

- **Commit:** `ad6f91e` "docs: add the Contributor Covenant 2.1 code of conduct" (R43). README and
  `CONTRIBUTING.md` link to it, and the governance test checks the README link. The new case failed
  first, then all 20 policy tests passed.

### Task 8: App-hive test kit (done)

- **Commits:**
  - `4a655aa` "build: keep CsWin32 docs out of every project's output" (R45)
  - `a93fb11` "test: throwaway app-hive fixtures for integration tests"
- **Plan:** Task 8 Steps ticked in `a93fb11`.
- **CI:** [run 46193002091](https://github.com/cwgilgalad/HiveMind/actions/runs/46193002091). All
  three jobs are green. Both Windows jobs ran 134 tests: 14 interop (none skipped, the six
  `TempHive` tests among them), 88 Core, 20 policy and 12 analyzer. This is also the first CI run of
  the code-of-conduct test.
- **R45 evidence:** with the root `Directory.Build.targets` disabled, `HiveMind.Interop.xml` was
  4785 bytes and held SDK documentation text. With it enabled, the file was 2445 bytes and held
  none.
- **R41 check:** the test kit's build output holds only its own DLL, PDB, XML doc file and
  `deps.json`. No build output anywhere holds a `.winmd`, a docs file or a file from the CsWin32
  metadata packages.
- **Test-first evidence:**
  - The tests first failed to compile because the `HiveMind.TestKit` namespace didn't exist. Then
    all five passed.
  - The long-path test then failed with a `Win32Exception` on a 386-character path. After the R50
    fix, all six passed, and no hive folders were left behind.
- **Deviations from the plan, accepted at inspection:**
  - The round-trip test disposes its subkey (R49).
  - The sixth test and the long-path fix (R50).
  - `RegOpenKeyEx` is in `NativeMethods.txt`, because R47 needs it.
  - `NativeMethods.json` (internal generated code) and an assembly-level `SupportedOSPlatform`
    attribute, because CA1416 is an error.
  - `FixtureShape` sits in `HiveFixtureBuilder.cs`.
  - The hive folder is named `HiveMind-Hive-{guid}` and the hive file is `hive.dat`.
  - The handle list is guarded by a lock.
  - No analyzer rule was relaxed.
- **Checked inline:**
  - The fixture layout matches R9: group and leaf names, values numbered from `v0` again in each
    key, the type cycle on a global counter, and the `tls` token on every 97th value, always as
    REG_SZ.
  - Random payloads are hex, so they can never spell the token. The fingerprint doesn't depend on
    the seed.
  - `OpenRoot` uses `RegOpenKeyExW` (R47). `Dispose` closes every tracked handle and never throws
    (R48).
  - Tests touch only app hives loaded with `REG_PROCESS_APPKEY`. Nothing opens a predefined key.
  - Both commits use the noreply identity.

### Task 9: Empty WinUI shell and elevated broker (done)

- **Commits:**
  - `596f2d6` "feat: empty WinUI shell and elevated broker skeleton with hardening"
  - `254e938` and `682627d`: temporary CI diagnostics. The second traced the shell's DLL loads
    under a debugger, with the hardening and without it.
  - `b1a33ec` "fix: load the resource component before XAML so the hardened shell starts on
    Windows 11 24H1+" (R51)
  - `f387f9f` "ci: remove the temporary shell start diagnostics". At this commit `ci.yml` is
    identical to the one in `596f2d6`.
- **Plan:** Task 9 Steps ticked in the task's commits.
- **CI:**
  - The first three runs failed (46197886596, 46198537398 and 46199717224). The hardened shell
    failed fast at start on the build 26100 runner (R51).
  - [Run 46201931712](https://github.com/cwgilgalad/HiveMind/actions/runs/46201931712) on
    `f387f9f` is green on all three jobs. Both Windows jobs ran 138 filtered tests: 88 Core, 24
    policy (4 new), 14 interop and 12 analyzer.
  - The windows job published win-x64 and win-arm64 and passed both UI smoke tests: the hardened
    shell, and the elevated broker's `--self-test`.
- **R39 evidence:** the published shell starts with the hardening on two builds:
  - 22631, on the laptop, through the shell smoke test
  - 26100, on CI, through both smoke tests

  The broker was never started on the laptop (R5).
- **Test-first evidence:**
  - The manifest policy tests first failed with `DirectoryNotFoundException`, because the project
    folders didn't exist yet. The brief predicted `FileNotFoundException`.
  - The UI smoke test failed on CI with the shell's exit code `0xC000027B` until `b1a33ec`.
- **Deviations from the plan, accepted at inspection:**
  - The Windows App SDK comes in as the WinUI component package, not the metapackage (R54).
  - `EnableMsixTooling` is on, because without it the publish leaves out `HiveMind.pri` and the
    compiled XAML. No MSIX is made.
  - Both project files treat `Platform` as a local property and let it follow the runtime
    identifier. A plain `dotnet build HiveMind.slnx` builds x64.
  - The broker carries an assembly-level `SupportedOSPlatform("windows10.0.17763")`, because
    CA1416 is an error.
  - The DLL redirection targets and their build guard (R53), plus the resource preload (R51).
  - The publish script does a locked restore of each project, then `dotnet publish --no-restore`.
    CI therefore can't rewrite a lock file.
  - The UI tests attach FlaUI by process id and report an early exit code. A shared
    `PublishFolder` class reads `HIVEMIND_PUBLISH_DIR`.
  - The task has five commits instead of one.
  - The CI timeout stays at 30 minutes.
- **Checked inline:**
  - `ProcessHardening.Apply()` is the first statement of both `Main` methods. The shell exits 3
    and the broker returns `HardeningFailed` when it fails.
  - The broker returns `Ok` only for exactly `--self-test`.
  - The shell's manifest asks for `asInvoker` with PerMonitorV2. The broker's asks for
    `requireAdministrator` with `uiAccess="false"`.
  - The window title is `BuildInfo.ProductName` ("HiveMind"). The title bar shows the
    informational version, with Mica and `ExtendsContentIntoTitleBar`.
  - No trimming or AOT. The UI tests don't reference the app or broker projects.
  - No HM0001 or RS0030 hit, and no analyzer rule was relaxed.
  - Every commit uses the noreply identity.
- **Fixed at inspection:** two code comments now say which Windows build the SDK's "24H1" means.
- **For later tasks:**
  - Task 17 takes R52 (the module initializer, and the inherited variables).
  - Task 12 takes R54's package list.
  - Phase 1 features take R51's UI-test rule.

### Task 10: Dev signing and release catalog (done)

- **Commits:**
  - `c4909e5` "build: dev-certificate signing and signed release catalog"
  - `6fd044b` "ci: count the files each signtool verify checks". Without `/v`, signtool prints no
    totals, so the first green run printed empty count lines and passed on exit codes alone. Each
    verify now counts the files signtool reports as verified, and fails unless every file it was
    given is among them.
- **Plan:** Task 10 Steps ticked in `c4909e5`. Step 3 was ticked before CI ran, and both runs
  then passed.
- **CI:** runs 46212899087 (`c4909e5`) and
  [46213516511](https://github.com/cwgilgalad/HiveMind/actions/runs/46213516511) (`6fd044b`) are
  green on every job. For each publish folder:
  - the 6 first-party files are signed
  - all 6 pass `signtool verify /pa`, and all 6 pass `/pa /c HiveMind.cat`
  - all 465 files pass `/pa /c HiveMind.cat`, in 5 batches
  - `HiveMind.cat` is `Valid` and signed by the expected certificate, with 930 entries (R56)

  The UI smoke tests passed against the signed x64 build. The signing steps take about 13 seconds
  in all.
- **Test-first evidence:** the plan has no unit tests for this task, so the CI checks are the
  test. Before the push, the agent checked locally that the scripts fail cleanly, without signing
  anything, for:
  - an unknown thumbprint, with and without the SDK
  - a malformed thumbprint
  - a missing folder
  - a folder with no first-party files

  `Setup-DevMachine -CheckOnly` reported FAIL with exit 1 when no SDK was found. The verify helper
  failed when given one unsigned file. Build: 0 warnings. Tests: 138 passed locally.
- **R5:** no certificate was created or imported on the laptop, and nothing was signed there. The
  agent ran these locally:
  - the parse checks, under Windows PowerShell 5.1 and PowerShell 7
  - `Find-WindowsSdkTool`
  - `Setup-DevMachine -CheckOnly`
  - `New-ReleaseCatalog`, on copies of the publish folder in a temp folder (unsigned catalogs)
- **Deviations from the plan, accepted at inspection:** see R55.
- **Checked inline:**
  - The four scripts follow their contracts. Each writes only its contract value to the pipeline,
    and the CI steps assert this.
  - The scripts are ASCII-only, start with `#Requires -Version 5.1`, and check `$LASTEXITCODE`
    after every native call.
  - New-ReleaseCatalog writes its CDF outside the folder, without a byte order mark, because
    makecat rejects one. Each file's label is its relative path. It deletes a partial catalog when
    makecat fails.
  - Setup-DevMachine now uses `Find-WindowsSdkTool.ps1`.
  - No PFX is exported, and nothing signed is uploaded.
  - The `windows-arm64-tests`, `linux-tests` and `dco` jobs are untouched, and so are the UI tests,
    the broker and `src/`.
  - Every commit uses the noreply identity.
- **For later tasks:**
  - Task 11 takes R56 (look files up by SHA-256 only) and R57 (check the folder after the smoke
    tests).
  - Task 13 reuses this chain for its dry run.
  - The wrap-up carries R58's owner check.

### Task 11: Peer verification (done)

- **Commit:** `1b5e39c` "feat(security): verify peers by folder, signature, publisher and signed
  catalog". It also ticks the six Task 11 steps in the plan. CI passed on the first push, so there
  were no fix commits.
- **CI:** [46216505651](https://github.com/cwgilgalad/HiveMind/actions/runs/46216505651) is green
  on every job. `dco` was skipped because there is no PR.
  - `windows`: 150 passed, 0 skipped (Core 88, Policy 24, Interop 24, Analyzers 12, UI 2). "Check
    the trust tests ran" listed all 10 PeerVerifier tests as passed, the 7 fixture tests among
    them.
  - The fixture script's 9 signtool checks all behaved as expected.
  - The PowerShell 7 dev-certificate step reused the fixture script's certificate A. Its asserts
    and the 5.1 reuse check passed unchanged.
  - R57's check passed: after the UI smoke tests, all 554 entries in the signed x64 folder matched
    the baseline, and 465 of 465 files still verified against `HiveMind.cat`.
  - `windows-arm64-tests`: Interop 17 passed, 7 skipped (the fixture tests, R60).
- **Test-first evidence (R8):** the red step was local. The test file didn't compile against the
  missing types: CS0234 for the `HiveMind.Interop.Trust` namespace, and CS0246 for
  `PeerTrustPolicy` and `PeerTrustFailure`. No red commit was pushed. Locally, Release gave 141
  passed and 9 skipped (7 fixture, 2 UI), Debug gave 3 passed and 7 skipped, and
  `ForInstallDirectory` passed in both configurations. Build: 0 warnings.
- **R5:** no certificate was created or imported locally, nothing was signed, and
  `New-TrustFixtures.ps1` never ran there. For a local smoke test, the agent ran a scratch console
  outside the repo, read-only, against Microsoft-signed system files and a package catalog from
  `CatRoot`. All 14 cases matched. A running executable opened fine. A file another handle held
  open for write failed closed, with error 32.
- **Deviations from the brief, accepted at inspection:** see R59.
- **Checked inline:**
  - The checks run in the brief's order, the first failure wins, and each failure maps to the
    brief's value.
  - The peer is opened once, for reading, sharing read access only. That one handle resolves its
    path, verifies its signature, computes its hash and serves as the catalog member. The catalog
    is opened the same way and stays open from step 4 through step 5.
  - Every `WTD_STATEACTION_VERIFY` is followed by `WTD_STATEACTION_CLOSE` in a `finally` block,
    even when VERIFY failed. The SHA-256 catalog context is released in a `finally` block.
  - The membership check uses `CryptCATAdminAcquireContext2` with SHA-256,
    `CryptCATAdminCalcHashFromFileHandle2`, the uppercase hex tag and `hCatAdmin`. There is no
    SHA-1 path (R56).
  - `Verify` throws only for null or empty arguments. Every I/O or Win32 failure becomes a result
    whose `Detail` names the error.
  - The tests are the brief's eight as written, plus two that need no fixtures.
  - `New-TrustFixtures.ps1`:
    - It is ASCII-only, building the U-umlaut from `[char]0x00DC`.
    - It checks `$LASTEXITCODE` after every native call.
    - It refuses an output folder that isn't empty.
    - It deletes its temp stage folder in `finally`.
    - It writes only the root folder to the pipeline.
  - TrustProbe sets `RuntimeIdentifiers` to win-x64 and has a committed lock file (R6). It isn't
    a test project, and `Publish-HiveMind.ps1` publishes only the broker and the app.
  - The `windows-arm64-tests`, `linux-tests` and `dco` jobs are untouched. The commit uses the
    noreply identity.
- **For later tasks:**
  - Task 17 takes R61's five items and R59's no-network flag.
  - Task 13 adds R59's SignPath chain check to the release checklist.
  - Whatever calls `Verify` later decides the retry policy (R61).

### Task 14: Benchmark harness and budget baseline (done)

- **Commits**, in R16's order:
  - `217dd44` "perf: registry enumeration benchmarks and budget baseline". It holds the project,
    the CI steps, the solution and package changes, and the baseline doc with the CI row pending.
    It ticks Steps 1, 2, 3 and 5.
  - `c55ccd7` "docs: record the CI benchmark baseline". It copies the CI numbers into the table and
    ticks Step 4. The "Owner laptop" row stays empty.
- **CI:**
  - [46219328553](https://github.com/cwgilgalad/HiveMind/actions/runs/46219328553) (`217dd44`)
    is green on every job. `dco` was skipped because there is no PR.
    - "Benchmark self-check": keys 10100 (expected 10100), values 30000 (expected 30000),
      inaccessible 0, first match 7.5 ms, PASS.
    - "Budget check (informational)": 555,387 keys, 964,193 values, 751 inaccessible, full scan
      29.038 s, first result 46.1 ms, FAIL (R65). The report was uploaded as
      `windows-budget-report`.
  - [46219907546](https://github.com/cwgilgalad/HiveMind/actions/runs/46219907546) (`c55ccd7`)
    is green on every job.
- **Test-first evidence:** against a stub walker, `self-check` printed keys 0 and values 0 and
  exited 1 with "self-check FAIL". With the real walker it passed locally, then in CI. The dry
  switcher run built the generated project, ran both cases and finished in about 32 s, and its
  `BenchmarkDotNet.Artifacts` folder was deleted (R62). `budget` ran once locally as a read-only
  smoke test, printed FAIL and exited 0. Its numbers are in no tracked file (R16).
- **Interruptions:** a usage limit cut the agent off after both commits were pushed and both CI runs
  were green, but before it wrote its report. The controller inspected the work inline from the
  diffs, the CI logs and the agent's transcript instead of running the task again.
- **Licences:** all MIT, apart from three Windows SDK metadata packages already known from CsWin32
  (R41). Native binaries come with TraceEvent and Capstone, all dev-only (R66).
- **Deviations from the brief, accepted at inspection:** R62, R63 and R64.
- **Checked inline:**
  - The walker uses CsWin32 through `NativeMethods.txt` and never `RegistryKey`. The benchmarks
    contain no `RegCreate*`, `RegSet*`, `RegDelete*`, `RegSave*`, `RegLoad*`, `RegRestore*`,
    `RegFlush*` or privilege call. Only the fixture side writes, through TestKit, to a throwaway
    app hive.
  - Every subkey opens with `KEY_READ` and `REG_OPTION_OPEN_LINK`. A failed open disposes its
    handle. Each key is pushed onto the stack before its values are read, so it is closed on every
    path, cancellation included. The root is never closed by the walk.
  - With no match token, `RegEnumValueW` gets null type and data pointers and the data buffer is
    empty, so no value data is read. With a token, only `REG_SZ` data is searched. The data is
    decoded from an even byte count and trailing nulls are trimmed. Matching is
    `OrdinalIgnoreCase`.
  - `budget` starts one stopwatch before the first open, skips `SAM` and `SECURITY`, adds one key
    per opened top-level key, and takes the first result as the earliest walk start plus that
    walk's first match. A run with no match can't pass. The JSON field names are the brief's, and
    the command exits 0 either way.
  - `self-check` also requires inaccessible 0 and a first match, as the controller notes allowed.
  - The project is `IsTestProject` false and `IsPackable` false, references CsWin32 with
    `PrivateAssets="all"` (R41), and has a committed lock file (R6). Its platform attribute copies
    TestKit and Interop, so CA1416 needs no `NoWarn`.
  - The `windows-arm64-tests`, `linux-tests` and `dco` jobs are untouched. The arm64 job builds
    the project and runs none of it.
  - The baseline doc describes the runner by image, OS version and processor count, never by
    machine name. Every added line is ASCII. Both commits use the noreply identity.
- **For later tasks:**
  - Task 12 takes R66: which lock files and binaries are dev-only.
  - Phase 1 owns the 20-second scan budget (R65).
  - The owner fills in the laptop row with
    `dotnet run -c Release --project benchmarks/HiveMind.Benchmarks -- budget`.

### Task 17: STRIDE threat model (done)

- **Commit:** `3b618cb` "docs(security): STRIDE threat model". It adds
  `docs/security/threat-model.md` and `ThreatModelPolicyTests`, and ticks the plan's Task 17
  steps.
- **CI:** [46278898746](https://github.com/cwgilgalad/HiveMind/actions/runs/46278898746) is green
  on every job. `dco` was skipped because there is no PR. The decisions commit before it, `7d0a37f`,
  was also green on every job.
- **Test-first evidence:** the brief's 7 cases failed first with `DirectoryNotFoundException`,
  because `docs/security/` didn't exist yet. The stricter 32 failed the same way, then all 32
  passed. The first green attempt caught an example step name in the preamble that wasn't a real
  CI step, and the preamble was reworded.
- **Local run:** 173 passed and 9 skipped. The skips are the 7 trust-fixture tests that need dev
  certificates in a store, which R5 keeps in CI, and the 2 publish-folder UI tests.
- **Deviations from the brief, accepted at inspection:** R67.
- **Checked inline:**
  - All 13 elements have the six STRIDE rows. The only N/A row, E5 R, gives its reason.
  - R61's five items are all there. Item 2, verify-then-launch, is OR1 with a detailed answer:
    accept the gap for Program Files and MSIX after a resolved-path ACL and reparse-point check,
    and never elevate from a user-writable folder.
  - The eight abuse cases name their attacker, what stops them, and who owns the residual risk.
  - Thirty open risks, each with a source and an owner. OR13 carries R36's missing faulted-writer
    test to Phase 1. OR14 carries R59's clean-machine check to Task 13. OR30 is R44's OWNER-TODO
    rule.
  - The two data-flow diagrams are ASCII and mark trust boundaries TB1 to TB8.
  - The test and CI step names are checked by the test itself. Facts spot-checked: exit code 3 for
    a hardening failure, the 600,000-iteration minimum, and the CI workflow's permissions.
  - The document is public and holds no working exploit, names, user paths or machine names.
    Both files are ASCII. The commit uses the noreply identity.
- **The agent's concerns, ruled on:** R68 (Dependabot) and R69 (CodeQL, portable-mode elevation,
  environment settings reaching the broker).
- **Changed at inspection:** OR27's plan now points at R68.
- **For later tasks:**
  - Tasks 12, 13 and 15 change their own rows to `0 (built)` and name their real CI steps (R67).
  - Task 12 settles OR29 (R70).
  - Task 13 puts OR14's clean-machine check on the release checklist.
  - The wrap-up confirms that no `later in Phase 0` marker is left.

### Task 18: UX mockups and usability test plan (done)

- **Commit:** `c51c69b` "design: clickable mockups and usability test plan".
  - It adds `design/mockups/`: three pages, a shared `styles.css` and `app.js`, `screenshot.cjs`,
    a README with the Menus table, and ten screenshots.
  - It adds `docs/ux/usability-test-plan.md`.
  - It ticks the plan's Task 18 steps.
- **CI:** [46539915828](https://github.com/cwgilgalad/HiveMind/actions/runs/46539915828) is green
  on every job. `dco` was skipped because there is no PR.
- **Test-first evidence:**
  - `screenshot.cjs` failed first on a copy with no pages (`ERR_FILE_NOT_FOUND`).
  - It failed again on a copy with an injected console error, with ten failures.
  - It then passed on the final pages.
  - A temporary keyboard and interaction smoke test with 38 checks, not committed, found two bugs.
    Both were fixed before the commit:
    - A stale "dismissed" flag stopped a later tooltip from showing, so Escape fell through to
      Back.
    - History > Revert showed two toasts.
- **Measurements (R72):**
  - The mockup files total 117,679 bytes without the screenshots, against a 150 KB budget.
  - The ten PNGs total 1,173,814 bytes.
  - The slowest page load across the ten shots was 198 ms, against a 1000 ms budget.
  - Playwright 1.65.1 ran from a temporary folder only (R15). Nothing from npm is in the
    repository.
- **Local run:** 173 passed and 9 skipped, the same skips as Task 17.
- **Deviations from the brief, accepted at inspection:**
  - There are ten screenshots, not six, because the menu and tooltip shots were added for R71.
  - The tooltip shot shows two tips at once, because the script copies the first into a static
    element hidden from screen readers. The page itself shows one tip at a time, and the README
    says so.
  - The search shots show the starting counts, because streaming starts 2.5 s after the page
    loads.
  - The dark theme's `--border-strong` and `--tip-border` moved to `#7a7a7a`, to reach 3:1
    non-text contrast.
  - Features from later phases appear without phase labels, as R71 says. The README's Menus table
    gives each item's phase.
  - The spec's sample text is kept verbatim, including the "in: HKLM\SYSTEM" chip shown next to
    "scanning HKU...". Phase 1 settles the wording when it builds those screens.
- **Checked inline:**
  - **Screenshots.** The menu, tooltip and pending-changes screenshots were read:
    - The menu bar sits under the title bar, and Edit > New opens a submenu with Key and the six
      value types.
    - The Back button's tooltip shows "Back (Alt+Left)" on keyboard focus.
    - The ghost-row tooltip explains where the setting comes from and that one click stages it.
    - Risk is shown as an icon plus text.
    - "Apply (admin)" carries the shield.
  - **Menus table.** It has about 120 rows covering all seven menus. Every shortcut in the spec's
    6.8 table appears in it, and regedit's commands are in regedit's menus.
  - **Sample data** is generic: CONTOSO, WS-0142, APP-0007, CHG-1042.
  - **Hygiene.** Only the mockups, the test plan and the plan's checkboxes changed. No personal
    data appears. The commit uses the noreply identity.
- **Changed at inspection:** spec 6.2 gains the menu bar and tooltip rules (R71), and its
  wireframe gains the menu row.
- **For the owner:**
  - Review the mockups by opening `design/mockups/index.html`.
  - Run 3 to 5 sessions with `docs/ux/usability-test-plan.md`.
  - Write `docs/ux/usability-results.md`. Spec 6.9 asks for it before Phase 1 UI work.

### Task 19: Performance pass against spec 12.1 (done)

Task 19 was added by ruling R72 and isn't in the plan, so the plan has no checkboxes for it.

- **Commits:**

  | Commit | Subject |
  |---|---|
  | `f93dc89` | perf(benchmarks): share registry subtrees across walk workers |
  | `e967b5e` | perf(benchmarks): cheaper per-key reads |
  | `f73b08c` | ci: cold-start, memory and wide-key measurements |
  | `4ce1ce4` | build: ReadyToRun for the broker |
  | `63b1c90` | docs(benchmarks): Task 19 measurements |
  | `74a334c` | docs(benchmarks): add the docs commit's CI run |

- **CI:** all six runs are green. The last is
  [46593908445](https://github.com/cwgilgalad/HiveMind/actions/runs/46593908445). `dco` was
  skipped because there is no PR.
- **Full scan (the main target):**

  | | CI run | Full scan | First result | Budget |
  |---|---|---|---|---|
  | Before | 46219328553 | 29.038 s | 46.1 ms | FAIL |
  | After | 46591538612 | 18.534 s | 39.1 ms | PASS |

  - Every Task 19 run is within the 20 s budget, on CI's 4-processor runner.
  - Runs of the same walker ranged from 10.9 s to 18.5 s, and two came within 2 s of the budget.
  - The spec's machine has 8 cores, so the owner's laptop row is the real test.
- **What changed in the walker:**
  - **One shared walk.** One shared pile, with a worker per processor. A worker hands the
    next subkeys of the shallowest key on its stack to waiting workers. Most of the speed-up came
    from this change.
  - **Cheaper reads.** Keys open with `KEY_QUERY_VALUE | KEY_ENUMERATE_SUB_KEYS` instead of
    `KEY_READ`. One `RegQueryInfoKeyW` per key, `SearchValues`, and raw handles opened straight
    from the name buffer.
  - **Peak open keys:** 33 to 37 on the live CI scans.
- **The same answers:**
  - The `self-check` command proves exact counts on the 10,000-key fixture and on a new wide
    fixture (one key with 10,000 subkeys). It covers `Walk`, `WalkParallel(1)` and
    `WalkParallel(4)`.
  - A cancelled 4-worker walk leaves the process handle count unchanged.
  - Test-first evidence:
    - The self-check failed against a stub that threw `NotImplementedException`.
    - It also failed with one `RegCloseKey` skipped, a handle-leak mutation.
    - It passed three times in a row on the final code.
- **New measurements, all informational:**
  - **Expand 10,000 subkeys:** the first 100 names took 0.2 ms and all names about 18 ms, against
    150 ms and 500 ms.
  - **Cold start:** medians of 178 to 232 ms, against 1.5 s. These are warm starts, because CI's UI
    smoke tests launch the app just before.
  - **Working set:** about 88 MB, against 300 MB, for an empty window.
  - **Publish sizes:** printed after publishing.
  - **Broker ReadyToRun:** `HiveMind.Broker.dll` grew from 5,120 to 20,480 bytes. Nothing measures
    its start yet, because the app doesn't start the broker.
- **Rules kept:**
  - The live registry was only read.
  - Neither the app nor the broker was started on the laptop.
  - Every tracked number names its CI run (R16).
  - No packages were added and no lock file changed.
  - `src/` changed only by the broker's `PublishReadyToRun` property.
  - The spec, the plan and the threat model are untouched.
- **Local run:** 173 passed and 9 skipped, the same skips as before.
- **Deviations, accepted at inspection:**
  - The doc's "after" row is CI run 46591538612, the last run that changed code. A doc can't hold
    the numbers of the run its own commit triggers. `74a334c` added the docs run as one more sample.
  - The `startup` command lives in `BudgetCheck.cs` and `Program.cs`, the brief's file list.
  - The brief named the app `HiveMind.App.exe`, but the published file is `HiveMind.exe`.
  - The startup report also gives the peak working set. The pass rule uses the working set sampled
    2 s after the window appears, as spec 12.1 asks.
- **Checked inline:**
  - **Work-sharing pool.** The lock guards only the pile. Every handed-over key is closed after a
    cancellation or a failure. A root is never closed. The roots' `SafeRegistryHandle`s are
    add-ref'd for the walk.
  - **Same work.** No key, value or `REG_SZ` search is skipped. A `RegQueryInfoKeyW` count of zero
    only skips a listing that would return nothing.
  - **CI.** The new steps are informational (`continue-on-error`), and the startup step runs before
    "Check the app left its folder alone", so that check covers it.
  - **Hygiene.** The privacy and non-ASCII greps came back clean. The commits use the noreply
    identity.
- **Changed at inspection:**
  - **The publish script.** `eng/Publish-HiveMind.ps1` no longer calls the broker's copies of the
    shared assemblies "plain". Both projects now publish ReadyToRun.
  - **The baseline doc.** It records a known limit. On the wide fixture, four workers are slower
    than one on every CI run (205.1 ms against 113.1 ms on CI run 46593908445). A worker opens a
    subkey before handing it over, and each of these subkeys is a leaf.
- **For Phase 1:**
  - The scanner starts from this walker. It should split a very wide key's listing between workers
    by index range.
  - The tree view has to show that expanding a key never blocks the UI, which Task 19 couldn't
    measure.
- **For the owner:** fill in the laptop rows in `docs/benchmarks/phase-0-baseline.md` (full scan,
  expand, cold start and memory). Measure the cold start after a reboot.

### Task 12: Licence gate, notices, forbidden-binary scan and SBOM (done)

- **Commit:** `af202ae` "build: license gate, third-party notices, forbidden-binary scan and SBOM".
  - It adds the gate tool, `tools/HiveMind.LicenseGate`, with its tests in
    `tests/HiveMind.LicenseGate.Tests`.
  - It adds `eng/licenses/` (`allowed.json`, `overrides.json` with R70's ten entries, and
    `forbidden-binaries.txt`) and `eng/Invoke-LicenseGate.ps1`, which CI calls and Task 13 can
    call again.
  - It pins CycloneDX 6.3.2 (Apache-2.0) as a local tool, with `rollForward` false.
  - CI gains three steps: "License gate, notices and SBOM", "Upload the third-party notices" and
    "Upload the SBOMs". `linux-tests` runs the gate's tests.
- **CI:** [46598690086](https://github.com/cwgilgalad/HiveMind/actions/runs/46598690086) is green
  on every job. `dco` was skipped because there is no PR. The gate step exited 0, and the notices
  artifact lists the ten overrides with their licences.
- **What the gate found on CI:**
  - The four shipped projects restore 13 packages. Three pass on their SPDX expression
    (BannedApiAnalyzers, CsWin32 and ProtectedData, all MIT), and the ten R70 overrides cover the
    rest. No other package was flagged, so no new override was needed.
  - Each publish folder holds 221 native files. 172 of them are resource-only `.mui` files, 86
    locales times two. WebView2's are `WebView2Loader.dll` and `Microsoft.Web.WebView2.Core.dll`.
  - The forbidden-binary scan found none of the four names.
  - None of the 306 files in the five SDK-licence packages is in either publish folder. The check
    compares SHA-256 hashes, so it catches a renamed copy (R41).
  - The App SBOM lists 11 components and the broker's lists 4.
- **Test-first evidence:**
  - The gate's tests failed to build without the tool (CS5001), and the policy tests failed
    without `eng/licenses`.
  - They then passed, 23 and 5.
  - The build-only check went red the same way (CS0117 and CS0246), then green at 29.
- **Local run:** 207 passed and 9 skipped. The skips are the CI-only trust and UI tests, as
  before.
- **Deviations, accepted at inspection:**
  - **A script instead of inline steps.** CI calls `eng/Invoke-LicenseGate.ps1`, as note 3 allowed,
    so Task 13 reuses it. It takes the two publish folders as one comma-separated argument, since
    `pwsh -File` passes each argument as a string.
  - **A stronger build-only check.** `check-artifacts` gained `--overrides`,
    `--build-only-license` and `--packages-root`. Together they match every build-only package
    file against each publish folder by hash, whatever the files are called.
  - **More tests than the brief named:**
    - an override for another version doesn't apply;
    - a forbidden binary makes `check-artifacts` return 1;
    - three tests cover the package-file matching, and three the build-only options.
  - **A field name.** `SpdxExpressionTests` names its field `_allowed` to meet IDE1006.
  - **A longer notices file.** The notices gain an intro paragraph and a Notes section with each
    override's justification.
  - **The forbidden list's reader.** It skips blank lines and `#` comments.
  - **The threat model.** It also cites two `ProgramTests` next to the CI step.
- **Checked inline:**
  - **The SPDX evaluator.** `OR`, `AND`, parentheses and `WITH` follow SPDX. A malformed expression
    never passes, even after a passing branch.
  - **Overrides.** An override applies only to its exact ID and version. A build-only override
    with a `*` version is refused.
  - **The nuspec reader.** It prohibits DTDs.
  - **The scan fails closed.** A file that starts with `MZ` but doesn't parse is listed as native,
    and a missing package folder fails the check rather than passing it.
  - **Scope.** Only `src/` App, Broker, Core and Interop are checked (R66). Nothing from `tools/`
    ships.
  - **CI.** The new steps run after "Publish sizes" and before the signing steps, and no existing
    step was renamed. The upload actions are pinned to the same SHA as the rest of `ci.yml`.
  - **Threat model.** Its T and R rows for the build, its R row for distribution, AC6 and OR29 now
    match what was built. The Task 13 and Task 15 markers are untouched.
  - **Hygiene.** The privacy and non-ASCII greps came back clean. The commit uses the noreply
    identity.
- **Changed at inspection:**
  - **Two policy tests.** `LicenseFilesPolicyTests` now pins the ten approved override IDs and
    requires an exact version on each, so adding or loosening an override changes a test as well
    as the file. Both failed on a copy with a `*` version and an unknown ID, and passed on the real
    file.
  - **R70's wording.** It now names the two WebView2 native files and the generated projection,
    where it first said one file.
  - **R76 and OR31.** The CI notices lack the full licence texts and the .NET runtime pack, which
    a binary release needs. That work waits for the release.
- **Open, not blocking Phase 0:**
  - **The SBOMs' licence fields come from the nuspecs.** WebView2 and the four Windows App SDK
    packages show no licence, and `SDK.BuildTools` shows "Unknown - See URL".
  - **CycloneDX marks the build-only packages "required".** The gate proves none of their files
    ship.
  - **The SBOMs aren't byte-reproducible.** CycloneDX writes a random serial number and a
    timestamp. `--no-serial-number` exists if Task 13 wants reproducible files.
- **For the owner:** nothing new. R70 already covers the overrides, and R76's work comes with the
  first release.

### Task 13: SignPath-ready release workflow with a dry run (done)

- **Commit:** `69a6e0d` "ci: SignPath-ready release workflow with dry run and unsigned-release
  guard".
  - It adds `.github/workflows/release.yml` with three jobs: build (read-only), sign (one runner per
    architecture) and publish (a release only).
  - It adds two guard scripts, `eng/release/Assert-SignPathConfigured.ps1` and
    `eng/release/Assert-NoOwnerTodo.ps1`. Two new CI steps test each one both ways: "Check the
    SignPath guard" and "Check the OWNER-TODO guard".
  - It adds `docs/release/release-process.md`: when a run is a dry run, what each job does, how to
    run a dry run, the SignPath setup and the release checklist.
  - `ThreatModelPolicyTests` gains `ThreatModel_NamedReleaseSteps_Exist`, so the threat model can
    cite `Release: "<step>"`, and a step name that doesn't exist fails the build.
- **CI:** [46669173223](https://github.com/cwgilgalad/HiveMind/actions/runs/46669173223) is green.
  The release dry run,
  [46669172983](https://github.com/cwgilgalad/HiveMind/actions/runs/46669172983), is green too:
  build and both sign jobs passed, and the six SignPath steps and the publish job were skipped. It
  left five artifacts. Afterwards `gh release list`, the releases and tags APIs and
  `git ls-remote --tags` were all empty.
- **How the mode is decided:** `DRY_RUN` is `false` only for a `v*` tag push or a manual run with
  `dry_run` unchecked. The build job checks the value and passes it on. Every SignPath step and the
  publish job need the exact string `false`, so any other value means a dry run, and the publish
  job checks again in bash.
- **Test-first evidence:**
  - The two CI guard steps failed before the scripts existed, then passed.
  - `ThreatModel_NamedReleaseSteps_Exist` failed while `release.yml` was missing, then passed.
    Citing a made-up step, "Checksumz", made it fail again.
  - On its first run, the OWNER-TODO guard caught a real marker: OR30 quoted the literal comment.
    OR30 was reworded.
- **Local run:** 210 passed and 9 skipped (Policy 64).
- **Deviations, accepted at inspection:**
  - **A narrower `DRY_RUN` than the plan's.** A manual run on a branch with `dry_run` unchecked
    fails at "Decide the release mode" instead of releasing.
  - **The SignPath organization ID** reaches its steps through `env`.
  - **A separate OWNER-TODO script**, which `ci.yml` tests alongside the SignPath guard.
  - **A "Check the version matches the tag" step** on real runs.
  - **The licence, notices and SBOMs go in before the catalog**, so dev-signing the catalog is a
    step of its own.
  - **publish needs both build and sign.**
  - **The SignPath pin's comment is `# v3.2`.** No `v3.2.0` tag exists, and `v3` and `v3.2` both
    point at the pinned commit.
  - **CODE_SIGNING_POLICY.md** now says how the workflow signs, and links the release process.
  - **The threat model's I row** for leaked keys names `SIGNPATH_API_TOKEN`.
- **Checked inline:**
  - **Permissions.** The workflow grants nothing at its top level. build and sign only read, and
    only publish can write (contents, id-token and attestations). publish runs on a release only.
  - **Pins.** Every action is pinned by SHA, and the ones `ci.yml` also uses match it.
  - **The guards fail closed.**
    - An empty or blank organization ID exits 1 with the exact message.
    - The OWNER-TODO script throws if git can't list the files, or if a tracked file is missing.
      It reads git's paths as UTF-8.
  - **Verification.** A release needs a `Valid` signature by SignPath Foundation on every
    first-party file and on the catalog, and every file must verify against the catalog.
  - **Threat model.**
    - The Task 13 markers are gone, and each row cites a release step that exists.
    - OR14, OR30 and OR31 point at the checklist or the guard.
    - Only the Task 15 markers are left.
  - **The checklist** covers R75, SignPath, R76, the version, SECURITY.md, CI, the Defender gate
    (Task 15), the owner's merge and tag, signing approval, notices and SBOM, the attribution line,
    OR14, and publishing the draft.
  - **CI.** The two new steps sit between "Check the build machine" and "Restore", and no existing
    step was renamed.
  - **Hygiene.** The privacy and non-ASCII greps came back clean. The commit uses the noreply
    identity, with no Signed-off-by.
- **Changed at inspection:**
  - **R78.** A dry run's binary artifacts are now kept one day instead of seven, and a release's
    stay at seven. The release process says so.
  - **R77.** The SignPath action declares no licence, so a new checklist item holds the release
    until the owner settles it.
- **Open, not blocking Phase 0:**
  - **The real signing path hasn't run.** It can't until SignPath approves the project. The first
    release will be its first run, followed by OR14's clean-machine check.
  - **SignPath's artifact configurations aren't written.** They live in SignPath and are set up
    after approval; the release process describes them.
  - **The version is still `0.0.0-dev`.** The release commit sets it, and both the checklist and
    "Check the version matches the tag" hold the release until then.
- **For the owner:**
  - the SignPath application and its setup (the project, two artifact configurations, the policy,
    the secret and the variable);
  - R77;
  - R76's full notices;
  - at the first release, the version bump and SECURITY.md's supported versions.

### Task 15: Defender release gate (done)

- **Commit:** `69ced93` "build: Defender release-gate harness and runbook".
  - It adds `eng/release-gate/Invoke-DefenderGate.ps1`. The gate records its start time and
    Defender's versions, then runs each scenario in name order. It collects `Get-MpThreatDetection`
    entries and events 1116 and 1117 since the start, and writes a JSON report. It exits 1 on any
    detection or on any scenario that exits with something other than 0.
  - It adds two scenarios: `01-launch-shell.ps1` (start `HiveMind.exe`, wait for its window, close
    it) and `02-broker-self-test.ps1` (`HiveMind.Broker.exe --self-test` through
    `Start-Process -Verb RunAs`).
  - It adds two test-data files: `no-detections.json` and `one-detection.json`
    (`Test:Synthetic`).
  - It adds two CI steps, "Defender gate test mode (PowerShell 7)" and "Defender gate test mode
    (Windows PowerShell 5.1)". Each checks both exit codes and the report's shape.
  - It adds a "Defender release gate" section to `docs/release/release-process.md`, covering the
    VMs, the run and the rule.
  - The threat model's D row and OR14 now cite the gate and its CI steps, and the last "later in
    Phase 0" markers are gone.
- **CI:** [46676509265](https://github.com/cwgilgalad/HiveMind/actions/runs/46676509265) is green.
  Under PowerShell 7 the gate exited with 0 and 1, and under Windows PowerShell 5.1 with 0 and 1.
- **Test-first evidence:** the CI step bodies ran locally before the gate existed, and both shells
  failed with the script missing. Afterwards both shells passed.
- **Local run:** 210 passed and 9 skipped. Only test mode ran on the laptop. The real gate, the
  scenarios, Defender's cmdlets and both executables were read, never run.
- **Deviations, accepted at inspection:**
  - The report also holds `defender: {productVersion, signatureVersion}`, which is `null` in test
    mode.
  - CI checks the report's shape as well as the exit codes, under both PowerShells.
  - Scenario 01 fails when `HiveMind.exe` exits with 0 before it shows a window, so a program that
    quits at once can't pass.
  - In real mode the gate refuses a missing scenario folder, or one with no scenarios.
  - The runbook adds several steps:
    - `-ExecutionPolicy Bypass`;
    - running from a standard session, with an elevated one as a recorded fallback;
    - checking for exclusions;
    - a `Start-MpScan` check after the run;
    - "only the draft zip's run counts";
    - an ARM64 note.
  - The two historical "Task 15" mentions in this log stay as they were written.
- **Checked inline:**
  - **Brief.** Every interface item and both scenarios match it.
  - **The gate fails closed.**
    - Any error stops it with exit code 1.
    - A scenario that throws counts as exit code 1, and `$LASTEXITCODE` is reset before each
      scenario.
    - A threat whose name can't be looked up still counts, under its ID.
    - Only "no matching events" counts as an empty log. Any other error reading the log stops the
      gate.
  - **Scenarios.** Scenario 01 never leaves the process running. Scenario 02 fails on an unknown
    exit code. The broker's manifest is `requireAdministrator`, and its `--self-test` exists.
  - **CI.** The two steps write their reports to `RUNNER_TEMP` and reset `$LASTEXITCODE` after the
    expected failure. No existing step moved.
  - **Hygiene.** The scripts are ASCII with CRLF. The commit uses the noreply identity, with no
    Signed-off-by. `release.yml` is unchanged, and no tag or release exists.
- **Changed at inspection:**
  - **The checklist's order.** "Defender gate clean" sat before the owner's merge and tag, but it
    needs the draft's zip, which only the tag's run builds. It now comes after "Attribution line
    present" and before OR14, and says why.
  - **R79.** The runbook has the zip carry Mark-of-the-Web, through a browser download or one
    `Set-Content` line, and has it unzipped with Extract All. A SmartScreen warning is recorded,
    not blocking.
  - **The threat model's exe name.** Scope and both diagrams said `HiveMind.App.exe`. The published
    file is `HiveMind.exe`, so they now say that, and the scope notes that spec 7.1 still uses the
    old name. The diagrams keep their alignment.
- **Open, not blocking Phase 0:**
  - **The real gate hasn't run.** That's by rule: nothing runs Defender or the executables on the
    laptop. Its first run is on the owner's VMs, ideally a dry-run rehearsal.
  - **The standard session may not have enough access.** It's unverified whether a standard
    session can call `Get-MpThreatDetection` and read Defender's log. If it can't, the gate stops
    with 1, and the runbook says to rerun it elevated and record that.
  - **The gate doesn't wait for late detections.** Step 4 of the runbook (a `Start-MpScan` custom
    scan and a recheck) covers late detections and any detection made during the copy.
  - **Defender for Endpoint alerts are checked by hand.**
  - **The win-arm64 zip isn't gated.** That needs an ARM64 machine with Defender.
- **For the owner:**
  - build the two VMs (Windows 11 and Windows Server 2025) with clean snapshots;
  - decide whether to gate win-arm64;
  - rehearse the gate on a dry run;
  - confirm R79's SmartScreen ruling.

### Phase 0 wrap-up

- **Where it stands:** Tasks 1 to 19 are done. Task 20, the permissions audit, is parked until the
  first release (R73). The work is on `phase-0/foundations`, 59 commits ahead of `main`, and isn't
  merged. The merge waits for the owner.
- **Final review, inline (R18):**
  - **Seams between tasks.** Every key is 32 bytes end to end, from `KeyDerivation` to
    `RecordCipher`, `StreamCipher` and the journal. `WithMasterKeyStore_CreatesAndReloads` chains
    DPAPI, the master-key file and the store keys. The App and the broker don't talk to each other
    yet; Phase 1 adds the pipe.
  - **R36, read again.** The faulted-writer path is correct: when a write or flush throws, the
    flag is set inside the lock, and every later append checks it first. It's still untested, and
    OR13 gives that test to Phase 1, before the broker writes the machine journal.
  - **R49.** Closed by R80, which adds a CI check for leftover test hives.
  - **R14 and R67's check names.** The policy test confirms that every check the threat model
    cites exists, and no "later in Phase 0" marker is left.
  - **Markers.** No `OWNER-TODO` marker is left (R44). `HiveMind.App.exe` appears only in the spec,
    the plan and the threat model's note about the spec.
  - **OR27, the settings re-check.** Everything R46 turned on is still on:
    - private vulnerability reporting;
    - secret scanning with push protection;
    - Dependabot alerts and security updates;
    - the "Protect main" ruleset: no deletion, no force push, a pull request required, the three
      required checks, and no bypass list.

    Default workflow permissions are read-only. Secret scanning's non-provider patterns and
    validity checks are off; R46 didn't include them.
- **How the branch reaches `main`:** the ruleset requires a pull request. A merge commit keeps
  every commit this log cites. A squash or a rebase would leave those hashes pointing at commits
  that aren't on `main`. The owner chose a merge commit (R81).
- **Offered to the owner (R18):** a separate review agent on the whole branch before the merge.
  The owner declined it (R81).
- **For the owner, everything Phase 0 left open:**
  1. Check that the `hivemindregedit@protonmail.com` mailbox works (R74).
  2. SignPath: apply, then set up the project, the two artifact configurations, the policy, the
     secret and the variable (Task 13). Decide R77.
  3. Turn on CodeQL's default setup, or ask for a workflow file instead (R69, OR26).
  4. Confirm OR1, no elevation from a user-writable folder, when Phase 1 starts (R69).
  5. Review the mockups in `design/mockups/index.html`, then run 3 to 5 sessions with
     `docs/ux/usability-test-plan.md` and write `docs/ux/usability-results.md`. Spec 6.9 asks for
     it before Phase 1's UI work.
  6. Fill in the laptop rows in `docs/benchmarks/phase-0-baseline.md`. Measure the cold start
     after a reboot.
  7. Try the per-user dev-certificate path once (R58).
  8. For the Defender gate:
     - build the two VMs;
     - decide whether to gate win-arm64;
     - rehearse the gate on a dry run;
     - confirm R79.
  9. At the first release: R76's full notices, the version bump and SECURITY.md's supported
     versions.
  10. Optionally, delete the first dry run's artifacts, or let them expire around 2026-12-08.
  11. How the branch reaches `main`: settled by R81.
- **How that list was settled (2026-12-01):** the owner confirmed item 1 and left items 2 to 10 to
  the controller's judgment.
  1. The mailbox works (R82).
  2. No SignPath application until there's a release, which clashes with R75. The owner picks a
     way out before the first release (R87). R77 is accepted (R87).
  3. CodeQL's default setup is on (R83).
  4. OR1 is confirmed (R84).
  5. Phase 1 starts from the mockups. The usability sessions run when the owner can find admins:
     before M2's and M3's screens are built if possible, and before the first release in any case
     (R85).
  6. The laptop's scan and expand rows are in. Its cold start moves to the M1 build (R86).
  7. The per-user dev-certificate path closes untried (R87).
  8. The Defender VMs and the rehearsal wait for the first release. win-arm64 gets a static scan,
     and R79 stands (R88).
  9. No change. The release checklist already holds R76's notices, the version bump and
     SECURITY.md's supported versions.
  10. The first dry run's artifacts expire on their own, around 2026-12-08.
  11. Phase 0 reached `main` on 2026-12-01 through pull request #2, merge commit `0c5da3c` (R81;
      the hash is the one after the same day's history rewrite, R92 in the Phase 1 log).

  Still the owner's: finding the usability participants (R85), and the Defender VMs when the first
  release is prepared (R88). The SignPath choice (R87) is no longer outstanding: the owner settled
  it the same day, as R89.
