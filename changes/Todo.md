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

- [ ] **IL 下函数局部变量与顶层 `int?` 变量同名时，顶层写 null 崩溃（2026-12-07 空值合并 P1 测试中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 IL 用例；**不含 `??` 的 6 行最小程序即可复现**，与本特性无关。
  - **最小复现**：`func explode() -> int { x <- 1 / 0; return x }; x:int? <- null; PrintLine("B")` 在 `-il` 下运行期抛 `Old8Exception: Object reference not set to an instance of an object.`（位置指向 `x:int? <- null`），解释与 VM 正常。
  - **机制判断**：`GlobalVariableAnalysis` 按名字把函数体中出现过的名字归为顶层全局；全局字段类型取函数内赋值 `x <- 1 / 0` 的 `int`（`int?` 注解在推断中被去问号），随后顶层 `x:int? <- null` 向 int 字段写 null 触发崩溃。函数内改名为 `tmp` 即通过。
  - **影响**：IL 模式顶层可空注解变量若与任意函数局部变量同名，会被错误提升/定型。`??` 测试已通过改用不冲突的局部名隔离该既有缺陷。
  - **待办**：全局分析应按作用域区分同名局部变量，并对 `?` 注解保留可空槽位；补最小回归。

- [ ] **IL 模式下 `int?` 形参/返回值被擦成非可空 `int`，传 null 即崩溃（2026-12-07 空值合并 P1 测试中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 验证 `??` 的可空路径时发现；**不含 `??` 的代码同样复现**，与本特性无关。
  - **现象**：`func idv(v: int?) -> int? { return v }; PrintLine(idv(null))` 在 `-il` 下运行期抛 `Old8Exception: Object reference not set to an instance of an object.`，解释与 VM 正常。`x:int? <- null` 顶层局部变量本身可正常声明与读取（槽位为 object），但函数形参与返回类型经 `TypeInferenceVisitor.VisitLangId` 的注解路径把 `int?` 去问号后返回 `typeof(int)`（`Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs` 约 169-172 行），导致参数槽位/返回转换按非可空 `int` 发射。
  - **影响**：IL 模式可空注解仅对顶层/局部变量（object 槽位）有效；函数签名上的 `int?`/`string?`（除引用类型外）无法安全承接 null。`??` 已按物理槽位为这类局部变量做了兼容（`NullishCoalescingTypeRules`），但形参表示是独立缺口。
  - **待办**：统一 `ResolveParameterType`/返回转换对 `?` 注解的降级规则（下沉为 object 或真实 `Nullable<T>`），并补 IL 可空形参 null/有值两路径回归。

- [ ] **IL 异步函数内闭包写回的函数局部变量对 async 函数不可见（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 构造「await 期间修改接收者」回归时的对照探针；**不含 `??`/`?.` 的代码同样复现**，与本特性无关。
  - **现象**：async 函数内创建闭包并由闭包写回函数局部变量（同步调用、无嵌套 async）后，async 函数继续读取该局部，IL 得到 null/旧值，解释器与 VM 得到写回后的值（探针为 42）。async 状态机把局部提升为字段，闭包写回的目标与状态机字段不是同一存储。
  - **影响**：IL 模式 async 函数与闭包共享局部变量时语义与另外两模式不一致；快照回归已改用全局变量/全局接收者构造，避开该缺口。
  - **待办**：让异步状态机提升后的字段与闭包捕获存储统一（与上一条「IL 异步函数内闭包捕获局部编译失败」同属状态机捕获边界），补跨模式回归。

- [ ] **IL 异步函数中「保存局部副本后 await，期间全局类实例被重绑定」触发 MoveNext NRE（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的对照探针；**不含 `??`/`?.` 同样复现**：`recv <- target; tmp <- await swap("!"); return recv.greet(tmp)`，其中 `swap` 在 await 内把全局 `target <- null`。
  - **现象**：IL 运行期在 `MoveNext` 抛 `NullReferenceException`（`Old8Exception: Object reference not set to an instance of an object.`），解释器与 VM 正常返回 `user!`。仅在全局为类实例、await 期间被重绑定、且 await 前保存了局部副本时出现；快照回归已改用 `target?.greet(await wipeTarget(...))` 形式避开该组合。
  - **影响**：IL 模式 async 中「局部持有类实例 + await 改写同名全局」不可用，属状态机字段提升/类型推断边界。
  - **待办**：复查提升字段的类型与赋值路径（是否被推断为具体类并在重绑定后保存了失效引用），补最小回归。

