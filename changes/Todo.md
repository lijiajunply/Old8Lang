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
  - 复检（2026-12-13 批次 49，G17 预算）：按原形态（async 函数内条件分支 `await Task.Delay(0/1/10)`，顶层 await）每形态在 `-il` 独立进程各跑 30 次，共 90 次，全部输出 `cond[fast]/cond[slow]`，空串/异常 0；`-f`/`-vm` 各 3 次全过。仍未复现，保持未勾选，证据见治理方案 `test.md §8.83`。
  - 复检（2026-12-13 批次 50）：探针 `/tmp/b50-main/await_cond.old8`（async 条件分支内 `await Task.Delay(0/10)`）在批量 49 代码基线上 `-il` 连跑 30 次全部 `cond[fast]/cond[slow]`，`-f`/`-vm` 各 1 次一致；累计批次 49/50 共 120 次 IL 运行无空串。仍未复现，保持未勾选，证据见 `test.md §8.84`。

- [ ] **IL 异步函数中「保存局部副本后 await，期间全局类实例被重绑定」触发 MoveNext NRE（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的对照探针；**不含 `??`/`?.` 同样复现**：`recv <- target; tmp <- await swap("!"); return recv.greet(tmp)`，其中 `swap` 在 await 内把全局 `target <- null`。
  - **现象**：IL 运行期在 `MoveNext` 抛 `NullReferenceException`（`Old8Exception: Object reference not set to an instance of an object.`），解释器与 VM 正常返回 `user!`。仅在全局为类实例、await 期间被重绑定、且 await 前保存了局部副本时出现；快照回归已改用 `target?.greet(await wipeTarget(...))` 形式避开该组合。
  - **影响**：IL 模式 async 中「局部持有类实例 + await 改写同名全局」不可用，属状态机字段提升/类型推断边界。
  - **待办**：复查提升字段的类型与赋值路径（是否被推断为具体类并在重绑定后保存了失效引用），补最小回归。
  - **复检（2026-12-07，G3/T04）**：G3 状态机捕获改造后重跑 `artifacts/p0/t04_async_local_snapshot.old8`，三模式仍输出 `user!` 与 `global target: null`，原 NRE **未复现**；按「未复现保留条目」规则不标已修，后续入口为该 probe。详见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §9。
  - **复检（2026-12-13 批次 48）**：按本条形状重建探针 `/tmp/b48p/c/c1.old8`，`-f`/`-il`/`-vm` 均 `user! / global target: true`（探针在 await 后回读目标而非打印 null），`-il` 独立进程连跑 20 次全过，**仍未复现**；保持未勾选，证据见治理方案 `test.md §8.82`。
  - **复检（2026-12-13 批次 50）**：B2 代理按原形态重建探针（全局 `target` 实例、`swap` 内 await 后 `target <- null`），基线与修复后构建各 `-il` 连跑 20 次，均 0 非零退出、0 NRE、20/20 输出 `user! / global target: true`，**仍未复现**；保持未勾选，证据见 `test.md §8.84`。

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [ ] **IL 在同步 lambda 中 await 时整个调用被静默跳过（T09 验证时发现）**
  - **来源**：G7/T09 验证「异步体内调用含 await 的 lambda」时发现。
  - **现象**：解释器/VM 输出 `sync:1 / final:2:2`；IL 编译成功、退出码 0，但没有任何输出，lambda 内的 await 调用点被跳过。IL 路径本次未改动，属于既有缺口。
  - **待办**：单独复现 IL 对 lambda 内 await 的编译/执行路径，确认状态机边界后再修。
  - **复检（2026-12-08，R01）**：探针 `changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/r01_sync_lambda_await.old8` 三模式均 `sync:1 / final:2:2 / done`，`-il`/`-vm` 各重复 3 次稳定，**未复现**；按规则保持未勾选，后续入口为该探针。
  - **复检（2026-12-13 批次 48）**：按语法重建探针 `/tmp/b48p/d/d1.old8`，`-f`/`-il`/`-vm` 均 `sync:1 / final:2:2 / done`，`-il` 独立进程连跑 20 次全过，**仍未复现**；保持未勾选，证据见治理方案 `test.md §8.82`。
  - **复检（2026-12-13 批次 50）**：B2 代理重跑同形探针，基线与修复后构建各 `-il` 连跑 20 次，20/20 均为 `sync:1 / final:2:2 / done`，无静默跳过、无非零退出，**仍未复现**；保持未勾选，证据见 `test.md §8.84`。

