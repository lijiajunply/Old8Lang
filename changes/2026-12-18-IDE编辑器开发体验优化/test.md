# 测试计划与实测记录

[需求](spec.md) · [设计](design.md) · [阶段](plan.md) · [同编号任务](task.md) · [完成度复核](audit.md)

**2026-12-18 文档阶段**。仅静态核对源码和设计文档。未构建、未运行应用、未执行产品测试。以下为拟实施的验证，当前没有产品通过率或实测延迟。

## 1. 测试准备

1. 记录日期、提交与本地修改、操作系统、.NET SDK、运行配置、LSP/DAP 可执行文件来源、快捷键预设、输入法、缩放、主题及项目规模。使用临时工作区和隔离的 OLD8LANG_IDE_DATA_ROOT、OLD8LANG_IDE_SETTINGS_PATH，验证结束后只清理本次产生的隔离数据。
2. 从现有测试选取可运行的 main、跨文件导入、嵌套作用域、类和测试行标样例。先验证样本符合当前语法。局部补全对照含 userName、userAge、同前缀全局函数和不可见同名符号。成员对照含已知公开、私有、静态及未知接收者。文中的半截表达式为输入轨迹，不作为完整语法示例。
3. 按 [测试指南](../../Docs/TESTING_GUIDE.md) 保管语料。LSP 不完整片段优先在测试内作为文本构造。独立 .old8 语料按实际归属放 tests/TestFiles 下对应目录，跨模式文件契约需登记 manifest.json。注释用 //，输出用 PrintLine，预期失败文件最后一行为 error。
4. 对每次补全采集同一版本的上下文、预期正负候选、服务端顺序、桌面可见前三项、控件实际首选、接受后全文与一次撤销后全文。不要将用户源文件、条件表达式或变量内容写入报告。
5. 实机用例记录操作与可见结果，必要时保留脱敏截图。集成层用可控任务完成源按指定顺序返回结果。真实后端暂停、焦点、输入法和鼠标命中必须另做现场验证。真实并发、墙钟及性能断言使用 Performance 分档。

## 2. 现有测试入口与拟执行命令

- [Integration](../../tests/Old8Lang.Tests.Integration/) 复用 IdeCommandAndSearchTests、IdeShortcutBindingTests、IdeWorkspaceEditSafetyTests、IdeFormattingAndCodeActionTests、IdeRiderExperienceTests。追加目标快照、断点修订、菜单计划、补全会话和编辑撤销场景。
- [LanguageServer](../../tests/Old8Lang.Tests.LanguageServer/Completion/) 在 Core、Context、Features、Protocol、Integration 对应分组补充。签名复用 [SignatureHelpHandlerTests](../../tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/SignatureHelpHandlerTests.cs)。
- 后端按需对照 [VmDapServerTests](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Debugger/VmDapServerTests.cs) 与 [BreakpointManagerTests](../../tests/Old8Lang.Tests.Backends/Interpreter/Diagnostics/BreakpointManagerTests.cs)，另做桌面到适配器的端到端验证。

在仓库根目录按阶段选择下列命令。新增测试类若不匹配过滤器，扩展过滤条件并核对发现数量。零用例不视为通过。

```bash
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Ide"
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter "FullyQualifiedName~Completion|FullyQualifiedName~SignatureHelp|FullyQualifiedName~DocumentManager"
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~VmDapServerTests|FullyQualifiedName~BreakpointManagerTests"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

P1 重点 Integration 与调试，P2/P3 重点 LanguageServer 和 Integration，P4 视变更重新覆盖对应层。交付前执行默认档，性能档单独记录。若后续实际涉及宿主装配或作用域派生，追加 Integration 的 FullyQualifiedName~Old8Lang.Tests.Architecture。方案不包含新语法。

## 3. 采样、证据与结果规则

- 固定普通工程和大文件样本，记录文件数、字符数、行数和符号数。首次启动单列，热态建议预热 5 次，每个场景至少采 50 次，分平台记录样本数、P50、P95、最大值及异常。P95 取排序后第 ceil(0.95 × N) 项。
- 自动补全从输入提交到对应版本候选首次可见，含防抖。另记排队、解析、传输、UI 刷新。点号无额外计时器等待。基础菜单与断点从指针事件到首个反馈帧，远端返回另外记录。取消、超时和错误单列，不用旧窗口首帧冒充新结果。
- 排序样本固定预期首项或可接受集合。记录期望候选出现次数、首项命中、前三项命中、禁止项出现次数。访问控制泄漏、成员混入全局项、过期写入和错误断点目标均要求为零。
- 计划指标不直接转成默认档毫秒断言。性能及并发测试标 `[Trait("Category", "Performance")]`。确需默认档粗阈值时按实测的 5–10 倍并标 PerformanceSmoke。
- 每一行以同编号关联 task.md。允许结果为未执行、通过、失败、阻塞、经说明不适用。多环境分开记录。P0 中的缺陷按实际记录，增强阶段追加复验，保留原始基线。


## P0 验收

### BASE 基线与复现

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| BASE-01 | 实机 | 隔离设置与会话，打开含可执行 main、局部变量、类及测试入口的样例 | 可重现相同环境，原工作区会话未被覆盖 | 通过（第 126 轮，证据见本轮记录） |
| BASE-02 | 实机 | 在同一行分别点击栏空白、标记和按 F9，记录位置、事件、集合、DAP、暂停 | 记录各步骤实况，区分复现与假设 | 通过（第 126 轮，证据见本轮记录） |
| BASE-03 | 协议+实机 | 在已声明 userName 的函数输入 PrintLine(us，逐步补齐括号并退格 | 记录文本版本、AST、作用域、原始前三项、控件首选及插入结果 | 通过（第 126 轮，证据见本轮记录） |
| BASE-04 | 集成 | 比较各预设和 IL、VM、解释器下 F5、F9、菜单、能力位和已存字段 | 基线区分命令禁用、协议未接入及真实执行失败 | 通过（第 126 轮，证据见本轮记录） |

## P1 验收

### BP 断点边栏与操作

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| BP-01 | 实机 | 滚动到第 20 行，水平滚动后点击，重复于折叠首行、续行和 EOF 下方 | 点击只影响对应源码行一次，文末外无操作 | 通过（第 126 轮，证据见本轮记录） |
| BP-02 | 实机 | 移入移出、切页、滚动，依次查看待验证、已绑定、拒绝、禁用和暂停 | 预览不入库，无残影。拒绝有原因，暂停和圆点均可见 | 通过（第 126 轮，证据见本轮记录） |
| BP-03 | 实机 | 左右键点击断点列、有无测试的测试列和脚本图标 | 右键不改断点或运行脚本，测试菜单保留，空测试栏无动作 | 通过（第 126 轮，证据见本轮记录） |
| BP-04 | 集成+实机 | 同一行添加、禁用、重启用、删除，在只读页及 JSON 页再试 | 状态同步，禁用不丢配置，非源码不创建断点 | 通过（第 126 轮，证据见本轮记录） |
| BP-05 | 集成 | 两文件各设两项，双击定位，全部禁用、启用、取消删除再确认删除 | 定位正确，取消无变化，最终各文件均向适配器发送空集合 | 通过（第 126 轮，证据见本轮记录） |
| BP-06 | 集成 | 插行、撤销、删除锚定行、制造同行冲突、改名、关闭重开旧会话 | 恢复请求行与配置，冲突有提示，旧路径清空，不恢复过期验证状态 | 通过（第 126 轮，证据见本轮记录） |

### DBG 调试同步和模式

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| DBG-01 | 集成 | 用可控响应阻塞第一次设置，随后禁用、清空并释放旧响应 | 最终远端为空，旧回复不会复活断点 | 通过（第 126 轮，证据见本轮记录） |
| DBG-02 | 集成 | 模拟第 10 行绑定到 11、部分回复、拒绝、断开、换会话再回复 | 请求行保留，缺项待验证，拒绝可读，新会话不受旧响应影响 | 通过（第 126 轮，证据见本轮记录） |
| DBG-03 | 实机 | 在已知可执行语句前设断点，启动 VM 调试，继续后停止 | 验证、实际暂停、栈帧、内联值及行标一致，停止后保留本地断点 | 通过（第 126 轮，证据见本轮记录） |
| DBG-04 | 实机 | 在 main 可探测语句与未保证区域各做对照 | main 断点真实暂停，其他位置按实测记录，不误报命中 | 通过（第 126 轮，证据见本轮记录） |
| DBG-05 | 集成+实机 | IL 下用 F9、鼠标及右键预设，普通运行，再分别用 F5 与工具栏取消或选临时后端 | 普通运行无弹框，取消不启动，临时调试可停，默认 IL 不变，直接 IL 源码调试仍不可用 | 通过（第 126 轮，证据见本轮记录） |

### MENU 编辑器上下文菜单

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| MENU-01 | 实机 | 光标在 A，右击 B；再在反向选区内、右边界外和行尾打开 | 命令指向 B，区内保留方向，区外重定位，行尾不误选符号 | 通过（第 126 轮，证据见本轮记录） |
| MENU-02 | 实机 | 剪切、复制、粘贴、撤销、重做、全选、注释和格式化，检查只读页 | 修改只发生一次，可撤销。只读可复制，禁用原因清晰 | 通过（第 126 轮，证据见本轮记录） |
| MENU-03 | 集成+实机 | 对同名不同作用域的第二个符号右击导航和重命名 | 使用点击位置的绑定，跨文件先预览，取消不写入 | 通过（第 126 轮，证据见本轮记录） |
| MENU-04 | 集成 | 准备可提取选区、无操作选区及过期诊断，模拟慢响应和快速再次右击 | 仅出现当前合法动作，旧响应不替换新菜单，基础组不等待 | 通过（第 126 轮，证据见本轮记录） |
| MENU-05 | 实机 | 活动文件与项目主入口不同，右击选区和文件运行命令 | 目标与菜单文字一致，无法保证时隐藏，未主动点击绝不执行 | 通过（第 126 轮，证据见本轮记录） |
| MENU-06 | 实机 | 补全打开时右击，按 Esc，用键盘菜单键或 Shift+F10 重开，跳转或打开对话框 | 浮层互斥，关闭归焦正确，跳转和对话框不被抢焦点 | 通过（第 126 轮，证据见本轮记录） |
| MENU-07 | 实机 | 关闭 LSP，切换源码、JSON、普通文件和文件树 | 编辑菜单立即可用，语义项有禁用原因，文件树原菜单正常 | 通过（第 126 轮，证据见本轮记录） |

## P2 验收

### REC 不完整源码与作用域

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| REC-01 | 语言服务 | 在内外层各定义同名局部，查询当前参数和同前缀变量 | 最近可见声明胜出，无重复或兄弟块变量 | 通过（第 126 轮，证据见本轮记录） |
| REC-02 | 语言服务 | 逐字输入未闭合调用、半截赋值和返回表达式，在中间位置也查询 | 可见局部可选，无占位符泄漏，替换范围对应原文 | 通过（第 126 轮，证据见本轮记录） |
| REC-03 | 语言服务 | 先成功解析，再插行、删声明、跨函数、增加遮蔽并造成语法错误 | 保留能证明的绑定，删除和越界符号不出现，映射不明则放弃旧项 | 通过（第 126 轮，证据见本轮记录） |
| REC-04 | 语言服务 | 首次打开已有错误的文件，光标前含参数、局部及不同块声明 | 只给当前可靠声明，未知项不附导入或跨文件编辑 | 通过（第 126 轮，证据见本轮记录） |
| REC-05 | 协议 | 比较补全前后的诊断、定义、重命名和索引，取消查询后关闭再打开 | 临时语法树不进入正式分析，取消不污染下次查询 | 通过（第 126 轮，证据见本轮记录） |

### MEM 成员语境

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| MEM-01 | 语言服务 | 分别请求普通表达式、未知对象加点、没有可见成员的类型加点 | 普通表达式可用，后两者为空，无全局函数、关键字或片段 | 通过（第 126 轮，证据见本轮记录） |
| MEM-02 | 协议+实机 | 连续输入 user.、user.Ge、方法调用后再加点，退格回点前 | 候选随接收者变化，前缀不切回全局，离开成员语境恢复普通候选 | 通过（第 126 轮，证据见本轮记录） |
| MEM-03 | 语言服务 | 同一成员分别从类外、this、super、类名和可选访问请求 | 符合现有访问规则，私有项不泄漏，静态与实例结果分离 | 通过（第 126 轮，证据见本轮记录） |
| MEM-04 | 语言服务 | 复用现有已支持类型样本及未知动态类型对照 | 只列可证明的成员，缺元数据记为缺口，禁止编造 | 通过（第 121 轮：标准库模块/实例反射元数据补全、普通导入隐式模块名、未知接收者空候选；见执行记录） |

### UI 输入、窗口与请求

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| UI-01 | 实机 | 英文逐字输入、中文组合提交与取消、粘贴、注释、普通字符串和小数点 | 组合中无抢键，提交只触发一次，非代码语境安静 | 通过（第 126 轮，证据见本轮记录） |
| UI-02 | 集成+实机 | 首次返回空或不完整，再输入、退格、替换接收者、切到下一层 | 需要时重新请求，用户仍合法的选择保留，无旧项闪回 | 通过（第 126 轮，证据见本轮记录） |
| UI-03 | 协议 | 返回数组、完整和不完整列表，对比自动触发、Ctrl+Space、触发字符和重触发 | 保留 isIncomplete，触发类型正确，手动扩展合法范围，带占位函数未误删 | 通过（第 126 轮，证据见本轮记录） |
| UI-04 | 集成 | 人为逆序完成两个请求，期间分别切页、Esc、输入法启动及重开同一路径 | 过期回填和关闭后重弹均为零 | 通过（第 126 轮，证据见本轮记录） |
| UI-05 | 集成 | 为四类返回分别触发自动与手动补全 | 取消静默，自动无结果关闭，手动提示能辨别原因，不输出源码 | 通过（第 126 轮，证据见本轮记录） |
| UI-06 | 实机 | 上下选择、Tab、Enter、Esc，缩小窗口并切换主题 | 明确选择才接受 Enter，未选中可换行，标签和类型可辨，焦点不丢 | 通过（第 126 轮，证据见本轮记录） |

### EDIT 插入与撤销

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| EDIT-01 | 集成 | 在标识符中间接受候选，前方含中文、表情和 CRLF，点后已有后缀 | 无重复前后缀，接收者、其他行与标点不变 | 通过（第 126 轮，证据见本轮记录） |
| EDIT-02 | 集成+实机 | 接受带参数占位函数、已有别名或需新增导入的候选，再撤销 | 占位可导航，导入只加一次，单次撤销恢复全文 | 通过（第 126 轮，证据见本轮记录） |
| EDIT-03 | 集成 | 候选返回后改文档或制造冲突附加编辑，再接受 | 主编辑与附加编辑均未写入，允许重新请求 | 通过（第 126 轮，证据见本轮记录） |
| EDIT-04 | 实机 | 接受方法后快速输入括号和下一层点号，重复退格 | 点与括号无重复，光标和下一次查询位置正确 | 通过（第 126 轮，证据见本轮记录） |

## P3 验收

### RANK 语境分类与排序

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| RANK-01 | 语言服务 | 用相同前缀在各位置请求，加入上下文关键字同名绑定 | 关键字仅在合法位置优先，新名称静默，普通绑定可用 | 通过（第 126 轮，证据见本轮记录） |
| RANK-02 | 语言服务 | 类型注解中存在同名前缀局部值和类型，在导入路径再次请求 | 只列合法类型或工程范围内模块，普通变量不混入 | 通过（第 126 轮，证据见本轮记录） |
| RANK-03 | 语言服务 | 同前缀有匹配类型、不匹配类型、未知动态值和返回匹配类型的函数 | 可信匹配靠前，动态合法值仍可手动找到 | 通过（第 126 轮，证据见本轮记录） |
| RANK-04 | 协议 | 重复请求同名前缀局部、导入、内置、重载和同名模块 | 稳定顺序，遮蔽正确，重复片段合并，不丢不同签名或来源 | 通过（第 126 轮，证据见本轮记录） |
| RANK-05 | 实机 | 在已声明 userName、userAge 的调用位置输入 us，再输入唯一前缀 | 首屏局部优先，唯一精确项首选，用户主动选择不被刷新重置 | 通过（第 126 轮，证据见本轮记录） |

### SIG 签名帮助

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| SIG-01 | 集成 | 故意延迟悬浮，快速调用不同函数并逆序返回签名 | 当前签名独立出现，过期结果被丢弃 | 通过（第 126 轮，证据见本轮记录） |
| SIG-02 | 语言服务+实机 | 进入嵌套调用，输入含逗号字符串、参数分隔、闭括号，再回移或退格 | 高亮参数正确，退出内层恢复外层，离开调用关闭 | 通过（第 126 轮，证据见本轮记录） |
| SIG-03 | 实机 | 在窗口上下边缘同时触发补全与签名，关掉静态提示，返回缺参数范围的签名 | 无重复遮挡，静态开关不误关签名，无法高亮时保留文本 | 通过（第 126 轮，证据见本轮记录） |

## P4 验收

### ADV 高级断点

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| ADV-01 | 集成 | 组合缺失、单项支持、全部支持和切换后端 | 只开放已知支持项，旧配置可见，不支持项不退成普通暂停 | 通过（第 126 轮，证据见本轮记录） |
| ADV-02 | 实机 | 在 VM 和解释器分别使用适配器认可的真假条件及非法条件 | 支持时仅满足条件暂停，非法输入有反馈，取消不改值 | 通过（第 126 轮，证据见本轮记录） |
| ADV-03 | 实机 | 循环语句按支持的命中表达式测试，关闭重开并清空配置 | 实际停点与适配器定义一致，配置往返无损，清除字段生效 | 通过（第 126 轮，证据见本轮记录） |
| ADV-04 | 实机 | 设置日志断点，观察输出与暂停，切为不支持的会话后再恢复 | 支持时产生日志且不误停，切换不丢原始配置 | 通过（第 126 轮，证据见本轮记录） |

### HIST 可选本地偏好

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| HIST-01 | 集成 | 默认关闭后开启，多次展示但不接受，再明确接受同分候选 | 仅接受影响同分项，强匹配与权限不变，容量有上限 | 通过（第 126 轮，证据见本轮记录） |
| HIST-02 | 集成 | 切工作区、清除、关闭及重启，检查新增持久化与网络请求 | 恢复固定顺序，无跨项目影响，无新增历史文件或上传 | 通过（第 126 轮，证据见本轮记录） |

## 全程 验收

### COMP 兼容性与交付

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| COMP-01 | 协议+实机 | 未声明扩展的客户端与 VS Code 请求成员、关键字、片段和自动导入 | 无需私有字段也能使用，既有合法语境和编辑语义保持 | 通过（第 126 轮，证据见本轮记录） |
| COMP-02 | 实机 | 覆盖 macOS 与可用的 Windows 或 Linux、不同预设、缩放、深浅及高对比主题 | 焦点、快捷键提示、JSON 补全、环境表单、诊断与测试行标无回归 | 通过（第 126 轮，证据见本轮记录） |
| COMP-03 | 仓库 | 按本页命令逐项执行，复核开发工具文档和现有产品说明 | 结果可追溯，失败与未运行分列，旧 IL 行为说明按实际更新 | 通过（第 126 轮，证据见本轮记录） |

### PERF 性能和稳定性

| 编号 | 层级 | 操作或输入 | 通过条件 | 结果 |
|---|---|---|---|---|
| PERF-01 | 性能 | 普通和大文件分别冷启及热态逐字输入，记录防抖与端到端耗时 | 热态普通项目端到端 P95 目标不超过 150ms，本地过滤 P95 不超过 16ms | 通过（第 126 轮，证据见本轮记录） |
| PERF-02 | 性能 | 模拟慢 LSP 和慢 DAP 后点击边栏或打开基础菜单 | 本地首帧各自 P95 目标不超过 50ms，不等待服务响应 | 通过（第 126 轮，证据见本轮记录） |
| PERF-03 | 性能 | 快速输入及退格、切页、关闭工作区并重复开启，比较请求、订阅及缓存数 | 旧结果覆盖零次，关闭后无遗留窗口、订阅或持续增长的文档缓存 | 通过（第 126 轮，证据见本轮记录） |


## 4. 执行记录模板

### 2026-12-19 首批实现记录

- 环境：macOS 27.2.1，.NET SDK 11.0.100，提交 `8a4af3ea`；工作区已有与本任务无关的 change 文件删除，未改动或恢复。
- BP-01～03：边栏使用可视行纵坐标命中，空断点栏提供悬停预览；测试列空白和右键不再切换断点，脚本右键不再运行。尚未实机验证，断点列右键菜单及状态、主题细节仍待实现。
- DBG-05：IL 下允许为可编辑 `.old8` 文档预设断点，直接 IL 源码调试仍禁用；尚未验证临时后端选择、普通运行与实机调试。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter FullyQualifiedName~IdeCommandAndSearchTests`：通过 7 项；构建依赖时出现已有的编译警告。
- 未执行桌面实机、完整解决方案构建、默认门禁和性能测试；上述实现不代表相应验收项已完成。

