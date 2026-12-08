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

- [ ] **IL 异步函数中「保存局部副本后 await，期间全局类实例被重绑定」触发 MoveNext NRE（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的对照探针；**不含 `??`/`?.` 同样复现**：`recv <- target; tmp <- await swap("!"); return recv.greet(tmp)`，其中 `swap` 在 await 内把全局 `target <- null`。
  - **现象**：IL 运行期在 `MoveNext` 抛 `NullReferenceException`（`Old8Exception: Object reference not set to an instance of an object.`），解释器与 VM 正常返回 `user!`。仅在全局为类实例、await 期间被重绑定、且 await 前保存了局部副本时出现；快照回归已改用 `target?.greet(await wipeTarget(...))` 形式避开该组合。
  - **影响**：IL 模式 async 中「局部持有类实例 + await 改写同名全局」不可用，属状态机字段提升/类型推断边界。
  - **待办**：复查提升字段的类型与赋值路径（是否被推断为具体类并在重绑定后保存了失效引用），补最小回归。
  - **复检（2026-12-07，G3/T04）**：G3 状态机捕获改造后重跑 `artifacts/p0/t04_async_local_snapshot.old8`，三模式仍输出 `user!` 与 `global target: null`，原 NRE **未复现**；按「未复现保留条目」规则不标已修，后续入口为该 probe。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §9。

## 解释器既有缺口

- [x] **解释模式下异步函数形参与外层同名变量共享绑定，调用后外层变量被改写（2026-12-07 安全成员访问 P2 异步用例中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 `TestFiles/InterpreterTests/safe_member_access_async.old8`；**不含 `?.`/`??` 的纯 `.` 版本同样复现**，与本特性无关。
  - **最小复现**：`async func plainDot(u) { Sleep(1); return u.greet("hi ") }`（`import Time`），先 `try { await plainDot(null) } catch (e) { }`，随后 `PrintLine("outer u after call: " + u)` 输出 `null`，再 `await plainDot(u)` 抛 `AttributeError: 类型 'NullLangValue' 没有属性 'greet'`。`AsyncFuncLangValue.RunAsync` 的参数绑定写进了定义处的作用域管理器，而不是调用期的新作用域。
  - **影响**：解释模式下，异步函数形参名与调用方/外层变量同名时会互相覆盖；第一个调用若传 null，外层变量随即变为 null。`?.` 异步用例已通过改用不同形参名隔离。
  - **待办**：`RunAsync` 为每次调用创建独立作用域再绑定参数；补“异步形参不污染外层同名变量”的回归测试。
  - **修复（2026-12-07，G2/T07）**：`AsyncFuncLangValue.RunAsync` 参数绑定由 `Set` 改为 `SetParameter`，只写本次调用新帧，不再回写外层同名变量。null/异常后外层不变、两个交错 async 调用各自保值；`async_param_isolation.old8` 三模式与 `AsyncParameters_StayIsolatedAndInterleavedCallsKeepTheirOwnValues_...` xUnit 通过。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §7。

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [ ] **IL 在同步 lambda 中 await 时整个调用被静默跳过（T09 验证时发现）**
  - **来源**：G7/T09 验证「异步体内调用含 await 的 lambda」时发现。
  - **现象**：解释器/VM 输出 `sync:1 / final:2:2`；IL 编译成功、退出码 0，但没有任何输出，lambda 内的 await 调用点被跳过。IL 路径本次未改动，属于既有缺口。
  - **待办**：单独复现 IL 对 lambda 内 await 的编译/执行路径，确认状态机边界后再修。

- [ ] **IL 的 `LockedVariable` 不支持 `.Increment()/.Decrement()`（T10 验证时确认）**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` G7/T10 包装器能力矩阵验证。
  - **现象**：解释器 `LockedVariableLangValue` 的 `Dot` 支持 `.Value/.Get()/.Set()/.Update()/.Increment()/.Decrement()/.Add()`；IL 的 `DotOperatorILHelper` 只覆盖 Value/Get/Set/Add，`.Increment()/.Decrement()` 报「锁定变量不支持方法」。VM 的成员派发未覆盖 `LockedVariableLangValue`（`.Set` 等报 `MethodNotFoundError`）。
  - **待办**：为 IL/VM 补齐包装器成员能力或明确记录为模式限制（同步更新 MODE_SUPPORT），并补回归。

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [ ] **解释器拒绝把 `null` 返回给 `-> object` 注解函数（T13 验证时发现）**
  - **来源**：G7/T13 验证「显式 `return null` 仍触发 `??`」时发现；IL/VM 正常。
  - **现象**：`async func f() -> object { return null }` 在解释器抛 `TypeError: 类型不匹配: 期望 object，但得到 null`（`TypeChecker.ValidateAndConvertReturnType`）；去掉返回注解后三模式一致。
  - **待办**：解释器返回类型校验应允许 `object`（及其他可空场景）承接 `NullLangValue`，与 IL/VM 对齐后补三模式回归；本次 T13 用例避开该组合，不宣称注解 path 跨模式一致。

## Round 2 回归测试中发现的其他问题（2026-12-07）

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
