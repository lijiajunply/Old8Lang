# 第二轮性能优化与长期稳定性：测试计划与记录

## 1. 初次规划检查（2026-12-04，历史记录）

仅编写计划；已读取上轮完成记录、原始最终报告、线程修复报告及相关基准实现。规划参考 HEAD 为 8bac55c0d776bab89fe2f0e6cf7c81b64464233c。未执行性能复测、构建或 xUnit，未修改执行代码，历史数值不能标记为本轮通过。

本次检查：五份文件齐全、相对文件链接有效、任务状态与规划一致、git diff --check 无空白错误。

## 2. 当前可用复跑入口

从仓库根目录运行；以下为后续实施命令，本次未执行。产物显式写入本 change，避免 Phase5 默认输出到上一轮文件夹。

```bash
dotnet build Old8Lang.sln --configuration Release
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --warmup 10 --rounds 21 --label round2-corrected-baseline --out changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode --filter '*'
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --realworld --out changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60 --out changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts
```

`--cross-mode --filter '*'` 是全量热执行基准，耗时较长；专项筛选在实施时用 BDN 列出的实际名称确认，不将场景参数名误当方法筛选必然生效。BDN 原始产物保留其默认输出路径，并在报告登记关联文件。

## 3. 正确性与门禁验证

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --settings Old8Lang.Tests/performance.runsettings
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture'
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --configuration Release
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --vm-report-quick
```

Benchmarks 测试执行前核实测试发现数量；零匹配不得算通过。需要时使用现有 Nightly VM 命令。功能与性能测试分开跑，避免并行负载影响结论。

阶段收尾进入 TestFiles，按语法 → 解释 → IL → VM 顺序运行四套脚本。新增/修改语法必须严格前级通过再进入下级。按模式放测试文件，// 注释、PrintLine 输出、负例最后一行 error。运行时性能用例标 Category=Performance，粗阈值 PerformanceSmoke 保持实测 5～10 倍。涉及模块装配或作用域派生时 Architecture 为必跑。

重点语义：最新 lambda 形参遮蔽、可写/逃逸捕获、动态重绑定、混合与别名集合、精确相等/Remove、异常展开、线程取消/重试/释放、宿主隔离、DLL 独立加载执行。

## 4. 记录模板

每阶段记录：提交号及补丁、机器/OS/SDK/runtime/功耗模式、命令、输入与校验方式、初始化/计时边界、原始路径、独立轮次、均值/中位数/波动、分配/GC、前后差异、功能回归和继续/回退决定。

长时测试另记预热窗口、自然堆量/强制 GC 存活量、工作集、静态资源数量、工作量与积压、曲线斜率及失败判定；并发分别报告批次时间、消息延迟样本及探针开销。

收益阈值在阶段 0 固定，调整必须先给出噪声或不可避免成本依据。校验故障注入应证明任一记录错误、输出错误或验收失败能使任务失败；已修正口径的结果与同口径 baseline 比较。

## 5. VM 专项验证矩阵（规划补充，2026-12-04）

| 方向 | 性能场景与指标 | 语义/回归 |
|---|---|---|
| 运算与分派 | 整数/浮点、分支、局部/全局、嵌套循环；HotExecute/ConstructAndExecute、指令数/分派次数、编译时间和代码体积 | 数值边界、动态运算、跳转/异常表与融合边界 |
| 函数与闭包 | 0/1/2/8 参数直接/动态调用、递归、闭包创建与读写；每调用耗时、分配斜率、缓存命中 | 默认/命名参数、重绑定、遮蔽、可写/逃逸捕获、异常展开 |
| 集合与对象 | List/Dict、索引/迭代、单态/多态、对象创建；每元素/对象成本与规模曲线 | 混合类型、共享别名、精确相等、字段访问控制与继承 |
| 真实负载 | VM CollectionFilterSum、ObjectAggregate、JSON；完整结果校验与同口径前后对照 | 输出语义、跨宿主/跨线程缓存复用、无状态污染 |
| 字节码和工具 | 编译/加载/执行分开，profiling 开/关分别验证 | 序列化往返、defer/finally、调试单步、断点及 profiler 计数 |

候选收益见 plan.md §阶段 2，阶段 0 冻结实际阈值。每个 VM 子阶段至少记录一次明确实现实验及保留/回退理由；没有达到目标不得用“已完成诊断”代替整条 VM 主线验收。关键 VM 场景三轮独立比较，原始输出登记本目录；正式性能计时关闭诊断插桩。

实施时运行现有 VirtualMachine 功能专项和 VM 性能档，具体筛选前核实用例命名与发现数量；对应命令如下（本次未执行）：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --filter 'FullyQualifiedName~Old8Lang.Tests.VirtualMachine'
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --settings Old8Lang.Tests/performance.runsettings --filter 'FullyQualifiedName~Old8Lang.Tests.VirtualMachine.Performance'
```

涉及池/缓存的修改后复跑生命周期与 30 分钟 soak，保持低分配优势；近零分配场景不得出现随循环次数线性增长的新辅助分配。以上是测试计划，未新增或执行用例。

## 6. 最新参考复测接入（2026-12-04）

已完成的独立复测见 [完整报告](../2026-12-04-VM与IL性能复测/test.md)、[汇总 JSON](../2026-12-04-VM与IL性能复测/artifacts/summary.json) 与 [命令记录](../2026-12-04-VM与IL性能复测/artifacts/commands.json)。实测提交 490222ac；Apple M4 / 16 GiB / .NET 10 / Release。三轮独立进程每轮预热 10、测量 21；采用轮中位数的中位数，非合并样本统计。Release 构建 0 警告、0 错误；240 项核心场景/阶段指标无失败，真实任务/启动/并发既有校验通过。

关键参考：VM 循环 3.9599 ms、八参调用 8.5517 ms、闭包调用 12.0884 ms；IL 对应 0.1087 / 0.1536 / 5.0909 ms。闭包创建调用 VM 3.4420 ms / 1,680,704 B，IL 3.2241 ms / 5,445,008 B。IL 闭包调用分配 4,012,264 B，VM 296 B。

本次引用不等于第二轮优化已通过：

- 未修改执行代码，快照差异不标为优化收益；正式优化前后比较仍需同口径基线。
- 未运行 BDN；IL List 三轮 0.3837 / 0.9491 / 0.3513 ms，时间门禁待稳定性确认。
- JSON 全量校验与各端工作量、编译阶段边界、真实任务执行顺序、批次/消息分位数问题尚待修正。
- 未运行修复后 30 分钟 soak、全量 xUnit 或第二轮优化实验；阶段 1～6 保持未完成。
- 阶段 0 候选收益阈值尚未正式冻结；不由跨后端速度倍数推导验收目标。

## 7. 本次文档更新检查

仅更新 spec/design/plan/task/test，未运行新的基准或修改运行时代码。检查五份文档的相对文件链接、阶段状态与 git diff --check；原始复测文件保持不变。后续在此追加第二轮优化实测结果。

## 8. 阶段 0：修正口径基线与阈值冻结（2026-12-04）

