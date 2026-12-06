# 任务清单

- [x] VM lambda 内 `this.field` 捕获与 LoadThis
- [x] IL 闭包写回后外层直接读取
- [x] IL 嵌套闭包 `-> object` 返回 NRE
- [x] IL 原生 List.Add 并发保护
- [x] VM 原生集合写操作并发保护（含 Insert/Remove/Pop/AddList、字典写分支与 IL 桥接慢路径）
- [x] barrier 两个固定等待用例
- [x] 函数体中间赋值类型注解一致性
- [x] Channel Dispose 唤醒阻塞接收者
- [x] AllowSynchronousContinuations 阻塞 WriteAsync 崩溃
- [x] 共享 Channel 包装/轮询成本最终决策
- [x] 默认档 / 性能档 / Architecture 回归与测试报告
- [x] 更新 changes/Todo.md 勾选与证据

结果与命令见 `test.md`；两节范围内的 Todo 条目已全部勾选。
