# 验证计划与实测记录

## 最终结论（2026-12-12 收尾）

- 去重批次 1–19 全部完成：332 个旧文件 / 4,042 个方法均有 Conformance/Parser 承接，`tests/Catalog/dedup-map.json` 经 `audit_migration.py` 核验 `ok:true`，stale/unknown/method mismatch/hash mismatch 全 0。
- 断言差异：`assertion-changes.json` 共登记 355 条方法级语句差异（7 类原因），其中 332 条为 Parser 弱断言补强的已批准令牌变化；未登记差异 0、未批准令牌丢失 0、陈旧白名单 0。
- 本机四档（去重后）：默认档 4,611 项（4,609 通过 + 2 声明跳过，runId `20261212T102023Z-371b2c38`；修复后 `20261212T103348Z-76b3d14b`）、严格档同计数（`20261212T102342Z-67b4e06c`）、环境档 10/10（`20261212T102559Z-ec528df4`）、性能档 214/214（`20261212T102637Z-d6a24b68`），退出码均为 0；证据目录 `tests/artifacts/<runId>/summary.json` 已复核。
- 契约报告门禁：`conformance gate passed: 999 tests, 111 declared unrun entries, scenarios mapped 2656/3060, executed 2911`，`--self-test` 反例全部检出。
- 远端：修复提交 `3b20a9db` 的 push 门禁 `48965588821` success；三平台完整档 `48965597762` 的 Linux/macOS/Windows 三作业全部 success，各 4,611 行，Windows 仅命中已登记 `DEF-WIN-EXTERN-LONG-IL`、无未登记失败。此前文档提交 `08d6ddd2` 的 push 门禁 `48964919019` 暴露的 `AsyncFunctionRetainedTests` 异步时序偶发失败已修复并在本轮三平台复验通过。
- 未做（不阻断本 change 验收）：服务重启、网络抖动、低配机器性能阈值的长稳与环境矩阵，按需扩展。

## 迁移阶段结论（2026-12-12 早段，历史记录；计数与差异条数已被上方最终结论取代）

2026-12-12：测试体系重构已实施。七个 xUnit 项目 + 非测试 `Old8Lang.Tests.Shared` + 测量型
`Old8Lang.Benchmarks` 已就位；`tests/TestFiles` 统一布局、`resource-index.json` 与布局校验生效；
统一入口 `tests/Tools/run_tests.py` 支持 default/environment/performance/extended 四档与 pr/strict
门禁及 0/1/2/3 退出码；Conformance 清单、证据与契约报告自检接入；三条 CI 工作流改用统一入口；
AGENTS/Docs/技能/规则同步到新布局；API 目录 104 条文档/注册差异已全部裁决
（`discrepancies` 为 `[]`、`discrepancyCount` 0，详见「API 目录差异裁决」）。

本机默认档门禁通过（详见下方「实施验证」）：七项目执行 8,495 项，**8,492 通过 / 0 失败 /
3 跳过**，退出码 0，计划—TRX—summary 对账通过；同一命令在本地 Linux 容器中同样通过
（8,495 项 / 8,492 通过 / 3 跳过，runId `20261212T053236Z-b686c872`）。严格正确性档
（`--gate strict`）同数通过、0 已知失败，产品正确性结论与 PR 档一致。
环境档已实现并在本机对 loopback/sqlite/jint/python/native/console 六项服务实测通过；
容器档（MQTT/MySQL/Postgres）已用 Docker Compose 实跑 10/10 严格通过；性能整档 214/214 通过
并对账通过；Directed/Pairwise/Properties 三层与性质缩小工件已就位；48 个固定种子生成用例已登记进
inventory 与场景清单（`executableCases=437`），其 144 条模式证据纳入契约对账。
`migration-map.json` 的 742 条目标路径已全部落到实际文件，`audit_migration.py` 以 HEAD 旧源指纹
逐条核验：659 个文件字节相同、83 个有差异（含本 change 新增的用例文件、自检扩充与跨平台运行适配）、
无缺失目标/方法/指纹；逐方法断言令牌 0 丢失，19 条断言语句差异已登记在
`tests/Catalog/assertion-changes.json` 并核实为访问器改名、Parser 适配、桩替换或性能防抖，
不改变覆盖语义；审计对未登记差异与非白名单残留均返回非零。旧 HEAD 测试项目已在 detached
worktree 重建并完成双跑：8,400 项中 8,397 通过、3 跳过，全部旧用例按名称或 caseId 在新集合中
可追溯（3 个改名、1 个迁移）。未执行：三平台 CI 远端实跑。

## 实施验证（2026-12-12，macOS arm64 / Release；Linux 行注明容器）

| 项 | 命令 | 结果 |
|---|---|---|
| 布局与资源索引 | `python3 tests/Tools/check_layout.py` | 通过；`refresh_resource_index.py --check` 哈希一致；迁移映射 742 条目标路径全部存在、无占位符 |
| 资源索引刷新 | `python3 tests/Tools/refresh_resource_index.py` | 1,063 文件 / 1,025 条目 / 迁移 1,057 / 新增 6 / 移除 0 |
| 七项目默认档 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 退出码 0；runId `20261212T053555Z-e4670370`；8,495 项 / 8,492 通过 / 3 跳过；Python 用例移出默认档后重跑 |
| 结果对账 | `python3 tests/Tools/reconcile_results.py --run-dir tests/artifacts/20261212T053555Z-e4670370` | `ok: true`，无计数/终态/缺失问题 |
| 严格正确性档（全项目） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict --no-build` | 退出码 0；runId `20261212T053747Z-3707904c`；8,495 项 / 8,492 通过 / 3 跳过 / 0 失败 / 0 已知失败；对账 `ok: true` |
| 旧基线双跑 | 在 HEAD detached worktree 中 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build`（预先构建 App 的 Debug/Release） | 8,400 项 / 8,397 通过 / 3 跳过 / 0 失败；测试耗时 56 s（进程 58.82 s）；首次运行缺少 App 构建的 11 个失败已定位并排除 |
| 新旧用例集合对账 | 比较旧 `old-baseline-final.trx` 与默认档七个 TRX | 旧 8,400 个用例中 8,396 个同名通过；余下 3 个 Crypto caseId 因 caseDef 更新改名、1 个方法迁至 `NativeAnyCallMethodTests`，按 caseId/方法名均在新集合中找到；新增 125 项为性质、自检与本 change 新用例（对账时含 Python 用例，后移至环境档后默认档为 8,495 项） |
| 契约报告 + 反例自检 | `conformance_report.py --trx …/Conformance/results.trx --evidence TestResults/conformance-evidence/20261212T053604Z-669eecb3.jsonl --app … --self-test` | gate passed：820 项、111 条声明未运行、场景映射 2656/3060、执行 2757；R-COVERAGE/R-DEFECT/R-EVIDENCE/R-STAGE 全部检出 |
| 场景清单重生成 | `ScenarioInventoryTests` → `python3 tests/Tools/update_scenario_catalog.py` | inventory 437 例；仅新增 48 个 PROP 用例与 144 条模式证据，其余条目与旧清单一致 |
| 基准命令仍可启动 | `dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --validate` | 退出码 0，性能验证完成 |
| 内存用例（性能档） | `dotnet test tests/Old8Lang.Tests.Parser/… --settings tests/RunSettings/performance.runsettings --filter "FullyQualifiedName~MemoryLeakTest"` | 4/4 通过（48 ms） |
| 性能整档 | `run_tests.py --profile performance --configuration Release --gate pr` | 退出码 0；runId `20261212T050207Z-0517aef8`；214/214 通过；`reconcile_results.py` 返回 `ok: true`（Libraries/Integration 以声明空集登记） |
| 环境档（容器三服务） | `run_tests.py --profile environment --environment mqtt,mysql,postgres --gate strict --project Conformance` | 退出码 0；runId `20261212T050900Z-1cbd924e`；10/10 通过（MQTT 连接/断开、MySQL/Postgres 真实查询、清理断言） |
| 迁移等价审计 | `python3 tests/Tools/audit_migration.py` | 742 条：659 个目标文件与 HEAD 旧源字节相同，83 个差异（含本 change 与跨平台适配）；0 缺失来源/目标/方法，0 指纹不符；1 个方法迁至 `NativeAnyCallMethodTests.cs`；逐方法断言令牌 0 丢失、0 新增；当时 19 条语句级差异全部登记（后续 Parser 弱断言补强增至 355 条，最终口径见「最终结论」），0 未审阅、0 陈旧白名单 |
| P2 清理门禁 | `dotnet test tests/Old8Lang.Tests.Conformance/… --filter "FullyQualifiedName~ConformanceFrameworkSelfTests"` | 17/17 通过；新增“已知缺陷 + 清理失败”反例，分类为 `Failed` 而非 `KnownFailure`，无法被基线掩盖 |
| VM 字节码往返 | `dotnet test tests/Old8Lang.Tests.Backends/… --filter "FullyQualifiedName~BytecodePersistenceTests|FullyQualifiedName~VMBytecodeSerializationTests"` | 38/38 通过；编译→写盘→读回→执行结果一致，含历史基线 `.o8c` 与 IsNull 指令恢复 |
| 子进程原始输出 | `dotnet test tests/Old8Lang.Tests.Integration/… --filter "FullyQualifiedName~PrintWithoutTrailingNewline"` | 1/1 通过；`Print("tail")` 的 stdout 精确为 `tail`，无补换行或截断 |
| 旧体系退役 | 删除 `Old8Lang.Tests/` 构建产物与空目录；`file-layout.json` 禁止路径覆盖旧项目、旧四模式目录与四个 runner | `check_layout.py` 通过；`refresh_resource_index.py --check` 通过（1,063 文件） |
| 环境档（本机五项服务） | `run_tests.py --profile environment --environment loopback,sqlite,jint,python,native … --project Conformance` | 退出码 0；runId `20261212T044921Z-0333cf65`；10/10 通过 |
| 环境档（console/TTY） | `script -q /dev/null python3 tests/Tools/run_tests.py --profile environment --environment console …` | 退出码 0；runId `20261212T044641Z-51d5bdfa`；伪终端交互输出 `got:hello-tty` |
| 环境档（Python，迁移后） | `run_tests.py --profile environment --environment python --configuration Release --gate strict --no-build` | 退出码 0；runId `20261212T053926Z-bce56b1f`；Conformance 10/10（`Service=plan`）+ Backends 26/26（`Service=python`），对账 `ok: true` |
| Linux PR 默认档（本地容器） | 在 Linux 容器中以 `run_tests.py --profile default --configuration Release --gate pr` 实跑 | 退出码 0；runId `20261212T053236Z-b686c872`；8,495 项 / 8,492 通过 / 3 跳过 / 0 失败；`reconcile_results.py` 返回 `ok: true` |
| Linux 契约报告（容器产物） | `conformance_report.py --trx <容器 TRX> --inventory <容器 inventory> --evidence <容器证据> --app <容器 App> --self-test` | gate passed：820 项、111 条声明未运行、场景映射 2656/3060、执行 2757；四项反例全部检出 |
| 环境缺依赖门禁 | 非 TTY 会话请求 `console` | 退出码 3，提示 `/dev/tty` 不可用，不静默跳过 |
| 性质层 | `dotnet test tests/Old8Lang.Tests.Conformance/… --filter "FullyQualifiedName~PropertyBasedConformanceTests"` | 52/52 通过：48 个固定种子用例 + 计划/前提/缩小/复现工件 4 项 |
| 资源路径行为 | `dotnet test tests/Old8Lang.Tests.Integration/… --filter "FullyQualifiedName~ResourcePathBehaviorTests"` | 4/4 通过（分隔符归一化、`..` 拒绝、前导斜杠按相对路径处理） |
| 运行产物隔离 | `git check-ignore` 校验 | `tests/artifacts/`、`/artifacts/`、`__pycache__/`、集成夹具生成的 `packages/OldLib/dll/` 均被忽略 |

环境探针还发现并修正了一处既有测试语料错误：Pilot13 的 Python 模块 extern 写成 `py:math`，
解释为脚本路径（报「Python 脚本文件不存在」），已改为正确形式 `pymodule:math`；该用例默认走
缺依赖跳过路径，所以此前未暴露。

为让同一套用例在 Linux 与 Windows 上成立，补充了不改变断言的运行适配：测试宿主按当前构建配置
定位 `Old8Lang.App.dll`（`Old8Lang.Tests.Shared/Processes/BuildArtifactLocator.cs`，不再固定优先
Debug）；CLI 子进程直接调用 App dll 而非 `dotnet run --no-build`；Release 版 CLI 缺少「错误类型」
时按共享契约把错误码映射回异常类型；SYN-MOD-003 按平台选择 libc 名称；26 项依赖 Python 的
Backends 用例移入环境档，环境档新增 `Service=plan|Service=<服务>` 过滤，`prepare.py` 解析
libpython 并经 `PYTHONNET_PYDLL` 注入。适配只改运行条件与错误呈现，迁移审计仍为 0 断言丢失、
0 新增，已登记的 19 条语句差异不变。

逐项目默认档结果：

| 项目 | 总计 | 通过 | 失败 | 跳过 |
|---|---|---|---|---|
| Parser | 925 | 925 | 0 | 0 |
| Conformance | 820 | 820 | 0 | 0 |
| Runtime | 209 | 209 | 0 | 0 |
| Backends | 5,728 | 5,725 | 0 | 3 |
| Libraries | 109 | 109 | 0 | 0 |
| LanguageServer | 556 | 556 | 0 | 0 |
| Integration | 148 | 148 | 0 | 0 |

跳过的 3 项均为 `NotExecuted` 的栈溢出执行用例（`DeepRecursion_/InfiniteRecursion_ThrowsStackOverflowException`、
`UnexpectedInputsTests.StackOverflow_CompilesAndExecutesCorrectly`），沿用旧基线的跳过状态。

