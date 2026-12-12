# 验证计划与本轮记录

## 1. 本轮记录（规划）

2026-12-12；HEAD `9232c808`。开始时 `git status --short` 无输出。

本轮仅静态阅读和文档核对：

- 统计 Todo 顶层复选项 158 条（157 未完成、1 已完成）；另识别未复选观察 U159。逐编号映射覆盖且无重复 ID，归入 18 个工作包；未认定独立根因数量。
- 查看 `TestFiles/_test_runner_common.sh`：识别末行包含 error 后仍将原文件传入 CLI，预期失败分支接受一般非零退出码；静态确认无法验证目标失败阶段，没有运行程序证明每个现有负例受影响。
- 查看调查起始时的 Conformance、文件桥接和 KnownDefectLink 使用位置；当时测试职责收敛任务文件仍为规划，`tests/` 不存在。收尾发现本轮之外的并发迁移已创建该目录并迁移 Parser 等文件；迁移完成度未验证，实施入口需重新核对。
- 核对开发流程 §1/§3/§4.1、测试指南 §1.1/§3.3/§3.4/§4.1、MODE_SUPPORT 运算/类型和已知差异、Grammar match/扩展方法相关段落。
- 静态核对通过：6 份规划文件的本地链接目标存在；T001–T158 完整且唯一，U159 已收录；Todo 内容哈希与盘点一致。`git diff --check` 未输出错误。本轮写入范围仅这 6 份文档及 AGENTS.md 索引一行；收尾工作区另有并发测试迁移改动，全部保留，没有作为本轮实现或验证结果。

未运行构建、xUnit、CLI、性能或真实环境测试；未新增/修改测试；未验证历史缺陷在本版本是否仍可复现。本文后续命令都是实施计划，不能计为本轮通过记录。

## 2. 后续证据格式

每个子项记录：来源 T/U ID、子问题 ID、HEAD/工作树差异、系统/.NET 版本、源码与依赖、入口（CLI/进程内）、模式、预期阶段/错误码/行号、预期值和语言类型、实际结果、stdout/stderr、退出码、清理结果。随机/异步场景增加 seed、受控完成顺序和失败转储。

失败证据与修复后证据分开保存到 `artifacts/<阶段>/<子项>/`；原始日志不覆盖。失去的 /tmp 探针由 Todo 描述重建并注明，不冒称原始源码。不得仅打印结果不作断言，或通过有缺陷的 Assert 验证其自身。

## 3. 必测矩阵

| 风险 | 最少覆盖 |
|---|---|
| 负例设施 | Parse/Compile/Execute 目标失败；错误阶段、错误码、行号各一条不匹配；宿主异常、崩溃、超时、零发现、意外通过 |
| 写入与 del | 全局/局部/形参/成员/捕获；直接/块内/闭包；null/错误非 null/正确值；删除前后；const；失败后旧值不变 |
| match | 变量/类型/tuple/结构/范围；类型不匹配、guard 真/假/抛错；外层局部/形参/捕获同名；无命中；await guard |
| IL 发射 | 表达式/语句上下文；void/值返回；异常区 return；native 数组；反射合法/非法接收者；内存执行及适用的持久化路径 |
| 类分派 | 两级/三级；继承直接调用/各层 super；init/实例方法；接口默认/覆盖/缺失；父 mixin 字段和方法 |
| 集合与元组 | 空/一/多元素；嵌套；顺序、个数、值和语言类型；带初值与无初值；转换后实例方法；不只比较 ToStr |
| 调用 | 缺参/多参/命名/重复命名/位置混用/params/默认值；回调捕获；泛型显式/推断/约束失败 |
| 生命周期 | 正常耗尽/break/return/throw/cancel；finally 次数与顺序；测试自有资源归属；跨宿主隔离 |
| 异步 | 同步完成/明确挂起/线程池完成；成功/失败/取消；副作用、Result 和实例隔离；不依赖墙钟 sleep 排序 |
| 模块与互操作 | 直接/别名/选择性导入；重复/嵌套；源目录不同于 cwd；CLI/进程内；语言调用和直接 C# 库测试分别记录 |

矩阵按问题挑选，不要求每个补丁做全笛卡尔积。先补定向反例，再补有界的交互组合。

## 4. 实施时命令与顺序

以下为调查起始时的命令模板。收尾已有并发测试迁移，E0 必须先确认实际项目、资源与脚本位置，再替换命令；不应直接假定旧项目仍包含全部用例：

```bash
dotnet build Old8Lang.sln
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~<本批回归类>"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "Category=Conformance" --logger "trx;LogFileName=conformance.trx" --results-directory <本批证据目录>
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
```

修改模块装配或作用域派生时附加：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

修改/新增语法严格先语法，再解释，再 IL，再 VM，前一级不过不继续；用例分别位于 SyntaxTests、InterpreterTests、CompilerTests、VirtualMachine。跨模式文件契约同步 manifest，执行 `TestFiles/Conformance/run_conformance_tests.sh`。每批产生 TRX 后运行：

```bash
python3 Old8Lang.Tests/Conformance/Tools/conformance_report.py --trx <trx> --output <报告目录>
```

E1 负例设施完成后按语法 → 解释 → IL → VM 顺序复跑旧四套脚本，单独报告受假阳性影响的用例迁移结果；修复前不能把旧负例脚本“全绿”当作产品正确性证据。

涉及 GC、调度/耗时和内存测量的场景遵循 Performance 分档；必要的性能验证：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

默认档含 PerformanceSmoke。`--filter` 与 runsettings 是 AND，发现数为零不能计通过。外部服务与平台专项缺依赖时记录未执行，显式验收该专项则缺依赖即失败；不能用模拟成功替代 ML/数据库/序列化端到端能力。

## 5. 每批验收

同时满足：失败先证实、正确预期通过、相关模式和边界覆盖、默认档无新增回归、KnownDefectLink/ModeOverrides/catalog 与恢复维度对账、文档与原始 Todo 状态一致。已有失败单列并指向证据，不靠 Skip、宽泛豁免或修改预期隐藏。

E7 分别列出“产品严格正确性”“测试设施可信度”“未复现调查”“未执行环境”“待裁决/延期能力”结论。产品缺陷未全部解决时，不写“全部通过”或“全量完成”。
