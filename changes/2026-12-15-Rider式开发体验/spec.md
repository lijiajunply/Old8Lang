# Old8Lang 双端开发体验第二轮调研与修改清单

2026-12-15 · 基线 `a3e40dff` · 提案，未实施。阅读顺序为本页 → [设计](design.md) → [分批交付](plan.md) → [任务](task.md) → [验证与复现](test.md)。

目标是让用户能从陌生项目的一处调用出发，看懂参数、追到实现、回到原位、修复问题，再验证受影响的测试。桌面指 Avalonia 的 Old8Lang.Ide，另一端为 vscode-old8lang。以 Rider 的操作连贯性和结果可信度作为标准。范围不含开发 JetBrains 插件、换主题、替换编辑器内核或修改语言。

## 1. 当前局限

[第一轮任务](../2026-12-15-IDE与VSCode开发体验/task.md)已交付工具解析、项目上下文、自动导入、版本化重命名、测试和解释会话等。[编辑诊断与运行定位](../2026-12-15-编辑诊断与运行定位/task.md)已有单独记录。以下按当前源码重新核对。协议实测仅表示服务器实际响应，静态检查只说明找到或未找到代码路径，不替代 UI 验收。

| 用户动作 | 已有能力和证据 | 仍会卡在哪里 |
|---|---|---|
| 在出错处只看修复 | 实测 [CodeActionHandler](../../Old8Lang.LanguageServer/Handlers/CodeActionHandler.cs) 返回快速修复和提取动作。提取函数有安全检查 | 指定 `only` 仍混回其他类别，声明的整理导入、内联没有对应生成分支。诊断不带 code，修复依赖中文消息和单引号。桌面 [LspClient](../../Old8Lang.Ide.Core/Lsp/LspClient.cs) 丢弃 disabled.reason，[操作框](../../apps/Old8Lang.Ide/Views/MainWindow.axaml.cs)允许选中后才提示无编辑 |
| 保存或格式化 | [FormattingService](../../Old8Lang.LanguageServer/Services/FormattingService.cs) 按行判断大括号，整文替换。服务也注册范围格式化 | 实测函数头以 `{ // sum` 结尾时丢失下一行缩进，返回范围超出末行。桌面有严格范围校验，需验证两端实际应用。开启保存格式化会放大风险 |
| 阅读调用 | [服务注册](../../Old8Lang.LanguageServer/Program.cs)已有语义着色、折叠、同符号高亮、文档链接、选择扩展、引用镜头、提示和层次。普通调用参数名经实测可返回 | 桌面 Core 有九类请求方法，在 apps 下未见调用，行内生成器已挂载但没找到填充 Hints 的路径。语义令牌仅见能力声明。VS Code 通过 LanguageClient 协商，具体显示受宿主设置影响 |
| 跟踪依赖后返回 | 桌面已有[双 Shift、文件/符号/命令、项目文本搜索、定义与引用](../../Old8Lang.Ide.Core/Ui/IdeCommandRegistry.cs)及大纲 | 未见位置前进/后退与最后编辑命令。Core 有调用层次双向请求，类型层次只到 prepare。镜头模型只保留标题和范围。层次遍历工作区文件，双根同名符号是否混入需测 |
| 理解动态类型 | [InlayHintHandler](../../Old8Lang.LanguageServer/Handlers/InlayHintHandler.cs) 给普通函数等量实参标参数名 | 跳过成员和安全访问，按名字缓存，未提供局部推断类型。缺少按提示类别控制噪声的 Old8 设置 |
| 切模式或检查整个项目 | [同步处理器](../../Old8Lang.LanguageServer/Handlers/TextDocumentSyncHandler.cs) 全文同步、按打开文档调度与版本发布。索引有预算、继续和重建。[扩展](../../vscode-old8lang/src/extension.ts) 有资源级模式、严重度过滤和 old8 文件监听 | 索引完成不能说明每个文件都检查过。未找到按项目执行模式更新语义检查、给未打开文件提供可取消检查和按规则配置的完整链路。全文同步成本需量测 |
| 改接口并验证 | 已有 F2、导入修复、多文件预览与冲突保护。[提取函数](../../Old8Lang.LanguageServer/Services/ExtractFunctionAnalyzer.cs)限制外部变量和控制流，[提取变量](../../Old8Lang.LanguageServer/Services/ExtractVariableAnalyzer.cs)限制单行赋值右侧 | 常见读取局部变量的选区受限。没有完整的签名影响预览、受限内联或批量修复。动态分派会使改写漏掉调用点 |
| 从源码测试与调试 | 两端已有测试发现与调试。VS Code 建立带 URI/range 的 TestItem 和 Run/Debug profile。桌面已有测试树、断点、Watch 及 DAP 快照 | 桌面缺少明确的用例行操作和暂停行内值消费路径。VS Code 测试行标及实机调试仍需复验。[调试限制](../../Docs/DEVELOPER_TOOLS.md#限制)包括解释模式探测范围与 IL 无源码断点 |

第一轮 B/D/E/G 未勾选部分沿用原记录，重点为取消保存、VS Code 索引和包数量、真实测试调试命中与取消、大项目采样。这些属于待验收项，不据此推断功能缺失。

## 2. 其他语言工具如何做

下表来自官方文档调研，未做竞品实机测评。借鉴交互原则，能力边界按 Old8Lang 的动态语义确定。

| 对照 | 可观察的行为 | 对本项目的决策 |
|---|---|---|
| Rider [导航](https://www.jetbrains.com/help/rider/Navigation_and_Search__Index.html)、[最近位置](https://www.jetbrains.com/help/rider/Navigation_and_Search__Navigating_to_Recent_Locations.html) | 按调用、继承、错误导航，能回到浏览或修改过的位置 | 桌面跳转统一记录位置，查看层次与引用后一步返回。VS Code 沿用原生导航栈 |
| Rider [解决方案分析](https://www.jetbrains.com/help/rider/Code_Analysis__Solution-Wide_Analysis.html)、[检查设置](https://www.jetbrains.com/help/rider/Settings_Inspection_Settings.html) | C# / VB 可扩大检查范围，按规则设置严重度，昂贵分析可选择启用 | 项目检查显式启动、可取消，显示未覆盖文件。规则编号和可解释性先于批量修复 |
| Rider [更改签名](https://www.jetbrains.com/help/rider/Refactorings__Change_Signature.html) | 同步声明、用法和继承关系 | 先交付只读影响列表，再限定到绑定唯一、无外部消费者的直接调用 |
| Rider [文档内测试](https://www.jetbrains.com/help/rider/Unit_Testing_in_Document.html)、[项目测试](https://www.jetbrains.com/help/rider/Unit_Testing_in_Solution.html) | 源码行旁启动测试，按选择组织会话 | 桌面让行标、测试树和重跑使用相同用例 ID，失败直接定位 |
| [C# Dev Kit](https://code.visualstudio.com/docs/csharp/testing) 与 [VS Code Testing API](https://code.visualstudio.com/api/extension-guides/testing) | 用宿主的测试浏览器运行、调试，TestItem 描述树和位置 | 复验已有控制器，避免再画一套 CodeLens 测试按钮 |
| [rust-analyzer](https://rust-analyzer.github.io/book/features.html) 与 [Go gopls 提示](https://go.dev/gopls/inlayHints) | 行内展示类型或参数信息，按启发式省略冗余提示，类别可选 | 仅展示可证明的信息，实参与形参同名默认隐藏，动态未知留空 |
| [Go gopls 代码变换](https://go.dev/gopls/features/transformation) | 以具体动作类别组织提取与内联，选区要满足语义条件 | 收紧动作发现，区分不可用和执行失败，禁止对副作用表达式做重复求值 |

## 3. 需要修改的内容

P0 先解决错误编辑、结果误导和验收盲区。P1 提升高频阅读、定位和验证。P2 扩大写操作范围，依赖前面的绑定与安全验证。编号贯穿其余文档。

| 编号 | 优先级 | 修改对象与内容 | 最小验收 |
|---|---|---|---|
| A | P0 | LanguageServer 诊断和 CodeAction，Core 模型、桌面操作框，VS Code 原生动作验证 | 限定类别无串项，禁用原因可读，旧结果不能写入 |
| B | P0 | 格式化服务、桌面编辑应用、扩展保存行为 | 行尾注释不破坏缩进，换行保持，二次格式化无差异 |
| C | P0 | 双端验收工程、状态与性能采样 | 同一夹具记录两端结果，区分未接入、关闭、无数据、超时 |
| D | P1 | 桌面编辑装饰、选择、折叠、链接，扩展能力核验 | 普通调用可见参数和引用，同符号高亮，切页不残留 |
| E | P1 | 桌面导航栈与层次面板，服务端引用、调用、继承绑定一致性 | 从调用点到声明再返回，保留选区。双项目同名不混入 |
| F | P1 | LSP 推断提示、成员补全排序与两端提示选项 | 成员提示与签名一致，不能证明时不猜测 |
| G | P1 | 项目和模式检查、规则设置、两端问题面板 | 未打开文件可查，切换模式清理旧问题，取消能解释覆盖范围 |
| H | P1 | 源码测试入口、失败定位、调试内联值 | 单例调试命中后值随栈帧变化，继续即清除，失败可重跑 |
| I | P2 | 安全整理导入、局部批量修复、受限内联与提取 | 先预览，含副作用、注释归属不明或冲突时拒绝 |
| J | P2 | 变更签名的影响分析与受限应用 | 动态调用只读展示，无法证明完整性时零写入 |
