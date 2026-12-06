# Old8Lang 三端与 C# 性能基线报告（phase2-vm-object）

## 环境信息
- 生成时间 (UTC): `2026-12-04T00:52:34.1174010Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs;  M Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/task.md";  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/test.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/; ?? Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs; ?? Old8Lang.Runtime/Bytecode/Metadata/ClassInstanceLayout.cs; ?? "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`2`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.048 | 0.036 | 0.033 | 0.042 | 69.6% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.119 | 0.115 | 0.020 | 0.025 | 16.8% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 15.285 | 13.714 | 5.298 | 6.589 | 34.7% | 4,736 | 0.24 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 13.402 | 13.651 | 1.119 | 1.391 | 8.3% | 9,128 | 0.46 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 87.057 | 83.779 | 57.929 | 72.047 | 66.5% | 113,410,344 | 5670.52 | 94/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.050 | 0.049 | 0.004 | 0.005 | 8.1% | 240,040 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.101 | 0.100 | 0.004 | 0.004 | 3.6% | 242,616 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 4.346 | 4.290 | 0.146 | 0.182 | 3.4% | 1,445,528 | 144.55 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 4.395 | 4.317 | 0.188 | 0.234 | 4.3% | 1,450,168 | 145.02 | 2/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.148 | 35.759 | 0.952 | 1.184 | 2.6% | 115,943,664 | 11594.37 | 96/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.038 | 0.037 | 0.003 | 0.004 | 7.5% | 88 | 0.01 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.177 | 0.179 | 0.010 | 0.013 | 5.8% | 2,664 | 0.27 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 4.618 | 4.624 | 0.086 | 0.107 | 1.9% | 5,144 | 0.51 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 4.681 | 4.723 | 0.152 | 0.189 | 3.2% | 9,992 | 1.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.093 | 26.730 | 0.740 | 0.921 | 2.7% | 73,191,416 | 7319.14 | 61/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.038 | 0.036 | 0.006 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.029 | 0.029 | 0.002 | 28,200 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.340 | 0.325 | 0.028 | 172,968 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.056 | 0.056 | 0.003 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.086 | 0.052 | 0.074 | 35,968 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 1.151 | 1.395 | 0.559 | 209,720 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.136 | 0.090 | 0.122 | 59,416 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.054 | 0.052 | 0.005 | 57,320 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.482 | 0.461 | 0.053 | 300,592 | OK |
