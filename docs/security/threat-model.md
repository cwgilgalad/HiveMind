# HiveMind threat model (STRIDE)

This is the full STRIDE threat model that spec 8.1 summarises. It covers the whole design, but
says plainly what exists today and what is still planned.

- **Status:** written in Phase 0, against the branch as it stands at the end of Task 17.
- **Sources, in order of authority:**
  - the design spec, `docs/superpowers/specs/2026-11-24-hivemind-design.md`, cited as
    "spec 7.1"
  - the Phase 0 decision log, `docs/superpowers/decisions/2026-11-24-phase-0-decisions.md`, cited
    as "R61"
  - the code as committed
- **Who keeps it current:** every phase updates the rows it touches. When a planned mitigation
  lands, its Phase cell changes to "<phase> (built)" and its Verification cell names the test,
  CI step or release workflow step that proves it. `ThreatModelPolicyTests` fails the build if a
  built row names none of them, or names a test or step that doesn't exist.

**How to read the tables:**

- **Phase** says where a mitigation stands:
  - "0 (built)": on the branch now
  - "planned (phase N)": designed in the spec, not built
  - "N/A": the category doesn't apply, for the reason given
- **Verification** names a test as `Class.Method` (or just `Class`), a step of the CI workflow as
  `CI:` followed by the step's name in double quotes, exactly as `.github/workflows/ci.yml` writes
  it, or a step or job of the release workflow the same way after `Release:`, exactly as
  `.github/workflows/release.yml` writes it. A planned mitigation says "none yet" and the phase
  that owes the check.
- Threats are named by class only. This document is public and holds no working exploit.

## Scope

**In scope:**

- the processes in spec 7.1:
  - `HiveMind.exe`, the App (spec 7.1 names it `HiveMind.App.exe`)
  - `HiveMind.Broker.exe`
  - `HiveMind.Remote.exe` (phase 4)
  - `hm.exe` and the PowerShell module (phase 2)
- the pipe between the App and the broker
- the data HiveMind keeps (spec 7.9, spec 7.10)
- the content it loads: `.reg` files, knowledge packs, plugins, hive files, `hivemind://` links
- remote management (spec 7.11)
- how HiveMind is built, signed and distributed (spec 8.3, spec 12.3)

**Built on the branch today (Phase 0):**

- the crypto and key-management module: master key, store keys, the passphrase backup, and the
  record and stream ciphers
- the hash-chained, encrypted journal format
- DLL search hardening, and a DPAPI key protector
- the peer verifier: install folder, Authenticode signature, publisher, and the signed catalog
- an empty WinUI shell (asInvoker), and an elevated broker that does nothing but `--self-test`
- the banned-API analyzers (HM0001, RS0030)
- dev-certificate signing and catalog verification, in CI only (R5)

There is no named pipe, no registry write path, no installer and no release yet.

**Out of scope:**

- **Windows itself:** bugs in Windows, the kernel or the Windows App SDK runtime. HiveMind follows
  their documented contracts.
- **Admin to kernel:** an administrator, or SYSTEM, can already do anything HiveMind can. A
  malicious or compromised admin account is out of scope. HiveMind only records what it does
  itself, and tries not to make such an attacker's work easier.
- **Physical access to an unlocked, signed-in session.**
- **The platforms the project relies on:** the security of GitHub and of SignPath. How the project
  uses them is in scope.

## Assets

| ID | Asset | Why it matters |
|---|---|---|
| A1 | System integrity: the registry and what it controls (boot, services, security settings) | A bad write can stop a machine booting or switch off its defences (spec 8.1) |
| A2 | Secrets held in the registry: credentials, keys and tokens in values; SAM and SECURITY | Credential theft (spec 8.1, spec 8.4) |
| A3 | The user's HiveMind data: master key, journal, index, snapshots, captures, notes, drafts | It copies registry contents, secrets included, and records what the user did (spec 7.9) |
| A4 | The audit trail: the per-user and machine journals, Event Log entries and hash anchors | Accountability for every change (spec 7.10) |
| A5 | Admin rights: the broker's elevated token and privileges, and credentials used for remoting | They turn a bug into system compromise (spec 7.1, spec 7.11) |
| A6 | The user's trust in what HiveMind shows: previews, risk, sources, signature badges | A convincing but wrong screen leads to a harmful approval (spec 8.1) |
| A7 | The project's release and signing identity: the signature, the release catalog and the repository | Abusing it would put malware under HiveMind's name (spec 8.3, spec 12.3) |

## Trust boundaries

| ID | Boundary | What crosses it | Main controls |
|---|---|---|---|
| TB1 | User <-> medium IL | Input, files the user opens (`.reg`, packs, hive files), `hivemind://` links, UAC consent | Preview-first staging, links that only navigate, packs that can't run code, UAC (spec 6.6, spec 7.4, spec 8.1) |
| TB2 | Medium IL <-> high IL | The UAC launch of the broker, and the named pipe | The App verifies the broker before launching it. The pipe DACL admits only the interactive user. The broker verifies its client and accepts a fixed command set, and every command is journaled (spec 7.1, spec 8.3) |
| TB3 | Process <-> kernel | `Reg*` and `Nt*` calls, hive loads, ETW sessions | Documented APIs only. Kernel DACLs and filters are respected, privileges are enabled just in time, and SAM and SECURITY are excluded (spec 7.3, spec 8.2, spec 8.4) |
| TB4 | Local <-> remote | RegConnectRegistry (phase 2), WinRM or SSH through the worker (phase 4) | Kerberos or Negotiate, never CredSSP; readable commands; JEA; canary waves (spec 7.11) |
| TB5 | HiveMind <-> extension content | Knowledge packs (data) and plugins (code in the App or the worker) | Schema validation, signatures, the catalog, and plugins never in the broker (spec 7.6, spec 7.12) |
| TB6 | A principal's data <-> other principals | The per-user store against other users and offline theft; the machine store against standard users | DPAPI, ACLs, AES-256-GCM, hash chains (spec 7.9, spec 7.10) |
| TB7 | Repository -> CI -> SignPath -> distribution | Source, dependencies, build output, signing requests, release assets | The `main` ruleset, pinned actions, lock files, least-privilege tokens, SignPath approval, catalog, checksums, attestations (spec 8.3, spec 12.3) |
| TB8 | Who can write the install folder | Files the App and the elevated broker load at start | Per-machine installs under Program Files or MSIX, DLL search hardening, catalog checks; see OR1 (spec 8.1, spec 8.3) |

## Data flow

Runtime, one interactive session. The processes are spec 7.1's. Each `=== TB ===` line is a trust
boundary that the flows below it cross.

```text
                                  +--------+
                                  |  User  |
                                  +--------+
                       input, consent |  ^  previews, diffs, InfoBars
===================== TB1  user <-> medium IL (interactive desktop) ======================
                                      v  |
  knowledge packs (data) ---TB5--> +----------------------------------+
  plugins, ALC (phase 1) ---TB5--> | HiveMind.exe                     |--> hive working copies
                                   | medium IL, asInvoker             |    (phase 2, owner-only
  per-user store <-------TB6-----> | verifies the broker image before |    ACL, plaintext)
  %LOCALAPPDATA%\HiveMind          | it asks UAC to start it          |
  (DPAPI CurrentUser, AES-GCM)     +----------------------------------+
                                      |               |            |
                          UAC "runas" |   named pipe  |            | unelevated Reg* reads
===================== TB2  medium IL <-> high IL (UAC launch; named pipe) ================
                                      v               v            |
                                   +----------------------------------+
                                   | HiveMind.Broker.exe              |--> machine audit store
                                   | high IL, requireAdministrator    |    %ProgramData%\
                                   | verifies its client; fixed       |    HiveMind\Audit
                                   | commands; JIT privileges         |    (SYSTEM, Admins; TB6)
                                   | no plugins, no UI, no scripts    |--> Event Log, source
                                   +----------------------------------+    "HiveMind"
                                      | Reg* / Nt* calls               |
===================== TB3  process <-> kernel ============================================
                                      v                                v
                                   +----------------------------------+
                                   | kernel registry: configuration   |
                                   | manager, filters, loaded hives   |
                                   +----------------------------------+

===================== TB4  local <-> remote ==============================================
  HiveMind.exe     --(phase 2) RegConnectRegistry----------------------------> remote hosts
  HiveMind.exe     --> HiveMind.Remote.exe --(phase 4) WinRM or SSH, Kerberos or Negotiate,
                       (unelevated worker)    never CredSSP, optional JEA ---> remote hosts
```

