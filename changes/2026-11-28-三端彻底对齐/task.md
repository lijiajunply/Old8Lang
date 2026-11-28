# 三端彻底对齐执行清单

- [x] 1. 修复解释器泛型函数体内显式类型参数缺口
- [x] 2. 修复 IL `this.staticField <- ...` 写静态字段生成无效 IL
- [x] 3. 统一 `Assert` 异常捕获与实例 `.Sqrt()` 等边角语义
- [x] 4. VM 补齐 Mixin 字段与类字段声明一致性（`FIELD_NOT_DECLARED_ERROR`）
- [x] 5. VM 补齐静态类调用剩余限制（命名参数与裸引用静态类名）
- [x] 6. IL 补齐 `JsonSerialize` / `json` 与 `TaskCompletionSource` / `CancellationTokenSource`
- [x] 7. IL 补齐同步生成器（`yield`）
- [x] 8. `extern` 外部互操作三端对齐
- [x] 9. 全量回归测试与 `Docs/MODE_SUPPORT.md`、`changes/Todo.md` 同步收口
