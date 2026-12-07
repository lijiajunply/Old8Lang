# 测试计划与实测记录

日期：2026-12-07。状态：仅方案阶段，功能未实现。以下命令和用例是实施计划，不代表已经运行通过。

## 本次实际检查

- 通过只读检查确认当前 Host 注册、Extern 枚举工厂、Core 预处理顺序、包配置字段和 Sonqelra 接口与设计依据一致。
- Python 文档检查通过：五份文件非空，7 处相对链接均存在，五份 AGENTS 索引入口完整，Markdown 代码围栏配对。
- `git diff --check` 退出码 0，无空白错误。检查期间发现其他任务正在新增方案文件与索引；本任务未修改其内容。
- 未新增运行时代码、AST、配置字段或测试文件；未运行 build、xUnit 或三后端命令。本次文档检查不证明功能可用。

## 实施时测试矩阵

| 范围 | 必测场景 |
|---|---|
| 原文边界 | 3/4/更多引号、正文含短引号串、空正文、闭合缩进、未闭合、非法同一行布局、连续多个块 |
| 保真与兼容 | LF/CRLF、中文/非 BMP、反斜杠、DSL 注释与括号、DSL 内预处理样式文本、宿主字符串/注释中的假前缀、旧 dsl 变量/函数 |
| 条件编译 | 活动分支 DSL 原文完整；禁用分支不产生 DSL 执行；源行列稳定 |
| 执行时机 | -s 和 Old8Lang 编译零 DSL 调用，死分支不执行，循环每次执行，不自动导出 |
| 结果与类型 | object 注解、保存/传参/返回、异插件值拒绝、异宿主值拒绝、异常链和无效返回值 |
| 诊断 | 本文档块首/中/末行、外部导入文件、多个关联位置；含 CRLF 和 Unicode 的行列映射 |
| 宿主隔离 | 两个宿主相同 DSL id 不同实现、空目录、重复注册、Build 后禁止修改、闭包/生成器/模块/IL 保持上下文 |
| 包入口 | 未还原包、未配置 DSL、错误入口类型、契约不兼容、同名依赖冲突、共享接口身份、第二插件安装 |
| Sonqelra | 最小乐谱摘要、MIDI/MusicXML 内容、相对和嵌套导入、改变 CWD、显式导出、失败后已写文件行为 |
| 产物 | IL 新进程运行；VM 序列化/重载/新进程；缺插件和版本不匹配；旧格式按规则兼容或拒绝 |

通过等价领域摘要、标准化事件列表和导出文件解析结果断言一致性；不只检查“文件存在”。性能和并发耗时用例按仓库规则分档，不使用脆弱的固定耗时阈值。

## 四级命令（文件在实施阶段新增）

每一级先运行对应聚焦 xUnit，再运行该级 .old8；前一级失败不得进入下一级。真实测试文件使用以下路径，文件注释用 //，打印用 PrintLine，负例最后一行为 error。

```bash
dotnet build Old8Lang.sln
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/dsl_plugin_basic.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/dsl_plugin_basic.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/dsl_plugin_basic.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/dsl_plugin_basic.old8
```

## 集成门槛

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
```

IL 持久化、字节码编译/重载、临时包安装命令在实施时按 CLI_GUIDE 对应章节确认后补入，不假定尚不存在的 DSL 命令。每次记录日期、版本、命令、退出码、输出摘要、产物位置和失败归属。无关失败只记 changes/Todo.md，不顺手修复。
