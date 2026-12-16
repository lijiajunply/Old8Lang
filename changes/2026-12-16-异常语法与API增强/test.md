# 异常增强测试计划与实测记录

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

**2026-12-16 · 方案阶段。** 下文是未来实施的验收契约。未创建测试项目或语料，未执行 dotnet 构建、语言程序或 xUnit。表中所有目标输出均为预期，功能状态统一为“未执行”。方案文档自检单独记录在 §7。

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
| S0 | B | 未执行 | 未执行 | 未执行 | 未执行 | 待记录基线 |
| S1–S2 | C、W | 未执行 | 未执行 | 未执行 | 未执行 | 待记录构造与继承 |
| S3 | P、R、H | 未执行 | 未执行 | 未执行 | 未执行 | 按裸重抛、原因分轮 |
| S4 | P、U | 未执行 | 未执行 | 未执行 | 未执行 | 联合与过滤分轮 |
| S5 | P、E | 未执行 | 未执行 | 未执行 | 未执行 | 含清理与早退 |
| S6 | P、X | 未执行 | 未执行 | 未执行 | 未执行 | 按表达式位置分轮 |
| S7–S8 | D、G | 未执行 | 未执行 | 未执行 | 未执行 | 含输出边界 |
| S9 | A | 未执行 | 未执行 | 未执行 | 未执行 | 手工与组合任务分轮 |
| S10 | I | 未执行 | 未执行 | 未执行 | 未执行 | 待清单和完整门禁 |

## 7. 方案文档自检

2026-12-16 在仓库根用 Python 标准库读取本目录五份 Markdown，检查文件集合、相对链接目标与导航锚点、表格列数、代码围栏、JSON 示例、执行命令引用的项目和工具路径。按编号核对 13 项需求与任务、验收分组，检查 72 个场景编号唯一。静态检查通过。上述自检不覆盖尚未创建的示例语料、外部网站可用性或任何语言运行结果。
