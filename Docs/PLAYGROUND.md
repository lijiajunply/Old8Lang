# 浏览器 Playground

在编辑器中选择示例或输入单文件代码，点击“运行”。程序在浏览器的 Web Worker 中用 VM 执行。运行前可在输入框逐行准备 `Input()` 和 `ReadLine()` 的内容。点击“停止”会终止当前 Worker，重新就绪后可再次运行。错误面板显示错误码和位置。

“分享”将压缩源码放进网址的 `#` 片段。打开链接只载入源码，运行前请先检查内容。任何拿到链接的人都能读到代码，请勿分享密钥等敏感信息。

## 支持范围

- 可导入 Math、Time、Regex、Csv、Scope、TemplateEngine 和 Crypto（哈希、HMAC、Base64）。
- 首版仅支持同步程序。异步、线程（含 `Thread.*` 与 `Sleep`）、多文件导入、extern、native、文件系统、网络和 GUI 不可用。
- 源码上限为 UTF-8 的 100 KB。单次运行最多 30 秒，输出最多 1,048,576 个 UTF-16 代码单元。
- 递归深度取决于可用栈空间。遇到 `RECURSION_ERROR` 时请检查终止条件或改用循环。即使程序捕获了该错误，结束后页面也会重新加载运行环境。

## 本地发布和测试

在仓库根目录准备 .NET SDK、Node.js 与 npm、Python 3 和 Chrome。发布脚本安装锁定的编辑器依赖，构建 CodeMirror 并发布静态站点。若 `_framework` 中 Brotli 文件合计超过 6,000,000 字节，发布失败。

```sh
python3 tools/publish_playground.py
python3 tests/Tools/playground_browser_test.py --timeout 180
dotnet test tests/Old8Lang.Tests.Integration --filter FullyQualifiedName~Playground
dotnet test tests/Old8Lang.Tests.Backends -c Release --filter FullyQualifiedName~VmRecursionTests
python3 -m http.server 8080 --bind 127.0.0.1 --directory tests/artifacts/playground/wwwroot
```

访问 [本地站点](http://127.0.0.1:8080/)。静态托管需完整保留 `wwwroot` 的内容和 `_framework` 目录，正确返回 JavaScript 和 WebAssembly 的 MIME 类型。发布体积检查只统计预压缩文件，实际传输大小需核对服务器响应。
