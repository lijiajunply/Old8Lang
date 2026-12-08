# 执行清单

## 方案制定（本次）

- [x] 阅读 Todo，区分 13 项候选、1 项偶发排除、1 项历史未复现与 1 项已完成。
- [x] 按文档索引核对开发流程、程序集边界、测试规范、类型注解与模式支持。
- [x] 核对关键源码入口，区分源码证据与待验证根因。
- [x] 建立 spec/design/plan/task/test 并补入口索引。

## 修复实施（后续，尚未开始）

- [x] P0：逐项最小复现、三端当前基线、V01 复检、确定 null 契约测试矩阵。
- [x] P1/G1：R03 object 返回 null。
- [x] P1/G1：R05 动态 null 入值类型槽。
- [x] P1/G1：R06 带注解全局后续写入。
- [x] P1/G1：R07 引用 null 跨模式对齐。
- [x] P2/G2：R04 参数算术赋值。
- [x] P2/G2：R09 实例字段算术赋值。
- [x] P3/G5：R12 推导式调用实参栈。
- [x] P3/G5：R11 嵌套投影结果与临时槽。
- [x] P4/G7：R13 字符串 for-in。
- [x] P5/G3：R08 全局对象返回与成员访问。
- [x] P5/G3：R10 同步闭包捕获形参。
- [x] P6/G4：R01 同步 lambda await。（未复现：探针三模式一致、`-il/-vm` 各 3 次稳定；按规则保留 Todo 未勾选，见 test.md §5 P6）
- [x] P7/G6：R02 锁包装器完整能力与异常安全。（三模式成员矩阵、错误与恢复、持久化 DLL、字节码往返、xUnit 12+1+59、Architecture 74，见 test.md §5 P7）
- [x] P8：完整验证、文档同步、据证关闭 Todo。（全量默认档 7812/0/3；MODE_SUPPORT/API_REFERENCE/CHANGELOG 三处同步；Todo 关闭 12 项、R01 保留；见 test.md §5 P8）

## 复审轮（agy review，2026-12-08）

- [x] P9-1：复审问题 1（R02/VM 锁解包）：`GetLockedValue`/`UpdateCore` 等经 `IlValueBridge.Unwrap` 再入栈与回调；p01 三模式 `ABC/ABC`，xUnit `R02_StringLockUnwrapMembers` 三模式通过。
- [x] P9-2：复审问题 2（R05/IL Operation 注解绕过）：`EmitOperationSetValueToIl` 写入注解并发射 null 守卫；`g1_reject_dynamic_null_local` 与 t2 声明期变体三端 TYPE_ERROR，xUnit `R05_OperationNullToAnnotatedLocal`。
- [x] P9-3：复审问题 3（闭包写回 null）：IL 六处闭包体 `InheritLocalVarAnnotations`（含持久化子管理器）；VM 捕获注解快照栈 + `VisitSetStatement` 捕获分支；p03/p03d 三端写入点拒绝，xUnit `R05_ClosureWritebackNull`。
- [x] P9-4：复审问题 4（int|double 与未知类型 null）：`TypeChecker` 联合拆分校验、未知类型名不默认可空；p04/p04c 三端拒绝，xUnit `R07_UnionWithValueTypeNull`/`R07_UnknownTypeNameNull`。
- [x] P9-5：复审问题 5（IL 动态锁成员）：动态成员反射映射补 `IncrementIlValue` 等；p05 三模式 `2`，xUnit `R02_DynamicReceiverLockIncrement`。
- [x] P9-6：复审问题 6（ReferencesName 误伤成员访问）：`GlobalVariableAnalysis.ReferencesName` 只计非成员标识符；p06 三模式 `ok`。
- [x] P9-7：复审问题 7（字段 null/`del` 注解/并发共享）：`AnyLangValue.ValidateFieldValue`、IL `EmitMemberNullGuard`/`GuardNonNullableFieldWrite`、VM `RemoveLocal/Captured/GlobalVariableType`、`_declaredGlobalTypes` 改 `ConcurrentDictionary` 整表共享；p07/p07b 三端符合预期，xUnit `R05_FieldWriteNull`/`R06_DelClearsAnnotation`。
- [x] P9-8：复审问题 8（正式回归）：正式 `.old8` 回归 16 套三目录共 48 个文件（CLI 复跑 48 组符合约定）；xUnit `TodoDeterministicGapRegressionTests` 19 项三模式通过；Architecture 74 通过；全量默认档 7831/0/3。
- [x] P9-9：复审问题 9（R05 基线矛盾）：test.md §5 P1 与 changes/Todo.md R05 条目按 `artifacts/p0/baseline/` 更正为「仅 -il 接受」。
- [x] P9-10：复审问题 10（文档）：Grammar §5.3.1 补非可空注解 null 接受范围；CHANGELOG 2026-12-08 语法组补 G1；MODE_SUPPORT 补 G1 契约条与 IL 已知限制 12–14。
- [x] P9-11：复审发现的无本次相关问题记入 `changes/Todo.md`（IL 无注解动态 null、未知类型非空值放行、`list<int> <- null`、VM async lambda 捕获观察待复检）。

