# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 阶段 4 集合验收中发现的既有缺口（2026-12-05）

- [ ] **默认档 await 条件分支偶发返回空字符串，尚未稳定复现**
  - 阶段 4 首轮默认档 `AwaitInConditional_CompilesAndExecutesCorrectly` 期望 `slow`、实际空串（其余 7,563 通过 / 3 原有 Skip）。候选关闭和最终版本各三次单项独立进程均通过，完整默认档复跑 7,564 通过 / 3 Skip。
  - 保留 `artifacts/stage4-completion/default-tests.txt`、`await-conditional-{before,after}-r*.txt` 与 `default-tests-retry.txt`；未改 async 状态机，不将偶发失败视作已修复或已证明由本次引入。
  - 2026-12-05 本次调查：新增 delay=0/1/10、每组 50 次双分支调用；原测试与新增 3 项在五轮独立进程均通过，默认档也通过。检查挂起/恢复路径未确定根因，未改 async 实现，保持未解决。日志见 `changes/2026-12-05-集合验收缺口修复/artifacts/await-repeat.txt`。
  - 2026-12-05 本次后续调查：新增持久化 DLL 受控 TaskCompletionSource 回归，两类续体策略各 200 次调用，共 400 次双分支调用，覆盖嵌套异步函数、同步完成、明确挂起恢复和线程池完成竞争。现有 delay=0/1/10 重复回归及本用例均通过；检查状态派发、字段提升及 builder 挂起/恢复路径未确定根因，未修改 async 实现，保持未解决。详见 `changes/2026-12-05-Todo既有缺口修复/test.md`。
  - 2026-12-05 本轮压力基线：新增多进程 IL 压力（同步完成 24,000 次、CPU 饱和下 delay=1 共 6,000 次、delay=10 共 2,400 次双分支调用），全部通过；本轮合计 32,400 次无失败。仍未复现，未改 async 状态机；下一步考虑在挂起/恢复边界加一次性受控插桩，或引入 GC/线程调度压力工具后再定位。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/await-*.txt`。
  - 2026-12-05 第三轮 B2：新增 `AwaitInterleavingMatrixTests`（受控 TCS 交错、故障/取消、实例隔离、探针开关一致性、静态状态机/IL 形状），并从 20 个独立进程各跑 10,000 次、共 200,000 次；历史用例 50 个独立进程与完整默认档 3 次均通过。仍未复现，未改产品代码；边界为仅 IL 后端、宿主侧被动探针、不控制系统调度/GC 时机。证据：`changes/2026-12-05-第三轮性能与确定性验证/test.md` §7。
  - 2026-12-06 第五轮阶段 4：新增 `FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds` 验证测试宿主故障注入时 `source.old8`/`movenext.il`/`meta.json`/`events.jsonl`（含 seed、线程 ID、IL 形状）完整落盘；固定 `O8_AWAIT_SEED=20261206` 下 `O8_AWAIT_PROBE=1`（8/8）、`O8_AWAIT_PROBE=0`（8/8）及性能档受控压力（1/1）均通过，仍未复现，未修改产品异步状态机，继续保持未解决。证据：`changes/2026-12-06-第五轮性能再验收与编译生命周期/test.md`。
  - 2026-12-06 第五轮阶段 4：在 `AwaitInterleavingMatrixTests` 新增宿主侧故障注入验证 `FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds`（不改产品状态机），验证 `source.old8`、`movenext.il`、`meta.json`、`events.jsonl` 与 seed/线程 ID/IL 形状落盘可用；固定 `O8_AWAIT_SEED=20261206` 在 `O8_AWAIT_PROBE=1`（8/8）与 `O8_AWAIT_PROBE=0`（8/8）下结果一致；性能压力档（1/1）通过。仍未复现历史偶发空串，未修改产品状态机，保持未解决。

## IL 模式既有缺口

- [x] **IL 下函数局部变量与顶层 `int?` 变量同名时，顶层写 null 崩溃（2026-12-07 空值合并 P1 测试中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 IL 用例；**不含 `??` 的 6 行最小程序即可复现**，与本特性无关。
  - **最小复现**：`func explode() -> int { x <- 1 / 0; return x }; x:int? <- null; PrintLine("B")` 在 `-il` 下运行期抛 `Old8Exception: Object reference not set to an instance of an object.`（位置指向 `x:int? <- null`），解释与 VM 正常。
  - **机制判断**：`GlobalVariableAnalysis` 按名字把函数体中出现过的名字归为顶层全局；全局字段类型取函数内赋值 `x <- 1 / 0` 的 `int`（`int?` 注解在推断中被去问号），随后顶层 `x:int? <- null` 向 int 字段写 null 触发崩溃。函数内改名为 `tmp` 即通过。
  - **影响**：IL 模式顶层可空注解变量若与任意函数局部变量同名，会被错误提升/定型。`??` 测试已通过改用不冲突的局部名隔离该既有缺陷。
  - **待办**：全局分析应按作用域区分同名局部变量，并对 `?` 注解保留可空槽位；补最小回归。
  - **修复（2026-12-07，G1/T01）**：`GlobalVariableAnalysis.CollectIdentifiers` 改为作用域感知——进入函数/lambda/方法时绑定形参与声明名（含类方法名、字段声明名），同名局部/形参不再作为顶层引用参与提升；null 起步全局的写入类型改为保守合并（`MergeStorageType`/`decided`），保留 may-be-null，不再按某次 int 写入窄化字段；`SetStatementRuntimeExtensions.TryEmitGlobalStore` 同步禁止向 object 槽直接 `stloc` 窄类型。原最小复现三模式通过；`NullableStorageRegressionTests` 7/7、三模式 `nullable_storage` 用例通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §8。

- [x] **IL 模式下 `int?` 形参/返回值被擦成非可空 `int`，传 null 即崩溃（2026-12-07 空值合并 P1 测试中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 验证 `??` 的可空路径时发现；**不含 `??` 的代码同样复现**，与本特性无关。
  - **现象**：`func idv(v: int?) -> int? { return v }; PrintLine(idv(null))` 在 `-il` 下运行期抛 `Old8Exception: Object reference not set to an instance of an object.`，解释与 VM 正常。`x:int? <- null` 顶层局部变量本身可正常声明与读取（槽位为 object），但函数形参与返回类型经 `TypeInferenceVisitor.VisitLangId` 的注解路径把 `int?` 去问号后返回 `typeof(int)`（`Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs` 约 169-172 行），导致参数槽位/返回转换按非可空 `int` 发射。
  - **影响**：IL 模式可空注解仅对顶层/局部变量（object 槽位）有效；函数签名上的 `int?`/`string?`（除引用类型外）无法安全承接 null。`??` 已按物理槽位为这类局部变量做了兼容（`NullishCoalescingTypeRules`），但形参表示是独立缺口。
  - **待办**：统一 `ResolveParameterType`/返回转换对 `?` 注解的降级规则（下沉为 object 或真实 `Nullable<T>`），并补 IL 可空形参 null/有值两路径回归。
  - **修复（2026-12-07，G1/T02）**：冻结可空值类型用 `object` 承载（null 引用或装箱值，不使用 `Nullable<T>`）；`IlReturnTypeHelper.ResolveStorage`/`ResolveParameterType` 统一形参、返回值、命名/async/async-generator 形参的降级规则，`CompilerVisitor.SetValueToIl` 在形参槽降级为 object 时经 `IlTypeCoercion.Emit` 装箱后 `starg`。`idv(null)` 等最小复现三模式一致；矩阵覆盖 `int?`/`double?`/`bool?` 的 null/有值往返、`string?` 与非可空拒绝路径。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §8。

- [x] **IL 异步函数内闭包写回的函数局部变量对 async 函数不可见（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 构造「await 期间修改接收者」回归时的对照探针；**不含 `??`/`?.` 的代码同样复现**，与本特性无关。
  - **现象**：async 函数内创建闭包并由闭包写回函数局部变量（同步调用、无嵌套 async）后，async 函数继续读取该局部，IL 得到 null/旧值，解释器与 VM 得到写回后的值（探针为 42）。async 状态机把局部提升为字段，闭包写回的目标与状态机字段不是同一存储。
  - **影响**：IL 模式 async 函数与闭包共享局部变量时语义与另外两模式不一致；快照回归已改用全局变量/全局接收者构造，避开该缺口。
  - **待办**：让异步状态机提升后的字段与闭包捕获存储统一（与上一条「IL 异步函数内闭包捕获局部编译失败」同属状态机捕获边界），补跨模式回归。
  - **修复（2026-12-07，G3/T03）**：async 状态机用 `ClosureCaptureAnalyzer` 预计算嵌套闭包需要的可写局部/形参，为其建立 `object[]` 捕获单元字段 `<>c__cell_<name>`；MoveNext 与闭包读写同一单元（`AsyncStateMachineGenerator`/`CapturedLocal`/`LocalManager`）。await 前/后建闭包、形参、逃逸、双层共享与持久化 DLL 探针三模式一致；`AsyncCaptureStorageTests` 3/3、三模式 `async_capture_storage.old8` 通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §9。

- [ ] **IL 异步函数中「保存局部副本后 await，期间全局类实例被重绑定」触发 MoveNext NRE（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的对照探针；**不含 `??`/`?.` 同样复现**：`recv <- target; tmp <- await swap("!"); return recv.greet(tmp)`，其中 `swap` 在 await 内把全局 `target <- null`。
  - **现象**：IL 运行期在 `MoveNext` 抛 `NullReferenceException`（`Old8Exception: Object reference not set to an instance of an object.`），解释器与 VM 正常返回 `user!`。仅在全局为类实例、await 期间被重绑定、且 await 前保存了局部副本时出现；快照回归已改用 `target?.greet(await wipeTarget(...))` 形式避开该组合。
  - **影响**：IL 模式 async 中「局部持有类实例 + await 改写同名全局」不可用，属状态机字段提升/类型推断边界。
  - **待办**：复查提升字段的类型与赋值路径（是否被推断为具体类并在重绑定后保存了失效引用），补最小回归。
  - **复检（2026-12-07，G3/T04）**：G3 状态机捕获改造后重跑 `artifacts/p0/t04_async_local_snapshot.old8`，三模式仍输出 `user!` 与 `global target: null`，原 NRE **未复现**；按「未复现保留条目」规则不标已修，后续入口为该 probe。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §9。

- [x] **IL 中「顶层初始化为 null、函数内赋值 int」的全局参与 `??` 时在函数内 NRE（2026-12-07 `??` 探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 IL 探针；与「IL 下函数局部变量与顶层 `int?` 变量同名」同属 `GlobalVariableAnalysis` 全局定型问题，此处为独立表现。
  - **现象**：全局初始化为 `null`、随后在某函数内赋 int 后，该全局被推断为 int 字段；在另一个函数内执行 `g ?? fallback` 运行期抛 NRE，顶层直接 `g ?? fallback` 正常；同一形状改用 string（`g <- "changed"`）在函数内正常。
  - **影响**：IL 模式函数体内的 `??` 不能安全用于「null 起步、函数内改写为值类型」的全局；快照回归因此使用 string 型全局。
  - **待办**：随全局作用域/可空性定型修复一并处理，补 int/string 两路径回归。
  - **修复（2026-12-07，G1/T05）**：null 起步全局按保守合并保留 object 槽（`MergeStorageType`/`decided`），函数内写入 int 不再把字段收窄为 int；`t05_probe_read` 三模式输出 `null,99,7,7`（赋值前 fallback、赋值后读当前值），string 对照通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §8。

- [x] **带参数的静态类方法调用生成无效 IL（2026-12-07 弃元规则测试中发现）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证具名函数弃元形参时，扩展到类方法发现。
  - **现象**：`class C { static func stat(a, b) { return b + 1 } }; PrintLine(C.stat(1, 2))` 在 `-il` 下报 `IL验证错误 [IL001]: 无效的IL代码: Common Language Runtime detected an invalid program`（CLR 在创建委托时检测到无效 IL）；完全不含 `_` 与 `del` 时同样失败，解释与 VM 均输出 3。既有的 `CompilerTests/15_class_declaration.old8` 中静态方法无参数且未实际调用，未覆盖此路径。
  - **影响**：IL 模式下带参数静态方法的弃元形参无法验证（实例方法的 `_` 形参在 IL 下已验证通过）。
  - **待办**：复查静态方法参数绑定与调用点的 IL 生成。
  - **修复（2026-12-07，G2/T06）**：用户类静态方法分支补 `EmitInstanceArgumentConversions`（未标注 `object` 的形参收到值类型实参时装箱）；位置/命名/默认/弃元参数绑定与实例方法一致（默认与命名解析走 `LocalManager.ClassMethodDefaults`/`ResolveCallWithDefaults`）。`class_method_args.old8` 三模式通过、`ClassMethodArguments_...` xUnit 通过；收口期另修复类方法形参名污染顶层全局提升（`GlobalVariableAnalysis.CollectIdentifiers` 作用域感知），`c <- C()` + `scaled(a:int, b: 3)` 组合经 `IndexOperators_...` 与专项 xUnit 回归通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §7。

## 解释器既有缺口

- [x] **解释模式下异步函数形参与外层同名变量共享绑定，调用后外层变量被改写（2026-12-07 安全成员访问 P2 异步用例中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 `TestFiles/InterpreterTests/safe_member_access_async.old8`；**不含 `?.`/`??` 的纯 `.` 版本同样复现**，与本特性无关。
  - **最小复现**：`async func plainDot(u) { Sleep(1); return u.greet("hi ") }`（`import Time`），先 `try { await plainDot(null) } catch (e) { }`，随后 `PrintLine("outer u after call: " + u)` 输出 `null`，再 `await plainDot(u)` 抛 `AttributeError: 类型 'NullLangValue' 没有属性 'greet'`。`AsyncFuncLangValue.RunAsync` 的参数绑定写进了定义处的作用域管理器，而不是调用期的新作用域。
  - **影响**：解释模式下，异步函数形参名与调用方/外层变量同名时会互相覆盖；第一个调用若传 null，外层变量随即变为 null。`?.` 异步用例已通过改用不同形参名隔离。
  - **待办**：`RunAsync` 为每次调用创建独立作用域再绑定参数；补“异步形参不污染外层同名变量”的回归测试。
  - **修复（2026-12-07，G2/T07）**：`AsyncFuncLangValue.RunAsync` 参数绑定由 `Set` 改为 `SetParameter`，只写本次调用新帧，不再回写外层同名变量。null/异常后外层不变、两个交错 async 调用各自保值；`async_param_isolation.old8` 三模式与 `AsyncParameters_StayIsolatedAndInterleavedCallsKeepTheirOwnValues_...` xUnit 通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §7。

## IL/VM 对象解构（2026-12-07 弃元与变量删除开发中发现）

- [x] **IL/VM 模式对象解构 `{name: n} <- obj` 无法使用（IL 编译期抛 `AnyLangValue类型缺少GetPropertyValue方法`，VM 字节码生成期报「不支持的赋值左侧表达式类型: Operation」）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 补充 IL/VM 弃元测试时发现；不含弃元的普通对象解构同样失败，与弃元/删除特性无关。
  - **现象**：解释模式输出正常（`Alice` / `30`）；IL 模式编译期在 `CompilerVisitor.Statements.cs` 的对象解构分支调用 `typeof(AnyLangValue).GetMethod("GetPropertyValue", ...)` 返回 null，直接抛 `InvalidOperationError`（`GetPropertyValue` 在 Runtime/Interpreter 中已不存在，疑似历史重构遗留的失效引用）；VM 模式在 `BytecodeVisitor.VisitSetStatement` 把对象解构误当 `Operation` 赋值目标，抛 `NotSupportedException`。
  - **影响**：IL/VM 模式无法使用对象解构语法，因此对象解构中的显式别名弃元（`{name: _}`）在 IL/VM 也无法验证；解释模式该语义已有测试（`TestFiles/InterpreterTests/discard_destructuring.old8`）。
  - **修复（2026-12-07，G5/T08）**：新增 `Old8Lang.Runtime/Execution/ObjectDestructuringRuntime.GetField` 统一字段读取；IL 改用该入口并按目标槽位类型写回，VM 新增 `object_destruct` 字节码与 `__object_destruct_field` 原生入口（含类字段目标）。三模式 `.old8` 与 `ObjectDestructuringTests`（IL 验证开启）通过，详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §11。

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [x] **IL 与解释器/VM 的非 await 异步调用启动时机不同（既有差异）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证「丢弃 Task 不隐式等待」时发现。
  - **现象**：`t <- bump()`（不写 `await`）后立即读取被异步函数修改的全局量：IL 输出 2（调用同步运行到完成），解释器与 VM 输出 1（异步体尚未写回）。改为 `_ <- bump()` 弃元时结果相同，与本特性无关。
  - **待办**：若需统一三种模式的异步启动/恢复时机，先明确语言语义（eager vs queued），再补跨模式回归。
  - **修复（2026-12-07，G7/T09）**：冻结为 eager 契约——async 调用同步执行到首个实际挂起点（未完成目标的 await），已完成任务不强制切换线程，之后的调度顺序不做保证。解释器 `AsyncFuncLangValue.RunAsync` 与 VM `StartAsyncFunctionTask` 改为专用线程立即启动，调用方等待共享 `AsyncStartupSignal`（AsyncLocal 承载，闭包/克隆管理器可见）；两侧 await 仅在目标未完成时放行。三模式 `TestFiles/*/async_eager_start.old8` 与 `AsyncEagerStartTests`（TaskCompletionSource 受控挂起点）通过，既有 426 个 Async 相关用例通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §14。

- [ ] **IL 在同步 lambda 中 await 时整个调用被静默跳过（T09 验证时发现）**
  - **来源**：G7/T09 验证「异步体内调用含 await 的 lambda」时发现。
  - **现象**：解释器/VM 输出 `sync:1 / final:2:2`；IL 编译成功、退出码 0，但没有任何输出，lambda 内的 await 调用点被跳过。IL 路径本次未改动，属于既有缺口。
  - **待办**：单独复现 IL 对 lambda 内 await 的编译/执行路径，确认状态机边界后再修。

- [x] **IL/VM 的 `lock()` 不建立真实锁定语义（既有差异）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证「锁定变量不能删除」时发现。
  - **现象**：解释器 `lock(counter)` 会把原变量名登记为锁定变量，`del counter` 被拒绝；IL 只把值包成 `LockedVariableLangValue` 且不登记锁定名，VM 的 `ExecuteInVMInternal` 直接返回 `null`，因此两模式中 `del counter` 不会被锁定保护拒绝。锁定保护仅解释器生效，已写入 Grammar §5.4.9 与 MODE_SUPPORT 备注。
  - **修复（2026-12-07，G7/T10）**：IL 在 `GlobalVariableScope` 增加 `LockedNames`（`LockedBindingAnalysis` 预扫描顶层 `lock(标识符)`，能识别源码 `CallExpression` 形态），`LockFunction.GenerateIlInternal` 登记，`VisitDelStatement` 编译期拒绝；VM 在 `BytecodeCompiler` 增加 `_lockedGlobals` 与 `Scope._lockedNames` 绑定级查找，字节码生成期拒绝；解释器维持运行期可捕获拒绝。参数遮蔽独立、块作用域退出释放标记（解释器）、多次 lock 与表达式实参合法。`LockBindingTests` 8/8、`TestFiles/InterpreterTests/lock_binding_semantics.old8` 及 IL/VM 期望失败用例通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §16。

- [ ] **IL 的 `LockedVariable` 不支持 `.Increment()/.Decrement()`（T10 验证时确认）**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` G7/T10 包装器能力矩阵验证。
  - **现象**：解释器 `LockedVariableLangValue` 的 `Dot` 支持 `.Value/.Get()/.Set()/.Update()/.Increment()/.Decrement()/.Add()`；IL 的 `DotOperatorILHelper` 只覆盖 Value/Get/Set/Add，`.Increment()/.Decrement()` 报「锁定变量不支持方法」。VM 的成员派发未覆盖 `LockedVariableLangValue`（`.Set` 等报 `MethodNotFoundError`）。
  - **待办**：为 IL/VM 补齐包装器成员能力或明确记录为模式限制（同步更新 MODE_SUPPORT），并补回归。

- [x] **IL 异步函数内的闭包捕获该函数局部变量编译失败（既有缺口）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` P3 状态机路径验证时发现。
  - **现象**：`async func f() -> ... { v:int <- 1; g <- () -> v; ... }` 在 IL 模式编译期报「变量 'v' 未声明」；不使用 `del` 时同样失败，与删除特性无关。已写入 `Docs/MODE_SUPPORT.md` IL 已知限制第 11 条。
  - **待办**：让异步状态机提升后的局部变量可被同函数闭包捕获，并补跨模式回归。
  - **修复（2026-12-07，G3/T11）**：`FuncLangValueIlCompilerExtensions.GetCapturedLocalValues` 把状态机全部提升变量（含形参）纳入闭包捕获清单，`PrepareSharedCaptureCells` 先 `EmitEnsureCaptureCellInitialized` 再登记共享单元；持久化 DLL 的 lambda 成员可见性提高（无捕获 `Public|Static`、有捕获显示类 `NestedPublic`）。捕获只读/可写局部与参数、嵌套/逃逸、实例隔离由 `AsyncCaptureStorageTests` 3/3 与三模式 `async_capture_storage.old8` 覆盖。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §9。
- [x] **VM 模式 `const` 仅部分生效**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证只读变量删除保护时发现。
  - **现象**：`x : const <- 1; del x` 在 VM 字节码生成期被拒绝（与 IL 一致）；但 `x <- 2` 普通重赋值在运行期以「期望 var 类型不匹配: 期望 const」报错，而非专门的只读赋值诊断，与其他赋值类型错误难以区分。删除路径本身符合预期，记录该诊断差异待统一。
  - **待办**：为 VM 只读变量重赋值提供与解释器一致的明确诊断，并补回归。
  - **修复（2026-12-07，G2/T12）**：VM 字节码生成期 `const` 注解不再作为可校验值类型（声明路径通过），重赋值给出专用诊断「不能修改 const 变量 'x'（只读变量不可重新赋值）」；IL 同步增加只读重赋值拦截（`CompilerVisitor.Statements`），诊断统一走 `IlTypeErrors.ThrowReadonlyAssignment`；解释器文案保持原样。`const_declaration.old8` 与末行 `// error` 的 `const_readonly_reassign.old8` 三模式通过，`ConstDeclaration_ReadsNormally_AndReassignmentRejected...` xUnit 通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §7。

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [x] **`await` 调用 void 异步函数时三种模式的返回值不一致（既有差异）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 修复审核缺陷时用 `??` 组合 void 异步调用发现。
  - **现象**：`async func logIt(tag) { PrintLine(tag) }` 后写 `(await logIt("L")) ?? await tick("R")`：解释器与 VM 把 await 结果当成 `VoidLangValue`（不是语言 null），只输出 `L`；IL 把 void 结果视为 null，输出 `L` 与 `R`。
  - **待办**：明确「await 一个无返回值异步函数」的语言语义（void 结果是否等同 null、能否参与 `??`），再统一三模式并补跨模式回归；在此之前不宣称 `??` 对 void await 结果跨模式一致。
  - **修复（2026-12-07，G7/T13）**：冻结「无返回值 async 的 await 产生 void，`??` 不触发右侧；显式 `return null` 仍是语言 null」。IL 异步状态机在任务结果的表示边界用 `VoidLangValue.Instance` 哨兵替代 null（`EmitReturn` 与隐式完成）；VM 裸 `return` 的 void 字面量不再按 `LoadNull` 生成 `Return`，改走 `ReturnVoid`。覆盖 fall-through、裸 `return`、`-> void` 返回、`return null` 与跨函数中转五种路径；三模式 `TestFiles/*/async_void_await.old8` 与 `AsyncVoidAwaitTests` 通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §15。

- [ ] **解释器拒绝把 `null` 返回给 `-> object` 注解函数（T13 验证时发现）**
  - **来源**：G7/T13 验证「显式 `return null` 仍触发 `??`」时发现；IL/VM 正常。
  - **现象**：`async func f() -> object { return null }` 在解释器抛 `TypeError: 类型不匹配: 期望 object，但得到 null`（`TypeChecker.ValidateAndConvertReturnType`）；去掉返回注解后三模式一致。
  - **待办**：解释器返回类型校验应允许 `object`（及其他可空场景）承接 `NullLangValue`，与 IL/VM 对齐后补三模式回归；本次 T13 用例避开该组合，不宣称注解 path 跨模式一致。

## 惰性推导式与管道 P0 核对中发现的其他问题（2026-12-07）

- [x] **IL 模式既有列表推导式是空壳（生成空 List），与 MODE_SUPPORT 标注不符**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P0 代码核对。
  - **现象**：`Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs:1899-1910` 的 `VisitListComprehension` 只 emit `newobj List<object>()`，没有循环与 Add；`Docs/MODE_SUPPORT.md` 却把列表推导式标为 IL 支持。解释器与 VM 实现正常。
  - **影响**：`[x for x in xs]` 在 IL 模式静默得到空列表；本 change 的新惰性推导式（P1）不复用该空壳，将在 IL 真实实现，但旧方括号推导式的缺口不属于本 change 语义范围。
  - **待办**：按 `ListComprehension` AST 在 IL 生成真实循环（可参考 VM `EmitComprehensionLevel`），补 `TestFiles/CompilerTests` 用例并修订 MODE_SUPPORT。
  - **修复（2026-12-07，G5/T14）**：`VisitListComprehension` 已改为原生 IL 枚举循环：支持嵌套 for 子句、条件筛选、int 来源拆箱回装箱、字符串来源装箱 `char` → 单字符 string；结果立即收集为 `List<object>`。三模式 `.old8`（`list_comprehension_eager.old8`）、xUnit（`ListComprehensionEagerTests`）与既有 70 个推导式用例全部通过；`19_list_comprehensions.old8` 在 IL 现在与解释器输出一致。枚举器释放仍按原语义不包 try/finally（解释器/VM 亦不释放投影异常路径），见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §12。

- [x] **解释器与 VM 的 for-in / 列表推导式不 Dispose 枚举器**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P0 代码核对。
  - **现象**：解释器列表推导式与 VM for-in 只 `Pop`/`FreeLocal` 迭代器局部，不对 `IDisposable` 枚举器发 Dispose；提前 break 与异常路径同样不清理。IL for-in 已处理。
  - **影响**：对带 `finally`/资源释放的自定义迭代器，解释器与 VM 提前退出时清理不确定。本 change 的新惰性序列驱动自带 `try/finally`，不以旧路径为依赖。
  - **待办**：统一三端 for-in 的枚举器释放契约，并补提前 break / 异常路径回归。
  - **2026-12-07 更新（P5 收尾）**：VM for-in 的普通结束/break 共享 `DisposeResource` 路径、异常走 finally 表项、return 经快慢两条 `Return`/`ReturnVoid` 分发在退出前按异常表展开 finally，均释放迭代器；`async for` 消费异步序列的四场景（正常/break/throw/return）已在 VM 实测由 `async_consumer_exit_p5.old8` 覆盖。剩余缺口在解释器旧 for-in 与列表推导式路径。
  - **修复（2026-12-07，G4/T15）**：VM 手动枚举路径正常/break/throw/return 共享释放入口（`DisposeResource`/finally 表/Return 展开）；解释器同步/异步生成器与异步流 for-in 包 try/finally，挂起时不释放、四出口 Dispose 并运行语言 finally；IL 普通函数与生成器 for-in 的枚举器在受保护区域释放（生成器跨 yield 提升 `<>forin_enum_N`）。解释器标准 for-in/列表推导走 C# `foreach`，按 design 保留其既有释放，不重复 Dispose。三模式清理矩阵、Dispose 抛错、嵌套逆序与 async 四出口探针一致；`GeneratorDisposalTests` 3/3、相关回归 517/517。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §10。

- [x] **`double` 等内置名遮蔽同名用户函数（解释模式）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P3 用例调试。
  - **现象**：定义 `func double(x:int) -> int { return x * 2 }` 后，解释模式 `double(5)` 与 `5 |> double` 均返回 5 而非 10，说明调用解析命中了内置转换而非用户函数；改名 `twice` 后正常。未确认是解析期还是运行期绑定优先级问题，也未在 IL/VM 复核。
  - **影响**：用户函数若与内置名重名会被静默遮蔽，属既有行为，与本 change 管道语义无关。
  - **待办**：确认三模式的一致性预期（报错还是用户定义优先），补回归用例并修订文档。
  - **修复（2026-12-07，G7/T16）**：冻结「词法用户绑定优先，无用户绑定才查内置；类型注解里的内置类型名解析独立」，普通调用与管道共用名称解析顺序。解释器 `Instance.TryExecuteGlobalFunction` 增加预注册静态类单例（`Assert` 等）排除，避免把它们误判为用户遮蔽。`BuiltinShadowingTests`、三模式 `t16_builtin_shadow.old8`（成功）与 `t16_local_shadow_error.old8`（期望失败）通过；`double <- 3; double(5)` 仍按遮蔽规则报错。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §16。

- [x] **IL 生成器函数体内的 for-in 循环在第二次 MoveNext 抛 NRE（2026-12-07 P5 测试中发现）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` 的 IL 背压用例调试；**不含异步管道的最小程序同样复现**，与本特性无关。
  - **最小复现**：`func src() { for i in [1, 2, 3, 4, 5] { yield i } }; for v in src() { PrintLine(v) }` 在 `-il` 下仅输出 `1`，随后抛 `NullReferenceException`；解释与 VM 正常输出全部元素。生成器内改用 `while` 循环（含捕获外层列表）则正常。
  - **影响**：IL 模式下生成器体内不能使用 for-in；P5 IL 用例已改用 while 形式隔离（`TestFiles/CompilerTests/async_sequence_p5.old8` 注释标注）。
  - **待办**：复查生成器状态机对 for-in 循环体的编译（迭代器槽位与恢复点），补最小回归并修订 MODE_SUPPORT/LANGUAGE_FEATURES 标注。
  - **修复（2026-12-07，G4/T17）**：IL 生成器 for-in 的枚举器与循环恢复状态提升为 `<>forin_enum_N` 状态机字段，恢复点直接进入循环内正确位置，不重新获取枚举器或读上次 Local 槽；正常耗尽、外部 Dispose、return、异常共享幂等清理，非挂起时的 finally 经 `EmitSuspendedFinallyGuard` 保护。`t17_generator_forin` 三模式输出 `1..5`，`generator_forin_resume.old8` 三模式通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §10。

