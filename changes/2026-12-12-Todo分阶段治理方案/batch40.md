# 第四十批：方法重载与嵌套类、GetType 契约、mixin 与模块别名（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 方法重载与嵌套类在 VM/IL 受限 | `MethodOverloadList` 在 VM 被当作字段初值求值，报「不支持非常量默认参数表达式」；同名同元数重载按名字取首个并命中内联缓存；IL 把嵌套类 `TypeTemplate` 当字段求值（`InvalidCastException`），且从未生成嵌套类型 | **VM**：重载登记为方法，新增 `SelectOverloadedMethod`/`ScoreOverload`/`AcceptsArity`（元数 + 注解类型打分），内联缓存以 `CountAcceptingOverloads` 守卫。**IL**：`CompileNestedClasses` 递归生成嵌套类型并登记短名别名；`ClassInitRuntimeExtensions.DefineFields` 跳过 `TypeTemplate`。 |
| IL 对联合类型形参调用 `GetType()` 生成非法 IL；值的 `GetType().Name` 三模式返回宿主类型名 | `-f` 返回 `IntLangValue` 等包装器名，`-il`/`-vm` 返回 `Int32` 等宿主名 | **统一为语言语义**：新增 `ValueTypeGetTypeMethod`，语言层 `v.GetType()` 返回与 `TypeOf(v)` 等价的类型值；`TypeLangValue` 增加 `Name`（同 `Value`）；IL 对无参 `GetType()` 发射 `ReflectionHelper.TypeOf`（用户类显式声明同名方法时保留用户实现），动态接收者与 null 走同一口径；VM 类实例/空引用同样返回类型值。 |
| mixin 静态成员、MRO 与覆盖三模式不一致 | `mixin C with A, B` 的 MRO 在 IL/VM 报错；mixin 静态成员在 VM 失败、IL 生成无效程序；类覆盖 mixin 方法在 VM 失败 | **IL**：`MergeMixinMembers` 按「自身 > `with` 靠后 > 靠前 > `extends` 父 mixin」合并；静态字段读写走 `ldsfld`/`stsfld`（含运算赋值路径，根因是 `EmitOperationSetValueToIl` 未判 `IsStatic`，静态方法里压 `ldarg.0` 导致 invalid program）。**VM**：mixin 列表按优先级登记；静态成员登记为同名外壳类（`DeclareMixinStaticHolder`），读写走类元数据；方法查找沿类继承链按优先级深度优先展开 mixin。 |
| 模块导入后全局变量作用域不一致 | 文档未规定模块顶层变量是否提升；IL 的模块别名成员（`a.f()`/`a.payload`）全部解析到后导入模块的同名符号 | **裁决**：普通 `import "mod"` 提升模块导出（含顶层变量），同名按导入顺序后者覆盖；选择性导入按导入时的值拷贝到别名；模块别名成员按各自模块快照解析。VM 的变量提升现状已一致（探针 `21/42`）；**IL** 新增模块别名导出快照（`ModuleAliasExports`、`FileModuleExports.Variables/VariableTypes`、`LocalManager` 槽位），`DotOperatorILHelper` 按别名查快照。 |

## 2. 证据

**方法重载/嵌套类**（`/tmp/probe-55869c8f/`，三模式逐行一致）

| 探针 | 修复前 | 修复后 |
|---|---|---|
| `overload.old8` | VM NotSupportedException | `3/6/int/str` ×3 |
| `nested.old8` | VM NameError / IL InvalidCast | `7/7` ×3 |
| `nested_instance.old8` | - | `5` ×3 |
| `nested_two_level.old8` | - | `21` ×3 |

**GetType**

| 探针 | 修复前 | 修复后三模式 |
|---|---|---|
| 联合注解形参 `v.GetType().Name` | `-f` `IntLangValue`、`-il`/`-vm` `Int32` | `Int`/`String`/`Bool` |
| `TypeOf(v).Name` | 未提供 `Name` | 同 `GetType().Name` |
| 用户类实例 | 宿主包装器名 | 类名（`Point`） |
| 用户类自声明 `GetType()` | - | 保留用户实现（`custom`） |

**mixin**（`/tmp/b40/`，三模式逐行一致）

| 探针 | 修复前 | 修复后 |
|---|---|---|
| `mixin_static.old8` | `-vm` 失败、`-il` invalid program | `1 2 2` ×3 |
| `mixin_mro.old8`（`with A, B`） | `-il`/`-vm` 报错 | `B` ×3 |
| `mixin_override.old8` | VM 失败 | `class` ×3 |

**模块别名**（`/tmp/b40probe/`）

| 探针 | `-f` | `-il` 修复前 | `-il` 修复后 | `-vm` |
|---|---|---|---|---|
| `mm.old8`：`a.f()/b.f()/a.payload/b.payload` | `10 20 10 20` | `20 20 20 20` | `10 20 10 20` | `10 20 10 20` |
| 普通导入读模块顶层变量 `helpValue` | `21` | `21` | `21` | `21` |

## 3. 回归

- `tests/Old8Lang.Tests.Backends/Compiler/Classes/OverloadDispatchAndNestedClassCrossModeTests.cs`（5 例）。
- `tests/Old8Lang.Tests.Backends/Compiler/GetTypeNameCrossModeTests.cs` 4 例：基本类型/联合形参/集合/用户类/用户自声明方法优先级。
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/MixinStaticAndMroCrossModeTests.cs` 5 例：mixin 静态字段与方法、MRO 后者优先、类覆盖、父 mixin 成员、两个类共享静态计数。
- `tests/Old8Lang.Tests.Backends/Compiler/Modules/ModuleImportScopeCrossModeTests.cs` 6 例：普通导入提升变量、选择性导入拷贝、后导入覆盖、别名快照、缺失符号可捕获、标准库命名空间。
- 各 worktree 全量 Backends 均 0 失败；master 定向 255/255 通过。

## 4. 门禁

全量 PR 门禁通过（EXIT=0，runId `20261213T031539Z-76157f8b`，七项目 5244 例 / 5242 通过 / 2 跳过 / 0 失败），见 test.md §8.75。

## 5. 遗留

- 实例方法内不写类名访问静态字段（裸名）三模式仍不一致（解释器按值复制到方法作用域），已记入 `changes/Todo.md`「批次 40 验证顺带发现」。
- IL 对被导入模块里「函数体读取本模块顶层变量」仍是编译期错误（`GlobalVariableAnalysis` 不进入内联模块），属既有已登记限制。
