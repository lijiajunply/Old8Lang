# 键位预设调研：VS Code 与 Visual Studio 2022

日期：2026-12-19

## 来源

- VS Code：Default keyboard shortcuts reference，<https://code.visualstudio.com/docs/reference/default-keybindings>（2026-12-15 更新页面，2026-12-19 读取；含 macOS、Windows/Linux 与 Linux 独立列）。
- Visual Studio：Default keyboard shortcuts in Visual Studio（General profile，`?view=vs-2022`），<https://learn.microsoft.com/en-us/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio?view=vs-2022>（2026-12-19 读取；按命令 ID 抽取）。

## 一、VS Code 官方默认键位与 IDE 命令映射

VS Code 默认键位以 `Cmd`（macOS）与 `Ctrl`（Windows/Linux）为主；官方在 macOS 上对部分命令明确保留物理 `Control`，Linux 对格式化/显示输出/关闭标签有独立组合。

| 官方命令（命令 ID） | 官方默认键位（macOS / Windows / Linux） | IDE 命令 | 采用值 / 说明 |
|---|---|---|---|
| New Window（`workbench.action.newWindow`） | `Shift+Cmd+N` / `Ctrl+Shift+N` / `Ctrl+Shift+N` | `file.newProject` 新建项目向导 | VS Code 无项目向导，扩展映射 |
| Open File...（`workbench.action.files.openFile`） | `Cmd+O` / `Ctrl+O` / `Ctrl+O` | `file.open` | 一致 |
| Open Folder | `Cmd+K Cmd+O` / `Ctrl+K Ctrl+O` / `Ctrl+K Ctrl+O` | `file.openFolder` | 连续按键 |
| Save / Save As（`workbench.action.files.saveAs`） | `Cmd+S` / `Ctrl+S`；`Shift+Cmd+S` / `Ctrl+Shift+S` | `file.save` / `file.saveAs` | 一致 |
| Save All（`saveAll`） | `Option+Cmd+S` / `Ctrl+K S`（第二键无修饰） / `Ctrl+K S` | `file.saveAll` | 页面 Linux 列未单独渲染，Linux 按默认 `Ctrl+K S` 登记 |
| Close Editor / Close 适用项（`closeActiveEditor`） | `Cmd+W` / `Ctrl+F4` / `Ctrl+W` | `file.closeTab` | 逐平台保持官方差异 |
| Open Settings（`workbench.action.openSettings`） | `Cmd+,` / `Ctrl+,` / `Ctrl+,` | `app.openSettings` | 一致 |
| Go to File..., Quick Open（`workbench.action.quickOpen`） | `Cmd+P` / `Ctrl+P` / `Ctrl+P` | `search.everywhere` 统一搜索 | 以 Quick Open 为统一搜索入口，双 Shift 为 IDE 扩展别名 |
| Show All Commands（`workbench.action.showCommands`） | `Shift+Cmd+P` / `Ctrl+Shift+P` / `Ctrl+Shift+P` | `search.commands` 命令面板 | 一致 |
| Show Search / Search in Files（`workbench.view.search`） | `Shift+Cmd+F` / `Ctrl+Shift+F` / `Ctrl+Shift+F` | `search.inProject` | 左栏项目文本搜索 |
| Show Problems（`workbench.actions.view.problems`） | `Shift+Cmd+M` / `Ctrl+Shift+M` / `Ctrl+Shift+M` | `view.showProblems` | 一致 |
| Show Output（`workbench.action.output.toggleOutput`） | `Shift+Cmd+U` / `Ctrl+Shift+U` / `Ctrl+K Ctrl+H` | `view.showOutput` | Linux 使用连续按键 |
| Toggle Sidebar Visibility | `Cmd+B` / `Ctrl+B` / `Ctrl+B` | `view.toggleLeftSidebar` | 一致 |
| Show Explorer / Show Run | `Shift+Cmd+E`、`Shift+Cmd+D` / `Ctrl+Shift+E`、`Ctrl+Shift+D` | `view.toggleNavFiles` / `view.toggleNavDebug` | 一致 |
| Go to Symbol...（`workbench.action.gotoSymbol`） | `Shift+Cmd+O` / `Ctrl+Shift+O` / `Ctrl+Shift+O` | `view.toggleNavOutline` | 用作大纲导航的 IDE 扩展映射 |
| Toggle Panel（VS Code 默认） | `Cmd+J` / `Ctrl+J` / `Ctrl+J` | `view.toggleBottomArea` | IDE 底部面板 |
| —（无官方命令） | — | `view.toggleRightInspector` | IDE 扩展：`Cmd+Alt+0` / `Ctrl+Alt+0` |
| Quick Fix（`editor.action.quickFix`） | `Cmd+.` / `Ctrl+.` / `Ctrl+.` | `edit.contextActions` | 替代旧 `Option/Alt+Enter` |
| Trigger Suggest（`editor.action.triggerSuggest`） | `Ctrl+Space`（三平台物理 Control） | `edit.complete` | 编辑器作用域 |
| Format Document（`editor.action.formatDocument`） | `Shift+Option+F` / `Shift+Alt+F` / `Ctrl+Shift+I` | `edit.format` | 界面显示 `Alt+Shift+F` |
| Toggle Line Comment | `Cmd+/` / `Ctrl+/` / `Ctrl+/` | `edit.toggleComment` | 一致 |
| Add Line Comment / Remove Line Comment | `Cmd+K Cmd+C`、`Cmd+K Cmd+U` / `Ctrl+K Ctrl+C`、`Ctrl+K Ctrl+U` | `edit.commentLines` / `edit.uncommentLines` | 连续按键 |
| Find（`actions.find`） | `Cmd+F` / `Ctrl+F` / `Ctrl+F` | `edit.find` | 一致 |
| Replace（`editor.action.startFindReplaceAction`） | `Option+Cmd+F` / `Ctrl+H` / `Ctrl+H` | `edit.replace` | 界面显示 `Cmd+Alt+F` |
| Go to Line...（`workbench.action.gotoLine`） | `Ctrl+G`（三平台物理 Control） | `edit.goToLine` | 一致 |
| Go to Definition / Go to References / Rename Symbol | `F12` / `Shift+F12` / `F2` | `edit.goToDefinition` / `edit.findReferences` / `edit.rename` | 一致 |
| Expand / Shrink AST Selection | `Ctrl+Shift+Cmd+Right/Left` / `Shift+Alt+Right/Left` | `edit.expandSelection` / `edit.shrinkSelection` | 界面显示 `Cmd+Ctrl+Shift+…` / `Alt+Shift+…` |
| Go Back / Go Forward | `Ctrl+-`、`Ctrl+Shift+-` / `Alt+Left`、`Alt+Right` / `Ctrl+Alt+-`、`Ctrl+Shift+-` | `edit.navigateBack` / `edit.navigateForward` | 逐平台保持官方差异 |
| Start (without debugging)（`workbench.action.debug.run`） | `Ctrl+F5`（三平台） | `run.start` | 两套预设均采用 |
| Run Build Task（`workbench.action.tasks.build`） | `Shift+Cmd+B` / `Ctrl+Shift+B` / `Ctrl+Shift+B` | `build.start` | 一致 |
| Start / Continue / Pause / Toggle Breakpoint / Stop / Steps | `F5`、`F6`、`F9`、`Shift+F5`、`F10`、`F11`、`Shift+F11` | 调试命令 | 沿用 VS Code 默认调试键 |
| Go to Next / Previous Problem | `F8` / `Shift+F8` | `view.nextProblem` / `view.previousProblem` | 一致 |

