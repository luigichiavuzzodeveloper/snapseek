# Performance

Every number on this page was measured; none are estimates. If a value has not been measured,
it is not listed.

## Test machine

- Intel Core Ultra 5 225: hybrid CPU (performance and efficiency cores), 10 logical processors.
- Windows 11 (build 26300), .NET 8 runtime (8.0.21 / 8.0.34), x64, Release builds, workstation GC.
- C: holds 101,662 indexed entries with the default exclusions (it is a lightly used PC).

## How to reproduce

```powershell
. .\build\dev-env.ps1
dotnet build -c Release
$bench = "bench\Snapseek.Bench\bin\Release\net8.0-windows\Snapseek.Bench.exe"
& $bench synthetic          # 2,000,000-entry synthetic index: memory, save/load, search latency
& $bench query report       # one query against the app's saved index (%LOCALAPPDATA%\Snapseek\index.bin)
& $bench stats              # name statistics of the saved index
& $bench scan               # scan C:\ three times and report process memory
& $bench service --live     # the app's index pipeline (load, rescan, save, watchers) without the UI
```

Search figures are from 30 timed runs after 3 warm-up runs (Stopwatch around `SearchEngine.Search`).
A plain Stopwatch harness is used instead of BenchmarkDotNet, so the solution needs no extra
package (see DECISIONS D7).

## Synthetic index: 2,000,000 entries

The tree is deterministic (seed 42). Names have 1 to 3 words from a 120-word vocabulary, mixed
separators (space, `_`, `-`, `.`, camelCase), optional years or "(n)" suffixes, 2% accented words
and 30 extensions. Folders are up to 9 levels deep.

| Measure | Value |
|---|---|
| Entries / name characters | 2,000,000 / 39,578,339 (average 19.8 per name, separator included) |
| Build time (generator + index) | 547-630 ms |
| Managed memory of the index | 190.0 MB = **99.6 bytes per entry** |
| `index.bin` size | 108.9 MB |
| Save | 94-126 ms |
| Load (file in the OS cache) | 81-109 ms median of 5 |

Search latency with the default parallelism (half the logical processors = 5 workers). This is the
final run, after the phase 9 optimizations:

