# 全局待办清单（Todo）

## 开发方案索引

2026-12-31 核对。下表列出仍在推进的专项，各自的清单记录实施与验收进度。

| 专项 | 当前进度 | 下一步 |
|---|---|---|
| [AI 治理与门禁加固](2026-12-31-AI治理与门禁加固/task.md) | 方案 v0.3 已通过 Reviewer 独立审核并经用户确认（含 Phase 1 治理底座与 Phase 2 示范性减债），已落盘待排期 | 由 Supervisor 纳入 `TASKS.md` 任务图并按 Phase 1 → Phase 2 排期推进 |
| [语言能力增强与语法/API 演进（W1–W6）](2026-12-29-语言能力增强与语法API演进/task.md) | 总方案已定稿（W1 `<-?`、W2 类 `async func`、W3 API 现代化、W4 `Set`/`Bytes`、W5 `or` 模式与形参解构、W6 工程库/`@test`/异步底座），待开始实施 | 确认后按 M1（W1 `<-?` 重构）起跑 |
| [VM 性能优化达到原生 0.75 倍](2026-12-29-VM性能优化达到原生0.75倍/task.md) | 方案已定稿（D1 `VmList` 对标 `List<int>`、D2 无写屏障标量对象、D3 `ILGenerator` 提前至 P1 均已确认），基线 `d78c710b` | 按 P0–P5 推进，首步执行 P0 差分护栏与热路径止血 |
| [Todo 遗留问题修复](2026-12-29-Todo遗留问题修复/task.md) | 第 4 轮独立复审通过；严格档、完整自检、性能档均通过（13,131 / 13,131 / 516 项）；改动未提交，待用户决定合并 | 用户确认后提交/合并并安排 GitHub 云端 full 复验（P7-05） |
| [GitHub 云端专项验收](2026-12-24-GitHub云端专项验收/task.md) | 三平台 default/PR 与单独 30 分钟长稳均为 `accepted`；full 原被 Linux strict 阻断，根因已清零 | 在所属专项修复合入后重跑 full 并累计连续通过 |
| [DSL 编辑器集成](2026-12-23-DSL编辑器集成/task.md) | macOS/Linux 自动化与两编辑器真实窗口信任、补全、悬停、语义高亮通过（2026-12-29 修复 IDE 三处问题，见 test.md §9） | 在同一最终候选复验 Windows 进程清理 |
| [性能诊断与优化建议](2026-12-24-性能诊断与优化建议/task.md) | 已有静态诊断收集器和 IL 提示规则（35 项测试），解释器性能基线设计与计时边界已并入 | 补 P0/P1 对照与信息不足提示，实现 VM 规则与 CLI 入口，完成解释器性能基线 P0–P4 |

2026-12-29 归档包括 [VM 自适应分层 JIT 与热点优化](../archive/2026-12-22-VM自适应分层JIT与热点优化/task.md)（最终保持默认 Eager，Adaptive、`shared-osr` 与 Tier 2 关闭）、[IL 与 VM 覆盖率](../archive/2026-12-23-IL与VM覆盖率/task.md)、[语言契约测试体系](../archive/2026-12-23-语言契约测试体系/task.md) 和 [S0–S3 语法与类型推断](../archive/2026-12-27-S0-S3语法/task.md)。

2026-12-28 归档包括 [IL 强类型特化](../archive/2026-12-23-IL强类型特化达到原生性能/task.md#p5-状态)、[浏览器 Playground](../archive/2026-12-23-WebAssembly在线Playground/task.md)、[同名分派核验](../archive/2026-12-28-Playground同名分派核验/task.md) 和 [主线开发整合](../archive/2026-12-28-主线开发整合/task.md)。

## 遗留问题

2026-12-29 登记的 90 条「遗留问题索引」已由 [Todo 遗留问题修复](2026-12-29-Todo遗留问题修复/task.md) 逐条处理（修复、裁定或写明去向），`tests/Catalog/known-defects.json` 的 `conformanceEntries` 清零；原条目从本清单移除。

## 观察项与后续

- [ ] **函数类型变量直接调用的静态参数诊断**（原 S0 待核，按 Todo 遗留问题修复 D-19 延期）：动态契约已统一（实参数量不符 `ARGUMENT_ERROR`、类型错误 `TYPE_ERROR`），`StaticSemanticAnalyzer` 的普通实参数量/类型静态诊断转入后续静态语义专项；见[语法验证记录](../archive/2026-12-27-S0-S3语法/test.md)。
- [ ] **Windows 上 `IdeExecutionSessionTests` 临时目录清理报文件占用**：2026-12-29 GitHub Actions run `52558695239` Windows 默认档唯一 Integration 失败为 `IdeExecutionSessionTests.MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing`，`Directory.Delete(dir, recursive: true)` 抛 `IOException`（临时目录被另一进程占用，可能与后台监视器/任务释放时机有关）；与语言实现无关的既有平台问题，保持记录。
- [ ] **API-MOD-240 选择性导入用例的 VM 网络失败观察**：2026-12-31 在本机回环服务上循环执行 VM 模式 200 次全部通过，原偶发失败未复现；`ApiNetClientContractTests` 已在失败路径输出客户端连接状态与错误消息便于现场收集，暂作观察项不阻塞严格档。详见 [Todo 遗留问题修复 test.md §4](2026-12-29-Todo遗留问题修复/test.md)。
- [ ] **跨模块同名类的 `is` 判定模式差异**：导入两个模块中同名类并以别名创建实例时，VM 的 `a is B` 为 `false`，解释器对 `A`/`B` 都返回 `true`，IL 对两者都返回 `false`（2026-12-31 第 1 轮审核修复复测发现，不在本次 23 项范围）。
- [ ] **解释器类内异步生成器与异步生成器 `defer` 缺口**：类内 `async func` 含 `yield` 在解释器尚不支持；解释器异步生成器在提前 `break` 关闭时不执行 `defer`，VM/IL 正常。
- [ ] **`using` 内 `yield` 的 IL 支持与递归守卫覆盖范围**：IL 编译期仍拒绝 `using` 块内 `yield`；递归字段初始化与递归生成器的守卫目前只落在 IL，解释器/VM 仍可能栈溢出或持续递归。
- [ ] **VM 方法内带注解局部同名变量写入字段**：类方法内 `x:int <- 42` 在解释器遮蔽同名字段（字段保持原值），VM 目前直接更新字段；第 2 轮复审已确认，`CrossModeRegressionTests.Issue22_TernarySafeIndexAndLocalFieldShadowing` 显式记录该差异。
