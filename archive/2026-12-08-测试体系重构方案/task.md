# 执行清单

## 本轮方案制定

- [x] 核对测试规范、开发顺序、程序集边界与模式差异。
- [x] 抽查已有跨模式矩阵、模块测试、宿主、文件 runner 与 CI。
- [x] 区分统一行为测试与保留的专项单元测试，明确覆盖目标的可行边界。
- [x] 制定需求、设计、分阶段计划及后续验证方案。
- [x] 补 AGENTS.md 和 Docs/README.md 入口。
- [x] 完成本轮文档链接、差异格式与范围检查，记录 test.md。

## 当前状态

R4 复验完成（2026-12-09）：默认门禁全绿（Conformance 501/501、默认全量 8400 = 8397 通过 + 3 预声明跳过、四级文件 938/938、性能档 210/210、Architecture + 框架自测 90/90）；登记率 1.0，映射率 0.868，执行率 0.901，正确通过率 0.8778。严格档 exit 1 按设计保持，由 404 声明场景、28 个 KnownFailure 模式对与 41 个缺陷复原标记阻挡；缺陷、环境未执行与未执行入口均在门禁单列，未计入通过率。详见 [test.md §16](test.md)。历史 264 项通过不再作为覆盖证明，最终验收以下方 R4 证据为准。

## 后续实施

- [x] P0：基线、可发现用例、环境/Skip、实际耗时与迁移清单。
- [x] P0：逐语法规则/API 入口/语义分支的完整清单与适用维度。
  - 证据：syntax-catalog 62 项（`grammarAnchor` + `modeSupportAnchor` + `modeExpectation` 全非空）与 api-catalog 786 项（`implFile` + `modeSupportAnchor` + `modeExpectation` 全非空，有文档者另带 `docAnchor`）汇总为 scenario-catalog 848 入口、3060 适用场景，逐维度标注 covered/declared/excluded；门禁 `registrationRate = 1.0`（见 [test.md §15](test.md)）。
- [x] P1：三模式适配器、预期、差分、隔离与框架反例测试。
- [x] P1：代表试点、真实三端路径证明与迁移成本评估。
- [x] P2：分批迁移语法行为，补正例/边界/负例/副作用，保留专项测试。
  - 证据：9 个语法族 62 入口全部 Mapped（61 常驻 + 1 环境门控），语法场景 297 covered + 32 逐项排除、0 uncovered；正例断言 stdout/globals/副作用，负例断言阶段 + 错误码/异常类别 + 稳定消息片段；旧专项测试零删除。
- [x] P3：分批覆盖全局、实例、模块及静态类 API，核对重载与环境契约。
  - 证据：786 个 API 入口状态为 Mapped 676 + MappedSpecialized 7 + MappedKnownDefect 32 + MappedUnexecuted 69 + MappedEnvironmentGated 2；API 场景 2359 covered + 404 有据声明 + 370 逐项排除、0 uncovered；重载/命名参数/非法实参/宿主异常差异均带 `differenceDocAnchor`（77 处）或缺陷登记。
- [x] P4：同步共享目录和 error 标记规范、技能及入口，再启用共享文件。
- [x] P4：高风险交互、约束 pairwise、有界固定种子、失败最小化与回归固化。
  - 证据：见 [test.md §9](test.md)：pairwise 固定种子 `20261208`、12 组合覆盖 16/16 维度对；失败保存 seed/维度元组/最小化 `.old8`；HRI-002 按正确契约 `break=23` 保留并挂 `KnownDefectLink`，R0 移除 VM 覆写后以回归 Fact 锁定缺陷现状（`VmBreakFinallyDefect_KeepsCorrectContractWithoutOverride`）。
- [x] P5：PR 门禁、扩展/环境/性能档、差异报告和覆盖清单自动检查。
  - 证据：`.github/workflows/conformance-gate.yml`（Category=Conformance + 共享文件契约 + `conformance_report.py` 门禁）、`ci-cd.yml`（默认全量）、`performance-regression.yml`（PerformanceSmoke / nightly）；门禁输出 `coverage.json`、`conformance-report.md`、`discrepancy.md`、`unrun.md`，差异锚点 77 处。
- [x] P5：CI 报告目录规范与空发现/未知差异门禁验证。
  - 证据：`--self-test` 输出 `门禁自检：R-COVERAGE / R-DEFECT / R-EVIDENCE / R-STAGE 反例全部检出`（2026-12-09 实跑）；陈旧证据 runId 必须失败；`errors=[]`、stale/duplicates/unknown/missing 均为 0；报告目录固定为 `conformance-artifacts/`。
- [x] P6：逐条替代核验、删除无用旧测试、全量验收与文档交接。
  - 证据：迁移复核 `migration-map.json`（`deletedLegacyCount = 0`，473 文件保留理由）；R4 全量复验见 [test.md §16](test.md)（默认 8400 = 8397 通过 + 3 预声明跳过、Conformance 501/501、四级文件 938/938、性能 210/210、Architecture + 框架 90/90）。

每批完成条件与回滚点见 [plan.md](plan.md)。不得仅因文档已写完勾选实施任务。


## 本轮整体方案修订

- [x] 将 R-COVERAGE/R-DEFECT/R-EVIDENCE/R-STAGE 纳入 spec 的强制验收。
- [x] 更新设计中的场景模型、缺陷语义、运行证据及 CLI 阶段契约。
- [x] 将修正工作编排为 R0–R4，并重新打开受影响阶段。
- [x] 在 test.md 顶部标注当前结论，保留历史记录供追溯。
- [x] 校验本轮文档链接、需求与修正批次映射及 diff 格式。