## 第二轮复审轮（review.md #1–#7，2026-12-08）

- [x] P10-1：#1 高/IL 注解继承遮蔽：外层注解改存 `InheritedLocalVarAnnotations`，写入取注解读 `GetEffectiveLocalAnnotation`（本作用域优先，继承注解仅对捕获变量生效）；具名函数与 lambda 内层形参遮蔽三模式通过，xUnit `R14`。
- [x] P10-2：#2 高/IL `del` 不清注解：`AnnotationClearedFlags` + `RuntimeGlobals.Slot.AnnotationCleared` 运行期清除/重启用；`MayBeDeleted` 局部与 `DeletionAnalysis.DeletedNames` 全局槽位加宽为 `object`；全局/局部 del 后写 null 三模式 `was-null`，xUnit R15 两项。
- [x] P10-3：#3 高/VM `del` 编译期清注解：删除 `Remove*VariableType`，新增运行期操作码 `LoadAnnotationCleared/MarkAnnotationCleared/MarkAnnotationActive`（0xF6–0xF8），`CallFrame.ClearedAnnotationLocals` 与 `GlobalTableState.ClearedAnnotations` 承载状态，优化器下标收集/重映射；死分支 del 三模式仍拒绝，xUnit `R15_DeadBranch...`。
- [x] P10-4：#4 中/IL 动态 `l.Value`：`DotOperatorILHelper.GetDynamicObjectProperty` 对 `LockedVariableLangValue.Value` 解包；三模式 `7`，xUnit `R16`。
- [x] P10-5：#5 中/解释器方法内字段写校验延迟：`AnyLangValue.ValidateDirectFieldWrite` + 解释器普通赋值就地校验；三模式 `caught:5`，xUnit `R17`。
- [x] P10-6：#6 文档联合 null 措辞：Grammar:932 / CHANGELOG:18 / MODE_SUPPORT:52 改为「任一成员接受即接受（`int|string` 接受、`int|double` 拒绝），交叉要求全部接受」，并补 del 运行期语义与带注解重声明重启用。
- [x] P10-7：#7 覆盖盲区：xUnit 新增 9 项（R14、R15×4、R16、R17、R06×2），`TodoDeterministicGapRegressionTests` 28 项三模式 **28/28 通过**；正式 `.old8` 新增 8 套 × 3 目录 = 24 文件（累计 24 套 × 72 文件），CLI 本轮 24 个新文件符合约定（18 个 exit 0 输出一致，6 个期望失败 exit 1），累计 72 文件全量复跑 72/72 符合约定。
- [x] P10-8：边缘语义与无关既有问题记 `changes/Todo.md`：IL `del` 形参后 null 仍被拒、外层 `del` 后闭包写回 null 在 `-il/-vm` 仍被拒、IL `try/catch` 内直接 `return` invalid program（复审 #5 附注）。

