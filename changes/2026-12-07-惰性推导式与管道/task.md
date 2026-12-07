# 任务清单

- [x] 记录推导式、管道、同步操作和并发数据流设计。
- [x] 纳入 ListWithCapacityHint(expected:1000000,min:4) 和 ListWithCapacity(1000000)。
- [x] 建立 spec/design/plan/task/test 并更新入口索引。
- [x] P0 逐项核对当前实现和语法冲突，冻结 API/类型及错误契约（结论见 design.md §8）。
- [x] P1 同步序列、AST/Visitor/解析、三后端与捕获清理（语法/解释/IL/VM 用例均实测通过，见 test.md）。
- [x] P2 同步操作及短路、重复/单次来源（Where/Select/SelectMany/Take/Skip/ToList/Any/Fold/ForEach 三端实测，见 test.md）。
- [x] P3 管道优先级、调用降级与四级测试（语法/解释/IL/VM 用例均实测通过，见 test.md）。
- [x] P4 两种容量 API、增长策略实验与三端对照（语法/解释/IL/VM 用例与容量策略 xUnit 均实测通过，见 test.md）。
- [x] P5 异步契约、背压/排序/取消/失败清理与并发操作（ParallelMap/Buffer/WithCancellation/ToListAsync/ForEachAsync 三端实测，语义由 14 项 xUnit 核心契约用例验证，见 test.md）。
- [x] P5 消费者退出资源契约：async-for 循环体内 throw/return（异步与同步桥接两种宿主）退出时 Dispose 并等待在飞回调、取消后不再启动；IL 状态机/解释器分支/VM return 展开 finally 均已修复，`async_consumer_exit_p5.old8` 三端 EXIT=0（见 test.md）。
- [x] P6 性能评估、默认档/Architecture/性能档/脚本与已实现文档收口（串行实测：默认 7762/0/3、Architecture 73/73、性能档排除既有 VMEdge 深递归崩溃后 193/193、四套脚本 121/259/227/150 全通过；性能数据与说明见 test.md）。
- [x] 审核后 P6 证据补齐：`LazyPipelineEvidenceTests` 6/6（冷/热拆分、进程级分配、保留内存、释放后存活、异步分配/延迟、编译耗时）与 Release CLI 峰值 RSS 三轮实测已写入 test.md；fixes.md 六项严重度问题与 P6 证据行均已更新。
- [x] Round 2 复审问题 R2-1～R2-7 全部修复并补回归：VM finally 自捕获异常转移判定与异常路径 return 终止、单帧捕获环境与监听器注销、晚绑定共享视图、函数返回后闭包写回同步、解释器/VM 异步生成器提前退出资源清理；定向回归 `-f` 5 个用例、`-il` 3 个、`-vm` 5 个全部 EXIT=0，`AsyncGeneratorResetTests` 2/2、释放/监听器证据 2/2、Architecture 73/73（见 test.md Round 2 节与 fixes.md）。

当前进度：P0–P6 已实现；第一轮 C1/H1–H5/M1–M6/L1–L2 与 P6 证据缺口已修复，Round 2 的 R2-1～R2-7 已按主控要求全部修复并完成定向回归（见 fixes.md、test.md）。产品修改已再次停止，待主控安排 agy 第三轮复审；复审通过后再执行整套门禁（解释/IL/VM 完整脚本、全量 xUnit 默认档、性能档、四套脚本），通过前不宣称最终门禁完成。

- [x] agy 第三轮独立复审通过，全部审核阻塞项闭环。
- [x] 复审后最终整体测试完成，真实结果见 test.md 最终整体测试节。
- [ ] 最终提交：完整性能档仍受基线 VMEdge 深递归崩溃阻塞，等待用户确认是否接受已知例外；未声称全绿。
