# 执行清单

- [x] 新增 `FieldNotDeclaredError`（`Old8Lang.Runtime/Error/Runtime/RuntimeError.cs`）
- [x] 解释模式 `AnyLangValue.SetField` 字段缺失改抛该错误
- [x] IL 模式 `this.member <- ...` 字段缺失改抛该错误（并修复栈不平衡）
- [x] IL 诊断还原泛型类原始类名（`Box` 而不是 `Box_Int32`）
- [x] VM `BytecodeCompiler` 记录全局变量类型、查询形参/函数返回类型
- [x] VM 按实参静态类型推断泛型函数类型实参并生成特化
- [x] VM 支持省略类型参数的泛型类实例化（按 `init` 形参推断）
- [x] 防递归：编译器级 `TryBeginSpecializingFunction` / `EndSpecializingFunction`（visitor 级集合无效，递归特化会栈溢出）
- [x] 嵌套泛型调用作为推断来源（`wrap(identity(42))`）
- [x] 前向引用的被调函数按登记的返回注解推断
- [x] 泛型函数体内的显式 `f<T>(...)` 先替换当前特化映射
- [x] 新增回归测试（跨模式 4 条 + VM 4 条）
- [x] 更新 `Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`、`changes/Todo.md`、旧 test.md 补记
- [x] 默认档单测全绿
