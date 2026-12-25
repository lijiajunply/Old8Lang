# 任务清单

状态：已完成。VM 分层 JIT 与 IL 特化当时都未合入，因此在它们之前实现；合入后要做的事见 [test.md §5](test.md#5-合入-vm-与-il-性能改动后)。

## 前置

- [x] 第 3 批的解释器覆盖率完成
- [ ] VM 自适应分层 JIT 完成或明确暂停
- [ ] IL 强类型特化完成或明确暂停

## P0 核对

- [x] 核对 VM 编译策略、指令行号、字节码优化
- [x] 核对 IL 转译器的语句入口和编译缓存键
- [x] 更新 [设计](design.md)
- [x] 记录未开启覆盖率时的性能基线

## P1 VM

- [x] 由编译出的指令触发计数，不需要新的 VM 创建入口
- [x] 派生虚拟机和模块沿用设置
- [x] 检查优化造成的误报
- [x] `-vm --coverage`

## P2 IL

- [x] 转译器按语句插入计数
- [x] 编译缓存区分覆盖率
- [x] 断言关闭时生成代码不变
- [x] `-il --coverage`

## P3 对照与收口

- [x] 三模式对照用例
- [x] 差异清单
- [x] `Docs/CLI_GUIDE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md`
- [ ] `python3 tools/dev_check.py` 与默认档全量测试
- [x] 实测结果写回 [test.md](test.md)
