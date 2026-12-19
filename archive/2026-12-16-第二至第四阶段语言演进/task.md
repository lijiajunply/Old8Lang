# 方案二执行清单

[目标](spec.md) · [规范](design.md) · [路线](plan.md) · [验证](test.md)

**2026-12-17 执行安排**：按用户更新约束连续执行 2.0–2.8，不逐批等待审核；完成全部并跑默认七项目门禁与相关专项后停止写入，交 Codex 统一审核。保持默认模型、Goal、Auto、`master`，不建分支/工作树、不提交推送、不进入第三/第四阶段。2.0 证据复用并纠正语料归属；每项语法按 Parser → 解释 → IL → VM 逐级验证。

## 共同准备

- [x] 识别现有 const 只读绑定、推断、LINQ let、mixin with、时间模块、取消资源与工具项目的复用点。
- [x] 完成 design §0 全项能力核对，剔除重复别名，明确命名元组、异步流水线和 LSP 的增量边界（见 test.md 的审查记录）。
- [x] 复核方案一交接，冻结序列、可写目标、模式绑定和诊断基线（见 2.0-conflict-ledger.md）。
- [x] 检查上下文关键字、旧项目名称遮蔽、扩展冲突、序列化格式和命令行重名（见 2.0-conflict-ledger.md）。
- [x] 建立用户列表、配置和异步加载的显式注解参考样例与三端期望（`tests/TestFiles/Conformance/stage_2/e2e_service.old8` 及 manifest）。

## 第二阶段

- [x] B1 复用已有 const，回归全部写入路径及属性组合，保持 LINQ let，不新增只读声明语法。
- [x] B1 自动、计算和手写属性，访问级别、隐藏存储、初始化权限。
- [x] B2 初始化器消歧、嵌套顺序、required 静态和动态检查。
- [x] B3 记录构造、只读成员、相等、哈希、打印、解构与泛型身份。
- [x] B3 with 浅复制、JSON、反射与跨模块回归。
- [x] B4 复用既有命名/混合元组解析，补 IL/VM 名称传递、重命名及字节码往返；不新增具名类型注解。
- [x] B4 实参展开、默认值、命名参数、params、重载与错误定位。
- [x] B5 复用 Sum(selector)、SortBy、ElementAtOrDefault、字典 Map/Filter；仅补惰性适配及缺少操作，冻结空源、重复键和既有回调错误契约。
- [x] B6 时钟、时长、时区、运算、格式与 Time 旧入口（三端实测 + 正式语料 + 文档完成；本地 DST 歧义行为见 `Time.ConvertTimeBetweenTimeZones` 既有抛错说明）。
- [x] B7 补 Task 超时和工厂重试，复用 ParallelMap/WithCancellation/ForEachAsync 及取消资源，不新增 Task.ForEachAsync（三端实测 + 正式语料 + 文档完成；旧解释器 `.Retry(n, delay)` 与 Thread 接口保留）。
- [x] 2.8 业务示例、模板、三模式和开发工具联验（e2e_service、模板/CLI 集成测试、三模式语料与文档已验）。

## 第三阶段

- [x] 3.0 复用已有绑定身份、项目快照和诊断编号，完成只读语义模型（类型证据、调用候选、Unknown 原因、模式限制）与旁路绑定对照及差异解释，不接管执行、不改变现有行为（`test.md §19`）。
- [x] C1 在现有推断/求解器上补调用上下文、候选隔离、Lambda 入参和泛型返回类型、递归停止条件（`test.md §23`）。
- [x] C1 简写单独评审，记录接受或暂缓的证据（暂缓，保留 `(u) -> expr`，见 `test.md §23.4` / design §2 C1）。
- [x] C2 可空状态、控制流、失效规则、异常出口和安全修复（`test.md §23`）。
- [x] C3 有限域、guard、不可达与补全分支（枚举开放值跨模式既有差异见 `test.md §23.5`，保留开放域并要求兜底）。
- [x] C4 检查级别与已有 --no-type-check / 推断开关的映射，新增 CLI 和文件头、配置优先级、无执行语义检查（`test.md §23`）。
- [x] C4 后端能力差异、未知覆盖范围、项目隔离与模式切换（`test.md §23`）。
- [x] C5 扩展已有成员提示、内联类型、签名、代码操作与重命名服务，补新增语义及版本/撤销回归，不重建通用功能（`test.md §23`）。
- [x] 3.5 使用旧代码、误报样本与实际协议验证兼容性，记录默认策略（实际 UI 未验证项见 `test.md §23.6`）。
- [x] 3.6 仅完成 Lambda 简写收益评审，结论暂缓且未新增语法（`test.md §23.4`）。

> 3.1–3.6 原始开发记录见 `test.md §23`，之后经历 R1–R3 修复与四轮全量独立审核。最新 Codex 最终验收门禁见 `test.md §27`，实际窗口 UI 未验证边界一并保留。

### 2026-12-18 第三阶段审核修复 R1（分派 `OLD8-S3-31-36-01`，审核报告 `evidence/stage3-review-r1.md`）

