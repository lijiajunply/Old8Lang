# 目录与逐文件设计

本文件是已接受方向下的目标设计基线，逐文件来源仍需 P0 核验。机器可读唯一清单为 [file-inventory.json](file-inventory.json)，本表由该清单展开。此处的目标路径不代表文件已经创建。经 2026-12-12 复核，这是一份候选目标清单，尚不能证明旧测试或资源已完整覆盖：现有 742 个测试源码文件中，仅 70 个有精确来源，其余仍须 P0 补齐逐方法/断言映射。

## 计数口径

目标 tests/ 及保留 Benchmarks 的显式文件，加列外部联动编辑；不含 bin/obj/临时产物、仓库其他生产文件、规划文档本身。目录统计只含前两者的父目录。

本清单为完整初始设计，非已实施结果；未知独立行为/资源在 P0 逐方法及实际入口审计后有据增补；现状来源不是已完成替代证明。

| 项目或范围 | 文件数 | 测试源码文件数 |
|---|---:|---:|
| Backends | 43 | 36 |
| Benchmarks | 51 | 0 |
| Conformance | 173 | 144 |
| External | 12 | 0 |
| Integration | 35 | 28 |
| LanguageServer | 68 | 64 |
| Libraries | 56 | 48 |
| Parser | 71 | 66 |
| Resources | 30 | 0 |
| Runtime | 29 | 25 |
| Shared | 13 | 0 |
| Support | 31 | 0 |

清单总计 **612** 项：目标与保留文件 **600** 个、外部联动文件 **12** 个；目标目录 **200** 个。目录由显式路径去重计数，含父目录；文件数不是用例数。

| 类别 | 数量 |
|---|---:|
| benchmark | 45 |
| catalog | 12 |
| configuration | 10 |
| documentation | 15 |
| helper | 61 |
| integration-edit | 12 |
| project | 9 |
| resource | 31 |
| test | 411 |
| tool | 6 |

## 顶层布局

```text
Old8Lang/
├── tests/
│   ├── Old8Lang.Tests.Parser/
│   ├── Old8Lang.Tests.Conformance/
│   ├── Old8Lang.Tests.Runtime/
│   ├── Old8Lang.Tests.Backends/
│   ├── Old8Lang.Tests.Libraries/
│   ├── Old8Lang.Tests.LanguageServer/
│   ├── Old8Lang.Tests.Integration/
│   ├── Old8Lang.Tests.Shared/
│   ├── Catalog/
│   ├── RunSettings/
│   ├── Tools/
│   ├── Environment/
│   └── TestFiles/
└── Old8Lang.Benchmarks/
```

## 每个目录的职责

tests/ 本身集中项目、工具、环境与资源；各项目根目录放 csproj、README、必要 using，禁止放零散历史回归。配置、资源、工具目录不自动成为可发现测试项目。

- `Old8Lang.Benchmarks/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Architecture/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/CrossMode/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/Interpreter/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/Legacy/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/Parser/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/Reflection/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/VM/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/VM/Base/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/VM/Config/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/VM/Reports/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Benchmarks/VM/Suites/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Entry/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/TestData/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `Old8Lang.Benchmarks/Tools/`：保留现有基准/测量工具/固定数据分组；不承载 xUnit 功能测试。
- `tests/`：测试体系聚合根，统一配置、项目、资源和运行入口。
- `tests/Catalog/`：全体系项目、资源布局、迁移、环境和缺陷基线清单。
- `tests/Environment/`：真实专项依赖的准备、配置、探测与归属清理。
- `tests/Old8Lang.Tests.Backends/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.Backends/Compiler/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Backends/Compiler/Artifacts/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Compiler/Async/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Compiler/IlGeneration/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Compiler/Lifecycle/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Compiler/Performance/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Infrastructure/`：按后端拆分的机制夹具，不依赖 Conformance 测试程序集。
- `tests/Old8Lang.Tests.Backends/Interpreter/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Backends/Interpreter/Debugging/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Interpreter/Execution/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/Interpreter/Performance/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/Debugging/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/Lifecycle/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/`：仅保留此后端机制；程序外部结果契约迁 Conformance。
- `tests/Old8Lang.Tests.Conformance/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.Conformance/Api/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Conformance/Api/Globals/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Instances/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Conformance/Api/Instances/Collections/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Instances/String/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Instances/Values/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Crypto/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Csv/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Database/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/File/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/MachineLearning/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Math/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Net/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Regex/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Serialization/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/System/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/TemplateEngine/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Time/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/Modules/Vector/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Api/StaticClasses/`：只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。
- `tests/Old8Lang.Tests.Conformance/Catalog/`：所属项目规则与覆盖映射清单；必须指向可执行用例和观察目标。
- `tests/Old8Lang.Tests.Conformance/Combinatorial/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/`：有独立预期的高风险交互。
- `tests/Old8Lang.Tests.Conformance/Combinatorial/Pairwise/`：受约束成对组合及覆盖分母。
- `tests/Old8Lang.Tests.Conformance/Combinatorial/Properties/`：固定种子、有界输入和独立性质。
- `tests/Old8Lang.Tests.Conformance/FileBridge/`：共享文件入口的唯一行为桥接。
- `tests/Old8Lang.Tests.Conformance/FrameworkTests/`：用假适配器和少量真实路径防止测试框架误判。
- `tests/Old8Lang.Tests.Conformance/Infrastructure/`：契约设施为本项目私有，不提升到 Shared。
- `tests/Old8Lang.Tests.Conformance/Language/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Classes/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Collections/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Concurrency/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/ExceptionsResources/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Functions/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Lexical/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Operators/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/PatternsQuery/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Scope/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Conformance/Language/Types/`：语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。
- `tests/Old8Lang.Tests.Integration/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.Integration/Architecture/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.Integration/BenchmarkTools/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.Integration/Cli/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.Integration/Hosting/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.Integration/Infrastructure/`：集成领域的宿主与构建产物夹具。
- `tests/Old8Lang.Tests.Integration/Interop/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.Integration/ProjectSystem/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.Integration/TestTooling/`：架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。
- `tests/Old8Lang.Tests.LanguageServer/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.LanguageServer/Completion/`：补全上下文、特性、片段与协议；并发/压力按性能档。
- `tests/Old8Lang.Tests.LanguageServer/Completion/Context/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Completion/Core/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Completion/Features/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Completion/Integration/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Completion/Protocol/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Handlers/`：协议请求、编辑、导航、符号及可视化处理。
- `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Handlers/Symbols/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Handlers/Sync/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.LanguageServer/Infrastructure/`：所属测试项目的领域夹具；不得借此跨测试程序集复用。
- `tests/Old8Lang.Tests.LanguageServer/Integration/`：LSP 内部完整用户流程，保留在领域项目。
- `tests/Old8Lang.Tests.LanguageServer/Performance/`：LSP 产品性能与粗阈值测试。
- `tests/Old8Lang.Tests.LanguageServer/Protocol/`：真实 LSP 协议与进程通信流程。
- `tests/Old8Lang.Tests.LanguageServer/Services/`：文档、索引、符号、诊断、格式与语义服务状态。
- `tests/Old8Lang.Tests.Libraries/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.Libraries/Catalog/`：所属项目规则与覆盖映射清单；必须指向可执行用例和观察目标。
- `tests/Old8Lang.Tests.Libraries/Database/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Libraries/Database/InMemory/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Database/MySql/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Database/Orm/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Database/Postgres/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Database/Sqlite/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Infrastructure/`：库专用资源与服务协议夹具。
- `tests/Old8Lang.Tests.Libraries/MachineLearning/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Libraries/MachineLearning/Data/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/MachineLearning/Prediction/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/MachineLearning/Training/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Net/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Libraries/Net/Http/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Net/Mqtt/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Net/Tcp/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Net/WebSocket/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Serialization/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Libraries/Serialization/Factory/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Serialization/MessagePack/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Serialization/Protobuf/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/`：按领域/子特性聚合下属独立行为文件；具体职责由下表文件和叶目录确定，不按正常/错误再复制一套。
- `tests/Old8Lang.Tests.Libraries/Standard/Crypto/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/Csv/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/File/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/Math/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/Regex/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/System/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/TemplateEngine/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/Time/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Libraries/Standard/Vector/`：直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。
- `tests/Old8Lang.Tests.Parser/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.Parser/Ast/`：语法节点自身数据契约；程序集边界归 Integration。
- `tests/Old8Lang.Tests.Parser/Catalog/`：所属项目规则与覆盖映射清单；必须指向可执行用例和观察目标。
- `tests/Old8Lang.Tests.Parser/Declarations/`：声明形态与修饰符。
- `tests/Old8Lang.Tests.Parser/Diagnostics/`：解析诊断位置；渲染器算法归 Runtime。
- `tests/Old8Lang.Tests.Parser/Directives/`：文件头配置只解析，不加载后端。
- `tests/Old8Lang.Tests.Parser/Documentation/`：文档注释内容与 AST 绑定。
- `tests/Old8Lang.Tests.Parser/Expressions/`：表达式结构与优先级；不以求值结果证明解析。
- `tests/Old8Lang.Tests.Parser/Infrastructure/`：仅依赖 Core/Syntax 的解析断言辅助。
- `tests/Old8Lang.Tests.Parser/Lexing/`：词法 Token 的值、边界与位置，不执行程序。
- `tests/Old8Lang.Tests.Parser/ModulesInterop/`：导入与 extern 的解析；不连接外部资源。
- `tests/Old8Lang.Tests.Parser/Performance/`：解析器产品性能专项。
- `tests/Old8Lang.Tests.Parser/Preprocessing/`：预处理分支与原始源位置。
- `tests/Old8Lang.Tests.Parser/Statements/`：语句和目标位置的 AST 结构。
- `tests/Old8Lang.Tests.Parser/Types/`：类型的语法结构；不测试推断算法。
- `tests/Old8Lang.Tests.Runtime/`：独立职责测试项目根；依赖和执行边界见 design.md。
- `tests/Old8Lang.Tests.Runtime/Async/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Binding/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Concurrency/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Diagnostics/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Infrastructure/`：所属测试项目的领域夹具；不得借此跨测试程序集复用。
- `tests/Old8Lang.Tests.Runtime/Interop/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Observability/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Performance/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/TypeSystem/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Runtime/Values/`：共享机制单测，不启动生产后端或注册官方模块。
- `tests/Old8Lang.Tests.Shared/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/Old8Lang.Tests.Shared/Artifacts/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/Old8Lang.Tests.Shared/Configuration/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/Old8Lang.Tests.Shared/Diagnostics/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/Old8Lang.Tests.Shared/IO/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/Old8Lang.Tests.Shared/Processes/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/Old8Lang.Tests.Shared/Synchronization/`：无后端/Hosting 依赖的通用测试工具，按 IO/进程/配置/产物等技术职责组织。
- `tests/RunSettings/`：显式运行档配置，默认/环境/性能维度受统一计划约束。
- `tests/TestFiles/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Backends/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Backends/VirtualMachine/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Conformance/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Conformance/Combinations/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Conformance/Errors/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Conformance/Modules/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Conformance/Modules/data/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Conformance/Modules/lib/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Integration/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Integration/Projects/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Integration/Projects/Dependency/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Integration/Projects/Dependency/lib/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Integration/Projects/Minimal/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Interop/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Interop/JavaScript/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Interop/Native/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Interop/Python/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Libraries/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Libraries/MachineLearning/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Libraries/Serialization/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Manual/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Manual/Debugger/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Manual/Extern/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/TestFiles/Performance/`：按用途隔离的资源分组；入口和依赖由 manifest/resource-index 显式登记，不按扩展名扫描执行。
- `tests/Tools/`：跨平台统一运行与验证工具；工具行为测试归 Integration/TestTooling。

## 逐文件职责

每个测试文件都需按适用维度补正常、边界和负例；副作用必须用独立观察。表中的来源仅定位盘点范围，P0 与每批迁移仍须落实到方法/断言。辅助工具不因列入清单就需要逐实现镜像测试，优先验证会导致误判的失败路径。


### Backends

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Backends/Interpreter/Execution/VisitorStateTests.cs` | test | 解释 Visitor 状态及上下文恢复 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Execution/ScopeDerivationTests.cs` | test | 解释作用域派生与宿主目录 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Execution/CallFrameTests.cs` | test | 调用帧和解释异常现场 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Execution/GeneratorLifecycleTests.cs` | test | 解释生成器挂起、重置和释放 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Execution/ModuleLoaderTests.cs` | test | 解释模块加载器状态与缓存 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Debugging/InterpreterDebuggerTests.cs` | test | 解释器断点、步进和调试现场 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Performance/VariableLookupTests.cs` | test | 解释变量查找性能 |
| `tests/Old8Lang.Tests.Backends/Interpreter/Performance/CallAllocationTests.cs` | test | 解释调用分配和生命周期 |
| `tests/Old8Lang.Tests.Backends/Compiler/IlGeneration/IlInstructionTests.cs` | test | IL 指令生成和局部变量槽 |
| `tests/Old8Lang.Tests.Backends/Compiler/IlGeneration/IlVerificationTests.cs` | test | 生成 IL 的合法性和拒绝 |
| `tests/Old8Lang.Tests.Backends/Compiler/IlGeneration/TypedLoweringTests.cs` | test | 类型化降级与桥接形态 |
| `tests/Old8Lang.Tests.Backends/Compiler/IlGeneration/ClosureStorageTests.cs` | test | 捕获变量存储形态及优化 |
| `tests/Old8Lang.Tests.Backends/Compiler/IlGeneration/ExceptionRegionTests.cs` | test | IL 异常区域和退出结构 |
| `tests/Old8Lang.Tests.Backends/Compiler/Async/StateMachineTests.cs` | test | 异步状态机转换和恢复 |
| `tests/Old8Lang.Tests.Backends/Compiler/Async/GeneratorLoweringTests.cs` | test | IL 生成器降级状态机制 |
| `tests/Old8Lang.Tests.Backends/Compiler/Lifecycle/CompilationSessionTests.cs` | test | 编译会话缓存和可回收性 |
| `tests/Old8Lang.Tests.Backends/Compiler/Lifecycle/ConfigurationRestoreTests.cs` | test | IL 验证等全局配置恢复 |
| `tests/Old8Lang.Tests.Backends/Compiler/Artifacts/PersistentArtifactTests.cs` | test | 持久化 IL 产物与加载机制 |
| `tests/Old8Lang.Tests.Backends/Compiler/Performance/CompileChurnTests.cs` | test | 连续编译和动态程序集保持 |
| `tests/Old8Lang.Tests.Backends/Compiler/Performance/NativeBridgeAllocationTests.cs` | test | 原生桥接分配性能 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/InstructionEncodingTests.cs` | test | 指令编码与操作数边界 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/CallOperandCompatibilityTests.cs` | test | 调用操作数历史兼容 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/AsyncOperandCompatibilityTests.cs` | test | 异步操作数兼容 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/SerializationTests.cs` | test | 字节码读写和往返 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/MalformedBytecodeTests.cs` | test | 损坏字节码的拒绝 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode/OptimizerTests.cs` | test | 优化器变换和结构不变量 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/StackFrameTests.cs` | test | VM 栈、调用帧和退出状态 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/GlobalSlotTests.cs` | test | 全局槽位读写机制 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/VmValueRepresentationTests.cs` | test | VM 值表示及数值快路径 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/SchedulerStateTests.cs` | test | 调度与异步挂起恢复机制 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Debugging/VmDebuggerTests.cs` | test | VM 调试状态和变量读取 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Debugging/DapProtocolTests.cs` | test | VM DAP 协议和路径映射 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Lifecycle/ThreadReclamationTests.cs` | test | VM 线程和资源回收 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Lifecycle/VmRetentionTests.cs` | test | VM 对象根及生命周期 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VmPerformanceSmokeTests.cs` | test | 粗阈值灾难性退化保护 |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VmAllocationTests.cs` | test | VM 执行分配与吞吐测量 |
| `tests/Old8Lang.Tests.Backends/Infrastructure/InterpreterFixture.cs` | helper | 解释后端实例与调试夹具 |
| `tests/Old8Lang.Tests.Backends/Infrastructure/CompilerFixture.cs` | helper | IL 生成、验证与会话夹具 |
| `tests/Old8Lang.Tests.Backends/Infrastructure/VmFixture.cs` | helper | 字节码、VM 状态与调试夹具 |
| `tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Backends/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.Backends/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |
| `tests/Old8Lang.Tests.Backends/Infrastructure/SequentialCollection.cs` | helper | 本程序集内涉及进程级状态的可发现串行集合；不声称跨程序集互斥 |

### Benchmarks

| 路径 | 类别 | 职责 |
|---|---|---|
| `Old8Lang.Benchmarks/Architecture/ModuleRegistration.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/AstLegacyExtensions.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeBaselineRunner.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeComparisonBenchmarks.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/CrossMode/P2P3ScenarioCatalog.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/CrossMode/Phase5WorkloadRunner.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/CrossMode/Stage4CollectionScenarioCatalog.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Interpreter/InterpreterBenchmarkBase.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Interpreter/InterpreterExecutionBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Interpreter/InterpreterFunctionCallBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Interpreter/InterpreterLoopExecutionBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Interpreter/InterpreterVariableLookupBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Legacy/LegacyAdvancedPerformanceBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Parser/ParserCompilerBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Parser/ParserCoreBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Parser/ParserLargeDataPerformanceBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Parser/ParserMemoryUsageBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Parser/ParserTypeInferenceBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Reflection/ReflectionPerformanceBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/Reflection/SimpleReflectionBenchmark.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkNightlyBase.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkQuickBase.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Config/VMBenchmarkConfig.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Config/VMBenchmarkNightlyConfig.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Config/VMBenchmarkQuickConfig.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Reports/VMPerformanceReport.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMConcurrencyPerformanceBenchmarks.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMExtendedPerformanceBenchmarks.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMModePerformanceBenchmarks.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMNightlyPerformanceBenchmarks.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMQuickPerformanceBenchmarks.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj` | project | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Program.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/README.md` | documentation | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/TestData/large_script_5000.old8` | resource | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/TestData/medium_project_3000.old8` | resource | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/TestData/small_script_500.old8` | resource | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/TestData/vm_large_10000.old8` | resource | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/ClosureAppBenchmarkRunner.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/CompileChurnRunner.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/GenerateTestData.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/PerformanceMonitor.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/PerformanceValidator.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/TestDataGenerator.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/VmHotspotDiagnosticRunner.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |
| `Old8Lang.Benchmarks/Tools/VmObjectAllocationDiagnostics.cs` | benchmark | 保留基准/测量工具/固定工作负载；移除 xUnit 身份，审计独立初始化与产物路径 |

