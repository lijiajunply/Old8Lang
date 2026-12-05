# Old8Lang 三端与 C# 性能基线报告（stage2b-cl-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:00:51.7206140Z`
- Git Commit: `03458d59906fa9f1e51a5f09fb36218c440bd475`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Core/Instruction.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.079 | 0.069 | 0.031 | 0.022 | 39.6% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 7.177 | 7.141 | 0.823 | 0.591 | 11.5% | 4,009,016 | 80.18 | 10/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.694 | 9.617 | 0.628 | 0.451 | 6.5% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.833 | 9.584 | 0.726 | 0.522 | 7.4% | 5,408 | 0.11 | 1/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 54.557 | 52.151 | 4.430 | 3.181 | 8.1% | 111,624,432 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.124 | 0.125 | 0.014 | 0.010 | 11.2% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.761 | 3.656 | 0.481 | 0.345 | 12.8% | 5,445,008 | 544.50 | 16/8/0 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.042 | 2.940 | 0.445 | 0.319 | 14.6% | 1,440,736 | 144.07 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.000 | 2.913 | 0.385 | 0.276 | 12.8% | 1,444,912 | 144.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 46.256 | 46.662 | 5.181 | 3.720 | 11.2% | 62,662,880 | 6266.29 | 172/50/17 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.044 | 0.007 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.038 | 0.037 | 0.002 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.182 | 1.108 | 0.223 | 207,432 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.041 | 0.035 | 0.018 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.037 | 0.036 | 0.002 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.233 | 0.194 | 0.099 | 113,000 | OK |