## R3 场景覆盖扩展中发现的问题（2026-12-08）

- [ ] **IL 异步生成器在 xUnit 同进程连续编译时偶发提前结束**
  - **来源**：批次 20 验证同步生成器恢复迭代时发现（按硬规则 6 记录）。
  - **现象**：`async func outer()` 内 `async for v in produce()` 且循环体 `yield` 的形态，在同进程先编译并运行另一段 IL 程序后再运行该程序，`-il` 约 1/3 概率只消费首个值（`total=10`）；单独运行该测试、或 CLI 连续 20 次运行同一 `.old8`，均 20/20 正常。
  - **待办**：排查 `IlAsyncGeneratorStream`/`IlSyncGenerator` 在同进程多次编译运行时的状态串扰（重点 `IlAsyncYieldEmitter` 的 `_hasYielded`/`_resumeTcs` 与线程池可续体），确认是否影响生产场景。
  - 复检（2026-12-13 批次 49）：按原形态新增 `AsyncGeneratorSameProcessProbeTests`（`[Collection("Sequential")]`，单测内先编译执行简单 IL，再编译执行 `async for`+`yield` 管线并断言消费数=10），完整测试进程重复运行 10 次全部通过，合计 200 组、400 次 IL 编译，无 `total≠10`。未复现，保留测试作为回归守卫；保持未勾选，证据见治理方案 `test.md §8.83`。
  - 复检（2026-12-13 批次 50）：在批次 49 代码基线（含 V1 mixin 修复）上，把该测试作为独立测试进程连续运行 10 次，10/10 通过，再合计 200 组、400 次 IL 编译无 `total≠10`。累计批次 49/50 共 20 个进程、400 组/800 次编译均通过，仍未复现；保持未勾选，证据见 `test.md §8.84`。

## 批次 52 探针顺带发现（2026-12-13）

- [x] **IL：类方法体内调用 `别名.成员()` 无法解析别名或跨动态模块引用**
  - **完成（2026-12-15 I3）**：类作用域、方法局部及泛型特化方法传播模块别名/导出；类方法内的动态导出经同签名委托间接调用，并保留形参/局部遮蔽优先。回归 `ClassMethodModuleAliasCrossModeTests` 6 例与 Conformance FILE-IMPORT-005/006 通过，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-2-i3`。
  - **来源**：批次 52 修入口函数先于别名导入时补测的类方法探针 `/tmp/b52probe/clsbefore.old8`（类声明在别名导入前）与 `/tmp/b52probe/cls_after.old8`（类声明在导入后）。
  - **现象**：`-f`/`-vm` 输出 `42`；`-il` 两种声明顺序均编译期报 `变量 'm' 未声明`。把别名表补进类作用域（`classLocal`）与类方法局部作用域（`methodLocal`）后，错误变为 CLR `Unable to import a global method or field from a different module`——类方法体生成在类的动态模块里，别名成员调用跨动态模块引用被 CLR 拒绝。
  - **待办**：类方法体里的别名成员调用改为经委托表/`Globals` 间接调用以避开跨模块 MemberRef，或统一类方法的动态模块归属；与模块函数体内的别名调用（批次 51 已修）对照定位。
  - **注**：两处试探性改动已回退，未进入批次 52 提交。按硬规则 6 记录。

- [x] **IL：入口函数读取改名选择性导入的别名 `{ base as b }` 报「变量未声明」**
  - **完成（2026-12-15 I1）**：`GlobalVariableAnalysis` 按入口本地名（含改名 alias）为函数引用的选择性导入预留入口槽位，`RegisterVariableAlias` 在入口作用域写入该槽；函数在导入前后声明均输出 41。回归 `SelectiveImportEntryBindingCrossModeTests` 与 Conformance FILE-IMPORT-002/003 通过，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-2-i1i2`。
  - **来源**：批次 52 选择性导入收口后的自测探针 `/tmp/b52sel/fn_renamed.old8`（函数在导入前）与 `fn_renamed_after.old8`（函数在导入后）：`func f() -> int { return b }` + `import { base as b } from "./mod.old8"`。
  - **现象**：`-f`/`-vm` 输出 `41`；`-il` 两种声明顺序均编译期报 `变量 'b' 未声明`。改名绑定只落在导入方的顶层局部副本，入口函数体按全局槽位解析裸名，看不到该副本；未改名的选择性导入因槽位传播碰巧可读。
  - **待办**：入口作用域为改名选择性绑定建立可被函数体共享的存储（全局槽位或捕获单元），并保证顶层读写与函数读取同一份；与普通导入的提升/重赋值语义（批次 50）对齐后再补跨模式回归。按硬规则 6 记录。