- **提交号**：`ec644586`（基于 `5d572cea` 独立提交阶段 0 基准与测量口径修正，未修改执行引擎代码）。
- **环境**：macOS 27.2.1 (Arm64)，Apple M4（10 核），.NET 10.0.0（SDK 11.0.100），Release，Workstation GC。
- **口径修正验证**：`dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --configuration Release --no-build` 43/43 通过（含 `Phase5MeasurementTests`：1,000 条 JSON 故障注入、Soak 内存/资源超限判定与 `HasFailures` 传播）。
- **原始产物**：`artifacts/baseline/cross_mode_round2-baseline-r{1,2,3}_*.json/md`、`artifacts/baseline/phase5_realworld_*.md`、`artifacts/baseline/phase5_concurrency_*.md`，BDN 产物见 `BenchmarkDotNet.Artifacts/results/`。

### 8.1 三轮独立进程基线汇总（Warmup=10, Rounds=21，轮中位数的中位数）

| Scenario | Backend.Phase | R1 (ms) | R2 (ms) | R3 (ms) | Median (ms) | Median Alloc (B) |
|---|---|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | VM.HotExecute | 4.4832 | 4.7039 | 4.5200 | 4.5200 | 480 |
| ArithmeticLoop_50k | IL.HotExecute | 0.1340 | 0.1325 | 0.1416 | 0.1340 | 2,616 |
| ArithmeticLoop_50k | IL.CompileIL / VM.CompileBytecode | 0.1892 / 0.0235 | 0.2113 / 0.0317 | 0.1972 / 0.0224 | 0.1972 / 0.0235 | 79,136 / 21,416 |
| FunctionCall_8Args_30k | VM.HotExecute | 9.5534 | 9.2312 | 10.0230 | 9.5534 | 992 |
| ClosureCall_8Captures_50k | IL.HotExecute | 6.9659 | 7.5066 | 5.2948 | 6.9659 | 4,012,264 |
| ClosureCall_8Captures_50k | VM.HotExecute | 13.4192 | 14.8104 | 12.3905 | 13.4192 | 296 |
| ClosureCreateAndCall_10k | IL.HotExecute | 3.5467 | 3.9621 | 3.4217 | 3.5467 | 5,445,008 |
| ClosureCreateAndCall_10k | VM.HotExecute | 3.7609 | 4.2760 | 3.5932 | 3.7609 | 1,680,704 |
| ObjectFieldAndMethod_20k | VM.HotExecute | 4.4150 | 4.9463 | 4.5298 | 4.5298 | 3,880 |
| ObjectCreateAndField_10k | VM.HotExecute | 4.3395 | 5.5439 | 4.2281 | 4.3395 | 1,444,544 |
| PolymorphicDispatch_10k | VM.HotExecute | 3.3854 | 3.6062 | 3.5592 | 3.5592 | 4,256 |
| CollectionList_10k | CSharp / CSharpDynamic | 0.0405 / 0.0717 | 0.0424 / 0.0727 | 0.0523 / 0.0840 | 0.0424 / 0.0727 | 131,400 / 502,456 |
| CollectionList_10k | IL.HotExecute | 0.8814 | 0.7111 | 0.9048 | 0.8814 | 1,865,032 |
| CollectionList_10k | VM.HotExecute | 3.1817 | 2.8698 | 4.1682 | 3.1817 | 1,285,008 |

### 8.2 BDN 独立进程稳态确认（WarmupCount=3, IterationCount=10）

| Scenario | Method | Mean | StdDev | Allocated |
|---|---|---:|---:|---:|
| ClosureCall_8Captures_50k | CSharp_Native | 27.95 µs | 0.685 µs | 48 B |
| ClosureCall_8Captures_50k | Il_HotExecute | 5,899.05 µs | 46.246 µs | 4,008,496 B |
| ClosureCall_8Captures_50k | Vm_HotExecute | 12,200.68 µs | 562.539 µs | 24 B |
| CollectionList_10k | CSharp_Native (`List<int>`) | 13.89 µs | 0.293 µs | 131,400 B |
| CollectionList_10k | CSharp_Dynamic (`List<object?>`) | 128.71 µs | 7.806 µs | 502,498 B |
| CollectionList_10k | Il_HotExecute | 819.41 µs | 39.008 µs | 1,864,257 B |
| CollectionList_10k | Vm_HotExecute | 2,923.00 µs | 29.946 µs | 1,285,039 B |

### 8.3 修正口径真实负载基线（真正交替轮次，JSON 全量 1,000 条独立语义校验 PASS）

- `RealWorld_JsonSerialize_1k`: CSharp 0.261 ms (119 KB) | IL 1.169 ms (675 KB) | VM 2.976 ms (1,289 KB) | Interpreter 13.999 ms (8,750 KB)
- `RealWorld_ObjectAggregate_5k`: CSharp 0.053 ms (160 KB) | CSharpDynamic 0.045 ms (251 KB) | IL 8.715 ms (4,534 KB) | VM 15.092 ms (1,301 KB)
- `RealWorld_CollectionFilterSum_5k`: CSharp 0.028 ms (37 KB) | CSharpDynamic 0.050 ms (324 KB) | IL 1.901 ms (1,594 KB) | VM 6.663 ms (802 KB)
- `RealWorld_StringFormatParse_2k`: CSharp 0.079 ms (242 KB) | IL 0.254 ms (725 KB) | VM 3.544 ms (983 KB)

### 8.4 冻结验收阈值（第二轮）

- **通用保留标准**：目标场景耗时改善 ≥15% 或分配降低 ≥50%，且三轮独立比较方向一致；相关场景不出现稳定 >5% 退化。
- **阶段 1 Soak**：30 分钟稳态强制 GC 存活量后段中位数相对前段增长 ≤ `max(5 MB, 10%)`，静态并发资源数增长 ≤ 16。
- **阶段 2 VM 主线**：2A/2B/2C 均须完成实验与回归；至少两个独立 VM 场景稳定改善 ≥15%，其中至少一个真实集合/对象任务（`RealWorld_ObjectAggregate_5k` 或 `RealWorld_CollectionFilterSum_5k`）获益。
- **阶段 3 IL 闭包**：`ClosureCall_8Captures_50k` 分配降低 ≥80%、耗时改善 ≥30%；`ClosureCreateAndCall_10k` 分配降低 ≥30%。
- **阶段 4 IL 集合/对象**：`CollectionList_10k` 或真实负载分配降低 ≥50%、耗时改善 ≥20%，至少一个真实对象聚合/过滤任务同时获益。

## 9. 阶段 1：修复后 30 分钟长期稳定性与生命周期验收（2026-12-04～2026-12-05）

- **测试提交**：`ec644586`
- **命令**：`dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60 --out changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts/soak`
- **原始产物**：`artifacts/soak/phase5_soak_30min_20261204_210407.{md,csv}` 与 `artifacts/soak/phase5_soak_30min_20261204_210453.{md,csv}`（两轮完整 30 分钟运行均退出码 0、验收结论 **PASS**）。
- **核心曲线数据（210453 轮）**：
  - 总完成工作量：VM 迭代 `12,103,520` 次、IL 迭代 `12,103,520` 次、2P2C Channel MPMC `605,176` 批（`605,176,000` 条消息、`2,420,704` 个线程生命周期）。
  - 稳态强制 GC 存活量（`ForcedLiveMB`）：`t=300s 1.21 MB` → `t=600s 1.22 MB` → `t=900s 1.22 MB` → `t=1200s 1.23 MB` → `t=1500s 1.24 MB` → `t=1740s 1.24 MB` → `t=1800s Final 1.16 MB`（完全平直，零泄漏增长）。
  - 工作集（`WorkingSetMB`）：稳态维持在 `26.8 ~ 42.9 MB`，终态 `36.75 MB`。
  - 静态并发资源数（`Threads/Payloads/Channels/TotalResources`）：全程始终 `0/0/0/0`。
