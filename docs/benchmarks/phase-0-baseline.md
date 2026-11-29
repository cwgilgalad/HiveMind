# Phase 0 benchmark baseline

Phase 0 has to show where HiveMind stands against two of the performance budgets in spec section
12.1 before any product code reads the registry. This page records those numbers. They come from the
`budget` command of the benchmark harness in `benchmarks/HiveMind.Benchmarks`.

| Environment | Keys | Values | Full scan (s) | First result (ms) | Budget pass/fail |
|---|---|---|---|---|---|
| CI: GitHub-hosted `windows-latest` runner, image `windows-2025-vs2026` version 20261123.321 (Windows Server 2025, OS version 10.0.26100, 4 processors), CI run 46219328553 | 555,387 | 964,193 | 29.038 | 46.1 | FAIL (scan over 20 s; first result within 250 ms) |
| Owner laptop | | | | | |

The CI run also counted 751 inaccessible keys. The owner fills in the last row from a run on their
own laptop.

## The budgets

From spec section 12.1:

- **Live full-registry scan:** 20 s or less on a typical Windows 11 machine (8 cores, SSD).
- **Live search, first result:** 250 ms or less.

A run passes only if it meets both.

## Run it

From the repository folder, in a normal (not elevated) prompt:

```powershell
dotnet run -c Release --project benchmarks/HiveMind.Benchmarks -- budget --out artifacts/benchmarks/budget-report.json
```

The command only reads the registry. It prints a summary line and then `PASS` or `FAIL`, and it
exits with 0 either way. Without `--out` it prints the JSON report instead of writing it. The report
holds the machine name, the OS version, the processor count, the counts, both timings, the budgets
and the result. Copy the numbers into the table, but describe the machine in words (as the CI row
does) rather than by its name.

The CI `windows` job runs the same command after the tests and uploads the report as the
`windows-budget-report` artifact. The step is informational: a `FAIL` never fails the build.

## What the numbers mean

- **What is walked:** every top-level key of `HKEY_LOCAL_MACHINE` except `SAM` and `SECURITY`, and
  every top-level key of `HKEY_USERS`. Each top-level key gets its own walk, and the walks run in
  parallel, as many at once as the machine has logical processors.
- **Keys:** every key the walk opened, the top-level keys included.
- **Values:** every value listed in those keys.
- **Inaccessible:** keys the walk found but couldn't read in full. That covers keys that wouldn't
  open (access denied, or deleted while the walk ran) and keys whose listing failed part way. A
  top-level key that won't open, such as `HKEY_LOCAL_MACHINE\BCD00000000` without administrator
  rights, counts here and not under keys. Nothing is retried with more rights, and no privileges
  are enabled.
- **Symbolic links:** every key is opened with `REG_OPTION_OPEN_LINK`, so a registry link counts as
  one key with one value (the value that holds its target) and is never followed. The keys behind a
  link, such as those under `CurrentControlSet`, are counted once, under their real location. Tools
  that follow links show different totals.
- **Full scan (s):** wall-clock time from just before the first top-level key is opened until the
  last walk finishes.
- **First result (ms):** time from the same starting point to the earliest match for the token
  `tls` in any walk. A match is the token anywhere in a key name, a value name or `REG_SZ` data,
  ignoring case. This is the walker's first hit. HiveMind has no search UI yet, so this is not a
  measurement of one.

## How to read the CI row

A GitHub-hosted runner is not the "typical Windows 11 machine (8 cores, SSD)" that the spec's scan
budget names. It is a virtual machine running Windows Server, with fewer cores and a registry
shaped by build tools instead of desktop apps. Its row is a fixed reference point for spotting a
regression in the walker. It says nothing final about the budget. The owner laptop row is the
closer match to the spec's machine.

## Other commands

- `dotnet run -c Release --project benchmarks/HiveMind.Benchmarks -- self-check` walks a
  throwaway 10,000-key test hive and exits with 0 only if it counts every key and value. CI runs it
  as a gate.
- With no arguments (or with BenchmarkDotNet's own arguments, such as `--filter *`), the harness
  runs the BenchmarkDotNet benchmarks: the same walk over that test hive, with and without the
  `tls` token. CI doesn't run these.
