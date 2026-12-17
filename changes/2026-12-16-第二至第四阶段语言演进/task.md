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
- [ ] C1 在现有推断/求解器上补调用上下文、候选隔离、Lambda 入参和泛型返回类型、递归停止条件。
- [ ] C1 简写单独评审，记录接受或暂缓的证据。
- [ ] C2 可空状态、控制流、失效规则、异常出口和安全修复。
- [ ] C3 有限域、guard、不可达与补全分支。
- [ ] C4 检查级别与已有 --no-type-check / 推断开关的映射，新增 CLI 和文件头、配置优先级、无执行语义检查。
- [ ] C4 后端能力差异、未知覆盖范围、项目隔离与模式切换。
- [ ] C5 扩展已有成员提示、内联类型、签名、代码操作与重命名服务，补新增语义及版本/撤销回归，不重建通用功能。
- [ ] 3.5 使用旧代码、误报样本与实际协议验证兼容性，记录默认策略。

## 第四阶段

- [ ] E1 标签身份、构造、泛型、匹配、跨文件穷尽和持久格式。
- [ ] E2 Result 组合、成功 null、捕获边界、取消和异步结果。
- [ ] E3 await using、部分构造、逆序释放、故障优先、状态机恢复。
- [ ] E2 后缀传播与显式展开对照，决定发布或保留显式 API。
- [ ] E4 作用域扩展的可见性、单次回调和别名取舍。
- [ ] E5 快照、更新、键规则、桥接隔离与分配比较。
- [ ] 4.6 重跑贯穿项目与全部门禁，公开已稳定能力和待评审功能的边界。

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
