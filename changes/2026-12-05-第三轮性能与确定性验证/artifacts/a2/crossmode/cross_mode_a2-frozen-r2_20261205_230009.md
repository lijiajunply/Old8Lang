# Old8Lang 三端与 C# 性能基线报告（a2-frozen-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:59:47.9549160Z`
- Git Commit: `6108751ae83c4c5a424c1f9b257fa5e662748e5d`
- 工作区状态: `M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/plan.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/task.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/test.md";  M changes/Todo.md; ?? Old8Lang.Tests/Compiler/Async/AwaitInterleavingMatrixTests.cs; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/a2/"; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/b2/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.030 | 0.024 | 0.020 | 0.014 | 67.7% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.112 | 0.113 | 0.013 | 0.010 | 11.8% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.752 | 2.859 | 4.417 | 3.171 | 117.7% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.808 | 2.842 | 0.140 | 0.100 | 5.0% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.216 | 12.181 | 0.254 | 0.182 | 2.1% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.041 | 0.041 | 0.004 | 0.003 | 10.9% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.156 | 0.156 | 0.007 | 0.005 | 4.5% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.369 | 6.365 | 0.207 | 0.149 | 3.3% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.491 | 6.449 | 0.217 | 0.156 | 3.3% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 47.589 | 47.131 | 1.785 | 1.282 | 3.8% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.065 | 0.065 | 0.003 | 0.002 | 5.2% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.959 | 2.933 | 0.152 | 0.109 | 5.1% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.150 | 9.148 | 0.300 | 0.216 | 3.3% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.030 | 8.992 | 0.244 | 0.176 | 2.7% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 55.544 | 55.543 | 0.787 | 0.565 | 1.4% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.090 | 0.090 | 0.005 | 0.004 | 5.8% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.453 | 0.450 | 0.013 | 0.009 | 2.9% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.645 | 12.505 | 0.471 | 0.338 | 3.7% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.359 | 13.331 | 0.696 | 0.500 | 5.2% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 59.919 | 59.648 | 1.559 | 1.120 | 2.6% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.240 | 0.106 | 0.543 | 0.390 | 226.5% | 880,000 | 88.00 | 3/2/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.010 | 1.726 | 0.770 | 0.553 | 38.3% | 1,442,576 | 144.26 | 6/3/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.348 | 2.790 | 1.428 | 1.025 | 42.6% | 1,440,736 | 144.07 | 2/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.970 | 2.853 | 0.391 | 0.281 | 13.2% | 1,444,912 | 144.49 | 2/1/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 42.381 | 40.308 | 7.074 | 5.080 | 16.7% | 62,662,752 | 6266.28 | 169/47/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.037 | 0.035 | 0.007 | 0.005 | 19.9% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.088 | 0.087 | 0.006 | 0.004 | 6.6% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.667 | 3.600 | 0.210 | 0.151 | 5.7% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.694 | 3.699 | 0.231 | 0.166 | 6.2% | 8,048 | 0.40 | 1/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 36.053 | 35.910 | 0.861 | 0.619 | 2.4% | 111,066,240 | 5553.31 | 278/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.075 | 0.053 | 0.093 | 0.067 | 124.9% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.100 | 0.088 | 0.050 | 0.036 | 49.6% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.510 | 3.390 | 0.386 | 0.277 | 11.0% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.775 | 3.750 | 0.190 | 0.136 | 5.0% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.371 | 35.823 | 1.923 | 1.381 | 5.3% | 116,263,560 | 11626.36 | 291/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.046 | 0.044 | 0.008 | 0.006 | 16.9% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.097 | 0.085 | 0.029 | 0.021 | 29.6% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.744 | 2.733 | 0.133 | 0.095 | 4.8% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.877 | 2.816 | 0.148 | 0.106 | 5.1% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.322 | 27.262 | 0.634 | 0.455 | 2.3% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.033 | 0.033 | 0.006 | 0.004 | 16.8% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.073 | 0.070 | 0.017 | 0.012 | 23.8% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.460 | 0.313 | 0.285 | 0.205 | 62.0% | 745,032 | 74.50 | 0/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.422 | 1.204 | 0.492 | 0.353 | 34.6% | 404,616 | 40.46 | 3/1/1 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.804 | 1.259 | 0.691 | 0.496 | 38.3% | 408,544 | 40.85 | 10/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.821 | 8.351 | 0.928 | 0.667 | 10.5% | 11,005,392 | 1100.54 | 21/6/1 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.364 | 0.348 | 0.036 | 0.026 | 10.0% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.342 | 0.340 | 0.039 | 0.028 | 11.3% | 8,058,544 | 4029.27 | 19/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.557 | 0.545 | 0.038 | 0.027 | 6.8% | 8,056,384 | 4028.19 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.572 | 0.570 | 0.046 | 0.033 | 8.0% | 8,060,312 | 4030.16 | 19/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.520 | 2.452 | 0.143 | 0.103 | 5.7% | 8,846,624 | 4423.31 | 23/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 6.123 | 5.848 | 0.596 | 0.428 | 9.7% | 480,000 | 48.00 | 2/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 6.292 | 5.845 | 1.341 | 0.963 | 21.3% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.844 | 0.781 | 0.152 | 0.109 | 18.0% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.814 | 0.802 | 0.053 | 0.038 | 6.5% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 192.505 | 184.278 | 18.215 | 13.079 | 9.5% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.026 | 0.025 | 0.002 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.022 | 0.001 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.173 | 0.170 | 0.008 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.043 | 0.042 | 0.004 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.040 | 0.039 | 0.002 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.241 | 0.214 | 0.113 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.049 | 0.046 | 0.004 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.041 | 0.003 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.050 | 0.978 | 0.232 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.019 | 0.008 | 0.049 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.013 | 0.012 | 0.002 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.133 | 0.132 | 0.004 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.153 | 0.128 | 0.084 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.008 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.239 | 0.190 | 0.160 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.001 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.179 | 0.177 | 0.008 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.002 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.015 | 0.001 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.291 | 0.224 | 0.245 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.014 | 0.007 | 0.028 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.133 | 0.130 | 0.007 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.005 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.120 | 0.118 | 0.004 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.129 | 0.125 | 0.008 | 96,840 | OK |
