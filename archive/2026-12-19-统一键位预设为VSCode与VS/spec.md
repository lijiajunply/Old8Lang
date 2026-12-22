# IDE 统一键位配置并预设 VS Code / VS 两种键位

日期：2026-12-19

## 需求

- 统一桌面 IDE 的快捷键配置，保留单一绑定表作为命令提示、快捷键分发、菜单、命令面板、设置页与预设差异展示的唯一来源。
- 将前版的 `Old8Lang（默认）` / `Visual Studio 2022` 两套预设替换为两套标准键位：
  - **VS Code**（默认）：按 VS Code 官方默认键位，区分 macOS 与 Windows/Linux。
  - **VS**：按 Visual Studio 2022 General 默认键位（物理 Ctrl）。
- 调研并总结两种键位的具体内容（来源与映射记录见 `research.md` / `design.md`）。
- 兼容旧 `settings.json` / 旧会话中的 `"old8Lang"`、`"visualStudio"` 字符串：前者迁移为 VS Code，后者迁移为 VS；缺失/未知值安全回退 VS Code。
- 更新设置页预设名称/切换差异、命令面板查找、内联提示、菜单快捷键、文档与测试。

## 范围与约束

- 不新增语言语法/运行时 API；不修改 `IdeCommandRegistry` 的服务可用性规则。
- 保留既有 IDE 特有扩展能力（如补全 Enter 策略、双 Shift 搜索、IL 临时调试选择器）；双 Shift 继续作为统一搜索的独立可选开关与别名说明。
- 对 VS Code / VS 官方未定义但 IDE 必需的命令（如命令面板、右侧检查器、导航面板切换），保留清晰标注的 IDE 扩展键位，不与官方默认冲突。
- 快捷键分发器焦点策略、连续按键机制与设置持久化格式保持兼容。
