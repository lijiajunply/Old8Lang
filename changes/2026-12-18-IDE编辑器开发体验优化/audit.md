# 变更完成度复核（2026-12-19）

本文件是对 `changes/2026-12-18-IDE编辑器开发体验优化/` 的诚实复核，不替代 `spec.md` / `task.md` / `test.md`。

## 1. 清单与验收表的真实状态

复核时（修复前）：

- `task.md` 共 61 项，**0 项勾选**，60 项未勾选。
- `test.md` 顶部 R01–R13 验收表共 61 行，结果全部为 **未执行**。
- `test.md` 下方已有 120 余轮自动化执行记录，说明服务端/客户端规则与单元测试、集成测试已有大量实现，但**不能据此宣称真实验收全部完成**：多数实机项（鼠标命中、输入法、键盘焦点、真实后端暂停、桌面视觉与跨平台）没有独立实机证据。
- 本轮修复后仅将 `task.md` 的 **MEM-04** 标为已完成，其余项保持未勾选，等待真实桌面/完整门禁证据。

## 2. 按需求复核

| 需求 | 代码/测试现状 | 本轮核查结论 |
|---|---|---|
| R01–R03 断点/调试/IL 策略 | `IdeMargin`、`MainWindow`、`FileBreakpointSyncCoordinator`、`DapClient`、相关 `IdeBreakpoint*` 测试存在；第 120 轮记录了断点栏位置与命中实机修复 | 有实现与自动化测试记录；真实桌面复验当前环境不可重跑；验收表仍为未执行 |
| R04–R05 编辑器右键菜单 | `EditorContextMenuModel`、`MainWindow` 菜单构建/执行流程、`IdeEditorContextMenuTests` 存在 | 有实现与集成测试；实机菜单交互未重新验证；验收表未执行 |
| R06 不完整源码恢复 | `CompletionRecovery`、`DocumentManager`、`CompletionHandler_IncompleteCallTests`、`ConservativeFallbackTests` 等存在 | 本轮补齐光标处半截成员访问（`a. + b`、`app.`、`app.Ge`）临时修复；仍缺真实桌面与更多复杂语法恢复实机验证 |
| R07 成员语境/来源 | `MemberChainAnalyzer`、`StandardLibraryMemberCompletionProvider`、`BuiltInTypeMemberCompletionProvider`、`BindingResolver` 等 | 本轮补齐：普通/别名导入标准库模块、标准库 CLR 实例成员、Gui 具体返回类型与链式调用、基础类型参数/变量、未注解值的通用 LangValueType 方法、未知接收者仍为空；MEM-04 已勾选 |
| R08 输入、窗口与请求 | `MainWindow` 补全窗口、`CompletionCandidatePolicy`、`LspClient`、`IdeCompletion*` 测试存在 | 自动化规则测试存在；本轮修复了折叠边栏宽度变化导致的打字左右跳（真正原因，见第 122 轮记录）；中文输入法/真实鼠标/窗口交互仍未实机复验 |
| R09–R10 排序/签名帮助 | `ExpectedTypeCompletionContext`、`TypePositionCompletionFilter`、`SignatureHelpHandler`、`IdeSignatureHelpTests` 等存在 | 有自动化测试记录；控件实际首选、真实浮层遮挡与焦点未复验；验收表未执行 |
| R11–R12 高级断点/历史 | `BreakpointEditModels`、`CompletionHistoryPreference`、相关测试存在 | 有自动化测试记录；真实后端能力与实机交互未复验；验收表未执行 |
| R13 兼容/性能/交付 | `IdeCompletionPerformanceTests`、`IdeInteractionPerformanceTests`、默认门禁记录存在 | 默认门禁曾在 2026-12-19 通过（本轮改动前）；本轮改动后需重新跑默认门禁；跨平台与真实桌面未验证 |

## 3. 本轮确认的真实缺口（已修复）

