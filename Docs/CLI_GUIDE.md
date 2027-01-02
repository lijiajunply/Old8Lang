# Old8Lang CLI 指南

本文档介绍 Old8Lang 命令行工具的使用方法，包括运行代码、编译、测试以及包管理功能。

## 基础运行命令

Old8Lang 提供了多种运行模式，可以通过 `Old8Lang.App` 项目直接运行。

### 前置条件
确保已安装 .NET 10.0 SDK，并在项目根目录下执行：
```bash
dotnet build Old8Lang.slnx
```

### 1. 解释器模式 (Interpreter Mode)
逐行解释执行代码，适合开发和调试。

```bash
dotnet run --project apps/Old8Lang.App -- -f <文件路径> [选项]
```

**示例**:
```bash
dotnet run --project apps/Old8Lang.App -- -f scripts/hello.old8
```

> `-f` / `-il` / `-vm` 只识别本页列出的选项（`-D`、`--env`、`--perf`、`--perf-detailed`、`--perf-output` 等），
> **不会把多余参数透传给脚本**。

> 文件不存在时，`-f` / `-il` / `-vm` / `-s` 报告 `错误: 文件不存在: <路径>`。`-f` 的参数也可以是源码文本，如 `-f "PrintLine(1)"`；
> 以 `.old8`、`.ol` 结尾，或带目录分隔符、点号的单个路径按文件处理。
>
> `--log-level`、`--perf-output`、`--disasm-filter`、`--break` 和 `run --mode` 的取值缺失或无效时，不执行脚本，打印原因并返回 1。

**性能监控选项**:
```bash
# 启用基础性能监控（执行后显示性能报告）
dotnet run --project apps/Old8Lang.App -- -f scripts/app.old8 --perf

# 启用详细性能监控（包含函数级别指标）
dotnet run --project apps/Old8Lang.App -- -f scripts/app.old8 --perf-detailed

# 将性能报告保存到文件（按扩展名选格式：.json / .csv / .md，其余按纯文本）
dotnet run --project apps/Old8Lang.App -- -f scripts/app.old8 --perf --perf-output report.json
dotnet run --project apps/Old8Lang.App -- -f scripts/app.old8 --perf --perf-output report.csv
```

### 2. IL 模式 (IL Mode)
将 Old8Lang AST 转译为 C# 14 源码并由 Roslyn 编译执行（带 Portable PDB 与 `#line` 源码映射），性能更高，并支持直接输出标准 .NET CLI `.dll` 程序集。

```bash
dotnet run --project apps/Old8Lang.App -- -il <文件路径> [选项]
```

**常用选项**:
```bash
# 基本编译并执行
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8

# 显式选择后端引擎（唯一取值 roslyn；保留参数兼容旧脚本）
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --il-engine roslyn

# 关闭 Roslyn L1/L2 编译缓存（强制重新编译）
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --no-cache

# 打印/保存 Roslyn 后端生成的 C# 14 源码（用于诊断转译结果）
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --dump-csharp
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --emit-csharp out/generated.cs

# 打印入口方法 / 全部方法 / 按名称筛选的 IL 反汇编（穿插源码位置）
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --disasm
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --disasm-all
dotnet run --project apps/Old8Lang.App -- -il scripts/benchmark.old8 --disasm-filter fib

# 使用 run 命令指定执行模式（il / f / vm / s）
dotnet run --project apps/Old8Lang.App -- run --mode il scripts/benchmark.old8
```

`-il` 默认使用 Roslyn 编译缓存：L1 为进程内内存缓存，L2 为 `~/.old8lang/il-cache/` 磁盘缓存（可用环境变量 `O8_IL_CACHE_DIR` 改目录，`--no-cache` 关闭缓存）。默认引擎固定为 `roslyn`，`O8_IL_ENGINE` 环境变量保留兼容但不再切换引擎。`--dump-csharp` / `--emit-csharp` 输出的是实际参与编译的 C# 14 源码，包含 `#line` 源码行映射与顶层变量模块字段。

### 2.1 编译为标准 .NET CLI DLL (`build-dll` / `-dll`)
基于 C# 14 转译与 Roslyn 将 Old8Lang 源码编译为可独立运行的可执行 `.dll`（附 Portable `.pdb`）或可供 C# 等 .NET 语言引用的类库 `.dll`；内存 `-il` 与持久化 `build-dll` 共用同一转译与编译管线。

```bash
# 编译为可执行程序集（默认生成 .dll、.runtimeconfig.json、.deps.json 并复制运行期依赖）
dotnet run --project apps/Old8Lang.App -- build-dll app.old8 -o dist/app.dll
dotnet dist/app.dll

# 编译为类库（导出顶层静态方法与用户定义类，供 C# 项目直接引用）
dotnet run --project apps/Old8Lang.App -- build-dll math.old8 --type lib --namespace MyLib --entry-class MathApi -o dist/MyLib.dll
```

`build-dll` 参数说明：

| 参数 | 说明 |
|------|------|
| `-o, --output <路径>` | 输出 `.dll` 文件路径（默认同目录 `<文件名>.dll`） |
| `--name <名称>` | 程序集名称（默认取输出文件名） |
| `--type <exe\|lib>` | 输出类型：`exe`（默认，含 PE 入口点可用 `dotnet` 运行）或 `lib`（类库） |
| `--namespace <命名空间>` | 导出入口类的命名空间 |
| `--entry-class <类名>` | 承载顶层代码与顶层静态函数的类名（默认 `Old8Program`） |
| `--no-runtimeconfig` | 不生成 `.runtimeconfig.json` |
| `--no-deps` | 不生成 `.deps.json` |
| `--no-copy-runtime` | 不复制运行期依赖程序集 |
| `-D <SYMBOL>` | 定义预编译符号 |

当源码包含原文嵌入 DSL 块且输出为 `exe` 时，`build-dll` 会把 `o8package.json` 中启用的插件包依赖
嵌入产物；新进程执行产物时按编译时的源文件目录从已还原包装配插件，不读取运行期的项目配置。
缺少包时产物以「DSL 插件配置无效」退出；`--type lib` 不生成宿主引导。

### 3. 语法检查 (Syntax Check)
仅解析代码语法，不执行。用于验证代码格式。

```bash
dotnet run --project apps/Old8Lang.App -- -s <文件路径> [-D SYMBOL] ...
```

语法检查不读取 `o8package.json` 的插件配置，也不实例化 DSL 插件；`dsl <id> """…"""`
只校验原文块边界，DSL 内部内容交给运行期插件。

语法检查先处理预编译指令，可通过 `-D <SYMBOL>` 指定预定义符号。

### 3.1 无执行语义检查与检查级别

`check` 读取文件或目录并检查静态语义，不执行脚本、静态初始化或 DSL 插件。
`--target` 选择需要检查的后端，取值为 `f`、`il` 或 `vm`。
`--emit-contracts <json文件>` 在检查成功后导出目标源码中带规约的声明。

```bash
dotnet run --project apps/Old8Lang.App -- check script.old8 --target il --type-check strict
dotnet run --project apps/Old8Lang.App -- -f script.old8 --type-check checked
dotnet run --project apps/Old8Lang.App -- check sample.old8 --emit-contracts contracts.json
```

检查级别独立于执行模式。`dynamic` 为默认值，保留既有动态行为与后端限制。
`checked` 将新增的确定契约问题作为警告，`strict` 在执行前拒绝确定的契约错误。
缺乏类型证据时会保留未知原因，不能据此保证程序不存在运行时错误。

有效级别按显式 `--type-check`、当前文件的 `#!typecheck`、就近项目
`o8package.json` 中的 `old8lang.typeCheck`、默认 `dynamic` 依次选择。
导入文件使用自己的配置上下文。旧 `--no-type-check` 映射为新增检查策略的
`dynamic`，与显式级别同时指定时报告冲突并以显式级别为准。
推断开关继续决定是否寻找类型证据。`-s` 始终只做解析。

