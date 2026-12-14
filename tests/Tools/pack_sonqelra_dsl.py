#!/usr/bin/env python3
"""把 Sonqelra DSL 适配插件与 Sonqelra 运行库组装成已还原包目录。

产物布局满足宿主包加载约定：
    <output>/Old8Lang.SonqelraDsl@0.1.0/
        Old8Lang.SonqelraDsl.dll
        Sonqelra.Lang.dll
        Sonqelra.Core.dll
        Sonqelra.Backends.dll
        Sonqelra.Tablature.dll

适配插件不引用 Sonqelra 源码；Sonqelra DLL 来自相邻仓库的构建输出。
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

PACKAGE_ID = "Old8Lang.SonqelraDsl"
PACKAGE_VERSION = "0.1.0"
ADAPTER_PROJECT = Path("libs/Old8Lang.SonqelraDsl/Old8Lang.SonqelraDsl.csproj")
SONQELRA_DLLS = (
    "Sonqelra.Lang.dll",
    "Sonqelra.Core.dll",
    "Sonqelra.Backends.dll",
    "Sonqelra.Tablature.dll",
)


def repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def resolve_sonqelra_home(explicit: str | None) -> Path:
    if explicit:
        return Path(explicit).expanduser().resolve()
    return repo_root().parent / "Sonqelra"


def resolve_sonqelra_output(home: Path, configuration: str) -> Path:
    output = home / "Sonqelra.Lang" / "bin" / configuration / "net10.0"
    if all((output / name).is_file() for name in SONQELRA_DLLS):
        return output
    raise FileNotFoundError(
        f"未找到 Sonqelra 构建输出：{output}\n"
        f"请先在 {home} 运行 dotnet build Sonqelra.slnx -c {configuration}，"
        "或用 --sonqelra-home 指定 Sonqelra 根目录。"
    )


def build_adapter(configuration: str, no_build: bool) -> Path:
    root = repo_root()
    if not no_build:
        subprocess.run(
            ["dotnet", "build", str(root / ADAPTER_PROJECT), "-c", configuration],
            cwd=root,
            check=True,
        )
    output = root / "libs" / "Old8Lang.SonqelraDsl" / "bin" / configuration / "net10.0"
    adapter = output / "Old8Lang.SonqelraDsl.dll"
    if not adapter.is_file():
        raise FileNotFoundError(f"未找到适配插件构建输出：{adapter}")
    return output


def pack(args: argparse.Namespace) -> Path:
    configuration = args.configuration
    sonqelra_output = resolve_sonqelra_output(
        resolve_sonqelra_home(args.sonqelra_home), configuration
    )
    adapter_output = build_adapter(configuration, args.no_build)

    target = Path(args.output).expanduser().resolve() / f"{PACKAGE_ID}@{PACKAGE_VERSION}"
    if target.exists():
        shutil.rmtree(target)
    target.mkdir(parents=True)

    shutil.copy2(adapter_output / "Old8Lang.SonqelraDsl.dll", target)
    for name in SONQELRA_DLLS:
        shutil.copy2(sonqelra_output / name, target)

    return target


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--output",
        default="packages",
        help="包根目录，产物写入 <output>/Old8Lang.SonqelraDsl@0.1.0/（默认 ./packages）",
    )
    parser.add_argument(
        "--sonqelra-home",
        default=None,
        help="Sonqelra 仓库根目录（默认 ../Sonqelra，也可用 SONQELRA_HOME 环境变量）",
    )
    parser.add_argument(
        "--configuration",
        default="Release",
        choices=("Debug", "Release"),
        help="构建配置（默认 Release）",
    )
    parser.add_argument("--no-build", action="store_true", help="不重新构建适配插件")
    args = parser.parse_args()

    if args.sonqelra_home is None:
        args.sonqelra_home = os.environ.get("SONQELRA_HOME")

    try:
        target = pack(args)
    except (FileNotFoundError, subprocess.CalledProcessError) as error:
        print(f"错误: {error}", file=sys.stderr)
        return 1

    print(f"已生成 Sonqelra DSL 插件包：{target}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
