# 测试报告：既有工程与工具遗留收尾

- **日期**：2026-12-03
- **关联变更**：`changes/2026-12-03-既有工程与工具遗留收尾/`
- **关联待办**：`changes/Todo.md` 第五节「既有工程与工具遗留」（15 / 15 项全部完成）

---

## 1. 验收总览

| 验证项 | 命令 | 结果 | 统计 |
|---|---|---|---|
| 解决方案全量构建 | `dotnet build Old8Lang.sln --nologo -v q` | ✅ PASS | 0 错误，0 警告 |
| xUnit 默认档全量测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --nologo` | ✅ PASS | Passed: 7456, Failed: 0, Skipped: 3, Total: 7459 |
| 架构边界测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture" --nologo` | ✅ PASS | Passed: 73, Failed: 0 |
| 跨模式语法 & API 矩阵测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~CrossModeGrammarMatrixTests\|FullyQualifiedName~CrossModeApiMatrixTests" --nologo` | ✅ PASS | Passed: 13, Failed: 0 |
| LanguageServer 专项测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.LanguageServer" --nologo` | ✅ PASS | Passed: 532, Failed: 0 |
| CLI `init`/`run` 专项测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~InitAndRunScriptTests" --nologo` | ✅ PASS | Passed: 2, Failed: 0 |
| 语法 `.old8` 套件 | `(cd TestFiles && ./run_syntax_tests.sh --no-build)` | ✅ PASS | 91 / 91 通过 |
| 解释器 `.old8` 套件 | `(cd TestFiles && ./run_interpreter_tests.sh --no-build)` | ✅ PASS | 188 / 188 通过 |
| IL 编译器 `.old8` 套件 | `(cd TestFiles && ./run_compiler_tests.sh --no-build)` | ✅ PASS | 155 / 155 通过 |
| 虚拟机 `.old8` 套件 | `(cd TestFiles && ./run_vm_tests.sh --no-build)` | ✅ PASS | 80 / 80 通过 |
| 四大 `.old8` 套件合计 | — | ✅ PASS | **514 / 514 通过，0 失败** |

---

## 2. 逐项修复与验证明细（15 / 15）

