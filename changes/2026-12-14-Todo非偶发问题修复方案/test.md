# 验证记录与实施期测试计划

## 2026-12-14 方案基线

提交 `9dceaa11`，本机 SDK `11.0.100`。

| 已执行命令 | 结果 |
|---|---|
| `python3 tests/Tools/check_layout.py` | 失败，唯一列出的未登记资源为 tests/TestFiles/Integration/Projects/PackageIntegrationTest/.old8ide/session.json。原两项已在索引中 |
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore` | 通过，0 警告、0 错误。使用本机现有还原产物 |

本次未执行全量构建、后端探针、解析基准或七项目默认档。下列均为实施期验收要求。

## 分项验证

- R1/R2 在隔离副本运行两次 `python3 tests/Tools/refresh_resource_index.py`，比较两次索引内容，检查首次差异仅含预期资源。再运行 `python3 tests/Tools/refresh_resource_index.py --check` 和布局检查。
- I1–I3、V1 按 [设计](design.md) 构造最小入口与依赖模块，依次运行 `dotnet run --project apps/Old8Lang.App -- <模式> <入口文件>`，模式顺序为 `-s` → `-f` → `-il` → `-vm`。逐级通过再继续，记录 stdout、退出码、失败阶段、错误码与行号。预期值见 [范围表](spec.md)。
- 后端机制用例放 Backends，专用文件放 tests/TestFiles/Backends/Compiler 或 VirtualMachine。跨模式入口、依赖和期望在 tests/TestFiles/Conformance/manifest.json 登记。按 [测试指南 §3](../../Docs/TESTING_GUIDE.md#3-清单已知缺陷与门禁) 运行 ScenarioInventoryTests 后刷新场景目录。
- P1 的最小语料放 tests/TestFiles/Parser/Syntax，运行 Parser 测试。对 TestData 中 small_script_500、medium_project_3000、large_script_5000 三份 .old8 分别执行 Tokenize → new LangParser(tokens, code).ParseProgram()，记录输入、声明数及末尾声明。成功解析单独验收，性能测量归 Performance 档。

## 最终门禁

```bash
dotnet build Old8Lang.slnx -c Release
python3 tests/Tools/check_layout.py
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

实施时按编号追加提交、命令、修前失败、修后结果和日志位置。暂缓项若影响门禁，保留首轮结果并单列影响，不放宽断言或新增豁免。
