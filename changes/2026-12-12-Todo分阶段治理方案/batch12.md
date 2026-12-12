# 批次 12：VM 分组/JS extern 收尾与 IL 十项对齐

本轮修复 `changes/Todo.md` 中 10 条缺陷，前 3 条落在虚拟机，后 7 条落在 IL / 解释器 / 虚拟机的
空字面量注解判定，另含一项支撑修复（IL `is` 对 `LangValueType` 左值的拆包）。
探针文件放在 `/tmp/batch12/`（不入库），全部用 Release 二进制实测。

| # | 缺陷 | 模式 | 回归 |
|---|------|------|------|
| 1 | `group ... into g` 的 `g.Length` / `g.Count` 报「BytecodeObject 没有属性 Length」 | VM | `VMBatch12RegressionTests` |
| 2 | `extern "js:mod.js"` 的 `js:` 前缀未剥离、相对路径不按源文件目录解析 | VM | 同上 |
| 3 | 文件模块变量选择性别名导入（`import { value as alias }`）报「模块中未找到符号」 | VM | 同上 |
| 4 | `2 ^ -1` 返回 `Int 0` | IL | `CrossModeValueSemanticsTests` |
| 5 | `ReadLine()` / `Input()` 不读标准输入、不打印提示 | IL | Conformance `API-GLB-012`（环境档） |
| 6 | 值对象 `GetHashCode()` 跨进程不稳定（`HashCode.Combine` 随机种子） | IL | `CrossModeValueSemanticsTests` |
| 7 | `TestRunner.GetStatistics` 等静态方法按 CLR 类型反射，报「RuntimeType 找不到方法」 | IL | Conformance `API-STC-TR*` |
| 8 | 同一模块 import 两次，IL 把模块体内联两次 | IL | `CrossModeValueSemanticsTests` |
| 9 | `y:int <- 2.5` 静默接受（double → int 截断） | IL | `CrossModeValueSemanticsTests` |
| 10 | `d:dict <- {}` 在解释器/VM 被当作 list 拒绝 | 解释器/VM | `CrossModeValueSemanticsTests` |

## 1. VM：分组字典的 `Length` / `Count`

### 探针

`/tmp/batch12/group.old8`：

```text
items <- [1, 2, 3]
lens <- from x in items group x by x % 2 into g select g.Length
counts <- from x in items group x by x % 2 into g select g.Count()
inner <- from x in items group x by x % 2 into g select g["Values"].Count()
```

```text
-f / -il / -vm: [2, 2] / [2, 2] / [2, 2]
                [2, 2] / [2, 2] / [2, 2]
                [2, 1] / [2, 1] / [2, 1]
```

（VM 修前第三条之外，前两条均报「BytecodeObject 没有属性 Length」。）

### 根因与修复

分组的组值在 VM 里是 `Dictionary<string, object?>`（`Key` / `Values` 两个条目）。
`VirtualMachine.Instructions.Exception.cs` 的属性访问分支只做 `TryGetValue`，没有集合属性语义；
`Length` / `Count` 因此落到「属性不存在」。与解释器 `DictionaryLangValue.Dot` 一致，
对字典先判 `Length` / `Count` 返回条目数，其余字段名再查键。join / group join 的组值是列表，
不经过该分支，行为不变（回归 `GroupJoin_GroupValueStillExposesLength`）。

## 2. VM：`js:` extern 前缀

### 探针

`/tmp/batch12/{mod.js, jsx.old8}`（`extern "js:mod.js" { func add(a:int, b:int) -> int }`）：

```text
-f : 12
-vm: 12（修前按字面路径找 js:mod.js，抛宿主 FileNotFoundException）
-il: 编译期明确拒绝（既有契约，不改）
```

### 根因与修复

VM 的 `ExternFunctionWrapper` 把 `dllName` 原样当路径使用。现在与解释器 JavaScriptProvider 对齐：
剥离 `js:` 前缀；相对路径以源文件目录（`BytecodeFile.SourceFilePath`）为基准，无源文件时退回
`_baseDirectory`；脚本缺失抛语言错误而不是宿主异常。改动在
`VirtualMachine.Instructions.Defer.cs` 与 `ExternFunctionWrapper.cs`。

## 3. VM：文件模块变量别名导入

### 探针

