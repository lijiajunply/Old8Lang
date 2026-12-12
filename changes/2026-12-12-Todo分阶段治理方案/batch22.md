# 第二十二批：异步边界、导入语义、集合语义与反射元数据

日期：2026-12-13
状态：已完成（22 项已合入并复验，见 §1 与 §3）

## 1. 已合入修复（主分支）

### 1.1 解释器 `ListLangValue` 缺少 `Length()`（批次 21 顺带发现）

- **契约**：集合的 `Length()` 与 `Count()` 同为长度口径，三模式可用。
- **改动**：`Old8Lang.Runtime/InstanceMethods/Implementations/Generic/LangListCountMethod.cs` 的 `Names` 补齐 `Length`/`length`（该类同时作为 `ListCountMethod`/`ArrayCountMethod`/`TupleCountMethod` 的基类）。
- **证据**：`/tmp/b22len.old8`（列表 `Length()`、数组 `Length()`、`Count()`）三模式均输出 `3,4,3`；`ErrorSurfaceCrossModeBatchTests.CollectionLengthAlias_CallableAcrossModes` 通过。

### 1.2 IL 缺失属性的错误码与解释器/VM 不一致

- **契约**：属性访问缺失成员统一 `ATTRIBUTE_ERROR`；IL 在编译期完成检查，但错误码与消息对齐。
- **改动**：
  - `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`：`GenerateFieldOrPropertyAccess` 的缺失成员由 `InvalidOperationError` 改为 `AttributeError`（位置取 `id.Position`，类型名走 `VMReflectionHelper.DescribeTypeName`），与同文件枚举缺失成员的 `NameError` 先例一致。
  - `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/OperatorsConformanceTests.cs`：`SYN-OP-007-E1/E2` 的 IL 覆写错误码改为 `ATTRIBUTE_ERROR`（阶段仍为编译期）。
- **证据**：`/tmp/b22attr2.old8`（`x <- "boom"; x.Message`）三模式 `ATTRIBUTE_ERROR 类型 'String' 没有属性 'Message'`，IL 位置 `2:13`；`/tmp/b22attr3.old8`（用户类 `u.nope`）三模式 `ATTRIBUTE_ERROR 类型 'User' ...`，IL 位置 `10:8`；`OperatorsConformanceTests` 57 例通过。

### 1.3 VM 类实例缺失属性的类型名泄漏 `BytecodeObject`

- **改动**：`Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs` 的 `BytecodeObjectInstance` 缺失成员分支改用 `bytecodeObj.ClassName`，与解释器/IL 一致。
- **证据**：`/tmp/b22attr3.old8` VM 由「类型 'BytecodeObject' 没有属性 'nope'」变为「类型 'User' 没有属性 'nope'」；`ErrorSurfaceCrossModeBatchTests.PlainClassMissingProperty_ReportsAttributeErrorAcrossModes` 三模式通过。

### 1.4 反射元数据四项（代理 reflection）

- **缺失类型 `GetType`**：IL 的 `ReflectionHelper.GetType` 改抛 `InvalidOperationError`（位置取最近语句标记）；VM 先按类/接口/mixin 校验再抛同码错误，不再静默返回 `IsClass=false` 的类型值。
- **接口元数据**：`IVirtualMachine` 新增 `GetInterfaces()`/`GetMixins()`（带默认实现），VM 从字节码声明读取；`IsInterface` 在类元数据缺失时回落到接口表。
- **`GetAllTypes`**：`GetAllClassNames` 改为 `GetAllTypeNames`，并入接口与 mixin；VM 顺序为「全局表类 → 接口 → mixin」。
- **`baseClass`**：IL 编译期用 `ConditionalWeakTable` 登记源码声明的父类名，`GetClassInfo` 优先用登记值，未登记时把 `LangObject` 基类视为无父类；显式 `extends LangObject` 保留为 `LangObject`。
- **证据**：`/tmp/b22refl_type.old8` 三模式 `INVALID_OPERATION_ERROR 找不到类型: NoSuchType`；`/tmp/b22refl_iface.old8` 三模式 `true/false/true`；`/tmp/b22refl_base.old8` 三模式 `true/Animal/LangObject`；`ReflectionMetadataCrossModeTests` 5 例 + 反射/跨模式定向 63 例通过。
- **残余风险**：IL 持久化保存/重载不经过登记表，显式 `extends LangObject` 的 `baseClass` 可能回落为 null；模块导入的接口是否并入同一 `BytecodeFile` 未单独实测。

### 1.5 集合语义三项（代理 collections）

