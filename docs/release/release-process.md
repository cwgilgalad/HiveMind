# Release process

HiveMind is built, signed and released by one GitHub Actions workflow,
[`.github/workflows/release.yml`](../../.github/workflows/release.yml). This page covers how it
decides between a dry run and a release, how to run a dry run, the SignPath setup it needs, the
Defender release gate, and the checklist that comes before every release.

Two rules come first:

- **The first release ships unsigned, and signing follows as soon as SignPath approves**
  (decision R89). SignPath asks for a project that's already released, so the first release's zips
  carry no Authenticode signatures, only `SHA256SUMS` and build provenance attestations, and an
  unsigned build never elevates. Every release after SignPath's approval signs only through
  SignPath Foundation. The [code signing policy](../../CODE_SIGNING_POLICY.md) says so too.
- **The first release follows Phase 1's first milestone** (decision R145, which amends R75): a
  read-only pre-release, prepared after M1 reaches `main`. Until then, the workflow runs only as
  a dry run.

## Dry run or release

The workflow-level `DRY_RUN` value is `false` only for a push of a `v*` tag, or for a manual run
with the `dry_run` box unchecked. Every other run is a dry run.

| How the run starts | `DRY_RUN` | What happens |
|---|---|---|
| A push to a `phase-*/**` branch that changes `release.yml`, `eng/signing/**`, `eng/release/**` or `eng/Publish-HiveMind.ps1` | `true` | Dry run |
| A pull request that changes one of those paths | `true` | Dry run |
| A manual run with the default input (`dry_run` checked), on any branch or tag | `true` | Dry run |
| A manual run with `dry_run` unchecked | `false` | A release, but only on a `v*` tag: on a branch, "Decide the release mode" fails the run |
| A push of a `v*` tag | `false` | A release |

A job's `if:` can't read `env`, so the first step of the build job, "Decide the release mode",
passes the value on as the job output `dry_run`, and the sign and publish jobs read
`needs.build.outputs.dry_run`. Every gate is fail-safe: the SignPath steps and the publish job run
only when the value is exactly `false`, and the dry-run steps run whenever it isn't. The publish
job checks `DRY_RUN` again before it does anything.

In a release, "Decide the release mode" also checks the tag. It accepts only
`vMAJOR.MINOR.PATCH`, with an optional pre-release label such as `v1.0.0-rc.1`, and the version
without the `v` names the release's files. A dry run uses the version `0.0.0-dryrun.<run number>`.

## What each job does

**Build, test and publish** (`build`, read-only):

1. Decide the release mode, as above.
2. Fail if any tracked file holds an `OWNER-TODO` HTML comment marker (decisions R44 and R74),
   with `eng/release/Assert-NoOwnerTodo.ps1`. This runs in dry runs too.
3. Restore with `--locked-mode`. In a release, check that the version the build stamps (from
   `Directory.Build.props`) matches the tag.
