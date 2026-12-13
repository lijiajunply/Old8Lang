# 第三十五批：VM 类体内裸静态方法名回落（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 2048 | 实例方法体内写裸静态方法名 `f()`（`class A { static func f(); func poke() { return f() + 1 } }`）时，`-f`/`-il` 输出 `8`，`-vm` 报 `NAME_ERROR 名称 'f' 未定义` | **VM**：`ExecuteCallInstruction` 在位置实参与命名实参两处 `NameError` 之前新增 `TryInvokeEnclosingClassStaticMethod`：从帧函数名 `类名.方法名` 取类名前缀，`TryResolveClassByName` 命中后按名查 `StaticMethods`；命名实参先 `ArrangeArgumentsWithNamed`，再与显式 `ClassName.method(...)` 同一路径 `ValidateParameterTypes` + `CallFunction`。调用点必在类体内，private 静态方法可见。 |

## 2. 证据

**探针**

| 探针 | 场景 | 修复前 `-vm` | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `/tmp/b31/static_self.old8` | `poke()` 内裸名 `f() + 1` | `NAME_ERROR 名称 'f' 未定义` | `8/8/8` |
| `/tmp/b35/named.old8` | 裸名 `add(a: 2, b: 3)`（同类静态方法） | `6` | `6` /（IL 既有缺口，见遗留）/ `6` |
| `/tmp/b35/static_static.old8` | 静态方法体内裸名 `f()` | `8` | （解释器既有缺口，见遗留）/ `8` / `8` |

**回归**

- 新增 `tests/Old8Lang.Tests.Backends/Interpreter/Classes/BareStaticNameCrossModeTests.cs` 3 例：实例方法内裸名 public 静态方法（8）、private 静态方法（42）、带位置实参（6），三模式逐行一致。
- `StaticMemberChainedCrossModeTests` 4 例、`VMStaticMemberRetainedTests` 2 例、`GenericStaticMemberCrossModeTests` 7 例未改动。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~BareStaticNameCrossModeTests|FullyQualifiedName~StaticMemberChainedCrossModeTests|FullyQualifiedName~VMStaticMemberRetainedTests|FullyQualifiedName~GenericStaticMemberCrossModeTests"`：16/16 通过。

## 3. 门禁

见 test.md §8.70。

## 4. 遗留

- 静态方法体内的裸静态方法名在解释器仍报 `NAME_ERROR`（`-il`/`-vm` 正常），已登记「批次 35 探针顺带发现」。
- IL 的类体内裸静态方法名不支持命名实参（`-il` NAME_ERROR），已同样登记。