### Conformance

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Conformance/Infrastructure/OutOfProcessRoundTripHelper.cs` | helper | 子进程显式序列化、反序列化并执行 VM 字节码，区分直接执行 |
| `tests/Old8Lang.Tests.Conformance/Language/Lexical/LiteralValuesTests.cs` | test | 字面量求值的值与语言类型 |
| `tests/Old8Lang.Tests.Conformance/Language/Lexical/PreprocessorBehaviorTests.cs` | test | 预处理选中程序的可观察行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Lexical/DirectiveBehaviorTests.cs` | test | 文件头配置的公开行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Operators/NumericArithmeticTests.cs` | test | 数值运算和转换边界 |
| `tests/Old8Lang.Tests.Conformance/Language/Operators/ComparisonEqualityTests.cs` | test | 相等与比较的类型语义 |
| `tests/Old8Lang.Tests.Conformance/Language/Operators/LogicalShortCircuitTests.cs` | test | 逻辑短路的求值次数与顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/Operators/NullishSafeAccessTests.cs` | test | 空合并与安全访问的短路行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Operators/PipelineEvaluationTests.cs` | test | 管道参数与求值顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/Operators/AssignmentEvaluationTests.cs` | test | 赋值目标、求值与写回顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/CollectionValueTests.cs` | test | 集合构造、元素顺序和类型 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/CollectionAliasTests.cs` | test | 别名、复制与修改可见性 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/RangeIterationTests.cs` | test | 范围方向、端点、步长和边界 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/IndexSliceBehaviorTests.cs` | test | 索引切片的值和错误 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/SpreadEvaluationTests.cs` | test | 展开元素顺序和单次求值 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/TupleDestructuringTests.cs` | test | 元组嵌套绑定和写入行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/ObjectDestructuringTests.cs` | test | 字段读取、部分写入与单次求值 |
| `tests/Old8Lang.Tests.Conformance/Language/Collections/RestDestructuringTests.cs` | test | 剩余捕获与拷贝行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Scope/BindingLifetimeTests.cs` | test | 作用域与名称绑定生命周期 |
| `tests/Old8Lang.Tests.Conformance/Language/Scope/ShadowingTests.cs` | test | 内置及局部名称遮蔽 |
| `tests/Old8Lang.Tests.Conformance/Language/Scope/DiscardBindingTests.cs` | test | 弃元求值且不绑定 |
| `tests/Old8Lang.Tests.Conformance/Language/Scope/DeleteBindingTests.cs` | test | 删除绑定和后续访问 |
| `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/ConditionalFlowTests.cs` | test | 条件分支及未选分支副作用 |
| `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/LoopFlowTests.cs` | test | 循环次数、变量与退出状态 |
| `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/JumpUnwindTests.cs` | test | break/continue/return 的语义展开 |
| `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/SwitchDispatchTests.cs` | test | 分支选择、默认分支及求值次数 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/ParameterBindingTests.cs` | test | 位置、命名、默认和可变参数绑定 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/OverloadDispatchTests.cs` | test | 语言可观察的函数重载选择 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/HigherOrderTests.cs` | test | 函数值与高阶调用 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/ClosureCaptureTests.cs` | test | 捕获与多实例状态隔离 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/ClosureWriteBackTests.cs` | test | 外层变量写回与共享捕获 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/RecursionTests.cs` | test | 递归及间接调用结果 |
| `tests/Old8Lang.Tests.Conformance/Language/Functions/DecoratorBehaviorTests.cs` | test | 装饰器组合、顺序与副作用 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/ConstructionTests.cs` | test | 构造与初始化顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/MemberAccessTests.cs` | test | 实例/静态成员及访问控制 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/InheritanceTests.cs` | test | 继承、覆盖和动态派发 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/InterfaceContractTests.cs` | test | 接口和抽象成员公开行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/MixinCompositionTests.cs` | test | mixin 组合及冲突行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/ExtensionDispatchTests.cs` | test | 扩展成员选择与调用 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/EnumBehaviorTests.cs` | test | 枚举值、比较及显示 |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/OperatorOverloadTests.cs` | test | 运算符重载的分派行为 |
| `tests/Old8Lang.Tests.Conformance/Language/Types/AnnotationEnforcementTests.cs` | test | 类型注解的公开约束 |
| `tests/Old8Lang.Tests.Conformance/Language/Types/ConversionTests.cs` | test | 显式/隐式转换的值与拒绝 |
| `tests/Old8Lang.Tests.Conformance/Language/Types/GenericInferenceTests.cs` | test | 泛型推断的可观察结果 |
| `tests/Old8Lang.Tests.Conformance/Language/Types/GenericConstraintTests.cs` | test | 泛型约束的接受和拒绝 |
| `tests/Old8Lang.Tests.Conformance/Language/Types/NullableUnionIntersectionTests.cs` | test | nullable/union/intersection 的行为 |
| `tests/Old8Lang.Tests.Conformance/Language/PatternsQuery/MatchDispatchTests.cs` | test | 模式选择、守卫和绑定 |
| `tests/Old8Lang.Tests.Conformance/Language/PatternsQuery/NestedPatternTests.cs` | test | 嵌套模式与不匹配行为 |
| `tests/Old8Lang.Tests.Conformance/Language/PatternsQuery/QueryEvaluationTests.cs` | test | 查询过滤、连接、排序结果 |
| `tests/Old8Lang.Tests.Conformance/Language/PatternsQuery/ComprehensionEvaluationTests.cs` | test | 惰性/急切求值与过滤行为 |
| `tests/Old8Lang.Tests.Conformance/Language/ExceptionsResources/CatchRethrowTests.cs` | test | 捕获、重新抛出与错误类别 |
| `tests/Old8Lang.Tests.Conformance/Language/ExceptionsResources/FinallyOrderTests.cs` | test | 正常和跳转路径的 finally 顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/ExceptionsResources/UsingDisposalTests.cs` | test | 资源释放次数与顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/ExceptionsResources/DeferOrderTests.cs` | test | defer 栈顺序及异常交互 |
| `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/AwaitCompletionTests.cs` | test | await 完成与返回结果 |
| `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/AsyncStartOrderTests.cs` | test | 异步启动和副作用顺序 |
| `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/AsyncErrorTests.cs` | test | 异步异常传播与观察 |
| `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/GeneratorStateTests.cs` | test | 生成器顺序、重置和终止 |
| `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/AsyncSequenceTests.cs` | test | 异步流、取消与释放 |
| `tests/Old8Lang.Tests.Conformance/Language/Concurrency/SpawnCompletionTests.cs` | test | spawn 任务结果和完成条件 |
| `tests/Old8Lang.Tests.Conformance/Language/Concurrency/ChannelSelectTests.cs` | test | channel/select 的确定性协议 |
| `tests/Old8Lang.Tests.Conformance/Language/Concurrency/SynchronizationContractsTests.cs` | test | 共享同步原语的语言契约 |
| `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/ImportBindingTests.cs` | test | 模块导入、别名和可见性 |
| `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/ModuleIsolationTests.cs` | test | 语言层模块状态隔离 |
| `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/ManagedInteropTests.cs` | test | 托管互操作与参数边界 |
| `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/PythonInteropTests.cs` | test | Python 真实运行时调用 |
| `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/JavaScriptInteropTests.cs` | test | Jint 托管脚本调用 |
| `tests/Old8Lang.Tests.Conformance/Language/ModulesInterop/NativeInteropTests.cs` | test | 平台原生库调用与错误 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/ConsoleIoTests.cs` | test | 输入输出与流边界 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/TypeConversionTests.cs` | test | 全局类型查询和转换 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/JsonTests.cs` | test | JSON 解析、序列化与类型 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/ReflectionTests.cs` | test | 反射查询和调用 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/ConcurrencyPrimitivesTests.cs` | test | 并发原语创建与生命周期 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/ProcessExecutionTests.cs` | test | 进程执行、退出与输出 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/LazySequenceTests.cs` | test | 惰性序列协议 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/CollectionCapacityTests.cs` | test | 容量 API 的返回与副作用 |
| `tests/Old8Lang.Tests.Conformance/Api/Globals/AsyncStreamTests.cs` | test | 异步流全局入口 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/String/StringSearchTests.cs` | test | 字符串搜索、索引及空输入 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/String/StringTransformTests.cs` | test | 大小写、替换与裁剪 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/String/StringSplitJoinTests.cs` | test | 分割、连接与边界 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/String/StringUnicodeTests.cs` | test | Unicode 单元与非法参数 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Collections/ListMutationTests.cs` | test | 列表增删改与返回值 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Collections/DictionaryMutationTests.cs` | test | 字典键、覆盖与缺失 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Collections/HigherOrderMethodsTests.cs` | test | 集合高阶调用和求值次数 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Collections/ArrayMethodsTests.cs` | test | 数组边界和转换 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Collections/TupleMethodsTests.cs` | test | 元组实例方法契约 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Values/CommonValueMethodsTests.cs` | test | 通用值方法和显示类型 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Values/CharacterMethodsTests.cs` | test | 字符实例方法 |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Values/TaskThreadMethodsTests.cs` | test | 任务与线程实例 API |
| `tests/Old8Lang.Tests.Conformance/Api/Instances/Values/TypeValueMethodsTests.cs` | test | 类型值查询和调用 |
| `tests/Old8Lang.Tests.Conformance/Api/StaticClasses/AssertApiTests.cs` | test | Assert 静态类真实断言行为 |
| `tests/Old8Lang.Tests.Conformance/Api/StaticClasses/TaskApiTests.cs` | test | Task 组合、结果和异常 |
| `tests/Old8Lang.Tests.Conformance/Api/StaticClasses/MockApiTests.cs` | test | Mock 配置与调用验证 |
| `tests/Old8Lang.Tests.Conformance/Api/StaticClasses/TestRunnerApiTests.cs` | test | 语言测试运行器的发现和结果 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Math/ScalarMathTests.cs` | test | 标量数学的参数域与返回类型 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Math/TranscendentalTests.cs` | test | 指数、对数和三角函数 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Math/CombinatoricsTests.cs` | test | 组合数学、阶乘及边界 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Math/RandomApiTests.cs` | test | 随机入口范围与种子契约 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/File/FileContentTests.cs` | test | 文件读写、追加和编码 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/File/FilePathTests.cs` | test | 路径、元数据与目录 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/File/FileFailureTests.cs` | test | 缺失、非法路径与错误传播 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Time/TimeConversionTests.cs` | test | 时间构造与转换 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Time/TimeFormattingTests.cs` | test | 时间格式、解析与无效输入 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Crypto/HashApiTests.cs` | test | 摘要输入输出与编码 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Crypto/CipherApiTests.cs` | test | 加解密与非法参数 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Csv/CsvApiTests.cs` | test | CSV 引号、分隔与读写行为 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Regex/RegexApiTests.cs` | test | 匹配、替换和非法表达式 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/TemplateEngine/TemplateApiTests.cs` | test | 模板替换和变量缺失 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Vector/VectorConstructionTests.cs` | test | 向量维度与构造 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Vector/VectorOperationsTests.cs` | test | 向量运算和维度错误 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Net/TcpApiTests.cs` | test | 语言侧 TCP 绑定与收发 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Net/HttpApiTests.cs` | test | 语言侧 HTTP/WebApi 绑定与响应 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Net/WebSocketApiTests.cs` | test | 语言侧 WebSocket 生命周期 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Net/MqttApiTests.cs` | test | 语言侧 MQTT 真实协议专项 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Database/DatabaseConnectionApiTests.cs` | test | 可调用连接入口及参数转换 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Database/DatabaseCommandApiTests.cs` | test | 执行、参数绑定和结果 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Database/DatabaseTransactionApiTests.cs` | test | 语言侧事务和 ORM 边界 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Serialization/SerializerFactoryApiTests.cs` | test | 语言侧工厂与类型参数边界 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/Serialization/SerializerRoundTripApiTests.cs` | test | 语言侧序列化结果及错误 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/MachineLearning/DataBindingApiTests.cs` | test | 语言侧数据入口和 .NET 对象可调用性 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/MachineLearning/ModelBindingApiTests.cs` | test | 语言侧训练/预测绑定及拒绝行为 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/System/OsApiTests.cs` | test | 环境、进程及系统入口 |
| `tests/Old8Lang.Tests.Conformance/Api/Modules/System/TerminalApiTests.cs` | test | Terminal/ColorfulTerminal 交互及平台边界 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/ClosureExceptionTests.cs` | test | 闭包写回与异常/finally 交互 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/AsyncResourceTests.cs` | test | 异步取消、生成器与资源释放 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/PatternGenericTests.cs` | test | 模式、泛型和类型约束交互 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/ModuleBindingTests.cs` | test | 模块隔离、别名和作用域交互 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Pairwise/CollectionPairwiseTests.cs` | test | 接收者、元素、长度和调用维度 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Pairwise/ControlFlowPairwiseTests.cs` | test | 嵌套控制流与退出方式维度 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Properties/NumericPropertyTests.cs` | test | 受限数域中独立计算的数值性质 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Properties/CollectionPropertyTests.cs` | test | 变换、复制和保持次序的性质 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/Properties/SerializationPropertyTests.cs` | test | 可表示输入域中的往返性质 |
| `tests/Old8Lang.Tests.Conformance/FileBridge/FileContractTests.cs` | test | manifest 到运行器的三端契约桥接 |
| `tests/Old8Lang.Tests.Conformance/FileBridge/DiagnosticStageTests.cs` | test | 共享错误阶段向量与行号契约 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceCase.cs` | helper | 稳定 ID、输入、模式、独立预期和依赖模型 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ExecutionResult.cs` | helper | 阶段、状态及各观察通道结果 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ObservedValue.cs` | helper | 保留语言类型的观察值 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ExpectedOutcome.cs` | helper | 返回值、输出、副作用和诊断预期 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/InterpreterAdapter.cs` | helper | 真实解释入口及清理 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/IlAdapter.cs` | helper | 真实 IL 编译执行及全局配置恢复 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/VmAdapter.cs` | helper | 真实字节码编译和 VM 执行 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/VmRoundTripAdapter.cs` | helper | 独立标识的字节码往返变体 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/HostFactory.cs` | helper | 显式官方模块的隔离宿主 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/SyntaxGateChecker.cs` | helper | 独立语法预检 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ExceptionClassifier.cs` | helper | 只解包已知包装器并保留实际阶段 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ValueObserver.cs` | helper | 真实语言值到类型化观察值转换 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/OutcomeComparer.cs` | helper | 逐端独立预期比较及跨端差分 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceRunner.cs` | helper | 分级门禁/完整回归策略和生命周期 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceHarness.cs` | helper | xUnit 数据发现和结果断言 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/CatalogRegistry.cs` | helper | 规则、API、场景映射读取验证 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/ExecutionPlan.cs` | helper | 本轮计划与完整执行键 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/EvidenceRecorder.cs` | helper | 按运行键原子记录证据 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/KnownDefectMatcher.cs` | helper | 精确缺陷基线匹配不改预期 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/FileManifestLoader.cs` | helper | 共享 manifest 与资源读取 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/EnvironmentProbe.cs` | helper | 领域依赖实际探测 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/PairwiseGenerator.cs` | helper | 合法组合和成对覆盖生成 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/PropertyGenerator.cs` | helper | 有界输入和独立预期参数化 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/FailureReducer.cs` | helper | 保持语法与前提的确定性缩小 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/ValueComparisonTests.cs` | test | 类型、浮点容差、NaN 和负零误判 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/RunnerPolicyTests.cs` | test | 分级阻断及完整回归收集 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/AdapterWiringTests.cs` | test | 真实三端与往返执行路径接线 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/DiagnosticClassificationTests.cs` | test | 阶段、包装器和宿主异常分类 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/IsolationCleanupTests.cs` | test | 宿主、临时资源和全局状态恢复 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/CatalogValidationTests.cs` | test | 空预期、悬空映射和空发现 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/EvidenceReconciliationTests.cs` | test | 本轮缺模式、重复和陈旧证据 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/KnownDefectBaselineTests.cs` | test | 匹配、变化、恢复和未登记缺陷 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/GeneratorCoverageTests.cs` | test | 合法性约束、成对分母和种子稳定 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/FailureReductionTests.cs` | test | 缩小保持性质和失败条件 |
| `tests/Old8Lang.Tests.Conformance/FrameworkTests/FileManifestValidationTests.cs` | test | 入口、资源、输出与错误标记验证 |
| `tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Conformance/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.Conformance/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |
| `tests/Old8Lang.Tests.Conformance/Infrastructure/SequentialCollection.cs` | helper | 本程序集内涉及进程级状态的可发现串行集合；不声称跨程序集互斥 |

