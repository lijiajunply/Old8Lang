# 方案复核记录（2026-12-12）

本次为静态复核，未运行产品测试或执行迁移。目标是判断方案是否足以证明现有测试有归属、阶段可落地以及约束一致；结论是**方案方向可行，但当前清单只能作为候选目标设计，不能宣称已完整覆盖现有测试**。

## 已发现并修正的方案缺口

| 发现 | 修正与证据 |
|---|---|
| 旧测试来源映射不足 | 当前 `Old8Lang.Tests/` 有 742 个 `.cs` 文件，候选清单仅 70 个出现精确文件路径（其中 64 个是 LSP）；其他主要为目录级来源。已在 spec、清单及本记录明确限制，P0 必须逐方法/数据行/断言登记并校准文件清单。 |
| 资源落点不完整 | `TestFiles/Scripts`、`TestProjects`、`ManualTests`、`Performance`、`Library` 和 `.o8c`/DLL/脚本没有逐项落点；`migration.md §10` 明确逐文件盘点、引用与去留条件。候选的 30 个资源条目不是现有资源的完整映射。 |
| 来源路径错误 | 已将 `Old8Lang.Syntax/LangParser/ParserHelpers` 改为实际存在的 `Old8Lang.Core/LangParser/ParserHelpers`。 |
| 原工具退出缺少功能映射 | `migration.md §10` 列出 conformance_report、共享文件 runner、清单生成器及项目 DLL 准备脚本的替代和新旧反例对照要求。 |
| 迁移期内部访问中断 | NetLib 旧友元需与新 Libraries 友元并存，旧项目退出后再移除；基准工具内部访问须通过公开 CLI 或精确友元。见 design、plan、execution。 |
| 普通 xUnit 证据体系未经验证 | 当前结构化记录由 Conformance 提供；P1 增加真实 Fact、动态/静态 Theory 数据行与 TRX 的发现和关联试点，失败须停止相关门禁并修订方案。 |
| 多模式 Theory 的失败分类有盲点 | 明确 TRX 行与 Case×Mode×断言的一对多结构化对账；缺断言、首错提前中断或无法区分新旧失败均视为证据不完整。 |
| 现有 KnownFailure 与拟议门禁不同 | 非严格 `ConformanceAssert.Pass` 可直接返回导致 TRX Passed；execution §10 要求改造并用同一组新旧反例验证，不将现状通过误认正确。 |
| AGENTS 与新目录切换时点冲突 | migration §9 要求在适用批次同步更新过渡规则、文档、CI 和技能，再执行新目录迁移；最终统一清理。技能 references 也已加入联动清单。 |
| 性能按文件归档会丢 Trait | 明确逐方法/数据行保留 Performance 与 PerformanceSmoke，目录不能替代运行档位。 |
| 过渡执行与容量未量化 | 明确旧/新唯一常规执行集合、例外双跑和未启用项目状态；P0/P1/P2 测量时长，禁止因超时静默减少 PR 全量范围。 |
| 输入指纹可能被产物污染 | execution §10 明确纳入未跟踪输入并排除 bin/obj、产物与时间戳；`--no-build` 需验证配置与版本。 |
| Tag 严格发布未经用户选择 | 标为待审提案，不作为已确认决策；现行发布行为要先核对并单独确定切换。 |

## 尚未完成的实证

- 尚未把 742 个测试源码和 TestFiles 的每个文件映射到目标，也未检查每个方法的每条断言；方案不具备直接批量删除旧测试的证据。
- 当前 411 个测试文件、200 个目录只是目标草案计数，可能在 P0 增减；没有证明它们能包含所有现有测试、构建或被发现。
- xUnit/TRX 数据行稳定键、多端断言采集和精确基线匹配需要在 P1/P2 做实际 PoC；现有设计不构成验证结果。
- 容器镜像版本、平台依赖、基准工具引用和三平台耗时均需实施时实测。
- 规则/API 场景总分母仍须人工核验；既有 catalog 标记和文件数量不能证明覆盖完成。

## 本次范围

本复核修正文档和候选清单，没有改动生产代码、测试代码、旧测试资源或 CI。详细阶段检查见 plan.md 与 task.md，验证命令及输出见 test.md。

## 实施后验收复核（2026-12-12）

结论：项目/目录搬迁和运行基础设施已经落地，但尚不符合“语义去重、系统补齐覆盖和精确执行证据全部完成”的原验收要求。不能仅以保持旧断言的文件搬迁和测试全绿关闭 P3–P7。

- `tests/Catalog/migration-map.json` 显示 739 项 Move、3 项 ReplicatePerProject，Backends 接收 500 个文件；`Backends/Compiler/Functions/ClosureTests.cs` 仍验证基本闭包结果，说明公共语义尚未统一归 Conformance。
- `Conformance/Language/Collections/ObjectDestructuringTests.cs` 等仍自带 RunAllThreeModes；迁目录未完成统一 Case/Runner/证据归口。
- Parser `Expressions/LambdaTypeInferenceTests.cs` 仍多处仅 Assert.NotNull；migration-map 记录 weakAssertionMethods=608。旧断言未丢失不等于原弱断言已补强。
- scenario-catalog 的 applicable=3060、covered=2656、declared=404、mappingRate=0.868；api-catalog 尚有 MappedUnexecuted=69、MappedKnownDefect=32。uncovered=0 不能表述为所有适用场景已有效执行覆盖。
- ConformanceHarness 仍先 EvidenceRecorder.Record 再执行模式和清理断言；ConformanceAssert 非严格路径对已知失败直接 return。known-defects.json 为空不代表没有产品缺陷。这不符合保留真实失败并按模式/观察精确匹配的目标。
- reconcile_results.py 主要核对七项目、计数及汇总状态，尚未实现合同要求的逐 TestId/dataKey/Scenario/Mode/Assertion 双向集合对账。
- 远端两个已登记运行 48938711176、48938724795 本次查询时仍 in_progress，三平台不能计完成。

本次执行 `check_layout.py` 通过；对已有 run 20261212T054806Z-e49ae9f4 执行 `reconcile_results.py` 返回 ok=true。仅说明当前检查器接受已有产物，不证明其未实现的验收要求已满足。未重新运行全套产品测试。

建议重开 P3 公共行为去重与 Parser 补强、P4 实际场景覆盖、P1/P2 精确证据与缺陷门禁、P7 总体验收；保留已完成的七项目搬迁、资源归位和本机测试成果。
