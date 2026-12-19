# 关键字登记专项盘点

2026-12-17，用户要求补充规范并盘点未正式录入的语法词。检查对象为本地 master 基线 151461bf 上的当前第二阶段工作树。Qoder 同时进行审核修复，本文行号仅对应盘点时快照，定位以方法和代码内容为准。

## 规范与范围

通用规则已写入 AGENTS.md 硬规则 12 与 Docs/DEVELOPMENT_WORKFLOW.md §4.2。本轮只修改规范并记录盘点，不改产品词法或解析实现。统一关键字入口为 Old8Lang.Core/LangParser/LangTokenType.cs 的 KeywordType、LangTokenType，以及 LangToken.cs 的 KeywordSet / KeywordToTokenType。当前未发现独立的上下文关键字登记机制。

用户本次要求取代此前“通过 Identifier 字符串识别上下文词”的实现选择。保留同名兼容约束，需要正式的上下文关键字身份与统一识别机制，不能仅新增 Parser 局部帮助方法包装字符串比较。

## 确认未登记的语法词

下表 7 个不同拼写均未录入 KeywordType，且缺少对应专用 LangTokenType。通过 git show HEAD 对比区分第二阶段新增与既有路径。`function` 不属于合法语法词，见下方“非法拼写诊断”分类。

| 词 | 当前识别方式与位置 | 来源与用途 |
|---|---|---|
| record | StatementParser.Main.cs:349 检查 Identifier + Value；ClassParser.cs:202 重复检查 | 第二阶段新增，记录声明引导 |
| required | ClassParser.cs:649 检查 Identifier + Value，并以前瞻排除若干符号 | 第二阶段新增，成员修饰符 |
| get | ClassParser.cs:1014 检查 Identifier 及字符串模式，1024/1043 字符串分支 | 第二阶段新增，属性访问器 |
| set | ClassParser.cs:1014 字符串模式，后续以字符串区分访问器 | 第二阶段新增，属性访问器 |
| init | ClassParser.cs:1014/1058 字符串识别访问器 | 第二阶段新增的访问器用途。旧构造方法同名用途另见下表 |
| nameof | PrimaryParser.Main.cs:34 检查 Identifier + Value；PrimaryParser.NameOf.cs:15 扫描同名函数以决定是否启用语法 | 基线已有，名字表达式，含用户同名函数兼容 |
| dsl | PrimaryParser.Main.cs:26 检查 Identifier + Value；LangToken.cs:322 在原文块扫描分支显式发出 Identifier 类型的 dsl | 基线已有，原文 DSL 语法，需连同 RawDslRegionScanner 的词法边界统一考虑 |

## 已登记却仍有字符串识别的分支

| 词 | 位置 | 判断 |
|---|---|---|
| from | StatementParser.ImportAndNative.cs:158 的 Identifier + Value 属性模式 | KeywordType.From / LangTokenType.From 已存在。此处分支仍绕过关键字身份，需要核对选择导入实际 Token 流，不能重复登记同一单词 |

## 非法拼写诊断（不登记为关键字）

| 词 | 位置 | 判断 |
|---|---|---|
| function | ClassParser.cs:683 检查 Identifier 拼写 + 后继 Identifier 并抛错提示改用 func | 类成员错误拼写的诊断拦截，不是有效语法分派，不登记 ContextualKeywordType/补全/高亮；类型注解中的 function 仍是既有类型名，普通变量/参数/函数同名绑定保持兼容 |

## 需要区分的名称与协议

这些命中不能直接判定为漏登记关键字，也不能一律改为全局保留词。

