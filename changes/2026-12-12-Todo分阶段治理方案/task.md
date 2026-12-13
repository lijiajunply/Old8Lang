# 执行清单

## 初版规划（历史记录）

- [x] 读取 Todo、开发/测试指南相关章节，核对关联测试重构方案。
- [x] 记录 158 条复选项与额外 U159 的来源映射，归入 18 个工作包。
- [x] 区分重复观察、已完成、未复现、待裁决与设计型能力缺口。
- [x] 写出技术方向、程序集边界、阶段依赖、首批范围和验收计划。
- [x] 完成文档链接、来源编号和改动范围的静态核对。

## 本次更新（仍仅规划）

- [x] 对比新旧 Todo，纳入新增 109 条，保留原编号并更新来源行号及快照。
- [x] 扩展为 20 个工作包，补依赖安全、LSP 退出及复合问题拆分。
- [x] 按已完成七项目迁移更新测试入口、资源目录、基线与场景门禁流程。
- [x] 将旧 runner 假阳性改为迁移闭环核验，纳入 IL 验证全局开关隔离审查。
- [x] 将新增崩溃、非法 IL、垃圾值、生成器状态损坏和 Thread.Then 竞态前移。
- [x] 完成来源、文档与改动范围静态核对；产品测试未执行。

## 待后续实施指令（本轮未执行）

