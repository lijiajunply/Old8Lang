# 第二十二批：异步边界、导入语义、集合语义与反射元数据

日期：2026-12-13
状态：实施中（主分支已合入 3 项；四个并行代理分别处理异步/导入/集合/反射条目）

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

## 2. 并行代理

| 代理 | 条目 | 结果 |
|------|------|------|
| async | 异步边界三条（finally 完成、异常传播、VM 等待） | 两次达到 150 轮上限，worktree 仅剩未验证的 `TryStatementRuntimeExtensions`/`VMValueFormatter` 片段，未合入；待重新派发 |
| import | `lazy import ... as` 别名等两项 | 达到 150 轮上限，worktree 无改动，未产出补丁；待重新派发 |
| collections | 混合拼接、集合相等、VM `SortBy` 比较器 | 已合入（§1.5），补丁 `/tmp/b22-collections.patch`，冲突已手工收敛并复验 |
| reflection | 缺失类型 `GetType`、接口 `IsInterface`、`GetAllTypes`、`baseClass` | 已合入（§1.4），补丁 `/tmp/b22-reflection.patch` 主分支复验通过 |

## 3. 合并与验证

（待批次完成后补齐）
