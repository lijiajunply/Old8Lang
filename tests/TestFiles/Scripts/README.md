# 临时验证脚本

这里放的是开发过程中用于手工验证的 `.old8` 脚本（`test_*.old8`），**不属于任何测试套件**，
默认不被 runner 或 CI 扫描，按需手动运行：

```bash
dotnet run --project apps/Old8Lang.App -- -f tests/TestFiles/Scripts/<file>.old8
```

需要长期保留的用例请按用途移到 `tests/TestFiles/Parser/Syntax/`、
`tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/` 或 `tests/TestFiles/Conformance/`。
