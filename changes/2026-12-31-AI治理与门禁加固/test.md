# 测试报告：AI 治理与门禁加固（v0.3，Phase 1 + Phase 2）

- **项目目录**：`/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang`
- **分支 / 基线**：`master`，基线 `966111350`（方案文档提交 `d7c1e64bf`）
- **日期**：2026-12-31
- **环境**：macOS（Apple Silicon）；默认 SDK `11.0.100`；CI 等价 SDK `10.0.100`；Python 3.13；Node 24.14.1

## 1. 验收命令与结果

| # | 命令 | 结果 | 备注 |
|---|------|------|------|
| 1 | `python3 tests/Tools/check_layout.py --self-test` | 通过 | 40 个注入用例 + 债务只减不增 + 文档断链 + `R-DOCS-02/03/04` 正反例 |
| 2 | `python3 tests/Tools/run_tests.py --self-test` | 通过 | Skip 拒绝、TRX 解析、布局门禁与缺陷登记校验 |
| 3 | `python3 -m unittest tests/Tools/test_dev_workflow.py` | 通过 | 12 个纯 mock 单测，零构建依赖（冷启动可用） |
| 4 | `dotnet build Old8Lang.slnx -c Debug -warnaserror` | 通过 | 0 警告 0 错误 |
| 4 | `dotnet build Old8Lang.slnx -c Release -warnaserror` | 通过 | 0 警告 0 错误 |
| 5 | `dotnet /usr/local/share/dotnet/sdk/10.0.100/dotnet.dll build Old8Lang.slnx -c Release -warnaserror` | 通过 | CI 等价 SDK 10.0.100：0 警告 0 错误；无 `global.json` 残留 |
| 6 | `dotnet Old8Lang.CodeGen/bin/Release/net10.0/Old8Lang.CodeGen.dll --check --config Old8Lang.CodeGen/visitor-codegen.json` | 通过（退出码 0） | 55 个文件一致（`IVisitor` + 54 个 `Accept`），无时间戳、LF 统一 |
| 7 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` | 通过 | 第 1 轮审核修复后 163 个测试全过（含 39 项目白名单、`O8A001`–`O8A003` 正反例、`CodeGenDriftTests` 5 个、`AnalyzerTestHarness` 支撑） |
| 8 | `python3 tools/publish_playground.py` | 通过 | `_framework` Brotli 5.80 MB（上限 6 MB）；分析器挂载后 WASM 发布正常 |
| 9 | `python3 tools/dev_check.py --tier full` | 复审后最终全量通过（退出码 0） | 七项目默认档全绿：Parser 1517、Conformance 6409、Runtime 469、Backends 2262、Libraries 298、LanguageServer 1012、Integration 1213，合计 13180，0 失败 0 跳过 0 已知缺陷；CodeGen `--check` 通过；Docs/examples 通过 30、已标注不兼容 3、失败 0（详见 §4–§6） |
| 10 | `python3 tests/Tools/check_layout.py` | 通过 | 0 条布局债务，133 个 >600 行存量文件（`ClassParser.cs` 条目已移除） |
| 10 | `python3 tests/Tools/contract_rules.py` | 通过 | `directBackends` 20 项 314 处（25 → 20），`looseErrors` 70 项 238 处 |

## 2. Phase 1 结果摘要

### 2.1 模块 A：CodeGen 确定性生成与 `--check`
- `SuperProxy.Accept` 迁回 `Old8Lang.Runtime/Execution/Nodes/SuperProxy.cs`，删除 `Generated/SuperProxy.Accept.generated.cs`；`Generated/` 现为 1 个 `IVisitor.generated.cs` + 54 个 `*.Accept.generated.cs`，全部由 CodeGen 独占管理。
- 3 个生成器移除 `// 生成时间` 行并统一输出 LF；`AstNodeScanner` 路径归一化为 `/`、`Regex.Escape` 后转换通配符、`Ordinal` 排序、`DetermineCategory` 使用归一化路径。
- `CodeGenConfig.Load` 缺失配置抛 `FileNotFoundException`（CLI 退出码非零），相对路径按配置文件所在目录解析。
- 新增 `--check`（与 `--preview` 互斥、零写入、检测缺失/内容漂移/孤儿并返回 1）与正常模式自动清理孤儿 `*.generated.cs`；刷新全部 `Generated/*.cs`。
- `tools/dev_check.py`（`small`/`standard`，构建后）与 `tests/Tools/run_tests.py`（`default` 档构建后）直接调用已构建 `Old8Lang.CodeGen.dll --check`；缺失 DLL 给出明确报错。新增 `CodeGenDriftTests` 5 个端到端用例与 `test_dev_workflow.py` 12 个纯 mock 单测。
- 新增 `--install-hooks`（写入 `git config core.hooksPath .githooks` 并补可执行位）与非 CI 未启用提示。

