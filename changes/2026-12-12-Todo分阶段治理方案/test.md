# 验证计划与本轮记录

## 1. 首版记录（历史规划，HEAD 9232c808）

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

## 4. 实施时命令与顺序（已切换七项目入口）

以下只作后续实施模板，本次没有执行。依据当前 TESTING_GUIDE §1–§4 与现有 CI，旧单测试项目及四模式 runner 不再作为入口。

```bash
dotnet build Old8Lang.sln --configuration Release
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~本批回归类"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --run-id todo-batch
python3 tests/Tools/conformance_report.py --trx tests/artifacts/todo-batch/Conformance/results.trx --app apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll --output conformance-artifacts/todo-batch --self-test
python3 tests/Tools/reconcile_results.py --run-dir tests/artifacts/todo-batch
```

每批使用独立 runId，报告紧接同轮测试执行，不混用其他轮次的 inventory、evidence 与 TRX；如指定非默认位置须同时传 `--inventory`、`--evidence`、`--run-id`。按改动选择 Parser/Runtime/Libraries/LanguageServer/Integration 的定向项目，单项目通过不算完整七项目验收。修复批次相关正确预期必须通过；全量历史基线另列，PR 接受不等于产品严格通过。

修改模块装配或作用域派生时附加：

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

新增/修改语法严格按语法 → 解释 → IL → VM 逐级验证，前一级不过不进下一级。Parser 资源在 `tests/TestFiles/Parser/Syntax/`，后端资源在 `tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/`，共享文件契约在 `tests/TestFiles/Conformance/` 并登记 manifest。CLI 项目静态查找实际位于 `apps/Old8Lang.App/Old8Lang.App.csproj`，后续手工探针应使用这个实际路径，不复用初版根目录命令。

公共契约进 `tests/Old8Lang.Tests.Conformance/{Language,Api}/`；更新后先执行 ScenarioInventoryTests，再运行 `python3 tests/Tools/update_scenario_catalog.py`。涉及旧断言替代时核对 migration-map/dedup-map，不恢复已退役四模式脚本。E1 复用文件桥接 PrepareSource/prepare_source 和门禁 self-test，验证 parse、compile、execute 错位及行号/路径，不重写已有能力。

必要专项与严格验收：

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --gate strict
```

性能档替换 runsettings 为 `tests/RunSettings/performance.runsettings`，默认档排除 Performance/EnvironmentRequired、包含 PerformanceSmoke。过滤档允许无适用用例的项目空，但整轮全空或显式单项目为空不能算通过。strict 可能被已有平台限定缺陷阻断，应完整报告，不声称本批引入。外部依赖未执行不能算通过；显式专项缺必需依赖按环境失败处理。

安全/LSP 专项后续先保留当前失败，再按项目支持版本做干净还原、依赖树/审计、正常策略 npm test 与 VSIX/服务打包；不用 warn 策略验收。Windows long 参数/返回需在 Windows 真正运行，基线 ID 虽含 IL，Todo 归为 VM extern，实施先核对真实测试和调用链再归因。

## 5. 每批验收

同时满足：失败先证实、正确预期通过、相关模式和边界覆盖、默认档无新增回归、KnownDefectLink/ModeOverrides/catalog 与恢复维度对账、文档与原始 Todo 状态一致。已有失败单列并指向证据，不靠 Skip、宽泛豁免或修改预期隐藏。

E7 分别列出“产品严格正确性”“测试设施可信度”“未复现调查”“未执行环境”“待裁决/延期能力”结论。产品缺陷未全部解决时，不写“全部通过”或“全量完成”。

## 6. 本次方案更新记录（HEAD ea056117）

2026-12-12，开始时工作树干净。本次没有实施产品修复，也未运行构建、xUnit、CLI、npm test、audit 或环境档。

- 相对初版源码按标题核对新增 109 条，原 158 条全部保留；当前 267 条复选项（266 未完成、1 已完成）及 U159。沿用原 ID，新增 T160–T268；扩展到 20 个工作包，补复合项拆分及阶段优先级。
- 阅读测试指南 §1–§4；静态核对七项目、目录、runner/报告参数及当前 CI。引用测试重构 test.md 已有迁移与三平台验收，不把这些历史运行计为本轮验证。
- C# 文件桥接 PrepareSource 与 Python prepare_source 已剥离末行标记，门禁已有阶段与精确缺陷自测；因此 T018 改为迁移闭环核验，不再安排修旧 runner。
- T167 旧文件不在原路径；当前 `ErrorHandlingRetainedTests` 使用 Sequential 与保存/恢复旧值，其他多个文件仍直接写 IlVerificationEnabled。本轮只记录实时搜索与隔离审查要求，不认定原竞态已全面解决。
- 新增 G19 依赖安全与 G20 LSP 退出；告警数量、受影响版本和失败环境仅引用 Todo，本轮未联网验证公告/修复版本或实际可利用性。
- 确认 CLI 项目当前实际在 apps/Old8Lang.App，更新计划命令。没有修改 AGENTS 中其他无关历史入口，也未修改 Todo、archive 或测试代码。

收尾时其他工作新增 T268（手动脚本根定位），已纳入本次增量。期间工作区另有应用/扩展库迁移改动；本轮只写本 change 的六份规划文档，未改动或回滚其他文件。所有现状以此次静态检查快照为准，实施前仍需核对实际布局。

静态核对通过：267 条来源映射完整且 ID 唯一，行号/标题/状态与 Todo 对应，原 ID 保持，20 个工作包计数一致，Todo 哈希吻合，六份文档本地链接目标存在，范围内 git diff --check 无错误。没有产品行为测试通过声明。

## 7. E1 首批实施记录（2026-12-12）

环境：macOS arm64，.NET SDK 10，HEAD `d18b93ec` + 本次工作树改动。命令均使用 Release 配置；本机 `dotnet` 需显式加入 `/usr/local/share/dotnet`。

### 7.1 T094 全局 Assert

失败先证：修复前 IL 的 `AssertFunction.GenerateIlInternal` 只发 `Ldc_I4_1`、VM 的 `ExecuteInVMInternal` 只返回 `true`，不等断言在两端静默通过（Todo 原记录 + 代码位置 `Old8Lang.Runtime/GlobalFunctions/Implementations/UtilityFunctions.cs`）。

修复后探针（`/tmp/t094_pass.old8`、`t094_fail.old8`、`t094_list_fail.old8`）：
- `-f` / `-il` / `-vm` 的通过用例输出 `assert-ok`、退出 0（含 `Assert([1,2],[1,2])`、整数与浮点）。
- 三个模式的不等用例均输出 `[ASSERTION_ERROR] 断言失败: 期望 2，但得到 1`、退出 1，后续语句未执行。
- 列表不等用例三模式均报 `期望 [1, 3]，但得到 [1, 2]`。
- 消息格式化收尾后重建 App 复跑：三模式均只出现一次 `断言失败:` 前缀，数组显示为 `[1, 3]` / `[1, 2]`（不再出现 `System.Object[]`）；同批 Conformance 48/48 通过。

Conformance：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --filter "FullyQualifiedName~ApiGlobalFunctionsConformanceTests"` 通过；`API-GLB-017-N1` 已移除 `KnownDefectLink`，IL/VM 也按 Execute / `ASSERTION_ERROR` / `AssertionError` 的期望失败；`API-GLB-020-N1` 通过用例三模式通过。

### 7.2 T096 Vector 伪入口

`tests/Catalog/api-catalog.json` 的 8 个 ID（162/164/178/180/183/194/196/199）加 `"phantom": true`；`ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts` 读取目录并逐个断言该标记。与 7.1 同批 Conformance 41/41 通过。

### 7.3 T017/T028 VM 内存测量

`VMMemoryUsageTests` 辅助方法增加 `GC.GetAllocatedBytesForCurrentThread()` 差值；10 处 `memoryIncrease > 0` 改为 `allocated > 0`；`MemoryUsage_ObjectRelease_MemoryReclaimed` 改为强制完整 GC 前后 `GC.GetTotalMemory(true)` 的保留量 < 1 MB，不再比较「GC 后 < 峰值 × 1.5」。

命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --configuration Release --settings tests/RunSettings/performance.runsettings --filter "FullyQualifiedName~VMMemoryUsageTests"` → 27/27 通过。

### 7.4 T167 IL 验证开关隔离

当前 `IlCompilerOptions` 用 `AsyncLocal<bool?>` 承载开关；全仓写入者复核（`StringInstanceMethodIlTests`、`InExpressionCompilerTests`、`DynamicObjectComparisonIlTests`、`ListAddConcurrencyIlTests`、`ConcurrencyIdArgumentIlTests`、`GenericNullableIlRetainedTests`、`SpawnTests`、`Async*`、`Task*`、`ILVerificationTests` 等）均在各自测试的异步上下文内写/还原，`ErrorHandlingRetainedTests` 已保存并恢复前一值。原 Todo 所指 `ErrorPropagationTests` 文件在当前版本不存在。

新增 `tests/Old8Lang.Tests.Backends/Compiler/Unit/IlVerificationIsolationTests.cs`：子任务置 false 并等待时父上下文仍读到 true；父显式置 true 后子任务仍读到 false（若开关是静态 bool，两处断言都会失败）。命令：`dotnet test ... --filter "FullyQualifiedName~IlVerificationIsolationTests"` → 1/1 通过。

### 7.5 T018 负例标记迁移闭环

`FileConformanceBridgeTests` 7/7 通过：`PrepareSource` 在调用 CLI 前剥离末行 `error` 并保留行号；`FILE-ERROR-001` 按 manifest 断言 Parse 阶段、`SYNTAX_ERROR`、`SyntaxError`、line 4，覆盖三模式与 CLI 验收。旧四模式脚本未重建。

### 7.6 T166 失效链接

`AGENTS.md:202`、`Docs/MODE_SUPPORT.md:633`、`Docs/README.md:62` 改为存在目标；`grep -rn "Docs/ROADMAP.md" AGENTS.md Docs` 无命中；新目标 `test -f` 存在。

### 7.7 T268 手动脚本根定位

三个脚本根上溯分别改为 `../../..`、`../../../..`、`../../../../..`；`prepare-dlls.sh` 目标改为 `tests/TestFiles/Integration/Projects/<fixture>/packages/OldLib/dll`；README 命令改为仓库根调用。`bash -n` 三者通过，三处上溯实测均落在含 `Old8Lang.sln` 的仓库根。

### 7.8 T069/T099 资源快照

`VmLifecycleRetentionTests` 位于 `Sequential`（`DisableParallelization = true`），断言为逐项不超过基线。定向运行 3/3 通过；完整 Backends 默认档并行回归见下节追加。

### 7.9 完整 Backends 并行回归

命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --configuration Release`（默认档，并行）。

结果：Failed 0，Passed 1649，Skipped 2（`ErrorHandlingRetainedTests` 的两条 StackOverflow 用例按既有 Skip 保留），Duration 33 s。
`VmLifecycleRetentionTests` 与 IL 验证隔离用例在并行档下均通过，T069/T099 的资源所有权与「逐项不超过基线」断言没有出现并行抖动。


## 8. E2 首批实施记录（2026-12-12）

环境：macOS arm64，.NET SDK 10，基线 HEAD `62542f18`。所有探针在 `-f`/`-il`/`-vm` 三模式跑一遍，命令均为 Release。

### 8.1 T015 注解守卫异常污染调用方栈

失败先证：`/tmp/o8e2/t015_assert.old8`（函数内 `x:int` 在 try 中写 `"bad"` 被 catch，随后 `Assert(5, thrower())`）。

- 修复前 `-vm`：`ASSERTION_ERROR 断言失败: 期望 5，但得到 bad`，退出 1 —— catch 后守卫抛出的残值顶替了调用方实参。
- 修复：`BytecodeVisitor.Statements.Basic.cs` 普通赋值守卫与 `EmitRestDestructuredTypeCheck` 在 `Throw` 前 `Pop` 掉 `Dup` 副本（与只读变量路径一致）。
- 修复后 `-vm`：输出 `done`、退出 0；`-f` 同样通过。`-il` 仍输出 `bad`，属另一条既有缺口（IL 注解写入无守卫，Todo 单独条目），不在本项范围。

### 8.2 T026/T151 类型模式守卫栈失衡

失败先证：`/tmp/o8e2/t026_guard.old8`（`case px:int if px > 10` 传 `"no"`）。

- 修复前 `-vm`：`STATE_ERROR 求值栈为空：指令 JumpIfTrue`，退出 1；`-f`/`-il` 输出 `0`。
- 修复：`GenerateTypeMatchCode` 在类型不匹配分支补压 `false`，守卫结果路径 `Jump` 越过补值，保证外层 `JumpIfTrue` 恰好消费一个布尔。
- 修复后 `-vm`：`judge("no")=0`、`judge(20)=20`、`judge(5)=0`，与 `-f`/`-il` 一致。

### 8.3 回归

新增 `VMMatchGuardStackRetainedTests`（类型不匹配/守卫真/守卫假）与
`VMAnnotatedLocalAssignmentRetainedTests.GuardCaughtInCallee_DoesNotPolluteCallerOperandStack`。
命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~VMMatchGuardStackRetainedTests|FullyQualifiedName~VMAnnotatedLocalAssignmentRetainedTests"` → 7/7 通过。

### 8.4 T168 Thread.Then continuation 共享作用域竞态

失败先证：`/tmp/o8e2/t168_race3.old8`，continuation 在后台 `heavy -> contBody`（睡眠 50ms）期间，主线程调用 `mainWork -> slow`（睡眠 120ms）压栈/弹栈；两端共用主管理器作用域栈。
在临时还原 `ThreadThenMethod` 的 HEAD 版本上连跑 5 次，第 4 次复现 `NAME_ERROR 名称 'acc' 未定义`（20:12），与历史 CI 的 `t7` 未定义同类。

修复：`ThreadThenMethod.ExecuteInternal` 在注册时（主线程）`Clone()` 管理器，后台 continuation 的冻结与 `Run` 全部改用该克隆；全局作用域仍按现有克隆语义共享，闭包可见全局变量。

修复后同一探针连跑 20 次：0 失败。新增 `ThreadThenScopeIsolationRetainedTests`（同一场景连续 3 轮），定向运行 1/1 通过（Duration 3 s）。

### 8.5 T214 循环导入栈溢出（IL/VM）

失败先证：`/tmp/o8e2/circ/{a,b,main}.old8`（a ⇄ b 互相 import，main 导入 a）。

