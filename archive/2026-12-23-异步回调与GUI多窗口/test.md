# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

实测结果见 [§4](#4-实测记录)。

## 1. 已完成的实测

2026-12-23，macOS，现有 Debug 构建。

### 异步函数会并行

三个异步函数各自对同一全局变量加 6000 次，中间等待一次，正确结果为 18000。每种模式运行三次：

| 模式 | 结果 |
|---|---|
| 解释 | 15825、15812、16058 |
| IL | 15889、15175、18000 |
| VM | 15153、13152、12798 |

### 当前的回调限制

| 操作 | 解释 | IL | VM |
|---|---|---|---|
| 注册异步路由 | 报错 | 不报错，请求时 500 | 报错 |
| 同步处理器中用 `.Result` 等待 | 正常 | 正常 | 正常 |
| `Gui.Button` 传异步函数 | 报错 | 报错 | 报错 |

后台写状态会关闭窗口、关闭任一窗口会退出应用，这两点来自阅读代码，没有打开真实窗口验证。

## 2. 待执行的用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | P0 压力测试 | Backends，标 `Performance` | — |
| T02 | `InvokeAsync`：参数、返回值、原始错误、同步函数返回任务 | Backends，三模式 | A1 |
| T03 | 异步处理器和中间件：字符串、JSON、自定义响应、抛错 | Conformance | A1 |
| T04 | 同时发送 20 个请求，记录进入与离开，断言没有重叠 | Integration | A2 |
| T05 | 处理中停止、处理器内停止、永不结束的任务，端口可重新绑定 | Integration | A3 |
| T06 | 异步按钮执行中触发其他事件、重复点击 | Libraries `Gui/`、Conformance | A4 |
| T07 | 后台写状态：立即可读、多次写入合并、刷新线程正确、关闭后忽略 | Libraries `Gui/` | A5 |
| T08 | 等待前、等待后抛错，关闭后抛错 | Conformance | A6 |
| T09 | 多窗口：打开、关闭、重复关闭、主窗口关闭、子窗口出错、渲染期间调用 | Libraries、Conformance | A7 |
| T10 | 两个窗口共享状态 | Libraries `Gui/` | A8 |
| T11 | 真实窗口：加载时可以输入、两个窗口同时刷新 | Integration `GuiRealWindowTests` | A4、A7 |
| T12 | 现有 GUI 与 Web 测试 | 全部 | A9 |

时序用例使用信号和可控队列，不用固定等待时间判断先后。

## 3. 命令

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Gui|FullyQualifiedName~WebApi|FullyQualifiedName~NativeCallback"
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj --filter "FullyQualifiedName~Gui|FullyQualifiedName~WebApi"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Gui|FullyQualifiedName~WebApi"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

## 4. 实测记录

### 全量门禁

2026-12-24，提交 `c6e69ec47`，macOS arm64，Release，`--gate pr`：8373 项全部通过。

| Parser | Conformance | Runtime | Backends | Libraries | LanguageServer | Integration |
|---|---|---|---|---|---|---|
| 1451 | 2931 | 431 | 1749 | 274 | 932 | 605 |

### 用例落点

| 用例 | 位置 |
|---|---|
| T01 | Backends `CallbackConcurrencyStressTests`，三模式各重复 3 次 |
| T03、T04、T05 | Integration `WebApiAsyncContractTests`，20 个并发请求没有重叠 |
| T06、T08、T09、T10 | Conformance `GuiAsyncAndWindowCrossModeTests` 与 `API-MOD-GUI011` 至 `013` |
| T07 | Libraries `GuiBackgroundUpdateTests`、`AvaloniaControlTests` |

### 真实窗口

三种模式都用脚本自动执行：后台写状态、后台打开子窗口、两个窗口同时刷新、关闭子窗口、子窗口出错。结果一致：主窗口渲染 4 次，子窗口 2 次，错误在 `Gui.Run` 处抛出，进程退出码为 0。
没有测试“加载时用键盘输入”，它需要系统辅助功能权限。

### 实现中发现并修复的问题

- VM 的异步函数中没有原生调用上下文，`Gui.OpenWindow` 等需要回调的方法全部报错。
- VM 的异步函数返回循环引用时栈溢出，进程崩溃。现在报可捕获的错误。

没有在 Windows 和 Linux 上验证。VM 分层 JIT 与 IL 特化合入后，需要重跑 T01。