4. Build and test, as CI does, without the trust fixtures and the UI tests, which CI runs.
5. Publish `win-x64` and `win-arm64`, run the licence gate (`eng/Invoke-LicenseGate.ps1`, with
   the release's version in the SBOMs), and upload the publish folders as `unsigned-win-x64` and
   `unsigned-win-arm64`, and the notices and SBOMs as `notices-and-sbom`.

**Sign win-x64** and **Sign win-arm64** (`sign`, one runner per architecture):

- **Dry run.** Download the unsigned folder, make a throwaway dev certificate on the runner, and
  dev-sign HiveMind's own programs and libraries with `eng/signing/Invoke-DevSign.ps1`, exactly as
  CI does.
- **Release.** "Check SignPath is configured" stops the run, before anything goes to SignPath,
  unless the repository variable `SIGNPATH_ORGANIZATION_ID` is set
  (`eng/release/Assert-SignPathConfigured.ps1`). Then the unsigned folder goes to SignPath with
  the artifact configuration `binaries`, and the signed folder comes back.
- **Both.** Add `LICENSE`, `THIRD-PARTY-NOTICES.md` and the `sbom` folder, then build the catalog,
  `HiveMind.cat`, over every file with `eng/signing/New-ReleaseCatalog.ps1`. The catalog comes
  after the binaries are signed, because signing changes a file. A dry run signs the catalog with
  the dev certificate; a release sends it to SignPath with the artifact configuration `catalog`.
- **Verify.** A dry run checks the dev signatures as CI does. A release runs "Verify the SignPath
  signatures": every first-party PE file and the catalog must have a `Valid` signature whose signer
  is SignPath Foundation, and every file must verify against the catalog. Any failure stops the
  release, so nothing unsigned is published.
- Upload the signed folder as `signed-win-x64` or `signed-win-arm64`.

The workflow has no path for an unsigned release yet. The first release needs one (decision R89):
a separate mode, chosen explicitly, that skips the SignPath steps and "Verify the SignPath
signatures", still runs the `OWNER-TODO` check, the checksums and the attestations, and marks the
release as unsigned. It's built during release preparation and proven by a dry run, not before.
The SignPath path above stays as it is.

**Publish the draft release** (`publish`, a release only; every dry run skips it):

1. Zip each signed folder as `HiveMind-<version>-<rid>.zip`. Each zip holds the signed files,
   `HiveMind.cat`, `LICENSE`, `THIRD-PARTY-NOTICES.md` and the SBOMs, all listed in the catalog.
2. Write `SHA256SUMS`.
3. Attest the build provenance of each zip with `actions/attest-build-provenance`, from the public
   repository only.
4. Create a **draft** release with both zips and `SHA256SUMS`. Its notes open with the attribution
   line `Free code signing provided by SignPath.io, certificate by SignPath Foundation.` The owner
   reviews the draft and publishes it by hand.

Only this job can write to the repository (`contents: write`, `id-token: write` and
`attestations: write`). The workflow grants nothing at its top level.

## Running a dry run

Until the workflow is on `main`, GitHub offers no "Run workflow" button for it, so a dry run starts
from a push or a pull request:

1. Push a commit that changes one of the paths in the table above to a `phase-*/**` branch, or
   open a pull request that does.
2. Find the run and watch it:

   ```powershell
   gh run list --repo cwgilgalad/HiveMind --workflow release.yml --limit 5
   gh run watch <run id> --repo cwgilgalad/HiveMind --exit-status
   ```

3. Expect "Build, test and publish", "Sign win-x64" and "Sign win-arm64" to pass, and "Publish the
   draft release" to be skipped.
4. Expect these artifacts on the run: `unsigned-win-x64`, `unsigned-win-arm64`,
   `notices-and-sbom`, `signed-win-x64` and `signed-win-arm64`. A dry run keeps the four binary
   artifacts for one day and the notices and SBOMs for seven (decision R78); a release keeps all of
   them for seven. The signed ones carry a dev certificate made on the runner and trusted nowhere
   else, so they're for checking the workflow, not for anyone to run.
5. Expect no release: `gh release list --repo cwgilgalad/HiveMind` prints nothing new.

Once the workflow is on `main`, a dry run can also start by hand, from the Actions tab or with
`gh workflow run release.yml -f dry_run=true`. Leave the box checked.

## SignPath setup

SignPath Foundation's program for open-source projects signs HiveMind's releases. These settings
are made after SignPath approves the project, and not before:

- **Project:** `hivemind`, linked to this GitHub repository, so SignPath accepts signing requests
  only from its Actions runs.
- **Artifact configuration `binaries`:** a zip whose first-party PE files are signed with
  Authenticode: every file named `HiveMind.exe`, `HiveMind.*.exe`, `HiveMind.dll` or
  `HiveMind.*.dll`, in any folder. These are the patterns that `Invoke-DevSign.ps1` and the
  workflow's verification use. Every other file, from Microsoft or a third party, passes through
  unchanged.
- **Artifact configuration `catalog`:** a zip holding `HiveMind.cat`, which is signed as a catalog
  file.
- **Signing policy:** `release-signing`, with the approvers that the code signing policy names.
  Each signing request waits for an approver.
- **Repository secret:** `SIGNPATH_API_TOKEN`, the API token of the SignPath user that submits
  signing requests.
- **Repository variable:** `SIGNPATH_ORGANIZATION_ID`, the SignPath organization ID.

Until the variable is set, a release run stops at "Check SignPath is configured" with
`SignPath is not configured; refusing to publish unsigned binaries.` CI's "Check the SignPath
guard" step tests that message on every build.

## Defender release gate

Every release runs a scripted scenario suite on VMs with Microsoft Defender, and any detection
blocks the release until it's resolved (spec 8.2). The gate is
[`eng/release-gate/Invoke-DefenderGate.ps1`](../../eng/release-gate/Invoke-DefenderGate.ps1). It
records when it starts and Defender's versions, runs each scenario in `eng/release-gate/scenarios`
in name order, collects every Defender detection since the start, and writes a JSON report. It
exits with 0 only when every scenario exits with 0 and Defender detected nothing.

- `01-launch-shell.ps1` starts `HiveMind.exe`, waits up to 30 s for its main window, closes it and
  checks that it exits. It stops the program and fails if no window appears, or if the program is
  still running 10 s after the close.
- `02-broker-self-test.ps1` runs `HiveMind.Broker.exe --self-test` elevated, so Windows shows a UAC
  prompt.

The detections come from `Get-MpThreatDetection` (entries first detected since the start) and from
events 1116 (malware detected) and 1117 (action taken) in the
`Microsoft-Windows-Windows Defender/Operational` log. One detection usually appears more than once
in the report.

CI runs the gate's test mode on every build, in "Defender gate test mode (PowerShell 7)" and
"Defender gate test mode (Windows PowerShell 5.1)". Test mode reads canned detections from
`eng/release-gate/test-data`, runs no scenario and asks Defender nothing. Its report holds
`"defender": null`, and it never counts for a release.

### The VMs

Two x64 VMs, one with Windows 11 and one with Windows Server 2025. They're built when the first
release is prepared, not before, so their clean snapshots start out current (decision R88). Each
one has:

- Microsoft Defender Antivirus as its antivirus, with real-time protection and cloud-delivered
  protection on. In `Get-MpPreference`, `DisableRealtimeMonitoring` is `False` and `MAPSReporting`
  isn't `0`.
- No Defender exclusion: `ExclusionPath`, `ExclusionProcess` and `ExclusionExtension` in
  `Get-MpPreference` are empty.
- Defender for Endpoint, where it's available (spec 8.2).
- Windows PowerShell 5.1, which every Windows has. The gate also runs on PowerShell 7, but doesn't
  need it.
- A clean snapshot, taken with Windows updated and the settings above in place, and nothing else
  installed. Every run starts from it.

The VMs are x64. They run the gate's scenarios on the `win-x64` zip, and they scan the `win-arm64`
zip's files without running them (step 5 of the run, decision R88). Defender's signature and cloud
checks look at a file's contents, which don't depend on the processor the file is built for. Only
the behaviour checks during the scenarios need an ARM64 machine. If a detection ever shows up only
on ARM64, an ARM64 VM joins the gate.

The checklist's [OR14 item](#release-checklist) uses these VMs too: a VM restored to its clean
snapshot has never seen the SignPath certificate chain, so it's the clean machine OR14 needs
(threat model OR14).

### Running the gate

On each VM:

1. Restore the clean snapshot. In an elevated Windows PowerShell, update Defender's signatures and
   check the VM:

   ```powershell
   Update-MpSignature
   Get-MpComputerStatus | Select-Object AMProductVersion, AntivirusSignatureVersion, AntivirusSignatureLastUpdated
   Get-MpPreference | Select-Object DisableRealtimeMonitoring, MAPSReporting, ExclusionPath, ExclusionProcess, ExclusionExtension
   Get-MpThreatDetection
   ```

   Record the product and signature versions. The preferences must be as above, and
   `Get-MpThreatDetection` must print nothing.
2. Copy in the release candidate and, from the release commit, the `eng/release-gate` folder:
   - **A release:** `HiveMind-<version>-win-x64.zip` from the draft release, checked against its
     `SHA256SUMS`. Only this run counts for the release, because only this zip is the build the
     release ships.
   - **A dry run,** to rehearse the gate before the tag: the `signed-win-x64` artifact of the
     release workflow's dry run. A dry run keeps it for one day (decision R78), so copy it in
     within a day of the run, or start a fresh dry run. It's dev-signed, so it never counts for a
     release.

   Before unzipping it, make sure the zip carries the mark Windows puts on a download
   (Mark-of-the-Web), so Defender and SmartScreen treat its files the way they treat a user's
   copy. Some of Defender's cloud checks, such as block at first sight, apply only to files from
   the internet (decision R79). A zip downloaded through a browser in the VM has the mark already.
   Add it to a zip copied in some other way:

   ```powershell
   Set-Content -LiteralPath <the zip> -Stream Zone.Identifier -Value '[ZoneTransfer]', 'ZoneId=3'
   ```

   Unzip it to `C:\ReleaseGate\win-x64` with File Explorer's Extract All, which carries the mark
   onto every file, and copy the gate's folder to `C:\ReleaseGate\release-gate`.
3. Run the gate from a standard (not elevated) Windows PowerShell, so `HiveMind.exe` runs the way
   people run it:

   ```powershell
   powershell -ExecutionPolicy Bypass -File C:\ReleaseGate\release-gate\Invoke-DefenderGate.ps1 -PublishDirectory C:\ReleaseGate\win-x64 -ReportPath C:\ReleaseGate\defender-gate-report.json
   ```

   `-ExecutionPolicy Bypass` applies to this one process: Windows 11's default policy runs no
   script. Answer the UAC prompt for the broker's self-test, and declining it fails the gate. If
   SmartScreen warns first ("Windows protected your PC"), choose More info, then Run anyway, and
   record the warning in the release record. A new signer has no reputation yet, so a SmartScreen
   warning isn't a detection and doesn't block the release by itself (decision R79). The
   alternative is to run the gate from an elevated session, which shows no prompt but starts
   `HiveMind.exe` elevated as well. Use it only when the prompt can't be answered, and say so in
   the release record. If the gate stops with an error reading Defender, run it again from an
   elevated session and record that too.
4. A few minutes after the gate ends, check from the elevated session that nothing was detected
   outside the gate's window, such as during the copy, or late:

   ```powershell
   Start-MpScan -ScanType CustomScan -ScanPath C:\ReleaseGate\win-x64
   Get-MpThreatDetection
   ```

   `Get-MpThreatDetection` must still print nothing. Where the VM uses Defender for Endpoint, check
   that it raised no alert for the VM during the run.
5. Scan the `win-arm64` zip. Copy in `HiveMind-<version>-win-arm64.zip` the way step 2 copies the
   `win-x64` zip (for a dry run, the `signed-win-arm64` artifact), check that it carries the
   Mark-of-the-Web, and extract it to `C:\ReleaseGate\win-arm64` with Extract All. Then, from the
   elevated session:

   ```powershell
   Start-MpScan -ScanType CustomScan -ScanPath C:\ReleaseGate\win-arm64
   Get-MpThreatDetection
   ```

   `Get-MpThreatDetection` must still print nothing. ARM64 files can't run on an x64 VM, so this
   step checks their contents only (decision R88).
6. Attach the report (`defender-gate-report.json`, renamed for the VM) and the versions from step 1
   to the release record, under the checklist's "Defender gate clean" item. Note there that step 5
   found nothing.
7. Restore the clean snapshot, whatever the result.

### The rule

Any detection blocks the release (spec 8.2), and so does a failed scenario. On either VM, that's:

- a report with `"pass": false`, from a detection or a scenario that didn't exit with 0;
- anything step 4 or step 5 finds;
- a Defender for Endpoint alert.

Resolve it, then run the gate again on both VMs from their clean snapshots. A new build needs a
new run.

If a detection looks like a false positive, dispute it through Microsoft's submission portal,
<https://www.microsoft.com/en-us/wdsi/filesubmission>, as a software developer. Note the
submission and Microsoft's answer in the release record. The release still waits until the gate
runs clean.

Never add a Defender exclusion to get past the gate, on the VMs or in anything HiveMind tells its
users. An exclusion hides exactly what users would see.

## Release checklist

Every item is done, or the release waits. The ticked checklist, with what its items attach, is the
release's record.

- [ ] **R145: M1 is done.** M1 has reached `main` and the owner has said to release (decisions R75
  and R145). Until then there's no tag, no draft and no test build. The first release's notes
  say that it is read-only and that editing arrives with M2.
- [ ] **First release only: the unsigned mode.** The release workflow's unsigned mode exists, and
  a dry run of it passed. The draft's notes say the build is unsigned, that Windows SmartScreen
  will warn, and how to check a download: its hash against `SHA256SUMS` with `Get-FileHash`, and
  `gh attestation verify <zip> --repo cwgilgalad/HiveMind`. They don't carry the attribution line
  (decision R89).
- [ ] **Signed releases: SignPath approved and configured.** SignPath has approved the project,
  and the settings above exist. The first release ships unsigned instead (decisions R87 and R89).
- [ ] **R77: the SignPath action's pin.** The release workflow submits signing requests with
  `signpath/github-action-submit-signing-request`, which declares no licence. It's accepted as
  SignPath's own integration, pinned to commit `a2c5b60` (decisions R77 and R87). The pin is
  still `a2c5b60`, or a newer pin was reviewed before it went in.
- [ ] **Usability results, when there are any.** If the sessions in
  `docs/ux/usability-test-plan.md` have run, `docs/ux/usability-results.md` holds them, and they
  meet the targets of 90% task success and a SUS score of 80, or the owner accepts the misses
  (decision R85). If they haven't run, the notes ask for feedback through GitHub issues
  (decision R146).
- [ ] **Manual accessibility checks.** `docs/ux/manual-accessibility-checklist.md` was run on the
  release candidate and its faults are fixed or named in the notes, or the notes say the manual
  checks weren't done (decision R146).
- [ ] **R76: full third-party notices.** The release's `THIRD-PARTY-NOTICES.md` carries the full
  licence text and copyright line of every shipped package, the Windows App SDK licence terms, and
  the self-contained .NET runtime pack's `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT` (decision R76,
  threat model OR31). The notices CI writes today list each package and its licence only, so the
  release waits until this is built.
