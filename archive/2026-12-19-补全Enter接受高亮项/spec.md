# 补全弹窗 Enter 直接接受高亮项

日期：2026-12-19

## 需求

- 桌面 IDE 补全弹窗出现后，直接按 **Enter** 即接受当前高亮候选（默认首项）；用方向键/翻页键移动后 Enter 接受移动后的高亮项。
- Tab 保持原有接受当前候选项行为；无候选时 Enter 仍关闭补全并按常规换行。
- 取代 `changes/2026-12-18-IDE编辑器开发体验优化/` 中“必须用方向键明确选择后 Enter 才接受、否则只换行”的旧交互规则。

## 范围

- `Old8Lang.Ide.Core/Ui/CompletionCandidatePolicy.cs`：`CompletionAcceptancePolicy` 改为候选列表非空即接受 Enter，提供“无高亮项时回退首项”的判定。
- `apps/Old8Lang.Ide/Views/MainWindow.axaml.cs`：移除 `_completionHasExplicitSelection` 追踪；补全窗口 Enter 在候选列表非空时先回退到首项（若尚无 SelectedItem）再 `RequestInsertion`，列表为空才关闭并换行；Tab 同样在无高亮项时接受首项。
- 更新集成测试 `IdeCompletionResponseTests`、真实桌面测试 `IdeRealDesktopTests` 与 `Docs/DEVELOPER_TOOLS.md`、`Docs/CHANGELOG.md`。
- 不修改语言服务器补全协议、补全排序/过滤/片段占位或文本输入逻辑。
