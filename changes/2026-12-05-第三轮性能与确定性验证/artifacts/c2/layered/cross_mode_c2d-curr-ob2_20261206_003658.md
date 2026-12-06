# Old8Lang 三端与 C# 性能基线报告（c2d-curr-ob2）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:36:56.0855070Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.Values.cs; ?? .tmp-profile-harness/; ?? Old8Lang.Compiler/ClosureDisplayClassFactory.cs; ?? Old8Lang.Compiler/ClosureInvoker.cs`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.029 | 0.025 | 0.013 | 0.013 | 44.6% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.099 | 0.092 | 0.019 | 0.019 | 19.1% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.939 | 3.595 | 1.778 | 1.764 | 36.0% | 3,920 | 0.20 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.988 | 3.697 | 1.754 | 1.740 | 35.2% | 8,088 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 39.003 | 33.493 | 8.791 | 8.722 | 22.5% | 110,266,344 | 5513.32 | 146/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.045 | 0.043 | 0.006 | 0.006 | 13.0% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.087 | 0.085 | 0.007 | 0.007 | 8.1% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.433 | 3.383 | 0.178 | 0.177 | 5.2% | 1,444,672 | 144.47 | 3/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.357 | 3.319 | 0.083 | 0.082 | 2.5% | 1,449,088 | 144.91 | 1/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.175 | 35.557 | 1.206 | 1.196 | 3.3% | 115,943,624 | 11594.36 | 153/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.034 | 0.035 | 0.005 | 0.005 | 13.6% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.172 | 0.170 | 0.007 | 0.007 | 4.2% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.986 | 2.973 | 0.117 | 0.116 | 3.9% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.944 | 2.946 | 0.099 | 0.098 | 3.4% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 26.966 | 26.783 | 0.967 | 0.960 | 3.6% | 73,191,376 | 7319.14 | 95/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.038 | 0.038 | 0.002 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.031 | 0.030 | 0.002 | 28,776 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.283 | 0.282 | 0.006 | 130,152 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.048 | 0.046 | 0.003 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.035 | 0.034 | 0.002 | 36,752 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.287 | 0.287 | 0.007 | 162,576 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.082 | 0.081 | 0.004 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.055 | 0.055 | 0.002 | 58,400 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.358 | 0.358 | 0.009 | 239,312 | OK |
