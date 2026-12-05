# Old8Lang 三端与 C# 性能基线报告（verify-after-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T02:04:05.9591550Z`
- Git Commit: `afe1b31976f451f5e43565884407a0f32c44901c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Tests/Compiler/Functions/TypedClosureOptimizationTests.cs;  M TestFiles/CompilerTests/README.md;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/plan.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/task.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/test.md";  M changes/Todo.md; ?? TestFiles/CompilerTests/typed_captured_delegate.old8; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage3-verification/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage3.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.052 | 0.052 | 0.042 | 0.019 | 81.8% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.027 | 4.014 | 0.093 | 0.043 | 2.3% | 8,680 | 0.17 | 1/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.483 | 8.424 | 0.470 | 0.217 | 5.5% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.673 | 8.681 | 0.406 | 0.187 | 4.7% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 47.100 | 46.938 | 1.076 | 0.496 | 2.3% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.046 | 0.046 | 0.056 | 0.026 | 122.3% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.440 | 0.436 | 0.011 | 0.005 | 2.6% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.779 | 12.735 | 0.809 | 0.373 | 6.3% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.612 | 12.468 | 0.651 | 0.300 | 5.2% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 56.286 | 55.842 | 1.754 | 0.808 | 3.1% | 158,027,400 | 3160.55 | 964/2/1 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.166 | 0.093 | 0.371 | 0.171 | 222.9% | 880,000 | 88.00 | 9/6/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.949 | 1.653 | 0.933 | 0.430 | 47.8% | 1,922,576 | 192.26 | 12/5/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.787 | 2.684 | 0.508 | 0.234 | 18.2% | 1,440,736 | 144.07 | 8/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.921 | 2.868 | 0.373 | 0.172 | 12.8% | 1,444,912 | 144.49 | 10/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 40.095 | 38.963 | 4.619 | 2.128 | 11.5% | 62,662,752 | 6266.28 | 406/114/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.045 | 0.045 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.038 | 0.038 | 0.003 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.942 | 0.883 | 0.201 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.031 | 0.031 | 0.000 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.044 | 0.040 | 0.024 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.205 | 0.193 | 0.077 | 123,376 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.036 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.039 | 0.039 | 0.001 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.201 | 0.191 | 0.072 | 113,552 | OK |