## 二、Visual Studio 2022 General 默认键位与 IDE 命令映射

Visual Studio 2022 General profile 使用物理 `Ctrl`（三平台相同），没有 macOS `Cmd` 变体；100% 按官方键位时部分 IDE 命令无默认绑定（如 Save As、停止普通运行、暂停）。

| 官方命令（命令 ID） | 官方默认键位 | IDE 命令 | 采用值 / 说明 |
|---|---|---|---|
| New Project（`File.NewProject`） | `Ctrl+Shift+N` | `file.newProject` | 一致 |
| Open File（`File.OpenFile`） | `Ctrl+O` | `file.open` | 一致 |
| Open Project（`File.OpenProject`） | `Ctrl+Shift+O` | `file.openFolder` | 对应 IDE 的打开项目文件夹 |
| Save / Save all（`File.SaveAll`） | `Ctrl+S` / `Ctrl+Shift+S` | `file.save` / `file.saveAll` | 全部保存固定为 `Ctrl+Shift+S`，不回退当前文档保存 |
| Close document window（`Window.CloseDocumentWindow`） | `Ctrl+F4`（特殊上下文亦列 `Ctrl+W`） | `file.closeTab` | 取全局主键 `Ctrl+F4` |
| Go to all（`Edit.GoToAll`） | `Ctrl+T` 或 `Ctrl+,` 或 `Ctrl+P` | `search.everywhere` | 主键取 `Ctrl+T`；`Ctrl+,` 留给 IDE 设置（扩展，需在文档说明与官方备选重叠） |
| Find in files（`Edit.FindinFiles`） | `Ctrl+Shift+F` | `search.inProject` | 一致 |
| Error list（`View.ErrorList`） | `Ctrl+\, Ctrl+E` 或 `Ctrl+\, E` | `view.showProblems` | 取第一写法（序列两步均含 Ctrl） |
| Output（`View.Output`） | `Ctrl+Alt+O` | `view.showOutput` | 一致 |
| Show Smart Tag（`View.ShowSmartTag`） | `Ctrl+.` 或 `Shift+Alt+F10` | `edit.contextActions` | 取 `Ctrl+.`，替代旧 `Alt+Enter` |
| Complete word（`Edit.CompleteWord`） | `Ctrl+Space` 或 `Alt+Right` | `edit.complete` | 取 `Ctrl+Space` |
| Comment selection / Uncomment selection（`Edit.CommentSelection` / `Edit.UncommentSelection`） | `Ctrl+K, Ctrl+C` / `Ctrl+K, Ctrl+U` | `edit.commentLines` / `edit.uncommentLines` | 连续按键 |
| Format document（`Edit.FormatDocument`） | `Ctrl+K, Ctrl+D` | `edit.format` | 连续按键 |
| Toggle line comment（`Edit.ToggleLineComment`） | `Ctrl+/`（VS 2022 17.11+）或 `Ctrl+K, Ctrl+/` | `edit.toggleComment` | 取 `Ctrl+/` 主键 |
| Find / Replace（`Edit.Find` / `Edit.Replace`） | `Ctrl+F` / `Ctrl+H` | `edit.find` / `edit.replace` | 说明：`Ctrl+H` 为编辑器替换；官方另有 `Ctrl+Shift+H` Replace in files 未映射到单文档替换 |
| Go to（`Edit.GoTo`） | `Ctrl+G` | `edit.goToLine` | 一致 |
| Go to definition / Find all references（`Edit.GoToDefinition` / `Edit.FindAllReferences`） | `F12` / `Shift+F12` | `edit.goToDefinition` / `edit.findReferences` | 一致 |
| Rename（`Refactor.Rename`） | `Ctrl+R, Ctrl+R`（文档亦列 `Ctrl+R, R`；SQL 上下文列 `F2`） | `edit.rename` | 采用文本编辑器主键 `Ctrl+R, Ctrl+R`；`F2` 在 General 文本编辑器不是重命名，不使用 |
| Expand / Contract selection（`Edit.ExpandSelection` / `Edit.ContractSelection`） | `Shift+Alt+=` / `Shift+Alt+-` | `edit.expandSelection` / `edit.shrinkSelection` | 界面显示 `Alt+Shift+=` / `Alt+Shift+-` |
| Navigate backward / forward（`View.NavigateBackward` / `View.NavigateForward`） | `Ctrl+-` / `Ctrl+Shift+-` | `edit.navigateBack` / `edit.navigateForward` | 一致 |
| Build solution（`Build.BuildSolution`） | `Ctrl+Shift+B` | `build.start` | 一致 |
| Start without debugging（`Debug.StartWithoutDebugging`） | `Ctrl+F5` | `run.start` | 一致 |
| Start / Stop / Toggle breakpoint / Step into / Step out / Step over | `F5` / `Shift+F5` / `F9` / `F11` / `Shift+F11` / `F10` | 调试命令 | 一致；官方 General 无 Pause 默认键，IDE 的 `debug.pause` 在 VS 预设未绑定 |
| Go to next / prev location（`Edit.GoToNextLocation` / `Edit.GoToPrevLocation`） | `F8` / `Shift+F8` | `view.nextProblem` / `view.previousProblem` | 对应上下一条问题 |

