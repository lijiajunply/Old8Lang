# Old8Lang 三端与 C# 性能基线报告（stage2c-all-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:05:56.9794570Z`
- Git Commit: `0f9187ada3ffb3cca48e7b6146fd0d8cd7381c83`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs;  M Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs;  M Old8Lang.VirtualMachine/VM/InlineCaches.cs;  M Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`10`, Iterations=`21`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | CSharp.HotExecute | 0.031 | 0.025 | 0.022 | 0.016 | 69.1% | 40 | 0.00 | 0/0/0 | OK |
| ArithmeticLoop_50k | IL.HotExecute | 0.118 | 0.118 | 0.016 | 0.011 | 13.4% | 2,616 | 0.05 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.HotExecute | 3.570 | 2.646 | 4.267 | 3.064 | 119.5% | 480 | 0.01 | 0/0/0 | OK |
| ArithmeticLoop_50k | VM.ConstructAndExecute | 2.662 | 2.656 | 0.053 | 0.038 | 2.0% | 4,408 | 0.09 | 0/0/0 | OK |
| ArithmeticLoop_50k | Interpreter.HotExecute | 12.135 | 12.107 | 0.291 | 0.209 | 2.4% | 19,222,832 | 384.46 | 48/0/0 | OK |
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.037 | 0.040 | 0.010 | 0.007 | 25.8% | 0 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.154 | 0.157 | 0.013 | 0.010 | 8.7% | 2,576 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.405 | 6.392 | 0.306 | 0.220 | 4.8% | 992 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.414 | 6.323 | 0.275 | 0.198 | 4.3% | 4,920 | 0.16 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 47.118 | 46.250 | 2.306 | 1.656 | 4.9% | 84,022,768 | 2800.76 | 211/0/0 | OK |
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.063 | 0.062 | 0.004 | 0.003 | 6.9% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 5.005 | 4.894 | 0.449 | 0.322 | 9.0% | 4,012,264 | 80.25 | 11/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.039 | 9.091 | 0.441 | 0.317 | 4.9% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.167 | 9.159 | 0.533 | 0.383 | 5.8% | 5,368 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 55.220 | 55.069 | 1.287 | 0.924 | 2.3% | 111,624,392 | 2232.49 | 280/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.337 | 0.098 | 0.757 | 0.543 | 224.5% | 880,000 | 88.00 | 0/0/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 4.422 | 3.204 | 2.533 | 1.819 | 57.3% | 5,445,008 | 544.50 | 16/6/3 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.946 | 2.993 | 0.153 | 0.110 | 5.2% | 1,440,736 | 144.07 | 4/2/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.822 | 2.765 | 0.274 | 0.197 | 9.7% | 1,444,912 | 144.49 | 3/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 39.154 | 39.084 | 4.466 | 3.207 | 11.4% | 62,662,752 | 6266.28 | 172/50/16 | OK |
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.025 | 0.025 | 0.008 | 0.006 | 32.6% | 24 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.076 | 0.075 | 0.005 | 0.004 | 7.0% | 2,576 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.415 | 3.388 | 0.139 | 0.100 | 4.1% | 3,880 | 0.19 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.519 | 3.475 | 0.167 | 0.120 | 4.8% | 8,048 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 34.684 | 34.463 | 0.632 | 0.453 | 1.8% | 111,066,240 | 5553.31 | 279/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.051 | 0.050 | 0.010 | 0.007 | 19.5% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.100 | 0.092 | 0.046 | 0.033 | 45.7% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.585 | 3.466 | 0.603 | 0.433 | 16.8% | 1,444,544 | 144.45 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.400 | 3.300 | 0.435 | 0.313 | 12.8% | 1,448,960 | 144.90 | 4/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 38.036 | 35.792 | 9.670 | 6.944 | 25.4% | 116,263,560 | 11626.36 | 292/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.037 | 0.037 | 0.005 | 0.004 | 14.2% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.091 | 0.082 | 0.030 | 0.021 | 32.8% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.631 | 2.653 | 0.112 | 0.081 | 4.3% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.687 | 2.687 | 0.088 | 0.063 | 3.3% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.209 | 27.106 | 0.593 | 0.426 | 2.2% | 73,591,200 | 7359.12 | 184/0/0 | OK |
| CollectionList_10k | CSharp.HotExecute | 0.026 | 0.024 | 0.006 | 0.004 | 22.9% | 131,400 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.131 | 0.062 | 0.205 | 0.147 | 156.0% | 502,456 | 50.25 | 2/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 1.065 | 0.836 | 0.566 | 0.407 | 53.2% | 1,865,032 | 186.50 | 5/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.163 | 1.162 | 0.015 | 0.011 | 1.3% | 404,616 | 40.46 | 0/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.302 | 1.177 | 0.367 | 0.264 | 28.2% | 408,544 | 40.85 | 2/2/2 | OK |
| CollectionList_10k | Interpreter.HotExecute | 8.165 | 8.428 | 1.062 | 0.762 | 13.0% | 11,005,392 | 1100.54 | 25/7/2 | OK |
| StringConcat_2k | CSharp.HotExecute | 0.332 | 0.332 | 0.004 | 0.003 | 1.4% | 8,055,968 | 4027.98 | 21/0/0 | OK |
| StringConcat_2k | IL.HotExecute | 0.323 | 0.326 | 0.022 | 0.016 | 6.7% | 8,058,544 | 4029.27 | 20/0/0 | OK |
| StringConcat_2k | VM.HotExecute | 0.540 | 0.538 | 0.006 | 0.004 | 1.1% | 8,056,384 | 4028.19 | 21/0/0 | OK |
| StringConcat_2k | VM.ConstructAndExecute | 0.548 | 0.551 | 0.025 | 0.018 | 4.5% | 8,060,312 | 4030.16 | 20/0/0 | OK |
| StringConcat_2k | Interpreter.HotExecute | 2.435 | 2.429 | 0.025 | 0.018 | 1.0% | 8,846,624 | 4423.31 | 22/0/0 | OK |
| ExceptionTryCatch_10k | CSharp.HotExecute | 5.512 | 5.469 | 0.147 | 0.106 | 2.7% | 480,000 | 48.00 | 1/0/0 | OK |
| ExceptionTryCatch_10k | IL.HotExecute | 5.596 | 5.496 | 0.246 | 0.176 | 4.4% | 1,202,720 | 120.27 | 3/0/0 | OK |
| ExceptionTryCatch_10k | VM.HotExecute | 0.769 | 0.767 | 0.015 | 0.011 | 1.9% | 440 | 0.04 | 0/0/0 | OK |
| ExceptionTryCatch_10k | VM.ConstructAndExecute | 0.782 | 0.770 | 0.024 | 0.017 | 3.1% | 4,368 | 0.44 | 0/0/0 | OK |
| ExceptionTryCatch_10k | Interpreter.HotExecute | 179.601 | 175.405 | 13.234 | 9.502 | 7.4% | 20,962,808 | 2096.28 | 53/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ArithmeticLoop_50k | Frontend.ParseAST | 0.025 | 0.024 | 0.001 | 31,192 | OK |
| ArithmeticLoop_50k | VM.CompileBytecode | 0.022 | 0.022 | 0.001 | 21,904 | OK |
| ArithmeticLoop_50k | IL.CompileIL | 0.174 | 0.172 | 0.005 | 79,136 | OK |
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.043 | 0.043 | 0.002 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.039 | 0.038 | 0.002 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.236 | 0.215 | 0.091 | 119,224 | OK |
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.049 | 0.046 | 0.004 | 40,720 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.004 | 37,000 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.924 | 0.914 | 0.022 | 207,392 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.010 | 0.008 | 0.006 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.011 | 0.011 | 0.001 | 39,960 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.182 | 0.140 | 0.133 | 112,872 | OK |
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 41,632 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,528 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.226 | 0.179 | 0.157 | 129,264 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.012 | 0.011 | 0.001 | 45,392 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.010 | 0.010 | 0.002 | 36,464 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.184 | 0.181 | 0.008 | 160,488 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.026 | 0.016 | 0.047 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.016 | 0.015 | 0.001 | 57,840 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.276 | 0.236 | 0.186 | 236,992 | OK |
| CollectionList_10k | Frontend.ParseAST | 0.018 | 0.008 | 0.048 | 38,880 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 31,664 | OK |
| CollectionList_10k | IL.CompileIL | 0.135 | 0.132 | 0.010 | 118,272 | OK |
| StringConcat_2k | Frontend.ParseAST | 0.033 | 0.006 | 0.123 | 32,616 | OK |
| StringConcat_2k | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 22,544 | OK |
| StringConcat_2k | IL.CompileIL | 0.118 | 0.118 | 0.002 | 86,080 | OK |
| ExceptionTryCatch_10k | Frontend.ParseAST | 0.009 | 0.009 | 0.000 | 39,120 | OK |
| ExceptionTryCatch_10k | VM.CompileBytecode | 0.011 | 0.010 | 0.002 | 34,880 | OK |
| ExceptionTryCatch_10k | IL.CompileIL | 0.127 | 0.126 | 0.003 | 96,408 | OK |
