# 解释器性能基线

2026-12-24 · 待评审 · 基线 `f812cf122` · 仅设计

[设计](design.md) · [计划](plan.md) · [任务](task.md) · [验证](plan.md#实施验证)

## 要解决的问题

一段短脚本用时增加，可能出在进程启动、创建解释器、解析或执行。现有 [InterpreterBenchmarkBase](../../Old8Lang.Benchmarks/Benchmarks/Interpreter/InterpreterBenchmarkBase.cs) 的 ExecuteCode 把 Build 与 Run 放在一起。[CrossModeBaselineRunner](../../Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeBaselineRunner.cs) 的解释器采样复用 AST，每次计时内仍会创建解释器、读回结果并校验。二者保留原口径，新增可区分各段的基线。

首轮交付可复现的基准、原始样本和一份决定优化顺序的报告。暂不做变量槽位化、调用缓存、对象池、解析器或 GC 调整。未测量前不承诺提速倍数。

## 交付与验收

| 编号 | 要求 |
|---|---|
| A1 | 分开记录新进程、解释器创建、Build、首次执行、复用 AST 执行、持久会话。不能从两个中位数相减推导阶段耗时 |
| A2 | 所有场景有独立期望值。每个样本在计时外核对结果及相关副作用，错误结果、零发现和丢样不得形成有效基线 |
| A3 | 每次保存基线提交、工作区状态、运行环境、参数、源码标识、时间和适用的分配数据。能从原始样本重算汇总 |
| A4 | 同机两次独立基线可比较。噪声过大时报告“不确定”，不自动放宽预算，不在普通 PR 加入精细耗时断言 |
| A5 | 至少解释一个场景的成本来源，并列出有证据的下一步实验。证据不足时标明待验证假设及补测方法 |

## 使用方式

开发者从 Old8Lang.Benchmarks 运行。报告保留现有跨模式数据，用独立阶段名区分新结果。优先回答“小脚本慢在哪里”和“长时间重复执行时哪些成本仍会产生”。

## 主线衔接（2026-12-28）

主线已包含[会话验证](../../Old8Lang.Benchmarks/Benchmarks/Interpreter/Verification/InterpreterSessionProbes.cs)和[子进程采样](../../Old8Lang.Benchmarks/Benchmarks/Interpreter/Sampling/InterpreterSubprocessRunner.cs)。原方案、[任务清单](task.md)与[验证记录](test.md)保留设计时的状态。继续开发前，按[实施验证](plan.md#实施验证)核对已有实现与尚缺的验收证据。
