# Old8Lang AI 治理与门禁加固 — 实施计划（v0.3）

- **交付范围**：Phase 1 + Phase 2（全部已获用户确认）
- **项目目录**：`/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang`
- **工作分支**：`master`（由 Supervisor 按任务图排期调度）

## 阶段划分与依赖关系

### Phase 1：治理底座与文本债收口

内部按以下不可绕过的先后依赖推进：

1. **Step 1.1（CodeGen 确定化与防漂移门禁）**
   - 迁回 `SuperProxy.Accept` 并删除 `Generated/SuperProxy.Accept.generated.cs`；
   - 修复 `AstNodeScanner.cs` 路径归一化、`Regex.Escape` 与 `Ordinal` 排序；
   - 移除 3 个生成器时间戳并统一 LF，修复 `CodeGenConfig.Load` 路径解析与缺失报错，新增 `--check` 与正常模式孤儿清理；
   - 重跑生成器刷新 `Generated/*.cs`；
   - 接入 `tools/dev_check.py` 与 `tests/Tools/run_tests.py`（调用已构建 `Old8Lang.CodeGen.dll`），新增 `tests/Old8Lang.Tests.Integration/Architecture/CodeGenDriftTests.cs` 与 `tests/Tools/test_dev_workflow.py` 纯 mock 单测。
   - **依赖**：无前置依赖。

2. **Step 1.2（`Old8Lang.Analyzers` 编译期门禁）**
   - 收紧 `Directory.Build.targets` RID 条件并增加 `Old8LangAttachAnalyzers` 防重复挂载块；
   - `Directory.Packages.props` 新增 `Microsoft.CodeAnalysis.Analyzers 3.11.0`；
   - 创建 `Old8Lang.Analyzers/`（`netstandard2.0`、`VersionOverride="4.14.0"`、`AnalyzerReleases.{Shipped,Unshipped}.md`、`O8A001` / `O8A002` / `O8A003`）；
   - 更新 `Old8Lang.slnx`、`Old8Lang.Tests.Integration.csproj` 与 `ArchitectureProjectDependencyTests.cs`（两处白名单 + 39 项目断言）；
   - 为 `StaticModeCompatibility` 增加可选 `StandardLibraryCatalog?` 参数并更新 `StaticModeCompatibilityTests.cs`；
   - 清理全仓 12 处真实 C# 违规空 `catch`；
   - 在 `tests/Old8Lang.Tests.Integration/Architecture/` 新增 `O8A001`–`O8A003` 正反例单元测试。
   - **依赖**：无对 Step 1.1 的硬依赖，但建议在同一批次顺序落地以避免 `Directory.Build.targets` / `Integration` 冲突。

3. **Step 1.3（`.editorconfig` 高信号规则分批升级）**
   - 按第一批（`CA1816`、`CA2219`、`CA2201`、`CA2208`、`CA5350`、`CA1806`）与第二批（`CA1860`、`CA1861`、`CA1865`、`CA1866`、`CA1868`、`CA1869`、`CA1510`、`CA1512`、`CA1513`、`IDE0028`、`IDE0306`）逐条实测；
   - 违规 ≤ 30 处且安全无副作用的规则真修后升为 `warning`；> 30 处或影响行为/签名的维持 `suggestion` 并在 `test.md` 记录实测计数；禁止大范围 `#pragma`。
   - **依赖**：需在 Step 1.2 全仓构建全绿之后执行，确保编译错误来源清晰。

4. **Step 1.4（文档门禁、Hooks 引导与文本瘦身）**
   - `Docs/ARCHITECTURE.md §2` 补齐 39 项目分层清单表；
   - 瘦身 `AGENTS.md`（≤ 160 行，保留 `#ai-分级验证矩阵何时跑什么` 与 `#changelog-规则`，14 条硬规则逐条核对承接，补入 `API_Mode_Comparison.md` 与 `FAQ.md`）与 `.agents/skills/old8lang-dev/SKILL.md`；
   - 修正 `Docs/CHANGELOG.md:857` 排版格式；
   - 在 `Docs/DEVELOPMENT_WORKFLOW.md §4.3` 与 `checklists.md` 固化“踩坑 → 下沉门禁”反哺闭环；
   - 在 `tests/Tools/check_layout.py` 实现 `R-DOCS-02`/`03`/`04` 及 `--self-test` 正反例；
   - 在 `tools/dev_check.py` 增加 `--install-hooks` 与非 CI 未配置提示。
   - **依赖**：依赖 Step 1.1–1.3 确定的最终门禁 ID 与项目数（39），确保文档与实际门禁 100% 一致。

### Phase 2：示范性存量减债

5. **Step 2.1（拆分 `ClassParser.cs` 与缩减契约债）**
   - 将 `Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs` 按 `partial class` 拆分为 3–4 个 ≤ 600 行文件并移除 `tests/Catalog/legacy-large-files.json` 对应条目；
   - 迁移 `tests/Catalog/legacy-contract-debt.json` 中 3–5 个高频 `directBackends` 文件至 `Contract.Ok`/`Contract.Error`，运行 `python3 tests/Tools/contract_rules.py --shrink`。
   - **依赖**：依赖 Phase 1 全部门禁与构建测试通过。

## 回滚点

- Step 1.1、Step 1.2、Step 1.3、Step 1.4 与 Phase 2 彼此职责解耦：任意一步若遇到超预期存量或平台回归，可单独回退该步改动而不影响前序门禁生效（具体而言，`Directory.Build.targets` 的 `Old8LangAttachAnalyzers`、`.editorconfig` 单条规则级别、`check_layout.py` `R-DOCS-*` 规则均可独立开关验证）。
