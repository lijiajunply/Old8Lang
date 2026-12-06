# Old8Lang 三端与 C# 性能基线报告（phase4-il-collection）

## 环境信息
- 生成时间 (UTC): `2026-12-04T01:01:51.5338920Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs;  M Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlFastCollectionHelper.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlNativeCollectionBridge.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlValueBridge.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/task.md";  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/test.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/; ?? Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs; ?? Old8Lang.Runtime/Bytecode/Metadata/ClassInstanceLayout.cs; ?? "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| CollectionList_10k | CSharp.HotExecute | 0.040 | 0.032 | 0.031 | 0.038 | 77.1% | 131,440 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.274 | 1.133 | 0.273 | 0.339 | 21.4% | 1,865,072 | 186.51 | 1/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 6.298 | 6.101 | 0.386 | 0.479 | 6.1% | 1,286,560 | 128.66 | 1/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 6.349 | 6.186 | 0.489 | 0.609 | 7.7% | 1,290,808 | 129.08 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 37.249 | 35.029 | 5.139 | 6.391 | 13.8% | 11,005,944 | 1100.59 | 11/4/2 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| CollectionList_10k | Frontend.ParseAST | 0.036 | 0.034 | 0.006 | 38,920 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.039 | 0.038 | 0.003 | 31,040 | OK |
| CollectionList_10k | IL.CompileIL | 0.299 | 0.256 | 0.109 | 157,704 | OK |
