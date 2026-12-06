# Old8Lang 三端与 C# 性能基线报告（phase1-baseline）

## 环境信息
- 生成时间 (UTC): `2026-12-04T00:36:11.2944160Z`
- Git Commit: `9080aec6aca28238e2fa04bb0237770233345a6f`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs;  M Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs;  M Old8Lang.Benchmarks/Tests/BenchmarkArgumentParserTests.cs; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`2`, Iterations=`7`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.050 | 0.037 | 0.043 | 0.054 | 86.4% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.138 | 0.134 | 0.018 | 0.023 | 13.3% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 8.075 | 10.160 | 3.235 | 4.023 | 40.1% | 1,184 | 0.02 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 7.460 | 7.156 | 2.980 | 3.706 | 39.9% | 4,528 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 35.886 | 12.126 | 31.752 | 39.490 | 88.5% | 19,222,832 | 384.46 | 16/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.043 | 0.041 | 0.005 | 0.006 | 11.3% | 40 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.181 | 0.178 | 0.008 | 0.010 | 4.4% | 2,616 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 18.505 | 10.415 | 11.264 | 14.009 | 60.9% | 1,808 | 0.06 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 17.166 | 11.059 | 8.522 | 10.599 | 49.6% | 5,152 | 0.17 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 76.358 | 53.271 | 35.402 | 44.029 | 46.4% | 84,022,936 | 2800.76 | 71/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.072 | 0.069 | 0.011 | 0.014 | 15.8% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 8.249 | 8.133 | 1.334 | 1.659 | 16.2% | 4,012,264 | 80.25 | 4/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 14.475 | 14.895 | 0.730 | 0.908 | 5.0% | 1,040 | 0.02 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 14.090 | 14.415 | 0.844 | 1.050 | 6.0% | 5,528 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 56.863 | 55.794 | 2.620 | 3.258 | 4.6% | 111,624,392 | 2232.49 | 93/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.132 | 0.109 | 0.070 | 0.087 | 52.8% | 880,000 | 88.00 | 1/1/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 4.423 | 4.671 | 0.929 | 1.156 | 21.0% | 5,445,008 | 544.50 | 4/1/0 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 4.383 | 4.397 | 0.302 | 0.376 | 6.9% | 2,001,360 | 200.14 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 4.311 | 4.331 | 0.194 | 0.242 | 4.5% | 2,004,952 | 200.50 | 1/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 46.941 | 48.211 | 3.912 | 4.865 | 8.3% | 62,662,808 | 6266.28 | 59/19/6 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.040 | 0.041 | 0.009 | 0.011 | 22.6% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.099 | 0.090 | 0.018 | 0.022 | 17.8% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 7.230 | 7.690 | 0.799 | 0.993 | 11.0% | 1,185,880 | 59.29 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 7.169 | 7.614 | 0.907 | 1.128 | 12.6% | 1,189,464 | 59.47 | 1/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 40.304 | 38.211 | 6.342 | 7.888 | 15.7% | 111,066,240 | 5553.31 | 94/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.083 | 0.056 | 0.076 | 0.095 | 91.9% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.100 | 0.098 | 0.009 | 0.011 | 8.6% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 15.303 | 14.533 | 1.718 | 2.137 | 11.2% | 13,825,384 | 1382.54 | 11/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 14.717 | 14.033 | 1.534 | 1.908 | 10.4% | 13,829,216 | 1382.92 | 12/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 35.852 | 35.086 | 2.015 | 2.506 | 5.6% | 116,263,560 | 11626.36 | 97/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.041 | 0.040 | 0.007 | 0.008 | 16.3% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.145 | 0.160 | 0.046 | 0.057 | 31.8% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 12.328 | 12.313 | 0.521 | 0.647 | 4.2% | 5,107,200 | 510.72 | 4/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 12.281 | 12.299 | 0.438 | 0.545 | 3.6% | 5,111,240 | 511.12 | 3/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.436 | 27.486 | 1.116 | 1.388 | 4.1% | 73,591,200 | 7359.12 | 63/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.041 | 0.041 | 0.002 | 0.003 | 5.5% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1694.652 | 1695.569 | 6.478 | 8.057 | 0.4% | 6,006,127,392 | 600612.74 | 5348/1899/1057 | OK |
| CollectionList_10k | VM.HotExecute | 2.564 | 2.558 | 0.069 | 0.085 | 2.7% | 1,365,712 | 136.57 | 0/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 2.564 | 2.573 | 0.089 | 0.111 | 3.5% | 1,369,056 | 136.91 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 9.498 | 9.519 | 0.166 | 0.207 | 1.8% | 10,365,392 | 1036.54 | 7/7/0 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.346 | 0.302 | 0.121 | 0.150 | 34.9% | 8,055,968 | 4027.98 | 7/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.297 | 0.296 | 0.011 | 0.013 | 3.6% | 8,058,544 | 4029.27 | 7/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.554 | 0.548 | 0.059 | 0.073 | 10.6% | 8,057,288 | 4028.64 | 6/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.588 | 0.575 | 0.038 | 0.048 | 6.5% | 8,060,632 | 4030.32 | 7/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.480 | 2.427 | 0.214 | 0.266 | 8.6% | 8,846,624 | 4423.31 | 7/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.468 | 5.352 | 0.186 | 0.232 | 3.4% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.444 | 5.458 | 0.072 | 0.090 | 1.3% | 1,202,720 | 120.27 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 1.364 | 1.347 | 0.080 | 0.100 | 5.9% | 1,144 | 0.11 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 1.289 | 1.299 | 0.043 | 0.053 | 3.3% | 4,488 | 0.45 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 173.549 | 172.187 | 3.432 | 4.268 | 2.0% | 20,962,808 | 2096.28 | 18/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.026 | 0.024 | 0.003 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.025 | 0.024 | 0.004 | 21,416 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.230 | 0.221 | 0.021 | 110,672 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.071 | 0.052 | 0.045 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.048 | 0.048 | 0.005 | 38,056 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.283 | 0.276 | 0.011 | 160,184 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.057 | 0.059 | 0.006 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.059 | 0.048 | 0.022 | 36,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.150 | 1.048 | 0.270 | 247,864 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.019 | 0.018 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.024 | 0.022 | 0.003 | 39,608 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.212 | 0.177 | 0.064 | 152,464 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.019 | 0.018 | 0.003 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.010 | 0.009 | 0.001 | 27,952 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.256 | 0.221 | 0.062 | 172,376 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.013 | 0.013 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.013 | 0.013 | 0.001 | 35,680 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.240 | 0.227 | 0.043 | 209,192 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.015 | 0.015 | 0.001 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.019 | 0.019 | 0.002 | 56,720 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.376 | 0.281 | 0.220 | 300,424 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.010 | 0.009 | 0.003 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.009 | 0.009 | 0.001 | 30,896 | OK |
| CollectionList_10k | IL.CompileIL | 0.135 | 0.133 | 0.009 | 157,600 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.019 | 0.007 | 0.029 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.006 | 0.001 | 22,048 | OK |
| StringConcat_2k | IL.CompileIL | 0.128 | 0.126 | 0.012 | 119,144 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.001 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.002 | 34,192 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.139 | 0.136 | 0.012 | 135,912 | OK |
