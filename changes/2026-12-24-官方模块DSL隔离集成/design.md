# 官方模块与 DSL 分支隔离集成：方案

## 目标与范围

在独立工作树中，把 `fix/official-module-defects`（`3991bac78`，13 个提交、207 个文件）合入 `master`（`aeaf559de`），得到一份**未提交**的候选，供后续统一验收。

- 只解决合并冲突、覆盖证据迁移和必要的兼容调整，不新增产品功能，不修复既有的跨模式差异。
- 不提交、不推送、不建 PR、不触发 CI；`master` 与原分支保持不变。

## 冲突与处理

| 文件 | 处理 |
|------|------|
| `CSharpTranspiler.cs` | 保留 `_classFacts` 和语句位置恢复，加入 `_coverage`。计数放在 `EmitStatementCore` 开头，类型化降级和旧路径都会经过 |
| `api-catalog.json` | 以共同祖先为基准按字段合并，两侧没有改同一字段。新增 28 个入口，删除全部手写覆盖状态 |
| `scenario-catalog.json` | 维持 `master` 的删除，不恢复手写清单 |
| `CHANGELOG.md` | 两侧条目全部保留 |
| `MODE_SUPPORT.md`（5 处） | 沿用 `master` 的行文，并入新能力；`master` 已删除的历史清单不恢复 |
| `Todo.md` | 沿用 `master` 的结构：现象写入 MODE_SUPPORT 缺陷表，Todo 只写原因和处理 |

## 覆盖证据迁移

原分支对 41 个新维度写了豁免：10 个 Web API 入口共 40 个，理由是“由集成测试覆盖”；`DatabaseTable.All` 的非法实参 1 个。`master` 规定豁免和缺口都只减不增，因此全部删除，改为真实用例：

- `ApiWebApiRoundTripConformanceTests`：8 个用例。脚本自己启动回环服务并发出 HTTP 请求，覆盖注册、请求读取和中间件的四个维度。
- `API-MOD-DB010-N1` 增加 `All(1)`。

新增的 112 个维度用 `scenario_coverage.py --register-dimensions` 登记。缺口基线、豁免规则和门禁脚本都没有改动。

## 回滚

候选只存在于隔离工作树。放弃时不需要改动 `master` 或原分支。
