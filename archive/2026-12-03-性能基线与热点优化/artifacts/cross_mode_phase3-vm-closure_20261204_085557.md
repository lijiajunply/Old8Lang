# Old8Lang 三端与 C# 性能基线报告（phase3-vm-closure）

## 环境信息
- 生成时间 (UTC): `2026-12-04T00:55:54.9473490Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/task.md";  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/test.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/; ?? Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs; ?? Old8Lang.Runtime/Bytecode/Metadata/ClassInstanceLayout.cs; ?? "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.072 | 0.058 | 0.042 | 0.053 | 59.1% | 152 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 7.718 | 9.066 | 1.800 | 2.239 | 23.3% | 4,009,016 | 80.18 | 4/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 11.216 | 11.097 | 0.277 | 0.345 | 2.5% | 1,848 | 0.04 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 11.158 | 11.019 | 0.412 | 0.512 | 3.7% | 7,240 | 0.14 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 46.355 | 46.483 | 0.620 | 0.771 | 1.3% | 111,624,432 | 2232.49 | 93/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.122 | 0.098 | 0.046 | 0.058 | 38.2% | 880,040 | 88.00 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 5.775 | 5.340 | 1.202 | 1.495 | 20.8% | 5,445,048 | 544.50 | 6/4/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 4.282 | 4.234 | 0.152 | 0.189 | 3.6% | 1,682,776 | 168.28 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 4.439 | 4.480 | 0.126 | 0.156 | 2.8% | 1,687,272 | 168.73 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 43.938 | 47.400 | 5.581 | 6.941 | 12.7% | 62,662,920 | 6266.29 | 56/16/5 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.040 | 0.040 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.034 | 0.034 | 0.001 | 36,080 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.029 | 0.988 | 0.106 | 247,904 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.034 | 0.003 | 38,984 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.046 | 0.042 | 0.014 | 39,712 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.296 | 0.262 | 0.078 | 152,504 | OK |