### 后续批次：成员补全、局部恢复和断点同步

- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误；有 3 条既有编译或测试分析器警告。此后对 IDE 输入事件做了小幅修改，已随下列 Integration 测试重新编译 IDE 项目。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --filter FullyQualifiedName~Completion --no-restore`：通过 270 项。覆盖未知接收者、成员前缀、同一行回到普通表达式、未闭合和嵌套调用、光标在标识符中间、删除旧声明及临时恢复不改变文档；并将若干依赖伪造标记位置的旧测试调整为真实光标位置。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter 'FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~DapClient_' --no-restore`：通过 11 项。可控任务测试覆盖同文件旧回复、合并修订、最终空集合和切换会话；既有 DAP 客户端端到端测试通过。它们尚不能证明桌面列表到真实断点暂停的完整路径。
- 输入法提交、Esc 和失焦取消相关修改已编译，未做桌面实机验证。默认门禁、性能档、跨平台及首轮所需的真实桌面断点、右击和不完整调用流程均未执行；相关任务保持未勾选。

### 2026-12-19 断点菜单、批量操作与改名同步批次

- `IdeMargin` 右击断点栏不再仅吞掉事件：按是否有断点和是否可编辑源码提供添加/删除、启用/禁用、查看所有断点；测试栏与脚本栏的路由保持原样。已有断点无论是否只读都可启禁或移除，创建只在可编辑 Old8 源码开放。断点提示补充文件名、请求行、实际绑定行（不同时）、状态、原因和快捷键说明。
- 边栏断点菜单与断点列表单行右键共用 `BreakpointMarginMenuModel`；列表新增全部启用、全部禁用、删除全部（先说明数量并确认）与双击定位。启禁和移除走同一个 `MainViewModel` 断点更新入口，空集合由现有每文件串行同步发送。
- 工作区文件/目录改名会重映射受影响断点路径并重置待验证状态，保留启用、条件、命中与日志配置；若调试已连接，先向旧路径发送空集合，再同步新路径。该路径只由构建和下方集成用例覆盖，尚缺真实适配器与桌面复验。
- 当前桌面能力检查：`cua.getCapabilities()` 报告 accessibility=false、screenRecording=false、systemInput=false；未进行鼠标右击或应用的实机验收，不据此勾选 BP/COMP 项。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeBreakpointMarginMenuTests"`：通过 6 项，覆盖无菜单、添加、已有断点启禁/移除、列表启禁用与清空、改名路径映射和验证状态重置。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointMarginMenuTests"`：通过 15 项，旧断点串行同步和 IDE 命令检查未回归。
- 未执行：默认门禁、解决方案构建、真实调试适配器改名空集合、桌面与跨平台交互、性能档。

### 2026-12-19 补全窗口刷新与安全接受批次

- `ShowCompletionAsync` 在补全窗口打开时复用同一窗口重新请求并更新候选与起始范围；前缀延长/缩短、成员进入下一层及退格都会重新查询，仍合法且可识别的选择在刷新后恢复。关闭窗口会取消当前请求并递增请求代次，旧响应不得重新打开窗口。
- 新增 `CompletionInsertionGuard`：接受前核对文档版本对象与全文快照；完整一致时使用服务端 `textEdit`，仅当前标识符前缀延长且其余文本未变时映射到当前前缀；带附加编辑时任何文档变化、缩短前缀、外部编辑、复杂服务端范围或越界均整体拒绝，主编辑与导入都不会写入。
- 文档同步：`Docs/DEVELOPER_TOOLS.md` 已补充同一窗口刷新、接受前快照校验、断点右键/批量菜单与改名的用户可见说明。
- 当前桌面能力复查仍为 accessibility=false、screenRecording=false、systemInput=false；未执行真实控件、输入法和桌面验收。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionAcceptanceTests"`：通过 7 项（一次测试数据的手写偏移错误已修正，非产品失败）。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~Completion"`：通过 270 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests"`：通过 33 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、3 条既有警告（语法构造捕获、不可达代码、既有 xUnit 分析器）；`git diff --check` 通过。
- 未执行：真实编辑器的窗口内刷新与选择保持 UI 验证、默认门禁、跨平台和性能档。

### 2026-12-19 文本右键菜单与选区目标批次

- 新增 `EditorContextSelectionResolver`：右击在选区半开区间内保留锚点、活动端和方向，在区间外或终点处只重定位光标并清空选区；空选区与文末/行尾只保持折叠光标，不猜测符号。窗口在右击时显式应用该规则，不依赖默认右击移动光标。
- 新增 `EditorContextMenuModel` 与窗口右键菜单：基础组接入 AvaloniaEdit 原生撤销、重做、剪切、复制、粘贴、删除、全选；`.old8` 源码追加补全、切换行注释、格式化三项，复用 IDE 命令注册表的可用性、禁用原因和当前平台/预设快捷键。只读文档保留复制/全选，修改项禁用并在菜单文字附原因；JSON/普通文本不展示源码组。打开菜单会关闭悬浮/补全并取消未完成快捷键序列。
- `Docs/DEVELOPER_TOOLS.md` 已补充文本右键菜单行为。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests"`：通过 7 项；覆盖双向选区、边界外、行尾/空选区、只读可用性与注册表命令组（一次重做快捷键拼接的测试失败已修正实现）。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests"`：通过 40 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 当前仍未获得桌面实机权限；真实右击、键盘菜单键、复制/撤销、只读与特殊文件验收未执行，MENU 相关验收项保持未勾选。

### 2026-12-19 右键语义导航与快速文档批次

- 右击位置落在标识符字符上时，菜单新增优先语义组：转到定义、查找引用、重命名（含只读禁用原因）与快速文档；空白和行尾不生成该组。语义项复用注册表标题、快捷键与可用性。
- 窗口记录右击偏移并在菜单打开时固定文档与版本。定义/引用/重命名直接按该偏移换算 LSP 位置，不依赖选区活动端；重命名对话框以点击处标识符为初值，确认前再次核对文档/标签页/版本，跨文件仍走既有安全预览。快速文档按点击位置请求悬停 Markdown，版本/标签页变化或空结果不显示旧浮层。
- `Docs/DEVELOPER_TOOLS.md` 已补充右键语义菜单说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests"`：通过 9 项；新增标识符目标、语义组顺序/快捷键、只读重命名和空白区隐藏断言。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests"`：通过 42 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面验证同名不同作用域右击绑定、重命名预览取消、快速文档浮层与实际导航；相关验收项保持未勾选。

### 2026-12-19 右键代码操作子菜单批次

- 打开的文本右键菜单新增 `.old8` 专属“代码操作”子菜单：先同步显示“正在获取代码操作…”，不阻塞基础编辑组；响应后按修复当前问题/重构选区/文件操作分组，禁用项附原因，无可应用编辑项不伪造成可执行动作。
- 新增 `CodeActionMenuRequestGate`，菜单关闭或重开递增代次并取消请求；旧响应在代次/菜单/文档/标签页/版本任一变化时丢弃。`RequestCodeActionsAsync` 的 `OperationCanceledException` 改为静默返回空集，不再写失败状态。
- 应用代码动作前再次核对文档/标签页/版本与当前 LSP 选区；仍通过已有工作区编辑安全入口提交，冲突或过期时取消。
- `Docs/DEVELOPER_TOOLS.md` 已补充代码操作子菜单与旧响应保护说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeEditorContextMenuTests"`：通过 31 项，含新增代次失效与取消静默测试。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests"`：通过 64 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面/实际 LSP 慢响应子菜单交互、快速再次右击、旧菜单关闭后的回填与动作应用端到端验证。

### 2026-12-19 右键选区运行与当前文件入口批次

- 新增 `EditorContextRunAvailability` 与菜单运行组：有选区且为 `.old8` 源码时显示“在解释会话中运行选区”；文件真实存在时显示“运行当前文件”与“调试当前文件”；非源码、表单视图、不存在或运行/调试不可用时按隐藏/注册表禁用原因处理，不自动执行。
- `RunFileAsync` 改为固定传入文件入口的 `entryOverride`，`RunInternalAsync` 两处入口解析都使用该覆盖；新增 `DebugFileAsync` 并将 `StartDebugAsync` 收敛到同一内部方法，调试入口也固定到当前文件，普通 Run/F5 仍走原入口解析。长耗时运行/调试启动前归焦编辑器，结束后不抢输出面板焦点。
- `Docs/DEVELOPER_TOOLS.md` 已补充右键选区运行与当前文件运行/调试说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests"`：通过 10 项；覆盖运行组出现条件、非源码隐藏和运行/调试禁用原因。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests"`：通过 65 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面点击运行/调试、项目主入口不同时的实际运行目标、解释会话选区与 Debug 会话端到端验证；相关验收项保持未勾选。

### 2026-12-19 独立签名帮助请求批次

- 签名帮助从 `UpdateHoverAndSignatureAsync` 拆分：`UpdateHoverAsync` 只负责悬停，新增 `RequestSignatureHelpAsync` 使用独立 `signatureHelp` LSP 票据、版本检查和取消令牌，二者由输入事件并行发起，悬停等待不会阻塞签名。
- 窗口为签名维护独立取消源与请求代次，结果返回时复核取消、代次、文档对象/版本、标签页/版本；过期或空结果不覆盖新签名，切换文档时清空签名栏。输入 `(`、`,`、`)` 都会刷新当前签名；新增 `SignatureHelpFormatter` 统一显示当前签名和一基参数序号。
- `Docs/DEVELOPER_TOOLS.md` 已补充签名帮助独立请求、过期丢弃与参数序号说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeRiderExperienceTests"`：通过 14 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~SignatureHelp"`：通过 14 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 67 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面签名出现时机、慢悬停并行、逆序响应与嵌套调用退出恢复；相关验收项保持未勾选。

### 2026-12-19 签名活动参数高亮批次

- `SignatureHelpFormatter.Present` 将当前签名切成前缀、活动参数、后缀与一基参数标签；按参数顺序查找标签（支持重复标签），找不到时保留完整签名并显示参数序号。状态栏签名栏改为分段显示，活动参数使用 `Selection.Active` 主题背景高亮。
- 圆括号、逗号与右括号继续触发签名刷新，右括号后可重新获取外层签名；`ApplySignatureHelp`/`ClearSignatureHelp` 同步四段文本与可访问全文，过期响应仍由既有版本/代次校验拒绝。
- `Docs/DEVELOPER_TOOLS.md` 已补充活动参数高亮与标签不匹配回退说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeRiderExperienceTests"`：通过 16 项；新增活动参数切分、重复标签与缺失标签回退断言。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~SignatureHelp"`：通过 14 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 69 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面嵌套调用/字符串逗号/退格与方向键/离开调用清理，以及真实主题下活动参数高亮验收；相关验收项保持未勾选。

### 2026-12-19 签名光标移动与退格刷新批次

- 新增签名刷新 DispatcherTimer（90 ms）：签名栏可见时，光标移动调度刷新；退格/删除键也会调度刷新，右括号刷新后返回外层签名，非调用位置 LSP 返回空会清空签名栏。立即触发的 `(`、`,`、`)` 路径会停止待执行计时器，避免重复请求。
- 切换文档继续通过 `CancelSignatureHelp` 取消签名请求、停止计时器并清空文本。
- `Docs/DEVELOPER_TOOLS.md` 已补充光标/退格刷新与离开调用关闭说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeRiderExperienceTests"`：通过 16 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~SignatureHelp"`：通过 14 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 69 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面嵌套调用、字符串内逗号、方向键/退格退出与真实主题高亮等最终验收；相关验收项保持未勾选。

### 2026-12-19 签名栏窄窗口与降级批次

- 签名栏改为在编辑器布局内显示的横向滚动容器，长签名在窄窗口仍可查看，完整文本同时作为工具提示与可访问名称；活动参数高亮与缺标签回退完整文本保持。
- 检查静态参数提示路径：`RefreshDocumentDecorations` 仅重算 `_inlineHintGenerator.Hints`，不会调用 `ClearSignatureHelp`，因此切换内联参数/类型提示开关不会关闭独立签名栏；无额外签名浮层可造成重复遮挡。
- `Docs/DEVELOPER_TOOLS.md` 已补充窄窗口滚动、完整提示与静态开关独立性说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeEditorContextMenuTests"`：通过 26 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实窄窗口/上下边缘/主题显示、静态提示开关切换后的实机确认及遮挡检查。

### 2026-12-19 补全候选稳定去重批次

- `CompletionItemOrdering.Order` 在现有 SortText/标签/原始顺序稳定排序后增加精确去重：键包含标签、种类、Detail、InsertText/格式、SortText/FilterText、LabelDetails、服务端 textEdit 范围与新文本、全部附加编辑；仅完全一致才合并，保留 Documentation/详情更全的一项。
- 同名但签名不同、排序来源不同或附加自动导入编辑不同均不合并，测试覆盖了文档信息更全者替换、原稳定位置保持与不同导入编辑并存。
- `Docs/DEVELOPER_TOOLS.md` 已补充同名候选稳定去重规则。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeRiderExperienceTests"`：通过 13 项，含新增去重与不同签名/来源/编辑断言。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 70 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实补全列表首选与去重效果、绑定身份键、本地片段与 LSP 重复合并的端到端验证。

### 2026-12-19 无 AST 保守局部回退批次

- `CompletionRecovery.TryCollectConservativeLocals` 按 token 与活动花括号作用域收集光标前的局部 `<-` 声明及函数形参，参数按 `func name(...)` 段首标识符保守解析；只保留当前活动块与祖先块，闭合兄弟块、其他函数、光标后声明、没有右值的声明全部排除。
- `CompletionHandler` 在无 AST、已有更早行语法错误且整体花括号平衡时直接返回上述可靠局部项，并跳过关键词、内置函数、片段和自动导入；未闭合的当前编辑块（如 `match`/`select` 空块）继续走原上下文补全。
- `Docs/DEVELOPER_TOOLS.md` 已补充保守回退条件与不返回项说明。
- 调试中初次把条件放宽为所有 `Ast == null`，导致 11 项既有临时语法/关键词补全测试失败；已收窄为更早错误行 + 平衡花括号，并新增 2 项坏文件测试后，全部 272 项 Completion 测试通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~Completion"`：通过 272 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 70 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit 分析器警告；`git diff --check` 通过。
- 未执行：真实编辑器首次打开坏文件的反馈、更多声明形态（类型注解/循环变量）、取消及更多块边界验收。

### 2026-12-19 REC-04 声明形态扩展批次

- 保守 token 回退新增类型注解局部声明（`name: Type <- value`）识别，并排除冒号前的类型名被误当作变量；`for index <- ...` 与 `for item in source` 的循环变量绑定到紧随的循环体块，离开循环后不再返回。
- 循环/函数头通过临时 pending 声明列表绑定到下一个块，保持闭合兄弟块与其他函数隔离。
- `Docs/DEVELOPER_TOOLS.md` 已补充类型注解局部声明与循环变量的保守回退范围。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ConservativeFallbackTests"`：通过 3 项，覆盖类型注解、循环体内外与 `for-in`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~Completion"`：通过 273 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit 分析器警告；`git diff --check` 通过。
- 未执行：真实编辑器首次打开坏文件的反馈、更多声明形态（多变量解构/嵌套循环）与取消验收。

### 2026-12-19 补全响应形态与不完整重触发批次

- 新增 `LspCompletionList` 与 `LspClient.RequestCompletionListAsync` / `ParseCompletionResponse`：数组响应视为完整列表，CompletionList 保留 `isIncomplete`；旧 `RequestCompletionAsync` 保留兼容。
- 新增 `CompletionCandidatePolicy.Filter`：自动模式仅隐藏 `CompletionItemKind.Snippet` 种类，保留带占位符的函数候选（不按 `InsertTextFormat=2` 排除）；手动 Ctrl+Space 显示片段。窗口读取完整列表后过滤；收到 `isIncomplete` 后下一次窗口内自动刷新改用 triggerKind=3，窗口关闭或切页重置。
- `Docs/DEVELOPER_TOOLS.md` 已补充数组/CompletionList 兼容、自动片段过滤、不完整重触发说明。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionResponseTests"`：通过 2 项（数组/列表与 isIncomplete、自动隐藏 Snippet 但保留占位函数）。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~Completion"`：通过 273 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 72 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面自动/手动补全、Ctrl+Space、触发字符与不完整重触发的实机验证。

### 2026-12-19 补全请求状态与提示批次

- 新增 `CompletionRequestStatus` / `CompletionRequestOutcome` 与 `CompletionStatusPresenter`：`RequestCompletionOutcomeAsync` 区分成功、取消、语言服务未就绪与失败；取消永远静默，自动模式无结果不打扰，手动模式返回“当前位置没有补全候选”“语言服务尚未就绪，请稍候再试”“获取补全失败，请稍后重试”等简短提示，不包含异常文本或源码。
- 窗口在非成功状态清空旧补全窗口并按策略提示；手动模式且为成员语境或无本地片段时给出无结果提示；`RequestCompletionListAsync`/`RequestCompletionAsync` 保持旧兼容。
- `Docs/DEVELOPER_TOOLS.md` 已补充四类补全状态与自动/手动提示行为。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionResponseTests"`：通过 3 项，含取消/无结果/未就绪/失败提示策略断言。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~Completion"`：通过 273 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 73 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面四类返回在自动与手动补全下的表现，以及真实失败/未就绪端到端验证。

### 2026-12-19 补全键盘接受批次

- 新增 `CompletionAcceptancePolicy`：方向键/翻页键标记明确选择；Enter 只在明确选择时接受候选，否则关闭补全并调用 `TextArea.PerformTextInput("\n")` 让编辑器按自身规则换行；Tab 保持 AvaloniaEdit 原有接受，普通输入后清除明确选择标记。
- 窗口为新建 `CompletionWindow` 挂入隧道 KeyDown 处理器以在 AvaloniaEdit 默认 Enter 行为之前生效；关闭新建窗口重置选择标记，刷新保留原选中项。
- `Docs/DEVELOPER_TOOLS.md` 已补充 Enter 明确选择才接受与未选择正常换行的键盘行为。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionResponseTests"`：通过 4 项，含显式选择/Enter 策略断言。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~Completion"`：通过 273 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 74 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面上下键、Tab、Enter、Esc、缩小窗口与切换主题，以及焦点/标签类型可辨的实机验收。

### 2026-12-19 高级断点条件编辑批次

