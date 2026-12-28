# 验证计划与记录

[验收目标](spec.md) · [实现设计](design.md)

## 设计阶段 · 2026-12-24

已在 `f812cf122` 核对 check 的参数解析、逐文件静态分析与契约导出路径。构建 `dotnet build apps/Old8Lang.App/Old8Lang.App.csproj -c Debug -v q -m:2 --nologo` 成功，0 警告、0 错误。新选项尚未实现。未进行用户代码性能测量。

实施期用例与复现方法见[计划](plan.md#实施验证)。

## 设计工作树自检 · 2026-12-24

`python3 tools/dev_check.py` 通过。布局检查通过，解决方案构建 0 警告、0 错误，Architecture 测试 77 通过、0 失败、0 跳过。仅验证设计基线，未执行尚未实现的功能验收。

## 主线复核

2026-12-28 核对默认档 `20261228T112024Z-790def19` 的 TRX。Runtime 中 `PerformanceDiagnosticsCollectorTests` 13/13、`PerformanceDiagnosticsIlRuleContractTests` 4/4，Backends 中 `IlPerformanceHintRuleTests` 18/18。VM 规则、CLI 端到端输出与解释器性能基线仍待验证。
