# 执行清单

- [x] JsonCompare 字符串转义等价比较：失败基线、修复、回归
- [x] 监控 TotalAllocatedBytes 偶发 0：非精确计数复现、精确基线修复、200 次会话回归
- [x] 读写锁多读者根因：门闩受控复现旧用例丢失更新竞态
- [x] 启动开销：Frozen/普通集合隔离 A/B、交错 CLI、热解析、JIT/加载分解
- [x] await 条件分支偶发空串：3.24 万次压力调用未复现，保留跟踪（Todo 保持未勾选）
- [x] 共享 Channel：分层归因完成；锁栈工具缺失，保留跟踪（Todo 保持未勾选）
- [x] Release 构建与默认测试：Release 0 错误；默认档 7601 通过 / 0 失败 / 3 Skip
- [x] 更新 `changes/Todo.md` 并汇总报告：六项证据与无关 CyclicBarrier 偶发已记录

## 不做

- 不修改 async 状态机、Channel/锁实现（未确定根因）。
- 不引入日志/重试等掩盖偶发问题的生产代码。
