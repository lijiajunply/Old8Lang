# AI 开发交接与执行约束

## 实施状态（2026-12-12）

方案主体已实施完毕，本文件转为交接说明；新增会话先读 [test.md](test.md) 的实际证据，再读本文件后续章节。
已交付：七测试项目 + `Old8Lang.Tests.Shared` + 测量型 Benchmarks；`tests/TestFiles/` 统一布局与
`resource-index.json`；`run_tests.py` 四档/两门禁；Conformance 清单、证据与契约报告门禁；三条 CI
工作流迁移；旧 `Old8Lang.Tests` 项目、四模式文件目录与旧 runner 全部退出。

迁移口径：742 个旧文件 / 7,686 个旧方法整文件搬迁，`migration-map.json` 记录目标与来源指纹；
`audit_migration.py` 核验 659 个文件字节相同、83 个差异文件（含本 change 新增用例与跨平台运行适配），
逐方法断言令牌 0 丢失，19 条语句差异登记于 `assertion-changes.json` 并经人工核验。旧 HEAD 测试项目双跑
8,400 项（8,397 通过 / 3 跳过 / 0 失败），与默认档七个 TRX 逐用例对账无丢失。

实际数量（按当前工作树统计，计数范围与 `file-inventory.json` 的 provisional 基线不同，以本表为准）：

| 项 | 实测 |
|---|---|
| 八个 tests 项目 C# 文件 | 781（732 个含 xUnit Fact/Theory 的测试源码，49 个辅助/基础设施） |
| Shared | 11 个 C# 文件，0 个 Fact/Theory |
| 测试项目目录 | `tests/Old8Lang.Tests.{Parser,Conformance,Runtime,Backends,Libraries,LanguageServer,Integration}` |
| TestFiles | 1,065 个文件；`resource-index.json` 校验 1,063 条 |
| Catalog | api 786、syntax 62、scenario 848、migration 742、known-defects 0 |
| 默认档 | 8,495 项 / 8,492 通过 / 3 跳过，runId `20261212T053555Z-e4670370` |
| 性能整档 | 214/214，runId `20261212T050207Z-0517aef8` |
| 环境档 | 本机六服务与 Compose MQTT/MySQL/Postgres 均严格通过；Python 用例迁移后 `--environment python` 组合运行 Conformance 10/10 + Backends 26/26（runId `20261212T053926Z-bce56b1f`） |
| Linux PR 默认档 | 本地 Linux 容器同命令通过：8,495 项 / 8,492 通过 / 3 跳过，runId `20261212T053236Z-b686c872`，对账 `ok: true` |

仍未完成（外部条件，见下方“下一步”）：

- 远端三平台 CI 实跑：工作流已配置，但需要提交并推送后由 GitHub Actions 执行；本机已用 Linux
  容器实跑 PR 默认档并通过，macOS 默认档亦本机验证；Windows 无本地条件，远端执行仍待授权推送。
- 104 条文档/注册差异已全部裁决（`api-catalog.json.discrepancies` 为 `[]`、`discrepancyCount` 为 0；详见 [test.md](test.md)），
  不再阻断测试体系验收。

## 下一步可执行任务

1. **推送并触发远端 CI**（需用户明确授权共享状态操作）：提交当前工作树 → 推送 master/分支 →
   观察 `conformance-gate`（Linux PR 默认档 + 契约门禁）与 `ci-cd`（Tag strict）工作流；
   周一 02:00（Asia/Shanghai）的 `conformance-gate.full` 覆盖 Windows/macOS 完整默认档。
2. **严格正确性档**：已完成，`--gate strict --no-build` 与 PR 档同数通过（8,495 项 / 8,492 通过 /
   3 跳过 / 0 已知失败，runId `20261212T053747Z-3707904c`）；后续改动需重跑并单独记录。
