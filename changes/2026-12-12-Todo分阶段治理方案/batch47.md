# 批次 47（2026-12-13）

来源：批次 45/46 遗留、批次 29 m4、批次 41 目录清理项。共 10 项。

| # | 问题 | 契约/做法 | 负责 |
|---|------|-----------|------|
| 1 | IL 前向类声明丢父链（`class IntBox extends Box` 写在 `Box` 前） | 类表两阶段：先登记全部类名与元数据，再解析父链并编译方法体；解释器为基准 | 代理 A（IL） |
| 2 | VM 前向类声明丢父链（`NAME_ERROR`） | 同上的两阶段类表（`BytecodeCompiler` 收集声明后统一登记） | 代理 B（VM） |
| 3 | 解释器继承来的父类静态方法体读不到父类静态字段（裸名） | 静态方法帧按方法声明类注入静态成员，不按接收者类 | 代理 C（解释器） |
| 4 | 无父类 `super.字段` 三模式不同 | 与 `super.方法()` 同：先判父类存在，`INVALID_OPERATION_ERROR 类 'X' 没有父类` | 代理 C（三模式） |
| 5 | `super.方法(...)` 命名实参 `-f`/`-il` 不支持 | 接入各后端普通方法调用的命名实参重排与校验 | 代理 C（解释器/IL） |
| 6 | `tests/Catalog/known-defects.json` 旧 `conformanceEntries` 未清理 | 人工确认后删除 `run=null`、`IL001`、`预期语言错误，但实际执行成功` 三类过期指纹 | 代理 D |
| 7 | `tests/Catalog/api-catalog.json` 扩展库条目状态未刷新 | 按已修复缺陷同步 API-MOD-260..272、274..283、293..304 的 mappedCases/状态 | 代理 D |
| 8 | m4：IL 命名空间别名成员访问无法区分两模块同名函数 | 别名成员按该模块自身导出解析，不按全局同名符号 | 代理 A（IL） |
| 9 | `TaskAPI_TaskWithCancellation_HandlesTaskCancellation` 时序竞态 | 任务内用显式同步（信号）后再检查取消，保持语义与断言不变 | 代理 D |
| 10 | IL 缺失导入符号只能编译期抛 `ImportError` | 裁决：IL 静态模块链接保留编译期检查，作为阶段差异登记 MODE_SUPPORT/Todo，不改为运行期；消息与 `IMPORT_ERROR` 对齐 | 主代理 |

## 验收

- 每项先探针复现（各模式），修复后三模式一致或按裁决登记。
- 针对性 xUnit 回归 + 严格档全量门禁。
- 更新 `test.md §8.81`、`changes/Todo.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`。
- 第十项为裁决项，证据写入 test.md 并登记阶段差异。

## 完成情况（2026-12-13）

| # | 状态 | 结果 |
|---|------|------|
| 1 | 完成 | IL 两阶段类表（前向登记 + 物化父类 + 节点防环）；`ForwardClassDeclarationCrossModeTests`（Compiler）5 例 |
| 2 | 完成 | VM `PreprocessClassDefinitions` 三轮预处理；同名测试类 8 例 |
| 3 | 完成 | `StaticDeclaringClassName` 按声明类注入静态成员；回归 `5/6/6` 三模式 |
| 4 | 完成 | `super.field` 读写三模式 `INVALID_OPERATION_ERROR`，`SuperProxy.SetParentMember` |
| 5 | 完成 | `super` 命名实参重排与校验，三模式 `v/w` + `ARGUMENT_ERROR` |
| 6 | 确认已清 | `conformanceEntries` 为空，一致性报告 `RecoveredNeedsReview` 消失 |
| 7 | 完成 | 36 个扩展库入口全部 `Mapped` 且 mappedCases 非空，`uncoveredScenarios` 0 |
| 8 | 完成 | IL 别名按导出快照解析，回归 `ModuleAliasSameNameFunctionCrossModeTests` 3 例 |
| 9 | 完成 | `TaskWithCancellation` 改为门控同步，连续 10 次过滤全过 |
| 10 | 裁决 | IL 保留编译期 `IMPORT_ERROR`，MODE_SUPPORT 第 54 条登记阶段差异 |

门禁：`O8_CONFORMANCE_STRICT=1` 全量 PR 门禁通过（5380 例，5378 过 / 2 跳过 / 0 失败）；一致性覆盖门禁 EXIT=0；`check_layout.py` 通过。细节见 test.md §8.81。

遗留（已记入 `changes/Todo.md`）：解释器循环继承栈溢出、IL 未注解返回值的泛型方法、解释器选择性导入 `TrainKMeans`、自检 `R-DEFECT-PRECISE` 零 KnownFailure 前置条件。

