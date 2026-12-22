# Old8Lang 基于 C# 14 转译与 Roslyn 编译的新一代 `-il` 后端方案 — 可执行任务清单（Task）

[需求与验收规约](spec.md) · [架构设计](design.md) · [分阶段计划](plan.md) · [测试与对标验收](test.md)

> **工程规范硬约束**：本专项所有新增/修改 `.cs` 文件必须符合根 `.editorconfig` 与 C# 14 规范，单文件 **≤ 600 行**，每次提交前必跑 `python3 tools/dev_check.py`，所有实测证据写入 [test.md](test.md)。

---

## 阶段 R0：双引擎底座、引用池与诊断管线

- [x] **R0-01 定义模块执行契约与双引擎切换配置**
  - 在 `Old8Lang.Runtime` 新增 `IOld8CompiledModule`、`IlExecutionContext` 与 `IlEngineKind`（`LegacyEmit` / `RoslynCSharp`）；支持由 `CompilationOptions`、环境变量 `O8_IL_ENGINE` 与 CLI `--il-engine` 选择后端。
  - 在 `Old8Lang.Compiler/Old8Lang.Compiler.csproj` 引入 `<PackageReference Include="Microsoft.CodeAnalysis.CSharp" />`（复用根 `Directory.Packages.props` 已登记的 `5.12.0` 版本）。
- [x] **R0-02 实现 `CSharpSourceWriter`、`RoslynReferenceCache` 与 `CollectibleIlLoadContext`**
  - 在 `Old8Lang.Compiler/Roslyn/Infrastructure/` 实现结构化源码写出器（缩进管理、`#line` 指令、C# 关键字/非法字符安全标识符转义、字面量编码）。
  - 实现进程级只读 `RoslynReferenceCache`（最小核心 BCL + `Old8Lang.Core` + `Old8Lang.Runtime` + 已注册宿主模块程序集引用池）与可回收 `CollectibleIlLoadContext`（`isCollectible: true`）。
- [x] **R0-03 打通最小端到端编译执行、全局变量回读与 `--dump-csharp` CLI 参数**
  - 实现 `RoslynCompilerDriver`（生成 `__Old8Module` 骨架、`Execute(ctx)`、`ExportGlobals(VariateManager)`，将 Roslyn 诊断映射为带 `.old8` 行号的 `CompilerException`）。
  - 在 `apps/Old8Lang.App/Commands/CompilerCommand.cs` 增加 `--dump-csharp` 与 `--emit-csharp <path>` 参数，并补齐底座单元测试与可卸载 GC 测试。

---

## 阶段 R1：三轨变量槽、动态/静态运算、内建两层桥与基础控制流

- [x] **R1-01 实现 `VariableSlotPlanner` 与 `del` 变量存活原语**
  - 结合 `StaticSemanticFrontend`、`ControlFlowTypeAnalyzer` 与 `DeletionAnalysis`，为每个作用域变量规划“单态静态槽 / 直线 SSA 多版本槽 / 多态 `object?` 槽”及 `IlDeleteIntrinsics` 删除复活守卫。
- [x] **R1-02 实现 `IlDynamicIntrinsics` 与全运算符/字面量/集合转译**
  - 在 `Old8Lang.Runtime` 提供无 `Emit` 依赖的算术、比较、`in`、切片、负索引、`?.`/`?[`/`??`、复合赋值、后置 `++`/`--` 内联与动态分派原语（含单态 CallSite 缓存）。
  - 转译标量字面量、插值字符串模板 `$"..."`、原始字符串 `"""..."""`、`nameof`、数组/列表/字典/元组/范围字面量、展开 `...items` 及数组/元组/对象/剩余解构赋值。
- [x] **R1-03 实现两层内建调用桥（`IlFastBuiltIns` + `IlBuiltInBridge`）**
  - 为高频内建函数与集合/字符串/数学实例方法提供零分配静态内联方法；为全部 294+ `IGlobalFunction` / `IInstanceMethod` 及官方扩展库建立通用编译期重载解析与纯 C# 调用桥。