3. **104 条文档/注册差异（已完成）**：全部裁决为补文档锚点或修正 `modeExpectation`，
   `api-catalog.json.discrepancies` 为 `[]`、`discrepancyCount` 0，已映射场景未改动；
   全局 `Assert` 的 IL/VM 行为按实测改为 `partial` 并写入 API_REFERENCE/MODE_SUPPORT，
   细节见 [test.md](test.md)“104 条文档/注册差异裁决”。
4. **长稳与环境矩阵**：服务重启、网络抖动、低配机器性能阈值稳定性尚未验证，按需扩展。

## 原始执行约束（历史）

用户已接受方案方向并要求细化规划；未明确要求开始实施。读取 [spec.md](spec.md) 的用户决策，确认用户要求开始实施后再按下列顺序工作。仅接受方案不等于开始开发。

## 1. 最少阅读顺序

1. 仓库 AGENTS.md，对照索引只读当前阶段需要的 Docs 章节。
2. spec.md：D01–D20 和验收边界。
3. design.md 与 file-layout.md；精确路径和数量读取 file-inventory.json。
4. 当前批次的 plan.md、coverage.md、migration.md、execution.md、contracts.md 与 legacy-audit.md。
5. task.md 与 test.md 的最新实际记录；禁止把计划勾选当执行证据。

修改 C# 或后端代码时使用仓库 old8lang-dev 及适用 C# 技能；新增语法仍按四级顺序。未明确授权不发起其他用户 chat；本计划的依赖图不自动授权多 AI 并行修改共享目录。

## 2. 每次会话开始

- 读取当前工作树，保护已存在和用户/其他 chat 的修改，不 restore/reset 整体文件。
- 确认当前阶段、输入版本、待完成断言与上次失败，记录本轮范围。
- 只选一个可验收迁移批次，先盘点后替代；若前置门禁失败，不提前标后续完成。
- 更新 task 的真实进度；未跑、被过滤、缺环境和已知失败分开写。

## 3. 实现选择与升级边界

允许执行者在本方案职责内决定小辅助类名称、参数传递和有限重构；有据调整文件清单时同步路径、计数、覆盖映射与理由。不得借测试搬迁升级框架、公开生产内部接口、改后端语义或把共享工具变为全后端依赖库。

产品缺陷记录 changes/Todo.md、正确测试和当前失败证据，修复作为独立明确范围。基线初始登记及新增允许项需要单独审阅，不允许自动学习本轮失败并让门禁变绿。

## 4. 批次操作模板

```text
BatchId / 输入指纹 / 目标独立行为
旧方法+数据行+断言 → 新路径/TestId/CaseId/ScenarioId/断言
正常/边界/错误/副作用适用性
旧运行与新运行证据、每端结果、缺陷/环境分类
可删除方法/资源及仍保留原因
构建与受影响测试、布局/证据/架构门禁
文件数量和覆盖变动、下一批前置条件
```

工具不能替代语义审阅：反射可找入口，不能证明预期正确；脚本可查引用，不能证明两个断言等价；代码覆盖可定位遗漏，不能证明语言语义覆盖。

## 5. 停止与报告条件

遇到文档/实现冲突、无法判断的旧断言含义、未登记产品失败、资源归属不明或新文件超出职责时保留证据，继续不依赖该问题的工作，并明确需要裁决的具体事实。不要将整项工程因普通编译错误标为“需要用户审批”。

对风险用例使用子进程与超时；不要为了把 Skip 去掉而在测试宿主触发不可恢复崩溃。环境连接失败不是预期产品负例。不可用的必需环境不能计通过。

## 6. 每次交接

在 task/test 写实际命令、结果、runId、源码/清单版本、TRX/JSONL 路径、已知失败和未执行项；正文给下一步可执行任务及依赖。报告一律本 change/test.md，基准专属 Reports 输出按原约定保留。

所有阶段完成后，分别给体系验收与 strict 产品正确性结论，再请求下一项明确工作。不得把文件数减少、所有方法被登记、或精确基线放行写成“所有测试通过”。
