# 验证记录

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

## P0　改动前基线

2026-12-24，macOS 27.2.1，SDK 11.0.100，提交 `f23e5b5a`，独立 worktree。同一台机器上还有其他会话在跑测试和性能基准。

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx -c Release` | 通过，0 警告 0 错误 |
| `run_tests.py --profile default --configuration Release --gate pr` | 通过，8173 个用例，0 失败，0 跳过，约 8 分 40 秒 |
| `tools/dev_check.py` | 通过，边界测试 77/77 |

| 测试项目 | 总数 | 通过 | 失败 | 跳过 |
|---|---:|---:|---:|---:|
| Parser | 1444 | 1444 | 0 | 0 |
| Conformance | 2879 | 2879 | 0 | 0 |
| Runtime | 427 | 427 | 0 | 0 |
| Backends | 1749 | 1749 | 0 | 0 |
| Libraries | 170 | 170 | 0 | 0 |
| LanguageServer | 932 | 932 | 0 | 0 |
| Integration | 572 | 572 | 0 | 0 |

**结论**　没有原有失败。后续出现的任何失败都按本次引入处理，除非能在 `f23e5b5a` 上复现。

## P1　执行核心

2026-12-24，未提交的工作区，环境同 P0。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Integration --filter "FullyQualifiedName~Playground"` | 103/103 |
| `run_tests.py --profile default --configuration Release --gate pr` | 8276 个用例，0 失败，0 跳过。比 P0 多出的 103 个即新增测试 |
| `tools/dev_check.py` | 通过，边界测试 79/79 |

- **A2（桌面）**　39 个同步语料输出逐字节一致。13 个 async 语料全部在执行前被拒绝并带行号，名单与按 `await`、`Task`、`Spawn` 做的文本搜索完全一致。
- **A5（桌面）**　7 个语法错误与运行时错误的错误码、行列号与命令行 `-vm` 一致。
- **反向检查**　去掉“async 函数名”规则后 5 个用例失败，去掉“async lambda”规则后 1 个用例失败，说明这两条规则确实有测试覆盖。
- **更正**　曾认为混入和扩展的方法不在 `BytecodeFile.Functions` 中，反向检查证明不成立，多余的遍历已删除。
- **未覆盖**　浏览器中的行为，以及 AES、RSA 等只在 wasm 上失败的功能，留到 P2。

## P2　浏览器运行

2026-12-24，macOS，无头 Chrome 159，本机静态服务。

| 检查 | 结果 |
|---|---|
| A1、A2 | 39 个同步语料逐字节一致，13 个 async 语料执行前全部拒绝并带行号 |
| A3 | 死循环时 25 ms 定时器最长 27 ms。停止到再次运行完成 137～261 ms |
| A6 | 输出到 1 MB 停止，500 ms 测试时限下的死循环能自动停止，之后都能再次运行 |
| A7 | Brotli 5.67 MB。把上限临时改小后，发布脚本以退出码 1 失败 |
| A8 | `dotnet.js`、`dotnet.native`、`Old8Lang.Runtime`、`worker.js` 分别返回 503，以及加载超时，都显示原因。前四种重试后能运行 |
| 模块 | `Crypto`、`Csv`、`Math`、`Regex`、`Scope`、`TemplateEngine`、`Time` 通过。`Vector` 加载失败，不开放 |
| 平台限制 | AES、RSA、阻塞等待给出中文提示 |
| 深递归 | 运行时崩溃后自动重建，可以继续运行。A4 要等 P4 |
| SDK 10.0.100 | 关闭分析器能发布，产物通过浏览器测试。不关则仍被 Runtime 的 3 处 CA1708 挡住 |
| 默认测试档 | 8283 个用例，0 失败 |

浏览器测试发现了三个桌面测不到的问题，均已处理：`Vector` 无法加载，阻塞等待没有转换成提示，嵌套错误的说明里带有终端颜色码。

## P3　页面

命令：`python3 tools/publish_playground.py`，`python3 tests/Tools/playground_browser_test.py`。

| 检查 | 结果 |
|---|---|
| 浏览器测试（含 P2 全部项目） | Chrome 159 为 91/91。Edge 159 为 90/90，当时还没有“加载超时”这一项 |
| 8 个示例 | 桌面单元测试与页面中的输出都逐字节一致 |
| A9 | 含中文、换行、引号、制表符和 emoji 的代码可还原，不自动运行，输出中的 HTML 不被解析。损坏、过大、未知版本的链接都有提示 |
| 键盘 | Tab 顺序正常，Ctrl/⌘ + Enter 可运行，编辑器中按 Esc 再按 Tab 可离开 |
| 外观 | 查看了 1280 px 深浅色和 390 px 窄屏截图，没有横向滚动 |
| `tools/dev_check.py` | 通过 |
| 默认测试档（Release） | 8293 个用例，最终 0 失败，0 跳过。分组运行，Integration 重跑过一次，见下 |

