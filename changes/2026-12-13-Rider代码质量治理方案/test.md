# 验证计划与记录

## 2026-12-13 审查基线

基线 `a7921f83`。以下为前次审查记录，本次编写方案未重新运行代码测试。

- Rider MCP 使用 get_file_problems，errorsOnly=false。范围为 `git diff --name-only a7921f83~2 a7921f83` 中 tests/ 之外的 33 个 C# 文件，加上 Compiler、CompilerVisitor、LangInterpreter、InterpreterVisitor、TypeInferenceVisitor、LangParser、BytecodeCompiler、BytecodeVisitor 八个同名 .cs 文件。两组 Warning 分别为 49、20，Weak Warning 分别为 331、87，均无 Error。
- 以下定向命令通过 81 项，失败 0，跳过 0。没有覆盖下表全部风险。

```bash
dotnet test tests/Old8Lang.Tests.Integration -c Release --no-restore --filter 'FullyQualifiedName~IdeToolingIntegrationTests|FullyQualifiedName~Old8Lang.Tests.Architecture'
```

## 待执行矩阵

| 用例 | 操作 | 必须观察到的结果 |
|---|---|---|
| T01 | 两个脏标签分别关页、关窗，覆盖保存、放弃、取消、写入失败、重复关闭 | 取消或失败不丢缓冲区，成功退出只清理一次 |
| T02 | 外部同秒改写并恢复时间戳、删除、替换文件，再手动保存或触发构建、运行、调试 | 冲突未确认时磁盘不变，后续操作未启动，临时文件已清理 |
| T03 | 挂起第一次 didSave，增删标签并再次编辑，再恢复通知 | 无枚举异常，新增编辑仍脏，旧版本不触发运行 |
| T04 | 模拟 TCP 对端在头部、正文、多个请求等待时断开，另测写失败、超时和重连 | 所有旧请求结清，待处理数为零，新会话仍能应答 |
| T05 | 启动 A 后切换 B，延迟触发 A 的取消和清理，再停止 B | B 不被误杀，停止后进程树退出 |
| T06 | 输入后在防抖到期前切页，再保存、关闭、重开同路径，延迟返回旧 AST | 按文档核对通知顺序和版本，旧响应未展示 |
| T07 | 注入协议、文件和进程异常，人工检查主要窗口命令 | 故障能定位，取消无重复报警，日志不泄露敏感值，绑定有效 |
| T08 | 核实顶层 await 现有行为并重跑相关后端测试，按基线范围复扫 | 行为不变，分别列出新增、消除、保留的告警及理由 |

IDE 工具链测试放在 Old8Lang.Tests.Integration，编译器用例放在 Old8Lang.Tests.Backends。优先用可控流、模拟时钟和显式信号复现顺序。性能与并发用例标记 Category=Performance 并单独运行。新增测试类需加入定向筛选，不能仅复用基线命令。

## 实施后验证命令

```bash
dotnet build Old8Lang.slnx -c Release
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
```

每轮追加日期、提交、用例编号、实际命令或人工操作、通过与失败数量、未执行原因和结论。当前 T01–T08 均待实施验证。
