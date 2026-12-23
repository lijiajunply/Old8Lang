# 任务清单

状态：方案完成，代码未开始。前置：第 3 批的带参数回调完成，且 VM 分层 JIT 与 IL 特化 P4 已合入。

## P0 压力验证

- [ ] 三模式同时执行同步函数与异步函数，覆盖闭包、类实例、异常、全局读写
- [ ] 记录结论，决定是否继续 P3、P4

## P1 回调契约

- [ ] `IBoundNativeCallback.InvokeAsync`
- [ ] 解释、IL、VM 实现，移除 `RejectedAsyncNativeCallback`
- [ ] 检查所有调用方：只接受同步函数的入口仍要拒绝异步

## P2 Web

- [ ] 处理器、`Before`、`After` 接受异步
- [ ] 同步函数返回任务时等待
- [ ] 停止时限与超时警告
- [ ] 逐个处理的并发请求用例

## P3 后台写状态

- [ ] `IGuiDesktop.Post` 与 Avalonia 实现
- [ ] `GuiSession` 按线程选择立即刷新或转交
- [ ] 测试替身增加可控队列

## P4 异步按钮

- [ ] 绑定接受异步函数
- [ ] 防止同一按钮重复进入
- [ ] 错误转到界面线程
- [ ] 关闭窗口后的任务与错误处理

## P5 多窗口

- [ ] 窗口管理器，拆出应用退出逻辑
- [ ] `Gui.OpenWindow`、`Close`、`IsOpen`
- [ ] 共享状态、主窗口关闭、子窗口出错
- [ ] macOS 真实窗口检查

## P6 收口

- [ ] `tests/Catalog/api-catalog.json` 登记新 API
- [ ] `Docs/API_REFERENCE.md` §4.11、§4.12，写明逐个处理和共享变量限制
- [ ] `Docs/MODE_SUPPORT.md` 的 WebAPI、GUI 和已知限制
- [ ] `Docs/CHANGELOG.md`
- [ ] `python3 tools/dev_check.py` 与默认档全量测试
- [ ] 实测结果写回 [test.md](test.md)