- [x] **IL：选择性导入的变量被入口重赋值后，读取该变量的入口函数报运行期 `NAME_ERROR`**
  - **完成（2026-12-15 I2）**：入口顶层赋值与入口函数读取共用入口全局槽位，模块内联仍沿用隔离槽；探针输出 `41/7/42`。回归 `SelectiveImportEntryBindingCrossModeTests` 与 Conformance FILE-IMPORT-004 通过，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-2-i1i2`。
  - **来源**：批次 52 自测探针 `/tmp/b52sel/sel_listed_reassign.old8`：`import { base }` + `func f() { return base }` + `base <- 7`。
  - **现象**：`-f`/`-vm` 输出 `41/7/42`（入口函数读入口绑定，模块函数读模块存储）；`-il` 运行期报 `名称 'base' 未定义`。入口函数按模块导入槽位解析 `base`，而顶层重赋值落在入口自己的绑定，二者不一致。
  - **待办**：选择性导入的入口绑定与函数体读取统一到同一存储，重赋值后函数读到新值；参考普通导入在 `GlobalVariableAnalysis` 下的槽位提升路径。按硬规则 6 记录。

## 模块别名类方法验证发现（2026-12-15）

- [ ] **IL：顶层本地函数与别名导入模块导出函数同名时，本地函数定义被内联模块覆盖**
  - **来源**：I3 跨模式验证探针 `/tmp/o8_i3_probe/localfunc.old8`：`import "./mod_a.old8" as a`（`mod_a` 导出 `f()` 返回 `"A"`）+ 顶层 `func f() -> string { return "LOCAL" }` + 类方法 `a.f()` + `PrintLine(f())`。
  - **现象**：`-f`/`-vm` 输出 `A` 与 `LOCAL`；`-il` 输出 `A` 与 `A`（本地顶层函数 `f` 被模块内联后的同签名导出覆盖）。`a.f()` 在三模式均正确指向模块，问题仅在额外调用本地同名函数。
  - **待办**：核对 IL 模块内联时同名全局函数的覆盖/隔离规则，避免别名或普通导入覆盖导入方已有的顶层本地函数；与 I3 类方法别名调用无关，按硬规则 6 记录。

## V1 跨模块 super 验证发现（2026-12-15）

- [ ] **解释器：同时导入两个各自声明同名类的模块时报重复定义**
  - **来源**：V1 探针 `/tmp/o8_v1_probe3/main_diffchild.old8`、`main_aliasbase.old8` 与 `ImportedSuperCrossModeTests` 同名类场景。
  - **现象**：两个模块各声明同名 `Base`（以及各自派生类），主文件按别名导入时 `-vm` 输出 `A-child`/`C-child`、`one:one`/`two:two`，`-f` 报 `DUPLICATE_NAME_ERROR 类 'Base' 已被定义`；解释器把导入模块的类按裸类名并入同一全局表。
  - **待办**：导入类按模块隔离或按别名限定，避免同名类互相覆盖/重复定义；与 VM 的模块类元数据保留方案对齐并补跨模式回归。按硬规则 6 记录。

- [ ] **IL：两个模块同名基类同时导入时 `super.get()` 串用先加载模块常量**
  - **来源**：V1 探针 `/tmp/o8_v1_probe3/main_diffchild.old8`（`base1.old8`/`base2.old8` 各自 `Base` 返回 `one`/`two`，派生类 `ChildOne`/`ChildTwo` 调 `super.get()`）。
  - **现象**：`-vm` 正确输出 `one:one`/`two:two`；`-il` 输出 `one:one`/`one:two`（第二派生类父方法串到第一模块）。同一探针族中 `import { Base as BaseA } from "./base2.old8"` 在 `-il` 编译期报 `IMPORT_ERROR 模块 './base2.old8' 中未找到符号 'Base'`，`-vm` 正常。
  - **待办**：IL 导入类与别名导入类解析保留来源模块，禁止按裸类名合并全局类表；补同名基类与别名导入父类回归。按硬规则 6 记录。

- [ ] **IL：冒号继承导入父类编译期报未知类型**
  - **来源**：V1 Conformance 初建 `FILE-SUPER-002`（`import { Base } from "./lib/super_base.old8"` + `class Child : Base`）。
  - **现象**：`-f`/`-vm` 输出 `base-A:colon`；`-il` 编译期报 `TYPE_ERROR 类 'Child' 的冒号继承列表中包含未知类型 'Base'`（`ResolveInheritableSymbolForCompiler` 未解析导入类别名/模块导出）。若同类文件先出现一个 `extends Base` 类，`Base` 被登记后后续冒号继承碰巧通过。
  - **待办**：让 IL 冒号继承分类解析导入模块导出的类/接口/mixin 符号，消除解析顺序依赖；与既有 `extends` 导入父类路径对齐。按硬规则 6 记录。

- [ ] **解释器：导入模块内的相对导入按进程工作目录解析而非声明模块所在目录**
  - **来源**：V1 Conformance 初版资源 `lib/super_mid.old8`/`lib/super_child.old8` 内 `import { Base } from "./super_base.old8"`。
  - **现象**：`-f` 报 `IMPORT_ERROR 无法导入模块 './super_base.old8'`（尝试路径落在测试输出目录而非模块所在 `lib/` 目录）；同布局 `-il`/`-vm` 正常。将资源共享到入口同目录后三模式通过。
  - **待办**：解释器嵌套模块导入改为相对当前模块文件目录解析，并补 `lib/` 子目录嵌套导入跨模式回归。按硬规则 6 记录。

- [ ] **IL：跨模块父方法调用声明模块的局部函数报名称未定义**
  - **来源**：V1 探针 `/tmp/o8_v1_probe2/main_helper.old8` 与 `ImportedSuperCrossModeTests.ImportedParentMethod_CallsFunctionInOwnModule_Vm`。
  - **现象**：`base.old8` 定义顶层 `tagA()`，`Base.withHelper()` 返回 `tagA() + "-helper"`，主文件 `Child extends Base` 调 `super.withHelper()`；`-f`/`-vm` 输出 `A-helper:child`，`-il` 报 `NAME_ERROR 名称 'tagA' 未定义`。
  - **待办**：IL 跨模块父方法调用时按声明模块作用域解析其顶层函数（父类元数据记录来源模块），补跨模式回归。按硬规则 6 记录。

- [ ] **VM：导入模块的类方法读取模块顶层变量报名称未定义**
  - **来源**：V1 探针 `/tmp/o8_v1_probe2/main_import_child2.old8`（`base.old8` 顶层 `baseValue <- 43`，`Base` 方法返回 `baseValue`）。
  - **现象**：`-f`/`-il` 输出 `43`，`-vm` 运行期报 `NAME_ERROR 名称 'baseValue' 未定义`；模块类方法执行环境未携带声明模块的全局变量环境/闭包。属既有导入类方法无模块环境缺口，非 `super` 父链定位问题。
  - **待办**：VM 模块类方法执行时绑定声明模块的 `ModuleGlobals` 环境（或按模块全局槽位解析顶层变量/函数），与 I3 类方法别名解析一起核对模块上下文传播。按硬规则 6 记录。

## 解决方案迁移时发现的既有问题（2026-12-13）

- [ ] `Old8Lang.Tests.Runtime.Diagnostics.PerformanceEvolutionTests.StopProfiling_ShouldReturnMetricsWithAllocationTotals` 在七项目默认档并行执行时偶发 `TotalAllocatedBytes > 0` 断言失败：单独运行连续 3 次通过，同代码全量档首轮失败、重跑通过。疑似 `RecordMemoryUsage` 的采样窗口在并行负载下读到 0 增量；待定位采样时机，不能靠放宽断言收口。
- [x] 补登记 `tests/TestFiles/Backends/Compiler/LambdaReassignment.old8` 和 `tests/TestFiles/Integration/Projects/Environment/.old8ide/session.json`，当前 `python3 tests/Tools/check_layout.py` 报两项未登记。
  - **完成（2026-12-15 R2）**：两项均已登记且哈希与索引一致；布局检查实际唯一缺项 `Integration/Projects/PackageIntegrationTest/.old8ide/session.json` 已由基线提交登记，`python3 tests/Tools/check_layout.py` 通过，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-1-r2`。该会话文件属 IDE 自动生成物，已跟踪文件的移除与写入位置隔离另列待办。