`/tmp/batch12/{modhelper.old8, alias.old8}`（`helpValue <- 21`，`import { helpValue as hv } from ...`）：

```text
-f / -il / -vm: 21 / 21 / 21（VM 修前 IMPORT_ERROR 模块中未找到符号 'helpValue'）
```

### 根因与修复

VM 的选择性导入只登记函数与类符号，模块顶层变量的别名键缺失。补齐后按导入时刻的
模块全局表副本绑定变量别名；与函数别名混用、重复导入不同别名均验证
（`SelectiveAliasImport_OfTopLevelVariable_AgreesAcrossModes`、
`SelectiveAliasImport_MixedWithFunctionImport_AgreesAcrossModes`）。

## 4. IL：负整数指数幂

### 探针

`/tmp/batch12/pow.old8`：

```text
-f : 0.5 / true / true / 0.5
-il: 0.5 / true / true / 0.5（修前 0 / false / true / 0）
-vm: 0.5 / true / true / 0.5
```

### 根因与修复

IL 的 `int ^ int` 走原生 `Math.Pow` 后 `Conv_I4`，负指数得到的 `0.5` 被截断成 `0`。
新增 `Old8Lang.Runtime/TypeSystem/IntegerPowerContract.cs`：仅当指数是负的**编译期整型常量**时，
IL 改为把两侧装箱成 `LangValueType` 调用 `LangValueType.Power`，由运行时按解释器契约决定
Int / Double；非负常量与动态指数保持原生快速路径。类型推断同步返回 `LangValueType`。

## 5. IL：`ReadLine` / `Input`

### 探针

`printf 'l1\nl2\n' | Old8Lang.App -f|-il|-vm /tmp/batch12/stdin.old8`：

```text
三模式均输出 prompt:stdin:a=l1|b=l2
```

### 根因与修复

`IOFunctions` 的 IL 生成路径把 `ReadLine` 编译成返回空串的桩，`Input` 不发射提示也不读入。
现在发射 `Console.ReadLine()`（null 收敛为空串）与「先写提示、再读一行」的调用序列；
提示值按 `TypeInferenceVisitor` 的实际类型装箱，兼容字符串以外的实参。

## 6. IL：值对象 `GetHashCode()` 确定性

### 探针

`/tmp/batch12/hash.old8`（两个相等的 `Vector2(3, 4)` 与一个 `Vector3(3, 4, 0)`）：

```text
-f / -il / -vm: 209190912 / 209190912 / 1444413440（三模式逐值相同）
```

### 根因与修复

`VectorLib` 用 `HashCode.Combine` 计算哈希，该方法带进程级随机种子，导致同一向量在解释器 /
IL / VM 三个进程里哈希不同，无法做跨模式断言。改为对各分量做确定性混合
（逐分量 `BitConverter.DoubleToInt64Bits` 后按固定乘数合并），保留「相等对象哈希相等」，
同时跨进程稳定。回归断言固定常量，避免同进程复用种子掩盖问题。

## 7. IL：`TestRunner` 静态方法分派

### 探针

`/tmp/batch12/runner.old8`：

```text
-f / -il / -vm: total=1|passed=1
                suites=1|tests=1
```

Conformance `API-STC-TR001..TR009` 三模式全绿（修前 IL 报
`Method 'System.RuntimeType.GetStatistics' not found`）。

### 根因与修复

`TestRunner` 是语言静态类（`TestRunnerClassLangValue` 单例），IL 的 `Dot` 分派却把它当 CLR 类型，
用 `Type.GetTypeFromHandle` 拿 `System.RuntimeType` 再反射实例方法。
`DotOperatorILHelper` 对 `LangId { IdName: "TestRunner" }` 改走专用路径：实参逐个
`IlValueBridge.Wrap` 收集进 `List<LangValueType>`，调用 `TestRunnerClassLangValue.InvokeFromIl`
（public 桥，编译生成的闭包类型无法访问 Runtime 的 internal 方法）。
方法名不在白名单时编译期报错；命名实参按解释器语义忽略（只取位置实参），
`API-STC-TR004` 的 `-f`/`-il` `n=0`、`-vm` `n=6` 差异保持原契约。
`TypeInferenceVisitor` 对 `TestRunner.方法(...)` 返回 `LangValueType`。

