# 第四阶段（4.1–4.6）独立只读审核报告（R1）

- **审核日期**：2026-12-18
- **审核基线**：`master` `dd2397d10eee1fd009cecba0aa50c86598cac07b`
- **审核范围**：相对基线的全部第四阶段源码、测试、未跟踪文件、`changes/2026-12-16-第二至第四阶段语言演进/{spec,design,plan,task,test}.md`、`evidence/stage4-conformance-crash.md` 及默认门禁产物 `tests/artifacts/20261218T121940Z-256b13ac/`
- **保护文件核对**：`Docs/README.md`、`Docs/examples/*`（含用户删除与未跟踪文件）、`changes/Todo.md` 已完全排除且未触碰；本审核为纯只读，仅写入本报告文件，未修改源码/测试/计划，未暂存/提交/推送/切分支/建工作树/委派其他代理。

---

## 1. 审核结论

**结论：有条件退回修复（Reject / Request Changes）——发现 3 项 P0 阻断问题、3 项 P1 高优问题、2 项 P2 中低优问题。**

- **门禁与崩溃根因核验成立**：默认七项目门禁 `runId 20261218T121940Z-256b13ac` 产物真实、完整且晚于最后一次源码修改；Conformance testhost 的 `SIGSEGV (0x2a)` 崩溃根因（IL 对象解构值类型未装箱存入 `object` 局部）及修复成立。
- **4.4 评审结论符合预期（叠加新语法变更后须重验）**：当前基线中后缀 `?` 传播按 `design.md §3` 暂缓发布，旧 `?`/`?.`/`?[`/`??`/`??<` 最长匹配与三元语义保留，显式展开三端通过，不要求发布歧义语法。因用户在本轮审核期间追加授权六种复合赋值符号统一加尾部 `-`（`??<`→`??<-` 等，详见 §4），4.4 中关于 `??<-` 词法最长匹配的结论需随本次迁移一并重验；**4.4 后缀 `?` 传播本身仍仅评审、继续暂缓，不因本次赋值符号更正自动发布**。
- **阻断放行的核心原因**：
  1. **P0-1（4.5 扩展进程级注册泄漏）**：解释器/IL 的 `Let`/`Also` 写入进程级单例 `InstanceMethodRegistry.Instance` 且无自动作用域清理，跨脚本/同进程全局污染；且无官方模块供真实用户按需导入。
  2. **P0-2（4.3 VM worker 阻塞约束 + Parser 降级语义缺口）**：VM 沿用每调用新建 OS 线程 + `OpCode.Await` 同步阻塞等待，且 Parser 降级调用 `async func __Old8AwaitUsingRelease` 叠加双层线程阻塞，同时存在合成 `CatchBindingKind.Omitted` 覆写用户 `exception` 局部、销毁 AST 节点身份、未校验 async 上下文等清理语义缺陷。
  3. **P0-3（用户文档与 Catalog 完整缺口）**：`Docs/Old8Lang_Grammar.md`、`Docs/Old8Lang.ebnf`、`Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`、`tests/Catalog/syntax-catalog.json`、`tests/Catalog/api-catalog.json` 共 7 份权威文档/清单对第四阶段全部新增语法与 API 为 0 更新。

---

## 2. Qoder 门禁产物与崩溃根因修复核验

### 2.1 默认七项目门禁 `20261218T121940Z-256b13ac` 核验（成立）

核对 `tests/artifacts/20261218T121940Z-256b13ac/summary.json` 与 `run-plan.json`：

- `gitHead`：`dd2397d10eee1fd009cecba0aa50c86598cac07b`
- 运行参数：`profile: default`、`gate: pr`、`configuration: Release`、`platform: darwin-arm64`、`runsettings: tests/RunSettings/default.runsettings`、`environment: []`（无 `DOTNET_TieredPGO=0` 或临时 runtime 覆盖）。
- 时间顺序：全部修改源码最新 mtime 为 `2026-12-18T20:16:57+08:00`（`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs`），门禁创建于 `2026-12-18T12:19:40Z`（`20:19:40+08:00`）、完成于 `12:23:32Z`（`20:23:32+08:00`），源码在门禁后无变更。
- 分项计数与 `test.md` 一致：Parser `1337/1337`、Conformance `1279/1279`（完整 123 入口 manifest，含 14 个 `STAGE4-*` 入口）、Runtime `407/407`、Backends `2766 passed / 2 pre-existing skipped / 2768 total`、Libraries `170/170`、LanguageServer `758/758`、Integration `465/465`；总计 **7182 通过、2 跳过、0 失败**，`failures`/`knownFailures`/`infrastructureErrors`/`emptyProjects` 均为空，退出码 `0`。

