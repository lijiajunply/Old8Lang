# IL 补齐用户自定义运算符重载与三端对齐 — 设计方案

## 核心设计决策

1. **`LangObject` 语义对齐**：
   - `_eq(object? other)` 默认返回 `ReferenceEquals(this, other)`；重写 `object.Equals(object? obj) => obj is not null && _eq(obj)`，使动态 `object.Equals` 自动触发 `_eq`。
   - 提供 `LangObject.SafeEquals(LangObject? left, object? right)` 统一处理 `left == null` / `right == null` 后再调用 `_eq`。
   - 新增虚方法 `_neg()` 与 `_not()`；未定义运算符默认抛出语言级 `InvalidOperationError`（三端均可在 `try/catch` 中一致捕获）；提供 `EnsureBoolResult(object?, string)` 校验动态返回值为 `bool`。
2. **显式虚方法重写桥接（`DefineMethodOverride`）**：
   - 当用户运算符方法签名与 `LangObject` 虚方法不完全一致时，生成 `Private | Virtual | Final | HideBySig | NewSlot` 桥接方法 `__op_bridge_<name>` 并显式 `DefineMethodOverride` 绑定到 `LangObject.<name>`，避免同名同参不同返回类型的反射歧义，并保证继承多态正确。
   - 同时接入普通类（`ClassInitRuntimeExtensions`）与泛型特化类（`GenericClassSpecializer`，默认基类改为 `LangObject`）。
3. **类型推断与 IL 发射返回类型严格一致**：
   - `TypeInferenceVisitor` 与 `NumericBinaryOpHelper` / `CompilerVisitor` 共享 `ResolveOperatorReturnType(Type receiverType, string methodName, LocalManager local)`：通过虚调 `LangObject.<op>` 保持多态，再按推断出的具体返回类型发射 `Castclass` / `Unbox_Any`，使链式运算与后续成员调用无需退化为动态反射。
4. **动态 `object` 运行期分派**：
   - `IlDynamicArithmetic`、`IlDynamicComparison`、`IlIndexHelper` 优先识别运行期 `LangObject` 并路由到对应虚方法。
5. **解释器与 VM 对齐**：
   - 解释器 `AnyLangValue` 新增 `Negate()` / `LogicalNot()`；`InterpreterVisitor` 一元分支接入。
   - VM `VirtualMachine` 新增 `TryCallUnaryOperatorMethod`、`NegSlow`、`OpCode.Not` 对象的 `_not`，以及 `OpCode.GetIndex` / `OpCode.SetIndex` 对 `BytecodeObjectInstance` 的 `_getitem` / `_setitem` 支持。
