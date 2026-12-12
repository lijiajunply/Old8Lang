# Old8Lang.Tests.Parser

职责：词法、预处理、语法、AST 结构与语法诊断。只引用 `Old8Lang.Core` 与 `Old8Lang.Syntax`。

禁止事项：

- 引用任何执行后端、Hosting、官方模块或扩展库；需要运行语义的测试放 Conformance 或 Backends。
- 用 `LangInterpreter` 驱动解析；使用项目内的 `ParserTestHost` / `LangParser`。
- 只断言 `NotNull` 的弱语法断言；必须给出 AST 形状、位置或诊断内容。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj
```

语料位于 `tests/TestFiles/Parser/Syntax/`。
