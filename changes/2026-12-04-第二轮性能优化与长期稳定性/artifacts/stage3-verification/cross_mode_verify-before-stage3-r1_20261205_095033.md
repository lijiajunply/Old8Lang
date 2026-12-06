# Old8Lang 三端与 C# 性能基线报告（verify-before-stage3-r1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:50:13.2721910Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.062 | 0.063 | 0.054 | 0.025 | 87.1% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.763 | 6.476 | 0.714 | 0.329 | 10.6% | 4,008,976 | 80.18 | 24/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 10.040 | 9.835 | 1.370 | 0.631 | 13.6% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.849 | 9.679 | 0.926 | 0.427 | 9.4% | 5,456 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 51.958 | 49.932 | 7.389 | 3.405 | 14.2% | 111,624,392 | 2232.49 | 681/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.051 | 0.054 | 0.060 | 0.028 | 117.6% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 4.975 | 4.832 | 0.535 | 0.247 | 10.8% | 7,603,752 | 152.08 | 46/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.262 | 13.116 | 1.365 | 0.629 | 10.3% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.155 | 12.885 | 1.305 | 0.601 | 9.9% | 5,000 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 57.820 | 55.740 | 6.508 | 2.999 | 11.3% | 158,027,400 | 3160.55 | 964/1/1 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.174 | 0.101 | 0.361 | 0.167 | 207.8% | 880,000 | 88.00 | 5/3/1 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 4.147 | 3.380 | 2.395 | 1.104 | 57.8% | 5,444,968 | 544.50 | 38/17/3 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.000 | 2.800 | 0.583 | 0.268 | 19.4% | 1,440,736 | 144.07 | 8/1/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.832 | 2.775 | 0.227 | 0.105 | 8.0% | 1,445,000 | 144.50 | 8/0/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.103 | 44.634 | 6.828 | 3.146 | 15.5% | 62,662,752 | 6266.28 | 410/117/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.076 | 0.051 | 0.051 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.059 | 0.052 | 0.015 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.463 | 1.215 | 0.532 | 207,432 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.046 | 0.035 | 0.024 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.045 | 0.044 | 0.004 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.248 | 0.204 | 0.153 | 122,464 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.025 | 0.024 | 0.004 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.042 | 0.038 | 0.029 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.193 | 0.186 | 0.025 | 112,872 | OK |
