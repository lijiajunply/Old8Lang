# 空值合并与安全成员访问：设计

## 边界与实现方向

Syntax 负责表达式和解析；Core 负责必要的词法调整；Runtime 负责共享类型推断；解释器、IL、VM 各自实现执行，后端不互相引用。新增 AST 节点时按项目流程重生成 Visitor。先审计 VM 的现有 `??` 编译与执行路径，不能根据搜索结果推断不支持。

`??` 使用现有 `Operation` 与短路分支的可行性先验证：左值保存一次，非 null 路径直接使用，null 路径才执行右侧；各控制流汇合时检查 VM 栈平衡及 IL 栈类型。基线明确现有左结合和拟议右结合在解析树、类型、嵌套表达式及错误诊断上的差别，再决定是否保留当前行为。

`?.` 保留每次安全访问的边界，避免重复求值或错误地让整个后续链短路。方法调用须将实参放入非空分支，且沿用现有接收者绑定和异常处理。优先复用现有调用／访问结构；是否引入专用 AST 节点、临时槽或字节码分支由代码审计决定，不预设指令变更。检查调试求值、LSP、高亮、序列化及异步状态机路径。

## 待定事项

1. `??` 结合性：以已有左结合为兼容基线；比较拟议右结合后记录最终决定和迁移影响。
2. 类型合并：确认值类型、引用类型、可空类型、动态值及混合类型能否在 IL 表示；无法表示时定义一致且可定位的诊断。
3. `?.` 的 void 调用及语句位置：核实现有 AST、调用和运行时值模型后定案。
4. `a?.b.c`、`a?.b()`、括号及连续调用的精确分组，用正反例固定；确定空值传播范围及赋值位置拒绝方式。
5. 词法与 `? :`、可空类型后缀、浮点及成员访问冲突；源位置和错误恢复。

## P0 静态审计结论（实现前基线，2026-12-07）

代码位置与静态审计结论（实现前基线；本节来自代码阅读，尚未运行测试）：

| 环节 | `??` | `?.` |
|---|---|---|
| 词法 | `LangToken.cs:554-561` 产出 `NullishCoalescing`；单 `?` 为 `Question`（三元与 `int?` 注解共用） | 无专用 token；`?` 与 `.` 分开 |
| 解析 | `ExpressionParser.ParseNullishCoalescing` 用 `while` 支持链式、**左结合**；右操作数只解析到 `ParseBinaryExpression`，`a ?? b && c` 无法解析，与 EBNF 的 `logicalExpression` 不符 | 无 |
| 解释器 | `VisitOperation` 在**求值右侧之后**才判断 `??`（`InterpreterVisitor.Expressions.cs:515-527`），右侧副作用/异常不会短路，需修 | 无 |
| IL | `NullishCoalescingILHelper` 用 `dup/ldnull/ceq/brtrue`；值类型只编译左侧；返回 `leftType` 且不转换右侧，混合类型可能栈类型不一致 | 无 |
| VM | `BytecodeVisitor.VisitOperation` 未处理 `NullishCoalescing`，落入 `default` 发 `Nop`，左右值都留在栈上，功能缺失 | 无 |
| 类型推断 | `??` 返回 `leftType ?? rightType`（`TypeInferenceVisitor.ExpressionsAndValues.cs:668-673`） | 无 |
| 调试/LSP | `DebugExpressionEvaluator` 与 `SemanticAnalyzer` 已有 `??` 分支，需补 `?.` | 无 |

VM 的 `OpCode.Equal` 会走语言比较慢路径（`VirtualMachine.Helpers.Comparison.cs:57+`），可能触发用户 `_eq` 重载；**null 判断不能用 Equal**。VM 栈值已有身份判定 `VmValue.IsNull`（`VmValueKind.Null`），可新增专用 `IsNull` 指令实现语言 null 判定。

## 语义决策（P1/P2 依据）

1. **`??` 结合性**：保留现有**左结合**（兼容基线）；链式 `a ?? b ?? c` 的左/右结合在值语义上等价（首个非空值），保持现状并把 EBNF 修正为 `( "??" logicalExpression )*` 以反映实际解析。
2. **`??` 优先级**：位于逻辑表达式之后、三元之前；右侧改为解析完整 `ParseBoolOpera()`，使 `a ?? b && c` = `a ?? (b && c)`，与文档优先级一致。
3. **`??` 短路**：左侧只求值一次；仅当左侧是语言 null（解释器 `null`/`NullLangValue`、IL CLR null、VM `VmValueKind.Null` 或 `NullLangValue` 对象）时才求值右侧，右侧只求值一次。
4. **`?.`**：新增 token `QuestionDot`（`?` 后紧跟 `.` 时合并；`int?` 等后缀后不跟 `.`，不受影响），复用 `Operation` 节点（`Opera = QuestionDot`，右操作数与 `.` 相同：`LangId`/`Instance`/`ClassMemberId`）。语义：接收者求值一次；为语言 null 时结果为 null 且不求值参数；否则执行与普通 `.` 相同的访问/调用，缺失成员与成员自身异常照常抛出。只保护紧邻访问：`a?.b.c` = `(a?.b).c`，`a?.b?.c` 每段分别保护。
5. **null 判定口径**：解释器 `null`/`NullLangValue`；IL 用 `ldnull+ceq`（CLR 引用身份，不涉及重载）；VM 新增 `IsNull` 指令，按 `VmValue.IsNull || ObjectRef is NullLangValue` 判定，**不经过 `Equal`/`_eq`**。`?.` 同一口径。
6. **void**：`VoidLangValue` 不是 null，`??` 不回退；`?.` 对 void 结果继续执行普通访问并按普通规则报错（与 `.` 一致）。IL 中 void 以无栈值表示，`??` 操作数出现 void 时不能 box，直接报编译错误；类型推断将 void 结果原样返回，供上层语句按 void 处理。
7. **类型合并**：IL 中 `??` 结果类型：非可空值类型左侧→左侧类型（右侧不可达）；**可空值类型（`Nullable<T>`）左侧先装箱再判空，结果按 `object`**（装箱后的无值可空类型是 null 引用，`int?` 注解在 IL 槽位本就下沉为 `object`，见 `ClrTypeLowering.ToClrType`，但 CLR 互操作仍可能出现真实 `Nullable<T>`）；两侧同型→该类型；右侧可赋值给左侧引用类型→左侧类型；否则→`object`（值类型右侧先装箱）。`?.` 成员/方法返回值为值类型时结果按 `object`（null 分支无法用非可空值类型表示）；引用类型保留精确类型。类型推断与 IL 发射必须使用同一规则。
8. **不支持**：安全索引 `a?[i]`、安全赋值目标、自动建对象；均按普通语法/普通访问处理或报既有错误。

任何用户可见语义变更先更新规格和兼容说明；验证后才更新公开支持状态。

## 落地状态（2026-12-07）

决策 1–8 已全部落地：`??` 见 test.md 的 P1 小节，`?.` 见 P2 小节。实现位置：`Old8Lang.Runtime/TypeSystem/NullishCoalescingTypeRules.cs`、`Old8Lang.Runtime/TypeSystem/SafeMemberAccessTypeRules.cs`、`Old8Lang.Compiler/OperationHelpers/SafeMemberAccessILHelper.cs`、`OpCode.IsNull`（VM），其余为各后端的 `VisitOperation`/`ParseDotExpr` 改动。支持状态已按实测更新到 `Docs/MODE_SUPPORT.md`。
