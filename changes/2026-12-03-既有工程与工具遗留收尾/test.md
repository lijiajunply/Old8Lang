# 测试报告：既有工程与工具遗留收尾

- **日期**：2026-12-03
- **关联变更**：`changes/2026-12-03-既有工程与工具遗留收尾/`
- **关联待办**：`changes/Todo.md` 第五节「既有工程与工具遗留」（全部 15 项）

---

## 1. 验收总览

| 验证项 | 命令 | 结果 | 统计 |
|---|---|---|---|
| 解决方案全量构建 | `dotnet build Old8Lang.sln --nologo -v q` | ✅ PASS | 0 警告，0 错误 |
| xUnit 默认档全量测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --nologo` | ✅ PASS | Passed: 7456, Failed: 0, Skipped: 3, Total: 7459 |
| 程序集架构边界测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture" --nologo` | ✅ PASS | Passed: 73, Failed: 0 |
| 跨模式语法 & API 矩阵测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~CrossModeGrammarMatrixTests\|FullyQualifiedName~CrossModeApiMatrixTests" --nologo` | ✅ PASS | Passed: 13, Failed: 0（全量三端一致 + 字节码往返） |
| LanguageServer 单元测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.LanguageServer" --nologo` | ✅ PASS | Passed: 532, Failed: 0 |
| CLI `init` & `run` 集成测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~InitAndRunScriptTests" --nologo` | ✅ PASS | Passed: 2, Failed: 0 |
| 语法 `.old8` 套件 (`-s`) | `cd TestFiles && ./run_syntax_tests.sh --no-build` | ✅ PASS | 91 / 91 通过 |
| 解释器 `.old8` 套件 (`-f`) | `cd TestFiles && ./run_interpreter_tests.sh --no-build` | ✅ PASS | 188 / 188 通过（含 `async_simple_test.old8`） |
| IL 编译器 `.old8` 套件 (`-il`) | `cd TestFiles && ./run_compiler_tests.sh --no-build` | ✅ PASS | 155 / 155 通过（含 `reflection_test.old8`） |
| 虚拟机 `.old8` 套件 (`-vm`) | `cd TestFiles && ./run_vm_tests.sh --no-build` | ✅ PASS | 80 / 80 通过 |
| 四大 `.old8` 套件合计 | — | ✅ PASS | **514 / 514 通过，0 失败** |

---

## 2. 15 项遗留修复与验证明细

