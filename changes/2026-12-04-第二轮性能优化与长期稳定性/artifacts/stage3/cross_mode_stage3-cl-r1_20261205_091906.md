# Old8Lang 三端与 C# 性能基线报告（stage3-cl-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:19:01.0682950Z`
- Git Commit: `4a68ce767f9870585cd346c77727d73ca98a658c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs;  M Old8Lang.Runtime/Runtime/DynamicDelegateInvoker.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.072 | 0.062 | 0.036 | 0.026 | 49.8% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.832 | 4.800 | 0.196 | 0.141 | 4.0% | 8,720 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.354 | 9.022 | 1.006 | 0.723 | 10.8% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.257 | 9.164 | 0.630 | 0.452 | 6.8% | 5,408 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 50.171 | 49.120 | 2.206 | 1.584 | 4.4% | 111,624,432 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.244 | 0.102 | 0.552 | 0.396 | 226.6% | 880,000 | 88.00 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.286 | 1.780 | 1.798 | 1.291 | 78.6% | 1,922,576 | 192.26 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.889 | 2.777 | 0.559 | 0.402 | 19.4% | 1,440,736 | 144.07 | 4/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.875 | 2.764 | 0.722 | 0.518 | 25.1% | 1,444,912 | 144.49 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 42.908 | 43.040 | 5.255 | 3.773 | 12.2% | 62,662,880 | 6266.29 | 168/48/16 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.052 | 0.046 | 0.012 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.063 | 0.041 | 0.042 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.190 | 1.036 | 0.300 | 208,712 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.035 | 0.003 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.037 | 0.036 | 0.002 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.212 | 0.200 | 0.031 | 113,640 | OK |