### 2.2 模块 B：`Old8Lang.Analyzers`
- 新增 `netstandard2.0` 分析器项目（`Microsoft.CodeAnalysis.CSharp` `VersionOverride="4.14.0"`、`Microsoft.CodeAnalysis.Analyzers` 3.11.0、`AnalyzerReleases.{Shipped,Unshipped}.md`），加入 `Old8Lang.slnx`（39 项目）与 `Directory.Build.targets` 统一挂载；`Old8Lang.Tests.Integration` 通过 `Old8LangAttachAnalyzers=false` + 常规项目引用避免重复挂载。
- `O8A001`：覆盖 `==`/`!=`、`string.Equals`（静态/实例）、`is` 常量模式（含 `or`/`not`）、`switch` 语句/表达式常量标签、常量集合 `Contains`；仅 `Old8Lang.Syntax` 且 `LangParser/Parsers/` 非生成源码；放行 `"_"`、`throw CreateSyntaxError` 参数内部、`if`/`switch` 仅抛 `CreateSyntaxError` 的诊断拒绝路径。存量 12 处字面量比较全部合规、零误报。
- `O8A002`：`OfficialModules.RegisterAll()`（无参）、`StandardLibraryRegistry.Register(...)`、`SetDefaultCatalog(...)` 全部由 Analyzer 拦截，仅 `Old8Lang.Hosting`/`Old8Lang.Modules.Official`/`Old8Lang.Runtime` 放行，测试项目无豁免。`StaticModeCompatibility` 新增可选 `StandardLibraryCatalog? standardLibraries = null` 参数，`StaticModeCompatibilityTests` 改用局部 `catalog`，不再修改进程默认目录。
- `O8A003`：裸空 `catch`、无 `when`/常量 `when (true)` 的通用 `Exception` 空 `catch` 一律报错；具体异常类型或有效 `when` 的空 `catch` 仅在花括号间无单行/多行注释时报错。
- 存量清理说明：方案基线列出的 12 处中，3 处“裸 `catch { }`”（`RoslynCollectibleUnloadTests.cs:75`、`VMExecutionPerformanceTests.cs:667`、`VMMemoryUsageTests.cs:455`）实际位于 `.old8` 源码的 C# 原始字符串字面量内，不是 C# `catch` 子句；`O8A003` 不检查字符串内容，这些 `.old8` 测试代码保持不变。其余 9 处真实 C# 空 `catch`（`FunctionParser.cs` 1、`StructuredConcurrencyRuntime.cs` 1、`TypeAliasRuntime.Validation.cs` 1、`AsyncSequenceRuntime.cs` 1、`InterpreterSubprocessRunner.cs` 2、`CrossFileRefactorHandler.cs` 2、`LoopbackEchoServer.cs` 1）均已补充忽略理由注释或收窄，修复后全仓 `O8A003` 违规为 0。190 处带 `when` 且有注释的合规代码零误报。

### 2.3 模块 C/D：文档门禁与文本收口
- `check_layout.py` 新增 `R-DOCS-02`（`Docs/*.md` 除 `README.md` 外须在 `Docs/README.md` 与 `AGENTS.md` 均有有效链接）、`R-DOCS-03`（CHANGELOG 章节禁围栏代码块；`## v1.0.0 (2026-11-28)` 之前章节只允许精确 `**语法**`/`**API**` 分组且每节至少一组，历史版本冻结）、`R-DOCS-04`（`AGENTS.md` ≤180 行、不含具体日期 `changes/YYYY-MM-DD-` 链接/进度）。
- `AGENTS.md` 257 行瘦身至 90 行；14 条硬规则全部保留并标注门禁 ID；`#ai-分级验证矩阵何时跑什么` 与 `#changelog-规则` 两个锚点保留；39 项目长表改为链接 `Docs/ARCHITECTURE.md §2`（已补齐 39 项目分层清单表）；`API_Mode_Comparison.md` 与 `FAQ.md` 已入索引；具体关键字词例收拢到 `DEVELOPMENT_WORKFLOW §4.2`。
- `.agents/skills/old8lang-dev/SKILL.md` 删除重复的分级矩阵、程序集大表与完整命令列表，改为引用 `AGENTS.md` 与 `references/assembly-map.md`（201 → 157 行）。
- 新增 `Docs/DEVELOPMENT_WORKFLOW.md §4.3 AI 治理与规则下沉原则` 与 `checklists.md` 收尾项；`Docs/CHANGELOG.md:857` 排版修正；`Docs/DEVELOPMENT_WORKFLOW.md §11` 的 Hooks 启用命令改为 `dev_check.py --install-hooks`。

## 3. `.editorconfig` 候选规则实测台账

