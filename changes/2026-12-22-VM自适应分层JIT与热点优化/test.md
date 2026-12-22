# 验证计划与实测记录

截至 2026-12-22，只有第 1 节的前期实验和第 6 节的方案自检属于已执行工作。T01–T12、G1–G7 均为后续开发验收项。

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
