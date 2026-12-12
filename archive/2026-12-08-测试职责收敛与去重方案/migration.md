# 迁移、去重与删除规则

本文件落实 D14。删除授权来自用户已选择的逐批退出策略，但执行者必须先完成本文件的替代证明；不能先删再补覆盖。

## 1. 基线盘点

P0 记录当前 commit、工作树状态、现有测试发现与运行档、场景/环境/Skip、耗时和资源角色。当前工作区已有其他修改，不回滚、不覆盖、不自动提交；盘点绑定本轮工作树指纹，不能复用其他 chat 的旧报告当当前证据。

旧 migration-map 的文件级分类只作候选索引。旧 summary 中的“已映射”不是实际覆盖证明，必须审计到方法、数据行与可观察断言。对于生成/参数化测试记录生成规则和稳定数据键，不只记录一个 Theory 方法。

## 2. 迁移记录

目标 tests/Catalog/migration-map.json 每项包含：

```text
MigrationId
  oldPath / oldType / oldMethod / oldDataKeys / sourceFingerprint
  observations[{id, behavior, expected, assertionLocation}]
  disposition: Move | Merge | Split | ReplaceWeak | KeepMechanism | RemoveDuplicate
  targetPaths / testIds / CaseIds / ScenarioIds / assertionIds
  oldRun / newRun / resultComparison / knownDefectReferences
  removedPathsOrMethods / removalReason / batchId / reviewedEvidence
```

真正无断言的旧测试可标 ReplaceWeak，但其声称的行为仍需判定是否建立新有效测试。删除无用或重复文件有明确理由；不是把“未覆盖”直接改成“无需测试”。

## 3. 判定树

1. 断言 Token、AST 或解析诊断 → Parser。
2. 断言程序结果/输出/状态/错误且是公开语言行为 → Conformance/Language 或 Api。
3. C# 直接调用扩展库算法/协议 → Libraries。
4. 断言 Runtime 算法/数据状态 → Runtime。
5. 断言 IL/字节码/VM 栈/解释器现场 → Backends 相应目录。
6. LSP 服务/协议 → LanguageServer。
7. 架构不变量、宿主、CLI、包项目和基准工具 → Integration。

文件含多个归属时逐方法拆分；方法同时含多个独立行为时进一步拆场景，并保留各原断言观察。简单输入差异使用数据行，不按执行后端复制三份逻辑。

## 4. 常见旧目录归位

| 旧位置 | 处理 |
|---|---|
| Language | 三端手写 runner 替换为 Conformance，每项副作用继续观察 |
| EdgeCases、Error | AST 归 Parser、程序行为归 Conformance、运行时算法归 Runtime |
| Parser/Lambda 中声称闭包行为但只 NotNull | 保留必要 lambda 结构，语义另建有效契约 |
| Interpreter/Compiler/VM 的普通运算、函数和集合 | 合并为行为契约，保留真实模式差异 |
| Interpreter/Modules/StandardLibrary | 语言调用归 Api，导入文件行为归共享文件，加载器机制归 Interpreter |
| Libraries、NetLib | C# 能力统一 Libraries；按算法/协议而非旧路径归类 |
| InstanceMethods、TypeSystem | 语言行为归 Api/Language；分派/推断算法归 Runtime |
| Diagnostics | 共享数据归 Runtime，具体后端调试归 Backends，LSP 集成归 LSP |
| Architecture、ProjectManagement | Integration 内按 Architecture/ProjectSystem/CLI 归类 |
| Benchmarks/Tests | 工具测试归 Integration；产品性能归对应领域性能档 |
| 四模式 TestFiles | 逐入口/资源核验后迁共享文件或专项归位，禁止按文件夹直接删除 |

## 5. 一批的完成条件

- 旧方法与断言登记完整，真实行为和目标归属明确。
- 新测试包含全部原有有效观察，弱断言得到补强；独立预期不来自照抄当前输出。
- 正常/边界/错误及约定副作用场景映射有效，没有悬空 TestId/CaseId。
- 当前版本新旧双跑同等可比集合；错误、环境、已知缺陷等不能只比较总通过数。
- 不同结果逐项解释；发现新产品缺陷记 Todo，不能擅自放进允许基线。
- 新资源、配置、发现规则、Trait、namespace/FQN 过滤和友元同时更新；旧项目仍需要 internals 时保留双友元。
- 移除已替代旧方法/文件与其独占资源；仍被引用的 helper 不删除。
- 删除后重跑该批新测试、布局/证据门禁及受影响项目；必要架构检查通过。
- 更新 task/test 和迁移映射；本批尚有缺口不标完成。

