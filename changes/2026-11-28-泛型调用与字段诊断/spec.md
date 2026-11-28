# 泛型调用与字段声明诊断

## 背景

「2026-11-28 类型推断演进」在收尾时把两个跨模式缺口记进了 `changes/Todo.md`：

1. 类字段只在 `init` 里 `this.x <- ...`、类体没有声明时，IL 模式运行期报
   `Common Language Runtime detected an invalid program`，解释模式报
   `ATTRIBUTE_ERROR: 类型 'C' 没有属性 'x'`；两个模式都应在编译期给出「字段未声明」的明确错误。
2. VM 后端不支持泛型用户函数的普通调用（`func second<T>(a:T,b:T)->T` 后写 `second(1, 2.5)`
   报 `METHOD_NOT_FOUND_ERROR`），`TestFiles/CompilerTests/type_inference_evolution.old8`
   的泛型片段只能跑 IL / 解释模式。

## 目标

- 解释模式与 IL 模式对「写入未在类体中声明的字段」给出同一条明确诊断，IL 不再产生非法 IL。
- 三种模式都能省略泛型函数 / 泛型类的类型参数，按实参或构造实参的静态类型推断；
  推断不出来时给出「请使用显式类型参数」的明确错误，而不是运行期「方法未找到」。
- `TestFiles/CompilerTests/type_inference_evolution.old8` 在 `-f` / `-il` / `-vm` 下输出逐行一致。

## 范围与不做

- 不做类声明期的全量字段校验（解释器仍在实例化/赋值时报错），不做继承与 mixin 字段的
  静态枚举；读未声明字段的行为保持原样（`ATTRIBUTE_ERROR`）。
- VM 保持动态字段模型：`this.x <- ...` 在 VM 下仍会动态创建字段（仅文档标注三模式差异）。
- VM 的省略推断只使用编译期可靠的静态类型来源：字面量、局部变量 / 形参 / 全局变量的类型注解、
  已编译函数的返回注解、嵌套泛型调用与当前泛型特化的类型映射。省略类型参数时暂不支持命名参数调用，
  二元运算等复合实参仍需显式类型参数。

## 验收标准

- 未声明字段：解释模式抛 `FieldNotDeclaredError`，IL 模式在编译期抛同一错误（消息含「字段 'x' 未声明」）。
- `second(1, 2.5)` 在三种模式下都返回 `2.5`；`Pair(1, 2.5)` 在三种模式下都能实例化并读到 `1` / `2.5`。
- 显式类型参数调用（`second<int>(...)`、`Pair<double>(...)`、`Box<int>()`）行为保持不变。
- 默认档单测全绿。
