# 批次 48（2026-12-13）

来源：批次 44 遗留、批次 47 遗留、Todo 既有条目。共 10 项（7 修复 + 1 工具 + 2 复检/核实）。

| # | 问题 | 契约/做法 | 负责 |
|---|------|-----------|------|
| 1 | 解释器循环继承栈溢出 | 构建类表时做祖先环检测，抛可捕获 `TYPE_ERROR`（消息含「循环继承」），与 IL/VM 对齐 | 代理 I1 |
| 2 | 解释器函数/静态方法体可见调用者局部变量（动态作用域） | 裁决为词法作用域：函数体解析不到调用者局部，`-f` 与 `-il`/`-vm` 同报 `NAME_ERROR`；静态方法同样 | 代理 I1 |
| 3 | 解释器选择性导入时模块内部依赖类型（如 `BoundLoader`）无法构造 | 选择性导入加载模块自身类型表/内部绑定，不只抽取显式导出符号 | 代理 I2 |
| 4 | 解释器选择性导入的模块函数不共享模块状态（`get/inc/get` 为 `1/1`，IL/VM `1/2`） | 选择性导入复用模块存储（与别名/整模块导入口径一致） | 代理 I2 |
| 5 | IL 未注解返回值的泛型方法调用被当作无返回值 | 特化时按方法体/动态 `object` 返回，支持 `PrintLine(h.twice())` | 代理 L |
| 6 | IL 闭包捕获 + `is` 窄化的 `noMatch(42)` 算术输出垃圾值 | 捕获加载按窄化信息拆箱/走动态算术，三模式 `44,42` | 代理 L |
| 7 | `conformance_report.py --self-test` 零 KnownFailure 时无法构造 R-DEFECT-PRECISE 反例 | 自检在无 KnownFailure 行时合成一条反例行，或对缺陷基线做变异；保持 `--self-test` 在全绿/有缺陷两种运次均可判定 | 代理 T |
| 8 | `tests/Catalog` 之外的 m3（模块函数引用模块级变量在 IL 未声明）复核 | 当前 HEAD 三种导入形式（普通/选择性/别名）三模式均 `42`，确认批次 44 已收口并关闭 Todo 条目 | 代理 T |
| 9 | IL 异步 MoveNext NRE（局部类副本 + await 期间全局重绑定）复检 | 按 Todo 形状重建探针并重复运行；复现则修，未复现则记录证据保持未勾选 | 代理 T |
| 10 | IL 同步 lambda 中 await 被静默跳过复检 | 按语法重建探针（异步函数内调用含 await 的箭头函数）三模式对比；复现则修，未复现则记录证据保持未勾选 | 代理 T |

## 复现证据（2026-12-13，当前 HEAD）

- 循环继承：`-f` `Stack overflow`（`TypeTemplate.ResolveTypeTemplate` 递归）；`-il`/`-vm` `TYPE_ERROR`。
- 动态作用域：`/tmp/b48p/dyn.old8` → `-f` `5`，`-vm` `NAME_ERROR`，`-il` 编译期未定义。
- ML 选择性导入：`/tmp/b48p/ml/main.old8` → `-f` `ARGUMENT_ERROR 类型 'BoundLoader' 没有匹配 1 个参数的构造函数`，`-il`/`-vm` `kmeans-ok`。
- 模块状态：`/tmp/b48p/state/main.old8` → `-f` `1/1`，`-il`/`-vm` `1/2`。
- IL 泛型方法返回值：`/tmp/b48p/generic_method.old8` → `-il` `打印参数不能是无返回值的表达式`，`-f`/`-vm` `2`。
- noMatch：`/tmp/b48p/nomatch.old8` → `-f`/`-vm` `44,42`，`-il` `857730,42`。
- m3：`/tmp/b48p/m3/{main,main2,main3}.old8` 三模式均 `42`（已收口）。
- `--self-test`：全绿运次输出 `SELFTEST FAIL R-DEFECT-PRECISE: 证据中没有 KnownFailure，无法构造反例`。

## 验收

- 每项先探针复现，修复后三模式一致或按裁决登记。
- 针对性 xUnit 回归 + 严格档全量门禁。
- 更新 `test.md §8.82`、`changes/Todo.md`、`Docs/MODE_SUPPORT.md`（如涉及契约）、`Docs/CHANGELOG.md`（仅语法/API）。

## 实施状态（2026-12-13）

| # | 状态 | 证据 |
|---|------|------|
| 1 | 完成 | `TypeTemplate` 继承环检测；`CyclicInheritanceCrossModeTests`；探针 `cyclic2.old8` 三模式 `TYPE_ERROR` |
| 2 | 完成（裁决：词法作用域） | `DeclaringManager` + `NewGlobalScopeManager`；`LexicalScopeCrossModeTests` 15 例全过；探针 `dyn.old8` `-f/-vm` `NAME_ERROR` |
| 3 | 完成 | 选择性导入加载模块内部类型；`NativeAnyLangValue.InstanceObj` 复用；`SelectiveImportInternalTypesCrossModeTests`；探针 `ml/main.old8` 三模式 `kmeans-ok` |
| 4 | 完成 | `ModuleSystemService.UpdateFunctionCapturedScopes` 共享捕获作用域并合并导入信息；`SelectiveImportModuleStateCrossModeTests`；探针 `state/main.old8` 三模式 `1/2` |
| 5 | 完成 | `GenericClassSpecializer.ResolveMethodReturnType` / `GenericMethodSpecializer.ResolveSpecializedReturnType` 按方法体推断；`GenericMethodInferredReturnCrossModeTests`；探针三模式 `2` |
| 6 | 完成 | `EmitNarrowedCaptureCoercion`；`ClosureNarrowingCrossModeTests`；探针三模式 `44,42` |
| 7 | 完成 | 无 KnownFailure 行时内存合成反例 + 配套登记；本轮 `--self-test` EXIT=0（七类反例全部检出），常规校验 EXIT=0 |
| 8 | 完成（原形收口，新形态另记） | `/tmp/b48p/m3/*` 三模式均 `42`；嵌套导入链 IL 缺口另记 `changes/Todo.md`「批次 48 探针顺带发现」 |
| 9 | 完成（未复现） | Task C 三模式 `user! / global target: true`，IL 连跑 20 次全过；保持 Todo 未勾选并追加复检证据 |
| 10 | 完成（未复现） | Task D 三模式 `sync:1 / final:2:2 / done`，IL 连跑 20 次全过；保持 Todo 未勾选并追加复检证据 |

**回归**：`dotnet test tests/Old8Lang.Tests.Backends -c Release` → 2376 通过 / 2 跳过 / 0 失败（41s）。
