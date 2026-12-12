# 批次 13：IL 运算符/注解类型安全与 VM 元组形状/字符串重复

本轮修复 `changes/Todo.md` 中 11 条缺陷，由两个并行代理产出、在主仓合并：

- 代理 A（IL 运算符与注解安全）：布尔/字符串/字典/混合集合的 IL 算术与大小比较不再静默产生垃圾整数，
  `?.` 单跳后的空接收者统一为 `NULL_REFERENCE_ERROR`，IL 无注解重赋值补声明注解校验（含 `del` 放行）。
- 代理 B（VM 元组与字符串）：VM 元组构造登记直接元素，修复嵌套元组深层索引与 `Tuple.ToDict()`；
  补字符串重复。

两个代理分支都基于旧 HEAD `7a31a185`，主仓已含批次 6/8/11/12。合并时与 `TupleElementStore`
（批次 6）、`ToTuple` 嵌套包装（批次 8）、负常量幂（批次 12）发生冲突，处理见 §7。
探针文件放在 `/tmp/batch13_*.old8`（不入库），全部用 Release 二进制实测。

| # | 缺陷 | 模式 | 回归 |
|---|------|------|------|
| 1 | `x:int <- 1; x <- "hello"` 顶层全局重赋不报错 | IL | `IlBatch13OperatorSafetyTests` |
| 2 | `true++` / `[1,2]++` 静默产出数值垃圾 | IL | 同上 |
| 3 | 字典 `+` 静默产出垃圾整数 | IL | 同上 |
| 4 | `b?.child.tag` 泄漏宿主 NRE，三模式错误码不一 | IL | 同上 |
| 5 | `"hello"-1` / `"hello"/2` / `[1]+{2}` 返回垃圾整数 | IL | 同上 |
| 6 | `true + 1`、`"hello" < 5` 隐式强转 | IL | 同上 |
| 7 | 注解局部变量重赋值不校验类型 | IL | 同上 |
| 8 | `"hello"-1`、`true+1`、`dict+dict` 等不抛错 | IL | 同上 |
| 9 | `(("a",1),("b",2)).ToDict()` 拒绝元组对 | VM | `VmBatch13TupleAndStringTests` |
| 10 | `((1,2),3)[0][0]` 报「无法对类型 Int 执行索引访问」 | VM | 同上 |
| 11 | `"abc" * 3` 报「无法对类型 String 和 Int 执行乘法」 | VM | 同上 |

## 1. IL：无注解重赋值沿用声明注解

### 探针

```text
x: int <- 42
x <- "hello"
```

```text
-f / -il / -vm: TYPE_ERROR 类型不匹配: 期望 int，但得到 string（VM 为「变量 'x' 类型不匹配」）
```

`del` 后重赋（顶层与函数局部）：

```text
x: int <- 1
del x
x <- "s"
PrintLine(x)
```

```text
-f / -il / -vm: s
```

### 根因与修复

`VisitSetStatement` 只校验带 `AssumptionType` 的赋值；无注解重赋值直接落到槽位写入，IL 把字符串写进
`int` 槽并原样打印。新增 `ResolveRebindTargetType` 读取声明注解（局部 `LocalVarAnnotations` /
全局注解表），仅对值类型与 `string` 注解做静态兼容判定，不兼容时抛 `TYPE_ERROR`。

`del` 会在运行期清除注解，因此守卫先查 `RuntimeGlobals.IsAnnotationCleared`（全局）或
`LocalManager` 的清除标记（局部）：已清除则跳到正常写入路径，未清除才抛错。这样
Conformance `SYN-CTL-002-N3`（`del` 后改类型）保持通过。

## 2. IL：非数值算术走语言层分派

### 探针

```text
value <- true + 1
value <- {"a": 1} + {"b": 2}
value <- "hello" - 1
value <- "hello" / 2
value <- [1] + {2}
value <- [1, 2] * 2
```

```text
-f / -il / -vm: INVALID_OPERATION_ERROR（加法/减法/除法/乘法）
```

字符串拼接与列表相加保持可用：`"ab" + "cd"`、`[1, 2] + [3]` 三模式一致。

### 根因与修复

`NumericBinaryOpHelper` 对任意静态类型直接发 `add` / `sub` / `div` / `rem` / `pow`，引用类型被当作
整数位模式计算。新增 `IsRawNumericOperandType` 与 `RequiresLanguageLevelBinary`：两侧都是原生数值
（含 `char`/`long`/`float`/`decimal` 等）时走原路径，否则装箱后调用 `IlDynamicArithmetic`
对应方法，按解释器/VM 同一套规则抛可捕获的 `INVALID_OPERATION_ERROR`。负常量整数指数分支
（批次 12）保留在最前，`2 ^ -1` 仍为 `0.5`。

## 3. IL：混合静态类型的大小比较

### 探针

```text
value <- "hello" < 5
value <- "hello" >= 5
value <- true < "hello"
```

```text
"hello" < 5 / >= 5：-f / -il / -vm 均 INVALID_OPERATION_ERROR「比较」
true < "hello"：IL 保持既有编译期拒绝（INVALID_OPERATION_ERROR「布尔值不支持大小比较」）
```

### 根因与修复

`ComparisonOpHelper` 对静态类型不同的操作数直接 `clt`/`cgt`，字符串引用与整数按位比较得到 false。
新增 `RequiresLanguageOrdering`：同类型、双数值、任一侧 `char`/`object`/`LangValueType` 保持原路径，
其余组合改发 `IlDynamicComparison`，由运行期按语言值语义比较或抛错。

