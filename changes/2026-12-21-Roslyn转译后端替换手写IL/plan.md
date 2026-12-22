# Old8Lang 基于 C# 14 转译与 Roslyn 编译的新一代 `-il` 后端方案 — 分阶段实施计划（Plan）

[需求与验收规约](spec.md) · [架构设计](design.md) · [任务清单](task.md) · [测试与对标验收](test.md)

---

## 1. 渐进演进原则：双引擎并存的“绞杀者模式（Strangler Fig）”

替换 3.8 万行编译器与 4.6 万行运行时关联发射代码**绝不能采用休克式停机重写**。本方案依托仓库现已建成的 **`Old8Lang.Tests.Conformance`（2,400+ IL 契约用例 + `EcmaIlVerificationService`）** 安全网，按 **7 个可独立提交、随时可回退的阶段（R0 ~ R6）** 渐进推进：

```text
R0 底座搭建：双引擎开关 (Emit | Roslyn) + 引用池 + CollectibleALC + --dump-csharp
 └──► R1 核心表达式与控制流：三类变量槽 (静态 / SSA / object?) + del + 运算符 + 内建两层桥 + 控制流
       └──► R2 函数与闭包：具名/本地函数 + 默认/命名/展开参数 + 词法闭包 + 泛型函数 + requires/ensures
             └──► R3 类型与模式匹配：class / 继承 / super / interface / mixin / 属性 / invariant / record / union / switch
                   └──► R4 异步、模块与互操作：try-catch-else-finally + defer/using + async/yield + LINQ + import/extern/dsl/Gui + build-dll 合一
                         └──► R5 全量对标与切换：清零 54 个持久化缺口 + L1/L2 缓存 + Benchmarks 对标 + 切换默认引擎为 Roslyn
                               └──► R6 退役与净化：删除 Compiler 旧 Emit 代码 + 净化 Runtime 260 个文件的 GenerateIl/LocalManager (+ 可选 VM JIT 表达式树化)
```

- **R0 ~ R4 期间零破坏保证**：默认引擎仍为现有 `LegacyEmit`，全仓现有 CI 始终 100% 绿灯；新引擎在 `Old8Lang.Compiler/Roslyn/` 独立命名空间下开发，通过 `O8_IL_ENGINE=roslyn`（或测试中的 `RoslynIlAdapter` 双跑差分套件）逐个语法族点亮并锁死防回退基线。
- **代码规范刚性约束**：所有新增代码严格遵守根 `.editorconfig`、C# 14 规范、单文件 **≤ 600 行**与 `python3 tools/dev_check.py` 门禁。

---

## 2. 七阶段详细路线图

### 阶段 R0：双引擎底座、元数据引用池与 `--dump-csharp` 诊断管线

- **目标**：跑通从最小 AST 到 C# 14 文本、Roslyn 内存编译、可回收 `AssemblyLoadContext` 执行及顶层变量回写 `VariateManager` 的端到端闭环。
- **交付内容**：
  1. `Old8Lang.Compiler` 引用中央包管理的 `Microsoft.CodeAnalysis.CSharp`；
  2. 在 `Old8Lang.Runtime` 定义纯接口 `IOld8CompiledModule`、`IlExecutionContext` 与引擎选择枚举 `IlEngineKind { LegacyEmit, RoslynCSharp }`（支持 `CompilationOptions`、CLI `--il-engine` 与环境变量 `O8_IL_ENGINE` 控制）；
  3. 实现 `CSharpSourceWriter`（含缩进、`#line` 发射、标识符安全转义）、`RoslynReferenceCache`（最小核心 BCL + Runtime 只读引用池）、`CollectibleIlLoadContext`（`isCollectible: true`）；
  4. 在 CLI `-il` 命令接入 `--dump-csharp` 与 `--emit-csharp <path>`；
  5. 在 `Old8Lang.Tests.Conformance` 建立 `RoslynParityGateTests`（跟踪已点亮语法族，已点亮族不允许任何回退）。
