# 测试计划与实测记录：统一键位预设为 VS Code / VS

日期：2026-12-19

**范围**：快捷键预设模型/JSON 迁移、两套三平台绑定表与序列、设置页/命令面板/菜单提示、预设差异与按按键反查；不涉及语言语法、运行时 API 与执行后端。

## 1. 测试入口

| 层级 | 命令 / 文件 | 验证内容 |
|---|---|---|
| 构建（Debug） | `dotnet build tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Debug --no-restore` | IDE Core、桌面 IDE（含 XAML/代码）、Integration 测试编译通过 |
| 构建（Release） | `dotnet build Old8Lang.slnx -c Release --no-restore` | 全解决方案发布配置编译通过 |
| 专项集成（Debug/Release） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c <Debug|Release> --no-build --no-restore --filter "FullyQualifiedName~IdeShortcut\|FullyQualifiedName~IdeCommandAndSearch\|FullyQualifiedName~IdeProjectCreation\|FullyQualifiedName~IdeCompletionResponseTests\|FullyQualifiedName~IdeCompletionAcceptanceTests"` | 键位预设、分发、连续按键、设置持久化/迁移、命令面板、设置页速查、预设差异、补全接受策略 |
| IDE 集成（Release） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Ide"` | 桌面 IDE 集成层全部 `Ide*` 用例（含既有编辑器/交互/快捷键编辑支持） |
| 真实桌面（Release，EnvironmentRequired） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --no-restore --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~IdeRealDesktopTests.MacOS_CompletionRecoveryAutoCloseSignatureAndSnippetFlow"` | 真实 macOS 窗口补全交互回归（本任务同时改了 VS Code 预设在 macOS 的快捷键推导路径与 Enter 补全接受） |
| 默认门禁（Release） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | Parser / Conformance / Runtime / Backends / Libraries / LanguageServer / Integration 全量 |
| 工作区检查 | `git diff --check` | 无尾随空白/冲突标记 |

## 2. 专项测试覆盖点

- **两套键位全矩阵**：`VSCodePreset_UsesOfficialDefaultKeymapOnAllPlatforms`、`VSPreset_UsesOfficialVisualStudioKeymapOnAllPlatforms` 对 Windows/Linux/macOS × VS Code/VS 逐条断言主提示与分发，并断言 `ShortcutBindingTable.Validate()` 无重复绑定/序列前缀冲突。
- **平台差异**：VS Code 的 macOS `Cmd` 与 Win/Linux `Ctrl`、物理 `Ctrl+Space/Ctrl+G/Ctrl+-/Ctrl+Shift+-`、格式化/显示输出/替换/关闭标签/全部保存的平台矩阵；VS 三平台均为物理 `Ctrl`，无 macOS `Cmd` 别名。
- **VS 官方重命名**：将 Visual Studio 2022 `Refactor.Rename` 从旧 `F2` 修正为 `Ctrl+R, Ctrl+R`，并新增 `Ctrl+R` 命令面板反查与提示断言；VS Code 保持 `F2`。
- **`Ctrl+K` / `Ctrl+\` 序列**：VS 注释/取消注释/格式化、显示问题 `Ctrl+\, Ctrl+E`、VS Code 打开文件夹与注释/取消注释、Windows/Linux `Ctrl+K, S` 第二键无修饰；等待 IME/失焦/切换预设/超时清空与错误第二键单键重分发。
- **文件保存语义**：两套预设下 `Ctrl+Shift+S` 不会降级为保存当前文档；VS 预设下固定全部保存（无脏文档时给出禁用原因），另存为未绑定；VS Code 另存为 `Cmd/Ctrl+Shift+S`，全部保存 macOS `Cmd+Alt+S`/Win-Linux `Ctrl+K, S`。
- **迁移与默认值**：`NavigationSettings` / `IdeSettings` 默认 VS Code；未知/越界枚举与空值回退 VS Code；`settings.json` 写入 `"vscode"`/`"vs"`；读取 `"old8Lang"`/`"old8"`/`"default"`/`"legacy"` → VS Code、`"visualStudio"`/`"Visual Studio 2022"`/`"vs2022"` → VS、未知字符串与越界数字 → VS Code 且不标记损坏。
- **UI/命令层一致性**：命令注册表主提示全量等于绑定表；`MainViewModel` 默认 VS Code 并切换后刷新提示/工具栏/菜单并持久化；设置页预设选项为 `VS Code（默认）` / `VS`，切换前列出差异（改变用途/新增/移除），取消保持原预设，应用后写盘并刷新速查表；未绑定命令仍列出并可按动作名执行；按按键（`Ctrl+K`、`Ctrl+R`、`Ctrl+T`、`Ctrl+P`、`F2`、`F5`）反查正确。
- **差异展示**：VS Code ↔ VS 双向差异包含 `Ctrl+Shift+S`（VS Code 另存为 → VS 全部保存）、`Ctrl+Shift+O`、`Ctrl+T/ Ctrl+P`、`Ctrl+K Ctrl+D`、`Ctrl+\, Ctrl+E`、`Ctrl+0`、macOS `Cmd+Shift+S` 移除等；共同键 `F5`/`Ctrl+F5`/`Ctrl+.` 不进入差异；每项带非空摘要与标签。

## 3. 实测结果

| 项目 | 结果 |
|---|---|
| Debug Integration 构建 | 成功，0 警告，0 错误 |
| Release 全解决方案构建 | 成功，0 错误；仅 1 条既有 `DocumentFormattingHandlerTests.cs` xUnit2013 警告 |
| 专项筛选测试（Debug） | 74 通过 / 0 失败 / 0 跳过 |
| 专项筛选测试（Release） | 74 通过 / 0 失败 / 0 跳过 |
| `FullyQualifiedName~Ide`（Release） | 300 通过 / 0 失败 / 0 跳过 |
| 真实桌面 `MacOS_CompletionRecoveryAutoCloseSignatureAndSnippetFlow`（Release，EnvironmentRequired） | 1 通过 / 0 失败（34 s；系统输入源为 ABC 时 `typeascii` 生效，测试后恢复原 WeType 拼音输入源） |
| 默认门禁（Release，`--gate pr`） | run `20261219T152323Z-2907ca02`：**总 7495，通过 7493，跳过 2，失败 0**；Parser 1370/1370、Conformance 1279/1279、Runtime 409/409、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 920/920、Integration 554/554；`failures`/`knownFailures`/`infrastructureErrors` 为空 |
| `git diff --check` | 通过 |

> 与上一次默认门禁（Integration 555）相比少 1 个用例：已删除仅断言旧 A/B/C 阶段命令存在性的 `StageC_WorkflowKeys_OnlyBoundInVisualStudioPreset`，其覆盖已由完整的 `VSPreset_UsesOfficialVisualStudioKeymapOnAllPlatforms` 断言取代，没有遗留未验证功能。

## 4. 未覆盖与说明

- Windows/Linux 的实机桌面、窗口/输入法按键未在本机（macOS）执行；这些平台由全矩阵纯逻辑分发/提示测试覆盖，实机仍需按平台复核。
- 真实桌面测试首次运行因本机当前输入源为 WeType 拼音，`typeascii` 注入的原始键码未落入编辑器（`STATUS=Ln 3, Col 15`，与本次改动无关）；切换到 ABC 后同测试通过并恢复输入源为 WeType。
- VS 预设 `Ctrl+,` 作为 IDE 设置扩展键位，与 Visual Studio 官方 Go to All 备选键位重叠；已在 `research.md`、绑定表注释与本记录中明确标注，主统一搜索键位使用 `Ctrl+T`。
