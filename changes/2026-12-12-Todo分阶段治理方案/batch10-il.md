# 批 10：IL 四项缺陷修复记录

工作树：`agent-general-purpose-c2a3642e`（基线 `7a31a185`）。探针目录：`/tmp/batch10il/`。
所有 `-il` 探针均在 JIT 执行通过（无 `IL001` / InvalidProgram）。

## 1. IL：文件模块别名导入失败

探针 `/tmp/batch10il/d1`（`modhelper.old8` 定义 `func helpDouble(x:int) -> int`；main 为
`import { helpDouble as hd } from "./modhelper.old8"` + `PrintLine(hd(7).ToStr())`）。

| 模式 | 修复前 | 修复后 |
|------|--------|--------|
| `-f` | `14` | `14` |
| `-il` | `[编译信息] 编译成功` 后 `[NAME_ERROR] 名称 'hd' 未定义` | `14` |
| `-vm` | `14` | `14` |

补充探针 `/tmp/batch10il/d1e`：`import { helpDouble as hd, greet as g, Point as P }` 三模式均输出
`14 / bob:1 / ann:3 / P`；别名在函数体内调用（`func callIt() -> int { return hd(5) }`）IL 输出 `10`；
同一模块重复导入两个不同别名输出 `2 / 4`；模块变量别名 `helpValue as hv` 解释器/IL 输出 `21`
（VM 仍报「未找到符号 'helpValue'」，属既有 VM 不导出模块变量缺陷）。

原因：文件模块的 IL 编译把模块体内联进当前方法，函数/类等直接登记在 `LocalManager` 的同名键下，
而 `VisitImportStatement` 对 `Specifiers` 的别名完全没有登记。修复在内联后按别名复制
`DelegateVar`（含 `name$参数类型` 精确键）、`FuncParameters`、`ClassVar`、`GenericClasses`、
`GenericFunctions`、`GlobalStaticClasses`，并把模块变量的当前值复制到别名局部槽位。

## 2. IL：`GetMemberInfo` 对类实例抛「对象不是类实例」

探针 `/tmp/batch10il/d2`（`class Foo { func bar() -> int }`；`GetMemberInfo(Foo(), "bar")`）。

| 模式 | 修复前 | 修复后 |
|------|--------|--------|
| `-f` | `{"name": "bar", "type": "method", "isStatic": false, "isPublic": true, "isPrivate": false, "parameterCount": 0, "overloadCount": 1}` | 同左 |
| `-il` | `[RUNTIME_ERROR] 对象不是类实例`（main.old8(8:1)） | 与解释器逐字段一致 |
| `-vm` | `{"type": "method", ..., "parameterCount": 1}`（无 `overloadCount`） | 同左（既有差异，未改 VM） |

补充探针 `/tmp/batch10il/d2x/main3.old8`：字段成员 `name` 返回
`{"name": "name", "type": "field", "isStatic": false, "isPublic": true, "isPrivate": false}`，
带参方法 `baz` 的 `parameterCount` 为 `1`，IL 与解释器一致。`GetMemberInfo(f, "nope")`
两者都抛 `[ATTRIBUTE_ERROR] 类型 'Foo' 没有属性 'nope'`（修复前 IL 是 `RUNTIME_ERROR 对象不是类实例`）。

原因：`GetMemberInfo` 的 IL 实现调用 `ReflectionHelper.GetMemberInfo(object, string)`，
该辅助只处理 `AnyLangValue`；IL 模式下的类实例是编译生成的 `LangObject` 子类（CLR 类型），
没有元数据表。修复为按 `GetClassInfo` 已有的 CLR 回退风格补上成员表查询（`DeclaredOnly`
之外排除 `object` 声明的方法、跳过 `IsSpecialName`），未命中成员抛 `AttributeError`。

附带确认（未改）：`GetField`/`SetField`/`HasMember`/`GetClassInfo` 在 IL 本可用。

## 3. IL：函数内 select 引用顶层 channel 报「变量 'ch' 未声明」

探针 `/tmp/batch10il/d3`（顶层 `ch <- ChannelCreateBounded(1)`，`func take()` 内
`select { case v from ch -> { } }`，`ChannelSend(ch, 200)` 后 `PrintLine(take().ToStr())`）。

| 模式 | 修复前 | 修复后 |
|------|--------|--------|
| `-f` | `200` | `200` |
| `-il` | `CompilerException: 错误位置: main.old8:4:25 变量 'ch' 未声明` | `200` |
| `-vm` | `200` | `200` |

补充探针 `/tmp/batch10il/d3x`：`case ch <- 1` 发送分支（p4）修复前 `变量 'ch' 未声明`，修复后三模式 `0`；
`v <- 0`（int 槽位）接收写回（p3）修复前编译失败，修复后三模式 `200`；函数内局部 channel + 字符串槽位接收
（p5）三模式 `hey`。

原因：顶层变量要进入运行期全局槽位，必须被 `GlobalVariableAnalysis.CollectFunctionReferences`
在函数体内「看到」。`SelectCase` 不是 `IOldLangTree`，而 `EnumerateTrees` 对集合只保留
`IOldLangTree` 元素，于是 select 分支里的 `ch` 被整段丢弃，`ch` 未被提升为全局槽位。
修复在 `EnumerateTrees` 的集合展开与单值分支都识别 `SelectCase`，展开
`ChannelExpression`/`SendValueExpression`/`BlockStatement`。
另外 `VisitSelectStatement` 原来把接收值统一 `Stloc` 进 `LangValueType` 局部，
同名变量已有具体槽位（`v <- 0` 的 int）时会生成非法 IL；现在按槽位类型拆包还原。

