# Old8Lang 三端与 C# 性能基线报告（verify-after-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T02:03:31.4236390Z`
- Git Commit: `afe1b31976f451f5e43565884407a0f32c44901c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Tests/Compiler/Functions/TypedClosureOptimizationTests.cs;  M TestFiles/CompilerTests/README.md;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/plan.md";  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/test.md";  M changes/Todo.md; ?? TestFiles/CompilerTests/typed_captured_delegate.old8; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage3-verification/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage3.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.053 | 0.053 | 0.043 | 0.020 | 82.0% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.655 | 4.479 | 1.185 | 0.546 | 25.5% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.749 | 8.530 | 1.389 | 0.640 | 15.9% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.653 | 8.507 | 0.702 | 0.324 | 8.1% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 51.768 | 50.683 | 7.010 | 3.230 | 13.5% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.050 | 0.049 | 0.064 | 0.030 | 129.0% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.464 | 0.457 | 0.024 | 0.011 | 5.1% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 14.095 | 13.220 | 3.271 | 1.507 | 23.2% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 15.050 | 13.143 | 7.555 | 3.481 | 50.2% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 60.839 | 57.429 | 8.639 | 3.981 | 14.2% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.213 | 0.097 | 0.718 | 0.331 | 337.4% | 880,000 | 88.00 | 10/8/4 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.913 | 1.680 | 0.733 | 0.338 | 38.3% | 1,922,576 | 192.26 | 14/5/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.709 | 2.665 | 0.359 | 0.166 | 13.3% | 1,440,736 | 144.07 | 9/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.887 | 2.896 | 0.123 | 0.057 | 4.3% | 1,444,912 | 144.49 | 8/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 39.908 | 37.690 | 4.730 | 2.179 | 11.9% | 62,662,752 | 6266.28 | 404/111/36 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.047 | 0.046 | 0.005 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.005 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.963 | 0.895 | 0.217 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.039 | 0.032 | 0.054 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.041 | 0.041 | 0.001 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.219 | 0.200 | 0.110 | 123,376 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.036 | 0.001 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.044 | 0.038 | 0.035 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.208 | 0.192 | 0.090 | 113,552 | OK |