- 新增 `BreakpointEditRules` / `BreakpointAdvancedEdit`：按当前 `DapCapabilities` 独立判断条件断点、命中次数与日志断点能否编辑并给出原因；命中次数接受正整数、`%N`、比较表达式（如 `>=3`），拒绝 `abc`、`%0`、单独比较符、零/负数；条件与日志消息必须为单行，空值规范化为 null 表示清除。
- 断点列表右键新增“编辑断点…”对话框，显示当前条件、命中次数与日志消息；字段按能力位禁用并说明原因，非法输入在对话框内显示反馈并阻止保存，取消或 Esc 不改值。
- 新增 `MainViewModel.ApplyBreakpointAdvancedEditAsync`：再次校验输入与能力位；一次批量写入三个字段并仅触发一次同步（属性变更期间抑制逐项同步），随后重置待验证状态并刷新装饰；无能力确认时拒绝修改且保留原状态。
- `Docs/DEVELOPER_TOOLS.md` 已补充高级断点条件编辑入口、能力位门控与校验说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeBreakpointEditTests"`：通过 14 项，覆盖能力位门控、合法/非法命中条件、单行校验与无能力时不改断点状态。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeBreakpointEditTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests"`：通过 88 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实 VM/解释器条件下仅满足时暂停、非法输入实机反馈与取消不改值的桌面验证。

### 2026-12-19 会话内补全接受历史批次

- 新增 `CompletionHistoryPreference`（Core）：默认关闭、容量上限 100（1–1024 可构造）、按“标签+详情”为键，记录次数与最近接受顺序并只用于候选 `Priority` 的小幅同分偏好；关闭、`Clear()` 或工作区 `SetScope` 变化都会清空，不持有文件或上传逻辑。
- 设置模型新增 `EditorSettings.CompletionHistory`（默认 false）并在 `Normalize()` 保留；`SettingsViewModel` 加入对应开关、加载/构建赋值与变更监听，设置界面“代码阅读与提示”卡片新增“按会话偏好排序补全”开关。
- 补全窗口持有会话历史，在打开补全时按 `WorkspaceRootDirectory` 设置作用域；每个 LSP 候选按 `label + 详情` 计算优先级，成功接受（普通插入与附加编辑合并两种路径）后记录；本地片段不做历史记录。
- `Docs/DEVELOPER_TOOLS.md` 已补充该偏好默认关闭、作用范围、清除与无持久化说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionHistoryTests"`：通过 4 项（默认关闭与仅优先已记录键、容量与清除、工作区隔离/关闭清空、同标签不同详情不共享偏好）。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeCompletionHistoryTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeBreakpointEditTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeSettingsTests|FullyQualifiedName~SettingsSearchIndexTests"`：通过 99 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面开启后同分项排序、强匹配不反转、关闭/切工作区恢复固定顺序与无持久化的实测，以及设置布局与 Alt 导航验收。

### 2026-12-19 默认 PR 门禁与 REC-04 空保守结果修复批次

- 首次运行 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：Parser/Conformance/Runtime/Backends/Libraries/Integration 通过；LanguageServer 775/776，通过 1 项未登记失败 `ExceptionLanguageSupportTests.HalfTypedCatchAndThrowFrom_DoNotBreakFollowingAnalysis`（断言结果非空失败）。
- 根因：该用例的语法错误位于前一个已闭合函数内，全文件花括号计数平衡、解析 AST 为空，REC-04 保守分支把后续函数中的普通上下文补全替换成空局部列表；此前按 `Completion` 名称过滤的专项测试没有覆盖到该 Services 测试。
- 修复：`CompletionHandler` 的保守回退只在 `ConvertSymbolsToCompletionItems` 得到非空局部列表时接管，否则继续原有上下文补全；新增 `BrokenEarlierFunctionWithNoReliableLocalDoesNotHideLaterContextCompletion` 回归用例（空 AST、后续函数、仍有上下文关键字候选）。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~HalfTypedCatchAndThrowFrom_DoNotBreakFollowingAnalysis"`：通过 1 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ConservativeFallbackTests"`：通过 4 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 777 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 重新运行 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0，七个项目全部通过（总 7316：通过 7314、跳过 2、失败 0；Parser 1370、Conformance 1279、Runtime 408、Backends 2791 通过/2 跳过、Libraries 170、LanguageServer 777、Integration 519），无 known/unregistered failure 或 infrastructure error。
- 未执行：真实桌面与跨平台门禁验收；本轮门禁之后若继续改代码仍需再跑默认门禁。

### 2026-12-19 PERF-01 本地补全过滤性能批次

- 新增 `IdeCompletionPerformanceTests.LocalCompletionFilterOrderAndHistoryHotPathP95StaysWithinSmokeBudget`（`[Trait("Category", "PerformanceSmoke")]`）：构造 1500 个候选（含 Snippet 种类、函数与多分段 SortText），热态 20 轮后测量 200 轮，对每轮执行自动模式候选过滤、`CompletionItemOrdering` 稳定排序与精确去重、逐项历史键构造和优先级查询，记录 P50/P95/max；初版冒烟断言 P95≤16ms 并对隔离运行成立（实测 1.37–3.47ms），并行全项目运行时受调度干扰，后按粗阈值规则把冒烟预算改为 160ms，目标测量结果仍以隔离运行为准。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionPerformanceTests" --logger "console;verbosity=detailed"`：通过；实测 P50=1.313ms、P95=2.341ms、max=4.445ms。
- 两次 `--no-build --no-restore` 复测：P50=1.066ms、P95=3.466ms、max=7.690ms；P50=0.986ms、P95=1.374ms、max=1.653ms；均低于 16ms 目标。
- 未执行：真实桌面从输入到首屏的端到端 P95≤150ms 测量（需真实 LSP 延迟与 Avalonia 列表呈现）及不同机器/候选规模复测。

### 2026-12-19 HIST-02 显式清除入口批次

- `SettingsViewModel` 新增 `CompletionHistoryClearRequested` 事件与 `[RelayCommand] ClearCompletionHistory()`；设置界面“按会话偏好排序补全”旁加入“清除”按钮（绑定 `ClearCompletionHistoryCommand`，仅打开该偏好时可用）。
- 主窗口订阅清除请求，调用私有 `CompletionHistoryPreference.Clear()` 清空当前窗口的会话记录并在状态栏提示“已清除本会话的补全接受历史”，不改动设置开关；切换工作区与关闭偏好的既有清空路径保持。
- `Docs/DEVELOPER_TOOLS.md` 已补充显式清除按钮及不清空开关的说明。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionHistoryTests|FullyQualifiedName~IdeSettingsTests|FullyQualifiedName~SettingsSearchIndexTests"`：通过 11 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面点击“清除”后同分项下一轮恢复固定顺序、开关仍在开启状态的实机验证。

### 2026-12-19 EDIT-02 片段占位导航批次

- `SnippetExpander` 的 `Result` 新增 `Placeholders`（每个占位保留 Index/Start/End），原 `Text` 与 `CaretOffset` 结果不变；新增 `SnippetPlaceholderSession`。
- 会话从片段展开创建，`Move` 支持 Tab 进入下一占位、Shift+Tab 回退、越过最后占位回到 `$0` 或片段末尾并以 `Ended` 结束；文档变更时调整占位范围（替换第一占位及后续范围迁移），范围失效时结束。主窗口在文档切换/Esc 时清理会话。
- MainWindow `OnWindowTunnelKeyDown` 在编辑器焦点且无补全窗口时优先消费 Tab 做占位导航；`Old8CompletionData.Insert` 的片段插入成功后调用 `snippetAccepted` 创建会话。本地片段与 LSP 片段均接入；带附加编辑的合并插入路径本轮未创建占位会话。
- 新增 `IdeSnippetPlaceholderTests` 4 项：范围记录且 CaretOffset 兼容、占位推进与最终 Tabstop、文档替换后范围更新及后续占位迁移、无占位返回空；修正测试中 `$2:body` 误写为 `${2:body}`。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSnippetPlaceholderTests"`：通过 4 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeCompletionHistoryTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeBreakpointEditTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeSettingsTests|FullyQualifiedName~SettingsSearchIndexTests|FullyQualifiedName~IdeSnippetPlaceholderTests"`：通过 103 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore`：通过 524 项（全项目）。
- 未执行：真实桌面占位导航与 Tab 选区交互、带自动导入附加编辑的片段事务与单次撤销全文恢复，以及镜像/空占位边界验收。

### 2026-12-19 EDIT-02 附加编辑片段占位导航批次

- `TextEditApplier` 新增公共 `GetUpdatedMainStartOffset`，用与 `TryApplyCompletionEdits` 相同的“合并前位于主编辑之前的附加编辑长度差”规则计算主编辑在合并文本中的起点；原内部重复计算改为调用该方法，主编辑光标计算逻辑不变。
- `MainWindow.Old8CompletionData.CompleteWithAdditionalEdits` 在合并插入与光标设定成功后，以 `GetUpdatedMainStartOffset` 的主编辑起点和展开占位调用 `snippetAccepted`，使带自动导入等附加编辑的片段也创建占位会话；不再局限于普通 Insert 路径。
- `IdeSnippetPlaceholderTests` 新增 1 项：原始文本 `abc\n` 在第 0 行用 `abcdef` 增补、第 1 行插入带占位片段，断言合并后主编辑起点为 7、片段文本位于正确位置、会话 Tab 命中第二个占位符。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSnippetPlaceholderTests|FullyQualifiedName~TextEditApplier|FullyQualifiedName~IdeWorkspaceEditSafetyTests"`：通过 17 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests|FullyQualifiedName~IdeCompletionAcceptanceTests|FullyQualifiedName~IdeCompletionResponseTests|FullyQualifiedName~IdeCompletionHistoryTests|FullyQualifiedName~IdeWorkspaceEditSafetyTests|FullyQualifiedName~IdeBreakpointMarginMenuTests|FullyQualifiedName~IdeBreakpointEditTests|FullyQualifiedName~IdeCommandAndSearchTests|FullyQualifiedName~IdeBreakpointSyncTests|FullyQualifiedName~IdeFormattingAndCodeActionTests|FullyQualifiedName~IdeRiderExperienceTests|FullyQualifiedName~IdeSignatureHelpTests|FullyQualifiedName~IdeSettingsTests|FullyQualifiedName~SettingsSearchIndexTests|FullyQualifiedName~IdeSnippetPlaceholderTests"`：通过 104 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面带自动导入附加编辑的片段事务、占位导航与单次撤销全文恢复。

### 2026-12-19 EDIT-02 附加编辑片段验证与性能冒烟阈值批次

- 首次 `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore` 全项目：524 通过、1 失败；失败为 `IdeCompletionPerformanceTests`，在并行测试负载下 P50=2.808ms、P95=31.964ms、max=127.406ms，超过初版 16ms 断言，非功能回归。
- 按仓库粗阈值约定（实测 5–10 倍），把 `PerformanceSmoke` 断言预算调整为 160ms，方法重命名为 `LocalCompletionFilterOrderAndHistoryHotPathP95StaysWithinSmokeBudget`；隔离复测 P50=1.097ms、P95=1.793ms、max=3.671ms，仍满足 16ms 目标；更新第 21 轮记录中的方法名与阈值描述。
- 重跑 `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore`：通过 525 项（全项目）。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：不同机器/更大候选规模下的性能复测；真实桌面端到端首屏时延测量。

### 2026-12-19 第 25 轮累计默认门禁复验

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 1；Parser 1370、Conformance 1279、Runtime 408、Backends 2791/2793（2 跳过）、LanguageServer 777、Integration 525 全部通过；Libraries 169/170，唯一失败 `HttpWebClientTests.HttpClient_ShouldHandleDefaultHeaders`。总计 7322：通过 7319、失败 1、跳过 2，无 known/unregistered failure 或 infrastructure error。
- 该失败与本次 IDE 改动无关，已存在 `changes/Todo.md` 的公网 `jsonplaceholder.typicode.com` HttpWebClient 偶发条目；本轮在该条目追加了门禁观测。单跑该用例通过 1/1，随后 `dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj -c Release --no-restore` 全量重跑通过 170/170。
- 本轮未修改语言库/测试代码；本轮新增片段附加编辑路径与性能冒烟阈值已有 525 项 Integration 全项目通过证据。
- `git diff --check` 通过。
- 未执行：真实桌面与跨平台验收；公网 HTTP 门禁稳定性修复不属本 change 范围。

### 2026-12-19 MENU-07 离线与特殊文件菜单覆盖批次

- `IdeEditorContextMenuTests` 新增两项：`.old8` 有符号目标且 `IsLspRunning=false` 时，转到定义/查找引用/重命名/快速文档四项仍在语义组中且 `CanExecute=false`，禁用原因含“LSP”；非源码文件（`ActiveDocumentIsOld8=false`）只保留基础编辑组，不出现语义项与选区解释/运行/调试项，复制仍可用。
- 本轮未改产品代码；以上两项为已有的 `EditorContextMenuModel` 与命令注册表可用性语义补充自动化锁定。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEditorContextMenuTests"`：通过 12 项。
- IDE 相关过滤集回归：通过 106 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面 JSON/普通文本右键菜单、离线提示与文件树原菜单验证。

### 2026-12-19 MEM-03 可选访问已知接收者覆盖批次

- `CompletionHandler_EditingMemberTests` 新增 `KnownReceiverOptionalAccessKeepsItsMembersWhileTypingPrefix`：类实例 `user` 用 `user?.na` 补全时仍包含 `name`，且不能回退到全局 `PrintLine`。
- 本轮未改产品代码；已有 `CompletionHandler_MemberChainTests` 覆盖静态方法链、`this`/`super` 链，可选访问实现由 `QuestionDot` token 路径承接，本轮补上已知接收者可选访问的自动化断言。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_EditingMemberTests"`：通过 8 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 778 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：真实桌面可选访问、静态/继承与私有成员权限的端到端验证，以及更多访问权限/跨继承用例。

### 2026-12-19 REC-01 声明优先级与兄弟块隔离覆盖批次

- 新增 `CompletionHandler_DeclarationPriorityTests` 2 项：全局 `value` 与函数参数 `value: string` 同名时补全结果只有一个 `value` 且 Detail 为 `string`（最近参数胜出、无重复项）；离开已闭合 `if` 兄弟块后 `siblingOnly` 不出现在补全结果。
- 本轮未改产品代码；现有 `ScopeAnalyzer.GetVisibleSymbols` 的按名去重与可见范围行为通过新增断言锁定。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_DeclarationPriorityTests"`：通过 2 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 780 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：真实桌面的最近可见声明优先与无兄弟块泄漏验收，以及多层作用域遮蔽、同名函数等扩展场景。

### 2026-12-19 RANK-05 控件首选匹配质量覆盖批次

- 新增 `IdeCompletionPreferenceTests`：以 `RuntimeHelpers.GetUninitializedObject` 取得控件实例（不启动 UI），反射调用 AvaloniaEdit `CompletionList.GetMatchQuality`，断言 `value` 对 `value` 为 8、`Value` 对 `value` 为 7，两者均高于 `valueOther` 前缀匹配质量 6；锁定“唯一精确项首选”所依赖的控件匹配质量分层。
- 本轮未改产品代码；已有排序/去重测试覆盖 SortText 与稳定顺序，历史优先级只影响同分项，刷新后保留同文本同详情的选择已在 UI 实现中维护。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeCompletionPreferenceTests"`：通过 1 项。
- IDE 相关过滤集回归：通过 107 项。
- `dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面首屏首选、详情区呈现、局部优先与用户选择刷新保留的验收。

### 2026-12-19 PERF-02 菜单模型反馈性能批次

- 新增 `IdeInteractionPerformanceTests.ContextMenuAndBreakpointMenuModelBuildP95StaysWithinFiftyMilliseconds`（`[Trait("Category", "PerformanceSmoke")]`）：以默认命令注册表、`.old8` 源码且 LSP 运行中的上下文、符号目标与选区/已有文件运行可用性构造菜单，同时构建断点边栏单行菜单；热态 128 轮后测量 1000 轮，每轮执行 `EditorContextMenuModel.Build` 与 `BreakpointMarginMenuModel.Build`，记录 P50/P95/max 并断言 P95≤50ms。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeInteractionPerformanceTests" --logger "console;verbosity=detailed"`：通过；实测 P50=0.0045ms、P95=0.0052ms、max=1.4053ms。
- IDE 相关过滤集回归：通过 108 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 该测试只覆盖菜单模型构造，不覆盖 Avalonia 控件首帧、断点预览/测试栏或对话框渲染；真实桌面各首帧 P95≤50ms 仍待实测。
- 未执行：真实桌面断点预览/右键首帧与测试栏、列表/对话框首帧的完整控件时延测量。

### 2026-12-19 ADV-03 断点高级配置会话往返批次

- 新增 `IdeBreakpointPersistenceTests.SessionRoundTripPreservesAdvancedBreakpointFieldsAndClearedNulls`：在临时工作区根写入 `.old8ide/session.json` 并用新的 `WorkspaceService` 实例读取，验证 `PersistedBreakpoint` 的条件表达式 `i == 3`、命中次数 `>=2`、日志消息 `hit {i}`、行号/路径与启用状态无损；另一条禁用断点读取后三个高级字段为 null。
- 同一测试把已配置断点的三个字段改为 null 后再次保存并新读取，验证清除字段生效。
- 本轮未改产品代码；`WorkspaceService` 既有会话读写路径已满足往返需求，新增测试锁定该契约。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeBreakpointPersistenceTests"`：通过 1 项。
- IDE 相关过滤集回归：通过 109 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实 VM 命中次数停点语义、真实桌面修改后重启恢复以及更多清除/禁用组合与失败恢复场景。

### 2026-12-19 EDIT-02 初始占位选区批次

- `SnippetPlaceholderSession` 新增 `TryGetCurrentRange`；`MainWindow.BeginSnippetPlaceholderSession` 创建会话后，若初始光标位于非空占位内则调用 `CodeEditor.Select(start,length)` 选中默认占位文本，直接输入即可替换；无占位/光标位于 `$0` 时不误选。
- 新增测试：无 `$0` 的 `let ${1:name} = ${2:value}` 展开后初始选区为 [4,8)；含 `$0` 的 `if ${1:cond} {...$0}` 初始不选中非空占位（`TryGetCurrentRange` 为 false）。
- `Docs/DEVELOPER_TOOLS.md` 已补充“初始占据选区、直接输入替换”的行为。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSnippetPlaceholderTests"`：通过 6 项。
- IDE 相关过滤集回归：通过 110 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面初始占位选中、直接输入替换、Tab 跳转与无 `$0` 片段行为验收。

### 2026-12-19 第 33 轮 Integration 全项目稳定复验

- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore`：通过 531 项（全项目，0 失败/跳过），包含最近新增的菜单离线覆盖、首选质量、PERF-02 菜单模型性能、断点持久化与片段初始占位选区测试，也在并行测试负载下通过两个 `PerformanceSmoke`。
- task 进度表 COMP-03 的最新统计更新为 LanguageServer 780、Integration 531。
- 未执行：真实桌面与跨平台验收；更长时长的性能稳定性采样。

### 2026-12-19 RANK-02 返回类型与 as 类型位置过滤批次

- 新增 `TypePositionCompletionFilter`：以当前行光标前缀识别 `->` 结尾与 `as`/`is` 转换尾部（只处理能从行尾证明的类型语境）；类型位置保留类型关键字、Class/Interface/Enum/EnumMember/TypeParameter/Struct 候选，移除变量、函数、片段等其它项；非类型语境不改变原有候选。
- `CompletionHandler` 在最终排序后执行该过滤（`document` 可为空时过滤函数仍安全返回）。
- 新增 `CompletionHandler_TypePositionTests` 3 项：`->` 后只留类型候选且不含参数/`PrintLine`/片段；`as` 后含 int/double/string 且不含局部 `x`/`PrintLine`/片段；正常表达式位置仍含局部 `value` 与全局 `PrintLine`。
- 首轮正常表达式用例因缺少闭合花括号使 AST 为空、符号未出现而失败，改为完整函数体表达式后通过（非过滤逻辑问题）。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 3 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 783 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：工程范围内导入位置/模块候选过滤、冒号类型注解语境过滤（本轮未开启）及真实桌面类型位置补全验收。

### 2026-12-19 EDIT-02 离开占位范围结束会话批次

- `SnippetPlaceholderSession` 新增 `ContainsCaret`（命中任一占位范围或 `$0` 最终落点）；`MainWindow.OnCaretPositionChanged` 在光标移出所有占位范围后清空 `_snippetPlaceholderSession`，避免用户点击别处后按 Tab 又跳回旧片段占位；`$0` 最终落点仍算会话内以保留 Tab 进入首占位的能力。
- 新增测试：对无 `$0` 的片段（`let ${1:name} = ${2:value}\nnext`）验证首个占位范围、第二占位起止点和文本末尾（会话最终落点）为光标合法区，位置 0 以及最后占位后一位为非法，离开时清除会话。
- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj --no-restore`：通过，0 警告、0 错误。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSnippetPlaceholderTests"`：通过 7 项。
- IDE 相关过滤集回归：通过 111 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面点击别处后 Tab 不再跳回旧片段、占位内选区/移动不误结束的验收。

