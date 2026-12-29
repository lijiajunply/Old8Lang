# 验证计划与实测记录

第 1 节是前期实验，第 2–5 节是执行前冻结的方案，第 6–7 节是实测记录与待测项。发布结论见 [7.6](#76-发布判据与结论)。

## 1. 前期探索

调研版本 `cbfe5258`，本机桌面 .NET 10.0.0。Release 基准项目构建成功，0 警告、0 错误。原有 VM 热路径与性能冒烟测试共 19 项通过，0 失败、0 跳过。使用的命令如下。

```bash
dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --no-restore -c Release -v quiet -m:1 --disable-build-servers
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --filter 'FullyQualifiedName~VMCompiledHotPathTests|FullyQualifiedName~VMPerformanceSmokeTests'
```

另在临时目录将同一份 VM 源码以优化模式编译，给 `TryGetCompiledFunction` 加入提前返回的实验开关。每个进程固定开或关，未修改仓库。临时编译器报告过 Acornima 引用版本统一警告 CS1701，正式项目构建无该警告。该探针未入库，P0 需以正式基准复现，以下数据不能作为已达到的发布指标。

采用 [现有场景](../../Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs)，另将整数循环缩小到 10 次。各轮从内存反序列化新字节码，第一次创建 VM 执行，再创建另一个 VM 复用相同字节码。只计 `Execute()`，解析、序列化、VM 构造与结果校验均在计时外。每个策略 3 个进程，每进程每场景预热 5 轮、测量 21 轮。下表取三个进程内中位数的中位数，单位 ms。首次指新字节码第一次执行，复用指跨 VM 第二次执行。

| 场景 | 关闭首次 | 即时首次 | 关闭复用 | 即时复用 |
|---|---:|---:|---:|---:|
| ArithmeticLoop_10 | 0.0035 | 5.9222 | 0.0031 | 0.0037 |
| ArithmeticLoop_50k | 2.6170 | 5.8722 | 2.6635 | 0.1186 |
| FunctionCall_8Args_30k | 8.0272 | 20.3981 | 7.8948 | 0.6667 |
| ObjectFieldAndMethod_20k | 4.8239 | 9.5799 | 4.7813 | 0.5336 |
| PolymorphicDispatch_10k | 4.1613 | 19.4212 | 4.1657 | 6.5943 |

五组运算结果均校验通过。上述对照同时包含编译、委托首次执行、缓存填充等影响，不能直接相减当作纯编译耗时。进程内已预热，无法据此推断 CLI 冷启动。双类型场景的差异值得追踪，尚未验证具体成因。

## 2. 机制与语义矩阵

默认使用 `tests/Old8Lang.Tests.Backends/VirtualMachine/Optimization/`。仅依赖机制结果的测试使用确定阈值和计数，禁止用耗时推断走了哪条路径。涉及耗时、分配、GC 或并发的用例放入同项目的 `VirtualMachine/Performance/`，标记 `[Trait("Category", "Performance")]`。极少数粗阈值冒烟用例才使用 PerformanceSmoke，阈值遵循仓库规则。

| 编号 | 输入与操作 | 关键断言 |
|---|---|---|
| T01 | 同一字节码交替 Eager、Off、Adaptive，模拟平台不支持动态代码 | Off 编译尝试与委托执行均为零，Eager 可命中，自适应不继承外部热度 |
| T02 | C=3，分别执行 2、3、4 次，增加递归、间接调用、探测后普通回退 | 依次为零编译、编译一次、复用。计数只认真实调用，内联不伪造目标入口 |
| T03 | B=4，构造恰好 3、4、5 次回跳，含未取分支、融合比较、continue、finally 转移 | 达标帧不切换，下一次合法入口才提升。循环写入和清理次数精确一致 |
| T04 | 跨过资格上限、暂时禁用、注入构建失败、递归环、图预算和重试边界 | 不发布半成品，拒绝原因可区分，同版本不无限重试，容量有界 |
| T05 | 直接调用 0–8 参数、重绑定、闭包写回、整数溢出、参数/返回错误、异常与规约 | 与 Off 的结果、错误类型、源码位置、输出次序、最终变量及副作用次数一致 |
| T06 | 先预热再启用 Profiler、Debugger、DAP，解除后再执行 | 工具路径可见预期指令和断点，委托执行计数不增长，解除后按策略恢复 |
| T07 | 并发全局、非所有者线程、模块与子 VM、两宿主共享字节码 | 禁用条件均生效，模块目录、全局状态、类型画像和计数相互隔离 |
| T08 | 1、2、4、5、8、16 种接收类型，继承覆盖、同名重载、私有访问、参数不匹配 | 目标与错误均正确，核对主槽、扩展槽、未命中和通用分派次数 |
| T09 | 字节码内存往返、替换列表、长度变化、被内联依赖更新、同名不同文件 | 新版本不执行旧体，重新加载无热度与委托。记录同长原地写入审计结果 |
| T10 | 单态→多态→单态，接收者和参数表达式带计数副作用，保护失败后抛错 | 不重复求值和执行，冷却与特化次数有界，保留 Tier 1。P5 未启动时验证普通分派 |
| T11 | 多轮创建/释放 VM、共享文件长期存活、画像容量压满、诊断开关 | 释放后实例可回收，计数有界，无新增宿主保留链，单独验证执行分配和存活量 |
| T12 | 按第 3 节采样，比较 Eager、Off、Adaptive 和可选 Tier 2 | 逐样本结果正确，声明实际执行层级，记录异常、拒绝、分配和时间分布 |

优先扩展 `VMCompiledHotPathTests`、`VmLifecycleRetentionTests` 的覆盖范围。新建文件按职责拆分。单模块用 C# 原始字符串，临时复现只放 `tests/artifacts/scratch/`。不得删弱既有缓存命中断言或以 Skip 绕过。本次不增加语言语法。

## 3. 性能实验

| 口径 | 计时范围 | 要回答的问题 |
|---|---|---|
| M1 新字节码首次 | 新反序列化文件、新 VM，仅计 Execute | 一次性脚本是否避免编译开销 |
| M2 同 VM 重入 | 同一已初始化实例，对同一目标重复调用，分别记录第 1、C−1、C、C+1 次及稳定段 | 晋级时延、同实例收益、何时摊平 |
| M3 跨 VM 复用 | 同一文件每轮新建 VM，分别测 Execute 和构造加执行 | 实例隔离造成多少重复成本 |
| M4 端到端 | 每次启动预构建 CLI 子进程，分开 .old8 与 .o8c，注明文件系统缓存状态 | 启动、解析与编译的总体效果 |
| M5 长时与内存 | 固定与轮换字节码分别运行 30 分钟，周期记录分配、自然堆、强制 GC 存活量和状态计数 | 代码与画像是否长期滞留 |

M4 在策略尚未公开时使用仅默认配置不同的测试构建，标明各自产物身份，不杜撰 CLI 参数。现有 [跨模式报告](../../Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeBaselineRunner.cs) 的 VM Hot 会重建 VM 并复用字节码，计入 M3 辅助对照，不代替 M2。

1. 同机、同架构、同 SDK/运行时、同电源模式和构建配置，固定输入与 CLR 设置。记录提交、工作树差异、策略、阈值、随机种子、预热次数和轮次。策略按进程交替顺序，禁止一组长时间独占先跑。
2. M1–M3 每配置至少 3 个独立进程，每进程至少 5 轮预热和 21 轮测量。M1 预热用独立文件，M2 每个晋级序列从全新状态开始。极短样本批量计时并在计时外预建独立输入。M4 每配置至少 15 个独立进程。
3. 记录逐样本耗时、分配、结果、进程与轮次，给出进程内中位数及进程间离散程度。P95 使用至少 100 个独立对应样本，不能从 3 个进程中位数推导。编译耗时、调用点分派明细通过同配置诊断复跑解释。结果不一致立即判失败。
4. 调参集使用前期五组、阈值附近调用次数和类型分布。独立验证集保留对象聚合、集合过滤、闭包写回、异常密集、小函数扇出、单次长循环、持续切换接收者等负载。禁止调参后重新挑选验收负载。
5. 各阶段将命令和汇总更新到本文件，原始数据放本 change 的 `artifacts/<阶段>/<提交>/` 下，避免覆盖历史样本。不向 Reports 写新报告。

## 4. 性能与发布判据

以下为**拟定工程目标**，P0 先测噪声，候选实现跑分前冻结。每项按单个负载判断。正耗时比值取各策略进程中位数的中位数之比。基线低于 0.05 ms 时同时看绝对差，允许的额外耗时取相对预算和 0.005 ms 中较大者。结果靠近阈值或进程间差异超过 10% 时扩展到至少 5 个进程并复核；仍不稳定则记作证据不足。

| 编号 | 门槛 | 未通过的处理 |
|---|---|---|
| G1 | Eager 与改动前同场景 M1–M3 的中位耗时增幅 ≤5%，语义零差异 | 暂停后续默认切换，检查公共路径 |
| G2 | 仅观察与 Off 比较 M2 增幅 ≤5%，稳定态计数无逐次托管分配 | 优先缩减采集成本 |
| G3 | 纯冷短脚本 M1 零编译，较 Off 增幅 ≤10%。10 次循环较 Eager 至少减少 50% 首次耗时 | 复查连带编译和状态初始化 |
| G4 | 已晋级的计算、八参调用、对象方法在 M2 稳定段分别不慢于 Eager 超过 10%。单次长循环 M1、跨 VM 的 M3、端到端 M4 对 Eager 各自回退 ≤10% | 保持默认 Eager，登记受损负载，另评估跨实例复用或 OSR |
| G5 | 双类型交替与高多态 M2 稳定段相对 Off 各自回退 ≤10%，单态相对 Eager 回退 ≤5% | 关闭无收益路径，继续保留原分派 |
| G6 | Tier 2 目标负载相对仅 Tier 1 的 M2 至少改善 10%，分布切换负载回退 ≤5%，降级后无反复编译 | 关闭 Tier 2，不阻塞独立的 Tier 1 评审 |
| G7 | M5 无不可回收的新增 VM 或宿主引用，状态量不超过配置上限。稳定段后半与前半强制 GC 存活量中位数之差 ≤ max(5 MiB, 前半的 10%)，同工作量热执行无新增逐调用分配 | 排查根引用、缓存和池化生命周期，暂缓发布 |

默认切换需要语义矩阵、自检、默认档和性能档通过，G1–G5、G7 全部满足。启用 Tier 2 还须通过 G6。若同实例严格隔离导致 M3 失败，记录为真实代价，禁止将 M3 从发布条件删除。性能门槛用于同机对照评审，不转成普通 xUnit 精细耗时断言。

## 5. 开发与复测命令

每批改动执行自检。改动宿主或模块装配后另跑架构过滤。性能档单独运行，不与默认过滤条件叠加。

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter 'FullyQualifiedName~VirtualMachine.Optimization'
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
```

现有 M3 辅助基准示例，执行前将 P0 替换为当前阶段，重复运行使用独立输出目录。专用策略基准的正式命令在 P0 实现后补录。

```bash
dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release
out="changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/P0/$(git rev-parse --short HEAD)/$(date +%Y%m%d-%H%M%S)"
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --filter PolymorphicDispatch --warmup 5 --rounds 21 --out "$out"
```

## 6. 方案自检与后续记录

| 日期 | 阶段 | 命令或检查 | 结果与结论 |
|---|---|---|---|
| 2026-12-22 | 方案 | 本目录 Markdown 文件、表格、链接、锚点与编号核查 | 5 份文件、26 个链接、12 项测试和 7 项性能判据通过结构核查 |
| 2026-12-22 | 方案 | `python3 tools/dev_check.py` | 布局阶段退出码 2。R-DOCS 报告仓库已有的三处断链，已登记在 `changes/Todo.md` 文档链接检查项。本次未修改无关引用 |
| 2026-12-22 | 单独补验 | `dotnet build Old8Lang.slnx --configuration Debug -warnaserror --no-restore -v q -clp:ErrorsOnly --nologo -m:1 --disable-build-servers` | 全解决方案构建通过，0 警告、0 错误 |
| 2026-12-22 | 单独补验 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Debug --no-build --filter 'FullyQualifiedName~Old8Lang.Tests.Integration.Architecture' --nologo` | 77 项通过，0 失败、0 跳过。单独补验不改变自检的断链失败结论 |
| 2026-12-23 | P1–P5（收尾修改前） | 每阶段 `dotnet test tests/Old8Lang.Tests.Backends/… --filter 'FullyQualifiedName~Backends.VirtualMachine'` | 依次 642、711、722 项通过，0 失败、0 跳过 |
| 2026-12-24 | P6（收尾修改前） | 全解决方案 Debug 构建（`-warnaserror`）、Architecture 测试 | 0 警告、0 错误，77 项通过 |
| 2026-12-24 | P6 | 默认档七个项目 | 未完成，待复验 |
| 2026-12-24 | P6 | 性能档 | 未完成，待复验 |
| 2026-12-24 | P6 | `python3 tools/dev_check.py` | 未完成，待复验 |

## 7. 实测记录

环境：Apple M4（4 性能核、6 能效核），macOS，.NET 10.0.0，SDK 11.0.100，Release。改动前基线为 `335615e9`，从独立目录构建，只加入测量代码。

### 7.1 测试与编号对应

| 编号 | 覆盖位置（`VirtualMachine/Optimization/` 下，另注明者除外） |
|---|---|
| T01、T06、T07 | `VmJitPolicyTests` |
| T02、T03、T04 | `VmTierPromotionTests` |
| T05 | `VmTierSemanticsTests`：每段程序在各策略下的输出、结果、错误类型与位置都与 Off 一致 |
| T08 | `VmPolymorphicDispatchTests`，访问与参数错误在 `VmTierSemanticsTests` |
| T09 | `VmTierInvalidationTests`，同长原地写入审计见 [设计](design.md#同长度原地改写审计) |
| T10 | `VmTierSpecializationTests` |
| T11 | `Performance/VmTierLifecycleTests`（性能档），容量上限在 `VmTierPromotionTests` |
| T12 | `Old8Lang.Benchmarks` 的 `--vm-tiering` |

语义矩阵的期望值大多用解释器独立核对过。例外是私有方法越权访问，解释器与 VM 原本就不同，已登记在 `changes/Todo.md`。

### 7.2 阈值选择

调参只用非保留负载，2 个进程、每进程 7 轮，原始数据在 `artifacts/P3/threshold-scan/`。构建一个小函数约 5 ms，每次回跳执行委托比执行字节码约省 17 ns，因此约 30 万次回跳才能摊平一次编译。

- 方案里的候选值 32 / 1,024 让 `SmallCalls_40` 的首次执行从约 0.015 ms 变成 4.7–6 ms，违反“冷短脚本零编译”。
- 选定 2,048 / 16,384 后，该负载首次约 0.014 ms，同 VM 重复执行仍在第二次进入时晋级。

### 7.3 多态退化的根因（P4）

逐项关闭或加入改动后对照，原始数据在 `artifacts/P4/`。每步只有 1 个进程，用于定位原因，不作发布判据。r0 是 P4 改动前的路径，r1–r3 依次累加改动。

| 步骤 | 改动 | 结果 |
|---|---|---|
| r1 | 编译代码直调改用与建帧路径相同的形参校验（收尾时改为先按类身份匹配，见 [设计](design.md#形参类名的匹配规则)，需重测） | `PolymorphicDispatch_10k` 每次执行分配 3,920,680 → 240,680 B，M2 5.75 → 1.51 ms |
| r2 | 按索引解析的具名函数直接缓存函数本身，不再依赖全局槽 | 只影响字节码路径，上述负载的分配不变 |
| r3 | 四槽占满后跳过唯一性证明与条目分配 | 8 种类型每次执行分配 13.43 → 11.17 MB，耗时降幅在噪声范围内 |

双类型变慢的主因是类名形参每次调用都按调用方可见性重新解析，与缓存槽数无关。5 种及以上类型的耗时主要在完整分派，本次没有改变。

### 7.4 Tier 2 启动依据（P5）

单一接收者类型的方法调用在 Tier 1 约 0.38 ms，同算法静态内联约 0.16 ms，差约 57%，达到启动条件。

正式采样发现，以列表 `Add` 为主的两个保留负载在 Tier 2 下慢 21%–29%。原因是采样代码遇到内建接收者时从不停用。改为立即停用，并由生成代码先读标志后，`ObjectCreateAndField_10k` 与 `CollectionList_10k` 在复核中仍慢 14.2% 和 5.1%，判定见 [7.6](#76-发布判据与结论)。

### 7.5 采样过程

1. **首轮**：3 个进程，每个进程依次跑完 21 个负载，结果在 `artifacts/P6/f23e5b5a-worktree/`。同一负载的耗时会随进程内先前执行的负载改变，例如 `SingleLongLoop_1M` 在 adaptive 下三个进程都约 13 ms，单独运行约 2.8 ms。关闭 CLR 动态 PGO 后，`PolymorphicDispatch_10k` 从 2.66 ms 变为 1.37 ms。
2. **复核**：每个负载、每种策略各用独立进程，5 次，结果在 `artifacts/P6/recheck-isolated/`。同机有其他构建任务，脚本在外部 CPU 占用均值超过 120%（单核为 100%）时作废重测。复核前按首轮结果修了 7.4 所述采样开销，并去掉 Eager 直接调用路径上多余的线程检查和栈清零。

M1–M3 以复核为准，M4、M5 取自首轮目录。两批样本都早于 [7.7](#77-收尾修改与待验证项2026-12-24) 的修改，需用最终代码重跑。

```bash
python3 changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/isolated_recheck.py --dll <当前 dll> --baseline <基线 dll> --out <目录> --processes 5
python3 changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gates.py <目录>/samples.json
python3 changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/m4_end_to_end.py
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --vm-tiering --soak fixed --policies tier2 --seconds 1800
```

### 7.6 发布判据与结论

下表由 `artifacts/P6/recheck-isolated/samples.json` 用 `gates.py` 算出，M4、M5 取自 `artifacts/P6/f23e5b5a-worktree/`。**这些样本都在 2026-12-24 收尾修改之前采集，不能证明最终代码达标。**

| 编号 | 结果 | 依据 |
|---|---|---|
| G1 | 未通过 | 84 项比较中 17 项增幅超过 5%。两项不受样本波动影响：`FunctionCall_8Args_30k` 的 M3 慢 28.2%，`Polymorphic_4Types` 的 M1 慢 8.7%。其余 15 项随样本波动，证据不足 |
| G2 | 证据不足 | 21 项中 2 项超限且随样本波动：`FunctionCall_8Args_30k` 5.4%，`ExceptionDense_1k` 30.1% |
| G3 | 通过 | 10 次循环首次执行 0.0042 ms，即时编译为 6.06 ms |
| G4 | **未通过** | 晋级后的三个 M2 负载达标。`SingleLongLoop_1M` 的 M1 慢 62.4%，M3 慢 718%。21 个负载的 M3 全部变慢，从 10% 到 22 倍以上。M4 单次长循环慢 24.6%（`.old8`）和 44.7%（`.o8c`），2 万次小函数的 `.o8c` 慢 13.4% |
| G5 | 通过 | 双类型比 Off 快 83.0%，8 种和 16 种类型分别快 10.0% 和 7.8% |
| G6 | **未通过** | 目标负载快 60.5%，但 `Polymorphic_2Types` 慢 17.4%，不受样本波动影响。`Polymorphic_4Types`、`ObjectCreateAndField_10k`、`CollectionList_10k` 分别慢 9.7%、14.2%、5.1%，随样本波动 |
| G7 | 部分通过 | Tier 2 固定与轮换字节码各运行 30 分钟，存活 VM 数始终为 0，强制 GC 后存活量前后两半中位数都约 1.61 MB。Adaptive 没有单独做长时测试 |

**结论：默认策略保持 Eager，Adaptive 与 Tier 2 保持关闭。**

- G4 不达标是设计取舍的直接结果。没有执行中替换栈帧，单次长循环只能一直执行字节码；编译产物归单个 VM 所有，每次新建 VM 都要重新积累热度。降低阈值会让短脚本重新付出约 5 ms 编译，违反 G3。要解决需另立 OSR 或宿主级共享缓存方案。
- G6 做了针对性修改：不稳定的调用点累计 8 个窗口后停止采样，停用后的检查改用局部变量，类型变化时撤回特化请求。效果没有测量，因此不改变关闭决定。
- G1 直接关系到默认策略。收尾又改了直调形参校验，必须重测。若 `FunctionCall_8Args_30k` 的 M3 仍然超限，要先查清公共路径的开销再合并。

### 7.7 收尾修改与待验证项（2026-12-24）

收尾修改写完后，审核流程报告定向构建 0 警告、0 错误，`Backends.VirtualMachine` 739 项通过、0 失败、0 跳过。基准没有重跑。

随后的代码审核发现一处遗漏：编译后的主文件函数进入模块委托时，传入的是主文件。并发中途开启后，冷目标的帧因此被当成主文件的函数，它再调用的同名辅助函数会取错。739 项用例只从顶层字节码进入模块函数，没有覆盖到。现已改为按目标函数解析所属文件，并补了用例。**这次修正之后还没有构建和运行测试，上面的 739 项结果不包含它。**

| 修改 | 回归用例 |
|---|---|
| 登记任务回调时由当前线程开启并发全局 | `VmJitPolicyTests.TaskCallbackRegistration_StopsFurtherDelegateEntriesBeforeCallbackRuns` |
| 冷目标直接建帧，模块函数按自己的文件解析索引 | `VmJitPolicyTests.ModuleFunction_KeepsItsOwnHelpersWhenConcurrencyStartsMidCall`（从顶层字节码进入）、`ModuleCode_KeepsItsOwnHelpersWhenEnteredFromCompiledCaller`（从编译后的函数按名、按函数值、按方法进入） |
| 编译代码直调恢复识别导入别名形参 | `VmJitPolicyTests.ImportedClassAlias_IsAcceptedByCompiledDirectCall` |
| 特化时按实际接收者类型检查字段权限 | `VmTierSpecializationTests.DerivedPrivateField_IsNotReadThroughInheritedInline`、`BaseReceiverSpecialization_DispatchesDerivedOverride` |
| 特化绑定由本 VM 保存；即时策略不生成画像代码 | `VmTierSpecializationTests.InterleavedVms_SpecializeFromTheirOwnBindings`、`VmPolymorphicDispatchTests.EagerVm_IgnoresProfilingSoSharedDelegatesStayClean` |
| 类型变化时撤回特化请求，长期不稳定则停止采样 | `VmTierSpecializationTests.ReceiverChangeAfterStability_WithdrawsPendingRequest`、`AlternatingReceivers_StopSamplingAfterUnstableWindows` |
| 发布新特化时清零保护失败计数 | `VmTierSpecializationTests.FailuresFromRetiredFrames_DoNotCountAgainstNextSpecialization` |
| 回跳额度停在 0，不再回绕 | `VmTierPromotionTests.BackEdgeQuota_StopsAtZeroInsteadOfWrapping` |
| 同名环境变量不再改变默认策略 | 无自动用例。设置 `O8VmJitDefault=Adaptive` 后做普通构建，再运行 `VmJitPolicyTests.DefaultConstructor_KeepsEagerPolicy` |

待测：

1. 全解决方案构建（警告视为错误）与 `python3 tools/dev_check.py`。
2. `Backends.VirtualMachine` 全部用例、默认档七个项目、性能档。性能档的 `PythonExternCli_ExitsAfterExecution` 在基线上同样失败，按已知问题对照。
3. 用最终代码重跑 G1–G7。`Task.Retry` 和异步数据流的并发时机没有修改，也没有专门用例。
4. `spec.md` 和 `task.md` 的状态行仍是实现前的内容，这两个文件不在本轮允许修改的范围内。

### 7.8 2026-12-28 收尾修复与复验

在主线 `ff3354eb7` 上复验并补了三处 Eager 热路径修复，默认策略仍为 Eager，`Adaptive` 与 Tier 2 保持关闭：

- 通用局部算术改为整数快路径，只有重载/溢出慢路径刷新并发标志；融合写回慢路径不再重复刷新。
- 编译代码直调复用调用方已刷新的并发标志，Eager 已知有完整方法体时跳过目标层检查；纯数值局部目标调用后不再刷新并发标志。
- 直调基本类型实参校验与类/函数签名解析、错误对象构造分离，冷路径保持原别名识别与位置。

复验结果：

| 检查 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx --configuration Debug -warnaserror --no-restore ...` | 通过，0 警告、0 错误 |
| `dotnet test tests/Old8Lang.Tests.Backends/... --filter 'FullyQualifiedName~Backends.VirtualMachine'`（Release） | 1068 项通过，0 失败、0 跳过 |
| `dotnet test tests/Old8Lang.Tests.Backends/... --settings tests/RunSettings/performance.runsettings --filter 'FullyQualifiedName~VmTierLifecycleTests|FullyQualifiedName~VmArithmeticConcurrencyRefreshTests'` | 26 项通过，0 失败、0 跳过 |
| `python3 changes/.../artifacts/test_gate_tools.py -v` | 65 项通过 |
| `python3 tests/Tools/check_layout.py` | 通过，0 条存量债务 |
| `python3 tools/dev_check.py` | 布局、构建、Architecture 79 项通过；契约阶段 3945 项中 2 项失败（`CMD-024-INFO`、`CMD-024-FIELD` 已通过 IL/VM/VM 往返仍登记 CMD-049）及 `SYN-ERR-007-S2-CANCELLATION`/`CHILD-FAULT` 缺执行证据，均为本任务无关的既有门禁问题，已登记到 [Todo](../../changes/Todo.md) |

本机短测（Apple M4，Release，每场景每策略 5 个独立进程，取进程中位数的中位数；仅作诊断，不作 G1 正式判定）：

| 场景 | 基线 | 候选 | 比值 |
|---|---:|---:|---:|
| `FunctionFanOut_12x600` M2 | 0.3266 ms | 0.3460 ms | 1.059 |
| `Monomorphic_StaticInline` M2 | 0.2772 ms | 0.3388 ms | 1.222 |
| `FunctionCall_8Args_30k` M2 | 0.6348 ms | 0.4021 ms | 0.633 |

正式 G1–G7 复测、M4 专用对照构建测量与 `shared-osr` 固定/轮换 30 分钟 G7 长测仍未执行；G4 设计与预期限制见归档的[跨实例 Tier 1 复用与受限 OSR](../../archive/2026-12-25-VM跨实例Tier1复用与受限OSR/design.md)。

### 7.9 2026-12-28 当前主线 G1 短测与门禁状态

在 `7994695ea` 工作树上补充了热路径收口：整数取模在编译代码和带保护内联体中走整数快路径（除零与 `int.MinValue % -1` 保留慢路径）；仅基本类型参数且无可回调用户代码的叶子函数在 Eager 直调中跳过宿主栈探测与分层计数，并使用无目标层解析的专用直调；递归错误没有语言层 `catch` 可接管时直接穿过帧，由 `finally` 合并本帧回跳额度并在帧退出时执行语言清理。工作树与构建身份由 [builds.json](artifacts/P7/20261228-head-g1-short/builds.json) 登记，原始样本与作废记录在 [samples.json](artifacts/P7/20261228-head-g1-short/samples.json) / [discarded.json](artifacts/P7/20261228-head-g1-short/discarded.json)。该短测产物构建于 `7994695ea` 工作树（早于当前主线同步至 `44273326b` 并合入更新后的递归保护），仅作热路径诊断；当前树的正式 G1 尚未复测。

本机短测使用 `isolated_recheck.py --arms baseline,eager-host --filter FunctionFanOut_12x600,Monomorphic_StaticInline,FunctionCall_8Args_30k --processes 5`（Apple M4、Release、外部负载门限 60，采集期间因外部负载作废 3 次）：

| 场景 | M1 候选/基线 | M2 候选/基线 | M3 候选/基线 | M3c 候选/基线 |
|---|---:|---:|---:|---:|
| `FunctionFanOut_12x600` | 59.5568/82.6961 ms（-28.0%） | 0.3214/0.3098 ms（+3.7%） | 0.3377/0.2989 ms（+13.0%） | 0.3530/0.3034 ms（+16.3%） |
| `Monomorphic_StaticInline` | 9.2971/12.1192 ms（-23.3%） | 0.1328/0.2982 ms（-55.5%） | 0.1345/0.3014 ms（-55.4%） | 0.1475/0.3153 ms（-53.2%） |
| `FunctionCall_8Args_30k` | 7.5842/21.2695 ms（-64.3%） | 0.4082/0.6602 ms（-38.2%） | 0.4071/0.6518 ms（-37.5%） | 0.4186/0.6633 ms（-36.9%） |

- `gates.py --compare eager-host:baseline --run artifacts/P7/20261228-head-g1-short --root .` 因只有 5 对进程（工具要求至少 6）返回 `3`，不构成 G1 结论（判定明细见 [compare.json](artifacts/P7/20261228-head-g1-short/compare.json)）；三个场景的 M2 点估计均在 5% 门槛内，`FunctionFanOut_12x600` 的 M3/M3c 点估计仍高于门槛且配对区间跨门槛（分别 `-5.4%～+15.3%`、`+0.4%～+20.8%`），需按正式流程用至少 10 个进程复核。
- 因而 G1 仍未签收，最终 G1–G7、M4、G7 长测仍未完成；本机外部门禁期间存在其他进程，样本只作当前主线的短测诊断。默认策略仍为 Eager，Adaptive 与 Tier 2 保持关闭。

### 7.10 2026-12-28 栈探针性能回退修复

复审指出 `VirtualMachine.RecursionGuard.cs` 的 128 KB `stackalloc` 未启用 `[SkipLocalsInit]`，导致每次 `ExecuteFrame` 调用清零整段栈内存并实测造成 30–40 倍退化。已作以下修复：

- `Old8Lang.VirtualMachine.csproj` 启用 `AllowUnsafeBlocks`；`HasVmStackSpace()` 添加 `[SkipLocalsInit]`，保留 SP 下移与 `TouchStackReserve`，不再逐次清零 128 KB。
- `HasVmStackSpaceForCall()` 对桌面非 Browser/WASI 复用 `[ThreadStatic] s_checkedStackAddress` 浅栈短路；`HasCompiledCallSpace()` 补回 `OperatingSystem.IsWasi()`。
- 恢复本轮此前未提交的 Eager 热路径优化与 P7 短测记录（[artifacts/P7/20261228-head-g1-short](artifacts/P7/20261228-head-g1-short)），正式 G1–G7 仍未复测。

修复后本机复测 `add1` 30,000 次 `ExecuteFrame` 调用（带 `try/catch` 阻止 JIT 编译）的 `-vm` 的 `VM Execution Time` 约 **90～103 ms**（中位数约 95 ms；复审前同场景 313 ms）；临时关闭守卫探测的对照组同为约 90 ms，确认剩余为 VM 解释循环固有开销。`VmRecursionTests` Release 用时约 **10 s**（复审前 22 s）。`dotnet build Old8Lang.slnx -c Release -warnaserror` 通过。正式 G1/G7 与性能档仍按本节前述待办保留。

### 7.11 2026-12-29 最终全量验收（aa2228e41：默认档、性能档、G1–G7、M4 与 30 分钟长测）

在冻结主线提交 `aa2228e41`（Apple M4、macOS、.NET 10.0.0、Release）上完成了全部构建、测试档位、门禁工具自测，以及独立进程 M1–M3、M4 端到端和 8 组 30 分钟 M5 长测。构建登记、原始样本与判定文件位于 [artifacts/P7/20261229-final-aa2228e41](artifacts/P7/20261229-final-aa2228e41/builds.json)；旧基线来自提交 `335615e97570ccffee19c5a33b0788b32f4fd893` 的独立 detached worktree（仅叠加 `Old8Lang.Benchmarks/` 测量适配文件），全部 6 份构建产物通过 `gate_identity.py verify`（`baseline=Absent`、`candidate/Eager=Eager`、`Off`/`Adaptive`/`SharedOsr` 各自真实 metadata 与 VM DLL 摘要均互不相同）。

#### 构建与测试档位

| 检查项 | 命令 | 结果 |
|---|---|---|
| 全解决方案 Release 构建 | `dotnet build Old8Lang.slnx -c Release -warnaserror --nologo -v q` | 通过，0 警告、0 错误 |
| 开发自检 | `python3 tools/dev_check.py` | 通过：布局 0 债务，Debug 构建 0 警告，Architecture 79/79 通过 |
| 门禁工具自测 | `python3 changes/.../artifacts/test_gate_tools.py -v` | 65/65 通过 |
| 默认档七项目（Release） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 13,078/13,078 通过（Parser 1493、Conformance 6428、Runtime 464、Backends 2257、Libraries 297、LanguageServer 1012、Integration 1127），0 失败、0 跳过 |
| 性能档（Release / strict） | `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` | 516/516 通过（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79），0 失败、0 跳过 |

#### 正式采样规模

- **M1–M3**：`isolated_recheck.py --processes 10 --arms baseline,eager-host,eager,off,observe,adaptive,shared-osr,tier2 --limit 60`（21 负载 × 8 策略 × 10 独立进程 = 1,680 有效样本，累计因外部负载超限作废 24 次，等待空闲 598 秒）。
- **M4 端到端**：`m4_end_to_end.py --arms Off,Adaptive,Eager,SharedOsr --runs 15 --limit 60`（4 负载 × 2 格式 × 4 策略 × 15 独立进程 = 480 有效样本，累计作废 0 次）。
- **M5 长测（G7）**：`m5_soak.py --seconds 1800`，串行完成 `eager`、`adaptive`、`shared-osr`、`tier2` 各 `fixed` 与 `rotating` 共 8 组（总计 4 小时），每组 60 个采样点、0 异常退出。

#### M4 端到端中位数（ms，括号为四分位距，n=15）

| 负载 | Off | Adaptive | Eager | SharedOsr |
|---|---:|---:|---:|---:|
| 短脚本 10 次循环 `.old8` | 175.5 (4.0) | 174.6 (4.3) | 199.1 (2.4) | 176.2 (4.4) |
| 短脚本 10 次循环 `.o8c` | 81.4 (1.0) | 81.4 (1.6) | 105.8 (2.0) | 81.5 (2.0) |
| 循环 5 万次 `.old8` | 225.3 (7.8) | 224.4 (6.3) | 198.3 (4.6) | 240.9 (8.6) |
| 循环 5 万次 `.o8c` | 137.7 (7.5) | 124.4 (6.0) | 107.2 (1.1) | 142.8 (6.6) |
| 单次长循环 96 万次 `.old8` | 279.7 (9.4) | 266.4 (7.9) | 201.8 (3.6) | 244.0 (9.4) |
| 单次长循环 96 万次 `.o8c` | 178.6 (8.3) | 172.3 (6.3) | 108.9 (1.7) | 150.1 (6.3) |
| 小函数 2 万次调用 `.old8` | 250.1 (8.6) | 246.8 (8.9) | 205.3 (3.6) | 254.8 (9.0) |
| 小函数 2 万次调用 `.o8c` | 154.2 (7.8) | 157.8 (7.3) | 108.8 (2.3) | 152.8 (7.2) |

#### M2 晋级峰值与盈亏平衡探针（n=10 进程中位数，ms）

| 场景 | Off M2 | Eager M2 | Adaptive M2 / seq[1]峰值 / 相对 Off 盈亏平衡 | SharedOsr M2 / seq[1]峰值 / 相对 Off 盈亏平衡 |
|---|---:|---:|---|---|
| `ArithmeticLoop_50k` | 1.0252 | 0.1183 | 0.1193 / 3.6409@1 / 第 2 次调用 | 0.1189 / 3.5561@1 / 第 2 次调用 |
| `FunctionCall_8Args_30k` | 8.6305 | 1.0574 | 0.4001 / 5.8100@1 / 第 2 次调用 | 0.3985 / 5.7828@1 / 第 2 次调用 |
| `ObjectFieldAndMethod_20k` | 3.7747 | 0.5334 | 0.3471 / 6.4888@1 / 第 2 次调用 | 0.3492 / 6.4919@1 / 第 2 次调用 |
| `SingleLongLoop_1M` | 18.6181 | 2.3156 | 2.2767 / 9.5523@1 / 第 2 次调用 | 2.3205 / 9.3103@1 / 第 2 次调用 |
| `SmallCalls_40` | 0.0545 | 0.0021 | 0.0029 / 0.0600@10 / >40 次调用（累计 2.374 vs 2.272 ms） | 0.0030 / 0.0601@26 / >40 次调用（累计 2.387 vs 2.272 ms） |

#### G7 长测汇总（8 组 × 30 分钟，全部通过）

| 策略 / 模式 | VM 数量 | 存活前半 → 后半（差值） | 滞留 VM | 滞留宿主/目录/DSL | 热窗口编译 | 逐次新增分配（相对 Eager） |
|---|---:|---|---:|---|---:|---|
| `eager / fixed`（参考） | 140,471 | 1877 → 1884 KiB（+8 KiB） | 0 | 0/0/0 | 0 | 参照基线 |
| `eager / rotating`（参考） | 93,590 | 1877 → 1885 KiB（+8 KiB） | 0 | 0/0/0 | 0 | 参照基线 |
| `adaptive / fixed` | 103,532 | 1758 → 1766 KiB（+8 KiB） | 0 | 0/0/0 | 0 | 0 次新增 |
| `adaptive / rotating` | 103,136 | 1765 → 1767 KiB（+2 KiB） | 0 | 0/0/0 | 0 | 0 次新增 |
| `shared-osr / fixed` | 144,251 | 1826 → 1834 KiB（+8 KiB） | 0 | 0/0/0 | 0 | 0 次新增 |
| `shared-osr / rotating` | 86,875 | 1830 → 1835 KiB（+5 KiB） | 0 | 0/0/0 | 0 | 0 次新增 |
| `tier2 / fixed` | 94,931 | 1774 → 1775 KiB（+1 KiB） | 0 | 0/0/0 | 0 | 0 次新增 |
| `tier2 / rotating` | 95,620 | 1774 → 1774 KiB（+1 KiB） | 0 | 0/0/0 | 0 | 0 次新增 |

#### 正式 G1–G7 判定结果

两次完整判定（[verdict-adaptive.json](artifacts/P7/20261229-final-aa2228e41/verdict-adaptive.json) 与 [verdict-shared-osr.json](artifacts/P7/20261229-final-aa2228e41/verdict-shared-osr.json)）均满足 **0 数据无效、0 身份不符**，退出码均为 `1`（存在明确不通过项）：

| 门禁 | `--g4-arm adaptive` | `--g4-arm shared-osr` | 关键事实与依据 |
|---|---|---|---|
| G1 | **不通过**（59 通过 / 19 不通过 / 6 证据不足） | **不通过**（同左） | M1 仅 1/21 超限（`Polymorphic_8Types` +12.0%）；M2 9/21、M3 5/21、M3c 4/21 超限，稳定超限含 `FunctionFanOut_12x600` M2（+19.7%）、`ClosureWriteBack_10k` M2/M3/M3c（+8.0%～+9.1%）、`Monomorphic_StaticInline` M2（+27.3%）、`Polymorphic_4Types` M2（+29.4%），另有多项受进程档位波动影响 |
| G2 | **不通过**（32 通过 / 3 不通过 / 7 证据不足） | **不通过**（同左） | 21 项托管分配全部通过（0 新增分配）；耗时 3/21 超限（`Polymorphic_4Types` +7.1%、`ExceptionDense_1k` +22.0%、`FunctionFanOut_12x600` +5.1%），且区间均跨越门槛 |
| G3 | **通过**（9/9 通过） | **通过**（18/18 通过） | 三个冷短脚本在 `adaptive` 与 `shared-osr` 下首次执行均严格零编译，10 次循环 M1 为 0.0042 ms（较 Eager 4.3370 ms 减少 99.9%），相对 Off 增幅全部在门槛内 |
| G4 | **不通过**（7 通过 / 47 不通过） | **不通过**（20 通过 / 34 不通过） | 三个 M2 稳定段均通过。`shared-osr` 显著改善单次长循环与核心跨 VM 复用：`SingleLongLoop_1M` M1 从 +90.3% 转为 **-14.8%（通过）**、M3 从 +652.0% 转为 **-1.7%（通过）**，`ArithmeticLoop_50k`/`FunctionCall_8Args_30k`/`ObjectFieldAndMethod_20k`/`CollectionList_10k`/`ClosureWriteBack_10k` 的 M3/M3c 全部通过；但多态、对象创建、扇出、小函数等 14/21 个 M3/M3c 负载及 6/8 个 M4 端到端项仍超限 |
| G5 | **证据不足**（6 通过 / 0 不通过 / 2 证据不足） | **证据不足**（同左） | 0 项不通过；多态 2–16 类型相对 Off 全部通过；单态 `Polymorphic_1Types`（-57.0%，区间 -61.0%～+8.1%）与 `Monomorphic_StaticInline`（-0.2%，区间 -3.3%～+208.8%）因 Eager 进程间档位离散较大（72%/79%）记为证据不足 |
| G6 | **不通过**（35 通过 / 3 不通过 / 4 证据不足） | **不通过**（同左） | `Polymorphic_2Types` M2 慢 12.9%（稳定超限）、`ObjectCreateAndField_10k` M2 慢 22.9%，且 `SmallCalls_10` 稳定段出现 1 次编译 |
| G7 | **通过**（36/36 通过 + 10/10 Eager 参考） | **通过**（54/54 通过 + 10/10 Eager 参考） | 全部 8 组 30 分钟长测零滞留、零热窗口编译、零逐调用新增分配、堆存活差值 ≤ 8 KiB |

#### 最终发布结论

**维持默认策略为 `Eager`，`Adaptive`、`shared-osr` 与 `Tier 2` 保持内部实验开关并默认关闭。**

- 正确性、架构边界、内存与生命周期（默认档 13,078 项、性能档 516 项、Architecture 79 项、G3 18/18、G7 54/54）均已完整证明达标。
- 阻止切换默认策略的真实原因已由正式数据固化：
  1. `G1` 在当前 Eager 热路径上仍有稳定超限项（如 `FunctionFanOut_12x600` M2 +19.7%、`ClosureWriteBack_10k` +8%～9%）。
  2. `G4` 即使引入 `shared-osr`，对非单循环/含调用或短函数跨 VM 复用（14/21 M3/M3c）及一次性 CLI 端到端长耗时负载（6/8 M4）仍明显落后于 Eager。
  3. `G6` 证明 Tier 2 在双类型与对象创建场景下仍有额外开销，不适合开启。
- 本阶段任务按计划完成验收闭环；后续若要推进默认切换，需另立专项优先解决 G1 公共热路径开销与跨进程/跨实例编译复用边界。
