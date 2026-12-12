# tests/

七个可发现 xUnit 测试项目、一个非测试工具库，以及运行器、资源、清单与环境定义。

| 路径 | 职责 |
|------|------|
| `Old8Lang.Tests.Parser/` | 词法、预处理、语法、AST 与语法诊断 |
| `Old8Lang.Tests.Conformance/` | 三模式共享契约、Api 语言绑定、组合与文件桥接 |
| `Old8Lang.Tests.Runtime/` | 运行时值、类型系统、分派、诊断与并发机制 |
| `Old8Lang.Tests.Backends/` | 解释 / IL / 字节码后端的专属机制与现场验证 |
| `Old8Lang.Tests.Libraries/` | 库的直接 C# 能力 |
| `Old8Lang.Tests.LanguageServer/` | LSP 协议端到端与文档状态 |
| `Old8Lang.Tests.Integration/` | CLI、项目系统、程序集边界与测试工具自测 |
| `Old8Lang.Tests.Shared/` | 非测试工具库（IO、进程、配置、产物），禁止导入测试 SDK |
| `TestFiles/` | `.old8` 与静态测试资源，按用途分组 |
| `Catalog/` | 项目、布局、已知缺陷、环境与语法/API 清单 |
| `RunSettings/` | 默认、环境、性能、扩展四档 runsettings |
| `Tools/` | 统一运行器、布局/资源/结果校验与环境准备脚本 |
| `Environment/` | 显式环境依赖的 Compose 定义与准备/清理脚本 |

统一入口：

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

约定与门禁细节见 [TESTING_GUIDE](../Docs/TESTING_GUIDE.md)。
