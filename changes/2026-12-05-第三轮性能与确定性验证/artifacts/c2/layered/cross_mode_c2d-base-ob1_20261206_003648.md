# Old8Lang 三端与 C# 性能基线报告（c2d-base-ob1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:36:45.1562060Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `?? .tmp-profile-harness/`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.038 | 0.026 | 0.036 | 0.036 | 95.1% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.097 | 0.092 | 0.021 | 0.021 | 21.4% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.326 | 3.291 | 0.133 | 0.132 | 4.0% | 3,920 | 0.20 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.347 | 3.315 | 0.176 | 0.174 | 5.2% | 8,024 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 42.403 | 31.363 | 25.487 | 25.286 | 60.1% | 110,266,344 | 5513.32 | 146/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.045 | 0.043 | 0.005 | 0.005 | 10.9% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.107 | 0.092 | 0.052 | 0.051 | 48.3% | 242,576 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.648 | 3.633 | 0.165 | 0.164 | 4.5% | 1,444,672 | 144.47 | 2/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.686 | 3.709 | 0.160 | 0.159 | 4.4% | 1,449,024 | 144.90 | 2/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.493 | 36.377 | 0.361 | 0.358 | 1.0% | 115,943,624 | 11594.36 | 152/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.033 | 0.033 | 0.005 | 0.005 | 14.8% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.172 | 0.170 | 0.010 | 0.010 | 6.1% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 3.062 | 3.034 | 0.129 | 0.128 | 4.2% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.035 | 3.037 | 0.191 | 0.189 | 6.3% | 8,816 | 0.88 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.903 | 27.435 | 1.200 | 1.190 | 4.3% | 73,191,376 | 7319.14 | 96/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.038 | 0.037 | 0.001 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.031 | 0.031 | 0.002 | 28,776 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.280 | 0.280 | 0.008 | 130,152 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.048 | 0.046 | 0.003 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.036 | 0.035 | 0.002 | 36,752 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.294 | 0.294 | 0.005 | 162,576 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.082 | 0.082 | 0.003 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.055 | 0.055 | 0.002 | 58,400 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.350 | 0.351 | 0.007 | 239,312 | OK |