- [ ] **The version matches the tag.** The release commit sets `VersionPrefix` and `VersionSuffix`
  in `Directory.Build.props` to the tag's version. "Check the version matches the tag" fails the
  release otherwise.
- [ ] **SECURITY.md: supported versions.** The release commit updates "Supported versions" in
  `SECURITY.md`, which says today that no version has been released, to name the version that gets
  security fixes.
- [ ] **CI green.** Every CI job passes on the release commit, including "Check the SignPath guard"
  and "Check the OWNER-TODO guard", and a dry run of the release workflow passes on it too.
- [ ] **The owner approves the merge to main and the tag.** The release commit reaches `main`
  through a pull request the owner approves, and only the owner pushes the `v*` tag.
- [ ] **Signed releases: SignPath signing approved.** An approver approves both signing requests,
  `binaries` and `catalog`, for each architecture, after checking that they come from the tag's
  run.
- [ ] **Notices and SBOM attached.** Each zip in the draft holds `THIRD-PARTY-NOTICES.md` and the
  `sbom` folder, and `SHA256SUMS` is attached.
- [ ] **Signed releases: attribution line present.** The draft's notes open with
  `Free code signing provided by SignPath.io, certificate by SignPath Foundation.`
- [ ] **Defender gate clean.** The draft release's `win-x64` zip passes the
  [Defender release gate](#defender-release-gate) on both VMs, its `win-arm64` zip passes the
  gate's static scan (step 5) on both, and both reports are attached. The
  gate comes this late because the zip it needs exists only once the tag's run has built the draft.
- [ ] **OR14: the first signed build on a clean machine.** Before the first signed release is
  published (decision R89), unzip its build on a clean machine, such as one of the
  [Defender release gate's VMs](#the-vms) restored to its clean snapshot, and check that
  HiveMind starts and accepts its broker. Windows builds the SignPath certificate chain from its
  cache only, and could fail closed if an intermediate certificate isn't cached there (threat model
  OR14).
- [ ] **Publish the draft.** The owner reads the draft once more and publishes it.

After publishing, a download can be checked as the code signing policy describes, and its
provenance with `gh attestation verify <zip> --repo cwgilgalad/HiveMind`.

On the day the first release is published, the owner applies to SignPath Foundation from the
project mailbox, `hivemindregedit@protonmail.com`. Once SignPath approves, the settings in
[SignPath setup](#signpath-setup) are made and the next release is signed. If no other release is
due by then, a point release of the same code ships signed. The unsigned release's assets are never
replaced in place, because that would break their checksums and attestations for anyone who
already downloaded them (decision R89).