- **独立生命周期回归**：新增 [VmLifecycleRetentionTests.cs](../../../Old8Lang.Tests/VirtualMachine/Performance/VmLifecycleRetentionTests.cs)，验证重复 VM 执行与逃逸闭包在 GC 后弱引用存活数为 0、线程/Channel 生命周期结束后 `ResourceManager` 资源增量归零、跨宿主复用同一字节码文件全局槽位与内联缓存互不污染。`dotnet test ... --filter "FullyQualifiedName~VmLifecycleRetentionTests"` 3/3 通过（278 ms）。

## 10. 阶段 2：VM 性能主线（2A + 2B + 2C）实测汇总（2026-12-05）

- **分阶段独立提交**：
  - 2A (`03458d59`)：外提 `ExecuteFrameLoop` 热循环 `try/catch`、寄存器化 `ip`、`FunctionMetadata.GetInstructionArray()` 指令数组缓存、`TryGetFastReturnTypeKind()` 零字符串返回类型校验、热路径 `Int` 算术与分支内联。
  - 2B (`0f9187ad`)：`ClosureEnvironment` 槽位提示 `TryGetLocalVmValueByHint` / `TrySetLocalVmValueByHint`（`Instruction.CachedClosureSlotIndex` 纯整数跨宿主安全）、单捕获零数组 `ClosureEnvironment`、`MakeClosure` 热循环内联、`VmStack` 透传消除调用热路径重复 `ThreadLocal` 查找。
  - 2C（本提交）：`ClassConstructorInlineCache` 零参数数组/零装箱栈上类构造、热循环内联 `List<object?>` / `string` / `Dictionary<object, object?>` 高频方法与 `GetIndex` / `SetIndex` 零虚调用快路径。
- **回归验证**：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~Old8Lang.Tests.VirtualMachine"` **1,226 / 1,226 全部通过**（含异常表、defer、字节码序列化、调试器、生命周期与跨宿主缓存回归）。
- **三轮独立进程前后对比（相对阶段 0 基线 `ec644586`，Warmup=10, Rounds=21）**：

| Scenario | Base VM (ms) | Stage 2 VM (ms) | 耗时变化 | Base Alloc (B) | Stage 2 Alloc (B) | 分配变化 |
|---|---:|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 4.5200 | 2.6464 | **-41.5%** | 480 | 480 | 0.0% |
| FunctionCall_8Args_30k | 9.5534 | 6.5485 | **-31.5%** | 992 | 992 | 0.0% |
| ClosureCall_8Captures_50k | 13.4192 | 9.1096 | **-32.1%** | 296 | 296 | 0.0% |
| ClosureCreateAndCall_10k | 3.7609 | 2.9930 | **-20.4%** | 1,680,704 | 1,440,736 | **-14.3%** |
| ObjectFieldAndMethod_20k | 4.5298 | 3.5677 | **-21.2%** | 3,880 | 3,880 | 0.0% |
| ObjectCreateAndField_10k | 4.3395 | 3.4664 | **-20.1%** | 1,444,544 | 1,444,544 | 0.0% |
| PolymorphicDispatch_10k | 3.5592 | 2.8793 | **-19.1%** | 4,256 | 4,256 | 0.0% |
| CollectionList_10k | 3.1817 | 1.2070 | **-62.1%** | 1,285,008 | 404,616 | **-68.5%** |
| StringConcat_2k | 0.6614 | 0.5573 | **-15.7%** | 8,056,576 | 8,056,384 | 0.0% |
| ExceptionTryCatch_10k | 1.1642 | 0.7672 | **-34.1%** | 440 | 440 | 0.0% |

- **真实负载 VM 前后对比（真正交替轮次，`artifacts/stage2c/phase5_realworld_*.md`）**：
  - `RealWorld_CollectionFilterSum_5k`：`6.663 ms / 801,808 B` → **`2.153 ms / 214,136 B`**（耗时 **-67.7%**，分配 **-73.3%**）
  - `RealWorld_ObjectAggregate_5k`：`15.092 ms / 1,301,256 B` → **`9.218 ms / 860,864 B`**（耗时 **-38.9%**，分配 **-33.8%**）
  - `RealWorld_StringFormatParse_2k`：`3.544 ms / 983,072 B` → **`2.202 ms / 774,984 B`**（耗时 **-37.9%**，分配 **-21.2%**）
  - `RealWorld_JsonSerialize_1k`：`2.976 ms / 1,289,016 B` → **`2.634 ms / 1,184,928 B`**（耗时 **-11.5%**，分配 **-8.1%**）
- **阶段 2 验收结论**：全部 10 个核心 VM 场景均稳定改善 15.7%～62.1%，零场景退化，且全部 4 个真实负载任务同步获益，满足阶段 2 的通用收益要求；闭包创建分配仅降低 14.3%，未达 20% 候选目标，且当时尚缺优化后 30 分钟 soak，不应表述为全部关卡通过。后续处置见 §12。

## 11. 阶段 3 续验：IL 闭包签名传播与验收审计（2026-12-05）

### 11.1 关卡、版本与测量边界

- 已按 AGENTS 索引读取 DEVELOPMENT_WORKFLOW §4.1、§5、§7–9，TESTING_GUIDE §1–5，Grammar §5.6.6、MODE_SUPPORT 闭包矩阵与 IL 限制；复核 spec/design/plan/task/test。此次不新增语法或公开 API，不改 CHANGELOG。
- 阶段 0 基线 `ec644586`：调用 6.9659 ms / 4,012,264 B；创建调用 3.5467 ms / 5,445,008 B。原冻结门槛保持：调用分配 -80%、耗时 -30%；创建分配 -30%；通用保留条件为耗时 -15% 或分配 -50%，独立轮次方向一致，稳定 >5% 退化须调查。
- 阶段 1 长稳已通过；阶段 2 的优化后 soak 与 14.3% 创建分配目标处置仍未关闭。本次按用户明确要求单独续验阶段 3，不据此宣告阶段 2 或整轮通过。
- 起点 `afe1b319`，初始工作区干净。阶段 3 已有 `5da73725` 实现与回归；**任务表原把 `5340222d` 写成 DLL 回归提交不准确**：它只加入动态加法调用，依赖直到 `af0466bb` 才定义的两个助手，单独构建失败（2 个 CS0117，见 `historical-5340222d-build-failure.txt`）。正式纯阶段 3 对照改用可独立构建的 `5da73725`；不修改历史提交。
- 四版本：`4a68ce76`（阶段 3 前，IL 与阶段 0 无优化差异）、`5da73725`（仅阶段 3）、`afe1b319`（包含阶段 4 的续验前版本）、工作区补丁。每个控制快照只覆盖相同场景目录以新增 `ClosureCapturedDelegate_50k`；BDN 另统一只影响场景筛选的 ComparisonBenchmarks 属性，不改测量方法。控制快照没有 .git，报告自动 Git 字段不代表提交，提交身份以 `controls.json` 和该节说明为准。
- 环境：Apple M4 / Arm64 / 10 核，macOS 27.2.1，SDK 11.0.100，目标与执行运行时 .NET 10.0.0，Release；接通电源、lowpowermode=0。未关闭用户 Rider 或系统后台任务，不能承诺机器完全空闲；环境原文见 `environment.txt`、`power-settings.txt`。
- 原 `artifacts/stage3` 含相同标签、相近时间的重叠报告，不把六个文件直接视为六个独立轮次。本次原始采样每个版本三次独立 dotnet 进程，Warmup=30、Rounds=51；初次三版本轮换执行九个进程；最后两项签名边界修复后，原 after 三轮移入 before-signature-invalidation，最终 after 独立顺序重跑三轮，另补纯阶段 3 三轮。最终表选用十二个有效进程，最终 after 与控制版本没有严格交替，这一时间顺序限制保留披露。构建、功能测试与计时分开。使用每轮中位数再求三轮中位数，原始样本与 GC 均保留。

