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
