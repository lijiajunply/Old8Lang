# 实施进度

- [x] 明确三项技术路线：底座与解释器渐进解耦、WASM 方案 A（.NET WASM + VM 宿主）、Gui 路线 1（`Old8Lang.GuiLib.Web` 原生 DOM 双形态）。
- [x] 完成代码耦合审计并建立 [需求](spec.md)、[设计](design.md) 与 [计划](plan.md)。
- [ ] **M1** 移除 `Old8Lang.Runtime` 未用包（Roslyn / dnlib），迁出 `Jint` / `pythonnet` 外部提供器并改为宿主注册。
- [ ] **M1** 抽离 `SourceParser.Parse`，解除 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的引用，更新 Architecture 守门测试。
- [ ] **M2** 引入 `IRuntimeContext` / `IModuleGlobalStore`，迁出 `Old8Lang.VirtualMachine` 中的解释器 DAP 宿主（15 处）。
- [ ] **M2** 清零 VM 剩余 17 处 `VariateManager` + 2 处 `.Run(...)` 及 Compiler 5 处 `VariateManager`。
- [ ] **M2** 将 `LegacyNodeExtensions`、`FuncLangValue.Execution` 与 `VariateManager` 迁入 `Old8Lang.Interpreter`，完成 `full` 门禁验证。
- [ ] **M3** 新建 `libs/Old8Lang.GuiLib.Web`，实现 `GuiWebProtocol v1`（10 类控件）、内嵌 DOM 渲染器与 `LocalWebGuiDesktop`（形态 1A）。
- [ ] **M3** 接入 CLI `--gui web` / `OLD8_GUI_BACKEND=web`，完成协议单测与浏览器端到端验证。
- [ ] **M4** 改造 `BytecodePreflight` 为可达性分析以修复同步 `Result` 误拒，新增 `.o8c` 直跑与浏览器异步桥接，核验 6 MB 体积门禁。
- [ ] **M5** 扩展非阻塞托管入口并实现 `WasmWebGuiDesktop`（形态 1B），接入 Playground GUI 预览与示例。
- [ ] **M5** 更新架构/Playground/CLI/CHANGELOG 文档，执行全量验收并记录实测结果至 `test.md`。
