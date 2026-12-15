## 测试

业务层测试无需启动 HTTP 服务进程，可选任一后端执行：

```bash
old8lang run test
old8lang run test-il
old8lang run test-vm
```

其中 `old8lang run test` 使用项目配置的默认运行模式；也可直接执行 `old8lang -il tests/test_main.old8` 或 `old8lang -vm tests/test_main.old8`。