- [x] **R1-04 实现基础控制流与块级作用域转译**
  - 转译块级局部作用域、`if / elif / else`（强制 `bool` 校验与 `if x is Pattern` 条件模式绑定）、`while`、C 风格 `for`、`for-in`（含范围快路径、字符串 `char` 迭代与多变量解构）、`break` / `continue`。
  - 在 `RoslynParityGateTests` 锁死 `Lexical`、`ControlFlow`、`Collections` 契约套件 100% 通过。

---

## 阶段 R2：函数体系、词法闭包、泛型、装饰器与函数规约

- [x] **R2-01 实现具名函数、嵌套本地函数、Lambda 与复杂参数绑定**
  - 转译顶层/局部具名函数、表达式体函数 `-> expr`、高阶 Lambda 委托值、默认参数、命名参数重排、`params` 数组及调用实参 `...spread` 展开。
- [x] **R2-02 实现多层可变词法闭包与循环快照捕获**
  - 利用 C# 原生闭包映射局部变量与形参捕获、多层嵌套返回闭包共享写回及循环每轮独立绑定快照。
- [x] **R2-03 实现泛型函数、约束校验、类型推断与装饰器链**
  - 转译泛型函数声明、`where` 约束（`class`/`struct`/`new()`/接口/基类/交叉约束）、省略类型实参推断、非泛型精确重载优先及普通/异步函数装饰器转发。
- [x] **R2-04 实现函数规约（`requires` / `ensures` / `result`）转译**
  - 生成入口标量参数快照、`requires` 顺序前置检查、`__Body()` 本地函数出口汇合与 `ensures` 后置检查，对齐 `PRECONDITION_ERROR` / `POSTCONDITION_ERROR` 与源码行号。
  - 在 `RoslynParityGateTests` 锁死 `Functions` 及契约套件 100% 通过。

---

## 阶段 R3：面向对象、`record`、`union` 与结构化模式匹配

- [x] **R3-01 实现用户类、继承、`super`、泛型类与嵌套/前向声明**
  - 转译 `class`、静态/实例字段（含非常量初值）、`init` 构造函数、前向声明、嵌套类、泛型类 `Box<T>`（含裸类名默认 `object` 特化与共享静态字段存储）、单继承 `extends`（含继承环检测、同名字段共享槽、虚方法分派与 `super` 全语义）。
- [x] **R3-02 实现接口、`mixin`、属性、`required`、对象初始化器、运算符重载与 `invariant`**
  - 转译 `interface`（含默认方法、`is`/`as`）、`mixin`（MRO 成员合并与标记接口）、`get/set/init` 属性、`required` 构造后校验、对象初始化器、用户 `_add`~`_setitem` 重载、会话级 `extension` 分派及类型不变量 `invariant`（`INVARIANT_ERROR`）。
- [x] **R3-03 实现枚举、`record`、可辨识联合 `union` 与 `switch / match` 模式匹配**
  - 转译枚举、`record`（值相等/哈希/`with`/解构/JSON）、`union`（名义标签身份/泛型负载/`$unionId` JSON 契约）以及 `switch / match`（值、范围、类型、元组、列表 `[head, ..tail]`、对象 `{k: v}`、union 标签与 `guard`）。
  - 在 `RoslynParityGateTests` 锁死 `Classes`、`Types`、`PatternsQuery` 契约套件 100% 通过。

---

## 阶段 R4：异常、资源、异步/生成器、模块/互操作与 `build-dll` 统一

- [x] **R4-01 实现完整异常体系、`using`、`defer` 与 `Result.Capture`**
  - 转译 `try / catch (联合类型) where 守卫 / else / finally`、`throw` 重抛/表达式/`from` 原因链、`LangError` 对象成员访问、`using` 单次释放与 `using var __defer = new DeferredStack()` 延迟清理。
- [x] **R4-02 实现 `async/await`、同步/异步 `yield` 生成器、`async for`、惰性推导式、LINQ 与并发**
  - 转译 `async func`、同步 `yield`（`IlSyncGenerator`）、异步生成器 `async IAsyncEnumerable`、`async for` 解构、惰性推导式 `(e for x in src if c)`、LINQ 查询子句及 `spawn`/`Thread`/`Task`/`Channel`/`select`。
- [x] **R4-03 实现多文件 `import`、`extern`（C P/Invoke 与 C# DLL）、`dsl` 与 `Gui` 对接**
  - 在同一 `CSharpCompilation` 中编译多模块依赖图（保持单次初始化、别名快照与选择性导出）；生成原生 C `[DllImport]` 与托管 DLL 引用；对接 `DslRuntime` 与 `Gui` 同步回调上下文。
