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

- [ ] **IL：类方法体内调用 `别名.成员()` 无法解析别名或跨动态模块引用**
  - **来源**：批次 52 修入口函数先于别名导入时补测的类方法探针 `/tmp/b52probe/clsbefore.old8`（类声明在别名导入前）与 `/tmp/b52probe/cls_after.old8`（类声明在导入后）。
  - **现象**：`-f`/`-vm` 输出 `42`；`-il` 两种声明顺序均编译期报 `变量 'm' 未声明`。把别名表补进类作用域（`classLocal`）与类方法局部作用域（`methodLocal`）后，错误变为 CLR `Unable to import a global method or field from a different module`——类方法体生成在类的动态模块里，别名成员调用跨动态模块引用被 CLR 拒绝。
  - **待办**：类方法体里的别名成员调用改为经委托表/`Globals` 间接调用以避开跨模块 MemberRef，或统一类方法的动态模块归属；与模块函数体内的别名调用（批次 51 已修）对照定位。
  - **注**：两处试探性改动已回退，未进入批次 52 提交。按硬规则 6 记录。

- [ ] **IL：入口函数读取改名选择性导入的别名 `{ base as b }` 报「变量未声明」**
  - **来源**：批次 52 选择性导入收口后的自测探针 `/tmp/b52sel/fn_renamed.old8`（函数在导入前）与 `fn_renamed_after.old8`（函数在导入后）：`func f() -> int { return b }` + `import { base as b } from "./mod.old8"`。
  - **现象**：`-f`/`-vm` 输出 `41`；`-il` 两种声明顺序均编译期报 `变量 'b' 未声明`。改名绑定只落在导入方的顶层局部副本，入口函数体按全局槽位解析裸名，看不到该副本；未改名的选择性导入因槽位传播碰巧可读。
  - **待办**：入口作用域为改名选择性绑定建立可被函数体共享的存储（全局槽位或捕获单元），并保证顶层读写与函数读取同一份；与普通导入的提升/重赋值语义（批次 50）对齐后再补跨模式回归。按硬规则 6 记录。

- [ ] **IL：选择性导入的变量被入口重赋值后，读取该变量的入口函数报运行期 `NAME_ERROR`**
  - **来源**：批次 52 自测探针 `/tmp/b52sel/sel_listed_reassign.old8`：`import { base }` + `func f() { return base }` + `base <- 7`。
  - **现象**：`-f`/`-vm` 输出 `41/7/42`（入口函数读入口绑定，模块函数读模块存储）；`-il` 运行期报 `名称 'base' 未定义`。入口函数按模块导入槽位解析 `base`，而顶层重赋值落在入口自己的绑定，二者不一致。
  - **待办**：选择性导入的入口绑定与函数体读取统一到同一存储，重赋值后函数读到新值；参考普通导入在 `GlobalVariableAnalysis` 下的槽位提升路径。按硬规则 6 记录。

## 解决方案迁移时发现的既有问题（2026-12-13）

- [ ] `Old8Lang.Tests.Runtime.Diagnostics.PerformanceEvolutionTests.StopProfiling_ShouldReturnMetricsWithAllocationTotals` 在七项目默认档并行执行时偶发 `TotalAllocatedBytes > 0` 断言失败：单独运行连续 3 次通过，同代码全量档首轮失败、重跑通过。疑似 `RecordMemoryUsage` 的采样窗口在并行负载下读到 0 增量；待定位采样时机，不能靠放宽断言收口。
- [ ] 补登记 `tests/TestFiles/Backends/Compiler/LambdaReassignment.old8` 和 `tests/TestFiles/Integration/Projects/Environment/.old8ide/session.json`，当前 `python3 tests/Tools/check_layout.py` 报两项未登记。
- [ ] 本地工作区 Release 构建时，IDE 项目已切换主题依赖，MainWindow.axaml.cs 仍引用 FluentAvalonia 和 FAAppWindow，报 CS0246。待 IDE 改动完成后复验。
- [ ] VM 模式下跨模块导入类后在子类方法体内调用 `super.<method>()` 时运行期报 `CLASS_NOT_FOUND_ERROR`（导入模块的基类未合入运行期全局类表；新旧继承语法表现一致，待后续统一补齐）。

