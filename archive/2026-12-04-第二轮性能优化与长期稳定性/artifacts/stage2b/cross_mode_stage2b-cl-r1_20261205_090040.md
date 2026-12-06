# Old8Lang 三端与 C# 性能基线报告（stage2b-cl-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:00:35.3065490Z`
- Git Commit: `03458d59906fa9f1e51a5f09fb36218c440bd475`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Core/Instruction.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.070 | 0.062 | 0.037 | 0.026 | 52.1% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.484 | 6.003 | 0.792 | 0.569 | 12.2% | 4,009,016 | 80.18 | 9/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.931 | 8.874 | 0.384 | 0.276 | 4.3% | 336 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.875 | 8.879 | 0.374 | 0.268 | 4.2% | 5,408 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 48.679 | 48.340 | 1.303 | 0.936 | 2.7% | 111,624,432 | 2232.49 | 281/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.107 | 0.104 | 0.008 | 0.006 | 7.3% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 4.608 | 3.762 | 2.382 | 1.711 | 51.7% | 5,445,008 | 544.50 | 15/5/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.193 | 3.125 | 0.298 | 0.214 | 9.3% | 1,440,736 | 144.07 | 3/3/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.165 | 3.085 | 0.376 | 0.270 | 11.9% | 1,444,912 | 144.49 | 4/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.904 | 44.770 | 5.204 | 3.737 | 11.6% | 62,662,880 | 6266.29 | 172/50/16 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.043 | 0.043 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.039 | 0.005 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.055 | 0.992 | 0.219 | 207,432 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.045 | 0.036 | 0.038 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.035 | 0.035 | 0.001 | 40,336 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.217 | 0.202 | 0.039 | 113,000 | OK |
