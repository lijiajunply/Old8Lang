# 测试计划与记录

## 当前记录

2026-12-07：本次只新增设计文档和入口索引；未改产品代码。未执行 dotnet 构建、功能或性能测试，不声称拟议语法可运行。已检查文档状态、相对链接和 diff 空白。以下均为待实施测试。

## 功能矩阵

| 范围 | 必测项目 |
|---|---|
| 解析 | 元组/括号歧义、函数参数、嵌套 for/if、类型注解、换行、非法组合、管道结合/优先级 |
| 求值 | 来源一次求值、创建零读取、逐项过滤投影次数、内层来源次数、外层绑定变化、源对象重绑定 |
| 生命周期 | 重复来源重新执行、单次来源第二次报错、并发获取拒绝、break/异常/嵌套释放、闭包和宿主隔离 |
| 操作 | 空来源、Take(0)、负数、少于n、恰好n不多读、无限来源取有限项、SelectMany内层退出 |
| 管道 | 左侧/目标/参数顺序、函数引用、默认/命名参数、错误阻断、显式await、无隐式并发 |
| 容量 | 初始Count=0、Hint空时零元素数组、首次min、min=0、expected=0/小于min/超大、非法数值、溢出、超expected继续追加、直接预留实际分配 |
| 并发 | 最大活动数及总许可上限、慢首项重排有界、背压、capacity<concurrency、多阶段预算相加、外部Channel不关闭 |
| 故障取消 | 受控任务交错、首故障、外部取消、消费者break、清理异常优先、所有任务被观察和回收 |

使用受控计数/TCS/屏障验证顺序，不用 Sleep 猜测完成。无限来源测试需预算/超时防止失败时挂死；取消不合作工作使用可控终结门。

## 测试顺序与命令

先 `dotnet build Old8Lang.sln`。每项新增语法的用例依次放入下列目录执行，前级不过不进后级：

```bash
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

命令中 `<case>` 为将来实际用例名，不是当前存在的文件。注释用 //、输出用 PrintLine、预期失败最后一行 error。IL 用例补足类型。修改装配/作用域派生必须跑 Architecture。无关失败记 changes/Todo.md。

## 性能计划

对照手写循环、已有列表推导式、yield：空/小/百万元素全量、只取前10项、低命中过滤、多层展开、重复遍历、慢生产/慢消费、CPU/IO工作分别测量。容量对照默认增长、立即百万预留、Hint(min=4)的空/少/百万/超提示及大小批量追加。

固定源树、Release二进制和环境，交错多轮，分别报告构建/编译、冷启动、热执行、分配、峰值/释放后存活、吞吐与延迟。不将线程局部分配计数冒充全异步分配。性能/并发用例标 Category=Performance；仅关键粗阈值用 PerformanceSmoke（实测5～10倍）。容量/融合候选以相同语义基线判断，无收益如实回退；结果、回收与内存预算分别验证。
