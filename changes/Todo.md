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

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [ ] **IL 在同步 lambda 中 await 时整个调用被静默跳过（T09 验证时发现）**
  - **来源**：G7/T09 验证「异步体内调用含 await 的 lambda」时发现。
  - **现象**：解释器/VM 输出 `sync:1 / final:2:2`；IL 编译成功、退出码 0，但没有任何输出，lambda 内的 await 调用点被跳过。IL 路径本次未改动，属于既有缺口。
  - **待办**：单独复现 IL 对 lambda 内 await 的编译/执行路径，确认状态机边界后再修。
  - **复检（2026-12-08，R01）**：探针 `changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/r01_sync_lambda_await.old8` 三模式均 `sync:1 / final:2:2 / done`，`-il`/`-vm` 各重复 3 次稳定，**未复现**；按规则保持未勾选，后续入口为该探针。

- [x] **IL 的 `LockedVariable` 不支持 `.Increment()/.Decrement()`（T10 验证时确认）**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` G7/T10 包装器能力矩阵验证。
  - **现象**：解释器 `LockedVariableLangValue` 的 `Dot` 支持 `.Value/.Get()/.Set()/.Update()/.Increment()/.Decrement()/.Add()`；IL 的 `DotOperatorILHelper` 只覆盖 Value/Get/Set/Add，`.Increment()/.Decrement()` 报「锁定变量不支持方法」。VM 的成员派发未覆盖 `LockedVariableLangValue`（`.Set` 等报 `MethodNotFoundError`）。
  - **待办**：为 IL/VM 补齐包装器成员能力或明确记录为模式限制（同步更新 MODE_SUPPORT），并补回归。
  - **关闭（2026-12-08，R02）**：IL/VM 补齐 `Update`/`Increment`/`Decrement`，VM 同时补齐 `Value`/`Get`/`Set`/`Add` 派发，七个成员三模式一致；错误语义见 `test.md` §5 P7 的错误矩阵（`TypeError` / `AttributeError` / `MethodNotFoundError` / IL 编译期 `InvalidOperationError`）。正式回归 `TestFiles/*/locked_variable_members_r2.old8` 三模式、持久化 DLL 与 `.o8c` 往返输出一致；MODE_SUPPORT / API_REFERENCE / CHANGELOG 已同步。见本 change `test.md` §5 P7/G6。

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [x] **解释器拒绝把 `null` 返回给 `-> object` 注解函数（T13 验证时发现）**
  - **来源**：G7/T13 验证「显式 `return null` 仍触发 `??`」时发现；IL/VM 正常。
  - **现象**：`async func f() -> object { return null }` 在解释器抛 `TypeError: 类型不匹配: 期望 object，但得到 null`（`TypeChecker.ValidateAndConvertReturnType`）；去掉返回注解后三模式一致。
  - **待办**：解释器返回类型校验应允许 `object`（及其他可空场景）承接 `NullLangValue`，与 IL/VM 对齐后补三模式回归；本次 T13 用例避开该组合，不宣称注解 path 跨模式一致。
  - **关闭（2026-12-08，R03）**：`TypeChecker.IsPolymorphicCompatible` 多态兜底实参顺序颠倒已改正；探针 `r03_object_return_null.old8` 修后三模式均输出 `sync:fallback` / `async:fallback`。见本 change `test.md` §5 P1/G1。

## Round 2 回归测试中发现的其他问题（2026-12-07）

- [x] **IL：形参用算术赋值 `i <- i + 1` 时写入新建局部而非参数槽，循环条件读旧值导致死循环**
  - **来源**：G8/T19 三模式回归编写 `finally_completion_state.old8` 时发现；参数作循环计数器在 `-il` 下无输出超时。
  - **最小复现**：`func f(i:int) -> int { while i < 3 { i <- i + 1 } return i }`：`-il` 死循环，`-f`/`-vm` 输出 3。`i <- 1`（非 Operation 赋值）正常，循环条件改用局部变量也正常。
  - **根因**：`EmitOperationSetValueToIl` 没有 `ArgumentIndices` 分支，落到「新建局部变量」路径；循环条件已按 `ldarg` 生成，后续读取被新局部遮蔽但条件仍读旧参数值。HEAD 版本同一路径也无参数分支，属既有缺口。
  - **规避**：本轮永久用例已改为先把计数器写成局部变量（`i <- 0`）再进入循环。
  - **待办**：在 `EmitOperationSetValueToIl` 增加形参分支（复用 `EmitDefaultSetValueToIl` 的 Starg 路径），补三模式回归。
  - **关闭（2026-12-08，R04）**：`EmitOperationSetValueToIl` 已补参数分支（`IlTypeCoercion.Emit` + `Starg`），最小复现三模式输出 `3`。见本 change `test.md` §5 P2/G2。

## G1 实施中发现的三端差异（2026-12-07，本轮不修）

- [x] **IL 接受动态 null 写入非可空值类型槽，解释器/VM 拒绝**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p2/t_g1_dynamic_null_to_int.old8`。
  - **现象**：`func getNull() -> object { return null }; n:int <- getNull(); PrintLine(n)`：`-f` 抛 `TYPE_ERROR 期望 int，但得到 null`，`-vm` 抛 `VmException 变量 'n' 类型不匹配: 期望 int`，`-il` 正常运行并打印 `null`。
  - **影响**：非可空注解在 IL 下可被运行期 null 绕过，后续值类型使用可能产生无效位模式。
  - **待办**：确定动态 null 入非可空槽的统一运行期契约（三端一致拒绝），补 IL 运行期检查与三模式回归。
  - **关闭（2026-12-08，R05）**：修前复检 `-f` 抛 `TYPE_ERROR`、`-vm` 抛 `VmException` 均已拒绝，仅 `-il` 接受并打印 null（与历史基线一致，见本 change `artifacts/p0/baseline/summary.txt:13-15`）；已新增 `TypeChecker.IsNonNullableValueTypeAnnotation` 统一空值契约，IL 在局部写入点发射 `GuardNonNullableValueTypeWrite`、VM `CheckTypeMatch`/`FastTypeMatches` 按同一契约判定，修后三模式统一拒绝且原值不被破坏。见本 change `test.md` §5 P1/G1。

- [x] **非可空值类型全局在声明后的无注解写入 null，三模式均接受**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p2/t_g1_int_global_null_write.old8`。
  - **现象**：`g:int <- 5` 后 `func clearG() -> void { g <- null }`，三模式均把 g 写成 null（输出 `5` 后 `g ?? -1` 为 `-1`），而声明期 `n:int <- null` 三模式均拒绝。
  - **影响**：同一非可空注解在声明与后续写入上规则不一致；当前三端行为一致，属共享缺口。
  - **待办**：决定后续写入按声明注解校验，统一三端并补回归；与上一条的动态 null 槽检查一并设计。
  - **关闭（2026-12-08，R06）**：带注解全局的后续写入改为持续校验（解释器 `_declaredGlobalTypes`；IL `GlobalVariableScope.Annotations` + `TryEmitGlobalStore` 非空守卫；VM `PreprocessGlobalVariables` 记录注解并在写入时复查），修后三模式 `5 / write-rejected / 5`。已知限制：IL 对非 null 的错误类型顶层重赋值仍偏宽，另待后续 change。见本 change `test.md` §5 P1/G1。

- [x] **VM 拒绝非可空引用注解 `s:string <- null`，解释器/IL 接受**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p2/t_g1_ref_null.old8`。
  - **现象**：`-f`/`-il` 接受并打印空值，`-vm` 抛类型不匹配。
  - **影响**：引用类型的可空性规则三端不一致；`string?` 与非可空引用的语义需一次冻结。
  - **待办**：冻结引用类型可空契约（`T?` 与非可空分别允许什么），据此统一三端并更新 MODE_SUPPORT/CHANGELOG。
  - **关闭（2026-12-08，R07）**：引用类型 null 契约随 R05 的统一判定对齐，探针三模式 `fallback` 正常；注解赋值矩阵 xUnit 44 项通过。见本 change `test.md` §5 P1/G1。

- [ ] **IL：带注解顶层全局重赋「非 null 的错误类型」仍不报错（R05/R06 修复后的已知限制）**
  - **来源**：`changes/2026-12-08-Todo非偶发问题修复方案/` P1/G1 修复范围说明。
  - **现象**：`x:int <- 1; x <- "hello"` 在 IL 编译/运行均不报错，而解释器与 VM 会拒绝；本组验收只覆盖 null 契约，非 null 的错误类型重赋值未处理。
  - **待办**：把 `GlobalVariableScope.Annotations` 的写入守卫从「非空」扩展到完整类型匹配，补三模式回归后勾选。

## G5 实施中发现的三端差异（2026-12-07，本轮不修）

- [x] **IL：函数返回顶层全局对象后，调用方对返回值做成员访问生成无效 IL**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` 的 G5/T08 探针（探测「右侧单次求值」时发现）；不含对象解构即可复现。
  - **最小复现**：`class P { name <- "" }; person <- P(); person.name <- "Alice"; func readPerson() -> object { return person }; PrintLine(readPerson().name)`，`-il` 报 `IL验证错误 [IL001] 无效的IL代码`（CLR 在创建委托时检测到无效 IL），`-f`/`-vm` 正常输出 `Alice`。函数体改成返回参数（`return o`）再对结果取成员则正常；只定义函数不调用也正常。
  - **影响**：IL 模式下「函数返回全局对象 + 链式成员访问」组合不可用；与全局字段定型的 `GlobalVariableAnalysis` 路径相关，属既有缺口。
  - **待办**：复查全局对象作为返回值时的 IL 局部/字段装载，补三模式回归。
  - **关闭（2026-12-08，R08）**：根因在 `VisitSetStatement` 成员写分支缺少动态兜底（接收者与右值留在栈上），已补 `DotOperatorILHelper.SetDynamicObjectProperty` 运行期路径；探针 `artifacts/p0/r08_global_object_return.old8` 三模式与持久化 DLL 均输出 `Alice`。见本 change `test.md` §5 P5/G3。

- [x] **IL：方法体内普通字段赋值不写回实例字段**
  - **来源**：同上 G5/T08 探针。不含对象解构即可复现。
  - **最小复现**：`class F { calls <- 0; func bump() -> int { calls <- calls + 1; return calls } }; f <- F(); PrintLine(f.bump()); PrintLine(f.calls)`：`-f`/`-vm` 输出 `1`/`1`，`-il` 输出 `1`/`0`（方法内读到的是更新后的值，但实例字段保持 0）。
  - **影响**：IL 模式下实例字段的自增/回写语义与另两模式不一致；对象解构写字段的路径（`{name: stored} <- o`）不受影响，已验证三模式一致。
  - **待办**：复查方法体内字段赋值的 `this.field` 装载与 `stfld` 目标，补三模式回归。
  - **关闭（2026-12-08，R09）**：`EmitOperationSetValueToIl` 同处补字段分支（`Ldarg_0` + 类型转换 + `Stfld`），修后 `-il` 与 `-f/-vm` 一致输出 `1/1/1/1/1`；定向 xUnit 48 项通过。见本 change `test.md` §5 P2/G2。

- [x] **IL：同步闭包捕获外层函数参数编译失败**
  - **来源**：同上 G5/T08 探针（闭包捕获路径）。不含对象解构即可复现。
  - **最小复现**：`func makeGrabber(o: object) -> object { result <- ""; func inner() -> object { result <- o; return result }; return inner() }`，`-il` 编译期报 `变量 'o' 未声明`；只有闭包体直接使用外层参数时失败，捕获外层局部变量并赋常量可通过。与既有「IL 异步函数内闭包捕获局部变量编译失败」条目同属闭包捕获缺口，此处为同步函数 + 参数场景。
  - **影响**：IL 模式下同步嵌套函数无法读取外层参数；对象解构的捕获写回路径因此只能在解释器/VM 验证。
  - **待办**：让同步闭包捕获外层函数参数进入显示类字段，补三模式回归。
  - **关闭（2026-12-08，R10）**：嵌套具名函数改为 lambda 同款闭包转换，形参经 `ArgumentIndices` 捕获、稍后赋值的局部预建共享单元；原最小复现三模式均输出 `grab`。矩阵与持久化产物见本 change `test.md` §5 P5/G3。注：解释器对「逃逸后写回外层局部」仍有缺口，另见下方条目。

- [x] **VM：嵌套推导式作为投影表达式时，外层推导式结果为空**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` 的 G5/T14 探针。与对象解构无关，IL/解释器均正常。
  - **最小复现**：`r13 <- [[y for y in [1, 2]] for x in [1, 2]]; PrintLine(r13.Length)`：`-f`/`-il` 输出 `2`，`-vm` 输出 `0`（内层推导式作为外层投影时元素丢失；两段 `for` 子句的多层推导式在 VM 正常）。
  - **影响**：VM 模式下推导式投影不能是另一个推导式；嵌套列表构造需改用显式循环语句。
  - **待办**：排查 VM `EmitComprehensionLevel` 投影分支与结果局部槽的类型/生命周期，补三模式回归。
  - **关闭（2026-12-08，R11）**：根因是推导式每轮追加后残留一个返回值使后续读写错位；`EmitComprehensionLevel` 最内层追加后补 `Pop`（语句位置净增为 0）。修后三模式 `2/2/1/2/1/2` 一致。见本 change `test.md` §5 P3/G5。

- [x] **VM：推导式内联作为 `Assert.Equal` 实参时断言参数错位**
  - **来源**：`changes/2026-12-07-Todo确定性缺口修复方案/` 的 G5/T14 xUnit 探针。与对象解构无关，`-f`/`-il` 均正常。
  - **最小复现**：`Assert.Equal(3, [x + 1 for x in [1, 2, 3]].Length)`：`-vm` 报 `断言失败: 期望值 'null' 但实际为 '3'`（第一个实参变成 null）；改为先 `n <- [x + 1 for x in [1, 2, 3]].Length` 再 `Assert.Equal(3, n)` 则正常。`PrintLine([x + 1 for x in [1, 2, 3]].Length)` 在 VM 也正常。
  - **影响**：VM 模式下推导式直接作为静态类方法实参不可用；怀疑与既有 `__list_append` 每次迭代留下一个 null 结果的栈泄漏叠加。
  - **待办**：排查 `__list_append` 结果未 Pop 与实参数组构造的交互，补三模式回归。
  - **关闭（2026-12-08，R12）**：与 R11 同根因（推导式每轮残留返回值导致后续调用实参错位），同一修复；修后三模式 `before/after` 正常，VM 理解语义定向 xUnit 29 项通过。见本 change `test.md` §5 P3/G5。

- [x] **IL：`for` 循环遍历字符串得到装箱 `char`，字符方法调用失败**
  - **来源**：T14 让 IL 推导式真正执行后，既有 `Old8Lang.Tests/Compiler/Collections/ListComprehensionTests.Run_ListComprehensionStringTransform` 暴露。与推导式无关，纯 `for-in` 同样失败。
  - **最小复现**：`text <- "hello"; for c in text { PrintLine(c.ToUpper()) }`：`-il` 运行时报 `Method 'System.Char.ToUpper' not found`（非泛型枚举 `Current` 是装箱 `char`）；`-f`/`-vm` 正常。推导式已通过元素转换（装箱 char → 单字符 string）对齐解释器语义，`for-in` 语句未修。
  - **影响**：IL 模式下 `for` 循环遍历字符串时元素不是语言字符串；推导式与 `for-in` 的元素类型因此不一致。
  - **待办**：把 `EmitForInElementConversion` 的字符串分支与推导式对齐，补三模式回归。
  - **关闭（2026-12-08，R13）**：`EmitForInElementConversion` 增加 string/object 分支，经 Runtime `ForInElementConverter.ConvertDynamicElement` 只转换字符串迭代产生的装箱 char（语言独立 char 值保持原样），同步与异步回退路径同修；修后三模式 `H/E/L/L/O`，动态 object 来源与非字符串对照均不回归。见本 change `test.md` §5 P4/G7。

## R10 同步闭包修复中发现的其他问题（2026-12-08）

- [ ] **解释器：内层具名函数逃逸后写回外层局部报 NAME_ERROR**
  - **来源**：`changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/r10c_named_closure_escape.old8`（IL/VM 已由同 change 修复并通过）。
  - **最小复现**：`func makeCounter(seed: int) -> object { count <- seed; func bump() -> int { count <- count + 1; return count }; return bump }; f <- makeCounter(10); PrintLine(f())`：`-f` 在 `count <- count + 1` 处报 `NAME_ERROR 名称 'count' 未定义`；`-il`/`-vm` 输出 `11`/`12`。
  - **边界**：内层函数不逃逸、定义函数内直接调用时解释器正常（`return bump()` 场景输出 `11`）；只读捕获正常；仅「外层返回后经委托再写回」失败。
  - **待办**：解释器具名函数闭包作用域应绑定外层可写变量而非新建同名局部，与 lambda 捕获语义对齐后补三模式回归。

- [ ] **VM：不同外层函数中的同名嵌套函数按名冲突**
  - **来源**：建 R10 正式回归 `TestFiles/*/sync_named_closure_r10.old8` 时发现（原 R10 探针函数名唯一，未覆盖此场景）。
  - **最小复现**：两个外层函数各自定义嵌套 `inner`（一个写回 `result`，一个读 `suffix`）：`-f`/`-il` 输出 `a`/`b?`，`-vm` 输出 `a`/`a`（第二次调用解析到第一个 `inner`）；若第二个 `inner` 引用自身外层形参，VM 报 `NAME_ERROR 名称 'o' 未定义`。
  - **待办**：VM 嵌套函数元数据/闭包环境应按所在外层作用域区分同名函数，不能全局按名字解析。
  - **规避**：本 change 的正式回归文件已将嵌套函数改为唯一名。

## 复审轮（agy review）发现的其他问题（2026-12-08）

- [ ] **IL：无注解动态变量经闭包写回 null 报托管 NRE / 普通重赋静默保留旧值**
  - **来源**：复审探针 `p03e_no_annot.old8` / `p03f_plain_reassign.old8`（无类型注解，不属 G1 注解契约范围）。
  - **现象**：`x <- 5; g <- () -> { x <- getNull() }; g()`：`-f`/`-vm` 接受写回（后续 `x == null` 为 true），`-il` 运行期报 `[RUNTIME_ERROR] Object reference not set...`；纯重赋 `x <- getNull()` 时 `-il` 打印 `false`（值未变成 null），另两模式 `true`。
  - **待办**：无注解动态变量在 IL 的静态槽与动态值分裂需统一（与「非 null 错误类型顶层重赋值偏宽」同属 IL 动态赋值缺口），修复后补三模式回归。

- [ ] **IL：未知类型注解的非 null 值放行**
  - **来源**：复审探针 `p04b_unknown_value.old8`。
  - **现象**：`y:NonExistentType <- 1`：`-f`/`-vm` 拒绝（期望 NonExistentType），`-il` 直接执行输出 `accepted`；null 变体（`<- null`）三模式已统一拒绝，此条仅剩非 null 值。
  - **待办**：IL 对无法解析的类型注解应报解析错误或按声明校验，不静默放行；补三模式回归。

- [ ] **IL：`list<int> <- null` 编译期拒绝，解释器/VM 接受**
  - **来源**：复审探针 `p04d_known_refs.old8`。
  - **现象**：`l:list<int> <- null`：`-f`/`-vm` 接受（`l == null` 为 true），`-il` 编译期报「类型注解为 list<int>,但实际值不是列表」；同类已解析引用类型 `string`/用户类在 IL 均接受 null。
  - **待办**：IL 的列表注解 null 检查与 G1 引用 null 契约对齐（接受 null 或三端一致拒绝），补三模式回归。

- [ ] **VM：async 函数内同步 lambda 捕获外层局部报 NAME_ERROR（待复检）**
  - **来源**：复审报告 §二 R01 核对中的顺带观察。
  - **现象**：复审称 `async func` 内同步 lambda 捕获外层局部（如 `tag <- "local"`）在 `-vm` 报 `NAME_ERROR 'tag' 未定义`；本次用两个简化变体（lambda 直接调用、await 前后混合）复检，三模式均输出 `local`，未复现。
  - **待办**：用 R01 完整变体矩阵（含 TaskCompletionSource 挂起恢复）复检；复现后按 VM 闭包捕获存储排查。

## 第二轮复审（review.md #1–#7）发现的其他问题（2026-12-08）

- [ ] **IL：`del` 形参后重绑定 `null` 仍被原形参注解拒绝**
  - **来源**：第二轮复审 #2 邻近探针 `/tmp/o8r2/r2_08_del_param.old8`（`func f(x:int) { del x; x <- getNull(); return x ?? "was-null" }`）。
  - **现象**：`-f`/`-vm` 输出 `was-null`；`-il` 抛「期望 int，但得到 null」——形参的 CLR 参数槽位仍为 `int`，`del` 的运行期清除标记只放行守卫，未加宽参数槽位。
  - **待办**：IL 对可能被 `del` 的形参在方法入口落入 object 局部（或加宽参数槽），修复后补三模式回归。

- [ ] **IL/VM：外层 `del` 后闭包写回 `null` 仍按捕获注解拒绝**
  - **来源**：`/tmp/o8r2/r2_09_del_closure.old8`（`x:int <- 5; g <- () -> { x <- getNull() }; del x; g()`）。
  - **现象**：`-f` 输出 `was-null`；`-il` 在闭包写回点、`-vm` 在调用处均报期望 int——`del` 的运行期清除状态未跨闭包捕获环境传递（显示类/LocalManager 的继承注解与 VM 捕获注解快照各自持有旧注解）。
  - **待办**：清除状态随捕获槽位共享（IL 显示类字段 / VM 捕获环境标记），修复后补三模式回归。

- [ ] **IL：`try/catch` 块内直接 `return` 报 CLR invalid program（既有边界）**
  - **来源**：第二轮复审 #5 附注。
  - **现象**：把「方法字段写 null」用例的 `try`/`catch` 改为块内直接 `return`，`-il` 运行期报 `Common Language Runtime detected an invalid program`；与字段守卫无关。
  - **待办**：检查 IL 异常处理器范围内的 `ret` 发射（栈平衡 / `leave` 处理），修复后补三模式回归。

## 第三轮复审（review.md #1–#4）发现的其他问题（2026-12-08）

- [ ] **IL：块作用域/闭包写回注解局部变量不做类型守卫（跨模式差异）**
  - **来源**：第三轮官方套件复查 `TestFiles/InterpreterTests/annotated_local_assignment_test.old8`（旧豁免契约）时用 `/tmp/o8r3/probe_block_assign.old8`、`/tmp/o8r3/probe_closure_assign.old8` 实测。
  - **现象**：`x:int` 后再写 `"bad"`（块作用域）与闭包写回外层 `x:int` 为 `"s"` 时，`-f`/`-vm` 在写入点抛类型不匹配；`-il` 前者放行、后者写坏槽位后在 `x.ToStr()` 处抛 `InvalidCastException`（非可捕获的 Old8Exception）。
  - **待办**：IL 为注解局部变量/闭包捕获槽位加写入点守卫（与 P9-3 的解释器/VM 契约对齐），修复后补三模式回归；InterpreterTests 成功用例已按 `-f` 现状改写（拒绝并经 catch 验证），IL 侧无对应 formal 文件。

- [ ] **VM：注解守卫异常被 catch 时污染调用方活动操作数栈**
  - **来源**：第三轮 R18 xUnit 事实（`Assert.Equal(5, thrower())`、`Assert.Equal("REJECTED:10", outer())`）实测，最小探针 `/tmp/o8r3/probe_try_stack.old8`、`/tmp/o8r3/probe_try_stack3.old8`。
  - **现象**：被调函数在 `try` 内触发注解类型守卫（`x:int; x <- "bad"`）并捕获后正常返回时，VM 把抛出瞬间的操作数残值（`"bad"`/`null`）留在共享值栈上，调用方先前压入的实参被顶替：`Assert.Equal(5, thrower())` 报「期望值 'bad' 但实际为 '5'」。普通 `throw` 不触发（probe3 三模式通过），仅注解守卫抛出路径出现；-f/-il 正常。**归因（第四轮复审核对）**：HEAD 既有缺陷——旧守卫路径 `Dup → IsType → JumpIfTrue → LoadConst → Throw` 本就未在 `Throw` 前 `Pop` 栈上副本；P9/P10 把守卫扩展到全局与捕获写入后暴露面扩大，非本轮新引入。
  - **待办**：守卫抛出前平衡操作数栈（或在 catch 展开时按帧基准确截断），修复后补三模式回归；R18 事实已改写为「先取返回值再断言」以规避该无关缺陷。

- [ ] **IL：方法体内嵌套具名函数（捕获 `this`）编译报 "Unable to import a global method or field from a different module"**
  - **来源**：第四轮复审 #1 邻近探针 `/tmp/o8r4/nested_fn.old8`（`class C { func run() { func inner(x: object) {...}; return inner("hi") } }`）。
  - **现象**：`-f`/`-vm` 输出 `ok` / `field:5`；`-il` 编译期抛 `InvalidOperationException: Unable to import a global method or field from a different module`（`RuntimeModuleBuilder.GetMethodTokenInternal`）。属既有 IL 限制，与形参遮蔽修复无关（同一探针的 lambda 形态三模式正常）。
  - **待办**：排查嵌套具名函数在方法体内发射时跨模块引用字段/方法的 token 生成，修复后补三模式回归。

## 本轮最终验收中发现的测试问题（2026-12-08）

- [ ] **VM 性能测试使用全进程内存净增量断言，结果受 GC 等影响**
  - `VMMemoryUsageTests.MemoryUsage_AsyncOperation_MemoryIncreases` 性能档首次运行时报告净变化 -13975696 字节而失败；单独重跑完整性能档 210/210 通过。尚未确认失败根因；依据 `Docs/TESTING_GUIDE.md §1.1` 检查测量方法及测试隔离。

## 语法增强与性能演进方案测试中发现的问题（2026-12-08）

- [ ] **`.old8` 失败用例末行 `error` 标记会先触发语法错误，运行期错误未被真正执行**
  - **来源**：本方案执行 `TestFiles/run_*_tests.sh` 约定核对时发现。
  - **现象**：文件最后一行单写 `error` 时，解析器把它当作非法语句直接报 `SyntaxError`，测试脚本据退出码判为“预期失败”，但目标运行期错误（如类型不匹配、越界）根本没有执行到；因此 `.old8` 无法验证运行时失败路径。
  - **影响**：现有以 `error` 结尾的运行时失败用例只证明了“解析会失败”，不是真正的运行期断言；本方案的运行时错误改用 xUnit 覆盖。
  - **待办**：与测试脚本/解析器约定统一（例如专用注释标记或脚本侧期望错误码），迁移受影响用例后复跑四套脚本。

- [ ] **无剩余捕获的旧数组/对象解构在 IL/VM 不检查 const，且 IL 对已定型局部写坏槽位**
  - **来源**：本方案 P5 编写「const 部分写入」回归时发现：`[partialFirst, constSecond] <- [5, 6]`（无 `..rest`）走的是 P5 之前的旧解构路径（`array_destruct` Operation），与 `[a, ..tail]` 的新路径不同。
  - **现象 1**：const 目标不被拒绝。`c : const <- 1; {x: c} <- P(9)` 在 `-f` 抛异常并保留 `c=1`，`-il`/`-vm` 直接写入 `c=9`；数组形态同理（`a <- 0; c : const <- 2; [a, c] <- [5, 6]` 在 VM 写入成功）。
  - **现象 2**：IL 旧数组解构向已声明定型局部写 object 引用。`a <- 0;\nc <- 1;\n[a, c] <- [5, 6]` 在 `-il` 打印垃圾值（如 `881312`/`881336`），`-f`/`-vm` 输出 `5`/`6`；原因是旧路径 `GetOrCreateLocalVar(name, typeof(object))` 复用已有 int 槽后直接 `stloc` 对象引用。
  - **影响**：仅限无剩余捕获的旧解构；P5 的 `[a, ..tail]` 新路径三模式一致（含 const 守卫与槽位迁移）。P5 回归已改用 `.._` 保持新路径，未改动旧路径。
  - **待办**：把旧解构路径并入 P5 的 `Stage`/槽位迁移与 const 守卫（或解析期统一到 `ArrayDestructuringPattern`），补三模式回归。

- [ ] **新起一行以 `[` 开头的语句会被解析为上一行的索引访问**
  - **来源**：本方案编写 `[head, ..tail] <- ...` 测试时发现。
  - **现象**：上一行以表达式/赋值结束、下一行以 `[` 开头时，换行不终止表达式，`[` 被当作索引；必须在上一行补 `;` 才能开始新的解构/字面量语句。
  - **影响**：书写自然换行代码时行为反直觉；现有测试用分号规避，未改解析器。
  - **待办**：评估是否在换行 + `[` 后跟解构/字面量特征时优先断句，或至少在 Grammar 文档中明确该歧义与规避写法。
- 既有类型模式 `case n:int if ...` 的守卫绑定在解释器/VM 会写穿外层同名变量（`-f`/`-vm` 输出 5，`-il` 输出 100）；与 P4 结构模式绑定隔离同类但属既有缺陷，未在本方案修改。探针：`func typeLeak(v) { n <- 100; r <- match v { case n:int if n > 10 -> n; case _ -> n }; return r }; PrintLine(typeLeak(5))`。

- [ ] **无类型标注的大整数乘法在 IL 模式结果与其他模式不一致**
  - **来源**：本方案 P2/P3 基准（`P2P3ScenarioCatalog`）合并多段结果时发现：`accA * 1000000000000 + accB` 在 `-il` 输出 `62252002122956856`，`-f`/`-vm` 输出 `62252062252499000`（long 溢出后的截断方式不同），改用逐场景结果后一致。
  - **现象**：未声明类型的整数运算超出 64 位或乘积溢出时，IL 后端与解释/VM 尾数的语义不同；非本方案范围。
  - **待办**：定位 IL 无类型整数乘法选择的操作码/转换路径，与大整数提升规则对齐，补三模式回归。

- [ ] **VM 的 Tuple 模式绑定会写穿外层同名变量（既有缺陷）**
  - **来源**：审核报告残留风险条目（High-3 修复时要求顺带确认 TuplePattern），2026-12-08 探针复核。
  - **现象**：`func testPair(v) { a <- 100; b <- 100; r <- match v { case (a, b) -> a + b; case _ -> 0 }; return a }; PrintLine(testPair((1, 2)))` 在 `-f`/`-il` 输出 `100`，`-vm` 输出 `1`。
  - **判定**：HEAD `5449a337` 的 `BytecodeVisitor.Expressions.Conditional.cs` 已有 `GenerateTupleMatchCode` 按名 `AllocateLocal`，本次 diff 未触碰该路径；属既有缺陷，与 P4 结构模式绑定隔离同类但未扩大修改范围。
  - **待办**：Tuple 分支改用遮蔽槽位/作用域隔离（与结构模式相同的 `EnterScope`/`LeaveScope` 方案），补三模式回归。

- [ ] **IL 模式的 match 守卫内 `await` 不支持（既有缺陷）**
  - **来源**：审核报告残留风险条目（High-4 修复时要求确认 IL 异步状态机对 MatchExpression 的兼容边界），2026-12-08 探针复核。
  - **现象**：`async func judge(v) { return match v { case n:int if await gt(n, 3) -> n; case _ -> 0 } }` 在 `-f`/`-vm` 输出 `5`，`-il` 报 `CompilerException: IL 模式暂不支持表达式内部的 await（挂起时求值栈非空）`；结构模式守卫 `case [x, .._] if await gt(x, 10)` 同样如此。match 主体位置的 `await`（`match await five() { ... }`）三模式均正常。
  - **判定**：type 模式守卫在 HEAD 即走同一 IL 守卫生成路径，说明是既有异步降级限制（守卫在非空求值栈上求值），非 P4/P5 引入。
  - **待办**：在异步状态机中把守卫 `await` 提升到栈空位置（参考 Spread 元素的降级方式），或按 MODE_SUPPORT 记录该限制。

## R2-High-1 修复过程中的关联检查与 R3 修复（2026-12-08）

- [x] **IL：match 绑定遮蔽闭包捕获的同名形参时 `VisitLangId` 先查捕获导致 NPE（R3-High-1 已修复）**
  - **来源**：R2 探针 `artifacts/fixes/r2high1_closure_iso.old8`、`r2high1_closure_vb.old8`；绑定名改为 `q` 后三模式正常。
  - **现象**：`func f(v:object, px:int) { get <- () -> px; r <- match v { case [px, .._] -> px; case _ -> -1 } ... }` 在 `-il` 抛 `NullReferenceException: Object reference not set to an instance of an object.`，`-f`/`-vm` 正常；`case px -> px`（纯变量绑定）同样复现，非结构模式特有。
  - **更正**：第三轮复审认定该项直接破坏 P4/P5 的对象/列表模式契约，不再按无关既有豁免处理。
  - **修复**：`LocalManager.DetachCapturedLocal`/`RestoreCapturedLocal` + `CompilerVisitor.VisitMatchExpression` 结构模式分支编译窗口（try/finally）保存、屏蔽、恢复同名 `SharedCapturedLocals`/`CapturedLocals`。
  - **验证**：`artifacts/fixes/r3high1_closure_capture.old8`、`TestFiles/*/param_shadow.old8`、`StructuralPattern_ShadowedCapturedSymbols_RestoreCaptureMetadata_ThreeModes` 三模式通过；详见本 change `fixes.md`、`test.md §16`。

- [ ] **VM：match 的纯变量/类型绑定遮蔽形参后不恢复原值（既有缺陷）**
  - **来源**：`artifacts/fixes/r2high1_vb_type_arms.old8`。
  - **现象**：`func aliasParam(v:object, px:int) { r <- match v { case px -> px }; return r.ToStr() + "," + px.ToStr() }; PrintLine(aliasParam(70, 5))` 在 `-f`/`-il` 输出 `70,5`，`-vm` 输出 `70,70`；`case px:int` 分支同样。
  - **判定**：与上文「type 模式守卫绑定在解释器/VM 写穿外层同名变量」同类；VM 绑定槽位未按分支作用域恢复，非本轮引入。
  - **待办**：VM 绑定改用遮蔽槽位/作用域隔离（同结构模式方案），修复后补三模式回归。

- [ ] **VM：类型模式守卫在类型不匹配时求值栈为空（既有缺陷）**
  - **来源**：R2 探针 `case px:int if px > 10` 传入非 int 值。
  - **现象**：`-vm` 报 `STATE_ERROR: 求值栈为空：指令 JumpIfTrue`；`-f`/`-il` 正常。
  - **判定**：`GenerateTypeMatchCode` 守卫路径在类型不匹配时 `JumpIfFalse` 弹出布尔后跳到守卫之后，外层 `JumpIfTrue` 读空栈；`git show HEAD` 同一代码，非本次引入。
  - **待办**：类型不匹配分支补齐外层判定所需布尔值（或调整跳转目标），修复后补三模式回归。

- [x] **IL：match 结果类型统一在绑定注册前计算，动态 payload 触发强制转换失败（R3-High-2 已修复，R4 推广至全部绑定模式）**
  - **来源**：R2 探测（`alias <- match v { case px -> px }` 传入 list；`listStr([1, 2], "orig")` 场景）。
  - **现象**：`-il` 抛 `Unable to cast object of type 'System.Int32' to type 'System.String'` 或 `Object[]`→`Int32`；`-f`/`-vm` 不报同错。
  - **更正**：第三轮复审认定该项直接破坏 P4/P5 的对象/列表模式契约，不再按无关既有豁免处理。
  - **修复**：`TypeInferenceVisitor.VisitMatchExpression` 对每个对象/列表结构模式分支临时移除同名 `LocalVar`/`NarrowedVarTypes` 并将 `LocalVarTypes` 置为 `object`，推断 result 后完整恢复三项元数据；R4 审计将同一遮蔽推广到变量/类型/元组绑定（`aliasDyn` 动态 payload 回归）。
  - **验证**：`artifacts/fixes/r3high2_result_type.old8`、`r4high1_vb_dyn.old8`、`TestFiles/*/param_shadow.old8`、`StructuralPattern_ShadowedCapturedSymbols_RestoreCaptureMetadata_ThreeModes` 三模式通过（VM 纯变量绑定不恢复仍见下条）；详见本 change `fixes.md`、`test.md §16–§17`。

## IL 闭包捕获与 is 窄化交互（2026-12-08 agy第五轮审核）

- [ ] 不含match时，`func noMatch(x:object) -> string { get <- () -> x; if (x is int) { return (x + 2).ToStr() + "," + get().ToStr() }; return "no" }` 的 IL 捕获加载未按窄化信息拆箱，`noMatch(42)` 的算术输出错误，后半仍为42。agy独立探针确认与本任务无关，记录于语法增强change review.md §18；未顺手修复，后续需在当前版本重新复现并补回归。

- [ ] **语法增强最终性能档 ObjectRelease 内存回收断言失败（2026-12-08）**：完整性能档209/210通过，`VMMemoryUsageTests.MemoryUsage_ObjectRelease_MemoryReclaimed`报peak21320、afterGC41696；测试文件本任务未修改，使用全进程净内存测量，尚未归因。证据见语法增强change `artifacts/final-verification/performance-full.log`。不得通过放宽断言处理，需独立复现/基线对照；本次未顺手修测试。


## 测试体系重构 P1 试点中发现的既有跨模式差异（2026-12-08）

- [ ] **整数幂运算 `2 ^ 3` 返回类型三模式不一致（VM 返回 `double`，解释器/IL 返回 `int`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P1 试点 `P1-SYN-ARITH-001`（宿主侧严格类型化观察 `ObservedValue` 检出，既有 `Assert.Equal(8.0, 2 ^ 3)` 因数值宽松相等未暴露）。
  - **现象**：`e <- 2 ^ 3` 在解释器与 IL 中为 `Int(8)`，在 VM 中为 `Double(8.0)`；`2.0 ^ 3` 三模式一致为 `Double(8.0)`。
  - **待办**：明确 `int ^ int` 的语言返回类型契约并对齐三端，补跨模式类型回归。

- [ ] **VM 集合注解元素类型不匹配（`items:list<int> <- {1, "x"}`）在运行期抛未包装 CLR 异常而非 `Old8Exception`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P1 试点 `P1-DIFF-ERRTIMING-001`。
  - **现象**：解释器在运行期抛 `Old8Exception (TYPE_ERROR)`，IL 在编译期抛 `CompilerException`，而 VM 在运行期抛出非 `Old8Exception` 的普通异常（`变量 'items' 类型不匹配: 期望 list<int>`），且与 `Docs/MODE_SUPPORT.md` 描述的“VM 编译期报错”不一致。
  - **待办**：确认 VM 集合元素注解检查的预期阶段（编译期 vs 运行期）并统一抛出结构化 `Old8Exception`/`CompilerException`，同步 `MODE_SUPPORT.md`。

- [ ] **`Docs/MODE_SUPPORT.md` 对 VM 32 位 `int` 溢出结果类型的表述需细化**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P1 试点 `P1-DIFF-INTOVERFLOW-001`。
  - **现象**：`2147483647 + 2147483646` 在解释器返回 `Double(4294967293.0)`，IL 为 32 位回绕 `Int(-3)`，而 VM 实际以 64 位整数 `Int(4294967293)` 保留（非 `double`）。
  - **待办**：在后续文档/语义对齐任务中明确 VM 64 位整数语义并更新 `Docs/MODE_SUPPORT.md`。