## 三、IDE 独有扩展与未绑定项

- **VS Code 预设的 IDE 扩展**：`file.newProject` 使用 `Cmd/Ctrl+Shift+N`（官方 New Window 位）；`view.toggleNavOutline` 使用 `Cmd/Ctrl+Shift+O`（Go to Symbol 位）；`view.toggleRightInspector` 使用 `Cmd/Ctrl+Alt+0`（官方无对应面板命令）。
- **VS 预设的 IDE 扩展**：`app.openSettings` 使用 `Ctrl+,`（官方 Go to All 备选位，IDE 主统一搜索仍为 `Ctrl+T`）；`search.commands` 使用 `Ctrl+Shift+P`；左侧栏/导航/底部/右侧面板使用 `Ctrl+0`、`Ctrl+1`~`Ctrl+4`、`Ctrl+Shift+Y`、`Ctrl+Alt+0`（官方无对应三栏面板切换命令集合）。
- **VS 预设未绑定**：`file.saveAs`（官方 General 无默认 Save As）、`run.stop`（无停止普通运行默认键）、`debug.pause`（无默认暂停键）；仍可通过菜单/命令面板访问，面板内按动作名搜索可执行。
- **旧 `Alt+Enter` / `Option+Enter` 与 `Ctrl+R` 运行、`Ctrl+.` 停止运行**：均不再作为绑定；上下文动作统一为两套预设各自平台的 `Cmd+.` / `Ctrl+.`，运行改为 `Ctrl+F5`，调试停止为 `Shift+F5`。

## 四、调研结论对实现的约束

1. 同一套绑定表需按预设计算三平台矩阵：VS Code 预设按 macOS Meta / Windows/Linux Control 生成 `Cmd` / `Ctrl`，并对官方物理 Control 命令逐条覆盖平台差异；VS 预设三平台全部使用物理 Control。
2. 所有连续按键步骤都携带完整修饰键；VS Code Windows/Linux 的 `Save All` 第二键 `S` 无修饰，VS 的 `Ctrl+R, Ctrl+R` 与 `Ctrl+\, Ctrl+E` 两步均带 Control。
3. 不使用旧预设中与官方冲突的别名（如 VS 的 macOS `Cmd` 别名、旧 `Alt+Enter`）；IDE 扩展键位必须在代码注释、文档与调研记录中明确标为扩展。
4. 旧 `settings.json` 值 `old8Lang` / `visualStudio` 与旧枚举数值 `0` / `1` 需要兼容迁移：前者映射 VS Code，后者映射 VS，缺失/未知/越界回退 VS Code。