- [x] 本地工作区 Release 构建时，IDE 项目已切换主题依赖，MainWindow.axaml.cs 仍引用 FluentAvalonia 和 FAAppWindow，报 CS0246。待 IDE 改动完成后复验。
  - **完成（2026-12-15 B1）**：IDE 项目与全解决方案 Release 构建均 0 警告、0 错误，旧基类引用已随主题迁移消除，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-0-b1`。
- [ ] 已跟踪的 IDE 自动生成会话文件（如 `tests/TestFiles/Integration/Projects/PackageIntegrationTest/.old8ide/session.json`，含机器绝对路径与运行状态）随测试运行可能改写工作树；待评审是否从仓库移除夹具并将写入位置隔离到临时目录，不整体忽略 `.old8ide`，也不顺手清理其他条目。来源：R2 复核。
- [x] VM 模式下跨模块导入类后在子类方法体内调用 `super.<method>()` 时运行期报 `CLASS_NOT_FOUND_ERROR`（导入模块的基类未合入运行期全局类表；新旧继承语法表现一致，待后续统一补齐）。
  - **完成（2026-12-15 V1）**：`CallSuperMethod`/`ResolveSuperDeclaringClass` 改为带文件沿父链查找并复用目标方法所属模块常量池/函数解析；导入类实例化保留精确类元数据，跨模块 mixin 布局与方法查找同步携带所属文件上下文。回归 `ImportedSuperCrossModeTests` 11 例与 Conformance FILE-SUPER-001/003/004 通过，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-3-v1`。

