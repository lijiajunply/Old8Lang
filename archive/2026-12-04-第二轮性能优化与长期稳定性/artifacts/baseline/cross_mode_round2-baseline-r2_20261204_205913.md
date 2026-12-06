# Old8Lang 三端与 C# 性能基线报告（round2-baseline-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-04T12:58:49.5412400Z`
- Git Commit: `ec644586dfd88ce8642c4072100954fa2ddbc7ef`
- 工作区状态: `M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.044 | 0.040 | 0.021 | 0.015 | 47.7% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.141 | 0.133 | 0.028 | 0.020 | 19.8% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 5.640 | 4.704 | 5.102 | 3.663 | 90.5% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 4.643 | 4.568 | 0.612 | 0.439 | 13.2% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 14.394 | 14.002 | 1.478 | 1.061 | 10.3% | 19,222,512 | 384.45 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.046 | 0.043 | 0.010 | 0.007 | 22.2% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.168 | 0.162 | 0.024 | 0.017 | 14.0% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 9.448 | 9.231 | 0.580 | 0.416 | 6.1% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 9.438 | 9.315 | 0.547 | 0.392 | 5.8% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 53.477 | 52.934 | 2.607 | 1.872 | 4.9% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.084 | 0.071 | 0.026 | 0.019 | 31.5% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 8.592 | 7.507 | 2.412 | 1.732 | 28.1% | 4,012,264 | 80.25 | 11/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 18.308 | 14.810 | 10.287 | 7.387 | 56.2% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 17.566 | 14.933 | 6.675 | 4.793 | 38.0% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 86.655 | 78.248 | 29.896 | 21.467 | 34.5% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.264 | 0.143 | 0.475 | 0.341 | 179.7% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 4.953 | 3.962 | 2.396 | 1.720 | 48.4% | 5,445,008 | 544.50 | 15/6/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 4.587 | 4.276 | 1.272 | 0.913 | 27.7% | 1,680,704 | 168.07 | 7/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 4.469 | 4.294 | 0.593 | 0.425 | 13.3% | 1,684,880 | 168.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 54.592 | 55.512 | 5.974 | 4.290 | 10.9% | 62,662,760 | 6266.28 | 172/50/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.040 | 0.033 | 0.019 | 0.014 | 46.9% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.101 | 0.091 | 0.031 | 0.022 | 30.2% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.907 | 4.946 | 0.312 | 0.224 | 6.4% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.784 | 4.819 | 0.279 | 0.200 | 5.8% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 41.040 | 40.195 | 2.427 | 1.743 | 5.9% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.099 | 0.058 | 0.179 | 0.129 | 181.2% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.129 | 0.097 | 0.104 | 0.074 | 80.6% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 5.818 | 5.544 | 1.386 | 0.995 | 23.8% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 5.202 | 4.924 | 0.988 | 0.709 | 19.0% | 1,448,960 | 144.90 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 53.663 | 47.536 | 16.984 | 12.195 | 31.6% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.046 | 0.045 | 0.007 | 0.005 | 15.1% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.098 | 0.094 | 0.018 | 0.013 | 18.4% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 4.056 | 3.606 | 1.233 | 0.885 | 30.4% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 4.051 | 3.814 | 0.841 | 0.604 | 20.8% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 32.083 | 30.819 | 4.352 | 3.125 | 13.6% | 73,591,200 | 7359.12 | 185/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.083 | 0.042 | 0.167 | 0.120 | 201.3% | 131,400 | 13.14 | 1/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.078 | 0.073 | 0.024 | 0.017 | 31.1% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.451 | 0.711 | 1.249 | 0.897 | 86.0% | 1,865,032 | 186.50 | 5/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 3.995 | 2.870 | 3.044 | 2.186 | 76.2% | 1,285,008 | 128.50 | 2/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 4.137 | 2.954 | 2.257 | 1.620 | 54.6% | 1,288,936 | 128.89 | 4/3/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 9.270 | 8.671 | 2.391 | 1.717 | 25.8% | 10,365,392 | 1036.54 | 25/7/3 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.511 | 0.411 | 0.262 | 0.188 | 51.3% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.446 | 0.381 | 0.175 | 0.125 | 39.1% | 8,058,544 | 4029.27 | 19/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.770 | 0.661 | 0.298 | 0.214 | 38.7% | 8,056,576 | 4028.29 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.694 | 0.657 | 0.109 | 0.078 | 15.6% | 8,060,504 | 4030.25 | 20/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 3.101 | 2.940 | 0.470 | 0.338 | 15.2% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.966 | 5.779 | 0.430 | 0.309 | 7.2% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 6.119 | 6.148 | 0.367 | 0.263 | 6.0% | 1,202,720 | 120.27 | 4/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 1.184 | 1.164 | 0.086 | 0.062 | 7.3% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 1.234 | 1.177 | 0.149 | 0.107 | 12.1% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 199.980 | 195.719 | 14.231 | 10.218 | 7.1% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.048 | 0.033 | 0.040 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.037 | 0.032 | 0.016 | 21,416 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.271 | 0.211 | 0.205 | 79,136 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.051 | 0.045 | 0.021 | 40,192 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.044 | 0.039 | 0.019 | 38,016 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.316 | 0.235 | 0.197 | 119,184 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.038 | 0.038 | 0.004 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.005 | 36,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.224 | 1.099 | 0.307 | 207,392 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.025 | 0.012 | 0.026 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.012 | 0.011 | 0.001 | 39,296 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.298 | 0.218 | 0.211 | 112,872 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.011 | 0.010 | 0.004 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.013 | 0.008 | 0.020 | 27,952 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.278 | 0.227 | 0.205 | 129,264 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 35,680 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.245 | 0.191 | 0.126 | 160,488 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.015 | 0.014 | 0.002 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.025 | 0.017 | 0.019 | 56,720 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.942 | 0.482 | 1.070 | 236,992 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.009 | 0.008 | 0.003 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.015 | 0.009 | 0.009 | 30,896 | OK |
| CollectionList_10k | IL.CompileIL | 0.309 | 0.232 | 0.250 | 118,272 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.010 | 0.006 | 0.008 | 22,048 | OK |
| StringConcat_2k | IL.CompileIL | 0.181 | 0.149 | 0.098 | 86,080 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.008 | 0.007 | 0.001 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.014 | 0.011 | 0.010 | 34,192 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.158 | 0.135 | 0.048 | 96,408 | OK |