**Integration 重跑说明**　首次运行有 10 个 WebAPI 用例失败，都报“服务进程未退出”。原因是当时在脚本里用 `&` 并行启动测试，非交互 shell 会让后台任务忽略 SIGINT，而这些用例靠 SIGINT 停止服务。对照结果：前台运行通过，用 `&` 运行失败，恢复 SIGINT 后再用 `&` 运行通过。改为正常启动后，整个 Integration 项目 692/692 通过。以后不要用 `&` 启动 Integration 测试。

**没有测过**：Firefox（本机未安装）、Safari（未开启远程自动化）、真机、真实网络。

## 审核修复（待验证）

2026-12-24。代码和用例已改，**尚未构建，也没有运行任何测试**。上面 P1～P3 的结果都来自修复之前，不能用来证明本节的改动。

审核指出的漏测：

- A8 当时只测了 Worker 和运行时文件，没有测主线程的四个脚本。
- 预检当时没有检查 `CallMethod`，`[1, 2].AsAsync()` 这类调用不会被拒绝。
- 没有测过运行中换代码、改代码，也没有测过分享超限代码。
- 第二轮：带实参展开的方法调用（`CallSpread`）和全局函数 `Buffer`、`WithCancellation` 仍会通过预检。

| 新增用例 | 位置 |
|---|---|
| 异步实例方法被拒绝，用户类和扩展的同名方法放行，内置序列的 `AsAsync` 不因同名声明漏判 | `PlaygroundPreflightTests` |
| 展开实参的异步方法、全局异步序列函数（含 `async for`）被拒绝。用户同名的函数、类、变量、闭包变量，以及展开实参的用户方法放行 | `PlaygroundPreflightTests` |
| 四个脚本分别返回 503 时有提示，重新加载后恢复分享的代码并能运行 | `playground/page.js` |
| 运行中载入示例或分享链接、运行中改代码、连续选择示例 | `playground/page.js` |
| 分享恰好 100 KB、超出 1 字节，超限时不改地址、不复制 | `playground/page.js` |

“过大的分享链接”用例原来靠 `encodeShare` 生成超限链接，现在它会直接拒绝，因此改为在测试中自行构造，断言不变。

需要依次运行：

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Playground"
python3 tools/publish_playground.py
python3 tests/Tools/playground_browser_test.py
python3 tools/dev_check.py
```

## 2026-12-25 同步基线复核（P0–P3，Chrome）

环境：macOS，SDK 11.0.100（另用临时 `global.json` 验证 SDK 10.0.100），真实 Chrome `HeadlessChrome/159.0.0.0`，共享测试锁内运行，产物与临时目录均为独立随机端口/专用 profile，结束后清理。

同步基线：最新 `master` 为 `d9333acb3927337f65d713350c6077b14dfdb1a0`；原源 `feat/wasm-playground` 提交 `1a6832762` 对共同祖先 `f23e5b5a` 的 diff 为 54 个路径（`input-wasm.patch`，SHA-256 `d4b4fe6eb873ce3de6d808a4420137fe4430425c07fe1220a8706adb40bd43cb`），同步后初始 index tree 为 `8db31a9cbba612cf601747d871edc22d8276225d`。已核对当前 54 个路径与原源 diff 列表完全一致，`git diff --cached --check` 通过，无未暂存/未跟踪改动。临时证据（命令日志、TRX、截图）保存在 `wasm-p03-closeout-1856/evidence/`。

| 命令 | 退出码 | 结果 |
|---|---:|---|
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Playground" --logger "trx;LogFileName=.../playground-only.trx"` | 0 | 168/168 通过，0 失败 0 跳过；TRX 见 evidence |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Playground|FullyQualifiedName~Architecture" --logger "trx;LogFileName=.../playground-architecture.trx"` | 0 | 245/245 通过，0 失败 0 跳过（Playground 命名空间 166，Architecture 命名空间 79）；TRX 见 evidence |
| `python3 tools/publish_playground.py --output <临时目录>` | 0 | npm ci/build 通过；`_framework` Brotli **5.74 MB**（上限 6 MB，A7） |
| `python3 tests/Tools/playground_browser_test.py --site <临时目录>/wwwroot --timeout 180` | 0 | `HeadlessChrome/159.0.0.0`，**101/101** 通过 |
| `python3 tools/dev_check.py` | 0 | 布局门禁通过（0 条存量债务，134 个 >600 行文件在基线内）；全解决方案 Debug 增量编译 0 警告 0 错误；Architecture 79/79；相对 `d9333acb` 无影响契约的改动 |

