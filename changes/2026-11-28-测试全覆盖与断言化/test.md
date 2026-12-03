# 测试报告：测试全覆盖与 `.old8` 断言化

- **日期**：2026-12-03
- **关联变更**：`changes/2026-11-28-测试全覆盖与断言化/`
- **关联待办**：`changes/Todo.md` 第一节（测试覆盖全量对齐）与第二节（`.old8` 测试文件断言化改造）

---

## 1. 验收总览

| 验证项 | 命令 | 结果 | 统计 |
|---|---|---|---|
| xUnit 默认档全量测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --nologo` | ✅ PASS | Passed: 7436, Failed: 0, Skipped: 3, Total: 7439 (47s) |
| 新增跨模式语法 & API 矩阵测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~CrossModeGrammarMatrixTests\|FullyQualifiedName~CrossModeApiMatrixTests" --nologo` | ✅ PASS | Passed: 13, Failed: 0 |
| 语法 `.old8` 套件 | `./TestFiles/run_syntax_tests.sh --no-build` | ✅ PASS | 91 / 91 通过（含新增全量语法矩阵文件） |
| 解释器 `.old8` 套件 | `./TestFiles/run_interpreter_tests.sh --no-build` | ✅ PASS | 188 / 188 通过 |
| IL 编译器 `.old8` 套件 | `./TestFiles/run_compiler_tests.sh --no-build` | ✅ PASS | 155 / 155 通过 |
| 虚拟机 `.old8` 套件 | `./TestFiles/run_vm_tests.sh --no-build` | ✅ PASS | 80 / 80 通过 |
| 四大 `.old8` 套件合计 | — | ✅ PASS | **514 / 514 通过，0 失败** |

---

## 2. 核心交付明细

### 2.1 三模式 `Assert.*` 退出语义核实
- 在 `-f`、`-il`、`-vm` 三模式下实测 `Assert.Equal(1, 2)`：均输出 `[ASSERTION_ERROR]` 与 `错误类型: AssertionError` 并以非 0 退出码（`rc=1`）终止。
- 在 `-f`、`-il`、`-vm` 三模式下实测 `try { Assert.Equal(1, 2) } catch (e) { ... }`：三端均可稳定捕获 `AssertionError` 并以 `rc=0` 正常结束。

### 2.2 语法、API 与跨模式一致性矩阵测试
- 新增 `Old8Lang.Tests/Compiler/CrossModeGrammarMatrixTests.cs`（7 组三端对比测试）：覆盖字面量/集合/范围、运算符与优先级、控制流/`match`/`defer`、函数/闭包/装饰器、类/继承/接口/Mixin/泛型/枚举/运算符重载、异步/同步生成器/异步生成器、LINQ 与异常处理。
- 新增 `Old8Lang.Tests/Compiler/CrossModeApiMatrixTests.cs`（6 组三端对比测试）：覆盖全局类型转换与 JSON、反射与 `TypeOf`、并发原语与 `using`、字符串与字符实例方法、列表/数组/字典/元组实例方法、标准库模块（`Math`/`File`/`Time`/`Csv`/`Crypto`/`Regex`/`OS`）。
- 新增 `TestFiles/SyntaxTests/test_full_grammar_matrix_2026.old8`：覆盖文件头指令 `#!`、枚举、接口默认方法、Mixin、泛型类、`_neg`/`_not`/`_getitem`/`_setitem`、步长字符范围、三元组 `match`、异步生成器与 `async for`、`using`+`defer`、LINQ 等最新语法。

### 2.3 `TestFiles/` 治理与 `.old8` 断言化覆盖率
对 `TestFiles/` 全部 513 个原有 `.old8` 文件进行规范排查：0 空文件、0 非法 `#` 注释、跨目录同名文件均为有意的跨模式对照用例；识别出 2 个纯被导入模块文件（`InterpreterTests/modules/simple_math.old8`、`InterpreterTests/test_import_module.old8`）。

断言化前后覆盖统计：

| 目录 | 总文件数 | 负例（末行 `error`） | 纯模块文件 | 正例可执行文件 | 含 `Assert.*` 文件数 | 覆盖率 | `Assert.*` 调用总数 |
|---|---|---|---|---|---|---|---|
| `TestFiles/InterpreterTests/` | 188 | 17 | 2 | 169 | 169 | **100%** | 861 |
| `TestFiles/CompilerTests/` | 155 | 6 | 0 | 149 | 149 | **100%** | 713 |
| `TestFiles/VirtualMachine/` | 80 | 1 | 0 | 79 | 79 | **100%** | 264 |
| **合计** | **423** | **24** | **2** | **397** | **397** | **100%** | **1,838** |

（改造前：`TestFiles/` 仅 4 个文件共 37 处 `Assert.`；改造后：397 / 397 正例可执行文件全部具备 `Assert.*` 语义断言，共 1,838 处调用。）

### 2.4 测试运行脚本增强
- 新增公共脚本 `TestFiles/_test_runner_common.sh`，并更新 `run_syntax_tests.sh`、`run_interpreter_tests.sh`、`run_compiler_tests.sh`、`run_vm_tests.sh`。
- 保留末行 `error` 负例约定，新增失败原因分类（`ASSERTION_FAIL`、`RUNTIME_OR_COMPILE_ERROR`、`TIMEOUT`、`CRASH`、`UNEXPECTED_PASS`），支持 `--filter`/`-f`、位置过滤参数、`--timeout`、`--no-build`、`--verbose`、`--help`，并复用预编译产物 `Old8Lang.App.dll` 加速批量执行。

---

## 3. 测试中发现的非本次范围缺陷（已登记至 `changes/Todo.md` 第五节）

遵循仓库硬规则 6，未在本次任务中顺手改动后端实现，以下 11 项跨模式/后端缺口已完整记录到 `changes/Todo.md` 第五节：
1. VM 逻辑运算 `&&`/`||` 未短路求值。
2. IL `GetType(string)` 触发 `AmbiguousMatchException`。
3. VM 字节码常量池序列化不支持 `System.Object[]`（含 Mixin/泛型类信息时）。
4. 解释器同步生成器中 C 风格 `for` + `yield` 在 `for-in` 迭代下死循环（`while` 正常）。
5. IL 缺失 `Task.Await()` 实例方法（`await t` 正常）。
6. VM 字符串 `PadLeft`/`PadRight` 忽略第二个填充字符参数。
7. VM 运算符重载结果对象的 `_getitem` 返回 `null`。
8. IL `TypeLangValue.IsClass()` 返回 `BoolLangValue` 与 `Assert.True` 不兼容。
9. IL `Len(Dict())` 与 `Dict().Count()` 报错或生成无效 IL。
10. IL 反射 `IsInstanceOf`/`HasMember` 对部分用户类返回 `false`。
11. IL `Char(int)` 生成无效 IL 及扩展 JSON 全局函数缺失实现。

---

## 4. 结论

`changes/Todo.md` 第一节（测试覆盖全量对齐）与第二节（`.old8` 测试文件断言化改造）全部验收标准均已达成，全量 xUnit 套件（7436 passed / 0 failed）与 4 个 `.old8` Shell 套件（514 / 514 passed）全部通过。
