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
