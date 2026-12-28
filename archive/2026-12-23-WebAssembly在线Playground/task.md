# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md)

当前进度（2026-12-28）：P0～P6 均已完成（含 Firefox / Safari 复验），独立审核已签收（`964d8a272`）。详细记录见 [测试记录](test.md)。

R、A 编号见 [spec.md](spec.md)。每完成一阶段，把命令和结果写入 `test.md`。

## P0 准备

- [x] P0-01 从 `master` 建独立 worktree，带入本目录文档
- [x] P0-02 在干净的 `master` 上跑默认测试档和 `dev_check.py`，记录原有失败
- [x] P0-03 新建 `test.md`，写入基线提交、环境和 P0-02 的结果

## P1 执行核心

项目与登记：

- [x] P1-01 新建 `Old8Lang.Playground.Core`，加入 `Old8Lang.slnx`
- [x] P1-02 更新 `ArchitectureProjectDependencyTests`：新增该项目的白名单，Integration 测试项目增加对它的引用，总数 36 → 37
- [x] P1-03 新增边界测试：不得引用 Compiler、Hosting、Modules.Official
- [x] P1-04 `file-layout.json` 的 Integration 目录白名单加入 `Playground`

执行流程：

- [x] P1-05 运行入口：解析 → 检查导入 → 编译 → 预检 → 执行，返回状态、错误码、说明、行列号、耗时
- [x] P1-06 用独立的 `StandardLibraryCatalog` 注册 `Math`、`Time`、`Regex`、`Crypto`，不写进程默认目录（R9）
- [x] P1-07 绑定输入与输出，输出按 4 KB 或 50 ms 分批（R1、R5）
- [x] P1-08a 文件头 `#!typecheck strict` 有错误时不执行，与 `-vm` 一致
- [x] P1-08 错误转换：语法错误、运行时错误和平台不支持的异常，不含 ANSI 颜色码（R3）

预检（R4）：

- [x] P1-09 先写失败测试：async 函数、在类方法中调用 async 函数、lambda、`Task.*`、线程、`extern`、`native`，以及 `try/catch` 包住的 `await`。类内 `async func` 三种模式都不可调用（见 [Todo](../../changes/Todo.md)），没有对应用例
- [x] P1-10 字节码扫描，测试覆盖顶层代码、函数、lambda、类方法、静态方法、混入和扩展
- [x] P1-11 导入检查：相对路径、清单外的模块、动态导入，以及函数和块内部的导入
- [x] P1-12 “只声明 async 但不调用”不报错

测试：

- [x] P1-13 语料筛选与分类名单，出现未归类的语料时失败
- [x] P1-14 39 个同步语料输出逐字节一致，13 个 async 与线程语料全部被拒绝并带行号（A2）
- [x] P1-15 错误行列号与命令行 `-vm` 对照（A5）
- [x] P1-16 `Crypto` 中不可用的函数给出可读提示。桌面测不到平台差异，在 P2-13 中复测
- [x] P1-17 默认测试档与 `dev_check.py` 与 P0 基线对比无新增失败

## P2 浏览器运行

项目：

