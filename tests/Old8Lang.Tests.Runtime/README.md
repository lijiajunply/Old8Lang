# Old8Lang.Tests.Runtime

职责：运行时值、类型系统、分派、诊断与并发机制。

禁止事项：

- 引用任何执行后端、Hosting 或官方模块；需要解释器/调试器/宿主的测试放 Backends。
- 通过 `LangInterpreter` 验证语言行为；语言契约属于 Conformance。
- 为进程级状态新增跨程序集共享集合；项目内使用 `[Collection("Sequential")]`。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj
```
