# Old8Lang 三端与 C# 性能基线报告（stage2b-fn-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:00:40.2991500Z`
- Git Commit: `03458d59906fa9f1e51a5f09fb36218c440bd475`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Core/Instruction.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.053 | 0.045 | 0.027 | 0.019 | 51.6% | 40 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.230 | 0.211 | 0.060 | 0.043 | 26.0% | 2,616 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.868 | 6.771 | 0.547 | 0.393 | 8.0% | 1,032 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 7.108 | 6.977 | 0.648 | 0.465 | 9.1% | 4,960 | 0.17 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 50.388 | 49.773 | 3.929 | 2.821 | 7.8% | 84,022,936 | 2800.76 | 211/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.041 | 0.003 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.043 | 0.042 | 0.004 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.239 | 0.229 | 0.028 | 119,224 | OK |