- **退出条件**：最小 `a <- 1 + 2; PrintLine(a)` 在 `--il-engine roslyn` 下编译执行成功、`ObservedGlobals` 精确读回 `a == 3`、`ILVerify` 零错误、`CollectibleIlLoadContext` 卸载自测通过。
- **回滚点**：新增 `Old8Lang.Compiler/Roslyn/` 目录与枚举开关，默认路径零影响，随时可回退。

---

### 阶段 R1：三轨变量槽规划（静态 / SSA / `object?`）、运算符、内建桥与基础控制流

- **目标**：点亮全部词法字面量、动态/静态变量重赋与 `del`、全部算术/比较/逻辑/安全访问/复合赋值运算符、294+ 内置全局函数/实例方法调用桥，以及 `if/elif/else`、`while`、`for`、`for-in` 控制流。
- **交付内容**：
  1. 实现 `VariableSlotPlanner`：结合 `StaticSemanticFrontend`、`ControlFlowTypeAnalyzer` 与 `DeletionAnalysis` 划分单态静态槽、直线 SSA 多版本槽与多态 `object?` 槽，对接 `IlDeleteIntrinsics`；
  2. 在 `Old8Lang.Runtime` 提炼无 `Emit` 依赖的 `IlDynamicIntrinsics`（算术、比较、`in`、切片、负索引、`?.`/`?[`/`??`、复合赋值、后置 `++`/`--`）与 `IlBuiltInBridge`（Tier-1 高频内联原语 + Tier-2 全注册表直连桥）；
  3. 实现字面量、字符串模板 `$"..."`、原始字符串 `"""..."""`、`nameof`、数组/列表/字典/元组/范围字面量及展开 `...items`、解构赋值（含对象解构与剩余解构 `[head, ..tail]`）的 C# 发射；
  4. 实现块级作用域隔离、`if` 条件模式绑定、`for`/`for-in`（含多变量解构）、`while`、`break`/`continue`。
- **退出条件**：`Conformance` 中 `Lexical`、`ControlFlow`、`Collections` 及基础内置 `Api` 套件在 `RoslynCSharp` 引擎下 100% 追平。
- **回滚点**：仅涉及 `Roslyn/` 转译器与 `Runtime` 纯静态辅助方法，不影响 `LegacyEmit`。

---

### 阶段 R2：函数体系、词法闭包、泛型函数、装饰器与函数规约

- **目标**：点亮全部函数声明形态、参数绑定、多层可变词法闭包、高阶 Lambda、泛型推断/特化、函数装饰器及 `requires` / `ensures` 规约。
- **交付内容**：
  1. 具名函数、表达式体函数 `-> expr`、嵌套本地函数（支持递归 + 外层捕获）与高阶 Lambda 委托包装；
  2. 默认参数、命名参数重排、`params` 可变参数、调用点 `...expr` 实参展开与编译期元数检查（`ARGUMENT_ERROR`）；
  3. 词法闭包读写外层局部变量/形参/循环每轮独立快照（直接由 Roslyn 闭包生成，覆盖 T23 等多层返回嵌套闭包场景）；
  4. 泛型函数与泛型约束（`where` / `class` / `struct` / `new()` / 接口 / 交叉类型）、省略类型实参推断及非泛型重载优先决议；
  5. 普通与异步函数装饰器链包装；
  6. 函数规约 `requires` / `ensures` / `result` 入口参数快照与本地函数出口汇合检查（`PRECONDITION_ERROR` / `POSTCONDITION_ERROR`）。
- **退出条件**：`Conformance` 中 `Functions`（含 `SYN-FN-*`、契约套件及原 `PersistedIlVerificationGaps` 中的 `SYN-FN-001/004/005`、`STAGE3-C1-*`）100% 通过且 `ILVerify` 零错误。
- **回滚点**：按子特性提交并固化进 `RoslynParityGateTests` 白名单。

