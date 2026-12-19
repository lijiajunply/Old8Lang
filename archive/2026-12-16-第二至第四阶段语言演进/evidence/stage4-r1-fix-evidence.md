# 第四阶段 R1 审核修复与语法迁移证据（2026-12-18）

审核报告：`changes/2026-12-16-第二至第四阶段语言演进/evidence/stage4-review-r1.md`
基线：`dd2397d10eee1fd009cecba0aa50c86598cac07b`（保留当前全部第四阶段未提交成果）

## 0. 执行约束

- 未编辑、暂存、回退、清理受保护文件 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md`；修复后按 `/tmp/old8-phase4.rDUPzu/files` 哈希复核一致（12 个保护文件）。
- 未调用其他代理/审核、未暂存/提交/推送/建分支/工作树/发布；未启动 agy。用户最新通知：后续审核全部由 Codex 主会话亲自进行，完成后停止写入并交 Codex。
- 历史失败日志、审核报告与归档目录保持原样；未做全局替换；受保护 `Docs/examples/*` 中的旧复合赋值拼写保持未修改，作为真实冲突记录在本文件与 test.md。

## 1. 逐项修复证据

### P0-1 4.5 Let/Also 宿主隔离与正式按需入口
- 根因：解释器/IL 扩展声明写入进程级 `InstanceMethodRegistry.Instance` 且无自动清理；无官方模块入口。
- 修复：
  - 新增会话级 `ExtensionMethodScope` 与统一解析器 `ScopedInstanceMethodResolver`（`Old8Lang.Runtime/InstanceMethods/Core/ExtensionMethodScope.cs`）：原生/内置优先、会话扩展兜底。
  - `VariateManager.Extensions` 会话作用域随克隆/模块执行管理器共享引用（`VariateManager.CloneInternal`、`ModuleSystemService.CreateIsolatedModuleManager`、`Compiler.PreRegisterImportedExtensionDeclarationsCore` 模块管理器）。
  - 解释器 `VisitExtensionDeclaration` 改写入 `manager.Extensions`；Instance/AnyLangValue/Dictionary/InstanceMethodTypeResolver/IlNativeCollectionBridge/DotOperatorILHelper 全部改用统一解析器并传入会话作用域；VM 保持每实例私有扩展表。
  - 新增语言源码型标准库模块描述支持：`StandardLibraryModuleDescriptor.SourceCode`、`StandardLibraryInfo.FromSource`、`StandardLibraryCatalog` 注册与比较、`StandardLibraryLoader.ExecuteSourceModule`；`OfficialModules` 注册官方 `"Scope"` 模块（`extension object { Let/Also }`），解释器标准库导入、IL 编译预注册与 VM 扩展预处理/运行时导入均已接入。
- 回归：
  - `Stage4ScopeExtensionsCrossModeTests` 4 facts（含 `ImportedExtension_DoesNotLeakToAnotherSessionOrUnimportedScript_AllModes` 三端同进程隔离、`OfficialScopeModule_OnDemandImport_AllModes` 官方模块导入与未导入拒绝）。
  - `ExtensionMethodPrecedenceTests` 3 facts 改为无手动清理的会话隔离断言，确认进程级注册表不含脚本扩展。
  - Backends 定向：Stage4ScopeExtensions 4/4、ExtensionMethodPrecedence 3/3、扩展约束/await 位置/Stage2 57/57 通过。

### P0-2 4.3 await using 真实暂缓与 Parser 生命周期/异常局部/async 上下文
- 核验：VM 每 `async func` 调用创建 worker 线程，`OpCode.Await` 同步阻塞；`finally` 内 `await` 经自定义 finally 循环执行，无法在不改造 VM 状态机/不出现阻塞的情况下实现与 IL 一致的无阻塞挂起恢复；按用户约束“不能提供一致行为就按 plan 真实暂缓并说明”“不扩成独立 VM 提速任务”，选择真实暂缓。
- 修复：
  - `StatementParser.SpecialStatements.cs` 删除 `LowerAwaitUsing` 与合成资源/异常变量降级；`await using` 在解析期明确拒绝（保留 defer/match guard/catch filter 的更具体拒绝诊断），提示使用显式 `try/finally` + `await 资源.DisposeAsync()`。
  - 移除 `ResultPrelude.__Old8AwaitUsingRelease`、`UsesAwaitUsing`、`includeAwaitUsingRelease` 注入路径与 `LangInterpreter` 调用参数；不存在 `CatchBindingKind.Omitted` 覆写用户 `exception` 局部的降级路径、AST 节点身份破坏或 async 上下文歧义。
- 文档/计划同步：`design.md` 追加 R1 决定；`MODE_SUPPORT.md` 第 5/已知限制标明暂缓；`API_REFERENCE.md` §5 提示显式回退；`Old8Lang_Grammar.md` §5.4.6 说明未发布；`CHANGELOG.md` 记录暂缓。
- 回归：
  - `AwaitUsingCrossModeTests` 重写为 7 facts：4 类语法解析期三端拒绝、defer 内拒绝、显式 `try/finally` 挂起顺序/退出路径、失败矩阵（主体失败/清理失败/主异常保留与 stderr 清理诊断）。
  - 正式语料改写为显式回退范例：`e3_async_release_exit_paths.old8`（`STAGE4-E3-RELEASE-EXIT-PATHS`）、`e3_async_release_failures.old8`（`STAGE4-E3-RELEASE-FAILURES`）、`e3_async_release_nested.old8`（`STAGE4-E3-RELEASE-NESTED`）；`scenario_async_loading.old8` 改用显式释放；三端 CLI 实测 `-f/-il/-vm` 均 rc=0 且输出预期一致。

### P0-3 权威文档与 Catalog（7 份）
- `Docs/Old8Lang_Grammar.md`：§2.4 union 上下文关键字、§4.9.2 union 标签模式（10 类）、§5.4.6 await using 暂缓说明、§5.7.8 扩展会话作用域与 Scope、§5.7.11 union 声明/泛型/JSON/诊断、§5.13 Scope 导入、§6.4 匿名联合与命名 union 区分。
- `Docs/Old8Lang.ebnf`：新增 `unionDeclaration`/`unionTag`/`unionPattern`；`usingStatement` 注释暂缓；上下文关键字注释含 union；复合赋值迁移新拼写。
- `Docs/API_REFERENCE.md`：新增 §2.10 全局 `CaptureAsync`、§3.13 Result 值/捕获边界、§3.14 不可变集合、§3.15 Let/Also、§4.13 Scope；列表/字典方法索引与 §5 资源管理补充说明。
- `Docs/MODE_SUPPORT.md`：运算符/union 模式/await using 暂缓/扩展会话作用域/union 声明与静态诊断/Scope 模块/Result/不可变集合/Let-Also 行；已知限制补充第四阶段边界（4.3 暂缓、4.4 后缀传播暂缓、受保护示例冲突等）。
- `Docs/CHANGELOG.md`：新增 2026-12-18 第四阶段条目（仅语法/API 精简记录）并更新复合赋值拼写迁移。
- `tests/Catalog/syntax-catalog.json`：新增 `SYN-OP-009`、`SYN-OOP-011`（69 features）；`api-catalog.json`：新增 18 条（ToImmutableList/ToImmutableDictionary/SetItem×2/Result 方法×10/CaptureAsync/Result.Capture/Let/Also，860 entries）；重跑 `ScenarioInventoryTests` + `update_scenario_catalog.py` 生成 `scenario-catalog.json`（929 entries / uncoveredScenarios 0）；`refresh_resource_index.py` 更新资源索引（removedTargets 列出 3 个旧 E3 文件，新增 3 个新文件），`check_layout.py` 通过。

### P1-1 4.1 泛型 union 持久化与标签类型替换
- 修复：`ClassMetadata.WriteTo/ReadFrom` 2.2 union 元数据显式持久化 `UnionTypeArguments`（按声明顺序）；`BytecodeVisitor.Generics.cs` `ToUnionTagMetadata(tags, typeMapping)` 对特化标签字段类型执行 `ReplaceTypeParameters`；`BytecodeFile.ReadFrom` 读取新字段。
- 测试：`VMBytecodeSerializationTests.UnionMetadata_RoundTripsThroughVersion22BytecodeAndExecutes` 断言 `LoadState$string` 的 `UnionTypeArguments=["string"]`、`Done` 字段类型 `string`，覆盖显式 `case LoadState<string>.Done(v)`、错误泛型不匹配、JsonSerialize/严格 JsonDeserializeRecord 往返与错误类型；更新降级 helper trailer 长度；`Version21Reader_RejectsVersion22UnionClassPayload` 更名 `TamperedVersion21HeaderOnVersion22UnionPayload_IsRejected`；新增 `UnknownFutureVersionHeader_IsRejectedWithVersionMessage`；`test.md` 区分新读旧、未知高版本拒绝、篡改头拒绝。
- 验证：VMBytecodeSerializationTests 59/59 通过。

### P1-2 4.2 Result 可恢复错误捕获与真实取消
- 修复：`ResultPrelude.cs` Capture/CaptureAsync 捕获条件显式不转换 `OperationCancelledError`/`OutOfMemoryError`/`RecursionError`/`StackOverflowError`/`InternalError`/`SystemExit`/`ProcessExit`；VM `StartAsyncFunctionTask` worker 线程进入 `BeginHostScope()`，使跨异步业务/内部错误保留原类型而非压成 `CustomError`。
- 回归：`Stage4ResultCrossModeTests` 新增 `CaptureAndCaptureAsync_InternalFaultsAndRealCancellation_AllModes`：自定义 `class InternalError : RuntimeError` 同步/异步捕获继续抛出原类型；真实 `CancellationTokenSource` + `cts.CancelAfter(10)` 取消 `Task.Retry` 工厂中的 `Task.Delay`，`CaptureAsync` 不吞 `OperationCancelledError`；三端通过。`e2_result_capture.old8` 正式语料与 manifest 期望同步扩展并三端验证。

### P1-3 4.6 VM 冻结集合对象/null 保真与错误一致
- 修复：`ListAddMethod.ExecuteInVMInternal` 元素统一 `IlValueBridge.Wrap(arguments[0])`；`DictTryAddMethod`/`DictTryRemoveMethod`/`ListAddListMethod` 的 `ExecuteInVMInternal` 补齐 `DictionaryLangValue`/`ListLangValue` 分支并调用 `EnsureMutable`（与解释器/IL 统一 `InvalidOperationError`）；VM `VirtualMachine.Helpers.Comparison.Equals` 将 `NullLangValue` 与 `VmValue.Null` 等价。
- 回归：`Stage4ImmutableCollectionsCrossModeTests.FrozenAddObjectNullAndDestructiveMethods_ErrorsAndValues_AllModes` 覆盖 `frozen.Add(obj)`/`Add(null)` 保留对象/null、`AddList`/`TryAdd`/`TryRemove` 冻结错误 `InvalidOperationError` 及可变字典正常行为；三端通过。

### P2-1 4.1 union 不可达规则与 LSP 关键字
- 修复：`StaticSemanticAnalyzer.Checks.cs` 抽出 `UnionPatternMatchesDeclaration`（声明身份与泛型实参匹配）；前序无守卫全覆盖标签后的同标签后续分支（含守卫/字面量/部分负载）统一报 `O8-UNR-001`。测试 `Stage4UnionSemanticsTests` 新增 `E1_GuardedOrPartialSameTagAfterUnguardedFullTag_ReportsUnreachable`（守卫/部分负载不可达、泛型不匹配不误报不可达），Runtime 7/7 通过。
- LSP：`SymbolInfo.IsUnion`；`SymbolTableBuilder` union 符号类型/标签成员与隐藏内部字段过滤；`ContextualKeywordUsageAnalyzer` 标记 union 声明 token；`ContextualKeywordCompletionFilter` 顶层语句位置提供 union 补全、union 体按类作用域；`CompletionHandler` union 详情文本。新增测试覆盖 union 关键字补全上下文、语义高亮（普通同名 `union <- 1` 不高亮）、`State.` 标签成员补全、声明/构造/模式/类型位置重命名（5 处编辑）。LanguageServer 定向 13/13 通过。

### P2-2 4.6 分配成本测量剥离与报告过期状态
- 修复：`RandomUpdates_OldSnapshotsAllocationAndQueryCost_Reported` 将对照数组/字典、期望历史、快照引用数组、`IntLangValue`/`StringLangValue` 键值参数全部移到统计区间外，测量区间仅执行不可变更新与引用写入；查询键对象预创建。新数据：List `immutableAllocPerUpdate=1081`（基线 217）、Dictionary `12768`（基线 1784），更新 `test.md` §9 并作废旧含对照开销的 `1398/14702`；更正 `test.md` 第 98 行过期批次状态与 §4/§5/§6/§7/§8/§11 历史表述。

### 追加授权：六种复合赋值尾部 `-` 迁移
- 词法：`LangToken.cs` 六种 token 改识别 `??<-`/`+<-`/`-<-`/`*<-`/`/<-`/`%<-`，`LangTokenType` 数值不变；将六种复合赋值加入负数数字面量前缀上下文，支持 `a+<--1`、`a-<--1`、`a ??<- -1` 等紧接负数；旧拼写词法化为 `??` + `<` 等并在解析期拒绝。
- 测试/语料：`CompoundAssignmentAndSafeIndexParserTests` 重写覆盖最长匹配、旧拼写拒绝、空格/紧接负数边界、可写目标、安全访问/三元/换行；`Stage4CompoundAssignmentMigrationCrossModeTests` 覆盖三模式求值、负数边界、成员/索引单次求值、旧拼写三端拒绝；Conformance 正式语料 `compound_assignment.old8`、`errors/compound_*.old8`、`baseline_2_0/writable_target.old8`、`stage_2/b1_properties_const.old8` 与 `Stage2SemanticsTests` 迁移；三端 CLI 抽验 rc=0（完成标记一致）。
- 文档：Grammar/EBNF/MODE_SUPPORT/CHANGELOG 更新新拼写；`design.md` 4.4 证据与 `test.md` 4.4 证据更新为新最长匹配事实；4.4 后缀 `?` 传播继续仅评审暂缓。受保护 `Docs/examples/*` 旧拼写未改，作为真实冲突报告。

## 2. 自测命令与结果（本地合成）

- Parser 全量：`dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release` → 1370/1370 通过。
- Runtime union 语义：`Stage4UnionSemanticsTests` → 7/7 通过。
- Backends Stage4/扩展/await 位置/Stage2 定向：`--filter "FullyQualifiedName~Stage4|FullyQualifiedName~ExtensionMethod|FullyQualifiedName~GenericExtensionConstraint|FullyQualifiedName~UserClassExtension|FullyQualifiedName~AwaitPlacement|FullyQualifiedName~Stage2Semantics"` → 104/104 通过（`logs/stage4-r1-targeted.log`，EXIT=0）。
- Backends 字节码序列化：`VMBytecodeSerializationTests` → 59/59 通过（含于第一轮门禁 Backends 2780 通过）。
- LanguageServer 上下文关键字/union：`ContextualKeywordLanguageServerTests` → 13/13 通过。
- 架构边界：`dotnet test tests/Old8Lang.Tests.Integration ... --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` → 74/74 通过。
- 资源/布局：`refresh_resource_index.py --check` 退出 0（资源索引校验通过：1412 个文件），`check_layout.py` 退出 0（`logs/stage4-r1-index-checks.log`）；`ScenarioInventoryTests` 1/1 通过，`update_scenario_catalog.py` 退出 0（929 entries / uncoveredScenarios 0）。
- 正式语料四级顺序：14 个 `stage_4/*` 入口 × `-s/-f/-il/-vm` 全部 rc=0、ok=yes，`ALL_STAGE4_ORDERED_OK`（`logs/stage4-r1-ordered-corpus.log`，EXIT=0），覆盖 4.1–4.6 与三个贯穿场景。

## 3. 最终默认七项目门禁

- 命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
- 最终有效日志：`logs/stage4-r1-final-gate-2.log`，`START_UTC=2026-12-18T13:36:54Z`，`END_UTC=2026-12-18T13:40:55Z`，**EXIT_CODE=0**；构建 0 警告 / 0 错误。
- 产物：`tests/artifacts/20261218T133654Z-0921e0c6/`，runId `20261218T133654Z-0921e0c6`，`profile: default`、`gate: pr`、`platform: darwin-arm64`，失败/已知失败/基础设施错误列表为空。
- 计数：Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2780/2782（2 既有跳过）、Libraries 170/170、LanguageServer 762/762、Integration 465/465；合计 **7236 总计 / 7234 通过 / 2 跳过 / 0 失败**。
- 过程记录：`logs/stage4-r1-final-gate.log`（runId `20261218T133233Z-40c92e89`，EXIT=1）仅失败 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero` 的 retainExit（第 305 行期望 0 实得 1），单独重跑通过，属并发/GC 时序抖动；未修改测试绕过，按正常默认完整门禁重跑通过。更早诊断门禁 `logs/stage4-r1-gate-1.log`（runId `20261218T132714Z-de010f86`，EXIT=0）仅用于诊断，不作为最终有效门禁。

## 4. 明确边界与真实冲突

- 4.3 `await using` 未发布（按 plan 真实暂缓，不采用同步阻塞/解释回退）；显式 `try/finally` + `await DisposeAsync()` 回退已三端验证。
- 4.4 后缀 `?` 传播仍仅评审暂缓；6 种复合赋值迁移已完成。
- VM 异步仍为既有 worker 线程/阻塞 `OpCode.Await` 模型，本次只修复其 worker 宿主作用域错误透传；未改造成 VM 异步状态机，不作为独立 VM 提速交付。
- 桌面 IDE / VS Code 扩展宿主窗口 UI 未实机验证；性能/环境档未运行；分配/查询时间为本机单次测量。
- `Docs/examples/*` 受保护未修改，其中旧复合赋值拼写与新语法不一致作为真实冲突；任何测试/迁移重写工具若遇到受保护路径应跳过写入（本批迁移脚本按白名单排除）。