### 11.2 分配热点、实现与回退

- 既有优化消除重复委托类型反射和常见调用参数数组，局部已知签名走 `isinst + callvirt Invoke`。本次新增定位：捕获 Delegate 后未传播签名，子 lambda 返回值降为 object，再触发调用桥接和动态数值边界装箱。可复现 50k 调用分配 **4,802,736 B**（不含报告器）；原门禁失败记录见 `captured-allocation-repro.txt`。
- 在返回类型推断前，仅为真实捕获、存储类型为 Delegate、未被形参遮蔽的名称传播委托签名与返回类型；内存与持久化生成共同使用此规则。捕获数组加载后复用已有强类型直调。未知目标、不同参数类型、实参数量不匹配等仍走原动态路径；不省略目标类型检查，不重复求值接收者和参数。
- 补齐不同返回类型重绑定的保守 object 汇合。补丁中的初次回归复现 int→string 错误强转（`return-type-repro.txt`），修复后通过；不同签名参数回退与参数副作用只执行一次均有回归。已知捕获委托的命名参数先按原逻辑重排，再走同一位置调用路径。
- 未知工厂函数值重绑定后，RHS 求值完清除旧签名，调用保持 object 动态路径；曾复现错误强转并由专项修复（`unknown-rebind-repro.txt`、`unknown-rebind-fixed.txt`）。
- 未改捕获存储与所有权，未引入新池、静态缓存或跨宿主共享状态。残余创建成本仍包括闭包数组/委托、捕获值装箱，以及 `makeAdder -> object` 动态工厂返回边界；本次不将动态工厂返回值强行收窄为静态函数类型。源码归因与定量前后测量分开，不把未做分配栈采样的各对象占比写成精确值。

### 11.3 原始独立进程对照（IL.HotExecute）

| 场景 | 4a68ce76 前基线 ms / B | 5da73725 阶段 3 ms / B | afe1b319 续验前 ms / B | 最终补丁 ms / B |
|---|---:|---:|---:|---:|
| ClosureCall_8Captures_50k | 6.4760 / 4,008,976 | 4.3872 / 8,680 | 3.7027 / 8,680 | 4.3186 / 8,680 |
| ClosureCapturedDelegate_50k | 5.0776 / 7,603,752 | 1.0812 / 4,802,824 | 1.1311 / 4,802,824 | 0.4448 / 2,824 |
| ClosureCreateAndCall_10k | 3.3802 / 5,444,968 | 1.6862 / 1,922,576 | 1.7468 / 1,922,576 | 1.6686 / 1,922,576 |

原始文件：`artifacts/stage3-verification/cross_mode_verify-{before-stage3,stage3-only,before-followup,after}-r{1,2,3}_*.json/md`。调用初始阶段 3 相对同机基线分配 **-99.78%**，创建调用分配 **-64.69%**；新增捕获委托路径相对续验前分配 **-99.94%**、轮中位耗时 **-60.68%**。这些是同端同口径数据，不引用 C# 表示差异作优化收益。

原始 ClosureCall 三轮（ms）：前基线 `6.4760 / 6.0455 / 6.5917`；纯阶段 3 `4.7037 / 4.2558 / 4.3872`；续验前 `3.2977 / 3.7027 / 4.2808`；最终 `4.4790 / 4.3186 / 4.0137`。相对续验前轮中位数 +16.6%，但第三轮方向反转；原始调用 CV 最高约 58%、创建约 58%，不能据此判定稳定退化或精确耗时目标通过。继续用 BDN 的独立 launch 检查。

内存 CompileIL 阶段排除解析；最终补丁三轮中位如下（耗时也有噪声，不据小差异宣称编译加速）：

| 场景 | 最终编译 ms | 最终编译分配 B |
|---|---:|---:|
| ClosureCall_8Captures_50k | 0.8845 | 208,712 |
| ClosureCapturedDelegate_50k | 0.1929 | 123,376 |
| ClosureCreateAndCall_10k | 0.1910 | 113,552 |


### 11.4 三类运行边界与功能回归

- 初始闭包回归 19/19 通过（`initial-closure-tests.txt`）。最终专项含直接/动态调用、0/1/2/8 参数、形参遮蔽、不同签名与不同返回类型重绑定、命名参数、嵌套逃逸实例隔离、可写捕获、参数副作用：**24 通过、1 项已知失败显式跳过**（`unknown-rebind-fixed.txt`）。
- 参数化用例分别运行内存编译执行、DLL `AssemblyLoadContext` 加载执行、全新 dotnet 子进程。DLL 不依赖编译进程注册表；完整匹配输出，检查退出码，10 秒超时终止子进程，输出双流异步读取。持久化含 9 个正常用例（原有循环 + 8 个参数化用例）；可写逃逸捕获单列失败，不计作通过。
- **既有失败**：`make` 返回累加闭包，连续两次调用期望 102，内存 IL 正确，DLL 为 101。`afe1b319` 同样 5 通过、1 失败（当时矩阵不含后来补的命名实参与两类返回类型重绑定用例），证明本次补丁前已存在；根因为显示类字段读入局部槽后未写回。按硬规则 6 登记 `changes/Todo.md`，保留期望 102 的 Skip 回归，不在本次顺手修捕获存储。
- 新 `TestFiles/CompilerTests/typed_captured_delegate.old8` 按 `-s → -f → -il → -vm` 顺序均 rc=0，执行输出均 1122，并用 Assert 校验逃逸与重绑定结果。未新增语法，无 AST/Visitor 重生成。
- 分配粗门禁标 `PerformanceSmoke`：50k 调用阈值 25,000 B，约专项实测 2.8 KB 的 9 倍；拦截每调用装箱退化，不用严格计时门禁。

### 11.5 可复跑命令与原始产物

从仓库根运行：

```bash
# 构建历史快照，逐个独立进程测量；保留历史基线，不覆盖阶段 0 产物
python3 changes/2026-12-04-第二轮性能优化与长期稳定性/verify-stage3.py
# BDN：每场景 3 个 launch，详情见下节采样配置
python3 changes/2026-12-04-第二轮性能优化与长期稳定性/verify-stage3.py --reuse-controls --bdn-only

dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --filter 'FullyQualifiedName~TypedClosureOptimizationTests'
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture'
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build
# 对本次模式通用脚本按顺序逐条执行
# dotnet Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -s|-f|-il|-vm TestFiles/CompilerTests/typed_captured_delegate.old8
```

完整日志、原始 JSON、控制快照说明、环境与补丁身份均位于 `artifacts/stage3-verification/`。首次 BDN 因覆盖筛选属性后保留旧 mtime、增量构建未重编译而列出 11 个场景，已中止并保存为 `bdn-before-stage3-aborted-selector`；脚本改为 copyfile + touch，正式运行核实每版本只发现 3 个场景。中止的 BDN 不纳入结果。

