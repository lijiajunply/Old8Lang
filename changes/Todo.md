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

- [ ] 已跟踪的 IDE 自动生成会话文件（如 `tests/TestFiles/Integration/Projects/PackageIntegrationTest/.old8ide/session.json`，含机器绝对路径与运行状态）随测试运行可能改写工作树；待评审是否从仓库移除夹具并将写入位置隔离到临时目录，不整体忽略 `.old8ide`，也不顺手清理其他条目。来源：R2 复核。

## 手写代码精简 P3d-h 闸门发现（2026-12-13）

- [ ] `Old8Lang.Tests.VirtualMachine.Concurrency.VMConcurrencyAtomicIntTests.AtomicInt_ConcurrentAddOperations_ExecutesCorrectly` 在七项目默认档并行负载下偶发失败：用例固定 `Sleep(500)` 等待 4 个 VM 线程各完成 50 次 `AtomicIntAdd`，负载高时可能读到的累计值不足 400。2026-12-13 P3d-h 批次闸门首轮出现 1 次；同代码隔离运行 3/3 通过、整个 Backends 项目 Release 全量运行通过。该用例无 `Performance`/`PerformanceSmoke` 标记且断言按精确值 400 校验，不能靠放宽断言收口；待评估改为有界轮询或按并发用例分档。与手写代码精简改动无关（本批未触碰 spawn/AtomicInt）。

## DSL 插件 change 门禁发现（2026-12-13）

- [ ] `Old8Lang.Tests.Libraries.Net.HttpWebClientTests` 三条用例依赖公网 `jsonplaceholder.typicode.com`，无环境分档标记；2026-12-13 默认档门禁第二轮（runId `20261213T162924Z-829ef2cb`）因 5 秒 HttpClient 超时失败 3 条（同日首轮通过）。与本任务无关（本 change 未改网络库），按硬规则 6 记录；待评估将它们归入 `EnvironmentRequired` 档或改用本地回环服务。2026-12-19 IDE change 第 25 轮默认门禁再次见 `HttpClient_ShouldHandleDefaultHeaders` 失败（Libraries 169/170）；该用例单跑 1/1 与 Libraries 全量重跑 170/170 均通过。2026-12-19 IDE change 第 82 轮默认门禁再次见 `HttpWebClientTests.HttpClient_ShouldHandleDefaultHeaders` 失败（Libraries 169/170；其余六项目全过、Integration 535/535）；该用例单跑 1/1 通过（1 s），本待办保持未关闭。2026-12-19 IDE change 第 87 轮默认门禁再次见同一 `HttpClient_ShouldHandleDefaultHeaders` 失败（Libraries 169/170；其余六项目全过、Integration 535/535）；该用例单跑 1/1 通过（956 ms），本待办保持未关闭。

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

## 异常增强 S2 业务异常验证发现（2026-12-16）

- [ ] **解释器：选择性导入两个模块的同名业务异常类报重复定义，未导入原类名仍可捕获**
  - **来源**：`changes/2026-12-16-异常语法与API增强` S2 C06 与 2026-12-17 逐模式复测（`/tmp/o8_modprobe/{alias,selective,origleak}.old8`）。
  - **现象**：模块别名 `import "./mod_a.old8" as a` 下两个模块各自声明 `SameError : RuntimeError` 时，解释器/IL/VM 均输出 `ea:A:CODE_A`、`eb:B:CODE_B`、`hitA:A`、`missA`、`hitB:B`、`missB`；但选择性别名导入 `import { SameError as EA }` / `import { SameError as EB }` 时，解释器在加载第二模块报 `DUPLICATE_NAME_ERROR 类 'SameError' 已被定义`，IL/VM 输出 `ea:A`、`eb:B`、`hit-EA`、`hit-EB`；选择性导入 `import { BaseBiz as B }` 后，`catch (BaseBiz original)` 在解释器仍命中（输出 `business-original:WRONG`），IL/VM 落到 `Exception` 兜底（`business-original:FALLBACK`）。均为解释器既有模块导入隔离缺口，本轮未改。
  - **待办**：统一解释器选择性导入别名与原类名可见性规则，与 IL/VM 对齐并补三模式回归。证据见 `changes/2026-12-16-异常语法与API增强/test.md §20.3`。