### 2.2 Conformance testhost 崩溃根因修复核验（成立）

核对 `evidence/stage4-conformance-crash.md` 与 `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs:2372-2382`：

- 原代码在 IL 对象解构（如 `{name: q} <- 42`）中直接将 `node.Value.Accept(this)` 存入 `typeof(object)` 局部并传入 `ObjectDestructuringRuntime.GetField(object?, string)`，未对值类型执行 `OpCodes.Box`，产生非法栈/局部类型（原始整数 `0x2a` 被当作对象指针）。在 .NET 默认动态 PGO 下，`TryGetRecordField` 插桩调用 `JIT_ClassProfile32` 解引用 `0x2a` 导致 `SIGSEGV`。
- 修复代码在 `Stloc` 前推断 `objectValueType` 并在 `objectValueType.IsValueType` 时发射 `OpCodes.Box`，与同文件数组解构路径一致，属于真实 IL 合法性根因修复，未采用关闭 PGO 或缩减 manifest 绕过。

---

## 3. 分严重度问题清单

### P0 · 阻断项（必须修复）

#### [P0-1] 4.5 `Let`/`Also` 在解释器与 IL 模式存在进程级注册泄漏，不满足按需导入隔离与不污染全局要求

- **文件与行号**：
  - `tests/Old8Lang.Tests.Backends/Stage4/Stage4ScopeExtensionsCrossModeTests.cs:83, 105, 123, 214, 223, 232`
  - `tests/TestFiles/Conformance/stage_4/e4_scope_extensions.old8`
  - `tests/TestFiles/Conformance/stage_4/lib/scope_ext.old8:1-10`
  - `Old8Lang.Runtime/InstanceMethods/Core/InstanceMethodRegistry.cs`（解释器/IL 共用的进程级单例注册表）
- **复现与证据**：
  1. 在同一进程中先以解释器或 IL 模式运行 `tests/TestFiles/Conformance/stage_4/e4_scope_extensions.old8`（含 `import "./lib/scope_ext.old8"`），再运行未导入 `scope_ext.old8` 的脚本 `PrintLine(4.Let((x) -> x + 1).ToStr())`。
  2. 第二份未导入脚本会直接成功输出 `5`，而非报方法未找到错误。
  3. 单元测试 `Stage4ScopeExtensionsCrossModeTests.WithoutImport_LetAndAlsoAreUnavailable_AllModes` 仅因为测试自身在每次断言前手动执行 `InstanceMethodRegistry.Instance.UnregisterExtensionMethods(typeof(object))` 才得以通过；真实运行与 `Conformance` 语料执行后并无任何清理。
  4. 此外，当前仓库中除测试语料目录 `tests/TestFiles/Conformance/stage_4/lib/scope_ext.old8` 外，没有任何官方模块（`Old8Lang.Modules.Official` / `Old8LangLib`）暴露可供用户按需导入的 `Let`/`Also` 模块。
- **影响**：
  - 直接违背 `plan.md:62`（“验证不污染项目全局成员”）与第四阶段按需隔离验收要求；在多脚本宿主、LSP 进程、长生命周期服务或并行测试中，任意一次 `extension object` 导入都会永久污染全进程所有对象的方法解析。
- **修复建议**：
  - 将用户脚本/模块声明的扩展方法从进程级单例 `InstanceMethodRegistry.Instance` 解耦为**按会话/作用域或模块导入表隔离**（参考 VM 已实现的每实例 `_vmClassExtensionMethods` 表），确保未导入扩展模块的脚本在同一进程内不可见 `Let`/`Also`。
  - 若面向用户交付按需 `Let`/`Also`，应在官方模块目录提供正式模块入口并补齐跨脚本同进程不手动 `Unregister` 的隔离回归测试。

---

#### [P0-2] 4.3 `await using` 存在 VM/解释器 worker 线程同步阻塞约束与 Parser 降级资源清理语义缺口

