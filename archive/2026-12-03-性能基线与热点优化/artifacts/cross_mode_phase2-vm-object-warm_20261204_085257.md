# Old8Lang 三端与 C# 性能基线报告（phase2-vm-object-warm）

## 环境信息
- 生成时间 (UTC): `2026-12-04T00:52:55.9980640Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs;  M Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/task.md";  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/test.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/; ?? Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs; ?? Old8Lang.Runtime/Bytecode/Metadata/ClassInstanceLayout.cs; ?? "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.034 | 0.028 | 0.016 | 0.020 | 46.1% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.111 | 0.108 | 0.015 | 0.019 | 13.5% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.264 | 4.290 | 0.179 | 0.223 | 4.2% | 4,736 | 0.24 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.185 | 4.197 | 0.094 | 0.117 | 2.2% | 9,128 | 0.46 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 48.995 | 37.637 | 20.515 | 25.515 | 41.9% | 110,460,096 | 5523.00 | 93/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.037 | 0.035 | 0.003 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.030 | 0.029 | 0.003 | 28,200 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.381 | 0.351 | 0.086 | 172,544 | OK |