| Query | Matches | Median ms | p95 ms | Top 50 |
|---|---:|---:|---:|---|
| `a` | 1,225,869 | 17.3 | 37.0 | prefix |
| `re` | 323,439 | 7.3 | 8.4 | prefix |
| `report` | 32,482 | 3.0 | 3.5 | prefix |
| `Report 2023` | 384 | 3.0 | 3.5 | word start |
| `budget xlsx` | 952 | 2.8 | 3.7 | word start |
| `qrtly` (fuzzy) | 32,593 | 20.1 | 21.4 | fuzzy |
| `rprt` (fuzzy) | 100,873 | 17.3 | 18.6 | fuzzy |
| `resume` | 40,602 | 3.5 | 4.7 | prefix |
| `café` | 8,063 | 2.6 | 2.9 | prefix |
| `Projects\` (folders) | 416 | 2.0 | 2.3 | prefix |
| `zzqx` (no match) | 0 | 10.7 | 11.5 | - |
| `invoice final pdf` | 8 | 17.4 | 18.3 | 7 word start, 1 fuzzy |

Typing `quarterly` one key at a time: every keystroke took 2.7-2.9 ms (median), at most 3.8 ms (p95).

Single worker (`MaxDegreeOfParallelism = 1`): `re` 32.3 ms, `report` 13.2 ms, `rprt` 80.7 ms,
`qrtly` 35.8 ms (medians).

Run-to-run variation on this hybrid CPU: across six runs the medians moved by up to about 30%,
and some percentiles doubled in single runs. Examples: `a` p95 was 17.7-21.1 ms in five runs and
37.0 ms in one; `qrtly` had a median of 10.0-10.8 ms in five runs and 20.1 ms in the final one. No garbage
collection ran during the affected measurements (the benchmark counts them), so the likely cause is
on which cores the worker threads run. A search allocates about 20-50 KB on the calling thread.

## Real index (C:, 101,662 entries)

| Measure | Value |
|---|---|
| Average name length | 21.1 characters |
| Index arrays in memory | 10.7 MB (about 110 bytes per entry, including 1/64 headroom for live additions) |
| `index.bin` size | 6.1 MB |
| Load at startup | 20-28 ms |
| First scan (cold disk cache, phase 3) | 4.2 s for 101,597 entries |
| Re-scan (warm cache) | 0.39-0.56 s |

Search (median / p95 of 30 runs, ms):

| Query | Matches | Before phase 9 | After phase 9 |
|---|---:|---:|---:|
| `a` | 61,258 | 7.08 / 9.43 | **2.58 / 2.81** |
| `re` | 18,790 | 2.52 / 3.49 | **1.11 / 1.30** |
| `report` | 223 | 0.36 / 0.38 | **0.20 / 0.23** |
| `snap` | 52 | 0.22 / 0.24 | **0.12 / 0.23** |
| `dll` | 14,602 | 1.76 / 2.02 | **0.89 / 1.27** |
| `sttngs` (fuzzy) | 1,856 | 11.47 / 12.48 | **3.36 / 3.62** |
| `zzqx` (no match) | 1 | 9.14 / 10.32 | **1.85 / 2.03** |

## The app (process measurements)

Release build, started with `--background`, saved index present (101,662 entries).

### Startup timeline (3 runs)

| Since process start | ms |
|---|---|
| First log line (runtime + WPF started) | 129-134 |
| Saved index loaded: **searchable** | 347-355 |
| Background re-scan finished and swapped in | 787-806 |

### Memory, threads and CPU, 30 s after start (3 runs each)

| Build | Working set | Private bytes | Threads |
|---|---:|---:|---:|
| Before phase 9 (Direct3D rendering, untrimmed index; 1 run, 8-90 s) | 205-207 MB | 145-147 MB | 46-53 |
| Phase 9, `--gpu` (Direct3D rendering) | 201-203 MB | 142-143 MB | 50-51 |
| **Phase 9, default (software rendering)** | **140-144 MB** | **83 MB** | **24-26** |

- Idle CPU: between 30 s and 90 s after start the process used 0-60 ms of CPU (at most 0.1% of one core).
- After the first use (show the launcher, type a query, hide it): 94 MB private, 177 MB working set
  after 60 s hidden. The first show plus typing used 1.4 s of CPU: JIT compilation, shell icon
  extraction and the first render. Later shows reuse all of that.
- Background re-scan with nothing else running (bench `service --live`): private memory 22 MB with
  the saved index loaded, 56 MB after the re-scan (GC-committed memory 33 MB).

### Where the memory went (investigation)

1. **GPU driver.** Thread start addresses showed 26 of the 53 threads in `igd9trinity64.dll`, the
   Intel Direct3D 9 user-mode driver that WPF hardware rendering loads, plus about 60 MB of private
   memory. The launcher is a small window with short animations, so WPF software rendering is used by
   default (`--gpu` restores hardware rendering). The window looks the same (checked with
   screenshots). See DECISIONS D6.
2. **Untrimmed scan result.** With a single drive the scan result kept its growth slack (arrays
   18.4 MB instead of 10.7 MB). It is now trimmed to 1/64 headroom. Re-scans are pre-sized from the
   previous index (+3%). Arrays above 1M elements grow by 25% instead of doubling. Effect in the bench
   pipeline: GC-committed memory after a re-scan went from 45.9 to 33.1 MB.
3. **GC settings** were tried and not adopted: `GCConserveMemory=5`, non-concurrent GC, and both
   together gave 78-92 MB private, which is no better than the default (83 MB).

## Optimizations in phase 9

| Change | Measured effect |
|---|---|
| Software rendering by default | private 142 -> 83 MB, 51 -> 25 threads |
| Trim / pre-size / 25% growth for large index arrays | real index arrays 18.4 -> 10.7 MB |
| Fuzzy pre-check jumps with vectorized `IndexOf`, plus parallel search from 16K entries (was 64K, so the 101K-entry real index ran on one thread) with 4 parts per worker | measured together on the real index: `a` 7.1 -> 2.6 ms, fuzzy `sttngs` 11.5 -> 3.4 ms, `zzqx` 9.1 -> 1.9 ms |

## Release build (phase 10)

Self-contained win-x64 publish (sizes in MiB). Each line is 3 runs with `--background`, measured 30 s after start.

| Variant | Exe size | Searchable after | Private | Working set |
|---|---:|---:|---:|---:|
| Framework-dependent (development build, needs .NET 8 installed) | 1.6 MB (exe + 2 dlls) | 363-680 ms | 83 MB | 143-144 MB |
| Single file, ReadyToRun, native libraries bundled | 156 MB | 421-1082 ms | 88 MB | 152-153 MB |
| Single file, ReadyToRun, compressed | 68 MB | 973-1060 ms | 200-201 MB | 264-268 MB |
| Single file, JIT, compressed | 64 MB | 957-979 ms | 156-157 MB | 268-269 MB |
| **Chosen: single file, ReadyToRun, native libraries beside the exe** | **148 MB + 8 MB DLLs** | **1036-1140 ms** | **87-89 MB** | **151-153 MB** |

- Portable zip: 62.8 MB.
- In the single-file builds, about 0.8 s passes between process start and the app's first log line.
  The framework-dependent build takes about 0.13 s. This delay is not caused by extracting native
  libraries (removed, and it is still there) or by ReadyToRun (the JIT build has it too). Its cause
  was not identified. On one run, the first start of a newly written exe did not have it.
- CPU for the first show of the search window plus typing `report`: 1.19-1.34 s with ReadyToRun,
  1.38-1.39 s for the JIT build. Most of it is shell icon extraction and the first render, not JIT.

## Measured opportunities (not done)

- **Store original names only when they differ from the folded copy.** On the real index, 62.5% of
  names (52.4% of characters) do not change when folded. The saving would be about 18 bytes per
  entry (about 17%), but the core layout and `index.bin` would change. Left for later.
- **Startup delay of the single-file exe** (about 0.8 s before `Main`, see above): find the cause,
  for example with a startup ETW trace.
- **USN journal** for faster startup re-scans on NTFS (DECISIONS D5).
