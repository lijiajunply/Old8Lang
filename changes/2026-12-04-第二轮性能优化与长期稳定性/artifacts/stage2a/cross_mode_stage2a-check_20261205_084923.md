# Old8Lang 三端与 C# 性能基线报告（stage2a-check）

## 环境信息
- 生成时间 (UTC): `2026-12-05T00:49:22.0625740Z`
- Git Commit: `90d5c43b06fe7b2e7b22a610d038afa067efe4c1`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.026 | 0.021 | 0.012 | 0.009 | 46.8% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.107 | 0.099 | 0.021 | 0.015 | 19.2% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.502 | 2.538 | 4.289 | 3.080 | 122.5% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.624 | 2.584 | 0.121 | 0.087 | 4.6% | 4,408 | 0.09 | 1/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 11.950 | 11.771 | 0.470 | 0.338 | 3.9% | 19,222,832 | 384.46 | 48/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.025 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.023 | 0.001 | 21,464 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.178 | 0.176 | 0.005 | 79,136 | OK |
