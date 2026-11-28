# 调试与监控体系演进 — 执行清单（Task）

## M1：统一 AST 条件求值器与内存分配监控重构（P0）

- [x] 在 `Old8Lang.Syntax/LangParser/LangParser.cs` 新增单表达式解析入口 `ParseExpressionEntry()` 并拦截非纯表达式尾随标记
- [x] 在 `Old8Lang.Runtime/Debugging/` 新增 `IDebugVariableProvider.cs` 与 `DebugExpressionEvaluator.cs`（含 AST 缓存、完整算术/逻辑/下标/切片/成员链/`is`/`in`/插值与只读函数白名单）
- [x] 在 `VirtualMachine.Tooling.GetFrameVariables` 合入 `ClosureEnvironment.SnapshotToDictionary()` 暴露闭包捕获变量（Upvalue）
- [x] 将 `VmDapServer`、`Old8Lang.Interpreter/Debugger/BreakpointManager` 与 `VariableWatcher` 切换至 `DebugExpressionEvaluator`
- [x] 升级 `Old8Lang.Observability` 的 `MemoryUsageStats` 与 `FunctionPerformanceStats`（接入 `GC.GetGCMemoryInfo()`、`GC.GetTotalAllocatedBytes` 及函数级 Inclusive/Self 分配字节数，修复 `UnmanagedMemoryBytes`）
- [x] 为 `PerformanceCollector` 与 `ProfilerManager` 实现 `IDisposable` 释放 `Timer`，并在 `DebugProfilerService` 补齐销毁调用
- [x] 升级 `PerformanceMonitor` 与 `PerformanceReporter`（移除默认强制 `GC.Collect()`，输出统一 JSON / Markdown / CSV / Text 报告）
- [x] 在 `VirtualMachine.Tooling` 与 `VMProfiler` 接入 `GC.GetAllocatedBytesForCurrentThread()` 函数级分配统计，并在 `VmDapServer` 新增按需加载的 `Memory & Runtime` 作用域
- [x] 统一 `-f`、`-il`、`-vm` 与 `profile` 命令对 `--perf` 及 `--perf-output <path>` 的支持
- [x] 补充 M1 单元测试（`DebugExpressionEvaluatorTests`、`ProfilerManagerTests`、`VmDapServerTests`）并通过 `Old8Lang.Tests.Architecture` 校验
- [x] 先行修订 `Docs/DEVELOPER_TOOLS.md` 中过时的 CLI 调试与性能分析描述

## M2：DAP 图形调试深化与 TCP 远程调试（P1）

- [x] 核实并补齐 `BytecodeVisitor` 导入模块编译时的 `Instruction.SourceFile` 路径传递
- [x] 扩展 `VMDebugger` 与 `DebuggerTypes` 支持 `HitCondition`、`LogMessage` 及 `caught` / `uncaught` 异常断点开关
- [x] 升级 `VirtualMachine.Tooling.AddBreakpointsAtLine` 支持按源文件路径匹配及模块动态加载后自动补挂断点
- [x] 在 `VirtualMachine.Exceptions` 接入已捕获与未捕获异常暂停拦截，并在 `VmDapServer` 实现跨文件 `setBreakpoints`、`setExceptionBreakpoints` 与 `exceptionInfo`
- [x] 在 `VmDapServer` 为栈帧附加 `instructionPointerReference`，实现 `disassemble` 请求（对接 `Disassembler`）与远程无源码 `source` 请求
- [x] 实现 `PathMapper`（`localRoot` ↔ `remoteRoot` 双向路径映射）、DAP `attach` 请求与常量时间 `authToken` 校验
- [x] 扩展 `Old8Lang.App/Commands/DapCommand.cs` 支持 `--listen <host>:<port>`、`--program`、`--wait-for-attach` 与 `--auth-token`（默认强制回环安全边界）
- [x] 更新 `vscode-old8lang`（`package.json`、`src/debugAdapter.ts`）支持 `attach` 远程连接配置与 `DebugAdapterServer`
- [x] 补充 M2 协议与 TCP 远程附加单元测试并通过回归

## M3：解释模式 DAP、IL 源码位置映射与 VS Code Webview 面板（P1/P2）

- [x] 在 `Old8Lang.Runtime` 新增 `IDebugExecutionHook` 并挂入 `VariateManager.DebugHook`
- [x] 在 `InterpreterVisitor` 语句与函数调用路径接入单次非空探针与函数级耗时/分配统计，并以 hook 的门闩实现暂停阻塞与唤醒（旧 `Old8Lang.Debugger.Debugger` 无调用方，未改动）
- [x] 实现解释模式 DAP 会话（`VmDapServer.Interpreter.cs`）并打通 DAP `launch` 的 `"mode": "vm" | "interpreter"` 双后端切换
- [x] 在 `Old8Lang.Runtime/Compiler/Helpers/` 新增 `IlExecutionLocationTracker`
- [x] 在 `Old8Lang.Compiler` 新增 `IlDebugMap`，在 `CompilerVisitor` 记录语句 `ILOffset` 并发射轻量位置标记，在 `Compiler.Compile` 还原运行期未捕获 CLR 异常的精确 `.old8` 行列号
- [x] 升级 `IlDisassembler` 支持元数据 Token 解析与源码穿插反汇编，并在 `-il` 命令新增 `--disasm` 参数
- [x] 在 `vscode-old8lang/src/profilerPanel.ts` 实现性能与内存监控 Webview 面板并注册 `old8lang.profileFile` 命令（含耗时条、内存卡片、SVG 内存趋势曲线、可点击跳转源码的双维热点函数表与对象池表）
- [x] 扩充 `vscode-old8lang/test/run-tests.js`，新增解释模式 DAP 用例（`VmDapServerTests.InterpreterMode_*`）与 `IlDiagnosticsAndDisassemblyTests`
- [x] 运行 `Old8Lang.Tests` 全量回归与 `vscode-old8lang` 编译测试，编写 `changes/2026-11-28-调试与监控演进/test.md` 测试报告
- [x] 同步更新 `Docs/DEVELOPER_TOOLS.md`、`Docs/CLI_GUIDE.md`、`Docs/CHANGELOG.md` 并勾选 `changes/Todo.md`
