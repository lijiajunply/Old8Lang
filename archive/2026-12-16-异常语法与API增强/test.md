# 异常增强测试计划与实测记录

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

**2026-12-16 · S0–S10 已实施并记录，`Task.WhenAll` 已按 design §7.2 切换。** 下文 §1–§7 保留验收契约；§8–§18 记录各阶段实测，新增 §17.7 补充兼容闸门切换后的实现、基线与性能证据。方案文档自检单独记录在 §7。

## 1. 判定方法

- 以 [测试指南 §1–4](../../Docs/TESTING_GUIDE.md) 和 [开发流程 §1](../../Docs/DEVELOPMENT_WORKFLOW.md) 为准。每个新增语法增量严格按语法、解释、IL、VM 逐级执行。首个失败关停止，修正后从最早受影响关复跑。不得用一次三模式混跑代替顺序验证。
- 表内编号是方案场景，允许拆成多条参数化用例。正式登记时复用现有语法条目 `SYN-ERR-001` 和已有适用 API 条目，新 ID 在实施时按清单分配。记录方案 ID 到真实 CaseId 的映射。
- 对可恢复错误优先在语言代码中断言类型、码、消息、字段、顺序和次数。未捕获错误断言阶段、错误码、精确行号及必要的列号，不只匹配一段消息。位置按固定夹具从 1 起算。请求标识、时间等只断言格式、稳定性与需要的相等关系。
- 共享用例使用 IL 也接受的完整类型注解。语言动态特性另设边界用例，按批准的模式预期断言。已知限制不能用来放行其他错误。
- “旧基线”组先记录旧版本，再复跑新版本。其他组均验证目标语义。未决兼容项须同时保留旧实测、目标预期及最终决定。

## 2. 代码与资源归属

| 落点 | 覆盖内容 |
|---|---|
| tests/Old8Lang.Tests.Parser | AST 种类、类型数组、过滤和原因位置、裸重抛范围、错误恢复。扩展 [TryStatementTests](../../tests/Old8Lang.Tests.Parser/Statements/TryStatementTests.cs) |
| tests/Old8Lang.Tests.Conformance/Language、Api | 相同代码和预期贯穿三模式。复用 [异常与异步用例](../../tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/ExceptionsAsyncConformanceTests.cs)，补足组合和 API 例 |
| tests/Old8Lang.Tests.Runtime | 类型描述、记录身份、链、输出预算、快照和任务终态收集 |
| tests/Old8Lang.Tests.Backends | 解释器上下文、IL 栈和状态机、VM 栈、异常表、[字节码往返](../../tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/VMBytecodeSerializationTests.cs) |
| tests/Old8Lang.Tests.LanguageServer、Integration | 作用域、补全、诊断、CLI 退出、程序集边界和宿主隔离 |
| tests/TestFiles/Parser/Syntax/ | 单纯解析正反例，检查错误位置及 AST |
| tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/ | 仅对应后端的永久现场样例 |
| tests/TestFiles/Conformance/ | 跨模式程序和依赖资源。在 [manifest.json](../../tests/TestFiles/Conformance/manifest.json) 中声明入口、阶段、行、码、输出与资源，避免在桥接代码重复写期望 |

所有 .old8 文件使用 // 注释及 PrintLine。预期失败的文件以单独一行 `error` 结束，错误位置必须指向真正的失败语句。内部 xUnit 字符串不混入文件标记。仅为演示或一次性排障创建的文件不作为永久测试保留。

## 3. 行为矩阵

### B · S0 旧基线

| ID | 输入或步骤 | 验收观察 |
|---|---|---|
| B01 | 逐一 throw null、空串、整数、布尔、数组、列表、字典、普通对象 | 捕获后比较类型、值和可变引用。外层再次读到同一对象的修改 |
| B02 | 裸 catch、空头、单名、命名、弃元、同名外层变量 | 记录隐式 exception、弃元不可读、命中前后变量作用域，区分现状与新隔离规则 |
| B03 | 除零，先 KeyError，再 ZeroDivisionError，再 RuntimeError，改变排序 | 首个匹配生效。宿主 DivideByZeroException 名不得抢先命中 |
| B04 | 过滤真、假、非布尔、条件自身抛错 | 记录三模式条件执行次数、最终处理器与可见异常，作为 S4 迁移基线 |
| B05 | try、catch 直接 return，finally 内 return/break/continue 及二次抛错 | 记录退出顺序、原错误是否保留及 IL 状态机的已知边界 |
| B06 | 普通、异步、线程 Join 与生成器中读取 Message、ErrorCode、typeof、ToStr、StackTrace | 区分语言错误与动态原值，核对历史文档差异并保存首行输出 |
| B07 | 普通 throw 跨行、throw e、孤立 try、单语句 finally、类名与内置函数重名 | 记录解析树、旧位置、隐藏或回退结果，检查旧语料未被重新解释 |
| B08 | 旧字节码运行和读取，同一组任务单错、多错、全取消 | 保存版本、输入次序、状态、实际抛出值和报告，作为迁移对照 |

### P · 解析及恢复

| ID | 输入或步骤 | 目标 |
|---|---|---|
| P01 | `throw`、`throw null`、`throw x from null` | 三种 AST 可辨，分别断言操作数、原因、位置、跨度和文本表示 |
| P02 | 无处理器裸 throw、catch 中定义的新函数/lambda 内裸 throw、独立 finally 裸 throw | 拒绝，SYNTAX_ERROR 指向无有效目标的 throw |
| P03 | `throw from e`、`throw x from`、重复 from、注释或分号断句 | 缺失或重复定位准确，下一条语句仍可解析。旧跨行表达式继续属于 throw |
| P04 | `catch (A \| B e) where check(e)`、无变量、弃元、单名兼容 | 节点中各类型顺序、每项坐标、变量、过滤器和块完整 |
| P05 | 前后缺类型、双竖线、每项都写变量、尾随竖线或缺括号 | 拒绝非法 token，恢复到下一 catch、else 或 finally |
| P06 | else 无 catch、重复 else、else 后跟 catch、finally 后跟 else | 在错误子句处拒绝。合法形式的 Count 和索引遍历只有一份 else |
| P07 | ??、三元、match/switch 含 throw from，嵌套调用、select 与 import 同文件 | 检查左结合、分支边界、原因归属和已有 from 不变 |
| P08 | 任意算术子式插入 throw、表达式中裸 throw、过滤器直接 await/yield | 拒绝不受支持位置。区分语法错误和上下文诊断，不能执行相邻副作用 |

### C、W · 类型与原值

| ID | 输入或步骤 | 目标 |
|---|---|---|
| C01 | 参数化设计 §3.3 所有开放类型，默认和命名错误码各一次 | 对照真实类型和默认码表，不从类型名临时拼码。构造无抛出栈，抛出时定位 |
| C02 | 非字符串消息、空白码、未知或重复参数、缺失消息、显式 null | 按错误类别和调用诊断拒绝，不能回退到同名构造 |
| C03 | HttpError 状态码 99、100、404、599、600、字符串 | 100–599 可读，越界 VALUE_ERROR，类型错误 TYPE_ERROR |
| C04 | 两级业务继承，抛出后父类捕获并修改字段、Data | 仍有具体业务类型和原始字段，修改能从原对象观察 |
| C05 | 显式 init 调 super 一次、零次、两次、基部主动失败、覆盖 Message | 合法路径只初始化一次，失败不泄漏半成品，冲突有可定位诊断 |
| C06 | 同名模块类、导入别名、已有局部函数 ValueError、Error 输出函数 | 解析遵循原遮蔽规则，业务类型不按短名串配 |
| C07 | 旧父类匹配矩阵与新类型注册表对比 | 未批准的新增命中和丢失命中均为零 |
| W01 | spec 第二个示例，null 包装、追加备注、裸重抛 | 两次比较为真，原备注一次，外层仍见 null |
| W02 | 相同标量在内外层各抛一次，内层退出前后分别 Wrap | 先得到最近记录，退出后恢复外层记录，保存的旧引用位置不变 |
| W03 | 对同一个错误对象、同一次捕获、无捕获的普通对象分别 Wrap | 错误对象直接返回。同一记录共享备注。无现场时无伪造位置 |
| W04 | 列表、自定义显示会失败的实例、带环字典 | Value 保留身份，摘要过程不调用用户方法，不遍历循环对象 |

### R、H · 重抛与关联

| ID | 输入或步骤 | 目标 |
|---|---|---|
| R01 | 两个不同位置分别裸重抛和 throw e | 前者保留初始行列、栈、请求标识，后者定位到显式 throw 行 |
| R02 | 修改捕获变量，进入内层 catch 后退出，再裸 throw | 传播外层原始值，忽略重赋与内层值 |
| R03 | catch 内 await 后重抛，生成器 yield 后重抛，独立任务交错 | 每条记录恢复到自己的处理器，不重复追加帧和备注 |
| R04 | 内层无匹配、外层捕获，清理恰好一次 | 未匹配的自动继续传播保留原始行与类型 |
| H01 | A 触发 B，B 触发 C，两次显式 from | 可见链 C、B、A，根为 A，每项记录保持原位置 |
| H02 | 未写 from、显式指定不同原因、from null 三种 | 分别走 Context、Cause、仅自身。抑制后主动 Context 仍可读 |
| H03 | throw null 后 `from e` 与 `from Exception.Wrap(e)` | 前者抑制，后者保留 Value 为空的真实原因 |
| H04 | 带副作用的左值和原因，分别使左侧或右侧失败 | 严格左到右各一次。左侧失败不求右侧，右侧失败没有虚构中间异常 |
| H05 | 自引用、祖先环、宿主人工长链、无原因 | 自环报告 VALUE_ERROR。长链无递归爆栈。单个错误的根为自己 |
| H06 | 普通字符串带 from，外层既读取原字符串又 Wrap | 原值和原因同时可用，未改变字符串类型 |

### U、E、X · 捕获、成功分支和表达式

| ID | 输入或步骤 | 目标 |
|---|---|---|
| U01 | A、B、子类分别命中联合项，未命中进下一项 | 同一处理体，原类型和字段保留，条件仅在命中后执行 |
| U02 | 重复类型、父子重叠、先父后子、先子后父 | 条件最多一次，首个通过者执行，工具可提示遮挡 |
| U03 | 过滤器计数后返回 false、非布尔或抛可捕获错误 | 下一个候选看到原记录，计数副作用保留，临时绑定恢复 |
| U04 | 处理器中抛错、隐式变量、弃元和闭包捕获 | 不再进入同级其他 catch，闭包只保留自己的绑定 |
| E01 | spec 端口示例分别输入 70000 与 8080 | 按 spec 的两组逐行输出断言，清理记录一次 |
| E02 | try 正常、已捕获、无匹配、return、break、continue | 仅自然落底进 else。离开区域才执行 finally，原目标正确 |
| E03 | else 抛出同级已声明类型，外层捕获 | 事件序列为 try、else、finally、外层，不能进入同级处理体 |
| E04 | 双分支均赋值、仅一侧赋值、另一侧必抛、零次循环 | 前者及另一侧必抛允许读取，其余拒绝新增未确定局部，定位读取 token |
| E05 | await、yield、关闭迭代器、嵌套保护区和清理二次失败 | 恢复不重复执行成功体，按设计 §2.3 和 S0 决定验证完成优先级 |
| X01 | 0、false、空串、非空对象和 null 作为 ?? 左值 | 仅 null 调用错误及原因工厂。左值均一次 |
| X02 | 连续 ??、三元与 match 的选中和未选中 throw 分支 | 仅选中分支生效。正常分支不被推断成 void 或 object |
| X03 | 所有分支都抛出、值类型返回、嵌在外层调用第二实参 | 无伪造返回值，IL 合并栈合法，VM 调用方其他实参保持原位 |
| X04 | 右侧错误构造或原因含 await，左侧本身失败 | 仅实际需要时挂起。左侧失败不误入右侧 |

### D、G、A · 对象 API 和异步

| ID | 输入或步骤 | 目标 |
|---|---|---|
| D01 | 多行消息、空消息、非 ASCII、CRLF、带建议错误 | Message、ToStr、PrintLine 保持简短，Format 显式完整且无新增 ANSI |
| D02 | 两次 AddNote，改变返回的 Notes、Frames、GetChain 列表 | 顺序正确，修改快照不改变记录。非字符串备注报 TYPE_ERROR |
| D03 | 同步递归、异步边界、无源映射、裸重抛 | 帧最内层在前，递归真实帧不丢失，无伪造路径，缺失坐标为 0 |
| D04 | Data 放入密钥占位串、环、抛错回调，异常带绝对路径 | ToDict 仅约定键，默认无敏感夹具、无任意回调、无现场读取 |
| D05 | 深链、宽聚合、长 Unicode 文本、共享叶节点 | 按预算截断并标记，保留字符边界，正常链查询独立于显示限制 |
| G01 | null、0、false、空串、空白、空容器、惰性序列 | 按 §6 分开验证 Null 和 Empty，无隐式枚举 |
| G02 | 负数、零、负零、上下界、反向区间、混合数字、布尔、NaN | 验证闭区间和参数错误/类型错误区别，调用点与求值次数稳定 |
| A01 | 手工构造空组、单项、嵌套、重复叶、类型不符及环 | 错误分类正确，Count 为直接数量，Flatten 生成新组并保持叶序 |
| A02 | 空输入、全成功、单错含原始 null、多错逆序完成 | 单错保留原记录，多错按输入顺序。成功结果不改变 |
| A03 | 全取消、成功加取消、单失败加取消、多个失败加取消 | 零失败且有取消时任务为取消，其他情况只交付真实故障 |
| A04 | 重复输入同一任务、手工聚合为单一失败、普通 throw 取消类型 | 按槽位收集，不自动扁平，语言类型不替代任务终态 |
| A05 | 同一异常主体跨两个任务从不同位置抛出，回调链观察 | 各自查询到正确现场，组合完成一次，回调无重复 |
| A06 | 普通 await、Join、WhenAny、WaitAll、Thread.WhenAll | 与 S0 对照，不通过公共桥意外改变非目标 API |

### I · 跨层检查

| ID | 覆盖 | 通过条件 |
|---|---|---|
| I01 | 解释器普通与生成器路径，两个宿主交错运行 | 处理器出入配对，不泄漏变量、模块目录或上一宿主记录 |
| I02 | IL 普通方法和状态机，跨 try 的返回与循环跳转 | 不产生 InvalidProgramException，无重复求值或多余栈值 |
| I03 | VM 嵌套处理、方法内捕获、异常展开与连续调用 | 栈深恢复、异常表边界、调用点和清理次数正确 |
| I04 | 旧写新读、新写新读、新写旧读、未知版本和损坏文件 | 兼容文件往返，无法识别的必需能力在执行前拒绝 |
| I05 | LSP 补全、类型跳转、遮挡、半输入、else 未赋值 | 可见范围正确，错误范围落在目标 token，后续编辑可恢复 |
| I06 | CLI 未捕获、已捕获、from null、宿主包装转译 | 退出状态及诊断符合现有约定，抑制的链无自动输出 |
| I07 | 组合用例、清单和目录、架构约束、文档锚点 | 无悬空条目、零发现、违规依赖或未经声明的模式差异 |
| I08 | 正常循环、深层重抛、长链格式化、并发任务隔离 | 功能断言与耗时分档，报告负载、环境和重复次数，不预设未经测量的性能收益 |

## 4. 最小固定夹具

以下为新增能力的建议语料，文件名尚未创建。共享正例登记为 manifest 入口。提前返回、类型错误、缺失原因等负例各自独立，不能用一个文件多个未捕获异常模拟全覆盖。

### R01 · 同一原始行，两种传播方式

```old8
try {
    try {
        throw ValueError("first")
    } catch (ValueError e) {
        throw
    }
} catch (ValueError outer) {
    PrintLine(outer.Line)
    PrintLine(outer.Message)
}
```

保留代码块首行为文件第 1 行。预期为 `3` 和 `first`。仅将第 5 行换成 `throw e` 后，预期为 `5` 和 `first`。两次试验都要保留类型和错误码。

### E03 · 同级处理器不能截获成功逻辑的错误

```old8
try {
    try {
        PrintLine("try")
    } catch (ValueError e) {
        PrintLine("wrong")
    } else {
        PrintLine("else")
        throw ValueError("publish")
    } finally {
        PrintLine("finally")
    }
} catch (ValueError outer) {
    PrintLine(outer.Message)
}
```

逐行预期为 `try`、`else`、`finally`、`publish`，禁止出现 `wrong`。

### P02 · 无有效处理器

```old8
func invalid() {
    throw
}
error
```

预期失败阶段为 Parse，错误码为 SYNTAX_ERROR，第 2 行。必须检查错误实际来自 throw。

## 5. 实施时的命令

以下命令从仓库根执行。示例共享入口 `errors/rethrow_origin.old8` 应在 S3 编写并登记后使用。各条命令逐条运行并验明结果，不能把下列命令合成无条件执行的脚本。

### 5.1 节点与构建

```bash
git rev-parse --short HEAD
dotnet --version
(cd Old8Lang.CodeGen && dotnet run -- --preview)
(cd Old8Lang.CodeGen && dotnet run)
dotnet build Old8Lang.slnx -c Release
```

只有 AST 或 Visitor 需要变更时执行生成步骤。先审预览再写入，确认生成差异仅涉及预期文件。测试构建配置和命令行执行配置保持一致。

### 5.2 每个新增语法的四关

```bash
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release
dotnet run --project apps/Old8Lang.App -c Release -- -s tests/TestFiles/Conformance/errors/rethrow_origin.old8
```

第一关通过后才执行解释模式。

```bash
dotnet run --project apps/Old8Lang.App -c Release -- -f tests/TestFiles/Conformance/errors/rethrow_origin.old8
```

解释模式通过后才执行 IL 模式。

```bash
dotnet run --project apps/Old8Lang.App -c Release -- -il tests/TestFiles/Conformance/errors/rethrow_origin.old8
```

IL 通过后才执行 VM。

```bash
dotnet run --project apps/Old8Lang.App -c Release -- -vm tests/TestFiles/Conformance/errors/rethrow_origin.old8
```

对期望失败样例，正确阶段、码、行和非零退出是通过条件。纯语法拒绝的样例在第一关结束，不要求执行非法程序。后续关验证合法对照及运行时负例。每个增量替换为实际语料集，不能只重跑示例文件。

### 5.3 清单、专属检查和全量门禁

```bash
dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --settings tests/RunSettings/default.runsettings
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --settings tests/RunSettings/default.runsettings
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --settings tests/RunSettings/default.runsettings
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ScenarioInventoryTests"
python3 tests/Tools/update_scenario_catalog.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ScenarioInventoryTests"
python3 tests/Tools/check_layout.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --settings tests/RunSettings/default.runsettings
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

更新 syntax-catalog.json、api-catalog.json 及共享契约后，先运行 ScenarioInventoryTests。首次若只因场景清单待更新失败，确认本轮 inventory 已成功写出，再重生成并复跑。其他失败先修复。禁止用过期 inventory 覆盖清单。涉及模块装配或作用域派生必须运行架构检查。

性能、并发、墙钟或 Sleep 同步用例标注 `[Trait("Category", "Performance")]`，只在对应档运行。对关键场景需要随默认档执行的粗阈值，先实测再按 5 至 10 倍设置并标 PerformanceSmoke。功能性任务组合优先用可控完成源逐项设置状态，避免依赖真实网络和随机等待。

```bash
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
```

## 6. 实施记录模板

每轮记录实际执行命令或对上节命令的精确引用，附配置、提交、平台、真实 CaseId、退出码、发现/通过/失败/跳过数、预期与实际、首个失败位置、修复及复跑结果。筛选零发现不作为通过。无关故障登记到 changes/Todo.md，避免在本任务顺手修改。

| 增量 | 场景 | 语法 | 解释 | IL | VM | 其他门禁与证据 |
|---|---|---|---|---|---|---|
| S0 | B | 解析基线通过（3 项） | 跨模式基线通过（34 项，按现状冻结） | 同左 | 同左 | 见 §8；仅 S0 基线取证与回归，不代表 S1+ 功能验收 |
| S1–S2 | C、W | 不适用 | 通过（§9–§10） | 同左 | 同左 | 构造/继承/别名/模块；17 项跨模式用例与 8 项共享模型测试 |
| S3 | P、R、H | 通过（19 项） | 通过（9 项） | 通过（9 项） | 通过（9 项） | 见 §11；夹具 FILE-RETHROW-001 / FILE-ERROR-002，I04 持久化当前 46 项通过（§18.5） |
| S4 | P、U | 通过（13） | 通过（9 跨模式 + 35 基线） | 同左 | 同左 | 见 §12；共享 `FILE-CATCH-001` |
| S5 | P、E | 通过（7） | 通过（27：14 跨模式 + 13 解释器专项） | 同左 | 同左 | 见 §13；含清理与早退 |
| S6 | P、X | 通过（14） | 通过（7） | 同左 | 同左 | 见 §14；共享 `FILE-THROWEXPR-001` |
| S7–S8 | D、G | 不适用 | 通过（Runtime 9+6；跨模式 4+9、5） | 同左 | 同左 | 见 §15–§16；含输出边界 |
| S9 | A | 不适用 | 通过（手工聚合 8 + 跨模式 4 + `WhenAll` 基线 43） | 同左 | 同左 | 见 §17、§17.7；`Task.WhenAll` 已切换 |
| S10 | I | 汇总（§18.1） | 汇总 | 汇总 | 汇总 | 门禁、LSP、清单、旧产物与回退演练见 §18 |

## 7. 方案文档自检

2026-12-16 在仓库根用 Python 标准库读取本目录五份 Markdown，检查文件集合、相对链接目标与导航锚点、表格列数、代码围栏、JSON 示例、执行命令引用的项目和工具路径。按编号核对 13 项需求与任务、验收分组，检查 72 个场景编号唯一。静态检查通过。上述自检不覆盖尚未创建的示例语料、外部网站可用性或任何语言运行结果。

## 8. S0 旧基线实测记录（2026-12-16）

本节只记录 S0 实际执行过的取证命令、观察和兼容处置；S1–S10 的目标行为仍以 §3 为准，尚未实现。所有新增内容都在原仓库 `master` 上，未创建分支或工作树，未提交、推送、发布或执行远端操作，未改动任何运行路径或产品源码。

### 8.1 提交、环境、构建产物与改动边界

| 项目 | 实测值 |
|---|---|
| 提交 / 分支 | `ce5c4ccd1a2e3e4f01f4d89ef28f326e278a5030`（`ce5c4ccd`，`master`，与 `origin/master` 同步） |
| 初始工作树 | `git status --short --branch` 仅 `## master...origin/master`，干净 |
| SDK / 平台 / 架构 | `dotnet --version`＝`11.0.100`；macOS ProductVersion `27.2.1`；`arm64` |
| 目标框架 / 配置 | `net10.0`（`.NETCoreApp,Version=v10.0`），Release |
| CLI 产物 | `apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`，SHA-256 `4a74b251fa7ca14e0ab85f9aa36a555dbdec499c2441545df91261ee4e6f7769` |
| Runtime 产物 | `apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.Runtime.dll`，SHA-256 `91f0f434218f719082b67a23cc741229793e1bec97ce4cf9aa6fff2a54ed9444` |
| 构建状态 | Release 构建成功；仅见既有 `DocumentFormattingHandlerTests.cs(311,9)` 的 `xUnit2013` 警告，与 S0 无关，未顺手修改 |

S0 新增或修改的文件：`tests/Old8Lang.Tests.Parser/Statements/TryStatementTests.cs`（追加 3 项解析基线）、`tests/Old8Lang.Tests.Backends/Baseline/ExceptionBaselineCrossModeTests.cs` 与 `.Task.cs`（新增 31 项跨模式/后台基线，合计 34 项）、`tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/VMBytecodeSerializationTests.cs`（追加历史字节码冻结与版本拒绝 3 项）、`tests/TestFiles/Backends/VirtualMachine/bytecode/exception_baseline.old8` 与 `exception_baseline.o8c`（冻结夹具）、`tests/TestFiles/resource-index.json`（仅新增上述两项资源登记），以及本 change 目录的 `test.md`、`task.md` 和 `changes/Todo.md`。

