# 测试记录：补全弹窗 Enter 直接接受高亮项

日期：2026-12-19

## 变更点

- `CompletionAcceptancePolicy.ShouldAcceptEnter(int candidateCount)`：候选列表非空返回 true（不再依赖显式方向键选择标记）。
- `CompletionAcceptancePolicy.ShouldSelectFirstItem(bool hasSelection)`：当前无高亮项时，Enter/Tab 先选中 `CurrentList[0]` 再 `RequestInsertion`。
- `MainWindow.OnCompletionWindowKeyDown` 移除 `_completionHasExplicitSelection` 字段及其所有读写；仅当候选列表为空时 Enter 关闭补全并 `PerformTextInput("\n")`。
- 文档 `Docs/DEVELOPER_TOOLS.md` 补全键盘行为同步更新；`Docs/CHANGELOG.md` 新增 2026-12-19 条目。

## 实测

| 项目 | 命令 / 用例 | 结果 |
|---|---|---|
| 策略单元测试 | `IdeCompletionResponseTests.CompletionAcceptancePolicyAcceptsHighlightedOrFirstItemWithEnter` | 通过 |
| 专项集成（Debug/Release） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c <Debug\|Release> --no-build --no-restore --filter "FullyQualifiedName~IdeShortcut\|FullyQualifiedName~IdeCommandAndSearch\|FullyQualifiedName~IdeProjectCreation\|FullyQualifiedName~IdeCompletionResponseTests\|FullyQualifiedName~IdeCompletionAcceptanceTests"` | 74 通过 / 0 失败 / 0 跳过（两种配置） |
| IDE 集成（Release） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Ide"` | 300 通过 / 0 失败 / 0 跳过 |
| 真实桌面（Release，EnvironmentRequired） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --no-restore --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~IdeRealDesktopTests.MacOS_CompletionRecoveryAutoCloseSignatureAndSnippetFlow"` | 1 通过 / 0 失败（34 s）：未先按方向键，直接 Enter 接受默认高亮首项 `userAge`（剪贴板结果 `...PrintLine(userAge`，不再插入换行）；测试后恢复本机 WeType 输入源 |
| 默认门禁（Release） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | run `20261219T152323Z-2907ca02`：总 7495，通过 7493，跳过 2，失败 0，`failures`/`infrastructureErrors` 为空 |
| 构建与格式 | `dotnet build Old8Lang.slnx -c Release --no-restore`；`git diff --check` | 0 错误（仅 1 条既有 xUnit2013 警告）；格式检查通过 |

## 说明

- 真实桌面回归前本机输入源为 WeType 拼音，`typeascii us` 原始键码被输入法吞掉导致既有前置断言失败；切换系统输入源到 ABC 后通过并已恢复 WeType。该环境因素与代码行为无关。
- 窗口实际高亮状态由 AvaloniaEdit `CompletionList.SelectedItem` 维护；代码只在 `SelectedItem` 为空时回退首项，方向键高亮切换后的 Enter 会接受移动后的项。
