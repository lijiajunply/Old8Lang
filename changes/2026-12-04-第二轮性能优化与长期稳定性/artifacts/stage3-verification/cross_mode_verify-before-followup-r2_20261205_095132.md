# Old8Lang 三端与 C# 性能基线报告（verify-before-followup-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:51:12.5553770Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.070 | 0.067 | 0.055 | 0.025 | 78.3% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 3.963 | 3.703 | 0.702 | 0.323 | 17.7% | 8,680 | 0.17 | 1/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 11.140 | 10.891 | 1.734 | 0.799 | 15.6% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 11.295 | 10.982 | 1.645 | 0.758 | 14.6% | 5,456 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 61.935 | 57.581 | 10.581 | 4.875 | 17.1% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.055 | 0.055 | 0.078 | 0.036 | 140.5% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 1.317 | 1.151 | 0.592 | 0.273 | 45.0% | 4,802,824 | 96.06 | 31/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 14.571 | 13.815 | 3.392 | 1.563 | 23.3% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 14.511 | 13.793 | 2.956 | 1.362 | 20.4% | 5,000 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 64.594 | 59.117 | 16.070 | 7.405 | 24.9% | 158,027,400 | 3160.55 | 962/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.239 | 0.101 | 0.721 | 0.332 | 301.2% | 880,000 | 88.00 | 10/6/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.085 | 1.767 | 0.874 | 0.403 | 41.9% | 1,922,576 | 192.26 | 14/5/2 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.951 | 2.866 | 0.409 | 0.188 | 13.8% | 1,440,736 | 144.07 | 9/3/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.862 | 2.787 | 0.289 | 0.133 | 10.1% | 1,445,000 | 144.50 | 9/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 45.960 | 43.571 | 9.241 | 4.258 | 20.1% | 62,662,752 | 6266.28 | 405/113/36 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.050 | 0.049 | 0.004 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.043 | 0.041 | 0.007 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.305 | 1.203 | 0.349 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.064 | 0.034 | 0.110 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.055 | 0.044 | 0.026 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.271 | 0.228 | 0.089 | 124,264 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.038 | 0.037 | 0.004 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.046 | 0.039 | 0.030 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.215 | 0.192 | 0.095 | 113,512 | OK |
