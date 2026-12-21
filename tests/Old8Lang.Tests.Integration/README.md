# Old8Lang.Tests.Integration

职责：CLI、项目系统、程序集边界（`Architecture/`）与测试工具自测。

禁止事项：

- 把语言行为契约放这里；属于 Conformance。
- 依赖未声明的外部服务；环境依赖走 `tests/Tools/prepare.py` 与 `tests/Catalog/environment-contracts.json`。
- 在边界测试里按文件名字符串放行；必须基于项目引用与源码扫描规则。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"
```