- [x] E0：固定版本、依赖与七项目基线，为 267 条及 U159 确定初始状态；按批复检和拆分。证据见 test.md §1 与 inventory.md（158→267 条映射完整、ID 唯一、哈希吻合）。
- [x] E0：对账保留后端断言、排除维度、scenario catalog、ModeOverrides 与精确 known-defects。对账随各批进行：known-defects 精确基线与 `KnownDefectLink` 在批次 45 清理，覆盖/排除维度按批刷新（test.md §8.45/§8.79）。
- [x] E1：核验既有负例/阶段自测与迁移闭环；审查 IlVerificationEnabled 全局读写隔离。证据见 test.md §7 与 §8.5 前后（`VmLifecycleRetentionTests` 串行档、IL 验证隔离用例并行档通过）。
- [x] E1：复检 Assert、API 伪入口、内存测量和资源所有权；确认实际未处理部分再修。证据见 test.md §7/§8.5；未处理项留在 Todo。
- [x] E2：VM 栈/展开（§8.2）、循环 import 和继承崩溃（§8.6）、无效 IL（§8.7/§8.8）、垃圾值（§8.9）、多生成器损坏（§8.13）及 Thread.Then 竞态。
- [~] E3：注解/del/捕获、this 权限、每轮闭包、泛型 lambda、作用域和解构原子性。已完成 for-in 每轮捕获与外层遮蔽、match 绑定作用域（§8.16/§8.17）；2026-12-12 复检确认 `del` 形参、外层 `del` 闭包写回与 try/catch 内 return 已修复（§8.21）；VM 闭包 this/函数类型/同名嵌套（§8.22）与 IL 未知注解、引用集合 null、注解写回守卫、旧解构槽位（§8.23）已完成；第十六批补齐换行 `[` 断句、锁定变量未知成员（§8.39）。批次 20 完成短数组/元组解构原子性与 IL 可捕获性（§8.43）、IL 类方法体内嵌套具名函数捕获 `this`、解释器泛型返回参数化 lambda。剩余 VM const 守卫与 this 权限其他路径（方法局部捕获、自递归、泛型嵌套已登记 Todo）。
- [~] E4：数值/转换/比较、集合/切片、函数类型/重载/参数/泛型、错误原值与结构化诊断。G06 首批（幂/异或/`is`/`as`/`len`）已完成（§8.15）；G07/G14 集合转换（List/Array/Dictionary `ToTuple`、字典 `ToArray`、VM `Keys`/`Values`、IL 空 `Tuple()`）已完成（§8.30）；第九批完成 IL void 结果/多参 `Error`/字符串断言/`select` 接收绑定/反射基元接收者、VM `Reduce` 初值/`break`+`finally`/模块变量导入/相对导入/异步回调捕获、字典 `as` 不写穿（§8.31）；第十批完成 VM 范围模式非数值、`Aggregate`/`First`/`Last(谓词)`、Tuple 选择器与 `IndexOf`、`switch` 范围 case，以及 `TypeValue.IsAssignableFrom` 三模式契约、解释器全局函数宿主异常包装、IL 并发整数实参校验、IL 文件模块别名导入/`GetMemberInfo` 类实例/select 顶层 channel/LINQ `.Length`（§8.32）；第十二批完成 VM 分组 `Length`/`Count`、`js:` extern、模块变量别名导入，IL 负整数幂/`ReadLine`/`Input`/Vector 哈希/`TestRunner` 静态分派/重复 import/`int` 收窄，以及 `dict` 空字面量注解（§8.35）；第十三批完成 IL 非数值算术/混合比较语言层分派、`?.` 单跳空引用、无注解重赋值注解校验（`del` 放行），VM 嵌套元组深索引/`ToDict`/字符串重复（§8.36）；第十四批完成解释器逃逸具名函数闭包、静态类命名参数统一与 Mock/Task 错误语义（§8.37）。第十五批完成模块/静态类桥接宿主异常统一为语言错误（`ARGUMENT_ERROR`/`RUNTIME_ERROR`，IL catch 暴露 `e.ErrorCode`）、VM 用户函数优先于同名内置、IL 递归嵌套闭包捕获、全局函数非法实参契约（`ToObj`/`Len`/`GetType`）与 `LockedVariable` 成员转发、短数组/元组解构原子化（§8.38）。
- [x] 批次 16：换行 `[` 断句、悬空 `|>` 与顶层 `defer` 解析期拒绝、后缀自增表达式（返回旧值并写回、优先于 `*`）、`void ?? rhs` 统一透传、字典重复键后者覆盖、`JsonDeserialize("{}")` Count=0、per-function `const` 隔离、IL void 模块调用哨兵与模块错误调用点位置、锁定变量未知成员 `ATTRIBUTE_ERROR`（§8.39）。
- [~] E5：枚举/接口/MRO、释放协议/defer、异常区 await、stream/WhenAny/filter。第十一批完成 VM 接口默认方法回退与父 mixin 字段/方法合并（§8.33）；第十七批完成接口声明无实现的三模式契约（调用报 `METHOD_NOT_FOUND_ERROR`）与枚举语义收口（§8.40）；剩余释放协议/defer、异常区 await、stream/WhenAny/filter。
- [~] E6：lazy/条件/动态导入、Windows long ABI、反射元数据、常用 API 与独立设计的库能力。导入三形态（§8.46/§8.51）与反射元数据（§8.46/§8.59）已收口；T169 Windows long 参数/返回需在 Windows 实测，macOS 无法验收，保留待平台执行。
- [x] S0/G19：核验 NuGet/npm 依赖图、公告与暴露面，形成兼容升级方案及验证。T160 以 `System.Text.Json 11.0.1` 覆盖传递版本，29 个项目 `--vulnerable` 全空（test.md §8.10）；T162 完成 ESLint 10 + `@typescript-eslint` 8 迁移与 flat config，`npm audit` 0/0（§8.85）。
- [x] L0/G20：LSP exit/释放竞态已修复（`exit` 后等待进程退出再释放连接），新增重启与重复关闭用例；`npm test` 4/4 通过、退出码 0。
- [x] G17：四条历史未复现问题按预算调查；T229 归约交互、T239 补缺失探针分别追踪。T229 已于批次 37 修复；四条历史偶发项（await 条件空串、IL async 局部快照 NRE、同步 lambda await 静默跳过、同进程 IL 异步生成器提前结束）在批次 48–50 复检仍未复现，保留探针与 Todo 条目（test.md §8.82–§8.84）；T239 作为覆盖债务保留在 inventory。
- [x] 批次 17：异常绑定（throw null/裸 catch/集合索引/typeof/Message 与 ErrorCode）、错误值 ToStr 表面、枚举语义（as string/switch 标签/缺失成员/跨枚举/常量表达式）、IL for-in 解构、void lambda、spawn 对象方法、接口缺失实现与泛型实参不匹配（四代理并行，见 batch17.md 与 test.md §8.40）。
- [x] 批次 18：defer/using 生命周期（IL 循环 defer 注册与循环变量捕获、VM 每轮变量单元与 defer 异常语义、IL/VM using 调用用户 dispose 且不重复；统一为函数级 LIFO 与 stderr 打印不传播）、泛型约束（接口实现与基类继承的合法判定三模式一致）、泛型类静态成员 IL/VM 与 IL [DEBUG] stdout 清理（三代理并行，见 batch18.md；严格档仅剩 4 条已知缺陷）。
- [x] 批次 19：生成器提前退出清理（惰性推导式与 `async for` 迭代同步生成器都释放上游并执行 `finally`）、`await Task.WhenAny` 统一返回首个完成任务的结果值、嵌套异步异常 catch 值形态统一（`Message` 裸首行 + `ErrorCode` + 可作返回值）、同步生成器管线 filter 复测收口、VM 专用重载优先于泛型兜底（四代理并行，见 batch19.md）。
- [x] 批次 20：用户类扩展方法三模式（`InstanceMethodRegistry` 类名表 / VM 私有表）、分支体变量块作用域隔离（if/elif/else/while/for/for-in）、整数边界与显示统一（超 Int32 字面量按 Double、最短往返格式、VM 减法提升）、IL 类方法体内嵌套具名函数捕获 `this`、解构失败原子性与 IL 可捕获性、解释器泛型返回参数化 lambda、同步生成器 `async for` 的 `BreakFlag` 复位与生成器上下文消费（四代理并行，见 batch20.md）。
- [x] 批次 21：扩展方法「原生优先、扩展兜底」与按类型回收；带约束的泛型扩展在 VM 注册不再污染解释器/IL；解释器显式泛型按完整重载表解析；IL 重载按实参静态类型打分（double 不再落 int）；IL 泛型 void 无效 IL；顶层嵌套元组解构解析；IL 带注解目标解构校验（原子失败）；`ATTRIBUTE_ERROR` 语言类型名；模块桥接 `CAST_ERROR`；锁定变量未知成员类型名与位置；缺失方法统一 `METHOD_NOT_FOUND_ERROR`。共 11 项，见 batch21.md 与 test.md §8.44–§8.45。
- [x] 批次 22：解释器集合 `Length()`、IL 缺失属性 `ATTRIBUTE_ERROR`、VM 类实例缺失属性类型名；反射元数据四项（缺失类型 `GetType`、接口元数据、`GetAllTypes`、`baseClass`）；集合语义三项（混合拼接、深度相等、VM 双参数比较器）；字典点访问契约统一；私有成员 `ACCESS_VIOLATION_ERROR`；异步边界三项（finally 内 await、defer await、守卫 await）与 finally 完成状态回归；错误对象 `ToString()`；VM 文件模块别名、IL 条件导入与动态导入裁决；反向切片边界与零步长校验。共 22 项，见 batch22.md 与 test.md §8.46–§8.51。
- [x] 批次 23：切片赋值/删除三模式统一、元组索引赋值只读化、`IsInstanceOf`/`HasMember` 反射判定、JSON 顶层数组/标量与空通道接收、命名实参/默认值/params 统一（含 IL 默认值二次装箱）、`{}` 字符串下标统一 `TYPE_ERROR`、元组切片形态与相等性、字典单标识符迭代、VM `Sort(comparator)` 与 `-> tuple` 返回。共 12 项，见 batch23.md 与 test.md §8.53–§8.57。
- [x] 批次 24：IL 全局函数宿主异常包装、`GetFunctionInfo`/`GetTypeInfo` 反射元数据补齐、`() -> void` 空 Lambda 与字面量接收者裁决、IL void 返回清栈、元组越界与 `CreateInstance` 参数错误、类型化 catch 三模式（含继承链与重抛）、显式泛型容器实参（并修复 `i < list.Count()` 比较误判）、IL `spawn(obj.method, args...)`。共 11 项，见 batch24.md 与 test.md §8.59。
- [x] 批次 25–38：各批修复清单与证据见同目录 `batch25.md`–`batch38.md` 及 test.md §8.60–§8.73。
- [x] 批次 39：IL 字符串迭代 Char、IL 动态变量重赋 null、VM `tuple<...>` 返回注解、VM 守卫异常后操作数栈截断。见 batch39.md、test.md §8.74。
- [x] 批次 40：VM 同名同元数重载分派与 IL 嵌套类、`GetType()` 语言类型值契约、mixin 静态成员/MRO/覆盖、IL 模块别名成员快照与导入提升契约。见 batch40.md、test.md §8.75；与批次 39 共用全量门禁 runId `20261213T031539Z-76157f8b`（七项目 5244 例 / 5242 通过 / 2 跳过 / 0 失败）。
- [x] 批次 41：接口泛型实参与模块导出接口的运行时检查（IL 特化类型登记、VM 类型名扫描模块）、原生 extern 首次调用解析与错误码统一（`METHOD_NOT_FOUND_ERROR`/`IO_ERROR`）、扩展库宿主专用入口与 ML 标签/模型句柄、IL 模块函数读写本模块顶层变量、测试可靠性（Debug 递归 `RunWithLargeStack`、性能冒烟 2 s 上限、严格档计数调查）、实例方法裸名静态字段三模式统一。见 batch41.md 与 test.md §8.76。
- [x] 批次 42：VM 泛型特化类父链（非泛型/泛型父类方法字段继承）、宿主只显式实现泛型字典接口对象（DapperRow/只读字典）转换为语言字典。见 batch42.md 与 test.md §8.76。
- [x] 批次 43：解释器 `super` 缺失目标报 `METHOD_NOT_FOUND_ERROR`、VM 方法体裸名读写父类实例字段、IL 泛型特化类虚表分派、按名 `GetType` 类型值三模式对齐与桥接二次求值、测试临时目录按进程隔离。见 batch43.md 与 test.md §8.77。
- [x] 批次 44：接口泛型实参 `is`/`as` 判定、mixin 静态字段裸名三模式、IL/VM 模块顶层变量存储隔离与 VM 写回持久、解释器泛型父类字段注解替换、IL 特化类字段初值、VM 继承 init、泛型父类 `extends` 解析期契约。见 batch44.md 与四个子报告、test.md §8.78。
- [x] 批次 45：继承静态字段裸名三模式（声明类单一存储、跨类遮蔽、父类链查找）、非泛型子类继承裸泛型父类按 `object` 特化、IL Task 静态类（Delay/Await、Factory.StartNew、Sleep/TaskScheduler/CurrentThread）与 `VoidLangValue` 桥接保留、IL `super` 缺失目标改为运行期 `METHOD_NOT_FOUND_ERROR`；清理一致性目录 10 条 known-defect 基线与 3 条 `KnownDefectLink`。见 batch45.md 与四个子报告、test.md §8.79。
- [x] 批次 46：`super` 错误分类（实参不匹配 `ARGUMENT_ERROR`、无父类 `INVALID_OPERATION_ERROR`、`super.父类名` 映射 `init`）、VM 继承静态方法与泛型静态外壳字段、Task 值语义（`WhenAny().Result` 空串、`Task.Factory` 值对象、`StartNew` 调度器校验）、IL 约束错误文本语言化、资源索引刷新。见 batch46.md 与三个子代理改动、test.md §8.80。
- [x] 批次 47–51：各批修复清单与证据见同目录 `batch47.md`–`batch51.md` 及 test.md §8.81–§8.85（批次 51 收口 IL 导入模块变量的声明顺序与多模块同名）。
- [x] 批次 52：IL 导入形态的裸名边界（别名导入、选择性导入列表外/改名原名不再泄漏）、入口函数写在别名导入之前、选择性导入槽位传播过滤、别名成员调用作字符串实参。见 batch52.md、test.md §8.86；类方法体别名调用与两个入口作用域选择性绑定缺口按硬规则 6 记入 Todo。
- [x] E7：全量和平台验收、移除已修精确基线、恢复覆盖并逐变体更新 Todo。默认档 `20261213T092043Z-42631539` 5480/5478 通过 0 失败、契约常规档 `20261213T092125Z-0bdee0f9` 通过（1003 tests / 2720/3012 / executed 2976）、性能档 `20261213T091054Z-9af434ad` 214/214、环境档 `20261213T091312Z-11c08152` 10/10、布局与资源索引通过；`known-defects.json` 的 `entries`/`conformanceEntries` 均为 0（仅 3 条声明跳过），分类报告见 test.md §8.87。

每阶段完成时还需逐子项核对 [spec.md §4](spec.md#4-完成与保留规则)，不能仅勾选阶段标题。