- [ ] **IL 中「顶层初始化为 null、函数内赋值 int」的全局参与 `??` 时在函数内 NRE（2026-12-07 `??` 探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 IL 探针；与「IL 下函数局部变量与顶层 `int?` 变量同名」同属 `GlobalVariableAnalysis` 全局定型问题，此处为独立表现。
  - **现象**：全局初始化为 `null`、随后在某函数内赋 int 后，该全局被推断为 int 字段；在另一个函数内执行 `g ?? fallback` 运行期抛 NRE，顶层直接 `g ?? fallback` 正常；同一形状改用 string（`g <- "changed"`）在函数内正常。
  - **影响**：IL 模式函数体内的 `??` 不能安全用于「null 起步、函数内改写为值类型」的全局；快照回归因此使用 string 型全局。
  - **待办**：随全局作用域/可空性定型修复一并处理，补 int/string 两路径回归。

- [ ] **带参数的静态类方法调用生成无效 IL（2026-12-07 弃元规则测试中发现）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证具名函数弃元形参时，扩展到类方法发现。
  - **现象**：`class C { static func stat(a, b) { return b + 1 } }; PrintLine(C.stat(1, 2))` 在 `-il` 下报 `IL验证错误 [IL001]: 无效的IL代码: Common Language Runtime detected an invalid program`（CLR 在创建委托时检测到无效 IL）；完全不含 `_` 与 `del` 时同样失败，解释与 VM 均输出 3。既有的 `CompilerTests/15_class_declaration.old8` 中静态方法无参数且未实际调用，未覆盖此路径。
  - **影响**：IL 模式下带参数静态方法的弃元形参无法验证（实例方法的 `_` 形参在 IL 下已验证通过）。
  - **待办**：复查静态方法参数绑定与调用点的 IL 生成。

## 解释器既有缺口

- [ ] **解释模式下异步函数形参与外层同名变量共享绑定，调用后外层变量被改写（2026-12-07 安全成员访问 P2 异步用例中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 `TestFiles/InterpreterTests/safe_member_access_async.old8`；**不含 `?.`/`??` 的纯 `.` 版本同样复现**，与本特性无关。
  - **最小复现**：`async func plainDot(u) { Sleep(1); return u.greet("hi ") }`（`import Time`），先 `try { await plainDot(null) } catch (e) { }`，随后 `PrintLine("outer u after call: " + u)` 输出 `null`，再 `await plainDot(u)` 抛 `AttributeError: 类型 'NullLangValue' 没有属性 'greet'`。`AsyncFuncLangValue.RunAsync` 的参数绑定写进了定义处的作用域管理器，而不是调用期的新作用域。
  - **影响**：解释模式下，异步函数形参名与调用方/外层变量同名时会互相覆盖；第一个调用若传 null，外层变量随即变为 null。`?.` 异步用例已通过改用不同形参名隔离。
  - **待办**：`RunAsync` 为每次调用创建独立作用域再绑定参数；补“异步形参不污染外层同名变量”的回归测试。

## IL/VM 对象解构（2026-12-07 弃元与变量删除开发中发现）

- [ ] **IL/VM 模式对象解构 `{name: n} <- obj` 无法使用（IL 编译期抛 `AnyLangValue类型缺少GetPropertyValue方法`，VM 字节码生成期报「不支持的赋值左侧表达式类型: Operation」）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 补充 IL/VM 弃元测试时发现；不含弃元的普通对象解构同样失败，与弃元/删除特性无关。
  - **现象**：解释模式输出正常（`Alice` / `30`）；IL 模式编译期在 `CompilerVisitor.Statements.cs` 的对象解构分支调用 `typeof(AnyLangValue).GetMethod("GetPropertyValue", ...)` 返回 null，直接抛 `InvalidOperationError`（`GetPropertyValue` 在 Runtime/Interpreter 中已不存在，疑似历史重构遗留的失效引用）；VM 模式在 `BytecodeVisitor.VisitSetStatement` 把对象解构误当 `Operation` 赋值目标，抛 `NotSupportedException`。
  - **影响**：IL/VM 模式无法使用对象解构语法，因此对象解构中的显式别名弃元（`{name: _}`）在 IL/VM 也无法验证；解释模式该语义已有测试（`TestFiles/InterpreterTests/discard_destructuring.old8`）。
  - **待办**：改用当前运行时 API 实现对象解构的属性读取，补齐 VM 对象解构编译，并补 IL/VM 对象解构与别名弃元测试。

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [ ] **IL 与解释器/VM 的非 await 异步调用启动时机不同（既有差异）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证「丢弃 Task 不隐式等待」时发现。
  - **现象**：`t <- bump()`（不写 `await`）后立即读取被异步函数修改的全局量：IL 输出 2（调用同步运行到完成），解释器与 VM 输出 1（异步体尚未写回）。改为 `_ <- bump()` 弃元时结果相同，与本特性无关。
  - **待办**：若需统一三种模式的异步启动/恢复时机，先明确语言语义（eager vs queued），再补跨模式回归。

