# 测试与验收记录：Docs 与实现同步

日期：2026-11-28
仓库 HEAD：1435d197（工作区仅本次文档改动）
改动范围：`Docs/` 下 15 个文件（14 个 Markdown + 1 个 EBNF）与 `changes/Todo.md`；未改任何代码。

## 1. 验收命令与结果

| 检查项 | 命令 | 结果 |
|--------|------|------|
| 构建基线（改动前） | `dotnet build Old8Lang.sln` | 成功，0 错误（2 个既有 CS8604 警告） |
| 构建复验（改动后） | `dotnet build Old8Lang.sln -v q --nologo` | **成功，0 警告 0 错误**（增量构建） |
| 文档内链接与锚点 | 自写脚本：抽取全部 `[text](path#anchor)`，按 GitHub 规则生成标题 slug（含重复标题 `-1` 后缀、大小写不敏感） | **0 处失效**（改动前 10 处失效，其中 4 处为锚点、6 处为指向已归档 change/不存在报告的路径） |
| 程序集数量 | `grep -c '^Project(' Old8Lang.sln` | 22，与 `AGENTS.md` / `ARCHITECTURE.md` 一致 |
| 编译器脚本用例 | `cd TestFiles && ./run_compiler_tests.sh` | `Total: 155 / Passed: 155 / Failed: 0`（后台 job `bash-fddb5d3308ec4e76`，exit 0） |
| 测试文件计数 | `find TestFiles/<套件> -name '*.old8' \| wc -l` | SyntaxTests 90 / InterpreterTests 188 / CompilerTests 155 / VirtualMachine 80，与 `MODE_SUPPORT.md` 测试覆盖表一致 |
| `o8package.json` 真实格式 | 在 `/tmp/o8init_probe` 执行 `old8lang init -y` 并读生成文件 | 键名与结构已按实测写入 `CLI_GUIDE.md`、`ADVANCED_TOPICS.md` |
| extern 提供者行为 | 临时 `.old8` 实测 `extern "C#:System" Math { func Pow(...) }`（`-f` 输出 1024）、`extern "Old8LangLib" MathLib Sqrt sqrt`（输出 4）、`extern "Math.dll" ...`（语法通过、运行期异常） | 结论已写入 `Old8Lang_Grammar.md` §5.14 复核说明 |

> 说明：本次是文档同步，不新增功能，因此没有新增单元测试；上面的脚本与语言改动均为只读核实用途，
> 临时 `.old8` 与临时工程建在 `/tmp`，未进入仓库。

## 2. 逐文件修正摘要

- **ARCHITECTURE.md**（约 35 处）：依赖版本（CodeAnalysis 5.12.0、YamlDotNet 18.1.0 等）、模式对比表、
  标准库组件清单、测试目录、AST 节点表（删除不存在的 `LiteralExpression`/`BinaryExpression` 等，改真实节点）、
  基类示例（`LangExpression`/`OldStatement` 只有 `Position` 与 `Accept`）、解析流程与解析器清单、
  `LangTokenType` 枚举摘录、递归下降示例与优先级表、类型系统签名、外部库与项目依赖表、`Reports/` 说明。
- **ADVANCED_TOPICS.md**（约 40 处）：Extern 章按 4 个提供者重写（新增 CSharpDll 节，删除「重构前后」伪代码，
  改为真实执行路径）、包管理章按 `o8package.json` 实测格式重写、Visitor 章改为真实返回类型与自定义 Visitor 写法、
  `switch` 示例改为真实五步链路、标准库注册改为 `StandardLibraryModuleDescriptor`、JIT 示例改用真实 API。
- **Old8Lang_Grammar.md**：关键字表（68 个 `KeywordType`，`spawn` 改为全局函数说明）、运算符优先级 11 层、
  match 7 类模式、10 处模式标记按矩阵对齐、§5.14 复核说明改为实测结论。
- **Old8Lang.ebnf**：KEYWORDS 重建、parameter/genericParameter/class `with`/interface 无体方法、
  extern 产生式重写、表达式链按解析器重写（删除 `rangeExpression`）、match 产生式补全。
- **MODE_SUPPORT.md**：归档路径前缀、「装饰器 IL」「Assert VM」「集合打印 VM」修正行与正表对齐、
  性能分析器/反汇编器改为三模式实测现状、已知限制第 10 条重写、删除 3 处不存在的报告路径、154→155。
- **LANGUAGE_FEATURES.md**：模式矩阵 6 行按矩阵修正、泛型支持整节改为「三种模式都支持」、
  类型注解说法与运算符重载限制修正。
- **API_REFERENCE.md / API_Mode_Comparison.md**：Math 53、Csv 11（补 `ReadCsvAsDictionary`）、Time 25（补 3 个别名）、
  `.Length` 属性、`Merge` 返回值、`GetClassInfo` 的 VM 差异；模式对比改为 `InstanceMethodRegistry` 实际机制。
