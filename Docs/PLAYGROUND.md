# 浏览器 Playground

在编辑器中选择示例或输入单文件代码，点击“运行”。程序在浏览器的 Web Worker 中用真异步 VM 执行。运行前可在输入框逐行准备 `Input()` 和 `ReadLine()` 的内容。错误面板显示错误码和位置；`import "Gui"` 的窗口显示在右侧「预览（GUI）」面板中，可直接点击按钮和编辑输入控件。

“分享”将压缩源码放进网址的 `#` 片段。打开链接只载入源码，运行前请先检查内容。任何拿到链接的人都能读到代码，请勿分享密钥等敏感信息。

## 支持范围

- 可导入 Crypto（哈希、HMAC、Base64）、Csv、Gui、Math、Regex、Scope、TemplateEngine 和 Time。
- 支持安全异步原语：`async` / `await`、`Task.Delay`、`Task.FromResult`、`Task.WhenAll`、`Task.WhenAny`、`TaskCompletionSource`、`CaptureAsync` 与 `Result.CaptureAsync`。`await` 期间让出 Worker 事件循环，页面保持可操作。
- 仍在执行前拒绝：异步序列（`AsAsync`、`Buffer`、`ParallelMap`、`ForEachAsync`、`ToListAsync` 等）、`Retry` / `WithTimeout` / `Then` / `ContinueWith` 等任务组合、异步生成器、线程（`Thread.*`、`Spawn`、`Sleep`）、锁与通道阻塞等待（`Mutex`、`Semaphore`、`ChannelReceive` 等）、同步 `.Wait()` / 未完成任务 `.Result`、`extern` / `native`、多文件导入、文件系统与网络。
- GUI：`Gui.Run` 挂起脚本并显示右侧预览；关闭主窗口后脚本继续执行 `Gui.Run` 之后的语句。`Gui.OpenWindow` 可打开多个窗口并在预览中切换。首个窗口挂载后暂停 30 秒运行超时计时器，点击“停止”或关闭窗口后恢复。运行按钮在预览期间显示为“停止”：点击后先请求 Worker 优雅取消并关闭 GUI 会话，若 1 秒内没有响应再终止并重建 Worker。
- 源码上限为 UTF-8 的 100 KB。非交互单次运行最多 30 秒（交互预览期间暂停计时），输出最多 1,048,576 个 UTF-16 代码单元。
- 递归深度取决于可用栈空间。遇到 `RECURSION_ERROR` 时请检查终止条件或改用循环。即使程序捕获了该错误，结束后页面也会重新加载运行环境。

## 本地发布和测试

在仓库根目录准备 .NET SDK、Node.js 与 npm、Python 3 和 Chrome。发布脚本安装锁定的编辑器依赖，构建 CodeMirror 并发布静态站点。若 `_framework` 中预压缩 Brotli 文件合计超过 6,000,000 字节，发布失败。

```sh
python3 tools/publish_playground.py
python3 tests/Tools/playground_browser_test.py --timeout 180
dotnet test tests/Old8Lang.Tests.Integration --filter FullyQualifiedName~Playground
dotnet test tests/Old8Lang.Tests.Backends -c Release --filter FullyQualifiedName~VmRecursionTests
python3 -m http.server 8080 --bind 127.0.0.1 --directory tests/artifacts/playground/wwwroot
```

访问 [本地站点](http://127.0.0.1:8080/)。静态托管需完整保留 `wwwroot` 的内容和 `_framework` 目录，正确返回 JavaScript 和 WebAssembly 的 MIME 类型。发布体积检查只统计预压缩文件，实际传输大小需核对服务器响应。
