# 第五轮性能再验收与编译生命周期：测试计划与记录

## 1. 规划记录（2026-12-06）

本次只编写方案。参考 HEAD `57ffc3b5`；工作区已有上一轮 assessment.md 与 AGENTS 索引改动，均保留。已读 old8lang-dev、开发流程§4.1、测试指南§1.1，核对注册表/显示类、基准入口和workflow。未构建、未跑功能/性能/soak/远程CI，未改产品源码。

依据：[第三轮评估](../2026-12-05-第三轮性能与确定性验证/assessment.md)、[第四轮修复](../2026-12-06-第四轮缺口修复/test.md)。历史数值不作为本轮实测。

## 2. 现有入口（后续执行，本次未运行）

从仓库根目录执行；新churn/应用级场景在实施时接入并记录准确入口，不能假定下面已有对应新开关。

```bash
dotnet build Old8Lang.App -c Debug
dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture'
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build

dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --warmup 10 --rounds 21 --label round5-baseline-r1 --out changes/2026-12-06-第五轮性能再验收与编译生命周期/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode --filter '*'
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --realworld --out changes/2026-12-06-第五轮性能再验收与编译生命周期/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60 --out changes/2026-12-06-第五轮性能再验收与编译生命周期/artifacts
```

三轮采集在独立进程顺序改label为r2/r3，零匹配/错误输出/少样本不得算通过；汇总器逐指标校验，不只看rc。BDN筛选及Job按实际场景发现设置，不将参数名误当方法名。DLL边界筛选实施时核实发现列表和实际数量。

四套脚本从TestFiles按语法→解释→IL→VM顺序执行，前级失败停止；Debug App前置与Release计时分开。新增语法默认不在范围。用例按模式目录，//注释、PrintLine输出、负例最后一行error。

## 3. 新实验与失败路径

| 实验 | 必须记录 | 不得误判 |
|---|---|---|
| 编译churn | 次数、源码种类、宿主复用、存活委托、生成类型/注册项、GC后存活、工作集、时延 | 程序集数恒定不等于类型数不增；总分配增加不等于泄漏 |
| 回收/所有权 | 无根弱引用、仍保留闭包可调用、宿主隔离、释放竞争 | 不允许日志强引用或全局Clear制造结果 |
| 同步代价 | 独立/共享集合、单/多worker、完整结果/异常、超时/唤醒 | 写锁不保证读改写复合操作与枚举安全 |
| await | seed、源码、MoveNext/事件、线程/错误、人工故障落盘 | 零失败不等于历史问题已修复 |
| 性能候选 | 三配对原始分布、BDN警告、CPU/分配证据、编译/代码体积 | 不删退化样本，不用错误无锁程序作性能目标 |
| CI失败上传 | 隔离失败job、实际run URL、trx/日志可下载、恢复注入 | if:always静态检查不等于已实测 |

编译churn默认预热50，100/500/1000/5000检查点、每组10分钟上限；较预热增长512MiB安全停止并保留失败/中止原因，预算调整必须在执行前注明。性能/内存/并发压力标Category=Performance；smoke仅粗阈值，正常预算约实测5～10倍。

## 4. 最终验收与报告模板

- 源提交/补丁/构建配置/DLL哈希/SDK及实际runtime、平台/负载/电源，命令与起止时间。
- 每项测试与场景数量、Skip/失败/超时、完整输出或摘要校验，保存首次失败；相关无关问题按规则写Todo。
- 同端前后/同版本横向分别成表；时间均值/中位数/波动、Allocated/GC、采样窗口和工具警告明确。
- 最终执行soak完整1800秒，每60秒样本，预热窗口预先冻结；拟沿用稳态强制GC存活增长≤max(5MB,10%)、静态资源无持续增长且最终归零的粗门禁，阶段0按负载核实，趋势与结果都检查。
- 编译churn另有稳态/释放门禁，阶段1基线后、实现前冻结；不能将执行soak或单个WeakReference当作整体回收证明。
- 本地与远程只报告其实际产品树/平台的覆盖；未执行项保持未验证，不套用第三轮run。

产物拟放本目录artifacts/{identity,baseline,compile-churn,vm,closure-app,await,final,soak,ci}/；实际工具输出路径登记在报告。大型trace提供摘要/hash/复采命令和可访问附件，不删除现有Git证据。

## 5. 本次文档检查与后续结果

本次检查五份文档结构、相对链接与git diff --check；运行时代码与历史证据不变。后续实测按日期追加，当前没有第五轮通过结论。