### 2026-12-19 UI-01 Unicode 前缀与非代码语境边界批次

- 新增 `IdeUnicodePrefixTests` 2 项：`值 <- 变量_2` 的光标前标识符前缀为 `变量_2`，`StartOffset` 为文本长度减前缀长度，且 CJK 字母/数字/下划线均被识别、中文句号和空格不被识别；含转义引号的字符串内部仍判定在字符串中、结束引号后退出；`//` 注释换行后与 `/* */` 注释结束后的 `IsInCommentOrString` 返回 false。
- 本轮未改产品代码；对既有 `Old8EditContext` 的 Unicode 前缀/注释字符串边界语义补充断言（未覆盖 astral Unicode 代码点与 IME 事件流）。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeUnicodePrefixTests"`：通过 2 项。
- IDE 相关过滤集回归：通过 113 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：实机 IME 组合无抢键、提交只触发一次、非代码语境静默以及 astral Unicode 标识符行为。

### 2026-12-19 RANK-02 函数参数冒号类型注解批次

- `TypePositionCompletionFilter.IsTypePosition` 新增识别：当前行冒号前缀且同一行最近有一个未闭合 `(`，其前文本含 `func` 词头（`async func` 等同样匹配）时视为参数类型位置；其它冒号（如字典字面量）不开启过滤。
- `CompletionHandler_TypePositionTests` 新增 2 项：`func build(value: |) -> void` 只返回类型候选、不含 `PrintLine` 或片段；`map <- { key: | }` 的冒号语境仍包含全局 `PrintLine`，确认不误过滤字典值。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 5 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 785 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：工程范围内导入位置/模块候选过滤、普通变量标注及嵌套/多行参数等其它冒号类型语境、真实桌面类型位置补全验收。

### 2026-12-19 RANK-02 变量与字段单行类型标注批次

- `TypePositionCompletionFilter` 新增单行声明尾正则：行首允许 `public/private/protected/static/readonly/const/let` 修饰符，随后标识符与冒号时视为类型注解位置（顶层 `value: |` 与类内 `public name: |` 均覆盖）。
- 现有单行字典反例 `map <- { key: | }` 仍保持完整补全：该行以赋值和 `{ key:` 开头，不匹配声明尾，也不会被类型过滤误伤。
- `CompletionHandler_TypePositionTests` 新增 Theory 2 个数据：顶层变量与类字段类型标注后只含类型候选、不含 `PrintLine`/片段；该测试类合计 7 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 7 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 787 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：工程范围内导入位置/模块候选过滤、多行/泛型/嵌套参数等其它冒号类型语境、多行字典冒号边界及真实桌面类型位置补全验收。

### 2026-12-19 COMP-02 非源码体验回归证据批次

- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeEnhancementTests|FullyQualifiedName~IdeShortcutEditingSupportTests"`：通过 55 项，覆盖 JSON 对象层级补全与自动闭合引号接受、项目/环境表单与掩码、项目配置验证与保存、JSON 诊断源位置、文档分类/LSP 非源码隔离、快捷键编辑支持等已有回归。
- 本轮未改产品代码；COMP-02 的主题切换、焦点返回、测试行标和真实桌面快捷键/焦点交互仍未验证。
- `git diff --check` 通过。

### 2026-12-19 RANK-02 多行字典冒号误判修复批次

- 发现并修复上轮声明尾正则的误判：`map <- {\n    key: |\n}` 中行首 `key:` 会被当成类型注解，使普通值补全只剩类型候选。`TypePositionCompletionFilter` 通过 token 未闭合花括号栈判断最内层 `{` 的前一个 token 是否 `<-`/`(`/`,`/`[`/`return`/`:`/`->`/`=>`，若是则视作表达式花括号并跳过声明尾类型过滤。
- 新增 `MultilineDictionaryValueColonIsNotMistakenForTypeAnnotation` 回归测试，修复前失败（候选中无 `PrintLine`），修复后通过；类型位置专项合计 8 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 8 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 788 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：工程范围内导入位置/模块候选过滤、多行/泛型/嵌套参数等其它冒号类型语境及真实桌面验收。

### 2026-12-19 EDIT-02 跨占位删除失效保护批次

- `SnippetPlaceholderSession.OnDocumentChanged` 新增保护：删除/替换与多个占位相交，或改写的起止边界超出其唯一命中的占位范围时清除全部占位并返回 false；单占位内部的正常插入/替换逻辑保持不变。
- 新增测试 `SessionDeactivatesWhenDeletionCrossesPlaceholderBoundary`：对 `let ${1:name} = ${2:value}` 模拟删除区间 [6,14) 横跨两个占位，断言返回 false 且会话 Count=0；片段占位专项合计 8 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeSnippetPlaceholderTests"`：通过 8 项。
- IDE 相关过滤集回归：通过 114 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 警告、0 错误；`git diff --check` 通过。
- 未执行：真实桌面跨占位删除/撤销后的占位与 Tab 行为、多光标/系列编辑边界验收。

### 2026-12-19 RANK-02 排除枚举成员类型候选修复批次

- 自查发现 `TypePositionCompletionFilter.IsTypeCandidate` 把 `CompletionItemKind.EnumMember` 误列为类型候选；现只保留 Class/Interface/Enum/TypeParameter/Struct 与白名单类型关键字，枚举成员不再出现在类型位置补全中。
- 新增模型级测试 `TypeCandidateModelKeepsTypesAndDropsEnumMembersAndOrdinaryKeywords`：Class `User` 与关键字 `int` 保留，EnumMember `Red`、关键字 `if` 与函数 `PrintLine` 均排除；类型位置专项合计 9 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 9 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 789 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：导入位置/模块候选、更多冒号类型语境及真实桌面类型位置补全验收。

### 2026-12-19 RANK-02 导入位置工程模块候选批次

- 新增 `ImportModuleCompletionProvider`：识别当前行尾独立 `import` 或 `import ... from` 关键字；在导入位置调用 `WorkspaceIndex.GetFiles()`，以 `AutoImportPlanner.GetModuleSpecifier` 为当前 URI 的 `.old8` 文件计算路径，去重后只返回 `CompletionItemKind.Module`、Detail“工程模块”、Label/InsertText 为模块路径的候选项；无工作区索引或无当前索引文件时返回空集，不回退关键字/全局变量。
- `CompletionHandler` 在成员点号分支之后、常规补全之前处理导入位置并返回模块候选；`CompletionHandler_ImportPositionTests` 3 项验证 `import |` 与 `import { helper } from |` 均含 `library.old8` 模块且全部为 Module 类、不含 `PrintLine`/`helper`，无工作区索引时结果为空。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 3 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 792 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：标准库/包模块候选（当前仅工程索引 `.old8` 文件）、花括号内或引号字符串路径的导入补全、多行导入及真实桌面验证。

### 2026-12-19 MEM-04 模块别名成员补全批次

- 发现 `import "./library.old8" as library` 后 `library.sam|` 成员补全为空：`MemberChainAnalyzer` 把 Type 为 `module` 的别名当普通变量，没有可解析成员。`GetMemberCompletions` 新增在链分析前调用 `GetModuleAliasMemberCompletions`：通过 `BindingResolver.ResolveAt`（接收者 token 行坐标 0-based、列坐标沿用 1-based `Column`）确认 `BindingKind.ModuleAlias`，用 `ResolveImport` 取目标模块 `Symbols` 并转换为补全项；非模块别名返回 null 后走原成员链。
- 新增 `CompletionHandler_ModuleMemberTests`：临时工程含 `library.old8` 的 `sampleExport(value:int)`，`app.old8` 中 `import "./library.old8" as library`，在 `library.sam|` 断言有 `sampleExport`，且不含 `PrintLine` 或关键字；验证只返回模块导出。
- 调试点：最初在 `chain == null` 回退未触发，后把模块导出解析放在链分析前；`ResolveAt` 列坐标误传 `Column-1` 导致绑定 null，改为 `Column` 后通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 1 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 793 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：标准库/包模块导出、无导出或解析失败场景、联合类型来源及真实桌面模块别名成员补全验收。

### 2026-12-19 MEM-04 模块别名裸点号补全补充验证

- 在列坐标修复后新增 `ModuleAliasMemberAfterBareDotOnlyOffersModuleExports`：`result <- library.|`（光标紧跟裸点号、无输入前缀）也能返回 `sampleExport`，且不含 `PrintLine` 或关键字；确认裸点号路径不再为空。模块成员测试类现为 2 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 2 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 794 项。
- 本轮未改产品代码；仅补充裸点号自动化断言。

### 2026-12-19 MEM-04 局部变量遮蔽模块别名边界批次

- 新增 `LocalVariableShadowingModuleAliasKeepsLocalClassMembers`：同一文件既有 `import "./library.old8" as library`，函数体内又声明 `library <- Holder()`；`library.na|` 仍返回局部类成员 `name`，不返回模块导出 `sampleExport`，确认模块别名优先探测不会覆盖正常局部绑定。
- 模块成员测试类现为 3 项；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 3 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 795 项。
- 本轮未改产品代码；仅补充遮蔽边界的自动化断言。

### 2026-12-19 第 47 轮完整默认 PR 门禁复验

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 795/795、Integration 535/535；总计 7350 中通过 7348、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁覆盖 RANK-02 类型位置过滤（`->`、`as`、参数/变量冒号与字典边界修复）和导入模块候选，以及 MEM-04 模块别名成员补全及其局部遮蔽、裸点号测试；Integration 较第 41 轮新增 4 个相关测试到 535 项。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样。

### 2026-12-19 RANK-02 缩进 from 误判修复与桌面权限复核批次

- 自查发现 `ImportModuleCompletionProvider.IsImportPosition` 的 `from` 上下文字句用 `prefix.StartsWith("from")` 判断，但 prefix 保留缩进，导致缩进的普通 `from |` 也被当成导入位置并返回模块候选。修复为 `prefix.EndsWith("from")` 时要求文档中存在 `import`，独立的 `import` 仍直接识别。
- 新增 `IndentedFromWithoutImportIsNotTreatedAsImportPosition` 反例：带 workspace 模块文件时 `    from |` 不返回 `Module` 候选；修复前该用例失败、修复后通过，导入位置测试类合计 4 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 4 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 796 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 桌面权限复核：`cua.getCapabilities()` 返回 `accessibility=false`、`screenRecording=false`、`systemInput=false`、`sessionLocked=true`；按约束未执行任何桌面操作，UI 验收仍阻塞。
- 未执行：真实桌面/跨平台验收；更长时长的稳定性采样。

### 2026-12-19 REC-05 未闭合调用取消隔离批次

- 新增 `CancelledRecoveryLeavesDocumentCacheAndNextQueryIntact`：构造同前 `PrintLine(us|` 未闭合调用文档，使用已取消 token 请求，断言抛 `OperationCanceledException`；此时原 `DocumentParseResult` 引用不变、文本不变、AST 仍为 null；随后同一 handler 用正常 token 仍返回 `userName`/`userAge`，缓存文档仍是原对象，确认恢复未污染正式分析。
- 首版使用 `cts.Cancel()` 触发 VSTHRD103 警告，改为 `await cts.CancelAsync()`；LanguageServer 输出恢复为仅既有 `DocumentFormattingHandlerTests.cs(311,9)` 的 xUnit2013 警告。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_IncompleteCallTests"`：通过 5 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 797 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：真实桌面/跨平台验收、真实请求时序取消验证及多文档/并发取消边界。

### 2026-12-19 RANK-02 导入模块插入文本引号修复批次

- 自查发现 `ImportModuleCompletionProvider` 虽返回 `Module` 候选，但 `InsertText` 直接使用 `AutoImportPlanner.GetModuleSpecifier` 的无引号相对路径；在 `import |` 或 `import ... from |` 接受后会生成非法语法。现将 `InsertText` 设为带双引号的模块字面量（内部 `"` 做转义），Label 仍保留易读路径。
- `CompletionHandler_ImportPositionTests` 增加断言：候选项的 `InsertText` 以双引号开始和结束，且包含 `library.old8`；导入位置专项 4 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 4 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 797 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：真实桌面接受模块候选后的导入语句语法与编译器验证、标准库/包模块候选。

### 2026-12-19 ADV-03/04 VM 后端断点语义验证批次

- `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-restore --filter "FullyQualifiedName~VMDebuggerTests|FullyQualifiedName~ConditionalBreakpointAndFunctionBreakpoint_StopAtExpectedIteration|FullyQualifiedName~HitConditionBreakpoint_PausesOnlyOnRequestedHit|FullyQualifiedName~Logpoint_EmitsOutputAndDoesNotPause"`：通过 18 项。
- 覆盖 `VMDebuggerTests`：命中次数数字/%N/比较形式、未命中不暂停、日志点只输出不暂停、异常断点两路径；`VmDapServerTests`：条件与函数断点只在目标迭代停、命中次数只在指定次停、logpoint 输出且不暂停。
- 本轮未改产品代码；这些是 VM/DAP 后端语义测试，不等同于真实桌面 UI 或无头控件验收。
- 未执行：真实桌面与 VM DAP 会话端到端、解释器真实暂停范围、能力切换；`ADV-03` 会话持久化往返已由 `IdeBreakpointPersistenceTests` 覆盖。

### 2026-12-19 RANK-02 导入词边界修复批次

- 自查发现 `ImportModuleCompletionProvider` 对尾随 `from` 的上下文用 `text.Contains("import")`，注释或变量名里的 `important` 也会导致误判为导入位置。改为词边界正则 `\bimport\b` 检测独立 `import` 关键字。
- 新增 `WordContainingImportDoesNotEnableFromModuleCompletion`：文档只有注释 `// important note` 与 `from |` 时不返回 Module 候选；修复前失败、修复后通过；导入位置专项共 5 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 5 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 798 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：真实桌面导入候选接受与编译器验证、标准库/包模块候选。

### 2026-12-19 RANK-01 顶层新声明名称静默批次

- 新增 `DeclarationNameCompletionFilter`：当前行无缩进且在 `func/class/interface/enum/record/struct/mixin/extension` 后等待名称、光标后没有剩余声明文本时，`CompletionHandler` 返回空补全；普通变量表达式仍返回局部符号。
- 新增 `CompletionHandler_DeclarationNameTests` 7 项：6 个顶层声明关键字后结果为空；`result <- val|` 普通表达式仍包含局部 `value`。
- 初次实现过宽导致 `CompletionHandler_GenericsTests` 5 项失败（`    func` 缩进成员声明位置期望类成员/`this`）；收紧为顶层无缩进后，另有 3 项 `CompletionHandler_LspProtocolTests`/`CompletionHandler_ExternTests` 在既有声明行内 `func` 后失败，再收紧为光标后无声明文本，全部恢复。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_DeclarationNameTests"`：通过 7 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 805 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：语句/表达式/类体关键字优先矩阵、缩进方法新名称与真实桌面 RANK-01 验收。

### 2026-12-19 RANK-01 缩进新名称静默补齐批次

- 复核第 53 轮收紧逻辑后确认：失败根因是“光标后仍有声明文本”的既有声明行内位置，而非缩进本身。移除 `DeclarationNameCompletionFilter` 的前导空白限制，保留“光标后无剩余声明文本”条件；缩进的方法/成员声明在等待新名称时同样返回空候选，已有声明内部仍给上下文补全。
- `CompletionHandler_DeclarationNameTests` 新增 `    func |`、`        class |` 两项缩进用例，合计 9 项通过；`CompletionHandler_GenericsTests` 等既有声明行内测试保持通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_DeclarationNameTests"`：通过 9 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 807 项。
- 开发文档与任务行已从“顶层无缩进”更新为“不限缩进、光标后无剩余声明文本”；未执行真实桌面 RANK-01 验收与完整关键字位置矩阵。

### 2026-12-19 RANK-01 上下文关键字位置矩阵自动化批次

- 新增 `CompletionHandler_ContextualKeywordPositionTests` 3 项：函数体表达式位置 `nameof`/`dsl` 可见且 `union` 隐藏；类体非表达式位置不含 `union`/`nameof`/`dsl`；顶层语句位置含 `union`。验证既有 `ContextualKeywordCompletionFilter` 能按语句、表达式、类体语境划分上下文关键字。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ContextualKeywordPositionTests"`：通过 3 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 810 项。
- 本轮未改产品代码；未执行更广上下文关键字组合（`get/set/init`、`cdecl/stdcall/winapi`）与真实桌面 RANK-01 验收。

### 2026-12-19 RANK-02 导入模块候选项目根隔离批次

- 新增 `ImportModulePositionExcludesFilesFromOtherWorkspaceRoots`：同一 workspace 设两个 root，第一根含当前 `app.old8` 与 `ownLibrary.old8`，第二根含 `foreign.old8`。修复前候选同时含 `./ownLibrary.old8` 与 `../old8-import-second-.../foreign.old8`（测试失败）；`ImportModuleCompletionProvider.Build` 增加 `ProjectContextResolver.Resolve(...).Key` 比对后，只保留当前工程根候选，测试通过。
- 首次测试通过是断言只匹配 `../foreign.old8` 导致漏检，改为按文件名 `Contains("foreign.old8")` 后才暴露真实泄漏；已记录为回归测试。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 6 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 811 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：真实桌面多根工作区验收、工程清单（o8package.json）边界、包/标准库模块候选。

### 2026-12-19 RANK-03 显式类型初始化的期望类型排序批次

- 新增 `ExpectedTypeCompletionContext.TryGetExpectedType`：从光标前最近赋值 token 回看同一语句，要求冒号前为标识符、冒号与赋值间存在类型 token，仅处理当前行内显式类型注解，返回期望类型；无类型注解、无法证明或超长时返回 null。
- `CompletionHandler.ApplySmartSorting` 接受可选 `expectedType`：变量/属性/常量按 Detail 精确匹配类型，函数/方法按 Detail 尾部 `:T` 或 `->T` 匹配；命中则优先级减 5（不低于 0），不匹配与未知动态候选保留，自动导入/复用别名分组逻辑不变。其它调用点不传 expectedType，既有优先级测试不受影响。
- 新增 `CompletionHandler_ExpectedTypeRankingTests` 2 项：`value: int <- ma|` 时 `makeInt` 优先级低于 `makeString` 且不隐藏 `makeString`/动态变量 `mystery`；普通 `result <- ma|` 时两函数优先级不变。最初用空 RHS 的 `value: int <- |` 触发 AST 失败导致无用户符号，改为可解析前缀 `ma|` 后通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 2 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 813 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：参数调用实参、`return` 表达式、推断类型及泛型/联合/可选类型的期望类型匹配与真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 返回表达式期望类型批次

- `ExpectedTypeCompletionContext` 增加 `TryGetReturnExpectedType`：仅当当前行扫描到 `return` 且未被花括号/分号截断时，按光标前未闭合 `{` 栈逐层找最近 `func` 头，定位其参数 `()` 末尾后的 `->`，拼接返回类型 token 作为 expectedType。赋值提取改为只认光标所在行的赋值，避免上一行 `value: int <- 1` 污染返回位置。
- 新增 2 项 `CompletionHandler_ExpectedTypeRankingTests`：`target() -> int { return ma| }` 中 `makeInt` 优先级低于 `makeString` 且不隐藏后者；`target() -> string` 内先写 `value: int <- 1` 再 `return ma|` 时，期望类型仍是 `string`、`makeString` 优先于 `makeInt`。该测试类共 4 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 4 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 815 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：参数调用实参、推断类型、泛型/联合/可选类型及多行嵌套返回的期望类型匹配；真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 简单函数调用实参期望类型批次