## 4. IL：`?.` 单跳后的空接收者

### 探针

```text
class Child { tag <- "t" }
class Parent { public child : Child <- null }
holder <- Parent()
value <- holder?.child.tag
```

```text
-f / -il / -vm: NULL_REFERENCE_ERROR tag
```

正常可选链 `empty?.label` 仍返回 null，三模式一致。

### 根因与修复

`?.` 只保护直接一跳；`b?.child.tag` 中 `child` 为 null 时，后续普通 `.` 直接 `ldfld`，IL 泄漏宿主
`NullReferenceException`。`DotOperatorILHelper` 在 `?.` 之后的首个普通成员访问前插入
`IlTypeErrors.GuardNonNullReceiver(object?, string)`；`GetDynamicObjectProperty` 同步改抛
`NullReferenceError`（含 `NullLangValue`）。

## 5. VM：元组直接元素登记与嵌套索引

### 探针

```text
nestedT <- ((1, 2), 3)
PrintLine(nestedT[0][0].ToStr())
PrintLine(nestedT[0][1].ToStr())
PrintLine(nestedT[1].ToStr())
PrintLine(nestedT.Count().ToStr())
```

```text
-f / -il / -vm: 1 / 2 / 3 / 2
```

`(((1,2),3),4)[0][0][1]` 三模式均为 `2`；混合嵌套集合、`Slice`、显示格式同样按登记形状解码。

### 根因与修复

VM 把多元元组编码为右嵌套 `Tuple<object?, object?>`，对象图无法区分「嵌套脊」与「真实嵌套元组」，
索引/计数/切片/显示各自沿 `Item2` 粗糙展开。新增 `VmTupleShape`：构造点登记直接元素
（`FromElements` / `Register`），解码优先读取登记形状，未登记的外部元组（IL `ValueTuple` 等）才回退
旧启发式。`VmTupleShape` 的存储委托给批次 6 已有的 `TupleElementStore`，调试器、VM 解构与
Conformance 观察器继续读同一份形状。

## 6. VM：`Tuple.ToDict()` 与字符串重复

### 探针

```text
d <- (("a", 1), ("b", 2)).ToDict()
PrintLine(d.ToStr())
PrintLine(d["a"].ToStr())
PrintLine("[" + "abc" * 3 + "]")
PrintLine("[" + "abc" * 0 + "]")
PrintLine("[" + "abc" * -1 + "]")
```

```text
-f / -il / -vm: {"a": 1, "b": 2} / 1 / [abcabcabc] / [] / []
```

`(("k",(1,2)),).ToDict()` 的值为 `(1, 2)`；`{{"a",1},{"b",2}}.ToDict()` 与
`(["a",1],["b",2]).ToDict()` 保持可用。

### 根因与修复

`ToDict` 沿嵌套脊展开对子，`(("a",1),("b",2))` 的末元素对子被拆成 `pair, "b", 2`；
字符串乘法在 VM 快慢路径都只接受数值。`LangListToDictMethod` 改用登记形状取对子；
`MulSlow` 增加字符串×整数（次数 ≤0 或空串返回 `""`，与解释器同口径）。

## 7. 主仓合并与冲突处理

代理分支基于 `7a31a185`，主仓已含批次 6/8/11/12，合并时处理：

1. `VirtualMachine.Instructions.Container.cs` / `FunctionCall.cs`：两侧各自登记元组形状，
   统一为 `VmTupleShape.FromElements` / `TryGetElements`，存储委托 `TupleElementStore`。
2. `LangListToTupleMethod.cs`：批次 8 的 `IlValueBridge.Wrap` 嵌套包装由形状登记取代；
   直接元素不再被展平，元组元素保持原生元组（回归 `VmBatch13TupleAndStringTests` 覆盖）。
3. `NumericBinaryOpHelper.cs`：批次 12 的「负常量幂走 `LangValueType.Power`」保留在语言层分派之前。
4. 合并后 Conformance `SYN-CTL-002-N3` 首次复跑失败：新守卫未识别 `del` 清除的注解；
   §1 的运行期清除检查修复该回归，随后 994/994 通过。

## 8. 测试

```text
dotnet build Old8Lang.sln -c Release                         0 错误
IlBatch13OperatorSafetyTests + VmBatch13TupleAndStringTests  23/23 通过
tests/Old8Lang.Tests.Backends                                Failed 0, Passed 1840, Skipped 2
tests/Old8Lang.Tests.Conformance                             Failed 0, Passed 994
python3 tests/Tools/run_tests.py --profile default --gate pr （结果见 test.md §8.36）
```

## 9. 遗留

- IL `Multiply` 未加语言层分派，`array*2` 依赖既有 `LangValueType` 路径；探针 `[1,2]*2` 已抛
  `INVALID_OPERATION_ERROR`，但数组静态类型为 `object` 的组合仍按旧路径。
- 未经 `VmTupleShape` 登记的外部元组（如宿主 .NET 返回的 `Tuple`）仍走旧启发式，末元素为二元组时
  可能按脊展开。
- 代理 B 报告 Conformance 已知缺陷条目 `API-INS-260` 文本过时（ToDict 已修复），本批只勾 Todo，
  目录条目清理留待后续批次。
