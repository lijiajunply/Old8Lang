# Old8Lang 三端与 C# 性能基线报告（round3-baseline-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:13:56.0537470Z`
- Git Commit: `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`
- 工作区状态: `M Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs;  M Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/task.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/test.md";  M changes/Todo.md; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.033 | 0.029 | 0.022 | 0.016 | 66.0% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.116 | 0.112 | 0.013 | 0.010 | 11.5% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.575 | 2.657 | 4.249 | 3.051 | 118.9% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.653 | 2.659 | 0.049 | 0.035 | 1.8% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.397 | 12.344 | 0.285 | 0.205 | 2.3% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.038 | 0.037 | 0.004 | 0.003 | 11.4% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.154 | 0.154 | 0.006 | 0.005 | 4.2% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.291 | 6.236 | 0.192 | 0.138 | 3.1% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.345 | 6.359 | 0.227 | 0.163 | 3.6% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 47.539 | 47.423 | 0.768 | 0.552 | 1.6% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.068 | 0.068 | 0.003 | 0.002 | 4.7% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 3.047 | 3.063 | 0.082 | 0.059 | 2.7% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.092 | 9.144 | 0.240 | 0.173 | 2.6% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.047 | 9.022 | 0.342 | 0.246 | 3.8% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 57.075 | 56.892 | 0.725 | 0.521 | 1.3% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.090 | 0.089 | 0.004 | 0.003 | 4.2% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.453 | 0.451 | 0.007 | 0.005 | 1.5% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.757 | 12.694 | 0.588 | 0.422 | 4.6% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.861 | 12.833 | 0.423 | 0.304 | 3.3% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 60.073 | 60.203 | 0.460 | 0.330 | 0.8% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.120 | 0.110 | 0.037 | 0.027 | 31.2% | 880,000 | 88.00 | 3/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.648 | 1.602 | 0.128 | 0.092 | 7.8% | 1,442,576 | 144.26 | 5/4/2 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.919 | 2.667 | 0.802 | 0.576 | 27.5% | 1,440,736 | 144.07 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.988 | 2.894 | 0.526 | 0.378 | 17.6% | 1,444,912 | 144.49 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 39.296 | 40.113 | 5.479 | 3.934 | 13.9% | 62,662,752 | 6266.28 | 172/52/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.023 | 0.021 | 0.007 | 0.005 | 29.1% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.074 | 0.073 | 0.004 | 0.003 | 5.1% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.493 | 3.494 | 0.135 | 0.097 | 3.9% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.417 | 3.377 | 0.155 | 0.111 | 4.5% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 35.207 | 35.088 | 0.543 | 0.390 | 1.5% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.040 | 0.039 | 0.006 | 0.004 | 14.2% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.085 | 0.076 | 0.039 | 0.028 | 46.0% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.263 | 3.259 | 0.109 | 0.078 | 3.3% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.564 | 3.546 | 0.167 | 0.120 | 4.7% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 35.269 | 34.059 | 5.577 | 4.005 | 15.8% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.033 | 0.030 | 0.007 | 0.005 | 20.0% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.084 | 0.073 | 0.028 | 0.020 | 33.8% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.666 | 2.650 | 0.122 | 0.087 | 4.6% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.757 | 2.746 | 0.132 | 0.095 | 4.8% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.427 | 27.569 | 0.715 | 0.513 | 2.6% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.023 | 0.021 | 0.004 | 0.003 | 17.5% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.066 | 0.062 | 0.022 | 0.016 | 32.8% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.295 | 0.281 | 0.137 | 0.098 | 46.3% | 745,032 | 74.50 | 0/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.283 | 1.167 | 0.358 | 0.257 | 27.9% | 404,616 | 40.46 | 2/1/1 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.718 | 1.206 | 0.637 | 0.457 | 37.1% | 408,544 | 40.85 | 10/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.112 | 7.963 | 0.695 | 0.499 | 8.6% | 11,005,392 | 1100.54 | 22/6/1 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.343 | 0.333 | 0.040 | 0.029 | 11.8% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.332 | 0.330 | 0.007 | 0.005 | 2.2% | 8,058,544 | 4029.27 | 21/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.521 | 0.529 | 0.033 | 0.023 | 6.2% | 8,056,384 | 4028.19 | 19/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.561 | 0.555 | 0.020 | 0.014 | 3.5% | 8,060,312 | 4030.16 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.442 | 2.429 | 0.047 | 0.034 | 1.9% | 8,846,624 | 4423.31 | 21/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.628 | 5.608 | 0.096 | 0.069 | 1.7% | 480,000 | 48.00 | 2/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.679 | 5.632 | 0.134 | 0.096 | 2.4% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.756 | 0.757 | 0.006 | 0.004 | 0.8% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.762 | 0.762 | 0.006 | 0.004 | 0.7% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 173.912 | 174.280 | 0.987 | 0.709 | 0.6% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.024 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.023 | 0.002 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.171 | 0.171 | 0.004 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.041 | 0.041 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.039 | 0.039 | 0.001 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.286 | 0.250 | 0.145 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.049 | 0.048 | 0.004 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.042 | 0.041 | 0.005 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.966 | 0.902 | 0.160 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.013 | 0.013 | 0.002 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.135 | 0.134 | 0.004 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.142 | 0.125 | 0.070 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.204 | 0.170 | 0.138 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.005 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.184 | 0.179 | 0.018 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.022 | 0.013 | 0.037 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.015 | 0.015 | 0.000 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.288 | 0.216 | 0.317 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.017 | 0.007 | 0.045 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.009 | 0.000 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.123 | 0.123 | 0.002 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.005 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.005 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.121 | 0.121 | 0.003 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.011 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.167 | 0.121 | 0.208 | 96,840 | OK |