- **文件与行号**：
  - VM 阻塞路径：`Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs:764-811`（`StartAsyncFunctionTask` 每调用新建 `new Thread`）、`Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Async.cs:188-232`（`OpCode.Await` 调用阻塞的 `taskValue.Await()` / `vmThreadValue.Join()` / `task.GetAwaiter().GetResult()`）
  - 解释器同类路径：`Old8Lang.Runtime/AST/Expression/Value/Async/AsyncFuncLangValue.cs:102-120`
  - Parser 降级：`Old8Lang.Syntax/LangParser/Parsers/StatementParser.SpecialStatements.cs:126-246`（`ParseUsingStatement`、`LowerAwaitUsing`）
  - 合成释放函数：`Old8Lang.Runtime/Execution/ResultPrelude.cs:153-178`（`__Old8AwaitUsingRelease`）
  - 捕获绑定名：`Old8Lang.Syntax/AST/Statements/CatchClause.cs:55`（`CatchBindingKind.Omitted => "exception"`）
- **复现与证据**：
  1. **VM worker 同步阻塞与双层线程开销**：
     - IL 后端通过 `AsyncTaskMethodBuilder<object>` + `AwaitUnsafeOnCompleted` 实现了真实无阻塞状态机挂起；
     - 但 VM 后端无异步状态机挂起/恢复机制，`StartAsyncFunctionTask` 为每个 `async func` 创建独立后台 OS 线程，并在 `OpCode.Await` 中同步阻塞该线程直到任务完成。
     - 由于 `LowerAwaitUsing` 将清理降级为 `await __Old8AwaitUsingRelease(resource, primary)`，而 `__Old8AwaitUsingRelease` 本身又是一个 `async func`，因此每次离开 `await using` 时，VM（及解释器）都会在现有阻塞的 worker 线程之外**再创建一个新的 OS 线程**执行 `__Old8AwaitUsingRelease`，再在该线程中阻塞等待 `DisposeAsync()`；嵌套 `await using` 会产生线性叠加的阻塞 OS 线程。这与 `design.md:294`（“VM 挂起后恢复同一个清理进度……不得采用同步 Wait 伪装异步释放”）存在明确偏差。
  2. **Parser 降级覆写用户同名变量 `exception`**：
     - `StatementParser.SpecialStatements.cs:207-222` 为 `await using` 生成 `CatchBindingKind.Omitted` 的 `catch` 块并执行 `throw exception`；在 `CatchClause.cs:55` 中该绑定名固定为 `"exception"`。
     - 当外层函数已定义局部变量 `exception`（如 `exception <- "keep"`），且内层 `await using` 体内抛错并由外层 `try` 捕获时，IL/VM 共用函数局部变量表会导致用户变量 `exception` 被合成 `catch` 静默覆写。
  3. **Parser 降级破坏 AST 节点身份与静态分析可见性**：
     - Parser 直接销毁 `await using` 为普通 `BlockStatement` + `TryStatement` + 合成变量 `__old8_await_using_resource_N`/`__old8_await_using_primary_N` + 未带类型注解的 `__Old8AwaitUsingRelease(resource, primary)`，导致 `StaticSemanticAnalyzer`、`LanguageServer`、AST Golden 及诊断定位均无法区分真实 `await using` 语句与手写 `try/finally`。
  4. **未校验 async 上下文与清理诊断附着缺口**：
     - `ParseUsingStatement(isAwait: true)`（`StatementParser.SpecialStatements.cs:130-150`）仅拦截 `defer`/`match guard`/`catch filter`，未校验是否在允许 `await` 的上下文（普通同步 `func` 内使用 `await using` 缺少明确解析期/语义期诊断）。
     - `ResultPrelude.cs:173` 在主异常存在且清理失败时仅输出 `Error("await using 清理失败: ", __old8_au_error)` 到 stderr，未将清理失败附着至主异常对象；且 `DisposeAsync()` 返回 `null` 或非任务对象时缺乏面向异步资源协议的明确诊断。
- **影响**：
  - 高并发或深嵌套 `await using` 在 VM/解释器下消耗大量阻塞 OS 线程；用户函数内存在 `exception` 变量时发生数据污染；严格静态检查与 LSP 失去语法级可见性。
- **修复建议**：
  - 将 `await using` 保留为独立 AST 语义节点（例如 `UsingStatement` 增加 `IsAwait` 属性），在 Parser 检查允许 `await` 的上下文，由三后端各自处理释放流程，使用不冲突的内部槽位（而非 `CatchBindingKind.Omitted` 的 `"exception"` 名），并避免把清理包装成额外 `async func` 造成二次线程分配。
  - 若本阶段暂不将 VM `OpCode.Await` 改造为真正无线程阻塞的协程/状态机，必须在方案与文档中由产品/架构显式签核该架构限制，并不得将其表述为已完成无阻塞 VM 状态机挂起。