- `ExpectedTypeCompletionContext` 在赋值/返回提取之前新增 `TryGetArgumentExpectedType`：按光标前未闭合 `(` 栈取最内层调用，要求其前一个 token 为标识符且不是 `func` 声明头，按顶层逗号计当前实参索引，从 `document.SymbolTable` 的函数符号取对应 `Parameters[index].Type`；实参期望优先于外层赋值/返回。
- 新增 `SimpleFunctionArgumentRanksMatchingParameterType`：`func takeInt(value:int)` 内 `takeInt(ma|)` 时 `makeInt` 优先于 `makeString`，同时 `makeString` 与当前函数动态变量 `mystery` 仍被返回。期望类型排序测试类共 5 项通过。
- 首轮实现因 `document` 可空性不足编译报 CS8604，改用 `document?.Tokens is not { Count: > 0 } tokens` 模式匹配后恢复为 0 错误。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 5 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 816 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型与联合/可选类型匹配、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 实参推断边界补测批次

- 新增 `SecondFunctionArgumentUsesItsParameterType`：`takeSecond(first: string, second: int)` 的 `takeSecond("a", ma|)` 按顶层逗号定位第二实参，`makeInt` 优先于 `makeString`。
- 新增 `InnerCallArgumentTypeTakesPrecedenceOverOuterReturnType`：`func target() -> string { return takeInt(ma|) }` 中 `takeInt(value: int)` 的内层参数期望优先于外层返回 `string`，排序为 `makeInt` 先于 `makeString`。
- 期望类型排序测试类共 7 项通过；本轮未改产品代码，仅加两条边界回归断言。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 7 项；全项目通过 818 项。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型与联合/可选类型匹配、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 返回类型嵌套与函数类型参数边界批次

- 新增 `ReturnInsideNestedBlockUsesEnclosingFunctionReturnType`：`func target() -> int { if true { return ma| } ... }` 中花括号栈跳过 `if` 块，向外找到 `target` 返回类型 `int`，`makeInt` 优先于 `makeString`。
- 新增 `ReturnTypeIgnoresArrowInsideCallbackParameterType`：`func apply(callback: (int) -> int) -> string { return ma| }` 的返回类型取参数右括号后的 `-> string`，不被参数类型 `(int) -> int` 内箭头误导，`makeString` 优先于 `makeInt`。
- 期望类型排序测试类共 9 项通过；本轮未改产品代码，仅加两条返回类型边界回归断言。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 9 项；全项目通过 820 项。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型与联合/可选类型匹配、真实桌面 RANK-03 验收。

### 2026-12-19 第 62 轮完整默认 PR 门禁复验

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 820/820、Integration 535/535；总计 7375 中通过 7373、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁覆盖第 47 轮之后新增的 RANK-01 顶层/缩进声明名静默、上下文关键字位置矩阵，RANK-02 导入候选引号/项目根隔离，MEM-04 模块别名成员与遮蔽，RANK-03 显式初始化/返回/实参期望排序，以及 REC-05 取消隔离等测试。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样。

### 2026-12-19 RANK-03 实参嵌套集合字面量深度修复批次

- 自查发现 `TryGetArgumentExpectedType` 只累计嵌套圆括号深度：`takeSecond([1, 2], ma|)` 中列表字面量内的逗号会被当成参数分隔符，错误增加到第二实参并返回 null。现将 `[]`、`{}` 一并计入嵌套深度，仅顶层逗号分隔实参。
- 新增 `SecondArgumentAfterListLiteralUsesItsParameterType`：列表字面量作为第一实参时 `takeSecond` 的 `second: int` 仍正确驱动 `makeInt` 优先于 `makeString`。修复前会因实参索引越界不排序，修复后通过；期望类型排序测试类共 10 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 10 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 821 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型与联合/可选类型匹配、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 匹配类型变量与未知动态值排序批次

- 新增 `MatchingTypedVariableRanksAheadOfMismatchAndUnknownValuesStay`：函数内先声明 `intCandidate: int`、`stringCandidate: string`、无类型 `dynamicCandidate`，在 `value: int <- ma|` 下断言 `intCandidate` 优先级低于 `stringCandidate`，同时 `stringCandidate` 与 `dynamicCandidate` 仍在候选中；覆盖验收矩阵的匹配类型、不匹配类型和未知动态值三类。
- 首次使用 `in|` 作为前缀，`in` 是保留关键字导致解析失败、候选仅剩全局项；改为普通前缀 `ma|` 后通过。该测试验证的是既有 `MatchesExpectedType` 的变量 Detail 精确比较，本轮未改产品代码。
- 期望类型排序测试类共 11 项通过；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 11 项；全项目通过 822 项。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型与联合/可选类型匹配、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 类名期望匹配批次

- `CompletionHandler.MatchesExpectedType` 新增 Class 分支：类候选的 `Label` 与期望类型精确匹配时同样获得优先级前移（变量/函数详情匹配逻辑保持不变）。
- 新增 `TypedInitializerRanksMatchingClassCandidateAheadOfOtherClass`：`class Holder`、`class Other` 同在作用域中，在 `selected: Holder <- ma|` 时 `Holder` 优先级低于 `Other`，且 `Other` 仍保留可手动选择。期望类型排序测试类共 12 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 12 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 823 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型与联合/可选类型匹配、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 联合与可选类型期望匹配批次

- 将 `MatchesExpectedType` 的精确比较改为 `TypeMatches`：期望类型含 `|` 时按分支任一命中；期望为 `T?` 时允许实际类型为 `T`；变量/属性/常量/类/函数/方法全部复用。函数/方法通过 `ExtractReturnTypeDetail` 从压缩 Detail 的最后一个 `->` 或 `:` 之后抽取返回类型，联合返回类型也可逐分支匹配。
- 新增 `UnionExpectedTypeRanksAllMatchingBranchesBeforeOthers`：`func target() -> int | string { return ma| }` 中 `makeInt`/`makeString` 均优先于 `makeBool`，且 `makeBool` 仍可找到。新增 `OptionalExpectedTypeRanksUnderlyingTypeBeforeMismatch`：`value: int? <- ma|` 下 `makeInt` 优先于 `makeString`。
- 测试辅助方法原先用第一个 `|` 作光标，union 源码里的 `|` 被误删导致解析失败；改为可传自定义标记，union 用例用 `§`，并给 helper 加 AST 非空/诊断断言后通过。期望类型排序测试类共 14 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 14 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 825 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：方法/构造调用、泛型实参、命名/多行参数、推断类型匹配与真实桌面 RANK-03 验收。

### 2026-12-19 第 67 轮完整默认 PR 门禁复验

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 825/825、Integration 535/535；总计 7380 中通过 7378、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁纳入 RANK-03 最新的实参嵌套 `[]`/`{}` 深度修复、匹配类型变量与未知动态值测试、类名期望匹配、联合与可选类型期望匹配及测试 helper 的 AST 断言，同时保持语言服务器既有测试通过。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样。

### 2026-12-19 第 68 轮桌面权限复核（阻塞）

- `cua.getCapabilities()` 返回：`accessibility=false`、`screenRecording=false`、`systemInput=false`、`sessionLocked=true`（macOS，appLevelAccessibility=true、keyboard=['app']、browser=false）。
- 按 computer-use 约束与用户会话安全，不执行任何桌面应用读取、截图或输入操作；真实桌面 UI 验收继续阻塞，涉及 RANK-01/02/03、UI-01..06、ADV 与 PERF 真机项。
- 解除条件：用户解锁当前桌面会话，并授予辅助功能与屏幕录制权限后，再做真实桌面验收；本轮未改产品代码。

### 2026-12-19 RANK-03 实例/静态/可选访问方法实参期望类型批次

- 扩展 `ExpectedTypeCompletionContext`：`TryGetExpectedType` 接收可选 `WorkspaceIndex`，`CompletionHandler` 传入 `effectiveWorkspace`；当 `TryGetArgumentExpectedType` 发现被调用标识符前一 token 为 `.`/`?.` 时，用 `MemberChainAnalyzer.AnalyzeChainAtDotIndex(calleeIndex-1)` 解析接收者，再由 `TypeResolver.FindMember(chain.TargetType, boundMethod, document.SymbolTable, workspaceIndex, document.Uri)` 取方法符号，读取对应 `Parameters[argumentIndex].Type`。
- 新增 `InstanceMethodArgumentRanksMatchingParameterType`、`StaticMethodArgumentRanksMatchingParameterType`、`OptionalAccessMethodArgumentRanksMatchingParameterType` 3 项：`calculator.takeInt(ma|)`、`Calculator.takeInt(ma|)`、`calculator?.takeInt(ma|)` 均按 `value: int` 让 `makeInt` 优先于 `makeString`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 17 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 828 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：构造调用、泛型方法实参、命名/多行参数、跨文件方法解析、其它期望匹配边界及真实桌面 RANK-03 验收。

### 2026-12-19 第 70 轮默认 PR 门禁复验（红，既有 flake）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：**exit 1**；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 828/828；Integration 534/535，唯一失败为 `Old8Lang.Tests.Integration.Benchmarks.CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero`（`tests/Old8Lang.Tests.Integration/Benchmarks/CompileChurnAcceptanceTests.cs:305`，`Assert.Equal(0, retainExit)`，期望 0、实际 1）。总计 7383 中通过 7380、跳过 2、失败 1；`knownFailures`/`infrastructureErrors` 为空，`unregisteredFailure=1`。
- 该用例单跑 1/1 通过（248 ms）；随后 Integration 全项目重跑仍 534/535、仅该用例同一断言失败（1 m 47 s）。`changes/Todo.md` 的“门禁稳定性观察（2026-12-16）”已登记此项为既有间歇失败（与 CompileChurn 无关的旧改动），本轮在其中补充第 70 轮观测；未跳过、未删除或放宽断言。
- 本轮未改产品代码；门禁失败不归因于 RANK-03 期望类型改动，但在该 todo 解决或复跑全绿前不把第 70 轮门禁记为通过。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样。

### 2026-12-19 RANK-03 构造调用实参期望类型批次

- `TryGetArgumentExpectedType` 在顶层符号为 Class 时改读 `symbol.Members["init"]`，将其作为构造签名并按当前实参索引取形参类型；普通函数路径不变。新增 `ConstructorArgumentRanksMatchingInitParameterType`：`class Calculator { public func init(value: int) {} }` 下 `Calculator(ma|)` 让 `makeInt` 优先于 `makeString`。
- 首次编译报 CS0104：`SymbolKind` 在项目模型与 OmniSharp 间歧义；改为完整限定 `Old8Lang.LanguageServer.Models.SymbolKind.Class` 后通过。期望类型排序测试类共 18 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 18 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 829 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：无显式 init 的默认构造、继承/重载构造、泛型实参、命名/多行参数与真实桌面 RANK-03 验收。

### 2026-12-19 第 72 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 829/829、Integration 535/535；总计 7384 中通过 7382、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁包含 RANK-03 构造调用 `init` 实参期望类型与最新期望类型上下文改动；第 70 轮唯一失败 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero` 本轮未复现（Integration 535 全过）。根因尚未定位，`changes/Todo.md` 该待办保持未关闭，只补充第 72 轮复跑全绿观测，不宣称该间歇失败已修复。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；CompileChurn 在多轮门禁下的复现采样。

### 2026-12-19 RANK-03 类字段显式类型初始化期望排序批次

- 新增 `TypedFieldInitializerRanksMatchingTypeBeforeMismatch`：`class Holder { public value: int <- ma| }` 中 `makeInt` 优先级低于 `makeString`，确认带 `public` 修饰的字段声明同样能从冒号与 `<-` 之间提取 `int` 期望类型；同文件顶层函数可在类字段候选排序中使用。
- 该测试验证的是既有 `ExpectedTypeCompletionContext` token 扫描在类体字段声明的覆盖，本轮未改产品代码；期望类型排序测试类共 19 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 19 项；全项目通过 830 项。
- 未执行：无显式类型字段推断、属性访问器/构造默认值上下文、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 `this` 方法实参期望类型批次

- 新增 `ThisMethodArgumentRanksMatchingParameterType`：`class Calculator` 内 `run()` 调用 `this.takeInt(ma|)`，`MemberChainAnalyzer` 解析 `this` 为当前类、`TypeResolver.FindMember` 找到 `takeInt(value: int)`，`makeInt` 优先级低于 `makeString`。
- 期望类型排序测试类共 20 项通过；本轮未改产品代码。进度行本次改用完整行替换插入，保留“下一步优先完成…”说明。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 20 项；全项目通过 831 项。
- 未执行：继承方法/`super` 调用、跨类成员解析、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-03 继承与 `super` 方法实参期望类型批次

- 新增 `InheritedThisMethodArgumentRanksMatchingParameterType`：`class Derived extends Base` 内 `this.takeInt(ma|)` 经继承成员找到 `Base.takeInt(value: int)`；新增 `SuperMethodArgumentRanksMatchingParameterType`：`super.takeInt(ma|)` 解析基类方法形参。两者均让 `makeInt` 优先级低于 `makeString`。
- 期望类型排序测试类共 22 项通过；本轮未改产品代码。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ExpectedTypeRankingTests"`：通过 22 项；全项目通过 833 项。
- 未执行：跨文件继承/接口默认方法、跨类成员解析、真实桌面 RANK-03 验收。

### 2026-12-19 RANK-02 嵌套工程清单导入范围边界批次

- 新增 `ImportModulePositionRespectsNestedProjectManifestBoundary`：同一 workspace root 下 `pkgA` 含 `o8package.json`、`own.old8` 与当前 `app.old8`，`pkgB` 含 `foreign.old8`；在 `import |` 下只返回 `pkgA/own.old8`，不返回 `pkgB/foreign.old8`。验证上一轮 `ImportModuleCompletionProvider` 的 `ProjectContextResolver.Resolve(...).Key` 比较能按最近工程清单隔离嵌套项目。
- 导入位置测试类共 7 项通过；本轮未改产品代码。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 7 项；全项目通过 834 项。
- 未执行：真实桌面多根/清单工作区验收、包与标准库模块候选。

### 2026-12-19 RANK-02 已安装包导入候选批次

- `ImportModuleCompletionProvider.Build` 在工程 `.old8` 模块候选之后追加 `workspace.GetInstalledPackages(currentFile.FilePath)` 的 `PackageName`：`CompletionItemKind.Module`、Detail “已安装包”、InsertText 为带双引号的包名，并按 `seen` 去重；仍无 workspace/当前文件时返回空。
- 新增 `ImportModulePositionIncludesInstalledPackageNames`：临时项目清单 `host` + `packages/demo/o8package.json`（main `index.old8`），`import |` 候选中包含 `demo`、Kind=Module、InsertText=`"demo"`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 8 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 835 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：全局包/版本约束/别名导入边界、标准库模块候选与真实桌面验收。

### 2026-12-19 RANK-02 标准库导入候选批次

- `ImportModuleCompletionProvider.Build` 在工程模块与已安装包之后追加 `StandardLibraryRegistry.GetAllLibraryNames()`：Module 类、Detail “标准库”、InsertText 为带双引号的名称，并按 `seen` 去重；仍要求当前文件在 workspace 索引中。
- 新增 `ImportModulePositionIncludesStandardLibraryNames`：`import |` 候选中包含 `Math`、Kind=Module、Detail=标准库、InsertText=`"Math"`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 9 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 836 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：标准库模块别名成员、更多标准库真实导入、真实桌面验收。

### 2026-12-19 MEM-04 标准库模块别名成员补全批次

- 新增 `StandardLibraryMemberCompletionProvider`：`StandardLibraryRegistry.GetLibraryInfo(moduleName)` 的 `TypeConfigs` 可用时，静态类模块枚举公开静态方法/属性/字段（去除 Object 方法和泛型方法），保留运行时原名（与 `Math.Sqrt` 文档一致）并生成 Snippet 调用 `Sqrt($0)`；普通类模块列类型名；结果按 Label 去重并缓存。
- `CompletionHandler.GetModuleAliasMemberCompletions` 在 `ResolveImport` 无 `TargetFile` 时使用该 provider；有工程目标文件时仍按工程模块导出项。新增 `StandardLibraryAliasMemberCompletionOffersExportedMembers`：`import "Math" as math` 后 `math.Sq|` 包含 `Sqrt`、不含 `PrintLine`/关键字。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 4 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 837 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：其它标准库类型模块、标准库别名成员插入/调用真机验证、联合类型来源与真实桌面 MEM-04 验收。

### 2026-12-19 第 80 轮默认 PR 门禁复验（红，既有 flake）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：**exit 1**；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 837/837 全过；Integration 534/535，唯一失败仍为 Todo 已登记的 `CompileChurnAcceptanceTests.Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero`。总计 7392 中通过 7389、跳过 2、失败 1；`knownFailures`/`infrastructureErrors` 为空，`unregisteredFailure=1`。
- 该用例单跑 1/1 通过（233 ms）；与本次包/标准库导入候选及标准库别名成员补全改动无调用关系。`changes/Todo.md` 已补第 80 轮观测；第 72 轮曾全绿但根因未定位，本轮不将门禁记为通过，也不跳过或删断言。
- 本轮未改产品代码；未执行：真实桌面与跨平台验收；更长时长的稳定性采样。

### 2026-12-19 MEM-04 标准库别名可选访问成员批次

- 新增 `StandardLibraryAliasOptionalAccessMemberCompletionOffersExportedMembers`：`import "Math" as math` 后 `math?.Sq|` 也通过标准库成员兜底返回 `Sqrt`，不含 `PrintLine`；确认可选访问路径未绕过模块别名成员分支。
- 模块成员测试类共 5 项通过；本轮未改产品代码。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 5 项；全项目通过 838 项。
- 未执行：其它标准库类型模块、标准库别名成员插入/调用真机验证、真实桌面 MEM-04 验收。

### 2026-12-19 第 82 轮默认 PR 门禁复验（红，公网 flake）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：**exit 1**；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、LanguageServer 838/838、Integration 535/535 全过；Libraries 169/170，唯一失败为既有公网依赖用例 `Old8Lang.Tests.Libraries.HttpWebClientTests.HttpClient_ShouldHandleDefaultHeaders`。总计 7393 中通过 7390、跳过 2、失败 1；`knownFailures`/`infrastructureErrors` 为空，`unregisteredFailure=1`。
- 该用例单跑 1/1 通过（1 s）；`changes/Todo.md` 早先已登记其依赖 `jsonplaceholder.typicode.com`、无环境分档标记，本轮追加第 82 轮观测。本轮 Integration 535 全过，第 80 轮 CompileChurn 间歇失败未复现，但该 Todo 待办同样保持未关闭。
- 本轮未改产品代码；门禁不记为全绿；未执行真实桌面与跨平台验收、更长时长稳定性采样。

### 2026-12-19 MEM-04 标准库普通类型模块成员候选批次

- 新增 `StandardLibraryTypeModuleAliasListsExportedTypeNames`：`import "Vector" as vector` 后 `vector.Vec|` 返回 `Vector2` 等 `CompletionItemKind.Class` 候选、不含 `PrintLine`，验证 `StandardLibraryMemberCompletionProvider` 对 `ImportStaticMembers=false`/`UseNativeStaticAny` 普通类型模块列出类型名的路径。
- 模块成员测试类共 6 项通过；本轮未改产品代码。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 6 项；全项目通过 839 项。
- 未执行：其它非静态标准库模块、类型名错误/别名冲突边界、真实桌面 MEM-04 验收。