**契约静态诊断**：`O8-CONTRACT-001` 表示确定的 `requires` 调用点违反，
`O8-CONTRACT-002` 表示确定的 `ensures` 后置条件违反，两者在 `checked` 为警告、
`strict` 为错误；`O8-CONTRACT-003` 表示规约声明绑定失败（非法结构、未绑定名字、
不允许的操作或不支持组合），在所有级别均为错误且阻止执行。
运行时检查始终保留，不因静态检查已满足而移除。

**契约导出格式**：`--emit-contracts` 只解析与绑定目标源码，不执行模块、
不求值默认表达式、不调用 AI 服务；分析存在任何错误时不写文件并返回非零，成功时
先写同目录临时文件再原子替换，失败时保留旧文件。输出为 UTF-8 JSON：

```json
{
  "schemaVersion": 1,
  "functions": [{
    "id": "sample.old8::floorAt(int,int)",
    "parameters": [{"name": "x", "type": "int"}, {"name": "lower", "type": "int"}],
    "returns": "int",
    "clauses": [
      {"kind": "requires", "line": 2, "text": "lower >= 0",
       "expr": {"op": "ge", "args": [{"param": 1}, {"int": 0}]}},
      {"kind": "ensures", "line": 3, "text": "result >= lower",
       "expr": {"op": "ge", "args": [{"result": true}, {"param": 1}]}}
    ]
  }],
  "types": [{
    "id": "sample.old8::Counter",
    "clauses": [
      {"kind": "invariant", "line": 3, "text": "this.count >= 0",
       "expr": {"op": "ge", "args": [{"field": "count"}, {"int": 0}]}}
    ]
  }]
}
```

标识取项目相对路径、限定名与形参类型序列（方法为 `Class.method`，类型不变量为
`relative::ClassName`），源行从 1 开始，形参序号从 0 开始，`functions` / `types`
按标识排序，子句保持声明顺序。`text` 仅供人阅读，工具应消费绑定后的 `expr` 树，
不得对文本求值；未知 `op` 或破坏性格式变更通过主版本号升级区分。完整示例消费者见
`tests/Tools/contract_consumer.py`（从第一条 `requires` 提取边界并仅按声明的
`ensures` 生成下界断言，不推断精确返回值，也不执行脚本）。

**静态性能提示**：`check` 支持 `--explain-performance`，但必须同时显式指定
`--target il` 或 `--target vm`；缺少目标、目标为 `f`、未知目标、重复开关或开关带值
均返回 1、打印用法且不做分析或导出。普通检查的诊断、退出码与 `--emit-contracts`
导出内容完全不变，性能提示只放在该文件原有诊断之后：

```bash
dotnet run --project apps/Old8Lang.App -- check main.old8 --target il --explain-performance
dotnet run --project apps/Old8Lang.App -- check main.old8 --target vm --type-check checked --explain-performance
```

- 提示行格式为 `文件(行:列) [目标 原因编号] 说明`，可行建议写在下一行缩进处；
  原因编号为 `IL01`（接收者类型未知）、`IL02`（调用目标不唯一，当前降级为 `U01`）、
  `VM01`（异步函数）、`VM02`（生成器）与 `U01`（信息不足）。
- 每个文件末尾输出 `[performance] target=... coverage=... rules=... path=... detail=...`，
  `coverage` 为 `complete`、`limited` 或 `not-analyzed`；`complete` 且无提示才表示
  静态规则已完整执行且没有发现，不代表所有代码都已经优化。
- 提示不改变语言语义，`strict` 下也不会升级为错误；存在源码错误时该文件只保留原诊断。
  覆盖不足（当前级别未提供类型证据、外部模块、缺少快照或函数事实等）以 `U01` 或
  `limited`/`not-analyzed` 明确标出。
- 只读静态分析：不执行脚本、静态初始化、外部函数或 DSL 插件，不写编译缓存；
  仅 `--emit-contracts` 会写指定文件，失败时保留旧文件。

### 4. 虚拟机模式 (Virtual Machine Mode)
使用 Old8Lang 虚拟机执行字节码（实验性功能）。

```bash
dotnet run --project apps/Old8Lang.App -- -vm <文件路径>
```

### 5. 调试模式 (Debug Mode)
启用调试输出，查看详细的执行日志，或以标准 Debug Adapter Protocol (DAP) 模式启动虚拟机调试适配器供 VS Code 等编辑器连接：

```bash
# 配合其他模式使用，添加 -d 参数查看详细调试日志
dotnet run --project apps/Old8Lang.App -- -f scripts/test.old8 -d

# 以虚拟机交互式终端调试会话运行
dotnet run --project apps/Old8Lang.App -- -vm scripts/test.old8 --debug-session --break 10

# 以标准 DAP 模式（stdio）启动 VM 调试适配器
dotnet run --project apps/Old8Lang.App -- --dap

# 以 TCP 方式等待远程编辑器附加（默认只允许回环地址）
dotnet run --project apps/Old8Lang.App -- --dap --listen 127.0.0.1:4711 --program scripts/test.old8 --auth-token s3cret

# 一次会话结束后继续等待下一个客户端
dotnet run --project apps/Old8Lang.App -- --dap --listen 0.0.0.0:4711 --auth-token s3cret --wait-for-attach
```

`--dap` 参数说明：

| 参数 | 说明 |
|------|------|
| `--listen [host:]port` | 监听 TCP 端口等待 DAP 客户端连接；只写端口时绑定 `127.0.0.1` |
| `--program 文件` | 预先指定要调试的脚本；客户端 `launch`/`attach` 可省略 `program` |
| `--wait-for-attach` | 会话结束后继续监听，直到进程被终止 |
| `--auth-token 令牌` | 远程访问令牌；绑定非回环地址时**必须**提供，客户端在 `launch`/`attach` 的 `authToken` 字段回传 |

远程调试时可在客户端配置 `pathMappings`（`localRoot` ↔ `remoteRoot`），服务端会把断点路径映射到本机、把栈帧路径映射回客户端。

客户端 `launch` 时可传 `mode`：`vm`（默认，调试编译后的字节码）或 `interpreter`（解释执行，断点、单步、变量查看与求值能力一致，适合脚本快速调试）。

### 6. GUI 运行选项（`--gui` / `--gui-port` / `--no-open`）

使用 `Gui.Run` 的脚本可以选择桌面后端；全局选项在 `--` 之前解析，`--` 之后的参数保留给脚本 `Args`。

| 选项 / 环境变量 | 说明 |
|---|---|
| `--gui <avalonia|web>` | 选择 GUI 后端；未指定时读取 `OLD8_GUI_BACKEND`，仍为空则默认 `avalonia` |
| `--gui-port <端口>` | `web` 后端监听的本地端口，范围 `1..65535`；不传时由系统分配空闲端口 |
| `--no-open` | `web` 后端不自动打开浏览器，把含会话 token 的访问 URL 输出到 stderr（不写入 stdout） |
| `OLD8_GUI_BACKEND` | `avalonia` 或 `web`；在 `.old8env` 与项目环境加载后解析，优先级低于显式 `--gui` |

- `--gui` / `--gui-port` 缺失取值、后端名未知或端口越界时，在执行脚本前打印原因并返回退出码 1。
- `web` 页面以单窗口内容直接展示，不渲染多窗口标签栏、窗口标题栏、关闭按钮以及 `.o8-window` 窗口容器；关闭浏览器页面后连接断开并结束 `Gui.Run`。
- 所有 `-f` / `-il` / `-vm` 与 `run` 启动脚本共用同一 GUI 装配；普通脚本、模板列举与帮助不会初始化图形平台。
- `web` 后端只在回环地址提供本地页面，需要手动访问时配合 `--no-open` 从 stderr 读取 URL：

```bash
dotnet run --project apps/Old8Lang.App -- -f scripts/gui.old8 --gui web --gui-port 8080 --no-open
OLD8_GUI_BACKEND=web dotnet run --project apps/Old8Lang.App -- -vm scripts/gui.old8
```


## `test` 子命令

装饰器驱动的测试运行入口，递归发现 `*_test.old8` / `*.test.old8`（也支持 `.ol`）测试文件：

```bash
Old8Lang.App test [--mode f|il|vm] [--filter 关键字] [文件或目录...]
```