Supply chain, from source to the user's disk:

```text
  contributors --pull request--> GitHub repository
                                 (main: ruleset, required checks, no bypass, DCO for forks)
                                     |
===================== TB7a  repository -> CI ============================================
                                     v
                    GitHub Actions "CI": contents: read, actions pinned by SHA,
                    --locked-mode restore, a dev certificate on a throwaway runner
                                     |  release workflow (release.yml; a dry run by default)
===================== TB7b  CI -> SignPath ==============================================
                                     v
                    SignPath Foundation signs PE files, scripts and the release
                    catalog; the release key never reaches the repository or a runner
                                     |
===================== TB7c  signing -> distribution =====================================
                                     v
                    GitHub Releases: signed files, catalog, checksums, SBOM, attestations
                    --> portable ZIP (phase 1), MSIX (phase 2), MSI and winget (phase 5)
                                     |
===================== TB8  who can write the install folder =============================
                                     v
                    Program Files or WindowsApps (admin-only)  or  a user-writable folder
```

## Threats by element

### E1. User

The person at the keyboard. They may be a standard user, an administrator in Admin Approval Mode,
or a standard user with an administrator typing credentials over their shoulder.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | Someone in another session, or another logged-on user, tries to drive this user's broker | The pipe DACL admits only the interactive user's SID. The broker compares the client's session (ProcessIdToSessionId, WTS) with the one the UI declares | spec 7.1 | planned (phase 1) | none yet (phase 1, PRIV-01) |
| T | The user is talked into approving a harmful change: a pasted `.reg`, a "tweak" guide, misleading pack text | Every change is staged and shown as a type-aware diff, with its risk, before Apply. Nothing is applied automatically. Apply shows the shield, and guidance cites its sources | spec 6.6, spec 7.4, spec 8.1 | planned (phase 1) | none yet (phase 1, SAFE-02 and SAFE-05) |
| R | The user denies making a change | Each record's clear header holds the actor SID, UTC time, action and elevation flag, inside a hash chain. Privileged actions also go to the machine journal and the Event Log | spec 7.10 | 0 (built): the format; planned (phase 1): recording actions | `JournalWriterReaderTests.Header_ActionSidAndTimeReadableWithoutKey`, `JournalWriterReaderTests.Append_StoresUtcTimestamp` |
| I | Shoulder-surfing or screen capture of secret values the user opens | Sensitive pack values are masked. SAM and SECURITY are never shown, and diagnostic logs never hold values | spec 8.4, spec 12.4 | planned (phase 1) | none yet (phase 1) |
| D | The user loses access to their own data: a reset password breaks DPAPI, or the key file is corrupted | A recovery backup of the master key under a passphrase (PBKDF2 with at least 600,000 iterations, then AES-GCM). A key file that can't be read is never replaced (R25) | spec 7.9; R25 | 0 (built) | `PassphraseKeyWrapTests.MasterKeyBackup_ExportThenImport_RestoresSameKey`, `MasterKeyStoreTests.LoadOrCreate_UnprotectFails_ThrowsMasterKeyUnavailable` |
| E | A standard user gains admin rights through HiveMind | HiveMind adds no elevation path of its own. The App is asInvoker and never asks for elevation. The broker requires administrator rights and starts only through UAC. Over the shoulder, HKCU work goes to `HKEY_USERS\<interactive SID>` | spec 7.1, spec 6.6 | 0 (built): the manifests; planned (phase 1): the launch | `ManifestPolicyTests.AppManifest_RequestsAsInvoker`, `ManifestPolicyTests.BrokerManifest_RequestsRequireAdministrator` |

### E2. `HiveMind.App`

The WinUI 3 shell. It runs at medium integrity, is unpackaged, and is asInvoker.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | Another program poses as the App to the broker | The broker accepts a client only after the peer verifier passes: an image path inside the broker's install folder, a valid Authenticode signature, the expected publisher, and the file's SHA-256 in the signed catalog (R56). The verifier is built; the broker's caller is phase 1 | spec 7.1, spec 8.3; R56, R61 | 0 (built): the verifier; planned (phase 1): the caller | `PeerVerifierTests.TrustedPeer_IsTrusted`, `PeerVerifierTests.PeerOutsideInstallDirectory_FailsNotInInstallDirectory`, `PeerVerifierTests.OtherPublisher_FailsUnexpectedPublisher`, `PeerVerifierTests.SignedButNotInCatalog_FailsNotInCatalog`, CI: "Check the trust tests ran" |
| T | DLL planting or search-order hijacking in the App | `ProcessHardening.Apply` runs first in `Main`: `SetDefaultDllDirectories` with System32 and the application folder, and without the current directory or PATH (R39). Windows App SDK components load by full path through `loadFrom` redirection, and the build fails without it (R53). CI confirms that running the signed App leaves every file in its folder unchanged, so the catalog still covers them (R57). Gap before `Main`: R52, OR3 | spec 8.1, spec 8.3; R39, R52, R53, R57 | 0 (built) | `ProcessHardeningTests.AfterApply_DllInCurrentDirectory_IsNotLoadedByName`, `ManifestPolicyTests.Main_CallsProcessHardeningFirst`, CI: "Build" (its HiveMindCheckDllRedirection target), CI: "Check the app left its folder alone" |
| R | The App changes something and leaves no record | Every write is a changeset that goes through the per-user journal. The broker journals privileged ones again | spec 7.4, spec 7.10 | 0 (built): the journal; planned (phase 1): the write path | `JournalWriterReaderTests.Append_ThenRead_ChainsHashesAndEncryptsBody`, `JournalVerifierTests.Verify_Intact_ReturnsCountAndLastHash` |
| I | Registry data leaks from the App through logs, crash dumps or the network | No telemetry and no network calls of its own. Diagnostic logs never hold values, crash dumps are opt-in, and the user's data is encrypted at rest (E6) | spec 12.4, spec 8.2, spec 7.9 | planned (phase 1) | none yet (phase 1, a log-redaction test) |
| D | The shell fails to start: a Windows App SDK component won't load under the hardening, or a key file is corrupt | On build 26100 the resource component is preloaded (R51); below it, components load through `loadFrom` (R53). Key faults throw clear errors instead of hanging. InfoBars replace modal error dialogs | spec 6.6, spec 12.2; R51, R53 | 0 (built) | `ShellSmokeTests.Shell_Launches_ShowsWindowTitledHiveMind_AndClosesCleanly`, CI: "UI smoke tests" |
| E | Code in the App gets more than the user's rights without UAC | The asInvoker manifest. HM0001 and RS0030 ban token, impersonation, injection, handle-duplication and dynamic-resolution APIs, and `Process.Start`, in every product project | spec 8.2, spec 7.1 | 0 (built) | `ManifestPolicyTests.AppManifest_RequestsAsInvoker`, `BannedNativeApiAnalyzerTests.DllImport_DuplicateTokenEx_ReportsHM0001`, `BannedSymbolsPolicyTests.BuildProps_WireBannedSymbolsIntoProductProjects` |

### E3. The UI<->broker named pipe

The local channel from the App (medium IL) to the broker (high IL). It doesn't exist yet. Phase 1
builds it.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A process connects posing as the App, or creates the pipe first and poses as the broker (squatting) | The DACL admits only the interactive user's SID, and each instance gets a random name. The broker identifies its client through GetNamedPipeClientProcessId, a query-limited QueryFullProcessImageName and the peer verifier. It never opens or impersonates the client's token. Proposed for squatting: OR6 | spec 7.1, spec 8.1; R61 | 0 (built): the verifier; planned (phase 1): the pipe | `PeerVerifierTests.PeerReachedThroughJunction_FailsNotInInstallDirectory`, `PeerVerifierTests.UnsignedPeer_FailsSignatureInvalid`, CI: "Check the trust tests ran" |
| T | Messages are altered or replayed, or malformed messages are sent to break the broker's parser | The pipe is local only. Commands come from a fixed, versioned schema, and every command is journaled. The changeset parser is fuzzed. Proposed: every length is checked before anything is allocated, as R33 does for the journal | spec 7.1, spec 12.2; R33 | planned (phase 1) | none yet (phase 1) |
| R | A client denies sending a command | The broker journals each command with the verified client image, session and user SID, to the machine journal and the Event Log | spec 7.1, spec 7.10 | planned (phase 1) | none yet (phase 1) |
| I | Another user, or a low-integrity process, reads the traffic (changesets, protected values) | The DACL admits only the interactive user's SID, so other users and network clients are refused. Proposed: an explicit medium mandatory label, so low-IL and AppContainer processes can't open it | spec 7.1 | planned (phase 1) | none yet (phase 1) |
| D | Connection floods, huge messages, or a squatted name that stops the broker starting | Each client gets its own broker and a randomly named pipe. The idle timeout ends the broker, and the App reports a failure in an InfoBar. Proposed: capped message sizes | spec 7.1, spec 6.6 | planned (phase 1) | none yet (phase 1) |
| E | Privileged commands sent through the pipe to get admin effects | The command set is fixed: nothing runs arbitrary code, scripts or plugins. The broker enforces spec 8.2's never-list (no saves of SAM, SECURITY or SYSTEM; no IFEO persistence) | spec 7.1, spec 8.2 | planned (phase 1) | none yet (phase 1) |

