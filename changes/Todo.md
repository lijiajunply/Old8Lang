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

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [ ] **IL：带注解顶层全局重赋「非 null 的错误类型」仍不报错（R05/R06 修复后的已知限制）**
  - **来源**：`changes/2026-12-08-Todo非偶发问题修复方案/` P1/G1 修复范围说明。
  - **现象**：`x:int <- 1; x <- "hello"` 在 IL 编译/运行均不报错，而解释器与 VM 会拒绝；本组验收只覆盖 null 契约，非 null 的错误类型重赋值未处理。
  - **待办**：把 `GlobalVariableScope.Annotations` 的写入守卫从「非空」扩展到完整类型匹配，补三模式回归后勾选。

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

## 测试体系重构 P2 语法迁移中发现的既有跨模式缺陷（2026-12-08）

- [ ] **VM：`is not` 表达式结果丢失（返回 null），IL：`null is not null` 结果错误**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OP-002-N1` 拆分探针。
  - **现象**：`5 is not null` / `null is not null` 在解释器分别为 `true` / `false`；IL 对 `null is not null` 返回 `true`；VM 对两个表达式均返回 `null`（既非 true 也非 false）。`42 is int`、`"s" is string` 三模式一致。
  - **待办**：确定 `is not` 三模式语义并修复 IL/VM 结果类型与取值，补充跨模式回归；当前 `SYN-OP-002-N1` 仅保留 `is` 正例并标注缺口。

- [ ] **VM：逻辑异或 `xor` 结果错误（`true xor false` 返回 false）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OP-003-N1` 拆分探针。
  - **现象**：`true xor false` 在解释器与 IL 为 `true`，VM 为 `false`；其余 `&&`/`||` 短路行为三模式一致。
  - **待办**：修复 VM `xor` 指令实现并补三模式回归；当前 `SYN-OP-003-N1` 暂移除 xor 维度。

- [ ] **IL：读取弃元 `_` 的未声明错误在编译期而非运行期**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-LEX-003-E1`。
  - **现象**：`_ <- 1; PrintLine(_)` 在解释器为运行期 `NAME_ERROR`，IL 在编译期以 `CompilerException` 拒绝（`变量 '_' 未声明`），VM 运行期 `NAME_ERROR`。属于静态编译模式的阶段差异，尚未写入 `MODE_SUPPORT.md`。
  - **待办**：在模式差异文档中登记该错误时点差异，并按文档补 IL 覆写预期。

- [ ] **普通固定位置解构元素不足时的行为与 `MODE_SUPPORT.md` 表述需裁决**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 探针 `[a, b, c] <- [1, 2]`。
  - **现象**：解释器未在解构处报错，而是部分绑定 `a`/`b`，后续读取 `c` 才报 `NAME_ERROR`；`MODE_SUPPORT.md` 中“固定位置不足时整体失败、不部分绑定”的表述目前只与剩余解构 `[x, ..rest] <- []`（`INVALID_OPERATION_ERROR`）一致。
  - **待办**：确认该表述是否仅适用于剩余解构；若涵盖普通固定位置解构，需对齐实现或修订文档。
EOF

- [ ] **VM：顶层元组解构目标在脚本结束后不可见（绑定为局部量而非全局量）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-COL-005-N1`，宿主侧 `GetGlobalVariables()` 观察检出。
  - **现象**：`(a, b) <- (1, 2)` 在顶层执行后，解释器/IL 的全局表中可见 `a`/`b`，VM 的 `GetGlobalVariables()` 不包含它们；脚本内读取、赋值与函数访问三模式行为一致（`PrintLine` 输出相同）。`BytecodeVisitor.Statements.Basic.cs` 在名字既非已声明局部也非已声明全局时走 `DeclareLocalVariable`。
  - **待办**：明确顶层解构创建的绑定应进入全局表（与 `<-` 一致）并修复 VM 编译，或统一三模式的可观察性契约；当前 `SYN-COL-005-N1` 以 stdout 观察取值。

- [ ] **VM：多元素元组的宿主侧表示是右嵌套 CLR 元组**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-COL-001-N1`，宿主观察 `tup = (7, "ok", true)` 检出。
  - **现象**：解释器/IL 观察为 `Tuple(Int(7), String("ok"), Bool(True))`，VM 观察为 `Tuple(Int(7), Tuple(String("ok"), Bool(True)))`；语言层 `tup.Count()`、`tup[0..2]` 与打印 `(7, "ok", true)` 三模式一致。
  - **待办**：统一 VM 多元素元组的运行时构造形态（或让观察转换器按语言层扁平语义展开），避免调试器/内省工具读到嵌套结构；当前 `SYN-COL-001-N1` 的 `tup` 改由 stdout 观察。

- [ ] **非布尔条件 `if 1 { ... }` 三模式行为不一致且都不报错**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-003` 探针。
  - **现象**：`if 1 { PrintLine("bad") }` 在解释器静默跳过分支（无输出、退出码 0），IL/VM 视为真并执行分支；三模式均未给出 `non_bool_condition_negative` 期望的错误。`END`：与测试目录维度 `non_bool_condition_negative` 冲突。
  - **待办**：裁决非布尔条件应报错还是按真值转换，并统一三端；`SYN-CTL-003-N1` 仅使用布尔条件。

