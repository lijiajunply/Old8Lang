# 测试计划与记录：性能基线与热点优化

## 1. 当前记录（2026-12-03）

本次仅新建计划文档并补入口索引，未修改运行时代码，未运行构建、xUnit 或性能基准。已检查文件结构、内部链接和差异空白；性能目标均为待阶段 1 校准的候选目标。历史 Debug 数据仅见 spec.md，不作为本任务的新基线。

## 2. 实施时执行

命令均在仓库根目录执行；脚本测试先进入 TestFiles。

```bash
dotnet build Old8Lang.sln --configuration Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --settings Old8Lang.Tests/performance.runsettings
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-quick
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-nightly
```

三端/C# 对照入口尚待阶段 1 实现与验证，完成后在此补充准确命令，不预写不存在的开关。性能测量避免与构建、其他测试或后台负载并行。

涉及模块装配或作用域派生时追加：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --configuration Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

新增/修改语法时严格按语法 → 解释 → IL → VM 逐级验证，前级失败停止；本任务默认不新增语法。后端优化运行对应专项与跨模式语义回归，阶段收尾运行四套脚本及默认 xUnit。测试文件按模式放对应目录，注释使用 //，输出用 PrintLine，负例末行 error。

墙钟耗时、GC/内存与并发性能用例标 Category=Performance；关键粗阈值才用 PerformanceSmoke，按实测值 5～10 倍设置。测试发现无关问题记入 changes/Todo.md。

## 3. 每次测量记录模板

- 日期、提交号、工作区改动、优化开关/配置、基线提交号。
- CPU、内存、OS、SDK/运行时、功耗模式和其他负载。
- 完整命令、输入规模、结果校验、预热/测量配置及初始化边界。
- 原始输出路径；Mean、Median、StdDev、Error、Allocated/op、GC；并发另记延迟分位数与采集方式。
- 同机前后变化、独立重复轮次及波动；无稳定收益则标“未证实”。
- 功能回归命令与结果、失败项、收益/代价、继续/回退决定。

## 4. 实测结果

尚未执行。后续在此追加阶段结果，保留失败与回退证据。
