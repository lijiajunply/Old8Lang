# 调试与监控体系演进 — 实施计划（Plan）

## 阶段总览与依赖关系

```text
M1 (P0: AST 调试求值器 + 内存分配监控与函数归因 + 文档对齐)
  ↓
M2 (P1: VM DAP 多文件/异常/命中条件/日志点/反汇编 + TCP 远程调试)
  ↓
M3 (P1/P2: 解释模式 DAP + IL 源码行号映射与反汇编 + VS Code Webview 面板)
```

每个里程碑完成后均执行定向单测、`Old8Lang.Tests.Architecture` 程序集边界校验与回归测试，验证结果统一记录在同目录 `test.md` 中，形成独立可回滚的检查点。

---

## M1：统一 AST 条件求值器与内存分配监控重构（P0）

**目标**：彻底解决条件断点与监视求值的语法/结合律缺陷，打通三模式统一内存分配追踪与函数级归因，修复既有 `Timer` 泄漏与文档偏差。

1. **步骤 1.1 — 单表达式解析入口与无副作用 AST 求值器**
   - 在 `Old8Lang.Syntax/LangParser/LangParser.cs` 新增 `ParseExpressionEntry()`。
   - 在 `Old8Lang.Runtime/Debugging/` 新增 `IDebugVariableProvider.cs` 与 `DebugExpressionEvaluator.cs`（含 AST 缓存、算术/比较/短路逻辑/索引切片/成员链/`is`/`in`/插值及纯函数白名单）。
   - 在 `Old8Lang.VirtualMachine/VM/VirtualMachine.Tooling.cs` 的 `GetFrameVariables` 合入 `ClosureEnvironment.SnapshotToDictionary()` 捕获变量。
   - 将 `VmDapServer`、`Old8Lang.Interpreter/Debugger/BreakpointManager` 与 `VariableWatcher` 切换至 `DebugExpressionEvaluator`。
2. **步骤 1.2 — 内存分配监控升级与三模式 `--perf` 统一**
   - 升级 `Old8Lang.Observability` 中的 `MemoryUsageStats`（接入 `GC.GetGCMemoryInfo()` 与 `GC.GetTotalAllocatedBytes`）、`FunctionPerformanceStats`（增加 Inclusive / Self 分配字节数）、`PerformanceCollector` / `ProfilerManager`（实现 `IDisposable` 释放 `Timer`）及 `PerformanceMonitor` / `PerformanceReporter`（支持统一 JSON / Markdown / CSV / Text 输出）。
   - 在 `VirtualMachine.Tooling` + `VMProfiler` 接入 `GC.GetAllocatedBytesForCurrentThread()` 函数级分配统计，并在 `VmDapServer.HandleScopes` 新增按需加载的 `Memory & Runtime` 作用域。
   - 在 `FromFileCommand`（`-f`）、`CompilerCommand`（`-il`）、`VMCommand`（`-vm`）及 `ProfileCommand`（`profile run`）统一支持 `--perf` 与 `--perf-output <path>`；在 `DebugProfilerService` 补齐 `Dispose` 调用。
3. **步骤 1.3 — M1 验收与基础文档对齐**
   - 新增 `Old8Lang.Tests/Runtime/Debugging/DebugExpressionEvaluatorTests.cs`，扩充 `ProfilerManagerTests.cs`、`DebugProfilerHandlersTests.cs` 与 `VmDapServerTests.cs`。
   - 先行校正 `Docs/DEVELOPER_TOOLS.md` 中过时的 CLI 调试与性能分析说明。
   - **验证命令**：
     ```bash
     dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture|FullyQualifiedName~DebugExpressionEvaluator|FullyQualifiedName~Profiler|FullyQualifiedName~VmDapServer|FullyQualifiedName~DebugProfiler"
     ```
   - **回滚点**：求值器与观测层完全模块化，不改变常规非调试/非 `--perf` 执行热路径，可按提交独立回滚。

---

## M2：DAP 图形调试深化与 TCP 远程调试（P1）

**目标**：解锁跨模块断点、异常现场拦截、条件命中次数、无暂停日志点、字节码反汇编视图以及安全的 TCP 远程附加调试。

1. **步骤 2.1 — 多模块断点、异常断点、命中条件与日志点**
   - 核实并确保 `BytecodeVisitor` 编译导入模块时保留被导入模块路径作为 `Instruction.SourceFile`。
   - 扩展 `VMDebugger` / `DebuggerTypes` 支持 `HitCondition`、`LogMessage`、`BreakOnCaughtExceptions` / `BreakOnUncaughtExceptions`。
   - 升级 `VirtualMachine.Tooling.AddBreakpointsAtLine` 按源文件路径匹配（并在动态加载模块后自动挂载断点），在 `VirtualMachine.Exceptions` 接入已捕获/未捕获异常暂停钩子。
   - 在 `VmDapServer` 实现跨文件 `setBreakpoints`、`setExceptionBreakpoints`、`exceptionInfo`。
