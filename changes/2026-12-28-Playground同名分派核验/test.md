# 2026-12-28 验证

`dotnet test tests/Old8Lang.Tests.Integration -c Release --filter FullyQualifiedName~Playground` 通过 312 项，包括 Fix09 四组测试。Chrome 与 Safari 的“同名方法不能绕过异步调用预检”通过。原三条已知漏检在当前主线均被拒绝。覆盖范围以回归用例为限，独立审核仍待完成。