- [x] **VM 性能档 `VMEdgePerformanceTests.Edge_DeepRecursion` 在 xUnit 工作线程上栈溢出，崩溃测试宿主（2026-12-07 P6 性能档实测，基线可复现）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P6 性能档运行。
  - **现象**：`dotnet test --settings Old8Lang.Tests/performance.runsettings` 运行到 `VMEdgePerformanceTests`（`[Trait("Category","Performance")]`）时测试宿主崩溃，报告 `Stack overflow.`，栈顶为 `FunctionMetadata.get_Instructions()` → `VirtualMachine.ExecuteFrameLoop` → `ExecuteFrame` → `TryInvokeResolvedFunctionPositionalFastFromStack` 的重复递归帧；崩溃前已报 `Passed 171`，运行以 `Test Run Aborted.` 结束（EXIT=1）。用例本身为 `deep(120)` 的简单递归。
  - **基线对照**：在 `66cbd1a4` 的独立 worktree 中构建整个解决方案后，单独运行 `--filter FullyQualifiedName~VirtualMachine.Performance.VMEdgePerformanceTests` 同样 `Stack overflow.` 且 `Test Run Aborted.`，与本 change 无关。
  - **旁证**：同一 `deep(120)` 程序直接以 `dotnet run --project Old8Lang.App -- -vm` 在主线程执行成功（VM Execution Time ≈27ms），说明是 xUnit 工作线程栈容量不足时 VM 递归帧开销过大，而非语义错误。
  - **影响**：性能档无法整体跑绿；排除该类后其余性能/并发用例实测 179/179 通过。本 change 的 P0–P6 验收以「其余全绿 + 该既有崩溃基线复现」记录。
  - **待办**：为 VM 递归降低每语言调用栈帧开销，或让该性能用例在更大栈线程/子进程运行；确认后恢复性能档整体运行。
  - **修复（2026-12-07，G6/T18，仅测试执行边界）**：实测 depth 120 需要 >1MB 且 ≤2MB 线程栈（2MB/4MB/8MB/16MB 通过，256KB–1MB 栈溢出）。新增 `VmDeepRecursionChildTests` 在 16MB 专用栈线程执行原 `deep(120)`（阈值与深度不变）；`Edge_DeepRecursion` 改为子进程隔离（`dotnet test --no-build … --filter`），父测试只断言子进程退出码与 `Passed: 1` 摘要。故障路径已实测：子进程 1MB 栈溢出时父测试正常失败、宿主不崩溃。**引擎残余限制**：默认 1MB 线程仍不支持 depth 120；若产品要求支持，需另行把递归 `ExecuteFrame` 改为显式帧调度（design.md §7 第二层），本轮未做。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §13。