### External

| 路径 | 类别 | 职责 |
|---|---|---|
| `Old8Lang.sln` | integration-edit | 加入八个新项目并在最终退出旧测试项目 |
| `Old8Lang.NetLib/Old8Lang.NetLib.csproj` | integration-edit | 将测试友元精确更新为 Libraries 测试程序集 |
| `.github/workflows/conformance-gate.yml` | integration-edit | 七项目 Linux PR 默认档与三平台完整档的统一入口 |
| `.github/workflows/performance-regression.yml` | integration-edit | 移除重复 PR 冒烟运行，串行性能/基准专项 |
| `.github/workflows/ci-cd.yml` | integration-edit | Tag 使用聚合入口及真实产物配置，不调用已退役脚本 |
| `Docs/TESTING_GUIDE.md` | integration-edit | 新项目、职责、资源、档位和命令说明 |
| `Docs/DEVELOPMENT_WORKFLOW.md` | integration-edit | 更新测试项目路径及逐级验收入口 |
| `Docs/README.md` | integration-edit | 当前方案和新测试文档索引 |
| `AGENTS.md` | integration-edit | 七项目测试命令与新职责、目录硬规则索引 |
| `.agents/skills/old8lang-dev/SKILL.md` | integration-edit | 同步项目路径、文件测试新契约和架构检查入口 |
| `.agents/skills/old8lang-dev/references/assembly-map.md` | integration-edit | 同步架构测试命令 |
| `.agents/skills/old8lang-dev/references/checklists.md` | integration-edit | 同步模式目录、测试命令和切换检查 |

