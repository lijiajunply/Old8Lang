# 验证计划与记录

## 2026-12-20 方案阶段

基线 `efe1e643`。本次未修改产品与测试代码，未执行构建、七项目门禁、性能档或 Nightly。

| 核查 | 结果 |
|---|---|
| 逐行提取 Todo 未勾选项，对照 task.md 的编号及行号 | 38 项一一对应，排除 L168 已关闭项 |
| 工作目录执行 `python3 tests/Tools/refresh_resource_index.py --check` | 通过，1412 个文件 |
| `git ls-files '*packages/OldLib/dll/*'` | 0 项，工作目录存在所列四个 DLL |
| 将 `git archive efe1e643 tests/Tools/refresh_resource_index.py tests/TestFiles` 解到独立空目录，在其中运行相同检查 | 退出 2，PackageIntegrationTest 和 ThirdPartyLibTest 各缺 Old8Lang.NetLib.dll、Old8LangLib.dll。T18 已复现，尚未修复 |
| 静态核对 T38 | VMNightlyPerformanceBenchmarks 使用单参。SemaphoreCreateFunction 与 API_REFERENCE 均为 initialCount 在前、maxCount 在后，与 Todo 中的顺序相反 |
| 静态核对 T27、T33、T31 | WhenAny 底层已调用 .NET WhenAny，尚不能认定总是取首项。LazySequenceCatalog 两项均为 2 至 2 个参数。跳过表三个旧名与保留类两个跳过标记需用新 TRX 对账 |

## 实施时执行

每批记录提交、系统与运行时、命令、退出码、发现数、失败及 Skip、runId、证据路径。保留首次失败。复跑结果单列，不覆盖失败。证据放本目录 artifacts 下，基准工具原生报告记录路径。

1. 构建并在原始失败模式留最小复现。新增语法严格按 `-s` → `-f` → `-il` → `-vm` 验证，上一级未通过即停。Parser 语料放 tests/TestFiles/Parser/Syntax，后端用例放 tests/TestFiles/Backends 对应目录并配 xUnit。跨模式文件在 tests/TestFiles/Conformance/manifest.json 登记入口、资源和期望。负例文件末行写 error，断言错误阶段、代码、行号。
2. 新增或修改契约时同步 syntax-catalog 或 api-catalog，运行 ScenarioInventoryTests 后执行 `python3 tests/Tools/update_scenario_catalog.py`，再跑完整 Conformance。作用域、宿主装配变化加跑 Architecture。按实测更新模式矩阵，CHANGELOG 只收用户可见语法和 API 变化。
3. 偶发项按单项、同项目、完整门禁对照，保留失败种子、顺序、线程、标准输出和错误。T01 使用 O8_AWAIT_SEED=20261206，对比 O8_AWAIT_PROBE=0/1 并保存 IL 和事件。每轮先做一次可控交错与一次原场景对照，无新增信号则保持观察。并发、耗时及 GC 压力标 Performance，在性能档复验，不靠增加等待、放宽断言或反复重试验收。

以下命令从仓库根运行，按变更范围选择。对账使用本次默认档的实际 runId。

```bash
dotnet build Old8Lang.slnx -c Release
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ScenarioInventoryTests"
python3 tests/Tools/update_scenario_catalog.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/reconcile_results.py --run-dir "tests/artifacts/<runId>"
python3 tests/Tools/refresh_resource_index.py --check
python3 tests/Tools/run_tests.py --profile performance --gate strict
dotnet run --project Old8Lang.Benchmarks -c Release -- --vm-report-nightly
```

## 后续记录模板

| 编号与提交 | 修前失败及证据 | 修后命令与结果 | 回归与门禁 | 状态与剩余风险 |
|---|---|---|---|---|
