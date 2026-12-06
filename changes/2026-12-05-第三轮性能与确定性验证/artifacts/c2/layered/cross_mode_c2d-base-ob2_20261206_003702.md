# Old8Lang 三端与 C# 性能基线报告（c2d-base-ob2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:36:59.3215400Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `?? .tmp-profile-harness/`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.033 | 0.024 | 0.031 | 0.030 | 92.4% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.099 | 0.099 | 0.017 | 0.017 | 17.4% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 7.551 | 5.469 | 3.700 | 3.671 | 49.0% | 3,920 | 0.20 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 7.381 | 5.192 | 3.762 | 3.732 | 51.0% | 8,024 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 35.804 | 32.252 | 5.586 | 5.542 | 15.6% | 110,266,344 | 5513.32 | 145/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.047 | 0.047 | 0.005 | 0.005 | 10.8% | 240,040 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.115 | 0.090 | 0.081 | 0.081 | 70.8% | 242,616 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.442 | 3.414 | 0.128 | 0.127 | 3.7% | 1,444,712 | 144.47 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.448 | 3.414 | 0.174 | 0.173 | 5.0% | 1,449,064 | 144.91 | 2/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 37.436 | 36.971 | 0.877 | 0.870 | 2.3% | 115,943,664 | 11594.37 | 153/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.039 | 0.040 | 0.005 | 0.005 | 11.7% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.171 | 0.169 | 0.009 | 0.009 | 5.1% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.945 | 2.914 | 0.135 | 0.134 | 4.6% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.947 | 2.839 | 0.224 | 0.222 | 7.6% | 8,816 | 0.88 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.512 | 26.909 | 1.247 | 1.237 | 4.5% | 73,191,376 | 7319.14 | 96/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.042 | 0.041 | 0.002 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.031 | 0.030 | 0.002 | 28,776 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.285 | 0.282 | 0.008 | 130,152 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.052 | 0.050 | 0.004 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.036 | 0.035 | 0.002 | 36,752 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.299 | 0.297 | 0.008 | 162,576 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.101 | 0.085 | 0.058 | 59,416 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.057 | 0.056 | 0.002 | 58,440 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.368 | 0.365 | 0.008 | 239,352 | OK |
