# 任务清单：既有工程与工具遗留收尾

## 阶段 1：CLI 模板与过期测试断言
- [x] 修复 `TestFiles/InterpreterTests/async_simple_test.old8` 过期硬编码时间戳断言
- [ ] 修复 `InitCommand` 脚本模板与 `RunCommand` 前缀剥离 / 尾参透传，补充单元测试

## 阶段 2：LSP 实时诊断版本校验
- [ ] 在 `DocumentParseResult` / `DocumentManager` / `DiagnosticsScheduler` / `TextDocumentSyncHandler` 接入文档版本校验与过期丢弃
- [ ] 补充 LSP 版本校验与并发防抖丢弃单元测试

## 阶段 3：长期调试与监控方向评估
- [ ] 盘点现有调试与监控实现并更新 `Docs/DEVELOPER_TOOLS.md` 评估结论与演进路线

## 阶段 4：VM 后端四项遗留缺陷
- [ ] 修复 VM `&&` / `||` 短路求值
- [ ] 修复 VM `ConstantPool` 序列化支持 `System.Object[]`（及嵌套数组）
- [ ] 修复 VM 字符串 `PadLeft` / `PadRight` 第二个填充字符参数
- [ ] 修复 VM 运算符重载结果对象的 `_getitem` 返回 `null`

## 阶段 5：解释器同步生成器 `for` + `yield`
- [ ] 修复解释器同步生成器 C 风格 `for` + `yield` 在 `for-in` 迭代下的死循环并补回归测试

## 阶段 6：IL 后端七项遗留缺陷
- [ ] 修复 IL `GetType(string)` 反射方法重载歧义
- [ ] 修复 IL `Task.Await()` 实例方法支持
- [ ] 修复 IL `TypeLangValue.IsClass()` 等返回 `BoolLangValue` 导致与 `Assert.True` 不兼容
- [ ] 修复 IL `Len(Dict())` 与 `Dict().Count()`
- [ ] 修复 IL 反射 `IsInstanceOf` / `HasMember` 对用户类返回 `false`
- [ ] 修复 IL `Char(int)` 与扩展 JSON 全局函数（IL + VM）

## 阶段 7：全量验收与收尾
- [ ] 更新跨模式一致性矩阵测试（`CrossModeGrammarMatrixTests`、`CrossModeApiMatrixTests`）
- [ ] 运行 `dotnet build`、全量 xUnit、Architecture 测试与四大 `.old8` Shell 测试套件
- [ ] 更新 `changes/Todo.md`、必要文档与 `changes/2026-12-03-既有工程与工具遗留收尾/test.md`
