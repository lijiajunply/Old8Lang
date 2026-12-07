# Todo 确定性缺口修复：测试计划与记录

## 1. 本次方案检查

2026-12-07：仅只读核对仓库源码和文档并编写方案，未运行 build、xUnit、CLI 复现或性能测试。Todo 的历史输出与根因不作为本轮实测。

检查内容：20 项覆盖完整、排除项一致、文档链接有效、任务状态与“尚未实施”一致、diff 无空白错误。实测记录在本文件末尾追加。

## 2. 实施时的门禁

先按每项最小程序取得红测，再修复；.old8 按 SyntaxTests / InterpreterTests / CompilerTests / VirtualMachine 存放，注释使用 //，PrintLine 输出；期望失败用例最后一行写 error。运行脚本前阅读目标模式目录 README。错误用例同时由 xUnit 断言错误类别与位置，不只依赖脚本非零退出码。

语法或语义扩展的跨模式案例严格依次执行：

```bash
dotnet build Old8Lang.sln
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
```

前一级不过不进入下一级；IL 案例补齐类型注解，同时保留原始 Todo 形状验证，不因补注解掩盖缺陷。仅修单后端的问题先复现该后端，再使用其余模式作语义控制。

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

作用域派生/模块装配改动必须跑 Architecture。性能/并发、耗时/GC 断言放 Performance；只有阈值为实测 5–10 倍的关键 smoke 用 PerformanceSmoke。默认 runsettings 与 --filter 是 AND，筛性能项必须显式带 performance.runsettings。性能档在 T18 已隔离后再全量执行，不以测试宿主崩溃后的部分 passed 数判成功。

## 3. 每组必要矩阵

| 组 | 正常路径 | 边界与失败路径 | 扩展验证 |
|---|---|---|---|
| G1 | nullable null/有值、顶层与函数读写 | 局部/参数遮蔽、闭包引用、错误类型与非可空 null | 内存 IL、DLL 加载和独立 dotnet 进程 |
| G2 | 多参数静态调用、async 参数隔离、const 诊断 | 默认/命名/弃元、异常退出、同名只读外层 | 两个交错调用、宿主模块隔离 |
| G3 | 只读/可写捕获、局部快照跨 await | 嵌套逃逸、多实例、异常/取消、同步完成 | 受控未完成任务保证真实挂起，持久化 DLL |
| G4 | 完整遍历和多次 yield | break/return/throw/continue；MoveNext/Current/Dispose 失败 | 清理计数与顺序、嵌套、已修 VM 四出口 |
| G5 | 单/多层推导、普通/别名解构 | 空源、全过滤、缺属性、getter 副作用、别名弃元 | RHS 一次、非全事务赋值基线、VM 字节码往返 |
| G6 | deep(120) 返回 120 | 小栈失败受子进程隔离、超时和非零退出 | 原阈值保留；记录专用线程栈容量；完整性能档 |
| G7 | 确定性副作用轨迹、void await、用户同名、锁标记 | 真挂起/完成任务、?? 右侧计数、作用域遮蔽、锁定删除 | 不用 Sleep 推断顺序；lock 实际同步与读写 |
| G8 | finally 普通执行、返回与异常传播 | 原 return/throw × finally 无控制/return/throw；嵌套 | catch 连续语句及顶层后续语句；普通/async/生成器 |

T15 先核对具体路径；若 foreach 已保证释放，记录控制证据，不人为引入重复释放。T18 的“保护测试宿主”和“降低产品引擎栈开销”是不同结论。T09 的调度压力与故障注入使用受控挂起点或同步原语，不能靠固定等待制造表面一致。

## 4. 后续报告模板

每个 T 项记录：基线提交与工作区差异、运行时/架构、最小源码、命令、修前结果、修后结果、三端差异、边界测试、日志路径、未完成限制。日志放本目录 artifacts/（实际运行时创建），不向 Reports 或 archive 写入。

若出现排除的偶发问题，照实记录对总验收的影响，保持该问题未解决，不扩大修复范围；不得把失败改成通过。其他无关新错误仅记 changes/Todo.md。

## 5. 方案静态检查实测（2026-12-07）

- Python 覆盖核对通过：Todo 当前 21 个未完成项；排除 await 偶发空串后 20 个，与 spec 的 T01–T20 一一对应，无重复或遗漏编号。
- 本方案内 6 个相对文件链接均存在；AGENTS.md 与 Docs/README.md 新入口有效。
- `git diff --check` 通过。未运行编译与功能测试，产品问题仍待复现和实施。
- 工作期间观测到 Todo 的已完成历史段落由外部并发编辑移除；本次未写入 Todo，也未恢复这些改动。未完成项数量仍为 21，方案范围不受影响。
