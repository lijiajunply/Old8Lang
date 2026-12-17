# 方案二测试设计与分阶段验收报告

[需求](spec.md) · [设计](design.md) · [路线](plan.md) · [清单](task.md)

**当前状态** 2026-12-16 完成现有能力复核，结论见 design §0，实测记录见 §7。下列矩阵仅表示尚待实施的增量及组合回归，不将已有能力重复立项；本次已运行的基础能力回归不代表未来功能已通过。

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
| 2.0–2.8 | 待填写 | 未执行 | 待核对 | 未判定 |
| 3.0–3.6 | 待填写 | 未执行 | 待核对 | 未判定 |
| 4.1–4.6 | 待填写 | 未执行 | 待核对 | 未判定 |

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