2. **步骤 2.2 — DAP 反汇编视图与 TCP 远程附加（`attach`）**
   - 在 `VmDapServer` 为栈帧附加 `instructionPointerReference`，实现 `disassemble` 请求（调用 `Disassembler`）与 `source` 请求。
   - 实现 `PathMapper`（`localRoot` ↔ `remoteRoot` 双向路径映射）与 `attach` 请求及 `authToken` 校验。
   - 扩展 `Old8Lang.App/Commands/DapCommand.cs` 支持 `--listen <host>:<port>`、`--program <file>`、`--wait-for-attach` 与 `--auth-token <token>`（强制回环地址默认安全策略）。
   - 更新 `vscode-old8lang/package.json` 与 `src/debugAdapter.ts` 支持 `attach` 配置及 `vscode.DebugAdapterServer`。
3. **步骤 2.3 — M2 验收**
   - 在 `VmDapServerTests.cs` 新增跨模块 `import` 断点、异常断点、`hitCondition`、`logMessage`、`disassemble` 及基于回环 `TcpListener` 的端到端远程 `attach` / 路径映射 / 鉴权拦截测试。
   - **验证命令**：
     ```bash
     dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture|FullyQualifiedName~VmDapServer"
     ```
   - **回滚点**：新增 DAP 能力全部通过 `initialize` 能力位协商，默认本地 `launch` 完全向后兼容。

---

## M3：解释模式 DAP、IL 源码位置映射与 VS Code Webview 面板（P1/P2）

**目标**：补齐解释模式图形化调试、消除 IL 模式运行期异常 `0:0` 盲区并提供对照反汇编，交付 VS Code 性能与内存可视化面板。

1. **步骤 3.1 — 解释模式可选调试探针与双模式 DAP 接入**
   - 在 `Old8Lang.Runtime` 新增 `IDebugExecutionHook`，挂入 `VariateManager.DebugHook`。
   - 在 `InterpreterVisitor.Statements` 与函数调用路径接入单次非空判断探针（同时补齐解释器 `PerformanceMonitor` 函数级耗时与分配字节记录）；完善 `Old8Lang.Debugger.Debugger` 的阻塞等待/唤醒机制。
   - 新增 `InterpreterDapSession` 并抽象 DAP Server 会话分发，使 `launch` 支持 `"mode": "vm" | "interpreter"`（默认 `"vm"`）。
2. **步骤 3.2 — IL 源码行号异常还原与源码对照反汇编（路线 C）**
   - 在 `Old8Lang.Runtime/Compiler/Helpers/` 新增 `IlExecutionLocationTracker`。
   - 在 `Old8Lang.Compiler` 新增 `IlDebugMap`，在 `CompilerVisitor.VisitBlockStatement` 记录 `(ILOffset, SourcePosition)` 并发射轻量静态位置号写入，在 `Compiler.Compile` 异常捕获处还原精确 `.old8` 行列号。
   - 升级 `IlDisassembler` 解析元数据 Token 并输出源码穿插反汇编；在 `CompilerCommand`（`-il`）支持 `--disasm`。
3. **步骤 3.3 — VS Code 性能/内存 Webview 面板与全量收尾验收**
   - 在 `vscode-old8lang/src/` 新增 `profilerPanel.ts`，注册 `old8lang.profileFile` 命令与编辑器菜单，渲染耗时分布、托管堆/分配卡片、SVG 内存曲线、可点击跳转源码的双维度热点函数表及对象池统计。
   - 扩充 `vscode-old8lang/test/run-tests.js` 覆盖新增 DAP 能力与 JSON 性能报告结构校验。
   - 新增 `InterpreterDapSessionTests.cs` 与 `IlDiagnosticsAndDisassemblyTests.cs`；跑通全量测试与扩展构建；同步更新 `Docs/DEVELOPER_TOOLS.md`、`Docs/CLI_GUIDE.md`、`Docs/CHANGELOG.md`，勾选 `changes/Todo.md` 并在 `changes/2026-11-28-调试与监控演进/test.md` 归档完整实测报告。
   - **验证命令**：
     ```bash
     dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
     cd vscode-old8lang && npm run compile && npm test
     ```
   - **回滚点**：IL 位置追踪受 `IlCompilerOptions.EnableSourceLineTracking` 控制，解释器探针默认 `null` 零开销，Webview 面板为独立命令模块，均可局部回退。
