# Old8Lang 三端与 C# 性能基线报告（round3-baseline-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:13:17.5160870Z`
- Git Commit: `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`
- 工作区状态: `M Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs;  M Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs;  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/task.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/test.md";  M changes/Todo.md; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.032 | 0.028 | 0.021 | 0.015 | 63.2% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.117 | 0.112 | 0.015 | 0.011 | 12.8% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.644 | 2.701 | 4.268 | 3.065 | 117.1% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.718 | 2.708 | 0.060 | 0.043 | 2.2% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.150 | 12.095 | 0.321 | 0.230 | 2.6% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.045 | 0.044 | 0.006 | 0.004 | 13.5% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.161 | 0.159 | 0.011 | 0.008 | 6.6% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.363 | 6.345 | 0.207 | 0.149 | 3.3% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.438 | 6.384 | 0.317 | 0.228 | 4.9% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 47.894 | 47.372 | 2.532 | 1.818 | 5.3% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.065 | 0.065 | 0.003 | 0.002 | 5.3% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.879 | 2.867 | 0.069 | 0.050 | 2.4% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.958 | 8.991 | 0.313 | 0.225 | 3.5% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.945 | 8.934 | 0.346 | 0.248 | 3.9% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 55.089 | 55.039 | 0.972 | 0.698 | 1.8% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.091 | 0.090 | 0.005 | 0.004 | 5.8% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.455 | 0.450 | 0.015 | 0.011 | 3.3% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.394 | 12.307 | 0.606 | 0.435 | 4.9% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.945 | 12.784 | 0.679 | 0.488 | 5.2% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 59.227 | 58.902 | 1.955 | 1.404 | 3.3% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.257 | 0.133 | 0.540 | 0.387 | 210.0% | 880,000 | 88.00 | 3/2/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.942 | 1.662 | 0.775 | 0.557 | 39.9% | 1,442,576 | 144.26 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.064 | 2.686 | 1.220 | 0.876 | 39.8% | 1,440,736 | 144.07 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.866 | 2.875 | 0.167 | 0.120 | 5.8% | 1,444,912 | 144.49 | 2/1/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 40.654 | 38.573 | 5.043 | 3.621 | 12.4% | 62,662,752 | 6266.28 | 169/47/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.030 | 0.031 | 0.007 | 0.005 | 24.0% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.081 | 0.082 | 0.004 | 0.003 | 5.5% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.652 | 3.627 | 0.102 | 0.073 | 2.8% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.597 | 3.604 | 0.161 | 0.116 | 4.5% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 34.610 | 34.492 | 0.546 | 0.392 | 1.6% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.037 | 0.035 | 0.004 | 0.003 | 11.8% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.072 | 0.072 | 0.004 | 0.003 | 5.2% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.195 | 3.138 | 0.127 | 0.091 | 4.0% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.494 | 3.492 | 0.124 | 0.089 | 3.5% | 1,448,960 | 144.90 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 33.801 | 33.843 | 0.542 | 0.389 | 1.6% | 116,263,560 | 11626.36 | 293/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.030 | 0.028 | 0.006 | 0.004 | 19.1% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.082 | 0.074 | 0.024 | 0.017 | 29.4% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.631 | 2.608 | 0.102 | 0.073 | 3.9% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.696 | 2.693 | 0.069 | 0.050 | 2.6% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 26.022 | 25.781 | 0.654 | 0.469 | 2.5% | 73,591,200 | 7359.12 | 185/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.022 | 0.022 | 0.002 | 0.002 | 10.6% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.067 | 0.064 | 0.018 | 0.013 | 26.2% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.296 | 0.284 | 0.135 | 0.097 | 45.4% | 745,032 | 74.50 | 0/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.226 | 1.178 | 0.185 | 0.133 | 15.1% | 404,616 | 40.46 | 0/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.189 | 1.189 | 0.010 | 0.007 | 0.8% | 408,544 | 40.85 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.566 | 8.769 | 0.563 | 0.404 | 6.6% | 11,005,392 | 1100.54 | 31/10/5 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.330 | 0.337 | 0.031 | 0.022 | 9.3% | 8,055,968 | 4027.98 | 19/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.334 | 0.332 | 0.009 | 0.006 | 2.7% | 8,058,544 | 4029.27 | 21/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.548 | 0.535 | 0.056 | 0.040 | 10.3% | 8,056,384 | 4028.19 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.558 | 0.560 | 0.028 | 0.020 | 5.1% | 8,060,312 | 4030.16 | 20/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.430 | 2.421 | 0.024 | 0.017 | 1.0% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.551 | 5.532 | 0.089 | 0.064 | 1.6% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.675 | 5.617 | 0.149 | 0.107 | 2.6% | 1,202,720 | 120.27 | 4/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.754 | 0.755 | 0.006 | 0.005 | 0.8% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.763 | 0.764 | 0.007 | 0.005 | 0.9% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 174.387 | 174.069 | 1.426 | 1.024 | 0.8% | 20,962,808 | 2096.28 | 52/1/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.024 | 0.024 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.022 | 0.022 | 0.002 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.194 | 0.176 | 0.037 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.042 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.040 | 0.040 | 0.002 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.232 | 0.209 | 0.098 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.047 | 0.047 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.041 | 0.003 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.872 | 0.845 | 0.108 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.019 | 0.008 | 0.050 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.012 | 0.012 | 0.001 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.131 | 0.130 | 0.004 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.009 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.145 | 0.129 | 0.075 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.223 | 0.176 | 0.162 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.013 | 0.011 | 0.006 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.181 | 0.178 | 0.009 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.000 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.028 | 0.016 | 0.050 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.259 | 0.220 | 0.178 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.017 | 0.008 | 0.036 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.127 | 0.125 | 0.004 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.005 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.005 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.118 | 0.117 | 0.002 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.124 | 0.123 | 0.003 | 96,840 | OK |