---

#### [P0-3] 用户 API/语法文档与测试 Catalog（7 份文件）完全缺失第四阶段条目

- **文件与行号**：
  - `Docs/Old8Lang_Grammar.md`（相对基线 0 行变更）
  - `Docs/Old8Lang.ebnf`（相对基线 0 行变更）
  - `Docs/API_REFERENCE.md`（相对基线 0 行变更）
  - `Docs/MODE_SUPPORT.md`（相对基线 0 行变更）
  - `Docs/CHANGELOG.md`（相对基线 0 行变更）
  - `tests/Catalog/syntax-catalog.json`（相对基线 0 行变更）
  - `tests/Catalog/api-catalog.json`（相对基线 0 行变更）
- **复现与证据**：
  - 执行 `git diff dd2397d10eee1fd009cecba0aa50c86598cac07b -- Docs/Old8Lang_Grammar.md Docs/Old8Lang.ebnf Docs/API_REFERENCE.md Docs/MODE_SUPPORT.md Docs/CHANGELOG.md tests/Catalog/syntax-catalog.json tests/Catalog/api-catalog.json` 输出为空。
  - 在 `Docs/`、`syntax-catalog.json`、`api-catalog.json` 中检索 `ToImmutableList`、`ToImmutableDictionary`、`CaptureAsync`、`await using`、`SetItem` 均为 0 命中。
  - 另：`Result.Capture(action)` 为静态方法，而异步版本 `CaptureAsync(action)`（`ResultPrelude.cs:141`）为顶层全局函数，入口形态不对称且无任何文档说明。
- **影响**：
  - 违反 `AGENTS.md`、`task.md:86` 与 `test.md:30, 91` 的交付硬约束；用户与外部工具无法查到第四阶段全部公开语法、API 签名、三模式支持边界与行为差异。
- **修复建议**：
  - 同步补齐上述 5 份 `Docs/` 文档（遵循 `CHANGELOG` 只写精简语法与 API 变更原则）和 2 份 `Catalog` 清单，并重跑 `update_scenario_catalog.py` 与 `ScenarioInventoryTests`。
  - 评审是否同时提供 `Result.CaptureAsync` 以与 `Result.Capture` 保持 API 命名与调用形式一致（符合 `AGENTS.md` 硬规则 11），并在 `API_REFERENCE.md` 明确说明。

---

### P1 · 高优缺陷（功能/兼容/跨模式一致性）

#### [P1-1] 4.1 VM 字节码 v2.2 未持久化 `UnionTypeArguments` 且特化类未替换 `UnionTags` 泛型类型参数；“旧读新”测试表述失准

- **文件与行号**：
  - `Old8Lang.Runtime/Bytecode/Metadata/ClassMetadata.cs:315-316, 399-405, 497-505`
  - `Old8Lang.Runtime/Bytecode/BytecodeFile.cs:275-281`
  - `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Generics.cs:169-173, 303-312`
  - `tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/VMBytecodeSerializationTests.cs:458-498, 525-618`
  - `changes/2026-12-16-第二至第四阶段语言演进/test.md:1148`
- **复现与证据**：
  1. `BytecodeVisitor.Generics.cs:173` 在编译泛型 union 特化类时写入 `unionTypeArguments`，但 `ClassMetadata.WriteTo`（line 399-405）与 `ReadFrom`（line 497-505）均未序列化该列表，`BytecodeFile.ReadFrom`（line 275-281）也未重建。
     - 复现：将含 `s <- LoadState<string>.Done("x")` 与 `switch s { case LoadState<string>.Done(v) -> ... }` 的代码编译为 `.o8c`、序列化并反序列化执行，加载后 `loadedClass.UnionTypeArguments` 为空，`UnionRuntime.TypeArgumentsMatch(["string"], [])` 返回 `false`，导致匹配失败。现有 `UnionMetadata_RoundTripsThroughVersion22BytecodeAndExecutes`（line 473）仅写无类型实参的 `case LoadState.Done(v)`，未覆盖此路径。
  2. `BytecodeVisitor.Generics.cs:169-170` 生成特化类时调用 `ToUnionTagMetadata(typeTemplate.UnionTags)` 未执行 `ReplaceTypeParameters(field.Type, typeMapping)`（与紧邻 line 167 的 `RecordFields` 做法不一致），导致特化后标签负载字段类型名仍为未替换的 `"T"` 而非具体类型，削弱 JSON 严格类型反序列化校验。
  3. `VMBytecodeSerializationTests.cs:601-618`（`Version21Reader_RejectsVersion22UnionClassPayload`）是将 v2.2 字节数组的头版本改成 `2.1` 后交给 v2.2 `BytecodeFile.ReadFrom` 解析，靠流偏移错位触发 `Assert.ThrowsAny<Exception>`，并非真实旧版读取器按版本号拒绝；同时 `test.md:1148` 把“v2.2 读取器读取合成降级 v2.1 载荷（新读旧）”错写为“合成 v2.1 读者可读降级 v2.2 类负载”。