### 11.6 BDN 核查与保留决定

正式 BDN 每版本发现并执行 3 个场景，每场景 3 个独立 launch；WarmupCount=5、IterationCount=15、IterationTime=100ms。最终 after 为最后签名失效补丁重新构建运行；各版本每次迭代都校验完整结果。均值 / 标准差（ms）与分配（B）：

| 场景 | 前基线 Mean ± SD / B | 纯阶段 3 Mean ± SD / B | 续验前 Mean ± SD / B | 最终 Mean ± SD / B |
|---|---:|---:|---:|---:|
| ClosureCall_8Captures_50k | 7.4827 ± 1.5097 / 4,009,007 | 4.0190 ± 0.0380 / 7,680 | 3.9918 ± 0.3186 / 7,717 | 3.7709 ± 0.2043 / 7,717 |
| ClosureCapturedDelegate_50k | 6.6460 ± 3.1119 / 7,603,827 | 0.9879 ± 0.0048 / 4,802,394 | 0.9872 ± 0.0081 / 4,802,394 | 0.3677 ± 0.0066 / 1,797 |
| ClosureCreateAndCall_10k | 2.8323 ± 0.0700 / 5,442,298 | 1.6169 ± 0.0136 / 1,921,786 | 1.6076 ± 0.0175 / 1,921,786 | 1.6134 ± 0.0199 / 1,921,786 |

- 纯阶段 3 对前基线：调用均值 **-46.29%**、分配 **-99.81%**；创建均值 **-42.91%**、分配 **-64.69%**。三次 launch 的调用中位数由 `5.7998 / 8.3637 / 8.4627` 降为 `3.9929 / 4.0547 / 4.0020`，三次方向一致，分别约 -31.2% / -51.5% / -52.7%。满足原调用 -30% / 分配 -80%、创建分配 -30% 候选目标。
- 最终补丁对续验前：新增捕获委托调用均值 `0.9872 → 0.3677 ms`（**-62.75%**）、分配 `4,802,394 → 1,797 B`（**-99.96%**）；各 launch 中位数 `0.9863 / 0.9842 / 0.9837 → 0.3620 / 0.3632 / 0.3756 ms`，三次均改善。原调用均值 **-5.53%**，创建均值 **+0.36%**；未复现原始低样本报告所暗示的稳定 >5% 退化，分配无退化。
- 统计限制：BDN 报告部分最短迭代不足推荐的 100ms，前基线存在多峰与较高标准差；保留所有警告及完整样本，百分比是本环境下测量值，不作普遍速度承诺。不同报告器的固定开销不同，仅在各自同口径内比较分配，不把原始 2,824 B 与 BDN 1,797 B 作额外收益。详见 `bdn-summary.json` 的各 launch 中位数与原始 `bdn-*/results/*full-compressed.json`。
- **保留**既有阶段 3 类型缓存、强类型直调与动态小参数回退；**保留**本次捕获签名传播、返回类型保守汇合、未知绑定签名失效与命名参数处理。无候选因无收益被回退，捕获存储模型未改；动态目标和不可靠签名继续回退。
- **阶段 3 性能目标达标，完整语义总验收仍未通过**：DLL 可写逃逸捕获的既有失败尚未修复，显式 Skip 不等于通过；已记录 Todo 与回归入口。阶段 2 soak、阶段 4 及整轮收尾仍按原计划待办，不因本节结论勾选完成。

### 11.7 最终功能门禁

最终补丁顺序执行，全部命令退出码 0，详情见同名 .txt 日志：

| 检查 | 结果 |
|---|---|
| Release 全解决方案构建 | 0 警告、0 错误 |
| 默认 xUnit | **7,544 通过 / 4 跳过 / 0 失败**，总计 7,548；四个 Skip 包括 3 个原有递归用例与本次显式登记的既有 DLL 捕获缺陷 |
| 阶段 3 专项 | **24 通过 / 1 跳过 / 0 失败** |
| Architecture | **73/73** |
| 性能档筛选闭包分配 smoke | **1/1**，无零匹配 |
| Benchmarks 测量设施 | **43/43** |
| 最终 .old8 用例 `-s → -f → -il → -vm` | 四次 rc=0，执行模式完整断言通过、输出 1122 |

本阶段未运行全量性能档、四套完整 .old8 脚本或优化后 30 分钟 soak；这些仍属于阶段 2 补验/阶段 6，不将上述单例验证称为全量脚本通过。最终代码补丁与 SHA-256 身份见 `code.patch` / `patch-identity.json`；初次默认档 TRX 已压缩保存，最终默认档结果以 final-default.txt 为准。验证脚本额外核查 BDN 导出的 3 个场景均有统计样本与 3 个独立 launch，并拒绝沿用旧结果；本次四版本共 36 个 launch 已核实。


## 12. 阶段 2～3 收尾（2026-12-05，完成）

### 12.1 范围、版本与阶段 2 保留决定

本次补齐阶段 2 优化后长期验收和未达候选目标处置，以及阶段 3 DLL 可写逃逸捕获总验收缺口。阶段 4～6 不因此标记完成。原阶段 3 的性能原始样本和 BDN 不覆盖、不重算，本次内存 IL 的环境读取仍发射 arg0，未改其运行期表示；DLL 改为每实例环境数组，不能用既有内存数据承诺 DLL 性能。

版本/SDK/runtime/代码 SHA-256 与补丁见 `artifacts/stage2-3-completion/identity.json`、`code.patch`。测试日志与新 soak 独立保存在该目录，旧 soak 仍只证明原版本。

阶段 2 创建调用：原三轮中位分配 1,680,704 → 1,440,736 B，减少 239,968 B（14.3%），耗时 3.7609 → 2.9930 ms（-20.4%）。单捕获内联只移除了每次创建的辅助 UpValueCell[1] 数组；环境、ClosureValue、共享 UpValueCell 等仍需承载逃逸与可写生命周期，未做分配栈逐对象定量。**20% 候选分配目标未达，按通用收益标准保留优化并关闭候选**，不降低原门槛、不把仍可能逃逸的环境强行池化。其余 VM 场景及真实负载的既有收益见 §10。

### 12.2 阶段 3 DLL 修复与回归

先解除 Skip 运行最小回归，得到 rc=1、期望 102 / 实际 101，日志 `writable-before.txt`。显示类改为持有每实例 object[] 环境，Invoke 从内部局部槽取得数组引用并直接读写现有 CapturedLocals，避免把捕获值复制到普通局部变量；不依赖返回时同步。数组创建复用内存编译路径，形参遮蔽与嵌套快照语义保持一致，无新静态池或缓存。捕获类型推断和委托强类型直调仍保留。

初次专项 **29/29 通过，无 Skip**（`closure-tests.txt`）：包括原先失败的 102 回归，以及提前返回/实例隔离、异常后继续调用、嵌套逃逸的重复调用、同名形参四类新增回归。新增用例均验证内存编译、DLL 在可回收 ALC 中加载和全新 dotnet 子进程；子进程核对完整输出和退出码。`writable_escaping_capture.old8` 与原 `typed_captured_delegate.old8` 按 `-s → -f → -il → -vm` 顺序全部 rc=0（`old8-cases.txt`）。

### 12.3 功能与测量设施门禁

