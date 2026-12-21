# 逐项实施与验收

编号链接指向 [原清单](../Todo.md) 在基线提交的行号。勾选代表完成修复和验收。以下输出均为目标或需核对的历史现象。

## A 首批

- [x] [T24](../Todo.md#L146) VM 保留 try 末尾清理跳转。原例依次输出 `fin:1 / fin:2 / done / f-fin / r:4`，另测尾部 break、嵌套 finally 和 return，各层恰清理一次。
- [x] [T18](../Todo.md#L110) 追踪两个 OldLib 包中四个 DLL 的生产者和消费者。若为构建产物，在临时项目生成并移出静态索引，若为必需夹具则提供可重建来源。干净检出及测试后索引都通过，两个包仍能加载。
- [x] [T31](../Todo.md#L191) 对照新 TRX 将两个递归跳过项映射到 ErrorHandlingRetainedTests，核实去重后移除失效的 UnexpectedInputsTests 条目。保留跳过理由，新增未声明和缺失声明均为零。
- [x] [T38](../Todo.md#L210) Nightly 脚本改用 `SemaphoreCreate(4, 4)`，保持四个初始许可和上限。四线程各 30000 次，计数 120000。原 16 项均有有效结果且门禁退出 0。

## B 执行与解析

- [x] [T26](../Todo.md#L158) WaitAll 覆盖空、单、多任务的赋值和语句，赋值为空且无 IL001，故障任务仍传播错误。加另一 void 调用作对照。
- [x] [T25](../Todo.md#L151) async for 遍历嵌套列表与元组均输出 `1:a / 2:b`，核对长度不匹配与单变量遍历。
- [x] [T35](../Todo.md#L198) 连续两行元组解构生成两个赋值节点，校验位置和最终变量值。带注释、跨行调用和括号内换行不回退。
- [x] [T29](../Todo.md#L185) 恢复复合赋值 golden，乱序重复解析同一文本 AST 稳定，同一作用域临时名无碰撞，带副作用左值只求值一次。
- [x] [T23](../Todo.md#L139) if、for、catch 内闭包验证外部写入及闭包写回，原例 `after / 1 / 2`，遮蔽和独立调用不串值。

## C 模块

- [x] [T09](../Todo.md#L71) 解释器从声明文件目录解析 lib 内二级导入，换工作目录仍成功，缺失文件指向正确来源。
- [x] [T19](../Todo.md#L114) VM 两目录各导入 ./base.old8 得 `ONE:one / TWO:two`，逆序一致，同文件不同相对写法只初始化一次。
- [x] [T06](../Todo.md#L56) 解释器分别实例化两个模块同名 Base 的子类，得到 `A-child / C-child`，同模块真重复仍报错。
- [x] [T05](../Todo.md#L49) IL 别名调用与本地调用分别得 `A / LOCAL`，交换声明顺序并复查普通导入冲突规则。
- [x] [T07](../Todo.md#L61) IL 同名基类 super 得 `one:one / two:two`，切换导入顺序及 Base as BaseA 后仍定位正确。
- [x] [T08](../Todo.md#L66) IL 不预先声明 extends 类，冒号继承导入父类得 `base-A:colon`，对照接口、mixin 和未知类型。
- [x] [T20](../Todo.md#L120) 解释器冒号混入别名 L 后 this.tag() 得 `log`，对照非别名及方法冲突。
- [x] [T21](../Todo.md#L127) 解释器 EA、EB 同名业务异常分别命中且不交叉捕获，未导入原名得 `business-original:FALLBACK`，模块限定名仍正确。
- [x] [T10](../Todo.md#L76) IL 父方法调用自有 tagA 得 `A-helper:child`，调用方同名函数不干扰。
- [x] [T11](../Todo.md#L81) VM 模块方法读取 baseValue 得 43，声明模块更新后读到新值，调用方同名变量不变。
- [x] [T16](../Todo.md#L102) 重复加载同一路径 DLL 后宿主 is WebApiServer 与 As<T>() 通过，验证不同路径冲突及原路由行为。

## D 测试与环境

- [x] [T13](../Todo.md#L90) 逐一核实跟踪的 session.json，测试在临时项目写入，保留必要的脱敏夹具。连续两轮测试前后工作树差异一致，不整体忽略 .old8ide。
- [x] [T15](../Todo.md#L98) 三条公网 HTTP 用例改用动态端口回环服务，记录请求头、方法和响应。断开外网仍通过，服务按用例释放。
- [x] [T37](../Todo.md#L206) 对照 Python.NET 支持的 ABI、架构及子进程实际加载路径，向 CLI 传递匹配的 PYTHONNET_PYDLL。简单脚本及 PythonExternCli_ExitsAfterExecution 正常退出，再跑严格性能档。
- [x] [T12](../Todo.md#L88) 记录采样线程、起止计数和分配时点，让受控分配落入统计窗口，保留 TotalAllocatedBytes > 0。内存断言按性能档验证。
- [x] [T14](../Todo.md#L94) 用有界完成等待替代 Sleep(500)，超时报告各线程进度，四线程完成后精确断言 400，归 Performance。
- [x] [T17](../Todo.md#L106) 按用例追踪 API-STC-TR002-N1 的输出捕获和恢复，注入并行干扰验证是否串流。确认后隔离输出，三模式原断言通过且无泄漏。
- [x] [T28](../Todo.md#L175) 记录 retain-closures 退出原因、预算和可收集程序集存活数。若受进程 GC 干扰，以独立进程验证正常退出 0、预算触发非零。GC 压力另归性能档。
- [x] [T30](../Todo.md#L186) 记录 didChange 版本和诊断发布顺序，区分旧分析覆盖与客户端误取。按 URI 和版本关联或用可控分析屏障，最终诊断为空且不被旧结果覆盖。

## E 文档与契约

- [x] [T34](../Todo.md#L197) 核对 Exec、exec 的代码字符串和动态输入，修正 API 表及 OS 段交叉说明，标明 IL 限制，用 Old8Lang 输出验证。
- [x] [T22](../Todo.md#L132) 决策后测试 Plain、P、模块限定名与兜底捕获，分别断言别名和原名，保留 T21 对照。
- [x] [T27](../Todo.md#L162) 受控反序完成、多个已完成、空集、失败及取消逐项验证 WhenAny，记录结果和剩余任务状态。
- [x] [T32](../Todo.md#L195) 对照 999_999_999 和普通数字，补合法与非法边界用例，使词法、语法手册及 EBNF 一致。
- [x] [T33](../Todo.md#L196) ToDictionary、ToLookup 分别验证单参、双参、重复键与分组，文档签名和参数诊断一致。
- [x] [T36](../Todo.md#L202) 对 Label(99)、99 as Color、Color(99) 及合法值分别登记三模式结果、错误阶段和位置，排除 CLR 空引用。

## F 持续观察

- [x] [T01](../Todo.md#L7) 复用 AwaitInterleavingMatrixTests，对比返回值与输出捕获，记录挂起恢复和线程事件，双分支均不得返回空串。
- [x] [T02](../Todo.md#L19) 对照全局重绑与不重绑、同步与挂起恢复，检查 recv 提升字段。原例返回 `user!` 且全局为空，无 MoveNext NRE。
- [x] [T03](../Todo.md#L30) 同步 lambda 内 await 记录调用次数和副作用，严格核对 `sync:1 / final:2:2 / done`，拒绝静默退出。
- [x] [T04](../Todo.md#L40) 复用 AsyncGeneratorSameProcessProbeTests，改变前置编译顺序，记录每次 yield、恢复与结束。区分原探针首值 10 与现有用例计数 10，断言完整序列、数量及总和。
