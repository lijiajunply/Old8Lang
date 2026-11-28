# 测试记录

## 1. 复现脚本（修复前）

| 场景 | 解释模式 | IL 模式 | VM |
|---|---|---|---|
| `class C` 未声明 `x`，`init` 里 `this.x <- 1` | `[ATTRIBUTE_ERROR] 类型 'C' 没有属性 'x'` | 编译成功，运行期 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.` | 正常动态建字段 |
| `func second<T>(a:T,b:T)->T` + `second(1, 2.5)` | `2.5` | `2.5` | `[METHOD_NOT_FOUND_ERROR] 方法 'second' 未找到` |
| `Pair(1, 2.5)`（泛型类省略类型参数） | `1` / `2.5` | `1` / `2.5` | `[METHOD_NOT_FOUND_ERROR] 方法 'Pair' 未找到` |

## 2. 修复后实测

### 2.1 未声明字段

```
-f  /tmp/o8repro/generic_field.old8
[FIELD_NOT_DECLARED_ERROR] 字段 'x' 未声明：类 'Box' 的类体中没有声明该字段
建议: 请在类体中声明字段，例如 `x <- 初始值` 或 `x:类型`，再在 init 或方法里赋值

-il /tmp/o8repro/generic_field.old8
[编译错误] 错误信息: [FIELD_NOT_DECLARED_ERROR] 字段 'x' 未声明：类 'Box' 的类体中没有声明该字段
```

非泛型 `class C` 同样报「类 'C'」；VM 仍正常输出 `1`（动态字段模型，见 `Docs/MODE_SUPPORT.md`）。

### 2.2 三模式输出一致性

`TestFiles/CompilerTests/type_inference_evolution.old8`（-f / -il / -vm 逐行一致）：

```
30 4 1 2.5 1 2.5 1 1.5 2.5 1 2.5 1 s int:7 other changed 2 1.5
```

其它复现：

| 脚本 | 内容 | 三模式输出 |
|---|---|---|
| `/tmp/o8repro/generic_func.old8` | 泛型函数省略类型参数 | `2.5` |
| `/tmp/o8repro/generic_class_ctor.old8` | 泛型类省略类型参数 | `5` |
| `/tmp/o8repro/pair_fields.old8` | `Pair(1, 2.5)` 读字段 | `1` / `2.5` / `3.5` |
| `/tmp/o8repro/infer_sources.old8` | 全局注解、形参注解、局部注解、混合数值 | `42` / `1.5` / `hi` / `3.5` |
| `/tmp/o8repro/call_result.old8` | 实参是带返回类型注解的函数调用 `identity(first())` | `1.5` |
| `/tmp/o8repro/explicit.old8` | 显式类型参数调用（回退检查） | `2.5` / `2` / `5` / `42` |
| `/tmp/o8repro/recursive3.old8` | 递归泛型函数 `countDown(3, 7)`（特化体内隐式调用自己） | `7` |
| `/tmp/o8repro/nested.old8` | 嵌套泛型调用 `wrap(identity(42))` / `wrap(identity("hi"))` | `42` / `hi` |
| `/tmp/o8repro/forward.old8` | 被调函数写在使用点之后（前向引用） | `ok` |
| `/tmp/o8repro/explicit_param.old8` | 泛型函数体里写 `identityExplicit<T>(value)` | IL / VM：`5` / `hi`；解释模式报「未知的类型: T」（既有缺口，已记 Todo） |

### 2.3 单元测试

```
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
Passed! - Failed: 0, Passed: 7327, Skipped: 3, Total: 7330
```

新增用例：

- `Old8Lang.Tests/Compiler/CrossModeDefectsRegressionTests.cs`
  - `GenericFunction_ImplicitTypeArguments_WorkAcrossAllThreeModes`
  - `GenericClass_ImplicitTypeArgumentsFromConstructor_WorkAcrossAllThreeModes`
  - `UndeclaredFieldAssignment_ReportsFieldNotDeclaredError`（同时断言实例错误码为 `FIELD_NOT_DECLARED_ERROR`）
  - `GenericFunction_RecursiveAndNestedImplicitCalls_WorkAcrossAllThreeModes`（递归特化 + `wrap(identity(42))`）
- `Old8Lang.Tests/VirtualMachine/Generics/VMGenericFunctionTests.cs`
  - `GenericFunction_ImplicitTypeArguments_InferredFromLiterals`
  - `GenericFunction_ImplicitTypeArguments_InferredFromAnnotatedSources`
    （全局 / 形参 / 局部变量注解，以及带返回类型注解的调用结果）
  - `GenericFunction_RecursiveImplicitCall_CompilesAndRuns`（回归：特化体里递归隐式调用不能无限生成特化）
  - `GenericFunction_ImplicitTypeArguments_InferredFromNestedGenericCall`
  - `GenericFunction_ForwardReferencedCallee_InferredFromDeclaredReturnType`
  - `GenericFunction_ExplicitTypeArgumentInsideGenericBody_ResolvesCurrentMapping`

架构边界测试：`dotnet test --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` →
**73 通过 / 0 失败**。

## 3. 已知限制

- VM 的省略推断依赖静态类型来源；`a <- 1` 这类无注解变量作为实参时（全局变量本身没有类型注解）
  推断不出，会报「请使用显式类型参数」。解释模式的运行期推断不受此限。
  （不给无注解局部变量记「由初值推断的类型」：VM 会用 `GetLocalType` 对后续赋值做 `IsType` 校验，
  记下来会让动态重赋值出错。）
- 二元运算（`second(1 + 2, 2.5)`）、强制转换等复合实参仍推断不出，需要写显式类型参数；
  嵌套泛型调用已支持（见上表）。
- 解释模式在泛型函数体里写显式类型参数（`relay<T>` 里 `id<T>(v)`）会报「未知的类型: T」，
  IL 与 VM 正常；这是解释器原有的类型实参求值缺口，已记入 `changes/Todo.md`。
- 数值提升只统一「推断出的类型实参」，不改写实参值：`half(1, 2.5)`（`a / 2`）在 VM 与解释模式
  里仍是整数除法得 `0`，IL 因 CLR 调用签名要求把实参转成 `double` 得 `0.5`。
  这是 IL 静态转换与动态模式「保留原值」的既有差异（显式 `second<double>(1, 2.5)` 同样如此），
  本次未改运行期值语义。
- VM 省略类型参数时暂不支持命名参数调用（明确报错）。
- 解释模式的未声明字段诊断发生在实例化/赋值时，不是类声明期。
- `TestFiles/CompilerTests/type_inference_evolution.old8` 保持原位置（原为 IL 验收用例），
  现同时用作三模式手工验收脚本，未复制第二份。