- 修复前：`-f` 正常报 `[IMPORT_ERROR] 循环依赖检测到`、退出 1；`-il` 退出 139、`-vm` 退出 134（进程级栈溢出，无诊断）。
- 修复：IL 在 `VisitImportStatement` 用 `LocalManager.ModuleImportStack`（绝对路径集合）拦截重复展开，抛 `ImportError`；VM 的 `ModuleRegistry` 暴露正在加载集合，子模块虚拟机创建时把父级 `_loadingModules` 标记带入，`MarkModuleLoading` 命中即报循环依赖。
- 修复后：`-il` 编译期报 `[IMPORT_ERROR] 检测到循环依赖：模块 'a' 正在导入中`、退出 1；`-vm` 报 `[IMPORT_ERROR] 加载模块 'a' 失败: ... 正在加载中`、退出 1；无崩溃。
- 回归：新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/CircularImportRetainedTests.cs`（IL 循环、VM 循环、非循环链仍可导入运行），定向运行 3/3 通过（Duration 255 ms）。

### 8.6 T049/T146 多级继承 super 分派栈溢出（VM）

失败先证：`/tmp/o8e2/t049_inherit.old8`（Puppy → Dog → Animal）与 `/tmp/o8e2/t146_super.old8`（C → B → A 链式 `super`）。

- 修复前：`-vm` 进程级栈溢出（退出 134），`-f`/`-il` 输出 `Dog:Bud`、`puppy`、`A-super+B+C`。
- 根因：`CallSuperMethod` 以运行期类（`BytecodeObjectInstance.ClassName` 是最派生类）为分派起点，找父类后再次命中同一方法形成自递归。
- 修复：先在当前调用帧所属的类（按 `frame.Function` 反查 `ClassMetadata.Methods`）确定声明类，再从其 `BaseClassName` 逐级向上查找目标方法，带 visited 集合防环。
- 修复后：`-vm` 输出 `Dog:Bud`/`puppy`、`A-super+B+C`，与 `-f`/`-il` 一致；回归见 8.8 的 `E2ExecutionIntegrityRegressionsTests`（T049/T146 两例，三模式）。

### 8.7 T186/T194 联合类型 GetType 与 void 比较的非法 IL（IL）

失败先证：

- `/tmp/b5probe/union2.old8`：`value.GetType().Name`（`value:int | string | bool`）在 `-il` 运行期 `RUNTIME_ERROR Bad IL format`。
- `/tmp/b7probe/voidnull.old8`：`nothing() != null` 在 `-il` 编译期 `IL001 无效的IL代码: Common Language Runtime detected an invalid program`。

修复：

- 联合类型形参在 IL 侧静态类型被下调为 `object`，类型推断对 object 接收者仍返回 `System.Type`，导致对抽象 `Type::get_Name` 发 `call`。推断在静态类型为 object 时不再给出 `System.Type`，调用点按动态接收者处理。
- `void` 函数调用原先不压值，比较运算按值类型/引用类型分类时栈失衡。IL 调用点现统一压入 `VoidLangValue.Instance`（动态委托、异步状态机、普通 call 三条路径），`void` 函数体内裸 `return` 前补 `Pop`；类型推断把 void 调用结果映射为 `VoidLangValue`。

修复后：

- `union2.old8` 三模式均退出 0，IL/VM 输出 `Int32,String,Boolean`；解释器仍输出 `IntLangValue,...`，`GetType().Name` 三模式文本统一留待 E4。
- `voidnull.old8` 三模式均输出 `void=true`。

### 8.8 T244/T261 元组索引赋值与非法索引的无效 IL（IL/VM）

失败先证：

- `/tmp/o8e2/t244_tuple_assign.old8`：`t[0] <- 9` 在 `-f` 生效（`(9, 2, 3)`）、`-vm` 报 `TYPE_ERROR 无法对类型 Tuple 执行索引赋值`、`-il` 编译期无效程序。
- `/tmp/o8e2/t261_index.old8`：`arr[1.5]`/`arr["x"]` 在 `-f` 报 TypeError；`-il` 编译期 `IL001` 无效程序；`-vm` 分别静默截断（得 `3`）与抛 CLR `FormatException`。

修复：

- `LangListItem.EmitIntIndex` 与 `DotOperatorILHelper.EmitIntIndexConversion` 在索引静态类型不是 int 时不再原样发 `call GetListItem(IList, int32)`：先 `Pop` 已加载的索引值，再发 `IlTypeErrors.ThrowIndexTypeMismatch`（运行期 `TYPE_ERROR`，返回 int 占位保持栈形）。
- 元组索引赋值在 IL 编译期由类型推断守卫直接报 `INVALID_OPERATION_ERROR 无法对类型 tuple 执行索引赋值`。
- VM 的 `GetIndex`/`SetIndex` 对数组、`IList`、`ILangList`、字符串、元组校验索引必须是 int/long，否则报 `TYPE_ERROR 索引类型不匹配`。

修复后：

- `t244_tuple_assign.old8`：`-il` 编译错误 `无法对类型 tuple 执行索引赋值`；`-vm` 同前报 `TYPE_ERROR`。解释器仍允许写入元组（`(9, 2, 3)`），元组可变性统一留待 E4。
- `t261_index.old8`：三模式均输出 `caught-float` / `caught-str`；IL 报 `类型不匹配: 期望 int，但得到 double。索引类型不匹配`。

回归：新增 `tests/Old8Lang.Tests.Backends/Compiler/E2ExecutionIntegrityRegressionsTests.cs`（T049、T146、T186、T194、T244 IL/VM、T261 IL/VM 共 8 例），定向运行 8/8 通过（Duration 397 ms）。

### 8.9 T227 默认参数垃圾值复验（未复现）

在 HEAD 上连跑 `/tmp/o8e2/t227_defaults.old8` 6 次，三模式输出稳定为 `123,923,983,987`，不再出现历史垃圾值（此前已由 `6e3d2e63` 修复）。该项剩余部分是跨模式错误码/文本统一（E4），本轮不改动、不勾选。

### 8.10 T160 LanguageServer 高危依赖告警（NU1903）

失败先证：`dotnet build Old8Lang.sln -c Release` 对 `Old8Lang.LanguageServer` 与 `tests/Old8Lang.Tests.LanguageServer` 报 NU1903，涉及 `System.Text.Json 11.0.0`（经 OmniSharp.Extensions.LanguageServer 传递引入）。对应公告：

- GHSA-jhxf-6qff-p2jg（CVE-2026-128145）：特制 JSON/CBOR 输入触发 CPU 拒绝服务，High 7.5。
- GHSA-mr7c-36pq-2g89（CVE-2026-136570）：无界 JSON 属性名缓存导致内存耗尽，High 7.5。

修复版本：11.0.1（10.x 线为 10.0.16）。修复：`Old8Lang.LanguageServer.csproj` 显式引用 `System.Text.Json 11.0.1` 覆盖传递版本，测试项目经项目引用继承。

修复后验证：

- `dotnet build Old8Lang.sln -c Release`：0 错误，无 NU1903/NU1902。
- `dotnet list Old8Lang.sln package --vulnerable --include-transitive`：29 个项目全部为「没有易受攻击的包」。
- `dotnet test tests/Old8Lang.Tests.LanguageServer`：556/556 通过（1 s）。

### 8.11 T232 `-> stream` 生成器被普通 for-in 消费（三模式）

失败先证：生成器体在 `yield` 后抛错、由顶层普通 `for-in` 消费的探针。

- `-il`：`RUNTIME_ERROR Entry point was not found`——普通 `for-in` 对只实现 `IAsyncEnumerable<object>` 的值发 `callvirt IEnumerable.GetEnumerator`。
- `-f`：异常路径下生成器 `finally` 打印两次；`for-in` 的清理 `Dispose → Close → Abort` 在异常已展开 finally 后又重放函数体。同时 `finally` 里对全局变量的赋值不回写（`CloneForGenerator` 深拷贝了全部作用域帧）。
- `-vm`：参数化生成器的错误路径曾报 `Int<Null`（槽位错位，已由 8.13 的 T237 修复覆盖）。

修复：

- IL `VisitForInStatement` 静态识别 `IAsyncEnumerable<object>`，改发 `IlAsyncLoopEnumerator.CreateBlockingEnumerator`；`BlockingEnumerator` 显式实现 `IEnumerator, IDisposable`（非泛型 `IEnumerator` 不继承 `IDisposable`，否则 finally 分支被 `isinst` 跳过）。
- 解释器 `AsyncGeneratorStateMachine.ExecuteStep` 在异常逃逸时置 `_completed`，外层清理时 `Abort` 不再重放函数体。
- `VariateManager.CloneForGenerator` 改为全局帧按引用共享（与 `Clone` 一致）、其余帧深拷贝并追加生成器专用帧；生成器形参改用 `SetParameter` 绑定到专用帧（避免写回外层同名变量）。

修复后探针三模式一致：`sum=3`；`break`/异常路径 `finally` 各执行一次；未消费的 stream 保持惰性（`-f`/`-il`/`-vm` 均无 body 输出）。

回归：新增 `tests/Old8Lang.Tests.Backends/Compiler/Async/StreamGeneratorConsumptionTests.cs`（普通 for-in 求和、break 清理、异常传播与 finally 计数、async 块消费、同步生成器 finally 写回共 5 例），定向 5/5 通过；`Old8Lang.Tests.Backends` 全量 1670 通过、2 跳过（性能档用例）。

### 8.12 T233 `stream <- async { yield }` 绑定（三模式）

失败先证：

- `/tmp/t233a.old8`（`stream <- async { yield 1..3 }` 后普通 for-in）：`-il` `RUNTIME_ERROR Entry point was not found`。
- `/tmp/t233b.old8`（同一绑定在异步函数内用 `async for-in` 消费）：`-il` `Unable to cast 'IlAsyncGeneratorStream' to 'AsyncStreamLangValue'`——变量槽按解释器侧类型声明，加载时按该类型强转。

修复：

- `TypeInferenceVisitor.VisitAsyncStreamExpression` 返回 `IAsyncEnumerable<object>`，与 IL 代码生成的实际类型一致；变量槽与 for-in 分支随之一致。
- 同一程序内两个 `async { }` 在 IL 报 `Duplicate type name within an assembly`：启动器类型名 `AsyncGenStarter_{funcName}` 对匿名块重名，补 Guid 后缀。

修复后 `sum=6`（普通 for-in、`async for-in`）、`break` 与异常路径 `finally` 各一次，三模式一致；回归见 8.11 的第 4 例。

### 8.13 T237 同一异步函数内多个 async 生成器（VM）

失败先证：`/tmp/t237.old8`（`first(9)` 与 `second(3)` 相邻声明）。

- 修复前 `-vm` 报 `Int<Null` 比较 / `Null%Int`；`-f`/`-il` 输出 `a=9`、`b=0..2`。
- 根因：`BytecodeCompiler` 进入生成器函数体时用 `EnterScope()` 建子作用域，与外层共用 `LocalSlotAllocator`；同作用域内后声明的生成器形参从非 0 槽位开始，而运行期仍按 `Arguments[i] -> Locals[i]` 绑定。

修复：生成器函数体使用独立槽位空间 `_scopes.Push(new Scope(null))`，恢复形参从槽位 0 绑定。

修复后三模式输出一致：`a=9`、`b=0`、`b=1`、`b=2`；回归 `VMGapRegressionTests` 的 `AsyncGenerators_DeclaredInSameScope_KeepIndependentParameters`、`AsyncGenerator_SecondOneUsesParameterInArithmetic` 定向 2/2 通过。

### 8.14 T162 扩展依赖告警（部分完成，保持未勾选）

现状（`vscode-old8lang`）：

- `npm audit --omit=dev`：`found 0 vulnerabilities`（运行时依赖干净）。
- `npm audit`：`11 moderate severity vulnerabilities`，全部落在 devDependencies 的 `glob <=14.0.5` / `minimatch 7.0.0 - 11.0.7` 传递链（`eslint@8.57.1`、`@typescript-eslint/*@5.62.0`、`@vscode/vsce@4.1.1`）。
- `npm run compile` 通过；语法与 LSP E2E 通过。

阻碍（无兼容修复，不计为完成）：

- `eslint@8.57.1` 自带 `glob 7`/`minimatch 3`，要修掉该公告需升级 ESLint 大版本，而 `@typescript-eslint@5.62.0` 的兼容区间上限为 ESLint 8。
- `@vscode/vsce@4.1.1` 固定依赖 `minimatch 10.2.6`，仍在公告范围内，没有可覆盖的兼容版本。

处理计划：待 ESLint/`typescript-eslint`（或 vsce）发布兼容版本后升级并复跑 `npm audit`；期间保持 dev-only，不引入运行时暴露。

### 8.15 G06 值语义批次：幂/异或/`is`/`as`/`len`（三模式）

失败先证（修复前，来自 Todo 既有记录与复跑探针）：

- `-vm` 的 `2 ^ 3` 返回 `Double 8.0`（`-f`/`-il` 为 `Int 8`）。
- `-vm` 的 `true xor false` 返回 `false`（其余模式 `true`）。
- `-vm` 的 `42 is double` 返回 `true`（其余模式 `false`）；`5 is not null` 报「右操作数必须是类型名称」。
- `-vm` 的 `7.9 as int` 为 `8`（四舍五入；其余模式截断为 `7`）。
- `-il` 的 `x is null` 返回 `false`（解释器 `true`）。
- `-vm` 的 `len(42)` 返回 `0`（解释器/IL 报错）。

修复：

- `VirtualMachine.Helpers.Arithmetic.cs`：整数底数与整数指数走整数幂，结果为 `Int`；任一侧为 double 才返回 `Double`。
- `VirtualMachine.Instructions.Type.cs`：`IsType("double")` 要求运行期值确为 Double（整数不再按可加宽匹配）；`Cast` 的 double→int 改为向零截断；`is`/`is not` 右操作数为 null 字面量时走 `IsNull`（`is not` 取反）。
- `BytecodeVisitor.Expressions.Operation.cs`：`xor` 改为真值不等，不再按相等比较。
- `TypeCheckILHelper.cs`：识别 `NullLangValue` / `ILiteralSyntax { Kind: LiteralKind.Null }`，左值按需装箱后与 `ldnull` 做 `ceq`（`is not` 取反）。
- `UtilityFunctions.cs`：VM 原生 `len` 对非集合/非字符串实参抛 `INVALID_OPERATION_ERROR 42 不是列表类型`，与解释器一致。

修复后探针（`apps/Old8Lang.App -f/-il/-vm`，三模式逐行一致）：

```text
/tmp/g06probe2.old8:
true / false / true / false / 8 / Int / true / false / 7
（x is null、x is not null、42 is not double、42 is not int、2 ^ 3、typeof、xor、42 is double、7.9 as int）

/tmp/powprobe.old8:
2 ^ 31 -> 2147483647 Int；2 ^ 40 -> 2147483647 Int（三模式一致）
2 ^ -1 -> -f/-vm 0.5 Double，-il 0 Int（新记 Todo「IL 负整数幂」）

/tmp/lenprobe.old8:
-f / -vm：3、4、INVALID_OPERATION_ERROR 42 不是列表类型
-il：编译期 INVALID_OPERATION_ERROR 类型 Int32 没有 Length 或 Count 属性
```

回归：`tests/Old8Lang.Tests.Backends/Compiler/CrossModeValueSemanticsTests.cs` 的 `NumericOperatorContracts_MatchAcrossAllThreeModes`、`NullIdentityCheck_MatchesAcrossAllThreeModes`、`LenOnNonCollection_ErrorsInVmLikeInterpreter`；三例均经 `RunAllThreeModes`（解释器 / IL / 字节码序列化后 VM）执行。

### 8.16 match 绑定作用域：解释器与 VM 不写穿外层（三模式）

失败先证：

- `typeGuard(5)`（`n <- 100; match v { case n:int if n > 10 -> n; case _ -> n }`）：`-f`/`-vm` 出 `5`，`-il` 出 `100`。
- `aliasParam(70, 5)` / `typeNoGuard(70, 5)`（`case px -> px` / `case px:int -> px`）：`-vm` 出 `70,70`，其余 `70,5`。
- `tupleArm((1, 3))`（`case (a, 2)` 失败后走 `_` 读 `a`）：VM 元组测试阶段即按名绑定，失败分支也改写外层 `a`。

修复：

- 解释器 `MatchCaseRuntimeExtensions.MatchType`：守卫绑定改 `SetLocal`，只写当前帧。
- VM `BytecodeVisitor.Expressions.Conditional.cs`：纯变量绑定、类型守卫、元组分支、结构模式分支统一在分支体 `EnterScope`/`LeaveScope`；元组测试阶段变量元素只 `Pop`，命中后由 `PublishTupleBindings` 在子作用域发布。

修复后 `/tmp/scope_probe.old8` 三模式输出一致：

```text
1,10
10,10
6
99
1
2
```

回归：`CrossModeValueSemanticsTests.TypeGuardAndCaseBindings_DoNotWriteThroughOuterVariables`、`TupleMatchBindings_DoNotLeakOnFailedOrSuccessfulArms`。

### 8.17 for-in 循环变量遮蔽与每轮捕获（三模式）

失败先证：

- 解释器 `for i in [1,2,3]` 后闭包读到末轮 `2/2/2`（IL/VM `0/1/2`）；外层同名 `i` 被循环变量改写。
- VM 循环变量在循环体作用域内复用外层槽位，闭包把槽位装箱后所有轮次共享同一单元。
- IL for-in 循环变量直接写同名 `LocalVar`，循环结束后外层局部/形参已被覆盖。
- VM 顶层 `(a, b) <- (1, 2)` 只建局部，`GlobalVariables` 不含 `a`/`b`。

修复：

- 解释器 `ForInStatementRuntimeExtensions`：循环体 `BeginIterationScope()`，标准路径（同步生成器、`ILangList` 单/多绑定、`RunDirectRange`）循环变量改用 `SetLocal`。
- VM `BytecodeVisitor.Statements.Loops.cs`：绑定前 `EnterScope`，每轮 `DeclareLocalVariable` + `RefreshLocalBinding`，循环体后 `LeaveScope`。
- IL `CompilerVisitor.Statements.cs`：新增 `BeginForInVariableShadow`/`EndForInVariableShadow`，在取得枚举器后把循环变量临时映射到遮蔽槽位，循环结束恢复原 `LocalVar`/`LocalVarTypes`。
- VM `BytecodeVisitor.Statements.Basic.cs`：顶层解构在脚本主函数作用域内 `DeclareGlobalVariable` + `StoreGlobal`。

修复后 `/tmp/scope_probe.old8`（含 `i <- 99` 外层遮蔽与 `f1/f2` 闭包捕获）三模式均为 `6`、`99`、`1`、`2`；`bytecode.GlobalVariables` 含 `a`/`b`。

回归：`ForInLoopVariable_ShadowsOuterBindingAndCapturesPerIteration`、`TopLevelTupleDestructuring_DeclaresGlobalSlotsInVm`。

### 8.18 默认档回归暴露的两处旧覆写与一处旧假设（Conformance/Backends）

默认档首次复跑（`run_tests.py --profile default --gate pr`）出现 3 例失败，均来自「修复后旧预期/旧假设不再成立」，不是产品回归：

- `SYN-OP-003-N2`：VM 旧 `ModeOverrides` 仍按缺陷期期望 `true xor false == false`。修复后 VM 与解释器/IL 同为 `true`，删除该覆写，统一走 `CommonExpectation`。
- `SYN-MOD-006-D1`：VM 旧 `ModeOverrides` 仍按缺陷期期望 `42.7 as int == 43`（四舍五入）。修复后三模式截断为 `42,3`，删除该覆写。
- `ConcurrencyIdArgumentIlTests.AllConcurrencyPrimitives_WithObjectTypedIdsAndNumericArgs_CompileAndExecute`：用例在 `for t in timeouts { ... break }` 之后直接读 `t`，依赖旧的循环变量泄漏；按新作用域语义补 `t <- 10` 作为外层绑定，循环后恢复为 `10`，同时覆盖「循环变量不写穿外层」。

修复后定向复跑：

```text
dotnet test tests/Old8Lang.Tests.Conformance --filter "OperatorContract_PassesThreeModes|ModuleTypeContract_PassesThreeModes"
  -> 87/87 通过
dotnet test tests/Old8Lang.Tests.Backends --filter "ConcurrencyIdArgumentIlTests"
  -> 4/4 通过
```

### 8.19 扩展 LSP 退出顺序与 DAP 路径（`vscode-old8lang`）

修复：

- `test/run-tests.js` 的 `locateBinary` 增加 `apps/<项目>/bin/{Debug,Release}/net10.0` 候选（应用已迁至 `apps/`），按文件存在性选择。
- LSP E2E 在 `exit` 通知后等待子进程 `exit` 事件（5s 超时）再释放连接；`finally` 先 kill 未退出进程再 `dispose`，避免销毁仍在写入的管道。
- 新增 `testLspRestartAndRepeatedClose`：同一工作目录重启服务并重复 `dispose`，验证 initialize/shutdown/exit 生命周期与退出码 0。

验证（Node.js 26.3.0，`dotnet` 需在 PATH）：

```text
npm test
  [PASS] TextMate grammar validation
  [PASS] Language Client <-> Language Server E2E over stdio
  [PASS] LanguageServer restart and repeated close
  [PASS] DAP Client <-> Old8Lang.App --dap E2E over stdio
All vscode-old8lang tests passed!  (EXIT:0)
```

首次运行因 shell 未包含 `dotnet` 报 `spawn dotnet ENOENT`，补 PATH 后通过；与代码无关。DAP E2E 此前因 `locateBinary` 仍查仓库根 `Old8Lang.App/bin/...`（迁移后应为 `apps/Old8Lang.App`）而失败，本批一并修复并纳入上述 4/4 通过结果。

### 8.20 最终全量复核（第三批收尾）

代码最后改动（IL for-in 遮蔽槽位补发删除标志）后重建并复跑七项目默认档：

```text
dotnet build Old8Lang.sln -c Release
  -> 0 警告，0 错误

python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
  Parser 999 / Interpreter 940 / Runtime 209 / Backends 1677 (2 skipped)
  Libraries 109 / LanguageServer 556 / Integration 148
  合计 4638 通过，0 失败，failures: []，EXIT:0
```

### 8.21 复检：三条既有记录在当前 HEAD 已修复

复检基准 `c5c6c0a1`，用最小探针在三模式实测，均未再复现，不新增产品代码：

| 条目 | 探针 | -f | -il | -vm | 结论 |
|---|---|---|---|---|---|
| T011 `del` 形参后重绑定 null | `func f(x:int){ del x; x <- getNull(); return x ?? "was-null" }` | was-null | was-null | was-null | 已修复 |
| T012 外层 `del` 后闭包写回 null | `x:int <- 5; g <- () -> { x <- getNull() }; del x; g(); PrintLine(x == null)` | true | true | true | 已修复 |
| T013 `try/catch` 内直接 `return` | `try { return 1 } catch (e) { return 2 }` | 1 | 1 | 1 | 已修复 |

对应 Todo 勾选与 inventory 状态已在同一批更新。

同批复检中仍未修复、进入第四批修复范围：

- T007 IL 无注解动态变量普通重赋 null 静默保留旧值（闭包写回变体已正常）；
- T008 IL 未知类型注解的非 null 值放行；
- T009 IL `list<int> <- null` 编译期拒绝（-f/-vm 接受）；
- T014 IL 块作用域/闭包写回注解局部变量无守卫。

### 8.22 第四批 VM：闭包捕获与嵌套函数作用域（T006/T163/T164）

复现基准 master `c5c6c0a1`，三项在 `-vm` 均失败、`-f` 正常；应用修复后 `-vm` 与解释器输出一致：

```text
T163 lambda 捕获 this 写私有成员
  -f : 1 2 3        -vm(修复前): ACCESS_VIOLATION_ERROR private 'count'
  -vm : 1 2 3

T164 函数类型形参 (int) -> int
  -f : 14 15        -vm(修复前): NotSupportedException 非常量默认参数表达式: LambdaExpression
  -vm : 14 15

T006 不同外层函数的同名嵌套函数
  -f : a b?         -vm(修复前): a b
  -vm : a b?
```

实现要点：VM 嵌套函数按所在外层作用域登记/解析；捕获的 `this` 保留成员访问上下文；参数解析先识别函数类型注解再判默认值。同时移除 `tests/Catalog/known-defects.json` 中 `DEF-CONF-SYN-FN-003-N4-VM`、`-N5-VM` 两条基线。

回归与验证：

```text
dotnet test tests/Old8Lang.Tests.Backends --filter "FullyQualifiedName~VMClosureScopeRegressionTests"
  -> 3/3 通过（VMClosureScopeRegressionTests.cs）
dotnet test tests/Old8Lang.Tests.Conformance --filter "FullyQualifiedName~FunctionsConformanceTests"
  -> 74/74 通过（含移除基线的 N4/N5）
```

说明：本批同时把子代理产出的 `del` 后闭包注解清除标记（`UpValueCell.AnnotationCleared`）合入；复检显示 T012 在当前 master 的顶层探针本已通过，该部分作为一致性加固保留。

### 8.23 第四批 IL：未知注解 / 引用集合 null / 注解写回守卫（T008/T009/T014）+ 旧解构槽位

修复前基线（master `c5c6c0a1`，三个探针均已复现，见 Todo 各条「现象」）：

```text
T008 y:NonExistentType <- 1     -f/-vm 拒绝；-il 输出 accepted
T009 l:list<int> <- null        -f/-vm 接受；-il 编译期「类型注解为 list<int>,但实际值不是列表」
T014 x:int 后 x <- "bad"        -f/-vm 写点抛类型不匹配；-il 放行（捕获槽位写坏后 InvalidCastException）
```

应用修复后（同命令、同一批探针）：

```text
-il y:NonExistentType <- 1   -> [TYPE_ERROR] 类型不匹配: 期望 NonExistentType，但得到 int
-il l:list<int> <- null      -> true
-il 块/闭包写回 "bad"        -> caught / caught（值保持原样）
-il 旧解构 [x,y] <- [5,6]    -> 11（定型槽位不再写坏）
-il const 目标 [z,w] <- ...  -> TYPE_ERROR「不能修改 const 变量 'z'」
-il 长度不足 [a,b,c] <- [1,2] -> caught 且 a/b/c 均为 0（原子失败）
```

实现要点：

- `TypeChecker.IsResolvableAnnotation` 结构解析内置/容器/函数/联合/泛型/已声明类；声明赋值点不可解析时先求值右值再抛 `TYPE_ERROR`，不再降级为 `object`。
- 声明赋值点为 null 字面量时跳过 `CollectionTypeValidator`，引用集合注解的 `<- null` 与 string/用户类一致接受。
- `SetValueToIl` 默认赋值、复合赋值、捕获/共享捕获与表达式结果路径统一调用 `EmitAnnotatedWriteGuard`：标量注解与右值静态类型不兼容时在写槽前抛错，`del` 清除后放行。
- 旧无 `..rest` 数组解构弃用 `GetOrCreateLocalVar(typeof(object))`，改为 `PrepareDestructuredTargetSlot` 槽位迁移 + `RestDestructuringRuntime.Stage` 先校验后写。

回归与验证（HEAD 工作树，含未提交改动）：

```text
dotnet build Old8Lang.sln -c Release      -> 0 errors（4 warnings，均为既有）
dotnet test tests/Old8Lang.Tests.Backends --no-build
  -> Failed: 0, Passed: 1684, Skipped: 2, Total: 1686
新增三模式用例：UnknownTypeAnnotation_NonNullValue_RejectedAcrossAllThreeModes、
  ReferenceCollectionAnnotations_AcceptNull_AcrossAllThreeModes、
  AnnotatedLocalWriteBack_BlockAndClosure_RejectedAndKeepsValue_AcrossAllThreeModes、
  AnnotatedLocalWriteBack_Uncaught_ThrowsTypeMismatchInAllModes
```

遗留（已记入 Todo.md）：T019 的 VM 侧 const 守卫仍缺；短解构三模式原子性不一致；VM 注解守卫异常后内联调用仍可能残留栈值。

全量默认档门禁（`run_tests.py --profile default --configuration Release --gate pr`，EXIT:0）：

```text
Parser 940  Conformance 999  Runtime 209  Backends 1686(2 skipped)
Libraries 109  LanguageServer 556  Integration 148
合计 4647，failed 0，failures []，knownDefectRecovered []，infrastructureErrors []
```

### 8.24 第五批前置：文档裁决 4 项（T031/T034/T035/T040）

只做契约裁决与文档修订，不改运行时代码。依据为 HEAD `8da2b05a` 上的三模式探针：

```text
T031 TypeOf(2147483647 + 2147483646)
  -f: Double   -il: Int   -vm: Int64（值均为 4294967293 / -3 / 4294967293）
  -> MODE_SUPPORT 的 IL 边界说明与对照表改为「解释器 double / IL 32 位回绕 / VM Int64」

T034 _ <- 1; PrintLine(_)
  -f: 运行期 NAME_ERROR   -il: 编译期 CompilerException   -vm: 运行期 NAME_ERROR
  -> MODE_SUPPORT 已知限制新增第 15 条；SYN-LEX-003-E1 既有 ModeOverrides[Il] 已表达该阶段差异

T035 [a, b, c] <- [1, 2]
  -> MODE_SUPPORT 明确「整体失败、不部分绑定」仅适用于含 ..rest 的剩余解构；
     无 .. 的固定位置解构差异另立 Todo 跟踪

T040 for x in [1, 2] { x <- x + 1 }
  -f/-il/-vm 均输出 ok，行为一致；裁决为允许（循环变量是每轮局部绑定）
  -> Grammar §5.4.4 由 ❌ 改为允许并注明语义
```

未运行测试（无代码改动）；文档改动需随下一次代码提交一并进入门禁。

### 8.25 G19 依赖供应链复核（T162 保留）

在 `vscode-old8lang/` 实测（Node v24，已有 node_modules）：

```text
npm audit --omit=dev  -> 0 vulnerabilities（运行时依赖 vscode-languageclient 无告警）
npm audit             -> 11 moderate / 0 high / 0 critical（仅开发工具链）
  根因与 fixAvailable：
    eslint 8 -> 10（rimraf/glob/flat-cache/file-entry-cache 均随其升级）
    @typescript-eslint/{parser,eslint-plugin} 5 -> 8
    @vscode/vsce 4 -> 3.9.1（major 标记，实为回退线）
```

结论：运行时供应链干净；余下均为开发期工具，修复需要 ESLint 大版本迁移（当前仓库未提供 ESLint 配置，`npm run lint` 无可用基线）。按 S0「记录不假关闭」原则保留 T162，后续单独立项完成 flat config 迁移与 lint 基线后再升级。

### 8.26 第五批：非布尔条件、循环外跳转、形参校验与 VM 结构化错误（10 项）

本批按「解析期能统一的先统一」推进，涉及 T038/T134/T172、T039/T135、T046、T047、T048、T042、T019，另附带修复无编号的「缺失程序集消息重复 .dll 后缀」。

```text
T038/T134/T172 非布尔条件（if 1 / if 0 / if ""）
  -f: InterpreterVisitor 要求 BoolLangValue，否则 TypeError
  -il: ConditionIlHelper.EmitStrictConditionOperand 装箱 + IlValueBridge.RequireConditionBoolean
  -vm: 新指令 JumpIfFalseStrict（0x4C），栈顶非 Bool 抛 TYPE_ERROR
  -> 三模式均报 TYPE_ERROR；回归 CrossModeDefectsRetainedTests.NonBooleanIfCondition_RejectedAcrossAllThreeModes

T039/T135 循环外 break/continue
  规则前移到解析期：StatementParser 在 ParserContext.LoopDepth == 0 时抛 SYNTAX_ERROR；
  循环体 EnterLoop、函数体 EnterFunctionBody、lambda 体重置循环深度，三模式 LangParser.Build 即拒绝
  -> 回归 ControlFlowStatementTests.ParseProgram_{Break,Continue}OutsideLoop_ThrowsSyntaxError、
     ParseProgram_BreakInsideLoopInFunction_IsAccepted

T046 VM 多余实参
  NormalizeArguments 增加上限校验，VM 现报 ARGUMENT_ERROR；
  IL 同项消息由「必需参数未全部提供」修正为多余实参描述（阶段差异保留在 MODE_SUPPORT 已知限制）
  -> 回归 CrossModeDefectsRetainedTests.ExtraPositionalArgument_RejectedAcrossAllThreeModes

T047 重复形参 / T048 params 位置
  解析期 ParameterListValidator（同步/异步函数共用）：重复形参名、params 唯一且末位、必须 array<T>、不得带默认值
  -> 三模式 LangParser.Build 即抛 SYNTAX_ERROR；回归
     FunctionParameterValidationTests.DuplicateParameterName_*、ParamsParameter_*

T042 VM const 重赋值错误码
  新增 ThrowError 指令（0xB8，类别 → TypeError/ArgumentError/InvalidOperationError）；
  只读重赋值发射 Pop + ThrowError("type", ...)，与解释器/IL 同为 TYPE_ERROR
  -> 回归 ConstReassignment_ThrowsStructuredTypeError_AcrossAllThreeModes

T019 旧解构路径 const 守卫（VM 侧收尾）
  固定位置数组解构与对象解构别名写入前检查 IsReadonlyName，命中 Pop + ThrowError("type", ...)；
  IL 对象解构补齐 EmitReadonlyAssignmentGuard。解释器错误码保持 INVALID_OPERATION_ERROR（与 del 共用校验，SYN-CTL-002-E3 既定契约）
  -> 回归 ConstTarget_InFixedPositionDestructuring_RejectedAcrossAllThreeModes、
     ConstTarget_InObjectDestructuring_RejectedAcrossAllThreeModes

无编号：缺失托管程序集消息重复 .dll
  DllPathResolver.ResolveDllPath / BuildErrorMessage 先剥已有 .dll 再拼扩展名与消息，候选路径不再出现 .dll.dll
  -> 回归 IlInvalidProgramDefectRegressionTests.MissingNativeAssemblyMessage_DoesNotDuplicateDllSuffix_AllModes
```

同批处理 IL 无效程序缺陷 2 项（`API-GLB-013-N1`、`API-INS-TSK003-N1`），自 `tests/Catalog/known-defects.json` 移除对应 IL 登记；
`IlInvalidProgramDefectRegressionTests` 另覆盖 Error 写 stderr、TaskCompletionSource、void 调用接收者成员访问、语言列表元素赋值与越界错误。

Conformance 预期同步：VM 结构化错误落地后，`SYN-CTL-001-E2`、`SYN-CTL-002-E4/E5`、`SYN-MOD-005-E2/E4/E5` 的
`ModeOverrides[Vm]`（`VmException`、无错误码）已删除；`SYN-MOD-005-E1` 的 VM 覆写改为 `TYPE_ERROR` +「类型不匹配」
（VM 消息为「期望 list<int>」，与解释器/IL 的「列表元素类型不匹配」措辞不同）。

定向验证：

```text
dotnet build Old8Lang.sln -c Release                    -> 0 errors
dotnet test ...Conformance --filter "ControlFlowContract_PassesThreeModes|ModuleTypeContract_PassesThreeModes"
  -> Failed: 0, Passed: 68, Skipped: 0
dotnet test ...Backends --filter "FullyQualifiedName~CrossModeDefectsRetainedTests"
  -> Failed: 0, Passed: 14, Skipped: 0
```

全量默认档门禁（`run_tests.py --profile default --configuration Release --gate pr`，EXIT:0）：

```text
Parser 947  Conformance 999  Runtime 209  Backends 1697(2 skipped)
Libraries 109  LanguageServer 556  Integration 148
合计 4663 passed / 2 skipped，failed 0，failures []，knownDefectRecovered []，infrastructureErrors []
```

### 8.27 第六批：VM 泛型/元组/错误结构、IL 循环槽位与文档裁决（10 项）

本批完成 T173、T045、T174、T044、T041、T037、T030、T067、T100、T043。T043 为文档裁决（`T()` 不支持），其余为代码修复。

```text
T173 VM 泛型接口约束 IComparable 拒绝 int
  根因：NormalizeTypeName 对未知名保留原大小写，SatisfiesBuiltInConstraint 按小写字面量匹配失败
  修复：约束名 ToLowerInvariant 后再匹配；int/long/double/string 等标量放行
  -> 回归 BuiltInComparableConstraint_AcceptsScalarTypeArgumentsInAllModes

T045 VM 无法从类构造实参推断 where T: class 的类型参数
  根因：解析器把 Widget() 产出为 CallExpression（非 Instance），静态类型推断未命中
  修复：TryGetStaticTypeName 的 CallExpression 分支在 IsClassName 时返回类名
  -> 回归 VmGenericInference_AcceptsClassConstructorArgument

T174 VM 泛型高阶函数接收 lambda 实参被判为「非常量默认参数表达式」
  修复：形参解析先按类型注解识别函数类型（泛型形参组合成全泛型函数类型），再判断默认值表达式
  -> 回归 VmGenericHigherOrderFunction_AcceptsLambdaPredicate

T044 约束失败抛 ArgumentException（宿主异常）
  修复：解释器 FuncLangValue/TypeTemplate、IL 两个 Specializer、VM ValidateGenericConstraints 统一抛 TypeError
  阶段：解释器运行期可被语言层 catch；IL/VM 在编译阶段报同码错误（MODE_SUPPORT 既定阶段差异）
  -> 回归 GenericConstraintViolation_ThrowsStructuredTypeError；TypeTemplateTests 5 处断言改 TypeError；
     InterpreterDefectsRegressionTests.GenericTypeParameterConstraint_UserClassInheritance_* 同步改为断言 TypeError

T041 IL 字典 for-in 体内条件分支写外层变量丢累加值
  根因：分支合流的槽位迁移在每轮循环体重算，把累加值重置回初值
  修复：ControlFlowTypeAnalyzer.PrecomputeLoopBodySlots 在循环入口前按 preserveOldValue 预计算一次；
        while/for/for-in（含字典路径）统一调用
  -> 回归 LoopAccumulator_WithObjectTypedAdd_KeepsValueAcrossIterationsInIl（dict/list 均为 3）

T037 VM 多元素元组宿主侧观察为右嵌套
  修复：运行时保持右嵌套 Tuple（不改执行语义），扁平元素登记到 Runtime 侧 TupleElementStore；
        VM 解构、DebugValueAccess、Conformance 观察转换器统一优先读取登记元素
  -> 回归 VmMultiElementTuple_HostObservationIsFlat（长度/索引/元素均按语言层展开）

T030/T067 VM 集合注解元素不匹配的错误阶段与文档
  实测：`x:list<int> <- {1, "bad"}` 在 VM 运行期报 [TYPE_ERROR] 变量 'x' 类型不匹配（非 CLR 异常）
  文档：MODE_SUPPORT 对照表 VM 列由「编译期报错」改为「运行期 TYPE_ERROR」并注明实测日期

T100 VM String 实例方法越界参数泄漏 CLR 异常
  实测：`"hello".Substring(10, 2)` 现报 [ARGUMENT_ERROR] 起始索引 10 超出范围 [0, 5]
  清理：移除 API-INS-S005-N1 的 KnownDefectLink 与 known-defects.json 的 DEF-CONF-API-INS-S005-N1-VM；
        IL 仍按原生调用包装为 RUNTIME_ERROR，保留用例 ModeOverrides 差异说明

T043 new() 约束下的 T() 构造
  探针：-f 报 TYPE_ERROR（new() 约束不满足）/ -il NAME_ERROR 'T' / -vm METHOD_NOT_FOUND 'T'
  裁决：不支持类型参数构造；约束只校验调用方类型实参
  文档：Grammar §5.7 全部 return T() 示例改为传入/返回实例，并加注三模式报错形态；不新增实现
```

定向验证：

```text
dotnet test ...Backends --filter "FullyQualifiedName~CrossModeDefectsRetainedTests|FullyQualifiedName~TypeTemplateTests"
  -> Failed: 0, Passed: 28, Skipped: 0
```

全量默认档门禁（`run_tests.py --profile default --configuration Release --gate pr`，EXIT:0）：

```text
Parser 947  Conformance 999  Runtime 209  Backends 1703(2 skipped)
Libraries 109  LanguageServer 556  Integration 148
合计 4671 total / 4669 passed / 2 skipped，failed 0，failures []，knownDefectRecovered []
```

首次门禁发现 1 项断言残留：`InterpreterDefectsRegressionTests.GenericTypeParameterConstraint_UserClassInheritance_*`
仍断言 `ArgumentException`，改为 `TypeError` 后单项与全量复跑均通过（见上）。


### 8.28 第七批：结构化错误契约收口与双精度精确比较（2026-12-12）

目标：把第六批遗留的「宿主异常泄漏 / 错误码不一致」集中收口，跨模式统一为可断言的语言错误；
所有修复均以 Release 二进制 `apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App` 在 `-f/-il/-vm` 三模式实测。

修复与证据（探针目录 `/tmp/o8probe8`，错误码行取自输出中的 `[CODE]`）：

| 项 | 契约 | -f | -il | -vm |
|---|---|---|---|---|
| T258 未定义函数 | NAME_ERROR | NAME_ERROR | NAME_ERROR | NAME_ERROR |
| T257 `int("abc")` | CAST_ERROR | CAST_ERROR | CAST_ERROR | CAST_ERROR |
| T249 `GetType("NoSuchType_ZZZ")` | INVALID_OPERATION_ERROR | INVALID_OPERATION_ERROR | INVALID_OPERATION_ERROR | INVALID_OPERATION_ERROR |
| T259 null 方法 / null 索引 | NULL_REFERENCE_ERROR | NULL_REFERENCE_ERROR | NULL_REFERENCE_ERROR | NULL_REFERENCE_ERROR |
| T079 空元组 First/Last/Reduce | INVALID_OPERATION_ERROR | 同左 | 同左 | 同左 |
| T079 空元组 ElementAt | INDEX_ERROR | INDEX_ERROR | INDEX_ERROR | INDEX_ERROR（消息无 `[0, -1]` 后缀） |
| T102 `(-1).ToChar()` | CAST_ERROR | CAST_ERROR | CAST_ERROR | CAST_ERROR |
| T102 `(-4).Sqrt()` | INVALID_OPERATION_ERROR | 同左 | 同左 | 同左（前缀「Sqrt 方法调用失败」） |
| T102 `TypeOf((42).ToInt())` | Int | Int | Int | Int |
| String Repeat/PadLeft/PadRight/FromBase64 | INVALID_OPERATION_ERROR | 同左 | 同左 | 同左 |
| T055/T149/T265 match 无分支 | INVALID_OPERATION_ERROR | 同左 | 同左 | 同左；消息统一「Match 表达式没有匹配的分支」 |
| T266 双精度相等 | IEEE 精确 | `false`/`true` | `false`/`true` | `false`/`true` |

实现要点：

```text
T258  VM CallDispatch 位置/命名实参路径改抛 NameError(position, name)
T257  新增 CastError(SourcePosition, message)；Compiler 委托包装 FormatException -> CastError
T249  GetTypeFunction.ExecuteInVMInternal 先查 TypeTemplate.FindType，缺失抛 InvalidOperationError
T259  NullLangValue.Dot 抛 NullReferenceError；解释器索引、VM Index 指令、IlIndexHelper 的 null 目标同码
T079  BaseInstanceMethod.ExecuteInVM 统一包装 IndexOutOfRange/InvalidOperation/KeyNotFound/兜底异常
T102  同上；ValueTypeToIntMethod.ExecuteInVMInternal 返回 int 而非 long；VM Sqrt 快路径包装 ArgumentException
String StringFromBase64Method 改抛 InvalidOperationError；其余越界由 ExecuteInVM 的 ArgumentException 分支包装
Match 解释器去值后缀；IL 改发 IlTypeErrors.ThrowInvalidOperation；VM 改发 ThrowError("invalid_operation", ...)
T266  VM Equals(VmValue, VmValue) 双精度分支改为 ==；同步移除 SYN-OP-001-N5 的 VM ModeOverrides
```

已知缺陷清理（修复项对应基线全部移除，门禁 `knownDefectRecovered` 应为空）：

```text
API-INS-T008-N1 / T009-N1 / T013-N1 / T014-N1：移除 KnownDefectLink、T013 的 IL ModeOverrides；
  删除 known-defects.json 中 DEF-CONF-API-INS-T008/T009/T013/T014-N1-VM
API-INS-V004-N1 / V005-N1 / V006-N1：移除 KnownDefectLink 与 V005/V006 的 IL ModeOverrides；
  V005 契约改为 CAST_ERROR/CastError；删除 DEF-CONF-API-INS-V004/V005/V006-N1-VM
```

回归：`tests/Old8Lang.Tests.Backends/Compiler/CrossModeDefectsRetainedTests.cs` 新增
`StructuredErrorContracts_AreConsistentAcrossModes`（12 组 Theory）、`DoubleEquality_IsExactAcrossModes`、
`ToInt_ReportsIntTypeAcrossModes`。

定向验证：

```text
dotnet test ...Backends --filter "FullyQualifiedName~CrossModeDefectsRetainedTests"
  -> Failed: 0, Passed: 34
dotnet test ...Conformance --filter "FullyQualifiedName~ApiTupleInstanceConformanceTests|FullyQualifiedName~ApiValueInstancesConformanceTests|FullyQualifiedName~OperatorsConformanceTests"
  -> Failed: 0, Passed: 95
```

补充核销（证据见上表与探针）：T065 注解守卫三模式均 `TYPE_ERROR`；T262 `Len(42)` 三模式均
`INVALID_OPERATION_ERROR`（IL 为编译期，阶段差异已在 MODE_SUPPORT 登记）。

暂缓项：T256（IL 常量元组越界仍在编译期抛 `InvalidOperationException`，改运行期发射风险高）、
T175（VM 重载去重/泛型优先，需先定优先级契约）、T021（IL 无类型大整数乘法规则未定）、
T267（字面量接收者是否属语法待裁决）。

新发现的无关缺陷（按硬规则 6 记录，未修）：IL `Assert.Equal("a", "a")` 触发 `Stack overflow.`，
回归改用 `Assert.Equal(true, x == "...")` 规避。

### 8.29 第七批补丁：门禁三项失败修复（2026-12-12）

第七批全量门禁暴露 3 项回归，逐一修复后复跑全绿。

| # | 失败项 | 根因 | 修复 |
|---|--------|------|------|
| 1 | Conformance `API-INS-S005-N1`（Substring 越界）：IL 报 `INVALID_OPERATION_ERROR`，用例覆写仍期待 `RUNTIME_ERROR` | `StringSubstringMethod` 声明了 `ParameterTypes = [IntLangValue, IntLangValue]`，IL 注册表解析拿原生 `int` 实参匹配不到，退回 CLR 原生 `string.Substring`，越界异常被 IL 包装层（`ArgumentException → InvalidOperationError`）接走，语言实现里的 `ArgumentError` 从未执行 | 去掉该 `ParameterTypes` 声明（Substring 只有一个重载，无需按类型过滤），IL 改走语言实现；移除用例的 IL `ModeOverrides` |
| 2 | Backends `VMGapRegressionTests.TypeLangValue_Methods_WorkInVm`：`GetType("Dog")` 报「找不到类型: Dog」 | 测试直接用 `new BytecodeCompiler().Compile(ast)`，未把解释器交给编译器，`PerformTypeChecking → RegisterTypeDefinitions` 不执行，VM 类没进 `TypeTemplate`；此前靠同进程其他用例的全局注册表残留偶然通过 | 测试辅助方法改为 `new BytecodeCompiler { Interpreter = interpreter }.Compile(ast)`，与 CLI（`VMCommand`）和 Conformance 适配器一致 |
| 3 | Backends `VMNativeSequenceRegressionTests.EmptyFirstLastAndOutOfRangeElementAt_ThrowExpectedErrorsInVm`：仍期待宿主异常 | 上一批已把空序列 First/Last 包装为 `InvalidOperationError`、ElementAt 包装为 `IndexError`（`BaseInstanceMethod.ExecuteInVM`），测试断言未同步 | 断言改为 `InvalidOperationError` / `IndexError` |

探针（Release 二进制，修复后）：

```text
-il  s <- "abc"; PrintLine(s.Substring(5))
    -> [ARGUMENT_ERROR] 参数错误：起始索引 5 超出范围 [0, 3]
-vm  同上 -> [ARGUMENT_ERROR] 参数错误：起始索引 5 超出范围 [0, 3]
解释器契约不变（ARGUMENT_ERROR/ArgumentError），三模式错误码与消息一致。
Repeat(-1)/PadLeft(-1)/PadRight(-1) 仍为三模式 INVALID_OPERATION_ERROR（未受本次改动影响）。
```

定向验证：

```text
dotnet test ...Backends --filter "FullyQualifiedName~VMGapRegressionTests|FullyQualifiedName~VMNativeSequenceRegressionTests|FullyQualifiedName~CrossModeDefectsRetainedTests"
  -> Failed: 0, Passed: 53
dotnet test ...Conformance --filter "FullyQualifiedName~ApiStringInstanceConformanceTests"
  -> Failed: 0, Passed: 8
```

全量门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：

```text
Parser 947 / 947（单跑）
Conformance 999 / 999（单跑）
Runtime 101 / 101
Backends 1717（1715 passed, 2 skipped, 0 failed）
Libraries 109 / 109
LanguageServer 556 / 556
Integration 148 / 148
failures: []   knownFailures: []   knownDefectRecovered: []   infrastructureErrors: []
```

文档同步：`Docs/MODE_SUPPORT.md` 已知限制 15 改写为三模式 `ARGUMENT_ERROR`；`Docs/CHANGELOG.md`
补一条 API 说明；`changes/Todo.md` 的 R3 Substring 条目补收口记录。

### 8.30 第八批：集合转换与 VM Keys/Values（2026-12-12）

本批把 List/Array/Dictionary 的 `ToTuple()`、字典 `ToArray()`、VM 的 `Keys()`/`Values()` 与 IL 的零参
`Tuple()` 统一成三模式一致契约，并把 Conformance 中 3 条声明型已知缺陷升级为可执行用例。

| # | 缺陷 | 根因 | 修复 |
|---|------|------|------|
| 1 | List/Array `ToTuple()` 解释器/IL 得空元组 | `LangListToTupleMethod` 只把元素塞进 `Elements`，而 `TupleLangValue.Count/ToStr/GetItems` 读 `ItemValues` | 用已求值元素构造元组后补齐 `ItemValues` |
| 2 | Dictionary `ToTuple()` 解释器/IL 得空元组 | `DictionaryLangValue.GetItems()` 生成的对元组同样没填 `ItemValues` | 每个键值对元组补 `ItemValues.Add(key/value)` |
| 3 | VM `d.ToArray()/ToTuple()` 抛宿主 `ArgumentException`（ILangList 断言） | `BaseLangListMethod.GetItemsForVM` 只有 `IList` 分支，VM 字典是原生 `Dictionary<object,object>` | 增加 `IDictionary` 分支，按插入序返回键值对元组 |
| 4 | IL `d.ToArray()` 把键值对打印成 `["a", 1]` | `ToArrayNativeHelper` 用 `IlValueBridge.Unwrap`，元组被展平成数组 | `UnwrapArrayElement` 递归保留元组形态 |
| 5 | VM `d.ToTuple()` 输出 `(("a", 1), "b", 2)`、Count=3 | VM 元组是右嵌套 `Tuple<object?,object?>`，最后一个元素本身是元组时被当作嵌套脊 | 元素是元组时先包装为语言 `TupleLangValue` 再入脊 |
| 6 | VM `d.Keys()`/`d.Values()` 返回宿主 `KeyCollection`/`ValueCollection` | `InvokeTypeMethod` 与内联缓存都先查 CLR 零参属性，`Dictionary.Keys` 抢在实例方法注册表之前 | 两处都改为注册表优先、CLR 属性兜底 |
| 7 | IL `Tuple()`/`tuple()` 产出 `NullLangValue`，`.Count()` 报 RUNTIME_ERROR | `TupleFunction` 的 IL 生成对零参发射 `Ldnull` | 与元组字面量一致发射 `ValueTuple.Create()`，返回类型改为 `ValueTuple` |

探针（Release 二进制，三模式输出逐行相同）：

```text
list-totuple=(1, 2)|count=2
list-empty-totuple=()|count=0
array-totuple=(1, 2)|count=2
array-empty-totuple=()|count=0
dict-toarray=[("a", 1), ("b", 2)]|count=2
dict-totuple=(("a", 1), ("b", 2))|count=2
dict-keys=a,b|values=1,2
tuple-empty=()|count=0
```

属性路径回归（`d.Keys` / `d.Values` 不带括号）三模式仍为 `prop-keys=2|prop-values=2`，
说明“注册表优先”没有破坏 CLR 属性兜底。单元素字典 `{"a":1}.ToTuple()` 三模式为 `(("a", 1))|1`。

Conformance 契约变化：`API-INS-092/133/134/186` 由 `MappedKnownDefect` 转 `Mapped`，
`ListToTuple_IsDeclaredEmptyInInterpreterAndIl`、`ArrayToTuple_IsDeclaredEmptyInInterpreterAndIl`、
`DictionaryArrayAndTupleConversions_AreDeclaredKnownDefects` 三条声明 Fact 删除，改由
`API-INS-L009/L012/L013-N1`、`A003/A005/A006-N1`、`D002/D005-N1` 断言真实输出。
`API-GLB-106` 的 `boundary`/`return_value_and_type` 维度恢复：`API-GLB-001-N1` 新增
`Tuple().ToStr()=()`、`Count()=0` 断言。重新生成 `scenario-catalog.json` 后
`coveredScenarios 2656→2674`、`declarationEntries 105→101`、`excludedDimensions 402→400`、
`mappingRate 0.868→0.8733`，同时清掉此前批次遗留的 29 条过期 `knownDefectLink`（无新增链接）。

定向验证：

```text
dotnet test ...Backends --filter "FullyQualifiedName~VMDictionaryTests"                       -> 16 passed, 0 failed
dotnet test ...Conformance --filter "...ApiListInstance...|...ApiArrayInstance...|...ApiDictionaryInstance..." -> 33 passed, 0 failed
dotnet test ...Conformance --filter "FullyQualifiedName~ApiGlobalFunctionsConformanceTests"  -> 29 passed, 0 failed
dotnet test ...Conformance --filter "FullyQualifiedName~ScenarioInventoryTests"              -> 1 passed, 0 failed
```

回归用例新增：`VMDictionaryTests.Dictionary_KeysAndValuesMethodCalls_ReturnLanguageCollections`、
`VMDictionaryTests.Dictionary_ToTuple_KeepsPairElements`（锁定宿主集合泄漏与右嵌套展平两个回归点）。

遗留：`(("a",1),("b",2)).ToDict()` 的 VM 元组字面量形态仍失败（右嵌套表示无法区分“最后元素是元组”
与“嵌套脊”），保留在 `changes/Todo.md` 待与元组表示一并治理；列表/数组对形态已可用。

全量门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（含 GLB-106 恢复后复跑）：

```text
Parser 947 / 947
Conformance 996 / 996（-3 为删除的三条声明 Fact）
Runtime 99 / 99
Backends 1719（1717 passed, 2 skipped, 0 failed；+2 为本批新增 VM 回归）
Libraries 109 / 109
LanguageServer 556 / 556
Integration 148 / 148
failures: []   knownFailures: []   knownDefectRecovered: []   infrastructureErrors: []
```

文档同步：`Docs/MODE_SUPPORT.md` 已知限制 18/20 改写为零参 `Tuple()` 与集合转换的三模式契约；
`Docs/CHANGELOG.md` 补两条 API 说明（集合 `ToTuple`/`ToArray`、IL `Tuple()`、VM `Keys()`/`Values()`）；
`changes/Todo.md` 关闭 6 条相关条目并记录处置与 `Tuple.ToDict()` 遗留。

### 8.31 第九批：IL/VM 遗留缺陷与反射/select 绑定（2026-12-12）

本批 12 项跨 IL/VM 的遗留缺陷，其中 8 项来自 R3 探针清单、4 项在本批修复过程中由回归用例暴露。
所有修复先用 Release 二进制的三模式探针复现，再补回归用例或 Conformance 契约。

| # | 缺陷 | 根因 | 修复 |
|---|------|------|------|
| 1 | IL：`r <- a.Insert(0, 9)` 后使用 `r` 报 `[IL001]` | void 实例方法调用不压栈值，调用点仍按有返回值生成成员访问 | `BaseInstanceMethod.GetReturnType` 把 void 映射为 `VoidLangValue`；桥接/`DotOperator` 调用后弹栈再补 `VoidLangValue.Instance` |
| 2 | IL：`r <- MutexLock(m)` 等 void 全局函数结果捕获报 `[IL001]` | 同上，发生点在 `BaseGlobalFunction.GenerateIl` | `GetReturnType` 统一 `VoidLangValue`，`ReturnsVoid` 时补发单例；`IlCompletionSourceHelper` 的 Set/Cancel 族改返回该哨兵 |
| 3 | IL：`Assert.Equal("a", "a")` 进程栈溢出 | `AssertHelper.AreEqual` 对「解包原地返回」的 `TypeLangValue` 无限自递归 | 解包结果与输入同引用时不再递归 |
| 4 | IL：`Error("a","b",3)` 只输出 `a` | 多参 `Error` 的 IL 发射在拼接前丢掉后续实参 | 逐个实参转字符串后拼接，三模式 stderr 均为 `ab3` |
| 5 | VM：`Reduce(fn, initial)` 忽略初值 | `LangListReduceMethod` 的 VM 分支始终从首元素起算 | 有初值时以初值起算，空集合直接返回初值；无初值重载不变 |
| 6 | VM：`break`/`continue` 离开 `try` 跳过同级 `finally` | 循环跳转指令直接跳到循环外，未派发 finally 区域 | 跳转前展开未完成的 finally；`P4-HRI-002` 三模式均 `break=23` |
| 7 | VM：`import { value } from "./mod.old8"` 找不到顶层变量 | 模块导出表只登记函数 | `ModuleLoader` 编译后把全部顶层变量注册为导出符号，`ModuleRegistry` 支持按名解析 |
| 8 | VM：进程内 `./` 相对导入按工作目录解析 | 相对路径基准取宿主工作目录 | 优先按入口源文件目录解析，与解释器/IL/CLI 一致 |
| 9 | VM：`ForEachAsync` 的 async lambda 写外层集合报 `NAME_ERROR` | 异步回调未捕获外层局部变量 | 回调闭包捕获外层作用域 |
| 10 | 字典 `as` 类转换覆盖同名的全局/外层变量 | 字段赋值路径回退到作用域写入 | 只更新实例字段，全局绑定保持不变 |
| 11 | IL：`select` 接收分支 `case v from ch` 始终得到 0 | 接收分支新建 `LangValueType` 局部槽并直接 `stloc`，已有 int 槽/闭包/全局槽不可见 | 改用 `EmitDestructuredStore(name, typeof(object))`，与普通赋值共用目标槽存储路径 |
| 12 | IL：反射函数以基元接收者调用报 `[IL001]` | 基元实参直接压栈 `call object`，生成无效 IL | 新增 `ReflectionIlRuntime`：值类型实参装箱、接收者/类型名先做语言级检查，不合格抛 `InvalidOperationError` |

探针（Release 二进制，三模式）：

```text
// 1/2: void 结果捕获（list 的 Insert 与 MutexLock）
il-void-instance: a=[9, 1, 2, 3]；r：-f/-il=[]、-vm=[null]（显示差异，不再是 IL001）
il-void-global:   r=[]（三模式一致，不再出现 IL001）
// 3/4
assert-string:    assert-ok（不再栈溢出）
error-multi:      stderr=ab3
// 5/6: VM
reduce-initial:   16|7|6（有初值 / 空集合 / 无初值）
break-finally:    break=23（三模式一致）
// 7/8/9/10: VM
import-var:       SYN-MOD-001-N1 增加 varOnly=33 选择性导入
relative-import:  SYN-MOD-001-N1 的 `./modhelper.old8` 与 `./varsonly.old8` 在进程内 VM 可解析
async-capture:    res=[1, 2, 3]
dict-as:          field=9,global=1
// 11: select（v <- 0 后接收 200）
-f/-il/-vm:       in=200 / out=200
// 12: 反射基元接收者
-f/-il/-vm:       [INVALID_OPERATION_ERROR] 对象不是类实例（GetField/SetField/GetClassInfo/GetMemberInfo）
-f/-il/-vm:       [INVALID_OPERATION_ERROR] 类型名必须是字符串（GetTypeInfo）
```

Conformance 契约变化：新增 `API-GLB-010-E1`，在一个用例内用 try/catch 计数覆盖
`API-GLB-092/094/096/100/101` 的 `invalid_args_negative` 维度（五个调用各触发一次语言错误，
输出 `invalid=5`），`api-catalog.json` 中这 5 条删除原「IL001 无统一错误契约」的维度排除并登记新用例；
`SYN-ERR-006-N1` 增加 `r2` 观察（`sent,100,idle,1`，全局 `r2=100`），锁定 IL select 接收值。
重新生成 `scenario-catalog.json`：executableCases 615→616、applicableScenarios 3062→3067、
coveredScenarios 2674→2679、excludedDimensions 400→395、mappingRate 0.8733→0.8735。

定向验证：

```text
dotnet test ...Backends --filter "IlInvalidProgramDefectRegressionTests|IlVoidReturnRegressionTests|SelectReceiveBindingIlTests|TaskAPIRetainedTests" -> 31 passed, 0 failed
dotnet test ...Conformance --filter "FullyQualifiedName~ApiGlobalFunctionsConformanceTests" -> 30 passed, 0 failed
dotnet test ...Conformance --filter "FullyQualifiedName~ExceptionsAsyncConformanceTests" -> 40 passed, 0 failed
dotnet test ...Conformance --filter "FullyQualifiedName~ScenarioInventoryTests" -> 1 passed, 0 failed
```

回归用例新增：`IlVoidReturnRegressionTests`（void 实例/全局结果捕获、字符串断言、多参 `Error`）、
`IlInvalidProgramDefectRegressionTests` 增补 7 例反射（基元接收者 5 例 + 类实例仍可编译 + 正常路径）、
`SelectReceiveBindingIlTests` 3 例（新变量、既有 `v <- 0`、丢弃接收与发送分支）。

遗留（已记入 `changes/Todo.md`）：VM 在函数体内 select 接收后写回外层/全局变量不生效（函数内读 `200`、
返回后外层仍为 `0`，顶层 select 写全局正常）；IL 在函数体内 select 引用顶层通道变量报编译期
「变量 'ch' 未声明」（通道作参数传入时正常）；类实例接收者的 `GetMemberInfo` 在 IL 仍报「对象不是类实例」
（`DEF-CONF-API-GLB-011-N1-IL`，本批范围外）。

全量门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（run `20261212T144356Z-0e004a3a`）：

```text
Parser 947 / 947
Conformance 996 / 996
Runtime 96 / 96
Backends 1749（1747 passed, 2 skipped, 0 failed）
Libraries 109 / 109
LanguageServer 556 / 556
Integration 148 / 148
failures: []   knownFailures: []   knownDefectRecovered: []   infrastructureErrors: []
```

### 8.32 第十批：范围匹配、集合聚合与全局函数错误边界（2026-12-12）

本批 7 项（6 条 Todo + 1 条 Todo 项内的 IL 侧补充），全部先以 Release 二进制三模式探针复现，再修复并补回归。

| # | 缺陷 | 根因 | 修复 |
|---|------|------|------|
| 1 | VM：`case [1~3]` 把 `true` 当 1 匹配、`"hi"` 抛宿主 `FormatException` | `CheckRange` 用 `Convert.ToDouble` 强转任意实参 | 改 `TryGetRangeNumeric`，仅 int/long/double/float/char（含语言值）参与比较 |
| 2 | VM：`Aggregate`（含初值）与 `First/Last(谓词)` 抛宿主 `ArgumentException` | VM 把闭包强转 .NET 委托 | 新增 `VmCollectionBridge`（`GetItems`/`CallFunctionObject`/`IsTruthy`），四个实例方法改走桥 |
| 3 | VM：Tuple 的 `Sum/Average/Min/Max(选择器)` 与 `IndexOf` 失效 | 选择器结果与原生实参未按语言值解包/包装 | Sum/Average 经 `IlValueBridge.ToDouble`，Min/Max 比较前 `UnwrapDynamic`，IndexOf 先 `Wrap` |
| 4 | VM：`switch` 的 `case [1~3]` 恒不匹配 | switch 用 `Equal` 比较 switch 值与整个范围数组 | 范围 case 改发 `In`（在范围数组里按值查找） |
| 5 | `TypeValue.IsAssignableFrom(42)` 三模式不一致（解释器报错 / IL `[IL001]` / VM `false`） | 无非类型实参的共享校验 | `RequireTypeArgument` 接入三路径，IL 装箱后运行期校验 |
| 6 | 解释器：全局函数宿主异常不被 try/catch 捕获 | `TryExecuteGlobalFunction` 未包装宿主异常 | 包成 `InvalidOperationError`（与 VM 边界同格式）；`Sleep(1.5)` 接受 `DoubleLangValue` |
| 7 | IL：`AtomicIntCreate("x")` 等并发整数实参生成 `[IL001]` | 实参直接压栈 `call ResourceManager.xxx(int)` | `EmitLoadIntArgument` 按目标 `int` 拆箱/装箱，`RequireIntArgument` 抛语言级错误 |

探针（Release 二进制，三模式）：

```text
// 1: 范围模式（match）
rng(true)/rng("hi")/rng(2)/rng(3.5)/rng(null)
-f/-il/-vm:       out out in out out
// 2: Aggregate / First / Last
lst.Aggregate(fn)=6, Aggregate(fn,10)=16, First(pred)=2, Last(pred)=3, Aggregate(addFn)=6
-f/-il/-vm 一致
// 3: Tuple 选择器与 IndexOf
(1,2,3).Sum/Average/Min/Max((x)->x*2)=12/4/2/6；(1,2,1).IndexOf(1)=0
-f/-il/-vm 一致
// 4: switch 范围 case
sw(true)/sw("hi")/sw(2)/sw(3.5)/sw(3)
-f/-il/-vm:       out out in out in
// 5: TypeValue 非类型实参
TypeOf(42).IsAssignableFrom(42)
-f/-il/-vm:       [INVALID_OPERATION_ERROR] IsAssignableFrom 参数必须是 TypeLangValue
// 6: 全局函数宿主异常
try { MutexTryLock(42,10); ... } catch { } -> caught=6；Sleep(1.5) 三模式正常返回
7: AtomicIntCreate("x") -> atomic=1（三模式，不再 IL001）
```

定向验证：

```text
dotnet test ...Backends --filter "VMCollectionAndPatternRegressionTests|SwitchRangeRetainedTests" -> 6 passed
dotnet test ...Backends --filter "VMCollectionAndPatternRegressionTests|TypeValueAssignableFromCrossModeTests|GlobalFunctionHostExceptionWrappingTests|AtomicIntArgumentValidationIlTests|（批次 9 回归）" -> 42 passed
```

回归用例新增：`VMCollectionAndPatternRegressionTests`（范围模式非数值、Aggregate/First/Last、Tuple 选择器、Tuple IndexOf、switch 范围 case）、
`AtomicIntArgumentValidationIlTests`（2 例）、`TypeValueAssignableFromCrossModeTests`、`GlobalFunctionHostExceptionWrappingTests`。

本批另有 IL 侧 4 项（子代理批次，详见 `batch10-il.md`）：

| # | 缺陷 | 根因 | 修复 |
|---|------|------|------|
| 8 | IL：`import { helpDouble as hd } from "./mod.old8"` 报 `NAME_ERROR 名称 'hd' 未定义` | 文件模块内联后只登记原名，未登记别名 | 内联后 `RegisterFileModuleAliases` 复制函数/类/泛型/变量/静态类别名 |
| 9 | IL：`GetMemberInfo(类实例, "bar")` 抛 `RUNTIME_ERROR 对象不是类实例` | 反射辅助只处理 `AnyLangValue`，IL 类实例是 CLR 类型 | `ReflectionHelper.GetMemberInfo` 补 CLR 成员表回退，未命中抛 `AttributeError` |
| 10 | IL：函数内 select 引用顶层 channel 报 `变量 'ch' 未声明` | `GlobalVariableAnalysis` 不遍历非 `IOldLangTree` 的 `SelectCase` | `EnumerateTrees` 展开 `SelectCase` 的 channel/发送值/分支块 |
| 11 | IL：非流式 LINQ 查询结果 `.Length` 报 `类型 ListLangValue 没有属性 Length` | `ListLangValue` 是语言值，未走 CLR `ICollection.Length` 分支 | `DotOperatorILHelper` 增加 `Length → ListLangValue.GetLength()` |

```text
// 8: 文件模块别名导入
import { helpDouble as hd } from "./modhelper.old8"; hd(7)
-f/-il/-vm:  14（IL 修复前 NAME_ERROR）
// 9: GetMemberInfo 类实例
-f/-il:      {"name":"bar","type":"method",...,"parameterCount":0,"overloadCount":1}（IL 修复前 RUNTIME_ERROR）
// 10: 函数内 select 顶层 channel（ChannelSend 200 后接收）
-f/-il/-vm:  200（IL 修复前「变量 'ch' 未声明」）
// 11: 分组查询结果 .Length
-f/-il/-vm:  2（IL 修复前「类型 ListLangValue 没有属性 Length」）
```

新增 `IlTodoBatch10RegressionTests`（5 例，解释器+IL 同代码对照）；`dotnet test tests/Old8Lang.Tests.Backends -c Release` 1653 passed / 2 skipped / 0 failed。

### 8.33 第十一批：VM 接口默认方法/父 mixin 与 IL 分组查询成员（2026-12-12）

本批 3 项主缺陷（2 条 VM OOP + 1 条 IL 查询），全部先复现再修复，三模式探针一致。

| # | 缺陷 | 根因 | 修复 |
|---|------|------|------|
| 1 | VM：`class Plain implements I {}` 未覆盖 `I.describe` 时 `METHOD_NOT_FOUND_ERROR` | 字节码接口只登记签名，运行期无默认方法回退 | 接口编译时缓存模板，带方法体的默认方法（含父接口）编译期并入实现类方法表；类/mixin 同名优先；类先于接口时接口编译后回填 |
| 2 | VM：`mixin B extends A` 的父 mixin 字段/方法不可见（`FIELD_NOT_DECLARED`/`METHOD_NOT_FOUND`） | 父 mixin 记在 `ParentClassName`，只读 `MixinNames` 导致漏合并 | 父 mixin 记入元数据，字段递归合并；mixin 方法体按自身+父字段上下文编译；`CheckTypeMatch` object 重载走 Layout 可赋值集合 |
| 3 | IL：group join 分组对象 `g.Length`/`g.Count()` 报「类型 LangValueType 没有属性 Length」 | 静态类型 `LangValueType` 命不中 `ListLangValue` 分支 | `DotOperatorILHelper` 增加运行期回退（`ILangList` → `GetLength()`，否则 `AttributeError`），类型推断同步 `int` |

探针（Release 二进制，三模式）：

```text
// 1: 接口默认方法
interface IResettable { func describe() -> string { return "default" } }; class Plain implements IResettable {}
Plain().describe()        -f/-il/-vm: default/default/default（VM 修前 METHOD_NOT_FOUND_ERROR）
// 2: 父 mixin
mixin Tagged {...}; mixin Counted extends Tagged {...}; class Item with Counted {}
item.describe()|countDescribe()|tag/count
-f/-il/-vm: tag:base|count:0|base/0（VM 修前父字段/方法不可见）
// 2b: 父接口 + 子类
interface IDerived extends IBase {...}; class Plain implements IDerived {}; class Sub extends Plain {}
-f/-il/-vm: base-default,derived-default
// 3: IL 分组查询
from x in a join y in b on x == y into g select g.Length   -f/-il/-vm: [0,1,0,2]
g.Count()、select ... into 同值；非分组 join select x 与列表字面量 .Length 仍为 3
```

回归：

```text
dotnet test tests/Old8Lang.Tests.Backends --filter "VMInterfaceDefaultAndMixinInheritanceTests" -> 10 passed
dotnet test tests/Old8Lang.Tests.Backends --filter "IlTodoBatch11RegressionTests" -> 7 passed
dotnet test tests/Old8Lang.Tests.Backends -c Release -> 1658 passed / 2 skipped / 0 failed（VM OOP 工作树）
```

新增 `VMInterfaceDefaultAndMixinInheritanceTests`（10 例，含字节码保存/加载往返）、`IlTodoBatch11RegressionTests`（7 例）。
遗留：VM `group ... by ... into g` 的 `g.Length` 另报 `BytecodeObject 没有属性 Length`，已记入 Todo，待后续批次。

### 8.34 第十一批补记：LangValueType 算术推断与一致性覆盖恢复（2026-12-12）

全量 PR 门禁发现三条 Conformance 用例仍保留旧的分层期望（IL 分组 `Length`、VM 接口默认方法、VM 父 mixin），
而代码已修复，触发了「期望报错但实际成功」的失败。恢复覆盖时又暴露 IL 的一处推断缺陷：

| # | 问题 | 根因 | 修复 |
|---|------|------|------|
| 1 | IL `select a * 10 + g.Length` 输出 980349882 等垃圾值 | `TypeInferenceVisitor` 对 `LangValueType` 参与的 `*` 返回 `int`，而 IL 发射走 `LangValueType.Times` 返回 `LangValueType`；外层 `+` 按整数加法处理引用 | 推断对任一 `LangValueType` 操作数返回 `LangValueType`，与发射一致 |
| 2 | `SYN-PAT-005-N2` IL 覆写、`SYN-OOP-003-N2`/`SYN-OOP-004-N2` VM 覆写已失效 | 批 11 修复后三模式一致 | 删除三个 `ModeOverrides`，恢复三模式公共期望 |

探针（Release 二进制）：

```text
r <- from a in {1,2,3} join b in {1,2,3,4} on a == b % 2 into g select a * 10 + g.Length
-f/-il/-vm: [12, 20, 30]（IL 修前 [980349882, 980350152, 980350368]）
a + g.Length / g.Length + a / a * 10 单独使用修前修后均正确
```

回归：

```text
dotnet test tests/Old8Lang.Tests.Backends --filter "IlTodoBatch11RegressionTests" -> 8 passed（新增 GroupJoinLength_ParticipatesInArithmetic）
dotnet test tests/Old8Lang.Tests.Conformance --filter "ClassesConformanceTests|PatternQueryConformanceTests" -> 73 passed / 0 failed
```

### 8.35 第十二批：VM 分组/JS extern 收尾与 IL 十项对齐（2026-12-12）

详见 `batch12.md`。修复 10 条 Todo（VM 3 条、IL 6 条、解释器/VM 1 条）与一项支撑修复（IL `is` 拆包），
探针在 `/tmp/batch12/`，全部用 Release 二进制实测。

探针结果（`-f` / `-il` / `-vm` 一致）：

```text
pow:    0.5 / true / true / 0.5
hash:   209190912 / 209190912 / 1444413440
narrow: caught=1
dict:   0 / 1|1 / 0
group:  [2, 2] / [2, 2] / [2, 1]
runner: total=1|passed=1 / suites=1|tests=1
alias:  21
js:     12（解释器/VM；IL 按契约编译期拒绝）
stdin:  prompt:stdin:a=l1|b=l2
dup:    done，模块体副作用每模式各执行 1 次（逐模式清空日志后计数）
```

测试：

```text
dotnet test tests/Old8Lang.Tests.Backends -c Release
  -> 1817 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Backends --filter "CrossModeValueSemanticsTests" -> 13 passed
dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 首轮 993 passed / 1 failed：SYN-MOD-001-N2 的 IL 覆写仍期望旧缺陷（loaded 打印两次）；
     删除覆写恢复公共期望后 ModulesTypesConformanceTests -> 33 passed / 0 failed
```

新增回归：`VMBatch12RegressionTests`（8 例）、`CrossModeValueSemanticsTests` 两条新用例；
Conformance `ApiTestRunnerStaticClassConformanceTests` 删除 IL 覆写（10 例全绿）。
另登记一条与本批无关的跨模式差异（catch 变量 `.Message`），见 Todo.md。

### 8.36 第十三批：IL 运算符/注解与 VM 元组/字符串（2026-12-13）

详见 `batch13.md`。修复 11 条 Todo（IL 7 条、VM 3 条、跨模式 1 条），
探针在 `/tmp/batch13_*.old8`（不入库），全部用 Release 二进制实测。

探针结果（`-f` / `-il` / `-vm` 一致）：

```text
annot:   TYPE_ERROR（x:int <- 1; x <- "hello"）
del:     s（顶层与函数局部，del 后改类型放行）
arith:   INVALID_OPERATION_ERROR（true+1 / "hello"-1 / "/2" / [1]+{2} / {"a":1}+{"b":2} / [1,2]*2）
order:   "hello"<5 / >=5 三模式 INVALID_OPERATION_ERROR；true<"hello" IL 编译期拒绝
optchain:NULL_REFERENCE_ERROR tag（三模式）
tuple:   1 / 2 / 3 / 2；(((1,2),3),4)[0][0][1] = 2
todict:  {"a": 1, "b": 2} / 1
strmul:  [abcabcabc] / [] / []
concat:  "ab"+"cd" = abcd；[1,2]+[3] 正常
```

测试：

```text
dotnet build Old8Lang.sln -c Release
  -> 0 警告 / 0 错误
IlBatch13OperatorSafetyTests + VmBatch13TupleAndStringTests
  -> 23 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Backends -c Release
  -> 1840 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 994 passed / 0 failed
```

合并说明：两个代理分支基于旧 HEAD `7a31a185`，与主仓批次 6/8/11/12 冲突按 `batch13.md` §7 处理
（`VmTupleShape` 存储委托 `TupleElementStore`；保留批次 12 负常量幂分支；`del` 清除注解的运行期检查）。

全量 PR 门禁（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`）：

```text
七个项目全绿：947 / 994 / 99 / 1840 / 109 / 556 / 148 passed，failed 均为 0；gate_exit=0
```

### 8.37 第十四批：解释器逃逸具名函数闭包与静态类命名参数（2026-12-13）

详见 `batch14.md`。本批修复/关闭 14 条：解释器具名闭包逃逸（Todo 57、890）、生成器复检（396）、
静态类命名参数统一与 Mock/Task 错误语义（742、747、752、757）、`API-INS-260` 恢复映射、
VM async 同步 lambda 复检（103），另清理 5 条失效 `KnownDefectLink`（N4/N5/N9/GLB-011/GLB-012）
与重复条目「GetMemberInfo 对实例在 IL 报对象不是类实例」。探针在 `/tmp/b14*/`（不入库）。

三模式探针（`-f` / `-il` / `-vm` 一致）：

```text
closure: 11 / 12；两个独立计数器 1,2|101；深层逃逸 8,9（IL 递归捕获限制见 Todo 898）
named:   task=7；tr=1/1
mock:    verify=ASSERTION_ERROR；calls=1；[1] (1, 2)
waitall: caught/done
```

新增回归：`InterpreterNamedClosureEscapeTests`、`StaticClassNamedArgumentTests`（7 例）；
Conformance 同步 11 个命名参数用例（ASSERT003、TASK005–007、THREAD002、TR004–007、MOCK002/003），
`known-defects.json` 删除 GLB-012 IL 与 SYN-FN-003-N9 两条失效登记。

测试：

```text
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1851 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 991 passed / 4 failed：全部是策略允许的活跃已知缺陷，无 UNEXPECTED_PASS
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
  -> 947 / 995 / 99 / 1851 / 109 / 556 / 148 passed，failed 均为 0；退出码 0