可先进行保持断言不变的项目搬迁，再进行语义合并；每个批次记录 Move 与 Merge，不把重新命名包装成去重成果。旧测试跑不起来时先记录不可比原因和具体证据，不能默默记成双跑通过；需人工复核对应新测试保留其意图。

## 6. 四套文件和脚本退出

为旧 .old8 分别登记 Entry、Helper、Manual、Performance、BackendFixture。入口若已由更小契约完整替代，可删除源文件；需要真实文件路径/导入语义的迁为共享 manifest；只供机制的归专项 fixture。

旧脚本每个迁移窗口只扫描未迁移的旧集合，防止新共享目录被再次全量扫描。原脚本零发现门禁仍保留，直到明确从 CI 调用图移除该入口；不保留扫描空目录的绿色脚本。

退出条件：所有入口有最终归属，未登记辅助资源清零，CI/技能/文档/解决方案不再依赖旧路径，统一聚合入口验证通过。完成后删旧测试 csproj、旧目录和四 runner，不留空兼容测试项目。可提供文档中的新命令映射，不创建伪通过兼容壳。

## 7. 历史追溯与回滚

历史产品测试由 Git 和 migration-map 追溯，不把退役可执行测试整体复制到 archive 继续占据发现入口。changes 文件夹按 AGENTS 的规则保持，过时方案只有明确决定后才整体移动 archive，本规划阶段不移动旧 change。

每批回滚以恢复该批旧文件及入口为边界，不能混合回滚其他 chat 的变更。门禁、资源和项目引用与测试代码一起回滚，避免源文件恢复后找不到依赖。任何 Git commit/push 不由本规划自动授权。

## 8. 去重成果报告

按批记录旧/新源码文件、逻辑契约数、适用模式数、有效观察目标、默认/环境/性能实际执行及耗时。文件减少不自动代表更快：一份契约仍执行三端。重复执行减少应由统一计划证明；CLI 与行为测试分别声明新增观察价值。

## 9. 与现行 AGENTS 规则的原子切换

在现行 AGENTS.md 仍要求模式目录和原命令时，旧测试继续按现行规则运行。每次将某批次或入口迁入新目录之前，先在同一变更中明确过渡期双路径的适用范围与退出条件，同步 AGENTS.md、Docs/TESTING_GUIDE.md、CI、测试技能及其 references；新旧入口在切换过程中均有可执行验收，禁止出现无有效入口的空窗。最终 P7 删除过渡规则，完成全仓路径与命令残留扫描。

## 10. 现有工具的逐职责迁移

| 现有工具/资产 | 必须核对的目标与验证 |
|---|---|
| `Old8Lang.Tests/Conformance/Tools/conformance_report.py` | 将清单校验、TRX/证据对账、已知差异及反例自检逐功能映射到 `reconcile_results.py`/`check_layout.py`，相同正反例新旧双跑 |
| `TestFiles/Conformance/run_conformance_tests.py` 与 `.sh` | 阶段识别、退出码、stdout、文件副作用及 CLI 验收迁入 FileBridge/Integration 的入口；保留 `stage-vectors.json` 双端验证，不让 CLI 子集丢失原有观察 |
| `changes/2026-12-08-测试体系重构方案/update-scenario-catalog.py` | 已迁为 `tests/Tools/update_scenario_catalog.py`：输入 `tests/Catalog/{syntax,api}-catalog.json` 与本轮 inventory，输出 `tests/Catalog/scenario-catalog.json`；用同一 inventory 重生成，除新增 48 个生成用例外与旧清单逐条一致 |
| `TestFiles/TestProjects/prepare-dlls.sh` | 记录测试程序集构建、DLL 复制及包布局，保留可重复的离线项目夹具与运行验证 |

P0 对 `TestFiles/Scripts/`、`TestProjects/`、`ManualTests/`、`Performance/`、`Library/` 的每个静态文件及 `.o8c`/DLL/脚本单列 owner、入口/资源角色、引用、目标及必要性；没有证据不能因候选目标目录仅列示例就删除。对 `Old8Lang.Tests/Performance/LazyPipelineEvidenceTests.cs`、`Error/`、Conformance/Pilot 和 Benchmarks/Tests 等候选来源尤其逐断言核查。

性能和环境分档按方法及数据行登记，不能按目录统一推断；同一个 LSP Performance 文件可能同时含 Performance 与 PerformanceSmoke，迁移时保留各自 Trait、运行档与隔离。
