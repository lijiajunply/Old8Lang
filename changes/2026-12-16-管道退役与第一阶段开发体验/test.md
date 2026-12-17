# 方案一验证计划与报告

[需求](spec.md) · [设计](design.md) · [实施顺序](plan.md) · [任务](task.md)

## 1. 当前记录

2026-12-16 仅完成只读排查与文档编写。`git grep -l -F '|>' -- '*.old8' ':!archive/**'` 命中 13 份，进一步排除 tests 后 0 份。已检查两组全局函数、集合别名、语法特性 SYN-OP-009、调用降级及快照入口。以下均为预期，尚未执行产品构建或功能测试。

### A0 基线复核（2026-12-17）

- 干净状态：`master`，HEAD `5bff7562ef5ec9bca9cabbfbf75f95031c399604`，工作树无已跟踪改动；无活动写入或锁冲突（`prunable` worktree 与无关 stash 未触碰）。证据：`evidence/a0-head.txt`、`evidence/a0-git-status.txt`。
- 复扫结果：`git grep -l -F '|>' -- '*.old8' ':!archive/**'` 命中 13 份，排除 `tests/**` 后 0 份；清单与 spec/plan 台账一致（Parser 2、三后端各 3 份专用/混合）。代码、测试、快照、manifest、目录与资源索引引用已逐项复核，证据：`evidence/a0-pipeline-old8.txt`、`evidence/a0-pipeline-code.txt`、`evidence/a0-pipeline-code-hits.txt`。
- 基线构建与门禁：`dotnet build Old8Lang.slnx` 退出 0（1 warning，0 error）；`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出 0，0 失败。分项目：Parser 1178/1178、Conformance 1079/1079、Runtime 318/318、Backends 2700/2702（跳过 2）、Libraries 170/170、LanguageServer 706/706、Integration 459/459。证据：`evidence/a0-baseline-gate.txt`。
- 结论：A0 通过；进入 A3/M3 + A4/M4 同批退役。

### A3/M3 + A4/M4 直接退役与测试清理（2026-12-17）

- 删除范围：移除 `LangTokenType.Pipeline` 与词法 `|>` 分支；删除 `PipelineExpression`、`PipelineCallLowering`、四个 Visitor 的管道分部与 `TypeInferenceVisitor.Pipeline.cs`；清理 `IVisitor`、表达式/语句 Parser、IL 异步等待降级与状态机中的管道分支。未添加弃用提示、迁移工具或兼容层。`Old8Lang.CodeGen` 先 `--preview` 再生成，AST 节点集合变化只反映删除管道节点；生成文件仅有时间戳变化，已还原时间戳噪声改动。
- 文档与工具：更新 `Docs/Old8Lang.ebnf`、`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Docs/README.md`、`Docs/CHANGELOG.md` 及 `vscode-old8lang/syntaxes/old8lang.tmLanguage.json`；补全/格式化与 Language Server 未发现管道专用条目，无需变更。
- 语料与测试：删除 Parser 2 份、三后端各 2 份专用管道语料（共 8 份文件）及对应 2 份差分记录；混合语料 `t16_builtin_shadow.old8`（3 份）删除管道片段并保留遮蔽普通调用断言，`lazy_late_binding_r2.old8`（2 份）改为 `await ToListAsync(ParallelMap(seq, idAsync, concurrency: 2, capacity: 4, ordered: true))`，保留 factor 2→10 与 10/20 断言；同步移除 `OperatorsConformanceTests` 中 `SYN-OP-009` 6 个用例及若干内联管道片段，新增/保留非法 `|>` 拒绝回归。更新 Parser 基线常量（132 文件、108 成功、19701 token、24 失败）、重新生成 manifest 与差分记录、刷新资源索引、`syntax-catalog.json`（移除 `SYN-OP-009`）、`scenario-catalog.json` 与 `dedup-map.json` 历史引用。
- 模式验证：清理后的混合语料在 `-f` 解释模式、`-il` IL 模式和 `-vm` VM 模式均退出 0，输出分别为 `t16_builtin_shadow` 的 `direct:10` / `again:8` / `named:12` / `builtin:3.5` / `annotation:6.25` 与 `lazy_late_binding_r2` 的 `lazy_late_binding_r2_ok r0=10 r1=20`；`r <- 5 |> twice` 在 `-s`、`-f`、`-il`、`-vm` 均非零退出并报普通 `[SYNTAX_ERROR]`（(1:8)），无专用管道诊断或兼容行为。证据：`evidence/a3-mixed-corpora-modes.txt`、`evidence/a4-invalid-pipe-modes.txt`。
- 专项与残留检查：`ParserDifferentialTests` 8/8、Parser 全量 1174/1174、Conformance 定向 55/55、`ParserLineAndScopeContractTests` 6/6、Architecture 74/74 通过；`python3 tests/Tools/check_layout.py` 输出“布局检查通过。”；`git grep -l -F '|>' -- '*.old8' ':!archive/**'` 为 0 命中，代码/正式文档无管道专用实现或正向支持条目（仅剩余测试中的非法语法负例、历史目录与 CHANGELOG 历史记录，以及 `resource-index.json` 的 removedTargets 删除记录）。
- 默认门禁：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出 0，0 失败；Parser 1174/1174、Conformance 1073/1073、Runtime 318/318、Backends 2699/2701（跳过 2）、Libraries 170/170、LanguageServer 706/706、Integration 459/459。证据：`evidence/a3-a4-default-gate.txt`。
- 风险与遗留：Python 包锁文件中的 `@azure/core-rest-pipeline` 与 `System.IO.Pipelines` 等库引用与语言管道无关；历史 catalog 映射中的历史测试名不作为正向支持。退役批次结束，下一步 A1/M1。

### A1/M1 + A2/M2 链式 API 与 LSP（2026-12-17）

- 共享契约与实现：新增 `LazySequenceCatalog`、`AsyncSequenceCatalog` 描述符；解释器使用 `LazySequenceLangValue`/`AsyncSequenceLangValue` 与语言运行时，IL 使用 `NativeLazySequenceValue`/`NativeAsyncSequenceValue`，VM 复用原生运行时、来源枚举与异步调用钩子。实例入口位于 `Old8Lang.Runtime/InstanceMethods/Implementations/{LazySequence,AsyncSequence}`，全局旧签名保留。
- 语料与验证：`lazy_chain_api.old8`、`async_chain_api.old8` 及 `lazy_errors/`、`async_errors/` 共 108 个执行项在 Conformance 全量 1105/1105 通过（跳过 0）；`async_chain_api.old8` 在 `-s/-f/-il/-vm` 均退出 0 并输出 `A2_FULL_OK`（另连续重复 `-f/-il/-vm` 各 3 次稳定通过）。补充异步生成器单次消费验证：IL 侧为 `IlAsyncGeneratorStream` 增加 `IAsyncSequenceProvider` 单次守卫，VM 侧为 `BytecodeAsyncGeneratorLangValue`/`BytecodeAsyncStreamLangValue` 接入同一守卫。证据：`evidence/a1-a2-async-modes.txt`、`evidence/a1-a2-conformance-tests.txt`。
- 并发计数测试修正：`lazyChain` 的闭包计数器在 VM 并发回调下存在语言级非原子读改写竞争，改为 `concurrency: 1`（`capacity: 2`）验证建链延迟与两次消费各 3 次回调，避免把无同步共享变量竞争当作确定性契约；并发上限与结果仍由 `ParallelMap` 专项断言覆盖。风险：真实并发回调共享可变变量仍应视为非同步数据竞争，后续如需原子计数应提供显式同步原语。
- LSP：新增 `SequenceEditorSupport` 从共享目录生成 `LazySequence`/`AsyncSequence`/`Task` 与 `list`/`array` 转换成员，补全、悬停、签名帮助、`MemberChainAnalyzer` 结果类型及 `await` 解包共用；悬停方法签名补上方法名与参数；格式化新增以 `.`/`?.` 开头的成员链续行缩进一级且跳过注释/空行，数值 `.5` 不受影响。新增 `SequenceChainEditorTests` 4 项与格式化 2 项，LanguageServer 全量 712/712 通过；`python3 tests/Tools/check_layout.py` 通过。证据：`evidence/a1-a2-lsp-tests.txt`、`evidence/a1-a2-layout.txt`。
- 说明：未修改 Docs 目录的 A1/A2 文档同步（按计划在 A9 统一收口）；A9 前需复核 API 文档和目录条目。

### A5/D1+D2+D3 安全索引与复合赋值（2026-12-17）

- 语法与语义：词法最长匹配加入 `??< +< -< *< /< %<` 与相邻 `?[`；`<-` 保持单 token。安全索引 `?[` 仅空接收者短路并返回语言 null，不执行索引键，非空复用普通索引（负索引、缺键、越界、用户 `_getitem`），旧 `flag?[1]:[2]` 与带空格三元保持三元；安全切片报语法错误；赋值目标里的 `?[` 拒绝。复合赋值仅接受已有变量、普通成员、单项索引，拒绝 `_`、切片、`?.`、安全索引与多级索引；`??<` 只在语言 null 时求 RHS 并写回，其余五个复用既有二元运算与重载；目标接收者/键/旧值只求值一次，异常不写回，异步挂起保存目标与旧值且恢复后不重算。
- 语料与登记：新增共享契约 `safe_index.old8`（输出 `A5_D2_OK`）、`compound_assignment.old8`（输出 `A5_D1_D3_OK`）及 5 个语法错误负例 `errors/compound_{discard,slice,safe_member}_target.old8`、`errors/safe_index_{assignment,slice}_target.old8`；已登记 manifest，刷新 `scenario-catalog.json` 与 `resource-index.json`，新增 Parser 测试 `CompoundAssignmentAndSafeIndexParserTests` 23 项通过。
- 相关缺陷修复（A5 异常顺序/缺键契约必需）：解释器 `VisitIfStatement` 异常时未移除子作用域，导致 `??<` 抛出后后续赋值落入泄漏作用域，现所有分支用 `try/finally` 移除子作用域并恢复 `IsFunc`；IL 动态索引 `GetDynamicObjectItem` 对原生 `IDictionary` 缺失键返回 null，现改为与静态字典一致抛语言 `KEY_ERROR`。
- 模式验证：`safe_index.old8`、`compound_assignment.old8` 在 `-s/-f/-il/-vm` 均退出 0 并输出预期标记；5 个负例在四模式均退出 1 且为 `[SYNTAX_ERROR]`。`ScenarioInventoryTests` 1/1、`check_layout.py` 通过。证据：`evidence/a5-modes.txt`、`evidence/a5-parser-tests.txt`、`evidence/a5-catalog-inventory.txt`、`evidence/a5-layout.txt`。
- 风险与遗留：正式语法/API 文档与 `syntax-catalog.json` 条目按计划在 A9 统一收口；复合赋值临时变量名使用进程级计数（`<>__o8_compound_*`），仅内部不可见。下一步 A6/D4。


### A6/D4 返回注解与表达式函数体（2026-12-17）

- 实现：`FunctionParser` 在参数列表后优先解析 `:类型`，再由块体或 `->` 决定函数体；显式 `func` 的普通函数、对象方法与扩展方法支持 `-> 表达式`，降级为单 `ReturnStatement` 块并保留箭头、表达式起止源范围；void 表达式体隐式结束；异步/生成器/构造函数/接口声明拒绝表达式体；旧 `func f:int(...)`、`func f(...) -> int {}`、无 `func` 块体与带类型 Lambda 保持兼容；重复返回注解报语法错误。LSP 签名、悬停、补全、代码生成与格式化统一显示 `:类型`。
- 四级验证：`expression_functions.old8` 在 `-s/-f/-il/-vm` 均退出 0 并输出 `A6_D4_OK`；`expression_body_{empty,extra_statement,duplicate_return}.old8` 在三模式退出 1 并在解析期报 `SYNTAX_ERROR`。证据：`evidence/d4-modes.txt`。
- 专项：`ExpressionFunctionBodyTests` 10/10（含箭头/隐式返回源行与列映射、void、旧写法兼容、非法体、接口/extern）；LSP 定向 61/61（格式化、悬停、签名帮助、补全、符号与新增表达式体悬停测试）；资源索引已刷新（`files=1306 entries=1119 migrated=1049 new=257 removedTargets=[]`）。证据：`evidence/d4-parser-tests.txt`、`evidence/d4-parser-lsp-tests.txt`、`evidence/d4-resource-index.txt`。
- 风险：表达式体按既有换行边界要求表达式与 `->` 同行；断点映射以保留的源范围断言，未新增专用 DAP 用例。


### A6/D5 条件模式绑定：类型、对象、列表与成功路径可见性（2026-12-17）

- 实现：`PrimaryParser.IfPattern.cs` 复用既有类型/对象/列表模式产生 `PatternConditionExpression`；解释器、IL、VM 分别经 `IfPatternRuntime`、`IfPatternRegistry` 和 VM 原生 `__if_pattern_match` 匹配，绑定只写入当前分支/条件后续安全路径。`ParserContext` 新增声明作用域、分支阻止名与当前 if 条件允许集合；解析器拒绝重复绑定、覆盖同作用域变量、or/xor/否定中的模式、成功前读取以及分支外读取，允许分支后再声明同名普通变量。`IfStatement` 分支块解析时预登记绑定名，嵌套同作用域遮蔽也报清晰语法错误。
- 语料与验证：新增 `if_patterns.old8`（类型/对象/列表/嵌套/空列表/elif/短路/弃元 `_`/旧 `is null`、`is not null`、`is int`/`isnot string`/分支后重新声明）输出 `A6_D5_OK`；新增 7 个解析期负例 `errors/if_pattern_{duplicate,shadow,or,negated,outside_branch,before_match,after_if}.old8`，`-s` 均退出 1 并报对应 `SYNTAX_ERROR` 与行号；正例在 `-s/-f/-il/-vm` 均退出 0 且三模式输出一致。文件契约桥接 `SharedFiles_PassThreeModes` 63/63 通过（含 D5 新增 8 项三模式），证据：`evidence/d5-modes.txt`。
- 专项：新增 `IfPatternParserTests` 10/10（类型绑定与 `and` 结构、对象/列表非弃元绑定收集、elif 独立绑定、分支后声明、7 类非法用法）；`IfPatternLanguageSupportTests` 4/4（成功路径条件/分支补全、类型成员、诊断、定义与重命名 3 处编辑、结构绑定）。证据：`evidence/d5-parser-tests.txt`、`evidence/d5-lsp-tests.txt`。
- 风险与遗留：单语句无花括号分支仍按既有解析路径处理；模式绑定可见性检查在解析阶段静态完成，LSP 仅覆盖本阶段成功路径，通用流分析留给方案二。


### A6/D7 nameof 名称解析（2026-12-17）

- 实现复核：`PrimaryParser.NameOf.cs` 仅接受名字或可证明点链，拒绝调用、索引、字面量、弃元和未知语法；`NameOfResolver` 只查作用域绑定、导入、待处理类语法与类/继承/混入/接口成员，不执行 getter 或用户函数；存在用户函数 `nameof` 时回退普通调用并给出迁移提示；LSP 支持符号定义、点链成员重命名且不修改普通字符串。
- 验证：`nameof.old8`、`nameof_conflict.old8` 在 `-s/-f/-il/-vm` 均退出 0 并输出 `A6_D7_OK`、`A6_D7_CONFLICT_OK`；5 个解析期负例 `nameof_{call,literal,index,discard}.old8`（含点链错误）报 `SYNTAX_ERROR`；剥离标记后的 `nameof_unknown*.old8` 在 `-f` 报执行期 `NAME_ERROR`，在 `-il/-vm` 报编译期 `NAME_ERROR`，位置分别指向缺失名字/成员。文件契约三模式桥接 63/63 已含 D7 正负例。
- 专项：`NameOfExpressionTests` 13/13、LSP 名称解析/重命名/冲突提示 3/3 通过。证据：`evidence/d7-modes.txt`、`evidence/d7-parser-tests.txt`、`evidence/d7-lsp-tests.txt`。

### A7/D6 模板格式与对齐（2026-12-17）

- 实现：`PrimaryParser.StringTemplate.cs` 仅在插值顶层解析 `:格式` 与 `,对齐`，补齐前应用格式，支持 `F/P`（数值）与 `D/X`（整数），精度 `0–99`、宽度绝对值 `≤4096`；表达式列表从左到右各求值一次。`CommonTextRuntime.FormatObject` 固定 InvariantCulture，非法说明符/精度/宽度在解析期报 `SYNTAX_ERROR`，运行时类型不匹配报 `TYPE_ERROR`。旧无格式模板保持原输出。
- 语料与验证：`format_templates.old8` 覆盖 F2/P1/D6/X、正负对齐、不截断、三元/命名参数/切片/字典/嵌套调用、`{{`/`}}` 转义以及 `next()` 副作用顺序（`-s/-f/-il/-vm` 均退出 0）；4 个负例（非法说明符、精度越界、对齐越界、类型不匹配）按模式报错（解析期 `SYNTAX_ERROR` 四模式一致，类型不匹配 `-s` 通过、执行模式报 `TYPE_ERROR`）。证据：`evidence/a7-a9-modes.txt`。
- 专项：`StringTemplateAndRawStringParserTests` 11 项 + `CommonTextRuntimeTests` 5 项通过（含 `fr-FR`/`de-DE` 文化切换下的固定格式与解析）。证据：`evidence/a9-parser-release.txt`、`evidence/a9-runtime-release.txt`。
- 风险：只支持规定格式字母和类型；非法格式在解析阶段静态判定，运行时值类型由格式器校验。

### A8/D8 安全转换与 Try 元组（2026-12-17）

- 实现：`CommonTextRuntime.Parse{Int,Double,Bool}OrNull` 固定文化解析，去首尾空白；整数仅十进制 32 位范围且拒绝分组/下划线；浮点拒绝 NaN/Infinity/非有限溢出；布尔大小写无关 true/false；失败返回语言 null。`StringMethodsRuntime`/`CommonStringMethod` 提供 `ToIntOrNull`、`ToDoubleOrNull`、`ToBoolOrNull` 与 `TryToInt`、`TryToDouble`、`TryToBool`（成功标记与值或 null 二元组）；全局 `IsNullOrEmpty`/`IsNullOrWhiteSpace` 只接受 string 或 null。
- 语料与验证：`safe_conversions.old8` 在三模式输出 `A8_D8_OK`，覆盖 0、溢出、NaN、空白、多语言文本等；`errors/string_null_check_type.old8` 在执行模式报 `TYPE_ERROR`（`-s` 按设计退出 0）。证据：`evidence/a7-a9-modes.txt`、`evidence/a9-runtime-release.txt`。
- 风险：全局旧转换函数与字符串实例方法并存；旧转换的错误行为和签名保持兼容。

### A8/D9 字符串文本方法（2026-12-17）

- 实现：`CommonStringMethod` 统一注册 `IsBlank`、`EqualsIgnoreCase`、`ContainsIgnoreCase`、`RemovePrefix`、`RemoveSuffix`、`SubstringBefore`、`SubstringAfter`、`Lines`、`Indent`、`Truncate`；三后端共享 `CommonTextRuntime`。`Lines` 支持 CRLF/LF/CR 且保留尾空行；`Indent` 只缩进非空行；`Truncate` 按字素簇不拆表情/组合字符；空分隔符与负数分别报 `ARGUMENT_ERROR`。
- 语料与验证：`string_text_methods.old8` 在三模式输出 `A8_D9_OK`；4 个负例（空 `SubstringBefore`/`SubstringAfter` 分隔符、负 `Indent`、负 `Truncate`）三执行模式均报 `ARGUMENT_ERROR`（`-s` 退出 0）。`CommonTextRuntimeTests.StringOperations_EdgeCases` 覆盖空串、尾换行、多字素截断与负数。证据：`evidence/a7-a9-modes.txt`、`evidence/a9-runtime-release.txt`。
- 风险：`SubstringBefore/After` 未找到分隔符返回原串，与常见“返回空串”不同，需在迁移文档中保持说明。

### A8/D10 字典安全操作（2026-12-17）

- 实现：`DictSafeMethods` 提供 `GetOrNull`、`TryGetValue`、`TryAdd`、`TryRemove`、`GetOrAdd`，方法名同时支持首字母小写别名；旧 `GetOrElse(key, default)` 与 `TryGet(key, default)` 保持双参立即求值。`GetOrAdd` 缺失才调用零参工厂，键存在（含值 null）不调用，工厂抛异常不插入，同键重入保留先写入值。
- 语料与验证：`dict_safe_ops.old8` 在三模式输出 `A8_D10_OK`，逐项验证缺失/null/已有键、`TryAdd`/`TryRemove` 元组、工厂调用次数、异常与同键重入以及旧别名；`errors/dict_get_or_add_bad_factory.old8` 失败时抛出工厂异常且不插入（Conformance 断言 `INVALID_OPERATION_ERROR`）。证据：`evidence/a7-a9-modes.txt`、`evidence/a9-conformance-full.txt`。
- 风险：`GetOrAdd` 与重入写使用锁保护，但用户工厂回调内仍可能重入同字典，依赖保留先写入值的语义；不同后端异常包装略有差异，但错误码与结果一致。

### A9/D11 原始字符串与 DSL 原文（2026-12-17）

- 实现：`LangTokenizer`/`PrimaryParser.StringTemplate.cs` 支持 `"""…"""` 与 `$"""…"""`：首尾定界符独立一行，按结束行缩进移除共同前缀，空行归空，反斜线保真，CRLF/CR 规范为 LF；缺共同缩进、未闭合、定界符不独立成行均为解析期 `SYNTAX_ERROR` 并映射原行号。原始模板先去缩进再解析插值并保留行号映射；DSL `dsl id """…"""` 优先专用路径，不去缩进/不规范化/不插值。
- 语料与验证：`raw_strings.old8`、`raw_strings_crlf.old8` 在 `-s/-f/-il/-vm` 均退出 0 并分别输出 `A9_D11_OK`、`A9_D11_CRLF_OK`；5 个负例（缩进缺失、未闭合、起止定界符非独立行、原始模板非法格式）在四模式均退出 1 并报 `SYNTAX_ERROR`（行号 3/1/1/3/4）。`dsl` 原文由 `DslRawBlock_PreservesPipeAndTemplateBraces` 验证保留 `|>` 与 `{{raw}}`。证据：`evidence/a7-a9-modes.txt`、`evidence/a9-parser-release.txt`。
- 风险：原始正文首版不允许连续三个引号；CRLF 输入会在运行时统一为 LF，符合设计但需在使用二进制换行比较时注意。

### A9 收尾门禁、兼容性修复与结论（2026-12-17）

- 遗留字节码与 token 兼容：删除 `LangTokenType.Pipeline` 后保留原序号槽位为 `ReservedToken`（数值 8），新增 token 仅追加在 `RawString` 之后；`TokenEnumCompatibilityTests` 10/10 锁定 Pipe=7、ReservedToken/String=9、Question=26、QuestionDot=27、Assignment=29、Arrow=40、Null=47、EndOfFile=66、NullIdentityCheck=124 等锚点，避免遗留字节码/缓存编号漂移。VM 字节码序列化专项 57/57 通过。证据：`evidence/a9-vm-bytecode-serialization.txt`。
- 门禁前修复（均为本 change 范围内）：
  - 泛型 `object?` 旧 `->` 返回注解回归：调整旧箭头返回类型解析路径以恢复可空对象类型，完整 Conformance 由 1200/1201 恢复为 1201/1201；修复前证据保留于 `evidence/a9-conformance-full-before-nullable-fix.txt`，修复后为 `evidence/a9-conformance-full.txt`。
  - 解析差分金样：D4 新增 `FunctionSyntax` 源范围字段与 D3 `IndexExpression.IsSafe` 导致 JSON 结构变化，按工具流程用 `O8_PARSER_GOLDEN_REGEN=1` 重新生成，并保持简单赋值回退路径的 token 源位置元数据（`CreateSourcePosition(targetToken)`）。
  - 编译器分支作用域：if/elif 分支改用 `PushBlockScope`/`PopBlockScope`，修复嵌套元组解构时整型局部变量迁移到 object 槽后的作用域恢复问题。
  - D4 使 `func test(a):int { ... }` 成为合法后置返回注解写法；原 Backends 测试依赖它报解析错误，已改为关闭类型推断后直接断言 `Compiler.Compile` 抛出 `CompilerException`，仍验证 IL 模式严格参数注解要求。
- 默认 PR 门禁（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，run `20261217T031124Z-e79675d2`）：全部 7 项目 Completed，失败 0。Parser 1245/1245、Conformance 1201/1201、Runtime 323/323、Backends 2709/2711（跳过 2）、Libraries 170/170、LanguageServer 720/720、Integration 459/459。证据：`evidence/a9-default-gate.txt`。
- 跳过 2 项原因（与基线一致）：`DeepRecursion_ThrowsStackOverflowException_WhenExecuted` 与 `InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted` 因 64 位测试主机无法安全捕获真实栈溢出而标记不执行。
- 性能 strict 门禁（`python3 tests/Tools/run_tests.py --profile performance --gate strict`，run `20261217T031432Z-8a922d15`）：退出 0，失败/跳过 0；Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4 全部通过，Integration 无 Performance 档用例（emptyProjects）。证据：`evidence/a9-performance-gate.txt`。
- 门禁波动记录：默认门禁首跑（run `20261217T030241Z-607ffd00`）Integration 的 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero` 因进程级动态程序集/GC 并行干扰间歇失败（`Assert.Equal(0, retainExit)`），单跑与完整 Integration 重跑 459/459 通过，重跑默认门禁全绿；首跑证据保留于 `evidence/a9-default-gate-first-run-flaky-integration.txt`，该既有稳定性问题已登记 `changes/Todo.md`，本 change 未修改该测试。
- 专项证据汇总：Parser Release 1245/1245（`a9-parser-release.txt`）、Runtime Release 323/323（`a9-runtime-release.txt`）、Architecture 74/74（`a9-architecture.txt`）、场景清单 1/1（`a9-scenario-inventory.txt`）、目录刷新（scene entries 860；files=1343 entries=1156 migrated=1049 new=294，`a9-catalog-refresh.txt`）、最终 `check_layout.py` 通过（`a9-layout-final.txt`）、三模式正负例（`a7-a9-modes.txt`）。
- 文档与复用交接：Grammar、EBNF、API_REFERENCE、MODE_SUPPORT、CHANGELOG、README 与 `tests/Catalog` 已同步；面向方案二的可复用接口清单见 [reusable-interfaces.md](reusable-interfaces.md)。
- 范围审计：工作区变更均位于本 change 的语法/运行时/三后端/LSP/测试语料/目录/文档及 change 文档证据内；未接管异常增强、方案二或 VM 提速，未提交、推送或创建分支/工作树。
- 风险：VM 与 IL 的异常包装文本可能略有差异（错误码与结果一致）；部分运行时负例在 `-s` 仅做语法检查因此退出 0；原始字符串正文不允许连续三引号，CRLF 统一为 LF；`CompileChurn` 并行波动属既有问题。以上不影响本 change 验收，但交由独立复审重点检查。

### 第二轮独立复审修复与验证（2026-12-17）

依据 `evidence/codex-agy-review-2.txt` 逐项核实 H1–H8、M1–M4、L1；本轮旧门禁证据（`evidence/a9-default-gate.txt`、`evidence/a9-performance-gate.txt`）已过期，以下为新证据。

- H1（IL 异步 if 模式）：`AsyncExpressionAwaitLowerer` 在 `Operation` 分支前单独降级 `PatternConditionExpression`；`if_patterns.old8` 增加 `async func CheckAwaitPattern()` 覆盖 `if (await FetchSeven()) is n:int and n == 7`，Conformance 三模式通过。
- H2（IL 异步安全索引副作用）：`AsyncExpressionAwaitLowerer` 将安全索引的 `await` 键提升放入非空接收者分支，空接收者直接返回 null 且不求值；`safe_index.old8` 增加 `PickSafe(null)` / `PickSafe([10])` 与 `NextSafeIndex` 计数断言（空接收者计数保持 0、非空只执行 1 次），Conformance 三模式通过。
- H3（条件模式集合类型）：`IfPatternRuntime` 按运行时类型识别 IL `List<T>` 与 `T[]`，不再把数组当 list 或漏掉强类型集合；`if_patterns.old8` 增加 `list<int>` 与 `array<int>` 的 `is x:list` / `is x:array` 断言，Conformance 三模式通过。
- H4（nameof 点链与动态成员）：解释器 `NameOfResolver`、IL `CompilerVisitor.SyntaxAdapters`、VM `BytecodeVisitor.SyntaxAdapters` 均沿声明成员逐段推进 owner，拒绝不可证明的动态成员且不执行 getter；`nameof.old8` 增加 `Address.city`、`Profile.address.city`、局部实例点链、带类型参数 `CityOf(profile:Profile)` 与只打印 `PROFILE_GETTER` 却不得触发的 getter 断言；新增 `errors/nameof_dynamic_member.old8` 登记 `ERROR_NAME`，Conformance 全量通过。
- H5（VM 字符串方法类型校验）：`CommonStringMethod` 的 VM 路径不再用 `ToString()` 把任意值包装成字符串，非字符串参数按解释器/IL 报 `TYPE_ERROR`；`string_text_methods.old8` 增加 `EqualsIgnoreCase([1,2])`、`RemovePrefix({1,2})`、`Indent("x")` 三次类型错误计数断言，Conformance 三模式通过。
- H6（文档事实错误）：修正 `Docs/MODE_SUPPORT.md` 与 `Docs/CHANGELOG.md` 的安全索引语义（空接收者短路、非空缺键/越界仍报错）；修正 `Docs/Old8Lang.ebnf` 与 `MODE_SUPPORT.md` 的 `{expr[,width][:format]}` 顺序；修正 `Docs/API_REFERENCE.md`、`test.md`、`reusable-interfaces.md` 的 32 位 int 范围；`tests/Catalog/syntax-catalog.json` 的 DSL 锚点改为 `#411-原文嵌入-dsl-块`；同步 `design.md` 命名参数名。
- H7（WebAPI 端口验收）：新增 Conformance `tests/TestFiles/Conformance/webapi/port_config.old8`，以 `IsNullOrEmpty` + `raw?.ToIntOrNull() is n:int and n >= 1 and n <= 65535` 覆盖 null/空串→8080、1、65535、0/65536/abc 抛错并输出 `WEBAPI_PORT_OK`，三模式通过；既有 `WebApiTemplateEndToEndTests` 5/5 通过，覆盖模板缺失/空环境变量回退、非法端口拒绝与优先级。
- H8（构建与回归验证）：本轮补齐所有修复与测试后重新跑构建、Conformance、默认门禁、性能 strict、Architecture、WebAPI 专项与布局检查，结果见下方最终门禁；无未验证核心修复。
- M1（安全索引三元/字典歧义与 O(n²)）：`ExpressionParser` 仅在完整三元语境消歧，`{ users?[0]: "val" }` 解析为安全索引字典键；`ParserContext` 缓存容器深度避免线性重复扫描。新增 `Parse_SafeIndexDictionaryKey_IsNotTernary`、`safe_index.old8` 的 `fromSafeKey` 断言，通过。
- M2（D5 可见性校验顺序与子表达式遍历）：`StatementParser.ControlFlow` 先校验 `MatchedValue` 再登记绑定，并遍历调用/索引等子表达式；新增 `IfPatternParserTests` 三行（`if x is x:int`、`if Foo(x) and v is x:int`、`if Foo(v is x:int)`）与 `errors/if_pattern_discard_before.old8`，通过。
- M3（??< 非空写回）：`StatementParser.CompoundAssignment` 变量目标仅在 null 分支写回；`compound_assignment.old8` 增加只读 `constKeep ??< 9` 保持 5 的断言，Conformance 三模式通过。
- M4（字符串命名参数）：`CommonStringMethod.ParameterNames` 改为文档参数名（`other`/`prefix`/`suffix`/`sep`/`count`/`maxLength` 等）；VM 普通过实例方法补上命名参数重排 `ReorderVmNamedArguments`；`string_text_methods.old8` 增加 `EqualsIgnoreCase(other:)`、`ContainsIgnoreCase(other:)`、`RemovePrefix(prefix:)`、`RemoveSuffix(suffix:)`、`SubstringBefore(sep:)`、`SubstringAfter(sep:)`、`Indent(count:)`、`Truncate(maxLength:)`，Conformance 三模式通过。
- L1（getter 未实测、GetOrAdd null 键顺序、文档杂项）：getter 断言已加入 `nameof.old8`；`DictSafeMethods` 的 IL 原生/语言字典分支在工厂前拒绝 null 键，并补齐解释器分支（原 `-f` 为 `false:1`、IL/VM 为 `true:0`，修复后三模式均为 `true:0`）；新增 `ReviewFixRegressionTests.L1_GetOrAddNullKey_RejectsBeforeFactory_ThreeModes`（解释器/IL/VM 同一断言）；`Docs/API_REFERENCE.md` 目录改 117 个，`Docs/README.md` 方案一状态改为已完成待复审。说明：`templates/webapi/content/src/main.old8` 保持既有模板实现，本项只补验收用例与前述修复，未改模板。
- 构建：`dotnet build Old8Lang.slnx -c Release --no-restore` 退出 0；本轮完整构建仅有既有 2 条 warning（`CompilerVisitor.ExpressionsAndValues.cs` CS0162、`DocumentFormattingHandlerTests.cs` xUnit2013），最终增量构建 0 warning/0 error。证据：`evidence/review2-build.txt`。
- 最终 Conformance：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-build` 退出 0，1207/1207 通过、跳过 0。证据：`evidence/review2-conformance-release.txt`。
- 最终默认 PR 门禁（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`，run `20261217T042820Z-cde716be`）：退出 0，失败 0。Parser 1250/1250、Conformance 1207/1207、Runtime 323/323、Backends 2710/2712（跳过 2）、Libraries 170/170、LanguageServer 720/720、Integration 459/459。跳过 2 项原因与基线一致：`DeepRecursion_ThrowsStackOverflowException_WhenExecuted` 与 `InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted` 在 64 位测试主机不能安全捕获真实栈溢出。证据：`evidence/review2-default-gate.txt`。
- 最终性能 strict 门禁（`python3 tests/Tools/run_tests.py --profile performance --gate strict`，run `20261217T043137Z-88c86bca`）：退出 0，失败/跳过 0；Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4 通过，Integration 无 Performance 用例（emptyProjects）。证据：`evidence/review2-performance-gate.txt`。
- 专项：Architecture 74/74（`review2-architecture.txt`）、WebApiTemplateEndToEndTests 5/5（`review2-webapi-port-integration.txt`）、Parser 定向 76/76 + `ReviewFixRegressionTests` 1/1（`review2-targeted-regressions.txt`）、`check_layout.py` 通过（`review2-layout.txt`）。
- 本轮门禁中间失败与修正记录（保留证据，不忽略）：默认门禁首跑（`review2-default-gate-first-run-parser.txt`）因 D4 无注解表达式体兼容导致 `Parser_MissingFunctionBodyAndInvalidForHeader_ThrowsSyntaxError` 失败；加入表达式体判定后第二跑（`review2-default-gate-second-run-legacy-arrow-block.txt`）暴露旧 `func f() -> { ... }` 与 `func add:int(...) -> { ... }` 被误判失败（Parser 差分 2 项、VM 生成器 2 项，另有既有 `CompileChurnAcceptanceTests` 并行波动 1 项）。最终解析器同时保留旧 `-> {` / 旧返回注解、支持无注解单标识符表达式体并让缺失函数体的 `-> int` 继续报语法错误，新增 `ExpressionBodyWithoutReturnAnnotation_SingleIdentifier_IsNotLegacyReturnType`；随后全部门禁通过。较早的成功但未包含最终解析器/运行时修复的门禁证据分别以 `-before-d4-identity-fix`、`-before-arrow-block-fix`、`-before-l1-interpreter-fix` 后缀保留。
- 风险（第三轮 N1 修复后更新）：无返回注解的裸大写标识符（如 `-> X`、`-> DEFAULT_PORT`）按表达式体处理，无法与“缺失块体的自定义类型旧返回注解”区分；内置及结构化类型缺体诊断保留；模板端口读取沿用既有实现，以集成与 Conformance 验证为准；其余风险同 A9。

### 第三轮独立复审修复与验证（2026-12-17）

依据 `evidence/codex-agy-review-3.txt` 核实并修复 N1、N2；前两轮证据保留，以下为第三轮新证据。

- N1（无返回注解表达式体大写开头误判）：`FunctionParser.IsLegacyReturnTypeWithoutBlock` 改为先试解析完整类型注解，仅在到达语句/文件边界且确属内置或结构化类型（含 `<`、`?`、`|`、`&`）时按缺失块体的旧返回类型报错；`PrintLine(...)`、`IsNullOrEmpty(...)`、`User(...)`、`Math.Abs(...)`、`DEFAULT_PORT` 等交回表达式体。旧 `-> ReturnType { ... }`、`-> { ... }` 及 `func noBody(x:int) -> int` 等缺体诊断保持。`ExpressionFunctionBodyTests` 增加大写函数/构造/成员/常量解析断言并扩展旧 `Box` 块体断言；`expression_functions.old8` 增加 `UpperDouble`/`CallUpper`/`MakeBox`/`AbsUpper`/`DefaultUpper` 三模式断言。修复前四模式均在 `PrintLine(id + 1)` 报 SYNTAX_ERROR（`review3-repro-before-fix.txt`）；修复后 `-s/-f/-il/-vm` 全通过（`review3-repro-after-fix.txt`、`review3-targeted-regressions.txt`）。
- N2（IL async `and` 右侧 `await` 条件模式绑定作用域）：复现确认 `-f`/`-vm` 通过而 `-il` 报 `变量 'n' 未声明`（`review3-repro-before-fix.txt`）。`AsyncExpressionAwaitLowerer` 对含 `await` 且含绑定模式的条件改走 `LowerPatternAwaitIfStatement`：用 `matched` 标志与按 `and` 项嵌套的 `IfStatement` 逐项求值，使绑定在同一嵌套作用域覆盖后续条件项和真实分支体，并保持 `elif`/`else` 与短路。`if_patterns.old8` 增加 `ok and (await FetchCounted()) is n:int and n == 7`、true/false 计数断言，以及首分支/`elif` 命中、全 false 短路计数断言。修复后三模式输出与计数一致（`review3-repro-after-fix.txt`、`review3-targeted-regressions.txt`）。
- 构建与回归：`dotnet build Old8Lang.slnx -c Release --nologo` 0 warning/0 error（`review3-build.txt`）；Parser 定向 43/43（`review3-targeted-regressions.txt`）；完整 Conformance 1207/1207、跳过 0（`review3-conformance-release.txt`）；`expression_functions.old8`、`if_patterns.old8` 四级验证均通过（`review3-repro-after-fix.txt`、`review3-targeted-regressions.txt`）。
- 最终默认 PR 门禁（run `20261217T055403Z-e2427120`）：退出 0、失败 0；Parser 1254/1254、Conformance 1207/1207、Runtime 323/323、Backends 2710/2712（跳过 2）、Libraries 170/170、LanguageServer 720/720、Integration 459/459。跳过 2 项与基线一致：`DeepRecursion_ThrowsStackOverflowException_WhenExecuted` 与 `InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted` 在 64 位测试主机不能安全捕获真实栈溢出。证据 `evidence/review3-default-gate.txt`。
- 最终性能 strict 门禁（run `20261217T055710Z-d20b2928`）：退出 0、失败/跳过 0；Parser 4、Conformance 9、Runtime 34、Backends 165、Libraries 5、LanguageServer 4 通过，Integration 无 Performance 用例（emptyProjects）。证据 `evidence/review3-performance-gate.txt`。
- 专项与索引：Architecture 74/74（`review3-architecture.txt`）；Conformance 语料变更后刷新 `tests/TestFiles/resource-index.json`，`check_layout.py` 通过（`review3-resource-index-refresh.txt`、`review3-layout.txt`）；索引刷新前门禁记录保留于 `review3-default-gate-before-index-refresh.txt`、`review3-performance-gate-before-index-refresh.txt`。
- 风险：无返回注解的裸大写标识符按表达式体处理，与缺失块体的自定义类型旧返回注解存在语法歧义，D4 解析规则已明确选择表达式体；内置及结构化类型缺体仍报错。临时 N1 复现中的 `MakeUser(...).name` 直访未类型化类字段受既有 IL 限制影响，回归改用方法/判空断言，未修改该既有能力。N2 修复仅影响 IL async 中含 `await` 与条件模式绑定的 if 条件，三模式副作用与分支回归已覆盖；其余风险同第二轮。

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
| A0 | `git status`、`dotnet build Old8Lang.slnx`、`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 干净基线、13 份语料与门禁通过 | 基线 1178/1079/318/2702(跳 2)/170/706/459，全部通过 | 通过 | `evidence/a0-*.txt` |
| A3/M3 + A4/M4 | `-s/-f/-il/-vm` 混合与非法管道、专项测试、`check_layout.py`、默认门禁 | 管道专用实现/语料/目录清除，非法 `|>` 四入口拒绝，混合断言保留 | 四模式非法输入退出 1 + `[SYNTAX_ERROR]`；混合语料三模式退出 0；门禁 1174/1073/318/2699(总 2701,跳 2)/170/706/459 | 通过（退役完成） | `evidence/a3-*.txt`、`evidence/a4-*.txt` |

## 6. 2026-12-16 方案修订记录

按用户说明，将管道明确为可直接删除的预览语法。已同步 spec、design、plan、task、test，取消过渡发布、弃用提示、自动迁移及兼容窗口要求；明确语法实现与测试语法同批清理，链式 API 独立推进。

本次仅修改方案文件，未删除产品实现或测试文件，未运行构建与功能测试。验证为五份文件的差异检查、旧约束残留检查及本地链接检查。

## 7. 赋值写法与函数形式定案

已将五份方案中的空合并和复合赋值统一为 `??< +< -< *< /< %<`。按用户最终决定，具名表达式函数统一为 `func Square(x:int):int -> x * x`：参数列表后标注返回类型，复用现有箭头引出表达式并隐式返回，不新增表达式体箭头符号。已同步 design §3.2、spec 示例、plan、task 和本验收矩阵，移除待讨论内容。

本轮仅修改方案，未改解析器或测试代码，未运行构建与功能测试。验证包含差异格式、旧候选写法残留与本地链接检查。

### Codex 发起的独立复审结论（2026-12-17）

专属 agy 只读复审通过，核验第三轮 N1/N2 修复与门禁证据；报告见 `evidence/codex-agy-review-4.txt`。复审未重新运行测试，自动生成索引与 LSP 改动仅抽样核验。裸大写标识符与缺失块体的自定义简单类型旧注解之间的歧义取舍见上文。
