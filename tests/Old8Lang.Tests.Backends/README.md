# Old8Lang.Tests.Backends

职责：解释、IL 与字节码后端的专属机制与现场验证。

- `Interpreter/`：解释器、调试器、解释器并发与性能现场。
- `Compiler/`：IL 生成、验证、异步状态机与模块导入。
- `VirtualMachine/`：字节码、反序列化往返、VM 调试/分析/生命周期与性能。

禁止事项：

- 用三个后端重复验证同一语言行为；普通行为契约属于 Conformance。
- 跨后端直接 `new` 另一种 Visitor/后端类型。
- 把库的纯 C# 算法测试放这里（属于 Libraries）。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj
python3 tests/Tools/run_tests.py --profile performance --gate strict
```
