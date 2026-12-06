# Old8Lang 三端与 C# 性能基线报告（verify-after-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:51:32.2041870Z`
- Git Commit: `afe1b31976f451f5e43565884407a0f32c44901c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Tests/Compiler/Functions/TypedClosureOptimizationTests.cs;  M TestFiles/CompilerTests/README.md;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/plan.md";  M changes/Todo.md; ?? TestFiles/CompilerTests/typed_captured_delegate.old8; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage3-verification/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage3.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.058 | 0.061 | 0.053 | 0.025 | 92.3% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.402 | 4.362 | 0.159 | 0.073 | 3.6% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.815 | 8.807 | 0.459 | 0.211 | 5.2% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.837 | 8.848 | 0.453 | 0.209 | 5.1% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 51.518 | 50.426 | 2.892 | 1.332 | 5.6% | 111,624,392 | 2232.49 | 681/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.053 | 0.052 | 0.067 | 0.031 | 127.7% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.460 | 0.460 | 0.022 | 0.010 | 4.8% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.297 | 13.133 | 0.701 | 0.323 | 5.3% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.318 | 13.297 | 0.737 | 0.340 | 5.5% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 57.743 | 57.609 | 2.576 | 1.187 | 4.5% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.166 | 0.097 | 0.358 | 0.165 | 216.0% | 880,000 | 88.00 | 9/6/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.910 | 1.692 | 0.730 | 0.336 | 38.2% | 1,922,576 | 192.26 | 12/4/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.709 | 2.609 | 0.384 | 0.177 | 14.2% | 1,440,736 | 144.07 | 8/2/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.850 | 2.826 | 0.161 | 0.074 | 5.6% | 1,444,912 | 144.49 | 9/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 41.298 | 41.659 | 5.065 | 2.334 | 12.3% | 62,662,752 | 6266.28 | 408/114/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.048 | 0.046 | 0.006 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.038 | 0.037 | 0.002 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.919 | 0.872 | 0.146 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.031 | 0.031 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.040 | 0.040 | 0.000 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.211 | 0.199 | 0.076 | 123,376 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.035 | 0.001 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.038 | 0.038 | 0.001 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.206 | 0.194 | 0.081 | 113,552 | OK |
