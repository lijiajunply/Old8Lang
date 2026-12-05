# Old8Lang 三端与 C# 性能基线报告（stage3-cl-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:19:07.2666610Z`
- Git Commit: `4a68ce767f9870585cd346c77727d73ca98a658c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs;  M Old8Lang.Runtime/Runtime/DynamicDelegateInvoker.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.070 | 0.063 | 0.034 | 0.024 | 47.7% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.397 | 4.389 | 0.104 | 0.075 | 2.4% | 8,720 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.317 | 9.428 | 0.380 | 0.273 | 4.1% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.463 | 9.338 | 0.637 | 0.458 | 6.7% | 5,408 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 49.265 | 49.293 | 1.029 | 0.739 | 2.1% | 111,624,432 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.371 | 0.123 | 0.760 | 0.546 | 204.9% | 880,000 | 88.00 | 3/3/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.349 | 1.777 | 1.319 | 0.947 | 56.1% | 1,922,576 | 192.26 | 4/0/0 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.002 | 2.924 | 0.450 | 0.323 | 15.0% | 1,440,736 | 144.07 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.015 | 3.018 | 0.494 | 0.355 | 16.4% | 1,444,912 | 144.49 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 41.850 | 41.425 | 5.218 | 3.747 | 12.5% | 62,662,880 | 6266.29 | 166/44/14 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.073 | 0.046 | 0.045 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.038 | 0.037 | 0.001 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.156 | 1.000 | 0.318 | 208,712 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.038 | 0.036 | 0.004 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.036 | 0.035 | 0.001 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.207 | 0.198 | 0.040 | 113,640 | OK |