## 手写代码精简 P3d-h 闸门发现（2026-12-13）

- [ ] `Old8Lang.Tests.VirtualMachine.Concurrency.VMConcurrencyAtomicIntTests.AtomicInt_ConcurrentAddOperations_ExecutesCorrectly` 在七项目默认档并行负载下偶发失败：用例固定 `Sleep(500)` 等待 4 个 VM 线程各完成 50 次 `AtomicIntAdd`，负载高时可能读到的累计值不足 400。2026-12-13 P3d-h 批次闸门首轮出现 1 次；同代码隔离运行 3/3 通过、整个 Backends 项目 Release 全量运行通过。该用例无 `Performance`/`PerformanceSmoke` 标记且断言按精确值 400 校验，不能靠放宽断言收口；待评估改为有界轮询或按并发用例分档。与手写代码精简改动无关（本批未触碰 spawn/AtomicInt）。

## DSL 插件 change 门禁发现（2026-12-13）

- [ ] `Old8Lang.Tests.Libraries.Net.HttpWebClientTests` 三条用例依赖公网 `jsonplaceholder.typicode.com`，无环境分档标记；2026-12-13 默认档门禁第二轮（runId `20261213T162924Z-829ef2cb`）因 5 秒 HttpClient 超时失败 3 条（同日首轮通过）。与本任务无关（本 change 未改网络库），按硬规则 6 记录；待评估将它们归入 `EnvironmentRequired` 档或改用本地回环服务。

## Parser 性能评估发现（2026-12-14）

- [x] 在 670bab13 按 ParserCoreBenchmark 的 Tokenize → new LangParser(tokens, code).ParseProgram() 路径，TestData 下 small_script_500、medium_project_3000、large_script_5000 三份 .old8 均在「函数 1 的文档注释」处报无法识别的 DocComment。需核对语料与注释处理并恢复大文件成功解析基准。
  - **完成（2026-12-15 P1）**：修正注释过滤器换行时的行号/行首索引同步、顶层 `ParseProgram` 统一跳过交错分号与 DocComment、反查文档注释跳过空语句分号，并修正 TestData 中非法的括号 `for` 写法；三份原规模语料完整解析且首尾声明/文档注释归属核对通过，`ParserBenchmarkCorpusTests` 与 `DocCommentBoundaryTests` 覆盖，Parser 全量 1098/1098 通过，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-4-p1`。
- [x] `tests/Tools/refresh_resource_index.py` 以「targetPath 是否存在于上一版索引」判定 `reviewState`，重复运行会把已登记条目统一改成 `Migrated`（与是否真正审查无关），产生大量与内容无关的索引 diff；HEAD 中已有 15 个此类历史条目。2026-12-14 Parser 提速批次登记新资源时按最小 diff 手工保留既有字段规避；待评估让生成器保留既有条目的原 `reviewState`，仅在首次登记时写 `New`。
  - **完成（2026-12-15 R1）**：生成器按 `targetPath` 复用旧条目的 `oldPath`/`reviewState`，首次登记写 `New`，内容变化仅更新哈希/字节/末行字段；`test_refresh_resource_index.py` 4 项单元测试通过，真实仓库连续两次刷新字节一致，证据见 `changes/2026-12-14-Todo非偶发问题修复方案/test.md#阶段-1-r1`。

