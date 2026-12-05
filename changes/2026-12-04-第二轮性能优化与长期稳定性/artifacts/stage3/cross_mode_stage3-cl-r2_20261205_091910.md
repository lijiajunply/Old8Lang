# Old8Lang 三端与 C# 性能基线报告（stage3-cl-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:19:06.1550060Z`
- Git Commit: `4a68ce767f9870585cd346c77727d73ca98a658c`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/AST/Expression/Value/Special/Instance.cs;  M Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs;  M Old8Lang.Runtime/Runtime/DynamicDelegateInvoker.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.067 | 0.061 | 0.031 | 0.022 | 46.2% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.637 | 4.622 | 0.094 | 0.068 | 2.0% | 8,720 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.151 | 9.134 | 0.366 | 0.263 | 4.0% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.257 | 9.230 | 0.379 | 0.272 | 4.1% | 5,408 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 49.920 | 49.392 | 1.490 | 1.070 | 3.0% | 111,624,432 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.243 | 0.101 | 0.545 | 0.391 | 224.5% | 880,000 | 88.00 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.219 | 1.804 | 1.091 | 0.783 | 49.2% | 1,922,576 | 192.26 | 8/4/2 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.820 | 2.648 | 0.468 | 0.336 | 16.6% | 1,440,736 | 144.07 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.836 | 2.703 | 0.390 | 0.280 | 13.7% | 1,444,912 | 144.49 | 4/1/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 42.255 | 39.926 | 5.345 | 3.838 | 12.6% | 62,662,880 | 6266.29 | 164/44/14 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.043 | 0.043 | 0.001 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.042 | 0.039 | 0.007 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.051 | 0.977 | 0.211 | 208,712 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.035 | 0.035 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.037 | 0.036 | 0.003 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.238 | 0.202 | 0.113 | 113,640 | OK |
