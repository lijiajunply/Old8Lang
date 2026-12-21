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
  - 现状：已迁出 `PostfixUpdateRuntime`、`IlFunctionProfiler`、`AsyncAwaitRuntimeHelpers` 以及 `AwaitExpressionCompilerExtensions`、`LangIdCompilerHelper`、`ForInElementConverter`、`SwitchStatementRuntimeExtensions`、`ForInStatementCompilerExtensions`、`AsyncForInStatementCompilerExtensions` 到 `Old8Lang.Compiler`；`Old8Lang.Runtime/Compiler` 仍有约 7,973 行（`LocalManager` 多 Partial、`GenericClassSpecializer`、`StandardLibraryILHelper`、`RuntimeGlobals` 等），这些类型仍出现在 `IInstanceMethod`/全局函数/类型推断/运行时扩展的公开签名中，`Old8Lang.Runtime/Execution` 中仍有 `ClassInitRuntimeExtensions` 发射 IL；需先抽最小 IL 契约接口再继续迁回。
- [ ] **P4-04 `LanguageServer` 与 `Runtime/Semantic` 静态语义前端收敛**
  - 现状：`DocumentManager` 正常解析与 `TryRecoverSymbolsOnSyntaxError` 恢复路径、`CompletionRecovery`、`WorkspaceIndex.BuildIndexedFile`、`ExtractFunctionAnalyzer` 已统一消费共享 `StaticSemanticFrontend.Tokenize`/`ParseOrThrow`；新增 `ReadOnlySemanticModelTests` 正常路径与语法错误恢复路径一致性测试；`Stage3SemanticService`/`ReadOnlySemanticModelBuilder` 已消费共享 `StaticSemanticAnalysis`，但 `LanguageServer/Services/ReadOnlySemanticModelBuilder.cs`（1,746 行）、`BindingResolver.cs`（1,677 行）、`TypeResolver.cs`（1,303 行）仍维护独立语义绑定/类型推断层，待逐步迁移。
- [ ] **P5-02 余量：剩余扩展方法按模块迁移 `extension(...)` 与边缘字段核对**
  - 已批量把全部简单属性支撑字段迁移为 C# 14 `field`、代表扩展类迁移为 `extension(...)` 并新增简单 DTO 主构造函数；剩余 `ShortcutModels` 等边缘模式与多接收者扩展类按模块增量迁移即可。
- [ ] **Rider `inspectcode` 存量告警清偿（P5-04 后续）**
  - 已完成 `TreatWarningsAsErrors=true` 且移除 `WarningsNotAsErrors`，`dotnet build Old8Lang.slnx --configuration Release -warnaserror` 0 警告 0 错误；已安装 `JetBrains.ReSharper.GlobalTools` 2026.3.2 并运行 `jb inspectcode Old8Lang.slnx`，原始报告归档于 `changes/2026-12-21-工程规范与测试门禁治理/inspectcode-report.txt`。
  - 现状：Rider 报告共 14,827 项（C# warning 7,368、note 7,422），高频项为 `RedundantUsingDirective` 1,809、`InconsistentNaming` 1,331、`MemberCanBePrivate` 1,216、`UnusedMember` 1,103、`RedundantNameQualifier` 1,091、`CheckNamespace` 1,011 等风格/命名/可见性建议；待按模块分批启用更高规则等级并逐步清偿，避免与运行时语义改动混批。
