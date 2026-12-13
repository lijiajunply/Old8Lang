# 第四十四批：泛型父类继承（字段初值、继承 init、解析期契约）（2026-12-13）

前三个子报告见 `batch44-ifaceargs.md`、`batch44-mixinstatic.md`、`batch44-modvars.md`；本报告补上泛型继承一组。

## 1. 修复清单

| # | Todo / 问题 | 处置 |
|---|---|---|
| 1 | VM 只能从本类（或其特化类自身）`Methods` 找 `init`，父类特化的 `init` 漏掉，实例字段停在默认值 | `SelectInheritedInitMethod` 沿 `GetClassHierarchyWithFiles`（子类 → 父类，含泛型特化父类）找最近的可接受重载；对象构造与无参构造两条路径都改用它；泛型特化表达式构造也沿 `BaseClassName` 查 `init` |
| 2 | 解释器继承来的泛型字段注解仍是父类的裸类型参数（`Base<E>` 的 `E`），实例化后按 `E` 校验报错 | `BuildMethodTableAndFieldTable` 增加类型参数替换：本类按 `TypeArgumentMapping`，父类按 `extends Base<T>` 的实参换算到父类参数名；字段表与实例方法映射同源 |
| 3 | IL 泛型特化类只有 CLR 默认值，模板字段初值（`val:T <- 3`）从不写入 | `GenerateConstructor` 接收模板，按特化映射编译本类字段初值并 `Stfld`；父类字段仍由其特化类构造负责 |
| 4 | `class C extends Box<int>`（非泛型子类直接继承泛型特化）：解释器/IL/VM 各走不同路径，无一致语义 | 解析期拒绝并提示「让子类声明类型参数」；三模式统一 `SYNTAX_ERROR` |
| 5 | `class C<T> extends Box`（省略父类实参）：解释器可用，IL/VM 父链丢失报 `ATTRIBUTE_ERROR` | 父类为泛型且省略实参时，按位置绑定到子类声明的类型参数（等价 `extends Box<T>`），三模式一致 |

## 2. 证据（`-f` / `-il` / `-vm`）

| 探针 | 场景 | 修复前 | 修复后 |
|---|---|---|---|
| p6 | 泛型父类 `Box<T>` 有 `init(v)`，`Child<T> extends Box<T>` | `5/5/0` | `5/5/5` |
| p2 | 泛型父类字段初值 `val:T <- 3`，子类 `get()`/直读/子类写回 | `3/0/3`（IL 为 0） | `3/3/3` |
| p4 | `class C<T> extends Box` | `3` / `ATTRIBUTE_ERROR` / `ATTRIBUTE_ERROR` | `3/3/3` |
| p3 | `class C extends Box<int>` | 三模式都「构造成功」（语义各异） | 三模式 `SYNTAX_ERROR`（同一提示） |
| p1 | 非泛型父类 `init` + 子类无 `init` | `7/7/7`（本就一致） | `7/7/7` |
| p8 | 三级继承、祖类 `init` | `1/1/1`（本就一致） | `1/1/1` |
| p9 | 泛型子类继承非泛型父类 | `3/3/3` | `3/3/3` |

## 3. 回归

- `tests/Old8Lang.Tests.Backends/Compiler/Classes/GenericInheritanceFieldAndInitCrossModeTests.cs`（5 例）：继承 init、泛型父类字段初值/写回、裸父类绑定、泛型特化子类继承 init、`extends Box<int>` 三模式拒绝。
- `tests/Old8Lang.Tests.Parser/Declarations/GenericInheritanceBindingParserTests.cs`（5 例）：`extends Box<int>` 拒绝；`extends Box<T>` 与 `extends Box` 可解析；非泛型继承保持可用；`class IntBox extends Box` 语法层可解析（父类是否泛型解析期不可知）。
- 全量门禁见 test.md §8.78。

## 4. 遗留

- **非泛型子类继承裸泛型父类**（`class IntBox extends Box`）：语法层无法判定父类泛型性，未拒绝；解释器给出 `3`，IL/VM 报 `ATTRIBUTE_ERROR`（类型 `IntBox` 无 `val`）。已登记 `changes/Todo.md`。
- 批次 43 探针顺带项中「VM 带实参裸调」「祖类 init」本批复测已一致（p7/p8），不再单独修。
