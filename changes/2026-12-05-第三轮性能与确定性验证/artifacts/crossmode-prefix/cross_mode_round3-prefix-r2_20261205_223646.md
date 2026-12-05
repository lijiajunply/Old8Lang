# Old8Lang 三端与 C# 性能基线报告（round3-prefix-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:36:24.9158740Z`
- Git Commit: `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.022 | 0.020 | 0.008 | 0.006 | 36.4% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.098 | 0.094 | 0.012 | 0.009 | 12.1% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 2.548 | 2.545 | 0.031 | 0.022 | 1.2% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 3.453 | 2.555 | 4.119 | 2.958 | 119.3% | 4,360 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 11.579 | 11.548 | 0.125 | 0.090 | 1.1% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.028 | 0.025 | 0.006 | 0.004 | 19.4% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.139 | 0.138 | 0.008 | 0.006 | 5.5% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.262 | 6.235 | 0.214 | 0.154 | 3.4% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.315 | 6.282 | 0.388 | 0.278 | 6.1% | 4,872 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 46.165 | 46.219 | 0.605 | 0.434 | 1.3% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.054 | 0.053 | 0.007 | 0.005 | 12.1% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.975 | 2.976 | 0.028 | 0.020 | 1.0% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.172 | 9.161 | 0.560 | 0.402 | 6.1% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.066 | 9.091 | 0.412 | 0.295 | 4.5% | 5,320 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 53.404 | 53.200 | 0.673 | 0.483 | 1.3% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.078 | 0.077 | 0.005 | 0.004 | 7.0% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.441 | 0.438 | 0.013 | 0.009 | 2.9% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.401 | 12.138 | 0.739 | 0.530 | 6.0% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.811 | 12.828 | 0.693 | 0.498 | 5.4% | 4,864 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 58.206 | 57.885 | 1.131 | 0.812 | 1.9% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.455 | 0.107 | 1.108 | 0.796 | 243.4% | 880,000 | 88.00 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.080 | 1.716 | 1.214 | 0.872 | 58.4% | 1,442,576 | 144.26 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.117 | 2.734 | 1.271 | 0.913 | 40.8% | 1,440,736 | 144.07 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.549 | 3.256 | 0.978 | 0.702 | 27.6% | 1,444,864 | 144.49 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 42.179 | 42.556 | 5.425 | 3.895 | 12.9% | 62,662,752 | 6266.28 | 170/51/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.035 | 0.034 | 0.007 | 0.005 | 19.0% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.091 | 0.087 | 0.013 | 0.009 | 14.2% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.659 | 3.590 | 0.245 | 0.176 | 6.7% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.845 | 3.753 | 0.237 | 0.170 | 6.2% | 8,000 | 0.40 | 1/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 39.526 | 39.465 | 0.934 | 0.671 | 2.4% | 111,066,240 | 5553.31 | 278/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.067 | 0.054 | 0.053 | 0.038 | 79.8% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.090 | 0.089 | 0.006 | 0.005 | 7.1% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.400 | 3.394 | 0.160 | 0.115 | 4.7% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.847 | 3.794 | 0.156 | 0.112 | 4.1% | 1,448,912 | 144.89 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 38.080 | 38.069 | 0.576 | 0.414 | 1.5% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.047 | 0.046 | 0.005 | 0.003 | 9.8% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.097 | 0.090 | 0.032 | 0.023 | 32.9% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.825 | 2.834 | 0.169 | 0.121 | 6.0% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.981 | 2.916 | 0.194 | 0.139 | 6.5% | 8,832 | 0.88 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 30.763 | 31.109 | 1.038 | 0.746 | 3.4% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.046 | 0.044 | 0.011 | 0.008 | 23.2% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.080 | 0.073 | 0.031 | 0.022 | 37.9% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.482 | 0.317 | 0.501 | 0.360 | 104.0% | 745,032 | 74.50 | 2/1/1 | OK |
| CollectionList_10k | VM.HotExecute | 1.441 | 1.233 | 0.481 | 0.345 | 33.4% | 404,616 | 40.46 | 3/1/1 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.554 | 1.252 | 0.632 | 0.454 | 40.7% | 408,496 | 40.85 | 4/1/1 | OK |
| CollectionList_10k | Interpreter.HotExecute | 9.227 | 8.989 | 1.152 | 0.827 | 12.5% | 11,005,392 | 1100.54 | 24/6/1 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.406 | 0.383 | 0.061 | 0.044 | 15.0% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.371 | 0.366 | 0.062 | 0.044 | 16.7% | 8,058,544 | 4029.27 | 19/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.599 | 0.570 | 0.054 | 0.039 | 9.0% | 8,056,384 | 4028.19 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.627 | 0.613 | 0.084 | 0.060 | 13.4% | 8,060,264 | 4030.13 | 20/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.722 | 2.645 | 0.206 | 0.148 | 7.6% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.909 | 5.833 | 0.247 | 0.177 | 4.2% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 6.055 | 5.896 | 0.433 | 0.311 | 7.1% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.856 | 0.783 | 0.146 | 0.105 | 17.1% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.841 | 0.807 | 0.104 | 0.075 | 12.3% | 4,320 | 0.43 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 196.652 | 192.031 | 22.830 | 16.393 | 11.6% | 20,962,808 | 2096.28 | 53/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.026 | 0.025 | 0.003 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.022 | 0.001 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.171 | 0.169 | 0.003 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.043 | 0.043 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.041 | 0.040 | 0.003 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.242 | 0.220 | 0.093 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.057 | 0.051 | 0.024 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.042 | 0.041 | 0.003 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.967 | 0.914 | 0.140 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.012 | 0.012 | 0.001 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.132 | 0.131 | 0.004 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.008 | 0.007 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.179 | 0.127 | 0.232 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.025 | 0.019 | 0.014 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.749 | 0.499 | 0.796 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.012 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.216 | 0.186 | 0.089 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.000 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.016 | 0.001 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.341 | 0.262 | 0.212 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.025 | 0.008 | 0.072 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.009 | 0.009 | 0.000 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.141 | 0.126 | 0.038 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.008 | 0.007 | 0.003 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.169 | 0.130 | 0.121 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.009 | 0.008 | 0.003 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.133 | 0.130 | 0.008 | 96,840 | OK |
