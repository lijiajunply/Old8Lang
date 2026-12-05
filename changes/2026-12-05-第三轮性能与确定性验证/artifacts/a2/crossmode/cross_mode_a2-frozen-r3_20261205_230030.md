# Old8Lang 三端与 C# 性能基线报告（a2-frozen-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T15:00:09.2021950Z`
- Git Commit: `6108751ae83c4c5a424c1f9b257fa5e662748e5d`
- 工作区状态: `M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/plan.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/task.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/test.md";  M changes/Todo.md; ?? Old8Lang.Tests/Compiler/Async/AwaitInterleavingMatrixTests.cs; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/a2/"; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/b2/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.036 | 0.032 | 0.013 | 0.010 | 37.1% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.136 | 0.128 | 0.028 | 0.020 | 20.3% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 4.127 | 2.690 | 5.605 | 4.025 | 135.8% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 3.277 | 2.769 | 2.169 | 1.558 | 66.2% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 13.503 | 13.091 | 1.773 | 1.273 | 13.1% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.042 | 0.042 | 0.004 | 0.003 | 10.4% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.165 | 0.159 | 0.029 | 0.021 | 17.4% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.550 | 6.496 | 0.263 | 0.189 | 4.0% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.621 | 6.513 | 0.502 | 0.360 | 7.6% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 48.678 | 47.994 | 1.728 | 1.241 | 3.5% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.068 | 0.065 | 0.010 | 0.007 | 14.6% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 3.021 | 2.957 | 0.210 | 0.151 | 7.0% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.504 | 9.447 | 0.572 | 0.411 | 6.0% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.377 | 9.326 | 0.613 | 0.440 | 6.5% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 59.226 | 57.329 | 3.331 | 2.392 | 5.6% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.093 | 0.091 | 0.007 | 0.005 | 7.3% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.477 | 0.475 | 0.020 | 0.014 | 4.2% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.710 | 12.646 | 0.630 | 0.452 | 5.0% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.336 | 12.867 | 1.681 | 1.207 | 12.6% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 65.018 | 63.782 | 6.278 | 4.508 | 9.7% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.372 | 0.101 | 1.115 | 0.800 | 299.9% | 880,000 | 88.00 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.739 | 1.718 | 0.160 | 0.115 | 9.2% | 1,442,576 | 144.26 | 8/4/2 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.890 | 2.737 | 0.587 | 0.421 | 20.3% | 1,440,736 | 144.07 | 3/2/1 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.989 | 2.881 | 0.577 | 0.415 | 19.3% | 1,444,912 | 144.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 41.407 | 37.986 | 6.099 | 4.380 | 14.7% | 62,662,752 | 6266.28 | 168/48/14 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.033 | 0.032 | 0.004 | 0.003 | 11.7% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.085 | 0.086 | 0.003 | 0.002 | 3.1% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.632 | 3.600 | 0.218 | 0.156 | 6.0% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.588 | 3.575 | 0.162 | 0.116 | 4.5% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 36.468 | 36.478 | 0.649 | 0.466 | 1.8% | 111,066,240 | 5553.31 | 278/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.049 | 0.050 | 0.004 | 0.003 | 8.7% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.094 | 0.084 | 0.039 | 0.028 | 42.0% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.316 | 3.302 | 0.099 | 0.071 | 3.0% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.752 | 3.711 | 0.196 | 0.141 | 5.2% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 35.646 | 35.607 | 0.810 | 0.582 | 2.3% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.044 | 0.043 | 0.005 | 0.004 | 11.4% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.091 | 0.086 | 0.022 | 0.016 | 23.8% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.778 | 2.787 | 0.128 | 0.092 | 4.6% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.862 | 2.874 | 0.143 | 0.102 | 5.0% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 28.112 | 28.169 | 0.518 | 0.372 | 1.8% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.032 | 0.031 | 0.005 | 0.004 | 16.5% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.071 | 0.066 | 0.025 | 0.018 | 35.5% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.611 | 0.302 | 0.642 | 0.461 | 105.0% | 745,032 | 74.50 | 3/1/1 | OK |
| CollectionList_10k | VM.HotExecute | 1.774 | 1.206 | 0.700 | 0.503 | 39.5% | 404,616 | 40.46 | 10/2/2 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.207 | 1.208 | 0.023 | 0.017 | 1.9% | 408,544 | 40.85 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.787 | 8.517 | 0.683 | 0.490 | 7.8% | 11,005,392 | 1100.54 | 21/7/2 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.334 | 0.329 | 0.047 | 0.034 | 14.0% | 8,055,968 | 4027.98 | 19/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.330 | 0.321 | 0.022 | 0.016 | 6.7% | 8,058,544 | 4029.27 | 21/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.516 | 0.519 | 0.027 | 0.020 | 5.3% | 8,056,384 | 4028.19 | 19/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.562 | 0.551 | 0.032 | 0.023 | 5.7% | 8,060,312 | 4030.16 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.453 | 2.427 | 0.061 | 0.044 | 2.5% | 8,846,624 | 4423.31 | 23/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.691 | 5.641 | 0.164 | 0.118 | 2.9% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.771 | 5.760 | 0.158 | 0.114 | 2.7% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.784 | 0.777 | 0.034 | 0.025 | 4.4% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.801 | 0.794 | 0.027 | 0.019 | 3.4% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 185.255 | 180.905 | 14.789 | 10.619 | 8.0% | 20,962,808 | 2096.28 | 53/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.024 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.024 | 0.023 | 0.002 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.183 | 0.178 | 0.017 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.043 | 0.043 | 0.003 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.046 | 0.041 | 0.013 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.264 | 0.229 | 0.118 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.047 | 0.045 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.042 | 0.041 | 0.004 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.996 | 0.930 | 0.143 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.024 | 0.008 | 0.069 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.012 | 0.012 | 0.001 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.152 | 0.140 | 0.035 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.181 | 0.130 | 0.232 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.205 | 0.180 | 0.056 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.177 | 0.175 | 0.008 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.060 | 0.014 | 0.212 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.015 | 0.001 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.370 | 0.287 | 0.234 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.019 | 0.007 | 0.053 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.125 | 0.124 | 0.002 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.005 | 0.001 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.123 | 0.120 | 0.011 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.001 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.128 | 0.127 | 0.005 | 96,840 | OK |