- [x] P0-1 静态分析接入共享类型系统（`TypeConstraint`/`TypeConstraintSolver`/`TypeUnifier.FindLogicalCommonType`/`GenericTypeInference`/`TypeAnnotationManager`），四类符号统一登记身份，LSP 复用 `ReadOnlySemanticModelBuilder.Build` 快照；C1 调用上下文推断接入解释/IL/VM 实际执行路径，泛型 Lambda 正式语料三模式一致。
- [x] P0-2 `name : const <- expr` 只读绑定不再误报 `O8-TYPE-001`，可变性/只读参数与闭包失效规则修正。
- [x] P0-3 枚举缺支快速修复生成限定成员（如 `Color.Blue`）并避免引入 `O8-UNR-001`；应用后复验无新增错误。
- [x] P1-1 重载试用 `TrialCandidate` 按实际冲突判定，显式类型 Lambda 可唯一定位候选，候选试验诊断不泄漏。
- [x] P1-2 修复 `while` 退出、`try`/`catch` 异常边、延后闭包调用三类可空流健全性漏洞。
- [x] P1-3 枚举模式按限定标签区分不同枚举同名成员；模块摘要缓存真正读取并随内容失效；LSP `Stage3SemanticService` 注入包含未保存文本的 `ModuleProvider`。
- [x] P1-4 C5 接入既有补全/签名帮助/悬停/内联提示/代码操作/重命名入口：集合回调省略参数成员补全、`required` 与对象初始化器、record `with` 更新类型检查、record 字段与具名元组重命名（版本化编辑、跳过注释字符串、一次撤销）。
- [x] P1-5 `-f`/`-il`/`-vm`/`-c` 缺少文件参数给出明确错误与退出码 1，不再抛 `IndexOutOfRangeException`。
- [x] P2-1 快速修复跨 CRLF、字符串和注释扫描括号/偏移正确；P2-2 诊断区间非零宽度；P2-3 无注解纯互递归报 `O8-TYPE-003`；P2-4 枚举常量模式支持 `if` 守卫并在 Parser、解释、IL、VM 一致（新语料 `STAGE3-ENUM-GUARD`）；P2-5 `check --target` 与显式目标模式诊断生效。
- [x] R1-回归与门禁：Parser Golden 与全量、解释/IL/VM、Conformance 1247、Runtime 397、LanguageServer 758、Integration 464、架构 74、VS Code node harness 全部通过；默认七项目门禁 `r1-default-gate-20261218T032411Z.log` 退出码 0（7096 通过 / 2 既有跳过），产物 `tests/artifacts/20261218T032411Z-179e5945/`。
- [x] 更正记录：`test.md §23` 中 R1 前 7 项 LSP、3 项 CLI、62 项 Runtime 与旧门禁 `20261218T010124Z-f90b8ef4` 标注为历史并作废；未修改用户拥有的 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 文档示例段。
- [x] 已停写待 Codex 安排复审：未提交、未推送、未建分支/工作树、未调用其他代理、未进入第四阶段/VM 独立提速/IDE 独立方案；未验证 UI 与产品待决项见 `test.md §24.5–§24.6`。

### 2026-12-18 第三阶段审核修复 R2（分派 `OLD8-S3-31-36-01`，审核报告 `evidence/stage3-review-r2.md`）

- [x] R2-P1-1 泛型/ Lambda 推断根因修复：共享 `GenericTypeInference` 改为两阶段（先非 Lambda 实参/接收者，后 Lambda 实参）与事务性试用映射；解释器/IL/VM 保留 `list<T>`/数组元素类型元数据（`ListLangValue`/`ArrayLangValue.ElementType`、`CollectionTypeValidator`、`GenericMethodSpecializer`、`FuncLangValue.InstantiateGeneric` 保留类型实参映射与外层作用域），三后端不再把 `list<User>` 降级为 `list<any>`；覆盖参数先 Lambda/后 Lambda、反转参数、嵌套与空集合及显式/省略注解证据。
- [x] R2-P1-2 CLI 与 LSP 模式限制共享：新增 `StaticModeCompatibility` 从 `StandardLibraryRegistry` 元数据读取后端受限模块，CLI `check --target f|il|vm` 与 LSP `ReadOnlySemanticModelBuilder.BuildModeLimitations` 共用同一规则/诊断编号/来源/消息；`DiagnosticInfo` 增加显式 `EndLine`/`EndColumn` 并由 `DiagnosticRangeMapper` 优先采用，LSP 与 CLI 对 `import "Gui"` 均报告 `O8-MODE-001` 于 `(1:7)` 起、列宽一致。
- [x] R2-P2-1 无守卫同标签后带守卫分支：移除 `!HasGuard` 豁免，`case Color.Red` 后 `case Color.Red if flag` 在 Strict 报 Warning、Checked 报 Information、Dynamic 不报 `O8-UNR-001`；反向 guard 在前无守卫在后不误报。
- [x] R2 正式语料与回归：新增 `tests/TestFiles/Conformance/stage_3/c1_generic_constraints.old8`（`STAGE3-C1-CONSTRAINTS`，三模式一致）；新增 Runtime 测试 `R2_C1_GenericInference_NonLambdaFirstAndCollectionElementTypes_PreserveEvidence` 与 `R2_C3_UnguardedThenGuardedSameEnumLabel_ReportsUnreachableAcrossLevels`；CLI 集成测试 `CheckImportModeRestriction_SharedAcrossTargetsAndLevels_IsSideEffectFree`；加强 LSP 配置切换测试断言模式诊断来源/完整范围/切换清除，确保协议/桌面实进程与 VS Code node harness 回归通过；刷新 `resource-index.json`、`scenario-catalog.json` 并通过布局检查。
- [x] R2 定向自测：Release 构建退出 0（2 既有警告 0 错误）；Runtime 语义 76/76、R2 新增 2/2、CLI 集成 5/5、LSP 协议 11/11、桌面 LSP 集成 9/9、Scenario Inventory 1/1、`vscode-old8lang npm test`、资源索引与布局检查均退出 0（日志见 `test.md §25.3`）。
- [x] R2 完整门禁与停写：重跑默认七项目门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出码 0，runId `20261218T043105Z-9070f6af`，产物 `tests/artifacts/20261218T043105Z-9070f6af/`，日志 `logs/stage3-r2-full-gate-2.log`（7103 总计、7101 通过、0 失败、2 既有跳过，Release 构建 0 警告 0 错误）；首轮失败门禁 `20261218T042542Z-2115cbb4` 暴露的 `relay("hi")` 泛型转发特化回归已修复并复验（§25.5）。现已停写交接 Codex 安排全量复审；未提交、未推送、未建分支/工作树、未调用其他代理、未进入第四阶段/VM 独立提速/IDE 独立方案。