**资源索引既有漂移（S0 时未顺手修复，后续全量刷新已消除）：** S0 开始时 HEAD 索引已落后于工作树：`tests/TestFiles/Conformance/manifest.json` 哈希/字节数不一致，另有 15 个已跟踪的 `tests/TestFiles/Integration/Ide/**` 文件未登记；当时保留 HEAD 其余条目并只追加 S0 两个夹具，`--check` 返回退出码 2。后续阶段新增夹具与差分记录时执行全量刷新，现 `python3 tests/Tools/refresh_resource_index.py --check` 退出码 0（1289 个文件），`python3 tests/Tools/check_layout.py` 退出码 0。这 15 条 IDE 登记与 manifest 哈希差异来源为 S0 之前工作树已有改动（非本方案产生），本方案未删除或回退这些条目，只在索引中补齐其哈希/条目；`changes/Todo.md` 中的对应观察保留为历史记录。

### 8.2 实际执行的命令与结果

| 检查 | 命令（仓库根，除注明外均为 Release） | 结果 |
|---|---|---|
| 解析基线及既有异常解析 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-restore --filter "FullyQualifiedName~TryStatementTests\|FullyQualifiedName~BasicExceptionHandlingTests"` | 通过 31，失败 0，跳过 0 |
| 既有跨模式异常回归 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --filter "FullyQualifiedName~FinallyCompletionSemanticsTests\|FullyQualifiedName~TryCatchMatchingCharacterizationTests\|FullyQualifiedName~ThrownValueFidelityTests\|FullyQualifiedName~IlErrorValueSurfaceTests\|FullyQualifiedName~VmErrorValueSurfaceTests\|FullyQualifiedName~TypedCatchCrossModeTests\|FullyQualifiedName~ClassMethodModuleAliasCrossModeTests\|FullyQualifiedName~VMBytecodeSerializationTests\|FullyQualifiedName~VMExceptionRetainedTests"` | 通过 80，失败 0 |
| 异步/生成器 Conformance 异常回归 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-restore --filter "FullyQualifiedName~ExceptionsAsyncConformanceTests"` | 通过 40，失败 0 |
| S0 基线 + 字节码序列化 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --filter "FullyQualifiedName~ExceptionBaselineCrossModeTests\|FullyQualifiedName~VMBytecodeSerializationTests"` | 通过 71，失败 0 |
| S0 基线最终复跑 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --filter "FullyQualifiedName~ExceptionBaselineCrossModeTests" --logger "console;verbosity=minimal"` | 通过 34，失败 0 |
| CLI 探针 | 用上述 Release 产物以 `-f`、`-il`、`-vm` 运行临时探针 `s0_direct_return.old8`、类名 `ValueError` 探针和模块别名类探针（均在 `/tmp/o8_s0/`，不进入仓库） | 结果见 §8.4–§8.5 |
| 字节码冻结夹具 | VM 加载 `exception_baseline.o8c` 并执行；解析 `migration_baseline.o8c` 并校验头/摘要/版本 | 通过，见 §8.6 |
| 资源索引 | `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py` | S0 当时退出码 2（既有漂移，见 §8.1）；最终全量刷新后退出码 0，1289 个文件，布局检查通过 |

### 8.3 解析、EBNF 与旧脚本（任务项 2）

`TryStatementTests.ParseTryStatement_S0_CatchHeadsDisambiguateSingleNameAndDiscard` 冻结的 `catch` 头解析：

| 源码形式 | `exceptionType` | `exceptionVar` | 过滤器 |
|---|---|---|---|
| `catch (e)` | `null` | `e` | 无 |
| `catch (_)` | `null` | `_`（AST 保留，运行时不绑定） | 无 |
| `catch ()` / `catch` | `null` | `null` | 无 |
| `catch (ValueError)` | `"ValueError"` | `null` | 无 |
| `catch (ValueError e)` | `"ValueError"` | `e` | 无 |
| `catch (e) where e == "x"` | `null` | `e` | 非空 |
| `catch (Exception)` | `"Exception"` | `null` | 无 |

单标识符沿用“首字母大写或名称含 `Exception` 视为类型，否则视为变量”的既有规则；两个标识符为类型+变量；所有 8 种形式的 `TryStatement` 均为 1 个 catch 块、`Count == 2`（try 块 + catch 块）。

其余解析基线：

- 单语句 `finally`：`try { PrintLine("a") } finally PrintLine("b")` 解析为 0 个 catch、`FinallyBlock.Count == 1`、`Count == 2`；块形式 `finally { ... }` 同样 `FinallyBlock.Count == 1`。
- 孤立 `try`：`try { PrintLine("orphan") }` 解析成功，`CatchBlocks` 为空、`FinallyBlock == null`、`Count == 1`。
- 跨行 `throw`：`throw\n    "multiline"` 解析为 `ThrowStatement`，`Position.Line == 2`，`ToString() == "throw \"multiline\""`，操作数为 `"multiline"`。裸 `throw`（紧跟 `}`）在解析阶段拒绝，`SyntaxError` 码 `SYNTAX_ERROR`，位置为下一 token 所在第 3 行；当前没有裸重抛 AST 表示。
- 重复 catch 子句解析成功；三模式运行行为见 §8.5。
- EBNF `Docs/Old8Lang.ebnf:262–266` 落后于解析器：未区分类型/变量单标识符，未写 `where`，未写单语句 `finally`，且把 throw 写成表达式形式；S0 不修改正式文档，作为 S3/S4 文档迁移输入。
- `tests/Catalog/syntax-catalog.json` 的 `SYN-ERR-001` 仍把“IL try/catch 直接 return 报 CLR invalid program”列为已知缺陷，但该缺陷已修复（见 §8.4/§8.7），属于清单/文档滞后。
- 既有旧脚本相关回归（Parser 31、Backends 80、Conformance 40）全部通过；未发现旧语料被重新解释。所有新增行为均以**新增**基线用例保存，未改动旧用例期望。

### 8.4 B01–B05 行为冻结

**B01 原始载荷与可变引用：** 三模式输出逐行一致，退出码 0：

`null:true:Null`、`empty-str:true:String`、`int:true:Int`、`bool:true:Bool`、`array:2:Array`、`array-mut:9`、`list:2:List`、`list-mut:8`、`dict:7:Dictionary`、`dict-mut:11`、`object:5:ProbeBox`、`object-mut:13`、`outer-object:13`。说明 `catch (e)` 绑定原值（含 null/标量/容器/普通对象），数组、列表、字典、对象保持同一引用，catch 内与外层对同一对象修改互相可见。

**B02 捕获头、隐式绑定、弃元与作用域：**

- 裸 `catch`、`catch ()`、`catch (e)`、`catch (_)` 在三模式均命中，输出 `bare:true`、`empty:true`、`single:true`、`discard-hit`。
- 类型头：`catch (ValueError)`/`catch (ValueError e)` 按类型匹配，`catch (Exception)` 对语言引擎错误三模式均可兜底（如 `catch (Old8Exception)` 命中除零错误输出 `zd-old8exc-caught:ZeroDivisionError`）。S0 冻结时 `catch (Exception)` 捕获原始字符串 throw 在 VM 不命中；S3–S5 完成后三模式均已命中（本轮复核 `exc-catch:String:plain`，退出码 0）。
- 绑定作用域：catch 变量只在处理器作用域内生效；处理器结束后外层同名变量保持原值（复核 `inner-e:inner`、`outer-e:outer` 三模式一致）。S0 冻结时解释器/VM 的泄漏与 IL 编译期拒绝均已随 S3–S5 修复。
- 弃元 `_`：命中后不绑定 `_`，也不绑定隐式 `exception`；在解释器/VM 读取 `_` 或 `exception` 报 `NAME_ERROR 名称 'exception' 未定义`（读取 `_` 同理），IL 编译期报 `变量 'exception' 未声明`。类型头 catch 内副作用在三模式一致：`inside-type:String`、`inside-str:same`。

**B03 匹配顺序、父类型与宿主名：** 三模式输出一致：

`zd-first:ZERO_DIVISION_ERROR`、`rt-first:ZERO_DIVISION_ERROR`、`clr-fallback:ZERO_DIVISION_ERROR`、`key-first:KEY_ERROR`、`plain-fallback:String:plain`。首个匹配处理器生效；调整 catch 顺序会改变命中；宿主 CLR 名 `DivideByZeroException` 不能抢在语言类型匹配之前；原始字符串只落入无类型兜底。

**B04 过滤器：** 三模式输出/计数一致：

`true-hit:orig`、`count-true:1`、`false-fallback:orig`、`count-false:1`、`nonbool-fallback:orig`、`count-nonbool:0`、`filter-throw:String:true`、`count-throw:0`。非布尔结果按假处理且仅求值一次；过滤器自身抛出的错误不进入该候选，继续尝试同级后续候选（本轮复核 `sibling:orig`，三模式一致）。

**B05 退出、`finally` 与二次抛错：**

- `Finally_OrderReturnAndSecondaryThrow_AllModes` 三模式逐行输出：`try-before-return`、`try-finally`、`r1:7`、`catch-before-return`、`catch-finally`、`r2:8`、`r3:2`、`catch:orig`、`r4-caught:cleanup`、`cleanup-runs`、`outer:cleanup2`，退出码 0。try/catch 正常返回先执行 `finally` 再返回（`r1:7`、`r2:8`）；`finally` 内 `return 2` 覆盖 try 的未完成 `return 1`（`r3:2`）；catch 返回中的 `finally` 二次 `throw "cleanup"` 替换返回值并抛出 `cleanup`（`r4-caught:cleanup`）；嵌套 try 的 `finally` 二次 `throw "cleanup2"` 替换传播中的原始错误（`outer:cleanup2`）。
- `b05_assign` 三模式输出 `ret-caught-type:String:orig`、`brk-caught-type:String:orig`、`cont-caught-type:String:orig`，退出码 0：异常传播期间 `finally` 的 `return`/`break`/`continue` 被忽略，仍传播原异常。
- `b05b`：`PrintLine` 实参在 catch 中再次触发错误时，解释器包装为 `调用全局函数 PrintLine 时发生错误: orig`，IL/VM 直接得到 `orig`。
- **直接 return 历史边界已修复：** 探针 `tryReturn()`（try 内 `return 7`）与 `catchReturn()`（catch 内 `return 8`）在 `-f`/`-il`/`-vm` 均输出 `try:7`、`catch:8`，退出码 0。
- **仍保留的 IL 限制：** 既有 `FinallyCompletionSemanticsTests.AsyncAndGeneratorFinallyReturn_RemainIlRejections` 仍通过：async 与 generator 中 `finally` 含 `return` 时 IL 编译拒绝；解释器/VM 允许。孤立 `try` 在解释器/VM 正常运行（输出 `orphan-try`，退出码 0），IL 编译期报 `InvalidOperationException: Incorrect code generation for exception block.`，退出码 1。

### 8.5 B06 与 B07：错误对象、成员面、位置与同名遮蔽

#### 8.5.1 错误类、继承与错误码（源码导出，非语言构造器）

基类 `Old8Exception`（`Old8Lang.Core/Error/ErrorException.cs`）属性：`ErrorCode`、`Position`、`Suggestion`、`Timestamp`、`RequestId`、`CallStack`、`OriginalMessage`、`FriendlyMessage`。`SyntaxError=SYNTAX_ERROR`；`RuntimeError=RUNTIME_ERROR`；`SemanticError=SEMANTIC_ERROR`；`ArgumentError : SemanticError=ARGUMENT_ERROR`；`FormatError : SemanticError=FORMAT_ERROR`。

`Old8Lang.Runtime/Error/**` 导出（名称=错误码）：`AttributeError=ATTRIBUTE_ERROR`、`FieldNotDeclaredError=FIELD_NOT_DECLARED_ERROR`、`KeyError=KEY_ERROR`、`ZeroDivisionError=ZERO_DIVISION_ERROR`、`InvalidOperationError=INVALID_OPERATION_ERROR`、`OutOfMemoryError=OUT_OF_MEMORY_ERROR`、`OverflowError=OVERFLOW_ERROR`、`ValueError=VALUE_ERROR`、`AssertionError=ASSERTION_ERROR`、`RecursionError=RECURSION_ERROR`、`IndexError=INDEX_ERROR`、`NameError=NAME_ERROR`、`VariableDeletedError=VARIABLE_DELETED_ERROR`、`ClassNotFoundError=CLASS_NOT_FOUND_ERROR`、`MethodNotFoundError=METHOD_NOT_FOUND_ERROR`、`AccessViolationError=ACCESS_VIOLATION_ERROR`、`ConstructorError=CONSTRUCTOR_ERROR`、`StaticMemberError=STATIC_MEMBER_ERROR`、`InstanceMemberError=INSTANCE_MEMBER_ERROR`、`ConcurrencyError=CONCURRENCY_ERROR`、`DeadlockError=DEADLOCK_ERROR`、`ChannelClosedError=CHANNEL_CLOSED_ERROR`、`ChannelFullError=CHANNEL_FULL_ERROR`、`LockAcquisitionError=LOCK_ACQUISITION_ERROR`、`ResourceDisposedError=RESOURCE_DISPOSED_ERROR`、`NotImplementedError=NOT_IMPLEMENTED_ERROR`、`PermissionError=PERMISSION_ERROR`、`TimeoutError=TIMEOUT_ERROR`、`StopIterationError=STOP_ITERATION_ERROR`、`EncodingError=ENCODING_ERROR`、`DecodeError=DECODE_ERROR`、`JsonParseError=JSON_PARSE_ERROR`、`RegexError=REGEX_ERROR`、`SerializationError=SERIALIZATION_ERROR`、`DeserializationError=DESERIALIZATION_ERROR`、`ConfigurationError=CONFIGURATION_ERROR`、`EnvironmentError=ENVIRONMENT_ERROR`、`OperationCancelledError=OPERATION_CANCELLED_ERROR`、`ValidationError=VALIDATION_ERROR`、`StateError=STATE_ERROR`、`RangeError=RANGE_ERROR`、`VmUnsupportedError=VM_UNSUPPORTED_ERROR`、`ModeUnsupportedError=MODE_UNSUPPORTED_ERROR`、`IOError=IO_ERROR`、`FileReadError=FILE_READ_ERROR`、`FileWriteError=FILE_WRITE_ERROR`、`NetworkError=NETWORK_ERROR`、`ConnectionError=CONNECTION_ERROR`、`ConnectionTimeoutError=CONNECTION_TIMEOUT_ERROR`、`HttpError=HTTP_ERROR`、`DnsResolutionError=DNS_RESOLUTION_ERROR`、`SocketError=SOCKET_ERROR`、`FileNotFoundError=FILE_NOT_FOUND_ERROR`、`ImportError=IMPORT_ERROR`、`DuplicateNameError=DUPLICATE_NAME_ERROR`、`TypeError=TYPE_ERROR`、`CastError=CAST_ERROR`、`NullReferenceError=NULL_REFERENCE_ERROR`、`UnsupportedOperationError=UNSUPPORTED_OPERATION_ERROR`、`TypeInferenceError=TYPE_INFERENCE_ERROR`、`TypeConstraintError=TYPE_CONSTRAINT_ERROR`。声明链补充：`CustomError : RuntimeError=RUNTIME_ERROR`、`TaskFaultError : RuntimeError=RUNTIME_ERROR`（`FromAggregate` 消息 `"{operation} 等待的任务抛出异常: {detail}"`，多项以 `"; "` 连接）、`DeadlockError/ChannelClosedError/ChannelFullError/LockAcquisitionError/ResourceDisposedError : ConcurrencyError`、`FileReadError/FileWriteError : IOError`、`ConnectionError/ConnectionTimeoutError/HttpError/DnsResolutionError/SocketError : NetworkError : IOError`。宿主辅助异常为 `HostArgumentException : ArgumentException`、`HostInvalidOperationException : InvalidOperationException`（不属语言错误）。

**调用方式：** S0 冻结时上述内置错误名不是语言可调用构造器；S1 起三模式均可按语言构造器调用（本轮复核 `ValueError("msg")` 输出 `value-ctor:ValueError:msg`，退出码 0），用户定义同名 `class ValueError` 可覆盖类型捕获。`class Error` 可实例化，`func Error` 在同名时覆盖全局输出函数。模块导出的同名函数通过别名调用在三模式均可用（`alias-error:mod-error:a`、`alias-value:mod-value:b`、`alias-tag:module-tag`）；模块导出类 `ValueError` 按别名导入时，S0 基线的可见性差异见 §8.8 与 `changes/Todo.md`（模块导出名规则待统一）。非别名模块函数在三模式解析仍可能存在差异（解释器/VM 读取未限定名多为 `NameError`，IL 会把导出函数内联进普通全局并发生同名覆盖）；顶层同名实体见 §8.4 B07 及 §8.8。

#### 8.5.2 普通引擎错误成员矩阵（除零错误，`b06_matrix.old8`）

| 读数 | 解释器 | IL | VM |
|---|---|---|---|
| `typeof` / 具体类型名 | `ZeroDivisionError` | `ZeroDivisionError` | `ZeroDivisionError` |
| `GetType()` | `ErrorLangValue` | `ZeroDivisionError` | `NativeObject<ZeroDivisionError>` |
| `ToStr` / `ToString` | `除零错误` | `除零错误` | `除零错误` |
| `Message` | `除零错误` | `除零错误` | `除零错误` |
| `ErrorCode` | `ZERO_DIVISION_ERROR` | `ZERO_DIVISION_ERROR` | `ZERO_DIVISION_ERROR` |
| `Type` | `ZeroDivisionError` | `ZeroDivisionError` | `AttributeError`（无该成员） |
| `FriendlyMessage` | `除零错误` | `除零错误` | `除零错误` |
| `Position` | `b06_matrix.old8(2:10)` | `AttributeError` | `b06_matrix.old8(2:14)` |
| `Timestamp` | `String` | `AttributeError` | `DateTime` |
| `RequestId` | `String` | `AttributeError` | `Guid` |
| `Suggestion` | `String` | `String` | `String` |
| `Exception` | `ZeroDivisionError` | `ZeroDivisionError` | `AttributeError`（无该成员） |
| `StackTrace` | `String`（同步普通为有值字符串） | `AttributeError` | `Null` |
| 未知成员 `NoSuchMember` | `Old8Exception`：`类型 'ErrorLangValue' 没有属性 'NoSuchMember'` | `AttributeError:类型 'ZeroDivisionError' 没有属性 'NoSuchMember'` | `AttributeError:类型 'ZeroDivisionError' 没有属性 'NoSuchMember'` |

- 原始字符串载荷读取任何成员：三模式均先得 `raw-type:String`、`raw-str:raw`，随后每个成员读取报 `AttributeError:类型 'String' 没有属性 '<成员>'`。
- `b06_safe` 读取空/普通栈：解释器 `zd-stack-type:String`、`zd-stack-len:0`；IL `StackTrace` 报成员缺失；VM `StackTrace` 为 `Null`，继续读 `.Length` 报 `NullReferenceError`。
- 异步普通错误 `b06_async`：三模式类型/字符串/消息/码均为 `ZeroDivisionError`/`除零错误`/`除零错误`/`ZERO_DIVISION_ERROR`；`StackTrace` 分别 `String`/成员缺失/`Null`；原始字符串抛错三模式均为 `String` 且成员缺失；正常结果 `ares:7`。
- 跨 `await` 传播（`b06_async_prop`）：解释器/IL 原始字符串保持 `String`，输出 `await-raw`；VM 把底层原始载荷包装为 `CustomError`（`RUNTIME_ERROR`，消息 `await-raw`）。引擎错误类型/字符串/消息/码三模式一致；`StackTrace` 解释器 `String`、IL 缺失、VM `String`。
- 线程 `b06_thread`：类型/字符串/消息/码一致；`StackTrace` 解释器 `String`、IL 缺失、VM `Null`；线程内原始 `throw` 三模式保持 `String`；正常结果 `tres:9`。
- 线程 `Join()`（`b06_join2`）：原始字符串三模式保持 `String`；引擎除零在解释器/VM 为 `ZeroDivisionError`、`除零错误`、`ZERO_DIVISION_ERROR`、`StackTrace` 为 `String`；IL 变为 `InvalidOperationError`，消息 `线程执行异常: Attempted to divide by zero.`，码 `INVALID_OPERATION_ERROR`，无 `StackTrace`。
- 生成器 `b06_gen`：原始字符串三模式保持 `String`；引擎错误在解释器/VM 为 `ZeroDivisionError` 及上述信息、`StackTrace` 有字符串；IL 缺 `StackTrace`；正常结果 `gres:3`。

#### 8.5.3 B07 位置、重抛与同名行为

- `throw e` 捕获后内层再捕获三模式均保持原错误类型/字符串/消息/码。位置基线不同：解释器位置 `2:10`，VM `2:14`，IL 无 `Position` 成员；未捕获传播时解释器保留原始 `3:14 ZERO_DIVISION_ERROR`，IL 报 `[RUNTIME_ERROR] NativeObject(除零错误)`（5:9），VM 报原始 `Old8Lang.Error.ZeroDivisionError...`（3:18）。这记录旧差异，S3 的裸 `throw`/显式 `throw e` 新定位规则实施前必须保留迁移说明。
- 用户 `class ValueError` 抛入类型捕获：解释器/VM 输出 `class-caught:ValueError:2`、`class-fallback:ValueError`（未匹配 `RuntimeError` 时落到 `Exception` 兜底），退出码 0；IL 无程序输出，运行期 `[RUNTIME_ERROR] NativeObject(ValueError)`（第 5 行），退出码 1。
- 模块导出 `RuntimeError` 函数经别名调用三模式 `mod-rt-fn`；模块导出 `ValueError` 类经别名访问的三种表现见 §8.5.1。
- 单语句 `finally` 三模式输出 `single-finally-try`、`single-finally`，退出码 0；孤立 `try`/重复 `catch` 运行见 §8.4。

### 8.6 B08 旧字节码冻结与任务行为

#### 8.6.1 历史字节码与新冻结夹具

| 夹具 | 字节数 | SHA-256 | 头（8 字节） | 结构 / 运行 |
|---|---|---|---|---|
| `tests/TestFiles/Backends/VirtualMachine/bytecode/migration_baseline.o8c`（既有，未改） | 314 | `a4acdace66a486c0c4388defa252ea78a196e7917c1481ad2d8dfddde2209f79` | `38 44 4C 4F 01 00 02 00` | 1.2；2 函数、3 常量、0 全局；原测试输出 `migration baseline` / `42` |
| `tests/TestFiles/Backends/VirtualMachine/bytecode/exception_baseline.old8`（新增源） | 629 | `2506d666b6d2654d784e7f7cad679c2e7e67a770ec9586e30647491384a57419` | — | 捕获、错误码、`finally`、原始值 |
| `tests/TestFiles/Backends/VirtualMachine/bytecode/exception_baseline.o8c`（新增冻结字节码） | 929 | `f78257232acb93a1ff453e2a5daad35d00692c6bc01c0123263f801ed1bd1b4c` | `38 44 4C 4F 01 00 02 00` | 1.2；3 函数、10 常量、0 全局 |

魔数 `0x4F4C4438`，S0 时当前支持主版本 1、次版本 2（S10 后写出版本为 2.0，1.2 只读兼容，见 §18.6）；`BytecodeReader_RejectsMinorVersionOlderThanSupported` 将 `migration_baseline.o8c` 内存副本次版本改为 1.0，`BytecodeFile.ReadFrom` 抛 `InvalidDataException`，消息含 `不兼容的字节码版本: 1.1`（S0 时支持: 1.2）。冻结夹具 VM 加载并执行输出（7 行）：

```text
exception baseline
cleanup:2
ok:5
cleanup:0
zd:ZERO_DIVISION_ERROR
raw-cleanup
payload
```

#### 8.6.2 任务单错、多错、取消与状态

| 场景 | 解释器 | IL | VM |
|---|---|---|---|
| `Task.WaitAll` 单错/多错/取消 | 折叠为 `RuntimeError` `RUNTIME_ERROR` 消息 `Task.WaitAll 等待的任务抛出异常: ...`，多错以 `; ` 按输入连接；取消消息含 `A task was canceled.` | 同左（`TaskFaultError`） | 同左（`TaskFaultError`） |
| `Task.Status` 表示 | 字符串 `Completed`/`Failed`/`Pending`/`Completed`，结果 `9` | 数字 `5`/`7`/`0`/`2`，结果 `9` | 数字 `2`/`3`/`0`/`2`，结果 `9` |
| 单个宿主任务失败（`Task.FromException`/TCS await） | 解释器不能捕获（包括 `catch (Exception e)`），未捕获输出 `from-ex`，退出码 1；`WaitAll` 仍可捕获 `TaskFaultError` | await 可捕获为 `Exception`（`RUNTIME_ERROR`） | await 可捕获为 `CustomError` |
| `Task.WhenAll` 多错 | 状态为字符串 `Failed`；未捕获按输入顺序得到 `first-input` | 状态 `3`；TCS `Task.WhenAll` 转换失败 `InvalidCastException: Unable to cast object of type 'Old8Lang.AST.Expression.Value.TaskLangValue' to type 'System.Threading.Tasks.Task`1[System.Object]'.`（码 `RUNTIME_ERROR`）；`FromException` 多项得到 `Exception input-1` | 状态 `3`；TCS/`FromException` 多项为 `CustomError`，消息分别为 `first-input` 与 `input-1` |
| 单任务取消 | 状态 `Canceled`，未捕获 `A task was canceled.` | 状态 `4`，TCS `WhenAll` 为 `InvalidCastException`；单取消 await 为 `TaskCanceledException`，消息 `A task was canceled.`，码 `RUNTIME_ERROR` | 状态 `4`，`CustomError`，消息 `One or more errors occurred. (A task was canceled.)` |
| 混合/全取消 | 全取消在首个未捕获 `await Task.WhenAll({c1.Task,c2.Task})` 处中止，只输出 `cancel-status-1:Canceled`、`cancel-status-2:Canceled`；混合取消+失败同样中止于 `mixed-fail` | 状态 `4`/`3`；取消+成功 TCS 走 `InvalidCastException` 路径 | 混合 `CustomError` 消息 `mixed-fail`；取消+成功 TCS 为 `CustomError`（含 AggregateException 文本） |
| 成功与 lambda 失败 | 成功输出 `ok-results:[10, 20, 30]`、`ok-count:3`；lambda 失败为原始 `String`（`lambda-fail`，成员读取 `AttributeError`） | 同解释器的成功与原始字符串失败 | 成功一致；lambda 失败为 `CustomError`，消息 `lambda-fail`，码 `RUNTIME_ERROR` |
| 语言 async 失败进入 `WhenAll` | 原始 `String` | 原始 `String` | `CustomError`（`RUNTIME_ERROR`） |
| 多个语言 async 失败 | 保留首个输入错误 `one` | 保留 `one` | 保留 `one` |
| 宿主 `FromException` 多项等待 | 未捕获 `input-1` | `Exception input-1` | `CustomError input-1` |

**清理二次失败的旧表现：** 除 §8.4 B05 的 `finally` 二次 `throw` 替换传播中原错误、`finally` 的 `return`/`break`/`continue` 覆盖未完成返回或在异常传播期间被忽略外，非异常正常路径的 `finally` 仍执行且输出顺序保持；IL 对 async/generator `finally` 内 `return` 仍编译拒绝。

### 8.7 历史限制复核结论

| 历史说法/位置 | 复核结论 |
|---|---|
| `Docs/MODE_SUPPORT.md:179` 普通引擎错误 Message/ErrorCode/ToStr 统一 | 普通、async、线程、生成器的语言错误主体三模式一致，成立；但原始载荷成员不同且位置/时间/栈成员面不同，见 §8.5.2 |
| `Docs/MODE_SUPPORT.md:178` finally 优先级 | 与 B05 实测一致：异常传播期间 finally 的 return/break/continue 不吞掉异常，二次抛错替换原错误；普通待完成 return 可被 finally return 覆盖 |
| `Docs/MODE_SUPPORT.md:280` 线程 `throw` 后 `Join()` 保留原始语言错误 | 显式原始 `throw` 三模式保持原值，成立；线程内引擎除零在 IL 变成 `InvalidOperationError`，文档表述过宽，仍可复现 |
| `Docs/MODE_SUPPORT.md:345` 与 async/generator finally return | IL 编译拒绝仍可复现（既有用例通过），解释器/VM 允许 |
| `Docs/MODE_SUPPORT.md:385` / §8 项 16“IL catch 读取 `.Message` 报成员缺失” | 已过时：IL 普通/async/原始错误读取 `Message` 均返回消息；IL 真正缺失的是 `Position`/`Timestamp`/`RequestId`/`StackTrace` |
| `syntax-catalog.json` `SYN-ERR-001`“IL try/catch 直接 return 报 CLR invalid program” | 已修复/清单落后：三模式探针 `try:7`、`catch:8` 退出码 0；既有 `FinallyCompletionSemanticsTests` 通过 |
| `ThrownValueFidelityTests.cs:7` 注释称解释器把抛出值包装成 `ErrorLangValue` | 注释过时：B01 及原始字符串/对象基线显示三模式保留原值 |
| `Docs/Old8Lang.ebnf:262–266` catch/throw 形式 | 落后于 Parser：单标识符规则、`where`、单语句 `finally`、有值 throw 均未反映 |
| `Docs/README` / `MODE_SUPPORT §10` “catch (Exception e) 兜底非语言异常三模式一致” | 不完整：VM 的 `Old8Exception` 通配不匹配原始字符串，解释器不能捕获 await 宿主任务异常，IL 可捕获；单任务宿主异常与 WhenAll 行为见 §8.6.2 |
| VM 原始跨 `await` 包装为 `CustomError`、`Task.Status` 数字差异、IL TCS `WhenAll` 转换异常 | 均仍可复现，属 S9/I 迁移输入 |

### 8.8 兼容风险与处置

| 兼容项 | 旧基线事实 | S0 处置 / 迁移边界 |
|---|---|---|
| 任意值 `throw` 与 `catch (e)`/`catch`/`catch ()`/`catch (Exception e)` 原值绑定 | B01/B02：三模式保持 null/标量/容器/对象身份与可变引用；`Exception` 通配对原始字符串 VM 不同 | **保留原值绑定**（spec §5.1）；统一诊断应由后续 `Exception.Wrap` 提供，不能强制改为对象；VM 通配差异列为待统一缺口，S0 不改 |
| 父类型与错误码 | §8.5.1 全量清单 | **冻结为兼容基线**；默认不改变既有父类型/码，新增业务类型在 S1/S2 走新注册能力 |
| 单标识符 catch 兼容判定 | §8.3 的 8 种头，旧脚本解析不变 | **保留解析兼容**；建议显式 `catch (Type e)`，文档/工具提示在后续阶段补；不依据运行时导入改 AST |
| catch 绑定泄漏 | 解释器/VM 泄漏，IL 编译拒绝 | **S4 已按设计变更**：绑定只覆盖候选过滤器与处理体，退出后恢复外层同名变量；未声明读取时解释器/VM 报 `NAME_ERROR`、IL 编译报“变量未声明”。旧复现见 §8.4 B02，差异、迁移与回退边界见 §12.5 |
| 过滤器抛错行为 | B04：当前抛错逃逸到外层，非布尔按假 | **S4 已决定并实施**：仅严格布尔真通过；非布尔与可捕获失败拒绝当前候选、丢弃失败并恢复原记录继续后续候选。旧复现保留在 B04/§8.4，差异、迁移与回退边界见 §12.5 |
| 错误成员面差异 | IL 缺 Position/Timestamp/RequestId/StackTrace；VM 缺 Type/Exception，Timestamp DateTime、RequestId Guid、Position 列不同、GetType 包装名；解释器 GetType=ErrorLangValue | **S1/S7 统一成员前保留现状**；兼容子集 `Message`/`ErrorCode`/`ToStr`/`FriendlyMessage`；已有 FriendlyMessage/ToString/Exception 在可用范围保留兼容；依赖缺失成员的代码将按新增能力迁移 |
| 线程 Join 引擎错误 | IL 转 `InvalidOperationError`（`INVALID_OPERATION_ERROR`） | 记录为既有缺口，不预先改变 Thread/Join 策略（spec §5.5）；后续迁移前需单独决定 |
| 孤立 try、重复 catch、类/函数/模块同名 | 孤立 try IL 编译拒绝，解释器/VM 运行；重复 catch 解析接受；类 `ValueError` 抛入类型捕获 IL 失败；模块导出类别名不可用；模块非限定函数 IL 内联覆盖 | 冻结 B07 现状；不把旧脚本按新语义重新解释；S2 的业务异常/模块身份需覆盖这些旧行为，改变前补迁移与回归 |
| `throw e` 位置与未捕获诊断 | 解释器/VM/IL 位置和诊断不同；显式 `throw e` 可能复用/偏离原位置 | S3 新规则实施时保留旧基线，提供迁移提示；旧脚本需要原位置时迁移到裸 `throw`（design §11） |
| Task 多错/取消/状态与 WhenAll | 三模式状态表示、异常类型、TCS 转换、VM 包装、解释器不可捕获宿主异常均不同 | **S9 交付手工 AggregateError，S10 按 design §7.2 切换 Task.WhenAll 结果契约**；WaitAll/WhenAny/Thread/Join 保留旧策略；切换前旧行为、迁移与回退边界见 §17.4/§17.7 |
| 旧字节码 | 1.2 旧夹具（314 字节）和新夹具（929 字节）均冻结并可读；1.0/1.1 拒绝 | **保持 1.2 读取兼容**；S10 因新增异常捕获指令与源码位置把写出版本升为 2.0，1.2 改为只读兼容，I04 新写旧读/新写新读/未知版本拒绝已复核（§18.6） |
| 资源索引既有漂移 | 15 个未登记 `Integration/Ide/**` 与 `manifest.json` 哈希不一致为 S0 前工作树既有 | 与 S0 无关，S0 时未顺手修复；后续全量刷新已补齐，最终 1289 个文件校验通过（§18.6），条目来源未删除或回退 |
| 其他既有无关问题 | 本轮定向回归未发现新的无关失败；Release 构建仅有既有警告 | 不顺手改；必要项记 `changes/Todo.md` |

### 8.9 S0 结论与待审核项

S0 的六项取证均已有上述实测命令、三模式输出、字节码冻结摘要、历史限制分类和兼容处置；新增回归只覆盖这些旧行为冻结与有效既有检查，未改运行路径，未进入 S1–S10。本节保留 S0 当时的审核对象（基线断言、解释器 catch 泄漏、VM 通配/成员差异、Task 三模式差异按现状冻结、资源索引最小登记）；后续阶段已按审核意见推进，资源索引已在全量刷新后通过 1289 校验，最终兼容处置见 §18。

## 9. S1 共享错误能力实测记录（2026-12-16）

**范围**：共享错误描述/白名单、公开标准错误构造、基础成员与 Data、HttpError.StatusCode、Exception.Wrap、每次抛出的位置与帧、宿主/任务/函数处理器上下文隔离、内部生成器中止信号排除；未改动既有运行路径的语义入口，未进入 S2–S10。

### 9.1 新增回归用例

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `tests/Old8Lang.Tests.Runtime/Diagnostics/ErrorSharedModelTests.cs` | 7 | 25 个可构造类型白名单与父类型/默认码；工厂命名码/校验/HttpError 状态码边界；活跃处理器由内向外匹配与恢复；null/引用身份匹配；任务/函数/宿主作用域隔离；GeneratorAbortException 及其反射包装排除；Data 视图惰性分配与每次抛出独立记录 |
| `tests/Old8Lang.Tests.Backends/Errors/ErrorFoundationCrossModeTests.cs` | 7 | 24 个基础错误类型 + HttpError 三模式构造与默认/命名码；参数校验错误类别与位置；Wrap 身份/Data 共享/独立空 Data/独立 Wrap/空值与标量摘要；嵌套标量 Wrap 恢复外层记录；列表/字典/自定义对象身份与不调用用户 ToStr；生成器 break 触发的内部中止不进入 catch 且 finally 执行；Wrap 命名参数与调用诊断 |

### 9.2 实测命令与结果

| 序号 | 命令（仓库根） | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet build tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --no-restore -v:q` | Debug | 成功，0 警告 0 错误 |
| 2 | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --no-build -c Debug --filter "FullyQualifiedName~ErrorSharedModelTests"` | Debug | 通过 7，失败 0，跳过 0 |
| 3 | `dotnet build tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-restore -v:q` | Debug | 成功，0 警告 0 错误 |
| 4 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-build -c Debug --filter "FullyQualifiedName~ErrorFoundationCrossModeTests"` | Debug | 通过 7，失败 0，跳过 0 |
| 5 | `dotnet build Old8Lang.slnx -c Release --no-restore -v:q` | Release | 构建成功；仅既有 `DocumentFormattingHandlerTests.cs(311,9)` xUnit2013 警告，0 错误 |
| 6 | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --no-build --filter "FullyQualifiedName~ErrorSharedModelTests"` | Release | 通过 7，失败 0，跳过 0 |
| 7 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --filter "FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~ExceptionBaselineCrossModeTests"` | Release | 通过 41（S1 7 + S0 基线 34），失败 0，跳过 0 |

### 9.3 观察、差异与风险

- 25 个公开可构造类型与默认码表、HttpError 状态码 100–599 校验、参数错误/类型错误/空白码错误在解释、IL、VM 三层一致；构造不采集位置与帧（`Line=0`、`Frames.Count=0`），每次 `throw e` 建立独立记录，原错误对象 Data 共享。
- `Exception.Wrap` 对错误对象返回同一对象；对无捕获的字符串/null/数值/集合/自定义对象返回独立 `RuntimeError` 包装，无伪造位置与帧；列表/字典与自定义 `ToStr` 抛错对象均只产生 `<List>`/`<Dictionary>`/`<NoDisplay>` 摘要，不复制、不调用用户格式化。
- Wrap 注释与探针确认 `==` 对错误对象在各模式的语言相等语义与 `ReferenceEquals` 不同（S0 已记录），身份以 Data 共享和直接返回验证，不以 `==` 断言身份。
- 生成器提前 break 在解释/IL/VM 均只执行 `FINALLY`、不进入用户 `catch`；已修正 IL 同步生成器使用 `GeneratorAbortException` 而非 `TaskCanceledException`，`IlAsyncGeneratorStream.Dispose` 吞掉该内部信号。
- 内部信号及 `TargetInvocationException` 包装在 `FromException`/`CaptureException` 中剥离后原文重抛，不产生伪错误记录。
- 宿主入口 `ExecutionModeDispatcher.Execute`、`Compiler`、`VirtualMachine.Core.Execute` 均包 `BeginHostScope()`；任务/异步/线程/回调入口包 `BeginTaskScope()`；函数作用域 `BeginFunctionScope()` 隔离处理器并由 IL/VM 函数帧释放；解释器沿用既有调用栈 push/pop。普通无错路径不构造异常记录、帧文本、链或 Data 字典（Data 视图首次访问时才创建）。
- 兼容风险：`AggregateError` 尚未开放构造，`Exception`/`SemanticError`/引擎专用错误保持不可构造；后续 S7/S9 的共享模型字段/方法已在内部类型预留但未经 S1 验收，不进入示例、支持矩阵或交付声明，将在对应阶段补测；S0 中同名用户类 `ValueError` 的 IL 基线与模块身份问题留待 S2。

## 10. S2 业务异常实测记录（2026-12-16）

**范围**：业务异常类型注册与父类解析、未声明 `init` 的子类构造透传、显式 `init` 的 `super.init` 次数/失败/继承字段、诊断保留成员冲突、父类捕获与用户字段/方法/错误码独立性、导入别名与模块内身份、默认继承映射对比旧 CLR 层次。未进入 S3–S10，未改既有模块装载/类表结构。

### 10.1 新增回归用例

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `tests/Old8Lang.Tests.Backends/Errors/ErrorFoundationCrossModeTests.Business.cs` | 10 | C04 两级业务继承经父类捕获保留具体类型/用户字段/方法/Data 且修改回写原对象；三级继承经中层、基层依次捕获；未声明 `init` 子类透传、命名实参与默认 `Message`/码；显式 `init` 正常一次、零次/两次 `super.init` 与基部失败报错、分支路径、继承字段/方法、自有错误码独立；`Message`/`Format`/`Data` 保留成员冲突在三模式均报 `TYPE_ERROR` 且位置一致；普通同名类不被当成业务异常；本地 `ValueError`/`Error` 函数遮蔽保留；选择性别名导入业务类型捕获；别名导入业务父类继承与捕获；双模块别名各自业务身份局部化与交叉不误配 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/ErrorSharedModelTests.cs` | 8（7 项 S1 + 1 项 S2） | 新增 C07：按 CLR 基类链重建旧父类匹配矩阵，逐项断言 `GetParentName` 与 `IsSameOrSubtype` 未新增/丢失匹配；`ArithmeticError`/`LookupError`/`DirectoryNotFoundError` 仍不在描述表且无子项挂入；根 `Exception` 父名称为空 |

### 10.2 实测命令与结果

| 序号 | 命令（仓库根） | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet build tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --no-restore -v:q` | Debug | 成功，0 警告 0 错误 |
| 2 | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --no-build -c Debug --filter "FullyQualifiedName~ErrorSharedModelTests"` | Debug | 通过 8，失败 0，跳过 0 |
| 3 | `dotnet build tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-restore -v:q` | Debug | 成功，0 警告 0 错误 |
| 4 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-build -c Debug --filter "FullyQualifiedName~ErrorFoundationCrossModeTests"` | Debug | 通过 17（S1 7 + S2 10），失败 0，跳过 0 |
| 5 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --no-build -c Debug --filter "FullyQualifiedName~ExceptionBaselineCrossModeTests|FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~ImportedSuperCrossModeTests"` | Debug | 通过 66（S0 基线 34 + S1 7 + S2 10 + 导入模块 supers 15），失败 0，跳过 0 |
| 6 | `dotnet build Old8Lang.slnx -c Release --no-restore -v:q` | Release | 构建成功；仅既有 `DocumentFormattingHandlerTests.cs(311,9)` xUnit2013 警告，0 错误 |
| 7 | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --no-build --filter "FullyQualifiedName~ErrorSharedModelTests"` | Release | 通过 8，失败 0，跳过 0 |
| 8 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --filter "FullyQualifiedName~ExceptionBaselineCrossModeTests|FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~ImportedSuperCrossModeTests"` | Release | 通过 66，失败 0，跳过 0 |

### 10.3 观察、差异与兼容风险

- **C04/C05 三模式一致**：业务子类经父类 `catch` 命中后 `typeof` 保留具体类名，用户字段、方法、`Data` 与 `Message`/`ErrorCode` 可读且修改回写原对象；三级继承逐层向祖类捕获不丢字段；自有 `ErrorCode` 不参与父类匹配，父类捕获仍以声明继承关系为准。
- **构造路径**：未声明 `init` 的派生类透传父类 `init` 与命名实参；显式 `init` 调 `super.init` 一次正常，零次/两次分别在实例化时抛出 `CONSTRUCTOR_ERROR`，基部构造失败（如 `super.init(null)`）抛出原始 `TYPE_ERROR` 且不产生可用半成品（`NO-SUPER-LEAK`/`TWICE-LEAK`/`FAIL-LEAK` 均未输出）；分支中仅部分路径调用 `super.init` 按实际执行路径校验。
- **诊断保留成员**：`Message` 字段、`Format` 方法、`Data` 静态成员在声明/编译阶段均报 `TYPE_ERROR`，消息含类名与成员名，位置统一为 `2:12`/`2:17`/`2:19`（`SourcePosition.Column` 0 起算即 11/16/18）；`-s` 仅做语法检查不承担该语义校验。普通类 `FakeError` 不带异常诊断成员与构造能力，不被业务捕获误命中；本地函数 `ValueError`/`Error` 遮蔽保持原有函数调用行为。
- **别名与模块身份**：选择性别名导入 `SameError as AError` 的类型构造、别名父类继承及按别名捕获三模式一致；两个模块通过模块别名 `import ... as` 导出同名业务异常类时，三模式各自保持模块身份，`ea:A:CODE_A`、`eb:B:CODE_B` 与交叉 `missA`/`missB` 全部一致（2026-12-17 实测 `/tmp/o8_modprobe/alias.old8` 复核）。实现上新增可见模板解析路径（`VariateManager.ResolveTypeTemplate`），使父类/Mixin/接口/catch 解析优先取当前作用域绑定（含导入别名），并修正 `MatchesExpectedName` 在解析到非业务类型身份时不再回退按内置短名匹配；`LangErrorTypes.GetParentName(Exception)` 统一返回根空父名。
- **C07 旧匹配矩阵**：对 69 个内置描述逐项按 CLR 基类链构成旧祖先闭包，与 `LangErrorTypes.IsSameOrSubtype` 全矩阵比对无新增、无丢失；候选 `ArithmeticError`/`LookupError`/`DirectoryNotFoundError` 未加入，也无描述挂入这些候选父名；`Old8Exception` 保持全类型可捕获别名。
- **兼容风险（既有缺口，未在本阶段扩大修复；2026-12-17 逐模式复测纠正）**：
  1. **模块别名导入**：两个模块各自声明同名业务异常类（`SameError : RuntimeError`）并通过 `import "./mod_a.old8" as a` / `import "./mod_b.old8" as b` 使用时，解释器、IL、VM 均为 `ea:A:CODE_A`、`eb:B:CODE_B`、`hitA:A`、`missA`、`hitB:B`、`missB`，不存在此前的 IL 按裸类名合并误捕获。
  2. **解释器选择性别名导入两个同名业务类**：`import { SameError as EA }` 与 `import { SameError as EB }` 时，解释器在加载第二模块报 `DUPLICATE_NAME_ERROR 类 'SameError' 已被定义`；IL/VM 正常区分并输出 `ea:A`、`eb:B`、`hit-EA`、`hit-EB`。
  3. **选择性别名导入后原类名捕获**：`import { BaseBiz as B }` 后 `catch (BaseBiz original)`，解释器命中并输出 `business-original:WRONG`，IL/VM 落到 `Exception` 兜底输出 `business-original:FALLBACK`；别名 `catch (B alias)` 三模式均命中。普通类对照 `import { Plain as P }` 后 `catch (Plain original)` 为解释器/VM 命中、IL 兜底。差异先于业务异常存在，S2 未改旧解析路径，已登记 `changes/Todo.md` 待模块可见名规则统一后修复并回归。
  4. S0 冻结的普通用户类 `ValueError` 在 IL 抛入类型捕获的旧失败仍由 S0 基线断言覆盖；S2 不改变其预期，业务异常新增能力通过显式 `: RuntimeError` 继承启用。

## 11. S3 重抛、显式原因与链查询实测记录（2026-12-16）

**范围**：ThrowStatement 可空操作数/`from`/显式空原因、裸重抛词法处理器上下文、嵌套与内层清理恢复、跨 await/yield 与独立任务记录恢复、显式/隐式原因链与抑制、自环/长链防护。未进入 S4–S10，未新增或重排 VM 操作码，未改动字节码版本 1.2 格式。

### 11.1 新增与扩展回归

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `tests/Old8Lang.Tests.Parser/Statements/ThrowStatementS3Tests.cs` | 19 | P01 裸 throw/throw null/throw x from null 的 AST、位置与文本；P02 无处理器、catch 中定义的新函数/lambda/async lambda、defer、独立 finally、try 体裸 throw 拒绝；catch 内嵌套/循环/finally 裸 throw 允许；P03 `throw from e`、重复 from、注释与分号断句、旧跨行 throw、不支持表达式位置拒绝 |
| `tests/Old8Lang.Tests.Backends/Errors/ErrorThrowChainCrossModeTests.cs` | 9 | R01 裸重抛与显式 `throw e` 保留/新建位置、请求标识、备注与原因；R02 重赋值捕获变量、内层 catch 退出后裸重抛；R03 catch 内 await、独立任务交错、生成器 yield 后裸重抛恢复各自处理器；R04 内层无匹配清理一次；H01 链 C/B/A、根 A；H02 隐式 Context、显式 Cause、`from null` 抑制且 Context 仍可读；H04 左右求值顺序与失败短路；H05 自环 `VALUE_ERROR` 与长链无递归爆栈；H06 原始字符串带原因同时保留原值/包装原因；W03 同记录备注共享 |
| `tests/TestFiles/Conformance/errors/rethrow_origin.old8` + manifest `FILE-RETHROW-001` | 共享入口 | R01 裸重抛保留第 3 行与 `first`，三模式 stdout 精确为 `3\nfirst\n` |
| `tests/TestFiles/Conformance/errors/throw_bare_no_handler.old8` + manifest `FILE-ERROR-002` | 共享入口 | P02 无处理器裸 throw：Parse 阶段 `SYNTAX_ERROR`、`SyntaxError`、第 2 行，消息含“裸 throw” |
| `tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/VMBytecodeSerializationTests.cs` | 40（新增 1；S10 后 46） | 旧 1.2 夹具 314/929 字节冻结与执行、拒绝 1.1、新写读往返；新增 S3 链与裸重抛持久化往返：写出头 `38 44 4C 4F 01 00 02 00`，读回执行输出一致（S10 升 2.0 后见 §18.6） |

### 11.2 实测命令与结果

| 序号 | 命令（仓库根） | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --nologo` | Release | 通过 1144，失败 0，跳过 0（含 S3 19） |
| 2 | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --nologo --filter "FullyQualifiedName~ErrorSharedModelTests"` | Release | 通过 8，失败 0，跳过 0 |
| 3 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --nologo --filter "FullyQualifiedName~ErrorThrowChainCrossModeTests|FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~ExceptionBaselineCrossModeTests"` | Release | 通过 60（S0 34 + S1/S2 17 + S3 9），失败 0，跳过 0 |
| 4 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --nologo --filter "FullyQualifiedName~FileConformanceBridgeTests"` | Release | 通过 39，失败 0，跳过 0（含新两个入口） |
| 5 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --nologo --filter "FullyQualifiedName~VMBytecodeSerializationTests"` | Release | 通过 40，失败 0，跳过 0（含新增 S3 字节码往返 1） |
| 6 | `dotnet run --project apps/Old8Lang.App -c Release -- -s tests/TestFiles/Conformance/errors/rethrow_origin.old8` | Release | 退出码 0，语法通过 |
| 7 | `dotnet run --project apps/Old8Lang.App -c Release -- -f tests/TestFiles/Conformance/errors/rethrow_origin.old8` | Release | 退出码 0，输出 `3` / `first` |
| 8 | `dotnet run --project apps/Old8Lang.App -c Release -- -il tests/TestFiles/Conformance/errors/rethrow_origin.old8` | Release | 退出码 0，输出 `3` / `first` |
| 9 | `dotnet run --project apps/Old8Lang.App -c Release -- -vm tests/TestFiles/Conformance/errors/rethrow_origin.old8` | Release | 退出码 0，输出 `3` / `first` |
| 10 | `dotnet run --project apps/Old8Lang.App -c Release -- -s tests/TestFiles/Conformance/errors/throw_bare_no_handler.old8` | Release | 退出码 1，`SYNTAX_ERROR`，位置 `2:5`，消息“裸 throw 只能在 catch 处理体内使用，当前没有可重抛的异常。” |
| 11 | 将共享夹具第 5 行替换为 `throw e` 后分别运行 `-f/-il/-vm` | Release | 三模式均输出 `5` / `first` |
| 12 | `dotnet build Old8Lang.slnx -c Release --no-restore --nologo -v:q` | Release | 0 警告，0 错误 |
| 13 | 对 `/tmp/s3hframes.old8` 运行 `-f/-il/-vm` 检查生成器原帧 | Release | 解释器/VM 帧为 `consume:10`；IL 为 `gen:1`、`consume:10`，未重复追加 |
| 14 | 对 `/tmp/s3genleak.old8` 运行 `-f/-il/-vm` 检查生成器完成后栈清理 | Release | 三模式均只输出 `consume:4` 帧，无生成器帧泄漏 |
| 15 | `python3 tests/Tools/refresh_resource_index.py --check` | - | S3 时新增两个夹具与 manifest/六份 Parser 差分记录已登记且哈希一致；当时余下 S0 前既有的 15 个 `Integration/Ide/**` 未登记项。后续全量刷新已补齐，最终 1289 个文件校验通过（§18.6） |

### 11.3 观察、差异与兼容风险

- **R01 与 R02**：裸重抛保留 originally thrown 记录的位置、请求标识、既有帧/备注/原因并忽略捕获变量重赋值及内层已退出 catch；显式 `throw e` 在同一错误对象上建立新记录，定位到显式 throw 行、生成新请求标识、保留已追加备注和显式原因。共享夹具三模式一致；测试代码中第 3 行原始抛出、显式 `throw e` 在文件第 25 行，三模式一致。
- **R03 跨挂起/任务**：catch 内 await 恢复后裸重抛、独立任务交错执行时每条记录恢复到自己的处理器（`AsyncLocal` 处理器栈 + 函数边界隔离），备注不重复；VM 对跨 await 的语言错误与业务异常恢复为共享异常类型并保留位置/码/帧；原始标量载荷跨 await 仍按 S0 基线包装为 `CustomError`，未擅自改变既有行为。IL 异步状态机在首次 `MoveNext` 登记调用帧并在退出恢复，帧数与解释器/VM 一致（1 帧）。
- **R03 生成器帧差异**：同一“yield 后裸重抛”在解释器/VM 的原始抛出记录只含调用者帧 `consume:10`，IL 额外含生成器函数帧 `gen:1`（生成器状态机登记），裸重抛不重复追加；生成器运行完成后三模式均不残留生成器帧。该差异属既有帧采集口径，留待 S7 帧统一，不影响原值/类型/位置/备注验收。
- **H01–H06**：显式链 C→B→A、根 A、每项位置保持；未写 `from` 走隐式 Context，显式不同原因覆盖 Context，`from null` 抑制自动链但主动 Context 仍可查询；`throw null from e` 产生抑制，`from Exception.Wrap(e)` 保留 Value 为空的真实原因；带副作用左右操作数严格左到右各一次，左侧失败不求右侧；自环在显式构造链上抛可捕获 `ValueError`（`VALUE_ERROR`），宿主/隐式循环截断，长链无递归爆栈；原始字符串带 `from` 外层仍见原始字符串，通过 Wrap 访问原因，类型不变。
- **W03/记录恢复**：同一捕获记录 `Wrap` 共享 `Data`/备注；内层标量重抛按最近匹配记录恢复外层记录；内层无匹配与 finally 清理恰好一次后外层看到原始类型/位置。
- **I04 持久化**：S3 未新增/重排操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）；旧 314/929 字节夹具读回执行、1.1 拒绝、新链/裸重抛写入读回执行全部通过；S3 构建期间 AST 差分记录因 ThrowStatement 字段增加同步更新，资源索引已按实际文件补齐。

## 12. S4 捕获与筛选实测记录（2026-12-16）

**范围**：结构化 `CatchClause`（类型集合、绑定方式、过滤、跨度）、联合类型捕获、省略变量/弃元/命名、父子重叠与重复项、`where` 严格布尔与失败隔离、候选绑定恢复、处理体失败不进入同层兄弟、异步/生成器/VM 嵌套清理。未进入 S5–S10；未新增或重排 VM 操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）。

### 12.1 新增与扩展回归

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `tests/Old8Lang.Tests.Parser/Statements/TryStatementS4Tests.cs` | 13 | P04：联合类型顺序/逐项坐标/命名绑定/过滤/块跨度、行尾弃元、小写类型名；P05：前导/尾随竖线、双竖线、逐项写变量、缺括号/缺 `{}`、`where` 后缺右括号的错误位置、单错误与恢复后继续报告；P08：过滤器内直接 `await`/`yield` 的上下文诊断，嵌套 lambda 内 `await` 与处理体内 `yield` 仍允许 |
| `tests/Old8Lang.Tests.Backends/Errors/CatchClauseS4CrossModeTests.cs` | 9 | U01/U02 联合命中、父类/子类与重复项、未命中回退、省略变量与隐式 `exception`、弃元、通配 `Exception`；U03 假/非布尔/过滤抛错、下一候选见原记录、计数副作用保留、外层同名恢复；U04 处理体抛错不落兄弟、闭包读取本次绑定、隐式变量/弃元；处理体新声明变量仍在 catch 后可见；I01 生成器交错/重抛（解释器）；I02 异步与状态机控制流；I03 VM 嵌套、方法内捕获、递归展开与连续调用 |
| `tests/Old8Lang.Tests.Backends/Baseline/ExceptionBaselineCrossModeTests.cs` | 35（改写 3） | 原“catch 绑定泄漏”断言改为恢复外层同名绑定（命名与隐式 `exception`）与未声明读取的三模式差异；过滤旧用例改名并改为抛错拒绝后的新预期 `filter-throw:String:false` |
| `tests/TestFiles/Conformance/errors/catch_union_filter.old8` + manifest `FILE-CATCH-001` | 共享入口 | 联合命中父子类、省略变量、弃元、处理体抛错到外层、过滤计数与拒绝、原始字符串通配；三模式 stdout 精确为 §12.2 第 7 项所列 7 行 |

结构面核对：`TryStatement.CatchClauses` 持有 `CatchClause{Types, BindingKind, Variable, Filter, Body, Position, EndPosition}`；全仓检索无遗留 `CatchBlocks`/`CatchTypes`/`CatchVariable` 字段。LSP `SymbolTableBuilder` 按 `Types` 拼接联合类型并按 `BindingKind` 只声明命名绑定；`AsyncExpressionAwaitLowerer` 克隆时保留 `Types`/`BindingKind`；异步状态机扫描 `clause.Filter` 与 `clause.Body`；解释器/IL/VM 统一通过 `BoundName` 处理命名、省略与弃元。

### 12.2 实测命令与结果

| 序号 | 命令（仓库根） | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~TryStatementS4Tests"` | Debug | 通过 13，失败 0，跳过 0 |
| 2 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~CatchClauseS4CrossModeTests|FullyQualifiedName~ExceptionBaselineCrossModeTests"` | Debug | 通过 44（S4 9 + 基线 35），失败 0，跳过 0 |
| 3 | `dotnet build Old8Lang.slnx -c Release --no-restore --nologo -v:q` | Release | 构建成功；仅既有 `DocumentFormattingHandlerTests.cs(311,9)` xUnit2013 警告，0 错误 |
| 4 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-build --nologo` | Release | 通过 1157，失败 0，跳过 0（含 S4 13） |
| 5 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~CatchClauseS4CrossModeTests|FullyQualifiedName~ExceptionBaselineCrossModeTests|FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~ErrorThrowChainCrossModeTests"` | Release | 通过 70（基线 35 + S1/S2 17 + S3 9 + S4 9），失败 0，跳过 0 |
| 6 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --nologo --filter "FullyQualifiedName~FileConformanceBridgeTests"` | Release | 通过 41，失败 0，跳过 0（含新入口 `FILE-CATCH-001`） |
| 7 | `dotnet run --project apps/Old8Lang.App -c Release --no-build -- -s/-f/-il/-vm tests/TestFiles/Conformance/errors/catch_union_filter.old8` | Release | 四条命令退出码均 0；`-s` 语法通过；`-f/-il/-vm` 输出均为 `union:ChildAlphaError:CHILD`、`omitted:KeyError:KEY_ERROR`、`discard`、`handler:first`、`outer:body-boom`、`filter:ORIG:2`、`wildcard:String:raw` |
| 8 | `python3 tests/Tools/refresh_resource_index.py --check` | - | S4 时新夹具、manifest 与六份 Parser 差分记录哈希一致，余下 S0 前既有的 15 个 `Integration/Ide/**` 未登记项；全量刷新后最终 1289 个文件校验通过（§18.6） |
| 9 | 对 `/tmp/s4_bodylocal.old8` 运行 `-f/-il/-vm` | Debug | 三模式均输出 `in:boom`、`body:kept`、`outer:outer`：处理体新声明变量仍在 catch 后可见，仅捕获绑定恢复 |
| 10 | 对 `/tmp/il_closure_nested_probe.old8` 运行 `-f/-il/-vm` | Debug | 解释器/VM 输出 `after/1/2`，IL 输出 `before/0/1`；确认嵌套块闭包快照是既有通用 IL 差异，非 S4 引入，已记入 `changes/Todo.md` |

### 12.3 观察、差异与风险

- **U01/U02 联合匹配**：候选按源码顺序求值，类型集合任一命中即进入候选；未命中不绑定、不执行过滤器。父子类型重叠、重复项与先父后子不会重复求值过滤器，首个通过者执行处理体；未通过或未命中继续下一候选。省略变量绑定 `exception`，显式 `_` 不绑定，`(ValueError | TypeError _)` 与命名形式按同一类型集合判定。
- **U03 过滤判定**：三模式统一只接受严格布尔真；`false`、数字、字符串、`null` 均拒绝，过滤器内可捕获的语言失败也拒绝并恢复原记录。拒绝后计数器副作用保留，下一候选看到原始异常与原始错误码，进入下一候选前临时绑定已撤销；过滤失败不会被同层后续候选再次当作新异常处理。
- **U04 处理体与闭包**：处理体抛出的错误不会落入同层兄弟候选，按普通控制流交给外层 `catch`；处理体内创建的闭包读取到本次捕获绑定，外层同名变量在候选结束后恢复。处理体新声明的变量按旧规则提升、catch 后仍可读，与设计“仅恢复捕获绑定”一致。
- **异步、生成器与 VM 清理**：I02 覆盖异步循环内的 `continue`/`return`、跨 `await` 过滤与处理体抛错，重复调用输出稳定；I03 覆盖 VM 方法内捕获、嵌套 try、递归展开与连续调用，栈与异常表正确处理。I01 生成器交错恢复、`yield` 后裸重抛与普通 catch 在解释器通过，结束时处理器深度回到运行前；IL/VM 的语言生成器不支持测试代码手动逐步调用（既有边界），因此 I01 不跨模式断言。
- **P08 诊断**：过滤器内直接 `yield` 原先落到通用“无法识别的主表达式类型 'Yield'”，现与直接 `await` 一样在解析期给出上下文诊断并定位到 token；嵌套 lambda 内的 `await` 与处理体内的 `yield` 不受影响。
- **差分记录**：`TryStatement` 的文本表示由旧 `CatchBlocks` 元组变为 `CatchClauses` 结构化字段，`ThrowStatement` 也已带 S3 字段；完整 Parser 测试刷新了 6 份差分记录，资源索引已按实际文件同步哈希。任何外部工具若解析旧记录文本需同步迁移。
- **既有边界（未扩大修复）**：IL 在嵌套块内创建的闭包按快照捕获外层局部，解释器/VM 写回共享变量；对照探针证明普通 `if`/`for` 同样存在，属既有通用差异，已记入 `changes/Todo.md`。IL 异步 catch 体虽在 CLR 异常块之外顺序清理处理器状态，I02 与处理体抛错探针未观察到可见的处理器泄漏，本轮未改动该结构，留待 S5/S7 统一清理路径时复核。

### 12.4 兼容差异与迁移、回退边界

| 变更 | 旧行为（S0 基线） | S4 行为与证据 | 迁移写法 | 回退边界 |
|---|---|---|---|---|
| catch 绑定作用域 | 解释器/VM 在 catch 后仍能读 `e`；IL 同场景编译报“变量 'e' 未声明” | 绑定只覆盖过滤器与处理体，退出后恢复外层同名变量；未声明读取在解释器/VM 报 `NAME_ERROR`、IL 编译拒绝。证据见 §8.4 B02 与 §12.1 基线 35 项 | 需要 catch 后继续使用时，在 try 前声明或显式赋给外层变量：`caught <- null; try { ... } catch (ex) { caught <- ex }` | 按模式回退候选绑定恢复：解释器 `TryStatementRuntimeExtensions`、IL `CompilerVisitor.CatchBinding.cs`/`CompilerVisitor.Statements2.cs`、VM `BytecodeVisitor.Statements.Exception.cs` 与 `BytecodeCompiler.BeginCatchBinding`/`Scope.BeginBindingShadow`；联合类型语法与本项独立，可保留 |
| 过滤非布尔与抛错 | 非布尔按真值判定；过滤器抛错逃逸到外层 catch | 仅严格布尔真通过；非布尔或可捕获失败拒绝当前候选、丢弃失败并继续后续候选。旧 `filter-throw:String:true` 现为 `false`，见 §8.4 B04 与 §12.1 | 条件表达式确保返回 `bool`；若旧逻辑依赖过滤失败跳外层，把可能失败的操作移入处理体并显式 `throw` | 回退三模式过滤接受与失败表项（`CatchFilterRuntime`、解释器 `FindMatchingCatchBlock`、IL `EmitCatchClauseTypeMatch`/过滤分支、VM 过滤标记与 `__error_filter_accept`）；联合捕获语法可独立保留 |
| 联合类型语法与诊断 | 仅单类型或兼容单名；过滤器直接 `yield` 报通用主表达式错误 | `catch (A | B e)`、行尾弃元、省略变量与命名形式可用；非法竖线/变量/括号在解析期定位并恢复到下一子句；直接 `await`/`yield` 有专用上下文诊断。证据见 §12.2 第 1、4、7 项 | 新脚本直接使用；旧单类型脚本无需迁移。依赖旧错误文本的解析工具需改为新诊断 | 回退 Parser 联合头/`CatchClause` 节点及三后端按 `Types` 分派；单类型路径仍走同一入口，回退后旧脚本保持可用 |
| AST 文本与差分记录 | `CatchBlocks=[ValueTuple(...)]` 形式 | `CatchClauses=[CatchClause{Types=..., BindingKind=...}]`，便于区分省略与弃元；6 份记录与资源索引已同步 | 外部差分/快照工具按新字段读取；不要从文本反推绑定方式 | 回退 `TryStatement`/`CatchClause` 的 `ToString` 与记录文件；运行时语义不依赖记录文本 |

### 12.5 S4 结论

S4 四项任务均已实施并有三模式证据：结构化 clause 替换旧元组且符号表/状态机/克隆路径已更新；联合捕获覆盖省略、弃元、父子重叠、同名与无条件兜底；过滤器作用域恢复、失败隔离、非布尔与挂起诊断通过；有副作用过滤器只求值一次，处理体失败不进入同层下一候选。Parser 全量 1157、异常相关 Backends 70、Conformance 桥接 41 均通过；新增共享入口三模式输出一致；未新增操作码或改变字节码版本。已知的两项跨模式边界（IL 嵌套块闭包快照、IL/VM 生成器手动逐步调用）均为既有差异，未纳入 S4 修复，已记录 `changes/Todo.md` 或留待后续阶段。等待只读审核后再进入 S5。

## 13. S5 成功分支实测记录（2026-12-16）

**范围**：`try ... catch ... [else] ... finally` 的 else 成功分支：语法与非法排布、确定赋值交集规则、三后端正常/已处理/未处理/裸重抛/早退（return/break/continue）/else 自身抛错、异步挂起恢复与生成器恢复、finally 恰好一次清理；同时包含为满足 PerformanceSmoke 门禁而做的异常捕获信息惰性化（语义不变，见 §13.3）与由此暴露的 VM 类方法捕获回归修复。未进入 S6–S10；未新增或重排 VM 操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）。

### 13.1 新增与扩展回归

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `tests/Old8Lang.Tests.Parser/Statements/TryStatementS5Tests.cs` | 7 | 子句顺序与 `Count`/索引按 try→catch→else→finally；仅 finally 的旧写法保持可用；非法位置定位到出错子句并恢复；`else` 写在 `finally` 之后拒绝；裸 `try` 后孤立 `else` 拒绝 |
| `tests/Old8Lang.Tests.Backends/Errors/TryElseS5InterpreterTests.cs` | 13 | 正常完成进入 else 且 finally 一次；已处理/未处理跳过 else；return/break/continue 跳过且清理一次；else 抛错不落同层 catch 且 finally 一次；确定赋值（if/else 双分支、必抛分支）允许读取；单分支赋值、可能零次循环拒绝；外层变量与函数参数沿用旧规则；生成器恢复不重复执行 try |
| `tests/Old8Lang.Tests.Backends/Errors/TryElseS5CrossModeTests.cs` | 14 | 正常/已处理/未处理三路径；`BareRethrowSkipsElseAndCleansOnce_AllModes`（本轮补：catch 内裸 `throw` 后不执行 else、finally 一次、外层保留原消息）；return/break/continue 提前离开；else 抛错带/不带 finally 均绕过同层 catch；确定赋值跨模式一致；未定义路径在运行前拒绝；嵌套 try/else 与 else 内 return；异步 await 后 else 恰好一次；异步 else 抛错先清理再传播；审核修复补嵌套 try/else 读取外层确定赋值、跳过作用域内 LINQ 未确定赋值拒绝 |

结构面核对：`TryStatement` 新增 `ElseBlock`（可空）并纳入 `Count`/索引；三模式与 LSP 共用 `TryElseDefiniteAssignmentValidator`（`TryGetElseVisibleNames` 缓存可见名集合），符号表、语义分析与类型推断读取同一份信息；IL 侧另更新 `AsyncExpressionAwaitLowerer`、`AsyncStateMachineGenerator` 以在挂起恢复时保留 else；VM 在函数体编译入口挂起外层 try-else 捕获集合（`_tryElseCaptures`），避免嵌套函数局部名混入外层 else 可见集合。

### 13.2 实测命令与结果

| 序号 | 命令（仓库根） | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~TryStatementS5Tests"` | Release | 通过 7，失败 0，跳过 0 |
| 2 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~TryElseS5"` | Release | S5 时通过 22（跨模式 9 + 解释器 13）；审核修复后通过 27（跨模式 14 + 解释器 13），失败 0，跳过 0 |
| 3 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-build` | Release | 通过 1164，失败 0，跳过 0（含 S5 7；刷新差分记录后复跑） |
| 4 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release` | Release | 通过 2636，失败 0，跳过 2（既有 `InfiniteRecursion` 等跳过项）；含 S5 22 与 PerformanceSmoke |
| 5 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~FileConformanceBridgeTests"` | Release | 通过 41，失败 0，跳过 0 |
| 6 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~NestedHandlers_I03_MethodCaptureUnwindAndRepeatedCalls_AllModes\|FullyQualifiedName~HighThrowRate_TryCatch\|FullyQualifiedName~CapturedDelegate_KnownSignature_DoesNotAllocatePerCall"` | Release | 通过 3，失败 0，跳过 0（此前 2 项性能门禁失败、1 项 VM 回归失败） |
| 7 | 临时分配探针（`_ScratchAllocProbe.cs`，用后已删除）对 VM 热循环测 `GC.GetAllocatedBytesForCurrentThread` | Release | NO_TRY 1,184 B；TRY_ONLY 1,616 B（改前 1,921,760 B）；THROW_EVERY 1,656 B（改前 58,561,832 B）；TRY_WITH_THROW 1,800 B（改前 16,081,976 B） |
| 8 | `O8_PARSER_GOLDEN_REGEN=1 dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --no-build --filter "FullyQualifiedName~RegenerateBaselineGoldens"` 后复跑全量 Parser | Release | 再生成通过 1；7 份差分记录各 1 行变更（`TryStatement` 文本新增 `ElseBlock=null`） |
| 9 | `python3 tests/Tools/refresh_resource_index.py --check` | - | 资源索引校验通过：1288 个文件 |
| 10 | `dotnet build Old8Lang.slnx -c Release --no-restore --nologo -v:q` | Release | 构建成功；仅既有 `DocumentFormattingHandlerTests.cs(311,9)` xUnit2013 警告，0 错误 |

### 13.3 观察、差异与风险

- **else 语义**：只在 try 正常完成且未进入任何 catch 时执行且仅一次；已处理、未处理、catch 内裸重抛、return/break/continue 均不执行 else；上述每条路径 finally 各执行一次。else 抛出的错误不会落入同层 catch 候选，先执行 finally 再向外传播（带/不带 finally 均验证）。异步 await 恢复后 else 仍只执行一次；生成器恢复不重复执行 try 主体。
- **确定赋值**：else 内可读的 try 内新建局部名取“try 块所有正常落底路径都已赋值”的交集；if/else 两分支都赋值即算确定，某分支必抛（无落底路径）也计入；循环可能零次执行、只在一个分支赋值则保守拒绝。错误在运行前以 `SemanticError` 定位到读取标识符，解释/IL/VM 与 LSP 共用同一分析。仅当 `ElseBlock` 存在时才做交集检查，旧脚本（无 else）规则不变。
- **实现期修复的递归漏洞**：确定赋值分析的遍历最初在 `ExternStatement`/`ExtensionDeclaration`/`SetStatement` 这类“子索引返回自身”的节点上无限递归导致栈溢出；现与 `DeferStatementScanner` 同法用 `ReferenceEqualityComparer` 实例集合去重（`TryElseDefiniteAssignmentValidator` 的 `Visited`/`CollectAssignedNames`）。
- **捕获信息惰性化（性能门禁）**：新增 `Old8Lang.Runtime/Execution/ErrorSyntaxScanner.cs`。VM 采用“顶层单元 + 每个函数体”两级判定：`BytecodeCompiler.Compile` 只扫描顶层语句，`CompileFunctionBody` 在编译每个函数/类方法/lambda 体前按该体重新扫描并在结束时恢复（`NeedsErrorCapture` 保存/恢复）。无过滤器、无命名绑定、catch 体内无 `throw`、单元内无裸 `throw`/`throw ... from ...` 的块不发射 `__error_depth/__error_capture/__error_trim/__error_push/__error_pop/__error_rethrow/__error_prepare_throw`，`Throw` 直接由同帧异常表分发给 catch（零记录分配）。IL 每个函数体按 `ErrorSyntaxScanner.ContainsTryOrThrow(body)` 选择具名或零参函数作用域登记，纯计算函数恢复无分配入口。
- **性能门禁回归细节**：`CapturedDelegate_KnownSignature_DoesNotAllocatePerCall` 在引入零参 `EmitBeginFunctionScope` 后首次被走到，`LangErrorBridge` 里 `GetMethod(nameof(LangErrorRuntime.BeginFunctionScope))` 因 3 个重载歧义抛 `AmbiguousMatchException`；现按 `Type.EmptyTypes` 选取零参重载。VM `HighThrowRate_TryCatch` 原先每次 try 约 48 B、每次 throw 约 1.4 KB 的全量记录分配，惰性化后 40,000 次循环总分配降到 1.6 KB 级（见 §13.2 第 7 项）。
- **VM 类方法捕获回归（本轮修复）**：单元级扫描无法到达类方法体（类体成员是 `ClassFuncInitStatement`，包着 `FunctionSyntax.Body`，`Count=0`），`CatchClauseS4CrossModeTests.NestedHandlers_I03` 的 `e.Line` 在 VM 变成 0。改为函数体编译入口按体扫描后，类方法与表达式内 lambda 都由 `CompileFunctionBody` 天然覆盖，无需表达式层遍历；该用例恢复三模式一致。
- **惰性化后的可观察边界（记录不修）**：无捕获块的错误若被外层有捕获的处理器捕获，位置/链使用回退记录而非原抛出记录（跨层源位置统一留待 S7）；IL 中不含 try/throw 的函数不再登记语言调用帧，调用栈里不会出现这些纯函数（恢复改动前零分配行为）；同一引用载荷跨单元复用 `PendingVmThrow` 的别名窗口只在极端情况下存在。以上均不影响 S5 验收断言与旧脚本输出。
- **记录文本**：`TryStatement` 的 `ToString` 在 `FinallyBlock` 前新增 `ElseBlock=...`（无 else 时为 `null`），7 份 Parser 差分记录为单行变更；外部差分/快照工具需同步迁移。

### 13.4 兼容差异与迁移、回退边界

| 变更 | 旧行为（S0 基线） | S5 行为与证据 | 迁移写法 | 回退边界 |
|---|---|---|---|---|
| try-else 语法 | 不支持 else；`try/catch/finally` 行为不变 | `catch` 与 `finally` 之间可写 `else { ... }`；正常完成进入一次，其余路径跳过；非法位置在解析期定位并恢复。证据见 §13.2 第 1、2 项 | 新脚本直接使用；旧脚本无需迁移 | 同步撤回 `TryStatement.ElseBlock`、解析器 else 分支、确定赋值分析及三后端 else 发射，保留旧 finally 路径 |
| else 内确定赋值 | 无此检查 | else 读取未在所有正常落底路径赋值的 try 内局部名在运行前报 `SemanticError`；旧脚本（无 else）规则不变 | 在 try 的所有正常出口赋值，或把变量声明在 try 之前 | 撤回 `TryElseDefiniteAssignmentValidator` 与 LSP/类型推断/三模式入口的调用；已写 else 的脚本需同时撤回语法 |
| 捕获信息惰性化 | 所有 try/throw 都发射 `__error_*` 全量记录 | 无语义变化；分配显著下降，性能门禁恢复。可观察差异见 §13.3“可观察边界” | 无需迁移；依赖调用帧包含纯计算函数或跨层原始位置的调试工具注意边界 | 撤回 `ErrorSyntaxScanner` 引用与各发射点门控（VM `BytecodeVisitor.Statements.Exception.cs`/`BytecodeCompiler`、IL 8 处函数作用域登记），恢复全量捕获 |
| 差分记录文本 | `TryStatement` 文本无 `ElseBlock` 字段 | 新增 `ElseBlock=null/<BlockStatement...>`，7 份记录单行变更，资源索引已同步 | 外部差分工具按新字段读取 | 撤回 `TryStatement.ToString` 与记录文件；运行时语义不依赖记录文本 |

### 13.5 S5 结论

S5 四项任务均已实施并有三模式证据：`ElseBlock` 与词法恢复完成，顺序/孤立/重复/嵌套在解析期校验；确定赋值交集与循环保守规则由三模式与 LSP 共用的 `TryElseDefiniteAssignmentValidator` 承担（含自引用节点去重修复）；普通执行、IL leave 目标、VM 保护区、异步挂起恢复、生成器恢复与提前离开均通过；正常、已处理、未处理、裸重抛、返回、循环转移、else 抛错与清理路径均有跨模式断言，finally 三路径各一次。门禁：Parser 全量 1164、Backends 全量 2636（含 PerformanceSmoke 与新增 9 项跨模式）、Conformance 桥接 41，全部 0 失败；解决方案 Release 构建 0 错误；未新增操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）。捕获信息惰性化的可观察边界（跨层回退记录、纯函数无语言帧）已记录，跨层源位置统一留待 S7。等待只读审核后再进入 S6。

## 14. S6 throw 表达式实测记录（2026-12-16）

**范围**：`throw` 有值表达式的受控位置（`??` 末项、`match`/`switch` 结果位、三元分支）、`from` 原因、无正常出口类型推断、`&&`/`||` 全抛右侧、IL 汇合点、VM 捕获门控、异步操作数暂存、行号语义、解析期拒绝与提示；未进入 S7–S10，未新增关键字（`throw` 仍是语句关键字），未新增或重排 VM 操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）。

### 14.1 新增与扩展回归

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `tests/Old8Lang.Tests.Parser/Statements/ThrowExpressionS6Tests.cs` | 14 | `??` 末项节点形状与行列（Position 0 基列、行 1 基）、`(a ?? b) ?? throw` 左结合链、`match`/`switch` 结果位（`IsSwitchSyntax`）、三元单分支与全抛双分支、`from` 原因与 `FromPosition`、函数/lambda 作用域为标记屏障（块标志不外泄）、顶层块标志、六类受控位置拒绝（载荷/原因尾接 `??`/三元、游离 throw、缺载荷、重复 from）、括号化载荷与原因可用 |
| `tests/Old8Lang.Tests.Backends/Errors/ThrowExpressionS6CrossModeTests.cs` | 7 | 0/false/空串直接返回、null 抛出（三模式）；`??` 链求值顺序与单次求值、全 null 末项抛出、左值非空不碰右侧；三元选中/未选中与全抛返回路径；`match`/`switch` 结果位与带 `statusCode` 的 `HttpError`；位置语义逐模式对照（见 §14.3）；catch 体内隐式 Context、显式 `from` 链计数、`from null` 抑制；异步 `await` 载荷/原因暂存、未选中分支的 await 不求值 |
| `tests/TestFiles/Conformance/errors/throw_expression.old8` + `manifest.json` `FILE-THROWEXPR-001` | 1 | 跨模式共享契约：?? 惰性与抛出、match 结果、三元分支、全 null 链，CLI 验收三模式同一 stdout |

结构面：`ThrowExpression`（Syntax/AST/Expressions）与手写 `IVisitor.VisitThrowExpression`；解析期在 `ParserContext` 增加 throw 表达式作用域栈（函数/类体、lambda、async 流体为屏障），`BlockStatement.HasThrowExpression/HasExplicitCauseThrowExpression` 由 `ParseBlock`/`ParseFunctionScopeBody`/表达式体 lambda/程序根在构建时写入；`ErrorSyntaxScanner` 三个遍历入口消费块标志（IL 登记语言调用帧、VM 决定 `__error_*` 捕获信息、catch 体内 throw 走完整捕获）；`NoNormalExitType` 内部标记参与类型合并与 IL 汇合点（T+marker→T，全抛分支满足返回路径，不作为 null/void/object）；`AsyncExpressionAwaitLowerer` 对 `ThrowExpression` 的载荷与原因分别 lowered（`hoistDirectAwait`），`??`/`&&`/`||` 右侧 await 仍走分支降低保持短路。

### 14.2 实测命令与结果

| 序号 | 命令（仓库根） | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~ThrowExpressionS6Tests"` | Debug | 通过 14，失败 0，跳过 0 |
| 2 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~ThrowExpressionS6CrossModeTests"` | Debug | 通过 7，失败 0，跳过 0 |
| 3 | CLI 三模式冒烟（`/tmp` 临时脚本，用后即弃）：`??`/三元/`match`/`from`、语义（单次求值、`&&`/`||` 全抛右、全抛三元与 match 返回路径）、捕获门控、异步操作数 | `-f`/`-il`/`-vm` | 三模式输出逐行一致；`from` 原因链 `GetChain().Count` 与隐式 Context 一致 |
| 4 | 未捕获位置冒烟：`v ?? throw ValueError("pos")`（行 3，throw 列 17）与 `throw ValueError("stmt")` 基线对照 | `-f`/`-il`/`-vm` | -f/-il 均报 `3:17`；-vm 与普通 throw 语句基线一致只带消息（既有 VM 行为，见 §14.3） |
| 5 | `O8_PARSER_GOLDEN_REGEN=1 dotnet test tests/Old8Lang.Tests.Parser/...` 后复跑全量 Parser | Debug | 再生成通过 1；复跑通过 1178，失败 0（含 S6 14） |
| 6 | 差分记录差异审计（脚本逐字符/词元对比 HEAD） | - | 109 份记录变更；新增词元恰为 `BlockStatement` 两标志（3713 处）、`ThrowStatement.CauseExpression/FromPosition/HasExplicitCause/IsBare` 与 `TryStatement.CatchClauses/CatchClause/CatchType.Name/...`，移除词元仅旧 `CatchBlocks`——全部对应方案内 S3–S6 的 AST 节点变化，无意外改动；`manifest.json` 不变（只哈希源文件） |
| 7 | `dotnet test tests/Old8Lang.Tests.Parser/... -c Release` / `Runtime` / `Backends` / `Conformance` | Release | Parser 1178、Runtime 295、Backends 2643（跳过 2 项既有栈溢出用例）、Conformance 1079，全部 0 失败 |
| 8 | `dotnet build Old8Lang.slnx -c Release` 后复跑 Conformance | Release | 0 错误；Conformance 由 1078/1079 恢复 1079/1079（首次失败因 CLI 验收桥接使用旧 Release App 二进制，重建后通过） |
| 9 | `cd Old8Lang.CodeGen && dotnet run -- --preview` 与 `--incremental` | Debug | 预览成功；51 份 `*.Accept.generated.cs` 仅生成时间戳变化，结构一致（扫描 Runtime/AST，ThrowExpression 在 Syntax 不改变生成集），已回退时间戳改动保持工作树干净 |
| 10 | `python3 tests/Tools/refresh_resource_index.py` 后 `--check` | - | 索引刷新后校验通过：1289 个文件（+1 为 `throw_expression.old8`） |
| 11 | `dotnet run --project apps/Old8Lang.App -- -s /tmp/s6_neg4b.old8` | Debug | 原因尾部拒绝：`throw 表达式的 from 原因 不能直接接 '??' 或三元分支；如需在 from 原因中使用，请加括号，例如 throw E() from (c ?? d)。`（2:49） |

### 14.3 观察、差异与风险

- **语义边界**：`a ?? b ?? throw E()` 按 `(a ?? b) ?? throw E()` 解析；左值非空（含 0、false、空串）直接返回且右侧不求值；左值本身失败传播原错；未选中分支不构造错误、不求原因、不执行其中的 `await`；载荷/原因解析到本层分支冒号、右括号、逗号、下一 `case`/`default`、右花括号为止，直接追加 `??`/三元视为边界错误（括号化可用）。证据见 §14.2 第 1、2、3、11 项。
- **捕获门控对齐 throw 语句**：值型 throw 表达式在无显式原因且不在 catch 体内时保持 VM 快路径（不发射 `__error_*` 记录）；带 `from` 或位于 catch 体时自动启用完整捕获。`ErrorSyntaxScanner` 通过块标志判定，因语句遍历无法到达表达式节点。IMPL 帧登记（IL）与 capture 开关（VM）与 `throw` 语句同一规则。
- **位置语义（记录不修）**：函数内纯值型 throw 表达式被外层捕获时，-f/-il 的 `e.Line` 等于 throw 所在行（0 基列 16/38 由解析期测试锚定），-vm 为 0——与 `throw` 语句基线逐行对照完全一致（VM 快路径不采集位置），显式 `from` 时三模式均给出正确行。属既有 VM 捕获门控的可观察边界（见 §13.3），非 S6 回归；跨层源位置统一留待 S7。
- **AST 转储文本**：`BlockStatement` 转储新增 `HasExplicitCauseThrowExpression/HasThrowExpression`，且 S3–S5 的 `ThrowStatement.CauseExpression=...`、`TryStatement.CatchClauses=[CatchClause{...}]` 字段此前未进入金标准，本次一并再生成；逐字符与词元审计确认无其他差异（§14.2 第 6 项）。外部快照/差分工具需同步迁移。
- **解析错误消息变化**：受控位置之外的 `throw`（如 `x <- throw E()`）此前落入“无法识别的主表达式类型 'Throw'”通用错误，现改为专用提示“throw 表达式只能出现在 '??' 末项、三元分支或 match/switch 结果位置”；只影响此前即失败的脚本，合法旧脚本不受影响。缺载荷、重复 `from`、`from` 后缺原因均有专用消息。
- **生成器一致性**：CodeGen 只扫描 Runtime/AST，`ThrowExpression` 在 Syntax 侧，预览/增量运行无结构差异（仅时间戳），未引入生成文件改动。

### 14.4 兼容差异与迁移、回退边界

| 变更 | 旧行为（S0 基线） | S6 行为与证据 | 迁移写法 | 回退边界 |
|---|---|---|---|---|
| throw 表达式 | 表达式位置写 `throw` 一律语法错误 | `??` 末项、三元分支、match/switch 结果位可写 `throw 载荷 [from 原因]`；其余位置专用提示。证据见 §14.2 第 1–3 项 | 新脚本直接使用；需要嵌套 `??` 载荷时加括号 | 撤回 `ThrowExpression` 节点、解析器受控位置分支、四 Visitor 方法、标记类型与块标志跟踪；已写表达式需改回语句 |
| AST 转储文本 | 无 `BlockStatement` 标志，无 `ThrowStatement.CauseExpression`/`TryStatement.CatchClauses` 字段 | 转储字段扩充，109 份差分记录一次性再生成（§14.2 第 5、6 项） | 外部差分工具按新字段读取 | 撤回 `ToString`/转储依赖字段并再生成记录 |
| 捕获门控扩展 | 仅语句级扫描 | throw 表达式经块标志参与同一门控；值型快路径分配不变 | 无需迁移；依赖 VM 快路径位置信息的调试工具注意 §14.3 边界 | 撤回块标志写入与 `ErrorSyntaxScanner` 三处消费，恢复全量捕获 |
| 拒绝提示文案 | 通用“无法识别的主表达式类型 'Throw'” | 专用受控位置/缺值/重复 from/原因尾接提示 | 无需迁移 | 撤回对应 `CreateSyntaxError` 文案 |

### 14.5 S6 结论

S6 四项任务均已实施并有三模式证据：`ThrowExpression` 与四 Visitor 完成后生成器结构一致；`??` 末项、`match`/`switch` 结果与三元分支逐项通过四关（解析器单测、解释、IL、VM 及 CLI 三模式与 Conformance 桥接）；`NoNormalExitType` 推断、`??`/`&&`/`||` 短路、全抛分支返回路径、异步操作数暂存与行列语义均已断言（VM 行为与 throw 语句基线逐行一致）。门禁：Parser 1178、Runtime 295、Backends 2643（跳过 2 项既有）、Conformance 1079，全部 0 失败；Release 构建 0 错误；资源索引 1289 校验通过；差分记录再生成经逐字符审计仅含方案内 AST 字段变化；未新增操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）。等待只读审核后再进入 S7。

## 15. S7 诊断实测记录（2026-12-16）

**范围**：补齐帧元数据、位置、时间、请求标识与建议；`AddNote`/`Notes` 追加与快照；`Format` 链呈现、源码片段、聚合成员与显示预算；`ToDict` 固定字段、深度与宽度预算；无源码映射、循环引用、超大数据、用户回调、跨任务与宿主隔离。未进入 S8–S10，未新增语法、操作码或字节码格式变化（当时版本保持 1.2；S10 升为 2.0）。

### 15.1 实现与测试面

| 文件 | 内容 |
|---|---|
| `Old8Lang.Runtime/Error/Enhanced/LangErrorFactory.cs` | `LangErrorAccess.ReadProperty/ReadOrInvoke` 暴露 `Notes`/`Frames`/`Position`/`StackTrace`/`FileName`/`Line`/`Column`/`Timestamp`/`RequestId`/`Suggestion`，以及 `AddNote`/`Format`/`ToDict`；`Format` 按类型与码、消息、位置、源码片段、帧、建议、备注、原因的次序输出，只读已保存的源码窗口，链上限 32 层、每层 128 帧、总计 64 KiB UTF-8 预算；`ToDict` 固定 9 键（`Type`/`ErrorCode`/`Message`/`Line`/`Column`/`Cause`/`Context`/`Errors`/`Truncated`），聚合宽度与因果深度共用 256 节点/32 层预算；未知位置对用户的 `Position` 返回空串，`Line`/`Column` 仍为 0。 |
| `Old8Lang.Runtime/Error/Enhanced/LangErrorBridge.cs` | 快路径抛出点登记：线程静态槽（避免每次写 `AsyncLocal` 分配），仅登记对象载荷；`NoteVmThrowPosition` 新增位置重载；`FoldPendingVmThrowPosition` 在异步任务退出前并入行号，且已有抛出位置时不覆盖原始记录。 |
| `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Exception.cs` | 删除每次 throw 的 `__error_note_throw_position` CallNative 发射（该调用会为每次抛出分配实参数组），位置改由 VM 分发侧登记。 |
| `Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs`、`VM/Instructions/VirtualMachine.Instructions.Exception.cs`、`VM/VirtualMachine.Exceptions.cs` | 五处 Throw 分派（热循环、异常指令分派、三处 finally/跳转展开循环）在弹出载荷并内联处理前登记抛出点。 |
| `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs` | 异步任务异常收尾在 `EnsureException` 前调用 `FoldPendingVmThrowPosition`，使独立任务线程上的 throw 行号能被等待方捕获。 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/ErrorDiagnosticsS7Tests.cs` | 9 项：Format 段落次序与仅用已保存片段、帧上限与省略标记、链上限与环、64 KiB 字符边界、ToDict 白名单与聚合宽度、因果深度、成员快照独立性与 Data 身份、无源码映射、内部帧过滤与异步标记。 |
| `tests/Old8Lang.Tests.Backends/Errors/DiagnosticsS7CrossModeTests.cs` | 4 项三模式：Format/链/ToDict 一致；同步与异步裸重抛前后帧/RequestId/行稳定；备注重复追加与 Timestamp/RequestId 稳定；帧成员形状与 ToDict 宽度。 |

### 15.2 命令与结果

| # | 命令 | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet test tests/Old8Lang.Tests.Runtime/... --filter "FullyQualifiedName~ErrorDiagnosticsS7Tests"` | Release | 9/9 通过；无源码映射时 `Position` 为空串、`Format` 省略位置与源码段且不创建 Data、不调用用户 `ToStr`。 |
| 2 | `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~DiagnosticsS7CrossModeTests"` | Release | 4/4 通过；Format/ToDict 三模式逐字节一致；裸重抛前后 -f/-il 帧 2、VM 帧 0（S5 门控），行号与 RequestId 三模式一致；备注重复追加为 2 条且 Timestamp/RequestId 不变。 |
| 3 | `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~ErrorThrowChainCrossModeTests"` | Release | 9/9 通过；重抛守卫未破坏 S3 的原始行、帧、备注与原因。 |
| 4 | `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~HighThrowRate_TryCatch_StaysWithinSmokeLimits" --logger "console;verbosity=detailed"` | Release | 4.30 ms / 1840 B（上限 300 ms / 1 MB）；40k 迭代 10k 次 throw，分发侧登记保持快路径零分配。 |
| 5 | Parser/Runtime/Backends/Conformance 四项目 `--no-build` | Release | Parser 1178、Runtime 304、Backends 2647（跳过 2 项既有栈溢出）、Conformance 1079，全部 0 失败。 |
| 6 | `dotnet build Old8Lang.slnx -c Release` | Release | 0 警告 0 错误。 |
| 7 | `python3 tests/Tools/refresh_resource_index.py --check` | - | 1289 个文件校验通过（S7 无新增 `.old8` 资源，未改 AST/CodeGen 输入）。 |

### 15.3 观察、差异与风险

- **抛出点登记位置前移**：VM 快路径原先由字节码在 Throw 前调用 `__error_note_throw_position`，每次抛出分配 `object?[4]`，使高抛出率 smoke 从约 1.3KB 涨到 548KB。现改由五处 Throw 分派在弹出载荷后登记（仅 `VmValueKind.Object`，基础类型跳过以免装箱），实测回到 1840 B，且跨帧捕获仍能得到 throw 行号。
- **VM 快路径帧边界**：VM 捕获门控（S5）下快路径 throw 不采集调用帧；跨函数传播时 -f/-il 为 2 帧、VM 为 0 帧，同一函数直接抛出的快照为 1 帧（`Frames` 测试三模式均断言 `shape:1:0:dict:9`）。这是既有门控边界，S7 只保证“重抛前后帧数不变”与行号/RequestId 跨模式一致，未改变门控。
- **裸重抛记录保护**：异步任务收尾的折叠只在记录尚无位置时生效；已有位置（原始 throw 行与帧）时保持原记录。若直接折叠，会把原始行号与帧替换成重抛行，S3 的 `AsyncAwaitAndIndependentTasks_RestoreOwnHandlers_AllModes` 会回退。
- **未知位置语义**：错误成员的 `Position` 返回空串，`Line`/`Column` 为 0，`Format` 省略位置与源码段；`SourcePosition.ToString()` 保持原样（未知仍输出 `0:0`），避免影响解析/诊断中已有的位置文本。
- **快照与身份**：`Notes`/`Frames`/`Errors` 每次读取返回独立浅快照，调用方修改不影响下一次读取；`AddNote` 允许重复内容；`Data` 按对象惰性创建并在多次读取间保持同一实例；格式化不读取磁盘、不调用用户格式化回调。
- **预算只约束显示**：`Format` 截断不影响 `GetChain()`、`Frames`、`Notes` 的完整数据；`ToDict` 为每次新建摘要，截断节点置 `Truncated=true` 并停止向下嵌套。

### 15.4 兼容差异与迁移、回退边界

| 变更 | 旧行为（S0 基线） | S7 行为与证据 | 迁移写法 | 回退边界 |
|---|---|---|---|---|
| 诊断成员与输出 | 可读 `Message`/`ErrorCode`/`ToStr`，无 `Format`/`ToDict`/`Notes`/`Frames` 统一面 | 新增 `AddNote`、`Format`、`ToDict` 与帧/位置/时间/请求标识成员；短输出仍为消息文本。证据见 §15.2 第 1、2、5 项 | 旧脚本无需迁移；需要结构化输出时调用 `ToDict`，需要排障文本时调用 `Format` | 撤回 `LangErrorAccess` 新成员与 `Format`/`ToDict`，保留原短消息与链记录 |
| 未知位置文本 | 无统一错误成员面；位置文本可能显示 `0:0` | 错误成员 `Position` 为 `""`；`Line`/`Column` 为 0；`SourcePosition.ToString()` 不变 | 机器判断用 `Line`/`Column`，展示用 `Position` | 撤回 `PositionText` 的空串分支，恢复原文本 |
| VM 快路径抛出点 | 跨帧捕获的 VM 记录常无行号（0） | 五处分派登记后跨帧行号可用，同步/异步一致；帧数仍受 S5 门控。证据见 §15.2 第 2、4 项 | 无需迁移；依赖“跨帧位置恒为 0”的调试工具需更新 | 撤回分发侧登记、线程静态槽与任务收尾折叠，恢复原 0 行与逐次 CallNative |
| 裸重抛任务收尾 | 任务退出折叠可能覆盖原记录 | 已有位置时保留原始行/帧/RequestId/Timestamp，裸重抛不重生成 | 无需迁移 | 撤回折叠守卫（会破坏 S3 重抛基线） |

### 15.5 S7 结论

S7 四项任务均已实施并有三模式证据：帧/位置/时间/请求标识/建议成员、`AddNote` 与快照、`Format` 段落次序与源码片段、`ToDict` 白名单与预算全部通过；无源码映射、循环引用、超大数据、重复备注、用户回调、跨任务与宿主隔离均有断言。门禁：Parser 1178、Runtime 304、Backends 2647（跳过 2 项既有）、Conformance 1079，全部 0 失败；Release 构建 0 警告 0 错误；资源索引 1289 校验通过；高抛出率 smoke 4.30 ms / 1840 B；未新增操作码，字节码版本当时保持 1.2（S10 升为 2.0，见 §18.6）。等待只读审核后再进入 S8。

## 16. S8 参数检查实测记录（2026-12-16）

### 16.1 实现与测试面

| 文件 | 内容 |
|---|---|
| `Old8Lang.Runtime/Error/Enhanced/LangErrorFactory.cs` | `LangErrorStaticApi.IsStaticOwner` 增加 `ArgumentError`；`TryInvokeArgumentGuard` 接通 `ThrowIfNull`/`ThrowIfEmpty`/`ThrowIfNegative`/`ThrowIfOutOfRange`；`ResolveArguments` 统一处理位置参数、命名参数、缺参、超参、未知名、位置与命名冲突及重复命名；`RequireNumber` 接受语言值与宿主 `int`/`long`/`double`，`NumericValue.IsNaN` 用于 NaN 判参。 |
| 同上（`ThrowIfEmpty` 分派） | 语言集合值（`ListLangValue`/`ArrayLangValue`/`DictionaryLangValue`/`TupleLangValue`）与宿主 `ICollection`/`ITuple` 统一按计数判空；惰性序列不实现这些接口，判为 `TypeError` 且不触发枚举。 |
| 同上（错误文本） | 失败消息为固定短句（`参数不能为 null`、`参数不能为空`、`参数不能为负数`、`参数不能为 NaN`、`最小值不能大于最大值`、`参数超出允许范围`），不回显用户数据；类型不符抛 `TypeError`（期望 `string | array | list | dictionary | tuple` 或 `int | double`）。 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/ArgumentGuardS8Tests.cs` | 6 项宿主侧：null 仅 null 失败；空串/空白/数组/列表/字典/元组判空与非空通过；负零、NaN、±无穷；闭区间与逆序；缺参/超参/未知名/重复/位置与命名冲突的诊断文本与调用点；空数组报错不复制载荷。 |
| `tests/Old8Lang.Tests.Backends/Errors/ArgumentGuardCrossModeTests.cs` | 5 项三模式：四个方法的边界值、命名参数、诊断码与调用点，以及一次求值（类字段计数 `calls:7`）与惰性序列不枚举（谓词不打印）。 |

### 16.2 命令与结果

| # | 命令 | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -f|-il|-vm /tmp/s8_probe.old8` | Release | 22 例三模式输出逐行一致：null 仅 null 失败；`""`/`[]` 失败而 `" "`/`[1]` 通过；`-0.0` 通过、`-1` 失败；闭区间端点通过、逆序区间与越界失败；布尔报 TypeError；命名/缺参/超参/未知名/重复命名均报 ArgumentError。 |
| 2 | 同上，`/tmp/s8_probe2.old8` | Release | 三模式一致：非空元组/字典通过；惰性 `Where` 报 TypeError 且谓词未执行（无 `enum:` 输出）；小数边界、命名乱序、超参/未知名/重复/位置+命名冲突、未知静态方法（AttributeError）一致。 |
| 3 | 同上，`/tmp/s8_probe3.old8` | Release | 三模式一致：空字典失败、空串失败、调用点行列均大于 0、相等边界通过、双精度逆序失败、非数值 TypeError、一次求值 `calls:1`。 |
| 4 | `dotnet test tests/Old8Lang.Tests.Runtime/... --filter "FullyQualifiedName~ArgumentGuardS8Tests"` | Release | 6/6 通过；宿主 `double.NaN` 在负数与区间检查中均报参数错误，`ValueTuple.Create()` 判空，错误位置为测试传入的 7:3，未知方法为 AttributeError。 |
| 5 | `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~ArgumentGuardCrossModeTests"` | Release | 5/5 通过；每个用例在解释、IL、VM 三后端输出完全一致。 |
| 6 | `dotnet test tests/Old8Lang.Tests.Runtime/...`（全项目） | Release | 310/310 通过（S7 时 304，新增 6）。 |
| 7 | `dotnet test tests/Old8Lang.Tests.Backends/...`（全项目） | Release | 2652 通过、2 跳过（既有栈溢出用例）、0 失败（S7 时 2647，新增 5）。 |
| 8 | `dotnet build tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj` 与 `...Backends...csproj` | Release | 均构建成功，无警告无错误。 |

### 16.3 观察、差异与风险

- **集合到达形态**：解释模式传 `LangValueType` 集合，IL/VM 的集合字面量以 CLR 数组或 `ValueTuple` 到达。`ThrowIfEmpty` 同时对 `ICollection`/`ITuple` 判计数，否则 IL/VM 会把 `[]` 误判为类型错误。惰性序列不实现这些接口，因此无需枚举即可拒绝。
- **NaN 仅部分模式可构造**：`0.0 / 0.0` 在解释模式抛 `ZeroDivisionError`，IL/VM 得 `NaN`，这是既有模式差异，与 S8 无关；守卫的 NaN 分支由运行时单元测试用宿主 `double.NaN` 覆盖，三模式语言用例不依赖该差异。
- **空元组字面量不可写**：语言不接受 `()` 表达式，空元组判空改用宿主 `ValueTuple.Create()` 单元测试覆盖；语言侧用 `(1, 2)` 验证非空元组通过。
- **未知静态方法**：`ArgumentError.NoSuchGuard(...)` 与其它成员访问一致地报 `AttributeError`，不静默返回。
- **LSP 签名**：内置错误类型作为合成符号注册在 `BuiltInErrorSupport`（`CreateTypeSymbol`），静态成员带 `IsStatic` 与参数表；`Exception.Wrap(`、`ArgumentError.ThrowIfNull/ThrowIfEmpty/ThrowIfNegative/ThrowIfOutOfRange(` 均能解析出静态签名，构造器（`AggregateError(`、`HttpError(`）按命名参数顺序给出 `message/errors`、`message/statusCode/errorCode`。回归见 `ExceptionLanguageSupportTests` 的 `ArgumentErrorThrowIfNull_HasStaticSignature`、`AggregateErrorConstructor_HasNamedParameterSignature`、`HttpErrorConstructor_OrdersStatusCodeBeforeErrorCode`、`ExceptionWrap_ResolvesStaticSignature`（19/19 通过）。
- **错误码与位置**：四个方法失败统一 `ArgumentError`/`ARGUMENT_ERROR`，位置为调用点（语言用例断言 `Line>0 && Column>0`，单元测试断言传入位置原样保留）。

### 16.4 兼容差异与迁移、回退边界

| 变更 | 旧行为（S0 基线） | S8 行为与证据 | 迁移写法 | 回退边界 |
|---|---|---|---|---|
| `ArgumentError` 静态成员 | 无四个检查方法；访问报 AttributeError | `ThrowIfNull`/`ThrowIfEmpty`/`ThrowIfNegative`/`ThrowIfOutOfRange` 三模式可用，失败为 `ArgumentError`，类型不符为 `TypeError`。证据见 §16.2 第 1–5 项 | 直接以 `ArgumentError.ThrowIfXxx(value)` 调用，命名参数为 `value`/`min`/`max` | 从 `IsStaticOwner` 移除 `"ArgumentError"` 并删除 `TryInvokeArgumentGuard`/`ResolveArguments` 及测试；不影响既有抛出与捕获路径 |

### 16.5 S8 结论

S8 三项任务均已实施并有三模式证据：四个静态方法接通、边界值（null/空串/空白/空集合/端值/逆序/负零/NaN/无穷/非数值）与调用点定位、参数一次求值、诊断文本与错误码一致。LSP 无静态错误成员签名属既有状态并已记录。Runtime 310/310、Backends 2652 通过（2 项既有跳过）、0 失败；两个测试项目 Release 构建成功。未改动语法、AST、字节码与运行路径，未新增操作码。等待只读审核后再进入 S9。

## 17. S9 多任务失败实测记录（2026-12-16，手工聚合已交付；WhenAll 已按 design §7.2 切换）

**范围**：先交付手工 `AggregateError`（构造、`Errors`/`Count` 快照、`Flatten`、独立诊断输出）及其三模式验证，并完成父类解析的 `Subclassable` 收口，保证 `AggregateError` 可构造但不可被业务异常继承；用户随后决定“按 design §7.2 切换”后，再切换 `Task.WhenAll` 的终态收集契约。切换前旧行为证据见 §17.4，切换实现与验证见 §17.7。

### 17.1 实现与测试面

| 文件 | 内容 |
|---|---|
| `Old8Lang.Runtime/Error/Enhanced/LangErrorCore.cs` | `ErrorTypeDescriptor` 增加 `Subclassable`（默认 `true`），`AggregateError` 描述符改为 `Constructible=true, Subclassable:false`；新增 `LangErrorTypes.IsSubclassable(name)`，只对可构造且允许继承的内置错误返回真。 |
| `Old8Lang.Runtime/Error/Enhanced/LangErrorFactory.cs` | `AggregateError` 构造分支：非空可索引列表/数组、成员须为语言错误；空集合 `ValueError`，形状/成员/参数错误 `TypeError` 或 `ArgumentError`；`Errors` 返回直接子项独立快照，`Count` 为直接子项数；`Flatten()` 迭代深度优先展开，保留次序、重复引用与叶子身份，不沿 `Cause`、不改原集合，路径环报 `ValueError`；`Format`/`ToDict` 独立渲染成员。`RequireErrorList` 只接受 `ListLangValue`/`ArrayLangValue.RunResult`/宿主列表数组等可索引形态，不枚举任意或惰性序列。 |
| `Old8Lang.Interpreter/Visitors/InterpreterVisitor.Statements.cs:1512,1535`、`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs:1727,1738`、`Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.BusinessErrors.cs:78,91,106`、`Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs:717,871` | 父类/继承符号判定由 `IsConstructible` 改为 `IsSubclassable`，其余内置类型的可构造性不变；`AggregateError` 明确不可作业务异常父类。 |
| `tests/Old8Lang.Tests.Runtime/Diagnostics/AggregateErrorS9Tests.cs` | 8 项：构造复制次序与 `Count`；空/形状/非错误成员拒绝；不枚举非索引序列；`Errors` 快照独立与 `Count`；成员独立诊断文本与 `ToDict`；`Flatten` 次序/重复/叶子与原集合不变；环检测及移除后恢复；捕获层次只匹配 `Exception`。 |
| `tests/Old8Lang.Tests.Backends/Errors/AggregateErrorCrossModeTests.cs` | 4 项三模式：构造/查询/捕获/`Flatten`；非法输入映射 `ValueError`/`TypeError`/`ArgumentError`（含惰性 `Where`）；命名参数与 `Exception.Wrap` 载荷重抛；手工聚合保留子项传播记录。 |

### 17.2 命令与结果

| # | 命令 | 配置 | 结果 |
|---|---|---|---|
| 1 | `dotnet build Old8Lang.slnx -c Release` | Release | 构建成功，0 错误；1 条既有 xUnit2013 警告（LanguageServer 格式化测试），与本轮无关。 |
| 2 | `dotnet run --project apps/Old8Lang.App -c Release --no-build -- -f|-il|-vm /tmp/o8probe/sub.old8` | Release | 三模式一致：`[TYPE_ERROR] 类 'MyAgg' 的冒号继承列表中包含未知类型 'AggregateError'`，与 `AggregateError` 开启构造前的“不可作父类”结果一致。 |
| 3 | 同上，`/tmp/o8probe/ctor.old8` | Release | 三模式逐行一致：`2:b:AGGREGATE_ERROR`、`BizError:ok:RUNTIME_ERROR`、`caught-runtime:ok`，证明手工聚合可用且普通 `RuntimeError` 业务子类不受影响。 |
| 4 | `dotnet test tests/Old8Lang.Tests.Runtime/... --filter "FullyQualifiedName~AggregateErrorS9Tests"` | Release | 8/8 通过。 |
| 5 | `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~AggregateErrorCrossModeTests"` | Release | 4/4 通过（审核修复后含子项传播记录用例），解释/IL/VM 输出完全一致。 |
| 6 | `dotnet test tests/Old8Lang.Tests.Runtime/...`（全项目） | Release | 318/318 通过（S8 时 310，新增 8）。 |
| 7 | `dotnet test tests/Old8Lang.Tests.Backends/...`（全项目） | Release | 2655 通过、2 跳过（既有栈溢出用例）、0 失败（S8 时 2652，新增 3）。三条 `Task.WhenAll` 基线用例仍在其中通过，证明旧行为未被改动。 |
| 8 | `dotnet test tests/Old8Lang.Tests.Conformance/...`（全项目） | Release | 1079/1079 通过。 |
| 9 | `python3 tests/Tools/refresh_resource_index.py --check` | - | 1289 个文件校验通过；S9 未新增 `.old8` 资源。 |
| 10 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | Release | 七项目全绿、0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2655 通过 + 2 既有跳过、Libraries 170、LanguageServer 684、Integration 459；`knownFailures` 与 `infrastructureErrors` 均为空（run `20261216T122643Z-6f84b594`）。 |

### 17.3 观察、差异与风险

- **解释模式的数组形态**：`[...]` 字面量在解释侧是 `ArrayLangValue`，其 `Values` 保存未求值的 `LangExpression`，求值结果在 `RunResult`。首版只读 `Values` 会把元素误判为 `CallExpression` 并报 `TYPE_ERROR`；现按 `RunResult` 读取，与 IL/VM 的数组/列表形态一致。
- **只接受可索引集合**：`RequireErrorList` 不做通用枚举，惰性序列与任意 `IEnumerable` 一律 `TypeError`，并用计数序列断言 `MoveNextCalls == 0`；这避免构造聚合时触发不可预期的副作用。
- **子类化边界**：仅把 `Constructible` 打开会让 `AggregateError` 意外成为业务异常父类。`Subclassable` 把“可构造”和“可继承”拆开，8 处父类解析统一走 `IsSubclassable`；`Exception` 等原本不可构造的名称行为不变。
- **快照与身份**：`Errors` 每次读取返回新的浅快照，调用方清空不会影响原聚合；`Flatten` 返回新聚合，成员是原叶子/子聚合对象本身，原聚合结构保持不变。
- **环检测**：只检测“当前遍历路径”上的环，兄弟位置重复引用合法；环报 `ValueError`，迭代实现避免深链栈溢出。
- **诊断输出**：聚合的 `Format`/`ToDict` 渲染直接成员，不依赖宿主输出；成员自身的 `Format` 仍按 S7 预算独立工作。

### 17.4 `Task.WhenAll` 兼容闸门证据（切换前的旧行为）

**旧行为基线**（`tests/Old8Lang.Tests.Backends/Baseline/ExceptionBaselineCrossModeTests.Task.cs`，当前仍通过）：

| 场景 | 解释 | IL | VM |
|---|---|---|---|
| 单失败 `WhenAll` | 失败时异常逃逸到宿主（`TaskLangValue` 转换失败，未进入 `catch`） | 首错原样传播（`Exception`/`CustomError`） | 首错原样传播（`CustomError`） |
| 多失败（输入 1、2） | 未捕获，宿主异常文本含 `input-1` | 只保留 `input-1` | 只保留 `input-1` |
| 全取消 | 未捕获，宿主文本含 `A task was canceled.` | TCS 任务转换 `InvalidCastException` | `One or more errors occurred. (A task was canceled.)` |
| 取消 + 失败混合 | 未捕获 | `InvalidCastException` | 只保留失败载荷 `mixed-fail` |
| 语言 async 多失败 | `String` 首错 | `String` 首错 | `CustomError` 首错 |
| `Task.WaitAll` 多失败 | `TaskFaultError`：`…: interp-w1; interp-w2` | 同左 | 同左 |

**旧调用方盘点**：

| 调用方 | 用法 | 对失败路径的依赖 |
|---|---|---|
| `tests/TestFiles/Backends/Interpreter/async_advanced_features.old8:18` | `await Task.WhenAll([task1(), task2()])` | 仅成功路径 |
| `tests/TestFiles/Backends/Interpreter/async_best_practices.old8:28` | `await Task.WhenAll([task1, task2, task3])` | 仅成功路径 |
| `tests/TestFiles/Backends/Compiler/async_task_combine_test.old8:25` | `await Task.WhenAll(tasks)` | 仅成功路径 |
| `tests/Old8Lang.Tests.Conformance/Api/ApiTaskStaticClassConformanceTests.cs` `API-STC-TASK014-N1` | 一个成功 + 一个失败，`catch (e)` 只返回 `"caught"` | 只要求“抛出且可捕获”，不区分首错/聚合 |
| 保留单测 `TaskAPIRetainedTests`、`VMTaskStaticApiTests`、`TaskStaticMethodIlTests`、`ApiTaskStaticClassConformanceTests` 其余用例 | 成功结果、索引/迭代、一次求值、参数校验 | 不依赖失败路径 |
| 基线 `ExceptionBaselineCrossModeTests.Task.cs` | 单错/多错/取消/混合 | **直接钉住旧行为**，切换时需逐条更新并附迁移证据 |

**文档承诺**：`Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md`、`Docs/Old8Lang_Grammar.md` 只声明 `Task.WhenAll` 可用及成功结果形态，未承诺“只保留首错”或“取消消息文本”。单错场景下 §7.2 的新规则与旧行为一致；多错/取消混合场景会改变可见结果（单错原记录、多错 `AggregateError`、纯取消 `OperationCancelledError`），属于用户可见兼容变化。

**结论与后续**：旧脚本没有依赖多错首错的调用方，但基线用例与 VM 现有消息文本明确钉住旧行为，且方案要求“不能证明兼容则保留原行为、单独决定”。该轮**未改 `TaskLangValue.WhenAll`、IL `RuntimeWhenAll`、VM 静态分派**，`Task.WaitAll`、`WhenAny`、`Thread.Join`、普通 `await` 均未动。用户随后决定**“按 design §7.2 切换”**；切换实现、基线改写、迁移示例与三模式证据见 §17.7，上表保留切换前旧行为作为对照。

### 17.5 S9 当前结论

手工聚合部分已交付并有三模式证据：构造约束、成员次序与快照、`Count`、`Flatten`（次序/重复/叶子/环）、独立诊断输出、非索引序列不枚举、`AggregateError` 可构造不可继承均通过；S9 当时的默认七项目门禁全绿（Parser 1178、Conformance 1079、Runtime 318、Backends 2655 通过 + 2 项既有跳过、Libraries 170、LanguageServer 684、Integration 459，0 失败；LanguageServer 后续新增 16 项，最终计数见 §18）、Release 构建 0 错误、资源索引 1289 校验通过。用户决定按 design §7.2 切换后，`Task.WhenAll` 的终态收集、三入口接线与并发性能用例已补齐并复跑（§17.7）；`WhenAny`/`WaitAll`/`Join`/普通 `await` 复核已在 §17.6 完成，发现的既有缺口记入 `changes/Todo.md`；S10 交付检查已在 §18 完成并随切换复跑。

### 17.6 WhenAny / WaitAll / Thread.Join / 普通 await 复核（2026-12-16）

探针 `/tmp/o8_s9_review/review_ok.old8`（未入库）：

```old8
async func one() { return 1 }
async func slow() { Sleep(50); return 2 }
func work() -> int { return 7 }

PrintLine("await:" + await one())
Task.WaitAll([one(), slow()])
PrintLine("waitall-ok")
PrintLine("whenany-slow-first:" + await Task.WhenAny([slow(), one()]))
PrintLine("whenany-one-first:" + await Task.WhenAny([one(), slow()]))
t <- spawn(work)
t.Start()
PrintLine("join:" + t.Join())
```

命令：`dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -f|-il|-vm /tmp/o8_s9_review/review_ok.old8`（App 已用 `-t:Rebuild` 从当前源码重建，DLL 时间 21:04）。三模式输出逐行一致、退出码均 0：

```
await:1
waitall-ok
whenany-slow-first:2
whenany-one-first:1
join:7
```

结论：
- 普通 `await`、语句形式 `Task.WaitAll`、`Thread.Join` 返回值三模式一致，本方案未改变其行为。
- `Task.WhenAny` 返回列表**首个**任务的完成值（`[slow, one]` 得 2，`[one, slow]` 得 1），不是“最快完成者”；文档只声明方法存在，未承诺选择语义，按既有行为保留。
- 复核中发现两个与 `WhenAll` 切换无关的既有缺口：IL 下把 `Task.WaitAll` 结果赋给变量报 `[IL001]`（空列表也复现，`-f`/`-vm` 正常；`WaitAll` 生成、`void` 类型推断与赋值路径相对 HEAD 均无差异）；`WhenAny` 的上述首项语义。二者已按硬规则 6 登记 `changes/Todo.md`，本批不修。

### 17.7 `Task.WhenAll` 切换实测记录（2026-12-16）

**决定**：用户选择“按 design §7.2 切换”。契约如下：等待全部输入结束、按输入槽位收集，完成时间不影响次序；全成功返回原结果集合并保持输入顺序；有取消、无失败时组合保持取消并在 `await` 抛 `OperationCancelledError`；恰好一个失败时传播该失败的原记录与载荷（手工抛出的 `AggregateError` 不自动拆开）；两个及以上失败时抛一个 `AggregateError`，`Errors` 只含失败槽位，动态值按各自记录 `Wrap`；失败优先于取消；输入只枚举一次；重复任务按多个槽位计算；`Then`/`Catch`/`Finally`/`ContinueWith` 看到一致终态且只触发一次。

### 17.7.1 实现面

| 文件 | 内容 |
|---|---|
| `Old8Lang.Runtime/AST/Expression/Value/Async/TaskWhenAllCollector.cs`（新增） | 共享收集器：`MaterializeSlots` 只枚举一次输入；`Collect<T>` 先等待全部槽位，再按输入顺序读取结果；纯取消把组合置为取消；单失败 `NormalizeFailure`，多失败构造一个 `AggregateError`（消息 `Task.WhenAll 有 N 个任务失败`，成员为各失败槽位的独立诊断）；`ReadResult` 缓存反射读取 `Task<T>.Result`，非泛型任务取 `VoidLangValue`。`NormalizeFailure` 先解包，优先读取 `Exception.Data[TaskPayloadDataKey]` 中的原始语言载荷；否则先经 `ExceptionWrapper.ToLanguageError` 归一（如除零 → `ZeroDivisionError`），再决定是否落成通用 `CustomError`。 |
| `Old8Lang.Runtime/AST/Expression/Value/Async/TaskLangValue.cs` | `WhenAll` 改用收集器并返回 `ListLangValue`；新增 `IsWhenAllComposition` 标记；`Await`/`AwaitAsync` 对取消组合映射为 `CreateWhenAllCancelledError()`；新增 `AwaitWhenAllResult` 供 IL 同步等待。 |
| `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs` | 静态与动态调用的 `RuntimeWhenAll(object tasks)` 统一走 `MaterializeSlots` + `Collect<object[]>`。 |
| `Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs` | 同步 `await` 对 `Task<object[]>` 特判为 `AwaitWhenAllResult`，避免通用任务路径丢失收集语义。 |
| `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Expressions/AwaitExpressionCompilerExtensions.cs` | 异步状态机等待 `Task<object[]>` 时，把 `GetResult` 的 `TaskCanceledException` 映射为 `OperationCancelledError`；映射方法以 public 绑定发出，避免动态方法跨程序集访问失败。 |
| `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs` | `NormalizeAsyncTaskException` 改为实例方法并调用 `NoteRawTaskPayload`：沿 `InnerException` 把 `VmException.Value` 经 `ToStaticClassArgument` 还原为语言值，写入 `Exception.Data[TaskPayloadDataKey]`。 |
| `Old8Lang.VirtualMachine/VM/VirtualMachine.Exceptions.cs` | `HandleException` 对 `LangThrownException` 取 `GetNativePayload()` 再绑定（第二轮修正），使 VM 的 catch 变量与其他模式一致地看到原生语言值/业务异常实例而非载体对象。 |

跨程序集桥不新增 Runtime→VirtualMachine 引用：VM 只把原始载荷写进 `Exception.Data`，唯一消费者是 `WhenAll` 收集器；直接 `await` 的旧 VM 包装行为不变，由基线 `ErrorMembers_AcrossAwait_RawPayloadVmWrapsCustomError` 继续钉住。

### 17.7.2 基线改写与新增用例

`tests/Old8Lang.Tests.Backends/Baseline/ExceptionBaselineCrossModeTests.Task.cs` 已按新契约重写，基线类在默认档当前 43 项全部通过（另 1 项性能专用档；含 S0 其他基线组以及新增的未类型化 await 取消映射、普通数组任务取消不映射两项）：

- 单失败：直接 `await` 与 `WaitAll` 保持旧行为；`WhenAll` 三模式都可捕获，宿主单失败归一为 `CustomError`。
- 多失败：按输入次序（而非完成次序）生成 `AggregateError`；`Errors` 只含失败槽位；语言错误单失败保留原值（`String`），多失败成员为 `RuntimeError`；除零归一为 `ZeroDivisionError`。
- 取消：纯取消组合三模式状态为取消，`await` 抛 `OperationCancelledError`（`OPERATION_CANCELLED_ERROR`）；取消 + 失败混合时失败优先；`WaitAll` 行为不变。
- 手工 `AggregateError`：单失败不自动拆开；重复任务按多个槽位（`dup:2`）；完成次序不影响聚合次序。
- 回调：`Then`/`Catch`/`Finally`/`ContinueWith` 终态一致且只触发一次。
- 异步函数内部等待（新增 `ExceptionBaselineCrossModeTests.TaskAsync.cs`）：`async func` 内成功、多失败聚合、纯取消映射与原生/语言任务混排，三模式一致。

新增 `tests/Old8Lang.Tests.Backends/Baseline/ExceptionBaselineCrossModeTests.TaskPerformance.cs`（`[Trait("Category","Performance")]`）：256 个失败槽位聚合保序（首 `e0`、末 `e255`）与 256 个成功槽位结果保序，只随 `performance.runsettings` 运行。

### 17.7.3 命令与结果

| # | 命令 | 结果 |
|---|---|---|
| 1 | `dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -f|-il|-vm /tmp/o8_s9_review/baseline/*.old8`、`whenall_new.old8`、`whenall_callbacks.old8` | 三模式逐项符合契约：成功保序、宿主单错 `CustomError`、宿主多错 `AggregateError` + 成员、语言单错原值、多错 `RuntimeError` 成员、纯取消 `OperationCancelledError`、混合失败优先、完成次序无关、重复槽位计数、手工聚合不拆、回调一次、`Finally` 传播聚合。 |
| 2 | `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~ExceptionBaselineCrossModeTests"` | 切换时记录 38/38 通过（516 ms）；审核修复后默认档当前 43/43 通过（另 1 项性能专用档），含新增的未类型化 await 取消映射与普通数组任务取消不映射两项（§18.5） |
| 2.1 | `dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -f|-il|-vm /tmp/o8_s9_review/async_fn.old8` | 初版 IL 在 `async func` 内纯取消时报 `MethodAccessException`；修复访问级别后三模式一致：`multi:2`、`inner-cancel:OperationCancelledError:OPERATION_CANCELLED_ERROR`、`cancel:0`、`mixed:[10, 20]`、`mixed-count:2`。 |
| 3 | `dotnet test tests/Old8Lang.Tests.Backends/... --settings tests/RunSettings/performance.runsettings --filter "FullyQualifiedName~TaskWhenAll_LargeSlotCollection"` | 1/1 通过（186 ms），三模式 256 槽位。 |
| 4 | `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` | 0 失败：Parser 4、Conformance 9、Runtime 34、Backends 165（含新增 1）、Libraries 5、LanguageServer 4；Integration 为空档（最终 run `20261216T134231Z-9257125b`，此前 `20261216T132901Z-20de146e` 同结果）。 |
| 5 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（run `20261216T132602Z-31b10b6d`） | Parser 1178、Conformance 1079、Runtime 318、Backends 2659（2657 通过 + 2 既有跳过）、Libraries 170、LanguageServer 700 全部通过；Integration 458/459，唯一失败为与本方案无关的 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero`（GC/程序集回收时序验收，单跑通过，见 §17.7.4）。 |
| 6 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（最终复跑，run `20261216T133936Z-cf88d89c`） | 0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2660（2658 通过 + 2 既有跳过，含新增异步函数用例）、Libraries 170、LanguageServer 700、Integration 459；`failures`/`infrastructureErrors` 为空。此前一次复跑（`20261216T133452Z-cf401225`）仅 churn 验收抖动失败，单跑与 Integration 整跑均通过。 |
| 7 | 旧脚本 `exception_baseline.old8` 在 `-f`、`-il`、`-vm` | 退出码均 0，输出仍为 `exception baseline` / `cleanup:2` / `ok:5` / `cleanup:0` / `zd:ZERO_DIVISION_ERROR` / `raw-cleanup` / `payload`，与 §18.6 一致。 |
| 8 | `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py` | 1289 个文件校验通过；布局检查通过。 |

### 17.7.4 观察、差异与风险

- **可见兼容变化**：解释模式原先单失败会逃逸到宿主，现在可被 `catch`；IL 单失败由原异常形态归一为 `CustomError`；多失败由“只保留首错”改为 `AggregateError`；纯取消由宿主文本/`InvalidCastException` 改为 `OperationCancelledError`。这些正是 design §7.2 的目标变化，旧调用方盘点见 §17.4。
- **IL 异步状态机访问级别（自查发现并修复）**：首版在状态机 IL 中通过 `NonPublic` 绑定发出 `CreateWhenAllCancelledError` 调用，动态方法跨程序集执行时报 `MethodAccessException:RUNTIME_ERROR`；将映射方法改为 public、动态绑定改为 `Public` 后，`async func` 内纯取消恢复为 `OperationCancelledError`，并新增回归用例。脚本顶层 `await` 走同步特判路径，未暴露该问题。
- **既有状态表示差异**：取消组合的 `Task.Status` 在解释模式显示 `Canceled`，IL 为 CLR 数值 `6`，VM 为 `4`。该差异先于本切换存在，测试按模式断言，不属于新契约。
- **派生任务取消标记**：组合标记随 `Then`/`ContinueWith`/`Finally` 派生（`TaskWhenAllCollector.MarkDerivedWhenAllComposition` 与每槽位标记），对取消组合的派生任务 `await` 同样得到 `OperationCancelledError`，回调不执行、`Catch` 按取消消息回调；三模式断言见 `TaskWhenAll_CallbackChains_SuccessAndCanceledStates_PerMode`。
- **IL 验收单失败**：宿主 `Task.FromException` 单失败在 IL 归一为 `CustomError`，与解释/VM 一致；这是切换后 catch 绑定路径的必要调整，直接 `await` 与 `WaitAll` 不受影响。
- **无关门禁用例**：`CompileChurnAcceptanceTests` 在完整门禁中间歇失败（`Assert.Equal` 实际退出码 1），单独复跑与 Integration 项目整跑（459/459）均通过，完整门禁也出现过全绿；`CompileChurnRunner` 未被本方案修改，与本方案无调用关系。该测试的 GC 时序稳定性问题已登记 `changes/Todo.md`，本批不修、不跳过。
- **旧字节码**：`Task.WhenAll` 切换本身未新增操作码；S10 为异常捕获指令与源码位置变化把写出版本升到 2.0，1.2 由加载器只读兼容。序列化往返与 1.2 读回用例通过；旧 `.o8c` 文件字节未变化（§18.6 的 314 B / 929 B 与哈希仍适用）。

### 17.7.5 结论

`Task.WhenAll` 已按 design §7.2 完成三入口接线与回调终态统一，解释/IL/VM 在单错、多错、取消、混合、重复槽位、异步函数内部等待和 256 槽位规模下与契约一致；迁移示例与模式矩阵已写入正式文档，性能用例只在专用档运行。自查发现并修复了 IL 异步状态机跨程序集访问问题，并新增回归用例。最终默认门禁（含 43 项基线，另 1 项性能专用档）七项目全绿：Parser 1178、Conformance 1079、Runtime 318、Backends 2678 通过 + 2 既有跳过、Libraries 170、LanguageServer 703、Integration 459，0 失败；仅有一次门禁复跑受既有 churn 验收 GC 抖动影响，已登记 `changes/Todo.md`，本方案无新增失败。

## 18. S10 交付检查实测记录（2026-12-16）

**范围**：对 S1–S9 已交付子集做组合验收：四关顺序复核、LSP、清单/目录、正式文档、全量门禁、旧脚本与旧字节码、回退演练。`Task.WhenAll` 切换后已对门禁、性能档与旧脚本复跑，切换证据见 §17.7。

### 18.1 新增语法四关顺序复核

各增量均按 Parser → 解释（`-f`）→ IL（`-il`）→ VM（`-vm`）推进，前一关通过后才进入下一关；命令与逐项结果见对应小节。

| 增量 | 语法（Parser） | 解释 | IL | VM | 记录 |
|---|---|---|---|---|---|
| S3 裸重抛 / `from` / 原因链 | 19（`ThrowStatementS3Tests`） | 9 | 9 | 9 | §11.2 |
| S4 联合捕获 / `where` / 绑定恢复 | 13（`TryStatementS4Tests`） | 9 跨模式 + 35 基线 | 同左 | 同左 | §12.2；共享 `FILE-CATCH-001` |
| S5 `try ... else` | 7（`TryStatementS5Tests`） | 14 跨模式 + 13 解释器专项 | 同跨模式 | 同跨模式 | §13.2 |
| S6 有值 `throw` 表达式 | 14（`ThrowExpressionS6Tests`） | 7 跨模式 | 7 | 7 | §14.2；共享 `FILE-THROWEXPR-001` |
| S7 帧 / 备注 / `Format` / `ToDict` | 无新增语法 | 4 跨模式 | 4 | 4 | §15.2；Runtime 9 |
| S8 参数检查静态方法 | 无新增语法 | 5 跨模式 | 5 | 5 | §16.2；Runtime 6 |
| S9 手工 `AggregateError` | 无新增语法 | 3 跨模式 | 3 | 3 | §17.2；Runtime 8 |
| S9 `Task.WhenAll` 切换 | 无新增语法 | 43 基线 + 3 跨模式 | 43 | 43 | §17.7；另 1 项性能专用档 |

共享入口在 `-s/-f/-il/-vm` 下均先语法后执行，三模式 stdout 与 manifest 期望逐字节一致（`FILE-RETHROW-001`、`FILE-CATCH-001`、`FILE-ERROR-002`、`FILE-THROWEXPR-001`）。

### 18.2 语言服务专项

`ExceptionLanguageSupportTests` 19 项全部通过（`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --filter "FullyQualifiedName~ExceptionLanguageSupportTests"`：Failed 0 / Passed 19 / Total 19），覆盖：业务异常字段 + 继承错误成员；命名 catch 变量成员；未命名 catch 保持动态载荷；联合捕获只显示公共成员；`AggregateError` / `HttpError` 成员；`Exception.Wrap` 静态补全与签名；`ArgumentError` 四个静态检查及静态签名；构造签名参数顺序（`statusCode` 在 `errorCode` 前）；已知/未知成员诊断及 1-based 行、0-based 列；catch 类型跳转到类声明；`where` 与 `else` 内补全；不完整 catch / `throw ... from` 后仍能继续分析；`else` 未确定赋值诊断；catch 变量遮挡外层局部变量警告。完整 LanguageServer 项目在最终门禁中 703/703 通过。

### 18.3 清单、共享文件与目录

- `tests/Catalog/syntax-catalog.json` 的 `SYN-ERR-001`：补充 `throwExpression` 规则，名称登记裸重抛、`from`、联合捕获、`where`、`else`；删除 S0 记录的过期已知缺陷“IL try/catch 直接 return 报 CLR invalid program”（§8.4/§8.7 已证明修复）。
- 重新生成 `tests/Catalog/scenario-catalog.json`：861 个入口、664 个可执行用例、适用场景 3051、覆盖 2759、排除 465、未覆盖 0、附加场景 267，映射率 0.9043，与更新前一致。差异为 inventory 运行号/catalog 版本、用例模式补 `VmRoundTrip`，以及 7 个 GUI 模块入口按 `api-catalog.json` 现有 `modeExpectation` 把 IL/VM 从“不支持”更正为“支持”（旧场景清单未同步 GUI 多后端变更）。
- 未向 `api-catalog.json` 添加条目：该清单采集自 `GlobalFunctionInitializer`、`InstanceMethodInitializer`、模块与静态类注册面；本次异常构造、错误成员、`Exception.Wrap`、`AggregateError` 与 `ArgumentError` 检查为语言级分派，不在其采集源。权威 API 登记为 `Docs/API_REFERENCE.md`，行为证据见 §9、§15–§17。
- `tests/TestFiles/Conformance/manifest.json`：20 个入口，ID 与文件均唯一、无缺失；新增四项 `FILE-RETHROW-001`、`FILE-CATCH-001`、`FILE-ERROR-002`、`FILE-THROWEXPR-001` 各登记一次。
- `python3 tests/Tools/check_layout.py` 退出码 0；`python3 tests/Tools/refresh_resource_index.py --check` 校验通过 1289 个文件。

### 18.4 正式文档

仅记录已交付范围：`Docs/Old8Lang.ebnf`、`Docs/Old8Lang_Grammar.md` §5.11（重抛、`from`、联合头、`where`、`else`、有值 `throw`）、`Docs/MODE_SUPPORT.md` §10 与 §8 异步矩阵（`Task.WhenAll` 聚合行）、`Docs/API_REFERENCE.md`（错误对象、构造、`Exception.Wrap`、`AggregateError`、参数检查、业务异常、§3.9.2 `Task.WhenAll` 结束结果与迁移示例）、`Docs/CHANGELOG.md` 2026-12-16 节。`git diff --check -- Docs/...` 返回 0；`Task.WhenAny`、`WaitAll` 的语义未写入新契约。

### 18.5 门禁与专用档

| 检查 | 命令/运行 | 结果 |
|---|---|---|
| 默认七项目（S10 初次门禁） | `run_tests.py --profile default --gate pr --run-id 20261216T125000Z-s10final` | Parser 1178、Conformance 1079、Runtime 318、Backends 2657（2655 通过 + 2 既有跳过）、Libraries 170、LanguageServer 700、Integration 459；失败 0，`knownFailures`/`infrastructureErrors` 为空 |
| 清单更新后复跑 | `run_tests.py --profile default --gate pr --run-id 20261216T125500Z-s10gate2` | Parser 1178、Conformance 1079、Runtime 318、Backends 2657（2655 通过 + 2 既有跳过）、Libraries 170、LanguageServer 700、Integration 459；失败 0，`knownFailures`/`infrastructureErrors` 为空 |
| 性能/并发严格档 | `run_tests.py --profile performance --gate strict --run-id 20261216T125000Z-s10perf`；清单更新后复跑 `--run-id 20261216T125800Z-s10perf2` | 两次均为 Parser 4、Conformance 9、Runtime 34、Backends 164、Libraries 5、LanguageServer 4；失败 0。Integration 在该档无性能用例，`emptyProjects` 记为 Integration |
| 切换后性能严格档 | `run_tests.py --profile performance --gate strict --run-id 20261216T134231Z-9257125b` | 0 失败：Parser 4、Conformance 9、Runtime 34、Backends 165（含新增 256 槽位用例）、Libraries 5、LanguageServer 4；Integration 为空档（修复异步访问级别后复跑） |
| 切换后默认门禁复跑 | `run_tests.py --profile default --gate pr --run-id 20261216T133936Z-cf88d89c` | 0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2660（2658 通过 + 2 既有跳过）、Libraries 170、LanguageServer 700、Integration 459；`failures`/`infrastructureErrors` 为空 |
| 审核修复后最终默认门禁 | `run_tests.py --profile default --gate pr --run-id 20261216T150118Z-8c449100` | 0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2680（2678 通过 + 2 既有跳过，含 S5/S7/Task 新增回归）、Libraries 170、LanguageServer 703、Integration 459；`failures`/`knownFailures`/`infrastructureErrors` 均为空 |
| 审核修复后最终性能严格档 | `run_tests.py --profile performance --gate strict --run-id 20261216T150413Z-389a0d7a` | 0 失败：Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4；Integration 无性能用例（`emptyProjects`） |
| 场景清单 | `dotnet test ... --filter "FullyQualifiedName~ScenarioInventoryTests"`（生成 inventory 前/后各一次） | 1/1 通过 |
| 架构边界 | 集成门禁内 `Old8Lang.Tests.Architecture` | 74/74 通过 |
| 字节码读写 | `VMBytecodeSerializationTests`（最终复跑） | 46/46 通过（含 1.2 读回、2.0 新写新读、版本拒绝与截断/越界） |
| 工作树静态检查 | `git diff --check`；`git diff --binary \| git apply --check --reverse` | 均为退出码 0；见 §18.6 |

### 18.6 旧脚本、旧字节码与回退演练

- 旧脚本 `tests/TestFiles/Backends/VirtualMachine/bytecode/exception_baseline.old8` 在 `-f`、`-il`、`-vm` 下退出码均 0，输出均为 `exception baseline`、`cleanup:2`、`ok:5`、`cleanup:0`、`zd:ZERO_DIVISION_ERROR`、`raw-cleanup`、`payload`。
- 冻结字节码内容未变：`migration_baseline.o8c` 314 B / `a4acdace…`，`exception_baseline.o8c` 929 B / `f7825723…`，仍可被新加载器读取执行。写出版本在 S10 字节码切换中升级为 2.0（`BytecodeFile` 主 2 次 0），1.2 作为只读兼容布局保留；旧 1.2 夹具读回执行、新写新读、版本拒绝与截断/越界共 46 项通过。
- 源码回退演练（首轮定稿当时）：`git diff --binary | git apply --check --reverse` 退出码 0（当时 256 个已跟踪文件、+8796/−1795，含本记录自身与资源索引刷新，均可干净反向应用）；33 个未跟踪文件均为本方案新增的 AST、实现、测试与夹具，按 §11–§17 的阶段边界成组删除。该统计为首轮当时快照；后续盲审轮次继续修改，当前统计与检查见 §21，未实际反向应用，工作树保持不变。
- 范围说明：上述 256 个文件中含 `changes/2026-12-16-第二至第四阶段语言演进/` 与 `changes/2026-12-16-管道退役与第一阶段开发体验/` 共 10 个文档（+228/−147），系同工作树内其他任务/会话产生，本任务未修改；逐文件核对 diff 内容均为管道退役与后续阶段方案文本，不含异常增强关键字或本方案文件路径，其 task 清单均标注功能实现尚未开始。当前代码与测试改动均属本方案。回退演练按整个工作树执行，不会单独撤走这 10 个文档；未执行 reset、checkout、stash 或删除。
- 回退边界：S9 手工 `AggregateError` 构造与 S10 的 `Task.WhenAll` 切换可分开回退；S4 的过滤行为与联合语法可分开回退；S6 每个表达式位置可独立回退；字节码写出版本已升至 2.0，回退到旧格式需同时撤回版本常量或把 2.0 视为只读拒绝。

### 18.7 未交付与遗留

- `Task.WhenAll` 已按 design §7.2 切换（§17.7）；`Task.WhenAny`、`WaitAll`、`Thread.Join`、普通 `await` 未动。
- 派生任务（对取消组合再接 `Then`/`ContinueWith`/`Finally`）继承组合取消标记，`await` 时与组合本身一致映射为 `OperationCancelledError`；回调不执行、`Catch` 仍按“已取消”消息回调（`then-cancel`/`cont-cancel`/`finally-cancel` 三模式断言见 §17.7）。
- 既有跨模式差异（IL 嵌套块闭包快照、IL/VM 生成器手动逐步调用、模块同名类身份等）仍登记在 `changes/Todo.md`，本批未扩大修复。
- 本批完成后停止在 `master` 工作树，等待只读审核；未提交、推送、发布或创建分支/工作树。

## 19. agy 首轮审核修复记录（2026-12-16）

> 本节保留首轮当时记录；本轮新增回归、当前计数与最终门禁以 §20 为准。

### 19.1 逐项核实、修复与证据

| # | 审核发现 | 核实结论 | 修复/补证 | 回归证据 |
|---|---|---|---|---|
| 1 | `IlValueBridge.ToTaskLangValue` 取消/结果映射 | 当前树已按 `Task<LangValueType>`/`Task<object[]>`/`Task<object>`/普通 `Task` 四路包装，并在 Continuation 上调用 `MarkDerivedWhenAllComposition` | 保留实现；补“普通数组任务取消不被误映射为语言取消”的宿主单元断言 | `PlainArrayTaskCancellation_IsNotMappedToLanguageCancellation`、`TaskWhenAll_CallbackChains_SuccessAndCanceledStates_PerMode`，2/2 与基线一并通过 |
| 2 | VM 字节码仍写 1.2 | `BytecodeFile` 当前 `MajorVersion=2, MinorVersion=0`，`LegacyMajor/Minor=1/2` 只读 | 以现有 `ExceptionChain_NewThrowSyntax_RoundTripsThroughVersion20Bytecode` 锁定写出头 `38 44 4C 4F 02 00 00 00`、1.2 读回与 2.0 往返 | `VMBytecodeSerializationTests` 46/46 |
| 3 | 业务异常 `ClassMetadata` 不序列化 | `HasExplicitInit`、声明/初始化位置、成员位置均随字节码往返 | 以 `BusinessExceptionMetadata_RoundTripsAndKeepsExplicitInitBehavior` 锁定字段与执行结果 | 同上 46/46 |
| 4 | `WhenAll` 等价语义/取消 | IL 动态 await 原先直接抛宿主 `TaskCanceledException`；组合标记只在原任务 | `AwaitTaskLangValue`/`AwaitGeneralTask` 捕获取消并按组合标记映射为 `OperationCancelledError`；派生 `Then`/`ContinueWith`/`Finally` 继承组合标记 | 新增 `TaskWhenAll_UntypedAwaitKeepsCancellationMapping_AllModes`（三模式 `dyn:OperationCancelledError:...`）与普通数组任务不映射用例，2/2 通过 |
| 5 | S2 同名模块业务异常误捕获、别名可见性 | 首轮记录与实测相反；2026-12-17 逐模式复测确认模块别名导入同名业务类三模式正确区分，仅解释器选择性导入存在重复定义与原类名泄漏 | 未在代码层改模块可见名规则；纠正 `MODE_SUPPORT`、`CHANGELOG`、`test.md §10.3` 与 `changes/Todo.md`，准确披露解释器限制 | 首轮当时 20/20；本轮新增回归后见 §20，CLI 探针 `/tmp/o8_modprobe/{alias,selective,origleak,plain_orig}.old8` 逐模式复核 |
| 6 | 文档 `from` 顺序、catch/where、finally、match 示例错误 | 已按实测修正 | EBNF `tryStatement/catchBlock/catchHeader`；`MODE_SUPPORT` “左侧先于右侧求值”“`where` 仅用于 catch 过滤”；`Old8Lang_Grammar.md` `match` 分支改为 `throw HttpError(...)` | `grep` 核对产生式与示例；默认门禁包含语法/Conformance |
| 7 | `TryElseDefiniteAssignmentValidator` 嵌套误报与跳过作用域漏报 | 嵌套 try 的分析未累积外层已确定赋值；LINQ 表达式被当作不透明节点跳过 | `ValidateTry` 累积 `analysisKnown`；新增 `LinqExpression` 子句扫描（`From/Let/Where/OrderBy/Join/Select/GroupBy/QueryContinuation`）与 `CollectDeclarationNames` | `TryElseS5` 27/27（跨模式 14 + 解释器 13）；LSP `ElseUndefinedLocal_ReportsDefiniteAssignmentDiagnostic` |
| 8 | 聚合错误丢失子项传播记录 | 首轮仅确认手工聚合子项记录；第二轮核实同一主体多槽位与 `ToDict` 丢记录问题并修复 | 保留首轮实现；第二轮改用与 `Errors` 平行的 `MemberRecords` 列表，见 §20 | 首轮当时 4/4；本轮新增用例后见 §20 |
| 9 | VM `Frames`、LSP I05、报告矛盾与覆盖缺口 | VM 跨函数传播 0 帧、同函数直接抛出 1 帧；LSP 缺静态签名/else 未赋值/遮挡用例；报告残留旧计数与 1.2 版本表述 | 文档与测试注释明确帧边界；新增 3 项 LSP 用例并接静态签名与诊断；报告统一为当前计数、2.0 版本与派生任务新语义 | `DiagnosticsS7CrossModeTests` 4/4；`ExceptionLanguageSupportTests` 19/19 |
| 10 | 无关变更（其他 change 文档、资源索引、历史日志） | 两个其他 change 的 10 个文档 diff 全为管道退役/后续阶段文本，非本方案写入；IDE 资源条目与 manifest 哈希差异在 S0 前已存在 | 未执行 reset/checkout/stash/删除；资源索引全量刷新补齐条目，`MODE_SUPPORT` 更新日志手工恢复 | `refresh_resource_index.py --check` 1289 通过；`check_layout.py` 通过；逐文件 diff 核对见 §18.6 |

### 19.2 复审前最终验证

| 命令 | 结果 |
|---|---|
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（run `20261216T150118Z-8c449100`） | 0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2680（2678 通过 + 2 既有跳过）、Libraries 170、LanguageServer 703、Integration 459；`failures`/`knownFailures`/`infrastructureErrors` 为空 |
| `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict`（run `20261216T150413Z-389a0d7a`） | 0 失败：Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4；Integration 为空档 |
| `dotnet test ... --filter "FullyQualifiedName~VMBytecodeSerializationTests"` | 46/46 通过 |
| `dotnet test ... --filter "FullyQualifiedName~TryElseS5"` | 27/27 通过 |
| `dotnet test ... --filter "FullyQualifiedName~DiagnosticsS7CrossModeTests"` | 4/4 通过 |
| `dotnet test ... --filter "FullyQualifiedName~ExceptionLanguageSupportTests"` | 19/19 通过 |
| `dotnet test ... --filter "FullyQualifiedName~ErrorFoundationCrossModeTests"` | 20/20 通过 |
| `dotnet test ... --filter "FullyQualifiedName~AggregateErrorCrossModeTests"` | 4/4 通过 |
| `dotnet build Old8Lang.slnx -c Release --no-restore` | 构建成功，0 警告，0 错误 |
| `git diff --check`；`git diff --binary \| git apply --check --reverse` | 首轮当时：退出码均为 0（256 个已跟踪文件、+8796/−1795；33 个未跟踪新增文件）；后续轮次当前统计见 §21 |

### 19.3 未解决项

- 解释器选择性别名导入同名业务类重复定义、未导入原类名泄漏（以及普通类别名可见性）：代码未改，限制已修正写入 `MODE_SUPPORT`/`CHANGELOG`，待模块可见名规则统一（`changes/Todo.md`）。
- `Task.WaitAll` 结果赋值报 IL001、`Task.WhenAny` 返回首项而非最快完成项：既有缺口，未在本方案修改（`changes/Todo.md`）。
- `CompileChurnAcceptanceTests` 在完整门禁中的 GC 时序抖动：与异常增强无调用关系，未跳过、未删断言（`changes/Todo.md`）。
- IL 嵌套块闭包快照、VM 优化器跨 finally 跳转折叠、IL/VM 生成器手动逐步调用：既有跨模式差异，本批未扩大修复（`changes/Todo.md`）。
- 本轮未提交、推送、发布，未创建分支/工作树；停在 `master` 工作树等待 agy 复审。


## 20. agy 第二轮审核修复记录（2026-12-17）

### 20.1 逐项核实、修复与证据

| # | 复审事项 | 核实与修复 | 回归/文档证据 |
|---|---|---|---|
| 1 | 同名模块异常测试与 `MODE_SUPPORT`/`CHANGELOG`/`test.md` 限制方向相反 | 逐模式 CLI 复测模块别名导入（`import "./mod_a.old8" as a`）两个同名 `SameError : RuntimeError`：三模式均输出 `ea:A:CODE_A`、`eb:B:CODE_B`、`hitA:A`、`missA`、`hitB:B`、`missB`，不存在首轮所记的 IL 按裸类名合并。限制实际发生在解释器选择性导入：`import { SameError as EA/EB }` 时解释器第二模块报 `DUPLICATE_NAME_ERROR`（IL/VM 正常）；选择性导入 `BaseBiz as B` 后 `catch (BaseBiz original)` 解释器命中（`business-original:WRONG`），IL/VM 兜底（`business-original:FALLBACK`）。据此纠正 `Docs/MODE_SUPPORT.md` 业务异常行、`Docs/CHANGELOG.md` 限制条、`test.md §10.3/§19.1/§19.3` 与 `changes/Todo.md`；未改模块解析代码，未修差异明确披露。 | `/tmp/o8_modprobe/{alias,selective,origleak,plain_orig}.old8` 三模式输出见 §20.3；`ErrorFoundationCrossModeTests` 含新增跨模式业务实例等调用链回归。 |
| 2 | IL `TaskCatchMethod` 成功路径可能泄漏包装值；解释器 `TaskThenMethod` 普通任务取消可能变 Faulted | IL `TaskCatchMethod` 成功分支改为 `return IlValueBridge.Unwrap(t.Result)!`，成功值不再泄漏 `LangValueType` 包装；解释器/IL/VM 的 `Then`/`ContinueWith`/`Finally` 在回调/清理前识别 `t.IsCanceled` 并返回 `CanceledTask`，仅组合取消走 `ThrowIfWhenAllCanceled` 映射语言错误，普通取消保持 `Canceled` 且不调用回调；派生任务统一 `.Unwrap()` 并继承 `WhenAll` 组合标记。 | 新增 `TaskCatch_SuccessAndFault_UnwrapNativeResult_AllModes`：成功 `catch-ok:Int:7:8:0`（回调未调用），失败 `catch-fault:Int:9:10:boom`；`TaskThen_NormalCanceledTask_StaysCanceledWithoutCallback_PerMode`：等待仍 `TaskFaultError` 文本一致，`then-status:Canceled:0`（-f）/`6:0`（-il）/`4:0`（-vm）。 |
| 3 | VM `HandleException` 对非 null `LangThrownException` 的语言值可能未解包 | `HandleException` 绑定载荷改为 `LangThrownException.GetNativePayload()`，异步业务异常 catch 变量得到原生业务实例，不再得到 `LangThrownException` 载体；`e == orig` 与 `orig == e` 左右对称相等。 | 新增 `AsyncBusinessException_CatchBindsNativeInstanceAndBothEqualities_AllModes`：三模式输出 `caught:Biz:async-biz:BIZ_ASYNC:T-ASYNC:biz-kind` 与 `eq:true:true`。同步修正 §17.7 中“取 `Value` 再绑定”的过期实现描述。 |
| 4 | `AggregateError.ToDict` 子项记录丢失、同一主体多槽位记录互相覆盖 | 核实原 `CWT` 以主体为键，同一异常对象在两个槽位重复抛出会覆盖先记录；改为 `LangErrorBody.MemberRecords` 与 `Errors` 下标平行，`AddError(capture.Body, capture.Record)`、`GetMemberCapture(s)` 按槽位读取，`ToDict`/`Flatten` 保留每个槽位各自的抛出位置记录；删除旧 `AggregateMemberRecords`/`AttachBodyRecord`/`GetBodyRecord` 死代码（全仓 grep 无残留引用）。 | 新增 `SameThrowableInTwoSlots_ToDictAndFlattenKeepEachRecord_AllModes`：三模式 `dict:3:5:8:5`、`props:3:5:8:5`、`flat:3:8`、`flatdict:3:8`；`AggregateOnlyMembers_AreGatedOnOtherErrors_AllModes` 核实 `Errors`/`Count`/`Flatten` 仅在 `AggregateError` 暴露，普通 `ValueError` 三模式均 `AttributeError:ATTRIBUTE_ERROR`。 |
| 5 | `TryElse` 确定赋值校验器：内层 else definite、`SwitchStatement`、catch filter 绑定、`async for` 变量 | `TryElseDefiniteAssignmentValidator` 已覆盖 switch 分支交集/default、catch 绑定名与 filter 读取、async-for 循环变量及 LINQ 子句；本轮补齐运行时作用域捕获：`VariateManager.CaptureCurrentScopeForTryElse` 选择最近未封口条目，`TryStatementRuntimeExtensions` 在外层 else 子句清理子作用域前捕获内层 else 赋值，修复 `-f` 嵌套 else 读取外层变量报未定义。 | 新增 `TryElseS5CrossModeTests` 六项：`NestedInnerElseAssignmentVisibleInOuterElse_AllModes`（`inner:5`/`inner2:7`）、`SwitchWithDefaultAssignmentVisibleInElse_AllModes`（`switch:2`）、`SwitchWithoutDefaultAndAsyncForLoopVariableAreRejectedBeforeRun`（三编译入口 `未确定赋值`）、`AsyncForLoopVariableReadInBodyAndElseRuns_AllModes`（`async-else:3`）、`CatchFilterUsesBoundNameAndVisibleElseVariables_AllModes`（`outer-try`/`filter:q:1`）、`UndefinedReadInCatchFilterRejectedBeforeRun`（语义错误）。LSP 新增 3 项：switch 无 default、async-for 循环变量、嵌套 else/filter 不误报；`ExceptionLanguageSupportTests` 22/22 通过。 |
| 6 | `Errors` 门控、不可达旧代码、`WhenAll` 空输入、X03/X04 与 S4/S5/S6 字节码往返及文档统计 | `Errors`/`Count`/`Flatten` 仅对 `IsAggregate` 暴露（见 #4）；旧聚合记录死代码已删；`Task.WhenAll([])` 三模式分别返回正常完成空结果：-f `Completed`/`List:0`，-il `5`/`Array:0`，-vm `2`/`List:0`；X03/X04 全抛分支/异步 `throw` 惰性回归补齐；s4/s5/s6 新语法经 2.0 字节码往返并执行一致；报告统计按本轮最终实测更新。 | `TaskWhenAll_EmptyInput_CompletesWithEmptyResult_PerMode`；`AllThrowBranches_TypedReturnAndSecondArgument_KeepOuterCallIntact_AllModes`（`mark:L`/`caught:n`/`nested:b1`/`combine:1:2`/`after:3`）；`AsyncThrowFrom_RightAndCauseEvaluatedOnlyWhenLeftSucceeds_AllModes`（`left`/`left:left-fail:true`/`right-construction`/`cause`/`needed:right:cause`）；`VMBytecodeSerializationTests` 新增 `S4CatchFilterAndBusinessErrors_RoundTripThroughVersion20Bytecode`、`S5TryElsePaths_RoundTripThroughVersion20Bytecode`、`S6ThrowExpressionForms_RoundTripThroughVersion20Bytecode`，均断言写出头主版本 2 且重载执行输出一致。 |

### 20.2 本轮新增/修改回归清单

- `tests/Old8Lang.Tests.Backends/Baseline/ExceptionBaselineCrossModeTests.Task.cs`：`TaskCatch_SuccessAndFault_UnwrapNativeResult_AllModes`、`TaskThen_NormalCanceledTask_StaysCanceledWithoutCallback_PerMode`、`TaskWhenAll_EmptyInput_CompletesWithEmptyResult_PerMode`。
- `tests/Old8Lang.Tests.Backends/Errors/AggregateErrorCrossModeTests.cs`：`SameThrowableInTwoSlots_ToDictAndFlattenKeepEachRecord_AllModes`、`AggregateOnlyMembers_AreGatedOnOtherErrors_AllModes`。
- `tests/Old8Lang.Tests.Backends/Errors/ErrorFoundationCrossModeTests.Business.cs`：`AsyncBusinessException_CatchBindsNativeInstanceAndBothEqualities_AllModes`。
- `tests/Old8Lang.Tests.Backends/Errors/TryElseS5CrossModeTests.cs`：六项（嵌套 else、switch default、switch 无 default/async-for 拒绝、async-for 可运行、catch filter、未定义 filter 拒绝）。
- `tests/Old8Lang.Tests.Backends/Errors/ThrowExpressionS6CrossModeTests.cs`：`AllThrowBranches_TypedReturnAndSecondArgument_KeepOuterCallIntact_AllModes`、`AsyncThrowFrom_RightAndCauseEvaluatedOnlyWhenLeftSucceeds_AllModes`。
- `tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/VMBytecodeSerializationTests.cs`：S4/S5/S6 三项 2.0 往返执行用例。
- `tests/Old8Lang.Tests.LanguageServer/Services/ExceptionLanguageSupportTests.cs`：`ElseSwitchWithoutDefault_ReportsDefiniteAssignmentDiagnostic`、`ElseAsyncForLoopVariable_ReportsDefiniteAssignmentDiagnostic`、`ElseNestedInnerElseAndCatchFilter_NoDefiniteAssignmentDiagnostic`。

### 20.3 逐模式模块实测命令与输出

使用 Release 构建 `dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -f|-il|-vm` 分别在 `/tmp/o8_modprobe` 运行：

| 探针 | -f | -il | -vm |
|---|---|---|---|
| `alias.old8`（模块别名导入两模块同名业务类） | `ea:A:CODE_A`/`eb:B:CODE_B`/`hitA:A`/`missA`/`hitB:B`/`missB` | 同左 | 同左 |
| `selective.old8`（选择性别名导入两模块同名业务类） | 第二模块加载报 `DUPLICATE_NAME_ERROR 类 'SameError' 已被定义` | `ea:A`/`eb:B`/`hit-EA`/`hit-EB` | 同 IL |
| `origleak.old8`（选择性导入 `BaseBiz as B` 后按原类名 catch） | `business-original:WRONG`、`business-alias:HIT` | `business-original:FALLBACK`、`business-alias:HIT` | 同 IL |
| `plain_orig.old8`（普通类别名导入后按原类名 catch） | `plain-original:HIT`、`plain-alias:FALLBACK` | `plain-original:FALLBACK`、`plain-alias:FALLBACK` | `plain-original:HIT`、`plain-alias:FALLBACK` |

结论：业务异常模块别名路径三模式一致；解释器选择性导入重复定义与原类名泄漏属既有解释器模块隔离缺口，已登记 `changes/Todo.md`，未在本方案扩大修改。另发现解释器 `async for key, value in [[1, "a"], [2, "b"]]` 报 `名称 'value' 未定义`（IL/VM 正常），独立探针确认与 try/else 无关，已按硬规则 6 记入 `changes/Todo.md`。

### 20.4 最终验证

| 检查 | 命令/运行 | 结果 |
|---|---|---|
| 默认七项目门禁 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（run `20261216T160803Z-68021e19`） | 0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2697（2695 通过 + 2 既有跳过）、Libraries 170、LanguageServer 706、Integration 459；`failures`/`knownFailures`/`infrastructureErrors` 为空 |
| 性能严格档 | `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict`（run `20261216T161045Z-f4baeec5`） | 0 失败：Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4；Integration 无性能用例为空档 |
| 重点回归过滤 | `dotnet test tests/Old8Lang.Tests.Backends/... --no-build --filter "FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~TryElseS5CrossModeTests|FullyQualifiedName~ThrowExpressionS6CrossModeTests|FullyQualifiedName~AggregateErrorCrossModeTests|FullyQualifiedName~VMBytecodeSerializationTests|FullyQualifiedName~ExceptionBaselineCrossModeTests"` | 151/151 通过 |
| LSP 回归 | `dotnet test tests/Old8Lang.Tests.LanguageServer/... --no-build --filter "FullyQualifiedName~ExceptionLanguageSupportTests"` | 22/22 通过 |
| 构建 | `dotnet build Old8Lang.slnx -c Release --no-restore`（门禁前内置构建） | 0 警告、0 错误 |
| 工作树静态检查 | `git diff --check`；`git diff --binary | git apply --check --reverse` | 第二轮当时：退出码均为 0（256 个已跟踪文件、+9021/−1798；33 个未跟踪新增文件）；第三轮当前统计见 §21 |
| 保护用户其他 change | `git diff --stat -- changes/2026-12-16-第二至第四阶段语言演进 changes/2026-12-16-管道退役与第一阶段开发体验` | 10 个既有脏文档保持原样，未编辑/回退/删除，未纳入本方案改动说明 |

### 20.5 未解决项与停止状态

- 解释器选择性别名导入同名业务类重复定义、未导入原类名泄漏及普通类别名可见性差异：未改旧解析路径，已准确披露并登记 `changes/Todo.md`。
- 解释器 `async for` 多变量遍历嵌套列表解构差异（`value` 未定义）：与本方案无关，已登记 `changes/Todo.md`。
- §19.3 所列既有缺口（`Task.WaitAll` 赋值 IL001、`Task.WhenAny` 实现、churn 验收 GC 抖动、IL 嵌套闭包快照、VM finally 折叠）仍保持登记，未扩大修复。
- 本轮未提交、推送、发布，未创建分支/工作树，未执行 reset/checkout/stash；工作树保持 `master`，等待 agy 再次只读复审。


## 21. agy 第三轮低危项处理记录（2026-12-17）

> 本节记录第三轮针对四项低危项的核实、修复与最终验证；前两轮统计保留各自当时快照，当前工作树统计以本节为准。

### 21.1 逐项核实与修复

| # | 审核事项 | 核实与修复 | 回归/文档证据 |
|---|---|---|---|
| 1 | `BytecodeFile.ValidateFunction` 未拦截小于 `-1` 的畸形异常表偏移 | 核实 `CatchStart`/`FinallyStart` 非 `-1` 分支只有上界与相对比较，`-2..-1` 等组合可绕过；在 `BytecodeFile.ValidateFunction` 为 catch/finally 非 `-1` 分支增加 `>= 0` 约束，保留 `-1` 表示缺省。 | `VMBytecodeSerializationTests` 新增 `BytecodeReader_RejectsExceptionTableOffsetsBelowMinusOne` 四项 `[InlineData]`：catch/finally 起点 `-2` 配终点 `-1` 或 `-2` 均抛 `InvalidDataException` 且消息含“无效的异常表条目”；原有越界与合法 `-1` 往返用例继续通过，`VMBytecodeSerializationTests` 53/53。 |
| 2 | 不可达 `CompileTaskWhenAll` 死代码是否可安全删除 | 核实真正 IL 入口 `DotOperatorILHelper.GenerateInstanceMethodCall` 在通用静态类分派前已按 `left is LangId { IdName: "Task" }` 转到 `GenerateTaskStaticMethodCall`，其中 `WhenAll` 调用 `GenerateTaskWhenAll` → `RuntimeWhenAll`；`StaticClassCompiler.CompileTaskWhenAll` 仅被 `StaticClassCompiler.TryCompileTaskMethod` 的 `"WhenAll"` 分支引用，该分支在 Task 已提前分派后不可达。删除该死方法与 switch 分支，保留 `DotOperatorILHelper` 的真实路径。 | 全仓 `rg` 核对 `CompileTaskWhenAll` 无其他引用；默认门禁与性能严格档中 `Task.WhenAll`/回调/空输入回归全部通过，无编译错误。 |
| 3 | `CHANGELOG` 缺 `Column` 与 VM `Frames` 边界；`test.md` 历史统计过期 | `Docs/CHANGELOG.md` 错误对象成员补 `Column`，并注明 `Frames` 在解释/IL 返回调用帧、VM 仅同函数直接抛出返回 1 帧、跨函数传播为空列表；`Docs/API_REFERENCE.md` 同步补充同一 `Frames` 边界。`test.md §18.6/§19.2/§20.4` 明确标注为首轮/第二轮当时快照并指向本节当前统计。 | `rg "Column|Frames" Docs/CHANGELOG.md Docs/API_REFERENCE.md` 核对；本节 §21.2 记录最终统计与静态检查。 |
| 4 | 缺右侧原始载荷比较与 `WhenAll` 空数组覆盖 | 新增 `RawPayloadEquality_LeftAndRightOrder_AllModes`：`null`、空字符串、整数、布尔与对象载荷同时断言 `e == 值` 与 `值 == e`，三模式均 `true:true`。核实 `[]` 在 `PrimaryParser.ParseArrayOrRange` 解析为 `ArrayLiteralExpression`（空数组），`{}` 为空列表；扩展 `TaskWhenAll_EmptyInput_CompletesWithEmptyResult_PerMode` 同时覆盖 `emptyArray <- []` 的 `Task.WhenAll(emptyArray)` 与 `Task.WhenAll({})`。 | 三模式探针 `/tmp/o8_whenall_empty.old8`：`arr:Array:0`、`list:List:0`；空数组 WhenAll -f `Completed`/`List:0`、-il `5`/`Array:0`、-vm `2`/`List:0`；空列表结果类型同左，均正常完成且 0 项。新用例随默认门禁通过。 |

### 21.2 最终验证

| 检查 | 命令/运行 | 结果 |
|---|---|---|
| 默认七项目门禁 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（run `20261216T165132Z-d035646d`） | 0 失败：Parser 1178、Conformance 1079、Runtime 318、Backends 2702（2700 通过 + 2 既有跳过）、Libraries 170、LanguageServer 706、Integration 459；`failures`/`knownFailures`/`infrastructureErrors` 为空 |
| 性能严格档 | `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict`（run `20261216T165414Z-04841e43`） | 0 失败：Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4；Integration 无性能用例为空档 |
| 本轮定向回归 | `dotnet test ... --filter "FullyQualifiedName~VMBytecodeSerializationTests|FullyQualifiedName~RawPayloadEquality_LeftAndRightOrder|FullyQualifiedName~TaskWhenAll_EmptyInput"` | 55/55 通过（含 4 项畸形偏移理论用例与新增载荷顺序用例） |
| 重点 Backends 过滤 | `dotnet test tests/Old8Lang.Tests.Backends/... --no-build --filter "FullyQualifiedName~ErrorFoundationCrossModeTests|FullyQualifiedName~TryElseS5CrossModeTests|FullyQualifiedName~ThrowExpressionS6CrossModeTests|FullyQualifiedName~AggregateErrorCrossModeTests|FullyQualifiedName~VMBytecodeSerializationTests|FullyQualifiedName~ExceptionBaselineCrossModeTests"` | 156/156 通过 |
| LSP 回归 | `dotnet test tests/Old8Lang.Tests.LanguageServer/... --no-build --filter "FullyQualifiedName~ExceptionLanguageSupportTests"` | 22/22 通过 |
| 资源与布局 | `python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py` | 资源索引 1289 个文件校验通过；布局检查通过 |
| 构建 | 默认/性能门禁内置 Release 构建 | 0 警告、0 错误 |
| 工作树静态检查 | `git diff --check`；`git diff --binary | git apply --check --reverse` | 退出码均为 0（256 个已跟踪文件、+9089/−1816；33 个未跟踪新增文件） |
| 保护用户其他 change | `git diff --numstat -- changes/2026-12-16-第二至第四阶段语言演进 changes/2026-12-16-管道退役与第一阶段开发体验` | 10 个既有脏文档保持原样（+228/−147），未编辑/回退/删除，未纳入本方案改动说明 |

### 21.3 停止状态

- 本轮未提交、推送、发布，未创建分支/工作树，未执行 reset/checkout/stash；工作树保持 `master`，等待 agy 再次只读复审。
- 前两轮已披露的既有差异与限制（解释器选择性导入同名业务类、解释器 async-for 多变量解构、`Task.WaitAll`/`Task.WhenAny` 既有缺口、IL 闭包快照、VM finally 折叠等）保持原状并继续登记在 `changes/Todo.md`，本轮未扩大范围。
