# switch 表达式与冒号继承：需求

状态：方案草案，未实施。日期：2026-12-12。

## 1. 目标

用户要求先出方案，并明确继承关系为“一个基类、多个接口、多个 mixin”。本方案将三种关系统一放进冒号列表，同时保留旧写法。

```old8
result <- switch value {
    case 0 -> "zero"
    case n:int if n > 0 -> "positive"
    default -> "other"
}

// Base 是类，Drawable 是接口，Logger、Serializable 是 mixin
class A : Base, Drawable, Logger, Serializable {
}

// 兼容写法继续有效
class Legacy extends Base implements Drawable with Logger, Serializable {
}
```

## 2. switch 表达式契约

- 新推荐写法是前缀 `switch value { case pattern -> expression }`，`match` 保留为等价别名；不额外引入后缀 `value switch`、`=>` 或省略 case 的写法。
- 沿用所有既有模式：值、绑定、通配符、范围、元组、类型及守卫、列表和对象；保持匹配顺序、绑定作用域和异常契约。
- 目标只求值一次，选择首个命中分支，只执行命中分支结果；`default -> e` 等价于 `case _ -> e`。无匹配仍沿用 Match 的既有错误。
- 支持赋值、返回、实参和嵌套等表达式位置。空分支、默认分支顺序等边界以既有 Match 实测结果为准，不趁改名增加穷尽性检查。
- 旧 switch 语句继续使用 `case value { ... }` 和 `default { ... }`，行为不变。
- 语句位置直接以 switch 开头时仍按旧 switch 语句解析；独立丢弃表达式结果可写 `(switch value { case _ -> 1 })`，实施时验证括号表达式语句通路。
- 不允许在同一个结构中混写箭头分支与块分支；诊断定位到实际错误 token。

## 3. 冒号列表契约

- 按符号实际声明种类识别 class、interface、mixin，不根据命名惯例或首项位置猜测。
- 最多一个 class 基类，任意多个接口、任意多个 mixin；允许仅接口或仅 mixin。抽象基类沿用原有能力。
- 基类可处于任意位置，示例推荐“基类、接口、mixin”的排列。同类项目保留源码相对顺序，尤其不排序 mixin。
- 成员覆盖、冲突、接口校验、super 和 mixin 字段合并沿用旧写法，通过新旧成对测试固定，不新增类多继承。
- 拒绝多个类基类、重复项、未知类型、不可继承类型、自继承和循环关系。语法错误由 Parser 拒绝，类型关系错误由各模式的类型绑定阶段拒绝，保留既有错误阶段差异。
- 一个类头选择冒号形式或旧形式；拒绝 `class A : B implements I`、`class A extends B : I` 等混写。旧 `extends / implements / with` 组合完整保留，不增加弃用警告。
- 首期只扩展 class（包含既有修饰符），interface/mixin 自身声明的继承写法保持原状。
- 泛型基类保留原有能力，列表项保留类型实参。接口/mixin 泛型只接受旧能力支持的范围，不默默丢弃实参，也不在此扩展泛型系统。
- 保持类头现有 where 位置，例如 `class A<T> where T: Constraint : Base<T>, I, M { ... }`；解析器必须区分约束冒号与继承冒号。此次不另加类头末尾 where 形式。
- 类型可见性、导入和前向引用沿用旧写法，不为分类而执行类体或提前实例化。

## 4. 验收与边界

三模式中新旧写法行为等价，旧 switch 语句无回归；覆盖错误位置、泛型、继承成员、接口、mixin 顺序和字段隔离。同步测试目录、语法清单、LSP/编辑器和正式文档，通过默认门禁。本轮只产出方案，不修改语言实现，也不将新语法写成已发布能力。
