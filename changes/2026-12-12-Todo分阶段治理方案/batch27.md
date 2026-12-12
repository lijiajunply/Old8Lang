# 第二十七批：嵌套具名函数捕获、Vector 实参契约与两处回归补齐（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 147 | IL 类方法体内嵌套具名函数捕获方法局部变量报「变量未声明」 | `ClassInitRuntimeExtensions.DeclareMethodInternal` 的方法 `LocalManager` 补 `OwnBody = funcValue.BlockStatement`，闭包预扫描可见同块后续赋值；仅编译路径使用该属性 |
| 402 | 解释器不支持泛型类体内 `Counter<T>.count` 静态访问 | 已在 `80560cbe` 修复（类型实参为本类类型参数且非调用时回退原始 `TypeTemplate`，静态字段赋值走同名分支，模板与特化共享 `_staticVariableValues`）；本次补三模式回归 |
| 845 | 解释器忽略零参实例方法的多余实参 | 已在 `778d0c81` 修复（`NativeAnyLangValue.Dot` 经 `TryBindNativeArguments` 做元数校验）；本次补三模式回归 |
| 850 | Vector 构造/静态工厂非法实参错误类型不一致 | `NativeAnyLangValue.Dot` 在泛化 catch 前新增 `catch (ArgumentException)` → `ArgumentError`，8 类非法实参统一 `ARGUMENT_ERROR` |
| 153 | IL 类方法体内自递归嵌套具名函数报跨模块 token 错误 | 批次 20 的自引用槽位已覆盖，探针三模式一致，条目作废 |

## 2. 证据

**IL 嵌套具名函数捕获方法局部（Todo 147）**

- 探针 `/tmp/b27_t147b.old8`（实例方法 `c.run()`）三模式均 `5`；静态调用形态 `C.run()` 的 -vm 报 `METHOD_NOT_FOUND` 属另一既有差异，不与本缺陷混同。
- 回归 `ClassMethodNestedNamedFunctionLocalCaptureTests` 7 例：最小复现、lambda 对照、形参捕获、写回、双闭包共享、声明先于赋值、与 `this` 共存。
- 提交 `c21eeada`。

**泛型类体内静态访问（Todo 402）与自递归嵌套函数（Todo 153）**

- 探针 `/tmp/b27_t402.old8` 三模式 `1 2`；`/tmp/b27_t147_153.old8` 三模式 `7`。
- 回归 `GenericStaticMemberCrossModeTests.TypeParameterStaticAccess_UntypedField_PrintsSameOutputAcrossModes`；该类标 `[Collection("Sequential")]`，IL 编译提示按出现位置剥离（并行 Console 捕获下首行判断会漏）。
- 提交 `c21eeada`（回归与 147 同批）。

**Vector 实参契约（Todo 845/850）**

- 探针 `/tmp/b27_t845.old8` 三模式 `caught=4`；`/tmp/b27_t850.old8` 三模式 `caught=8`，全部 `ARGUMENT_ERROR`。
- 回归 `VectorNativeStaticCrossModeTests.ZeroParameterMethods_ExtraArguments_CaughtCounterAndRecovery_AllModes`（含状态恢复）、`VectorInvalidArgumentContractCrossModeTests` 10 例、库级 `VectorInvalidArgumentTests` 7 例。
- 提交 `0600896d`。

## 3. 提交

- `c21eeada` IL 类方法内嵌套具名函数可捕获方法局部变量
- `0600896d` Vector 非法实参统一为语言参数错误

## 4. 遗留

- 非 Vector 实例方法多余实参仍被解释器忽略：`d.Keys(1)`、`i.ToString("X")`，见 `changes/Todo.md`。
- `CollectionLengthAlias_CallableAcrossModes` 偶发因 IL 编译提示未过滤失败，见 `changes/Todo.md`。
- IL 类方法体内泛型嵌套具名函数仍报跨模块 token 错误（Todo 159），本批未触碰。