1. **`old8lang init` 脚本模板与 `run` 兼容**：`InitCommand` 生成模板改为无冗余前缀写法（`run ...` / `-f ... --env ...` / 库模板 `build-dll ...`）；`RunCommand` 支持自动剥离历史 `old8lang`/`Old8Lang.App` 前缀、识别 `-vm`/`build-dll`/`compile` 并透传文件后的 `--env`/`--perf`/`-D` 参数。新增 `InitAndRunScriptTests`（2/2 通过），同步更新 `Docs/ENVIRONMENT_GUIDE.md`。
2. **LSP 实时诊断文档版本号校验**：在 `DocumentParseResult`、`DocumentManager`、`DiagnosticsScheduler`、`TextDocumentSyncHandler` 全链路接入 `DocumentVersion` 与按 URI 发布锁门控，丢弃落后/乱序/已关闭文档诊断并在 `PublishDiagnosticsParams.Version` 回传客户端版本号。新增 `RapidDidChanges_PublishCarriesLatestVersionAndDropsStaleVersions` 与 `ReopenAfterClose_ResetsDocumentVersionTracking`（532/532 通过）。
3. **长期调试与监控方向评估**：核查仓库现有 DAP、只读表达式求值器、远程 `--listen`/`--auth-token`、Webview 性能/内存面板与 IL 反汇编/持久化 DLL 实现，形成评估报告 `debug-monitoring-evaluation.md` 并更新 `Docs/DEVELOPER_TOOLS.md`。
4. **VM 逻辑运算 `&&`/`||` 短路求值**：`BytecodeVisitor.Expressions.Operation.cs` 改为跳转短路发射（保留非布尔类型校验），`CrossModeGrammarMatrixTests.Matrix02` 三端实测 `false && bumpAndTrue()` / `true || bumpAndTrue()` 零副作用短路通过。
5. **IL `GetType(string)` 反射方法重载歧义**：`GetTypeFunction` 显式传入 `[typeof(string)]` 消除与 `object.GetType()` 的歧义，并在 `ReflectionHelper.GetType` 补齐内建类型名支持。`CrossModeApiMatrixTests.Api02` 三端验证 `GetType("Item")` 与 `GetType("int")` 通过。
6. **VM 字节码常量池 `System.Object[]` 序列化**：`ConstantPool.WriteTo`/`ReadFrom` 递归支持 `null`、`object[]`、`string[]`，并补齐 `ClassMetadata` 对 `ImplementsInterfaces`/`Mixins` 的序列化。`CrossModeGrammarMatrixTests.Matrix05` 与 `Matrix06` 均恢复 `roundTripBytecode: true` 通过。
7. **解释器同步生成器 C 风格 `for` + `yield` 死循环**：`GeneratorAstScanner` 收集 `for` 循环初始化变量，`InterpreterVisitor.VisitForStatement` 接入 `GeneratorExecutionContext` 路径恢复与外层变量遮蔽恢复。`CrossModeGrammarMatrixTests.Matrix06` 验证单层 `for` + `yield`、提前 `break` 与嵌套 `for` + `yield` 三端全通过。
8. **IL `Task.Await()` 实例方法**：`TaskAwaitMethod` 实现 `IIlNativeValueInstanceMethod` 并兼容 `Task`/`Task<T>`/`TaskLangValue`，`CrossModeGrammarMatrixTests.Matrix06` 三端验证 `t2.Await()` 通过。
9. **VM 字符串 `PadLeft`/`PadRight` 填充字符参数**：`StringPadLeftMethod` 与 `StringPadRightMethod` 的 VM 执行路径兼容 `char` 与非空 `string` 填充字符，`CrossModeApiMatrixTests.Api04` 三端验证 `"7".PadLeft(5, "0")` / `"7".PadRight(5, "0")` / `'0'` 通过。
10. **VM 运算符重载结果对象 `_getitem`**：加固 `ExecuteFunctionAndGetResult` 栈基线边界与跨模块 `ConstantPool` 透传，补齐 `FindOperatorMethodInHierarchy` 对父类、Mixin（含递归父 Mixin）及导入模块类的查找。`CrossModeGrammarMatrixTests.Matrix05`（含 `v3 <- v1 + v2; v3[0]`、`vNeg[0]`、`v3[0] <- 40`）与独立 Mixin `_getitem` 脚本均通过。
11. **IL `TypeLangValue.IsClass()` 等返回原生 `bool`**：`TypeIsClassMethod`、`TypeIsInterfaceMethod`、`TypeIsPrimitiveMethod`、`TypeIsGenericMethod`、`TypeIsAssignableFromMethod` 的 IL 辅助方法统一返回 `bool` / `typeof(bool)`，`CrossModeApiMatrixTests.Api02` 三端 `Assert.True(tItem.IsClass())` 等全部通过。
12. **IL `Len(Dict())` 与 `Dict().Count()`**：`DictFunction` 在 IL 与 VM 均统一产出 `Dictionary<object, object>`（与字典字面量一致），`LenFunction` 的 IL 路径额外兜底支持 `ILangList.GetLength()`。`CrossModeApiMatrixTests.Api01` 三端验证 `Len(emptyDict)` 与 `emptyDict.Count()` 通过。
13. **IL 反射 `IsInstanceOf` / `HasMember` 用户类支持**：`ReflectionHelper.IsInstanceOf`/`HasMember`/`HasMethod`/`HasField` 补齐 CLR 实例继承链、接口与成员反射查询；同步修正 `TestFiles/CompilerTests/reflection_test.old8` 中原先迁就缺陷的 `Assert.False` 为 `Assert.True`，`Api02` 与 `reflection_test.old8` 均通过。
14. **IL `Char(int)` 与扩展 JSON 全局函数**：修复 `CharFunction` IL `int`/`long` 转换与返回类型 `typeof(char)`；在 `JsonFunction.cs` 补齐 `JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonIsValid`、`JsonMinify`、`JsonPrettify`、`JsonMerge`、`JsonCompare`、`JsonGetValue` 的 IL 与 VM 运行时实现，`CrossModeApiMatrixTests.Api01` 全三端通过。
15. **`TestFiles/InterpreterTests/async_simple_test.old8` 过期时间戳断言**：改为 Unix 毫秒合理下界与相对耗时断言（`endTime >= startTime + 150`），解释器套件 188/188 通过。

---

## 3. 结论

`changes/Todo.md` 第五节「既有工程与工具遗留」全部 15 项已完成并验收，解决方案 0 警告 0 错误构建，xUnit 默认档 7,456/7,456（含 73/73 架构测试、532/532 LSP 测试、13/13 跨模式全量矩阵测试、2/2 CLI 集成测试）与四大 `.old8` Shell 套件 514/514 全部通过。
