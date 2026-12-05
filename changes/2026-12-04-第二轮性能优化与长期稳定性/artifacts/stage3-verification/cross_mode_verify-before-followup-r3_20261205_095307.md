# Old8Lang 三端与 C# 性能基线报告（verify-before-followup-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:52:49.0833210Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.063 | 0.061 | 0.059 | 0.027 | 94.2% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.393 | 4.281 | 0.485 | 0.224 | 11.0% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.569 | 9.536 | 0.656 | 0.302 | 6.9% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.643 | 9.462 | 0.713 | 0.328 | 7.4% | 5,456 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 54.543 | 52.475 | 6.857 | 3.159 | 12.6% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.052 | 0.053 | 0.065 | 0.030 | 123.5% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 1.156 | 1.131 | 0.125 | 0.058 | 10.8% | 4,802,824 | 96.06 | 29/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 13.679 | 13.433 | 1.509 | 0.695 | 11.0% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 13.518 | 13.457 | 0.976 | 0.450 | 7.2% | 5,000 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 62.115 | 59.613 | 10.335 | 4.762 | 16.6% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.121 | 0.102 | 0.073 | 0.033 | 60.1% | 880,000 | 88.00 | 8/6/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.053 | 1.747 | 0.964 | 0.444 | 47.0% | 1,922,576 | 192.26 | 13/5/0 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.844 | 2.753 | 0.432 | 0.199 | 15.2% | 1,440,736 | 144.07 | 9/0/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.876 | 2.743 | 0.548 | 0.252 | 19.1% | 1,445,000 | 144.50 | 9/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 44.083 | 42.648 | 7.478 | 3.445 | 17.0% | 62,662,752 | 6266.28 | 406/114/38 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.048 | 0.047 | 0.004 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.040 | 0.039 | 0.003 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 1.163 | 1.065 | 0.333 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.041 | 0.032 | 0.060 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.041 | 0.040 | 0.002 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.230 | 0.206 | 0.094 | 124,264 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.038 | 0.036 | 0.012 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.040 | 0.040 | 0.002 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.228 | 0.204 | 0.090 | 113,512 | OK |