- **混合拼接**：`ArrayLangValue.Plus` / `ListLangValue.Plus` 对非同类集合抛 `INVALID_OPERATION_ERROR`，文案由 `LangCollectionOperations.AdditionMismatchMessage` 统一；IL 的非数值静态类型加法走语言层运行时，不再发出裸 `add` 得到垃圾整数。
- **集合相等**：新增 `LangCollectionEquality.DeepEquals`（数组/列表/字典内容深度比较，类型不同仍不相等；非集合值退回 `IlValueBridge.EqualsForDynamic`，保留装箱枚举按 int32 比较）；IL 的集合静态类型与 object 动态操作数、VM 的原生集合比较都走该入口。
- **VM `SortBy` 双参数比较器**：VM 从闭包/函数元数据读取形参个数，两参数按比较函数排序，单参数仍作 key selector。
- **合并冲突处理**：`ComparisonOpHelper` 的 object/动态分支采用 `DeepEquals` 并让非集合退回动态相等；`NumericBinaryOpHelper` 保留主分支的语言层加法回退；修正了代理补丁把 `GenerateNotEquals` 的 `else if` 链拆断导致 `void != null` 生成无效 IL 的问题。
- **证据**：`CollectionSemanticsCrossModeTests` 5 例、`ReflectionMetadataCrossModeTests` 5 例与 `ErrorSurfaceCrossModeBatchTests` 共 15 例通过；Backends 全量 2017 通过/2 跳过，Conformance 996 通过。探针 `/tmp/t194.old8` 三模式 `true`。

### 1.6 字典点访问契约统一（2026-12-13）

- **契约**：原生字典的点访问按解释器语义——`Count`/`Length` 为长度、`Keys`/`Values` 为集合、其余成员按字符串键取值，缺失抛 `KEY_ERROR`；不再出现 IL/VM 的 `ATTRIBUTE_ERROR`，也不再缺失对已有键的支持。
- **改动**：
  - `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`：`GenerateFieldOrPropertyAccess` 新增 `IDictionary` 分支（`Count`/`Length` 保留 CLR 属性，`Keys`/`Values` 经 `GetDictionaryCollection` 物化为 `List<object>`，其余走 `GetDictionaryMember`，缺失 `KeyError`）。
  - `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs`：GetField 的字典分支扩到 `IDictionary`，新增 `Keys`/`Values`，缺失键抛 `KeyError`。
  - `Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs`：字典成员推断与发射端对齐（`Keys`/`Values` → `List<object>`，其余键 → `object`）。此前 `d.Keys` 被推断为 CLR `KeyCollection`，`Join` 解析失败。
- **证据**：`/tmp/b22dict3.old8` 三模式 `1/2/2/a,b/1,2`；`/tmp/b22dict4.old8` 三模式 `KEY_ERROR 键 'nope' 不存在`；`CollectionSemanticsCrossModeTests` 7 例通过（新增 2 例）。

### 1.7 私有成员访问错误码统一（2026-12-13）

- **契约**：访问类的 `private`/`protected` 成员统一 `ACCESS_VIOLATION_ERROR`，与「成员不存在」的 `ATTRIBUTE_ERROR` 区分；IL 在编译期、解释器/VM 在运行期报告。
- **改动**：
  - `AnyLangValue`（解释器）：字段、方法、函数值字段的权限检查改抛 `AccessViolationError`，按修饰符给出 private/protected。
  - `DotOperatorILHelper`：公开查找落空后再查非公开字段，命中 CLR `Private`/`Family` 时编译期抛同码错误。
  - `ClassesConformanceTests`：`SYN-OOP-001-E2` 三模式期望同步为 `ACCESS_VIOLATION_ERROR`。
- **证据**：`/tmp/b22priv.old8` 三模式 `ACCESS_VIOLATION_ERROR 无法访问类 'Secret' 的 private 成员 'code'`；`ErrorSurfaceCrossModeBatchTests` 6 例、`ClassesConformanceTests` 44 例通过。

### 1.8 异步边界三条（代理 async，2026-12-13）

- **finally 内 await 完成时序**：解释器 `RunStandard` 在无异常穿越时暂存并摘除待完成的 return/break/continue 标志，finally 完整执行后再恢复（finally 自身的完成优先）。三模式逐行一致：`catch=boom / in-catch=catch / in-finally=finally cleaned=true / work=true / breakFinally=12`。
- **defer 内 await**：裁决为解析期 `SYNTAX_ERROR`（defer 无挂起点，解释器会在函数退出时截断剩余语句）。`ParserContext` 记录 defer 体作用域深度，嵌套函数/lambda 不受影响。
- **match 守卫内 await**：裁决为解析期 `SYNTAX_ERROR`（守卫求值时 match 目标在求值栈上，IL 无法挂起；重写守卫 CFG 成本过高）。两处守卫解析登记作用域深度。
- **证据**：`/tmp/b22fin.old8`、`/tmp/b22defer.old8`、`/tmp/b22guard.old8` 三模式一致；`AwaitPlacementCrossModeTests` 3 例通过。
- **残余风险**：取消了 `-f`/`-vm` 原先可用的 defer/守卫 await（换取三模式同阶段同错误）；`changes/Todo.md` 已登记两处相邻问题（IL catch 后 CLR 原文、解释器 `ErrorLangValue` 无 `.ToString()`）。

