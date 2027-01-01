# Old8Lang AI 治理与门禁加固 — 技术设计（v0.3）

- **版本**：v0.3（已通过 Reviewer 独立方案审核，用户已确认）
- **核对基线**：`master` @ `966111350`

## 1. 现状实测摘要

1. **构建与 SDK 环境**：
   - `Directory.Build.props` 统一配置 `net10.0`、`LangVersion=14`、`Nullable=enable`、`AnalysisLevel=10.0-recommended`、`EnforceCodeStyleInBuild=true`、`TreatWarningsAsErrors=true` 及非 Benchmarks 的 `WarningsAsErrors=nullable`。
   - `Directory.Build.targets` 第 4–7 行在 `'$(RuntimeIdentifier)' == '' and '$(NETCoreSdkPortableRuntimeIdentifier)' != ''` 时注入本机 RID。
   - 本机同时安装 `.NET SDK 10.0.100` 与 `11.0.100`（以及 `node 24.14.1`/`npm`）；CI `.github/workflows/conformance-gate.yml` 固定 `DOTNET_VERSION: '10.0.100'` 且含 `windows-latest`/`macos-latest` 任务；`Directory.Packages.props` 固定 `Microsoft.CodeAnalysis.CSharp` 为 `5.12.0`；本地 NuGet 缓存已有 `Microsoft.CodeAnalysis.CSharp 4.14.0` 与 `Microsoft.CodeAnalysis.Analyzers 3.11.0`。
2. **CodeGen 现状**：
   - 三个生成器均写入 `// 生成时间：{DateTime.Now:...}`；`Generated/` 共 56 个文件（含不在扫描范围内的遗留 `SuperProxy.Accept.generated.cs`）。
   - `AstNodeScanner.cs:82–86` 将 `/` 替换为 `Path.DirectorySeparatorChar` 后直接拼正则，Windows 上 `**/Visitor/**` 触发 `RegexParseException`；第 179 行硬编码 `"/Value/"`；`Directory.GetFiles` 未排序。
   - `CodeGenConfig.Load` 未按 `configPath` 所在目录解析相对路径，配置缺失时静默回退退役路径 `../Old8Lang/AST`。
   - `tests/Tools/run_tests.py:235` 在 `dotnet build Old8Lang.slnx` 之前先执行 `test_dev_workflow.py` 等秒级 Python 单测。
3. **规则与文档存量实测**：
   - `Old8Lang.Syntax/LangParser/Parsers/` 中 `Token.Value` 字面量比较仅有 8 处 `"_"` 弃元检查、1 处 `ClassParser.cs:899` 拒绝 `"function"` 提示、2 处 `ExpressionParser.RemovedOperators.cs:20/23` 拒绝 `"&&"`/`"||"` 提示；`StatementParser.CompoundAssignment.cs:178` 为运行期变量比较。
   - 测试中修改进程默认标准库目录的调用点位于 `tests/Old8Lang.Tests.Runtime/Semantic/StaticModeCompatibilityTests.cs:30/68`。
   - 全仓有 190 处带 `when` 过滤器且有注释的合规空 `catch (Exception ex) when (...) { // ... }`；真正的 C# 违规空 `catch` 共 **12 处**（3 处裸 `catch { }`：`RoslynCollectibleUnloadTests.cs:75`、`VMExecutionPerformanceTests.cs:667`、`VMMemoryUsageTests.cs:455`；9 处无注释具体/带过滤空 `catch`，含 `LoopbackEchoServer.cs:123`）。
   - `AGENTS.md` 257 行（24 KB），被 `Docs/CHANGELOG.md:5`、`Docs/README.md:94`、`Docs/DEVELOPMENT_WORKFLOW.md:346/353` 锚点引用 `#changelog-规则` 与 `#ai-分级验证矩阵何时跑什么`；`Docs/ARCHITECTURE.md §2` 缺少完整项目清单表；`Docs/API_Mode_Comparison.md` 与 `Docs/FAQ.md` 未在 `AGENTS.md` 索引。
   - `Docs/CHANGELOG.md:857` 排版为 `**语法**（数组字面量或数组解构）：...`，第 1180–1350 行使用 `**语法 / 语义**`，第 1489–1517 行早期版本无分组标题。
   - `.editorconfig` 有 58 条 `suggestion` 规则；`legacy-large-files.json` 有 136 条（`ClassParser.cs` 基线 1682 行、现 1640 行）；`legacy-contract-debt.json` 有 25 个 `directBackends` 文件。

