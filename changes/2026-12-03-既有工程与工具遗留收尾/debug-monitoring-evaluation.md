# 长期调试与监控方向评估报告

- **评估日期**：2026-12-03
- **关联待办**：`changes/Todo.md` 第五节「长期调试与监控方向评估」
- **同步文档**：`Docs/DEVELOPER_TOOLS.md`

## 1. 现状核查摘要

经核查代码库（`Old8Lang.App/Commands/DapCommand.cs`、`Old8Lang.App/Commands/Debug/`、`Old8Lang.Runtime/Debugging/`、`Old8Lang.Observability/Profiler/`、`Old8Lang.Compiler/IlDebugMap.cs`、`Old8Lang.Compiler/Persistence/PersistedIlCompiler.cs`、`vscode-old8lang/`），原先记录在 `Docs/DEVELOPER_TOOLS.md` 的 6 项「未来改进」中，已有 5 项在既有演进中落地核心能力，仅剩 **IL 模式源码级单步调试** 属于未实现能力。

## 2. 逐项评估结论

### 2.1 图形化调试界面
- **现状**：`Old8Lang.App --dap` 已实现标准 Debug Adapter Protocol，并与 `vscode-old8lang` 集成；支持 VM 与解释模式断点、单步、调用栈、变量作用域、反汇编、Inline Values。
- **决策**：采用 **DAP 协议优先** 路线，不投入自建独立桌面 GUI 调试器（ROI 过低且与现有 IDE 生态割裂）。

### 2.2 增强条件表达式
- **现状**：`DebugExpressionEvaluator` 已统一支撑条件断点、logpoint、Watch 与 `evaluate`，支持运算优先级、短路逻辑、索引/切片、只读实例方法及白名单内置函数。
- **决策**：坚持「无副作用只读求值」原则（继续禁止赋值与用户函数调用，防止断点求值破坏被调程序状态）；后续仅根据实际反馈增量扩充只读白名单。

### 2.3 远程调试
- **现状**：`--dap --listen [host:]port --auth-token <token>` 与 `pathMappings` 已就绪，非回环地址强制鉴权。
- **决策**：现行方案满足局域网/容器/远程开发机调试需求；外网场景建议叠加 SSH 隧道，不内置自研加密协议。

### 2.4 内存与性能监控
- **现状**：`PerformanceMonitor` / `IlFunctionProfiler` / `VMProfiler` / `Memory & Runtime` DAP 作用域与 VS Code Webview 趋势面板已打通三端，覆盖托管堆、GC 代数、函数耗时与分配 Top N、对象池复用率。
- **决策**：离线/单次运行分析已闭环；长期仅在出现常驻服务场景时考虑轻量级环形采样与快照 diff。

### 2.5 IL 模式源码级单步调试
- **现状**：内存 `DynamicMethod` 已有 `IlExecutionLocationTracker`（精确异常行列号）与 `IlDebugMap`/`IlDisassembler`（源码穿插反汇编）；静态输出已有 `PersistedIlCompiler`（`build-dll`）。
- **可行方案对比**：
  1. **路线 A（推荐优先）：`PersistedIlCompiler` 发射 Portable PDB**
     - 利用 `System.Reflection.Metadata` + `PersistedAssemblyBuilder` 为 `build-dll` 生成 `.pdb` 序列点与局部变量名。
     - 优势：直接复用 .NET 官方 `vsdbg` / Visual Studio / Rider 调试器，零额外运行期开销，天然支持跨语言（C# ↔ Old8Lang DLL）联合调试。
  2. **路线 B（可选补充）：`CompilerVisitor` 调试插桩接入现有 DAP**
     - 在显式开启调试编译选项时，于每条语句前发射 `IDebugExecutionHook` 钩子与局部快照委托。
     - 优势：无需离开 Old8Lang DAP；代价：需管理局部槽位装箱快照与状态机恢复，仅在调试编译下启用以免影响生产 IL 性能。
- **结论**：无需立即动工，已明确演进优先级（先路线 A，再视用户需求评估路线 B），结论同步沉淀至 `Docs/DEVELOPER_TOOLS.md`。
