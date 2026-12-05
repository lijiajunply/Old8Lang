# Old8Lang 三端与 C# 性能基线报告（round3-prefix-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:36:03.5575950Z`
- Git Commit: `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.024 | 0.021 | 0.014 | 0.010 | 55.6% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.098 | 0.093 | 0.014 | 0.010 | 14.0% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 5.153 | 5.135 | 4.831 | 3.469 | 93.7% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 4.362 | 5.155 | 1.487 | 1.067 | 34.1% | 4,360 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 15.530 | 12.248 | 5.611 | 4.029 | 36.1% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.032 | 0.027 | 0.010 | 0.007 | 32.6% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.148 | 0.138 | 0.041 | 0.030 | 27.8% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.648 | 6.583 | 0.310 | 0.223 | 4.7% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.583 | 6.522 | 0.263 | 0.189 | 4.0% | 4,872 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 45.896 | 45.958 | 0.724 | 0.520 | 1.6% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.053 | 0.052 | 0.005 | 0.004 | 10.1% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.796 | 2.798 | 0.049 | 0.035 | 1.8% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.737 | 8.644 | 0.464 | 0.333 | 5.3% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.977 | 8.991 | 0.367 | 0.263 | 4.1% | 5,320 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 53.333 | 53.209 | 0.495 | 0.356 | 0.9% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.079 | 0.078 | 0.005 | 0.004 | 6.5% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.434 | 0.431 | 0.009 | 0.006 | 2.0% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.404 | 12.307 | 0.588 | 0.422 | 4.7% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.480 | 12.408 | 0.781 | 0.560 | 6.3% | 4,864 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 58.692 | 58.562 | 0.649 | 0.466 | 1.1% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.103 | 0.088 | 0.036 | 0.026 | 35.0% | 880,000 | 88.00 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.001 | 1.611 | 1.193 | 0.857 | 59.6% | 1,442,576 | 144.26 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.287 | 3.134 | 0.596 | 0.428 | 18.1% | 1,440,736 | 144.07 | 6/4/2 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.793 | 2.802 | 0.101 | 0.073 | 3.6% | 1,444,864 | 144.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 37.857 | 39.620 | 5.181 | 3.720 | 13.7% | 62,662,752 | 6266.28 | 170/49/15 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.054 | 0.035 | 0.071 | 0.051 | 131.8% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.102 | 0.087 | 0.032 | 0.023 | 31.2% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 7.403 | 4.317 | 11.941 | 8.574 | 161.3% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 6.361 | 4.179 | 8.270 | 5.938 | 130.0% | 8,000 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 54.409 | 50.929 | 22.217 | 15.953 | 40.8% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.068 | 0.053 | 0.050 | 0.036 | 73.9% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.097 | 0.087 | 0.026 | 0.018 | 26.5% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.677 | 3.582 | 0.412 | 0.296 | 11.2% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.532 | 3.465 | 0.217 | 0.156 | 6.1% | 1,448,912 | 144.89 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 39.906 | 36.063 | 12.178 | 8.745 | 30.5% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.049 | 0.048 | 0.008 | 0.006 | 16.3% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.101 | 0.090 | 0.029 | 0.021 | 28.4% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.027 | 2.950 | 0.225 | 0.162 | 7.4% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.800 | 2.760 | 0.185 | 0.133 | 6.6% | 8,832 | 0.88 | 1/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 28.466 | 27.626 | 2.832 | 2.033 | 9.9% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.039 | 0.040 | 0.005 | 0.004 | 12.5% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.111 | 0.071 | 0.164 | 0.118 | 147.5% | 502,456 | 50.25 | 1/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.311 | 0.305 | 0.153 | 0.110 | 49.1% | 745,032 | 74.50 | 0/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.212 | 1.204 | 0.032 | 0.023 | 2.6% | 404,616 | 40.46 | 0/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.337 | 1.226 | 0.431 | 0.309 | 32.2% | 408,496 | 40.85 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 9.076 | 9.466 | 1.181 | 0.848 | 13.0% | 11,005,392 | 1100.54 | 30/10/5 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.348 | 0.337 | 0.025 | 0.018 | 7.2% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.327 | 0.330 | 0.030 | 0.022 | 9.3% | 8,058,544 | 4029.27 | 19/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.536 | 0.532 | 0.012 | 0.009 | 2.2% | 8,056,384 | 4028.19 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.557 | 0.562 | 0.033 | 0.024 | 6.0% | 8,060,264 | 4030.13 | 19/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.512 | 2.456 | 0.117 | 0.084 | 4.6% | 8,846,624 | 4423.31 | 23/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.577 | 5.550 | 0.129 | 0.093 | 2.3% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.686 | 5.650 | 0.122 | 0.088 | 2.1% | 1,202,720 | 120.27 | 2/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.783 | 0.780 | 0.013 | 0.009 | 1.6% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.819 | 0.790 | 0.134 | 0.096 | 16.4% | 4,320 | 0.43 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 175.697 | 175.202 | 2.657 | 1.908 | 1.5% | 20,962,808 | 2096.28 | 54/1/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.025 | 0.002 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.024 | 0.023 | 0.001 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.176 | 0.174 | 0.006 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.042 | 0.002 | 40,192 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.041 | 0.040 | 0.002 | 38,760 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.256 | 0.203 | 0.239 | 120,344 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.045 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.040 | 0.040 | 0.003 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.841 | 0.820 | 0.089 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.013 | 0.012 | 0.001 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.133 | 0.132 | 0.003 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.173 | 0.125 | 0.213 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.368 | 0.177 | 0.583 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.237 | 0.225 | 0.050 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.013 | 0.013 | 0.000 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.015 | 0.000 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.334 | 0.267 | 0.239 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.027 | 0.018 | 0.015 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.049 | 0.022 | 0.099 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.209 | 0.139 | 0.133 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.035 | 0.005 | 0.137 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.118 | 0.117 | 0.002 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.003 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.125 | 0.125 | 0.003 | 96,840 | OK |