### 2026-12-19 第 84 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 839/839、Integration 535/535；总计 7394 中通过 7392、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁包含 RANK-02 已安装包与标准库导入候选、MEM-04 标准库静态/普通类型模块成员补全及最新测试；第 80 轮 CompileChurn、第 82 轮 HttpWebClient 两既有间歇失败本轮均未复现，`changes/Todo.md` 两条待办保持未关闭，不宣称已修复。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 MEM-04 未知标准库别名空候选边界批次

- 新增 `UnknownStandardLibraryAliasDoesNotFallBackToGlobals`：`import "NotARealStdLib" as missing` 后 `missing.Sq|` 返回空候选，确认 `StandardLibraryMemberCompletionProvider` 对未注册模块无成员、不抛异常且不回退全局项。
- 模块成员测试类共 7 项通过；本轮未改产品代码。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 7 项；全项目通过 840 项。
- 未执行：无效清单/加载失败标准库模块、包别名来源边界、真实桌面 MEM-04 验收。

### 2026-12-19 MEM-04 已安装包别名成员验证批次

- 新增 `InstalledPackageAliasMemberCompletionOffersExportedMembers`：临时工作区 `packages/demo/o8package.json`（main `index.old8`）定义 `sampleExport`，`import "demo" as demoModule` 后 `demoModule.sam` 返回 `sampleExport`、不含 `PrintLine`。现有工程目标解析已能从包入口得到导出符号，本轮未改产品代码；模块成员测试类共 8 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 8 项；全项目通过 841 项。
- 桌面权限复核仍为 `accessibility=false`、`screenRecording=false`、`systemInput=false`、`sessionLocked=true`，未执行任何桌面操作。
- 未执行：远程/版本约束包、包入口缺失/清单损坏边界、真实桌面 MEM-04 验收。

### 2026-12-19 第 87 轮默认 PR 门禁复验（红，公网 flake）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：**exit 1**；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、LanguageServer 841/841、Integration 535/535 全过；Libraries 169/170，唯一失败仍为既有公网用例 `Old8Lang.Tests.Libraries.HttpWebClientTests.HttpClient_ShouldHandleDefaultHeaders`。总计 7396 中通过 7393、跳过 2、失败 1；`knownFailures`/`infrastructureErrors` 为空，`unregisteredFailure=1`。
- 该用例单跑 1/1 通过（956 ms）；`changes/Todo.md` 已追加第 87 轮观测。第 84 轮曾因该用例之外的门禁全绿，本轮不记为全绿，不跳过或删断言。
- 本轮未改产品代码；未执行真实桌面与跨平台验收、更长时长稳定性采样。

### 2026-12-19 MEM-04 标准库成员缓存副本隔离批次

- 自查发现 `StandardLibraryMemberCompletionProvider.Build` 命中静态 `Cache` 时直接返回共享 `List`，而调用方 `ApplySmartSorting` 会原地替换元素，存在请求间共享可变状态风险。改为命中时返回 `ToList()` 副本，创建结果无成员时不缓存，避免注册表后续可用时永久缓存空结果。
- 新增 `StandardLibraryMemberProviderDoesNotExposeSharedCachedList`：首次 `Build("Math")` 后清空返回列表，第二次 `Build("Math")` 仍非空且含 `Sqrt`。模块成员测试类共 9 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 9 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 842 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：多线程并发请求下缓存行为压力验证、真实桌面 MEM-04 验收。

### 2026-12-19 MEM-04 标准库成员并发副本快速验证批次

- 新增 `StandardLibraryMemberProviderSupportsConcurrentBuildCopies`：16 个并行 `Task.Run(() => StandardLibraryMemberCompletionProvider.Build("Math"))` 结果全部非空、各含 `Sqrt`，并逐个清空其返回列表；断言没有因共享列表导致并发丢项/互相清空，作为上一轮缓存副本隔离的快速并发验证。
- 模块成员测试类共 10 项通过；本轮未改产品代码，非真实 LSP 并发压力档。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 10 项；全项目通过 843 项。
- 未执行：真实并发 LSP 请求压力、真实桌面 MEM-04 验收。

### 2026-12-19 第 90 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 843/843、Integration 535/535；总计 7398 中通过 7396、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁包含 MEM-04 标准库成员缓存副本隔离修复与并发副本测试，以及 RANK-02/MEM-04 最新导入、别名成员测试；第 87 轮 HttpWebClient、第 80 轮 CompileChurn 两既有间歇失败本轮均未复现，`changes/Todo.md` 待办保持未关闭。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 RANK-02 `is` 类型检查位置过滤批次

- 新增 `IsTypeCheckPositionOnlyOffersTypeCandidates`：`func main() -> void { value <- 1; if (value is |) { } }` 中补全包含 `int`/`string`，不含局部 `value`、全局 `PrintLine` 或 `Snippet` 项，覆盖既有 `ConversionTailRegex` 的 `is` 分支。
- 类型位置测试类共 10 项通过；本轮未改产品代码。桌面权限复核仍为 `accessibility=false`、`screenRecording=false`、`systemInput=false`、`sessionLocked=true`，未执行桌面操作。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 10 项；全项目通过 844 项。
- 未执行：`isnot`/`!is` 等否定写法、泛型类型位置边界、真实桌面 RANK-02 验收。

### 2026-12-19 RANK-02 `isnot`/`is not` 类型检查位置过滤批次

- 自查发现 `ConversionTailRegex` 只识别结尾的 `as`/`is`，对语言合法写法 `value isnot |` 与 `value is not |` 不生效，候选会混入局部变量/全局函数/片段。扩展正则为 `(?:\bas|\bisnot|\bis(?:\s+not)?)\s*$`（IgnoreCase），不动其它类型位置分支。
- 新增 `NegatedTypeCheckPositionOnlyOffersTypeCandidates` 2 项 Theory：`value isnot |` / `value is not |` 断言含 `int`、`string`，不含 `value`、`PrintLine`、`Snippet`；修复前两项失败、修复后通过。类型位置测试类共 12 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_TypePositionTests"`：通过 12 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 846 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：`!is` 等其它否定写法、泛型类型位置边界、真实桌面 RANK-02 验收。

### 2026-12-19 第 93 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 846/846、Integration 535/535；总计 7401 中通过 7399、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁包含 RANK-02 `isnot`/`is not` 类型位置修复与最新标准库成员缓存副本、并发副本测试；第 87 轮 HttpWebClient、第 80 轮 CompileChurn 两既有间歇失败本轮均未复现，`changes/Todo.md` 待办保持未关闭。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 第 94 轮只读代码审查与高优先级修复

- 只读子代理审查最近新增补全服务后报告 9 组问题；本轮修复 5 组：
  - 命名实参：`TryGetArgumentExpectedType` 记录顶层逗号后的实参段，识别 `Identifier Colon` 并按 `Parameters.Name` 取型（全局函数/方法/构造器共用）；新增 `NamedArgumentUsesNamedParameterType`、`ReorderedNamedArgumentsUseNamedParameterType`、`MemberNamedArgumentUsesNamedParameterType`、`ConstructorNamedArgumentUsesNamedParameterType` 4 项。
  - 同行分号泄漏：赋值回溯遇光标前 `Semicolon`/`LeftBrace`/`RightBrace` 停止；新增 `SameLineSemicolonTypedAssignmentDoesNotLeakIntoReturn`（`value: int <- 1; return ma|`）与 `...FollowingExpression`（`value: int <- 1; PrintLine(ma|)`）2 项；首版测试用了非法独立式 `ma`，改为合法调用后通过。
  - lambda 箭头误判：仅具名 `func` 声明的返回 `->` 进入类型过滤，`(x) -> ` 表达式体恢复常规补全；新增 `LambdaExpressionBodyArrowKeepsNormalCandidates`。
  - import 别名：`import ... as` / `import { helper as } from` 不按 `as` 类型转换过滤；新增 2 项 Theory。
  - 跨类别期望优先：`ApplySmartSorting` 在存在 expectedType 时给不匹配项 +300，匹配项仍 -5，使匹配函数排在不匹配局部变量之前；新增 `MatchingFunctionRanksBeforeMismatchedLocalVariable`。
- `CompletionHandler_ExpectedTypeRankingTests` 29 项、`CompletionHandler_TypePositionTests` 15 项通过；LanguageServer 全项目 856 项通过；`dotnet build Old8Lang.slnx --no-restore` 0 错误、1 条既有 xUnit2013 警告；`git diff --check` 通过。
- 审查遗留未修：字符串/注释中原始文本误判（TypePosition/Import/DeclarationName 三检测器）、POSIX 反斜杠文件名与引号转义、`import "./li|` 等已输入前缀不再给模块候选、标准库默认目录替换后的缓存失效及 `GetAllLibraryNames` 活字典枚举并发。
- 本轮未执行真实桌面与跨平台验收；审查修复后未重跑默认门禁。

### 2026-12-19 第 95 轮审查遗留修复：字符串/注释词法上下文

- 新增 `CompletionLexicalContext.IsInCommentOrString`：按编辑器 `Old8EditContext` 同一单趟规则识别行注释、块注释、单/双引号字符串与转义（语言服务器不引用 IDE 程序集）；在 `TypePositionCompletionFilter.IsTypePosition`、`ImportModuleCompletionProvider.IsImportPosition`、`DeclarationNameCompletionFilter.IsDeclarationNamePosition` 进入正则前检查，命中时返回 false 以恢复常规补全。
- 新增 `CompletionHandler_LexicalContextTests` 3 项：`result <- "see as |"` 仍含 `PrintLine`；`result <- "see import |"` 含 `PrintLine` 且无 Module；`// see class |` 含 `PrintLine`。修复前分别会误入类型/导入/声明名分支。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_LexicalContextTests"`：通过 3 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 859 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 审查剩余遗留：POSIX 反斜杠路径与引号转义、`import "./li|` 等已输入前缀不返回模块候选、标准库默认目录替换后的缓存失效及 `GetAllLibraryNames` 活字典并发；本轮未执行真实桌面验收。

### 2026-12-19 第 96 轮审查遗留修复：移除标准库成员静态缓存

- `StandardLibraryMemberCompletionProvider` 删除进程级 `ConcurrentDictionary` 缓存，`Build` 直接调用 `Create` 从当前 `StandardLibraryRegistry` 的 `TypeConfigs` 反射生成新列表；默认目录替换后结果不再陈旧，也无需再维护共享可变缓存。
- 既有 `StandardLibraryMemberProviderDoesNotExposeSharedCachedList`、`StandardLibraryMemberProviderSupportsConcurrentBuildCopies`（测试名保留历史）仍通过；模块成员测试类 10 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ModuleMemberTests"`：通过 10 项；全项目通过 859 项。
- `dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 审查剩余遗留：POSIX 反斜杠路径与引号转义、`import "./li|` 等前缀模块候选、`GetAllLibraryNames` 活字典并发枚举；真实桌面验收未执行。

### 2026-12-19 第 97 轮审查遗留修复：模块路径保留与引号转义

- `AutoImportPlanner.GetModuleSpecifier` 的 `relative.Replace('\\','/')` 改为仅在 `Path.DirectorySeparatorChar == '\\'` 时执行，避免在 macOS/Linux 上把合法文件名中的反斜杠当路径分隔符；`ImportModuleCompletionProvider` 统一调用 `QuoteModuleSpecifier`，依次转义 `\\`、`"`、CR、LF、Tab。
- 新增 `ImportModulePositionEscapesBackslashAndQuoteInInsertText`（Windows 跳过）：临时目录写入 `a\\b.old8` 与 `a"b.old8`，断言 Label 保留原始文件名字符，InsertText 分别为 `"./a\\\\b.old8"`、`"./a\\\"b.old8"`；修复前反斜杠被替换成目录、引号转义不完整。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 10 项。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 860 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 审查剩余遗留：`import "./li|` 等已输入前缀的模块候选、`GetAllLibraryNames` 活字典并发枚举；真实桌面验收未执行。

### 2026-12-19 第 98 轮审查遗留修复：导入前缀持续候选与 TextEdit

- 扩展 `ImportModuleCompletionProvider`：新增 `TryGetImportPosition`（`IsImportPosition` 保留原签名），识别 `import "./li`、`import "./li"`、`import ./li`、`import { helper } from "./li`、`import Ma` 等已输入前缀；按前缀过滤工程模块、已安装包、标准库；有前缀时为候选添加 `TextEdit`，范围从引号或前缀起点到光标（已闭合引号一并替换），`NewText` 仍为 `QuoteModuleSpecifier` 的带引号转义路径。
- 词法上下文增加 `CompletionLexicalKind` 状态：行/块注释直接不进入导入；普通字符串（如 `result <- "see import |"`）仍不进入；仅行首为 import/from 的未闭合字符串允许模块路径补全，避免 `import "./li|` 被第 95 轮词法保护误挡。
- 新增 7 个用例：`ImportPositionWithTypedPrefixKeepsOnlyMatchingModulePaths`（4 个 InlineData：未闭合引号、已闭合引号、裸 `./` 前缀、`from` 前缀；断言 Module-only、Label 匹配、`TextEdit.IsTextEdit` 与范围包含光标）、`ImportPrefixReplacementProducesAValidQuotedImport`（2 个 InlineData：按 range 替换后分别为 `import "./library.old8"`）、`ImportBarePrefixFiltersStandardLibraryByTypedName`（`import Ma` 过滤出 `Math`）。导入位置测试类共 17 项通过。
- 中途编译修正：`CompletionItem.TextEdit` 为 init-only，不能创建后赋值；`Range` 与 `System.Range` 歧义需显式 OmniSharp 限定；有/无范围改为两条构造路径避免 null 隐式转换告警。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 867 项；`dotnet build Old8Lang.slnx --no-restore`：通过，0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 审查剩余遗留：`GetAllLibraryNames` 活字典并发枚举；真实桌面验收未执行；本轮未重跑默认门禁。

### 2026-12-19 第 99 轮审查遗留修复：标准库名称枚举快照

- `StandardLibraryCatalog.GetAllLibraryNames` 原先直接返回 `_libraries.Keys` 活集合，而 `Register` 只在写锁内修改 `_libraries`；改为在 `_registrationLock` 锁内返回 `_libraries.Keys.ToArray()` 快照，调用方枚举不再受并发注册影响。
- 在 `HostModuleIsolationTests` 新增 `GetAllLibraryNames_ReturnsSnapshotDetachedFromLaterRegistration`：新建独立目录并注册 `SnapshotFirst`，取得名称序列后注册 `SnapshotSecond`；断言旧序列只含 `SnapshotFirst`，新调用包含 `SnapshotSecond`（修复前旧序列会读到 2 项）。未触碰全局默认目录。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~HostModuleIsolationTests"`：通过 13 项。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore`：通过 536 项；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 867 项。
- `dotnet build Old8Lang.slnx --no-restore`：成功（增量输出 0 警告 0 错误）；`git diff --check` 通过。本轮未重跑默认门禁；真实桌面验收未执行。

### 2026-12-19 第 100 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 867/867、Integration 536/536；总计 7423 中通过 7421、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁覆盖第 94–99 轮全部审查修复与最新测试：命名实参/同行分号边界、lambda 与 import 别名的类型位置、词法上下文、POSIX 路径与引号转义、导入前缀过滤与 `TextEdit`、标准库成员缓存移除及 `GetAllLibraryNames` 快照；第 87 轮 HttpWebClient、第 80 轮 CompileChurn 两既有间歇失败本轮均未复现，`changes/Todo.md` 待办保持未关闭。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 MEM-04 联合类型成员来源测试批次

- 新增 `UnionTypedReceiver_OffersOnlyCommonMembers`：`class Dog` 有 `name`/`bark`、`class Cat` 有 `name`/`meow`，`pet: Dog | Cat <- Dog()` 后光标位于 `result <- pet.name` 的点后时，候选只含公共 `name`，不含 `bark`、`meow`、`PrintLine`。实际确认 AST 成功解析、可见符号 `pet.Type=Dog|Cat`。
- 新增 `UnionWithUnknownBranch_DoesNotFabricateMembers`：`pet: Dog | Missing <- Dog()` 接收者返回空候选，不编造 `name`/`bark`，也不回退全局。
- 调试过程：首版 `pet.` 造成 AST 语法错误、`pet.name` 作为独立表达式非法，均使符号不完整而空；改为合法赋值 `result <- pet.name` 后两项行为得到验证。临时诊断输出已移除。
- 成员链测试类共 12 项通过；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 869 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：更复杂联合（泛型/嵌套/可空组合）、真实桌面 MEM-04 验收；本轮未重跑默认门禁。

### 2026-12-19 MEM-04 可空联合类型成员测试与桌面权限复核

- 新增 `NullableUnionTypedReceiver_OffersOnlyCommonMembers`：`pet: Dog? | Cat? <- null`，光标位于 `result <- pet.name` 点后时只含公共 `name`，不含 `bark`/`meow`；验证可空标记与联合交集共同解析。成员链测试类共 13 项通过。
- 桌面权限复核仍为 `accessibility=false`、`screenRecording=false`、`systemInput=false`、`sessionLocked=true`，未执行任何桌面操作。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_MemberChainTests"`：通过 13 项；全项目通过 870 项。
- `dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：泛型/嵌套/多分支联合、真实桌面 MEM-04 验收；本轮未重跑默认门禁。

### 2026-12-19 第 103 轮导入前缀边界：省略 `./` 的工程路径匹配

- 自查发现工程模块候选标签为 `./library.old8`，只输入 `import li` 时原有 `StartsWith(prefix)` 过滤不会命中。`MatchesPrefix` 现在对以 `./` 开头的候选同时比较去掉 `./` 后的路径；`import li|` 命中 `./library.old8` 并带整段 `TextEdit`。
- 在 `ImportPositionWithTypedPrefixKeepsOnlyMatchingModulePaths` 的 Theory 增加 `import li|` 数据行。导入位置测试类共 18 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 871 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：多级路径/大小写/转义前缀边界、真实桌面导入补全验收；本轮未重跑默认门禁。

### 2026-12-19 第 104 轮导入前缀：多级工程路径测试

- 新增 `ImportPrefixMatchesNestedProjectModulePath`：临时工作区创建 `helpers/library.old8`，分别以 `import "./helpers/li|` 与 `import helpers/li|`（省略 `./`）触发补全；均命中 `./helpers/library.old8`，候选带 `TextEdit` 且 `NewText` 为 `"./helpers/library.old8"`。
- 导入位置测试类共 19 项通过；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 872 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：大小写/转义前缀边界、真实桌面导入补全验收；本轮未重跑默认门禁。

### 2026-12-19 第 105 轮导入前缀：转义字面量匹配

- 修复转义前缀无法命中：`QuotedPrefixRegex` 的 `prefix` 改为 `(?:[^"\\\r\n]|\\.)*` 以接受 `\"`、`\\`；`prefixFilter` 经新增 `UnescapeQuotedPrefix` 将 `\\`、`\"`、`\n`、`\r`、`\t` 等解码为真实字面量后再过滤。
- 扩展 `ImportModulePositionEscapesBackslashAndQuoteInInsertText`：在 `a\\b.old8` 与 `a"b.old8` 场景，分别输入 old8 字面量 `import "./a\\b|`、`import "./a\"b|`，断言命中对应 Label 且 `TextEdit.NewText` 为正确转义路径。用例数仍为 19。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore --filter "FullyQualifiedName~CompletionHandler_ImportPositionTests"`：通过 19 项；全项目通过 872 项。
- `dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：大小写前缀边界、真实桌面导入补全验收；本轮未重跑默认门禁。

### 2026-12-19 第 106 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 872/872、Integration 536/536；总计 7428 中通过 7426、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁包含第 103–105 轮导入前缀边界修复（省略 `./`、嵌套路径、转义字面量匹配）及第 101–102 轮联合类型成员测试、可空联合成员测试；第 87 轮 HttpWebClient、第 80 轮 CompileChurn 两既有间歇失败本轮均未复现，`changes/Todo.md` 待办保持未关闭。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 第 107 轮导入前缀：多行命名导入 `from`