- [ ] **选择性别名导入后未导入的原类名在 catch 中可见性三模式不一致（普通类）**
  - **来源**：S2 C06 对照探针（普通类 `import { Plain as P }` 后 `catch (Plain c)`）与 2026-12-17 复测 `/tmp/o8_modprobe/plain_orig.old8`。
  - **现象**：普通类场景解释器/VM 命中原类名（输出 `plain-original:HIT`），IL 落到 `Exception` 兜底（`plain-original:FALLBACK`）；普通类别名 `catch (P alias)` 当前三模式均落兜底。差异先于业务异常存在，属于模块导出名/别名可见性解析不一致。
  - **待办**：统一三模式 aliases/模块导出名的可见名规则并补回归；在决定前保持旧解析路径，不静默改为单一模式行为。

## 异常增强 S4 捕获与筛选验证发现（2026-12-16）

- [ ] **IL：嵌套块内创建的闭包按快照捕获外层局部，后续写入不可见**
  - **来源**：`changes/2026-12-16-异常语法与API增强` S4 U04 探针（`catch` 处理体内闭包读取捕获绑定）与对照探针 `/tmp/il_closure_nested_probe.old8`（普通 `if`/`for` 块，无 try/catch）。
  - **现象**：解释器/VM 的嵌套块闭包与外层变量共享写入（输出 `after`、`1`、`2`）；IL 在 `BlockDepth > 1` 时按创建时值快照（输出 `before`、`0`、`1`）。`FuncLangValueIlCompilerExtensions.PrepareSharedCaptureCells` 只为函数顶层直线代码提升共享单元。该差异先于异常增强存在，S4 未扩大 IL 闭包改造，测试只断言闭包读取捕获绑定（三模式一致）。
  - **待办**：统一 IL 嵌套块闭包写回语义或明确文档化差异，补普通块与 catch 块回归。

## 异常增强 S5 成功分支与清理验证发现（2026-12-16）

- [ ] **VM：优化器把条件分支折叠到 try 末尾的 Jump 目标，跳过 finally 展开**
  - **来源**：`changes/2026-12-16-异常语法与API增强` S5 清理回归探针 `/tmp/s5-vm-baseline.old8`（`while` 内 `try { if i == 2 { break } continue } finally { PrintLine("fin:" + i) }`，无 else/catch）。
  - **现象**：解释器与 IL 输出 `fin:1`、`fin:2`、`done`、`f-fin`、`r:4`；VM 输出缺 `fin:1`（`continue` 那一轮的 finally 未执行）。`BytecodeOptimizer` 的跳转链折叠把 try 体内条件分支的假分支目标从 `continue` 的 `Jump` 直接改写到循环起点，绕过 `Jump` 指令的 finally 展开；VM 的条件分支指令本身不派发 finally。该缺陷先于 S5 存在，S5 未改优化器；跨模式用例 `TryElseS5CrossModeTests.ReturnBreakContinueSkipElseAndCleanOnce_AllModes` 因此把 `continue` 放进 `if` 体内以避开折叠形态。
  - **待办**：折叠时保留受保护区间的 finally 展开语义（或禁止把分支目标折叠进/出带 finally 的区间），补 `continue`/`break` 位于 try 体末尾的条件分支回归。

- [ ] **解释器：`async for` 多变量遍历嵌套列表时第二变量未定义**
  - **来源**：`changes/2026-12-16-异常语法与API增强` 第二轮复测（独立探针 `/tmp/probe_asyncfor_todo.old8`：`async func main() { async for key, value in [[1, "a"], [2, "b"]] { PrintLine(key.ToStr() + ":" + value) } } await main()`）。
  - **现象**：`-f` 报 `NAME_ERROR 名称 'value' 未定义`（位置 3:39），`-il`/`-vm` 正常输出 `1:a`、`2:b`；改为元组列表 `[(1,"a"),(2,"b")]` 时三模式均通过。与 try/else、异常增强无关，属既有异步 for 多变量解构差异，本轮未改。
  - **待办**：统一解释器 async-for 多目标解构与 IL/VM，补嵌套列表与元组三模式回归。