## 2. 模块 A：`Old8Lang.CodeGen` 确定性生成与 `--check` 防漂移门禁

1. **确定性生成与跨平台修复**：
   - 删除 `VisitorInterfaceGenerator.cs`、`AcceptMethodGenerator.cs`、`VisitorImplementationGenerator.cs` 中的 `// 生成时间：...` 行，统一 LF（`\n`）输出，比较时规范化 `\r\n` → `\n`。
   - 修复 `AstNodeScanner.cs`：`Directory.GetFiles` 结果归一化为 `/` 并按 `StringComparer.Ordinal` 排序；`IsExcluded` 对归一化 `/` 路径先 `Regex.Escape` 再替换 `\*\*` → `.*`、`\*` → `[^/]*`；`DetermineCategory` 对归一化路径判断 `normalizedPath.Contains("/Value/", StringComparison.Ordinal)`。
   - 归位 `SuperProxy`：参照 `IVisitor.Extensions.cs` 与 `FuncLangValue.cs:366`，将 `Accept<TResult>(IVisitor<TResult> visitor)` 迁回 `Old8Lang.Runtime/Execution/Nodes/SuperProxy.cs`，删除 `Old8Lang.Runtime/AST/Visitor/Generated/SuperProxy.Accept.generated.cs`，让 `Generated/` 100% 由 CodeGen 独占管理（1 个 `IVisitor.generated.cs` + 54 个 `*.Accept.generated.cs`）。
   - 重跑生成器刷新 `Generated/` 产物。
2. **`CodeGenConfig.Load` 路径与错误处理**：
   - `configPath` 不存在时抛出 `FileNotFoundException`（`Program.cs` 捕获并返回非零退出码），禁止静默回退 `../Old8Lang/AST`。
   - `ScanDirectory` 与 `OutputDirectory` 为相对路径时，基于 `Path.GetDirectoryName(Path.GetFullPath(configPath))` 解析为绝对路径。
3. **`--check` 模式与正常模式孤儿清理**：
   - 新增 `--check`（与 `--preview` 互斥，零磁盘写入）：对比内存期望集合与磁盘 `OutputDirectory` 实际 `*.generated.cs`，检出**缺失文件**、**内容不一致**、**多余孤儿 `*.generated.cs` 文件**；有漂移时打印详情与修复命令 `dotnet run --project Old8Lang.CodeGen -- --config Old8Lang.CodeGen/visitor-codegen.json` 并返回退出码 `1`，一致返回 `0`。
   - 正常生成模式写入期望文件后自动清理 `OutputDirectory` 中不在期望集合内的多余 `*.generated.cs` 孤儿文件。
4. **接入分级门禁与 CI**：
   - 在 `tools/dev_check.py`（`small` / `standard` 档，紧接全解决方案构建后）与 `tests/Tools/run_tests.py`（`default` 档，构建完成后）统一直接调用已构建产物：
     `dotnet Old8Lang.CodeGen/bin/<Configuration>/net10.0/Old8Lang.CodeGen.dll --check --config Old8Lang.CodeGen/visitor-codegen.json`。

## 3. 模块 B：`Old8Lang.Analyzers` 轻量编译期 Roslyn 分析器

