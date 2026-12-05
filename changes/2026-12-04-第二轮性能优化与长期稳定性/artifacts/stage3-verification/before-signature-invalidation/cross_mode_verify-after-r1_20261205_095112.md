# Old8Lang 三端与 C# 性能基线报告（verify-after-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:50:52.5067030Z`
- Git Commit: `afe1b31976f451f5e43565884407a0f32c44901c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Tests/Compiler/Functions/TypedClosureOptimizationTests.cs;  M TestFiles/CompilerTests/README.md;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/plan.md";  M changes/Todo.md; ?? TestFiles/CompilerTests/typed_captured_delegate.old8; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage3-verification/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage3.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.071 | 0.064 | 0.079 | 0.036 | 110.7% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 5.066 | 4.845 | 0.746 | 0.344 | 14.7% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.707 | 9.374 | 1.185 | 0.546 | 12.2% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 10.305 | 9.447 | 3.347 | 1.542 | 32.5% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 60.561 | 57.107 | 14.265 | 6.573 | 23.6% | 111,624,392 | 2232.49 | 681/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.054 | 0.054 | 0.064 | 0.030 | 118.9% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.487 | 0.478 | 0.037 | 0.017 | 7.6% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.609 | 13.614 | 0.553 | 0.255 | 4.1% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.563 | 13.609 | 0.604 | 0.278 | 4.5% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 59.756 | 58.952 | 3.655 | 1.684 | 6.1% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.294 | 0.110 | 0.796 | 0.367 | 270.5% | 880,000 | 88.00 | 8/4/2 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.348 | 1.868 | 1.091 | 0.502 | 46.4% | 1,922,576 | 192.26 | 15/6/3 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.262 | 3.053 | 0.597 | 0.275 | 18.3% | 1,440,736 | 144.07 | 10/5/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.553 | 3.244 | 0.854 | 0.394 | 24.0% | 1,444,912 | 144.49 | 7/2/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 61.358 | 56.689 | 18.471 | 8.511 | 30.1% | 62,662,752 | 6266.28 | 409/117/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.045 | 0.003 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.005 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.316 | 0.976 | 1.362 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.031 | 0.031 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.044 | 0.041 | 0.009 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.224 | 0.197 | 0.122 | 123,376 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.036 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.039 | 0.039 | 0.002 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.230 | 0.202 | 0.127 | 113,552 | OK |