| 检查 | 本次结果 | 日志 |
|---|---|---|
| 最终 Release 解决方案构建 | 0 警告 / 0 错误 | final-build.txt |
| 最终默认 xUnit | 7,550 通过 / 3 个原有递归 Skip / 0 失败 | final-default-tests.txt |
| 最终 IL 闭包专项 | 30/30，无 Skip | final-closure-tests.txt |
| 最终 Architecture | 73/73 | final-architecture-tests.txt |
| VM 专项 | 1,226/1,226 | vm-tests.txt |
| Benchmarks 测量设施 | 43/43 | benchmark-tests.txt |
| 最终两个专项 .old8 四模式 | 8 次 rc=0 | final-old8-cases.txt |
| 全量语法脚本（Debug） | 91/91 | syntax-suite.txt |
| 全量解释脚本（Debug） | 190/190 | interpreter-suite.txt |
| 最终全量 IL 脚本（Debug） | 157/157 | final-compiler-suite.txt |
| 全量 VM 脚本（Debug） | 80/80 | vm-suite.txt |
| 最终性能档 VM/闭包 smoke | 7/7，无零匹配 | final-performance-smoke.txt |
| 扩展 VM 性能档 | 104 通过 / 1 项既有测试口径失败 | vm-performance-tests.txt |

### 12.4 优化后 30 分钟 soak

命令：`dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60 --out changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts/stage2-3-completion/soak`。

使用最终 VM/Runtime 运行时代码（最后 Compiler 赋值补丁的边界见 §12.7），预热 120 秒，每 60 秒采样；冻结判定仍为稳态强制 GC 存活量后半段中位数相对前半段增长 ≤ max(5 MB, 10%)、静态资源无持续增长。自然堆与 Forced Live 分开记录，执行 VM/IL 对象脚本和 VM 2P2C Channel，校验每批结果。运行期间另进程执行功能回归和 Debug 构建，不将本轮工作量换算为正式吞吐或性能收益。完整运行 **1,800 秒、31 个采样点、7 个稳态强制 GC 样本，runner rc=0 / PASS**。VM 与 IL 各执行 17,146,000 次对象脚本、857,300 批 2P2C 并发任务（每批 1,000 消息），每批校验通过。存活量前半段中位数 **1.23 MB**、后半段 **1.24 MB**，增加 **0.01 MB**，低于冻结上限 5 MB；终态 **1.16 MB**。所有采样点的 Threads / ThreadPayloads / Channels / ActiveResources 均为 **0**，未见随已完成工作量持续增长。

原始报告与 CSV：`artifacts/stage2-3-completion/soak/phase5_soak_30min_20261205_103846.{md,csv}`。额外 CSV 审计通过完整时长、相邻样本间隔、工作量单调及资源全部释放检查（`soak-audit.json` / `soak-audit.txt`）；曲线见 [内存与资源曲线](artifacts/stage2-3-completion/soak-curve.svg)。没有用两分钟结果替代长期验收，也没有调整阈值放行。

**阶段 2 按通用收益、功能与最终 VM 长期稳定性关卡收尾；阶段 3 按既有性能证据、最后语义修复及三类运行边界收尾。**闭包创建分配 20% 候选目标未达的保留决定见 §12.1；完整相关 VM 性能档的单项失败仍按 §12.5 留在 Todo，不以本结论宣称全部性能测试通过。阶段 4～6 保持独立待办。


### 12.5 扩展性能档的既有失败

完整相关 VM 性能档 rc=1，104/105 通过，`VMMemoryUsageTests.MemoryUsage_StringAllocation_MemoryIncreases` 的 `memoryIncrease > 0` 失败（-11,458,184 B）；单项独立进程复跑同样失败（-11,892,248 B）。旧控制快照 afe1b319 的同一测试源文件字节一致，单项复跑也失败（-10,306,064 B），日志为 `vm-performance-tests.txt`、`string-memory-isolated.txt`、`string-memory-baseline.txt`。该测试比较两次强制 GC 后的全进程存活堆，旧对象被回收时允许净减少，不能用正增量判定是否正确分配。此项登记 Todo，不修改断言或称完整性能档全绿；不与 soak 的预热后多点长期增长门禁混为一谈。

补充基线核对：阶段 2 前 `ec644586` 的同源测试首次构建运行及三轮 `--no-build` 独立进程均通过；阶段 2 后、此次收尾前 `afe1b319` 和当前版本失败。因此不能声称该断言在优化前也失败，亦不将符号变化自动认定为泄漏或速度回退。保留 `pre-stage2-control.json` 与 `string-memory-pre-stage2*.txt`，后续独立修正测量方法。本次未改 VM 执行代码或该测试。


### 12.6 本次复跑命令

从仓库根执行；全套脚本使用 Debug 产物，其余门禁与 soak 使用 Release 产物：

```bash
dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter FullyQualifiedName~TypedClosureOptimizationTests
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter FullyQualifiedName~Old8Lang.Tests.VirtualMachine
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter FullyQualifiedName~Old8Lang.Tests.Architecture
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings --filter 'FullyQualifiedName~VMPerformanceSmokeTests|FullyQualifiedName~CapturedDelegate_KnownSignature_DoesNotAllocatePerCall'
# 扩展性能档：本次 104 通过 / 1 项口径失败，见 §12.5
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings --filter FullyQualifiedName~Old8Lang.Tests.VirtualMachine

dotnet build Old8Lang.App -c Debug
cd TestFiles
./run_syntax_tests.sh --no-build
./run_interpreter_tests.sh --no-build
./run_compiler_tests.sh --no-build
./run_vm_tests.sh --no-build
```

soak 命令见 §12.4；完成后 `python3 changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts/stage2-3-completion/audit-soak.py` 额外检查完整时长、采样间隔、结果/工作量单调及资源全部释放，并生成 CSV 审计 JSON 与内存曲线。报告原始未舍入判定仍以 runner 为准，CSV 仅保留小数点后两位。


### 12.7 最后复核：捕获函数值重绑定

代码复核新增第五类可写捕获回归：闭包内部将捕获的 f 赋为新 lambda，后续两次调用必须读取新绑定。先复现期望 122、实际 111（`captured-rebind-before.txt`），原因是 lambda 赋值创建同名局部，但读取优先命中 CapturedLocals。现改为 RHS 求值一次后写回原捕获槽，继续登记签名及保守返回类型汇合；不新增缓存或绕过类型检查。修复后 **30/30** 专项无 Skip，新增用例同样覆盖内存、ALC DLL 与子进程，最终默认档 **7,550 通过 / 3 原有 Skip / 0 失败**。专项 .old8 增加同一断言，四模式按顺序均通过。初次和最终日志分别保留，最终结果以 final-* 为准。

30 分钟 soak 在该最后赋值补丁前启动：`soak-identity.json` / `soak-code.patch` 保留其身份，`identity.json` / `code.patch` 为最终补丁。最终 VM 与 Runtime Release DLL 的 SHA-256 均与 soak 完全一致，故它直接覆盖阶段 2 的最终 VM 优化；Compiler 增加捕获 lambda 赋值修复，最终 IL/DLL 的捕获语义由上述三类执行边界验证，不声称该 DLL 补丁跑过长期 soak。

## 13. 阶段 4：IL 集合与对象聚合复验（2026-12-05）

