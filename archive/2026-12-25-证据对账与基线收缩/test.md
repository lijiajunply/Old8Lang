# 证据对账修复与缺口基线收缩：测试报告

- 工作树：独立候选分支 `prep/acceptance-all-20261225-1242`
- HEAD：`2f327ebf42c0a7ce6dcd019c7995947ce7883021`（未提交、未 push、未改产品/主分支/CI）
- 外部证据：本轮独立验收记录 `evidence/`（不纳入仓库）
- 原始证据源（只读，未改动）：[GitHub Actions run 51738119453](https://github.com/lijiajunply/Old8Lang/actions/runs/51738119453) 的测试产物 `51738119453-1`

## 改动

1. `tests/Tools/conformance_report.py`
   - TRX 提取/对账改为 fail closed：仅当同一真实 Passed 行的 `caseId` 带显式 `···` 截断标记、该行只有唯一 `caseId` 参数且恰有一个 `caseDef: ConformanceCase { CaseId = 完整ID, ... }`、完整 ID 严格以前缀开头、属于本轮必需计划且在本轮同 runId/同 catalogVersion 的已验证通过证据中时，才恢复完整 CaseId。
   - 无标记、前缀冲突、未知完整 ID、多结构化/缺结构化、歧义、缺证据/重复证据/跨 run 证据、未执行/非 Passed、重复通过行、旧产物行均不恢复且报错。
   - `run_trx_probe` 用五条真实截断结构正例与上述反例做自检；`--self-test` 调用。另修正 `run_history_probe` 的临时工作树快照补齐 `libs` 与 `Old8Lang.Modules.Official`，使既有 never_existed 历史反例在 `--self-test` 中可核对（此前快照缺工作树产品源码导致 R-HISTORY 误报）。
2. `tests/Tools/test_pending_outcomes.py`
   - 接入 `run_trx_probe` 轻量自测。
3. `tests/Catalog/scenario-dimensions.json`
   - 仅 `supplementary["API-GLB-005"]` 增补 `error_behavior`（与原有 `instance_chain` 并列）。`API-GLB-005:error_behavior` 不属于 catalog `applicableDimensions`，不进入覆盖分母；未改 `registered`/`retired`/豁免/原用例与原证据源。
4. `tests/Catalog/coverage-gaps.json`
   - 仅由原工具 `conformance_report.py --write-gaps` 生成。481 → 28（移除 453，新增 0）；移除项全部有真实执行证据（452 covered + 1 defect_only），无缺失证据。

## 命令与结果

所有命令、exit、日志、前后 SHA、报告与反例均在外部 `evidence/`：

- `python3 tests/Tools/test_pending_outcomes.py` → exit 0（含 `run_trx_probe` 正反例）
- `python3 tests/Tools/check_layout.py` → exit 0
- `python3 tests/Tools/contract_rules.py` → exit 0
- `python3 tests/Tools/coverage_history.py` → exit 0（893 → 28）
- 真实报告 1（未收缩，只读）：`evidence/1-report-before-shrink` → exit 1，共 453 条错误，全部为“缺口基线过期”，无其他阻断；TRX total=5882 passed=5882 failed=0 skipped=0；计划 runId=51738119453-1 catalogVersion=cde83e4290b26aa6；其余计数与原报告一致。
- 真实 `--write-gaps`：`evidence/2-write-gaps` → exit 0，`缺口基线: 28 项（移除 453）`。
- 真实报告 2（收缩后二次只读）：`evidence/3-report-after-shrink` → exit 0，`PASS: 全部门禁通过`；`5882 tests, scenarios covered 3855/3893 (99.02%), gaps 28, defect-only 8, deferred 2`。
- 本机已编译 App 真实阶段向量自检：`evidence/4-self-test-r3` → exit 0，`门禁自检 ... 反例全部检出`（含 R-STAGE、R-BASELINE、R-HISTORY、R-TRX 新反例）。
- 原 TRX/JSONL/inventory/run-plan/summary 的 SHA-256 在操作前后与 `original-evidence-sha.json` 全部一致（`metadata-before.json`、`metadata-after.json`）。

## 五个截断 ID 核实（原始未编辑 TRX）

- `ARG-API-GLB-017-CreateCancellationTokenSource-Extr` → `ARG-API-GLB-017-CreateCancellationTokenSource-Extra`
- `ARG-API-GLB-020-DisposeCancellationTokenSource-Nul` → `ARG-API-GLB-020-DisposeCancellationTokenSource-Null`
- `ARG-API-GLB-020-DisposeCancellationTokenSource-Mis` → `ARG-API-GLB-020-DisposeCancellationTokenSource-Missing`
- `ARG-API-GLB-035-CountDownLatchWaitTimeout-WrongTyp` → `ARG-API-GLB-035-CountDownLatchWaitTimeout-WrongType`
- `ARG-API-GLB-041-CyclicBarrierGetParticipantCount-E` → `ARG-API-GLB-041-CyclicBarrierGetParticipantCount-Extra`

五条均在同一真实 Passed 行唯一结构化 `CaseId` 恢复，均在本轮 plan 与已验证证据中；详见 `evidence/trx-five-ids.json`。

## 剩余真实缺口与未覆盖（不宣称 strict）

- 覆盖门禁在默认档通过；剩余 28 个真实缺口（27 API + 1 语法环境依赖 `SYN-MOD-004:env_dependency_python_js`）。
- 仍在等待 VM 清洁基线：509 个模式（另有 0 个已通过）；待裁定：10 个模式；仅缺陷覆盖：8 项；缺环境：2 项。
- 未运行全量重型本地测试、未修改任何原始证据、未进行云端执行；后续独审及唯一普通云端由 Dot 控制。
