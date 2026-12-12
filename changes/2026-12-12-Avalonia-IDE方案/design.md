# Avalonia Old8Lang IDE 设计

状态：建议方案；命名、协议和版本均为待实现契约，不代表仓库已有 API。

## 1. 已核实的基础与缺口

| 现有资产 | 依据 | 复用方式与缺口 |
| --- | --- | --- |
| LSP 独立进程与完整 handler 注册 | `Old8Lang.LanguageServer/Program.cs` | 继续用 stdio；IDE 要实现客户端 UI 与编辑操作适配 |
| 文档 AST、文本与版本 | `LanguageServer/Models/DocumentParseResult.cs`、`Services/DocumentManager.cs` | 新增 AST 查询协议，复用同版本解析结果；当前无面向 IDE 的 AST 协议 |
| 项目配置 | `Old8Lang.ProjectSystem/ProjectConfig.cs` | 复用 `o8package.json`、main 与环境；现有运行模式值兼容须核对，不擅自重写 |
| VM 编译与反汇编 | `apps/Old8Lang.App/Commands/CompileBytecodeCommand.cs`、`Old8Lang.VirtualMachine/Bytecode/Debugger/Disassembler.cs` | 复用编译/字节码模型；增加结构化查询，避免解析控制台文本 |
| IL 位置映射与反汇编 | `Old8Lang.Compiler/IlDebugMap.cs`、`Verification/IlDisassembler.cs` | 现有反汇编主要返回字符串；需结构化指令、会话快照与可靠的失效策略 |
| CLI IL 运行路径 | `apps/Old8Lang.App/Commands/CompilerCommand.cs` | `--disasm` 后仍调用 compiledAction；不能当 IDE 的纯构建命令 |
| DAP、调试与性能前端 | `apps/Old8Lang.App/Commands/DapCommand.cs`、`vscode-old8lang/src/{debugAdapter,profilerReport,profilerPanel}.ts` | 复用协议与数据含义，重写 Avalonia 原生界面；TypeScript Webview 不能直接成为原生面板 |

核查为静态文档/源码审阅，未声称现有所有路径已实测可用。权威范围：`Docs/DEVELOPER_TOOLS.md` 的 LSP/VSCode、调试器章节；`Docs/DEVELOPMENT_WORKFLOW.md §4.1`；`Docs/TESTING_GUIDE.md §1–4`。模式支持继续依据 `Docs/MODE_SUPPORT.md`，不复制一份易失真的语言支持矩阵。

## 2. 技术方案与程序集

桌面层采用 Avalonia + MVVM，优先验证 AvaloniaEdit + TextMate；沿用现有 grammar、语言配置和 snippets 的内容，对编辑行为编写适配器。AvaloniaEdit 官方仓库确认提供 TextMate、折叠、补全扩展点及行虚拟化，但这不代表自动具备完整 LSP/DAP 客户端。P0 用真实 Old8Lang 文件验证 IME、装饰层、内联提示、CodeLens、辅助功能及性能后锁定兼容稳定版本，不在计划中指定未经构建验证的版本组合。

