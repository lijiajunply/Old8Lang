# Avalonia IDE 验证计划与规划检查

## 1. 本次检查范围

本次仅规划，未创建 Avalonia 工程、修改语言行为或运行完整构建/测试。源码/文档静态检查不等于功能实测。

已核查 LSP handler 注册、VS Code 命令/配置/调试贡献点、DocumentManager 文档版本、ProjectConfig、VM 编译、IL 编译与反汇编路径。已确认 `CompilerCommand` 的反汇编之后执行 compiledAction，方案明确要求新增纯构建路径。

## 2. 实施测试归属

遵循 `Docs/TESTING_GUIDE.md §1–4`，优先沿用七项目职责：

| 范围 | 位置/方式 |
| --- | --- |
| AST 导出、版本/防抖/取消、坐标与 LSP 行为 | LanguageServer |
| VM/IL 解码、位置映射、生成方法与纯编译机制 | Backends |
| 工作区、配置、Worker 进程、协议、构建与跨平台应用工作流 | Integration |
| 新增 UI 自动化与布局 | P0 先确定 Avalonia 测试宿主；若必须新增独立项目，同步 test-projects/file-layout、runner、CI 与职责文档；不能直接把 UI 依赖塞进 Shared |
| 后端行为对照 | Conformance 按现有清单流程；不重复搬运已有语言用例 |

`.old8` 资源按 Parser/Backends/Conformance/Integration 现有用途目录存放；共享入口登记 manifest。无关失败记录到 `changes/Todo.md`，不在 IDE 开发中顺手修复。性能与并发用例按 Performance/PerformanceSmoke 分档。

## 3. 必须覆盖的场景

1. 单文件打开即 AST；快速连续输入、解析失败/恢复、空文档、关闭时未完成请求、旧请求晚返回、预处理配置变化。
2. 中文/emoji/CRLF 与位置转换；仅起点节点准确降级，禁止伪造范围。
3. 项目 main 缺失/不存在/配置错误、文件夹无项目、依赖和环境切换、目录变更、脏文档保存取消、外部冲突。
4. spec E01–E12、D01–D08、F01–F02 每行：用户动作→真实服务→可见结果，关联证据。
5. 两后端纯构建：入口写文件/打印等可观测副作用不发生；错误发生在编译阶段时正确返回。编译期模块初始化行为另行记录。
6. VM 指令/常量/函数/分支与实际字节码一致；IL 指令与现有解码结果一致，动态 token、闭包/异步生成方法、缺映射/不支持读取有明确结果。
7. 构建失败、源码/依赖/模式变化、两次构建竞态与取消；旧产物不能标成当前版本，源码定位使用构建内容。
8. 调试切帧/暂停/继续/断线、条件/logpoint/异常断点、跨文件、只读求值拒绝副作用、远程映射、snapshot/inlineValue 失效。
9. 三模式性能 JSON 字段与报告一致；缺采样不伪造曲线，源码已改变时提示不匹配。
10. UI 关闭、用户程序死循环、服务崩溃、Worker 无响应、进程树清理；三平台 IME/路径/发布运行时依赖。

性能目标在 P0 用真实小中大项目测量后设定；解析/编译不阻塞 UI，树与列表按需加载。不得以未测的毫秒指标作承诺。

## 4. 实施门禁

- 按阶段运行对应项目测试，涉及 LSP/CLI 公共路径时回归 VS Code 的 `npm test`。
- 改程序集装配/作用域后：`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`。
- 阶段收口：`dotnet build Old8Lang.sln` 与 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`；新项目必须先正确接入布局/runner，避免“七项目通过却漏测 IDE”。
- 若实施涉及语法改动，严格按语法→解释→IL→VM 顺序；本计划原则上不新增语法。
- P6 增加三平台发布产物冒烟与矩阵逐项对账。测试命令/结果/失败项都继续写本文件。

## 5. 规划文档检查结果

- 2026-12-12：Python 检查 5 份规划文件齐全、相对链接和两处新增索引目标存在；22 项功能 ID 无重复，全部通过。
- 文档空白检查：`git diff --check -- AGENTS.md Docs/README.md changes/2026-12-12-Avalonia-IDE方案` 通过；另对 5 份新文件检查行尾空白，通过。
- 本次未运行 dotnet / npm 测试：仅新增方案和文档索引，没有产品代码变更；所有实施测试仍为待执行。
