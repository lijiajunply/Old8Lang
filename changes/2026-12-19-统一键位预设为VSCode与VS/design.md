# 设计：VS Code / VS 双预设与统一键位配置

日期：2026-12-19

## 目标

在不改语言语法/运行时 API 与命令可用性规则的前提下，把前版 `Old8Lang` / `Visual Studio 2022` 两套预设替换为可核对的 VS Code（默认）与 VS（Visual Studio 2022 General）两套预设，保持绑定表为提示、分发、菜单、命令面板、设置页与差异展示的唯一事实来源，并兼容旧设置文件。

## 方案

### 1. 模型与迁移

- `ShortcutPreset` 改为 `VSCode = 0`、`VS = 1`；`ShortcutPresetJsonConverter` 写出 `"vscode"` / `"vs"`，读取时大小写无关地接受新名称与常见写法，并将旧值迁移：
  - `"old8Lang"` / `"old8"` / `"default"` / `"legacy"` → `VSCode`；
  - `"visualStudio"` / `"vs2022"` / `"Visual Studio 2022"` → `VS`；
  - 缺失、未知字符串、非整数值、越界整数 → `VSCode`（不让整份设置被判为损坏）。
- `NavigationSettings.ShortcutPreset` 默认 `VSCode`，`Normalize()` 把未定义枚举夹回 `VSCode`；`IdeSettings.CreateDefault()`、`IdeCommandContext`、`MainViewModel`、`SettingsViewModel` 默认值同步。
- 设置页预设选项文案改为 `VS Code（默认）` / `VS`；搜索索引与说明同步，切换前差异清单保持原有交互。

### 2. 统一绑定表

`ShortcutBindingTable` 保持既有模型（`Preset × Platform × Scope × Gesture 序列`），重写两套绑定构造方法：

- **`AddVSCodeBindings`**：按调研的 VS Code 官方默认键位构造。Windows/Linux 使用物理 Control，macOS 使用 Meta（界面 `Cmd`）；官方明确保留物理 Control 或存在平台差异的命令按平台单独登记（`Ctrl+Space`、`Ctrl+G`、macOS `Ctrl+-`/`Ctrl+Shift+-`、macOS `Cmd+Ctrl+Shift+方向键`、Linux 格式化/显示输出/关闭标签、macOS 替换/全部保存、Windows `Ctrl+F4`、Linux `Ctrl+W` 等）。
- **`AddVisualStudioBindings`**：按 Visual Studio 2022 General 构造，三平台全部物理 Control；`EditRename` 使用 `Ctrl+R, Ctrl+R`（官方 `Refactor.Rename`），`ViewShowProblems` 使用 `Ctrl+\, Ctrl+E` 序列，`FileSaveAs`、`RunStop`、`DebugPause` 不绑定。
- **IDE 扩展**：只为官方无等价命令的 IDE 必需能力保留扩展键位（命令面板、右侧检查器、导航面板组、VS 设置、新建项目向导等），代码注释明确标记“IDE 扩展/扩展映射”，不冒充官方默认。
- **冲突控制**：`Validate()` 统计两套预设 × 三平台所有重复绑定与单键/序列前缀冲突；移除旧 `HintFallbacks`，`GetHint()` 未绑定即返回 `null`，由命令面板/菜单路由兜底。
- **展示与查找**：`GetPlatformAliasText` / `DiffPresets` 保持“当前平台主键 + 其他平台别名 + 改变用途/新增/移除差异”语义；新增 `EditRename` 序列短标签“重命名”，状态栏连续按键提示可用。

### 3. 调用方与 UI

