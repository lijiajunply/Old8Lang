# VM 性能优化：稳态速度达到原生 C# 的 0.75 倍

2026-12-29 · 方案已定稿（D1–D3 已确认，待开工执行） · 基线提交 `d78c710b`

| 阅读顺序 | 内容 |
|---|---|
| [设计](design.md) | 五大卡点拆解、`VmIlEmitter`（`ILGenerator`）、拆箱化、原生签名入口、PIC/VTable、无写屏障标量对象、`VmList` 同构存储与护栏 |
| [实施计划](plan.md) | P0–P5 阶段划分、依赖关系、停止条件与开关回滚策略 |
| [任务清单](task.md) | 已确认决策与 P0–P5 可执行检查清单 |
| [验证记录](test.md) | 开工基线实测数据、差分验证与验收命令 |

## 1. 要解决的问题

Old8Lang 的 VM 后端目前默认启用 Eager JIT（`CompiledFunctionCompiler` 通过 `System.Linq.Expressions` 将字节码函数编译为委托），已将热执行较纯字节码解释提速了一个数量级；但与同算法 `checked` C# 对照相比，仍有显著差距。

在 `d78c710b`（Release、macOS Arm64、.NET 10.0.0）实跑 `--cross-mode-report --warmup 5 --rounds 7`（取 Median，完整样本见 [test.md §1](test.md#1-开工基线2026-12-29)）：

| 场景 | C# (ms) | IL (ms) | 当前 VM (ms) | VM / C# 速度比 | 目标上限 (≤1.33× C#) | VM 分配 (B/op) vs C# |
|---|---:|---:|---:|---:|---:|---|
| `ArithmeticLoop_50k` | 0.053 | 0.037 | 0.146 | **0.36×** | ≤ 0.071 ms | 0.03 vs 0.00 |
| `FunctionCall_8Args_30k` | 0.068 | 0.043 | 0.443 | **0.15×** | ≤ 0.091 ms | 0.06 vs 0.00 |
| `ClosureCall_8Captures_50k` | 0.119 | 0.122 | 1.052 | **0.11×** | ≤ 0.159 ms | 0.05 vs 0.00 |
| `ClosureCapturedDelegate_50k` | 0.105 | 0.035 | 2.211 | **0.05×** | ≤ 0.140 ms | 0.04 vs 0.00 |
| `ClosureCreateAndCall_10k` | 0.130 | 0.178 | 0.405 | **0.32×** | ≤ 0.173 ms | **160.2** vs 88.0 |
| `ObjectFieldAndMethod_20k` | 0.051 | 0.025 | 0.425 | **0.12×** | ≤ 0.068 ms | 0.35 vs 0.00 |
| `ObjectCreateAndField_10k` | 0.055 | 0.044 | 0.572 | **0.10×** | ≤ 0.073 ms | **120.8** vs 24.0 |
| `PolymorphicDispatch_10k` | 0.049 | 0.023 | 0.807 | **0.06×** | ≤ 0.065 ms | 1.23 vs 0.00 |
| `CollectionList_10k` | 0.035 (`List<int>`) | 0.062 | 0.157 | **0.22×** | ≤ 0.047 ms | **40.6** vs 13.1 |
| `StringConcat_2k` | 0.356 | 0.349 | 0.548 | **0.65×** | ≤ 0.475 ms | 4028.8 vs 4028.0 |
| `ExceptionTryCatch_10k` | 5.592 | 10.539 | 2.479 | **2.26×** | 已远超目标 | 0.18 vs 48.0 |

10 个计算/调用/闭包/OOP/集合场景的几何平均速度仅约 **C# 的 0.16×（慢 6.3×）**。同期 IL 后端已在同一批基准上跑出 0.9×～2.0× C#，说明性能瓶颈完全位于 VM JIT 的值表示、调用约定、分派机制与存储布局。

## 2. 需求范围

| 编号 | 需求 |
|---|---|
| R1 | 消除当前 JIT 热路径中的已知高成本回落与冗余开销：非用户代码路径的 `Volatile.Read`、类构造回落 `new CallFrame`、`CompiledInvokeByName` 字典查全局、粗粒度 `HasUpValueLocals`、重复常量池查找、内联方法字段回走 IC、`MatchDeclaredParameter` 字典查类名 |
| R2 | 将 VM JIT 代码发射后端从 `System.Linq.Expressions` 迁移至 `DynamicMethod` + `ILGenerator`（`VmIlEmitter`），压低单函数编译耗时，并作为后续拆箱、原生签名、PIC 与紧凑存储的统一发射底座 |
| R3 | 引入函数内局部与求值栈原生拆箱（`int` / `double` / `bool` / `string` 直接驻留 CLR 寄存器局部），摆脱堆上 `VmValue[] locals` 导致的 24B 拷贝、数组越界检查与 GC 写屏障；整数算术改用 CLR 原生 `add.ovf`/`sub.ovf`/`mul.ovf` 溢出检查 |
| R4 | 引入无 `VmValue[]` 租借的强类型原生签名直调入口，并扩大守卫内联覆盖（包装方法、局部捕获闭包链式内联、稳定全局闭包） |
| R5 | 支持 2～4 态多态内联缓存（PIC）守卫分发，以及超过 4 态时的类方法 VTable O(1) 直调 |
| R6 | 落地三项紧凑与同构存储特化：无 GC 写屏障纯标量对象实例（`InlineInt1..4BytecodeObjectInstance`）、只读捕获闭包扁平化、同构存储列表 `VmList`（初始 `int[]`/`double[]`，遇异构元素自动降级 `object?[]`，不改变动态混合语义） |
| R7 | 所有优化均受运行期守卫与慢路径回退保护，与关闭 JIT 的纯字节码解释结果严格一致，且不破坏调试器、性能分析器、并发全局与 WASM/Playground 降级路径 |

### 明确不做

- 不改动 Old8Lang 语言语法、标准库公开 API、CLI 参数或 `.o8c` 字节码序列化二进制格式（保持向后兼容）。
- 不改动解释器（`Old8Lang.Interpreter`）和 IL 后端（`Old8Lang.Compiler`）。
- 不改变动态语言语义：不禁止向 `list<int>` 动态写入异构元素（`VmList` 自动降级为 `object?[]`），不绕过 `del` 清除注解、访问权限（`private`/`protected`）、`required`/属性初始化守卫与 `OVERFLOW_ERROR` 溢出语义。
- 不改变 `double` 字段接收整数保留 `Int` 的既有行为（待裁定项见 [Todo.md](../Todo.md)）；因此首版紧凑标量对象仅针对纯 `:int` 注解字段。
- 首版不对 `async` 函数、生成器、含异常表（`try/catch/finally`）函数、装饰器、规约（`requires`/`ensures`/`invariant`）与可变参数函数做拆箱特化；它们继续走现有字节码路径（且 `ExceptionTryCatch_10k` 已达 C# 的 2.26×）。
- 不顺手修复 [Todo.md](../Todo.md) 中与本次性能目标无关的既有缺陷。

## 3. 验收标准

所有耗时指标均与**同一次运行**的 `checked` C# 对照比较（取稳态中位数，不跨日比绝对毫秒数）。“达到 C# 的 0.75 倍”等价于 **VM 耗时 ≤ 1.333 × C# 耗时**。

| 编号 | 场景 / 维度 | 耗时目标（VM / C#） | 分配目标 |
|---|---|---|---|
| A1 | `ArithmeticLoop_50k`、`FunctionCall_8Args_30k`、`ObjectFieldAndMethod_20k`、`PolymorphicDispatch_10k` | **≤ 1.33× C#**（速度 ≥ 0.75×） | 稳态零按次分配（总计 ≤ 4 KB） |
| A2 | `ClosureCall_8Captures_50k`、`ClosureCapturedDelegate_50k` | **≤ 1.33× C#**（速度 ≥ 0.75×） | 稳态零按次分配（总计 ≤ 4 KB） |
| A3 | `ObjectCreateAndField_10k` | **≤ 1.33× C#**（速度 ≥ 0.75×） | **≤ 40 B/对象**（无 GC 写屏障紧凑对象） |
| A4 | `ClosureCreateAndCall_10k` | **≤ 1.33× C#**（速度 ≥ 0.75×） | **≤ 88 B/次**（不高于 C#） |
| A5 | `CollectionList_10k` | **≤ 1.33× `CSharp` (`List<int>`)**（速度 ≥ 0.75×） | **≤ 20 B/元素**（同构 `int[]` 存储，零装箱） |
| A6 | `StringConcat_2k` | **≤ 1.33× C#**（预期 ~1.05×） | 不高于基线 |
| A7 | `ExceptionTryCatch_10k` | 保持优于 C#（不劣于基线 10%） | 不高于基线 |
| A8 | JIT 单函数编译与短脚本冷启动 | 迁移 `ILGenerator` 后单小函数编译耗时较当前（~5 ms）下降 ≥ 70%（目标 ≤ 1.0 ms），`VM.ConstructAndExecute` 与冷启动不劣化 | — |
| A9 | 语义一致性（差分护栏） | 全量 Conformance 与 VM 回归语料在 **特化 JIT 开启 vs 关闭（`VmJitPolicy.Off`）** 两侧输出、错误码、错误类型、行列号一致 | — |
| A10 | 工程与门禁 | `python3 tools/dev_check.py --tier full` 全部通过（零新增警告、Architecture 边界通过、`Docs/examples` 三模式通过）；`--vm-report-quick` 无性能回归；新增 `.cs` 文件 ≤ 600 行，存量 ≥ 800 行文件只减不增 | — |

## 4. 已确认的决策项（2026-12-29）

以下三项已由维护者全部确认为推荐方案 A：

| 编号 | 决策问题 | 已确认方案 | 约束与影响 |
|---|---|---|---|
| **D1** | `CollectionList_10k` 对标口径与列表存储策略 | **选 A**：引入同构存储策略 `VmList`（初始 `Empty` → `int[]`/`double[]`，遇异构元素自动降级 `object?[]`），对标 C# `List<int>` 的 0.75× | 须完整适配 VM 内全部 `List<object?>` 分支与宿主互操作边界，不破坏动态混合类型语义 |
| **D2** | 标量对象紧凑存储方案 | **选 A**：瘦身 `BytecodeObjectInstance` 基类（2 引用字段 32B），新增无 GC 写屏障纯标量紧凑子类（`InlineInt1..4BytecodeObjectInstance`，1～2 字段总计 40B） | 仅用于全 `:int` 注解且无混入/属性访问器/非常量默认值的类；动态慢路径与 `Fields` 视图完全兼容 |
| **D3** | `DynamicMethod` + `ILGenerator` 迁移与排序 | **选 A**：纳入并**提前至 P1**（紧接 P0 止血之后）作为统一发射底座 | 避免在 `Expression` 树和 `ILGenerator` 上重复实现 P2–P5 的拆箱/原生签名/PIC/紧凑对象/列表发射 |