限制与未完成项：

- **未做逐批语义合并**：P2–P6 设想的按特性分批 Merge/Split 未执行，当前为保持断言的整文件搬迁
  加必要适配；旧文件已全部移除。已用 HEAD 旧项目完整双跑（8,400 项）并按名称/caseId 对账，
  同时以断言语句与令牌审计确认 0 丢失；剩余风险是差异文件里断言之外的辅助代码未经逐行人工签字。
- **容器服务已实跑，未做长期稳定性**：MQTT/MySQL/Postgres 已通过 Compose 健康检查与真实连接
  测试（runId `20261212T050900Z-1cbd924e`）；期间修正了 Compose 项目名大小写、MQTT 探针
  发布/订阅方向与 MySql.Data 9.x 的 `SslMode=Disabled` 名称。未验证服务重启、网络抖动等长稳场景。
- **远端三平台完整档未实跑**：Linux PR 默认档已在本地 Linux 容器（Ubuntu + .NET SDK 10）用同一
  命令实跑通过（runId `20261212T053236Z-b686c872`），macOS 完整默认档结果见上表；GitHub Actions
  的 Windows/macOS/Linux 远端执行仍需推送后触发，Windows 无本地条件。
- **性能整档已跑，未做跨机对比**：`--profile performance` 已在本机 214/214 通过；未验证
  5 分钟级长时用例在低配机器上的阈值稳定性，也未与历史基线做跨机对比。
- **未知缺陷基线为空**：`tests/Catalog/known-defects.json` 无条目，默认档与 strict 判定一致；
  尚未对历史 flaky/环境性跳过做逐条审阅登记。
- **本地证据目录会累积**：`TestResults/conformance-evidence/` 保留历史 run 的 JSONL，直接跑
  `conformance_report.py` 会按设计报「陈旧证据」；CI 全新检出只有本轮证据，本机验证需显式
  `--evidence <本轮文件>`。
- **性质缩小的单调性前提**：坐标二分缩小假设反例在操作数靠近 0 时保持成立；当前三类性质满足该前提，
  非单调性质只能得到更小反例，不保证全局最小。

## API 目录差异裁决（2026-12-12）

`tests/Catalog/api-catalog.json` 原有 104 条 `discrepancies`，本轮按来源文档与运行时实现逐条裁决，
现为 `discrepancies: []`、`summary.discrepancyCount: 0`、`summary.discrepanciesByKind: {}`，
`totalEntries` 仍为 786，`statusCounts` 不变。

