# Old8Lang 三端与 C# 性能基线报告（stage2c-all-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:05:17.7841300Z`
- Git Commit: `0f9187ada3ffb3cca48e7b6146fd0d8cd7381c83`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.034 | 0.028 | 0.025 | 0.018 | 73.7% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.121 | 0.113 | 0.018 | 0.013 | 14.8% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.832 | 2.586 | 2.041 | 1.465 | 53.3% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 4.834 | 2.602 | 4.506 | 3.235 | 93.2% | 4,408 | 0.09 | 1/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 15.102 | 12.561 | 4.312 | 3.096 | 28.6% | 19,222,832 | 384.46 | 47/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.036 | 0.037 | 0.007 | 0.005 | 20.5% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.152 | 0.154 | 0.012 | 0.008 | 7.6% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.820 | 6.548 | 0.967 | 0.694 | 14.2% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.696 | 6.653 | 0.340 | 0.244 | 5.1% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 46.980 | 46.692 | 1.475 | 1.059 | 3.1% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.070 | 0.067 | 0.009 | 0.007 | 13.2% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 5.156 | 5.087 | 0.194 | 0.139 | 3.8% | 4,012,264 | 80.25 | 11/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.047 | 9.110 | 0.402 | 0.288 | 4.4% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.216 | 9.332 | 0.468 | 0.336 | 5.1% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 59.999 | 58.724 | 6.887 | 4.945 | 11.5% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.262 | 0.147 | 0.484 | 0.347 | 184.8% | 880,000 | 88.00 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.768 | 3.383 | 1.376 | 0.988 | 36.5% | 5,445,008 | 544.50 | 14/6/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.019 | 2.886 | 0.658 | 0.472 | 21.8% | 1,440,736 | 144.07 | 4/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.130 | 3.201 | 0.253 | 0.182 | 8.1% | 1,444,912 | 144.49 | 4/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.544 | 44.900 | 6.026 | 4.327 | 13.5% | 62,662,752 | 6266.28 | 168/49/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.036 | 0.033 | 0.010 | 0.007 | 27.1% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.093 | 0.089 | 0.012 | 0.009 | 13.1% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.600 | 3.568 | 0.207 | 0.149 | 5.8% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.544 | 3.498 | 0.309 | 0.222 | 8.7% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 37.541 | 35.940 | 4.246 | 3.049 | 11.3% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.053 | 0.050 | 0.011 | 0.008 | 20.7% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.102 | 0.092 | 0.037 | 0.026 | 36.0% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.378 | 3.327 | 0.157 | 0.113 | 4.6% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.329 | 3.318 | 0.144 | 0.103 | 4.3% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 34.265 | 34.102 | 0.990 | 0.711 | 2.9% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.036 | 0.034 | 0.007 | 0.005 | 20.5% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.085 | 0.079 | 0.020 | 0.014 | 23.6% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.938 | 2.879 | 0.169 | 0.121 | 5.8% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.817 | 2.825 | 0.133 | 0.096 | 4.7% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 28.024 | 27.601 | 1.384 | 0.993 | 4.9% | 73,591,200 | 7359.12 | 185/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.039 | 0.036 | 0.008 | 0.006 | 19.9% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.110 | 0.067 | 0.172 | 0.123 | 156.3% | 502,456 | 50.25 | 1/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.132 | 0.900 | 0.725 | 0.521 | 64.1% | 1,865,032 | 186.50 | 5/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.199 | 1.207 | 0.025 | 0.018 | 2.1% | 404,616 | 40.46 | 0/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.419 | 1.234 | 0.471 | 0.338 | 33.2% | 408,544 | 40.85 | 3/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.500 | 8.443 | 1.050 | 0.754 | 12.4% | 11,005,392 | 1100.54 | 26/7/3 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.360 | 0.350 | 0.038 | 0.027 | 10.5% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.349 | 0.347 | 0.031 | 0.023 | 9.0% | 8,058,544 | 4029.27 | 20/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.553 | 0.557 | 0.035 | 0.025 | 6.3% | 8,056,384 | 4028.19 | 20/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.577 | 0.576 | 0.018 | 0.013 | 3.1% | 8,060,312 | 4030.16 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.536 | 2.519 | 0.120 | 0.086 | 4.7% | 8,846,624 | 4423.31 | 21/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.665 | 5.619 | 0.172 | 0.123 | 3.0% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.840 | 5.761 | 0.281 | 0.202 | 4.8% | 1,202,720 | 120.27 | 4/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.816 | 0.809 | 0.037 | 0.026 | 4.5% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.867 | 0.823 | 0.125 | 0.090 | 14.4% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 187.668 | 187.507 | 8.891 | 6.384 | 4.7% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.026 | 0.025 | 0.003 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.023 | 0.001 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.176 | 0.174 | 0.006 | 79,136 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.042 | 0.002 | 40,192 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.039 | 0.038 | 0.003 | 38,760 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.232 | 0.203 | 0.114 | 119,184 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.049 | 0.048 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.004 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.034 | 0.993 | 0.121 | 207,392 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.001 | 39,960 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.184 | 0.145 | 0.157 | 112,872 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.010 | 0.010 | 0.001 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.202 | 0.188 | 0.046 | 129,264 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.184 | 0.182 | 0.008 | 160,488 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.000 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.016 | 0.001 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.258 | 0.233 | 0.114 | 236,992 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.000 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.010 | 0.009 | 0.002 | 31,664 | OK |
| CollectionList_10k | IL.CompileIL | 0.146 | 0.134 | 0.031 | 118,272 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.007 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.123 | 0.121 | 0.006 | 86,080 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.008 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.001 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.136 | 0.131 | 0.023 | 96,408 | OK |
