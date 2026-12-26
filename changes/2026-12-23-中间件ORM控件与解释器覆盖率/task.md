# 任务清单

状态：代码完成（2026-12-24），实测见 [test.md](test.md)。

## P0 公共部分

- [x] 固定 `JsonSerialize` 对类、记录、联合类型、嵌套对象的现有输出
- [x] 抽出 `LanguageValueProjection`，`JsonSerialize` 改为调用它
- [x] `IBoundNativeCallback` 增加带参数的 `Invoke`，补解释器、IL、VM 实现

## P1 中间件

- [x] Web 回调绑定迁移到 `NativeCallContext`
- [x] `Before`、`After` 及执行顺序
- [x] `response.Status`、`Header`、`SetHeader`
- [x] `request.Set`、`Get`
- [x] 三模式契约用例

## P2 ORM 与序列化

- [x] 验证三模式支持一个模块导出多个静态类
- [x] 各数据库的名称引用与 SQL 生成
- [x] `Table` 及六个方法
- [x] 注入用例
- [x] 事务内的读写。真实 MySQL、PostgreSQL 标 `EnvironmentRequired`
- [x] MessagePack 接受类实例

## P3 集合状态

- [x] 深拷贝、内容比较、嵌套上限
- [x] `Bind()` 支持布尔和数值

## P4 控件

- [x] 渲染代码按控件拆分文件
- [x] `GuiSession` 改为收集所有绑定
- [x] `Checkbox`
- [x] `Select`
- [x] `Slider`
- [x] `Scroll`
- [x] `Table`
- [x] macOS 真实窗口检查（能打开、刷新、关闭；外观未人工确认）

## P5 覆盖率

- [x] 从语法树收集可执行行
- [x] 确认生成器、异步函数、表达式函数体、循环体都能被记录
- [x] `CoverageHook` 与 Cobertura 输出
- [x] `--coverage` 参数及冲突检查

## P6 收口

- [x] `tests/Catalog/api-catalog.json` 登记新 API
- [x] `Docs/API_REFERENCE.md` §4.11、§4.12
- [x] `Docs/MODE_SUPPORT.md` 的 WebAPI、GUI、宿主专用入口
- [x] `Docs/CLI_GUIDE.md` 的 `--coverage`
- [x] `Docs/CHANGELOG.md`
- [x] `python3 tools/dev_check.py` 与默认档全量测试
- [x] 实测结果写回 [test.md](test.md)
