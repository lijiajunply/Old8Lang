# Old8Lang 三端与 C# 性能基线报告（a2-frozen-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T14:59:27.4494880Z`
- Git Commit: `6108751ae83c4c5a424c1f9b257fa5e662748e5d`
- 工作区状态: `M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/plan.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/task.md";  M "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/test.md";  M changes/Todo.md; ?? Old8Lang.Tests/Compiler/Async/AwaitInterleavingMatrixTests.cs; ?? "changes/2026-12-05-\347\254\254\344\270\211\350\275\256\346\200\247\350\203\275\344\270\216\347\241\256\345\256\232\346\200\247\351\252\214\350\257\201/artifacts/b2/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.031 | 0.026 | 0.021 | 0.015 | 68.0% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.113 | 0.111 | 0.017 | 0.012 | 15.3% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.537 | 2.616 | 4.204 | 3.019 | 118.9% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.651 | 2.647 | 0.057 | 0.041 | 2.2% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.149 | 12.087 | 0.253 | 0.182 | 2.1% | 19,222,832 | 384.46 | 49/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.039 | 0.039 | 0.003 | 0.002 | 6.9% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.153 | 0.153 | 0.005 | 0.004 | 3.5% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.400 | 6.381 | 0.284 | 0.204 | 4.4% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.316 | 6.309 | 0.222 | 0.160 | 3.5% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 48.013 | 47.309 | 2.294 | 1.647 | 4.8% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.063 | 0.062 | 0.004 | 0.003 | 5.9% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 2.982 | 2.973 | 0.048 | 0.034 | 1.6% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 8.880 | 8.839 | 0.258 | 0.185 | 2.9% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.802 | 8.797 | 0.280 | 0.201 | 3.2% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 56.222 | 56.242 | 0.484 | 0.348 | 0.9% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.085 | 0.085 | 0.004 | 0.003 | 5.0% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 0.444 | 0.444 | 0.006 | 0.004 | 1.3% | 2,824 | 0.06 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.607 | 12.449 | 0.793 | 0.569 | 6.3% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.901 | 12.820 | 0.729 | 0.523 | 5.6% | 4,912 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 59.431 | 59.420 | 0.644 | 0.462 | 1.1% | 158,027,336 | 3160.55 | 397/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.369 | 0.117 | 1.113 | 0.799 | 301.4% | 880,000 | 88.00 | 3/1/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.155 | 1.616 | 1.660 | 1.192 | 77.0% | 1,442,576 | 144.26 | 4/2/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.884 | 2.742 | 0.545 | 0.392 | 18.9% | 1,440,736 | 144.07 | 6/4/2 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.112 | 2.861 | 0.748 | 0.537 | 24.0% | 1,444,912 | 144.49 | 2/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 38.260 | 39.723 | 4.880 | 3.504 | 12.8% | 62,662,752 | 6266.28 | 170/49/15 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.031 | 0.029 | 0.006 | 0.005 | 20.6% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.090 | 0.083 | 0.030 | 0.022 | 33.9% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.503 | 3.419 | 0.219 | 0.157 | 6.3% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.530 | 3.398 | 0.278 | 0.199 | 7.9% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 35.985 | 35.625 | 1.973 | 1.417 | 5.5% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.048 | 0.046 | 0.006 | 0.004 | 11.7% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.093 | 0.084 | 0.038 | 0.028 | 41.3% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.211 | 3.183 | 0.118 | 0.085 | 3.7% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.560 | 3.546 | 0.144 | 0.104 | 4.1% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 34.698 | 34.790 | 0.762 | 0.547 | 2.2% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.040 | 0.040 | 0.006 | 0.004 | 14.4% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.090 | 0.082 | 0.028 | 0.020 | 31.5% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.714 | 2.715 | 0.123 | 0.089 | 4.6% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.847 | 2.850 | 0.138 | 0.099 | 4.8% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 26.968 | 26.965 | 0.576 | 0.413 | 2.1% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.029 | 0.028 | 0.005 | 0.003 | 15.8% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.067 | 0.062 | 0.018 | 0.013 | 27.4% | 502,456 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.952 | 0.975 | 0.568 | 0.408 | 59.7% | 745,032 | 74.50 | 9/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.243 | 1.180 | 0.287 | 0.206 | 23.1% | 404,616 | 40.46 | 1/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.198 | 1.188 | 0.027 | 0.020 | 2.3% | 408,544 | 40.85 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.452 | 8.560 | 0.633 | 0.454 | 7.5% | 11,005,392 | 1100.54 | 22/10/5 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.343 | 0.343 | 0.030 | 0.021 | 8.7% | 8,055,968 | 4027.98 | 20/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.341 | 0.339 | 0.012 | 0.009 | 3.6% | 8,058,544 | 4029.27 | 21/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.529 | 0.530 | 0.035 | 0.025 | 6.7% | 8,056,384 | 4028.19 | 19/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.572 | 0.564 | 0.018 | 0.013 | 3.2% | 8,060,312 | 4030.16 | 21/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.483 | 2.466 | 0.046 | 0.033 | 1.8% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.467 | 5.444 | 0.095 | 0.068 | 1.7% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.549 | 5.501 | 0.162 | 0.116 | 2.9% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.751 | 0.751 | 0.009 | 0.007 | 1.2% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.757 | 0.754 | 0.010 | 0.008 | 1.4% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 177.101 | 176.912 | 1.576 | 1.131 | 0.9% | 20,962,808 | 2096.28 | 53/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.024 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.025 | 0.023 | 0.008 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.172 | 0.171 | 0.006 | 79,616 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.042 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.039 | 0.038 | 0.001 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.229 | 0.206 | 0.097 | 120,384 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.047 | 0.046 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.042 | 0.042 | 0.004 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.905 | 0.844 | 0.141 | 208,872 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.016 | 0.014 | 0.008 | 43,720 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.134 | 0.133 | 0.004 | 123,528 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.001 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.001 | 39,992 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.152 | 0.130 | 0.069 | 113,240 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.372 | 0.188 | 0.592 | 129,984 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.013 | 0.011 | 0.006 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.001 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.183 | 0.179 | 0.009 | 162,472 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.024 | 0.013 | 0.047 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.016 | 0.000 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.228 | 0.224 | 0.014 | 239,120 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.000 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 32,240 | OK |
| CollectionList_10k | IL.CompileIL | 0.127 | 0.124 | 0.005 | 117,776 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.005 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.135 | 0.120 | 0.036 | 86,512 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.000 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.142 | 0.124 | 0.079 | 96,840 | OK |