### Integration

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Integration/Architecture/ProjectDependencyTests.cs` | test | 生产程序集依赖方向 |
| `tests/Old8Lang.Tests.Integration/Architecture/SyntaxBoundaryTests.cs` | test | Syntax 节点/解析器不得依赖后端 |
| `tests/Old8Lang.Tests.Integration/Architecture/BackendBoundaryTests.cs` | test | 后端互不引用与共享契约边界 |
| `tests/Old8Lang.Tests.Integration/Architecture/TestProjectDependencyTests.cs` | test | 七测试项目和 Shared 的引用约束 |
| `tests/Old8Lang.Tests.Integration/Architecture/ModuleCompositionTests.cs` | test | 显式官方模块装配规则 |
| `tests/Old8Lang.Tests.Integration/Architecture/HostIsolationTests.cs` | test | 宿主模块目录和上下文隔离 |
| `tests/Old8Lang.Tests.Integration/Hosting/HostExecutionTests.cs` | test | 宿主创建到执行完整链路 |
| `tests/Old8Lang.Tests.Integration/Hosting/ExecutionDispatcherTests.cs` | test | 模式选择和执行分派 |
| `tests/Old8Lang.Tests.Integration/Cli/ExecutionModeTests.cs` | test | CLI 启动和模式参数 |
| `tests/Old8Lang.Tests.Integration/Cli/ExitCodeTests.cs` | test | 成功/语言错误/未知参数退出状态 |
| `tests/Old8Lang.Tests.Integration/Cli/DiagnosticOutputTests.cs` | test | CLI 阶段、位置及 stderr |
| `tests/Old8Lang.Tests.Integration/Cli/PathLoadingTests.cs` | test | 工作目录和相对路径加载 |
| `tests/Old8Lang.Tests.Integration/Cli/FileContractSmokeTests.cs` | test | 共享文件的有限 CLI 验收子集 |
| `tests/Old8Lang.Tests.Integration/ProjectSystem/ProjectInitializationTests.cs` | test | init 与项目结构配置 |
| `tests/Old8Lang.Tests.Integration/ProjectSystem/PackageResolutionTests.cs` | test | 包解析和离线依赖 |
| `tests/Old8Lang.Tests.Integration/ProjectSystem/PackageLifecycleTests.cs` | test | pack/install 等完整流程 |
| `tests/Old8Lang.Tests.Integration/ProjectSystem/EnvironmentConfigurationTests.cs` | test | 环境加载顺序和配置行为 |
| `tests/Old8Lang.Tests.Integration/Interop/PythonRuntimeTests.cs` | test | 真实 Python 初始化到调用链 |
| `tests/Old8Lang.Tests.Integration/Interop/NativeLibraryTests.cs` | test | 平台原生库加载和符号调用 |
| `tests/Old8Lang.Tests.Integration/Interop/ManagedAssemblyTests.cs` | test | 托管程序集加载与运行 |
| `tests/Old8Lang.Tests.Integration/BenchmarkTools/BenchmarkArgumentParserTests.cs` | test | 迁移基准命令参数解析测试 |
| `tests/Old8Lang.Tests.Integration/BenchmarkTools/VmReportTests.cs` | test | 迁移基准 CSV/日志报告判断 |
| `tests/Old8Lang.Tests.Integration/BenchmarkTools/MeasurementValidationTests.cs` | test | 迁移采样和测量判定反例 |
| `tests/Old8Lang.Tests.Integration/BenchmarkTools/CompileChurnToolTests.cs` | test | 迁移编译 churn 工具验收 |
| `tests/Old8Lang.Tests.Integration/TestTooling/RunProfileTests.cs` | test | 统一入口的发现、筛选与空集合行为 |
| `tests/Old8Lang.Tests.Integration/TestTooling/ResultGateTests.cs` | test | TRX/证据、已知失败与退出码聚合 |
| `tests/Old8Lang.Tests.Integration/TestTooling/LayoutValidationTests.cs` | test | 文件清单、资源归属和目录规则 |
| `tests/Old8Lang.Tests.Integration/TestTooling/EnvironmentLifecycleTests.cs` | test | 服务准备、探测和仅清理本轮资源 |
| `tests/Old8Lang.Tests.Integration/Infrastructure/CliFixture.cs` | helper | 匹配当前构建配置的 CLI 启动与捕获 |
| `tests/Old8Lang.Tests.Integration/Infrastructure/ProjectFixture.cs` | helper | 临时项目/离线包和文件夹具 |
| `tests/Old8Lang.Tests.Integration/Infrastructure/NativeFixture.cs` | helper | 本平台测试原生库构建与定位 |
| `tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Integration/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.Integration/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |
| `tests/Old8Lang.Tests.Integration/Infrastructure/SequentialCollection.cs` | helper | 本程序集内涉及进程级状态的可发现串行集合；不声称跨程序集互斥 |

