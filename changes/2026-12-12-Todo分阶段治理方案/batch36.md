# 第三十六批：静态方法体裸静态名（解释器）与 IL 命名实参回落（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 2058 | 静态方法体内裸静态方法名：`-f` 报 `NAME_ERROR 名称 'f' 未定义`，`-il`/`-vm` 输出 `8` | **解释器**：`TypeTemplate.CallStaticMethod` 先 `AddChildren()` 压独立帧，再把同类静态方法（`SetLocal` 绑定函数值）与静态变量、实参临时绑定统一写进该帧，`finally` 统一 `RemoveChildren()`；方法体内裸名经 `VisitInstance` 回退命中局部绑定后调用。 |
| 2063 | IL 类体内裸静态方法名的命名实参调用：`-il` 报 `NAME_ERROR`，`-f`/`-vm` 输出 `6` | **IL**：`CompilerVisitor.VisitInstance` 命名实参分支在全局函数回落之后、解释器桥接之前，按 `InClassEnv` 的 `TypeBuilder` 解析同类方法，复用 `this.method(命名实参)` 的发射（`TryEmitBuildingClassMethodCall` 按形参名重排后直接 `call`/`callvirt`）；`TypeInferenceVisitor.VisitInstance` 同步解析该形态的返回类型。 |

## 2. 证据

**探针**

| 探针 | 场景 | 修复前 | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `/tmp/b35/static_static.old8` | 静态方法体内裸名 `f()` | `-f` NAME_ERROR | `8/8/8` |
| `/tmp/b36/named.old8` | 实例方法体内裸名 `add(a: 2, b: 3) + 1` | `-il` NAME_ERROR | `6/6/6` |
| `/tmp/b36/direct.old8` | `return add(a: 2, b: 3)` | `-il` NAME_ERROR | `5/5/5`（三模式一致） |
| `/tmp/b36/inst_named.old8` | 同类实例方法命名实参 `mul(a: 2, b: 3)` | `-il` NRE | `-f`/`-il` 为 `7`；`-vm` 仍 `NAME_ERROR`（属独立缺口，已记入 Todo「VM 实例方法体内裸名实例方法的命名实参调用」） |
| `/tmp/b36/sep_named_print.old8` | `PrintLine(add(a: 2, b: 3))` | `-il` NAME_ERROR | `5`、`9` 三模式一致 |
| `/tmp/b36/pos.old8` / `explicit.old8` / `thisnamed.old8` | 位置实参、`Calc.add(...)`、`this.add(...)` | 正常 | `6` 三模式一致 |

**IL 无效程序的定位过程**

仅补发射分支后 `Calc.compute()` 报 `invalid program`。逐层排除：常量探针（`ldc.i4 6`）仍无效，说明不是调用发射本身；对照位置实参与显式 `this.add(a: 2, b: 3)` 均正常，差异只剩类型推断。根因是 `TypeInferenceVisitor.VisitInstance` 对**命名实参**在类环境中直接回落 `ClassVar` 或 `object`，而发射端产出 `int`——`return`/实参位置按推断结果做 `unbox` 转换，运行期即崩溃。补上同一解析后，发射与推断一致，无效程序消失。

**全量门禁暴露的回归与修复**

把静态变量注入从调用方帧改为独立子帧后，`StaticMemberChainedCrossModeTests.StaticListField_InitializedByStaticMethod_MatchesAcrossModes` 在 `-f` 下由 `3` 退化为 `0`：外层静态调用（`Registry.register`）在进入时把 `initialized=false` 快照注入自己的子帧，方法体里的嵌套静态调用（`Registry.ensureInitialized`）已通过 `SetStaticMember` 把 `_staticVariableValues` 更新为 `true`；外层结束时提取循环读到仍是快照 `false` 的局部绑定，与已更新的存储值 `ReferenceEquals` 不等，于是把旧值回写覆盖。修复：注入时记录 `injectedStaticValues` 快照，提取循环先判断局部绑定是否仍与注入快照同一对象——是则方法体未改动该绑定（改动已由 `SetStaticMember` 落盘），直接跳过；只有绑定被替换成新对象时才回写。探针 `/tmp/b36/registry.old8` 修复前 `0`、修复后 `3`。

**回归**

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/StaticBareNameNamedArgsCrossModeTests.cs` 3 例：命名实参裸静态名（`6`）、静态方法体内裸名（`8`）、静态方法体内裸名带位置实参（`7`），三模式逐行一致。

**定向**

`dotnet test tests/Old8Lang.Tests.Backends -c Debug --filter "FullyQualifiedName~StaticBareNameNamedArgsCrossModeTests|FullyQualifiedName~BareStaticNameCrossModeTests|FullyQualifiedName~ExplicitThisMethodCallCrossModeTests"`：9/9 通过。

## 3. 门禁

见 test.md §8.71。

## 4. 遗留

- 类方法命名实参的默认值补全在 `TryEmitBuildingClassMethodCall` 中未实现（缺少参数时编译期 `ArgumentError`），`this.method(a: ...)` 与本次裸名形态一致；现有用例未覆盖，未在本批扩展。