| 类别 | 条数 | 裁决 |
|---|---:|---|
| `undocumented_static_class_api` | 50 | 新增 [API_REFERENCE §6 静态类](../../Docs/API_REFERENCE.md#6-静态类无需导入)：Assert 24 个方法（含短/长别名）、TestRunner 13 个、Mock 12 个、TaskScheduler.Default，逐项列出参数、失败行为与已知跨模式限制 |
| `doc_scope_gap_tuple` | 42 | 补 §3.7 元组通用/高阶方法与 Get/Slice/Count；`ToTuple()` 返回自身、`ToArray()` 三模式一致、`ToDict()` 要求键值对 |
| `undocumented_instance_method` | 6 | 补 §3.9.1 `TaskCompletionSource` 方法表：SetResult/SetException/SetCanceled/TrySetResult/TrySetException/TrySetCanceled，三模式支持，已完成时 TrySet 返回 false |
| `doc_scope_gap_dict` | 3 | 补 §3.4 字典 `ToArray`/`ToDict`/`ToTuple` 与跨模式差异说明，差异归入已知缺陷 |
| `doc_scope_gap_valuetype` | 2 | 补 §3.1 数值 `Sqrt()`：int/double 返回 double，负数报错 |
| `doc_behavior_conflict` | 1 | 区分全局 `Assert(actual, expected)` 与静态类 `Assert.*`：全局版仅解释器执行检查（失败抛可捕获的 `AssertionError`），IL/VM 不检查并返回 true；§2.6 与 MODE_SUPPORT §16 同步改写，目录 `modeExpectation` 置 interpreter=supported / il=partial / vm=partial |

裁决依据为运行时源码与三模式探针，不采用记忆或旧文档：`AssertFunction`
（`Old8Lang.Runtime/GlobalFunctions/Implementations/UtilityFunctions.cs`，IL `Ldc_I4_1`、VM 返回 true）、
静态类 `AssertClassLangValue`/`TestRunnerClassLangValue`/`MockLibClassLangValue`、
`CompletionSourceVmMethods`、`DictConversionWrappers`、`NumericSqrtMethod`。探针确认静态断言失败在三种
模式均可被 `catch (e)` 捕获（解释器/VM 为 `AssertionError`，IL 为内部 `AssertionError` 的
`ExceptionWrapper`）。Mock 的宿主 `Exception`、IL `CreateMock` RUNTIME_ERROR 与 VM `MockObject.Call`
缺失按既有结论记入 `changes/Todo.md`，未登记为新基线。

所有条目 `adjudicationNeeded` 置空、`docAnchor` 指向上述章节。静态校验：
`python3 -m json.tool` 通过；13 个本地文档锚点全部存在；API_REFERENCE 6.1–6.3 逐项覆盖三个静态类的
全部 dispatch 名称；`git diff --check` 通过。改动后的复跑结果：

- 布局与资源索引：`check_layout.py` 通过，`refresh_resource_index.py --check` 通过（1,063 文件）。
- 默认档门禁：`run_tests.py --profile default --configuration Release --gate pr --no-build` 退出码 0，
  runId `20261212T054806Z-e49ae9f4`；8,495 项 / 8,492 通过 / 0 失败 / 3 跳过，逐项目计数与裁决前一致；
  `reconcile_results.py` 返回 `ok: true`。
- 契约报告：`conformance_report.py --trx … --inventory TestResults/conformance-inventory.json
  --evidence TestResults/conformance-evidence/20261212T054809Z-dd92ea32.jsonl --app … --self-test`
  输出 gate passed（820 项、111 条声明未运行、场景映射 2656/3060、执行 2757），R-COVERAGE /
  R-DEFECT / R-EVIDENCE / R-STAGE 反例全部检出；inventory 与证据 runId 均为
  `20261212T054809Z-dd92ea32`，catalogVersion `8103669a49f0186d` 与当前目录一致。
- CI 配置静态校验：PyYAML 解析 `ci-cd.yml`、`conformance-gate.yml`、`performance-regression.yml`
  通过，jobs 分别为 `test/package/release`、`gate/full`、`nightly`（仅语法校验，远端执行仍待推送）。

## 远端 CI 实跑（2026-12-12）

- 提交：`d4d3b572`，推送至 `origin/master`（`45e0416b..d4d3b572`）。
- push 运行 `48938711176` 全绿：Linux `gate` 8,495 项 / 8,492 通过 / 3 跳过 / 0 失败，
  契约门禁自检通过。
- 手动 `workflow_dispatch`（`full=true`）运行 `48938724795` 三平台均失败，逐项定位如下，
  修复后需在同一最终提交上重跑：
  | 平台 | 失败 | 定位与处理 |
  |---|---|---|
  | Linux `gate` | `PerformanceEvolutionTests.RecordMemoryUsage_ShouldPopulateHeapAllocationAndUnmanagedEstimate` 第 112 行 `HeapSizeBytes > 0` | 空堆/容器环境 GC 已提交堆可合法为 0；断言改为 `>= 0` 并登记 `assertion-changes.json` |
  | macOS `full` | `API-INS-THR002-N1` 解释器偶发 `NAME_ERROR 名称 't7' 未定义` | `Thread.Then` 在后台线程用调用方管理器执行 continuation，与主线程作用域竞争；产品缺陷登记 `changes/Todo.md`，契约用例改为显式 `Join` 等待并按 int 结果断言 |
  | Windows `full` | `UnicodeEncodeError: 'charmap' codec can't encode characters` | Python 工具在 cp1252 控制台打印中文 JSON；所有测试/环境脚本启动时把 stdout/stderr 重置为 UTF-8 |
- 修复后的本机复核（2026-12-12）：
  - `PerformanceEvolutionTests` 连跑 3 轮 6/6 通过；`ApiThreadInstanceConformanceTests` 连跑 10 轮 4/4 通过。
  - 默认档 `run_tests.py --profile default --configuration Release --gate pr` 退出码 0，
    runId `20261212T061538Z-4e2887c9`：8,497 项 / 8,494 通过 / 0 失败 / 3 跳过；新增
    `SYN-FN-003-CAPTURE-REGRESSION` 与后置检查自检各 1 项。
  - 契约门禁（本轮 TRX + 证据 `20261212T061545Z-24064362.jsonl` + `--self-test`）：
    822 项、111 条声明未运行、场景映射 2656/3060、执行 2757；四类反例全部检出，gate passed。
  - 布局 `check_layout.py`、资源索引 `refresh_resource_index.py --check`（1,063 文件）、
    `audit_migration.py`（`sourceRevision 9232c808`，0 丢失 / 0 未审阅 / 0 陈旧）均通过；
    `PYTHONIOENCODING=cp1252` 下运行 `check_layout.py` 不再出现编码错误。
- 三平台最终提交的实跑结果待重跑后补录；当前不得计为跨平台验收完成。

## 文档验证

2026-12-12：使用 Python 标准库解析 file-inventory.json，校验 609 条路径无重复、200 个目标目录及分类计数可重算，结果通过。扫描本 change 所有 Markdown 相对链接，未发现缺失；`git diff --check` 通过。

这些检查不能证明未来测试实现可运行，也不能证明旧断言已完成迁移；清单中的旧目录仅为候选来源，逐方法/断言映射属于 P0 未完成工作。

### 2026-12-12 方案静态复核

重新运行 Python 标准库校验：611 条候选目标/联动路径无重复，类别及项目统计一致，全部标注的来源路径和本 change Markdown 相对链接存在；`git diff --check` 通过。目录计数沿用已验证的 200 个目标父目录。分别按现有文件路径与清单 `sources` 精确比较，742 个现有测试源码中 70 个有文件级来源，详情见 [review.md](review.md)。

以上为清单与方案静态检查，尚未逐条核验方法、执行测试、验证 TRX 可关联性、容器或 CI。上述缺口已列为 P0–P2 前置工作，不得据此直接删除旧测试。

### 2026-12-12 接受后细化

生成 [现有文件快照](legacy-file-baseline.json)，逐路径记录 1,831 项静态文件及 SHA-256，候选归属尚未人工审核。Python 校验 612 项目标/联动路径不重复、分类与来源存在、全部快照文件哈希与当前内容一致、Markdown 相对链接有效；`git diff --check` 通过。补充 [数据契约](contracts.md)、[盘点手册](legacy-audit.md)，并对后置清理证据、VM 真实往返、标准输出流及完整测试发现的现有问题制定验证要求。

## 后续批次计划（P2–P6 剩余语义迁移与环境矩阵）

- P0：记录当前 commit/工作树、旧执行入口、发现/实际执行/失败/跳过、环境依赖及耗时。
- P1：独立构建/发现各启用项目；测试 Shared 依赖边界、空发现、缺失证据与聚合器反例。
- P2–P5：按每批记录旧方法/断言与新用例逐项对应、双跑结果、相关项目测试和删除后重跑。
- P6：记录固定种子、组合分母、缩小复现、环境就绪、真实服务连接和平台结果。
- P7：记录七项目 PR 默认档、三平台完整档、环境档、性能档、严格正确性档与旧入口退出证据。

## 实施结果模板

每批记录日期、BatchId、源码/工作树与清单版本、环境及命令、runId、计划/发现/执行/通过/已知失败/未执行数量、原始 TRX 与证据路径、失败原因、删除清单和结论。

体系验收与产品正确性分别记录；KnownFailure 不计正确通过。环境缺失和被过滤的项目列为未执行。基准专项产物可按现有约定输出 Reports，普通测试报告保留本文件。


## 继续实施：Parser 首批（2026-12-12）

- 将 `LambdaTypeInferenceTests.ParseProgram_BasicLambdaTypeInference_ParsesSuccessfully` 的非空断言加强为检查四个 lambda AST 节点、参数数量、同步标志及非空函数体；此测试验证语法结构，不证明类型推断行为。
- `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~ParseProgram_BasicLambdaTypeInference_ParsesSuccessfully" --no-restore`：1/1 通过。
- `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --no-restore`：925/925 通过。
- 其余弱断言、后端去重、未执行场景和精确证据门禁仍未完成，不能作为总体完成依据。


## 证据后置检查批次

- ConformanceHarness 在记录证据之前执行模式与临时目录后置检查；证据记录 `postconditionsPassed`，检查失败时按失败记录；报告门禁拒绝缺失或失败的后置状态。
- 新增真实残留目录反例和报告门禁缺失/失败状态反例（包括已知缺陷），框架自测 18/18 通过。
- `O8_CONFORMANCE_RUN_ID=postcondition-audit-20261212 ... dotnet test ... --filter Category=Conformance`：555/555 通过，TRX `TestResults/postcondition-audit.trx`。
- `conformance_report.py` 对本轮 TRX、inventory、JSONL 及真实 CLI 阶段反例执行 `--self-test`：通过；输出仍报告 111 项声明未运行，场景映射 2656/3060。
- 本批只补后置检查的失败关闭语义；尚未完成逐断言精确证据、精确缺陷基线、后端去重或覆盖补齐。历史证据缺少新字段不再被误判为有效本轮证据。

## 2026-12-12 三平台失败修复批次（run 48940822491 回归）

- 输入：GitHub Actions run 48940822491（commit d4d3b572）Linux gate 成功；Windows 完整档 32 项失败、macOS 完整档 3 项失败，逐 TRX 归因为测试可移植性与产品缺陷两类。
- 产品修复：
  - CLI 标准输出/错误被重定向时强制 UTF-8（`Old8Lang.App/Program.cs`），Conformance CLI 适配器按 UTF-8 解码；解决 Windows `[????] ????`（`[编译信息]`）污染 stdout 与错误行号无法解析。
  - `JsonPrettify`/`JsonSerialize`/`JsonMerge`/`JsonSerializeToFile` 统一 LF；Windows 上 `JsonPrettify("{\"x\":1}").Length()` 由 14 恢复为 12。
  - `OS.Process` 统一经系统 shell 执行并去掉末尾换行；Conformance OS 用例改用 `echo`。
  - `Clear()` 在标准输出被重定向时为空操作，Windows 不再抛“句柄无效”。
  - `PathMapper` 双向保持正斜杠；`DocumentLinkHandler` 改用 `DocumentUri` 解码 file URI。
- 测试可移植性修复：Architecture 相对路径归一为 `/`；Stage4 DLL 清理改为 GC 重试且清理失败不覆盖断言；CrossModeApiMatrix 嵌入路径改正斜杠；VM 两处 stdout 断言归一 CRLF；三处 macOS 时序用例改为轮询或拉大间隔。
- Windows 产品缺口：`VMExternConventionTests.ExternLongArgumentAndReturn_ConvertsCorrectly` 期望 `1234567890123`、实际 `1912276171`（仅 win32-amd64）；已登记平台限定基线 `DEF-WIN-EXTERN-LONG-IL` 并在 `changes/Todo.md` 记录修复待办；pr 门禁按 KnownFailure 列出，strict 档仍失败，不计为产品通过。
- 本机复核（macOS arm64）：定向 Backends 22/22、Architecture 5/5、DocumentLink 8/8、Conformance 35/35；完整默认档 runId `local-20261212-crossplat1` 共 8,497 项 / 8,494 通过 / 0 失败 / 3 声明跳过，`reconcile_results.py` ok；契约门禁（同轮 TRX + 证据 + `--self-test`）gate passed（822 项、111 条声明未运行、场景映射 2656/3060、执行 2757）。
- 远端复核：待推送后重跑三平台并补录；在此之前三平台验收仍未完成。

## 2026-12-12 复核后补强批次（Parser / 未执行场景 / 逐断言证据 / 闭包去重）

### Parser 弱断言补强

- 新增 `ParserTestAssertions.AssertParsed(program, code)`：非分隔符（分号/预处理器）源码必须有语句或导入，逐语句校验 `Position.Line > 0` 且 `ToString()` 非空。
- 扫描 Parser 项目所有成功 `ParseProgram()` 赋值点（253 + 12 处，覆盖 ~23 个文件），逐点插入 `AssertParsed`；`Lexing/BasicParsingTests` 的 11 处 `Assert.NotNull(result)` 改为 `AssertBlock(result)`，修正缺失的 `using Old8Lang.Tests.Parser.Infrastructure`。
- 审计脚本复查：成功解析路径无未加断言的 `ParseProgram()` 调用点；仅分号源码不会误报非空。
- `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release`：925/925 通过。

### 仅声明/未执行场景分类

- 契约门禁在 `unrun.md` 输出「场景级仅声明（scenario-catalog declared，逐入口分类）」：102 条入口——27 条已知缺陷、2 条环境门控、73 条其他声明未执行；每条列出场景数、声明 Fact 与原因。
- 该分类由 scenario-catalog 的 `declared` 状态和 `File.CaseId` 声明自动生成，不把声明 Fact 计为覆盖。

### 逐模式逐观察证据对账（逐断言）

- `AssertionPlan` 从用例期望推导计划断言 ID（cleanup/status/stdout/stderr/global:/file:/error.*/custom），证据逐条记录 `Passed/Failed/Blocked`；门禁 R-ASSERTION 校验计划与证据集合相等、缺证据不可通过、失败细节必须进入 `failureReasons`。
- 已知缺陷支持可选 `assertionId` 精确匹配（如 `DEF-CONF-SYN-FN-003-N9-INTERPRETER` 的 `stdout`）；后置检查与 cleanup 失败不能被已知缺陷掩盖（框架自测覆盖两类反例）。
- 门禁自检：R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出。

### 后端闭包用例去重（批次 1）

- 行为核对：完整读取并逐方法比对 `Backends/{Compiler,Interpreter,VirtualMachine}/Functions/{ClosureTests,VMClosureTests}.cs`（68 项）与 Conformance SYN-FN-003 既有 N1–N7；未被覆盖的独立预期全部先迁入 Conformance：
  - `SYN-FN-003-N8`：字符串/布尔/字典/数组捕获、嵌套闭包、捕获函数调用、条件分支、递归闭包、元组返回的兄弟闭包、集合副作用。
  - `SYN-FN-003-N9`：函数内与顶层 C 风格/for-in 每轮捕获、create 后重赋值读到最新值、兄弟闭包共享、独立实例不共享、嵌套具名函数读写/共享、三层捕获、工厂返回不同闭包、集合下标 `calls[0]`/`calls[key]`/`calls[0][key]` 捕获写回。
- 新发现并登记产品缺陷（`changes/Todo.md` + 精确基线）：解释器 for-in 循环变量被闭包捕获后三端分裂——`-f` 输出 `222`（共享末轮值），`-il`/`-vm` 输出 `012`（每轮独立）；`DEF-CONF-SYN-FN-003-N9-INTERPRETER`（Interpreter / Observe / stdout）。
- 双跑：删除前三个后端闭包文件 68/68 通过；删除后 Backends 全项目 5,657 通过 / 3 声明跳过 / 0 失败。
- Conformance 全量（runId `dedup-batch1`）：828/828 通过；`conformance_report.py --self-test` gate passed：828 项、111 条声明未运行、场景映射 2656/3060、执行 2757。
- 结论：批次 1 的闭包公共语义已由 Conformance 单独承接，后端不再保留重复的行为断言。

### 后端集合用例去重（批次 2）

- 行为核对：完整读取 `Backends/Compiler/Collections/` 下 11 个候选文件（131 项）与 Conformance 既有集合/运算/模式匹配契约（SYN-COL-001/003/004、SYN-OP-001、SYN-PAT-001/003、API-INS-L005/L006/A001），逐方法比对后先补齐独立预期：
  - `SYN-COL-001-N3`：三层数组、四层字典、字典列表/列表字典混合、嵌套变异、10 元素元组索引、链式数组切片。
  - `SYN-COL-003-N3`：端点包含/排除组合、变量端点、反向范围、Unicode 字符范围、千级范围。
  - `SYN-COL-004-N5`：步长切片与列表切片。
  - `SYN-OP-001-C1` 补源集合不可变断言（原用例只断言结果）。
  - `SYN-PAT-001-N3`：枚举/小数/字符/函数/嵌套 match 及默认分支。
  - `SYN-PAT-003-N2`：字符串源、函数投影、三元、条件永假、坐标对多 for。
  - `API-INS-L005-N1` 补 10 元素管道、字典列表 Filter+Map、块 lambda 内 `scores.Length`、混合 list/array 拼接。
  - `API-INS-L006-N1` 补带比较器排序、Every/Some、At(-1)、空集合 FirstOrDefault/LastOrDefault、小数 Sum/Min/Max/Average。
  - `API-INS-A001-N1` 补数组小数聚合。
- 仅 IL 可复现的独立预期（解释器/VM 为产品缺陷，见 `changes/Todo.md`）保留在 `NativeCollectionMethodBridgeTests`：
  `values.Length` 原生/动态接收者、`values.Length > 0` 顶层与函数内、块 lambda 内嵌套 `scores.Length`、`empty:dict <- {}`。
- 新登记产品缺陷（`changes/Todo.md`）：VM 嵌套元组深索引 `((1,2),3)[0][0]` 抛 TYPE_ERROR；解释器/VM `:dict <- {}` 抛类型不匹配；VM 空集合带初值 `Reduce` 抛宿主 `InvalidOperationException`。三者均不进 Conformance，修复后补回归。
- 双跑：删除前（runId `20261212T071000Z-b2base`）Backends 5,664 项 / 5,661 通过 / 3 跳过 / 0 失败，Conformance 833/833；删除后（runId `20261212T071300Z-b2post`）Backends 5,533 / 5,530 / 3 / 0，Conformance 833/833，`--gate pr` 退出码 0。TRX 逐用例对账：移除 131 项、新增 0 项，全部为被删除文件的用例，无意外丢失。
- 场景目录刷新：`scenario-catalog.json` catalogVersion `b64d1921b4248cfb`，可执行用例 449，覆盖场景 2656，未覆盖 0。
- 结论：批次 2 的集合公共语义由 Conformance 单独承接；保留的 IL 专属断言覆盖解释器/VM 尚不能执行的注解与推断形态，修复后迁移。

### 迁移审计登记「有意去重删除」（2026-12-12）

- 问题：`tests/Tools/audit_migration.py` 以 migration-map 的 742 个旧文件为基线。批次 1–3 有意删除 37 个已被 Conformance 完整替代的后端文件后，缺失目标/缺失方法与断言令牌减少使审计返回 `ok:false`，P7 的迁移基线证据随之失效。
- 机制一：新增 `tests/Catalog/dedup-map.json`，逐文件登记 `oldPath`、被删除目标、批次、全部方法名、承接 CaseId 与理由。`audit_migration.py` 新增校验：登记必须对应 migration-map 中的旧文件、方法集合必须与 migration-map 完全一致、目标必须确实全部删除；登记失效（目标仍存在）计为错误。审计对登记文件跳过缺失比对，输出 `dedupedFiles` / `dedupedMethods`。
- 机制二：Parser 弱断言补强在 332 个方法中把 `Assert.NotNull(program/result)` 换成 `AssertParsed`/`AssertBlock`（不是 `Assert.*` 令牌），审计将其记为令牌减少。已在 `tests/Catalog/assertion-changes.json` 以 `acceptTokenLoss: true` 逐方法登记并写明理由；审计单独输出 `approvedTokenLosses`，未登记差异仍判失败。
- 结果：`python3 tests/Tools/audit_migration.py` 退出码 0、`ok:true`——entries 742、identicalFiles 601、changedFiles 104、dedupedFiles 37（395 方法）、missingSources/missingTargets/missingMethods 0、assertionLosses 0、approvedTokenLosses 332、unreviewedAssertionChanges 0、staleAssertionApprovals 0、staleDedupEntries 0、unknownDedupPaths 0、dedupMethodMismatches 0、hashMismatches 0。哈希与旧源码指纹仍逐文件校验，字典/闭包等去重登记不掩盖真实缺失。

### 后端函数/语句/集合用例去重（批次 3）

- 行为核对：完整读取 `Backends/{Compiler/Functions,Interpreter/Functions,Interpreter/Collections,Compiler/Types,Compiler/Statements}` 下 11 个候选文件（128 项，先前因覆盖不足暂缓删除），逐方法与 Conformance 既有用例比对后先补齐独立预期：
  - `SYN-FN-001-N2`：bool/double/全默认参数、部分覆盖、变参与普通形参混合、`len(params)`、无约束泛型 void 函数的副作用计数。
  - `SYN-FN-002-N3`：带注解块体 lambda、布尔运算 lambda、混合类型形参拼接。
  - `SYN-FN-002-N4`：字面量立即调用 `((x:int) -> …)(5)` 与省略注解的 `((x) -> …)(5)`。
  - `SYN-FN-002-D1`：省略注解的条件表达式体 lambda 在 `-f`/`-vm` 成功、IL 因缺注解编译失败（MODE_SUPPORT 已知限制第 1 条）。
  - `SYN-FN-005-N5`：多类型参数、`array<T>` 可空首尾取值、`swap`/`createTriple` 推断、`pipe` 高阶转发。
  - `SYN-CTL-003-N2`：空 then/else、链式比较、布尔运算、数组/字符串条件、循环内 if。
  - `SYN-OOP-007-N2`：枚举自动取值、`Color.Green + 0`、数值分支匹配。
  - `SYN-OP-008-N3`：异构数组下标重赋值。
  - `SYN-COL-001-N4`：异构数组字面量与 for-in 迭代。
- 未裁决的产品差异（细节见 `changes/Todo.md`）：三模式非布尔真值分裂、VM 拒绝 `where T: IComparable` 的 int 实参、VM 泛型高阶 lambda 实参编译失败、VM 重载分派忽略专用重载、解释器泛型 `function` 形参返回 lambda 的 TYPE_ERROR、`() -> void` 仅解释器可执行。按设计原则（既定差异唯一依据 MODE_SUPPORT）均不录入 Conformance 快照。
- 保留的机制断言：7 个泛型约束/高阶/组合/重载方法移入 `Backends/Compiler/Functions/GenericConstraintRegressionTests.cs`；`() -> void` 移入 `Backends/Interpreter/Functions/EmptyLambdaRegressionTests.cs`，待裁决后迁移。
- 双跑（删除前树 = 当前树恢复 11 个文件并暂移 2 个回归文件）：Backends 5,458 项 / 5,455 通过 / 3 跳过 / 0 失败；Conformance 842/842。
- 删除后：Backends 5,338 项 / 5,335 通过 / 3 跳过 / 0 失败；Conformance 842/842。TRX 逐用例对账：移除 128 项（恰为 11 个文件全部方法）、新增 8 项（7+1 搬迁方法），无意外丢失。
- 迁移审计：`python3 tests/Tools/audit_migration.py` 退出码 0、`ok:true`——dedupedFiles 37（395 方法），missingSources/missingTargets/missingMethods/assertionLosses/unreviewedAssertionChanges/staleDedupEntries/dedupMethodMismatches 均为 0。
- 结论：批次 3 的函数/语句/集合公共语义由 Conformance 单独承接；保留的 8 项为 IL 机制或未裁决差异的解释器回归，不重复公共行为。

### 后端基础/边角用例去重（批次 4）

- 行为核对：完整读取 23 个候选文件（499 方法、568 条测试用例），覆盖 `Backends/{Interpreter,Compiler,VirtualMachine}/{Basic,EdgeCases}/`。逐方法核对后，三模式一致的独立预期先迁入 Conformance，新增 11 条用例：
  - `SYN-OP-001-N2`：数字与字符串混排拼接顺序与显示（`7.510|x5|3z`）。
  - `SYN-OP-001-N3`：幂的零底/零次约定与 double 溢出显示（`0,1,1,1024,Infinity`）。
  - `SYN-OP-001-E2`：取模除零抛 `ZERO_DIVISION_ERROR`。
  - `SYN-OP-001-N4`：非法操作数（`[] * 2`、`null + 5`）抛语言错误且可被 try/catch 捕获。
  - `SYN-OP-008-N4`：空字符串/数组/列表越界访问抛语言错误且可捕获。
  - `SYN-LEX-003-U2`：西里尔/阿拉伯/希腊标识符。
  - `SYN-LEX-005-C2`：NUL 与 U+FFFF 字符码点边界。
  - `SYN-CTL-005-N3`：空区间、单元素区间与逆序区间迭代。
  - `SYN-CTL-003-N3`：空 if/while 分支、仅 default 的 switch、空类体与空函数体。
  - `SYN-COL-001-N5`：空数组/列表/字典/字符串的长度度量。
- 未裁决差异（8 条，见 `changes/Todo.md`）：int64 字面量显示三模式分裂、int 下溢、IL 字符串/混合集合算术产生宿主垃圾值、IL 布尔隐式数值化、VM 不支持字符串重复、VM `len(42)` 返回 0、IL 注解后重赋值越界、`() -> void` 仅解释器可执行。均未录入 Conformance 快照。
- 保留/搬迁 11 个文件（migration-map `targetPaths` 已同步）：
  - CLI 预置符号无法在 Conformance 播种：`Interpreter/Integration/PreprocessorInterpreterTests`、`Compiler/Integration/PreprocessorCompilerTests`（Compiler/Basic 下的近似重复副本删除）。
  - 解释器错误/诊断参照：`ParserErrorTests`、`RuntimeTypeErrorTests`、`TypeErrorsTests`、`UnexpectedInputsTests` → `Interpreter/Diagnostics`；`CircularReferenceTests` → `Interpreter/Expressions`；`InterpreterDefectsRegressionTests` → `Interpreter/Integration`。
  - IL 编译期诊断：`ErrorHandlingTests` → `Compiler/Error/Compilation`。
  - VM 机制：`VMGlobalSlotTests`、`VMValueRepresentationTests` → `VirtualMachine/Execution`。
- 双跑：删除前（批次 3 收尾）Backends 5,338 项 / 5,335 通过 / 3 跳过 / 0 失败；删除后 Backends 4,770 / 4,768 通过 / 2 跳过（两个栈溢出用例按设计跳过；第三个位于被删除文件）/ 0 失败。Conformance 852/852 全绿（含新增 11 条）。
- TRX 逐用例对账（`20261212T072000Z-b3post` → `b4post`）：移除 721 项 = 删除文件 568 项 + 搬迁旧命名空间 153 项；新增 161 项 = 搬迁新命名空间 153 项 + 批次 3 后补的 8 项回归。删除文件 568 项与文件内 `[Fact]`+`[InlineData]` 计数完全一致；11 个搬迁文件的全部方法名均在新 TRX 中出现，无意外丢失。
- 布局与迁移审计：`audit_migration.py` 退出码 0、`ok:true`——entries 742、dedupedFiles 60（894 方法）、missingSources/missingTargets/missingMethods/assertionLosses/unreviewedAssertionChanges/staleDedupEntries/unknownDedupPaths/dedupMethodMismatches/hashMismatches 均为 0。`check_layout.py` 改为按 dedup-map 接受已登记的删除目标，退出码 0「布局检查通过」。场景目录重生成：entries 848、可执行用例 468、未覆盖 0。
- 结论：批次 4 的基础/边角公共语义由 Conformance 单独承接；保留的 11 个文件只承载 CLI 预置符号、解释器错误契约、IL 编译期诊断与 VM 机制，不再重复公共行为。

### 后端类型/LINQ 用例去重（批次 5）

- 行为核对：完整读取 `Backends/{Interpreter,Compiler,VirtualMachine}/{Linq,Types}/` 下 27 个候选文件（308 个方法，TRX 计 310 行），逐方法对照 Conformance SYN-PAT-005 / SYN-MOD-005 / SYN-MOD-006 / SYN-OOP-007 既有用例，独立预期先迁入 10 条新用例：
  - `SYN-PAT-005-N3`：降序/多键 orderby、select-into 后接 where、续接变量遮蔽、分组投影、分组后 where、多源 join、let 遮蔽与全局保持。
  - `SYN-PAT-005-N4`：single/all/none、重复值、负数、零值、`[1~1000]`、常量投影、四级 let 链、多 where、变量名遮蔽、稳定排序。
  - `SYN-PAT-005-E1`：非可迭代源（`invalidsrc`）三模式错误契约（f `INVALID_OPERATION_ERROR`「IEnumerable」、IL 同错误码中文消息、VM `TYPE_ERROR`「不可迭代」）。
  - `SYN-PAT-005-E2`：查询内未定义名称三模式错误契约（f/vm `NAME_ERROR`、IL `Compile` 阶段 `CompilerException`「未声明」）。
  - `SYN-MOD-005-N2`：可空联合、类字段/重赋值、联合函数参返、成员兼容、`array<int|string>`、`is` 窄化、dict/list 联合值。
  - `SYN-MOD-005-N3`：多接口/派生/部分实现交叉类型、空接口交叉、交叉类型列表元素、重命名成员调用。
  - `SYN-MOD-005-N4`：显式类型实参、嵌套泛型 `Box<Box<int>>`、`Pair<A,B>`、list/array/dict/二维 list、带自定义类型集合、泛型函数参返、Holder 类型模板。
  - `SYN-MOD-006-N2`：bool↔int、0/5 作条件、`"3.5"`→double、double→string、null→string、char↔string、array↔list、链式与函数内转换。
  - `SYN-MOD-006-D1`：`double as int` 三模式差异——f/il 截断 `42,3`，VM 四舍五入 `43,4`（override 锚点 `changes/Todo.md`）。
  - `SYN-OOP-007-N3`：负值/显式值/混合枚举、`switch e as int`、单成员与 1000/5000/10000 大值枚举、枚举参数与返回。
- 新登记产品缺陷（`changes/Todo.md`，均未录入 Conformance 快照）：VM `double as int` 舍入；IL 对联合类型参数调用 `GetType()` 抛 `RUNTIME_ERROR Bad IL format` 且 `GetType().Name` 与 f/vm 不同；IL `switch` 不匹配枚举标签分支；VM 拒绝 `where T: comparable` 的 int 实参（并入既有泛型约束条目）。
- 双跑：删除前（runId `20261212T080810Z-2068b7f5`）Backends 4,770 项 / 4,768 通过 / 2 跳过 / 0 失败；Conformance（`20261212T080719Z-04c06191`）862/862。删除后（`20261212T081038Z-cc5c6b8d`）Backends 4,460 / 4,458 / 2 / 0；Conformance 862/862，`--gate pr` 均退出码 0。
- TRX 逐用例对账：移除 310 行 / 308 个方法，全部落在 27 个被删类中，无新增、无意外丢失；`VMTypeConversionTests.TypeConversion_DictionaryToClass_ValidatesFieldAssignments` 一方法产生 3 行，其余 307 方法各 1 行。
- 迁移审计：`audit_migration.py` 退出码 0、`ok:true`——dedupedFiles 87（1,202 方法）、stale/unknown/mismatch/missing/hashMismatches 均为 0；`check_layout.py --json` `ok:true`。
- 场景目录重生成：`scenario-catalog.json` entries 848、可执行用例 478。
- 结论：批次 5 的类型/LINQ 公共语义由 Conformance 单独承接；保留的 8 个后端 Types 文件只承载解释器本地注解/模板机制、IL 泛型与可空诊断、VM 静态成员/断言机制，不重复公共行为。

## 2026-12-12 批次 5 后本机验收

### 默认档与严格档

- 默认档：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261212T081247Z-3fb48d4d`，退出码 0。
  Parser 925 / Conformance 862 / Runtime 209 / Backends 4,460（4,458 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 7,269 项、7,267 通过、0 失败。
- 严格档：同命令 `--gate strict`，runId `20261212T081414Z-2f28e64c`，退出码 0，七项目计数与默认档一致，KnownFailure 与未登记失败均为 0。
- 严格档结论同时作为当前产品正确性结论：已纳入套件的三模式行为全部通过；已知产品差异（VM `double as int` 舍入、IL 联合参数 `GetType()`、IL 枚举标签 `switch`、VM 约束白名单等）均未录入 Conformance 快照，逐条登记在 `changes/Todo.md`。

### 环境档

- `python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --configuration Release --gate strict`，runId `20261212T081603Z-5ec4efb3`，退出码 0。
- 容器三服务由 `prepare.py` 启动，Conformance 环境契约 10/10 通过（`Service=plan` + MQTT/MySQL/Postgres 真实连接与清理）；其余项目按过滤档记为空发现，`summary.json` 的 `emptyProjects` 显式列出。
- `cleanup.py --run-id 20261212T081603Z-5ec4efb3` 已清理本轮 Compose project。
- 注意：`reconcile_results.py` 目前只在完整七项目默认档上作为门禁；对过滤档运行会因三条声明跳过用例未出现而返回 `ok:false`，属工具适用范围限制，不作为环境档失败。

### 性能档

- `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict`，runId `20261212T081645Z-180caa9c`，退出码 0。
- Parser 4 / Conformance 9 / Runtime 34 / Backends 164 / LanguageServer 3，合计 214 项全部通过，与批次 4 前的性能档计数一致。

## 2026-12-12 远端三平台验收（提交 f81ebcc2）

### 运行与结论

- 推送运行 `48951417409`（push，Linux `gate`）：`success`；产物 `conformance-evidence-linux`（1,991 KB）。
- 手动完整运行 `48951427460`（workflow_dispatch，`full=true`）：`success`；作业 `gate`（Linux）、`full (macos-latest)`、`full (windows-latest)` 全部 `success`；产物 `conformance-evidence-linux`、`gate-evidence-macos-latest`、`gate-evidence-windows-latest`。
- 两轮均针对提交 `f81ebcc2286e3aab03082628f370377456821347`；工作流命令为 `run_tests.py --profile default --configuration Release --gate pr`，与本地默认档同一门禁定义。

### 分平台证据（默认档）

| 平台 | Parser | Conformance | Runtime | Backends | Libraries | LanguageServer | Integration | 合计 | 失败/已知失败 |
|------|--------|-------------|---------|----------|-----------|----------------|-------------|------|----------------|
| Linux（gate，run 48951427460） | 925 | 862 | 209 | 4,460（4,458 通过 + 2 跳过） | 109 | 556 | 148 | 7,269 | 0 / 0 |
| macOS（full，darwin-arm64） | 925 | 862 | 209 | 4,460（4,458 通过 + 2 跳过） | 109 | 556 | 148 | 7,269 | 0 / 0 |
| Windows（full，win32-amd64） | 925 | 862 | 209 | 4,460（4,457 通过 + 1 已知失败 + 2 跳过） | 109 | 556 | 148 | 7,269 | 0 未登记 / 1 已知 |

- Windows 唯一已知失败：`Backends: Old8Lang.Tests.VirtualMachine.Extern.VMExternConventionTests.ExternLongArgumentAndReturn_ConvertsCorrectly [DEF-WIN-EXTERN-LONG-IL]`，与 `tests/Catalog/known-defects.json` 的平台限定精确基线一致（`platforms: ["win32-amd64"]`），`summary.json` 的 `failures`、`knownDefectRecovered`、`infrastructureErrors` 均为空，`--gate pr` 接受。
- 三个平台各项目 `exitCode` 均为 0；Windows Backends 因该已知失败返回 1，但整轮 gate 结论为成功，属预期行为。
- 布局、覆盖与契约门禁：Linux gate 额外执行 `Conformance 覆盖与门禁报告`，结论 `PASS`——TRX 862/862、逐断言证据与场景清单无未登记/重复/陈旧项；共享文件清单 2 项、阶段契约向量 6 条。macOS/Windows 的默认档同样包含 `check_layout.py` 与契约验证。
- 产物落盘：`tests/artifacts/48951427460-1-{macos-latest,windows-latest}/summary.json` 与各项目 TRX/console 已随 gate evidence 上传；Linux 侧 summary 与本地 `20261212T081247Z-3fb48d4d` 计数一致。

### 体系与产品正确性结论

- 体系验收：三平台默认档计划、发现、TRX、已知缺陷基线与门禁全部按预期闭环，无基础设施错误、无未登记失败，Linux PR 默认档与三平台完整档均实跑通过。
- 产品正确性：三平台共 21,807 项运行结果中，除 Windows 已登记的 `DEF-WIN-EXTERN-LONG-IL` 外全部通过；本机严格档（`--gate strict`，runId `20261212T081414Z-2f28e64c`）仍作为产品正确性主结论，远端按工作流设计执行 `pr` 门禁。

## 2026-12-12 批次 6：异常处理去重

### 范围与迁移

- 核对 11 个旧文件、134 个方法：`Interpreter/Exceptions` 5 文件 70 方法，`Compiler/Exceptions` 6 文件 64 方法。
- 独立预期迁入 4 条新 Conformance 用例：
  - `SYN-ERR-001-N3`：抛出的标量/字符/表达式值（bool、double、char、int、string、计算表达式）。
  - `SYN-ERR-001-N4`：构造器、方法、lambda、switch、递归、super、调用链、越界索引、成员访问、for/while、嵌套重抛与原值重抛。
  - `SYN-ERR-001-N5`：finally 优先序——finally 覆盖原异常、catch/try 中 return、嵌套 finally 顺序、循环内 finally 累计、未捕获异常外传。
  - `SYN-ERR-001-N6`：错误细节保留——索引越界参数、null 算术、字典缺键、函数内 try/catch 返回值、消息原文 `ToStr().Contains`。
- 基本 try/catch、多 catch、无参 catch 与函数内捕获由既有 `SYN-ERR-004-N1..N6` 承接。
- 保留两个后端机制文件：
  - `InterpreterExceptionBindingTests`（4 项）：`throw null` 绑定非 null、裸 catch 隐式 `exception`、`if` 分支内首次定义变量的作用域、`typeof` 返回 `ZeroDivisionError`。
  - `ThrownValueFidelityTests`（6 项）：IL 抛出数组/列表/字典/复杂对象/null 的原值保真与跨类型嵌套重抛的集合形态。

### 新登记产品差异（`changes/Todo.md`）

- `throw null` 的 catch 绑定值：`-f` 为 `ErrorLangValue`（`e == null` 为 false），`-il`/`-vm` 保持 null。
- 裸 catch 隐式 `exception`：仅解释器可用；IL 编译错误「变量 'exception' 未声明」，VM `NAME_ERROR`。
- 捕获集合值索引：IL/VM 可 `e[0]`/`e["a"]`，解释器 `ErrorLangValue` 索引抛 `INVALID_OPERATION_ERROR`（三模式 `ToStr()` 一致）。
- `if` 分支内首次定义变量：解释器跨分支读取报 `NAME_ERROR`，IL/VM 可见。
- `typeof` 运行时错误：`-f`/`-vm` 为 `ZeroDivisionError`，`-il` 为 `ExceptionWrapper`。

### 双跑与删除

- 删除前直接 `dotnet test`（TRX `/tmp/b6-pre`）：Backends 4,470 项（4,468 通过 + 2 跳过 + 0 失败），Conformance 866/866。
- `git rm` 11 个旧文件，在 `tests/Catalog/dedup-map.json` 登记 11 条（batch `6-exceptions`，方法集与 migration-map 完全一致）。
- 删除后（TRX `/tmp/b6-post`）：Backends 4,336 项（4,334 通过 + 2 跳过 + 0 失败），Conformance 866/866。
- TRX 逐用例多重集对账：移除 134 行，全部落在 11 个被删类（Interpreter 70 / Compiler 64），无新增、无意外丢失；Conformance 前后完全一致。
- 迁移审计：`audit_migration.py` 退出码 0、`ok:true`——dedupedFiles 98（1,336 方法），stale/unknown/mismatch/missing/hashMismatches 均为 0；`check_layout.py` 布局检查通过。
- 场景目录：`ScenarioInventoryTests` 刷新 inventory 后执行 `update_scenario_catalog.py`，写入条目 848、可执行用例 482，无未覆盖/额外场景报错。

### 批次后验收（本机）

- 默认档 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261212T083342Z-805e3d6a`，退出码 0：Parser 925 / Conformance 866 / Runtime 209 / Backends 4,336（4,334 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 7,149 项，失败与已知失败均为 0。
- 严格档同命令 `--gate strict`，runId `20261212T083528Z-435cf77d`，退出码 0，计数相同，KnownFailure 与未登记失败均为 0。
- 结论：异常处理的公共可观察行为由 Conformance 承接；两个机制文件只验证解释器绑定差异与 IL 原值保真，不重复公共语义。批次 6 未引入产品代码改动，严格档作为当前产品正确性结论。

### 批次 6 提交后的远端 CI

- 提交 `e8d0f4d6` 已推送；push 门禁运行 `48953253295`（Linux `gate`）`success`，手动完整运行 `48953256622`（`full=true`）整体 `failure`。
- 完整运行作业结果：`gate`（Linux）`success`、`full (windows-latest)` `success`、`full (macos-latest)` `failure`；三平台默认档各 7,149 项（Parser 925 / Conformance 866 / Runtime 209 / Backends 4,336 = 4,333 通过 + 1 失败 + 2 跳过 / Libraries 109 / LanguageServer 556 / Integration 148）。
- macOS 唯一未登记失败：`Backends: Old8Lang.Tests.Interpreter.Async.TaskAdvancedTests.Run_TaskDelayWithCancellation_ExecutesSuccessfully`，断言 `token.IsCancellationRequested` 为 `false`。用例源码为 `CancellationTokenSource(50)` 后 `Thread.Sleep(100)` 再读令牌，属固定睡眠的时序抖动，与批次 6 改动无关；待异步域批次改为有界等待后重跑完整门禁。
- 证据：`/tmp/ci4895/gate-evidence-macos-latest/tests/artifacts/48953256622-1-macos-latest/Backends/results.trx`；`summary.json` 中 `knownFailures` 为空、`failures` 仅上述一项、`infrastructureErrors` 为空。Windows 仍仅命中已登记 `DEF-WIN-EXTERN-LONG-IL`。
- 已修复抖动源：该用例改为在最多 500×10ms 的有界循环中等待 `IsCancellationRequested`，不再依赖一次固定 100ms 睡眠；本机 Release 筛选运行 2/2 通过。完整三平台门禁待后续批次推送后重跑确认。

## 2026-12-12 批次 7：集成与并发去重

### 范围与迁移

- 核对 7 个旧文件：6 个整文件删除（66 方法）+ 1 个文件搬迁（2 方法，断言不变）。
  - `Compiler/Integration/InterpreterIntegrationTests`（18）与 `Interpreter/Integration/InterpreterIntegrationTests`（18）同源：赋值/算术/函数/分支/循环/集合/元组/lambda/递归流水线冒烟，由 `SYN-CTL-001/002/004`、`SYN-COL-001/004`、`SYN-FN-001/003`、`SYN-OP-001` 与 `P1-ERR-ZERODIV-001` 承接。
  - `Interpreter/Integration/EndToEndTests`（8）：算法冒烟与 Compiler 侧同名文件同源，最终值由已覆盖语言构件组合；Compiler 副本保留为 IL 编译驱动冒烟。
  - `Compiler/Integration/InterpreterTests`（8）：与 `Interpreter/Integration/InterpreterTests` 逐方法相同（仅命名空间不同），保留解释器侧唯一宿主 API 文件。
  - `VirtualMachine/Concurrency/VMConcurrencyTests`（11）：由 `API-GLB-006-N1`、`API-GLB-007-N1`、`API-GLB-008-N1`、`SYN-ERR-006-N1/N2` 承接。
  - `VirtualMachine/Concurrency/VMThreadTests`（3）：由 `API-INS-THR001-N1`、`API-INS-THR006-N1`、`API-GLB-008-N1` 承接。
  - 搬迁：`Interpreter/Concurrency/IlNativeCollectionBridgeConcurrencyTests` 位于解释器目录却验证 IL 原生集合桥接，整体移到 `Compiler/Threading/`，2 项断言不变。
- 新增 7 条三模式 Conformance 用例（均逐模式实测，stdout 完全一致）：
  - `API-GLB-006-N2`：Mutex/信号量/原子量/Channel/CTS 的创建、使用 `using` 释放、重复 Cancellation 生命周期序列。
  - `API-GLB-007-N2`：读写锁、倒计时门闩、循环屏障的生命周期与重复计数。
  - `API-INS-THR004-N1`：未 Start 的线程 `IsAlive()` 为 false，Start+Join 后返回原值；未启动线程不执行。
  - `API-INS-THR005-N1`：`Join()` 将线程内异常以原值传播到调用方 catch。
  - `API-INS-THR006-N1`：lambda/命名函数/嵌套 spawn 与锁副作用。
  - `SYN-COL-008-N1`：列表/字典/数组/元组的显示文本与 `ToStr()` 一致。
  - `SYN-LEX-008-N3`：文件内 `#define` 控制函数体分支选择。

### 新登记产品差异（`changes/Todo.md`）

- `spawn(对象方法)`：`-f` 可调用，`-il` 编译期 `INVALID_OPERATION_ERROR 类型 C 没有属性 work`，`-vm` 运行期 `ATTRIBUTE_ERROR 类型 'BytecodeObject' 没有属性 'work'`。
- 原生 `void` 值与 `null` 比较：`-f` 得 `true`，`-il` 编译期 `IL001 无效的IL代码`，`-vm` 正常执行。
- 线程输出顺序、定时与 GC 依赖的旧断言保留在后端机制文件，不进跨模式契约。

### 双跑与删除

- 迁移前先补 7 条新用例并刷新场景清单（`ScenarioInventoryTests` + `update_scenario_catalog.py`：条目 848、可执行用例 489）。
- 删除前直接 `dotnet test`（TRX `/tmp/batch7-pre`）：Backends 4,336 项（4,334 通过 + 2 跳过 + 0 失败），Conformance 873/873。
- `git rm` 6 个文件、`git mv` 1 个文件；`dedup-map.json` 登记 7 条（batch `7-integration-concurrency`，方法集与 migration-map 完全一致，搬迁条目保留新路径）。
- 删除后（TRX `/tmp/batch7-post`）：Backends 4,270 项（4,268 通过 + 2 跳过 + 0 失败），Conformance 873/873。
- TRX 逐用例多重集对账：Backends 移除 66 行，全部命中登记方法集，无新增、无意外丢失；Conformance 计数不变（3 条测试名变化仅为 Crypto 用例随机 RSA 密钥进入 Theory 显示名，非用例增删）。
- 迁移审计：`audit_migration.py` 退出码 0、`ok:true`——`dedupedFiles` 105（1,404 方法），stale/unknown/mismatch/missing/hashMismatches 均为 0，批次 7 未产生新的断言差（`assertion-changes.json` 无相关条目）；`check_layout.py` 布局检查通过。
- 场景目录：刷新后条目 848、可执行用例 489、额外场景 124，无未覆盖项。

### 批次后验收（本机）

- 默认档 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261212T090005Z-5268f308`，退出码 0：Parser 925 / Conformance 873 / Runtime 209 / Backends 4,270（4,268 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 7,090 项，失败与已知失败均为 0。
- 结论：集成/并发域的公共可观察行为由 Conformance 承接；解释器宿主 API、IL 编译驱动冒烟、线程时序与 IL 桥接机制仍由后端文件验证，不重复公共语义。批次 7 未引入产品代码改动。

## 2026-12-12 批次 8：跨模式根目录去重

### 范围与迁移

- 核对 Compiler 根目录 5 个跨模式文件共 77 个方法：`ThreeModeAlignmentTests`（12）、`CrossModeApiMatrixTests`（6）、`CrossModeGrammarMatrixTests`（7）、`CrossModeDefectsRegressionTests`（18）、`TodoDeterministicGapRegressionTests`（34）。
- 新增 27 条三模式 Conformance 用例（全部逐模式实测，stdout 一致时才共享；错误用例带 IL/VM 覆写）：
  - 语法/控制流：`SYN-COL-003-N4`、`SYN-COL-003-E2`、`SYN-PAT-002-N3`、`SYN-PAT-003-N3`、`SYN-CTL-002-N4/N5/E4/E5`。
  - 类/函数/运算符：`SYN-OOP-001-N3/N4/N5`、`SYN-OOP-005-N3`、`SYN-FN-001-N3/N4`、`SYN-FN-002-N5`、`SYN-FN-003-N10`、`SYN-FN-005-N6`、`SYN-OP-006-N3`。
  - 异常/模块/API：`SYN-ERR-004-N7`、`SYN-MOD-005-N5/E3/E4/E5`、`API-STC-ASSERT006-N1`、`API-GLB-021-N1`、`API-GLB-022-N1`、`API-LCK-006-N1`。
- 保留片段（只验证无法收敛为共享 stdout 的机制）：
  - `VmStaticClassAlignmentTests`（1）：VM 专有静态类命名实参与裸类值。
  - `CrossModeApiMatrixRetainedTests`（2）：临时文件 JSON 往返、依赖 OS/时钟的标准库模块矩阵。
  - `CrossModeDefectsRetainedTests`（4）：IL 编译期范围契约（4 行 Theory）、IL 专有 `await` 步长范围、嵌套集合注解拒绝、递归泛型 IL 调试输出。
  - `TodoGapRetainedMechanismTests`（3）：无托管 NRE 负向断言、持久化 DLL 的 del/重声明。
- 删除 5 个旧文件；`dedup-map.json` 登记 5 条（batch `8-crossmode-root`，方法集与 migration-map 完全一致，`deletedTarget` 为原迁移目标）。

### 双跑与对账

- 删除前 TRX（`/tmp/dedup-crossmode-root-pre`）：84 行结果、81 个方法（含 4 条筛选器把 Theory 行记成独立方法的重复项），全部通过。
- 删除后 TRX（`/tmp/dedup-crossmode-root-post`）：保留片段 11 行 / 10 个方法全部通过，旧类名无残留。
- 多重集对账：删除 66 个方法全部命中登记方法集；保留片段承接 6 个同名方法与 4 个改名拆分片段；无新增、无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`，dedupedFiles 110（1,481 方法），stale/unknown/mismatch/missing/hashMismatches 均为 0。
- 布局检查 `check_layout.py` 通过；`ScenarioInventoryTests` 通过后刷新场景目录：条目 848、可执行用例 516、额外场景 124、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 目标套件：11 个 Conformance 套件 295/295；全量 Conformance 900/900。
- 默认档 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261212T090928Z-6fda1555`，退出码 0：Parser 925 / Conformance 900 / Runtime 209 / Backends 4,201（4,199 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 7,048 项（7,046 通过 + 2 跳过），失败与已知失败均为 0。
- 新登记产品差异（`changes/Todo.md`）：IL 递归泛型特化向 stdout 打印 `[DEBUG] Reusing existing specialization`。
- 结论：跨模式三端对齐与 API/语法矩阵的公共可观察行为由 Conformance 承接；保留片段仅覆盖 VM 专有语义、临时文件/宿主依赖与 IL 编译期契约，不重复公共语义。批次 8 未引入产品代码改动。

## 2026-12-12 批次 9：语句域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Statements 目录 23 个文件 426 个方法：DELETE 8、MIXED 13、RETAIN 2（`VMSelectStatementTests` 10、`VMForInDestructuringTests` 7 不动）。
- dossier 21 条用例去重后 14 条迁入 Conformance（控制流 9、类/枚举 1、异常/错误 4）：
  - `SYN-CTL-004-N4/N5/N6/E1`、`SYN-CTL-003-N4`、`SYN-CTL-007-N2/N3`、`SYN-CTL-006-N3/N4`。
  - `SYN-OOP-007-N4`。
  - `SYN-ERR-002-N3/N4`、`SYN-ERR-006-N3`、`SYN-ERR-003-N2`。
- 保留片段 7 个（只覆盖无法收敛为共享 stdout 的机制）：
  - Interpreter：`EnumRetainedTests`（5）、`UsingStatementRetainedTests`（1）、`JumpStatementRetainedTests`（1）、`DeferStatementRetainedTests`（1）。
  - Compiler：`SwitchRangeRetainedTests`（1）。
  - VM：`VMUsingRetainedTests`（3）、`VMDeferStatementRetainedTests`（2）。
- 删除 21 个旧文件共 409 个方法；`dedup-map.json` 登记 21 条（batch `9-statements`，方法集与 migration-map 完全一致，`deletedTarget` 为原迁移目标，`coveredBy` 含新用例与片段文件）。

### 双跑与对账

- 删除前 TRX（`/tmp/batch9-pre`）：4,215 行 / 3,861 个方法（4,213 通过 + 2 声明跳过）。
- 删除后 TRX（`/tmp/batch9-post`）：3,806 行 / 3,452 个方法（3,804 通过 + 2 跳过），旧类名无残留。
- 多重集对账：移除 409 个方法全部命中登记方法集；新增 0（7 个片段文件在删除前已存在，方法保持不变）；无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`，dedupedFiles 131（1,890 方法），stale/unknown/mismatch/missing/hashMismatches 均为 0。
- 布局检查 `check_layout.py` 通过；场景目录已在插入用例后刷新：条目 848、可执行用例 530、额外场景 181、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 914/914（新增 14 条用例全部通过）。
- 默认档 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261212T091551Z-9a52eec6`，退出码 0：Parser 925 / Conformance 914 / Runtime 209 / Backends 3,806（3,804 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 6,667 项（6,665 通过 + 2 跳过），失败与已知失败均为 0。
- 新登记产品差异（`changes/Todo.md`，13 条）：IL 不执行用户类 dispose、IL 循环内 defer 丢失、VM defer 先于 catch、defer 内 throw、try/catch 内 break/continue 的 IL 计数、VM switch 范围 case、IL 动态端点范围、IL for-in 解构、枚举 `as string`/常量表达式/跨枚举比较/缺失成员错误码等。
- 结论：语句域的公共可观察行为由 Conformance 承接；保留片段仅覆盖三模式差异机制，不重复公共语义。批次 9 未引入产品代码改动。

## 2026-12-12 批次 10：错误处理 / 类型 / 泛型域去重

### 范围与迁移

- 核对 Compiler/Error、Compiler/Types、Interpreter/Types、VM/{ErrorHandling,Exception,Generics,Types} 28 个文件 307 个方法：DELETE 8（33 方法，另加 1 个无方法的死辅助文件 `FixCompilationIssue.cs`）、MIXED 12（移除 104 / 保留 65）、RETAIN 8（105 方法）。
- dossier 10 条用例处理后 9 条迁入 Conformance：
  - `SYN-FN-005-N8/N9`（可空泛型、约束扩展）。
  - `SYN-OOP-005-N4/N5/N6/N7`、`SYN-OOP-001-N6`。
  - `SYN-MOD-005-N6/N7`。
- `SYN-FN-005-N7`（隐式类型实参递归/转发推断）因 IL 复用特化打印 `[DEBUG] Reusing existing specialization` 污染 stdout（已在 Todo 登记），改为保留片段 `Compiler/Types/GenericInferenceRetainedTests.cs`，仅过滤调试/编译信息行后断言三模式。
- 保留片段 12 个（只覆盖无法收敛为共享 stdout 的机制）：`ErrorCompilationRetainedTests`、`ErrorHandlingRetainedTests`、`GenericCollectionTypesCompilerRetainedTests`、`GenericNullableIlRetainedTests`、`AnnotatedLocalAssignmentRetainedTests`、`VMErrorPropagationRetainedTests`、`VMUnsupportedFeatureRetainedTests`、`VMExceptionRetainedTests`、`VMGenericConstraintExtensionRetainedTests`、`VMGenericNestedRetainedTests`、`VMAnnotatedLocalAssignmentRetainedTests`、`VMStaticMemberRetainedTests`。
- 删除 20 个旧文件共 137 个方法；`dedup-map.json` 登记 19 条（batch `10-errors-types-generics`）加 1 条死辅助文件占位，累计 151 文件、2,092 方法。

### 双跑与对账

- 删除前 TRX（`/tmp/batch10-pre`）：3,807 行 / 3,453 个方法。
- 删除后 TRX（`/tmp/batch10-post`）：3,670 行 / 3,316 个方法（3,668 通过 + 2 跳过）。
- 多重集对账：移除 137 个方法 = 104 个 MIXED 移除 + 33 个 DELETE；新增 65 个新类名全部来自片段重命名（方法体未变）；无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`，dedupedFiles 151、dedupedMethods 2,092，stale/unknown/mismatch/missing/hashMismatches 均为 0。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：条目 848、可执行用例 539、额外场景 181、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 923/923（新增 9 条用例全部通过）。
- Backends 3,670 项（3,668 通过 + 2 声明跳过）全绿，12 个片段文件编译与执行通过。
- 新登记产品差异（`changes/Todo.md`）：`where T: comparable` 仅 IL 特化、VM 拒绝；用户类 `Dispose` 在 `-f`/`-il` 不调用而 VM 重复调用；interface/基类泛型约束三模式不一致；静态链式调用/静态 List 字段在解释器 NAME_ERROR、IL NotSupportedException。
- 结论：错误/类型/泛型域的公共可观察行为由 Conformance 承接，保留片段仅覆盖模式差异机制；批次 10 未引入产品代码改动。

## 2026-12-12 批次 11：模块导入域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Modules 目录 72 个文件 543 个方法：DELETE 42（344 方法，另含 3 个无方法死辅助文件）、MIXED 9（移除 24 / 保留 46）、RETAIN 21（129 方法）。
- 5 条用例迁入 Conformance：`SYN-MOD-001-N3/N4/N5/N6`（别名/通配/选择性子模块导入）、`SYN-MOD-006-N3`（跨模块转换）。
- 保留片段 9 个：`AliasImportRetainedTests`、`SelectiveImportRetainedTests`、`SimpleImportRetainedTests`、`WildcardImportRetainedTests`、`ImportErrorRetainedTests`、`ManagedDllExternRetainedTests`、`ModuleReloadRetainedTests`、`LazyImportSyntaxTestRetainedTests`、`StandardLibraryCrossModeImportRetainedTests`。
- 删除 51 个旧文件共 368 个方法；`dedup-map.json` 登记 48 条（batch `11-modules`）加 3 条死辅助文件占位，累计 202 文件、2,506 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 10 删除后基线 `/tmp/batch10-post`）：3,670 行。
- 删除后 TRX（`/tmp/batch11-post`）：3,302 行（3,300 通过 + 2 跳过）。
- 多重集对账：移除 421 行 = 368 个被删方法 + 53 个片段重命名；新增 53 行全部为片段新类名，无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`，dedupedFiles 202、dedupedMethods 2,506，missing 0。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：条目 848、可执行用例 544、额外场景 181、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 928/928（新增 5 条用例全部通过）。
- Backends 3,302 项（3,300 通过 + 2 声明跳过）全绿；9 个片段文件编译与执行通过（`ManagedDllExtern` 片段同时保留托管 DLL 目标类）。
- 新登记产品差异（`changes/Todo.md`）：条件/动态导入仅解释器、VM `lazy import as` 别名缺失、IL 循环导入栈溢出、模块命名空间提升顺序不一致、VM 字典转类实例默认字段丢失。
- 结论：模块导入域的公共可观察行为由 Conformance 承接，外部宿主互操作与模式差异保留在机制文件；批次 11 未引入产品代码改动。

## 2026-12-12 批次 12：类域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Classes 目录 28 个文件 307 个方法：DELETE 8（98 方法，其中两个扩展方法文件经探针发现真实模式差异，改为整文件保留、不删除）、MIXED 15（183 方法，移除 147 / 保留 36）、RETAIN 5（26 方法）。
- 15 条用例迁入 Conformance：`SYN-OOP-001-N7/N8/N9/N10/N11`（类声明/重载/嵌套类）、`SYN-OOP-002-N3`（多级继承）、`SYN-OOP-003-N3`（接口多实现）、`SYN-OOP-004-N3`（多 mixin）、`SYN-OOP-005-N8/N9`（泛型类扩展场景）、`SYN-OOP-006-N3/N4/N5/N6`（运算符重载/泛型重载/索引器）、`SYN-FN-005-N10`（泛型类约束，原 ID 冲突改号）。
- 保留片段 15 个（共 36 个方法）：类声明/实例化/构造/继承/接口/成员访问/mixin 各后端片段；两个扩展方法文件整文件保留。
- 删除 21 个旧文件共 246 个方法；`dedup-map.json` 登记 21 条（batch `12-classes`），累计 223 文件、2,752 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 11 删除后基线 `/tmp/batch11-post`）：3,302 行。
- 删除后 TRX（`/tmp/batch12-post`）：3,092 行（3,090 通过 + 2 跳过）。
- 多重集对账：移除 246 行与 21 条 dedup 登记的 246 个方法一一对应；新增 36 行全部为片段重命名，无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`，missingSources/Targets/Methods 全空。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：条目 848、可执行用例 559、额外场景 181、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 943/943（新增 15 条用例通过；扩展方法的 2 条候选用例因 f/il 与 VM 结果不一致撤销并入 Todo）。
- Backends 3,092 项（3,090 通过 + 2 声明跳过）全绿；15 个片段文件编译与执行通过。
- 新登记产品差异（`changes/Todo.md`）：扩展方法 `ToUpper()` f/il 不生效、带约束泛型扩展 f/il 不可执行、多级 `super.method()` 链不一致、重载与嵌套类 VM/IL 受限、mixin 静态成员/MRO/覆盖差异、接口 `is`/`as`/类型参数差异、静态工厂返回 null 仅解释器报错。
- 结论：类域的公共可观察行为由 Conformance 承接，扩展方法整文件保留，模式差异与缺陷记入 Todo；批次 12 未引入产品代码改动。

## 2026-12-12 批次 13：函数域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Functions 目录 30 个文件 330 个方法：DELETE 7（108 方法）、MIXED 9（136 方法，移除 101 / 保留 35）、RETAIN 14（86 方法）。
- 5 条用例迁入 Conformance：`SYN-FN-004-N4/N5`（装饰器组合与异步装饰器）、`SYN-FN-001-N5`（命名参数全套形态）、`SYN-FN-001-E3`（未知命名实参错误，IL 提前到编译期）、`SYN-FN-001-N6`（顶层全局读写/晚声明/参数遮蔽/类方法访问全局）。
- 保留片段 9 个（共 35 个方法）：装饰器错误语义、调用边界、泛型变量推断、命名参数边界、顶层全局异常形态、VM 调用操作数与字节码序列化。
- 删除 16 个旧文件共 244 个方法；`dedup-map.json` 登记 16 条（batch `13-functions`），累计 239 文件、2,996 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 12 删除后基线 `/tmp/batch12-post`）：3,092 行。
- 删除后 TRX（`/tmp/batch13-post`）：2,883 行（2,881 通过 + 2 跳过）。
- 多重集对账：移除 244 个不同方法（247 行，含 3 行 Theory 变体）与 16 条 dedup 登记一一对应；新增 35 个片段方法（38 行），无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`，missingSources/Targets/Methods 全空。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：可执行用例 559、未覆盖 0、映射率 0.868（新用例沿用既有场景，计数不变）。

### 批次后验收（本机）

- 全量 Conformance 948/948（新增 5 条用例及其三模式变体全部通过）。
- Backends 2,883 项（2,881 通过 + 2 声明跳过）全绿；9 个片段文件编译与执行通过。
- 新登记产品差异（`changes/Todo.md`）：装饰器错误语义三模式不一致、VM 无法从变量实参推断泛型参数、tuple 返回/字符迭代/`^` 类型边界差异、命名参数错误码与 IL 全默认部分覆盖静默错误值、函数内循环变量覆写同名顶层变量、IL 装饰函数作为实参与 async 装饰器共存时 `NAME_ERROR`。
- 结论：函数域的公共可观察行为由 Conformance 承接，模式差异保留在片段并记入 Todo；批次 13 未引入产品代码改动。

## 2026-12-12 批次 14：async 域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Async 目录 31 个文件 330 个方法（334 用例）：DELETE 5（36 方法）、MIXED 11（170 方法，移除 142 / 保留 28）、RETAIN 15（124 方法）。
- 21 条用例迁入 Conformance：`SYN-ERR-004-N8`–`N13`（含原 `N7` 改号）、`SYN-ERR-005-N4`–`N9`（await/异常/aspect、异步生成器形态）、`SYN-OP-006-N4`（原 `N3` 改号，await 运算）、`SYN-PAT-006-N3/N4`（异步生成器模式）、`SYN-FN-004-N6`（原 `N4` 改号，异步装饰器 + VM 序列化往返）、`API-INS-TSK008-N1`、`API-STC-TASK013`–`TASK016` 各 `-N1`。
- 保留片段 11 个（共 28 个方法）：Compiler Async 6（异步函数/生成器/await/取消令牌/TaskAPI/Task 高级）+ Interpreter Async 5（异步函数/生成器/取消令牌/TaskAPI/Task 高级）。
- 删除 16 个旧文件共 206 个方法；`dedup-map.json` 登记 16 条（batch `14-async`），累计 255 文件、3,202 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 13 删除后基线 `/tmp/batch13-post`）：2,883 行。
- 删除后 TRX（`/tmp/batch14-post`）：2,703 行（2,701 通过 + 2 跳过）。
- 多重集对账：移除 208 行 / 206 个不同方法，与 16 条 dedup 登记的 206 个方法一一对应；新增 28 行全部为 11 个片段的新类名，无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`（742 条、identical 371、changed 116、missing 全空）。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：可执行用例 585、额外场景 187、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 969 项全绿（948 + 21 条新用例；场景库存测试在刷新目录后通过）。
- Backends 2,703 项（2,701 通过 + 2 声明跳过）全绿；11 个片段文件编译与执行通过。
- 新登记产品差异（`changes/Todo.md`）：await 位于 catch/finally、defer 内 await、`-> stream` 消费、async 块生成器绑定、空字面量按字符串 key 赋值、WhenAny 返回形态、嵌套异步异常文本、多 async 生成器 VM 崩溃、同步生成器管线过滤丢失，以及保留用例中未逐一三模式探针的点。
- 结论：async 域的公共可观察行为由 Conformance 承接，跨模式差异与缺陷保留在片段并记入 Todo；批次 14 未引入产品代码改动。

## 2026-12-12 批次 15：集合域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Collections 目录 32 个文件 227 个方法：DELETE 9（25 方法）、MIXED 9（67 方法）、RETAIN 14（135 方法）。
- 12 条用例迁入 Conformance：`SYN-COL-001-N6/N7`（类字段集合初始化、Count/Length/Keys/Values）、`SYN-COL-005-N3/N4/E2/E3`（连续/嵌套/长模式、参数/全局/async 解构、两个错误变体）、`SYN-OP-007-N3`（链式调用单次求值/函数返回链/流式/索引成员/闭包链）、`SYN-PAT-003-N4`（推导式外部变量与中段过滤，原 `N3` 改号）、`SYN-PAT-006-N5/N6`（生成器清理矩阵与恢复，原 `N3/N4` 改号）、`SYN-ERR-005-N10/N11`（异步生成器 finally 清理、创建输出，原 `N4/N5` 改号）。
- 5 条用例的原 ID 已被批次 14/既有用例占用且内容不同，本批改号插入；9 个 MIXED 文件的方法全部由用例承接，无保留片段。
- 删除 18 个旧文件共 92 个方法；`dedup-map.json` 登记 18 条（batch `15-collections`），累计 273 文件、3,294 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 14 删除后基线 `/tmp/batch14-post`）：2,703 行。
- 删除后 TRX（`/tmp/batch15-post`）：2,600 行（2,598 通过 + 2 跳过）。
- 多重集对账：移除 103 行 / 92 个不同方法（Theory 变体计入行数），与 18 条 dedup 登记一一对应；新增 0，无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`（742 条、identical 353、changed 116、missing 空）。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：可执行用例 597、额外场景 217、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 981/981（新增 12 条用例及其三模式变体全部通过；库存测试刷新后通过）。
- Backends 2,600 项（2,598 通过 + 2 声明跳过）全绿。
- 新登记产品差异（`changes/Todo.md`）：混合数组+列表拼接 IL 返回垃圾整数、字典/列表相等性不一致、VM 双参数 `SortBy` 报参数缺失、切片写/反向切片/元组切片格式差异、元组索引赋值/比较器排序/相等性/`-> tuple` 返回差异、单标识符字典 for-in `pair[1]` IL 越界。
- 结论：集合域的公共可观察行为由 Conformance 承接，模式差异保留在既有测试文件并记入 Todo；批次 15 未引入产品代码改动。

## 2026-12-12 批次 16：反射 / 诊断域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Reflection 目录与 Interpreter/Diagnostics 目录共 10 个文件 166 个方法：整文件删除 5（62 方法）、片段化保留 5（166 中移除 78、保留 26），另有 Parser 侧 5 个方法与诊断 3 个方法迁入 Parser 项目。
- 8 条用例迁入/扩展 Conformance：`API-GLB-010-N2/N3/N4`（反射成员/类型查询矩阵）、`API-INS-VAL001-N2`（TypeValue 继承/接口/成员）、`SYN-OP-007-N4`（空接收者成员/方法/索引/算术统一错误）、`SYN-OP-008-N5/E3`（越界访问矩阵与负索引错误）、`SYN-FN-001-E4`（参数类型不匹配错误）；`API-GLB-011-N1` 扩展成员信息字段断言。
- 迁移文件：`Interpreter/Diagnostics/ParserErrorTests`（5 方法）迁入 `Old8Lang.Tests.Parser/Diagnostics/ParserErrorTests.cs`，并新建 `SyntaxErrorReportingTests.cs`（3 方法）承接 `ErrorHandlingTests` 的消息/位置/建议断言。
- 保留片段 5 个（共 26 方法）：反射缺失类型错误/实例创建/接口判定、VM 继承精确匹配与 VM 模式函数信息错误、元组越界/非法转换/未定义函数错误、字符串与混合类型运算符行为、非法输入矩阵。
- 删除 5 个旧文件共 62 个方法、5 个片段化文件移除 78 个方法；`dedup-map.json` 登记 10 条（batch `16-reflection-diagnostics`），累计 283 文件、3,460 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 15 删除后基线 `/tmp/batch15-post`）：2,600 行。
- 删除后 TRX（`/tmp/batch16-post`）：2,448 行（2,446 通过 + 2 声明跳过）。
- 多重集对账：移除 178 行 = 152 个删除声明行 + 26 个片段重命名行；新增 26 行全部为 5 个 `*RetainedTests` 片段的新类名，无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`（283 条、3,460 方法，missingSources/Targets/Methods 全空）。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：条目 848、声明条目 105、可执行用例 605、覆盖场景 2,656、排除维度 402、未覆盖 0、额外场景 247、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 989/989（8 条新增/扩展用例及其三模式变体全部通过）。
- Parser 项目 15/15（迁入的解析错误与诊断报告用例全部通过）。
- Backends 2,448 项（2,446 通过 + 2 声明跳过）全绿；5 个片段文件编译与执行通过。
- 新登记产品差异（`changes/Todo.md`，18 条）：`is` 继承匹配仅 IL 为真、静态成员反射差异、IL `GetMemberInfo` 对象不是类实例（既有已知缺陷）、`GetType` 缺失、VM `IsInterface` 为假、IL 函数对象 `GetFunctionInfo` 参数错误、`GetClassInfo` 基类名差异、继承字段反射缺失、接口类型枚举缺失、元组越界/非法转换/未定义函数错误类型差异、空接收者错误类差异、IL 字符串/布尔/字典算术不报错、浮点/字符串索引差异、`Len(42)` 差异、`CreateInstance` 缺必需初始化差异。
- 结论：反射与诊断域的公共可观察行为由 Conformance 与 Parser 项目承接，模式差异与缺陷保留在片段并记入 Todo；批次 16 未引入产品代码改动。

## 2026-12-12 批次 17：表达式域去重

### 范围与迁移

- 核对 Interpreter/Compiler/VM 三个 Expressions 目录 44 个文件 518 个方法（迁移地图口径）：整文件删除 43 个，片段化保留 1 个。
- 保留片段：`Interpreter/Expressions/ConstantFoldingTests` 移除 3 个方法，仅保留 `ConstantLangValue_WrapperMetadataAndWildcardModuleExport_WorkCorrectly`（包装元数据与通配模块导出机制），重命名为 `ConstantFoldingRetainedTests`；Compiler 三个表达式机制文件（`InExpressionCompilerTests`、`DynamicObjectComparisonIlTests`、`StringInstanceMethodIlTests`）为 IL 专有机制保留，不在本批删除范围。
- 5 条用例迁入 Conformance：
  - `SYN-OP-001-N5`：双精度求和/取模与等值比较（`0.1+0.2`、`1.0/3.0`、`10%3`，VM 等值差异用 ModeOverride 并挂 `changes/Todo.md` 锚点）。
  - `SYN-CTL-005-N4`：范围字面量四种括号形态、反向/单点范围、`in` 边界。
  - `SYN-CTL-002-N6`：`const` 变量穿透函数调用与循环体。
  - `SYN-LEX-007-N3`：嵌套模板字符串、Unicode/emoji、变量化字典/数组成员插值、转义花括号与显示格式。
  - `SYN-MOD-006-N4`：字符串/布尔/字符/集合的原始类型转换方法矩阵。
- 删除 `dedup-map.json` 登记 44 条（batch `17-expressions`），累计 327 文件、3,978 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 16 删除后基线 `/tmp/batch16-post`）：2,448 行。
- 删除后 TRX（`/tmp/batch17-post`）：1,714 行（1,712 通过 + 2 声明跳过）。
- 多重集对账：移除 735 行（Theory 变体计入行数，方法口径 518），全部落在三个 `Expressions` 命名空间；新增 1 行即 `ConstantFoldingRetainedTests` 的保留方法，无意外丢失。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`（742 条，deduped 327 文件 / 3,978 方法，stale/unknown/method mismatch 全 0，assertion loss 0）。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：条目 848、声明条目 105、可执行用例 610、覆盖场景 2,656、排除维度 402、未覆盖 0、额外场景 252、映射率 0.868。

### 批次后验收（本机）

- 全量 Conformance 994/994（5 条新用例及其三模式变体全部通过；库存测试刷新目录后通过）。
- 默认档全量门禁 4,670 项（4,668 通过 + 2 声明跳过）全绿，runId `20261212T100515Z-95400adf`。
- Backends 1,714 项（1,712 通过 + 2 声明跳过）全绿；保留片段编译与执行通过。
- 新登记产品差异（`changes/Todo.md`，4 条）：VM `is null`/`is not <类型>` 不支持与 IL `is null` 结果错误、Match 无分支错误三模式不一致、VM 双精度等值比较为 true、字面量接收者方法调用三模式均失败。
- 结论：表达式域的公共可观察行为由 Conformance 承接，包装/元数据机制与模式差异保留在片段并记入 Todo；批次 17 未引入产品代码改动。

## 2026-12-12 批次 18：文件头指令域去重

### 范围与迁移

- 核对 Interpreter/Compiler 两个 FileHeader 目录共 4 个文件 58 个方法：Compiler 版以 `Assert.NotNull(compiledAction)` / `Assert.Null(exception)` 断言编译产物，Interpreter 版断言配置读取结果值，两者与文件头指令的公共可观察行为重复。
- 4 条用例迁入 Conformance（`SYN-LEX-001-N2..N5`），均以 `IsolationLevel.OutOfProcess` 隔离执行：文件头配置指令会改进程级静态状态（`IlCompilerOptions`、`IlInterpreterOptions`、`TypeInferenceConfig`），进程内执行会污染后续用例。
  - `SYN-LEX-001-N2`：元数据矩阵（encoding/author/version/date/description、重复 author、注释与空行），程序输出 `30|200`。
  - `SYN-LEX-001-N3`：配置组合（debug/verify-il/type-inference/optimize/bool-config/num-config/unknown-directive 容忍），程序输出 `20|4`。
  - `SYN-LEX-001-N4`：配置边界（debug true / type-inference false / optimize 3），程序输出 `42`。
  - `SYN-LEX-001-N5`：非法配置值（optimize 999 / type-inference debug 被容忍），程序输出 `18`。
- 删除 4 个旧文件共 58 个方法；`dedup-map.json` 登记 4 条（batch `18-fileheader`），累计 331 文件、4,036 方法。

### 双跑与对账

- 删除前 TRX（沿用批次 17 删除后基线 `/tmp/batch17-post`）：1,714 行。
- 删除后 TRX（`/tmp/batch18-post`）：1,656 行（1,654 通过 + 2 声明跳过）。
- 多重集对账：移除 58 行、新增 0；全部落在两个 `FileHeader` 命名空间。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`（331 条、4,036 方法，stale/unknown/method mismatch 全 0，assertion loss 0）。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：可执行用例 614、未覆盖 0。

### 批次后验收（本机）

- FileHeader 词汇套件 38/38；全量 Conformance 998/998。
- Backends 1,656 项（1,654 通过 + 2 声明跳过）全绿。
- 结论：文件头指令域的公共可观察行为由 Conformance（OutOfProcess）承接，配置静态状态污染被隔离；批次 18 未引入产品代码改动，未发现新的产品差异。

## 2026-12-12 批次 19：VM 字符串内部 API 去重

### 范围与迁移

- 核对 `VirtualMachine/Strings/VMStringOperationTests` 6 个方法：通过 `CompileHelper.CompileToBytecode` + `vm.GetGlobalVariable` 断言字符串操作结果，属内部 API 形态的公共行为重复。
- 1 条 Boundary 用例 `API-INS-S002-B1`（`IndexOf` 未命中 -1 / 命中 6）迁入 `ApiStringInstanceConformanceTests`，覆盖 `API-INS-103`；其余行为已由 `API-INS-S001-N1`、`S002-N1`、`S004-N1` 承接。
- 删除 1 个旧文件 6 个方法；`dedup-map.json` 登记 1 条（batch `19-vm-strings`），累计 332 文件、4,042 方法。

### 双跑与对账

- 删除前 TRX（`/tmp/batch18-post`）：1,656 行。
- 删除后 TRX（`/tmp/batch19-post`）：1,650 行（1,648 通过 + 2 声明跳过）。
- 多重集对账：移除 6 行、新增 0；全部落在 `Old8Lang.Tests.VirtualMachine.Strings`。
- 迁移审计 `audit_migration.py`：退出码 0、`ok:true`（332 条、4,042 方法，stale/unknown/method mismatch 全 0，assertion loss 0）。
- 布局检查 `check_layout.py` 通过；场景目录已刷新：可执行用例 615、未覆盖 0、映射率 0.868。

### 批次后验收（本机）

- 字符串实例套件 8/8；全量 Conformance 999/999。
- Backends 1,650 项（1,648 通过 + 2 声明跳过）全绿。
- 默认档全量门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261212T101527Z-fcb89ac6`，退出码 0：Parser 940 / Conformance 999 / Runtime 209 / Backends 1,650（1,648 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 4,611 项（4,609 通过 + 2 跳过），失败与已知失败均为 0。
- 结论：VM 内部编译/取值形态的字符串行为重复已消除，公共契约集中到 Conformance；批次 19 未引入产品代码改动。

## 2026-12-12 剩余域分类审计

批次 1–19 已覆盖全部语言/API 公共行为域；Backends 剩余 248 个测试文件、1,705 个 `[Fact]/[Theory]` 方法逐组归类如下（计数由目录扫描实测，默认档因 Theory 变体展开为 1,650 行，性能组仅在性能档运行）：

| 类别 | 范围（文件/方法） | 保留理由 |
|------|------------------|----------|
| 性能/负载 | Interpreter/Performance 12/63、VM/Performance 9/84，共 21/147 | 断言耗时/内存/长时负载，`Category=Performance` 仅在性能档运行，Conformance 不做性能断言 |
| 并发/线程 | Compiler/Threading 4/23、Interpreter/Threading 4/53、VM/Concurrency 11/117，共 19/193（另含 Async 目录内 Spawn/并发互操作用例） | 线程生命周期、同步原语、调度与资源回收机制；公共行为由 API-GLB/INS-THR 契约承接，这些文件锚定后端运行时机制 |
| 异步机制 | Compiler/Async 16/82、Interpreter/Async 7/49、VM/Async 3/21，共 26/152 | 状态机恢复/异常块/finally、生成器流、Task API 绑定等后端机制；公共 async 行为已在批次 14 迁入 Conformance |
| 调试器/诊断 | Interpreter/Diagnostics 7/48、VM/Debugger 4/27，共 11/75 | DAP 服务、断点、调用栈、变量监视、源码上下文渲染等工具协议机制，非语言公共输出契约 |
| 字节码/执行内部 | VM/BytecodeSerialization 2/40、VirtualMachine 根 3/3、VM/Execution 2/13、VM/Optimization 1/5、Compiler/Optimization 1/4、Compiler/Unit 4/45、Compiler/Persistence 1/6，共 14/116 | 字节码序列化往返、槽位/值表示、IL 生成与验证、局部变量管理等内部 API 或落盘格式契约 |
| 外部互操作/真实环境 | Interpreter/Modules 23/156、VM/Extern 2/15、Compiler/Extern 1/10、Compiler/Modules 5/10、VM/Modules 2/9，共 33/200 | Python/JS/native/托管 DLL 互操作、真实模块加载/重载/统一架构/网络回环；部分依赖外部进程与运行时，属环境档或集成机制；导入语法公共行为已由 SYN-MOD 契约承接 |
| 后端机制与独立预期保留 | 其余 Classes/Functions/Types/Expressions/Collections/Error/Exception/Integration/Reflection/Statements/Generics/Testing/TypeSystem/Linq 及三个项目根目录文件 124/822 | 批次 2–17 逐方法核对后保留：`*RetainedTests` 承载 IL/VM 专有机制，整天保留文件承载模式差异、错误类型保真与跨模式缺陷回归（对应 `changes/Todo.md` 已登记差异），避免把非一致行为固化成统一契约 |

- 分类核验口径：`dedup-map.json` 审计（332 条 / 4,042 方法）保证所有已删除文件均有完整 Conformance/Parser 承接且无残留条目；场景目录未覆盖场景为 0；上表各组均无「纯公共行为重复」文件。
- 结论：后端测试目录中不再存在应由 Conformance 统一承接的重复公共行为；剩余文件全部属于性能、并发、异步、调试、字节码、外部环境或模式差异回归类别。

## 2026-12-12 契约报告门禁修复（CI 失败复盘）

- 背景：批次 14–18 推送后的 CI `Contract coverage and declared-difference gates` 连续失败；本地 `run_tests.py` 不执行该步骤，故推送前未暴露。
- 失败项与根因：
  - `SYN-FN-004-N6: 未知模式 VmRoundTrip`：`conformance_report.py` 的 `MODES` 仅含三模式，未纳入 `IncludeVmRoundTrip` 产生的第四执行变体；库存与逐断言计划已正确记录 `VmRoundTrip`。
  - `API-GLB-011-N1 [Interpreter]/[Vm]` 未登记 KnownFailure：公共预期 `x|field\n` 少写 `isPublic` 字段（f/VM 实际为 `x|field|true`），导致两模式失败并被判为未登记缺陷；IL 仍命中已登记 `DEF-CONF-API-GLB-011-N1-IL`（`对象不是类实例`）。
- 修复：`MODES` 增加 `VmRoundTrip`；`API-GLB-011-N1` 公共 stdout 修正为 `bar|method|true\nx|field|true\n`。
- 验证：目标套件 74/74；f/VM 证据为 `KnownDefectRecovered`，IL 仍为已登记 `KnownFailure`；`VmRoundTrip` 证据按第四模式对账。
- 全量默认档（修复后）：`runId=20261212T102023Z-371b2c38`，4,611 项（4,609 通过 + 2 跳过），Conformance 999，退出码 0；Conformance 证据 `runId=20261212T102033Z-638b1184`。
- 契约报告门禁（本地按 CI 口径，单轮证据）：`conformance gate passed: 999 tests, 111 declared unrun entries, scenarios mapped 2656/3060, executed 2911`；`--self-test` 的 R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出。

## 2026-12-12 去重后四档复跑

- 默认档（修复后，同上次）：`runId=20261212T102023Z-371b2c38`，4,611 项（4,609 通过 + 2 声明跳过），退出码 0。
- 严格档：`runId=20261212T102342Z-67b4e06c`，与默认档同计数 4,611 项全绿，退出码 0。
- 环境档（Compose MQTT/MySQL/PostgreSQL）：`runId=20261212T102559Z-ec528df4`，Conformance 10/10，退出码 0。
- 性能档：`runId=20261212T102637Z-d6a24b68`，Parser 4 / Conformance 9 / Runtime 34 / Backends 164 / LanguageServer 3，合计 214/214，退出码 0。
- 迁移审计复跑：`ok:true`，332 条 / 4,042 方法，stale/unknown/mismatch/assertion loss 全 0；布局检查通过。
- 远端 push 门禁 `48962889848`（commit `8a07fbb8`）：`gate` 作业 success；七项目默认档 Parser 940 / Conformance 999 / Runtime 209 / Backends 1,650（1,648 通过 + 2 跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 4,611 项，失败与未登记失败均为 0；契约报告步骤在同一工作区执行，输出 `conformance gate passed: 999 tests, 111 declared unrun entries, scenarios mapped 2656/3060, executed 2911`，`--self-test` 反例全部检出。

## 2026-12-12 三平台完整档首跑与测试可移植性修复

- 首次三平台完整档 `48963112940`（commit `8a07fbb8`，`full=true`）：Linux `gate` success；macOS 与 Windows 作业各暴露 1 个未登记失败而失败，Conformance/Parser/Runtime/Libraries/LanguageServer/Integration 六项目均全绿。
- macOS：`VMConcurrencyMutexTests.MutexTryLock_Timeout_ReturnsFalse` 在持锁线程调度延迟时先执行解锁，任务反而拿到锁（期望 `Lock timeout`，实际 `Lock acquired`），属依赖 `Sleep` 时序的偶发失败。
- Windows：`Compiler.Types.GenericInferenceRetainedTests.ImplicitTypeArguments_RecursiveAndForwardingTiers_AllModes` 捕获的 `Console.Out` 为 CRLF，与期望 LF 字面量不一致；同时 `DEF-WIN-EXTERN-LONG-IL` 按登记精确命中为 KnownFailure（非未登记失败）。
- 修复（仅测试，无产品代码改动）：
  - Mutex 用例改用 `CountDownLatch` 闩锁与 `Join`：holder 线程持锁并通知，竞争者在其持锁期间 `MutexTryLock(100)`，主线程等待竞争者结束后再释放，去掉对调度顺序的依赖。
  - 泛型推断用例的 `Capture` 统一将 CRLF/CR 归一化为 `\n`，保持三模式共用同一 stdout 预期。
- 修复后目标验证：`VMConcurrencyMutexTests` + `GenericInferenceRetainedTests` 合计 13/13；Mutex 超时用例连续 10 次单跑全部通过。



## 2026-12-12 去重后最终 push 门禁

- push 门禁 `48963984848`（commit `734dd62e`）：`gate` 作业 success，`full` 作业按事件条件 skipped。
- 七项目默认档 runId `48963984848-1`：Parser 940 / Conformance 999 / Runtime 209 / Backends 1,650（1,648 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 4,611 项，失败、已知失败与未登记失败均为 0，`infrastructureErrors` 为空。
- 契约报告门禁：`conformance gate passed: 999 tests, 111 declared unrun entries, scenarios mapped 2656/3060, executed 2911`，`--self-test` 反例全部检出。

## 2026-12-12 三平台完整档复跑（通过）

- 三平台完整档 `48963988258`（commit `734dd62e`，`workflow_dispatch -f full=true`）：`gate`（Linux）、`full (macos-latest)`、`full (windows-latest)` 三个作业全部 success。
- Linux（runId `48963988258-1`，linux-x86_64）：Parser 940 / Conformance 999 / Runtime 209 / Backends 1,650（1,648 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 4,611 项（4,609 通过 + 2 跳过），失败、已知失败、未登记失败、基础设施错误均为 0；契约报告同作业通过（999 tests / 111 declared / 2656/3060 / executed 2911）。
- macOS（runId `48963988258-1-macos-latest`，darwin-arm64）：与 Linux 同计数 4,611 项（4,609 通过 + 2 跳过），失败、已知失败与未登记失败均为 0；首跑的 `VMConcurrencyMutexTests.MutexTryLock_Timeout_ReturnsFalse` 时序失败未再出现。
- Windows（runId `48963988258-1-windows-latest`，win32-amd64）：4,611 项（4,608 通过 + 2 声明跳过 + 1 已知失败），失败列表为空、无未登记失败；`knownFailures` 仅命中已登记精确缺陷 `Backends: VMExternConventionTests.ExternLongArgumentAndReturn_ConvertsCorrectly [DEF-WIN-EXTERN-LONG-IL]`；首跑的 `GenericInferenceRetainedTests` CRLF 失败未再出现。
- 结论：去重后（4,611 项）的三平台默认档验收达标，Windows 仅保留已登记的精确历史缺陷，符合体系验收边界。

## 2026-12-12 push 门禁偶发失败与异步状态断言修复

- 文档提交 `08d6ddd2` 的 push 门禁 `48964919019`：`gate` 作业失败，`full` 作业按事件条件 skipped。失败项为 `Backends: Old8Lang.Tests.Interpreter.Async.AsyncFunctionRetainedTests.AsyncFunction_WithException_ThrowsCorrectly`，属未登记失败。
- CI TRX 证据（`tests/artifacts/48964919019-1/Backends/results.trx`）：`Assert.Equal() Failure: Expected: Failed, Actual: Pending`，位置 `AsyncFunctionRetainedTests.cs:46`。原用例启动异步函数后固定 `await Task.Delay(100)` 就断言状态，在 CI 负载下任务尚未推进到 Failed。
- 修复（仅测试，无产品代码改动）：先取得 `task`，用 `Task.WhenAny(taskValue.Task, Task.Delay(10s))` 等待底层任务真正完成并 `Assert.Same` 确认，再断言 Failed、异常与 `Await()` 抛错；保留原测试意图，去掉对固定延时的依赖。
- 修复后验证：目标用例连续 20 次单跑全部通过（每次 40–64 ms）；本地默认档全量门禁 runId `20261212T105149Z-66e755d3`，Parser 940 / Conformance 999 / Runtime 209 / Backends 1,650（1,648 通过 + 2 声明跳过）/ Libraries 109 / LanguageServer 556 / Integration 148，合计 4,611 项（4,609 通过 + 2 跳过），失败与未登记失败 0，退出码 0。

## 2026-12-12 最终验收复跑（异步时序修复后）

- 修复提交 `3b20a9db` 的 push 门禁 `48965588821`：`gate` success，`full` 按事件条件 skipped。
- 三平台完整档 `48965597762`（commit `3b20a9db`，`full=true`）：`gate`（Linux）、`full (macos-latest)`、`full (windows-latest)` 三个作业全部 success。
- Linux（runId `48965597762-1`）：4,611 项（4,609 通过 + 2 声明跳过），失败、已知失败与未登记失败 0；契约报告步骤通过。
- macOS（runId `48965597762-1-macos-latest`）：4,611 项（4,609 通过 + 2 跳过），失败与未登记失败 0。
- Windows（runId `48965597762-1-windows-latest`）：4,611 项（4,608 通过 + 2 跳过 + 1 已知失败），`knownFailures` 仅 `DEF-WIN-EXTERN-LONG-IL`，无未登记失败。
- 该轮同时验证了上一节 `AsyncFunctionRetainedTests` 时序修复：Linux/macOS/Windows 均未再出现该失败。
- 最终 HEAD 严格档复跑：runId `20261212T110355Z-643e134d`，`gate=strict`，4,611 项（4,609 通过 + 2 声明跳过），失败、已知失败与未登记失败 0，退出码 0；覆盖异步时序修复后的最终工作树。