## 修正批次

- [x] R0：复核全部缺陷覆写/宽松 verifier/声明 Fact，保留正确预期并重算状态。
  - 证据：`P4-HRI-002` 保留 `break=23` 正确契约、移除 VM 覆写并挂 `KnownDefectLink`（`VmBreakFinallyDefect_KeepsCorrectContractWithoutOverride` 锁定）；`Task.WhenAll.Result` 移除放宽结果集合；`KnownFailure`/`KnownDefectRecovered` 不计通过率，严格档直接失败；证据见 [test.md §14](test.md)。
- [x] R1：建立入口/规则 × ScenarioId × 模式映射、对应断言和适用性依据。
  - 证据：[scenario-catalog.json](../../Old8Lang.Tests/Conformance/Catalog/scenario-catalog.json)（848 入口、3060 适用场景、逐维度状态与 caseIds）+ [update-scenario-catalog.py](update-scenario-catalog.py) 可复现生成。
- [x] R1：落盘本轮计划与 CaseId/ScenarioId/Mode/runId/版本/断言结果。
  - 证据：[ScenarioInventoryTests.cs](../../Old8Lang.Tests/Conformance/ScenarioInventoryTests.cs) 落盘 `TestResults/conformance-inventory.json`；[EvidenceRecorder.cs](../../Old8Lang.Tests/TestInfrastructure/EvidenceRecorder.cs) 逐 CaseId×Mode 追加 JSONL（runId/catalogVersion/scenarioIds/modeOutcome/actualStage/failureReasons）。
- [x] R2：门禁双向核对计划、发现、TRX 与结果；检测部分执行、缺模式、重复、陈旧记录。
  - 证据：`conformance_report.py` 的 `build_plan`/`reconcile_evidence`/`reconcile_trx`/`reconcile_scenarios`；自检覆盖部分执行、重复、陈旧 runId/catalogVersion、缺模式与声明 Fact-only TRX 反例。
- [x] R2：补齐 Python CLI 的 Parse/Compile/Execute 判定，与 C# 共用阶段契约向量。
  - 证据：[stage-vectors.json](../../TestFiles/Conformance/stage-vectors.json) 6 条向量由 [StageContractTests.cs](../../Old8Lang.Tests/Conformance/FileBridge/StageContractTests.cs) 与 Python runner 共用；未知阶段判失败。
- [x] R2：将单声明 Fact 的 TRX、错误阶段错位等四项强制反例自动化。
  - 证据：`conformance_report.py --self-test` 输出 `门禁自检：R-COVERAGE / R-DEFECT / R-EVIDENCE / R-STAGE 反例全部检出`，与门禁主流程同一退出码。
- [x] R3：以字符串 API 为首批补齐场景，再逐族扩展所有语法/API 及关键组合。
  - 前期批次：String（API-INS-094..114）补 boundary/empty_or_null_negative/return_value_and_side_effect（S003–S006）；List（L001–L014）与 Array（A001–A007）清零 uncovered；GLB 115 入口补 boundary/invalid/Assert normal 并逐项排除跨模式不一致维度；STC 63 入口 × 4 维度补齐四套件，covered 209 + excluded 43 = 252。详见 [test.md §14](test.md)。
  - 全族收口：MOD/SYN 及其余族已推广完成——清单 848 入口、适用场景 3060 = covered 2656 + declared 404（全部带原因）+ 0 uncovered，另 excludedDimensions 402；9 个语法族与 6 类 API 调用形式均有三模式执行用例，501 项 Conformance 全绿。扩展方法优先级用例与 Grammar §5.6 冲突，按缺陷移除并逐项排除（[test.md §15](test.md)、[changes/Todo.md](../Todo.md)）。
- [x] R3：重新核对环境档与历史回归替代证据，分别报告登记/映射/执行/正确通过率。
  - 证据（2026-12-09 门禁 `coverage.json`，分母含缺陷/声明/未执行）：登记率 848/848 = 1.0；映射率 covered 2656/3060 = 0.868；执行率 2757/3060 = 0.901；正确通过率 2686/3060 = 0.8778。分模式 planned/executed/passed 均 388/388/366；证据 1194 条、执行 1164 次、通过 1125、已知缺陷模式对 28、动态补充 30。环境档：macOS arm64 上仅 `python_runtime`（`PYTHONNET_PYDLL` 未设置）使 SYN-MOD-004-N1 列为 environmentDeferred，MySQL/Postgres 等外部服务项与 NetLib/序列化/ML/ORM 的不可构造类型项按原因未执行（69 项 MappedUnexecuted + 2 项环境门控）。历史回归：旧 xUnit 与四套文件零删除，迁移复核记录于 `migration-map.json`（`deletedLegacyCount = 0`，473 项保留理由见 §11.1）。
- [x] R4：全量复验并逐条满足 spec，更新最终结论后再关闭 P6。
  - 证据：[test.md §16](test.md)：spec §4 九条与 §4.1 四项门禁逐条审计；默认门禁 `errors = []`，自检四项反例全部检出；严格档 exit 1 为预期阻挡（404 declared + 28 KnownFailure + 41 UNEXPECTED_PASS）；全量 8400 = 8397 通过 + 3 预声明跳过。
