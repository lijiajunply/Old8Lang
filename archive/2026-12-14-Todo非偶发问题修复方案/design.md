# 技术设计与取舍

以下是待验证的修复路径。实施时先在目标提交保留失败输出，再按实际失败阶段选择改动。语义依据为 [模式支持矩阵及已知限制](../../Docs/MODE_SUPPORT.md)，依赖方向遵循 [开发流程 §4.1](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)。

## R1、R2 与 B1　先核对基线

- [索引生成器](../../tests/Tools/refresh_resource_index.py) 当前只缓存 oldPath。将 previous 改为按 targetPath 存旧条目，同步调整 oldPath 的读取，保留已有 reviewState，首次登记用 New。文件内容变化仍更新哈希。用临时目录覆盖旧 New、旧 Migrated、新增、修改、删除和二次刷新。历史状态只在有审查依据时单独更正。
- 原 R2 两项已登记。当前缺少受 Git 跟踪的 `Integration/Projects/PackageIntegrationTest/.old8ide/session.json`。先检查测试是否读取该文件、是否包含机器路径或运行状态。固定夹具经核对后登记；若是 IDE 自动生成物，先隔离写入位置，再单独评审清理范围。禁止整体忽略 .old8ide 或顺带改写其他条目。
- [MainWindow](../../apps/Old8Lang.Ide/Views/MainWindow.axaml.cs) 现继承 Window。若全量构建仍有 CS0246，核对 XAML 根元素、后台基类和项目引用，保持当前主题选择。避免仅为历史错误重新引入 FluentAvalonia。

## I1、I2　统一入口绑定，隔离模块存储

在 [GlobalVariableAnalysis](../../Old8Lang.Compiler/GlobalVariableAnalysis.cs) 及导入生成、函数读名路径追踪三个名字来源，即模块导出名、入口本地名、函数内遮蔽名。先用同一模块分别测原名和改名，区分编译期查找失败与运行期槽位未初始化。

1. 分析阶段按入口本地名为函数可见的选择性变量预留入口存储。提前建立名字解析关系，仍在执行 import 时复制导出值。
2. 顶层赋值和入口函数读取共用该存储。模块函数继续访问模块自己的变量。避免将 b 直接映射到模块 base 的可写槽。
3. 交叉覆盖原名与改名、函数声明在前与在后、赋值前与赋值后。再测参数遮蔽、同名后导入覆盖、缺失导出仍在 IL 编译期报 IMPORT_ERROR。声明顺序用例均在导入完成后调用。

## I3　类方法内的模块别名调用

分两步检查。先让类方法编译上下文按词法作用域找到别名及其导出快照，再检查实际发出的调用目标。仅复制别名表曾触发跨动态模块引用错误。优先复用 Compiler 内已有的同签名委托桥接，使类方法通过本次执行上下文取得委托并调用 Invoke，避免直接引用另一模块的全局方法。统一迁移类的动态模块会扩大类型生成影响面，暂不采用。

用两个导出同名函数且结果不同的模块验证目标选择，检查连续两次编译执行互不污染。覆盖不匹配签名及局部同名遮蔽，确保不会退回错误的全局函数。

## V1　跨模块定位父类

从 [CallSuperMethod](../../Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs) 追踪方法声明类、父类标识及声明所在 BytecodeFile。对比导入时的类表和执行时查询范围。优先复用已有模块解析路径，沿声明类的父链查找，并用目标方法所属文件解析常量和函数。避免把所有模块的类按裸名合并进全局表。

测试父类方法读取模块特有常量、两个模块存在同名基类、三级继承逐层调用。保留既有负例，缺方法报 METHOD_NOT_FOUND_ERROR，参数错误报 ARGUMENT_ERROR，无父类报 INVALID_OPERATION_ERROR。

## P1　区分语料错误与解析边界错误

用 [ParserCoreBenchmark](../../Old8Lang.Benchmarks/Benchmarks/Parser/ParserCoreBenchmark.cs) 的真实文件加载路径确认输入长度和首尾声明。截取连续两个带文档注释的函数，记录前一函数右花括号至下一 func 的 token 类型与位置。[ParseProgram](../../Old8Lang.Syntax/LangParser/LangParser.cs) 已处理顶层 DocComment，重点检查前一语句是否越界消费，以及分号和注释交错时的游标位置。

合法最小样本失败时在 Syntax 修正消费边界，并断言注释只归属下一声明。若仅生成语料不合法，修正生成源及对应样本，保留规模与注释密度。完整解析到文件末尾并核对声明数量后再采集性能数据。禁止删掉全部注释、截断输入或吞异常来恢复基准。
