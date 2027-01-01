# Old8Lang AI 治理与门禁加固 — 需求与验收规格（v0.3）

- **方案版本**：v0.3（已通过 Reviewer 独立方案审核，用户已确认执行 Phase 1 + Phase 2 全部内容并落库）
- **项目目录**：`/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang`
- **工作分支**：`master`（基线提交 `966111350`）
- **对齐理念**：poteto（Lauren Tan）“倒信任金字塔 + 消除文本债 + 确定性门禁优先”

## 1. 目标

在复用 Old8Lang 现有工程底座（七项目测试体系、程序集分层、`dev_check.py`、`check_layout.py`）的前提下完成四项加固：

1. **规则下沉为确定性门禁**：将目前仍依赖 `AGENTS.md` / checklist 人工遵守的 4 类高发规则（AST/Visitor 代码生成同步、Parser 禁止手工字符串关键字分派、非组合根禁止修改进程默认标准库目录、禁止静默空 `catch`）下沉为编译期或 `dev_check.py` / CI 硬门禁，并在报错消息中给出直接修法。
2. **清理文本债与防漂移**：消除 `AGENTS.md` 与 `old8lang-dev` 技能的双份重复维护，为 `AGENTS.md` 设定 180 行硬预算，补齐 `Docs/` 索引闭环与 `CHANGELOG.md` 精简结构门禁。
3. **收紧静态分析与示范性存量减债**：筛选 `.editorconfig` 中高信号 `CA*`/`IDE*` 规则分批升级为编译期错误（禁止 `#pragma` 凑数），并在 Phase 2 示范性削减热点存量大文件与契约债基线。
4. **固化“踩坑 → 下沉门禁”反哺闭环**：在 `Docs/DEVELOPMENT_WORKFLOW.md` 与收尾清单中确立四级规则升级决策树，防止后续修完 AI 失误继续往 `AGENTS.md` 堆散文补丁。

## 2. 范围

### Phase 1（治理底座与文本债收口）
- **代码生成器与门禁脚本**：
  - `Old8Lang.CodeGen/`（`Program.cs`、`Configuration/CodeGenConfig.cs`、`Scanner/AstNodeScanner.cs`、`Generator/VisitorInterfaceGenerator.cs`、`Generator/AcceptMethodGenerator.cs`、`Generator/VisitorImplementationGenerator.cs`）
  - `Old8Lang.Runtime/Execution/Nodes/SuperProxy.cs`、`Old8Lang.Runtime/AST/Visitor/Generated/`
  - `tools/dev_check.py`、`tests/Tools/run_tests.py`、`tests/Tools/check_layout.py`、`tests/Tools/test_dev_workflow.py`
- **编译期自定义 Roslyn 分析器与配套调整**：
  - 新增 `Old8Lang.Analyzers/`（`Old8Lang.Analyzers.csproj`、`AnalyzerReleases.Shipped.md`、`AnalyzerReleases.Unshipped.md`、`O8A001` / `O8A002` / `O8A003`）
  - `Directory.Packages.props`、`Directory.Build.targets`、`Old8Lang.slnx`
  - `Old8Lang.Runtime/Semantic/StaticModeCompatibility.cs`、`tests/Old8Lang.Tests.Runtime/Semantic/StaticModeCompatibilityTests.cs`
  - `tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj`、`tests/Old8Lang.Tests.Integration/Architecture/ArchitectureProjectDependencyTests.cs`，以及新增在 `tests/Old8Lang.Tests.Integration/Architecture/` 的分析器单测和 `CodeGenDriftTests.cs`
- **静态风格规则与存量清理**：
  - `.editorconfig`、全仓 12 处真实 C# 空 `catch` 存量及 `.editorconfig` 升级暴露的小存量违规修复
