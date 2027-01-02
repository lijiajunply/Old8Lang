# 实施进度

- [x] 明确三项技术路线：底座减负与后端解耦、WASM 方案 A（.NET WASM + 真异步 VM 宿主）、Gui 路线 1（原生 DOM 双程序集双形态）。
- [x] 完成代码耦合审计并完成第 1、2 轮审核意见修订（v3）[需求](spec.md)、[设计](design.md) 与 [计划](plan.md)；第 3 轮终审通过。
- [x] 用户已确认方案 v3，并授权在 `/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang` 的 `master` 上开发。
- [x] **M1** 移除 `Old8Lang.Runtime` 未用包（Roslyn / 全仓 `dnlib`）；新建 `libs/Old8Lang.Extern.Scripting` 迁出 `Jint`/`pythonnet` 及 VM `ExternFunctionWrapper` 脚本路径，修复 `CSharpTranspiler.Externs`、`Program.cs` 关闭钩子与 `Tests.Conformance` 引用。
- [x] **M1** 在 `Old8Lang.Runtime/Frontend` 抽离保留 6 项步骤的 `SourceParser.Parse`，前移 `FuncLangValue` 原生直调与 `TupleLangValue.FromValues` 修复，断开 `Old8Lang.Playground.Core` 对 `Interpreter` 的引用，精确清理 6 项 `<TrimmableAssembly>`，通过无解释器隔离测试、`full` 与 Chrome 回归（项目数 39 → 40）。
- [x] **M2** 引入 `IRuntimeContext` / `IModuleGlobalStore`，将 DAP 协议壳抽离至 `Old8Lang.Hosting/Debugging/DapServer.cs` 并拆分 VM / Interpreter 双后端（清零 15 处）。
- [x] **M2** 清零 `Old8Lang.VirtualMachine` 剩余 17 处与 `Old8Lang.Compiler` 全部 `VariateManager` 引用（含 `IlSupport` 与持久化 DLL 适配），清理零引用孤立文件（如 `ScopeLayer.cs`），新增静态扫描守门并完成 `full` 验证。
- [x] **M3** 新建 `libs/Old8Lang.GuiLib.Web`（纯 `GuiWebProtocol v1` + 服务端 `GuiChildReconciler` 对账/`nodeId` + `busy` 回执 + 内嵌 DOM 渲染器）与 `libs/Old8Lang.GuiLib.Web.Local`（`TcpListener` 回环 + 会话 Token/安全校验 + 1.5s 重连宽限期 + 多窗口）。
- [x] **M3** 在 `Old8Lang.App` 接入延迟解析 `SwitchingGuiDesktop` 与 `--gui` / `--gui-port` / `--no-open` / `OLD8_GUI_BACKEND`，完成 `Tests.Libraries` 协议/安全单测与 `Tests.Integration` 三模式夹具 + 无头 Chrome 端到端验证（项目数 40 → 42）。
- [x] **M4** 核实同步 `Result` 基线并清理 `Todo.md`；加固 `BytecodeFile.ReadFrom` 上限与 `ValidateStructure()`；修复 `BytecodePreflight` 覆盖全部类/Mixin/扩展方法体与 `Dependencies`（保留全函数从严契约）；新增 `RunBytecodeAsync`。
- [x] **M4** 实现可挂起 `VirtualMachine.ExecuteAsync` / `ExecuteFrameAsync`（含异步生成器 `ResumeAsyncGeneratorAsync` + `DisposePausedFrameResourcesAsync` 无同步回落）与单线程协作任务调度器，异步化 `PlaygroundExports` 与 `worker.js`，精确放开安全异步原语并严拒阻塞原语，核验 6 MB Brotli 体积门禁与 Chrome 回归。
- [x] **M5** 拆分 `Old8Lang.Modules.Gui`（项目数 42 → 43）、同步加入 `PersistedIlCompiler.CopyRequiredRuntimeDependencies` 并更新 `PlaygroundBoundaryTests`；在 `GuiLib` 增补 `IHostedGuiDesktop` / `RunHostedAsync`、在 `NativeCallContext` 增补宿主挂起任务槽位（保持 `void Gui.Run` 签名不变），实现 `WasmWebGuiDesktop` 与 `Gui.Run` 异步挂起协作，接入 Playground「预览（GUI）」面板、`State.interactive` 暂停超时与至少 2 个官方 GUI 示例。
- [x] **M5** 更新架构/Playground/CLI/CHANGELOG 文档，执行 `full`、发布体积与浏览器全量验收并记录实测结果至 `test.md`。