```

### 8.38 第十五批：模块错误、遮蔽优先级与递归闭包（2026-12-13）

四个代理在旧 HEAD `7a31a185` 的 worktree 上并行开发，补丁逐块挑拣回主线 `9b6c3247` 后复验。

修复与探针（回主仓三模式实测）：

```text
模块/静态类宿主异常：OS.Process("")、Time.GetLocalTime(1)、Csv.ConvertCsvToJson("")、
  MachineLearning.SplitData(1)        -> -f/-il/-vm 全部 ARGUMENT_ERROR
  Csv.ConvertCsvToJsonFile(空文件)、TemplateEngine.RenderHtml("") -> 三模式 RUNTIME_ERROR
IL 递归嵌套闭包（外层 offset 捕获） -> -f/-il/-vm 均 120；外层写回 15->21；fib(10)=55
VM 用户函数优先于同名内置           -> 三模式一致
全局函数非法实参：char(65)=A；Len(1)/GetType("NoSuch")=INVALID_OPERATION_ERROR；
  ToObj(1)=TYPE_ERROR；锁定变量未知成员 lock.x()=abc
短解构原子性：[a,b] <- [1] -> a=1|b=0（三模式）；const 目标 1|0；恰等长 5|6；
  未捕获时 INVALID_OPERATION_ERROR 三模式一致
```

新增回归：`NativeModuleHostExceptionTests`（11）、`NestedRecursiveClosureCaptureTests`（3）、
`GlobalFunctionArgumentContractCrossModeTests`（7）、`FixedDestructuringAtomicityTests`（7）。
Conformance 移除 SYN-COL-005-E1 的 IL `ModeOverrides`（IL 改为执行期错误）。

测试：

```text
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1880 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 991 passed / 4 failed：TASK002-N1/TASK004-N1/THREAD001-N1/VECTOR-STATIC-N1，
     均为 known-defects.json 已登记项，无 UNEXPECTED_PASS
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
  -> 947 / 995 / 97 / 1880 / 109 / 556 / 148 passed，failed 均为 0；退出码 0