1. **项目配置与跨 SDK / MSBuild 兼容设计**：
   - 修改仓库根 `Directory.Build.targets`：
     - 第 4 行 RID 注入条件收紧为：`Condition="'$(RuntimeIdentifier)' == '' and '$(NETCoreSdkPortableRuntimeIdentifier)' != '' and '$(TargetFramework)' != 'netstandard2.0' and '$(IsRoslynComponent)' != 'true'"`；
     - 增加统一分析器挂载与防重复逻辑：
       ```xml
       <PropertyGroup>
         <Old8LangAttachAnalyzers Condition="'$(Old8LangAttachAnalyzers)' == '' and '$(MSBuildProjectName)' != 'Old8Lang.Analyzers'">true</Old8LangAttachAnalyzers>
       </PropertyGroup>
       <ItemGroup Condition="'$(Old8LangAttachAnalyzers)' == 'true'">
         <ProjectReference Include="$(MSBuildThisFileDirectory)Old8Lang.Analyzers/Old8Lang.Analyzers.csproj"
                           OutputItemType="Analyzer"
                           ReferenceOutputAssembly="false" />
       </ItemGroup>
       <ItemGroup Condition="'$(Old8LangAttachAnalyzers)' == 'false' and '$(MSBuildProjectName)' != 'Old8Lang.Analyzers'">
         <Analyzer Include="$(MSBuildThisFileDirectory)Old8Lang.Analyzers/bin/$(Configuration)/netstandard2.0/Old8Lang.Analyzers.dll" />
       </ItemGroup>
       ```
   - `Directory.Packages.props` 新增 `<PackageVersion Include="Microsoft.CodeAnalysis.Analyzers" Version="3.11.0" />`。
   - 新增 `Old8Lang.Analyzers/Old8Lang.Analyzers.csproj`：
     - `<TargetFramework>netstandard2.0</TargetFramework>`、`<IsRoslynComponent>true</IsRoslynComponent>`、`<EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>`、`<ImplicitUsings>disable</ImplicitUsings>`；
     - `<PackageReference Include="Microsoft.CodeAnalysis.CSharp" VersionOverride="4.14.0" PrivateAssets="all" />`（兼容 `.NET 10.0.100` CI 与本地 `.NET 11.0.100`，避免 `CS9057`）；
     - `<PackageReference Include="Microsoft.CodeAnalysis.Analyzers" PrivateAssets="all" />`；
     - 注册 `<AdditionalFiles Include="AnalyzerReleases.Shipped.md" />` 与 `<AdditionalFiles Include="AnalyzerReleases.Unshipped.md" />`。
   - `Old8Lang.slnx` 加入 `Old8Lang.Analyzers/Old8Lang.Analyzers.csproj`。
   - `tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj` 仅声明 `<Old8LangAttachAnalyzers>false</Old8LangAttachAnalyzers>`、常规 `<ProjectReference Include="..\..\Old8Lang.Analyzers\Old8Lang.Analyzers.csproj" />` 与 `<PackageReference Include="Microsoft.CodeAnalysis.CSharp" />`；Integration 自身源码的分析由 `Directory.Build.targets` 的 `false` 分支自动附加 `<Analyzer Include="..." />`。
   - `ArchitectureProjectDependencyTests.cs` 同步两处白名单：新增 `["Old8Lang.Analyzers/Old8Lang.Analyzers.csproj"] = []`，将 `"Old8Lang.Analyzers/Old8Lang.Analyzers.csproj"` 加入 `Old8Lang.Tests.Integration.csproj` 允许依赖，项目总数断言更新为 `39`。
2. **首批 3 条编译期诊断规则（默认 `DiagnosticSeverity.Error`，消息自带修法）**：
   - **`O8A001`（解析器禁止手工字符串分派关键字）**：
     - 作用域：`Old8Lang.Syntax` 程序集 `LangParser/Parsers/` 下的非生成源码。
     - 触发条件：以 `LangToken.Value`（语义确认接收者为 `Old8Lang.LangParser.LangToken`）与**编译期字符串常量**（`ConstantValue.HasValue && ConstantValue.Value is string`，含 `==`/`!=`、`string.Equals`、`is "literal"`、`switch` 常量标签及含常量元素的集合/数组 `Contains`）比较。与运行期变量比较不触发。
     - 放行条件：（1）常量为 `"_"`；（2）处于仅抛 `SyntaxError` 的诊断拒绝路径中，含 `if`/`switch` 分支体唯一控制流结果是 `throw CreateSyntaxError(...)`，以及比较表达式位于 `throw CreateSyntaxError(...)` 参数表达式内部。
   - **`O8A002`（禁止非组合根修改进程默认标准库目录）**：
     - 作用域：全仓所有程序集，仅放行 `Old8Lang.Hosting`、`Old8Lang.Modules.Official`、`Old8Lang.Runtime` 自身实现（零测试豁免）。
     - 触发条件：调用无参 `OfficialModules.RegisterAll()`，或调用 `StandardLibraryRegistry.Register(...)` / `SetDefaultCatalog(...)`。
     - 配套改造：`StaticModeCompatibility.GetImportRestriction` 与 `FindImportRestrictions` 增加可选参数 `StandardLibraryCatalog? standardLibraries = null`（为 `null` 时回退 `StandardLibraryRegistry.DefaultCatalog`），将 `StaticModeCompatibilityTests.cs` 改为直接传入局部 `catalog`。
   - **`O8A003`（禁止静默空 `catch` 块）**：
     - 作用域：全仓非生成代码。
     - 触发条件：（1）裸空 `catch { }`；（2）不带 `when` 过滤器（或常量 `when (true)`）的空 `catch (System.Exception) { }`；（3）捕获具体异常类型或带有效 `when` 过滤器的空 `catch` 块，当左右花括号间无任何单行/多行注释说明忽略理由时报错。
     - 清理全仓 12 处真实 C# 违规空 `catch`；全仓 190 处带 `when` 且有注释的合规代码零误报。

