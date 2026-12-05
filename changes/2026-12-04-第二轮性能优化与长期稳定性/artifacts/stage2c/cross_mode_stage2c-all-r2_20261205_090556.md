# Old8Lang 三端与 C# 性能基线报告（stage2c-all-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:05:37.1281740Z`
- Git Commit: `0f9187ada3ffb3cca48e7b6146fd0d8cd7381c83`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.039 | 0.038 | 0.011 | 0.008 | 28.2% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.146 | 0.142 | 0.019 | 0.013 | 12.7% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 4.240 | 3.008 | 5.260 | 3.777 | 124.1% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.840 | 2.777 | 0.220 | 0.158 | 7.8% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 13.817 | 13.435 | 1.640 | 1.177 | 11.9% | 19,222,832 | 384.46 | 48/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.042 | 0.042 | 0.004 | 0.003 | 10.6% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.170 | 0.168 | 0.009 | 0.006 | 5.2% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.648 | 6.566 | 0.291 | 0.209 | 4.4% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.747 | 6.753 | 0.383 | 0.275 | 5.7% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 48.774 | 48.040 | 2.733 | 1.963 | 5.6% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.078 | 0.072 | 0.015 | 0.011 | 18.9% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.014 | 5.642 | 1.233 | 0.886 | 20.5% | 4,012,264 | 80.25 | 11/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 10.230 | 9.689 | 2.382 | 1.710 | 23.3% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.881 | 9.778 | 0.736 | 0.528 | 7.4% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 65.912 | 60.971 | 15.320 | 11.001 | 23.2% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.271 | 0.143 | 0.547 | 0.392 | 201.5% | 880,000 | 88.00 | 4/2/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.673 | 3.479 | 0.855 | 0.614 | 23.3% | 5,445,008 | 544.50 | 14/7/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.205 | 3.103 | 0.590 | 0.424 | 18.4% | 1,440,736 | 144.07 | 4/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 3.072 | 3.030 | 0.348 | 0.250 | 11.3% | 1,444,912 | 144.49 | 4/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 47.585 | 49.600 | 7.473 | 5.366 | 15.7% | 62,662,752 | 6266.28 | 169/51/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.040 | 0.038 | 0.009 | 0.006 | 22.5% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.103 | 0.096 | 0.017 | 0.012 | 16.7% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.742 | 3.720 | 0.282 | 0.203 | 7.5% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.802 | 3.832 | 0.271 | 0.195 | 7.1% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 39.319 | 39.968 | 2.767 | 1.987 | 7.0% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.053 | 0.052 | 0.006 | 0.004 | 10.4% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.102 | 0.093 | 0.037 | 0.027 | 36.4% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.542 | 3.477 | 0.226 | 0.162 | 6.4% | 1,444,544 | 144.45 | 4/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.384 | 3.325 | 0.233 | 0.167 | 6.9% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 37.374 | 35.480 | 4.511 | 3.239 | 12.1% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.054 | 0.049 | 0.014 | 0.010 | 25.7% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.113 | 0.099 | 0.050 | 0.036 | 44.1% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.139 | 3.047 | 0.456 | 0.328 | 14.5% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.046 | 3.015 | 0.288 | 0.207 | 9.5% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 34.045 | 32.011 | 9.189 | 6.598 | 27.0% | 73,591,200 | 7359.12 | 185/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.045 | 0.043 | 0.011 | 0.008 | 25.2% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.113 | 0.075 | 0.149 | 0.107 | 131.1% | 502,456 | 50.25 | 1/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.817 | 0.914 | 2.458 | 1.765 | 135.3% | 1,865,032 | 186.50 | 4/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.649 | 1.207 | 1.467 | 1.054 | 89.0% | 404,616 | 40.46 | 1/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.351 | 1.269 | 0.277 | 0.199 | 20.5% | 408,544 | 40.85 | 0/0/0 | OK |
| CollectionList_10k | Interpreter.HotExecute | 10.765 | 9.759 | 3.215 | 2.309 | 29.9% | 11,005,392 | 1100.54 | 28/11/5 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.468 | 0.455 | 0.101 | 0.073 | 21.6% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.430 | 0.380 | 0.190 | 0.136 | 44.2% | 8,058,544 | 4029.27 | 19/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.609 | 0.597 | 0.047 | 0.034 | 7.8% | 8,056,384 | 4028.19 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.684 | 0.658 | 0.149 | 0.107 | 21.8% | 8,060,312 | 4030.16 | 20/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.800 | 2.669 | 0.258 | 0.185 | 9.2% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.609 | 5.508 | 0.359 | 0.258 | 6.4% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.817 | 5.669 | 0.418 | 0.300 | 7.2% | 1,202,720 | 120.27 | 4/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.774 | 0.757 | 0.041 | 0.029 | 5.3% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.771 | 0.764 | 0.022 | 0.016 | 2.9% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 186.290 | 178.791 | 25.671 | 18.433 | 13.8% | 20,962,808 | 2096.28 | 52/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.026 | 0.025 | 0.002 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.023 | 0.023 | 0.002 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.239 | 0.224 | 0.053 | 79,136 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.042 | 0.042 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.039 | 0.038 | 0.003 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.238 | 0.211 | 0.114 | 119,224 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.049 | 0.049 | 0.003 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.040 | 0.040 | 0.003 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.905 | 0.899 | 0.017 | 207,392 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.002 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.001 | 39,960 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.159 | 0.149 | 0.043 | 112,872 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.010 | 0.008 | 0.006 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.182 | 0.180 | 0.008 | 129,264 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.022 | 0.013 | 0.017 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.014 | 0.012 | 0.006 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.249 | 0.197 | 0.107 | 160,488 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.014 | 0.014 | 0.000 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.021 | 0.017 | 0.015 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.430 | 0.370 | 0.205 | 236,992 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.008 | 0.008 | 0.001 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.010 | 0.008 | 0.006 | 31,664 | OK |
| CollectionList_10k | IL.CompileIL | 0.175 | 0.153 | 0.063 | 118,272 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.005 | 0.005 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.362 | 0.180 | 0.377 | 86,080 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.021 | 0.011 | 0.045 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.203 | 0.157 | 0.096 | 96,408 | OK |
