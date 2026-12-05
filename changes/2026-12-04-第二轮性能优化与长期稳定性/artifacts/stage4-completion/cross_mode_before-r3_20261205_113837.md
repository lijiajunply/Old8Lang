# Old8Lang 三端与 C# 性能基线报告（before-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T03:37:59.3054850Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Stage4_List_1000 | CSharp.HotExecute | 0.012 | 0.009 | 0.010 | 0.005 | 88.0% | 8,464 | 8.46 | 0/0/0 | OK |
| Stage4_List_1000 | CSharpDynamic.HotExecute | 0.017 | 0.013 | 0.006 | 0.003 | 35.7% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_List_1000 | IL.HotExecute | 0.237 | 0.207 | 0.063 | 0.029 | 26.6% | 178,184 | 178.18 | 0/0/0 | OK |
| Stage4_List_1000 | VM.HotExecute | 0.308 | 0.283 | 0.043 | 0.020 | 14.1% | 17,104 | 17.10 | 0/0/0 | OK |
| Stage4_List_1000 | VM.ConstructAndExecute | 0.322 | 0.297 | 0.043 | 0.020 | 13.3% | 21,088 | 21.09 | 0/0/0 | OK |
| Stage4_List_1000 | Interpreter.HotExecute | 4.738 | 4.767 | 0.252 | 0.116 | 5.3% | 1,112,088 | 1112.09 | 8/0/0 | OK |
| Stage4_Object_1000 | CSharp.HotExecute | 0.040 | 0.016 | 0.117 | 0.054 | 295.0% | 32,096 | 32.10 | 1/0/0 | OK |
| Stage4_Object_1000 | CSharpDynamic.HotExecute | 0.036 | 0.015 | 0.113 | 0.052 | 314.0% | 40,640 | 40.64 | 1/0/0 | OK |
| Stage4_Object_1000 | IL.HotExecute | 0.815 | 0.809 | 0.282 | 0.130 | 34.6% | 899,216 | 899.22 | 5/0/0 | OK |
| Stage4_Object_1000 | VM.HotExecute | 0.827 | 0.571 | 0.325 | 0.150 | 39.3% | 165,688 | 165.69 | 1/0/0 | OK |
| Stage4_Object_1000 | VM.ConstructAndExecute | 0.823 | 0.575 | 0.356 | 0.164 | 43.3% | 170,160 | 170.16 | 1/0/0 | OK |
| Stage4_Object_1000 | Interpreter.HotExecute | 9.674 | 9.202 | 1.883 | 0.868 | 19.5% | 12,988,904 | 12988.90 | 78/37/3 | OK |
| Stage4_Filter_1000 | CSharp.HotExecute | 0.009 | 0.009 | 0.001 | 0.001 | 14.0% | 8,400 | 8.40 | 0/0/0 | OK |
| Stage4_Filter_1000 | CSharpDynamic.HotExecute | 0.014 | 0.014 | 0.001 | 0.000 | 7.1% | 57,040 | 57.04 | 0/0/0 | OK |
| Stage4_Filter_1000 | IL.HotExecute | 0.099 | 0.090 | 0.040 | 0.018 | 40.7% | 312,304 | 312.30 | 2/0/0 | OK |
| Stage4_Filter_1000 | VM.HotExecute | 0.161 | 0.160 | 0.004 | 0.002 | 2.4% | 25,512 | 25.51 | 0/0/0 | OK |
| Stage4_Filter_1000 | VM.ConstructAndExecute | 0.175 | 0.174 | 0.005 | 0.002 | 3.0% | 29,496 | 29.50 | 0/0/0 | OK |
| Stage4_Filter_1000 | Interpreter.HotExecute | 0.943 | 0.905 | 0.082 | 0.038 | 8.7% | 1,508,256 | 1508.26 | 10/0/0 | OK |
| Stage4_List_5000 | CSharp.HotExecute | 0.017 | 0.017 | 0.004 | 0.002 | 23.9% | 65,840 | 13.17 | 0/0/0 | OK |
| Stage4_List_5000 | CSharpDynamic.HotExecute | 0.045 | 0.033 | 0.061 | 0.028 | 134.0% | 251,360 | 50.27 | 2/0/0 | OK |
| Stage4_List_5000 | IL.HotExecute | 0.252 | 0.211 | 0.128 | 0.059 | 51.0% | 933,936 | 186.79 | 5/0/0 | OK |
| Stage4_List_5000 | VM.HotExecute | 0.570 | 0.568 | 0.012 | 0.006 | 2.2% | 153,520 | 30.70 | 0/0/0 | OK |
| Stage4_List_5000 | VM.ConstructAndExecute | 0.593 | 0.579 | 0.067 | 0.031 | 11.3% | 157,504 | 31.50 | 2/0/0 | OK |
| Stage4_List_5000 | Interpreter.HotExecute | 3.023 | 3.082 | 0.245 | 0.113 | 8.1% | 5,194,360 | 1038.87 | 32/0/0 | OK |
| Stage4_Object_5000 | CSharp.HotExecute | 0.023 | 0.023 | 0.002 | 0.001 | 8.0% | 160,056 | 32.01 | 0/0/0 | OK |
| Stage4_Object_5000 | CSharpDynamic.HotExecute | 0.039 | 0.029 | 0.034 | 0.016 | 88.9% | 251,360 | 50.27 | 3/0/0 | OK |
| Stage4_Object_5000 | IL.HotExecute | 1.537 | 1.536 | 0.305 | 0.141 | 19.9% | 4,533,936 | 906.79 | 27/0/0 | OK |
| Stage4_Object_5000 | VM.HotExecute | 2.220 | 2.183 | 0.149 | 0.069 | 6.7% | 856,280 | 171.26 | 6/0/0 | OK |
| Stage4_Object_5000 | VM.ConstructAndExecute | 2.357 | 2.314 | 0.287 | 0.132 | 12.2% | 860,752 | 172.15 | 3/0/0 | OK |
| Stage4_Object_5000 | Interpreter.HotExecute | 36.588 | 36.584 | 4.211 | 1.940 | 11.5% | 64,135,584 | 12827.12 | 438/120/45 | OK |
| Stage4_Filter_5000 | CSharp.HotExecute | 0.021 | 0.008 | 0.058 | 0.027 | 279.0% | 36,696 | 7.34 | 0/0/0 | OK |
| Stage4_Filter_5000 | CSharpDynamic.HotExecute | 0.052 | 0.037 | 0.063 | 0.029 | 119.8% | 324,376 | 64.88 | 2/0/0 | OK |
| Stage4_Filter_5000 | IL.HotExecute | 0.396 | 0.327 | 0.131 | 0.060 | 33.0% | 1,593,912 | 318.78 | 10/0/0 | OK |
| Stage4_Filter_5000 | VM.HotExecute | 0.795 | 0.787 | 0.035 | 0.016 | 4.4% | 210,168 | 42.03 | 2/0/0 | OK |
| Stage4_Filter_5000 | VM.ConstructAndExecute | 0.806 | 0.799 | 0.026 | 0.012 | 3.2% | 214,152 | 42.83 | 1/0/0 | OK |
| Stage4_Filter_5000 | Interpreter.HotExecute | 4.375 | 4.392 | 0.174 | 0.080 | 4.0% | 7,481,920 | 1496.38 | 45/0/0 | OK |
| Stage4_List_10000 | CSharp.HotExecute | 0.013 | 0.013 | 0.002 | 0.001 | 14.4% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_List_10000 | CSharpDynamic.HotExecute | 0.077 | 0.055 | 0.107 | 0.049 | 137.9% | 502,456 | 50.25 | 2/0/0 | OK |
| Stage4_List_10000 | IL.HotExecute | 0.739 | 0.416 | 0.603 | 0.278 | 81.6% | 1,865,032 | 186.50 | 12/0/0 | OK |
| Stage4_List_10000 | VM.HotExecute | 1.151 | 1.120 | 0.196 | 0.090 | 17.0% | 404,616 | 40.46 | 1/0/0 | OK |
| Stage4_List_10000 | VM.ConstructAndExecute | 1.265 | 1.151 | 0.314 | 0.145 | 24.8% | 408,600 | 40.86 | 7/5/5 | OK |
| Stage4_List_10000 | Interpreter.HotExecute | 6.866 | 6.744 | 0.596 | 0.275 | 8.7% | 10,365,392 | 1036.54 | 62/22/7 | OK |
| Stage4_Object_10000 | CSharp.HotExecute | 0.047 | 0.044 | 0.019 | 0.009 | 39.9% | 320,056 | 32.01 | 1/0/0 | OK |
| Stage4_Object_10000 | CSharpDynamic.HotExecute | 0.085 | 0.058 | 0.092 | 0.043 | 108.5% | 502,456 | 50.25 | 4/0/0 | OK |
| Stage4_Object_10000 | IL.HotExecute | 3.362 | 3.373 | 0.344 | 0.158 | 10.2% | 9,065,032 | 906.50 | 53/0/0 | OK |
| Stage4_Object_10000 | VM.HotExecute | 4.600 | 4.445 | 0.706 | 0.326 | 15.4% | 1,707,376 | 170.74 | 8/0/0 | OK |
| Stage4_Object_10000 | VM.ConstructAndExecute | 4.841 | 4.683 | 0.478 | 0.220 | 9.9% | 1,711,848 | 171.18 | 12/0/0 | OK |
| Stage4_Object_10000 | Interpreter.HotExecute | 76.319 | 75.170 | 6.326 | 2.915 | 8.3% | 128,246,688 | 12824.67 | 852/246/87 | OK |
| Stage4_Filter_10000 | CSharp.HotExecute | 0.015 | 0.015 | 0.001 | 0.000 | 7.0% | 73,104 | 7.31 | 0/0/0 | OK |
| Stage4_Filter_10000 | CSharpDynamic.HotExecute | 0.094 | 0.072 | 0.089 | 0.041 | 94.3% | 648,272 | 64.83 | 3/0/0 | OK |
| Stage4_Filter_10000 | IL.HotExecute | 1.162 | 0.675 | 0.727 | 0.335 | 62.5% | 3,184,568 | 318.46 | 19/5/0 | OK |
| Stage4_Filter_10000 | VM.HotExecute | 1.629 | 1.593 | 0.204 | 0.094 | 12.5% | 534,064 | 53.41 | 1/1/1 | OK |
| Stage4_Filter_10000 | VM.ConstructAndExecute | 1.731 | 1.615 | 0.388 | 0.179 | 22.4% | 538,048 | 53.80 | 4/2/2 | OK |
| Stage4_Filter_10000 | Interpreter.HotExecute | 10.161 | 10.274 | 0.543 | 0.250 | 5.3% | 14,939,424 | 1493.94 | 90/28/15 | OK |
| Stage4_List_20000 | CSharp.HotExecute | 0.029 | 0.029 | 0.003 | 0.001 | 10.8% | 262,496 | 13.12 | 0/0/0 | OK |
| Stage4_List_20000 | CSharpDynamic.HotExecute | 0.912 | 0.123 | 0.941 | 0.433 | 103.1% | 1,004,624 | 50.23 | 24/24/12 | OK |
| Stage4_List_20000 | IL.HotExecute | 1.030 | 0.810 | 0.736 | 0.339 | 71.4% | 3,727,200 | 186.36 | 5/4/1 | OK |
| Stage4_List_20000 | VM.HotExecute | 2.896 | 2.285 | 1.058 | 0.488 | 36.5% | 906,784 | 45.34 | 16/15/4 | OK |
| Stage4_List_20000 | VM.ConstructAndExecute | 2.523 | 2.278 | 0.432 | 0.199 | 17.1% | 910,768 | 45.54 | 14/12/12 | OK |
| Stage4_List_20000 | Interpreter.HotExecute | 13.391 | 13.126 | 0.966 | 0.445 | 7.2% | 20,707,560 | 1035.38 | 112/15/5 | OK |
| Stage4_Object_20000 | CSharp.HotExecute | 0.101 | 0.090 | 0.051 | 0.024 | 50.5% | 640,056 | 32.00 | 2/0/0 | OK |
| Stage4_Object_20000 | CSharpDynamic.HotExecute | 0.184 | 0.126 | 0.205 | 0.094 | 111.1% | 1,004,624 | 50.23 | 4/0/0 | OK |
| Stage4_Object_20000 | IL.HotExecute | 6.879 | 6.653 | 1.068 | 0.492 | 15.5% | 18,127,200 | 906.36 | 109/5/1 | OK |
| Stage4_Object_20000 | VM.HotExecute | 9.442 | 8.805 | 1.126 | 0.519 | 11.9% | 3,409,544 | 170.48 | 22/16/4 | OK |
| Stage4_Object_20000 | VM.ConstructAndExecute | 9.875 | 9.329 | 1.049 | 0.483 | 10.6% | 3,414,016 | 170.70 | 20/19/1 | OK |
| Stage4_Object_20000 | Interpreter.HotExecute | 150.717 | 148.850 | 10.443 | 4.812 | 6.9% | 256,468,864 | 12823.44 | 1647/403/114 | OK |
| Stage4_Filter_20000 | CSharp.HotExecute | 0.029 | 0.029 | 0.001 | 0.001 | 3.9% | 145,896 | 7.29 | 0/0/0 | OK |
| Stage4_Filter_20000 | CSharpDynamic.HotExecute | 0.229 | 0.139 | 0.288 | 0.133 | 126.1% | 1,295,992 | 64.80 | 6/0/0 | OK |
| Stage4_Filter_20000 | IL.HotExecute | 2.885 | 2.906 | 1.377 | 0.634 | 47.7% | 6,365,528 | 318.28 | 43/15/6 | OK |
| Stage4_Filter_20000 | VM.HotExecute | 3.556 | 3.213 | 0.929 | 0.428 | 26.1% | 1,181,784 | 59.09 | 5/1/1 | OK |
| Stage4_Filter_20000 | VM.ConstructAndExecute | 4.094 | 3.284 | 2.026 | 0.933 | 49.5% | 1,185,768 | 59.29 | 14/9/9 | OK |
| Stage4_Filter_20000 | Interpreter.HotExecute | 22.189 | 21.463 | 3.978 | 1.833 | 17.9% | 29,853,536 | 1492.68 | 182/55/18 | OK |
| Stage4_AddDiscard_10000 | CSharp.HotExecute | 0.041 | 0.021 | 0.139 | 0.064 | 339.6% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | CSharpDynamic.HotExecute | 0.191 | 0.058 | 0.488 | 0.225 | 255.4% | 502,456 | 50.25 | 3/1/1 | OK |
| Stage4_AddDiscard_10000 | IL.HotExecute | 0.402 | 0.278 | 0.492 | 0.227 | 122.6% | 1,145,112 | 114.51 | 5/3/2 | OK |
| Stage4_AddDiscard_10000 | VM.HotExecute | 0.595 | 0.522 | 0.290 | 0.133 | 48.7% | 404,616 | 40.46 | 2/2/2 | OK |
| Stage4_AddDiscard_10000 | VM.ConstructAndExecute | 0.648 | 0.536 | 0.380 | 0.175 | 58.6% | 408,600 | 40.86 | 5/4/4 | OK |
| Stage4_AddDiscard_10000 | Interpreter.HotExecute | 4.362 | 4.482 | 1.048 | 0.483 | 24.0% | 5,965,280 | 596.53 | 39/9/1 | OK |
| Stage4_AddConsume_10000 | CSharp.HotExecute | 0.025 | 0.008 | 0.120 | 0.055 | 477.8% | 131,400 | 13.14 | 1/1/0 | OK |
| Stage4_AddConsume_10000 | CSharpDynamic.HotExecute | 0.205 | 0.049 | 0.574 | 0.264 | 279.9% | 502,456 | 50.25 | 4/3/0 | OK |
| Stage4_AddConsume_10000 | IL.HotExecute | 0.649 | 0.351 | 0.575 | 0.265 | 88.6% | 1,625,032 | 162.50 | 12/1/1 | OK |
| Stage4_AddConsume_10000 | VM.HotExecute | 0.867 | 0.842 | 0.131 | 0.060 | 15.1% | 404,616 | 40.46 | 2/2/2 | OK |
| Stage4_AddConsume_10000 | VM.ConstructAndExecute | 1.036 | 0.857 | 0.529 | 0.244 | 51.0% | 408,600 | 40.86 | 9/8/7 | OK |
| Stage4_AddConsume_10000 | Interpreter.HotExecute | 6.039 | 5.981 | 1.126 | 0.519 | 18.6% | 7,085,216 | 708.52 | 39/10/0 | OK |
| Stage4_Index_10000 | CSharp.HotExecute | 0.027 | 0.014 | 0.092 | 0.043 | 338.1% | 131,400 | 13.14 | 1/0/0 | OK |
| Stage4_Index_10000 | CSharpDynamic.HotExecute | 0.080 | 0.057 | 0.114 | 0.053 | 142.6% | 502,456 | 50.25 | 2/0/0 | OK |
| Stage4_Index_10000 | IL.HotExecute | 0.765 | 0.441 | 0.603 | 0.278 | 78.8% | 1,865,032 | 186.50 | 12/0/0 | OK |
| Stage4_Index_10000 | VM.HotExecute | 1.144 | 1.136 | 0.025 | 0.011 | 2.2% | 404,616 | 40.46 | 0/0/0 | OK |
| Stage4_Index_10000 | VM.ConstructAndExecute | 1.294 | 1.154 | 0.334 | 0.154 | 25.8% | 408,600 | 40.86 | 8/6/6 | OK |
| Stage4_Index_10000 | Interpreter.HotExecute | 7.131 | 7.092 | 0.696 | 0.321 | 9.8% | 10,365,304 | 1036.53 | 62/23/6 | OK |
| Stage4_Enumerate_10000 | CSharp.HotExecute | 0.014 | 0.014 | 0.001 | 0.001 | 9.3% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Enumerate_10000 | CSharpDynamic.HotExecute | 0.090 | 0.056 | 0.171 | 0.079 | 190.9% | 502,456 | 50.25 | 2/0/0 | OK |
| Stage4_Enumerate_10000 | IL.HotExecute | 0.705 | 0.394 | 0.738 | 0.340 | 104.7% | 1,625,072 | 162.51 | 11/4/2 | OK |
| Stage4_Enumerate_10000 | VM.HotExecute | 1.518 | 1.363 | 0.465 | 0.214 | 30.6% | 404,656 | 40.47 | 5/4/3 | OK |
| Stage4_Enumerate_10000 | VM.ConstructAndExecute | 1.428 | 1.331 | 0.314 | 0.145 | 22.0% | 408,640 | 40.86 | 4/3/3 | OK |
| Stage4_Enumerate_10000 | Interpreter.HotExecute | 5.865 | 5.657 | 0.993 | 0.458 | 16.9% | 8,365,432 | 836.54 | 50/14/2 | OK |
| Stage4_Remove_10000 | CSharp.HotExecute | 0.018 | 0.018 | 0.001 | 0.000 | 5.1% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Remove_10000 | CSharpDynamic.HotExecute | 0.059 | 0.059 | 0.005 | 0.002 | 8.2% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_Remove_10000 | IL.HotExecute | 0.694 | 0.607 | 0.269 | 0.124 | 38.7% | 2,185,032 | 218.50 | 8/5/2 | OK |
| Stage4_Remove_10000 | VM.HotExecute | 1.937 | 1.877 | 0.255 | 0.117 | 13.2% | 1,204,880 | 120.49 | 12/5/2 | OK |
| Stage4_Remove_10000 | VM.ConstructAndExecute | 1.953 | 1.837 | 0.372 | 0.171 | 19.0% | 1,208,864 | 120.89 | 18/8/4 | OK |
| Stage4_Remove_10000 | Interpreter.HotExecute | 6.612 | 6.562 | 0.277 | 0.128 | 4.2% | 11,805,304 | 1180.53 | 64/6/2 | OK |
| Stage4_Dictionary_10000 | CSharp.HotExecute | 0.073 | 0.072 | 0.002 | 0.001 | 3.4% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | CSharpDynamic.HotExecute | 0.072 | 0.072 | 0.002 | 0.001 | 3.2% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | IL.HotExecute | 0.272 | 0.261 | 0.032 | 0.015 | 11.6% | 482,816 | 48.28 | 3/0/0 | OK |
| Stage4_Dictionary_10000 | VM.HotExecute | 0.748 | 0.750 | 0.014 | 0.007 | 1.9% | 760 | 0.08 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | VM.ConstructAndExecute | 0.762 | 0.758 | 0.031 | 0.014 | 4.1% | 4,744 | 0.47 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | Interpreter.HotExecute | 2.610 | 2.592 | 0.121 | 0.056 | 4.6% | 4,423,160 | 442.32 | 27/2/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| Stage4_List_1000 | Frontend.ParseAST | 0.040 | 0.039 | 0.005 | 38,920 | OK |
| Stage4_List_1000 | VM.CompileBytecode | 0.036 | 0.035 | 0.002 | 31,808 | OK |
| Stage4_List_1000 | IL.CompileIL | 0.248 | 0.205 | 0.202 | 118,816 | OK |
| Stage4_Object_1000 | Frontend.ParseAST | 0.099 | 0.077 | 0.149 | 59,912 | OK |
| Stage4_Object_1000 | VM.CompileBytecode | 0.077 | 0.076 | 0.002 | 52,848 | OK |
| Stage4_Object_1000 | IL.CompileIL | 0.463 | 0.411 | 0.151 | 221,816 | OK |
| Stage4_Filter_1000 | Frontend.ParseAST | 0.069 | 0.069 | 0.001 | 52,424 | OK |
| Stage4_Filter_1000 | VM.CompileBytecode | 0.079 | 0.079 | 0.002 | 57,168 | OK |
| Stage4_Filter_1000 | IL.CompileIL | 0.311 | 0.264 | 0.143 | 195,800 | OK |
| Stage4_List_5000 | Frontend.ParseAST | 0.043 | 0.042 | 0.002 | 38,920 | OK |
| Stage4_List_5000 | VM.CompileBytecode | 0.038 | 0.036 | 0.005 | 31,808 | OK |
| Stage4_List_5000 | IL.CompileIL | 0.227 | 0.195 | 0.117 | 118,816 | OK |
| Stage4_Object_5000 | Frontend.ParseAST | 0.030 | 0.030 | 0.001 | 59,872 | OK |
| Stage4_Object_5000 | VM.CompileBytecode | 0.065 | 0.064 | 0.003 | 52,808 | OK |
| Stage4_Object_5000 | IL.CompileIL | 0.388 | 0.331 | 0.187 | 221,648 | OK |
| Stage4_Filter_5000 | Frontend.ParseAST | 0.020 | 0.011 | 0.064 | 52,384 | OK |
| Stage4_Filter_5000 | VM.CompileBytecode | 0.016 | 0.016 | 0.000 | 56,912 | OK |
| Stage4_Filter_5000 | IL.CompileIL | 0.176 | 0.151 | 0.104 | 195,504 | OK |
| Stage4_List_10000 | Frontend.ParseAST | 0.008 | 0.007 | 0.002 | 38,880 | OK |
| Stage4_List_10000 | VM.CompileBytecode | 0.008 | 0.007 | 0.000 | 31,608 | OK |
| Stage4_List_10000 | IL.CompileIL | 0.131 | 0.126 | 0.020 | 118,656 | OK |
| Stage4_Object_10000 | Frontend.ParseAST | 0.014 | 0.014 | 0.001 | 59,880 | OK |
| Stage4_Object_10000 | VM.CompileBytecode | 0.015 | 0.015 | 0.000 | 52,504 | OK |
| Stage4_Object_10000 | IL.CompileIL | 0.214 | 0.198 | 0.082 | 221,520 | OK |
| Stage4_Filter_10000 | Frontend.ParseAST | 0.011 | 0.011 | 0.000 | 52,384 | OK |
| Stage4_Filter_10000 | VM.CompileBytecode | 0.021 | 0.015 | 0.035 | 56,912 | OK |
| Stage4_Filter_10000 | IL.CompileIL | 0.214 | 0.155 | 0.203 | 195,504 | OK |
| Stage4_List_20000 | Frontend.ParseAST | 0.011 | 0.007 | 0.030 | 38,880 | OK |
| Stage4_List_20000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 31,608 | OK |
| Stage4_List_20000 | IL.CompileIL | 0.149 | 0.129 | 0.099 | 118,656 | OK |
| Stage4_Object_20000 | Frontend.ParseAST | 0.013 | 0.013 | 0.001 | 59,568 | OK |
| Stage4_Object_20000 | VM.CompileBytecode | 0.020 | 0.014 | 0.028 | 52,312 | OK |
| Stage4_Object_20000 | IL.CompileIL | 0.211 | 0.188 | 0.109 | 221,520 | OK |
| Stage4_Filter_20000 | Frontend.ParseAST | 0.011 | 0.011 | 0.001 | 52,384 | OK |
| Stage4_Filter_20000 | VM.CompileBytecode | 0.015 | 0.015 | 0.000 | 56,912 | OK |
| Stage4_Filter_20000 | IL.CompileIL | 0.155 | 0.148 | 0.047 | 195,504 | OK |
| Stage4_AddDiscard_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 33,024 | OK |
| Stage4_AddDiscard_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.001 | 24,168 | OK |
| Stage4_AddDiscard_10000 | IL.CompileIL | 0.124 | 0.123 | 0.004 | 97,024 | OK |
| Stage4_AddConsume_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,688 | OK |
| Stage4_AddConsume_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 28,144 | OK |
| Stage4_AddConsume_10000 | IL.CompileIL | 0.121 | 0.121 | 0.002 | 106,880 | OK |
| Stage4_Index_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,112 | OK |
| Stage4_Index_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 30,072 | OK |
| Stage4_Index_10000 | IL.CompileIL | 0.126 | 0.125 | 0.003 | 109,208 | OK |
| Stage4_Enumerate_10000 | Frontend.ParseAST | 0.007 | 0.006 | 0.001 | 36,800 | OK |
| Stage4_Enumerate_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.001 | 27,128 | OK |
| Stage4_Enumerate_10000 | IL.CompileIL | 0.159 | 0.123 | 0.178 | 102,912 | OK |
| Stage4_Remove_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,272 | OK |
| Stage4_Remove_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 30,048 | OK |
| Stage4_Remove_10000 | IL.CompileIL | 0.123 | 0.123 | 0.003 | 110,992 | OK |
| Stage4_Dictionary_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 33,536 | OK |
| Stage4_Dictionary_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 25,792 | OK |
| Stage4_Dictionary_10000 | IL.CompileIL | 0.149 | 0.121 | 0.096 | 96,656 | OK |