- [ ] **顶层 `break` 三模式不一致：解释器静默接受，IL 报错，VM 抛非结构化异常**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-007` 探针。
  - **现象**：单独 `break` 在解释器退出码 0、无输出；IL 运行期 `INVALID_OPERATION_ERROR`；VM 抛普通 `Exception`（非 `Old8Exception`）。与目录维度 `outside_loop_or_func_negative` 期望不符。
  - **待办**：三端统一为结构化错误（解释器补检查，VM 包装为 `Old8Exception`），补回归；`SYN-CTL-007-N1` 不覆盖该负例。

- [ ] **for-in 循环变量赋值文档与实际不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-005` 探针。
  - **现象**：`for x in [1, 2] { x <- x + 1 }` 三模式均静默执行、退出码 0；`Docs/Old8Lang_Grammar.md` §5.4.4 标注该写法为 ❌ 错误。
  - **待办**：确认应报错还是允许（仅影响本轮循环变量），对齐实现或修订文档；后续按结论补负例。

- [ ] **IL：字典多变量 for-in 中经条件分支写外层变量落到影子局部**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-005` 探针。
  - **现象**：`total <- 0; for k, v in {"a":1,"b":2} { if k == "a" { total <- total + v } }` 之后 `total` 仍为 0（分支内打印可见 1）；同样写法在解释器/VM 为 1。循环体内直接 `total <- total + v`（无 if）三模式一致。
  - **待办**：修复 IL 在 `for k, v in dict` 体内条件分支的变量作用域解析；`SYN-CTL-005-N1` 暂不使用该组合。

- [ ] **VM：`const` 重赋值抛出无错误码的 `VmException`，与解释器/IL 的结构化 `TYPE_ERROR` 不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-CTL-001` 探针（`ro : const <- 1; ro <- 2`）。
  - **现象**：解释器与 IL 抛 `TypeError (Code=TYPE_ERROR)`，VM 抛 `VmException`（`Code=<none>`），宿主分类为 HostException；消息内容三端一致。
  - **待办**：让 VM 的只读重赋值复用结构化 `TypeError`（带 `TYPE_ERROR` 码）；当前负例改用未声明变量读取（IL 编译期差异为文档既定项）。

- [ ] **`new()` 约束下 `T()` 构造三模式均失败，与 Grammar 示例不符**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-005` 探针（`func makeDefault<T>() -> T where T: new() { return T() }`）。
  - **现象**：`T()` 在解释器/IL 报 `NAME_ERROR`（名称 'T' 未定义），VM 报 `METHOD_NOT_FOUND_ERROR`；`Docs/Old8Lang_Grammar.md` §5.7 泛型约束示例使用了该写法。
  - **待办**：补齐 `new()` 约束下的泛型实例化语义或修订文档示例；`SYN-FN-005-N1` 改用显式/推断类型参数与列表泛型。

- [ ] **泛型约束不满足时抛 `ArgumentException`（非结构化语言错误），且 IL 为编译期**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-005` 探针（`func keepRef<T>(item:T) -> T where T: class` 传入 `5`）。
  - **现象**：解释器/VM 运行期抛 `ArgumentException`，IL 在编译期抛 `ArgumentException`；三端消息一致但类型不是 `Old8Exception`，宿主观察归类为 HostException。
  - **待办**：统一为结构化错误码并明确阶段差异；补回归后恢复该负例。

- [ ] **VM：带 `where T: class` 约束的泛型函数无法按类实例实参推断类型参数**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-005` 探针（`keepRef(Widget())`）。
  - **现象**：解释器/IL 返回实例，VM 报 `INVALID_OPERATION_ERROR`（无法推断泛型函数 'keepRef' 的类型参数）；显式 `keepRef<Widget>(...)` 未测。
  - **待办**：补齐 VM 从类构造实参推断类型参数，与 `MODE_SUPPORT.md` 泛型函数推断来源描述对齐。

- [ ] **VM：多余实参被静默忽略，解释器/IL 报 `ARGUMENT_ERROR`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-001` 探针（`func f(a:int)` 调用 `f(1, 2)`）。
  - **现象**：解释器运行期 `ARGUMENT_ERROR`，IL 编译期 `ARGUMENT_ERROR`，VM 正常返回 `1`（多余实参未校验）。
  - **待办**：VM 增加实参数量上限校验；统一三端错误阶段（IL 编译期差异需在文档登记）。

