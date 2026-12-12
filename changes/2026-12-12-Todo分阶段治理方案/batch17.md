# 批次 17：异常绑定、错误对象表面、枚举语义与 IL 语句/OOP 缺口

状态：已完成（四代理并行移植后三模式复测通过，待本地提交）。基线 HEAD `64db35c5`（批次 16 提交后），四代理并行（exceptions / error-surface / enums / il-oop）。

## 0. 基线与契约（当前版本实测，探针在 `/tmp/b17/`）

| 项 | 基线下现象 | 裁决 / 目标 |
|---|---|---|
| `throw null` 绑定 | `-f` `e == null` 为 false（包装成错误值）；IL/VM 为 true | 保留抛出原值：三模式 `e == null` 为 true |
| 裸 `catch` 的 `exception` | `-f` 可用；IL 编译期「变量 'exception' 未声明」；VM 运行期 `NAME_ERROR` | 与命名绑定同值，三模式可用，名称保持 `exception` |
| 抛出集合的索引 | `-f` `e[0]` 抛 `INVALID_OPERATION_ERROR`（绑定包装值）；IL/VM 返回元素 | 保留原值，三模式索引返回元素，`ToStr()` 保持集合形态 |
| `typeof(e)`（运行时错误） | `-f`/`-vm` `ZeroDivisionError`；IL `ExceptionWrapper` | 三模式语言错误类型名（如 `ZeroDivisionError`） |
| `e.Message` / `e.ErrorCode`（运行时错误） | `-f` Message 带 `[CODE]` 前缀与颜色；IL Message 为宿主英文、ErrorCode 空；VM Message 裸文本、ErrorCode 正确 | 语言错误对象：Message 为裸消息、ErrorCode 为码；三模式一致 |
| 抛出字符串的 `.Message` | `-f` 返回包装消息；IL 成员缺失；VM `ATTRIBUTE_ERROR` | 保留原值后统一 `ATTRIBUTE_ERROR`（字符串不是错误对象） |
| 错误值 `ToStr()` | `-f` 裸消息；VM 带 `Old8Lang.Error.TypeError:` 类名前缀 | 三模式均为裸消息 |
| 枚举 `as string` | `-f` 成员名 `Green`；IL/VM 数值 `20` | 三模式成员名；`ToStr()` 仍为数值 |
| IL `switch` 枚举标签 | `-f`/`-vm` 命中；`-il` 落 default | IL 按成员值匹配 |
| 缺失枚举成员 | `-f` NAME_ERROR；IL 编译期 `INVALID_OPERATION_ERROR`；VM NAME_ERROR（消息带类名前缀） | 三模式 `NAME_ERROR`，消息「名称 'Color.Yellow' 未定义」 |
| 跨枚举相等/排序 | `-f` `==` false、`<` `INVALID_OPERATION_ERROR`；IL `==` true、`<` false；VM 正确 | 三模式 `==` false、`<` `INVALID_OPERATION_ERROR` |
| 枚举成员常量表达式 | `-f` `1+2` 得 3；IL/VM 解析期「必须是整数常量」 | 三模式求值 |
| for-in 解构 | `-f`/`-vm` `total=14`；IL 编译期变量未声明 | IL 支持 `for a, b in pairs` |
| `() -> void {}` lambda | `-f` 可执行；IL 编译期「变量 'void' 未声明」；VM `NAME_ERROR` | 三模式可定义并调用 |
| `spawn(对象方法)` | `-f` 可调用；IL「类型 C 没有属性 work」；VM `ATTRIBUTE_ERROR` | 三模式支持绑定方法入口 |
| 接口方法缺失时调用 | `-f` 静默返回空值；IL 无效程序；VM `METHOD_NOT_FOUND_ERROR` | 三模式 `METHOD_NOT_FOUND_ERROR` |
| 泛型显式实参与类型参数不匹配 | `-f`/`-vm` `TYPE_ERROR`；IL 无效 IL 验证失败 | IL 编译期语言级 `TYPE_ERROR` |

## 1. 代理结果

四个代理在独立 worktree 上并行改，主线逐项移植并重新实测。

### 1.1 exceptions（异常绑定）

- `throw` 一律保留原值：解释器不再把非错误值包装成错误值（`AnyLangValue.cs`），`throw null` 的绑定就是 `null`，抛出集合的绑定就是原集合，索引与 `ToStr()` 都按原值走。
- 裸 `catch` 隐式绑定名 `exception`：IL 在 `CompilerVisitor.Statements*.cs` 里按命名 catch 的同一路径声明局部并写入异常对象，VM 在同一作用域登记 `exception`；解释器行为不变。
- 运行时错误的 `typeof(e)`：解释器返回语言错误类型名（`ZeroDivisionError` 等）；IL 的 `ExceptionWrapper` 不再把宿主异常泄漏给 `type()`/`typeof()`。
- `e.Message` / `e.ErrorCode`：语言错误对象统一为「Message 裸消息、ErrorCode 错误码」，IL 不再给宿主英文消息，VM 不再带 `Old8Lang.Error.TypeError:` 前缀。
- 回归修复：抛出字符串的 `.Message` 三模式统一 `ATTRIBUTE_ERROR`（字符串不是错误对象，不再返回包装消息）。

### 1.2 error-surface（错误值显示与 VM 格式化）

- 错误值 `ToStr()` 三模式均为裸消息（`BytecodeVisitor.Values.cs`、`VMValueFormatter.cs`）。
- VM 的 `type()`/`TypeOf()` 对齐语言类型名；错误对象反射解包按语言错误类型处理。