### LanguageServer

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.LanguageServer/Completion/Context/CompletionHandler_ContextAwareTests.cs` | test | 保留 CompletionHandler_ContextAwareTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Context/CompletionHandler_MemberChainTests.cs` | test | 保留 CompletionHandler_MemberChainTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Context/CompletionHandler_PrivateMemberTests.cs` | test | 保留 CompletionHandler_PrivateMemberTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Core/CompletionHandlerTests.cs` | test | 保留 CompletionHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Core/CompletionHandler_BoundaryTests.cs` | test | 保留 CompletionHandler_BoundaryTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Core/CompletionHandler_KeywordsTests.cs` | test | 保留 CompletionHandler_KeywordsTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Core/CompletionHandler_SnippetsTests.cs` | test | 保留 CompletionHandler_SnippetsTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Core/CompletionHandler_StressAndFuzzTests.cs` | test | 保留 CompletionHandler_StressAndFuzzTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Core/CompletionHandler_TypesTests.cs` | test | 保留 CompletionHandler_TypesTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Features/CompletionHandler_AdvancedCoverageTests.cs` | test | 保留 CompletionHandler_AdvancedCoverageTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Features/CompletionHandler_ConcurrencyTests.cs` | test | 保留 CompletionHandler_ConcurrencyTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Features/CompletionHandler_ExpressionsTests.cs` | test | 保留 CompletionHandler_ExpressionsTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Features/CompletionHandler_GenericsTests.cs` | test | 保留 CompletionHandler_GenericsTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Features/CompletionHandler_SpecialSyntaxTests.cs` | test | 保留 CompletionHandler_SpecialSyntaxTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Features/CompletionHandler_UnionTypesTests.cs` | test | 保留 CompletionHandler_UnionTypesTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Integration/CompletionHandler_AsyncFuncTests.cs` | test | 保留 CompletionHandler_AsyncFuncTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Integration/CompletionHandler_BuiltInFunctionsTests.cs` | test | 保留 CompletionHandler_BuiltInFunctionsTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Integration/CompletionHandler_DirectivesTests.cs` | test | 保留 CompletionHandler_DirectivesTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Integration/CompletionHandler_ExternTests.cs` | test | 保留 CompletionHandler_ExternTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Protocol/CompletionHandler_LspProtocolTests.cs` | test | 保留 CompletionHandler_LspProtocolTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Completion/Protocol/CompletionHandler_SnippetsExtendedTests.cs` | test | 保留 CompletionHandler_SnippetsExtendedTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/DebugProfilerHandlersTests.cs` | test | 保留 DebugProfilerHandlersTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/CodeActionHandlerTests.cs` | test | 保留 CodeActionHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/DocumentFormattingHandlerTests.cs` | test | 保留 DocumentFormattingHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/RenameHandlerTests.cs` | test | 保留 RenameHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/SignatureHelpHandlerTests.cs` | test | 保留 SignatureHelpHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/CallHierarchyHandlerTests.cs` | test | 保留 CallHierarchyHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/CrossFileNavigationTests.cs` | test | 保留 CrossFileNavigationTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/DefinitionHandlerTests.cs` | test | 保留 DefinitionHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/DocumentLinkHandlerTests.cs` | test | 保留 DocumentLinkHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/HoverHandlerTests.cs` | test | 保留 HoverHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/ReferencesHandlerTests.cs` | test | 保留 ReferencesHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Navigation/TypeHierarchyHandlerTests.cs` | test | 保留 TypeHierarchyHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Symbols/DocumentHighlightHandlerTests.cs` | test | 保留 DocumentHighlightHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Symbols/DocumentSymbolHandlerTests.cs` | test | 保留 DocumentSymbolHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Symbols/WorkspaceSymbolHandlerTests.cs` | test | 保留 WorkspaceSymbolHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Sync/TextDocumentSyncHandlerTests.cs` | test | 保留 TextDocumentSyncHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/CodeLensHandlerTests.cs` | test | 保留 CodeLensHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/FoldingRangeHandlerTests.cs` | test | 保留 FoldingRangeHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/InlayHintHandlerTests.cs` | test | 保留 InlayHintHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/InlineValuesHandlerTests.cs` | test | 保留 InlineValuesHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/SelectionRangeHandlerTests.cs` | test | 保留 SelectionRangeHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/SemanticTokensHandlerTests.cs` | test | 保留 SemanticTokensHandlerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Integration/LanguageServerIntegrationTests.cs` | test | 保留 LanguageServerIntegrationTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Performance/LspPerformanceBaselineTests.cs` | test | 保留 LspPerformanceBaselineTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/PositionBasisTests.cs` | test | 保留 PositionBasisTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Protocol/LspClientServerProcessEndToEndTests.cs` | test | 保留 LspClientServerProcessEndToEndTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Protocol/LspProtocolEndToEndTests.cs` | test | 保留 LspProtocolEndToEndTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/DebugProfilerServiceTests.cs` | test | 保留 DebugProfilerServiceTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/DiagnosticsSchedulerTests.cs` | test | 保留 DiagnosticsSchedulerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/DiscardAndDeleteLanguageSupportTests.cs` | test | 保留 DiscardAndDeleteLanguageSupportTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/DocumentManagerTests.cs` | test | 保留 DocumentManagerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/DocumentParseResultTests.cs` | test | 保留 DocumentParseResultTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/FormattingServiceTests.cs` | test | 保留 FormattingServiceTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/MemberTypeInferenceTests.cs` | test | 保留 MemberTypeInferenceTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/NullishSafeAccessLanguageSupportTests.cs` | test | 保留 NullishSafeAccessLanguageSupportTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/ScopeChainTests.cs` | test | 保留 ScopeChainTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/SemanticAnalyzerTests.cs` | test | 保留 SemanticAnalyzerTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/SpreadRestStructuralLanguageSupportTests.cs` | test | 保留 SpreadRestStructuralLanguageSupportTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/SymbolFinderTests.cs` | test | 保留 SymbolFinderTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/SymbolInfoTests.cs` | test | 保留 SymbolInfoTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/SymbolTableBuilderTests.cs` | test | 保留 SymbolTableBuilderTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/TokenLineIndexTests.cs` | test | 保留 TokenLineIndexTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Services/WorkspaceIndexTests.cs` | test | 保留 WorkspaceIndexTests 的 LSP 专属行为；P0 核对实际断言、移出纯语言语义并登记性能/环境档 |
| `tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.LanguageServer/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.LanguageServer/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |
| `tests/Old8Lang.Tests.LanguageServer/Infrastructure/SequentialCollection.cs` | helper | 本程序集内涉及进程级状态的可发现串行集合；不声称跨程序集互斥 |

### Libraries

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Libraries/Standard/File/FileContentTests.cs` | test | 编码、读写、追加、行和流 |
| `tests/Old8Lang.Tests.Libraries/Standard/File/FileMetadataTests.cs` | test | 存在性、路径、目录及元数据 |
| `tests/Old8Lang.Tests.Libraries/Standard/File/FileFailureTests.cs` | test | 非法参数、缺失与资源清理 |
| `tests/Old8Lang.Tests.Libraries/Standard/Math/ScalarMathTests.cs` | test | 数值运算与参数域 |
| `tests/Old8Lang.Tests.Libraries/Standard/Math/TranscendentalTests.cs` | test | 三角、指数和特殊数值 |
| `tests/Old8Lang.Tests.Libraries/Standard/Math/RandomTests.cs` | test | 随机数界限和可控制性质 |
| `tests/Old8Lang.Tests.Libraries/Standard/Time/TimeConversionTests.cs` | test | 时间转换和时区输入 |
| `tests/Old8Lang.Tests.Libraries/Standard/Time/TimeParsingTests.cs` | test | 格式解析及错误 |
| `tests/Old8Lang.Tests.Libraries/Standard/Crypto/HashTests.cs` | test | 摘要已知向量和编码 |
| `tests/Old8Lang.Tests.Libraries/Standard/Crypto/EncryptionTests.cs` | test | 加密往返、已知向量与非法输入 |
| `tests/Old8Lang.Tests.Libraries/Standard/Csv/CsvReadWriteTests.cs` | test | CSV 引号、换行和空字段 |
| `tests/Old8Lang.Tests.Libraries/Standard/Vector/VectorArithmeticTests.cs` | test | 各维向量数值运算 |
| `tests/Old8Lang.Tests.Libraries/Standard/Vector/VectorBoundaryTests.cs` | test | 维度不匹配、零向量和数值边界 |
| `tests/Old8Lang.Tests.Libraries/Standard/Regex/RegexTests.cs` | test | 正则匹配、替换及非法模式 |
| `tests/Old8Lang.Tests.Libraries/Standard/TemplateEngine/TemplateTests.cs` | test | 模板变量、转义和缺失 |
| `tests/Old8Lang.Tests.Libraries/Standard/System/OsProcessTests.cs` | test | 系统入口、参数与进程资源 |
| `tests/Old8Lang.Tests.Libraries/Standard/System/TerminalTests.cs` | test | 终端输出和真实交互专项 |
| `tests/Old8Lang.Tests.Libraries/Net/Tcp/TcpConnectionTests.cs` | test | 连接、关闭与重连 |
| `tests/Old8Lang.Tests.Libraries/Net/Tcp/TcpUtf8Tests.cs` | test | 分段 UTF-8、EOF 与半关闭 |
| `tests/Old8Lang.Tests.Libraries/Net/Tcp/TcpCancellationTests.cs` | test | 取消、超时和释放 |
| `tests/Old8Lang.Tests.Libraries/Net/Http/HttpRequestTests.cs` | test | 方法、参数、请求体和响应 |
| `tests/Old8Lang.Tests.Libraries/Net/Http/HttpFailureTests.cs` | test | 错误状态、取消与连接失败 |
| `tests/Old8Lang.Tests.Libraries/Net/Http/WebApiClientTests.cs` | test | WebApi 客户端序列化和绑定 |
| `tests/Old8Lang.Tests.Libraries/Net/WebSocket/WebSocketMessageTests.cs` | test | 分片、文本/二进制和关闭 |
| `tests/Old8Lang.Tests.Libraries/Net/WebSocket/WebSocketLifecycleTests.cs` | test | 连接取消和资源释放 |
| `tests/Old8Lang.Tests.Libraries/Net/Mqtt/MqttClientUnitTests.cs` | test | mock 验证封装逻辑 |
| `tests/Old8Lang.Tests.Libraries/Net/Mqtt/MqttBrokerTests.cs` | test | 真实 Broker 连接、订阅和收发 |
| `tests/Old8Lang.Tests.Libraries/Database/InMemory/InMemoryQueryTests.cs` | test | 内存数据库操作与参数 |
| `tests/Old8Lang.Tests.Libraries/Database/Sqlite/SqliteConnectionTests.cs` | test | 内存 SQLite 连接及 SQL |
| `tests/Old8Lang.Tests.Libraries/Database/Sqlite/SqliteTransactionTests.cs` | test | 事务提交、回滚和错误 |
| `tests/Old8Lang.Tests.Libraries/Database/MySql/MySqlConnectionTests.cs` | test | 真实 MySQL 命令与参数 |
| `tests/Old8Lang.Tests.Libraries/Database/MySql/MySqlTransactionTests.cs` | test | MySQL 事务和隔离资源 |
| `tests/Old8Lang.Tests.Libraries/Database/Postgres/PostgresConnectionTests.cs` | test | 真实 PostgreSQL 命令与参数 |
| `tests/Old8Lang.Tests.Libraries/Database/Postgres/PostgresTransactionTests.cs` | test | PostgreSQL 事务和隔离资源 |
| `tests/Old8Lang.Tests.Libraries/Database/Orm/OrmMappingTests.cs` | test | ORM 模型映射与空值 |
| `tests/Old8Lang.Tests.Libraries/Database/Orm/OrmQueryTests.cs` | test | ORM 查询和更新边界 |
| `tests/Old8Lang.Tests.Libraries/Serialization/MessagePack/MessagePackRoundTripTests.cs` | test | 编码往返和类型边界 |
| `tests/Old8Lang.Tests.Libraries/Serialization/MessagePack/MessagePackFailureTests.cs` | test | 损坏载荷和非法类型 |
| `tests/Old8Lang.Tests.Libraries/Serialization/Protobuf/ProtobufRoundTripTests.cs` | test | Protobuf 模型和编码契约 |
| `tests/Old8Lang.Tests.Libraries/Serialization/Protobuf/ProtobufFailureTests.cs` | test | 模式及载荷错误 |
| `tests/Old8Lang.Tests.Libraries/Serialization/Factory/SerializerFactoryTests.cs` | test | 格式选择、注册与错误 |
| `tests/Old8Lang.Tests.Libraries/Serialization/Factory/SerializerNullTests.cs` | test | null 输入输出契约 |
| `tests/Old8Lang.Tests.Libraries/MachineLearning/Data/DataLoaderTests.cs` | test | 小型固定数据和 schema |
| `tests/Old8Lang.Tests.Libraries/MachineLearning/Training/RegressionTests.cs` | test | 回归训练固定数据和合理性质 |
| `tests/Old8Lang.Tests.Libraries/MachineLearning/Training/ClassificationTests.cs` | test | 分类训练与边界 |
| `tests/Old8Lang.Tests.Libraries/MachineLearning/Training/ClusteringTests.cs` | test | 聚类结果可验证性质 |
| `tests/Old8Lang.Tests.Libraries/MachineLearning/Prediction/PredictionTests.cs` | test | 模型预测和 schema 错误 |
| `tests/Old8Lang.Tests.Libraries/MachineLearning/Prediction/ModelPersistenceTests.cs` | test | 模型保存加载与损坏文件 |
| `tests/Old8Lang.Tests.Libraries/Infrastructure/LoopbackServerFixture.cs` | helper | 本机动态端口 HTTP/TCP/WebSocket 服务 |
| `tests/Old8Lang.Tests.Libraries/Infrastructure/DatabaseFixture.cs` | helper | 独立数据库/schema 与事务清理 |
| `tests/Old8Lang.Tests.Libraries/Infrastructure/MqttFixture.cs` | helper | 唯一 topic 与真实 Broker 连接 |
| `tests/Old8Lang.Tests.Libraries/Infrastructure/MlDataFixture.cs` | helper | 固定小数据与模型临时目录 |
| `tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Libraries/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.Libraries/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |
| `tests/Old8Lang.Tests.Libraries/Infrastructure/SequentialCollection.cs` | helper | 本程序集内涉及进程级状态的可发现串行集合；不声称跨程序集互斥 |

### Parser

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Parser/Lexing/IdentifiersTests.cs` | test | 标识符与关键字边界 |
| `tests/Old8Lang.Tests.Parser/Lexing/NumericLiteralTests.cs` | test | 整数、浮点及指数词法 |
| `tests/Old8Lang.Tests.Parser/Lexing/StringLiteralTests.cs` | test | 字符串与转义词法 |
| `tests/Old8Lang.Tests.Parser/Lexing/CharacterLiteralTests.cs` | test | 字符长度与转义词法 |
| `tests/Old8Lang.Tests.Parser/Lexing/CommentsTests.cs` | test | 单行注释和文档注释 Token 边界 |
| `tests/Old8Lang.Tests.Parser/Lexing/OperatorTokenTests.cs` | test | 运算符最长匹配与分隔符 |
| `tests/Old8Lang.Tests.Parser/Lexing/TokenPositionTests.cs` | test | 换行、Unicode、Token 起止位置 |
| `tests/Old8Lang.Tests.Parser/Preprocessing/SymbolDefinitionTests.cs` | test | define/undef 符号的词法处理 |
| `tests/Old8Lang.Tests.Parser/Preprocessing/ConditionalDirectiveTests.cs` | test | 条件分支选择与嵌套 |
| `tests/Old8Lang.Tests.Parser/Preprocessing/PreprocessorExpressionTests.cs` | test | 预处理条件表达式 |
| `tests/Old8Lang.Tests.Parser/Preprocessing/PreprocessorDiagnosticTests.cs` | test | 指令配对错误和位置保留 |
| `tests/Old8Lang.Tests.Parser/Directives/FileHeaderDirectiveTests.cs` | test | 文件头指令字段、大小写、顺序与位置限制 |
| `tests/Old8Lang.Tests.Parser/Expressions/PrecedenceTests.cs` | test | 运算符优先级的 AST 父子关系 |
| `tests/Old8Lang.Tests.Parser/Expressions/AssociativityTests.cs` | test | 结合性和括号覆盖 |
| `tests/Old8Lang.Tests.Parser/Expressions/UnaryPostfixTests.cs` | test | 一元与后缀表达式节点 |
| `tests/Old8Lang.Tests.Parser/Expressions/CallChainTests.cs` | test | 函数、泛型调用和调用链 |
| `tests/Old8Lang.Tests.Parser/Expressions/MemberAccessTests.cs` | test | 普通与安全成员访问结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/IndexSliceTests.cs` | test | 索引及切片结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/CollectionLiteralTests.cs` | test | 数组、列表、字典和元组 AST |
| `tests/Old8Lang.Tests.Parser/Expressions/SpreadExpressionTests.cs` | test | 展开表达式位置与非法嵌入 |
| `tests/Old8Lang.Tests.Parser/Expressions/RangeExpressionTests.cs` | test | 范围边界与步长结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/LambdaExpressionTests.cs` | test | lambda 参数、返回体及歧义 |
| `tests/Old8Lang.Tests.Parser/Expressions/TemplateExpressionTests.cs` | test | 模板分段、插值与转义结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/NullishTernaryTests.cs` | test | 空合并与三元表达式层级 |
| `tests/Old8Lang.Tests.Parser/Expressions/PipelineExpressionTests.cs` | test | 管道目标和链式结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/MatchPatternTests.cs` | test | match 分支、守卫、嵌套模式结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/ComprehensionTests.cs` | test | 推导式的生成、过滤及嵌套结构 |
| `tests/Old8Lang.Tests.Parser/Expressions/QueryExpressionTests.cs` | test | 查询表达式子句及顺序 |
| `tests/Old8Lang.Tests.Parser/Expressions/AwaitSpawnTests.cs` | test | await/spawn 表达式结构 |
| `tests/Old8Lang.Tests.Parser/Statements/DeclarationAssignmentTests.cs` | test | 声明、类型注解与赋值目标 |
| `tests/Old8Lang.Tests.Parser/Statements/TupleDestructuringTests.cs` | test | 元组嵌套解构结构 |
| `tests/Old8Lang.Tests.Parser/Statements/ObjectDestructuringTests.cs` | test | 对象解构字段、别名和弃元位置 |
| `tests/Old8Lang.Tests.Parser/Statements/RestDestructuringTests.cs` | test | 剩余解构唯一性与末尾限制 |
| `tests/Old8Lang.Tests.Parser/Statements/DiscardDeleteTests.cs` | test | 弃元与 del 的语法限制 |
| `tests/Old8Lang.Tests.Parser/Statements/ConditionalStatementTests.cs` | test | if/elif/else 结构 |
| `tests/Old8Lang.Tests.Parser/Statements/LoopStatementTests.cs` | test | for/while/for-in 循环结构 |
| `tests/Old8Lang.Tests.Parser/Statements/AsyncForStatementTests.cs` | test | 异步遍历语法结构 |
| `tests/Old8Lang.Tests.Parser/Statements/SwitchSelectTests.cs` | test | switch/select 分支结构 |
| `tests/Old8Lang.Tests.Parser/Statements/JumpStatementTests.cs` | test | return/break/continue/yield 结构 |
| `tests/Old8Lang.Tests.Parser/Statements/ExceptionStatementTests.cs` | test | try/catch/finally/throw 结构 |
| `tests/Old8Lang.Tests.Parser/Statements/ResourceDeferTests.cs` | test | using/defer 结构和嵌套 |
| `tests/Old8Lang.Tests.Parser/Statements/BlockTerminationTests.cs` | test | 块闭合、EOF 与空语句边界 |
| `tests/Old8Lang.Tests.Parser/Declarations/FunctionDeclarationTests.cs` | test | 函数、返回注解和省略 func 的声明形式 |
| `tests/Old8Lang.Tests.Parser/Declarations/ParameterDeclarationTests.cs` | test | 位置、默认、params 参数结构 |
| `tests/Old8Lang.Tests.Parser/Declarations/DecoratorDeclarationTests.cs` | test | 装饰器目标、参数和顺序结构 |
| `tests/Old8Lang.Tests.Parser/Declarations/ClassDeclarationTests.cs` | test | 类、构造函数和成员声明 |
| `tests/Old8Lang.Tests.Parser/Declarations/InterfaceAbstractTests.cs` | test | 接口与抽象声明语法 |
| `tests/Old8Lang.Tests.Parser/Declarations/MixinDeclarationTests.cs` | test | mixin 声明和组合语法 |
| `tests/Old8Lang.Tests.Parser/Declarations/EnumDeclarationTests.cs` | test | 枚举成员和值结构 |
| `tests/Old8Lang.Tests.Parser/Declarations/ExtensionDeclarationTests.cs` | test | 扩展成员声明和绑定目标 |
| `tests/Old8Lang.Tests.Parser/Types/TypeAnnotationTests.cs` | test | 基本类型和类型注解结构 |
| `tests/Old8Lang.Tests.Parser/Types/GenericTypeTests.cs` | test | 泛型参数、实参和嵌套结构 |
| `tests/Old8Lang.Tests.Parser/Types/GenericConstraintTests.cs` | test | where、构造及组合约束结构 |
| `tests/Old8Lang.Tests.Parser/Types/NullableTypeTests.cs` | test | nullable 标记及泛型歧义 |
| `tests/Old8Lang.Tests.Parser/Types/UnionIntersectionTests.cs` | test | union/intersection 结构和优先级 |
| `tests/Old8Lang.Tests.Parser/ModulesInterop/ImportStatementTests.cs` | test | 模块路径、选择导入与别名 AST |
| `tests/Old8Lang.Tests.Parser/ModulesInterop/ExternDeclarationTests.cs` | test | native/Python/JS/托管 extern 语法结构 |
| `tests/Old8Lang.Tests.Parser/Documentation/DocCommentParsingTests.cs` | test | 标签、段落与畸形文档注释 |
| `tests/Old8Lang.Tests.Parser/Documentation/DocCommentBindingTests.cs` | test | 声明与注释的关联范围 |
| `tests/Old8Lang.Tests.Parser/Diagnostics/UnexpectedTokenTests.cs` | test | 非法 Token 的诊断类别和位置 |
| `tests/Old8Lang.Tests.Parser/Diagnostics/MissingDelimiterTests.cs` | test | 缺失括号、分隔符及 EOF 的定位 |
| `tests/Old8Lang.Tests.Parser/Diagnostics/SourceMappingTests.cs` | test | 预处理、CRLF、Unicode 后源位置映射 |
| `tests/Old8Lang.Tests.Parser/Ast/NodeStructureTests.cs` | test | 语法节点的字段及块结构不变量 |
| `tests/Old8Lang.Tests.Parser/Ast/VisitorDispatchTests.cs` | test | Syntax Visitor 分发入口契约 |
| `tests/Old8Lang.Tests.Parser/Performance/TokenizerAllocationTests.cs` | test | 词法分配与池归还性能验证 |
| `tests/Old8Lang.Tests.Parser/Performance/ParserMemoryRetentionTests.cs` | test | 连续解析后的缓存、根与回收性 |
| `tests/Old8Lang.Tests.Parser/Infrastructure/ParserFixture.cs` | helper | 直接串接 Tokenizer 和 Parser，不经 LangInterpreter |
| `tests/Old8Lang.Tests.Parser/Infrastructure/AstAssertions.cs` | helper | 小范围显式 AST 与位置断言 |
| `tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Parser/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.Parser/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |

### Resources

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/TestFiles/README.md` | documentation | 资源用途、入口登记、非执行资源与迁移约束 |
| `tests/TestFiles/resource-index.json` | resource | 全资源归属与引用；列出未执行原因，不按扩展名自动执行 |
| `tests/TestFiles/Conformance/manifest.json` | resource | 共享程序行为的独立期望唯一来源 |
| `tests/TestFiles/Conformance/stage-vectors.json` | resource | Parse/Compile/Execute 阶段共用向量 |
| `tests/TestFiles/Conformance/Modules/relative_import.old8` | resource | 迁移现有相对导入和文件副作用入口 |
| `tests/TestFiles/Conformance/Modules/lib/util.old8` | resource | 相对导入辅助模块，只作资源 |
| `tests/TestFiles/Conformance/Modules/data/input.txt` | resource | 只读固定输入资源 |
| `tests/TestFiles/Conformance/Errors/syntax_error.old8` | resource | 迁移已有错误定位入口，最后一行 error |
| `tests/TestFiles/Conformance/Combinations/closure_finally.old8` | resource | 复杂闭包与 finally 的可回放组合 |
| `tests/TestFiles/Conformance/Combinations/async_resource.old8` | resource | 异步资源生命周期的复杂程序 |
| `tests/TestFiles/Integration/cli-manifest.json` | resource | 引用共享程序的有限 CLI 子集和独立 CLI 专属期望 |
| `tests/TestFiles/Integration/Projects/Minimal/o8package.json` | resource | 最小离线临时项目配置 |
| `tests/TestFiles/Integration/Projects/Minimal/main.old8` | resource | CLI 项目入口 |
| `tests/TestFiles/Integration/Projects/Dependency/o8package.json` | resource | 本地依赖测试项目配置 |
| `tests/TestFiles/Integration/Projects/Dependency/main.old8` | resource | 离线依赖加载入口 |
| `tests/TestFiles/Integration/Projects/Dependency/lib/helper.old8` | resource | 项目依赖资源 |
| `tests/TestFiles/Interop/Native/CMakeLists.txt` | resource | 可复现原生测试库构建描述 |
| `tests/TestFiles/Interop/Native/old8_test_native.c` | resource | 小型固定 ABI/错误路径测试库，不依赖不确定系统符号 |
| `tests/TestFiles/Interop/Python/helper.py` | resource | Python 互操作固定模块资源 |
| `tests/TestFiles/Interop/JavaScript/helper.js` | resource | Jint 互操作固定脚本资源 |
| `tests/TestFiles/Libraries/Serialization/sample.proto` | resource | Protobuf 固定模式资源 |
| `tests/TestFiles/Libraries/MachineLearning/regression.csv` | resource | 小型固定回归数据 |
| `tests/TestFiles/Libraries/MachineLearning/classification.csv` | resource | 小型固定分类数据 |
| `tests/TestFiles/Libraries/MachineLearning/clustering.csv` | resource | 小型固定聚类数据 |
| `tests/TestFiles/Backends/VirtualMachine/bytecode-fixtures.json` | resource | 兼容字节码向量及版本声明 |
| `tests/TestFiles/Manual/README.md` | documentation | 需要人工动作的运行说明、预期和适用环境 |
| `tests/TestFiles/Manual/Debugger/breakpoints.old8` | resource | 调试器人工操作场景 |
| `tests/TestFiles/Manual/Extern/interactive.old8` | resource | 需要交互环境的 extern 人工场景 |
| `tests/TestFiles/Performance/README.md` | documentation | 性能资源与根 Benchmarks/TestData 的职责区别 |
| `tests/TestFiles/Performance/parser_stress.old8` | resource | 解析器性能专项输入，不能作功能覆盖证明 |

