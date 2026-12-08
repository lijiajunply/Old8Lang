# 测试计划与核查记录

## 1. 本次方案核查（2026-12-08）

已读取 Todo 与索引指定的开发/测试文档，静态核对类型兼容、赋值分派、推导式追加、字符串迭代与锁包装器入口。结论是形成可实施方案，未修改产品代码，未运行 build/xUnit/三模式复现，不能据此判断问题当前已复现或已修复。

文档检查实测：`git diff --check` 通过；Python 校验 5 份文档齐备、spec 中 R01–R13 唯一且完整、新文档相对链接目标存在、无行尾空白，全部通过。历史参考路径有归档迁移，本次未补写归档文件。

工作区并行变化：读取后发现 Todo 的历史已完成 async 参数污染段落被其他修改移除；已核对不影响本轮开放项范围，保留该修改，本次未编辑 Todo。

## 2. 验收矩阵

| 条目 | 正常与边界覆盖 | 关键否定断言 |
|---|---|---|
| R01 | 同步/受控挂起、异常、lambda 作为参数、重复调用、捕获写回 | 调用前后日志完整且各一次，不接受退出码 0 但无输出 |
| R02 | 7 个成员、返回值、错误实参数量/类型、Update 成功与抛错 | 抛错后 Get/Set 仍可执行；实参和回调不重复求值 |
| R03/R07 | object/any/string/用户类/T?；声明/参数/同步及 async 返回 | null 保留为 null；无 return 的 void 不被错误当作 null |
| R05/R06 | int/double/bool/char、直接/函数返回 null、局部/参数/全局/捕获写回 | 带注解槽拒绝后旧值不变；无注解仍动态；错误类型不能混入 T? |
| R04 | 参数计数、分支、默认参数、闭包捕获后写回、同名局部 | 保留真实槽位，拒绝错误类型，不产生多余局部遮蔽参数 |
| R08 | 全局/局部/参数返回对象、成员链、全局重绑定、null 接收者 | 无 InvalidProgramException/IL001；null 使用语言级诊断 |
| R09 | 裸字段/this.field、多实例、字段与参数/局部同名、字段类型检查 | 不写错实例，不把参数或局部回写到字段 |
| R10 | 只读/可写、同步具名函数/lambda、逃逸、多层、多闭包、遮蔽 | 外层写回可见、不同调用隔离、捕获宿主目录不丢失 |
| R11 | 嵌套投影与多个 for、空/过滤、同名迭代变量、修改一个内层列表 | 完整嵌套内容和独立性，不能仅断言 Length |
| R12 | 推导式位于第一/中间/最后实参、静态/普通/实例调用、重复调用 | 前序参数不丢、不残留 null、作用域结束不泄漏循环变量 |
| R13 | 空/静态/动态/函数返回字符串、嵌套循环、break/continue、弃元 | ToUpper 可用；非字符串来源 char 语义保持；资源正确释放 |

IL 相关项验证内存编译与持久化 DLL 独立进程执行；VM 相关项验证直接执行与字节码序列化往返。不要新增只复述实现细节的测试，以输出、状态、错误和真实编译产物行为断言。

## 3. 命令与顺序

实施时先阅读各 TestFiles 模式目录 README。用例分别放 SyntaxTests / InterpreterTests / CompilerTests / VirtualMachine，不把新测试源放入 change 的 artifacts。`.old8` 注释用 `//`，输出用 PrintLine；期望失败文件最后一行写 `error`，错误类型仍需 xUnit 精确断言。

```bash
dotnet build Old8Lang.sln
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~<RegressionClass>"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

上面 `<case>`/`<RegressionClass>` 是实施占位，尚无对应新测试，不能原样执行。新增/修改语法严格逐级通过；修前预期失败单独记录，不冒充已通过的四级验收。修后任何一级出现新失败就停止该项推进。

默认档仅加入稳定功能回归；锁并发、依赖 Sleep 同步或墙钟/分配断言的测试标 Performance，带 performance.runsettings 执行。默认 filter 与性能 filter 是 AND，匹配 0 项不算通过。不为被排除的偶发 await 启动专项压力调查。

## 4. 后续实测记录格式

每条记录：R 编号 / 提交号 / 命令 / 后端 / 修前输出与退出码 / 修后结果 / 用例数 / 日志路径 / 未解决限制。超时与主机崩溃必须独立记录；完整默认档中的无关失败写全局 Todo 并报告，不能改用筛选结果宣称全套通过。