- **影响**：
  - 泛型 union 经过 VM `.o8c` 持久化分发后，带显式泛型实参的 `switch` 模式匹配失效，破坏跨模式与持久化一致性。
- **修复建议**：
  - 在 `ClassMetadata` 持久化中保存（或于 `BytecodeFile.ReadFrom` 从 `GenericTypeMapping` 按声明参数序可靠恢复）`UnionTypeArguments`，并在 `ToUnionTagMetadata` 中调用 `ReplaceTypeParameters(field.Type, typeMapping)`。
  - 新增带显式泛型参数模式 `case LoadState<string>.Done(v)` 与泛型负载 JSON 严格校验的 `.o8c` 往返测试；更正 `test.md:1148` 对新读旧/旧读新的表述，并明确区分“未知高版本拒绝”与“受损/篡改头拒绝”。

---

#### [P1-2] 4.2 `Result.Capture` / `CaptureAsync` 仅排除 `OperationCancelledError`，未排除内部故障/不可恢复错误

- **文件与行号**：
  - `Old8Lang.Runtime/Execution/ResultPrelude.cs:129-151`
  - `tests/TestFiles/Conformance/stage_4/e2_result_capture.old8:1-33`
  - `tests/Old8Lang.Tests.Backends/Stage4/Stage4ResultCrossModeTests.cs:155-208`
- **复现与证据**：
  - `ResultPrelude.cs:132-137` 与 `145-150` 在 `catch (Exception e)` 中仅判断 `if e.Type == "OperationCancelledError"`，将其余所有进入 `catch` 的异常无差别包装为 `Result<any, any>.Err(Exception.Wrap(e))`。
  - 这与 `design.md:271`（“只捕获约定的可恢复语言错误，取消、宿主退出和内部故障不转换”）不符：若回调抛出 `InternalError` 等内部故障类异常，会被静默吞为业务失败 `Result.Err`。
  - 现有测试仅覆盖了手动 `throw ValueError(...)` 与手动 `throw OperationCancelledError(...)`，未覆盖真实 `CancellationTokenSource.Cancel()` 触发的异步取消与内部故障透传。
- **影响**：
  - 不可恢复的内部故障可能被业务层 `Result.Capture` 误当作普通业务错误吞掉，掩盖严重运行时缺陷。
- **修复建议**：
  - 明确不可转换异常清单（取消、内部故障/致命错误、宿主退出等）或采用可恢复错误白名单策略；补充基于真实 `CancellationToken` 取消与内部故障不被转换的三端回归测试。

---

#### [P1-3] 4.6 VM 模式下冻结列表 `Add` 静默将对象/`null` 转字符串，且 `TryAdd`/`TryRemove`/`AddList` 错误类型与解释器/IL 不一致

- **文件与行号**：
  - `Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs:156-167`
  - `Old8Lang.Runtime/InstanceMethods/Implementations/Dictionary/DictSafeMethods.cs:174-189, 222-238`
  - `Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddListMethod.cs:54-75`
- **复现与证据**：
  1. `ListAddMethod.ExecuteInVMInternal` 在 `instance is ListLangValue` 分支未调用 `IlValueBridge.Wrap(arguments[0])`，而是手写 switch 并在默认分支执行 `_ => new StringLangValue(arguments[0]?.ToString() ?? string.Empty)`。在 VM 模式下执行 `frozen.Add(null)` 会追加空字符串 `""`，执行 `frozen.Add(item)`（`item` 为类/record/union/列表实例）会将其静默转成字符串，与解释器/IL 严重不一致。
  2. `DictTryAddMethod.ExecuteInVMInternal`、`DictTryRemoveMethod.ExecuteInVMInternal`、`ListAddListMethod.ExecuteInVMInternal` 仅判断了原生 `Dictionary<object, object>` / `List<object?>`，遗漏了 `DictionaryLangValue` / `ListLangValue` 分支；在 VM 模式下对冻结集合调用这 3 个破坏性方法会抛 `ArgumentException("实例必须是 Dictionary/List<object?> 类型")`，而解释器与 IL 均抛 `InvalidOperationError("不可变...不支持原地修改操作")`。