### Runtime

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Runtime/Values/ScalarValueTests.cs` | test | 标量运行时表示和转换边界 |
| `tests/Old8Lang.Tests.Runtime/Values/CollectionStorageTests.cs` | test | 集合存储、容量与别名机制 |
| `tests/Old8Lang.Tests.Runtime/Values/ValueFormattingTests.cs` | test | 循环引用与安全格式化 |
| `tests/Old8Lang.Tests.Runtime/Values/InitializationTests.cs` | test | 运行时值初始化契约 |
| `tests/Old8Lang.Tests.Runtime/TypeSystem/InferenceAlgorithmTests.cs` | test | 类型推断算法及缓存上下文 |
| `tests/Old8Lang.Tests.Runtime/TypeSystem/ConversionRulesTests.cs` | test | 类型转换和兼容规则 |
| `tests/Old8Lang.Tests.Runtime/TypeSystem/GenericResolutionTests.cs` | test | 泛型实例化与约束机制 |
| `tests/Old8Lang.Tests.Runtime/TypeSystem/UnionIntersectionTests.cs` | test | 组合类型的内部关系 |
| `tests/Old8Lang.Tests.Runtime/Binding/InstanceMethodResolutionTests.cs` | test | 实例方法重载解析算法 |
| `tests/Old8Lang.Tests.Runtime/Binding/BuiltinRegistryTests.cs` | test | 内置注册和重复入口检查 |
| `tests/Old8Lang.Tests.Runtime/Binding/ScopeStorageTests.cs` | test | 运行时作用域存储与目录传递 |
| `tests/Old8Lang.Tests.Runtime/Interop/NullBoundaryTests.cs` | test | 托管 null 与语言 null 边界 |
| `tests/Old8Lang.Tests.Runtime/Interop/ArgumentConversionTests.cs` | test | 宿主参数转换机制 |
| `tests/Old8Lang.Tests.Runtime/Async/AsyncSequenceStateTests.cs` | test | 异步序列状态和停止机制 |
| `tests/Old8Lang.Tests.Runtime/Async/GeneratorResetTests.cs` | test | 生成器状态重置与根释放 |
| `tests/Old8Lang.Tests.Runtime/Concurrency/ChannelResourceTests.cs` | test | 通道资源管理机制 |
| `tests/Old8Lang.Tests.Runtime/Concurrency/NativeCollectionSafetyTests.cs` | test | 原生集合并发安全与隔离 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/SourceContextTests.cs` | test | 源码上下文窗口和行索引 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/ErrorRenderingTests.cs` | test | 诊断对象和错误显示机制 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/DebugExpressionTests.cs` | test | 共享调试表达式求值接口 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/BreakpointWatchTests.cs` | test | 断点、监视和调用栈数据 |
| `tests/Old8Lang.Tests.Runtime/Observability/ProfilerStateTests.cs` | test | 性能分析数据和状态聚合 |
| `tests/Old8Lang.Tests.Runtime/Observability/PerformanceReportTests.cs` | test | 分析器与报告模型算法 |
| `tests/Old8Lang.Tests.Runtime/Performance/RuntimeAllocationTests.cs` | test | 运行时分配和池测量 |
| `tests/Old8Lang.Tests.Runtime/Performance/RuntimeRetentionTests.cs` | test | 根保持与弱引用回收验证 |
| `tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Runtime/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |
| `tests/Old8Lang.Tests.Runtime/GlobalUsings.cs` | helper | 本程序集显式全局 using，不隐式导入旧测试根命名空间 |
| `tests/Old8Lang.Tests.Runtime/Infrastructure/SequentialCollection.cs` | helper | 本程序集内涉及进程级状态的可发现串行集合；不声称跨程序集互斥 |

