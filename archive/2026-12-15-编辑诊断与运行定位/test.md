# 验证

已对 tests/TestFiles/Conformance/errors/syntax_error.old8 执行 Release CLI 的 -s、-f、-il、-vm，四种输出均含 SYNTAX_ERROR 和绝对路径 (4:16)，VM 额外带前缀。

## 最终验证

- `dotnet build Old8Lang.slnx -c Release --no-restore -v:q` 通过，0 警告、0 错误。开发中首次集成编译遇到同名局部变量 CS0136，改名后通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --settings tests/RunSettings/default.runsettings` 通过 608/608。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter 'FullyQualifiedName~IdeExecutionSessionTests|FullyQualifiedName~EditorHoverHelperTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeToolingIntegrationTests'` 通过 41/41。含真实 LSP 未保存编辑、大小写更正、清除诊断，以及桌面 Runner 四种调用。
- `cd vscode-old8lang && npm run compile && npm test` 通过。覆盖 Windows 与 Unix 路径、实时语法错误范围及修正后清空。
- 分别以 OLD8_EDITOR_DIAGNOSTICS=1 和 0 启动 Release CLI。语法检查定位至 (4:16)，解释、IL、VM 运行 tests/TestFiles/Backends/Compiler/37_error_undefined_variable.old8 均定位至 (8:11)。关闭时均无编辑器标记，IL 原有错误日志仍在。
- Avalonia.Headless 12.2.1 + Skia 使用实际 AvaloniaEdit 控件与本次 EditorOverlayRenderer，手动注入单词、行尾两条诊断并清空，对比帧截图。示例用来演示绘制，文本本身未改动。

![单词与行尾错误](error.png)
![清空诊断后](clear.png)

未做原生桌面鼠标点击与已安装 VSIX 的任务面板交互验收，未跑七项目全量。
