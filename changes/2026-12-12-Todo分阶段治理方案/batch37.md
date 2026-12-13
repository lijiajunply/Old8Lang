# 第三十七批：内置实例方法元数、VM 裸名命名实参、IL 装饰器实参与循环作用域复核（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 2044 | 内置实例方法的多余实参口径不一致：`i.ToString("X")` 在 `-il` 泄漏宿主 `NULL_REFERENCE_ERROR`、`-vm` 输出 `2A`；`i.Equals(42, 1)` 在 `-il` 静默 `false`、`-vm` 抛裸 `Parameter count mismatch.` | **IL/VM**：建立「按语言声明形参元数绑定」契约。IL 在 `DotOperatorILHelper` 的静态/实例两条路径与反射回落前，按 `InstanceMethodRegistry` 的声明最大元数（`params` 视为无限）及同名 CLR 重载最大形参数校验，超出即抛语言级 `ArgumentError`；VM 在原生实例方法分派与 CLR 重载回落处同口径校验，并把 `TargetParameterCountException` 兜底桥接为 `ArgumentError`。`ToString` 不开放 CLR 格式化重载。注册表新增 public `TryGetDeclaredMaxArgumentCount`。 |
| 1684 | IL 装饰函数作为实参与 async 装饰器共存时报 `NAME_ERROR` | **Runtime**：`FuncLangValue.Run` 此前把调用方 `IsFunc` 置 true 后未还原，装饰器求值返回后顶层随后的函数声明被登记为局部变量而非 `ImportInfos`，IL 装饰器转发委托 `IlRuntimeFunctions.InvokeByName` 按名查找失败。`restoreCallerState`（正常与异常路径）恢复 `IsFunc`。 |
| 2079 | VM 实例方法体内「裸名实例方法 + 命名实参」报 `NAME_ERROR` | **VM**：`BytecodeVisitor.Values` 的隐式 this 分支去掉 `namedCount == 0` 限制，命名值紧跟位置实参压栈，`CallMethod` 操作数携带 `namedArgNames`，由 VM 按形参名重排并校验；位置实参与显式 `this.method(...)` 路径不变。 |
| 1678 | 函数内循环变量覆写同名顶层变量 | **复核结案**：当前版本不复现。C 风格与 for-in 循环变量均在函数内独立绑定，三模式循环结束后保持顶层 `i=100`；函数体内语句赋值改写同名顶层变量属已登记的动态作用域条目（Todo「解释器函数/静态方法可见调用者局部变量」），不在本条范围。 |

## 2. 证据

**探针**

| 探针 | 场景 | 修复前 | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `/tmp/b31/tostring_x.old8` | `i.ToString("X")` | `-il` NULL_REFERENCE_ERROR、`-vm` `2A` | 三模式 `ARGUMENT_ERROR`：方法 'ToString' 期望最多 0 个参数，实际提供了 1 个 |
| `/tmp/b31/equals_extra.old8` | `i.Equals(42, 1)` | `-il` `false`、`-vm` `Parameter count mismatch.` | 三模式 `ARGUMENT_ERROR`：方法 'Equals' 期望最多 1 个参数，实际提供了 2 个 |
| `/tmp/b37/legal2.old8` | 合法零/一元调用 `ToString`/`Substring`/`ToUpper`/`IndexOf`/`Length` | — | 三模式 `42` / `hello` / `HELLO WORLD` / `4` / `11`，逐行一致 |
| 装饰器实参用例（回归内联） | async 装饰器在前、`@syncDec` 装饰函数作实参 | `-il` NAME_ERROR | 三模式 `Assert.Equal(11, apply(base, 5))` 通过 |
| `/tmp/b36/inst_named.old8` | 实例方法体内 `mul(a: 2, b: 3)` 裸名调用 | `-vm` NAME_ERROR | `7/7/7` |
| `/tmp/b37/loop_scope.old8` | C 风格 for 循环变量与同名顶层 `i` | — | 三模式 `0` `1` `2` `100` |
| `/tmp/b37/loop_scope3.old8` | `for i in [0, 1, 2]` 与同名顶层 `i` | — | 三模式 `0` `1` `2` `100` |

**元数契约裁决**

内置实例方法按语言侧声明的形参表绑定，不因 CLR 存在同名重载而放宽：多余实参一律可捕获 `ARGUMENT_ERROR`（IL 为编译期，解释器/VM 为运行期），且错误消息统一为「方法 'X' 期望最多 N 个参数，实际提供了 M 个」。合法调用（含 `Substring(0, 5)` 这类带实参的声明内调用）不受影响。

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/BuiltinInstanceMethodArityCrossModeTests.cs` 3 例：`ToString` 多余实参拒绝、`Equals` 多余实参拒绝、合法调用三模式输出一致；同时把仓库内仅断言解释器的 `IntToString_ExtraArgument_InterpreterRejects` 移除（由三模式用例取代）。
- `BareInstanceNamedArgsCrossModeTests` 7 例（裸名命名实参、混排、逆序、private、父类继承、子类重写、静态回落防回归）。
- `DecoratedFunctionAsArgumentCrossModeTests` 2 例（有/无 async 装饰器 + 装饰后函数作实参）。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~BuiltinInstanceMethodArityCrossModeTests|FullyQualifiedName~BareInstanceNamedArgsCrossModeTests|FullyQualifiedName~DecoratedFunctionAsArgumentCrossModeTests|FullyQualifiedName~ExtraArgumentRejectionCrossModeTests|FullyQualifiedName~BareStaticNameCrossModeTests|FullyQualifiedName~StaticBareNameNamedArgsCrossModeTests|FullyQualifiedName~ExplicitThisMethodCallCrossModeTests"`：23/23 通过。

**全量门禁暴露的回归与修复**

首次全量门禁（Release）在 `GenericStaticMemberCrossModeTests` 失败 2 例：裸泛型类名静态调用 `Box.put(5)` / `Box.id("s")` 在 `-il` 报 `变量 'Box' 未声明`。根因是元数守卫给静态路径加了 `IsUserClassReceiver(leftType)` 限制，而裸泛型类名的接收者静态类型是 `object`（默认特化要到后续分支才解析），于是被挡回实例路径。修复：静态路径额外放行「`LangId` 且名字命中 `LocalManager.GenericClasses` 模板」的裸泛型类名；内置值类型接收者（`int`/`string`）仍被守卫挡住。补修后定向复跑（含 `GenericStaticMemberCrossModeTests` 共 30 例）全通过。

## 3. 门禁

见 test.md §8.72。

## 4. 遗留

- 类方法命名实参的默认值补全在 `TryEmitBuildingClassMethodCall` 中未实现（缺少参数时编译期 `ArgumentError`），`this.method(a: ...)` 与裸名形态一致；现有用例未覆盖，未在本批扩展。