- **影响**：
  - VM 模式下向冻结列表添加对象或 `null` 发生数据损坏；冻结集合破坏性 API 的错误契约跨模式不一致。
- **修复建议**：
  - 将 `ListAddMethod.ExecuteInVMInternal` 的元素包装统一改为 `IlValueBridge.Wrap(arguments[0])`。
  - 在 `DictTryAddMethod`、`DictTryRemoveMethod`、`ListAddListMethod` 的 `ExecuteInVMInternal` 补齐 `DictionaryLangValue` / `ListLangValue` 分支并调用 `EnsureMutable(...)`；补充三端回归（含 `frozen.Add(null)`、`frozen.Add(obj)`、`fd.TryAdd`/`fd.TryRemove`/`frozen.AddList`）。

---

### P2 · 中低优问题（语义一致性、工具链与报告准确性）

#### [P2-1] 4.1 静态分析中 union 无守卫标签后的同标签守卫/部分负载分支未报不可达；LSP 未接入 `union`

- **文件与行号**：
  - `Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Checks.cs:115-116, 131-137`
  - `Old8Lang.LanguageServer/`（本阶段无变更）
- **复现与证据**：
  - `StaticSemanticAnalyzer.Checks.cs:131` 仅在 `unionTagCovered && unionCoveredTags.Contains(...)` 时报告 `O8-UNR-001`；而 `unionTagCovered` 排除了带守卫（`HasGuard`）与部分负载模式。因此在 `case LoadState.Success(x)` 之后再写 `case LoadState.Success(x) if flag` 或 `case LoadState.Success("a")` 不会触发 `O8-UNR-001`，与第三阶段 R2-P2-1 枚举同标签不可达规则不一致。
  - `ContextualKeywordType.Union` 已在 Core 登记，但 `Old8Lang.LanguageServer` 未同步处理 `union` 的语境高亮、补全及重命名（`design.md:234` 要求重命名覆盖 union 符号位置）。
- **修复建议**：
  - 当 `unionPattern` 与 `valueUnionDecl` 身份及类型实参匹配且 `unionCoveredTags.Contains(unionPattern.TagName)` 时，直接报 `O8-UNR-001`（无论后续分支是否带守卫或字面量/部分负载）。
  - 在 `Old8Lang.LanguageServer` 补齐 `union` 语境高亮、补全与重命名回归。

---

#### [P2-2] 4.6 分配成本测量混入测试对照模型开销导致报告失真；`test.md` 进度表与部分表述未同步

- **文件与行号**：
  - `tests/Old8Lang.Tests.Backends/Stage4/Stage4ImmutableCollectionsCrossModeTests.cs:275-284, 350-358`
  - `changes/2026-12-16-第二至第四阶段语言演进/test.md:98, 1148, 1186-1187`
- **复现与证据**：
  - `RandomUpdates_OldSnapshotsAllocationAndQueryCost_Reported` 在 `GC.GetAllocatedBytesForCurrentThread()` 测量区间内执行了 `mutableValues.ToArray()`、`new Dictionary<string, int>(dictExpected)`、`listSnapshots.Add(...)`、`dictSnapshots.Add(...)`、`new StringLangValue(key)`、`new IntLangValue(value)`，把测试验证用的对照容器分配全部计入 `immutableAllocPerUpdate`（1398 B / 14702 B），而对照基线 `copyBaselineAllocPerUpdate`（217 B / 1807 B）不包含这些验证开销，使 `test.md:1186-1187` 的对比数据失真。
  - `test.md:98` 的批次总表仍保留旧状态 `| 4.1–4.6 | 本变更未执行 | 未开始 | 不属本轮范围 | 未进入 |`，与文末第四阶段验收章节冲突。
- **修复建议**：
  - 将对照数组/字典构造与 `snapshots.Add` 移出分配统计区间，并预创建测试用的 `LangValueType` 键值后再测纯不可变更新分配；同步更新 `test.md:98` 与 `§4`/`§9` 数据及说明。

---

