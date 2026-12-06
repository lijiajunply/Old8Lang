# Old8Lang 三端与 C# 性能基线报告（c2d-curr-ob1）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:36:41.8657220Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.Values.cs; ?? .tmp-profile-harness/; ?? Old8Lang.Compiler/ClosureDisplayClassFactory.cs; ?? Old8Lang.Compiler/ClosureInvoker.cs`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.033 | 0.022 | 0.033 | 0.032 | 97.7% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.104 | 0.094 | 0.026 | 0.026 | 25.0% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 6.485 | 3.708 | 4.270 | 4.236 | 65.8% | 3,920 | 0.20 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 6.249 | 3.802 | 3.996 | 3.965 | 64.0% | 8,088 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 33.991 | 33.279 | 2.432 | 2.413 | 7.2% | 110,266,344 | 5513.32 | 146/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.045 | 0.046 | 0.005 | 0.005 | 11.5% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.087 | 0.087 | 0.005 | 0.004 | 5.2% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.383 | 3.393 | 0.126 | 0.125 | 3.7% | 1,444,672 | 144.47 | 2/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.374 | 3.308 | 0.169 | 0.167 | 5.0% | 1,449,088 | 144.91 | 2/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 37.018 | 37.188 | 0.529 | 0.525 | 1.4% | 115,943,624 | 11594.36 | 153/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.038 | 0.040 | 0.005 | 0.005 | 14.0% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.166 | 0.166 | 0.008 | 0.008 | 4.7% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.959 | 2.968 | 0.067 | 0.067 | 2.3% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.937 | 2.927 | 0.098 | 0.097 | 3.3% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.494 | 26.852 | 1.068 | 1.060 | 3.9% | 73,191,376 | 7319.14 | 96/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.038 | 0.038 | 0.002 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.031 | 0.030 | 0.002 | 28,776 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.279 | 0.278 | 0.006 | 130,152 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.048 | 0.046 | 0.003 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.036 | 0.036 | 0.002 | 36,752 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.288 | 0.285 | 0.008 | 162,576 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.082 | 0.081 | 0.004 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.055 | 0.054 | 0.001 | 58,400 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.358 | 0.357 | 0.009 | 239,312 | OK |
