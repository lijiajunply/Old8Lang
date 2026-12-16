# 方案二测试设计与分阶段验收报告

[需求](spec.md) · [设计](design.md) · [路线](plan.md) · [清单](task.md)

**当前状态** 2026-12-16 完成文档与源码调研。新增能力尚未实现，未执行以下产品测试。所有预期为待验证设计目标。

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
| B1.1 | let 绑定列表后 Add、重绑、del、解构写回、闭包写回，旧 LINQ let | 仅允许修改所指对象，声明与查询解析互不改变 |
| B1.2 | getter 和 setter 各计数，普通赋值、+=、??<-、init 逃逸 | 可写路径只读写必要次数，构造后不能经别名修改 init，私有访问校验不丢 |
| B2 | required 基类、构造器多出口、漏写、重复、null、嵌套初始化、setter 抛错 | 缺项准确定位，顺序与设计一致，外层变量无半成品；旧 if/using/函数块 AST 稳定 |
| B3.1 | 同型同值、异型同形、泛型参数不同、嵌套列表引用 | 相等与哈希一致。以记录作字典键后修改共享容器仍可读回 |
| B3.2 | with 更新一项，解构含弃元，带方法及循环引用，JSON | 原记录不变，按主参数顺序解构，打印可终止，序列化无隐藏字段 |
| B4 | 元组名称跨函数、闭包、泛型、序列化；展开数组与命名参数 | 名称与位置对应，重复名明确报错。展开求值一次，参数冲突不进入函数体 |
| B5.1 | 同键不同序、重复键、空源、负索引、不可比键、null 和 false | 多键稳定，键选择次数可复核，DistinctBy 保留首次，ToDictionary 拒绝重复，ToLookup 分组保序，过滤 null 不丢 false |
| B5.2 | 单次来源 + Take(0)、排序 + Take、投影异常、随机打乱 | 不必要的遍历为 0，必要的排序完整读取，异常清理，打乱保留元素多重集且不改原列表 |
| B6 | 固定时钟、闰日、月末、相同 UTC 时刻不同偏移、负跨度、精度溢出、时区冲突 | 比较、换算和错误可复现，不读真实当前时间作为断言，旧 Time 方法结果类型不变 |
| B7 | 已完成、零超时、迟到故障、取消与成功竞争、重试耗尽、并发上限 | 超时与取消分离，工厂调用总数正确，取消后不再启动，活动数回到 0，最后一次失败后不等待 |

## 3. 第三阶段验收矩阵

| ID | 测试 | 预期 |
|---|---|---|
| C1.1 | User 列表显式注解与省略 Lambda 参数的两个版本 | 收集接收者、参数、成员、结果四个位置的推断。两版输出相同，IL 可执行，VM 不因静态未知误选重载 |
| C1.2 | 递归、两候选同分、空列表、null、泛型嵌套、同名遮蔽 | 求解终止，无候选污染。歧义报告缺失证据，动态未知不给虚假成员 |
| C2 | 判空早退、and/or、循环、finally、捕获写入、await、重复 getter | 确定非空路径无误报，可能失效的证明不跨写入，修复不重复求值 |
| C3 | bool、枚举别名、可空枚举、guard、已有默认、跨文件新增成员 | 精确列出缺项，受 guard 限制的分支不覆盖全部，已有兜底无错误，失效缓存被清理 |
| C4.1 | 3 个检查级别 × 3 个执行模式，每格运行合法、类型冲突、漏分支、真实动态四类输入 | 对照诊断严重度、阶段、范围和运行结果。Dynamic 与旧基线一致，Strict 在执行前阻止已确定的契约错误 |
| C4.2 | 不同项目同名文件、配置冲突、文件头覆盖、导入文件、外部模块、脚本有写文件动作 | 显示有效配置来源，无项目串用，静态检查无脚本副作用，-s 保持纯解析 |
| C5 | 文档旧版本修复、模式切换、快速连改、只读依赖、注释和字符串同名 | 过期结果不可写，撤销一次恢复原文；CLI 与两端诊断编号和位置对齐。分别记录协议与实际 UI 结果 |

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
