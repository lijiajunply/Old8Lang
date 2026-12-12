# 第二十六批：VM 泛型变量实参、宿主集合绑定与泛型类静态调用（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1595 | VM 无法从变量实参推断泛型类型参数 | `TryInferTypeArgumentNames` 对编译期取不到静态类型的类型参数改用动态占位 `any`，生成 `f$any` 特化并跳过约束校验；VM 动态执行下与解释器按实际值实例化的结果一致 |
| 631 | `Math.VectorAdd` 嵌套列表参数直接强转宿主 `double[][]`/`double[]` 失败 | `VectorAdd` 改为 `params object[]`：单个二维列表按内层每行拆成向量，其余按实参逐个转 `double[]`；维度不符/非数值/非列表抛带参数名的 `ArgumentException`，原生调用层把 `ArgumentException`/`InvalidCastException` 包装为语言 `ArgumentError` |
| 1905 | 泛型类静态方法 `Counter<int>.bump()` / `Counter.bump()` 跨模式不一致 | 裁决裸类名按类型参数全取 `object` 的默认特化解引用（与显式特化共享静态存储）；IL 新增 `TryResolveDefaultGenericSpecialization` + `TryEmitUserStaticMethodCall`，约束不接受 object 时报可读编译错误；VM 无代码改动，原失败来自 `static function` 非法声明 |

## 2. 证据

**VM 泛型变量实参（三模式）**

- 探针 `/tmp/probe_vmgen.old8`（`identity(intVal)`、`identity(strVal)`、`identity<int>(intVal)`、`pair(intVal, strVal)`）三模式逐行一致：`42 / hey / 42 / 42|hey`。
- 列表实参 `identity(listVal)`：`-il`/`-vm` 输出 `[1, 2, 3]`；`-f` 仍报「无法推断泛型函数」，属解释器既有局限，已登记 `changes/Todo.md`。
- 回归：`VMGenericImplicitVariableArgumentTests` 5 例；Backends 全量 2091 通过 / 2 跳过（含新增用例）。
- 提交：`fab145b4` 虚拟机泛型函数支持变量实参的类型推断。

**Math.VectorAdd 语言集合（三模式）**

- 探针 `/tmp/b26_vectoradd.old8`：`Math.VectorAdd([[1.0, 2.0], [3.0, 4.0]])` → `[4, 6]`；行不等长、含非数值、非列表三类非法实参分别在语言 `try/catch` 中计为 1/2/3；`-f`/`-il`/`-vm` 输出一致。
- 回归：`MathLibVectorAddTests` 8 例（库级直接调用与非法形态）、`MathVectorAddListArgumentTests` 2 例（跨三种模式执行）。
- 提交：`4d5bae5e` Math.VectorAdd 接受语言二维列表并包装实参错误。

**泛型类裸类名静态调用（三模式）**

- 探针 `/tmp/b26_genericstatic.old8`：两次 `Counter.bump()` → `1 2`，`Counter.count` → `2`，`Counter<int>.count`/`bump()` → `2 3`，裸类名写 `10` 后 `Counter<int>.count`/`bump()` → `10 11`；三模式逐行 `1 2 2 2 3 3 10 11 11`。
- 回归：`GenericStaticMemberCrossModeTests` 3 例、`GenericClassRetainedTests` 6 例；Backends 全量 2096 通过 / 2 跳过，0 失败。
- 提交：`5d9b94e5` IL 泛型类裸类名静态方法按默认 object 特化调用。

## 3. 提交

- `fab145b4` 虚拟机泛型函数支持变量实参的类型推断
- `4d5bae5e` Math.VectorAdd 接受语言二维列表并包装实参错误
- `5d9b94e5` IL 泛型类裸类名静态方法按默认 object 特化调用

## 4. 遗留

- 解释器泛型推断不覆盖列表与表达式实参（`GetTypeInfoFromValue` 只认基础值与类实例），见 `changes/Todo.md`。
- 泛型函数体内 `y:T` 局部变量注解在 `-f`/`-vm` 未按特化替换，见 `changes/Todo.md`。
- `public static function f()` 的 `function` 被当作伪静态字段、方法退化为实例方法，见 `changes/Todo.md`。
- 裸类名静态调用给 `T` 形参传实参时解释器/VM 不按 object 接受，见 `changes/Todo.md`。