## 异常增强 S9 复核发现（2026-12-16）

- [ ] **IL：把 `Task.WaitAll` 结果赋给变量时报 IL001**
  - **来源**：`changes/2026-12-16-异常语法与API增强` S9 复核探针 `/tmp/o8_s9_review/f_empty.old8`（`wa <- Task.WaitAll([])`）、`f_one.old8`、`e_assign.old8`。
  - **现象**：`-il` 稳定报 `[IL001] 无效的IL代码: Common Language Runtime detected an invalid program`（上下文：CLR 在创建委托时检测到无效 IL），空任务列表也复现；`-f`/`-vm` 退出码 0，变量为空值。语句形式 `Task.WaitAll([...])` 三模式正常。
  - **判断**：`WaitAll` 的 IL 生成、`WaitAll => void` 类型推断与 `EmitDefaultSetValueToIl` 赋值路径相对 HEAD 均无差异（`git diff` 对应文件无相关命中），属既有缺口；现有用例均按语句形式调用，未覆盖赋值写法。待查“void 静态调用结果赋值”的通用处理，不改变 WaitAll 语义。
- [ ] **`Task.WhenAny` 返回列表首项而非最快完成项**
  - **来源**：同上复核 `/tmp/o8_s9_review/review_ok.old8`；`[slow(50ms), one(0ms)]` 返回 2，`[one, slow]` 返回 1，三模式一致。
  - **现象**：实现等价于等待并返回第一个实参；`Docs/API_REFERENCE.md` 只列方法名，未承诺“先完成者”。属既有语义限制，待单独定契约后再改，不并入异常增强。

## 异常增强 S9 WhenAll 切换后观察（2026-12-16）

- [x] **取消组合的派生任务在 `await` 时不保留组合取消语义**（2026-12-16 已修复）
  - **来源**：`changes/2026-12-16-异常语法与API增强` S9 切换探针 `/tmp/o8_s9_review/whenall_callbacks.old8`。
  - **现象**：对纯取消的 `Task.WhenAll` 结果再接 `Finally(...)`（或类似派生任务）后 `await`，解释模式得到原始 `Task was canceled.`，VM 得到 `CustomError`，未映射为 `OperationCancelledError`；直接 `await` 该组合则三模式一致。原因是 `IsWhenAllComposition` 标记只在组合任务本身，派生任务未继承，取消映射未触发。
  - **处理**：`TaskWhenAllCollector.MarkDerivedWhenAllComposition` 为 `Then`/`ContinueWith`/`Finally` 派生任务继承组合标记；三模式回归 `TaskWhenAll_CallbackChains_SuccessAndCanceledStates_PerMode` 断言派生任务取消映射为 `OperationCancelledError` 且回调不执行。

## 门禁稳定性观察（2026-12-16）