---

### 阶段 R3：面向对象体系、`record`、`union` 与结构化模式匹配

- **目标**：点亮完整的类、单继承、`super`、接口、Mixin、属性与 `required`、类型不变量 `invariant`、扩展方法、`record`、可辨识联合 `union` 以及 `switch / match` 全模式匹配。
- **交付内容**：
  1. 用户类、前向类声明、嵌套类、泛型类 `Box<T>`（含裸类名默认 `object` 特化与共享静态存储）、构造函数 `init`、对象初始化器 `Type() { m <- v }` 与继承链 `required` 校验；
  2. `extends` 单继承（含继承环检测 `TYPE_ERROR`、同名字段共享存储、虚方法隐式覆盖分派、`super.init`/`super.method`/`super.field` 及缺失目标运行期 `METHOD_NOT_FOUND_ERROR`）；
  3. `interface`（含默认方法合并、`is`/`as` 检查）、`mixin`（MRO 展开 + 标记接口 + 静态外壳）与 Python 风格用户运算符重载（`_add` ~ `_setitem`）；
  4. 类型不变量 `invariant` 构造完成检查与实例方法入/出口检查（`INVARIANT_ERROR`）；
  5. 会话隔离的 `extension` 扩展方法注册与分派（类自有成员优先）；
  6. `record`（值相等、哈希、`with` 浅复制、位置解构、JSON 序列化）与 `union`（名义身份、泛型标签、`$unionId` JSON 契约）及 `switch / match`（值、范围、元组、列表、对象、union 标签与 `guard`）。
- **退出条件**：`Conformance` 中 `Classes`、`Types`、`PatternsQuery`（含原 `PersistedIlVerificationGaps` 中全部 `SYN-OOP-*`、`STAGE3-ENUM-*`、`STAGE4-E1-*`）100% 通过。
- **回滚点**：OOP 与代数数据类型转译模块独立，未切换默认开关前零线上风险。

---

### 阶段 R4：异常体系、资源生命周期、异步/生成器、模块/互操作与 `build-dll` 合一

- **目标**：补齐剩余全部高级运行时特性，并将 `PersistedIlCompiler`（`build-dll`）统一切换至同一 Roslyn 编译管线。
- **交付内容**：
  1. 异常处理：`try / catch (联合类型) where 守卫 / else / finally`、`throw` 重抛、`throw expr`、`throw ... from cause`、`Result.Capture` / `CaptureAsync` 与 `AggregateError`；
  2. 资源与延迟清理：`using`（恰好一次 `dispose`/`Dispose`）与 `defer`（`using var __defer = new DeferredStack()` 统一覆盖同步、异步与生成器提前终止）；
  3. 异步与流式生成：`async/await`、同步 `yield` 生成器、异步 `async + yield` 生成器、`async for` 多目标解构、圆括号惰性推导式 `(e for x in src if c)`、LINQ 查询表达式、`spawn`/`Thread`/`Channel`/`select`；
  4. 模块与外部生态：多文件 `import`（普通提升、别名快照、选择性导入、单次初始化）、C P/Invoke `[DllImport]` 与托管 C# DLL / 官方标准库 `extern`、原文嵌入 `dsl`（含 `SonqelraDsl`）、`Gui` 回调上下文；
  5. 工具链合一：对接 `IlFunctionProfiler`（`-il --perf`）、`IlDisassembler`（`-il --disasm`）并将 `BuildDllCommand` / `PersistedIlCompiler` 统一指向 Roslyn PE+PDB 发射器。
- **退出条件**：全量 `Conformance`（含 `AsyncGenerators`、`ExceptionsResources`、`Concurrency`、`Dsl`、`FileBridge`、`Api` 及**此前跳过的全部 54 个 `PersistedIlVerificationGaps` 用例**）在 `RoslynCSharp` 下 100% 通过！
- **回滚点**：`build-dll` 亦受 `IlEngineKind` 控制，切换前保留双路径对比。