- `IdeCommandRegistry.GetShortcutHint(commandId, preset, platform)` 与基于上下文的查询继续委托绑定表；命令面板、设置页速查表、工具栏提示、菜单与悬停按钮全部从该查询派生（修复 `MainWindow.axaml.cs` “查看修复操作”按钮原先硬编码快捷键，改为动态绑定提示）。
- `MainViewModel`、`SettingsViewModel` 的默认预设及文案改为 VS Code / VS；`SettingsSearchIndex` 的预设条目说明与关键词兼容 `VS Code`/`VS` 搜索。
- 旧 `IdeCommandDescriptor` 上的 `MacShortcut`/`DefaultShortcut` 元数据保留作为既有记录字段（兼容外部构造与测试），运行期提示不再读取它们；所有用户可见提示走绑定表。

### 4. 测试与文档

- 更新 `IdeShortcutBindingTests`、`IdeShortcutViewModelTests` 中对旧预设的断言，新增两套预设的全矩阵映射测试、平台差异测试、`Ctrl+K`/`Ctrl+R`/`Ctrl+\` 序列与 `/` 输入法/焦点测试、旧 JSON 值迁移测试、命令面板按新键查找测试与预设差异测试。
- 更新 `Docs/DEVELOPER_TOOLS.md` 快捷键章节、诊断/上下文动作说明；在 `changes/2026-12-19-统一键位预设为VSCode与VS/research.md` 记录调研来源与逐项映射，`test.md` 记录实测结果。

## 备选方案与否决理由

| 备选 | 否决理由 |
|---|---|
| 只改名称，保留旧 `Old8Lang` 键位 | 用户明确要求 VS Code / VS 两套标准键位与调研结论；保留旧键位会与官方默认冲突 |
| VS 预设按 macOS 自动把 Ctrl 换成 Cmd（保留旧别名） | Visual Studio 2022 General 在 macOS 上同样使用物理 Ctrl；保留 Cmd 别名会误导且与官方默认不一致，已按测试固定为无别名 |
| 继续保留 `Alt+Enter` 上下文动作与 `Ctrl+R` 运行 | 与两套官方默认均不一致（VS Code Quick Fix / VS Show Smart Tag 为 `Cmd/Ctrl+.`，无调试运行为 `Ctrl+F5`）；旧键位不再绑定，命令仍可从菜单/命令面板执行 |
| 在 VS 预设把 `Ctrl+Shift+S` 设为另存为而非全部保存 | Visual Studio 2022 General 的 `Ctrl+Shift+S` 是 Save all；全部保存需固定，另存为在 VS 预设不绑定 |
| 保留旧预设作为第三套选项 | 需求限定恰好两套预设（VS Code 默认、VS）；旧值通过 JSON 迁移解决 |

## 影响范围

- `Old8Lang.Ide.Core/Ui/ShortcutModels.cs`、`ShortcutBindingTable.cs`、`IdeSettings.cs`、`IdeCommandRegistry.cs`、`SettingsSearchIndex.cs`。
- `apps/Old8Lang.Ide/ViewModels/MainViewModel.cs`、`SettingsViewModel.cs`、`Views/MainWindow.axaml.cs`。
- 集成测试 `IdeShortcutBindingTests.cs`、`IdeShortcutViewModelTests.cs`；文档 `Docs/DEVELOPER_TOOLS.md`。
- 不涉及 Runtime 语法/执行后端，不新增程序集引用；macOS 原生菜单仍按既有方式从绑定表派生，不改其架构。

## 风险与缓解

- **平台差异漏测**：测试对两套预设 × Windows/Linux/macOS 全矩阵逐命令断言提示与分发结果，并验证 `Validate()` 为空。
- **旧设置文件损坏**：转换器对每个旧值/未知值/越界值都有显式测试，且 `IdeSettingsStore.Load` 仅对无法解析的 JSON 报损坏。
- **连续按键前缀冲突**：新增 `Ctrl+R, Ctrl+R` 与 `Ctrl+\, Ctrl+E` 等序列，`Validate()` 与完整序列测试保证没有单键抢占前缀、错误第二键不执行旧命令；`Ctrl+K` 事件清空逻辑覆盖 IME/失焦/切换预设/超时。
- **UI 残留旧文案**：静态检索旧预设名与旧键位，并更新文档、测试标题/注释与设置页选项。
