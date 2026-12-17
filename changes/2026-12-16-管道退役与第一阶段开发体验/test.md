# 方案一验证计划与报告

[需求](spec.md) · [设计](design.md) · [实施顺序](plan.md) · [任务](task.md)

## 1. 当前记录

2026-12-16 仅完成只读排查与文档编写。`git grep -l -F '|>' -- '*.old8' ':!archive/**'` 命中 13 份，进一步排除 tests 后 0 份。已检查两组全局函数、集合别名、语法特性 SYN-OP-009、调用降级及快照入口。以下均为预期，尚未执行产品构建或功能测试。

## 2. 每批执行流程

依据 [开发流程 §1](../../Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程) 和 [测试指南 §4](../../Docs/TESTING_GUIDE.md#4-新语法的测试顺序)。增加或移除节点时先维护 Syntax 手写接口，在 Old8Lang.CodeGen 下先 `dotnet run -- --preview` 再 `dotnet run`，审阅变更，不手改生成文件。

以下命令从仓库根运行，case_name 替换为本批已创建的文件名，首个失败即停止。负例单独核对非零退出、错误码和行号，不能把预期失败当成通过下一层的正例。

```sh
case_name=sequence_chain.old8
dotnet build Old8Lang.slnx &&
dotnet run --project apps/Old8Lang.App -- -s "tests/TestFiles/Parser/Syntax/$case_name" &&
dotnet run --project apps/Old8Lang.App -- -f "tests/TestFiles/Backends/Interpreter/$case_name" &&
dotnet run --project apps/Old8Lang.App -- -il "tests/TestFiles/Backends/Compiler/$case_name" &&
dotnet run --project apps/Old8Lang.App -- -vm "tests/TestFiles/Backends/VirtualMachine/$case_name"
```

语料以 `//` 注释、`PrintLine` 输出，失败文件末行 `error`。共享文件契约加入 `tests/TestFiles/Conformance/manifest.json`，依赖显式登记；按用途复核 `tests/TestFiles/resource-index.json`。Parser 断言 AST 类型和位置，Conformance 断言返回、输出、轨迹及 `ExpectError(stage, errorCode, line)`，Backends 只查专属机制。

## 3. 场景矩阵

每条记录模式、输入和失败位置。链式 API 使用现有全局调用作对照。管道退役验收同步清理结果，不保留旧语义对照或自动迁移测试。

| ID | 输入与观测 | 通过条件 |
|---|---|---|
| M1.1 | 对数组、列表、范围、惰性推导式、同步生成器逐项跑 9 操作，含命名参数和 Any 两种形式 | 合法组合结果一致，明确不适用项及原因；普通列表原方法的返回类型、回调时机不变 |
| M1.2 | 对 [-1,2,3,4] 正数过滤、平方、Take(2) | 建链调用 0 次，过滤 3 次，投影 2 次，结果 4、9。Take(0) 不取第一项 |
| M1.3 | SelectMany 内外层有 finally，Any 首项命中；重复遍历来源 | 内外各清理一次，第二次消费单次来源报 INVALID_OPERATION_ERROR，可重复来源重新计算 |
| M1.4 | 负数、非整数 count、非 bool 谓词、空 Fold、乱序命名、重复 source | 错误码、抛出时机、首个出错参数与基线对照；实例传 source 必须被拒绝 |
| M2.1 | factor 在建链后由 2 改 10，混合同步和异步 | 结果 10、20。显式 await 可挂起恢复，无重复提交 |
| M2.2 | 以可控完成源逆序放行，分别设置 ordered，取 capacity 小于、等于、大于 concurrency | 交付顺序正确。峰值活动数与未交付数不越各自上限，无漏项重复项 |
| M2.3 | 建链前取消、阻塞时取消、回调与清理同时失败、消费者提前终止 | 不遗留活动生产者，主异常可识别，仅清理失败会传播，外部资源可继续使用 |
| M2.4 | callback 返回非任务，capacity=0，ordered 为非 bool，空来源 ForEachAsync | 返回契约明确，错误归属正确，空来源无回调 |
| M3.1 | 13 份文件语料、C# 内联管道用例 | 专用用例删除，混合用例无管道写法；遮蔽、晚绑定、异步等独立断言仍通过 |
| M3.2 | 差分快照、manifest、资源索引、SYN-OP-009 与场景目录 | 无管道正向支持条目、失效快照或悬空引用，不误删执行流水线等无关测试 |
| M4 | 词法、Parser、AST、Visitor、后端、工具及文档残留扫描 | 无管道专用实现。可用最小非法语法回归确认旧写法被拒绝，无需专用诊断或兼容层；联合类型、逻辑或、字符串和 DSL 不受影响 |
| D1 | `a[i()] ??< f()`、只读或缺键、await RHS | 仅 null 触发 f 与 setter，i 和 getter 一次，0/false/空串无默认写入，异常无二次写入 |
| D2 | `a?[i()]`、负索引、越界、缺键、三元数组分支 | 空接收者时 i 不执行，非空时 i 一次。缺键与越界沿用原错误，旧三元值不变 |
| D3 | 重载 +<、其余四种运算、列表别名、除零、只读与挂起恢复 | 目标只读取一次，运算成功才写回，原列表别名保持原内容，异常无二次写入 |
| D4 | `func Square(x:int):int -> x * x`、相同注解的块体、方法、扩展、异步块函数、接口、extern、void、递归、缺体、重复注解、旧具名写法与带类型 Lambda | 返回注解位置一致，表达式体隐式返回且与块体等价；旧写法保持兼容，错误位置准确，无需新增箭头符号 |
| D5 | 成功 and 后访问、匹配失败、重复名、or 与 else、列表空源 | 不泄漏绑定，编辑器只在安全路径补全 |
| D6、D11 | F2、P1、D6、X、正负列宽、转义、三元、CRLF、DSL、缺闭合 | 逐字符对照，非法格式和缩进行号准确。切换文化设置不改变指定格式 |
| D7 | 重命名、类型成员、同名局部、调用式、未知名字 | nameof 只输出末段，行为计数为零，纯文本不改 |
| D8、D9 | 零、溢出、NaN、空白、多语言文本、表情、空分隔符 | 非法值与合法零分离，比较和截断遵循设计 |
| D10 | 缺失、已有 null、重复添加、删除、工厂失败与同键重入 | 成功标记与最终字典内容均正确，保留旧 TryGet 双参 |
| 端到端 | WebAPI 端口输入缺失、空串、0、1、65535、65536、abc | 依次为默认、默认、错误、1、65535、错误、错误。无需启动网络服务 |

## 4. 清单和合入门禁

维护 `tests/Catalog/syntax-catalog.json`、`api-catalog.json` 的签名锚点、模式与场景，删除支持条目时查清关联场景。检查旧历史映射引用和实际文件路径。更新 Conformance 后运行：

```sh
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter FullyQualifiedName~ScenarioInventoryTests
python3 tests/Tools/update_scenario_catalog.py
python3 tests/Tools/check_layout.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

性能和并发用例用 `[Trait("Category", "Performance")]`，仅性能档运行。默认档保留确定性的行为测试，避免用 Sleep 排序。关键粗阈值另按测试指南标 PerformanceSmoke。新增失败、零发现、跳过、悬空目录条目均不能放行。无关失败记录到 changes/Todo.md。检查清单刷新产生的差异只能包含本任务对应场景。

## 5. 实施记录模板

| 批次与提交 | 模式与命令 | 场景和预期 | 实际输出、阶段、错误码、行列 | 通过/失败/已知 | 证据与下一步 |
|---|---|---|---|---|---|
| A0–A9 | 待实施逐批填写 | 见上表 | 未运行 | 未判定 | 报告和证据留在本目录 |

## 6. 2026-12-16 方案修订记录

按用户说明，将管道明确为可直接删除的预览语法。已同步 spec、design、plan、task、test，取消过渡发布、弃用提示、自动迁移及兼容窗口要求；明确语法实现与测试语法同批清理，链式 API 独立推进。

本次仅修改方案文件，未删除产品实现或测试文件，未运行构建与功能测试。验证为五份文件的差异检查、旧约束残留检查及本地链接检查。

## 7. 赋值写法与函数形式定案

已将五份方案中的空合并和复合赋值统一为 `??< +< -< *< /< %<`。按用户最终决定，具名表达式函数统一为 `func Square(x:int):int -> x * x`：参数列表后标注返回类型，复用现有箭头引出表达式并隐式返回，不新增表达式体箭头符号。已同步 design §3.2、spec 示例、plan、task 和本验收矩阵，移除待讨论内容。

本轮仅修改方案，未改解析器或测试代码，未运行构建与功能测试。验证包含差异格式、旧候选写法残留与本地链接检查。
