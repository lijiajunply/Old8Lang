# Old8Lang 三端与 C# 性能基线报告（round2-baseline-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-04T12:58:28.0262860Z`
- Git Commit: `ec644586dfd88ce8642c4072100954fa2ddbc7ef`
- 工作区状态: `M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.048 | 0.041 | 0.027 | 0.020 | 57.2% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.148 | 0.134 | 0.048 | 0.035 | 32.8% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 4.369 | 4.483 | 0.383 | 0.275 | 8.8% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 5.345 | 4.435 | 4.489 | 3.223 | 84.0% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 14.015 | 13.863 | 0.807 | 0.579 | 5.8% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.047 | 0.045 | 0.008 | 0.006 | 17.1% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.182 | 0.166 | 0.060 | 0.043 | 32.7% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 9.968 | 9.553 | 1.999 | 1.435 | 20.1% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 9.663 | 9.427 | 0.857 | 0.616 | 8.9% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 54.620 | 53.238 | 7.702 | 5.530 | 14.1% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.087 | 0.069 | 0.036 | 0.026 | 40.7% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 7.623 | 6.966 | 1.415 | 1.016 | 18.6% | 4,012,264 | 80.25 | 11/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 14.172 | 13.419 | 1.782 | 1.280 | 12.6% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 15.621 | 13.792 | 6.612 | 4.748 | 42.3% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 74.059 | 66.203 | 23.248 | 16.693 | 31.4% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.388 | 0.118 | 0.810 | 0.581 | 208.8% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 4.333 | 3.547 | 2.234 | 1.604 | 51.6% | 5,445,008 | 544.50 | 15/6/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.848 | 3.761 | 0.300 | 0.216 | 7.8% | 1,680,704 | 168.07 | 7/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.911 | 3.764 | 0.416 | 0.299 | 10.6% | 1,684,880 | 168.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 47.527 | 45.798 | 7.813 | 5.610 | 16.4% | 62,662,760 | 6266.28 | 172/50/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.037 | 0.034 | 0.014 | 0.010 | 38.2% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.097 | 0.091 | 0.022 | 0.016 | 22.6% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.485 | 4.415 | 0.289 | 0.207 | 6.4% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.551 | 4.439 | 0.432 | 0.311 | 9.5% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 37.846 | 36.797 | 5.446 | 3.911 | 14.4% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.064 | 0.052 | 0.041 | 0.029 | 63.5% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.112 | 0.092 | 0.077 | 0.055 | 68.3% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 4.329 | 4.340 | 0.130 | 0.093 | 3.0% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 4.124 | 4.064 | 0.248 | 0.178 | 6.0% | 1,448,960 | 144.90 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.176 | 36.052 | 1.230 | 0.883 | 3.4% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.046 | 0.045 | 0.005 | 0.004 | 11.5% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.102 | 0.093 | 0.025 | 0.018 | 24.9% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.412 | 3.385 | 0.135 | 0.097 | 4.0% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.574 | 3.524 | 0.206 | 0.148 | 5.8% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 28.278 | 28.226 | 0.568 | 0.408 | 2.0% | 73,591,200 | 7359.12 | 185/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.042 | 0.041 | 0.005 | 0.004 | 13.1% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.084 | 0.072 | 0.036 | 0.026 | 43.1% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.282 | 0.881 | 0.953 | 0.685 | 74.4% | 1,865,032 | 186.50 | 5/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 3.429 | 3.182 | 0.999 | 0.718 | 29.1% | 1,285,008 | 128.50 | 3/1/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 3.405 | 3.227 | 0.836 | 0.600 | 24.5% | 1,288,936 | 128.89 | 3/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.877 | 8.998 | 0.868 | 0.623 | 9.8% | 10,365,392 | 1036.54 | 27/7/3 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.386 | 0.366 | 0.068 | 0.049 | 17.7% | 8,055,968 | 4027.98 | 20/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.363 | 0.344 | 0.058 | 0.042 | 16.0% | 8,058,544 | 4029.27 | 20/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.614 | 0.582 | 0.111 | 0.079 | 18.0% | 8,056,576 | 4028.29 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.619 | 0.601 | 0.077 | 0.056 | 12.5% | 8,060,504 | 4030.25 | 19/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.551 | 2.538 | 0.140 | 0.100 | 5.5% | 8,846,624 | 4423.31 | 23/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.916 | 5.673 | 0.558 | 0.400 | 9.4% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 6.048 | 5.776 | 0.529 | 0.380 | 8.7% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 1.158 | 1.124 | 0.107 | 0.077 | 9.2% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 1.233 | 1.173 | 0.270 | 0.194 | 21.9% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 193.320 | 184.709 | 20.734 | 14.888 | 10.7% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.032 | 0.026 | 0.015 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.024 | 0.024 | 0.001 | 21,416 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.190 | 0.189 | 0.010 | 79,136 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.055 | 0.044 | 0.021 | 40,192 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.040 | 0.039 | 0.003 | 38,016 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.285 | 0.202 | 0.219 | 119,184 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.050 | 0.048 | 0.004 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.042 | 0.042 | 0.004 | 36,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.134 | 0.991 | 0.269 | 207,392 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.020 | 0.019 | 0.011 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.014 | 0.012 | 0.006 | 39,296 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.246 | 0.163 | 0.244 | 112,872 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 27,952 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.207 | 0.184 | 0.065 | 129,264 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 35,680 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.186 | 0.182 | 0.011 | 160,488 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.001 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.016 | 0.001 | 56,720 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.275 | 0.247 | 0.061 | 236,992 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.008 | 0.007 | 0.001 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.009 | 0.008 | 0.000 | 30,896 | OK |
| CollectionList_10k | IL.CompileIL | 0.157 | 0.137 | 0.089 | 118,272 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.009 | 0.006 | 0.013 | 22,048 | OK |
| StringConcat_2k | IL.CompileIL | 0.168 | 0.126 | 0.103 | 86,080 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 34,192 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.162 | 0.130 | 0.122 | 96,408 | OK |