```

遗留（已记 Todo，不在本批修）：IL 后续函数 `const a` 污染先前同名局部（d10/d11 复现）；
VM `Spawn(42)` 静默返回线程、`Assert` 实参契约；行首 `[a,b] <- …` 被解析为索引访问；
IL void 模块调用报 IL001；模块 `FuncLangValue` 错误位置 0:0；锁定变量未知成员错误码未统一。

### 8.39 第十六批：解析断句、运算符表达式、集合契约与 IL/VM 作用域（2026-12-13）

四个代理在旧 HEAD `7a31a185` 的 worktree 上并行开发，补丁挑拣回主线 `acfbcc06` 后复验；
冲突处理与裁决见 `batch16.md` §2。

三模式探针（主仓 Release 二进制，`/tmp/b16/`）：

```text
p1_newline      5 / 4
p2_pipe         SYNTAX_ERROR（解析期，三模式一致）
p3_defer        SYNTAX_ERROR（顶层，三模式一致）
p4_postfix      6,4 / 10,4 / 6,4
p5_voidqq       v / after=
p6_dupdict      1:2（Count=1）
p7b_json        json=0 / ncount=2
p8_constleak    first=1
p9_voidmod      x=
p10b_modpos     未捕获 ARGUMENT_ERROR，调用点第 2 行（VM 列 12）
p11_lockmember  ATTRIBUTE_ERROR
gconst / lconst / tconst / closure_const / p9_locked / p9b / p9b_assert 三模式一致
```

合并期回归：五参 `Run` 绕过 `IlDelegateFuncLangValue` 的三参重写，导致高阶函数调用
在 IL 得到 void（`SYN-FN-001-N5` 失败）。修复为 `Method is null` 时保留三参虚分派后，
最小复现 `/tmp/fncall.old8` IL 恢复 `30 / 5`。

测试：

```text
dotnet test tests/Old8Lang.Tests.Parser -c Release        -> 955 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1902 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 991 passed / 4 failed：TASK002-N1/TASK004-N1/THREAD001-N1/VECTOR-STATIC-N1，
     均为 known-defects.json 已登记项，无 UNEXPECTED_PASS
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0
```

遗留（已记 Todo）：
- 锁定变量未知成员的类型名口径与 IL 位置仍不一致（错误码已统一）。
- 原生转换失败的消息形态：IL 带 `CAST_ERROR`，解释器/VM 仍是裸宿主消息。

PR 门禁（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，
run `20261212T173804Z-9b73dff2`，结果见 `tests/artifacts/20261212T173804Z-9b73dff2/summary.json`）：
Parser 955、Conformance 995、Runtime 102、Backends 1902（2 skipped）、Libraries 109、
LanguageServer 556、Integration 148，`failures`/`knownFailures`/`knownDefectRecovered`/`infrastructureErrors` 均为空，进程退出码 0。
（`Runtime` 条目 `exitCode: 1` 但 `failed: 0`，与批次 15 门禁记录形态一致，未影响 gate 判定。）

### 8.40 第十七批：异常绑定、错误对象表面、枚举语义与 IL 语句/OOP 缺口（2026-12-13）

四代理并行（exceptions / error-surface / enums / il-oop），主线逐项移植后复跑契约（探针 `/tmp/b17/`，脚本 `/tmp/run_b17.sh`）。

```text
ex1_null         named-null:true / bare:x                  三模式一致
ex2_list         arr-tostr:[1, 2, 3] arr-index:1
                 dict-tostr:{"a": 1} dict-key:1             三模式一致
ex3_rethrow      rethrow:outer:inner                       三模式一致
ex4_typeof       typeof:ZeroDivisionError                  三模式一致
ex5_msg          msg=除零错误 code=ZERO_DIVISION_ERROR     三模式一致（IL 不再泄漏宿主英文消息）
                 第 2 行 throw "boom" 的 e.Message：三模式均 ATTRIBUTE_ERROR
ex6_strmsg       type=String
                 smsg-err:类型 'String' 没有属性 'Message'  IL/VM 一致；-f 消息里仍是 StringLangValue（见遗留）
errval           bare-id:ZERO_DIVISION_ERROR bare-print:除零错误 print:除零错误
                 str:除零错误 strtype:String val:boom       三模式一致（错误值 ToStr 为裸消息）
en1_str          name=Green num=20 int=20                  三模式一致（as string 取成员名，ToStr 仍数值）
en2_missing      missing:名称 'Color.Yellow' 未定义          -f/-vm 运行期 NAME_ERROR；IL 编译期 NAME_ERROR
en3_cross        eq=false lt-err:不能比较不同枚举类型 'First' 和 'Second'
                                                           -f/-vm 运行期；IL 编译期拒绝（stage 差异）
en4_const        rw=3,all=7                                三模式一致（枚举成员常量表达式求值）
d_iloop         total:21                                   三模式一致
d_voidlambda    lambda-ok                                  三模式一致
d_spawn         spawn:Thread(Id: 4) / Thread#1             三模式均成功（线程显示为既有差异）
iface_missing   err:METHOD_NOT_FOUND_ERROR:类 'Broken' 中未找到方法 'work'
                                                           -f/-vm 运行期；IL 编译期
iface_default   default                                    三模式一致
generic_mismatch  err:TYPE_ERROR:类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配
generic_mismatch2 ... 期望 int，但得到 array。参数 'x' 类型不匹配   （容器名与解释器一致）
                                                           -f/-vm 运行期；IL 编译期
il1_destructure total=14                                   三模式一致
```

阶段差异（刻意保留）：IL 对「枚举缺失成员 / 跨枚举排序 / 接口缺失实现 / 泛型实参不匹配」在编译期报错，解释器与 VM 在运行期；错误码与消息文本三模式一致。

探针外发现的既有差异（已记 `changes/Todo.md`，本批不修）：
- `catch (ZeroDivisionError e)` 类型化 catch 仅解释器可用，IL/VM 不捕获（`ex7_extra`：`-f` `typed:ZERO_DIVISION_ERROR`，IL/VM 原样抛出）。
- 普通缺失方法 `c.missing()`：`-f` 报 `ATTRIBUTE_ERROR`，IL/VM 报 `METHOD_NOT_FOUND_ERROR`（`il_missing_call`）。
- 显式泛型类型实参 `<list>`：三模式分别以不同错误失败（`generic_ok`），既有解析/类型系统限制。
- `spawn(obj.method, args...)` 带额外实参时 IL 不支持（`spawn_args`：`-f`/`-vm` 得 15，IL 编译期 `类型 C 没有属性 work`）；无额外实参的 `spawn(c.work)` 三模式可用。

测试：

```text
dotnet build apps/Old8Lang.App -c Release          -> 0 错误 / 0 警告
dotnet test tests/Old8Lang.Tests.Parser -c Release        -> 955 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1916 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance -c Release
  -> 991 passed / 4 failed：TASK002-N1/TASK004-N1/THREAD001-N1/VECTOR-STATIC-N1，
     均为 known-defects.json 已登记项，无 UNEXPECTED_PASS
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0
```

PR 门禁（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`）：退出码 0，
七个项目全部 Completed，`knownFailures` / `knownDefectRecovered` / `infrastructureErrors` 均为空。
可见汇总：Libraries 109/109、LanguageServer 556/556、Integration 148/148（其余项目同样 exitCode 0，
脚本仅在输出尾部保留了最后三个项目的明细），无失败、无恢复的已知缺陷。

### 8.41 第十八批：defer/using 生命周期、泛型约束与泛型类静态成员（2026-12-13）

三代理并行（lifecycle / constraints / generic-static），基线旧提交 `7a31a185`，逐文件移植到主基线 `36d92793`。明细见 batch18.md。

三模式探针（`apps/Old8Lang.App -c Release`，探针目录 `/tmp/b18/`）：

```text
defer_loop2     -> count=3（-f/-il/-vm）
defer_loop_var  -> Loop 1/2/3 后 Defer 3/2/1（三模式）
defer_cstyle    -> D2/D1/D0（三模式）
defer_throw     -> stderr "Defer执行异常: Defer error"，继续 Defer 1 / After，外层 catch 不触发（三模式）
defer_order     -> dispose / boom / defer / catch / after（三模式，异常从 using 块抛出时顺序一致）
using_defer     -> dispose 一次，块后 open=false（三模式）
dispose_using   -> open=false（三模式，IL 此前从不调用）
comparable2     -> 1 / -1 / -1（三模式，IL 无 [DEBUG] 行）
iface_constraint-> Has implements IHas 满足 <T: IHas>（三模式接受）
base_constraint -> Child extends Base 满足 <T: Base>（三模式接受）
constraint_class-> 三模式语言级 TYPE_ERROR（解释器运行期可捕获，IL/VM 编译期）
generic_static  -> count=2（三模式）
gen_static_bare -> 1/2/2/0/3/3（三模式，Counter<int> 与 Counter<string> 静态计数共享）
oop005n1        -> 99,ok|null,true,x,false,7,false（三模式）
oop005n2        -> 1,s,2（三模式）
break_try       -> count: 5, sum: 18（三模式）
```

严格档回归与修复：

- 首次严格档复跑发现 SYN-OOP-005-N1（IL「类 'Box' 中未找到方法 'get'」）：无静态成员的泛型类也生成静态壳，抢占类名解析；`TryDefineGenericStaticShell` 在 `StaticVariates.Count == 0` 时直接返回后通过。
- SYN-OOP-005-N2 报「预期语言错误但执行成功」：用例残留旧 ModeOverrides，删除后按 `1,s,2` 成功契约通过。
- `O8_CONFORMANCE_STRICT=1` 全量：`Failed: 4, Passed: 991, Total: 995`，仅剩 4 条 known-defects（TASK002-N1 / TASK004-N1 / THREAD001-N1 / VECTOR-STATIC-N1），无 UNEXPECTED_PASS。

测试：

```text
dotnet build apps/Old8Lang.App -c Release                     -> 0 错误 / 0 警告
dotnet test tests/Old8Lang.Tests.Backends -c Release          -> 1916 passed / 2 skipped / 0 failed
python3 tests/Tools/update_scenario_catalog.py                -> uncoveredScenarios=0
python3 tests/Tools/run_tests.py --profile default -c Release --gate pr -> exitCode 0（七项目 Completed）
```

PR 门禁的 `failures` 仅列出 `GenericClassWithStaticMembers_CompilesAndExecutesCorrectly`：该保留用例断言「静态字段按特化隔离」，与三模式统一后的共享契约冲突。改为 `Counter.count` 写法并断言共享（`Counter<int>`/`Counter<string>` 同为 3）后，`GenericClassRetainedTests` 5/5、Backends 全量 1916/2 skipped 通过。解释器对 `Counter<T>.count` 写法的缺口另记 `changes/Todo.md`。

### 8.42 第十九批：生成器清理、异步形态与 VM 重载分派（2026-12-13）

四代理并行（generator-cleanup / async-shapes / pipeline-filter / vm-overload），基线 `3eb674d8`，逐文件移植到该提交之上。明细见 batch19.md。async-shapes 的两处冲突按主基线既有契约保留 `FriendlyMessage`（裸首行），并删除 `ExceptionWrapper` 中重复的 `Message`/`ErrorCode` 定义；IL 的 `Message` 与解释器/VM 统一为 `FriendlyMessage`。

三模式探针（`apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App`，探针目录 `/tmp/b19a`~`/tmp/b19d`）：

```text
p1_lazy（惰性推导式提前 break）        -> 1（三模式，来源生成器 finally 执行一次）
p1_full / p2j_full                     -> 三模式一致
p2j_syncgen（async for 迭代同步生成器）-> j:1（三模式）
whenany_mixed  -> x / done（三模式）
whenany_async  -> fast / fast（三模式）
async_nested_catch3 -> 除零错误 / ZERO_DIVISION_ERROR / 除零错误（三模式）
overload -> generic: 42 / int: 42 / generic: test / string: test（三模式）
dedicated_only -> int: 7 / string: hi / two: 5（三模式）
```

说明：基线可复现的是「同步生成器在 `async for` 中提前退出无清理」，异步生成器形态三模式已一致；`p2_asyncfor` 1/1/1 仅作对照。同步生成器管线 filter（220）按同形状复测三模式通过，缺陷已被前批收口，只保留回归用例。

测试：

```text
dotnet build Old8Lang.sln -c Release                      -> 0 错误
dotnet test tests/Old8Lang.Tests.Parser -c Release        -> 955 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1927 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 Conformance                       -> 991 passed / 4 failed（仅 VECTOR-STATIC-N1 / TASK002-N1 / TASK004-N1 / THREAD001-N1，无 UNEXPECTED_PASS）
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0（covered 2683 / applicable 3067）
python3 tests/Tools/run_tests.py --profile default -c Release --gate pr -> exitCode 0（Parser 955 / Conformance 995 / Runtime 99 / Backends 1927+2 skipped / Libraries 109 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空）
```

新增/调整回归：

- `GeneratorEarlyExitCleanupTests`（5 例，惰性推导式与 `async for` 迭代同步生成器的提前退出清理）。
- `GeneratorPipelineFilterCrossModeTests`（同步生成器 source/filter/transform 管线，三模式 220）。
- `AsyncShapeUnificationRegressionTests`（3 例：WhenAny 混合 Delay/FromResult、两个异步函数、嵌套异步异常 catch 值）。
- `VMBatch19OverloadDispatchTests`（2 例：泛型+专用重载、仅专用重载）。
- `AwaitRetainedTests` 改为单次 `await Task.WhenAny(tasks)` 的成功契约；`PatternQueryConformanceTests` 删除 `SYN-PAT-004-D1` 的解释器 `0` 分层期望。
### 8.43 第二十批：用户类扩展、块作用域、整数边界与解构原子性（2026-12-13）

四代理并行（extension-userclass / scope-branch / int-literals / destructure-atomic），基线 `45d08190`（批次 19 提交），逐文件移植并各自复验；同步生成器 `BreakFlag` 与生成器上下文消费在主基线直接修复。明细见 batch20.md。

三模式探针（`apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App`，探针目录 `/tmp/b20*`）：

```text
ext1（用户类扩展 + 内置 string 扩展）     -> plain / class / class! / hi!（三模式一致）
scope1（if 体变量外泄）                   -> 三模式均报未定义/未声明
scope2（for 内 if/else 声明后外读）        -> 三模式均在 total + x 处报未定义/未声明
int1（大整数与 1e-9 显示、减法下溢）       -> 9.223372036854776E+18 / 1E-09 / -2147483649（IL 下溢为文档化回绕 2147483647）
nested1（类方法体内嵌套具名函数捕获 this） -> ok:hi / 5（三模式一致）
destr1（嵌套元组解构失败原子性 + try/catch）-> 1|1|2|3（三模式一致）
compose（泛型函数返回参数化 lambda）       -> compose=30（三模式一致）
breakflag / genctx / genctx2 / genctx5     -> total=3 / cleanup / total=60（三模式一致）
```

测试：

```text
dotnet build Old8Lang.sln -c Release                      -> 0 错误
dotnet test tests/Old8Lang.Tests.Parser -c Release        -> 955 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1968 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 995 passed / 0 failed
O8_CONFORMANCE_STRICT=1 Conformance                       -> 991 passed / 4 failed（仅 VECTOR-STATIC-N1 / TASK002-N1 / TASK004-N1 / THREAD001-N1，无新增/UNEXPECTED_PASS）
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0（entries 848 / covered 2683 / applicable 3067）
python3 tests/Tools/run_tests.py --profile default -c Release --gate pr -> exitCode 0（Parser 955 / Conformance 995 / Runtime 209 / Backends 1968+2 skipped / Libraries 109 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空）
```

新增/调整回归：

- `UserClassExtensionCrossModeTests`（2 例：用户类扩展三模式、类方法优先且内置 string 扩展不变）。
- `CrossModeBlockScopeIsolationTests`（10 例：if/elif/else/while/for/for-in 体内新绑定不外泄，外层赋值写穿）。
- `VMBatch20NumericBoundaryTests`（8 例：三模式显示一致、VM 减法提升、IL 回绕对照、VM `TypeOf` 差异）。
- `NestedNamedFunctionThisCaptureTests`（7 例：类方法体内嵌套具名函数捕获 `this` 与局部）。
- `CrossModeDestructuringAtomicityTests`（10 例）与既有 `FixedDestructuringAtomicityTests` 合计 17/17。
- `GenericLambdaComposeTests`（2 例：泛型函数返回参数化 lambda）。
- `GeneratorEarlyExitCleanupTests` 新增同步生成器位于异步生成器上下文的整段消费用例；`AsyncFor_BreakOverSyncGenerator_DoesNotLeakBreakFlagToOuterLoop`。
- `ConditionalImportTests` / `InterpreterExceptionBindingTests` 各 1 例改为「语句前预声明 + 分支内赋值」，适配 else 块作用域隔离。
- `NativeCollectionWriteTests.ConcurrentRemoveAtAndAdd_ThenSequentialAdd_NoCorruption` 的后台线程补捕语言层 `InvalidOperationError`，修复用例偶发中止测试宿主的问题（单用例连续 5 次干净通过）。

### 8.44 第二十一批：扩展优先级、显式泛型与重载选择（2026-12-13）

探针（`apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App -f | -il | -vm`）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b21extprec.old8` | `extension list { func Count() -> int { return 999 } }` + `values.Count()` | `3` | `3` | `3` |
| `/tmp/b21genext.old8` | `extension list<T: struct>` 求和 | `6` | `6` | `6` |
| `/tmp/b21ovl2.old8` | 泛型 + int/string 专用重载，`process(3.14)` | `generic:3.14` | `generic:3.14` | `generic:3.14` |
| `/tmp/b21gcall_b.old8` | 非泛型声明在前，`process<int>(42)` / `process(7)` | `generic:42` / `int:7` | 同左 | 同左 |
| `/tmp/b21gcall_bad.old8` | `process<int>("s")` | `TYPE_ERROR` | `TYPE_ERROR` | `TYPE_ERROR` |
| `/tmp/b21vmplain2.old8` | 三重重载 `process(42)` / `process("x")` / `process(2.5)` | `int:42` / `string:x` / `generic:2.5` | 同左 | 同左 |
| `/tmp/ovl_g.old8` | 泛型 void 函数 + `process(42)` | `generic: 42` | `generic: 42` | `generic: 42` |
| `/tmp/b21len.old8` | 无扩展 `values.Length()`（顺带发现） | `ATTRIBUTE_ERROR` | `3` | `3` |

测试：

```text
dotnet build Old8Lang.sln -c Release                      -> 0 错误
dotnet test tests/Old8Lang.Tests.Parser -c Release        -> 955 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 1987 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 996 passed / 0 failed
O8_CONFORMANCE_STRICT=1 Conformance                       -> 992 passed / 4 failed（仅 VECTOR-STATIC-N1 / TASK002-N1 / TASK004-N1 / THREAD001-N1）
dotnet test tests/Old8Lang.Tests.Runtime -c Release       -> 209 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Libraries -c Release     -> 109 passed / 0 failed
dotnet test tests/Old8Lang.Tests.LanguageServer -c Release-> 556 passed / 0 failed
dotnet test tests/Old8Lang.Tests.Integration -c Release   -> 148 passed / 0 failed
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0（entries 848 / covered 2684 / applicable 3068）
```

新增/调整回归：

- `OverloadResolutionByArgumentTypeTests`（5 例；VM 专用重载分派纳入断言，class 注释同步更新）。
- `ExplicitGenericOverloadResolutionTests`（6 例；声明顺序 A/B、显式/隐式调用与类型错误）。
- `GenericExtensionConstraintCrossModeTests`（5 例；约束满足/违反三模式一致、VM 先行的全局注册污染顺序）。
- `ExtensionMethodPrecedenceTests`（3 例；原生优先、扩展兜底、按类型回收后不可见）。
- `FunctionsConformanceTests` 新增 `SYN-FN-006-N3`（扩展方法优先级场景），`ConformanceHarness` 在用例结束回收扩展注册。
- `GenericVoidFunctionIlTests`（1 例，6 个形状：症状探针、`-> void`、双参数、泛型→泛型、结果与 `null` 比较、void 包装返回；修复前该用例以 IL001 失败）。
- 顺带发现已记入 `changes/Todo.md`：解释器 `ListLangValue` 缺 `Length()`（IL/VM 原生提供）。

### 8.45 第二十一批补齐：解构解析/类型校验与错误表面（2026-12-13）

两个并行代理均到达轮次上限，补丁由主分支取回复验（代理 A：`wt-ilvoid`；代理 B：`/tmp/b22b-worktree`）。

探针（`apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App -f | -il | -vm`）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22destr.old8` | `a <- 1` 后接顶层 `(x, (y, z)) <- (1, (2, 3))` | `123` | `123` | `123` |
| `/tmp/b22destrbad.old8` | 嵌套解构 `("x", (2, 3))` 进 `int` 目标并 catch | `TYPE_ERROR` / `0` | `TYPE_ERROR` / `0` | `TYPE_ERROR` / `0` |
| `/tmp/b22attr.old8` | `x <- "boom"; x.Message` | `ATTRIBUTE_ERROR` 类型 `'String'` | `INVALID_OPERATION_ERROR` 类型 `String` | `ATTRIBUTE_ERROR` 类型 `'String'` |
| `/tmp/b22lock.old8` | `Lock("abc").NoSuchMember` | `ATTRIBUTE_ERROR` 类型 `'String'`，JSON 行 2 | 同左，行 2 | 同左，行 2 |
| `/tmp/b22conv.old8` | `Math.Factorial("abc")` | `CAST_ERROR`，行 2 | 同左，行 2 | 同左，行 2 |
| `/tmp/b22method.old8` | 普通类实例 `c.missing()` | `METHOD_NOT_FOUND_ERROR` | 同码（编译期） | 同码 |

测试：

```text
dotnet build Old8Lang.sln -c Release                      -> 0 错误
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 2006 passed / 2 skipped / 0 failed（新增 19 例）
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 996 passed / 0 failed
O8_CONFORMANCE_STRICT=1 Conformance                       -> 992 passed / 4 failed（仅 VECTOR-STATIC-N1 / TASK002-N1 / TASK004-N1 / THREAD001-N1）
python3 tests/Tools/update_scenario_catalog.py            -> uncoveredScenarios=0（entries 848 / covered 2684 / applicable 3068 / mappingRate 0.8748）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr -> 退出码 0；七项目 0 failed / 0 unregisteredFailure
```

新增回归：

- `ParserLineTerminationAndDeferScopeTests` 新增 `NewLineParenAfterStatement_StartsNestedTupleDestructuring` 与 `…StartsDeepNestedTupleDestructuring`。
- `TypedDestructuringTypeCheckCrossModeTests`（9 例：定长数组/元组/嵌套/剩余解构的类型错误可捕获、失败不写目标、成功路径不变）。
- `AttributeErrorTypeNameTests`（5 例：String/Int/Bool 缺失属性用语言类型名；跨模式类型名一致；缺失方法不泄漏内部名）。
- `ErrorSurfaceCrossModeBatchTests`（4 例：模块桥接 `CAST_ERROR`、锁定变量类型名与位置、缺失方法错误码、属性访问仍为 `ATTRIBUTE_ERROR`）。
- 代理 A 的 `TypeInferenceVisitor` / `GenericMethodSpecializer` 与 `GenericVoidFunctionIlTests` 属于 §1.5 同一修复，主分支仅保留一份。

遗留观察（未改）：IL 对普通缺失属性返回 `INVALID_OPERATION_ERROR` 而非 `ATTRIBUTE_ERROR`，属错误码口径差异，单独追踪。

### 8.46 第二十二批主分支先合入项：集合 Length() 与缺失属性错误表面（2026-12-13）

探针（`apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App -f | -il | -vm`）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22len.old8` | `values.Length()` / `arr.Length()` / `values.Count()` | `3,4,3` | `3,4,3` | `3,4,3` |
| `/tmp/b22attr2.old8` | `x <- "boom"; x.Message` | `ATTRIBUTE_ERROR` 类型 `'String'`，2:13 | 同码同消息，编译期 2:13 | 同码同消息，2:11 |
| `/tmp/b22attr3.old8` | 用户类 `u.nope` | `ATTRIBUTE_ERROR` 类型 `'User'` | 同码同消息，编译期 10:8 | 同码同消息（类型名由 `BytecodeObject` 改为 `User`），10:6 |
| `/tmp/b22dictattr.old8` | 字典 `d.nope` | `KEY_ERROR 键 'nope' 不存在` | `ATTRIBUTE_ERROR 类型 'Dictionary'` | 同 IL |

测试：

```text
dotnet build Old8Lang.sln -c Release                      -> 0 错误
dotnet test tests/Old8Lang.Tests.Backends -c Release      -> 2007 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Conformance -c Release   -> 996 passed / 0 failed
```

改动与回归：

- `LangListCountMethod.Names` 补齐 `Length`/`length`，解释器列表/数组的 `Length()` 与 IL/VM 同值；`ErrorSurfaceCrossModeBatchTests.CollectionLengthAlias_CallableAcrossModes` 覆盖三模式。
- `DotOperatorILHelper` 缺失成员改抛 `AttributeError`（成员访问位置 + `DescribeTypeName`）；`SYN-OP-007-E1/E2`、`SYN-OOP-001-E2` 的 IL 覆写错误码同步为 `ATTRIBUTE_ERROR`。
- VM `BytecodeObjectInstance` 缺失成员改用 `bytecodeObj.ClassName`；`ErrorSurfaceCrossModeBatchTests.PlainClassMissingProperty_ReportsAttributeErrorAcrossModes` 扩为三模式。

遗留观察（未改，已记 Todo）：字典点访问缺失键解释器 `KEY_ERROR` vs IL/VM `ATTRIBUTE_ERROR`；私有成员访问解释器/IL `ATTRIBUTE_ERROR` vs VM `ACCESS_VIOLATION_ERROR`。

### 8.47 第二十二批反射元数据（代理 reflection，2026-12-13）

探针（三模式）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22refl_type.old8` | `GetType("NoSuchType")` | `INVALID_OPERATION_ERROR 找不到类型` | 同码（运行期） | 同码 |
| `/tmp/b22refl_iface.old8` | 接口 `IsInterface()` / `IsClass()` / `GetAllTypes()` 含接口 | `true/false/true` | `true/false/true` | `true/false/true` |
| `/tmp/b22refl_base.old8` | 独立类 / `Dog extends Animal` / `extends LangObject` 的 `baseClass` | `true/Animal/LangObject` | `true/Animal/LangObject` | `true/Animal/LangObject` |

测试：

```text
dotnet build Old8Lang.sln -c Release  -> 0 错误
ReflectionMetadataCrossModeTests（5 例） + 反射/跨模式定向（63 例） -> 0 failed
```

改动文件：`IVirtualMachine`（新增 `GetInterfaces`/`GetMixins` 默认实现）、`VirtualMachine.Core`、`VMReflectionHelper`（`GetAllTypeNames`/`HasType`/`IsInterfaceType`）、`GetTypeFunction`、`GetAllTypesFunction`、`TypeJudgmentMethods`、`ReflectionHelper`（声明的父类登记与缺失类型错误码）、`CompilerVisitor.Statements2`（登记 `ParentClassName`）。

残余风险：IL 持久化重载不经过父类登记表，显式 `extends LangObject` 的 `baseClass` 可能回落为 null；VM `GetAllTypes` 顺序与解释器注册序不同，只保证集合内容一致；模块导入接口未单独实测。

### 8.48 第二十二批集合语义（代理 collections，2026-12-13）

探针（三模式输出一致）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22c_eq.old8` | 列表/数组/字典（键序不同）/数组与列表的 `==` | `true/false/true/true/false` | 同左 | 同左 |
| `/tmp/b22c_concat.old8` | `[1,2,3] + {4,5}` | `INVALID_OPERATION_ERROR 无法对类型 Array 和 List 执行加法` | 同左 | 同左 |
| `/tmp/b22c_sort.old8` | `SortBy((a,b)->b-a)` 与 `SortBy((x)->x)` | `3,2,1` / `1,2,3` | 同左 | 同左 |
| `/tmp/t194.old8` | `void` 返回值 `!= null`（合并回归） | `true` | `true` | `true` |

测试：

```text
dotnet build Old8Lang.sln -c Release  -> 0 错误
CollectionSemanticsCrossModeTests（5 例）+ ReflectionMetadataCrossModeTests（5 例）+ ErrorSurfaceCrossModeBatchTests -> 15 passed
Backends 全量 -> 2017 passed / 2 skipped / 0 failed
Conformance 全量 -> 996 passed
```

改动文件：`LangCollectionOperations`（`DeepEquals` 与非集合值退回 `EqualsForDynamic`）、`ArrayLangValue`/`ListLangValue`（混合拼接抛错）、`LangListSortByMethod`（VM 双参数比较器按元数据形参个数识别）、`VirtualMachine.Helpers.Comparison`（原生集合走 `DeepEquals`）、`ComparisonOpHelper`（集合静态类型与 object 动态分支）、`NumericBinaryOpHelper`（保留语言层加法回退）。

合并注意：代理补丁把 `GenerateNotEquals` 的 `else if` 链拆成独立的 `if`，`VoidLangValue != null` 会同时执行 `Equal` 与对象比较两条路径，生成无效 IL（`T194_VoidComparedWithNull_AllModes` 抓获）；已改回 `else if` 并复验。

残余风险：集合相等对同一对象内的自引用结构未专门覆盖（字典点访问缺失键的错误码已在本批 §8.49 统一）。

### 8.49 第二十二批字典点访问契约（2026-12-13）

裁决：原生字典的点访问按解释器 `DictionaryLangValue.Dot` 语义——`Count`/`Length` 为长度、`Keys`/`Values` 为集合、其余成员按字符串键取值，缺失抛 `KEY_ERROR`。

探针（三模式输出一致）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22dict3.old8` | `d.a`、`Count`、`Length`、`Keys.Join(",")`、`Values.Join(",")` | `1/2/2/a,b/1,2` | 同左 | 同左 |
| `/tmp/b22dict4.old8` | `d.nope` | `KEY_ERROR 键 'nope' 不存在` | 同左 | 同左 |

测试：

```text
dotnet build Old8Lang.sln -c Release  -> 0 错误
CollectionSemanticsCrossModeTests（7 例，新增 2 例） -> 0 failed
Backends 全量 -> 见批次收口记录
```

改动文件：`DotOperatorILHelper`（`IDictionary` 成员分派 + `GetDictionaryMember`/`GetDictionaryCollection`）、`VirtualMachine.Instructions.Exception`（GetField 按 `IDictionary` 分派，缺失 `KeyError`）、`TypeInferenceVisitor.ExpressionsAndValues`（字典成员推断与发射端对齐，`Keys`/`Values` → `List<object>`）。

推断对齐原因：`d.Keys` 原先按 CLR 属性推断为 `KeyCollection`，而发射端物化为 `List<object>`，`Join` 在类型解析阶段找不到；对齐后 `d.Keys.Join(",")` 三模式一致。

残余风险：字典键本身不是字符串时点访问不可用（只按字符串键查找，与解释器一致）；`Count`/`Length` 在 IL/VM 走 CLR 属性、不经语言层同名方法，若将来语言层重定义其语义需同步。

### 8.50 第二十二批错误对象文本与模块别名导入（2026-12-13）

错误对象 ToString：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22tostr.old8` | `catch (e)` 后 `e.ToString()`（1/0） | `除零错误` | 同左 | 同左 |

改动：`ErrorLangValue.Split.cs` 的 `ToString` 分支返回语言层 `ToDisplayString()`；此前解释器无该方法、IL/VM 委托 CLR 得到不同文本。回归 `ErrorSurfaceCrossModeBatchTests.CaughtErrorToString_MatchesLanguageTextAcrossModes`。

模块别名（文件模块）：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22lazy/main.old8` | `lazy import "mod" as m`；`m.value`、`m.twice(21)` | `42 / 42` | 同左 | 同左 |
| 标准库别名 | `import "Math" as mm`；`mm.Factorial(5)` | `120` | `120` | `120` |

修复前 VM 对 `import "mod" as m` 不发绑定指令，读 `m` 报 `NAME_ERROR 名称 'm' 未定义`。改动：`BytecodeVisitor` 对模块别名统一发 `GetModuleSymbol(ModuleObjectSymbol)` + `StoreGlobal`；`LoadedModule.TryGetSymbol` 对无显式模块对象的文件模块返回 `VmModuleValue`；VM 的 `GetField`/`CallMethod` 增加 `VmModuleValue` 分支，按导出符号解析闭包/函数并直接调用，缺失成员 `ATTRIBUTE_ERROR`。

