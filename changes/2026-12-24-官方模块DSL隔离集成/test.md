# 官方模块与 DSL 分支隔离集成：测试记录

环境：macOS（Darwin 27），Debug，2026-12-25。所有 .NET 构建和测试经共享锁串行执行，单条不超过 300 秒。

三项纯 Python 检查（`tests/Tools` 单元测试、`coverage_history.py`、`check_layout.py`）首次直接运行，没有加锁。2026-12-25 00:25 已在同一把共享锁内逐项补跑，全部 exit 0，结果与首次一致；日志为外部日志目录中的 `locked-unittest.log`、`locked-coverage-history.log`、`locked-check-layout.log`。

**结论：定向自测通过，等待统一验收。** 以下结果不能代替七项目完整门禁。

## 已执行

| 内容 | 结果 |
|------|------|
| `python3 tools/dev_check.py`：布局、全解决方案零警告构建、Architecture | 通过，77/77 |
| `python3 tests/Tools/coverage_history.py`（已在锁内补跑） | 通过，缺口 893 → 893 |
| `tests/Tools` 单元测试（已在锁内补跑） | 42/42 |
| `python3 tests/Tools/check_layout.py`（已在锁内补跑） | 通过 |
| Conformance：变更涉及的 API、GUI、推导式、场景清单 | 141/141 |
| Backends：编译模式覆盖率、GUI | 19/19 |
| Backends：降级回归、语句位置、编译模式覆盖率 | 22/22 |
| Conformance：类型化降级与 Web API | 438/438 |
| Runtime、Parser：推导式、JUnit、测试发现 | 4/4、36/36 |
| Integration：覆盖率 CLI、DSL、项目信任、测试协议 | 34/34 |
| Integration：Web API 三模式真实请求 | 30/30 |
| LanguageServer：DSL 与服务进程 | 21/21 |
| Libraries：GUI、路由、MessagePack、单表 SQL | 123/123 |

- **新增维度**：用本轮证据计算，112 个全部为 `covered`；`MsgPackDeserialize`、`MsgPackDeserializeFromFile` 去掉豁免后的维度也全部为 `covered`。没有悬空引用，也没有新增缺口。计算只使用上述定向用例的证据，不是完整契约报告。
- **命令行覆盖率**：同一脚本用 `-f`、`-il`、`-vm` 加 `--coverage` 运行，34 个可执行行的命中次数逐行一致。脚本包含类字段、递归、集合、闭包、循环和异常处理。

## 发现的既有问题

均未修改，已写入 [MODE_SUPPORT 缺陷表](../../Docs/MODE_SUPPORT.md#已登记缺陷) 和 [Todo](../Todo.md)：

- IL 中 `if` 条件含 lambda 时编译失败。
- 宿主异步方法在解释器和 IL 中自动等待，在 VM 中返回任务。

解释器的列表推导式现在能保留类实例类型和 lambda，已实测并从缺陷表移除相应记录。

## 尚未执行

- 七项目完整门禁、完整契约报告、性能档
- 真实 API、GUI 真窗、真实 DSL 插件包的人工验收
- 回调并发压力测试（`CallbackConcurrencyStressTests`）
- Windows、Linux
- 桌面 IDE 与 VS Code 的人工验收，以及 VS Code 扩展自带的测试
- 与 VM 自适应分层、契约测试统一入口、Python 与 VM 严格档三条并行分支的合并，以及合并后的 IL 与 VM 覆盖率