## 手写代码精简 P3d-h 闸门发现（2026-12-13）

- [ ] `Old8Lang.Tests.VirtualMachine.Concurrency.VMConcurrencyAtomicIntTests.AtomicInt_ConcurrentAddOperations_ExecutesCorrectly` 在七项目默认档并行负载下偶发失败：用例固定 `Sleep(500)` 等待 4 个 VM 线程各完成 50 次 `AtomicIntAdd`，负载高时可能读到的累计值不足 400。2026-12-13 P3d-h 批次闸门首轮出现 1 次；同代码隔离运行 3/3 通过、整个 Backends 项目 Release 全量运行通过。该用例无 `Performance`/`PerformanceSmoke` 标记且断言按精确值 400 校验，不能靠放宽断言收口；待评估改为有界轮询或按并发用例分档。与手写代码精简改动无关（本批未触碰 spawn/AtomicInt）。

## DSL 插件 change 门禁发现（2026-12-13）

- [ ] `Old8Lang.Tests.Libraries.Net.HttpWebClientTests` 三条用例依赖公网 `jsonplaceholder.typicode.com`，无环境分档标记；2026-12-13 默认档门禁第二轮（runId `20261213T162924Z-829ef2cb`）因 5 秒 HttpClient 超时失败 3 条（同日首轮通过）。与本任务无关（本 change 未改网络库），按硬规则 6 记录；待评估将它们归入 `EnvironmentRequired` 档或改用本地回环服务。

## Parser 性能评估发现（2026-12-14）

- [ ] 在 670bab13 按 ParserCoreBenchmark 的 Tokenize → new LangParser(tokens, code).ParseProgram() 路径，TestData 下 small_script_500、medium_project_3000、large_script_5000 三份 .old8 均在「函数 1 的文档注释」处报无法识别的 DocComment。需核对语料与注释处理并恢复大文件成功解析基准。
- [ ] `tests/Tools/refresh_resource_index.py` 以「targetPath 是否存在于上一版索引」判定 `reviewState`，重复运行会把已登记条目统一改成 `Migrated`（与是否真正审查无关），产生大量与内容无关的索引 diff；HEAD 中已有 15 个此类历史条目。2026-12-14 Parser 提速批次登记新资源时按最小 diff 手工保留既有字段规避；待评估让生成器保留既有条目的原 `reviewState`，仅在首次登记时写 `New`。

## WebAPI 三模式适配中发现的问题（2026-12-14）

- [ ] 解释器 `InterpreterVisitor.VisitNativeAnyLangValue` 使用 `Assembly.LoadFile` 加载模块 DLL，会把已加载的 `Old8Lang.Modules.Official` 等程序集再加载成不同 Assembly 实例，导致宿主侧按类型身份判断/转换（如 `is WebApiServer`、`As<T>()`）失效；本次 Backends 回归探针因此按 `FullName` 与反射访问内部路由。待改为默认加载上下文并按路径复用已加载程序集；本次未改动该既有加载机制。

## IDE 快捷键方案门禁发现（2026-12-14）

- [ ] `Old8Lang.Tests.Conformance.Api.ApiTestRunnerStaticClassConformanceTests.TestRunnerStaticContract_PassesThreeModes` 的 `API-STC-TR002-N1` 在七项目默认档并行执行（`run_tests.py --profile default --configuration Release --gate pr`）时偶发失败一次；隔离重跑该测试类 10/10 通过、紧接着第二轮全量档 Conformance 1035/1035 通过，脚本两轮退出码均为 0。与快捷键改动无关（未触碰 TestRunner/Conformance），按硬规则 6 记录；疑似并行控制台隔离相关，待续查。

## GUI 类库开发时发现的无关遗留（2026-12-15）

- [ ] `python3 tests/Tools/refresh_resource_index.py --check` 报既有测试资源索引中 4 个旧包 DLL 登记条目不存在：`PackageIntegrationTest/packages/OldLib/dll/Old8Lang.{NetLib,Lib}.dll` 与 `ThirdPartyLibTest/packages/OldLib/dll/Old8Lang.{NetLib,Lib}.dll`。与 GUI 类库变更无关，未顺手修改；待按实际产物状态核对后统一收口。