| 名称 | 位置与用途 | 后续判断 |
|---|---|---|
| value | ClassParser.cs:974 创建访问器隐式 LangId | 是隐式参数绑定，未发现通过比较 value 来引导语法。当前 Grammar 将其列为上下文关键字，需使文档分类与实际绑定契约一致 |
| init / constructor | FunctionParser.cs:58/110 判断方法 IdName；ClassParser.cs:390 对 record 构造成员作处理 | 既有构造协议名称。init 的新增访问器用途必须登记，构造协议需保留既有语义 |
| _eq | ClassParser.cs:392 判断成员名称 | record 特殊成员冲突检查，属于协议名称 |
| _ | Assignment、PatternMatching、BlockStatements 等解析器多处比较 | 既有独立弃元约定，需保留既定语义。此次未将符号约定视为新增英文关键字 |
| lock / const | LangParser.cs:371/376 只用于 SyntaxFeatureHints 预扫描 | 注释明确为普通调用名与类型注解标识符，此处不是关键字分派。const 的注解表示另按既有类型规范处理 |
| int / string / function 等类型名 | FunctionParser.cs:410 的 IsBuiltInTypeName | 旧返回注解与表达式体消歧的类型名集合。与类内 function 误写诊断分支应区分，function 类型名用途保持不变 |
| cdecl / stdcall / winapi | StatementParser.SpecialStatements.cs:341/412/497 的字符串模式 | native 调用约定选项，存在重复词表。若作为语法词继续支持，应纳入统一语法词身份；若为名称参数，则应明确统一选项解析契约 |

## 检查方法与局限

- 对 Old8Lang.Syntax/LangParser 下全部 C# 源码检索 Token.Value 比较、字符串模式、属性模式、IdName 比较及字符串词表，再人工核对语义，排除诊断文本、普通名字读取及数值字面量解析。
- 对照 KeywordType、LangTokenType 和 LangTokenizer 的映射，并用 git show HEAD 对比来源。with、let、where、params、async 等已有正式登记，不列为漏项。
- 检查了 DSL 词法特殊分支以及编辑器 Enum.GetNames<KeywordType>() 消费入口。未登记的上下文词无法自动进入这些枚举派生词表，具体补全与重命名行为须在实现迁移后测试。
- 本次为源码审计，未运行产品测试，未宣称已完成关键字迁移或行为兼容验证。扫描覆盖上述目录，运行时 API 名称分派不属于本次关键字盘点。
- 用户后续明确修正分类：`function` 仅用于拒绝类成员误写并提示改用 `func`，不作为上下文关键字登记；合法语法词登记要求不把非法拼写诊断视为关键字，也不因诊断例外扩展有效语法。

## 后续修复验收

用户已在本次盘点后明确授权由原 Qoder 统一迁移手工匹配的关键字，并将迁移与第二阶段审核修复一同交 agy 复审。上文“本轮只修改规范”的表述描述盘点时状态，当前执行范围已包含下述实现工作。

### init 同名用途专项

- 先核对既有类初始化方法的显式 `func init(...)`、省略 func 的 `init(...) { ... }`、默认参数、泛型、继承及三后端构造调用路径，记录实际支持边界。
- 属性块内的 `init;` / `init { ... }` 是初始化访问器，类成员声明中的 init 方法是既有构造协议，普通标识符位置保留既有名字绑定。统一关键字身份不能把这三类位置合并为同一种语义。
- 覆盖同一类同时声明 init 方法与 init 访问器、构造器向 init-only 属性赋值、对象初始化器写入、初始化完成后的非法写入，以及普通变量/成员/函数同名场景。
- 不重命名或退役既有 init 方法，不擅自改变 constructor 别名的已支持行为。无法由现有规范和实测确定的产品歧义交 Codex 决策。

- 先建立并复用正式保留词与上下文词登记机制，再迁移上述 7 个合法上下文词及 from 分支；function 仅在诊断层保留错误拼写检查。保持同名标识符兼容及已有 Token 数值。
- 补词法身份、词边界、字符串/注释隔离、同名变量/成员/函数、位置诊断、Parser 差分、三后端及编辑器回归。
- 规范落地和实现迁移结果须记入 test.md，独立复审须核查本表每一项的处置证据。

## 迁移落地结果（2026-12-17，覆盖上文盘点时状态）