对照为 `3d8a0761` 同一代码树：before 关闭原阶段 4 静态 List 与累加发射候选，entry 保留原候选，after 为本次补丁；三者统一专项场景，保留阶段 3 修复。源和二进制身份、原始样本、命令及环境见 `artifacts/stage4-completion/` 和 `verify-stage4.py`。Apple M4、.NET 10、交流电，后台应用仍有活动。

原静态 List 快路径未命中动态 object 接收者，运算赋值走另一发射入口。新实现对动态原生 List 的 Add/Count 等进行运行期检查，并将 int/object 累加接入运算赋值入口；不匹配的接收者和动态值沿用通用回退，保留单次求值、溢出及包装值语义。

三轮独立进程，每轮预热 30 次、采样 51 次，18 场景全部后端结果校验通过。10k List 的 IL 轮中位数的中位数为 0.4402 → 0.1753 ms、1,865,032 → 745,032 B；5k 过滤为 0.3366 → 0.1995 ms、1,593,912 → 1,087,152 B。List 分配降低 60.1%、时间降低 60.2%；过滤分配降低 31.8%、时间降低 40.7%。分解和 1k/5k/10k/20k 数据见 `artifacts/stage4-completion/summary.md`。分配随规模近线性增长；含噪声计时不单独证明复杂度。

BDN 三个 launch、15 次预热、25 次采样、250 ms：10k List 均值 744.7 → 235.4 µs，分配约 1.86 MB → 0.74 MB；5k 过滤 319.8 → 202.8 µs、约 1.59 MB → 1.09 MB。5k 对象聚合原始 after 第三个 launch 波动明显，均值 1202.3 → 1444.0 µs，不能视作稳定收益；分配约降低 12.4%。List 达到候选时间和分配门槛，过滤任务同时受益，保留优化；对象聚合不声称达到候选目标。

`dotnet build Old8Lang.sln` 通过；专项 xUnit 14/14，默认档复跑 7564 通过、3 原有 Skip；Benchmarks 测试 43/43，Architecture 73/73；语法、解释、IL、VM 专项 `.old8` 按顺序通过。首次默认档 await 测试一次失败，单项前后各三次及全量复跑通过，已记 Todo。DLL 非集合动态回退和累加在可回收 ALC 与独立进程通过；涉及 List/Dictionary 的 DLL 测试在候选关闭基线与当前版均因泛型 TypeRef 报 TypeLoadException（4 失败、1 通过），属于未解决的持久化集合验收缺口，已记 Todo，不计通过。嵌套 JSON 往返和 VM 捕获集合下标赋值的既有失败也已记录 Todo；平坦字典 JSON 往返、字典转类、混合类型、别名、Remove 返回值与精确相等通过三模式验证。

对象聚合独立 BDN 复测 before/after 均值 1.390 / 1.324 ms，标准差 0.120 / 0.359 ms；波动超过收益，时间收益未证实，保留原始退化轮次。

补充 BDN 单 launch 规模采样全部通过（原始数据 `bdn-scaling-after/`）：List 1k/5k/10k/20k 分配约 64.6/364.2/726.7/1451.6 KB；过滤 约 205.9/1060.8/2119.5/4236.7 KB；对象约 767.8/3880.3/7758.9/15515.4 KB。10k→20k 时间分别约 2.07/1.87/2.00 倍，分配约 2 倍；不同进程波动和 GC 成本使小规模时间比例不可简单外推，未见整表复制导致的二次增长证据。

## 14. 阶段 5：启动与并发诊断结案（2026-12-05）

本次从已完成阶段 4 的干净工作区继续；起始提交、平台、.NET 信息与二进制 SHA-256 见 `artifacts/completion/identity.json`。工具源保存在 `diagnostics/`，未修改 Runtime/Compiler/VM/Concurrency/Hosting 执行代码。正式诊断期间未并行运行本任务的构建或测试；后台编辑器等系统活动未隔离。原始三轮数据与汇总见 [诊断汇总](artifacts/completion/diagnostics-summary.md)。

### 14.1 启动候选：延期延迟模块装配

相同父进程计时边界，从创建子进程到退出，五入口轮换，各 11 个独立进程，OS 文件缓存可能为热。短脚本校验结果 4950；最小 .NET 控制只打印同样结果，不进入宿主方法。中位：最小控制 **26.184 ms**、宿主 VM 探针 **211.252 ms**、CLI `-f` **209.229 ms**、`-il` **236.549 ms**、`-vm` **231.400 ms**。

宿主探针分段中位：构建器 0.728 ms、模块注册 **1.834 ms**、宿主/解释器 4.356 ms、首次解析 **140.345 ms**、字节码编译 7.256 ms、VM 创建/执行 19.535 ms。分段包含首次 JIT/加载，并漏掉进入分段方法前的 JIT；不能把总和当作完整 CLI 归因，也不能把最小控制与 CLI 的差全部归给模块。

**决定**：模块注册不足实际 CLI 的 1%，即使消除也不足冻结的 ≥10% 端到端目标；延期延迟装配。首次解析/JIT/基础设施初始化需进一步定位，登记 Todo，不在证据不足时修改加载和宿主隔离。未实施运行时候选，无代码优化前后收益可报。

### 14.2 并发候选：延期引擎改动，保留应用分片诊断

Native C# / ResourceManager / VM，1/2/4/8P+C，共享与分片 Channel，固定 40k 与每工作者 10k 两种规模；三轮独立进程，每配置预热 3 次、测 11 次。**1,584 个正式批次**及预热均校验数量与校验和，runner rc=0。消息为 `i%1000`、容量 2048、object 表示；数量+校验和不证明逐条唯一性，不冒充带消息 ID 的完整一致性协议。

固定 40k 的轮中位数的中位数（1/2/4/8P+C，ms）：

| 实现 | 共享 | 分片 |
|---|---|---|
| Native C# | 1.834 / 3.282 / 4.288 / 4.900 | 2.329 / 1.644 / 1.212 / 1.405 |
| ResourceManager | 6.172 / 9.114 / 14.606 / 15.143 | 5.914 / 2.624 / 2.456 / 2.065 |
| VM | 25.984 / 17.571 / 20.399 / 21.229 | 26.522 / 17.799 / 6.812 / 7.611 |

原生共享 Channel 也有竞争扩展平台，不能将 VM 平台全部归因为语言调度。ResourceManager 包装与接收轮询仍有额外成本。Native/ResourceManager 使用相同专用 Thread+启动门，VM 使用既有线程池；接收路径分别为 ReadAsync、无限等待、VM 10ms 轮询，跨后端差值包含调度、包装和等待策略，不能称作严格锁成本。原始数据保留进程 CPU 时间，但未取得锁栈归因。

**决定**：透明分片会改变消息路由与跨分片顺序，不作为公开共享 Channel 的引擎替换。调度/锁候选延期到语义等价方案与更细归因完成之后；应用显式分片的实验数据保留。阶段 5 按计划允许“仅诊断结案”，没有选中实施候选，因此实现/A-B 子项不适用；没有声称 ≥15% 的代码优化收益。

复跑（仓库根，先构建；不要与其它测试并行采样）：

```bash
dotnet build Old8Lang.sln -c Release
dotnet build changes/2026-12-04-第二轮性能优化与长期稳定性/diagnostics/Diagnostics.csproj -c Release
python3 changes/2026-12-04-第二轮性能优化与长期稳定性/diagnostics/run.py
python3 changes/2026-12-04-第二轮性能优化与长期稳定性/diagnostics/summarize.py
```

