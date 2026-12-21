# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 函数规约与类型不变量审查发现（2026-12-21）

- [ ] **`ContractIlEmitter` / `ContractTypeRegistry` 仍位于 `Old8Lang.Runtime`，与程序集边界约定有张力**
  - **来源**：函数规约与类型不变量实现审查；`ContractIlEmitter.cs` 直接使用 `System.Reflection.Emit`，`ContractTypeRegistry` 为 IL 编译期类型映射。
  - **现象**：当前未触犯 `BackendAssemblyBoundaryTests`，但 `DEVELOPMENT_WORKFLOW.md §4.1` 约定 IL 生成逻辑应归 `Old8Lang.Compiler`；现因 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` 仍在 Runtime 发射 IL 而暂留。
  - **待办**：随 `ClassInitRuntimeExtensions` 一起将契约 IL 发射与类型登记迁入 `Old8Lang.Compiler`，并同步更新三后端引用与架构测试。

## Todo 存量修复复验中发现（2026-12-21）

- [ ] **VM：返回嵌套闭包写回外层共享变量时运行期按 null 处理**
  - **来源**：T23 IL 嵌套块闭包验证使用的 `make(seed)` 双返回闭包探针（`outer <- make(0); first <- outer(); first()`）。
  - **现象**：解释器输出 `122232`；基线 IL 旧快照语义为 `112112`（随 T23 共享写回修复后 IL 亦为 `122232`）；VM 运行时报 `INVALID_OPERATION_ERROR 无法对类型 Null 和 Int 执行加法`（`state <- state + 1`）。已在基线 `deec2a8b` 上复现 VM 同样失败，属既有 VM 闭包写回缺口，未在本次 T23（IL）范围内顺手修改。
  - **待办**：排查 VM 返回的嵌套闭包在第二次调用外层闭包后捕获单元初始化/共享路径，补三模式回归。
- [ ] **PersistedIlCompiler / 持久化 ILVerify 既有缺口清单（54 个 Conformance IL 用例）**
  - **位置**：精确 CaseId 与失败原因见 `tests/Catalog/known-defects.json#persistedIlVerificationGaps` 与 `tests/Old8Lang.Tests.Conformance/Infrastructure/PersistedIlVerificationGaps.cs`。
  - **现状**：真实 `ILVerify` 已接入 `ConformanceHarness` 的 IL 后置校验，可持久化编译的 2,358 个 IL 用例零校验错误通过；其余 54 个用例因 PersistedIlCompiler 的 TypeBuilder 反射限制、泛型特化/DSL 模块导入映射、闭包/运算符发射或 extern P/Invoke 等既有缺口无法完成持久化校验，已按精确 CaseId 暂缓并在 `conformance_report`/默认门禁保留其余用例硬校验。
  - **待办**：按失败类型逐项修复持久化发射（优先：TypeBuilder 创建前反射、泛型构造/方法特化、模块/DSL 导入、`super` 调用与 `extern`），每修复一项删除对应精确 CaseId 并复跑完整门禁。
- [ ] **遗留跨模式回归测试中的笼统异常断言审计**
  - **来源**：P3-04 五维契约补强。
  - **现象**：测试代码中已无 `Assert.Throws<Exception>`；但 `tests/Old8Lang.Tests.Conformance/Language/Migrated/**` 与少数后端测试仍保留 80 处 `Assert.ThrowsAny<Exception>`（用于验证已知跨模式差异/崩溃修复），尚未逐项收敛到精确 `Old8Exception` 子类或 `ExpectError`。
  - **待办**：按“五维测试契约”逐文件替换为精确阶段/错误码/类型断言，并在 `scenario-catalog.json` 中同步场景维度。

## 治理剩余阶段待办（2026-12-21）

- [ ] **P4-03 `Old8Lang.Runtime/Compiler` 编译实现剥离与剩余纯语法 AST 下沉**
  - 现状：`Old8Lang.Runtime/Compiler` 仍有约 8,100 行（`LocalManager` 多 Partial、`GenericClassSpecializer`、`StandardLibraryILHelper`、`RuntimeGlobals` 等），且 `Old8Lang.Runtime/Execution` 中仍有 `ClassInitRuntimeExtensions` 发射 IL；需抽最小契约接口后迁回 `Old8Lang.Compiler`。
- [ ] **P4-04 `LanguageServer` 与 `Runtime/Semantic` 静态语义前端收敛**
  - 现状：`LanguageServer/Services/ReadOnlySemanticModelBuilder.cs`（1,746 行）、`BindingResolver.cs`（1,677 行）、`TypeResolver.cs`（1,303 行）仍独立于 `StaticSemanticFrontend`；需补齐跨端语义绑定一致性测试并逐步迁移。
- [ ] **P5-01 / P5-02 全仓 C# 14 风格与结构现代化**
  - 现状：`dotnet build` 仍输出 4,511 条存量 IDE/xUnit 风格告警（已登记 `WarningsNotAsErrors` 暂缓），集合表达式、空值模式、模式匹配、`field`、主构造函数、`extension(...)` 尚未批量迁移。
- [ ] **P5-04 全量 `WarningsAsErrors` 与 Rider `jb inspectcode` 终验**
  - 现状：`TreatWarningsAsErrors=true` 已启用，但为兼容存量风格告警保留 `WarningsNotAsErrors`；待 P5-01/02 清偿后移除白名单并执行 `dotnet build -warnaserror` 与 `jb inspectcode Old8Lang.slnx`。