## Round 2 回归测试中发现的其他问题（2026-12-07）

- [x] **IL 模式在 finally 块内禁止 `return`（编译期），解释器与 VM 允许**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` 第二轮复审 R2-3 回归用例。
  - **现象**：`try { throw "orig" } finally { if (flag) { return 2 } }` 在 `-il` 编译期报 `CompilerException: 在finally块中不允许使用return语句`；解释器与 VM 可运行（该 return 不覆盖正在传播的异常，只结束 finally 体）。因此 `finally_return_r2.old8` 只放入 InterpreterTests 与 VirtualMachine，未放 CompilerTests。
  - **待办**：确认该限制是有意设计还是既有缺口；若与解释器/VM 对齐，需要允许 finally 内 return 并保证异常优先语义。
  - **修复（2026-12-07，G8/T19）**：IL 后端支持 finally 内 return/break/continue：完成标志局部 + 分支到 finally 结束标签，`endfinally` 合法退出；正常路径在 try/catch 结束后按「异常 > return > break/continue」分派真实转移，嵌套 finally 经 `FinallyExitLabels` 栈与恢复检查传播。`finally_return_r2.old8` 已补入 `TestFiles/CompilerTests/`，`finally_return_override.old8`、`finally_completion_state.old8` 三模式通过。决策矩阵与实测见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §17。

- [x] **解释器 `.old8` 套件 `async_awaitasync_comprehensive_test.old8` 测试2 超时断言失败（T09 eager 启动语义引发）**
  - **来源**：G8/T20 全量解释器套件回归时发现；在 HEAD 基线（未含 T20 改动）上同样失败，确认与 T20 无关。
  - **现象**：`slowTask` 体内 `Sleep(500)` 在 eager 启动下同步执行完毕，`task2.IsCompleted` 在 200ms 超时检查前已为真，`Assert.True(isTimeout)` 失败。
  - **待办**：按 T09 冻结的 eager 契约更新该用例（超时检测改用未完成目标的任务，例如 `TaskCompletionSource` 受控挂起点），不再依赖墙钟与阻塞 Sleep 的竞态；归属后续测试整理，不在 G8 修。
  - **修复（2026-12-08，P9 测试整理）**：测试 2 的 `slowTask` 改为 `await Task.Delay(500)` 构造真实未完成挂起点，超时轮询后补 `await task2` 验证挂起任务仍返回 `TooLate`；用例恢复绿（exit 0，超时点状态 `Task(Status: Pending)`），eager 契约不变。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §18。

- [x] **解释器在 finally 内 `return` 后提前结束外层语句（catch 块只执行首条语句）**
  - **来源**：同上，编写 R2-3 回归时复现。
  - **现象**：`try { v <- f() } catch (e) { PrintLine(...); PrintLine(...) }`，其中 `f` 的 finally 内执行 `return 2`：解释器进入 catch 后只执行第一条语句，后续语句以及 try 语句之后的顶层语句都不再执行，程序静默退出（EXIT=0）。R2-3 回归因此把断言合并成 catch 首行的单条 `Assert.Equal`。
  - **待办**：修正解释器 return 标志在 finally/catch 边界上的泄漏，使 finally 内 return 只结束函数或仅结束 finally 体，不终止外层块；补三模式一致的回归。
  - **修复（2026-12-07，G8/T20）**：`TryStatementRuntimeExtensions` 在异常穿越 finally 时保存并恢复 return/break/continue 完成标志（异常优先），`FuncLangValue.Execution` 同步修正 return 标志在 finally/catch 边界的泄漏。新增 `finally_completion_state.old8`（三模式）覆盖多语句 catch、return/break/continue 与异常优先级；`finally_return_r2.old8` 三模式通过。详见 test.md §17。

- [ ] **IL：形参用算术赋值 `i <- i + 1` 时写入新建局部而非参数槽，循环条件读旧值导致死循环**
  - **来源**：G8/T19 三模式回归编写 `finally_completion_state.old8` 时发现；参数作循环计数器在 `-il` 下无输出超时。
  - **最小复现**：`func f(i:int) -> int { while i < 3 { i <- i + 1 } return i }`：`-il` 死循环，`-f`/`-vm` 输出 3。`i <- 1`（非 Operation 赋值）正常，循环条件改用局部变量也正常。
  - **根因**：`EmitOperationSetValueToIl` 没有 `ArgumentIndices` 分支，落到「新建局部变量」路径；循环条件已按 `ldarg` 生成，后续读取被新局部遮蔽但条件仍读旧参数值。HEAD 版本同一路径也无参数分支，属既有缺口。
  - **规避**：本轮永久用例已改为先把计数器写成局部变量（`i <- 0`）再进入循环。
  - **待办**：在 `EmitOperationSetValueToIl` 增加形参分支（复用 `EmitDefaultSetValueToIl` 的 Starg 路径），补三模式回归。

## G1 实施中发现的三端差异（2026-12-07，本轮不修）

- [ ] **IL 接受动态 null 写入非可空值类型槽，解释器/VM 拒绝**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p2/t_g1_dynamic_null_to_int.old8`。
  - **现象**：`func getNull() -> object { return null }; n:int <- getNull(); PrintLine(n)`：`-f` 抛 `TYPE_ERROR 期望 int，但得到 null`，`-vm` 抛 `VmException 变量 'n' 类型不匹配: 期望 int`，`-il` 正常运行并打印 `null`。
  - **影响**：非可空注解在 IL 下可被运行期 null 绕过，后续值类型使用可能产生无效位模式。
  - **待办**：确定动态 null 入非可空槽的统一运行期契约（三端一致拒绝），补 IL 运行期检查与三模式回归。

