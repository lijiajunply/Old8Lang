# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

尚未执行任何用例。§1 是阅读代码得到的现状，前置任务完成后需重新核对。

## 1. 现状核对

2026-12-23，提交 `335615e9` 加工作区中未提交的 VM 改动。

| 事实 | 位置 |
|---|---|
| 指令带行号，调试器按它设置断点 | `Old8Lang.VirtualMachine/VM/VirtualMachine.Tooling.cs` |
| 编译策略 `VmJitPolicy.Off` 已存在（未提交） | `Old8Lang.VirtualMachine/VM/Jit/VmJitPolicy.cs` |
| 优化时会合并指令，并沿用其中一条的行号 | `Old8Lang.VirtualMachine/Bytecode/Optimization/` |
| 转译器在语句前写入位置标记 | `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.cs` |
| IL 特化计划删除部分位置标记 | [IL 强类型特化设计](../2026-12-23-IL强类型特化达到原生性能/design.md) |

## 2. 待执行的用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | 复用第 3 批手工标注的脚本，三模式比较可执行行 | Integration | A1 |
| T02 | 同上，比较已执行的行 | Integration | A2 |
| T03 | 常量分支、单行多语句、多行表达式、`finally`、生成器、异步 | Integration | A2 |
| T04 | 有无覆盖率时的输出、错误、退出码 | Integration | A3 |
| T05 | 关闭时 IL 生成的代码与基线逐字节比较 | Backends | A4 |
| T06 | 关闭时两种模式的耗时与分配 | Benchmarks，标 `Performance` | A4 |
| T07 | VM 热点函数和内联调用中的行 | Backends | A5 |
| T08 | 先不开启再开启覆盖率，不会使用旧的编译结果 | Backends | A5 |
| T09 | 并行异步函数的计数 | Backends，标 `Performance` | A3 |

## 3. 命令

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Coverage"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Coverage"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

## 4. 实测记录

尚未执行。
