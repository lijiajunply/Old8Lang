# 测试计划与验证记录

## 1. 本轮方案验证（2026-12-08）

范围：只读现状调查与方案文档编写，没有修改生产代码、测试代码、运行脚本或 CI。

已做静态检查：

- 按索引阅读 TESTING_GUIDE §1–§4/§6、DEVELOPMENT_WORKFLOW §1/§4.1、MODE_SUPPORT 支持矩阵与已知限制、API_REFERENCE 调用形式。
- 阅读跨模式语法/API 矩阵、模块导入测试、测试项目与 runsettings、SequentialCollection、Hosting 宿主入口、文件公共 runner 和 CI。
- 使用 `rg --files` 与 Python Path 递归统计现有源码和 `.old8` 文件，结果见 spec §2；不代表已运行或有效覆盖数。

没有运行 `dotnet build`、`dotnet test`、四套 `.old8` 脚本，也没有生成代码覆盖率。原因：本轮交付为方案，生产与测试实现未改；现有套件通过率、完整性和运行成本留待 P0 实测。不得将本文件作为重构完成或三模式已验证的证据。

文档最终校验：

- `git diff --check`：通过；新增五份文档另检尾随空白与 Markdown 围栏配对。
- Python 检查五个必需文件及其相对文件链接、本次新增 AGENTS/README 入口：通过。未对所有文档锚点做语义校验。
- 扩大检查至两个原有索引的全部相对文件链接时，发现两处既有失效目标：`Docs/ROADMAP.md` 与 `changes/2026-12-07-Todo确定性缺口修复方案/spec.md`；已记入 `changes/Todo.md`，未修复原链接，不将其计为本轮新增链接失败。
- 范围检查：仅新增五份方案文档、补两处索引入口和一条既有问题记录；未修改测试实现与生产代码。

## 2. 后续验证顺序（未执行）

1. P0 运行现有基线，记录版本、平台、环境、发现数、通过/失败/Skip、耗时与日志路径。
2. P1 验证框架反例必失败、真实三端试点正确通过；结果、类型、输出、副作用、错误阶段和隔离分别验证。
3. P2/P3 每批先检查清单与预期，再对照旧新套件；新增语法遵守解析 → 解释 → IL → VM 门禁。
4. P4 验证共享文件发现、入口/资源区分、预期输出、相对导入、末行标记准备、超时与崩溃分类、固定 seed 复现。
5. P5 验证 CI 过滤和发现数，主动制造缺映射/错误预期/未知差异确认失败，再恢复。
6. P6 运行全部适用档位，按 spec 逐条验收并记录未执行项，不以重试通过覆盖首轮失败。

## 3. 基线与收口命令（计划，尚未执行）

```bash
dotnet build Old8Lang.sln
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --list-tests
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --logger "trx;LogFileName=default.trx"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --collect:"XPlat Code Coverage"
```

文件套件从 TestFiles 目录按顺序运行（前级失败先处理，不继续新增语法验收）：

```bash
cd TestFiles
bash run_syntax_tests.sh
bash run_interpreter_tests.sh
bash run_compiler_tests.sh
bash run_vm_tests.sh
```

改变模块装配/作用域派生时另运行：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

未来公共套件的筛选命令由 P1/P5 在 Trait 实现后实测补入，当前不提供不存在入口的可执行承诺。默认 runsettings 与命令行过滤的 AND 关系必须验证，发现数为零不算成功。

## 4. 每阶段记录模板

记录日期/提交或工作区状态、契约范围、命令、平台/依赖、逻辑用例数、三端执行数、预期拒绝数、差异、失败、已知缺陷、环境未执行、耗时及产物路径。给出覆盖分母与缺口清单，最后说明本阶段是否满足门禁以及下一阶段是否可开始。
