# Visual Studio 预设设计

**建议先交付 A 阶段。** 按 Ctrl+Shift+B 构建当前目标，Ctrl+F5 直接运行。调试时 F9 设置断点，F5 启动或继续，Shift+F5 结束调试。每个动作都复用现有命令的目标选择与可用条件。

## 键位表

以 [微软 General 表](https://learn.microsoft.com/en-us/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio?view=vs-2022) 为基准。逗号后带空格表示松开第一组再按第二组。表中 Ctrl 是物理 Control，macOS 另保留原生 Cmd 操作。A 为现有能力接入，B 为连续按键与编辑增强，C 为新增工作流。各阶段只展示已实现的绑定。

| 阶段 | 按键 | 行为与范围 |
|---|---|---|
| A | Ctrl+Shift+N / Ctrl+O | 新建项目 / 打开文件 |
| A | Ctrl+S / Ctrl+F4 | 保存 / 关闭活动文档，沿用未保存确认 |
| A | Ctrl+T / Ctrl+Shift+F | 统一搜索文件与符号 / 打开项目搜索 |
| A | F12 / Shift+F12 | 编辑器中转到定义 / 查找引用 |
| A | Ctrl+Shift+B | 构建当前目标，沿用 Old8Lang 的构建范围 |
| A | Ctrl+F5 | 运行当前目标，不启动调试 |
| A | F5 / Shift+F5 | 启动或继续 / 停止调试 |
| A | F9 | 在可设断点的源码行切换断点 |
| A | F10 / F11 / Shift+F11 | 暂停时单步跳过 / 步入 / 步出 |
| A | Ctrl+Alt+O | 显示现有输出或构建面板 |
| B | Ctrl+K, Ctrl+C / Ctrl+K, Ctrl+U | 注释 / 取消注释选中行，无选区作用于当前行 |
| B | Ctrl+K, Ctrl+D | 格式化当前文档，沿用格式化服务可用条件 |
| B | Ctrl+&#92;, Ctrl+E | 显示问题面板 |
| C | Ctrl+Shift+S | 全部保存 |
| C | Ctrl+F / Ctrl+H / Ctrl+G | 当前文档查找 / 替换 / 转到行，先核对编辑器原生能力 |
| C | F8 / Shift+F8 | 按问题面板顺序定位下一条 / 上一条可定位诊断 |

## 冲突与平台决策

- **保存**。现有 file.saveAs 在 Windows/Linux 使用 Ctrl+Shift+S。VS 预设从 A 起保留此键给全部保存，C 前提示尚不可用，不回退成保存当前文档。另存为仍可从命令面板调用。C 按标签顺序保存已修改文档，复用外部变更确认，取消时停止，列出失败与未处理项，绝不强制覆盖。
- **搜索**。VS 的 Ctrl+, 和 Ctrl+T 都能导航。选 Ctrl+T，保留 Ctrl+, 打开设置。双 Shift、Ctrl+Shift+P、Ctrl+1 至 4、Alt+Enter、Ctrl+Space 和 Ctrl+/ 继续作为 Old8Lang 快捷键。保留 Ctrl+. 停止普通运行，与停止调试分开。
- **macOS**。Cmd+S、Cmd+Shift+S、Cmd+W、Cmd+,、Cmd+R、Cmd+B 等维持原用途，Ctrl+Shift+S 和 Cmd+Shift+S 可并存。VS 的 Ctrl 组合不批量替换为 Cmd。系统截获功能键时提示尝试 Fn 或菜单，输入法占用 Ctrl+Space 时不强抢。Linux 同样实测桌面环境占用。
- **调试**。F5 仅在暂停时继续，空闲时启动，运行中的调试会话不重启。Shift+F5 在无调试会话时不执行。IL 下沿用命令注册表的调试限制并提示 Ctrl+F5。Alt+F12 等未绑定组合不能触发 F12。

## 实现路径

当前 Old8Lang.Ide.Core/Ui/IdeCommandRegistry.cs 已提供命令 ID、可用性和 ExecuteAsync。描述符的快捷键字符串只负责提示。apps/Old8Lang.Ide/Views/MainWindow.axaml.cs 的窗口和编辑器分别处理按键，编辑器仅按 Key.F5 判断，保存也未排除 Shift。MainWindow.axaml 原生菜单另有 Gesture，TitleToolbarView.axaml 写死 Cmd 提示。继续追加条件会让多个入口产生不同结果。

1. **统一绑定表**。在 Old8Lang.Ide.Core/Ui 维护预设、平台、作用域、按键序列和命令 ID。用结构化键码与修饰键集合表示每一步，避免按逗号拆分 Ctrl+,。同一有效作用域拒绝重复绑定及单键与序列前缀冲突。F5 用一条规则按状态选择 debug.start 或 debug.continue。复用注册表做最终可用性检查，补齐输出面板、补全和侧栏等缺少的命令入口。
2. **统一分发**。桌面窗口把 Avalonia 事件转换为按键及焦点上下文。忽略已处理事件、输入法组合、死键和重复启动请求。弹窗、补全及局部输入控件优先，搜索框、终端输入、表单不执行源码操作。再匹配编辑器、工作区全局命令。精确比较全部修饰键。命中即同步标记已处理，再异步执行，禁用时显示原因且不降级。未命中交回控件。原生菜单接管的组合从窗口分发排除，菜单也走同一命令入口。
3. **连续按键**。只在有效作用域进入等待，状态栏显示「已按 Ctrl+K，C 注释 / U 取消注释 / D 格式化（需按住 Ctrl）」。默认 2 秒超时。Esc 取消，失焦、换文档、弹窗、输入法开始或切换预设时清空。错误第二键提示并按普通单键重新分发一次，普通字符交回控件，不回放前缀。
4. **编辑语义**。现有 ToggleLineComment 只切换当前行。新增两个独立操作，在缩进后添加一层 // 或移除一层已有 //，跳过空白行，选区末端位于下一行首列时排除该行。保持选区方向，整次操作一次撤销，只读时禁用。
5. **设置与展示**。在用户级 IdeSettings.Navigation 保存预设，Normalize 对缺失或未知值回退 Old8Lang。切换后刷新 SettingsViewModel、UnifiedSearchEngine、原生菜单和工具栏，移除手工补录与固定提示。设置页支持按键反查并显示作用域、平台别名与禁用原因。后续允许自定义时只存相对预设的差异。