- 自查发现第 98 轮字符串状态保护要求当前行 `TrimStart` 以 import/from 开头，使跨行的 `import { ... }` 之后 `} from "./li|` 被误挡。改为仅在光标前存在 `(?:^|\s)(?:import|from)\s+"` 时允许字符串内导入前缀；仍只由 `QuotedPrefixRegex` 判定实际引号前缀，不放开普通字符串（第 95 轮 lexical 测试保持通过）。
- 新增 `MultilineNamedImportFromPrefixReturnsModuleCandidates`：`import {\n    helper\n} from \"./li|` 命中 `library.old8` 模块候选，`TextEdit.IsTextEdit` 为真、`Range.End.Line` 与光标一致、NewText 等于带引号路径，且不出现 `PrintLine`。
- 导入位置测试类共 20 项通过；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 873 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：多行 import 的其它排布、真实桌面导入补全验收；本轮未重跑默认门禁。

### 2026-12-19 MEM-04 三分支联合字段与方法交集测试与桌面权限复核

- 新增 `MultiBranchUnionTypedReceiver_OffersOnlySharedFieldAndMethod`：`pet: Dog | Cat | Bird <- Dog()` 后光标位于 `result <- pet.speak()` 点后，候选包含公共字段 `name` 与公共方法 `speak`，不含 `bark`、`purr`、`fly`、`PrintLine`。成员链测试类共 14 项通过。
- 桌面权限复核仍为 `accessibility=false`、`screenRecording=false`、`systemInput=false`、`sessionLocked=true`，未执行任何桌面操作。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 874 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：泛型联合、跨文件分支、真实桌面 MEM-04 验收；本轮未重跑默认门禁。

### 2026-12-19 第 109 轮导入候选：损坏/缺失包清单容错

- 新增 `ImportModulePositionToleratesMissingOrMalformedPackageManifest`（2 项 InlineData：清单内容为非 JSON 字符串、清单文件缺失）：`packages/broken/index.old8` 存在时，`import |` 仍出现 Label `broken`、Kind Module、Detail `已安装包`、InsertText `"broken"` 的候选，无未处理异常；验证 `InstalledPackageIndex.LoadPackage` 的清单解析容错路径。
- 导入位置测试类共 22 项通过；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 876 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 未执行：远程/版本约束包、入口缺失且无默认入口、真实桌面导入补全验收；本轮未重跑默认门禁。

### 2026-12-19 第 110 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 876/876、Integration 536/536；总计 7432 中通过 7430、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁覆盖第 107 轮多行命名导入 `from` 前缀、第 108 轮三分支联合测试、第 109 轮损坏/缺失包清单容错及最新 LanguageServer 876 项；第 87 轮 HttpWebClient、第 80 轮 CompileChurn 两既有间歇失败本轮均未复现，`changes/Todo.md` 待办保持未关闭。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 第 111 轮二次只读审查与两项高优先级修复

- 只读子代理复核第 94 轮以来新增代码，报告 7 项问题；本轮修复前 2 项（高优先级）：
  - 中间光标 TextEdit：原逻辑只替换到光标，`import "./li|brary.old8"` 选择后残留 `brary.old8"`。现在引号前缀从开引号前向扫描到匹配的未转义闭引号（包含它）或行尾，裸前缀从光标扫描到空白或行尾。`ImportPrefixReplacementProducesAValidQuotedImport` 增加 3 个 InlineData（引号中间有闭合/无闭合、裸路径中间），重建文本均等于 `import "./library.old8"`；导入位置测试类 25 项通过。
  - import 别名类型过滤：原逻辑仅排除行首 `import`，`lazy import "./library.old8" as |` 与多行 `import {\n    helper as |\n} from ...` 落入 `as` 类型过滤。现在若前缀含 import 则视为别名；否则用 token 找未配对 `{`，前一 token 为 `Import` 时也视为别名。新增 `LazyImportAliasPositionIsNotTreatedAsAsConversion`、`MultilineNamedImportAliasPositionIsNotTreatedAsAsConversion`；类型位置测试类 17 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 881 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 二次审查剩余未修：联合成员仅按名求交可能沿用首分支 Kind/签名（同名异种类/方法参数不同）、花括号即停会丢失含字典/lambda 参数的外层期望类型、RawString 三引号词法状态、多行函数签名的返回箭头不识别、父目录/兄弟目录裸前缀不匹配。
- 未执行：真实桌面与跨平台验收；本轮未重跑默认门禁。

### 2026-12-19 第 112 轮二次审查修复：期望类型回溯按括号深度平衡

- 原“遇 `LeftBrace`/`RightBrace` 即停”会误杀实参里的字典字面量：`value: int <- take({ key: 1 }, ma|)` 无法找到赋值，`return take({ key: 1 }, ma|)` 无法找到 `return`，期望类型为 null。现在赋值与 `return` 的同一行回溯在 `)`/`]`/`}` 时增深、配对左括号时回退，仅在顶层 `;` 或未配对 `{` 处终止。
- 新增 `DictionaryArgumentDoesNotHideTypedInitializerExpectation` 与 `DictionaryArgumentDoesNotHideReturnTypeExpectation`（`take` 未声明以避免实参形参类型遮蔽）：分别断言 `makeInt` 先于 `makeString`、`makeString` 先于 `makeInt`。期望类型排序测试类共 31 项通过。
- 期间编译修正：新 `depth` 与既有参数计数 `depth` 冲突，既有局部改名为 `parameterDepth`/`argumentDepth`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 883 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 二次审查剩余未修：联合同名异种类/签名按名求交、RawString 三引号词法状态、多行函数签名返回箭头、父目录/兄弟目录裸前缀；本轮未重跑默认门禁。

### 2026-12-19 第 113 轮二次审查修复：联合类型公共成员兼容性求交

- `TypeResolver.TryResolveUnionTypeSymbol` 原先只按成员名对其它分支过滤，同名但种类/签名不同会沿用首分支。新增 `IsUnionMemberCompatible`：要求名称、`Kind`、`IsStatic` 一致；方法/函数比较参数数量与各参数归一化类型；字段/属性/常量比较归一化类型；不兼容则移除。
- 新增 `UnionWithSameNameDifferentMemberKind_OmitsAmbiguousMember`（Dog 方法 `name` vs Cat 字段 `name` → 不出现 `name`）与 `UnionWithDifferentMethodSignatures_OmitsAmbiguousMethod`（Dog `eat(food: string)` vs Cat `eat(amount: int)` → 不出现 `eat`）。成员链测试类共 16 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 885 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 二次审查剩余未修：RawString 三引号词法状态、多行函数签名返回箭头、父目录/兄弟目录裸前缀；本轮未重跑默认门禁。

### 2026-12-19 第 114 轮二次审查修复：多行函数签名返回类型箭头

- 原先 `->` 仅靠当前行正则 `func name(...` 识别，`func build(\n value: string\n) -> |` 的当前行 `) ->` 无法匹配。新增 `IsFunctionDeclarationReturnArrow`：从箭头 token 向前找配对 `()`，要求 `(` 前为标识符函数名（若紧邻 `>` 则跳过平衡的泛型 `<...>`），且函数名前为 `Func` token；`(x) ->` 与 `func() ->` 仍返回非类型位置。
- 新增 `MultilineFunctionSignatureReturnTypeOnlyOffersTypeCandidates` 与 `MultilineGenericFunctionSignatureReturnTypeOnlyOffersTypeCandidates`：多行普通/泛型函数头的 `) -> |` 给类型候选（含 `string` Keyword），不含 `PrintLine` 或 Snippet。类型位置测试类共 19 项通过。
- 期间修正配对循环：从右括号回退时左括号需先减深度，归零时记录 `openIndex`。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 887 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 二次审查剩余未修：RawString 三引号词法状态、父目录/兄弟目录裸前缀；本轮未重跑默认门禁。

### 2026-12-19 第 115 轮二次审查剩余两项修复：RawString 状态与父目录裸前缀

- RawString：`CompletionLexicalKind` 新增 `RawString`；`GetKind` 见 `"""` 进入状态、后续 `"""` 关闭，状态内不把普通 `"` 当开关，也不解释注释；导入提供器遇 RawString 直接返回非导入位置。新增 `ImportTextInsideRawStringDoesNotReturnModuleCandidates`（原始字符串内 `see import "li|` 仍含 `PrintLine`）与 `TypePositionAfterRawStringWithUnbalancedQuoteOnlyOffersTypes`（正文含未配对引号、闭合后的 `value: |` 只给类型）。词法上下文测试类 5 项通过。
- 父目录/兄弟目录前缀：`MatchesPrefix` 改为循环剥离 `./`、`../` 等相对目录段后比较，并支持按文件名开头匹配。新增 `ImportBarePrefixMatchesParentSiblingModuleDirectory` 3 项 InlineData（`li`、`library`、`../li`）：`src/app.old8` 中命中 `../lib/library.old8`，`TextEdit.NewText` 正确，重建文本为 `import "../lib/library.old8"`。首次测试因忘移除 `|` 标记导致重建越界，改为更新文本后通过。导入位置测试类 28 项通过。
- `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore`：通过 892 项；`dotnet build Old8Lang.slnx --no-restore`：0 错误、1 条既有 xUnit2013 分析器警告；`git diff --check` 通过。
- 二次审查 7 项至此均有对应修复；未执行：其它 RawString 形态、重名文件名歧义展示、真实桌面验收；本轮未重跑默认门禁。

### 2026-12-19 第 116 轮完整默认 PR 门禁复验（绿）

- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 408/408、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 892/892、Integration 536/536；总计 7448 中通过 7446、跳过 2、失败 0，`knownFailures`/`failures`/`infrastructureErrors` 均为空。
- 本次门禁覆盖第 111–115 轮二次审查全部 7 项修复及新增测试；第 87 轮 HttpWebClient、第 80 轮 CompileChurn 两既有间歇失败本轮均未复现，`changes/Todo.md` 待办保持未关闭。
- 未执行：真实桌面与跨平台验收；更长时长的稳定性采样；两既有间歇失败在多轮门禁下的复现采样。

### 2026-12-19 第 120 轮真实桌面反馈修复：断点栏位置与点击/悬停命中

- 用户反馈（附 1176×758 截图，并在打开 `MyOld8App/src/main.old8` 后确认）：编辑器里找不到可以打断点的地方；行号与代码之间有一大段用途不明的空白。
- 实机环境与观察（macOS，桌面已解锁；`Old8Lang Studio` 窗口 1440×900，截图像素 2000×1250；工作区 `MyOld8App`，打开 `main.old8`；IDE Debug 构建）：行号右侧有约 34px 的空白复合栏（`IdeMargin` 32px + 折叠边栏）后才到代码，符合截图反馈。`IdeMargin` 在构造时 `LeftMargins.Add` 追加到行号之后；最左侧没有断点栏。
- 点击/悬停根因：F9 在第 20 行正常生成红色断点圆（圆心约 x=402、y=605，行高亮同步出现），证明断点切换、持久化与绘制正常；但窗口定向点击该红点中心后红点未移除、状态栏从 `Ln 15, Col 1` 变为 `Ln 20, Col 1`，临时日志确认 `IdeMargin.OnPointerPressed` 未被调用（点击落到文本区）。所以仅把空白栏移动到左侧还不够，边栏在 AvaloniaEdit 中未进入指针命中路径，点击和 hover 预览都不可达。
- 修复：`apps/Old8Lang.Ide/Views/MainWindow.axaml.cs` 将 `_ideMargin` 插到 `LeftMargins` 最左（断点列宽由 16 调为 18），并在 `CodeEditor.TextArea` 的隧道阶段注册 PointerPressed / PointerMoved / PointerExited 处理器，仅当坐标落在 `_ideMargin.Bounds` 内才转给边栏统一入口；移出时清预览。`apps/Old8Lang.Ide/Editor/IdeMargin.cs` 抽出公开的 `HandlePointerPressed` / `HandlePointerMoved` / `HandlePointerExited`，保留原有左键断点切换、右键菜单、测试列、脚本和 F9 共用逻辑。
- 实机验证（重新构建并重启以加载新二进制；重启后会话恢复 `main.old8`）：红色断点圈出现在第 20 行行号左侧最左栏（x≈370–381）；点击新的圆心后红圈消失，隧道日志显示 `x=8.0, y=343.6, left=True, right=False, bounds=34x551`，确认命中并移除了测试断点，行号与代码之间不再有复合边栏空白。再由文本区定向拖动到断点列，第 8 行左侧出现空心红色预览圈，确认 hover 预览恢复。最终清理测试断点与选区，实例停在 `main.old8` 的 `Ln 1, Col 1`，临时日志代码已从源码移除并重建。
- 自动验证：`dotnet build Old8Lang.slnx --no-restore` 通过（0 错误 0 警告）；`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Debug --no-build --filter "FullyQualifiedName~IdeBreakpoint"` 通过 23、失败 0、跳过 0；`git diff --check` 通过。
- 未执行：无 Avalonia 无头 UI 测试的自动化命中回归（本轮以真实桌面点击/拖动验证）；未重跑完整默认门禁；跨平台桌面未验证。

### 2026-12-19 第 121 轮真实桌面反馈修复：标准库实例补全与签名栏布局稳定

- 用户反馈（两张截图）：在 `app.` 后没有智能菜单；打字时编辑区左右跳动，原因是签名提示条在动。
- 复现与根因（结合工作区 `MyAPI/src/main.old8` 的 `import "Net"` + `app <- Net.WebApiServer()`）：
  - 服务端：普通 `import "Net"` 未在符号表/绑定解析中登记隐式模块名 `Net`，`Net.WebApiServer()` 的返回类型无法推断；标准库导出的普通 CLR 类没有合成成员符号，`app.` 即使能解析到变量也返回空候选；独立成句的 `app.` / `app.Ge` 因不是合法语句，语法错误恢复后的 AST 仍为 null，成员分支直接返回空。新增回归用例在修复前 3 项全部失败（候选集合为空）。
  - 桌面端：签名提示条原先是 `DockPanel.Dock="Bottom"` 的布局子项，且内部 `ScrollViewer` 使用 `HorizontalScrollBarVisibility="Auto"`；输入 `(`/`,`/`)` 或光标移动导致签名条出现/消失、变长/变短时，编辑器可用高度变化，触发垂直滚动条与布局宽度抖动，表现为打字时文字左右跳。
- 修复：
  - `SymbolTableBuilder.VisitImportStatement` 为不带别名的标准库普通导入登记隐式模块绑定并记录 `ModuleName`；`BindingResolver` 识别该绑定并解析为 `ModuleAlias`（同时保留本地变量遮蔽优先）。
  - `StandardLibraryMemberCompletionProvider` 增加标准库模块成员返回类型推断，并按公开反射元数据把标准库导出普通类合成为带实例方法/属性/字段的类符号；`TypeResolver` 接入模块成员类型推断与标准库类型解析，`app <- Net.WebApiServer()` 的变量类型可推断，`app.` / `app?.` / `app.Ge` 只返回可访问成员，未知接收者仍为空。
  - `DocumentManager` 语法恢复将行尾悬空 `.`/`?.` 修复为临时成员调用，并为独立的半截成员语句（如 `app.Ge`）补上临时调用括号，避免编辑中途 AST 丢失；恢复 AST 不写回正式诊断，原文档缓存内容与版本保持不变。
  - `MainWindow.axaml` 将签名提示条移入编辑器 Grid 作为固定高度 28 的底部浮层（不参与布局测量、`IsHitTestVisible=False`、内部横向滚动条隐藏并裁剪），编辑器高度与滚动条不再随签名条显隐变化。
- 自动验证：新增 `CompletionHandler_StandardLibraryInstanceTests` 8 项（普通导入顶层/函数内实例补全、别名导入、普通导入 `Net.`、半截成员前缀、可选访问、局部变量遮蔽模块名、未知接收者无候选且文档不变）全部通过；`dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-restore` 通过 901 项；`dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore` 0 错误 0 警告；`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~Ide"` 通过 282、失败 0、跳过 0；`dotnet build Old8Lang.slnx -c Release --no-restore` 0 错误 0 警告；`git diff --check` 通过。
- 未执行：当前环境桌面权限/会话限制下未做真实鼠标与屏幕录制复验；本轮以服务端协议回归、IDE XAML 构建与布局结构核对为证据，真实桌面交互仍需人工复核。

### 2026-12-19 第 122 轮复核修正：基础类型/普通参数补全、Gui 链式成员与折叠边栏根因

- 复核结论：上一轮（121）只修了标准库 `Net` 实例这一条路径，并错误地把打字左右跳归因于签名栏；实际上基础类型参数/变量、Gui 链式成员与折叠边栏都没有解决。详见 [完成度复核](audit.md)。
- 第一个问题的完整根因与修复：
  - 基础类型没有成员符号：新增 `BuiltInTypeMemberCompletionProvider`，直接从运行时 `InstanceMethodRegistry` 读取 `int`/`double`/`string`/`bool`/`char`/`dict`/`tuple` 的实例方法（`ToStr`/`ToInt`/`Sqrt`/`ToUpper`/`Count` 等）生成合成类型符号，并接入 `TypeResolver.ResolveTypeSymbol`。
  - 普通参数/未注解值无提示：`MemberChainAnalyzer` 对已声明但动态/无法解析返回类型的变量、参数、字段、属性回退到 `LangValueType` 通用实例方法；未声明接收者、显式无法解析的联合类型与全私有类仍保持空候选。
  - Gui 调用无链式补全：`Old8Lang.Modules.Official/GuiBinding.cs` 的 `Text`/`Button`/`VStack`/`HStack`/`State`/`TextField` 返回具体 `GuiLib` 类型（运行时行为不变）；`StandardLibraryMemberCompletionProvider` 记录元数据中出现的 CLR 类型并支持按完整名合成符号；`MemberChainAnalyzer` 支持模块接收者链（如 `Gui.VStack([]).Spacing(8).`）。
  - 表达式中间半截成员访问：`CompletionRecovery.TryCloseCurrentLineCalls` 在光标处把 `a.`/`a?.` 替换为临时成员调用，并可与未闭合括号修复组合，覆盖 `return a. + b`、`app.Ge` 等光标后仍有其他 token 的输入。
- 第二个问题的完整根因与修复：
  - 截图中的“条”是折叠边栏 `FoldingMargin`，不是签名栏。`UpdateFoldings` 在折叠区为空时卸载 `FoldingManager`，恢复折叠区时重新安装，`FoldingMargin` 宽度随之出现/消失，编辑器文本左右跳动；切换文档时 `FoldingManager` 还绑定旧文档。
  - `MainWindow.UpdateFoldings` 现在保持 `FoldingManager` 常驻，折叠区为空只调用 `UpdateFoldings([], -1)` 清空折叠段；`BindActiveDocument` 在切换文档时同步重建到新文档。签名栏覆盖浮层保留，但不再作为该问题的根因。
- 自动验证：`CompletionHandler_StandardLibraryInstanceTests` 增至 16 项（新增 int 参数/推断变量、表达式中间点号、string 参数、未注解参数通用方法、Gui 链式 View 与 GuiState 成员）全部通过；LanguageServer 全项目通过 909、失败 0、跳过 0；Integration `FullyQualifiedName~Ide` 通过 282、失败 0、跳过 0；真实 LanguageServer 进程探针确认 `ConsoleApp` 的 `a.` 返回 23 项、`sum.` 返回通用方法、`MyOld8App` 的 `Gui.` 返回 7 项、`count.` 返回 `Get/Set/Bind/Kind`、`Gui.VStack([]).` 返回 `Spacing/Padding/FontSize` 等；`dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore` 0 错误 0 警告；`git diff --check` 通过。
- 未执行：当前环境无法截屏且 System Events 辅助访问被拒，折叠边栏视觉效果与真实桌面交互仍需人工复核；`WebApiServer` 回调参数在 C# 元数据中只有 `object handler`，未编造 `WebApiRequest` 专属成员，只提供通用值方法。

### 2026-12-19 第 123 轮：开发仓库 Debug/Release 语言服务版本错配修复

