# 第四十四批：接口泛型实参、mixin 静态字段、模块存储与泛型继承（2026-12-13）

四个代理并行，子报告：`batch44-ifaceargs.md`、`batch44-mixinstatic.md`、`batch44-modvars.md`、`batch44-inherit.md`。

## 1. 修复清单

| # | 问题 | 子报告 |
|---|---|---|
| 1 | `is/as` 目标接口名带泛型实参（`b is Container<int>`）：解释器按实参求值、IL 返回原值、VM 裸异常 | `batch44-ifaceargs.md` |
| 2 | mixin 静态字段在实例方法体内裸名读写：IL 落到实现类副本、VM 编译期 `NAME_ERROR`（含 mixin 自身与父 mixin 方法体） | `batch44-mixinstatic.md` |
| 3 | IL 不同模块同名顶层变量共用裸名槽位；VM 模块函数写回顶层变量不持久 | `batch44-modvars.md` |
| 4 | VM 泛型特化子类漏掉父类特化 `init`，字段停在默认值 | `batch44-inherit.md` |
| 5 | 解释器继承来的泛型字段注解未按 `extends` 实参替换 | `batch44-inherit.md` |
| 6 | IL 泛型特化类构造不写模板字段初值 | `batch44-inherit.md` |
| 7 | `class C extends Box<int>` 三模式语义各异 | `batch44-inherit.md` |
| 8 | `class C<T> extends Box` 省略父类实参：IL/VM 父链丢失 | `batch44-inherit.md` |

## 2. 回归

- 接口泛型实参：`InterfaceGenericArgumentTargetCrossModeTests`（179 行，覆盖 `is`/`is not`/`as`、非接口泛型目标）。
- mixin 静态字段：`MixinStaticFieldBareNameCrossModeTests`（201 行，含 mixin 自身与父 mixin 方法体）。
- 模块存储：`ModuleTopLevelVariableCrossModeTests` 新增 3 例（同名隔离、写回持久、后导入覆盖裸名）。
- 泛型继承：`GenericInheritanceFieldAndInitCrossModeTests`（5 例）与 `GenericInheritanceBindingParserTests`（5 例）。

## 3. 门禁

见 test.md §8.78。

## 4. 遗留

- 解释器选择性导入的导出函数不共享模块状态（`import { get, inc }` 后 `get/inc/get` 与 IL/VM 不同）。
- 非泛型子类继承裸泛型父类（`class IntBox extends Box`）：解析期不可判定，IL/VM 仍报 `ATTRIBUTE_ERROR`。
- 其余见各子报告「遗留」段与 `changes/Todo.md`。
