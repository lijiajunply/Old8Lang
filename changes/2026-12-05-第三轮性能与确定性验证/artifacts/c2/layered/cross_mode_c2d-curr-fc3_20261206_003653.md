# Old8Lang 三端与 C# 性能基线报告（c2d-curr-fc3）

## 环境信息
- 生成时间 (UTC): `2026-12-05T16:36:51.7987950Z`
- Git Commit: `3b941dc662a9a970859d06f13c63a0d359482c7e`
- 工作区状态: `M Old8Lang.Compiler/CompiledDelegateRegistry.cs;  M Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs;  M Old8Lang.Compiler/Visitors/CompilerVisitor.Values.cs; ?? .tmp-profile-harness/; ?? Old8Lang.Compiler/ClosureDisplayClassFactory.cs; ?? Old8Lang.Compiler/ClosureInvoker.cs`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`5`, Iterations=`11`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| FunctionCall_8Args_30k | CSharp.HotExecute | 0.042 | 0.031 | 0.030 | 0.030 | 72.0% | 40 | 0.00 | 0/0/0 | OK |
| FunctionCall_8Args_30k | IL.HotExecute | 0.176 | 0.163 | 0.025 | 0.025 | 14.3% | 2,616 | 0.09 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.HotExecute | 6.159 | 6.062 | 0.229 | 0.227 | 3.7% | 1,032 | 0.03 | 0/0/0 | OK |
| FunctionCall_8Args_30k | VM.ConstructAndExecute | 6.248 | 6.220 | 0.349 | 0.347 | 5.6% | 4,960 | 0.17 | 0/0/0 | OK |
| FunctionCall_8Args_30k | Interpreter.HotExecute | 44.673 | 44.753 | 0.557 | 0.553 | 1.2% | 84,022,936 | 2800.76 | 111/0/0 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| FunctionCall_8Args_30k | Frontend.ParseAST | 0.039 | 0.039 | 0.001 | 40,232 | OK |
| FunctionCall_8Args_30k | VM.CompileBytecode | 0.044 | 0.043 | 0.002 | 38,800 | OK |
| FunctionCall_8Args_30k | IL.CompileIL | 0.221 | 0.220 | 0.005 | 120,384 | OK |