- `--mode`：执行模式，`f`（解释器，默认）/ `il` / `vm`。
- `--filter`：只运行名称或文件路径包含关键字的用例。
- 未指定路径时递归发现当前目录；显式传入单个文件时即使文件名不匹配发现规则也会执行。
- 每个测试文件内可使用 `@test` / `@beforeEach` / `@afterEach`；钩子在每个用例前后执行，失败会记为用例失败。
- 输出逐文件详细结果、`TestRunner` 摘要及最终汇总行 `测试汇总: 文件 X，用例 Y，通过 P，失败 F`；任一用例失败或文件执行失败返回非零退出码。

测试文件示例：

```old8
state <- {}
@beforeEach func setup() { state.Add("before") }
@afterEach func cleanup() { state.Clear() }
@test func test_add() {
    state.Add("test")
    Assert.AssertEqual(2, state.Count)
}
@test async func test_async() {
    await Task.Delay(5)
    Assert.AssertTrue(state.Contains("before"))
}
```

```bash
Old8Lang.App test --mode vm tests/
Old8Lang.App test --filter test_add tests/math_test.old8
```

## 脚本运行期参数

`-f` / `-il` / `-vm` / `-execute` 执行文件时，脚本文件后的额外实参可通过 `Args` 模块读取（`Args.GetArgs()` 或 `Args.Parse(null, ...)`）：

```bash
Old8Lang.App -f args.old8 -- --verbose --output out.txt input.txt
```

`--` 之后的所有实参原样传给脚本；未写 `--` 时，未被 CLI 识别为自身选项的尾部实参同样作为脚本实参。`--` 也会阻止全局 `-d`/`--debug`/`--log-level`、`--type-check`、`--perf` 等解析器消费其后的实参，适合需要把同名开关传给脚本的场景。

---

## 执行模式对比 (Execution Modes Comparison)

Old8Lang 支持三种主要执行模式，每种模式有不同的特点和适用场景：

### 模式对比表

| 特性 | 解释模式 (`-f`) | IL 模式 (`-il`) | VM 模式 (`-vm`) |
|------|----------------|----------------|----------------|
| **启动速度** | 快 | 慢（需编译） | 中等 |
| **运行性能** | 中等 | 高 | 中等偏高 |
| **类型系统** | 动态类型 | 静态类型 | 动态类型 |
| **类型注解** | 可选 | 必需（简单情况可推断） | 可选 |
| **泛型支持** | ✅ | ✅ | ✅ |
| **运算符重载** | ✅ | ❌ | ✅ |
| **Python 互操作** | ✅ | ❌ | ❌ |
| **调试支持** | 基础 | 基础 | 高级（内置调试器） |
| **性能分析** | ✅ | ✅ | ✅ |
| **跨平台分发** | 需源代码 | 需源代码 | ✅ 字节码 |
| **完成度** | 90-95% | 70-85% | 90-95% |

### 模式选择指南

#### 解释模式 (`-f`) - 推荐用于开发

**适用场景**:
- 快速开发和原型验证
- 脚本和自动化任务
- 需要动态特性（运算符重载、Python 互操作）
- 学习和调试语言特性

**示例**:
```bash
# 快速运行脚本
dotnet run --project apps/Old8Lang.App -- -f scripts/automation.old8

# 使用泛型函数
dotnet run --project apps/Old8Lang.App -- -f examples/generics_demo.old8

# 运算符重载示例
dotnet run --project apps/Old8Lang.App -- -f examples/operator_overload.old8
```

#### IL 模式 (`-il`) - 推荐用于生产

**适用场景**:
- 生产环境部署
- 性能关键的应用
- 需要静态类型保证
- 长时间运行的服务

**要求**:
- 函数参数与返回值需要类型注解（简单情况可由类型推断补全）
- 不支持运算符重载
- 不支持 Python / JavaScript / C# DLL 的 extern 导入

**示例**:
```bash
# 高性能计算
dotnet run --project apps/Old8Lang.App -- -il scripts/performance_critical.old8

# 生产服务
dotnet run --project apps/Old8Lang.App -- -il services/api_server.old8

# 执行前打印 IL 反汇编（含源码穿插与元数据 Token 解析）
dotnet run --project apps/Old8Lang.App -- -il scripts/app.old8 --disasm
```

#### VM 模式 (`-vm`) - 推荐用于分发和调试 ⚠️ 实验性

**适用场景**:
- 跨平台分发（一次编译，到处运行）
- 需要高级调试功能（断点、单步、变量查看）
- 性能分析和优化
- 沙箱执行环境

**特点**:
- 支持字节码序列化
- 内置调试器和性能分析器
- 完整的语言特性支持

**示例**:
```bash
# 直接执行
dotnet run --project apps/Old8Lang.App -- -vm scripts/app.old8

# 编译为字节码
dotnet run --project apps/Old8Lang.App -- -compile scripts/app.old8 app.o8c

# 执行字节码
dotnet run --project apps/Old8Lang.App -- -execute app.o8c

# 执行前打印字节码反汇编
dotnet run --project apps/Old8Lang.App -- -vm scripts/app.old8 --disasm

# 执行后打印函数 / 指令性能统计
dotnet run --project apps/Old8Lang.App -- -vm scripts/app.old8 --profile

# 交互式调试：在源码第 12 行下断点
dotnet run --project apps/Old8Lang.App -- -vm scripts/app.old8 --debug-session --break 12
```

调试会话命令：`c` 继续、`s` 单步进入、`n` 单步跳过、`o` 跳出、`bt` 调用栈、
`p <name>` 查看参数、`h` 帮助、`q` 退出。

