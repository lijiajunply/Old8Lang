# Old8Lang 基于 C# 14 转译与 Roslyn 编译的新一代 `-il` 后端方案 — 需求与验收规约（Spec）

2026-12-21 · 状态：方案制定（基线提交 `9fa07fd1`） · [架构设计](design.md) · [分阶段计划](plan.md) · [任务清单](task.md) · [测试与对标验收](test.md)

---

## 1. 背景与核心痛点

Old8Lang 的 `-il`（别名 `-c`）与 `build-dll` 模式承担着“静态/渐进类型高性能执行与标准 .NET 程序集分发”的核心职责。然而，现有实现完全采用底层 `System.Reflection.Emit`（手写 `ILGenerator.Emit(OpCodes.Xxx)`、`DynamicMethod`、`TypeBuilder`、`PersistedAssemblyBuilder`）直接拼装栈式字节码。

在基线提交 `9fa07fd1` 上对全仓进行实测统计，**手写 CLR IL 已蔓延至全仓 377 个 C# 文件（涉及总代码量 89,459 行）**，带来五大结构性瓶颈：

| 编号 | 痛点维度 | 基线（`9fa07fd1`）实测现状 | 对演进与 AI 协作的阻碍 |
|------|----------|----------------------------|------------------------|
| **I-01** | `Old8Lang.Compiler` 手写栈指令体量庞大且脆弱 | `Old8Lang.Compiler` 共 127 个文件（42,676 LOC），其中 **105 个文件（38,750 LOC）** 直接耦合 `System.Reflection.Emit`（含 `AsyncStateMachineGenerator*.cs`、`ClosureDisplayClassFactory.cs`、`DotOperatorILHelper*.cs`、`CompilerVisitor.*`） | 每新增或微调一个语法特性，开发者与 AI 必须手工维护求值栈高度平衡、值类型装箱/拆箱、异常块 `leave` 跳转、闭包共享捕获单元与状态机恢复表，极易引入潜伏栈失衡与槽位错乱 Bug |
| **I-02** | `Old8Lang.Runtime` 被 `ILGenerator` 反向污染 | `Old8Lang.Runtime` 共 743 个文件（142,157 LOC），其中 **260 个文件（46,296 LOC）** 因 `IGlobalFunction.GenerateIl`、`IInstanceMethod.GenerateIl`、`ContractIlEmitter`、`ClassInitRuntimeExtensions` 与 `LocalManager` 而直接依赖 `System.Reflection.Emit`（对应 `changes/Todo.md` 首条架构张力） | 每新增一个内置函数或实例方法，都必须在 `Runtime` 内手写一套 `GenerateIl(ILGenerator, LocalManager)`，破坏了“Runtime 不承载具体编译实现”的分层纯净性 |
| **I-03** | 内存 `DynamicMethod` 与持久化 `build-dll` 双管线撕裂 | 内存 `-il` 走 `DynamicMethod`，而 `build-dll` / `EcmaIlVerificationService` 走 `PersistedAssemblyBuilder` + `TypeBuilder`；由于未完成 `TypeBuilder` 的反射限制与两套发射分叉，[PersistedIlVerificationGaps.cs](../../tests/Old8Lang.Tests.Conformance/Infrastructure/PersistedIlVerificationGaps.cs) 仍有 **54 个 Conformance IL 用例**无法完成持久化编译与校验 | 同一份源码在 `-il` 能跑、在 `build-dll` 却因前向引用、泛型特化、`super`、模块/DSL 导入或 `extern` 失败，维护两套底层发射路径成本翻倍 |
| **I-04** | 可观测性与可调试性差 | 编译期或运行期出问题只能通过 `IlDisassembler` 阅读低级 IL 指令流，缺少人类与 AI 一眼可读的高层中间表示，且不支持标准 `.pdb` 级 `.old8` 源码单步调试 | AI 定位一次 IL 代码生成缺陷往往需要多轮反汇编试错 |
| **I-05** | VM 热点函数 JIT 同样手写底层 `Emit` | `Old8Lang.VirtualMachine` 中亦有 **12 个文件（4,413 LOC）**（`CompiledFunctionCompiler*.cs`）直接手写 `ILGenerator.Emit` | 进一步扩大了手写栈式汇编的维护面 |

