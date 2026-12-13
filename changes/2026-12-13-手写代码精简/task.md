# 执行清单

[阶段计划](plan.md) · [验证与批次记录](test.md)

- [x] 初筛规模、重复片段与风险，确定 20% 工程目标。
- [x] P0 记录基线提交、平台、SDK、构建、默认档、环境档、性能样本和公开契约。
- [x] P0 建候选表，逐项登记所属阶段、路径、预估删除与新增、动态入口、测试和回滚点。
- [x] P1a 先补类、接口、函数的多参数、嵌套泛型、可空、约束合并、缺冒号和未知参数用例，对比 AST、错误消息与位置。
- [x] P1b 仅共用泛型参数解析，运行定向与默认档验证，复算净收益并决定推广范围。
- [x] P1c 核查其余完全重复及疑似不可达代码，逐项记录保留或删除理由。
  - 全仓归一化 25 行扫描 40 处、15 行补充扫描约 30 处；完全重复方法 0 组，未发现不可达分支。
  - 保留（语义或上下文不同）：`VirtualMachine.Exceptions` 三个 finally 执行器的 Return 语义不同（throw 分发试做回退）；`GlobalVariableAnalysis` 与 `LockedBindingAnalysis` 的 SelectCase 处理不同；async for-in 与 for-in 的 finally dispose/循环变量阴影恢复不同；CodeGen `--dry-run` 与 `--preview` 参数行为不同。
  - 迁入 P5e 候选（语义等价，待特征测试钉住）：Verify/Unpack/Sign 三处 `GetPackagePath`；lambda 与闭包工厂的子 `LocalManager` 初始化；9 个静态类型 token 发射方法；函数体默认返回值发射；静态字段存储；FieldVar→TypeBuilder 字段查找。
- [x] P2 分批收敛解析约束和参数检查，验证错误路径与求值顺序（9a33f789，净 −119）。
  - [x] 同步/异步函数签名前缀与返回类型尾部共用 `ParseFunctionSignature`/`ParseFunctionSignatureTail`，async 箭头单标识符分叉保留。
  - [x] for-in / async for-in 标识符列表共用 `ParseForInIdentifiers`。
  - [x] LINQ 范围变量与查询体共用 `ParseRangeVariableAndSource`/`ParseQueryBody`，主查询与 `into` 延续错误文案保持不同。
  - [x] where 子句核共用 `ParseWhereClauseCore`（类/函数缺冒号路径参数化）、implements/with 名单共用、`ParseIdentifierToken` 上移 ParserBase。
  - [x] 27 条特征测试先于重构全绿；Parser 1045/1045；干净七项目默认档退出码 0。
- [x] P3a 对一个简单函数族验证注册、解释、IL 和 VM 行为及分配。
- [x] P3b 按族迁移，复核剩余差额并更新后续候选预算。
  - [x] P3c Char/String 无参实例方法三端骨架（27837a28，净 −488）。
  - [x] P3d List 排序六方法共用 `ListSortMethodBase` 骨架与 `Less`（ccbd54c0，净 −272）；List/Generic 其余方法经归一化扫描无完全重复，剩余以跨文件静态辅助提取推进。
- [x] P4 按资源所有权拆分循环与运行时规则，验证提前退出、异常、取消和释放。
  - [x] P4a for-in / async for-in 循环变量绑定收敛到 `LoopVariableBinding`（0ed9477f，净 −195）。
  - [x] P4b try/catch 匹配与 while 条件求值收敛到统一辅助（5d9ce32d，净 −31）。
  - [x] 其余分支核查后保留：同步 `ForInStatement.GenerateDictionaryIl` 需双路径——普通函数体内循环变量走 `AddLocalVar`，async 函数体内（`local.AsyncStateMachineGenerator != null`）必须经 `DefineVariable`/`StoreVariable` 提升为状态机字段才能跨 `await` 存活；`AsyncForInStatement.GenerateDictionaryIl` 的字典分支一律 `AddLocalVar`，其状态机提升在 `GenerateAsyncEnumerableIl` 内单独处理。两处局部槽声明位置（循环外 vs 循环内）与 finally dispose/循环变量阴影恢复路径也不同，不能证明等价，保留独立实现，本项净减少 0 行。