- **CLI_GUIDE.md / ENVIRONMENT_GUIDE.md**：命令与选项、`o8package.json` 示例、`install` 装全局、
  `--perf-output` 按扩展名、`.old8env.local` 只写不读、环境级 runtime/dependencies/scripts 的现状。
- **DEVELOPER_TOOLS.md / PERFORMANCE_GUIDE.md**：profile 子命令与跨进程限制、阈值属性名与所属类型、
  vsix 0.3.0、递归上限 200 与 `RecursionError`、删除不存在的性能文档引用。
- **DEVELOPMENT_WORKFLOW.md**：`IVisitor` 手写 + 生成部分的分工、只有 `StatementParser`/`PrimaryParser` 拆多文件。
- **FAQ.md**：`ToString` 别名、`JsonDeserialize`/`JsonSerialize`、`debug-start`、泛型类支持、测试脚本需先 `cd TestFiles`。
- **changes/Todo.md**：5 处指向不存在 change 的链接改为 `../archive/...` 或纯文本（与文件开头免责说明一致）。

## 2.1 复核子代理二轮意见的处理

第二轮只读复核提出 12 条，逐条核对后全部成立并已修正：

1. `Old8Lang.ebnf` 单函数 extern 形式重复了一个 `func`（`externFuncDecl` 自带 `func`）——改为 `externBody = externFuncDecl | "{" ... "}"`。
2. `externStatement` 把 `className` 排在 `callingConvention` 之前，实际解析器先试约定、类名只在 `C#:` 前缀下生效——改为 `( callingConvention | className )?` 并加注释。
3. 上一轮误删了仍被解析器接受的 `nativeStatement` 旧写法（`extern "dll" Class -> "alias"`、`Class *`、`Class { a, b }`、`Class as A`、`Class method alias`）——已补回 `nativeBody` 产生式（依据 `StatementParser.Main.cs:255-303`、`StatementParser.ImportAndNative.cs:321,343`）。
4. `ENVIRONMENT_GUIDE.md` 环境依赖节说「install/restore 只装顶层 dependencies」——实际读的是 `References`，`dependencies` 键无任何读取点；整节改写为 `References` 示例并注明按环境拆依赖未实现（依据 `InstallCommand.cs:160,172`、`RestoreCommand.cs:67-68`）。
5. `CLI_GUIDE.md` 模式表「泛型支持」IL 由 ❌ 改 ✅（与 `MODE_SUPPORT.md:215,230` 一致），并删掉「需要动态特性（泛型…）」与「不支持泛型函数和类」。
6. 模式表「Python 互操作」VM 由 ✅ 改 ❌（`MODE_SUPPORT.md:283`）。
7. 模式表「性能分析」由「无 | 无 | ✅」改 `✅ | ✅ | ✅`（`-f`/`-il`/`-vm` 均有入口）。
8. IL 要求改「函数参数与返回值需要类型注解（简单情况可由类型推断补全）」。
9. `ADVANCED_TOPICS.md` 的 `init` 配置补全 `scripts` 四条（start/test/dev/prod）。
10. `CLI_GUIDE.md` 的 `scripts` 示例去掉 `old8lang ` 前缀（脚本执行器只认 `-s`/`-f`/`-il`/`-c`/`run`）；顺带实测确认 `init` 模板带前缀会报
    `错误: 脚本中的命令 'old8lang' 未找到或不支持`，已把该实现缺陷记入 `changes/Todo.md`，文档按可用写法给出并加说明。
11. `ADVANCED_TOPICS.md` 的 `package.json` 回退说明改为「仅打包/解包读元数据时回退，项目配置只认 `o8package.json`」。
12. `API_REFERENCE.md` 的 Time 兼容别名由「3 个」改为「兼容性方法共 5 个，其中 4 个纯别名」。

复核中对 `init -y` 写出键名大小写、`-f --perf` 是否真的产出报告两项标注「无法确证」：前者已在本轮用 `/tmp/o8init_probe` 实跑 `init -y` 逐字确认，后者本轮不重跑，文档仅表述「支持同一组性能参数」，未断言报告内容。

## 3. 未处理 / 保留现状

- `Docs/CHANGELOG.md` 提到的 `Old8Lang.PackageManager.Server` 是独立服务端仓库，本仓库内不存在，属正常，不改。
- `changes/Todo.md` 中 70 余处以反引号引用、但仓库未保留报告的 change 名：文件开头已说明「历史清单，报告未随仓库保留」，不逐条改。
- `Docs/examples/instance_method_overload_demo.old8` 未在 `Docs/README.md` 的快速开始中列出（只列 3 个），属内容取舍，未改。
- 文档中「性能数据」类表述（`PERFORMANCE_GUIDE.md` 的基准数字）来自历史 benchmark 记录，本次不重跑基准，未改动数字。

## 4. 结论

`Docs/` 的事实性断言（路径、命令与参数、程序集与依赖、API 签名与数量、模式支持标记、交叉引用锚点）
已与当前实现一致；链接与锚点 0 失效，构建 0 错误 0 警告，编译器脚本用例 155/155 通过。
