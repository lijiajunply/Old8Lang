# 验证记录与计划

## 2026-12-15 现状实测

使用工作区已有 Release/net10.0 产物，未重新构建。按顺序执行下列命令，两个编译模式分别复现已知限制。本次无功能改动，未执行窗口测试与全量门禁。

```sh
app=apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll
src=tests/TestFiles/Conformance/gui/headless_api.old8
dotnet "$app" -s "$src"
dotnet "$app" -f "$src"
dotnet "$app" -il "$src"
dotnet "$app" -vm "$src"
```

| 模式 | 退出码 | 实测 |
|---|---:|---|
| -s | 0 | 解析成功 |
| -f | 0 | 依次输出 count=2、text=点击次数 2、font=24、name=小明、box=24、done |
| -il | 1 | 2:1 导入时报 MODE_UNSUPPORTED_ERROR，IL 模式不支持 GUI 入口 |
| -vm | 1 | 2:1 导入时报 MODE_UNSUPPORTED_ERROR，VM 模式不支持 GUI 入口 |

该脚本创建按钮但未运行事件。以上结果无法证明解除限制后的互操作行为。

## 实施后必测（尚未执行）

| 层次 | 场景和通过标准 |
|---|---|
| Conformance 文件 | headless_api.old8 各模式与上述六行完全一致。invalid_argument.old8 在第 3 行报告 Gui.Text 第一个参数类型错误，不能继续报导入错误。按解释基线核实错误码和阶段 |
| Conformance API | ApiGuiModuleConformanceTests 去掉 UnsupportedOverrides，运行全部正负例、别名和选择导入。GUI001 应输出 name=小明、count=1。显式纳入 VmRoundTrip，确认实际匹配数量 |
| 无窗口交互 | 记录首帧、加一、加一、清零得到 0 → 1 → 2 → 0。同值写入不增加刷新，同一次动作连续写入核对最终视图。另测局部闭包返回后的写回、按钮在 Run 前创建、输入中文及外部 Set |
| 错误和生命周期 | 拒绝带参或异步 Body/动作且无函数体副作用，错误 Body 返回值、非法子节点、渲染时创建或写状态、嵌套 Run 均有明确诊断。回调中抛出唯一消息，确认先关闭、后抛出、旧事件无效、无重复执行 |
| Backends | 使用测试探针记录当前后端真实函数入口，禁止解释回退。IL 验证打开，检查捕获变量和异常解包。VM 预放栈哨兵，在回调中途抛错，核对栈深、帧、异常边界、外层 catch 和后续运算 |
| Integration | 扩展 GuiBindingIntegrationTests 和 GuiTemplateEndToEndTests。A/B 桌面互不串用，未注册桌面仅在 Run 报错。模板生成、帮助、--tests 和普通脚本不初始化图形平台 |
| 真实窗口 | 参数化 GuiRealWindowTests 的 -f 调用。每种模式分别测键盘和鼠标、缩放、输入法组合、焦点和选择保持、失焦更新、正常退出 0、动作异常关窗非零并保留原消息。另测已有事件循环与同进程第二次启动拒绝 |

同步 tests/TestFiles/Conformance/manifest.json 和 tests/Catalog/api-catalog.json 的 modeExpectation、knownDifferences。新增资源同步 resource-index.json。后端专属脚本放 tests/TestFiles/Backends/Compiler 或 VirtualMachine。真实桌面标 EnvironmentRequired，性能和并发测试标 Performance 并单独跑，默认档不计作这些场景的通过证据。

## 实施验证命令

```sh
dotnet build Old8Lang.slnx -c Release
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~GuiRealWindowTests"
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

重新执行上方基线并测试生成项目。记录构建版本、执行模式、用例数、跳过原因、失败位置和平台。零匹配或跳过不得记为通过。
