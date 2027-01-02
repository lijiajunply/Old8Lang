# 全局待办清单（Todo）

2027-01-01 核对。当前有 5 个计划中的专项，另有六项修复待 Windows 复验和 2 条观察记录。

## 开发方案索引

| 专项 | 当前进度 | 下一步 |
|---|---|---|
| [GitHub 云端专项验收](2026-12-24-GitHub云端专项验收/task.md) | 本机严格档已通过，修复已合入，云端尚未复验 | 在包含修复的候选提交上重跑 full，复核性能噪声并累计连续通过记录 |
| [语言能力增强与语法/API 演进](2026-12-29-语言能力增强与语法API演进/task.md) | W1–W6 已实现，开发自测与回归通过，等待独立审核与最终全量验收 | 独立审核通过后执行最终全量测试并归档 |
| [VM 性能优化达到原生 0.75 倍](2026-12-29-VM性能优化达到原生0.75倍/task.md) | P0–P5 方案已定稿，基线 `d78c710b` | 从 P0 的 JIT 开关差分测试和热路径优化开始 |
| [unsafe 与所有权](2027-01-01-unsafe与所有权/task.md) | 需求与设计已整理，待实施 | 从 M1 的 unsafe 块、唯一所有者与释放契约开始 |
| [底座解耦与 WASM / Web GUI 演进](2027-01-01-底座解耦与WasmWebGui演进/task.md) | M1–M5 需求与设计已定稿，待实施 | 从 M1 的 Runtime 重依赖剥离与 `Playground.Core` 解耦开始 |

## 遗留问题

- [ ] **Playground 误拒同步 Result**。2027-01-01 工作区中，`PrintLine(Result<int, string>.Ok(1).GetOrNull())` 被报为异步调用。Chrome 和 Integration 对应三条同步语料均失败。核对预置 `Result.CaptureAsync` 的注入与全函数字节码预检，保留真实异步调用的拒绝与定位。见[实测记录](2027-01-01-执行模式与Gui网页支持评估/test.md#浏览器回归)。


[六项遗留修复](2027-01-01-六项遗留修复/task.md) 已处理跨模块类身份、异步生成器、资源释放与递归保护、字段遮蔽、函数变量静态诊断。详见[测试记录](2027-01-01-六项遗留修复/test.md)。

- [ ] **Windows IDE 清理复验**。原 GitHub Actions 运行 `52558695239` 的 `MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing` 遭遇目录占用。已改用共享 `TemporaryDirectory`，待在 Windows 重跑 `IdeExecutionSessionTests` 确认。

## 观察项与后续

- [ ] **VM 并发屏障测试偶发失败**。本机全量运行 `20270101T112055Z-dfc8aeb4` 的 `VMConcurrencyCyclicBarrierTests` 中 StressTest 和 Reusable 报字典并发更新或空引用。检查 `BuildJumpFinallyUnwindCache` 等路径的并发读写，保留原断言。

- [ ] **API-MOD-240 选择性导入用例的 VM 网络失败观察**：2026-12-31 在本机回环服务上循环执行 VM 模式 200 次全部通过，原偶发失败未复现；`ApiNetClientContractTests` 已在失败路径输出客户端连接状态与错误消息便于现场收集，暂作观察项不阻塞严格档。详见 [Todo 遗留问题修复 test.md §4](../archive/2026-12-29-Todo遗留问题修复/test.md)。

## 已归档专项

2027-01-01 归档与复核

- [AI 治理与门禁加固](../archive/2026-12-31-AI治理与门禁加固/test.md) 已完成 Phase 1、Phase 2、独立复审和全量自检。
- [性能诊断与优化建议](../archive/2026-12-24-性能诊断与优化建议/test.md) 已完成 IL 与 VM 提示、CLI 入口、解释器性能基线及全量自检。
- [Todo 遗留问题修复](../archive/2026-12-29-Todo遗留问题修复/task.md) 已处理原 90 条记录，修复已合入 `966111350`。D-19 见六项遗留修复，P7-05 转入云端专项。
- [DSL 编辑器集成](../archive/2026-12-23-DSL编辑器集成/task.md) 已归档，Windows 进程清理在候选 `eafdfd75c` 通过。上方 IDE 临时目录占用问题单独跟踪。

2026-12-29 归档包括 [VM 自适应分层 JIT 与热点优化](https://github.com/lijiajunply/Old8Lang/blob/12a32bc373d52b1c0745315edaf2cff68ca14817/archive/2026-12-22-VM自适应分层JIT与热点优化/task.md)（最终保持默认 Eager，Adaptive、`shared-osr` 与 Tier 2 关闭）、[IL 与 VM 覆盖率](../archive/2026-12-23-IL与VM覆盖率/task.md)、[语言契约测试体系](../archive/2026-12-23-语言契约测试体系/task.md) 和 [S0–S3 语法与类型推断](../archive/2026-12-27-S0-S3语法/task.md)。

2026-12-28 归档包括 [IL 强类型特化](../archive/2026-12-23-IL强类型特化达到原生性能/task.md#p5-状态)、[浏览器 Playground](../archive/2026-12-23-WebAssembly在线Playground/task.md)、[同名分派核验](../archive/2026-12-28-Playground同名分派核验/task.md) 和 [主线开发整合](../archive/2026-12-28-主线开发整合/task.md)。
