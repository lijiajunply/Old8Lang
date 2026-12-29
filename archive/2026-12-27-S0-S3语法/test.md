# 设计前探针与验收矩阵

> 2026-12-28 主线已有[默认档验证记录](test.md#主线默认档复核)，正式验收进度见[执行清单](task.md)。此前的未实测说明仅适用于当时的工作树。

[需求](spec.md) · [语义](design.md)

## 2026-12-24 · 基线 f812cf122

使用 `dotnet build apps/Old8Lang.App/Old8Lang.App.csproj -c Debug -v q -m:2 --nologo` 构建，0 警告、0 错误。下表是当前版本行为，候选语法仍待实现。

| 探针 | 语法 -s | 解释 -f | IL -il | VM -vm |
|---|---|---|---|---|
| `square:(int) -> int <- (x) -> x * x` 后打印 `square(4)` | 通过 | 16 | 16 | 16 |
| 上例改为 `(x:int)` | 通过 | 16 | 16 | 16 |
| 异步 read 返回 `Result<int, string>.Ok(2)`，等待后打印 GetOrNull | 通过 | 2 | 2 | 2 |
| `PrintLine(echo(name:))` | O8-SYN-001，3:21，遇到右括号 | 未进 | 未进 | 未进 |
| 异步函数内 `x <- (await read())?` | O8-SYN-001，3:24，异步函数禁止传播 | 未进 | 未进 | 未进 |

已用 `tests/artifacts/scratch/` 临时目录执行并清理，IL 缓存同目录隔离。命令为 `dotnet apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll <模式> <文件>`。成功用例各阶段退出 0，两条预期语法失败退出 1，按流程未继续执行。未从成功样例推断完整的类型约束。

两个失败探针的完整源码如下，末行按仓库失败语料约定添加。正式转为正例时移除末行。

```old8
func echo(name:string):string -> name
name <- "Ada"
PrintLine(echo(name:))
error
```

```old8
async func read():Result<int, string> { return Result<int, string>.Ok(2) }
async func next():Result<int, string> {
    x <- (await read())?
    return Result<int, string>.Ok(x + 1)
}
PrintLine((await next()).GetOrNull())
error
```

## 后续验证（未实施）

| 组 | 正例 | 边界与负例 |
|---|---|---|
| S0 | 文件与局部作用域、显式和省略形参注解、直接函数值调用 | 目标缺失、参数数量冲突、错误类型、返回不符、候选不唯一。分别记录静态结果和运行行为 |
| S1 | 两个简写、显式与简写混用、默认参数、位置和展开在前、普通方法、已支持命名参数的构造调用 | 局部遮蔽、未定义值、重复绑定、弃元、位置参数在后、跨行值、注释、三元、元组、字典。对照显式写法的错误码和位置 |
| S1 编辑器 | 单独修改局部变量或形参，核对展开后的文本及运行结果 | 只读、过期快照、歧义时零写入 |
| S2 | Ok、Ok(null)、不同成功类型且 E 相同、Err 传播、同步值在异步函数内传播 | 错误类型、同名 union、未等待任务、取消、任务抛错、无返回注解、前后 yield、未加括号的直接 await |
| S2 清理 | 事件列表断言调用一次、成功写一次、失败不写、finally 与释放次数和顺序 | 主体与释放同时失败、Err 与释放失败、async scope 兄弟故障。与显式 return 对照，避免 Sleep |

新增单模块用例用 C# 原始字符串。Parser 断言 AST 与位置，Conformance 断言输出、副作用、失败阶段、错误编号和行号。多文件案例按 manifest 登记。更新 syntax-catalog，按合入时契约规则检查缺口。最后运行 `python3 tools/dev_check.py` 和 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。

## 设计工作树自检 · 2026-12-24

`python3 tools/dev_check.py` 通过。布局检查通过，解决方案构建 0 警告、0 错误，Architecture 测试 77 通过、0 失败、0 跳过。仅验证设计基线，未执行尚未实现的功能验收。

## 2026-12-27 当前 WT 源码状态（未执行 .NET）

**状态 READY_S0_S3_SOURCE_FOR_REVIEW**（源码与静态审查完成，尚未实测）。HEAD `d501caa062144c2a054e7ab400597c89634aa3c4`。本文前面的 2026-12-24 结果仅为原计划历史记录，不是当前 WT 结果。

本轮按用户 21:52:18 授权在既有 40 文件基础上补齐 B1 最小精确 IL 函数作用域修正与静态审查发现的 `RenameHandler` 编译缺漏，仅执行授权只读检索与静态源码审查；未运行 dotnet restore/build/test，未运行 dev_check，未运行性能测试，未等共享测试锁，未创建 agent，未访问网络或服务，未 stage/commit/push/merge。新 C# 是否编译零警告、新契约是否真实通过均待 Dot 统一验收。

### 后续执行命令（全部未运行，须由 Dot 协调）

按 Parser→解释→IL→VM→字节码往返推进；Conformance 新例保留 Staged，前一级不过不得把后一级当通过。S0 旧支持正例不得伪造旧 RED。下面的 scope 是受控并发测试，遵守 Performance 分类，普通七项目档不代替该定向验证。

- `parser`：`dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --configuration Release --filter 'FullyQualifiedName~TargetLambdaBoundaryParserTests|FullyQualifiedName~NamedArgumentShorthandParserTests|FullyQualifiedName~AsyncResultPropagationParserTests|FullyQualifiedName~NamedArgumentsParserTests|FullyQualifiedName~LambdaTypeInferenceTests' --logger 'trx;LogFileName=s0-s3-parser.trx'`
- `runtime`：`dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --configuration Release --filter 'FullyQualifiedName~TargetLambdaBoundaryTests|FullyQualifiedName~ResultPropagationDiagnosticPositionTests|FullyQualifiedName~SemanticMatrixTests.R3_C1' --logger 'trx;LogFileName=s0-s3-runtime.trx'`
- `lsp`：`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --configuration Release --filter 'FullyQualifiedName~TargetLambdaBoundaryLanguageServerTests|FullyQualifiedName~NamedArgumentShorthandLanguageServerTests|FullyQualifiedName~RenameHandlerTests|FullyQualifiedName~ChangeSignatureTests|FullyQualifiedName~CodeActionSafetyTests' --logger 'trx;LogFileName=s0-s3-lsp.trx'`
- `s0`：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --filter 'FullyQualifiedName~TargetLambdaBoundaryContractTests|FullyQualifiedName~AdjudicatedTypeTests|FullyQualifiedName~FunctionContractTests' --logger 'trx;LogFileName=s0-s3-s0.trx'`
- `s1`：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --filter 'FullyQualifiedName~NamedArgumentShorthandContractTests' --logger 'trx;LogFileName=s0-s3-s1.trx'`
- `s2`：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --filter 'FullyQualifiedName~AsyncResultPropagationContractTests|FullyQualifiedName~AsyncResultPropagationCleanupContractTests' --logger 'trx;LogFileName=s0-s3-s2.trx'`
- `scope`：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --settings tests/RunSettings/performance.runsettings --filter 'FullyQualifiedName~AsyncResultPropagationScopeContractTests' --logger 'trx;LogFileName=s0-s3-scope.trx'`

统一普通验收（本轮禁止执行）：`python3 tools/dev_check.py`，随后 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。严格档历史债按用户说明未绿，本轮未复验，不冒充本次新红。

### RED 设计（预期，不是实测）

- 旧基线仅移入无产品依赖的新 Conformance 测试文件时，S1 MIXED/ONCE/SPREAD-DEFAULT/METHOD-CONSTRUCTOR 正例预期在 Parse 因冒号后漏值报 SYNTAX_ERROR；S2 OK-ERR 等正例预期在 Parse 因异步传播帧禁止报 SYNTAX_ERROR。旧负例继续失败属于正常边界，不算新增 RED。Parser 的 IsShorthand 断言依赖新工具标记，禁止把旧基线缺少该 C# 成员造成的编译错误冒充语法 RED。外置 red-contracts.patch 仅含新 Conformance 文件，供协调者在其获准快照移入。
- 当前候选的 `SYN-ERR-007-S2-CAPTURED-TARGET-BLOCKER` 正确预期为 TYPE_ERROR，第 4 行；解释执行期、IL/VM/往返编译期。已按最小精确范围修正 IL 捕获目标判定（`_currentFunctionScopeBaseDepth` + `FindLocalInCurrentFunction` + 嵌套 `AsyncFuncInit` 预登记），未增 Known/Awaiting、未改合法预期或禁掉嵌套函数；尚未运行，待 Dot 实测确认 GREEN。
- S0 的局部目标签名正例是已有能力，预期无特性旧 RED。函数类型变量普通错参/数量的静态检查缺口仅记录真实签名证据；未把接受错参定义为语言合法，未修核心类型规则，未改 CMD-001/002/037。待办已记 changes/Todo.md。

### GREEN 判据

- S0：局部显式/省略均输出 16；语法保留源码是否注解；无目标参数保持 unknown、不由一次调用反推；数量、赋值冲突、声明返回冲突有独立静态证据；非唯一候选不选首项；LSP 实际 Stage3 消费方证据与未定义诊断分离。错误实参/返回动态阶段以已有 CMD 契约为准，不擅裁。
- S1：简写与显式普通 LangId 等价，读取一次、不触默认值，位置/展开/重复/尾逗号/弃元规则不变；删除后的未定义值不使用默认值，完全未声明值在 LSP 不绑定到被调用方默认形参；字典/三元/跨行值保持原形。标签和值有两个声明身份；一端改名展开另一端，只有同一合法绑定双改保简写；跨文件语义/调用方改名、格式/补全、版本化展开与歧义/过期/只读零编辑均需实际通过；既有跨文件参数改名只读边界不扩大。
- S2：Ok/Ok(null)、不同成功类型同 E、Err、Task/错误 E/用户同名 union/Task 返回声明的错误码/阶段/行号正确；结果只求值一次、成功写一次、Err 保持旧局部值并成功携带 Err 返回；故障/取消不转 Err。finally/defer/await using 次数与顺序、主体+释放失败和取消+释放失败的顺序均与显式 return 对照；scope 必须取消等待兄弟并保留其故障。B1 捕获目标必须被拒绝。前后 yield、嵌套帧、Lambda/cleanup/复杂或弃元目标、无声明返回及其他问号语法边界保持。
- S3：真实验收后方可更新正式支持结论、移除 Staged。当前仅候选；不降低阈值、不改 24 缺口或 API/Known/Awaiting/scenario/legacy/env 账本，不伪造覆盖。

### 残余风险（零静态阻断，待实测）

B1 已在当前源码完成最小精确 IL 函数作用域修正；R1 静态复核的 5 项阻断（S0 `xUnit2029`、S1 `xUnit2031`、待解析暂存快照的 `RenameHandler`/`CodeActionHandler` 预刷新 fail-closed 保护、`WorkspaceIndexFileFactory` 简写引用收集、`Docs/Old8Lang_Grammar.md` 陈旧 `PARTIAL_BLOCKED` 同步）及 `FunctionParser` XML 注释归位均已收口，未改动 S2 产品/测试、VM/G4/A2/DSL/扩展库与六份保护账本。所有新源码与测试仍未编译、未执行，尤其是 IL 嵌套 `async func` 捕获拒绝、LSP 跨文件双绑定/预刷新保护/工作区引用收集与异步释放错误顺序，均须由 Dot 统一构建与分级实测验证后方可去 `Staged` 并更新正式支持结论。


## 2026-12-28 combined RED 七项源码修复（单一作者，未执行测试）

基线为精确 combined RED tree `567acb0f37f33876fac30489fd5fb3b2edb14213`，开始时 `git write-tree` 与它完全相同，63 路径已暂存。本次沿用本 change 的 spec/design/plan；另逐项读取用户指定的 `approved-plan/design.md`、`plan.md`、`spec.md` 和同级 `scope-plan.md`。没有新增语言政策。七项非 VM 失败在本次单一作者任务中一起修复，交中央独审和测试。

本节仅报告源码证据。没有运行 build、test、restore、dev_check、网络、性能或模型子代理；没有取得或干扰 Mac 测试锁；没有 commit、merge、push、删除、配置/SDK/版本修改。最终暂存 tree 通过本轮 `t3_submit_output.tree` 报告，避免把自身 tree 写回树内造成自引用。

### 原始 RED 证据与身份

实际读取交接 JSON 的全部 15 个 message/stack，并读取原始 TRX 的 ErrorInfo 比对；15 条 message 和 stack 均与交接逐字相同。原始 TRX 来自：
`/Users/luckyfish/.t3/worktrees/Old8Lang/prep-syntax-dsl-ext-unified-20261228-0120/tests/artifacts/syntax-dsl-ext-unified-20261228-0120-compile-r3/<project>/results.trx`。
原始严格构建 rc=0 仅属于 RED 树；本修复树未构建。七份 TRX 均以文件内容 SHA-256 核对，结果与交接完全相同：

| 项目 | 原始 failed | 原始 TRX SHA-256 |
|---|---:|---|
| Backends | 0 | `2de94de1a6120bff409ce6c8151ec45e7b0ac5d7294a8612f827a89f2fd9d312` |
| Conformance | 10 | `0d1e2e781a8d9932376ed212e9b66dc519a28744fa355678ace20c334068a757` |
| Integration | 0 | `f370cdea40f580b6e881a2b3e9d9911e10809e9b9700cc7579b913651f6d01f5` |
| LanguageServer | 1 | `3d8c1c5bd82fb3959f2d2108e7b3fa5ae692462e17b17aac0a54bcebeefd0e22` |
| Libraries | 0 | `7173d40cc78678a4f3ce547fb6bbfd73ad968be003286fe8c1241435e872c9d3` |
| Parser | 4 | `da018949c858bbf6e098685d9138f9417130f617259f0fb3230ca8c2c38e9064` |
| Runtime | 0 | `a803de9ffbb9e4dfdd4403e9154c4823cd165196a5f1e7c38cee6ef94289bad0` |

真实 raw identity（同一 Theory 的 testId 可重复，executionId 与 caseId 才区分行）：

| 项目 / case | executionId | testId |
|---|---|---|
| Conformance: `SYN-ERR-007-S2-BODY-FAULT` | `f70c37ce-5ead-4135-906b-9d2c075e8ba8` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| Conformance: `SYN-ERR-007-S2-CANCELLED` | `fbb18f72-2f5e-480c-8de8-2375c57dc7fa` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| Conformance: `SYN-ERR-007-S2-ERR-RELEASE-FAILURE` | `8717d1f4-7afa-4c4f-8bc5-642ed3ac580a` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| Conformance: `SYN-FN-001-S1-DEFAULT-NOT-FALLBACK` | `18538f5c-2e34-4ea7-b384-ff628b3e920d` | `1ee36ba8-6a08-bf25-6334-89db963bf814` |
| Conformance: `SYN-ERR-007-S2-CANCELLED-RELEASE-FAILURE` | `7d070be9-d594-4105-8487-9bbd626f9c8e` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| Conformance: `SYN-ERR-007-S2-USING-ERR` | `14e929fc-ec0a-4ed3-bff0-101541ab2b07` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| Conformance: `SYN-FN-001-S1-DUPLICATE` | `31d0924a-ce2f-452f-9f74-8fc20d0502b7` | `1ee36ba8-6a08-bf25-6334-89db963bf814` |
| Conformance: `SYN-ERR-007-S2-CLEANUP-OLD-VALUE` | `0924a3bd-ad51-4efc-be13-fd79ae1be31e` | `e229d110-5921-62c8-4dc5-a46ca643f3d3` |
| Conformance: `SYN-ERR-007-S2-USING-OK` | `e4ade52c-4b7b-4a91-9f52-faa00ab4a7c4` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| Conformance: `SYN-ERR-007-S2-BODY-RELEASE-FAILURE` | `be136132-b043-4832-afaa-802c023edbe3` | `5057d3e5-ae5f-df61-d015-498894bdc743` |
| LanguageServer: `Old8Lang.Tests.LanguageServer.Handlers.Editing.NamedArgumentShorthandLanguageServerTests.ExpansionAction_PreservesBothBindingsWithVersionedEdit` | `be45bf86-9d33-4a59-ac3b-cffc90c7bf0e` | `961d0e76-aa60-39f3-6a82-fd57fe3f576c` |
| Parser: `Old8Lang.Tests.Parser.Declarations.DecoratorParserTests.ParseProgram_DecoratorInvalidArgumentSyntax_ThrowsError` | `399483a2-d1a3-418b-bd10-4e62d9ac7580` | `594613ab-878d-5e02-75f2-e88d2ccba796` |
| Parser: `Old8Lang.Tests.Parser.Differential.ParserDifferentialTests.Records_MatchBaselineGoldens` | `bd3df72b-0fbb-490d-bbce-86d492500468` | `f385ffe4-b768-1010-c70b-8b56fd1624d0` |
| Parser: `Old8Lang.Tests.Parser.Declarations.NamedArgumentsParserTests.ParseProgram_NamedArguments_InvalidSyntax_ThrowsError` | `8b29d21d-587b-4d4d-9116-7c47a32fea75` | `4cb3dbfc-6762-06ed-c826-9a6d2d4c60ef` |
| Parser: `Old8Lang.Tests.Parser.Statements.CompoundAssignmentAndSafeIndexParserTests.Parse_PostfixPropagationRejectedOutsideSyncFunctionStatementEnd(code: "async func f():Result<int, string> { v <- x? }")` | `5c961fcb-dacc-4eed-b768-f8e90e06bb0d` | `49aafea0-ad4d-5df6-fffc-d88c9f77734b` |

### 七项修复及 oracle 理由

1. Decorator invalid：保留 `@cache(timeout:)` 的旧失败 oracle，未改该测试。装饰器把命名值展平为位置实参，不保留调用标签，批准方案没有要求扩大该独立语法。`ParseDecorator` 经私有参数禁用简写；普通调用的公共入口仍启用简写，显式装饰器参数不变。
2. Named invalid：旧 `test(a: , b: 2)` 正是已批准 S1 的合法简写，不能再充当负例。新增原文本正例，断言首项普通 LangId `a`、位置相同和 IsShorthand，以及第二项显式值；旧负例改成真正不完整的表达式 `test(a: +, b: 2)`。弃元、尾逗号、位置参数在命名参数后的既有拒绝用例保持。
3. Differential：仅 `async_sequence_syntax.old8.txt` 的 9 处和 `capacity_list_syntax.old8.txt` 的 5 处 NamedArgument 新增 `IsShorthand=false`，依反射 dumper 的成员名称排序放在 Name 前。逐份逆向删除这一个字段后与 567 原 blob 逐字相同。没有执行 golden 生成器；token、源码位置、节点、值、诊断和语料均未刷新。
4. Async old x?：approved design S2 和 scope-plan 明确允许 async 内同步 Result。旧 `v <- x?` 的“所有 async 都非法”oracle 已过期，新增 x 操作数正例断言 LangId。原负例槽保留 await-only 的无括号拒绝边界，改为 `v <- await x?`；现有 `(await read())?` 正例和 `await read()?` 精确 SYNTAX_ERROR/问号位置负例继续存在。不改 await 优先级或传播产品实现，不把允许同步 Result 改成新限制。
5. Default-not-fallback：Docs/Old8Lang_Grammar §5.4.9 规定 del 保留绑定身份且不可读；现有 DiscardAndDeleteTests 的三模式与 DeletedState_SurvivesBytecodeRoundTrip 断言 VariableDeletedError。交接实际 Interpreter 在第4行报 VARIABLE_DELETED_ERROR，原 NAME_ERROR 是错误 oracle。本例改为 VARIABLE_DELETED_ERROR 且仍精确 line=4、Execute、原四模式 Staged；增加相同四行的显式 `name: name` 负例对照。静态核对四模式：Parser 简写 LangId 在标签第4行；Interpreter 的删除哨兵检查报 VariableDeletedError；IL EmitIdentifier 对 HasDeletion 发 IlDeleteIntrinsics.Read（alive=false，第4行）；VM VisitLangId 的 MarkPosition/EnsureNotDeleted 报同码同位置；往返执行同一序列化指令。未修改共享运行时/VM，未降低阶段、模式或错误位置要求。原 TRX 中 IL/VM/往返被旧 oracle 阻断，这些模式在本修复树上的真实执行仍须中央验证。
6. IL duplicate：裸函数调用的旧 AST 内层位置为0，外层 FuncRunStatement 保存真实 line3。转译 CallExpression 缺位时使用现有 `_statementPosition`（普通及 typed lowering 均在进入当前语句时设置并在离开时恢复），有自身位置则优先自身位置。ValidateDirectCall 仍报 ARGUMENT_ERROR，原 line3/Compile oracle 完全不改，不接受 null 或仅错误码。修在 IL 消费方，避免顺带改变历史 Parser AST/source-position goldens。
7. LSP expansion：旧包含结束边界让 column6 命中前一 `(`（column5、长度1），找不到简写。改成标准半开 token 范围；column6/7/9 均定位 name。原展开测试扩为三个位置，并用完整文本相等验证标签和值均保留，仍要求版本7的 DocumentChanges、不改当前文档。HasPendingUpdate、版本比较、文件只读和 handler 的刷新前 stale 防护均保留；原 StaleCodeAction 与双绑定重命名测试不改。

### 八项 VM 已知未解决（预先存在，独立于七项修复）

原 TRX 中这些案例 Interpreter 与 IL 通过，Vm 失败，VmRoundTrip 被原 Staged 门禁阻断。传播与手工 return 对照都暴露 CMD006 清理顺序/取消共享运行时缺陷；依用户归属限制本作者不修。以下不是新增 KnownDefect/Awaiting 或通过声明；原测试仍会执行、仍保持原预期：

| caseId（SYN-ERR-007-S2- 前缀） | 必须保留的预期 | 原始 VM 实际 |
|---|---|---|
| BODY-FAULT | value-error:body / f7ud / 1，两次 | value-error:body / df7u / 1，两次 |
| CANCELLED | cancelled / f7ud / 1，两次 | RUNTIME_ERROR line21: A task was canceled. |
| ERR-RELEASE-FAILURE | value-error:dispose / f7ud / 1，两次 | value-error:dispose / df7u / 1，两次 |
| CANCELLED-RELEASE-FAILURE | aggregate:OPERATION_CANCELLED_ERROR:dispose / f7ud / 1，两次 | aggregate:RUNTIME_ERROR:dispose / df7u / 1，两次 |
| USING-ERR | true / f7ud / 1，两次 | true / df7u / 1，两次 |
| CLEANUP-OLD-VALUE | true / 7d，两次 | true / d7，两次 |
| USING-OK | false / f2ud / 1，两次 | false / df2u / 1，两次 |
| BODY-RELEASE-FAILURE | aggregate:body:dispose / f7ud / 1，两次 | aggregate:body:dispose / df7u / 1，两次 |

VM 编译器、运行时、共享 TaskLangValue/core、原八项测试、保护账本、测试状态均未改变。原15个 DSL/ORM/WebSocket 路径逐个与567 blob比对相同；syntax-catalog 和 changes/Todo.md 也未改动。没有压制或屏蔽案例。

### 相对567的全部路径增量

- `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.Expressions.cs`
- `Old8Lang.LanguageServer/Services/NamedArgumentShorthandExpansion.cs`
- `Old8Lang.Syntax/LangParser/Parsers/FunctionParser.Arguments.cs`
- `Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs`
- `tests/Old8Lang.Tests.Conformance/Language/Functions/NamedArgumentShorthandContractTests.cs`
- `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/NamedArgumentShorthandLanguageServerTests.cs`
- `tests/Old8Lang.Tests.Parser/Declarations/AsyncResultPropagationParserTests.cs`
- `tests/Old8Lang.Tests.Parser/Declarations/NamedArgumentShorthandParserTests.cs`
- `tests/Old8Lang.Tests.Parser/Declarations/NamedArgumentsParserTests.cs`
- `tests/Old8Lang.Tests.Parser/Statements/CompoundAssignmentAndSafeIndexParserTests.cs`
- `tests/TestFiles/Parser/Differential/records/async_sequence_syntax.old8.txt`
- `tests/TestFiles/Parser/Differential/records/capacity_list_syntax.old8.txt`
- `changes/2026-12-27-S0-S3语法/test.md`：仅追加本节源码修复、证据和中央验收交接。

产品增量为 IL 表达式转译、LSP token 命中及 Parser 参数/装饰器三个区域；其余为上述逐项 oracle 和回归源代码。完整 diff 经过静态审查后才显式暂存这些13个路径，保留原63个暂存路径；最终 tree 和阶段状态由提交输出记录。

### 中央测试范围（以下均未运行）

顺序先 Parser，再 Conformance Interpreter → Il → Vm → VmRoundTrip；LSP 独立。不要重生成全部 goldens，不跳过八个 VM 案例。

- Parser filter: `FullyQualifiedName~DecoratorParserTests|FullyQualifiedName~NamedArgumentsParserTests|FullyQualifiedName~NamedArgumentShorthandParserTests|FullyQualifiedName~ParserDifferentialTests|FullyQualifiedName~CompoundAssignmentAndSafeIndexParserTests|FullyQualifiedName~AsyncResultPropagationParserTests`
- Conformance filter: `FullyQualifiedName~NamedArgumentShorthandContractTests|FullyQualifiedName~DiscardAndDeleteTests|FullyQualifiedName~ControlFlowConformanceTests`
- LanguageServer filter: `FullyQualifiedName~NamedArgumentShorthandLanguageServerTests`
- S2 原始未解决范围（保留执行）：`FullyQualifiedName~AsyncResultPropagationContractTests|FullyQualifiedName~AsyncResultPropagationCleanupContractTests|FullyQualifiedName~AsyncResultPropagationScopeContractTests`（scope 测试沿用其既有分档，由中央调度）。
- 中央后续严格构建零新增警告、`python3 tools/dev_check.py` 与七项目 default PR gate；本作者未执行。

验收要求：七项非VM失败各自消失且所有上述负例保留，两个精确结构 golden 匹配；删除后简写和显式四模式均为 Execute/VARIABLE_DELETED_ERROR/line4；重复参数 IL 为 Compile/ARGUMENT_ERROR/line3；展开版本7且 stale 零展开。八个 VM 失败独立报告，不能据此称完整 gate 已绿。

残余风险：尚未编译或运行修复树；四模式删除后的精确诊断和 IL 位置回退需中央实测；LSP 首字符/内部字符及 stale/只读/重命名仍需真实 handler 回归；装饰器独立语法和旧 async oracle 的方案对齐需独立评审确认。源码证据支持七项已修复，状态为 READY_SOURCE_FOR_REVIEW_AND_TESTS；整体发布仍受八个既有VM问题与中央验证约束。

## 主线默认档复核

2026-12-28 查阅 `tests/artifacts/20261228T112024Z-790def19/` 中的七项目 TRX、`summary.json` 与 `evidence/*.jsonl`。该次 macOS arm64 Release 默认 PR 档通过 13,007 项，零失败、零跳过。

| 阶段 | TRX 通过数 | 契约执行证据 |
|---|---|---|
| S0 TargetLambdaBoundary | Parser 2、Runtime 10、LanguageServer 3、Conformance 2 | 2 个契约 × 4 种执行方式 |
| S1 NamedArgumentShorthand | Parser 8、LanguageServer 18、Conformance 9 | 9 个契约 × 4 种执行方式 |
| S2 AsyncResultPropagation | Parser 17、Conformance 21（含清理 7、作用域 2） | 21 个契约 × 4 种执行方式 |

解释、IL、VM 和字节码往返均为 `Passed`，包括上文列出的 8 个 VM 失败用例。独立用例 `CMD-006-ORDER` 在 VM 和字节码往返仍为 `AwaitingBaseline`，继续单独跟踪。正式分级验收、独立复审和支持文档更新见[执行清单](task.md)。

## 2026-12-28 主线收口自测

基线 HEAD `7da9da7a3`；本轮完成 S0 边界复核、分级自测、S3 文档/清单同步并移除全部新契约的 `.Staged()`。新增 4 个 S0 契约（文件作用域的显式/省略形参、错误实参与错误返回值动态边界）后，S0–S3 共 **36 个契约、144 条模式记录**（36 × 解释器/IL/VM/字节码往返）。

### 分级与定向自测

| 范围 | 命令 / 过滤器 | 结果 |
|---|---|---|
| Release 构建 | `dotnet build Old8Lang.slnx -c Release --nologo -v q` | 0 警告、0 错误 |
| Parser | `TargetLambdaBoundaryParserTests\|NamedArgumentShorthandParserTests\|AsyncResultPropagationParserTests\|NamedArgumentsParserTests\|LambdaTypeInferenceTests` | 57 通过 |
| Runtime | `TargetLambdaBoundaryTests\|ResultPropagationDiagnosticPositionTests\|SemanticMatrixTests.R3_C1` | 14 通过 |
| LanguageServer | `TargetLambdaBoundaryLanguageServerTests\|NamedArgumentShorthandLanguageServerTests\|RenameHandlerTests\|ChangeSignatureTests\|CodeActionSafetyTests` | 68 通过 |
| Conformance | `TargetLambdaBoundaryContractTests\|NamedArgumentShorthandContractTests\|AsyncResultPropagationContractTests\|AsyncResultPropagationCleanupContractTests\|AsyncResultPropagationScopeContractTests`（移除 Staged 后） | 36 通过 |
| 开发自检 | `python3 tools/dev_check.py` | 布局通过、Debug warnaserror 0 警告/0 错误、Architecture 79 通过、受影响特性 3 项 814 项测试通过 |
| 默认 PR 档 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（`20261228T142927Z-a31a5750`） | 13,012 通过、0 失败、0 跳过 |

默认 PR 档七项目：Parser 1,490、Conformance 6,369、Runtime 464、Backends 2,254、Libraries 297、LanguageServer 1,011、Integration 1,127。

### S0 边界对照（已有契约与待裁定）

| 项 | 静态 / 语义证据 | 运行行为（三模式/四模式） |
|---|---|---|
| 目标函数类型与无目标 | 文件与局部显式/省略注解均保留 `lambda-parameter` 证据；无目标保持 `Unknown`，后续调用不反推，LSP 不误报未定义 | 全部 6 个 S0 契约四模式通过，输出 16（显式/省略、文件/局部） |
| 形参数 / 形参类型 / 返回类型冲突 | `TargetLambdaBoundaryTests.DeclaredTarget_ConflictsHaveStaticLocation` 报 `TypeMismatch`，定位第 1 行 | 赋值/返回冲突三模式 `TYPE_ERROR`；错误实参 `square("bad")` 与错误返回 `(x) -> "bad"` 三模式 `TYPE_ERROR`，已固化为契约 |
| 非唯一候选 | `AmbiguousCall` 第 3 行，`Calls` 无 `Selected` | 不选首签名 |
| 实参数量错误（调用点） | 静态分析当前只记录签名证据，无诊断（待核项） | 解释器与 VM 报 `ARGUMENT_ERROR`，IL 报 `TYPE_ERROR`（回调参数数量不匹配）；已记 `changes/Todo.md` 待统一 |
| 已有动态契约 | `CMD-001/002/037` 保持原 `known-defects` 登记，未降低或扩写 | 解释/IL/VM 与字节码往返全部按登记执行 |

### CMD-029 与分级复核

- 异步传播仅接受 `(await read())?`；`await read()?` 在解析期于 `?` 处报 `SYNTAX_ERROR` 并提示加括号，不依赖 CMD-029 的 await 优先级修复。同步函数内 `await read()?` 的既有解析保持不变（`ExistingSyncFunctionAwaitParsing_IsUnchanged`）。
- CMD-029 仍保留在既有缺陷表；S2 未改变 `await` 一般结合规则。Parser → 解释 → IL → VM → 字节码往返已有同例证据，新增 S2 手工 `return` 对照契约覆盖清理、取消、任务故障与 `async scope`。

### S3 同步与门禁

- 已移除本轮 36 个新契约的 `.Staged()`；`tests/Old8Lang.Tests.Conformance` 中除框架基础设施外不再有 `Staged` 用例。
- 已同步 `Docs/Old8Lang.ebnf`、`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md` 与 `tests/Catalog/syntax-catalog.json`（移除候选未实测标注，补齐同名简写与具名异步 Result 传播说明、EBNF 规则归属与条目名称）。
- 最终工作树 `python3 tools/dev_check.py` 通过：布局 0 条债务，Debug `warnaserror` 0 警告/0 错误，Architecture 79 通过，受影响 3 个特性 104 条契约用例/814 项测试通过；已知缺陷 3 条与 VM 清洁基线 3 条保持原登记。

### 2026-12-28 代码审核修复与复测

针对独立审核发现的 6 项中/低优先级边界问题完成修复与复测：

- **异步传播解析校验顺序与文案**：`ParserContext.ValidateResultPropagationContext` 先校验语境合法性，再做 `await ...?` 括号提示，避免在类/接口异步方法、无返回注解异步函数与 `finally` 清理块中先误报括号错误；同步更新顶层错误文案为“同步函数/方法或具名普通异步函数”。
- **LSP 简写标签解析与元数据**：`NamedArgumentShorthandBindings.ResolveLabel` 放行经成员链（`MemberChainAnalyzer`）与内置错误构造式唯一解析的目标（仍拒绝 `IsSpeculative` 与未导入回退）；`LabelOccurrence` 按定义 URI 区分 `Local` / `ImportedExport` / `BuiltIn` / `None`；`NamedArgumentShorthandExpansion.Create` 补充 `LangTokenType.Colon` 防御校验。
- **回归测试与文档同步**：新增 S1 局部遮蔽与未定义不回退（含显式对照）3 条 Conformance 契约（S0–S3 共 **39 个契约、156 条模式记录**）、3 条异步非法语境 `await ...?` Parser 用例、成员方法调用点简写重命名及跨文件 `ImportedExport` 来源 LSP 用例；同步 `SyntaxSnippets.Flow.cs`、`TargetLambdaBoundaryContractTests.cs` 注释与 `Docs/CHANGELOG.md` 2026-12-28 日期归并。
- **复测结果**：
  - `python3 tools/dev_check.py --features SYN-ERR-007,SYN-FN-001,SYN-FN-009`：布局 0 债务，Debug `-warnaserror` 0 警告/0 错误，Architecture 79 通过，受影响契约 1,082 项通过；先前的全量 Conformance 回归中 3,964 条既有契约全部零回归通过。
  - 定向回归：Parser 116 通过、Runtime 12 通过、LanguageServer 69 通过、S0–S3 Conformance 39 通过（零失败、零跳过）。