- [ ] **IL/VM 的 `lock()` 不建立真实锁定语义（既有差异）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证「锁定变量不能删除」时发现。
  - **现象**：解释器 `lock(counter)` 会把原变量名登记为锁定变量，`del counter` 被拒绝；IL 只把值包成 `LockedVariableLangValue` 且不登记锁定名，VM 的 `ExecuteInVMInternal` 直接返回 `null`，因此两模式中 `del counter` 不会被锁定保护拒绝。锁定保护仅解释器生效，已写入 Grammar §5.4.9 与 MODE_SUPPORT 备注。
  - **待办**：若需三模式一致的锁定语义，先让 `lock()` 在 IL/VM 建立可查询的锁定标记，再补跨模式回归；在此之前不宣称该保护跨模式一致。

- [ ] **IL 异步函数内的闭包捕获该函数局部变量编译失败（既有缺口）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` P3 状态机路径验证时发现。
  - **现象**：`async func f() -> ... { v:int <- 1; g <- () -> v; ... }` 在 IL 模式编译期报「变量 'v' 未声明」；不使用 `del` 时同样失败，与删除特性无关。已写入 `Docs/MODE_SUPPORT.md` IL 已知限制第 11 条。
  - **待办**：让异步状态机提升后的局部变量可被同函数闭包捕获，并补跨模式回归。
- [ ] **VM 模式 `const` 仅部分生效**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证只读变量删除保护时发现。
  - **现象**：`x : const <- 1; del x` 在 VM 字节码生成期被拒绝（与 IL 一致）；但 `x <- 2` 普通重赋值在运行期以「期望 var 类型不匹配: 期望 const」报错，而非专门的只读赋值诊断，与其他赋值类型错误难以区分。删除路径本身符合预期，记录该诊断差异待统一。
  - **待办**：为 VM 只读变量重赋值提供与解释器一致的明确诊断，并补回归。

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [ ] **`await` 调用 void 异步函数时三种模式的返回值不一致（既有差异）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 修复审核缺陷时用 `??` 组合 void 异步调用发现。
  - **现象**：`async func logIt(tag) { PrintLine(tag) }` 后写 `(await logIt("L")) ?? await tick("R")`：解释器与 VM 把 await 结果当成 `VoidLangValue`（不是语言 null），只输出 `L`；IL 把 void 结果视为 null，输出 `L` 与 `R`。
  - **待办**：明确「await 一个无返回值异步函数」的语言语义（void 结果是否等同 null、能否参与 `??`），再统一三模式并补跨模式回归；在此之前不宣称 `??` 对 void await 结果跨模式一致。

## 惰性推导式与管道 P0 核对中发现的其他问题（2026-12-07）

- [ ] **IL 模式既有列表推导式是空壳（生成空 List），与 MODE_SUPPORT 标注不符**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P0 代码核对。
  - **现象**：`Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs:1899-1910` 的 `VisitListComprehension` 只 emit `newobj List<object>()`，没有循环与 Add；`Docs/MODE_SUPPORT.md` 却把列表推导式标为 IL 支持。解释器与 VM 实现正常。
  - **影响**：`[x for x in xs]` 在 IL 模式静默得到空列表；本 change 的新惰性推导式（P1）不复用该空壳，将在 IL 真实实现，但旧方括号推导式的缺口不属于本 change 语义范围。
  - **待办**：按 `ListComprehension` AST 在 IL 生成真实循环（可参考 VM `EmitComprehensionLevel`），补 `TestFiles/CompilerTests` 用例并修订 MODE_SUPPORT。

- [ ] **解释器与 VM 的 for-in / 列表推导式不 Dispose 枚举器**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P0 代码核对。
  - **现象**：解释器列表推导式与 VM for-in 只 `Pop`/`FreeLocal` 迭代器局部，不对 `IDisposable` 枚举器发 Dispose；提前 break 与异常路径同样不清理。IL for-in 已处理。
  - **影响**：对带 `finally`/资源释放的自定义迭代器，解释器与 VM 提前退出时清理不确定。本 change 的新惰性序列驱动自带 `try/finally`，不以旧路径为依赖。
  - **待办**：统一三端 for-in 的枚举器释放契约，并补提前 break / 异常路径回归。
  - **2026-12-07 更新（P5 收尾）**：VM for-in 的普通结束/break 共享 `DisposeResource` 路径、异常走 finally 表项、return 经快慢两条 `Return`/`ReturnVoid` 分发在退出前按异常表展开 finally，均释放迭代器；`async for` 消费异步序列的四场景（正常/break/throw/return）已在 VM 实测由 `async_consumer_exit_p5.old8` 覆盖。剩余缺口在解释器旧 for-in 与列表推导式路径。

- [ ] **`double` 等内置名遮蔽同名用户函数（解释模式）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P3 用例调试。
  - **现象**：定义 `func double(x:int) -> int { return x * 2 }` 后，解释模式 `double(5)` 与 `5 |> double` 均返回 5 而非 10，说明调用解析命中了内置转换而非用户函数；改名 `twice` 后正常。未确认是解析期还是运行期绑定优先级问题，也未在 IL/VM 复核。
  - **影响**：用户函数若与内置名重名会被静默遮蔽，属既有行为，与本 change 管道语义无关。
  - **待办**：确认三模式的一致性预期（报错还是用户定义优先），补回归用例并修订文档。

- [ ] **IL 生成器函数体内的 for-in 循环在第二次 MoveNext 抛 NRE（2026-12-07 P5 测试中发现）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` 的 IL 背压用例调试；**不含异步管道的最小程序同样复现**，与本特性无关。
  - **最小复现**：`func src() { for i in [1, 2, 3, 4, 5] { yield i } }; for v in src() { PrintLine(v) }` 在 `-il` 下仅输出 `1`，随后抛 `NullReferenceException`；解释与 VM 正常输出全部元素。生成器内改用 `while` 循环（含捕获外层列表）则正常。
  - **影响**：IL 模式下生成器体内不能使用 for-in；P5 IL 用例已改用 while 形式隔离（`TestFiles/CompilerTests/async_sequence_p5.old8` 注释标注）。
  - **待办**：复查生成器状态机对 for-in 循环体的编译（迭代器槽位与恢复点），补最小回归并修订 MODE_SUPPORT/LANGUAGE_FEATURES 标注。