### 2026-12-18 第三阶段审核修复 R3（分派 `OLD8-S3-31-36-01`，审核报告 `evidence/stage3-review-r3.md`）

- [x] R3-P2-1 根因修复（C1 高阶泛型函数内转发 `function<A, B>`，不特判包装/示例）：`TypeChecker.ApplyDeclaredTypeMetadata` 把匹配声明的函数值写入 `FuncLangValue.DeclaredFunctionType`，`WithDeclaredFunctionType` 浅克隆保留捕获环境与签名，泛型实例化和参数校验路径保留元数据；`FunctionTypeDescription` 解析调用签名，共享 `GenericTypeInference` 从声明函数类型/调用返回恢复参数与返回证据，并保持两阶段试用映射候选隔离；`StaticSemanticAnalyzer` 为 Lambda 期望参数/返回与泛型绑定传播证据；Compiler/TypeInferenceVisitor/GenericMethodSpecializer 透传函数注解；VM 最近绑定名称类型提示（不穿透父作用域同名遮蔽）与声明可调用返回证据支撑无注解 Lambda 实参推断。`GetTypeInfoFromValue` 仅对带显式 `DeclaredFunctionType` 的函数值恢复类型，保持裸具名函数 `identity(add)` 在默认 Dynamic 下的既有拒绝行为。
- [x] R3 回归与正式语料：覆盖 `ForwardDirect`、Lambda 包装 `ForwardMap`、二次转发 `ForwardTwice`/`ForwardWrapTwice`、函数变量/局部函数变量、`ApplyFn`/`ApplyWrap`、`UseLocal`，显式/省略 Lambda 注解对照、显式类型实参、多类型（int/string）候选隔离与无注解转发 `ForwardDyn` 三模式保守拒绝、动态 `DynApply` 退路；新增 `tests/TestFiles/Conformance/stage_3/c1_forwarded_function_types.old8`（`STAGE3-C1-FORWARDED-FUNCTIONS`，三模式一致），新增 Runtime `R3_C1_ForwardedFunctionTypes_KeepReturnEvidenceAndExplicitContext`、`R3_C1_UnannotatedGenericForwarding_StrictReportsUnknownEvidence_DynamicKeepsOldBehavior` 与 Backends `ForwardedFunctionTypes_DirectWrappedTwiceAndDynamicFallback_AllModes`、`ForwardedFunctionTypes_UnannotatedGenericForwarding_RejectsConservativelyInAllModes`。
- [x] R3 定向自测（最终代码后）：Release 构建 0 警告 0 错误（`logs/stage3-r3-build-10.log`）；正式转发语料 `-s/-f/-il/-vm` 逐级退出 0；`c1_generic_constraints` 与 `c1_generic_lambda` 四级回归退出 0；strict `check` 默认/`--target il`/`--target vm` 均退出 0 且无程序执行输出（`logs/stage3-r3-final-forwarded-check-strict-2.log`）；Runtime 语义 78/78、Backends 泛型回归 3/3 与旧实参形状回归 3/3、CLI 集成 5/5、LSP 协议 11/11、桌面实进程集成 9/9、VS Code node harness 全部 PASS、Scenario Inventory 1/1、Catalog/资源索引/布局检查均退出 0（§26.4）。
- [x] R3 完整门禁与停写：最终默认七项目门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出码 0，runId `20261218T052015Z-c91efd39`，产物 `tests/artifacts/20261218T052015Z-c91efd39/`，日志 `logs/stage3-r3-full-gate-2.log`（7109 总计、7107 通过、0 失败、2 既有跳过，Release 构建 0 警告 0 错误；首轮失败门禁 `20261218T051602Z-a1c83877` 的 `UninferableFunctionArgument_InterpreterRequiresExplicitTypeArguments` 回归已修复并复验，§26.5）。R3 未改变默认 Dynamic 旧行为，未新增语法/API；现已停止写入，交接 Codex 安排 agy 全量只读审核；未提交、未推送、未建分支/工作树、未调用其他代理或审核、未改全局配置、未进入第四阶段/VM 独立提速/IDE 独立方案，未修改用户拥有的 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 文档示例段。

## 第四阶段

