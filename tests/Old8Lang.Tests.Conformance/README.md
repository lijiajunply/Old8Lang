# Old8Lang.Tests.Conformance

职责：三种执行模式共享的语言契约、Api 语言绑定、组合覆盖与共享文件桥接。

- `Language/`：语言行为契约（值、输出、副作用、错误阶段与行号）。
- `Api/`：全局函数、实例方法、静态类与模块在语言侧的调用形式。
- `Combinatorial/`：定向、成对与有界性质测试；`Matrix/` 是类型、语境与 API 三个矩阵，`Random/` 是随机程序对比，见 [TESTING_GUIDE §4.6](../../Docs/TESTING_GUIDE.md#46-矩阵与随机对比)。
- `Language/Adjudicated/`：裁定表（CMD 编号）的用例。
- `Environment/`：`EnvironmentRequired` 环境契约；仅经统一入口环境档运行并对请求的服务做真实连接。
- `Infrastructure/`：`ConformanceRunner`、证据记录、文件桥接与框架自测设施（项目私有）。

新用例用 `Contract.Ok` / `Contract.Error` 编写，放进公开静态的 `Cases`，经 `ConformanceHarness.Verify` 执行。
命令行参数和规约导出用 `CliContract` 编写，在真实进程中执行。
写法见 [TESTING_GUIDE §4](../../Docs/TESTING_GUIDE.md#4-新语法的测试顺序)，示例见 `Language/ControlFlow/NameofContractTests.cs`。

禁止事项：

- 在 `Infrastructure/` 以外创建 `LangInterpreter`、`VirtualMachine` 或调用 `Compiler.Compile`（R-LAYOUT-10）。
  存量 25 个文件记在 `tests/Catalog/legacy-contract-debt.json`，只减不增，不作为写法参考。
- 负例只断言异常类型或消息，不写错误码和行号（R-LAYOUT-11）。
- 把库的直接 C# 能力放到这里（属于 Libraries）；后端专属机制放 Backends。
- 在测试里另写一份与 `tests/TestFiles/Conformance/manifest.json` 不一致的期望。
- 用 mock 冒充真实服务；环境依赖走 `tests/Catalog/environment-contracts.json`。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj

# 环境档（显式请求服务；缺依赖返回 3，不静默跳过）
python3 tests/Tools/run_tests.py --profile environment --environment loopback,sqlite,jint --gate pr --project Conformance
```
