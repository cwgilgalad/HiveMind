# Phase 0 benchmark baseline

Phase 0 has to show where HiveMind stands against the performance budgets in spec section 12.1
before any product code reads the registry. This page records those numbers. They come from the
benchmark harness in `benchmarks/HiveMind.Benchmarks`: its `budget` command (full scan, first
result, expanding a wide key) and its `startup` command (cold start and memory).

Every CI number on this page comes from a GitHub-hosted `windows-latest` runner on image
`windows-2025-vs2026` version 20261123.321 (Windows Server 2025, OS version 10.0.26100, 4
processors). Each row names its CI run.

The owner laptop rows come from two runs of the `budget` command on 2026-12-01, a few minutes
apart, on the owner's laptop: a 2015 dual-core laptop processor with 4 logical processors, about
12 GB of RAM, a SATA SSD, and Windows 11 23H2 (OS version 10.0.22631). See
[The owner laptop](#the-owner-laptop) and decision R86.

## Full scan and first result

| Environment | Keys | Values | Full scan (s) | First result (ms) | Budget pass/fail |
|---|---|---|---|---|---|
| CI, before Task 19 (a separate walk for each top-level key), CI run 46219328553 | 555,387 | 964,193 | 29.038 | 46.1 | FAIL (scan over 20 s; first result within 250 ms) |
| CI, after Task 19 (one shared walk, a worker per processor), CI run 46591538612 | 555,412 | 964,209 | 18.534 | 39.1 | PASS (scan within 20 s; first result within 250 ms) |
| Owner laptop, run 1 | 386,098 | 657,579 | 19.629 | 310.2 | FAIL (scan within 20 s; first result over 250 ms) |
| Owner laptop, run 2 | 386,098 | 657,579 | 17.968 | 220.4 | PASS (scan within 20 s; first result within 250 ms) |

The before run counted 751 inaccessible keys and the after run 749. Both laptop runs counted 907,
with 4 workers, and a peak of 44 and 42 open keys.

Every CI run of the Task 19 code, in order:

| CI run | Change it measured | Keys | Values | Inaccessible | Peak open keys | Full scan (s) | First result (ms) | Budget pass/fail |
|---|---|---|---|---|---|---|---|---|
| 46588256123 | One shared walk | 555,470 | 964,697 | 805 | 33 | 11.561 | 25.5 | PASS |
| 46589600061 | Cheaper reads in each key | 555,401 | 964,181 | 749 | 34 | 18.348 | 40.7 | PASS |
| 46590909393 | None to the walker (new measurements) | 555,691 | 964,964 | 801 | 34 | 10.929 | 30.2 | PASS |
| 46591538612 | None to the walker (broker ReadyToRun) | 555,412 | 964,209 | 749 | 35 | 18.534 | 39.1 | PASS |
| 46592847086 | None to the walker (this page) | 555,334 | 964,208 | 797 | 37 | 12.076 | 29.7 | PASS |

Each run gets a fresh virtual machine, so the counts move a little between runs, and the timings
move a lot: the same walker took 18.3 s, 10.9 s, 18.5 s and 12.1 s on four runs in a row. One CI
run can show whether the walker is near the budget, but not a change of a few percent.

### What Task 19 changed

- **One shared walk.** Before Task 19, each top-level key got a walk of its own. The walks ran in
  parallel, but the scan lasted as long as the biggest of them, which ran on one thread after the
  smaller walks had finished and left their processors idle. Now every top-level key goes on one
  shared pile, and there is one worker per logical processor. A worker takes a key from the pile
  and walks it depth first. While another worker is waiting, it hands over the next unvisited
  subkeys of the shallowest key on its stack, so a big subtree splits near its top and every
  processor stays busy until the end. The pile only holds as many keys as there are waiting
  workers, so the keys open at once stay few: at most 37 on the CI runs above. Nearly all of the
  speed-up came from this change: the first run with it took 11.6 s, against 29.0 s before.
- **Cheaper reads in each key.** The same work, with fewer calls and fewer allocations:
  - Every key is opened with `KEY_QUERY_VALUE | KEY_ENUMERATE_SUB_KEYS` instead of `KEY_READ`. That
    drops `READ_CONTROL` and `KEY_NOTIFY`, which the walk never used.
  - One `RegQueryInfoKeyW` call per key gives its subkey and value counts. The walk skips the
    value listing in a key with no values and the subkey listing in a key with no subkeys. It
    still visits every key, counts every value, and reads every `REG_SZ` it searches.
  - The search for the token uses `SearchValues<string>`.
  - The walk keeps its open keys as raw handles that it closes itself, and opens each subkey
    straight from the name buffer it listed it into, without making a string for every key.

  On a developer machine, timed one change at a time on the 10,000-key test hive, the mask and the
  skipped listings each saved a little time, the raw handles a little less, and `SearchValues` was
  too close to call. CI's runs are too noisy to separate them (see above).

Nothing the walk counts changed. It visits the same keys and values, counts them the same way, and
searches the same names and `REG_SZ` data. The `self-check` command proves the counts on two test
hives on every CI run.

**Inaccessible keys and the access mask.** Asking for less access can let a key open that wouldn't
open before, never the reverse, so the narrower mask can only lower the inaccessible count. On CI
the change is lost in the spread between runs: on the same image, runs counted 751 and 805
inaccessible keys with `KEY_READ`, and between 749 and 801 with the narrower mask.

**A known limit: one very wide key.** The `self-check` command also walks a test hive whose one key
has 10,000 direct subkeys and nothing below them. There, four workers are slower than one on every
CI run of the Task 19 code: on CI run 46593908445 they took 205.1 ms against 113.1 ms. A worker
hands over a subkey only after opening it itself, and each of these subkeys holds a single value,
so the handover costs more than the work it hands over. The full-scan rows above already include
whatever wide keys the live registry has. Phase 1's scanner starts from this walker, and it should
split a wide key's listing between workers by index range instead.

## Expand a key with 10,000 subkeys

| Environment | Subkeys | First 100 names, median / max (ms) | All names, median / max (ms) | Budget pass/fail |
|---|---|---|---|---|
| CI, CI run 46590909393 | 10,000 | 0.2 / 0.2 | 18.6 / 21.4 | PASS |
| CI, CI run 46591538612 | 10,000 | 0.2 / 0.2 | 17.0 / 22.3 | PASS |
| CI, CI run 46592847086 | 10,000 | 0.2 / 0.3 | 17.7 / 22.6 | PASS |
| Owner laptop, run 1 | 10,000 | 0.6 / 0.9 | 73.1 / 84.2 | PASS |
| Owner laptop, run 2 | 10,000 | 0.7 / 0.7 | 68.9 / 74.8 | PASS |

The `budget` command builds a throwaway app hive with one key that has 10,000 direct subkeys, then
opens that key five times. Each time it lists the subkey names with `RegEnumKeyExW`, and records
when the 100th name arrives (the first rows) and when the last one does (complete). It never
expands a key in the live registry. Each run opens the key afresh, but the hive was just written,
so its data is already in memory.

This times the registry side of expanding a key only. HiveMind has no tree view yet, so the third
part of the budget, that the UI never blocks, can't be measured until Phase 1 builds one.

## Cold start and memory

| Environment | Runs | Cold start, first / median / max (ms) | Working set, median / max (MB) | Peak working set, max (MB) | Budget pass/fail |
|---|---|---|---|---|---|
| CI, CI run 46590909393 | 5 | 194.0 / 178.3 / 194.0 | 87.9 / 88.0 | 88.1 | PASS |
| CI, CI run 46591538612 | 5 | 232.2 / 232.2 / 235.6 | 87.8 / 87.9 | 88.0 | PASS |
| CI, CI run 46592847086 | 5 | 202.2 / 193.9 / 202.2 | 88.0 / 88.2 | 88.2 | PASS |
| Owner laptop | Not measured (decision R86) | | | | |

The `startup` command starts the published app (`artifacts/publish/win-x64/HiveMind.exe`,
self-contained and compiled ReadyToRun) five times, one after another. Each run is timed from the
moment the process starts until it is waiting for input and has a main window. The working set is
read two seconds later, and then the window is closed the way a user would close it.

Read these rows with three things in mind:

- **They are warm starts.** On CI the UI smoke tests start the same app just before this step, so
  its files are already in the file cache. A first start after a reboot will be slower. The owner
  laptop's cold start is measured after a restart, once Windows has settled, on the first Phase 1
  build (milestone M1), which has a tree and a value list worth timing (decision R86).
- **The window is empty.** The Phase 0 shell shows a window and nothing else. The memory budget is
  for typical use, which needs the tree, the value list and search from Phase 1.
- **The CI rows all measure the same app.** The changes between them (the broker, below, and this
  page) don't touch the app, so the differences between the rows come from the runner.

### The broker is now ReadyToRun too

The broker (`HiveMind.Broker.exe`) used to publish its own code as plain IL, so the JIT would
compile it each time the broker started. It now publishes ReadyToRun, as the app already did. The
app doesn't start the broker when it starts, so this doesn't touch the cold start above. It changes
the publish folders like this, measured from the CI publish step:

| RID | `HiveMind.Broker.dll` before (bytes) | After (bytes) | Publish folder before (bytes) | After (bytes) | Change (bytes) |
|---|---|---|---|---|---|
| win-x64 | 5,120 | 20,480 | 225,858,214 | 225,873,582 | +15,368 |
| win-arm64 | 5,120 | 20,480 | 254,029,470 | 254,044,846 | +15,376 |

Before is CI run 46590909393 and after is CI run 46591538612. Both folders still hold 465 files.
`HiveMind.Broker.dll` grew by 15,360 bytes for each RID; the few bytes left over are debug symbol
(`.pdb`) files that differ slightly from build to build. The broker is a thin entry point, so the
folders hardly change. The shared HiveMind assemblies it loads were ReadyToRun before this change
too: the app publishes into the same folder second, and its copies replace the broker's.

## Budgets that can't be measured yet

| Budget (spec section 12.1) | Why not yet | Measured from |
|---|---|---|
| Navigate to an existing key: 50 ms or less | No address bar or tree to navigate with | Phase 1, milestone M1 (read-only browsing, NAV) |
| Indexed search: 100 ms or less | No index | Phase 2 (the persistent index, SRCH-07) |
| Apply a 100-operation changeset: 1 s or less | No change engine | Phase 1, milestone M2 (safe editing, ChangeEngine) |

## The budgets

From spec section 12.1:

- **Live full-registry scan:** 20 s or less on a typical Windows 11 machine (8 cores, SSD).
- **Live search, first result:** 250 ms or less.
- **Expand a key with 10,000 subkeys:** first rows in 150 ms or less, complete in 500 ms or less,
  and the UI never blocks.
- **Cold start to interactive:** 1.5 s or less with ReadyToRun (1.0 s with NativeAOT) on a
  mid-range SSD laptop.
- **Memory:** a working set of 300 MB or less in typical use.

A full scan row passes only if it meets both of the first two. An expand row passes only if every
run meets both of its times. A cold start row passes only if every run starts within 1.5 s and stays
within 300 MB.

## Run it

From the repository folder, in a normal (not elevated) prompt:

```powershell
dotnet run -c Release --project benchmarks/HiveMind.Benchmarks -- budget --out artifacts/benchmarks/budget-report.json
```

The command only reads the live registry. The wide key it expands lives in a throwaway app hive, a
file of its own that it deletes when it's done. It prints a summary line and then `PASS` or `FAIL`
for the scan, then a line and `expand PASS` or `expand FAIL` for the wide key. It exits with 0
either way. Without `--out` it prints the JSON report instead of writing it. The report holds the
machine name, the OS version, the processor count, the counts, the timings, the budgets and the
results. Copy the numbers into the tables, but describe the machine in words (as the CI rows do)
rather than by its name.

For cold start and memory, publish the app first, then start it from the benchmark harness:

```powershell
pwsh -File eng/Publish-HiveMind.ps1 -RuntimeIdentifier win-x64 -OutputDirectory artifacts/publish/win-x64
dotnet run -c Release --project benchmarks/HiveMind.Benchmarks -- startup --app artifacts/publish/win-x64/HiveMind.exe --out artifacts/benchmarks/startup-report.json
```

It opens and closes the app's window five times (`--runs` changes that), so leave the mouse and
keyboard alone while it runs. It prints a line for each run, a summary, and `startup PASS` or
`startup FAIL`, and exits with 0 either way. Its report holds the same machine details as the
budget report, so the same rule applies: describe the machine in words.

The CI `windows` job runs `budget` after the tests and `startup` after the UI smoke tests. It
uploads the reports as the `windows-budget-report` and `windows-startup-report` artifacts, and it
prints the publish folder sizes after publishing. These steps are informational: a `FAIL` never
fails the build.

## What the numbers mean

- **What is walked:** every top-level key of `HKEY_LOCAL_MACHINE` except `SAM` and `SECURITY`, and
  every top-level key of `HKEY_USERS`, in one shared walk with a worker per logical processor (see
  [What Task 19 changed](#what-task-19-changed)).
- **Keys:** every key the walk opened, the top-level keys included.
- **Values:** every value listed in those keys.
- **Inaccessible:** keys the walk found but couldn't read in full. That covers keys that wouldn't
  open (access denied, or deleted while the walk ran) and keys whose listing failed part way. A
  top-level key that won't open, such as `HKEY_LOCAL_MACHINE\BCD00000000` without administrator
  rights, counts here and not under keys. Nothing is retried with more rights, and no privileges
  are enabled.
- **Peak open keys:** the most keys the walk had open at once, not counting the top-level keys.
- **Symbolic links:** every key is opened with `REG_OPTION_OPEN_LINK`, so a registry link counts as
  one key with one value (the value that holds its target) and is never followed. The keys behind a
  link, such as those under `CurrentControlSet`, are counted once, under their real location. Tools
  that follow links show different totals.
- **Full scan (s):** wall-clock time from just before the first top-level key is opened until the
  shared walk finishes.
- **First result (ms):** time from the same starting point to the earliest match for the token
  `tls`. A match is the token anywhere in a key name, a value name or `REG_SZ` data, ignoring case.
  This is the walker's first hit. HiveMind has no search UI yet, so this is not a measurement of
  one.

## How to read the CI rows

A GitHub-hosted runner is not the "typical Windows 11 machine (8 cores, SSD)" that the spec's scan
budget names. It is a virtual machine running Windows Server, with 4 processors instead of 8 and a
registry shaped by build tools instead of desktop apps. Its rows are reference points for spotting
a regression, and the timings vary a lot from run to run (see above). They say nothing final about
the budgets.

## The owner laptop

The owner's laptop runs Windows 11 with a desktop's registry, but it's slower than the spec's
typical machine: 2 cores and 4 logical processors, where the scan budget names 8 cores. Its
registry is also smaller than the CI runner's, with about 386,000 keys against 555,000. A budget
it meets, the spec's machine should meet too.

- **Full scan:** both runs came within 20 s (19.6 s and 18.0 s), with little room to spare.
- **First result:** the first run missed the 250 ms budget (310.2 ms), and the second met it
  (220.4 ms). Two runs can't say why they differ, or which is typical. The first result has no
  machine class in the spec, so on this laptop it's a real miss.
- **Expand:** well within the budget in both runs.

Phase 1 measures its real search (milestone M3) on this laptop as well as on CI. If the first
result still misses 250 ms here, M3's plan decides between changing the search order and naming
a machine class for that budget, as the scan budget does (decision R86).

## Other commands

- `dotnet run -c Release --project benchmarks/HiveMind.Benchmarks -- self-check` walks two
  throwaway test hives, one with 10,000 keys in groups and one with a single key that has 10,000
  subkeys. It walks each on one thread and with the shared walk on 1 and 4 workers, and each walk
  must count every key and value and, in the first hive, find the token. It then cancels a
  4-worker walk part way and checks that the process has no more handles open than before, so
  every key the walk opened was closed. It exits with 0 only if all of that holds. CI runs it as a
  gate.
- With no arguments (or with BenchmarkDotNet's own arguments, such as `--filter *`), the harness
  runs the BenchmarkDotNet benchmarks: the same walks over the 10,000-key test hive, with and
  without the `tls` token. CI doesn't run these.
