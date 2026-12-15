# 桌面 IDE 的 Visual Studio 快捷键预设（提案）

以 [Visual Studio 2022 Windows General 默认键位](https://learn.microsoft.com/en-us/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio?view=vs-2022) 为参照。适用于 Old8Lang 桌面 IDE，不改 VS Code 扩展、语言、CLI 或调试协议。

用户在「设置 → 导航 → 快捷键」选择「Visual Studio」后，能用熟悉的组合键打开文件、构建、运行、调试和整理代码。切换立即生效，重启保留，可切回「Old8Lang」。首版保留现有默认预设，切换前列出将改变用途的键。

验收要求

- 按 [键位表](design.md) 验收。单次按键只执行一次，禁用命令给出原因，输入框和输入法不丢字。
- 设置、命令面板、菜单、工具提示与实际按键一致。可按动作名或按键查找，未绑定命令仍可通过面板执行。
- 覆盖 Windows、Linux 和 macOS。系统保留键提供菜单入口。第一阶段不提供自由改键、导入 .vssettings 或缺少后端支持的调试功能。

[实施顺序](plan.md) · [任务](task.md) · [验证](test.md)