- [x] E1 标签身份、构造、泛型、匹配、跨文件穷尽和持久格式（`union` 上下文关键字登记、6 条 Runtime 穷尽、6 条 Backends 三端、持久 IL DLL/子进程与 VM 字节码 v2.2/旧载荷矩阵通过；正式语料 3 条目，见 `test.md` 第四阶段 §4、§10）。
- [x] E2 Result 组合、成功 null、捕获边界、取消和异步结果（组合/单回调/抛错/严格泛型实参三端一致、同步/异步 Capture 与取消重抛通过；正式语料 2 条目，见 `test.md` 第四阶段 §5）。
- [x] E3 await using、部分构造、逆序释放、故障优先、状态机恢复（三端真实挂起恢复顺序/退出与失败矩阵/嵌套与双协议/解析期禁用位置通过，无同步阻塞或解释回退；正式语料 3 条目与异步加载贯穿场景，见 `test.md` 第四阶段 §6、边界 §6/§11）。
- [x] E2 后缀传播与显式展开对照，决定发布或保留显式 API（按 design §3 暂缓发布，候选解析期拒绝且旧语法不变；显式展开语料三端通过，见 `test.md` 第四阶段 §7）。
- [x] E4 作用域扩展的可见性、单次回调和别名取舍（按需导入 `Let`/`Also` 三端、单次调用、null 跳过、自有成员优先、无全局污染与回调不隐式等待通过；`Apply`/`Run` 按计划暂缓，见 `test.md` 第四阶段 §8）。
- [x] E5 快照、更新、键规则、桥接隔离与分配比较（冻结快照/更新/拒绝原地修改/浅共享/宿主桥接隔离通过，随机更新分配与查询成本已如实报告；见 `test.md` 第四阶段 §9）。
- [x] 4.6 重跑贯穿项目与全部门禁，公开已稳定能力和待评审功能的边界（14 个正式入口四级顺序通过、三贯穿场景覆盖 spec §4；定向专项与默认七项目门禁 `20261218T121940Z-256b13ac` 7182 通过/2 既有跳过/0 失败、EXIT=0；失败日志与诊断对照、崩溃根因及边界见 `test.md` 第四阶段与 `evidence/stage4-conformance-crash.md`）。
- [x] 第四阶段停写交接：已停止写入，交 Codex 安排后续审核；未暂存/提交/推送/建分支/工作树/发布/回退，未调用其他代理/agy/审核；保护文件 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md` 保持未修改。

每次勾选需在同目录 test.md 写入用例、提交、模式与结果。新增公共语法或 API 后同步清单和用户文档。仅完成设计与评审不能替代运行验证。

## 2026-12-17 阶段执行检查点（第二阶段已完成）

- [x] 2.1 B1：自动/计算/手写属性、`get/set/init`、`required`、隐藏存储与初始化权限已实现；`Stage2SemanticsTests` 覆盖复合 getter 一次、init 构造外拒绝、计算属性写入三端统一 `FieldNotDeclaredError`、构造失败不遗留可写状态。
- [x] 2.2 B2：对象初始化器顺序、重复成员解析期拒绝、嵌套初始化、缺 required、构造器满足 required、setter 抛错终止后续项三端通过；独立/空/泛型初始化器已修复并覆盖，未记入 Todo。
- [x] B3 record：构造/只读/相等/哈希/打印/解构/泛型身份、`with`、字典键、JSON 往返及错误、跨模式通过；正式语料与 `Stage2SemanticsTests` 已覆盖。
- [x] B4 命名元组与实参展开：名称传播、位置解构、字节码往返、尾部展开一次求值、默认值/params/命名参数与错误定位三端通过；旧 AST golden 通过过滤空 `NamedArgs` 保持不变。
- [x] 2.5 B5：DistinctBy/MinBy/MaxBy/OrderBy/ThenBy/CountBy/ToDictionary/ToLookup/WhereNotNull/SelectNotNull/Sum/OfType/Random/Shuffle 均已实现；空源、重复键、稳定排序、Take(0)、受控随机与错误契约通过。
- [x] B6 时间值：DateTime/TimeSpan 值、固定时钟与清理、解析模式、时区/格式、月末钳制、负时长、Time 旧入口适配三端与正式语料通过。
- [x] B7 Task：`Task.Retry` 与 `WithTimeout` 三端通过超时/取消/业务错误区分、参数校验、已完成优先、迟到故障观察；旧 `.Retry(n, delay)` 与 Thread 接口保留；正式语料通过。
- [x] 2.8：`Conformance/stage_2/` b1–b7 + e2e_service 已登记 manifest 并通过；正式后端语料三端通过；模板/CLI 集成回归通过；测试报告见 `test.md §12–§14`。
- [x] 文档与清单：EBNF/Grammar/API_REFERENCE/MODE_SUPPORT/CHANGELOG 已同步；resource index、scenario catalog、layout 检查通过。

## 2026-12-17 审核修复与关键字迁移清单（新授权）

- [x] P0-1 字节码 2.0 含类旧读新、2.1 含 record/CallSpread 往返、未知版本拒绝及真实旧 fixture。
- [x] P0-2 AsyncLocal 时钟隔离、显式偏移 Today 跨日、非 +08 时区确定性测试。
- [x] P0-3 UnixTimeMilliseconds/Ticks 双精度表示与 TimeSpan 除零错误。
- [x] P1-4 getter 权限、required 普通字段/合法性/默认初值、setter 箭头语句、独立/空/泛型初始化器与旧函数声明消歧。
- [x] P1-5 命名后展开解析期拒绝、重复命名元组三端 last-wins。
- [x] P1-6 删除不存在的 JsonSerializeRecord 文档、补齐 2.8 验收样例与 manifest。
- [x] P1-7 LazySequenceRandom 线程安全、RecordRuntime 可收集类型引用。
- [x] P2-8 撤回普通函数/抽象方法 `=>` 诊断与抽象方法仅 `->`。
- [x] P2-9 清理 test/task/ledger/Todo 断链与过时待办，补齐 syntax/api/scenario Catalog。
- [x] K-1 建立 ContextualKeywordType 统一登记与 LangToken 关键字身份，保持 LangTokenType 数值与同名标识符兼容。
- [x] K-2 迁移 record/required/get/set/init/nameof/dsl/cdecl/stdcall/winapi 与 from 选择导入分支到 Token/身份分派；function 仅保留类成员误写诊断，不登记为关键字。
- [x] K-3 冻结 init 构造协议与 init 访问器共存边界并补三端及普通同名绑定回归。
- [x] K-4 同步编辑器补全/高亮/rename、Grammar/CHANGELOG/API_REFERENCE/MODE_SUPPORT 与差分/Catalog。
- [x] T-1 补 Parser→解释→IL→VM、LSP/序列化兼容及跨时区/资源隔离测试，记录命令与结果到 test.md。
- [x] T-2 跑专项与默认七项目门禁，逐项核销 keyword-audit，完成后停写汇报待复审。

## 2026-12-17 正式保留关键字迁移（覆盖上方 K-1/K-2/K-4 的 record/required 旧上下文口径）

用户更新产品决定：`record`、`required` 正式保留，取消普通同名 Identifier 兼容；以下 R 项覆盖 K 清单中两词的旧分类（其余上下文词、`init` 双用途、`function` 边界不变）。

- [x] R-1 将 `record`/`required` 正式录入 `KeywordType`/专用 `LangTokenType`（追加保持旧编号），从 `ContextualKeywordType`/Registry 移除且不移动其余枚举数值；Parser 按专用 Token 分派；无转义语法。
- [x] R-2 旧测试/语料中的同名标识符迁移（`record`→`accumulate`/`payload`/`item`，`required`→`requiredValue`），受影响基线坐标记录于 `test.md §15.2` 与 `2.0-conflict-ledger.md §10`。
- [x] R-3 补保留字非法命名位置拒绝、完整词边界、字符串/注释隔离、无转义、LSP 补全/语义/rename、Token 编号与字节码兼容回归；按 Parser→解释→IL→VM 顺序通过三端 Stage 2 语料及专项。
- [x] R-4 同步 Grammar/EBNF（71 个保留字一致）、MODE_SUPPORT/CHANGELOG、Parser 差分 golden/manifest（140/111/20204/29）、syntax/scenario Catalog 与 resource-index；默认七项目门禁复跑 `20261217T145311Z-f57c6fe9` 退出 0（6956 项，通过 6954、跳过 2、失败 0）。
- [ ] R-5 等 Codex 通知完成 `AGENTS.md`/`DEVELOPMENT_WORKFLOW.md`/`design.md`/`keyword-audit.md` 产品分类决定后，更新 `keyword-audit.md` 迁移结果段；本轮按约束未编辑这四文件。
- [x] R-6 停止写入并汇报差异、证据、缺口交 Codex 统一安排 agy 复审；未进入后续阶段、未提交推送、未切换模型/分支/工作树、未调用其他代理。

## 2026-12-17 Codex/agy 复审 3 修复清单

- [x] R3-P1-1 删除 B5 虚构全局函数 API/Catalog（16 条），仅保留实例链式 `.AsLazy()`/`.OfType<T>()` 与真实全局函数；同步文档、重生成 scenario Catalog 并验证无残留（`test.md §16.1`）。
- [x] R3-P1-2 补齐 IL record 主字段默认值、init 命名重排/默认填充，参数错误为 `ArgumentError`/`Old8Exception` 不被 `TypeBuilder` catch 吞；三端默认/命名/错误回归通过（`test.md §16.2`）。
- [x] R3-P1-3 VM init-only 权限改真实构造/初始化生命周期，`finally`/异常路径收口；顶层同名 `init(obj)`、构造后 `obj.init` 与失败泄露对象负例三端一致拒绝（`test.md §16.3`）。
- [x] R3-P2-4 LSP 语义高亮改 AST/声明区间真实语境分类，修复跨行访问器、块首同名、extern 调用约定与 nameof 作用域；Parser 成员 `.nameof` 不误判，保留普通同名绑定（`test.md §16.4`）。
- [x] R3-P2-5 恢复抽象方法重复返回类型注解拒绝（`test.md §16.5`）。
- [x] R3-P2-6 拒绝重复 required、支持无类型 required 字段校验、补齐继承链 required 标记与 IL 校验、更新 MODE_SUPPORT IL 私有/受保护属性阶段差异，并补基类 required + 子类 init/super.init/初始化器三端组合回归（`test.md §16.6`）。
- [x] R3-T-1 按 Parser→解释→IL→VM 顺序跑专项（Parser 29、差分 8、LSP 7、Backends 13、Scenario 1）与默认七项目 Release 门禁 `20261217T153032Z-73fb78e4`（6971 项，通过 6969、跳过 2、失败 0）；资源索引/布局/diff 检查通过（`test.md §16.7`）。
- [x] R3-T-2 停止写入并汇报差异、证据与缺口交 Codex 直接安排 agy 复审；未进入第三/第四阶段或 2.1 以后，未改四份 Codex 负责文件，未提交推送/切分支/建工作树/调用其他代理（`test.md §16.8`）。

## 2026-12-17 Codex/agy 复审 4 修复清单

- [x] R4-P1-1 修复 4 处 IL 构造/对象初始化发射路径的 init-only 守卫生命周期：改为实参预求值局部变量 + `init` 方法体 catch 收口 `PropertyInitGuard.End` + 初始化成员逐项 `SetMemberGuarded`（C# try/finally）+ 展开构造 `InvokeInitGuarded`（C# try/finally），移除带栈值内联异常块；普通/泛型/record、构造器抛错、初始化器 RHS/setter 抛错、展开与嵌套初始化三端回归通过（`test.md §17.1`）。
- [x] R4-P2-2 LSP 补全按光标实际语境过滤 8 个上下文关键字，保留 `record`/`required` 保留字补全及同名变量、成员补全；访问器/extern/表达式延续/类体与顶层位置回归通过（`test.md §17.2`）。
- [x] R4-P2-3 Parser `nameof` 覆盖局部变量、函数/委托参数与省略 `func` 声明的名字绑定及花括号词法作用域；保留顶层声明全文件可见、成员 `.nameof` 不误判与既有名字优先规则；Parser 与三端回归通过（`test.md §17.3`）。
- [x] R4-T-1 按 Parser→解释→IL→VM 顺序跑专项（Parser 77 + 差分 8、LSP 80、Backends Stage2 18/27、Architecture 74）与默认七项目 Release 门禁 `20261217T160627Z-f39c79ff`（6981 项，通过 6979、跳过 2、失败 0）；资源索引/布局/diff 检查通过；仅同步本 change 台账、task 与 test（`test.md §17.4`）。
- [x] R4-T-2 停止写入并汇报差异、证据、实际自测与缺口交 Codex 核验；未进入 2.1 及以后/第三/第四阶段，未改四份 Codex 负责文件，未提交推送/切分支/建工作树/调用其他代理（`test.md §17.5`）。


## 最终验收

- [x] agy review5 对第二阶段完整差异独立只读复审通过，证据与非阻断边界见 test.md §18。
- [x] Codex 复审后整体门禁通过，额外对账既有跳过清单漂移已记录（test.md §18.1）；按授权以本阶段完整差异作一次本地提交。

## 2026-12-17 3.0 修复轮 R1（分派 `OLD8-S3-0-PILOT-01`）

- [x] R1-1 按 `projectContext.Key` 隔离就绪度错误文件检查（同项目 + 当前文件显式非动态 import 目标）；截断/扫描错误仅作通用降级原因，不泄漏其他项目 URI。
- [x] R1-2 旁路对照器独立遍历全部 Identifier/This/Super token 调 `ResolveToken`；移除跨 URI 预过滤；空文档仍检查残留 occurrence；同位置重复 occurrence 报未解释 `DuplicateModelOccurrence`。
- [x] R1-3 `ComputeDependencyExportVersion` 纳入导出符号签名（类型/注解/参数默认值/params、泛型、继承/接口/flags/成员等）、磁盘快照 `LastWriteUtc`/`Length` 及显式 import 外部/跨根目标。
- [x] R1-4 动态接收者 `TargetTypeUnknown` 不附 `O8-SEM-001`；标准库 import 识别为 BuiltIn；推测绑定非可调用目标保留 `O8-SEM-002`；`AddUnknown` 聚合透传诊断编号。
- [x] R1-5 配置保留 `RawMode` 区分 `explicit-unspecified`/`explicit-invalid` 与 `manifest-invalid`；Blocked 不产出 `ModeLimitations`；缓存键纳入 `IsValidManifest` 与 `ModeSource`。
- [x] R1-6 补齐多项目隔离、签名/外部依赖变更、成员访问（含命名参数键、record/init）、标准库/Blocked Gui、模式来源与对照器负例等边界回归；新增 7 项测试。
- [x] R1-7 删除不可达 `IsAmbiguous` 分支；统一 `SemanticAnalyzer` 内置名称集合与缓存复用；`SemanticBindingComparison` 显式暴露 `IsStale`/`StaleReason`，仅位置漂移类差异可被过期解释。
- [x] R1-自测：`ReadOnlySemanticModelTests` 17/17、LanguageServer 746/746、Architecture 74/74 均退出 0；详见 `test.md §20`。未进入 3.1–3.6/第四阶段，未提交推送或改全局配置，整体门禁留待 Codex 审核后运行。

## 2026-12-17 3.0 修复轮 R2（分派 `OLD8-S3-0-PILOT-01`）

- [x] R2-1 移除 `SemanticAnalyzer` 进程静态 `BuiltInSymbolNames` 缓存；`ExtractBuiltInFunctionNames()` 每次调用重新 `GlobalFunctionInitializer.EnsureInitialized()` 并从 `GlobalFunctionRegistry`/`NativeLibraryRegistry` 新建独立集合，`Analyze()` 每次初始化 `_builtInFunctions`，`ResolveIdentifier` 恢复读取 `_builtInFunctions` 加 `BuiltInTypes`/`BuiltInRuntimeNamespaces`，保持原取名与未定义判定语义。
- [x] R2-2 `ReadOnlySemanticModelBuilder.Build` 每次取一次独立内置符号快照（`ExtractBuiltInSymbolNames()` 复用函数名提取方法并合并内置类型/命名空间），经 `SidecarState` 传给 `ResolveSpeculativeOrBuiltIn`，不跨 Build 缓存可变全局名单；移除 `IsBuiltInSymbolName` 静态入口。
- [x] R2-3 新增安全隔离回归 `BuiltInSnapshot_TracksRuntimeGlobalFunctionRegistrationWithoutPollutingRegistry`：唯一随机探测名 + `try/finally` 仅 `Unregister` 该名，不清空注册表、不覆盖既有函数；覆盖注册前未定义、注册后同一 `SemanticAnalyzer` 再 `Analyze` 与新建 `Build` 识别为 BuiltIn、注销后恢复未定义。
- [x] R2-4 记录 agy 非阻塞边界：`SemanticBindingDifferential` 的过期解释仅覆盖名称漂移（`occurrence.Name != tokenName`），依赖行号变化导致模型过期时若同位置同名身份差异（IdentityMismatch/Reference/BindingSource/Speculative）仍需先重建模型（详见 `test.md §21`）。
- [x] R2-自测：`ReadOnlySemanticModelTests` 18/18、LanguageServer 747/747、Architecture 74/74、`git diff --check` 均退出 0；详见 `test.md §21`。未进入 3.0 以外阶段，未提交推送/切分支/建工作树/改全局配置。

## 2026-12-18 第四阶段审核修复 R1 与复合赋值迁移（审核报告 `evidence/stage4-review-r1.md`）

> 本清单覆盖此前第四阶段交付声明中与 R1 报告冲突的部分：`await using`（4.3）改为按计划真实暂缓未发布，其余 3 P0 / 3 P1 / 2 P2 与用户追加语法迁移均已完成；逐项证据与命令见 `evidence/stage4-r1-fix-evidence.md` 与 `test.md` 第四阶段 R1 章节。

- [x] P0-1 4.5 扩展方法会话级隔离：`ExtensionMethodScope` + `VariateManager.Extensions` 在克隆/模块管理器共享；解释器/IL 解析统一走 `ScopedInstanceMethodResolver`，不再写入进程级 `InstanceMethodRegistry`；官方源码模块 `import "Scope"` 三端按需注册 `object.Let/Also`；补同进程未导入会话不可见回归与 `ExtensionMethodPrecedenceTests` 重写。
- [x] P0-2 4.3 真实暂缓：移除 `await using` Parser 降级与 `__Old8AwaitUsingRelease` 注入/helper；解析期明确拒绝并提示显式 `try/finally` + `await DisposeAsync()`；无 `exception` 局部覆写/合成 AST 降级；正式语料与场景改为显式回退范例并三端验证，文档/计划/边界同步标明 4.3 暂缓。
- [x] P0-3 权威文档与 Catalog：更新 `Old8Lang_Grammar.md`、`Old8Lang.ebnf`、`API_REFERENCE.md`、`MODE_SUPPORT.md`、`CHANGELOG.md` 与 `tests/Catalog/{syntax,api,scenario}-catalog.json`；刷新资源索引并通过布局检查；保护文件 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md` 哈希未变更。
- [x] P1-1 4.1 泛型 union 持久化与特化标签字段类型替换；字节码 v2.2 往返测试覆盖显式泛型模式与严格 JSON；更正新旧读写矩阵表述（新读旧、未知高版本拒绝、篡改头拒绝区分）。
- [x] P1-2 4.2 Result 捕获边界：显式排除取消/内部致命故障/宿主退出；VM 异步 worker 宿主作用域修复保留业务/内部错误类型；补自定义 `InternalError` 与真实 `CancellationTokenSource` 令牌取消三端回归。
- [x] P1-3 4.6 VM 冻结集合：`List.Add` 统一 `IlValueBridge.Wrap` 保真对象/null；`TryAdd`/`TryRemove`/`AddList` 补齐 `EnsureMutable` 三端错误一致；VM `NullLangValue` 与 null 相等语义修复；补三端回归。
- [x] P2-1 4.1 union 同标签后带守卫/部分负载分支不可达规则修复；LSP 接入 union 上下文高亮、顶层补全、类型标签成员补全与声明/引用重命名回归。
- [x] P2-2 4.6 分配测量剥离对照/验证开销并更新 `test.md` §9 数据；修正 `test.md` 批次状态与过期第四阶段表述。
- [x] 追加授权：六种复合赋值统一迁为 `??<-`/`+<-`/`-<-`/`*<-`/`/<-`/`%<-`（不保留旧拼写别名；`LangTokenType` 数值不变）；完成词法最长匹配/紧接负数、Parser 与三模式求值/单次求值测试、正式语料/文档/Catalog 更新与 4.4 评审事实依据更新；受保护 `Docs/examples/*` 旧拼写保持未改并记录真实冲突。
- [x] Parser→解释→IL→VM 逐级与定向/架构/索引验证：Parser 1370/1370、Runtime union 7/7、Backends Stage4/字节码/扩展/迁移、LanguageServer 13/13、Architecture 74/74、ScenarioInventory 1/1、资源索引与布局检查均通过；详细日志与最终门禁见 `test.md` 第四阶段 R1 章节与 `evidence/stage4-r1-fix-evidence.md`。
- [x] 最终默认七项目门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出码 0：runId `20261218T133654Z-0921e0c6`，产物 `tests/artifacts/20261218T133654Z-0921e0c6/`，日志 `logs/stage4-r1-final-gate-2.log`（7236 总计 / 7234 通过 / 2 既有跳过 / 0 失败；上一次 `20261218T133233Z-40c92e89` 单项 CompileChurn 时序抖动失败记录于 `logs/stage4-r1-final-gate.log` 与 `test.md` R1.3）。
- [x] 停写并交接 Codex 主会话亲自审核（不启动审核代理/agy/派人；未暂存/提交/推送/建分支/工作树/发布；仅本地合成验证；保护文件哈希复核一致）。

