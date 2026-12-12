# 现有文件盘点与 P0 操作手册

[legacy-file-baseline.json](legacy-file-baseline.json) 是 2026-12-12 当前工作树的只读静态快照，按路径记录 SHA-256、大小、候选职责和未审状态。它不是测试发现清单，也不是逐断言迁移映射。

## 当前数量与覆盖口径

| 范围 | 文件数 | 内容 |
|---|---:|---|
| Old8Lang.Tests | 764 | 742 个 C# 源码及 22 个项目/文档/配置/资源 |
| TestFiles | 1062 | 1020 个 .old8 及 42 个其他资源、脚本和文档 |
| Old8Lang.Benchmarks/Tests | 5 | 原 xUnit 测试源码 |
| 合计 | 1831 | 排除 bin、obj、TestResults 和 .DS_Store |

旧文件和目标文件不是一对一：一个旧文件可能拆到多个项目，一个目标文件也可能合并多个旧测试。现有静态哈希不是独立版本控制，须与 JSON 的 Git HEAD 和实际工作树一起使用；执行前对当前树重新采集并比较变更，不能把这份快照视为最新。

## P0 逐文件处理流程

1. 验证路径存在、内容指纹、是否被 solution、代码、脚本、CI、运行清单或其他资源引用。若内容变化，重审该项，保留来源版本。
2. 对 C# 列命名空间、测试类、Fact/Theory、数据提供者、Trait、Collection、fixture、是否涉及内部类型和全局状态；方法与数据行逐一定位真实断言、执行器与副作用。动态生成的数据行单列 provider。
3. 根据断言选择 Parser、Conformance、Runtime、Backends、Libraries、LSP、Integration 或 Shared；一个文件可拆多项。路径规则只能作为候选，不能自动确认目标。
4. 对 `.old8` 识别入口/辅助模块/手动/基准/后端 fixture，核对 `error`、stdout、错误阶段、资源引用、运行模式及是否需要真实进程；对二进制/脚本/配置核对生成方式、使用方与可复现性。
5. 在迁移清单中填 disposition、旧方法及数据键、逐观察目标、新 ID、目标路径、适用环境和保留/删除证据。无用项也记录判定依据；既有文件不因不在初始目标目录而自动被丢弃。
6. 旧项目编译或环境不足时记录未核验原因；可以先做不依赖它的工作，但受影响条目不可标为已替代。

## 特别审计清单

- `Language` 三端手写 runner 与 `EdgeCases` 混合解析/运行的测试；保留副作用和诊断。
- `Performance/LazyPipelineEvidenceTests.cs` 和 LSP 性能文件中混合的 Performance/PerformanceSmoke；按方法/数据行迁移。
- `Error/` 的异常创建、显示、包装；`InstanceMethods/` 的解析机制与语言 API 调用。
- `Conformance/Pilot` 的框架反例、真实后端与超时/进程清理；`conformance_report.py` 的全部校验职责。
- `TestFiles/Scripts`、`TestProjects`、`ManualTests`、`Library`、`.dll`、`.o8c`、环境配置及准备脚本；先确定资源与入口依赖。
- Benchmarks 五个测试文件逐方法核验，其中测量工具自测与产品 GC/性能验证分开；保留独立 benchmark 工作负载。
- 现有文件中的 xUnit Skip、静态全局初始化、Collection、测试集合和网络依赖均记录，不能因移动路径消失。

## 基线更新规则

统计脚本仅列文件、哈希、目录候选，不推断断言等价。P0 的审核记录单独用稳定条目标识；若审查导致候选路径变化，同步 file-inventory、file-layout、任务和计数。必须检查新增/删除/重命名而不是只复用这份旧清单。
