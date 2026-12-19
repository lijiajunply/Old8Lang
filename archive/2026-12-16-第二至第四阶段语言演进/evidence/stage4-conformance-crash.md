# Stage 4 default Conformance testhost crash investigation (2026-12-18)

## Normal default gate failure evidence (must be preserved)

Command (Release, full 123-entry manifest, default runtime 10, default dynamic PGO):

```bash
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj \
  -c Release --no-build --logger "console;verbosity=minimal"
```

Result: `Passed! - Failed: 0, Passed: 1139, Skipped: 0, Total: 1139 ... Test Run Aborted.` EXIT=1.
Full log: `logs/stage4-normal-conformance-abort.log`.
No PGO disable, manifest reduction or temporary runtime was used for this normal failure record.
The earlier run aborted before discovering/executing the remaining tests (1139 executed vs 1279 expected with the full manifest).

## Crash report / stack

Local diagnostic crash reports (`~/Library/Logs/DiagnosticReports/dotnet-2026-12-18-194230.ips`, `dotnet-2026-12-18-201458.ips`):

- Signal: `SIGSEGV`, `EXC_BAD_ACCESS`, `KERN_INVALID_ADDRESS at 0x000000000000002a` (42 decimal).
- Faulting thread: `.NET TP Worker` running IL-compiled dynamic `OldLangRun`, reached via
  `RuntimeMethodInfo.Invoke` from xUnit.
- Faulting native frame: `libcoreclr.dylib JIT_ClassProfile32(Object*, ICorjitInfo::HandleHistogram32*) + 92`.
- Managed frames resolved via `/tmp/perf-39168.map` from a diagnostic runtime-11 dump
  (`DOTNET_ROLL_FORWARD=LatestMajor DOTNET_PerfMapEnabled=1 DOTNET_DbgEnableMiniDump=1`):
  - `Old8Lang.Runtime.RecordRuntime::TryGetRecordField(object,string,object&)[InstrumentedTier] + 0xb4`
  - `Old8Lang.Execution.ObjectDestructuringRuntime::GetField(object,string)[QuickJitted] + 0x60`
  - `[Anonymously Hosted DynamicMethods Assembly] dynamicClass::OldLangRun()[Optimized] + 0x590`
- Disassembly of instrumented `TryGetRecordField` at the crash site shows a dynamic-PGO class-profile
  call (`bl JIT_ClassProfile32`) on the `target` argument.
- `JIT_ClassProfile32 + 92` is `ldr x8, [x8]` (reads the object method table). The crash address `0x2a`
  equals `42`, i.e. the object pointer itself was the unboxed integer 42.

Narrowing also showed the crash can occur without `STAGE4-E4` and without `STAGE4-SCENARIO-INTERFACE-OUTPUT`
(13-entry variants), while 12-entry variants passed; this is consistent with the JIT tiering/PGO threshold
being crossed in the longer combination, not with any specific Stage 4 entry. With `DOTNET_TieredPGO=0`
the same full test run passed 1279/1279 as a **diagnostic control only**, not a default gate pass.

## Minimal repro (source-level)

`tests/Old8Lang.Tests.Conformance/Language/Collections/ObjectDestructuringTests.cs`,
`MatrixCode`:

```old8
try {
    {name: q} <- 42
} catch (e) {
    caught2 <- 1
}
```

IL mode emitted the object-destructuring RHS `42` without boxing before storing it to the `object`
local passed to `ObjectDestructuringRuntime.GetField(object?, string)`. The generated IL thus called
`GetField` with a raw `int32` value (42) in an object reference slot. Under default dynamic PGO the
instrumented JIT class-profile helper dereferenced that pointer and crashed.

## Attempts table