## 4. 新增授权语法迁移需求（交 Claude 批量实施，不计为当前修复失败）

用户在本次审核期间追加明确语法更改授权，由后续 Claude 在批量修复中一并实施（当前工作树沿用旧词法属基线既定状态，**不计为 Qoder 审核缺陷或修复失败**）：

### 4.1 变更规范

- **六种复合赋值统一追加尾部减号 `-`，不默认保留旧拼写别名，按单一新语法迁移**：
  - `??<` → `??<-`（`LangTokenType.NullishCoalescingAssignment`）
  - `+<` → `+<-`（`LangTokenType.PlusAssignment`）
  - `-<` → `-<-`（`LangTokenType.MinusAssignment`）
  - `*<` → `*<-`（`LangTokenType.StarAssignment` / 乘赋值）
  - `/<` → `/<-`（`LangTokenType.SlashAssignment` / 除赋值）
  - `%<` → `%<-`（`LangTokenType.PercentAssignment` / 模赋值）
  - 注：用户消息中 `+<-` 重复书写按现有词法确定为 `+<` → `+<-`，总计以上六种符号，保持 `LangTokenType` 枚举数值不变。

### 4.2 影响范围与实施约束

- **Core 词法与 Parser**：`Old8Lang.Core/LangParser/LangToken.cs`（line 165, 185, 707 等六种复合赋值分支）及 `Old8Lang.Syntax` 相关解析/错误提示；保持 `LangTokenType` 既有数值不漂移。
- **测试语料与 Golden**：全仓 `.old8` 测试语料（含 `tests/TestFiles/Conformance/`、`Parser/`、`Backends/`）、Parser 差分 golden/manifest、`tests/Old8Lang.Tests.Parser/Statements/CompoundAssignmentAndSafeIndexParserTests.cs` 等全部迁移至单一新拼写，旧拼写不得作为默认合法别名保留。
- **用户文档与清单**：随 P0-3 同步更新 `Docs/Old8Lang_Grammar.md`、`Docs/Old8Lang.ebnf`、`Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`、`tests/Catalog/{syntax,api,scenario}-catalog.json`；**保护文件 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md` 仍严格禁止修改**。
- **专项必验边界（按 Parser → 解释 → IL → VM 四级顺序）**：
  1. **最长匹配**：`a ??<- 1` 必须词法化为单个 `NullishCoalescingAssignment("??<-")`（不再拆分为 `??<` + `-`），且不破坏 `a ?? b`、`a?.b`、`xs?[0]`、`a ? b : c`、`flag?[1]:[2]`。
  2. **紧接负数与空格边界**：验证 `a ??<- -1`、`a +<- -1`、`a -<- -1`、`a *<- -1`、`a /<- -1`、`a %<- -1` 以及无空格写法（如 `a+<-1`、`a+<--1`、`a-<-1`、`a-<--1`）解析与三端求值正确；验证旧拼写（如 `a ??< 1`、`a +< 1`）按预期拒绝/不再识别为复合赋值且不发生静默误解析。
  3. **可写目标与一次求值回归**：属性、索引、数组/列表元素、字段上的六种新复合赋值在三端保持既有单次求值语义。

### 4.3 对 4.4 结论的复验要求

- 当前 `design.md:351`、`test.md:1172` 与 `CompoundAssignmentAndSafeIndexParserTests.cs:120-128` 将 `a ??<- 1` 断言为 `NullishCoalescingAssignment("??<")` + `Minus("-")`。
- 迁移至 `??<-` 后，**必须重验 4.4 的 `?`/`??` 词法与语法矩阵**，更新 `CompoundAssignmentAndSafeIndexParserTests` 与 `design.md`/`test.md` 对应证据记录。
- **4.4 后缀 `?` 传播语法仍仅评审、继续暂缓发布**，不因本次复合赋值尾部 `-` 统一而自动启用后缀传播。

---

## 5. 验收维度逐项核对与未验证项

| 维度 | 核对结论 | 主要缺口 / 备注 |
|---|---|---|
| **4.1 名义 Union** | 部分通过（有 P1/P2） | 名义身份、跨模块别名/选择性导入、泛型构造、JSON 严格往返、持久 IL DLL/子进程均已落地；缺 VM `.o8c` 泛型 `UnionTypeArguments` 序列化与特化标签字段类型替换（P1-1）、守卫/部分负载不可达漏报与 LSP 接入（P2-1）。 |
| **4.2 Result** | 部分通过（有 P1/P0-3） | `Ok(null)` 保持成功、组合子单次回调、未选 0 次、回调抛错传播、`GetOrThrow` 异常保留三端一致；`Capture`/`CaptureAsync` 仅排除 `OperationCancelledError` 未排除内部故障（P1-2），且 `Result.Capture` 与全局 `CaptureAsync` 命名不对称、无文档（P0-3）。 |
| **4.3 `await using`** | 未通过（有 P0-2） | IL 已实现真实无阻塞状态机与 `AsyncLocal` 续体上下文；正常/return/break/continue/defer/Result 早退、部分构造、嵌套逆序释放、主异常优先在三端测试通过；但 VM 仍为阻塞 worker 线程且 Parser 降级引入双层阻塞线程、覆写 `exception` 局部、丢失 AST 节点与未校验 async 上下文（P0-2）。 |
| **4.4 传播语法评审** | 当前通过（迁移 `??<-` 后需重验） | 已按 `design.md §3` 暂缓后缀 `?` 传播，未新增关键字/Token，旧 `?`/`?.`/`?[`/`??`/三元全部保持，显式展开语料三端通过；因新增授权将 `??<` 迁移为 `??<-`（§4），实施后须重验最长匹配与 `??`/`?` 矩阵，后缀 `?` 传播继续保持暂缓。 |
| **4.5 `Let`/`Also`** | 未通过（有 P0-1） | 按需回调单次执行、`Also` 保持身份、`null` 安全跳过、自有成员优先、不隐式等待、LINQ `let` 不受影响、`Apply`/`Run` 暂缓均已验证；但解释器/IL 存在进程级 `InstanceMethodRegistry` 注册泄漏，且无官方模块入口（P0-1）。 |
| **4.6 冻结集合** | 部分通过（有 P1-3/P2-2） | 冻结快照、源修改隔离、浅共享、宿主桥接解包副本、`SetItem`/越界/重复键规则三端基本成立；但 VM `ListAddMethod` 损坏对象/`null`、`TryAdd`/`TryRemove`/`AddList` 错误类型不一致（P1-3），成本测量混入 oracle 分配（P2-2）。 |
| **文档与清单** | 未通过（有 P0-3） | 5 份用户文档与 2 份语法/API Catalog 全部未更新（P0-3）；需随 §4 复合赋值新语法一并补齐。 |
| **追加授权：六种复合赋值迁移** | 新增需求（待 Claude 实施） | `??<`/`+<`/`-<`/`*<`/`/<`/`%<` 统一迁为 `??<-`/`+<-`/`-<-`/`*<-`/`/<-`/`%<-`，不留旧别名，四级顺序验证最长匹配、紧接负数与 `??`/`?` 组合（§4）。 |

### 明确未验证项（不得以单测或协议冒充实机）

1. **真实桌面 IDE / VS Code Extension Host 窗口 UI**：未在本阶段实测（且 `Old8Lang.LanguageServer` 未接入 `union`）。
2. **性能档与环境档**：未运行 `tests/RunSettings/performance.runsettings` 或 `environment.runsettings`；4.6 分配与查询耗时仅来自单机 xUnit 单次测量（且含 oracle 分配污染）。
3. **跨模块使用 `await using` / `Result`（入口文件未直接使用但导入模块使用）**：未见跨模块 `ResultPrelude.Inject` 重复注入或缺失注入的三端集成回归。
4. **高并发 / 深嵌套 `await using` 线程压力测试**：未在 VM/解释器下验证 OS 线程数增长边界。
5. **真实 `CancellationTokenSource.Cancel()` 驱动 `CaptureAsync` 取消与内部故障不转换**：当前测试仅用显式 `throw OperationCancelledError`。
6. **六种新复合赋值符号（`??<-`/`+<-`/`-<-`/`*<-`/`/<-`/`%<-`）**：新增授权需求尚未实施，待 Claude 批量落地后按 Parser → 解释 → IL → VM 四级验证。

---

## 6. 审核停止声明

本次独立只读审核已完成全部既定核查项，并将完整批量报告（含全部 P0/P1/P2 发现、门禁与崩溃根因核验、未验证项及用户追加授权的六种复合赋值语法迁移需求）写入 `changes/2026-12-16-第二至第四阶段语言演进/evidence/stage4-review-r1.md`。未修改任何源码、测试、计划或保护文件，未执行暂存/提交/推送/分支/工作树操作，未委派其他代理，现明确停止并交回后续批量修复。
