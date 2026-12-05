# A1 起点身份清单：2026-12-05（第三轮）

## 源码与补丁

- 提交：`b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`（master，与 origin/master 一致）
- HEAD tree：`515595db71304631e6292c93a7f1d4807d8efadd`
- 工作区：仅 `.qoder/` 未跟踪（会话临时目录，不参与构建）；无已跟踪文件改动
- 源码摘要：`git ls-files -z | xargs -0 shasum -a 256 | shasum -a 256` 结果见 `source-digest.txt`

## 构建配置

- 构建 1：`dotnet build Old8Lang.App -c Debug` → 成功，0 警告 0 错误（`baseline/build-debug-app.log`）
- 构建 2：`dotnet build Old8Lang.sln -c Release` → 成功，0 警告 0 错误（`baseline/build-release-sln.log`）
- Debug App DLL：`Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll`
- Release 二进制 SHA-256：
  - App：`cf6b7273c64840a94cf2c2d236457bf4c532c8d2c575a00205c35bc228a18ab5`
  - Benchmarks：`4ff8fe74831dbce1dc720db23ad133e97fd8b14d93483837ea9b21f54b0e8a0f`
  - Tests：`6e2ef285775d227c78549881c98299ceab535c0fb73e455a03ea526e263431c5`

## 运行环境

- SDK：11.0.100（项目目标 `net10.0`）
- 运行时：Microsoft.NETCore.App 10.0.0 / 11.0.0（`dotnet --list-runtimes`）
- OS：macOS 27.2.1（Build 26B131），arm64，Apple M4
- 内存：17179869184 B（16 GiB）
- 电源：AC Power
- 采集时负载：`21:49 up 23:31, 2 users, load averages: 11.30 5.17 2.91`（构建刚结束）

## 远程 CI

- `gh run list --commit b16e21ae... --json ...` 返回 `[]`：当前提交没有任何远程 workflow run。
- 记录为「远程 run 待执行」，本轮不触发推送或自动发布。

## B1 修复版本（工作区补丁，2026-12-05）

- 基线仍为提交 `b16e21ae...`；B1 修复以未提交工作区补丁形式存在。
- 补丁文件：`b1-working-tree.patch`（`git diff` 覆盖 VirtualMachine/Runtime/Tests/Todo，291 行），SHA-256 `1d2371d8b11959b6e5c97002d1d044bd60d0f017a4056c67e304fc6cee533e13`。
- 修复后 Release 二进制 SHA-256：
  - Runtime：`d5ead36dce08e8f3bed41ddb114e7297e0ecacbc28ac6133a637ade6d4bb73fe`
  - VirtualMachine：`8e1535585eed74aac1a8c899630bb067a91e1fcead9a4c448fa61663d76a4fc6`
  - Tests：`b7645f7a3a805382728e1acf78a2e80a0bc849f67cc67148fe111bd810398abb`
  - App：`cf6b7273...` 未变（仅依赖程序集变化）
- Debug App 为修复后重建（四套 `.old8` 后置门禁使用）；Debug 二进制不做跨版本对比。

## A1 起点头规范路径 worktree（起点性能门禁，2026-12-05）

- 路径：`/private/tmp/o8lang-a1-baseline`（canonical，非 `/tmp` 符号链接）；`git rev-parse HEAD` = `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`，`git status --short` 为空。
- 构建：`dotnet build Old8Lang.sln -c Release` 与 `dotnet build Old8Lang.App -c Debug` 均 0 警告 0 错误，`REL_BUILD_EXIT=0`、`DBG_BUILD_EXIT=0`；日志 `baseline/worktree-build-canonical.log`。
- Release 二进制 SHA-256（worktree 独立构建；与主工作区同提交构建的字节不同，原因是 PE CodeView 调试目录内嵌 PDB 路径，属路径依赖，不代表源码差异）：
  - App：`dfc3cd0e34eeb10166c9dc8150da7579c8a5005bef659f2eaf87d3ec952c66ae`
  - Benchmarks：`8de0ffe607fbe1e3001d0d626d1342f568f77cacda425f21491a88cc04fb7f5a`
  - Tests：`f5bda69588fb8122acf6d815205240b459471c1f8767d92729499bb2264bd461`
  - Runtime：`8c65c697a9325b5b8899917d0ad332cad42036090a16faf0c495eaa89b5423bd`
  - VirtualMachine：`2a88e8956940d00d5c405c0aa1fd0d1903d85a0980ef20bfddd7c5ac8fa5c95b`
- 首次尝试使用 `/tmp/o8lang-a1-baseline`（指向 `/private/tmp` 的符号链接）：MSBuild 项目引用身份不一致，Benchmarks `deps.json` 缺少 `Old8Lang.Hosting`，性能档在缺失 Debug App 时回退 `dotnet run`（Python CLI 用例 907.6 s）后 VM 栈溢出中止（157 通过），跨模式/realworld 均 exit 134。该轮判定为环境失效，原始日志保留在 `baseline/prefix-performance.log`；规范路径清理重建后重新执行构建与全部起点采集。

## 采集命令

```bash
git rev-parse HEAD
git rev-parse HEAD^{tree}
git status --porcelain=v1
dotnet --version
dotnet --list-runtimes
uname -m && sysctl -n machdep.cpu.brand_string && sysctl -n hw.memsize
sw_vers && pmset -g batt && uptime
shasum -a 256 Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll \
  Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll \
  Old8Lang.Tests/bin/Release/net10.0/Old8Lang.Tests.dll
gh run list --commit $(git rev-parse HEAD) --json databaseId,status,conclusion,workflowName,createdAt
```