| # | Attempt / configuration | Result | Notes |
|---|---|---|---|
| 1 | Normal default full Conformance (full manifest, PGO on) | ABORT, 1139 pass, EXIT=1 | Failure evidence preserved above |
| 2 | Filter excluding shared file tests (1033 tests) | PASS, EXIT=0 | Isolates shared entries interaction/tiering |
| 3 | `SharedFiles_PassThreeModes` only (123) | PASS, EXIT=0 | |
| 4 | `SharedFiles_PassCliAcceptance` only (123) | PASS, EXIT=0 | |
| 5 | Full minus CLI acceptance (1156) | PASS, EXIT=0 | |
| 6 | Full with `DOTNET_TieredPGO=0` | 1279/1279 PASS, EXIT=0 | Diagnostic control only, not default gate |
| 7 | Manifest without any STAGE4 entries (109) | 1250 pass + expected unregistered-file check, no abort, EXIT=1 | Diagnostics; manifest restored after |
| 8 | Manifest with first 7 STAGE4 entries | 1264 pass + expected check, no abort, EXIT=1 | Manifest restored |
| 9 | Manifest with second 7 STAGE4 entries | 1264 pass + expected check, no abort, EXIT=1 | Manifest restored |
| 10 | Manifest with 13 entries minus E4 | ABORT | Manifest restored |
| 11 | 12-entry variants (various subsets) | no abort | Manifest restored |
| 12 | 13 entries minus SCENARIO-INTERFACE-OUTPUT | ABORT | Manifest restored |
| 13 | Runtime roll-forward to runtime 11 | ABORT | Diagnostic only; enabled core dump |
| 14 | lldb attach attempt | no crash stack captured | Attach stalled; process cleaned up |
| 15 | perf map + runtime-11 core dump analysis | Root cause identified | See stack above |

All manifest experiments restored `tests/TestFiles/Conformance/manifest.json` (and build output copy)
to 123 entries (14 STAGE4) from backup before continuing.

## Root cause and fix

`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs` object-destructuring path emitted
`node.Value.Accept(this)` and stored directly into an `object` local without boxing value types.
The array/rest-destructuring sibling path already boxes when the inferred RHS type is a value type.
Fix: infer RHS type and emit `Box` before `Stloc` for value-type RHS so `GetField` always receives a real
object reference; boxed `42` then takes the normal `TypeError` path in all three modes.

## Resolution and verification (normal defaults, full manifest)

- Fix applied in `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs` only; no lowering or runtime fallback
  was added, and no diagnostic environment switch was needed for the final runs.
- Manifest restored and re-checked before final verification: `tests/TestFiles/Conformance/manifest.json` has
  **123 entries**, of which **14** are `STAGE4-*` entries; the 3 `stage_4/lib/*.old8` files remain registered in
  `resources` and are not standalone entries.
- Normal full Conformance test run (full manifest, default runtime, default dynamic PGO, `-c Release --no-build`):
  `Passed! - Failed: 0, Passed: 1279, Skipped: 0, Total: 1279, Duration: 1 m 13 s`,
  log `logs/stage4-conformance-default.log`, `EXIT:0`.
- Normal full default seven-project gate:
  `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
  completed with `EXIT:0`, runId `20261218T121940Z-256b13ac`, artifact directory
  `tests/artifacts/20261218T121940Z-256b13ac/`, log
  `logs/stage4-default-gate-20261218T201940Z.log`. Seven projects all exit 0:
  Parser 1337/1337, Conformance 1279/1279, Runtime 407/407, Backends 2766 passed + 2 pre-existing skipped out of
  2768, Libraries 170/170, LanguageServer 758/758, Integration 465/465 (total 7184, passed 7182, skipped 2,
  failed 0). Artifact `summary.json` records `profile: default`, `gate: pr`, `platform: darwin-arm64`, and empty
  `knownFailures`, `failures`, `knownDefectRecovered`, `emptyProjects`, `infrastructureErrors`.
- The original normal failure evidence (`logs/stage4-normal-conformance-abort.log`, 1139 passed then
  `Test Run Aborted.`, EXIT=1) is preserved unchanged. The earlier `DOTNET_TieredPGO=0`, temporary-runtime,
  manifest-subset and roll-forward runs remain **diagnostic controls only** and are not counted as any gate pass.
- No further crash occurred in the final full Conformance run or full default gate.