- [ ] **重复形参名在函数声明中被静默接受**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-001` 探针（`func bad(a:int, a:int)`）。
  - **现象**：三模式均正常执行并返回第二个 `a`，无解析/编译错误；与目录负例维度 `missing_extra_duplicate_arg_negative` 的意图不符。
  - **待办**：裁决重复形参是否应拒绝，并在解析或编译期统一校验。

- [ ] **`params` 参数位置校验缺失/时点不一：VM 完全不校验，解释器与 IL 在执行/编译期报 `SYNTAX_ERROR`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-FN-001` 探针（`func bad(params xs:array<int>, y:int)` + `bad(1)`）。
  - **现象**：CLI 因预检三模式均报 `SYNTAX_ERROR`；经框架进程内适配器执行时，解释器在 Execute 抛 `SyntaxError`，IL 在 Compile 抛 `SyntaxError`，VM 未校验该规则而是继续执行并在调用处报 `ARGUMENT_ERROR`。`LangParser.Build` 本身不拦截该规则。
  - **待办**：把 `params` 位置规则前移到解析期（三端一致），或至少给 VM 补校验；当前 `SYN-FN-001-E1` 改用解析期可拦的形参列表错误。

- [ ] **VM：多级类继承（祖父类）直接方法分派触发栈溢出**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-002` 探针（`Animal` → `Dog` → `Puppy`）。
  - **现象**：`p <- Puppy("Bud"); p.describe(); p.kind()`（`Puppy` 仅覆盖 `kind`，`describe`/`init` 来自祖父类）在解释器/IL 输出 `Dog:Bud,puppy`，VM 报 `Stack overflow. Repeated 306 times`；两级继承（`Dog extends Animal`）直接调用与混合列表多态循环三模式均正常。
  - **待办**：排查 VM 多级继承方法查找/`super` 分派递归；`SYN-OOP-002-N1` 暂用两级继承覆盖 override/super/多态。

- [ ] **VM：接口默认方法在未覆盖类上不可见（`METHOD_NOT_FOUND_ERROR`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-003` 探针（`interface IResettable { func describe() -> string { return "default" } }` + 未覆盖的 `class Plain implements IResettable`）。
  - **现象**：解释器/IL 输出 `Widget:w,default`，VM 报 `类 'Plain' 中未找到方法 'describe'`；`Docs/MODE_SUPPORT.md` 矩阵标注三模式支持接口默认方法。
  - **待办**：让 VM 在类未覆盖时回退接口默认实现（与 IL 的 `MergeMixinMembers` 对齐）；`SYN-OOP-003-N1` 改用类显式实现的多接口形状。

- [ ] **VM：父 mixin（`mixin B extends A`）的字段与方法未合并到类实例**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-004` 探针（`class Item with Counted`，`Counted extends Tagged`）。
  - **现象**：单级 mixin（`class Item with Tagged`）三模式输出 `tag:one,base,item`；带父 mixin 时解释器/IL 输出 `tag:one,count:one,tag:item,item`，VM 先报父字段 `FIELD_NOT_DECLARED_ERROR`，去掉 mixin 字段后报父方法 `METHOD_NOT_FOUND_ERROR`（仅直接 mixin 被合并）。
  - **待办**：VM 递归合并父 mixin（`Docs/MODE_SUPPORT.md` 矩阵声称已支持「含父 mixin」）；`SYN-OOP-004-N1` 暂用单级 mixin 的字段与方法隔离。

- [ ] **接口方法未实现时三模式行为不一：解释器静默通过，IL `RUNTIME_ERROR`，VM `METHOD_NOT_FOUND_ERROR`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-003` 负例探针（`class Square implements IShape` 未实现 `area`，调用 `s.area()`）。
  - **现象**：解释器无输出、退出码 0；IL 报 `RUNTIME_ERROR`（CLR invalid program）；VM 报 `METHOD_NOT_FOUND_ERROR`；无统一结构化错误。
  - **待办**：裁决缺失实现应在解析/编译/运行哪个阶段报什么码，并统一三端；当前不纳入负例。

- [ ] **泛型类静态成员在 IL 与 VM 不可用**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-005` 探针（`class Holder<T> { public static count:int <- 0; ... Holder.count <- Holder.count + 1 }`）。
  - **现象**：解释器输出 `null,x,7,3`；IL 编译报「所有函数必须显式声明返回类型」（`init` 已标注 `-> void`，信息误导）；VM 报 `NAME_ERROR 名称 'Holder' 未定义`。`Docs/MODE_SUPPORT.md` §7 声称泛型类支持静态成员。
  - **待办**：补齐 IL/VM 泛型类静态成员访问；`SYN-OOP-005-N1` 暂覆盖显式/推断实例化与可空泛型字段。

- [ ] **泛型类显式类型参数与构造实参不匹配时 IL 报无错误码的验证失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-OOP-005` 负例探针（`Box<int>("nope")`）。
  - **现象**：解释器/VM 运行期 `TYPE_ERROR`（`参数 'v' 类型不匹配`）；IL 编译期报「IL代码验证失败，共发现 1 个错误」且无结构化错误码。
  - **待办**：IL 在泛型特化调用处生成带错误码的 `TYPE_ERROR`（或编译期明确的类型不匹配错误）；补三模式负例回归。

