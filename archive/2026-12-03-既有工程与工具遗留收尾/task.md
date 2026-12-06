# 任务清单：既有工程与工具遗留收尾

## 进度总览

- [x] 建立 `changes/2026-12-03-既有工程与工具遗留收尾/` 变更文档（`spec`/`design`/`plan`/`task`）
- [x] 1. 修复 `TestFiles/InterpreterTests/async_simple_test.old8` 过期硬编码时间戳断言
- [x] 2. 修复 `old8lang init` 脚本模板与 `RunCommand` 前缀剥离 / 尾参透传，补充单元测试
- [x] 3. 实现 LSP 实时诊断按文档版本号丢弃过期结果及 `PublishDiagnosticsParams.Version`
- [x] 4. 完成长期调试与监控方向评估并同步 `Docs/DEVELOPER_TOOLS.md`
- [x] 5. 修复 VM 逻辑运算 `&&`/`||` 短路求值
- [x] 6. 修复 VM 字节码常量池序列化支持 `System.Object[]`（及 `ClassMetadata` Mixin/接口序列化）
- [x] 7. 修复 VM 字符串 `PadLeft`/`PadRight` 第二个填充字符参数
- [x] 8. 修复 VM 运算符重载结果对象的 `_getitem`（及 Mixin/跨模块运算符重载查找与栈基线）
- [x] 9. 修复解释器同步生成器中 C 风格 `for` + `yield` 在 `for-in` 迭代下的死循环并补回归测试
- [x] 10. 修复 IL `GetType(string)` 反射方法重载歧义
- [x] 11. 修复 IL `Task.Await()` 实例方法支持
- [x] 12. 修复 IL `TypeLangValue.IsClass()` 等返回 `BoolLangValue` 导致与 `Assert.True` 不兼容
- [x] 13. 修复 IL `Len(Dict())` 与 `Dict().Count()`（及 VM `Dict()` 对齐）
- [x] 14. 修复 IL 反射 `IsInstanceOf`/`HasMember`/`HasMethod`/`HasField` 对用户类返回 `false`
- [x] 15. 修复 IL `Char(int)` 与全部 9 个扩展 JSON 全局函数（同步补齐 VM 实现）
- [x] 16. 升级 `CrossModeGrammarMatrixTests` / `CrossModeApiMatrixTests` 并完成全量 xUnit + 四大 `.old8` 套件回归验收
- [x] 17. 输出 `test.md` 测试报告并同步更新 `changes/Todo.md`、`Docs/CHANGELOG.md` 与相关文档
