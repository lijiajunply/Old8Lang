# Todo 确定性缺口修复：任务清单

## 方案阶段

- [x] 读取 Todo 与相关开发、测试、模式文档。
- [x] 确认排除所有已勾选历史偶发项及 await 空字符串未复现项。
- [x] 将剩余 20 条映射为 T01–T20，建立 G1–G8 修复组。
- [x] 核对关键源码，区分现状证据与待验证根因。
- [x] 编写 spec/design/plan/task/test，补充入口索引。

## P0：实施前

- [x] 对 T01–T20 逐项建立最小复现，保留当前红测与三模式对照（见 test.md §6；T04 未复现）。
- [x] 冻结 async 启动、void await、内置名、lock、finally 完成状态决策（design.md §8–9）。
- [x] 明确对象解构副作用/部分赋值、枚举清理错误优先级（design.md §8）。
- [x] 与语法增强方案 P1 协调重叠范围（已在 `changes/2026-12-07-语法增强与性能演进方案/task.md` 注明由其 G4/G5 交付并以此处 test.md §10–§12 为验收证据）。
- [x] 在完整性能运行前完成栈溢出用例子进程隔离（P6/T18）。

## 实现与验收

- [x] G1：T01 / T02 / T05；可空表示及作用域（test.md §8，7 条 xUnit + 每模式 3 个 `.old8` 通过与持久化 DLL 验证）。
- [x] G2：T06 / T07 / T12；调用绑定与诊断（test.md §7，IL/VM/解释器均验证）。
- [x] G3：T03 / T04 / T11；async 存储和捕获（test.md §9；T03/T11 三模式+持久化 DLL 通过，T04 复检未复现）。
- [x] G4：T15 / T17；枚举清理和生成器（test.md §10；三模式 finally 清理矩阵、dispose 抛错、IL 生成器体内 for-in 跨 yield 恢复均通过；回归 517/517）。
- [x] G5：T08 / T14；对象解构和立即列表推导（test.md §11–§12；三模式 `.old8` + xUnit 通过，既有 70 个推导式用例与 `19_list_comprehensions.old8` IL 输出对齐解释器；新发现缺口记入 Todo）。
- [x] G6：T18；测试边界修复（16MB 专用栈线程 + 子进程隔离）与引擎残余限制已记录（test.md §13；完整性能档 209/209 通过）。
- [x] G7：T09 / T10 / T13 / T16；分项冻结契约并实施。（T09：eager 启动 + 受控挂起点回归，test.md §14；T13：void await 三模式对齐，test.md §15；T16：词法用户绑定优先于同名内置函数；T10：lock 绑定标记三模式一致、预扫描识别 CallExpression，test.md §16；回归 69/69）
- [x] G8：T19 / T20；finally 完成状态（test.md §17；IL 支持 finally 内 return/break/continue，异常 > return > break/continue；解释器完成标志泄漏修复；`finally_completion_state.old8` 三模式 + `FinallyCompletionSemanticsTests` 6/6；`finally_return_r2.old8` 补入 CompilerTests）。
- [x] 每组补 xUnit、对应模式 .old8 和边界回归；按 test.md 留证。
- [x] 按改动范围更新模式矩阵、语法/API 文档和精简 CHANGELOG（`Docs/MODE_SUPPORT.md` 2026-12-08 条目与矩阵行、`Docs/Old8Lang_Grammar.md` finally 完成语句、`Docs/CHANGELOG.md` 语法/API 两组）。
- [x] 完整默认档、性能档、Architecture 和相关后端验证收口（2026-12-08：默认档 7808/7811 通过 0 失败 3 跳过；Architecture 74/74；性能档 209/209；四级 `.old8` Syntax 121、Interpreter 285、Compiler 252、VM 176 全通过；test.md §18）。
- [x] 按 T01–T20 逐条核对证据后更新 Todo，保留排除项（2026-12-08：Todo.md 各条已带修复/复检注记；T04 按规则保留未复现条目）。