### E4. `HiveMind.Broker`

The elevated helper (requireAdministrator). Today it runs the hardening and answers `--self-test`,
and nothing else.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | Another program poses as the broker: a modified copy, or one outside the install folder | Before launching, the App checks the broker's folder, signature, publisher and catalog entry, looked up by SHA-256 only (R56). Gaps: R61 items 2 and 4, OR1 and OR10 | spec 8.3, spec 7.1; R56, R61 | 0 (built): the verifier; planned (phase 1): the launch | `PeerVerifierTests.ForInstallDirectory_UsesHiveMindCatalogAndBuildSpecificSigner`, `PeerVerifierTests.TamperedCatalog_FailsCatalogInvalid`, CI: "Verify signatures and catalogs" |
| T | Code is loaded into the elevated broker: DLL planting, inherited environment, a file swapped between check and launch | `ProcessHardening.Apply` is the first statement in `Main`, and if it fails the broker exits with HardeningFailed (3). The broker has no module initializer and never trusts the inherited `MICROSOFT_WINDOWSAPPRUNTIME_*` variables (R52). Gaps: OR1 and OR4 | spec 8.1, spec 8.3; R39, R52, R61 | 0 (built) | `ManifestPolicyTests.Main_CallsProcessHardeningFirst`, `ProcessHardeningTests.Apply_ReturnsTrue_AndIsIdempotent`, `BrokerSmokeTests.Broker_SelfTest_ExitsZero` |
| R | An elevated action leaves no trustworthy record | The broker owns the machine journal, readable only by Administrators and SYSTEM. It also writes Event Log entries and hash anchors. When several admins use the machine, each session's segment chains to the last by hash | spec 7.1, spec 7.10 | 0 (built): the format; planned (phase 1): the machine journal | `JournalWriterReaderTests.Create_WithPreviousSegmentHash_FirstRecordLinksToIt`, `JournalVerifierTests.Verify_DeletedMiddleRecord_ReportsSequenceGapAt2` |
| I | The broker reads protected keys with SeBackup and hands back secrets, or dumps credential hives | SAM and SECURITY are excluded everywhere. SAM, SECURITY and SYSTEM are never saved with RegSaveKey. Privileges are enabled only for the call, and values are never logged | spec 8.2, spec 8.4, spec 7.3 | planned (phase 1) | none yet (phase 1) |
| D | The broker hangs, or stays elevated longer than needed, or refuses its own peer | The broker exits after 5 idle minutes, and the user can "Drop admin rights" sooner. Verification fails closed: R61 item 1's sharing error becomes a refusal, and retrying is the caller's choice | spec 6.6, spec 7.1; R61 | 0 (built): failing closed; planned (phase 1): the idle exit | `PeerVerifierTests.PeerThatDoesNotExist_FailsNotInInstallDirectory`, `PeerVerifierTests.UnsignedFileInInstallDirectory_FailsSignatureInvalid` |
| E | Same-user malware at medium IL drives the broker to make admin-level changes | Each broker start needs UAC consent, and the client must pass peer verification. The command set is fixed, with no plugins, UI or scripts. The broker never opens or impersonates the client's token, and the token, injection and handle APIs are banned (HM0001, RS0030). Every command is journaled. Gap: malware that controls the genuine App (OR8) | spec 7.1, spec 8.1, spec 8.2 | 0 (built): the analyzers; planned (phase 1): the rest | `BannedNativeApiAnalyzerTests.LibraryImport_CreateProcessAsUserW_ReportsHM0001`, `BannedNativeApiAnalyzerTests.DllImport_GetProcAddress_ReportsHM0001`, `BannedSymbolsPolicyTests.BannedSymbols_ContainsRequiredEntry` |

### E5. The kernel registry

