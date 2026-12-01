# Developing HiveMind

This page is for contributors who work on Windows. It covers setting up a machine, building,
testing, publishing and dev signing.

## What you need

- Windows 10 version 1809 (build 17763) or later, or Windows 11, on x64 or ARM64
- Git
- The .NET 10 SDK: version 10.0.100 or a later 10.0 feature band, as `global.json` pins it
- The Windows SDK, which provides `signtool.exe` and `makecat.exe`
- Optional: the GitHub CLI (`gh`) and Visual Studio

## Get the code

```powershell
gh repo clone cwgilgalad/HiveMind
cd HiveMind
```

## Set up your machine

Run the setup script from the repository folder. It works in Windows PowerShell 5.1 and in
PowerShell 7.

```powershell
powershell -ExecutionPolicy Bypass -File eng\Setup-DevMachine.ps1
```

The script checks for everything in the list above and prints a table of results. A missing optional
tool shows as a warning. When every required check passes, it runs `dotnet tool restore` and
`dotnet restore HiveMind.slnx`. It exits with 1 if anything required failed.

- `-CheckOnly` runs the checks and changes nothing.
- `-InstallDevCertificate` also sets up your dev signing certificate. See [Dev signing](#dev-signing).

## Build

```powershell
dotnet build HiveMind.slnx
```

Add `-c Release` for a release build. Warnings are errors, and the analyzers and the code style rules
in `.editorconfig` run on every build.

## Test

```powershell
dotnet test HiveMind.slnx
```

To test one project, name it instead: `dotnet test tests/HiveMind.Core.Tests`. The tests use xUnit v3
through the VSTest runner (`xunit.runner.visualstudio`).

The .NET CLI sends usage data to Microsoft unless `DOTNET_CLI_TELEMETRY_OPTOUT` is set to `1`, and CI
sets it.

## Publish

```powershell
pwsh eng/Publish-HiveMind.ps1 -RuntimeIdentifier win-x64 -OutputDirectory artifacts/publish/win-x64
```

This publishes the app and its broker, self-contained, into one folder. Use `win-arm64` for ARM64.
`-Configuration` defaults to `Release`.

## Dev signing

Releases are signed through SignPath Foundation once SignPath approves the project. The first
release ships unsigned, with checksums and attestations, and never elevates (decision R89). On your
own machine you sign with a self-signed dev certificate instead. Dev-signed builds are for testing
on your machine only.

> **Warning:** setting up the dev certificate puts it in your Trusted Root store. While it is there,
> your machine trusts anything signed with it, not just HiveMind. Set it up on dev machines only, and
> remove it when you no longer need it (see below).

Run the scripts from the repository folder, in PowerShell 7 or Windows PowerShell 5.1, in the order
below. If Windows PowerShell refuses to run scripts, start it with `powershell -ExecutionPolicy Bypass`.

1. Create the certificate, or reuse an unexpired one. Run this once per machine:

   ```powershell
   $thumbprint = & eng\signing\New-DevCertificate.ps1 -Scope CurrentUser
   ```

   It creates `CN=HiveMind Dev Signing` in your personal store, with a private key that can't be
   exported, and puts the public certificate in your Trusted Root and Trusted Publishers stores. The
   first time, Windows asks you to confirm trusting the new root. Later runs reuse the certificate
   and don't ask again. The script writes the thumbprint, which the next steps need.
   `eng\Setup-DevMachine.ps1 -InstallDevCertificate` runs the same command after restoring.

2. [Publish](#publish), then sign HiveMind's own files:

   ```powershell
   & eng\signing\Invoke-DevSign.ps1 -Directory artifacts\publish\win-x64 -Thumbprint $thumbprint
   ```

   This signs every `HiveMind.exe`, `HiveMind.*.exe`, `HiveMind.dll` and `HiveMind.*.dll` in the
   folder and leaves third-party files alone. The signatures have no timestamp, so they stop being
   valid when the certificate expires, a year after it was created.

3. Build the catalog, which lists the SHA-256 hash of every file in the folder, and sign it:

   ```powershell
   $catalog = & eng\signing\New-ReleaseCatalog.ps1 -Directory artifacts\publish\win-x64
   $signtool = & eng\signing\Find-WindowsSdkTool.ps1 -Name signtool.exe
   & $signtool sign /fd SHA256 /sha1 $thumbprint $catalog
   ```

   Build the catalog after signing, because signing changes the files. Don't add or change anything
   in the folder afterwards, or the catalog no longer matches it.

To check the result, run `& $signtool verify /pa <file>` for a signed file, and
`& $signtool verify /pa /c $catalog <file>` for any file in the folder.

CI runs the same steps for both publish folders with `-Scope LocalMachine` on its build machine,
then verifies every file. The `-Scope CurrentUser` path above has never been run. It differs only
in the certificate store and Windows' trust prompt, but if it fails for you, the `-Scope
LocalMachine` path from an elevated PowerShell is the tested one (decision R87), and an issue
saying what failed helps.

To remove the dev certificate, delete it from your Personal (`My`), Trusted Root (`Root`) and
Trusted Publishers (`TrustedPublisher`) stores. Windows asks you to confirm the removal from Trusted
Root.

```powershell
$subject = 'CN=HiveMind Dev Signing'
Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq $subject |
    ForEach-Object { Remove-Item -LiteralPath $_.PSPath -DeleteKey }
foreach ($store in 'Root', 'TrustedPublisher') {
    Get-ChildItem "Cert:\CurrentUser\$store" | Where-Object Subject -eq $subject |
        ForEach-Object { Remove-Item -LiteralPath $_.PSPath }
}
```

## What builds on Linux

The platform-neutral projects build and test on Linux as well as on Windows. Today these are
`HiveMind.Core`, `HiveMind.Testing` and `HiveMind.Core.Tests`; the analyzers, the license gate and the
policy tests will join them. The Windows-only projects need Windows: the app, the broker, the interop
tests, the test kit, the UI tests and the benchmarks. CI runs both kinds.

To install .NET on Linux, download Microsoft's `dotnet-install.sh` into an empty folder of its own.
Run `bash <folder>/dotnet-install.sh --jsonfile global.json`, then add `~/.dotnet` to your `PATH`.