- [x] P2-01 新建 `apps/Old8Lang.Playground`，设置按 [design.md §7](design.md#7-体积与构建)
- [x] P2-02 加入解决方案，更新白名单和边界测试，总数 37 → 38
- [x] P2-03 分别用 SDK 10.0.100 和 11.0.100 构建和发布，确认不需要 `wasm-tools`

Worker：

- [x] P2-04 `[JSExport]` 入口和 `run` / `output` / `done` 消息，附带运行编号
- [x] P2-05 五个状态与切换，终止后重建（R2）
- [x] P2-06 30 秒超时、1 MB 输出上限、100 KB 代码上限，由主线程计数
- [x] P2-07 监听 `unhandledrejection`，加载失败或 20 秒未就绪时显示原因和重试按钮
- [x] P2-08 运行时崩溃后自动重建并提示

浏览器测试：

- [x] P2-09 `tests/Tools/playground_browser_test.py` 与测试页，在 `tests/Tools/README.md` 中登记
- [x] P2-10 39 个同步语料逐字节一致，13 个被拒绝（A1、A2）
- [x] P2-11 死循环时页面可操作，停止后 1 秒内再次运行成功，旧输出不混入（A3）
- [x] P2-12 无限输出和超时（A6）；文件加载失败后重试成功（A8）
- [x] P2-13 R9 四个模块逐一调用，AES、RSA 给出可读提示
- [x] P2-14 测试 `Csv`、`Vector`、`TemplateEngine`、`Scope`，通过的加入清单并更新 R9。`Vector` 未通过，其余已加入
- [x] P2-15 发布脚本检查 Brotli 总量不超过 6 MB，超出则失败（A7）
- [x] P2-16 在 Firefox 和 Safari 中各手动打开一次，记录问题（2026-12-28 复验：Safari 27.2 真实窗口打开线上页并点击运行成功；Playwright Firefox 146.0.1 以 headed 窗口打开并运行线上页，另通过 117/117 harness，见 [测试记录](test.md#2026-12-28-firefox--safari-复验)）

## P3 页面

- [x] P3-01 CodeMirror 6 打包，提交 `package-lock.json`，`.gitignore` 忽略 `node_modules` 和打包产物
- [x] P3-02 发布脚本先打包编辑器再发布，缺少 Node 时明确报错。`dotnet build` 不受影响
- [x] P3-03 关键字从 `KeywordType` 和 `ContextualKeywordRegistry` 导出，用于高亮（R6）
- [x] P3-04 错误在编辑器中标注，并显示错误码和说明（R3）
- [x] P3-05 输出区以纯文本显示。运行、停止、清空按钮与状态显示
- [x] P3-06 输入框（R5）
- [x] P3-07 6～8 个示例，全部纳入 P1 的单元测试和 P2 的浏览器测试（R7）
- [x] P3-08 分享链接的生成与还原，解压后仍限制 100 KB，损坏的链接给出提示（R8）
- [x] P3-09 测试：中文、换行、引号可还原，打开链接不自动运行，输出中的 HTML 不被解析（A9）
- [x] P3-10 键盘操作、窄屏布局和深浅色检查

## 审核修复

下列缺陷说明 P1-10、P2-07、P3-04、P3-08 勾选时覆盖不全。原勾选保留，以本节为准。

- [x] FIX-01 预检识别 `AsAsync`、`ToListAsync`、`Then` 等实例方法调用，用户声明的同名方法放行（P1-10）
- [x] FIX-02 `main.js`、`editor.js`、`session.js`、`share.js` 加载失败时显示原因和“重新加载”（P2-07、A8）
- [x] FIX-03 运行中换代码会停止旧运行并丢弃其结果。运行中改代码，旧错误只列出、不标注（P3-04）
- [x] FIX-04 生成分享链接前按 UTF-8 检查 100 KB，超限时不改地址、不复制（P3-08）
- [x] FIX-05 更正本目录中“已记入 Todo”等与实际不符的说法
- [x] FIX-06 运行 [test.md](test.md#审核修复待验证) 列出的命令并记录结果（2026-12-25 同步基线上四条命令均执行通过，见 [同步基线复核](test.md#2026-12-25-同步基线复核p0p3chrome)）
- [x] FIX-07 独立审核通过（2026-12-28，`964d8a272`，VM 递归保护与 FIX-09 一并签收）
- [x] FIX-08 第二轮审核：预检识别带实参展开的方法调用（`CallSpread`）和全局函数 `Buffer`、`WithCancellation`，用户声明的同名函数、类、变量放行
- [x] FIX-09 用户拒绝漏检。主线已改用接收者分析，原三条反例现均要求拒绝。见[独立分派核验任务](../2026-12-28-Playground同名分派核验/task.md)，独立审核仍计入 FIX-07。
- [x] FIX-10 预检不再用全程序 `StoreGlobal` 放行同名并发全局；改为同一函数支配调用点的更早绑定证明，无法证明则拒绝（含后置/不可达/其它函数/`del`；`Call` bound 仅按带非负函数索引的操作数判定）
- [x] FIX-11 `session.js` 就绪空闲时 `worker.onerror` 只重建不发结束事件；加载中仍加载失败，运行中仍报崩溃并恢复；`main.js` 加载状态不再显示旧结论
- [x] FIX-12 `main.js`/`index.html` 示例目录检查 `response.ok`、JSON 数组与元素字段；失败或空目录可恢复且不阻塞核心运行；异步载入期间启动错误监听不再禁用按钮
- [x] FIX-13 资源 503 注入用例 `finally` 清理、加载超时重试真实断言、浏览器脚本超时 kill/关闭兜底、发布脚本暂存后替换并递归统计 `.br`

### 公共待办

SDK 10.0.100 独立构建 Runtime 已通过，CA1708 未复现。IL 无限递归仍登记在 [Todo](../../changes/Todo.md)。VM 递归见 P4。

## P4 递归保护

**前置：VM 分层 JIT 的改动已提交。**

- [x] P4-01 把 worktree 更新到包含 JIT 的提交，重新列出所有会嵌套调用栈的路径
- [x] P4-02 先写失败测试：函数、方法、互相递归、回调，以及 `catch` 后继续执行。未加保护时会终止进程，因此放在子进程中运行
- [x] P4-03 在 `ExecuteFrame`、`InvokeCompiledPrepared` 及 P4-01 新发现的路径加检查，抛出 `RecursionError`
- [x] P4-04 在 Off、Eager、Adaptive 三种策略下复测有限递归（`VmRecursionTests`：Eager 断言 5000 层，Off/Adaptive 断言 100 层；字节码帧原生栈占用较大，5000 层不在 Off/Adaptive 验收范围）
- [x] P4-05 对比加保护前后的性能，差异应在波动范围内
- [x] P4-06 Core 记录“是否触发过”，触发后重建 Worker，被用户 `catch` 时也一样
- [x] P4-07 浏览器中复测 A4，并断言至少支持 100 层
- [x] P4-08 重跑 P2-10，记录 JIT 合入后的体积和速度
- [x] P4-09 写入 `Docs/CHANGELOG.md`，并更新“无限递归”待办的 VM 部分（见[公共待办](#公共待办)）

## P5 收口

- [x] P5-01 Firefox、Safari 手动验收（2026-12-28 复验：两者 harness 各 **117/117**，线上示例运行输出一致，见 [测试记录](test.md#2026-12-28-firefox--safari-复验)）
- [x] P5-02 更新 `AGENTS.md` 的项目表、项目总数和文档索引
- [x] P5-03 更新 `DEVELOPMENT_WORKFLOW.md` §4.1，写明 Playground 是组合根规则的例外
- [x] P5-04 `Docs/` 中补充 Playground 的使用、本地构建和测试方法
- [x] P5-05 默认测试档与 `dev_check.py`，确认桌面三模式行为不变（A10：`dev_check.py` 通过，标准默认档 7 项全部通过，共 13007/13007，见 [test.md](test.md#2026-12-28-a10-收口)）
- [x] P5-06 逐条核对 A1～A10，写入 `test.md`

## P6 上线

**前置：P4、P5 完成，CA1708 已解决，且你已确认上线方式。**

- [x] P6-01 确认托管平台是否提供 Brotli。GitHub Pages 只提供 gzip，线上 `_framework` gzip 7.07 MB，已调整 A7
- [x] P6-02 自动构建与部署流程（`.github/workflows/pages.yml`，运行 52258425445 与收口提交 `94c1503a7` 的运行 52287256496 成功）
- [x] P6-03 在线上地址复测加载、运行、停止和分享
- [x] P6-04 记录真实网络下的加载时间（首轮冷加载 4.07 s / 新页面 0.88 s / 同上下文 0.23 s；收口部署复验冷加载 5.89 s / 新上下文 1.18 s / 同上下文 0.13 s）
