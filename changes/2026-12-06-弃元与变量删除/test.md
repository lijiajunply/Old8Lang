# 弃元与变量删除：测试计划与记录

## 1. 当前状态

2026-12-06：仅落成方案及计划，未修改语言实现，未运行构建或功能测试。下列命令和用例是实施计划，不是通过记录。文档自检结果另见第 5 节。

## 2. 用例矩阵

| 组 | 必测内容 |
|---|---|
| 语法 | 独立／解构弃元、重复与嵌套弃元、Lambda 弃元参数；del 单变量；拒绝成员／索引／批量删除及缺失目标 |
| 名称兼容 | 普通 `_` 参数与显式声明、外层绑定、分支／前向可见性、删除后 `_` 赋值恢复；`_name`／`__`；单个和多个 Lambda `_` |
| 弃元执行 | 右侧仅求值一次、副作用／异常保留、void 与非 void、await 显式等待、解构校验保留、属性键 `_` 不被误判 |
| 删除基础 | 局部／参数／全局、null 与已删除区别、未知变量／重复删除错误、重新赋值、类型约束、函数值变量 |
| 名称屏障 | 最近可见绑定、删除后不暴露外层／模块／内置同名符号、只读与锁定保护、不允许删除声明与内置符号 |
| 控制流 | 条件删除及合流、循环回边、异常／catch／finally／defer、删除失败后状态不变 |
| 闭包 | 内外双向删除与恢复、逃逸闭包、多个闭包共享、独立调用／循环每轮绑定隔离 |
| 状态机 | await 前后、yield 前后、生成器克隆、结束／提前退出及清理 |
| 后端路径 | IL 类型化槽、全局、捕获及状态机字段；VM 快速／备用／调试执行、字节码序列化往返及版本处理 |
| 工具 | 弃元不进普通符号及捕获列表、普通 `_` 可引用、del 高亮和源位置、可证明的删除后使用诊断 |
| 引用与开销 | 缓存不返回旧值；别名存活与无根可回收分别验证；无 del 变量访问对照；弃元不分配命名槽位 |

错误验证检查错误类别及源位置；不要仅比较三端异常包装文本。静态分析无法确定的删除后使用由运行时检查，LSP 诊断不替代后端语义。

## 3. 测试顺序与命令

每阶段严格遵循：语法 → 解释 → IL → VM，前一级失败不得进入下一级。先阅读各模式测试目录 README，再创建最终用例名称。

```bash
dotnet build Old8Lang.sln

# 将 <case> 替换为该阶段实际用例；本段当前未执行
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8

dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

用例注释使用 `//`，输出使用 `PrintLine`；期望失败的 `.old8` 文件最后一行写 `error`。IL 用例补齐所需类型注解。新增节点先更新手写 Visitor 契约，在 Old8Lang.CodeGen 中预览并重生成。

## 4. 内存和性能方法

- 先断言完整结果及副作用，再衡量分配和可回收性，三者分开报告。
- 优先检查生成 IL、字节码及命名槽位，证明弃元没有普通绑定；必要临时槽位不视为失败。
- 使用隔离方法与弱引用测试旧值失去根后的可回收性，避免测试局部变量或 JIT 生命周期干扰；保留别名的用例必须证明对象仍可用。
- 保留闭包／生成器本体但删除共享绑定时，验证缓存及状态机没有冗余持有旧值；独立合法快照另行判断。
- 同步分配测量预热后使用当前线程分配计数；异步／跨线程场景不能套用同一指标。
- 不以全进程 GC 内存净增量为正或立即下降作为正确性标准。
- 墙钟、GC、分配及并发测试标记 Category=Performance，显式使用 performance.runsettings；确需默认档的粗阈值用例才使用 PerformanceSmoke。
- 比较有／无 del 的同负载版本，记录运行配置、预热、重复次数、分配与耗时；不预设收益比例。

## 5. 实测记录

- 2026-12-06 文档自检：Python 检查五份文件齐全、内容存在、代码围栏配对、本地 Markdown 链接有效，以及 AGENTS.md 登记全部五份文档，全部通过。`git diff --check` 通过；新增文档另行检查尾随空白。
- 功能与性能测试：未执行，等待实现阶段。

后续每次追加日期、命令、通过／失败项目与结论。无关失败记到全局 changes/Todo.md。

## 6. 后续扩展测试计划（未执行）

| 特性 | 必测内容 |
|---|---|
| `??` | null／非 null、false／零／空字符串、左右求值次数、右侧副作用与异常短路、右结合与三元／逻辑优先级、静态类型兼容及诊断 |
| `?.` | null／非 null 接收者、接收者一次求值、属性和方法、参数短路、缺失成员及方法异常、`a?.b.c` 与 `a?.b?.c` 边界、和 `??` 的组合、IL 可空结果及 void 决策 |
| 循环弃元 | 先固定普通 `_` 的冲突规则；空／非空迭代、元素获取副作用和异常、break／continue、遍历器清理、嵌套作用域与闭包、弃元无命名槽及捕获 |

每个扩展独立按第 3 节四级顺序验证，再执行相关 xUnit 与必要的架构测试；记录实际命令、结果和模式差异。测试计划不表示特性已实现。