- [ ] **`CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero` 在完整默认门禁中间歇失败**
  - **来源**：`changes/2026-12-16-异常语法与API增强` S9/S10 门禁复跑（run `20261216T132602Z-31b10b6d`、`20261216T133452Z-cf401225`）。
  - **现象**：`retain-closures` 正常小规模运行返回 1，断言 `Assert.Equal(0, retainExit)` 失败；同一测试单跑通过，Integration 项目整跑 459/459 通过，完整门禁也出现过全绿（run `20261216T132959Z-d842ac84`）。失败指向 `tests/Old8Lang.Tests.Integration/Benchmarks/CompileChurnAcceptanceTests.cs:305`，与异常/任务改动无调用关系（`CompileChurnRunner` 未被本方案修改）。
  - **2026-12-19 第 70 轮再次观测**：默认门禁唯一失败仍为此项（`/tmp/old8-default-gate-70.log`，Integration 534/535）；单跑该用例通过（248 ms），Integration 全项目重跑仍 534/535，失败断言同为 `Assert.Equal(0, retainExit)` 所在第 305 行，其余测试通过。与本次 RANK-03 补全期望类型改动无直接调用关系；按上述待办继续排查，未跳过或删断言。
  - **2026-12-19 第 72 轮复跑**：默认门禁 exit 0，Integration 535/535 全通过（`/tmp/old8-default-gate-72.log`）；同一测试未再复现，根因仍未定位，本待办保持未关闭。
  - **2026-12-19 第 80 轮再次观测**：默认门禁唯一失败仍为此项（`/tmp/old8-default-gate-80.log`，Integration 534/535，其余 6 项目全过）；单独复跑该用例仍 1/1 通过（233 ms）。与本次导入/标准库别名补全改动无调用关系；根因未定位，不跳过或删断言，本待办保持未关闭。
  - **待办**：排查该验收在整项目并行/连续门禁下的 GC 与可收集程序集计数稳定性（隔离集合或放宽对进程级 GC 的依赖），不要通过跳过或删断言处理。

## 第二阶段验证发现（2026-12-17）

- [ ] **Parser 复合赋值临时名使用进程级计数器**：`StatementParser.CompoundAssignment.cs` 的 `<>__o8_compound_N` 编号跨解析调用递增，导致固定 Parser AST golden 依赖测试执行顺序；当前未改产品计数器，仅在第二阶段 Parser 正例语料中避免复合赋值（语义由 Backends 三模式测试覆盖），待评估解析器内部计数器按文档/解析上下文隔离或 golden 规范化。
- [ ] **LSP 进程端到端用例在默认门禁中偶发收到旧诊断**：`Old8Lang.Tests.LanguageServer.Protocol.LspClientServerProcessEndToEndTests.RealLanguageServerProcess_HandlesFullClientLifecycleOverStdio` 在 run `20261217T141142Z-ceb18268` 的连续 `didChange` 后 `Assert.Empty(diagnostics)` 收到 5 条诊断失败；隔离复跑通过，随后完整默认门禁 run `20261217T141539Z-5eeb6d21` LanguageServer 723/723 通过。未改该用例或服务代码，疑似防抖发布与测试等待存在时序竞争，待单独定位，不能靠放宽断言或重试掩盖。


## 最终验收对账发现（2026-12-18）

- [ ] **测试跳过清单仍引用迁移前类名**：`tests/Catalog/known-defects.json` 的 skippedEntries 仍登记 `Compiler.Basic.ErrorHandlingTests` 两项与已去重的 `Compiler.EdgeCases.UnexpectedInputsTests.StackOverflow_CompilesAndExecutesCorrectly`，实际保留的两项位于 `Compiler.Error.Compilation.ErrorHandlingRetainedTests`。`reconcile_results.py --run-dir tests/artifacts/20261217T163758Z-1aa49e57` 退出 2，报告两项未声明跳过及三项声明未出现；默认七项目门禁本身退出 0，6979 通过、2 跳过、0 失败。已核对上述清单、测试源及对账脚本与 HEAD 151461bf 无差异，属于既有目录迁移台账问题，本次未修改跳过策略或测试实现。

## 文档示例编写中发现（2026-12-18）