条件导入：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b22cond/main.old8` | `is_debug <- true`，分支内 `import "debug_module" as debug` | `[DEBUG] hi` | 同左 | 同左 |
| `/tmp/b22cond2/main.old8` | `is_debug <- false`，走 else 分支 | `Production mode` | 同左（另有编译期展开模块的提示输出） | `Production mode` |

修复前 IL 在块内导入只做模块解析、不登记 `local.ModuleAliases`，读取别名报「变量 'debug' 未声明」。改动：`CompilerVisitor.Statements2.cs` 的 `VisitImportStatement` 在别名未登记且存在解释器上下文时补做块级登记。

动态导入（仅解释器，登记为已知限制）：

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `/tmp/b22dyn/main.old8` | `6 / 3.14159` | `IMPORT_ERROR`（随后 `NAME_ERROR module_name`） | `IMPORT_ERROR __dynamic_module__` |

裁决：`dynamic import` 依赖运行时路径解析，IL/VM 无对应指令；按 Todo 条目认可的方案保留解释器独有并写入 MODE_SUPPORT，不统一删除。

测试：

```text
dotnet build Old8Lang.sln -c Release  -> 0 错误
ModuleImportCrossModeBatch22Tests（3 例：lazy 别名 / 条件导入 true / false） -> 0 failed
ErrorSurfaceCrossModeBatchTests（7 例） -> 0 failed
```

改动文件：`ModuleRegistry.cs`（`VmModuleValue` 符号视图）、`BytecodeVisitor.Statements.ImportAndNative.cs`（别名绑定指令）、`VirtualMachine.Instructions.Exception.cs`（`VmModuleValue` 的 GetField/CallMethod 分派）、`CompilerVisitor.Statements2.cs`（块级别名登记）、`ErrorLangValue.Split.cs`（ToString）。

残余风险：IL 的模块体在编译期与运行期各执行一次（顶层既有行为），条件导入的模块顶层副作用在 IL 会多一次输出；`VmModuleValue` 的成员写入未实现（只读别名，与解释器一致）。

### 8.51 第二十二批补充：反向切片边界与 finally 完成状态回归（2026-12-13）

反向切片：

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b23slice/rev.old8` | `text[14::-1]` | `onmlkjihgfedcba` | 同左 | 同左 |
| 同上 | `list[::-1]`、`list[4::-1]` | `5,4,3,2,1` | 同左 | 同左 |
| 同上 | `list[::2]`、`list[1:4]`、`text[2:5]` | `1,3,5` / `2,3,4` / `cde` | 同左 | 同左 |
| `/tmp/b23slice0/main.old8` | `list[::0]` | `INVALID_OPERATION_ERROR 切片步长不能为0` | 同左 | 同左 |

原因：IL/VM 对省略的起点/终点固定取正向默认（0 / int.MaxValue），反向步长时循环直接为空。修复：边界默认值改由运行时按步长方向决定（反向：`length-1` → 哨兵 `-1`），VM 的 Slice 指令用 null 表示省略边界；反向负索引只调整 `< -1` 的值，保留 `-1` 语义。回归 `CollectionSemanticsCrossModeTests.ReverseSlice_WithOmittedBounds_MatchesInterpreterInAllModes`、`ZeroStepSlice_RejectedWithSameErrorInAllModes`（9 例通过）。

finally 完成状态回归：批次 22 的「finally 内 await 完整执行」改动先摘除待完成标志再恢复，导致 `try { return 1 } finally { break }` 在解释器返回 999（IL/VM 为 1）。修复：finally 自己的 `return` 覆盖待完成状态；待完成的 `return` 优先于 finally 内的 `break`/`continue`。探针 `/tmp/b22finret/main.old8` 三模式 `1/1`；`FinallyCompletionSemanticsTests` 6 例、`AsyncUnsupportedAwaitTests` 8 例通过（defer await 断言改为解析期报错）。

改动文件：`CollectionHelper.cs`（`ResolveOpenBounds` 与带 `hasStart`/`hasEnd` 的切片入口）、`CompilerVisitor.ExpressionsAndValues.cs`（两处切片发射改为可省略边界）、`BytecodeVisitor.Values.cs`（省略边界发 `LoadNull`）、`VM/Instructions/VirtualMachine.Instructions.Iterator.cs`（null 边界与步长 0 校验）、`VM/Helpers/VirtualMachine.Helpers.Slicing.cs`（null 边界与反向哨兵）、`TryStatementRuntimeExtensions.cs`（finally 完成状态优先级）。

残余风险：切片赋值/删除与元组切片显示格式仍按 Todo 原条待处理；IL 的步长 0 仍先抛宿主 `InvalidOperationException`，由顶层包装成 `INVALID_OPERATION_ERROR`，语言层错误码一致但异常类型不同。

### 8.52 第二十三批：切片赋值/删除三模式统一（2026-12-13）

探针 `/tmp/b23s/slice.old8`（列表等长替换/插入/空右侧删除/省略边界/负索引/start>end 交换/越界裁剪、数组等长替换、四种错误）：

| 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `xs[1:3] <- {9,9}` | `1,9,9,4,5` | 同左 | 同左 |
| `xs[1:1] <- {7,8}` | `1,7,8,9,9,4,5` | 同左 | 同左 |
| `xs[2:4] <- {}` | `1,7,9,4,5` | 同左 | 同左 |
| `xs[2:] <- {0}`、`xs[:1] <- {5}` | `1,7,0` / `5,7,0` | 同左 | 同左 |
| `ys[-2:] <- {9}`、`zs[3:1] <- {8}`、`os[1:99] <- {6,7}` | `1,2,9` / `1,8,4` / `1,6,7` | 同左 | 同左 |
| `arr[1:3] <- {8,9}`（数组等长） | `1,8,9,4` | 同左 | 同左 |
| 步长 2 | `INVALID_OPERATION_ERROR 切片赋值不支持步长参数…` | 同左 | 同左 |
| 字符串切片写 | `INVALID_OPERATION_ERROR 字符串是不可变类型，不支持切片赋值操作` | 同左 | 同左 |
| 数组改长度 | `INVALID_OPERATION_ERROR 数组切片赋值不支持改变数组大小…` | 同左 | 同左 |

实现：新增 `Old8Lang.Runtime/Execution/SliceAssignmentRuntime.Assign`，按解释器 `ListLangValue.SetSlice` 口径处理列表/数组/字符串；IL 的 `SetStatement` 遇到 `SliceExpression`/`SliceLangValue` 时压入集合、起止、步长、边界标记与右侧值后调用该助手（`CompilerVisitor.Statements.cs`）；VM 赋值语句同样降级，经原生助手 `__slice_assign` 调用（`BytecodeVisitor.Statements.Basic.cs`、`VirtualMachine.Helpers.FunctionCall.cs`）。省略边界由边界标记在运行期补 `0`/`length`，负索引、裁剪与 `start>end` 交换与解释器一致。

回归：`SliceAssignmentCrossModeTests` 2 例通过（列表全场景 + 三类错误逐模式断言）。

残余：元组切片 ToStr 格式（Todo 1684 剩余）仍待处理；嵌套切片写（`a[0][1:3] <- …`）未单独实测。

### 8.53 第二十三批：元组索引赋值只读化（2026-12-13）

探针 `/tmp/b23tup/idx.old8`（`t <- (1, 2, 3)` 后 `t[0] <- 9`）：

| 模式 | 结果 |
|---|---|
| `-f` | `TYPE_ERROR 无法对类型 Tuple 执行索引赋值` |
| `-il` | 编译期 `TYPE_ERROR 无法对类型 Tuple 执行索引赋值` |
| `-vm` | 运行期 `TYPE_ERROR 无法对类型 Tuple 执行索引赋值` |

改动：解释器索引赋值分支在取到集合值后对 `TupleLangValue` 直接抛 `TypeError`（`InterpreterVisitor.Statements.cs`）；IL 原先的 `INVALID_OPERATION_ERROR 无法对类型 tuple…` 改为 `TypeError 无法对类型 Tuple…`（`CompilerVisitor.Statements.cs`），VM 原生实现不变。三模式错误类型与消息一致。

回归：`E2ExecutionIntegrityRegressionsTests` 新增解释器用例并收紧 IL 用例为 `TypeError` 断言；`E2ExecutionIntegrityRegressionsTests` 与 `SliceAssignmentCrossModeTests` 合计 11 例通过。

### 8.54 第二十三批：嵌套切片赋值三模式可用（2026-12-13）

探针 `/tmp/b23nested/main.old8`：

| 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `a[0][1:3] <- {9}`（`a = {{1,2,3},{4,5,6}}`） | `1,9` / `4,5,6` | 同左 | 同左 |
| `m[1][0:2] <- {8,8}`（`m = [[1,2,3],[4,5,6]]`） | `8,8,6` | 同左 | 同左 |

修复前：解释器与 IL 静默不写入（输出仍为原值），VM 报「字节码模式下不支持的赋值左侧表达式类型: NestedSliceExpression」。

改动：解释器抽出 `ApplySliceAssignment` 供直接切片与 `NestedSliceExpression` 共用（`InterpreterVisitor.Statements.cs`）；IL 的 `EmitSliceAssignment` 拆出 `EmitSliceAssignmentCore(collectionExpr, start, end, step)`，新增 `EmitNestedSliceAssignment`（`CompilerVisitor.Statements.cs`）；VM 同样拆出核心方法并向 `NestedSliceExpression` 分派（`BytecodeVisitor.Statements.Basic.cs`）。内层集合按表达式求出后复用 `SliceAssignmentRuntime.Assign`，语义与直接切片一致。

回归：`SliceAssignmentCrossModeTests.NestedSliceAssignment_MutatesInnerCollection_AcrossAllModes`；连同元组与反射用例合计 14 例通过。

### 8.55 第二十三批：反射 IsInstanceOf 与 HasMember 三模式统一（2026-12-13）

探针 `/tmp/b23r/`：

| 场景 | 修复前 | 修复后（三模式一致） |
|---|---|---|
| `IsInstanceOf(Dog(), "Animal"/"Dog"/"Cat")` | `-f false/true/false`；`-il true/true/false` | `false/true/false` |
| `HasMember(c, "label"/"bump"/"count"/"increment"/"nope")` | `-f true,true,false,false,false` | `true,true,true,true,false` |
| 继承静态成员 `HasMember(d, "baseCount"/"baseReset")` | — | `true,true` |

裁决：`IsInstanceOf` 按 `API_REFERENCE` 的精确类名匹配；`HasMember` 包含静态成员（与 `GetMemberInfo` 的 `isStatic` 及 IL/VM 现状一致）。

改动：`ReflectionHelper.IsInstanceOf` 移除基类链/接口遍历；`ReflectionHelper.HasMember`、`HasMemberFunction` 增加静态成员判断；`ClassMetadata` 新增 `StaticMemberNames`，`TypeTemplate` 递归收集静态字段/方法名。

回归：`ReflectionSemanticsCrossModeTests` 2 例通过；`tests/Old8Lang.Tests.Backends` 全量 1650 通过、2 跳过（代理复验）；主树复跑 Slice/Reflection/E2 合计 14 例通过。

残余：解释器 `GetMemberInfo` 仍查不到静态成员（超出本条范围）；原始值 `IsInstanceOf` 的 `DescribeValueType` 兜底差异未动。

### 8.56 第二十三批：JSON 顶层数组/标量与空通道接收三模式统一（2026-12-13）

探针 `/tmp/b23js/toobj.old8`、`/tmp/b23js2/main.old8`、`/tmp/b23js/main.old8`：

| 场景 | 修复前 | 修复后（三模式逐字一致） |
|---|---|---|
| `ToObj("[]")` | VM 得 `null` | `toobj=false,true,0`（非 null、`is list`、`Count=0`） |
| `ToObj("42")` / `ToObj("{\"a\":1}")` | — | `num=42`；`obj=1,1` |
| `JsonDeserialize("[1,2]")` | 解释器 `ToObj` 路径只接受对象 | `arr=true,false,2`（`is list` 真、`is array` 假、`Len=2`） |
| 对象内嵌数组 `{"a":[1,2]}` | — | `objCount=1,a=true,false` |
| 空通道 `ChannelTryReceive(ch, 0)` | 解释器返回空字符串 | `recv=true`（语言 `null`） |

改动：`AnyValueFuncStatic.GetJsonElement` 按 `JsonValueKind` 分派，数组用 `ListLangValue(List<LangValueType>)` 构造（`Values` 被填充，`Len` 正确），对象经 `ToJsonObject` 合成 `JsonObjectLangValue`；`StringLangValue.ToObj` 返回类型放宽为 `LangValueType` 并按顶层种类返回；`ChannelTryReceiveFunction.ExecuteInternal` 超时/空通道返回 `NullLangValue`。

回归：`CrossModeCollectionValueSemanticsTests.JsonDeserializeAndToObj_TopLevelArrayAndScalar_MatchAcrossModes`（含原有 5 例共 6 例通过）；`ConcurrentPrimitiveTests` 中空接收断言改 `NullLangValue`。

残余：通道 dispose 后发送的报错信息仅 IL 少一层「调用全局函数 ChannelSend 时发生错误」前缀（IL 全局函数宿主异常包装，见 `changes/Todo.md` 对应条目），异常类型与可捕获性一致。

### 8.57 第二十三批：命名实参、空列表下标赋值与元组/字典收口（2026-12-13）

**命名实参（Todo 1602）**

探针 `/tmp/b23p/valid.old8`（默认值 + params + 部分命名覆盖）：

| 模式 | 输出 |
|---|---|
| `-f` / `-il` / `-vm` | `h_b=703 / h_1=108 / h_0=708 / g_0=0 / g_3=3 / m_c=129 / m_ac=426`（逐行一致） |

探针 `/tmp/b23p2/params_named.old8`、`/tmp/b23p2/missing.old8`：

| 场景 | 三模式结果 |
|---|---|
| `g(xs: 1)`（params 命名） | `ARGUMENT_ERROR 参数错误：不支持对 params 参数 'xs' 使用命名参数` |
| `f(a: 1)`（缺少必需 b） | `ARGUMENT_ERROR 参数错误：函数 'f' 的必需参数 'b' (第2个参数) 未提供值` |
| `f(1, 2, 3)`（位置实参超量） | `ARGUMENT_ERROR 参数错误：函数 'f' 期望最多 2 个参数，但实际提供了 3 个参数` |

IL 在编译期报同一码同一文（阶段差异已登记），解释器/VM 在运行期。修复：`CompilerVisitor.ExpressionsAndValues.ValidateNamedArguments` 按统一顺序校验，`VirtualMachine.Helpers.FunctionCall.ArrangeArgumentsWithNamed` 同步；`TypeInferenceVisitor` 对命名实参调用按 `object`（或已知类类型）推断返回类型，消除 IL 全默认部分覆盖时的二次装箱错误值。

**空列表字符串下标赋值（Todo 1640）**

探针 `/tmp/b23p/emptyb.old8`：`x <- {}` 后 `x["k"] <- 1`，三模式逐行一致：
`caught / 类型不匹配: 期望 IntValue，但得到 StringLangValue / done`。

修复：IL 的 `SetStatement` 对 Array/List 走 `IlIndexHelper.SetArrayItem/SetListItem`（非整数键 `TypeError("IntValue", 实际类型名)`）；VM 的 `GetIndex`/`SetIndex` 统一经 `ToIntIndex`，并移除先于它的旧「索引类型不匹配」守卫（此前 VM 先报 `期望 int，但得到 String`）。

**元组与字典收口（Todo 1691 / 1698 / 1705）**

- `/tmp/b23c/tuple_slice.old8`：三模式 `(2, 3) / (2, 3) / (1, 2) / [2, 3] / [2, 3]`。`CollectionHelper.Slice` 对 `ITuple` 用 `CreateNativeTuple` 重建 ValueTuple；`VMValueFormatter` 对 `ITuple` 按 `(…)` 展开。
- `/tmp/b23c/tuple_eq.old8`：三模式 `false/true/false/false/true/false`。IL 相等性改由 `ComparisonOpHelper.IsValueTupleType` + `IlValueBridge.ValuesEqual` 逐元素比较（`==` 与 `!=` 两处）。
- `/tmp/b23c/dict_pair.old8`：三模式 `a 10 b 20 a 10 b 20`。IL 单标识符 for-in 构造 `ValueTuple<object, object>` 键值对（普通/async 两处）。
- `/tmp/b23t/t.old8`：三模式 `[3, 2, 1];[1, 2, 3];[5, 2];1;9;`（VM `Sort` 比较器、`-> tuple` 返回）。

回归：新增 `NamedArgumentsAndListIndexCrossModeTests`（3 例）、`TupleAndDictionaryCrossModeContractTests`（5 例）、`TupleCrossModeConsistencyTests`（2 例）；定向运行 42 例全过。

### 8.58 第二十三批门禁与提交（2026-12-13）

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 |
| Parser | 957/957 通过 |
| Backends 全量 | 2046 通过 / 2 跳过（首轮曾出现 1 例失败，为元组可变性契约更新前的旧用例 `TupleTests.TupleAssignment_ByIndex_ModifiesElement`，已改写为 `TupleAssignment_ByIndex_ThrowsTypeError` 并按新契约通过；随后两次全量复跑均 0 失败） |
| Conformance | 996/996 通过 |
| Conformance 严格档（`O8_CONFORMANCE_STRICT=1`） | 992 通过 / 4 失败，恰为已登记缺陷 `API-MOD-VECTOR-STATIC-N1`、`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` |
| 场景目录 | `uncoveredScenarios=0`，848 条目 |
| `run_tests.py --gate pr` | `failures=[]`、`knownFailures=[]`、`unregisteredFailure=0` |

提交范围：本批 12 项（batch23.md §1），排除 `.qoder/` 与 `o8probe-ml*.csv`。

### 8.59 第二十四批：错误边界、反射元数据与语法裁决（2026-12-13）

**类型化 catch 三模式对齐（Todo 1879）**

探针 `/tmp/b24p/catch2.old8`（具体类型优先、基类匹配、内层不匹配转外层重抛、非错误 `throw` 只进通用 catch）：

| 模式 | 输出 |
|---|---|
| `-f` / `-il` / `-vm` | `typed:ZERO_DIVISION_ERROR` / `base:ZERO_DIVISION_ERROR` / `outer:ZERO_DIVISION_ERROR` / `generic-thrown`（逐行一致） |

修复：IL 的 `ExceptionHelper.IsMatch` 先把 CLR 除零经 `ExceptionWrapper.ToLanguageError` 归一为 `ZeroDivisionError`，再沿基类链匹配；VM 的 `CheckCustomType` 对 `ErrorLangValue` 解包为 `Old8Exception` 后按继承链匹配。回归：`TypedCatchCrossModeTests` 5 例。

**显式泛型容器类型实参（Todo 1890）**

探针 `/tmp/b24p/generic.old8`（`id2<list>`、`id2<array>`、`id2<dict>`、嵌套 `id2<list>(id2<list>(…))`）：

| 模式 | 输出 |
|---|---|
| `-f` / `-il` / `-vm` | `3` / `2` / `1` / `2`（逐行一致） |

修复：`PrimaryParser.IsBuiltInTypeName` 补 `list/array/dict/dictionary/tuple/function/error/type/task`。该改动引出一处回归——`while i < list.Count()` 被误判为 `<list` 类型实参，Backends 全量出现 1 例失败（`GenericConstraintRegressionTests.GenericListOperations_CompilesAndExecutesCorrectly`）。已补裁定：外层非类型名且内置名后接 `.`/`[` 时仍按比较解析，探针 `/tmp/b24p/cmp.old8` 三模式均为 `6` / `2`；`ExplicitGenericOverloadResolutionTests` 增至 8 例。

**其余 9 项**

IL 全局函数宿主异常包装（972）、`GetFunctionInfo`/`GetTypeInfo` 元数据（1752/1757/1768）、`() -> void` 与字面量接收者裁决（1265/1843）、IL void 返回清栈与元组越界/CreateInstance 参数错误（1779/1821）、IL `spawn(obj.method, args...)`（1901）的根因与证据见 batch24.md §2；回归用例：`ReflectionMetadataCrossModeTests` 5 例、`VoidLiteralAndLiteralReceiverCrossModeTests` 3 例、`GlobalFunctionHostExceptionWrappingIlTests` 5 例、`TupleIndexAndCreateInstanceErrorTests`、`SpawnTests` 额外实参 1 例、Parser `VoidBodyAndLiteralReceiverParsingTests`。

**门禁**

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 |
| Parser | 962/962 通过 |
| Backends 全量 | 2069 通过 / 2 跳过（2071），0 失败（含本批新增回归与比较误判修复后的复跑） |
| Conformance | 996/996 通过 |
| Conformance 严格档（`O8_CONFORMANCE_STRICT=1`） | 992 通过 / 4 失败，恰为已登记缺陷 `API-MOD-VECTOR-STATIC-N1`、`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` |
| 场景目录 | `uncoveredScenarios=0`，848 条目 |
| `run_tests.py --gate pr` | `failures=[]`、`knownFailures=[]`、`unregisteredFailure=0`，七项目退出码 0 |

提交：`f0d55b38`、`4e08a470`、`9113bb09`、`9e8b8129`、`b6081cc2`、`63a68091`、`0d21f4cc`、`4e2fabd3`、`7343fa60`（共 9 个，batch24.md §3）。

### 8.60 第二十五批：宿主集合绑定、Vector 原生静态与 IL 乘法溢出（2026-12-13）

**Csv / TemplateEngine 集合实参（Todo 637/642）**

`/tmp` 探针写入二维行、字典行与模板变量后回读，`-f`/`-il`/`-vm` 输出逐行一致；空集合与非法形态见 `HostCollectionArgumentRegressionTests` 4 例与库级 `CsvTests`/`TemplateEngineTests`。修复：新增 `libs/Old8LangLib/HostCollectionConverter`，模块入口按语言值显式转换，非法形态抛带参数名的 `ArgumentException`，由绑定层包装为语言错误。

**Vector 原生类静态成员（Todo 617）与 VectorN 构造**

探针形态（`Vector.Vector2.Zero`、`VectorN.Zero(3)`、`VectorN.Unit(3, 1)`、别名 `V.Vector2.Zero`、选择性导入 `Vector2.Zero`）三模式逐行一致；`VectorN(3.0, 4.0, 0.0)` → `(3, 4, 0)`，`Normalize` 后 `(0.6, 0.8, 0)`；零向量 `Normalize` 三模式均输出 `norm-caught`。回归：`VectorNativeStaticCrossModeTests` 6 例，`ApiVectorModuleConformanceTests` 12 例（API-MOD-207 探针改为三模式执行）。`API-MOD-VECTOR-STATIC-N1` 的 `KnownDefectLink` 与 `known-defects.json` 的 IL/VM 两条登记已删除，严格档已知缺陷 4 → 3。

**IL 整数乘法溢出（Todo 208）**

`65536 * 65536` → `4294967296`，`2147483647 * 3` → `6442450941`，边界 `46340²` 保持 `int`、`46341²` 提升，benchmark 形态 → `62252062252499000`；超出 64 位的 `9223372036854775807 * 2` 三模式本就一致。修复：`NumericBinaryOpHelper` 溢出乘积走 `IlDynamicArithmetic.Multiply`，`TypeInferenceVisitor` 对 `int × int` 的 `Star` 返回 `object`；回归 `IntegerMultiplicationOverflowCrossModeTests` 5 例。

移植时排除了 agent 引入的 `LocalManager.LoopDepth` 一次性迁移守卫：它让嵌套循环里 `row <- []` 这类每轮重置被跳过，`NestedGenericTypes_CompilesAndExecutesCorrectly` 的 `matrix[0].Length()` 由 3 变成 6。去掉后循环入口的 `PrecomputeLoopBodySlots` 仍只搬运一次，Backends 恢复全绿。

门禁复跑又暴露一处提升类型引发的无效 IL：运算符重载 `NumB(this.v * o.v)` 把 `object` 乘积直接传给 `init(v:int)`，报 `Common Language Runtime detected an invalid program`。构造函数实参改为统一走 `IlTypeCoercion`（object→int 拆箱、值类型→object 装箱），补 `PromotedProductArgument_IsConvertedToTypedParameterAcrossAllModes`。IL 减法溢出仍按文档化 32 位回绕（`VMBatch20NumericBoundaryTests` 保留该差异断言，见 Todo 1291）。

**门禁**

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 |
| Backends 全量 | 2086 通过 / 2 跳过（2088），0 失败 |
| Conformance | 996/996 通过 |
| Conformance 严格档（`O8_CONFORMANCE_STRICT=1`） | 993 通过 / 3 失败，恰为剩余已登记缺陷 `API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` |
| 场景目录 | `uncoveredScenarios=0`，848 条目 |
| `run_tests.py --gate pr` | `failures=[]`、`knownDefectRecovered=[]`，七项目退出码 0 |

提交：`1cd0996d`、`69cfcf4d`、`778d0c81`、`d9c4abc8`、`3f2f228a`、`c81c99c4`，文档提交见 batch25.md §3。

### 8.61 第二十六批：VM 泛型变量实参、Math.VectorAdd 集合实参与泛型类裸类名静态调用（2026-12-13）

**VM 泛型函数变量实参（Todo 1595）**

探针 `/tmp/probe_vmgen.old8`（`identity(intVal)`、`identity(strVal)`、`identity<int>(intVal)`、`pair(intVal, strVal)`）三模式逐行一致：`42 / hey / 42 / 42|hey`。列表实参 `identity(listVal)` 的 `-il`/`-vm` 输出 `[1, 2, 3]`，`-f` 仍报无法推断（解释器局限，已登记 Todo）。修复：VM `TryInferTypeArgumentNames` 对取不到静态类型的类型参数使用动态占位 `any`，生成 `f$any` 特化并跳过约束校验。回归 `VMGenericImplicitVariableArgumentTests` 5 例。提交 `fab145b4`。

**Math.VectorAdd 语言二维列表（Todo 631）**

`Math.VectorAdd([[1.0, 2.0], [3.0, 4.0]])` → `[4, 6]`；行不等长、单元格非数值、非列表三类实参分别在语言 `try/catch` 中计 1/2/3；`-f`/`-il`/`-vm` 一致。修复：`VectorAdd` 改为 `params object[]`，单个二维列表按行拆成向量；`ArgumentException`/`InvalidCastException` 在原生方法调用层包装为语言 `ArgumentError`。回归 `MathLibVectorAddTests` 8 例、`MathVectorAddListArgumentTests` 2 例（跨三模式）。提交 `4d5bae5e`。

**泛型类裸类名静态调用（Todo 1905）**

探针 `/tmp/b26_genericstatic.old8`：两次 `Counter.bump()` → `1 2`，`Counter.count` → `2`，`Counter<int>.count`/`bump()` → `2 3`，裸类名写 `10` 后显式特化读到 `10 11`；三模式逐行 `1 2 2 2 3 3 10 11 11`。裁决按类型参数全取 `object` 的默认特化解析，与显式特化共享静态存储。修复：IL `DotOperatorILHelper` 新增 `TryResolveDefaultGenericSpecialization` 与 `TryEmitUserStaticMethodCall`，约束不接受 object 时报可读 `CompilerException`；VM 无代码改动，原失败来自测试把声明写成非关键字的 `static function`。回归 `GenericStaticMemberCrossModeTests` 3 例、`GenericClassRetainedTests` 6 例。提交 `5d9b94e5`。

**门禁**

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 |
| Parser | 962/962 |
| Backends 全量 | 2096 通过 / 2 跳过（2098），0 失败 |
| Conformance | 996/996 通过 |
| Conformance 严格档（`O8_CONFORMANCE_STRICT=1`） | 993 通过 / 3 失败，仍为 `API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` |
| 场景目录 | `uncoveredScenarios=0`，848 条目 |
| `run_tests.py --gate pr` | Parser 962、Conformance 996、Runtime 209、Backends 2096（2 跳过）、Libraries 124、LanguageServer 556、Integration 148；`failures=[]`、`knownDefectRecovered=[]` |

提交：`fab145b4`、`4d5bae5e`、`5d9b94e5`，文档见 batch26.md §3。

### 8.62 第二十七批：嵌套具名函数捕获、Vector 实参契约与两处回归补齐（2026-12-13）

**IL 类方法内嵌套具名函数捕获方法局部（Todo 147）**

探针 `/tmp/b27_t147b.old8`（实例方法形态）三模式均 `5`；修复为方法 `LocalManager` 补 `OwnBody`，闭包预扫描可见同块后续赋值。回归 `ClassMethodNestedNamedFunctionLocalCaptureTests` 7 例。`C.run()` 静态调用形态的 -vm `METHOD_NOT_FOUND` 属既有差异。提交 `c21eeada`。

**泛型类体内静态访问（Todo 402）与自递归嵌套函数（Todo 153）**

`/tmp/b27_t402.old8` 三模式 `1 2`，`/tmp/b27_t147_153.old8` 三模式 `7`，两者缺陷分别由 `80560cbe` 与批次 20 修复，本批补回归与台账。`GenericStaticMemberCrossModeTests` 标串行集合，IL 编译提示按出现位置剥离，修复并行 Console 捕获下的偶发断言失败。提交 `c21eeada`。

**Vector 实参契约（Todo 845/850）**

`/tmp/b27_t845.old8` 三模式 `caught=4`；`/tmp/b27_t850.old8` 三模式 `caught=8` 且全部 `ARGUMENT_ERROR`。修复：原生实例方法路径把 `ArgumentException` 包装为 `ArgumentError`。回归 `VectorNativeStaticCrossModeTests` 新增 1 例、`VectorInvalidArgumentContractCrossModeTests` 10 例、`VectorInvalidArgumentTests` 7 例。提交 `0600896d`。

**门禁**

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 |
| Parser | 962/962 |
| Conformance | 996/996 通过 |
| Conformance 严格档（`O8_CONFORMANCE_STRICT=1`） | 993 通过 / 3 失败，仍为 `API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` |
| 场景目录 | `uncoveredScenarios=0`，848 条目 |
| `run_tests.py --gate pr` | Parser 962、Conformance 996、Runtime 209、Backends 2115（2 跳过）、Libraries 131、LanguageServer 556、Integration 148；`failures=[]`、`knownDefectRecovered=[]` |

提交：`c21eeada`、`0600896d`，文档与场景目录见 batch27.md §3。

### 8.63 第二十八批：继承字段槽共享、类方法裸调用、IL 泛型嵌套函数桥接与 Spawn 契约（2026-12-13）

**继承字段槽共享与 VM 类方法裸调用（Todo 1581）**

`/tmp/b28/field.old8`（三级继承均重声明 `x`，父类方法读字段）`-f`/`-il`/`-vm` 均 `3`（修复前 IL 为 `1`）；`/tmp/b28/super.old8` 的解释器/VM 均 `43`、`33`。修复：IL 子类重声明可访问同类型字段时复用父类 `FieldInfo`；VM 类方法体内裸调用发 `LoadThis + CallMethod`。`/tmp/b28/s1.old8` 显示 IL 裸实例方法调用仍 `NAME_ERROR`（既有缺口，回退对照确认基线一致，另立 Todo）。回归 `InheritedFieldRedeclarationCrossModeTests` 3 例。

**IL 类方法体内泛型嵌套具名函数（Todo 159）**

`/tmp/b28_genericnested.old8`、`_explicit.old8`、`_multi.old8` 三模式一致（`5`/`7`/`hi:11`）。修复：特化 `DynamicMethod` 在类环境内经编译期登记的同签名委托 `Callvirt Invoke`（显式 `f<T>` 走 `RuntimeConstantRegistry`）。期间合入的 IL 隐式 `this` 合成曾致 invalid program，已剥离。回归 `NestedGenericNamedFunctionInClassMethodTests` 6 例。

**VM 导入类默认字段（Todo 1548）**

模块探针（`base_mod`/`derived_mod`，`d as Box`）三模式 `Bob/5/1`；字典覆盖形态 `Bob/9/1`。修复：类层级逐层按所属 `BytecodeFile` 常量池取字段默认值。回归 `ImportedClassDefaultsCrossModeTests` 2 例。

**Spawn/Assert 实参契约（Todo 773）**

`/tmp/b28/spawn.old8` 三模式 `spawn:TYPE_ERROR`；`/tmp/b28/assert.old8` 三模式 `assert:ASSERTION_ERROR`；`/tmp/b28/both.old8` 三模式 `caught=2`；合法 `Spawn(f, 21)` 得 `42`。修复：IL 用 `IlValueBridge.EmitLoadWrapped` 加载目标，VM 增加 `ValidateRuntimeTarget`。回归 `SpawnAndAssertArgumentContractCrossModeTests` 4 例。

**定向回归**