1. **基础类型/普通参数无成员补全**：语言服务没有从运行时 `InstanceMethodRegistry` 构建 `int`/`string`/`bool`/`double`/`char`/`dict`/`tuple` 等类型的成员符号；未注解参数与动态类型变量也没有通用 `LangValueType` 方法。实际测试 `ConsoleApp` 的 `a:int` 参数与 `sum` 变量时返回空。
2. **Gui 只有模块名列表，没有实例/链式成员**：`Gui.Text`、`Gui.VStack`、`Gui.State` 等在 C# 绑定中返回 `object`，类型推断只能得到未知类型，导致 `count.`、`Gui.Text(...).FontSize`、`Gui.VStack(...).Spacing` 无补全；`Gui.` 本身的服务端枚举此前只在普通导入绑定后可用（本轮同时补了测试与链式成员）。
3. **表达式中间的点号无法恢复**：只恢复行尾悬空点号；`return a. + b` 这类光标后还有运算符/表达式的半截成员访问解析失败后 AST 为空，直接返回空候选。
4. **打字时左右跳的真正原因不是签名栏**：用户截图（折叠边栏局部图）显示的是 `FoldingMargin`。`UpdateFoldings` 在折叠区为空时 `FoldingManager.Uninstall` 会移除 16px 折叠边栏，恢复折叠区时再安装，编辑器文本因此左右跳。本轮已保持折叠管理器常驻、空折叠区只清空折叠段，并在切换文档时重建到新文档。签名栏改为覆盖浮层是附带修正，但不是本问题的根因。

## 4. 本轮验证证据

- `CompletionHandler_StandardLibraryInstanceTests`：16 项通过（含基础类型参数/变量、未注解参数通用方法、Gui 静态/链式/状态成员、Net 实例、普通/别名导入、表达式中间点号恢复、可选访问、遮蔽、未知接收者）。
- 真实 LanguageServer 进程探针（`Old8Lang.LanguageServer/bin/Release/net10.0/Old8Lang.LanguageServer.dll`）：
  - `ConsoleApp` 的 `return a. + b`：返回 23 项 `int` 成员（`ToStr`/`ToInt`/`Sqrt` 等）。
  - `ConsoleApp` 顶层 `sum.`：返回通用值成员（`ToStr`/`ToInt` 等）。
  - `MyOld8App` 的 `Gui.`：返回 `Text/Button/VStack/HStack/State/TextField/Run`。
  - `MyOld8App` 的 `count.`：返回 `Get/Set/Bind/Kind`。
  - `MyOld8App` 的 `Gui.VStack([]).`：返回 `Spacing/Padding/FontSize/Key/Orientation/Children/SpacingValue/KeyId`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：909 项通过，失败 0。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore`：0 错误，0 警告。

## 4.1 开发仓库构建配置错配（第 123 轮补充）

- 用户实际运行的是 Debug IDE；`apps/Old8Lang.Ide` 不引用 LanguageServer，`ToolPathsResolver` 原先在 Debug 下固定优先 `bin/Debug`，导致 IDE 拉起的 LanguageServer 仍为 19:47 的旧 DLL，而新修复只构建在 Release，表现为“只有旧的 app/Gui 修复有效，其余都没有”。
- 已将仓库内工具解析改为在 Debug/Release 中按修改时间选择最新构建产物，并同时重新构建 Debug 与 Release；正在运行的旧 IDE/LSP 进程需要重启或手动重启 Language Server 后才会加载新 DLL。
- 已在 `apps/Old8Lang.Ide/Old8Lang.Ide.csproj` 添加对 LanguageServer 与 Tooling.Worker 的仅构建 ProjectReference，单独构建 IDE 也会同步更新对应配置的工具 DLL（验证见第 124 轮记录）。

## 5. 仍未覆盖

- 当前会话无法进行真实桌面截图/点击/键盘输入（`screencapture` 失败，System Events 辅助访问被拒绝），因此折叠边栏稳定性的最终视觉确认、输入法、鼠标菜单、断点命中、真实调试暂停等实机验收仍应由人工或具备桌面权限的环境完成。
- `WebApiServer` 回调参数 `(request) -> ...` 的类型在 C# 元数据中只是 `object handler`，没有可证明的 `WebApiRequest` 回调参数类型元数据；本轮只保证未注解参数能获得通用值方法，不编造 `Json`/`Method` 等专属成员。若需要该能力，应在标准库模块元数据中补充回调参数类型，而不是按名称猜测。