- [ ] **match 无分支命中时三模式错误形态不一：解释器 `INVALID_OPERATION_ERROR`，IL NRE，VM 无错误码**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-001` 负例探针（`match 99 { case 1 -> "one" case 2 -> "two" }`）。
  - **现象**：解释器 `INVALID_OPERATION_ERROR`（消息含 `99`），IL `RUNTIME_ERROR` + `Object reference not set to an instance of an object.`，VM 抛「Match 表达式没有匹配的分支」但无错误码（宿主归为 HostException）。Grammar §4.9.5 声称抛 `InvalidOperationError`。
  - **待办**：IL/VM 统一为带 `INVALID_OPERATION_ERROR` 码的结构化错误；补负例回归后启用 `no_match_error` 维度。

- [ ] **VM：范围模式对非数值输入按数值强制转换，行为错误**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-001` 探针。
  - **现象**：`case [1~3]` 遇到 `true` 时 VM 匹配成功（`true` 被当成 1），解释器/IL 落到后续分支；遇到字符串 `"hi"` 时 VM 报 `The input string 'hi' was not in a correct format.`；遇到 `3.5`/`null` 后再经 `case n:int if ...` 会触发既有「类型模式守卫求值栈为空」缺陷。
  - **待办**：VM 范围模式仅对可比较数值生效，其他类型按不匹配处理；当前 `SYN-PAT-001-N1` 把字符串分支放在范围分支之前且不匹配非数值输入。

- [ ] **解释器同步生成器在创建时即执行到首个 `yield`，且体内对全局的写入在消费后不可见**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-006` 探针（生成器体内 `runs <- runs + 1`）。
  - **现象**：`g <- tracked()` 后立即读取全局 `runs`：解释器为 0、消费后仍为 0；IL/VM 创建后为 0、消费后为 1。解释器生成器体在创建时已执行首个 `yield` 前的代码，但写回落在生成器帧内。MODE_SUPPORT 未描述该差异。
  - **待办**：解释器生成器改为首次消费才启动，并把体内全局写入落到共享全局槽位；`SYN-PAT-006-N1` 暂不观察生成器内的全局副作用。

- [ ] **IL：LINQ 查询结果（静态为 `ListLangValue`）不支持 `.Length` 属性**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-PAT-005` 探针。
  - **现象**：`res <- from x in nums ... select ...; res.Length` 在解释器/VM 可用，IL 编译期报 `INVALID_OPERATION_ERROR 类型 ListLangValue 没有属性 Length`；改用 `res.Count()` 三模式一致。数组 `.Length` 在 IL 正常。
  - **待办**：IL 为列表值补 `Length` 属性（与 `Count()` 等价），或在文档登记仅 `Count()` 可用；`SYN-PAT-005-N1` 统一使用 `.Count()`。

- [ ] **嵌套重抛后捕获到的异常值形态不一：解释器包装成带错误码的文本，IL/VM 保持原始字符串**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-ERR-001` 探针（内层 `catch (e) { throw "outer:" + e }`，外层 `catch (e) { return e }`）。
  - **现象**：IL/VM 返回 `outer:inner`；解释器返回包括 `[RUNTIME_ERROR] ... outer:inner` 与调用栈行的多行文本，并写入 stdout。
  - **待办**：统一嵌套重抛时 `e` 的语言层表示（建议保持被 `throw` 的原值）；`SYN-ERR-001-N1` 暂不打印嵌套重抛的异常内容。

- [ ] **顶层 `defer` 三模式行为不一：解释器/IL 静默忽略，VM 在程序结束前执行**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-ERR-003` 负例探针（顶层 `defer { PrintLine("top") }`）。
  - **现象**：解释器与 IL 只输出 `after`；VM 输出 `after` 后追加 `top`；三模式都不报错。目录维度 `outside_function_negative` 期望报错。
  - **待办**：裁决顶层 `defer` 是否应报错并统一三端；当前不纳入负例。