## 4. 模块 C：`check_layout.py` 文本债防漂移门禁与 Git Hooks 引导

1. **`tests/Tools/check_layout.py` 新增 3 条文档规则**：
   - **`R-DOCS-02`（`Docs/` 无孤儿文档）**：当 `Docs/` 与 `Docs/README.md` 存在时，要求 `Docs/*.md`（除 `README.md`）均在 `Docs/README.md` 与 `AGENTS.md`（若存在）中存在有效链接；本次同步将 `Docs/API_Mode_Comparison.md` 与 `Docs/FAQ.md` 补入 `AGENTS.md` 索引表。
   - **`R-DOCS-03`（`Docs/CHANGELOG.md` 精简结构校验）**：当 `Docs/CHANGELOG.md` 存在时，全文 `## ` 章节正文禁贴多行围栏代码块（行首 `` ``` ``）；仅校验独立成行且以 `**` 开头的分组标题（不误伤 `- **...**` 列表项）；位于 `## v1.0.0 (2026-11-28)` 之前（更晚日期新章节）内仅允许精确的 `**语法**` 或 `**API**` 分组标题且每节至少包含一个合法分组；`## v1.0.0 (2026-11-28)` 及更早历史版本节按冻结历史放行不篡改。本次同步修正第 857 行排版缺陷。
   - **`R-DOCS-04`（`AGENTS.md` 文本债预算门禁）**：当 `AGENTS.md` 存在时，总行数 ≤ **180 行**，且正文不得混入具体日期目录 `changes/\d{4}-\d{2}-\d{2}-` 的链接或单次任务进度（`changes/Todo.md` 与占位符示例除外）。
   - 自测夹具隔离：仅在目标文件存在时触发 `R-DOCS-02`/`03`/`04`，保证既有 `M-docs`/`M-docs-fence` 全绿，并新增正反例自测。
2. **`tools/dev_check.py` 本地 Git Hooks 引导**：
   - 新增 `--install-hooks`：配置 `git config core.hooksPath .githooks` 并确保 `.githooks/pre-commit`、`.githooks/commit-msg` 可执行。
   - 非 CI 环境运行 `dev_check.py` 时若未配置 `.githooks`，打印一行非阻断提示，不静默改写 git config。

## 5. 模块 D：`.editorconfig` 高信号规则分批升级

- **第一批（正确性与安全）**：`CA1816`、`CA2219`、`CA2201`、`CA2208`、`CA5350`、`CA1806`。
- **第二批（现代 C# 与性能/AI Slop 陷阱）**：`CA1860`、`CA1861`、`CA1865`、`CA1866`、`CA1868`、`CA1869`、`CA1510`、`CA1512`、`CA1513`、`IDE0028`、`IDE0306`。
- **取舍硬约束**：存量违规 **≤ 30 处** 且不改变外部行为/公共签名的规则真修后升为 `warning`（由 `TreatWarningsAsErrors` 转硬错）；**> 30 处** 或影响公共 API/热路径语义的维持 `suggestion` 并在 `test.md` 记录实测违规数；严禁大范围 `#pragma warning disable` 或 `[SuppressMessage]` 凑过编译。

## 6. 模块 E：`AGENTS.md` / 技能瘦身去重与“踩坑 → 下沉门禁”复盘闭环

1. **单一真相源拆分与锚点保护**：
   - `Docs/ARCHITECTURE.md §2` 补齐完整 **39 项目分层清单表**。
   - `AGENTS.md` 瘦身至 **≤ 160 行**，硬性保留 `#ai-分级验证矩阵何时跑什么` 与 `#changelog-规则` 两个锚点；原有 14 条硬规则 100% 有明确承接（已机器化标门禁 ID，不可机器化精炼保留）；39 项目长表改链 `Docs/ARCHITECTURE.md §2`，末尾补丁式 `record`/`required`/`init` 具体词例收拢回 `Docs/DEVELOPMENT_WORKFLOW.md §4.2`，补齐 `API_Mode_Comparison.md` 与 `FAQ.md`。
   - `.agents/skills/old8lang-dev/SKILL.md` 删除与 `AGENTS.md` 重复的分级矩阵、程序集大表与完整命令列表，改为引用 `AGENTS.md` 与 `references/assembly-map.md`。
