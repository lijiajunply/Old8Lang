# 任务清单

状态：已完成。VM 分层 JIT 与 IL 特化 P4 当时都未合入，因此在它们之前实现；两者合入后需重跑 P0 压力用例。

## P0 压力验证

- [x] 三模式同时执行同步函数与异步函数，覆盖闭包、类实例、异常、全局读写
- [x] 记录结论，决定是否继续 P3、P4

## P1 回调契约

- [x] `IBoundNativeCallback.InvokeAsync`
- [x] 解释、IL、VM 实现，移除 `RejectedAsyncNativeCallback`
- [x] 检查所有调用方：只接受同步函数的入口仍要拒绝异步

## P2 Web

- [x] 处理器、`Before`、`After` 接受异步
- [x] 同步函数返回任务时等待
- [x] 停止时限与超时警告
- [x] 逐个处理的并发请求用例

## P3 后台写状态

- [x] `IGuiDesktop.Post` 与 Avalonia 实现
- [x] `GuiSession` 按线程选择立即刷新或转交
- [x] 测试替身增加可控队列

## P4 异步按钮

- [x] 绑定接受异步函数
- [x] 防止同一按钮重复进入
- [x] 错误转到界面线程
- [x] 关闭窗口后的任务与错误处理

## P5 多窗口

- [x] 窗口管理器，拆出应用退出逻辑
- [x] `Gui.OpenWindow`、`Close`、`IsOpen`
- [x] 共享状态、主窗口关闭、子窗口出错
- [x] macOS 真实窗口检查

## P6 收口

- [x] `tests/Catalog/api-catalog.json` 登记新 API
- [x] `Docs/API_REFERENCE.md` §4.11、§4.12，写明逐个处理和共享变量限制
- [x] `Docs/MODE_SUPPORT.md` 的 WebAPI、GUI 和已知限制
- [x] `Docs/CHANGELOG.md`
- [x] `python3 tools/dev_check.py` 与默认档全量测试
- [x] 实测结果写回 [test.md](test.md)