- [ ] **VM 性能档 `VMEdgePerformanceTests.Edge_DeepRecursion` 在 xUnit 工作线程上栈溢出，崩溃测试宿主（2026-12-07 P6 性能档实测，基线可复现）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P6 性能档运行。
  - **现象**：`dotnet test --settings Old8Lang.Tests/performance.runsettings` 运行到 `VMEdgePerformanceTests`（`[Trait("Category","Performance")]`）时测试宿主崩溃，报告 `Stack overflow.`，栈顶为 `FunctionMetadata.get_Instructions()` → `VirtualMachine.ExecuteFrameLoop` → `ExecuteFrame` → `TryInvokeResolvedFunctionPositionalFastFromStack` 的重复递归帧；崩溃前已报 `Passed 171`，运行以 `Test Run Aborted.` 结束（EXIT=1）。用例本身为 `deep(120)` 的简单递归。
  - **基线对照**：在 `66cbd1a4` 的独立 worktree 中构建整个解决方案后，单独运行 `--filter FullyQualifiedName~VirtualMachine.Performance.VMEdgePerformanceTests` 同样 `Stack overflow.` 且 `Test Run Aborted.`，与本 change 无关。
  - **旁证**：同一 `deep(120)` 程序直接以 `dotnet run --project Old8Lang.App -- -vm` 在主线程执行成功（VM Execution Time ≈27ms），说明是 xUnit 工作线程栈容量不足时 VM 递归帧开销过大，而非语义错误。
  - **影响**：性能档无法整体跑绿；排除该类后其余性能/并发用例实测 179/179 通过。本 change 的 P0–P6 验收以「其余全绿 + 该既有崩溃基线复现」记录。
  - **待办**：为 VM 递归降低每语言调用栈帧开销，或让该性能用例在更大栈线程/子进程运行；确认后恢复性能档整体运行。

## Round 2 回归测试中发现的其他问题（2026-12-07）

- [ ] **IL 模式在 finally 块内禁止 `return`（编译期），解释器与 VM 允许**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` 第二轮复审 R2-3 回归用例。
  - **现象**：`try { throw "orig" } finally { if (flag) { return 2 } }` 在 `-il` 编译期报 `CompilerException: 在finally块中不允许使用return语句`；解释器与 VM 可运行（该 return 不覆盖正在传播的异常，只结束 finally 体）。因此 `finally_return_r2.old8` 只放入 InterpreterTests 与 VirtualMachine，未放 CompilerTests。
  - **待办**：确认该限制是有意设计还是既有缺口；若与解释器/VM 对齐，需要允许 finally 内 return 并保证异常优先语义。

- [ ] **解释器在 finally 内 `return` 后提前结束外层语句（catch 块只执行首条语句）**
  - **来源**：同上，编写 R2-3 回归时复现。
  - **现象**：`try { v <- f() } catch (e) { PrintLine(...); PrintLine(...) }`，其中 `f` 的 finally 内执行 `return 2`：解释器进入 catch 后只执行第一条语句，后续语句以及 try 语句之后的顶层语句都不再执行，程序静默退出（EXIT=0）。R2-3 回归因此把断言合并成 catch 首行的单条 `Assert.Equal`。
  - **待办**：修正解释器 return 标志在 finally/catch 边界上的泄漏，使 finally 内 return 只结束函数或仅结束 finally 体，不终止外层块；补三模式一致的回归。