- [x] P5 分别审查 IL、VM、LSP，保留无法证明等价的分支。
  - [x] P5a IL：比较运算发射路径收敛（5a0dec06，净 −210）；`DotOperatorILHelper`（2,946 有效行）结构级重复扫描 0 处，无安全抽取点。
  - [x] P5b VM：`BytecodeCompiler` 三个函数编译入口共用前后置流程（8f332aa9，净 −37）；`VmStaticClassRegistry` 仅别名注册数据；`VirtualMachine.Exceptions` 三个 finally 执行器的 Return 语义按路径不同，throw 分发抽取实测 +19 行已回退。
  - [x] P5c LSP：`SemanticAnalyzer`（1,743 有效行）结构级重复扫描 0 处，无可证明的重复或不可达分支。
  - [x] P5d 工具链与编译器包装：LSP 补全项构造、符号表函数登记、包命令选项/密码读取、编译器失败日志与 AnyLangValue 二元发射共用辅助（761ef47c，净 −307）。
  - [x] P5e P1c 迁移候选：lambda 与闭包工厂子 `LocalManager` 初始化、9 个静态类型节点发射、verify/sign/unpack 包路径解析共用（1b6f48da，净 −84）；批次首轮 Runtime 分配采样用例偶发失败已登记 Todo，干净默认档复跑通过。
  - [x] P5f P1c 迁移候选：`LocalManager` Clone/Restore 复制辅助、泛型特化派生 `LocalManager` 复用 `CreateInferenceLocal`、默认值发射合并到 `GenericIlEmitHelpers`、`GetClassInfo`/`GetMemberInfo` 解释路径委托 `ReflectionHelper`（b8574027，净 −229）；特征测试钉住恢复集合边界与 string 缺省返回归一化。
