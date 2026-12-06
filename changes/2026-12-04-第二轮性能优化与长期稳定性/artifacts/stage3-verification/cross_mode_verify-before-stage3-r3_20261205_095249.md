# Old8Lang 三端与 C# 性能基线报告（verify-before-stage3-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:52:28.7106550Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.070 | 0.062 | 0.078 | 0.036 | 111.9% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 7.241 | 6.592 | 2.714 | 1.251 | 37.5% | 4,012,264 | 80.25 | 24/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 10.071 | 9.499 | 2.010 | 0.926 | 20.0% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 10.768 | 9.479 | 6.074 | 2.799 | 56.4% | 5,456 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 61.575 | 52.130 | 19.999 | 9.215 | 32.5% | 111,624,392 | 2232.49 | 681/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.056 | 0.055 | 0.082 | 0.038 | 147.3% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 5.359 | 5.078 | 0.788 | 0.363 | 14.7% | 7,603,752 | 152.08 | 46/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 14.484 | 13.999 | 1.889 | 0.871 | 13.0% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 14.202 | 13.622 | 2.202 | 1.015 | 15.5% | 5,000 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 63.099 | 60.675 | 6.878 | 3.169 | 10.9% | 158,027,400 | 3160.55 | 964/0/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.473 | 0.100 | 1.125 | 0.518 | 238.1% | 880,000 | 88.00 | 7/3/0 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.811 | 3.304 | 1.622 | 0.747 | 42.5% | 5,444,968 | 544.50 | 36/15/3 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.909 | 2.735 | 0.711 | 0.327 | 24.4% | 1,440,736 | 144.07 | 10/3/1 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.865 | 2.779 | 0.440 | 0.203 | 15.4% | 1,445,000 | 144.50 | 8/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 42.582 | 41.893 | 6.078 | 2.801 | 14.3% | 62,662,752 | 6266.28 | 411/121/39 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.053 | 0.050 | 0.009 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.045 | 0.041 | 0.012 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.212 | 1.108 | 0.351 | 207,432 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.040 | 0.032 | 0.058 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.042 | 0.041 | 0.001 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.213 | 0.205 | 0.029 | 122,464 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.036 | 0.036 | 0.001 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.040 | 0.039 | 0.006 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.194 | 0.184 | 0.029 | 112,872 | OK |