- [ ] **IL：select 接收分支 `case v from ch` 未绑定接收值（始终得到 0）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-ERR-006` 探针（向 `ChannelCreateBounded(1)` 发送 100 后 `select { case v from ch -> ... }`）。
  - **现象**：解释器/VM 的 `v` 为 100，IL 为 0；发送分支与 `case _ from ch` 丢弃接收在 IL 正常。
  - **待办**：IL select 接收分支把实际值写入目标变量；当前用例只观察发送分支、默认分支与丢弃接收。

- [ ] **IL：文件模块别名导入失效（`import { f as g } from "./mod.old8"`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-001` 探针。
  - **现象**：`import { helpDouble as hd } from "./modhelper.old8"` 后调用 `hd(7)`，解释器/VM 输出 `14`，IL 运行期 `NAME_ERROR 名称 'hd' 未定义`（普通命名导入与静态类别名导入 IL 正常）。
  - **待办**：IL 导入绑定阶段记录文件模块别名；`SYN-MOD-001-N1` 暂不使用文件模块别名。

- [ ] **VM：文件模块选择性导入顶层变量失败（`import { value } from "./mod.old8"`）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-001` 探针。
  - **现象**：模块文件含 `helpValue <- 21`，`import { helpValue } from "./modhelper.old8"` 在解释器/IL 输出 `21`，VM 报 `IMPORT_ERROR 模块中未找到符号 'helpValue'`（模块内函数可被导入）。
  - **待办**：VM 模块导出表纳入顶层变量；`SYN-MOD-001-N1` 暂只导入函数。

- [ ] **解释器：字典 `as` 类转换会覆盖同名全局/外层变量**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-006` 探针。
  - **现象**：`class Pair { public a:int; public b:int }`、全局 `b <- 123`，执行 `p <- {"a": 7, "b": 8} as Pair` 后解释器全局 `b` 变成 `8`（IL/VM 保持 `123`）；字段名与外部变量同名即触发。
  - **待办**：解释器字典→类转换只在实例字段作用域内赋值，禁止写穿外层/全局绑定；`SYN-MOD-006-N1` 改用不与外部变量同名的字段。

- [ ] **VM：类型注解守卫错误缺少结构化错误码**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-005` 负例探针。
  - **现象**：`items:list<int> <- {1, "x", 3}` 与 `x:int <- "hello"` 在 VM 抛 `VmException`，`ErrorCode` 为空；解释器/IL 分别为 `TYPE_ERROR`。测试框架已把 `VmException` 归类为语言错误，但契约仍无法断言稳定错误码。
  - **待办**：VM 注解校验抛出带 `TYPE_ERROR` 码的 `Old8Exception`；补三模式负例回归。

- [ ] **原生 extern 符号解析时点不一：解释器导入时即解析，IL/VM 首次调用才解析**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-003` 探针。
  - **现象**：仅声明 `extern "libc.dylib" func definitely_not_a_symbol_98765() -> int`（不调用）时，解释器导入阶段报 `INVALID_OPERATION_ERROR`，IL/VM 正常输出后续语句；调用后三模式均报错但错误码不同（解释器 `INVALID_OPERATION_ERROR`、IL `RUNTIME_ERROR`、VM `METHOD_NOT_FOUND_ERROR`）。
  - **待办**：统一解析时点或明确文档化；`Docs/MODE_SUPPORT.md` §12 只写了「缺符号报 `METHOD_NOT_FOUND_ERROR`」，与解释器/IL 实际不符。

- [ ] **文档冲突：集合注解元素不匹配在 VM 实际为运行期报错**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-005` 负例探针。
  - **现象**：`MODE_SUPPORT.md#已知限制` 写「解释器运行期 `TYPE_ERROR`，IL/VM 编译期报错」，实测 VM 在 Execute 阶段抛 `VmException`（`BytecodeCompiler.Compile` 不报错）。
  - **待办**：裁决 VM 应编译期拒绝还是运行期报错，并同步 `MODE_SUPPORT.md` 与用例预期。

- [ ] **IL/解释器：缺失托管程序集错误消息重复 `.dll` 后缀**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 `SYN-MOD-002` 负例探针。
  - **现象**：`extern "NoSuchAssembly.dll" GhostLib Nope ghost` 被解释器/IL 报成「无法找到 DLL 文件: NoSuchAssembly.dll.dll」，而 VM 报 `NoSuchAssembly.dll`；不影响错误码与用例断言。
  - **待办**：补齐扩展名时先判断是否已以 `.dll` 结尾。

- [ ] **`VmLifecycleRetentionTests.ThreadAndChannelLifecycle_ReleasesAllTrackedConcurrencyResources` 偶发失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P2 全量默认档回归（2026-12-08）。
  - **现象**：全量运行时断言 `Expected: 2, Actual: 0`（`VmLifecycleRetentionTests.cs:155`），单独重跑通过；疑似与并发执行下的计时/回收窗口有关，与本次测试框架改动无关。
  - **待办**：判断是否应归入 `Performance` 档或改为确定性的回收等待断言，避免全量档偶发红。