- [x] **R4-04 统一 `build-dll`（`PersistedIlCompiler`）、`--perf` 与 `--disasm`**
  - 将 `PersistedIlCompiler` 切换至同一 Roslyn PE+PDB 输出管线；接入 `IlFunctionProfiler` 函数耗时/分配埋点与 `IlDisassembler` 方法映射。

---

## 阶段 R5：缓存加速、清零 54 个持久化缺口与切换默认引擎

- [x] **R5-01 实现 L1 内存缓存与 L2 磁盘 SHA256 缓存（支持 `--no-cache`）**
  - 实现包含入口源码、传递导入模块、外部引用时间戳与预编译符号 `-D` 的确定性缓存键与磁盘缓存读写。
- [x] **R5-02 清零 `PersistedIlVerificationGaps` 的 54 个历史缺口并完成全量对标**
  - 验证全部 54 个原豁免用例在 Roslyn 后端下编译、运行与 `ILVerify` 100% 通过，删除 `PersistedIlVerificationGaps.cs` 及 `known-defects.json` 对应豁免段。
  - 执行 `Old8Lang.Benchmarks` 跨模式与启动基准对标，补充 1,000 次循环编译卸载无内存泄漏测试。
- [x] **R5-03 将 `-il` 与 `build-dll` 默认引擎正式切换为 `RoslynCSharp`**
  - 切换 `IlEngineKind` 默认值为 `RoslynCSharp`，跑通七项目默认档、性能档与环境档全套门禁。

---

## 阶段 R6：退役手写 `ILGenerator.Emit` 与净化 `Old8Lang.Runtime`

- [x] **R6-01 删除 `Old8Lang.Compiler` 旧手写 `System.Reflection.Emit` 管线**
  - 移除旧 `CompilerVisitor.*`、`AsyncStateMachineGenerator*`、`AsyncExpressionAwaitLowerer*`、`ClosureDisplayClassFactory`、`DotOperatorILHelper*` 等 100+ 个遗留文件。
- [x] **R6-02 净化 `Old8Lang.Runtime` 中 260 个文件的 `GenerateIl` 与 `LocalManager`**
  - 从 `IGlobalFunction`、`IInstanceMethod` 移除 `GenerateIl` 与 `LocalManager` 耦合，删除 `Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager*.cs`、`ContractIlEmitter.cs`、`ContractTypeRegistry.cs`、`ClassInitRuntimeExtensions` 旧 IL 发射路径，结清 `changes/Todo.md` 边界待办；`LegacyEmit` 枚举与旧引擎回退分支一并退役。
- [x] **R6-03 加固架构边界测试与同步全套文档**
  - 在 `ArchitectureProjectDependencyTests` 新增“禁止 `Old8Lang.Runtime` 与 `Old8Lang.Compiler` 使用 `System.Reflection.Emit` / `ILGenerator` / `LocalManager`”硬门禁（`RuntimeAndCompilerSources_DoNotUseIlGeneratorOrLocalManager`）。
  - 同步更新 `Docs/ARCHITECTURE.md`、`Docs/CLI_GUIDE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`（仅记 CLI 新增 `--dump-csharp` 等使用者可见变更）。
- [x] **R6-04（可选扩展）将 `VirtualMachine` 同步热点 JIT（`CompiledFunctionCompiler`）迁移至 `System.Linq.Expressions`**
  - 用 `System.Linq.Expressions` 表达式树替换 `Old8Lang.VirtualMachine/VM/Jit/CompiledFunctionCompiler.*.cs` 中的全部手写 `ILGenerator.Emit`（9 个 partial 文件），并将 `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs` 的动态委托生成替换为 `Old8Lang.Runtime.IlSupport.ExternNativeInvoker`，达成全解决方案生产代码 `0` 处 `System.Reflection.Emit` / `ILGenerator`。
  - 扩展 `BackendAssemblyBoundaryTests.RuntimeCompilerAndVmSources_DoNotUseIlGeneratorOrLocalManager` 将 `Old8Lang.VirtualMachine` 纳入源码硬门禁。
