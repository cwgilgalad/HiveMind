# Code signing policy

Free code signing provided by SignPath.io, certificate by SignPath Foundation.

Release signing will go through SignPath Foundation's free program for open-source projects.
SignPath hasn't approved the project yet, and no release has been signed. SignPath asks for a
project that's already released, so HiveMind's first release ships unsigned, with SHA-256
checksums and GitHub build attestations. HiveMind's admin broker accepts only a signed app, so an
unsigned build never elevates, and that release browses, searches and edits only what the user can
already reach. The owner applies to SignPath on the day it's published, and signing follows as
soon as SignPath approves (decision R89). Developers still sign local builds with their own test
certificate.

## Roles

- Committers and reviewers: cwgilgalad
- Approvers: cwgilgalad

## Privacy statement

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

Examples of requested transfers are remote registry connections, opt-in update checks and opt-in AI
explanations. HiveMind sends no telemetry.

## What gets signed

- every first-party PE file (`.exe` and `.dll`) that HiveMind builds
- MSI and MSIX packages, once they exist
- PowerShell modules and scripts
- the release catalog (`HiveMind.cat`), which lists the SHA-256 hash of every file in a release
## How releases are signed

Signing runs in a GitHub Actions workflow, `release.yml`, that builds from checked-in source and
submits the build to SignPath. It uses two artifact configurations, `binaries` and `catalog`, and
the signing policy `release-signing`. Until SignPath approves the project, the workflow is run only
as a dry run, which signs with a throwaway test certificate and publishes nothing, and a release run
stops before signing anything while SignPath isn't configured. Today the workflow refuses to publish
unsigned output. The unsigned mode that the first release needs is a separate path, chosen on
purpose, that skips SignPath but still writes the checksums and attestations and marks the release
as unsigned. It's built when the first release is prepared. The
[release process](docs/release/release-process.md) describes the workflow and the checklist that
comes before every release.

## How to verify a download

Download HiveMind only from the repository's GitHub Releases page. Every release, signed or not,
attaches `SHA256SUMS` and has a build provenance attestation for each zip. Check both in
PowerShell; the hash must match the zip's line in `SHA256SUMS`, and the second command needs the
GitHub CLI:

```powershell
Get-FileHash .\HiveMind-<version>-<rid>.zip -Algorithm SHA256
gh attestation verify .\HiveMind-<version>-<rid>.zip --repo cwgilgalad/HiveMind
```

That is all an unsigned release, such as the first one, can offer. Its files carry no
Authenticode signature, and Windows SmartScreen warns before it runs them.

On a signed release, also check a file's Authenticode signature. The signer should be SignPath
Foundation, and the status `Valid`:

```powershell
Get-AuthenticodeSignature .\HiveMind.exe | Format-List Status, SignerCertificate
```

HiveMind's publisher is Varangian Forge, the company name in each file's properties. Windows shows
the signer instead, so its prompts name SignPath Foundation on a signed release and an unknown
publisher on an unsigned one. The company name is plain text that anyone could copy, so it proves
nothing about where a file came from.

The SignPath Foundation certificate is shared by every project in the program, so the signer alone
doesn't prove a file came from HiveMind. Also check that the file's hash is in the signed release
catalog, using `signtool.exe` from the Windows SDK:

```powershell
signtool verify /pa /c HiveMind.cat <file>
```