## WebAPI 三模式适配中发现的问题（2026-12-14）

- [ ] 解释器 `InterpreterVisitor.VisitNativeAnyLangValue` 使用 `Assembly.LoadFile` 加载模块 DLL，会把已加载的 `Old8Lang.Modules.Official` 等程序集再加载成不同 Assembly 实例，导致宿主侧按类型身份判断/转换（如 `is WebApiServer`、`As<T>()`）失效；本次 Backends 回归探针因此按 `FullName` 与反射访问内部路由。待改为默认加载上下文并按路径复用已加载程序集；本次未改动该既有加载机制。

## IDE 快捷键方案门禁发现（2026-12-14）

- [ ] `Old8Lang.Tests.Conformance.Api.ApiTestRunnerStaticClassConformanceTests.TestRunnerStaticContract_PassesThreeModes` 的 `API-STC-TR002-N1` 在七项目默认档并行执行（`run_tests.py --profile default --configuration Release --gate pr`）时偶发失败一次；隔离重跑该测试类 10/10 通过、紧接着第二轮全量档 Conformance 1035/1035 通过，脚本两轮退出码均为 0。与快捷键改动无关（未触碰 TestRunner/Conformance），按硬规则 6 记录；疑似并行控制台隔离相关，待续查。

## GUI 类库开发时发现的无关遗留（2026-12-15）

- [ ] `python3 tests/Tools/refresh_resource_index.py --check` 报既有测试资源索引中 4 个旧包 DLL 登记条目不存在：`PackageIntegrationTest/packages/OldLib/dll/Old8Lang.{NetLib,Lib}.dll` 与 `ThirdPartyLibTest/packages/OldLib/dll/Old8Lang.{NetLib,Lib}.dll`。与 GUI 类库变更无关，未顺手修改；待按实际产物状态核对后统一收口。

## agy 复审验证发现（2026-12-15）

- [ ] **VM：不同子目录模块均使用 `./base.old8` 时模块注册键串用先加载模块**
  - **来源**：agy 复审指出；探针 `/tmp/o8_registry_probe`：`sub1/mid1.old8` 与 `sub2/mid2.old8` 均 `import { Base } from "./base.old8"` 并分别继承本目录的 `Base`（`sub1/base.old8` 返回 `ONE`，`sub2/base.old8` 返回 `TWO`），主文件先导入 `ChildOne` 再导入 `ChildTwo`。
  - **现象**：`-vm` 输出 `ONE:one` 与 `ONE:two`（期望 `TWO:two`）；`ModuleRegistry` 以导入原文 `./base.old8` 为键，`LoadModule` 命中已加载模块后直接返回并沿用先加载模块的类元数据/全局。`-f` 探针则因嵌套模块相对导入按进程工作目录解析而报 `IMPORT_ERROR`（已有对应待办）。
  - **归属核验**：`git diff HEAD -- Old8Lang.VirtualMachine/Bytecode/ModuleSystem/{ModuleRegistry,ModuleLoader}.cs` 为空，`VirtualMachine.Helpers.ModuleAndObject.cs` 的 `LoadModule` 早退与传递性注册复制逻辑也未改动；冲突发生在模块装载/注册层，不是本轮按声明模块依赖解析父类/Mixin 引入，按硬规则 6 不扩大本轮修复。
  - **待办**：模块加载缓存/注册键改为解析后的规范路径（或 (声明目录, 模块名) 复合键），保留导出与别名语义；补不同子目录同名相对导入回归。

- [ ] **解释器：别名导入 mixin 冒号继承时调用 mixin 方法报方法未找到**
  - **来源**：VM 别名 mixin 修复探针 `/tmp/o8_alias_mixin`（`import { ModLogger as L } from "./ma.old8"` + `class Sub : L { func run() -> string { return this.tag() } }`）。
  - **现象**：`-il` 输出 `log`，`-vm` 修复后输出 `log`；`-f` 报 `METHOD_NOT_FOUND_ERROR 类 'Sub' 中未找到方法 'tag'`，解释器冒号继承列表未按导入别名解析/并入该 mixin 的方法。本轮仅按审核范围修复 VM 的 `CollectMixinsForLayout`，未顺手修改解释器。
  - **待办**：解释器冒号继承解析别名导入的 mixin 并纳入混入方法查找，与 VM/IL 对齐后补三模式回归。
