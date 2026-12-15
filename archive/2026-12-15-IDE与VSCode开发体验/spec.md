# Old8Lang 桌面 IDE 与 VS Code 开发体验调研及修改清单

2026-12-15 · 基线 `4ab0e00f` · 提案。本文先列现状和依据，再列改动。[方案](design.md) · [实施顺序](plan.md) · [任务](task.md) · [验证记录](test.md)

目标是让只安装工具、没有 Old8Lang 源码的开发者，能打开别人的项目，知道用什么运行，改完一个函数，验证行为并定位失败。两端应得到相同的项目、符号和执行结果，保留各自原生交互。本次只做调研与设计。

## 1. 当前局限

下表为仓库源码与本地包静态核查。风险场景供复现，未做桌面真人体验或延迟测量。路径相对仓库根，扩展指 `vscode-old8lang/`。

| 场景 | 已有基础 | 缺口与证据 |
|---|---|---|
| 安装后第一次运行 | 扩展能发布语言服务器，桌面有工具解析器 | 本地 0.3.0 VSIX 有 LanguageServer.dll，未见 Old8Lang.App.dll。扩展 package.json 的 prepare:server 只发布 LSP，src/extension.ts 的 buildCompilerInvocation 未配置 CLI 时默认拼接工作区下 apps/Old8Lang.App。普通用户项目可能有补全却无法运行。src/debugAdapter.ts 另查内置 App，src/projectCreator.ts 又单独解析。桌面 Old8Lang.Ide.Core/ToolPathsResolver.cs 有自定义、同目录及源码产物路径。 |
| 多项目与保存 | 桌面有项目脚本、环境表单、重跑，扩展有任务、新建项目和分析面板 | extension.ts 的 workspaceRoot 取第一个目录，调试入口却按文档找目录。运行、调试和分析等待 save() 后未检查布尔值。打开第二根项目或取消保存时，可能用错目录或执行旧文件。扩展命令中未见桌面同等的脚本选择器。 |
| 运行后按调试 | 两端都有 DAP 和性能分析 | 扩展 compiler.mode 默认解释，一键 debugActiveFile 未传 mode，launch 配置架构也未声明该字段。Old8Lang.VirtualMachine/Bytecode/Debugger/VmDapServer.cs 默认 vm。桌面 DebugViewModel 支持独立模式。解释模式仅保证 main 内可探测语句，IL 可定位错误、看反汇编，不能源码单步。详见[开发工具限制](../../Docs/DEVELOPER_TOOLS.md#限制)。 |
| 跳转和重命名 | 两端已有补全、签名、引用、重命名、格式化及层次查询接口，打开缓冲区覆盖磁盘 | Old8Lang.LanguageServer/Services/WorkspaceIndex.cs 的 TryResolveSymbol 优先本文件，其次按枚举取首个同名声明。FindReferences 跳过另有同名声明的文件，其余按标识符收集。不能单靠这两条规则区分两个包的同名导出与别名。需按调用路径验证误报范围。 |
| 大仓库输入 | 已有诊断防抖、版本过滤、磁盘时间戳缓存 | 同一索引在 GetFiles 锁内按需刷新，间隔 2 秒，所有根共享 1000 个磁盘文件预算。超限有遗漏风险。Handlers/TextDocumentSyncHandler.cs 使用全文同步。尚无数据证明全文同步是主要瓶颈。 |
| 补依赖和重构 | Handlers/CompletionHandler.cs 有可见符号和成员补全，CodeActionHandler.cs 提供定义变量、函数和提取 | 未见补全附带导入编辑的完整链路。提取对非空选择生成固定 extractedFunction、无参 void、文件头插入，未校验捕获、返回和重名。桌面 Lsp/LspClient.cs 的 ParseWorkspaceEdit 将版本化编辑转为 URI 到编辑列表，版本信息需保留。 |
| 写测试与试代码 | init 模板用 TestRunner、Assert，桌面能跑顶层脚本 | [TestRunner](../../Docs/API_REFERENCE.md#62-testrunner-测试运行器) 的 RunTest 需要回调。现有 TestResult 有名称、通过、错误和耗时，缺稳定来源 ID。扩展未注册 TestController，桌面命令表未见用例树。两端未见把选区发送到持久解释会话的入口。 |
| 回归保障 | 扩展有无头协议测试，桌面有快捷键与视图模型测试 | test/run-tests.js 可从仓库 bin 取二进制，不能证明安装包在独立项目可用。桌面控件焦点、实际按键与状态显示仍需交互验证。 |

## 2. 其他语言工具如何处理

| 官方资料 | 可复用的体验 | 对 Old8Lang 的取舍 |
|---|---|---|
| [VS Code Python 环境](https://code.visualstudio.com/docs/python/environments) 与 [PyCharm 运行配置](https://www.jetbrains.com/help/pycharm/run-debug-configuration-python.html) | 状态栏查看、切换环境，运行配置可指定工作目录和环境变量 | 分别显示 CLI、项目环境和后端。切换后预览下一次启动参数，不照搬虚拟环境目录结构。 |
| [Pylance 补全](https://code.visualstudio.com/docs/python/editing) | 可选开启跨工作区与已装包的自动导入建议，接受候选才写入 | 先做显式快速修复，再做可选补全。展示来源，动态导出未知时保守处理。 |
| [Python 测试](https://code.visualstudio.com/docs/python/testing) 与 [VS Code Testing API](https://code.visualstudio.com/api/extension-guides/testing) | 测试树中发现、运行和调试，控制器可延迟展开 | 先认项目测试入口，再按套件和用例扩展。桌面复用结果协议。 |
| [Python 交互运行](https://code.visualstudio.com/docs/python/run) | Shift+Enter 发送选择，Smart Send 支持按语句运行 | 用 Old8Lang 语法树确定完整语句，单独标明解释会话和重置边界。 |
| [Go 扩展](https://code.visualstudio.com/docs/languages/go) 与 [gopls 代码变换](https://go.dev/gopls/features/transformation) | 语言服务承担智能编辑，变换还需处理注释与源码位置 | 两端共享语义和修改范围。提取遇到无法保留注释或绑定的情况应禁用。 |

## 3. 需要修改的内容

| 编号 | 优先级 | 交付内容 | 用户可验证的结果 |
|---|---|---|---|
| A | P0 | 工具发现、版本与健康检查、独立安装验收 | 无源码项目能运行，缺工具时可直接选择路径并重试 |
| B | P0 | 按文件解析项目，统一保存、脚本、模式和调试配置 | 第二根目录运行正确，取消保存零启动，调试模式可见 |
| C | P0 | 限制不安全提取和歧义重命名，校验文档版本 | 含局部依赖的选区不会生成坏代码，旧编辑不覆盖新内容 |
| D | P1 | 项目索引、导入绑定、诊断与自动导入 | 同名模块可区分，补完能跳转，别名重命名不串项目 |
| E | P1 | 测试树、失败定位、重跑和用例调试 | 项目脚本可先跑，支持筛选后只运行指定用例 |
| F | P1 | 解释会话、运行选区、完整语句发送 | 连续执行可复用变量，切换项目不会泄漏状态 |
| G | P2 | 已安装依赖索引、更多安全重构、性能与交互回归扩展 | 包升级后建议更新，大项目可查索引状态 |

优先级依据是错误执行和错误写入的后果，其次是每天重复的操作。暂不承诺 IL 源码断点、Notebook、远程开发平台、全新包管理器或通用静态类型检查。用户频率与响应时间尚无实测，首轮试用后再调整 D/E/F 顺序。
