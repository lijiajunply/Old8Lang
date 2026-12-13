# 第三十三批：静态方法链式调用与静态 List 字段三模式补齐（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1542 | 静态方法体内链式调用同类静态方法（`Calculator.square(Calculator.add(3, 2))`、`Calculator.multiply(x, x)`）与经静态初始化方法建立的静态 List 字段，在 `-vm` 正常；解释器报 `NAME_ERROR 名称 'x' 未定义`，IL 抛 `NotSupportedException`（`TypeBuilder.GetMethods` 在 `CreateType` 前不可用） | **IL**：`TryEmitUserStaticMethodCall` 遇到仍在构建的 `TypeBuilder` 时直接返回 null，由 `GenerateRegularInstanceMethodCall` 的 `TypeBuilder` 分支按 Pass 1 预登记的 `MethodBuilder`（`LocalManager.TryResolveBuildingMethod`）发射静态 `call`，不再反射枚举方法。**解释器**：`TypeTemplate.CallStaticMethod` 先在调用者作用域求值位置/命名实参，再以 `__o8_static_arg_N` 临时绑定注入隔离的执行管理器（压入独立帧、`finally` 弹出），静态方法体仍看不到调用者局部变量。**顺带**：批次 31 记录的类体内显式 `A.f()`（IL）缺口随之修复。 |

## 2. 证据

**探针（`/tmp/b33/`）**

| 探针 | 场景 | 修复前 | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `chain.old8` | `Calculator.square(Calculator.add(3, 2))`，`square` 内调 `Calculator.multiply(x, x)` | `-f` `NAME_ERROR 名称 'x' 未定义`；`-il` `NotSupportedException: The invoked member is not supported before the type is created.`；`-vm` 25 | 25 / 25 / 25 |
| `static_list.old8` | `Registry` 静态 `list<string>?` 字段经 `ensureInitialized()` 建立后注册 3 项 | `-f` 3；`-il` 同一 `NotSupportedException`；`-vm` 3 | 3 / 3 / 3 |
| `chain_arg.old8` | 静态方法体内 `Calculator.add(x, 10)`，实参是外层静态方法形参 | — | 15 / 15 / 15 |
| `inst_static.old8` | 实例方法内 `Calc.add(this.v, x)` | — | 7 / 7 / 7 |
| `/tmp/b31/static_self_explicit.old8` | 类体内显式 `A.f()` | `-il` `NotSupportedException` | 8 / 8 / 8 |
| `/tmp/b33/isolation.old8` | 静态方法体引用调用者局部 `y` | — | `-f` 5（既有动态作用域）、`-il` 编译期拒绝、`-vm` `NAME_ERROR`；登记为独立待办 |

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/StaticMemberChainedCrossModeTests.cs` 4 例：链式静态调用（25）、静态 List 字段（3）、静态方法形参作实参（15）、实例方法内 `this` + 形参实参（7），三种模式逐行一致。
- `VMStaticMemberRetainedTests` 2 例与 `GenericStaticMemberCrossModeTests` 7 例未改动，全部通过。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~VMStaticMemberRetainedTests|FullyQualifiedName~GenericStaticMemberCrossModeTests|FullyQualifiedName~StaticMemberChainedCrossModeTests"`：13/13 通过。

## 3. 门禁

见 test.md §8.68。

## 4. 遗留

- VM 实例方法体内的裸静态方法名（`poke()` 里写 `f()`）仍报 `NAME_ERROR`，已并入批次 31 条目剩余待办。
- 解释器具名函数/静态方法体可见调用者局部变量（动态作用域），与 IL/VM 的词法解析不一致；单独登记在「批次 33 探针顺带发现」。
