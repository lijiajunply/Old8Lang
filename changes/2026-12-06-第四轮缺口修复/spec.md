# 第四轮缺口修复

## 目标

按 `changes/Todo.md` 关闭两节遗留项：

1. 第二轮性能收尾后的候选：共享 Channel 的包装/轮询和调度成本分析（给出最终决策与证据）。
2. 第三轮性能与确定性验证发现的其他问题：
   - IL 原生 List.Add 并发保护。
   - VM 其他原生集合写操作并发保护。
   - barrier 固定等待用例的计时风险。
   - 函数体内中间赋值不检查声明类型（解释器与 VM 不一致）。
   - IL 闭包写回后外层直接读取仍是旧值。
   - IL 嵌套闭包经 `-> object` 返回 int 时为空并触发 NRE。
   - VM lambda 内 `this.field` 抛 ATTRIBUTE_ERROR。
   - Channel Dispose 不唤醒阻塞接收者。
   - AllowSynchronousContinuations 有界通道阻塞 WriteAsync 触发 ValueTaskSourceAsTask 异常。

## 约束

- 不改变消息顺序、背压、取消与超时语义。
- 三个后端互不引用；共享契约放 Runtime。
- 新增/修改语法按四级测试推进；本次不新增语法。
- 每项修复附回归；无关问题记 `changes/Todo.md`。