测量方法：临时将候选规则置为 `warning`，`dotnet build Old8Lang.slnx -c Debug --no-incremental -p:TreatWarningsAsErrors=false` 统计违规数；升级为 `warning` 的规则在最终配置下由 `-warnaserror` 构建强制为 0。

### 第一批（正确性与安全）

| 规则 | 实测违规数 | 结论 | 说明 |
|------|-----------|------|------|
| `CA1816` | 51 | 保留 `suggestion` | 超过 30 处阈值 |
| `CA2219` | 2 | 修复后升 `warning` | `AssertionHelpers.CallCallableReentrant` 改为 finally 仅清理，校验与 `ExceptionDispatchInfo` 重抛移到 finally 之后 |
| `CA2201` | 69 | 保留 `suggestion` | 超过 30 处阈值，且改变抛出的公共异常类型影响行为 |
| `CA2208` | 4 | 修复后升 `warning` | `DictGetOrAddMethod`/`StringRepeatMethod`/`ListRemoveAtMethod` 通过辅助方法保留原 `ParamName` |
| `CA5350` | 2 | 保留 `suggestion` | 两处均为 WebSocket 握手规定的 SHA-1（RFC 6455），改算法会破坏协议行为，不可安全真修 |
| `CA1806` | 2 | 修复后升 `warning` | 测试 `TryParse` 结果显式判断，失败时仍保持原默认值 0 |

### 第二批（现代 C# 与性能/AI Slop 陷阱）

| 规则 | 实测违规数 | 结论 | 说明 |
|------|-----------|------|------|
| `CA1860` | 12 | 修复后升 `warning` | 可空/数组 `.Any()` → `Count != 0` / `Length == 0` / `Array.Exists` |
| `CA1861` | 28 | 修复后升 `warning` | 常量数组实参提取为 `static readonly` 字段（并统一命名、改用集合表达式） |
| `CA1865` | 17 | 修复后升 `warning` | 单字符 `StartsWith`/`EndsWith`/`IndexOf` 改用 `char` 重载 |
| `CA1866` | 36 | 保留 `suggestion` | 超过 30 处阈值 |
| `CA1868` | 0 | 直接升 `warning` | 无存量违规 |
| `CA1869` | 32 | 保留 `suggestion` | 超过 30 处阈值 |
| `CA1510` | 14 | 修复后升 `warning` | `ArgumentNullException.ThrowIfNull` |
| `CA1512` | 1 | 修复后升 `warning` | `ArgumentOutOfRangeException.ThrowIfNegativeOrZero` |
| `CA1513` | 2 | 修复后升 `warning` | `ObjectDisposedException.ThrowIf` |
| `IDE0028` | 328 | 保留 `suggestion` | 超过 30 处阈值 |
| `IDE0306` | 14 | 修复后升 `warning` | 集合表达式简化 `new List<T>(seq)` 等写法 |

> 未升级规则（`CA1816`、`CA2201`、`CA5350`、`CA1866`、`CA1869`、`IDE0028`）均未使用 `#pragma warning disable` 或 `[SuppressMessage]` 凑过编译。

## 4. Phase 2 结果摘要

- `ClassParser.cs` 按 `partial class` 拆为 3 个文件，纯方法搬移、不改逻辑与错误消息：
  - `Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs`：590 行（类/record/union 声明与校验）
  - `Old8Lang.Syntax/LangParser/Parsers/ClassParser.Types.cs`：545 行（继承/接口/类块/公用列表与类型注解辅助）
  - `Old8Lang.Syntax/LangParser/Parsers/ClassParser.Members.cs`：524 行（字段/属性/访问器/方法成员）
  - `tests/Catalog/legacy-large-files.json` 移除 `ClassParser.cs` 条目（136 → 135）。
- `legacy-contract-debt.json` 迁移 5 个 `directBackends` 文件至 `Contract.Ok`，并运行 `python3 tests/Tools/contract_rules.py --shrink`（25 → 20 个文件）：
  - `AsyncEagerStartTests.cs`（`SYN-ERR-004-CN3`/`CN4`）
  - `AsyncVoidAwaitTests.cs`（`SYN-ERR-004-CN5`/`CN6`）
  - `ListComprehensionEagerTests.cs`（`SYN-PAT-003-CN1`）
  - `ObjectDestructuringTests.cs`（`SYN-COL-006-CN1`/`CN2`）
  - `NarrowingCrossModeTests.cs`（`SYN-OP-011-CN4`）