## 15. 阶段 6：门禁与最终验证（2026-12-05）

### 15.1 门禁、基线与执行边界

新加 `Round2PerformanceSmokeTests` 的 6 个参数案例，先预热 10 次、再测一次执行，编译与结果读取不计入分配窗口，每次检查精确结果。分配计数来自当前线程，只用于这些无并发的负载；并发另用全进程计数。预算固定在源中，不自动覆盖，均为 Release / Apple M4 / .NET 10 的本 change 同端记录约 5～10 倍：

| 场景 | VM 分配基线 / 预算 B | IL 分配基线 / 预算 B | 证据 |
|---|---:|---:|---|
| 10k List 构建与索引 | 404,616 / 2,050,000 | 745,032 / 3,750,000 | §10 / §13 |
| 10k 逃逸闭包创建调用 | 1,440,736 / 7,250,000 | 1,922,576 / 16,000,000 | §10 / §11 |
| 5k 对象聚合 | 860,864 / 4,350,000 | 3,973,936 / 20,000,000 | §10 / §13 |

所有新案例另有 250ms 的灾难性耗时上限，它不是精确性能验收阈值。VM 算术/八参/多捕获/对象成员沿用 `VMPerformanceSmokeTests`；IL 捕获委托沿用 `CapturedDelegate_KnownSignature_DoesNotAllocatePerCall`，50k 调用分配预算 25,000 B。细微变化仍交给同平台独立进程与 BDN，不承诺粗门禁能检出每一个候选回退。

新增 `.github/workflows/performance-regression.yml`：PR 运行 smoke 与测量设施校验；夜间/手动入口串行运行生命周期、跨模式采样、并发诊断、30 分钟 soak，保存原始产物。GitHub hosted runner 与本机平台不同，采样结果用于趋势，不拿 Apple M4 数字作远程精确计时硬阈值。已本地解析 YAML；**远程 workflow 尚未执行**，不算远程通过。既有字符串存活堆断言不在这个定向夜间门禁中，不借此声称完整性能档全绿。

`PERFORMANCE_GUIDE.md` 已移除固定模式倍数与无来源示例耗时，改为按场景引用本轮证据，明确动态/静态路径、冷启动/热执行、分配/存活量、异常成本和 DLL 边界。无公开语法/API 变化，不写 CHANGELOG。

### 15.2 实测结果与失败边界

本次常规测试/构建在诊断采样完成后执行。相关性能档用于断言回归，并行有 `.old8` 功能套件运行；不从其墙钟数字计算优化收益。

| 检查 | 结果 | 日志（artifacts/completion/） |
|---|---|---|
| Release 解决方案构建 | 0 警告 / 0 错误 | build.txt / final-build.txt |
| Debug CLI 构建 | 0 警告 / 0 错误 | debug-build.txt |
| 默认 xUnit | 7,570 通过 / 3 原有递归 Skip / 0 失败 | default-tests.txt |
| Benchmarks 测量设施 | 43/43 | benchmark-tests.txt |
| Architecture | 73/73 | architecture-tests.txt |
| IL 闭包/集合边界 | 44/44，无 Skip；包括现有内存、ALC DLL、子进程案例 | il-boundary-tests.txt |
| 全部 PerformanceSmoke（PR 同命令） | 18/18，无 Skip、无零匹配 | smoke-tests.txt |
| 相关完整性能筛选 | 111 通过 / 1 失败（共 112） | related-performance-tests.txt |
| 多读者失败项三次单项独立进程复跑 | 0/3 通过，均实际最大重叠度 1 | readers-isolated-{0,1,2}.txt |
| 持久化集合 DLL 专项复核 | 编译 rc=0；执行 rc=-6 / TypeLoadException | persisted-collection-gap.txt |
| workflow YAML 本地校验 | 通过；远程未执行 | workflow-validation.txt |

新增六个 smoke 案例的本轮执行分配分别为 VM/IL List **404,176 / 743,912 B**、VM/IL 闭包创建 **1,440,000 / 1,441,456 B**、VM/IL 对象聚合 **851,384 / 3,973,848 B**，均低于预设预算。此单次门禁结果不是新的优化收益基线。

失败项明确保留：

1. **多读者性能测试**：`ReadWriteLock_MultipleReaders_ExecutesCorrectly` 期望至少两个读者重叠、实际 1，相关性能档首轮与三次单项独立进程复跑均失败。用例以固定 Sleep(400)/Sleep(1000) 观察重叠，无启动屏障或 Join 保证；可能受调度影响，但尚未证明这是唯一根因。本次未修改此测试或并发执行代码，不声称已证明锁实现退化或已解决。已登记 Todo。
2. **持久化集合 DLL**：阶段 4 已记录的泛型 TypeRef 指向 System.Runtime 的缺口仍在，当前 Dictionary 案例执行报 TypeLoadException。44 项边界回归只证明其实际覆盖案例通过，不包括这条失败，不用跳过或替换用例把它计为通过。
3. **此前字符串存活堆断言**：本次 `MemoryUsage_StringAllocation_MemoryIncreases` 通过；保留 §12.5 的历史失败与测量风险，不以一次通过证明它已修复，也不清掉 Todo。

本轮新交付没有修改执行后端/并发运行时代码或新增缓存所有者；未重复运行 30 分钟 soak，仍仅引用 §12 已记录版本及覆盖边界，不扩展到本次未实测的二进制。阶段 4 的 DLL 集合/嵌套 JSON/VM 捕获集合问题与本次新发现的问题按 AGENTS 硬规则 6 留在 Todo，未顺手修改。

复跑主要命令：

```bash
dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter FullyQualifiedName~Old8Lang.Tests.Architecture
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~TypedClosureOptimizationTests|FullyQualifiedName~Stage4CollectionOptimizationTests'
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'Category=PerformanceSmoke'
# 本次 rc=1，失败项保留，不作为全绿门禁报告：
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings --filter 'FullyQualifiedName~Old8Lang.Tests.VirtualMachine|FullyQualifiedName~Round2PerformanceSmokeTests|FullyQualifiedName~CapturedDelegate_KnownSignature_DoesNotAllocatePerCall'
```

四套脚本先构建 Debug CLI，再从 TestFiles 按语法 → 解释 → IL → VM 顺序执行 `bash run_<模式>_tests.sh --no-build`；全部结果见下节。


### 15.3 最终套件与结论

四套脚本严格依次执行，上一套 rc=0 后才进入下一套：

| 套件 | 结果 | 日志 |
|---|---:|---|
| 语法 | 92/92，rc=0 | artifacts/completion/syntax-suite.txt |
| 解释 | 191/191，rc=0 | artifacts/completion/interpreter-suite.txt |
| IL | 158/158，rc=0 | artifacts/completion/compiler-suite.txt |
| VM | 81/81，rc=0 | artifacts/completion/vm-suite.txt |

最后 Release 构建再次 0 警告 / 0 错误；`git diff --check` 通过。阶段 5 诊断和阶段 6 门禁/文档交付已完成。**整轮全绿验收未完成**：持久化集合 DLL 与多读者性能测试仍未通过，task.md 保留总验收未勾选，未以其它通过项抵消这些失败。原始性能收益及候选未达、延期与失败均保留；没有新增公开语法/API 或放宽断言，没有宣称远程 workflow 或最终所有二进制已完成长期 soak。