## 2026-12-18 第四阶段审核修复 R2（审核报告 `evidence/stage4-codex-review-r2.md`，4.4 补充核验 `evidence/stage4-44-codex-verification.md`）

> 清单覆盖 R2 退回 5 项；逐项根因/修复/测试见 `evidence/stage4-r2-fix-evidence.md` 与 `test.md` 第四阶段 R2 章节。

- [x] R2-1 union 封闭标签构造与重调 init 守卫：Parser 合成 init 首条语句调用内部守卫；三端 `UnionRuntime.ValidateUnionInitCall` 校验标签集合、负载槽位/类型（泛型替换）与重复初始化，违规统一 `TypeError`；覆盖未知标签、错误负载、重调 `init`、合法标签负载同等校验与普通类构造不回归。
- [x] R2-2 JSON 声明/泛型身份与旧格式边界：新版必填 `$union/$unionId/$typeArgs/$tag/$payload`；外部模块键项目相对/临时内部相对/末尾至多两段，虚拟 `<ResultPrelude>` 原样；三端类型实参规范化；错误声明/模板/泛型/旧格式拒绝并文档化迁移规则；更新正式语料 `e1_union_identity.old8`、期望、VM v2.2 序列化与文档。
- [x] R2-3 Result.FlatMap 兼容 E 与 Map 类型/身份：`FlatMap` 校验相同声明身份与规范化 E 相等或 `any`/`object` 动态边界，不兼容/非 Result 统一 `TypeError`；`Map` 成功返回 `Result<any, E>` 保留身份/E，Err 原对象透传；三端回归与文档同步。
- [x] R2-4 CaptureAsync 符号注入、同名优先与模块隔离：按符号引用（排除 `.`/`?.` 成员）注入，顶层同名声明优先，不新增关键字；`BuildModule` 强制模块独立注入并统一 IL/VM/Runtime 模块源码加载；修复 IL 模块函数表/全局槽位隔离与 VM 模块异步函数解析、常量池共享与模块类回退；覆盖函数引用、高阶传递、直接调用、主/模块同名声明与模块隔离回归。
- [x] R2-5 4.4 阻塞评审重写：`design.md` 4.4 区分已解除（六符号赋值词法迁移）、已有验证（旧问号表达式兼容）与未定义规则/未完成验证（候选消歧/优先级/`T?` 嵌套、返回兼容 E、循环/闭包/await/finally/defer/显式异步清理轨迹）；不把候选被拒绝当歧义证据、不宣称所有阻塞完成；明确 `await using` 已暂缓；将“旧合法语料零变化”限定为除已登记复合赋值迁移外未启用新后缀传播；不发布后缀 `?`。`test.md §7` 同步。
- [x] 定向验证：Parser 120 + 4.4 专项 62、Runtime union 7、Backends Stage4/模块/序列化 216、LanguageServer 285、Architecture 74、Conformance 1279、14 个 stage_4 入口 `-s/-f/-il/-vm` 全部通过；四探针复核满足要求；资源索引/布局/场景清单更新通过。
- [x] 最终默认七项目门禁正常全量运行并记录：`logs/stage4-r2-final-gate.log`、runId `20261218T140713Z-e1e07c2e`、产物 `tests/artifacts/20261218T140713Z-e1e07c2e/`、EXIT_CODE=0，7241 总计 / 7239 通过 / 2 既有跳过 / 0 失败（Parser 1370、Conformance 1279、Runtime 408、Backends 2785+2、Libraries 170、LanguageServer 762、Integration 465）。
- [x] 停写并交接 Codex 主会话亲自复审：未启动审核代理/agy/派人；未暂存/提交/推送/建分支/工作树/发布；仅本地合成验证；保护文件哈希一致。

