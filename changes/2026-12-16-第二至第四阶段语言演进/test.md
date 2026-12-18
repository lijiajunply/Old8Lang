# 方案二测试设计与分阶段验收报告

## 27. Codex 最终验收检查（2026-12-18，通过）

- Codex 直接安排 agy 四轮完整差异审核，报告见 `evidence/stage3-review-r1.md` 至 `stage3-review-r4.md`。R4 零阻断通过，R3 中高阶函数跨模式差异已继续修复并复审。
- Codex 亲跑默认七项目门禁，命令为 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。首轮 `20261218T060323Z-ef4f9513` 退出 1，仅失败既有间歇项 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero`，无基础设施错误。完整日志 `logs/codex-final-gate.log`。该问题此前已见 §23.7，未修改无关实现。
- 同用例隔离重跑退出 0，1/1 通过，见 `logs/codex-compile-churn-targeted.log`。完整重跑 `20261218T061017Z-2d750dc7` 退出 0，日志 `logs/codex-final-gate-2.log`，产物 `tests/artifacts/20261218T061017Z-2d750dc7/`。七项目 7107 通过、0 失败、2 既有跳过，构建 0 警告、0 错误，无基础设施错误。Parser 1319、Conformance 1251、Runtime 401、Backends 2743 通过与 2 跳过、Libraries 170、LanguageServer 758、Integration 465，全部项目退出 0。
- 审后源码指纹核对无变化。Codex 仅补充 `Docs/CLI_GUIDE.md` 的 check/级别/优先级入口和 `Docs/Old8Lang_Grammar.md` 的文件头说明。原始测试日志保留原样，部分日志包含工具输出尾空白，源码与文档的暂存差异空白检查通过。
- 用户编写的 `Docs/README.md`、`Docs/examples/*` 及 Todo 文档示例段排除在本阶段暂存范围外，Todo 只暂存本阶段发现。实际 VS Code Extension Host 与 Avalonia 窗口 UI 未验收，协议和实进程结果不能替代窗口验收。未运行性能档、环境档或真实用户数据。

[需求](spec.md) · [设计](design.md) · [路线](plan.md) · [清单](task.md)

**当前状态** 2026-12-16 完成现有能力复核，结论见 design §0，实测记录见 §7；2026-12-17 执行 plan 2.0，只读冻结与冲突台账见 `2.0-conflict-ledger.md`，命令和结果见 §8。2026-12-17 用户更新执行安排：连续完成第二阶段 2.0–2.8 后再统一交 Codex 审核，过程和结果继续追加到本文件；2.0 合成 `.old8` 迁入正式测试语料目录后保留证据摘要。下列矩阵仅表示尚待实施的增量及组合回归，不将已有能力重复立项；已运行的基础能力回归不代表未来功能已通过。

## 1. 统一测试流程

每个新增语法独立执行[开发流程 §1](../../Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)，前级失败停止。手写 Syntax Visitor 契约，生成部分到 Old8Lang.CodeGen 中执行 `dotnet run -- --preview`，审阅后 `dotnet run`。以下示例需换成本批实际创建的语料文件名。

```sh
case_name=record_user.old8
dotnet build Old8Lang.slnx &&
dotnet run --project apps/Old8Lang.App -- -s "tests/TestFiles/Parser/Syntax/$case_name" &&
dotnet run --project apps/Old8Lang.App -- -f "tests/TestFiles/Backends/Interpreter/$case_name" &&
dotnet run --project apps/Old8Lang.App -- -il "tests/TestFiles/Backends/Compiler/$case_name" &&
dotnet run --project apps/Old8Lang.App -- -vm "tests/TestFiles/Backends/VirtualMachine/$case_name"
```

- Parser 断言 AST 形状、源码范围和恢复点。负例单独断言阶段、错误码与行号。`.old8` 使用 `//`、`PrintLine`，失败文件末行 `error`。跨模式文件入口、输出和资源登记在 `tests/TestFiles/Conformance/manifest.json`，更新相关 resource-index。
- Runtime 验证值语义、注册与资源生命周期。Conformance 验证输出、错误、回调顺序及模式一致性。Backends 验证 IL 槽与状态机、VM 字节码及解释作用域。Libraries 验证 Time 等库适配。LanguageServer 实测协议。Integration 验证 CLI、工程隔离、模板、架构与产物。
- 每个新语法和 API 登记 `tests/Catalog/syntax-catalog.json` 或 `api-catalog.json`，包含锚点、模式预期和适用维度。先做最小例，再做跨特性组合。每次重生成清单都检查无关差异。

## 2. 第二阶段验收矩阵

| ID | 输入或对照 | 必须验证 |
|---|---|---|
| B1.1 | 既有 const 声明与重绑失败语料；const 绑定列表后 Add、复合赋值、自增减、del、解构写回、闭包写回及新增属性组合，旧 LINQ let | 复用既有只读契约，绑定只读与对象可变性分开；既有声明与查询解析保持，不新增 let 声明 |
| B1.2 | getter 和 setter 各计数，普通赋值、+=、??<-、init 逃逸 | 可写路径只读写必要次数，构造后不能经别名修改 init，私有访问校验不丢 |
| B2 | required 基类、构造器多出口、漏写、重复、null、嵌套初始化、setter 抛错 | 缺项准确定位，顺序与设计一致，外层变量无半成品；旧 if/using/函数块 AST 稳定 |
| B3.1 | 同型同值、异型同形、泛型参数不同、嵌套列表引用 | 相等与哈希一致。以记录作字典键后修改共享容器仍可读回 |
| B3.2 | with 更新一项，解构含弃元，带方法及循环引用，JSON | 原记录不变，按主参数顺序解构，打印可终止，序列化无隐藏字段 |
| B4 | 既有命名/混合元组作基线；名称跨函数、闭包、泛型、IL/VM 序列化；新增实参展开 | 旧解析与混合语法保持；补齐名称与位置传递。重复名收紧另评审，不默改旧行为。展开求值一次，参数冲突不进入函数体 |
| B5.1 | 同键不同序、重复键、空源、负索引、不可比键、null 和 false | 多键稳定，键选择次数可复核，DistinctBy 保留首次，ToDictionary 拒绝重复，ToLookup 分组保序，过滤 null 不丢 false |
| B5.2 | 单次来源 + Take(0)、排序 + Take、既有 Sum(selector)、列表 ElementAtOrDefault(index, null)、字典 Map/Filter 正常与失败回调、随机打乱 | 不必要的遍历为 0，必要的排序完整读取，异常清理，打乱保留元素多重集且不改原列表；复用方法保持旧契约，字典失败回调不被静默改义 |
| B6 | 固定时钟、闰日、月末、相同 UTC 时刻不同偏移、负跨度、精度溢出、时区冲突 | 比较、换算和错误可复现，不读真实当前时间作为断言，旧 Time 方法结果类型不变 |
| B7 | 新 Task 超时/工厂重试与原 Thread 方法对照；已有 ParallelMap/WithCancellation/ForEachAsync 的并发、背压和清理 | 超时与取消分离，工厂调用总数正确，取消后不再启动，活动数回到 0，最后一次失败后不等待 |

## 3. 第三阶段验收矩阵

| ID | 测试 | 预期 |
|---|---|---|
| C1.1 | User 列表显式注解与省略 Lambda 参数的两个版本 | 收集接收者、参数、成员、结果四个位置的推断。两版输出相同，IL 可执行，VM 不因静态未知误选重载 |
| C1.2 | 递归、两候选同分、空列表、null、泛型嵌套、同名遮蔽 | 求解终止，无候选污染。歧义报告缺失证据，动态未知不给虚假成员 |
| C2 | 判空早退、and/or、循环、finally、捕获写入、await、重复 getter | 确定非空路径无误报，可能失效的证明不跨写入，修复不重复求值 |
| C3 | bool、枚举别名、可空枚举、guard、已有默认、跨文件新增成员 | 精确列出缺项，受 guard 限制的分支不覆盖全部，已有兜底无错误，失效缓存被清理 |
| C4.1 | 3 个检查级别 × 3 个执行模式，每格运行合法、类型冲突、漏分支、真实动态四类输入 | 对照诊断严重度、阶段、范围和运行结果。Dynamic 与旧基线一致，Strict 在执行前阻止已确定的契约错误 |
| C4.2 | 新级别与旧 --no-type-check / 推断开关组合，不同项目同名文件、配置冲突、文件头覆盖、导入文件、外部模块、脚本有写文件动作 | 显示有效配置来源，无项目串用，静态检查无脚本副作用，-s 保持纯解析 |
| C5 | 已有提示/重命名/代码操作作基线；新增语义专属修复，文档旧版本修复、模式切换、快速连改、只读依赖、注释和字符串同名 | 过期结果不可写，撤销一次恢复原文；CLI 与两端诊断编号和位置对齐。分别记录协议与实际 UI 结果 |

抽取同一份显式注解、带检查和动态版本记录诊断差异。对增量分析用相同快照对照全量重算。性能另测冷启、暖编辑、跨文件修改和取消后的延迟及分配，建立基线后决定可接受阈值，不把估算数字写成实测值。

## 4. 第四阶段验收矩阵

| ID | 测试 | 预期 |
|---|---|---|
| E1 | 两模块同名标签、泛型负载、部分负载模式、旧联合类型、未知序列化标签 | 只匹配精确身份，新增标签影响所有未兜底使用处，旧 A 或 B 注解不变，未知标签不误读 |
| E2.1 | Ok(null)、Err、GetOrElse、Map、FlatMap、回调抛错、取消 | 标签决定分派，未选回调计数为 0，选中回调恰一次，取消不变成业务失败 |
| E2.2 | 显式 switch 与候选传播在循环、闭包、await、finally 和资源块中对照 | 返回值、错误、求值与清理轨迹完全相同。任何原合法问号表达式换义则暂缓候选 |
| E3 | 成功、部分获取失败、抛错、取消、早退、循环控制、异步清理再次抛错 | 已获取对象按逆序各释放一次，释放完成前外层任务未完成，主异常不被覆盖 |
| E4 | 空接收者、回调修改对象、返回不同类型、回调失败 | 安全访问跳过回调，Let 返回回调结果，Also 保持对象身份，失败传播 |
| E5 | 旧快照、修改源集合、连续随机更新、嵌套可变元素、宿主桥接 | 结构不变，浅共享符合说明，更新序列与可信复制模型一致，无越权原地修改 |

## 5. 阶段出口与命令

1. 第二阶段使用三名用户，年龄分别为 17、18、21，后两位同分且输入顺序为 Zoe、Alice。期望 DTO 顺序 Alice、Zoe，仅含 id、name。配置场景同时验证缺失 host 与合法 port。异步场景使用可控任务工厂，先失败两次再成功，明确允许重试时正好调用三次。
2. 第三阶段在同一项目删去冗余 Lambda 注解，执行结果与第二阶段逐项对照。人为制造一个漏分支、一次不安全解引用、一次失效的重命名，检查诊断与撤销。
3. 第四阶段用 Loading、Success、Failed 封装服务状态，再增加 Cancelled 标签，验证所有未覆盖的分支被准确标记。取消期间持有两个异步资源，记录释放顺序和错误归属。

```sh
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter FullyQualifiedName~ScenarioInventoryTests
python3 tests/Tools/update_scenario_catalog.py
python3 tests/Tools/check_layout.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

性能及并发用例标 `[Trait("Category", "Performance")]`，专用性能档执行。确定性语义回归走默认档。需要外部服务的用例遵循环境档声明，不能把未运行写为通过。无关问题登记到 changes/Todo.md，禁止以宽泛跳过掩盖新增失败。

各批次同步 Grammar、EBNF、API_REFERENCE 和实测 MODE_SUPPORT，新增配置同步 CLI 与开发工具文档，CHANGELOG 只写精简语法、API 和模式变化。实际报告与证据存本目录。

| 批次 | 提交、平台、模式与命令 | 预期与实测 | 失败项及归属 | 发布判断 |
|---|---|---|---|---|
| 2.0 | master `151461bf`；Release 构建；定向 Parser/Conformance/Backends/Runtime/Task 测试；8 个合成样本 `-s/-f/-il/-vm` | 基线干净；96/244/67/16/9 通过；7 个功能样本三端全通过；`discard_read_error` 止于 `-f`（`2:11 NAME_ERROR`）；详见 §8 | 无（全量门禁、性能、LS、模板生成未跑，见 §8.4） | 2.0 完成；未改运行时 |
| 2.1–2.8 | Release；Parser/Backends/Conformance/LSP/序列化定向 + 默认七项目门禁；审核修复与关键字迁移后复跑 | B1–B7、2.8 e2e、关键字/init 与审核回归全部通过；默认七项目门禁见 §14 | 无阻塞；遗留项与产品歧义见 §14.4 | 第二阶段完成（待 Codex 交复审） |
| 3.1–3.6 | Release；Parser/Runtime/Conformance/LanguageServer/Integration/桌面/VS Code 专项 + 默认七项目门禁 | C1–C5 与 3.6 评审完成；默认 Dynamic 保留旧行为；实测见 §23 | 枚举未声明数值跨模式差异、实际 VS Code/桌面 UI 未验（见 §23.5–§23.6） | 第三阶段完成（待 Codex 统一安排复审） |
| 4.1–4.6 | 本变更未执行 | 未开始 | 不属本轮范围 | 未进入 |

## 6. 2026-12-16 方案修订核验

- 修订范围：B1 复用已有 `name : const <- expr`，取消新增 `let` 声明；同步需求、设计、批次、回滚边界、清单与验收矩阵。
- 依据：Grammar §5.2.2、Parser 对 const 注解标识符的说明，以及三后端已有 `const_declaration.old8`、`const_readonly_reassign.old8` 语料。此次仅核对文件，未重新执行这些语料。
- 文档检查：`git diff --check -- changes/2026-12-16-第二至第四阶段语言演进` 通过；全文复核无遗留的新增 let 绑定示例或实施项。
- 本次仅修改方案文档，未改产品代码，未运行构建与运行时测试；各阶段产品测试仍待实施。

## 7. 2026-12-16 语法与 API 去重复核

范围覆盖 B1–B7、C1–C5、E1–E5。逐项结论与源码链接见 design §0；只修改本目录五份方案文档，未改产品代码或新增测试。源码现状以当前工作树为准，包含已有未提交改动；未发现实现的候选继续保留为待实施，未将源码核对直接记为三模式已支持。

修订结果：

- 命名元组改为补齐名称传递，保留已支持的命名/匿名混用；暂不新增具名类型注解。
- 取消 SumBy、集合 GetOrNull、MapValues、FilterKeys 别名设计，复用 Sum(selector)、ElementAtOrDefault(index, null)、字典 Map/Filter。
- 并发遍历改为复用 ParallelMap、WithCancellation 与 ForEachAsync，不新增 Task.ForEachAsync。取消资源、时间旧 API、推断和 LSP 通用功能均列为复用。
- 保留确有独立语义的增量：MinBy/MaxBy 返回原元素、惰性多级排序计划、严格字典转换、任务超时/工厂重试、用户异步资源语法等；未把名字近似的旧 API 判成完全等价。
- 保留字典 Map/Filter 失败回调的既有行为、原命名元组混合语法和旧类型检查开关，收紧或改义须独立评审。

以下为已有测试的定向回归（Debug、当前本机环境、未新增用例）：

```sh
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --no-restore --filter 'FullyQualifiedName~ApiListInstanceConformanceTests|FullyQualifiedName~ApiDictionaryInstanceConformanceTests|FullyQualifiedName~ApiGlobalFunctionsConformanceTests|FullyQualifiedName~ListMethodOverloadTests' --verbosity quiet
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --no-restore --filter 'FullyQualifiedName~InlayHintHandlerTests|FullyQualifiedName~RenameHandlerTests|FullyQualifiedName~CodeActionSafetyTests' --verbosity quiet
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --no-restore --filter 'FullyQualifiedName~SpreadRestAndStructuralPatternSyntaxTests|FullyQualifiedName~LambdaTypeInferenceTests' --verbosity quiet
```

| 范围 | 通过 | 失败 | 跳过 | 结论 |
|---|---:|---:|---:|---|
| 集合、字典、全局函数及列表重载 | 71 | 0 | 0 | 现有相关 API 回归通过 |
| 参数提示、重命名、代码操作安全门 | 43 | 0 | 0 | 现有工具基础回归通过；不代表新语法或实际客户端 UI 已验收 |
| 集合展开/实参展开拒绝与 Lambda 解析 | 42 | 0 | 0 | 现有解析契约通过；不代表完整类型推断已验收 |

共 156 项通过。LanguageServer 构建有一条既有 xUnit2013 集合长度断言警告，无测试失败，未修改无关代码。未运行默认七项目全量门禁、性能档或未来语法的四级验收。命名元组名称跨模式结论来自源码路径核对，未在本次另做完整运行矩阵。

文档核验：五份文档本地链接目标存在，`git diff --check -- changes/2026-12-16-第二至第四阶段语言演进` 通过；回滚边界和清单只撤回新增能力，不撤已有入口。

## 8. 2026-12-17 plan 2.0 只读基线冻结

范围：只执行 plan 2.0，不改运行时、产品代码或测试源；基线为 `master` 的 `151461bf1c920d0d391121d15c992beef04eaa28`，创建证据前工作树干净、无不明写入。完整冲突台账、原行为、处理建议和源码坐标见同目录 [`2.0-conflict-ledger.md`](2.0-conflict-ledger.md)。

### 8.1 定向回归与覆盖

命令均在仓库根、Release 配置执行；当前产物已构建时可加 `--no-build`。实际输出保存在 `evidence/2.0-*.txt`。

| 范围（过滤器见下方命令） | 结果 | 证据 |
|---|---:|---|
| Parser 差分、模式、复合赋值/安全索引、LINQ、表达式体、构造器 | 96 通过，0 失败，0 跳过（611 ms） | `evidence/2.0-parser-tests.txt` |
| 单独 Parser 差分（`ParserDifferentialTests`） | 8 通过；冻结 132 份语料、108 成功/19701 token、24 失败，baseline `670bab13` | `evidence/2.0-parser-differential.txt` |
| Conformance 文件桥、弃元/删除、场景清单、Thread 实例方法 | 244 通过，0 失败，0 跳过（33 s） | `evidence/2.0-conformance-tests.txt` |
| Backends token 编号与字节码序列化 | 67 通过，0 失败，0 跳过（171 ms） | `evidence/2.0-backends-serialization-tests.txt` |
| Runtime 异步序列（`AsyncSequenceRuntimeTests`） | 16 通过，0 失败，0 跳过（2 s） | `evidence/2.0-runtime-async-tests.txt` |
| Conformance Task 实例方法（`ApiTaskInstanceConformanceTests`） | 9 通过，0 失败，0 跳过（220 ms） | `evidence/2.0-task-conformance-tests.txt` |

```sh
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter 'FullyQualifiedName~ParserDifferentialTests|FullyQualifiedName~IfPatternParserTests|FullyQualifiedName~CompoundAssignmentAndSafeIndexParserTests|FullyQualifiedName~LinqBasicParsingTests|FullyQualifiedName~LinqAdvancedParsingTests|FullyQualifiedName~LinqClauseSharingCharacterizationTests|FullyQualifiedName~ExpressionFunctionBodyTests|FullyQualifiedName~ConstructorsTests'
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter 'FullyQualifiedName~ParserDifferentialTests'
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter 'FullyQualifiedName~FileConformanceBridgeTests|FullyQualifiedName~DiscardAndDeleteTests|FullyQualifiedName~ScenarioInventoryTests|FullyQualifiedName~ApiThreadInstanceConformanceTests'
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter 'FullyQualifiedName~TokenEnumCompatibilityTests|FullyQualifiedName~VMBytecodeSerializationTests|FullyQualifiedName~BytecodeFileTests'
dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --filter 'FullyQualifiedName~AsyncSequenceRuntimeTests'
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter 'FullyQualifiedName~ApiTaskInstanceConformanceTests'
```

### 8.2 合成样本四级顺序实测

样本位于 `tests/TestFiles/Conformance/baseline_2_0/` 并已在 manifest 登记；按 `-s → -f → -il → -vm` 顺序执行，前级非零立即停止该项，完整输出见 `evidence/2.0-synthetic-probes.txt`。

| 样本 | 覆盖 | 结果 |
|---|---|---|
| `seq_baseline.old8` | `AsLazy().Where().Select().ToList()` | 四入口退出 0，`SEQ_BASELINE_OK` |
| `async_seq_baseline.old8` | `AsAsync().ParallelMap(...).ToListAsync()` | 四入口退出 0，`ASYNC_SEQ_BASELINE_OK` |
| `writable_target.old8` | `??<`、`+<`、索引写回及一次求值 | 四入口退出 0，`WRITABLE_TARGET_OK` |
| `pattern_binding.old8` | 对象结构模式、`and` 守卫、类型绑定 | 四入口退出 0，`TYPE_BIND_OK`、`PATTERN_BINDING_OK` |
| `linq_let.old8` | LINQ `let` 子句 | 四入口退出 0，`[16, 25]`、`LINQ_LET_BASELINE_OK` |
| `discard_baseline.old8` | 独立 `_` 赋值弃元与副作用 | 四入口退出 0，`DISCARD_BASELINE_OK` |
| `default_dynamic.old8` | 未注解动态参数/返回值 | 四入口退出 0，`41/text/5/ab`、`DEFAULT_DYNAMIC_OK` |
| `discard_read_error.old8` | `_ <- 1` 后 `PrintLine(_)` 诊断 | `-s` 退出 0；`-f` 退出 1，`NAME_ERROR 名称 '_' 未定义`，位置 `2:11`；停于 `-f` |

复现：
```sh
APP=apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll
for sample in seq_baseline async_seq_baseline writable_target pattern_binding linq_let discard_baseline default_dynamic; do
  for mode in -s -f -il -vm; do
    dotnet "$APP" "$mode" "tests/TestFiles/Conformance/baseline_2_0/$sample.old8" || { echo "STOP $sample $mode"; exit 1; }
  done
done
dotnet "$APP" -s tests/TestFiles/Conformance/baseline_2_0/discard_read_error.old8 || exit 1
dotnet "$APP" -f tests/TestFiles/Conformance/baseline_2_0/discard_read_error.old8; echo "EXIT=$?"
```

### 8.3 复核发现与决定

- B1–B6 的复用边界与 design §0 一致：`const` 复用、`required`/`record`/`get`/`set`/`init`/`value` 不是全局关键字、`with`/`let` 保持既有 mixin/LINQ 语义、命名/混合元组和字面量展开不收紧、既有集合/字典方法别名不新增、时间旧 API 不变。
- B7 需要修订“Task 超时/重试完全未实现”的表述：解释器在 `InterpreterVisitor.Expressions.cs:336-347` 对 Task 的 `Retry` 有特判，`TaskLangValue.cs:573,592` 有未注册的 C# `WithTimeout`/`RetryTask`，而语言可见的 `WithTimeout/Retry` 注册属于 Thread；IL 测试还明确了 `spawn(f).Retry(n)` 写法。2.7 必须把该分支作为旧行为冻结并设计消歧，不静默改变旧 `Retry`。
- 序列化冻结：token 数值锚点与 `migration_baseline.o8c`（314 字节，SHA-256 `a4acdace66a486c0c4388defa252ea78a196e7917c1481ad2d8dfddde2209f79`）、`exception_baseline.o8c`（929 字节，SHA-256 `f78257232acb93a1ff453e2a5daad35d00692c6bc01c0123263f801ed1bd1b4c`）保持不变。
- CLI 面（`evidence/2.0-cli-surface.txt`）没有 `check` 或 `--type-check`，只有 `--no-type-check`/`--no-type-inference`/`--type-inference-debug`；VM/字节码默认检查为 true，`TypeInferenceConfig` 默认动态回退为 true；未发现 `#!typecheck` 或现有三级配置。C4 只能增量映射旧开关，保持默认不拒绝旧脚本。
- 模板只发现合法参数名 `value`（`templates/gui/content/src/counter.old8:1-2`）以及字符串/文件名中的 `with`，未发现候选关键字/类型名冲突；稳定模板不提前采用实验语法。
- 旧判断中 `discard_property_read_error` 的 parser 拒绝位置（第 7 行 12 列）与 `linq_let` 的 `Let 6 29` 等均由现有 golden 冻结；`discard_read_error.old8` 的 parse 成功、解释期 `2:11` 名称错误是原行为，2.0 不修正。

### 8.4 未执行与缺口

- 未运行默认七项目全量门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`、性能档、LanguageServer、Integration/Architecture、模板生成/CLI 写文件测试；本次结果为定向回归和合成样本，不代表上述门禁通过。
- 方案一交接 task 仍标注等待独立只读复审；本次仅核对交接能力，不审核方案一，也不修改其文件。
- 2.0 未改任何运行时/产品代码/测试源，不推进 2.1 及以后；未切换模型/分支、未建工作树、未提交或推送、未调用其他代理。

## 9. 2026-12-17 第二阶段连续开发检查点实测

### 9.1 命令与结果（Release 构建后 --no-build）

- `dotnet build Old8Lang.slnx --nologo -v q`：构建成功（0 Error；仅既有测试分析器警告）。
- B1/B2 基础样例（`/tmp/b2.old8`、`/tmp/b2req2.old8` 对应语法）在 `-f/-il/-vm` 通过：属性初始化器默认值、显式初始化、required 缺项报 `缺少必填属性 'host'`、init-only 构造外写入报错。
- B4 命名元组 `/tmp/tup.old8`：`-f` 输出 `alice / 18 / alice:18 / (name: "alice", age: 18)`；`-il` 与 `-vm` 输出 `alice / 18 / alice:18` 并成功位置解构，函数 `-> tuple` 返回名称跨模式保持；仅打印形态尚未统一为带名格式。
- B4 实参展开 `/tmp/spread2.old8`：`-s` 通过；`-f` 输出 `6`、`10`（`Add(1, ...args)`、`Add(1, ...xs)`），重复绑定命名参数按既有 `ARGUMENT_ERROR` 拒绝；`-il/-vm` 尚未实现，停在 IL（已知缺口）。
- B5 `/tmp/b5b.old8`：`-f/-il/-vm` 均输出排序结果 `["a", "c", "b"]` 与 `SelectNotNull` 结果；IL 首个 `ToDictionary(...).ToStr()` 行缺失，待定位为打印适配问题；`ToLookup` 输出 `{1: [3, 1], 0: [2]}`。

### 9.2 明确未完成/未运行

- B3、B6、B7 未实现；B5 还缺 OfType、Random/Shuffle 与边界/错误契约；B4 IL/VM 实参展开待补；正式 `.old8` 语料尚未迁入 `tests/TestFiles` 与 manifest。
- 默认七项目门禁、专项测试、Conformance 桥接与文档同步尚未运行/完成；本轮不声明阶段二完成。

## 10. 2026-12-17 第二阶段连续开发检查点（B7 实测，覆盖 §9.2 的过期状态）

### 10.1 覆盖与实测结果

- 构建：`dotnet build Old8Lang.slnx --nologo -v q` → 0 Error，0 Warning（当前增量构建输出）。
- B7 核心探针 `/tmp/b7full2.old8`（命名参数重试、谓词拒绝、耗尽、attempts=1 不等待最后一次 delay、谓词异常、外部取消、已完成优先、0/15ms 超时、负值拒绝、正常延迟）在 `-f`、`-il`、`-vm` 输出一致（仅谓词异常文本 ANSI 颜色不同，类型与错误码一致）：
  - `r1=3/count=3`、`never=ValueError/count2=1`、`pred=ValueError`、`exhaust=ValueError/count2=3`、`attempts1=ValueError`、`predErr=CustomError`、`cancel=OperationCancelledError`、`completed=5`、`timeout0=TimeoutError`、`timeout15=TimeoutError`、`neg=ArgumentError`、`delayok=ok`。
- B7 边界探针 `/tmp/b7rest_cross.old8`（using+CancelAfter 延迟中取消、工厂自取消且不触发谓词、TimeSpan 超时/负值/类型错误、已完成优先、超时后迟到故障观察、参数校验、位置参数与 TimeSpan delay）三端输出完全一致：
  - `cancel-delay=OperationCancelledError/OPERATION_CANCELLED_ERROR/1`、`using-after=1`、`self=OperationCancelledError/1/0`、`ts-timeout=TimeoutError`、`ts-neg=ArgumentError`、`ts-bad=TypeError`、`ts-ok=ok`、`completed0=9`、`late-timeout=TimeoutError`、`late-observed=ok`、`bad-attempts=ArgumentError`、`bad-delay=ArgumentError`、`bad-pred=ArgumentError`、`bad-factory=TypeError`、`bad-token=TypeError`、`positional=2/2`。
- 旧行为：`/tmp/b7legacy.old8` 在解释器 `-f` 输出 `legacy-retry=77/2`，保留 `flaky().Retry(n, delay)` 特判；IL/VM 对旧任务 `.Retry` 原本即不支持（编译/运行时方法未找到），未将其误报为本次回归，Thread.Retry/WithTimeout 旧入口未改动。
- 修复记录：Task.Retry 返回的 TaskLangValue 不再携带原取消令牌，避免 await 入口预检查先抛宿主 `OperationCanceledException`，使三端统一由重试任务抛出 `OperationCancelledError`；VM 将 null 谓词识别为 `ArgumentError`，与解释器/IL 一致。

### 10.2 当前状态与待补

- B7 已实现且三端合成探针通过；待补正式 `tests/TestFiles` 四层语料、Conformance manifest/resource-index、API/MODE_SUPPORT/CHANGELOG/Grammar 文档。
- B6 时间值核心已在工作树实现（`TimeValues.cs`、`libs/Old8LangLib/Time.cs` 修改），尚未完成本检查点的三端完整实测、正式语料与文档。
- B1/B2 基础属性/初始化器/required、B4 命名元组部分、B5 大部分查询与排序、B4 实参展开解释器分支仍按 §9 与 task.md 的待补项推进；B3 记录、2.8 端到端、默认七项目门禁与专项仍未完成。

## 11. 2026-12-17 B6 时间值三端探针实测

Release 构建后以 `-s/-f/-il/-vm` 顺序运行 B6 探针（覆盖 `DateTime`/`TimeSpan` 核心与边界）：三端退出码均为 0 且输出一致（参数已覆盖固定时钟、纯日期、本地/UTC 模式、闰年与月末钳制、加法/乘法/除法、负时长、时区转换、`TryParse` 无偏移拒绝、`DateTime.SetClock/ClearClock`、`Time.GetTimeInTimeZone` 及旧字符串 API 适配器）：

`month=2024-02-29T23:30:00-05:00`、`leapY=2025-02-28T00:00:00+00:00`、`yearclamp=2028-02-29T00:00:00+00:00`、`negdur=90`、`mul=12500`、`div=2500`、`dateonly=2024/4/1/0`、`localh=8`、`utc=+00:00`、`nooffset=err`、`tryno=false/true`、`tryutc=true/+00:00`、`clocknow=2024-06-15T12:00:00+08:00`、`clocktoday=2024-06-15T00:00:00+08:00`、`cleared=true`、`tz=2024-01-01T08:00:00+08:00`、`tzutc=2024-01-01T00:00:00+00:00`、`adaptfmt=2024-01-01 08:00 +08:00`、`adaptzone=2024-01-01 08:00 +08:00`、`oldstr=true/true`、`B6_OK`。

另验证库侧 `Time.ConvertTimeBetweenTimeZones(DateTime,...)` 对不存在的 DST 本地时间与重复歧义时间直接抛 `ArgumentException`（不猜测）；`Time` 旧字符串返回方法保持签名与语义。待补：本地模式歧义/DST 拒绝复核、正式 `tests/TestFiles` 四层语料与 Conformance manifest、API/MODE_SUPPORT/CHANGELOG/Grammar/EBNF 文档。

## 12. 2026-12-17 连续开发检查点（B1–B7 三端与正式语料已推进）

### 12.1 已完成/三端已通过

- **xUnit 边界回归**：新增 `tests/Old8Lang.Tests.Backends/Stage2/Stage2SemanticsTests.cs` 共 9 项（B1 属性组合/init 逃逸、B2 required 与 setter 顺序、B3 record 身份/字典键/JSON/解构、B4 命名元组/展开一次求值/params、B5 稳定排序/Take(0)/空源/受控随机、B6 固定时钟清理/月末钳制/偏移解析、B7 Retry/Timeout/旧 Thread 回归、2.0 字节码往返），Release 下 9/9 通过。
- **产品修复**：`DotOperatorILHelper.cs` 对 IL 计算/只读属性写入改为抛 `FieldNotDeclaredError`，与解释/VM 对齐。
- **Parser 语料**：新增 8 个 `tests/TestFiles/Parser/Syntax/stage2_*.old8`，差分清单更新为 140 文件 / 111 成功 / 20201 token / 29 失败；`ParserRecordDumper` 过滤空的 `NamedArgs`，旧 132 份 golden 无漂移。
- **正式后端语料**：三模式 `Backends/{Interpreter,Compiler,VirtualMachine}/` 各新增 `stage2_language_features.old8`（B1–B7 综合正例，三端输出 `stage2 language features PASS`）与 `stage2_required_missing_error.old8`、`stage2_computed_write_error.old8`（三端均以 `INVALID_OPERATION_ERROR` / `FIELD_NOT_DECLARED_ERROR` 退出 1）。
- **Conformance**：`tests/TestFiles/Conformance/stage_2/` 现有 b1–b7 与 `e2e_service.old8` 已登记 manifest，B1–B7 与端到端基本流程三端通过。
- **文档（进行中）**：已更新 `Docs/Old8Lang.ebnf`、`Old8Lang_Grammar.md`、`API_REFERENCE.md` 的 B1–B7 语法/API 条目；`MODE_SUPPORT.md`、`CHANGELOG.md` 待补。

### 12.2 待补

- 刷新 resource index / scenario catalog / layout 检查。
- `MODE_SUPPORT.md` 实测行、`CHANGELOG.md` 精简变更记录。
- 2.8 显式注解端到端样例与模板/三模式/开发工具联验。
- 专项复跑（Parser 差分、Stage2 xUnit、Conformance stage_2、字节码旧格式/版本拒绝、模板/CLI、Architecture）与最终默认七项目门禁。
- `task.md`、`2.0-conflict-ledger.md`、`changes/Todo.md` 收尾更新。

## 13. 2026-12-17 第二阶段最终专项与默认七项目门禁

本节覆盖上述过期检查点；Parser 最终计数为 140 文件 / 111 成功 / 20196 token / 29 失败（移除复合赋值临时名不稳定行后更新）。

### 13.1 专项复跑（Release 构建通过，0 Warning / 0 Error）

- `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~ParserDifferentialTests"`：8 通过，0 失败；旧 132 份 golden 无漂移，新增 8 份 stage2 golden 与 manifest 一致。
- `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Stage2SemanticsTests"`：9 通过，0 失败。
- Conformance `ScenarioInventoryTests|FileConformanceBridgeTests`：210 通过，0 失败。
- Backends `VMBytecodeSerializationTests|BytecodeFileTests|TokenEnumCompatibilityTests`：67 通过，0 失败（旧 1.2 读写兼容、2.0 往返、未知版本拒绝）。
- Integration `Old8Lang.Tests.Architecture`：74 通过，0 失败。
- Integration `TemplateCoreAndValidationTests|NewCommandCliTests|WebApiTemplateEndToEndTests`：25 通过，0 失败。
- `python3 tests/Tools/refresh_resource_index.py --check`：通过（1387 文件）；`python3 tests/Tools/check_layout.py`：通过。
- 正式三端语料 `Backends/{Interpreter,Compiler,VirtualMachine}/stage2_language_features.old8` 输出一致，两个失败语料三端按 `INVALID_OPERATION_ERROR` / `FIELD_NOT_DECLARED_ERROR` 退出 1；`Conformance/stage_2/` 的 b1–b7、`e2e_service.old8` 已登记 manifest。

### 13.2 默认七项目门禁

命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
结果：`gate=pr` 退出码 0，构建 0 Warning / 0 Error；七项目合计 6886 项，通过 6884、失败 0、跳过 2、knownFailure 0、unregisteredFailure 0。

| 项目 | 总数 | 通过 | 失败 | 跳过 |
|---|---:|---:|---:|---:|
| Parser | 1254 | 1254 | 0 | 0 |
| Conformance | 1239 | 1239 | 0 | 0 |
| Runtime | 323 | 323 | 0 | 0 |
| Backends | 2721 | 2719 | 0 | 2 |
| Libraries | 170 | 170 | 0 | 0 |
| LanguageServer | 720 | 720 | 0 | 0 |
| Integration | 459 | 459 | 0 | 0 |

### 13.3 文档、边界与缺口

- 已同步 `Docs/Old8Lang.ebnf`、`Old8Lang_Grammar.md`、`API_REFERENCE.md`、`MODE_SUPPORT.md`、`CHANGELOG.md`；冲突与旧行为台账见 `2.0-conflict-ledger.md` §9。
- 已知非阻塞遗留记入 `changes/Todo.md`（Parser 复合赋值临时名进程级计数器导致 AST golden 不稳定）；独立对象初始化器语句限制已由本轮修复移除，对应 Todo 项已清理。
- 未进入第三/第四阶段或 VM 提速；未修改稳定模板；未切换模型/分支、未建工作树、未提交推送、未调用其他代理。方案一及 2.1 以后未审核或推进。

## 14. 2026-12-17 第二阶段审核修复与关键字迁移实测

本节覆盖 `evidence/codex-agy-review-1.txt` 全部 P0/P1/P2 项、`keyword-audit.md` 迁移落地与 `init` 专项。测试顺序均为 Parser → 解释 → IL → VM；专项命令在仓库根 Release 执行。

### 14.1 审核问题核销

| 项 | 处理结果 | 坐标与复现 | 结果 |
|---|---|---|---|
| P0-1 字节码 2.0 含类兼容 | 写入版本升为 2.1；`ReadFrom` 按版本区分 1.2/2.0/2.1，2.0 不读 `IsRecord/RecordFields`；未知版本拒绝并给重建指引；新增真实 2.0 含类 fixture | `Old8Lang.Runtime/Bytecode/BytecodeFile.cs`、`ClassMetadata.cs`；`tests/TestFiles/Backends/VirtualMachine/bytecode/legacy_class_v20.o8c`；`VMBytecodeSerializationTests.LegacyClass_LoadsFrozenVersion20BytecodeAndExecutes`、`BytecodeReader_RejectsUnknownVersions`、`Stage2_NamedTupleAndSpread_SurviveVersion21BytecodeRoundTrip` | 序列化专项 68 通过，门禁 Backends 通过 |
| P0-2 时钟隔离/非 +08/Today 跨日 | 固定时钟改为 `AsyncLocal<DateTimeOffset?>`，保留显式偏移；`Today` 先按偏移取日期；异步上下文与异常路径清理有确定性回归 | `Old8Lang.Runtime/AST/Expression/Value/Time/TimeValues.cs`；`Stage2ReviewRegressionTests.Review_TimestampTicksDivisionAndTodayOffsets`、`Review_FixedClock_FlowAcrossAsyncTask_AndClearFromErrorPath` | `TZ=UTC` 下回归通过；`TZ=UTC FileConformanceBridgeTests` 209 通过 |
| P0-3 时间戳/Ticks/除零 | `UnixTimeMilliseconds`/`Ticks` 改用双精度表示，不做 int 截断；`TimeSpan / 0` 抛 `ZeroDivisionError`（错误码 `ZERO_DIVISION_ERROR`） | `TimeValues.cs`；`Stage2ReviewRegressionTests.Review_TimestampTicksDivisionAndTodayOffsets` | 三端输出 `1704067200000 / 3000000000 / div=ZeroDivisionError` |
| P1-4 属性与 required | getter 访问器权限保存并合并（private getter 被拒绝）；普通 `required` 字段参与缺项检查，显式初值/默认属性初值视为满足；拒绝 private/static/计算属性与无 public set/init 的 required；setter `=>` 按语句解析；独立/空/泛型初始化器与旧函数声明消歧修复 | `ClassParser.cs`、`StatementParser.SimpleStatements.cs`、`StatementParser.Main.cs`、`PrimaryParser.InstantiationAndSlice.cs`、`GenericInstanceExpressionRuntimeExtensions.cs`；`Stage2ReviewRegressionTests.Review_RequiredPlainFieldDefaultPropertySetterArrowAndGenericInitializer`、`Review_PrivateGetter_EmptyAndStandaloneInitializers`、`Review_MissingPlainRequiredField_AndExplicitInitialSatisfiesRequired`；`Stage2SyntaxTests.RequiredLegality_IsRejected` | Parser 33 通过；Backends 7 通过；三端一致（IL 私有访问为编译期异常，见 §14.4） |
| P1-5 展开与重复命名元组 | 命名参数后的展开在解析期拒绝；`NamedTupleValue`/`TupleElementStore` 按逆序查找 last-wins 对齐解释器 | `FunctionParser.cs`、`NamedTupleValue.cs`、`TupleElementStore.cs`；`Stage2SyntaxTests.SpreadAfterNamedArgument_IsRejected`；`Stage2ReviewRegressionTests.DuplicateNamedTuple_LastWins_AcrossModes` | 解析报含“命名参数之后”的 SyntaxError；三端输出 `2` |
| P1-6 虚构 API 与 2.8 样例 | 文档删除不存在的 `JsonSerializeRecord`，保留 `JsonDeserializeRecord`；`e2e_service.old8` 补齐三名用户（17/18/21，输入 Zoe/Alice）、`OrderByDescending(score).ThenBy(name)`、缺失 host、两次失败后成功、显式 Lambda 注解与输出顺序 `2:Alice`/`1:Zoe` | `Docs/API_REFERENCE.md`、`Docs/CHANGELOG.md`、`tests/TestFiles/Conformance/stage_2/e2e_service.old8` 及 `manifest.json` | `FileConformanceBridgeTests` 209 通过 |
| P1-7 随机源与可收集引用 | `LazySequenceRandom` 默认改用 `Random.Shared`，受控源改为 `AsyncLocal` 作用域；`RecordRuntime.IlRecords` 改用 `ConditionalWeakTable<Type, RecordTypeInfo>` 加锁注册 | `LazySequenceRandom.cs`、`RecordRuntime.cs`；`Stage2SemanticsTests.B5_LazySequence_StableKeys_TakeZero_EmptySource_AndControlledRandomSource`（受控源及越界/作用域） | Backends 门禁通过；无全局随机状态 |
| P2-8 `=>` 撤回 | 普通函数 `func ... =>` 与抽象方法 `=>` 均拒绝，保留方案一 `->` 表达式体与属性访问器 `=>`；抽象方法提示仅支持 `->` | `FunctionParser.cs`、`ClassParser.cs`；`Stage2SyntaxTests.OrdinaryFunction_FatArrow_IsRejected`、`AbstractMethod_FatArrow_IsRejectedWithArrowGuidance`、`Phase1ExpressionBody_StillParses`；`ContextualKeywordRegistryTests` 新增两项回归 | Parser 33 通过 |
| P2-9 台账/Catalog/尾空白 | 修正 test/task/ledger/Todo 断链与过期“独立初始化器”待办；新增 syntax 5 条、api 60 条并重生成 scenario catalog；删除解释器尾空白行 | `tests/Catalog/{syntax,api,scenario}-catalog.json`；`Old8Lang.Interpreter/Visitors/InterpreterVisitor.Expressions.cs`；`changes/Todo.md` | `git diff --check` 通过；scenario `mappingRate=0.9041`、`uncoveredScenarios=0`；`refresh_resource_index --check`、`check_layout.py` 通过 |

### 14.2 关键字统一迁移与 init 专项

- **登记身份**：`ContextualKeywordType` 固定 `Record=0..Dsl=6`、空位 7、`Cdecl=8/StdCall=9/WinApi=10`；删除 `Function` 未移动任何既有值；`LangTokenType` 数值未动；Token 仍为 `Identifier` + `ContextualKeyword`。
- **Parser 分派**：`record/required/get/set/init/nameof/dsl/cdecl/stdcall/winapi` 全部经 `ContextualKeywordRegistry` 身份判断；`from` 使用 `LangTokenType.From`；类内 `function` 仅诊断提示，不入 Registry/补全/高亮。
- **init 冻结结论**：`func init(...)`、省略 `func` 的 `init(...)`、`constructor` 继续既有构造协议，不重命名；属性块内 `init;`/`init { ... }`/`init => ...` 为访问器，按位置区分；同一类可共存构造 `init` 与 `init` 访问器；普通变量/参数/成员同名绑定保持。三模式回归 `Stage2ReviewRegressionTests.KeywordMigration_InitDualUse_GenericInitOnlyProperty_AndSameNameBindings` 输出 `9\n0/2\n42/4\n5\n`。
- **编辑器/兼容**：`ContextualKeywordLanguageServerTests`（补全不含 function、语义 token、同名 rename）3 通过；`TokenEnumCompatibilityTests` 等序列化专项 68 通过；Parser 差分 140 文件/111 成功/20196 token/29 失败保持。

### 14.3 最终专项与默认七项目门禁

| 命令/过滤器 | 结果 |
|---|---|
| `TZ=UTC dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~Stage2ReviewRegressionTests"` | 7 通过，0 失败 |
| `TZ=UTC dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~Stage2SemanticsTests.B6_TimeValues"` | 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter "FullyQualifiedName~Stage2SyntaxTests|FullyQualifiedName~ContextualKeywordRegistryTests"` | 33 通过，0 失败 |
| `TZ=UTC dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~FileConformanceBridgeTests"` | 209 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~VMBytecodeSerializationTests|FullyQualifiedName~BytecodeFileTests|FullyQualifiedName~TokenEnumCompatibilityTests"` | 68 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~ContextualKeywordLanguageServerTests"` | 3 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ScenarioInventoryTests"` + `python3 tests/Tools/update_scenario_catalog.py` | 1 通过；`entries=925, declarationEntries=147, executableCases=658, mappingRate=0.9041, uncoveredScenarios=0` |
| `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py` | 通过（1389 文件）；布局通过 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 20261217T141539Z-5eeb6d21：构建 0 Warning / 0 Error，`EXIT=0`；七项目合计 6930 项，通过 6928、失败 0、跳过 2（Backends）、knownFailure 0、unregisteredFailure 0；分项通过数 Parser 1287、Conformance 1239、Runtime 323、Backends 2727/2729、Libraries 170、LanguageServer 723、Integration 459 |
| `git diff --check` | 通过（无尾空白） |

说明：前一次门禁（20261217T141142Z-ceb18268）仅 `RealLanguageServerProcess_HandlesFullClientLifecycleOverStdio` 在连续 `didChange` 后收到非空旧诊断而失败；该用例单独复跑通过，随后完整门禁复跑 LanguageServer 723/723 通过，未改该用例或服务代码。

### 14.4 差异、遗留与待 Codex 决策

- **IL 私有访问阶段差异**：Interpreter/VM 在运行期抛 `AccessViolationError` 并可被语言 `try/catch` 捕获；IL 在编译期由 `DotOperatorILHelper.EnsureSyntheticAccessorAccessible` 抛 `AccessViolationError`，不能由语言 `try/catch` 捕获。权限本身已拒绝，保留既有编译期口径，交复审确认是否需要统一。
- **OfType 形态**：按 design 仅保留实例链式 `.OfType<T>()`（及 `.AsLazy()` 惰性链），不存在全局 `OfType(source, typeName)`/`LazySequenceGlobalFunctions` 入口；§16 P1-1 已删除虚构 Catalog 条目，不新增全局 API。
- **init 产品歧义**：既有构造 `init` 的默认参数、继承时基类 `init` 自动调用、`constructor` 别名在 IL/VM 的实际支持范围未由本轮规格定义，本轮不擅改、不重命名，交 Codex 决定是否另立语义；本轮仅冻结并回归构造/访问器共存、泛型 init-only、继承同名及普通同名绑定。
- **非阻塞既有项**：Parser 复合赋值临时名进程级计数器仍记 `changes/Todo.md`；不在本阶段修复。
- **范围**：仅本地 `master` 工作树、未提交/推送/切分支/建工作树、未调用其他代理、未审核或推进 2.1 及以后及第三/第四阶段。

## 15. 2026-12-17 正式保留关键字迁移实测（覆盖 §14.2 的 record/required 旧上下文分类）

用户更新产品决定：`record`、`required` 正式保留，取消两词普通同名 `Identifier` 兼容。本节覆盖 §14.2 中 `record/required` 的旧上下文身份描述，以及 §13/§14 的 20196 token 历史计数；`get/set/init/nameof/dsl`、调用约定、`init` 旧构造/访问器共存、`function` 仅诊断/类型名与普通同名兼容保持不变。

### 15.1 实现与契约

| 项 | 结果 | 坐标 |
|---|---|---|
| 正式关键字登记 | `KeywordType` 追加 `Record`、`Required`（共 71 个）；`LangTokenType` 在 `FatArrow=133` 后追加 `Record=134`、`Required=135`，既有 0–133 编号不变；词法统一生成专用 Token | `Old8Lang.Core/LangParser/LangTokenType.cs`、`LangToken.cs` |
| 上下文机制移除 | `ContextualKeywordType` 删除 `Record/Required`，保留 `Get=2`、`Set=3`、`Init=4`、`Nameof=5`、`Dsl=6`、`Cdecl=8`、`StdCall=9`、`WinApi=10` 及 0/1 空位；`ContextualKeywordRegistry` 仅登记 8 个剩余上下文词，`TryGet("record"/"required")` 为 false | `Old8Lang.Core/LangParser/{LangTokenType,ContextualKeywordRegistry}.cs` |
| Parser 分派 | 仅按专用 `LangTokenType.Record` 进入 `ParseRecordDeclaration`，仅按 `LangTokenType.Required` 接受成员修饰符；变量/参数/成员/函数名/record 字段及引用位置自然以 `SyntaxError` 拒绝 | `StatementParser.Main.cs:347-351`、`ClassParser.cs` |
| 词边界/隔离/无转义 | `recordx`、`record_1`、`_record`、`record1`、`myrecord`、`requiredValue`、`Record`、`REQUIRED` 等非完整/大小写变体仍为普通 Identifier 且上下文身份为 null；字符串、注释、raw/插值字符串内不标记；`\record`/`\required` 抛“无法识别的字符”，不引入转义语法 | `tests/Old8Lang.Tests.Parser/Lexing/ContextualKeywordRegistryTests.cs` |
| LSP 同步 | 补全将 `record/required` 列为全局关键字而非上下文关键字；语义高亮为 Keyword；rename 拒绝两词作为新名；其余上下文词仍可补全/rename | `Old8Lang.LanguageServer/Handlers/{CompletionHandler,SemanticTokensHandler,RenameHandler}.cs`、`ChangeSignatureAnalyzer.cs`；`ContextualKeywordLanguageServerTests`、`CompletionHandler_KeywordsTests` |
| 语法/文档同步 | Grammar/EBNF 保留字清单与 `KeywordType` 均为 71 项且一致；`record`/`required` 列入 KEYWORDS，注明专用 Token/无转义；MODE_SUPPORT/CHANGELOG 同步 | `Docs/Old8Lang_Grammar.md`、`Docs/Old8Lang.ebnf`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md` |
| 差分/Catalog | 重新生成 140 文件 / 111 成功 / 20204 token / 29 失败；`stage2_properties_required_syntax` golden 的 `required` 为 `Required` token，`stage2_records_syntax` 的 `record` 为 `Record` token；`ParserCorpusCatalog`/manifest/records、syntax/scenario Catalog 与 resource-index 同步 | `tests/TestFiles/Parser/Differential/*`、`tests/Old8Lang.Tests.Parser/Infrastructure/ParserCorpusCatalog.cs`、`tests/Catalog/*.json`、`tests/TestFiles/resource-index.json` |
| 序列化兼容 | 字节码写版本保持 2.1，`BytecodeFile.ReadFrom` 仍兼容 1.2/2.0 只读与未知版本拒绝；Token 数值锚点与追加顺序回归通过 | `Old8Lang.Runtime/Bytecode/BytecodeFile.cs`；`TokenEnumCompatibilityTests`、`BytecodeFileTests`、`VMBytecodeSerializationTests` |

### 15.2 受影响旧代码坐标

基线 151461bf 或迁移前工作树中使用 `record`/`required` 作普通名称的代码已改为普通名称：

| 旧坐标 | 原标识符 | 处理 |
|---|---|---|
| `Old8Lang.Benchmarks/Tools/ClosureAppBenchmarkRunner.cs:356,367` | 方法 `record` / 调用 `sink.record` | `accumulate` |
| `tests/Old8Lang.Tests.Backends/Compiler/Functions/MultiClosureSharedCaptureTests.cs:265,276` | 方法 `record` / 调用 `sink.record` | `accumulate` |
| `tests/Old8Lang.Tests.Backends/Compiler/Collections/Advanced/NativeCollectionMethodBridgeTests.cs:542-543` | 局部变量 `record` | `payload` |
| `tests/Old8Lang.Tests.Conformance/Language/Classes/ClassesConformanceTests.cs:1088-1089` | 参数 `record` | `item` |
| `tests/Old8Lang.Tests.Parser/Types/NullableGenericsParserTests.cs:91,95,100,180,349,350` | 字段/参数 `required` | `requiredValue` |
| `tests/TestFiles/Parser/Syntax/generic_nullable_types.old8:34,38`、`tests/TestFiles/Backends/Interpreter/generic_nullable_runtime.old8:52,56,61,72` | 字段/成员/输出标签 `required` | `requiredValue`（同步 golden/期望输出） |
| `tests/TestFiles/Backends/Compiler/MultiClosureSharedCaptureTest.old8:8,67` | 方法 `record` / 调用 `sink.record` | `accumulate` |
| `Docs/Old8Lang_Grammar.md:2055,2059` | 示例字段 `required` / `this.required` | `requiredValue` / `this.requiredValue` |

迁移前新增的第二阶段回归/语料也已去掉两词同名绑定：`Stage2ReviewRegressionTests` 的同名绑定断言仅保留 `get/set/init/dsl/function/nameof`；`stage2_properties_required_syntax.old8` 保留 `required` 修饰符及 `init`/`get`/`set`/`value`/`dsl`/`function` 同名正例；`stage2_records_syntax.old8` 使用正式 `record` 声明。

### 15.3 命令与结果

| 命令/过滤器 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx` | 成功，0 Error（首轮全量构建 3 条既有警告：`StatementParser.Main.cs:20` CS9107、`CompilerVisitor.ExpressionsAndValues.cs:2936` CS0162、`DocumentFormattingHandlerTests.cs:311` xUnit2013；未修改相关警告源） |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter "FullyQualifiedName~ContextualKeywordRegistryTests"` | 45 通过，0 失败 |
| 同上 `--filter "FullyQualifiedName~NullableGenericsParserTests"`；`--filter "FullyQualifiedName~Stage2SyntaxTests"` | 16 通过；9 通过，均 0 失败 |
| `O8_PARSER_GOLDEN_REGEN=1 dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter "FullyQualifiedName~ParserDifferentialTests.RegenerateBaselineGoldens_WhenExplicitlyRequested"`，随后常规 `ParserDifferentialTests` | 重生成后 8 通过，0 失败；manifest 140/111/20204/29 |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release` | 1308 通过，0 失败（与复跑门禁一致） |
| `dotnet run --project apps/Old8Lang.App -- -s tests/TestFiles/Parser/Syntax/generic_nullable_types.old8`；`-s tests/TestFiles/Parser/Syntax/stage2_properties_required_syntax.old8` | 语法阶段退出码 0（已不再含旧 `required` 变量/字段） |
| `dotnet run --project apps/Old8Lang.App -- -f tests/TestFiles/Backends/Interpreter/generic_nullable_runtime.old8` | 解释阶段退出码 0，输出 `requiredValue=100` 且原断言通过 |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~Stage2ReviewRegressionTests|FullyQualifiedName~Stage2SemanticsTests"` | 16 通过，0 失败 |
| `stage2_language_features.old8` 依次 `-f`、`-il`、`-vm` | 三模式依次退出 0，均输出 `stage2 language features PASS` |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~ContextualKeywordLanguageServerTests"`；`CompletionHandler_KeywordsTests\|CompletionHandlerTests` | 5 通过；17 通过，均 0 失败 |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~MultiClosureSharedCaptureTests|FullyQualifiedName~CollectionLengthOnNativeAndDynamicReceivers_WorksInIl|FullyQualifiedName~GenericNullableIlRetainedTests"` | 10 通过，0 失败 |
| `dotnet test ...Backends... --filter "FullyQualifiedName~TokenEnumCompatibilityTests|FullyQualifiedName~BytecodeFileTests|FullyQualifiedName~VMBytecodeSerializationTests"` | 71 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ClassesConformanceTests"` | 45 通过，0 失败 |
| `dotnet test ...Conformance... --filter "FullyQualifiedName~ScenarioInventoryTests"` + `python3 tests/Tools/update_scenario_catalog.py` | 1 通过；`entries=925, declarationEntries=147, executableCases=658, mappingRate=0.9041, uncoveredScenarios=0` |
| `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py`；`git diff --check` | 资源索引通过（1389 文件）；布局通过；无尾空白 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（首轮 `20261217T144933Z-bf362420`） | `EXIT=1`：仅 Integration `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero` 失败（unregisteredFailure=1）；其余六项目全通过；单独复跑该用例 1/1 通过（128 ms） |
| 同上完整门禁复跑（`20261217T145311Z-f57c6fe9`） | `EXIT=0`；构建 0 Warning / 0 Error；七项目合计 6956 项，通过 6954、失败 0、跳过 2（Backends）、knownFailure 0、unregisteredFailure 0；分项 Parser 1308、Conformance 1239、Runtime 323、Backends 2730/2732、Libraries 170、LanguageServer 725、Integration 459 |

### 15.4 缺口与未改项

- `keyword-audit.md` 的“迁移落地结果”段尚未更新：按用户安排该文件由 Codex 当前修改，需等 Codex 通知完成后由本任务更新；本轮未编辑该文件。
- `AGENTS.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、同 change `design.md` 由 Codex 当前负责，本轮未编辑。
- 本任务仅本地 `master` 工作树，未切模型/分支、未建工作树、未提交或推送、未调用其他代理、未审核或推进 2.1 及以后。
- 首轮门禁的 `CompileChurnAcceptanceTests` 单测失败与本次关键字迁移无直接代码路径交集，独立及完整复跑均通过，未修改该测试或产品代码。

## 16. 2026-12-17 Codex/agy 联合复审 3 修复实测

本节覆盖 `evidence/codex-agy-review-3.txt` 的 6 项。保持 `record`/`required` 为正式保留关键字、其余上下文词同名兼容、`init` 旧构造/访问器双用途及 `function` 仅诊断/类型名边界不变；未新增 `constructor` 别名语义，未引入转义语法。

### 16.1 P1-1 删除 B5 虚构全局函数 API/Catalog

- 仅保留实际实现的实例链式 `.AsLazy()` 系列（含 `.OfType<T>()`）与真实全局惰性函数；删除 `LazySequenceGlobalFunctions` 虚构条目（`API-GLB-116..131` 共 16 条），未为配合错误文档新增任何全局入口。
- `tests/Catalog/api-catalog.json` 同步为 `totalEntries=842`、`GlobalFunction=99`；`scenario-catalog.json` 经 `ScenarioInventoryTests` + `python3 tests/Tools/update_scenario_catalog.py` 重生成：`entries=909, declarationEntries=131, executableCases=658, applicableScenarios=3044, coveredScenarios=2752, declaredScenarios=292, excludedDimensions=614, uncoveredScenarios=0, extraScenarios=267, mappingRate=0.9041`；确认无 `LazySequenceGlobalFunctions`、`API-GLB-116`，真实 `API-INS-401/411..426` 仍在。
- `Docs/API_REFERENCE.md`、`Docs/CHANGELOG.md` 已纠正为实例链式形态。`test.md §14.4` 旧的“保留全局 OfType”说明已同步改为仅实例形态。

### 16.2 P1-2 IL record/init 默认参数、命名重排与错误不吞

- IL 绑定路径补齐 record 主字段默认值、`init` 命名参数重排与缺省填充；参数错误按 `Old8Exception`/`ArgumentError` 显式传播，不被 `TypeBuilder` catch 吞掉。相关坐标：`Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs`、`Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs`。
- 回归：`Stage2ReviewRegressionTests.Review_RecordDefaultsNamedInitializersAndSelfConstruction_AllModes`（record `Config(host:string, port:int <- 8080)` 位置/默认/命名、record 方法内 `Config("x", port: 9)` 与 `this.b`、类 `init` 默认与命名；三端均输出 `127.0.0.1:8080\nlocalhost:9090\nh:81\n11\nx:2:3\ny:2:9\n5\n7\n`）；`Review_InitNamedArgumentErrors_RejectInAllModes`（未知/重复命名、缺少主字段、位置与命名冲突、未知类命名参数均报 `ArgumentError`）；`Review_WrongSelfArgumentCount_RejectsInAllModesWithoutSwallowingIlError`（`Self(1,2,3)` 解释器/VM 报 `ArgumentError`，IL 为 `ArgumentError` 且消息含“期望最多 1 个参数”，未被吞成 `TypeError`/静默跳过）。
- 复现：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~Stage2ReviewRegressionTests"`。

### 16.3 P1-3 VM init-only 权限改用真实构造生命周期并收口

- VM 不再按函数名 `init`/`.init` 栈帧授予写权限，改为对象构造/初始化显式生命周期守卫：`PropertyInitGuard`、`CallFrame` 的 `BeginObjectInitialization/EndObjectInitialization/AbortObjectInitializationsInRange/AbortAllObjectInitializations`，异常/`finally` 路径按初始化范围中止并清理（`Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs`、`VirtualMachine.Core.cs` 等）。
- 回归：`Stage2ReviewRegressionTests.Review_InitOnlyGuard_UsesConstructionLifecycleAndCleansFailedLeak`：顶层同名 `func init(target) { target.x <- 999 }` 对已有对象写入被拒 `InvalidOperationError`；构造后显式 `b.init(7)` 被拒 `InvalidOperationError`；构造失败泄露对象写入被拒且对象/字段未变为可写；期望输出 `top=InvalidOperationError\nexplicit=InvalidOperationError\n1\nctor=ValueError\nleak-write=InvalidOperationError\n1\n`，解释/IL/VM 一致。

### 16.4 P2-4 LSP 真实语境分类与 nameof 作用域

- `SemanticTokensHandler` 改为由 `ContextualKeywordUsageAnalyzer` 基于 AST/声明区间识别上下文关键字位置，不再靠前驱 token 猜测；覆盖多行属性访问器 `get`/`set`/`init`、声明在类内的 `func nameof` 与顶层 `nameof(...)` 作用域、`extern` 调用的 `cdecl`/`stdcall`/`winapi`；块首普通同名 `init`/`get` 与裸调用约定名不高亮。
- Parser `nameof` 识别按作用域：顶层用户 `func nameof` 遮蔽整文件，类/局部同名函数仅在声明花括号范围内遮蔽，成员访问 `.nameof(...)`/`?.nameof(...)` 不误当内建 `nameof` 表达式（`PrimaryParser.Main.cs`、`PrimaryParser.NameOf.cs`）；普通同名绑定保持。
- 回归：`ContextualKeywordLanguageServerTests` 7 通过；`NameOfExpressionTests.ParseNameOf_ClassMethodNamedNameOf_DoesNotShadowTopLevelBuiltIn`、`Review_ClassMethodNamedNameOf_KeepsTopLevelBuiltinAndMethodBinding_AllModes`（`C().nameof(3)=4` 与顶层 `nameof(v)=v` 三端一致）。

### 16.5 P2-5 恢复抽象方法重复返回类型注解拒绝

- `ClassParser.cs` 在抽象方法 `->` 返回类型位置恢复重复标注检查，`abstract func F():int -> string` 报 `SyntaxError`“抽象方法不能重复声明返回类型”，不再静默覆盖。
- 回归：`Stage2SyntaxTests.AbstractMethod_DuplicateReturnAnnotation_IsRejected`。

### 16.6 P2-6 required 边界、IL 继承链与三端组合回归

- 解析期拒绝重复 `required`（“重复的 required 修饰符”）与 `required` 用于方法；无类型注解的 `public required x` 在字段分支正确进入必填校验并生成隐藏标记，非 public、static、抽象方法返回类型滥用均按设计拒绝。
- `ObjectInitializerRuntime` 沿继承链按 `DeclaredOnly` 查找并清除/校验 `RequiredMarkerName`，修复 IL 基类私有标记在派生类型不可见导致漏验；`MODE_SUPPORT.md` 属性行补注继承链 required 校验与 IL 私有/受保护属性编译期拒绝差异。
- 回归：`Stage2SyntaxTests.Required_DuplicateModifier_IsRejected`、`RequiredLegality_OnUntypedFieldAndMethod_IsRejected`、`Required_UntypedPublicField_Parses`；`Review_InheritedRequired_BaseInitSuperAndInitializers_AllModes` 覆盖基类 required + 子类继承 `init`/`super.init()` + 初始化器满足/缺失、无类型 required 字段、默认初值、继承父 `init` 的满足/缺失组合，三端输出一致（含 `InvalidOperationError` 缺失项）。

### 16.7 专项与门禁结果（Release，按 Parser→解释→IL→VM 顺序）

| 命令/过滤器 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx -v:q` | 成功，0 Warning / 0 Error（Debug 验证）；Release 门禁构建 3 条既有警告：`StatementParser.Main.cs:20` CS9107、`CompilerVisitor.ExpressionsAndValues.cs:3056` CS0162、`DocumentFormattingHandlerTests.cs:311` xUnit2013，0 Error |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~NameOfExpressionTests|FullyQualifiedName~Stage2SyntaxTests"` | 29 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --no-build --filter "FullyQualifiedName~ParserDifferentialTests"` | 8 通过，0 失败（旧 140 文件基线无漂移） |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --filter "FullyQualifiedName~ContextualKeywordLanguageServerTests"` | 7 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Stage2ReviewRegressionTests"` | 13 通过，0 失败（覆盖 P1-2/P1-3/P2-4/P2-6 三端回归） |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~ScenarioInventoryTests"` + `python3 tests/Tools/update_scenario_catalog.py` | 1 通过；scenario `entries=909, declarationEntries=131, uncoveredScenarios=0, mappingRate=0.9041` |
| `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py`；`git diff --check` | 资源索引通过（1389 文件）；布局通过；无尾空白 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | `runId=20261217T153032Z-73fb78e4`，退出码 0；七项目合计 6971 项，通过 6969、失败 0、跳过 2（Backends）、knownFailure 0、unregisteredFailure 0；分项 Parser 1315、Conformance 1239、Runtime 323、Backends 2736/2738、Libraries 170、LanguageServer 727、Integration 459 |

上述三端回归均在测试内按解释→IL→VM 分别断言结果，未以门禁全绿替代逐项复现；临时合成样本 `/tmp/o8repro/init_bypass.old8`、`init_leak.old8`、`review_valid.old8` 与 `req_inherit.old8` 三端输出与形式回归一致。

### 16.8 边界与缺口

- `keyword-audit.md` 迁移结果段仍按约定等待 Codex 通知后更新；本轮未编辑 `AGENTS.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`design.md`、`keyword-audit.md` 四份 Codex 负责文件。
- 仅本地 `master` 工作树，未切换模型/分支、未建工作树、未提交或推送、未调用其他代理、未审核或推进 2.1 及以后及第三/第四阶段。
- 既有非阻塞项（Parser 复合赋值临时名计数器）仍在 `changes/Todo.md`，本轮未新增无关改动。

## 17. Codex/agy 复审 4 修复与验证（2026-12-17）

复审 4 原文见 `evidence/codex-agy-review-4.txt`。本轮处理全部已确认 P1/P2；专项按 Parser → 解释 → IL → VM 顺序验证（`Stage2ReviewRegressionTests.AssertAllModes` 依次运行解释、IL、VM，前项失败不继续断言），未进入 2.1 及以后或第三/第四阶段，未编辑 `AGENTS.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`design.md`、`keyword-audit.md` 四份 Codex 负责文件。

### 17.1 P1 IL 构造/对象初始化守卫生命周期（报告 4 处路径）

- 原缺陷：`CompilerVisitor.ExpressionsAndValues.cs` 普通构造与泛型初始化器、`DotOperatorILHelper.TryEmitSpreadConstructorCall`、`GenericInstanceExpressionRuntimeExtensions.HandleGenericClassInstantiation` 四处发射 `PropertyInitGuard.Begin → init/初始化器 → End` 无 finally；构造失败时对象 `Depth` 永留 1，类型化 `leaked.y <- 2` 或 `leaked.mutate(2)` 会绕过 init-only 拒绝。原回归 `leaked <- null` 因静态类型为动态而掩盖了该路径。
- 修复实现：
  - 普通构造（`CompilerVisitor.ExpressionsAndValues.cs`）：`init` 实参先求值并转换到类型化局部变量，再发射 `Begin(localA)` → 加载接收者/实参 → `Callvirt init` → `End(localA)`；对象初始化器成员统一调用 `ObjectInitializerRuntime.SetMemberGuarded`（C# try/finally 包 `Begin/SetMember/End`）。
  - 普通/泛型特化实例 `init` 方法体（`Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs`、`Old8Lang.Runtime/Compiler/Specialization/GenericClassSpecializer.cs`）：方法体新增内层 `catch Exception → ldarg.0 → PropertyInitGuard.End → rethrow`（位于原有 finally 之前），构造器自身抛错时立即收口守卫。
  - 泛型构造（`GenericInstanceExpressionRuntimeExtensions.HandleGenericClassInstantiation`）：移除带栈值内联异常块，实参先求值到类型化局部变量并转换，再 `Begin(local) → Callvirt init → End(local)`；泛型对象初始化成员在 `CompilerVisitor.ExpressionsAndValues.cs` 同样调用 `SetMemberGuarded`。
  - 实参展开构造（`DotOperatorILHelper.TryEmitSpreadConstructorCall` + `Old8Lang.Compiler/Helpers/IlSpreadCallRuntime.cs`）：不再发射内联异常块，改为调用 `InvokeInitGuarded`，由 C# `try/finally` 保证 `Begin/InvokeMethod/End` 配对。
  - `ValidateRequired` 仍在初始化完成后调用；普通非 init-only 字段保持可写，init-only 写入权限只在构造/初始化生命周期内开放。
- 回归测试（`tests/Old8Lang.Tests.Backends/Stage2/Stage2ReviewRegressionTests.cs`，均三端断言）：
  - `Review_InitOnlyGuard_TypedLeakRejectsDirectWriteAndMethodMutation_AllModes`：typed `Leak?` 构造器抛错泄露后 `leaked.y <- 2`、`leaked.mutate(2)` 三端均为 `InvalidOperationError`，值保持 `1`。
  - `Review_InitOnlyGuard_InitializerThrowRejectsTypedLeak_AllModes`：初始化器 RHS `failInt()` 抛错与自定义 setter 抛错两段；typed `InitLeak?`/`SetLeak?` 直接写与方法改均拒绝，值保持 `3`/`5`。
  - `Review_InitOnlyGuard_GenericConstructorAndInitializerThrowRejectTypedLeak_AllModes`：`GBox<int>` 构造抛错、`GInit<int>() { y <- failInt() }` 初始化器抛错，typed 写与方法改均拒绝，值保持 `1`/`6`。
  - `Review_InitOnlyGuard_SpreadRecordAndNestedLifecycle_AllModes`：`SLeak(...xs)` 展开构造抛错；`Outer` 初始化器抛错且 `Outer.init` 内构造 `Inner`；`NOuter.init` 构造 `NInner` 且 `NInner.init` 抛错；`record Rec(x:int <- 9)` 默认/显式构造。三端输出一致，失败泄露的双层对象均拒绝直接写与实例方法改。
  - 既有 `Review_InitOnlyGuard_UsesConstructionLifecycleAndCleansFailedLeak`、`Stage2SemanticsTests.B1_ConstructorFailure_DoesNotLeaveInitGuardOpenForEscapedObject`、`B2_...SetterFailureStopsLaterInitializers` 一并通过。
- 合成 CLI 探针 `/tmp/r4_clean.old8`（typed leak/mutate、构造器/初始化器抛错、泛型、展开、嵌套、record）在 `-s/-f/-il/-vm` 退出 0，`-f/-il/-vm` 输出逐行一致；正式持久回归以上述 xUnit 为准。

### 17.2 P2 LSP 上下文关键字补全语境过滤

- `Old8Lang.LanguageServer/Services/ContextualKeywordCompletionFilter.cs` 与 `Handlers/CompletionHandler.cs`：8 个上下文词（`get/set/init/nameof/dsl/cdecl/stdcall/winapi`）不再无条件注入补全；按光标前 token 与容器深度分类：类体普通位置不提供；属性访问器声明位置提供 `get/set/init`；extern 调用约定位置提供 `cdecl/stdcall/winapi`；表达式延续位置（赋值/`=>` 后）提供 `nameof/dsl`；成员补全在进入关键字列表前提前返回。`record`/`required` 保留字补全保持；同名变量 `init` 与 `this.get` 等成员补全保持。
- 回归：`tests/Old8Lang.Tests.LanguageServer/Handlers/Visualization/ContextualKeywordLanguageServerTests.cs` 覆盖保留字/上下文词按光标过滤、类体/访问器/字段初始化器/record 默认/访问器表达式与块体/extern 声明与块、同名变量与成员补全；`CompletionHandler_KeywordsTests`、`CompletionHandler_ContextAwareTests`、`CompletionHandler_MemberChainTests`、`SemanticTokensHandlerTests`、`RenameHandlerTests`、`SemanticAnalyzerTests` 一并通过（联合过滤 80 项）。

### 17.3 P2 `nameof` 局部/参数委托、省略声明与词法作用域

- `Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.NameOf.cs`：`HasUserDefinedNameOfFunction` 先查可见声明作用域（局部变量/函数参数/lambda 参数，`ParserContext.IsNameDeclaredInVisibleScopes`），再扫描显式 `func nameof` 与省略 `func` 的 `nameof(...)` 声明；顶层声明全文件可见，类/局部声明仅所在花括号范围；`.nameof(...)` 成员访问不误判内建。`FunctionParser.cs`、`PrimaryParser.LambdaAndTuple.cs`、`Old8Lang.Core/LangParser/Core/ParserContext.cs` 补充参数/局部声明作用域记录。
- 名字优先规则核实：局部/参数委托、省略声明均回退为普通调用绑定 `CallExpression`；类内 `func nameof` 仅在类作用域生效，顶层内建不熄灭；顶层同名用户声明覆盖整文件。既有解释器中顶层函数优先于局部同名绑定是语言旧规则（用普通 `foo` 名字同样复现），本轮未修改，也未为 `nameof` 引入新的产品决策。
- 回归：
  - `tests/Old8Lang.Tests.Parser/Expressions/NameOfExpressionTests.cs` 新增 `ParseNameOf_LocalDelegateAndParameterDelegate_FallBackToCallBinding`、`ParseNameOf_OmittedFunctionDeclaration_FallsBackToCallBinding`、`ParseNameOf_LocalDeclarations_DoNotLeakOutsideLexicalScope`；既有类方法/内建/非法目标/位置用例通过（联合 Parser 过滤 77 项）。
  - `Stage2ReviewRegressionTests.Review_UserDefinedNameOf_LocalParameterOmittedAndScope_AllModes` 覆盖局部 `nameof <- (x:int) -> ...`、函数参数 `apply(nameof)`、块外恢复内建、局部省略 `nameof(x) { ... }`、顶层省略声明，输出三端一致 `local=8/param=9/scope=4/builtin=v`、`lomitted=6/builtin=v`、`omitted=17`；既有 `Review_ClassMethodNamedNameOf_KeepsTopLevelBuiltinAndMethodBinding_AllModes` 通过。

### 17.4 专项命令与结果（Release）

| 命令/过滤器 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx -c Release -t:Rebuild -v:minimal` | Build succeeded，3 Warning / 0 Error：既有 `StatementParser.Main.cs(20,18)` CS9107、`CompilerVisitor.ExpressionsAndValues.cs(3044,9)` CS0162、`DocumentFormattingHandlerTests.cs(311,9)` xUnit2013；无新增警告 |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-restore --filter "FullyQualifiedName~NameOfExpressionTests\|FullyQualifiedName~Stage2SyntaxTests\|FullyQualifiedName~ContextualKeywordRegistryTests"` | 77 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-build --filter "FullyQualifiedName~ParserDifferentialTests"` | 8 通过，0 失败（旧差分基线无漂移） |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~ContextualKeywordLanguageServerTests\|FullyQualifiedName~CompletionHandler_KeywordsTests\|FullyQualifiedName~CompletionHandler_ContextAwareTests\|FullyQualifiedName~CompletionHandler_MemberChainTests\|FullyQualifiedName~SemanticTokensHandlerTests\|FullyQualifiedName~RenameHandlerTests\|FullyQualifiedName~SemanticAnalyzerTests"` | 80 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --filter "FullyQualifiedName~Stage2ReviewRegressionTests"` | 18 通过，0 失败（含 4 组 P1 生命周期与 nameof 三端回归） |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --filter "FullyQualifiedName~Stage2SemanticsTests\|FullyQualifiedName~Stage2ReviewRegressionTests"` | 27 通过，0 失败 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74 通过，0 失败 |
| `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py`；`git diff --check` | 资源索引通过（1389 文件）；布局通过；无尾空白 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | `runId=20261217T160627Z-f39c79ff`，退出码 0；七项目合计 6981 项，通过 6979、失败 0、跳过 2（Backends 既有）、knownFailure 0、unregisteredFailure 0；分项 Parser 1318、Conformance 1239、Runtime 323、Backends 2741/2743、Libraries 170、LanguageServer 729、Integration 459 |

说明：门禁的增量构建输出 0 Warning/0 Error；强制 Release 全量重建（上表首行）确认 3 条既有警告仍在，未新增警告。三端回归以 `AssertAllModes` 内解释→IL→VM 逐项断言为准，未用门禁全绿替代逐项检查。

### 17.5 边界与缺口

- 本轮仅修改 P1/P2 相关产品源、对应测试源及本 change 下 `2.0-conflict-ledger.md`、`task.md`、`test.md`；未修改 `AGENTS.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`design.md`、`keyword-audit.md` 四份 Codex 负责文件，未写 `Reports/`，未修改不相关用户工作。
- 仅本地 `master` 工作树，未切换模型/分支、未建工作树、未提交或推送、未调用其他代理、未审核或推进 2.1 及以后/第三/第四阶段。
- 既有非阻塞项仍在 `changes/Todo.md`（Parser 复合赋值临时名计数器）；本轮未新增无关待办。`nameof` 顶层函数优先于局部同名绑定为既有语言规则，已核实非本轮引入；如需调整该规则应另立产品决策。


## 18. 2026-12-18 Codex 最终验收

第五轮 agy 已对第二阶段 2.0–2.8 的完整差异独立只读复审通过，报告见 evidence/codex-agy-review-5.txt。复审未自行重跑测试，源码核销 R1–R4 问题；Codex 在该稳定快照另行运行默认七项目 Release 门禁，结果待下方记录。

保留一项复审判定为非阻断的边界。派生构造器捕获 super.init() 失败后继续写 init-only 属性时，基类异常路径可能提前关闭写权限，导致写入被拒。正常构造及异常向外传播场景不受此备注影响。本次保留该限制，不声称所有异常吞并场景均已支持。

本次交付范围为第二阶段 2.0–2.8。前文部分历史回报中的“未推进 2.1 及以后”是沿用早期批次边界的过期表述，不能用于解释最终范围。第三、第四阶段未启动。record/required 为正式保留字，其余约定上下文词兼容、init 双用途和 function 类型名/诊断边界以最新设计与测试为准。


### 18.1 Codex 实测结果

- 复审通过后独立执行 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，runId `20261217T163758Z-1aa49e57`，进程退出 0；构建 0 Warning / 0 Error（增量），七项目 6981 项，6979 通过、0 失败、2 既有递归测试跳过，knownFailure/unregisteredFailure 均为 0，无基础设施错误。实际 summary 与各项目 TRX 已核对。强制重建的三条既有警告仍以 §17 为准。
- `refresh_resource_index.py --check`（1389 文件）、`check_layout.py` 与 `git diff --check` 通过。
- 额外执行 `reconcile_results.py --run-dir tests/artifacts/20261217T163758Z-1aa49e57` 退出 2。原因是 known-defects.json 的跳过声明仍使用迁移前类名，且包含已去重项；实际两项跳过与基线相同。已核对清单、对账脚本、测试源与 HEAD 151461bf 无差异，按 AGENTS 硬规则 6 记入 changes/Todo.md，不混入本阶段修改。该额外对账不能报告通过，不影响默认门禁进程已通过这一事实。
- 保留第五轮复审的 P3 异常吞并边界，以本节开头说明为准。本地一次提交仅包含本阶段差异及规范/证据/待办，不推送，不启动第三、第四阶段。

## 19. 2026-12-17 第三阶段 3.0 只读语义模型与旁路对照（分派 `OLD8-S3-0-PILOT-01`）

基线核对：`master` 位于 `f42b461f1f28e8d1cb894d85268d89f7a5ca0c23`，开始前工作区干净。本轮仅实施 plan 3.0；未进入 3.1–3.6、第四阶段、VM 提速或独立 IDE 方案，未编辑 Codex 负责的说明性文件，未提交、推送、切分支、建工作树或调用其他代理。

### 19.1 实现范围与复用边界

- 新增 `Old8Lang.Runtime/Semantic/SemanticModelTypes.cs` 与 `SemanticModelRecords.cs`：只读结果模型含项目/配置/推断快照与缓存键、就绪度与原因、源范围、类型证据（类型名、证据种类、可空性、Unknown 原因与声明位置）、调用候选（身份、定义、参数映射、选中/歧义/拒绝、Unknown 原因）、模式限制、符号 occurrence、相关位置与聚合 Unknown 原因。Runtime 新文件仅使用 BCL，未增程序集引用。
- 新增 `Old8Lang.LanguageServer/Services/ReadOnlySemanticModelBuilder.cs`：旁路读取项目上下文、配置存储、工作区索引与 `TypeInferenceConfig`，复用现有 `BindingResolver` 的绑定身份格式、`ProjectContextResolver` 项目快照、`DiagnosticCodes` 既有编号（`O8-SEM-001`、`O8-SEM-002`、`O8-SYN-001/002`、`O8-MODE-001`）、`CallResolutionService` 参数映射、`TypeResolver` 与既有 Gui 模式诊断文案和位置。模型自行计算但不调用 `ResolveToken`，不接管任何 LSP 请求或执行路径；仅对 `SemanticAnalyzer` 增加不改变行为的内置名称判定辅助（`IsBuiltInSymbolName`）。
- 新增 `Old8Lang.LanguageServer/Services/SemanticBindingDifferential.cs`：对当前文档逐候选 token 调用真实 `BindingResolver.ResolveToken` 与模型 occurrence 对照，比较符号身份、引用身份、绑定来源与推测标记；差异带源码位置与原因，内置名称在既有绑定中的缺失标记为已解释，模型过期（URI/内部版本/客户端版本/项目键/同项目依赖导出版本变化）也逐项解释，无法解释的差异由 `HasUnexplainedDifferences` 暴露。
- 就绪度区分 `Ready`/`Partial`/`Blocked`：解析失败为 Blocked 并带语法/解析诊断编号，非法 manifest 或工作区索引不完整/空根为 Partial 并带原因；模式未配置按 `ModeNotConfigured` 报告。模式限制仅按既有规则镜像 IL/VM 的 Gui 导入警告（解释模式支持；未知模式显式标记为无效配置来源）。

### 19.2 回归用例（`tests/Old8Lang.Tests.LanguageServer/Services/ReadOnlySemanticModelTests.cs`）

| 用例 | 覆盖 |
|---|---|
| `Readiness_ReadyForValidProject_WithTypeEvidenceAndCallMapping` | 合法项目 Ready、项目/模式快照、显式返回与声明类型证据、调用候选参数映射 |
| `Readiness_BlockedWhenDocumentParseFails` | 语法失败 AST 为空、Blocked、ParseFailed 及既有语法/解析诊断编号 |
| `Readiness_PartialWhenManifestInvalidOrSnapshotIncomplete` | 非法 manifest 与空根/索引含错文件 Partial、原因聚合且仍产出 occurrence |
| `AmbiguityAndUnknown_ReportsCandidatesDiagnosticCodesAndDifferentialAlignment` | 跨文件同项目歧义候选与相关位置、`O8-SEM-001`、未定义 Unknown 原因，差异全部解释 |
| `SpeculativeBinding_MatchesExistingBinding_AndExplainsBuiltInDifference` | 推测绑定身份与 `O8-SEM-002`、选中候选、内置名称 `MissingInExistingBinding` 显式解释 |
| `UnknownTypes_ReportDynamicTypeAndDisabledInferenceReasons` | 动态类型与推断开关关闭的 Unknown 原因、推断快照与缓存键变化（配置恢复） |
| `NonCallableTarget_IsReportedWithoutChangingBindingIdentity` | 非可调用目标原因与拒绝候选，绑定身份保持不变且无未解释差异 |
| `ModeLimitations_MirrorExistingDiagnosticsAndIsolatePerProjectRoot` | IL/VM Gui 限制与既有诊断文案/行号列号一致、按项目根隔离、配置版本与显式/非法模式来源、解释模式无限制 |
| `DifferentProjects_AreIsolatedInCandidatesIdentitiesConfigAndMode` | 两项目各自模式、配置、缓存键、依赖导出版本、候选与身份隔离，不串项目 |
| `Differential_AlignsFeatureRichCode_DetectsTamperingAndExplainsStaleModel` | 别名/模块成员/局部函数调用、类型证据、确定性重建、既有诊断不变；篡改模型身份产生未解释 IdentityMismatch；文档更新后过期差异逐项解释并定位 |

### 19.3 实测命令与结果（Release）

| 命令 | 退出码与结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --nologo --filter "FullyQualifiedName~ReadOnlySemanticModelTests"` | 0；10 通过，0 失败，0 跳过 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --nologo --filter "FullyQualifiedName~ProjectBindingResolverTests|FullyQualifiedName~SemanticAnalyzerTests|FullyQualifiedName~ProjectConfigurationAndInspectionTests"` | 0；20 通过，0 失败，0 跳过 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --nologo --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 0；74 通过，0 失败，0 跳过 |
| `git diff --check` | 0；无尾空白问题 |

### 19.4 未验证项与边界

- 按分派约定未运行整套默认七项目门禁、性能档、完整 LanguageServer 全量测试或真实协议/UI 手工验证；整体门禁由 Codex 审核后执行。3.0 只读模型不涉及三端执行行为，未新增或修改 `.old8` 语料与 Catalog。
- 既有非阻断项和本任务无关问题未修改、未新增到 `changes/Todo.md`；未勾选 C1–C5、3.5 或第四阶段任何条目。

## 20. 2026-12-17 3.0 修复轮 R1（分派 `OLD8-S3-0-PILOT-01`）

基线：`master` @ `f42b461f1f28e8d1cb894d85268d89f7a5ca0c23`。沿用原 3.0 范围，仅调整只读语义模型旁路与配置快照，不接管执行、不改变既有 LSP 行为，不进入 3.1–3.6/第四阶段/VM 提速/独立 IDE。审查 7 组问题逐项复现核实后均成立并修复：

| 组 | 处理结论与实现 |
|---|---|
| 1 跨项目就绪度 | `ReadOnlySemanticModelBuilder.TryGetProjectCompleteness` 按 `projectContext.Key` 过滤 `HasError` 文件，仅检查当前文件、同项目文件与当前文件显式非动态 `ResolveImport` 目标；`status.IsTruncated`/`HasScanErrors` 仍作为不含具体路径的通用降级原因，其他项目错误不再污染健康项目也不泄漏 URI |
| 2 对照器盲区 | `SemanticBindingDifferential` 独立遍历全部 `Identifier`/`This`/`Super` token 调 `ResolveToken`，不再复用 `IsCandidateSymbolToken`；取消跨 URI 预过滤，异 URI occurrence 直接报未解释 `ModelOccurrenceNotInCurrentDocument`；空 `Tokens` 仍遍历残留 occurrence；同位置重复项从第二条起报未解释 `DuplicateModelOccurrence` |
| 3 依赖版本 | `ComputeDependencyExportVersion` 纳入导出符号签名摘要（Type、`HasExplicitTypeAnnotation`、参数类型/显式注解/默认值/params、泛型参数、基类/接口/mixin/flags/访问级别与递归成员，含防环）及未打开磁盘文件的 `LastWriteUtc.Ticks`/`Length`；同时纳入当前文件显式 import 解析到的外部/跨根目标文件 |
| 4 诊断编号 | 动态接收者成员访问 `TargetTypeUnknown` 的 `DiagnosticCode` 置 `null`；标准库 import 说明符识别为 `BuiltIn` 且不报 `O8-SEM-001`；猜测绑定命中非可调用目标保留 `DiagnosticCodes.SpeculativeBinding`；`AddUnknown` 聚合透传 `occurrence.DiagnosticCode` |
| 5 模式/缓存 | `WorkspaceProjectConfiguration.RawMode` 保留原始配置值，`ResolveModeSource` 区分 `explicit-unspecified`、`explicit-invalid`、`manifest-invalid`；Blocked 时 `ModeLimitations` 为空；`BuildCacheKey` 纳入 `IsValidManifest` 与 `ModeSource` |
| 6 回归边界 | 新增/加强多项目隔离、依赖签名及跨根 import 变更、成员访问（类/super/this/命名参数键/record/init/动态接收者）、标准库导入与 Blocked Gui、显式配置省略 mode/非法 manifest runtime、对照器跨 URI/空文档/重复/ReferenceIdentity/BindingSource/Speculative 负例及 stale 下篡改；共 17 项测试 |
| 7 清理分层 | 删除 `resolution.Symbol != null` 内不可达 `IsAmbiguous` 分支；`SemanticAnalyzer` 统一为缓存的 `BuiltInSymbolNames`（GlobalFunctionRegistry + NativeLibraryRegistry + BuiltInTypes + BuiltInRuntimeNamespaces），移除额外 `TypeResolver.IsBuiltInType` 差异；`SemanticBindingComparison` 显式暴露 `IsStale`/`StaleReason`，仅名称与位置漂移差异可由过期解释，Identity/Reference/BindingSource/Speculative 篡改仍为未解释差异 |

### 20.1 新增/加强的回归用例

在既有 10 项基础上新增 7 项，均位于 `tests/Old8Lang.Tests.LanguageServer/Services/ReadOnlySemanticModelTests.cs`：

- `Readiness_BrokenFileInOtherProjectDoesNotContaminateReadyProject`
- `DependencyExportVersion_TracksSignatureChangesAndExternalImports`
- `MemberAccess_ReportsCandidatesAndTypesForClassesSuperThisRecordAndDynamicTargets`（含命名参数键过滤）
- `StandardLibraryImport_IsBuiltInAndBlockedDocumentSkipsModeLimitations`
- `ModeSource_DistinguishesUnspecifiedExplicitManifestInvalidAndCacheKeys`
- `Differential_CoversCrossUriEmptyDocumentDuplicatesMismatchesAndStaleTampering`
- `SpeculativeNonCallableTarget_RetainsSpeculativeDiagnosticCodeInAggregates`

既有歧义/推测/类型/非可调用用例补充聚合 `UnknownReasons` 的 `DiagnosticCode` 透传断言。

### 20.2 自测命令、退出码与结果（Debug，当前工作树）

| 命令 | 退出码 | 结果 |
|---|---:|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --no-restore --filter "FullyQualifiedName~ReadOnlySemanticModelTests" -v:minimal` | 0 | 17 通过，0 失败，0 跳过 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --no-restore -v:minimal` | 0 | 746 通过，0 失败，0 跳过 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --no-restore --filter "FullyQualifiedName~Old8Lang.Tests.Architecture" -v:minimal` | 0 | 74 通过，0 失败，0 跳过 |
| `git diff --check` | 0 | 无尾空白问题 |

### 20.3 未验证项与边界

- 按分派约束未运行默认七项目整体门禁、性能档、真实协议/UI 手工验证，整体门禁留待 Codex 审核后执行；仅运行上述 3.0 专项、LanguageServer 全量及架构测试。未修改 `.old8` 语料与 Catalog，未改动执行与既有 LSP 行为。
- 保持本地 `master` 工作树，未提交、推送、切分支、建工作树、调用其他代理或改全局配置；未编辑 `AGENTS.md` 等说明性文件，未勾选 C1–C5、3.5 或第四阶段条目。

## 21. 2026-12-17 3.0 修复轮 R2（分派 `OLD8-S3-0-PILOT-01`）

基线：`master` @ `f42b461f1f28e8d1cb894d85268d89f7a5ca0c23`，承接 R1 的 9 文件改动。Codex 核实的回归成立：R1 将 `SemanticAnalyzer` 的内置名单改为进程静态 `Lazy<HashSet<string>>`，首次构造后冻结 `GlobalFunctionRegistry.Instance.GetAllFunctionNames()`，运行期 `Register`/`RegisterRange`/`Clear` 后的新名单无法被后续 `Analyze`/`Build` 感知，且 `_builtInFunctions` 只写未读。

### 21.1 修复内容

- `Old8Lang.LanguageServer/Services/SemanticAnalyzer.cs`：删除静态 `BuiltInSymbolNames` 与 `IsBuiltInSymbolName`；新增 `ExtractBuiltInFunctionNames()`，每次调用先 `GlobalFunctionInitializer.EnsureInitialized()`，再从 `GlobalFunctionRegistry.Instance.GetAllFunctionNames()` 与 `NativeLibraryRegistry.GetAllFunctionNames()` 新建独立 `HashSet<string>`（`OrdinalIgnoreCase`）；`Analyze()` 每次执行 `_builtInFunctions = ExtractBuiltInFunctionNames()`；`ResolveIdentifier` 恢复为 `_builtInFunctions.Contains(name) || BuiltInTypes.Contains(name) || BuiltInRuntimeNamespaces.Contains(name)`，保持原每次初始化与取名语义。
- `Old8Lang.LanguageServer/Services/SemanticAnalyzer.cs`：新增 `ExtractBuiltInSymbolNames()`，复用 `ExtractBuiltInFunctionNames()` 后并入 `BuiltInTypes` 与 `BuiltInRuntimeNamespaces`，每次返回新集合，仅供只读旁路按次取快照。
- `Old8Lang.LanguageServer/Services/ReadOnlySemanticModelBuilder.cs`：`Build` 在构造 `SidecarState` 前调用一次 `SemanticAnalyzer.ExtractBuiltInSymbolNames()`，通过构造参数传给旁路会话；`ResolveSpeculativeOrBuiltIn` 仅查询该 Build 内快照，不跨调用缓存可变全局名单。

### 21.2 安全隔离回归

新增 `tests/Old8Lang.Tests.LanguageServer/Services/ReadOnlySemanticModelTests.cs` 中 `BuiltInSnapshot_TracksRuntimeGlobalFunctionRegistrationWithoutPollutingRegistry`：

- 使用带 `Guid` 的唯一探测函数名，`try/finally` 中仅对注册的探测名调用 `GlobalFunctionRegistry.Instance.Unregister(probeName)`；不调用 `Clear()`、不覆盖或注销既有函数，避免影响并行测试的全局注册表。
- 注册前：`SemanticAnalyzer.Analyze()` 与 `ReadOnlySemanticModelBuilder.Build()` 均报告未定义（`O8-SEM-001` / `NoBinding`）。
- 注册后：同一 `SemanticAnalyzer` 实例再次 `Analyze()` 不再报告该名未定义，新 `Build()` 的 occurrence 为 `BuiltIn` 且 `UnknownReason.None`、无诊断编号，证明 `Analyze` 每次刷新且 `Build` 每次取新快照。
- 注销后：重新 `Analyze()` 与 `Build()` 恢复未定义结论。

### 21.3 自测命令、退出码与结果（Release）

| 命令 | 退出码 | 结果 |
|---|---:|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~ReadOnlySemanticModelTests" --no-restore` | 0 | 18 通过，0 失败，0 跳过 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --no-restore` | 0 | 747 通过，0 失败，0 跳过 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture" --no-restore` | 0 | 74 通过，0 失败，0 跳过 |
| `git diff --check` | 0 | 无尾空白问题 |

### 21.4 非阻塞边界与未验证项

- agy 非阻塞边界：`SemanticBindingDifferential` 的过期解释仅覆盖名称漂移（`staleReason != null && occurrence.Name != tokenName`）；当依赖变化导致模型过期时，若同位置同名符号的身份/引用/来源/推测标记发生变化（`IdentityMismatch`/`ReferenceIdentityMismatch`/`BindingSourceMismatch`/`SpeculativeMismatch`），仍保持未解释差异，调用方需先重建模型后再对照。该边界不改动现行对照器行为，仅在此留痕。
- 按分派约束未运行默认七项目整体门禁、性能档、真实协议/UI 手工验证，整体门禁留待 Codex 审核后执行；仅运行上述 3.0 专项、LanguageServer 全量及架构测试。未修改 `.old8` 语料、Catalog 或既有执行/LSP 行为。
- 保持本地 `master` 工作树，仅改动本任务相关文件；未提交、推送、切分支、建工作树、调用其他代理或改全局配置，未编辑说明性文件，未进入 3.1–3.6/第四阶段。

## 22. 2026-12-18 3.0 独立复审与整体门禁

- 分派 `OLD8-S3-0-PILOT-01`。agy 首审的七组意见见 §20。R1 复审通过后，Codex 发现动态注册名单被静态缓存的问题，R2 按 §21 修复。agy 对完整九文件再次复审通过。复审提出的推断开关并行隔离疑虑已核对，`TypeInferenceConfig.EnableTypeInference` 使用 `AsyncLocal<bool?>`，用例在 finally 中恢复原值。
- Codex 运行 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。首次沙箱内 MSBuild 通信异常，终止该次运行（143）。沙箱外完整重跑退出 0，Release 构建 0 警告、0 错误。七项目 6997 通过、0 失败、2 跳过。Backends 跳过既有深递归与无限递归栈溢出用例。无基础设施错误。本地结果见 `tests/artifacts/20261217T174829Z-22f966b4/summary.json`。
- 门禁前后九文件指纹一致。仅验收 3.0 旁路模型与对照，未跑性能档、环境依赖档或手工协议/UI 验证。过期模型的使用边界见 §21.4。

## 23. 2026-12-18 第三阶段 3.1–3.6 开发与自测证据（分派 `OLD8-S3-31-36-01`，R1 修复前历史记录）

> 本节为 R1 审核修复前的开发记录，审后确认存在 P0/P1/P2 缺陷；其中专项数量（7 项 LSP、3 项 CLI、62 项 Runtime 等）与 §23.7 旧门禁 `20261218T010124Z-f90b8ef4` 均已作废，不得作为验收依据。修复后的有效实现、回归矩阵与门禁见 §24。

基线 `master` HEAD `1f30de1ffe78eb9506f4c7fbefa0de9f73dbd8c3`；3.0 已验收内容不重做。默认检查级别 `dynamic` 保持旧行为，所有改动位于本地未提交工作树；未进入第四阶段、VM 独立提速、IDE 独立方案或调用其他代理，未使用真实用户/生产数据。日志目录：`changes/2026-12-16-第二至第四阶段语言演进/logs/`。工作树中 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 已有非本任务改动保留未动，不纳入第三阶段 diff 结论。

### 23.1 复用 3.0 只读语义与推断适配路径

- `Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer` 复用 `SemanticAnalysisSnapshot`（经 `ResolveSnapshotIdentity` 按 URI/行列/名称与 `ReferenceIdentity ?? SymbolIdentity` 解析身份）、`TypeConstraint`/`TypeConstraintSolver`、`TypeUnifier.FindLogicalCommonType`、`TypeAnnotationManager` 与 `GenericTypeInference`。`StaticType.ToTypeInfo`/`FromTypeInfo` 作为现有 `ITypeInfo` 系列桥接。
- `GenericTypeInference` 仅新增公共包装 `TryMatchTypePattern(pattern, actualType, mapping, out reason)` 与 `InferTypeArgumentsFromPatterns(constraints, seed)`，内部复用既有私有匹配器；`StaticSemanticAnalyzer.Expressions.cs` 的 `Unify` 使用 `InferTypeArgumentsFromPatterns` 在匹配后更新泛型映射，未建立平行约束求解器。
- LSP `Stage3SemanticService.AnalyzeAndAttach` 调用既有 `ReadOnlySemanticModelBuilder.Build`，写入 `document.SemanticSnapshot`，解析配置后向 `StaticSemanticOptions` 注入 `Snapshot` 与绑定推断实例，再复用 `StaticSemanticAnalyzer`；诊断编号/严重度复用 `DiagnosticCodes`，未新建诊断体系。`ValidateQuickFix` 在应用编辑后重新解析并复用同一快照/推断/配置复验，拒绝引入新的语法/模式错误。

### 23.2 阶段矩阵逐项结果

| 矩阵 ID | 覆盖用例/实测 | 结论与证据 |
|---|---|---|
| C1.1 | `Stage3MatrixTests`：`C1_ExplicitAndOmittedFunctionLambda_ProduceSameInferredParameter`、`C1_ExplicitAndOmittedLambda_AllFourPositionsShareEvidence`、`C1_GenericIdentity_AndNestedGenericEvidence`、`C1_NestedGenerics_AreSolvedFromCallContext`、`C1_Shadowing_...`；`Stage3StaticSemanticTests`：`C1_ExplicitLambdaAnnotation_AndOmitted_ProduceSameResult`、`C1_LambdaContext_GenericProjection_InfersListString`；正式语料 `Conformance/stage_3/c1_lambda_context.old8`（显式 `(u:User)` 与省略 `(u)` 两版） | 通过。两版推断证据与三模式输出一致，均输出两行 `["Alice"]` 与 `STAGE3_LAMBDA_CONTEXT_OK`；`-s/-f/-il/-vm` 均退出 0（`stage3-c1-conformance-{s,f,il,vm}.log`） |
| C1.2 | `C1_AmbiguousOverload_ReportsCandidateDetails`、`C1_OverloadSelection_DoesNotLeakTrialDiagnostics`、`C1_MutualRecursion_TerminatesWithoutFalseDiagnostics`、`C1_ReturnExpectedBackConstraint_ReportsMismatch`、`C1_EmptyListAndNullYieldUnknownNotFakeType`、`C1_DynamicBoundaryMember_NoFakeMemberError`、`C1_Ambiguity_ReportsMissingEvidenceNotSelectedCandidate`、`C1_ExplicitLambdaParameterConflict_ReportsAtParameter` | 通过。递归终止、候选隔离、歧义报告缺失证据、空列表/null/动态边界不伪造类型或成员 |
| C2 | `Stage3MatrixTests` C2 系列：早退 throw 证明、`or` 假分支双非空、`xor` 不证明、while 条件、catch/finally 写入撤回、await 撤回可变证明保留只读参数、安全访问/coalesce 保留可空结果、内部 nested if 写入撤回、双支合并恢复证明、重复 getter 安全修复单次求值；`Stage3StaticSemanticTests`：早退无误报、可空解引用报错、重赋值撤回、`and` 短路前提、循环内重赋值撤回 | 通过。可空状态失效与修复不重复求值符合预期 |
| C3 | `Stage3StaticSemanticTests`：bool 漏分支/穷尽、guard 不覆盖、枚举开放域需兜底、有默认无报错、wildcard 后不可达、旧 switch 允许部分分支；`Stage3MatrixTests`：可空 bool、枚举别名同值不重复缺项、开放域修复补默认与缺项、已有默认加成员不报错、重复标签不可达、guard 真不误判后支、可空枚举缺 null 与成员、guarded 枚举缺项与开放域、跨文件新枚举成员使缓存模块摘要失效 | 通过。枚举按开放域要求兜底；枚举成员模式正式语料 `enum_member_match.old8` 通过 `-s/-f/-il/-vm` 退出 0 输出 `red/green/blue/switch-red/STAGE3_ENUM_MATCH_OK`（`stage3-enum-match-{s,f,il,vm}.log`） |
| C4.1 | `Stage3MatrixTests.C4_LevelsAcrossAllThreeModes_HaveConsistentSeverityAndRanges`、`Stage3StaticSemanticTests.Dynamic_SuppressesProofDiagnostics/Checked_ProofError_IsWarning`；`Stage3CliIntegrationTests.ThreeLevels_ThreeModes_FourInputs_BehaviorMatrix`（3 级别 × 3 执行模式 × 合法/类型冲突/漏分支/动态四类） | 通过。动态抑制新增诊断保留旧运行；Checked 报 warning；Strict 报 error 并在执行前阻止确定契约错误；三模式严重度/范围/运行结果一致 |
| C4.2 | `C4_ConfigPrecedence_CliOverHeaderOverProject`、`C4_ProjectManifest_AliasAndConflictAndInvalid`、`C4_InvalidCliOverride_ReportedAndInvalidFlag`、`C4_ProjectIsolation_SameNamedFilesDifferentProjects`、`C4_LegacyNoTypeCheck_MapsToDynamic_ExplicitCliWins`、`C4_ImportedFileOwnHeader_NotInheritedFromEntry`、`C4_ExternalModule_NotExecutedAndReported`、`C4_ModuleProvider_UsesProvidedSourceAndSelection`；`Stage3CliIntegrationTests.ConfigPrecedence_LegacySwitch_ProjectIsolation_AndImportContext`、`CheckAndSyntaxParse_AreSideEffectFree_AndInvalidConfigIsReported` | 通过。CLI > 文件头 > 最近 `o8package.json` > Dynamic，冲突/非法配置报 `O8-CONFIG-001`，`--no-type-check` 映射 Dynamic 且显式 CLI 优先；不同项目同名文件不串用；导入文件独立文件头与提供者源码；外部模块不执行并报告；`check` 与 `-s` 无脚本副作用，`-s` 仅解析 |
| C5 | `Stage3LspProtocolTests` 共 7 项：打开/修改诊断版本与修复清空、快速连续 didChange 只发布最新版本、语义快速修复版本化且单次撤销恢复诊断、配置切换重分析清模式诊断、内联类型提示随项目配置、重命名版本化跳过注释/字符串、只读文件与过期范围禁用修复且无编辑；`IdeFormattingAndCodeActionTests.LspClient_RealProcess_Stage3SemanticFix_ConfigSwitch_AndRename`；`vscode-old8lang` node harness | 通过。诊断/位置/编号对齐；过期版本不可写，单次撤销恢复；真实协议与桌面 LspClient 实进程、VS Code 扩展协议客户端互操作通过；实际 UI 未验证见 §23.6 |
| 3.5 兼容 | 旧默认 Dynamic 抑制新增诊断；既有 LSP 诊断编号/处理器回归；`Stage3LspProtocolTests` 与 `vscode-old8lang` 旧协议/E2E 测试 | 通过。保留旧行为与默认策略，未重建通用编辑器功能；实际 UI 边界见 §23.6 |
| 3.6 评审 | design 末尾评审记录与源码/语料检索：`=>` 用于属性访问器、`->` 用于 Lambda/函数/match 分支；语料无 `u => expr` | 暂缓简写，继续 `(u) -> expr`，不新增语法；C1 不依赖简写 |

补充定向回归与命令结果（全部 Release，日志位于本 change `logs/`）：

| 命令/范围 | 退出码 | 结果与日志 |
|---|---:|---|
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --configuration Release --filter "FullyQualifiedName~EnumDeclarationTests"` | 0 | 18 通过 / 0 失败 / 0 跳过（`stage3-parser-enum.log`） |
| `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --configuration Release --filter "FullyQualifiedName~Semantic"` | 0 | 62 通过 / 0 失败 / 0 跳过（`stage3-runtime-semantic-4.log`，在最终推断适配修改后重跑） |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --filter "FullyQualifiedName~FileConformanceBridgeTests"` | 0 | 213 通过 / 0 失败 / 0 跳过（`stage3-conformance-filebridge-2.log`，含新增两句法语料与刷新索引后） |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --configuration Release --filter "FullyQualifiedName~Stage3LspProtocolTests"` | 0 | 7 通过 / 0 失败 / 0 跳过（`stage3-lsp-protocol-3.log`，含快速连改用例） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --filter "FullyQualifiedName~Stage3CliIntegrationTests"` | 0 | 3 通过 / 0 失败 / 0 跳过（`stage3-cli-integration.log`） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --filter "FullyQualifiedName~LspClient_RealProcess_Stage3SemanticFix_ConfigSwitch_AndRename"` | 0 | 1 通过 / 0 失败 / 0 跳过（`stage3-desktop-lsp.log`） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --filter "FullyQualifiedName~ProcessRunner_ReportsOneBasedEditorLocation"` | 0 | 4 通过 / 0 失败 / 0 跳过（`stage3-ide-location-fix.log`；修复 `-s` 解析错误在 `OLD8_EDITOR_DIAGNOSTICS=1` 下输出完整路径、stderr 与 1-based 列后回归） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 0 | 74 通过 / 0 失败 / 0 跳过（`stage3-architecture.log`） |
| `npm test`（`vscode-old8lang`，内含 `tsc -p ./ && node test/run-tests.js`） | 0 | 语法/解析契约/设置信任/发现协议/签名重命名预览/workspace index/LSP stdio E2E/重启/重复关闭/DAP E2E 全部通过（`stage3-vscode-node.log`） |
| `python3 tests/Tools/refresh_resource_index.py` | 0 | `entries 1195, migrated 1049, new 342, removedTargets []`（`stage3-refresh-resource-index-2.log`） |
| `python3 tests/Tools/check_layout.py` | 0 | 布局检查通过（`stage3-check-layout-2.log`） |
| `git diff --check` | 0 | 无尾空白问题（`stage3-diff-check.log`；仅工作树卫生检查，不作为测试通过替代） |

### 23.3 三模式顺序与正式语料

新增/涉及语法按 Parser→解释→IL→VM 顺序验证：
- 枚举成员模式：Parser 单测 `EnumDeclarationTests` 18 通过；正式语料 `stage_3/enum_member_match.old8` 以 `-s`→`-f`→`-il`→`-vm` 逐级退出 0（`stage3-enum-match-{s,f,il,vm}.log`）。
- Lambda 调用上下文显式/省略：Parser 语料 `stage_3/c1_lambda_context.old8` 经 `-s`→`-f`→`-il`→`-vm` 逐级退出 0，三模式输出相同（`stage3-c1-conformance-{s,f,il,vm}.log`）；`FileConformanceBridgeTests` 213 项覆盖 manifest/resource 契约。
- 三模式诊断矩阵与执行前阻止由 `Stage3CliIntegrationTests.ThreeLevels_ThreeModes_FourInputs_BehaviorMatrix` 实跑覆盖。

### 23.4 3.6 Lambda 简写评审

结论见 design 末尾与 plan §8：暂缓 `u => expr`，保留 `(u) -> expr`。依据 `FatArrow` 已用于类访问器、`Arrow` 已用于函数/Lambda/RETURN 类型/分支，缺少消歧规则与显著收益；未新增关键字/Token/语法，旧语料零变化，C1 推断不依赖简写。

### 23.5 产品待决与既有差异（未自行改义）

- **枚举未声明数值跨模式行为不一致（既有问题，记录于 `changes/Todo.md`）**：向 `func Label(c: Color)` 传入原始整数 `99`，解释/VM 运行时报类型错误而 IL 因既有隐式 int↔enum 转换接受；`99 as Color` 解释/VM 为 null 而 IL 报空引用；`Color(99)` 三方报错文案不同。静态分析保持枚举开放域并要求 `default` 兜底，未断言未声明数值的具体运行结果。此为既有运行时差异，本轮未修改运行时或统一语义，待产品决定枚举封闭性与三模式统一策略。
- 未观察到需要产品选择的新增歧义；默认 `dynamic` 行为保持。

### 23.6 未验证 UI 与边界

- 已跑真实协议/进程路径：LSP 进程测试、桌面 `LspClient` 实进程（`IdeFormattingAndCodeActionTests`）、VS Code 的 `vscode-old8lang/test/run-tests.js`（真实 LanguageServer/App 二进制经 vscode-jsonrpc/stdio 通信）。
- **未验证**：未启动实际 VS Code Extension Host 窗口进行手工交互（补全/内联提示/快速修复/撤销的可视 UI），未启动桌面 Avalonia IDE 窗口进行手工 UI 验收，未在真实用户/生产数据上验证。`vscode-old8lang` 的 node harness 与桌面实进程测试只证明协议与客户端发送/接收/应用逻辑，不等于 UI 手工验收；不将单测冒充实际 UI 结果。
- 未运行性能档/环境依赖档；性能阈值与冷启动/暖编辑数字未作为本轮验收依据。

### 23.7 默认七项目门禁（R1 前旧结果，已作废）

> 以下结果早于 R1 修复，不再代表当前工作树；当前有效门禁见 §24.4。

- 命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
- 最终结果：退出码 `0`（`logs/stage3-default-gate.exit` 记录 `0`；完整输出 `logs/stage3-default-gate.log`），runId `20261218T010124Z-f90b8ef4`，产物目录 `tests/artifacts/20261218T010124Z-f90b8ef4/`（`summary.json`、各项目 `results.trx`/`console.log`）。
- 七项目汇总：总计 7077，通过 7075，失败 0，跳过 2。Parser 1319/1319；Conformance 1243/1243；Runtime 385/385；Backends 2743 总计、2741 通过、2 跳过（既有栈溢出深递归/无限递归跳过）；Libraries 170/170；LanguageServer 754/754；Integration 463/463。`knownFailures`/`failures`/`infrastructureErrors` 均为空，Release 构建 0 警告 0 错误。
- 首轮门禁（`logs/stage3-default-gate-run1-failed.{log,exit}`，退出码 1）暴露 `ProcessRunner_ReportsOneBasedEditorLocation` 失败：`SyntaxTestCommand` 在 `OLD8_EDITOR_DIAGNOSTICS=1` 时错误输出到 stdout、使用相对路径且列未转为 1-based。已修复为 stderr + 完整路径 + `Column + 1`，定向回归 `logs/stage3-ide-location-fix.log` 4/4 通过。
- 第二轮门禁（`logs/stage3-default-gate-run2-failed.{log,exit}`，退出码 1，runId `20261218T005725Z-aca0bc1a`）仅失败既有间歇项 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero`（`CompileChurnRunner` 进程级可收集程序集计数受并行影响，已在 `changes/Todo.md`「门禁稳定性观察（2026-12-16）」登记）；该用例隔离重跑通过（`logs/stage3-compile-churn-targeted.log`，退出码 0，1/1），未修改该无关测试。第三轮完整门禁全绿即上述结果。
- 未以旧 3.0 门禁代替；`git diff --check` 仅为工作树卫生检查，不作为测试通过证据。

## 24. 2026-12-18 第三阶段审核修复 R1（分派 `OLD8-S3-31-36-01`）

审核报告：`evidence/stage3-review-r1.md`（Codex 直接安排的 agy 全量只读审核）。已逐项复现核实并修复全部 P0/P1/P2；修复后未提交、未推送、未切分支/建工作树、未调用其他代理或进入第四阶段/VM 独立提速/IDE 独立方案，未修改用户拥有的 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 文档示例段。默认检查级别仍为 `dynamic`，保留旧行为；Lambda 简写仍暂缓。

### 24.1 审核问题对应修复与回归

| 审核项 | 核实与修复 | 回归证据 |
|---|---|---|
| P0-1 平行语义系统/C1 后端未接通 | 静态分析改为实际调用共享 `TypeConstraint`/`TypeConstraintSolver`、`TypeUnifier.FindLogicalCommonType`、`GenericTypeInference.TryMatchTypePattern`/`InferTypeArgumentsFromPatterns`、`TypeAnnotationManager`，以 `StaticType.ToTypeInfo`/`FromTypeInfo` 桥接共享 `ITypeInfo`；符号身份经 `ResolveSnapshotIdentity` 读取 3.0 `SemanticAnalysisSnapshot`；LSP `Stage3SemanticService` 复用 `ReadOnlySemanticModelBuilder.Build` 并把快照与绑定推断注入 `StaticSemanticOptions`。C1 调用上下文推断接入解释/IL/VM 实际路径（`GenericMethodSpecializer`、`BytecodeVisitor.Generics`、`BytecodeCompiler`、`TypeInferenceVisitor`、`CompilerVisitor`），新增 `STAGE3-C1-GENERIC-LAMBDA`/`STAGE3-C1-LAMBDA-CONTEXT`/`STAGE3-ENUM-MATCH`/`STAGE3-ENUM-GUARD` 正式语料。 | `Stage3MatrixTests` 55/55 通过（含 `C1_GenericFunctionWithLambda_UsesCallContextAndSharedConstraintSolution`）；Conformance 全量 1247/1247 通过（三模式执行泛型 Lambda 显式/省略注解对照、`MapOne(u, (x) -> x.name)` IL/VM 均通过）。 |
| P0-2 `const` 全面误报 | 解析 `name : const <- expr` 为只读绑定，不把 `const` 当类型名；修正局部/参数可变性与闭包失效规则。 | `C2_ConstReadonlyBinding_ValidDeclarationAndReassignmentRejected`、`C2_WhileExit_TryExceptionEdge_AndDelayedClosure_AllWithdrawNullProof` 通过；CLI 3 级 × 3 模式矩阵通过。 |
| P0-3 枚举缺支快速修复破坏语义 | 缺支修复生成 `Color.Blue` 限定成员；`ValidateQuickFix` 重新解析并复验无新增错误/不可达破坏。 | `Stage3LspProtocolTests` 11/11，含 `CodeAction_EnumQualifiedFix_OnCrLfWithBracesInLiterals_AppliesCleanlyAndUndoes`；`C3_EnumQualifiedQuickFix_ReanalysisHasNoNewWarnings` 通过。 |
| P1-1 Lambda 重载恒歧义 | `TrialCandidate` 按实际参数/返回冲突与 Lambda 分析结果返回有效性与原因，候选试验诊断回滚不泄漏。 | `C1_LambdaOverload_ExplicitTypesSelectDistinctCandidates`、`C1_OverloadSelection_DoesNotLeakTrialDiagnostics` 通过。 |
| P1-2 C2 三类健全性漏洞 | 修复 `while` 退出：条件前提只在循环体应用、退出合并不将真条件证明带入；`try/catch` 异常边撤销块内已发生写入；闭包定义与后续调用撤销捕获可变量证明。 | `C2_WhileExit_TryExceptionEdge_AndDelayedClosure_AllWithdrawNullProof`、`C2_CatchWrite_WithdrawsProof`、`C2_FinallyWrite_WithdrawsProof` 通过。 |
| P1-3 枚举前缀剥离/缓存只写不读/LSP 未注入模块 | 枚举模式标签保留限定类型，跨枚举同名成员不互相覆盖；`StaticSemanticAnalysisCache.TryGetModule` 真正读取并随模块摘要内容变更失效；LSP 注入支持未保存文本的 `ModuleProvider`。 | `C3_CrossEnumQualifiedLabels_DoNotCoverOtherEnumMembers`、`C3_CrossFileNewEnumMember_InvalidatesCachedModuleSummary`、`C4_ModuleSummaryCache_HitsOnUnchangedAndInvalidatesOnContentChange`；`Stage3LspProtocolTests.UnsavedImportedModule_OpenAndChangeAreReflectedInDiagnostics`。 |
| P1-4 C5 补全/签名/悬停/required/record/名元组重命名缺口 | 复用既有 `CompletionHandler`/`SignatureHelpHandler`/`HoverHandler`/`RenameHandler` 与 `BindingResolver`/`TypeResolver`/`CallResolutionService`/`StructuralRenameService`；集合回调省略 Lambda 参数成员补全；签名与悬停展示 record/required/具名元组信息；重命名覆盖 record 字段、`with` 更新/初始化器与具名元组标签并做版本化编辑和一次撤销；静态分析补 `required` 对象初始化器与 record `with` 更新类型检查；具名元组源码位置在 LSP 层通过内部元数据读取（`FieldNamePositions` 为 `internal` + `InternalsVisibleTo("Old8Lang.LanguageServer")`），不改变 Parser AST Golden。 | `Stage3MatrixTests.C5_RequiredPropertyAndRecordWith_ReportMismatchesAndAllowValidForms`；`Stage3LspProtocolTests` 11/11（含 `Completion_InCollectionCallback_ResolvesOmittedLambdaParameterMembers`、`RecordNamedTupleCompletionHoverSignatureAndStructuralRename_EndToEnd`、`Rename_...`）；门禁 Integration 464/464 含真实 LSP 进程测试。 |
| P1-5 CLI 缺文件名崩溃 | `-f`/`-il`/`-vm`/`-c` 统一校验缺失文件参数，输出明确中文错误并退出 1，无未处理异常。 | `Stage3CliIntegrationTests.MissingFileArguments_CheckTargetAndCompilerAlias_AreHandledExplicitly` 通过（共 4 项 CLI 集成测试）。 |
| P2-1 CRLF/括号扫描 | 快速修复扫描按规范化前偏移与 token 扫描跳过字符串/注释/brace。 | `CodeAction_EnumQualifiedFix_OnCrLfWithBracesInLiterals_AppliesCleanlyAndUndoes` 通过。 |
| P2-2 诊断零宽区间 | 诊断根据源码范围和关键字/参数位置生成非零宽度范围。 | `P2_DiagnosticRangesHaveNonZeroWidth` 通过。 |
| P2-3 纯互递归绕过环检测 | 推断前不提前写入已分析集合，环检测 `_activeInferenceKeys` 正确触发 `O8-TYPE-003`。 | `P2_PureMutualRecursionWithoutAnnotations_ReportsInferenceCycle` 通过。 |
| P2-4 枚举常量模式守卫 | `PrimaryParser.PatternMatching.cs` 支持 `case Color.Red if cond -> ...`；解释器 `MatchCaseRuntimeExtensions` 与 VM `BytecodeVisitor.Expressions.Conditional` 对 `PatternType.Value` 真正计算守卫；新增正式语料 `Conformance/stage_3/enum_guard_match.old8`（`STAGE3-ENUM-GUARD`）。 | Parser Guard 解析测试通过；Conformance 1247/1247 三模式输出 `red-guard`、`red-default`、`blue`、`STAGE3_ENUM_GUARD_OK`，退出 0。 |
| P2-5 `check --target` 与显式目标 | `CheckCommand` 支持 `--target f|il|vm`，缺失/非法值报错；`ExplicitTargetRequested` 传入分析器，在 Dynamic/Strict 下启用模式诊断。 | `Stage3CliIntegrationTests` 4/4（`check --target f/il/vm`、缺失/非法 target）；`C4_ExplicitTarget_EnablesModeDiagnosticsInDynamicAndStrict`。 |

补充说明：
- 首轮 R1 完整门禁 `r1-default-gate-20261218T031356Z.log` 退出 1，原因一是此前为 LSP 补全在 Parser 表达式 Lambda `BlockStatement` 写入 `EndPosition` 导致 Parser Golden 11 个文件漂移，原因二是既有已知间歇 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero`。已撤回 Parser `EndPosition` 改动，改为 `StructuralRenameService` 元组位置内部可见且 `SymbolTableBuilder.CreateLambdaRange` 在 LSP 层按 token 计算表达式 Lambda 作用域范围，Parser Golden 恢复 8/8 通过；`CompileChurn` 为无关既有间歇项（`changes/Todo.md` 已有登记），未修改该测试。最终门禁重新运行全绿。
- `SymbolTableBuilder.cs` 的 record 字段/属性/方法可见性与 `Stage3SemanticService` 的语义接入为 R1 改动；`Docs/CHANGELOG.md` 仅记录语法/API 外部可见变化。

### 24.2 阶段矩阵逐项回归（R1 修复后）

| 矩阵 | 验证内容 | 结果 |
|---|---|---|
| C1 显式/省略注解对照、调用上下文、泛型/Lambda/返回/重载/递归 | `Stage3MatrixTests` R1 新增：泛型 Lambda 调用上下文、显式类型 Lambda 重载唯一性、嵌套泛型、递归终止/纯互递归环报告；Conformance 三模式 `STAGE3-C1-LAMBDA-CONTEXT` / `STAGE3-C1-GENERIC-LAMBDA`。 | 通过，三模式输出一致；Parser Golden 无变化。 |
| C2 const、可空流、while/try/catch/闭包失效、修复 | `Stage3MatrixTests` C2 系列含早退、or/xor、while 退出发起、catch/finally 异常边、延后闭包、nested if、merge、repeated getter、安全访问/合并；`C2_ConstReadonlyBinding_...`。 | 通过。 |
| C3 穷尽性、guard、不可达、枚举开放域、跨枚举隔离、quickfix | `Stage3MatrixTests` C3 系列；`C3_EnumConstantPatternGuard_ParsesAndParticipatesInCoverage`；Conformance `STAGE3-ENUM-MATCH` 与 `STAGE3-ENUM-GUARD`（解释/IL/VM 均实跑）。 | 通过，缺支快速修复应用后复验无新增诊断。 |
| C4 3 级 × 3 模式、配置优先级、旧开关、导入、项目隔离、无执行检查、纯解析、`--target` | `Stage3MatrixTests` C4 系列；`Stage3CliIntegrationTests` 4 个测试覆盖真实 CLI 进程矩阵（Dynamic/Checked/Strict × `-f`/`-il`/`-vm`、合法/冲突/漏分支/动态边界、CLI/文件头/项目配置优先级、`--no-type-check` 与显式冲突、项目 A/B 隔离、导入独立文件头与模块提供者、`check`/`-s` 无副作用、`--target`、`-c` 别名）。 | 通过，退出码与输出/诊断严重度符合矩阵；`-s` 纯解析不执行。 |
| C5 补全/签名/悬停/内联/修复/重命名/版本/撤销 | `Stage3LspProtocolTests` 11 项覆盖回调成员补全、签名帮助、悬停、record/required 初始化器、record with、具名元组重命名、诊断版本化、快速连续修改、模式切换、只读/过期拒绝、撤销；`IdeFormattingAndCodeActionTests` 真实 LSP 进程；`vscode-old8lang npm test` 协议/语法/E2E。 | 通过；实际 UI 见 §24.6。 |
| 3.5 兼容与旧行为 | 默认 `dynamic` 不产生新拒绝，旧 LSP/CLI/语法测试全量通过，`#！typecheck` 等语法登记未新增关键字/Token。 | 通过（全量门禁各项目 0 失败）。 |
| 3.6 Lambda 简写评审 | 仅评审暂缓，无新语法。 | 保持暂缓，见 design 与 §23.4。 |

### 24.3 专项与最终门禁记录（Release）

| 命令 | 退出码 | 结果与日志/产物 |
|---|---:|---|
| `dotnet build Old8Lang.slnx -c Release -v:q` | 0 | 构建成功，0 错误（`logs/r1-build-20261218T032226Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-build --filter "FullyQualifiedName~ParserDifferentialTests"` | 0 | 8/8 通过（`logs/r1-parser-differential-20261218T032235Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-build --filter "FullyQualifiedName~EnumDeclarationTests"` | 0 | 18/18 通过（`logs/r1-parser-20261218T031100Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --no-build --filter "FullyQualifiedName~Stage3MatrixTests"` | 0 | 55/55 通过（`logs/r1-runtime-20261218T031101Z.log`） |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --filter "FullyQualifiedName~Stage3LspProtocolTests"` | 0 | 11/11 通过（`logs/r1-lsp-stage3-20261218T032237Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~Stage3CliIntegrationTests"` | 0 | 4/4 通过（`logs/r1-cli-20261218T031105Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~LspClient_RealProcess_Stage3SemanticFix_ConfigSwitch_AndRename"` | 0 | 1/1 通过（`logs/r1-desktop-lsp-20261218T031335Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 0 | 74/74 通过（`logs/r1-architecture-20261218T031337Z.log`） |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-build` | 0 | 1247/1247 通过（`logs/r1-conformance-20261218T032241Z.log`，含 `STAGE3-ENUM-GUARD`） |
| `(cd vscode-old8lang && npm test)` | 0 | 语法/解析契约/设置信任/发现协议/签名重命名预览/workspace index/LSP stdio E2E/重启/重复关闭/DAP E2E 全部通过（`logs/r1-vscode-node-20261218T032752Z.log`） |
| `python3 tests/Tools/refresh_resource_index.py --check` | 0 | 资源索引校验通过：1393 个文件（`logs/r1-final-checks` 仅见命令行输出；索引已刷新并登记 `STAGE3-ENUM-GUARD`） |
| `python3 tests/Tools/check_layout.py` | 0 | 布局检查通过 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 0 | 最终门禁全绿，runId `20261218T032411Z-179e5945`，产物 `tests/artifacts/20261218T032411Z-179e5945/`；日志 `logs/r1-default-gate-20261218T032411Z.log`、`.exit`=0 |

最终门禁七项目汇总（`summary.json`）：

| 项目 | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Parser | 1319 | 1319 | 0 | 0 |
| Conformance | 1247 | 1247 | 0 | 0 |
| Runtime | 397 | 397 | 0 | 0 |
| Backends | 2743 | 2741 | 0 | 2（既有深递归栈溢出跳过） |
| Libraries | 170 | 170 | 0 | 0 |
| LanguageServer | 758 | 758 | 0 | 0 |
| Integration | 464 | 464 | 0 | 0 |
| 合计 | 7098 | 7096 | 0 | 2 |

`knownFailures`、`failures`、`knownDefectRecovered`、`emptyProjects`、`infrastructureErrors` 均为空；最终门禁退出码 `0`。

### 24.4 更正此前声明

- §23 的 R1 前记录中，`Stage3LspProtocolTests` 7 项、`Stage3CliIntegrationTests` 3 项、Runtime Semantic 62 项等为实际执行过的旧版本计数，R1 后对应专项已扩展为 `Stage3LspProtocolTests` 11 项、`Stage3CliIntegrationTests` 4 项、`Stage3MatrixTests` 55 项；最终门禁 Runtime 共 397 项全部通过。不再将 §23 的 7/3/62 作为最终覆盖数。
- §23.7 旧门禁 `20261218T010124Z-f90b8ef4` 与 R1 首轮失败门禁 `20261218T031356Z` 均不得替代 §24.3 最终门禁；当前验收只认最终门禁 `20261218T032411Z-179e5945` 与对应专项。
- 未再使用 `git diff --check` 作为测试通过证据；工作树卫生仅作为辅助核对。

### 24.5 未验证项（禁止以单测冒充实际 UI）

- 已实际执行：真实 LSP stdio 协议（`Stage3LspProtocolTests` 与 `vscode-old8lang` node harness）、桌面集成测试中的真实 `Old8Lang.App`/LSP 进程与 `LspClient`（`IdeFormattingAndCodeActionTests`）、真实 CLI 进程矩阵（`Stage3CliIntegrationTests`）。
- **仍未验证**：实际 VS Code Extension Host 窗口手工交互 UI（补全列表呈现、悬停/签名弹窗、快速修复与一次撤销的可视行为）、桌面 Avalonia IDE 窗口手工 UI 验收、真实用户/生产数据。上述 proto/进程测试仅验证协议与客户端逻辑，不声明等价 UI 验收。
- 未运行性能档/环境依赖档；未修改全局配置、未切分支/工作树、未调用其他代理/审核、未提交/推送。

### 24.6 产品待决项

- **枚举未声明数值跨模式既有差异**：`99`/`99 as Color`/`Color(99)` 在解释/VM 与 IL 行为不同（详见 §23.5 与 `changes/Todo.md` 第三阶段验证段）。静态分析按开放域要求兜底分支，未自行修改运行时或统一语义；需产品决定枚举封闭性、未声明数值是否报错及三模式统一策略。
- **Lambda 简写 `u => expr`**：结论仍为暂缓，保持 `(u) -> expr`，未新增语法；若未来启用需独立评审消歧规则与迁移方案。
- 除此之外未发现需要产品选择的新增歧义；R1 范围内用户拥有的并发文档改动保持未动。

## 25. 2026-12-18 第三阶段审核修复 R2（分派 `OLD8-S3-31-36-01`）

审核报告：`evidence/stage3-review-r2.md`（Codex 直接安排的 agy 对 R1 修复后完整最终 diff 的全量只读复审）。R1 原 3 项 P0、5 项 P1、5 项 P2 反例均复验通过，R2 新暴露 2 项 P1 阻断与 1 项 P2；本轮逐项复现核实、按根因统一修复并补回归。默认 `dynamic` 行为不变；未修改用户拥有的 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 文档示例段；未调用其他代理、审核、提交、推送、建分支/工作树，未进入第四阶段/VM 独立提速/IDE 独立方案。R1 门禁 `20261218T032411Z-179e5945` 早于 R2 修改，不再作为当前工作树验收证据。

### 25.1 R2 三项修复与根因

| 审核项 | 复现与根因 | 统一修复 | 回归证据 |
|---|---|---|---|
| R2-P1-1（P1）泛型推断未先非 Lambda 后 Lambda；`list<User>` 泛型投影解释/IL 失败而 VM 通过 | 复现：`MapRev((x) -> x.name, u)` 三模式失败；`Names({User...})` 经 `MapList(users, (u) -> u.name)` 仅 VM 输出 `["Alice", "Bob"]`，解释/IL 报无法推断 `MapList`。根因：`GenericTypeInference.InferTypeArgumentsFromParameters` 单趟从左到右遍历未区分非 Lambda/Lambda；解释器 `ListLangValue` 未携带元素类型；IL `GenericMethodSpecializer` 经 `TypeInferenceVisitor` 将 `list<User>` 降级为 CLR `List<object>`→`list<any>`；`FuncLangValue.InstantiateGeneric` 未保留类型实参映射与外层作用域/闭包元数据。 | `GenericTypeInference` 两阶段约束（先非 Lambda/receiver，后 Lambda）并采用事务性试用映射与候选隔离；`ListLangValue`/`ArrayLangValue` 增加元素类型元数据，`CollectionTypeValidator`、`GenericTypeInference`、`GenericMethodSpecializer` 保留 `list<T>`/数组元素类型与源码类型名（CLR 类型仅作回退）；`FuncLangValue.InstantiateGeneric` 保留 `TypeArgumentMapping`、声明类、捕获作用域/管理器/帧等；`GenericTypeResolver.ResolveSourceTypeName` 在嵌套显式泛型调用（如特化函数体内 `identityExplicit<T>`）中把当前泛型上下文的类型参数解析为实际源码类型名，避免 `identityExplicit$T` 跨实例共享错误特化；`StaticSemanticAnalyzer.Expressions.cs` 复用同一共享推断，按候选隔离推断映射并回滚试用诊断/证据/计数。新增 `STAGE3-C1-CONSTRAINTS` 语料覆盖先 Lambda/后 Lambda、反转参数 `MapListRev`、中段 Lambda `ApplyRev`、嵌套 `list<list<User>>`、空集合及显式/省略注解对照、同名内外作用域；Runtime 测试断言 `MapRev`→`string`、`MapList`/`MapListRev`→`list<string>`、`ApplyRev`→`string`、`NamesNested`→`list<list<string>>`、参数 `x`→`User`/`s`→`string`/`g`→`list<User>`、`emptyUsers`→`list<User>`，显式 `x` 证据为 `ExplicitAnnotation`、省略不为 `ExplicitAnnotation`。 | 正式语料 `-s`/`-f`/`-il`/`-vm` 逐级退出 0 且三模式输出一致（含 `STAGE3_C1_CONSTRAINTS_OK`）；`R2_C1_GenericInference_NonLambdaFirstAndCollectionElementTypes_PreserveEvidence` 通过；全量 Conformance 纳入门禁。 |
| R2-P1-2（P1）CLI `check --target il` 对 `import "Gui"` 未报 `O8-MODE-001`，与 LSP 不一致 | 复现：`check script --target il --type-check strict` 退出 0 无 `O8-MODE-001`，LSP 同源码报告。根因：CLI `StaticSemanticAnalyzer.ProcessImport` 未共享 LSP/3.0 的后端受限模块规则，且 LSP 模式诊断范围由 token 扫描与 CLI 原字段不一致。 | 新增共享 `Old8Lang.Runtime/Semantic/StaticModeCompatibility`，从 `StandardLibraryRegistry` 元数据读取 `InterpreterOnly`/`StaticInterpreterOnly` 模块并统一产生规则（模块名、模式、`O8-MODE-001`、来源 `Old8Lang Mode`、类别 `mode`、消息与范围 `Column + Length`）；CLI `StaticSemanticAnalyzer.ProcessImport` 与 LSP `ReadOnlySemanticModelBuilder.BuildModeLimitations` 均通过 `GetImportRestriction`/`FindImportRestrictions` 复用，不复制模块名单。LSP `DiagnosticInfo` 新增可选 `EndLine`/`EndColumn`，`Stage3SemanticService.AppendDiagnostics` 写入共享诊断范围，`DiagnosticRangeMapper.GetRange` 优先使用显式范围（含跨行、行尾钳制与旧 token 回退）。 | `CheckImportModeRestriction_SharedAcrossTargetsAndLevels_IsSideEffectFree`：3 目标（`f`/`il`/`vm`）× 3 级别（`dynamic`/`checked`/`strict`）真实 CLI 进程；`f` 不报 `O8-MODE-001` 且退出 0；`il`/`vm` 在 strict 退出 1 报 `error O8-MODE-001`、dynamic/checked 退出 0 报 `warning O8-MODE-001`，精确匹配目标消息与 `(1:7)`，且标记文件未生成、无 `RAN_GUI`；`-s` 退出 0 纯解析不报模式诊断无副作用。LSP 协议测试断言单条 `O8-MODE-001`、来源 `Old8Lang Mode`、IL/VM 精确消息、范围 `(0,7)..(0,10)`，切回 `interpreter` 后清空。 |
| R2-P2-1（P2）无守卫 `Color.Red` 后同标签带 guard 分支未报不可达 | 复现：`case Color.Red -> 1; case Color.Red if flag -> 2; case _ -> 0` 未报 `O8-UNR-001`。根因：`StaticSemanticAnalyzer.Checks.cs` 对已覆盖标签判断带 `!info.HasGuard` 豁免，遮蔽了后续同标签分支无论是否有守卫均不可达的事实。 | 移除 `!HasGuard` 豁免；仅当标签未被无守卫分支覆盖时才允许后续分支可达；反向 `case Color.Red if flag` 在前、无守卫在后时不误报。 | `R2_C3_UnguardedThenGuardedSameEnumLabel_ReportsUnreachableAcrossLevels`：无守卫后带守卫恰报 1 条 `O8-UNR-001`，Strict 为 Warning（第 5 行）、Checked 为 Information、Dynamic 不报；反向顺序无不可达且无错误。 |

### 25.2 阶段矩阵逐项复核（R2 修复后）

| 矩阵项 | 验证内容与证据 | 结论 |
|---|---|---|
| 显式/省略注解对照、参数顺序、嵌套/空集合、明确类型证据 | `Stage3MatrixTests` R2 测试 + `STAGE3-C1-CONSTRAINTS` 三模式输出；显式 `(x:User)` 与省略 `(x)` 均可解且证据区分 `ExplicitAnnotation`，空 `list<User>` 保留元素类型，嵌套 `list<list<User>>` 投影保留嵌套类型 | 通过 |
| 泛型 Lambda 三后端元数据流与解释/IL/VM 一致性 | 正式语料 `-s`→`-f`→`-il`→`-vm` 逐级退出 0；`MapList`/`MapListRev`/`MapRev`/`ApplyRev`/`NamesNested` 解释、IL、VM 输出与预期一致；IL 不再降级 `list<User>` 为 `list<any>` | 通过 |
| 递归、重载候选隔离与终止/歧义 | R1 既有 `C1_...` 与 R2 同一 `StaticSemanticAnalyzer.Expressions.cs` 候选试用映射/回滚路径；全量 `Stage3MatrixTests` 通过 | 通过 |
| 可空流失效 | R1 既有 C2 系列测试与 CLI 3 级 × 3 模式矩阵继续通过 | 通过 |
| 穷尽性、guard、不可达与枚举开放值 | R2 无守卫后带守卫不可达三级别回归 + R1 既有 C3 穷尽/guard/开放域/跨枚举/quickfix 回归 | 通过 |
| CLI `check --target` 与 LSP 模式诊断一致性/诊断身份范围 | CLI 3×3 目标×级别实测与 LSP 协议精确消息/来源/范围断言；共享 `StaticModeCompatibility`，无模块名单复制 | 通过 |
| 3 级 × 3 模式、旧开关优先级、配置与项目隔离、导入上下文 | `Stage3CliIntegrationTests` 5 项全部通过（含 `Dynamic/Checked/Strict × -f/-il/-vm` 四类输入矩阵、`#!typecheck`/`o8package.json`/`--type-check`/`--no-type-check` 优先级与冲突、项目隔离、导入文件独立文件头与模块提供者） | 通过 |
| `-s` 纯解析与 `check` 无副作用 | CLI 集成测试断言 `check`/`-s` 不执行脚本、不写标记文件；`-s` 对 `import "Gui"` 不产生 `O8-MODE-001` | 通过 |
| 真实 LSP 协议、桌面实进程、VS Code 协议入口 | `Stage3LspProtocolTests` 11/11、`IdeFormattingAndCodeActionTests` 9/9、`vscode-old8lang npm test` 全部通过；实际 UI 未验证项同 §24.5 | 协议/入口通过，UI 未验证 |
| 3.6 Lambda 简写 | 仍暂缓，无新语法/关键字/Token，未修改 `Old8Lang.Core` | 保持暂缓 |

### 25.3 定向自测命令、退出码与日志（Release）

| 命令/范围 | 退出码 | 结果与日志（`logs/`） |
|---|---:|---|
| `dotnet build Old8Lang.slnx -c Release` | 0 | 构建成功，2 既有警告，0 错误（`stage3-r2-build-release.log`） |
| `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --filter "FullyQualifiedName~R2_"` | 0 | 2/2 通过（`stage3-r2-runtime-targeted.log`） |
| `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --filter "FullyQualifiedName~Semantic"` | 0 | 76/76 通过（首次 `stage3-r2-runtime-semantic-all.log`；泛型解析修复后重跑 `stage3-r2-runtime-semantic-all-2.log`，76/76） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Stage3CliIntegrationTests"` | 0 | 首次因测试误断言 `-s` 输出不含字符串字面量而失败（`stage3-r2-cli-targeted.log`），修正测试断言后 5/5 通过（`stage3-r2-cli-targeted-2.log`）；泛型解析修复后重跑 5/5（`stage3-r2-cli-targeted-3.log`） |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~Stage3LspProtocolTests"` | 0 | 11/11 通过（`stage3-r2-lsp-targeted.log`；泛型解析修复后重跑 `stage3-r2-lsp-targeted-2.log`，11/11） |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~IdeFormattingAndCodeActionTests"` | 0 | 9/9 通过（`stage3-r2-desktop-lsp-targeted.log`；修复后重跑 `stage3-r2-desktop-lsp-targeted-2.log`，9/9） |
| `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~GenericInferenceRetainedTests"` | 0 | 1/1 通过（首轮门禁回归修复后定向验证，`stage3-r2-backends-generic-retained.log`） |
| `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ScenarioInventoryTests"` | 0 | 1/1 通过（`stage3-r2-scenario-inventory.log`） |
| `python3 tests/Tools/update_scenario_catalog.py` | 0 | 场景目录已更新（`stage3-r2-update-scenario-catalog.log`） |
| `python3 tests/Tools/refresh_resource_index.py` | 0 | 资源索引已刷新（`stage3-r2-refresh-resource-index.log`） |
| `python3 tests/Tools/refresh_resource_index.py --check` | 0 | 资源索引校验通过：1394 个文件（`stage3-r2-refresh-resource-index-check.log`） |
| `python3 tests/Tools/check_layout.py` | 0 | 布局检查通过（`stage3-r2-check-layout.log`） |
| `(cd vscode-old8lang && npm test)` | 0 | 全部 node 协议/语法/E2E 测试通过（`stage3-r2-vscode-node.log`；修复后重跑 `stage3-r2-vscode-node-2.log`） |

说明：`stage3-r2-conformance-constraints.log` 的筛选未匹配到用例（退出 0 但无测试执行），不作为证据；`STAGE3-C1-CONSTRAINTS` 由以下直接运行与最终门禁 Conformance 项目覆盖。

### 25.4 正式语料 `STAGE3-C1-CONSTRAINTS` 顺序实测

文件：`tests/TestFiles/Conformance/stage_3/c1_generic_constraints.old8`，登记于 `manifest.json`（模式 `Interpreter`/`Il`/`Vm`），期望输出：

```text
Alice
Alice
["Alice"]
["Alice"]
["Alice"]
Alice!
[["Alice"]]
[]
[]
["Alice"]
[["Alice"]]
STAGE3_C1_CONSTRAINTS_OK
```

逐级实测记录（手动直接运行 Release 产物，日志见 `stage3-r2-constraints-{s,f,il,vm}.log`）：`-s`、`-f`、`-il`、`-vm` 均退出 0；三种执行模式输出与期望完全一致。

### 25.5 首轮门禁失败与回归修复

- 首轮完整门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（日志 `logs/stage3-r2-full-gate.log`，runId `20261218T042542Z-2115cbb4`）退出码 1：Parser 1319/1319、Conformance 1249/1249、Runtime 399/399、Libraries 170/170、LanguageServer 758/758、Integration 465/465 全部通过，Backends 失败 1 项（2740 通过、1 失败、2 既有跳过）：`Old8Lang.Tests.Compiler.Types.GenericInferenceRetainedTests.ImplicitTypeArguments_RecursiveAndForwardingTiers_AllModes`，`relay("hi")` 触发 `InvalidProgramException`（`relay_string`）。
- 根因：R2 为保留 `list<User>` 源类型名引入特化键后，特化函数体内的显式泛型调用 `identityExplicit<T>` 直接以 AST 字面量 `T` 生成 `sourceTypeNames`，导致 `identityExplicit$T` 被不同外层实例（int/string）共享并复用错误签名的特化方法。
- 修复：`GenericTypeResolver.ResolveSourceTypeName` 按当前泛型上下文解析类型实参（`T`→外层实际 `int`/`string`，`list<T>`→`list<...>`），`HandleGenericFunctionCall` 在构建 `sourceTypeNames` 时优先通过 `local.CurrentGenericTypeResolver` 解析。
- 复验：上述 Backends 用例定向通过（`logs/stage3-r2-backends-generic-retained.log`），并重跑 `STAGE3-C1-CONSTRAINTS` 四级与 Runtime/CLI/LSP/桌面/VS Code 专项均退出 0；首轮失败门禁不得作为验收证据，最终门禁见 §25.6。

### 25.6 R2 最终门禁与停写交接

- 命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
- 结果：退出码 `0`；日志 `logs/stage3-r2-full-gate-2.log`（末尾 `EXIT:0`）；runId `20261218T043105Z-9070f6af`；产物目录 `tests/artifacts/20261218T043105Z-9070f6af/`（含 `summary.json`、`run-plan.json` 及各项目 `results.trx`/`console.log`）。
- Release 构建：0 警告、0 错误。
- 七项目汇总（`summary.json`）：

| 项目 | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Parser | 1319 | 1319 | 0 | 0 |
| Conformance | 1249 | 1249 | 0 | 0 |
| Runtime | 399 | 399 | 0 | 0 |
| Backends | 2743 | 2741 | 0 | 2（既有深递归/无限递归栈溢出跳过） |
| Libraries | 170 | 170 | 0 | 0 |
| LanguageServer | 758 | 758 | 0 | 0 |
| Integration | 465 | 465 | 0 | 0 |
| 合计 | 7103 | 7101 | 0 | 2 |

`knownFailures`、`failures`、`knownDefectRecovered`、`emptyProjects`、`infrastructureErrors` 均为空；最终门禁退出码 `0`。该门禁覆盖 R2 全部修改（生成于最后一次代码写入之后），包含 `STAGE3-C1-CONSTRAINTS` 三模式 Conformance、R2 新增 Runtime/CLI/LSP 回归及首轮回归的 `GenericInferenceRetainedTests`。

### 25.7 R2 未验证项、产品待决与停写声明

- 实际验证：真实 CLI 进程 3 级 × 3 模式矩阵与 `check`/`-s` 无副作用、真实 LSP 协议 `Stage3LspProtocolTests`、桌面 `LspClient` 实进程集成（`IdeFormattingAndCodeActionTests`）、VS Code node 协议/E2E harness、Parser→解释→IL→VM 正式语料顺序实测及默认七项目门禁。
- **未验证**：实际 VS Code Extension Host 窗口手工交互 UI（补全列表、悬停/签名弹窗、快速修复与一次撤销的可视行为）、桌面 Avalonia IDE 窗口手工 UI 验收、真实用户/生产数据；未运行性能档/环境依赖档。单测/协议测试不冒充实际 UI 验收（同 §24.5）。
- **产品待决项**（未自行改义）：
  - `Gui` 等模块元数据存在 `InterpreterOnly` 与 `StaticInterpreterOnly` 两个标志；本轮共享规则同时尊重两者，保持 LSP 既有 `O8-MODE-001` 行为。若产品意图区分“运行期仅解释”与“静态仅解释”，需明确元数据口径。
  - 枚举未声明数值跨模式既有差异（§23.5、`changes/Todo.md`）；静态分析保持枚举开放域并要求兜底。
  - Lambda 简写 `u => expr` 仍按 3.6 评审暂缓，未新增语法/关键字/Token；若启用需独立评审消歧与迁移。
- 停写声明：R2 全部问题已处理并完成定向自测与新门禁；未提交、未推送、未建分支/工作树、未调用其他代理/审核、未修改全局配置、未进入第四阶段/VM 独立提速/IDE 独立方案；用户拥有的 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 文档示例段保持未修改。现已停止写入，交 Codex 直接安排 agy 全量只读复审。

---

## 26. 第三阶段审核修复 R3（2026-12-18，分派 `OLD8-S3-31-36-01`）

审核输入：`evidence/stage3-review-r3.md`。Codex 不接受将 C1 范围内跨模式失败直接移入 Todo 验收，唯一剩余项 R3-P2-1（高阶泛型函数内转发 `function<A, B>`）在本轮 C1 范围内修复并完成回归，未写入 `changes/Todo.md`。

### 26.1 复现范围与根因

反例均为 C1 调用上下文泛型/函数值签名证据：
- `ForwardDirect<A, B>(items:list<A>, fn:function<A, B>) { return MapList(items, fn) }`：`check`/IL/VM 通过、解释失败。
- `ForwardMap<A, B>(items:list<A>, fn:function<A, B>) { return MapList(items, (x) -> fn(x)) }`：三端失败。
- 根因贯穿同一证据链，不是单个包装或示例：
  1. 共享参数绑定未把 `function<A, B>` 注解固化为运行时函数值的可查询签名元数据，传入的 Lambda/函数变量在泛型推断中丢失返回类型证据。
  2. `FunctionTypeDescription`/`GenericTypeInference` 未从函数值显式签名、包装调用与 Lambda 体调用返回值中恢复调用结果类型，导致外层 `MapList` 的 `B` 无法从内层 `fn(x)` 绑定；在嵌套 Lambda 转发时两阶段 Lambda 推断拿不到参数期望类型。
  3. Lambda 期望上下文的泛型替换/绑定未在 `StaticSemanticAnalyzer` 完整传播，显式注解对照与省略注解路径不一致。
  4. 三后端未共享保存并读取同一签名元数据：IL/VM 对无注解局部/全局函数变量缺少类型提示来源，VM 同名遮蔽查询可能穿透父作用域，声明可调用返回类型与 Lambda 参数期望类型未贯通调用点；解释器裸具名函数推断不能放宽（需保持默认 Dynamic 旧行为）。

### 26.2 统一修复

- Runtime 共享契约：
  - `TypeChecker.ApplyDeclaredTypeMetadata` 在实参/绑定匹配 `function<...>` 声明时写入 `FuncLangValue.DeclaredFunctionType`（含集合/数组元素与泛型实参校验路径回写）；`FuncLangValue.WithDeclaredFunctionType` 浅克隆保留捕获环境/闭包并记录签名，泛型实例化保留元数据。
  - 新增/使用 `FunctionTypeDescription.TryParseInvocationSignature` 统一解析函数类型参数与返回签名；`GenericTypeInference` 通过 `TryGetCallableSignatureTypeInfo` 从显式签名、函数值绑定、调用表达与 Lambda 返回恢复类型证据，保留先非 Lambda 后 Lambda 的两阶段推断与事务性试用映射，候选之间不泄漏绑定；`GetTypeInfoFromValue` 仅对带显式 `DeclaredFunctionType` 的函数值恢复函数类型，保持裸具名函数 `identity(add)` 的既有拒绝。
  - `StaticSemanticAnalyzer.Expressions.cs` 为 Lambda 期望参数/返回推导及泛型绑定传播补齐约束，省略/显式 Lambda 注解共享同一推导。
- 后端与编译期：
  - Compiler/TypeInferenceVisitor/GenericMethodSpecializer 透传函数值注解与声明签名，并在局部为空时使用全局注解兜底；`CompilerVisitor` 绑定/调用路径保留声明函数返回证据。
  - VM `BytecodeCompiler.Scope` 增加最近绑定名称类型提示查询（不沿父作用域穿透同名遮蔽），`BytecodeVisitor.Generics.cs` 在标识符静态类型解析中读取参数/最近绑定/全局提示，并解析声明可调用返回类型与调用点 Lambda 参数期望类型。
- 正式语料与回归：
  - 新增 `tests/TestFiles/Conformance/stage_3/c1_forwarded_function_types.old8`，并在 `tests/TestFiles/Conformance/manifest.json` 登记 `STAGE3-C1-FORWARDED-FUNCTIONS`（Interpreter/Il/Vm 三模式、15 行期望输出），覆盖 `MapList`、`ForwardDirect`、`ForwardWrap`、`ForwardTwice`、`ForwardWrapTwice`、`ApplyFn`、`ApplyWrap`、`UseLocal`、显式类型实参、显式/省略 Lambda 注解、int/string 多类型与多函数候选。
  - Runtime 新增 `R3_C1_ForwardedFunctionTypes_KeepReturnEvidenceAndExplicitContext`（省略/显式注解均检查 `inc`、`fn`、调用结果 `list<int>`/`int` 与 Lambda 参数 `int` 的证据，并区分 `ExplicitAnnotation` 与非显式证据）及 `R3_C1_UnannotatedGenericForwarding_StrictReportsUnknownEvidence_DynamicKeepsOldBehavior`（无注解 `ForwardDyn` 在 Strict 报 `UnknownEvidence` 且指向 Lambda 参数，Dynamic 不报错保持旧行为）。
  - Backends `GenericInferenceRetainedTests` 新增 `ForwardedFunctionTypes_DirectWrappedTwiceAndDynamicFallback_AllModes`（直接/包装/二次转发、局部函数变量、显式类型实参、`DynApply` 动态退路三模式一致）与 `ForwardedFunctionTypes_UnannotatedGenericForwarding_RejectsConservativelyInAllModes`（无注解泛型转发三模式均报 `无法推断泛型函数`）。
- R3 不新增语法/API/关键字/Token，未修改默认 `dynamic` 行为，未再改 `Docs/CHANGELOG.md`；`changes/Todo.md` 自有第三阶段段无 R3-P2-1 条目。

### 26.3 正式语料逐级测试（Parser→解释→IL→VM）

按顺序在最终 Release 产物上执行，日志均位于 `logs/`：

| 用例 | 命令入口 | 日志 | 结果 |
|---|---|---|---|
| `STAGE3-C1-FORWARDED-FUNCTIONS` Parser | `apps/Old8Lang.App` `-s tests/TestFiles/Conformance/stage_3/c1_forwarded_function_types.old8` | `stage3-r3-final-forwarded-s.log` | 退出 0 |
| 同上 解释 | `-f` 同文件 | `stage3-r3-final-forwarded-f.log` | 退出 0，输出 15 行含 `STAGE3_C1_FORWARD_OK` |
| 同上 IL | `-il` 同文件 | `stage3-r3-final-forwarded-il.log` | 退出 0 |
| 同上 VM | `-vm` 同文件 | `stage3-r3-final-forwarded-vm.log` | 退出 0 |
| `STAGE3-C1-CONSTRAINTS` 四级 | `-s`/`-f`/`-il`/`-vm` 同语料 | `stage3-r3-final-c1_generic_constraints-{s,f,il,vm}.log` | 逐项退出 0 |
| `STAGE3-C1-GENERIC-LAMBDA` 四级 | `-s`/`-f`/`-il`/`-vm` 同语料 | `stage3-r3-final-c1_generic_lambda-{s,f,il,vm}.log` | 逐项退出 0 |
| strict 无执行检查（默认/IL/VM 目标） | `apps/Old8Lang.App check --type-check strict [--target il\|--target vm] tests/TestFiles/Conformance/stage_3/c1_forwarded_function_types.old8` | `stage3-r3-final-forwarded-check-strict-2.log` | 三个目标均退出 0，仅输出 `[type-check] level=strict; source=CliOverride`，无程序打印（无执行副作用） |

注：R3 最终代码修改后的 strict 检查重跑日志为 `-2.log`；较早 `stage3-r3-final-forwarded-check-strict.log` 为同一检查在最终一行 `GenericTypeInference` 收紧前的记录，仅作过程留痕。

### 26.4 定向回归、工具与 UI/协议入口

| 验证项 | 命令/环境 | 日志 | 结果 |
|---|---|---|---|
| Release 构建 | `dotnet build Old8Lang.slnx -c Release` | `stage3-r3-build-10.log` | 退出 0，0 Warning / 0 Error |
| Runtime 语义全量（含 R3 两回归） | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --filter "FullyQualifiedName~Semantic"` | `stage3-r3-final-runtime-semantic.log` | 78/78 通过，退出 0 |
| Backends 泛型推断回归（含 R3 两回归） | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~GenericInferenceRetainedTests"` | `stage3-r3-final-backends-generic.log` | 3/3 通过，退出 0 |
| Backends 旧实参形状回归 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~GenericInferenceArgumentShapesRetainedTests"` | `stage3-r3-final-backends-legacy-shapes.log` | 3/3 通过，退出 0 |
| CLI 集成（3 级 × 3 模式、旧开关优先级、`-s` 纯解析、`check` 无副作用） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Stage3CliIntegrationTests"` | `stage3-r3-final-cli.log` | 5/5 通过，退出 0 |
| 真实 LSP 协议（配置切换/诊断/撤销） | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~Stage3LspProtocolTests"` | `stage3-r3-final-lsp.log` | 11/11 通过，退出 0 |
| 桌面 `LspClient` 实进程入口 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~IdeFormattingAndCodeActionTests"` | `stage3-r3-final-desktop.log` | 9/9 通过，退出 0 |
| VS Code node 协议/E2E harness | `vscode-old8lang npm test`（node harness） | `stage3-r3-final-vscode-node.log` | 全部 PASS，退出 0 |
| Scenario 清单 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ScenarioInventoryTests"` | `stage3-r3-final-scenario-inventory.log` | 1/1 通过，退出 0 |
| 刷新 Catalog | `python3 tests/Tools/update_scenario_catalog.py` | `stage3-r3-final-update-scenario-catalog.log` | 退出 0，909 entries，uncovered 0 |
| 刷新资源索引及校验 | `python3 tests/Tools/refresh_resource_index.py` 与 `--check` | `stage3-r3-final-refresh-resource-index.log`、`stage3-r3-final-refresh-resource-index-check.log` | 退出 0，1049 migrated / 346 new / 0 removed；校验 1395 文件通过 |
| 布局检查 | `python3 tests/Tools/check_layout.py` | `stage3-r3-final-check-layout.log` | 退出 0，布局通过 |

说明：桌面与 VS Code 项验证实际进程/协议入口可运行，不替代手工窗口 UI 验收（见 §26.6）。

### 26.5 最终默认七项目门禁

- 首次门禁（`logs/stage3-r3-full-gate.log`，runId `20261218T051602Z-a1c83877`）退出 1：仅 Backends 失败 1 项 `GenericInferenceArgumentShapesRetainedTests.UninferableFunctionArgument_InterpreterRequiresExplicitTypeArguments`。根因：`GetTypeInfoFromValue` 对带完整注解的裸具名函数也返回函数类型，改变了 `identity(add)` 在解释器默认 Dynamic 下的既有拒绝行为。修复后限制仅恢复带显式 `DeclaredFunctionType` 的函数值，回归通过；首轮失败门禁不作验收证据。
- 最终命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
- 最终日志：`logs/stage3-r3-full-gate-2.log`（末尾 `EXIT:0`）；runId `20261218T052015Z-c91efd39`；产物目录 `tests/artifacts/20261218T052015Z-c91efd39/`（含 `summary.json`、`run-plan.json` 及各项目 `results.trx`/`console.log`）。
- Release 构建：0 警告、0 错误。

| 项目 | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Parser | 1319 | 1319 | 0 | 0 |
| Conformance | 1251 | 1251 | 0 | 0 |
| Runtime | 401 | 401 | 0 | 0 |
| Backends | 2745 | 2743 | 0 | 2（既有深递归/无限递归栈溢出跳过） |
| Libraries | 170 | 170 | 0 | 0 |
| LanguageServer | 758 | 758 | 0 | 0 |
| Integration | 465 | 465 | 0 | 0 |
| 合计 | 7109 | 7107 | 0 | 2 |

`knownFailures`、`failures`、`knownDefectRecovered`、`emptyProjects`、`infrastructureErrors` 均为空；最终门禁退出码 `0`。该门禁生成于最后一次代码写入之后，包含 `STAGE3-C1-FORWARDED-FUNCTIONS` 三模式 Conformance、R3 Runtime/Backends 回归及 `UninferableFunctionArgument_InterpreterRequiresExplicitTypeArguments` 旧行为回归。

### 26.6 R3 未验证项、产品待决与停写声明

- 实际验证：真实 CLI 进程 `-s/-f/-il/-vm`、strict `check` 默认及 `--target il/vm` 无程序执行、真实 LSP 协议、桌面 `LspClient` 实进程集成、VS Code node 协议/E2E harness、Parser→解释→IL→VM 四级正式语料和默认七项目门禁。
- **未验证**：实际 VS Code Extension Host 窗口手工 UI 交互（补全/悬停/快速修复/一次撤销的可见行为）、桌面 Avalonia IDE 窗口手工 UI 验收、真实用户/生产数据；未运行性能档/环境依赖档。单测/协议测试不冒充实际 UI 验收。
- **产品待决项**（未自行改义，沿用前轮）：
  - `Gui` 等模块元数据存在 `InterpreterOnly` 与 `StaticInterpreterOnly` 两个标志；当前共享规则同时尊重两者以保持既有 LSP `O8-MODE-001` 行为，若产品意图区分“运行期仅解释”与“静态仅解释”需明确口径。
  - 枚举未声明数值跨模式既有差异（§23.5、`changes/Todo.md`）；静态分析保持枚举开放域并要求兜底。
  - Lambda 简写 `u => expr` 仍按 3.6 评审暂缓，未新增语法/关键字/Token；若启用需独立评审消歧与迁移。
- 停写声明：R3-P2-1 已按根因修复并完成全部回归、专项与最终七项目门禁；未提交、未推送、未建分支/工作树、未调用其他代理或审核、未修改全局配置、未进入第四阶段/VM 独立提速/IDE 独立方案；用户拥有的 `Docs/README.md`、`Docs/examples/*` 与 `changes/Todo.md` 文档示例段保持未修改。现已停止写入，交 Codex 直接安排 agy 全量只读复审。