1. **`old8lang init` 脚本模板命令前缀不一致**：`InitCommand` 生成模板去除冗余 `old8lang ` 前缀，库模板同步修正入口与 `build-dll` 命令；`RunCommand` 支持自动剥离历史 `old8lang`/`Old8Lang.App` 前缀、扩展支持 `-vm`/`build-dll` 并在文件模式下透传尾随参数（`--env`/`--perf`/`-D`）。由 `InitAndRunScriptTests`（2/2）实测验证，同步更新 `Docs/ENVIRONMENT_GUIDE.md`。
2. **LSP 实时诊断按文档版本丢弃过期结果**：`DocumentParseResult` 新增 `DocumentVersion`，`DocumentManager` / `DiagnosticsScheduler` / `TextDocumentSyncHandler` 全链路接入版本号追踪、按 URI 串行化发布门控与过期/乱序/已关闭文档丢弃，并在 `PublishDiagnosticsParams.Version` 回传文档版本号。新增 `DiagnosticsSchedulerTests` 竞态与重开重置测试，532/532 通过。
3. **长期调试与监控方向评估**：对照代码库实情完成 5 项方向评估（图形调试界面、增强条件表达式、远程调试、内存监控、IL 模式源码级调试），沉淀至 `changes/2026-12-03-既有工程与工具遗留收尾/debug-monitoring-evaluation.md` 并同步更新 `Docs/DEVELOPER_TOOLS.md`。
4. **VM 逻辑运算 `&&`/`||` 短路求值对齐**：`BytecodeVisitor.Expressions.Operation.cs` 改为带布尔校验的跳转短路求值；`CrossModeGrammarMatrixTests.Matrix02` 新增副作用计数断言，三端一致通过。
5. **IL `GetType(string)` 反射方法重载歧义**：`GetTypeFunction` 显式指定 `[typeof(string)]` 参数签名，同时 `ReflectionHelper.GetType` 补齐内建类型名支持；`CrossModeApiMatrixTests.Api02` 三端一致通过。
6. **VM 字节码常量池序列化不支持 `System.Object[]`**：`ConstantPool` 递归支持 `object[]`/`string[]`/`null`，同步补齐 `ClassMetadata` 对 `ImplementsInterfaces`/`Mixins` 的序列化；`CrossModeGrammarMatrixTests.Matrix05` 与 `Matrix06` 均开启 `roundTripBytecode: true` 通过。
7. **解释器同步生成器 C 风格 `for` + `yield` 死循环**：`GeneratorAstScanner` 注册 `for` 初始化循环变量，`InterpreterVisitor.VisitForStatement` 接入 `GeneratorExecutionContext` 路径恢复与外层变量遮蔽保护；`CrossModeGrammarMatrixTests.Matrix06` 覆盖普通 `for`、提前 `break` 与嵌套 `for`，三端一致通过。
8. **IL `Task.Await()` 实例方法缺失**：`TaskAwaitMethod` 实现 `IIlNativeValueInstanceMethod` 并支持 `Task`/`Task<T>`/`TaskLangValue`；`CrossModeGrammarMatrixTests.Matrix06` 增加 `t2.Await()` 三端一致通过。
9. **VM 字符串 `PadLeft`/`PadRight` 第二个填充字符参数**：`StringPadLeftMethod`/`StringPadRightMethod` 的 VM 执行路径支持 `char` 与非空 `string` 填充参数；`CrossModeApiMatrixTests.Api04` 覆盖单参、字符串填充与字符填充，三端一致通过。
10. **VM 运算符重载结果对象的 `_getitem` 返回 `null`**：加固 `ExecuteFunctionAndGetResult` 栈基线边界与跨模块 `ConstantPool` 透传，完善 `FindOperatorMethodInHierarchy` 对父类、Mixin 与跨模块类的查找；`CrossModeGrammarMatrixTests.Matrix05` 增加 `v3[0]`/`v3[1]`/`vNeg[0]`/`v3[0] <- 40` 三端往返验证通过。
11. **IL `TypeLangValue.IsClass()` 等返回 `BoolLangValue` 与 `Assert.True` 不兼容**：`TypeIsClassMethod`、`TypeIsInterfaceMethod`、`TypeIsPrimitiveMethod`、`TypeIsGenericMethod`、`TypeIsAssignableFromMethod` 在 IL 模式统一返回原生 `bool`；`CrossModeApiMatrixTests.Api02` 三端一致通过。
12. **IL `Len(Dict())` 与 `Dict().Count()`**：`DictFunction` 在 IL 与 VM 下统一产出 `Dictionary<object, object>`，`LenFunction` 的 IL 路径同时兜底支持 `ILangList.GetLength()`；`CrossModeApiMatrixTests.Api01` 三端一致通过。
13. **IL 反射 `IsInstanceOf`/`HasMember` 对用户类返回 `false`**：`ReflectionHelper.IsInstanceOf`/`HasMember`/`HasMethod`/`HasField` 补齐 IL CLR 用户类继承链、接口与成员查询；`CrossModeApiMatrixTests.Api02` 与修正后的 `TestFiles/CompilerTests/reflection_test.old8` 全部通过。
14. **IL `Char(int)` 与扩展 JSON 全局函数**：修复 `CharFunction` 的 IL `int`/`long` 转换与返回类型 `typeof(char)`，补齐全部 9 个扩展 JSON 全局函数（`JsonDeserialize`/`JsonDeserializeFromFile`/`JsonSerializeToFile`/`JsonIsValid`/`JsonMinify`/`JsonPrettify`/`JsonMerge`/`JsonCompare`/`JsonGetValue`）的 IL 与 VM 实现；`CrossModeApiMatrixTests.Api01` 全三端一致通过。
15. **`TestFiles/InterpreterTests/async_simple_test.old8` 硬编码 Unix 毫秒时间戳断言过期**：改为下界与相对耗时断言（`startTime > 1700000000000` 与 `endTime >= startTime + 150`），解释器 `.old8` 套件 188/188 通过。

---

## 3. 结论

`changes/Todo.md` 第五节「既有工程与工具遗留」全部 15 项均已闭环修复与验证；全量构建 0 警告 0 错误，xUnit 默认档 7,456/7,456 通过，架构边界测试 73/73 通过，四大 `.old8` 套件 514/514 通过。
