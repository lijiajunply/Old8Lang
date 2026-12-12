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
