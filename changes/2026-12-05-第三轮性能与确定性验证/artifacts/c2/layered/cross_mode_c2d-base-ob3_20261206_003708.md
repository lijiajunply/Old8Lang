# Old8Lang 三端与 C# 性能基线报告（c2d-base-ob3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:37:05.8666850Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `?? .tmp-profile-harness/`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.034 | 0.026 | 0.030 | 0.030 | 88.8% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.098 | 0.094 | 0.019 | 0.018 | 19.0% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 3.363 | 3.349 | 0.127 | 0.126 | 3.8% | 3,920 | 0.20 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 3.393 | 3.396 | 0.142 | 0.141 | 4.2% | 8,024 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 43.864 | 32.709 | 25.807 | 25.604 | 58.8% | 110,266,344 | 5513.32 | 146/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.045 | 0.046 | 0.006 | 0.006 | 13.9% | 240,040 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.116 | 0.091 | 0.084 | 0.084 | 72.5% | 242,616 | 24.26 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.491 | 3.430 | 0.165 | 0.164 | 4.7% | 1,444,712 | 144.47 | 1/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.520 | 3.447 | 0.172 | 0.171 | 4.9% | 1,449,064 | 144.91 | 3/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.444 | 36.569 | 0.633 | 0.628 | 1.7% | 115,943,664 | 11594.37 | 152/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.035 | 0.037 | 0.006 | 0.006 | 16.2% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.166 | 0.166 | 0.005 | 0.005 | 3.0% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.973 | 2.975 | 0.104 | 0.103 | 3.5% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 3.064 | 3.057 | 0.189 | 0.187 | 6.2% | 8,816 | 0.88 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 28.056 | 27.852 | 0.681 | 0.675 | 2.4% | 73,191,376 | 7319.14 | 96/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.038 | 0.039 | 0.002 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.031 | 0.030 | 0.001 | 28,776 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.291 | 0.288 | 0.008 | 130,152 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.048 | 0.046 | 0.003 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.036 | 0.035 | 0.002 | 36,752 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.293 | 0.293 | 0.005 | 162,576 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.082 | 0.082 | 0.004 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.055 | 0.055 | 0.002 | 58,400 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.430 | 0.359 | 0.232 | 239,312 | OK |
