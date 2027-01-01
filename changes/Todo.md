# 全局待办清单（Todo）

2027-01-01 核对。当前有 3 个专项、6 条待处理记录和 1 条观察记录。

## 开发方案索引

| 专项 | 当前进度 | 下一步 |
|---|---|---|
| [GitHub 云端专项验收](2026-12-24-GitHub云端专项验收/task.md) | 本机严格档已通过，修复已合入，云端尚未复验 | 在包含修复的候选提交上重跑 full，复核性能噪声并累计连续通过记录 |
| [语言能力增强与语法/API 演进](2026-12-29-语言能力增强与语法API演进/task.md) | W1–W6 方案已定稿，待实施 | 从 W1 的 `<-?` 语法迁移与契约用例开始 |
| [VM 性能优化达到原生 0.75 倍](2026-12-29-VM性能优化达到原生0.75倍/task.md) | P0–P5 方案已定稿，基线 `d78c710b` | 从 P0 的 JIT 开关差分测试和热路径优化开始 |

## 遗留问题

### 跨模式行为

- [ ] **跨模块同名类的 `is` 判定模式差异**：导入两个模块中同名类并以别名创建实例时，VM 的 `a is B` 为 `false`，解释器对 `A`/`B` 都返回 `true`，IL 对两者都返回 `false`（2026-12-31 第 1 轮审核修复复测发现，不在本次 23 项范围）。
- [ ] **解释器类内异步生成器与异步生成器 `defer` 缺口**：类内 `async func` 含 `yield` 在解释器尚不支持；解释器异步生成器在提前 `break` 关闭时不执行 `defer`，VM/IL 正常。
- [ ] **`using` 内 `yield` 的 IL 支持与递归守卫覆盖范围**：IL 编译期仍拒绝 `using` 块内 `yield`；递归字段初始化与递归生成器的守卫目前只落在 IL，解释器/VM 仍可能栈溢出或持续递归。
- [ ] **VM 方法内带注解局部同名变量写入字段**：类方法内 `x:int <- 42` 在解释器遮蔽同名字段（字段保持原值），VM 目前直接更新字段；第 2 轮复审已确认，`CrossModeRegressionTests.Issue22_TernarySafeIndexAndLocalFieldShadowing` 显式记录该差异。

### 静态诊断与平台问题

- [ ] **函数类型变量直接调用的静态参数诊断**（原 S0 待核，按 Todo 遗留问题修复 D-19 延期）：动态契约已统一（实参数量不符 `ARGUMENT_ERROR`、类型错误 `TYPE_ERROR`），`StaticSemanticAnalyzer` 的普通实参数量/类型静态诊断转入后续静态语义专项；见[语法验证记录](../archive/2026-12-27-S0-S3语法/test.md)。
- [ ] **Windows 上 `IdeExecutionSessionTests` 临时目录清理报文件占用**：2026-12-29 GitHub Actions run `52558695239` Windows 默认档唯一 Integration 失败为 `IdeExecutionSessionTests.MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing`，`Directory.Delete(dir, recursive: true)` 抛 `IOException`（临时目录被另一进程占用，可能与后台监视器/任务释放时机有关）；与语言实现无关的既有平台问题，保持记录。

## 观察项与后续

- [ ] **API-MOD-240 选择性导入用例的 VM 网络失败观察**：2026-12-31 在本机回环服务上循环执行 VM 模式 200 次全部通过，原偶发失败未复现；`ApiNetClientContractTests` 已在失败路径输出客户端连接状态与错误消息便于现场收集，暂作观察项不阻塞严格档。详见 [Todo 遗留问题修复 test.md §4](../archive/2026-12-29-Todo遗留问题修复/test.md)。

## 已归档专项

2027-01-01 归档与复核

- [AI 治理与门禁加固](../archive/2026-12-31-AI治理与门禁加固/test.md) 已完成 Phase 1、Phase 2、独立复审和全量自检。
- [性能诊断与优化建议](../archive/2026-12-24-性能诊断与优化建议/test.md) 已完成 IL 与 VM 提示、CLI 入口、解释器性能基线及全量自检。
- [Todo 遗留问题修复](../archive/2026-12-29-Todo遗留问题修复/task.md) 已处理原 90 条记录，修复已合入 `966111350`。D-19 由上方静态诊断条目跟踪，P7-05 转入云端专项。
- [DSL 编辑器集成](../archive/2026-12-23-DSL编辑器集成/task.md) 已归档，Windows 进程清理在候选 `eafdfd75c` 通过。上方 IDE 临时目录占用问题单独跟踪。

2026-12-29 归档包括 [VM 自适应分层 JIT 与热点优化](https://github.com/lijiajunply/Old8Lang/blob/12a32bc373d52b1c0745315edaf2cff68ca14817/archive/2026-12-22-VM自适应分层JIT与热点优化/task.md)（最终保持默认 Eager，Adaptive、`shared-osr` 与 Tier 2 关闭）、[IL 与 VM 覆盖率](../archive/2026-12-23-IL与VM覆盖率/task.md)、[语言契约测试体系](../archive/2026-12-23-语言契约测试体系/task.md) 和 [S0–S3 语法与类型推断](../archive/2026-12-27-S0-S3语法/task.md)。

2026-12-28 归档包括 [IL 强类型特化](../archive/2026-12-23-IL强类型特化达到原生性能/task.md#p5-状态)、[浏览器 Playground](../archive/2026-12-23-WebAssembly在线Playground/task.md)、[同名分派核验](../archive/2026-12-28-Playground同名分派核验/task.md) 和 [主线开发整合](../archive/2026-12-28-主线开发整合/task.md)。
