# Old8Lang 三端与 C# 性能基线报告（verify-before-stage3-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:51:49.6123310Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.059 | 0.061 | 0.046 | 0.021 | 77.4% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.268 | 6.045 | 0.722 | 0.333 | 11.5% | 4,008,976 | 80.18 | 25/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.366 | 9.289 | 0.632 | 0.291 | 6.8% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.314 | 9.115 | 0.802 | 0.369 | 8.6% | 5,456 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 48.214 | 47.143 | 2.605 | 1.200 | 5.4% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.053 | 0.054 | 0.064 | 0.030 | 120.2% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 5.304 | 5.145 | 0.525 | 0.242 | 9.9% | 7,603,752 | 152.08 | 46/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.756 | 13.438 | 1.459 | 0.672 | 10.6% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.836 | 13.430 | 1.719 | 0.792 | 12.4% | 5,000 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 65.076 | 59.626 | 25.781 | 11.879 | 39.6% | 158,027,400 | 3160.55 | 964/2/1 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.294 | 0.122 | 0.593 | 0.273 | 201.4% | 880,000 | 88.00 | 7/2/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.889 | 3.449 | 1.335 | 0.615 | 34.3% | 5,444,968 | 544.50 | 36/19/3 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.004 | 2.872 | 0.570 | 0.263 | 19.0% | 1,440,736 | 144.07 | 10/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.885 | 2.805 | 0.259 | 0.119 | 9.0% | 1,445,000 | 144.50 | 8/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 45.402 | 45.249 | 6.061 | 2.793 | 13.3% | 62,662,752 | 6266.28 | 409/120/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.045 | 0.003 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.039 | 0.038 | 0.003 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.016 | 0.957 | 0.143 | 207,432 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.032 | 0.032 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.055 | 0.042 | 0.083 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.234 | 0.206 | 0.109 | 122,464 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.044 | 0.037 | 0.022 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.051 | 0.039 | 0.041 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.212 | 0.203 | 0.027 | 112,872 | OK |