**⚠️ 注意**: VM 模式仍有限制，详见 [MODE_SUPPORT.md](./MODE_SUPPORT.md#虚拟机模式)。

### 性能对比示例

以下是三种模式在相同任务下的性能对比（仅供参考）：

```bash
# 测试脚本: 计算前 1000000 个数字的和

# 解释模式
dotnet run --project apps/Old8Lang.App -- -f benchmark/sum.old8
# 预期时间: ~2-3 秒

# IL 模式
dotnet run --project apps/Old8Lang.App -- -il benchmark/sum_typed.old8
# 预期时间: ~0.5-1 秒

# VM 模式
dotnet run --project apps/Old8Lang.App -- -vm benchmark/sum.old8
# 预期时间: ~1-1.5 秒
```

---

## 原生项目模板命令 (`new`)

Old8Lang 提供原生项目模板命令族 `old8lang new`，内置 `console`、`library`、`webapi`、`gui` 四个离线模板，并支持通过本地目录安装团队多模板包。

### 常用命令

```bash
# 查看用法与示例（不写文件）
old8lang new --help

# 离线列出所有内置与已安装模板（按短名排序）
old8lang new list

# 查看指定模板的参数、默认值与运行要求
old8lang new console --help
old8lang new webapi --help
old8lang new gui --help

# 创建项目
old8lang new console -n HelloWorld
old8lang new console -n Calculator --tests -o ./examples/calculator
old8lang new library -n MyMathLib
old8lang new webapi -n HelloApi --port 8080 --tests
old8lang new gui -n Counter --tests

# 管理用户级模板包（本地快照与远程仓库，默认存储在 ~/.old8lang/templates/，可通过 OLD8LANG_TEMPLATES_HOME 覆写）
old8lang new install ./company-templates
old8lang new install Company.Templates
old8lang new install Company.Templates@1.2.0 --registry https://package.old8lang.site
old8lang new update Company.Templates
old8lang new update
old8lang new uninstall Company.Templates
```

### 名称与输出目录规则

| 输入 | 项目名 | 目标目录 |
|---|---|---|
| `old8lang new console` | 当前目录末段 | 当前目录（须为空） |
| `old8lang new console -n Demo` | `Demo` | `./Demo` |
| `old8lang new console -o ./apps/Demo` | `Demo` | `./apps/Demo` |
| `old8lang new console -n Demo -o ./apps/api` | `Demo` | `./apps/api`（不再追加 `Demo`） |

- `new` 仅写入新目录或已有空目录，拒绝非空目录与符号链接目标；可在已有项目内显式指定新的空子目录。
- `new` 命令不会加载当前目录所在项目的 DSL 插件配置。
- `new webapi` 支持 `--port <int>`（范围 `1..65535`，默认 `8080`）与 `--tests`（生成 `tests/test_main.old8`、测试脚本与测试说明）；参数非法时不产生半成品目录。生成的项目包含 `src/main.old8`、`src/services/hello.old8`、`.old8env`、`requests.http` 与可选的测试文件，脚本覆盖 `start` / `start-il` / `start-vm`、`dev` / `dev-il` / `dev-vm`、`prod` / `prod-il` / `prod-vm` 及可选 `test` / `test-il` / `test-vm`。`start` 按 `o8package.json` 的 `old8lang.runtime` 选择后端（模板默认 `interpreter`，可选 `il` / `vm`），`-c` 与 `-il` 等价；默认绑定 `127.0.0.1`，端口取自 `OLD8_WEB_PORT`（项目环境加载失败时回退入口内置端口）。
- `old8lang init`（含 `-y`、`--template application|app|library` 及交互式模式）保持向后兼容，保留已有文件，并将默认测试升级为基于 `TestRunner` 与 `Assert` 的真实业务断言。
- 模板包同时支持本地目录快照安装与远程仓库下载（含 `o8templates.json` 根清单与各模板 `o8template.json` + `content/`）。远程模板安装按 `--registry` > `OLD8LANG_REGISTRY` > `~/.old8lang/config.json` > 官方默认源解析仓库地址（刻意忽略当前项目 `o8package.json` 的仓库配置）；解包前验证包类型为 `template`、校验 SHA-256 完整性及发布者签名信任（受信任证书指纹配置在 `~/.old8lang/config.json` 的 `trustedTemplatePublishers` 或环境变量 `OLD8LANG_TRUSTED_TEMPLATE_PUBLISHERS`），且受限解包拦截越界路径、符号链接与体积超限。`old8lang publish` 亦支持在纯模板包目录下直接打包、签名并发布。

### GUI 模板（`gui`）

`gui` 模板生成纯 Old8Lang 源码的单窗口桌面项目，不生成 C#、XAML、DLL、NuGet 配置或平台相关路径：

- 唯一可选参数是布尔开关 `--tests`（默认 `false`）；模板不接受 `--port`、`--platform`、`--theme` 等其他模板的参数。
- 生成 `o8package.json`（项目模式 `main: src/main.old8`，基础框架与运行时均为解释模式 `interpreter`，启动脚本 `start: run src/main.old8`）、`src/main.old8`（导入 `Gui` 与 `./counter.old8`，以项目名作为窗口标题）、`src/counter.old8`（纯计数函数 `NextCount`，不导入 `Gui`）、`README.md` 与 `.gitignore`。
- 加 `--tests` 时额外生成 `tests/test_main.old8`（只测试 `NextCount`，不导入 `Gui`、不打开窗口）、追加 README 测试说明，并在 `o8package.json` 注册 `test: run tests/test_main.old8` 脚本。
- 项目名沿用通用校验：仅允许字母（含 Unicode）、数字、点 `.`、连字符 `-`、下划线 `_`，因此可直接安全地用作窗口标题字符串；含空格、引号、路径分隔符或冒号的名称会被拒绝，可使用 `-o` 指定输出目录。
- 运行要求：默认使用解释模式（`-f`），同时支持 IL（`-il` / `-c`）与 VM（`-vm`）模式运行同一份 `src/main.old8`；需要桌面 GUI 组件运行 `Gui.Run`，普通项目生成、模板列举与帮助不会打开窗口。无桌面环境可运行不打开窗口的逻辑测试：

```bash
old8lang new gui -n Counter --tests
old8lang -f tests/test_main.old8
old8lang run test
```

- 三个执行模式均在当前后端同步执行 `Body` 与按钮动作，不会静默回退到解释器。
- 独立持久化 IL 发行物与 Windows / Linux 实机窗口待各自独立验收后再声明支持。


### 显式测试运行与测试事件

用 CLI 显式运行项目测试时（`old8lang run test`、`old8lang run tests/test_main.old8`、`-f/-il/-vm` 直接指向测试脚本），可在命令行任意位置附加以下选项；全局解析会在命令分发前移除它们：

| 选项 | 说明 |
|---|---|
| `--test-filter <用例ID>` | 只执行匹配的 `TestRunner` 用例，可重复；接受静态发现的用例 ID（`相对路径:行:列:套件/用例`）或 `套件/用例`；参数化用例加 `#序号` 只运行一组，如 `数学/加法#2` |
| `--test-events <文件>` | 把版本化 JSONL 事件写入独立文件，避免与 `PrintLine` 输出混在一起 |
| `--test-junit <文件>` | 写入 JUnit XML 报告，供 CI 平台读取；可与 `--test-events` 同时使用 |
| `--test-run-id <ID>` | 指定运行 ID；不传时自动生成 |

- 事件每行一个 JSON 对象，字段包括 `protocolVersion`（当前为 `1`）、`runId`、`kind`（`start` / `case` / `finish`）、`file`（项目相对路径）、`suite`、`case`、`caseId`、`line` / `column`（声明位置，1 起始行、0 起始列）、`status`（`passed` / `failed` / `no-match` / `no-tests` / `incomplete`）、`durationMs`、`error`、`runtimeDiscovered`；`TestRunner.Each` 的各组数据另带 `parentCaseId`（声明的用例 ID）；`finish` 另带 `total` / `passed` / `failed`。
- 筛选在 `TestRunner.RunAll` / `RunSuite` 层生效；未设置筛选时行为与原来一致。脚本里的统计断言（如 `stats["total"] > 0`）仍按筛选后的结果计算，零匹配时脚本断言失败并由完成事件标为 `no-match`。
- 有失败用例、脚本异常或筛选零匹配时显式测试进程返回非零退出码；取消/进程被中断时不会写出 `finish` 事件，客户端据此标为未完成。
- 三模式（解释、IL、VM）在测试脚本入口处使用同一测试会话与事件协议。
- 不带上述任何选项的普通运行，即使有用例失败也返回 0。CI 请使用 `--test-junit` 或 `--test-events`。
- JUnit 报告在运行结束时写入；脚本异常退出、筛选零匹配各写成一个 `error` 用例。开始前会删除同名的旧报告。
  每次运行对应一个文件，多个测试文件请分别生成。

```bash
old8lang -f tests/test_main.old8 --test-junit artifacts/test-main.xml
```

### 行覆盖率

```bash
old8lang -f tests/test_main.old8 --coverage artifacts/coverage.xml     # 也可以用 -il、-vm
old8lang run test --coverage artifacts/coverage.xml --test-junit artifacts/junit.xml
```

- 解释、IL、VM 三种模式都支持，同一脚本得到相同的可执行行与覆盖结果。报告开头的注释写明执行模式。
- 解释模式下不能与 `--perf-detailed` 同时使用。不支持 `build-dll` 产物和 `.o8c` 文件，也不合并多次运行的报告。
- 输出 Cobertura XML，并在终端显示总行覆盖率。只统计行，不统计分支。
- 开启后运行会变慢，不要同时用来测量性能；不开启时没有影响。
- 每条语句的起始行算一行，包括 `-> 表达式` 函数体。空行、注释、导入、函数与类的声明、字段默认值不计入。
- 被导入但从未调用的函数会显示为未覆盖；没有被导入的文件不出现。项目 `packages/` 下的依赖不计入。
- 脚本执行失败时仍写出报告，退出码不变；脚本本身有语法错误时没有报告。

### 持久解释会话（`session`）

`old8lang session` 在同一个 `LangInterpreter` 实例中持续接收片段执行，变量、函数与类定义在后续请求中保留。协议为 stdin/stdout 的 JSON lines（`protocolVersion: 1`），用户输出通过 `output` 事件返回，不污染协议通道：

| 请求 `type` | 字段 | 说明 |
|---|---|---|
| `execute` | `id`、`code`、`source?`、`lineOffset?` | 解析并执行片段；`source` 为来源文件路径（用于相对导入与错误定位），`lineOffset` 为片段在原文件前的行数（0 起始），错误位置会换算回原文件 |
| `stdin` | `data` | 应答 `input` 事件，供 `ReadLine()` / `Input()` 读取 |
| `cancel` | `id` | 取消当前运行中的片段并保留会话、绑定与定义；取消请求立即返回 `ok`，被取消的 `execute` 随后以 `status: "cancelled"` 返回 |
| `reset` | — | 新建解释器状态（清空绑定/定义，保留进程），返回 `resetCount` |
| `exit` | — | 返回最后一次 `result` 后退出进程 |

- 事件字段：`protocolVersion`、`kind`（`output` / `input` / `result`）、`id`、`stream`、`text`、`status`（`ok` / `error` / `cancelled`）、`error`、`line`（1 起始行、已加 `lineOffset`）、`column`（0 起始）、`source`、`prompt`、`resetCount`。
- 取消是协作式的：解释器在语句边界与循环迭代处检查取消标记；阻塞在非解释器循环中的调用可能延迟到返回后才响应取消，此时可停止会话回收进程。
- 重复定义（如同一会话中再次定义同名函数）按语言既有语义返回 `DUPLICATE_NAME_ERROR`，会话保持可继续执行；异常后绑定仍保留，可继续读取。
- 客户端可发送 `cancel` 取消运行中片段而保留会话；停止/回收进程由客户端关闭会话子进程完成。VS Code 扩展与桌面 IDE 按项目、工具与环境复用会话，配置变更或关闭工作区时回收并提示。

---

## 包管理 CLI 命令

Old8Lang 提供了完整的包管理 CLI 命令，支持包打包、签名、验证和证书管理等功能。

> **注意**: 以下命令假设您已将 `Old8Lang.App` 安装为全局工具 `old8lang`。
> 如果未安装，可以使用 `dotnet run --project apps/Old8Lang.App -- <command>` 替代 `old8lang <command>`。
> 例如: `old8lang publish` 等同于 `dotnet run --project apps/Old8Lang.App -- publish`。

### 运行模式与包加载顺序

**运行模式**由是否检测到 `o8package.json` 决定：

- **项目模式**：当前目录（或向上查找到）存在 `o8package.json` 时启用，用于解析项目依赖、脚本和环境。
  注意 `install` / `restore` 仍然把包装到全局 `~/.old8lang/packages/`；项目的 `packages/` 目录只是运行时查找优先级更高的位置（手工放包才用得到）。
- **全局模式**：没有项目配置时使用，包安装在全局位置。

**包加载优先级**（同名时靠前者胜出）：

1. 标准库（MathLib、OS、File 等）
2. 项目本地包（项目模式下）
3. 全局第三方包
4. 相对路径文件

**全局包目录**默认为 `~/.old8lang/packages/`，统一使用版本化解压目录结构：

```
~/.old8lang/packages/
├── demo_math@1.0.0/
│   ├── o8package.json     # 可通过 main 字段指定入口文件（如 src/index.old8）
│   └── src/index.old8
└── SomeOtherLib@2.1.0/
    └── index.old8
```

**唯一远程包管理器**：Old8Lang 远程包协议唯一绑定 `Old8Lang.PackageManager.Server`（默认 `https://package.old8lang.site`），支持通过以下优先级切换到自建私有实例：

1. CLI 参数 `--registry <地址>`
2. 环境变量 `OLD8LANG_REGISTRY`
3. 项目 `o8package.json` 的 `registry` 字段
4. 全局配置 `~/.old8lang/config.json`（通过 `old8lang registry set <地址>` 设置）
5. 官方默认地址 `https://package.old8lang.site`

包本身的结构要求、`o8package.json` 字段说明见下文 `pack` 命令与 [ADVANCED_TOPICS.md](./ADVANCED_TOPICS.md)。

### DSL 插件配置与加载

原文嵌入语法 `dsl <id> """…"""` 的插件在 `o8package.json` 的 `old8lang.plugins` 中显式启用，
每个插件声明 `packageId`、`entryAssembly` 与 `entryType`，包版本继续写在 `References`，不重复填写：

```json
{
  "name": "demo",
  "old8lang": {
    "plugins": [
      {
        "packageId": "demo.dsl",
        "entryAssembly": "Demo.Dsl.dll",
        "entryType": "Demo.Dsl.PluginFactory"
      }
    ]
  },
  "References": [
    { "PackageId": "demo.dsl", "Version": "^1.0.0" }
  ]
}
```

- `-f` / `-il` / `-vm` / `-compile` / `-execute` 启动时按脚本所在项目查找 `o8package.json`，
  在项目 `packages/` 与 `~/.old8lang/packages/` 中解析**已还原**的包，不自动安装、不联网。
- 版本支持精确版本、`^` 与 `~` 范围；缺失包、缺失入口或入口类型无效会在启动时给出
  「DSL 插件配置无效」并退出，不打印堆栈。
- `-s` 只检查宿主语法，不读取插件配置、不实例化插件；因此缺少插件也能通过语法检查，
  真正运行到该 DSL 时才报 `DSL_PLUGIN_NOT_FOUND`。
- `build-dll`（`--type exe`）会把 `old8lang.plugins` 与 `References` 解析出的插件版本写入产物；
  产物在全新进程按编译时源文件目录解析已还原包，不依赖 `o8package.json` 或编译进程状态。
- 包目录形如 `packages/<packageId>@<version>/`，入口程序集旁可放该插件的普通依赖 DLL
  （如 Sonqelra 适配插件需要 `Sonqelra.Lang.dll`、`Sonqelra.Core.dll`、`Sonqelra.Backends.dll`、
  `Sonqelra.Tablature.dll`）；宿主按包目录解析它们，但不会从包目录加载 `Old8Lang.*` 契约程序集。

### 命令列表

### 🚀 推荐：`publish` - 一键发布命令

**最简单的发布方式！** 自动完成验证、打包、签名并推送到当前配置的 `Old8Lang.PackageManager.Server`。

#### 用法
```bash
old8lang publish [选项]
```

#### 选项
- `-o, --output <目录>` - 本地产物输出目录（默认 `./dist`）
- `-r, --registry <地址>` - 指定目标 `Old8Lang.PackageManager.Server` 地址
- `-k, --api-key <密钥>` - 指定发布用 API Key（也可使用 `OLD8LANG_API_KEY` 或 `old8lang registry set-key`）
- `--local-only` - 仅在本地打包和签名，不上传到远程包仓库
- `--prerelease` - 标记为预发布版本
- `-f, --force` - 覆盖已有本地产物时不提示确认
- `-c, --cert <路径>` - 证书文件路径
- `-p, --password <密码>` - 证书密码
- `--auto-cert` - 自动生成自签名证书（仅用于开发/测试）
- `--cert-name <名称>` - 自动生成证书时的主题名称
- `--cert-email <邮箱>` - 自动生成证书时的电子邮件
- `--no-sign` - 跳过签名步骤（不推荐）
- `--skip-validation` - 跳过发布前验证
- `-h, --help` - 显示帮助信息

#### 发布流程
1. 读取项目配置（`o8package.json`）
2. 验证包结构和元数据
3. 打包为 `.o8pkg` 文件
4. 签名包文件（可选）
5. 上传包及签名到 `Old8Lang.PackageManager.Server`（除非指定 `--local-only`）

#### 示例
```bash
# 基本发布（签名并上传到当前配置的包仓库）
old8lang publish -c my-cert.pfx -p mypassword

# 推送到自建私有包仓库
old8lang publish --no-sign --registry http://localhost:5000 --api-key <KEY>

# 仅本地打包签名，不上传
old8lang publish --local-only --auto-cert --cert-name "Dev Publisher"
```

### `search` - 搜索远程包

在当前配置的 `Old8Lang.PackageManager.Server` 中按关键词搜索包。

```bash
old8lang search math
old8lang search utils --prerelease --registry http://localhost:5000
```

### `registry` - 管理远程仓库地址与 API Key

```bash
old8lang registry get                                  # 查看当前生效仓库与配置来源
old8lang registry set http://localhost:5000            # 设置全局私有仓库地址
old8lang registry set https://pkg.example.com --project # 仅对当前项目生效（写入 o8package.json）
old8lang registry set-key <YOUR_API_KEY>               # 保存 API Key 到 ~/.old8lang/config.json
old8lang registry test                                 # 测试连通性 (/v3/index.json)
old8lang registry reset                                # 重置为官方默认仓库
```

---

### 1. `pack` - 打包命令

将包文件夹打包成 `.o8pkg` 压缩包文件。

#### 用法
```bash
old8lang pack [选项] <源路径>
```

#### 参数
- `<源路径>` - 包文件夹路径（必需）

#### 选项
- `-o, --output <路径>` - 输出文件路径（可选，默认在源路径旁边生成）
- `-v, --validate` - 仅验证包结构，不执行打包
- `-h, --help` - 显示帮助信息

#### 示例
```bash
# 打包到默认位置
old8lang pack ./my-package

# 指定输出路径
old8lang pack ./my-package -o dist/package.o8pkg

# 仅验证包结构
old8lang pack ./my-package -v
```

#### 包结构要求
- 必须包含 `o8package.json` 元数据文件（找不到该文件时才回退查找 `package.json`）
- 建议包含 `lib` 文件夹存放库文件
- 支持的入口文件（优先级）：
  1. `o8package.json` 的 `main` 字段（路径须在包内且文件存在）
  2. `index.old8`
  3. `{packageName}.old8`
  4. `main.old8`

---

### 2. `unpack` - 解包命令

解包 `.o8pkg` 文件到指定目录。

#### 用法
```bash
old8lang unpack [选项] <包文件>
```

#### 参数
- `<包文件>` - .o8pkg 包文件路径（必需）

#### 选项
- `-o, --output <路径>` - 解包目标目录（可选，默认为当前目录下的包名文件夹）
- `-f, --force` - 强制覆盖已存在的目录
- `-h, --help` - 显示帮助信息

#### 示例
```bash
# 解包到默认位置
old8lang unpack package.o8pkg

# 解包到指定目录
old8lang unpack package.o8pkg -o ./extracted

# 强制覆盖已存在的目录
old8lang unpack package.o8pkg -f
```

---

### 3. `sign` - 签名命令

对包文件进行数字签名。

#### 用法
```bash
old8lang sign [选项] <包文件>
```

#### 参数
- `<包文件>` - .o8pkg 包文件路径（必需）

#### 选项
- `-c, --cert <路径>` - 证书文件路径（.pfx 或 .cer）
- `-p, --password <密码>` - 证书密码（用于加密的 .pfx 文件）
- `-o, --output <路径>` - 签名文件输出路径（默认为 `<包文件>.sig`）
- `--auto-cert` - 自动生成自签名证书
- `--cert-name <名称>` - 自动生成证书时的主题名称
- `--cert-email <邮箱>` - 自动生成证书时的电子邮件
- `-h, --help` - 显示帮助信息

#### 示例
```bash
# 使用现有证书签名
old8lang sign package.o8pkg -c my-cert.pfx -p mypassword

# 自动生成证书并签名
old8lang sign package.o8pkg --auto-cert --cert-name "John Doe" --cert-email john@example.com

# 指定签名文件输出路径
old8lang sign package.o8pkg -c my-cert.pfx -o custom.sig
```

#### 签名算法
- **数字签名**: RSA-SHA256
- **哈希算法**: SHA256
- **证书格式**: X.509

---

### 4. `verify` - 验证签名命令

验证包文件的数字签名。

#### 用法
```bash
old8lang verify [选项] <包文件>
```

#### 参数
- `<包文件>` - .o8pkg 包文件路径（必需）

#### 选项
- `-s, --signature <路径>` - 签名文件路径（默认为 `<包文件>.sig`）
- `-v, --verbose` - 显示详细信息
- `-h, --help` - 显示帮助信息

#### 示例
```bash
# 使用默认签名文件验证
old8lang verify package.o8pkg

# 指定签名文件
old8lang verify package.o8pkg -s custom.sig

# 显示详细信息
old8lang verify package.o8pkg -v
```

#### 验证结果
- ✓ **签名验证通过** - 包文件未被篡改，可安全使用
- ✗ **签名验证失败** - 包文件可能已被篡改或签名损坏

---

### 5. `cert` - 证书管理命令

证书管理工具，支持生成、查看和导出证书。

#### 子命令

##### 5.1 `generate` - 生成自签名证书

```bash
old8lang cert generate [选项]
```

**选项**：
- `-n, --name <名称>` - 证书主题名称（必需）
- `-e, --email <邮箱>` - 电子邮件地址（可选）
- `-y, --years <年数>` - 有效期（年，默认 5 年）
- `-o, --output <路径>` - 输出文件路径（默认 `certificate.pfx`）
- `-p, --password <密码>` - 证书密码（用于 .pfx 文件）

**示例**：
```bash
old8lang cert generate -n "John Doe" -e john@example.com -o my-cert.pfx -p mypassword
```

##### 5.2 `info` - 查看证书信息

```bash
old8lang cert info [选项]
```

**选项**：
- `-c, --cert <路径>` - 证书文件路径（必需）
- `-p, --password <密码>` - 证书密码（用于加密的 .pfx 文件）

**示例**：
```bash
old8lang cert info -c my-cert.pfx -p mypassword
```

##### 5.3 `export` - 导出证书

```bash
old8lang cert export [选项]
```

**选项**：
- `-c, --cert <路径>` - 输入证书文件路径（必需）
- `-o, --output <路径>` - 输出文件路径（必需）
- `-p, --password <密码>` - 输入证书密码
- `--out-password <密码>` - 输出证书密码（仅适用于 .pfx）

**示例**：
```bash
# 导出为公钥格式（.cer）
old8lang cert export -c my-cert.pfx -p mypassword -o public-cert.cer
```

---

## 调试和性能分析命令

> **先读这一段**（2026-10-09 逐条实测）：本节命令的名称与参数以下文为准。
> 早期文档里出现过的 `debug-breakpoint`、`debug-control`、`(old8lang-debugger)` 提示符、
> `profile <文件> -o report.json -f html` 等写法**都不存在**。
> 另外，**解释器侧与虚拟机侧各有一套调试 / 性能工具**：本节命令面向解释器；
> 虚拟机侧的入口是 `-vm <文件> --debug-session --break <行号>`（调试）、
> `--profile`（性能统计）与 `--disasm`（反汇编），见 §4 虚拟机模式。
> （详见 [MODE_SUPPORT.md](./MODE_SUPPORT.md#虚拟机模式)）。

### 1. `debug-start` - 启动调试会话

```bash
old8lang debug-start <文件路径>
```

**没有选项**：不接受 `-m` / `-p` / `--break-on-start` 之类的参数。
语义是「挂上调试器把文件跑一遍」——程序会**同步执行到结束**，然后命令返回。

```bash
dotnet run --project apps/Old8Lang.App -- debug-start app.old8
```

### 2. `debug-bp` - 断点管理

```bash
old8lang debug-bp <子命令> [参数]
```

| 子命令 | 说明 |
|--------|------|
| `add <文件> <行号> [条件]` | 添加断点 |
| `func <函数名>` | 添加函数断点 |
| `list` | 列出所有断点 |
| `remove <断点ID>` | 移除断点 |
| `clear` | 清除所有断点 |

### 3. `debug` - 调试控制

```bash
old8lang debug <命令>
```

| 命令 | 说明 |
|------|------|
| `continue` | 继续执行 |
| `step` / `stepinto` | 单步进入 |
| `stepover` | 单步跳过 |
| `stepout` | 单步跳出 |
| `pause` | 暂停执行 |
| `stop` | 停止调试 |

> ⚠️ **`debug-bp` 与 `debug` 目前无法从命令行实际使用。** 两者都要求「进程内已经初始化过调试器」，
> 而唯一的初始化入口 `debug-start` 会立刻把程序跑完；独立执行时它们直接报错：
>
> ```
> $ Old8Lang.App debug-bp list
> 错误: 调试器未初始化
> ```
>
> 断点与单步的**引擎能力是真实存在且有测试覆盖的**：`tests/Old8Lang.Tests.Backends/Interpreter/Diagnostics/` 下的
> `BreakpointManagerTests`、`CallStackTests`、`VariableWatcherTests` 等 22 个用例全部通过，
> 执行路径会在命中断点时经 `DebuggableInterpreter` 回调。缺的是把它们串起来的 CLI 工作流。
>
> 目前实际可用的调试手段是 `debug-start` 配合 `PrintLine` 打印中间结果。
> 语言里**没有 `debugger` 语句**（写 `debugger` 会报 `语法错误：表达式 'debugger' 不能作为独立语句使用`）。

### 4. `profile` - 性能分析

```bash
old8lang profile <子命令> [参数]
```

| 子命令 | 说明 |
|--------|------|
| `start <文件> [名称]` | 登记一个分析会话（**不会执行该文件**） |
| `stop` | 结束会话并输出摘要 |
| `status` | 查看当前会话状态 |
| `clear` | 清除会话 |

没有 `-o`、`-f`、`-m`、`--samples`、`--include-memory`、`--include-gc` 这些参数。

> ⚠️ **`profile` 目前无法产出有效数据。** 没有任何执行路径调用
> `ProfilerManager.RecordFunctionStart` / `RecordFunctionEnd`，因此 `profile stop` 的
> 函数调用总数恒为 0，永远输出「性能分数 100.0/100 (A) · 未发现明显性能瓶颈」——
> 一个恒真的空报告。此外 `ProfilerService` 是进程内静态单例，
> 跨进程调用 `profile start` 与 `profile stop` 不会共享同一个会话。

### 5. 性能测量：用 `--perf`

`-f`、`-il`、`-vm` 三种执行模式都支持同一组性能参数（见[性能指南](./PERFORMANCE_GUIDE.md#性能分析工具)）：

```bash
# 基础监控：执行时间、内存/累计分配、GC、变量查找次数、缓存命中率、对象池统计
dotnet run --project apps/Old8Lang.App -- -f app.old8 --perf

# 详细监控（含函数级指标）
dotnet run --project apps/Old8Lang.App -- -il app.old8 --perf-detailed

# 报告写入文件（按扩展名选择 text/json/csv/markdown）
dotnet run --project apps/Old8Lang.App -- -vm app.old8 --perf --perf-output report.md
dotnet run --project apps/Old8Lang.App -- -f app.old8 --perf --perf-output report.json

# profile 子命令停止会话时也可输出报告
old8lang profile stop --perf --perf-output profile.md
```

- 参数写在**文件名之后**；JSON 为无 BOM 的合法 UTF-8。
- `-f` 的报告基于 `PerformanceMonitor`：`--perf-detailed` 会统计解释执行路径中的用户函数调用次数、耗时与线程分配，并每 50ms 采样托管堆，`report.json` 的 `functionMetrics`/`memoryHistory` 可被 VS Code 面板直接消费。
- `-vm` 的 `--perf-output` 现在也输出统一格式（text/json/csv/markdown），并把 `VMProfiler` 的函数耗时、调用次数与分配并入 `functionMetrics`；不加 `--perf-output` 时仍打印 VM 专属的函数表 + 指令 Top 20 + 运行时内存段。
- `-il` 在 `--perf` 时也会为同步命名函数（`func` 定义）发射入口/出口埋点，输出调用次数、耗时与线程分配排行；类方法、lambda、异步与跨线程调用暂不计入。
- `profile stop --perf` 的函数表依赖 `RecordFunctionStart/End` 埋点；命令行 `-f/-il` 路径改用解释器函数调用统计，`profile` 守护路径仍可能为空。

### 6. 调试与性能的实操建议

- **调试**：`debug-start` 只是「带调试器跑一遍」，实际排查以 `PrintLine` 打印中间结果为主。
- **性能**：先用 `--perf` 拿到执行时间、缓存命中率与对象池统计；确有必要再用
  [BenchmarkDotNet 套件](./PERFORMANCE_GUIDE.md#benchmarkdotnet-基准测试)做精确测量。
  虚拟机侧的性能评估走 `--vm-report-quick` / `--vm-report-nightly`。
- **不要**照搬早期文档中的 `debug-breakpoint` / `debug-control` / `debug-start -m vm` /
  `profile -f html` 等写法——这些接口不存在。
---

## 完整工作流示例

### 🌟 场景 0: 使用 publish 命令快速发布（推荐）

```bash
# 进入项目目录
cd my-package

# 一键发布（使用现有证书）
old8lang publish -c my-cert.pfx -o ./release

# 或者首次发布时自动生成证书
old8lang publish --auto-cert --cert-name "John Doe" --cert-email john@example.com

# 发布文件自动生成在 dist 或指定目录：
# - my-package.1.0.0.o8pkg
# - my-package.1.0.0.o8pkg.sig
```

**优势**: 一条命令完成所有步骤，自动验证、打包、签名！

---

### 场景 1: 手动打包并签名发布包（高级用户）

```bash
# 1. 创建包文件夹（假设已有 o8package.json）
cd my-package

# 2. 验证包结构
old8lang pack . -v

# 3. 打包
old8lang pack . -o ../my-package.1.0.0.o8pkg

# 4. 生成证书（首次）
old8lang cert generate -n "Package Publisher" -e publisher@example.com -o publisher.pfx

# 5. 签名包
old8lang sign ../my-package.1.0.0.o8pkg -c publisher.pfx

# 6. 验证签名
old8lang verify ../my-package.1.0.0.o8pkg -v

# 7. 发布文件
# - my-package.1.0.0.o8pkg
# - my-package.1.0.0.o8pkg.sig
```

### 场景 2: 验证并安装包

```bash
# 1. 下载包和签名文件
# - downloaded-package.o8pkg
# - downloaded-package.o8pkg.sig

# 2. 验证签名
old8lang verify downloaded-package.o8pkg -v

# 3. 如果验证通过，解包
old8lang unpack downloaded-package.o8pkg -o ~/.old8lang/packages/package-name

# 4. 安装依赖（如果需要）
cd ~/.old8lang/packages/package-name
old8lang install
```

### 场景 3: 证书管理

```bash
# 1. 生成开发证书
old8lang cert generate -n "Dev Certificate" -e dev@company.com -o dev-cert.pfx -y 1

# 2. 查看证书信息
old8lang cert info -c dev-cert.pfx

# 3. 导出公钥（用于分发）
old8lang cert export -c dev-cert.pfx -o dev-cert-public.cer

# 4. 生成生产证书（长期有效）
old8lang cert generate -n "Production Certificate" -e production@company.com -o prod-cert.pfx -y 10
```

---

## 安全最佳实践

### 证书管理
1. **使用强密码保护 .pfx 文件**
   ```bash
   # 使用复杂密码
   old8lang cert generate -n "My Name" -o cert.pfx -p "MyStr0ng!P@ssw0rd"
   ```

2. **定期更新证书**
   - 开发环境：1 年有效期
   - 生产环境：5-10 年有效期
   - 在证书到期前更新

3. **妥善保管私钥**
   - 不要将 .pfx 文件提交到版本控制系统
   - 使用安全的密钥管理服务
   - 限制证书文件的访问权限

### 包签名
1. **始终签名发布的包**
   ```bash
   old8lang sign package.o8pkg -c production-cert.pfx
   ```

2. **验证第三方包**
   ```bash
   # 安装前验证
   old8lang verify third-party-package.o8pkg -v
   ```

3. **检查证书信息**
   - 验证签名者身份
   - 检查证书有效期
   - 确认证书颁发者

### 包完整性
1. **保持签名文件与包文件配对**
   ```
   package.o8pkg
   package.o8pkg.sig  ← 必须一起分发
   ```

2. **验证包的校验和**
   - 包元数据中包含 SHA256 校验和
   - 签名验证会自动检查完整性

---

## 错误处理

### 常见错误及解决方案

#### 1. 包结构验证失败
```bash
错误: 包结构验证失败: Missing required file: o8package.json
```
**解决方案**: 确保包文件夹中存在 `o8package.json` 文件（旧包可继续用 `package.json`，但新包以 `o8package.json` 为准）。

#### 2. 证书密码错误
```bash
错误: 无法加载证书
```
**解决方案**: 检查证书密码是否正确，或使用交互式输入密码。

#### 3. 签名验证失败
```bash
✗ 签名验证失败
可能的原因:
  1. 包文件已被篡改
  2. 签名文件损坏
  3. 签名与包文件不匹配
```
**解决方案**:
- 重新下载包和签名文件
- 联系包发布者确认
- 不要使用未验证通过的包

#### 4. 证书已过期
```bash
⚠ 警告: 签名证书已过期
```
**解决方案**:
- 联系包发布者获取新版本
- 如果是自己的证书，重新生成并重新签名

---

## 配置文件

### o8package.json 示例

```json
{
  "description": "My awesome package",
  "author": "John Doe <john@example.com>",
  "license": "MIT",
  "tags": ["utility", "helper"],
  "old8lang": {
    "version": "^1.0.0",
    "runtime": "interpreter",
    "environments": {}
  },
  "main": "index.old8",
  "scripts": {
    "start": "run index.old8"
  },
  "Version": "1.0.0",
  "ProjectName": "my-package",
  "Framework": "interpreter",
  "Sources": [],
  "References": [
    { "PackageId": "another-package", "Version": "^1.0.0", "IsDevDependency": false },
    { "PackageId": "test-framework", "Version": "^2.0.0", "IsDevDependency": true }
  ],
  "InstallPath": "packages"
}
```

> 键名大小写是现状：`description`/`author`/`license`/`tags`/`projectUrl`/`registry`/`old8lang`/`main`/`scripts`
> 为小写驼峰（`ProjectConfig` 上的 `JsonPropertyName`），`Version`/`ProjectName`/`Framework`/`Sources`/`References`/`InstallPath`
> 沿用包管理库的 PascalCase 序列化。包名写在 `ProjectName`；`pack` 与 `publish` 也识别 `id` 和 `name`，同时存在时依次取 `id`、`ProjectName`、`name`。依赖写在 `References`，不是 `dependencies`。

---

## 相关文档

- [包开发与发布指南](./ADVANCED_TOPICS.md#包开发和发布指南) - 包结构、`o8package.json` 配置、依赖管理与发布
- [环境配置](./ENVIRONMENT_GUIDE.md) - `o8package.json` 环境段与 `.old8env` 变量加载

---

## 附录

### 文件扩展名

| 扩展名 | 说明 |
|--------|------|
| `.o8pkg` | Old8Lang 包文件（ZIP 压缩格式） |
| `.sig` | 包签名文件（JSON 格式） |
| `.pfx` | 包含私钥的证书文件（需要密码保护） |
| `.cer` | 公钥证书文件（可公开分发） |
| `.old8` | Old8Lang 源代码文件 |

### 默认路径

| 描述 | 默认路径 |
|------|----------|
| 全局包目录 | `~/.old8lang/packages/` |
| 项目包目录 | `<项目根目录>/packages/` |
| 包配置文件 | `o8package.json`（兼容 `package.json`） |
| 包入口 | `o8package.json` 的 `main` 字段 |

### 支持的证书格式

- **PFX/PKCS#12** (`.pfx`) - 包含私钥和公钥，需要密码保护
- **X.509 Certificate** (`.cer`, `.crt`) - 仅包含公钥，可公开分发
- **PEM Format** - 文本格式，支持导入导出

---

## 性能监控和基准测试

Old8Lang 提供了内置的性能监控工具，用于分析和优化代码性能。

### 性能基准测试

运行完整的性能基准测试套件：

```bash
dotnet run --project Old8Lang.Benchmarks --configuration Release

# VM Quick 基准与报告（PR 场景）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-quick

# VM Nightly 基准与报告（夜间场景；出现性能 FAIL 时退出码为 1）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-nightly

# 其他 VM 命令
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-extended
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-extended
```

**测试内容**:
- 词法分析性能（简单/中等/复杂代码）
- 语法分析性能（各种语法结构）
- 大型文件解析（500/3000/5000 行）
- 内存使用和 GC 收集

**输出示例**:
```
| Method                                 | Mean           | Allocated  |
|--------------------------------------- |---------------:|-----------:|
| 'Tokenize Simple Code'                 |       890.0 ns |    2.38 KB |
| 'Tokenize Medium Code'                 |     2,024.3 ns |    4.88 KB |
| 'Tokenize Large File'                  |    42,124.0 ns |   76.82 KB |
| 'Tokenize Small Script (500 lines)'    |   218,728.9 ns |  581.41 KB |
| 'Tokenize Medium Project (3000 lines)' | 1,605,900.2 ns | 4210.93 KB |
| 'Tokenize Large Script (5000 lines)'   | 2,367,247.5 ns | 4982.22 KB |
```

### 性能验证

运行性能验证测试（快速检查）：

```bash
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --filter "FullyQualifiedName~PerformanceValidator"
```

**验证内容**:
- 小型脚本（500行）< 100ms
- 中型项目（3000行）< 500ms
- 大型脚本（5000行）< 800ms
- StringCache 命中率 > 50%

### 内存泄漏检测

运行内存泄漏检测测试：

```bash
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --filter "FullyQualifiedName~MemoryLeakTest"
```

**测试内容**:
- 连续解析 100 个脚本后内存释放
- 对象池归还逻辑（CharBufferPool, TokenListPool）
- StringCache 大小限制

### 使用性能监控 API

在代码中使用性能监控 API：

```csharp
using Old8Lang.LangParser;

// 方法 1: 高性能解析（无额外开销）
var tokens = LangTokenizer.TokenizeOptimized(code);

// 方法 2: 带性能指标的解析
var (tokens, metrics) = LangTokenizer.TokenizeWithMetrics(code);

// 输出性能指标
Console.WriteLine(metrics.ToString());
/*
输出示例:
解析性能指标:
- 词法分析: 218ms
- 语法分析: 0ms
- 总时间: 218ms
- Token 数量: 2833
- 源代码长度: 500 字符
- Token/秒: 12990
- 字符/秒: 2293
- 内存分配: 1.23 KB
- 峰值内存: 4.87 MB
- GC 收集: Gen0=0, Gen1=0, Gen2=0
*/

// 访问具体指标
Console.WriteLine($"解析速度: {metrics.TokensPerSecond:F0} tokens/秒");
Console.WriteLine($"内存使用: {metrics.PeakMemoryUsageBytes / 1024.0 / 1024.0:F2} MB");
Console.WriteLine($"GC 收集: Gen0={metrics.GCGen0Collections}");
```

### 性能优化建议

**选择合适的执行模式**:
- 开发/调试：解释模式 (`-f`) - 快速启动
- 生产环境：IL 模式 (`-il`) - 高性能
- 跨平台分发：VM 模式 (`-vm`) - 字节码

**优化代码结构**:
- 避免深层嵌套（递归深度限制 500 层）
- 减少重复字符串（利用 StringCache）
- 使用简洁的表达式

**监控性能指标**:
- 定期运行基准测试
- 监控内存使用和 GC 收集
- 使用 TokenizeWithMetrics 分析瓶颈

### 性能目标

Old8Lang 解析器的性能目标：

| 场景 | 目标时间 | 实际性能 | 状态 |
|------|---------|---------|------|
| 小型脚本（500行） | < 100ms | 126ms | ⚠️ 接近目标 |
| 中型项目（3000行） | < 500ms | 32ms | ✅ 快 15.6 倍 |
| 大型脚本（5000行） | < 800ms | 30ms | ✅ 快 26.7 倍 |
| 内存使用（5000行） | < 50MB | 4.87MB | ✅ 减少 90.3% |
| GC 收集 | 减少 40% | 减少 100% | ✅ 零收集 |

---

## 获取帮助

```bash
# 查看所有命令
old8lang -h

# 查看特定命令帮助
old8lang pack -h
old8lang sign -h
old8lang verify -h
old8lang cert -h

# 查看子命令帮助
old8lang cert generate -h
```

## 反馈与贡献

如有问题或建议，请访问项目仓库。