- 第一次 `dev_check.py --tier full` 唯一失败项：`MathLibVectorAddTests` 5 个用例因重命名脚本把断言中的期望参数名 `"vectors"` 一并改成了 `"leftVector"`，实际参数名应为 `MathLib.VectorAdd(params object[] vectors)` 的 `"vectors"`；已恢复断言字符串并重命名静态字段，定向复测 8/8 通过。
- 第二次 `dev_check.py --tier full`（第 1 轮审核修复前）：**通过（退出码 0）**。七项目默认档（Release / `--gate pr`）共 13169 个测试全部通过（Parser 1517、Conformance 6409、Runtime 469、Backends 2262、Libraries 298、LanguageServer 1012、Integration 1202），0 失败、0 跳过、0 已知缺陷；CodeGen `--check` 在构建后通过；`Docs/examples` 全文本三模式运行通过 30、已标注不兼容 3、失败 0。
- 第 2 轮审核通过后的**最终全量验收**：`python3 tools/dev_check.py --tier full` 退出码 0，共 13180 个测试全部通过（Parser 1517、Conformance 6409、Runtime 469、Backends 2262、Libraries 298、LanguageServer 1012、Integration 1213），0 失败、0 跳过、0 已知缺陷；CodeGen `--check` 通过；`Docs/examples` 通过 30、已标注不兼容 3、失败 0。同期 `python3 tools/publish_playground.py`（Brotli 5.80 MB / 上限 6 MB）、`python3 -m unittest tests/Tools/test_dev_workflow.py`（12/12）、`python3 tests/Tools/run_tests.py --self-test`、`python3 tests/Tools/check_layout.py --self-test`（40 个注入用例）与 `check_layout.py` 均通过。

## 5. 失败项

- 首次全量门禁：`Old8Lang.Tests.Libraries.Standard.MathLibVectorAddTests` 5 个用例失败（详见 §4），已修复，非产品或门禁缺陷。
- 无其他已知失败；`O8A002` 零测试豁免，未使用 `#pragma`/`SuppressMessage` 绕过。

## 6. 结论

Phase 1（CodeGen 确定性、`--check` 门禁、三个编译期 Analyzer、静态风格规则、文档门禁与文本债收口）与 Phase 2（`ClassParser` 拆分、5 个契约债文件迁移）均已完成，第 2 轮独立代码审核通过，复审后最终 `dev_check.py --tier full` 通过（退出码 0，13180 个测试全绿，Docs/examples 30 通过 / 3 已标注不兼容 / 0 失败）。

## 7. 第 1 轮代码审核修复记录

| 问题 | 修复 | 回归证据 |
|------|------|----------|
| `O8A001` `AnalyzeContains` 漏报带比较器的 `Contains`，且未走 `IsExempt` 与 `"_"` 过滤 | `AnalyzeContains` 现识别实例/归约扩展方法（1/2 参，取 `member.Expression` 与 `arguments[0]`）及静态 `Enumerable`/`MemoryExtensions`（2/3 参，取 `arguments[0]`/`arguments[1]`）；集合元素改为 `HasNonDiscardStringConstant` 仅认非 `"_"` 常量；报告前检查 `IsExempt(invocation)` | 新增 5 个正例（含 `StringComparer.Ordinal` 实例/静态形式）与 4 个反例（throw-only `if` 豁免、仅 `"_"`、带比较器豁免） |
| `O8A001` `IsLangTokenValue` 未覆盖空条件访问 `?.Value` | 增加 `ConditionalAccessExpressionSyntax` + `MemberBindingExpressionSyntax` 分支，并抽取 `IsLangTokenType` | 新增 3 个正例（`PeekToken()?.Value` 比较/`if`/`is`）与 2 个反例（throw-only 豁免、`"_"` 豁免） |
| 批量重命名误改 `IdeContextAndToolResolutionTests.cs` 参数/局部变量 `expected` | 恢复方法 `AssertEnvironmentVariables` 参数与 `AssertEnvironmentVariables` 调用处局部变量为 `expected`，仅保留字段 `expectedArgs` 及其引用 | `IdeContextAndToolResolutionTests` 9/9 通过 |
| `AGENTS.md` 对 `R-DOCS-03` 表述与门禁口径不一致 | 改为「新版本节只允许 `**语法**` / `**API**` 分组标题且每节至少有一个合法分组」 | `check_layout.py` 与 `--self-test` 通过 |

修复后回归：
- `dotnet build Old8Lang.slnx -c Debug -warnaserror`：0 警告 0 错误
- `dotnet build Old8Lang.slnx -c Release -warnaserror`：0 警告 0 错误
- `dotnet Old8Lang.CodeGen/bin/Release/net10.0/Old8Lang.CodeGen.dll --check --config Old8Lang.CodeGen/visitor-codegen.json`：退出码 0（55 个文件一致）
- `Architecture` 测试集：163/163 通过；`IdeContextAndToolResolutionTests`：9/9 通过
- `python3 tests/Tools/check_layout.py` 与 `--self-test`：通过（40 个注入用例）
- 第 2 轮独立复审：通过；复审后未再修改业务代码，最终全量验收结果见 §1 第 9 行与 §4。
