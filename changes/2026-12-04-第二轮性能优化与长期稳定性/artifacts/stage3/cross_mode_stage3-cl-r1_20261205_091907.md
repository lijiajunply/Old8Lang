# Old8Lang 三端与 C# 性能基线报告（stage3-cl-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:19:02.3191240Z`
- Git Commit: `4a68ce767f9870585cd346c77727d73ca98a658c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs;  M Old8Lang.Runtime/Runtime/DynamicDelegateInvoker.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.075 | 0.062 | 0.038 | 0.027 | 50.2% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.602 | 4.580 | 0.102 | 0.073 | 2.2% | 8,720 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.278 | 9.235 | 0.371 | 0.266 | 4.0% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.216 | 9.096 | 0.413 | 0.296 | 4.5% | 5,408 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 48.723 | 48.544 | 1.044 | 0.749 | 2.1% | 111,624,432 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.350 | 0.113 | 0.696 | 0.500 | 198.8% | 880,000 | 88.00 | 2/2/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.604 | 1.728 | 2.355 | 1.691 | 90.4% | 1,922,576 | 192.26 | 6/2/0 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.194 | 3.160 | 0.364 | 0.261 | 11.4% | 1,440,736 | 144.07 | 3/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.076 | 2.954 | 0.445 | 0.320 | 14.5% | 1,444,912 | 144.49 | 5/4/2 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.610 | 43.281 | 5.723 | 4.109 | 12.8% | 62,662,880 | 6266.29 | 167/45/15 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.043 | 0.043 | 0.001 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.038 | 0.038 | 0.001 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.239 | 1.026 | 0.420 | 208,712 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.035 | 0.003 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.036 | 0.035 | 0.001 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.203 | 0.196 | 0.020 | 113,640 | OK |
