# Old8Lang 三端与 C# 性能基线报告（verify-after-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:52:08.4446240Z`
- Git Commit: `afe1b31976f451f5e43565884407a0f32c44901c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Tests/Compiler/Functions/TypedClosureOptimizationTests.cs;  M TestFiles/CompilerTests/README.md;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/plan.md";  M changes/Todo.md; ?? TestFiles/CompilerTests/typed_captured_delegate.old8; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage3-verification/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage3.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.065 | 0.062 | 0.058 | 0.027 | 88.4% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.068 | 3.408 | 2.233 | 1.029 | 54.9% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 11.687 | 9.349 | 7.911 | 3.645 | 67.7% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 10.471 | 9.272 | 3.179 | 1.465 | 30.4% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 59.072 | 51.659 | 19.037 | 8.772 | 32.2% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.059 | 0.056 | 0.074 | 0.034 | 126.2% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.492 | 0.467 | 0.061 | 0.028 | 12.4% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 14.356 | 13.556 | 2.644 | 1.218 | 18.4% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 14.426 | 13.837 | 1.873 | 0.863 | 13.0% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 65.791 | 61.574 | 13.886 | 6.398 | 21.1% | 158,027,400 | 3160.55 | 964/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.198 | 0.101 | 0.378 | 0.174 | 190.8% | 880,000 | 88.00 | 9/6/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.178 | 1.812 | 1.101 | 0.507 | 50.5% | 1,922,576 | 192.26 | 12/4/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.043 | 2.877 | 0.665 | 0.306 | 21.8% | 1,440,736 | 144.07 | 8/2/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.250 | 2.991 | 0.653 | 0.301 | 20.1% | 1,444,912 | 144.49 | 9/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 47.732 | 46.641 | 9.463 | 4.360 | 19.8% | 62,662,752 | 6266.28 | 407/113/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.058 | 0.051 | 0.018 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.045 | 0.042 | 0.010 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.996 | 0.944 | 0.155 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.036 | 0.032 | 0.027 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.054 | 0.043 | 0.034 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.247 | 0.216 | 0.124 | 123,376 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.039 | 0.036 | 0.010 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.060 | 0.041 | 0.078 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.265 | 0.224 | 0.153 | 113,552 | OK |