- [ ] **数字字面量下划线分隔符与语法文档不符**：`Docs/Old8Lang_Grammar.md §2.5.1` 宣称支持 `999_999_999`，实际 `-f` 解析报 `SYNTAX_ERROR`（将 `_999_999` 识别为独立表达式）。示例中暂写为无分隔符数字并加注，待确认是恢复词法支持还是修订文档。
- [ ] **惰性序列 `ToDictionary` / `ToLookup` 选择器参数与 API 文档不符**：`Docs/API_REFERENCE.md §2.7` 写 `ToDictionary(keySelector, valueSelector?)` 的 `valueSelector` 可选，`LazySequenceCatalog` 中两项均为 `MinParameterCount=2, MaxParameterCount=2`，单参调用在解释器下失败；示例按双选择器调用。
- [ ] **`Exec` 全局函数文档描述与实现不符**：`Docs/API_REFERENCE.md §2.6` 写 `Exec(code)` 为「执行系统命令」，实现 `ExecFunction` 实际把字符串作为 Old8Lang 代码动态解析并执行（`Compiler` 为静态编译字符串入口）；示例按实现行为展示。
- [ ] **赋值目标为标识符的解构后紧跟以 `(` 开头的语句时解析器误判**：连续写 `(a, b) <- payload` 后下一行以 `(` 开始（如另一条元组解构）会被当作续接表达式并报 `SYNTAX_ERROR`（值为 `<-`，如 `无法识别的主表达式类型 'Assignment'`）；中间插入普通语句可规避。文档示例中已通过调整顺序规避，待查语句换行/ASI 判断。

## 第三阶段验证中发现（2026-12-18）

- [ ] **枚举未声明数值在 IL 与解释/VM 间行为不一致（既有问题，未在第三阶段修改）**：`func Label(c: Color) -> string` 传入原始整数 `99` 时，解释模式与 VM 运行时报类型错误，IL 因既有隐式 int↔enum 转换而接受；`99 as Color` 在解释/VM 得到 null，IL 报空引用；`Color(99)` 三方报错信息不同。静态分析按开放域处理枚举并要求兜底分支（`DomainClosed=false`），未断言具体未声明数值的运行结果。待产品决定枚举是否封闭/校验数值成员及各模式统一策略，本轮保持既有行为并记录，不自行修改运行时或编码不一致语义。

## IDE 编辑器开发体验优化验证中发现（2026-12-19）

- [ ] **`PythonExternCli_ExitsAfterExecution` 在本机性能档中因 Python ABI 不匹配失败**：`python3 tests/Tools/run_tests.py --profile performance --gate strict` 其余 222 项通过（Parser 4/4、Conformance 9/9、Runtime 34/34、Backends 164/165、Libraries 5/5、LanguageServer 4/4、Integration 2/2；总计 223，失败 1），唯一失败为 `Old8Lang.Tests.Compiler.Modules.Extern.PythonProcessExitTests.PythonExternCli_ExitsAfterExecution`；单跑同一用例同样失败，直接运行 `Old8Lang.App.dll -f tests/TestFiles/Backends/Interpreter/test_python_simple.old8` 报 `Python ABI v3.9.6 is not supported: Searching for Python.Runtime.TypeOffset39, found TypeOffset,TypeOffset311,...`。属本机 Python 运行时/环境与 Python.NET ABI 既有问题，与本次 IDE 改动无关，未跳过或修改断言。

## VM 执行提速验证中发现（2026-12-20）

- [ ] **VM Nightly 的 `VMXN_Concurrency_Semaphore_Contention` 基准脚本与新 API 不一致**：`changes/2026-12-16-VM执行提速评估/plan.md` 要求运行 `dotnet run --project Old8Lang.Benchmarks -c Release -- --vm-report-nightly`；本轮 16 个可执行基准中 15 个产生有效结果，唯一失败项 `Old8Lang.Benchmarks.Benchmarks.VM.Suites.VMNightlyPerformanceBenchmarks.ConcurrencySemaphoreContention` 在 `ConcurrencySemaphoreContentionCode` 中调用 `SemaphoreCreate(4)`，而当前运行时全局函数要求至少 2 个参数，执行报 `SemaphoreCreate 函数需要至少 2 个参数，但只提供了 1 个`，BenchmarkDotNet 输出 Adjacent NA（`Reports/VM_Nightly_Performance_Report_20261220_014524.json/.md`），夜跑门禁因此返回 1。属基准脚本未跟随 `SemaphoreCreate(maxCount, initialCount)` API 更新的既有问题，与本次 VM 优化无关；未擅自修改基准或放宽门禁，待单独更新基准脚本并复跑 Nightly。
