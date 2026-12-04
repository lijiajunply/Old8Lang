# Old8Lang 三端与 C# 性能基线报告（phase2-vm-poly）

## 环境信息
- 生成时间 (UTC): `2026-12-04T00:52:36.7614240Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs;  M Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/task.md";  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/test.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/; ?? Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs; ?? Old8Lang.Runtime/Bytecode/Metadata/ClassInstanceLayout.cs; ?? "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`2`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.051 | 0.040 | 0.034 | 0.042 | 65.9% | 88 | 0.01 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.225 | 0.222 | 0.022 | 0.028 | 9.9% | 2,664 | 0.27 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 15.022 | 13.544 | 5.155 | 6.411 | 34.3% | 5,144 | 0.51 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 12.913 | 13.007 | 1.032 | 1.284 | 8.0% | 9,992 | 1.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 72.117 | 58.929 | 46.328 | 57.618 | 64.2% | 75,078,520 | 7507.85 | 62/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.064 | 0.062 | 0.005 | 59,416 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.065 | 0.064 | 0.003 | 57,320 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.505 | 0.487 | 0.041 | 301,952 | OK |