- **统一登记**：新增 `Old8Lang.Core/LangParser/ContextualKeywordRegistry.cs`，Token 仍保持 `LangTokenType.Identifier` 并携带 `LangToken.ContextualKeyword`。`ContextualKeywordType` 固定身份为 `Record=0`、`Required=1`、`Get=2`、`Set=3`、`Init=4`、`Nameof=5`、`Dsl=6`、保留空位 7、`Cdecl=8`、`StdCall=9`、`WinApi=10`；删除曾新增的 `Function` 身份时未移动其他固定值，`LangTokenType` 数值未改动。
- **合法词迁移**：上文 7 个语法上下文词 `record/required/get/set/init/nameof/dsl` 与 3 个调用约定选项 `cdecl/stdcall/winapi` 共 10 个登记身份已由 Token 身份分派；调用约定大小写不敏感并保留源码拼写。`from` 选择导入统一使用既有 `LangTokenType.From`，不再按 Identifier 字符串分支。
- **function 边界**：`function` 不在 `ContextualKeywordRegistry`、补全或高亮集合中；仅 `ClassParser` 在类成员声明位置对误写 `function` 做诊断拦截并提示改用 `func`，不作为有效语法分派。`func apply(cb:function) -> void {}` 的类型名用途及普通同名变量/参数/函数绑定保持可用。
- **init 冻结**：`func init(...)`、省略 func 的 `init(...)` 与 `constructor` 既有构造协议不重命名；属性块内 `get/set/init` 访问器按位置识别；同一类可同时声明 `init` 构造方法与 `init` 访问器；普通同名绑定保持。`value` 仍是访问器隐式参数绑定，不登记为关键字。
- **编辑器与文档**：`CompletionHandler` 从 Registry 派生补全；`SemanticTokensHandler` 移除 `Function` 分支；Grammar/EBNF/MODE_SUPPORT/API_REFERENCE/CHANGELOG 已同步 10 个登记身份、`from`、`function` 诊断边界与 `value` 非关键字说明。
- **回归坐标**：`tests/Old8Lang.Tests.Parser/Lexing/ContextualKeywordRegistryTests.cs`（24 项，含身份/大小写/字符串注释隔离/同名声明/`function` 类型名与误写诊断/普通与抽象方法 `=>` 拒绝/`from` Token）；`Stage2SyntaxTests`（含 `required` 非法位置、命名后展开拒绝、既有 `->` 表达式体）；`Stage2ReviewRegressionTests`（7 项，三模式 init 双用途/同名绑定/重复元组 last-wins/时间/required）；`ContextualKeywordLanguageServerTests`（3 项，补全/语义 token/rename）；`VMBytecodeSerializationTests|BytecodeFileTests|TokenEnumCompatibilityTests`（68 项）。实测命令与结果见 `test.md` §14。


## 用户最新分类决定（覆盖此前全部上下文迁移结论）

`record`、`required` 必须正式录入保留关键字及专用 Token，不能使用 Identifier 加上下文身份，也不能继续承诺这两词的普通同名标识符兼容。此项为用户明确决定。其余上下文词、init 旧构造协议、function 类型名与错误提示继续按 design.md 最新逐词表执行。当前产品实现与测试尚需 Qoder 迁移及 agy 复审，本表之前的“迁移完成”仅代表旧分类方案的历史检查点。


## 保留字迁移当前状态（覆盖旧上下文方案记录）

Qoder 已完成 record/required 保留字迁移并停写。Codex 核对 KeywordType、LangTokenType 已有 Record/Required，Registry 不再登记两词。Token 数值追加为 134/135，其余既有编号保留。其余 8 个上下文身份和 init 构造/访问器共存维持，function 仅诊断及类型名。具体受影响旧语料、三端与 LSP 测试及门禁见 test.md §15。门禁实物 20261217T145311Z-f57c6fe9 核对为 6954 通过、2 跳过、0 失败。首次门禁 CompileChurn 偶发失败经单独及全量重跑通过，仍需复审核查。

init 核心共存回归已通过，但旧默认参数、继承基类调用与 constructor 别名边界的完整基线研究仍待独立复审核实。本文表示当前实现与测试状态，尚不等同通过独立复审。


## 复审 3 修复检查点

Qoder 已报告完成 VM init-only 真实构造生命周期守卫、IL record/init 默认与命名参数绑定、错误传播、LSP 基于 AST/声明区间分类与 nameof 作用域等修复。专项回归和 init 双用途/继承组合见 test.md §16。Codex 核对门禁实物 20261217T153032Z-73fb78e4 为 6969 通过、2 跳过、0 失败。record/required 保留字及其他上下文兼容决定不变。此状态仍待 agy 新一轮独立复审，不能代替验收结论。