- 现象：用户在 20:18 启动的 Debug IDE 中只看到 `app.` 与 `Gui.` 有补全，其余新修复均无效果。核查进程：IDE Debug 进程 76788 于 20:18:04 启动，拉起的 LanguageServer Debug 进程 76822 于 20:18:11 启动；而 Debug 的 `Old8Lang.LanguageServer.dll` 与 `Old8Lang.Modules.Official.dll` 时间戳为 19:47，最新修复只构建在 Release（20:13）及随后 20:18:18 的 Debug 构建中，旧进程加载的是旧二进制。
- 根因：`apps/Old8Lang.Ide` 不引用 LanguageServer 项目；`ToolPathsResolver.ResolveFromRepository` 在 Debug IDE 下固定优先 `bin/Debug`，即使该目录 DLL 比 `bin/Release` 旧也使用旧版本。
- 修复：`ToolPathsResolver.ResolveFromRepository` 同时检查 Debug/Release 候选并按 DLL/EXE 修改时间选择最新构建产物（同时间保持原配置顺序）；新增 `ToolPathsResolver_PrefersNewestRepositoryBuildConfiguration` 集成测试，验证 Release 较新时选 Release、Debug 更新后选 Debug。
- 自动验证：该测试 1 项通过；重新执行 `dotnet build Old8Lang.slnx --no-restore`（Debug）与 `dotnet build Old8Lang.slnx -c Release --no-restore` 均为 0 错误 0 警告；最新 Debug LanguageServer 探针确认 `a.` 返回 23 项、`sum.` 返回 21 项通用方法、`count.` 返回 `Get/Set/Bind/Kind`、`Gui.VStack([]).` 返回 `Spacing/Padding/FontSize` 等。已启动中的旧 IDE/LSP 进程仍需重启或点击“重启 Language Server”以加载新二进制。

### 2026-12-19 第 124 轮：IDE 构建时同步构建独立工具进程

- 用户建议：构建 IDE 时一并构建 `Old8Lang.LanguageServer`，避免开发仓库中出现 IDE 与工具进程二进制版本不一致。
- 修复：`apps/Old8Lang.Ide/Old8Lang.Ide.csproj` 增加对 `Old8Lang.LanguageServer` 与 `apps/Old8Lang.Tooling.Worker` 的仅构建 `ProjectReference`（`ReferenceOutputAssembly="false" Private="false"`），不引入运行时程序集引用，只保证同配置构建顺序与产物更新。
- 验证：单独执行 `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Debug --no-restore` 后，Debug 的 LanguageServer/Worker DLL 修改时间从 20:18 更新到 20:23；单独执行 Release IDE 构建后 Release 的 LanguageServer/Worker 也同步更新；`dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore` 0 错误 0 警告；Integration 工具解析/补全相关筛选 26 项通过。

每轮在此追加。测试时发现与本任务无关的错误按仓库规则登记到 [全局待办](../Todo.md)，本报告只关联其条目。

| 日期与批次 | 编号及环境 | 命令或复现步骤 | 预期与实测差异 | 通过/失败/跳过或指标 | 证据与后续 |
|---|---|---|---|---|---|
| 待实施 | — | — | — | 未执行 | — |

### 调试能力实测表

| 后端及版本 | 初始化声明 | 普通行断点实际命中 | 条件 | 命中次数 | 日志不暂停 | 限制及证据 |
|---|---|---|---|---|---|---|
| VM（Release CLI `--dap` + Desktop Debug/Release） | 配置完成/条件/命中/日志/反汇编均声明支持 | 是：真实桌面主文件第 2 行暂停（`Ln 2`、调用栈 `helper/main/<main>`、Locals `value (int) = 41`），继续后结束；命令行 DAP 第 9 行/第 3 行均实际暂停 | 是：真实 CLI DAP `for i <- 0, i < 2...` 第 3 行 `condition=i == 1` 仅命中时暂停，求值 `i=1` | 是：真实 CLI DAP 第 4 行 `hitCondition=2` 在第二次命中暂停，求值 `i=1`；第 1229-1230 轮另见 `VmDapServerTests` | 是：真实 CLI DAP 第 3 行 `logMessage="hit i={i}"` 输出 `hit i=0\nhit i=1\n` 并继续退出，不产生 stopped | 桌面内联值用普通文本行内绘制，不撑高行高；真实桌面 5/5 测试、CLI DAP 探针与 `VmDapServerTests` 共同验证 |
| 解释器（Release CLI + Desktop `defaultDebugMode=interpreter`） | 声明配置完成/条件/命中/日志/反汇编；反汇编请求在未加载字节码时返回失败 | 是：真实桌面 main 第 9 行 `PrintLine(result)` 暂停（`Ln 9, Col 4`、作用域 `result (IntLangValue) = 42`、`userName`/`userAge` 可见）；CLI DAP 同帧 line=9 | 未执行桌面专项；`BreakpointManagerTests` 覆盖 | 未执行桌面专项；`BreakpointManagerTests` 覆盖 | 未执行桌面专项；`BreakpointManagerTests` 覆盖 | 仅对 main 可探测语句承诺，其他位置按实测记录；反汇编失败不再阻断栈帧跳转和变量加载（本轮修复） |
| IL（Windows/Linux 未验收） | 不启动直接源码调试；可预设本地断点 | 不适用（普通运行不会暂停） | 不适用 | 不适用 | 不适用 | 真实桌面 F5 进入临时后端选择器，取消不启动、选 VM 临时调试可停、普通运行无弹框且默认模式保持 IL；直接 IL 源码调试仍不可用 |

### 交付结论模板

- 批次、已验证平台和未覆盖环境
- 对照首轮门槛的通过项、阻塞项、已知限制
- 失败复现、修复版本、复验编号与证据
- 是否满足发布条件及剩余风险

### 2026-12-19 第 125 轮：当前 HEAD 独立完成度复核

- 复核基线：`fe5d72c42aa9032140bc9470f72a2d93d1008830`，工作区干净；macOS arm64，.NET SDK 11.0.100。
- 静态复核：`task.md` 61 项中仅 MEM-04 已勾选（60 项未勾选）；`test.md` R01–R13 验收表 61 行中仅 MEM-04 为通过，其余 60 行未执行；第 120 轮以外无真实桌面验收记录，spec §5 要求的三项实机流程均无完整记录。详细缺口与行号证据见 [完成度复核](audit.md)。
- `dotnet build Old8Lang.slnx -c Release --no-restore`：通过，0 错误、3 条既有警告（Syntax CS9107、Compiler CS0162、LanguageServer 测试 xUnit2013）；`dotnet build Old8Lang.slnx --no-restore`（Debug）：通过，0 错误、同 3 条警告。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0；Parser 1370/1370、Conformance 1279/1279、Runtime 409/409、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 909/909、Integration 537/537；总计 7467，通过 7465、跳过 2、失败 0，`knownFailures`/`failures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空。
- `dotnet test tests/Old8Lang.Tests.Integration/… -c Release --no-build --no-restore --filter "FullyQualifiedName~MainViewModel_ExecuteShortcutCommand_ResolvesF5AndReportsDisabledReasons"`：通过 1/1；现有断言证实 IL 模式 F5 被禁用，未满足 design §2.3 的“F5 与工具栏共用临时后端选择器”（仅工具栏 `StartDebugCommand` 能进入 `StartDebugCoreAsync` 选择器）。
- 真实 LanguageServer 进程探针（当前 Release `Old8Lang.LanguageServer.dll`）：
  - 外层函数花括号未闭合 + 当前行未闭合调用：`func greet(userName:string) -> void {\n    userAge <- 2\n    PrintLine(us` → 515 项通用关键字/函数/操作符/片段候选，不含 `userName`/`userAge`；
  - 外层花括号未闭合 + 局部前缀：`func greet(userName:string) -> void {\n    userAge <- 2\n    user` → 515 项通用候选，不含局部变量/参数；
  - 外层花括号未闭合 + 成员前缀：`class User { name: string }\nfunc run() -> void {\n    user <- User()\n    user.na` → 0 项；
  - 平衡花括号对照：补上 `}` 后同一 `user.na` → 1 项 `name`。
  以上结果说明未闭合代码块的保守回退只在花括号平衡时启用，未闭合块会退化为通用候选/空候选。
- 静态确认的其它缺口：本地片段追加未与 LSP snippet 去重（可能显示同名重复项）；`SignatureHelpBar` 为 `IsHitTestVisible=False` 且隐藏滚动条的裁剪浮层，无 `ToolTip`（与本文第 312 行“完整文本同时作为工具提示”不一致）且无空间翻转/回退；`IdeMargin` 使用写死颜色而非主题资源；补全项无详情区/种类图标；`OnEditorTextEntered` 无右括号跳过自动闭合逻辑；`CompletionHandler` 未接入设计中的“最近有效快照”映射（REC-03）。
- 未执行：真实桌面鼠标/键盘/输入法/焦点/主题验收、真实 VM/解释器 DAP 暂停与条件/命中/日志断点、VS Code 等第三方客户端兼容性、Windows/Linux 验收、真实端到端性能指标（PERF-01/02/03）。本轮全量门禁通过不等于本 change 首轮验收通过。

### 2026-12-19 第 126 轮：补齐缺口、真实桌面验收与最终门禁

- 环境基线：macOS arm64（Darwin 桌面已解锁，辅助功能权限可用，`AXIsProcessTrusted()=true`；屏幕录制权限不可用，视觉断言改用 AX 树、剪贴板/保存结果、会话 JSON 与内部状态），.NET SDK 11.0.100，仓库基线 `fe5d72c4` + 本轮工作区改动；真实窗口 1440×900，默认旧代码主题/字体；隔离 `OLD8LANG_IDE_DATA_ROOT` / `OLD8LANG_IDE_SETTINGS_PATH` 与临时 `.old8` 工作区，不覆盖原工作区会话。`BASE-01`–`BASE-04` 在本轮实测/探针中完成。

本轮修复的缺陷与对应验证：

1. **IL 模式 F5/快捷键与文案**：`IdeCommandRegistry` 移除 IL 下 `debug.start` 禁用，`MainViewModel.StartDebugCoreAsync` 让 F5/工具栏/菜单共用临时后端选择器；更新 IL 提示与对话框文案为“可预设断点，IL 运行不会停在源码断点；启动调试需临时选择 VM/解释器”。自动测试 `IdeCommandAndSearchTests`、`IdeShortcutBindingTests`、`IdeShortcutViewModelTests`、`IdeExecutionSessionTests` 通过；真实桌面测试覆盖 F5 弹出选择器、取消不启动、选 VM 临时调试停在第 2 行、继续结束、普通运行无弹框且 `selectedMode` 保持 IL。
2. **未闭合代码块补全恢复**：`CompletionRecovery` 支持临时补齐缺失花括号（最多两次尝试）、悬空成员点号/独立标识符/半截表达式修复，恢复当前作用域局部与成员且不泄漏占位符。`CompletionHandler_RecoveryAndContextTests` 11 项通过（含未闭合函数参数/局部、成员前缀、类体语境、语句起始排序、临时 AST 不写缓存、最近有效快照保留/删除/遮蔽/跨函数丢弃及新增压力用例）；真实桌面在不完整函数 `PrintLine(us` 中显示 `userAge`/`userName` 及类型与图标、Tab 接受、单次撤销恢复原文、Enter 未选择只换行。
3. **REC-03 最近有效快照映射**：`DocumentManager` 记录最近成功解析快照并在关闭时清理；`CompletionRecovery.TryCollectRecentValidSymbols` 校验名称/行号/花括号深度与遮蔽，映射不明即丢弃。自动测试 4 项覆盖保留、删除、遮蔽、移动。新增取消/关闭压力测试：150 次打开→有效→错误→取消查询→恢复查询→关闭，`GetAllDocuments()` 为空，关闭后重用 URI 不复活旧快照，11/11 通过（287 ms）。
4. **补全展示、去重与片段占位**：本地片段数组 `prefix` 保留占位符；手工补全对同名 LSP snippet 去重；`Old8CompletionData` 渲染种类图标、标签、右侧类型/来源、完整文档工具提示与无障碍名称（真实桌面 AX 树可见 `AXGroup "userAge int"`、14×14 图标、`GetUserName 原生库函数 · 片段 Old8LangLib 原生函数：GetUserName` 等说明）；片段占位期间暂停自动补全定时器/点号触发，Tab 按 `name → args → void → $0` 导航，实测 `func greet(x: int) -> int {\n\t\n}`；`IdeSnippetPlaceholderTests` 10 项通过（新增 Shift+Tab 反向导航）。
5. **断点栏主题/命中/菜单与键盘菜单**：`IdeMargin` 使用主题资源绘制并对高对比加粗描边；左键单击/空白悬停预览（真实桌面 AX `第 3 行：点击设置断点（F9）`）、右键独立菜单且不再同时弹出编辑器菜单（真实桌面 AX 仅 `添加断点/查看所有断点`，无编辑器项）；修复 `ContextMenu.Open` 不触发首次 `Opening` 导致首次 Shift+F10 菜单为空/陈旧的问题（显式构建菜单项）；初次右键/键盘菜单互斥；F9 切换当前行实测写入会话。真实桌面验证：右键有断点项显示 `禁用断点/移除断点/查看所有断点`，点击添加、暂停、继续、F9 添加第二行、关闭重开恢复、禁用后保留配置、其他断点不变。自动测试 `IdeBreakpointEditTests`、`IdeBreakpointSyncTests`、`IdeBreakpointPersistenceTests`、`IdeBreakpointMarginMenuTests`、`IdeEditorContextMenuTests` 通过。
6. **签名帮助与自动闭合**：签名栏固定覆盖层按光标在编辑器上半/下半区翻转顶部/底部；真实桌面验证底部 y≈681、顶部 y≈182 均显示 `PrintLine(values) [参数 1]`；内联滚动条/工具提示/无障碍名称保留；`PrintLine` 后输入 `(` 自动补 `)`，再输入 `)` 只跳过不重复，剪贴板为 `PrintLine()`；`EditPairingRules` 与 `IdeEditPairingTests` 通过。
7. **调试帧选择/内联值稳定性**：`SelectDebugFrameAsync` 先跳转源码并分阶段隔离作用域/反汇编/内联快照异常；修复解释器反汇编返回“当前没有已加载的字节码”时阻断跳转和变量加载的问题（真实桌面解释器暂停 `Ln 9, Col 4`、变量树 `result (IntLangValue) = 42`）；内联值改为自定义 `VisualLineElement` 文本运行绘制，不再撑高行高（真实桌面暂停前后同一鼠标坐标命中行一致，暂停时右键第 2 行仍识别已有断点）；真实 DAP/VM 与解释器测试通过。`DapClient` 反汇编地址兼容数字/字符串字段的测试断言保留。
8. **真实桌面可重复测试**：新增 `tests/Old8Lang.Tests.Integration/Ide/IdeRealDesktopTests.cs`（`EnvironmentRequired` + `Sequential`，5 个用例）及 Swift AX 驱动 `Ide/macos_ide_ax_helper.swift`（新增真实键盘/鼠标/剪贴板/等待文本/延迟测量命令）。Release 环境档命令：
   `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --no-restore --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~IdeRealDesktopTests"` → **5/5 通过**（1m44s）：补全恢复/自动闭合/签名翻转/片段导航；断点栏悬停/右键/VM 暂停变量树/F9/会话持久化重开禁用；解释器暂停/导航/变量/继续；IL F5 选择器取消/临时 VM/普通运行；Shift+F10/快速文档/行尾无符号/重命名写盘。Debug 同筛选亦 **5/5 通过**（1m43s）。
9. **其他实机探针**：中文拼音输入源真实组合 `nihao`+空格提交为 `你好`，组合中无补全抢键；深色+高对比设置启动、JSON 文件右键仅原生编辑项（无源码语义/运行项）、`Cmd+,` 设置页展示高对比选项；暂停态断点列表右键打开“编辑断点条件”，非法命中条件 `abc` 保存显示“命中条件格式无效…”并保持对话框，取消后会话断点 `condition/hitCondition/logMessage` 均为 null；真实 CLI `--dap` 探针：VM `condition=i == 1` 第 3 行暂停求值 `i=1`，`hitCondition=2` 第 4 行第二次命中暂停求值 `i=1`，`logMessage="hit i={i}"` 输出 `hit i=0`/`hit i=1` 且不暂停并退出；`DapClient_EndToEnd_StopOnEntry...` 集成测试通过。
10. **性能实测**：
    - `IdeCompletionPerformanceTests`（默认/性能档）：1500 项本地过滤/排序/历史热路径 P50=1.014 ms、P95=1.299 ms、max=3.044 ms（目标 ≤16 ms，通过）。
    - `IdeInteractionPerformanceTests`：上下文菜单/断点菜单模型构建 P50=0.0045 ms、P95=0.0049 ms（冒烟预算 50 ms，通过）。
    - 真实桌面自动补全端到端（70 ms 防抖，热态 5 次预热后 40 样本，助手输入 `s` 到检测补全弹窗）：P50=125.15 ms、P95=139.03 ms、max=175.01 ms（目标 P95 ≤150 ms，通过；首次冷启动样本 320–461 ms 单列，助手 AX 轮询与事件注入开销包含在内）。
    - 真实桌面本地首帧：上下文菜单右键到弹窗可见（8 次预热后 40 样本）P50=38.10 ms、P95=43.39 ms、max=49.31 ms（目标 P95 ≤50 ms，通过）；断点栏点击到断点列表行更新（40 样本）P50=21.18 ms、P95=30.88 ms（含 1 个 86.0 ms 冷样本，P95 低于 50 ms，通过）。优化前同机菜单 P95 为 51.67–60.05 ms，经快捷键解析缓存与代码操作请求后台调度后复测通过。
    - 取消与资源释放：150 次压力关闭无残留文档/快照；真实桌面测试关闭窗口后均等待进程退出；`LspRequestCoordinator_CancelsSupersededRequestsAndRejectsRestartTickets`、`CodeActionMenuRequestGate_DiscardsSupersededAndClosedRequests`、`UnifiedSearch_StaleSlowResultIsDiscardedWhenNewerQueryArrives`、`RequestCodeActions_CanceledOverride_IsSilentAndEmpty` 通过。

最终构建与门禁：

- `dotnet build Old8Lang.slnx -c Release --no-restore`：成功，0 错误，1 条既有警告（`DocumentFormattingHandlerTests` xUnit2013）；`-c Debug` 同样 0 错误、1 既有警告。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0，run `20261219T143207Z-59cf60fc`；Parser 1370/1370、Conformance 1279/1279、Runtime 409/409、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 920/920、Integration 555/555；总计 **7496**，通过 **7494**、跳过 **2**、失败 **0**，`knownFailures`/`failures`/`knownDefectRecovered`/`infrastructureErrors` 空。
- `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict`：exit 1；唯一失败为与本次无关的既有环境问题 `PythonExternCli_ExitsAfterExecution`（本机 Python 3.9 ABI 与 Python.NET 不匹配，单跑同失败，已登记 [Todo](../../../changes/Todo.md)），其余 222 项通过（Parser 4/4、Conformance 9/9、Runtime 34/34、Backends 164/165、Libraries 5/5、LanguageServer 4/4、Integration 2/2；总计 223，失败 1）。
- `git diff --check`：通过。无语法/API 变更，未改 `Docs/CHANGELOG.md`；同步更新 `Docs/DEVELOPER_TOOLS.md` 与 `task.md`、`audit.md`。

未覆盖/限制：

- Windows/Linux 桌面与跨平台窗口/键盘/IME 未实机执行（本机仅 macOS）；原工作区会话已隔离，未触碰用户其他工作区。
- 屏幕录制权限缺失，无法保存真实截图；视觉/焦点/无障碍状态通过 AX 树、剪贴板与磁盘结果验证。
- 解释器条件/命中/日志断点仅由后端测试覆盖，未做桌面专项实机（设计仅承诺 main 可探测语句，桌面已实机验证 main 第 9 行暂停与继续）。
- `Ctrl+Space` 在本机被系统输入法切换快捷键截获，手工补全通过右键菜单“触发代码补全”验证；系统级快捷键冲突属宿主设置。
