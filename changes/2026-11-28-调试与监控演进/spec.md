# 调试与监控体系演进 — 需求规格（Spec）

> 关联文档：[Docs/DEVELOPER_TOOLS.md](../../Docs/DEVELOPER_TOOLS.md) | 关联待办：[changes/Todo.md](../../changes/Todo.md)

## 1. 背景与要解决的问题

核实现有代码发现，围绕 [Docs/DEVELOPER_TOOLS.md](../../Docs/DEVELOPER_TOOLS.md) 列出的「图形调试界面、增强条件表达式、IL 和远程调试、内存监控」四大方向，仓库已具备基于 VM 字节码模式的本地 `stdio` DAP 调试器底座（`VmDapServer` + `VMDebugger` + `vscode-old8lang`），但存在明显的结构断层与能力缺口：

1. **条件与监视表达式能力受限且存在结合律错误**：
   - VM DAP 侧（`VmDapServer.TryEvaluateExpression`）使用手写字符串切分器：从左向右查找首个运算符切分导致左结合运算错误（如 `10 - 3 - 2` 误算为 `9`）；缺少剥离外层括号分支（`(a + b) > 10` 直接报变量未找到）；不支持 `&&`、`||`、`!`、`%`、`in`、`is`、三元 `?:`、下标索引与无副作用内置函数/方法。
   - `VirtualMachine.GetFrameVariables` 仅提取了 `Parameters` 与 `LocalVariableNames`，漏掉了当前栈帧捕获的 `ClosureEnvironment`（Upvalue），导致闭包内无法查看或按捕获变量设置条件断点。
   - 解释器调试器侧（`BreakpointManager.EvaluateCondition` / `VariableWatcher`）仅支持单标识符判存（`x` / `!x`），文档示例 `i == 5`、`x > 5` 无法生效。
2. **内存监控体系割裂且核心指标失真**：
   - 仓库内并存三套彼此独立的观测实现（`PerformanceCollector`、`PerformanceMonitor`、`VMProfiler`）。
   - `MemoryUsageStats.UnmanagedMemoryBytes` 从未赋值（恒为 `0`）；`PerformanceCollector` 内部 `Timer` 未实现 `IDisposable` 释放。
   - `PerformanceMonitor` 启动时强制连续调用 `GC.Collect()` 干扰短脚本计时，且仅用首尾 `GC.GetTotalMemory(false)` 相减，中途一旦发生 Gen0 GC 即掩盖真实分配压力（Allocation Churn）。
   - `VMProfiler` 完全缺失内存与分配统计，`-il` 缺少 `--perf` 性能/内存开关；CLI `old8lang profile start/stop` 因跨进程静态单例失效，LSP `old8lang/startProfiling` 实际采样的是 Language Server 自身进程而非目标脚本。
3. **图形调试与远程调试能力不完整**：
   - **单文件断点限制**：`VmDapServer.ApplyLineBreakpointsForResponse` 强校验入口 `_programPath`，被 `import` 的子模块文件无法命中行断点。
   - **高级 DAP 能力缺失**：`setExceptionBreakpoints` 为空响应桩；不支持命中次数条件（`hitCondition`）、日志点（`logMessage`）与 DAP `disassemble` 字节码反汇编视图。
   - **远程调试未接通**：`VmDapServer` 虽面向抽象 `Stream` 实现，但 `DapCommand` 仅绑定 `stdio`，缺少 TCP 监听、`attach` 请求、安全鉴权与本地/远端路径映射（`localRoot` ↔ `remoteRoot`）。
   - **解释模式未接通执行探针**：`DebuggableInterpreter` 未接入 `InterpreterVisitor` 语句级钩子，`Debugger.WaitForUserCommand()` 为空方法，使用解释模式专属特性的脚本无法图形化调试。
4. **IL 模式缺乏源码级排障映射，文档存在滞后矛盾**：
   - IL 模式（`Compiler.Compile`）捕获未包装 CLR 运行期异常时位置恒回退为 `SourcePosition(0, 0)`，且缺少源码穿插的 IL 反汇编输出（`--disasm`）。
   - VS Code 扩展缺少直观的性能与内存分析可视化面板。
   - `Docs/DEVELOPER_TOOLS.md` 上半部分已记录 `--dap` 支持，下半部分仍保留跨进程失效的旧 CLI 调试流程与“主要支持解释模式”的过时表述。

## 2. 目标与范围

按三个里程碑分阶段推进，每个里程碑均可独立构建、测试验收与安全回滚：

- **M1（P0 — 统一 AST 条件求值器 + 内存分配监控重构 + 文档对齐）**：
  - 复用 `LangTokenizer` + `LangParser` 构建跨后端共享的无副作用 `DebugExpressionEvaluator`（带 AST 缓存），完整支持括号、结合律、短路逻辑、算术比较、索引/切片、成员链、`is`/`in`、字符串插值与只读纯函数/方法白名单；补齐 VM 栈帧闭包 Upvalue 变量暴露。
  - 基于 `GC.GetAllocatedBytesForCurrentThread()` / `GC.GetTotalAllocatedBytes(false)` 与 `GC.GetGCMemoryInfo()` 升级 `Old8Lang.Observability`，补齐分代堆指标、修复恒 `0` 字段与 `Timer` 释放，实现 VM 与解释器的函数级内存分配归因，统一 `-f` / `-il` / `-vm` 的 `--perf` 与 `--perf-output` 报告，并在 DAP `Scopes` 中提供按需展开的 `Memory & Runtime` 视图。
  - 校正 `Docs/DEVELOPER_TOOLS.md` 与 `Docs/CLI_GUIDE.md` 中滞后或矛盾的描述。