- **浏览器短测覆盖（A1–A10 可追溯部分）**：39 个同步语料逐字节一致与 13 个 async/线程语料执行前拒绝（A1/A2）；死循环期间定时器最长 27 ms，停止到再次运行完成 146 ms（A3）；运行时错误行列号与错误标注、输入逐行读取、模块与平台限制提示（A5、R3、R5、R9）；无限输出达到 1 MB 与 500 ms 超时后均可再次运行（A6）；主线程四脚本 `main.js`/`editor.js`/`session.js`/`share.js` 加载失败提示并重试恢复，及 `dotnet.js`/`dotnet.native`/`Old8Lang.Runtime`/`worker.js` 真实资源 503/加载失败重试（A8）；分享中文/换行/引号/emoji、打开不自动运行、输出 HTML 纯文本、损坏/超限/未知版本提示（A9）；8 个示例与页面交互测试。日志见 `playground-browser-chrome.log`；页面截图见 `playground-chrome.png`（截取时页面显示“正在加载运行环境…”，浏览器测试日志证明就绪后全部用例通过）。
- **FIX-06**：上述四条命令均已运行并记录（通过）。**FIX-07**：独立审核仍未完成，保持未勾选。**FIX-09**：用户仍未确认，不代为接受；`design.md §4` 的同名成员已知限制（包括 `[1, 2].AsAsync(...[])` 展开写法漏判，以及 `catch` 可吞平台限制错误）保持不变。**（2026-12-28 后续复核已按用户决定拒绝漏检并改用接收者分析，且修复大小写与线程入口绕过；以文末最新节为准。）**
- **SDK 10.0.100 CA1708 仍存在**：用临时目录 `global.json` 固定 `10.0.100`、隔离 `--artifacts-path` 构建 `Old8Lang.Runtime/Old8Lang.Runtime.csproj -c Release`，退出码 1，0 警告 **3 错误**，均 CA1708：`Execution/ClassSyntaxRuntimeFactory.cs(106,21)`、`Execution/RuntimeValues/GeneratorExecutionExtensions.cs(12,21)`、`AST/Expression/ValueFunctions/AnyValueFuncStatic.cs(12,21)`。CI 配置使用 SDK 10.0.100，此门禁仍会挡住 CI；本轮未关闭分析器、未弱化警告、未修改 Runtime 或其他后端绕过，仅报告。日志见 `ca1708-sdk10-runtime.log`。
- **未验证/范围外**：Firefox/Safari 未配置、未安装、未验证（P2-16/P5 未做）；未运行重型全量默认测试档/长性能；A4 递归保护属 P4 未实现（当前深递归用例记录为运行时 `crashed` 后自动恢复，不是 `RECURSION_ERROR`）；P6 托管部署与正式云验收未做，需独立审核后另行授权。

## 2026-12-25 限定修复复测（P0–P3，Chrome）

范围仅限 `Old8Lang.Playground.Core`、`apps/Old8Lang.Playground/wwwroot`、Playground 专项测试、浏览器测试、`tools/publish_playground.py` 及本方案 spec/task/test/design。未改 Runtime、VM/JIT、SDK、警告、CI、门禁/基线或其它浏览器；所有命令均在指定共享锁命令内运行，临时发布目录为独立随机临时目录，Chrome 使用隔离 profile 与随机端口并在结束时清理。证据在 `wasm-p03-repair-2025/evidence/`。

| 命令 | 退出码 | 结果 |
|---|---:|---|
| 修复前 `dotnet test tests/Old8Lang.Tests.Integration --filter "FullyQualifiedName~PlaygroundPreflightTests"` | 1 | 88 个中 **5 失败**（4 个后置赋值 `try/catch` 反例 + 1 个不可达/未执行函数反例，均为预检误放行） |
| 修复后同过滤 | 0 | **88/88** 通过（新增 4 个后置/不可达反例、4 个合法早先赋值正例、3 个 FIX-09 边界回归） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Playground" --logger trx` | 0 | **180/180** 通过，0 失败 0 跳过；TRX 见 evidence |
| 同上过滤 `Playground|Architecture` | 0 | **257/257** 通过，0 失败 0 跳过（Playground 过滤 180 含 `Architecture.PlaygroundBoundaryTests` 2 个，合并后共 257；dev_check 单跑 Architecture 为 79/79）；TRX 见 evidence |
| 修复前浏览器测试（同一新 harness，旧 `session.js`/`main.js`/`index.html`） | 1 | **104/111**，7 失败：空闲就绪 `onerror` 多发送结束事件、示例目录 503/malformed/invalid-entry/empty 提示为空、object 导致 `started` 超时、慢加载 `moduleLoaded` 超时 |
| `python3 tools/publish_playground.py --output <独立新临时目录>` | 0 | npm ci/build 与 `dotnet publish` 通过（同一脚本再次发布覆盖已验证暂存替换）；`_framework` Brotli **5.75 MB** ≤ 6 MB，递归统计 `.br` |
| `python3 tests/Tools/playground_browser_test.py --site <临时站点>/wwwroot --timeout 180` | 0 | `HeadlessChrome/159.0.0.0`，**111/111** 通过（新增 fake worker 三状态/超时重试、示例目录五种失败/慢加载错误注入、示例读取失败恢复、503 注入 `finally` 清理） |
| `python3 tools/dev_check.py` | 0 | 布局门禁通过；全解决方案 Debug 增量编译 0 警告 0 错误；Architecture 79/79；无受影响契约 |

