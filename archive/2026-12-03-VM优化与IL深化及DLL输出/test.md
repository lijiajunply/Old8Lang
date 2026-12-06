# 测试报告：VM 性能优化、IL 深化利用与 CLI DLL 输出

日期：2026-12-03
对应变更：`changes/2026-12-03-VM优化与IL深化及DLL输出/`

## 1. 测试总览

| 测试套件 | 命令 | 结果 | 备注 |
|---------|------|------|------|
| 全量构建 | `dotnet build Old8Lang.sln --nologo -v minimal` | ✅ 0 错误 | 全部 22 个项目构建通过 |
| 全量 xUnit（默认档，含 Architecture + PerformanceSmoke） | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --nologo -v minimal` | ✅ **7,452/7,452 通过** | 0 失败，3 个既有 StackOverflow Skip |
| VM 优化专项测试 | `dotnet test ... --filter "FullyQualifiedName~BytecodeOptimizerTests"` | ✅ **5/5 通过** | 常量折叠、死代码消除、超级指令融合、序列化往返、异常表保序 |
| VM 性能冒烟测试 | `dotnet test ... --filter "FullyQualifiedName~VMPerformanceSmokeTests"` | ✅ **6/6 通过** | 含新增对象成员/方法调用与超级指令循环用例，基线已收紧 |
| IL 增强专项测试 | `dotnet test ... --filter "FullyQualifiedName~IlEnhancementsTests"` | ✅ **4/4 通过** | 原生 Match（反汇编验证 0 次 `IlMatchRegistry`）、轻量集合 Helper、异步类型推断、`--disasm-all` |
| CLI DLL 端到端测试 | `dotnet test ... --filter "FullyQualifiedName~CliDllCompilationTests"` | ✅ **5/5 通过** | `AssemblyLoadContext`、独立 `dotnet` 子进程、标准库、C# 引用互操作、`build-dll` CLI |
| 语法 `.old8` 套件 | `cd TestFiles && ./run_syntax_tests.sh` | ✅ **91/91 通过** | 0 失败 |
| IL 编译器 `.old8` 套件 | `cd TestFiles && ./run_compiler_tests.sh` | ✅ **155/155 通过** | 0 失败 |
| 虚拟机 `.old8` 套件 | `cd TestFiles && ./run_vm_tests.sh` | ✅ **80/80 通过** | 0 失败 |
| 解释器 `.old8` 套件 | `cd TestFiles && ./run_interpreter_tests.sh` | ⚠️ **187/188 通过** | 唯一失败为既有 `async_simple_test.old8` 第 44 行硬编码历史时间戳窗口（与本次无关，已记入 `changes/Todo.md` 第五节） |

## 2. VM 性能冒烟实测数据（Debug 模式）

| 场景 | 实测耗时 | 实测分配 | 收紧后阈值 |
|------|----------|----------|-----------|
| `SuperinstructionArithmeticLoop` (50k 迭代) | **5.61 ms** | **1,192 B** | < 250 ms / < 128 KB |
| `ObjectFieldAndMethodCallHotPath` (20k 对象调用+字段读写) | **20.09 ms** | 1,186 KB | < 500 ms / < 2 MB |
| `HighThrowRate_TryCatch` (40k 迭代 / 10k throw) | **15.26 ms** | **1,272 B** | < 200 ms / < 256 KB |
| `HighArgCount_CallHotPath` (30k 次 8 参调用) | **42.29 ms** | **1,600 B** | < 400 ms / < 256 KB |
| `LargeClosureCapture_HighFreq` (50k 次 8 捕获闭包) | **57.97 ms** | **1,056 B** | < 400 ms / < 256 KB |
| `ChannelMpmc4Workers` (4P4C 100k 消息) | **297 ms** | — | < 5000 ms |

## 3. CLI DLL 端到端验证详情

1. **`AssemblyLoadContext` 独立加载**：加载 `SampleNs.SampleApi` 并执行顶层初始化、导出静态函数、顶层静态全局字段读写、嵌套显示类闭包、原生 `Match` 与导出用户类 `Point`。
2. **独立 `dotnet` 子进程运行**：使用 `dotnet StandaloneApp.dll` 在脱离编译器的独立进程中运行递归 `fib(10)` 与闭包，退出码 `0`，输出 `fib(10)=55`、`closure=123`。
3. **标准库独立运行**：`import Math; Math.Sqrt(81.0)` 通过 `StandardLibraryILHelper.InvokeClrStaticMethod` 脱离 `RuntimeConstantRegistry` 在独立进程运行输出 `sqrt=9`。
4. **C# 跨语言互操作**：`--type lib` 生成类库 `.dll`（经 ECMA-335 `System.Runtime` 引用规范化），由临时 .NET 10 C# 项目直接 `<Reference>` 并运行调用 `Old8Interop.Exports.multiply(6, 7)` 与 `new Greeter()`，退出码 `0`，输出 `prod=42`、`msg=Hi, CSharp!`。
5. **`build-dll` CLI 端到端**：通过 `Old8Lang.App build-dll hello_cli.old8 -o HelloCli.dll` 生成程序集并 `dotnet HelloCli.dll` 运行输出 `cli_dll=42`。

## 4. 结论

`changes/Todo.md` 第三节（3.1、3.2、3.3）全部 11 项均已完成并通过全量回归验证，程序集分层约束完整保持，无遗留回归。
