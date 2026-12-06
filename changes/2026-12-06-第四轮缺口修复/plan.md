# 执行计划

1. VM `this` 捕获：分析器记录 `ThisExpression`，lambda 捕获列表加入 `this`，`LoadThis` 优先读闭包环境。
2. IL 闭包写回：顶层直线代码创建闭包时把捕获数组保存为共享环境，后续外层读写改走该环境；控制流内的闭包保持快照语义。
3. IL 嵌套 `-> object` 返回 NRE：在 2 的基础上复现、定位并修返回值装箱/签名路径。
4. 并发写保护：IL 原生集合 Add 与 VM `SetIndex`/Clear/RemoveAt 等按同一监视器加锁，补 VM/IL 回归。
5. barrier 用例：用门闩/有界轮询替代固定 Sleep，并 Join。
6. 中间赋值类型：先核对三模式语义与文档，再统一解释器/VM 行为。
7. Channel：Dispose 完成底层通道并补关闭/清理回归；阻塞发送改 `WaitToWriteAsync`+`TryWrite`，验证 ValueTask 异常消失。
8. Channel 成本：基于第三轮 EventPipe 归因，评估包装缓存/查找优化的收益与风险，实施或记录最终决策。
9. 跑默认档、相关性能档、Architecture 测试，写 `test.md`；勾选 Todo。