## 2026-12-18 第四阶段审核修复 R3（审核报告 `evidence/stage4-codex-review-r3.md`）

- [x] R3-1 外部 JSON 声明身份碰撞修复：`UnionRuntime` 不再按临时顶层/末尾段数截断；项目/包内 `project:<逻辑项目/包身份>:<转义完整相对路径>`（`o8package.json` name 优先，否则 `.git`/`Old8Lang.slnx` 根目录名），独立脚本 `standalone:<转义规范化绝对路径>`；未知/截断/旧格式身份拒绝并文档化迁移与项目重定位/独立脚本移动边界；修正注释与文档。
- [x] 补齐持久化 IL 独立加载 union 相等视图（`RecordRuntime.TryGetIlRecord` 从 `IlUnionMetadataAttribute` 恢复），并增加持久化 IL JSON 往返与 VM v2.2 字节码带路径身份往返测试。
- [x] 正式回归：同项目不同目录同尾路径、不同 `.git` 根同相对路径、不同包名同路径、同声明往返、项目整体重定位、独立脚本移动拒绝、IL 持久化、VM 字节码往返；`e1_union_identity.old8`+manifest 去除路径相关原始 JSON 输出并刷新索引。
- [x] 定向验证：Backends 相关 78/78、Conformance 1279/1279、14 入口四级顺序全部通过、R3 碰撞与 R2 四探针复核满足、资源索引/布局/场景清单退出 0。
- [x] 最终默认七项目门禁正常全量运行并记录：`logs/stage4-r3-final-gate.log`、runId `20261218T142020Z-1ffdf63b`、产物 `tests/artifacts/20261218T142020Z-1ffdf63b/`、EXIT_CODE=0，7245 总计 / 7243 通过 / 2 既有跳过 / 0 失败（Parser 1370、Conformance 1279、Runtime 408、Backends 2789+2、Libraries 170、LanguageServer 762、Integration 465）。
- [x] 停写并交接 Codex 主会话复审：未启动审核代理/派人，未暂存/提交/推送/建分支/工作树/发布；保护文件哈希一致，原始审核报告未改。


## Codex 最终验收（2026-12-18）

- [x] 本会话 R4 全范围复审并修正无包名同根名项目身份碰撞，相关 74 项及新增两项三端回归通过。
- [x] Codex 正常默认七项目最终门禁 7245 通过、2 既有跳过、0 失败，退出 0，原始失败与复测记录见 test.md 最终验收节。
- [x] 用户保护指纹与排除清单核对一致，按授权仅本阶段一次本地提交，不推送。
