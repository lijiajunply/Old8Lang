# 第二十九批：装饰器错误码、泛型推断/特化、接口运行时检查与转换/导入文案契约（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 1626 | 装饰器错误语义三模式不一致 | 装饰器结果/装饰器本身不是函数时统一抛 `TYPE_ERROR`（三处运行期包装路径：解释器 `FuncLangValue.Execution`、运行时 `FuncInitRuntimeExtensions`、`AsyncFuncInitRuntimeExtensions`）；签名不匹配统一为可捕获 `ARGUMENT_ERROR`；装饰 void 函数返回值得 6；未定义装饰器统一 `NAME_ERROR` |
| 1643 | 解释器泛型推断不覆盖列表与表达式实参 | `GenericTypeInference.GetTypeInfoFromValue` 增加数组/列表/字典字面量与一元/二元运算的**静态**类型推断（容器按 `array`/`list`/`dict` 口径；比较/逻辑/成员判定得 `bool`；数值运算沿操作数类型；`^` 等 int/double 分歧组合返回 null 不推断），推断阶段不执行表达式避免重复副作用 |
| 1648 | 泛型函数体内 `T` 类型局部注解三模式不一致 | 解释器 `VariateManager.ResolveGenericAnnotation` 按当前 `CurrentFunctionTypeArgumentMapping` 替换局部变量/循环变量/解构目标的注解；IL `GenericTypeResolver.ResolveAnnotation` 按特化映射替换，支持可空/泛型/联合结构；VM `BytecodeVisitor.Generics` 同步使用映射后的注解 |
| 1606 | IL 布尔 `.ToInt()` 返回垃圾值 | `ValueTypeToIntMethod` 改为与 `ToBool/ToDouble/ToChar` 同口径：先 `IlValueBridge.EmitLoadWrapped` 包装接收者，再由 helper 返回原生 `int`（`GetReturnTypeInternal => typeof(int)`） |
| 1601 | 断言失败消息引号格式三模式不一 | `AssertHelper` 的消息模板统一经 `VMValueFormatter.FormatValueForDisplay` 渲染（字符串带引号、布尔小写）；VM 的 `DisplayAssertValue` 同步改用该口径 |
| 1621（部分） | 接口 `is`/`as` 三模式不一致 | IL 新增 `IlInterfaceRegistry`（类 → 类名 + `implements` + `mixin` 名集合，运行时沿 CLR `BaseType` 链匹配），`TypeCheckILHelper` 的 `is`/`as` 对接口目标走注册表；解释器 `ClassMetadata.IsAssignableTo` 改为沿父类 `TypeTemplate` 链判定；IL `as` 转换失败返回 null 而非抛 `InvalidCastException`；VM `as` 对已知类型名失败返回 null |
| 1566（部分） | 选择性导入同名符号提升顺序与别名 | IL 模块体内联期间允许覆盖已登记符号（与解释器/VM 的「后导入覆盖先导入」一致）；新增 `LocalManager.FileModuleExports`：首次内联前后做符号表差异快照，缓存命中或别名导入时按该模块自身导出的符号解析 `import { x as y }`，不再读取已被覆盖的实时符号 |

## 2. 证据

**装饰器错误语义（Todo 1626）**

- 三模式探针：非函数装饰器结果 `TYPE_ERROR`；包装函数签名不匹配 `ARGUMENT_ERROR`；装饰 void 函数输出 `6`；合法装饰器输出 `10`。
- 回归 `DecoratorErrorSemanticsCrossModeTests` 7 例；`DecoratorInterpreterRetainedTests` / `DecoratorCompilerRetainedTests` 同步调整预期错误码。

**解释器泛型推断（Todo 1643）**

- `identity([1,2,3])`、`identity(intVal + 2)` 等列表/表达式实参三模式输出一致；`identity(add)`（无法推断的实参形态）三模式均报「无法推断泛型函数 'identity'」，`PrintLine(add(2,3))` 三模式一致。
- 回归 `GenericInferenceArgumentShapesRetainedTests` 3 例。

**泛型体内类型参数局部注解（Todo 1648）**

- 显式/隐式类型参数、列表局部、可空注解三模式一致；`struct` 约束违反三模式 `TYPE_ERROR`。
- 回归 `GenericBodyLocalAnnotationSpecializationTests` 5 例。

**IL 布尔 `.ToInt()` 与断言消息（Todo 1606/1601）**

- `(s == "hi").ToInt()`、`true.ToInt()`、`false.ToInt()`、`2.9.ToInt()` 三模式输出 `1/0/1/0/3`。
- `Assert.Equal("x","y")` 三模式消息均为 `断言失败: 期望值 '"x"' 但实际为 '"y"'`。
- 回归 `ValueConversionAndAssertMessageContractTests` 2 例。

**接口 `is`/`as`（Todo 1621 部分）**

- 探针：类实现接口后 `m is Runnable` 三模式 `true`；未实现为 `false`；`as` 成功取到 `7`、失败为 `null`。
- 回归 `InterfaceRuntimeCheckRetainedTests` 5 例（含接口变量赋值、`is` 否定、`as` 失败为 null、mixin 计入可赋值名）。
- 未覆盖：接口类型参数（`Box<int>` 实现形态）与模块导出的接口运行时检查，留待后续批次。

**选择性导入提升顺序与别名（Todo 1566 部分）**

- `/tmp/b29/mod/m1.old8`（两个模块导出同名 `greet`，后导入者生效）：三模式均 `from B`。
- `/tmp/b29/mod/m2.old8`（`greet as greetA` / `greet as greetB`）：三模式均 `from A` / `from B`。
- 回归 `SelectiveImportOrderCrossModeTests` 1 例（三模式同跑，VM 显式指定 `baseDirectory` 以按源码目录解析相对模块）。
- 未覆盖：模块函数引用模块级变量在 IL 报「变量未声明」（m3）；命名空间别名成员访问在 IL 只按同名符号展开（m4）。两项均留在 Todo 1566。

**定向回归**

`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~InterfaceRuntimeCheckRetainedTests|FullyQualifiedName~ValueConversionAndAssertMessageContractTests|FullyQualifiedName~SelectiveImportOrderCrossModeTests"`：8/8 通过。

## 3. 提交

- 本批修复与回归测试随本文件同次提交；文档（Todo/CHANGELOG/MODE_SUPPORT/本文件/test.md）随后单独提交。
- 多 Agent 输出（接口运行时检查、转换/断言契约）均已移植到 master 并独立复验，未直接合并 agent 工作树。

## 4. 遗留

- IL：模块函数引用模块级变量报「变量未声明」（m3）；命名空间别名成员访问按同名符号展开（m4，Todo 1566）。
- 接口类型参数与模块导出接口的运行时检查（Todo 1621 剩余部分）。
- 装饰器与 async 同时存在时装饰函数作为实参的 IL `NAME_ERROR`（Todo 1671，本批未触及）。
