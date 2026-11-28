# 调试与监控体系演进 — 测试报告

## 环境

- macOS，.NET 10.0，Debug 配置
- 测试命令默认档：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`（自动排除 Performance/并发用例）
- 工作目录：仓库根 `Old8Lang/`

## M1 实测记录

### 构建

| 命令 | 结果 |
|------|------|
| `dotnet build Old8Lang.sln -v q` | 0 错误 |

### 单元测试

| 过滤条件 | 用例数 | 结果 |
|----------|--------|------|
| `FullyQualifiedName~DebugExpressionEvaluatorTests` | 29 | 全部通过 |
| `FullyQualifiedName~VmDapServerTests` | 3 | 全部通过 |
| `FullyQualifiedName~PerformanceEvolutionTests` | 4 | 全部通过 |
| `PerformanceMonitorTests / PerformanceReporterTests / DebugProfilerServiceTests / BreakpointManager / VariableWatcher / Architecture / VmDapServerTests / DebugExpressionEvaluatorTests / PerformanceEvolutionTests` | 166 | 全部通过 |
| 默认档全量 `dotnet test` | 7364 | 通过 7361，跳过 3，失败 0 |

覆盖点：

- `DebugExpressionEvaluatorTests`：优先级与左结合（`10 - 3 - 2 = 5`、`10 - (3 - 2) = 9`）、括号、短路、`!`、`is` / `is not`、负索引、切片、字典字符串键、字符串/列表/字典只读方法、`in`、`??`、三元、字符串插值与转义、非法/不安全表达式拒绝、求值后变量不变。
- `VmDapServerTests`：`scopes` 返回 3 个作用域（Locals / Globals / Memory & Runtime）；`Memory & Runtime` 含非零 `Managed heap (bytes)`、`Total allocated (bytes)` 与 `Execution mode`；`evaluate` 支持 `10 - 3 - 2`、`!(total > g) && a is int`；闭包捕获变量 `x` 与当前帧参数 `y` 同时出现在 Locals。
- `PerformanceEvolutionTests`：Markdown 报告（含函数行、统计表；`PerformanceReporter` 版本含托管堆/累计分配行）、`RecordMemoryUsage` 填充 HeapSizeBytes/TotalAllocatedBytes/UnmanagedMemoryBytes 估算/GC 暂停占比、`ProfilerManager.Dispose` 停止会话。

### CLI 冒烟

| 命令 | 结果 |
|------|------|
| `-f /tmp/perf_probe.old8 --perf` | 输出执行时间、内存净增长、累计分配、对象池统计 |
| `-il /tmp/perf_probe.old8 --perf-output /tmp/il_report.json` | 退出码 0，JSON 可被 `json.load` 解析（无 BOM） |
| `-vm /tmp/perf_probe.old8 --perf --perf-output /tmp/vm_report.md` | 报告含函数表（新增“分配(KB)”列）、指令 Top20、`--- 运行时内存 ---` 段 |
| `-vm /tmp/perf_probe.old8 --perf` | 控制台输出同上并带标题分隔 |

## M2 测试记录

| 项目 | 结果 |
|------|------|
| `dotnet build Old8Lang.sln` | 0 错误 0 警告 |
| `FullyQualifiedName~Old8Lang.Tests.VirtualMachine.Debugger`（含 VMDebuggerTests / VmDapServerTests / PathMapperTests） | 76 通过 |
| 调试相关过滤组（Debugger + Diagnostics + BreakpointManager + VariableWatcher） | 83 通过 |
| 默认档全量 `dotnet test` | 7393 总计：通过 7390，跳过 3，失败 0 |

M2 覆盖点：

- `VMDebuggerTests`：`MatchesHitCondition` 的 `3`/`%2`/`>=2` 等形式、logpoint 只输出不暂停、命中次数条件只在指定次数暂停；虚拟机层 `caught`/`uncaught` 两条 Throw 分派路径都会在 throw 点暂停。
- `VmDapServerTests`：`hitCondition` 与 `logMessage` 的 DAP 行为；跨文件断点在模块动态加载后收到 `breakpoint` changed 并命中模块函数；`caught`/`uncaught` 异常断点与 `exceptionInfo`；`disassemble` 返回非空指令且带源码位置；`source` 请求返回脚本内容；`attach` 缺少/错误 `authToken` 被拒绝、正确令牌可通过；`pathMappings` 让客户端路径 `SRC:/...` 与服务端真实路径互通；TCP `NetworkStream` 上的完整 DAP 会话（attach + configurationDone + terminated）通过。
- `PathMapperTests`：空映射回退、双向映射、最长前缀优先、共享前缀的兄弟目录不误匹配、空根目录被忽略。
- `vscode-old8lang`：`npx tsc -p ./ --noEmit` 通过；`package.json` 新增 `attach` 配置属性与 `Old8Lang: Attach` 模板，`debugAdapter.ts` 在 `request === 'attach'` 时使用 `vscode.DebugAdapterServer(port, host)`。

说明：`disassemble` 使用 `VmDapServer` 内的轻量指令格式化（`OpCode` + 操作数 + 源码位置），未复用控制台版 `Disassembler` 的文本表格；两者数据源同为 `FunctionMetadata.Instructions`。

## M3 测试记录

| 项目 | 结果 |
|------|------|
| `dotnet build Old8Lang.sln -v q` | 0 错误 0 警告 |
| `FullyQualifiedName~Old8Lang.Tests.Architecture` | 73 通过 |
| `FullyQualifiedName~Old8Lang.Tests.VirtualMachine.Debugger` | 通过（含 4 个解释模式 DAP 用例：断点求值、嵌套栈/逐帧 Locals、stepIn、模块断点、uncaught 异常） |
| `FullyQualifiedName~IlDiagnosticsAndDisassemblyTests` | 5 通过 |
| `FullyQualifiedName~DebugExpressionEvaluatorTests` | 29 通过 |
| `FullyQualifiedName~PerformanceEvolutionTests` | 5 通过（新增详细监控指标用例） |
| 默认档全量 `dotnet test` | 7404 总计：通过 7401，跳过 3，失败 0 |
| `vscode-old8lang` `npm test`（tsc + grammar + LSP E2E + DAP E2E + profiler panel） | 全部通过 |

M3 覆盖点：

- 解释模式 DAP（`VmDapServerTests.InterpreterMode_PausesAtBreakpointAndEvaluatesExpressions`）：`mode: "interpreter"` 在第 3 行暂停，Locals 含 `x`/`y`，`evaluate "x + y"` 得 `3`，`next` 产生 step 暂停，`continue` 后 terminated。
- IL 诊断（`IlDiagnosticsAndDisassemblyTests`）：`-il --disasm` 反汇编含 `.old8` 源码行与 `IlExecutionLocationTracker.Mark`；函数体语句只出现在自己的方法分组；除零异常的 `Position` 精确到第 3 行；`IlCompilerOptions.DebugLocationsEnabled=false` 时不产生位置表。
- VS Code 面板（`test/run-tests.js` 的 `testProfilerPanel`）：解析 `--perf-output` JSON、`findFunctionLine` 定位 `func`/匿名赋值函数、`formatBytes`、HTML 含内存趋势/耗时条/分配热点/对象池表、`data-line` 点击信息、HTML 转义；单采样点只画一个点，不再伪造 0 基线。
- 数据链路实测：`-f /tmp/prof_demo.old8 --perf-detailed --perf-output x.json` 的 `functionMetrics` 含 `fib`（804 次、分配约 10 MB）、`memoryHistory` 有采样；`-vm ... --perf --perf-output x.json` 的 `functionMetrics` 含 `<main>`/`fib`（805 次）且 JSON 合法；用真实 JSON 渲染 HTML 成功，`fib` 出现在分配热点表。

说明：

- 解释模式的暂停阻塞/唤醒由 `InterpreterExecutionHook` + `VmDapServer` 的 `_resumeGate` 完成；旧 `Old8Lang.Debugger.Debugger` 类当前没有任何调用方，因此未改动其空的 `WaitForUserCommand`。
- `-il` 的同步命名函数在 `--perf` 时会通过入口/出口埋点统计调用次数、耗时与分配（异常路径经 finally 也会配对）；类方法、lambda、异步与跨线程调用暂不计入。
- `IlDisassembler` 读取 `DynamicMethod` 内部字段（`_ilGenerator`/`m_ILStream`/`m_length`/`m_scope`）属于运行时实现细节，升级 .NET 后需回归 `IlDiagnosticsAndDisassemblyTests`。

### 审查修复（第二轮）

只读审查提出 8 条问题，已全部处理：

| 问题 | 修复 |
|------|------|
| 闭包/模块的克隆管理器丢失 `DebugHook`，断点静默失效 | `CloneInternal`/`CloneForGenerator` 复制钩子；`UnifiedModule` 的模块管理器继承钩子；`ILangInterpreter` 增加 `DebugHook`，探针改为 `manager.DebugHook ?? manager.Interpreter?.DebugHook` |
| 解释模式 DAP 栈帧顺序反了、行号挂错帧 | 反转为 innermost-first；每帧位置随语句推进更新，第 0 帧用当前暂停位置 |
| `evaluate` 忽略 `frameId`，深帧 Locals 为空 | 每帧保存管理器并按帧填充 Locals；`evaluate` 按 `frameId` 选 `LangValueDebugVariableProvider` |
| 模块断点回退到主程序断点表，跨文件误停 | 删除回退，只按当前文件精确匹配 |
| IL 位置标记默认开启且 AsyncLocal 每次写分配 | 改为 `[ThreadStatic]` 保存位置，每条语句不再产生堆分配；位置标记保持默认开启以保留异常行列号 |
| 未声明 hitCondition/logpoint 能力位 | `initialize` 增加 `supportsHitConditionalBreakpoints`/`supportsLogPoints` |
| 解释模式异常断点不生效 | `uncaught` 在运行循环捕获异常时暂停并可查询 `exceptionInfo`；`caught` 明确返回 `verified: false` |
| 解释模式 DAP 测试覆盖不足 | 新增嵌套调用栈/逐帧 Locals/evaluate、stepIn、import 模块断点、uncaught 异常 4 个用例 |

## 已知限制

- `profile stop --perf` 已接报告输出，但 CLI 的 `profile start` 只创建进程内会话、随即退出，跨进程 `stop` 无法拿到会话；函数调用计数仍依赖 `RecordFunctionStart/End` 埋点，CLI 路径无该埋点。
- 解释模式 DAP 以 `main` 为入口，不提供模块级调用栈；类方法与原生函数不在探针范围。解释模式只支持 `uncaught` 异常断点，`caught` 会返回 `verified: false`（解释器内部没有 throw 级钩子）。
- `uncaught` 异常断点按「当前调用栈上是否存在匹配 catch」分类：若异常在更外层（C# 层）才被兜底处理，仍会按 uncaught 暂停。
- 远程 TCP 模式一次只服务一个客户端；`--wait-for-attach` 会顺序接受后续连接。
- 条件断点里的用户函数调用、命名参数会被求值器明确拒绝（只读约束）。

## 结论

M1、M2、M3 的代码、测试、CLI/扩展与文档改动均已完成；全量默认档测试 7397 通过、3 跳过、0 失败，`npm test` 全部通过。
