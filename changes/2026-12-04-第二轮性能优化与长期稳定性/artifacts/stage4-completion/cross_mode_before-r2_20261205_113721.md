# Old8Lang 三端与 C# 性能基线报告（before-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T03:36:38.6838040Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Stage4_List_1000 | CSharp.HotExecute | 0.009 | 0.008 | 0.009 | 0.004 | 96.8% | 8,464 | 8.46 | 0/0/0 | OK |
| Stage4_List_1000 | CSharpDynamic.HotExecute | 0.014 | 0.013 | 0.004 | 0.002 | 26.4% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_List_1000 | IL.HotExecute | 0.140 | 0.119 | 0.044 | 0.020 | 31.4% | 178,184 | 178.18 | 0/0/0 | OK |
| Stage4_List_1000 | VM.HotExecute | 0.266 | 0.259 | 0.018 | 0.008 | 6.6% | 17,104 | 17.10 | 0/0/0 | OK |
| Stage4_List_1000 | VM.ConstructAndExecute | 0.279 | 0.269 | 0.021 | 0.010 | 7.5% | 21,088 | 21.09 | 0/0/0 | OK |
| Stage4_List_1000 | Interpreter.HotExecute | 3.778 | 3.415 | 0.697 | 0.321 | 18.5% | 1,112,088 | 1112.09 | 8/0/0 | OK |
| Stage4_Object_1000 | CSharp.HotExecute | 0.016 | 0.016 | 0.002 | 0.001 | 14.5% | 32,096 | 32.10 | 0/0/0 | OK |
| Stage4_Object_1000 | CSharpDynamic.HotExecute | 0.015 | 0.015 | 0.002 | 0.001 | 10.2% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_Object_1000 | IL.HotExecute | 1.091 | 1.054 | 0.274 | 0.126 | 25.1% | 899,216 | 899.22 | 6/0/0 | OK |
| Stage4_Object_1000 | VM.HotExecute | 1.472 | 1.648 | 0.419 | 0.193 | 28.4% | 165,688 | 165.69 | 1/0/0 | OK |
| Stage4_Object_1000 | VM.ConstructAndExecute | 1.471 | 1.642 | 0.423 | 0.195 | 28.8% | 170,160 | 170.16 | 1/0/0 | OK |
| Stage4_Object_1000 | Interpreter.HotExecute | 12.878 | 13.787 | 2.123 | 0.978 | 16.5% | 13,181,544 | 13181.54 | 80/38/1 | OK |
| Stage4_Filter_1000 | CSharp.HotExecute | 0.012 | 0.012 | 0.001 | 0.000 | 7.5% | 8,400 | 8.40 | 0/0/0 | OK |
| Stage4_Filter_1000 | CSharpDynamic.HotExecute | 0.014 | 0.014 | 0.001 | 0.001 | 10.1% | 57,040 | 57.04 | 0/0/0 | OK |
| Stage4_Filter_1000 | IL.HotExecute | 0.101 | 0.094 | 0.035 | 0.016 | 34.6% | 312,304 | 312.30 | 2/0/0 | OK |
| Stage4_Filter_1000 | VM.HotExecute | 0.160 | 0.158 | 0.004 | 0.002 | 2.6% | 25,512 | 25.51 | 0/0/0 | OK |
| Stage4_Filter_1000 | VM.ConstructAndExecute | 0.173 | 0.170 | 0.007 | 0.003 | 4.0% | 29,496 | 29.50 | 0/0/0 | OK |
| Stage4_Filter_1000 | Interpreter.HotExecute | 1.124 | 1.087 | 0.077 | 0.035 | 6.8% | 1,508,256 | 1508.26 | 9/0/0 | OK |
| Stage4_List_5000 | CSharp.HotExecute | 0.017 | 0.016 | 0.003 | 0.001 | 16.3% | 65,840 | 13.17 | 0/0/0 | OK |
| Stage4_List_5000 | CSharpDynamic.HotExecute | 0.046 | 0.034 | 0.062 | 0.028 | 134.4% | 251,360 | 50.27 | 2/0/0 | OK |
| Stage4_List_5000 | IL.HotExecute | 0.278 | 0.225 | 0.157 | 0.072 | 56.4% | 933,936 | 186.79 | 6/0/0 | OK |
| Stage4_List_5000 | VM.HotExecute | 0.569 | 0.564 | 0.015 | 0.007 | 2.7% | 153,520 | 30.70 | 0/0/0 | OK |
| Stage4_List_5000 | VM.ConstructAndExecute | 0.597 | 0.578 | 0.076 | 0.035 | 12.8% | 157,504 | 31.50 | 2/0/0 | OK |
| Stage4_List_5000 | Interpreter.HotExecute | 3.065 | 3.132 | 0.264 | 0.122 | 8.6% | 5,194,360 | 1038.87 | 31/0/0 | OK |
| Stage4_Object_5000 | CSharp.HotExecute | 0.020 | 0.020 | 0.001 | 0.001 | 7.0% | 160,056 | 32.01 | 0/0/0 | OK |
| Stage4_Object_5000 | CSharpDynamic.HotExecute | 0.036 | 0.028 | 0.033 | 0.015 | 92.0% | 251,360 | 50.27 | 3/0/0 | OK |
| Stage4_Object_5000 | IL.HotExecute | 1.494 | 1.505 | 0.290 | 0.134 | 19.4% | 4,533,936 | 906.79 | 27/0/0 | OK |
| Stage4_Object_5000 | VM.HotExecute | 2.179 | 2.151 | 0.132 | 0.061 | 6.0% | 856,280 | 171.26 | 6/0/0 | OK |
| Stage4_Object_5000 | VM.ConstructAndExecute | 2.242 | 2.241 | 0.143 | 0.066 | 6.4% | 860,752 | 172.15 | 4/0/0 | OK |
| Stage4_Object_5000 | Interpreter.HotExecute | 34.942 | 35.672 | 2.809 | 1.294 | 8.0% | 64,135,576 | 12827.12 | 437/120/45 | OK |
| Stage4_Filter_5000 | CSharp.HotExecute | 0.022 | 0.008 | 0.065 | 0.030 | 289.5% | 36,696 | 7.34 | 0/0/0 | OK |
| Stage4_Filter_5000 | CSharpDynamic.HotExecute | 0.050 | 0.036 | 0.061 | 0.028 | 122.4% | 324,376 | 64.88 | 1/0/0 | OK |
| Stage4_Filter_5000 | IL.HotExecute | 0.406 | 0.337 | 0.139 | 0.064 | 34.2% | 1,593,912 | 318.78 | 10/0/0 | OK |
| Stage4_Filter_5000 | VM.HotExecute | 0.798 | 0.792 | 0.023 | 0.011 | 2.9% | 210,168 | 42.03 | 1/0/0 | OK |
| Stage4_Filter_5000 | VM.ConstructAndExecute | 0.821 | 0.809 | 0.041 | 0.019 | 5.0% | 214,152 | 42.83 | 2/0/0 | OK |
| Stage4_Filter_5000 | Interpreter.HotExecute | 4.402 | 4.403 | 0.171 | 0.079 | 3.9% | 7,481,920 | 1496.38 | 46/0/0 | OK |
| Stage4_List_10000 | CSharp.HotExecute | 0.013 | 0.012 | 0.003 | 0.001 | 23.9% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_List_10000 | CSharpDynamic.HotExecute | 0.066 | 0.054 | 0.076 | 0.035 | 114.5% | 502,456 | 50.25 | 1/0/0 | OK |
| Stage4_List_10000 | IL.HotExecute | 0.723 | 0.440 | 0.554 | 0.255 | 76.6% | 1,865,032 | 186.50 | 11/0/0 | OK |
| Stage4_List_10000 | VM.HotExecute | 1.152 | 1.123 | 0.185 | 0.085 | 16.1% | 404,616 | 40.46 | 1/0/0 | OK |
| Stage4_List_10000 | VM.ConstructAndExecute | 1.280 | 1.142 | 0.359 | 0.165 | 28.1% | 408,600 | 40.86 | 8/5/5 | OK |
| Stage4_List_10000 | Interpreter.HotExecute | 6.966 | 6.879 | 0.691 | 0.318 | 9.9% | 10,365,392 | 1036.54 | 63/22/6 | OK |
| Stage4_Object_10000 | CSharp.HotExecute | 0.042 | 0.039 | 0.018 | 0.008 | 43.6% | 320,056 | 32.01 | 1/0/0 | OK |
| Stage4_Object_10000 | CSharpDynamic.HotExecute | 0.083 | 0.056 | 0.091 | 0.042 | 109.3% | 502,456 | 50.25 | 4/0/0 | OK |
| Stage4_Object_10000 | IL.HotExecute | 3.345 | 3.365 | 0.343 | 0.158 | 10.3% | 9,065,032 | 906.50 | 54/0/0 | OK |
| Stage4_Object_10000 | VM.HotExecute | 4.483 | 4.375 | 0.419 | 0.193 | 9.4% | 1,707,376 | 170.74 | 8/0/0 | OK |
| Stage4_Object_10000 | VM.ConstructAndExecute | 4.814 | 4.615 | 0.531 | 0.245 | 11.0% | 1,711,848 | 171.18 | 11/0/0 | OK |
| Stage4_Object_10000 | Interpreter.HotExecute | 77.751 | 73.892 | 12.788 | 5.892 | 16.4% | 128,246,704 | 12824.67 | 849/243/87 | OK |
| Stage4_Filter_10000 | CSharp.HotExecute | 0.017 | 0.015 | 0.008 | 0.004 | 46.9% | 73,104 | 7.31 | 0/0/0 | OK |
| Stage4_Filter_10000 | CSharpDynamic.HotExecute | 0.099 | 0.074 | 0.092 | 0.042 | 93.0% | 648,272 | 64.83 | 3/0/0 | OK |
| Stage4_Filter_10000 | IL.HotExecute | 1.332 | 0.744 | 0.955 | 0.440 | 71.7% | 3,184,568 | 318.46 | 20/5/0 | OK |
| Stage4_Filter_10000 | VM.HotExecute | 2.165 | 1.637 | 3.287 | 1.514 | 151.8% | 534,064 | 53.41 | 1/1/1 | OK |
| Stage4_Filter_10000 | VM.ConstructAndExecute | 1.831 | 1.658 | 0.443 | 0.204 | 24.2% | 538,048 | 53.80 | 4/2/2 | OK |
| Stage4_Filter_10000 | Interpreter.HotExecute | 10.891 | 10.607 | 1.508 | 0.695 | 13.9% | 14,939,424 | 1493.94 | 90/28/15 | OK |
| Stage4_List_20000 | CSharp.HotExecute | 0.046 | 0.032 | 0.025 | 0.011 | 53.7% | 262,496 | 13.12 | 0/0/0 | OK |
| Stage4_List_20000 | CSharpDynamic.HotExecute | 1.628 | 1.462 | 1.457 | 0.672 | 89.5% | 1,004,624 | 50.23 | 31/31/16 | OK |
| Stage4_List_20000 | IL.HotExecute | 1.596 | 0.963 | 1.355 | 0.624 | 84.9% | 3,727,200 | 186.36 | 2/2/0 | OK |
| Stage4_List_20000 | VM.HotExecute | 5.076 | 5.060 | 2.758 | 1.271 | 54.3% | 906,784 | 45.34 | 17/16/1 | OK |
| Stage4_List_20000 | VM.ConstructAndExecute | 4.265 | 3.561 | 2.063 | 0.951 | 48.4% | 910,768 | 45.54 | 17/17/16 | OK |
| Stage4_List_20000 | Interpreter.HotExecute | 20.507 | 20.294 | 6.569 | 3.027 | 32.0% | 20,707,560 | 1035.38 | 102/2/1 | OK |
| Stage4_Object_20000 | CSharp.HotExecute | 0.129 | 0.081 | 0.190 | 0.087 | 147.1% | 640,056 | 32.00 | 4/0/0 | OK |
| Stage4_Object_20000 | CSharpDynamic.HotExecute | 0.170 | 0.121 | 0.217 | 0.100 | 127.4% | 1,004,624 | 50.23 | 3/0/0 | OK |
| Stage4_Object_20000 | IL.HotExecute | 6.861 | 6.631 | 1.047 | 0.482 | 15.3% | 18,127,200 | 906.36 | 108/5/0 | OK |
| Stage4_Object_20000 | VM.HotExecute | 9.843 | 9.152 | 2.158 | 0.994 | 21.9% | 3,409,544 | 170.48 | 26/18/7 | OK |
| Stage4_Object_20000 | VM.ConstructAndExecute | 10.098 | 9.483 | 1.809 | 0.834 | 17.9% | 3,414,016 | 170.70 | 19/17/2 | OK |
| Stage4_Object_20000 | Interpreter.HotExecute | 161.717 | 150.577 | 45.290 | 20.868 | 28.0% | 256,468,864 | 12823.44 | 1646/405/112 | OK |
| Stage4_Filter_20000 | CSharp.HotExecute | 0.037 | 0.029 | 0.041 | 0.019 | 110.8% | 145,896 | 7.29 | 1/0/0 | OK |
| Stage4_Filter_20000 | CSharpDynamic.HotExecute | 0.242 | 0.142 | 0.319 | 0.147 | 131.8% | 1,295,992 | 64.80 | 5/0/0 | OK |
| Stage4_Filter_20000 | IL.HotExecute | 3.013 | 3.026 | 1.477 | 0.681 | 49.0% | 6,365,528 | 318.28 | 41/15/5 | OK |
| Stage4_Filter_20000 | VM.HotExecute | 3.771 | 3.230 | 1.622 | 0.747 | 43.0% | 1,181,784 | 59.09 | 7/1/1 | OK |
| Stage4_Filter_20000 | VM.ConstructAndExecute | 4.174 | 3.301 | 2.777 | 1.279 | 66.5% | 1,185,768 | 59.29 | 15/11/11 | OK |
| Stage4_Filter_20000 | Interpreter.HotExecute | 23.136 | 21.832 | 5.987 | 2.758 | 25.9% | 29,853,536 | 1492.68 | 181/57/19 | OK |
| Stage4_AddDiscard_10000 | CSharp.HotExecute | 0.056 | 0.039 | 0.168 | 0.078 | 298.3% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | CSharpDynamic.HotExecute | 0.163 | 0.063 | 0.420 | 0.193 | 256.7% | 502,456 | 50.25 | 3/1/1 | OK |
| Stage4_AddDiscard_10000 | IL.HotExecute | 0.472 | 0.326 | 0.549 | 0.253 | 116.3% | 1,145,112 | 114.51 | 4/2/2 | OK |
| Stage4_AddDiscard_10000 | VM.HotExecute | 0.798 | 0.574 | 0.661 | 0.304 | 82.7% | 404,616 | 40.46 | 4/3/3 | OK |
| Stage4_AddDiscard_10000 | VM.ConstructAndExecute | 0.784 | 0.572 | 0.514 | 0.237 | 65.6% | 408,600 | 40.86 | 6/4/4 | OK |
| Stage4_AddDiscard_10000 | Interpreter.HotExecute | 5.094 | 5.283 | 1.444 | 0.666 | 28.4% | 5,965,280 | 596.53 | 38/11/0 | OK |
| Stage4_AddConsume_10000 | CSharp.HotExecute | 0.009 | 0.009 | 0.001 | 0.000 | 9.5% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddConsume_10000 | CSharpDynamic.HotExecute | 0.219 | 0.054 | 0.511 | 0.236 | 233.7% | 502,456 | 50.25 | 5/1/0 | OK |
| Stage4_AddConsume_10000 | IL.HotExecute | 0.823 | 0.406 | 0.711 | 0.328 | 86.4% | 1,625,032 | 162.50 | 13/0/0 | OK |
| Stage4_AddConsume_10000 | VM.HotExecute | 0.946 | 0.859 | 0.566 | 0.261 | 59.8% | 404,616 | 40.46 | 5/5/4 | OK |
| Stage4_AddConsume_10000 | VM.ConstructAndExecute | 1.079 | 0.886 | 0.444 | 0.204 | 41.1% | 408,600 | 40.86 | 5/4/4 | OK |
| Stage4_AddConsume_10000 | Interpreter.HotExecute | 5.655 | 5.967 | 1.100 | 0.507 | 19.5% | 7,085,216 | 708.52 | 37/15/2 | OK |
| Stage4_Index_10000 | CSharp.HotExecute | 0.014 | 0.013 | 0.001 | 0.000 | 7.5% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Index_10000 | CSharpDynamic.HotExecute | 0.068 | 0.056 | 0.082 | 0.038 | 120.0% | 502,456 | 50.25 | 1/0/0 | OK |
| Stage4_Index_10000 | IL.HotExecute | 0.747 | 0.461 | 0.564 | 0.260 | 75.4% | 1,865,032 | 186.50 | 11/0/0 | OK |
| Stage4_Index_10000 | VM.HotExecute | 1.197 | 1.142 | 0.272 | 0.125 | 22.7% | 404,616 | 40.46 | 2/0/0 | OK |
| Stage4_Index_10000 | VM.ConstructAndExecute | 1.301 | 1.153 | 0.382 | 0.176 | 29.4% | 408,600 | 40.86 | 8/5/5 | OK |
| Stage4_Index_10000 | Interpreter.HotExecute | 7.158 | 7.111 | 0.756 | 0.348 | 10.6% | 10,365,304 | 1036.53 | 63/23/7 | OK |
| Stage4_Enumerate_10000 | CSharp.HotExecute | 0.015 | 0.014 | 0.003 | 0.001 | 16.5% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Enumerate_10000 | CSharpDynamic.HotExecute | 0.100 | 0.057 | 0.172 | 0.079 | 171.3% | 502,456 | 50.25 | 3/0/0 | OK |
| Stage4_Enumerate_10000 | IL.HotExecute | 0.885 | 0.440 | 0.967 | 0.446 | 109.4% | 1,625,072 | 162.51 | 14/9/4 | OK |
| Stage4_Enumerate_10000 | VM.HotExecute | 1.515 | 1.355 | 0.460 | 0.212 | 30.4% | 404,656 | 40.47 | 4/4/4 | OK |
| Stage4_Enumerate_10000 | VM.ConstructAndExecute | 1.354 | 1.316 | 0.160 | 0.074 | 11.8% | 408,640 | 40.86 | 1/1/1 | OK |
| Stage4_Enumerate_10000 | Interpreter.HotExecute | 5.952 | 5.763 | 0.851 | 0.392 | 14.3% | 8,365,432 | 836.54 | 50/11/2 | OK |
| Stage4_Remove_10000 | CSharp.HotExecute | 0.018 | 0.018 | 0.001 | 0.001 | 6.4% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Remove_10000 | CSharpDynamic.HotExecute | 0.059 | 0.059 | 0.004 | 0.002 | 6.3% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_Remove_10000 | IL.HotExecute | 0.722 | 0.640 | 0.254 | 0.117 | 35.2% | 2,185,032 | 218.50 | 8/8/2 | OK |
| Stage4_Remove_10000 | VM.HotExecute | 1.929 | 1.885 | 0.246 | 0.113 | 12.7% | 1,204,880 | 120.49 | 12/8/2 | OK |
| Stage4_Remove_10000 | VM.ConstructAndExecute | 1.960 | 1.849 | 0.378 | 0.174 | 19.3% | 1,208,864 | 120.89 | 16/12/4 | OK |
| Stage4_Remove_10000 | Interpreter.HotExecute | 6.612 | 6.557 | 0.274 | 0.126 | 4.2% | 11,805,304 | 1180.53 | 66/16/2 | OK |
| Stage4_Dictionary_10000 | CSharp.HotExecute | 0.078 | 0.077 | 0.003 | 0.001 | 3.8% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | CSharpDynamic.HotExecute | 0.078 | 0.077 | 0.003 | 0.001 | 3.6% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | IL.HotExecute | 0.287 | 0.276 | 0.032 | 0.015 | 11.1% | 482,816 | 48.28 | 3/0/0 | OK |
| Stage4_Dictionary_10000 | VM.HotExecute | 0.747 | 0.737 | 0.084 | 0.039 | 11.3% | 760 | 0.08 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | VM.ConstructAndExecute | 0.743 | 0.742 | 0.017 | 0.008 | 2.3% | 4,744 | 0.47 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | Interpreter.HotExecute | 2.579 | 2.555 | 0.136 | 0.063 | 5.3% | 4,423,160 | 442.32 | 27/2/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| Stage4_List_1000 | Frontend.ParseAST | 0.040 | 0.039 | 0.004 | 38,920 | OK |
| Stage4_List_1000 | VM.CompileBytecode | 0.036 | 0.035 | 0.003 | 31,808 | OK |
| Stage4_List_1000 | IL.CompileIL | 0.282 | 0.222 | 0.222 | 118,816 | OK |
| Stage4_Object_1000 | Frontend.ParseAST | 0.098 | 0.078 | 0.135 | 59,912 | OK |
| Stage4_Object_1000 | VM.CompileBytecode | 0.094 | 0.093 | 0.003 | 52,848 | OK |
| Stage4_Object_1000 | IL.CompileIL | 0.458 | 0.415 | 0.144 | 221,816 | OK |
| Stage4_Filter_1000 | Frontend.ParseAST | 0.099 | 0.071 | 0.184 | 52,424 | OK |
| Stage4_Filter_1000 | VM.CompileBytecode | 0.083 | 0.081 | 0.007 | 57,168 | OK |
| Stage4_Filter_1000 | IL.CompileIL | 0.305 | 0.264 | 0.139 | 195,800 | OK |
| Stage4_List_5000 | Frontend.ParseAST | 0.043 | 0.043 | 0.001 | 38,920 | OK |
| Stage4_List_5000 | VM.CompileBytecode | 0.036 | 0.036 | 0.001 | 31,808 | OK |
| Stage4_List_5000 | IL.CompileIL | 0.224 | 0.191 | 0.125 | 118,816 | OK |
| Stage4_Object_5000 | Frontend.ParseAST | 0.082 | 0.076 | 0.037 | 59,872 | OK |
| Stage4_Object_5000 | VM.CompileBytecode | 0.065 | 0.064 | 0.003 | 52,808 | OK |
| Stage4_Object_5000 | IL.CompileIL | 0.398 | 0.332 | 0.194 | 221,648 | OK |
| Stage4_Filter_5000 | Frontend.ParseAST | 0.019 | 0.011 | 0.057 | 52,384 | OK |
| Stage4_Filter_5000 | VM.CompileBytecode | 0.016 | 0.016 | 0.000 | 56,912 | OK |
| Stage4_Filter_5000 | IL.CompileIL | 0.180 | 0.151 | 0.116 | 195,504 | OK |
| Stage4_List_10000 | Frontend.ParseAST | 0.011 | 0.007 | 0.025 | 38,880 | OK |
| Stage4_List_10000 | VM.CompileBytecode | 0.008 | 0.008 | 0.000 | 31,608 | OK |
| Stage4_List_10000 | IL.CompileIL | 0.145 | 0.125 | 0.133 | 118,656 | OK |
| Stage4_Object_10000 | Frontend.ParseAST | 0.015 | 0.015 | 0.001 | 59,880 | OK |
| Stage4_Object_10000 | VM.CompileBytecode | 0.046 | 0.016 | 0.204 | 52,504 | OK |
| Stage4_Object_10000 | IL.CompileIL | 0.228 | 0.207 | 0.083 | 221,520 | OK |
| Stage4_Filter_10000 | Frontend.ParseAST | 0.015 | 0.011 | 0.025 | 52,384 | OK |
| Stage4_Filter_10000 | VM.CompileBytecode | 0.015 | 0.015 | 0.000 | 56,912 | OK |
| Stage4_Filter_10000 | IL.CompileIL | 0.173 | 0.156 | 0.067 | 195,504 | OK |
| Stage4_List_20000 | Frontend.ParseAST | 0.008 | 0.007 | 0.001 | 38,880 | OK |
| Stage4_List_20000 | VM.CompileBytecode | 0.032 | 0.008 | 0.172 | 31,608 | OK |
| Stage4_List_20000 | IL.CompileIL | 0.148 | 0.129 | 0.094 | 118,656 | OK |
| Stage4_Object_20000 | Frontend.ParseAST | 0.014 | 0.014 | 0.000 | 59,568 | OK |
| Stage4_Object_20000 | VM.CompileBytecode | 0.026 | 0.015 | 0.069 | 52,312 | OK |
| Stage4_Object_20000 | IL.CompileIL | 0.225 | 0.200 | 0.120 | 221,520 | OK |
| Stage4_Filter_20000 | Frontend.ParseAST | 0.010 | 0.010 | 0.000 | 52,384 | OK |
| Stage4_Filter_20000 | VM.CompileBytecode | 0.021 | 0.015 | 0.039 | 56,912 | OK |
| Stage4_Filter_20000 | IL.CompileIL | 0.199 | 0.158 | 0.131 | 195,504 | OK |
| Stage4_AddDiscard_10000 | Frontend.ParseAST | 0.011 | 0.006 | 0.032 | 33,024 | OK |
| Stage4_AddDiscard_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 24,168 | OK |
| Stage4_AddDiscard_10000 | IL.CompileIL | 0.139 | 0.125 | 0.086 | 97,024 | OK |
| Stage4_AddConsume_10000 | Frontend.ParseAST | 0.007 | 0.006 | 0.002 | 32,688 | OK |
| Stage4_AddConsume_10000 | VM.CompileBytecode | 0.028 | 0.007 | 0.149 | 28,144 | OK |
| Stage4_AddConsume_10000 | IL.CompileIL | 0.152 | 0.132 | 0.044 | 106,880 | OK |
| Stage4_Index_10000 | Frontend.ParseAST | 0.008 | 0.007 | 0.001 | 38,112 | OK |
| Stage4_Index_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 30,072 | OK |
| Stage4_Index_10000 | IL.CompileIL | 0.146 | 0.132 | 0.035 | 109,208 | OK |
| Stage4_Enumerate_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.002 | 36,800 | OK |
| Stage4_Enumerate_10000 | VM.CompileBytecode | 0.007 | 0.006 | 0.001 | 27,128 | OK |
| Stage4_Enumerate_10000 | IL.CompileIL | 0.134 | 0.125 | 0.030 | 102,912 | OK |
| Stage4_Remove_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,272 | OK |
| Stage4_Remove_10000 | VM.CompileBytecode | 0.014 | 0.007 | 0.048 | 30,048 | OK |
| Stage4_Remove_10000 | IL.CompileIL | 0.162 | 0.129 | 0.196 | 110,992 | OK |
| Stage4_Dictionary_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 33,536 | OK |
| Stage4_Dictionary_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 25,792 | OK |
| Stage4_Dictionary_10000 | IL.CompileIL | 0.143 | 0.119 | 0.161 | 96,656 | OK |
