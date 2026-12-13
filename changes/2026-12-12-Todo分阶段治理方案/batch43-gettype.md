# 第四十三批：按名 `GetType("X")` 的类型值语义与 IL/VM 桥接修复（2026-12-13）

对应 Todo：`changes/Todo.md`「IL/VM 类型表达式 `GetType("User")` 求值失败——裁决带字符串参数的类型表达式在 IL/VM 的支持面，或统一报可捕获的语言错误。」

## 1. 现状（修复前，三模式实测）

`GetType` 本身早已按名返回语言类型值，三模式直接使用并无差异：

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `GetType("User")`（`User` 已声明） | `User` | `User` | `User` |
| `GetType("User").Name` | `User` | `User` | `User` |
| `GetType("int")` / `.Name` / `.IsPrimitive()` | `Int` / `Int` / `true` | 同 | 同 |
| `GetType("NoSuch")` 的 `catch (e)` | `caught:INVALID_OPERATION_ERROR` | 同 | 同 |
| `TypeOf(u).Name`、`TypeOf(1).Name` | `User` / `Int` | 同 | 同 |
| `GetType("User") == "User"` | `true` | 同 | 同 |

解释器的确切语义是**类型值**（`TypeLangValue`）：`PrintLine` 显示类型名，`.Name` 同值，内建类型可继续
调用 `IsPrimitive()`，且可与类型名字符串比较。该语义与批次 40 裁决的 `v.GetType()`（无参）一致，合理可保留。

真正失败的场景是**类型值作为实参穿过模块/静态类桥接**。用标准库 `Csv` 与扩展库 `Database` 复现：

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `Csv.WriteCsv(path, GetType("User"))` | `ARGUMENT_ERROR`（宿主二维表校验） | `INVALID_OPERATION_ERROR`「类型表达式求值失败」 | 同 IL |
| `Database.QueryAll(1, GetType("User"))` | `RUNTIME_ERROR`「ORM 实例无效」 | `INVALID_OPERATION_ERROR`「类型表达式求值失败」 | 同 IL |

## 2. 裁决

采用方案 1：**三模式对齐解释器语义**（按名返回类型值），不改成统一报错。理由：

- 直接使用的语义三模式已经一致，没有需要废弃的宿主泄漏；
- 「类型表达式求值失败」不是 `GetType` 的语义问题，而是桥接实现把已经求值的类型值又当成待求值表达式；
- 改成统一报错会破坏 `GetType("X").IsPrimitive()`、类型值比较、类型值反射等既有可用能力。

## 3. 根因与修复

**根因**：IL（VM 同路）对模块/静态类调用走解释器桥接（`IlRuntimeFunctions.InvokeInstance`）——
实参已编译成运行期值（如 `new TypeLangValue("User")`），再重建 `Instance` 交给 `UnifiedModule.Dot` →
`FuncLangValue.RunCore` → `expr.Accept(interpreter)`。解释器的 `VisitTypeLangValue` 只处理
`new TypeLangValue(expression)` 的「待求值」形态；值形态 `_expression == null`，`?.Accept` 得 null，
于是抛「类型表达式求值失败」。`GetType("User")` 本身没有问题，是它作为实参时被二次求值。

**改动**：

1. `Old8Lang.Interpreter/Visitors/InterpreterVisitor.Values.cs`：
   `VisitTypeLangValue` 对值形态（`_expression is null`）直接返回节点，只有表达式形态才回算。
2. `Old8Lang.Runtime/Runtime/ReflectionHelper.cs`：新增 `GetTypeChecked(object?)`——IL 的任意实参桥接入口，
   非字符串实参给出与解释器一致的 `INVALID_OPERATION_ERROR`「类型名必须是字符串」。
3. `Old8Lang.Runtime/GlobalFunctions/Implementations/Reflection/GetTypeFunction.cs`：
   - IL 改为加载实参（值类型先装箱）后调用 `GetTypeChecked`；此前按 `string` 形参直接发射，
     `GetType(123)` 会生成无效 IL（IL001）；
   - VM 的非字符串实参由裸 `InvalidOperationException` 改为语言 `InvalidOperationError`；空串不再算
     「实参类型错误」，改走「找不到类型」路径，与解释器/IL 一致。

## 4. 探针（修复后，三模式逐行一致）

`probe_final.old8`：

```
User            // TypeOf(u).Name
Int             // TypeOf(1).Name
User            // GetType("User")
User            // .Name
true            // == "User"
Int             // GetType("int")
Int             // .Name
true            // IsPrimitive()
caught:INVALID_OPERATION_ERROR   // GetType("NoSuch")
caught:INVALID_OPERATION_ERROR   // GetType(123)
```

桥接场景修复后：

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `Csv.WriteCsv(path, GetType("User"))` | `ARGUMENT_ERROR` +「data 要求二维列表…实际为 字符串」 | 同 | 同 |
| `Database.QueryAll(1, GetType("User"))` | `RUNTIME_ERROR`「ORM 实例无效」 | 同 | 同 |

（`Database.QueryAll` 的 ORM 入口仍是宿主专用、语言侧必然失败，见 API_REFERENCE §4.11；
本批只保证类型值能到达与解释器相同的宿主校验，不再在语言层先失败。）

## 5. 回归

- `tests/Old8Lang.Tests.Backends/Compiler/GetTypeByNameCrossModeTests.cs`（4 例）：
  用户类/内建类型名与 `TypeOf` 三模式输出、未知类型名可捕获错误码、非法实参（int/null/空串）可捕获错误码、
  类型值作模块桥接实参三种模式都到达宿主校验。
- 既有 `GetTypeNameCrossModeTests`（4 例，无参 `v.GetType()` / `TypeOf`）通过。
- Conformance：`ApiGlobalFunctionsConformanceTests` 30 例、`ApiValueInstancesConformanceTests` 21 例通过。
- 全量 `tests/Old8Lang.Tests.Backends`：见下方实测记录。

## 6. 门禁与测试记录

```text
dotnet test tests/Old8Lang.Tests.Backends --filter "GetTypeByNameCrossModeTests|GetTypeNameCrossModeTests"
Passed! - Failed: 0, Passed: 8, Skipped: 0, Total: 8

dotnet test tests/Old8Lang.Tests.Conformance --filter "FullyQualifiedName~ApiGlobalFunctionsConformanceTests"
Passed! - Failed: 0, Passed: 30, Skipped: 0, Total: 30
dotnet test tests/Old8Lang.Tests.Conformance --filter "FullyQualifiedName~ApiValueInstancesConformanceTests"
Passed! - Failed: 0, Passed: 21, Skipped: 0, Total: 21

dotnet test tests/Old8Lang.Tests.Backends（全量）
Passed! - Failed: 0, Passed: 2262, Skipped: 2, Total: 2264

dotnet test tests/Old8Lang.Tests.Runtime（全量）
Passed! - Failed: 0, Passed: 212, Skipped: 0, Total: 212
```

本批未跑七项目全量 PR 门禁（改动集中在反射全局函数与解释器类型值求值，Backends 全量 + Conformance 反射相关用例已覆盖）。

## 7. 遗留

- `GetType("X")` 交给宿主时仍是类型名字符串（不是 `System.Type`），因此 `Database` / `Serialization`
  的宿主专用入口依旧无法由语言侧调用——这是批次 41 的既定裁决，不在本批范围。