### Shared

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Shared/IO/TemporaryDirectory.cs` | helper | 唯一临时目录与归属清理 |
| `tests/Old8Lang.Tests.Shared/IO/ResourceLocator.cs` | helper | 通过显式根和产物元数据定位资源 |
| `tests/Old8Lang.Tests.Shared/IO/FileSnapshot.cs` | helper | 精确文件副作用快照 |
| `tests/Old8Lang.Tests.Shared/Processes/ProcessRunner.cs` | helper | 参数列表启动、输出、超时杀进程树 |
| `tests/Old8Lang.Tests.Shared/Processes/ProcessResult.cs` | helper | 退出状态和原始流结果 |
| `tests/Old8Lang.Tests.Shared/Synchronization/CompletionSignal.cs` | helper | 确定性完成信号，避免 Sleep 同步 |
| `tests/Old8Lang.Tests.Shared/Configuration/TestEnvironment.cs` | helper | 读取显式测试配置，不做隐式全局注册 |
| `tests/Old8Lang.Tests.Shared/Configuration/EnvironmentScope.cs` | helper | 环境变量和 culture 的恢复边界 |
| `tests/Old8Lang.Tests.Shared/Artifacts/RunIdentity.cs` | helper | runId、配置、版本和项目标识 |
| `tests/Old8Lang.Tests.Shared/Artifacts/ArtifactPaths.cs` | helper | 各项目/档位/执行器唯一产物路径 |
| `tests/Old8Lang.Tests.Shared/Diagnostics/OutputDiff.cs` | helper | 输出差异展示，保留原始内容 |
| `tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj` | project | 精确项目引用、包和资源归属；Shared 非测试项目 |
| `tests/Old8Lang.Tests.Shared/README.md` | documentation | 项目职责、禁止事项、运行方式与领域索引 |

### Support

| 路径 | 类别 | 职责 |
|---|---|---|
| `tests/Old8Lang.Tests.Parser/Catalog/parser-catalog.json` | catalog | EBNF 规则/分支到 AST/诊断观察目标的映射 |
| `tests/Old8Lang.Tests.Conformance/Catalog/syntax-catalog.json` | catalog | 保留稳定 SYN ID 的语言规则与语义入口 |
| `tests/Old8Lang.Tests.Conformance/Catalog/api-catalog.json` | catalog | 公开调用入口、重载及模式期望 |
| `tests/Old8Lang.Tests.Conformance/Catalog/scenario-catalog.json` | catalog | 适用 ScenarioId 到用例/模式/断言映射 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/pairwise-plan.json` | catalog | 受约束组合维度、固定种子与分母 |
| `tests/Old8Lang.Tests.Conformance/Combinatorial/property-plan.json` | catalog | 性质的输入域、前提、种子、规模和预算 |
| `tests/Old8Lang.Tests.Libraries/Catalog/library-catalog.json` | catalog | 库 C# 能力入口和直接观察目标 |
| `tests/Catalog/test-projects.json` | catalog | 七个可发现项目、适用档位和允许依赖 |
| `tests/Catalog/migration-map.json` | catalog | 逐旧方法/断言的来源与新覆盖及删除证据 |
| `tests/Catalog/known-defects.json` | catalog | 精确已知产品失败基线；正确预期不存为错误值 |
| `tests/Catalog/environment-contracts.json` | catalog | 依赖、平台、准备和就绪探测契约 |
| `tests/Catalog/file-layout.json` | catalog | 本规划文件清单的实施期对应清单和计数 |
| `tests/README.md` | documentation | 整个测试体系入口与七项目运行说明 |
| `tests/Directory.Build.props` | configuration | 显式导入仓库父配置并对七测试/Shared 分别配置公共属性 |
| `tests/Directory.Build.targets` | configuration | 构建后验证必要资源和测试项目身份 |
| `tests/TestPackages.props` | configuration | 七测试项目显式导入的公共测试包版本；Shared 不自动引入测试 SDK |
| `tests/RunSettings/default.runsettings` | configuration | 默认确定性档；排除环境及 Performance，保留 PerformanceSmoke |
| `tests/RunSettings/environment.runsettings` | configuration | 显式环境专项，性能维度仍受选择限制 |
| `tests/RunSettings/performance.runsettings` | configuration | 性能与 PerformanceSmoke 的隔离执行档 |
| `tests/RunSettings/extended.runsettings` | configuration | 扩展组合预算，默认档全部测试仍由基础计划完整执行 |
| `tests/Tools/run_tests.py` | tool | 跨平台聚合入口；发现、配置、各项目独立进程、保留原始失败 |
| `tests/Tools/reconcile_results.py` | tool | 计划/发现/TRX/证据对账与 PR/严格正确性双门禁 |
| `tests/Tools/check_layout.py` | tool | 文件、资源、清单、依赖和旧入口退出检查 |
| `tests/Tools/inventory_legacy.py` | tool | 实施期旧方法/断言与资源盘点辅助，需人工确认语义 |
| `tests/Tools/README.md` | documentation | 脚本接口、退出码、输入输出与故障排查 |
| `tests/Environment/compose.yaml` | configuration | 临时 MQTT/MySQL/PostgreSQL 服务，固定镜像版本或 digest |
| `tests/Environment/services.example.json` | configuration | 已有测试服务连接配置占位，不含真实凭据 |
| `tests/Environment/prepare.py` | tool | 一次性服务/平台依赖准备和实际就绪探测 |
| `tests/Environment/cleanup.py` | tool | 仅清理 ownership 清单中的本轮资源 |
| `tests/Environment/README.md` | documentation | 依赖、平台准备和服务容器/已有服务两种方式 |
| `tests/Environment/mosquitto.conf` | configuration | 隔离测试 Broker 的最小配置 |

