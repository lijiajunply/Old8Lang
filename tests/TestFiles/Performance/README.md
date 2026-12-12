# 性能测试脚本

这些 `.old8` 脚本由 Backends 的性能用例读取执行（`Interpreter/Performance/*`，
均带 `[Trait("Category", "Performance")]`，只在性能档下运行）：

```bash
python3 tests/Tools/run_tests.py --profile performance --gate strict
# 或单项目定位
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj \
  --settings tests/RunSettings/performance.runsettings \
  --filter "FullyQualifiedName~Performance"
```

测试代码通过仓库根目录定位这些文件，因此**移动或改名时必须同步修改**
`tests/Old8Lang.Tests.Backends/Interpreter/Performance/` 下对应的路径常量。

与根目录 `Old8Lang.Benchmarks/TestData/` 的区别：本目录是 xUnit 性能断言的工作负载；
`Benchmarks/TestData/` 是基准测量工具的固定输入，二者不互相引用。
