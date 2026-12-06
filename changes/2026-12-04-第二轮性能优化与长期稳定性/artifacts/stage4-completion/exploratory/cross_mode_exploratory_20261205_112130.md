# Old8Lang 三端与 C# 性能基线报告（exploratory）

## 环境信息
- 生成时间 (UTC): `2026-12-05T03:21:24.7890500Z`
- Git Commit: `3d8a076110f12ba79198c79c4adb60a3dafdb764`
- 工作区状态: `M Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs;  M Old8Lang.Benchmarks/Benchmarks/CrossMode/Phase5WorkloadRunner.cs;  M Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs;  M Old8Lang.Runtime/InstanceMethods/Core/IlDynamicArithmetic.cs;  M "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/design.md"; ?? Old8Lang.Benchmarks/Benchmarks/CrossMode/Stage4CollectionScenarioCatalog.cs; ?? Old8Lang.Tests/Compiler/Collections/Stage4CollectionOptimizationTests.cs; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/artifacts/stage4-completion/"; ?? "changes/2026-12-04-\347\254\254\344\272\214\350\275\256\346\200\247\350\203\275\344\274\230\345\214\226\344\270\216\351\225\277\346\234\237\347\250\263\345\256\232\346\200\247/verify-stage4.py"`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`3`, Iterations=`5`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Stage4_List_1000 | CSharp.HotExecute | 0.022 | 0.008 | 0.030 | 0.044 | 137.7% | 8,464 | 8.46 | 0/0/0 | OK |
| Stage4_List_1000 | CSharpDynamic.HotExecute | 0.017 | 0.012 | 0.009 | 0.013 | 51.1% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_List_1000 | IL.HotExecute | 0.062 | 0.056 | 0.023 | 0.033 | 36.8% | 66,184 | 66.18 | 0/0/0 | OK |
| Stage4_List_1000 | VM.HotExecute | 0.282 | 0.276 | 0.016 | 0.024 | 5.7% | 17,104 | 17.10 | 0/0/0 | OK |
| Stage4_List_1000 | VM.ConstructAndExecute | 0.295 | 0.294 | 0.014 | 0.020 | 4.6% | 21,032 | 21.03 | 0/0/0 | OK |
| Stage4_List_1000 | Interpreter.HotExecute | 4.804 | 3.902 | 2.160 | 3.178 | 45.0% | 1,112,088 | 1112.09 | 1/0/0 | OK |
| Stage4_Object_1000 | CSharp.HotExecute | 0.016 | 0.013 | 0.004 | 0.006 | 27.6% | 32,096 | 32.10 | 0/0/0 | OK |
| Stage4_Object_1000 | CSharpDynamic.HotExecute | 0.016 | 0.015 | 0.004 | 0.005 | 22.6% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_Object_1000 | IL.HotExecute | 0.963 | 0.819 | 0.326 | 0.479 | 33.8% | 787,216 | 787.22 | 1/0/0 | OK |
| Stage4_Object_1000 | VM.HotExecute | 1.456 | 1.458 | 0.018 | 0.027 | 1.3% | 165,688 | 165.69 | 0/0/0 | OK |
| Stage4_Object_1000 | VM.ConstructAndExecute | 1.775 | 1.437 | 0.730 | 1.074 | 41.1% | 170,104 | 170.10 | 1/1/1 | OK |
| Stage4_Object_1000 | Interpreter.HotExecute | 21.303 | 21.251 | 1.192 | 1.754 | 5.6% | 13,245,544 | 13245.54 | 7/1/0 | OK |
| Stage4_Filter_1000 | CSharp.HotExecute | 0.010 | 0.009 | 0.004 | 0.005 | 33.9% | 8,400 | 8.40 | 0/0/0 | OK |
| Stage4_Filter_1000 | CSharpDynamic.HotExecute | 0.027 | 0.026 | 0.004 | 0.005 | 13.4% | 57,040 | 57.04 | 0/0/0 | OK |
| Stage4_Filter_1000 | IL.HotExecute | 0.239 | 0.244 | 0.014 | 0.020 | 5.8% | 210,840 | 210.84 | 0/0/0 | OK |
| Stage4_Filter_1000 | VM.HotExecute | 0.417 | 0.421 | 0.008 | 0.011 | 1.8% | 25,512 | 25.51 | 0/0/0 | OK |
| Stage4_Filter_1000 | VM.ConstructAndExecute | 0.426 | 0.422 | 0.013 | 0.019 | 3.0% | 29,440 | 29.44 | 0/0/0 | OK |
| Stage4_Filter_1000 | Interpreter.HotExecute | 6.381 | 6.198 | 0.277 | 0.408 | 4.3% | 1,594,336 | 1594.34 | 2/1/0 | OK |
| Stage4_List_5000 | CSharp.HotExecute | 0.027 | 0.028 | 0.003 | 0.005 | 11.6% | 65,880 | 13.18 | 0/0/0 | OK |
| Stage4_List_5000 | CSharpDynamic.HotExecute | 0.060 | 0.059 | 0.002 | 0.004 | 4.1% | 251,400 | 50.28 | 0/0/0 | OK |
| Stage4_List_5000 | IL.HotExecute | 0.440 | 0.439 | 0.028 | 0.041 | 6.3% | 373,976 | 74.80 | 0/0/0 | OK |
| Stage4_List_5000 | VM.HotExecute | 1.375 | 1.364 | 0.044 | 0.065 | 3.2% | 153,560 | 30.71 | 0/0/0 | OK |
| Stage4_List_5000 | VM.ConstructAndExecute | 1.421 | 1.389 | 0.138 | 0.202 | 9.7% | 157,488 | 31.50 | 1/0/0 | OK |
| Stage4_List_5000 | Interpreter.HotExecute | 20.526 | 20.458 | 0.294 | 0.433 | 1.4% | 5,514,848 | 1102.97 | 3/0/0 | OK |
| Stage4_Object_5000 | CSharp.HotExecute | 0.044 | 0.044 | 0.005 | 0.007 | 11.5% | 160,096 | 32.02 | 0/0/0 | OK |
| Stage4_Object_5000 | CSharpDynamic.HotExecute | 0.041 | 0.041 | 0.001 | 0.001 | 1.9% | 251,400 | 50.28 | 0/0/0 | OK |
| Stage4_Object_5000 | IL.HotExecute | 4.215 | 4.699 | 1.127 | 1.658 | 26.7% | 3,973,976 | 794.80 | 2/0/0 | OK |
| Stage4_Object_5000 | VM.HotExecute | 12.158 | 8.414 | 8.765 | 12.898 | 72.1% | 856,448 | 171.29 | 1/0/0 | OK |
| Stage4_Object_5000 | VM.ConstructAndExecute | 8.280 | 8.002 | 0.469 | 0.690 | 5.7% | 860,864 | 172.17 | 1/0/0 | OK |
| Stage4_Object_5000 | Interpreter.HotExecute | 76.356 | 86.265 | 28.955 | 42.610 | 37.9% | 66,176,304 | 13235.26 | 43/10/4 | OK |
| Stage4_Filter_5000 | CSharp.HotExecute | 0.021 | 0.020 | 0.002 | 0.002 | 8.2% | 36,736 | 7.35 | 0/0/0 | OK |
| Stage4_Filter_5000 | CSharpDynamic.HotExecute | 0.043 | 0.043 | 0.001 | 0.001 | 1.6% | 324,416 | 64.88 | 0/0/0 | OK |
| Stage4_Filter_5000 | IL.HotExecute | 0.914 | 0.869 | 0.106 | 0.157 | 11.6% | 1,087,192 | 217.44 | 1/0/0 | OK |
| Stage4_Filter_5000 | VM.HotExecute | 1.976 | 1.976 | 0.018 | 0.027 | 0.9% | 210,208 | 42.04 | 0/0/0 | OK |
| Stage4_Filter_5000 | VM.ConstructAndExecute | 1.993 | 1.994 | 0.024 | 0.035 | 1.2% | 214,136 | 42.83 | 0/0/0 | OK |
| Stage4_Filter_5000 | Interpreter.HotExecute | 5.609 | 5.561 | 0.235 | 0.347 | 4.2% | 7,482,024 | 1496.40 | 5/0/0 | OK |
| Stage4_List_10000 | CSharp.HotExecute | 0.026 | 0.026 | 0.002 | 0.003 | 7.2% | 131,440 | 13.14 | 0/0/0 | OK |
| Stage4_List_10000 | CSharpDynamic.HotExecute | 0.065 | 0.065 | 0.001 | 0.002 | 1.9% | 502,496 | 50.25 | 0/0/0 | OK |
| Stage4_List_10000 | IL.HotExecute | 1.197 | 0.968 | 0.523 | 0.770 | 43.8% | 745,072 | 74.51 | 1/0/0 | OK |
| Stage4_List_10000 | VM.HotExecute | 3.004 | 3.011 | 0.031 | 0.046 | 1.0% | 404,656 | 40.47 | 0/0/0 | OK |
| Stage4_List_10000 | VM.ConstructAndExecute | 2.851 | 3.003 | 0.348 | 0.512 | 12.2% | 408,584 | 40.86 | 0/0/0 | OK |
| Stage4_List_10000 | Interpreter.HotExecute | 7.935 | 7.644 | 0.955 | 1.405 | 12.0% | 10,365,496 | 1036.55 | 7/2/1 | OK |
| Stage4_Object_10000 | CSharp.HotExecute | 0.064 | 0.066 | 0.003 | 0.005 | 5.2% | 320,056 | 32.01 | 0/0/0 | OK |
| Stage4_Object_10000 | CSharpDynamic.HotExecute | 0.067 | 0.067 | 0.002 | 0.002 | 2.4% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_Object_10000 | IL.HotExecute | 2.576 | 2.622 | 0.155 | 0.228 | 6.0% | 7,945,032 | 794.50 | 5/0/0 | OK |
| Stage4_Object_10000 | VM.HotExecute | 4.426 | 4.422 | 0.140 | 0.206 | 3.2% | 1,707,504 | 170.75 | 0/0/0 | OK |
| Stage4_Object_10000 | VM.ConstructAndExecute | 4.629 | 4.344 | 0.445 | 0.655 | 9.6% | 1,711,920 | 171.19 | 1/0/0 | OK |
| Stage4_Object_10000 | Interpreter.HotExecute | 76.784 | 78.008 | 3.699 | 5.444 | 4.8% | 128,246,792 | 12824.68 | 84/23/8 | OK |
| Stage4_Filter_10000 | CSharp.HotExecute | 0.039 | 0.040 | 0.004 | 0.006 | 10.7% | 73,104 | 7.31 | 0/0/0 | OK |
| Stage4_Filter_10000 | CSharpDynamic.HotExecute | 0.082 | 0.083 | 0.004 | 0.006 | 5.4% | 648,272 | 64.83 | 0/0/0 | OK |
| Stage4_Filter_10000 | IL.HotExecute | 0.979 | 0.749 | 0.531 | 0.781 | 54.3% | 2,171,104 | 217.11 | 1/0/0 | OK |
| Stage4_Filter_10000 | VM.HotExecute | 1.583 | 1.575 | 0.020 | 0.030 | 1.3% | 534,064 | 53.41 | 0/0/0 | OK |
| Stage4_Filter_10000 | VM.ConstructAndExecute | 1.822 | 1.645 | 0.459 | 0.676 | 25.2% | 537,992 | 53.80 | 1/0/0 | OK |
| Stage4_Filter_10000 | Interpreter.HotExecute | 10.759 | 10.723 | 0.308 | 0.453 | 2.9% | 14,939,424 | 1493.94 | 8/4/2 | OK |
| Stage4_List_20000 | CSharp.HotExecute | 0.102 | 0.046 | 0.129 | 0.191 | 126.6% | 262,496 | 13.12 | 0/0/0 | OK |
| Stage4_List_20000 | CSharpDynamic.HotExecute | 0.391 | 0.109 | 0.514 | 0.756 | 131.5% | 1,004,624 | 50.23 | 1/1/1 | OK |
| Stage4_List_20000 | IL.HotExecute | 0.730 | 0.318 | 0.918 | 1.351 | 125.8% | 1,487,200 | 74.36 | 1/1/0 | OK |
| Stage4_List_20000 | VM.HotExecute | 2.339 | 2.241 | 0.232 | 0.341 | 9.9% | 906,784 | 45.34 | 1/1/1 | OK |
| Stage4_List_20000 | VM.ConstructAndExecute | 2.550 | 2.297 | 0.605 | 0.890 | 23.7% | 910,712 | 45.54 | 1/1/1 | OK |
| Stage4_List_20000 | Interpreter.HotExecute | 14.627 | 14.062 | 1.663 | 2.447 | 11.4% | 20,707,560 | 1035.38 | 11/1/0 | OK |
| Stage4_Object_20000 | CSharp.HotExecute | 0.106 | 0.105 | 0.006 | 0.009 | 5.6% | 640,056 | 32.00 | 0/0/0 | OK |
| Stage4_Object_20000 | CSharpDynamic.HotExecute | 0.130 | 0.128 | 0.005 | 0.008 | 4.1% | 1,004,624 | 50.23 | 0/0/0 | OK |
| Stage4_Object_20000 | IL.HotExecute | 5.150 | 5.149 | 0.041 | 0.060 | 0.8% | 15,887,200 | 794.36 | 10/0/0 | OK |
| Stage4_Object_20000 | VM.HotExecute | 9.665 | 8.673 | 2.017 | 2.969 | 20.9% | 3,409,672 | 170.48 | 3/1/1 | OK |
| Stage4_Object_20000 | VM.ConstructAndExecute | 8.851 | 8.736 | 0.506 | 0.745 | 5.7% | 3,414,088 | 170.70 | 1/1/0 | OK |
| Stage4_Object_20000 | Interpreter.HotExecute | 141.467 | 140.180 | 5.367 | 7.898 | 3.8% | 256,468,848 | 12823.44 | 161/39/11 | OK |
| Stage4_Filter_20000 | CSharp.HotExecute | 0.054 | 0.053 | 0.003 | 0.005 | 6.0% | 145,896 | 7.29 | 0/0/0 | OK |
| Stage4_Filter_20000 | CSharpDynamic.HotExecute | 0.147 | 0.147 | 0.002 | 0.003 | 1.4% | 1,295,992 | 64.80 | 0/0/0 | OK |
| Stage4_Filter_20000 | IL.HotExecute | 1.269 | 0.770 | 0.699 | 1.028 | 55.0% | 4,338,768 | 216.94 | 2/0/0 | OK |
| Stage4_Filter_20000 | VM.HotExecute | 3.507 | 3.173 | 0.746 | 1.098 | 21.3% | 1,181,784 | 59.09 | 2/1/1 | OK |
| Stage4_Filter_20000 | VM.ConstructAndExecute | 3.221 | 3.215 | 0.032 | 0.047 | 1.0% | 1,185,712 | 59.29 | 0/0/0 | OK |
| Stage4_Filter_20000 | Interpreter.HotExecute | 22.164 | 22.175 | 0.699 | 1.029 | 3.2% | 29,853,536 | 1492.68 | 19/6/2 | OK |
| Stage4_AddDiscard_10000 | CSharp.HotExecute | 0.025 | 0.024 | 0.004 | 0.006 | 16.5% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | CSharpDynamic.HotExecute | 0.349 | 0.062 | 0.639 | 0.940 | 183.2% | 502,456 | 50.25 | 1/1/1 | OK |
| Stage4_AddDiscard_10000 | IL.HotExecute | 0.082 | 0.079 | 0.005 | 0.008 | 6.2% | 505,056 | 50.51 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | VM.HotExecute | 0.852 | 0.527 | 0.738 | 1.086 | 86.7% | 404,616 | 40.46 | 1/0/0 | OK |
| Stage4_AddDiscard_10000 | VM.ConstructAndExecute | 0.532 | 0.526 | 0.011 | 0.016 | 2.0% | 408,544 | 40.85 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | Interpreter.HotExecute | 4.110 | 4.569 | 1.095 | 1.612 | 26.6% | 5,965,280 | 596.53 | 3/1/0 | OK |
| Stage4_AddConsume_10000 | CSharp.HotExecute | 0.023 | 0.025 | 0.003 | 0.005 | 13.4% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddConsume_10000 | CSharpDynamic.HotExecute | 0.064 | 0.064 | 0.001 | 0.001 | 1.1% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_AddConsume_10000 | IL.HotExecute | 0.099 | 0.097 | 0.006 | 0.009 | 6.2% | 505,032 | 50.50 | 0/0/0 | OK |
| Stage4_AddConsume_10000 | VM.HotExecute | 0.868 | 0.856 | 0.040 | 0.059 | 4.6% | 404,616 | 40.46 | 1/1/1 | OK |
| Stage4_AddConsume_10000 | VM.ConstructAndExecute | 2.698 | 2.419 | 0.553 | 0.814 | 20.5% | 408,544 | 40.85 | 5/2/0 | OK |
| Stage4_AddConsume_10000 | Interpreter.HotExecute | 4.595 | 4.604 | 0.015 | 0.022 | 0.3% | 7,085,216 | 708.52 | 0/0/0 | OK |
| Stage4_Index_10000 | CSharp.HotExecute | 0.025 | 0.026 | 0.002 | 0.002 | 5.9% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Index_10000 | CSharpDynamic.HotExecute | 0.061 | 0.060 | 0.003 | 0.004 | 4.4% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_Index_10000 | IL.HotExecute | 0.410 | 0.155 | 0.573 | 0.843 | 139.7% | 745,032 | 74.50 | 1/0/0 | OK |
| Stage4_Index_10000 | VM.HotExecute | 1.123 | 1.120 | 0.018 | 0.026 | 1.6% | 404,616 | 40.46 | 0/0/0 | OK |
| Stage4_Index_10000 | VM.ConstructAndExecute | 1.142 | 1.140 | 0.008 | 0.011 | 0.7% | 408,544 | 40.85 | 0/0/0 | OK |
| Stage4_Index_10000 | Interpreter.HotExecute | 7.151 | 7.256 | 0.596 | 0.877 | 8.3% | 10,365,304 | 1036.53 | 6/2/1 | OK |
| Stage4_Enumerate_10000 | CSharp.HotExecute | 0.022 | 0.022 | 0.001 | 0.001 | 4.2% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Enumerate_10000 | CSharpDynamic.HotExecute | 0.196 | 0.064 | 0.299 | 0.439 | 152.2% | 502,456 | 50.25 | 1/0/0 | OK |
| Stage4_Enumerate_10000 | IL.HotExecute | 0.140 | 0.141 | 0.003 | 0.005 | 2.3% | 505,072 | 50.51 | 0/0/0 | OK |
| Stage4_Enumerate_10000 | VM.HotExecute | 2.207 | 2.166 | 0.201 | 0.296 | 9.1% | 404,656 | 40.47 | 0/0/0 | OK |
| Stage4_Enumerate_10000 | VM.ConstructAndExecute | 2.455 | 2.202 | 0.623 | 0.917 | 25.4% | 408,584 | 40.86 | 1/1/1 | OK |
| Stage4_Enumerate_10000 | Interpreter.HotExecute | 5.768 | 5.817 | 0.865 | 1.274 | 15.0% | 8,365,432 | 836.54 | 4/1/0 | OK |
| Stage4_Remove_10000 | CSharp.HotExecute | 0.030 | 0.029 | 0.002 | 0.003 | 7.3% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Remove_10000 | CSharpDynamic.HotExecute | 0.065 | 0.065 | 0.005 | 0.007 | 7.0% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_Remove_10000 | IL.HotExecute | 0.782 | 0.746 | 0.088 | 0.129 | 11.2% | 1,065,032 | 106.50 | 1/0/0 | OK |
| Stage4_Remove_10000 | VM.HotExecute | 1.976 | 1.970 | 0.043 | 0.064 | 2.2% | 1,205,008 | 120.50 | 0/0/0 | OK |
| Stage4_Remove_10000 | VM.ConstructAndExecute | 2.033 | 1.993 | 0.106 | 0.156 | 5.2% | 1,208,936 | 120.89 | 1/0/0 | OK |
| Stage4_Remove_10000 | Interpreter.HotExecute | 7.298 | 7.126 | 0.547 | 0.804 | 7.5% | 11,805,304 | 1180.53 | 7/2/1 | OK |
| Stage4_Dictionary_10000 | CSharp.HotExecute | 0.083 | 0.082 | 0.002 | 0.003 | 2.5% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | CSharpDynamic.HotExecute | 0.083 | 0.080 | 0.005 | 0.008 | 6.5% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | IL.HotExecute | 0.230 | 0.229 | 0.004 | 0.006 | 1.7% | 2,816 | 0.28 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | VM.HotExecute | 0.727 | 0.728 | 0.008 | 0.012 | 1.1% | 760 | 0.08 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | VM.ConstructAndExecute | 0.742 | 0.740 | 0.011 | 0.016 | 1.5% | 4,688 | 0.47 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | Interpreter.HotExecute | 2.808 | 2.717 | 0.143 | 0.211 | 5.1% | 4,423,160 | 442.32 | 2/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| Stage4_List_1000 | Frontend.ParseAST | 0.041 | 0.041 | 0.003 | 38,920 | OK |
| Stage4_List_1000 | VM.CompileBytecode | 0.041 | 0.040 | 0.002 | 31,808 | OK |
| Stage4_List_1000 | IL.CompileIL | 0.311 | 0.335 | 0.049 | 117,936 | OK |
| Stage4_Object_1000 | Frontend.ParseAST | 0.066 | 0.066 | 0.001 | 59,912 | OK |
| Stage4_Object_1000 | VM.CompileBytecode | 0.063 | 0.063 | 0.001 | 52,848 | OK |
| Stage4_Object_1000 | IL.CompileIL | 0.743 | 0.452 | 0.613 | 225,896 | OK |
| Stage4_Filter_1000 | Frontend.ParseAST | 0.069 | 0.068 | 0.002 | 52,424 | OK |
| Stage4_Filter_1000 | VM.CompileBytecode | 0.105 | 0.105 | 0.002 | 57,168 | OK |
| Stage4_Filter_1000 | IL.CompileIL | 0.345 | 0.342 | 0.008 | 193,344 | OK |
| Stage4_List_5000 | Frontend.ParseAST | 0.046 | 0.046 | 0.001 | 38,920 | OK |
| Stage4_List_5000 | VM.CompileBytecode | 0.053 | 0.052 | 0.002 | 31,808 | OK |
| Stage4_List_5000 | IL.CompileIL | 0.256 | 0.252 | 0.008 | 117,936 | OK |
| Stage4_Object_5000 | Frontend.ParseAST | 0.076 | 0.076 | 0.002 | 59,912 | OK |
| Stage4_Object_5000 | VM.CompileBytecode | 0.087 | 0.086 | 0.002 | 52,848 | OK |
| Stage4_Object_5000 | IL.CompileIL | 0.416 | 0.407 | 0.015 | 221,472 | OK |
| Stage4_Filter_5000 | Frontend.ParseAST | 0.085 | 0.087 | 0.004 | 52,424 | OK |
| Stage4_Filter_5000 | VM.CompileBytecode | 0.074 | 0.073 | 0.003 | 57,168 | OK |
| Stage4_Filter_5000 | IL.CompileIL | 0.283 | 0.271 | 0.026 | 193,344 | OK |
| Stage4_List_10000 | Frontend.ParseAST | 0.045 | 0.045 | 0.001 | 38,920 | OK |
| Stage4_List_10000 | VM.CompileBytecode | 0.039 | 0.038 | 0.002 | 31,808 | OK |
| Stage4_List_10000 | IL.CompileIL | 0.200 | 0.200 | 0.005 | 117,944 | OK |
| Stage4_Object_10000 | Frontend.ParseAST | 0.088 | 0.090 | 0.005 | 59,920 | OK |
| Stage4_Object_10000 | VM.CompileBytecode | 0.070 | 0.069 | 0.004 | 52,848 | OK |
| Stage4_Object_10000 | IL.CompileIL | 0.376 | 0.370 | 0.017 | 221,408 | OK |
| Stage4_Filter_10000 | Frontend.ParseAST | 0.025 | 0.024 | 0.001 | 52,384 | OK |
| Stage4_Filter_10000 | VM.CompileBytecode | 0.022 | 0.021 | 0.001 | 57,128 | OK |
| Stage4_Filter_10000 | IL.CompileIL | 0.164 | 0.166 | 0.005 | 193,048 | OK |
| Stage4_List_20000 | Frontend.ParseAST | 0.246 | 0.016 | 0.514 | 38,880 | OK |
| Stage4_List_20000 | VM.CompileBytecode | 0.010 | 0.010 | 0.000 | 31,768 | OK |
| Stage4_List_20000 | IL.CompileIL | 0.185 | 0.178 | 0.044 | 117,776 | OK |
| Stage4_Object_20000 | Frontend.ParseAST | 0.033 | 0.033 | 0.001 | 59,880 | OK |
| Stage4_Object_20000 | VM.CompileBytecode | 0.020 | 0.020 | 0.001 | 52,808 | OK |
| Stage4_Object_20000 | IL.CompileIL | 0.235 | 0.235 | 0.012 | 221,176 | OK |
| Stage4_Filter_20000 | Frontend.ParseAST | 0.011 | 0.011 | 0.000 | 52,384 | OK |
| Stage4_Filter_20000 | VM.CompileBytecode | 0.017 | 0.017 | 0.001 | 56,912 | OK |
| Stage4_Filter_20000 | IL.CompileIL | 0.168 | 0.165 | 0.007 | 193,048 | OK |
| Stage4_AddDiscard_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 33,024 | OK |
| Stage4_AddDiscard_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 24,168 | OK |
| Stage4_AddDiscard_10000 | IL.CompileIL | 0.130 | 0.129 | 0.004 | 97,008 | OK |
| Stage4_AddConsume_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,688 | OK |
| Stage4_AddConsume_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 28,144 | OK |
| Stage4_AddConsume_10000 | IL.CompileIL | 0.130 | 0.131 | 0.002 | 106,240 | OK |
| Stage4_Index_10000 | Frontend.ParseAST | 0.008 | 0.007 | 0.000 | 38,112 | OK |
| Stage4_Index_10000 | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 30,072 | OK |
| Stage4_Index_10000 | IL.CompileIL | 0.419 | 0.138 | 0.632 | 108,320 | OK |
| Stage4_Enumerate_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 36,800 | OK |
| Stage4_Enumerate_10000 | VM.CompileBytecode | 0.008 | 0.007 | 0.001 | 27,128 | OK |
| Stage4_Enumerate_10000 | IL.CompileIL | 0.128 | 0.127 | 0.004 | 101,736 | OK |
| Stage4_Remove_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,272 | OK |
| Stage4_Remove_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 30,048 | OK |
| Stage4_Remove_10000 | IL.CompileIL | 0.127 | 0.129 | 0.005 | 110,112 | OK |
| Stage4_Dictionary_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 33,536 | OK |
| Stage4_Dictionary_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 25,792 | OK |
| Stage4_Dictionary_10000 | IL.CompileIL | 0.130 | 0.131 | 0.004 | 96,248 | OK |