---

## 2. 方案核心目标

将 `-il` 与 `build-dll` 后端从**“手写 `ILGenerator.Emit` 栈指令”**升级为**“Old8Lang AST + 静态语义模型 → 结构化 C# 14 源码（带 `#line` 源码映射）+ `Old8Lang.Runtime` 内联原语 → Roslyn（`Microsoft.CodeAnalysis.CSharp`）统一编译”**架构（注：仓库 [Directory.Packages.props](../../Directory.Packages.props) 已内置 `Microsoft.CodeAnalysis.CSharp 5.12.0`，无需引入外部异构依赖）。

1. **彻底解放底层 CLR 脏活**：把 `async/await` 值类型状态机、`yield`/`async for` 迭代器、多层词法闭包 `DisplayClass`、泛型类与接口虚表、前向类型引用、求值栈平衡、装箱拆箱、`try/catch/finally` 异常表与 Portable PDB 调试符号 **100% 交给工业级 Roslyn 编译器完成**，从根源上使“生成非法 IL（`IL001` / `InvalidProgramException`）”在数学与工程上成为不可能。
2. **内存执行（`-il`）与持久化产物（`build-dll`）管线彻底合一**：同一份 `CSharpCompilation` 输出到内存流（由可回收 `AssemblyLoadContext(isCollectible: true)` 加载执行）即是 `-il`，输出到磁盘文件即是标准 `.dll` + `.pdb`，**一次性清零 `PersistedIlVerificationGaps` 的全部 54 个历史缺口**。
3. **100% 保真 Old8Lang 全部静态与动态语言能力**：通过“静态单态变量原生类型 + 直线重赋变量 SSA 版本化 + 跨分支/闭包多态变量 `object?` 槽 + `Old8Lang.Runtime` `[AggressiveInlining]` 语义原语”（**严禁误用 C# `dynamic` 绑定器**），完整保留动态变量换类型、`null`、`del`、`mixin`、Python 风格 `_add` 运算符重载、会话级 `extension`、`union`/`record`、函数规约与类型不变量（`requires`/`ensures`/`invariant`）等全部语义。
4. **净化 `Old8Lang.Runtime` 并大幅缩减全仓代码规模**：新后端切换并退役旧 `Emit` 后，从 `IGlobalFunction` / `IInstanceMethod` 移除 `GenerateIl` 与 `LocalManager`，彻底清除 `Old8Lang.Compiler`（3.87 万行）与 `Old8Lang.Runtime`（4.63 万行关联文件）中的手写 `ILGenerator.Emit`，让 `Old8Lang.Compiler` 核心代码量收敛至 **6,000 ~ 8,000 行以内**。
5. **AI 极度友好与可观测**：新增 `--dump-csharp` / `--emit-csharp` 诊断能力，任何编译问题直接呈现带 `.old8` 行号注释的清晰 C# 14 代码与精确诊断；新增内置函数只需写一次纯 C# 执行逻辑，无需再手写三端汇编。

---

## 3. 范围与对外兼容契约（Scope & Compatibility Contracts）

### 3.1 必须 100% 保持兼容的对外接口与行为

1. **CLI 命令与参数兼容**：
   - `Old8Lang.App -il <file.old8>` 与别名 `-c <file.old8>` 参数、退出码、标准输出/标准错误格式完全兼容；
   - `Old8Lang.App build-dll <file.old8>`（`--output`、`--name`、`--type exe|lib`、`--namespace`、`--entry-class`、`--no-runtimeconfig`、`--no-deps`、`--no-copy-runtime`、`-D`）完全兼容，且额外附带标准 Portable `.pdb`；
   - `-il --perf` / `--perf-detailed` / `--perf-output`（函数调用次数、总耗时、最小/最大耗时、线程分配字节数）继续与 `IlFunctionProfiler` 对接，报告格式不变；
   - `-il --disasm` / `--disasm-all` / `--disasm-filter` 继续支持对 Roslyn 编译出的内存程序集方法执行 `IlDisassembler` 反汇编，并新增 `--dump-csharp`（输出生成的 C# 14 源码）。
