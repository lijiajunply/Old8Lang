# Old8Lang 三端与 C# 性能基线报告（final-after-all-opts）

## 环境信息
- 生成时间 (UTC): `2026-12-04T01:51:55.9382550Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs;  M Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs;  M Old8Lang.Runtime/Bytecode/Closures/ClosureEnvironment.cs;  M Old8Lang.Runtime/Bytecode/Metadata/BytecodeObjectInstance.cs;  M Old8Lang.Runtime/Bytecode/Metadata/FunctionMetadata.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlFastCollectionHelper.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlNativeCollectionBridge.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlValueBridge.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.ControlFlow.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs;  M Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/task.md";  M "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/test.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/; ?? Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs; ?? Old8Lang.Runtime/Bytecode/Metadata/ClassInstanceLayout.cs; ?? "changes/2026-12-03-\346\200\247\350\203\275\345\237\272\347\272\277\344\270\216\347\203\255\347\202\271\344\274\230\345\214\226/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.036 | 0.022 | 0.037 | 0.046 | 103.0% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.104 | 0.097 | 0.018 | 0.022 | 17.2% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 6.531 | 6.521 | 0.068 | 0.085 | 1.0% | 1,992 | 0.04 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 6.567 | 6.563 | 0.052 | 0.064 | 0.8% | 6,240 | 0.12 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 21.033 | 21.063 | 0.190 | 0.236 | 0.9% | 19,222,832 | 384.46 | 16/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.037 | 0.036 | 0.006 | 0.008 | 16.8% | 40 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.163 | 0.154 | 0.026 | 0.033 | 16.2% | 2,616 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 8.395 | 8.359 | 0.207 | 0.258 | 2.5% | 3,064 | 0.10 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 8.434 | 8.403 | 0.162 | 0.202 | 1.9% | 7,312 | 0.24 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 43.381 | 43.470 | 0.558 | 0.695 | 1.3% | 84,022,936 | 2800.76 | 71/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.057 | 0.058 | 0.002 | 0.002 | 2.7% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.730 | 7.222 | 0.942 | 1.171 | 14.0% | 4,012,264 | 80.25 | 4/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 11.876 | 11.977 | 0.332 | 0.413 | 2.8% | 1,808 | 0.04 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 12.029 | 11.955 | 0.255 | 0.317 | 2.1% | 7,200 | 0.14 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 52.444 | 51.723 | 1.523 | 1.895 | 2.9% | 111,624,392 | 2232.49 | 93/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.104 | 0.091 | 0.025 | 0.031 | 24.3% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 5.106 | 3.970 | 3.268 | 4.065 | 64.0% | 5,445,008 | 544.50 | 6/3/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.278 | 3.179 | 0.252 | 0.314 | 7.7% | 1,682,736 | 168.27 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.330 | 3.300 | 0.187 | 0.233 | 5.6% | 1,687,232 | 168.72 | 1/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 37.091 | 35.413 | 5.163 | 6.421 | 13.9% | 62,662,752 | 6266.28 | 56/15/5 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.036 | 0.032 | 0.012 | 0.015 | 34.1% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.095 | 0.091 | 0.022 | 0.028 | 23.6% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.402 | 4.312 | 0.318 | 0.396 | 7.2% | 5,912 | 0.30 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.419 | 4.355 | 0.258 | 0.321 | 5.8% | 10,400 | 0.52 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 33.089 | 32.888 | 0.861 | 1.071 | 2.6% | 111,066,240 | 5553.31 | 93/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.069 | 0.046 | 0.057 | 0.071 | 81.9% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.084 | 0.084 | 0.004 | 0.005 | 4.9% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 4.013 | 4.016 | 0.120 | 0.149 | 3.0% | 1,446,704 | 144.67 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.905 | 3.875 | 0.204 | 0.254 | 5.2% | 1,451,440 | 145.14 | 1/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 32.623 | 32.193 | 1.574 | 1.958 | 4.8% | 116,263,560 | 11626.36 | 97/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.039 | 0.041 | 0.004 | 0.005 | 9.4% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.147 | 0.154 | 0.030 | 0.037 | 20.1% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.472 | 3.477 | 0.073 | 0.091 | 2.1% | 6,808 | 0.68 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.364 | 3.327 | 0.188 | 0.234 | 5.6% | 11,752 | 1.18 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 25.819 | 26.148 | 0.960 | 1.194 | 3.7% | 73,591,200 | 7359.12 | 62/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.029 | 0.029 | 0.004 | 0.006 | 15.6% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.078 | 0.810 | 0.387 | 0.481 | 35.9% | 1,865,032 | 186.50 | 1/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 3.303 | 3.036 | 0.475 | 0.591 | 14.4% | 1,286,520 | 128.65 | 2/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 3.305 | 3.266 | 0.646 | 0.804 | 19.6% | 1,290,768 | 129.08 | 1/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.057 | 8.052 | 0.714 | 0.889 | 8.9% | 11,005,392 | 1100.54 | 9/3/1 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.319 | 0.313 | 0.022 | 0.027 | 6.7% | 8,055,968 | 4027.98 | 7/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.291 | 0.304 | 0.036 | 0.045 | 12.3% | 8,058,544 | 4029.27 | 6/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.556 | 0.549 | 0.015 | 0.019 | 2.7% | 8,058,088 | 4029.04 | 7/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.561 | 0.556 | 0.059 | 0.073 | 10.5% | 8,062,336 | 4031.17 | 6/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.280 | 2.266 | 0.064 | 0.079 | 2.8% | 8,846,624 | 4423.31 | 8/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.189 | 5.093 | 0.204 | 0.254 | 3.9% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.188 | 5.180 | 0.088 | 0.109 | 1.7% | 1,202,720 | 120.27 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 1.131 | 1.107 | 0.051 | 0.063 | 4.5% | 1,952 | 0.20 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 1.143 | 1.144 | 0.024 | 0.029 | 2.1% | 6,200 | 0.62 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 168.962 | 168.780 | 0.952 | 1.184 | 0.6% | 20,962,808 | 2096.28 | 18/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.027 | 0.024 | 0.008 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.021 | 0.021 | 0.001 | 21,416 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.193 | 0.191 | 0.007 | 110,672 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.047 | 0.048 | 0.003 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.050 | 0.052 | 0.003 | 38,056 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.277 | 0.280 | 0.006 | 160,184 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.060 | 0.061 | 0.004 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.035 | 0.034 | 0.001 | 36,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.987 | 0.925 | 0.125 | 247,864 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.017 | 0.017 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.024 | 0.025 | 0.002 | 39,608 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.166 | 0.159 | 0.016 | 152,464 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.017 | 0.017 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 27,952 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.193 | 0.193 | 0.007 | 172,376 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.014 | 0.012 | 0.005 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.012 | 0.012 | 0.001 | 35,680 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.225 | 0.207 | 0.036 | 209,192 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.017 | 0.016 | 0.004 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.018 | 0.017 | 0.002 | 56,720 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.248 | 0.244 | 0.013 | 300,424 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.000 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.009 | 0.008 | 0.000 | 30,896 | OK |
| CollectionList_10k | IL.CompileIL | 0.133 | 0.131 | 0.004 | 157,600 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.005 | 0.000 | 22,048 | OK |
| StringConcat_2k | IL.CompileIL | 0.120 | 0.118 | 0.003 | 119,144 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.009 | 0.009 | 0.000 | 34,192 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.132 | 0.128 | 0.010 | 135,912 | OK |
