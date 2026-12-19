# 异常增强执行清单

[需求](spec.md) · [设计](design.md) · [实施阶段](plan.md) · [测试记录](test.md)

状态截至 2026-12-17。方案编写与功能实施分开计数。S0–S10 已完成并有证据（[test.md §8–§18](test.md#8-s0-旧基线实测记录2026-12-16)），agy 首轮审核的 10 项发现与第二轮审核的 6 项发现均已核实并修复/补证/准确披露（[test.md §19–§20](test.md#20-agy-第二轮审核修复记录2026-12-17)），最终默认门禁与性能严格档均为 0 失败（§20.4）。当前停在 `master` 工作树等待 agy 复审，未提交、推送或创建分支/工作树。

## 方案交付

- [x] 汇总 EX01–EX13 的用户场景、优先级和范围。
- [x] 核对现有语法、模式文档、错误层次、主要执行入口与相关测试源码。
- [x] 定义语法、API、兼容策略、实现分层、实施顺序及撤回边界。
- [x] 编制验收矩阵和实测记录模板。评审通过与功能交付另行记录。

## S0　现状取证 · EX13 · B

- [x] 记录提交、SDK、平台、配置、现有变更及旧版编译产物来源。
- [x] 对照 EBNF、Parser AST 和现有旧脚本，确认单名、弃元、空头、过滤、单语句 finally、孤立 try 和跨行 throw。
- [x] 对照解释、IL、VM 的载荷、父类命中、隐式绑定、同名遮蔽、过滤失败及控制流。
- [x] 复核历史 IL 成员读取、直接 return 和 finally 限制，区分已修复、仍可复现、文档落后。
- [x] 导出内置类型、继承、码、可见成员与调用方式。验明同名函数及模块行为。
- [x] 记录单任务、多失败、取消和清理二次失败的旧表现。确定兼容项处置。

## S1　共享错误能力 · EX01、EX03 · C、W

- [x] 设计共享类型描述和稳定构造白名单，区分引擎构造与语言公开构造。
- [x] 保持语言值和宿主异常的映射边界。原值、主体、传播记录分开，排除引擎内部控制信号。
- [x] 实现每次抛出的位置和调用帧，绑定、typeof、成员访问、错误码与简短输出同源。
- [x] 提供构造签名、命名参数、默认码、Data 与 HttpError.StatusCode，保留 Error 输出函数。
- [x] 实现 Wrap 的活动记录查找、空值、重复标量、引用身份和无现场时的回退。
- [x] 核查宿主隔离、作用域目录传递、无错路径分配以及跨模式入口。

## S2　业务异常 · EX02 · C

- [x] 接通类型注册与父类解析。验证普通类、同名导入、别名和模块内身份。
- [x] 未声明 init 的子类透传构造。显式 init 校验 super 初始化次数、失败和继承字段。
- [x] 处理诊断保留成员冲突，验证父类捕获、子类方法、用户字段和错误码独立性。
- [x] 验证默认继承映射没有新增或丢失旧匹配。候选层次调整保持单列。

## S3　重抛与异常链 · EX04、EX05 · P、R、H

- [x] 扩展 ThrowStatement、位置和共享操作数解析，区分无值、空值、显式空原因，补 AST 遍历。
- [x] 引入处理器上下文栈与函数边界。完成裸 throw 的独立四关。
- [x] 增加 from、求值顺序、显式抑制、隐式 Context 和异常链查询，完成第二轮四关。
- [x] 保留原记录，处理同一业务对象显式再抛和原始载荷重抛。
- [x] 验证嵌套 catch、重赋值、无匹配、跨 await、生成器暂停和迭代器关闭。
- [x] 确定 VM 操作码和版本兼容策略，完成首次持久化复核。

## S4　捕获和筛选 · EX06、EX07 · P、U

- [x] 以有名子句替换 catch 元组，更新所有解构、索引、克隆、符号表和状态机扫描。
- [x] 完成联合类型捕获的四关，覆盖省略变量、弃元、父子重叠、同名和无条件兜底。
- [x] 单独实现 where 过滤器作用域回收、失败隔离、非布尔结果和挂起诊断。
- [x] 验证有副作用的过滤器只调用一次，处理体失败不会落到同层下一候选。

## S5　成功分支 · EX08 · P、E

- [x] 增加 ElseBlock 及词法恢复，检查顺序、孤立、重复和嵌套。
- [x] 定义正常出口、分支交集与循环保守规则。让 LSP 与语义检查使用同一信息。
- [x] 处理普通执行、IL leave 目标、VM 保护区、挂起恢复和提前释放。
- [x] 验证正常、已处理、未处理、重抛、返回、循环转移、清理二次抛错。

## S6　throw 表达式 · EX09 · P、X

- [x] 新增 ThrowExpression 和基础 Visitor 方法，预览、运行生成器，检查生成文件一致性。
- [x] 实现 ?? 末项、match/switch 结果、三元分支，逐项走四关。明确嵌套括号及 from 终止条件。
- [x] 实现无正常出口推断、短路、全抛分支、异步操作数暂存和正确行列。
- [x] 验证 IL 汇合点、VM 调用方栈、重复求值及不可达分支副作用。

## S7　诊断 · EX10 · D

- [x] 补齐帧元数据、位置信息、时间、请求标识和建议。验证没有源码映射的运行。
- [x] AddNote 和 Notes 支持追加及快照。Frame、Data 和链按设计保留身份。
- [x] Format 实现链呈现、源码片段、聚合成员及截断。ToDict 实现固定字段、深度及宽度预算。
- [x] 检查控制台短输出、结构化输出、循环引用、超大数据、用户回调、跨任务及宿主隔离。

## S8　参数检查 · EX11 · G

- [x] 接通 ArgumentError 的四个静态方法，核验每个后端的参数分派和返回类型。
- [x] 检查 null、空集合、空白字符串、边界相等、逆序区间、负零、NaN、惰性序列。
- [x] 验证错误码、调用点、参数求值次数和 LSP 签名。

## S9　多任务失败 · EX12 · A

- [x] 实现手工聚合、快照、Count、Flatten 和独立诊断输出。
- [x] 获取各任务真实终态及输入槽位，保留单错记录、取消状态、多错顺序和重复槽位。用户已决定“按 design §7.2 切换”，共享 `TaskWhenAllCollector` 按输入槽位收集并在全部结束后判定；证据见 [test.md §17.7](test.md#177-taskwhenall-切换实测记录2026-12-16)。
- [x] 接通解释路径、IL 静态和动态调用、VM 静态分派、异步恢复与任务回调。解释走 `TaskLangValue.WhenAll`，IL 静态/动态统一进 `RuntimeWhenAll`，异步状态机专配取消映射，VM 通过 `Exception.Data` 载荷桥保留原始语言值；回调 `Then`/`Catch`/`Finally`/`ContinueWith` 终态一致且只触发一次。
- [x] 复核原有 WhenAny、WaitAll、Thread、Join 和普通 await 行为，补首错迁移示例。复核见 [test.md §17.6](test.md#176-whenany--waitall--threadjoin--普通-await-复核2026-12-16)：四类成功路径三模式一致；迁移示例已写入 `Docs/API_REFERENCE.md` §3.9.2；两个既有缺口记入 `changes/Todo.md`。
- [x] 并发与性能组按专用档建例，不把计时或 Sleep 测试混入默认档。新增 `ExceptionBaselineCrossModeTests.TaskPerformance.cs`（标 `Category=Performance`，256 槽位多错聚合与成功保序），仅随 `performance.runsettings` 运行；结果见 [test.md §17.7](test.md#177-taskwhenall-切换实测记录2026-12-16)。

## S10　每批交付检查 · EX13 · I

> 已按“仅记录已交付范围”更新 `Docs/CHANGELOG.md`、`Docs/API_REFERENCE.md`（错误对象/`AggregateError`/参数检查/业务异常/`Task.WhenAll` 结束结果）、`Docs/MODE_SUPPORT.md` §8 异步矩阵、`Docs/Old8Lang_Grammar.md` §5.11 与 `Docs/Old8Lang.ebnf`。清单、门禁、旧产物与回退演练证据见 [test.md §18](test.md#18-s10-交付检查实测记录2026-12-16)。

- [x] 逐项确认新增语法按顺序完成 Parser、解释、IL、VM，并留有每关记录。
- [x] 跑相关 Runtime、Backends、LanguageServer、Integration 与必要的架构和字节码测试。
- [x] 核验语言服务中类型解析、补全、诊断范围、未知成员和不完整编辑状态。
- [x] 更新语法、API 和场景清单，按需登记共享文件 manifest。检查目录布局和稳定 ID。
- [x] 更新正式 EBNF、语法、API、模式矩阵及精简 CHANGELOG。仅记录已交付范围。
- [x] 执行完整 Conformance、默认七项目门禁及本批涉及的专用档，列出已有失败与新增失败。
- [x] 复核旧脚本与旧字节码，完成可独立回退演练，记录最终可交付范围和未交付项。

## 审核修复（agy 首轮，2026-12-16）

> 本节为首轮当时清单；第二轮修复、当前计数与最终门禁见下方“审核修复（agy 第二轮，2026-12-17）”。

- [x] 1 `IlValueBridge.ToTaskLangValue`：核实成功数组/列表映射与取消保持已在当前树生效；新增普通数组任务取消不映射用例，确认非 `WhenAll` 取消不被误映射。
- [x] 2 字节码版本：当前写出 2.0、1.2 只读兼容；`VMBytecodeSerializationTests` 46/46，旧 314/929 字节夹具读回执行。
- [x] 3 `ClassMetadata`：核实显式 `init`、声明/初始化位置与成员位置序列化往返已有用例并通过。
- [x] 4 `Task.WhenAll`：修复 IL 动态 await 取消映射（`AwaitTaskLangValue`/`AwaitGeneralTask`），新增未类型化 await 取消跨模式回归；派生 `Then`/`ContinueWith`/`Finally` 继承组合取消标记。
- [x] 5 同名模块业务异常与别名可见性：回归通过（`ErrorFoundationCrossModeTests` 20/20）；限制写入 `MODE_SUPPORT`/`CHANGELOG`。
- [x] 6 文档：修正 `from` 求值顺序、catch/where、单语句 finally、`match` 中 `throw` 示例与 EBNF 产生式。
- [x] 7 `TryElseDefiniteAssignmentValidator`：修复嵌套 try/else 误报（累积已知赋值）与跳过作用域漏报（LINQ 子句扫描）；新增跨模式与 LSP 回归。
- [x] 8 聚合错误子项传播记录：核实 `AttachBodyRecord` 保留子项记录，`ManualAggregate_KeepsChildThrowRecords_AllModes` 通过。
- [x] 9 VM 帧、LSP I05 与报告矛盾：明确 VM 同函数直接抛出 1 帧、跨函数 0 帧；补 I05 场景；清理过期计数/版本/派生任务/签名描述。
- [x] 10 无关变更来源：两个其他 change 的 10 个文档与资源索引 IDE 条目为 S0 前工作树既有，未删除/回退；资源索引全量刷新后 1289 校验通过。
- [x] 最终验证：默认门禁 0 失败（Parser 1178、Conformance 1079、Runtime 318、Backends 2678+2 跳过、Libraries 170、LanguageServer 703、Integration 459）；性能严格档 0 失败；`git diff --check` 与反向应用检查退出码 0。


## 审核修复（agy 第二轮，2026-12-17）

- [x] 1 同名模块异常：逐模式 CLI 复测确认模块别名导入同名业务类三模式正确区分；纠正 `MODE_SUPPORT`/`CHANGELOG`/`test.md §10.3/§19`/`changes/Todo.md`，准确披露解释器选择性导入重复定义与原类名泄漏，未扩大改模块解析。
- [x] 2 任务回调：IL `TaskCatchMethod` 成功路径 `IlValueBridge.Unwrap`；解释/IL/VM `Then`/`ContinueWith`/`Finally` 普通取消保持 `Canceled` 不触发回调，仅组合取消映射语言错误；新增成功/失败解包与普通取消跨模式回归（状态 -f `Canceled`、-il `6`、-vm `4`）。
- [x] 3 VM 业务异常载荷：`HandleException` 改用 `LangThrownException.GetNativePayload()`；新增异步业务异常 `e == orig` 与 `orig == e` 双 true 回归。
- [x] 4 聚合错误：同一主体多槽位记录改为 `MemberRecords` 与 `Errors` 平行保存，修复 `ToDict`/`Flatten` 丢记录与覆盖；删除旧 CWT 死代码；新增重复槽位记录与 `Errors` 门控回归。
- [x] 5 `TryElse`：补齐嵌套 else 运行时作用域捕获（`VariateManager` 最近未封口条目 + `TryStatementRuntimeExtensions`）与 switch default、catch filter、async-for 变量回归；新增 6 项跨模式 + 3 项 LSP 回归。
- [x] 6 覆盖与统计：`Task.WhenAll([])` 三模式空结果、X03 全抛分支/参数保序、X04 异步 `throw` 惰性、S4/S5/S6 2.0 字节码往返执行用例补齐；报告统计按最终门禁更新，未解决项记入 `changes/Todo.md`。
- [x] 最终验证：默认门禁 0 失败（Parser 1178、Conformance 1079、Runtime 318、Backends 2697 含 2 既有跳过、Libraries 170、LanguageServer 706、Integration 459）；性能严格档 0 失败；重点 Backends 过滤 151/151、LSP 回归 22/22；`git diff --check` 与反向应用检查退出码 0；两个其他 change 的 10 个既有脏文档保持未动。


## 审核修复（agy 第三轮低危项，2026-12-17）

- [x] 1 `BytecodeFile.ValidateFunction`：catch/finally 非 `-1` 起点增加 `>= 0` 约束，拒绝 `-2` 等畸形偏移；新增四项 `BytecodeReader_RejectsExceptionTableOffsetsBelowMinusOne` 回归，保留 `-1` 合法缺省语义。
- [x] 2 核对并删除不可达 `StaticClassCompiler.CompileTaskWhenAll` 与 `"WhenAll"` 分支；真正路径 `DotOperatorILHelper.GenerateTaskWhenAll`/`RuntimeWhenAll` 保留，三模式 `Task.WhenAll` 回归通过。
- [x] 3 `Docs/CHANGELOG.md` 错误对象补 `Column` 并披露 VM `Frames` 边界（`API_REFERENCE.md` 同步）；`test.md §18.6/§19.2/§20.4` 标注历史快照并指向 §21 当前统计，未跟踪数按最终实测记录。
- [x] 4 新增 `RawPayloadEquality_LeftAndRightOrder_AllModes`（五种载荷双向相等）；扩展 `TaskWhenAll_EmptyInput_CompletesWithEmptyResult_PerMode` 覆盖空数组变量 `[]` 与空列表 `{}`。
- [x] 最终验证：默认门禁 0 失败（Parser 1178、Conformance 1079、Runtime 318、Backends 2702 含 2 既有跳过、Libraries 170、LanguageServer 706、Integration 459）；性能严格档 0 失败；重点 Backends 156/156、LSP 22/22；资源索引 1289 与布局检查通过；`git diff --check` 与反向应用检查退出码 0；两个其他 change 的 10 个既有脏文档保持未动。