- [x] P6 核对实际净减少、未完成目标、剩余风险与全套测试结果，形成结论（见 [test.md#P6 总验收](test.md#p6-总验收2026-12-13)）。
  - 净减少 4,382 / 目标 35,032（12.51%）；干净默认档 GATE_EXIT=0，性能档 214/214 与环境档（python 10+13，mysql/postgres/mqtt 10/10）通过；基线编译的 `.o8c` 在 HEAD 执行语义一致；公开面仅 6 个排序辅助静态方法由同实现新位置替代；两轮基准无方向一致的回退；按 spec 回退条款收口并列出继续所需设计决策。

## 候选表

预估为方案期初筛值；每批实测后回填并重排。回滚点均为该批开始前的提交。

| 阶段 | 候选 | 预估删除 / 新增 | 动态入口与风险 | 测试 | 回滚点 |
|---|---|---|---|---|---|
| P1b | 泛型参数解析共用（已完成 dcc5840d） | 405 / 214 | 反射无；解析入口不变 | Parser 特征测试 + 默认档 | 171139a7 |
| B | DatabaseLib 三驱动包装器（已完成 a8772a45） | 678 / 198 | 公开类型签名保持；Dapper 行为不变 | Libraries 144 + 默认档 | dcc5840d |
| P1c | 其余完全重复方法：0 组（已核查）；疑似不可达待逐项确认 | 待定 / 待定 | 反射、字符串绑定需先查 | 对应项目 | a8772a45 |
| P3a | AtomicInt 8 函数 × 4 内部方法试行公共参数检查与 IL/VM 调用辅助（已完成 47b69103，净 −132） | ~200 / ~120 | 名称别名、参数数量、求值次数、IL 调用目标 | Runtime + Conformance + 三模式 | P1c 后 |
| P3b | 并发全局函数族（Mutex/Semaphore/ReadWriteLock/CountDownLatch/CyclicBarrier/Cancellation/Channel 纯 int）（已完成 8d71e7c8，净 −1,041） | ~800 / ~400 | 同上，另加线程语义 | Runtime + PerformanceSmoke | P3a 后 |
| P3c | Char/String 无参实例方法三端骨架（已完成 27837a28，净 −488） | ~600 / ~120 | 方法名别名、IL 辅助方法签名、VM 返回形态 | Conformance 多模式 + 默认档 | 4f613814 |
| P3d | InstanceMethods List/Generic 两族（各约 5.9k 行）：List 排序六方法共用 `ListSortMethodBase`（已完成 ccbd54c0，净 −272）；其余方法经归一化扫描无完全重复 | 实测删除 435 / 新增 106 | 方法名、参数求值、IL/VM 桥接 | Conformance 17 + Backends 55 + 默认档 | 195ffad9 |
| P3d-h | 跨文件静态辅助重复：`GetIlItems`×7、`CompareValues`×2、ValueType 转换×4、`ReorderArgumentsWithNamedParameters`×2、分析器 `GetChildren`×2、匹配评分×2、集合 VM 体×2、泛型拆分×2、Task/Thread `WhenAll/WhenAny`、`SplitTopLevel`×3（已完成 52e57aaa，净 −454） | 删除 1,264 / 新增 740 | 名字解析、常量转换、匹配评分与 VM 集合语义 | Runtime + Conformance + 默认档 | ccbd54c0 |
| P3d-i | 跨文件静态辅助第二轮：装饰器包装合并、反射类型信息字典、`CanAccept`/`MatchScore` 评分收敛、`Slice` 归一化、AST 子节点枚举回调化、`Retry` 参数解析、实例调用桥接（已完成 27fd913b，净 −434） | 删除 885 / 新增 357 | 装饰器返回注解保留、两个基类的参数类型分叉、SelectCase 展开、切片步长错误文案 | Runtime + Conformance + 默认档 | 52e57aaa |
| P2 | 解析器约束与参数检查收敛（已完成 9a33f789，净 −119） | 有效行 1,963→1,844（删除 416 / 新增 584 含 27 条测试） | 错误文案与消耗 token 逐字保持，特征测试钉住 | Parser 1045 + 默认档 | 45bba1c6 |
| P4 | ForIn/AsyncForIn 控制流（相似度 0.171，风险偏高）；P4a 绑定辅助已完成（0ed9477f，净 −195）、P4b try/catch 匹配与 while 条件已完成（5d9ce32d，净 −31）；其余字典遍历分支经核查语义不同保留（同步侧需状态机字段提升双路径，异步侧状态机提升在 `GenerateAsyncEnumerableIl`），P4 收口，其余净减 0 | 有效行合计 −226（P4a −195 + P4b −31） | 取消、释放、finally 路径 | Backends + 默认档 | 9bb765d3 |
| P5 | IL/VM/LSP 大文件重复分支：IL 比较发射已收敛（P5a 5a0dec06，净 −210）；VM 函数编译入口已合并（P5b 8f332aa9，净 −37）；LSP 与其余大文件扫描 0 处可安全抽取重复 | 实际 −247 / +0 新增文件 | IL 栈、字节码序列化、LSP 诊断 | 对应项目 + 默认档 | fa5c5e42（P5a）、5a0dec06（P5b） |
| P5d | LSP 补全/符号表、包命令选项与密码读取、编译器失败日志与 AnyLangValue 二元发射共用辅助（已完成 761ef47c，净 −307） | 删除 601 / 新增 243；有效行 LanguageServer −180、App −97、Compiler −30 | 补全项字段与排序、选项解析错误文案、IL 发射顺序 | LanguageServer 563 + 默认档 | 21ee289e |
| P5e | P1c 迁移候选：子函数 `LocalManager` 初始化、9 个静态类型节点发射、包路径解析（已完成 1b6f48da，净 −84） | 删除 190 / 新增 56；有效行 Compiler −62、App −22 | lambda/闭包捕获绑定、Ldtoken 发射目标、缺参错误文案 | Backends 定向 61 + 默认档 | 2fc6b641 |
| P5f | P1c 迁移候选：`LocalManager` 克隆/恢复复制、泛型默认值发射合并、反射信息解释路径委托（已完成 b8574027，净 −229） | 删除 413 / 新增 260；有效行 Runtime −229 | 恢复集合边界、`Ldloca` 短/长形式、默认返回归一化、反射错误文案 | Backends 定向 40 + Conformance 30 + 默认档 | 92dd7bb1 |
