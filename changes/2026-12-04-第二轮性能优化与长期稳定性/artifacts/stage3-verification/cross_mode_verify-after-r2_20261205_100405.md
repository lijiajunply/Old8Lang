# Old8Lang 三端与 C# 性能基线报告（verify-after-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T02:03:49.0696250Z`
- Git Commit: `afe1b31976f451f5e43565884407a0f32c44901c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Tests/Compiler/Functions/TypedClosureOptimizationTests.cs;  M TestFiles/CompilerTests/README.md;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/plan.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/test.md";  M changes/Todo.md; ?? TestFiles/CompilerTests/typed_captured_delegate.old8; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage3-verification/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage3.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.053 | 0.054 | 0.042 | 0.019 | 79.7% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.312 | 4.319 | 0.056 | 0.026 | 1.3% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.504 | 8.489 | 0.443 | 0.204 | 5.2% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.619 | 8.574 | 0.406 | 0.187 | 4.7% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 50.382 | 50.319 | 0.981 | 0.452 | 1.9% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.049 | 0.051 | 0.058 | 0.027 | 118.9% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.449 | 0.445 | 0.018 | 0.008 | 3.9% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.552 | 12.482 | 0.608 | 0.280 | 4.8% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.461 | 12.448 | 0.301 | 0.139 | 2.4% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 55.880 | 55.446 | 1.471 | 0.678 | 2.6% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.111 | 0.091 | 0.064 | 0.030 | 57.8% | 880,000 | 88.00 | 9/6/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.891 | 1.669 | 0.715 | 0.329 | 37.8% | 1,922,576 | 192.26 | 12/4/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.682 | 2.611 | 0.348 | 0.161 | 13.0% | 1,440,736 | 144.07 | 9/2/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.766 | 2.759 | 0.087 | 0.040 | 3.1% | 1,444,912 | 144.49 | 9/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 40.336 | 38.088 | 5.101 | 2.350 | 12.6% | 62,662,752 | 6266.28 | 406/113/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.046 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.039 | 0.038 | 0.003 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.968 | 0.884 | 0.233 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.038 | 0.031 | 0.050 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.040 | 0.040 | 0.001 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.200 | 0.189 | 0.075 | 123,376 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.036 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.041 | 0.038 | 0.021 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.203 | 0.191 | 0.087 | 113,552 | OK |