- [ ] **非可空值类型全局在声明后的无注解写入 null，三模式均接受**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p2/t_g1_int_global_null_write.old8`。
  - **现象**：`g:int <- 5` 后 `func clearG() -> void { g <- null }`，三模式均把 g 写成 null（输出 `5` 后 `g ?? -1` 为 `-1`），而声明期 `n:int <- null` 三模式均拒绝。
  - **影响**：同一非可空注解在声明与后续写入上规则不一致；当前三端行为一致，属共享缺口。
  - **待办**：决定后续写入按声明注解校验，统一三端并补回归；与上一条的动态 null 槽检查一并设计。

- [ ] **VM 拒绝非可空引用注解 `s:string <- null`，解释器/IL 接受**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p2/t_g1_ref_null.old8`。
  - **现象**：`-f`/`-il` 接受并打印空值，`-vm` 抛类型不匹配。
  - **影响**：引用类型的可空性规则三端不一致；`string?` 与非可空引用的语义需一次冻结。
  - **待办**：冻结引用类型可空契约（`T?` 与非可空分别允许什么），据此统一三端并更新 MODE_SUPPORT/CHANGELOG。

## G5 实施中发现的三端差异（2026-12-07，本轮不修）

- [ ] **IL：函数返回顶层全局对象后，调用方对返回值做成员访问生成无效 IL**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` 的 G5/T08 探针（探测「右侧单次求值」时发现）；不含对象解构即可复现。
  - **最小复现**：`class P { name <- "" }; person <- P(); person.name <- "Alice"; func readPerson() -> object { return person }; PrintLine(readPerson().name)`，`-il` 报 `IL验证错误 [IL001] 无效的IL代码`（CLR 在创建委托时检测到无效 IL），`-f`/`-vm` 正常输出 `Alice`。函数体改成返回参数（`return o`）再对结果取成员则正常；只定义函数不调用也正常。
  - **影响**：IL 模式下「函数返回全局对象 + 链式成员访问」组合不可用；与全局字段定型的 `GlobalVariableAnalysis` 路径相关，属既有缺口。
  - **待办**：复查全局对象作为返回值时的 IL 局部/字段装载，补三模式回归。

- [ ] **IL：方法体内普通字段赋值不写回实例字段**
  - **来源**：同上 G5/T08 探针。不含对象解构即可复现。
  - **最小复现**：`class F { calls <- 0; func bump() -> int { calls <- calls + 1; return calls } }; f <- F(); PrintLine(f.bump()); PrintLine(f.calls)`：`-f`/`-vm` 输出 `1`/`1`，`-il` 输出 `1`/`0`（方法内读到的是更新后的值，但实例字段保持 0）。
  - **影响**：IL 模式下实例字段的自增/回写语义与另两模式不一致；对象解构写字段的路径（`{name: stored} <- o`）不受影响，已验证三模式一致。
  - **待办**：复查方法体内字段赋值的 `this.field` 装载与 `stfld` 目标，补三模式回归。

- [ ] **IL：同步闭包捕获外层函数参数编译失败**
  - **来源**：同上 G5/T08 探针（闭包捕获路径）。不含对象解构即可复现。
  - **最小复现**：`func makeGrabber(o: object) -> object { result <- ""; func inner() -> object { result <- o; return result }; return inner() }`，`-il` 编译期报 `变量 'o' 未声明`；只有闭包体直接使用外层参数时失败，捕获外层局部变量并赋常量可通过。与既有「IL 异步函数内闭包捕获局部变量编译失败」条目同属闭包捕获缺口，此处为同步函数 + 参数场景。
  - **影响**：IL 模式下同步嵌套函数无法读取外层参数；对象解构的捕获写回路径因此只能在解释器/VM 验证。
  - **待办**：让同步闭包捕获外层函数参数进入显示类字段，补三模式回归。

- [ ] **VM：嵌套推导式作为投影表达式时，外层推导式结果为空**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` 的 G5/T14 探针。与对象解构无关，IL/解释器均正常。
  - **最小复现**：`r13 <- [[y for y in [1, 2]] for x in [1, 2]]; PrintLine(r13.Length)`：`-f`/`-il` 输出 `2`，`-vm` 输出 `0`（内层推导式作为外层投影时元素丢失；两段 `for` 子句的多层推导式在 VM 正常）。
  - **影响**：VM 模式下推导式投影不能是另一个推导式；嵌套列表构造需改用显式循环语句。
  - **待办**：排查 VM `EmitComprehensionLevel` 投影分支与结果局部槽的类型/生命周期，补三模式回归。