- [ ] **IL：`GetMemberInfo(obj, methodName)` 对类实例报“对象不是类实例”**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-094` 探针。
  - **现象**：`Docs/MODE_SUPPORT.md#12` 标注反射 API IL ✅，但 `GetMemberInfo(Foo(), "bar")` 在 IL 运行期抛 `RUNTIME_ERROR: 对象不是类实例`；解释器/VM 正常。
  - **待办**：补齐 IL 的成员反射或修正模式支持矩阵。

- [ ] **IL：`ReadLine()` / `Input()` 不读取标准输入，返回空串**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-012` 探针。
  - **现象**：同一用例在解释器/VM 读到 `line1/line2`，IL 返回 `""` 且不输出 `Input` 提示；用例已用 IL 覆写记录该差异。
  - **待办**：实现 IL 标准输入读取或文档化限制。

- [ ] **IL：`Error(...)` 生成无效 IL，整个程序编译验证失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-013` 探针。
  - **现象**：`Error("err-line")` 在 IL 触发 `IL 验证错误 [IL001]: 无效的 IL 代码`；解释器/VM 正常写 stderr。
  - **待办**：修正 `Error` 的 IL 发射。

- [ ] **VM：`ForEachAsync` 回调看不到外层局部变量**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-009` 探针。
  - **现象**：回调内 `res.Add(x)` 首次执行报 `NAME_ERROR: 名称 'res' 未定义`；解释器/IL 正常；当前用例改用无副作用回调覆盖入口。
  - **待办**：修复 VM 异步回调的闭包捕获。

- [ ] **VM：`Aggregate`（含初值重载）与 `First/Last(谓词)` 抛宿主 `ArgumentException`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-072..075` 探针。
  - **现象**：`{1,2,3}.Aggregate((a,x)->a+x)`、`Aggregate(fn, 10)`、`First(pred)`、`Last(pred)` 在 VM 均抛宿主 `ArgumentException`（「参数必须是累加器函数」/「参数必须是谓词函数」），闭包与具名函数都失败；解释器/IL 正常。宿主异常不能作为语言错误期望，用例已单列为已知缺陷。
  - **待办**：修复 VM 的委托识别，或统一抛 `VmException` 并同步用例。

- [ ] **VM：`Reduce(fn, initial)` 忽略初值**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-041` 探针。
  - **现象**：`{1,2,3}.Reduce((a,x)->a+x, 10)` 解释器/IL 得 16，VM 得 6；`Reduce(fn)` 三端均为 6。用例已用 VM 覆写记录差异。
  - **待办**：让 VM 的带初值重载真正以初值起算。

- [ ] **解释器/IL：`List/Array/Dictionary.ToTuple()` 返回空元组**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-092`、`API-INS-186`、`API-INS-134` 探针。
  - **现象**：`{1,2}.ToTuple()` / `[1,2].ToTuple()` 解释器/IL 的 `Count()` 为 0、`ToStr()` 为 `()`，VM 为 2 个元素；Dictionary.ToTuple 还叠加 VM 宿主异常。用例已用 VM 覆写或已知缺陷记录差异。
  - **待办**：修正 `LangListToTupleMethod` 在解释器/IL 下的元素复制。

- [ ] **VM：`Tuple` 的选择器聚合与 `IndexOf` 失效**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-233`、`API-INS-254..257` 探针。
  - **现象**：`(1,2,3).Sum((x)->x*2)`、`Average(selector)` 在 VM 抛宿主 `InvalidOperationException`（「选择器返回的值必须是数字类型，但得到了 IntLangValue」）；`Min/Max(selector)` 抛 `INVALID_OPERATION_ERROR`（无法对 Int 执行取反）；`(1,2,1).IndexOf(1)` 在 VM 对存在的元素也返回 -1（解释器/IL 为 0）。相同写法在 Array 上三端正常。用例已单列为已知缺陷。
  - **待办**：修正 VM 中 Tuple 实例方法的参数解包。

- [ ] **VM：`Tuple.ToDict()` 拒绝元组对/列表对**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-260` 探针。
  - **现象**：`(("a",1),("b",2)).ToDict()` 在 VM 抛宿主 `InvalidOperationException`（「ToDict 要求列表元素是键值对（元组或包含两个元素的列表）」），解释器/IL 正常；改为数组对 `(["a",1],...)` 仍然失败。用例已单列为已知缺陷。
  - **待办**：修正 `LangListToDictMethod.ExecuteInVMInternal` 对 Tuple 实例的元素解包。