## 4. IL：LINQ 查询结果的 `.Length` 属性

说明：任务描述里的 `res <- from x in nums select x*2; res.Length` 在当前基线上 IL 已可用
（这类纯 `let/where/select` 查询走流式路径，静态类型是 `List<object>`，命中已有的 `ICollection.Length`
分支）。缺陷只在**非流式**查询上复现——它们静态类型为 `ListLangValue`。
探针 `/tmp/batch10il/d4/main6.old8`（`res <- from x in nums group x by x % 2`，`res.Length`）：

| 模式 | 修复前 | 修复后 |
|------|--------|--------|
| `-f` | `2` | `2` |
| `-il` | `[INVALID_OPERATION_ERROR] 类型 ListLangValue 没有属性 Length` | `2` |
| `-vm` | `2` | `2` |

同类探针：`join ... select x`（main7）与 `select ... into ...`（main8）修复前同样报
`类型 ListLangValue 没有属性 Length`，修复后三模式分别 `3`、`3`；`res.Count()` 前后一致；
数组 `[1,2,3].Length`、列表 `{1,2,3}.Length`、流式查询 `.Length` 均保持 `3`（main10）。

原因：`DotOperatorILHelper.GenerateFieldOrPropertyAccess` 只对 CLR 集合（`ICollection`）把
`Length` 映射到 `Count`；`ListLangValue` 是语言值（`ListLangValue.Dot` 明确把 `Count`/`Length`
等价处理，且有 `GetLength()`），走到 CLR 字段/属性查找就报错。修复在加载接收者后补一条
`Length → ListLangValue.GetLength()` 分支（返回 int）。

## 未解决 / 相邻项

- **IL group join 分组对象的 `.Length`**（Todo 另一条）：`from c in a join i in b on c == i into g select g.Length`
  仍报 `类型 LangValueType 没有属性 Length`（解释器/VM 为 `[2, 1, 0]`）。分组对象静态类型是
  `LangValueType`，需要通用的「语言值动态属性」路径，不在本次四项范围内。
- **VM 侧差异**（未改）：`GetMemberInfo` 的 `parameterCount` 含接收者（比解释器/IL 大 1）且无
  `overloadCount`；VM 不按名字导出文件模块的顶层变量；VM 的 group 结果 `ToStr` 打印 CLR 类型名。
- 文件模块**变量**别名在 IL 是「导入那一刻的副本」；若别名在函数体内使用，仍受既有
  「模块变量不进函数作用域」限制（与未加别名的模块变量同样处理），本次未扩大范围。

## 变更文件

- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs`：新增 `RegisterFileModuleAliases`
  及函数/类/泛型/变量/静态类别名复制，两处内联点（缓存命中与首次导入）调用。
- `Old8Lang.Runtime/Runtime/ReflectionHelper.cs`：`GetMemberInfo` 补 CLR 回退与 `GetClrMemberInfo`。
- `Old8Lang.Compiler/GlobalVariableAnalysis.cs`：`EnumerateTrees` 展开 `SelectCase`（集合与单值两种入口）。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs`：select 接收值按同名变量槽位类型还原。
- `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`：`ListLangValue.Length` 映射到 `GetLength()`。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/IlTodoBatch10RegressionTests.cs`（5 个用例）。

## 回归测试

`IlTodoBatch10RegressionTests`：

- `FileModuleAliasImport_BindsFunctionAndClassAliases`
- `GetMemberInfo_OnClassInstance_ReturnsMethodAndFieldMetadata`
- `GetMemberInfo_OnMissingMember_ThrowsAttributeError`
- `SelectInsideFunction_ResolvesTopLevelChannel`
- `LinqQueryResult_SupportsLengthLikeCount`

每例都以「解释器 + IL」跑同一份代码（前四例含语言层 `Assert`），保证两个后端契约一致。

结果：

- `dotnet test tests/Old8Lang.Tests.Backends --filter "FullyQualifiedName~IlTodoBatch10RegressionTests" -c Release`：
  `Failed: 0, Passed: 5`。
- `dotnet test tests/Old8Lang.Tests.Backends -c Release`：`Failed: 0, Passed: 1653, Skipped: 2, Total: 1655`。
- `dotnet test tests/Old8Lang.Tests.Conformance -c Release`：`Failed: 0, Passed: 999`。

## 文档 / 支持矩阵建议（未改 Docs）

- `Docs/MODE_SUPPORT.md`：新增一行说明 IL 已支持 `import { x as y } from "./file.old8"` 的函数、类与
  模块变量别名（变量别名是导入时的副本）；VM 仍不按名字导出文件模块顶层变量。
- `Docs/API_REFERENCE.md`：`GetMemberInfo` 返回值在解释器/IL 中 `parameterCount` 不含接收者、含
  `overloadCount`，VM 与之不同；`ListLangValue` 同时提供 `.Length` 属性与 `.Count()`（IL 已对齐）。
- `changes/Todo.md`：本次四项可勾除；group join 的 `g.Length`（IL）与 VM 的 `GetMemberInfo`/模块变量
  导出差异仍保留。
