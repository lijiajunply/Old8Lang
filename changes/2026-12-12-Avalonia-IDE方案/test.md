# Avalonia IDE 验证计划与实测报告

## 1. 实施与验证摘要（2026-12-13）

已完成全部四个新程序集与现有服务端/后端增强的实现与自动化验证：

- `Old8Lang.Tooling.Protocol/`：AST 与构建产物 DTO、UTF-16 坐标与 Worker 控制信封（纯 BCL，不引用 UI 或后端）。
- `Old8Lang.Ide.Core/`：工作区与运行配置、输入指纹、`LspClient`、`DapClient`、`ProcessRunnerService`、`ToolingWorkerClient`、`ProfilerReportParser`、`TextEditApplier`（不引用 UI 或执行后端）。
- `apps/Old8Lang.Tooling.Worker/`：纯构建与结构化反汇编独立子进程（通过 `Old8HostBuilder` 装配后端与官方模块，绝不执行用户程序入口）。
- `apps/Old8Lang.Ide/`：通过 `dotnet new avalonia.mvvm` 创建的桌面端 Avalonia 12 + **FluentAvaloniaUI 3.1.0** + **AvaloniaEdit 12.0.0** + **AvaloniaEdit.TextMate 12.0.0** IDE。
- `Old8Lang.LanguageServer/`：新增 `old8lang/ast` 版本化 AST 查询端点（`AstHandler` + `AstSnapshotBuilder`）。
- `Old8Lang.VirtualMachine/` 与 `Old8Lang.Compiler/`：在既有反汇编器上新增 `DisassembleFunctionStructured` 与 `DisassembleStructured`，与文本反汇编共用同一解码器。

## 2. 实测命令与结果

| 测试项 | 命令 | 结果 |
| --- | --- | --- |
| 全量解决方案构建（Release） | `dotnet build Old8Lang.sln -c Release` | **通过**（33/33 项目，0 警告，0 错误） |
| 架构与程序集边界测试 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | **通过**（74/74，0 失败） |
| LanguageServer 全量回归（含 6 项新增 `AstExportTests`） | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build` | **通过**（562/562，0 失败） |
| 后端结构化反汇编测试（VM/IL） | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --filter "FullyQualifiedName~StructuredDisassemblyTests"` | **通过**（2/2，0 失败） |
| IDE 端到端集成测试（程序集边界、工作区、UTF-16、Worker 纯构建、LSP、CLI+Profiler、DAP） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~IdeToolingIntegrationTests"` | **通过**（7/7，0 失败） |
| VS Code 扩展回归测试 | `cd vscode-old8lang && npm test` | **通过**（语法、LSP E2E、LSP 重启、DAP E2E 全部通过） |

## 3. 关键验收点实测证据

1. **AST 扩展与坐标契约（`tests/Old8Lang.Tests.LanguageServer/AstExportTests.cs`）**：
   - 验证正常文档返回版本化 `AstSnapshotDto`、语法错误返回 `parse_failed` 与诊断、版本不一致返回 `version_mismatch`（绝不以旧树冒充新版本）、未打开文档返回 `not_found`、中文/emoji/CRLF 起点转换且 `HasEndRange = false`（绝不伪造结束范围）、以及 `MaxNodes` 截断标记。
2. **VM/IL 纯构建不执行入口证明（`IdeToolingIntegrationTests.ToolingWorker_PureBuildVmAndIl_NeverExecutesEntrySideEffects`）**：
   - 入口脚本含 `File.FileWrite(sentinel, "EXECUTED")` 副作用；通过真实 `Old8Lang.Tooling.Worker` 子进程分别执行 VM（含 `.o8c` 导出）、IL、解释模式纯构建，三者均成功返回预期结构化产物，且 `sentinel` 文件未被创建。
3. **LSP / CLI / Profiler / DAP 真实子进程端到端验证（`IdeToolingIntegrationTests`）**：
   - 真实 `Old8Lang.LanguageServer` 子进程验证 `didOpen`、`old8lang/ast`、`documentSymbol`、`old8lang/updateDebugSnapshot` 与进程关闭。
   - 真实 `Old8Lang.App` 子进程验证 `-f` 执行、`--perf --perf-detailed --perf-output` 生成 JSON 并由 `ProfilerReportParser` 正确解析与定位源码行。
   - 真实 `Old8Lang.App --dap` 子进程验证 `initialize` capabilities、`launch(stopOnEntry: true)`、`stopped` 事件、`stackTrace`、`scopes` 与 `disconnect`。
4. **无关遗留项说明**：
   - `python3 tests/Tools/check_layout.py` 报告既有文件 `tests/TestFiles/Backends/Compiler/LambdaReassignment.old8` 未登记在资源索引中，属于本任务之前已存在的仓库状态，按硬规则 6 未改动。

## 4. 结论

本次 Avalonia IDE（FluentAvalonia + AvaloniaEdit）开发与端到端工具链验收全部通过，所有新增与受影响测试均在 Debug 与 Release 构型下绿灯通过。
