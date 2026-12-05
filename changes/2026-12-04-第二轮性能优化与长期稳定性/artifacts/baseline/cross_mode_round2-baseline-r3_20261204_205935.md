# Old8Lang 三端与 C# 性能基线报告（round2-baseline-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-04T12:59:13.4255080Z`
- Git Commit: `ec644586dfd88ce8642c4072100954fa2ddbc7ef`
- 工作区状态: `M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.TypeConversion.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.060 | 0.042 | 0.045 | 0.032 | 75.3% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.168 | 0.142 | 0.067 | 0.048 | 40.2% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 6.294 | 4.520 | 4.857 | 3.487 | 77.2% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 5.497 | 4.847 | 1.948 | 1.399 | 35.4% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 19.065 | 15.157 | 8.129 | 5.837 | 42.6% | 19,222,704 | 384.45 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.049 | 0.045 | 0.011 | 0.008 | 21.7% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.170 | 0.167 | 0.011 | 0.008 | 6.5% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 11.267 | 10.023 | 4.500 | 3.231 | 39.9% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 11.511 | 10.017 | 5.140 | 3.691 | 44.7% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 67.153 | 56.991 | 27.204 | 19.534 | 40.5% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.070 | 0.066 | 0.015 | 0.011 | 21.0% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 5.295 | 5.295 | 0.402 | 0.288 | 7.6% | 4,012,264 | 80.25 | 11/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 12.787 | 12.390 | 0.957 | 0.688 | 7.5% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 12.789 | 12.761 | 0.564 | 0.405 | 4.4% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 61.963 | 60.631 | 4.559 | 3.274 | 7.4% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.242 | 0.107 | 0.602 | 0.432 | 248.3% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.753 | 3.422 | 1.194 | 0.857 | 31.8% | 5,445,008 | 544.50 | 15/6/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.659 | 3.593 | 0.230 | 0.165 | 6.3% | 1,680,704 | 168.07 | 7/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.685 | 3.625 | 0.218 | 0.156 | 5.9% | 1,684,880 | 168.49 | 1/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.418 | 43.533 | 5.175 | 3.716 | 11.7% | 62,662,752 | 6266.28 | 173/50/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.034 | 0.032 | 0.007 | 0.005 | 21.4% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.094 | 0.090 | 0.022 | 0.016 | 23.3% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 5.130 | 4.530 | 1.519 | 1.091 | 29.6% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 5.022 | 4.429 | 1.509 | 1.083 | 30.0% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 42.038 | 35.777 | 12.511 | 8.983 | 29.8% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.052 | 0.050 | 0.004 | 0.003 | 8.7% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.104 | 0.093 | 0.040 | 0.029 | 38.6% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 4.231 | 4.228 | 0.109 | 0.078 | 2.6% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 4.080 | 3.999 | 0.192 | 0.138 | 4.7% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.359 | 35.630 | 1.902 | 1.366 | 5.2% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.048 | 0.047 | 0.006 | 0.004 | 12.4% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.104 | 0.095 | 0.028 | 0.020 | 26.9% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.730 | 3.559 | 1.015 | 0.729 | 27.2% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.701 | 3.651 | 0.326 | 0.234 | 8.8% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 31.101 | 29.945 | 6.381 | 4.582 | 20.5% | 73,591,200 | 7359.12 | 185/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.067 | 0.052 | 0.043 | 0.031 | 64.3% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.143 | 0.084 | 0.148 | 0.106 | 103.6% | 502,456 | 50.25 | 1/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.632 | 0.905 | 1.458 | 1.047 | 89.3% | 1,865,032 | 186.50 | 4/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 4.593 | 4.168 | 1.399 | 1.005 | 30.5% | 1,285,008 | 128.50 | 3/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 4.828 | 3.981 | 1.954 | 1.403 | 40.5% | 1,288,936 | 128.89 | 3/1/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 12.198 | 11.488 | 2.685 | 1.928 | 22.0% | 10,365,392 | 1036.54 | 26/11/6 | OK |
| StringConcat_2k | CSharp.HotExecute | 1.614 | 0.525 | 3.541 | 2.543 | 219.4% | 8,055,968 | 4027.98 | 20/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 1.257 | 0.496 | 1.876 | 1.347 | 149.3% | 8,058,544 | 4029.27 | 21/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 1.187 | 0.896 | 0.805 | 0.578 | 67.8% | 8,056,576 | 4028.29 | 19/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 2.000 | 1.462 | 2.559 | 1.837 | 127.9% | 8,060,504 | 4030.25 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 4.718 | 3.813 | 2.810 | 2.018 | 59.6% | 8,846,624 | 4423.31 | 23/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 6.569 | 6.246 | 1.033 | 0.742 | 15.7% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 6.598 | 6.347 | 0.923 | 0.663 | 14.0% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 1.262 | 1.188 | 0.294 | 0.211 | 23.3% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 1.270 | 1.188 | 0.213 | 0.153 | 16.8% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 200.525 | 194.945 | 20.753 | 14.902 | 10.3% | 20,962,808 | 2096.28 | 53/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.026 | 0.025 | 0.003 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.022 | 0.002 | 21,416 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.267 | 0.197 | 0.164 | 79,136 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.103 | 0.056 | 0.095 | 40,192 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.044 | 0.039 | 0.015 | 38,016 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.409 | 0.236 | 0.314 | 119,184 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.053 | 0.048 | 0.009 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.106 | 0.101 | 0.088 | 36,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.471 | 1.317 | 0.471 | 207,392 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.010 | 0.008 | 0.005 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.012 | 0.011 | 0.005 | 39,296 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.129 | 0.129 | 0.008 | 112,872 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.010 | 0.009 | 0.001 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.008 | 0.007 | 0.000 | 27,952 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.176 | 0.176 | 0.009 | 129,264 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.013 | 0.013 | 0.002 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.003 | 35,680 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.219 | 0.193 | 0.106 | 160,488 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.001 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.021 | 0.017 | 0.012 | 56,720 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.305 | 0.239 | 0.125 | 236,992 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.009 | 0.008 | 0.001 | 30,896 | OK |
| CollectionList_10k | IL.CompileIL | 0.172 | 0.137 | 0.097 | 118,272 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.037 | 0.015 | 0.051 | 22,048 | OK |
| StringConcat_2k | IL.CompileIL | 0.192 | 0.143 | 0.138 | 86,080 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.010 | 0.007 | 0.007 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.009 | 0.001 | 34,192 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.169 | 0.149 | 0.048 | 96,408 | OK |
