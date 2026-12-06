# 规格说明：既有工程与工具遗留收尾

- **日期**：2026-12-03
- **关联待办**：`changes/Todo.md` 第五节「既有工程与工具遗留」（全部 15 项）

## 1. 背景与目标

`changes/Todo.md` 第一至四节（测试全覆盖与断言化、VM 优化与 IL 深化及 CLI DLL 输出、三端彻底对齐）均已完成。第五节汇集了 15 项工程、工具链、文档评估与跨模式实测暴露的后端缺陷。本变更目标是一次性闭环全部 15 项遗留，使三端一致性、CLI 模板、LSP 诊断稳定性及长期调试/监控路线达到验收标准。

## 2. 范围（15 项清单）

### A. CLI 与测试维护（2 项）
1. `old8lang init` 脚本模板与 `run <脚本名>` 命令前缀不一致：统一模板命令写法（去除冗余 `old8lang ` 前缀），并在 `RunCommand` 支持自动剥离历史模板的 `old8lang`/`Old8Lang.App` 前缀、透传尾部参数（`--env` 等）与支持 `-vm`/`build-dll` 命令。
2. `TestFiles/InterpreterTests/async_simple_test.old8` 硬编码 Unix 毫秒时间戳断言过期：改为基于相对时间差与合理时间戳下界的稳定断言。

### B. LSP 与开发工具评估（2 项）
3. LSP 实时诊断按文档版本丢弃过期结果：在 `TextDocumentSyncHandler`、`DocumentManager`、`DiagnosticsScheduler` 完整接入 LSP 文档版本号（`TextDocument.Version`）与单调版本门控，发布诊断时携带 `Version` 并丢弃落后于最新暂存/已发布版本或已关闭文档的迟到结果。
4. 长期调试与监控方向评估：结合仓库现状（DAP 解释/VM 调试、只读表达式求值、远程 TCP+Token、`IlDebugMap`/`IlDisassembler`、`PersistedIlCompiler`、VS Code 性能与内存面板等），逐项评估图形调试界面、增强条件表达式、IL 调试与远程调试、内存监控，沉淀评估结论并同步更新 `Docs/DEVELOPER_TOOLS.md`。

### C. VM 后端缺陷（4 项）
5. VM 逻辑运算 `&&`/`||` 短路求值对齐。
6. VM 字节码常量池序列化支持 `System.Object[]`（及嵌套支持类型，覆盖枚举/Mixin/泛型等场景的 `.o8c` 往返）。
7. VM 字符串 `PadLeft`/`PadRight` 支持第二个填充字符参数。
8. VM 运算符重载结果对象的 `_getitem` 索引访问返回正确结果而非 `null`。

### D. 解释器后端缺陷（1 项）
9. 解释器同步生成器中 C 风格 `for` + `yield` 在 `for-in` 迭代下不再死循环，且正确保持循环状态与作用域。

### E. IL 后端缺陷（6 项）
10. IL `GetType(string)` 修复 `GlobalMethodInfoCache.GetMethod` 反射重载歧义（指定 `[typeof(string)]` 参数签名，并兼容原生/内建类型）。
11. IL `Task.Await()` 实例方法支持（对齐 `-f`/`-vm`，兼容 `Task` / `Task<T>` / `TaskLangValue`）。
12. IL `TypeLangValue.IsClass()` 等类型判断方法返回原生 `bool`（而非 `BoolLangValue`），与 `Assert.True`/`Assert.False` 和条件分支完全兼容。
13. IL `Len(Dict())` 与 `Dict().Count()` 对齐字典字面量语义（无报错、无 `InvalidProgramException`）。
14. IL 反射 `IsInstanceOf` / `HasMember`（及 `HasMethod`/`HasField`）支持 IL 动态程序集用户类实例。
15. IL `Char(int)` 返回类型与转换修复，及扩展 JSON 全局函数（`JsonIsValid`/`JsonDeserialize`/`JsonDeserializeFromFile`/`JsonSerializeToFile`/`JsonPrettify`/`JsonMinify`/`JsonMerge`/`JsonCompare`/`JsonGetValue`）在 IL 与 VM 下的完整实现。

## 3. 非范围

- 不改变既有程序集分层约束（Runtime 不引用后端，三后端互不引用）。
- 不引入未列入上述 15 项的新语言语法。

## 4. 验收标准

1. `dotnet build Old8Lang.sln` 零错误通过。
2. 针对每项修复补充或启用对应的 xUnit 回归测试（含跨模式矩阵测试 `CrossModeGrammarMatrixTests`、`CrossModeApiMatrixTests` 解封原绕过项）。
3. `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` 默认档全量通过，含 `Old8Lang.Tests.Architecture`。
4. 四大 `.old8` Shell 测试套件（syntax / interpreter / compiler / vm）全部通过。
5. `vscode-old8lang` 测试（如环境具备 Node/npm）与 LSP 单元测试通过。
6. `changes/Todo.md` 第五节全部勾选，测试报告落盘至 `changes/2026-12-03-既有工程与工具遗留收尾/test.md`。
