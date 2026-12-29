# tests/Tools

测试体系的运行与校验脚本。

| 脚本 | 作用 | 退出码 |
|------|------|--------|
| `run_tests.py` | 统一入口：构建、七项目独立执行、TRX/summary、门禁判定 | 0 接受；1 未登记失败/strict 失败；2 计划或结果基础设施错误；3 必需环境缺失 |
| `contract_consumer.py` | 函数规约 JSON 示例消费者：读取 `check --emit-contracts` 输出，提取边界并仅按下界后置条件生成测试计划 | 0 成功；1 输入格式或版本不支持 |
| `check_layout.py` | 项目布局、必需/禁止路径、资源索引覆盖与哈希 | 0 通过；2 有问题 |
| `refresh_resource_index.py` | 生成或 `--check` 校验 `tests/TestFiles/resource-index.json` | 0 通过；2 不一致 |
| `reconcile_results.py` | 对账 run-plan、TRX 与 summary 的计数和终态 | 0 一致；2 不一致 |
| `conformance_report.py` | 覆盖、未执行、声明差异与共享契约阶段门禁 | 0 通过；非 0 失败 |
| `playground_browser_test.py` | 用无头 Chrome 测试 `tools/publish_playground.py` 的发布产物：共享语料、停止、超限、崩溃恢复、加载失败重试 | 0 通过；1 有失败；2 缺少产物、Chrome 或无结果 |

开发者日常入口位于仓库根 `tools/`：

- `tools/dev_check.py`：分级自检（`--tier fast|small|standard|full`）。
- `tools/run_examples.py`：`Docs/examples/*.old8` 全文本三模式（`-f`/`-vm`/`-il`）运行测试。

典型调用：

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile default --project Parser --gate pr
python3 tests/Tools/reconcile_results.py --run-dir tests/artifacts/<runId>
```

运行产物在 `tests/artifacts/<runId>/`：`run-plan.json`、逐项目 `results.trx` 与 `console.log`、
`summary.json`。故障排查顺序：先看 `summary.json` 的 `infrastructureErrors`，再看失败项目的
`console.log`，最后用 `--project` 单独复跑。