- [ ] **IL：空元组 `Tuple()` 产出的值为 NullLangValue，实例方法报 RUNTIME_ERROR**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-226` 探针。
  - **现象**：`Tuple().FirstOrDefault(7)` 在 IL 抛 `RUNTIME_ERROR: 实例必须实现 ILangList 接口，实际是 NullLangValue`；解释器/VM 返回 7。用例改用单元素元组覆盖重载，空元组缺省回退路径暂未计入三模式契约。
  - **待办**：修正 IL 下空元组的构造。

- [ ] **VM：`Dictionary.ToArray()/ToTuple()` 抛宿主 `ArgumentException`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-133/134` 探针。
  - **现象**：`{"a":1}.ToArray()`/`ToTuple()` 在 VM 抛 `ArgumentException`（「实例必须实现 ILangList 接口…当前类型：Dictionary」）；解释器/IL 下 ToArray 正常，ToTuple 返回空元组。用例已单列为已知缺陷。
  - **待办**：为 Dictionary 提供专用的数组/元组转换。

- [ ] **VM：`Task.Then/Catch/ContinueWith` 的 `.Result` 传播不稳定**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-195/196/198` 探针。
  - **现象**：VM 下回调本身会执行，但返回任务的 `.Result` 常见为 `null`，重跑偶尔又能拿到回调返回值；解释器/IL 稳定返回回调值。用例改为只断言回调副作用，返回值缺陷单列为已知缺陷。
  - **待办**：修复 VM 中任务续延结果的回传。

- [ ] **IL：`TaskCompletionSource()` 构造生成无效 IL，整个程序编译验证失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-199..204` 探针。
  - **现象**：任何使用 `TaskCompletionSource()` 的程序在 IL 报 `IL001 无效的IL代码（CLR在创建委托时检测到无效IL代码）`；解释器/VM 正常。用例已将 IL 记录为该 API 组在 Compile 阶段的明确不支持。
  - **待办**：修正 IL 下 `TaskCompletionSource` 构造或委托生成。

- [ ] **VM：`Dictionary.Keys()` 返回宿主 `KeyCollection`，无法调用实例方法**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-INS-068` 探针。
  - **现象**：`gb.Keys().Join(",")` 在 VM 报 `METHOD_NOT_FOUND_ERROR: 类 'KeyCollection' 中未找到方法 'Join'`；解释器/IL 正常。
  - **待办**：VM 的 `Keys()` 应返回语言列表或包装为可调用集合。

## 测试体系重构 P3 API 迁移中发现的既有缺陷（2026-12-08）

- [ ] **IL/VM：统一模块静态成员访问不可用（Vector2/3/4/N.Zero、VectorN.Unit）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-165/181/197/212/213` 探针。
  - **现象**：解释器返回向量值；IL 抛出未包装 `NotSupportedException`（归类 `HostException`），VM 抛 `AttributeError`（归类 `LanguageError`）。属平台限制而非语言语义，用例已单列已知缺陷。
  - **待办**：让 IL/VM 分派统一模块静态成员，或同步 `Docs/MODE_SUPPORT.md` 标注仅解释器可用。

- [ ] **VectorN：`params double[]` 构造无法由语言调用，`Normalize` 不可达**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-207` 探针。
  - **现象**：`Vector.VectorN(3.0, 4.0, 0.0)` 报参数绑定失败（仅 `VectorN(3)` 单参可用）；零向量调用 `Normalize` 会除零，因此该成员没有可执行路径。
  - **待办**：修正宿主参数展开或提供 `VectorN(int, double[])` 重载。

- [ ] **IL：值对象 `GetHashCode()` 与相等性不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 Vector 用例。
  - **现象**：`Vector2(3,4).GetHashCode()` 在 IL 与解释器/VM 结果不同且不稳定，无法用于跨模式断言；用例改为只断言哈希字符串非空。
  - **待办**：统一值对象哈希实现或文档化限制。

- [ ] **Math.VectorAdd：嵌套列表参数抛宿主 `InvalidCastException`（全模式）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-104` 探针。
  - **现象**：`Math.VectorAdd([[1.0],[2.0]], [[3.0],[4.0]])` 无法转为 `double[][]`，异常未包装为语言错误，用例无法捕获，单列未执行。
  - **待办**：在绑定层把语言列表转换为 `double[][]` 或抛 `TypeError`。

- [ ] **Csv：`WriteCsv`/`WriteCsvFromDictionary` 宿主强转失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-138/139` 探针。
  - **现象**：语言列表/字典实参被直接强转宿主类型抛 `InvalidCastException`，语言层不可捕获；写入与回读维度未执行。
  - **待办**：补齐 Csv 写入侧的集合转换。

- [ ] **TemplateEngine：`RenderHtml/RenderConfig` 的 `variables` 字典宿主强转失败**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 Template 探针。
  - **现象**：字典字面量无法转为 `Dictionary<string, object>`，变量替换维度未执行，仅验证无变量模板。
  - **待办**：与 Csv 同类，补齐字典参数绑定。

- [ ] **ML：分类标签 schema 不匹配与训练产物退化**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-260..262/265/266/268..272` 探针。
  - **现象**：`TrainLogisticRegression`/`TrainFastTreeClassification` 期望标签为 Boolean，CSV 加载器却给 Single；回归/KMeans 训练可跑通但返回的 `ITransformer` 退化为 `List<object>`，导致 Evaluate/Save/Load 链不可达。
  - **待办**：统一标签列类型并在返回时保留训练器宿主对象。