**修复内容**

- `BytecodePreflight` 不再把全程序 `StoreGlobal` 当作已声明全局。仅编译期函数/类/导入名、捕获变量，以及同一函数内支配调用点的更早 `StoreGlobal`（CFG 含条件分支与异常处理边，含 `del` 则拒绝）放行；后置、不可达、其它函数与无法证明分支保守拒绝。`Call` 仅带非负函数索引（3 项无命名参数 / 5 项有命名参数）视为已绑定用户函数；`CallNative` 无函数索引；`NewObject` 按类名处理。已限制：不实现跨函数数据流。
- `session.js` 就绪空闲时 `worker.onerror` 仅静默重建，不发 `onEnd`；`loading` 仍进入 `load-failed`，`running` 仍 `crashed` 并重建；旧 Worker 事件按当前 Worker 身份丢弃。`main.js` 加载状态统一显示“正在加载运行环境…”，不再被旧 `lastEnding` 覆盖。
- `main.js`/`index.html`：示例目录检查 `response.ok`、合法 JSON 数组、非空 `file`（安全 `.old8` 文件名）、`title` 与可选 `input` 字符串；HTTP 非 2xx、malformed、非数组、无效元素、空集合、示例读取失败均给出明确提示，核心编辑/运行仍可用，慢加载期间任意 `error` 事件不再永久禁用运行。失败注入在 `finally` 清理。
- 测试/脚本：加载超时重试改为 fake worker 真断言成功；资源 503 用例补 `finally`；`playground_browser_test.py` 等待超时先 `kill`，再关闭站点与连接；`publish_playground.py` 先发布到同父目录暂存目录，体积检查通过后替换，失败保留旧产物，并递归统计 `_framework` 下 `.br`。

**FIX-09 仍未确认**：新增 `KnownLimitation_Fix09_UserSameNameMember_IsStillAcceptedByPreflight` 仅锁定当前边界，不代表接受。实测：类方法声明 `AsAsync` 后函数参数调用 `items.AsAsync()` 预检仍放行（桌面 `Succeeded`）；`SetField` 写入 `AsAsync` 后同样放行（桌面 `Failed`，诊断非 `PLAYGROUND_UNSUPPORTED`）；类声明 `AsAsync` 后 `[1, 2].AsAsync(...[])` 预检仍放行（桌面 `Succeeded`）。未改编译器/VM，不宣称已修复。**（已被 2026-12-28 后续复核取代。）**

**未验证/保留阻塞**：SDK 10.0.100 的 3 处 CA1708 按授权要求未重跑、未绕过，CI 阻塞仍保留；FIX-07 独立审核未通过；FIX-09 用户未确认；P2-16 Firefox/Safari、P4 递归保护、P5 文档/全量签收、P6 托管部署与正式云验收未做；未跑全量默认测试档或重型性能。就绪页面截图见 `playground-chrome.png`，`screenshot.log` 记录 `ready_state={ready:true,status:"就绪"}`、隔离 profile 与随机端口，Chrome 与临时站点已清理。

## 2026-12-28 主线复核与递归保护

本轮在主工作树 master 从 `4e83b6144` 开始，期间主线另有 IL 工具修复。P4 提交为 `2a2ee8832` 和 `3755c1b19`。使用 macOS arm64、.NET 10 运行时和 SDK 11.0.100。以本节更新前文的旧结论。

### 复现与复测

