# 任务清单

状态：方案完成，代码未开始。前置：第 2 批的 `WebApiResponse` 完成（仅 P1 需要）。

## P0 公共部分

- [ ] 固定 `JsonSerialize` 对类、记录、联合类型、嵌套对象的现有输出
- [ ] 抽出 `LanguageValueProjection`，`JsonSerialize` 改为调用它
- [ ] `IBoundNativeCallback` 增加带参数的 `Invoke`，补解释器、IL、VM 实现

## P1 中间件

- [ ] Web 回调绑定迁移到 `NativeCallContext`
- [ ] `Before`、`After` 及执行顺序
- [ ] `response.Status`、`Header`、`SetHeader`
- [ ] `request.Set`、`Get`
- [ ] 三模式契约用例

## P2 ORM 与序列化

- [ ] 验证三模式支持一个模块导出多个静态类
- [ ] 各数据库的名称引用与 SQL 生成
- [ ] `Table` 及六个方法
- [ ] 注入用例
- [ ] 事务内的读写。真实 MySQL、PostgreSQL 标 `EnvironmentRequired`
- [ ] MessagePack 接受类实例

## P3 集合状态

- [ ] 深拷贝、内容比较、嵌套上限
- [ ] `Bind()` 支持布尔和数值

## P4 控件

- [ ] 渲染代码按控件拆分文件
- [ ] `GuiSession` 改为收集所有绑定
- [ ] `Checkbox`
- [ ] `Select`
- [ ] `Slider`
- [ ] `Scroll`
- [ ] `Table`
- [ ] macOS 真实窗口检查

## P5 覆盖率

- [ ] 从语法树收集可执行行
- [ ] 确认生成器、异步函数、表达式函数体、循环体都能被记录
- [ ] `CoverageHook` 与 Cobertura 输出
- [ ] `--coverage` 参数及冲突检查

## P6 收口

- [ ] `tests/Catalog/api-catalog.json` 登记新 API
- [ ] `Docs/API_REFERENCE.md` §4.11、§4.12
- [ ] `Docs/MODE_SUPPORT.md` 的 WebAPI、GUI、宿主专用入口
- [ ] `Docs/CLI_GUIDE.md` 的 `--coverage`
- [ ] `Docs/CHANGELOG.md`
- [ ] `python3 tools/dev_check.py` 与默认档全量测试
- [ ] 实测结果写回 [test.md](test.md)