`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~InheritedFieldRedeclarationCrossModeTests|FullyQualifiedName~NestedGenericNamedFunctionInClassMethodTests|FullyQualifiedName~ImportedClassDefaultsCrossModeTests|FullyQualifiedName~SpawnAndAssertArgumentContractCrossModeTests"`：15/15 通过；全量 Backends：2127 通过 / 2 跳过 / 0 失败。

**门禁**

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误（2 警告） |
| Parser | 962/962 |
| Conformance（默认档） | 996/996 |
| Conformance 严格档（`O8_CONFORMANCE_STRICT=1`） | 993 通过 / 3 失败，与基线相同：`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1`（均为 Task 已知缺陷台账项；首跑曾出现 5 失败，复跑回归 3，另两条为已知缺陷用例的严格档时序抖动，已记 `changes/Todo.md`） |
| 场景目录 | `uncoveredScenarios=0`，848 条目 |
| `run_tests.py --gate pr` | Parser 962、Conformance 996、Runtime 209、Backends 2132（2130 通过 / 2 跳过）、Libraries 131、LanguageServer 556、Integration 148；`failures=[]`、`knownDefectRecovered=[]` |

首跑门禁有 3 个并行 Console 捕获竞态偶发失败（`MathVectorAddListArgumentTests.VectorAdd_InvalidArguments_AreCaughtByLanguageAcrossModes`、`AsyncAwaitTryBlockTests.AwaitInsideNestedTryBlocks_CompilesAndExecutesCorrectly`、`ErrorSurfaceCrossModeBatchTests.CollectionLengthAlias_CallableAcrossModes`），单类复跑均通过；前两类中的两个 Console 采集类已并入 `[Collection("Sequential")]`，复跑门禁全绿。异步时序类（`AsyncAwaitTryBlockTests`，不采集 Console）复跑通过，继续观察。

提交：见 batch28.md §3。

### 8.64 第二十九批：装饰器错误码、泛型推断/特化、接口运行时检查与转换/导入文案契约（2026-12-13）

**装饰器错误语义（Todo 1626）**

三模式探针：非函数装饰器结果统一 `TYPE_ERROR`；包装函数签名不匹配统一 `ARGUMENT_ERROR`；装饰 void 函数输出 `6`；合法装饰器输出 `10`。修复点：解释器 `FuncLangValue.Execution`、运行期 `FuncInitRuntimeExtensions`、`AsyncFuncInitRuntimeExtensions` 的装饰器结果校验统一改抛 `TypeError`。回归 `DecoratorErrorSemanticsCrossModeTests` 7 例。

**解释器泛型推断（Todo 1643）**

`identity([1,2,3])`、`identity(intVal + 2)` 等容器/表达式实参三模式一致；无法推断的实参形态三模式均报「无法推断泛型函数 'identity'」。修复：`GenericTypeInference.GetTypeInfoFromValue` 增加数组/列表/字典字面量与一元/二元运算的静态类型推断，推断阶段不执行表达式。回归 `GenericInferenceArgumentShapesRetainedTests` 3 例。

**泛型体内类型参数局部注解（Todo 1648）**

显式/隐式类型参数、列表局部、可空注解三模式一致，`struct` 约束违反三模式 `TYPE_ERROR`。修复：解释器 `VariateManager.ResolveGenericAnnotation`、IL `GenericTypeResolver.ResolveAnnotation`、VM `BytecodeVisitor.Generics` 按特化映射替换注解。回归 `GenericBodyLocalAnnotationSpecializationTests` 5 例。

**IL 布尔 `.ToInt()` 与断言消息（Todo 1606/1601）**

`(s=="hi").ToInt()`、`true.ToInt()`、`false.ToInt()`、`2.9.ToInt()` 三模式 `1/0/1/0/3`；`Assert.Equal("x","y")` 三模式消息均为 `断言失败: 期望值 '"x"' 但实际为 '"y"'`。修复：`ValueTypeToIntMethod` 走 `IlValueBridge.EmitLoadWrapped` + helper 返回原生 `int`；`AssertHelper` 与 VM `DisplayAssertValue` 统一 `VMValueFormatter.FormatValueForDisplay`。回归 `ValueConversionAndAssertMessageContractTests` 2 例。

**接口 `is`/`as`（Todo 1621 部分）**

`m is Runnable` 三模式 true/false；`as` 成功 `7`、失败 `null`。修复：新增 `IlInterfaceRegistry`（类名 + implements + mixin，沿基类链匹配），`TypeCheckILHelper` 对接口目标查表；解释器 `ClassMetadata.IsAssignableTo` 沿父类模板链；IL `as` 失败返回 null；VM `as` 对已知类型名失败返回 null。回归 `InterfaceRuntimeCheckRetainedTests` 5 例。接口类型参数与模块导出接口的 IL 运行时检查留待后续。

**选择性导入提升顺序与别名（Todo 1566 部分）**

`/tmp/b29/mod/m1.old8` 三模式 `from B`；`m2.old8` 三模式 `from A` / `from B`。修复：IL 模块内联期间允许覆盖已登记符号；`LocalManager.FileModuleExports` 记录每次内联的导出差异，缓存命中与别名导入按模块自身导出绑定。回归 `SelectiveImportOrderCrossModeTests` 1 例。模块函数引用模块级变量（m3）与命名空间别名成员访问（m4）仍留 Todo。

**定向回归**

`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~InterfaceRuntimeCheckRetainedTests|FullyQualifiedName~ValueConversionAndAssertMessageContractTests|FullyQualifiedName~SelectiveImportOrderCrossModeTests"`：8/8 通过。

**全量回归**

Backends 全量：2153 通过 / 2 跳过 / 0 失败。

**场景目录**

`python3 tests/Tools/update_scenario_catalog.py`：848 条目、618 可执行用例、`uncoveredScenarios=0`，run id `20261213T000247Z-dc6f535d`。

**门禁**

| 步骤 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误（2 警告） |
| `run_tests.py --gate pr` | 七项目全绿：Parser 962、Conformance 996、Runtime 209、Backends 2153 通过/2 跳过、Libraries 131、LanguageServer 556、Integration 148；`failures=[]`、`knownDefectRecovered=[]` |
| `O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance` | 993 通过 / 3 失败，均为已登记 KnownDefect（API-STC-TASK002-N1、API-STC-TASK004-N1、API-STC-THREAD001-N1） |

### 8.65 第三十批：类方法体内裸实例方法调用三模式收口（2026-12-13）

**探针（`/tmp/b30/`）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `s1.old8` | 方法体内裸调用 `value() + 1` | 2 | 2 | 2 |
| `s2.old8` | 同名顶层函数与实例方法冲突 | 2 | 2 | 2 |
| `s3.old8` | 显式 `this.value() + 1` | 2 | 2 | 2 |
| `s4.old8` | 裸 `return value()` | 1 | 1 | 1 |
| `s5.old8` | 局部 lambda `value <- () -> 50` 遮蔽方法 | 51 | 51 | 51 |

修复前：`s1` 的 IL 报 `NAME_ERROR 名称 'value' 未定义`；`s2` 解释器输出 101（同名顶层函数抢先）。修复：IL `VisitInstance` 在方法解析落空时用 `TryResolveBuildingMethod` 兜底并按 `this.method()` 发射，void 调用点补压 `VoidLangValue`，`TypeInferenceVisitor.VisitInstance` 同步返回类型；解释器前置隐式 this 分派并用「匿名 lambda / 捕获闭包」识别局部绑定，命中方法直接在调用方作用域执行；VM 的类链实例方法判定纳入类声明的 mixin（含父 mixin）。解析顺序统一为 局部绑定 → 本类/父类（含 mixin）实例方法 → 同名顶层函数。

**门禁回归探针（`/tmp/b30m/`）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `m1.old8` | mixin 方法被裸调用并改 mixin 字段 | 2/2/2 | 2/2/2 | 2/2/2 |
| `m2.old8` | 裸调用改本类字段 | 2/2 | 2/2 | 2/2 |
| `m3.old8` | 显式 `this.inc()` 改本类字段 | 1/1（遗留） | 2/2 | 2/2 |

首轮 PR 门禁暴露 `MixinRetainedTests.Mixin_PropertyAccess_AccessMixinProperties`（期望 `Doc v2` 得 `Doc v1`）、`m1`/`m2` IL `invalid program`、`m1` VM `NAME_ERROR`；上述三处修复后逐列一致。`m3` 的解释器差异（显式 `this.` 调用的调用方字段旧值回写）为本批之前既有缺陷，已记入 `changes/Todo.md`「批次 30 探针顺带发现」。

**回归**

`ImplicitThisMethodCallCrossModeTests` 6 例（新增字段回写、mixin 方法两例）；`InheritedFieldRedeclarationCrossModeTests.BareCallInClassMethod_DispatchesLikeExplicitThis_AllModes` 纳入 IL。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~ImplicitThisMethodCallCrossModeTests|FullyQualifiedName~MixinRetainedTests|FullyQualifiedName~InheritedFieldRedeclarationCrossModeTests"`：16/16 通过。

**门禁**

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 / 0 警告 |
| `run_tests.py --profile default --configuration Release --gate pr` | 七项目全绿：Parser 962、Conformance 996、Runtime 209、Backends 2159 通过/2 跳过（共 2161）、Libraries 131、LanguageServer 556、Integration 148；`failures=[]`、`knownFailures=[]` |

**Todo 845 复核**

`VectorNativeStaticCrossModeTests`（直接路径/别名链/选择性导入）7/7 通过，条目已回勾，无代码改动。

### 8.66 第三十一批：类成员 `function` 解析期拒绝与解释器多余实参守卫（2026-12-13）

**范围**

Todo 1975（类成员 `function` 被当成伪静态字段、方法退化为实例方法）与 Todo 863（解释器非 Vector 路径静默忽略多余实参）。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b31/fn_keyword.old8` | `public static function f()` | `-f` 走伪字段分支、方法退化，三模式表现各不相同（IL「变量未声明」、VM `METHOD_NOT_FOUND_ERROR`） |
| `/tmp/b31/keys_extra.old8` | `d.Keys(1)` | `-f` 输出键列表（静默忽略实参） |
| `/tmp/b31/tostring_x.old8` | `i.ToString("X")` | `-f` 输出 `42`（静默忽略实参） |

**修复后探针**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `fn_keyword.old8` | `SYNTAX_ERROR 类成员声明不支持 'function'` | 同左 | 同左 |
| `keys_extra.old8` | `ARGUMENT_ERROR 期望最多 0 个参数` | 编译期「方法 'Keys' 未找到」 | `METHOD_NOT_FOUND_ERROR` |
| `tostring_x.old8` | `ARGUMENT_ERROR 期望最多 0 个参数` | `NULL_REFERENCE_ERROR`（宿主 NRE，另记） | `2A`（CLR 格式化重载，另记） |
| `equals_extra.old8` | `ARGUMENT_ERROR 期望最多 1 个参数` | 静默 `false`（另记） | `Parameter count mismatch.`（另记） |

`fn_keyword` 三模式逐列一致；`keys_extra` 三模式均拒绝。`tostring_x`/`equals_extra` 的 IL/VM 分派差异与解释器守卫正交，登记至 `changes/Todo.md`「批次 31 探针顺带发现」。

**回归**

- Parser：`ParserErrorTests.Parser_ClassMemberWithFunctionKeyword_ThrowsSyntaxError` 3 例；语料 `tests/TestFiles/Parser/Syntax/class_member_function_keyword_error.old8`。
- Backends：`FunctionKeywordMemberRejectedTests` 5 例（4 种修饰符组合三入口拒绝 + 合法 `func` 声明三模式可运行）、`ExtraArgumentRejectionCrossModeTests` 3 例；`GenericStaticMemberCrossModeTests` 的 `public function poke()` 改为 `public func poke()` 后 4 例仍通过。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~FunctionKeywordMemberRejectedTests|FullyQualifiedName~GenericStaticMemberCrossModeTests|FullyQualifiedName~ExtraArgumentRejectionCrossModeTests"`：12/12 通过。

`dotnet test tests/Old8Lang.Tests.Parser -c Release --filter "FullyQualifiedName~ParserErrorTests"`：15/15 通过。

**门禁**

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 0 错误 / 0 警告 |
| `run_tests.py --profile default --configuration Release --gate pr` | 七项目全绿：Parser 965、Conformance 996、Runtime 209、Backends 2167 通过/2 跳过（共 2169）、Libraries 131、LanguageServer 556、Integration 148；`failures=[]`、`knownFailures=[]`、`knownDefectRecovered=[]` |

### 8.67 第三十二批：裸类名静态调用按 object 特化绑定 `T`（2026-12-13）

**范围**

Todo 1982（`Box.put(5)` 形参注解为 `T` 时 `-f`/`-vm` 报类型错误；`T : struct` 且签名不含 `T` 的裸静态调用在 `-f`/`-vm` 静默成功、与 IL 拒绝不一致）。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b32/box_put.old8` | `Box.put(5)`，`put(v:T)` | `-f`/`-vm` 报 `TYPE_ERROR 期望 T，但得到 int`；`-il` 输出 `5` |
| `/tmp/b32/num_bump.old8` | `Num<T> where T : struct` 的裸调用 `Num.bump()` | `-f`/`-vm` 静默输出 `1`；`-il` 编译期拒绝 |
| `/tmp/b32/exp_int.old8` | 显式 `Box<int>.put(7)` | `-f`/`-vm` 同在 `T` 形参校验处失败 |

**修复后探针**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `box_put.old8` | `5` | `5` | `5` |
| `box_put2.old8`（裸 + `Box<int>` + `Box<string>`） | `5 7 x` | `5 7 x` | `5 7 x` |
| `exp_int.old8` / `exp_str.old8` / `exp_inta.old8` | `7` / `x` / `7` | 同左 | 同左 |
| `static_field.old8`（裸与显式交替 `bump()`） | `1 2 2 2` | `1 2 2 2` | `1 2 2 2` |
| `ret_t.old8`（返回注解也是 `T`） | `3 s` | `3 s` | `3 s` |
| `num_bump.old8` | `TYPE_ERROR 泛型类 'Num' 的泛型约束不接受默认 object 特化…请显式写出类型实参…Num<int>` | 同口径（编译期，方法名占位 `方法`、类型名 `Object` 沿用既有文案） | 同口径（运行期） |
| `num_int.old8`（显式 `Num<int>.bump()`） | `1` | `1` | `1` |

**实现**

- 解释器：`TypeTemplate.CallStaticMethod` 在泛型类原名模板执行静态方法前绑定类型映射——显式调用取 `TypeArgumentMapping`，裸类名取「全部类型参数 → object」并逐条 `GenericConstraintValidator` 校验，随后写入临时管理器的 `CurrentFunctionTypeArgumentMapping`，形参校验按 object 接受实参；约束拒绝抛 `TypeError`。
- 虚拟机：新增 `EnsureSpecializedClass`/`ResolveGenericTypeArgumentNames`，显式 `Box<int>.静态方法` 加载特化类元数据；裸类名由 `TryCompileBareGenericStaticCall` 在 Dot 分派前拦截，按 `T → object` 路由到 `Box$object`；静态存储仍与外壳共享；约束拒绝包装为与 IL 同口径的可读 `TypeError`。

**回归**

- `tests/Old8Lang.Tests.Backends/Interpreter/Classes/GenericStaticMemberCrossModeTests.cs` 新增 3 例：`GenericStaticMethodWithTypeParameterParameter_MatchesAcrossModes`、`GenericStaticMethodWithTypeParameterReturn_MatchesAcrossModes`、`BareStaticCall_ConstraintRejectingObject_ThrowsReadableErrorInAllModes`；既有 4 例未改动。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~GenericStaticMemberCrossModeTests"`：7/7 通过。

**门禁**

| 命令 | 结果 |
|---|---|
| `run_tests.py --profile default --configuration Release --gate pr` | 七项目全绿：Parser 965、Conformance 996、Runtime 209、Backends 2170 通过/2 跳过（共 2172）、Libraries 131、LanguageServer 556、Integration 148；合计 5177 通过、2 跳过；`failures=[]`、`knownFailures=[]`、`knownDefectRecovered=[]`、`infrastructureErrors=[]` |
| 构建 | 0 错误；2 条既有 xUnit 分析器警告（`ModulesTypesConformanceTests` xUnit2031、`SemanticTokensHandlerTests` xUnit2002），与本批无关 |

### 8.68 第三十三批：静态方法链式调用与静态 List 字段三模式补齐（2026-12-13）

**范围**

Todo 1542（静态方法体内链式调用同类静态方法、静态方法经静态初始化建立 `list<string>?` 字段；`-il` 抛 `TypeBuilder.GetMethods` 的 `NotSupportedException`，`-f` 报 `NAME_ERROR 名称 'x' 未定义`）。顺带修复批次 31 记录的类体内显式 `A.f()`（IL）缺口。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b33/chain.old8` | `Calculator.square(Calculator.add(3, 2))`，`square` 内调 `Calculator.multiply(x, x)` | `-f` `NAME_ERROR 名称 'x' 未定义`；`-il` `NotSupportedException: The invoked member is not supported before the type is created.`；`-vm` `25` |
| `/tmp/b33/static_list.old8` | `Registry` 静态 `list<string>?` 字段经 `ensureInitialized()` 建立后注册 3 项 | `-f` `3`；`-il` 同一 `NotSupportedException`；`-vm` `3` |
| `/tmp/b31/static_self_explicit.old8` | 类体内显式 `A.f()` | `-il` 同一 `NotSupportedException` |

**修复后探针**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `chain.old8` | `25` | `25` | `25` |
| `static_list.old8` | `3` | `3` | `3` |
| `chain_arg.old8`（静态方法形参作实参） | `15` | `15` | `15` |
| `inst_static.old8`（实例方法内 `Calc.add(this.v, x)`） | `7` | `7` | `7` |
| `static_self_explicit.old8` | `8` | `8` | `8` |
| `isolation.old8`（静态方法体引用调用者局部 `y`） | `5`（既有动态作用域，另立待办） | 编译期拒绝 | `NAME_ERROR`（词法作用域，保持） |

**实现**

- IL：`DotOperatorILHelper.TryEmitUserStaticMethodCall` 在 `ownerType is TypeBuilder` 时直接返回 null，交回 `GenerateRegularInstanceMethodCall` 的 `TypeBuilder` 分支，按 Pass 1 预登记的 `MethodBuilder`（`LocalManager.TryResolveBuildingMethod`）发射静态 `call`，不再在 `CreateType` 前反射枚举方法。
- 解释器：`TypeTemplate.CallStaticMethod` 先在调用者作用域求值位置/命名实参，以 `__o8_static_arg_N` 临时绑定注入隔离管理器（压入独立帧、`finally` 弹出），再执行静态方法体；方法体仍看不到调用者局部变量。

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/StaticMemberChainedCrossModeTests.cs` 4 例：链式静态调用（25）、静态 List 字段（3）、静态方法形参作实参（15）、实例方法内 `this` + 形参实参（7）；`VMStaticMemberRetainedTests` 2 例、`GenericStaticMemberCrossModeTests` 7 例未改动。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~VMStaticMemberRetainedTests|FullyQualifiedName~GenericStaticMemberCrossModeTests|FullyQualifiedName~StaticMemberChainedCrossModeTests"`：13/13 通过。

**门禁**

| 命令 | 结果 |
|---|---|
| `run_tests.py --profile default --configuration Release --gate pr` | 七项目全绿：Parser 965、Conformance 996、Runtime 209、Backends 2174 通过/2 跳过（共 2176）、Libraries 131、LanguageServer 556、Integration 148；合计 5181 通过、2 跳过；`failures=[]`、`knownFailures=[]`、`knownDefectRecovered=[]`、`infrastructureErrors=[]` |
| 构建 | 0 错误；2 条既有 xUnit 分析器警告（同上表），与本批无关 |

**遗留**

- VM 实例方法体内的裸静态方法名（`poke()` 里写 `f()`）仍报 `NAME_ERROR`，并入 Todo 2048（批次 35 处理）。
- 解释器函数/静态方法体可见调用者局部变量（动态作用域），单独立项 Todo 2056。

### 8.69 第三十四批：显式 `this.method()` 字段回退与字段镜像帧（2026-12-13）

**范围**

Todo 2036（解释器中显式 `this.method()` 改本类字段后，调用方方法结束时用旧局部值覆盖字段；`-f` 输出 `after=1/final=1`，`-il`/`-vm` 为 `2/2`）。同时补修本批引入后门禁暴露的构造链回归。

**修复前探针**

| 探针 | 场景 | 修复前 `-f` |
|---|---|---|
| `/tmp/b34/this_field.old8` | `run()` 内 `this.inc()` 改字段后打印局部 `x` 与 `a.x` | `after=1` / `final=1` |
| `/tmp/b34/this_return.old8` | `twice()` 内两次 `this.add(n)` 承接返回值 | `36` / `total=0` |
| `/tmp/b34/this_recursive.old8` | 递归 `this.down(n-1)+1` | `3` |

**修复后探针（三模式一致）**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `this_field.old8` | `2/2` | `2/2` | `2/2` |
| `this_return.old8` | `36` / `6` | `36` / `6` | `36` / `6` |
| `this_recursive.old8` | `3` | `3` | `3` |

**构造链回归与补修**

- 现象：`ConstructorRetainedTests.Constructor_ChainingInitialization_CallsOtherConstructor` 期望 `category2="Electronics"`，实际 `"General"`。
- 原因：直接运行分支下，内层 `init` 的 `this.category <- "General"` 经 `SetField` 的字段镜像 `manager.Set` 按名向上写，命中外层 4 参 `init` 的 `category` 形参。
- 补修：`SetField` 镜像改走 `VariateManager.SetFieldBinding`，只写字段克隆帧（`FieldBindingScopeDepth`）；帧无效时退回 `SetCore`。`SuperProxy` 建好字段帧后补 `MarkFieldBindingScope`。

**实现**

- `AnyLangValue.CallMethod`：接收者正是调用方 `this`、选中方法非静态且实现为普通 `FuncLangValue`（非泛型、非生成器、无捕获作用域）时，直接在调用方作用域运行方法体（与批次 30 的裸调用路径一致）；其他情况仍走嵌套 `ExecuteMethod`。
- `VariateManager.SetFieldBinding`：写字段克隆帧并失效该名字的查找缓存（同名形参可能仍遮蔽字段帧）。

**回归**

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/ExplicitThisMethodCallCrossModeTests.cs` 3 例：字段回写（`after=2/final=2`）、返回值累加（`36/6`）、递归（`3`），三模式逐行一致。

**定向**

- `dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "...ExplicitThisMethodCallCrossModeTests|...ImplicitThisMethodCallCrossModeTests|...InheritedFieldRedeclarationCrossModeTests|...MixinRetainedTests|...ClassMethodArgumentConversionTests|...LegacyItemsAndCrossModeConsistencyTests"`：25/25 通过。
- 补修后 `--filter "...ConstructorRetainedTests|...ExplicitThisMethodCallCrossModeTests|...BareStaticNameCrossModeTests"`：9/9 通过。
- 全量 Debug：除 `CircularReferenceTests.RecursionDepth_WithinLimit_ExecutesSuccessfully` 外无失败；该例在 Debug 下由 `RuntimeHelpers.TryEnsureSufficientExecutionStack` 的栈余量守卫提前触发，Release 单独复跑通过，与本批无关。

**门禁**

`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` -> 退出码 0（Parser 965 / Conformance 996 / Runtime 209 / Backends 2183+2 skipped / Libraries 131 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空）。

**遗留**

- 泛型方法与生成器的显式 `this.method()` 仍走嵌套 `ExecuteMethod`（现有用例未覆盖字段回写）。
- 解释器动态作用域（方法体赋值可写同名全局）仍存在，见 Todo 2056。

### 8.70 第三十五批：VM 类体内裸静态方法名回落（2026-12-13）

**范围**

Todo 2048（实例方法体内裸名字调用同类静态方法：`-f`/`-il` 输出 `8`，`-vm` 报 `NAME_ERROR 名称 'f' 未定义`）。

**修复前探针**

| 探针 | 场景 | 修复前 `-vm` |
|---|---|---|
| `/tmp/b31/static_self.old8` | `poke()` 内裸名 `f() + 1` | `NAME_ERROR 名称 'f' 未定义` |
| `/tmp/b35/named.old8` | 裸名 `add(a: 2, b: 3)`（同类静态方法） | `6` |

**修复后探针**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `static_self.old8` | `8` | `8` | `8` |
| `named.old8` | `6` | NAME_ERROR（遗留见 Todo 2063） | `6` |
| `/tmp/b35/static_static.old8`（静态方法体内裸名 `f()`） | NAME_ERROR（遗留见 Todo 2058） | `8` | `8` |

**实现**

`VirtualMachine.Helpers.CallDispatch.ExecuteCallInstruction` 在两处 `NameError`（位置实参、命名实参）之前调用 `TryInvokeEnclosingClassStaticMethod`：从帧函数名 `类名.方法名` 取类名前缀，`TryResolveClassByName` 命中后按名查 `StaticMethods`；命名实参先 `ArrangeArgumentsWithNamed`，再与显式 `ClassName.method(...)` 同一路径 `ValidateParameterTypes` + `CallFunction`。调用点必在类体内，private 静态方法可见。

**回归**

新增 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/BareStaticNameCrossModeTests.cs` 3 例：实例方法内裸名 public 静态方法（8）、private 静态方法（42）、带位置实参（6），三模式逐行一致。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "...BareStaticNameCrossModeTests|...StaticMemberChainedCrossModeTests|...VMStaticMemberRetainedTests|...GenericStaticMemberCrossModeTests"`：16/16 通过。

**门禁**

`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` -> 退出码 0（Parser 965 / Conformance 996 / Runtime 209 / Backends 2183+2 skipped / Libraries 131 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空）。

**遗留**

- 静态方法体内的裸静态方法名（解释器）报 `NAME_ERROR`，已登记 Todo 2058。
- IL 类体内裸静态方法名的命名实参调用报 `NAME_ERROR`，已登记 Todo 2063。

### 8.71 第三十六批：静态方法体裸静态名（解释器）与 IL 命名实参回落（2026-12-13）

**范围**

Todo 2058（静态方法体内裸静态方法名：`-f` NAME_ERROR，`-il`/`-vm` 输出 `8`）与 Todo 2063（IL 类体内裸静态方法名的命名实参调用：`-il` NAME_ERROR，`-f`/`-vm` 输出 `6`）。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b35/static_static.old8` | 静态方法体内裸名 `f() + 1` | `-f` `NAME_ERROR 名称 'f' 未定义` |
| `/tmp/b36/named.old8` | 实例方法体内裸名 `add(a: 2, b: 3) + 1` | `-il` `NAME_ERROR 名称 'add' 未定义` |

**修复后探针（三模式一致）**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `static_static.old8` | `8` | `8` | `8` |
| `named.old8` | `6` | `6` | `6` |
| `direct.old8`（`return add(a: 2, b: 3)`） | `5` | `5` | `5` |
| `inst_named.old8`（实例方法命名实参） | `7` | `7` | NAME_ERROR（独立缺口，已记入 Todo） |
| `sep_named_print.old8`（`PrintLine(add(a: 2, b: 3))`） | `5`、`9` | `5`、`9` | `5`、`9` |

**IL 无效程序根因**

补发射分支后 `Calc.compute()` 先报 `invalid program`（常量探针亦然），排除了调用发射本身。对照位置实参与显式 `this.add(a: 2, b: 3)` 均正常，差异锁定在类型推断：`TypeInferenceVisitor.VisitInstance` 对命名实参在类环境直接回落 `object`，发射端却产出 `int`；`return`/实参位置按推断结果生成 `unbox`，运行期崩溃。补同一解析后发射与推断一致。

**实现**

- 解释器：`TypeTemplate.CallStaticMethod` 先 `AddChildren()` 压独立帧，再 `SetLocal` 注入同类静态方法（函数值）、静态变量与实参临时绑定，`finally` 统一 `RemoveChildren()`。
- IL 发射：`CompilerVisitor.VisitInstance` 命名实参分支在全局函数回落之后、解释器桥接之前，按 `InClassEnv` 的 `TypeBuilder` 解析同类方法并复用 `this.method(命名实参)` 的发射。
- IL 推断：`TypeInferenceVisitor.VisitInstance` 在命名实参回落 `object` 之前，用同一 `TryResolveBuildingMethod` 解析返回类型。

**全量门禁暴露的回归与修复**

独立子帧注入改变了提取语义：`StaticMemberChainedCrossModeTests.StaticListField_InitializedByStaticMethod_MatchesAcrossModes` 在 `-f` 下由 `3` 退化为 `0`。外层静态调用进入时把 `initialized=false` 快照注入自己的子帧；方法体内的嵌套静态调用已通过 `SetStaticMember` 把 `_staticVariableValues` 更新为 `true`；外层提取时读到仍是快照的局部绑定，与存储值 `ReferenceEquals` 不等，回写覆盖了新值。修复：注入时记录 `injectedStaticValues`，提取循环先判断局部绑定是否仍与注入快照同一对象，是则说明方法体未改动该绑定（改动已由 `SetStaticMember` 落盘），跳过回写。探针 `/tmp/b36/registry.old8` 修复前 `0`、修复后 `3`。

**回归**

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/StaticBareNameNamedArgsCrossModeTests.cs` 3 例：命名实参裸静态名（`6`）、静态方法体内裸名（`8`）、静态方法体内裸名带位置实参（`7`）。
静态字段回归补修后定向复跑（上述 3 个测试类 + `StaticMemberChainedCrossModeTests|VMStaticMemberRetainedTests|GenericStaticMemberCrossModeTests`）：22/22 通过。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~StaticBareNameNamedArgsCrossModeTests|FullyQualifiedName~BareStaticNameCrossModeTests|FullyQualifiedName~ExplicitThisMethodCallCrossModeTests"`：9/9 通过。

**门禁**

`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` -> 退出码 0（Parser 965 / Conformance 996 / Runtime 209 / Backends 2183+2 skipped / Libraries 131 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空）。首次全量曾暴露 `StaticListField_InitializedByStaticMethod_MatchesAcrossModes` 回归，补修后重跑如上。

**遗留**

- 类方法命名实参的默认值补全在 `TryEmitBuildingClassMethodCall` 中未实现（缺参时编译期 `ArgumentError`），`this.method(a: ...)` 与本次裸名形态一致；现有用例未覆盖，未在本批扩展。

### 8.72 第三十七批：内置实例方法元数、VM 裸名命名实参、IL 装饰器实参与循环作用域复核（2026-12-13）

**范围**

