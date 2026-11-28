# 方案与取舍

## 1. 未声明字段

- **解释模式**：字段声明只来自类体（`TypeTemplate.Variates`），`AnyLangValue.SetField`
  在 `FieldDefinitionTable` 查不到字段时抛新的 `FieldNotDeclaredError`
  （错误码 `FIELD_NOT_DECLARED_ERROR`），消息带字段名、类名与「请在类体中声明字段」的建议。
  不在类声明期做 AST 扫描：`BlockStatement` 没有子节点枚举工具，继承 / mixin 字段容易误报。
- **IL 模式**：`CompilerVisitor.Statements.cs` 的 `this.member <- ...` 分支原先在字段查不到时
  **已经压入 `this` 却直接 `return`**，求值栈不平衡，运行期才炸成 `invalid program`。
  现在查不到字段即抛 `FieldNotDeclaredError`；泛型类的方法在特化类型（`Box_Int32`）上编译，
  诊断里通过 `GenericClassSpecializations` 反查特化 key（`Box$Int32`）还原成用户写的类名。
- **VM**：保持动态字段模型，未改。

## 2. VM 泛型函数 / 泛型类的省略类型参数

- 普通调用实际走 `BytecodeVisitor.Values.cs::VisitInstance(Instance)`（`CallExpression`
  经 `SyntaxAdapters.VisitCallExpression` 适配成 `Instance`；`BytecodeVisitor.Expressions.FunctionCall.cs`
  是遗留路径），在类实例化分支前识别 `IsGenericClass`，在普通调用分支前识别 `IsGenericFunction`。
- 推断：按构造函数 / 形参的注解模式（`T`、`List<T>` 等形状）匹配实参的**静态类型名**；
  同一类型参数重复出现时按数值提升合并（int + double -> double），无法统一的组合直接判定失败。
  静态类型来源：字面量（新 AST 的 `ScalarLiteralExpression`，不是 `IntLangValue` 等旧值类）、
  `LangId.AssumptionType`、`GetLocalType`、新增的 `GetParameterType`、新增的 `GetGlobalVariableType`、
  函数声明的返回类型注解（预处理阶段登记，前向引用也能用），以及嵌套的泛型调用
  （先按同一套规则推断内层类型实参，再把返回注解里的 `T` 换掉，例如 `wrap(identity(42))`）；
  最后过一遍 `ReplaceTypeParameters`，让泛型函数体内的 `T` 在特化上下文中换成实际类型。
- 生成：沿用显式调用路径的 `GenerateSpecializedFunction` / `GenerateSpecializedClass`；
  新增 `EnsureSpecializedFunction` 防重复生成。**防递归标记放在 `BytecodeCompiler` 上
  （`TryBeginSpecializingFunction` / `EndSpecializingFunction`）而不是 visitor 上**：
  `CompileFunction` 会新建 visitor 编译特化体、函数元数据也要等编译结束才登记，
  visitor 级集合同样看不到外层正在生成的特化，递归 / 互递归泛型调用会无限生成特化直到栈溢出
  （实测 `-vm` 直接以 exit 134 崩溃）。编译器级标记让内层调用先按名字发 `Call`，
  外层特化编译完成后入表，运行期按名字即可解析。
- 泛型函数体里写显式 `f<T>(...)` 时，先把类型实参按 `CurrentTypeParameterMapping`
  换成实际类型再拼特化名（否则会生成 `f$T`，运行期报 `TYPE_ERROR`）。
- 失败路径：抛 `InvalidOperationError`，消息为「无法推断泛型函数/泛型类 '<name>' 的类型参数」
  与「请使用显式类型参数调用，例如 `name<int>(...)`」。

## 备选方案

- 复用 `TypeInferenceVisitor` 做 VM 侧推断：它对 `LocalManager`（IL 专用）依赖过深，VM 没有对应结构，放弃。
- VM 运行期按实参值类型推断（与解释器一致）：需要新增运行期指令 / 特化查找逻辑，超出本次范围；
  静态推断覆盖了验收用例与常见写法，推断不出的场景已有明确报错。