### 1.9 错误对象文本与模块别名导入（主分支手工收口，2026-12-13）

- **错误对象 ToString**：解释器 `ErrorLangValue` 补齐 `ToString()` 实例方法，三模式 `catch (e)` 后输出与 `PrintLine(e)` 相同的语言层文本（此前解释器无该方法，IL/VM 走 CLR）。回归 `CaughtErrorToString_MatchesLanguageTextAcrossModes`。
- **文件模块别名（VM）**：`import "mod" as m` / `lazy import "mod" as m` 此前 VM 不发绑定指令，读别名报 `NAME_ERROR`。现统一发 `GetModuleSymbol(ModuleObjectSymbol)` + `StoreGlobal`；`LoadedModule` 对无显式模块对象的文件模块返回 `VmModuleValue` 符号视图，VM 的 `GetField`/`CallMethod` 按导出符号解析闭包并直接调用。标准库别名仍走既有 `UnifiedModule` 路径。
- **条件导入（IL）**：块内 `import ... as alias` 只做模块解析、不登记 `local.ModuleAliases`，别名读取报「变量未声明」；`VisitImportStatement` 在别名未登记且存在解释器上下文时补做同口径登记。`if` 的两条分支在三模式都按实际分支生效。
- **动态导入裁决**：`dynamic import` 依赖运行时路径解析，IL/VM 无对应指令；按 Todo 认可选项保留解释器独有并登记 MODE_SUPPORT，不统一删除。
- **证据**：探针 `/tmp/b22lazy`（42/42 三模式）、`/tmp/b22cond`（`[DEBUG] hi`）、`/tmp/b22cond2`（`Production mode`）、`/tmp/b22dyn`（仅 `-f` 可用）；`ModuleImportCrossModeBatch22Tests` 3 例、`ErrorSurfaceCrossModeBatchTests` 7 例通过。见 test.md §8.50。

### 1.10 补充：finally 完成状态回归与反向切片（2026-12-13）

- **finally 完成状态**：§1.8 先摘除待完成标志再恢复的写法让 `try { return 1 } finally { break }` 在解释器返回 999（IL/VM 为 1）。修回既定契约：finally 自己的 `return` 覆盖待完成状态，待完成的 `return` 优先于 finally 内的 `break`/`continue`。`FinallyCompletionSemanticsTests` 6 例、探针 `/tmp/b22finret` 三模式 `1/1`。
- **defer await 测试阶段**：`AsyncUnsupportedAwaitTests.AwaitInsideDefer_ReportsClearError` 改为断言解析期拒绝（`Build` 与 `Compile` 两阶段都纳入），与 §1.8 的三模式同阶段裁决一致。
- **反向切片**：IL/VM 省略起点/终点时固定取正向默认（0 / `int.MaxValue`），负步长循环为空；现改为运行时按步长方向补边界（反向 `length-1` → 哨兵 `-1`），VM 步长 0 统一报 `INVALID_OPERATION_ERROR`。`CollectionSemanticsCrossModeTests` 9 例（新增反向切片与零步长）、探针 `/tmp/b23slice`、`/tmp/b23slice0`。见 test.md §8.51。

## 2. 并行代理

| 代理 | 条目 | 结果 |
|------|------|------|
| async | 异步边界三条（finally 完成、defer await、守卫 await） | 第二次派发生效：补丁 `/tmp/b22-async.patch` 已合入（§1.8），主分支复验三模式一致 |
| import | `lazy import ... as` 别名等两项 | 代理两次达 150 轮上限未产出补丁；主分支手工完成 VM 符号视图与 IL 块级别名登记（§1.9），两项 Todo 已勾选 |
| collections | 混合拼接、集合相等、VM `SortBy` 比较器 | 已合入（§1.5），补丁 `/tmp/b22-collections.patch`，冲突已手工收敛并复验 |
| reflection | 缺失类型 `GetType`、接口 `IsInterface`、`GetAllTypes`、`baseClass` | 已合入（§1.4），补丁 `/tmp/b22-reflection.patch` 主分支复验通过 |

## 3. 合并与验证（2026-12-13）

- **构建**：`dotnet build Old8Lang.sln -c Release` 通过。
- **默认档全量**（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`）：
  Parser 957、Conformance 996、Runtime 209、Backends 2029 通过 + 2 跳过、Libraries 109、LanguageServer 556、Integration 148；
  `failures`、`knownFailures`、`knownDefectRecovered`、`infrastructureErrors` 均为空，EXIT:0。
- **严格档**（`O8_CONFORMANCE_STRICT=1`）：992 通过 / 4 失败，失败仅 `API-MOD-VECTOR-STATIC-N1`、`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` 四条已知缺陷，无 UNEXPECTED_PASS。
- **场景目录**：`python3 tests/Tools/update_scenario_catalog.py` 写入 848 条目，`uncoveredScenarios=0`。
- **提交**：本地提交 `fix: 收口异步边界、模块别名导入与反向切片（批次 22 后 10 项）`，未推送。
