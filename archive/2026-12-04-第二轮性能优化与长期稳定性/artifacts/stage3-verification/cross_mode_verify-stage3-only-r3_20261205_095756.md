# Old8Lang 三端与 C# 性能基线报告（verify-stage3-only-r3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:57:39.1962670Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.058 | 0.058 | 0.051 | 0.023 | 88.1% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.397 | 4.387 | 0.115 | 0.053 | 2.6% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.103 | 8.974 | 0.621 | 0.286 | 6.8% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 8.959 | 8.989 | 0.462 | 0.213 | 5.2% | 5,448 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 50.776 | 50.328 | 1.698 | 0.783 | 3.3% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.048 | 0.048 | 0.060 | 0.028 | 124.3% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 1.083 | 1.076 | 0.090 | 0.042 | 8.3% | 4,802,824 | 96.06 | 29/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.932 | 12.892 | 0.738 | 0.340 | 5.7% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.408 | 12.298 | 0.529 | 0.244 | 4.3% | 4,992 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 56.450 | 56.438 | 1.227 | 0.566 | 2.2% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.114 | 0.094 | 0.084 | 0.039 | 73.8% | 880,000 | 88.00 | 10/8/4 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 1.930 | 1.693 | 0.752 | 0.347 | 39.0% | 1,922,576 | 192.26 | 12/3/0 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.673 | 2.645 | 0.110 | 0.051 | 4.1% | 1,440,736 | 144.07 | 8/2/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.663 | 2.639 | 0.117 | 0.054 | 4.4% | 1,444,992 | 144.50 | 8/4/0 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 40.324 | 38.013 | 4.653 | 2.144 | 11.5% | 62,662,752 | 6266.28 | 407/111/37 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.045 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.038 | 0.038 | 0.002 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.961 | 0.893 | 0.215 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.031 | 0.031 | 0.001 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.040 | 0.040 | 0.001 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.217 | 0.202 | 0.086 | 124,264 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.054 | 0.036 | 0.125 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.039 | 0.039 | 0.001 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.205 | 0.193 | 0.081 | 113,512 | OK |
