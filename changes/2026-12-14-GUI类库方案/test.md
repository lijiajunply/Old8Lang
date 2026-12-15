# 验证记录

2026-12-14 设计阶段。提取 [spec.md](spec.md) 的计数器代码与 [design.md](design.md) 的输入绑定片段，分别写入 tests/TestFiles/Parser/Syntax/ 临时文件，以已有 Debug 构建执行以下命令，两次退出码均为 0，解析结果包含函数引用、零参 lambda、嵌套数组及链式调用。临时文件已移除。仅确认语法，尚无 Gui 模块、桌面执行或模板生成结果。

```sh
dotnet apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -s "$file"
```

## 实施时的测试计划

- Libraries 用模拟控件验证修饰符不改原值、相同值不刷新、多次写入合并、重复键拒绝、卸载解绑和错误清理。
- Conformance 补 tests/Catalog/api-catalog.json 和正常、错误用例，覆盖参数、渲染期写状态、错误回调、非支持模式诊断。共享文件登记至 TestFiles/Conformance/manifest.json。先语法，再解释，再 IL，再 VM，未支持模式断言明确拒绝。
- Integration 验证 new list、帮助、非空目录拒绝、含空格路径、两种 --tests 分支、IDE 创建、无图形环境运行逻辑测试。实际窗口测试独立进程并标 EnvironmentRequired，核验三平台缩放、键盘、中文输入、关窗退出和异常退出。性能与并发测试单独标 Performance。
- 模块装配后跑以下检查。默认档不覆盖真实桌面验收。

```sh
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```
