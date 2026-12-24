#!/usr/bin/env python3
"""打包编辑器并发布在线 Playground，再检查首次加载体积。需要 Node.js。

用法：
  python3 tools/publish_playground.py [--output 目录]

产物是 <输出目录>/wwwroot 下的纯静态文件。退出码：0 成功；1 构建失败或体积超限。
"""
from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
PROJECT = REPO / "apps" / "Old8Lang.Playground"
EDITOR = PROJECT / "editor"
DEFAULT_OUTPUT = REPO / "tests" / "artifacts" / "playground"
MAX_BROTLI_BYTES = 6_000_000


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    args = parser.parse_args()

    npm = shutil.which("npm")
    if npm is None:
        print("找不到 npm：打包编辑器需要 Node.js", file=sys.stderr)
        return 1

    site = args.output / "wwwroot"
    if args.output.exists():
        # 文件名带内容指纹，旧文件不会被覆盖，必须先清空；只清理本脚本产出的目录。
        if not (site / "_framework").is_dir():
            print(f"{args.output} 已存在且不是 Playground 产物，请换一个目录", file=sys.stderr)
            return 1
        shutil.rmtree(args.output)

    for command in ([npm, "ci", "--no-audit", "--no-fund"], [npm, "run", "build"]):
        if subprocess.run(command, cwd=EDITOR).returncode:
            return 1

    if subprocess.run(["dotnet", "publish", str(PROJECT), "-c", "Release", "-o", str(args.output), "-v", "q", "--nologo"]).returncode:
        return 1

    total = sum(file.stat().st_size for file in (site / "_framework").glob("*.br"))
    print(f"产物: {site}\n_framework Brotli: {total / 1e6:.2f} MB（上限 {MAX_BROTLI_BYTES / 1e6:.0f} MB）")
    if not 0 < total <= MAX_BROTLI_BYTES:
        print("体积超限或缺少 Brotli 文件；请先找出新增的包，不要直接提高上限", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
