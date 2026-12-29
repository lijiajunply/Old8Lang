# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

§1 是实现前的现状，实测结果见 [§4](#4-实测记录)。

## 1. 现状核对

2026-12-23，提交 `335615e9` 加工作区中未提交的 VM 改动。

| 事实 | 位置 |
|---|---|
| 指令带行号，调试器按它设置断点 | `Old8Lang.VirtualMachine/VM/VirtualMachine.Tooling.cs` |
| 编译策略 `VmJitPolicy.Off` 已存在（未提交） | `Old8Lang.VirtualMachine/VM/Jit/VmJitPolicy.cs` |
| 优化时会合并指令，并沿用其中一条的行号 | `Old8Lang.VirtualMachine/Bytecode/Optimization/` |
| 转译器在语句前写入位置标记 | `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.cs` |
| IL 特化计划删除部分位置标记 | [IL 强类型特化设计](../../archive/2026-12-23-IL强类型特化达到原生性能/design.md) |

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

2026-12-24，macOS arm64，Release。

| 用例 | 位置 | 结果 |
|---|---|---|
| T01、T02、T03 | Integration `CoverageCliTests`，同一份手工标注，三种模式 | 完全一致 |
| T04、T08 | 同上，失败脚本先不开启再开启 | 退出码一致，没有使用旧的编译结果 |
| T05、T07、T09 | Backends `CompiledCoverageTests` | 关闭时生成的 C# 相同；热点函数与 6 个并行异步函数的次数准确 |

### 大范围对照

| 内容 | 数量 | 结果 |
|---|---|---|
| 三模式的行与是否执行：仓库 `.old8` 脚本、随机抽取的一致性测试脚本 | 638 组 | 首次发现 1 处差异（VM 导入的扩展方法），修复后全部一致 |
| 开启前后的输出、错误、退出码 | 220 次 | 一致；仅 VM 匿名函数的随机名称不同 |

### 不开启时的性能（T06）

与上一提交的构建交替运行 9 次，脚本包含递归、对象、异常和集合：

| 模式 | 改动前中位数 / 最小值 | 改动后中位数 / 最小值 |
|---|---|---|
| VM | 916 / 901 毫秒 | 928 / 900 毫秒 |
| IL | 1581 / 1499 毫秒 | 1587 / 1518 毫秒 |

没有可测的变化。没有单独测量内存分配。没有在 Windows 和 Linux 上验证。

## 5. 合入 VM 与 IL 性能改动后

2026-12-29 按最终代码核对两条优化路径，并补回归用例：

| 对象 | 核对结果 | 证据 |
|---|---|---|
| VM 函数编译 | `CompiledFunctionCompiler.ComputeStackDepths` 与 `EmitInstruction` 遇到 `CoverageHit` 都抛 `UnsupportedCompiledFunctionException`；`BuildTier` 捕获后，`TryPromote` 以 `VmJitRejection.UnsupportedFunction` 将函数标记为 `Rejected`，`TryGetCompiledFunction` 缓存空结果 | `CompiledFunctionCompiler.GuardPatternsAndStackDepths.cs`、`CompiledFunctionCompiler.InstructionEmission.cs`、`VirtualMachine.Tiering.cs` |
| VM 循环替换 | `IsPureLocalLoop` 的白名单不含 `CoverageHit`，OSR 替换直接放弃 | `VirtualMachine.Tiering.LoopEntry.cs` |
| VM 内联 | `CanInlineFunction` 的白名单不含 `CoverageHit` 而返回 false；`BuildInlineFunctionCore` 的 default 同样抛 `UnsupportedCompiledFunctionException`，所有内联入口都经过前者 | `CompiledFunctionCompiler.LocalStoreAndComparisons.cs`、`CompiledFunctionCompiler.InlineFieldAndMethodResolution.cs` |
| IL 语句发射 | 强类型路径 `EmitStatement` → `EmitLoweredStatement` → `EmitStatementCore`，`EmitCoverageHit` 在 `switch` 前执行，与动态路径相同；返回类型试生成 `TryProveReturn` 丢弃输出，`EmitCoverageHit` 在 `_trialSignature` 非空时跳过，试生成不再占用编号 | `CSharpTranspiler.cs`、`CSharpTranspiler.Lowering.Statements.cs`、`CSharpTranspiler.Coverage.cs` |
| IL 简单 lambda | `TryGetSimpleDirectLambda` 在 `CoverageCollector.Current` 不为空时返回 false，改走普通语句路径，保留函数体计数 | `CSharpTranspiler.TypedSlots.cs` |

新增的 `CompiledCoverageTests` 用例：

| 用例 | 断言 |
|---|---|
| `IlTypedLowering_RecordsSameCoverageAsDynamic` | 同一脚本在 `EnableTypedLowering` 开/关下的行与次数逐项相同（含标量、类/属性、循环、直接 lambda） |
| `VmJit_RejectsCoverageHit_WithoutLosingCounts` | 分层 JIT + 循环替换下 `Spin` 被以 `UnsupportedFunction` 拒绝，`CompileSuccesses`、`DelegateExecutions`、`LoopEntries` 均为 0，计数仍为 15/3/15/3/3 |
| `VmJit_DoesNotInlineCalleeContainingCoverageHit` | `Run` 成功编译为 Tier1，含 `CoverageHit` 的 `Leaf` 被拒绝且进入 6 次，确认未被内联 |

当前结果（2026-12-29，macOS，Release）：

```text
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Coverage" → 8/8 通过（CompiledCoverageTests 7 + IlPerformanceHintRuleTests 1）
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Coverage" → 17/17 通过
python3 tools/dev_check.py → 通过（布局、Debug -warnaserror 零警告、Architecture 79/79、Conformance 4010/4010）
```

上面两组 Coverage 用例包含 `CoverageCliTests` 的 11 项与 `CompiledCoverageTests` 的 7 项。

## 6. 主线回归

2026-12-28 复核 macOS 默认 PR 档 `20261228T112024Z-790def19` 的 TRX。Integration 中 `CoverageCliTests` 11/11，Backends 中 `CompiledCoverageTests` 4/4，七项目合计 13,007/13,007。同期自检见[主线验证记录](../../changes/2026-12-23-DSL编辑器集成/test.md#8-2026-12-28-审核修复与当前主线复验)。仍需核对 §5 所列优化路径，未据此推断关闭覆盖率时的分配量。
