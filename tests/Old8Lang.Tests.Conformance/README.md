# Old8Lang.Tests.Conformance

职责：三种执行模式共享的语言契约、Api 语言绑定、组合覆盖与共享文件桥接。

- `Language/`：语言行为契约（值、输出、副作用、错误阶段与行号）。
- `Api/`：全局函数、实例方法、静态类与模块在语言侧的调用形式。
- `Combinatorial/`：定向（高风险交互）、成对（固定种子）与有界性质（独立预期/语义性质 + 缩小复现）。
- `Environment/`：`EnvironmentRequired` 环境契约；仅经统一入口环境档运行并对请求的服务做真实连接。
- `Infrastructure/`：`ConformanceRunner`、证据记录、文件桥接与框架自测设施（项目私有）。

禁止事项：

- 把库的直接 C# 能力放到这里（属于 Libraries）；后端专属机制放 Backends。
- 在测试里另写一份与 `tests/TestFiles/Conformance/manifest.json` 不一致的期望。
- 用 mock 冒充真实服务；环境依赖走 `tests/Catalog/environment-contracts.json`。

运行：

```bash
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj

# 环境档（显式请求服务；缺依赖返回 3，不静默跳过）
python3 tests/Tools/run_tests.py --profile environment --environment loopback,sqlite,jint --gate pr --project Conformance
```
