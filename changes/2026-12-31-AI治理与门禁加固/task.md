# Old8Lang AI 治理与门禁加固 — 执行清单

- **状态**：方案 v0.3 已通过 Reviewer 独立审核并经用户确认，待 Supervisor 纳入 `TASKS.md` 排期执行（范围：Phase 1 + Phase 2）
- **参考**：[spec.md](spec.md) · [design.md](design.md) · [plan.md](plan.md)

## Phase 1：治理底座与文本债收口

### 1.1 CodeGen 确定化与 `--check` 防漂移门禁
- [ ] 将 `Accept<TResult>` 迁回 `Old8Lang.Runtime/Execution/Nodes/SuperProxy.cs` 并删除 `Generated/SuperProxy.Accept.generated.cs`
- [ ] 修复 `AstNodeScanner.cs` 路径归一化 `/`、`Regex.Escape` 与 `Ordinal` 排序
- [ ] 移除 3 个生成器时间戳并统一 LF，修复 `CodeGenConfig.Load` 相对路径解析与配置缺失报错
- [ ] 实现 `--check`（缺失/内容漂移/孤儿三类检测）与正常模式孤儿文件自动清理，刷新 `Generated/*.cs`
- [ ] 接入 `tools/dev_check.py` 与 `tests/Tools/run_tests.py`（直接调用已构建 `Old8Lang.CodeGen.dll`）
- [ ] 新增 `tests/Old8Lang.Tests.Integration/Architecture/CodeGenDriftTests.cs` 端到端测试（找不到 DLL 时提示需先构建 `Old8Lang.slnx`）
- [ ] 在 `tests/Tools/test_dev_workflow.py` 补充纯 mock 的 CodeGen `--check` 接线与 `--install-hooks` / 非 CI 提示单测

### 1.2 `Old8Lang.Analyzers` 编译期 Roslyn 分析器
- [ ] 收紧 `Directory.Build.targets` RID 条件并增加 `Old8LangAttachAnalyzers` 防重复挂载块
- [ ] `Directory.Packages.props` 新增 `Microsoft.CodeAnalysis.Analyzers 3.11.0`
- [ ] 创建 `Old8Lang.Analyzers/`（`netstandard2.0`、`VersionOverride="4.14.0"`、`AnalyzerReleases.{Shipped,Unshipped}.md`）并加入 `Old8Lang.slnx`
- [ ] 更新 `Old8Lang.Tests.Integration.csproj` 与 `ArchitectureProjectDependencyTests.cs` 两处白名单（总数 `38 → 39`）
- [ ] 实现 `O8A001`（解析器禁手工字符串关键字分派）、`O8A002`（禁非组合根改默认目录）、`O8A003`（禁静默空 `catch`）
- [ ] 在 `StaticModeCompatibility` 增加可选 `StandardLibraryCatalog?` 参数并更新 `StaticModeCompatibilityTests.cs`（实现 `O8A002` 零测试豁免）
- [ ] 清理全仓 12 处真实 C# 违规空 `catch`
- [ ] 在 `tests/Old8Lang.Tests.Integration/Architecture/` 新增 `O8A001`–`O8A003` 完整正反例单元测试

### 1.3 `.editorconfig` 高信号规则分批升级
- [ ] 逐条实测第一批（`CA1816`、`CA2219`、`CA2201`、`CA2208`、`CA5350`、`CA1806`），违规 ≤ 30 处且安全者真修后升为 `warning`
- [ ] 逐条实测第二批（`CA1860`、`CA1861`、`CA1865`、`CA1866`、`CA1868`、`CA1869`、`CA1510`、`CA1512`、`CA1513`、`IDE0028`、`IDE0306`），按同阈值升级
- [ ] 在 `test.md` 记录全部候选规则的实测违规计数与升级/保留结论（零大范围 `#pragma`）

### 1.4 文档门禁、Hooks 引导与文本瘦身
- [ ] 在 `Docs/ARCHITECTURE.md §2` 补齐完整 39 项目分层清单表
- [ ] 瘦身 `AGENTS.md`（≤ 160 行，保留 `#ai-分级验证矩阵何时跑什么` 与 `#changelog-规则`，14 条硬规则全承接，补齐 `API_Mode_Comparison.md` 与 `FAQ.md`）
- [ ] 瘦身 `.agents/skills/old8lang-dev/SKILL.md`，消除与 `AGENTS.md` 的双份重复
- [ ] 修正 `Docs/CHANGELOG.md:857` 排版格式
- [ ] 在 `Docs/DEVELOPMENT_WORKFLOW.md §4.3` 与 `checklists.md` 固化“踩坑 → 下沉门禁”反哺闭环
- [ ] 在 `tests/Tools/check_layout.py` 实现 `R-DOCS-02`、`R-DOCS-03`、`R-DOCS-04` 及 `--self-test` 正反例
- [ ] 在 `tools/dev_check.py` 实现 `--install-hooks` 与非 CI 未启用钩子提示

## Phase 2：示范性存量减债
- [ ] 将 `Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs` 按 `partial class` 拆分为 3–4 个 ≤ 600 行文件，并从 `tests/Catalog/legacy-large-files.json` 移除该条目
- [ ] 将 `tests/Catalog/legacy-contract-debt.json` 中 3–5 个 `directBackends` 文件迁移至 `Contract.Ok`/`Contract.Error`，运行 `python3 tests/Tools/contract_rules.py --shrink`

## 终态验收与报告
- [ ] `python3 tests/Tools/check_layout.py --self-test` 通过
- [ ] `python3 tests/Tools/run_tests.py --self-test` 通过
- [ ] `python3 -m unittest tests/Tools/test_dev_workflow.py` 通过（冷启动无构建依赖）
- [ ] 本地默认 SDK（`11.0.100`）`Debug` / `Release` `-warnaserror` 双配置构建通过
- [ ] `.NET 10.0.100` SDK `Release` `-warnaserror` 构建通过（无 `global.json` 残留）
- [ ] `Old8Lang.CodeGen.dll --check` 返回 `0`
- [ ] `Old8Lang.Tests.Integration` `Architecture` 集全通过
- [ ] `python3 tools/publish_playground.py` 通过
- [ ] `python3 tools/dev_check.py --tier full` 全绿通过
- [ ] 撰写 `test.md` 测试报告并完成独立代码审核
