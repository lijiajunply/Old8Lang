# Old8Lang 三端与 C# 性能基线报告（verify-before-followup-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:50:33.7013950Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.071 | 0.062 | 0.078 | 0.036 | 109.5% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 3.992 | 3.298 | 2.315 | 1.067 | 58.0% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 10.438 | 9.512 | 3.485 | 1.606 | 33.4% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 10.745 | 9.701 | 3.859 | 1.778 | 35.9% | 5,456 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 62.202 | 54.005 | 32.055 | 14.770 | 51.5% | 111,624,392 | 2232.49 | 681/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.052 | 0.053 | 0.063 | 0.029 | 121.0% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 1.116 | 1.111 | 0.088 | 0.041 | 7.9% | 4,802,824 | 96.06 | 29/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.453 | 13.501 | 0.533 | 0.245 | 4.0% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.276 | 13.343 | 0.445 | 0.205 | 3.4% | 5,000 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 58.089 | 57.721 | 1.887 | 0.869 | 3.2% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.116 | 0.094 | 0.077 | 0.036 | 66.9% | 880,000 | 88.00 | 7/2/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.981 | 1.691 | 0.909 | 0.419 | 45.9% | 1,922,576 | 192.26 | 17/8/4 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.765 | 2.744 | 0.136 | 0.063 | 4.9% | 1,440,736 | 144.07 | 10/4/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.750 | 2.697 | 0.184 | 0.085 | 6.7% | 1,445,000 | 144.50 | 9/5/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 41.404 | 41.563 | 5.533 | 2.550 | 13.4% | 62,662,752 | 6266.28 | 404/112/36 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.048 | 0.048 | 0.001 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.040 | 0.040 | 0.002 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.632 | 1.415 | 0.725 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.039 | 0.032 | 0.054 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.042 | 0.041 | 0.002 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.223 | 0.206 | 0.101 | 124,264 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.038 | 0.036 | 0.008 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.047 | 0.040 | 0.039 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.265 | 0.224 | 0.171 | 113,512 | OK |