## 分组来源与最低观察目标

### tests/Old8Lang.Tests.Parser/Lexing

词法 Token 的值、边界与位置，不执行程序。

来源：`Docs/Old8Lang_Grammar.md#2-词法规则`、`Old8Lang.Core/LangParser`、`Old8Lang.Tests/Parser`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Preprocessing

预处理分支与原始源位置。

来源：`Docs/Old8Lang_Grammar.md`、`Old8Lang.Core/LangParser/PreprocessorTokenizer.cs`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Directives

文件头配置只解析，不加载后端。

来源：`Old8Lang.Core/Configuration/FileHeaderDirectives.cs`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Expressions

表达式结构与优先级；不以求值结果证明解析。

来源：`Docs/Old8Lang.ebnf`、`Old8Lang.Syntax/LangParser/Parsers`、`Old8Lang.Tests/Parser`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Statements

语句和目标位置的 AST 结构。

来源：`Docs/Old8Lang.ebnf`、`Old8Lang.Syntax/LangParser/Parsers`、`Old8Lang.Tests/EdgeCases`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Declarations

声明形态与修饰符。

来源：`Docs/Old8Lang.ebnf`、`Old8Lang.Syntax/LangParser/Parsers`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Types

类型的语法结构；不测试推断算法。

来源：`Docs/Old8Lang.ebnf`、`Old8Lang.Tests/Parser/Types`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/ModulesInterop

导入与 extern 的解析；不连接外部资源。

来源：`Old8Lang.Syntax/LangParser/Parsers/StatementParser.ImportAndNative.cs`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Documentation

文档注释内容与 AST 绑定。

来源：`Old8Lang.Core/LangParser/DocCommentParser.cs`、`Old8Lang.Tests/Parser/StructuredDocCommentTests.cs`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Diagnostics

解析诊断位置；渲染器算法归 Runtime。

来源：`Old8Lang.Core/Diagnostics`、`Old8Lang.Core/LangParser/ParserHelpers`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Ast

语法节点自身数据契约；程序集边界归 Integration。

来源：`Old8Lang.Syntax/AST`、`Old8Lang.Tests/Architecture`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Parser/Performance

解析器产品性能专项。

来源：`Old8Lang.Benchmarks/Tests/MemoryLeakTest.cs`、`Old8Lang.Tests/Parser`。

- 先校验解析结果
- Category=Performance；隔离 GC/分配测量，保留原有性能烟测分类
### tests/Old8Lang.Tests.Parser/Infrastructure

仅依赖 Core/Syntax 的解析断言辅助。

来源：`Old8Lang.Tests/Parser`。

- 正常结构、嵌套及歧义消解
- 非法形式、EOF、源位置与诊断
### tests/Old8Lang.Tests.Conformance/Language/Lexical

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Operators

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Collections

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Scope

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/ControlFlow

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Functions

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Classes

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Types

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/PatternsQuery

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/ExceptionsResources

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/Concurrency

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Language/ModulesInterop

语言可观察契约；三端独立匹配正确预期，既定差异引用 MODE_SUPPORT。

来源：`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Old8Lang.Tests/Conformance/Syntax`、`Old8Lang.Tests/Language`、`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Globals

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Instances/String

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Instances/Collections

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Instances/Values

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/StaticClasses

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Math

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/File

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Time

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Crypto

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Csv

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Regex

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/TemplateEngine

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Vector

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Net

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Database

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/Serialization

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/MachineLearning

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Api/Modules/System

只验证 Old8Lang 调用形式、分派、类型转换和公开行为；库内部细节归 Libraries。

来源：`Docs/API_REFERENCE.md`、`Old8Lang.Modules.Official/OfficialModules.cs`、`Old8Lang.Tests/Conformance/Api`、`Old8Lang.Tests/Interpreter/Modules/StandardLibrary`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Combinatorial/Directed

有独立预期的高风险交互。

来源：`Old8Lang.Tests/Conformance/Combinatorial`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Combinatorial/Pairwise

受约束成对组合及覆盖分母。

来源：`Old8Lang.Tests/Conformance/Combinatorial/pairwise-plan.json`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Combinatorial/Properties

固定种子、有界输入和独立性质。

来源：`Old8Lang.Tests/Conformance/Combinatorial`。

- 固定种子和合法性约束
- 独立预期或性质、上界预算、确定性缩小及回放
### tests/Old8Lang.Tests.Conformance/FileBridge

共享文件入口的唯一行为桥接。

来源：`TestFiles/Conformance`、`Old8Lang.Tests/Conformance/FileBridge`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/Infrastructure

契约设施为本项目私有，不提升到 Shared。

来源：`Old8Lang.Tests/TestInfrastructure`、`Old8Lang.Tests/Conformance/ConformanceHarness.cs`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Conformance/FrameworkTests

用假适配器和少量真实路径防止测试框架误判。

来源：`Old8Lang.Tests/TestInfrastructure/ConformanceFrameworkSelfTests.cs`、`Old8Lang.Tests/Conformance/ScenarioInventoryTests.cs`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Values

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/TypeSystem

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Binding

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Interop

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Async

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Concurrency

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Diagnostics

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Observability

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Runtime/Performance

共享机制单测，不启动生产后端或注册官方模块。

来源：`Old8Lang.Tests/Runtime`、`Old8Lang.Tests/TypeSystem`、`Old8Lang.Tests/InstanceMethods`、`Old8Lang.Tests/Diagnostics`、`Old8Lang.Tests/Concurrency`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Interpreter/Execution

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Interpreter/Debugging

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Interpreter/Performance

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Compiler/IlGeneration

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Compiler/Async

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Compiler/Lifecycle

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Compiler/Artifacts

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Compiler/Performance

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/VirtualMachine/Bytecode

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/VirtualMachine/Execution

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/VirtualMachine/Debugging

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/VirtualMachine/Lifecycle

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/VirtualMachine/Performance

仅保留此后端机制；程序外部结果契约迁 Conformance。

来源：`Old8Lang.Tests/Interpreter`、`Old8Lang.Tests/Compiler`、`Old8Lang.Tests/VirtualMachine`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Backends/Infrastructure

按后端拆分的机制夹具，不依赖 Conformance 测试程序集。

来源：`Old8Lang.Tests/AstLegacyExtensions.cs`、`Old8Lang.Tests/ModuleRegistration.cs`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/File

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/Math

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/Time

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/Crypto

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/Csv

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/Vector

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/Regex

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/TemplateEngine

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Standard/System

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Net/Tcp

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Net/Http

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Net/WebSocket

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Net/Mqtt

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Database/InMemory

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Database/Sqlite

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Database/MySql

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Database/Postgres

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Database/Orm

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Serialization/MessagePack

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Serialization/Protobuf

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Serialization/Factory

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/MachineLearning/Data

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/MachineLearning/Training

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/MachineLearning/Prediction

直接调用库的 C# 能力；语言绑定和三端一致性归 Conformance/Api。

来源：`Old8Lang.Tests/Libraries`、`Old8Lang.Tests/NetLib`、`Old8LangLib`、`Old8Lang.NetLib`、`Old8Lang.DatabaseLib`、`Old8Lang.SerializationLib`、`Old8Lang.MachineLearningLib`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Libraries/Infrastructure

库专用资源与服务协议夹具。

来源：`Old8Lang.Tests/Interpreter/Modules/Core`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.LanguageServer/Services

文档、索引、符号、诊断、格式与语义服务状态。

来源：`Old8Lang.Tests/LanguageServer`。

- 保留现有实际断言
- 请求生命周期、取消/版本、协议结果和错误的适用场景
### tests/Old8Lang.Tests.LanguageServer/Handlers

协议请求、编辑、导航、符号及可视化处理。

来源：`Old8Lang.Tests/LanguageServer`。

- 保留现有实际断言
- 请求生命周期、取消/版本、协议结果和错误的适用场景
### tests/Old8Lang.Tests.LanguageServer/Completion

补全上下文、特性、片段与协议；并发/压力按性能档。

来源：`Old8Lang.Tests/LanguageServer`。

- 保留现有实际断言
- 请求生命周期、取消/版本、协议结果和错误的适用场景
### tests/Old8Lang.Tests.LanguageServer/Protocol

真实 LSP 协议与进程通信流程。

来源：`Old8Lang.Tests/LanguageServer`。

- 保留现有实际断言
- 请求生命周期、取消/版本、协议结果和错误的适用场景
### tests/Old8Lang.Tests.LanguageServer/Integration

LSP 内部完整用户流程，保留在领域项目。

来源：`Old8Lang.Tests/LanguageServer`。

- 保留现有实际断言
- 请求生命周期、取消/版本、协议结果和错误的适用场景
### tests/Old8Lang.Tests.LanguageServer/Performance

LSP 产品性能与粗阈值测试。

来源：`Old8Lang.Tests/LanguageServer`。

- 保留现有实际断言
- 请求生命周期、取消/版本、协议结果和错误的适用场景
### tests/Old8Lang.Tests.Integration/Architecture

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/Hosting

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/Cli

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/ProjectSystem

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/Interop

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/BenchmarkTools

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/TestTooling

架构、宿主、CLI、项目和工具链验收；LSP 协议流程仍归 LanguageServer。

来源：`Old8Lang.Tests/Architecture`、`Old8Lang.Tests/ProjectManagement`、`Old8Lang.Benchmarks/Tests`、`.github/workflows`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期
### tests/Old8Lang.Tests.Integration/Infrastructure

集成领域的宿主与构建产物夹具。

来源：`Old8Lang.Tests/ProjectManagement`。

- 正常、边界、错误的适用场景
- 返回值/类型、输出、必要副作用与生命周期

## 增补规则

1. P0 以当前工作树逐方法审计，给现有测试和资源找唯一主归属；新增公开入口不能因本清单未列文件而消失。
2. 新增文件说明独立行为、为何现有文件不适合、关联的规则/API/场景及运行档。
3. 更新机器清单、本文分项统计、覆盖映射和 task.md，保留调整原因。
4. 不创建无内容占位文件；不为减少文件数合并不相关职责。
5. 完整继承的 LSP/Benchmarks 文件仍需审计实际断言；保留文件名不等于无条件保留所有旧逻辑。