参考：[AvaloniaEdit 官方仓库](https://github.com/AvaloniaUI/AvaloniaEdit)。LSP/DAP 客户端库与图表控件同样经过最小原型、许可证与发布兼容性核查；无法满足时在协议/视图边界内替换。

建议新增布局（实施前纳入程序集与测试布局规则）：

| 位置 | 职责 | 依赖约束 |
| --- | --- | --- |
| `apps/Old8Lang.Ide/` | Avalonia 启动、视图、MVVM、工具窗 | 不直接处理 AST/ILGenerator/VM 活对象 |
| `Old8Lang.Ide.Core/` | 文档/工作区、运行配置、进程编排、LSP/DAP 客户端、UI 无关模型 | 可引用 ProjectSystem 与协议；不引用 UI 和执行后端 |
| `Old8Lang.Tooling.Protocol/` | AST/产物的可序列化 DTO、协议版本、分页、错误 | 不引用 UI、后端；优先 BCL，保持瘦接口 |
| `apps/Old8Lang.Tooling.Worker/` | 纯编译、产物会话、结构化分析服务的组合根 | 通过 Hosting 注册宿主与官方模块，可装配各后端 |

`Old8Lang.LanguageServer` 增加 AST 导出端点并引用协议模型；后端内增加结构化反汇编能力，文本输出在同一解析模型上格式化，防止两套解码器漂移。协议 DTO 转换放在应用/语言服务适配层；不要为了 IDE 让 Runtime 引用 UI 或后端，也不让后端之间相互引用。

桌面壳通过 LSP 获取语言/AST；通过 Worker 获取构建产物；通过独立 CLI 子进程运行，通过现有 CLI DAP 调试。Worker 与 UI 分离，控制流支持取消、请求 ID、协议版本、独立 stderr 和退出码。运行崩溃不会带走编辑器。IDE 不引用 CLI 可执行项目，CLI 与 Worker 如需共用逻辑，抽取到正确的下层服务后分别装配。

## 3. 编辑与 AST 数据流

1. DocumentSession 保存 URI、文本、编码/换行、编辑版本；LSP 同步变更。
2. 语言服务通过已有调度器解析；拟新增 `old8lang/ast` 扩展请求，带 URI、客户端版本及查询范围。
3. 服务端从 DocumentManager 取得指定版本结果；版本不匹配返回明确状态，禁止拿旧 AST 冒充新版本。
4. 投影成 `AstSnapshot`：URI、文档版本、预处理配置标识、解析状态、节点摘要与诊断。节点包含快照内 nodeId、kind、属性、子节点、位置及可选范围。
5. 较大结果分批查询子节点，取消后不再更新视图；树节点身份仅在当前快照有效。只遍历语法子节点白名单，不反射展开运行时对象图。

当前位置结构 `SourcePosition` 是 1 起始行、0 起始列；LSP 行列均 0 起始。统一到协议的 UTF-16 零起始坐标并测试转换。大量 AST 只有起点，不能据此声称精确范围：先保证节点→起点定位；可靠结束位置可从语法/token 元数据补足，单列评估 Syntax/Core 改动，必要时按语法测试流程回归。不能覆盖的源码→节点查询显式降级。

预处理配置变化要失效缓存；当前编辑 AST 与构建实际使用 AST 需显示来源。若现有 LSP 未接受构建环境/符号，P0 明确配置同步协议，P3 接通；不把不同预处理分支视为同一快照。

## 4. 构建与分析数据流

- `BuildRequest`（拟定）：入口、根目录、模式、预处理符号、环境、选项和输入清单。编译会话记录源码内容哈希及依赖哈希，不只记录活动文件。
- `BuildResult`：buildId、输入指纹、模式、状态、诊断、产物句柄、能力标志。源位置对应本次构建源码快照，不回读被改动的当前文件冒充原文。
- `ArtifactSnapshot`：函数/方法清单、指令分页、常量/全局信息、源码映射、导出信息；未知操作数与缺映射保留状态。
- 编译成功后分析面板自动打开对应模式；编译失败保留上一成功结果但明确过期；解释模式切回 AST。
- VM：复用 BytecodeCompiler 与字节码模型，浏览及导出 `.o8c`；导入 `.o8c` 浏览作为 P4 的可选增强，不挡住构建分析验收。
- IL：编译后立即提取 IL 字节、解码指令和可读 token，生成可序列化快照；UI 不持有 MethodBase、ILGenerator 或委托。覆盖入口和本次已生成方法；若某些方法延迟到运行才生成，明确标出范围，不能为了补齐列表自动运行入口。
- DynamicMethod IL 读取依赖运行时细节，P0 验证目标 .NET/RID；无法读取时给出明确诊断，后续可改为发射时记录指令。IL 导出指令/映射 JSON 或文本，不将其称为可执行 DLL。
- Worker 在私有产物目录写文件；取消/切模式/关项目使旧请求失效并清理句柄。超时无法合作取消时重启 Worker；各项目环境在独立请求/进程内隔离，避免全局静态选项串用。

## 5. 调试与性能

DAP 客户端按服务端 capabilities 与当前模式展示可用操作，支持主动 launch 与 TCP attach。断点绑定、会话/线程/栈帧、变量引用生命周期和只读求值各有模型；停止、重启、切帧使旧变量引用失效。

沿用 `old8lang/updateDebugSnapshot` 与 inlineValue 协作；不复制 VS Code debugAdapter 内的业务规则而漏掉其自定义协议桥接。远程路径统一经 pathMappings，sourceReference 文档只读。

性能分析独立运行，复用 `--perf --perf-output` JSON，解释模式按需 `--perf-detailed`，VM/IL 读取现有采集字段。建立报告适配器，原生图表展示；报告字段缺失保留“未采集”。源码跳转校验报告与源码版本一致。

## 6. 界面与持久化

建议默认布局：左侧项目/符号，中间多标签编辑器，右侧默认 AST（同区切换 VM/IL），底部 Problems/构建输出/运行控制台/调试/性能；工具栏提供入口、模式、环境、构建、运行、调试。

布局可调整并保存；项目视图设置与用户偏好分开，拟用本地 `.old8ide/` 保存入口覆盖、布局、断点与会话（最终格式由 P0 定案）。不在 `o8package.json` 写 UI 状态，不复制环境机密，不持久化远程令牌。运行配置的模式优先级拟定为：显式当前运行配置 > 所选环境 > 项目默认 > 单文件默认；需在 P0 对照现有 EnvironmentManager/CLI 行为固定契约。

## 7. 关键取舍

优先采用现有独立 LSP/DAP，避免 IDE 和 VS Code 出现两套语言语义。AST 走 LSP 是为了复用编辑版本和解析缓存，产物走 Worker 是为了隔离编译全局状态与生命周期。先交付可搜索的树/指令列表，再评估 CFG 与更复杂可视化。三平台发布先采用常规 .NET 发布路径，NativeAOT/激进裁剪需验证 DynamicMethod 和反射能力，不作为首轮目标。
