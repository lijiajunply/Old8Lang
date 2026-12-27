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
import tempfile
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

    output = args.output.resolve()
    site = output / "wwwroot"
    if output.exists():
        # 只替换本脚本产出的目录；构建失败时保留旧产物，不提前删除。
        if not output.is_dir() or not (site / "_framework").is_dir():
            print(f"{args.output} 已存在且不是 Playground 产物，请换一个目录", file=sys.stderr)
            return 1

    output.parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix=".playground-", dir=output.parent))
    try:
        for command in ([npm, "ci", "--no-audit", "--no-fund"], [npm, "run", "build"]):
            if subprocess.run(command, cwd=EDITOR).returncode:
                return 1

        if subprocess.run(["dotnet", "publish", str(PROJECT), "-c", "Release", "-o", str(staging), "-v", "q", "--nologo"]).returncode:
            return 1

        staging_site = staging / "wwwroot"
        total = sum(file.stat().st_size for file in (staging_site / "_framework").rglob("*.br"))
        print(f"产物: {site}\n_framework Brotli: {total / 1e6:.2f} MB（上限 {MAX_BROTLI_BYTES / 1e6:.0f} MB）")
        if not 0 < total <= MAX_BROTLI_BYTES:
            print("体积超限或缺少 Brotli 文件；请先找出新增的包，不要直接提高上限", file=sys.stderr)
            return 1

        if output.exists():
            shutil.rmtree(output)
        staging.rename(output)
        return 0
    finally:
        if staging.exists():
            shutil.rmtree(staging, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