## 第三轮复审轮（review.md #1–#4，2026-12-08）

- [x] P11-1：#1 高/IL 持久化 `build-dll` del 注解清除：`RuntimeGlobals` 增进程级回退表 + `ResetPersistedAnnotationState()`（持久化 `Execute` 序言与 `Initialize` 重置）；`build-dll` r15 产物 `was-null/was-null`，xUnit `R18_PersistedDll_DelThenRebindNullGlobal_Executes`。
- [x] P11-2：#2 高/VM 全局与闭包清除状态串扰：`ClosureEnvironment` 增捕获绑定级清除标记，VM 字符串操作数先查捕获环境再落全局表；p2 三模式 `REJECTED:10`，正式 r18 × 3 目录，xUnit `R18_GlobalDelDoesNotClearCapturedLocalAnnotation_AllModes`。
- [x] P11-3：#3 高/解释器字段写误杀形参遮蔽：`VariateManager.ParameterShadowedFields` + `AnyLangValue` 计算/同步跳过 + `ValidateDirectFieldWrite` 跳过；p3 三模式 `field:5`，正式 r19 × 3 目录，xUnit `R19_MethodParamShadowsField_SkipsFieldValidation_AllModes`。
- [x] P11-4：#4 中/IL `del` 后换类型重声明：守卫注解取声明自身 + 运行期有效注解解析（`EmitLoadGuardAnnotation`/`EmitMarkAnnotationActive`）；p4 三模式 `ok:was-null`，`build-dll` r20 `ok:was-null`，正式 r20 × 3 目录，xUnit R20 两项。
- [x] P11-5：官方套件全绿（预期错误判定沿用脚本）：Syntax **121/121**、Compiler **279/279**、Interpreter **312/312**、VM **203/203**（后两者含新增 r18–r20）。
- [x] P11-6：官方套件复查处置两个 stale 正式文件（`annotated_local_assignment_test.old8` / `AnnotatedLocalAssignmentTest.old8`，改按第二轮起的拒绝契约并在 test.md 如实记录）；无关既有问题（VM 守卫异常污染调用方操作数栈、IL 局部注解写回无守卫、解释器全局有效注解缺口）记 `changes/Todo.md`。
- [x] P11-7：全量默认档 xUnit **Failed 0 / Passed 7845 / Skipped 3 / Total 7848**（较 P10 恰增 5 项新回归）；Architecture **74/74**。

## 第四轮复审轮（review.md #1–#3，2026-12-08）

- [x] P12-1：#1 中/解释器嵌套 lambda/init 形参遮蔽字段误杀：`VariateManager.FieldBindingScopeDepth` + `GetBindingScopeDepth`，`ExecuteMethod`/`CallInit` 标记字段帧，赋值仅在最近绑定落在字段帧时校验；lambda/init 三模式通过，嵌套具名函数 `-f/-vm` 通过，`r17` 不回归；正式 r21 × 3 目录，xUnit `R21`。
- [x] P12-2：#2 低/记录失实更正：删除 Todo「解释器无注解全局写入不按运行期有效注重复核」（p5/p6 与 rearm1–3 均 TYPE_ERROR，不复现），P11 记录补撤回说明；VM 栈污染归因更正为 HEAD 既有缺陷、P9/P10 扩展守卫后暴露。
- [x] P12-3：#3 低：删除根目录 `-o` 临时文件并确认不存在。
- [x] P12-4：无关既有问题记 Todo：IL 方法体内嵌套具名函数（捕获 `this`）跨模块导入编译错误（`-f/-vm` 正常）。
- [x] P12-5：官方套件 Syntax 121/121、Compiler 280/280、Interpreter 313/313、VM 204/204；`TodoDeterministicGapRegressionTests` 34/34；Architecture 74/74；全量默认档 xUnit **Failed 0 / Passed 7846 / Skipped 3 / Total 7849**。

每项结束后在 test.md 填入实测；本清单勾选必须有结果依据。
