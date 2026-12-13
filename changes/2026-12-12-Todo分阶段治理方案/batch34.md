# 第三十四批：显式 `this.method()` 字段回退（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 2036 | 解释器中显式 `this.method()` 改本类字段后，调用方方法结束时 `SyncFieldsFromExecutionScope` 用调用方旧局部值把字段覆盖回去（`/tmp/b30m/m3.old8` 输出 `after=1/final=1`，IL/VM 为 `2/2`） | **解释器**：`AnyLangValue.CallMethod` 在接收者正是调用方 `this`、选中方法为非静态且实现为普通 `FuncLangValue`（非泛型、非生成器、无捕获作用域）时，直接在调用方作用域运行方法体，与既有裸调用（隐式 this）路径一致；非本类接收者、泛型方法与生成器仍走嵌套 `ExecuteMethod`。 |
| 回归 | 全量门禁暴露 `ConstructorRetainedTests.Constructor_ChainingInitialization_CallsOtherConstructor`：4 参 `init` 内 `this.init(name, price)` 直接运行后，内层 `this.category <- "General"` 的字段镜像按名向上命中外层 `init` 的 `category` 形参，改为 `"General"`（期望 `"Electronics"`） | **解释器**：`SetField` 的字段镜像改走新增的 `VariateManager.SetFieldBinding`——只写字段克隆帧（`FieldBindingScopeDepth`），不再按名向上更新最近绑定；帧深度无效时退回 `SetCore`。`SuperProxy` 建好字段帧后补 `MarkFieldBindingScope`，镜像不落到克隆里的外层字段帧。 |

## 2. 证据

**探针（`/tmp/b34/`）**

| 探针 | 场景 | 修复前 `-f` | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `this_field.old8` | `run()` 内 `this.inc()` 改字段后打印 `x` 与 `a.x` | `after=1` / `final=1` | `2/2` 三模式一致 |
| `this_return.old8` | `twice()` 内两次 `this.add(n)`，局部 `first`/`second` 承接返回值 | `36` / `total=0` | `36/6` 三模式一致 |
| `this_recursive.old8` | 递归 `this.down(n-1)+1` | `3` | `3` 三模式一致 |

修复前证据用 HEAD 版本运行时（临时还原 `AnyLangValue.cs` 构建 Debug）复现；修复后证据用当前工作区 Debug 构建。

**用例说明**

`this_return.old8` 最初把局部命名为 `a`/`b`，与顶层变量 `a` 同名，触发解释器既有动态作用域语义（方法体赋值向上找到全局绑定即写全局，已登记 Todo 2056），导致顶层 `a` 被改写成 Int。该现象与本批缺陷无关，探针与回归用例改用 `first`/`second`。

**回归**

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/ExplicitThisMethodCallCrossModeTests.cs` 3 例：字段回写（`after=2/final=2`）、返回值累加（`36/6`）、递归（`3`），三模式逐行一致。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~ExplicitThisMethodCallCrossModeTests|FullyQualifiedName~ImplicitThisMethodCallCrossModeTests|FullyQualifiedName~InheritedFieldRedeclarationCrossModeTests|FullyQualifiedName~MixinRetainedTests|FullyQualifiedName~ClassMethodArgumentConversionTests|FullyQualifiedName~LegacyItemsAndCrossModeConsistencyTests"`：25/25 通过。

**构造链回归（本次补修）**

- 失败项：`Old8Lang.Tests.Interpreter.Classes.ConstructorRetainedTests.Constructor_ChainingInitialization_CallsOtherConstructor`，断言 `category2`：期望 `"Electronics"`，实际 `"General"`。
- 原因：直接运行分支下，内层 `init` 的 `this.category <- "General"` 经 `SetField` 的 `manager.Set` 按名向上写，命中外层 4 参 `init` 的 `category` 形参。
- 定向复验：`--filter "FullyQualifiedName~ConstructorRetainedTests|FullyQualifiedName~ExplicitThisMethodCallCrossModeTests|FullyQualifiedName~BareStaticNameCrossModeTests"` 9/9 通过；全量 Backends Debug 除环境相关的 `CircularReferenceTests.RecursionDepth_WithinLimit_ExecutesSuccessfully`（Debug 下 `TryEnsureSufficientExecutionStack` 提前触发，Release 通过）外无失败。

## 3. 门禁

见 test.md §8.69。

## 4. 遗留

- 解释器动态作用域（方法体赋值可写同名全局）仍存在，见 Todo 2056。
- 泛型方法与生成器的显式 `this.method()` 仍走嵌套 `ExecuteMethod`，本批未纳入（现有用例未覆盖字段回写场景）。
