# 方案一实施独立只读复审报告

**复审基线**：HEAD `5bff7562` + 当前未提交工作区变更（仅只读核对，未修改/创建文件，未执行构建或测试）
**复审对象**：[spec.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/spec.md)、[design.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/design.md)、[plan.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/plan.md)、[task.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/task.md)、[test.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/test.md)、[reusable-interfaces.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/reusable-interfaces.md) 及对应源码、测试、目录与证据文件。

---

## 结论：**不通过**

管道直接退役（A3/M3 + A4/M4）、`LangTokenType` 枚举序号兼容、惰性/异步链式 API（A1/M1 + A2/M2）及大部分 D1–D11 实施整体完成度高，门禁证据真实可核验；但存在 **6 项阻断问题**（含 4 处真实解析/运行时语义缺陷、1 处多文件权威文档与实现直接矛盾、1 处方案明确要求但未落地的端到端验收用例），需修复并补测后方可放行。

---

## 阻断问题

### 1. D2 安全索引在三元真分支内被误判为内层三元导致语法错误
- **位置**：[ExpressionParser.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs#L184-L241)、[ExpressionParser.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs#L501-L515)
- **原因**：`ClassifyQuestionLeftBracket()` 仅检查与 `?[` 匹配的 `]` 之后的下一个 token 是否为 `:`（第 218–223 行），未区分该 `:` 属于当前表达式还是外层三元分支/字典键/switch 分支。对于常见表达式 `flag ? users?[0] : defaultUser`：
  1. 外层 `ParseTernaryExpression` 进入真分支解析 `users?[0]`；
  2. `ClassifyQuestionLeftBracket()` 看到 `]` 后是外层三元的 `:`，返回 `QuestionLeftBracketRole.FullTernary`；
  3. `ParsePostfix` 退出，内层 `ParseTernaryExpression` 将 `users?[0] : defaultUser` 误解析为 `users ? [0] : defaultUser`，外层三元随即因缺少 `:` 报 `SYNTAX_ERROR`。

### 2. D4 无返回注解的表达式体函数返回单标识符时被旧箭头返回类型分支劫持
- **位置**：[FunctionParser.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs#L110-L166) 及 `TryParseLegacyArrowReturnType`
- **原因**：当具名函数未写后置 `:ReturnType`（如 `func Identity(x) -> x`）时，先进入 `TryParseLegacyArrowReturnType`。该方法的 `isBoundary` 将 `EndOfFile`、`RightBrace`、`Func`、`Class`、`Identifier + Assignment/Colon` 等常见后续语句起首都视为旧返回类型边界：
  - 若下一行是 `y <- Identity(1)` 或另一个 `func` 或文件结尾，`-> x` 会被误判为返回类型 `x`，随后解析块体 `{` 报语法错误；
  - 若在类体末尾（后接 `}`），`isDeclarationOnly`（第 160 行）会变为 `true`，静默变成无函数体的声明方法。

### 3. D5 条件模式类型匹配存在三模式语义不一致
- **位置**：[IfPatternRuntime.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Runtime/Runtime/IfPatternRuntime.cs#L88-L95)
- **原因**：
  1. 第 88 行 `case "list": return raw is ListLangValue or List<object?> or IList;`：在 .NET 中数组 `object?[]` 实现了 `IList`，导致 IL/VM 模式下数组匹配 `x:list` 返回 `true`，而解释模式下 `ArrayLangValue` 不实现 `IList` 返回 `false`。
  2. 第 94–95 行 VM 对象的 `BytecodeObjectInstance` 仅比对 `vmObject.ClassName == typeName`，未检查父类继承链或接口；而解释模式（第 98 行 `CheckIsInstance`）与 IL 模式（第 104–113 行遍历 `BaseType` 与 `GetInterfaces()`）均支持父类与接口匹配。

### 4. D7 `nameof` 在类同时有父类和 Mixin/Interface 时提前返回
- **位置**：[NameOfResolver.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Runtime/Runtime/NameOfResolver.cs#L115-L135)
- **原因**：第 119 行在找到父类后直接 `return TypeTemplateHasMember(manager, parent, memberName, ref memberOwner);`。若类同时 `extends` 父类并混入 `mixin` 或实现 `interface`，且查询成员来自 mixin/interface 而非父类，会直接返回 `false` 并误报 `NAME_ERROR`。应改为命中时才 `return true`。

### 5. 权威文档与目录存在多处与实现/设计直接相反的错误
- **位置与原因**：
  1. **安全索引语义写反**：[Docs/MODE_SUPPORT.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/MODE_SUPPORT.md#L56) 与 [Docs/CHANGELOG.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/CHANGELOG.md#L16) 均写称「键/索引缺失或接收者为 null 时返回 null 而不抛错」，与 [design.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/design.md#L129) 及 [safe_index.old8](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/tests/TestFiles/Conformance/safe_index.old8#L32-L38)（非空接收者缺键/越界沿用原报错）直接矛盾。
  2. **插值对齐与格式顺序写反**：[Docs/Old8Lang.ebnf](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/Old8Lang.ebnf#L436)（`( ":" formatSpec )? ( "," [ "-" ] INT )?`）与 [Docs/MODE_SUPPORT.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/MODE_SUPPORT.md#L85)（`{expr[:format][,width]}`）顺序颠倒，实际语法与实现为 `{expr[,width][:format]}`。
  3. **整数安全转换位宽写错**：[Docs/API_REFERENCE.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/API_REFERENCE.md#L402)、[test.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/test.md#L74) 与 [reusable-interfaces.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/reusable-interfaces.md#L42) 均写为「16 位 int 范围」，而 [CommonTextRuntime.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Runtime/Runtime/CommonTextRuntime.cs#L31) 实际为 32 位 `int.TryParse`。
  4. **DSL 目录锚点失效**：[Docs/Old8Lang_Grammar.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/Old8Lang_Grammar.md) 删除 4.11 管道后将 DSL 节号前移为 `4.11`，但 [tests/Catalog/syntax-catalog.json](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/tests/Catalog/syntax-catalog.json#L2182) 仍指向悬空锚点 `Docs/Old8Lang_Grammar.md#412-原文嵌入-dsl-块`（违背 `design.md:112`「检查后续 DSL 锚点」要求）。

### 6. 缺少方案明确要求的 WebAPI 端口端到端验收用例
- **位置**：[spec.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/spec.md#L80-L95)、[plan.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/plan.md#L18)、[test.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-16-管道退役与第一阶段开发体验/test.md#L156)
- **原因**：方案要求以 `IsNullOrEmpty(raw)` + `raw?.ToIntOrNull() is n:int and n >= 1 and n <= 65535` 覆盖 WebAPI 端口输入（缺失、空串、0、1、65535、65536、abc），并在 A8「随后跑配置集成例」验收；检索整个 `tests/` 未发现对应测试文件或断言，`test.md §1` 亦无该场景实测记录。

---

## 非阻断建议

1. **D5 条件模式 AST 子节点遍历不完整**（[StatementParser.ControlFlow.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Syntax/LangParser/Parsers/StatementParser.ControlFlow.cs#L273-L324)）：`EnumerateChildExpressions` 仅遍历 `Operation` 与 `TernaryExpression`，未覆盖 `CallExpression`、`FunctionCallExpression`、`IndexExpression`、`ArraySyntax` 等子节点，导致 `if Foo(x) and v is x:int` 或 `if Foo(v is x:int)` 可绕过解析期可见性/位置校验；另外第 273–278 行应先校验 `pattern.MatchedValue` 再将绑定名加入 `bound`。
2. **D9 字符串实例方法命名参数名与文档不一致**（[CommonStringMethod.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Runtime/InstanceMethods/Implementations/String/CommonStringMethod.cs#L49-L54)）：所有单字符串参数方法统一声明形参名为 `"value"`，单整数参数方法统一为 `"count"`，而 `design.md §3.6` 与 `Docs/API_REFERENCE.md` 文档名为 `other`、`part`、`prefix`、`suffix`、`separator`、`maxLength`，按文档名传命名参数时会报错。
3. **D7 测试盲区：未实际断言 `nameof` 不触发 getter**（[nameof.old8](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/tests/TestFiles/Conformance/nameof.old8#L9-L12)）：文件内定义了打印 `"GETTER_CALLED"` 的 `get Name()`，但后续断言（第 34–46 行）只测了 `User.name`/`u.name`，未调用 `nameof(User.Name)` 或 `nameof(u.Name)`。
4. **D10 `GetOrAddIl` 回退分支作用域**（[DictSafeMethods.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Runtime/InstanceMethods/Implementations/Dictionary/DictSafeMethods.cs#L276)）：`factory.Run(new VariateManager(), [])` 使用空管理器；当前 `dict_safe_ops.old8` 仅测了顶层函数，建议补充捕获局部变量的闭包作为 `GetOrAdd` 工厂的三模式用例。
5. **D11 多行原始字符串闭合定界符行尾限制**（[LangToken.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Core/LangParser/LangToken.cs#L373-L386)）：闭合 `"""` 所在行后仅允许空白，符合 `design.md`「首尾定界符独立一行」，但在 `PrintLine("""\n...\n""")` 或数组字面量元素中需将 `)` / `,` 放到下一行，建议在语法文档中显式提示。
6. **文档小修与杂项清理**：
   - [Docs/API_REFERENCE.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/API_REFERENCE.md#L22) 目录文字仍写 `115 个`（锚点与标题已为 `117 个`）；
   - [Docs/MODE_SUPPORT.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/MODE_SUPPORT.md#L87) 将 `nameof` 简述为「解析期取名字文本」，建议补充说明解释模式未知符号在执行期报 `NAME_ERROR`、IL/VM 在编译期报错；
   - [Docs/README.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Docs/README.md#L60) 方案一状态仍为「实施中」；
   - [old8lang.tmLanguage.json](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/vscode-old8lang/syntaxes/old8lang.tmLanguage.json#L327-L331) 已正确移除 `|>` 并保留 `??`/`?.`，可顺手补入 `??<`、`+<` 等新运算符与 `nameof` 高亮；
   - `changes/2026-12-16-管道退役与第一阶段开发体验/evidence/agy-review-1.md` 为 0 字节未跟踪文件，合入前应清理。

---

## 已核对项

| 核对维度 | 结果 | 依据 |
|---|---|---|
| **A0 基线与范围审计** | 通过 | HEAD 为 `5bff7562`，变更集中在方案一涉及的 Core/Syntax/Runtime/三后端/LSP/测试/目录/文档；`CompileChurnAcceptanceTests` 间歇失败已在 [changes/Todo.md](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/Todo.md#L175-L177) 既有登记。 |
| **A3/M3 + A4/M4 管道直接退役与 13 份语料** | 通过 | 8 份管道专用 `.old8` 及对应 2 份差分记录已删除，5 份混合语料（三端 `t16_builtin_shadow.old8`、两后端 `lazy_late_binding_r2.old8`）已改为普通调用且保留原断言；`git grep` 与 `rg` 扫描 `.old8` 及代码均无 `\|>`、`PipelineExpression`、`PipelineCallLowering`、`LangTokenType.Pipeline`、`SYN-OP-009` 残留；无过渡期/弃用兼容层。 |
| **遗留字节码 token 编号兼容** | 通过 | [LangTokenType.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Core/LangParser/LangTokenType.cs#L46-L48) 保留槽位 8 为 `ReservedToken`，新增 token 均追加在 `NullIdentityCheck`（124）之后，并由 [TokenEnumCompatibilityTests.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/tests/Old8Lang.Tests.Backends/VirtualMachine/BytecodeSerialization/TokenEnumCompatibilityTests.cs) 锁定锚点。 |
| **A1/M1 + A2/M2 同步/异步链式 API** | 通过 | `LazySequenceCatalog`（9 操作 + `AsLazy`）与 `AsyncSequenceCatalog`（5 操作 + `AsAsync`）统一签名；实例方法与旧全局函数并存，命名参数保序由 `IIlNamedArgumentSourceOrderInstanceMethod` 支持；同步/异步误差用例与 LSP `SequenceEditorSupport` 均已落盘。 |
| **A5/D1+D3 复合赋值与目标求值** | 通过 | [StatementParser.CompoundAssignment.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Syntax/LangParser/Parsers/StatementParser.CompoundAssignment.cs) 将接收者/键/旧值存入临时变量实现单次求值与异步 `await` 挂起保存；拒绝 `_`、切片、`?.`、`?[` 与多级索引；[compound_assignment.old8](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/tests/TestFiles/Conformance/compound_assignment.old8) 覆盖单次求值、异常不写回、只读目标、重载、列表别名与异步挂起。 |
| **A5/D2 安全索引** | 未通过（见阻断 #1） | 单值/负索引/越界/缺键/旧 `flag?[1]:[2]` 已覆盖，但三元真分支 `flag ? arr?[0] : fallback` 存在解析缺陷。 |
| **A6/D4 表达式函数体与 `:类型`** | 未通过（见阻断 #2） | 带 `:类型` 的表达式体、块体、void、扩展方法、旧写法兼容与重复注解已覆盖，但无返回注解的单标识符表达式体被旧箭头分支劫持。 |
| **A6/D5 条件模式绑定** | 未通过（见阻断 #3） | 解析期主路径与 Conformance/LSP 测试已落地，但运行时 `list` 与 VM 继承匹配存在跨模式不一致。 |
| **A6/D7 `nameof`** | 未通过（见阻断 #4） | 上下文语法、用户同名函数冲突回退及基础点链已实现，但同时存在父类与 mixin/interface 时查找提前返回。 |
| **A7/D6 + A8/D8–D10 + A9/D11** | 基本通过（文档见阻断 #5） | `CommonTextRuntime`、`CommonStringMethod`、`CommonStringNullCheckFunction`、`DictSafeMethods`、原始字符串与 DSL 原文路径实现与测试齐备；文档位宽/格式顺序/安全索引描述有误。 |
| **测试证据真实性** | 通过 | 核查 `evidence/a9-default-gate.txt`（run `20261217T031124Z-e79675d2`，7 项目全绿，仅 2 项既有栈溢出跳过）、`evidence/a9-performance-gate.txt`（run `20261217T031432Z-8a922d15`，全绿）及 `d5`/`d7` 独立日志，数字与 `test.md` 记载一致，无伪造迹象。 |
