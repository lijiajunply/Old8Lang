# Old8Lang.Tests.LanguageServer

职责：LSP 协议端到端与文档状态。

禁止事项：

- 重复语言解析/语义测试；解析细节属于 Parser，运行行为属于 Conformance。
- 依赖真实编辑器进程；使用语言服务器测试宿主与内存管道。

运行：

```bash
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj
```
