# 第四十一批：实例方法裸名静态字段三模式统一（2026-12-13）

## 1. 修复清单

| 问题 | 处置 |
|---|---|
| 实例方法体内裸名读写的静态字段在解释器落到方法帧副本 | `FuncLangValue.Execution` 的静态成员注入改为「注入当前值快照 + 函数出口写回」：静态字段不再每次调用重新求值初始表达式，改为 `TypeTemplate.GetStaticVariableValue` 取类型级当前值；退出时（含 `defer` 之后）把与方法帧绑定不同的值经 `SetStaticMember` 写回，与嵌套静态调用已写入的值按引用相等跳过。形参同名时按 IL/VM 惯例遮蔽静态字段，不注入也不写回。 |

## 2. 证据

探针 `/tmp/b42/static_bare.old8`（两个实例共享静态计数）：

| 模式 | 修复前 | 修复后 |
|---|---|---|
| `-f` | `1 / 1 / 0` | `1 / 2 / 2` |
| `-il` | `1 / 2 / 2` | 不变 |
| `-vm` | `1 / 2 / 2` | 不变 |

探针 `/tmp/b42/shadow.old8`（形参遮蔽 + 方法内裸名赋值）：

| 模式 | 修复前 | 修复后 |
|---|---|---|
| `-f` | `3 / 3 / 5 / 5`（形参值被写回静态字段） | `3 / 7 / 5 / 5` |
| `-il` / `-vm` | `3 / 7 / 5 / 5` | 不变 |

## 3. 回归

`tests/Old8Lang.Tests.Backends/Compiler/Classes/StaticFieldBareNameCrossModeTests.cs`（3 例，三模式同跑）：

1. `BareStaticReadWriteInInstanceMethod_SharedAcrossInstances`：`1/2/2/2`；
2. `ParameterShadowingStaticField_DoesNotWriteBack`：`3/7`；
3. `BareAssignment_AndQualifiedRead_ShareStorage`：`5/5`。

定向（含 mixin 静态、裸名命名实参等既有族）18/18 通过。

## 4. 遗留

- **mixin 静态字段的裸名形态三模式仍不一致**：`mixin MC { static count }`、`class MA with MC { func inc() { count <- count + 1 } }` 为 `-f` `1/2/2`、`-il` `1/2/0`（写不分类级存储）、`-vm` `NAME_ERROR`。批次 40 的 mixin 静态回归继续使用限定名 `MC.count`。已在 `changes/Todo.md` 另记「mixin 静态字段裸名」条目。
- 本批只改解释器；IL/VM 的常规类裸名行为原已正确。
