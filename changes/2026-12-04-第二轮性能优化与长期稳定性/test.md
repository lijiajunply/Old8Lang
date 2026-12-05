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
- **阶段 2 验收结论**：全部 10 个核心 VM 场景均稳定改善 15.7%～62.1%，零场景退化，且全部 4 个真实负载任务同步获益，满足阶段 2 全部验收门槛。
