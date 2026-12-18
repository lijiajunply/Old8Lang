# 第四阶段 R2 审核修复证据（2026-12-18）

审核报告：`changes/2026-12-16-第二至第四阶段语言演进/evidence/stage4-codex-review-r2.md`
4.4 补充核验：`changes/2026-12-16-第二至第四阶段语言演进/evidence/stage4-44-codex-verification.md`
基线：`dd2397d10eee1fd009cecba0aa50c86598cac07b`（保留全部第四阶段未提交成果）

## 0. 执行约束

- 未派人/启动 agy/审核代理；未暂存/提交/推送/建分支/工作树/发布；仅本地合成与正式测试验证。
- 未编辑、暂存、回退、清理受保护文件 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md`；修复前后按 `/tmp/old8-phase4.rDUPzu/files` 哈希复核一致（12 个保护文件）。
- 未改写原始 R1/R2 审核报告、4.4 单独核验报告、历史 raw 失败日志与 `archive/`；`test.md` 仅在 R1 历史章节加 R2 修订标记并追加 R2 实测章节。

## 1. 逐项修复与正式回归

### R2-1 union 封闭标签构造与重调 init 守卫
- 根因：`ClassParser.ParseUnionDeclaration` 生成的内部 `init` 只写入隐藏字段，未经标签/负载校验即可被 `State("Unknown",7)` 等普通调用触发，且可重复调用改变状态。
- 修复：
  - `Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs` 在每个合成 union `init` 的首条语句注入内部守卫调用 `__old8_union_init_guard(this, tag, slots...)`；`Old8Lang.Syntax/UnionSyntaxConventions.cs` 登记内部函数名。
  - `Old8Lang.Runtime/Execution/UnionRuntime.cs` 新增 `ValidateUnionInitCall`：按封闭标签集合校验标签名、槽位数、负载声明类型（解释器按 `TypeArgumentMapping`、VM/IL 按特化后标签元数据替换泛型参数），拒绝未知标签、已知标签错误类型/额外负载与已初始化实例的重复 `init`，统一抛 `TypeError`；同时修正 `TryGetUnionParts` 对空 `NullLangValue` 标签字段的判断。
  - `Old8Lang.Runtime/GlobalFunctions/Implementations/UnionGuardFunctions.cs` 提供三端原生入口（解释器求值、IL 发射 object[] 调用、VM 原生参数），注册于 `GlobalFunctionInitializer`；LSP 内置补全过滤 `__old8_` 内部函数。`Old8Lang.Runtime/Compiler/Specialization/GenericClassSpecializer.cs` 为泛型 union 持久化替换后的标签字段类型。
- 回归：`Stage4UnionCrossModeTests.UnionInternalInitGuard_RejectsForgedStateAndReinit_AllModes` 覆盖未知标签、错误负载/多余槽位、直接合法标签负载同等校验、工厂构造、重调 `init` 后状态保持、泛型 `Load<string>` 与普通类构造；原 `union_forge.old8` 探针三端现均退出 1 报 `TYPE_ERROR`（`logs/stage4-r2-probes.log`）。

### R2-2 JSON 名义声明身份、泛型身份与旧格式边界
- 根因：union JSON 仅写短类名 `$union`，A/B 两个模块同名声明及不同泛型实参相互可恢复。
- 修复：
  - `JsonSerialize`（`JsonFunction.cs`）输出必填 `$union`、`$unionId`、`$typeArgs`、`$tag`、`$payload`；`RestoreUnion` 严格校验字段集合、短类名、声明身份与泛型实参。
  - `UnionRuntime.GetExternalDeclarationIdentity` 生成 `union:<moduleKey>:<line>:<column>:<name>`：项目根（含 `.git`/`o8package.json`/`Old8Lang.slnx` 标记）内用项目相对 POSIX 路径；系统临时目录内去掉顶层随机工作目录保留内部相对路径；其他独立路径取末尾至多两段（父目录/文件名，不含可移动绝对前缀）；虚拟源码 `<ResultPrelude>` 保持原样（并修正 `CreateDeclarationIdentity` 不再将 `<...>` 经 `Path.GetFullPath` 绑定工作目录）。
  - `NormalizeExternalTypeArgument`/`NormalizeExternalTypeArguments` 将三端基础类型名（Int/Int32/String/Boolean 等）统一为语言名，并将 `any`/`object` 统一为 `any`；修复 `NormalizeTypeArgumentName` 对 `Int`/`Bool`/`Any` 等的映射。
  - 旧格式（仅 `$union/$tag/$payload`）不再接受，报 `INVALID_OPERATION_ERROR` 且消息说明缺少 `$unionId/$typeArgs` 与迁移方式：用当前版本重新 `JsonSerialize`，或补齐匹配声明与泛型实参；脱离工程移动/复制源码后须重序列化/校正 `$unionId`（文档记录）。
  - 同步 `Docs/API_REFERENCE.md`、`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`、`design.md`。
- 回归：`Stage4UnionCrossModeTests.JsonIdentity_DistinguishesDeclarationAndGenericIdentity_AllModes`（临时项目根含 `.git`，A/B 同名同内容声明互斥、同声明往返、泛型实参不符/旧格式/伪造 `$typeArgs` 均拒绝）；`JsonStrictUnionFormatAndLegacyErrors_AllModes` 更新新格式期望；`VMBytecodeSerializationTests.UnionMetadata_RoundTripsThroughVersion22BytecodeAndExecutes` 更新新格式期望并保留旧格式拒绝；正式语料 `e1_union_identity.old8` 与 `manifest.json` 期望更新（`$unionId: union:stage_4/e1_union_identity.old8:1:0:LoadState`, `$typeArgs: ["string"]`）；Conformance 1279/1279 通过；原 `json_identity.old8` 探针三端均退出 1 报声明身份不一致。

### R2-3 Result.FlatMap 兼容 E、Map 类型/身份与 Err 透传
- 根因：预置 `FlatMap` 仅检查回调结果是否匹配 Ok/Err 标签，接受 `Result<int,int>` 与 `Result<int,string>` 不兼容；`Map` 返回 `Result<any,any>` 丢失源错误类型 E。
- 修复：
  - `Old8Lang.Runtime/Execution/ResultRuntime.cs`：`FlatMapCompatible` 要求源与回调结果均为 `Result`、声明身份相同、规范化 E 相等或任一侧为动态边界 `any`（`object` 规范为 `any`）。
  - `ResultGuardFunctions.cs` 提供三端原生检查入口；`ResultPrelude.cs` 的 `FlatMap` 在返回前校验，不兼容/非 Result 均抛 `TypeError("FlatMap callback must return Result with compatible E")`（非 Result 保留原消息）；`Map` 成功返回 `Result<any, E>.Ok(...)`，`Err` 分支返回原对象。
  - 同步 `Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`、`design.md`。
- 回归：`Stage4ResultCrossModeTests.FlatMapCompatibleErrorTypeAndResultIdentity_AllModes` 覆盖不兼容 E 一致 `TypeError` 消息、`any` 双向边界、Map 保留 E/身份且不等于源 T 类型、Map/FlatMap Err 原对象与相等性、FlatMap 回调结果类型与身份；原 `flatmap.old8` 探针三端均退出 1 报该 `TypeError`。

### R2-4 CaptureAsync 符号注入、同名声明优先与模块隔离
- 根因：`ResultPrelude.Inject` 仅用 `UsesCall` 检测 `CaptureAsync(`，函数值引用/高阶传递不注入；模块 Build 检查导入方 Manager 的同名绑定导致模块隔离受污染；IL 模块内联合成函数/全局槽位及 VM 模块异步函数解析存在隔离缺口。
- 修复：
  - `ResultPrelude.cs` 改用标识符引用检测（排除紧随 `.`/`?.` 的成员名），覆盖赋值引用、高阶传递、直接调用；收集顶层全部声明名（函数/异步函数/类/枚举/变量赋值/导入别名与选择性导入项）实现用户同名声明优先；`needsResult` 仅在需要内置 helper 或引用 Result 时注入。
  - `ILangInterpreter.BuildModule` 默认接口方法与 `LangInterpreter.BuildModule` 强制模块独立注入；模块源码加载统一改走 `BuildModule`（Runtime/IL/VM ModuleLoader、Compiler、GlobalVariableAnalysis、BytecodeCompiler 模块/标准库源码路径）。
  - IL：别名/选择性导入后恢复 `DelegateVar`/`FuncParameters`/`GenericFunctions` 快照避免模块 helper 与函数裸名泄漏；`GlobalVariableScope` 新增模块可见性判断，模块函数不把入口同名顶层变量误写入入口全局槽位。
  - VM：共享 `ModuleRegistry` 给异步 worker；`StartAsyncFunctionTask` 解析并传递模块常量池；`ResolveAsyncCallFunction` 优先当前帧所属模块文件查找异步函数并回退已加载模块；`LoadGlobal` 在模块文件内回退查找本文件类（含注入的 `Result` 特化）。
  - 同步 `Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`、`design.md`。
- 回归：`Stage4ResultCrossModeTests.CaptureAsyncFunctionReferenceHigherOrderAndUserPreference_AllModes`（`capture <- CaptureAsync`、`apply(CaptureAsync)`、直接调用、用户同名 `CaptureAsync` 返回 99 优先）与 `CaptureAsyncModuleIsolationAndSameNameBinding_AllModes`（主模块用户同名 77、内置模块用内置 5、用户模块用自身 88，合计 170；同时回归 IL 模块局部 `r` 不污染入口 `r`）；原 `capture_ref.old8` 探针三端输出 7。

### R2-5 4.4 评审结论重写
- `design.md` 重写「第四阶段 4.4 传播符号评审结论」：明确六符号赋值词法迁移已解除、既有问号表达式兼容已有验证但不实现候选、候选消歧/优先级/`T?` 嵌套为未定义规则且无具体歧义反例（不把候选被拒绝当歧义证据）、当前函数 Result 返回兼容 E 规则待定义（R2-3 仅修 FlatMap）、循环/闭包/await/finally/defer/显式异步清理等价仅部分验证；明确 `await using` 已暂缓；将“旧合法语料零变化”限定为除已登记复合赋值迁移外未启用新后缀传播；不自动发布后缀 `?`。
- `test.md §7` 同步重写为 R2 复核事实依据；`logs/stage4-r2-parser-propagation.log` 62 通过；`logs/stage4-r2-ordered-corpus.log` 14 个第四阶段入口按 `-s/-f/-il/-vm` 全部 rc=0（含 `e2_propagation_expansion.old8`）。

## 2. 定向与索引验证（修复后）

| 验证 | 命令/筛选 | 结果 | 日志 |
|---|---|---|---|
| Parser 定向 | `CompoundAssignmentAndSafeIndexParserTests` / `UnionDeclarationTests` / `ContextualKeywordRegistryTests` | 120 通过/0 失败 | `logs/stage4-r2-parser-targeted.log` |
| Parser 4.4 专项 | `CompoundAssignmentAndSafeIndexParserTests` + `Parse_PostfixPropagationCandidateIsNotPublished` | 62 通过/0 失败 | `logs/stage4-r2-parser-propagation.log` |
| Runtime union 语义 | `Stage4UnionSemanticsTests` | 7 通过/0 失败 | `logs/stage4-r2-runtime-targeted.log` |
| Backends 定向 | Stage4 + VM 字节码序列化 + 模块隔离/别名/全局变量测试 | 216 通过/0 失败 | `logs/stage4-r2-backends-targeted.log` |
| LanguageServer 定向 | ContextualKeyword/ReadOnlySemanticModel/Completion | 285 通过/0 失败 | `logs/stage4-r2-lsp-latest.log` |
| 架构边界 | `Old8Lang.Tests.Architecture` | 74 通过/0 失败 | `logs/stage4-r2-architecture.log` |
| Conformance 全量 | `dotnet test .../Old8Lang.Tests.Conformance.csproj -c Release` | 1279 通过/0 失败 | `logs/stage4-r2-conformance.log` |
| 正式语料四级顺序 | 14 个 `stage_4/*` 入口 `-s/-f/-il/-vm` | 全 rc=0，`ALL_STAGE4_ORDERED_OK` | `logs/stage4-r2-ordered-corpus.log` |
| 资源索引/布局 | `refresh_resource_index.py`、`--check`、`check_layout.py` | 退出 0，1412 文件；布局通过 | `logs/stage4-r2-index-check.log`、`logs/stage4-r2-layout-check.log` |
| 场景清单 | `update_scenario_catalog.py` | 退出 0；entries 929 / uncoveredScenarios 0 / mappingRate 0.9041 | 命令输出已记录 |
| 原 R2 四探针 | `/tmp/old8-s4-codex-review/{union_forge,json_identity,flatmap,capture_ref}.old8` | 前三个 `-s` 0 且 `-f/-il/-vm` 拒绝（rc=1），`capture_ref` 四模式 rc=0 输出 7 | `logs/stage4-r2-probes.log` |

## 3. 最终默认七项目门禁（正常默认、完整 manifest）

- 命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
- 日志与计数：命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`；日志 `logs/stage4-r2-final-gate.log`（START_UTC=2026-12-18T14:07:13Z，END_UTC=2026-12-18T14:11:07Z，**EXIT_CODE=0**），runId `20261218T140713Z-e1e07c2e`，产物 `tests/artifacts/20261218T140713Z-e1e07c2e/`，构建 0 警告/0 错误；七项目全部 Completed/exitCode 0：Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2787 总计/2785 通过/2 既有递归跳过、Libraries 170/170、LanguageServer 762/762、Integration 465/465；合计 7241 总计 / 7239 通过 / 2 跳过 / 0 失败；knownFailures/failures/knownDefectRecovered/emptyProjects/infrastructureErrors 均为空。正常默认完整 manifest 运行，无缩减/临时 runtime/PGO/关闭检查。
- 失败过程如实记录于日志；未用缩减 manifest/临时 runtime/PGO/关闭检查代替。

## 4. 停写交接

全部 R2 五项完成并通过上述定向/全量验证后停止写入，交 Codex 主会话亲自复审；未启动审核代理/派人，未暂存/提交/推送/建分支/工作树/发布。
