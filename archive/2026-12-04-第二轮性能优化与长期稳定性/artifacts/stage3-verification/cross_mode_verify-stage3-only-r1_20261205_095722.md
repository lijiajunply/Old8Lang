# Old8Lang 三端与 C# 性能基线报告（verify-stage3-only-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:57:04.5844520Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.063 | 0.061 | 0.060 | 0.027 | 95.3% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.835 | 4.704 | 0.867 | 0.400 | 17.9% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.576 | 9.396 | 1.351 | 0.623 | 14.1% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.298 | 9.279 | 0.508 | 0.234 | 5.5% | 5,448 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 51.747 | 50.541 | 4.718 | 2.174 | 9.1% | 111,624,392 | 2232.49 | 681/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.049 | 0.049 | 0.063 | 0.029 | 129.1% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 1.092 | 1.086 | 0.085 | 0.039 | 7.8% | 4,802,824 | 96.06 | 30/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.938 | 12.733 | 0.810 | 0.373 | 6.3% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.672 | 12.566 | 0.621 | 0.286 | 4.9% | 4,992 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 55.048 | 54.426 | 1.509 | 0.695 | 2.7% | 158,027,400 | 3160.55 | 963/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.130 | 0.117 | 0.074 | 0.034 | 57.0% | 880,000 | 88.00 | 6/2/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.979 | 1.683 | 0.859 | 0.396 | 43.4% | 1,922,576 | 192.26 | 18/8/4 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.699 | 2.695 | 0.126 | 0.058 | 4.7% | 1,440,736 | 144.07 | 9/5/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.657 | 2.619 | 0.127 | 0.059 | 4.8% | 1,444,992 | 144.50 | 7/2/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 41.177 | 41.284 | 5.412 | 2.494 | 13.1% | 62,662,752 | 6266.28 | 408/116/36 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.048 | 0.047 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.006 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.986 | 0.911 | 0.242 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.041 | 0.032 | 0.059 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.046 | 0.044 | 0.008 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.217 | 0.207 | 0.027 | 124,264 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.036 | 0.001 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.044 | 0.039 | 0.031 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.209 | 0.191 | 0.108 | 113,512 | OK |
