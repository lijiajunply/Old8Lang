# 第三轮性能与确定性验证：测试计划与记录

## 1. 当前状态（2026-12-05）

本次仅编写方案。已阅读仓库开发流程 §4.1、测试指南 §1.1/§5、API 并发入口索引及实际 barrier/await/Channel/workflow 实现；未修改运行时、测试或基准代码，未运行新的构建、基准、压力或 CI。初始工作区包含上一轮评估文档及 AGENTS 索引修改，均保留。

历史性能/失败只作为 [评估依据](../2026-12-04-第二轮性能优化与长期稳定性/assessment.md)，不写成第三轮结果。

## 2. 现有执行入口（实施时使用，本次未执行）

从仓库根执行；先核实构建产物、测试名称及发现数量，零匹配不得算通过。

```bash
# 一些 CLI 测试依赖 Debug App，先满足该前置；正式性能仍用 Release
dotnet build Old8Lang.App -c Debug
dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture'
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings

dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --warmup 10 --rounds 21 --label round3-baseline-r1 --out changes/2026-12-05-第三轮性能与确定性验证/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode --filter '*'
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --realworld --out changes/2026-12-05-第三轮性能与确定性验证/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60 --out changes/2026-12-05-第三轮性能与确定性验证/artifacts
```

分层报告 r2/r3 在独立进程改 label 顺序执行；不要并行采样。BDN 当前支持参数透传，正式 Job 与场景筛选在 A2 实施时按实际发现列表设置并记录；以上未假设新开关已存在。

barrier/await 当前专项入口：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~CyclicBarrier_PhaseCoordination_ExecutesCorrectly|FullyQualifiedName~AwaitInConditional'
```

新增压力/CPU/GC/耗时断言用例标 Category=Performance；只有关键粗阈值用例放 PerformanceSmoke，预算保持实测约 5～10 倍。默认档与性能档筛选相与，新测试若属于性能档必须显式指定 runsettings。

## 3. 必须覆盖的故障与边界

| 组别 | 故障/边界 | 结果与证据 |
|---|---|---|
| 基准/汇总 | 错误输出、空场景、少采样、子进程异常、超时、Skip/零匹配 | 非零或明确非通过状态；保留原始文件，不自动生成全绿 |
| barrier | 读得过早、worker 抛错、阶段乱序、共享列表写入竞态 | 有界等待和 Join、轨迹/精确结果，分离观测与运行时根因 |
| await | 同步/异步完成、注册竞争、分支合流、嵌套/实例隔离 | invocation/state/返回槽/终结次数，失败 seed 与反汇编 |
| VM/IL | 重绑定、动态参数/返回、混合类型/别名、异常与捕获写回 | 与原语义一致；内存/ALC/DLL 子进程按适用矩阵 |
| Channel | 空/满/超时/关闭/释放、单 writer 顺序、缺失/重复 | 唯一 ID 位图/记录、返回状态、清理与背压；不强加跨 writer 全局顺序 |
| 生命周期 | 缓存失效、宿主释放、闭包逃逸、线程结束 | 弱引用可回收、资源数量、最终版本完整 soak |

四套 .old8 按语法→解释→IL→VM 顺序执行，前一级失败停止；需要先构建 Debug CLI。用例按模式目录放置，// 注释、PrintLine 输出、负例末行 error。新增语法默认不在本轮范围，若变更需另补规范和四级专项。

## 4. 验收记录协议

- identity：提交+补丁+源码摘要+构建配置+DLL hash+实际运行时；记录本地/远程平台和工作区变更。
- correctness：命令、测试/场景数、PASS/FAIL/Skip、完整结果/故障注入、超时与原始失败，不只看进程 rc。
- performance：至少三独立进程/launch、A/B顺序、预热/样本、时间分布/分配/GC、原始警告、CPU/栈；先冻结阈值再改候选。
- soak：完整 1800 秒，预热窗口、至少每 60 秒样本、自然堆/强制 GC 存活量/工作集、资源与积压/完成量；拟沿用增长 ≤max(5 MB,10%)、静态资源增量≤16 的粗门禁，A2 按负载冻结并保留趋势检查。
- remote：当前提交 run URL、平台、步骤、发现数量、退出码及 artifacts；未运行不写通过。

产物拟放 artifacts/{identity,baseline,determinism,vm,il,channel,startup,final,soak}/；目录可按实际工具调整，但报告必须登记真实路径和命令。本次未建立虚构原始结果。

## 5. 本次方案检查与后续实测

本次检查五份方案文档的链接、阶段/任务一致性与差异空白。第三轮构建、功能、性能、长稳及远程 CI 均未执行；实施后在本文件按日期追加，不改写原始失败或历史报告。
