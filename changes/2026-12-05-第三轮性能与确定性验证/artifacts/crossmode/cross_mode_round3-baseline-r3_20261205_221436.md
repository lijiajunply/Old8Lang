# Old8Lang 三端与 C# 性能基线报告（round3-baseline-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:14:16.3856400Z`
- Git Commit: `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`
- 工作区状态: `M Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs;  M Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/task.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/test.md";  M changes/Todo.md; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.023 | 0.020 | 0.008 | 0.006 | 35.2% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.097 | 0.093 | 0.012 | 0.008 | 12.0% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.493 | 2.607 | 4.070 | 2.923 | 116.5% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.613 | 2.613 | 0.027 | 0.019 | 1.0% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 11.899 | 11.840 | 0.232 | 0.166 | 1.9% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.030 | 0.027 | 0.006 | 0.004 | 20.0% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.143 | 0.141 | 0.009 | 0.007 | 6.6% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.396 | 6.217 | 0.721 | 0.517 | 11.3% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.461 | 6.380 | 0.665 | 0.477 | 10.3% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 47.229 | 46.416 | 3.661 | 2.629 | 7.8% | 84,022,896 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.052 | 0.050 | 0.005 | 0.004 | 10.5% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.740 | 2.744 | 0.037 | 0.027 | 1.4% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.997 | 8.992 | 0.421 | 0.302 | 4.7% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.105 | 9.081 | 0.474 | 0.341 | 5.2% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 53.923 | 54.052 | 0.414 | 0.297 | 0.8% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.078 | 0.077 | 0.004 | 0.003 | 5.7% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.435 | 0.432 | 0.007 | 0.005 | 1.6% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 11.997 | 11.831 | 0.652 | 0.468 | 5.4% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.420 | 12.347 | 0.566 | 0.406 | 4.6% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 58.818 | 58.873 | 0.596 | 0.428 | 1.0% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.227 | 0.089 | 0.553 | 0.397 | 243.6% | 880,000 | 88.00 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.118 | 1.586 | 1.599 | 1.148 | 75.5% | 1,442,576 | 144.26 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.813 | 2.645 | 0.553 | 0.397 | 19.6% | 1,440,736 | 144.07 | 6/4/2 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.801 | 2.774 | 0.132 | 0.095 | 4.7% | 1,444,912 | 144.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 37.898 | 39.635 | 5.205 | 3.738 | 13.7% | 62,662,752 | 6266.28 | 170/49/15 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.021 | 0.019 | 0.007 | 0.005 | 32.0% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.070 | 0.070 | 0.003 | 0.002 | 3.7% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.474 | 3.431 | 0.148 | 0.106 | 4.2% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.408 | 3.348 | 0.297 | 0.213 | 8.7% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 33.718 | 33.884 | 0.486 | 0.349 | 1.4% | 111,066,240 | 5553.31 | 279/1/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.045 | 0.036 | 0.038 | 0.027 | 83.5% | 240,000 | 24.00 | 1/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.081 | 0.072 | 0.042 | 0.030 | 51.8% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.231 | 3.187 | 0.105 | 0.075 | 3.2% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.581 | 3.593 | 0.166 | 0.119 | 4.6% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 33.844 | 33.738 | 0.632 | 0.454 | 1.9% | 116,263,560 | 11626.36 | 291/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.030 | 0.028 | 0.007 | 0.005 | 22.6% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.081 | 0.073 | 0.025 | 0.018 | 30.3% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.627 | 2.632 | 0.082 | 0.059 | 3.1% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.738 | 2.733 | 0.088 | 0.063 | 3.2% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 26.564 | 26.591 | 0.482 | 0.346 | 1.8% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.021 | 0.021 | 0.002 | 0.001 | 8.8% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.065 | 0.060 | 0.020 | 0.014 | 30.4% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.298 | 0.283 | 0.133 | 0.095 | 44.5% | 745,032 | 74.50 | 0/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.267 | 1.158 | 0.352 | 0.253 | 27.8% | 404,616 | 40.46 | 2/1/1 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.705 | 1.181 | 0.643 | 0.461 | 37.7% | 408,544 | 40.85 | 10/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 7.925 | 7.792 | 0.721 | 0.517 | 9.1% | 11,005,392 | 1100.54 | 22/6/1 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.328 | 0.328 | 0.003 | 0.003 | 1.1% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.317 | 0.321 | 0.021 | 0.015 | 6.6% | 8,058,544 | 4029.27 | 20/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.510 | 0.518 | 0.031 | 0.022 | 6.0% | 8,056,384 | 4028.19 | 19/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.546 | 0.545 | 0.005 | 0.004 | 0.9% | 8,060,312 | 4030.16 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.435 | 2.433 | 0.007 | 0.005 | 0.3% | 8,846,624 | 4423.31 | 21/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.610 | 5.608 | 0.114 | 0.082 | 2.0% | 480,000 | 48.00 | 2/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.687 | 5.660 | 0.120 | 0.086 | 2.1% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.758 | 0.758 | 0.007 | 0.005 | 0.9% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.766 | 0.765 | 0.005 | 0.003 | 0.6% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 173.929 | 174.033 | 1.228 | 0.882 | 0.7% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.024 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.024 | 0.024 | 0.002 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.171 | 0.170 | 0.006 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.042 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.041 | 0.040 | 0.002 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.223 | 0.203 | 0.088 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.050 | 0.050 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.043 | 0.042 | 0.004 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.895 | 0.875 | 0.096 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.012 | 0.012 | 0.001 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.132 | 0.132 | 0.004 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.008 | 0.007 | 0.001 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.149 | 0.127 | 0.090 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.001 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.344 | 0.183 | 0.573 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.013 | 0.011 | 0.006 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.179 | 0.177 | 0.007 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.023 | 0.013 | 0.045 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.015 | 0.015 | 0.000 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.251 | 0.216 | 0.160 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.014 | 0.007 | 0.029 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.124 | 0.124 | 0.002 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.007 | 0.005 | 0.005 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.118 | 0.117 | 0.003 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.142 | 0.123 | 0.084 | 96,840 | OK |