### 1.3 enums（枚举语义）

- 枚举成员常量表达式三模式求值（新增 `Old8Lang.Runtime/TypeSystem/EnumMemberValueEvaluator.cs`，IL/VM 解析期不再强制「必须是整数常量」）。
- 枚举 `as string` 与 `ToStr()` 分离：`as string` 得成员名，`ToStr()` 仍为数值（VM 侧 `BytecodeVisitor.Values.cs`）。
- IL `switch` 枚举标签按成员值匹配（`CompilerVisitor.Expressions.cs`）。
- 缺失成员统一 `NAME_ERROR`「名称 'Color.Yellow' 未定义」（IL 编译期不再报 `INVALID_OPERATION_ERROR`，VM 去掉类名前缀）。
- 跨枚举比较：`==` 恒 false，排序运算符 `INVALID_OPERATION_ERROR`（`ComparisonOpHelper` 的 `AreDistinctEnums` / `RejectDistinctEnumOrdering`）；同一枚举与整数仍按数值比较。
- 枚举 IL 值形态：`TypeInferenceVisitor` 对成员访问返回 CLR 枚举类型，存进 `object` 时装箱为枚举；回归修复见 §2。

### 1.4 il-oop（IL 语句与 OOP 缺口）

- `for a, b in pairs` 解构在 IL 可用（`ForInElementConverter.cs`）。
- `() -> void {}` 空返回 lambda 三模式可定义并调用（`PrimaryParser.LambdaAndTuple.cs` 接受 `void` 返回注解；VM 同步）。
- `spawn(对象方法)`：IL/VM 支持以绑定方法为入口（`SpawnFunction.TryCreateBoundMethodLambda` + `BytecodeVisitor.Expressions.FunctionCall.cs` 把调用归一为 `Instance`）。
- 仅声明接口方法：解析期标记 `IsDeclarationOnly`（`FunctionSyntax` → `FunctionSyntaxRuntimeFactory` → `FuncLangValue`），`TypeTemplate.AddMembersToTables` 与 `CompilerVisitor.MergeMixinMembers` 跳过声明，调用缺失实现三模式 `METHOD_NOT_FOUND_ERROR`（解释器/VM 运行期，IL 在接收者为 `LangObject` 时编译期）。
- 泛型显式实参与类型参数不匹配：IL 在生成调用前校验（`GenericInstanceExpressionRuntimeExtensions.ValidateGenericArguments`），报语言级 `TYPE_ERROR` 而不是产出无效 IL；泛型类构造实参同样走该校验。

## 2. 合并与验证

移植后逐行复跑 §0 契约（探针 `/tmp/b17/`，运行脚本 `/tmp/run_b17.sh`），全部按「裁决 / 目标」列通过：

| 契约 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `throw null` / 裸 catch / 集合索引 | ✅ | ✅ | ✅ |
| `typeof(e)`、`e.Message`、`e.ErrorCode` | ✅ | ✅ | ✅ |
| 错误值 `ToStr()`、字符串 `.Message` | ✅ | ✅ | ✅ |
| 枚举 `as string` / `ToStr()` / `switch` / 常量 / 缺失成员 | ✅ | ✅ | ✅ |
| 跨枚举 `==` false、排序报错 | ✅ | ✅ | ✅ |
| for-in 解构 / `void` lambda / `spawn(对象方法)` | ✅ | ✅ | ✅ |
| 接口声明无实现 → `METHOD_NOT_FOUND_ERROR` | ✅ | ✅（编译期） | ✅ |
| 泛型实参不匹配 → `TYPE_ERROR` | ✅（运行期） | ✅（编译期） | ✅（运行期） |

阶段差异（刻意保留）：接口缺失实现与泛型实参不匹配在 IL 是编译期报错，解释器/VM 是运行期；错误码与消息文本三模式一致。

### 2.1 移植中发现并修复的回归

- **IL 枚举与整数比较回归**（Conformance SYN-PAT-001-N3 / SYN-OOP-007-N2 / SYN-OOP-007-N4）：枚举装箱成 CLR 枚举后 `object.Equals(enum, int)` 为 false。新增 `IlValueBridge.EqualsForDynamic`（枚举按底层 int32 归一），`ComparisonOpHelper` 的对象相等分支与 match 常量分支改走它；955 解析 + 995 Conformance 全过。
- **泛型类构造实参不匹配仍产出无效 IL**：把 `ValidateGenericArguments` 改为接收形参列表，`HandleGenericClassInstantiation` 用 `initTemplate.Ids` 解析后调用，`Box<int>("nope")` 报 `TYPE_ERROR`。
- **错误消息容器名**：`GenericArgumentTypeName` 把 `object[]` / `List<object>` / `Dictionary<object,object>` 显示为 `array` / `list` / `dict`，与解释器一致。

### 2.2 门禁结果

- 构建 Release：0 错误。
- Parser 955/955；Backends 1916 通过 / 2 跳过；Conformance 995/995（默认档与严格档）。
- 严格档 Conformance：991 通过 / 4 个登记缺陷（TASK002-N1、TASK004-N1、THREAD001-N1、VECTOR-STATIC-N1），与上一批完全一致，无 UNEXPECTED_PASS。
- `tests/Tools/update_scenario_catalog.py`：uncoveredScenarios=0。
- PR 门禁：见 test.md §8.40。