- **M2（P1 — DAP 图形调试能力深化 + TCP 远程调试）**：
  - 补齐跨模块多文件行断点（含动态模块加载后自动挂载）、异常断点（`caught` / `uncaught` + `exceptionInfo`）、命中次数断点（`hitCondition`）、日志点（`logMessage` 表达式插值）及 DAP `disassemble` 字节码反汇编视图。
  - 打通 `Old8Lang.App --dap --listen <host>:<port> [--auth-token <token>]` TCP 监听、DAP `attach` 请求、`localRoot` ↔ `remoteRoot` 路径映射、无本地源码时的 `source` 请求回传，以及 `vscode-old8lang` 远程 Attach 配置。
- **M3（P1/P2 — 解释模式 DAP 接入 + IL 源码位置映射/反汇编 + VS Code Webview 面板）**：
  - 为解释器引入零默认开销的可选 `IDebugExecutionHook`，打通 `Debugger` 阻塞/唤醒与 `"mode": "interpreter"` 的 DAP 双后端调试支持。
  - 采用高性价比路线 C 增强 IL 可调试性：记录 `OldStatement` 源码位置与 `ILOffset` 映射，通过轻量线程静态位置槽将 IL 运行期未捕获 CLR 异常精确还原到 `.old8` 行列号，并提供 `-il --disasm` 源码穿插反汇编输出。
  - 在 `vscode-old8lang` 新增 `Old8Lang: 性能与内存分析当前文件` 命令与轻量 Webview 面板（展示耗时拆解、托管堆/分代 GC/累计分配概览、SVG 内存趋势曲线、可点击跳转源码的 Top 耗时与 Top 分配热点函数表、对象池复用率）。

## 3. 明确不做的部分（Non-Goals）

- **不自研独立桌面 GUI 调试器**：不引入 Avalonia / WPF / Electron 独立客户端，图形界面统一依托标准 DAP 客户端（VS Code 等）及扩展内置 Webview 面板。
- **不将 IL 模式 `DynamicMethod` 全量重写为静态 PDB + `vsdbg` 附加调试**：保持现有轻量 `DynamicMethod` 架构，IL 交互式单步由语义一致的 `-vm` / `-f` DAP 承担，IL 本身聚焦源码异常行号还原与源码↔IL 对照反汇编（路线 C）。
- **不在调试求值器中允许有副作用的状态修改**：`DebugExpressionEvaluator` 严格保持只读求值，禁止执行赋值语句、I/O 函数或用户自定义有副作用函数，防止污染被调试程序状态或引发断点重入死锁。
- **不删除 `Old8Lang.LanguageServer` 既有调试/分析 JSON-RPC 接口**：保留全部 8 个既有自定义 Handler 的方法名与请求/响应契约，确保既有协议级端到端测试 100% 兼容。
- **不默认暴露无鉴权的公网远程调试端口**：`--dap --listen` 默认强制限定回环地址；绑定非回环网卡时必须显式提供 `--auth-token` 并通过握手校验。

## 4. 验收标准

1. **M1 验收**：
   - 条件断点与 DAP `evaluate` 正确计算 `10 - 3 - 2 == 5`、`(a + b) * 2 > 10 && !flag`、`arr[-1]`、`dict["k"]`、`s.StartsWith("ok")`、`x is int` 及闭包捕获变量；对赋值或非白名单函数返回明确拒绝提示。
   - `-f`、`-il`、`-vm` 均支持 `--perf` 与 `--perf-output <json|md|csv|txt>`；报告包含非零托管堆详情、累计分配字节数（`TotalAllocatedBytes`）及按函数统计的分配字节排行；`PerformanceCollector` 无 `Timer` 泄漏；DAP 暂停时可展开 `Memory & Runtime` 作用域。
2. **M2 验收**：
   - 在主脚本 `import` 的子模块 `.old8` 文件中设置行断点可正常 `verified: true` 并精确暂停；`caught` / `uncaught` 异常断点、`hitCondition`、`logMessage` 与 DAP `disassemble` 请求全部通过协议单测。
   - `Old8Lang.App --dap --listen 127.0.0.1:<port>` 可通过真实 TCP 流完成 `attach`、断点暂停、`localRoot`/`remoteRoot` 路径映射与 `source` 拉取；非回环地址缺失 `authToken` 时拒绝启动或拒绝连接。
3. **M3 验收**：
   - DAP `launch` 指定 `"mode": "interpreter"` 时可执行断点、条件断点、按行单步（StepIn/Over/Out）、调用栈与复合变量查看；未开启调试时解释器执行路径仅多一次空引用判断。
   - `-il` 模式下触发除零、空引用、数组越界等原生异常时，报错信息包含准确的 `.old8` 文件名与行列号（不再是 `0:0`）；`-il <file> --disasm` 输出带源码行注释的 IL 反汇编。
   - `vscode-old8lang` 编译打包与 `npm test` 全部通过，Webview 面板能正确渲染 JSON 性能/内存报告并支持点击热点函数定位源码；`Old8Lang.Tests` 默认档全量测试与 `Old8Lang.Tests.Architecture` 0 失败。
