# HiveMind

**A modern, safety-first Registry editor for Windows.**
Instant search, keys that explain themselves, and changes you can preview, audit and undo.

Published by Varangian Forge.

> **Status: Phase 0 (foundations) is done, and Phase 1 (v0.1, "Find & Understand") is under way.**
> The code so far is groundwork: the crypto and journal core, peer verification, the CI and
> license gates, and an empty app shell. There's nothing to use yet. The first release, a read-only
> pre-release, follows Phase 1's first milestone. Start with the
> [design spec](docs/superpowers/specs/2026-11-24-hivemind-design.md), the
> [competitive feature audit](docs/superpowers/specs/2026-11-24-hivemind-feature-audit.md) and the
> [Phase 1 plan](docs/superpowers/plans/2026-12-01-phase-1-overview.md).

## Why

`regedit` gives you no guidance about what a key does, and its search shows one hit at a time.
HiveMind starts from those two problems and adds everything else that people who live in the
registry need: Windows Server admins first, then power users, developers and incident responders.

## Pillars

1. **Find anything, fast.** One search box for keys, values, data and *meaning*. Results stream in
   as they're found, and once the encrypted index is built, search is instant.
2. **Every key explains itself.** Policy templates (ADMX), curated knowledge packs and live system
   context tell you what a value does, which values are allowed, how risky a change is, and what
   enforces it.
3. **Preview, apply, undo.** Every change is staged as a diff and applied all-or-nothing. Every
   change is journaled and can be reverted, even after a restart.
4. **Least privilege, built to be trusted by security tools.** The UI never runs elevated. Every
   binary is signed. HiveMind never borrows another process's token, and every action is logged.
5. **See what changed, and who changed it.** Compare, snapshots, per-key history and recording.
6. **Built for admins.** Offline hives, remote and fleet operations, every-user changes, and export
   as deployable code.

## Roadmap at a glance

| Phase | Theme | Highlights |
|---|---|---|
| 0 | Foundations | Signing pipeline, license gate, banned-API analyzer, crypto and audit core, threat model, UX mockups |
| 1 (v0.1) | Find & Understand | Fast streaming search, Inspector guidance (ADMX, starter pack, live context), staged changes, journal, elevated broker |
| 2 (v0.2) | Instant & Connected | Encrypted index, query language, search by meaning, knowledge packs, compare, snapshots, offline hives, export as code, CLI and PowerShell module |
| 3 (v0.3) | Observe & Secure | Recording with graceful fallback, settings discovery, per-key time travel, security lens, permissions studio |
| 4 (v0.4) | Scale | WinRM/SSH remoting, fleet compare/apply, every-user changes, baselines, HiveMind's own Group Policy templates, plugin SDK |
| 5 (v1.0) | Expert & Polish | Forensics mode, offline repair, opt-in AI explanations, localization, installers |

## Security posture (summary)

- Signed binaries, scripts, installers and official knowledge packs, checked again at runtime.
- No token borrowing, impersonation, injection or "Run as SYSTEM/TrustedInstaller" modes. This is
  enforced in CI with a banned-API analyzer.
- Every action goes to an encrypted, hash-chained journal. Privileged actions are also written to
  the Windows Event Log.
- Snapshots, captures, journals and the search index are encrypted at rest.
- The SAM and SECURITY hives are excluded by default everywhere.

## Get the code on your machine

Clone the repository from a terminal:

```powershell
gh repo clone cwgilgalad/HiveMind
```

or without the GitHub CLI:

```powershell
git clone https://github.com/cwgilgalad/HiveMind.git
```

To set up a machine, build and test, see [docs/development.md](docs/development.md).

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) first: it covers DCO sign-off, code standards and the
banned-API rules. Report security issues privately as [SECURITY.md](SECURITY.md) describes, never in
a public issue. Everyone taking part follows the [code of conduct](CODE_OF_CONDUCT.md).

## License

Apache License 2.0; see [LICENSE](LICENSE). Knowledge packs will be licensed separately under
CC BY 4.0.

## Code signing

Release binaries will be signed through SignPath Foundation's free program for open-source
projects. Signed releases will carry this line: *Free code signing provided by SignPath.io,
certificate by SignPath Foundation.* No binaries are published yet. The first release will ship
unsigned, with checksums and build attestations, and without admin edits: HiveMind's admin broker
accepts only a signed app, so an unsigned build never elevates. SignPath signing follows as soon
as SignPath approves the project (decision R89).
See the [code signing policy](CODE_SIGNING_POLICY.md) for roles, what gets signed and how to
verify a file.