- [ ] **VM：推导式内联作为 `Assert.Equal` 实参时断言参数错位**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` 的 G5/T14 xUnit 探针。与对象解构无关，`-f`/`-il` 均正常。
  - **最小复现**：`Assert.Equal(3, [x + 1 for x in [1, 2, 3]].Length)`：`-vm` 报 `断言失败: 期望值 'null' 但实际为 '3'`（第一个实参变成 null）；改为先 `n <- [x + 1 for x in [1, 2, 3]].Length` 再 `Assert.Equal(3, n)` 则正常。`PrintLine([x + 1 for x in [1, 2, 3]].Length)` 在 VM 也正常。
  - **影响**：VM 模式下推导式直接作为静态类方法实参不可用；怀疑与既有 `__list_append` 每次迭代留下一个 null 结果的栈泄漏叠加。
  - **待办**：排查 `__list_append` 结果未 Pop 与实参数组构造的交互，补三模式回归。

- [ ] **IL：`for` 循环遍历字符串得到装箱 `char`，字符方法调用失败**
  - **来源**：T14 让 IL 推导式真正执行后，既有 `Old8Lang.Tests/Compiler/Collections/ListComprehensionTests.Run_ListComprehensionStringTransform` 暴露。与推导式无关，纯 `for-in` 同样失败。
  - **最小复现**：`text <- "hello"; for c in text { PrintLine(c.ToUpper()) }`：`-il` 运行时报 `Method 'System.Char.ToUpper' not found`（非泛型枚举 `Current` 是装箱 `char`）；`-f`/`-vm` 正常。推导式已通过元素转换（装箱 char → 单字符 string）对齐解释器语义，`for-in` 语句未修。
  - **影响**：IL 模式下 `for` 循环遍历字符串时元素不是语言字符串；推导式与 `for-in` 的元素类型因此不一致。
  - **待办**：把 `EmitForInElementConversion` 的字符串分支与推导式对齐，补三模式回归。