- 先执行 `dotnet test tests/Old8Lang.Tests.Backends -c Release --filter FullyQualifiedName~VmRecursionTests`，未保护的子进程出现 Stack overflow。只在入口检查仍可能在逐层重新抛出异常时栈溢出，尤其是 Map 回调。让没有处理器的帧和实例回调直接传播语言错误，清理工作保留在 finally 中。
- 复核 ExecuteFrame、InvokeCompiledPrepared、编译循环入口和通过 CallFunctionObject 再入 VM 的路径。循环替换复用已有帧。子进程在 8 MiB 栈上检查 Off、Eager、Adaptive 三种策略下的有限递归、函数、方法、互递归、回调及 catch 后继续执行。Debug 和 Release 均通过。最终 `dotnet test tests/Old8Lang.Tests.Backends -c Release --filter FullyQualifiedName~VirtualMachine.Optimization` 所在组通过 207 项，含递归用例。
- Release CLI 默认策略运行带 int 注解的非尾递归，5000 层输出 5000。测试档记录 `20261228T060043Z-f985e1e6` 的 CMD-023-RECURSION 在解释、VM 和字节码往返均通过，IL 仍是 KnownFailure。已取消 VM 等待登记，保留 IL 缺陷。
- P4-05 对照使用同一份 Release CLI，在两个临时目录仅替换 VM 程序集，基线为改动前保存的本机 DLL。循环 4000 次调用深度 500 的 int 函数，每轮交换先后顺序，取 12 轮 VM Execution Time 中位数。逐调用探测的首轮为 299.2 / 347.9 ms。加线程内栈位置复用后基线 375.1 ms（307.7～592.9），候选 384.8 ms（326.1～488.4），差约 2.6%。机器上同时有多组测试，结果仅作本地回归观察。
- `dotnet test tests/Old8Lang.Tests.Integration -c Release --filter FullyQualifiedName~Playground` 通过 312 项。FIX-09 的三个旧反例已由主线的接收者分析拒绝。用户明确不接受漏检，另见[分派核验任务](../2026-12-28-Playground同名分派核验/task.md)。
- 临时目录使用 global.json 固定 10.0.100 并通过 `dotnet --version` 确认，`dotnet build <仓库>/Old8Lang.Runtime/Old8Lang.Runtime.csproj -c Release --artifacts-path <临时目录>/out` 成功，0 警告、0 错误。未禁用分析器。前文 CA1708 未复现。

### 浏览器

运行 `python3 tools/publish_playground.py` 和 `python3 tests/Tools/playground_browser_test.py --timeout 180`。Chrome 159 最终 116/116，Brotli 5.77 MB。另用相同的本地 Site 和 harness.html 在 Safari 27.2、Firefox 162.0.2 分别回传 116/116。后两者运行于桌面 JIT 探针优化之前，优化后重新发布并复测 Chrome，Safari 手动打开最终站点点击运行，193 ms 输出“你好，Old8Lang！”。

Safari 后台标签页可能暂停动画帧，结束时同步刷出最后一批输出后通过。Firefox 对合成粘贴事件的处理不同，测试显式提供 DataTransfer 后通过。机器繁忙时 Firefox 有一次超时重建后的 500 ms 测试失败，原阈值复跑通过。Firefox 首次交互启动需用户接受使用条款，未代为接受，手动签收保留。Safari 运行极端循环测试后观察到 WebContent 持续占用 CPU，关闭测试页后结束。不能仅凭重建成功断言旧 Worker 已在所有平台立即释放，发布前需复核。

### A1～A10