- [ ] **Database：ORM 的 `Type`/CLR 实体参数无法由语言构造**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-293/298/300/301/304` 探针。
  - **现象**：`Delete/Insert/Update(entity)` 与 `QueryAll/QueryById(entityType)` 需要 CLR 对象或 `System.Type` 实参，语言侧没有对应值，单列未执行。
  - **待办**：设计语言侧实体/类型描述符，或调整 API 签名。

- [ ] **Serialization：Protobuf 与 `Type` 参数入口对语言不可用**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-MOD-274/275/279..283` 探针。
  - **现象**：反序列化需要 `System.Type`，Protobuf 系列要求 protoc 生成的 `IMessage` 类型；语言值触发宿主异常，7 项单列未执行。
  - **待办**：决定是否为语言提供类型令牌，或文档明确这些 API 仅供宿主使用。

- [ ] **全局 `Assert(actual, expected)` 在 IL/VM 不校验、恒返回 true**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-GLB-114` 探针（同时澄清文档冲突）。
  - **现象**：解释器不等时抛 `AssertionError`；IL（`Ldc_I4_1`）与 VM（直接返回 true）未实现断言，负例在两端静默通过。用例已按实测编码逐模式契约。
  - **待办**：在 IL/VM 实现相等比较与 `AssertionError`，或文档标注该限制。

- [ ] **IL：`TestRunner.GetStatistics` 静态类分派缺失**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 `API-STC-051` 探针。
  - **现象**：解释器/VM 返回空统计字典；IL 报 `RUNTIME_ERROR: Method 'System.RuntimeType.GetStatistics' not found`（把静态类当作 CLR 类型反射）。
  - **待办**：修正 IL 的 `TestRunner` 静态类分派。

- [ ] **API 清单生成器：Vector 类成员按名称并集产生 8 个伪入口**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P3 Vector 目录校验。
  - **现象**：`Vector2/3/4/N` 的成员按名称并集生成，导致 `Vector2.ToArray`、`Vector3.Unit`、`Vector4.Cross`、`VectorN.Cross` 等实际不存在的入口进入清单。
  - **待办**：清单生成按具体类（而非名称并集）展开成员，或增加 `phantom` 标记。

- [ ] **进程内 VM 的 `./` 相对导入以工作目录为基准，与解释器/IL/CLI 不一致**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P4 文件桥接探针。
  - **现象**：入口位于 `imports/relative_import.old8` 时，解释器/IL 与 CLI 三模式都按入口所在目录解析 `./lib/util.old8`；进程内 VM（`CreateVirtualMachine(bytecode, workspaceDirectory)`）只按工作目录解析，报 `IMPORT_ERROR`。P4 共享文件用例已改为入口位于工作区根目录以覆盖三模式，未掩盖该差异。
  - **待办**：确认 VM 模块加载在设置工作目录后是否应优先使用源文件目录，并与 CLI 行为对齐。

- [ ] **VM：`break` 退出 `try` 时跳过同级 `finally`**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P4 高风险交互探针 `P4-HRI-002`。
  - **现象**：解释器/IL 在 `break` 跳出循环时执行 `try` 的 `finally`（累计 `total=23`）；VM 跳过 `finally`（`total=22`）。`return`/`throw` 展开路径三模式一致。
  - **待办**：在 VM 的循环跳转指令中派发未完成的 finally 区域，并与解释器/IL 对齐；对齐后移除 `HighRiskInteractionConformanceTests` 的 VM 覆写并更新 `MODE_SUPPORT.md` 已知限制第 14 条。

- [ ] **VM 生命周期资源快照测试在并行全量档下偶发失败（全局状态竞态）**
  - **来源**：`changes/2026-12-08-测试体系重构方案/` P6 全量验收（默认档 8163 项并行运行）。
  - **现象**：`VmLifecycleRetentionTests.ThreadAndChannelLifecycle_ReleasesAllTrackedConcurrencyResources` 断言 `ResourceManager.GetActiveResourceSnapshot()` 前后相等，实测 `Expected: 2, Actual: 0`；单跑该套件 3/3 通过。其他并行集合在本测试的 before/after 快照之间创建并释放并发资源，导致全局计数漂移。
  - **处置**：P6 已把全局快照断言从「完全相等」改为「逐项不超过基线」，仍能检出本用例新增的滞留资源；完全按「本测试自有资源」比对仍待后续改造。
