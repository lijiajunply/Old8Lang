# IL 补齐用户自定义运算符重载与三端对齐 — 执行清单

- [x] Runtime：`LangObject` 语义对齐（`_eq`、`Equals`、`SafeEquals`、`_neg`、`_not`、`EnsureBoolResult`、`InvalidOperationError`）
- [x] Runtime：`ClassInitRuntimeExtensions` 与 `GenericClassSpecializer` 统一显式桥接重写与 `LangObject` 基类
- [x] Runtime：`IlDynamicArithmetic`、`IlDynamicComparison`、`IlIndexHelper` 接入 `LangObject` 动态分派
- [x] Runtime：`TypeInferenceVisitor` 补齐 `LangObject` 二元/一元/索引返回类型推断
- [x] Runtime：`AnyLangValue` 补齐 `Negate()` 与 `LogicalNot()`
- [x] Compiler：`NumericBinaryOpHelper`、`ComparisonOpHelper`、`CompilerVisitor` 补齐二元/一元/索引发射与 `!=`/`null` 安全
- [x] Interpreter：`InterpreterVisitor.Expressions` 接入 `_neg` / `_not`，`InterpreterVisitor.Statements` 补齐未定义 `_setitem` 报错
- [x] VirtualMachine：`NegSlow`、`OpCode.Not`、`OpCode.GetIndex` / `OpCode.SetIndex` 接入 `_neg` / `_not` / `_getitem` / `_setitem`
- [x] Tests：新增三端一致性测试 `OperatorOverloadTests.cs`，全量测试与 `.old8` 三模式实测通过
- [x] Docs：更新 `MODE_SUPPORT.md`、`Old8Lang_Grammar.md`、`CHANGELOG.md`、`Todo.md` 与 `test.md`