2. **治理反哺闭环**：在 `Docs/DEVELOPMENT_WORKFLOW.md` 新增 §4.3「AI 治理与规则下沉原则」，并在 `.agents/skills/old8lang-dev/references/checklists.md` 增加收尾检查项：按四级优先级（编译期 Analyzer/`.editorconfig` → `check_layout`/`contract_rules`/`Architecture` → `Conformance` 契约/性质/差分测试 → 极简文档/技能）沉淀教训，禁止往 `AGENTS.md` 堆补丁。

## 7. 模块 F（Phase 2）：示范性存量减债

1. 将 `Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs`（现 1640 行，基线 1682 行）按 `partial class` 拆分为 3–4 个职责清晰、均 ≤ 600 行的子文件（纯方法搬移，不改逻辑与错误消息），从 `tests/Catalog/legacy-large-files.json` 移除该条目。
2. 将 `tests/Catalog/legacy-contract-debt.json` 中 3–5 个边界清晰的 `directBackends` 文件（优先 `NarrowingCrossModeTests.cs`、`AsyncEagerStartTests.cs`、`AsyncVoidAwaitTests.cs`、`ListComprehensionEagerTests.cs`、`ObjectDestructuringTests.cs`）迁移为 `Contract.Ok`/`Contract.Error`，运行 `python3 tests/Tools/contract_rules.py --shrink`。

## 8. 兼容性与风险

| 风险 | 影响 | 缓解措施 |
|---|---|---|
| CI `.NET 10.0.100` 与本地 `.NET 11.0.100` Roslyn 版本差（`CS9057`） | 引用 `5.12.0` 打挂 CI | `Old8Lang.Analyzers` 用 `netstandard2.0` + `VersionOverride="4.14.0"` + `Analyzers 3.11.0`，验收实测 `.NET 10.0.100` 构建 |
| `Directory.Build.targets` 给 `netstandard2.0` 注入 RID | `Old8Lang.Analyzers` 构建失败 | 收紧 `Directory.Build.targets` 条件，排除 `netstandard2.0` 与 `IsRoslynComponent=true` |
| `Old8Lang.Tests.Integration` 双重挂载 Analyzer | MSBuild 重复引用告警或测试漏检 | `Old8LangAttachAnalyzers=false` + 常规 `ProjectReference`，`Directory.Build.targets` 在 `false` 分支附加 `<Analyzer Include="..." />`，同步两处白名单 |
| 冷启动 CI 构建前跑 `test_dev_workflow.py` 找不到 DLL | 全新 runner 上 CI 失败 | CodeGen 端到端测试放 `Architecture/CodeGenDriftTests.cs`（构建后运行），`test_dev_workflow.py` 保持纯 mock 秒级无构建单测 |
| Windows CI `AstNodeScanner.cs` 正则崩溃或遗留 `SuperProxy.Accept.generated.cs` | Windows 任务失败 | 路径统一 `/` + `Regex.Escape` + `Ordinal` 排序；迁回 `SuperProxy.Accept` 并让正常模式自动清理孤儿 |
| `O8A001`/`O8A002`/`O8A003` 误报 | 误杀合规代码 | `O8A001` 限定编译期常量并放行 `_` 及 `throw CreateSyntaxError` 路径/内部表达式；`O8A002` 借 `StaticModeCompatibility` 重载零豁免；`O8A003` 区分无 `when` 与带 `when` 过滤 |
| `AGENTS.md` 瘦身断锚或遗失硬规则 | 跨文档断锚或规则丢失 | 硬性保留 `#changelog-规则` 与 `#ai-分级验证矩阵何时跑什么`；14 条硬规则逐条核对承接 |
| `Old8Lang.Playground`（WASM）或 `Old8Lang.Ide` 挂载 Analyzer 异常 | 构建或发布失败 | 验收实测 `Old8Lang.slnx` 全量构建 + `python3 tools/publish_playground.py` |
