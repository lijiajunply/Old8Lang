# Old8Lang 三端与 C# 性能基线报告（stage4-col-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:27:45.9062480Z`
- Git Commit: `5340222d2d68ec8652722c1dcc193b67c458d0bc`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs;  M Old8Lang.Runtime/Execution/OperationHelpers/InstanceMethodTypeResolver.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlDynamicArithmetic.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| CollectionList_10k | CSharp.HotExecute | 0.127 | 0.044 | 0.288 | 0.207 | 225.8% | 131,440 | 13.14 | 1/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.134 | 0.081 | 0.213 | 0.153 | 159.2% | 502,496 | 50.25 | 1/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 2.423 | 2.268 | 0.851 | 0.611 | 35.1% | 1,865,072 | 186.51 | 5/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 4.577 | 3.157 | 5.528 | 3.969 | 120.8% | 404,656 | 40.47 | 1/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 3.288 | 3.143 | 0.548 | 0.394 | 16.7% | 408,584 | 40.86 | 2/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 26.333 | 15.814 | 17.151 | 12.315 | 65.1% | 10,365,944 | 1036.59 | 25/7/3 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| CollectionList_10k | Frontend.ParseAST | 0.044 | 0.041 | 0.009 | 38,920 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.054 | 0.052 | 0.003 | 31,808 | OK |
| CollectionList_10k | IL.CompileIL | 0.339 | 0.282 | 0.182 | 118,792 | OK |