| 编号 | 结论 |
|---|---|
| A1、A2 | 39 个同步语料输出相符，13 个异步或线程语料被拦截，另核对同名调用的拒绝和同步正例 |
| A3 | 最终 Chrome 停止后 185 ms 再次运行完成，页面计时器最长间隔 26 ms |
| A4 | 四类递归均要求正常返回 RECURSION_ERROR，捕获后可继续运行，五种情形均重建且随后递归 100 层成功 |
| A5 | Playground 集成位置对照测试通过 |
| A6 | 超时、输出上限和十万行输出通过 |
| A7 | 本地发布 `_framework` Brotli 5.77 MB ≤ 6 MB；GitHub Pages 线上首次加载 gzip 7.07 MB ≤ 7.5 MB（见 P6 在线验收） |
| A8 | 启动文件加载失败、超时、重试与示例目录异常通过 |
| A9 | 含中文、引号及换行的分享往返、无自动运行及纯文本输出通过 |
| A10 | 通过：`dev_check.py` 通过；标准默认档 7 项全部通过，13007/13007，0 失败 0 跳过（见 [A10 收口](#2026-12-28-a10-收口)） |

### 门禁记录

首轮默认档前置脚本漏登记 IL P5 测试，主线 `f6e99b5f1` 修复后重跑。首轮 `python3 tools/dev_check.py` 布局、构建和 Architecture 79/79 通过，契约 3942/3945。CMD-024-INFO 和 CMD-024-FIELD 已恢复，CMD-049 仍登记为缺陷。API-MOD-272-boundary 在四模式各超时 60 秒，另有两条 SCOPE 异步场景缺少证据。非本任务问题见 [Todo](../../changes/Todo.md)。

## 2026-12-28 第二轮独立审核修复与复测

首轮独立审核指出两处发布阻塞项：VM 全局函数注册表不区分大小写而预检表区分大小写；VM 递归保护在生成器、带异常表的帧、扩展方法/属性访问器、`defer` 清理和逐层 `catch` 重抛时仍可能栈溢出。本轮修复如下：

- FIX-09：受限全局函数名改按不区分大小写匹配，并拦截 `Thread.*`、`Sleep`、`GetCurrentThreadId`；`extension object` 回退按 VM 真实分派处理。复审指出参数类型注解在 VM 回调/可调用字段/运算符重载入口未校验，可作为绕过；因此预检不把参数类型注解当作接收者依据，形参按未知接收者保守分析，VM 回调入口校验缺口登记到 [Todo](../../changes/Todo.md)。
- VM 递归保护：在运行时探测之上预留 128 KB 栈余量；递归错误仅由有匹配语言 `catch` 的帧接管，其余帧直接传播，并在 `ExecuteFrame`/生成器 `finally` 中执行语言 finally 与 `defer`；`ExecuteFunction` 改为 `finally` 清理；`ResumeGenerator`、`ResumeAsyncGenerator`、`AbortSuspendedGenerator` 补栈检查；回跳额度在 `finally` 中合并。新增/扩展测试覆盖函数、方法、互递归、回调、`try/catch`、`try/finally`、`using`、`defer`、生成器、扩展方法、属性访问器、递归错误后继续执行以及 Worker 重建。

### 复测命令与结果

| 命令 | 结果 |
|---|---|
| `python3 tools/dev_check.py --fast` | 布局门禁通过（0 条存量债务） |
| `dotnet build Old8Lang.slnx -c Release` | 0 警告、0 错误 |
| `dotnet test tests/Old8Lang.Tests.Integration -c Release --filter FullyQualifiedName~Playground` | **347/347** 通过（含 5 个 `PlaygroundRecursionTests`） |
| `dotnet test tests/Old8Lang.Tests.Backends -c Release --filter FullyQualifiedName~VirtualMachine.Optimization` | **207/207** 通过（含 `VmRecursionTests`） |
| `python3 tools/publish_playground.py` | 成功，`_framework` Brotli **5.77 MB** |
| `python3 tests/Tools/playground_browser_test.py --timeout 240` | Chrome 159 **117/117** 通过 |
| Safari 27.2 harness | **117/117** 通过 |
| CLI 递归复现 | `try/catch` 无关帧、`try/finally`、`using`、`defer`、扩展方法、属性 getter/setter、生成器均返回可捕获 `RECURSION_ERROR`，清理计数均增长，无栈溢出。清理中抛出的 `ValueError`、`using` dispose 抛错、生成器 finally 抛错、热路径运算符重载位于 `try/finally`/`using` 内、`defer`/`Dict.Map` 吞掉递归错误后的后续 dispose 计数、typed catch 不匹配、3500 层挂起生成器链释放均通过 |
| 桌面 5000 层默认 JIT | 带 `int` 注记的非尾递归输出 `5000`；`VmRecursionTests` 在 Eager 断言 5000 层、Off/Adaptive 断言 100 层（未命中 JIT 的写法约 700 层返回 `RECURSION_ERROR`，不终止进程） |

独立复审：FIX-09 已签收；VM 递归保护的后续复审确认清理语义正确并签收，最终门禁结果见 [A10 收口](#2026-12-28-a10-收口)。

## 2026-12-28 后续独立复审修复与复测

第二轮修复后独立复审继续发现递归清理的边界缺陷，逐项修复：

- 清理期间挂起外层 `RecursionUnwindContext`（含触发错误身份与待替换异常），`ExecuteRecursionFinallysSafely`、`ExecuteDefers`、`HandleException` 执行 finally 时都隔离清理上下文并保持栈预留；清理里的普通异常、嵌套 `RecursionError`、`catch` 和 `defer` 不再清除外层展开或误消费 pending 替换异常。
- 每个 finally 候选独立捕获清理异常后继续执行外层 finally；后执行的外层清理异常覆盖内层；热路径只在递归错误真正向外传播时同步实际指令位置，不覆盖已命中的 `catch` 入口；异常分发期间已执行的 finally 会合并进记录，避免 `ExecuteFrame` finally 重跑。
- 生成器枚举器改为显式 `RawEnumerator`/`ValueEnumerator`（暴露所属生成器）；深层挂起链按帧内活动子枚举器深度优先收集，以显式栈由内到外迭代释放；清理顺序与解释器一致，父生成器清理异常覆盖子错误；释放阶段递归错误保留展开上下文，使外层 finally 仍执行。`CloseAsyncGenerator` 同样做上下文隔离。
- 异常分发阶段 `ExecuteFinallyBlockDuringDispatch` 捕获清理异常时恢复 `frame.IP` 与 `frame.InlineFinallyExceptionIP`；跳转到本帧 catch 时清除残留内联异常游标，避免 catch 内再次抛错重入同一 `try` 的兄弟 catch。
- 回归用例覆盖：清理函数内捕获普通异常和嵌套递归错误、pending 清理异常不被消费、外层 `catch` + 内层 finally 调用 helper、内层 finally 直接 `throw` 时外层 finally 只执行一次、`using.dispose` 抛错后同帧外层 finally、异常分发 finally 清理异常被同帧 catch 后再次 `throw`、嵌套生成器顺序与多错误优先级、释放阶段递归错误后外层 finally、3500 层生成器释放。

### 复测命令与结果

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Integration -c Release --filter FullyQualifiedName~Playground` | **352/352** 通过（含 10 个 `PlaygroundRecursionTests`） |
| `dotnet test tests/Old8Lang.Tests.Backends -c Release --filter FullyQualifiedName~VirtualMachine.Optimization` | **207/207** 通过（`VmRecursionTests` 扩充上述清理重入、顺序与错误优先级场景） |
| `python3 tools/publish_playground.py` | 成功，`_framework` Brotli **5.77 MB** |
| `python3 tests/Tools/playground_browser_test.py --timeout 240` | Chrome 159 **117/117** 通过 |
| Safari 27.2 harness | **117/117** 通过 |
| `python3 tests/Tools/check_layout.py` | 通过（0 条已登记存量债务） |
| CLI 复现 | helper 普通异常/嵌套递归异常、pending 替换、内层 finally 直接 `throw`、`using.dispose` 抛错、生成器顺序/多错误优先级/释放递归错误、3500 层释放均与解释器或预期一致 |

独立复审：**已签收**（2026-12-28，提交 `964d8a272`）。审核确认 FIX-07 的 VM 递归保护部分与 FIX-09 完成独立审核。当时全量 `dev_check.py` 与默认档仍有既有失败或超时；后续清理与最终通过记录见 [A10 收口](#2026-12-28-a10-收口)。

### GitHub Pages 在线验收（P6）

- **托管配置**：已启用仓库 Pages（`build_type=workflow`），工作流 `.github/workflows/pages.yml` 在 `master` 推送时构建并部署；运行 `52258425445`（提交 `1169afb16`）构建 1m37s、部署 8s 成功。线上地址：<https://lijiajunply.github.io/Old8Lang/>。
- **P6-01（真实传输）**：GitHub Pages 只提供 gzip，不提供预压缩 Brotli。线上首次加载的 `_framework` 共 88 个请求，全部 `content-encoding: gzip`，传输 **7,069,883 字节（约 7.07 MB）**；A7 已调整为“发布产物 Brotli ≤6 MB（构建门禁）+ 线上 gzip ≤7.5 MB”，见 [spec.md](spec.md) 与 [design.md](design.md)。
- **P6-03（线上功能）**：Chrome 159 打开线上页面，就绪后选择示例运行输出逐字节一致（`你好，Old8Lang！ / 明年是 2027 年 / 19.90`）；运行死循环后点击停止 39.4 ms 恢复按钮，改为 `PrintLine("after-stop")` 再次运行完成 71 ms；点击分享生成含代码的 `#` 链接，新页面打开后编辑器恢复代码且输出为空、未自动运行。
- **P6-04（真实网络加载时间）**：禁用缓存的首次冷加载到“就绪” **4.07 s**（DOM 1.40 s）；CDN 预热后新页面冷缓存 **0.88 s**；同上下文缓存再加载 **0.23 s**。网络记录见本次在线验收日志（88 个 `_framework` gzip 请求，7.07 MB）。
- **2026-12-28 收口部署复验**：提交 `94c1503a7` 触发 Pages 工作流 `52287256496` 成功（`Publish Playground` 与部署均通过）；GitHub Pages `last-modified` 更新为 `2026-12-28 11:41:41 GMT`，线上 `main.js` 已包含本轮 `flushOutput` 空 `pending` 短路。无缓存冷加载到“就绪” **5.89 s**（DOM 1.98 s），88 个 `_framework` 请求全部 gzip，共 **7,074,005 字节（约 7.07 MB，≤7.5 MB）**；新上下文预热 **1.18 s**（DOM 0.42 s），同上下文缓存再加载 **0.13 s**（DOM 0.01 s）。
- **Firefox / Safari 复验**：2026-12-28 已补测完成，见下节 [2026-12-28 Firefox / Safari 复验](#2026-12-28-firefox--safari-复验)。macOS 27 上 Playwright Firefox 需设置隔离的 `CFFIXED_USER_HOME` 规避系统对默认 app-data 目录的 TCC 拒绝；此前记录的环境阻塞已不再阻塞验收。

## 2026-12-28 A10 收口

为完成 A10，本轮清理了默认门禁与 `dev_check.py` 的既有失败，并补齐此前遗漏的回归项：

- **CMD-049（CMD-024-INFO/FIELD）**：IL 模式已返回调用点行 2，移除 `AdjudicatedResourceTests` 与 `tests/Catalog/known-defects.json` 中 CMD-049 的 IL 登记；解释器行号缺陷仍按 CMD-049 登记，门禁不再出现 `KnownDefectRecovered`。
- **SCOPE 证据缺失**：`AsyncResultPropagationScopeContractTests` 不再只挂在 `Performance` 档，两个 `SYN-ERR-007-S2-SCOPE-*` 场景随默认 Conformance 档执行并写入证据。
- **模块桥接错误位置**：字节码访问导入模块时，点调用指令使用接收者起点作为调用位置，`ModuleBridgeArgumentError_ReportsCallSitePosition` 的 `-vm` 列恢复为 0，与解释器、IL 一致。
- **基准脚本清单**：`BenchmarkSourceModel` 在解析前统一换行为 LF，`ScriptRegistry` 的语法错误 oracle 改为跨平台稳定的 LF 哈希与位置，4 项 `BenchmarkScriptInventory*` / `PendingRed` 失败消除。
- **同时补齐的审阅遗留项**：
  - `PlaygroundKeywords` 过滤复合 token `KeywordType.IsNot`，不导出不存在的 `isnot`；`PlaygroundPageAssetsTests` 断言 `is`/`not` 存在且无 `isnot`。
  - `BytecodePreflight.CheckMethod` 的 `this` 回退证明只看基类自身层级，子类独有同步方法不能压掉异步方法拒绝；新增 `PlaygroundPreflightTests` 三个回归（捕获参数被闭包改写、基类注解形参传入子类后 `_add` 改写全局、仅子类存在同步方法）。
  - `DslEditorService` 的 host/watch/load 字典改用平台路径比较器并直接查找；`DslEditorServiceTests.HostLookup_AcceptsEquivalentPathCasing` 覆盖等价路径大小写。
  - `main.js` 的 `flushOutput` 在 `pending` 为空时直接返回。
- **VM 栈探针性能回退**：`HasVmStackSpace()` 增加 `[SkipLocalsInit]`，桌面非 Browser/WASI 的 `HasVmStackSpaceForCall()` 复用线程栈位置缓存，`HasCompiledCallSpace()` 补回 WASI 判断；30,000 次 `ExecuteFrame` 调用从 313 ms 降至约 95 ms。详见 [VM 验证记录 §7.10](../../changes/2026-12-22-VM自适应分层JIT与热点优化/test.md#710-2026-12-28-栈探针性能回退修复)。

### 最终验证

| 命令 | 退出码 | 结果 |
|---|---:|---|
| `python3 tools/dev_check.py` | 0 | 布局通过（0 条存量债务）；Debug 全解决方案 `-warnaserror` 0 警告 0 错误；Architecture **79/79**；受影响契约 **3947/3947** 通过，证据完整 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 0 | 标准默认档全部 7 项通过，共 **13007/13007**，0 失败 0 跳过；`conformance_report --self-test` 通过；运行目录 `tests/artifacts/20261228T112024Z-790def19` |

默认档各项目：Parser 1490/1490、Conformance 6364/6364、Runtime 464/464、Backends 2254/2254、Libraries 297/297、LanguageServer 1011/1011、Integration 1127/1127。

**范围说明**：Firefox / Safari 复验已于 2026-12-28 完成（见下节），P2-16 / P5-01 以及 A10/P5-05/P6 记录均已完成。

## 2026-12-28 Firefox / Safari 复验

在最终主线（`59488a6b8`）上补验另外两个浏览器。先执行 `python3 tools/publish_playground.py`（exit 0，`_framework` Brotli 5.77 MB）生成当前构建产物，再用同一份 Site 与 `harness.html` 运行完整 117 项，并打开线上地址 <https://lijiajunply.github.io/Old8Lang/> 运行默认示例。

| 浏览器 | 本地 harness | 线上页面 | 备注 |
|---|---|---|---|
| Safari 27.2（`Version/27.2 Safari/605.1.15`） | **117/117** | 打开页面至“就绪”，点击“运行”后状态 `运行完成，104 毫秒`，输出为 `你好，Old8Lang！ / 明年是 2027 年 / 19.90` | 无阻塞；死循环停止后再次运行 245 ms，最长定时器间隔 29 ms；十万行输出 344 条消息 |
| Firefox 146.0.1（Playwright 自带 Nightly，`rv:146.0`） | **117/117** | 线上首次就绪 1.57 s（DOM 0.46 s）；运行状态 `运行完成，989 毫秒`，输出同上；分享链接新页恢复代码且输出为空、不自动运行 | 使用隔离 `CFFIXED_USER_HOME` 空目录绕开 macOS 27 TCC 对默认 Firefox app-data 目录的拒绝；headed 模式运行同样通过（`运行完成，411 毫秒`）；死循环停止后再次运行 776 ms，最长定时器间隔 31 ms；十万行输出 345 条消息 |

备注：macOS 27 上直接以命令行或 Playwright 启动 Playwright Firefox 时，因 `~/Library/Application Support/Firefox` 受 TCC 保护出现 `sandbox_extension_issue_file_to_process ... Operation not permitted` 并挂起；给进程设置指向空目录的 `CFFIXED_USER_HOME` 后启动、页面加载和运行均正常。Safari 的“Allow remote automation”未开启，因此通过 `open -a Safari` 打开本地 harness 与线上页面，并在真实窗口点击运行（未修改系统设置）。