---

### 阶段 R5：缓存加速、全量基准对标与默认引擎正式切换

- **目标**：上线 L1/L2 编译缓存，验证启动延迟、运行期吞吐与内存可卸载性全面达标，正式将 `-il` 与 `build-dll` 的默认引擎切换为 `RoslynCSharp`。
- **交付内容**：
  1. 上线 L1 进程内并发缓存与 L2 磁盘持久化缓存（`~/.old8lang/il-cache/`，支持 `--no-cache`）；
  2. 新增 `RoslynCollectibleUnloadTests`（验证 1,000 次动态编译后 `WeakReference` 确认程序集被 GC 卸载）与磁盘缓存失效一致性测试（源码、被导入模块、`o8package.json` 或预编译符号 `-D` 变化时 100% 触发重编）；
  3. 清空并删除 `PersistedIlVerificationGaps.cs` 与 `known-defects.json#persistedIlVerificationGaps` 中的 54 条豁免；
  4. 运行全量七项目默认档、环境档、`Old8Lang.Benchmarks` 跨模式性能基准，确认无性能倒退后，将 `IlEngineKind` 默认值切换为 `RoslynCSharp`（保留 `O8_IL_ENGINE=legacy` 一个观察周期供紧急回退）。
- **退出条件**：全门禁（`dev_check.py` + `run_tests.py --profile default --gate pr` + `--profile performance --gate strict`）100% 绿灯。
- **回滚点**：一行枚举默认值即可切回 `LegacyEmit`。

---

### 阶段 R6：退役全仓手写 `ILGenerator.Emit` 与净化 `Old8Lang.Runtime`

- **目标**：彻底删除历史手写 CLR IL 包袱，兑现代码规模锐减与 `Old8Lang.Runtime` 分层净化的终极架构收益。
- **交付内容**：
  1. 删除 `Old8Lang.Compiler` 中旧 `CompilerVisitor.*`、`AsyncStateMachineGenerator*`、`AsyncExpressionAwaitLowerer*`、`ClosureDisplayClassFactory`、`DotOperatorILHelper*` 等 100+ 个手写 `System.Reflection.Emit` 文件（削减 ~3.5 万行代码）；
  2. 净化 `Old8Lang.Runtime`：从 `IGlobalFunction` 与 `IInstanceMethod` 移除 `GenerateIl(...)` 与 `GetReturnType(..., LocalManager)`，批量移除 260 个运行时文件中的 `System.Reflection.Emit` 方法实现，删除 `Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager*.cs`、`ContractIlEmitter.cs`、`ClassInitRuntimeExtensions.cs` 等遗留 IL 发射代码（彻底结清 `changes/Todo.md` 架构张力项）；
  3. 在 `ArchitectureProjectDependencyTests` 新增硬断言：**禁止 `Old8Lang.Runtime` 与 `Old8Lang.Compiler` 引用或调用 `System.Reflection.Emit.ILGenerator`**；
  4. **（可选扩展 R6-Opt）** 将 `Old8Lang.VirtualMachine/VM/Jit/CompiledFunctionCompiler*.cs`（12 文件 / 4,413 LOC）迁移至 `System.Linq.Expressions`，实现全解决方案 36 个项目 `0` 处手写 `ILGenerator.Emit`；
  5. 更新 `Docs/ARCHITECTURE.md`、`Docs/CLI_GUIDE.md`（补充 `--dump-csharp` / `--no-cache`）、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`。
- **退出条件**：`spec.md` 第 4 节全部量化指标达成，全仓零手写 `ILGenerator.Emit`（或仅 VM 可选保留），全量门禁与 CI 100% 通过。
- **回滚点**：R6 在 R5 稳定验证通过后独立执行，提交前打 Git Tag 锚点以便历史追溯。
