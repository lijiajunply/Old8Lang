# 执行计划：既有工程与工具遗留收尾

## 阶段划分

1. **阶段 1：CLI 模板与过期测试断言**
   - 修改 `TestFiles/InterpreterTests/async_simple_test.old8` 时间戳断言并验证。
   - 修复 `InitCommand.cs` 与 `RunCommand.cs`，补充 CLI 单元测试，更新 `Docs/ENVIRONMENT_GUIDE.md`。
2. **阶段 2：LSP 诊断文档版本校验**
   - 升级 `DocumentParseResult`、`DocumentManager`、`DiagnosticsScheduler`、`TextDocumentSyncHandler`。
   - 补充竞态与乱序版本丢弃单元测试，运行 `LanguageServer` 测试与 `vscode-old8lang` 测试（如可用）。
3. **阶段 3：长期调试与监控方向评估**
   - 核实仓库现有调试/监控能力，撰写评估结论并更新 `Docs/DEVELOPER_TOOLS.md`（同步检查 `Docs/ROADMAP.md`）。
4. **阶段 4：VM 后端四项缺陷修复**
   - 短路 `&&`/`||`、常量池 `object[]` 序列化、`PadLeft`/`PadRight` 填充字符、运算符重载结果 `_getitem`。
   - 补充 VM 回归测试并启用 `CrossModeGrammarMatrixTests` 字节码往返校验与 `CrossModeApiMatrixTests` 两参填充校验。
5. **阶段 5：解释器同步生成器 `for` + `yield` 修复**
   - 复现并修复 `VisitForStatement` 在生成器上下文中的状态保持。
   - 补充解释器与跨模式回归测试。
6. **阶段 6：IL 后端七项缺陷修复**
   - 逐项修复 `GetType(string)`、`Task.Await()`、`TypeLangValue.IsClass()` 等、`Len(Dict())`/`Dict().Count()`、`IsInstanceOf`/`HasMember`、`Char(int)`、扩展 JSON 函数（含 VM）。
   - 解封并强化 `CrossModeApiMatrixTests` 全三端断言，补充专项回归测试。
7. **阶段 7：全量回归验收与收尾**
   - 运行 `dotnet build Old8Lang.sln`、全量 xUnit 默认档（含 Architecture）、四大 `.old8` Shell 测试套件。
   - 同步 `Docs/MODE_SUPPORT.md` / `Docs/CHANGELOG.md`（按规则仅记录使用者可见的语法/API/CLI 变化）与 `changes/Todo.md`。
   - 输出测试报告到 `changes/2026-12-03-既有工程与工具遗留收尾/test.md`。