2. **宿主与测试框架契约兼容**：
   - `Old8Host`、`CompilerBackend.Register()`、`Compiler.Compile(...)` 对外调用入口保持兼容；
   - `Conformance` 套件的 `IlAdapter`（含 `ObservedGlobals` 顶层变量回读、`ObservedFiles`、`EcmaIlVerificationService` 全方法 `ILVerify` 校验、编译期 vs 运行期错误阶段分类 `CompilerException` / `Old8Exception`）无缝衔接。
3. **跨模式语义契约兼容**：
   - 严格遵守 [Docs/MODE_SUPPORT.md](../../Docs/MODE_SUPPORT.md) 中登记的 IL 模式全部已支持特性与既定行为（如 32 位 `int` 原生算术、编译期未声明符号/实参元数校验、无隐式布尔真值转换、语言级错误码 `ErrorCode` 与 `.old8` 源码行号映射）。

### 3.2 范围边界与明确不做（Non-Goals）

1. **不改变解释器（`-f`）与字节码虚拟机（`-vm`）的语言前端及字节码格式（v2.3）**。
2. **不在新引擎未 100% 追平 `Conformance` 前破坏或删除现有手写 `Emit` 引擎**：采用“绞杀者模式（Strangler Fig）”双引擎并存演进，切换前旧引擎始终可一键回退。
3. **不把 Old8Lang 运算符偷懒翻译为 C# `dynamic`（DLR `Microsoft.CSharp.RuntimeBinder`）**：所有动态分派必须走 `Old8Lang.Runtime` 自身的语言语义原语，确保类型名、重载决议、负索引与错误码 100% 归属 Old8Lang。
4. **VM 内部热点 JIT（`CompiledFunctionCompiler` 4,413 LOC）的 `ExpressionTree` 改造列为可选收尾子阶段（R6-Opt）**，不阻塞主编译器 `-il` 后端的交付与切换。

---

## 4. 量化验收标准（Acceptance Criteria）

| 验收维度 | 基线（`9fa07fd1` 手写 Emit） | Roslyn 新后端切换标准（Exit Criteria） | 验证方式 |
|----------|-------------------------------|----------------------------------------|----------|
| `Conformance` 默认档 IL 模式通过率 | 通过（含登记已知项） | **100% 追平且零新增回归** | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` |
| `PersistedIlVerificationGaps` 豁免缺口数 | **54 个用例跳过** | **0 个跳过（54 个历史缺口全部编译 + 执行 + `ILVerify` 通过，删除豁免表）** | `EcmaIlVerificationService` 全量校验 |
| `ILVerify`（ECMA-335）校验错误数 | 仅非豁免项通过 | **全量 Conformance IL 用例 100% 零校验错误** | `ConformanceHarness` IL 后置门禁 |
| CLI 二次热运行启动耗时（命中磁盘缓存） | 每次重编 `~10-30ms` | **缓存命中 `< 10ms`**；同进程 `MetadataReference` 热态单用例编译均值 `< 35ms` | `Old8Lang.Benchmarks` 启动与编译吞吐基准 |
| 编译产物运行期计算吞吐性能 | 手写 IL 基线 | **算术/循环/类方法/异步吞吐 ≥ 手写 IL 基线的 100%**（结构体 `async` 状态机与 Roslyn 局部优化场景预期优于基线） | `Old8Lang.Benchmarks` `CrossModeComparisonBenchmarks` |
| 动态编译内存可回收性（Unloadability） | `DynamicMethod` GC 回收 | **`CollectibleAssemblyLoadContext` 在 1,000 次连续编译卸载循环下无托管程序集泄漏** | 新增 `RoslynCollectibleUnloadTests` |
| `Old8Lang.Runtime` 中 `System.Reflection.Emit` 文件数 | **260 个文件** | **0 个文件**（R6 退役完成后，彻底净化 `Runtime` 程序集边界） | `ArchitectureProjectDependencyTests` + 源码扫描 |
| `Old8Lang.Compiler` 核心代码规模与单文件上限 | 42,676 LOC | **≤ 8,500 LOC**，且所有新增 `.cs` 单文件严格 **≤ 600 行**、`dotnet build -warnaserror` 零警告 | `python3 tools/dev_check.py` |
