# 第三十二批：裸类名静态调用按 object 特化绑定 `T`（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1982 | `Box.put(5)`（形参注解为 `T`）在 `-f`/`-vm` 报 `TYPE_ERROR 期望 T，但得到 int`；`Num.bump()`（`T : struct`，签名不含 `T`）在 `-f`/`-vm` 静默返回 1，与 IL 的「默认 object 特化不满足约束就拒绝」不一致 | **解释器**：`TypeTemplate.CallStaticMethod` 在泛型类原名模板上执行静态方法前绑定类型映射——显式调用取 `TypeArgumentMapping`，裸类名取「全部类型参数 → object」并逐条跑 `GenericConstraintValidator`；映射写入临时管理器的 `CurrentFunctionTypeArgumentMapping`，`FuncLangValue` 的形参校验按 object 接受任意实参；约束拒绝时抛 `TypeError`，措辞与 IL 同口径并提示写显式类型实参。**VM**：新增 `EnsureSpecializedClass`/`ResolveGenericTypeArgumentNames`，显式 `Box<int>.静态方法` 由 `VisitGenericInstanceExpression` 加载特化类元数据（原实现忽略类型实参直接加载外壳），裸类名 `Box.静态方法` 由 `TryCompileBareGenericStaticCall` 在 Dot 分派前拦截并按 `T → object`（嵌套泛型上下文取 `CurrentTypeParameterMapping`）路由到特化元数据；静态存储仍与外壳共享，约束拒绝时包装为与 IL 同口径的可读 `TypeError`。 |

## 2. 证据

**探针（`/tmp/b32/`）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `box_put.old8` | `Box.put(5)` | `5` | `5` | `5` |
| `box_put2.old8` | `Box.put(5)` + `Box<int>.put(7)` + `Box<string>.put("x")` | `5 7 x` | `5 7 x` | `5 7 x` |
| `exp_int.old8` / `exp_str.old8` / `exp_inta.old8` | `Box<int>.put(7)`（含先构造 `Box<int>()` 的写法）、`Box<string>.put("x")` | `7` / `x` / `7` | 同左 | 同左 |
| `static_field.old8` | 裸与显式交替调用 `bump()` 后读两种形态的静态字段 | `1 2 2 2` | `1 2 2 2` | `1 2 2 2` |
| `ret_t.old8` | 返回注解也是 `T`：`Box<int>.id(3)` 与裸 `Box.id("s")` | `3 s` | `3 s` | `3 s` |
| `num_bump.old8` | `T : struct` 且签名不含 `T` 的裸调用 `Num.bump()` | `TYPE_ERROR 泛型类 'Num' 的泛型约束不接受默认 object 特化；请显式写出类型实参…` | 同左（编译期，宿主把 `object` 格式化为 `Object`、方法名占位为 `方法`，沿用批次 26 既有文案） | 同左（运行期） |
| `num_int.old8` | 显式 `Num<int>.bump()` | `1` | `1` | `1` |

**回归**

- `tests/Old8Lang.Tests.Backends/Interpreter/Classes/GenericStaticMemberCrossModeTests.cs` 新增 3 例：
  - `GenericStaticMethodWithTypeParameterParameter_MatchesAcrossModes`（裸 + int + string 三形态，输出 `5 7 x`）；
  - `GenericStaticMethodWithTypeParameterReturn_MatchesAcrossModes`（`T` 同时出现在返回注解，`3 s`）；
  - `BareStaticCall_ConstraintRejectingObject_ThrowsReadableErrorInAllModes`（三模式均含「默认 object 特化」与 `Num<int>` 提示，显式 `Num<int>.bump()` 三模式输出 `1`）。
- 既有 4 例（含批次 26 的裸类名共享静态存储、类体内 `Counter<T>.count`）未改动，全部通过。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~GenericStaticMemberCrossModeTests"`：7/7 通过。

## 3. 门禁

见 test.md §8.67。

## 4. 遗留

- IL 的裸类名约束错误文案里方法名占位仍写作 `方法`、类型名格式化为 `Object`（批次 26 既有文案），与解释器/VM 的 `bump`/`object` 不完全一致；属文案细节，未在本批扩大改动。
- 批次 31 记录的「类体内显式 `A.f()`（IL）与裸静态名（VM）」缺口仍待处理，本批只覆盖 `类名.静态方法(...)` 调用形态。
