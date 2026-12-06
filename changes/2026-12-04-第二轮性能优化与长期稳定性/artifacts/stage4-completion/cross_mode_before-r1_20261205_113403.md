# Old8Lang 三端与 C# 性能基线报告（before-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T03:33:20.7721440Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Stage4_List_1000 | CSharp.HotExecute | 0.013 | 0.011 | 0.015 | 0.007 | 110.1% | 8,464 | 8.46 | 0/0/0 | OK |
| Stage4_List_1000 | CSharpDynamic.HotExecute | 0.021 | 0.017 | 0.011 | 0.005 | 54.1% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_List_1000 | IL.HotExecute | 0.210 | 0.155 | 0.085 | 0.039 | 40.5% | 178,184 | 178.18 | 0/0/0 | OK |
| Stage4_List_1000 | VM.HotExecute | 0.298 | 0.284 | 0.046 | 0.021 | 15.3% | 17,104 | 17.10 | 0/0/0 | OK |
| Stage4_List_1000 | VM.ConstructAndExecute | 0.322 | 0.295 | 0.083 | 0.038 | 25.8% | 21,088 | 21.09 | 0/0/0 | OK |
| Stage4_List_1000 | Interpreter.HotExecute | 4.329 | 3.852 | 1.046 | 0.482 | 24.2% | 1,112,088 | 1112.09 | 8/0/0 | OK |
| Stage4_Object_1000 | CSharp.HotExecute | 0.027 | 0.018 | 0.062 | 0.029 | 235.2% | 32,096 | 32.10 | 0/0/0 | OK |
| Stage4_Object_1000 | CSharpDynamic.HotExecute | 0.024 | 0.015 | 0.053 | 0.025 | 223.1% | 40,640 | 40.64 | 0/0/0 | OK |
| Stage4_Object_1000 | IL.HotExecute | 0.640 | 0.358 | 0.441 | 0.203 | 69.0% | 899,216 | 899.22 | 7/0/0 | OK |
| Stage4_Object_1000 | VM.HotExecute | 1.055 | 1.072 | 0.573 | 0.264 | 54.3% | 165,688 | 165.69 | 0/0/0 | OK |
| Stage4_Object_1000 | VM.ConstructAndExecute | 1.080 | 1.105 | 0.545 | 0.251 | 50.5% | 170,160 | 170.16 | 2/0/0 | OK |
| Stage4_Object_1000 | Interpreter.HotExecute | 11.435 | 10.652 | 4.299 | 1.981 | 37.6% | 12,988,904 | 12988.90 | 79/37/0 | OK |
| Stage4_Filter_1000 | CSharp.HotExecute | 0.012 | 0.012 | 0.001 | 0.000 | 9.0% | 8,400 | 8.40 | 0/0/0 | OK |
| Stage4_Filter_1000 | CSharpDynamic.HotExecute | 0.015 | 0.014 | 0.003 | 0.001 | 21.0% | 57,040 | 57.04 | 0/0/0 | OK |
| Stage4_Filter_1000 | IL.HotExecute | 0.104 | 0.093 | 0.043 | 0.020 | 41.4% | 312,304 | 312.30 | 2/0/0 | OK |
| Stage4_Filter_1000 | VM.HotExecute | 0.161 | 0.159 | 0.005 | 0.002 | 3.0% | 25,512 | 25.51 | 0/0/0 | OK |
| Stage4_Filter_1000 | VM.ConstructAndExecute | 0.174 | 0.171 | 0.007 | 0.003 | 4.2% | 29,496 | 29.50 | 0/0/0 | OK |
| Stage4_Filter_1000 | Interpreter.HotExecute | 1.039 | 0.975 | 0.119 | 0.055 | 11.4% | 1,508,256 | 1508.26 | 10/0/0 | OK |
| Stage4_List_5000 | CSharp.HotExecute | 0.022 | 0.021 | 0.005 | 0.002 | 20.8% | 65,840 | 13.17 | 0/0/0 | OK |
| Stage4_List_5000 | CSharpDynamic.HotExecute | 0.045 | 0.034 | 0.054 | 0.025 | 121.7% | 251,360 | 50.27 | 2/0/0 | OK |
| Stage4_List_5000 | IL.HotExecute | 0.272 | 0.222 | 0.133 | 0.061 | 49.1% | 933,936 | 186.79 | 6/0/0 | OK |
| Stage4_List_5000 | VM.HotExecute | 0.581 | 0.572 | 0.033 | 0.015 | 5.7% | 153,520 | 30.70 | 0/0/0 | OK |
| Stage4_List_5000 | VM.ConstructAndExecute | 0.612 | 0.591 | 0.063 | 0.029 | 10.3% | 157,504 | 31.50 | 2/0/0 | OK |
| Stage4_List_5000 | Interpreter.HotExecute | 3.015 | 3.029 | 0.228 | 0.105 | 7.6% | 5,194,360 | 1038.87 | 32/0/0 | OK |
| Stage4_Object_5000 | CSharp.HotExecute | 0.027 | 0.021 | 0.034 | 0.016 | 125.6% | 160,056 | 32.01 | 0/0/0 | OK |
| Stage4_Object_5000 | CSharpDynamic.HotExecute | 0.045 | 0.029 | 0.072 | 0.033 | 158.1% | 251,360 | 50.27 | 3/0/0 | OK |
| Stage4_Object_5000 | IL.HotExecute | 1.610 | 1.618 | 0.694 | 0.320 | 43.1% | 4,533,936 | 906.79 | 27/0/0 | OK |
| Stage4_Object_5000 | VM.HotExecute | 2.457 | 2.240 | 0.660 | 0.304 | 26.9% | 856,280 | 171.26 | 6/0/0 | OK |
| Stage4_Object_5000 | VM.ConstructAndExecute | 3.154 | 2.365 | 2.818 | 1.298 | 89.4% | 860,752 | 172.15 | 5/0/0 | OK |
| Stage4_Object_5000 | Interpreter.HotExecute | 44.074 | 39.169 | 17.325 | 7.983 | 39.3% | 64,135,592 | 12827.12 | 436/120/45 | OK |
| Stage4_Filter_5000 | CSharp.HotExecute | 0.025 | 0.013 | 0.024 | 0.011 | 98.1% | 36,696 | 7.34 | 0/0/0 | OK |
| Stage4_Filter_5000 | CSharpDynamic.HotExecute | 0.173 | 0.076 | 0.353 | 0.163 | 203.7% | 324,376 | 64.88 | 1/0/0 | OK |
| Stage4_Filter_5000 | IL.HotExecute | 1.855 | 0.994 | 2.295 | 1.058 | 123.8% | 1,593,912 | 318.78 | 11/0/0 | OK |
| Stage4_Filter_5000 | VM.HotExecute | 4.154 | 2.128 | 6.953 | 3.204 | 167.4% | 210,168 | 42.03 | 2/0/0 | OK |
| Stage4_Filter_5000 | VM.ConstructAndExecute | 2.628 | 1.995 | 2.372 | 1.093 | 90.3% | 214,152 | 42.83 | 1/0/0 | OK |
| Stage4_Filter_5000 | Interpreter.HotExecute | 20.194 | 14.316 | 18.779 | 8.653 | 93.0% | 7,481,920 | 1496.38 | 46/0/0 | OK |
| Stage4_List_10000 | CSharp.HotExecute | 0.019 | 0.015 | 0.010 | 0.005 | 53.5% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_List_10000 | CSharpDynamic.HotExecute | 0.116 | 0.061 | 0.214 | 0.099 | 184.4% | 502,456 | 50.25 | 3/0/0 | OK |
| Stage4_List_10000 | IL.HotExecute | 0.800 | 0.490 | 0.619 | 0.285 | 77.4% | 1,865,032 | 186.50 | 9/0/0 | OK |
| Stage4_List_10000 | VM.HotExecute | 1.292 | 1.162 | 0.313 | 0.144 | 24.2% | 404,616 | 40.46 | 1/0/0 | OK |
| Stage4_List_10000 | VM.ConstructAndExecute | 1.427 | 1.214 | 0.424 | 0.195 | 29.7% | 408,600 | 40.86 | 7/5/5 | OK |
| Stage4_List_10000 | Interpreter.HotExecute | 7.803 | 7.559 | 1.191 | 0.549 | 15.3% | 10,365,392 | 1036.54 | 63/23/7 | OK |
| Stage4_Object_10000 | CSharp.HotExecute | 0.050 | 0.041 | 0.053 | 0.025 | 107.4% | 320,056 | 32.01 | 1/0/0 | OK |
| Stage4_Object_10000 | CSharpDynamic.HotExecute | 0.085 | 0.057 | 0.090 | 0.041 | 105.6% | 502,456 | 50.25 | 5/0/0 | OK |
| Stage4_Object_10000 | IL.HotExecute | 3.431 | 3.134 | 1.488 | 0.686 | 43.4% | 9,065,032 | 906.50 | 52/0/0 | OK |
| Stage4_Object_10000 | VM.HotExecute | 4.764 | 4.369 | 1.104 | 0.509 | 23.2% | 1,707,376 | 170.74 | 10/0/0 | OK |
| Stage4_Object_10000 | VM.ConstructAndExecute | 5.093 | 4.587 | 1.639 | 0.755 | 32.2% | 1,711,848 | 171.18 | 13/0/0 | OK |
| Stage4_Object_10000 | Interpreter.HotExecute | 81.223 | 78.942 | 15.534 | 7.157 | 19.1% | 128,246,688 | 12824.67 | 853/249/89 | OK |
| Stage4_Filter_10000 | CSharp.HotExecute | 0.017 | 0.017 | 0.005 | 0.002 | 26.8% | 73,104 | 7.31 | 0/0/0 | OK |
| Stage4_Filter_10000 | CSharpDynamic.HotExecute | 0.094 | 0.077 | 0.076 | 0.035 | 81.2% | 648,272 | 64.83 | 2/0/0 | OK |
| Stage4_Filter_10000 | IL.HotExecute | 1.276 | 0.742 | 0.754 | 0.347 | 59.1% | 3,184,568 | 318.46 | 21/6/1 | OK |
| Stage4_Filter_10000 | VM.HotExecute | 1.699 | 1.623 | 0.326 | 0.150 | 19.2% | 534,064 | 53.41 | 2/1/1 | OK |
| Stage4_Filter_10000 | VM.ConstructAndExecute | 1.746 | 1.649 | 0.347 | 0.160 | 19.9% | 538,048 | 53.80 | 3/2/2 | OK |
| Stage4_Filter_10000 | Interpreter.HotExecute | 10.536 | 10.523 | 0.875 | 0.403 | 8.3% | 14,939,424 | 1493.94 | 90/27/14 | OK |
| Stage4_List_20000 | CSharp.HotExecute | 0.086 | 0.037 | 0.274 | 0.126 | 317.8% | 262,496 | 13.12 | 1/1/1 | OK |
| Stage4_List_20000 | CSharpDynamic.HotExecute | 1.344 | 1.426 | 1.131 | 0.521 | 84.1% | 1,004,624 | 50.23 | 30/30/14 | OK |
| Stage4_List_20000 | IL.HotExecute | 1.106 | 0.912 | 0.739 | 0.340 | 66.8% | 3,727,200 | 186.36 | 4/2/0 | OK |
| Stage4_List_20000 | VM.HotExecute | 3.536 | 2.512 | 1.578 | 0.727 | 44.6% | 906,784 | 45.34 | 18/18/3 | OK |
| Stage4_List_20000 | VM.ConstructAndExecute | 3.024 | 2.706 | 0.763 | 0.352 | 25.2% | 910,768 | 45.54 | 14/14/14 | OK |
| Stage4_List_20000 | Interpreter.HotExecute | 16.527 | 15.156 | 3.937 | 1.814 | 23.8% | 20,707,560 | 1035.38 | 103/3/1 | OK |
| Stage4_Object_20000 | CSharp.HotExecute | 0.098 | 0.085 | 0.051 | 0.023 | 51.5% | 640,056 | 32.00 | 3/0/0 | OK |
| Stage4_Object_20000 | CSharpDynamic.HotExecute | 0.142 | 0.122 | 0.079 | 0.036 | 55.7% | 1,004,624 | 50.23 | 3/0/0 | OK |
| Stage4_Object_20000 | IL.HotExecute | 6.313 | 6.138 | 0.909 | 0.419 | 14.4% | 18,127,200 | 906.36 | 113/6/3 | OK |
| Stage4_Object_20000 | VM.HotExecute | 9.530 | 8.663 | 1.813 | 0.835 | 19.0% | 3,409,544 | 170.48 | 21/18/3 | OK |
| Stage4_Object_20000 | VM.ConstructAndExecute | 9.680 | 9.012 | 1.187 | 0.547 | 12.3% | 3,414,016 | 170.70 | 21/18/3 | OK |
| Stage4_Object_20000 | Interpreter.HotExecute | 150.951 | 146.360 | 16.589 | 7.644 | 11.0% | 256,468,856 | 12823.44 | 1648/403/115 | OK |
| Stage4_Filter_20000 | CSharp.HotExecute | 0.030 | 0.030 | 0.003 | 0.002 | 11.1% | 145,896 | 7.29 | 0/0/0 | OK |
| Stage4_Filter_20000 | CSharpDynamic.HotExecute | 0.226 | 0.138 | 0.284 | 0.131 | 125.6% | 1,295,992 | 64.80 | 6/0/0 | OK |
| Stage4_Filter_20000 | IL.HotExecute | 2.871 | 2.844 | 1.343 | 0.619 | 46.8% | 6,365,528 | 318.28 | 44/18/7 | OK |
| Stage4_Filter_20000 | VM.HotExecute | 3.354 | 3.187 | 0.530 | 0.244 | 15.8% | 1,181,784 | 59.09 | 4/0/0 | OK |
| Stage4_Filter_20000 | VM.ConstructAndExecute | 3.702 | 3.249 | 0.749 | 0.345 | 20.2% | 1,185,768 | 59.29 | 16/10/10 | OK |
| Stage4_Filter_20000 | Interpreter.HotExecute | 20.708 | 20.802 | 0.742 | 0.342 | 3.6% | 29,853,536 | 1492.68 | 179/54/17 | OK |
| Stage4_AddDiscard_10000 | CSharp.HotExecute | 0.040 | 0.021 | 0.143 | 0.066 | 359.3% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | CSharpDynamic.HotExecute | 0.077 | 0.059 | 0.134 | 0.062 | 174.4% | 502,456 | 50.25 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | IL.HotExecute | 0.297 | 0.294 | 0.011 | 0.005 | 3.8% | 1,145,112 | 114.51 | 0/0/0 | OK |
| Stage4_AddDiscard_10000 | VM.HotExecute | 0.519 | 0.507 | 0.032 | 0.015 | 6.3% | 404,616 | 40.46 | 4/4/4 | OK |
| Stage4_AddDiscard_10000 | VM.ConstructAndExecute | 0.696 | 0.523 | 0.402 | 0.185 | 57.8% | 408,600 | 40.86 | 5/5/5 | OK |
| Stage4_AddDiscard_10000 | Interpreter.HotExecute | 4.456 | 4.336 | 0.854 | 0.393 | 19.2% | 5,965,280 | 596.53 | 46/14/1 | OK |
| Stage4_AddConsume_10000 | CSharp.HotExecute | 0.008 | 0.008 | 0.002 | 0.001 | 20.8% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_AddConsume_10000 | CSharpDynamic.HotExecute | 0.096 | 0.047 | 0.245 | 0.113 | 255.1% | 502,456 | 50.25 | 2/1/0 | OK |
| Stage4_AddConsume_10000 | IL.HotExecute | 0.635 | 0.360 | 0.649 | 0.299 | 102.2% | 1,625,032 | 162.50 | 9/1/0 | OK |
| Stage4_AddConsume_10000 | VM.HotExecute | 0.922 | 0.827 | 0.468 | 0.216 | 50.8% | 404,616 | 40.46 | 2/2/0 | OK |
| Stage4_AddConsume_10000 | VM.ConstructAndExecute | 0.932 | 0.851 | 0.302 | 0.139 | 32.4% | 408,600 | 40.86 | 12/10/10 | OK |
| Stage4_AddConsume_10000 | Interpreter.HotExecute | 6.358 | 5.887 | 1.263 | 0.582 | 19.9% | 7,085,216 | 708.52 | 43/10/0 | OK |
| Stage4_Index_10000 | CSharp.HotExecute | 0.023 | 0.013 | 0.070 | 0.032 | 297.9% | 131,400 | 13.14 | 1/0/0 | OK |
| Stage4_Index_10000 | CSharpDynamic.HotExecute | 0.079 | 0.056 | 0.121 | 0.056 | 152.5% | 502,456 | 50.25 | 2/0/0 | OK |
| Stage4_Index_10000 | IL.HotExecute | 0.772 | 0.448 | 0.601 | 0.277 | 77.9% | 1,865,032 | 186.50 | 12/0/0 | OK |
| Stage4_Index_10000 | VM.HotExecute | 1.122 | 1.116 | 0.026 | 0.012 | 2.3% | 404,616 | 40.46 | 0/0/0 | OK |
| Stage4_Index_10000 | VM.ConstructAndExecute | 1.257 | 1.140 | 0.344 | 0.158 | 27.4% | 408,600 | 40.86 | 7/5/5 | OK |
| Stage4_Index_10000 | Interpreter.HotExecute | 6.909 | 6.929 | 0.658 | 0.303 | 9.5% | 10,365,304 | 1036.53 | 62/23/6 | OK |
| Stage4_Enumerate_10000 | CSharp.HotExecute | 0.014 | 0.014 | 0.001 | 0.000 | 4.7% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Enumerate_10000 | CSharpDynamic.HotExecute | 0.103 | 0.052 | 0.201 | 0.092 | 195.1% | 502,456 | 50.25 | 3/0/0 | OK |
| Stage4_Enumerate_10000 | IL.HotExecute | 0.763 | 0.416 | 0.750 | 0.346 | 98.4% | 1,625,072 | 162.51 | 11/3/1 | OK |
| Stage4_Enumerate_10000 | VM.HotExecute | 1.383 | 1.267 | 0.450 | 0.207 | 32.5% | 404,656 | 40.47 | 3/3/2 | OK |
| Stage4_Enumerate_10000 | VM.ConstructAndExecute | 1.486 | 1.329 | 0.415 | 0.191 | 27.9% | 408,640 | 40.86 | 8/7/7 | OK |
| Stage4_Enumerate_10000 | Interpreter.HotExecute | 5.790 | 5.528 | 1.175 | 0.541 | 20.3% | 8,365,432 | 836.54 | 49/14/0 | OK |
| Stage4_Remove_10000 | CSharp.HotExecute | 0.018 | 0.018 | 0.001 | 0.000 | 3.8% | 131,400 | 13.14 | 0/0/0 | OK |
| Stage4_Remove_10000 | CSharpDynamic.HotExecute | 0.065 | 0.059 | 0.041 | 0.019 | 62.9% | 502,456 | 50.25 | 1/0/0 | OK |
| Stage4_Remove_10000 | IL.HotExecute | 0.749 | 0.639 | 0.268 | 0.123 | 35.7% | 2,185,032 | 218.50 | 12/10/2 | OK |
| Stage4_Remove_10000 | VM.HotExecute | 1.917 | 1.843 | 0.247 | 0.114 | 12.9% | 1,204,880 | 120.49 | 9/7/2 | OK |
| Stage4_Remove_10000 | VM.ConstructAndExecute | 1.933 | 1.845 | 0.299 | 0.138 | 15.5% | 1,208,864 | 120.89 | 13/11/3 | OK |
| Stage4_Remove_10000 | Interpreter.HotExecute | 6.491 | 6.415 | 0.321 | 0.148 | 4.9% | 11,805,304 | 1180.53 | 67/13/3 | OK |
| Stage4_Dictionary_10000 | CSharp.HotExecute | 0.077 | 0.075 | 0.004 | 0.002 | 5.0% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | CSharpDynamic.HotExecute | 0.076 | 0.074 | 0.003 | 0.002 | 4.5% | 240 | 0.02 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | IL.HotExecute | 0.273 | 0.261 | 0.042 | 0.019 | 15.4% | 482,816 | 48.28 | 3/1/0 | OK |
| Stage4_Dictionary_10000 | VM.HotExecute | 0.745 | 0.741 | 0.015 | 0.007 | 2.0% | 760 | 0.08 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | VM.ConstructAndExecute | 0.759 | 0.755 | 0.016 | 0.008 | 2.1% | 4,744 | 0.47 | 0/0/0 | OK |
| Stage4_Dictionary_10000 | Interpreter.HotExecute | 2.631 | 2.625 | 0.134 | 0.062 | 5.1% | 4,423,160 | 442.32 | 27/1/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| Stage4_List_1000 | Frontend.ParseAST | 0.043 | 0.041 | 0.004 | 38,920 | OK |
| Stage4_List_1000 | VM.CompileBytecode | 0.039 | 0.038 | 0.002 | 31,808 | OK |
| Stage4_List_1000 | IL.CompileIL | 0.293 | 0.231 | 0.243 | 118,816 | OK |
| Stage4_Object_1000 | Frontend.ParseAST | 0.086 | 0.080 | 0.037 | 59,912 | OK |
| Stage4_Object_1000 | VM.CompileBytecode | 0.094 | 0.090 | 0.013 | 52,848 | OK |
| Stage4_Object_1000 | IL.CompileIL | 0.588 | 0.506 | 0.208 | 221,816 | OK |
| Stage4_Filter_1000 | Frontend.ParseAST | 0.074 | 0.072 | 0.007 | 52,424 | OK |
| Stage4_Filter_1000 | VM.CompileBytecode | 0.086 | 0.080 | 0.038 | 57,168 | OK |
| Stage4_Filter_1000 | IL.CompileIL | 0.315 | 0.260 | 0.164 | 195,800 | OK |
| Stage4_List_5000 | Frontend.ParseAST | 0.044 | 0.042 | 0.008 | 38,920 | OK |
| Stage4_List_5000 | VM.CompileBytecode | 0.038 | 0.036 | 0.007 | 31,808 | OK |
| Stage4_List_5000 | IL.CompileIL | 0.211 | 0.191 | 0.099 | 118,816 | OK |
| Stage4_Object_5000 | Frontend.ParseAST | 0.080 | 0.079 | 0.004 | 59,872 | OK |
| Stage4_Object_5000 | VM.CompileBytecode | 0.074 | 0.066 | 0.043 | 52,808 | OK |
| Stage4_Object_5000 | IL.CompileIL | 0.434 | 0.358 | 0.247 | 221,648 | OK |
| Stage4_Filter_5000 | Frontend.ParseAST | 0.023 | 0.011 | 0.055 | 52,384 | OK |
| Stage4_Filter_5000 | VM.CompileBytecode | 0.040 | 0.018 | 0.069 | 56,912 | OK |
| Stage4_Filter_5000 | IL.CompileIL | 0.993 | 0.450 | 1.395 | 195,504 | OK |
| Stage4_List_10000 | Frontend.ParseAST | 0.019 | 0.019 | 0.000 | 38,880 | OK |
| Stage4_List_10000 | VM.CompileBytecode | 0.023 | 0.020 | 0.012 | 31,608 | OK |
| Stage4_List_10000 | IL.CompileIL | 0.509 | 0.501 | 0.327 | 118,656 | OK |
| Stage4_Object_10000 | Frontend.ParseAST | 0.038 | 0.015 | 0.138 | 59,880 | OK |
| Stage4_Object_10000 | VM.CompileBytecode | 0.015 | 0.015 | 0.000 | 52,504 | OK |
| Stage4_Object_10000 | IL.CompileIL | 0.497 | 0.350 | 0.421 | 221,520 | OK |
| Stage4_Filter_10000 | Frontend.ParseAST | 0.011 | 0.011 | 0.000 | 52,384 | OK |
| Stage4_Filter_10000 | VM.CompileBytecode | 0.016 | 0.016 | 0.000 | 56,912 | OK |
| Stage4_Filter_10000 | IL.CompileIL | 0.194 | 0.160 | 0.164 | 195,504 | OK |
| Stage4_List_20000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 38,880 | OK |
| Stage4_List_20000 | VM.CompileBytecode | 0.008 | 0.007 | 0.004 | 31,608 | OK |
| Stage4_List_20000 | IL.CompileIL | 0.130 | 0.127 | 0.013 | 118,656 | OK |
| Stage4_Object_20000 | Frontend.ParseAST | 0.042 | 0.013 | 0.204 | 59,568 | OK |
| Stage4_Object_20000 | VM.CompileBytecode | 0.015 | 0.014 | 0.002 | 52,312 | OK |
| Stage4_Object_20000 | IL.CompileIL | 0.231 | 0.207 | 0.081 | 221,520 | OK |
| Stage4_Filter_20000 | Frontend.ParseAST | 0.011 | 0.011 | 0.000 | 52,384 | OK |
| Stage4_Filter_20000 | VM.CompileBytecode | 0.021 | 0.016 | 0.034 | 56,912 | OK |
| Stage4_Filter_20000 | IL.CompileIL | 0.169 | 0.149 | 0.095 | 195,504 | OK |
| Stage4_AddDiscard_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 33,024 | OK |
| Stage4_AddDiscard_10000 | VM.CompileBytecode | 0.011 | 0.006 | 0.036 | 24,168 | OK |
| Stage4_AddDiscard_10000 | IL.CompileIL | 0.137 | 0.120 | 0.075 | 97,024 | OK |
| Stage4_AddConsume_10000 | Frontend.ParseAST | 0.006 | 0.006 | 0.000 | 32,688 | OK |
| Stage4_AddConsume_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.000 | 28,144 | OK |
| Stage4_AddConsume_10000 | IL.CompileIL | 0.171 | 0.122 | 0.323 | 106,880 | OK |
| Stage4_Index_10000 | Frontend.ParseAST | 0.074 | 0.007 | 0.474 | 38,112 | OK |
| Stage4_Index_10000 | VM.CompileBytecode | 0.008 | 0.007 | 0.001 | 30,072 | OK |
| Stage4_Index_10000 | IL.CompileIL | 0.138 | 0.124 | 0.063 | 109,208 | OK |
| Stage4_Enumerate_10000 | Frontend.ParseAST | 0.007 | 0.007 | 0.000 | 36,800 | OK |
| Stage4_Enumerate_10000 | VM.CompileBytecode | 0.011 | 0.007 | 0.029 | 27,128 | OK |
| Stage4_Enumerate_10000 | IL.CompileIL | 0.154 | 0.126 | 0.108 | 102,912 | OK |
| Stage4_Remove_10000 | Frontend.ParseAST | 0.020 | 0.007 | 0.085 | 38,272 | OK |
| Stage4_Remove_10000 | VM.CompileBytecode | 0.007 | 0.007 | 0.000 | 30,048 | OK |
| Stage4_Remove_10000 | IL.CompileIL | 0.180 | 0.130 | 0.349 | 110,992 | OK |
| Stage4_Dictionary_10000 | Frontend.ParseAST | 0.024 | 0.006 | 0.125 | 33,536 | OK |
| Stage4_Dictionary_10000 | VM.CompileBytecode | 0.006 | 0.006 | 0.001 | 25,792 | OK |
| Stage4_Dictionary_10000 | IL.CompileIL | 0.133 | 0.122 | 0.075 | 96,656 | OK |
