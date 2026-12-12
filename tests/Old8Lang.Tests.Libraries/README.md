# Old8Lang.Tests.Libraries

职责：标准库与扩展库的直接 C# 能力（算法、边界、选项与异常）。

禁止事项：

- 引用执行后端、Hosting 或官方模块；语言可调用性放 Conformance/Api。
- 用 mock 冒充 MQTT、数据库等真实服务；环境依赖走 `tests/Catalog/environment-contracts.json`。
- 把同一输入矩阵在三种模式下复制三遍。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj
```
