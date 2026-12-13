# Avalonia IDE 任务清单

## 本次规划

- [x] 按索引核查 LSP/VS Code、DAP、项目、VM/IL 分析基础。
- [x] 编写需求、架构、分阶段计划和验证方案。
- [x] 为全部 VS Code 现有能力建立逐项验收矩阵。
- [x] 在 AGENTS.md 与 Docs/README.md 登记文档入口。
- [x] 完成规划文档链接与差异检查（见 test.md）。

## P0 可行性与契约

- [x] 确认目标平台/RID（桌面端 Windows/macOS/Linux，不跨手机端），锁定依赖：`Avalonia 12.2.1`、`FluentAvaloniaUI 3.1.0`、`Avalonia.AvaloniaEdit 12.0.0`、`AvaloniaEdit.TextMate 12.0.0`、`CommunityToolkit.Mvvm 8.4.2`（`net10.0`）。
- [x] 原型验证 AvaloniaEdit + TextMate（复用 `vscode-old8lang/syntaxes/old8lang.tmLanguage.json` 与 `snippets/old8lang.json`）、自定义诊断/断点/调试行/内联提示装饰层。
- [x] 对照现有 CLI/ProjectConfig 固定入口、环境、模式别名及优先级（显式运行配置 > 所选环境 > 项目默认 > 单文件默认）。
- [x] 验证 VM/IL 纯编译、源映射、DynamicMethod IL 读取与不执行入口程序。
- [x] 定稿 `Old8Lang.Tooling.Protocol`、输入指纹、`.old8ide/session.json`、四程序集边界（`Tooling.Protocol` / `Ide.Core` / `Tooling.Worker` / `apps/Old8Lang.Ide`）与七项目测试布局接入。

## P1 单文件

- [x] 使用 `dotnet new avalonia.mvvm` 在 `apps/Old8Lang.Ide` 创建桌面壳（FluentAvalonia `FAAppWindow` + `FASymbolIcon`），实现多标签文档会话、脏状态/外部修改检测、输出控制台与进程树生命周期管理。
- [x] 接入 stdio `LspClient` 和 Old8Lang TextMate 高亮/括号自动闭合/注释切换/代码片段。
- [x] 实现 `Old8Lang.LanguageServer` 的 `old8lang/ast` 版本化查询端点（`AstHandler` + `AstSnapshotBuilder`）及右侧实时 AST 树、搜索、属性检查、节点→源码定位与错误/过期态提示。
- [x] 实现当前文件语法检查（`-s`）、三模式运行（`-f` / `-il` / `-vm`）、stdin 输入、停止与输出流。
- [x] 验收 P1 并记录到 `test.md`。

## P2 项目与语言功能

- [x] 支持单文件、普通文件夹（不自动生成配置、不猜测入口）与含 `o8package.json` 的项目（读取 `main`、环境、运行时默认值）、文件树、项目文本搜索、文件监听与 `.old8ide/session.json` 会话恢复。
- [x] 完成 E01–E12 客户端能力封装与 UI 绑定（含跨文件 `WorkspaceEdit` 外部冲突检测、`TextEditApplier` UTF-16/CRLF/中文/emoji 坐标转换、大纲、工作区符号、格式化、LSP 跟踪与重启）。
- [x] 通过 `Old8Lang.Tests.LanguageServer`（562/562）与 `vscode-old8lang` `npm test` 回归验收。

## P3/P4 构建分析

- [x] 实现独立 `apps/Old8Lang.Tooling.Worker`（NDJSON over stdio、组合根注册后端与官方模块、取消/超时重启、输入指纹与依赖过期检测）。
- [x] 在 `Old8Lang.VirtualMachine` 增加 `Disassembler.DisassembleFunctionStructured`，实现 VM 函数/指令/常量/全局变量浏览与 `.o8c` 导出。
- [x] 在 `Old8Lang.Compiler` 增加 `IlDisassembler.DisassembleStructured`，实现入口与用户方法列表、筛选、分支目标、源码映射、文本/JSON 导出及不可读状态处理。
- [x] 端到端集成测试证明 VM 与 IL 纯构建绝不执行入口程序副作用（`ToolingWorker_PureBuildVmAndIl_NeverExecutesEntrySideEffects`）。

## P5 调试

- [x] 实现原生 `DapClient` 与 `DebugViewModel`（D01–D08：VM/解释模式启动、`stopOnEntry`、`noDebug`、行/条件/命中/Logpoint/函数/异常断点、单步/继续/暂停/停止、调用栈、作用域变量、只读 Watch 求值、反汇编）。
- [x] 支持 `sourceReference` 只读源码拉取、远程 TCP Attach（`authToken` 绝不写日志/不落盘）、`pathMappings` 路径映射与断线/进程树清理。
- [x] 接通暂停帧变量 → `old8lang/updateDebugSnapshot` → LSP inlineValue，继续/结束时清除快照。

## P6 性能与验收

- [x] 实现 `ProfilerReportParser` 与原生 Avalonia 性能/内存分析面板（F01/F02：摘要卡片区分“未采集”与零值、原生 `Polyline` 堆趋势折线图、Top 10 函数耗时柱状条与源码跳转、源码哈希失配提示、对象池复用率进度条）。
- [x] 完成全量解决方案 `Old8Lang.sln`（Release）0 警告 0 错误构建、架构边界测试、后端结构化反汇编测试、LSP AST 测试、IDE 全链路集成测试与 VS Code 扩展回归测试（实测记录见 `test.md`）。
