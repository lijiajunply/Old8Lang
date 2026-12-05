# Old8Lang 三端与 C# 性能基线报告（round3-prefix-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:36:46.5638180Z`
- Git Commit: `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.043 | 0.039 | 0.020 | 0.015 | 47.2% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.136 | 0.134 | 0.018 | 0.013 | 12.8% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.942 | 2.807 | 4.919 | 3.532 | 124.8% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.911 | 2.794 | 0.223 | 0.160 | 7.6% | 4,360 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 13.205 | 13.087 | 0.501 | 0.360 | 3.8% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.048 | 0.045 | 0.010 | 0.007 | 20.0% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.170 | 0.163 | 0.023 | 0.017 | 13.8% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 7.234 | 7.249 | 0.318 | 0.228 | 4.4% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 7.225 | 7.214 | 0.296 | 0.212 | 4.1% | 4,872 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 51.080 | 50.916 | 0.684 | 0.491 | 1.3% | 84,022,896 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.069 | 0.069 | 0.003 | 0.002 | 4.0% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 3.083 | 3.049 | 0.130 | 0.093 | 4.2% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.556 | 9.485 | 0.360 | 0.259 | 3.8% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.592 | 9.508 | 0.415 | 0.298 | 4.3% | 5,320 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 60.227 | 60.400 | 1.073 | 0.770 | 1.8% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.098 | 0.096 | 0.008 | 0.006 | 8.2% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.487 | 0.477 | 0.048 | 0.034 | 9.8% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.883 | 13.639 | 0.756 | 0.543 | 5.4% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 14.327 | 14.284 | 1.012 | 0.726 | 7.1% | 4,864 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 70.318 | 65.963 | 16.853 | 12.101 | 24.0% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.139 | 0.113 | 0.055 | 0.039 | 39.4% | 880,000 | 88.00 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.916 | 1.732 | 0.687 | 0.493 | 35.9% | 1,442,576 | 144.26 | 6/4/2 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.338 | 3.130 | 0.616 | 0.443 | 18.5% | 1,440,736 | 144.07 | 3/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.969 | 2.915 | 0.225 | 0.162 | 7.6% | 1,444,864 | 144.49 | 2/1/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 46.499 | 47.946 | 6.204 | 4.455 | 13.3% | 62,662,752 | 6266.28 | 171/50/15 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.042 | 0.036 | 0.015 | 0.011 | 35.3% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.095 | 0.088 | 0.022 | 0.016 | 23.5% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.259 | 3.860 | 1.525 | 1.095 | 35.8% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.426 | 3.705 | 2.241 | 1.609 | 50.6% | 8,000 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 43.724 | 39.928 | 14.167 | 10.172 | 32.4% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.093 | 0.056 | 0.140 | 0.100 | 150.5% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.101 | 0.089 | 0.027 | 0.020 | 27.2% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.927 | 3.886 | 0.239 | 0.172 | 6.1% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.844 | 3.845 | 0.250 | 0.180 | 6.5% | 1,448,912 | 144.89 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 42.261 | 42.185 | 0.949 | 0.681 | 2.2% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.055 | 0.052 | 0.011 | 0.008 | 20.7% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.104 | 0.094 | 0.032 | 0.023 | 30.9% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.236 | 3.226 | 0.250 | 0.180 | 7.7% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.093 | 3.081 | 0.230 | 0.165 | 7.4% | 8,832 | 0.88 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 32.781 | 32.837 | 0.665 | 0.478 | 2.0% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.046 | 0.043 | 0.008 | 0.006 | 16.8% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.086 | 0.072 | 0.032 | 0.023 | 37.5% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.694 | 0.348 | 0.572 | 0.411 | 82.4% | 745,032 | 74.50 | 1/1/1 | OK |
| CollectionList_10k | VM.HotExecute | 1.683 | 1.380 | 0.698 | 0.501 | 41.4% | 404,616 | 40.46 | 4/1/1 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.651 | 1.370 | 0.638 | 0.458 | 38.6% | 408,496 | 40.85 | 3/1/1 | OK |
| CollectionList_10k | Interpreter.HotExecute | 10.188 | 9.808 | 1.347 | 0.967 | 13.2% | 11,005,392 | 1100.54 | 25/6/1 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.456 | 0.446 | 0.089 | 0.064 | 19.6% | 8,055,968 | 4027.98 | 20/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.483 | 0.414 | 0.164 | 0.118 | 34.0% | 8,058,544 | 4029.27 | 21/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.661 | 0.616 | 0.160 | 0.115 | 24.2% | 8,056,384 | 4028.19 | 19/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.690 | 0.649 | 0.106 | 0.076 | 15.3% | 8,060,264 | 4030.13 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.894 | 2.848 | 0.286 | 0.205 | 9.9% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 6.099 | 5.937 | 0.851 | 0.611 | 14.0% | 480,000 | 48.00 | 0/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 6.483 | 6.022 | 1.528 | 1.097 | 23.6% | 1,202,720 | 120.27 | 4/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.886 | 0.820 | 0.266 | 0.191 | 30.0% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.911 | 0.844 | 0.192 | 0.138 | 21.1% | 4,320 | 0.43 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 192.307 | 189.115 | 11.228 | 8.062 | 5.8% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.029 | 0.027 | 0.006 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.025 | 0.024 | 0.004 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.231 | 0.190 | 0.104 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.060 | 0.048 | 0.027 | 40,192 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.041 | 0.040 | 0.002 | 38,760 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.310 | 0.219 | 0.276 | 120,344 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.053 | 0.050 | 0.009 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.052 | 0.046 | 0.020 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.071 | 1.010 | 0.162 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.014 | 0.013 | 0.003 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.138 | 0.137 | 0.006 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.173 | 0.129 | 0.186 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.010 | 0.009 | 0.001 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.010 | 0.008 | 0.005 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.245 | 0.186 | 0.141 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.014 | 0.012 | 0.006 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.015 | 0.011 | 0.010 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.274 | 0.237 | 0.119 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.015 | 0.015 | 0.001 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.021 | 0.017 | 0.012 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.396 | 0.319 | 0.279 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.009 | 0.008 | 0.004 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.009 | 0.009 | 0.001 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.159 | 0.133 | 0.043 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.010 | 0.007 | 0.006 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.184 | 0.140 | 0.125 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.008 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.013 | 0.011 | 0.006 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.181 | 0.141 | 0.105 | 96,840 | OK |