Todo 2044（内置实例方法多余实参：`-il` 宿主 NRE/静默 `false`、`-vm` 输出 `2A`/裸 `Parameter count mismatch.`）、Todo 1684（IL 装饰函数作实参与 async 装饰器共存 NAME_ERROR）、Todo 2079（VM 实例方法体内裸名实例方法命名实参 NAME_ERROR）、Todo 1678（函数内循环变量覆写同名顶层变量，复核）。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b31/tostring_x.old8` | `i.ToString("X")` | `-il` NULL_REFERENCE_ERROR；`-vm` 输出 `2A` |
| `/tmp/b31/equals_extra.old8` | `i.Equals(42, 1)` | `-il` 静默 `false`；`-vm` 裸 `Parameter count mismatch.` |
| 装饰器实参（回归内联） | async 装饰器在前、`@syncDec` 装饰函数作实参 | `-il` NAME_ERROR |
| `/tmp/b36/inst_named.old8` | 实例方法体内 `mul(a: 2, b: 3)` | `-vm` NAME_ERROR |
| `/tmp/b37/loop_scope.old8`、`loop_scope3.old8` | 循环变量与同名顶层 `i` | 三模式已一致（不复现） |

**修复后探针（三模式一致）**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `tostring_x.old8` | ARGUMENT_ERROR（最多 0 个，实际 1 个） | 编译期同码 | 运行期同码 |
| `equals_extra.old8` | ARGUMENT_ERROR（最多 1 个，实际 2 个） | 编译期同码 | 运行期同码 |
| `legal2.old8`（合法调用） | `42/hello/HELLO WORLD/4/11` | 同左 | 同左 |
| 装饰器实参 | `Assert.Equal(11, apply(base, 5))` 通过 | 同左 | 同左 |
| `inst_named.old8` | `7` | `7` | `7` |
| `loop_scope.old8`、`loop_scope3.old8` | `0 1 2 100` | 同左 | 同左 |

**元数契约裁决**

内置实例方法按语言侧声明的形参表绑定，不因 CLR 存在同名重载而放宽；多余实参三模式均为可捕获 `ARGUMENT_ERROR`（IL 编译期、解释器/VM 运行期），消息统一为「方法 'X' 期望最多 N 个参数，实际提供了 M 个」。`ToString` 不开放 CLR 格式化重载。`params` 视为无限元数。

**实现**

- IL：`DotOperatorILHelper` 在静态/实例路径与反射回落前按 `InstanceMethodRegistry.TryGetDeclaredMaxArgumentCount`（新增 public）及同名 CLR 重载最大形参数校验；静态路径的接收者守卫只放行用户类与裸泛型类名。
- VM：`VirtualMachine.Helpers.ReflectionAndTasks` 在原生实例方法分派与 CLR 重载回落处同口径校验，`TargetParameterCountException` 兜底桥接为 `ArgumentError`。
- Runtime：`FuncLangValue.Run` 保存并还原调用方 `IsFunc`（正常与异常路径），装饰器求值不再污染其后顶层函数声明的作用域。
- VM 字节码：`BytecodeVisitor.Values` 隐式 this 分支支持命名实参，`CallMethod` 携带命名参数名数组。

**全量门禁暴露的回归与修复**

首次全量门禁在 `GenericStaticMemberCrossModeTests` 失败 2 例（裸泛型类名 `Box.put(5)` / `Box.id("s")` 在 `-il` 报 `变量 'Box' 未声明`）：元数守卫的 `IsUserClassReceiver(leftType)` 把静态类型为 `object` 的裸泛型类名挡回实例路径。修复为额外放行 `LangId` 且命中 `LocalManager.GenericClasses` 的接收者；内置值类型的同名方法仍被挡住。

**回归**

- 新增 `BuiltinInstanceMethodArityCrossModeTests` 3 例（`ToString`/`Equals` 多余实参三模式拒绝、合法调用一致），替换原先仅断言解释器的 `IntToString_ExtraArgument_InterpreterRejects`。
- 新增 `BareInstanceNamedArgsCrossModeTests` 7 例、`DecoratedFunctionAsArgumentCrossModeTests` 2 例。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --no-build --filter "FullyQualifiedName~BuiltinInstanceMethodArityCrossModeTests|FullyQualifiedName~BareInstanceNamedArgsCrossModeTests|FullyQualifiedName~DecoratedFunctionAsArgumentCrossModeTests|FullyQualifiedName~ExtraArgumentRejectionCrossModeTests|FullyQualifiedName~BareStaticNameCrossModeTests|FullyQualifiedName~StaticBareNameNamedArgsCrossModeTests|FullyQualifiedName~ExplicitThisMethodCallCrossModeTests|FullyQualifiedName~GenericStaticMemberCrossModeTests"`：30/30 通过。

**门禁**

`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` -> 退出码 0（Parser 965 / Conformance 996 / Runtime 209 / Backends 2194+2 skipped / Libraries 131 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空）。首次全量曾暴露 `GenericStaticMemberCrossModeTests` 2 例回归（裸泛型类名被接收者守卫挡住），补修后重跑如上。

**遗留**

- 类方法命名实参的默认值补全在 `TryEmitBuildingClassMethodCall` 中未实现（缺参时编译期 `ArgumentError`），`this.method(a: ...)` 与裸名形态一致；现有用例未覆盖，未在本批扩展。

### 8.73 第三十八批：VM Char 比较与类字段非常量默认值（2026-12-13）

**范围**

Todo「函数调用/返回边界三模式差异」的两个子项：VM 字符比较（`< > <= >=` 报 `INVALID_OPERATION_ERROR`）、类字段初始化读取顶层变量/表达式被 VM 拒绝。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b38/char_cmp2.old8` | `'x'`/`'y'` 六个比较运算符 | `-vm` `INVALID_OPERATION_ERROR` |
| `/tmp/b38/field_default.old8`、`field_arith.old8` | 字段默认值 `<- g` / `<- g * 2 + 1` | `-vm` 拒绝创建实例 |

**修复后探针（三模式一致）**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `char_cmp2.old8` | `true false true false false true` | 同左 | 同左 |
| `char_range2.old8`（`'a' < 'b'`、`'b' <= 'a'`） | `true false` | 同左 | 同左 |
| `field_default.old8` | `5` | `5` | `5` |
| `field_arith.old8` | `11` | `11` | `11` |
| `field_rebind.old8`（`g<-5; c1; g<-7; c2`） | `5` `7` | `5` `7` | `5` `7` |

**实现**

- VM 比较：`VirtualMachine.Helpers.Comparison.cs` 的 `Greater`/`Less`/`GreaterEqual`/`LessEqual` 增加 `Char` 与 `Char` 分支，按 `AsChar` 比较；`Equals` 原有 Char 快路径不变。
- VM 字段默认值：`BytecodeCompiler.DeclareClass` 先做常量求值，仅在 `NotSupportedException` 时把默认值编译为零参合成函数 `<field_default:类.字段>`（`CompileDeferredFieldInitializer`，编译期间临时清空 `_currentClass`）；`ClassInstanceLayout.DeferredFieldDefaultsPlan` 以 `internal object?` 保存合成函数名（不序列化）；`AllocateObjectInstanceFromLayout`/`CreateObjectInstance` 首次实例化时按「类层级 + 所属字节码文件/常量池」逐层解析并求值（派生子类优先），异常时回退栈快照。常量默认值仍走常量池，不生成合成函数。

**回归**

- 新增 `CharComparisonCrossModeTests`：6 个比较运算符、`char()` 与字面量混用、`CompareTo`，三模式逐行比对。
- 新增 `ClassFieldDefaultExpressionCrossModeTests` 4 例：顶层变量默认值、表达式默认值、多实例各取当前值、常量默认值不产生合成函数。
- 定向 26/26 通过（含批次 28 `ImportedClassDefaultsCrossModeTests`）。

**残留**

`for c in "abc"` 的循环元素在 `-il` 仍为单字符 `String`（`-f`/`-vm` 为 `Char`），`c >= 'b'` 在 IL 恒真；根因在 `EmitForInElementConversion`/`ForInElementConverter`，转批次 39 修复。

**门禁**

`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` -> 退出码 0（Parser 965 / Conformance 996 / Runtime 209 / Backends 2199+2 skipped / Libraries 131 / LanguageServer 556 / Integration 148；knownFailures 与 failures 均为空；runId `20261213T023139Z-32862cbf`）。

### 8.74 第三十九批：IL 字符串迭代 Char、IL 重赋 null、VM tuple 返回注解与守卫栈截断（2026-12-13）

**范围**

Todo 1666 的两个子项（IL 字符串 for-in 元素类型、VM tuple 返回注解）、Todo「IL：无注解动态变量经闭包写回 null…」剩余项（纯重赋 null）、Todo「VM：注解写回守卫异常被同函数捕获后，内联调用仍残留操作数栈值」。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/b38/char_iter.old8` | `for c in "abc"` 的 `TypeOf`/`c >= 'b'`/`c == 'a'` | `-il` `String,true,false`（其余模式 `Char,false,true`） |
| `/tmp/b38/char_range2.old8` | 字符串迭代中 `c >= 'b'` 计数 | `-il` `3`（其余 `2`） |
| `/tmp/b38/il_null.old8` | `y <- 5; y <- getNull(); y == null` | `-il` `false` |
| `/tmp/b38/tuple_ret2.old8` | `-> tuple<int,int>` 返回 `(1,2)` | `-vm` `TYPE_ERROR` |
| `/tmp/o8probe/probe4.old8` | try 内返回错误类型、catch 返回，内联作 `Assert.Equal` 实参 | `-vm` `ASSERTION_ERROR`（实参错位） |

**修复后探针（三模式一致）**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `char_iter.old8` | `Char,false,true` ×3 | 同左 | 同左 |
| `char_range2.old8` | `true false 2` | 同左 | 同左 |
| `il_null.old8` | `true` | `true` | `true` |
| `tuple_ret2.old8` | `3` | `3` | `3` |
| `probe4.old8` | 通过 | 通过 | 通过 |

**实现**

- IL 字符串迭代：删除 `ForInElementConverter.ConvertDynamicElement`（早期 Char 实例方法缺失时的 char→string 适配）与 `EmitForInElementConversion` 中的 string/object 分支；`ComparisonOpHelper.IsObjectVsNumericComparison` 纳入 char；`DotOperatorILHelper.InvokeDynamicObjectMethod` 把装箱 char 经 `IlValueBridge.Wrap` 转 `CharLangValue` 分派；`TypeInferenceVisitor` 对 object 接收者的实例调用保持返回 `object`，与发射端一致。
- IL 重赋 null：`CompilerVisitor.SetValueToIl` 不再把 `object` 右值收敛到预计算的值类型槽；`CanWidenSlotToObject` 仅对顶层直线代码（非循环/异步/深层块、无非可空值类型注解）拓宽为 `object`，`EmitWidenedObjectSlotStore` 保留 null 并在写槽前执行注解守卫。
- VM tuple 注解：`CheckTypeMatch(string, object?)` 增加 `tuple<...>` 分支，按 `VmTupleShape.TryGetElements` 逐项递归匹配。
- VM 守卫栈：`CallFrame.OperandStackBase` 记录帧入口栈深，异常分发入 catch 前 `TruncateOperandStackToFrameBase` 截断调用方残留；生成器帧基准置 0。

**回归**

- `TupleReturnAnnotationCrossModeTests` 6 例、`NullReassignmentCrossModeTests` 7 例、`StringIterationCharSemanticsCrossModeTests` 4 例、`AnnotatedLocalWriteBack_InlineCallArgument_NoOperandStackResidue`（写回/返回/闭包守卫三形态）。
- 定向（新用例 + 既有 `AnnotatedLocalWriteBack`）20/20 通过。

**门禁**

全量 PR 门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 通过（EXIT=0，runId `20261213T031539Z-76157f8b`，无并发 Agent 负载）：Parser 965、Conformance 996、Runtime 209、Backends 2237/2239（2 跳过）、Libraries 131、LanguageServer 556、Integration 148，全部通过，0 失败。

### 8.75 第四十批：方法重载与嵌套类、GetType 契约、mixin 与模块别名（2026-12-13）

**范围**

Todo「方法重载与嵌套类在 VM/IL 受限」、Todo「IL 对联合类型形参调用 `GetType()` 生成非法 IL」与「值的 `GetType().Name` 三模式返回宿主类型名」、Todo「mixin 静态成员、MRO 与覆盖三模式不一致」、Todo「模块导入后全局变量作用域不一致」。

**修复前探针**

| 探针 | 场景 | 修复前 |
|---|---|---|
| `/tmp/probe-55869c8f/overload.old8` | 同名重载调用 | `-vm` 报「不支持非常量默认参数表达式: MethodOverloadList」 |
| `/tmp/probe-55869c8f/nested.old8` | `Outer.Make()` 返回内嵌 `Inner` | `-il` 编译期 InvalidCast / 变量未声明，`-vm` NameError |
| union 分支 `v.GetType().Name` | `v: int | string | bool` | `-f` `IntLangValue` 等，`-il`/`-vm` `Int32` 等 |
| `/tmp/b40/mixin_static.old8` | mixin 静态字段/方法 | `-vm` 失败，`-il` invalid program |
| `/tmp/b40/mixin_mro.old8` | `mixin C with A, B` | `-il`/`-vm` 报错 |
| `/tmp/b40/mixin_override.old8` | 类覆盖 mixin 方法 | `-vm` 失败 |
| `/tmp/b40probe/mm.old8` | 两个模块别名 `a.f()`/`b.f()`/`a.payload`/`b.payload` | `-il` 全取后者 `20 20 20 20` |

**修复后探针（三模式一致）**

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `overload.old8` | `3 6 int str` | 同左 | 同左 |
| `nested.old8` / `nested_instance.old8` / `nested_two_level.old8` | `7 7` / `5` / `21` | 同左 | 同左 |
| union `GetType().Name` / `TypeOf(v).Name` / 用户类 / 自声明方法 | `Int`/`String`/`Bool`、`Point`、`custom` | 同左 | 同左 |
| `mixin_static.old8` | `1 2 2` | 同左 | 同左 |
| `mixin_mro.old8` / `mixin_override.old8` | `B` / `class` | 同左 | 同左 |
| `mm.old8` | `10 20 10 20` | 同左 | 同左 |
| 普通导入读模块顶层变量 | `21 42` | 同左 | 同左 |

**实现**

- VM 重载：`BytecodeVisitor.VisitClassInit` 把 `MethodOverloadList` 登记为方法；`SelectOverloadedMethod` 以元数与注解类型打分，内联缓存仅在唯一可接受重载时命中。
- IL 嵌套类：`CompileNestedClasses` 递归生成嵌套类型并登记短名别名；字段定义跳过 `TypeTemplate`。
- GetType：新增 `ValueTypeGetTypeMethod` 返回 `TypeOf` 等价类型值；`TypeLangValue.Name` 提供语言类型名；IL 无参 `GetType()` 统一发射 `ReflectionHelper.TypeOf`，动态接收者与 null 同口径；用户类显式声明同名方法仍优先。
- mixin：IL 按「自身 > `with` 靠后 > 靠前 > `extends` 父 mixin」合并，静态字段读写用 `ldsfld`/`stsfld`（含运算赋值路径）；VM 按优先级登记 mixin、静态成员登记同名外壳类、方法查找沿继承链深度优先展开。
- 模块别名：IL 记录每个别名对应的模块导出快照（`ModuleAliasExports`、`FileModuleExports.Variables/VariableTypes`），`a.f()`/`a.value` 按自己模块解析；普通导入提升模块导出（含顶层变量），同名后者覆盖。

**回归**

- `OverloadDispatchAndNestedClassCrossModeTests` 5 例、`GetTypeNameCrossModeTests` 4 例、`MixinStaticAndMroCrossModeTests` 5 例、`ModuleImportScopeCrossModeTests` 6 例。
- 各 worktree 全量 Backends 0 失败；master 定向（含模块/导入过滤）255/255 通过。

**门禁**

全量 PR 门禁通过（EXIT=0，runId `20261213T031539Z-76157f8b`，与 §8.74 同一次运行）：七项目共 5244 例，5242 通过、2 跳过、0 失败。

## 8.76 批次 41–42 修复记录（2026-12-13）

**范围**

- 批次 41：接口泛型实参与模块导出接口、原生 extern 解析时点与错误码、扩展库宿主专用入口与 ML 标签/模型句柄、IL 模块函数读写本模块顶层变量、测试可靠性三条、解释器实例方法裸名静态字段。
- 批次 42：VM 泛型特化父链、宿主只显式实现泛型字典接口对象（DapperRow）转换。

**探针（三模式逐行一致）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| `box is Tagged`（泛型类实现接口） | `-il`/`-vm` false | 三模式 true |
| `plain as Greeter`（模块导出接口，VM） | 返回原值 | `null` |
| extern 仅声明不调用 | `-f` 导入阶段报错 | 三模式继续执行 |
| extern 缺符号调用 | `INVALID_OPERATION_ERROR`/`RUNTIME_ERROR` | 三模式 `METHOD_NOT_FOUND_ERROR` |
| extern 缺库/坏格式 | 三种错误码 | 三模式 `IO_ERROR` |
| ML 训练标签 `1/0` | 文本/数值不一致 | `true/false` |
| ML 训练结果打印 | TransformerChain 展开 | `MlModelHandle` |
| ORM/反序列化宿主类型令牌 | 宿主异常 | 三模式 `ARGUMENT_ERROR` |
| 模块函数读本模块顶层变量（`/tmp/b41-mod/`） | `-il` 编译错误 | 三模式 `42` / `42,41` |
| 实例方法裸名静态字段（`/tmp/b42/static_bare.old8`） | `-f` `1/1/0` | 三模式 `1/2/2` |
| 形参同名遮蔽（`/tmp/b42/shadow.old8`） | `-f` `3/3/5/5` | 三模式 `3/7/5/5` |
| 泛型子类继承非泛型父类（`/tmp/b42` p1） | `-vm` `METHOD_NOT_FOUND` | 三模式 `base:10 / 10` |
| 泛型子类继承泛型父类（p3） | `-vm` `METHOD_NOT_FOUND` | 三模式 `7 / 7` |
| DapperRow 行打印 / 取值 | 「字典转换失败」/`TYPE_ERROR` | 三模式 `{"Id": 1, "Name": "alice"}`、`alice` |

**回归**

- `InterfaceGenericAndModuleImportCrossModeTests`（4 例）、`ExternBindingContractTests`（6 例）、`ModuleTopLevelVariableCrossModeTests`（4 例）、`StaticFieldBareNameCrossModeTests`（3 例）、`GenericInheritanceParentChainCrossModeTests`（3 例）、`HostDictionaryConversionTests`（3 例）、`DatabaseRowDictionaryTests`（1 例）及 Libraries 契约测试。
- 定向：接口族 14/14、extern 76/76、模块 10/10、静态字段族 18/18、VM 泛型 3/3、Runtime 字典 3/3、Database 行字典 1/1。

**门禁**

全量 PR 门禁通过（EXIT=0，runId `20261213T034750Z-4ed8707f`）：七项目共 5281 例，5279 通过、2 跳过、0 失败；`knownDefectRecovered`、`infrastructureErrors` 均为空。分项目：Parser 965、Conformance 996、Runtime 212、Backends 2260（2258 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。

**遗留**

见 `changes/Todo.md`「批次 41 探针顺带发现」「批次 42 探针顺带发现」以及 `batch41.md` / `batch42.md` §5。

## 8.77 批次 43 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| 缺父类 `init` 的 `super.init()` | `-f` 静默 `done`、exit 0 | 三模式 `METHOD_NOT_FOUND_ERROR`（IL 为编译期 `INVALID_OPERATION_ERROR`） |
| 带 catch 的 `super.init()` | `-f` 无输出 | `-f`/`-vm` `caught:METHOD_NOT_FOUND_ERROR` |
| `super.nope()` | `-f` `ATTRIBUTE_ERROR` | `-f`/`-vm` `METHOD_NOT_FOUND_ERROR` |
| 合法 `super.init(n)` + `super.hello()` | `a:x:b` | 三模式 `a:x:b`（不回归） |
| VM 方法体裸名读/写父类实例字段 | `-vm` `NAME_ERROR` | 三模式 `5/6/6`；多级 `3`；泛型父类 `4` |
| IL 泛型特化子类父类方法裸调 | `-il` `derived/base` | 三模式 `derived/derived` |
| 桥接实参 `Csv.WriteCsv(path, GetType("User"))` | `-f` `ARGUMENT_ERROR`；`-il`/`-vm`「类型表达式求值失败」 | 三模式一致 |
| `GetType("User")` / `GetType(123)` | 直接调用本就一致；非字符串 IL 生成无效 IL | 类型值一致；非字符串三模式 `INVALID_OPERATION_ERROR` |

**回归**

- `SuperMissingTargetCrossModeTests`（5 例）、`InheritedFieldBareNameCrossModeTests`（4 例）、`ParentMethodImplicitOverrideDispatchCrossModeTests`（6 例）、`GetTypeByNameCrossModeTests`（4 例）；`SuperExpressionTests` 旧静默断言更新。
- 临时目录隔离：模块导入族与 `BytecodeFileTests` 定向 8/8。
- 各代理全量：Backends 2275 通过 / 2 跳过 / 0 失败，Runtime 212，Conformance 996。

**门禁**

全量 PR 门禁通过（EXIT=0，runId `20261213T040823Z-d51a088f`）：七项目共 5302 例，5300 通过、2 跳过、0 失败；`knownFailures`、`knownDefectRecovered`、`infrastructureErrors` 均为空。分项目：Parser 965、Conformance 996、Runtime 212、Backends 2281（2279 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。

**遗留**

见 `changes/Todo.md`「批次 43 探针顺带发现」与 `batch43.md` §5。

## 8.78 批次 44 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| `b is Container<int>` / `as`（泛型接口实参） | `-f`/`-il` false；`-vm` 未处理异常 | 三模式按接口名判定（true/原实例） |
| mixin 静态字段裸名（实例方法体） | `-f` `1/2/2`、`-il` `1/2/0`、`-vm` `NAME_ERROR` | 三模式 `1/2/2`（含 mixin 自身与父 mixin 方法体） |
| 两模块同名 `payload`（别名访问） | `-il` `100/100/3/100` | 三模式 `1/100/3/100` |
| 模块函数写回顶层变量 | `-vm` `1/2/1` | 三模式 `1/2/3` |
| 普通导入裸名快照 / 后导入覆盖 | `-il`/`-vm` 不一致 | 三模式 `1/1`、`100/100/1`、`1` |
| 泛型父类字段初值（`val:T <- 3`） | `-il` `0/0` | 三模式 `3/3/3` |
| 泛型特化子类继承 init | `-vm` `5/5/0` | 三模式 `5/5/5` |
| `class C<T> extends Box` | `-il`/`-vm` `ATTRIBUTE_ERROR` | 三模式 `3/3/3` |
| `class C extends Box<int>` | 三模式都构造成功（语义各异） | 三模式同一 `SYNTAX_ERROR` |
| 非泛型父类 init / 祖类 init / 带实参裸调 | 已一致（7/7/7、1/1/1、42/42/42） | 不变 |

**回归**

- `InterfaceGenericArgumentTargetCrossModeTests`、`MixinStaticFieldBareNameCrossModeTests`、`ModuleTopLevelVariableCrossModeTests`（新增 3 例，共 7 例）、`GenericInheritanceFieldAndInitCrossModeTests`（5 例）、`GenericInheritanceBindingParserTests`（5 例）。
- 定向：模块族 7/7、泛型继承 5/5、解析 5/5；代理阶段 Backends 2290 通过 / 2 跳过 / 0 失败，Conformance 996，Runtime 212。

**门禁**

全量 PR 门禁通过（EXIT=0，runId `20261213T044139Z-0d80bdfe`）：七项目共 5323 例，5321 通过、2 跳过、0 失败；`knownFailures`、`knownDefectRecovered`、`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 996、Runtime 212、Backends 2297（2295 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。

**遗留**

见 `changes/Todo.md`「批次 44 探针顺带发现」与各子报告「遗留」段。

## 8.79 批次 45 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| 子类方法裸名读/写父类静态字段（`A.count`） | `-il` 变量未声明/无效 IL；`-vm` 编译期 `NAME_ERROR`；解释器仅导入表可见时部分可用 | 三模式 `5/6/6/6/6` |
| 父类方法词法绑定 + 子类 `A.count` 限定写 | 同上 | 三模式 `5/6/6/10/10` |
| 三级继承静态字段 | 同上 | 三模式 `1/2/2/2` |
| 子类静态方法裸名读写 | `-il` 静态方法无 `this`；`-vm` `NAME_ERROR` | 三模式 `5/6/6/6` |
| 子类重声明同名静态字段（遮蔽） | 跨模式不一致 | 三模式 `100/110/110/5/6/6/6/110` |
| `class IntBox extends Box`（裸泛型父类） | `-f` `3`；`-il`/`-vm` `ATTRIBUTE_ERROR 'IntBox' 没有属性 'val'` | 三模式 `3 7 14 box:7 7` 等（7 个探针） |
| `class Num<T> where T: struct` + `class IntNum extends Num` | `-f` `3`（静默）、`-il`/`-vm` `ATTRIBUTE_ERROR` | 三模式 `TYPE_ERROR` |
| `Task.Delay(5).Await().ToStr()` | `-il` `delay=null` | 三模式 `delay=` |
| `Task.Factory.StartNew(() -> 5).Result` | `-il` `ATTRIBUTE_ERROR 'Task' 没有属性 'Result'` | 三模式 `factory=5` |
| `Thread.Sleep` / `TaskScheduler.Default` / `Thread.CurrentThread()` | `-il` 编译期 `IL001` 无效 IL | 三模式 `sleep-ok` / `sched=TaskScheduler` / `current-ok` |
| `super.init()` / `super.nope()` 缺目标（`try/catch`） | `-il` 编译期 `INVALID_OPERATION_ERROR`，`catch` 不执行 | 三模式 `caught=METHOD_NOT_FOUND_ERROR` |
| 未捕获的 `super.nope()` | `-il` 编译期退出 | 三模式运行期退出，位置 7:9/7:15（IL 指向方法名记号） |

**回归**

- `InheritedStaticFieldCrossModeTests` 5 例、`BareGenericParentInheritanceCrossModeTests` 7 例、`SuperMissingTargetCrossModeTests` 6 例。
- `ApiTaskStaticClassConformanceTests` strict 22/22（含恢复的 `API-STC-003` 分类 Fact）；一致性目录 `conformanceEntries` 清空，3 条 `KnownDefectLink` 删除。
- 门禁首轮发现解释器 mixin 静态字段回归（`MixinStaticFieldBareNameCrossModeTests` 3 例 `NAME_ERROR`）：原因是新的父链注入只走类模板、漏掉 mixin；`EnumerateStaticMembersAlongChain` 改为每层「自身 → mixin（含父 mixin）」后 28/28 定向通过（含 `MixinStaticAndMroCrossModeTests`）。

**门禁**

全量 PR 门禁通过（EXIT=0，runId `20261213T052359Z-9032ad88`）：七项目共 5336 例，5334 通过、2 跳过、0 失败；`knownFailures`、`knownDefectRecovered`、`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 996、Runtime 212、Backends 2308（2310 中 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。

严格档：`O8_CONFORMANCE_STRICT=1` 全量 995/995（恢复分类 Fact 前）；恢复后 `ApiTaskStaticClass` strict 22/22。

**遗留**

见 `changes/Todo.md`「批次 45 探针顺带发现」与各子报告「遗留」段。

## 8.80 批次 46 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| `super.init()` 实参过少/过多（父类有 `init(x:int)`） | `-f`/`-vm` `ARGUMENT_ERROR`；`-il` `METHOD_NOT_FOUND_ERROR` | 三模式 `ARGUMENT_ERROR`（可捕获，带调用点行列） |
| 无父类类里 `super.init()` / `super.foo()` | `-f` `INVALID_OPERATION_ERROR`、`-il` `METHOD_NOT_FOUND_ERROR 类 'LangObject'`、`-vm` `TYPE_ERROR` | 三模式 `INVALID_OPERATION_ERROR`，消息 `类 'Standalone' 没有父类` |
| `super.Person(name)`（Person 为父类名） | `-f` 调父类 `init`；`-il`/`-vm` `METHOD_NOT_FOUND_ERROR` | 三模式调父类 `init` |
| `Child.parentStatic()`（静态方法声明在父类） | `-vm` `METHOD_NOT_FOUND_ERROR` | 三模式同值；子类重声明同名静态方法时遮蔽父类 |
| `class Holder<T> { static count; static func bump() { count <- count + 1 } }` | `-vm` `NAME_ERROR 名称 'count' 未定义` | 三模式 `1/2/2`（与外壳共享存储） |
| `Task.WhenAny([Task.Delay(1)]).Result.ToStr()` | `-il` `null`，`-f`/`-vm` 空串 | 三模式 `whenany=[]` |
| `f <- Task.Factory; f.ToStr()` / `f.StartNew(() -> 5)` / `f.Run(...)` | `-f` `ATTRIBUTE_ERROR`、`-il` `NativeObject(...)`、`-vm` `TaskFactory` | 三模式 `factory=TaskFactory value=5 run=METHOD_NOT_FOUND_ERROR` |
| `Task.Factory.StartNew(() -> 5, 42)` | `-il` 忽略第二实参 | 三模式 `TYPE_ERROR`（`期望 TaskScheduler，但得到 Int`） |
| `class Num<T> where T: struct` + `class IntNum extends Num` | `-il` 消息含 `'Object'` | 三模式消息含 `'object'`、不含 `'Object'` |

**回归**

- `SuperMissingTargetCrossModeTests` 11 例、`InheritedStaticMethodAndGenericStaticFieldCrossModeTests` 7 例、`TaskFactoryValueCrossModeTests` 6 例、`BareGenericParentInheritanceCrossModeTests` 7 例。
- 严格档 `O8_CONFORMANCE_STRICT=1` 定向 `ApiTaskStaticClass` 25/25（含 `TASK017`–`TASK020` 与目录校验）。

**门禁**

- 首轮全量 PR 门禁 runId `20261213T054511Z-31b75432`：Backends 出现 1 例未登记失败 `TaskAPIRetainedTests.TaskAPI_TaskWithCancellation_HandlesTaskCancellation`（`Expected "cancelled" / Actual "completed"`）。单测重复 8/8 通过，判定为用例自身的负载敏感竞态（`Task.Run` 千次循环可能在 `cts.Cancel()` 生效前跑完），与本批改动无关，已记入 `changes/Todo.md`。
- 复跑全量 PR 门禁（`O8_CONFORMANCE_STRICT=1`）通过（EXIT=0，runId `20261213T054900Z-36f3bc94`）：七项目共 5357 例，5355 通过、2 跳过、0 失败；`knownFailures`、`knownDefectRecovered`、`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 999、Runtime 212、Backends 2328（2326 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。
- 场景目录经 `update_scenario_catalog.py` 重生成，仅 `inventoryRunId`/`catalogVersion` 元数据随本次 inventory 更新；`check_layout.py` 通过。

**遗留**

见 `changes/Todo.md`「批次 46 探针顺带发现」（解释器父类静态字段、无父类 `super.字段`、`super` 命名实参）与竞态用例条目。

## 8.81 批次 47 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| `class IntBox extends Box` 写在 `class Box` 之前（普通父类） | `-f` 正常；`-il` `变量 'val' 未声明`；`-vm` `NAME_ERROR` | 三模式同值（字段/方法/`init` 均可继承） |
| 前向泛型父类、三层链、泛型子类继承前向父类 | `-il`/`-vm` 丢父链 | 三模式逐行一致；`A extends B`/`B extends A` 在 IL/VM 报可捕获 `TYPE_ERROR` |
| 子类静态方法里裸名调用继承来的父类静态方法，方法体读父类静态字段 | `-f` `NAME_ERROR 名称 'tag' 未定义`（`-il`/`-vm` 正常） | 三模式 `5/6/6`（`read/bump + 父类字段回读`） |
| 无父类类里 `super.val` 读/写 | `-f` `INVALID_OPERATION_ERROR`；`-il` `ATTRIBUTE_ERROR 类型 'LangObject' 没有属性 'val'`；`-vm` 读到本类字段 `1` | 三模式 `read/write:INVALID_OPERATION_ERROR:类 'Standalone' 没有父类` |
| `super.hi(y: "w", x: "v")` / `super.hi(x: "v")` | `-f`/`-il` 把命名实参当位置实参，报 `ARGUMENT_ERROR 参数 … 缺少实参`；`-vm` 正常 | 三模式按父类形参重排 `v/w`；缺命名实参同报 `ARGUMENT_ERROR` |
| `known-defects.json` 的旧 `conformanceEntries`（`run=null`、`IL001`、`预期语言错误，但实际执行成功`） | 一致性报告确定性报 `RecoveredNeedsReview` | `conformanceEntries` 为空，报告通过 |
| API-MOD-260..272 / 274..283 / 293..304 | `MappedKnownDefect` / `MappedUnexecuted` | 全部 `Mapped` 且 `mappedCases` 非空 |
| 两个模块同名函数经命名空间别名访问（m4） | `-il` 的 `a.f()` 退到后导入模块实现（输出 `B`） | 三模式 `A/B`；参数类型不同也不串味 |
| `TaskAPI_TaskWithCancellation_HandlesTaskCancellation` | 并发负载下偶发 `Expected "cancelled" / Actual "completed"` | 任务体先等门、取消后再放行，连续 10 次过滤运行全过 |
| IL 选择性导入缺失符号 | 编译期 `IMPORT_ERROR`（与解释器/VM 的运行期阶段不同） | 裁决保留编译期检查，错误码对齐 `IMPORT_ERROR`，阶段差异登记 MODE_SUPPORT 第 54 条 |

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/ForwardClassDeclarationCrossModeTests.cs`（5 例）、`tests/Old8Lang.Tests.Backends/VirtualMachine/Classes/ForwardClassDeclarationCrossModeTests.cs`（8 例）、`tests/Old8Lang.Tests.Backends/Compiler/Modules/ModuleAliasSameNameFunctionCrossModeTests.cs`（3 例）。
- 扩充 `SuperMissingTargetCrossModeTests`（+2：无父类 `super.字段`、`super` 命名实参）与 `InheritedStaticMethodAndGenericStaticFieldCrossModeTests`（+1：继承静态方法体读写父类静态字段）。
- 一致性向量套件新增 `API-MOD-VECN-NORMALIZE-N1` / `-ALIAS-N1` / `-INVALID-N1` 三个正式用例，替换已删除的声明 Fact 与计划外探针。