The configuration manager, its filters and the loaded hives, reached through documented `Reg*` and
`Nt*` calls.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A different key is written than the one shown: WOW64 redirection, a registry symbolic link, or HKCU meaning the elevated admin's hive | KEY_WOW64 is set explicitly per tab. Symlink and volatile keys are explained under "Why was this denied?". HKCU work from the broker goes to `HKEY_USERS\<interactive SID>`, and each changeset re-checks its preconditions | spec 7.3, spec 7.1, spec 6.6 | planned (phase 1) | none yet (phase 1) |
| T | A key changes between preview and apply, or a DACL changes without the user asking. Tests touch the developer's real registry | Preconditions are checked at apply. Before-images are journaled, each write is verified and undone on failure, and RegNotifyChangeKeyValue flags outside changes. DACLs never change implicitly. Tests use throwaway app hives and never touch the live registry | spec 7.4, spec 7.3, spec 12.2 | 0 (built): test isolation; planned (phase 1): the rest | `TempHiveTests.TwoHives_AreIsolated`, `TempHiveTests.Dispose_DeletesHiveFolderIncludingLogs` |
| R | N/A: the kernel keeps no per-write attribution. HiveMind journals its own writes (E4 R) and doesn't claim to attribute anyone else's | Out-of-band changes are only noticed (watch, phase 1) or captured (phase 3) | spec 7.10, spec 7.8 | N/A | N/A |
| I | Secrets are read from SAM, SECURITY or protected keys | SAM and SECURITY are excluded live, offline, in snapshots and in captures. Kernel DACLs and filters are respected. The phase 3 opt-in needs elevation, a typed confirmation, a per-session scope, journaling and an EDR warning | spec 8.4, spec 7.3 | planned (phase 1) | none yet (phase 1) |
| D | A bad write stops boot or a service, or a huge tree exhausts memory | Staging, preconditions, journaled before-images and revert. Risk rules, and no MAX_PATH assumptions | spec 7.4, spec 7.3 | planned (phase 1) | none yet (phase 1) |
| E | A write that buys code execution as SYSTEM: an IFEO debugger, a service image path, an autorun | HiveMind never offers IFEO replacement (X-02, spec 8.2's never-list). High-risk keys get risk rules. Tamper-protected keys are respected, never forced | spec 8.2, spec 11 | planned (phase 1) | none yet (phase 1) |

### E6. The per-user data store (master key, journal, index, snapshots, captures, notes, drafts)

This lives under `%LOCALAPPDATA%\HiveMind`, or next to the exe in portable mode. The master key,
store keys, ciphers and journal format are built. The stores that use them arrive in phases 1-3.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A planted or swapped key file or store makes HiveMind trust attacker-made data | The key file records its protector ID, and a mismatch is refused. Each store has its own key (HKDF-SHA256), and AES-256-GCM authenticates every record and chunk. A key file that can't be read is never replaced (R25) | spec 7.9; R25 | 0 (built) | `MasterKeyStoreTests.LoadOrCreate_DifferentProtectorId_Throws`, `MasterKeyStoreTests.LoadOrCreate_CorruptFile_ThrowsAndLeavesFileUntouched`, `KeyDerivationTests.DeriveStoreKey_EachStore_IsDistinct` |
| T | Encrypted files or the journal are edited, reordered or truncated. Another local account reads or replaces a portable copy's settings, favorites or session, or plants a junction in their place | Streams put each chunk's index and a final flag in its associated data. A journal record's associated data binds its header to its body, inside a SHA-256 chain. Verify reports the first bad record, and a torn tail is refused for append (R33). Gap: removing whole records from the end (OR16). Portable mode creates the user's folder with a protected DACL for the user, SYSTEM and Administrators, and refuses a link, another owner (of the folder or of anything in it), or a folder it can't lock, falling back to %LOCALAPPDATA%. FAT and exFAT keep no ACLs (OR19) | spec 7.9, spec 7.10; R33; R155 | 0 (built): the streams and the journal; 1 (built): the portable folder | `StreamCipherTests.Decrypt_TruncatedAtChunkBoundary_Throws`, `StreamCipherTests.Decrypt_SwappedChunks_Throws`, `JournalVerifierTests.Verify_FlippedBodyByte_ReportsHashMismatchAtSequence2`, `JournalVerifierTests.Verify_TruncatedTail_ReportsLastGoodRecord`, `JournalVerifierTests.OpenForAppend_TruncatedTail_Throws`, `JournalWriterReaderTests.DecryptBody_MovedToAnotherRecord_Throws`, `PortableDataFolderTests.Secure_NewFolder_IsCreatedLockedToTheUserSystemAndAdministrators`, `PortableDataFolderTests.Secure_ExistingFolderThatInheritsAGrantToOthers_IsLockedDown`, `PortableDataFolderTests.Secure_ExistingFolderHoldsAJunction_IsRefused_AndItsTargetIsUntouched` |
| R | The user, or malware running as the user, rewrites the per-user journal to hide an action | The per-user journal can't stop its own owner. Privileged actions are also in the broker-owned machine journal and the Event Log, with hash anchors a standard user can't erase | spec 7.10 | planned (phase 1) | none yet (phase 1) |
| I | The store is stolen (backup, sync, a lost disk), or another local user reads it | The master key is wrapped with DPAPI CurrentUser. Store keys are derived with HKDF-SHA256, and data is encrypted with AES-256-GCM under profile ACLs. Exports use PBKDF2 (at least 600,000 iterations) or CMS. Only journal headers are plaintext. Same-user malware can still unwrap the key through DPAPI | spec 7.9, spec 7.10 | 0 (built) | `DpapiKeyProtectorTests.CurrentUser_ProtectThenUnprotect_RoundTrips`, `DpapiKeyProtectorTests.Unprotect_TamperedBlob_ThrowsCryptographicException`, `PassphraseKeyWrapTests.Wrap_IterationsBelowMinimum_Throws`, `JournalWriterReaderTests.DecryptBody_WrongKey_Throws` |
| D | A corrupt key file, a crafted file, or a second writer makes data unusable or exhausts memory | An unreadable key raises MasterKeyUnavailable and is never replaced (R25). Lengths are checked before allocation (R33), and a stream allocates at most about 32 MiB before its first tag (R30). Bodies and SIDs have size limits. One writer per journal on Windows (R34). Unicode and long paths work | spec 7.9; R25, R30, R33, R34 | 0 (built) | `MasterKeyStoreTests.LoadOrCreate_UnprotectFails_ThrowsMasterKeyUnavailable`, `StreamCipherTests.Decrypt_TamperedHeaderChunkSize_Throws`, `JournalWriterReaderTests.Append_BodyOver16MiB_ThrowsArgumentException`, `MasterKeyStoreTests.LoadOrCreate_FileLockedByAnotherHandle_ThrowsAndLeavesFileUntouched`, `MasterKeyStoreTests.LoadOrCreate_LongPath_Works`, `JournalWriterReaderTests.Journal_LongUnicodePath_Works` |
| E | Stored content becomes a route to elevation, for example a planted draft | Nothing in the store runs as code. A draft comes back as a changeset, and is previewed and validated again before the broker sees it | spec 7.4, spec 7.9 | planned (phase 1) | none yet (phase 1) |

### E7. The machine audit store and Event Log

The broker-owned journal under `%ProgramData%\HiveMind\Audit` (SYSTEM and Administrators only), plus
Event Log entries: the Application log under the source "HiveMind" in phase 1, and a dedicated
`HiveMind/Audit` channel in phase 4.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | Another process writes fake "HiveMind" entries to the Application log | Phase 1 writes summaries only, plus hash anchors that must match the machine journal. Phase 4 adds an admin-only `HiveMind/Audit` channel. Gap: OR17 | spec 7.10 | planned (phase 1), planned (phase 4) | none yet (phases 1 and 4) |
| T | Medium-IL code edits or deletes the machine journal, or squats `%ProgramData%\HiveMind` first (a loose ACL, a junction) | Only the broker writes the folder, which only SYSTEM and Administrators may touch. Segments are hash-chained and anchored in the Event Log. Proposed: create the folder with a protected DACL, and refuse one with the wrong owner, a loose ACL or a reparse point (OR5) | spec 7.9, spec 7.10, spec 7.1 | 0 (built): the chain format; planned (phase 1): the store | `JournalVerifierTests.Verify_EditedPreviousHash_ReportsBrokenChain`, `JournalWriterReaderTests.Create_WithPreviousSegmentHash_FirstRecordLinksToIt` |
| R | An admin clears the Event Log or deletes the machine journal | Nothing is deleted automatically: at 1 GB, HiveMind offers to archive. Windows records the clearing of a log. A malicious admin is out of scope; event forwarding becomes possible with the phase 4 channel | spec 7.10 | planned (phase 1) | none yet (phase 1) |
| I | Audit records expose changed values to anyone who can read the Application log | The Event Log gets summaries only. Bodies are encrypted under the machine key (DPAPI LocalMachine plus the folder ACL; DPAPI-NG group protection in phase 4), and verbose audit is off by default. Gap: OR18 | spec 7.9, spec 7.10 | 0 (built): the LocalMachine protector; planned (phase 1): the store | `DpapiKeyProtectorTests.LocalMachine_ProtectThenUnprotect_RoundTrips`, `DpapiKeyProtectorTests.Ids_AreDpapiUserAndDpapiMachine` |
| D | The disk or the log fills up, or a damaged segment stops the broker | The archive offer at 1 GB. A faulted writer throws until it's reopened, and the next open or verify finds the damage (R36, OR13). Each session starts a new segment | spec 7.10; R36 | 0 (built): append and continue; planned (phase 1): archive | `JournalWriterReaderTests.OpenForAppend_ContinuesSequenceAndChain`, `JournalVerifierTests.OpenForAppend_TruncatedTail_Throws` |
| E | The elevated broker's writes are redirected through a link to a file it shouldn't touch (the arbitrary-file-write class) | As for T: a protected DACL, an owner check, and no following of reparse points under the audit folder (OR5) | spec 7.9 | planned (phase 1) | none yet (phase 1) |

### E8. Hive working copies

Offline hive documents (spec 7.7, phase 2), and the tracked legacy Load Hive (OFF-04, phase 1).

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A crafted hive poses as a user's `NTUSER.DAT`, or a file is swapped between copy and load | HiveMind loads a private working copy with RegLoadAppKey, never the original. Forensics mode hashes the evidence (phase 5) | spec 7.7 | planned (phase 2) | none yet (phase 2) |
| T | Another process tampers with an open working copy, or the original is swapped at save | The working copy gets an owner-only ACL, is deleted on close and is swept at startup. Save is flush, unload, verify, then replace with a `.bak` kept, or RegSaveKeyEx through the broker | spec 7.7, spec 7.9 | planned (phase 2) | none yet (phase 2) |
| R | Hive loads and saves happen without a record | Legacy Load Hive is tracked and journaled, and so are saves | spec 7.7, spec 7.10 | planned (phase 1), planned (phase 2) | none yet (phases 1 and 2) |
| I | Working copies are one of spec 7.9's two plaintext exceptions; one left on disk exposes secrets | An owner-only ACL, deletion on close, and a sweep at startup. The offline view leaves out SAM and SECURITY | spec 7.9, spec 7.7, spec 8.4 | planned (phase 2) | none yet (phase 2) |
| D | A malformed hive crashes the parser, or a hive left loaded locks a user's profile | The kernel loads app hives into a private namespace. HiveMind prompts to unload, warns about `NTUSER.DAT`, and fuzzes the hive parser | spec 7.7, spec 12.2 | planned (phase 2) | none yet (phase 2) |
| E | A crafted hive is used to escalate when it's handled with the broker's rights | Viewing uses RegLoadAppKey, which needs no admin rights. Privileged saves go only through the broker's fixed command, and SAM, SECURITY and SYSTEM are never saved | spec 7.7, spec 8.2 | planned (phase 2) | none yet (phase 2) |

### E9. Knowledge packs

YAML validated against a JSON Schema, shipped as a folder or a signed `.hmpack`. The starter pack
arrives in phase 1, team and community packs in phase 2, and enterprise allowlists in phase 4.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A pack poses as a trusted publisher | A signed pack shows its publisher; an unsigned one shows "unverified". A shared certificate counts only together with the pack's identity and hash. Catalog lookup is by SHA-256 only (R56, OR22). Enterprises can restrict sources (phase 4) | spec 7.6, spec 8.3; R56 | planned (phase 2) | none yet (phase 2) |
| T | A pack is modified after it was signed | The pack loader verifies the signature and catalog hash, then validates the schema | spec 8.3, spec 7.6 | planned (phase 2) | none yet (phase 2) |
| R | No one can tell which pack advised a change | Pack loads are logged with identity and signature, and changesets cite their source | spec 7.10, spec 8.1 | planned (phase 1) | none yet (phase 1) |
| I | A pack leaks data through remote references or links | Packs are data and never run code. HiveMind makes no network calls of its own, and sensitive values are masked | spec 7.6, spec 8.4, spec 12.4 | planned (phase 1) | none yet (phase 1) |
| D | Huge or hostile YAML (alias expansion, deep nesting) hangs the App | Schema validation, parser limits, and fuzzing of the pack parser | spec 7.6, spec 12.2 | planned (phase 1) | none yet (phase 1) |
| E | A pack presents an escalation (a weakened service ACL, a persistence key) as a harmless tweak | Pack suggestions go through staging and risk rules like any other change. Trust levels, and cited sources | spec 7.6, spec 8.1 | planned (phase 1) | none yet (phase 1) |

### E10. Plugins

Internal from phase 1, with a public SDK in phase 4. Each plugin gets its own AssemblyLoadContext
in the App or the worker, never in the broker.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A plugin claims a trusted publisher | By default only signed plugins from trusted publishers load. A shared certificate (such as SignPath Foundation's) counts only together with the plugin's identity and hash | spec 7.12, spec 8.3 | planned (phase 1) | none yet (phase 1) |
| T | A plugin file is replaced after it was checked (as in R61 item 2) | Verified at load (signature, then catalog SHA-256), from a protected per-machine install. OR1 applies here too | spec 8.3, spec 7.12; R61 | planned (phase 1) | none yet (phase 1) |
| R | No one can tell which plugin acted | Plugin loads are journaled with identity and signature | spec 7.10 | planned (phase 1) | none yet (phase 1) |
| I | A plugin reads decrypted data the App holds, or sends it out | An AssemblyLoadContext isn't a security boundary: plugins have the user's rights. Controls are the signed-publisher policy, the capability manifest and enterprise lockdown (phase 4). This is accepted | spec 7.12, spec 8.1 | planned (phase 1) | none yet (phase 1) |
| D | A plugin crashes or hangs the App | Each has its own unloadable context, and can be switched off or moved to the worker process | spec 7.12 | planned (phase 1) | none yet (phase 1) |
| E | A plugin reaches the broker | Plugins never load in the broker. But a plugin in the App shares the App's verified pipe session (OR7) | spec 7.12, spec 7.1 | planned (phase 1) | none yet (phase 1) |

### E11. The remote worker with WinRM/SSH

Classic RegConnectRegistry arrives in phase 2. `HiveMind.Remote.exe`, an unelevated worker that uses
the PowerShell SDK over WinRM or SSH, arrives in phase 4.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | HiveMind connects to a rogue host (spoofed name, man in the middle), or the far end fakes results | Kerberos or Negotiate mutual authentication, or WinRM over HTTPS. SSH host keys. Never CredSSP | spec 7.11, spec 8.1 | planned (phase 4) | none yet (phase 4) |
| T | Commands are altered, or made to run more than intended on the far end | Commands are readable and never encoded. An optional JEA endpoint limits them. Changesets carry per-host preconditions, and fleet changes go out in waves with a canary, thresholds and rollback bundles | spec 7.11, spec 8.2 | planned (phase 4) | none yet (phase 4) |
| R | A fleet change leaves no record of who changed what, and where | Per-host journal entries. Starting RemoteRegistry is opt-in and journaled (phase 2), and every wave is recorded | spec 7.11, spec 7.10 | planned (phase 2) | none yet (phase 2) |
| I | Credentials are exposed (delegation, stored passwords), or data in transit | Kerberos by default and no CredSSP. No stored passwords unless the user opts into Credential Manager. WinRM message encryption | spec 7.11, spec 8.1 | planned (phase 4) | none yet (phase 4) |
| D | A bad wave breaks the fleet, or a host hangs | Canary, thresholds, automatic stop and rollback bundles. The RemoteRegistry service is put back the way it was found | spec 7.11 | planned (phase 4) | none yet (phase 4) |
| E | The worker runs elevated, or becomes a tool for moving between machines | It runs unelevated, with the user's own remote rights. JEA can narrow an admin's rights further. Commands run in-process through the PowerShell SDK, never through a shell or encoded command line, and `Process.Start` is banned in product code | spec 7.1, spec 7.11, spec 8.2 | 0 (built): the `Process.Start` ban; planned (phase 4): the worker | `BannedSymbolsPolicyTests.BannedSymbols_ContainsRequiredEntry` |

### E12. The build and release pipeline (GitHub Actions, SignPath)

The CI workflow and the release workflow (`.github/workflows/release.yml`) exist now. The release
workflow runs as a dry run, signed with a throwaway dev certificate, unless a `v*` tag is pushed or
the owner starts it by hand with `dry_run` set to false. SignPath signs nothing until the project
is approved. The first release follows Phase 1's first milestone (R145, which amends R75) and
ships unsigned, with checksums and attestations, and the releases after it are signed once SignPath
approves the project (R89). The release workflow's unsigned mode for that first release isn't
built yet; it comes with release preparation. The rows below say what's built today.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A forged contributor, or a fork pull request, gets code into `main` or into a signed release | The `main` ruleset (R46): a pull request, the required checks from Actions only, no bypass, no force push. MFA. Sign-off lines are checked on fork pull requests. The signing policy names the roles that may approve a release | spec 12.3, spec 8.3; R46 | 0 (built) | CI: "Check Signed-off-by lines", `GovernancePolicyTests.CodeSigningPolicy_ContainsExactAttributionLine` |
| T | A dependency, an action or the build itself is tampered with | Lock files restored with `--locked-mode`. Actions pinned by full SHA, `persist-credentials: false`, workflow permissions `contents: read`. Dependabot security updates. The build machine is checked before the build. The licence gate checks every package the shipped projects restore, and a package without an allowed SPDX expression needs a reviewed override pinned to its version (R70). The forbidden-binary scan checks both publish folders, and proves that no file from a build-only package ships (R41) | spec 8.3, spec 12.3 | 0 (built) | CI: "Restore", CI: "Check the build machine", CI: "License gate, notices and SBOM", `ProgramTests.CheckPackages_Violation_ReturnsOne`, `ProgramTests.CheckArtifacts_ForbiddenBinary_ReturnsOne` |
| R | No one can prove which source produced a binary | Deterministic builds with ContinuousIntegrationBuild in Actions, SourceLink and embedded untracked sources. A CycloneDX SBOM for the App and the broker from every CI build. The release workflow writes SHA-256 checksums for every release zip and, from the public repository, a build provenance attestation for each; neither has run, since nothing is released yet (R75). Gap: no build is compared with a rebuild yet (OR25) | spec 8.3, spec 12.3 | 0 (built): the SBOM, the checksums and the attestations | CI: "License gate, notices and SBOM", Release: "Checksums", Release: "Attest the build provenance" |
| I | Signing keys or tokens leak from CI | No secrets in CI today. The release workflow names one, `SIGNPATH_API_TOKEN`, which isn't set yet and reaches only its SignPath steps, which dry runs skip. Dev certificates are made non-exportable on throwaway runners (R55). SignPath holds the release key, which never reaches the repository or a runner. Secret scanning and push protection are on (R46). The fork-only DCO job is read-only and passes pull request data through the environment | spec 8.3; R46, R55 | 0 (built) | CI: "Dev certificate (PowerShell 7)", CI: "Check Signed-off-by lines" |
| D | CI is down, or SignPath approval is withheld, and no release can ship | CI builds stay internal. Today no binary release can ship without SignPath. Under R89, SignPath's approval no longer holds back the first release: it ships unsigned, through a separate unsigned mode built during release preparation, which still runs the `OWNER-TODO` check, the checksums and the attestations. The release workflow defaults to a dry run, so it can be exercised without publishing: a branch push, a pull request and a manual run with the default input sign with a throwaway dev certificate and skip the publish job. Only a `v*` tag push, or a manual run with `dry_run` set to false, reaches SignPath and the publish job | spec 8.3, spec 12.3; R89 | 0 (built) | Release: "Decide the release mode", Release: "Dev-sign the binaries (dry run)", Release: "Dev-sign the catalog (dry run)" |
| E | A workflow run gains write access, or gets attacker code signed | Pull requests get read-only tokens. Fork code runs under `pull_request`, never `pull_request_target`. The release workflow grants nothing at its top level, and only its publish job gets `contents: write`, `id-token` and attestation permissions. Today the release refuses unsigned output: its real signing path stops before SignPath unless SignPath is configured, and fails unless every first-party file and the catalog carry a valid SignPath Foundation signature. Its build job fails, in dry runs too, if any tracked file holds an `OWNER-TODO` HTML comment marker (R44). SignPath approves each signed release. Planned (R89): a separate unsigned mode for the first release, chosen explicitly, that skips the SignPath steps and the SignPath signature check, keeps the `OWNER-TODO` check, the checksums and the attestations, and marks the release as unsigned. The SignPath path stays as it is. An unsigned build never elevates, because the peer verifier is unchanged | spec 12.3, spec 8.3; R44, R89 | 0 (built) | CI: "Check the SignPath guard", CI: "Check the OWNER-TODO guard", Release: "Check SignPath is configured", Release: "Verify the SignPath signatures", Release: "Check for OWNER-TODO markers" |

### E13. Distribution channels

GitHub Releases. Then the portable ZIP (phase 1), MSIX (phase 2), and MSI and winget (phase 5).
There's no silent self-update.

| STRIDE | Threat | Mitigation | Spec | Phase | Verification |
|---|---|---|---|---|---|
| S | A fake download site, or a look-alike package listing | Releases come only from the repository's GitHub Releases, with checksums and attestations, and are signed under the published code signing policy from the first signed release on. The first release ships unsigned (R89, OR32), and its notes say how to check a download. The winget manifest points at those assets | spec 12.3, spec 8.3; R89 | 0 (built): the published policy and the release workflow, which publishes only as a draft for the owner to review; no release exists yet (R75) | `GovernancePolicyTests.CodeSigningPolicy_ContainsExactAttributionLine`, `GovernancePolicyTests.Readme_LinksGovernanceDocument`, Release: "Create the draft release" |
| T | A release file is altered in transit, on the host, or after extraction | Authenticode on every PE file, and a signed catalog listing every file, which HiveMind checks at run time. Checksums and attestations. Per-machine installs under Program Files. A user-writable install leaves a gap (OR1). The first release is unsigned (R89): checksums and attestations are its only checks, so an altered copy is caught only by a user who checks it, and its build never elevates (OR32) | spec 8.3, spec 12.3; R61, R89 | 0 (built): the dev-signed chain | CI: "Sign win-x64 and its catalog (PowerShell 7)", CI: "Verify signatures and catalogs" |
| R | A user can't tell whether a binary came from the project | SemVer tags, the SBOM and attestations, and, from the first signed release on, the signed catalog (R89). The release workflow accepts only a `vMAJOR.MINOR.PATCH` tag, with an optional pre-release label | spec 12.3; R89 | 0 (built): the SBOM, from every CI build, and the release workflow's tag check and attestations | CI: "License gate, notices and SBOM", Release: "Decide the release mode", Release: "Attest the build provenance" |
| I | The installed product reports on its users (update checks, telemetry) | No telemetry, no phoning home, no silent self-update. Updating is the user's choice | spec 12.3, spec 12.4, spec 8.2 | planned (phase 1) | none yet (phase 1, from the first release) |
| D | Defender or another security product blocks HiveMind, so users can't install or run it | EDR-conscious design: documented APIs, no LOLBins, no injection (spec 8.2). The Defender release gate (`eng/release-gate`) runs on Windows 11 and Windows Server 2025 VMs before each release, under the release checklist in `docs/release/release-process.md`, and any detection blocks the release. The harness is built; each run happens at release time | spec 8.2 | 0 (built): the analyzers, and the gate's harness, whose test mode CI runs on every build. The gate itself runs at each release | `BannedNativeApiAnalyzerTests.DllImport_EntryPointAlias_ReportsHM0001`, CI: "Defender gate test mode (PowerShell 7)", CI: "Defender gate test mode (Windows PowerShell 5.1)" |
| E | An installer or update path runs attacker code elevated, for example a DLL planted next to a downloaded installer | No self-update. MSIX installs to a protected location (phase 2). Proposed for the MSI (phase 5): no custom actions that load from the download folder. A portable ZIP must not elevate from a user-writable folder (OR1). An unsigned build, such as the first release, never elevates at all (R89) | spec 12.3, spec 8.1; R89 | planned (phase 1), planned (phase 2), planned (phase 5) | none yet (phases 1, 2 and 5) |

## Abuse cases

### AC1. A malicious `.reg` file

- **Attacker and goal:** someone sends a `.reg` file that switches off a defence, adds an autorun,
  or weakens an ACL. They hope the user opens it in HiveMind and applies it.
- **What stops it:**
  - There is no silent merge (X-06). A `.reg` file is parsed into a changeset and shown as a staged
    diff against the live registry, with risk rules, before anything is written (SAFE-05,
    phase 1; spec 7.4).
  - Constructs the parser doesn't support are flagged, never guessed at.
  - Writes to HKLM need the broker, so the user has to approve UAC. Tamper-protected keys are
    respected, and the change is journaled (spec 7.10).
  - The optional default `.reg` handler always previews first (OFF-01, phase 2).
  - The parser is fuzzed (spec 12.2).
- **Residual risk, and who owns it:** a user who reads the diff and approves a harmful change
  anyway; parser bugs found before fuzzing starts. Owners: phase 1 (SAFE-05) and phase 2
  (OFF-01).

### AC2. A malicious pack

- **Attacker and goal:** someone publishes a community pack with misleading guidance or a parser
  bomb, or signs it with a certificate many projects share, to borrow trust.
- **What stops it:**
  - Packs are data and never run code. They're validated against a JSON Schema (spec 7.6).
  - Signed packs show their publisher, and unsigned ones show "unverified". A shared certificate
    counts only together with the pack's identity and hash, and catalog lookup is by SHA-256 only
    (spec 8.3; R56).
  - Every suggestion is staged and risk-rated like any other change, and cites its source
    (spec 8.1).
  - Enterprises can restrict pack sources (phase 4).
- **Residual risk, and who owns it:** guidance that is wrong but valid, and trust levels that
  depend on the user's judgement. Owners: phase 1 (starter pack), phase 2 (GUIDE-08), phase 4
  (ENT-03).

### AC3. A malicious `hivemind://` link

- **Attacker and goal:** a web page or document carries a link meant to make HiveMind apply a
  change, open a hostile file, or pass options to the App.
- **What stops it:**
  - Links only navigate (NAV-12, phase 2; spec 8.1). They never edit, stage or apply.
  - Proposed for phase 2: parse the link strictly into a key path, and accept no file paths or
    command-line options from it.
  - A process started by a link handler gets a working directory the caller chose. The hardening
    removes the current directory from the search path once `Main` runs (R39), but the Windows
    App SDK initializer's dependencies resolve before that (R52, OR3).
- **Residual risk, and who owns it:** navigation used as social engineering ("this key is wrong,
  fix it"). Owner: phase 2.

### AC4. Malware launching the broker

- **Attacker and goal:** malware running as the user at medium integrity wants admin-level
  registry writes through HiveMind.
- **Paths, and what stops each one:**
  1. **It starts the broker itself.** The broker requires administrator rights, so UAC prompts.
     If the user approves, the malware still has to connect over the pipe, and the broker refuses
     any client that isn't HiveMind's own signed, catalogued App in its install folder (spec 7.1,
     spec 8.3; `PeerVerifierTests`).
  2. **It drives the genuine App** through UI automation, or code running in the App's process. It
     then inherits the App's verified session. UAC isn't a boundary against same-user code on the
     same desktop. Limits: the fixed command set, journaling, the idle timeout and "Drop admin
     rights" (OR8, accepted).
  3. **It plants a DLL in a user-writable install folder**, which the elevated broker loads, since
     R39 keeps the application folder in the search path (OR1).
  4. **It sets environment variables** that steer how the elevated runtime starts (OR4).
  5. **It swaps the broker** between the App's check and the launch (R61 item 2, OR1).
- **Residual risk, and who owns it:** path 2 is accepted. Paths 3-5 are open risks owned by
  phase 1, which builds the launch path (PRIV-01).

### AC5. A rogue plugin

- **Attacker and goal:** a plugin signed with a widely shared certificate, or a trusted
  publisher's compromised update, reads decrypted values or drives the broker.
- **What stops it:**
  - Only plugins from trusted publishers load. A shared certificate counts only together with the
    plugin's identity and hash (spec 7.12).
  - Plugins never load in the broker. Loads are journaled with identity and signature
    (spec 7.10), and enterprises can lock plugins down (phase 4).
- **Residual risk, and who owns it:** a plugin in the App runs with the user's rights and can use
  the App's broker session (OR7). Owners: phase 1, and phase 4 for the public SDK.

### AC6. A compromised dependency

- **Attacker and goal:** a NuGet package or GitHub Action turns malicious, through a typosquat or a
  maintainer takeover, and runs in the build or ships in the product.
- **What stops it:**
  - Central package versions with lock files, restored with `--locked-mode`.
  - Actions pinned by full SHA.
  - Dependabot changes arrive as pull requests, which go through the required checks.
  - The licence gate, notices and forbidden-binary scan, and an SBOM (spec 8.3;
    CI: "License gate, notices and SBOM"). The gate checks the packages that src/HiveMind.App,
    Broker, Core and Interop restore; benchmarks, tests and tools are dev-only and never ship
    (R66). A package without an allowed SPDX expression needs a reviewed override pinned to its
    version (R70), and no file from a build-only package may reach a publish folder (R41).
  - HM0001 and RS0030 apply only to HiveMind's own source, not to dependencies, so a dependency is
    trusted code once it's admitted.
- **Residual risk, and who owns it:** a malicious update that a reviewer approves. Build-time code
  in packages (MSBuild targets, analyzers) runs on CI runners. R54's unused WebView2 still ships
  in the publish folder: its licence is BSD-3-Clause (an R70 override), and it stays by the
  owner's choice (OR29). Owners: every phase that adds a package, whose new overrides are
  reviewed again.

### AC7. A compromised CI run

- **Attacker and goal:** an attacker gets code running in a CI job, through a malicious pull
  request or a compromised action, to steal tokens or get their code signed.
- **What stops it:**
  - CI runs with `contents: read`, no secrets and `persist-credentials: false`. Fork code runs
    under `pull_request`, and actions are pinned (spec 12.3).
  - A dev certificate is made fresh and non-exportable on a throwaway runner, and is trusted only
    there (R55).
  - SignPath signs only through the release workflow (`.github/workflows/release.yml`), with
    approval per release (spec 8.3). Branch pushes, pull requests and manual runs with the default
    input are dry runs: they sign with a throwaway dev certificate and never reach SignPath or the
    publish job.
  - The release refuses unsigned output and `OWNER-TODO` comment markers (R44), and attestations
    tie each release zip to the workflow run that built it. The first release is the planned
    exception (R89): a separate unsigned mode, not built yet, publishes it unsigned on purpose,
    but still refuses `OWNER-TODO` markers and still writes the checksums and attestations.
- **Residual risk, and who owns it:** a malicious change that gets merged to `main` reaches a
  signing request, so the owner's SignPath approval is the last check. The unsigned first release
  has no signing request, so there the owner's review of the draft before publishing it is the
  last check (R89). The repository settings aren't re-checked automatically (OR27). Owner: the
  owner, who approves each signing request and publishes each draft.

### AC8. A stolen journal file

- **Attacker and goal:** someone copies a journal from a backup, a sync folder or a lost disk, to
  learn what was changed and what the values were.
- **What they get:**
  - **Per-user journal:**
    - The plaintext headers: sequence, UTC time, action, actor SID, elevation flag and hashes.
      This is by design (spec 7.10;
      `JournalWriterReaderTests.Header_ActionSidAndTimeReadableWithoutKey`).
    - The bodies are AES-256-GCM under a store key derived from the master key, which DPAPI wraps
      with the user's credentials. Without those, the bodies stay sealed
      (`JournalWriterReaderTests.DecryptBody_WrongKey_Throws`).
  - **Machine journal:** its bodies use the DPAPI LocalMachine key. Anyone holding a full image of
    the system disk can unwrap that offline, so disk encryption is the real control (OR18).
- **Residual risk, and who owns it:** header metadata, and machine-journal bodies from an
  unencrypted disk image. Owners: phase 1 (machine journal), phase 4 (DPAPI-NG).

## Open risks

Each risk is accepted or left open on purpose, with the phase that owns it. "Accepted" means
nothing more is planned.

| ID | Risk | Source | Owner | Plan |
|---|---|---|---|---|
| OR1 | **Verify, then launch.** `Verify` closes its handles before it returns, so a writer to the install folder can swap the broker, or a DLL it loads, between the check and the launch | R61 item 2; R39, R52, R84; spec 8.1, spec 8.3 | Phase 1 (PRIV-01, the launch path) | Confirmed (R84). Program Files or MSIX: accept the gap, after an ACL check. User-writable: never elevate. Detail below |
| OR2 | The Windows App SDK initializer runs before `Main` and before the hardening. It loads `Microsoft.WindowsAppRuntime.dll` from the app folder, and that DLL's dependencies resolve in the default search order | R52; spec 8.1 | Phase 1 | Accepted for the App, which runs at the user's level. Phase 1 lists the DLL's imports and confirms each one resolves from System32 or the app folder |
| OR3 | Before the hardening, the default search order includes the current directory and PATH. A link or file-association launch sets the current directory (AC3) | R52, R39; spec 8.1 | Phase 1, phase 2 (links) | Same import audit as OR2. Proposed: the handler registration starts the App with a fixed working directory |
| OR4 | Environment-driven runtime configuration reaching the elevated broker: startup hooks, profiler variables and other `DOTNET_*` settings (the T1574.012 class). The user's environment is writable at medium IL. The broker must also never trust the inherited `MICROSOFT_WINDOWSAPPRUNTIME_*` variables | R52; spec 8.1, spec 8.2 | Phase 1 | Proposed: turn off startup-hook support in the broker. Evaluate the runtime's other environment knobs, and have the broker refuse to run when they're set |
| OR5 | `%ProgramData%\HiveMind` is squatted before the broker first runs: a pre-made folder with a loose ACL, or a junction | spec 7.9, spec 7.10 | Phase 1 | Create the folder with a protected DACL. Check owner, ACL and reparse points on every start, and refuse and report on a mismatch |
| OR6 | Pipe squatting: a medium-IL process creates the broker's pipe first and poses as the broker | spec 7.1 | Phase 1 | Proposed, not yet in the spec: a random name, FILE_FLAG_FIRST_PIPE_INSTANCE and PIPE_REJECT_REMOTE_CLIENTS. The App checks the server's process ID, image and elevation before sending anything |
| OR7 | A plugin in the App shares the App's verified pipe session with the broker | spec 7.12, spec 7.1 | Phase 1 | An option to host plugins in a worker with no pipe access. Decide before the internal plugin interfaces settle |
| OR8 | Same-user malware driving the genuine App, by automation or by running code inside it, inherits its broker session | spec 7.1, spec 8.1 | Phase 1 | Accepted, because it's inherent to UAC. Limited by the fixed command set, journaling, the idle timeout and "Drop admin rights" |
| OR9 | No revocation check (`WTD_REVOCATION_CHECK_NONE`, no network). A revoked signing certificate still verifies | R61 item 3, R59; spec 8.3 | Phase 1 | Accepted for an offline-first tool. The catalog limits which files pass. Revisit if SignPath revokes a key |
| OR10 | `CertGetNameString` returns the first common name, and the release signer's name is shared by many projects. UAC shows only that name | R61 item 4; spec 8.3 | Phase 1 | Accepted. The catalog membership check (SHA-256, R56) is the control, and the App, not the user, decides what to launch |
| OR11 | A junction used as the install folder resolves to its target and passes; only a junction inside the folder fails | R61 item 5; spec 8.3 | Phase 1 | OR1's ACL check runs on the resolved final path, so an admin-only check can't be fooled by a junction (`PeerVerifierTests.PeerReachedThroughJunction_FailsNotInInstallDirectory` covers the inner case) |
| OR12 | Sharing violation (error 32) from an updater or antivirus makes `Verify` refuse the genuine peer now and then | R61 item 1; spec 8.3 | Phase 1 | The caller sets a short, bounded retry and shows an InfoBar. It never falls back to trusting the file |
| OR13 | The faulted-writer path has no unit test. The next `OpenForAppend` or `Verify` catches the damage | R36; spec 7.10 | Phase 1 | Add a test before the broker writes the machine journal |
| OR14 | Cache-only chain building could fail closed on a SignPath-signed build if an intermediate isn't cached. That loses the feature, not security | R59, R89; spec 8.3 | The owner, at the first signed release (the first release ships unsigned, R89) | The release-checklist item "OR14: the first signed build on a clean machine" in `docs/release/release-process.md`: verify the first SignPath-signed build on a clean machine, such as one of the Defender release gate's VMs (the "Defender release gate" section of that page) restored to its clean snapshot |
| OR15 | On ARM64 nothing runs past the signature check: not the signer, catalog signature or catalog lookup | R60; spec 8.3 | The phase that ships ARM64 (phase 1, UX-09) | Add a signed ARM64 smoke check |
| OR16 | Removing whole records from the end of the per-user journal leaves a valid, shorter journal, and same-user code can rewrite its own journal | spec 7.10; R33 | Phase 1 | Event Log anchors and the machine journal catch it for privileged actions |
| OR17 | Any process can write Application log entries under the "HiveMind" source, and the log is broadly readable | spec 7.10 | Phase 4 | Phase 1 writes summaries only. Phase 4's admin-only `HiveMind/Audit` channel replaces it |
| OR18 | Any local process, or anyone with a full disk image, can unwrap DPAPI LocalMachine, so the folder ACL is the real control on the machine journal | spec 7.9 | Phase 4 | DPAPI-NG group protection (ENT-04). Document disk encryption as the control for stolen disks |
| OR19 | Portable mode on FAT or exFAT media has no ACLs, so the per-user store relies on encryption alone | spec 7.9 | Phase 1 | Detect the file system and warn. Never elevate from portable media (OR1) |
| OR20 | Signing and trust are proven only in CI. The per-user dev-certificate path has never run, and dev signatures are untimestamped, so they stop validating after a year | R5, R58; spec 8.3 | Phase 0 wrap-up | The owner tries the per-user path once, on a machine of their choice |
| OR21 | Stream decryption can allocate up to about 32 MiB before the first chunk authenticates. This is denial of service against the user's own store | R30; spec 7.9 | Accepted | Anyone who can write the store can already delete it. HiveMind's own streams use 64 KiB chunks |
| OR22 | Later pack and plugin loaders could reintroduce a SHA-1 catalog lookup, because the catalog also carries SHA-1 entries | R56; spec 8.3 | Phase 1, phase 2 | Those loaders reuse the SHA-256-only lookup |
| OR23 | The single-writer rule is enforced only on Windows (FileShare is advisory on Linux) | R34; spec 7.10 | Accepted | Linux runs tests only. The product is Windows-only |
| OR24 | `masterkey.bin.<guid>.tmp` can be left behind after a failed save. It holds only the protector's output, and nothing sweeps it | R29; spec 7.9 | Accepted | Revisit if the folder needs a startup sweep for other reasons (working copies, spec 7.9) |
| OR25 | Builds are set up to be deterministic, but nothing compares a rebuild with a release | spec 8.3 | A later phase | Add a rebuild-and-compare job once releases exist |
| OR26 | CodeQL is in spec 12.3's PR checks, but no Phase 0 task sets it up | R83; spec 12.3 | Resolved (R83) | CodeQL's default setup scans GitHub Actions, C# and JavaScript/TypeScript on pull requests to `main` and on pushes to it. It isn't a required check |
| OR27 | Repository security settings (R46) are applied by hand, and nothing re-checks them | R46, R68; spec 12.3 | The owner | Re-check the settings at each phase wrap-up. R68 settled the Dependabot question: `.github/dependabot.yml` stays, and version updates start when it reaches `main` |
| OR28 | On build 26100, the shell's start-up relies on C#/WinRT behaviour to preload the resource component. A new Windows App SDK component needs a UI test on a 26100+ runner | R51; spec 6.6 | Every phase that adds a component | CI: "UI smoke tests" runs on the hosted runner, and a new component adds its own launch test |
| OR29 | WebView2 ships in the publish folder though nothing uses it: attack surface and a licence question | R54, R70; spec 7.13 | Accepted (R70) | The licence is BSD-3-Clause, an R70 override pinned to 1.0.3719.77. WebView2 stays in the publish by the owner's choice, since stripping it risks breaking WinUI at run time. WebView2Loader.dll and Microsoft.Web.WebView2.Core.dll appear in the native list that CI: "License gate, notices and SBOM" prints for each publish folder |
| OR30 | Release blocked while any OWNER-TODO marker remains (the CoC and SECURITY.md contact markers) | R44, R74; spec 12.3 | Resolved (R74) | The owner published the project contact address, `hivemindregedit@protonmail.com`, and both markers are gone. The release workflow's build job still fails if an `OWNER-TODO` HTML comment marker comes back in any tracked file (`eng/release/Assert-NoOwnerTodo.ps1`) |
| OR31 | The notices from CI list each shipped package's licence and project, but not the full licence texts and copyright lines that MIT and BSD-3-Clause need when binaries are redistributed. The self-contained .NET runtime pack (MIT, with its own third-party notices) ships in every publish folder, but the restore's package list doesn't name it, so neither the notices nor the SBOMs list it | R76; spec 8.3 | Before the first release | The release notices carry every shipped package's licence text and copyright, the Windows App SDK licence terms, and the runtime pack's `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`. The release-checklist item "R76: full third-party notices" in `docs/release/release-process.md` holds the release until they do |
| OR32 | The first release ships unsigned (R89). Users can't check an Authenticode signature, SmartScreen warnings teach people to click through, and a repackaged copy hosted elsewhere is harder to spot | R89; spec 8.3 | The owner, until the first signed release | `SHA256SUMS` and a build provenance attestation for each zip, and release notes that say how to check both. Download only from the repository's GitHub Releases page. The build never elevates. The window stays short: the owner applies to SignPath on the day the first release is published, and the next release, or a point release of the same code, ships signed |

### OR1 in detail: verify, then launch (R61 item 2)

The App checks the broker with the peer verifier, then asks UAC to start it. `Verify` releases its
file handles before it returns. So in the window between the check and the moment Windows maps
the image, anyone who can write to the install folder can replace the broker. Two more facts make
this matter more than the exe alone:

- **The broker loads more than its exe.** It loads its runtime and other DLLs from the same folder.
  R39 keeps the application folder in the DLL search path, and the .NET host loads its runtime
  from there before `Main`. Checking the exe doesn't cover them.
- **R52's argument doesn't hold for the broker.** That argument is that anyone who can plant a DLL
  can already replace the exe. It holds for the App, which runs at the user's own level, but not
  for the broker. For the broker, a plant is a step from medium to high integrity, and the user
  sees a genuine-looking UAC prompt for HiveMind.

**For a Program Files or MSIX install, the gap is accepted.** Program Files and WindowsApps let
only Administrators, SYSTEM and TrustedInstaller write. Anyone who can swap the broker there
already holds the rights the broker would give them, so the gap gains them nothing. Location alone
isn't proof, though: a folder an administrator created elsewhere, such as at the root of the
system drive, can inherit write access for all authenticated users. So phase 1's launch path
should:

1. resolve the install folder's final path (closing R61 item 5's junction case)
2. confirm that no principal other than Administrators, SYSTEM and TrustedInstaller can write,
   delete, re-permission or take ownership of the folder, its files or the folders above it
3. confirm that nothing on that path is a reparse point
4. treat the install as user-writable if any of these checks fails

**For a user-writable install (the portable ZIP extracted under the profile, the Downloads folder,
removable media), the gap is real, and it can't be closed by checking more carefully.** Medium-IL
code can replace a DLL the broker will load after any check. Holding the verified exe open with
write and delete sharing denied, across the launch, narrows the window for the exe only. It
doesn't help with the DLLs. So phase 1 should:

1. refuse to start the broker from a folder that fails the admin-only check
2. say why in an InfoBar
3. offer read-only use, or a per-machine install, instead

This affects portable mode (UX-09) and spec 6.6's one-prompt flow. Decision R84 confirmed it on
2026-12-01, on the owner's go-ahead.

**The same folder question applies to elevated processes HiveMind doesn't start.** Spec 6.6 lets
the user run the App itself elevated, and spec 7.1 lets `hm.exe` and the module run privileged
operations in-process from an admin shell. Those processes load DLLs from their own folder too.
HiveMind can't refuse them, so phase 1 should at least warn when an elevated HiveMind process runs
from a folder that fails the admin-only check.

Until the launch path exists, nothing launches the broker, so the gap is not reachable today.
