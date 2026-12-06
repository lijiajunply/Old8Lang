# Old8Lang 三端与 C# 性能基线报告（verify-stage3-only-r2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T01:57:22.0941940Z`
- Git Commit: `(clean)`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | CSharp.HotExecute | 0.054 | 0.055 | 0.043 | 0.020 | 80.7% | 112 | 0.00 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | IL.HotExecute | 4.272 | 4.256 | 0.088 | 0.041 | 2.1% | 8,680 | 0.17 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.HotExecute | 9.087 | 9.014 | 0.561 | 0.258 | 6.2% | 296 | 0.01 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | VM.ConstructAndExecute | 9.181 | 9.052 | 1.163 | 0.536 | 12.7% | 5,448 | 0.11 | 0/0/0 | OK |
| ClosureCall_8Captures_50k | Interpreter.HotExecute | 50.966 | 50.707 | 1.209 | 0.557 | 2.4% | 111,624,392 | 2232.49 | 680/0/0 | OK |
| ClosureCapturedDelegate_50k | CSharp.HotExecute | 0.047 | 0.048 | 0.056 | 0.026 | 118.9% | 88 | 0.00 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | IL.HotExecute | 1.092 | 1.081 | 0.101 | 0.046 | 9.2% | 4,802,824 | 96.06 | 29/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.HotExecute | 12.822 | 12.721 | 0.666 | 0.307 | 5.2% | 736 | 0.01 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | VM.ConstructAndExecute | 12.649 | 12.815 | 0.587 | 0.270 | 4.6% | 4,992 | 0.10 | 0/0/0 | OK |
| ClosureCapturedDelegate_50k | Interpreter.HotExecute | 56.643 | 56.261 | 1.559 | 0.718 | 2.8% | 158,027,400 | 3160.55 | 964/1/0 | OK |
| ClosureCreateAndCall_10k | CSharp.HotExecute | 0.263 | 0.092 | 0.792 | 0.365 | 300.9% | 880,000 | 88.00 | 9/7/3 | OK |
| ClosureCreateAndCall_10k | IL.HotExecute | 2.001 | 1.686 | 1.254 | 0.578 | 62.7% | 1,922,576 | 192.26 | 13/4/1 | OK |
| ClosureCreateAndCall_10k | VM.HotExecute | 2.776 | 2.698 | 0.388 | 0.179 | 14.0% | 1,440,736 | 144.07 | 9/2/0 | OK |
| ClosureCreateAndCall_10k | VM.ConstructAndExecute | 2.751 | 2.722 | 0.181 | 0.083 | 6.6% | 1,444,992 | 144.50 | 9/5/1 | OK |
| ClosureCreateAndCall_10k | Interpreter.HotExecute | 40.188 | 38.709 | 4.730 | 2.179 | 11.8% | 62,662,752 | 6266.28 | 406/113/36 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ClosureCall_8Captures_50k | Frontend.ParseAST | 0.046 | 0.045 | 0.002 | 40,760 | OK |
| ClosureCall_8Captures_50k | VM.CompileBytecode | 0.039 | 0.038 | 0.002 | 37,040 | OK |
| ClosureCall_8Captures_50k | IL.CompileIL | 0.960 | 0.884 | 0.246 | 208,712 | OK |
| ClosureCapturedDelegate_50k | Frontend.ParseAST | 0.032 | 0.032 | 0.004 | 39,000 | OK |
| ClosureCapturedDelegate_50k | VM.CompileBytecode | 0.040 | 0.041 | 0.000 | 44,032 | OK |
| ClosureCapturedDelegate_50k | IL.CompileIL | 0.209 | 0.193 | 0.088 | 124,264 | OK |
| ClosureCreateAndCall_10k | Frontend.ParseAST | 0.039 | 0.036 | 0.023 | 38,944 | OK |
| ClosureCreateAndCall_10k | VM.CompileBytecode | 0.039 | 0.039 | 0.001 | 40,368 | OK |
| ClosureCreateAndCall_10k | IL.CompileIL | 0.206 | 0.195 | 0.079 | 113,512 | OK |