## 8. IL：重复 import 幂等

### 探针

`/tmp/batch12/{dupmodule.old8, dup.old8}`（模块体 `File.FileAppend(..., "x")`，导入两次）：

```text
每模式先清空日志，三模式均为 done + log_x=1（修前 IL 为 2）
```

### 根因与修复

模块缓存命中时仍调用 `GenerateImportIl(includeBody: true)`，把模块体无条件内联第二次。
缓存命中改为 `includeBody: false`：只发射符号绑定，不重放顶层副作用，与解释器 / VM 的
「模块体只执行一次」一致。回归用临时目录模块 + 次数断言，避免依赖打印顺序。

## 9. IL：`int` 注解拒绝 `double` 赋值

### 探针

`/tmp/batch12/narrow.old8`（`try { y: int <- 2.5 } catch { ... }`）：

```text
-f / -il / -vm: caught=1 / caught=1 / caught=1（修前 IL caught=0）
```

### 根因与修复

IL 的赋值兼容判断把「数值/字符之间」一律视为可赋值，导致 double → int 静默截断。
收窄为只允许 `int → double` 提升，与解释器 / VM 的 `TypeChecker` 一致；
反向需要显式 `as int`。

## 10. 空花括号的 `dict` / `dictionary` 注解

### 探针

`/tmp/batch12/dict.old8`：

```text
d:dict <- {}; d.Length=0; 写入后 1|1; e:dictionary <- {}; e.Length=0
-f / -il / -vm: 0 / 1|1 / 0（修前解释器与 VM 报「期望 dict，但得到 list」）
```

### 根因与修复

`{}` 在语法层是空列表字面量（非空花括号才是字典），解释器与 VM 的类型检查按运行期名义类型
`list` 拒绝 dict 注解。只在「注解要求字典 + 字面量本身为空」这一无歧义组合下按注解补全：

- `TypeChecker.IsDictionaryTypeAnnotation` 统一 `dict` / `dictionary` 两种拼写的判定
  （含 `?` 后缀），并保证注解兼容性检查互相接受；
- `TypeChecker.CoerceEmptyCollectionLiteral` 在解释器赋值点把空 `{}` 换成空字典；
- VM 的 `Set` 语句在同样条件下直接发射 `NewDict 0`；类型检查补 `dictionary` 分支。

非空字面量与来自变量的空列表不转换，不放宽既有类型规则。

## 支撑修复：IL `is` 对 `LangValueType` 左值拆包

`TypeCheckILHelper` 处理 `is null` / `is not null` / `is <值类型>` 时，若左值是 `LangValueType`
包装（如 `2 ^ -1` 这类动态结果），先调用 `IlValueBridge.Unwrap` 取底层原生值再判定，
否则 `DoubleLangValue` 引用不为 null、`is null` 恒假。`CrossModeValueSemanticsTests`
的 `NullIdentityCheck` / `NegativeIntegerExponent` 覆盖该路径。

## 回归与验证

```text
dotnet test tests/Old8Lang.Tests.Backends -c Release
  -> 1817 passed / 2 skipped / 0 failed
dotnet test tests/Old8Lang.Tests.Backends --filter "CrossModeValueSemanticsTests" -> 13 passed
dotnet test tests/Old8Lang.Tests.Conformance --filter "ApiTestRunnerStaticClassConformanceTests" -> 10 passed
```

新增回归：

- `tests/Old8Lang.Tests.Backends/VirtualMachine/Integration/VMBatch12RegressionTests.cs`（8 例，VM）
- `tests/Old8Lang.Tests.Backends/Compiler/CrossModeValueSemanticsTests.cs` 新增
  `IntAnnotationOnDoubleLiteral_IsRejectedAcrossAllThreeModes`、
  `DuplicateImport_RunsModuleBodyOnceAcrossAllThreeModes`
- Conformance `ApiTestRunnerStaticClassConformanceTests` 删除 IL 的 `ExpectUnsupported` /
  `RUNTIME_ERROR` 覆写，恢复三模式公共期望

## 遗留

- IL `catch` 捕获语言异常后读取 `e.Message` 报
  `Member 'Old8Lang.Compiler.Helpers.ExceptionWrapper.Message' not found.`，
  与本次缺陷无关，已记入 `changes/Todo.md`。