**门禁**

- 严格档全量 PR 门禁 `O8_CONFORMANCE_STRICT=1` 通过（EXIT=0，runId `20261213T063000Z-b47gate`）：七项目共 5380 例，5378 通过、2 跳过、0 失败；`failures`、`knownFailures`、`knownDefectRecovered`、`emptyProjects`、`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 1003、Runtime 212、Backends 2347（2345 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。
- 一致性覆盖门禁通过（EXIT=0）：`1003 tests, 83 declared unrun entries, scenarios mapped 2720/3012, executed 2976`。因本地 `TestResults/conformance-evidence` 残留历史运次，校验时把本轮证据单独拷贝到临时目录并固定 `--run-id 20261213T062420Z-3b49723b`（本轮证据文件内嵌的 runId）；CI 干净环境无需此处理。
- 带 `--self-test` 时因 `R-DEFECT-PRECISE: 证据中没有 KnownFailure，无法构造反例` 中断。当前缺陷基线仅剩 win32 平台项，全绿运次不产生 KnownFailure 行，属自检工具的前置条件缺陷，已按硬规则 6 记入 `changes/Todo.md`，不在本批修改。
- 场景目录经 `update_scenario_catalog.py` 重生成：`entries 848`、`executableCases 629`、`coveredScenarios 2720/3012`、`uncoveredScenarios 0`；`check_layout.py` 通过。

**遗留**

见 `changes/Todo.md`「批次 47 修复中确认的遗留」：解释器循环继承栈溢出、IL 未注解返回值的泛型方法调用、解释器选择性导入 `TrainKMeans` 的 `MlModelHandle` 解析，以及自检 `R-DEFECT-PRECISE` 前置条件。


## 8.82 批次 48 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| 解释器循环继承 `/tmp/b48p/cyclic2.old8` | `-f` `Stack overflow`；`-il`/`-vm` `TYPE_ERROR` | 三模式 `TYPE_ERROR`（`-f` 运行期可捕获、`-il` 编译期、`-vm` 运行期，消息含「循环继承」） |
| 动态作用域 `/tmp/b48p/dyn.old8`（`f` 读调用者局部 `y`） | `-f` 输出 `5`；`-vm` `NAME_ERROR`；`-il` 编译期拒绝 | `-f`/`-vm` `NAME_ERROR 名称 'y' 未定义`；`-il` 仍编译期拒绝（缺类型注解，符合 IL 约束） |
| ML 选择性导入 `/tmp/b48p/ml/main.old8` | `-f` `类型 'BoundLoader' 没有匹配 1 个参数的构造函数`；`-il`/`-vm` `kmeans-ok` | 三模式 `kmeans-ok` |
| 选择性导入模块状态 `/tmp/b48p/state/main.old8` | `-f` `1/1`；`-il`/`-vm` `1/2` | 三模式 `1/2` |
| IL 泛型方法缺返回注解 `/tmp/b48p/generic_method.old8` | `-il` 打印参数不能是无返回值的表达式；`-f`/`-vm` `2` | 三模式 `2/2/2` |
| IL 捕获 + `is` 窄化 `/tmp/b48p/nomatch.old8` | `-il` `857730,42`；`-f`/`-vm` `44,42` | 三模式 `44,42` |
| m3 原形 `/tmp/b48p/m3/{main,main2,main3}.old8` | 批次 44 后已收口 | 三种导入形式三模式均 `42` |
| 嵌套导入链（工具代理复检） | `-il` `变量 'base' 未声明` | 未修复，已记入 `changes/Todo.md`「批次 48 探针顺带发现」 |
| IL async MoveNext NRE `/tmp/b48p/c/c1.old8` | 历史 NRE | 三模式 `user! / global target: true`，`-il` 连跑 20 次全过，未复现 |
| IL 同步 lambda await `/tmp/b48p/d/d1.old8` | 历史静默跳过 | 三模式 `sync:1 / final:2:2 / done`，`-il` 连跑 20 次全过，未复现 |
| `conformance_report.py --self-test`（全绿运次） | `SELFTEST FAIL R-DEFECT-PRECISE: 证据中没有 KnownFailure，无法构造反例` | 无 KnownFailure 行时在内存副本合成一条带登记项的反例载体，正常判定不受影响 |

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/CyclicInheritanceCrossModeTests.cs`、`Interpreter/Functions/LexicalScopeCrossModeTests.cs`、`Interpreter/Modules/SelectiveImportInternalTypesCrossModeTests.cs`、`Interpreter/Modules/SelectiveImportModuleStateCrossModeTests.cs`。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/GenericMethodInferredReturnCrossModeTests.cs`、`Compiler/Closures/ClosureNarrowingCrossModeTests.cs`。
- 针对性运行：I1 15/15、I2 4/4、L 12/12。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`：2376 通过 / 2 跳过 / 0 失败（41s），`DeclaringManager`/defer 改动无回归。

**门禁**

- 严格档全量 PR 门禁通过（EXIT=0，run-id `20261213T070000Z-b48gate`）：七项目共 5411 例，5409 通过、2 跳过、0 失败；`failures`/`knownFailures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 1003、Runtime 212、Backends 2378（2376 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。
- 一致性覆盖门禁通过（EXIT=0）：`1003 tests, 83 declared unrun entries, scenarios mapped 2720/3012, executed 2976`。本轮证据 runId 为 `20261213T065736Z-f6d9b6f0`（与门禁 run-id 参数不同）；因本地证据目录含历史运次，校验时把该 jsonl 单独复制到 `/tmp/b48-ev` 隔离运行。
- `--self-test` 通过（EXIT=0）：`R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出`；全绿运次下由内存合成 KnownFailure 驱动 R-DEFECT-PRECISE，不再前置失败。常规校验（不带 `--self-test`）同样 EXIT=0。
- `check_layout.py` 通过。
- 注意：`R-STAGE` 反例需要 `dotnet` 在 PATH 中（runner 以 `--app …Old8Lang.App.dll` 启动）；未导出 `/usr/local/share/dotnet` 时会报 `R-STAGE: CLI runner 未输出错误阶段不匹配诊断`，属环境问题而非工具缺陷。

## 8.83 批次 49 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| IL 嵌套导入链 `/tmp/b48p/m3n/main_nested.old8`、`main_nested2.old8` | `-il` `变量 'base' 未声明`；`-f`/`-vm` `42`/`41` | 三模式 `42`/`41` |
| 别名/选择性导入 `/tmp/b48p/m3n/main_alias.old8`、`main_sel.old8` | `-il` `变量 'b' 未声明`；`-f`/`-vm` `41` | 三模式 `41` |
| `Thread.Then` 返回 void 线程 `/tmp/b49-probe3.old8` | `-f` 抛 `INVALID_OPERATION_ERROR` | 三模式 `work`/`work2`/`then-join-str=[]` |
| VM mixin 裸名前向调用 `/tmp/b49v/mixin_fwd.old8` | `-vm` `NAME_ERROR 名称 'name' 未定义`；`-f`/`-il` `hi o8` | 三模式 `hi o8`（普通类形态 `/tmp/b49v/class_fwd.old8` 修复前后三模式均 `7`） |
| `Task.WhenAny([fastTcs.Task, slowTcs.Task]).Result`（xUnit 探针） | `-il` `.Result` 为空串（`TaskCompletionSource().Task` 为 `Task<LangValueType>`，不匹配 `Task<object>` 分支） | 三模式 `result=fast`/`await=fast`；无结果任务仍为空值 |
| VM extern `long`（Windows） | 测试用 `msvcrt!labs`（32 位 C `long`）截断 64 位值 | 用例改用 `llabs`（ucrtbase/glibc/libSystem），包装按 `typeof(long)` 传递；macOS 16/16 |
| async 保留项探针（Delay/带 token Delay/await WhenAny/生成器） | 未探针 | 三模式一致 |
| await 条件分支（G17 复检） | 历史偶发空串 | `-il` 90/90 通过，未复现，保持待办 |
| IL 异步生成器同进程连续编译（A1 复检） | 历史偶发提前结束 | 10 个进程 × 20 轮、200 组/400 次编译全过，未复现，保持待办 |

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/NestedModuleVariableCrossModeTests.cs`（7 例）、`Compiler/Generators/AsyncGeneratorSameProcessProbeTests.cs`、`Interpreter/Threads/ThreadThenVoidResultCrossModeTests.cs`（2 例）、`VirtualMachine/Classes/ForwardBareNameMethodCallCrossModeTests.cs`（6 例）。
- `TaskFactoryValueCrossModeTests` 增补 `WhenAnyCompletedSource_ResultIsFirstCompletedValueAcrossModes`，全套 7/7。
- 针对性运行（NestedModule + ThreadThen + TaskFactory + ForwardBareName + AsyncGeneratorProbe）：22/22 + 探针通过。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`：2387 通过 / 2 跳过 / 0 失败（41s）。

**门禁**

- 严格档全量 PR 门禁通过（EXIT=0，run-id `20261213T071800Z-b49`）：七项目共 5428 例，5426 通过、2 跳过、0 失败；`failures`/`knownFailures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 1003、Runtime 212、Backends 2395（2393 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。
- 一致性覆盖门禁通过（EXIT=0）：`1003 tests, 83 declared unrun entries, scenarios mapped 2720/3012, executed 2976`。本轮证据 runId 为 `20261213T071838Z-d7dfbd8b`；校验时把该 jsonl 单独复制到 `/tmp/b49-ev` 隔离运行。
- `--self-test` 通过（EXIT=0）：`R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出`。
- `check_layout.py` 通过。
- V1 代理触达 150 轮上限后由主代理接管：在其工作树验证 6/6 通过后取 diff 合入主树，重新构建并复跑 22/22 与 mixin/类前向探针。

## 8.84 批次 50 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| VM 未赋值全局 `/tmp/b50p/read_before_assign.old8` | `-vm` 输出 `null`（预置槽位） | `-f`/`-vm` 读取点 `NAME_ERROR 名称 'x' 未定义`，`-il` 编译期拒绝；`x <- null` 仍为合法空值 |
| IL 异步分支首赋变量 `/tmp/b50b2-worktree` 探针 `p1_async_branch.old8` | `-il` 输出 `cond[fast]`/`cond[slow]`；`-f`/`-vm` `NAME_ERROR` | 三模式一致拒绝（`-il` 编译期、`-f`/`-vm` 运行期，均含变量名）；`while`/`for` 同因泄漏同步修正 |
| IL 异步块作用域正向用例（分支写穿、跨 await、嵌套块、try/catch/finally、块后重声明） | — | 三模式输出一致，无回归 |
| MoveNext NRE 复检（B2 探针 `p2_global_rebind.old8`） | 历史 NRE | 基线与修复后各 `-il` 20/20 无 NRE、无异常退出，未复现，保持待办 |
| 同步 lambda await 复检（B2 探针 `p3_sync_lambda_await.old8`） | 历史静默跳过 | 基线与修复后各 `-il` 20/20 均 `sync:1/final:2:2/done`，未复现，保持待办 |
| await 条件分支复检 `/tmp/b50-main/await_cond.old8` | 历史偶发空串 | `-il` 30/30、`-f`/`-vm` 各 1 次一致；批次 49/50 累计 120 次无空串，未复现 |
| IL 异步生成器同进程连续编译复检 | 历史偶发提前结束 | 10 进程 × 20 轮、200 组/400 次编译全过（累计 20 进程/400 组/800 编译），未复现 |
| 入口函数读导入模块变量 `/tmp/b49x/main_entryfn.old8` | `-il` 编译期 `变量 'base' 未声明`；`-f` `41` | 三模式 `41` |
| 入口重赋值与模块存储隔离 `/tmp/b50edge/main3.old8` | — | 三模式 `41/7/42`（入口重赋值 7，模块函数仍读 41） |
| 入口先后普通导入同名模块变量 `/tmp/b50edge/main2.old8` | `-il` 运行期 `NAME_ERROR` 槽位未定义（基线复现，与本批无关） | 另立 Todo；`-f`/`-vm` `20/10/20` |
| 入口函数声明在导入之前 `/tmp/b50edge/main4.old8` | `-il` 编译期 `变量 'base' 未声明`；`-f`/`-vm` `41` | 另立 Todo 待后续批次 |
| VM 导入变量写回 `/tmp/b50wb/main_{plain,alias,sel}.old8` | `-vm` `41/42`（写入副本）；普通导入下 `-f` `10/42`（闭包导入表陈旧） | 三模式均 `10/11`（普通/别名/选择性三种入口） |
| 入口相对导入、CWD 为其它目录（`cd /tmp; dotnet App.dll -f /tmp/b50wb/main_*.old8`） | `-f`/`-il` 报模块不存在（按 CWD 解析） | 三模式均 `10/11`；入口目录优先、CWD 回退 |
| 模块函数体内调用别名导入函数 `/tmp/b50wb/main_nested.old8`（`c.inner()`） | — | `-f`/`-vm` `7`；`-il` `RUNTIME_ERROR invalid program`，另立 Todo（既有 IL codegen 缺口） |
| 一致性 `SYN-OP-006-N4`（`candidate?.one(await ...) ?? "none"`） | 严格档首跑 `-il` 编译期 `变量 '<>__async_tmp_1' 未声明`（块作用域可见集合把合成临时变量一并隐藏，批次 50 B2 回归） | 三模式均 `1,none,0,arg,1,fallback,changed,user!,none`；合成临时变量不随块退出隐藏，一致性严格档 1003/1003 通过 |
| npm audit（`vscode-old8lang`） | 11 moderate（1 critical/5 high/12 moderate 的更早基线） | 9 moderate，`--omit=dev` 为 0；剩 eslint 8 依赖链，保持待办 |

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/VirtualMachine/Execution/VMUnassignedGlobalReadCrossModeTests.cs`（4 例）。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/AsyncBlockScopeCrossModeTests.cs`（6 例）；`AwaitInterleavingMatrixTests`/`CliDllCompilationTests` 按新作用域语义预声明变量。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/EntryFunctionModuleVariableCrossModeTests.cs`（2 例）。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/VMImportedModuleVariableWriteBackCrossModeTests.cs`（3 例，普通/别名/选择性写回）。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/EntryRelativeImportCrossModeTests.cs`（15 例，入口目录优先 / CWD 回退 / 两者皆缺 / 模块内部嵌套相对导入）。
- 针对性运行（上述新增 + `NestedModuleVariable` + `VMUnassignedGlobalRead`）：37/37 通过。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`：2423 通过 / 2 跳过 / 0 失败（46s）。

**门禁**

- 严格档全量 PR 门禁通过（EXIT=0，run-id `b50-strict-20261213b`）：七项目共 5458 例，5456 通过、2 跳过、0 失败；`failures`/`knownFailures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 1003、Runtime 212、Backends 2425（2423 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。
- 首跑 `b50-strict-20261213` 抓到一条批次 50 回归（一致性 `SYN-OP-006-N4`：IL 块作用域可见集合把 `<>__async_tmp_*` 合成临时变量一并隐藏），已修复；单独复跑一致性严格档 1003/1003 通过，再以新 run-id 全量复跑获得上述全绿结果。
- 一致性覆盖门禁通过（EXIT=0，证据 runId `20261213T075600Z-57024fdf`）：`1003 tests, 83 declared unrun entries, scenarios mapped 2720/3012, executed 2976`；本地证据目录含历史运次，校验时把该 jsonl 单独复制到 `/tmp/b50-ev` 隔离运行，`--app` 指向 Release App。
- `--self-test` 通过（EXIT=0）：`R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出`；`R-STAGE` 需 `dotnet` 在 PATH（已导出 `/usr/local/share/dotnet`）。
- `check_layout.py` 通过。

## 8.85 批次 51 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| 入口先后普通导入同名模块变量 `/tmp/b50edge/main2.old8` | `-il` 运行期 `NAME_ERROR`（第二个模块的 `x <- 20` 写进导入方裸名局部，模块槽位未赋值）；`-f`/`-vm` `20/10/20` | 三模式 `20/10/20` |
| 同上反向导入顺序 `/tmp/b51dup/t2.old8`、`t3.old8`（含入口重赋值） | `-il` `NAME_ERROR` / 输出错误 | 三模式 `20/10`、`20` |
| 入口函数声明在导入之前 `/tmp/b50edge/main4.old8` | `-il` 编译期 `变量 'base' 未声明`；`-f`/`-vm` `41` | 三模式 `41` |
| 只有顶层变量的模块（函数在导入前/后）`/tmp/b51probe/main_v1.old8`、`main_v2.old8` | `-il` 编译期 `变量 'base' 未声明` | 三模式 `41` |
| 模块函数体内调用别名导入函数 `/tmp/b50wb/main_nested.old8`（`c.inner()`） | `-il` `RUNTIME_ERROR invalid program`；`-f`/`-vm` `7` | 三模式 `7` |
| 别名链结果作返回值 / 成员访问 `/tmp/b51z/main_direct.old8`、`main_write.old8` | `-il` 类型错位 | 三模式 `42`、`10/11` |
| 别名导入裸名泄漏 `/tmp/b51res/leak.old8` | `-f`/`-vm` `NAME_ERROR`；`-il` `41` | 未修复，记入 Todo（批次 51 探针顺带发现） |
| 函数声明在别名导入之前、函数体调用 `m.bumpB()` `/tmp/b51res/fnbefore.old8` | `-f`/`-vm` `42`；`-il` 编译期 `变量 'bumpB' 未声明` | 未修复，记入 Todo（预登记按设计跳过别名导入） |
| `m.greet(m.hello())` 别名成员调用作实参 `/tmp/b51res/aliasarg.old8` | `-f`/`-vm` `hi ok`；`-il` `hi System.String` | 未修复，记入 Todo |

**根因与修复**

- Todo 2466（第二个模块 `x <- ...` 运行期 NAME_ERROR）：`TryEmitGlobalStore` 在 `local.LocalVar` 已有同名裸名时提前返回，第一个模块提升出的裸名局部吞掉了第二个模块的顶层赋值；新增 `GlobalVariableScope.IsOwnModuleSlotScoped`，模块内联且名字映射到本模块隔离槽位时绕过该提前返回；模块顶层读取同样优先自己的槽位；`CaptureModuleVariables` 先取槽位快照再退回裸名局部。
- Todo 2461（入口函数在导入之前）：入口块编译前按源码顺序预登记后续普通导入的模块变量元数据（`PreRegisterImportedModuleVariables`），别名与改名的选择性导入按设计跳过。
- Todo 2483（模块函数体 `别名.成员()`）：别名链结果按 `object` 装箱，void 保持 `VoidLangValue`。
- 只有顶层变量的模块：`MergeImportedModuleGlobals` 把模块全部顶层变量提升为隔离槽位，不再只提升被模块函数引用的那些。
- npm audit 开发依赖：迁移 `eslint@10.17.0` + `@typescript-eslint@8.75.0`，补 flat config `vscode-old8lang/eslint.config.mjs`，`overrides` 处理 vsce 的 minimatch；审计 0/0。

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/EntryFunctionBeforeImportModuleVariableCrossModeTests.cs`（4 例）。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/NestedModuleAliasFunctionCallCrossModeTests.cs`（3 例）。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/MultipleImportedModuleVariablesCrossModeTests.cs`（4 例：双普通导入、反向顺序、变量-only 模块函数在导入后/前）。
- 针对性运行 11/11 通过。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`：2434 通过 / 2 跳过 / 0 失败。
- `dotnet test tests/Old8Lang.Tests.Runtime -c Release`：212/212 通过。
- `vscode-old8lang`：`npm audit` 0 漏洞（`--omit=dev` 0）、`npm run lint` 通过、`npm run compile` 通过、E2E 通过。

**门禁**

- 严格档全量 PR 门禁通过（EXIT=0，run-id `20261213T082000Z-b51gate`）：七项目共 5469 例，5467 通过、2 跳过、0 失败；`failures`/`knownFailures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空。分项目：Parser 970、Conformance 1003、Runtime 212、Backends 2436（2434 过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148。
- 一致性覆盖门禁通过（EXIT=0，证据 runId `20261213T081836Z-008d6141`，按批次 50 口径不加 `--strict`）：`1003 tests, 83 declared unrun entries, scenarios mapped 2720/3012, executed 2976`；证据 jsonl 单独复制到 `/tmp/b51-ev` 隔离运行，`--app` 指向 Release App。`--strict` 仍会因既有的 292 条仅有声明场景失败，属既有口径，非本批引入。
- `--self-test` 通过（EXIT=0）：`R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出`。
- `check_layout.py` 通过。

## 8.86 批次 52 修复记录（2026-12-13）

**探针（修复前 → 修复后，三模式）**

| 探针 | 修复前 | 修复后 |
|---|---|---|
| 入口函数声明在别名导入之前、函数体调用 `m.bumpB()` `/tmp/b51res/fnbefore.old8` | `-f`/`-vm` `42`；`-il` 编译期 `变量 'bumpB' 未声明` | 三模式 `42` |
| `m.greet(m.hello())` 别名成员调用作实参 `/tmp/b51res/aliasarg.old8` | `-f`/`-vm` `hi ok`；`-il` `hi System.String` | 三模式 `hi ok` |
| 别名导入后读模块裸名 `/tmp/b51res/leak.old8` | `-f`/`-vm` NAME_ERROR；`-il` `41` | 三模式一致报错（`-il` 编译期「未声明」） |
| 选择性导入读列表外名字 `/tmp/b52sel/sel_unlisted.old8` | `-f`/`-vm` NAME_ERROR；`-il` `7` | 三模式一致报错（`-il` 编译期「未声明」） |
| 改名选择性导入读原名 `/tmp/b52sel/sel_renamed.old8` | `-f`/`-vm` NAME_ERROR；`-il` `41` | 三模式一致报错（`-il` 编译期「未声明」） |
| 反例：选择性/改名/别名/普通/别名实参 | —— | `selective` `41`/`hi x`、`rename` `41`、`alias` `41`、`plain` `41/42/ok`、`aliasarg` `hi ok` |
| 交替声明下两次普通导入的执行顺序 `/tmp/b52probe/order.old8` | 未覆盖 | 三模式 `A B 3`（导入副作用顺序不变） |
| 类方法体内 `m.bumpB()` `/tmp/b52probe/clsbefore.old8`、`cls_after.old8` | `-il` 编译期 `变量 'm' 未声明`（两种声明顺序均如此） | 未修复，记入 Todo（跨动态模块引用） |

**根因与修复**

- Todo 2505（入口函数声明在别名导入之前）：入口块原先按 `ImportStatements` 源序逐条编译，声明在导入之前时函数体先编译、别名导出表尚未登记。改为两阶段：先按源码顺序编译全部 `ImportStatement`，再编译块内声明（函数/类声明没有运行期效果，导入之间与声明之间的相对顺序均不变）。入口块判定 `isEntryBlock` 必须在 `BlockDepth` 自增前取。
- Todo 2510（别名成员调用作实参输出类型名）：`Instance.LoadParameterWithConversion` 的 string 转换分支对 `object` 接收者用非虚 `Call object.ToString()`，执行 `object` 的实现返回类型名。引用类型改 `Callvirt object.ToString()` 虚分派到运行期覆写，值类型保持直接 `Call`。
- Todo 2500（别名导入泄漏裸名）：IL 内联模块后无条件把隔离槽位复制成导入方裸名局部（`PromoteModuleVariables`）并传播槽位映射（`PropagateModuleVariableSlots`）。改为只有普通导入提升裸名；槽位传播按导入形态过滤（别名传空集）。
- 批次 52 探针发现（选择性导入泄漏）：同类无条件提升对选择性导入同样生效，列表外与改名后的原名都成为裸名。`PromoteModuleVariables` 改为仅普通导入调用；`PropagateModuleVariableSlots(exports, onlyNames)` 选择性导入只传播未改名的列表项。列表内绑定仍由 `RegisterVariableAlias` 逐项建立。
- 顺带发现（类方法体别名调用）：类方法体的 `methodLocal` 不继承别名表；补上后 CLR 报 `Unable to import a global method or field from a different module`——类方法生成在类的动态模块，别名成员调用跨动态模块引用被拒。两处试探改动已回退，记录为 Todo「批次 52 探针顺带发现」。

**回归**

- `EntryFunctionBeforeImportModuleVariableCrossModeTests` 扩到 6 例（新增别名成员调用、交替声明下的导入顺序与副作用）。
- `ModuleAliasBareNameLeakCrossModeTests` 新增 8 例（别名裸名拒绝、缓存命中、别名成员可读、普通后别名保留、选择性列表内可读、列表外拒绝、改名原名拒绝、改名别名可读）。
- 新增 `AliasMemberArgumentConversionCrossModeTests`（1 例，去掉修复时失败）。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~Modules"`：275/275 通过。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`：2445 通过 / 2 跳过 / 0 失败（2447）。
- `dotnet test tests/Old8Lang.Tests.Runtime -c Release`：212/212 通过。
- `dotnet test tests/Old8Lang.Tests.Conformance -c Release`：1003/1003 通过。
- `dotnet build Old8Lang.sln -c Release --no-incremental`：0 错误 / 2 警告（两处既有 xUnit 分析器告警，与批次 52 无关，已记入 Todo）。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：七项目 5480 例 / 5478 通过 / 2 跳过 / 0 失败，knownFailures/failures/knownDefectRecovered 均为空，`runId 20261213T084808Z-80e63abf`。
- `python3 tests/Tools/check_layout.py`：布局检查通过。

## 8.87 E7 收口：验收与分类报告（2026-12-13）

**验收命令与结果**

| 验收项 | 命令 | 结果 |
|---|---|---|
| 默认档 PR 门禁 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | EXIT=0，runId `20261213T092043Z-42631539`：七项目 5480 例 / 5478 通过 / 2 跳过 / 0 失败；Parser 970、Conformance 1003、Runtime 212、Backends 2447（2445 通过 / 2 跳过）、Libraries 144、LanguageServer 556、Integration 148；`failures`/`knownFailures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空 |
| 契约一致性（常规档，不加 `--strict`） | `python3 tests/Tools/conformance_report.py --trx tests/artifacts/20261213T092043Z-42631539/Conformance/results.trx --evidence TestResults/conformance-evidence/20261213T092125Z-0bdee0f9.jsonl --run-id 20261213T092125Z-0bdee0f9 --app apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll --output /tmp/e7-conformance-2` | exit 0，`conformance gate passed: 1003 tests, 83 declared unrun entries, scenarios mapped 2720/3012, executed 2976` |
| 契约自测 | 同上参数再加 `--self-test`（必须同时给 `--evidence`/`--run-id`/`--app`，否则默认证据目录会混入历史运次） | exit 0，输出 `门禁自检：R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出`，并附常规档 `conformance gate passed` 结果 |
| 文件与布局 | `python3 tests/Tools/check_layout.py`；`python3 tests/Tools/refresh_resource_index.py --check` | 布局检查通过；资源索引校验通过（1064 个文件） |
| 性能档 | `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate pr` | EXIT=0，runId `20261213T091054Z-9af434ad`：Parser 4、Conformance 9、Runtime 34、Backends 164、LanguageServer 3，共 214 例全通过，`failures`/`knownFailures`/`knownDefectRecovered` 为空 |
| 环境档 | `python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --configuration Release --gate pr` | EXIT=0，runId `20261213T091312Z-11c08152`：Conformance 10/10 通过，mqtt/mysql/postgres 三服务由 `prepare.py` 就绪 |

**性能档收口（本轮修复 2 个产品问题 + 1 个测试设施问题）**

1. 增强变量缓存命中统计不随全局帧派生管理器传播（批次 48 回归）。
   - 现象：`VariableCache_ShouldImprovePerformance` 与 `GlobalVariableCache_ShouldImproveGlobalAccess` 断言 `hitCount > 0`，性能档稳定失败。
   - 根因：顶层具名函数经 `DeclaringManager.NewGlobalScopeManager()` 在派生管理器上执行，`CloneInternal` 未传播 `_variableCache`，函数体内的查找不计入父管理器 `GetCacheStats()`。
   - 修复：`VariableCache` 增加共享的 `Statistics`（Interlocked 计数）与 `CreateChild()`；`CloneInternal` 给派生管理器接子缓存（条目独立、统计共享），不复制全局值缓存以免陈旧值。
2. 同一棵 AST 热重跑触发重复定义错误。
   - 现象：`LazyPipelineEvidenceTests.Interpreter_ColdParseVsHotExecution_LazyTake10` 对同一 Manager 第二次 `ast.Run` 报 `[DUPLICATE_NAME_ERROR] 函数 'gen' 已被定义`。
   - 修复：`VisitFuncInit`/`VisitAsyncFuncInit` 的重复检查在既有函数来自同一声明节点（`BlockStatement` 引用相同）时按幂等跳过；不同声明的同名函数仍报 `DuplicateNameError`。
3. 性能档墙钟阈值被并发测量干扰。
   - 现象：`SimpleLoop_ExecutionTime_ShouldBeFast` 平均 163.3ms（阈值 100ms）、`VariableLookup_GlobalVariables_ShouldBeFast` 99.4ms（阈值 50ms），单项隔离运行均通过。
   - 修复：`tests/RunSettings/performance.runsettings` 增加 `<xUnit><ParallelizeTestCollections>false</ParallelizeTestCollections></xUnit>`。Backends 档耗时 24s→32s，`SimpleLoop` 实测 88.6ms、`VariableLookup` 11ms，其余 162 例通过。
4. 默认档 ML 合约长链在满并发下超时。
   - 现象：默认档 runId `20261213T091454Z-da25a0cb`，`API-MOD-ML004-N1`/`ML005-N1` 的 IL 执行在 FastTree 分类后停在 10s 超时；同类用例单独运行 6/6 通过（4.07s），解释器/VM 均通过。
   - 修复：ML.NET 训练链的用例超时按粗阈值放宽到 60s（隔离值约 0.6s 的 100 倍），与性能档串行化同理，消除满并发抖动。

**回归与构建**

- 定向：`PerformanceOptimizationTests` 4/4 通过；`LazyPipelineEvidenceTests.Interpreter_ColdParseVsHotExecution_LazyTake10` 通过；`ApiMachineLearningModuleConformanceTests` 6/6 通过（4.07s）。
- `dotnet build Old8Lang.sln -c Release`：0 错误 / 0 警告（两处 xUnit 分析器告警已修：`Assert.Single(Cases, predicate)` 与 `ImmutableArray<int>.IsDefault` 断言）。

**分类报告**

- **已修复**：2 个产品问题（缓存统计传播、热重跑幂等）+ 2 个测试设施问题（性能档串行化、ML 长链超时粗阈值）、两处构建告警。Todo 当前 389 条已复选 / 7 条保留。
- **既定差异**：
  - `--strict` 一致性覆盖仍报 292 条「仅有声明」场景，属既有口径（批次 50 起记录），非本轮引入；常规档与 `--self-test` 通过。
  - 2 例栈溢出用例按声明跳过，不属于本次运行范围。
  - IL 对别名/选择性导入的越界读取为编译期「未声明」，`-f`/`-vm` 为运行期 `NAME_ERROR`，已登记 MODE_SUPPORT 已知限制。
  - 性能档墙钟阈值对机器负载敏感：本轮已通过串行化消除测试间自干扰，外部负载下仍可能抖动，不作为产品回归信号。
- **未复现**：G17 四条历史偶发项（await 条件空串、IL async 局部快照 NRE、同步 lambda await 静默跳过、同进程 IL 异步生成器提前结束）在批次 48–50 复检均未复现，保留 Todo 条目与探针。
- **待裁决**：批次 52 三条（类方法体内别名成员调用、入口改名选择性别名读取、选择性列表内变量重赋值）与 T239 覆盖债务保留在 Todo/inventory。
- **设计延期**：T169 Windows long 参数/返回需 Windows 实测（E6 保留 `[~]`）；E3/E4/E5 的剩余子项按 Todo 各自阶段追踪。

结论：默认/契约/文件/性能/环境五类验收均给出本轮命令与证据；剩余未关闭项均已归入上述五类，不以「清单清空」作为完成条件。
