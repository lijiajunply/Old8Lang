# Old8Lang 三端与 C# 性能基线报告（stage2b-cl-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:00:43.3761850Z`
- Git Commit: `03458d59906fa9f1e51a5f09fb36218c440bd475`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Core/Instruction.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.078 | 0.066 | 0.045 | 0.032 | 57.9% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.973 | 6.540 | 0.823 | 0.591 | 11.8% | 4,009,016 | 80.18 | 10/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.141 | 9.140 | 0.355 | 0.255 | 3.9% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.203 | 9.119 | 0.348 | 0.250 | 3.8% | 5,408 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 51.722 | 51.431 | 2.364 | 1.698 | 4.6% | 111,624,432 | 2232.49 | 281/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.475 | 0.112 | 1.205 | 0.865 | 253.5% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 5.070 | 4.010 | 2.968 | 2.131 | 58.5% | 5,445,008 | 544.50 | 19/9/2 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.990 | 2.976 | 0.391 | 0.280 | 13.1% | 1,440,736 | 144.07 | 3/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.974 | 2.911 | 0.368 | 0.264 | 12.4% | 1,444,912 | 144.49 | 1/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.752 | 43.808 | 5.329 | 3.827 | 11.9% | 62,662,880 | 6266.29 | 171/48/16 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.055 | 0.045 | 0.024 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.069 | 0.067 | 0.033 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 3.040 | 2.894 | 0.621 | 207,432 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.035 | 0.035 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.108 | 0.092 | 0.034 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.209 | 0.204 | 0.021 | 113,000 | OK |