- **AI 规则与文档收口**：
  - `AGENTS.md`、`.agents/skills/old8lang-dev/SKILL.md`、`.agents/skills/old8lang-dev/references/checklists.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`Docs/ARCHITECTURE.md`、`Docs/README.md`、`Docs/CHANGELOG.md`（仅修正第 857 行排版格式）

### Phase 2（示范性存量减债）
- 拆分 `Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs`（当前 1640 行，基线 1682 行）并移除 `tests/Catalog/legacy-large-files.json` 中对应条目。
- 迁移 `tests/Catalog/legacy-contract-debt.json` 中 3–5 个高频 `directBackends` 文件至 `Contract.Ok` / `Contract.Error`，运行 `python3 tests/Tools/contract_rules.py --shrink`。

## 3. 非目标

1. 不改变 Old8Lang 任何语言语法、标准库 API 或三后端运行时语义（`StaticModeCompatibility` 仅增加带默认 `null` 的兼容参数，不破坏现有调用方，不新增 `Docs/CHANGELOG.md` 语法/API 条目）。
2. 不一次性重构全仓全部 136 个存量大文件，不处理语言行为类已知缺陷。
3. 不一刀切删除代码注释：保留公共 API XML 文档注释（`Docs/DEVELOPMENT_WORKFLOW.md §9.1`）以及解释设计约束、字节码布局与边界原因的注释。
4. 不引入外部多 Agent 编排器（如 `noodle`）或第二套 `brain/` 知识库。
5. 不重复实现已由 `contract_rules.py` 管控的只减不增规则（`R-LAYOUT-10`/`11`）。

## 4. 验收标准

### 4.1 必补自动化测试
1. **CodeGen 端到端测试（`tests/Old8Lang.Tests.Integration/Architecture/CodeGenDriftTests.cs`）**：随构建后 xUnit `Architecture` 集运行，按当前配置定位 `Old8Lang.CodeGen/bin/<Configuration>/net10.0/Old8Lang.CodeGen.dll`（找不到 DLL 时给出“需先构建 `Old8Lang.slnx`”的清晰断言消息），子进程在隔离临时目录验证：连续两次生成确定一致且无时间戳、干净副本 `--check` 返回 `0`、篡改/缺失/多余孤儿 `*.Accept.generated.cs` 返回 `1` 并指明类型、正常重跑自动清理孤儿且 `--check` 恢复 `0`、缺失 `--config` 返回非零且不静默回退。
2. **门禁脚本纯 Python 单测（`tests/Tools/test_dev_workflow.py`）**：零构建依赖，用 `unittest.mock` 覆盖 `dev_check.py`/`run_tests.py` 调用 `Old8Lang.CodeGen.dll --check` 的接线、失败阻断、DLL 缺失报错，以及 `--install-hooks` 与非 CI 未启用提示。
3. **Roslyn Analyzer 单测（`tests/Old8Lang.Tests.Integration/Architecture/`，`CSharpCompilation` + `CompilationWithAnalyzers`）**：完整覆盖 `O8A001`、`O8A002`、`O8A003` 的全部正反例。
4. **布局门禁自测（`tests/Tools/check_layout.py --self-test`）**：既有注入与 `M-docs`/`M-docs-fence` 全绿，新增 `R-DOCS-02`/`03`/`04` 正反例。

### 4.2 验收命令与定量通过标准
1. `python3 tests/Tools/check_layout.py --self-test` 退出码 `0`。
2. `python3 tests/Tools/run_tests.py --self-test` 退出码 `0`。
3. `python3 -m unittest tests/Tools/test_dev_workflow.py` 全部通过（且可在无构建产物的冷启动条件下通过）。
4. 本地默认 SDK（`11.0.100`）：`dotnet build Old8Lang.slnx -c Debug -warnaserror` 与 `dotnet build Old8Lang.slnx -c Release -warnaserror` 均零警告零错误。
5. CI 等价 `.NET 10.0.100` SDK：`dotnet /usr/local/share/dotnet/sdk/10.0.100/dotnet.dll build Old8Lang.slnx -c Release -warnaserror` 零警告零错误（仓库不遗留 `global.json`）。
6. `dotnet Old8Lang.CodeGen/bin/Release/net10.0/Old8Lang.CodeGen.dll --check --config Old8Lang.CodeGen/visitor-codegen.json` 退出码 `0`。
7. `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` 全部通过（含 39 项目白名单、`O8A001`–`O8A003` 单测、`CodeGenDriftTests`）。
8. `python3 tools/publish_playground.py` 执行通过。
9. `python3 tools/dev_check.py --tier full`（七项目默认档 Release / `--gate pr` + `CodeGen --check` + `Docs/examples` 全文本三模式运行）全绿通过。
10. 定量交付门槛：
    - `AGENTS.md` 瘦身至 **≤ 160 行**（受 `R-DOCS-04` 180 行门禁保护），原有 14 条硬规则 100% 有明确承接，外部引用的两个锚点 `#changelog-规则` 与 `#ai-分级验证矩阵何时跑什么` 完好；
    - `Docs/ARCHITECTURE.md §2` 含完整 39 项目清单表；`R-DOCS-02` 0 孤儿文档；
    - 全仓真实 C# 违规空 `catch` 清零（12 → 0），`O8A002` 零测试豁免；
    - Phase 2：`ClassParser*.cs` 全部拆分文件均 **≤ 600 行**且移出 `legacy-large-files.json`；`legacy-contract-debt.json` 的 `directBackends` 文件数净减少 ≥ 3 个。
11. 测试报告写入本目录 `test.md`（含 `.editorconfig` 未升级规则的实测违规计数台账）。
