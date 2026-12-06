# Old8Lang 三端与 C# 性能基线报告（c2d-curr-ob3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:37:02.6318680Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.Values.cs; ?? .tmp-profile-harness/; ?? Old8Lang.Compiler/ClosureDisplayClassFactory.cs; ?? Old8Lang.Compiler/ClosureInvoker.cs`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | CSharp.HotExecute | 0.030 | 0.027 | 0.012 | 0.012 | 41.8% | 64 | 0.00 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | IL.HotExecute | 0.100 | 0.093 | 0.017 | 0.017 | 16.8% | 2,616 | 0.13 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.847 | 3.705 | 1.578 | 1.565 | 32.5% | 3,920 | 0.20 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | VM.ConstructAndExecute | 4.974 | 3.665 | 1.679 | 1.666 | 33.8% | 8,088 | 0.40 | 0/0/0 | OK |
| ObjectFieldAndMethod_20k | Interpreter.HotExecute | 38.717 | 33.235 | 8.759 | 8.690 | 22.6% | 110,266,344 | 5513.32 | 146/0/0 | OK |
| ObjectCreateAndField_10k | CSharp.HotExecute | 0.044 | 0.042 | 0.005 | 0.005 | 11.9% | 240,000 | 24.00 | 0/0/0 | OK |
| ObjectCreateAndField_10k | IL.HotExecute | 0.088 | 0.084 | 0.007 | 0.007 | 8.3% | 242,576 | 24.26 | 0/0/0 | OK |
| ObjectCreateAndField_10k | VM.HotExecute | 3.286 | 3.196 | 0.149 | 0.148 | 4.5% | 1,444,672 | 144.47 | 2/0/0 | OK |
| ObjectCreateAndField_10k | VM.ConstructAndExecute | 3.205 | 3.159 | 0.118 | 0.118 | 3.7% | 1,449,088 | 144.91 | 2/0/0 | OK |
| ObjectCreateAndField_10k | Interpreter.HotExecute | 36.640 | 36.565 | 0.725 | 0.719 | 2.0% | 115,943,624 | 11594.36 | 153/0/0 | OK |
| PolymorphicDispatch_10k | CSharp.HotExecute | 0.034 | 0.032 | 0.006 | 0.006 | 17.3% | 48 | 0.00 | 0/0/0 | OK |
| PolymorphicDispatch_10k | IL.HotExecute | 0.170 | 0.168 | 0.010 | 0.010 | 5.8% | 2,624 | 0.26 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.HotExecute | 2.965 | 2.970 | 0.111 | 0.110 | 3.7% | 4,256 | 0.43 | 0/0/0 | OK |
| PolymorphicDispatch_10k | VM.ConstructAndExecute | 2.989 | 2.951 | 0.186 | 0.185 | 6.2% | 8,880 | 0.89 | 0/0/0 | OK |
| PolymorphicDispatch_10k | Interpreter.HotExecute | 27.216 | 27.030 | 1.434 | 1.423 | 5.3% | 73,191,376 | 7319.14 | 96/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| ObjectFieldAndMethod_20k | Frontend.ParseAST | 0.038 | 0.037 | 0.001 | 41,672 | OK |
| ObjectFieldAndMethod_20k | VM.CompileBytecode | 0.032 | 0.030 | 0.002 | 28,776 | OK |
| ObjectFieldAndMethod_20k | IL.CompileIL | 0.286 | 0.285 | 0.006 | 130,152 | OK |
| ObjectCreateAndField_10k | Frontend.ParseAST | 0.048 | 0.047 | 0.003 | 45,432 | OK |
| ObjectCreateAndField_10k | VM.CompileBytecode | 0.036 | 0.036 | 0.002 | 36,752 | OK |
| ObjectCreateAndField_10k | IL.CompileIL | 0.303 | 0.300 | 0.009 | 162,576 | OK |
| PolymorphicDispatch_10k | Frontend.ParseAST | 0.081 | 0.080 | 0.003 | 59,376 | OK |
| PolymorphicDispatch_10k | VM.CompileBytecode | 0.055 | 0.055 | 0.002 | 58,400 | OK |
| PolymorphicDispatch_10k | IL.CompileIL | 0.347 | 0.347 | 0.007 | 239,312 | OK |
